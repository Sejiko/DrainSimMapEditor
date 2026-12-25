using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// The forgiving half of snapping, for building pieces with Snap on. The direct rules (EditorScreen.Snapping.cs) need the
/// crosshair on the right spot of a piece; these cover the misses, measured with `--test-snap-feel`: aimed just past a
/// piece (the ghost ran off to the ground far behind it), on the ground near a piece turned another way, on a slab's edge
/// with a wall in hand (it hung down into the ground), and a place where the piece would stick into another one.
/// Holding Alt while placing turns Snap the other way round (The Sims 4's key for it; Ctrl + wheel is the hotbar, and Ctrl stops the flight).
/// </summary>
public partial class EditorScreen
{
    const float MagnetGap = 60;        // a gap up to this closes (or half the held piece, if that is more)
    float MagnetDetent => _keepTurn ? 30 : 45;     // along a side: this close to flush ends (or the middle) goes there (a moved piece: less, it should not hop about)
    const float MagnetFar = 250;       // the aim runs this far past a piece before the near miss counts for the piece
    const float MagnetDepth = 3000;    // near misses only this close to the camera

    static bool IsUpright(PlacedObject o) => Mathf.Abs(o.Pitch) < 0.01f && Mathf.Abs(o.Roll) < 0.01f;
    static Vector3 Centre(PlacedObject o) => o.Position + o.TurnedOffset();

    /// <summary>Turned by the user to an angle of its own (not a quarter turn, not following the view): that turn is kept.</summary>
    bool HandTurned(PlacedObject g) => _followYaw == null && Mathf.Abs(Mathf.Wrap(g.Yaw, -45, 45)) > 0.5f;

    /// <summary>Turn the held piece to the target's nearest quarter turn, with its own size again (the water grid only
    /// sizes pieces in 90° steps). False when it keeps a turn of its own that does not match.</summary>
    bool TurnAlong(PlacedObject g, PlacedObject t)
    {
        float d = Wrap(g.Yaw - t.Yaw);
        float q = Mathf.Round(d / 90f) * 90;
        if (Mathf.Abs(d - q) < 0.01f) return true;
        if (_keepTurn || Mathf.Abs(d - q) > 0.5f && HandTurned(g)) return false;
        var c = Centre(g);
        g.Yaw = Wrap(t.Yaw + q);
        if (!OnWaterGridShape(g) && _template != null) g.Size = _template.Size;
        g.Position = c - g.TurnedOffset();
        return true;
    }

    /// <summary>A spot along a side of half length th, for a piece of half length gh: flush with either end or in the middle
    /// (playtest 5) when it is close to that; else as aimed.</summary>
    float Detent(float at, float th, float gh)
    {
        float end = th - gh;
        if (Mathf.Abs(end) < 0.5f) return Mathf.Abs(at) < (_keepTurn ? MagnetDetent : Mathf.Max(MagnetDetent, th)) ? 0 : at;   // (moving along a wall of the same length does not stick to it)
        float near = Mathf.Abs(at - end) < Mathf.Abs(at + end) ? end : -end;
        if (Mathf.Abs(at) < Mathf.Abs(at - near)) near = 0;
        return Mathf.Abs(at - near) <= MagnetDetent ? near : at;
    }

    /// <summary>Put the piece flush against one side of an upright target: `along` on the target's axis (0 X, 1 Y), `side`
    /// +1 / -1, `at` the spot along the side. Keeps the height.</summary>
    void PutBeside(PlacedObject g, PlacedObject t, int axis, float side, float at)
    {
        var (tx, ty, tz) = t.UnrealAxes();
        var n = axis == 0 ? tx : ty; var m = axis == 0 ? ty : tx;
        float th = (axis == 0 ? t.Size.X : t.Size.Y) / 2;
        float z = g.Position.Z;
        var tc = Centre(t);
        var c = tc + n * (side * (th + HalfExtentAlong(g, n))) + m * at;
        g.Position = (c - g.TurnedOffset()) with { Z = z };
        if (OnWaterGrid(t)) AlignToWaterGrid(g, size: false);
        var face = tc + n * (side * th) + m * at;
        _snapEdge = (face - tz * t.Size.Z / 2, face + tz * t.Size.Z / 2);
    }

