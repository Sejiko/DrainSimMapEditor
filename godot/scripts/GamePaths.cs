using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace DrainSimMapEditor;

/// <summary>
/// Everything the editor touches on disk, derived from the DrainSim install folder (product decision: the user picks
/// only that folder). Linux/Proton keeps the game's user folders in the Proton prefix of the same Steam library.
/// </summary>
public class GamePaths
{
    public const string AppId = "2963800";
    /// <summary>Test slot: the subscribed workshop map "Barns" (dev test route, see docs/handoff.md).</summary>
    public const string BarnsItem = "3846326208", BarnsName = "barns";
    /// <summary>The shared "test slot" workshop item (an empty map the product owner publishes; players subscribe once and the
    /// editor overwrites its local copy to play a level with the truck and tools). Empty until it is published.</summary>
    public const string TestSlotItem = "";

    public string GameDir { get; }
    public GamePaths(string gameDir) => GameDir = Path.GetFullPath(gameDir);

    public bool IsValid => File.Exists(Path.Combine(GameDir, "DrainSim.exe"));
    /// <summary>.../steamapps</summary>
    public string SteamApps => Path.GetDirectoryName(Path.GetDirectoryName(GameDir));

    /// <summary>DrainSim's "Saved" folder (SaveGames, Config).</summary>
    public string SavedDir => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DrainSim", "Saved")
        : Path.Combine(SteamApps, "compatdata", AppId, "pfx", "drive_c", "users", "steamuser", "AppData", "Local", "DrainSim", "Saved");

    /// <summary>The level editor's scene folder.</summary>
    public string SaveScenesDir => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DrainSim", "SaveScenes")
        : Path.Combine(SteamApps, "compatdata", AppId, "pfx", "drive_c", "users", "steamuser", "Documents", "DrainSim", "SaveScenes");

    /// <summary>The player's field of view from DrainSim's own settings (horizontal, for a 16:9 screen), if readable.</summary>
    public float? GameFov()
    {
        try
        {
            string cfg = Path.Combine(SavedDir, "Config", "MenuSystemConfig.json");
            if (!IsValid || !File.Exists(cfg)) return null;
            var m = Regex.Match(File.ReadAllText(cfg), "\"FieldOfViewHorizontal\"\\s*:\\s*([0-9.]+)");
            return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        catch { return null; }
    }

    public string BarnsDir => WorkshopItemDir(BarnsItem);
    public string WorkshopItemDir(string item) => Path.Combine(SteamApps, "workshop", "content", AppId, item);

    /// <summary>The scene name inside a downloaded workshop item (its .json file), or null.</summary>
    public static string SceneNameIn(string itemDir)
    {
        if (!Directory.Exists(itemDir)) return null;
        foreach (var f in Directory.GetFiles(itemDir, "*.json"))
            return Path.GetFileNameWithoutExtension(f);
        return null;
    }

    /// <summary>Find DrainSim in the usual Steam libraries (including every library listed in libraryfolders.vdf).</summary>
    public static string Detect()
    {
        var steamRoots = new List<string>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            steamRoots.Add(@"C:\Program Files (x86)\Steam");
            steamRoots.Add(@"C:\Program Files\Steam");
        }
        else
        {
            steamRoots.Add(Path.Combine(home, ".local/share/Steam"));
            steamRoots.Add(Path.Combine(home, ".steam/steam"));
            steamRoots.Add(Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam"));
        }
        var libraries = new List<string>(steamRoots);
        foreach (var root in steamRoots)
        {
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        foreach (var lib in libraries)
        {
            var p = Path.Combine(lib, "steamapps", "common", "DrainSim");
            if (new GamePaths(p).IsValid) return p;
        }
        return null;
    }
}
