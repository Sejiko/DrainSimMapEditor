using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The standing-water fill search: which columns water poured at a level reaches, held by the ground and the
/// water-blocking pieces. No editor state: the blocker boxes and the ground come in, so it also runs on a worker
/// thread (the Pool preview).</summary>
public static partial class WaterFill
{
    public static readonly Vector2I[] Neighbours = { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down };
    /// <summary>A water-blocking piece's collision box (Unreal: centre, unit axes, half sizes).</summary>
    public readonly record struct BlockerBox(Vector3 C, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Half);
    const float TileUu = 400;
    public static Vector2I Tile(float x, float y) => new(Mathf.FloorToInt(x / TileUu), Mathf.FloorToInt(y / TileUu));


    /// <summary>The collision boxes of the water-blocking pieces (building pieces that hold water, water blockers) in
    /// every 4 m tile they may reach into.</summary>
    public static Dictionary<Vector2I, List<BlockerBox>> BuildIndex(IEnumerable<PlacedObject> objects)
    {
        var index = new Dictionary<Vector2I, List<BlockerBox>>();
        foreach (var o in Slabs.Plain(objects))
        {
            if (!(o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater || o.PrefabId == "water_blocker")) continue;
            var (ax, ay, az) = o.UnrealAxes();
            var half = o.Size.Max(new Vector3(20, 20, 20)) / 2;   // the colliders are at least 20 cm
            var box = new BlockerBox(o.Position + o.TurnedOffset(), ax, ay, az, half);
            float r = half.Length() + 1;
            var t0 = Tile(box.C.X - r, box.C.Y - r); var t1 = Tile(box.C.X + r, box.C.Y + r);
            for (int x = t0.X; x <= t1.X; x++)
            for (int y = t0.Y; y <= t1.Y; y++)
            {
                var key = new Vector2I(x, y);
                if (!index.TryGetValue(key, out var list)) index[key] = list = new List<BlockerBox>();
                list.Add(box);
            }
        }
        return index;
    }

    /// <summary>A fill search's answer: the rectangles, the wet columns (or, when it leaked, the columns it saw), where it
    /// ran out of the build area, and the way there (only when asked for).</summary>
    public sealed record Result(List<WaterLayer.Body> Rects, int Cells, bool Leaks, CellSet Wet, CellSet Seen,
                             Vector2I? LeakEdge, double Level, Way Out = null)
    {
        /// <summary>The level that was asked for, when the answer is for a lower one (the depth set is over the walls).</summary>
        public double? Wanted { get; init; }
        /// <summary>A leak's second search near the floor: does the basin hold shallow water?</summary>
        public Result Low { get; init; }
    }

    public const double LowUu = 30;
    /// <summary>Run for a Pool. When it leaks without a gap (the water goes over the walls), also near the floor.</summary>
    public static Result RunPool(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I start, double floor, double level, int maxCells, System.Threading.CancellationToken cancel = default)
    {
        var r = Run(index, ground, start, level, maxCells, 1, null, true, cancel, wayOut: true);
        return !r.Leaks || r.Out is { GapM: > 0 } || level <= floor + LowUu || cancel.IsCancellationRequested ? r
            : r with { Low = Run(index, ground, start, floor + LowUu, maxCells, 1, null, true, cancel, wayOut: true) };
    }

    /// <summary>A cell that water can stand in at this level: not under the ground, no wall over its middle.</summary>
    public static bool Free(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I c, double level) =>
        WaterLayer.Inside(c) && ground(c.X, c.Y) < level && BlockedRays(index, c, level, 1) == 0;

    /// <summary>The cell a fill starts from: the aimed one, or when a wall that is off the grid stands over its middle the
    /// free one nearest to the aimed spot (playtest 3: beside such a wall the search filled nothing, which looked fine).</summary>
    public static Vector2I FreeCell(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I c, Vector2 at, double level)
    {
        if (Free(index, ground, c, level) || BlockedRays(index, c, level, 1) == 0) return c;
        var best = c; float far = float.MaxValue; float u = (float)WaterLayer.CellUu;
        for (int dx = -2; dx <= 2; dx++)
        for (int dy = -2; dy <= 2; dy++)
        {
            var n = c + new Vector2I(dx, dy); float d = at.DistanceTo(new Vector2((n.X + 0.5f) * u, (n.Y + 0.5f) * u));
            if (d < far && Free(index, ground, n, level)) { far = d; best = n; }
        }
        return best;
    }

    /// <summary>At once, without a search: the water runs straight to the edge of the build area from here.</summary>
    public static bool RunsOff(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I c, double level)
    {
        foreach (var d in Neighbours)
        {
            var p = c;
            while (Free(index, ground, p, level)) p += d;
            if (!WaterLayer.Inside(p)) return true;
        }
        return false;
    }

