using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Mcp;

/// <summary>The tools that place, change, copy and remove objects.</summary>
public partial class LevelTools
{
    static string Known(string id) => string.Join(", ", Prefabs.Menu(true).Where(Offered).Select(p => p.Id).Where(i => i.Contains(id.Split('_')[0], StringComparison.OrdinalIgnoreCase)).Take(8)) is { Length: > 0 } s ? $" Do you mean {s}?" : " list_prefabs shows them.";

    /// <summary>The fields place_objects and change_objects share, written onto `o`. `fresh`: a new piece stands on the ground unless told otherwise.</summary>
    void Apply(Level l, PlacedObject o, JsonObject f, bool fresh)
    {
        var p = o.Prefab ?? throw new ToolError($"{o.PrefabId}: this editor does not know the prefab, so it cannot be changed.");
        float bottom = o.Position.Z - o.HalfHeightUu();
        if (Nums(f, "size", 3) is { } s)
        {
            if (s.Any(v => v < 0.01 || v > 200)) throw new ToolError("`size`: each side 0.01 to 200 m.");
            o.Size = new Vector3((float)s[0], (float)s[1], (float)s[2]) * 100;
        }
        if (Num(f, "yaw") is double yaw) o.Yaw = Mathf.PosMod((float)yaw, 360);
        if (Num(f, "pitch") is double pitch) o.Pitch = (float)pitch;
        if (Num(f, "roll") is double roll) o.Roll = (float)roll;
        if (Str(f, "material") is string m)
        {
            if (p.Kind != PrefabKind.Mesh) throw new ToolError($"{p.Id} is a model of the game and keeps its own look; only Build pieces take a material.");
            if (!Prefabs.Materials.Any(x => x.Id == m)) throw new ToolError($"No material \"{m}\". There are: {string.Join(", ", Prefabs.Materials.Select(x => x.Id))}.");
            o.Material = m;
        }
        if (Bool(f, "blocks_water") is bool bw) o.BlocksWater = bw;
        if (Str(f, "text") is string t) { if (p.TextKey == null && p.Kind != PrefabKind.Goal) throw new ToolError($"{p.Id} has no text."); o.Text = t; }
        if (f["settings"] is JsonObject set)
            foreach (var (k, _) in set)
            {
                if (p.Settings == null || !p.Settings.ContainsKey(k)) throw new ToolError($"{p.Id} has no setting \"{k}\"." + (p.Settings == null ? "" : $" It has: {string.Join(", ", p.Settings.Keys)}."));
                double v = Need(set, k); var (least, most) = Prefabs.SettingLimits(k, p.Settings.GetValueOrDefault("Mode") == 1);
                if (v < least || v > most) throw new ToolError(F($"`{k}` goes from {least:0} to {most:0}."));
                (o.Settings ??= new(p.Settings))[k] = v;
            }
        double x = Num(f, "x") * 100 ?? o.Position.X, y = Num(f, "y") * 100 ?? o.Position.Y;
        double z = bottom;
        if (Num(f, "z") is double zz) z = l.Zero + zz * 100;
        else if (Str(f, "on") is string on) z = TopOf(Find(l, on));
        else if (fresh || Bool(f, "on_ground") == true)
        {
            z = Surface(l, x, y);
            if (fresh && p.Sticks && f["pitch"] == null) o.Pitch = 90;
        }
        o.Position = new Vector3((float)x, (float)y, (float)z + o.HalfHeightUu());
        if ((f["x"] ?? f["y"]) != null && (Math.Abs(o.Position.X) > 30000 || Math.Abs(o.Position.Y) > 30000)) throw new ToolError("That is more than 300 m from the middle, where nobody gets to. The build area reaches 76 m.");
    }

    static double TopOf(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        return o.Position.Z + o.TurnedOffset().Z + 0.5 * (Math.Abs(ax.Z) * o.Size.X + Math.Abs(ay.Z) * o.Size.Y + Math.Abs(az.Z) * o.Size.Z);
    }

    static PlacedObject Find(Level l, string id) =>
        l.P.Objects.FirstOrDefault(o => l.Id(o) == id) ?? throw new ToolError($"There is no object \"{id}\". describe_level shows the ids.");

