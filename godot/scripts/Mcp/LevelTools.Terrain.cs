using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Mcp;

/// <summary>Dirt, water, the check and the pictures of LevelTools.</summary>
public partial class LevelTools
{
    static readonly double Reach = -DirtAreas.MinVoxel * GameUnits.Voxel / 100;   // the build area, m from the middle

    // ---------------------------------------------------------------- describing
    static IEnumerable<string> DirtLines(Level l, Func<double, double, bool> near)
    {
        const double v = GameUnits.Voxel;
        foreach (var g in l.P.Areas.Select((a, i) => (a, i)).GroupBy(t => l.Id(t.a)))
        {
            double x0 = g.Min(t => t.a.X0) * v, x1 = (g.Max(t => t.a.X1) + 1) * v, y0 = g.Min(t => t.a.Y0) * v, y1 = (g.Max(t => t.a.Y1) + 1) * v;
            if (!near((x0 + x1) / 2, (y0 + y1) / 2)) continue;
            var a = g.First().a;
            string kind = a.Map != null ? "hill" : g.Count() > 1 ? $"fill of {g.Count()} rectangles" : a.Column ? "block" : "area";
            yield return $"{g.Key} {kind} x {M(x0)} to {M(x1)}, y {M(y0)} to {M(y1)}, {M(g.Max(t => l.Dirt.RaiseOf(t.a)))} m high, top at {M(g.Max(t => l.Dirt.HighestTopUu(t.i)) - l.Zero)}";
        }
        foreach (var g in l.P.Spheres.GroupBy(s => l.Id(s)))
        {
            var s = g.First(); if (!near(s.X * v, s.Y * v)) continue;
            yield return $"{g.Key} {(g.Count() > 1 ? $"brush stroke of {g.Count()} points from" : "ball at")} x {M(s.X * v)} y {M(s.Y * v)} z {M(GameUnits.VoxelToWorldZ(s.Z) - l.Zero)} (middle), radius {M(s.R * v)}";
        }
    }

    static IEnumerable<string> WaterLines(Level l, Func<double, double, bool> near)
    {
        const double c = WaterLayer.CellUu;
        foreach (var g in l.P.Water.GroupBy(w => l.Id(w)))
        {
            double x0 = g.Min(w => w.X0) * c, x1 = (g.Max(w => w.X1) + 1) * c, y0 = g.Min(w => w.Y0) * c, y1 = (g.Max(w => w.Y1) + 1) * c;
            if (!near((x0 + x1) / 2, (y0 + y1) / 2)) continue;
            double top = g.Max(w => w.Level), low = g.Min(w => l.Water.LowestGround(w));
            yield return $"{g.Key} x {M(x0)} to {M(x1)}, y {M(y0)} to {M(y1)}, surface at {M(top - l.Zero)}, up to {M(top - low)} m deep";
        }
    }

    // ---------------------------------------------------------------- dirt
    string AddDirt(JsonObject a) => Change(a, l =>
    {
        var list = List(a, "dirt"); var sb = new StringBuilder();
        for (int i = 0; i < list.Length; i++)
        {
            try { sb.AppendLine(OneDirt(l, list[i])); l.Refresh(); }
            catch (ToolError e) { throw new ToolError($"No dirt was added. dirt[{i}]: {e.Message}"); }
        }
        return "Added:\n" + sb;
    });

    static void InArea(double x, double y, string what)
    {
        if (Math.Abs(x) > Reach || Math.Abs(y) > Reach) throw new ToolError(F($"{what} only fits inside the build area, x and y from -{Reach:0.#} to {Reach:0.#} m."));
    }

