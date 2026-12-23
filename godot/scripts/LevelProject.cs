using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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

    public static LevelProject Create(string projectsDir, string title, string description, int baseWorld, int weather = 0)
    {
        Directory.CreateDirectory(projectsDir);
        var p = new LevelProject { Folder = FreeFolder(projectsDir, title), Title = title.Trim(), Description = description?.Trim() ?? "", BaseWorld = baseWorld, Weather = weather };
        Directory.CreateDirectory(p.Folder);
        p.Save(0);
        return p;
    }

    /// <summary>A project that only lives in memory (command-line runs).</summary>
    public static LevelProject Temporary(int baseWorld) => new() { Title = "Untitled", BaseWorld = baseWorld };
    public bool IsTemporary => Folder == null;

    /// <summary>All projects in a folder, newest first. Folders without a readable level.json are skipped.</summary>
    public static List<LevelProject> List(string projectsDir)
    {
        var list = new List<LevelProject>();
        if (string.IsNullOrWhiteSpace(projectsDir) || !Directory.Exists(projectsDir)) return list;
        foreach (var dir in Directory.GetDirectories(projectsDir))
        {
            try { if (File.Exists(System.IO.Path.Combine(dir, LevelFile))) list.Add(Load(dir)); }
            catch (Exception e) { Godot.GD.PrintErr($"Skipping {dir}: {e.Message}"); }
        }
        return list.OrderByDescending(p => p.Modified).ToList();
    }

    public static LevelProject Load(string folder)
    {
        var root = JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(folder, LevelFile))).AsObject();
        // a newer editor's file: opening and saving it here would drop what this version does not know
        if ((int?)root["format"] is int fmt && fmt > FormatVersion)
            throw new InvalidDataException($"made with a newer version of the editor (format {fmt}); update the editor to open it");
        var p = new LevelProject
        {
            Folder = System.IO.Path.GetFullPath(folder),
            Title = (string)root["title"] ?? System.IO.Path.GetFileName(folder),
            Description = (string)root["description"] ?? "",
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
        if (root["camera"] is JsonArray cam && cam.Count == 5) p.Camera = cam.Select(v => (float)v).ToArray();
        if (root["dirt"] is JsonObject dirt)
        {
            if (dirt["areas"] is JsonArray areas)
                foreach (var a in areas)
                    Read(a, p._unreadAreas, () => p.Areas.Add(new DirtAreas.Area((int)a["x0"], (int)a["y0"], (int)a["x1"], (int)a["y1"], (double?)a["raise"] ?? double.NaN, (bool?)a["column"] ?? false, (bool?)a["flat"] ?? false, (int?)a["group"] ?? 0)));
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

    /// <summary>Write level.json. The previous version moves to backups/ first; only the newest `keepBackups` are kept.</summary>
    public void Save(int keepBackups)
    {
        if (IsTemporary) throw new InvalidOperationException("This level has no project folder.");
        Modified = DateTime.Now;
        var areas = new JsonArray();
        foreach (var a in Areas)
        {
            var o = new JsonObject { ["x0"] = a.X0, ["y0"] = a.Y0, ["x1"] = a.X1, ["y1"] = a.Y1 };
            if (!double.IsNaN(a.Raise)) o["raise"] = a.Raise;
            if (a.Column) o["column"] = true;
            if (a.Flat) o["flat"] = true;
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
            ["modified"] = Modified.ToString("o", CultureInfo.InvariantCulture),
            ["dirt"] = new JsonObject { ["areas"] = areas, ["spheres"] = spheres },
            ["objects"] = new JsonArray(Objects.Select(o => (JsonNode)o.ToJson()).Concat(_unreadObjects.Select(u => u.DeepClone())).ToArray()),
            ["water"] = new JsonArray(Water.Select(w => (JsonNode)new JsonObject { ["x0"] = w.X0, ["y0"] = w.Y0, ["x1"] = w.X1, ["y1"] = w.Y1, ["level"] = w.Level, ["pool"] = w.Pool, ["group"] = w.Group })
                .Concat(_unreadWater.Select(u => u.DeepClone())).ToArray()),
        };
        if (ExportedScene != null) root["exported_scene"] = ExportedScene;
        if (LastExported.HasValue) root["last_exported"] = LastExported.Value.ToString("o", CultureInfo.InvariantCulture);
        if (Camera != null) root["camera"] = new JsonArray(Camera.Select(v => (JsonNode)v).ToArray());

        Directory.CreateDirectory(Folder);
        if (keepBackups > 0 && File.Exists(LevelPath))
        {
            string backups = System.IO.Path.Combine(Folder, BackupDir);
            Directory.CreateDirectory(backups);
            File.Copy(LevelPath, System.IO.Path.Combine(backups, $"level_{DateTime.Now:yyyyMMdd_HHmmss_fff}.json"), overwrite: true);
            foreach (var old in Directory.GetFiles(backups, "level_*.json").OrderByDescending(f => f).Skip(keepBackups))
                File.Delete(old);
        }
        string tmp = LevelPath + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(tmp, LevelPath, overwrite: true);
    }

    /// <summary>Copy this project (without backups) into a new folder named after the title.</summary>
    public LevelProject Duplicate(string newTitle)
    {
        var copy = Load(Folder);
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

    /// <summary>New title; the folder (and so the scene name) follows it when that name is free.</summary>
    public void Rename(string newTitle)
    {
        Title = newTitle.Trim();
        string slug = Slug(Title);
        if (slug.Length > 0 && slug != Name)
        {
            string target = FreeFolder(System.IO.Path.GetDirectoryName(Folder), Title);
            Directory.Move(Folder, target);
            Folder = target;
        }
        Save(0);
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
