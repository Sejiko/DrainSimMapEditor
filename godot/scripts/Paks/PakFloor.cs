using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>
/// The ground that pak models make for the water. Many Workshop maps are built on models from a pak (a garden with its
/// basins as one mesh): without the tag FluxHide the game's water stands on the model, on its highest point per 15 cm
/// pixel. The box of such a model says nothing about its basins, so its real triangles are drawn from above.
/// </summary>
public static class PakFloor
{
    /// <summary>A pak model the water stands on (and cannot pass).</summary>
    public static bool Holds(PlacedObject o) => o.BlocksWater && o.Prefab?.Kind == PrefabKind.Pak;

    static readonly object _lock = new();
    static readonly List<(int Key, float[] Top)> _kept = new();   // the last few answers: the editor asks again after every change
    static readonly Dictionary<string, (Vector3[] Points, int[] Triangles)> _shapes = new();

    /// <summary>The highest point (world uu) of these models in every water pixel (1024 x 1024, row = Unreal Y; -infinity
    /// where there is none), or null when no pak model holds water. Any thread; do not write to the answer.</summary>
    public static float[] Of(IEnumerable<PlacedObject> objects)
    {
        var holding = objects?.Where(Holds).ToList();
        if (holding == null || holding.Count == 0) return null;
        var h = new HashCode();
        foreach (var o in holding) { h.Add(o.PrefabId); h.Add(o.Position); h.Add(o.Size); h.Add(o.Yaw); h.Add(o.Pitch); h.Add(o.Roll); }
        int key = h.ToHashCode();
        lock (_lock)
        {
            int at = _kept.FindIndex(k => k.Key == key);
            if (at >= 0) return _kept[at].Top;
            var top = new float[GameUnits.CaptureSize * GameUnits.CaptureSize];
            Array.Fill(top, float.NegativeInfinity);
            foreach (var o in holding) Draw(o, top);
            if (_kept.Count >= 3) _kept.RemoveAt(0);
            _kept.Add((key, top));
            return top;
        }
    }

    /// <summary>Forget everything read from the paks (a pak was changed or removed).</summary>
    public static void Reset() { lock (_lock) { _kept.Clear(); _shapes.Clear(); } }

    static void Draw(PlacedObject o, float[] top)
    {
        if (!_shapes.TryGetValue(o.PrefabId, out var shape)) _shapes[o.PrefabId] = shape = PakLibrary.Shape(o.PrefabId);
        if (shape.Points == null) return;   // the model could not be read
        var (ax, ay, az) = o.UnrealAxes();
        var p0 = o.Prefab.Size;
        ax *= o.Size.X / p0.X; ay *= o.Size.Y / p0.Y; az *= o.Size.Z / p0.Z;
        int s = GameUnits.CaptureSize;
        var px = new double[shape.Points.Length]; var py = new double[px.Length]; var pz = new double[px.Length];
        for (int i = 0; i < px.Length; i++)
        {
            var v = shape.Points[i];
            var w = o.Position + ax * v.X + ay * v.Y + az * v.Z;
            px[i] = GameUnits.WorldToPixel(w.X); py[i] = GameUnits.WorldToPixel(w.Y); pz[i] = w.Z;
        }
        for (int t = 0; t + 2 < shape.Triangles.Length; t += 3)
        {
            int a = shape.Triangles[t], b = shape.Triangles[t + 1], c = shape.Triangles[t + 2];
            double det = (px[b] - px[a]) * (py[c] - py[a]) - (px[c] - px[a]) * (py[b] - py[a]);
            if (Math.Abs(det) < 1e-9) continue;   // upright: nothing to see from above
            int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(px[a], Math.Min(px[b], px[c])))), x1 = Math.Min(s - 1, (int)Math.Floor(Math.Max(px[a], Math.Max(px[b], px[c]))));
            int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(py[a], Math.Min(py[b], py[c])))), y1 = Math.Min(s - 1, (int)Math.Floor(Math.Max(py[a], Math.Max(py[b], py[c]))));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {   // the pixel's centre inside the triangle (a hair wider, so that neighbours leave no gap)
                double u = ((x - px[a]) * (py[c] - py[a]) - (px[c] - px[a]) * (y - py[a])) / det;
                double v = ((px[b] - px[a]) * (y - py[a]) - (x - px[a]) * (py[b] - py[a])) / det;
                if (u < -1e-6 || v < -1e-6 || u + v > 1 + 1e-6) continue;
                float z = (float)(pz[a] + u * (pz[b] - pz[a]) + v * (pz[c] - pz[a]));
                if (z > top[y * s + x]) top[y * s + x] = z;
            }
        }
    }
}
