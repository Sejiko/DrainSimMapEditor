using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DrainSimMapEditor.Objects;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DrainSimMapEditor;

/// <summary>
/// One level of the editor: a folder projects/&lt;name&gt;/ with level.json (the editor's own data), thumbnail.jpg and
/// backups/ (previous versions of level.json). The folder name is also the scene name used on export
/// (docs/ui-spec.md, "Project folder").
/// </summary>
public class LevelProject
{
    public const int FormatVersion = 2;   // 2: water in 15 cm cells (feature 10)
    public const string LevelFile = "level.json", ThumbnailFile = "thumbnail.jpg", PreviewFile = "preview.jpg", BackupDir = "backups";

    public string Folder { get; private set; }
    public string Name => System.IO.Path.GetFileName(Folder);
    public string Title = "";
    public string Description = "";
    /// <summary>The folder of the level list it is sorted into ("" = none). Only a label in level.json: nothing moves on disk.</summary>
    public string ListFolder = "";
    public int BaseWorld;
    /// <summary>The game's weather preset (Weathers.All; BP_WeatherProxy.WeatherPreset).</summary>
    public int Weather;
    /// <summary>No default dirt layer: the game's base floor is the ground (dirt only where areas are placed).</summary>
    public bool Superflat;
    public DateTime Created = DateTime.Now, Modified = DateTime.Now;
    public DateTime? LastExported;
    /// <summary>Scene name of the last export (null in projects saved before it was recorded).</summary>
    public string ExportedScene;
    /// <summary>A stable id of this project (written next to exported scenes as their owner mark).</summary>
    public string Id = Guid.NewGuid().ToString("N");
    /// <summary>True when the scene `name` in `dir` was written by this project: its owner mark is this project's id. Scenes
    /// from before the marks count as this project's only when it last exported under exactly this name.</summary>
    public bool WroteScene(string dir, string name)
    {
        var owner = SceneExporter.OwnerOf(dir, name);
        if (owner != null) return owner == Id;
        return LastExported != null && ExportedScene == name;
    }
    /// <summary>Entries the editor could not read (e.g. an unknown prefab); written back unchanged so a save never deletes them.</summary>
    readonly List<JsonNode> _unreadObjects = new(), _unreadAreas = new(), _unreadSpheres = new(), _unreadWater = new();
    public int UnreadCount => _unreadObjects.Count + _unreadAreas.Count + _unreadSpheres.Count + _unreadWater.Count;
    /// <summary>Stamp the small "Made with DrainSimMapEditor" badge into the exported thumbnail.</summary>
    public bool Badge = true;
    /// <summary>Editor camera: Godot position, yaw and pitch in radians.</summary>
    public float[] Camera;
    public readonly List<DirtAreas.Area> Areas = new();
    public readonly List<DirtAreas.Sphere> Spheres = new();
    public readonly List<Objects.PlacedObject> Objects = new();
    public readonly List<WaterLayer.Body> Water = new();

    public string LevelPath => System.IO.Path.Combine(Folder, LevelFile);
    public string ThumbnailPath => System.IO.Path.Combine(Folder, ThumbnailFile);
    /// <summary>The picture chosen in "Finish level" (1920 x 1080): exported as the scene's thumbnail.</summary>
    public string PreviewPath => IsTemporary ? null : System.IO.Path.Combine(Folder, PreviewFile);
    public bool HasPreview => !IsTemporary && File.Exists(PreviewPath);
    /// <summary>For the level browser: the chosen picture, else the last editor view.</summary>
    public string CardImagePath => HasPreview ? PreviewPath : ThumbnailPath;

