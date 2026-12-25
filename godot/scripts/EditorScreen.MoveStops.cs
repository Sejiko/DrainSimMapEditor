using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Playtest 6: walls stop a piece that is dragged (it went through them when it was held in the air or pushed with the wheel).
/// It slides along what it meets, over it or round its end, and goes through a door or window that is large enough. A spot that
/// is aimed at directly (a floor behind a low wall) is still reached at once when there is room. Snap off (G, or Alt held):
/// nothing stops it, for pieces that are meant to stick into each other.
/// </summary>
public partial class EditorScreen
{
    readonly struct SolidBox
    {
        public readonly Vector3 C, X, Y, Z, H;
        public SolidBox(Vector3 c, Vector3 x, Vector3 y, Vector3 z, Vector3 size) { C = c; X = x; Y = y; Z = z; H = size / 2; }
        public float Reach(Vector3 n) => Mathf.Abs(X.Dot(n)) * H.X + Mathf.Abs(Y.Dot(n)) * H.Y + Mathf.Abs(Z.Dot(n)) * H.Z;
    }

    HashSet<PlacedObject> _moveInside;   // pieces it stuck in when it was grabbed: they do not hold it
    List<(PlacedObject Of, SolidBox Box)> _moveBoxes;   // the moved pieces' boxes as grabbed
    Vector3 _moveRaw;                    // how far it is moved before it snapped (from there it goes on: from the snapped spot it never got off a snap in small steps)
    bool _moveLate;                      // something held it back: it is not yet where the hand is
    const int MoveStopMax = 40;          // larger groups are not checked

    /// <summary>A piece as solid boxes: one, or the parts around its opening.</summary>
    static IEnumerable<SolidBox> SolidOf(PlacedObject o)
    {
        var (x, y, z) = o.UnrealAxes(); var c = Centre(o);
        if (!Slabs.IsSlabbed(o.PrefabId)) { yield return new SolidBox(c, x, y, z, o.Size); yield break; }
        Vector3 Out(Vector3 v) => x * v.X + y * v.Y + z * v.Z;
        foreach (var s in Slabs.Of(o.PrefabId, o.Size)) yield return new SolidBox(c + Out(s.Centre), Out(s.X), Out(s.Y), Out(s.Z), s.Size);
    }

    void BeginStops()
    {
        _moveInside = null; _moveBoxes = null; _moveLate = false; _moveRaw = _copyBeside;
        var held = _moveStart.Keys.Where(o => IsPiece(o)).ToList();
        if (held.Count == 0 || _moveStart.Count > MoveStopMax || _moveStart.Keys.Any(k => k is TerrainProxy)) return;
        _moveBoxes = held.SelectMany(o => { var at = o.Clone(); at.Position = _moveStart[o]; return SolidOf(at).Select(b => (o, b)); }).ToList();
        _moveInside = new HashSet<PlacedObject>();
        foreach (var (t, b) in StopsNear(_copyBeside, _copyBeside)) if (Deep(_copyBeside, b, out _) > 1) _moveInside.Add(t);
    }

    /// <summary>The boxes of other pieces a way from one shift to another can touch.</summary>
    List<(PlacedObject Of, SolidBox Box)> StopsNear(Vector3 from, Vector3 to)
    {
        var list = new List<(PlacedObject, SolidBox)>();
        Vector3 lo = Vector3.Inf, hi = -Vector3.Inf;
        foreach (var (_, b) in _moveBoxes)
        {
            var r = new Vector3(b.Reach(Vector3.Right), b.Reach(Vector3.Up), b.Reach(Vector3.Back));
            lo = lo.Min(b.C - r + from.Min(to)); hi = hi.Max(b.C + r + from.Max(to));
        }
        lo -= Vector3.One * 60; hi += Vector3.One * 60;   // (it slides a little beside the straight way)
        foreach (var t in _objects.Objects)
        {
            if (!IsPiece(t) || _moveStart.ContainsKey(t)) continue;
            float r = t.Size.Length() / 2; var c = Centre(t);
            if (c.X + r < lo.X || c.X - r > hi.X || c.Y + r < lo.Y || c.Y - r > hi.Y || c.Z + r < lo.Z || c.Z - r > hi.Z) continue;
            foreach (var b in SolidOf(t)) list.Add((t, b));
        }
        return list;
    }

