using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The scene's actors back into placed pieces.</summary>
public partial class SceneImporter
{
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
}
