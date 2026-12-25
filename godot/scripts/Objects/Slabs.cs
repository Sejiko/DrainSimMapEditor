using System;
using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Hollow pieces built from thin wall slabs (the game's basic cube, so any wall material and per-axis scaling work):
/// the wall pipe (a ring of slabs along its length) and the spillway drain (a flared funnel). One list of slabs feeds the
/// editor's model, its colliders (hollow: dirt can be aimed inside) and the export.
/// All in uu in the object's own Unreal axes, relative to its pivot.
/// </summary>
public static class Slabs
{
    public record struct Slab(Vector3 Centre, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Size);

    public static bool IsSlabbed(string id) => id is "wall_pipe" or "spillway" || IsOpening(id);
    /// <summary>A wall with a door or window opening (playtest 2, W).</summary>
    public static bool IsOpening(string id) => id is "wall_door" or "wall_window";

    const int N = 16;

    public static List<Slab> Of(string id, Vector3 size) => id switch
    {
        "wall_pipe" => Pipe(size),
        "spillway" => Funnel(size),
        "wall_door" or "wall_window" => Opening(id == "wall_window", size),
        _ => new List<Slab>(),
    };

    /// <summary>The parts of a wall around its opening: left, right, above (index 2) and, with a window, the sill. The opening
    /// keeps its size when the wall is resized (door 1.05 x 2.10 m; window 0.75 x 1.85 m, 90 cm up: the smallest the user swam through in the game, not 0.60 wide and not 1.65 high) and its sides lie on
    /// the game's 15 cm water grid; a small wall gets a smaller opening.</summary>
    static List<Slab> Opening(bool window, Vector3 s)
    {
        const float G = 15;
        float w = Mathf.Max(G, Mathf.Min(window ? 75 : 105, Mathf.Floor((s.X - 60) / G) * G));
        float left = Mathf.Max(G, Mathf.Floor((s.X - w) / 2 / G) * G), right = Mathf.Max(1, s.X - w - left);
        if (s.X < 3 * G) (w, left, right) = (s.X / 2, s.X / 4, s.X / 4);   // too narrow for whole steps: still the same on both sides
        float sill = window ? Mathf.Min(90, s.Z * 0.3f) : 0, top = window ? Mathf.Min(sill + 185, s.Z - 15) : Mathf.Min(210, s.Z * 0.8f);
        var list = new List<Slab>();
        void Add(float x0, float x1, float z0, float z1) =>
            list.Add(new Slab(new Vector3((x0 + x1 - s.X) / 2, 0, (z0 + z1 - s.Z) / 2), new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(x1 - x0, s.Y, z1 - z0)));
        Add(0, left, 0, s.Z);
        Add(s.X - right, s.X, 0, s.Z);
        Add(left, s.X - right, top, s.Z);
        if (window) Add(left, s.X - right, 0, sill);
        return list;
    }

    /// <summary>The objects with every door and window wall as the plain walls it is made of, for the export and the water:
    /// the part above the opening lets water pass (the game's water sees one height per spot, so it would fill the opening).
    /// The same list when there are none.</summary>
    public static IEnumerable<PlacedObject> Plain(IEnumerable<PlacedObject> objects)
    {
        foreach (var o in objects)
        {
            if (!IsOpening(o.PrefabId)) { yield return o; continue; }
            var (ax, ay, az) = o.UnrealAxes();
            int k = 0;
            foreach (var sl in Of(o.PrefabId, o.Size))
            {
                var part = o.Clone();
                part.PrefabId = "wall"; part.Size = sl.Size;
                part.Position = o.Position + ax * sl.Centre.X + ay * sl.Centre.Y + az * sl.Centre.Z;
                if (k++ == 2) part.BlocksWater = false;
                yield return part;
            }
        }
    }

    /// <summary>A ring along X (centred pivot); an ellipse when width and height differ. Neighbours overlap: no gaps.</summary>
    static List<Slab> Pipe(Vector3 s)
    {
        float ry = s.Y / 2, rz = s.Z / 2;
        float t = Mathf.Clamp(0.12f * Mathf.Min(s.Y, s.Z), 6, 60);
        var list = new List<Slab>();
        Vector3 Mid(int k) { float a = k * Mathf.Tau / N; return new Vector3(0, (ry - t / 2) * Mathf.Cos(a), (rz - t / 2) * Mathf.Sin(a)); }
        for (int k = 0; k < N; k++)
        {
            float a = k * Mathf.Tau / N;
            var n = new Vector3(0, Mathf.Cos(a) / Mathf.Max(ry, 1), Mathf.Sin(a) / Mathf.Max(rz, 1)).Normalized();   // outward
            var tan = new Vector3(0, -n.Z, n.Y);
            float w = (Mid(k + 1) - Mid(k - 1)).Length() / 2 * 1.15f + t * 0.5f;
            list.Add(new Slab(Mid(k), new Vector3(1, 0, 0), tan, n, new Vector3(s.X, w, t)));
        }
        return list;
    }

    /// <summary>A funnel standing on its pivot (the throat): narrow at the bottom, open to the full size at the top.</summary>
    static List<Slab> Funnel(Vector3 s)
    {
        float rTop = Mathf.Min(s.X, s.Y) / 2, rBot = rTop * 0.4f, h = s.Z;
        float t = Mathf.Clamp(0.08f * rTop * 2, 8, 40);
        float dr = rTop - rBot, len = Mathf.Sqrt(dr * dr + h * h);
        var list = new List<Slab>();
        for (int k = 0; k < N; k++)
        {
            float a = k * Mathf.Tau / N;
            var radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
            var up = new Vector3(0, 0, 1);
            var along = radial * (dr / len) + up * (h / len);      // up the funnel's side
            var outward = radial * (h / len) - up * (dr / len);
            var tan = new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0);
            var centre = radial * ((rBot + rTop) / 2) + up * (h / 2) + outward * (t / 2);
            float w = 2 * rTop * Mathf.Tan(Mathf.Pi / N) * 1.1f + t * 0.5f;   // wide enough to close the top; overlaps lower down
            list.Add(new Slab(centre, along, tan, outward, new Vector3(len, w, t)));
        }
        return list;
    }

    /// <summary>The water drain's round patches inside its box (uu, own axes, from the box centre): a row along the long
    /// side, touching each other and the box's ends without overlapping; as wide as the short side, or a little smaller so
    /// that a whole number of them fits. None reaches past the box.</summary>
    public static List<(Vector2 At, float D)> DrainCircles(Vector3 size)
    {
        bool alongX = size.X >= size.Y;
        float len = Mathf.Max(1, alongX ? size.X : size.Y), side = Mathf.Max(1, alongX ? size.Y : size.X);
        int n = Mathf.Max(1, Mathf.CeilToInt(len / side - 0.01f));
        float d = Mathf.Min(side, len / n);
        var list = new List<(Vector2, float)>();
        for (int i = 0; i < n; i++)
        {
            float t = -len / 2 + d * (i + 0.5f) + (len - d * n) / 2;
            list.Add((alongX ? new Vector2(t, 0) : new Vector2(0, t), d));
        }
        return list;
    }

    /// <summary>Rotation of a frame (columns x, y, z in Unreal space) as Unreal's quaternion (x, y, z, w).</summary>
    public static (double x, double y, double z, double w) Quat(Vector3 x, Vector3 y, Vector3 z)
    {
        double m00 = x.X, m10 = x.Y, m20 = x.Z, m01 = y.X, m11 = y.Y, m21 = y.Z, m02 = z.X, m12 = z.Y, m22 = z.Z;
        double tr = m00 + m11 + m22;
        if (tr > 0)
        {
            double S = Math.Sqrt(tr + 1) * 2;
            return ((m21 - m12) / S, (m02 - m20) / S, (m10 - m01) / S, 0.25 * S);
        }
        if (m00 > m11 && m00 > m22)
        {
            double S = Math.Sqrt(1 + m00 - m11 - m22) * 2;
            return (0.25 * S, (m01 + m10) / S, (m02 + m20) / S, (m21 - m12) / S);
        }
        if (m11 > m22)
        {
            double S = Math.Sqrt(1 + m11 - m00 - m22) * 2;
            return ((m01 + m10) / S, 0.25 * S, (m12 + m21) / S, (m02 - m20) / S);
        }
        double S2 = Math.Sqrt(1 + m22 - m00 - m11) * 2;
        return ((m02 + m20) / S2, (m12 + m21) / S2, 0.25 * S2, (m10 - m01) / S2);
    }
}
