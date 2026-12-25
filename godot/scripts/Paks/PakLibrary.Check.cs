using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>Reading a pak the first time: which models it has and which can be used.</summary>
public static partial class PakLibrary
{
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

        if (Forbidden(pak, out string plugin) is string why) return Refuse(why);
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
            models[i] = ReadModel(content, pp, cacheDir, ref unusable, ref uncooked, Other);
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

    /// <summary>Why the game refuses this pak: it wants one content plugin (every file under Plugins/&lt;Name&gt;/, one
    /// AssetRegistry.bin at its root, the rest in Content/). Null: it takes it, `plugin` is its name.</summary>
    static string Forbidden(PakFile pak, out string plugin)
    {
        plugin = null;
        if (pak.Entries.Any(e => e.Encrypted)) return "Encrypted files in the pak: rebuild it unencrypted with Unreal 5.6.";
        var plugins = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int registries = 0;
        foreach (var e in pak.Entries)
        {
            string p = PakContent.Normal(e.Path);
            if (p.Split('/').Any(s => s == ".." || s == ".")) return $"A path in the pak climbs out of its folder: {p}.";
            if (!seen.Add(p)) return $"Two files differ only in upper / lower case: {p}.";
            int i = ("/" + p).IndexOf("/Plugins/", StringComparison.Ordinal);
            if (i < 0) return $"The pak must hold exactly one content plugin (Plugins/<Name>/); this file is outside one: {p}.";
            var rest = ("/" + p)[(i + 9)..].Split('/');
            if (rest.Length < 2) return $"Unexpected file in the pak: {p}.";
            plugins.Add(rest[0]);
            string ext = System.IO.Path.GetExtension(p).ToLowerInvariant();
            if (rest.Length == 2 && rest[1].Equals("AssetRegistry.bin", StringComparison.OrdinalIgnoreCase)) { registries++; continue; }
            if (rest[1] != "Content") return $"The pak contains files the game refuses (config or code): {p}.";
            if (!Allowed.Contains(ext)) return $"The pak contains files the game refuses (only cooked assets are allowed): {p}.";
        }
        if (plugins.Count != 1) return plugins.Count == 0 ? "The pak holds no content plugin." : $"The pak must hold exactly one content plugin; it has {plugins.Count}: {string.Join(", ", plugins)}.";
        if (registries != 1) return "The plugin needs exactly one AssetRegistry.bin at its root (cook the plugin as a content-only plugin).";
        plugin = plugins.First();
        return null;
    }

    /// <summary>The model in one package, its shape written into the cache; null when there is none.</summary>
    static PakModel ReadModel(PakContent content, string pp, string cacheDir, ref int unusable, ref int uncooked, Action<int> other)
    {
        var pkg = content.Package(pp);
        if (pkg == null)
        {
            var head = content.Read(pp, ".uasset") ?? content.Read(pp, ".umap");
            if (head != null && UPackage.LooksLikePackage(head) && BitConverter.ToInt32(head, 4) != -9) other(BitConverter.ToInt32(head, 4));
            return null;   // a header this reader doesn't follow (levels with unusual tables): skipped
        }
        if (pkg.Legacy != -9) { other(pkg.Legacy); return null; }
        if (!pkg.Unversioned || (pkg.Flags & 0x80000000) == 0) { Interlocked.Increment(ref uncooked); return null; }
        var classes = pkg.Exports.Select(e => e.Class).ToList();
        if (classes.Contains("BlueprintGeneratedClass") || classes.Contains("World")) { Interlocked.Increment(ref unusable); return null; }
        var sm = pkg.Exports.FirstOrDefault(e => e.Class == "StaticMesh");
        if (sm == null) return null;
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
        return model;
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
}
