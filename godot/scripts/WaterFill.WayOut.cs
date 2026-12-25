using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Why a basin does not hold (round 3, 30 and 33): the way the water takes out of it and the narrowest place on that
/// way, which is the hole in the wall when there is one.</summary>
public static partial class WaterFill
{
    /// <summary>The holes the water runs out of (their two end cells and width in m): closing them all closes the basin.
    /// None: the water just runs over open ground. Same: the cells this answer holds for as well (the room behind the holes, or
    /// the open ground at least 3 m from any wall); from elsewhere the water may leave through other holes.</summary>
    public sealed record Way(List<(Vector2I A, Vector2I B, double Wide)> Gaps, CellSet Same)
    {
        public double GapM => Gaps.Count > 0 ? Gaps[0].Wide : 0;
    }

    /// <summary>The narrowest place on the widest way out is taken for a hole and closed, until the water stays in; when it
    /// still gets out after a few (or there is no narrow place), there is no basin here. A narrow place on the way over open
    /// ground (between two houses) was called a gap before.</summary>
    static Way FindWay(Vector2I start, Vector2I target, List<Vector2I> wet, List<Vector2I> dry)
    {
        var way = FindWayFrom(start, target, wet, dry);
        if (way.Gaps.Count > 0 || !dry.Any(d => (d - start).LengthSquared() < OpenCells * OpenCells)) return way;
        // right beside the opening every step leads out: asked again from a little further in
        var water = new CellSet(wet); const int S = 13;
        foreach (var s in new[] { new Vector2I(S, S), new Vector2I(-S, S), new Vector2I(S, -S), new Vector2I(-S, -S) })
            if (water.Contains(start + s) && FindWayFrom(start + s, target, wet, dry) is { Gaps.Count: > 0 } other && other.Same.Contains(start)) return other;
        return way;
    }

    static Way FindWayFrom(Vector2I start, Vector2I target, List<Vector2I> wet, List<Vector2I> dry)
    {
        var gaps = new List<(Vector2I, Vector2I, double)>();
        var closed = new CellSet(); var runs = new List<List<Vector2I>>();
        var open = new CellSet();
        for (int i = 0; i <= MaxGaps; i++)
        {
            var (out_, run, wide) = Narrowest(start, target, wet, dry, closed, i == 0 ? open : null);
            if (!out_)
            {   // only the holes that matter: one that may stay open without the water getting out was a narrow place further on
                for (int g = gaps.Count - 1; g >= 0 && gaps.Count > 1; g--)
                {
                    var rest = new CellSet();
                    for (int k = 0; k < gaps.Count; k++) if (k != g) rest.UnionWith(runs[k]);
                    if (!Narrowest(start, target, wet, dry, rest).Out) { gaps.RemoveAt(g); runs.RemoveAt(g); }
                }
                closed.Clear(); foreach (var r in runs) closed.UnionWith(r);
                var free = new CellSet(wet); free.ExceptWith(closed);
                return new Way(gaps, Reach(start, free.Contains));
            }
            if (run == null || run.Contains(start) || i == MaxGaps) break;
            gaps.Add((run[0], run[^1], wide));
            closed.UnionWith(run); runs.Add(run);
        }
        return new Way(new(), open);
    }

