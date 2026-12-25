using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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
public static class PakLibrary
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

    // ---------------------------------------------------------------- the check
    /// <summary>
    /// Check a pak like the game does, list its models and cache their shapes. Runs off the main thread (big paks take a
    /// while); `cacheRoot` is the globalized cache folder. A refused pak comes back with Ok false and the reason.
    /// </summary>
    public static PakInfo Check(string path, string cacheRoot, IEnumerable<PakInfo> others, Action<string> progress = null)
    {
        var info = new PakInfo { Path = System.IO.Path.GetFullPath(path) };
        PakInfo Refuse(string why) { info.Ok = false; info.Reason = why; return info; }
        if (!File.Exists(path)) return Refuse("File not found.");
        var fi = new FileInfo(path);
        info.Size = fi.Length; info.Modified = fi.LastWriteTimeUtc.Ticks;
        string stem = System.IO.Path.ChangeExtension(path, null);
        if (!path.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)) return Refuse("Not a .pak file.");
        if (File.Exists(stem + ".utoc") || File.Exists(stem + ".ucas"))
            return Refuse("IoStore packages (.utoc / .ucas) are not supported by the game: cook to a classic .pak (turn off \"Use Io Store\").");
        PakFile opened;
        try { opened = PakFile.Open(path); }
        catch (PakException e) { return Refuse(e.Message); }
        catch (Exception e) { return Refuse("Unreadable pak: " + e.Message); }
        using var pak = opened;

        if (pak.Entries.Any(e => e.Encrypted)) return Refuse("Encrypted files in the pak: rebuild it unencrypted with Unreal 5.6.");
        // one content plugin: every file under Plugins/<Name>/, one AssetRegistry.bin at its root, the rest in Content/
        var plugins = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int registries = 0;
        foreach (var e in pak.Entries)
        {
            string p = PakContent.Normal(e.Path);
            if (p.Split('/').Any(s => s == ".." || s == ".")) return Refuse($"A path in the pak climbs out of its folder: {p}.");
            if (!seen.Add(p)) return Refuse($"Two files differ only in upper / lower case: {p}.");
            int i = ("/" + p).IndexOf("/Plugins/", StringComparison.Ordinal);
            if (i < 0) return Refuse($"The pak must hold exactly one content plugin (Plugins/<Name>/); this file is outside one: {p}.");
            var rest = ("/" + p)[(i + 9)..].Split('/');
            if (rest.Length < 2) return Refuse($"Unexpected file in the pak: {p}.");
            plugins.Add(rest[0]);
            string ext = System.IO.Path.GetExtension(p).ToLowerInvariant();
            if (rest.Length == 2 && rest[1].Equals("AssetRegistry.bin", StringComparison.OrdinalIgnoreCase)) { registries++; continue; }
            if (rest[1] != "Content") return Refuse($"The pak contains files the game refuses (config or code): {p}.");
            if (!Allowed.Contains(ext)) return Refuse($"The pak contains files the game refuses (only cooked assets are allowed): {p}.");
        }
        if (plugins.Count != 1) return Refuse(plugins.Count == 0 ? "The pak holds no content plugin." : $"The pak must hold exactly one content plugin; it has {plugins.Count}: {string.Join(", ", plugins)}.");
        if (registries != 1) return Refuse("The plugin needs exactly one AssetRegistry.bin at its root (cook the plugin as a content-only plugin).");
        string plugin = plugins.First();
        info.Plugin = plugin;
        if (Reserved.Any(r => r.Equals(plugin, StringComparison.OrdinalIgnoreCase)))
            return Refuse($"The plugin name {plugin} is reserved by the game: rename the plugin.");
        var twin = others?.FirstOrDefault(o => o.Plugin.Equals(plugin, StringComparison.OrdinalIgnoreCase) && !SamePath(o.Path, info.Path));
        if (twin != null) return Refuse($"The plugin name {plugin} is taken by {twin.FileName} in your library (the game mounts one pak per plugin name).");

        var content = new PakContent(pak, plugin);
        var packages = content.PackagePaths(".uasset").Concat(content.PackagePaths(".umap")).ToList();
        bool canRead = pak.Entries.All(e => PakFile.CanDecode(e.Method));
        string cacheDir = System.IO.Path.Combine(cacheRoot, info.CacheKey);
        Directory.CreateDirectory(cacheDir);
        if (!canRead)
        {   // Oodle: the game reads it, we can't: models by name, as 1 m boxes
            info.Note = $"Compressed with {string.Join(" / ", pak.Methods)}: the editor can't read its models and shows boxes. Cook with Zlib (or no compression) to see them.";
            foreach (var pp in content.PackagePaths(".uasset").Where(pp => pp[(pp.LastIndexOf('/') + 1)..].StartsWith("SM_", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x))
                info.Models.Add(new PakModel { Asset = pp, Min = new Vector3(-50, -50, 0), Max = new Vector3(50, 50, 100) });
            if (info.Models.Count == 0) return Refuse("No models found by name (SM_...) and the pak's compression can't be read here: cook with Zlib.");
            info.Ok = true;
            return info;
        }
        int done = 0, wrongVersion = 0, uncooked = 0, unusable = 0;
        string badFormat = null;
        // several packages at once (at most 8: a big model takes up to a few hundred MB while it is read)
        var ordered = packages.OrderBy(x => x).ToList();
        var models = new PakModel[ordered.Count];
        void Other(int legacy) { Interlocked.Increment(ref wrongVersion); Interlocked.CompareExchange(ref badFormat, legacy.ToString(), null); }
        Parallel.For(0, ordered.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount - 1, 1, 8) }, i =>
        {
            string pp = ordered[i];
            int nth = Interlocked.Increment(ref done);
            if (nth % 20 == 0) progress?.Invoke($"Reading {nth} / {ordered.Count} packages");
            var pkg = content.Package(pp);
            if (pkg == null)
            {
                var head = content.Read(pp, ".uasset") ?? content.Read(pp, ".umap");
                if (head != null && UPackage.LooksLikePackage(head) && BitConverter.ToInt32(head, 4) != -9) Other(BitConverter.ToInt32(head, 4));
                return;   // a header this reader doesn't follow (levels with unusual tables): skipped
            }
            if (pkg.Legacy != -9) { Other(pkg.Legacy); return; }
            if (!pkg.Unversioned || (pkg.Flags & 0x80000000) == 0) { Interlocked.Increment(ref uncooked); return; }
            var classes = pkg.Exports.Select(e => e.Class).ToList();
            if (classes.Contains("BlueprintGeneratedClass") || classes.Contains("World")) { Interlocked.Increment(ref unusable); return; }
            var sm = pkg.Exports.FirstOrDefault(e => e.Class == "StaticMesh");
            if (sm == null) return;
            var model = new PakModel { Asset = pp, Object = sm.Name, Min = new Vector3(-50, -50, 0), Max = new Vector3(50, 50, 100) };
            try
            {
                var uexp = content.Read(pp, ".uexp");
                var mesh = PakMesh.Read(pkg, uexp, null) ?? (content.Entry(pp, ".ubulk") != null ? PakMesh.Read(pkg, uexp, content.Read(pp, ".ubulk")) : null);
                if (mesh != null)
                {
                    var colours = mesh.Slots.Select(s => PakColors.Of(content, s.Split('.')[0])).ToList();
                    model.Min = mesh.Bounds.Position; model.Max = mesh.Bounds.End;
                    model.Color = colours.Count == 0 ? PakColors.Grey : Average(mesh, colours);
                    WriteCache(System.IO.Path.Combine(cacheDir, CacheName(pp)), mesh, colours);
                    model.Readable = true;
                }
            }
            catch (Exception e) { GD.PrintErr($"[paks] {pp}: {e.Message}"); }
            models[i] = model;
        });
        info.Unusable = unusable;
        info.Models.AddRange(models.Where(m => m != null));   // in path order, as before
        if (wrongVersion > 0 && info.Models.Count == 0)
            return Refuse($"Cooked for another Unreal version (package format {badFormat}): DrainSim needs Unreal 5.6.");
        if (uncooked > 0 && info.Models.Count == 0)
            return Refuse("The packages are not cooked (editor assets): cook the plugin for Windows with Unreal 5.6.");
        if (info.Models.Count == 0)
            return Refuse(info.Unusable > 0 ? "No models found: Blueprints and levels are not supported by the game, only static meshes."
                                            : "No models (static meshes) found in the pak.");
        int boxes = info.Models.Count(m => !m.Readable);
        if (boxes > 0) info.Note = $"{boxes} model(s) could not be read and show as boxes.";
        if (wrongVersion > 0) info.Note += (info.Note.Length > 0 ? " " : "") + $"{wrongVersion} package(s) are for another Unreal version and were skipped.";
        info.Ok = true;
        return info;
    }

    /// <summary>The model's colour weighted by how many triangles each slot draws.</summary>
    static Color Average(PakMesh mesh, List<Color> colours)
    {
        float r = 0, g = 0, b = 0, w = 0;
        foreach (var s in mesh.Sections)
        {
            var c = s.Slot < colours.Count ? colours[s.Slot] : PakColors.Grey;
            r += c.R * s.Triangles; g += c.G * s.Triangles; b += c.B * s.Triangles; w += s.Triangles;
        }
        return w > 0 ? new Color(r / w, g / w, b / w) : PakColors.Grey;
    }

    // ---------------------------------------------------------------- mesh cache
    static string CacheName(string asset) => asset.Trim('/').Replace('/', '_') + ".mesh";

    static void WriteCache(string file, PakMesh m, List<Color> colours)
    {
        using var w = new BinaryWriter(File.Create(file));
        w.Write(0x48534D44);   // "DMSH"
        w.Write(m.Positions.Length);
        w.Write(MemoryMarshal.AsBytes(m.Positions.AsSpan()));   // x, y, z floats
        bool normals = m.Normals != null;
        w.Write(normals);
        if (normals) w.Write(MemoryMarshal.AsBytes(m.Normals.AsSpan()));
        w.Write(m.Indices.Length);
        w.Write(MemoryMarshal.AsBytes(m.Indices.AsSpan()));
        w.Write(m.Sections.Count);
        foreach (var s in m.Sections) { w.Write(s.Slot); w.Write(s.FirstIndex); w.Write(s.Triangles); }
        w.Write(colours.Count);
        foreach (var c in colours) { w.Write(c.R); w.Write(c.G); w.Write(c.B); }
    }

    static (PakMesh Mesh, List<Color> Colours)? ReadCache(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var r = new BinaryReader(File.OpenRead(file));
            if (r.ReadInt32() != 0x48534D44) return null;
            var m = new PakMesh();
            int n = r.ReadInt32();
            m.Positions = Many<Vector3>(r, n);
            if (r.ReadBoolean()) m.Normals = Many<Vector3>(r, n);
            m.Indices = Many<int>(r, r.ReadInt32());
            int sc = r.ReadInt32();
            for (int i = 0; i < sc; i++) m.Sections.Add(new MeshSection(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
            var cols = new List<Color>();
            int cc = r.ReadInt32();
            for (int i = 0; i < cc; i++) cols.Add(new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            return (m, cols);
        }
        catch (Exception) { return null; }
    }

    static T[] Many<T>(BinaryReader r, int n) where T : unmanaged
    {
        var a = new T[n];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(a.AsSpan()));
        return a;
    }

    static readonly Dictionary<string, ArrayMesh> _meshes = new();

    /// <summary>A model's shape read from the cache and prepared for Godot; any thread.</summary>
    public sealed record Prepared(List<PakMesh.Surface> Surfaces, List<Color> Colours, Color Fallback)
    {
        public ArrayMesh Build() => PakMesh.ToGodot(Surfaces, slot => slot < Colours.Count ? Colours[slot] : Fallback);
    }

    /// <summary>The cache file of a readable model, or null.</summary>
    static string MeshFile(PakInfo pak, PakModel model) =>
        pak != null && model.Readable ? System.IO.Path.Combine(ProjectSettings.GlobalizePath(CacheDir), pak.CacheKey, CacheName(model.Asset)) : null;

    static Prepared Prepare(string file, Color fallback) => file != null && ReadCache(file) is var (mesh, cols) ? new Prepared(mesh.Surfaces(), cols, fallback) : null;

    /// <summary>Read and prepare a model's shape in the background (null result: no shape, draw the box).</summary>
    public static Task<Prepared> PrepareAsync(string prefabId)
    {
        var (pak, model) = Find(prefabId);
        string file = MeshFile(pak, model);
        return file == null ? Task.FromResult<Prepared>(null) : Task.Run(() => Prepare(file, model.Color));
    }

    /// <summary>The model's points (Unreal cm, its own origin) and triangles, or nulls when it could not be read; any thread.</summary>
    public static (Vector3[] Points, int[] Triangles) Shape(string prefabId)
    {
        var (pak, model) = Find(prefabId);
        return MeshFile(pak, model) is string file && ReadCache(file) is var (mesh, _) ? (mesh.Positions, mesh.Indices) : default;
    }

    /// <summary>The model's shape for the editor (Godot metres, its own origin as pivot), or null (draw the box).</summary>
    public static ArrayMesh GodotMesh(string prefabId)
    {
        if (_meshes.TryGetValue(prefabId, out var am)) return am;
        var (pak, model) = Find(prefabId);
        return _meshes[prefabId] = pak == null ? null : Prepare(MeshFile(pak, model), model.Color)?.Build();
    }

    /// <summary>Load the shapes a level needs before it is drawn: read and prepared side by side, a few at a time so the
    /// memory stays low (one after the other, a level with many big models stood still for seconds).</summary>
    public static void Preload(IEnumerable<string> prefabIds)
    {
        var want = prefabIds.Where(IsPakId).Distinct().Where(id => !_meshes.ContainsKey(id)).ToList();
        foreach (var part in want.Chunk(16))
        {
            var tasks = part.Select(id => (Id: id, Task: PrepareAsync(id))).ToList();
            foreach (var (id, t) in tasks) _meshes[id] = t.GetAwaiter().GetResult()?.Build();
        }
    }

    /// <summary>Re-read every pak whose cache is gone (the cache folder was cleared): runs Check again in the caller's thread.</summary>
    public static bool CacheMissing(PakInfo p) =>
        p.Models.Any(m => m.Readable) && !Directory.Exists(System.IO.Path.Combine(ProjectSettings.GlobalizePath(CacheDir), p.CacheKey));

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
