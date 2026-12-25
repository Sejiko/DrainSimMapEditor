using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Reads a DrainSim scene (&lt;name&gt;.json and the files beside it, from the game's SaveScenes folder or a Workshop item)
/// into the editor's terms: base world, weather, objects, standing water and dirt. The reverse of SceneExporter, so what
/// the exporter adds for the game (spawn pad, hidden goal pit, drain grates, slab pieces) is recognised and left out.
/// What the editor has no prefab for is counted in Skipped (by kind) and named in the report.
/// </summary>
public partial class SceneImporter
{
    public string Name, Title;
    public int BaseWorld, Weather;
    public bool Superflat;
    public readonly List<PlacedObject> Objects = new();
    public readonly List<WaterLayer.Body> Water = new();
    public readonly List<DirtAreas.Area> Areas = new();
    /// <summary>Actors left out, by what they are (mesh or class name), with their count.</summary>
    public readonly SortedDictionary<string, int> Skipped = new();
    /// <summary>Things the user should know (dug holes, pak models without the pak in the library, ...).</summary>
    public readonly List<string> Notes = new();
    /// <summary>Paks the scene mounts (file names, beside its .json).</summary>
    public readonly List<string> MountedPaks = new();
    /// <summary>Paks the scene needs that are not in the library (plugin, how many models; 0: its whole world is in it). Their
    /// models are left out until they are added (playtest 4: an imported map never said that its pak was missing).</summary>
    public readonly Dictionary<string, int> NeededPaks = new(StringComparer.OrdinalIgnoreCase);
    static string PluginOf(string asset) => asset.TrimStart('/').Split('/')[0];
    static bool HavePak(string plugin) => Paks.PakLibrary.ByPlugin(plugin) is { Ok: true, Missing: false };
    /// <summary>The editor project that exported this scene (its .dsme owner mark), if any.</summary>
    public string OwnerId;
    string _notes;   // the second line of its .dsme file: title, description, badge, locked and hidden pieces

    /// <summary>Dirt steps: column tops are rounded to this (uu) and equal neighbours merged into one block area.</summary>
    public const double DirtStepUu = 15;
    /// <summary>Water surfaces are rounded to this (uu): water on a slope would otherwise be one rectangle per pixel.</summary>
    public const double WaterStepUu = 5;
    /// <summary>At most this many water rectangles: above it the surface is rounded in bigger steps.</summary>
    public const int WaterBudget = 3000;
    /// <summary>At most this many dirt areas: above it the dirt height is rounded in bigger steps.</summary>
    public const int DirtBudget = 3000;
    /// <summary>At most this many models from a pak's level (its own models all, then the biggest foliage copies): grass
    /// by the ten thousand would make the editor slow.</summary>
    public const int LevelBudget = 20000;
    /// <summary>The pak level the scene loads as its world ("/Plugin/Maps/Name"; null: one of the game's worlds) and where.</summary>
    public string CustomLevel;
    Vector3 _customAt;

    readonly string _dir;
    int _otherMaterials;
    double[] _tops;
    /// <summary>Written by the editor: its dirt lies GameUnits.DirtLift higher in the voxels than the editor draws it (dirt
    /// from the game's own editor has no lift).</summary>
    bool _ours;
    double Lift => _ours ? GameUnits.DirtLift : 0;
    /// <summary>Landscape height at Unreal (x, y) for the scene's base world (null: none there). Set before Read.</summary>
    public Func<int, Func<double, double, double?>> LandscapeFor;

    /// <summary>LandscapeFor for a scene read inside the app: the base world's heights from a hidden Landscape under
    /// `parent` (freed at the end of the frame; Read runs at once).</summary>
    public static Func<int, Func<double, double, double?>> LandscapeUnder(Node parent) => level =>
    {
        if (level <= 0) return null;
        var l = new Landscape { Name = "ImportHeights", Visible = false };
        parent.AddChild(l);
        l.Load(level);
        l.QueueFree();
        return l.HeightAtUnreal;
    };

    public SceneImporter(string jsonPath)
    {
        _dir = Path.GetDirectoryName(jsonPath);
        Name = Path.GetFileNameWithoutExtension(jsonPath);
        Title = Name.Replace('_', ' ').Trim();
    }

    string File(string suffix) => Path.Combine(_dir, Name + suffix);

    public void Read()
    {
        var data = JsonNode.Parse(System.IO.File.ReadAllText(File(".json")))!.AsObject();
        OwnerId = SceneExporter.OwnerOf(_dir, Name);
        _notes = SceneExporter.NotesOf(_dir, Name);
        try { if (_notes != null && (string)JsonNode.Parse(_notes)?["title"] is { Length: > 0 } t) Title = t; } catch (Exception) { }
        if (data["MountedPaks"] is JsonArray mp) MountedPaks.AddRange(mp.Select(x => x?.GetValue<string>()).Where(x => !string.IsNullOrEmpty(x)));
        var actors = data["Actors"]?.AsArray() ?? new JsonArray();
        bool ours = _ours = OwnerId != null || actors.Any(a => NameOf(a).StartsWith("Editor_", StringComparison.Ordinal));
        foreach (var a in actors) ReadActor(a, ours);
        if (CustomLevel != null)
        {
            try { ReadPakLevel(); }
            catch (Exception e) { Notes.Add($"The models of the level {CustomLevel} could not be read: {e.Message}"); }
        }
        if (Objects.Count(o => o.PrefabId == "player_start") > 1) KeepFirst("player_start");
        if (Objects.Count(o => o.PrefabId == "truck_spawn") > 1) KeepFirst("truck_spawn");
        var height = LandscapeFor?.Invoke(BaseWorld);
        try { ReadDirt(height); }
        catch (InvalidDataException) { Notes.Add("The dirt file is in a newer layout the importer cannot read yet: no dirt imported."); }
        catch (Exception e) { Notes.Add($"Dirt not read: {e.Message}"); }
        if (_tops != null && Objects.FirstOrDefault(o => o.PrefabId == "player_start") is { } ps)
        {   // on dirt the exporter lifts the spawn pad DirtLift: the feet stood that much lower
            int vx = (int)Math.Floor(ps.Position.X / GameUnits.Voxel) + GameUnits.HalfVoxels, vy = (int)Math.Floor(ps.Position.Y / GameUnits.Voxel) + GameUnits.HalfVoxels;
            float lift = (float)(GameUnits.DirtLift * GameUnits.Voxel);
            if (vx >= 0 && vy >= 0 && vx < 2 * GameUnits.HalfVoxels && vy < 2 * GameUnits.HalfVoxels
                && _tops[vy * 2 * GameUnits.HalfVoxels + vx] is double t && !double.IsNaN(t)
                && _ours && Math.Abs(ps.Position.Z - lift - GameUnits.VoxelToWorldZ(t - Lift)) < 5)
                ps.Position.Z -= lift;
        }
        try { ReadWater(skipPit: actors.Any(a => NameOf(a) == "Editor_WaterArea")); } catch (Exception e) { Notes.Add($"Water not read: {e.Message}"); }
        foreach (var g in Objects) if (g.Kept?["Water"] != null) g.Kept["Water"] = SceneExporter.HighestWater(g, Water);
    }

    void KeepFirst(string id)
    {
        var extra = Objects.Where(o => o.PrefabId == id).Skip(1).ToList();
        foreach (var o in extra) Objects.Remove(o);
        Notes.Add($"The scene had {extra.Count + 1} of \"{Prefabs.Get(id)?.Name}\": the first one is kept.");
    }

    void Skip(string what) => Skipped[what] = Skipped.TryGetValue(what, out int n) ? n + 1 : 1;

    // ---------------------------------------------------------------- result
    /// <summary>Picked at the import: only to try it out (LevelProject.TestOnly).</summary>
    public bool TestOnly;

    /// <summary>A new project in projectsDir with everything read. Paks the scene mounts are not copied.</summary>
    public LevelProject CreateProject(string projectsDir)
    {
        var p = LevelProject.Create(projectsDir, Title, $"Imported from the DrainSim scene \"{Name}\".", BaseWorld, Weather);
        p.Superflat = Superflat; p.TestOnly = TestOnly;
        p.Objects.AddRange(Objects);
        p.Areas.AddRange(Areas);
        p.Water.AddRange(Water);
        p.TakeEditorNotes(_notes);
        p.Save(0);
        return p;
    }

    /// <summary>What was read and what was left out, for the user.</summary>
    public string Report()
    {
        static string N(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
        var sb = new System.Text.StringBuilder();
        sb.Append($"{N(Objects.Count, "object")}, {N(Areas.Count, "dirt area")}, {N(Water.Count, "water area")}; world {BaseWorlds.Get(BaseWorld).Name}, weather {Weathers.Get(Weather).Name}.");
        if (Skipped.Count > 0)
        {
            int n = Skipped.Values.Sum();
            sb.Append($"\n\nLeft out ({n}): ");
            sb.Append(string.Join(", ", Skipped.OrderByDescending(k => k.Value).Take(12).Select(k => $"{k.Key} x{k.Value}")));
            if (Skipped.Count > 12) sb.Append($", and {Skipped.Count - 12} more kinds");
        }
        if (_otherMaterials > 0) sb.Append($"\n\n{_otherMaterials} boxes have a material the editor does not offer: they are concrete now.");
        if (MountedPaks.Count > 0) sb.Append($"\n\nThe scene uses paks: {string.Join(", ", MountedPaks)}.");
        foreach (var note in Notes) sb.Append("\n\n").Append(note);
        return sb.ToString();
    }
}
