using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DrainSimMapEditor.Formats;

namespace DrainSimMapEditor;

/// <summary>The start pictures' water back into rectangles.</summary>
public partial class SceneImporter
{
    void ReadWater(bool skipPit)
    {
        string hp = File("_Height.exr"), vp = File("_Velocity.exr");
        if (!System.IO.File.Exists(hp) || !System.IO.File.Exists(vp)) { Notes.Add("No water files (_Height.exr, _Velocity.exr) beside the scene."); return; }
        var h = ExrReader.Read(hp, out int w, out int hh);
        var v = ExrReader.Read(vp, out int w2, out int h2);
        if (w != w2 || hh != h2 || !h.TryGetValue("R", out var height) || !v.TryGetValue("B", out var depth))
            throw new InvalidDataException("unexpected picture layout");
        // standing water: Height = surface (capture units) + 9 where Velocity.B (depth) > 0
        int n = w * hh;
        if (!depth.Any(d => d > 0.5f) && System.IO.File.Exists(File("_Ground.exr")))
        {   // maps made with other tools leave the depth picture empty (5 of 22 Workshop maps): the water is only what the
            // height picture has over the ground picture (in the maps with both, Height - ground = depth + 9 everywhere)
            var gr = ExrReader.Read(File("_Ground.exr"), out int w3, out int h3);
            if (w3 == w && h3 == hh && gr.TryGetValue("R", out var ground))
            {
                depth = new float[n];
                for (int i = 0; i < n; i++) depth[i] = Math.Max(0, height[i] - (float)(GameUnits.GroundBase - ground[i]) - 9);
            }
        }
        var surface = new double[n];   // world uu; NaN = dry
        var dryTop = new float[n];     // the ground of a dry pixel (world uu)
        int minCell = WaterLayer.MinCell + 512, maxCell = WaterLayer.MaxCell + 512;
        int p0 = (int)GameUnits.WorldToPixel(-246 * GameUnits.Voxel) - 1, p1 = (int)GameUnits.WorldToPixel(-237 * GameUnits.Voxel) + 1;
        for (int i = 0; i < n; i++)
        {
            int px = i % w, py = i / w;
            bool wet = depth[i] > 0.5f && px >= minCell && px <= maxCell && py >= minCell && py <= maxCell;
            if (skipPit && px >= p0 && px <= p1 && py >= p0 && py <= p1) wet = false;   // the exporter's never-met goal pit
            surface[i] = wet ? height[i] - 9 - 1741.0 : double.NaN;
            dryTop[i] = height[i] - 1741f;
        }
        if (!_ours)
        {
            double off = PictureOffset(surface, height, depth, w);
            for (int i = 0; i < n; i++) { surface[i] -= off; dryTop[i] -= (float)off; }
        }
        // water that is still moving (a slope, a stream) has a surface per pixel: round it until it fits the budget
        foreach (double stepUu in new[] { WaterStepUu, 10, 20, 40, 80 })
        {
            var bodies = WaterRectangles(surface, dryTop, w, hh, stepUu);
            if (bodies.Count <= WaterBudget || stepUu >= 80)
            {
                Water.AddRange(Biggest(bodies, WaterBudget, b => (long)(b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1)));
                if (stepUu > WaterStepUu) Notes.Add($"The water surface varies a lot (moving water): it is evened out in {stepUu / 100:0.##} m steps.");
                if (bodies.Count > WaterBudget) Notes.Add($"The water is too uneven for the editor: only its {WaterBudget} biggest of {bodies.Count} rectangles are imported.");
                return;
            }
        }
    }

