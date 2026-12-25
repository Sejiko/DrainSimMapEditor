using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace DrainSimMapEditor;

/// <summary>Earlier versions: autosaves and the backups made on saving.</summary>
public partial class LevelProject
{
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
}
