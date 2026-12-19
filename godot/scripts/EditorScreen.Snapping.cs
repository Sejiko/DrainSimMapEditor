using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Placing against other pieces: edge, corner and face snapping, and zoop (a row of copies).</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- edge snapping and zoop
    static bool IsPiece(PlacedObject o) => o?.Prefab is { Kind: PrefabKind.Mesh, Shape: PrefabShape.Box };

    /// <summary>The centres of a box piece's four top edges and their outward directions (Unreal).</summary>
    static IEnumerable<(Vector3 At, Vector3 Out, float Half)> TopEdges(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        float hx = o.Size.X / 2, hy = o.Size.Y / 2, hz = o.Size.Z / 2;
        var top = o.Position + az * hz;
        yield return (top + ax * hx, ax, hy);
        yield return (top - ax * hx, -ax, hy);
        yield return (top + ay * hy, ay, hx);
        yield return (top - ay * hy, -ay, hx);
    }

    /// <summary>Line a held building piece up with an edge of the piece under the crosshair: the nearest top edge of the
    /// target meets the ghost's opposite top edge (same prefab: the ghost also takes the target's turn, so a ramp
    /// continues a ramp). Only when the crosshair is near that edge. True when it snapped.</summary>
    bool SnapToPiece(PlacedObject ghost, Vector3 aimUu)
    {
        if (!_snap || !IsPiece(ghost)) return false;
        var target = PickObject(AimPoint());
        if (!IsPiece(target)) return false;
        if (!SnapToPieceRaw(ghost, target, aimUu)) return false;
        // a piece on the water grid: the snapped one back on the grid too (edge snapping centred a smaller piece on the
        // edge's middle, off the grid). The touching sides lie on the grid already, so it stays flush.
        if (OnWaterGrid(target)) AlignToWaterGrid(ghost, size: false);
        return true;
    }

    bool SnapToPieceRaw(PlacedObject ghost, PlacedObject target, Vector3 aimUu)
    {
        if (SnapToCorner(ghost, target, aimUu)) return true;
        // pieces of another size sit flush at the aimed spot; the same piece lines up edge to edge (rows of walls, floors)
        // the same piece turned the same way (or half round) continues the row; turned 90° it is a T or an L and keeps
        // its turn (PO: blocks at 90° did not connect, the row snapping turned them back)
        // (not ramps: a ramp turned any way continues the ramp it is aimed at)
        bool inLine = ghost.PrefabId == "ramp" || Mathf.Abs(Mathf.PosMod(ghost.Yaw - target.Yaw + 45, 180) - 45) < 1;
        bool sameShape = target.PrefabId == ghost.PrefabId && (target.Size - ghost.Size).Length() < 1 && inLine;
        if (!sameShape && SurfaceHitAt(AimPoint()) is var (hp, hn) && SnapToFace(ghost, target, hp, hn)) return true;
        // upright pieces: measure across the ground, so aiming anywhere up a wall's end works (only the top edge counted,
        // so after a corner the next wall would not line up)
        var (_, _, tz0) = target.UnrealAxes();
        var aimMeasure = tz0.Z > 0.995f ? aimUu with { Z = target.Position.Z + target.Size.Z / 2 } : aimUu;
        var edge = TopEdges(target).OrderBy(e => DistToEdge(aimMeasure, e)).First();
        // only near the edge: at most a quarter of the piece across it (80 cm max), so aiming at the middle of a top stacks
        var (tax, _, _) = target.UnrealAxes();
        float across = Mathf.Abs(edge.Out.Dot(tax)) > 0.7f ? target.Size.X : target.Size.Y;
        if (DistToEdge(aimMeasure, edge) > Mathf.Min(80, across * 0.25f)) return false;
        if (target.PrefabId == ghost.PrefabId && inLine) { ghost.Yaw = target.Yaw; ghost.Pitch = target.Pitch; ghost.Roll = target.Roll; }
        var mine = TopEdges(ghost).OrderBy(e => e.Out.Dot(edge.Out)).First();
        if (mine.Out.Dot(edge.Out) > -0.8f) return false;   // turned too differently to meet
        ghost.Position += edge.At - mine.At;
        var along = edge.Out.Cross(new Vector3(0, 0, 1)).Normalized();
        _snapEdge = (edge.At - along * edge.Half, edge.At + along * edge.Half);
        return true;
    }

    /// <summary>
    /// Corner snapping (walls at 90° kept a small gap, and gaps let water out): the held piece is turned
    /// 90° to the target and the crosshair is near one of the target's ends (anywhere up its height). The held piece then
    /// butts against the target's side, on the side the crosshair is: its end touches that side face, its outer face is
    /// flush with the target's end face, the bottoms line up. No gap, no overlap. True when it snapped.
    /// </summary>
    bool SnapToCorner(PlacedObject ghost, PlacedObject target, Vector3 aimUu)
    {
        var (tx, ty, tz) = target.UnrealAxes();
        var (gx, _, gz) = ghost.UnrealAxes();
        if (tz.Z < 0.995f || gz.Z < 0.995f || Mathf.Abs(gx.Dot(tx)) > 0.2f) return false;   // both upright (a tilted ramp continues instead), turned 90°
        float hxT = target.Size.X / 2, hyT = target.Size.Y / 2, hzT = target.Size.Z / 2;
        float hxG = ghost.Size.X / 2, hyG = ghost.Size.Y / 2, hzG = ghost.Size.Z / 2;
        if (hxT < hyT * 1.5f) return false;   // the target needs a length to have ends (a wall, not a square block)
        var rel = aimUu - target.Position;
        float along = rel.Dot(tx);
        if (Mathf.Abs(along) > hxT + 20 || hxT - Mathf.Abs(along) > Mathf.Min(80, target.Size.X * 0.25f)) return false;
        float e = along >= 0 ? 1 : -1;
        float s = rel.Dot(ty) >= 0 ? 1 : -1;
        ghost.Position = target.Position + tx * (e * (hxT - hyG)) + ty * (s * (hyT + hxG)) + tz * (hzG - hzT);
        var corner = target.Position + tx * (e * hxT) + ty * (s * hyT);
        _snapEdge = (corner - tz * hzT, corner + tz * hzT);   // the corner where they meet, drawn yellow
        return true;
    }

    /// <summary>
    /// Face snapping: aimed at a side or the bottom of an upright box piece, the held piece (upright too) sits flush
    /// against that face, turned like the target (in 90° steps of its own turn; the same prefab takes the same turn).
    /// Along the face it follows the aimed point in 0.5 m steps from the target's edge, or in whole pieces where both
    /// have the same size, so blocks line up with blocks at any height and along any wall. True when it snapped.
    /// </summary>
    bool SnapToFace(PlacedObject ghost, PlacedObject target, Vector3 hit, Vector3 normal)
    {
        static bool Upright(PlacedObject o) => Mathf.Abs(o.Pitch) < 0.01f && Mathf.Abs(o.Roll) < 0.01f;
        if (!Upright(target) || !Upright(ghost)) return false;
        var (tx, ty, tz) = target.UnrealAxes();
        var axes = new[] { tx, ty, tz };
        int k = 0;
        for (int j = 1; j < 3; j++) if (Mathf.Abs(normal.Dot(axes[j])) > Mathf.Abs(normal.Dot(axes[k]))) k = j;
        float sg = Mathf.Sign(normal.Dot(axes[k]));
        if (k == 2 && sg > 0) return false;   // the top: stacking and edge snapping handle it
        int quarter = Mathf.RoundToInt(Wrap(ghost.Yaw - target.Yaw) / 90f);
        ghost.Yaw = Wrap(target.Yaw + quarter * 90);
        if (!OnWaterGridShape(ghost) && _template != null) ghost.Size = _template.Size;   // the water grid sizes only pieces in 90° steps
        bool swap = Mathf.PosMod(quarter, 2) == 1;
        var gh = (swap ? new Vector3(ghost.Size.Y, ghost.Size.X, ghost.Size.Z) : ghost.Size) / 2;   // in the target's axes
        var th = target.Size / 2;
        var c = target.Position + target.TurnedOffset();
        var rel = hit - c;
        var local = new Vector3(rel.Dot(tx), rel.Dot(ty), rel.Dot(tz));
        var centre = Vector3.Zero;
        for (int j = 0; j < 3; j++)
        {
            if (j == k) { centre[j] = sg * (th[j] + gh[j]); continue; }
            float min = local[j] - gh[j];
            if (_snap)
            {
                // whole pieces for the same size, else 45 cm (3 water grid cells: 50 cm steps left pieces off the grid)
                float step = Mathf.Abs(gh[j] - th[j]) < 0.5f ? 2 * th[j] : 3 * WaterGrid;
                min = -th[j] + Mathf.Round((min + th[j]) / step) * step;
            }
            centre[j] = min + gh[j];
        }
        var world = c + tx * centre.X + ty * centre.Y + tz * centre.Z;
        ghost.Position = world - ghost.TurnedOffset();
        var contact = c + axes[k] * (sg * th[k]) + (world - c - axes[k] * centre[k]);
        int a1 = k == 2 ? 0 : 2;   // a line along the contact face: upright on sides, along X under the target
        _snapEdge = (contact - axes[a1] * gh[a1], contact + axes[a1] * gh[a1]);
        return true;
    }

    /// <summary>
    /// Aimed at the ground beside an upright box piece (PO: blocks did not line up): the held piece, upright and turned
    /// the same way in 90° steps, standing on the same level, moves flush against the nearest side when it overlaps the
    /// piece or leaves a gap of less than half its own size. Pieces of the same size also line up in a row. True when it snapped.
    /// </summary>
    bool SnapBesidePiece(PlacedObject ghost)
    {
        static bool Upright(PlacedObject o) => Mathf.Abs(o.Pitch) < 0.01f && Mathf.Abs(o.Roll) < 0.01f;
        if (!_snap || !IsPiece(ghost) || !Upright(ghost)) return false;
        var gc = ghost.Position + ghost.TurnedOffset();
        float gBottom = gc.Z - ghost.Size.Z / 2;
        PlacedObject best = null; Vector3 bestPos = default; float bestMove = float.MaxValue; int bestAxis = 0; float bestSide = 0;
        foreach (var t in _objects.Objects)
        {
            if (t == ghost || !IsPiece(t) || !Upright(t)) continue;
            int quarter = Mathf.RoundToInt(Wrap(ghost.Yaw - t.Yaw) / 90f);
            if (Mathf.Abs(Wrap(ghost.Yaw - t.Yaw) - quarter * 90) > 0.5f) continue;   // turned differently
            var tc = t.Position + t.TurnedOffset();
            if (Mathf.Abs(tc.Z - t.Size.Z / 2 - gBottom) > 5) continue;   // not standing on the same level
            var (tx, ty, _) = t.UnrealAxes();
            bool swap = Mathf.PosMod(quarter, 2) == 1;
            float ghx = (swap ? ghost.Size.Y : ghost.Size.X) / 2, ghy = (swap ? ghost.Size.X : ghost.Size.Y) / 2;
            float thx = t.Size.X / 2, thy = t.Size.Y / 2;
            var rel = gc - tc;
            float lx = rel.Dot(tx), ly = rel.Dot(ty);
            for (int axis = 0; axis < 2; axis++)
            {
                float along = axis == 0 ? lx : ly, across = axis == 0 ? ly : lx;
                float th = axis == 0 ? thx : thy, gh = axis == 0 ? ghx : ghy;
                float thAcross = axis == 0 ? thy : thx, ghAcross = axis == 0 ? ghy : ghx;
                if (Mathf.Abs(across) >= thAcross + ghAcross) continue;   // beside it, not in front of this side
                float gap = Mathf.Abs(along) - (th + gh);
                if (gap > gh || gap < -gh * 1.5f) continue;   // too far away, or mostly inside it
                float side = along >= 0 ? 1 : -1;
                float newAlong = side * (th + gh);
                // the same size in line: centred on the piece's row; otherwise keep the aimed spot across
                float newAcross = Mathf.Abs(thAcross - ghAcross) < 0.5f && Mathf.Abs(across) < thAcross ? 0 : across;
                var off = axis == 0 ? tx * newAlong + ty * newAcross : ty * newAlong + tx * newAcross;
                var pos = tc + off;
                float move = (pos - gc).Length();
                if (move < bestMove) { bestMove = move; best = t; bestPos = pos; bestAxis = axis; bestSide = side; }
            }
        }
        if (best == null) return false;
        ghost.Yaw = Wrap(best.Yaw + Mathf.RoundToInt(Wrap(ghost.Yaw - best.Yaw) / 90f) * 90);
        ghost.Position = new Vector3(bestPos.X, bestPos.Y, ghost.Position.Z) - ghost.TurnedOffset() with { Z = 0 };
        var (bx, by, bz) = best.UnrealAxes();
        var n = bestAxis == 0 ? bx : by;
        var bc = best.Position + best.TurnedOffset();
        float bh = (bestAxis == 0 ? best.Size.X : best.Size.Y) / 2;
        var contact = new Vector3(bestPos.X, bestPos.Y, bc.Z) - n * ((bestPos - bc).Dot(n) - bestSide * bh);
        _snapEdge = (contact - bz * best.Size.Z / 2, contact + bz * best.Size.Z / 2);
        return true;
    }

    static float DistToEdge(Vector3 p, (Vector3 At, Vector3 Out, float Half) e)
    {
        var along = e.Out.Cross(new Vector3(0, 0, 1));
        if (along.LengthSquared() < 1e-4f) return p.DistanceTo(e.At);
        along = along.Normalized();
        float t = Mathf.Clamp((p - e.At).Dot(along), -e.Half, e.Half);
        return p.DistanceTo(e.At + along * t);
    }

    /// <summary>The target edge a held piece snapped to (drawn highlighted), null when it did not snap.</summary>
    (Vector3 A, Vector3 B)? _snapEdge;

    // zoop: hold left while placing a building piece and pull
    PlacedObject _zoopStart;
    List<PlacedObject> _zoopRow;
    int _zoopAxis = -1;   // -1 none yet, 0 along the piece's X (width), 1 Y (depth), 2 Z (height)
    int _zoopCount;       // pieces added after the first (signed), kept until the pull clearly passes the next step
    const float ZoopSwitchPx = 48;      // another axis takes over only when its line passes this much closer to the cursor
    const float ZoopStart = 1.1f;       // pull (in pieces from the first one's middle) that adds the first copy on a lying axis
    const float ZoopStartUp = 1.4f;     // the same upwards: stacking needs a clear pull, not a slightly raised aim
    const float ZoopSwitchPull = 1.6f;  // an axis that takes over from another must be pulled this far
    const float ZoopPxPerPiece = 25;   // screen pixels of cursor travel per extra piece, at least
    const float ZoopStepKeep = 0.25f;   // the row grows or shrinks only this far past a step (no flicker at the edge)

    bool CanZoop => _template != null && IsPiece(_template);

    void StartZoop()
    {
        if (_ghost == null) { ShowStatus("Aim at the ground to place it."); return; }
        _zoopStart = _ghost.Clone();
        _zoopAxis = -1; _zoopCount = 0;
        _zoopRow = new List<PlacedObject> { _zoopStart.Clone() };
        _zoopStartMs = Time.GetTicksMsec();
    }

    ulong _zoopStartMs;
    bool? _testZoopNow;   // test runs: skip the hold time
    const ulong ZoopDelayMs = 300;   // a row only after holding this long: a quick click places exactly one piece

    /// <summary>
    /// The row from the press point towards the cursor, along the piece's width, depth or height (ramps climb), in pieces:
    /// for the lying axes where the cursor meets the ground plane under the first piece, for the upright one the point of
    /// its line closest to the cursor ray. The axis whose line passes
    /// nearest the cursor on screen wins, among those pulled at least 60% into the next piece. It is not locked: another
    /// axis takes over once its line is clearly closer, so a wrong first pull never sticks.
    /// </summary>
    void UpdateZoop()
    {
        if (_zoopStart == null) return;
        if (Time.GetTicksMsec() - _zoopStartMs < ZoopDelayMs && _testZoopNow != true)
        {   // too soon for a row: just the one piece
            _zoopRow = new List<PlacedObject> { _zoopStart.Clone() }; _zoopCount = 0; _zoopAxis = -1;
            _objects.ShowGhosts(_zoopRow, true);
            _placeHint = "Hold and pull along the width, the depth or up for a row, or let go for one";
            return;
        }
        var s = _zoopStart;
        var (ax, ay, az) = s.UnrealAxes();
        var steps = new[] { ax * s.Size.X, ay * s.Size.Y, az * s.Size.Z };
        var at = AimPoint();
        var o = _camera.ProjectRayOrigin(at); var r = _camera.ProjectRayNormal(at);
        var rayFrom = new Vector3(o.X * 100, o.Z * 100, o.Y * 100);
        var rayDir = new Vector3(r.X, r.Z, r.Y);
        var pieces = new float[3]; var px = new float[3];
        float bottom = s.Position.Z - s.Size.Z / 2;
        Vector3? onPlane = rayDir.Z < -1e-4f ? rayFrom + rayDir * ((bottom - rayFrom.Z) / rayDir.Z) : null;
        for (int k = 0; k < 3; k++)
        {
            pieces[k] = 0; px[k] = float.MaxValue;
            var flat = steps[k] with { Z = 0 };
            Vector3 p;
            if (flat.Length() > 0.7f * steps[k].Length())
            {   // lying axis: looking along the row, where the cursor meets the ground; looking across it, the point of the
                // row's line nearest the cursor ray (there an aim a little higher or lower moves the ground point by
                // metres, which made the row jump); in between a blend of the two
                float? tPlane = onPlane is Vector3 hitP ? (hitP - s.Position).Dot(flat) / flat.LengthSquared() : null;
                float? tLine = RayLineParam(rayFrom, rayDir, s.Position with { Z = bottom }, flat);   // the row's foot, like the ground point
                var viewFlat = rayDir with { Z = 0 };
                float across = viewFlat.LengthSquared() < 1e-6f ? 0 : Mathf.Clamp((viewFlat.Normalized().Cross(flat.Normalized()).Length() - 0.35f) / 0.3f, 0, 1);
                across *= Mathf.Clamp((0.85f - Mathf.Abs(rayDir.Normalized().Z)) / 0.35f, 0, 1);   // steep views: the ground is steady
                if (tPlane is not float tp && tLine is not float) continue;
                float t = tPlane is not float a ? tLine.Value : tLine is not float b ? a : Mathf.Lerp(a, b, across);
                pieces[k] = t;
                p = s.Position with { Z = bottom } + flat * t;
            }
            else
            {   // upright axis: not while looking nearly along it (straight down), where its nearest point runs off to infinity
                if (Mathf.Abs(rayDir.Normalized().Dot(steps[k].Normalized())) > 0.9f) continue;
                if (RayLineParam(rayFrom, rayDir, s.Position, steps[k]) is not float t) continue;
                pieces[k] = t;
                p = s.Position + steps[k] * t;
            }
            if (Behind(p)) { pieces[k] = 0; continue; }
            px[k] = Screen(p).DistanceTo(at);
        }
        // an axis counts once pulled past its start (more for upwards); while one is active, another must be pulled
        // further and pass clearly closer to the cursor to take over, so small hand movements keep the row as it is
        float Start(int k) => steps[k].Normalized().Z is var up && Mathf.Abs(up) > 0.7f ? ZoopStartUp : ZoopStart;
        bool active = _zoopAxis >= 0 && Mathf.Abs(pieces[_zoopAxis]) >= Start(_zoopAxis) - ZoopStepKeep;
        int best = -1;
        for (int k = 0; k < 3; k++)
        {
            if (Mathf.Abs(pieces[k]) < (active && k != _zoopAxis ? Mathf.Max(ZoopSwitchPull, Start(k)) : Start(k))) continue;
            if (best < 0 || px[k] < px[best]) best = k;
        }
        if (active && (best < 0 || px[_zoopAxis] <= px[best] + ZoopSwitchPx)) best = _zoopAxis;
        if (best != _zoopAxis) _zoopCount = 0;
        _zoopAxis = best;
        int n = 0;
        if (best >= 0)
        {
            float pull = Mathf.Abs(pieces[best]);
            // the first copy at the axis's start pull, then one more each time the pull is 10% into the next piece
            int raw = pull < Start(best) ? 0 : Mathf.Max(1, (int)Mathf.Floor(pull - 0.1f));
            int keep = Mathf.Abs(_zoopCount);
            // hold the current count until the pull is clearly past the next (or previous) step
            if (Mathf.Sign(pieces[best]) == Mathf.Sign(_zoopCount) && keep > 0 && Mathf.Abs(raw - keep) == 1)
            {
                float edge = raw > keep ? keep + 1.1f : keep == 1 ? Start(best) : keep + 0.1f;   // the pull where raw changed
                if (Mathf.Abs(pull - edge) < ZoopStepKeep) raw = keep;
            }
            // looking along an axis (a wall's thin depth seen from its broad side) a few pixels cover metres of ground:
            // never more pieces than the cursor has moved on screen allows
            if (!Behind(s.Position)) raw = Mathf.Min(raw, (int)(Screen(s.Position).DistanceTo(at) / ZoopPxPerPiece));
            n = Mathf.Clamp((int)Mathf.Sign(pieces[best]) * Mathf.Max(raw, 0), -19, 19);
        }
        _zoopCount = n;
        _zoopRow = new List<PlacedObject>();
        for (int i = 0; i <= Mathf.Abs(n); i++)
        {
            var c = s.Clone();
            c.Position = s.Position + steps[Math.Max(best, 0)] * (n < 0 ? -i : i);
            _zoopRow.Add(c);
        }
        _objects.ShowGhosts(_zoopRow, true);
        string dir = best switch { 0 => "along its width", 1 => "along its depth", 2 => "upwards", _ => "" };
        _placeHint = _zoopRow.Count > 1 ? $"Zoop: {_zoopRow.Count} pieces {dir}, let go to place" : "Pull along the width, the depth or up for a row, or let go for one";
    }

    /// <summary>Where along the line p + t·u (t in units of u) the ray from + s·dir passes closest, for s &gt; 0;
    /// null when the two are nearly parallel or the closest point lies behind the ray's start.</summary>
    static float? RayLineParam(Vector3 from, Vector3 dir, Vector3 p, Vector3 u)
    {
        var w0 = from - p;
        float a = dir.Dot(dir), b = dir.Dot(u), c = u.Dot(u), d = dir.Dot(w0), e = u.Dot(w0);
        float denom = a * c - b * b;
        if (c < 1e-3f || denom < 1e-4f * a * c) return null;
        float sRay = (b * e - c * d) / denom;
        if (sRay <= 0) return null;
        return (a * e - b * d) / denom;
    }

    void EndZoop()
    {
        if (_zoopStart == null) return;
        var row = _zoopRow ?? new List<PlacedObject>();
        _zoopStart = null; _zoopRow = null;
        if (row.Count == 0) return;
        Remember();
        _objects.Objects.AddRange(row.Select(o => o.Clone()));
        _objects.Rebuild();
        ShowStatus(row.Count > 1 ? $"Placed {row.Count} pieces in a row." : "");
        ObjectsChanged();
    }
}