    /// <summary>How deep (uu) the moved pieces, shifted, stick into a box (0 or less: not at all), and the short way out.</summary>
    float Deep(Vector3 shift, in SolidBox t, out Vector3 way)
    {
        float worst = 0; way = default;
        foreach (var (_, g) in _moveBoxes)
        {
            var d = g.C + shift - t.C; float least = float.MaxValue; Vector3 w = default;
            foreach (var n in new[] { t.X, t.Y, t.Z, g.X, g.Y, g.Z })
            {
                float at = d.Dot(n), deep = g.Reach(n) + t.Reach(n) - Mathf.Abs(at);
                if (deep < least) { least = deep; w = n * (at >= 0 ? deep : -deep); }
                if (least <= 0) break;
            }
            if (least > worst) { worst = least; way = w; }
        }
        return worst;
    }

    float Stuck(Vector3 shift, List<(PlacedObject Of, SolidBox Box)> stops, out Vector3 way)
    {
        float worst = 0; way = default;
        foreach (var (t, b) in stops)
        {
            if (_moveInside.Contains(t)) continue;
            float deep = Deep(shift, b, out var w);
            if (deep > worst) { worst = deep; way = w; }
        }
        return worst;
    }

    const float StopSlack = 1.5f;   // pieces that touch are not stuck in each other

    /// <summary>From one free shift towards another, no further than the pieces in between let it: along them, like a hand would push it.
    /// `most`: how far it goes in one step once something held it back.</summary>
    Vector3 SlideTo(Vector3 from, Vector3 to, float most = float.MaxValue, bool late = false)
    {
        const float Step = 10;   // less than any piece is thick
        var stops = StopsNear(from, to);
        if (stops.Count == 0 && !late) return to;
        var at = from;
        for (int i = 0; i < 400; i++)
        {
            var left = to - at; float far = left.Length();
            if (far < 0.05f) return to;
            var next = at + (far > Step ? left * (Step / far) : left);
            if (late && at.DistanceTo(from) >= most) return at;
            for (int k = 0; k < 6 && Stuck(next, stops, out var way) > StopSlack; k++) { next += way; late = true; }
            if (Stuck(next, stops, out _) > StopSlack || next.DistanceTo(to) > far - 0.05f) return at;
            at = next;
        }
        return at;
    }

    bool Fits(Vector3 shift) => !_snap || _moveBoxes == null || Stuck(shift, StopsNear(shift, shift), out _) <= StopSlack;

    /// <summary>Where the moved piece may go (shifts from where it was grabbed). `aimed`: the crosshair is on that very spot.</summary>
    Vector3 HeldBack(Vector3 from, Vector3 to, bool aimed)
    {
        if (!_snap || _moveBoxes == null) return to;
        if (_moveInside.Count > 0)
        {   // out of a piece it stuck in: that one counts from now on
            var near = StopsNear(from, from);
            _moveInside.RemoveWhere(t => !near.Any(n => n.Of == t && Deep(from, n.Box, out _) > StopSlack));
        }
        bool there = aimed && Fits(to);
        if (there && !_moveLate) return to;
        // held back and free again (a roof that slid off its walls): it catches up at 15 m/s, it does not drop there in one step
        float most = 1500 * Mathf.Clamp((float)GetProcessDeltaTime(), 0.008f, 0.05f);
        var at = SlideTo(from, to, most, _moveLate);
        if (there && at.DistanceTo(from) < 1) at = to;   // no way there but the crosshair is on it: at once
        _moveLate = at.DistanceTo(to) > 5;
        return at;
    }

    /// <summary>Along one axis (X, Y or Z held): up to the piece in the way, in whole steps of the water grid.</summary>
    float StopAlong(Vector3 dir, float from, float to)
    {
        if (!_snap || _moveBoxes == null) return to;
        var stops = StopsNear(dir * from, dir * to); int n = Mathf.CeilToInt(Mathf.Abs(to - from) / 5); float at = from;
        stops.RemoveAll(s => Deep(dir * from, s.Box, out _) > StopSlack);   // (a copy leaves its original along the arrow)
        for (int i = 1; i <= n; i++)
        {
            float t = Mathf.Lerp(from, to, i / (float)n);
            if (Stuck(dir * t, stops, out _) > StopSlack) return at;
            at = t;
        }
        return to;
    }

    /// <summary>The straight way there leads through a piece.</summary>
    bool WayBlocked(Vector3 from, Vector3 to)
    {
        if (!_snap || _moveBoxes == null) return false;
        var stops = StopsNear(from, to); int n = Mathf.CeilToInt(from.DistanceTo(to) / 15);
        for (int i = 1; i < n; i++) if (Stuck(from.Lerp(to, i / (float)n), stops, out _) > 5) return true;
        return false;
    }
}
