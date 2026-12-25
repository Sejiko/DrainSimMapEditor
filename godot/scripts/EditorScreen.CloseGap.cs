using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>A wall that was taken out goes back in: where the held piece fits exactly between two others, in line with one of them,
/// aiming at that gap (or at the ground close to it) puts it there. The floor or dirt that reaches under the wall does not push it
/// out: it hopped aside or onto the floor's edge.</summary>
public partial class EditorScreen
{
    const float GapNear = 60, GapBehind = 250, GapFront = 200;   // uu: how far the aimed spot may lie beside the gap, behind it, and in front of it (on dirt that stands there)

    /// <summary>Placing: the held piece in the aimed gap, or null.</summary>
    PlacedObject InAimedGap(PlacedObject held, Vector2 at, Vector3? hit)
    {
        if (!_snap || !IsPiece(held) || !IsUpright(held) || IsSlab(held)) return null;
        var o = _camera.ProjectRayOrigin(at); var r = _camera.ProjectRayNormal(at);
        var from = new Vector3(o.X * 100, o.Z * 100, o.Y * 100); var dir = new Vector3(r.X, r.Z, r.Y);
        float end = hit is Vector3 h ? h.DistanceTo(from) : MagnetDepth;
        // the last wall of a room (it stands across the others): also aimed at their ends
        PlacedObject last = null; float lastAt = GapNear;
        foreach (var g in Closings(held, from, end + GapNear + held.Size.Length()))
        {
            float near = hit is Vector3 s0 ? ToBox(g, s0).Dist : float.MaxValue;
            if (near >= GapNear && Through(g, from, dir) is float t0 && (hit == null || t0 < end && end - t0 < GapBehind + g.Size.Y)) near = GapNear - 1;
            if (near < lastAt) { lastAt = near; last = g; }
        }
        if (last != null) return last;
        bool onPiece = hit is Vector3 h1 && PickObject(at) is PlacedObject p && IsPiece(p) && !IsSlab(p) && ToBox(p, h1).Dist < 2;
        PlacedObject best = null; float bestAt = float.MaxValue;
        foreach (var g in Gaps(held, from, end + GapNear + held.Size.Length()))
        {
            float near;
            if (hit is Vector3 s && ToBox(g, s).Dist is var d && d < (onPiece ? 15 : GapNear)) near = d;
            else if (Through(g, from, dir) is float t && (hit == null || (onPiece ? t < end : t < end + GapFront) && end - t < GapBehind + g.Size.Y)) near = Mathf.Abs(end - t);
            else continue;
            if (near < bestAt) { bestAt = near; best = g; }
        }
        return best;
    }

    /// <summary>Moving: the gap the piece is held in or right beside, or null. Its turn stays, so only gaps along it count.</summary>
    PlacedObject GapAround(PlacedObject held)
    {
        if (!_snap || !IsPiece(held) || !IsUpright(held) || IsSlab(held)) return null;
        var c = Centre(held);
        return Gaps(held, c, held.Size.Length() * 1.5f).Concat(Closings(held, c, held.Size.Length() * 1.5f)).Where(g => Mathf.Abs(Mathf.Wrap(g.Yaw - held.Yaw, -90, 90)) < 0.5f && (Centre(g) - c).Length() < MagnetGap).MinBy(g => (Centre(g) - c).Length());
    }

    /// <summary>The held piece put into every gap around that it fits: one end on the end of a piece like it, in line with that one and
    /// on its foot, the other end on whatever wall stands there, and nothing but floors in it.</summary>
    IEnumerable<PlacedObject> Gaps(PlacedObject held, Vector3 around, float reach)
    {
        foreach (var t in _objects.Objects)
        {
            if (_snapSkip?.Contains(t) == true || !SamePiece(t, held) || !IsPiece(t) || !IsUpright(t) || (Centre(t) - around).Length() > reach + t.Size.Length()) continue;
            float turn = Mathf.Abs(Mathf.Wrap(held.Yaw - t.Yaw, -90, 90));
            if (turn > 0.5f && (_wheelTurned || HandTurned(held)) && !_keepTurn) continue;   // turned across it on purpose
            var g = held.Clone(); g.Yaw = Wrap(t.Yaw + (Mathf.Abs(Wrap(held.Yaw - t.Yaw)) > 90 ? 180 : 0));
            if (Mathf.Abs(g.Size.Y - t.Size.Y) > 15) continue;
            var c = Centre(t); var x = t.UnrealAxes().X;
            if (OnWaterGrid(t)) { g.Position = c; AlignToWaterGrid(g, size: true); g.Size = g.Size with { Y = t.Size.Y }; }   // as wide as it will be once placed
            foreach (int way in new[] { -1, 1 })
            {
                var m = c + x * (way * (t.Size.X + g.Size.X) / 2);
                m.Z = c.Z - t.Size.Z / 2 + g.Size.Z / 2;
                g.Position = m - g.TurnedOffset();
                var far = m + x * (way * g.Size.X / 2); far.Z = m.Z + Mathf.Min(0, (t.Size.Z - g.Size.Z) / 2);
                if (_objects.Objects.Any(u => u != t && Stands(u) && ToBox(u, far).Dist < 1) && !_objects.Objects.Any(u => Stands(u) && Overlap(g, u) > 1)) yield return g.Clone();
            }
        }
    }

