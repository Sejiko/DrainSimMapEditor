using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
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
    /// <summary>The boxes by the 4 m tile they may reach into, and each once.</summary>
    public sealed class BlockerIndex : Dictionary<Vector2I, List<BlockerBox>> { public readonly List<BlockerBox> All = new(); }
    const float TileUu = 400;
    public static Vector2I Tile(float x, float y) => new(Mathf.FloorToInt(x / TileUu), Mathf.FloorToInt(y / TileUu));


    /// <summary>The collision boxes of the water-blocking pieces (building pieces that hold water, water blockers) in
    /// every 4 m tile they may reach into.</summary>
    public static BlockerIndex BuildIndex(IEnumerable<PlacedObject> objects)
    {
        var index = new BlockerIndex();
        foreach (var o in Slabs.Plain(objects))
        {
            if (!(o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater || o.PrefabId == "water_blocker")) continue;
            var (ax, ay, az) = o.UnrealAxes();
            var half = o.Size.Max(new Vector3(20, 20, 20)) / 2;   // the colliders are at least 20 cm
            var box = new BlockerBox(o.Position + o.TurnedOffset(), ax, ay, az, half);
            index.All.Add(box);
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

    public const double LowUu = 30, ChestUu = 150;
    /// <summary>Run for a Pool. When it leaks (over the walls, or through a window), also near the floor: the room may hold less.</summary>
    public static Result RunPool(BlockerIndex index, Func<int, int, double> ground, Vector2I start, double floor, double level, int maxCells, System.Threading.CancellationToken cancel = default)
    {
        var r = Run(index, ground, start, level, maxCells, 1, null, true, cancel, wayOut: true);
        if (!r.Leaks || level <= floor + LowUu || cancel.IsCancellationRequested) return r;
        if (r.Out is { GapM: > 0 })
        {   // a door or a window? A short look near the floor (up to 900 m²): it holds when the opening starts higher up
            var low = Run(index, ground, start, floor + LowUu, Math.Min(maxCells, 40000), 1, null, true, cancel);
            return low.Leaks ? r : r with { Low = low };
        }
        return r with { Low = Run(index, ground, start, floor + LowUu, maxCells, 1, null, true, cancel, wayOut: true) };
    }

    /// <summary>RunPool, and when the depth is over the walls the pool goes up to the rim (playtest 2: "no basin here" inside a
    /// closed room); a room with a door shows its gap, one with a window fills up to the sill (UX round 5, A).</summary>
    public static Result PoolToRim(BlockerIndex index, Func<int, int, double> ground, Vector2I start, double floor, double level, int maxCells, System.Threading.CancellationToken cancel = default)
    {
        var r = RunPool(index, ground, start, floor, level, maxCells, cancel);
        if (r is not { Leaks: true, Low: { } low } || cancel.IsCancellationRequested) return r;
        if (low.Leaks)
        {
            if (low.Out is not { GapM: > 0 }) return r;
            // a ramp or a step in the hole makes two of it near the floor: at chest height it is the hole one sees, at every depth
            if (level > floor + ChestUu && Run(index, ground, start, floor + ChestUu, maxCells, 1, null, true, cancel, wayOut: true) is { Leaks: true, Out: { GapM: > 0 } chest } at && chest.Gaps.Count <= low.Out.Gaps.Count)
                low = at with { Low = low };
            return low with { Wanted = r.Level };
        }
        if (low.Cells == 0) return r;
        var (spill, found, _) = Spill(index, ground, low.Wet, low.Level);
        if (!found || spill - 4 >= r.Level) return r;
        var full = Run(index, ground, start, spill - 4, maxCells, 1, null, true, cancel);
        return full.Leaks || full.Cells == 0 ? r : full with { Wanted = r.Level };
    }

    /// <summary>The boxes of the water-blocking pieces that stand in a column (its centre), with their bottom and top (uu).</summary>
    public static IEnumerable<(float Bottom, float Top)> PiecesIn(BlockerIndex index, Vector2I c)
    {
        float v = (float)WaterLayer.CellUu;
        var p = new Vector2((c.X + 0.5f) * v, (c.Y + 0.5f) * v);
        if (!index.TryGetValue(Tile(p.X, p.Y), out var boxes)) yield break;
        foreach (var b in boxes)
        {
            var d = new Vector3(p.X - b.C.X, p.Y - b.C.Y, 0);
            if (Mathf.Abs(d.Dot(b.X)) > b.Half.X || Mathf.Abs(d.Dot(b.Y)) > b.Half.Y) continue;
            float ext = Mathf.Abs(b.X.Z) * b.Half.X + Mathf.Abs(b.Y.Z) * b.Half.Y + Mathf.Abs(b.Z.Z) * b.Half.Z;
            yield return (b.C.Z - ext, b.C.Z + ext);
        }
    }

    /// <summary>The level at which water standing next to this column runs into it: over the ground and over the
    /// pieces (walls stacked on walls too) that hold it now.</summary>
    static double Barrier(BlockerIndex index, Func<int, int, double> ground, Vector2I c, double level)
    {
        if (!WaterLayer.Inside(c)) return level;   // the map edge is no wall
        double z = Math.Max(level, ground(c.X, c.Y));
        for (int it = 0; it < 8; it++)
        {
            bool raised = false;
            foreach (var (bottom, top) in PiecesIn(index, c))
                if (z - 1 >= bottom && z - 1 <= top + 3) { z = top + 4; raised = true; }
            if (!raised) break;
        }
        return z;
    }

    const int SpillCells = 20000;   // 450 m² more behind a wall: it ran out, not over a step inside the basin
    const int SpillMost = 400000;   // 9000 m²: as the pool search's cap

    /// <summary>The level at which water that fills these columns overflows, and the lowest barrier right around it. The water
    /// rises over the lowest barrier each time, over steps, pillars and slopes inside the basin, until it reaches the edge of
    /// the build area, or spreads far behind a wall (over ground it goes on: a valley's next terrace belongs to it). (It was a new fill per barrier, five at most: up a slope that is a few centimetres, and a
    /// pool against a hillside could not be raised, 2026-12-25.) Not found: it holds up to the highest level there is.</summary>
    public static (double Level, bool Found, double First) Spill(BlockerIndex index, Func<int, int, double> ground, IEnumerable<Vector2I> wet, double level)
    {
        var seen = new CellSet(wet); var edge = new PriorityQueue<Vector2I, double>();
        int had = seen.Count; double first = double.MaxValue;
        void Around(Vector2I c, double z)
        {
            foreach (var s in Neighbours)
                if (seen.Add(c + s)) { double b = Barrier(index, ground, c + s, z); edge.Enqueue(c + s, b); first = Math.Min(first, b); }
        }
        foreach (var c in seen.Take(had).ToArray()) Around(c, level);
        double lowest = first, step = level; int spread = 0; bool wall = false;
        while (edge.TryDequeue(out var c, out double z))
        {
            if (z >= GameUnits.MaxTopZ) return (GameUnits.MaxTopZ, false, lowest);
            if (!WaterLayer.Inside(c)) return (z, true, lowest);
            if (z > step + 1) { step = z; spread = 0; wall = z > ground(c.X, c.Y) + 0.5; }
            if (++spread > SpillCells && wall || seen.Count > SpillMost) return (step, true, lowest);
            Around(c, z);
        }
        return (GameUnits.MaxTopZ, false, lowest);
    }

    /// <summary>Pools that no longer fit their basin: a wall went after filling, so the water runs out (or into the next room)
    /// when the level starts. A search per pool: for the checks before publishing, not while building.</summary>
    public static List<(WaterLayer.Body Pool, Result Fill)> OpenPools(BlockerIndex index, Func<int, int, double> ground, IReadOnlyList<WaterLayer.Body> bodies, int maxCells)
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

    static bool Solid(BlockerIndex index, Vector3 p)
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
    public static List<Vector3> ClosedOpenings(BlockerIndex index, Func<int, int, double> ground, IEnumerable<PlacedObject> objects)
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
    public static bool Free(BlockerIndex index, Func<int, int, double> ground, Vector2I c, double level) =>
        WaterLayer.Inside(c) && ground(c.X, c.Y) < level && BlockedRays(index, c, level, 1) == 0;

    /// <summary>The cell a fill starts from: the aimed one, or when a wall that is off the grid stands over its middle the
    /// free one nearest to the aimed spot (playtest 3: beside such a wall the search filled nothing, which looked fine).</summary>
    public static Vector2I FreeCell(BlockerIndex index, Func<int, int, double> ground, Vector2I c, Vector2 at, double level)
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
    public static double? HoldsUpTo(BlockerIndex index, Func<int, int, double> ground, Vector2I start, double floor, double most, int maxCells)
    {
        bool Holds(int dm) => Run(index, ground, start, floor + dm * 10, maxCells, 1, null, true) is { Leaks: false, Cells: > 0 };
        int lo = 1, hi = Math.Max(2, (int)(most / 10));
        if (!Holds(lo)) return null;
        while (hi - lo > 1) { int m = (lo + hi) / 2; if (Holds(m)) lo = m; else hi = m; }
        return lo * 10;
    }

    /// <summary>At once, without a search: the water runs straight to the edge of the build area from here.</summary>
    public static bool RunsOff(BlockerIndex index, Func<int, int, double> ground, Vector2I c, double level)
    {
        foreach (var d in Neighbours)
        {
            var p = c;
            while (Free(index, ground, p, level)) p += d;
            if (!WaterLayer.Inside(p)) return true;
        }
        return false;
    }

    const int Off = 640, Side = 2 * Off;   // as CellSet: the build area is ±512 cells
    const byte Seen = 1, Wet = 2, Wall = 4;

    /// <summary>Marks the cells whose centre a piece stands over at this level (BlockedRays with one ray, for all cells at once:
    /// asking every piece of the tile for every cell took most of a big search).</summary>
    static void MarkWalls(BlockerIndex index, double level, byte[] at)
    {
        float v = (float)WaterLayer.CellUu, z = (float)level - 1;
        foreach (var b in index.All)
        {
            float up = b.Half.Z + 3, ex = Mathf.Abs(b.X.X) * b.Half.X + Mathf.Abs(b.Y.X) * b.Half.Y + Mathf.Abs(b.Z.X) * up,
                  ey = Mathf.Abs(b.X.Y) * b.Half.X + Mathf.Abs(b.Y.Y) * b.Half.Y + Mathf.Abs(b.Z.Y) * up,
                  ez = Mathf.Abs(b.X.Z) * b.Half.X + Mathf.Abs(b.Y.Z) * b.Half.Y + Mathf.Abs(b.Z.Z) * up;
            if (Mathf.Abs(z - b.C.Z) > ez + 1) continue;
            int x0 = Math.Max(-Off, Mathf.FloorToInt((b.C.X - ex) / v) - 1), x1 = Math.Min(Off - 1, Mathf.FloorToInt((b.C.X + ex) / v) + 1);
            int y0 = Math.Max(-Off, Mathf.FloorToInt((b.C.Y - ey) / v) - 1), y1 = Math.Min(Off - 1, Mathf.FloorToInt((b.C.Y + ey) / v) + 1);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var d = new Vector3((x + 0.5f) * v, (y + 0.5f) * v, z) - b.C;
                float lz = d.Dot(b.Z);
                if (Mathf.Abs(d.Dot(b.X)) <= b.Half.X && Mathf.Abs(d.Dot(b.Y)) <= b.Half.Y && lz >= -b.Half.Z && lz <= up) at[(y + Off) * Side + x + Off] |= Wall;
            }
        }
    }

    /// <summary>The fill search on its own (no editor state: the blocker boxes and the ground come in), so the Pool preview
    /// runs it on a worker thread with a dirt snapshot. See ComputeFill.</summary>
    public static Result Run(BlockerIndex index, Func<int, int, double> ground, Vector2I start, double level,
                              int maxCells, int rays, WaterLayer.Body? clip, bool edgeLeaks, System.Threading.CancellationToken cancel = default, bool wayOut = false)
    {
        var at = new byte[Side * Side];
        if (rays == 1) MarkWalls(index, level, at);
        var wet = new List<Vector2I>(); var dry = wayOut ? new List<Vector2I>() : null;
        var queue = new List<Vector2I>();   // every cell seen, in order; `next` is the one to look at
        bool Add(Vector2I c)
        {
            if ((uint)(c.X + Off) >= Side || (uint)(c.Y + Off) >= Side) return false;
            ref byte b = ref at[(c.Y + Off) * Side + c.X + Off];
            if ((b & Seen) != 0) return false;
            b |= Seen; queue.Add(c); return true;
        }
        Result Leak(Vector2I? edge, Vector2I? to) => new(new(), wet.Count, true, null, new CellSet(queue), edge, level, wayOut && to is { } t && wet.Count > 0 ? FindWay(start, t, wet, dry) : null);
        if (!Add(start) && edgeLeaks) return Leak(start, null);   // far outside the build area
        for (int next = 0; next < queue.Count; next++)
        {
            if ((next & 4095) == 4095 && cancel.IsCancellationRequested) return Leak(null, null);
            var c = queue[next];
            if (clip is WaterLayer.Body cb && (c.X < cb.X0 || c.X > cb.X1 || c.Y < cb.Y0 || c.Y > cb.Y1)) continue;
            if (!WaterLayer.Inside(c)) { if (edgeLeaks) return Leak(c, c); continue; }   // Box: the map edge holds water like a wall; Pool: it is no border
            if (wet.Count > maxCells) return Leak(null, wet[^1]);   // too big to work out
            ref byte b = ref at[(c.Y + Off) * Side + c.X + Off];
            if (ground(c.X, c.Y) >= level) { dry?.Add(c); continue; }
            int blocked = rays == 1 ? (b & Wall) != 0 ? 1 : 0 : BlockedRays(index, c, level, rays);
            if (blocked == rays) { dry?.Add(c); continue; }
            wet.Add(c); b |= Wet;
            if (blocked > 0) continue;   // a wall stands in part of it (a dry strip along walls off the 30 cm grid):
                                         // wet up to the wall, but the water does not spread on from here (thin walls still hold)
            Add(c + Vector2I.Left); Add(c + Vector2I.Right); Add(c + Vector2I.Up); Add(c + Vector2I.Down);
        }
        var rects = new List<WaterLayer.Body>();
        if (wet.Count == 0) return new Result(rects, 0, false, new CellSet(), null, null, level);
        // runs of columns per row, merged with the same run of the row before into rectangles
        int xa = int.MaxValue, xb = int.MinValue, ya = int.MaxValue, yb = int.MinValue;
        foreach (var c in wet) { xa = Math.Min(xa, c.X); xb = Math.Max(xb, c.X); ya = Math.Min(ya, c.Y); yb = Math.Max(yb, c.Y); }
        var open = new Dictionary<(int Y0, int Y1), (int X0, int LastX)>();
        void Close((int Y0, int Y1) r, (int X0, int LastX) o) => rects.Add(new WaterLayer.Body(o.X0, r.Y0, o.LastX, r.Y1, level));
        for (int x = xa; x <= xb; x++)
        {
            for (int y = ya; y <= yb; y++)
            {
                if ((at[(y + Off) * Side + x + Off] & Wet) == 0) continue;
                int y0 = y; while (y < yb && (at[(y + 1 + Off) * Side + x + Off] & Wet) != 0) y++;
                open[(y0, y)] = open.TryGetValue((y0, y), out var o) ? (o.X0, x) : (x, x);
            }
            foreach (var key in open.Keys.ToList()) if (open[key].LastX < x) { Close(key, open[key]); open.Remove(key); }
        }
        foreach (var (r, o) in open) Close(r, o);
        return new Result(rects, wet.Count, false, new CellSet(wet), null, null, level);
    }

    public static readonly (float X, float Y)[] ColumnSamples = { (0.5f, 0.5f), (0.1f, 0.1f), (0.9f, 0.1f), (0.1f, 0.9f), (0.9f, 0.9f) };


    public static int BlockedRays(BlockerIndex index, Vector2I c, double level, int rays)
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