    string Place(JsonObject a) => Change(a, l =>
    {
        var list = List(a, "objects");
        if (list.Length > 500) throw new ToolError("At most 500 objects in one call.");
        var said = new List<string>(); var notes = new List<string>();
        for (int i = 0; i < list.Length; i++)
        {
            try
            {
                string id = Str(list[i], "prefab") ?? throw new ToolError("`prefab` is missing.");
                var p = Prefabs.Get(id) is { } g && Offered(g) ? g : throw new ToolError(id is "dirt" or "dirt_sphere" or "dirt_column" ? "Dirt goes with add_dirt." : id == "standing_water" ? "Standing water goes with add_water." : $"No prefab \"{id}\"." + Known(id));
                Need(list[i], "x"); Need(list[i], "y");
                var o = PlacedObject.Create(p, Vector3.Zero);
                Apply(l, o, list[i], fresh: true);
                bool moved = false;
                if (p.Unique && l.P.Objects.Find(q => q.PrefabId == id) is { } old) { l.Replace(old, o); moved = true; }
                else l.P.Objects.Add(o);
                said.Add((moved ? "moved " : "") + Line(l, o));
                if (BlockedOpening(l, o) is string shut) notes.Add(shut);
            }
            catch (ToolError e) { throw new ToolError($"Nothing was placed. objects[{i}]: {e.Message}"); }
        }
        return $"Placed {list.Length}:\n{Lines(said)}" + string.Concat(notes.Select(n => "Note: " + n + "\n"));
    });

