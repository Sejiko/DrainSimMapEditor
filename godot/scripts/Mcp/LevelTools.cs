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

/// <summary>
/// What an AI can do with levels (McpServer). It works on the saved levels, without an open editor: every change is written to
/// level.json at once, the level as it was before the first one goes to backups/. Lengths are in metres here; heights
/// count from the bare ground in the middle of the map (Unreal's -3186 means nothing to anybody).
/// The tools' texts and inputs are in LevelTools.Schema.cs, dirt, water and pictures in LevelTools.Terrain.cs.
/// </summary>
public partial class LevelTools : Node
{
    readonly App _app;
    public LevelTools(App app) => _app = app;
    LevelTools() { }
    string Dir => _app.Settings.EffectiveProjectsDir;

    // ---------------------------------------------------------------- an open level
    sealed record State(PlacedObject[] Objects, DirtAreas.Area[] Areas, DirtAreas.Sphere[] Spheres, WaterLayer.Body[] Water, string Description, int Weather, bool Superflat);

    /// <summary>A level being worked on. Pieces are never changed in place: a changed one is a new object under the same id, so
    /// an undo step is just the list as it was.</summary>
    sealed class Level
    {
        public LevelProject P;
        public Landscape Land;
        public DirtAreas Dirt;
        public WaterLayer Water;
        public double Zero;
        public bool BackedUp;
        public readonly List<State> Undo = new();
        readonly Dictionary<object, string> _ids = new();
        int _next = 1;

        // the ids live in ai_ids.json beside level.json, each with what tells its piece apart, so the next session (and one after a
        // change in the editor) finds the same piece under the same id
        const string IdFile = "ai_ids.json";
        static string R(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
        IEnumerable<(char Kind, object Key, string Mark)> Pieces() =>
            P.Objects.Select(o => ('o', (object)o, $"{o.PrefabId} {R(o.Position.X)} {R(o.Position.Y)} {R(o.Position.Z)}"))
            .Concat(P.Areas.Select(a => ('d', KeyOf(a), $"area {a.X0} {a.Y0} {a.X1} {a.Y1} {R(a.Raise)}")))
            .Concat(P.Spheres.Select(s => ('d', KeyOf(s), $"ball {R(s.X)} {R(s.Y)} {R(s.Z)} {R(s.R)}")))
            .Concat(P.Water.Select(w => ('w', KeyOf(w), $"water {w.X0} {w.Y0} {w.X1} {w.Y1}")));
        public void ReadIds()
        {
            var known = new Dictionary<string, Queue<string>>();
            try
            {
                string f = System.IO.Path.Combine(P.Folder, IdFile);
                if (System.IO.File.Exists(f) && JsonNode.Parse(System.IO.File.ReadAllText(f)) is JsonObject d)
                {
                    _next = Math.Max(1, (int)d["next"]);
                    foreach (var n in d["ids"].AsArray())
                    {
                        string mark = (string)n[1];
                        if (!known.TryGetValue(mark, out var q)) known[mark] = q = new();
                        q.Enqueue((string)n[0]);
                    }
                }
            }
            catch (Exception) { known.Clear(); }   // (only names: a broken file means new ones)
            var used = new HashSet<string>();
            foreach (var (_, key, mark) in Pieces())
                if (!_ids.ContainsKey(key) && known.TryGetValue(mark, out var q) && q.TryDequeue(out var id) && used.Add(id)) _ids[key] = id;
            foreach (var (kind, key, _) in Pieces()) Id(kind, key);   // the rest in the file's order: the same in every session
        }
        public void WriteIds()
        {
            var ids = new JsonArray(Pieces().Select(p => (JsonNode)new JsonArray(Id(p.Kind, p.Key), p.Mark)).ToArray());
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(P.Folder, IdFile), new JsonObject { ["next"] = _next, ["ids"] = ids }.ToJsonString()); }
            catch (Exception) { }
        }
        static object KeyOf(DirtAreas.Area a) => a.Group > 0 ? ("area", a.Group) : a;
        static object KeyOf(DirtAreas.Sphere s) => s.Stroke > 0 ? ("stroke", s.Stroke) : s;
        static object KeyOf(WaterLayer.Body b) => b.Group > 0 ? ("water", b.Group) : b;