    /// <summary>The held piece's top edge that faces the given one meets it (slabs level, a ramp going on from it). A ramp
    /// whose middle would be under the ground from there is turned round and climbs instead (a foot that only sinks in is
    /// the way down to the ground); along a side it stands on the ground.</summary>
    void MeetEdge(PlacedObject g, (Vector3 At, Vector3 Out, float Half) edge)
    {
        void Meet() => g.Position += edge.At - TopEdges(g).OrderBy(e => e.Out.Dot(edge.Out)).First().At;
        float Buried() => (float)GroundAt(g.Position.X, g.Position.Y) - (g.Position.Z - g.HalfHeightUu());
        Meet();
        if (IsUpright(g) || Buried() < g.HalfHeightUu()) return;
        g.Yaw = Wrap(g.Yaw + 180); Meet();
        if (Buried() is var deep and > 5) g.Position += new Vector3(0, 0, deep);
    }

    /// <summary>
    /// Aimed at the ground near an upright piece: the held piece moves flush against the nearest side when it overlaps the
    /// piece or leaves a small gap, turned along with it, its ends lined up when they are close to that. True when it snapped.
    /// </summary>
    bool SnapBesidePiece(PlacedObject ghost)
    {
        if (!_snap || !IsPiece(ghost)) return false;
        var gc = Centre(ghost);
        float gLow = ghost.Position.Z - ghost.HalfHeightUu(), gHigh = gLow + 2 * HalfExtentAlong(ghost, Vector3.Back);
        float reach = (ghost.Size.X + ghost.Size.Y) / 2 + MagnetGap;
        PlacedObject best = null, bestTurned = null; int bestAxis = 0; float bestSide = 0, bestAt = 0, bestMove = float.MaxValue;
        foreach (var t in _objects.Objects)
        {
            if (t == ghost || _snapSkip?.Contains(t) == true || !IsPiece(t) || !IsUpright(t)) continue;
            var tc = Centre(t);
            if (new Vector2(tc.X - gc.X, tc.Y - gc.Y).Length() > reach + (t.Size.X + t.Size.Y) / 2) continue;
            float tLow = tc.Z - t.Size.Z / 2;
            if (Mathf.Min(gHigh, tLow + t.Size.Z) - Mathf.Max(gLow, tLow) < 5) continue;   // above or below it, not beside
            var g = ghost.Clone();
            if (!TurnAlong(g, t)) continue;
            var (tx, ty, _) = t.UnrealAxes();
            var rel = gc - tc;
            for (int axis = 0; axis < 2; axis++)
            {
                var n = axis == 0 ? tx : ty; var m = axis == 0 ? ty : tx;
                float th = (axis == 0 ? t.Size.X : t.Size.Y) / 2, thA = (axis == 0 ? t.Size.Y : t.Size.X) / 2;
                float gh = HalfExtentAlong(g, n), ghA = HalfExtentAlong(g, m);
                float along = rel.Dot(n), at = rel.Dot(m);
                float past = Mathf.Abs(at) - (thA + ghA);
                if (past > (_keepTurn ? 0 : MagnetGap / 2)) continue;   // not in front of this side
                float gap = Mathf.Abs(along) - (th + gh);   // (under 0: it sticks into it that far)
                if (_keepTurn && (gap > MagnetDetent || gap < (_moveFree ? -MagnetDetent : -MagnetGap))) continue;   // moved, not placed: only a short way (playtest 4: thrown 2 m aside)
                if (gap > Mathf.Max(gh, MagnetGap)) continue;
                float side = along >= 0 ? 1 : -1;
                float to = past >= 0 ? Mathf.Sign(at) * Mathf.Abs(thA - ghA) : Detent(at, thA, ghA);   // off its corner: in line with that end
                float move = Mathf.Abs(gap) + Mathf.Abs(to - at) * 0.5f;
                if (Mathf.Abs(at) - thA > Mathf.Abs(along) - th) move += 1000;   // aimed past the other side (a wall's end): that side goes first
                if (move < bestMove) { bestMove = move; best = t; bestTurned = g; bestAxis = axis; bestSide = side; bestAt = to; }
            }
        }
        if (best == null) return false;
        ghost.Yaw = bestTurned.Yaw; ghost.Size = bestTurned.Size;
        PutBeside(ghost, best, bestAxis, bestSide, bestAt);
        // held in the air: half way up the side too (not one standing on the ground, that stays there)
        if (_moveFree && _keepTurn && IsUpright(ghost) && Centre(best).Z - Centre(ghost).Z is var up && Mathf.Abs(up) <= MagnetDetent
            && gLow - GroundAt(ghost.Position.X, ghost.Position.Y) > 2) ghost.Position += new Vector3(0, 0, up);
        if (!IsUpright(ghost))
        {   // a ramp that ends about level with the piece's top: exactly level
            var (bx, by, _) = best.UnrealAxes(); var n = (bestAxis == 0 ? bx : by) * bestSide;
            var end = TopEdges(ghost).OrderBy(e => e.Out.Dot(n)).First();
            float lift = Centre(best).Z + best.Size.Z / 2 - end.At.Z;
            if (end.Out.Dot(n) < -0.8f && Mathf.Abs(lift) < 25) ghost.Position += new Vector3(0, 0, lift);
        }
        return true;
    }