    /// <summary>A row of walls along a line of points, joined without a gap or two faces in one place: at a right corner one wall
    /// ends where the next one's side is, at any other both reach past the corner by the same amount.</summary>
    string Walls(JsonObject a) => Change(a, l =>
    {
        if (a["points"] is not JsonArray raw || raw.Count < 2) throw new ToolError("`points` needs at least two [x, y].");
        var pts = raw.Select(n => n is JsonArray { Count: 2 } q && q[0] is JsonValue v0 && q[1] is JsonValue v1 && v0.TryGetValue(out double x) && v1.TryGetValue(out double y)
            ? new Vector2((float)Finite(x, "points"), (float)Finite(y, "points")) * 100 : throw new ToolError("Each point is [x, y] in metres.")).ToList();
        bool closed = Bool(a, "closed") ?? false;
        if (pts.Count > 2 && pts[0].DistanceTo(pts[^1]) < 1) { pts.RemoveAt(pts.Count - 1); closed = true; }
        if (closed && pts.Count < 3) throw new ToolError("A closed wall needs at least three points.");
        float h = (float)(Num(a, "height") ?? 3) * 100, thick = (float)(Num(a, "thickness") ?? 0.6) * 100;
        if (h < 10 || thick < 5 || h > 20000 || thick > 5000) throw new ToolError("`height` from 0.1 m, `thickness` from 0.05 m.");
        string material = Str(a, "material"), prefab = Str(a, "prefab") ?? "wall";
        if (prefab is not ("wall" or "dam_wall" or CrumblingWall.Id or "water_blocker" or "player_blocker")) throw new ToolError("`prefab` can be wall, dam_wall, crumbling_wall, water_blocker or player_blocker.");
        int n = closed ? pts.Count : pts.Count - 1;
        var dir = Enumerable.Range(0, n).Select(i => pts[(i + 1) % pts.Count] - pts[i]).ToArray();
        if (dir.Any(d => d.Length() < thick)) throw new ToolError("Two points are closer together than the wall is thick.");
        double bottom = Num(a, "z") is double z ? l.Zero + z * 100
            : Enumerable.Range(0, n).SelectMany(i => Enumerable.Range(0, 21).Select(k => pts[i] + dir[i] * k / 20)).Min(q => Surface(l, q.X, q.Y));   // no gap under it on a slope
        // how far wall i reaches past the corner at its end and its start
        (float End, float Start) Joint(int i, int next)
        {
            float turn = Mathf.Abs(dir[i].AngleTo(dir[next]));
            if (turn < 0.01f) return (0, 0);
            if (Mathf.Abs(turn - Mathf.Pi / 2) < 0.02f) return (-thick / 2, thick / 2);
            float over = thick / 2 * Mathf.Tan(Mathf.Min(turn, 2.6f) / 2);
            return (over, over);
        }
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            float start = closed || i > 0 ? Joint((i + n - 1) % n, i).Start : 0, end = closed || i < n - 1 ? Joint(i, (i + 1) % n).End : 0;
            var u = dir[i].Normalized();
            Vector2 from = pts[i] - u * start, to = pts[i] + dir[i] + u * end, mid = (from + to) / 2;
            var o = PlacedObject.Create(Prefabs.Get(prefab), Vector3.Zero);
            o.Size = new Vector3(from.DistanceTo(to), thick, h);
            o.Yaw = Mathf.PosMod(Mathf.Snapped(Mathf.RadToDeg(u.Angle()), 0.001f), 360);
            if (material != null) Apply(l, o, new JsonObject { ["material"] = material }, false);
            o.Position = new Vector3(mid.X, mid.Y, (float)bottom + o.HalfHeightUu());
            l.P.Objects.Add(o);
            sb.AppendLine(Line(l, o));
        }
        string thin = thick < 59 && prefab == "wall" ? "\nNote: walls thinner than 0.6 m let deep water through in the game." : "";
        return $"Built {n} walls, underside at {M(bottom - l.Zero)} m, top at {M(bottom + h - l.Zero)} m:\n{sb}{thin}";
    });

    string ChangeObjects(JsonObject a) => Change(a, l =>
    {
        var move = Nums(a, "move", 3); var said = new List<string>();
        var fields = (JsonObject)a.DeepClone(); fields.Remove("level"); fields.Remove("ids"); fields.Remove("move");
        if (move == null && fields.Count == 0) throw new ToolError("Nothing to change: give `move` or fields such as yaw, size, material.");
        var ids = Ids(a);
        foreach (string id in ids.Distinct())
        {
            var old = Find(l, id); var o = old.Clone();
            if (move != null) o.Position += new Vector3((float)move[0], (float)move[1], (float)move[2]) * 100;
            if (fields.Count > 0) Apply(l, o, fields, fresh: false);
            l.Replace(old, o);
            said.Add(Line(l, o));
        }
        return "Changed:\n" + Lines(said);
    });

    string CopyObjects(JsonObject a) => Change(a, l =>
    {
        var move = Nums(a, "move", 3) ?? new double[3]; float turn = (float)(Num(a, "turn") ?? 0);
        double many = Num(a, "times") ?? 1; int times = many is >= 1 and <= 100 ? (int)many : throw new ToolError("`times` from 1 to 100.");
        var src = Ids(a).Distinct().Select(id => Find(l, id)).ToList();
        if (src.Count * times > 1000) throw new ToolError("At most 1000 copies in one call.");
        if (src.Find(o => o.Prefab?.Unique == true) is { } one) throw new ToolError($"There can be only one {one.PrefabId}.");
        if (move.All(v => v == 0) && turn == 0) throw new ToolError("Give `move` or `turn`, or the copies lie inside the originals.");
        var mid = src.Aggregate(Vector3.Zero, (s, o) => s + o.Position) / src.Count; var said = new List<string>();
        for (int k = 1; k <= times; k++)
            foreach (var s in src)
            {
                var o = s.Clone(); float r = Mathf.DegToRad(turn * k); var d = s.Position - mid;
                o.Position = mid + new Vector3(d.X * Mathf.Cos(r) - d.Y * Mathf.Sin(r), d.X * Mathf.Sin(r) + d.Y * Mathf.Cos(r), d.Z) + new Vector3((float)move[0], (float)move[1], (float)move[2]) * 100 * k;
                o.Yaw = Mathf.PosMod(o.Yaw + turn * k, 360);
                l.P.Objects.Add(o);
                said.Add(Line(l, o));
            }
        return $"Copied, {said.Count} new:\n" + Lines(said);
    });

    string Remove(JsonObject a) => Change(a, l =>
    {
        var ids = Ids(a).ToHashSet(); var gone = new HashSet<string>();
        bool Take(string id) { if (!ids.Contains(id)) return false; gone.Add(id); return true; }
        l.P.Objects.RemoveAll(o => Take(l.Id(o)));
        l.P.Areas.RemoveAll(d => Take(l.Id(d)));
        l.P.Spheres.RemoveAll(s => Take(l.Id(s)));
        l.P.Water.RemoveAll(w => Take(l.Id(w)));
        var none = ids.Except(gone).ToList();
        if (none.Count > 0) throw new ToolError($"Nothing was removed: there is no {string.Join(", ", none)}. describe_level shows the ids.");
        return $"Removed {gone.Count}: {string.Join(", ", gone.Take(40))}{(gone.Count > 40 ? " ..." : "")}. undo brings them back.";
    });
}
