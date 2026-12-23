using System;
using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Why a basin does not hold (round 3, 30 and 33): the way the water takes out of it and the narrowest place on that
/// way, which is the hole in the wall when there is one.</summary>
public static partial class WaterFill
{
    /// <summary>The way out: its cells from the start to where the water ran off, the narrowest place on it and how wide
    /// that is (m). GapM 0: no narrow place, the water just runs over open ground.</summary>
    public sealed record Way(List<Vector2I> Path, Vector2I Gap, double GapM);

    const int WideCells = 20;   // 3 m to the nearest wall on both sides: open ground, wider does not matter

    /// <summary>Of all ways from `start` to `target` over the wet cells, the one that keeps farthest from the walls: it
    /// leaves through the widest opening, and its tightest place is that opening.</summary>
    static Way FindWay(Vector2I start, Vector2I target, List<Vector2I> wet, List<Vector2I> dry)
    {
        int x0 = start.X, x1 = start.X, y0 = start.Y, y1 = start.Y;
        foreach (var c in wet) { x0 = Math.Min(x0, c.X); x1 = Math.Max(x1, c.X); y0 = Math.Min(y0, c.Y); y1 = Math.Max(y1, c.Y); }
        x0--; y0--; x1++; y1++;
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        int At(Vector2I c) => (c.Y - y0) * w + c.X - x0;
        var clear = new int[w * h];   // 0 not wet, else the steps to the nearest dry cell (at most WideCells)
        foreach (var c in wet) clear[At(c)] = WideCells;
        if (clear[At(start)] == 0) return null;
        var queue = new Queue<int>();
        foreach (var c in dry) if (c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1) queue.Enqueue(At(c));
        var done = new bool[w * h];
        foreach (int i in queue) done[i] = true;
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
        if (best < 0) return null;
        var path = new List<Vector2I>();
        for (int i = best; ; i = from[i]) { path.Add(new Vector2I(i % w + x0, i / w + y0)); if (i == a) break; }
        path.Reverse();
        // the tightest place after the start (that may lie close to a wall itself: skip while the room still grows)
        int p = 0;
        while (p + 1 < path.Count && Room(path[p + 1]) >= Room(path[p]) && Room(path[p]) < WideCells) p++;
        int tight = -1;
        for (int i = p; i < path.Count; i++) if (Room(path[i]) is > 0 and < WideCells && (tight < 0 || Room(path[i]) < Room(path[tight]))) tight = i;
        if (tight < 0) return new Way(path, path[^1], 0);
        // how wide: the shortest run of wet cells through it (across, along, both diagonals)
        double wide = double.MaxValue;
        foreach (var (d, len) in new[] { (new Vector2I(1, 0), 1.0), (new Vector2I(0, 1), 1.0), (new Vector2I(1, 1), 1.414), (new Vector2I(1, -1), 1.414) })
        {
            int n = 1;
            foreach (int side in new[] { 1, -1 }) for (int k = 1; k <= WideCells * 2 && Room(path[tight] + d * (k * side)) > 0; k++) n++;
            wide = Math.Min(wide, n * len);
        }
        return new Way(path, path[tight], wide * WaterLayer.CellUu / 100);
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
