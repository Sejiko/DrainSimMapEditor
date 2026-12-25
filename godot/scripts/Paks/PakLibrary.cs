using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>A model in a pak: its package path ("/Plugin/Dir/SM_X"), object name, box (Unreal cm, around the mesh's own
/// origin) and basic colour. Readable: its shape is in the cache (else the editor shows the box).</summary>
public sealed class PakModel
{
    public string Asset = "", Object = "";
    public Vector3 Min, Max;
    public Color Color = PakColors.Grey;
    public bool Readable;
    string Leaf => Asset[(Asset.LastIndexOf('/') + 1)..];
    /// <summary>(Libraries of earlier versions hold "SM_Grass" for the model SM_Grass_2: its number was not read.)</summary>
    public string Name => Object.Length == 0 || Leaf.Length > Object.Length + 1 && Leaf.StartsWith(Object + "_", StringComparison.OrdinalIgnoreCase) && Leaf[(Object.Length + 1)..].All(char.IsAsciiDigit) ? Leaf : Object;
    public string GamePath => $"/Script/Engine.StaticMesh'{Asset}.{Name}'";
    /// <summary>For the menu: without the SM_ prefix, underscores as spaces.</summary>
    public string Display
    {
        get
        {
            var n = Name;
            foreach (var pre in new[] { "SM_", "S_", "Mesh_" })
                if (n.StartsWith(pre, StringComparison.OrdinalIgnoreCase) && n.Length > pre.Length) { n = n[pre.Length..]; break; }
            return n.Replace('_', ' ');
        }
    }
}

/// <summary>A pak in the library: where it is, what the check found, its models.</summary>
public sealed class PakInfo
{
    public string Path = "", Plugin = "", Reason = "", Note = "";
    public long Size, Modified;
    public bool Ok;
    /// <summary>Added only to look at and try out (playtest 4): a level that uses it says so before it is published.</summary>
    public bool TestOnly;
    public int Unusable;   // blueprints and levels (the game doesn't place them)
    public List<PakModel> Models = new();
    public string FileName => System.IO.Path.GetFileName(Path);
    public bool Missing => !File.Exists(Path);
    /// <summary>Changes when the pak file changes (its cache folder).</summary>
    public string CacheKey => $"{Plugin}_{Size:x}_{Modified:x}";
}

/// <summary>
/// The user's pak library (user://pak_library.json): paks added with "Add pak", checked like the game checks them
/// (QuietPak Selective Import), their models offered in the place menu ("Paks" groups) and their shapes cached in
/// user://pak_cache/. Paks are never copied into the library: only their paths are kept.
/// </summary>
public static partial class PakLibrary
{
    public const string IdPrefix = "pak:";
    public const string LicenceHint = "The models in a pak belong to the person who made them. Only use them if you are allowed to; " +
                                      "publishing your map uploads its paks with it.";
    static readonly string[] Reserved = { "Game", "Engine", "Script", "Temp", "Memory" };
    static readonly string[] Allowed = { ".uasset", ".umap", ".uexp", ".ubulk", ".uptnl" };

    /// <summary>Where the library is kept (tests point it elsewhere).</summary>
    public static string LibraryFile = "user://pak_library.json";
    public static string CacheDir = "user://pak_cache";

    static List<PakInfo> _paks;
    public static bool HintSeen;
    /// <summary>Folder of the last pak picked: "Add pak..." opens there next time ("" = none yet).</summary>
    public static string LastDir = "";
    public static event Action Changed;
    /// <summary>Counts paks added, checked again and removed (the page that changed nothing needs no redraw).</summary>
    public static int Edits { get; private set; }

    public static IReadOnlyList<PakInfo> Paks { get { Load(); return _paks; } }

    // ---------------------------------------------------------------- storing
    public static void Load()
    {
        if (_paks != null) return;
        _paks = new();
        _prefabs = null;
        try
        {
            string file = ProjectSettings.GlobalizePath(LibraryFile);
            if (!File.Exists(file)) return;
            var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            HintSeen = (bool?)root["hint_seen"] ?? false;
            LastDir = (string)root["last_dir"] ?? "";
            foreach (var n in root["paks"]?.AsArray() ?? new JsonArray())
            {
                var p = new PakInfo
                {
                    Path = (string)n["path"] ?? "", Plugin = (string)n["plugin"] ?? "", Reason = (string)n["reason"] ?? "",
                    Note = (string)n["note"] ?? "", Size = (long?)n["size"] ?? 0, Modified = (long?)n["modified"] ?? 0,
                    Ok = (bool?)n["ok"] ?? false, Unusable = (int?)n["unusable"] ?? 0,
                    TestOnly = (bool?)n["test_only"] ?? false,
                };
                foreach (var m in n["models"]?.AsArray() ?? new JsonArray())
                {
                    var mn = m["min"].AsArray(); var mx = m["max"].AsArray(); var c = m["color"].AsArray();
                    p.Models.Add(new PakModel
                    {
                        Asset = (string)m["asset"], Object = (string)m["object"] ?? "", Readable = (bool?)m["readable"] ?? false,
                        Min = new Vector3((float)mn[0], (float)mn[1], (float)mn[2]), Max = new Vector3((float)mx[0], (float)mx[1], (float)mx[2]),
                        Color = new Color((float)c[0], (float)c[1], (float)c[2]),
                    });
                }
                _paks.Add(p);
            }
        }
        catch (Exception e) { GD.PrintErr($"[paks] library unreadable: {e.Message}"); }
    }

    public static void Save()
    {
        Load();
        var arr = new JsonArray();
        foreach (var p in _paks)
            arr.Add(new JsonObject
            {
                ["path"] = p.Path, ["plugin"] = p.Plugin, ["ok"] = p.Ok, ["reason"] = p.Reason, ["note"] = p.Note,
                ["size"] = p.Size, ["modified"] = p.Modified, ["unusable"] = p.Unusable, ["test_only"] = p.TestOnly,
                ["models"] = new JsonArray(p.Models.Select(m => (JsonNode)new JsonObject
                {
                    ["asset"] = m.Asset, ["object"] = m.Object, ["readable"] = m.Readable,
                    ["min"] = new JsonArray(m.Min.X, m.Min.Y, m.Min.Z), ["max"] = new JsonArray(m.Max.X, m.Max.Y, m.Max.Z),
                    ["color"] = new JsonArray(m.Color.R, m.Color.G, m.Color.B),
                }).ToArray()),
            });
        var root = new JsonObject { ["hint_seen"] = HintSeen, ["last_dir"] = LastDir, ["paks"] = arr };
        string file = ProjectSettings.GlobalizePath(LibraryFile);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        _prefabs = null;
        Changed?.Invoke();
    }

    /// <summary>Forget the loaded library (tests that switch LibraryFile).</summary>
    public static void Reset() { _paks = null; _prefabs = null; _meshes.Clear(); PakFloor.Reset(); }
    /// <summary>Drop the loaded shapes (a pak was checked again or removed).</summary>
    public static void ClearMeshes() { _meshes.Clear(); _prefabs = null; PakIcons.Clear(); PakFloor.Reset(); }

    /// <summary>Put a checked pak into the library (replacing an entry with the same path). Rejected paks are not kept.</summary>
    public static void Put(PakInfo info)
    {
        Load();
        _paks.RemoveAll(p => SamePath(p.Path, info.Path));
        if (info.Ok) _paks.Add(info);
        Edits++;
        _prefabs = null;   // its models are offered at once (Prefabs() indexed a list built before it was added)
        Save();
    }

    /// <summary>A pak that failed "Check again": it stays in the list, marked, and counts as missing on export.</summary>
    public static void MarkBad(PakInfo info, string reason) { info.Ok = false; info.Reason = reason; Edits++; _prefabs = null; Save(); }

    public static void Remove(PakInfo info) { Load(); _paks.Remove(info); Edits++; _prefabs = null; Save(); }

    static bool SamePath(string a, string b) => string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.Ordinal);

    public static PakInfo ByPlugin(string plugin) { Load(); return _paks.FirstOrDefault(p => string.Equals(p.Plugin, plugin, StringComparison.OrdinalIgnoreCase)); }

    // ---------------------------------------------------------------- export
    /// <summary>Copy the paks beside an exported scene (the game looks for them there by file name). A file that already
    /// has the pak's size and time is left alone; others are replaced (through a .part file). Runs off the main thread.</summary>
    public static string CopyBeside(string dir, IEnumerable<PakInfo> paks, Action<string> progress = null)
    {
        int copied = 0, kept = 0; long bytes = 0;
        foreach (var p in paks)
        {
            string dst = System.IO.Path.Combine(dir, p.FileName);
            var src = new FileInfo(p.Path);
            if (File.Exists(dst) && new FileInfo(dst) is var d && d.Length == src.Length && d.LastWriteTimeUtc == src.LastWriteTimeUtc) { kept++; continue; }
            progress?.Invoke($"Copying {p.FileName} ({Gb(src.Length)}) beside the scene ...");
            string part = dst + ".part";
            File.Copy(src.FullName, part, true);
            File.Move(part, dst, true);
            File.SetLastWriteTimeUtc(dst, src.LastWriteTimeUtc);
            copied++; bytes += src.Length;
        }
        return copied + kept == 0 ? "" : $" Paks: {copied} copied ({Gb(bytes)}), {kept} already there.";
    }

    public static string Gb(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1 << 20):0} MB";

    // ---------------------------------------------------------------- prefabs
    public static string IdOf(PakInfo p, PakModel m) => $"{IdPrefix}{p.Plugin}:{m.Asset}";
    public static bool IsPakId(string id) => id != null && id.StartsWith(IdPrefix, StringComparison.Ordinal);
    /// <summary>The plugin name in a pak prefab id.</summary>
    public static string PluginOf(string id) => IsPakId(id) ? id[IdPrefix.Length..].Split(':')[0] : null;
    public static string AssetOf(string id) => IsPakId(id) && id.IndexOf(':', IdPrefix.Length) is int k and > 0 ? id[(k + 1)..] : null;

    public static (PakInfo Pak, PakModel Model) Find(string id)
    {
        if (!IsPakId(id)) return (null, null);
        var pak = ByPlugin(PluginOf(id));
        var model = pak?.Models.FirstOrDefault(m => m.Asset == AssetOf(id));
        return model == null ? (null, null) : (pak, model);
    }

    /// <summary>Concurrent: the background water pass (SceneExporter on cloned objects) looks prefabs up too, and a
    /// missing pak's placeholder is added on its first lookup. Built into a local and swapped in whole.</summary>
    static System.Collections.Concurrent.ConcurrentDictionary<string, Prefab> _prefabs;

    static void BuildPrefabs()
    {
        Load();
        var prefabs = new System.Collections.Concurrent.ConcurrentDictionary<string, Prefab>();
        foreach (var p in _paks)
            foreach (var m in p.Models)
            {
                var size = (m.Max - m.Min).Max(new Vector3(1, 1, 1));
                var centre = (m.Min + m.Max) / 2;
                string hint = $"{m.Name} from {p.FileName}: {size.X / 100:0.##} x {size.Y / 100:0.##} x {size.Z / 100:0.##} m" +
                              (m.Readable ? "" : "; its shape can't be read, the box shows its place");
                prefabs[IdOf(p, m)] = new Prefab(IdOf(p, m), m.Display, GroupOf(p), PrefabKind.Pak, PrefabShape.Box, size,
                                                  BlocksWater: false, Hint: hint, Color: m.Color)
                    { Offset = centre, Measured = true };
            }
        _prefabs = prefabs;
    }

    public static string GroupOf(PakInfo p) => "Pak: " + p.Plugin;

    /// <summary>Every model of every usable pak (not missing ones), in library order.</summary>
    public static IEnumerable<Prefab> Prefabs()
    {
        if (_prefabs == null) BuildPrefabs();
        var prefabs = _prefabs;
        return _paks.Where(p => p.Ok && !p.Missing).SelectMany(p => p.Models.Select(m => prefabs[IdOf(p, m)]));
    }

    public static IEnumerable<string> Groups() { Load(); return _paks.Where(p => p.Ok && !p.Missing && p.Models.Count > 0).Select(GroupOf); }

    /// <summary>The prefab for a pak id: the model when its pak is in the library (even if the file went missing: the level
    /// still shows and keeps it), else a placeholder that marks the object as missing.</summary>
    public static Prefab Get(string id)
    {
        if (!IsPakId(id)) return null;
        if (_prefabs == null) BuildPrefabs();
        var prefabs = _prefabs;
        if (prefabs.TryGetValue(id, out var p)) return p;
        string plugin = PluginOf(id), asset = AssetOf(id) ?? id;
        return prefabs.GetOrAdd(id, new Prefab(id, asset[(asset.LastIndexOf('/') + 1)..] + " (pak missing)", "Pak missing", PrefabKind.Pak, PrefabShape.Box,
                                         new Vector3(100, 100, 100), BlocksWater: false, Color: new Color(0.85f, 0.2f, 0.2f))
            { NotInGame = $"Its pak (plugin {plugin}) is not in your pak library: add it under Paks, or it is left out of the export.",
              Offset = new Vector3(0, 0, 50), Measured = true });
    }

    /// <summary>The pak an object needs, when it is in the library and the file is there.</summary>
    public static PakInfo Usable(string id) => Find(id) is var (pak, _) && pak != null && pak.Ok && !pak.Missing ? pak : null;
}
