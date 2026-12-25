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
        /// <summary>On the Low of a basin with sloping banks: the fill at the highest level it holds (2 cm steps).</summary>
        public Result Rim { get; init; }
    }

    public const double LowUu = 30;
    /// <summary>Run for a Pool. When it leaks (over the walls, or through a window), also near the floor: the room may hold less.</summary>
    public static Result RunPool(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I start, double floor, double level, int maxCells, System.Threading.CancellationToken cancel = default)
    {
        var r = Run(index, ground, start, level, maxCells, 1, null, true, cancel, wayOut: true);
        if (r.Leaks && r.Out is { GapM: > 0 } && level > floor + LowUu && !cancel.IsCancellationRequested)
        {   // a door or a window? A short look near the floor (up to 900 m²): it holds when the opening starts higher up
            var low = Run(index, ground, start, floor + LowUu, Math.Min(maxCells, 40000), 1, null, true, cancel);
            return low.Leaks ? r : r with { Low = low };
        }
        return !r.Leaks || level <= floor + LowUu || cancel.IsCancellationRequested ? r
            : r with { Low = WithRim(Run(index, ground, start, floor + LowUu, maxCells, 1, null, true, cancel, wayOut: true), level) };

        // Banks of dirt or hillsides rise a little per cell, so there is no wall top to go up to (UX round 5: a 2 m dirt ring
        // took no 2.5 m pool, though a walled room did): the rim is searched between the two levels.
        Result WithRim(Result low, double leaks)
        {
            if (low.Leaks || low.Cells == 0 || !low.Wet.Any(c => Neighbours.Any(d => !low.Wet.Contains(c + d) && ground(c.X + d.X, c.Y + d.Y) >= low.Level))) return low;
            Result best = null; double lo = low.Level;
            for (double hi = leaks; hi - lo > 2 && !cancel.IsCancellationRequested;)
            {
                var t = Run(index, ground, start, (lo + hi) / 2, Math.Min(maxCells, (best ?? low).Cells * 2 + 20000), 1, null, true, cancel);
                if (t.Leaks || t.Cells == 0) hi = t.Level; else { lo = t.Level; best = t; }
            }
            return low with { Rim = best };
        }
    }

    /// <summary>Pools that no longer fit their basin: a wall went after filling, so the water runs out (or into the next room)
    /// when the level starts. A search per pool: for the checks before publishing, not while building.</summary>
    public static List<(WaterLayer.Body Pool, Result Fill)> OpenPools(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, IReadOnlyList<WaterLayer.Body> bodies, int maxCells)
    {
        var open = new List<(WaterLayer.Body, Result)>();
        foreach (var g in bodies.Where(b => b.Pool).GroupBy(b => b.Group > 0 ? (object)b.Group : b))
        {
            var rects = g.OrderByDescending(b => (b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1)).ToList();
            var start = rects.Select(b => new Vector2I((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2)).Where(c => Free(index, ground, c, rects[0].Level)).Select(c => (Vector2I?)c).FirstOrDefault();
            if (start is not Vector2I at) continue;
            var r = Run(index, ground, at, rects[0].Level, maxCells, 1, null, true, wayOut: true);
            int has = rects.Sum(b => (b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1));
            if (r.Leaks || r.Cells > has * 1.2 + 20) open.Add((rects[0], r));
        }
        return open;
    }

    static bool Solid(Dictionary<Vector2I, List<BlockerBox>> index, Vector3 p)
    {
        if (!index.TryGetValue(Tile(p.X, p.Y), out var boxes)) return false;
        foreach (var b in boxes)
        {
            var d = p - b.C;
            if (Math.Abs(d.Dot(b.X)) < b.Half.X && Math.Abs(d.Dot(b.Y)) < b.Half.Y && Math.Abs(d.Dot(b.Z)) < b.Half.Z) return true;
        }
        return false;
    }

    /// <summary>Openings in walls that a piece above them closes for the game's water (user's test 2026-12-24: it knows one height per
    /// spot, so a water-blocking piece is solid down to the ground): the middle of each. An opening has something solid at both
    /// ends and is free in front and behind. Doors and windows of our own are open (Slabs.Plain). For the menu, not while building.</summary>
    public static List<Vector3> ClosedOpenings(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, IEnumerable<PlacedObject> objects)
    {
        const float Step = 15, MinWide = 45, MinHigh = 45, MaxWide = 1000, MaxThick = 120;
        var found = new List<Vector3>();
        double Ground(Vector3 p) => ground(Mathf.FloorToInt(p.X / (float)WaterLayer.CellUu), Mathf.FloorToInt(p.Y / (float)WaterLayer.CellUu));
        foreach (var o in objects)
        {
            if (o.Prefab?.Kind != PrefabKind.Mesh || !o.BlocksWater || Slabs.IsSlabbed(o.PrefabId) || o.PrefabId is "dam_wall" or CrumblingWall.Id or "ladder" or "ramp") continue;
            var (ax, ay, az) = o.UnrealAxes();
            if (Math.Abs(az.Z) < 0.99f || Math.Min(o.Size.X, o.Size.Y) > MaxThick) continue;   // tilted, or a floor / roof
            var (along, across, len, thick) = o.Size.X >= o.Size.Y ? (ax, ay, o.Size.X, o.Size.Y) : (ay, ax, o.Size.Y, o.Size.X);
            var under = o.Position + o.TurnedOffset() - az * (o.Size.Z / 2);
            int n = Math.Max(1, Mathf.FloorToInt(len / Step)); var mine = new List<Vector3>();
            for (int i = 0; i < n; i++)
            {
                var top = under + along * (((i + 0.5f) / n - 0.5f) * len);
                if (mine.Any(m => new Vector2(m.X - top.X, m.Y - top.Y).Length() < Step)) continue;
                double floor = Ground(top); float gap = 0;
                while (top.Z - gap - 5 > floor && !Solid(index, top with { Z = top.Z - gap - 5 })) gap += 10;
                if (gap < MinHigh) continue;
                var mid = top with { Z = top.Z - gap / 2 };
                // to both ends: a wall beside the opening closes it, the piece above (or the next one like it) must go on until there
                float? End(int way)
                {
                    for (float d = Step / 3; d <= MaxWide; d += Step / 3)
                    {
                        if (Solid(index, mid + along * (d * way))) return d;
                        if (!Solid(index, top with { Z = top.Z + Math.Min(10, o.Size.Z / 2) } + along * (d * way))) return null;
                    }
                    return null;
                }
                if (End(1) is not float a || End(-1) is not float b) continue;
                for (float d = -b; d <= a; d += Step) mine.Add(mid + along * d);   // looked at, whatever comes out
                if (a + b < MinWide) continue;
                var at = mid + along * ((a - b) / 2);
                bool Free(int side) { var p = at + across * ((thick / 2 + 25) * side); return Ground(p) < p.Z && !Solid(index, p); }
                if (Free(1) && Free(-1) && !found.Any(f => f.DistanceTo(at) < MinWide)) found.Add(at);
            }
        }
        return found;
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

    /// <summary>The deepest pool an open basin still holds (uu over `floor`, whole 10 cm), e.g. up to a window sill; null: none.</summary>
    public static double? HoldsUpTo(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I start, double floor, double most, int maxCells)
    {
        bool Holds(int dm) => Run(index, ground, start, floor + dm * 10, maxCells, 1, null, true) is { Leaks: false, Cells: > 0 };
        int lo = 1, hi = Math.Max(2, (int)(most / 10));
        if (!Holds(lo)) return null;
        while (hi - lo > 1) { int m = (lo + hi) / 2; if (Holds(m)) lo = m; else hi = m; }
        return lo * 10;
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