    bool Stands(PlacedObject u) => _snapSkip?.Contains(u) != true && IsPiece(u) && IsUpright(u) && !IsSlab(u);

    /// <summary>The held piece as the wall that closes a room: across a wall like it, at that wall's end (against its side, or over the
    /// end), and its other end touches a second wall that does not touch the first. (The corner snap knew only the wall aimed at: the
    /// last wall cut into the one opposite, tutorial test.)</summary>
    IEnumerable<PlacedObject> Closings(PlacedObject held, Vector3 around, float reach)
    {
        if (held.Size.X < held.Size.Y * 1.5f) yield break;
        foreach (var t in _objects.Objects)
        {
            if (!Stands(t) || t.Size.X < t.Size.Y * 1.5f || !SamePiece(t, held) || (Centre(t) - around).Length() > reach + t.Size.Length()) continue;
            float yaw = Wrap(t.Yaw + 90);
            if (Mathf.Abs(Mathf.Wrap(held.Yaw - yaw, -90, 90)) > 0.5f && (_wheelTurned || HandTurned(held)) && !_keepTurn) continue;   // turned another way on purpose
            var g = held.Clone(); g.Yaw = Wrap(yaw + (Mathf.Abs(Wrap(held.Yaw - yaw)) > 90 ? 180 : 0));
            var c = Centre(t); var (x, y, _) = t.UnrealAxes();
            if (OnWaterGrid(t)) { g.Position = c; AlignToWaterGrid(g, size: true); }
            float ends = t.Size.X / 2, side = t.Size.Y / 2, len = g.Size.X / 2, thick = g.Size.Y / 2;
            foreach (int e in new[] { -1, 1 })
                foreach (int s in new[] { -1, 1 })
                    foreach (bool over in new[] { false, true })
                    {
                        var m = c + x * (e * (over ? ends + thick : ends - thick)) + y * (s * (over ? len - side : side + len));
                        m.Z = c.Z - t.Size.Z / 2 + g.Size.Z / 2;
                        g.Position = m - g.TurnedOffset();
                        var tip = m + y * (s * len); var cover = m - x * (e * thick) + y * (s * (len - 5));   // its far end; its inner side there
                        tip.Z = cover.Z = m.Z + Mathf.Min(0, (t.Size.Z - g.Size.Z) / 2);
                        if (_objects.Objects.Any(u => u != t && Stands(u) && (ToBox(u, tip).Dist < 1 || ToBox(u, cover).Dist < 1) && Overlap(u, t) < -1)
                            && !_objects.Objects.Any(u => Stands(u) && Overlap(g, u) > 1)) yield return g.Clone();
                    }
        }
    }

    /// <summary>How deep two upright pieces stick into each other (uu); 0 or less: they don't.</summary>
    static float Overlap(PlacedObject a, PlacedObject b)
    {
        var d = Centre(a) - Centre(b); float least = (a.Size.Z + b.Size.Z) / 2 - Mathf.Abs(d.Z);
        var (ax, ay, _) = a.UnrealAxes(); var (bx, by, _) = b.UnrealAxes();
        foreach (var n in new[] { ax, ay, bx, by }) least = Mathf.Min(least, HalfExtentAlong(a, n) + HalfExtentAlong(b, n) - Mathf.Abs(d.Dot(n)));
        return least;
    }

    /// <summary>Where a ray (uu) goes into an upright piece's box; null: past it.</summary>
    static float? Through(PlacedObject g, Vector3 from, Vector3 dir)
    {
        var (x, y, z) = g.UnrealAxes(); var o = from - Centre(g);
        return RayBox(new Vector3(o.Dot(x), o.Dot(y), o.Dot(z)), new Vector3(dir.Dot(x), dir.Dot(y), dir.Dot(z)), new Aabb(-g.Size / 2, g.Size));
    }

    /// <summary>The piece goes on from a wall like it (in line, on the same foot): the floors at that wall's foot are at its foot too.</summary>
    bool GoesOn(PlacedObject g)
    {
        if (IsSlab(g)) return false;
        var c = Centre(g); var (x, y, _) = g.UnrealAxes();
        return _objects.Objects.Any(t => _snapSkip?.Contains(t) != true && SamePiece(t, g) && IsPiece(t) && IsUpright(t) && Mathf.Abs(Mathf.Wrap(t.Yaw - g.Yaw, -90, 90)) < 0.5f
            && Centre(t) - c is var d && Mathf.Abs(d.Dot(y)) < 1 && Mathf.Abs(Mathf.Abs(d.Dot(x)) - (t.Size.X + g.Size.X) / 2) < 1 && Mathf.Abs(d.Z - (t.Size.Z - g.Size.Z) / 2) < 1);
    }
}
