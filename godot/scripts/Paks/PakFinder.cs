using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DrainSimMapEditor.Paks;

/// <summary>Finds .pak files on the computer (playtest 3: finding a pak should be easier): the Workshop items, DrainSim's
/// scenes, Downloads and the folders used before, each with its folders one level down. Only the pak's index is read, for
/// the plugin name: that is what a level remembers of its pak.</summary>
public static class PakFinder
{
    public sealed record Found(string Path, string Plugin, long Size);

    public static List<Found> Find(IEnumerable<string> dirs)
    {
        var got = new List<Found>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in dirs.Where(d => !string.IsNullOrEmpty(d)).Select(System.IO.Path.GetFullPath).Distinct())
            foreach (var folder in new[] { dir }.Concat(Sub(dir)))
                foreach (var file in Files(folder))
                    if (seen.Add(file) && PluginOf(file) is string plugin) got.Add(new Found(file, plugin, new FileInfo(file).Length));
        // the same pak beside a scene and in the Workshop: once, the first found
        return got.GroupBy(f => (f.Plugin.ToLowerInvariant(), f.Size)).Select(g => g.First()).OrderBy(f => f.Plugin, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static IEnumerable<string> Sub(string dir) { try { return Directory.GetDirectories(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); } }
    static IEnumerable<string> Files(string dir) { try { return Directory.GetFiles(dir, "*.pak"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); } }

    /// <summary>The one plugin in a pak; null for a pak that is none of DrainSim's kind (a game's own, an unreadable one).</summary>
    public static string PluginOf(string file)
    {
        try
        {
            using var pak = PakFile.Open(file);
            string one = null;
            foreach (var e in pak.Entries)
            {
                string p = "/" + PakContent.Normal(e.Path); int i = p.IndexOf("/Plugins/", StringComparison.Ordinal);
                if (i < 0) return null;
                string name = p[(i + 9)..].Split('/')[0];
                if (one != null && one != name) return null;
                one = name;
            }
            return one;
        }
        catch (Exception) { return null; }
    }
}