        public string Id(char kind, object key)
        {
            if (!_ids.TryGetValue(key, out var id)) _ids[key] = id = $"{kind}{_next++}";
            return id;
        }
        public string Id(PlacedObject o) => Id('o', o);
        public string Id(DirtAreas.Area a) => Id('d', KeyOf(a));
        public string Id(DirtAreas.Sphere s) => Id('d', KeyOf(s));
        public string Id(WaterLayer.Body b) => Id('w', KeyOf(b));
        public void Replace(PlacedObject old, PlacedObject now)
        {
            _ids[now] = Id(old);
            P.Objects[P.Objects.IndexOf(old)] = now;
        }
        public State Now() => new(P.Objects.ToArray(), P.Areas.ToArray(), P.Spheres.ToArray(), P.Water.ToArray(), P.Description, P.Weather, P.Superflat);
        public void Restore(State s)
        {
            P.Objects.Clear(); P.Objects.AddRange(s.Objects);
            P.Areas.Clear(); P.Areas.AddRange(s.Areas);
            P.Spheres.Clear(); P.Spheres.AddRange(s.Spheres);
            P.Water.Clear(); P.Water.AddRange(s.Water);
            P.Description = s.Description; P.Weather = s.Weather; P.Superflat = s.Superflat;
        }
        /// <summary>The ground, dirt and water to ask heights of, as the level is now.</summary>
        public void Refresh()
        {
            Dirt?.Free(); Water?.Free();
            Dirt = new DirtAreas { Landscape = Land, Superflat = P.Superflat };
            Dirt.Areas.AddRange(P.Areas); Dirt.Spheres.AddRange(P.Spheres);
            Water = new WaterLayer { Dirt = Dirt, Floor = Paks.PakFloor.Of(P.Objects) };
            Water.Bodies.AddRange(P.Water);
            Zero = Dirt.GroundUu(0, 0);
        }
    }

    readonly Dictionary<string, Level> _open = new();
    readonly Dictionary<int, Landscape> _lands = new();

    string FolderOf(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ToolError("Say which level (`level`: a name from list_levels or create_level).");
        if (name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Trim('.').Length == 0) throw new ToolError($"\"{name}\" is not a level name.");
        string folder = System.IO.Path.Combine(Dir ?? "", name);
        if (System.IO.File.Exists(System.IO.Path.Combine(folder, LevelProject.LevelFile))) return folder;
        throw new ToolError($"There is no level \"{name}\". list_levels shows them.");
    }

    Level Open(JsonObject a)
    {
        string folder = FolderOf(Str(a, "level"));
        string name = System.IO.Path.GetFileName(folder);
        if (_open.TryGetValue(name, out var l) && !l.P.ChangedOnDisk) return l;
        l?.Dirt.Free(); l?.Water.Free();
        LevelProject p;
        try { p = LevelProject.Load(folder); } catch (Exception e) when (e is not ToolError) { throw new ToolError($"\"{name}\" cannot be read: {e.Message}"); }
        if (!_lands.TryGetValue(p.BaseWorld, out var land))
        {
            _lands[p.BaseWorld] = land = new Landscape();
            AddChild(land); land.Load(p.BaseWorld);
        }
        bool again = l != null;
        _open[name] = l = new Level { P = p, Land = land };
        l.Refresh(); l.ReadIds();
        if (again) _note = "The level was changed in the editor meanwhile and was read again: what was moved or added there has a new id. Undo starts from here.";
        return l;
    }
    string _note;

    /// <summary>Every change goes through here: refused while the editor has the level open, one undo step, saved at once.</summary>
    string Change(JsonObject a, Func<Level, string> edit)
    {
        var l = Open(a);
        if (l.P.OpenElsewhere())
            throw new ToolError($"\"{l.P.Title}\" is open in the editor, which would overwrite this change when it saves. Ask for it to be closed there (Esc > Exit to the level list), then try again.");
        var before = l.Now();
        string said;
        try { said = edit(l); l.Refresh(); Save(l); }
        catch { l.Restore(before); l.Refresh(); throw; }
        l.Undo.Add(before); if (l.Undo.Count > 100) l.Undo.RemoveAt(0);
        return said;
    }

    void Save(Level l)
    {
        l.P.Save(l.BackedUp ? 0 : Math.Max(1, _app.Settings.BackupsToKeep));   // one backup a session: a hundred steps would push the player's own out
        l.BackedUp = true;
        l.WriteIds();
    }

    // ---------------------------------------------------------------- arguments
    static string Str(JsonObject a, string k) => a[k] is JsonValue v ? v.TryGetValue(out string s) ? s : v.ToJsonString() : null;
    static double? Num(JsonNode a, string k)
    {
        if (a[k] is not JsonNode n) return null;
        if (n is JsonValue v)
        {
            if (v.TryGetValue(out double d)) return Finite(d, k);
            if (v.TryGetValue(out string s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return Finite(d, k);
        }
        throw new ToolError($"`{k}` must be a number.");
    }
    static double Finite(double d, string k) => double.IsFinite(d) && Math.Abs(d) < 1e6 ? d : throw new ToolError($"`{k}` is out of range.");
    static double Need(JsonNode a, string k) => Num(a, k) ?? throw new ToolError($"`{k}` is missing.");
    static bool? Bool(JsonNode a, string k) => a[k] is JsonValue v ? v.TryGetValue(out bool b) ? b : throw new ToolError($"`{k}` must be true or false.") : null;
    static double[] Nums(JsonNode a, string k, int count)
    {
        if (a[k] is not JsonNode n) return null;
        if (n is not JsonArray l || l.Count != count) throw new ToolError($"`{k}` must be a list of {count} numbers.");
        return l.Select((x, i) => x is JsonValue v && v.TryGetValue(out double d) ? Finite(d, k) : throw new ToolError($"`{k}` must be a list of {count} numbers.")).ToArray();
    }
    static JsonObject[] List(JsonObject a, string k) =>
        a[k] is JsonArray l && l.Count > 0 ? l.Select(x => x as JsonObject ?? throw new ToolError($"`{k}` must be a list of objects.")).ToArray() : throw new ToolError($"`{k}` is empty.");
    static string[] Ids(JsonObject a, string k = "ids") =>
        a[k] is JsonArray l && l.Count > 0 ? l.Select(x => x?.ToString() ?? "").ToArray() : throw new ToolError($"`{k}` is empty: ids like \"o12\" from describe_level.");

    static string M(double uu) => (Math.Round(uu / 100, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);
    static string F(FormattableString s) => FormattableString.Invariant(s);
    public static JsonObject Text(string s) => new() { ["type"] = "text", ["text"] = s };

    // ---------------------------------------------------------------- tools
    public async Task<JsonArray> Call(string name, JsonObject a)
    {
        _note = null;
        if (string.IsNullOrWhiteSpace(Dir)) throw new ToolError("The editor has no levels folder yet. Start the editor once and finish its setup page.");
        CheckFields(name, a);
        if (name == "picture") return await Picture(a);
        string text = name switch
        {
            "list_prefabs" => ListPrefabs(a),
            "list_levels" => ListLevels(),
            "create_level" => Create(a),
            "copy_level" => Copy(a),
            "change_level" => ChangeLevel(a),
            "describe_level" => DescribeLevel(a),
            "ground_heights" => GroundHeights(a),
            "place_objects" => Place(a),
            "build_walls" => Walls(a),
            "change_objects" => ChangeObjects(a),
            "copy_objects" => CopyObjects(a),
            "remove" => Remove(a),
            "add_dirt" => AddDirt(a),
            "add_water" => AddWater(a),
            "check_level" => Check(a),
            "undo" => UndoLast(a),
            _ => throw new ToolError($"Unknown tool {name}."),
        };
        return new JsonArray(Text(_note == null ? text : _note + "\n\n" + text));
    }

    static Dictionary<string, JsonObject> _schemas;
    /// <summary>A field the tool does not have is refused: "rotation" instead of yaw was ignored without a word.</summary>
    static void CheckFields(string tool, JsonObject a)
    {
        _schemas ??= Describe().ToDictionary(t => (string)t["name"], t => t["inputSchema"].AsObject());
        void Look(JsonObject given, JsonObject schema, string where)
        {
            if (schema["properties"] is not JsonObject props) return;
            foreach (var (k, v) in given)
            {
                if (props[k] is not JsonObject field) throw new ToolError($"{where} has no field \"{k}\". It takes: {string.Join(", ", props.Select(p => p.Key))}. Nothing was done.");
                if (v is JsonObject inner && (string)field["type"] == "object") Look(inner, field, k);
                else if (v is JsonArray list && field["items"] is JsonObject item) for (int i = 0; i < list.Count; i++) if (list[i] is JsonObject o) Look(o, item, $"{k}[{i}]");
            }
        }
        Look(a, _schemas[tool], tool);
    }

    /// <summary>A long list of pieces: the first and the last ones (500 lines said nothing more).</summary>
    static string Lines(List<string> lines) => lines.Count <= 40 ? string.Concat(lines.Select(s => s + "\n"))
        : string.Concat(lines.Take(20).Select(s => s + "\n")) + $"... {lines.Count - 25} more in the same order: describe_level shows them ...\n" + string.Concat(lines.TakeLast(5).Select(s => s + "\n"));

    static bool Offered(Prefab p) => !p.IsDirt && p.Kind != PrefabKind.WaterFill;   // those have tools of their own

    string ListPrefabs(JsonObject a)
    {
        string group = Str(a, "group"), find = Str(a, "search");
        var all = Prefabs.Menu(advanced: true).Where(Offered).ToList();
        var sb = new StringBuilder();
        if (string.IsNullOrWhiteSpace(group) && string.IsNullOrWhiteSpace(find))
        {
            sb.AppendLine("Prefab ids by group. Ask with `group` or `search` for sizes, notes and settings.");
            foreach (var g in all.GroupBy(p => p.Group))
                sb.AppendLine($"\n{g.Key}: " + (g.First().Kind == PrefabKind.Pak ? $"{g.Count()} models from a pak of this player; who plays the level needs the same pak. Ask with group \"{g.Key}\" and `search`." : string.Join(", ", g.Select(p => p.Id))));
            sb.AppendLine($"\nMaterials (Build pieces only): {string.Join(", ", Prefabs.Materials.Select(m => m.Hint == null ? m.Id : $"{m.Id} ({m.Hint})"))}");
            return sb.ToString();
        }
        var hits = all.Where(p => (string.IsNullOrWhiteSpace(group) || p.Group.Contains(group, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(find) || (p.Id + " " + p.Name + " " + p.Group + " " + p.Hint).Contains(find, StringComparison.OrdinalIgnoreCase))).ToList();
        if (hits.Count == 0) return $"Nothing found. Groups: {string.Join(", ", all.Select(p => p.Group).Distinct())}.";
        sb.AppendLine("id: name, size in m (length along its yaw x width x height)");
        foreach (var p in hits.Take(80))
        {
            sb.Append($"{p.Id}: {p.Name}, {M(p.Size.X)} x {M(p.Size.Y)} x {M(p.Size.Z)}");
            if (p.Hint.Length > 0) sb.Append(". " + p.Hint);
            if (p.Sticks) sb.Append(". STICKS to a surface: x, y, z is the spot on it, yaw the direction it faces away from the wall (on the ground: pitch 90)");
            if (p.WallMount) sb.Append(". Hangs on a wall");
            if (p.Unique) sb.Append(". Only one per level");
            if (p.Settings != null) sb.Append($". Settings: {string.Join(", ", p.Settings.Select(s => F($"{s.Key}={s.Value:0.##}") + (Prefabs.SettingHint(s.Key, p.Settings.GetValueOrDefault("Mode") == 1) is { Length: > 0 } what ? $" ({what})" : "")))}");
            sb.AppendLine();
        }
        if (hits.Count > 80) sb.AppendLine($"... and {hits.Count - 80} more: search closer.");
        return sb.ToString();
    }

    string ListLevels()
    {
        var bad = new List<(string Folder, string Reason)>();
        var all = LevelProject.List(Dir, bad);
        if (all.Count == 0) return "No levels yet. create_level makes one.";
        var sb = new StringBuilder("level (use this name): title, what is in it, last change\n");
        foreach (var p in all.Take(200))
            sb.AppendLine($"{p.Name}: \"{p.Title}\", {BaseWorlds.Get(p.BaseWorld).Name}, {p.Objects.Count} objects, {p.DirtPieces} dirt, {p.WaterPieces} water, {LevelProject.Ago(p.Modified)}{(p.OpenElsewhere() ? ", OPEN IN THE EDITOR" : "")}");
        foreach (var (f, why) in bad) sb.AppendLine($"{System.IO.Path.GetFileName(f)}: cannot be read ({why})");
        return sb.ToString();
    }

    static int WeatherOf(string s)
    {
        var w = Array.Find(Weathers.All, w => w.Name.Equals(s, StringComparison.OrdinalIgnoreCase));
        return w?.Preset ?? throw new ToolError($"No weather \"{s}\". There are: {string.Join(", ", Weathers.All.Select(x => x.Name))}.");
    }

    string Create(JsonObject a)
    {
        string title = Str(a, "title")?.Trim();
        if (string.IsNullOrEmpty(title)) throw new ToolError("`title` is missing.");
        string world = Str(a, "base_world") ?? "Flat grass";
        var bw = Array.Find(BaseWorlds.All, b => b.Name.Equals(world, StringComparison.OrdinalIgnoreCase) || b.Level.ToString() == world)
            ?? throw new ToolError($"No base world \"{world}\". There are: {string.Join("; ", BaseWorlds.All.Select(b => $"{b.Name}: {b.Note}"))}");
        int weather = Str(a, "weather") is string w ? WeatherOf(w) : 0;
        var p = LevelProject.Create(Dir, title, Str(a, "description") ?? "", bw.Level, weather);
        p.Superflat = Bool(a, "superflat") ?? true;
        p.Save(0);
        var l = Open(new JsonObject { ["level"] = p.Name });
        return $"Made the level \"{p.Title}\". Its name for the other tools: {p.Name}\nBase world {bw.Name}: {bw.Note} " +
               (p.Superflat ? "No dirt layer: the bare ground cannot be dug." : "A layer of diggable dirt lies on the ground.") + "\n" + Relief(l) +
               "\nIt still needs: a player_start, a truck_spawn, a goal_area and water.";
    }

    string Relief(Level l)
    {
        double lo = double.MaxValue, hi = double.MinValue; Vector2 at = default, top = default;
        for (int x = -250; x <= 250; x += 10)
        for (int y = -250; y <= 250; y += 10)
        {
            double h = l.Dirt.GroundUu(x, y);
            if (h < lo) { lo = h; at = new(x * 0.3f, y * 0.3f); }
            if (h > hi) { hi = h; top = new(x * 0.3f, y * 0.3f); }
        }
        return hi - lo < 10 ? "The ground is flat: height 0 everywhere."
            : F($"The bare ground lies between {M(lo - l.Zero)} m (near x {at.X:0}, y {at.Y:0}) and {M(hi - l.Zero)} m (near x {top.X:0}, y {top.Y:0}). Height 0 is the ground in the middle of the map; ask ground_heights before building.");
    }

    string Copy(JsonObject a)
    {
        var l = Open(a);
        string title = Str(a, "title")?.Trim();
        var c = l.P.Duplicate(string.IsNullOrEmpty(title) ? l.P.Title + " copy" : title);
        return $"Copied to \"{c.Title}\". Its name for the other tools: {c.Name}";
    }

    string ChangeLevel(JsonObject a) => Change(a, l =>
    {
        var did = new List<string>();
        if (Str(a, "description") is string d) { l.P.Description = d; did.Add("the description"); }
        if (Str(a, "weather") is string w) { l.P.Weather = WeatherOf(w); did.Add("the weather"); }
        if (Bool(a, "superflat") is bool s && s != l.P.Superflat)
        {   // what stands on the ground goes with it, as in the editor
            foreach (var o in l.P.Objects.ToList()) l.Replace(o, o.Clone());
            EditorScreen.MoveWithGround(l.Dirt, l.P.Objects, l.P.Spheres, l.P.Water, () => { l.P.Superflat = s; l.Dirt.Superflat = s; });
            did.Add(s ? "no dirt layer" : "a dirt layer on the ground"); }
        return did.Count > 0 ? $"Changed: {string.Join(", ", did)}." : throw new ToolError("Nothing to change: give a description, a weather or the other superflat.");
    });

    // ---------------------------------------------------------------- describing
    static string Line(Level l, PlacedObject o)
    {
        var p = o.Prefab;
        var sb = new StringBuilder($"{l.Id(o)} {o.PrefabId} x {M(o.Position.X)} y {M(o.Position.Y)} z {M(o.Position.Z - (p == null ? 0 : o.HalfHeightUu()) - l.Zero)}");
        if (o.Yaw != 0) sb.Append(F($" yaw {o.Yaw:0.#}"));
        if (o.Pitch != 0) sb.Append(F($" pitch {o.Pitch:0.#}"));
        if (o.Roll != 0) sb.Append(F($" roll {o.Roll:0.#}"));
        sb.Append($" size {M(o.Size.X)} x {M(o.Size.Y)} x {M(o.Size.Z)}");
        if (p == null) return sb.Append(" (UNKNOWN prefab)").ToString();
        if (p.Kind == PrefabKind.Mesh) { sb.Append(" " + o.Material); if (!o.BlocksWater) sb.Append(" lets water through"); }
        if (!string.IsNullOrEmpty(o.Text)) sb.Append($" text \"{o.Text}\"");
        var set = o.Settings?.Where(s => p.Settings == null || !p.Settings.TryGetValue(s.Key, out double d) || Math.Abs(d - s.Value) > 1e-6).ToList();
        if (set is { Count: > 0 }) sb.Append(" " + string.Join(" ", set.Select(s => F($"{s.Key}={s.Value:0.##}"))));
        return sb.ToString();
    }

    string DescribeLevel(JsonObject a)
    {
        var l = Open(a); var p = l.P;
        string only = Str(a, "prefab"); int from = Math.Max(0, (int)(Num(a, "offset") ?? 0)), max = Math.Clamp((int)(Num(a, "limit") ?? 200), 1, 1000);
        var near = Nums(a, "near", 3);
        bool Near(double x, double y) => near == null || new Vector2((float)(x / 100 - near[0]), (float)(y / 100 - near[1])).Length() <= near[2];
        var sb = new StringBuilder($"\"{p.Title}\" ({p.Name}), {BaseWorlds.Get(p.BaseWorld).Name}, {Weathers.Get(p.Weather).Name}, {(p.Superflat ? "no dirt layer" : "dirt layer on the ground")}\n");
        if (p.Description.Length > 0) sb.AppendLine($"Description: {p.Description}");
        sb.AppendLine(Relief(l));
        var objs = p.Objects.Where(o => (only == null || o.PrefabId == only) && Near(o.Position.X, o.Position.Y)).ToList();
        sb.AppendLine($"\n{p.Objects.Count} objects{(objs.Count < p.Objects.Count ? $", {objs.Count} asked for" : "")} (x, y: middle; z: underside; metres and degrees)");
        foreach (var o in objs.Skip(from).Take(max)) sb.AppendLine(Line(l, o));
        if (objs.Count > from + max) sb.AppendLine($"... {objs.Count - from - max} more: offset {from + max}");
        if (only != null) return sb.ToString();
        var dirt = DirtLines(l, Near).ToList(); var water = WaterLines(l, Near).ToList();
        sb.AppendLine($"\n{dirt.Count} dirt"); foreach (var s in dirt.Take(max)) sb.AppendLine(s);
        if (dirt.Count > max) sb.AppendLine($"... {dirt.Count - max} more: ask with `near`");
        sb.AppendLine($"\n{water.Count} standing water"); foreach (var s in water.Take(max)) sb.AppendLine(s);
        return sb.ToString();
    }

    string GroundHeights(JsonObject a)
    {
        var l = Open(a);
        if (a["points"] is not JsonArray pts || pts.Count == 0) throw new ToolError("`points` is empty: a list of [x, y] in metres.");
        var sb = new StringBuilder("x, y: top of the ground or the dirt on it, m\n");
        foreach (var n in pts.Take(500))
        {
            if (n is not JsonArray { Count: 2 } q || q[0] is not JsonValue v0 || q[1] is not JsonValue v1 || !v0.TryGetValue(out double x) || !v1.TryGetValue(out double y)) throw new ToolError("Each point is [x, y] in metres.");
            var wet = l.Water.LevelAt(Cell(x), Cell(y));
            sb.AppendLine(F($"{x:0.##}, {y:0.##}: {M(Surface(l, x * 100, y * 100) - l.Zero)}") + (double.IsNaN(wet) ? "" : $", under water up to {M(wet - l.Zero)}"));
        }
        return sb.ToString();
    }

    static int Vox(double uu) => (int)Math.Floor(uu / GameUnits.Voxel);
    static int Cell(double metres) => (int)Math.Floor(metres * 100 / WaterLayer.CellUu);
    static double Surface(Level l, double x, double y) => Math.Max(l.Dirt.SurfaceUu(Vox(x), Vox(y)), l.Dirt.WaterGroundUu(Cell(x / 100), Cell(y / 100)));   // brush dirt too

    // ---------------------------------------------------------------- objects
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
        else if (Str(f, "on") is string on) z = TopOf(l, Find(l, on));
        else if (fresh || Bool(f, "on_ground") == true)
        {
            z = Surface(l, x, y);
            if (fresh && p.Sticks && f["pitch"] == null) o.Pitch = 90;
        }
        o.Position = new Vector3((float)x, (float)y, (float)z + o.HalfHeightUu());
        if ((f["x"] ?? f["y"]) != null && (Math.Abs(o.Position.X) > 30000 || Math.Abs(o.Position.Y) > 30000)) throw new ToolError("That is more than 300 m from the middle, where nobody gets to. The build area reaches 76 m.");
    }

    static double TopOf(Level l, PlacedObject o)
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

    string UndoLast(JsonObject a)
    {
        var l = Open(a);
        if (l.P.OpenElsewhere()) throw new ToolError("The level is open in the editor: close it there first.");
        if (l.Undo.Count == 0) throw new ToolError("Nothing to undo: only the changes since this server started can be taken back.");
        var now = l.Now();
        l.Restore(l.Undo[^1]); l.Refresh();
        try { Save(l); } catch { l.Restore(now); l.Refresh(); throw; }
        l.Undo.RemoveAt(l.Undo.Count - 1);
        return $"Took back the last change ({l.Undo.Count} more can be). Now {l.P.Objects.Count} objects, {l.P.DirtPieces} dirt, {l.P.WaterPieces} water.";
    }
}