    /// <summary>How far the game's pictures lie over the real ground (uu): its ground picture is 12 to 15 cm higher than the
    /// models it shows (measured on six Workshop maps), so water at the pictures' height was that much too deep. The depth is
    /// what counts in the game: measured under the water of this scene, over the ground the export will write. Also notes
    /// water the level cannot hold as it was.</summary>
    double PictureOffset(double[] surface, float[] height, float[] depth, int w)
    {
        const double Usual = 12, MaxOff = 15;
        double[] ground;
        var dirt = new DirtAreas { Superflat = Superflat };
        try
        {
            dirt.Areas.AddRange(Areas);
            ground = new SceneExporter { Level = BaseWorld, Superflat = Superflat, Dirt = dirt, Objects = Objects }.WaterPixels().Ground;
        }
        finally { dirt.Free(); }
        var land = LandscapeFor?.Invoke(BaseWorld);
        var off = new List<double>(); int under = 0, bare = 0, wet = 0;
        for (int i = 0; i < surface.Length; i++)
        {
            if (double.IsNaN(surface[i])) continue;
            wet++;
            double g = ground[i], shown = height[i] - 9 - depth[i] - 1741.0;   // the scene's ground under this water
            if (land?.Invoke(GameUnits.PixelToWorld(i % w), GameUnits.PixelToWorld(i / w)) is double h) g = Math.Max(g, h);
            if (Math.Abs(shown - g) < 30) off.Add(shown - g);
            else if (g >= surface[i]) under++;
            else if (shown - g > 50) bare++;
        }
        double M2(int cells) => cells * WaterLayer.CellUu * WaterLayer.CellUu / 10000;
        if (under > wet / 50) Notes.Add($"{M2(under):0} of {M2(wet):0} m² of water stood below the level's ground (in a dug pit, or under a model): the editor cannot lower the ground, this water is missing.");
        if (bare > wet / 50) Notes.Add($"{M2(bare):0} of {M2(wet):0} m² of water stood on something that is not in the level (a left-out model, or a pak that is not under Paks): the water there now reaches down to the bare ground.");
        if (off.Count < 100) return Usual;
        off.Sort();
        return Math.Clamp(off[off.Count / 2], -MaxOff, MaxOff);   // (on dirt it can be below zero: the export writes dirt DirtLift higher)
    }

    /// <summary>Water rectangles, greedy like the dirt: a rectangle takes wet pixels whose surfaces stay within `tolUu` of
    /// each other (its surface: the middle, in whole uu) and dry pixels whose ground lies above them (they stay dry in it),
    /// which joins water split by walls and islands. Rectangles do not overlap (overlaps over dry ground made the editor
    /// test each of those cells once per rectangle, against every dirt area: a big imported map filled the memory).</summary>
    internal static List<WaterLayer.Body> WaterRectangles(double[] surface, float[] dryTop, int w, int hh, double tolUu)
    {
        var used = new bool[surface.Length];
        var bodies = new List<WaterLayer.Body>();
        var groups = new Dictionary<long, int>();
        bool Wet(int i) => !double.IsNaN(surface[i]);
        // can pixel i join a rectangle whose surfaces span lo..hi? (returns the new span)
        bool Fits(int i, ref double lo, ref double hi)
        {
            if (used[i]) return false;
            if (!Wet(i)) return dryTop[i] >= hi;
            double l = Math.Min(lo, surface[i]), h = Math.Max(hi, surface[i]);
            if (h - l > tolUu) return false;
            lo = l; hi = h;
            return true;
        }
        for (int y = 0; y < hh; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            if (!Wet(i) || used[i]) continue;
            double lo = surface[i], hi = surface[i];
            int x1 = x;
            while (x1 + 1 < w && Fits(y * w + x1 + 1, ref lo, ref hi)) x1++;
            int y1 = y;
            while (y1 + 1 < hh)
            {
                double rl = lo, rh = hi; bool ok = true;
                for (int q = x; q <= x1 && ok; q++) ok = Fits((y1 + 1) * w + q, ref rl, ref rh);
                if (!ok) break;
                y1++; lo = rl; hi = rh;
            }
            // whole dry columns and rows at the far sides are the walls: left out (UX round 6: an own pool came back 30 cm longer there)
            bool Dry(int xa, int ya, int xb, int yb) { for (int yy = ya; yy <= yb; yy++) for (int xx = xa; xx <= xb; xx++) if (Wet(yy * w + xx)) return false; return true; }
            while (x1 > x && Dry(x1, y, x1, y1)) x1--;
            while (y1 > y && Dry(x, y1, x1, y1)) y1--;
            for (int yy = y; yy <= y1; yy++)
            for (int xx = x; xx <= x1; xx++) used[yy * w + xx] = true;   // no overlaps: the editor works per covered cell
            double level = Math.Round((lo + hi) / 2);
            long key = (long)Math.Round(level / Math.Max(tolUu, 1));
            if (!groups.TryGetValue(key, out int g)) groups[key] = g = groups.Count + 1;   // one piece of water per surface height
            bodies.Add(new WaterLayer.Body(x - 512, y - 512, x1 - 512, y1 - 512, level, Group: g));
        }
        return bodies;
    }
}