    /// <summary>The fill search on its own (no editor state: the blocker boxes and the ground come in), so the Pool preview
    /// runs it on a worker thread with a dirt snapshot. See ComputeFill.</summary>
    public static Result Run(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I start, double level,
                              int maxCells, int rays, WaterLayer.Body? clip, bool edgeLeaks, System.Threading.CancellationToken cancel = default, bool wayOut = false)
    {
        var rects = new List<WaterLayer.Body>();
        var seen = new CellSet { start };
        var queue = new Queue<Vector2I>();
        queue.Enqueue(start);
        var wet = new List<Vector2I>(); var dry = wayOut ? new List<Vector2I>() : null;
        Way Out(Vector2I to) => wayOut && wet.Count > 0 ? FindWay(start, to, wet, dry) : null;
        int steps = 0;
        while (queue.Count > 0)
        {
            if ((++steps & 4095) == 0 && cancel.IsCancellationRequested) return new Result(rects, wet.Count, true, null, seen, null, level);
            var c = queue.Dequeue();
            if (clip is WaterLayer.Body cb && (c.X < cb.X0 || c.X > cb.X1 || c.Y < cb.Y0 || c.Y > cb.Y1)) continue;
            if (!WaterLayer.Inside(c)) { if (edgeLeaks) return new Result(rects, wet.Count, true, null, seen, c, level, Out(c)); continue; }   // Box: the map edge holds water like a wall; Pool: it is no border
            if (wet.Count > maxCells) return new Result(rects, wet.Count, true, null, seen, null, level, Out(wet[^1]));   // too big to work out
            if (ground(c.X, c.Y) >= level) { dry?.Add(c); continue; }
            int blocked = BlockedRays(index, c, level, rays);
            if (blocked == rays) { dry?.Add(c); continue; }
            wet.Add(c);
            if (blocked > 0) continue;   // a wall stands in part of it (a dry strip along walls off the 30 cm grid):
                                         // wet up to the wall, but the water does not spread on from here (thin walls still hold)
            foreach (var step in Neighbours)
                if (seen.Add(c + step)) queue.Enqueue(c + step);
        }
        var wetSet = new CellSet(wet);
        if (wet.Count == 0) return new Result(rects, 0, false, wetSet, null, null, level);
        // runs of columns per row, merged with the same run of the row before into rectangles
        var open = new Dictionary<(int Y0, int Y1), (int X0, int LastX)>();
        void Close((int Y0, int Y1) r, (int X0, int LastX) o) => rects.Add(new WaterLayer.Body(o.X0, r.Y0, o.LastX, r.Y1, level));
        foreach (var row in wet.GroupBy(c => c.X).OrderBy(g => g.Key))
        {
            var ys = row.Select(c => c.Y).OrderBy(y => y).ToList();
            var runs = new List<(int, int)>();
            int ra = ys[0], rb = ys[0];
            foreach (int y in ys.Skip(1)) { if (y == rb + 1) rb = y; else { runs.Add((ra, rb)); ra = rb = y; } }
            runs.Add((ra, rb));
            foreach (var r in runs)
            {
                if (open.TryGetValue(r, out var o) && o.LastX == row.Key - 1) open[r] = (o.X0, row.Key);
                else { if (open.TryGetValue(r, out var old)) Close(r, old); open[r] = (row.Key, row.Key); }
            }
            foreach (var key in open.Keys.ToList()) if (open[key].LastX < row.Key) { Close(key, open[key]); open.Remove(key); }
        }
        foreach (var (r, o) in open) Close(r, o);
        return new Result(rects, wet.Count, false, wetSet, null, null, level);
    }

    public static readonly (float X, float Y)[] ColumnSamples = { (0.5f, 0.5f), (0.1f, 0.1f), (0.9f, 0.1f), (0.1f, 0.9f), (0.9f, 0.9f) };


    public static int BlockedRays(Dictionary<Vector2I, List<BlockerBox>> index, Vector2I c, double level, int rays)
    {
        float v = (float)WaterLayer.CellUu, z = (float)level - 1;
        int hits = 0;
        for (int k = 0; k < rays; k++)
        {
            var p = new Vector3((c.X + ColumnSamples[k].X) * v, (c.Y + ColumnSamples[k].Y) * v, z);
            if (!index.TryGetValue(Tile(p.X, p.Y), out var boxes)) continue;
            foreach (var b in boxes)
            {
                var d = p - b.C;
                float lx = d.Dot(b.X), ly = d.Dot(b.Y), lz = d.Dot(b.Z);
                if (Mathf.Abs(lx) <= b.Half.X && Mathf.Abs(ly) <= b.Half.Y && lz >= -b.Half.Z && lz <= b.Half.Z + 3) { hits++; break; }
            }
        }
        return hits;
    }
}