    string OneDirt(Level l, JsonObject d)
    {
        const double v = GameUnits.Voxel;
        double height = (Num(d, "height") ?? 0.5) * 100;
        string type = Str(d, "type") ?? "area";
        if (type is "area" or "fill" or "hill" && (height < 10 || height > 5000)) throw new ToolError("`height` from 0.1 to 50 m.");
        string Say(DirtAreas.Area made) { l.Refresh(); string id = l.Id(made); return DirtLines(l, (_, _) => true).First(s => s.StartsWith(id + " ")); }
        switch (type)
        {
            case "area":
            {
                double x0 = Need(d, "x0"), y0 = Need(d, "y0"), x1 = Need(d, "x1"), y1 = Need(d, "y1");
                InArea(x0, y0, "Dirt"); InArea(x1, y1, "Dirt");
                int V(double m) => (int)Math.Round(m * 100 / v);
                int ax = V(Math.Min(x0, x1)), bx = Math.Max(ax, V(Math.Max(x0, x1)) - 1), ay = V(Math.Min(y0, y1)), by = Math.Max(ay, V(Math.Max(y0, y1)) - 1);
                var area = DirtAreas.MakeArea(new Vector2I(ax, ay), new Vector2I(bx, by)) with { Raise = height, Flat = Bool(d, "level_top") ?? false };
                l.P.Areas.Add(area);
                return Say(area);
            }
            case "hill":
            {
                double x = Need(d, "x"), y = Need(d, "y"), r = Need(d, "radius");
                InArea(Math.Abs(x) + r, Math.Abs(y) + r, "The hill");
                if (r < 0.6) throw new ToolError("`radius` from 0.6 m.");
                int cx0 = Vox((x - r) * 100), cx1 = Vox((x + r) * 100), cy0 = Vox((y - r) * 100), cy1 = Vox((y + r) * 100), w = cx1 - cx0 + 1, h = cy1 - cy0 + 1;
                var map = new float[w * h];
                for (int iy = 0; iy < h; iy++)
                for (int ix = 0; ix < w; ix++)
                {
                    double q = new Vector2((float)((cx0 + ix + 0.5) * v / 100 - x), (float)((cy0 + iy + 0.5) * v / 100 - y)).Length() / r;
                    double up = q >= 1 ? 0 : height * (0.5 + 0.5 * Math.Cos(Math.PI * q));
                    map[iy * w + ix] = up < 5 ? float.NaN : (float)up;
                }
                var hill = new HillMap(w, h, map);
                var area = new DirtAreas.Area(cx0, cy0, cx1, cy1, hill.Max, Map: hill);
                l.P.Areas.Add(area);
                return Say(area);
            }
            case "fill":
            {
                double x = Need(d, "x"), y = Need(d, "y"); InArea(x, y, "Dirt");
                var c = new Vector2I(Cell(x), Cell(y));
                double level = l.Water.Ground(c.X, c.Y) + height;
                var index = WaterFill.BuildIndex(l.P.Objects);
                c = WaterFill.FreeCell(index, l.Water.Ground, c, new Vector2((float)x, (float)y) * 100, level);
                var f = WaterFill.Run(index, l.Water.Ground, c, level, 60000, 1, null, true, wayOut: true);
                if (f.Leaks) throw new ToolError("This spot is not walled in, so a fill has no edge. " + WayOut(f) + " Close it, or use an `area`.");
                var rects = f.Cells == 0 ? null : WaterFill.Rectangles(f.Wet.Select(w => new Vector2I(w.X >> 1, w.Y >> 1)).Where(DirtAreas.Inside).ToHashSet());
                if (rects is not { Count: > 0 }) throw new ToolError("There is nothing to fill here (inside a wall?).");
                int group = rects.Count > 1 ? l.Dirt.NewAreaGroup() : 0;
                var made = rects.Select(r => { var q = new DirtAreas.Area(r.X0, r.Y0, r.X1, r.Y1, 10, Flat: true, Group: group, Solid: true); return q with { Raise = Math.Max(10, level - l.Dirt.HighestSurfaceUu(q)) }; }).ToList();
                l.P.Areas.AddRange(made);
                return Say(made[0]);
            }
            case "ball" or "stroke":
            {
                double r = Need(d, "radius");
                if (r is < 0.3 or > 15) throw new ToolError("`radius` from 0.3 to 15 m.");
                var pts = type == "ball" ? new[] { new[] { Need(d, "x"), Need(d, "y"), Num(d, "z") ?? double.NaN } }
                    : d["points"] is JsonArray { Count: >= 2 } raw ? raw.Select(n => n is JsonArray { Count: 2 or 3 } q ? q.Select(e => e is JsonValue val && val.TryGetValue(out double t) ? t : throw new ToolError("`points`: numbers only.")).Append(double.NaN).Take(3).ToArray() : throw new ToolError("Each point is [x, y] or [x, y, z].")).ToArray()
                    : throw new ToolError("A stroke needs `points`: at least two [x, y] or [x, y, z].");
                foreach (var q in pts) InArea(Math.Abs(q[0]), Math.Abs(q[1]), "Dirt");
                // z: the middle of the ball; without one half of it stands out of the ground
                var at = pts.Select(q => new Vector3((float)(q[0] * 100 / v), (float)(q[1] * 100 / v), (float)GameUnits.WorldZToVoxel(double.IsNaN(q[2]) ? Surface(l, q[0] * 100, q[1] * 100) : l.Zero + q[2] * 100))).ToList();
                if (type == "ball") { var one = new DirtAreas.Sphere(at[0].X, at[0].Y, at[0].Z, r * 100 / v); l.P.Spheres.Add(one); return $"{l.Id(one)} ball, radius {M(r * 100)}"; }
                int id = l.Dirt.NextStrokeId();
                var stroke = at.Select(q => new DirtAreas.Sphere(q.X, q.Y, q.Z, r * 100 / v, id)).ToList();
                l.P.Spheres.AddRange(stroke);
                return $"{l.Id(stroke[0])} brush stroke of {stroke.Count} points, radius {M(r * 100)}";
            }
        }
        throw new ToolError($"No dirt type \"{type}\". There are: area, hill, fill, ball, stroke.");
    }

