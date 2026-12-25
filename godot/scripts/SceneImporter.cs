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
public class SceneImporter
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

    // ---------------------------------------------------------------- actors
    static string NameOf(JsonNode a) => a?["QuietComponent"]?["Name"]?.GetValue<string>() ?? "";
    static string ClassOf(JsonNode a)
    {   // "/Script/CoreUObject.Class'/Game/.../BP_X.BP_X_C'" -> "BP_X_C"
        string c = a?["Class"]?.GetValue<string>() ?? "";
        c = c.TrimEnd('\'');
        return c[(c.LastIndexOfAny(new[] { '.', '/' }) + 1)..];
    }
    static string MeshOf(JsonNode a) => a?["ComponentsTree"]?["StaticMesh"]?.GetValue<string>();
    /// <summary>"/Script/Engine.StaticMesh'/Game/X/SM_Y.SM_Y'" -> "/Game/X/SM_Y" (case kept).</summary>
    static string AssetOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        int q = path.IndexOf('\'');
        string inner = q >= 0 ? path[(q + 1)..].TrimEnd('\'') : path;
        int dot = inner.LastIndexOf('.');
        return dot > inner.LastIndexOf('/') ? inner[..dot] : inner;
    }
    static string ShortName(string asset) => asset[(asset.LastIndexOf('/') + 1)..];
    static string[] TagsOf(JsonNode a) => a?["Tags"] is JsonArray t ? t.Select(x => x?.GetValue<string>() ?? "").ToArray() : Array.Empty<string>();
    static double Num(JsonNode n, double fallback = 0)
    {
        try { return n == null ? fallback : n.GetValue<double>(); } catch { return fallback; }
    }
    static Vector3 Vec(JsonNode n, Vector3 fallback = default) =>
        n == null ? fallback : new Vector3((float)Num(n["x"]), (float)Num(n["y"]), (float)Num(n["z"]));

    static Dictionary<string, Prefab> _byClass, _byMesh;
    static Dictionary<string, Vector3> _templateScale;

    /// <summary>Game prefabs by the class of their template actor, and by the static mesh of plain-mesh templates.</summary>
    static void Index()
    {
        if (_byClass != null) return;
        _byClass = new(); _byMesh = new(StringComparer.OrdinalIgnoreCase); _templateScale = new();
        var t = JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://templates/objects.json"))!.AsObject();
        // a template shared by several prefabs (the mud drains) goes to the one in the menu, named like the template
        var order = Prefabs.All.Where(p => p.Kind == PrefabKind.Game && p.Template != null)
            .OrderBy(p => p.Legacy).ThenBy(p => p.Id == p.Template ? 0 : 1);
        foreach (var p in order)
        {
            if (t[p.Template] is not JsonObject tt || tt["actor"] is not JsonObject actor) continue;
            _templateScale.TryAdd(p.Id, Vec(actor["Transform"]?["scale3D"], Vector3.One));
            string cls = ClassOf(actor);
            if (cls == "StaticMeshActor")
            {
                string mesh = AssetOf(MeshOf(actor));
                if (mesh.Length > 0) _byMesh.TryAdd(mesh, p);
            }
            else _byClass.TryAdd(cls, p);
        }
        foreach (var p in Prefabs.All.Where(p => p.GameMesh != null)) { _byMesh.TryAdd(p.GameMesh, p); _templateScale.TryAdd(p.Id, Vector3.One); }
        // the editor's basic shapes: the first prefab per mesh (the 1 m block, pillar, ball, cone, flat plane)
        foreach (var p in Prefabs.All.Where(p => p.Kind == PrefabKind.Mesh && !p.Legacy && p.Id is "block" or "pillar" or "ball" or "basic_cone" or "plane"))
            _byMesh.TryAdd(AssetOf(p.MeshPath), p);
        _byMesh.TryAdd("/Engine/BasicShapes/Cube", Prefabs.Get("block"));
        _byMesh.TryAdd("/Engine/BasicShapes/Cylinder", Prefabs.Get("pillar"));
        _byMesh.TryAdd("/Engine/BasicShapes/Sphere", Prefabs.Get("ball"));
        _byMesh.TryAdd("/Engine/BasicShapes/Cone", Prefabs.Get("basic_cone"));
    }

    readonly Dictionary<string, PlacedObject> _crumbling = new();   // by the start of their parts' names

    void ReadActor(JsonNode a, bool ours)
    {
        Index();
        string name = NameOf(a), cls = ClassOf(a);
        if (name.Length == 0 && a?["Class"] == null) return;
        switch (cls)
        {
            case "BP_EditorStreamLevelLoader_C":
                BaseWorld = (int)Num(a["Level"]);
                if (a["CustomLevel"]?.GetValue<string>() is string cl && cl.Length > 1 && cl != "None")
                {
                    CustomLevel = cl;
                    _customAt = Vec(a["CustomLocation"]);
                }
                return;
            case "BP_WeatherProxy_C":
                Weather = (int)Num(a["WeatherPreset"]);
                return;
            case "BP_LevelController_C" or "PostProcessVolume" or "BP_QuietFolder_C":
                return;   // scene plumbing the exporter brings itself
            case "BP_PlayerStart_C" or "PlayerStart":
                // the player's capsule centre: its feet ~95 uu lower, over the spawn pad the export adds (5 uu)
                AddAt(a, Prefabs.Get("player_start"), lift: -100, uprightOnly: true);
                return;
            case "BP_VehicleLoader_C":
                AddAt(a, Prefabs.Get("truck_spawn"), lift: -20, uprightOnly: true);
                return;
            case "BP_MeasureVolume_C":
                ReadGoal(a, name);
                return;
        }
        // what the exporter adds around the user's objects
        if (name is "Editor_SpawnPad") return;
        // (Editor_<prefab>_grate_<n>; an object of the user's own is Editor_<prefab>_<n>, also when its id ends in "grate")
        bool own = ours && name.LastIndexOf('_') is int cut and > 7 && Prefabs.Get(name[7..cut]) != null;
        if (ours && !own && (name.Contains("_grate_") || name.Contains("_core_") || name.StartsWith("Editor_post_", StringComparison.Ordinal)))
            return;

        if (ours && !own && name.StartsWith("Editor_" + CrumblingWall.Id, StringComparison.Ordinal))
        {   // the front is the wall, the back tells how thick it is; the export makes the rest again
            if (name.Contains(CrumblingWall.BlockName)) return;
            if (name.IndexOf(CrumblingWall.ShellName, StringComparison.Ordinal) is int at and > 0)
            {
                string wall = name[..at], part = name[(at + CrumblingWall.ShellName.Length)..];
                if (part == "0") { AddMesh(a, Prefabs.Get(CrumblingWall.Id)); _crumbling[wall] = Objects[^1]; }
                else if (part == "1" && _crumbling.TryGetValue(wall, out var w))
                {
                    var over = Translation(a) - w.Position; float d = over.Length();
                    w.Size += w.Size.X < w.Size.Y ? new Vector3(d, 0, 0) : new Vector3(0, d, 0);
                    w.Position += over / 2;
                }
                return;
            }
        }

        if (cls == "StaticMeshActor")
        {
            string asset = AssetOf(MeshOf(a));
            if (IsPakAsset(asset))
            {
                if (PakModelFor(asset) is { Model: not null } pak) AddPak(a, pak);
                else
                {
                    Skip($"{ShortName(asset)} (pak model: add its pak under Paks first)");
                    if (PluginOf(asset) is var need && !HavePak(need)) NeededPaks[need] = NeededPaks.GetValueOrDefault(need) + 1;
                }
                return;
            }
            if (!_byMesh.TryGetValue(asset, out var p)) { Skip(asset.Length > 0 && asset != "None" ? ShortName(asset) : "an empty mesh actor"); return; }
            if (p.Kind == PrefabKind.Mesh)
            {   // a box at a building piece's default size becomes that piece (wall, floor, ...), else the 1 m block
                var size = Scale(a) * 100;
                p = Prefabs.All.FirstOrDefault(q => q.Kind == PrefabKind.Mesh && !q.Legacy && q.MeshOverride == null && q.MeshPath == p.MeshPath
                                                   && q.Material == "concrete" && (q.Size - size).Abs().Length() < 0.5f) ?? p;
                AddMesh(a, p);
            }
            else AddGame(a, p);
            return;
        }
        if (_byClass.TryGetValue(cls, out var gp)) { AddGame(a, gp); return; }
        Skip(cls.EndsWith("_C") ? cls[..^2] : cls);
    }

    // ---------------------------------------------------------------- transforms
    /// <summary>Unreal's FQuat -> FRotator (degrees), as Unreal computes it.</summary>
    public static (float Yaw, float Pitch, float Roll) Rotator(double x, double y, double z, double w)
    {
        const double R2D = 180 / Math.PI, Edge = 0.4999995;
        double sing = z * x - w * y;
        double yaw = Math.Atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)) * R2D;
        double pitch, roll;
        if (sing < -Edge) { pitch = -90; roll = Wrap(-yaw - 2 * Math.Atan2(x, w) * R2D); }
        else if (sing > Edge) { pitch = 90; roll = Wrap(yaw - 2 * Math.Atan2(x, w) * R2D); }
        else
        {
            pitch = Math.Asin(2 * sing) * R2D;
            roll = Math.Atan2(-2 * (w * x + y * z), 1 - 2 * (x * x + y * y)) * R2D;
        }
        static float Clean(double d) { double r = Math.Round(d, 3); return (float)(r == -180 ? 180 : r == 0 ? 0 : r); }
        return (Clean(yaw), Clean(pitch), Clean(roll));
    }
    static double Wrap(double d) { d %= 360; return d > 180 ? d - 360 : d <= -180 ? d + 360 : d; }

    static (double x, double y, double z, double w) QuatOf(JsonNode a)
    {
        var r = a?["Transform"]?["rotation"];
        if (r == null) return (0, 0, 0, 1);
        return (Num(r["x"]), Num(r["y"]), Num(r["z"]), Num(r["w"], 1));
    }

    static void Turn(PlacedObject o, (double x, double y, double z, double w) q, float extraYaw = 0)
    {
        if (extraYaw != 0)
        {   // the exporter turned the actor about its own up axis: q * Rz(-extraYaw) undoes it
            double h = -extraYaw * Math.PI / 360, bz = Math.Sin(h), bw = Math.Cos(h);
            q = (q.x * bw + q.y * bz, q.y * bw - q.x * bz, q.z * bw + q.w * bz, q.w * bw - q.z * bz);
        }
        (o.Yaw, o.Pitch, o.Roll) = Rotator(q.x, q.y, q.z, q.w);
    }

    static Vector3 Translation(JsonNode a) => Vec(a?["Transform"]?["translation"]);
    static Vector3 Scale(JsonNode a)
    {
        var s = Vec(a?["Transform"]?["scale3D"], Vector3.One);
        return new Vector3(Math.Abs(s.X), Math.Abs(s.Y), Math.Abs(s.Z));
    }

    /// <summary>What a model has when nothing special was set: not worth keeping.</summary>
    static readonly Dictionary<string, string> UsualComponent = new()
    {
        ["RenderInDepthPass"] = "true", ["RenderInMainPass"] = "true", ["CanCharacterStepUpOn"] = "\"ECB_Yes\"",
    };

    /// <summary>Remember what the scene says about this piece and the export (`mine`) would write differently: tags (a dam's
    /// BreachActor), collision, physics, a lamp's colour. An export used to replace them with the editor's own values, and
    /// an imported map lost its falling walls and got solid leaves. Materials stay out: they point into the scene's own list.</summary>
    static void KeepRest(PlacedObject o, JsonNode a, JsonObject mine)
    {
        if (mine == null) return;
        var kept = new JsonObject();
        if (!TagsOf(a).ToHashSet().SetEquals(TagsOf(mine))) kept["Tags"] = new JsonArray(TagsOf(a).Select(t => (JsonNode)t).ToArray());
        JsonObject Differ(JsonObject theirs, JsonObject ours, Func<string, bool> skip)
        {
            var res = new JsonObject();
            foreach (var (k, v) in theirs)
                if (v != null && !skip(k) && !Same(v, ours?[k])) res[k] = v.DeepClone();
            return res;
        }
        if (a["ComponentsTree"] is JsonObject ct && mine["ComponentsTree"] is JsonObject mct
            && Differ(ct, mct, k => k is "StaticMesh" or "Materials" || !mct.ContainsKey(k) && UsualComponent.TryGetValue(k, out var u) && ct[k]!.ToJsonString() == u) is { Count: > 0 } comp)
            kept["Component"] = comp;
        // what the scene leaves out stays out: the game then takes the piece's own default. Our template of a dirt blocker writes
        // "BlockAll": the box round a dam became solid and threw the bricks hidden in the wall out over it (user, 2026-12-25)
        if (mine["ComponentsTree"] is JsonObject { Count: > 0 } written)
        {
            var theirs = a["ComponentsTree"] as JsonObject;
            var left = written.Select(k => k.Key).Where(k => k is not ("StaticMesh" or "Materials") && theirs?.ContainsKey(k) != true).ToList();
            if (theirs == null) kept["NoComponent"] = true;
            else if (left.Count > 0) kept["Without"] = new JsonArray(left.Select(k => (JsonNode)k).ToArray());
        }
        var p = o.Prefab;
        if (a is JsonObject all && Differ(all, mine, k => k is "QuietComponent" or "Class" or "Transform" or "Tags" or "AttachedActors" or "ComponentsTree" or "Socket" or "Velocity"
                                                         || k == p.TextKey || p.Settings?.ContainsKey(k) == true) is { Count: > 0 } fields)
            kept["Fields"] = fields;
        // the pieces that hang on it (a hose crossing's far end): where they are, in the piece's own axes
        if (a["AttachedActors"] is JsonArray kids && mine["AttachedActors"] is JsonArray own && kids.Count == own.Count && kids.Count > 0
            && kids.Zip(own).All(k => ClassOf(k.First) == ClassOf(k.Second)) && kids.Zip(own).Any(k => Translation(k.First).DistanceTo(Translation(k.Second)) > 1))
        {
            var (ax, ay, az) = o.UnrealAxes();
            kept["Attached"] = new JsonArray(kids.Select(k => { var d = Translation(k) - o.Position; return (JsonNode)new JsonArray(d.Dot(ax), d.Dot(ay), d.Dot(az)); }).ToArray());
        }
        if (kept.Count > 0) o.Kept = kept;
    }

    /// <summary>The same value: numbers within a hair of each other (the editor's are floats), everything else as written.</summary>
    static bool Same(JsonNode a, JsonNode b)
    {
        if (a is JsonObject x && b is JsonObject y) return x.Count == y.Count && x.All(k => y.ContainsKey(k.Key) && Same(k.Value, y[k.Key]));
        if (a is JsonArray m && b is JsonArray n) return m.Count == n.Count && m.Zip(n).All(k => Same(k.First, k.Second));
        if (a is JsonValue && b is JsonValue && double.TryParse(a.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out double d)
            && double.TryParse(b.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out double e)) return Math.Abs(d - e) <= 1e-4 * Math.Max(1, Math.Abs(d));
        return JsonNode.DeepEquals(a, b);
    }

    void AddAt(JsonNode a, Prefab p, float lift, bool uprightOnly)
    {
        var o = PlacedObject.Create(p, Translation(a) + new Vector3(0, 0, lift));
        Turn(o, QuatOf(a));
        if (uprightOnly) { o.Pitch = 0; o.Roll = 0; }
        Objects.Add(o);
    }

    void AddMesh(JsonNode a, Prefab p)
    {
        var o = PlacedObject.Create(p, Translation(a));
        Turn(o, QuatOf(a));
        var s = Scale(a);
        o.Size = new Vector3(Math.Max(s.X * 100, 1), Math.Max(s.Y * 100, 1), Math.Max(s.Z * 100, 1));
        o.BlocksWater = !TagsOf(a).Contains("FluxHide");
        string mat = AssetOf(a["ComponentsTree"]?["Materials"]?[0]?["Material"]?.GetValue<string>());
        var known = Prefabs.Materials.FirstOrDefault(m => string.Equals(AssetOf(m.Path), mat, StringComparison.OrdinalIgnoreCase));
        if (known != null) o.Material = known.Id;
        else if (mat.Length > 0) _otherMaterials++;
        KeepRest(o, a, SceneExporter.MeshActor(o, ""));
        Objects.Add(o);
    }

    void AddGame(JsonNode a, Prefab p)
    {
        var o = PlacedObject.Create(p, Translation(a));
        Turn(o, QuatOf(a), p.GameYaw);
        var s = Scale(a);
        var s0 = _templateScale.TryGetValue(p.Id, out var ts) ? ts : Vector3.One;
        var unit = p.UnitSize ?? p.Size;
        float K(float v, float v0, float u) => v0 != 0 ? u * v / Math.Abs(v0) : u;
        o.Size = new Vector3(K(s.X, s0.X, unit.X), K(s.Y, s0.Y, unit.Y), K(s.Z, s0.Z, unit.Z));
        if (p.Settings != null)
            foreach (var key in p.Settings.Keys.ToList())
            {
                JsonNode v = key switch { "VelocityX" => a["Velocity"]?["x"], "VelocityY" => a["Velocity"]?["y"], _ => a[key] };
                if (v != null && key is not ("MudLift" or "Cover")) (o.Settings ??= new())[key] = Num(v, p.Settings[key]);
            }
        if (p.TextKey != null && a[p.TextKey] is JsonNode txt) o.Text = txt.GetValue<string>();
        // the exporter's placement rules, undone (SceneExporter.GameActor)
        var at = o.Position;
        if (p.Template is "clogged_drain" or "mud_drain_2") at.Z += o.HalfHeightUu() - (float)SceneExporter.MudLiftOf(o);
        if (p.Id == "storm_drain_dirt") at.Z += o.HalfHeightUu();
        if (p.Template == "grate") at.Z -= SceneExporter.CoverClearance;
        if (p.Shape == PrefabShape.Zone) { o.Position = at; at -= o.TurnedOffset(); }
        o.Position = at;
        if (!_ours && p.Template is "clogged_drain" or "mud_drain_2" or "dig_spot" && p.Id != "dig_spot") (o.Settings ??= new())["Cover"] = 0;   // the scene has its own grate, or none
        KeepRest(o, a, SceneExporter.GameActor(o, ""));
        Objects.Add(o);
    }

    void ReadGoal(JsonNode a, string name)
    {
        if (name == "Editor_WaterArea" || a["Location"]?.GetValue<string>() == "Editor water pit") return;   // the exporter's hidden pit
        var p = Prefabs.Get("goal_area");
        var s = Scale(a);
        var half = Vec(a["AreaSize"], new Vector3(300, 300, 100));
        var o = PlacedObject.Create(p, Vector3.Zero);
        Turn(o, QuatOf(a));
        o.Size = new Vector3(Math.Abs(half.X) * 2 * s.X, Math.Abs(half.Y) * 2 * s.Y, Math.Abs(half.Z) * 2 * s.Z);
        var (ax, ay, az) = o.UnrealAxes();
        var off = Vec(a["AreaLocation"]) * s;
        var centre = Translation(a) + ax * off.X + ay * off.Y + az * off.Z;
        // the exporter lifts the box Raise (30 cm) over the goal; a goal from the game's editor sits where it was drawn
        bool ours = name.StartsWith("Editor_Goal_", StringComparison.Ordinal);
        double raise = ours ? 30 : 0;
        o.Settings = new() { ["TargetHeight"] = Num(a["TargetHeight"], 5), ["Raise"] = raise };
        o.Position = centre - az * (float)(o.Size.Z / 2 + raise);
        string loc = a["Location"]?.GetValue<string>() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(loc, @"^Goal \d+$")) o.Text = loc;
        // where the author measures the water and the start level they set: the export worked these out anew, which moved the
        // measuring points of other makers' goals (an own export has the editor's values already)
        if (!ours && a["ScanSize"] is JsonObject && a["ScanLocation"] is JsonObject)
        {
            static JsonObject V(double x, double y, double z) => new() { ["x"] = x, ["y"] = y, ["z"] = z };
            var ss = a["ScanSize"]; var sl = a["ScanLocation"];
            o.Kept = new JsonObject
            {
                ["Size"] = V(o.Size.X, o.Size.Y, o.Size.Z),
                ["ScanSize"] = V(Num(ss["x"]) * s.X, Num(ss["y"]) * s.Y, Num(ss["z"], 1)),
                ["ScanLocation"] = V(Num(sl["x"]) * s.X - off.X, Num(sl["y"]) * s.Y - off.Y, Num(sl["z"]) * s.Z - off.Z),
                ["MaxHeight"] = Num(a["MaxHeight"]), ["Water"] = 0.0,   // (filled in once the water is read)
            };
        }
        Objects.Add(o);
    }

    // ---------------------------------------------------------------- pak models
    /// <summary>A mesh outside the game's own content (/Game, /Engine): a model from a mounted pak.</summary>
    static bool IsPakAsset(string asset) => asset.Length > 0 && asset != "None" && !asset.StartsWith("/Game/", StringComparison.Ordinal)
                                            && !asset.StartsWith("/Engine/", StringComparison.Ordinal) && !asset.StartsWith("/Script/", StringComparison.Ordinal);

    Dictionary<string, (Paks.PakInfo Pak, Paks.PakModel Model)> _pakModels;
    (Paks.PakInfo Pak, Paks.PakModel Model) PakModelFor(string asset)
    {
        if (_pakModels == null)
        {
            _pakModels = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pak in Paks.PakLibrary.Paks)
                foreach (var m in pak.Models)
                    _pakModels.TryAdd(m.Asset, (pak, m));
        }
        return _pakModels.TryGetValue(asset, out var r) ? r : default;
    }

    void AddPak(JsonNode a, (Paks.PakInfo Pak, Paks.PakModel Model) m)
    {
        if (AddPakAt(m, Translation(a), QuatOf(a), Scale(a)) is not { } o) return;
        o.BlocksWater = !TagsOf(a).Contains("FluxHide");   // many maps stand on a pak model: the water's ground
        KeepRest(o, a, SceneExporter.OwnMeshActor(o, "", ""));
    }

    PlacedObject AddPakAt((Paks.PakInfo Pak, Paks.PakModel Model) m, Vector3 at, (double x, double y, double z, double w) q, Vector3 scale)
    {
        var p = Prefabs.Get(Paks.PakLibrary.IdOf(m.Pak, m.Model));
        if (p == null) { Skip($"{ShortName(m.Model.Asset)} (pak model)"); return null; }
        var o = PlacedObject.Create(p, at);
        Turn(o, q);
        o.Size = new Vector3(p.Size.X * scale.X, p.Size.Y * scale.Y, p.Size.Z * scale.Z);
        Objects.Add(o);
        return o;
    }

    /// <summary>The scene loads a level from a pak as its world: its placed models and foliage become pak objects (the pak
    /// must be in the library), its lights are listed as left out.</summary>
    void ReadPakLevel()
    {
        string plugin = CustomLevel.TrimStart('/').Split('/')[0];
        var pak = Paks.PakLibrary.ByPlugin(plugin);
        if (pak == null || !pak.Ok || pak.Missing)
        {
            string file = MountedPaks.FirstOrDefault() ?? plugin + ".pak";
            NeededPaks[plugin] = 0;
            Notes.Add($"The scene is built in the level {CustomLevel} from {file}. Add {file} under Paks and import again to get its models.");
            return;
        }
        using var pakFile = Paks.PakFile.Open(pak.Path);
        var content = new Paks.PakContent(pakFile, pak.Plugin);
        var level = Paks.PakLevel.Read(content, CustomLevel);
        if (level == null) { Notes.Add($"{pak.FileName} has no level {CustomLevel}: its models are not imported."); return; }
        var own = level.Placements.Where(x => !x.Foliage).ToList();
        var foliage = level.Placements.Where(x => x.Foliage).ToList();
        foreach (var x in foliage.Where(x => PakModelFor(x.Mesh).Model == null)) Skip($"{ShortName(x.Mesh)} (not among the pak's models)");
        foliage.RemoveAll(x => PakModelFor(x.Mesh).Model == null);   // (they take no room from the others)
        int room = Math.Max(0, LevelBudget - own.Count), placed = 0, missing = 0, foliageLeft = 0;
        if (foliage.Count > room)
        {   // the biggest copies first: trees and bushes stay, grass goes
            double Big(Paks.LevelPlacement x) =>
                PakModelFor(x.Mesh).Model is { } m ? (m.Max - m.Min).Length() * Math.Max(Math.Abs(x.Sx), Math.Max(Math.Abs(x.Sy), Math.Abs(x.Sz))) : 0;
            foliageLeft = foliage.Count - room;
            foliage = foliage.OrderByDescending(Big).Take(room).ToList();
        }
        foreach (var x in own.Concat(foliage))
        {
            var m = PakModelFor(x.Mesh);
            if (m.Model == null) { missing++; Skip($"{ShortName(x.Mesh)} (not among the pak's models)"); continue; }
            var at = _customAt + new Vector3((float)x.X, (float)x.Y, (float)x.Z);
            if (AddPakAt(m, at, x.Quat, new Vector3((float)Math.Abs(x.Sx), (float)Math.Abs(x.Sy), (float)Math.Abs(x.Sz))) != null) placed++;
        }
        foreach (var (cls, n) in level.Other) Skipped[$"{cls} (in the level)"] = n;
        Notes.Add($"The scene is built in the level {CustomLevel} from {pak.FileName}: {placed} of its models are placed " +
                  $"({own.Count} models, {foliage.Count} foliage copies)." +
                  (foliageLeft > 0 ? $" {foliageLeft} smaller foliage copies (grass, ...) are left out, to keep the editor fast." : "") +
                  (level.Unreadable > 0 ? $" {level.Unreadable} parts could not be read." : ""));
    }

    // ---------------------------------------------------------------- dirt
    void ReadDirt(Func<double, double, double?> landscape)
    {
        string path = File("_voxel.sav");
        if (!System.IO.File.Exists(path)) { Notes.Add("No dirt file (_voxel.sav) beside the scene."); return; }
        var runs = new VoxelReader(path).Runs();
        var tops = runs.Select(r => r == null ? double.NaN : r[0].Top).ToArray();
        const int H = GameUnits.HalfVoxels, S = 2 * H;
        // superflat: the columns far from the build area (no dirt there) lie at the base floor, not at the default surface
        int deep = 0, flat = 0;
        for (int i = 0; i < S; i += 8)
        {
            double t = tops[i * S + 4];   // a column near the edge of every 8th row
            if (double.IsNaN(t)) continue;
            if (t - Lift < GameUnits.DefaultSurface - 2) deep++; else flat++;
        }
        Superflat = deep > flat;
        double Ground(int vx, int vy)
        {
            double x = (vx + 0.5) * GameUnits.Voxel, y = (vy + 0.5) * GameUnits.Voxel;
            double g = Superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ;
            if (landscape?.Invoke(x, y) is double h) g = Superflat ? h : Math.Max(g, h);
            return g;
        }
        // every solid stretch over the ground: its top and underside over it (NaN: down to the ground)
        var dirt = new List<(float Raise, float Under)>[S * S];
        int holes = 0;
        for (int vy = -H; vy < H; vy++)
        for (int vx = -H; vx < H; vx++)
        {
            if (vx < DirtAreas.WaterMinVoxel || vx > DirtAreas.WaterMaxVoxel || vy < DirtAreas.WaterMinVoxel || vy > DirtAreas.WaterMaxVoxel) continue;
            int i = (vy + H) * S + vx + H;
            if (runs[i] == null) continue;
            double ground = Ground(vx, vy); float Over(double voxel, bool air = false) => (float)(GameUnits.VoxelToWorldZ(voxel - (air ? 0 : Lift)) - ground);   // (a heap in the air is written without the lift)
            if (Over(runs[i][^1].Top) < -DirtStepUu && !Superflat && double.IsNaN(runs[i][^1].Bottom)) holes++;
            foreach (var (top, bottom) in runs[i])
            {
                bool air = !double.IsNaN(bottom); float r = Over(top, air), u = air ? Over(bottom, true) : float.NaN;
                if (r >= DirtStepUu / 2) (dirt[i] ??= new()).Add((r, u > 5 ? u : float.NaN));
            }
        }
        _tops = tops;
        // one piece per hill, with the height of each of its columns (it was thousands of boxes with rounded heights)
        var hills = Hills(dirt, S, H);
        Areas.AddRange(Biggest(hills, DirtBudget, d => (long)(d.X1 - d.X0 + 1) * (d.Y1 - d.Y0 + 1)));
        if (hills.Count > DirtBudget) Notes.Add($"The dirt is in very many pieces: only the {DirtBudget} biggest of {hills.Count} are imported.");
        if (holes > 0) Notes.Add($"{holes} dirt columns were dug below the ground: the editor cannot lower the ground, they are flat.");
    }

    /// <summary>The dirt as connected pieces: stretches side by side that touch. One piece has one stretch per column (another one over
    /// or under it is a piece of its own).</summary>
    static List<DirtAreas.Area> Hills(List<(float Raise, float Under)>[] dirt, int S, int H)
    {
        var areas = new List<DirtAreas.Area>(); var used = new HashSet<(int, int)>(); var todo = new Stack<(int I, int K)>();
        for (int i0 = 0; i0 < S * S; i0++)
        for (int k0 = 0; k0 < (dirt[i0]?.Count ?? 0); k0++)
        {
            if (!used.Add((i0, k0))) continue;
            var cells = new Dictionary<int, (float Raise, float Under)> { [i0] = dirt[i0][k0] }; int x0 = S, x1 = 0, y0 = S, y1 = 0;
            todo.Push((i0, k0));
            while (todo.Count > 0)
            {
                var (i, k) = todo.Pop(); int x = i % S, y = i / S; var me = dirt[i][k];
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                void Next(int j)
                {
                    if (dirt[j] == null || cells.ContainsKey(j)) return;
                    for (int q = 0; q < dirt[j].Count; q++)
                    {
                        var it = dirt[j][q];
                        if (it.Raise < me.Under || me.Raise < it.Under || !used.Add((j, q))) continue;   // (NaN: never above or below)
                        cells[j] = it; todo.Push((j, q)); return;
                    }
                }
                if (x > 0) Next(i - 1); if (x < S - 1) Next(i + 1); if (y > 0) Next(i - S); if (y < S - 1) Next(i + S);
            }
            int w = x1 - x0 + 1, h = y1 - y0 + 1; var map = new float[w * h]; var under = new float[w * h]; Array.Fill(map, float.NaN); Array.Fill(under, float.NaN);
            foreach (var (i, c) in cells) { int at = (i / S - y0) * w + i % S - x0; map[at] = Mathf.Round(c.Raise); under[at] = Mathf.Round(c.Under); }
            var hill = new HillMap(w, h, map, under); float low = cells.Values.Min(c => c.Raise);
            // a level block stays a plain area; one in the air counts from the ground, not from other dirt under it
            areas.Add(new DirtAreas.Area(x0 - H, y0 - H, x1 - H, y1 - H, hill.Max, Solid: hill.Floats, Map: !hill.Floats && cells.Count == w * h && hill.Max - low < 1.5f ? null : hill));
        }
        return areas;
    }

    /// <summary>The `budget` biggest pieces (by cells), when there are more.</summary>
    static List<T> Biggest<T>(List<T> all, int budget, Func<T, long> cells) =>
        all.Count <= budget ? all : all.OrderByDescending(cells).Take(budget).ToList();

    // ---------------------------------------------------------------- water
    void ReadWater(bool skipPit)
    {
        string hp = File("_Height.exr"), vp = File("_Velocity.exr");
        if (!System.IO.File.Exists(hp) || !System.IO.File.Exists(vp)) { Notes.Add("No water files (_Height.exr, _Velocity.exr) beside the scene."); return; }
        var h = ExrReader.Read(hp, out int w, out int hh);
        var v = ExrReader.Read(vp, out int w2, out int h2);
        if (w != w2 || hh != h2 || !h.TryGetValue("R", out var height) || !v.TryGetValue("B", out var depth))
            throw new InvalidDataException("unexpected picture layout");
        // standing water: Height = surface (capture units) + 9 where Velocity.B (depth) > 0
        int n = w * hh;
        if (!depth.Any(d => d > 0.5f) && System.IO.File.Exists(File("_Ground.exr")))
        {   // maps made with other tools leave the depth picture empty (5 of 22 Workshop maps): the water is only what the
            // height picture has over the ground picture (in the maps with both, Height - ground = depth + 9 everywhere)
            var gr = ExrReader.Read(File("_Ground.exr"), out int w3, out int h3);
            if (w3 == w && h3 == hh && gr.TryGetValue("R", out var ground))
            {
                depth = new float[n];
                for (int i = 0; i < n; i++) depth[i] = Math.Max(0, height[i] - (float)(GameUnits.GroundBase - ground[i]) - 9);
            }
        }
        var surface = new double[n];   // world uu; NaN = dry
        var dryTop = new float[n];     // the ground of a dry pixel (world uu)
        int minCell = WaterLayer.MinCell + 512, maxCell = WaterLayer.MaxCell + 512;
        int p0 = (int)GameUnits.WorldToPixel(-246 * GameUnits.Voxel) - 1, p1 = (int)GameUnits.WorldToPixel(-237 * GameUnits.Voxel) + 1;
        for (int i = 0; i < n; i++)
        {
            int px = i % w, py = i / w;
            bool wet = depth[i] > 0.5f && px >= minCell && px <= maxCell && py >= minCell && py <= maxCell;
            if (skipPit && px >= p0 && px <= p1 && py >= p0 && py <= p1) wet = false;   // the exporter's never-met goal pit
            surface[i] = wet ? height[i] - 9 - 1741.0 : double.NaN;
            dryTop[i] = height[i] - 1741f;
        }
        if (!_ours)
        {
            double off = PictureOffset(surface, height, depth, w);
            for (int i = 0; i < n; i++) { surface[i] -= off; dryTop[i] -= (float)off; }
        }
        // water that is still moving (a slope, a stream) has a surface per pixel: round it until it fits the budget
        foreach (double stepUu in new[] { WaterStepUu, 10, 20, 40, 80 })
        {
            var bodies = WaterRectangles(surface, dryTop, w, hh, stepUu);
            if (bodies.Count <= WaterBudget || stepUu >= 80)
            {
                Water.AddRange(Biggest(bodies, WaterBudget, b => (long)(b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1)));
                if (stepUu > WaterStepUu) Notes.Add($"The water surface varies a lot (moving water): it is evened out in {stepUu / 100:0.##} m steps.");
                if (bodies.Count > WaterBudget) Notes.Add($"The water is too uneven for the editor: only its {WaterBudget} biggest of {bodies.Count} rectangles are imported.");
                return;
            }
        }
    }

    /// <summary>How far the game's pictures lie over the real ground (uu): its ground picture is 12 to 15 cm higher than the
    /// models it shows (measured on six Workshop maps), so water at the pictures' height was that much too deep. The depth is
    /// what counts in the game: measured under the water of this scene, over the ground the export will write. Also notes
    /// water the level cannot hold as it was.</summary>
    double PictureOffset(double[] surface, float[] height, float[] depth, int w)
    {
        const double Usual = 12, MaxOff = 15;
        double[] ground;
        var dirt = new DirtAreas { Superflat = Superflat };
        try
        {
            dirt.Areas.AddRange(Areas);
            ground = new SceneExporter { Level = BaseWorld, Superflat = Superflat, Dirt = dirt, Objects = Objects }.WaterPixels().Ground;
        }
        finally { dirt.Free(); }
        var land = LandscapeFor?.Invoke(BaseWorld);
        var off = new List<double>(); int under = 0, bare = 0, wet = 0;
        for (int i = 0; i < surface.Length; i++)
        {
            if (double.IsNaN(surface[i])) continue;
            wet++;
            double g = ground[i], shown = height[i] - 9 - depth[i] - 1741.0;   // the scene's ground under this water
            if (land?.Invoke(GameUnits.PixelToWorld(i % w), GameUnits.PixelToWorld(i / w)) is double h) g = Math.Max(g, h);
            if (Math.Abs(shown - g) < 30) off.Add(shown - g);
            else if (g >= surface[i]) under++;
            else if (shown - g > 50) bare++;
        }
        double M2(int cells) => cells * WaterLayer.CellUu * WaterLayer.CellUu / 10000;
        if (under > wet / 50) Notes.Add($"{M2(under):0} of {M2(wet):0} m² of water stood below the level's ground (in a dug pit, or under a model): the editor cannot lower the ground, this water is missing.");
        if (bare > wet / 50) Notes.Add($"{M2(bare):0} of {M2(wet):0} m² of water stood on something that is not in the level (a left-out model, or a pak that is not under Paks): the water there now reaches down to the bare ground.");
        if (off.Count < 100) return Usual;
        off.Sort();
        return Math.Clamp(off[off.Count / 2], -MaxOff, MaxOff);   // (on dirt it can be below zero: the export writes dirt DirtLift higher)
    }

    /// <summary>Water rectangles, greedy like the dirt: a rectangle takes wet pixels whose surfaces stay within `tolUu` of
    /// each other (its surface: the middle, in whole uu) and dry pixels whose ground lies above them (they stay dry in it),
    /// which joins water split by walls and islands. Rectangles do not overlap (overlaps over dry ground made the editor
    /// test each of those cells once per rectangle, against every dirt area: a big imported map filled the memory).</summary>
    internal static List<WaterLayer.Body> WaterRectangles(double[] surface, float[] dryTop, int w, int hh, double tolUu)
    {
        var used = new bool[surface.Length];
        var bodies = new List<WaterLayer.Body>();
        var groups = new Dictionary<long, int>();
        bool Wet(int i) => !double.IsNaN(surface[i]);
        // can pixel i join a rectangle whose surfaces span lo..hi? (returns the new span)
        bool Fits(int i, ref double lo, ref double hi)
        {
            if (used[i]) return false;
            if (!Wet(i)) return dryTop[i] >= hi;
            double l = Math.Min(lo, surface[i]), h = Math.Max(hi, surface[i]);
            if (h - l > tolUu) return false;
            lo = l; hi = h;
            return true;
        }
        for (int y = 0; y < hh; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            if (!Wet(i) || used[i]) continue;
            double lo = surface[i], hi = surface[i];
            int x1 = x;
            while (x1 + 1 < w && Fits(y * w + x1 + 1, ref lo, ref hi)) x1++;
            int y1 = y;
            while (y1 + 1 < hh)
            {
                double rl = lo, rh = hi; bool ok = true;
                for (int q = x; q <= x1 && ok; q++) ok = Fits((y1 + 1) * w + q, ref rl, ref rh);
                if (!ok) break;
                y1++; lo = rl; hi = rh;
            }
            // whole dry columns and rows at the far sides are the walls: left out (UX round 6: an own pool came back 30 cm longer there)
            bool Dry(int xa, int ya, int xb, int yb) { for (int yy = ya; yy <= yb; yy++) for (int xx = xa; xx <= xb; xx++) if (Wet(yy * w + xx)) return false; return true; }
            while (x1 > x && Dry(x1, y, x1, y1)) x1--;
            while (y1 > y && Dry(x, y1, x1, y1)) y1--;
            for (int yy = y; yy <= y1; yy++)
            for (int xx = x; xx <= x1; xx++) used[yy * w + xx] = true;   // no overlaps: the editor works per covered cell
            double level = Math.Round((lo + hi) / 2);
            long key = (long)Math.Round(level / Math.Max(tolUu, 1));
            if (!groups.TryGetValue(key, out int g)) groups[key] = g = groups.Count + 1;   // one piece of water per surface height
            bodies.Add(new WaterLayer.Body(x - 512, y - 512, x1 - 512, y1 - 512, level, Group: g));
        }
        return bodies;
    }

    // ---------------------------------------------------------------- result
    /// <summary>A new project in projectsDir with everything read. Paks the scene mounts are not copied.</summary>
    public LevelProject CreateProject(string projectsDir)
    {
        var p = LevelProject.Create(projectsDir, Title, $"Imported from the DrainSim scene \"{Name}\".", BaseWorld, Weather);
        p.Superflat = Superflat;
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
