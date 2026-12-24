using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

using Pose = (Vector3 Pos, Vector3 Size, float Yaw, float Pitch, float Roll);

/// <summary>Several selected pieces move, turn and scale as one (round 3, 8): each kept turning about its own middle, which
/// tore a room apart. Always worked out from the poses at the drag's start, so nothing drifts.</summary>
public partial class EditorScreen
{
    float _groupFactor = 1;   // the last ScaleGroup (crosshair hint)

    static bool Scales(PlacedObject o) => o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game or PrefabKind.Goal;

    static void SetPose(PlacedObject o, Pose s) { o.Position = s.Pos; o.Size = s.Size; o.Yaw = s.Yaw; o.Pitch = s.Pitch; o.Roll = s.Roll; }

    /// <summary>A vector turned like `Turn` turns an object: 0 = about straight up, 1 = world Y, 2 = world X.</summary>
    static Vector3 Turned(Vector3 v, int axis, float deg)
    {
        var w = axis == 0 ? new Vector3(0, 0, 1) : axis == 1 ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
        float a = Mathf.DegToRad(deg), c = Mathf.Cos(a), s = Mathf.Sin(a);
        return v * c + w.Cross(v) * s + w * w.Dot(v) * (1 - c);
    }

    /// <summary>The pieces' size along a direction, from the first side to the last.</summary>
    static float GroupExtent(Dictionary<PlacedObject, Pose> start, Vector3 along)
    {
        var (lo, hi) = GroupRange(start, along);
        return hi - lo;
    }