    // ---------------------------------------------------------------- water
    const int PoolCap = 400000;

    /// <summary>Where a fill runs out, in words with places.</summary>
    static string WayOut(WaterFill.Result r)
    {
        static string At(Vector2I c) => F($"({(c.X + 0.5) * 0.15:0.##}, {(c.Y + 0.5) * 0.15:0.##})");
        if (r.Out is { Gaps.Count: > 0 } way) return "It runs out through " + string.Join(" and ", way.Gaps.Select(g => F($"a gap {g.Wide:0.##} m wide between {At(g.A)} and {At(g.B)}"))) + ".";
        if (r.LeakEdge is { } e) return $"It runs over open ground to the edge of the build area near {At(e)}.";
        if (r.Seen is not { Count: > 0 } seen) return F($"It covers more than {PoolCap * 0.0225:0} m².");
        var first = seen.First(); var far = seen.MaxBy(c => (c - first).LengthSquared());
        return F($"It covers more than {PoolCap * 0.0225:0} m²") + $" and gets as far as {At(far)}.";
    }

    string AddWater(JsonObject a) => Change(a, l =>
    {
        double x = Need(a, "x"), y = Need(a, "y");
        InArea(x, y, "Water");
        var c = new Vector2I(Cell(x), Cell(y));
        double floor = l.Water.Ground(c.X, c.Y);
        double level = Num(a, "surface") is double s ? l.Zero + s * 100 : floor + (Num(a, "depth") ?? throw new ToolError("Give `depth` (over the ground at x, y) or `surface` (height of the water).")) * 100;
        if (level < floor + 5) throw new ToolError($"The water would lie under the ground here (ground {M(floor - l.Zero)} m).");
        var index = WaterFill.BuildIndex(l.P.Objects);
        c = WaterFill.FreeCell(index, l.Water.Ground, c, new Vector2((float)x, (float)y) * 100, level);
        var r = WaterFill.RunPool(index, l.Water.Ground, c, floor, level, PoolCap);
        if (r.Leaks)
        {
            string low = WaterFill.HoldsUpTo(index, l.Water.Ground, c, floor, level - floor, PoolCap) is double deep ? $" It holds water {M(deep)} m deep (surface at {M(floor + deep - l.Zero)}): the walls or banks are too low, or open, above that." : "";
            throw new ToolError($"No water added: this place does not hold water {M(level - floor)} m deep (surface at {M(level - l.Zero)}). {WayOut(r)}{low} Water needs walls or higher ground all round; water_blocker pieces (invisible) can close an opening.");
        }
        if (r.Cells == 0) throw new ToolError("No water added: a wall stands on this spot, choose one inside the basin.");
        // the basin's water of before is replaced
        var old = l.P.Water.Where(w => r.Wet.Any(q => q.X >= w.X0 && q.X <= w.X1 && q.Y >= w.Y0 && q.Y <= w.Y1)).Select(w => l.Id(w)).ToHashSet();
        l.P.Water.RemoveAll(w => old.Contains(l.Id(w)));
        int group = l.P.Water.Count == 0 ? 1 : l.P.Water.Max(w => w.Group) + 1;
        l.P.Water.AddRange(r.Rects.Select(w => w with { Pool = true, Group = group }));
        l.Refresh();
        string id = l.Id(l.P.Water[^1]);
        double vol = l.Water.VolumeM3();
        return WaterLines(l, (_, _) => true).First(w => w.StartsWith(id + " ")) + F($", {r.Cells * 0.0225:0.#} m²") + (old.Count > 0 ? " (instead of the water that was there)" : "") +
               (vol > WaterLayer.VolumeLimitM3 ? F($"\nToo much water in the level: {vol:0} m³. Above {WaterLayer.VolumeLimitM3:0} m³ the game's water glitches.") : "");
    });

