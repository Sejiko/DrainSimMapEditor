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
                if (axis == 3) sz *= factor;
                else
                {   // the side that points most along the drag
                    var (ax, ay, az) = o.UnrealAxes();
                    var near = new[] { Mathf.Abs(ax.Dot(dir)), Mathf.Abs(ay.Dot(dir)), Mathf.Abs(az.Dot(dir)) };
                    int k = near[0] >= near[1] && near[0] >= near[2] ? 0 : near[1] >= near[2] ? 1 : 2;
                    sz[k] *= factor;
                }
                o.Size = sz.Clamp(new Vector3(5, 5, 5), new Vector3(20000, 20000, 20000));
            }
            o.Position = c - o.TurnedOffset();
            SnapEdges(o);
        }
        foreach (var (o, _) in parts) _objects.Refresh(o);
    }

    /// <summary>With Snap: both edges of a water-grid piece onto the grid, each on its own, so pieces that touched still
    /// touch (rounding size and place separately opened gaps).</summary>
    void SnapEdges(PlacedObject o)
    {
        if (!_snap || !OnWaterGridShape(o)) return;
        float g = WaterGrid;
        var (sx, sy, swap) = WorldFootprint(o);
        float x0 = Mathf.Round((o.Position.X - sx / 2) / g) * g, x1 = Mathf.Max(x0 + g, Mathf.Round((o.Position.X + sx / 2) / g) * g);
        float y0 = Mathf.Round((o.Position.Y - sy / 2) / g) * g, y1 = Mathf.Max(y0 + g, Mathf.Round((o.Position.Y + sy / 2) / g) * g);
        o.Size = swap ? new Vector3(y1 - y0, x1 - x0, o.Size.Z) : new Vector3(x1 - x0, y1 - y0, o.Size.Z);
        o.Position = new Vector3((x0 + x1) / 2, (y0 + y1) / 2, o.Position.Z);
    }
}
