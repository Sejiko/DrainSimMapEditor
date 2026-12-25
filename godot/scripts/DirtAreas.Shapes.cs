using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;

namespace DrainSimMapEditor;

/// <summary>The dirt as distances (voxels) for the export, and the brush strokes' tubes.</summary>
public partial class DirtAreas
{
    /// <summary>
    /// Signed distance (voxels, negative inside) from a cell to the dirt of area `index`: a box whose top follows what lies
    /// under it (plus the raise), with rounded edges. Samples are at integer voxel coordinates; columns X0..X1 lie inside.
    /// </summary>
    public double AreaDistance(int index, int vx, int vy, int z)
    {
        var a = Areas[index];
        double dx = Math.Max(a.X0 - 0.5 - vx, vx - (a.X1 + 0.5));
        double dy = Math.Max(a.Y0 - 0.5 - vy, vy - (a.Y1 + 0.5));
        double ox = Math.Max(dx, 0), oy = Math.Max(dy, 0);
        double dh = Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(dx, dy), 0);   // horizontal distance to the rectangle
        int ix = Math.Clamp(vx, a.X0, a.X1), iy = Math.Clamp(vy, a.Y0, a.Y1);
        if (a.Map != null) { (dh, ix, iy) = RimOf(index, vx, vy); if (ix == int.MinValue) return 1000; }
        double dz = z - GameUnits.WorldZToVoxel(TopUu(index, ix, iy));               // vertical distance to the top
        if (UndersideUu(index, ix, iy) is var under && !double.IsNaN(under)) dz = Math.Max(dz, GameUnits.WorldZToVoxel(under) - z);   // a heap in the air
        double r = EdgeRound;
        double qx = dh + r, qz = dz + r;
        return Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qz, 0) * Math.Max(qz, 0)) + Math.Min(Math.Max(qx, qz), 0) - r;
    }

    readonly Dictionary<(int, int, int), (double, int, int)> _rims = new();
    /// <summary>A hill's distance (voxels, sideways, negative inside) in a column, and its column nearest to that one (int.MinValue:
    /// none within 6).</summary>
    (double Dist, int X, int Y) RimOf(int index, int vx, int vy)
    {
        if (_rims.TryGetValue((index, vx, vy), out var r)) return r;
        var a = Areas[index]; bool inside = a.Covers(vx, vy); const int Far = 6;
        double best = double.MaxValue; int bx = int.MinValue, by = 0;
        for (int dx = -Far; dx <= Far; dx++) for (int dy = -Far; dy <= Far; dy++)
        {
            if (a.Covers(vx + dx, vy + dy) == inside) continue;
            double ex = Math.Max(Math.Abs(dx) - 0.5, 0), ey = Math.Max(Math.Abs(dy) - 0.5, 0), d = Math.Sqrt(ex * ex + ey * ey);
            if (d < best) { best = d; bx = vx + dx; by = vy + dy; }
        }
        r = inside ? (best == double.MaxValue ? -Far : -best, vx, vy) : (best, bx, by);
        return _rims[(index, vx, vy)] = r;
    }

    /// <summary>Smooth union of two distance values (k voxels of blending): spheres flow into each other and into the ground
    /// instead of leaving dents between them (brush strokes looked chunky).</summary>
    public static double SmoothMin(double a, double b, double k)
    {
        double h = Math.Clamp(0.5 + 0.5 * (b - a) / k, 0, 1);
        return b + (a - b) * h - k * h * (1 - h);
    }

    /// <summary>Distance (voxels) from (vx, vy, z) to a brush stroke as one tube: capsules along its spline points (the
    /// stroke's spheres in order), radius interpolated. Exactly the smooth tube the editor draws; the old union of every
    /// ball with SmoothMin swelled the stroke where many balls overlap.</summary>
    public static double StrokeDistance(IReadOnlyList<Sphere> s, double vx, double vy, double z)
    {
        if (s.Count == 1) return Math.Sqrt((vx - s[0].X) * (vx - s[0].X) + (vy - s[0].Y) * (vy - s[0].Y) + (z - s[0].Z) * (z - s[0].Z)) - s[0].R;
        double best = double.MaxValue;
        for (int i = 1; i < s.Count; i++)
        {
            var a = s[i - 1]; var b = s[i];
            double ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z, px = vx - a.X, py = vy - a.Y, pz = z - a.Z;
            double l2 = ex * ex + ey * ey + ez * ez;
            double t = l2 < 1e-9 ? 0 : Math.Clamp((px * ex + py * ey + pz * ez) / l2, 0, 1);
            double dx = px - ex * t, dy = py - ey * t, dz = pz - ez * t;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) - (a.R + (b.R - a.R) * t);
            if (d < best) best = d;
        }
        return best;
    }

    /// <summary>A stroke reduced to the points its shape needs (Douglas-Peucker on the centres, 5 % of the radius): the
    /// tube between kept points is straight, so a straight stroke keeps 2 points and curves keep about one per bend.
    /// Strokes were stored as a point every quarter radius (413 "balls" for a few strokes).</summary>
    public static List<Sphere> SimplifyStroke(IReadOnlyList<Sphere> s, double tolerance = 0.05)
    {
        if (s.Count <= 2) return s.ToList();
        var keep = new bool[s.Count]; keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>(); stack.Push((0, s.Count - 1));
        while (stack.Count > 0)
        {
            var (i0, i1) = stack.Pop();
            var a = s[i0]; var b = s[i1];
            double ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z, l2 = ex * ex + ey * ey + ez * ez;
            int worst = -1; double wd = 0;
            for (int i = i0 + 1; i < i1; i++)
            {
                var p = s[i];
                double px = p.X - a.X, py = p.Y - a.Y, pz = p.Z - a.Z;
                double t = l2 < 1e-9 ? 0 : Math.Clamp((px * ex + py * ey + pz * ez) / l2, 0, 1);
                double dx = px - ex * t, dy = py - ey * t, dz = pz - ez * t;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) + Math.Abs(p.R - (a.R + (b.R - a.R) * t));
                if (d > wd) { wd = d; worst = i; }
            }
            if (worst >= 0 && wd > tolerance * Math.Max(a.R, b.R)) { keep[worst] = true; stack.Push((i0, worst)); stack.Push((worst, i1)); }
        }
        return s.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>Every stroke in `spheres` simplified (loose balls kept), stroke order kept.</summary>
    public static List<Sphere> SimplifyAll(IEnumerable<Sphere> spheres) => StrokesOf(spheres).SelectMany(t => t.Count > 1 && t[0].Stroke > 0 ? SimplifyStroke(t) : t).ToList();

    /// <summary>Top of a stroke tube (voxels) over the point (vx, vy), NaN where the tube does not reach: per segment the
    /// point nearest in plan view, plus the height of the round cross-section there.</summary>
    public static double StrokeTop(IReadOnlyList<Sphere> s, double vx, double vy)
    {
        double top = double.NaN;
        for (int i = 0; i < s.Count; i++)
        {
            var a = s[Math.Max(0, i - 1)]; var b = s[i];
            double ex = b.X - a.X, ey = b.Y - a.Y, px = vx - a.X, py = vy - a.Y;
            double l2 = ex * ex + ey * ey;
            double t = l2 < 1e-9 ? 1 : Math.Clamp((px * ex + py * ey) / l2, 0, 1);
            double dx = px - ex * t, dy = py - ey * t, r = a.R + (b.R - a.R) * t;
            double h2 = r * r - dx * dx - dy * dy;
            if (h2 <= 0) continue;
            double z = a.Z + (b.Z - a.Z) * t + Math.Sqrt(h2);
            if (double.IsNaN(top) || z > top) top = z;
        }
        return top;
    }

    /// <summary>Brush dirt as export primitives: each stroke (spheres sharing a stroke number, in order) one tube, each loose
    /// ball (blobs, rungs, ladders) itself.</summary>
    public static List<List<Sphere>> StrokesOf(IEnumerable<Sphere> spheres)
    {
        var res = new List<List<Sphere>>();
        var byStroke = new Dictionary<int, List<Sphere>>();
        foreach (var sp in spheres)
        {
            if (sp.Stroke == 0) { res.Add(new List<Sphere> { sp }); continue; }
            if (!byStroke.TryGetValue(sp.Stroke, out var l)) { byStroke[sp.Stroke] = l = new List<Sphere>(); res.Add(l); }
            l.Add(sp);
        }
        return res;
    }

    public static double SphereDistance(Sphere sp, int vx, int vy, int z)
    {
        double dx = vx - sp.X, dy = vy - sp.Y, dz = z - sp.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz) - sp.R;
    }
}