    // ---------------------------------------------------------------- the check
    static bool Solid(PlacedObject o) => o.Prefab is { Kind: PrefabKind.Mesh } && o.PrefabId is not ("ladder" or "wall_door" or "wall_window" or "wall_pipe" or "ramp");
    static bool Inside(PlacedObject o, Vector3 p, float grow)
    {
        var (x, y, z) = o.UnrealAxes(); var d = p - o.Position - o.TurnedOffset();
        return Math.Abs(d.Dot(x)) < o.Size.X / 2 + grow && Math.Abs(d.Dot(y)) < o.Size.Y / 2 + grow && Math.Abs(d.Dot(z)) < o.Size.Z / 2 + grow;
    }

    /// <summary>A door or window whose opening another wall fills (a door put onto a finished wall): what to do; null: open.</summary>
    static string BlockedOpening(Level l, PlacedObject o)
    {
        if (o.PrefabId is not ("wall_door" or "wall_window")) return null;
        var mid = o.Position + o.TurnedOffset(); if (o.PrefabId == "wall_door") mid.Z += 105 - o.Size.Z / 2;   // the middle of the 2.1 m doorway
        return l.P.Objects.Find(q => q != o && Solid(q) && q.PrefabId is not ("water_blocker" or "player_blocker") && Inside(q, mid, 0)) is { } wall
            ? $"{l.Id(o)} {o.PrefabId} is blocked: {l.Id(wall)} {wall.PrefabId} stands in its opening. Leave a gap for it: two shorter walls in place of {l.Id(wall)}." : null;
    }

    /// <summary>How deep two boxes lie in each other (uu, the shortest way out); 0 or less: they do not.</summary>
    static float Overlap(PlacedObject a, PlacedObject b)
    {
        var d = b.Position + b.TurnedOffset() - a.Position - a.TurnedOffset();
        if (d.Length() > (a.Size.Length() + b.Size.Length()) / 2) return 0;
        var (ax, ay, az) = a.UnrealAxes(); var (bx, by, bz) = b.UnrealAxes(); float least = float.MaxValue;
        static float Half(PlacedObject o, Vector3 n) { var (x, y, z) = o.UnrealAxes(); return (Math.Abs(x.Dot(n)) * o.Size.X + Math.Abs(y.Dot(n)) * o.Size.Y + Math.Abs(z.Dot(n)) * o.Size.Z) / 2; }
        foreach (var n in new[] { ax, ay, az, bx, by, bz }) least = Math.Min(least, Half(a, n) + Half(b, n) - Math.Abs(d.Dot(n)));
        return least;
    }