    /// <summary>
    /// Aimed at the level top of a piece with a taller piece in hand (a wall on a floor slab): it stands on that top, its
    /// sides flush with the top's edges when they are close. (It hung from the edge like a slab does, down into the ground.)
    /// </summary>
    bool StandOnTop(PlacedObject g, PlacedObject t, Vector3 aim)
    {
        if (!_snap || !IsPiece(g) || !IsPiece(t) || !IsUpright(g) || !IsUpright(t)) return false;
        var tc = Centre(t);
        float top = tc.Z + t.Size.Z / 2;
        bool slab = IsSlab(g) && !IsSlab(t);   // a floor on a block (playtest 4): on it, near its edge it goes on from that edge
        if (aim.Z < top - 2 || g.Size.Z <= t.Size.Z + 1 && !slab || !TurnAlong(g, t)) return false;
        var (tx, ty, _) = t.UnrealAxes();
        var rel = aim - tc;
        float ax = rel.Dot(tx), ay = rel.Dot(ty);
        if (slab && !_keepTurn && (Mathf.Abs(ax) > t.Size.X / 2 - Mathf.Min(80, t.Size.X * 0.25f) || Mathf.Abs(ay) > t.Size.Y / 2 - Mathf.Min(80, t.Size.Y * 0.25f))) return false;
        float x = Detent(ax, t.Size.X / 2, HalfExtentAlong(g, tx)), y = Detent(ay, t.Size.Y / 2, HalfExtentAlong(g, ty));
        if (slab && Mathf.Abs(ax) < Mathf.Min(80, t.Size.X * 0.25f + 1)) x = 0;
        if (slab && Mathf.Abs(ay) < Mathf.Min(80, t.Size.Y * 0.25f + 1)) y = 0;
        g.Position = tc + tx * x + ty * y - g.TurnedOffset();
        g.Position = g.Position with { Z = top + g.HalfHeightUu() };
        if (OnWaterGrid(t) && !(slab && x == 0 && y == 0)) AlignToWaterGrid(g, size: false);
        if (x != ax && x != 0 || y != ay && y != 0)
        {   // the edge it lines up with (snapped to the middle one way hid the edge the other way: side walls were pushed off the floor)
            bool alongX = y != ay && y != 0;
            var e = tc + (alongX ? ty * (Mathf.Sign(y) * t.Size.Y / 2) : tx * (Mathf.Sign(x) * t.Size.X / 2)) + new Vector3(0, 0, t.Size.Z / 2);
            var d = alongX ? tx * t.Size.X / 2 : ty * t.Size.Y / 2;
            _snapEdge = (e - d, e + d); _onSlabEdge = true;
        }
        return true;
    }