    static (float Lo, float Hi) GroupRange(Dictionary<PlacedObject, Pose> start, Vector3 along)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var (o, s) in start)
        {
            if (o is TerrainProxy) continue;
            var probe = o.Clone(); SetPose(probe, s);
            float c = Centre(probe).Dot(along), h = HalfExtentAlong(probe, along);
            lo = Mathf.Min(lo, c - h); hi = Mathf.Max(hi, c + h);
        }
        return lo > hi ? (0, 0) : (lo, hi);
    }

    /// <summary>All by the same step along the dragged arrow; with Snap the first one lands on the grid (dirt in the
    /// selection: whole 30 cm columns).</summary>
    void MoveGroup(Dictionary<PlacedObject, Pose> start, float amount)
    {
        var lead = start.Keys.FirstOrDefault(o => o is not TerrainProxy) ?? start.Keys.First();
        bool terrain = start.Keys.Any(o => o is TerrainProxy);
        var s = start[lead];
        var d = _dragAxis * (_snap ? Mathf.Snapped(amount, terrain ? (float)V : WaterGrid) : amount);
        if (terrain) d = new Vector3(Mathf.Snapped(d.X, (float)V), Mathf.Snapped(d.Y, (float)V), d.Z);
        else if (_snap)
        {
            lead.Position = s.Pos + d;
            if (!AlignToWaterGrid(lead, size: false))
            {
                var q = lead.Position;
                for (int k = 0; k < 3; k++) if (Mathf.Abs(_dragAxis[k]) > 0.99f) q[k] = Mathf.Snapped(q[k], WaterGrid);
                lead.Position = q;
            }
            if (Mathf.Abs(_dragAxis.Z) > 0.99f) SnapHeight(lead, 0);
            d = lead.Position - s.Pos;
        }
        foreach (var (o, p) in start) { o.Position = p.Pos + d; _objects.Refresh(o); }
    }

    /// <summary>The whole selection about its middle. `amount` degrees (a drag) or one step of the wheel. Dirt and water lie
    /// on the game's grid and stay as they are.</summary>
    void TurnGroup(Dictionary<PlacedObject, Pose> start, int axis, float amount, int wheelDir)
    {
        var turning = start.Where(kv => kv.Key is not TerrainProxy).ToList();
        if (turning.Count == 0) { ShowStatus("Dirt and water lie on the game's grid: they do not turn."); return; }
        var mid = Vector3.Zero;
        foreach (var (o, s) in start) SetPose(o, s);
        foreach (var (o, _) in turning) mid += Centre(o);
        mid /= turning.Count;
        var lead = turning[0].Key;
        float deg = _lastTurn = SnapTurn(lead, axis, amount, wheelDir);
        foreach (var (o, _) in turning)
        {
            var c = Centre(o);
            Turn(o, axis, deg);
            o.Position = mid + Turned(c - mid, axis, deg) - o.TurnedOffset();
        }
        if (_snap && OnWaterGridShape(lead))
        {   // quarter turns: the middle may lie between grid lines; all go back on the grid together
            var probe = lead.Clone();
            AlignToWaterGrid(probe, size: false);
            var d = probe.Position - lead.Position;
            foreach (var (o, _) in turning) o.Position += d;
        }
        foreach (var (o, _) in turning) _objects.Refresh(o);
        if (turning.Count < start.Count) ShowStatus("The dirt and water in the selection stayed: they lie on the game's grid.");
    }

    /// <summary>The whole selection by one factor: sizes and the distances between the pieces. axis 0 to 2: along that side
    /// of the first piece only (up / down from the lowest point), 3: all sides. fromSide: the far side stays.</summary>
    void ScaleGroup(Dictionary<PlacedObject, Pose> start, int axis, float factor, bool fromSide)
    {
        var parts = start.Where(kv => kv.Key is not TerrainProxy).ToList();
        if (parts.Count == 0) { ShowStatus("Several pieces of dirt or water don't scale together: scale them one by one."); return; }
        factor = _groupFactor = Mathf.Clamp(factor, 0.05f, 20f);
        foreach (var (o, s) in start) SetPose(o, s);
        var before = parts.ToDictionary(kv => kv.Key, kv => (C: Centre(kv.Key), S: kv.Key.Size));
        var lead = parts[0].Key;
        var (lx, ly, lz) = lead.UnrealAxes();
        var dir = axis == 0 ? lx : axis == 1 ? ly : axis == 2 ? lz : new Vector3(0, 0, 1);
        if (GizmoDragging && axis < 3 && _dragAxis.LengthSquared() > 0.5f) dir = _dragAxis;
        var (lo, hi) = GroupRange(start, dir);
        var (bottom, _) = GroupRange(start, new Vector3(0, 0, 1));
        var mid = Vector3.Zero;
        foreach (var (o, _) in parts) mid += Centre(o);
        mid /= parts.Count;
        float pivot = fromSide || Mathf.Abs(dir.Z) > 0.99f && dir.Z > 0 ? lo : Mathf.Abs(dir.Z) > 0.99f ? hi : (lo + hi) / 2;
        foreach (var (o, _) in parts)
        {
            var c = Centre(o);
            if (axis == 3) c = new Vector3(mid.X + (c.X - mid.X) * factor, mid.Y + (c.Y - mid.Y) * factor, bottom + (c.Z - bottom) * factor);
            else c += dir * ((c.Dot(dir) - pivot) * (factor - 1));
            if (Scales(o))
            {
                var sz = o.Size;
                int thin = ThinSide(o);   // a wall's or a slab's thickness stays (playtest 2)
                if (axis == 3) { float keep = thin >= 0 ? sz[thin] : 0; sz *= factor; if (thin >= 0) sz[thin] = keep; }
                else
                {   // the side that points most along the drag
                    var (ax, ay, az) = o.UnrealAxes();
                    var near = new[] { Mathf.Abs(ax.Dot(dir)), Mathf.Abs(ay.Dot(dir)), Mathf.Abs(az.Dot(dir)) };
                    int k = near[0] >= near[1] && near[0] >= near[2] ? 0 : near[1] >= near[2] ? 1 : 2;
                    if (k != thin || parts.Count == 1) sz[k] *= factor;
                }
                o.Size = sz.Clamp(new Vector3(5, 5, 5), new Vector3(20000, 20000, 20000));
            }
            o.Position = c - o.TurnedOffset();
        }
        if (parts.Count > 1) JoinGroup(before, dir, axis == 3, factor);
        foreach (var (o, _) in parts) _objects.Refresh(o);
    }

    /// <summary>The side (0 X, 1 Y, 2 Z) that is a building piece's thickness: a wall's or a slab's; -1 when it has none
    /// (a block, a stair, furniture).</summary>
    static int ThinSide(PlacedObject o)
    {
        if (!IsPiece(o)) return -1;
        var z = o.Size; int k = z.X <= z.Y && z.X <= z.Z ? 0 : z.Y <= z.Z ? 1 : 2;
        float next = Mathf.Min(z[(k + 1) % 3], z[(k + 2) % 3]);
        return z[k] <= 105 && z[k] <= next * 0.5f ? k : -1;
    }

    /// <summary>A size by one factor; a wall's or slab's thickness stays (a thinner wall leaks in the game).</summary>
    static Vector3 ScaledAll(PlacedObject o, Vector3 size, float f)
    {
        int thin = ThinSide(o);
        if (thin < 0) return size * f;
        // not smaller than twice its thickness: below that nothing tells which side is the thickness, and it grew back as a cube
        float next = Mathf.Min(size[(thin + 1) % 3], size[(thin + 2) % 3]);
        var s = size * Mathf.Max(f, 2.02f * size[thin] / next);
        s[thin] = size[thin];
        return s;
    }

    /// <summary>A new size with the lowest point where it is: what stands on the floor stays on it (UX round 5).</summary>
    static void ResizeOnFoot(PlacedObject o, Vector3 size)
    {
        var up = new Vector3(0, 0, 1); var c = Centre(o); float low = c.Z - HalfExtentAlong(o, up);
        o.Size = size.Clamp(new Vector3(5, 5, 5), new Vector3(20000, 20000, 20000));
        o.Position = (c with { Z = low + HalfExtentAlong(o, up) }) - o.TurnedOffset();
    }

    /// <summary>After a scale: the pieces' sides that met still meet, and what is a wall's thickness stays that (playtest 2:
    /// a bigger room had thicker walls); the room between takes up all of the change. Worked out along the first building
    /// piece's own axes, so a turned room holds together too; with Snap the sides land on the game's 15 cm water grid.</summary>
    void JoinGroup(Dictionary<PlacedObject, (Vector3 C, Vector3 S)> before, Vector3 dir, bool all, float factor)
    {
        var lead = before.Keys.FirstOrDefault(o => IsPiece(o) && IsUpright(o));
        if (lead == null) return;
        var (ux, uy, _) = lead.UnrealAxes();
        if (OnWaterGridShape(lead)) (ux, uy) = (new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        var axes = new[] { ux, uy, new Vector3(0, 0, 1) };
        float yaw = Mathf.RadToDeg(Mathf.Atan2(ux.Y, ux.X));
        // a piece's own side along each of the three axes; null when it stands askew to them
        int[] SidesOf(PlacedObject o)
        {
            if (!IsPiece(o) || !IsUpright(o)) return null;
            float d = Wrap(o.Yaw - yaw), q = Mathf.Round(d / 90);
            return Mathf.Abs(d - q * 90) > 0.05f ? null : Mathf.PosMod(q, 2) > 0.5f ? new[] { 1, 0, 2 } : new[] { 0, 1, 2 };
        }
        var sides = before.Keys.ToDictionary(o => o, SidesOf);
        var fit = before.Keys.Where(o => sides[o] != null).ToList();
        var maps = new List<(float Was, float Is)>[3]; var fs = new float[3];
        for (int k = 0; k < 3; k++)
        {
            float f = fs[k] = all || Mathf.Abs(dir.Dot(axes[k])) > 0.99f ? factor : 1;
            bool grid = _snap && k < 2 && OnWaterGridShape(lead);
            if (f == 1 && !grid) continue;
            var at = new List<float>(); var solid = new List<(float A, float B)>();
            foreach (var o in fit)
            {
                float c = before[o].C.Dot(axes[k]), h = before[o].S[sides[o][k]] / 2;
                foreach (float e in new[] { c - h, c + h }) if (!at.Any(a => Mathf.Abs(a - e) < 1)) at.Add(e);
                if (ThinSideOf(o) == sides[o][k]) solid.Add((c - h, c + h));
            }
            at.Sort();
            bool Solid(int i) { float m = (at[i - 1] + at[i]) / 2; return solid.Any(x => m > x.A && m < x.B); }
            float thick = 0, whole = at[^1] - at[0];
            for (int i = 1; i < at.Count; i++) if (Solid(i)) thick += at[i] - at[i - 1];
            float free = whole - thick, g = grid ? WaterGrid : 0;
            float ff = f == 1 ? 1 : free < 1 ? 1 : Mathf.Max(0, (whole * f - thick) / free);
            // where the first side went (all centres moved about the same point)
            float first = Centre(fit[0]).Dot(axes[k]) + (at[0] - before[fit[0]].C.Dot(axes[k])) * f;
            float Round(float v) => g > 0 ? Mathf.Round(v / g) * g : v;
            var map = new List<(float Was, float Is)> { (at[0], Round(first)) };
            for (int i = 1; i < at.Count; i++)
            {
                float was = at[i] - at[i - 1];
                map.Add((at[i], map[^1].Is + (Solid(i) ? Mathf.Max(g, Round(was)) : Mathf.Max(g > 0 ? g : 1, Round(was * ff)))));
            }
            // the roundings add up: the middle stays where it belongs
            float shift = Round(first + whole * f / 2 - (map[0].Is + map[^1].Is) / 2);
            maps[k] = map.Select(m => (m.Was, m.Is + shift)).ToList();
        }
        int ThinSideOf(PlacedObject o) { var now = o.Size; o.Size = before[o].S; int t = ThinSide(o); o.Size = now; return t; }
        static float At(List<(float Was, float Is)> m, float v, float f)
        {
            if (v <= m[0].Was) return m[0].Is + (v - m[0].Was) * f;
            for (int i = 1; i < m.Count; i++)
                if (v <= m[i].Was + 0.01f) return Mathf.Lerp(m[i - 1].Is, m[i].Is, Mathf.Clamp((v - m[i - 1].Was) / (m[i].Was - m[i - 1].Was), 0, 1));
            return m[^1].Is + (v - m[^1].Was) * f;
        }
        static float Side(List<(float Was, float Is)> m, float v) => m.MinBy(e => Mathf.Abs(e.Was - v)).Is;
        foreach (var (o, b) in before)
        {
            var c = Centre(o); var size = o.Size; var to = Vector3.Zero;
            for (int k = 0; k < 3; k++)
            {
                float was = b.C.Dot(axes[k]), now = c.Dot(axes[k]);
                if (maps[k] is not { } m) { }
                else if (sides[o] is { } sd)
                {
                    float h = b.S[sd[k]] / 2, lo = Side(m, was - h), hi = Side(m, was + h);
                    size[sd[k]] = hi - lo; now = (lo + hi) / 2;
                }
                else if (fs[k] != 1 || k < 2) now = At(m, was, fs[k]);   // what stands between goes along
                to += axes[k] * now;
            }
            o.Size = size;
            o.Position = to - o.TurnedOffset();
        }
    }
}