    /// <summary>Folder name from a title: lower case letters, digits and underscores ("Water Slide!" -> "water_slide").</summary>
    public static string Slug(string title)
    {
        var sb = new StringBuilder();
        foreach (char c in (title ?? "").Trim().ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (c is 'ä') sb.Append("ae");
            else if (c is 'ö') sb.Append("oe");
            else if (c is 'ü') sb.Append("ue");
            else if (c is 'ß') sb.Append("ss");
            else if ((c is ' ' or '_' or '-' or '.') && sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        return sb.ToString().Trim('_');
    }

    /// <summary>A free folder in projectsDir for this title: "name", then "name_2", "name_3", ...</summary>
    public static string FreeFolder(string projectsDir, string title)
    {
        string slug = Slug(title);
        if (slug.Length == 0) slug = "level";
        string path = System.IO.Path.Combine(projectsDir, slug);
        for (int i = 2; Directory.Exists(path); i++) path = System.IO.Path.Combine(projectsDir, $"{slug}_{i}");
        return path;
    }

    /// <summary>Pieces as a person counts them: a brush stroke or a fill is one, a pool is one.</summary>
    public int DirtPieces => Areas.Count(a => a.Group <= 0) + Areas.Where(a => a.Group > 0).Select(a => a.Group).Distinct().Count()
                           + Spheres.Count(s => s.Stroke <= 0) + Spheres.Where(s => s.Stroke > 0).Select(s => s.Stroke).Distinct().Count();
    public int WaterPieces => Water.Count(w => w.Group <= 0) + Water.Where(w => w.Group > 0).Select(w => w.Group).Distinct().Count();

    public const int TitleMax = 60;

    /// <summary>The title, with " 2", " 3" ... when another level of the folder has it already (they could not be told apart).</summary>
    public static string FreeTitle(string projectsDir, string title, string except = null)
    {
        title = (title ?? "").Trim();
        if (title.Length > TitleMax) title = title[..TitleMax].Trim();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(projectsDir))
            foreach (var dir in Directory.GetDirectories(projectsDir).Where(d => except == null || System.IO.Path.GetFullPath(d) != System.IO.Path.GetFullPath(except)))
                try { string f = System.IO.Path.Combine(dir, LevelFile); if (File.Exists(f) && (string)JsonNode.Parse(File.ReadAllText(f))?["title"] is string t) taken.Add(t.Trim()); }
                catch (Exception) { }   // (an unreadable level has its own card in the list)
        if (!taken.Contains(title)) return title;
        int n = 2; while (taken.Contains($"{title} {n}")) n++;
        return $"{title} {n}";
    }

    public static LevelProject Create(string projectsDir, string title, string description, int baseWorld, int weather = 0)
    {
        Directory.CreateDirectory(projectsDir);
        title = FreeTitle(projectsDir, title);
        var p = new LevelProject { Folder = FreeFolder(projectsDir, title), Title = title.Trim(), Description = description?.Trim() ?? "", BaseWorld = baseWorld, Weather = weather };
        Directory.CreateDirectory(p.Folder);
        p.Save(0);
        return p;
    }

    /// <summary>A project that only lives in memory (command-line runs).</summary>
    public static LevelProject Temporary(int baseWorld) => new() { Title = "Untitled", BaseWorld = baseWorld };
    public bool IsTemporary => Folder == null;

    /// <summary>All projects in a folder, newest first. Folders whose level.json cannot be read go into
    /// `unreadable` with the reason.</summary>
    public static List<LevelProject> List(string projectsDir, List<(string Folder, string Reason)> unreadable = null)
    {
        var list = new List<LevelProject>();
        if (string.IsNullOrWhiteSpace(projectsDir) || !Directory.Exists(projectsDir)) return list;
        foreach (var dir in Directory.GetDirectories(projectsDir))
        {
            try { if (File.Exists(System.IO.Path.Combine(dir, LevelFile))) list.Add(Load(dir)); }
            catch (Exception e) { Godot.GD.PrintErr($"Skipping {dir}: {e.Message}"); unreadable?.Add((dir, e.Message)); }
        }
        return list.OrderByDescending(p => p.Modified).ToList();
    }

    /// <summary>One file of a level: the saved level itself, an autosave or an earlier save.</summary>
    public sealed record Version(string Path, DateTime When, bool Current, bool Auto, int Objects, int Dirt, int Water, string Problem);

    const string AutoPrefix = "auto_", SavePrefix = "level_", StampFormat = "yyyyMMdd_HHmmss_fff";

    /// <summary>What can be loaded of a level, newest first; the saved level leads the list.</summary>
    public static List<Version> Versions(string folder)
    {
        var list = new List<Version>();
        void Add(string file, bool current)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(file); bool auto = name.StartsWith(AutoPrefix);
            var when = File.GetLastWriteTime(file);
            int cut = name.IndexOf('_');
            if (!current && cut > 0 && DateTime.TryParseExact(name[(cut + 1)..], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) when = stamp;
            try
            {
                var root = JsonNode.Parse(File.ReadAllText(file)).AsObject();
                // an earlier save's file is named after the moment it was replaced; what it holds is from its own date
                when = ParseDate((string)root["modified"]) ?? when;
                static int Count(JsonNode n) => n is JsonArray a ? a.Count : 0;
                list.Add(new Version(file, when, current, auto && !current, Count(root["objects"]), Count(root["dirt"]?["areas"]) + Count(root["dirt"]?["spheres"]), Count(root["water"]), null));
            }
            catch (Exception e) { list.Add(new Version(file, when, current, auto && !current, 0, 0, 0, e.Message)); }
        }
        string main = System.IO.Path.Combine(folder, LevelFile), backups = System.IO.Path.Combine(folder, BackupDir);
        if (File.Exists(main)) Add(main, true);
        if (Directory.Exists(backups))
            foreach (var f in Directory.GetFiles(backups, "*.json").Where(f => System.IO.Path.GetFileName(f) is var n && (n.StartsWith(AutoPrefix) || n.StartsWith(SavePrefix)))) Add(f, false);
        return list.OrderByDescending(v => v.Current).ThenByDescending(v => v.When).ToList();
    }

    /// <summary>The newest autosave with changes the saved level does not have, or null.</summary>
    public Version NewerAutosave() => IsTemporary ? null : Versions(Folder).FirstOrDefault(v => v.Auto && v.Problem == null && v.When > Modified);

    // ---- which window has the level open
    string OpenMark => System.IO.Path.Combine(Folder, ".open");

    /// <summary>Another editor window has the level open now (nothing is marked).</summary>
    public bool OpenElsewhere()
    {
        try
        {
            if (IsTemporary || !File.Exists(OpenMark) || !int.TryParse(File.ReadAllText(OpenMark), out int pid) || pid == System.Environment.ProcessId) return false;
            return System.Diagnostics.Process.GetProcessById(pid).ProcessName == System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>Mark the level as open here. Says whether it is open in another editor window, or was left open by one that did
    /// not close properly.</summary>
    public (bool Elsewhere, bool Crashed) MarkOpen()
    {
        if (IsTemporary) return (false, false);
        bool elsewhere = false, crashed = false;
        try
        {
            if (File.Exists(OpenMark))
            {
                var me = System.Diagnostics.Process.GetCurrentProcess();
                if (int.TryParse(File.ReadAllText(OpenMark), out int pid) && pid != me.Id)
                {
                    try { elsewhere = System.Diagnostics.Process.GetProcessById(pid).ProcessName == me.ProcessName; } catch (ArgumentException) { }
                    crashed = !elsewhere;
                }
            }
            if (!elsewhere) File.WriteAllText(OpenMark, System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // a read-only folder: the save says so
        return (elsewhere, crashed);
    }

    public void MarkClosed()
    {
        if (IsTemporary) return;
        try { if (File.Exists(OpenMark) && File.ReadAllText(OpenMark) == System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture)) File.Delete(OpenMark); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A level file's content without what changes on every save (its date, the camera, the last export).</summary>
    static string ContentKey(JsonObject root)
    {
        var c = root.DeepClone().AsObject();
        foreach (var k in new[] { "modified", "camera", "last_exported", "exported_scene" }) c.Remove(k);
        return c.ToJsonString();
    }
    static string ContentKeyOf(string file) { try { return ContentKey(JsonNode.Parse(File.ReadAllText(file)).AsObject()); } catch { return null; } }

    string _diskStamp;   // level.json's date as this window last read or wrote it
    static string StampOf(string file) { try { return File.Exists(file) ? (string)JsonNode.Parse(File.ReadAllText(file))["modified"] : null; } catch { return null; } }
    /// <summary>The last Save replaced a level.json another window had written meanwhile (it is kept in backups).</summary>
    public bool ReplacedOther { get; private set; }

    /// <summary>Another program has written level.json since this one read or wrote it.</summary>
    public bool ChangedOnDisk => !IsTemporary && StampOf(LevelPath) != _diskStamp;

    /// <summary>`version`: load this file of the level (an autosave, an earlier save) instead of level.json.</summary>
    public static LevelProject Load(string folder, string version = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(version ?? System.IO.Path.Combine(folder, LevelFile))).AsObject();
        // a newer editor's file: opening and saving it here would drop what this version does not know
        if ((int?)root["format"] is int fmt && fmt > FormatVersion)
            throw new InvalidDataException($"made with a newer version of the editor (format {fmt}); update the editor to open it");
        var p = new LevelProject
        {
            Folder = System.IO.Path.GetFullPath(folder),
            Title = (string)root["title"] ?? System.IO.Path.GetFileName(folder),
            Description = (string)root["description"] ?? "",
            ListFolder = (string)root["list_folder"] ?? "",
            BaseWorld = (int?)root["base_world"] ?? 0,
            Weather = (int?)root["weather"] ?? 0,
            Superflat = (bool?)root["superflat"] ?? false,
            Created = ParseDate((string)root["created"]) ?? DateTime.Now,
            Modified = ParseDate((string)root["modified"]) ?? File.GetLastWriteTime(System.IO.Path.Combine(folder, LevelFile)),
            LastExported = ParseDate((string)root["last_exported"]),
            ExportedScene = (string)root["exported_scene"],
            Id = (string)root["id"] ?? Guid.NewGuid().ToString("N"),
            Badge = (bool?)root["badge"] ?? true,
        };
        if (version != null && File.Exists(p.LevelPath))
            try
            {   // an earlier version brings back what is built; the level's name, its folder in the list and its last export stay as they are now
                var now = JsonNode.Parse(File.ReadAllText(p.LevelPath)).AsObject();
                p.Title = (string)now["title"] ?? p.Title; p.ListFolder = (string)now["list_folder"] ?? "";
                p.LastExported = ParseDate((string)now["last_exported"]); p.ExportedScene = (string)now["exported_scene"];
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException or InvalidOperationException) { }   // a broken level.json: the version's own
        p._diskStamp = version == null ? (string)root["modified"] : StampOf(p.LevelPath);
        if (root["camera"] is JsonArray cam && cam.Count == 5) p.Camera = cam.Select(v => (float)v).ToArray();
        if (root["dirt"] is JsonObject dirt)
        {
            if (dirt["areas"] is JsonArray areas)
                foreach (var a in areas)
                    Read(a, p._unreadAreas, () => p.Areas.Add(new DirtAreas.Area((int)a["x0"], (int)a["y0"], (int)a["x1"], (int)a["y1"], (double?)a["raise"] ?? double.NaN, (bool?)a["column"] ?? false, (bool?)a["flat"] ?? false, (int?)a["group"] ?? 0, (bool?)a["solid"] ?? false,
                        a["hill"] is JsonNode hill ? HillMap.Unpack((int)a["hill_w"], (int)a["hill_h"], (string)hill, (string)a["hill_under"]) : null)));
            if (dirt["spheres"] is JsonArray spheres)
                foreach (var s in spheres)
                    Read(s, p._unreadSpheres, () => p.Spheres.Add(new DirtAreas.Sphere((double)s["x"], (double)s["y"], (double)s["z"], (double)s["r"], s["s"] is JsonNode sn ? (int)sn : 0)));
        }
        bool waterInVoxels = ((int?)root["format"] ?? 1) < 2;   // feature 10: water in 15 cm cells from format 2
        if (root["water"] is JsonArray water)
            foreach (var w in water)
                Read(w, p._unreadWater, () => p.Water.Add(waterInVoxels   // format 1 kept water in 30 cm columns: 2 cells each
                    ? new WaterLayer.Body((int)w["x0"] * 2, (int)w["y0"] * 2, (int)w["x1"] * 2 + 1, (int)w["y1"] * 2 + 1, (double)w["level"])
                    : new WaterLayer.Body((int)w["x0"], (int)w["y0"], (int)w["x1"], (int)w["y1"], (double)w["level"], (bool?)w["pool"] ?? false, (int?)w["group"] ?? 0)));
        if (root["objects"] is JsonArray objs)
            foreach (var o in objs)
                Read(o, p._unreadObjects, () => p.Objects.Add(DrainSimMapEditor.Objects.PlacedObject.FromJson(o)));

        void Read(JsonNode node, List<JsonNode> unread, Action add)
        {
            try { add(); }
            catch (Exception e)
            {
                Godot.GD.PrintErr($"Kept an unreadable entry in {folder} as it is: {e.Message}");
                if (node != null) unread.Add(node.DeepClone());
            }
        }
        return p;
    }

    /// <summary>Write level.json. The version before it goes to backups/ (when it differs: saving six times without a change
    /// pushed every real backup out); only the newest `keepBackups` are kept.</summary>
    public void Save(int keepBackups)
    {
        if (IsTemporary) throw new InvalidOperationException("This level has no project folder.");
        Modified = DateTime.Now;
        var root = ToJson(Modified);
        Directory.CreateDirectory(Folder);
        ReplacedOther = false;
        if (keepBackups > 0 && File.Exists(LevelPath) && ContentKeyOf(LevelPath) != ContentKey(root))
        {
            ReplacedOther = _diskStamp != null && StampOf(LevelPath) is string now && now != _diskStamp;
            File.Copy(LevelPath, NewBackup(SavePrefix), overwrite: true);
            Trim(SavePrefix, keepBackups);
        }
        Write(LevelPath, root);
        _diskStamp = (string)root["modified"];
    }

    /// <summary>An autosave: a file of its own in backups/, level.json stays as you saved it (playtest 1: "Exit without saving"
    /// kept what autosave wrote). False: nothing new since the last one.</summary>
    public bool Autosave(int keep)
    {
        if (IsTemporary) return false;
        var root = ToJson(DateTime.Now);
        string key = ContentKey(root);
        string backups = System.IO.Path.Combine(Folder, BackupDir);
        string last = Directory.Exists(backups) ? Directory.GetFiles(backups, AutoPrefix + "*.json").OrderByDescending(f => f).FirstOrDefault() : null;
        if (last != null && ContentKeyOf(last) == key || ContentKeyOf(LevelPath) == key) return false;
        Write(NewBackup(AutoPrefix), root);
        Trim(AutoPrefix, Math.Max(1, keep));
        return true;
    }

    string NewBackup(string prefix)
    {
        string backups = System.IO.Path.Combine(Folder, BackupDir);
        Directory.CreateDirectory(backups);
        return System.IO.Path.Combine(backups, prefix + DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture) + ".json");
    }

    void Trim(string prefix, int keep)
    {
        foreach (var old in Directory.GetFiles(System.IO.Path.Combine(Folder, BackupDir), prefix + "*.json").OrderByDescending(f => f).Skip(keep)) File.Delete(old);
    }

    static void Write(string path, JsonObject root)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(tmp, path, overwrite: true);
    }

    JsonObject ToJson(DateTime modified)
    {
        var areas = new JsonArray();
        foreach (var a in Areas)
        {
            var o = new JsonObject { ["x0"] = a.X0, ["y0"] = a.Y0, ["x1"] = a.X1, ["y1"] = a.Y1 };
            if (!double.IsNaN(a.Raise)) o["raise"] = a.Raise;
            if (a.Column) o["column"] = true;
            if (a.Flat) o["flat"] = true;
            if (a.Solid) o["solid"] = true;
            if (a.Map != null) { o["hill_w"] = a.Map.W; o["hill_h"] = a.Map.H; o["hill"] = a.Map.Pack(); if (a.Map.PackUnder() is string under) o["hill_under"] = under; }
            if (a.Group > 0) o["group"] = a.Group;
            areas.Add(o);
        }
        foreach (var u in _unreadAreas) areas.Add(u.DeepClone());
        var spheres = new JsonArray();
        foreach (var s in Spheres)
        {
            var o = new JsonObject { ["x"] = s.X, ["y"] = s.Y, ["z"] = s.Z, ["r"] = s.R };
            if (s.Stroke > 0) o["s"] = s.Stroke;   // spheres of one brush stroke
            spheres.Add(o);
        }
        foreach (var u in _unreadSpheres) spheres.Add(u.DeepClone());
        var root = new JsonObject
        {
            ["format"] = FormatVersion,
            ["id"] = Id,
            ["title"] = Title,
            ["description"] = Description,
            ["base_world"] = BaseWorld,
            ["weather"] = Weather,
            ["superflat"] = Superflat,
            ["badge"] = Badge,
            ["created"] = Created.ToString("o", CultureInfo.InvariantCulture),
            ["modified"] = modified.ToString("o", CultureInfo.InvariantCulture),
            ["dirt"] = new JsonObject { ["areas"] = areas, ["spheres"] = spheres },
            ["objects"] = new JsonArray(Objects.Select(o => (JsonNode)o.ToJson()).Concat(_unreadObjects.Select(u => u.DeepClone())).ToArray()),
            ["water"] = new JsonArray(Water.Select(w => (JsonNode)new JsonObject { ["x0"] = w.X0, ["y0"] = w.Y0, ["x1"] = w.X1, ["y1"] = w.Y1, ["level"] = w.Level, ["pool"] = w.Pool, ["group"] = w.Group })
                .Concat(_unreadWater.Select(u => u.DeepClone())).ToArray()),
        };
        if (ListFolder is { Length: > 0 }) root["list_folder"] = ListFolder;
        if (ExportedScene != null) root["exported_scene"] = ExportedScene;
        if (LastExported.HasValue) root["last_exported"] = LastExported.Value.ToString("o", CultureInfo.InvariantCulture);
        if (Camera != null) root["camera"] = new JsonArray(Camera.Select(v => (JsonNode)v).ToArray());

        return root;
    }

    /// <summary>Copy this project (without backups) into a new folder named after the title.</summary>
    public LevelProject Duplicate(string newTitle)
    {
        var copy = Load(Folder);
        newTitle = FreeTitle(System.IO.Path.GetDirectoryName(Folder), newTitle);
        copy.Folder = FreeFolder(System.IO.Path.GetDirectoryName(Folder), newTitle);
        copy.Title = newTitle;
        copy.Created = DateTime.Now;
        copy.LastExported = null;
        copy.ExportedScene = null;
        copy.Id = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(copy.Folder);
        if (File.Exists(ThumbnailPath)) File.Copy(ThumbnailPath, copy.ThumbnailPath);
        if (HasPreview) File.Copy(PreviewPath, copy.PreviewPath);
        copy.Save(0);
        return copy;
    }

    /// <summary>Title, description, badge, the locked and hidden pieces, the walls with an opening and the pools as one line, for the
    /// exported scene's .dsme file.</summary>
    public string EditorNotes(IEnumerable<PlacedObject> objects, IEnumerable<WaterLayer.Body> water = null)
    {
        var pools = new JsonArray((water ?? Array.Empty<WaterLayer.Body>()).Where(b => b.Pool).Select(b => (JsonNode)new JsonArray(b.X0, b.Y0, b.X1, b.Y1, Math.Round(b.Level, 1), b.Group)).ToArray());
        var openings = new JsonArray(objects.Where(o => Slabs.IsOpening(o.PrefabId)).Select(o => (JsonNode)o.ToJson()).ToArray());
        JsonArray Which(Func<PlacedObject, bool> pick) => new(objects.Where(pick).Select(o => (JsonNode)new JsonArray(o.PrefabId, Math.Round(o.Position.X, 1), Math.Round(o.Position.Y, 1), Math.Round(o.Position.Z, 1))).ToArray());
        return new JsonObject { ["title"] = Title, ["description"] = Description, ["badge"] = Badge, ["locked"] = Which(o => o.Locked), ["hidden"] = Which(o => o.Hidden), ["openings"] = openings, ["pools"] = pools }.ToJsonString();
    }

    /// <summary>The same back into an imported level; pieces are found by kind and place (5 cm). False: nothing usable in it.</summary>
    public bool TakeEditorNotes(string line)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(line) || JsonNode.Parse(line) is not JsonObject d) return false;
            if ((string)d["description"] is string about) Description = about;
            Badge = (bool?)d["badge"] ?? Badge;
            foreach (var w in d["openings"] as JsonArray ?? new())
            {   // a wall with a door or window goes out as the plain walls it is made of: one piece again, when all of them still stand there
                var whole = PlacedObject.FromJson(w); var parts = new List<PlacedObject>();
                foreach (var part in Slabs.Plain(new[] { whole }))
                    if (Objects.FirstOrDefault(o => !parts.Contains(o) && o.Prefab?.Kind == PrefabKind.Mesh && (o.Position + o.TurnedOffset()).DistanceTo(part.Position + part.TurnedOffset()) < 5
                                                    && Math.Abs(o.Size.X * o.Size.Y * o.Size.Z / Math.Max(1, part.Size.X * part.Size.Y * part.Size.Z) - 1) < 0.05) is { } same) parts.Add(same);
                    else { parts = null; break; }
                if (parts is not { Count: > 0 }) continue;
                Objects[Objects.IndexOf(parts[0])] = whole; Objects.RemoveAll(parts.Contains);
            }
            int free = Water.Select(b => b.Group).DefaultIfEmpty(0).Max();
            foreach (var pool in (d["pools"] as JsonArray ?? new()).GroupBy(b => (int)b[5] > 0 ? (int)b[5] : -1 - b.GetElementIndex()))
            {   // water read back from the picture knows no pools: what lies in one of ours at its height is that pool
                free++;
                for (int i = 0; i < Water.Count; i++)
                    if (Water[i] is var b && !b.Pool && pool.Any(q => (b.X0 + b.X1) / 2 is var mx && (b.Y0 + b.Y1) / 2 is var my && mx >= (int)q[0] && mx <= (int)q[2] && my >= (int)q[1] && my <= (int)q[3] && Math.Abs(b.Level - (double)q[4]) < 5))
                        Water[i] = b with { Pool = true, Group = free };
            }
            void Each(string key, Action<PlacedObject> set)
            {
                foreach (var w in d[key] as JsonArray ?? new())
                {
                    var at = new Godot.Vector3((float)w[1], (float)w[2], (float)w[3]);
                    var o = Objects.Where(o => o.PrefabId == (string)w[0]).OrderBy(o => o.Position.DistanceTo(at)).FirstOrDefault();
                    if (o != null && o.Position.DistanceTo(at) < 5) set(o);
                }
            }
            Each("locked", o => o.Locked = true); Each("hidden", o => o.Hidden = true);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>New title; the folder (and so the scene name) follows it when that name is free.</summary>
    public void Rename(string newTitle)
    {
        Title = FreeTitle(System.IO.Path.GetDirectoryName(Folder), newTitle, Folder);
        string slug = Slug(Title);
        if (slug.Length > 0 && slug != Name)
        {
            string target = FreeFolder(System.IO.Path.GetDirectoryName(Folder), Title);
            Directory.Move(Folder, target);
            Folder = target;
        }
        Save(0);
    }

    /// <summary>Folders of the level list made with "+", also while no level is in them (folders.json beside the levels).</summary>
    public static List<string> ListFolders(string projectsDir)
    {
        try
        {
            string f = System.IO.Path.Combine(projectsDir, "folders.json");
            return File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f)).AsArray().Select(n => (string)n).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() : new();
        }
        catch (Exception) { return new(); }
    }
    public static void SaveListFolders(string projectsDir, IEnumerable<string> names)
    {
        Directory.CreateDirectory(projectsDir);
        File.WriteAllText(System.IO.Path.Combine(projectsDir, "folders.json"), new JsonArray(names.Distinct().Select(n => (JsonNode)n).ToArray()).ToJsonString());
    }

    /// <summary>Sort the level into a folder of the level list; its "edited" date stays.</summary>
    public void MoveToListFolder(string name)
    {
        string file = System.IO.Path.Combine(Folder, LevelFile);
        var root = JsonNode.Parse(File.ReadAllText(file)).AsObject();
        name = (name ?? "").Trim();
        if (name.Length > 0) root["list_folder"] = name; else root.Remove("list_folder");
        Write(file, root);
        ListFolder = name;
    }

    static DateTime? ParseDate(string s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    /// <summary>"just now", "5 min ago", "3 h ago", "yesterday", or the date.</summary>
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} h ago";
        if (d.TotalDays < 2) return "yesterday";
        return t.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }
}