    /// <summary>A piece held in the air and set on another one's top: its sides go flush with the top's sides (or its middle over
    /// the middle) where they are close; else it stays where it is held.</summary>
    bool LineUpOn(PlacedObject g, PlacedObject t)
    {
        if (!IsUpright(g) || !TurnAlong(g, t)) return false;
        var (tx, ty, _) = t.UnrealAxes(); var rel = Centre(g) - Centre(t); var by = Vector3.Zero;
        foreach (var (n, th) in new[] { (tx, t.Size.X / 2), (ty, t.Size.Y / 2) })
        {
            float at = rel.Dot(n), gh = HalfExtentAlong(g, n);
            float near = new[] { 0, th - gh, gh - th }.OrderBy(x => Mathf.Abs(x - at)).First();
            if (Mathf.Abs(near - at) <= MagnetDetent) by += n * (near - at);
        }
        g.Position += by;
        return true;
    }

    /// <summary>
    /// Round 3, 4: a slab (floor, roof) aimed at a wall's top lies on the wall, its edge flush with the wall's outer side. It
    /// reaches to the side where more walls carry it, else to the side of the top the crosshair is on. (It hung beside the
    /// wall, level with its top.)
    /// </summary>
    bool LieOnWall(PlacedObject g, PlacedObject t, Vector3 aim)
    {
        if (!_snap || !IsPiece(g) || !IsPiece(t) || !IsUpright(g) || !IsUpright(t)) return false;
        float thin = Mathf.Min(t.Size.X, t.Size.Y);
        if (g.Size.Z > 0.4f * Mathf.Min(g.Size.X, g.Size.Y) || thin > 61 || t.Size.Z < 2 * thin || Mathf.Min(g.Size.X, g.Size.Y) <= thin) return false;
        var tc = Centre(t); float top = tc.Z + t.Size.Z / 2;
        if (aim.Z < top - 2 || !TurnAlong(g, t)) return false;
        var (tx, ty, _) = t.UnrealAxes();
        var (n, m) = t.Size.X <= t.Size.Y ? (tx, ty) : (ty, tx);   // across the wall, along it
        float gn = HalfExtentAlong(g, n), gm = HalfExtentAlong(g, m);
        var rel = aim - tc;
        float along = Detent(rel.Dot(m), Mathf.Max(t.Size.X, t.Size.Y) / 2, gm);
        Vector3 At(float side) => tc + n * (side * (gn - thin / 2)) + m * along;
        int Carried(float side) => _objects.Objects.Count(o => o != t && _snapSkip?.Contains(o) != true && IsPiece(o) && IsUpright(o) && !o.Hidden && Mathf.Abs(Centre(o).Z + o.Size.Z / 2 - top) < 3
            && (Centre(o) - At(side)) is var d && Mathf.Abs(d.Dot(n)) < gn + 5 && Mathf.Abs(d.Dot(m)) < gm + 5);
        int plus = Carried(1), minus = Carried(-1);
        float s = plus != minus ? plus > minus ? 1 : -1 : rel.Dot(n) >= 0 ? 1 : -1;
        g.Position = At(s) - g.TurnedOffset();
        g.Position = g.Position with { Z = top + g.HalfHeightUu() };
        if (OnWaterGrid(t)) AlignToWaterGrid(g, size: false);
        var e = tc - n * (s * thin / 2) + m * along + new Vector3(0, 0, t.Size.Z / 2);
        _snapEdge = (e - m * gm, e + m * gm);
        return true;
    }

    /// <summary>Distance (uu) from a point to an upright or turned box piece, and the point in the box's own axes.</summary>
    static (float Dist, Vector3 Local) ToBox(PlacedObject t, Vector3 p)
    {
        var (tx, ty, tz) = t.UnrealAxes();
        var r = p - Centre(t);
        var l = new Vector3(r.Dot(tx), r.Dot(ty), r.Dot(tz));
        var o = (l.Abs() - t.Size / 2).Max(Vector3.Zero);
        return (o.Length(), l);
    }

