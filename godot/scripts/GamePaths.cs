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

    public string BarnsDir => Path.Combine(SteamApps, "workshop", "content", AppId, BarnsItem);

    /// <summary>A voxel save written by the game itself, used for its file wrapper.</summary>
    public string VoxelTemplate
    {
        get
        {
            foreach (var n in new[] { "default_voxel.sav", "00_Editor_Temp_Voxel.sav" })
            {
                var p = Path.Combine(SavedDir, "SaveGames", n);
                if (File.Exists(p)) return p;
            }
            return null;
        }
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