    string Check(JsonObject a)
    {
        var l = Open(a); var objs = l.P.Objects; var bad = new List<string>(); var warn = new List<string>();
        if (!EditorScreen.HasWater(objs, l.P.Water.Count)) bad.Add("No water: DrainSim does not load a level without. Use add_water, a water_source or a flood_inflow.");
        var start = objs.Find(o => o.Prefab?.Kind == PrefabKind.PlayerStart); var truck = objs.Find(o => o.Prefab?.Kind == PrefabKind.TruckSpawn);
        if (start == null) bad.Add("No player_start.");
        if (truck == null) bad.Add("No truck_spawn (the van with the pump and tools).");
        var goals = objs.Where(o => o.Prefab?.Kind == PrefabKind.Goal).ToList();
        if (goals.Count == 0) bad.Add("No goal_area: the level never ends.");
        else if (EditorScreen.HasWater(objs, l.P.Water.Count) && EditorScreen.DryGoalsText(objs, l.Water) is string dry) bad.Add(dry);
        var probe = new SceneExporter { Water = l.Water };
        foreach (var g in goals) if (l.P.Water.Count > 0 && probe.StartDepth(g) <= 0) warn.Add($"{l.Id(g)} goal_area is dry at the start (fine only when water flows into it).");
        double vol = l.Water.VolumeM3();
        if (vol > WaterLayer.VolumeLimitM3) bad.Add(F($"Too much standing water: {vol:0} m³, at most {WaterLayer.VolumeLimitM3:0}."));

        foreach (var o in new[] { start, truck }.Where(o => o != null))
        {
            var mid = o.Position + new Vector3(0, 0, 100);
            if (objs.Find(q => q != o && Solid(q) && Inside(q, mid, 20)) is { } hit) bad.Add($"{l.Id(o)} {o.PrefabId} stands inside {l.Id(hit)} {hit.PrefabId}.");
            double under = o.Position.Z - Surface(l, o.Position.X, o.Position.Y);
            if (under < -10) bad.Add($"{l.Id(o)} {o.PrefabId} is {M(-under)} m under the ground.");
            else if (under > 100 && !objs.Any(q => q != o && Solid(q) && Inside(q, o.Position - new Vector3(0, 0, 30), 10))) bad.Add($"{l.Id(o)} {o.PrefabId} hangs {M(under)} m in the air.");
            double wet = l.Water.LevelAt(Cell(o.Position.X / 100), Cell(o.Position.Y / 100));
            if (!double.IsNaN(wet) && wet > o.Position.Z + 20) warn.Add($"{l.Id(o)} {o.PrefabId} stands in water {M(wet - o.Position.Z)} m deep.");
        }
        foreach (var o in objs)
        {
            if (o.Prefab == null) { warn.Add($"{l.Id(o)}: unknown prefab {o.PrefabId}."); continue; }
            if (Math.Abs(o.Position.X) > 7680 || Math.Abs(o.Position.Y) > 7680) { if (o.Prefab.Kind != PrefabKind.Mesh) warn.Add($"{l.Id(o)} {o.PrefabId} is outside the build area (no water or dirt there)."); continue; }
            if (o.Prefab.Sticks || o.Prefab.Hangs || o.Prefab.WallMount || o.Prefab.Shape == PrefabShape.Zone) continue;
            double top = TopOf(l, o), ground = Surface(l, o.Position.X, o.Position.Y);
            if (top < ground - 5) warn.Add($"{l.Id(o)} {o.PrefabId} is completely under the ground.");
            else if (o.Prefab.Kind == PrefabKind.Game)
            {
                float bottom = o.Position.Z - o.HalfHeightUu();
                if (bottom > ground + 30 && !objs.Any(q => q != o && q.Prefab != null && Inside(q, new Vector3(o.Position.X, o.Position.Y, bottom - 10), 15))) warn.Add($"{l.Id(o)} {o.PrefabId} hangs {M(bottom - ground)} m in the air.");
            }
        }
        foreach (var o in objs) if (BlockedOpening(l, o) is string shut) bad.Add(shut);
        // a building or vehicle standing through other things (by their boxes: what is meant to stand inside it is listed too)
        static bool Counts(PlacedObject o) => o.Prefab is { Sticks: false, Hangs: false, WallMount: false } p && p.Kind is PrefabKind.Mesh or PrefabKind.Game && p.Shape != PrefabShape.Zone && p.Group is not ("Nature" or "Hand tools" or "Lights");
        var big = objs.Where(o => Counts(o) && o.Prefab.Kind == PrefabKind.Game && Math.Min(o.Size.X, o.Size.Y) > 150 && o.Size.Z > 100).OrderByDescending(o => o.Size.X * o.Size.Y).Take(200).ToList();
        var told = new HashSet<PlacedObject>();
        foreach (var o in big)
        {
            told.Add(o);
            var hit = objs.Where(q => !told.Contains(q) && Counts(q) && Overlap(o, q) > 40).ToList();
            if (hit.Count > 0) warn.Add($"{l.Id(o)} {o.PrefabId} ({M(o.Size.X)} x {M(o.Size.Y)} m) stands through {string.Join(", ", hit.Take(6).Select(q => $"{l.Id(q)} {q.PrefabId}"))}{(hit.Count > 6 ? $" and {hit.Count - 6} more" : "")}. Fine only for things meant to be inside it.");
        }
        foreach (var g in objs.GroupBy(o => (o.PrefabId, o.Position.Snapped(new Vector3(1, 1, 1)), Mathf.Round(Mathf.PosMod(o.Yaw, 180)))).Where(g => g.Count() > 1))
            warn.Add($"{string.Join(", ", g.Select(o => l.Id(o)))}: the same {g.Key.PrefabId} in the same place.");
        var sb = new StringBuilder(bad.Count == 0 ? "Everything the game needs is there." : $"{bad.Count} to fix:");
        sb.AppendLine(); foreach (var s in bad) sb.AppendLine("- " + s);
        if (warn.Count > 0) { sb.AppendLine($"{warn.Count} to look at:"); foreach (var s in warn.Take(40)) sb.AppendLine("- " + s); if (warn.Count > 40) sb.AppendLine($"... and {warn.Count - 40} more."); }
        sb.Append("This does not play the level: take a picture, and let a person try it in the game.");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- pictures
    const float PicFov = 75;   // sideways, for 16:9
    static readonly float HalfV = Mathf.Atan(Mathf.Tan(Mathf.DegToRad(PicFov) / 2) * 9 / 16);

    /// <summary>The middle and radius (uu) of everything placed.</summary>
    static (Vector3 Mid, float R) Extent(Level l)
    {
        var lo = Vector3.One * float.MaxValue; var hi = -lo;
        void Add(Vector3 p, float r) { lo = lo.Min(p - Vector3.One * r); hi = hi.Max(p + Vector3.One * r); }
        foreach (var o in l.P.Objects.Where(o => Math.Abs(o.Position.X) < 9000 && Math.Abs(o.Position.Y) < 9000)) { var m = o.Position + o.TurnedOffset(); var (ax, ay, az) = o.UnrealAxes(); var e = ax.Abs() * o.Size.X / 2 + ay.Abs() * o.Size.Y / 2 + az.Abs() * o.Size.Z / 2; Add(m - e, 0); Add(m + e, 0); }
        foreach (var w in l.P.Water) { Add(new Vector3((float)(w.X0 * WaterLayer.CellUu), (float)(w.Y0 * WaterLayer.CellUu), (float)w.Level), 0); Add(new Vector3((float)(w.X1 * WaterLayer.CellUu), (float)(w.Y1 * WaterLayer.CellUu), (float)w.Level), 0); }
        foreach (var d in l.P.Areas) { float z = (float)Surface(l, (d.X0 + d.X1) * 15, (d.Y0 + d.Y1) * 15); Add(new Vector3(d.X0 * 30, d.Y0 * 30, z), 0); Add(new Vector3(d.X1 * 30, d.Y1 * 30, z), 0); }
        foreach (var s in l.P.Spheres) Add(new Vector3((float)s.X * 30, (float)s.Y * 30, (float)GameUnits.VoxelToWorldZ(s.Z)), (float)s.R * 30);
        if (lo.X > hi.X) return (new Vector3(0, 0, (float)l.Zero), 1500);
        return ((lo + hi) / 2, Math.Max(300, (hi - lo).Length() / 2));
    }

    /// <summary>The camera of one view: position (uu), yaw and pitch (Unreal degrees), and how to read the picture.</summary>
    static (Vector3 At, float Yaw, float Pitch, string Say) CameraOf(Level l, JsonObject v)
    {
        string kind = Str(v, "view") ?? (v["camera"] != null ? "camera" : "overview");
        var (mid, r) = Extent(l);
        if (Nums(v, "around", 3) is { } ar)
        {
            if (ar[2] <= 0) throw new ToolError("`around`: [x, y, radius], radius over 0.");
            mid = new Vector3((float)ar[0] * 100, (float)ar[1] * 100, (float)Surface(l, ar[0] * 100, ar[1] * 100) + 100); r = (float)Math.Max(1, ar[2]) * 100;
        }
        float yaw = (float)(Num(v, "yaw") ?? (kind == "top" ? 0 : 45)), pitch = Mathf.Clamp((float)(Num(v, "pitch") ?? -35), -89, 89);
        if (kind == "camera")
        {
            var c = Nums(v, "camera", 3) ?? throw new ToolError("`camera` is missing: [x, y, z] in metres.");
            var at = new Vector3((float)c[0] * 100, (float)c[1] * 100, (float)(l.Zero + c[2] * 100));
            if (Nums(v, "look_at", 3) is { } t)
            {
                var d = new Vector3((float)t[0] * 100, (float)t[1] * 100, (float)(l.Zero + t[2] * 100)) - at;
                if (d.Length() < 1) throw new ToolError("`look_at` is where the camera stands.");
                yaw = Mathf.RadToDeg(Mathf.Atan2(d.Y, d.X)); pitch = Mathf.Clamp(Mathf.RadToDeg(Mathf.Atan2(d.Z, new Vector2(d.X, d.Y).Length())), -89, 89);
            }
            return (at, yaw, pitch, F($"camera at {c[0]:0.#}, {c[1]:0.#}, {c[2]:0.#}, looking along yaw {yaw:0}, pitch {pitch:0}"));
        }
        if (kind == "top") return (mid + new Vector3(0, 0, r / Mathf.Tan(HalfV) + r * 0.3f), yaw, -89.9f, $"from above around x {M(mid.X)}, y {M(mid.Y)}; " + (yaw == 0 ? "+x is up, +y is right" : F($"up is yaw {yaw:0}")));
        if (kind != "overview") throw new ToolError($"No view \"{kind}\". There are: overview, top, camera.");
        float ry = Mathf.DegToRad(yaw), rp = Mathf.DegToRad(pitch);
        var look = new Vector3(Mathf.Cos(rp) * Mathf.Cos(ry), Mathf.Cos(rp) * Mathf.Sin(ry), Mathf.Sin(rp));
        var eye = mid - look * (r * 0.8f / Mathf.Sin(HalfV));
        eye.Z = Math.Max(eye.Z, (float)Surface(l, eye.X, eye.Y) + 150);
        return (eye, yaw, pitch, F($"around x {mid.X / 100:0.#}, y {mid.Y / 100:0.#}, looking along yaw {yaw:0} (0 = +x, 90 = +y), pitch {pitch:0}"));
    }

    /// <summary>Pictures come from a second editor with a real (minimized) window: this one draws nothing.</summary>
    async Task<JsonArray> Picture(JsonObject a)
    {
        var l = Open(a);
        var views = a["views"] is JsonArray { Count: > 0 } ? List(a, "views") : new[] { a };
        if (views.Length > 4) throw new ToolError("At most 4 views in one call.");
        var cams = views.Select(v => CameraOf(l, v)).ToList();
        string dir = System.IO.Directory.CreateTempSubdirectory("dsme-mcp-").FullName;
        try
        {
            string[] files = cams.Select((_, i) => System.IO.Path.Combine(dir, $"{i}.png")).ToArray();
            string list = System.IO.Path.Combine(dir, "list.txt");
            System.IO.File.WriteAllLines(list, cams.Select((c, i) => F($"{files[i]}|{c.At.X:0.#} {c.At.Y:0.#} {c.At.Z:0.#} {c.Yaw:0.##} {c.Pitch:0.##}")));
            var info = new System.Diagnostics.ProcessStartInfo(OS.GetExecutablePath()) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
            if (!OS.HasFeature("template")) { info.ArgumentList.Add("--path"); info.ArgumentList.Add(ProjectSettings.GlobalizePath("res://")); }
            foreach (var s in new[] { "--", "--background", "--projects", Dir, "--open", l.P.Folder, "--shot-list", list, "--size", "1280x720", "--fov", PicFov.ToString(CultureInfo.InvariantCulture) }) info.ArgumentList.Add(s);
            if (Bool(a, "markers") == false) info.ArgumentList.Add("--no-markers");
            using var p = System.Diagnostics.Process.Start(info) ?? throw new ToolError("The editor could not be started for a picture.");
            p.StandardInput.Close();
            var said = Task.WhenAll(p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
            var ended = p.WaitForExitAsync();
            if (await Task.WhenAny(ended, Task.Delay(60000)) != ended) { p.Kill(entireProcessTree: true); throw new ToolError("The picture took longer than a minute and was given up."); }
            if (!files.All(System.IO.File.Exists))
            {
                GD.PrintErr(string.Join("\n", await said));
                throw new ToolError("No picture: the editor could not open a window (pictures need a desktop session with a graphics card). The other tools work without.");
            }
            var res = new JsonArray();
            for (int i = 0; i < files.Length; i++)
            {
                var img = Image.LoadFromFile(files[i]);
                res.Add(Text($"Picture {i + 1}: {cams[i].Say}"));
                res.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(img.SaveJpgToBuffer(0.85f)), ["mimeType"] = "image/jpeg" });
                if (i == 0 && !System.IO.File.Exists(l.P.ThumbnailPath)) { img.Resize(640, 360, Image.Interpolation.Lanczos); img.SaveJpg(l.P.ThumbnailPath, 0.85f); }   // the card in the level list
            }
            return res;
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } }   // (the folder made above)
    }
}