    /// <summary>
    /// The crosshair just misses a piece and points at something far behind it (or the sky): the piece it missed, and the
    /// point of the aim ray nearest to it. Null when the aimed surface is near the piece (then the surface counts), or
    /// another object is aimed at.
    /// </summary>
    (PlacedObject Target, Vector3 Near)? NearMiss(Vector2 at, Vector3? hit)
    {
        if (!_snap) return null;
        var o = _camera.ProjectRayOrigin(at); var r = _camera.ProjectRayNormal(at);
        var from = new Vector3(o.X * 100, o.Z * 100, o.Y * 100); var dir = new Vector3(r.X, r.Z, r.Y);
        float px = GetViewport().GetVisibleRect().Size.Y * 0.045f;
        // only the pieces the ray passes close by, and only when it ends far behind them: most frames stop here
        float perPx = 2 * Mathf.Tan(Mathf.DegToRad(_camera.Fov) / 2) / GetViewport().GetVisibleRect().Size.Y;
        var close = new List<PlacedObject>();
        foreach (var t in _objects.Objects)
        {
            if (!IsPiece(t) || !IsUpright(t)) continue;
            var d = Centre(t) - from; float along = d.Dot(dir), size = t.Size.Length() / 2;
            if (along < -size || along - size > MagnetDepth || (d - dir * along).Length() > size + px * perPx * (Mathf.Max(along, 0) + size)) continue;
            if (hit is Vector3 h0 && ToBox(t, h0).Dist < MagnetFar) continue;
            close.Add(t);
        }
        if (close.Count == 0 || PickObject(at) != null) return null;
        for (int ring = 1; ring <= 3; ring++)
        {
            PlacedObject best = null; float bestT = MagnetDepth; Vector3 near = default;
            for (int i = 0; i < 8; i++)
            {
                var s = at + Vector2.FromAngle(i * Mathf.Tau / 8) * (px * ring / 3);
                if (SurfaceAt(s) is not Vector3 sp || sp.DistanceTo(from) > MagnetDepth) continue;
                var t = close.Find(c => ToBox(c, sp).Dist < 2);
                if (t == null || t == best) continue;
                // the ray's point nearest the box (the distance along a line to a box has one minimum)
                float a = 0, b = MagnetDepth;
                for (int k = 0; k < 40; k++)
                {
                    float m1 = a + (b - a) / 3, m2 = b - (b - a) / 3;
                    if (ToBox(t, from + dir * m1).Dist < ToBox(t, from + dir * m2).Dist) b = m2; else a = m1;
                }
                float d = (a + b) / 2;
                if (hit is Vector3 h && h.DistanceTo(from) < d + MagnetFar) continue;
                if (d < bestT) { bestT = d; best = t; near = from + dir * d; }
            }
            if (best != null) return (best, near);
        }
        return null;
    }

    /// <summary>Place against a piece the crosshair just missed: past its end, beside that end; over its top, on it; past the
    /// edge of a slab, on from that edge (a slab level with it, a taller piece standing on the edge).</summary>
    bool SnapToMissed(PlacedObject g, PlacedObject t, Vector3 near)
    {
        if (!IsPiece(g) || !TurnAlong(g, t)) return false;
        var l = ToBox(t, near).Local;
        var over = l.Abs() - t.Size / 2;
        bool slab = t.Size.Z < 0.4f * Mathf.Min(t.Size.X, t.Size.Y);
        var tc = Centre(t); float top = tc.Z + t.Size.Z / 2;
        var (tx, ty, _) = t.UnrealAxes();
        int axis = over.X >= over.Y ? 0 : 1;
        bool above = l.Z > 0 && (slab ? g.Size.Z > t.Size.Z + 1 : over.Z > over[axis]);
        if (above && IsUpright(g))
        {
            var h = t.Size / 2;
            var p = tc + tx * Mathf.Clamp(l.X, -h.X, h.X) + ty * Mathf.Clamp(l.Y, -h.Y, h.Y);
            if (LieOnWall(g, t, p with { Z = top }) || StandOnTop(g, t, p with { Z = top })) return true;
            float x = Detent(l.X, h.X, HalfExtentAlong(g, tx)), y = Detent(l.Y, h.Y, HalfExtentAlong(g, ty));
            g.Position = tc + tx * Mathf.Clamp(x, -h.X, h.X) + ty * Mathf.Clamp(y, -h.Y, h.Y) - g.TurnedOffset();
            g.Position = g.Position with { Z = top + g.HalfHeightUu() };
            if (OnWaterGrid(t)) AlignToWaterGrid(g, size: false);
            return true;
        }
        float thA = (axis == 0 ? t.Size.Y : t.Size.X) / 2, ghA = HalfExtentAlong(g, axis == 0 ? ty : tx);
        PutBeside(g, t, axis, l[axis] >= 0 ? 1 : -1, Detent(l[1 - axis], thA, ghA));
        if (!IsUpright(g))
        {
            var side = (axis == 0 ? tx : ty) * (l[axis] >= 0 ? 1 : -1);
            MeetEdge(g, TopEdges(t).OrderBy(e => -e.Out.Dot(side)).First());
            return true;
        }
        float low = tc.Z - t.Size.Z / 2;
        if (slab || Mathf.Abs(g.Size.Z - t.Size.Z) < 1) g.Position = g.Position with { Z = top - (g.Size.Z - g.HalfHeightUu()) };   // level tops
        else { var c = Centre(g); g.Position = g.Position with { Z = SupportZ(c.X, c.Y, low + 25, null) + g.HalfHeightUu() }; }
        return true;
    }