    static CellSet Reach(Vector2I start, Func<Vector2I, bool> free)
    {
        var got = new CellSet { start }; var queue = new Queue<Vector2I>(got);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            foreach (var s in Neighbours) if (free(c + s) && got.Add(c + s)) queue.Enqueue(c + s);
        }
        return got;
    }
    const int MaxGaps = 4;

    const int WideCells = 48;   // 7 m to the nearest wall on both sides: open ground, wider does not matter (3 m: two wall pieces missing showed no gap, user 2026-12-25)
    const int OpenCells = 20;   // so far from any wall the answer "no gap" holds all around

    /// <summary>Of all ways from `start` to `target` over the wet cells, the one that keeps farthest from the walls: it
    /// leaves through the widest opening, and its tightest place is that opening.</summary>
    static (bool Out, List<Vector2I> Run, double Wide) Narrowest(Vector2I start, Vector2I target, List<Vector2I> wet, List<Vector2I> dry, CellSet closed, CellSet open = null)
    {
        int x0 = start.X, x1 = start.X, y0 = start.Y, y1 = start.Y;
        foreach (var c in wet) { x0 = Math.Min(x0, c.X); x1 = Math.Max(x1, c.X); y0 = Math.Min(y0, c.Y); y1 = Math.Max(y1, c.Y); }
        x0--; y0--; x1++; y1++;
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        int At(Vector2I c) => (c.Y - y0) * w + c.X - x0;
        var clear = new int[w * h];   // 0 not wet, else the steps to the nearest dry cell (at most WideCells)
        foreach (var c in wet) clear[At(c)] = WideCells;
        foreach (var c in closed) clear[At(c)] = 0;
        if (clear[At(start)] == 0) return (false, null, 0);
        var queue = new Queue<int>();
        foreach (var c in dry) if (c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1) queue.Enqueue(At(c));
        foreach (var c in closed) queue.Enqueue(At(c));
        var done = new bool[w * h];
        foreach (int i in queue) done[i] = true;
        var solid = (bool[])done.Clone();   // the walls and the ground that hold the water (the other dry cells were never looked at)
        var around = new[] { 1, -1, w, -w, w + 1, w - 1, -w + 1, -w - 1 };
        for (int d = 1; d < WideCells && queue.Count > 0; d++)
            for (int n = queue.Count; n > 0; n--)
            {
                int i = queue.Dequeue();
                foreach (int s in around)
                {
                    int j = i + s;
                    if (j < 0 || j >= clear.Length || done[j] || clear[j] == 0) continue;
                    done[j] = true; clear[j] = d; queue.Enqueue(j);
                }
            }
        open?.UnionWith(clear[At(start)] >= OpenCells ? Reach(start, c => Room(c) >= OpenCells) : new CellSet { start });
        // widest way first: always go on from the reached cell with the most room
        var from = new int[w * h]; Array.Fill(from, -1);
        var rooms = new Queue<int>[WideCells + 1];
        for (int k = 0; k <= WideCells; k++) rooms[k] = new Queue<int>();
        int a = At(start), end = target.X >= x0 && target.X <= x1 && target.Y >= y0 && target.Y <= y1 ? At(target) : -1, best = -1;
        from[a] = a; rooms[clear[a]].Enqueue(a);
        for (int k = WideCells; k > 0 && best < 0;)
        {
            if (rooms[k].Count == 0) { k--; continue; }
            int i = rooms[k].Dequeue(), next = k;
            if (i == end) { best = i; break; }
            for (int s = 0; s < 4; s++)
            {
                int j = i + around[s];
                if (j == end && clear[j] == 0) { from[j] = i; best = j; break; }   // the first cell past the build area
                if (j < 0 || j >= clear.Length || clear[j] == 0 || from[j] >= 0) continue;
                from[j] = i; rooms[clear[j]].Enqueue(j); next = Math.Max(next, clear[j]);
            }
            k = next;
        }
        if (best < 0) return (false, null, 0);
        var path = new List<Vector2I>();
        for (int i = best; ; i = from[i]) { path.Add(new Vector2I(i % w + x0, i / w + y0)); if (i == a) break; }
        path.Reverse();
        // the tightest place after the start (that may lie close to a wall itself: skip while the room still grows)
        int p = 0;
        while (p + 1 < path.Count && Room(path[p + 1]) >= Room(path[p]) && Room(path[p]) < WideCells) p++;
        int e = path.Count - 1;   // and where the search ended, beside a hill perhaps
        while (e > p && Room(path[e - 1]) >= Room(path[e]) && Room(path[e]) < WideCells) e--;
        int tight = -1;
        for (int i = p; i <= e; i++) if (Room(path[i]) is > 0 and < WideCells && (tight < 0 || Room(path[i]) < Room(path[tight]))) tight = i;
        if (tight < 0)
        {   // no narrower place, only more and more room: a room as wide as its opening (one side missing). The opening is where the room begins to grow
            int i = Math.Min(p, path.Count - 1);
            while (i > 0 && Room(path[i - 1]) < Room(path[i])) i--;
            if (i == 0 || Room(path[i]) is 0 or >= WideCells) return (true, null, 0);
            tight = i; p = 0; e = path.Count - 1;
        }
        // the hole itself: between the two nearest dry cells on opposite sides, so the ends of the two walls, whatever their
        // direction. Of the places as tight as this one the narrowest, and there the last (a doorway is several cells deep)
        var spots = new List<Vector2I>();
        for (int i = p; i <= e; i++) if (Room(path[i]) == Room(path[tight])) spots.Add(path[i]);
        if (spots.Count > 60) spots = spots.Where((_, i) => i >= spots.Count - 40 || i % (spots.Count / 20) == 0).ToList();
        var sides = spots.Select(c => Sides(c, Math.Min(2 * Room(c) + 4, 2 * WideCells))).Where(s => s != null).Select(s => (s.Value.Item1, s.Value.Item2, Wide: Dist(s.Value.Item1, s.Value.Item2) - 1)).ToList();
        if (sides.Count == 0) return (true, null, 0);
        double least = sides.Min(s => s.Wide); int last = sides.FindLastIndex(s => s.Wide <= least * 1.15);   // (a slanted cut through a corner of the room can be a little shorter)
        var final = sides.GetRange(Math.Max(0, last - 24), Math.Min(25, last + 1)); double narrow = final.Min(s => s.Wide);
        var hole = final.Last(s => s.Wide <= narrow + 0.01);
        var run = Line(hole.Item1, hole.Item2);
        return run.Count > 0 ? (true, run, hole.Wide * WaterLayer.CellUu / 100) : (true, null, 0);

        (Vector2I, Vector2I)? Sides(Vector2I c, int far)
        {
            Vector2I a = default, b = default; int da = int.MaxValue, db = int.MaxValue;
            var near = new List<Vector2I>();
            for (int y = -far; y <= far; y++)
                for (int x = -far; x <= far; x++)
                {
                    var q = new Vector2I(c.X + x, c.Y + y);
                    if (q.X < x0 || q.X > x1 || q.Y < y0 || q.Y > y1 || !Solid(q)) continue;
                    near.Add(new Vector2I(x, y));
                    if (x * x + y * y < da) { da = x * x + y * y; a = new Vector2I(x, y); }
                }
            foreach (var n in near)
            {
                int d = n.LengthSquared(); if (d >= db) continue;
                long dot = (long)n.X * a.X + (long)n.Y * a.Y;
                if (dot < 0 && dot * dot * 4 >= (long)d * da) { db = d; b = n; }   // at least 120 degrees round from the first
            }
            return db == int.MaxValue ? null : (c + a, c + b);
        }
        double Dist(Vector2I a, Vector2I b) => Math.Sqrt((a - b).LengthSquared());
        List<Vector2I> Line(Vector2I a, Vector2I b)
        {   // the wet cells between them
            var got = new List<Vector2I>(); int n = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
            for (int i = 1; i < n; i++)
            {
                var c = new Vector2I((int)Math.Round(a.X + (b.X - a.X) * (double)i / n), (int)Math.Round(a.Y + (b.Y - a.Y) * (double)i / n));
                if (Room(c) > 0) got.Add(c);
            }
            return got;
        }
        bool Solid(Vector2I c) => clear[At(c)] == 0 && solid[At(c)];
        int Room(Vector2I c) => c.X < x0 || c.X > x1 || c.Y < y0 || c.Y > y1 ? 0 : clear[At(c)];
    }

    /// <summary>Cells as few rectangles (inclusive): runs per column of cells, merged with the same run beside them.</summary>
    public static List<(int X0, int Y0, int X1, int Y1)> Rectangles(IEnumerable<Vector2I> cells)
    {
        var byX = new SortedDictionary<int, List<int>>();
        foreach (var c in cells) { if (!byX.TryGetValue(c.X, out var l)) byX[c.X] = l = new List<int>(); l.Add(c.Y); }
        var done = new List<(int, int, int, int)>();
        var open = new Dictionary<(int A, int B), (int X0, int Last)>();
        foreach (var (x, ys) in byX)
        {
            ys.Sort();
            for (int i = 0; i < ys.Count;)
            {
                int j = i; while (j + 1 < ys.Count && ys[j + 1] <= ys[j] + 1) j++;
                var run = (ys[i], ys[j]);
                if (open.TryGetValue(run, out var o) && o.Last == x - 1) open[run] = (o.X0, x);
                else { if (open.TryGetValue(run, out o)) done.Add((o.X0, run.Item1, o.Last, run.Item2)); open[run] = (x, x); }
                i = j + 1;
            }
        }
        foreach (var (r, o) in open) done.Add((o.X0, r.A, o.Last, r.B));
        return done;
    }
}
