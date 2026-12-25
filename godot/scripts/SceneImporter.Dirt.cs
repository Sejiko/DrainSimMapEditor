using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The voxel dirt back into areas.</summary>
public partial class SceneImporter
{
    void ReadDirt(Func<double, double, double?> landscape)
    {
        string path = File("_voxel.sav");
        if (!System.IO.File.Exists(path)) { Notes.Add("No dirt file (_voxel.sav) beside the scene."); return; }
        var runs = new VoxelReader(path).Runs();
        var tops = runs.Select(r => r == null ? double.NaN : r[0].Top).ToArray();
        const int H = GameUnits.HalfVoxels, S = 2 * H;
        // superflat: the columns far from the build area (no dirt there) lie at the base floor, not at the default surface
        int deep = 0, flat = 0;
        for (int i = 0; i < S; i += 8)
        {
            double t = tops[i * S + 4];   // a column near the edge of every 8th row
            if (double.IsNaN(t)) continue;
            if (t - Lift < GameUnits.DefaultSurface - 2) deep++; else flat++;
        }
        Superflat = deep > flat;
        double Ground(int vx, int vy)
        {
            double x = (vx + 0.5) * GameUnits.Voxel, y = (vy + 0.5) * GameUnits.Voxel;
            double g = Superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ;
            if (landscape?.Invoke(x, y) is double h) g = Superflat ? h : Math.Max(g, h);
            return g;
        }
        // every solid stretch over the ground: its top and underside over it (NaN: down to the ground)
        var dirt = new List<(float Raise, float Under)>[S * S];
        int holes = 0;
        for (int vy = -H; vy < H; vy++)
        for (int vx = -H; vx < H; vx++)
        {
            if (vx < DirtAreas.WaterMinVoxel || vx > DirtAreas.WaterMaxVoxel || vy < DirtAreas.WaterMinVoxel || vy > DirtAreas.WaterMaxVoxel) continue;
            int i = (vy + H) * S + vx + H;
            if (runs[i] == null) continue;
            double ground = Ground(vx, vy); float Over(double voxel, bool air = false) => (float)(GameUnits.VoxelToWorldZ(voxel - (air ? 0 : Lift)) - ground);   // (a heap in the air is written without the lift)
            if (Over(runs[i][^1].Top) < -DirtStepUu && !Superflat && double.IsNaN(runs[i][^1].Bottom)) holes++;
            foreach (var (top, bottom) in runs[i])
            {
                bool air = !double.IsNaN(bottom); float r = Over(top, air), u = air ? Over(bottom, true) : float.NaN;
                if (r >= DirtStepUu / 2) (dirt[i] ??= new()).Add((r, u > 5 ? u : float.NaN));
            }
        }
        _tops = tops;
        // one piece per hill, with the height of each of its columns (it was thousands of boxes with rounded heights)
        var hills = Hills(dirt, S, H);
        Areas.AddRange(Biggest(hills, DirtBudget, d => (long)(d.X1 - d.X0 + 1) * (d.Y1 - d.Y0 + 1)));
        if (hills.Count > DirtBudget) Notes.Add($"The dirt is in very many pieces: only the {DirtBudget} biggest of {hills.Count} are imported.");
        if (holes > 0) Notes.Add($"{holes} dirt columns were dug below the ground: the editor cannot lower the ground, they are flat.");
    }

    /// <summary>The dirt as connected pieces: stretches side by side that touch. One piece has one stretch per column (another one over
    /// or under it is a piece of its own).</summary>
    static List<DirtAreas.Area> Hills(List<(float Raise, float Under)>[] dirt, int S, int H)
    {
        var areas = new List<DirtAreas.Area>(); var used = new HashSet<(int, int)>(); var todo = new Stack<(int I, int K)>();
        for (int i0 = 0; i0 < S * S; i0++)
        for (int k0 = 0; k0 < (dirt[i0]?.Count ?? 0); k0++)
        {
            if (!used.Add((i0, k0))) continue;
            var cells = new Dictionary<int, (float Raise, float Under)> { [i0] = dirt[i0][k0] }; int x0 = S, x1 = 0, y0 = S, y1 = 0;
            todo.Push((i0, k0));
            while (todo.Count > 0)
            {
                var (i, k) = todo.Pop(); int x = i % S, y = i / S; var me = dirt[i][k];
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                void Next(int j)
                {
                    if (dirt[j] == null || cells.ContainsKey(j)) return;
                    for (int q = 0; q < dirt[j].Count; q++)
                    {
                        var it = dirt[j][q];
                        if (it.Raise < me.Under || me.Raise < it.Under || !used.Add((j, q))) continue;   // (NaN: never above or below)
                        cells[j] = it; todo.Push((j, q)); return;
                    }
                }
                if (x > 0) Next(i - 1); if (x < S - 1) Next(i + 1); if (y > 0) Next(i - S); if (y < S - 1) Next(i + S);
            }
            int w = x1 - x0 + 1, h = y1 - y0 + 1; var map = new float[w * h]; var under = new float[w * h]; Array.Fill(map, float.NaN); Array.Fill(under, float.NaN);
            foreach (var (i, c) in cells) { int at = (i / S - y0) * w + i % S - x0; map[at] = Mathf.Round(c.Raise); under[at] = Mathf.Round(c.Under); }
            var hill = new HillMap(w, h, map, under); float low = cells.Values.Min(c => c.Raise);
            // a level block stays a plain area; one in the air counts from the ground, not from other dirt under it
            areas.Add(new DirtAreas.Area(x0 - H, y0 - H, x1 - H, y1 - H, hill.Max, Solid: hill.Floats, Map: !hill.Floats && cells.Count == w * h && hill.Max - low < 1.5f ? null : hill));
        }
        return areas;
    }

    /// <summary>The `budget` biggest pieces (by cells), when there are more.</summary>
    static List<T> Biggest<T>(List<T> all, int budget, Func<T, long> cells) =>
        all.Count <= budget ? all : all.OrderByDescending(cells).Take(budget).ToList();
}
