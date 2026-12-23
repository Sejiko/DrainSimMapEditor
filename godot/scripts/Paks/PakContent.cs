using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DrainSimMapEditor.Paks;

/// <summary>
/// A pak's content plugin seen as Unreal packages: "/&lt;Plugin&gt;/Dir/Name" -> its .uasset / .uexp / .ubulk entries
/// (pak paths look like "../../../DrainSim/Plugins/&lt;Plugin&gt;/Content/Dir/Name.uasset").
/// </summary>
public sealed class PakContent
{
    public readonly PakFile Pak;
    public readonly string Plugin;
    readonly Dictionary<string, PakEntry> _files = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, UPackage> _packages = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Material path -> its colour (models share materials: each was worked out again for every model).</summary>
    public readonly ConcurrentDictionary<string, Godot.Color> Colours = new(StringComparer.OrdinalIgnoreCase);

    public PakContent(PakFile pak, string plugin)
    {
        Pak = pak; Plugin = plugin;
        foreach (var e in pak.Entries)
            if (PackageKey(e.Path, plugin) is string key) _files[key] = e;
    }

    /// <summary>"/Plugin/Dir/Name.ext" for an entry under Plugins/&lt;plugin&gt;/Content/, else null.</summary>
    public static string PackageKey(string entryPath, string plugin)
    {
        string p = Normal(entryPath);
        string marker = "/Plugins/" + plugin + "/Content/";
        int i = ("/" + p).IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        return i < 0 ? null : "/" + plugin + "/" + ("/" + p)[(i + marker.Length)..];
    }

    /// <summary>A pak path without the mount's "../" steps and doubled slashes.</summary>
    public static string Normal(string path)
    {
        var s = path.Replace('\\', '/');
        while (s.Contains("//")) s = s.Replace("//", "/");
        while (s.StartsWith("../")) s = s[3..];
        return s.TrimStart('/');
    }

    public IEnumerable<string> PackagePaths(string ext = ".uasset") =>
        _files.Keys.Where(k => k.EndsWith(ext, StringComparison.OrdinalIgnoreCase)).Select(k => k[..^ext.Length]);

    public bool Has(string packagePath) => packagePath != null && _files.ContainsKey(packagePath + ".uasset");
    public PakEntry Entry(string packagePath, string ext) => _files.TryGetValue(packagePath + ext, out var e) ? e : null;

    public byte[] Read(string packagePath, string ext) => Entry(packagePath, ext) is { } e ? Pak.Read(e) : null;

    public (byte[] Head, byte[] Tail)? ReadEnds(string packagePath, string ext) => Entry(packagePath, ext) is { } e ? Pak.ReadEnds(e) : null;

    /// <summary>The package header, or null when it can't be read (Oodle, not a package).</summary>
    public UPackage Package(string packagePath)
    {
        if (_packages.TryGetValue(packagePath, out var p)) return p;
        try { var b = Read(packagePath, ".uasset"); p = b != null ? UPackage.Parse(b) : null; }
        catch (Exception) { p = null; }
        return _packages[packagePath] = p;
    }
}