    /// <summary>The held piece lines up with the edge of the slab it stands on (set by StandOnTop, for PushOut).</summary>
    bool _onSlabEdge;

    /// <summary>Two walls at right angles that share only the corner, no deeper than a wall is thick.</summary>
    static bool ShareCorner(PlacedObject g, PlacedObject t, float deepX, float deepY)
    {
        static float Thin(PlacedObject o) => Mathf.Min(o.Size.X, o.Size.Y);
        float thick = Mathf.Max(Thin(g), Thin(t)) + 1;
        return g.Size.Z > Thin(g) && t.Size.Z > Thin(t) && deepX <= thick && deepY <= thick;
    }

    /// <summary>Where the held piece would stick into others, it moves out sideways, the short way (a wall across the end of
    /// another, a slab laid between walls). It stays where it was when there is no free spot close by. On a slab's edge walls may share
    /// the corner: pushed out, the wall that closes a room stood beside the slab, in the air.</summary>
    void PushOut(PlacedObject g)
    {
        if (!_snap || !IsPiece(g) && FrontOf(g.PrefabId) == null || !IsUpright(g)) return;   // (furniture too: out of the wall behind it)
        var start = g.Position; var edge = _snapEdge;
        float reach = g.Size.Length() / 2;
        bool goesOn = GoesOn(g);
        for (int round = 0; round < 4; round++)
        {
            Vector3 push = default; float worst = 1;
            foreach (var t in _objects.Objects)
            {
                if (_snapSkip?.Contains(t) == true || !IsPiece(t) || !IsUpright(t)) continue;
                var tc = Centre(t); var d = Centre(g) - tc;
                if (goesOn && IsSlab(t) && tc.Z + t.Size.Z / 2 < Centre(g).Z - g.Size.Z / 2 + 61) continue;   // the floor its row stands in
                if (d.Length() > reach + t.Size.Length() / 2) continue;
                if ((g.Size.Z + t.Size.Z) / 2 - Mathf.Abs(d.Z) <= 1) continue;   // on top of it
                var (tx, ty, _) = t.UnrealAxes(); var (gx, gy, _) = g.UnrealAxes();
                float least = float.MaxValue; Vector3 way = default;
                foreach (var n in new[] { tx, ty, gx, gy })
                {
                    float deep = HalfExtentAlong(g, n) + HalfExtentAlong(t, n) - Mathf.Abs(d.Dot(n));
                    if (deep < least) { least = deep; way = n * (d.Dot(n) >= 0 ? deep : -deep); }
                }
                if (_onSlabEdge && ShareCorner(g, t, HalfExtentAlong(g, gx) + HalfExtentAlong(t, gx) - Mathf.Abs(d.Dot(gx)), HalfExtentAlong(g, gy) + HalfExtentAlong(t, gy) - Mathf.Abs(d.Dot(gy)))) continue;
                if (least > worst) { worst = least; push = way; }
            }
            if (worst <= 1) return;   // free
            if (_keepTurn && worst > MagnetGap) break;   // moved through it, not beside it
            g.Position += push;
            if ((g.Position - start).Length() > Mathf.Max(150, reach)) break;
        }
        g.Position = start; _snapEdge = edge;
    }
}
