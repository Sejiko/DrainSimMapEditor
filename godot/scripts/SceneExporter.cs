using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Writes a playable DrainSim scene: the selected base world, the default dirt slab, the marked dirt areas,
/// and the minimum the game needs to load a level. Files: &lt;name&gt;.json, _voxel.sav, _Ground/_Height/_Velocity.exr,
/// _Thumbnail.jpg (see docs/handoff.md, "Scene format").
/// </summary>
public class SceneExporter
{
    // A level without a measuring area over water hangs on "Loading Meshes..." (found 2026-12-09). The scene gets a small
    // water pit in the far corner with a measuring area whose goal can never be met (TargetHeight below zero depth).
    const int PitX0 = -246, PitX1 = -238, PitY0 = -246, PitY1 = -238;
    const double PitFloor = -4.0, PitDepth = 90.0, ScanUu = 151.7;
    static readonly string[] Keep = { "EditorStreamLevelLoader", "PlayerStart", "WeatherProxy", "LevelController", "VehicleLoader", "PostProcessVolume" };

    public int Level;
    /// <summary>Weather preset (Weathers.All) for BP_WeatherProxy.</summary>
    public int Weather;
    /// <summary>No default dirt layer: the game's base floor is the ground.</summary>
    public bool Superflat;
    public DirtAreas Dirt;
    /// <summary>Placed objects: meshes become StaticMeshActors; a placed player start / truck spawn replaces the automatic one.</summary>
    public System.Collections.Generic.List<Objects.PlacedObject> Objects = new();
    /// <summary>Standing water (may be null).</summary>
    public WaterLayer Water;
    /// <summary>Real goals placed by the user replace the hidden never-met pit.</summary>
    bool UsePit => !Objects.Any(o => o.Prefab?.Kind == DrainSimMapEditor.Objects.PrefabKind.Goal);
    public Image Thumbnail;

    public string Export(string dir, string name)
    {
        Directory.CreateDirectory(dir);
        string prefix = Path.Combine(dir, name);
        int columns = WriteVoxels(prefix + "_voxel.sav");
        WriteImages(prefix);
        WriteJson(prefix + ".json");
        if (Thumbnail != null)
        {
            var t = (Image)Thumbnail.Duplicate();
            t.Resize(1920, 1080, Image.Interpolation.Bilinear);
            t.SaveJpg(prefix + "_Thumbnail.jpg", 0.9f);
        }
        return $"{name}: {Dirt.Areas.Count} dirt areas, {Dirt.Spheres.Count} spheres ({columns} columns), base world {Level}";
    }

    int WriteVoxels(string path)
    {
        var v = new VoxelWriter(Superflat);
        // pit: a lowered column (a depression, like the prototype's basins)
        if (UsePit)
            for (int x = PitX0; x <= PitX1; x++)
            for (int y = PitY0; y <= PitY1; y++)
                v.SetColumn(x, y, PitFloor + GameUnits.DefaultSurface);

        // dirt: a real distance field (ground, areas and spheres combined), so digging behaves like the game's own dirt.
        // Columns near any shape are written; values saturate 4 voxels from a surface, so a margin of 6 is enough.
        const int M = 6;
        var cols = new System.Collections.Generic.Dictionary<(int, int), (int zlo, int zhi)>();
        void Touch(int x0, int x1, int y0, int y1, int zhi)
        {
            for (int x = Math.Max(x0 - M, -256); x <= Math.Min(x1 + M, 255); x++)
            for (int y = Math.Max(y0 - M, -256); y <= Math.Min(y1 + M, 255); y++)
                cols[(x, y)] = cols.TryGetValue((x, y), out var o) ? (-16, Math.Max(o.zhi, zhi)) : (-16, zhi);
        }
        for (int i = 0; i < Dirt.Areas.Count; i++)
        {
            var a = Dirt.Areas[i];
            double maxTop = double.MinValue;
            for (int x = a.X0; x <= a.X1; x += Math.Max(1, (a.X1 - a.X0) / 32))
            for (int y = a.Y0; y <= a.Y1; y += Math.Max(1, (a.Y1 - a.Y0) / 32))
                maxTop = Math.Max(maxTop, GameUnits.WorldZToVoxel(Dirt.TopUu(i, x, y)));
            maxTop = Math.Max(maxTop, GameUnits.WorldZToVoxel(Dirt.TopUu(i, a.X1, a.Y1)));
            Touch(a.X0, a.X1, a.Y0, a.Y1, (int)Math.Ceiling(maxTop) + M);
        }
        foreach (var sp in Dirt.Spheres)
            Touch((int)Math.Floor(sp.X - sp.R), (int)Math.Ceiling(sp.X + sp.R), (int)Math.Floor(sp.Y - sp.R), (int)Math.Ceiling(sp.Y + sp.R),
                  (int)Math.Ceiling(sp.Z + sp.R) + M);

        foreach (var ((x, y), (zlo, zhi)) in cols)
        {
            if (UsePit && x >= PitX0 - M && x <= PitX1 + M && y >= PitY0 - M && y <= PitY1 + M) continue;   // keep the pit as it is
            int top = Math.Min(Math.Max(zhi, 15), 255);
            for (int z = zlo; z <= top; z++)
            {
                double d = Superflat ? 1000 : z - GameUnits.DefaultSurface;    // default ground (none on superflat levels)
                for (int i = 0; i < Dirt.Areas.Count; i++) if (!Dirt.Areas[i].Column) d = Math.Min(d, Dirt.AreaDistance(i, x, y, z));
                foreach (var sp in Dirt.Spheres) d = Math.Min(d, DirtAreas.SphereDistance(sp, x, y, z));
                v.SetDistance(x, y, z, d);
            }
        }
        // column dirt: plain columns (no side gradient), so one dig removes a whole column (quick-to-clear walls)
        for (int i = 0; i < Dirt.Areas.Count; i++)
        {
            var a = Dirt.Areas[i];
            if (!a.Column) continue;
            for (int x = a.X0; x <= a.X1; x++)
            for (int y = a.Y0; y <= a.Y1; y++)
                v.SetColumn(x, y, GameUnits.WorldZToVoxel(Dirt.SurfaceUu(x, y)));
        }
        v.Write(path, Godot.FileAccess.GetFileAsBytes("res://templates/voxel_template.sav"));
        return cols.Count;
    }

    /// <summary>Water-sim state: dry everywhere (Height = ground), standing water in the pit (Pools 2 format).</summary>
    void WriteImages(string prefix)
    {
        int s = GameUnits.CaptureSize, n = s * s;
        var ground = new float[n]; var height = new float[n];
        var vr = new float[n]; var vg = new float[n]; var vb = new float[n]; var zero = new float[n];
        double flat = GameUnits.Capture(Superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ);
        double floor = GameUnits.Capture(GameUnits.VoxelToWorldZ(PitFloor + GameUnits.DefaultSurface));
        double pa0 = GameUnits.WorldToPixel(PitX0 * GameUnits.Voxel), pa1 = GameUnits.WorldToPixel(PitY0 * GameUnits.Voxel);
        double pb0 = GameUnits.WorldToPixel(PitX1 * GameUnits.Voxel), pb1 = GameUnits.WorldToPixel(PitY1 * GameUnits.Voxel);

        // dirt tops per pixel (pixels are 15.36 uu, voxels 30 uu)
        var top = new double[n];
        Array.Fill(top, flat);
        foreach (var a in Dirt.Areas)
        {
            int px0 = (int)Math.Ceiling(GameUnits.WorldToPixel(a.X0 * GameUnits.Voxel));
            int px1 = (int)Math.Floor(GameUnits.WorldToPixel((a.X1 + 1) * GameUnits.Voxel));
            int py0 = (int)Math.Ceiling(GameUnits.WorldToPixel(a.Y0 * GameUnits.Voxel));
            int py1 = (int)Math.Floor(GameUnits.WorldToPixel((a.Y1 + 1) * GameUnits.Voxel));
            for (int py = Math.Max(py0, 0); py <= Math.Min(py1, s - 1); py++)
            for (int px = Math.Max(px0, 0); px <= Math.Min(px1, s - 1); px++)
            {
                int vx = (int)Math.Floor(GameUnits.PixelToWorld(px) / GameUnits.Voxel);
                int vy = (int)Math.Floor(GameUnits.PixelToWorld(py) / GameUnits.Voxel);
                vx = Math.Clamp(vx, a.X0, a.X1); vy = Math.Clamp(vy, a.Y0, a.Y1);
                top[py * s + px] = Math.Max(top[py * s + px], GameUnits.Capture(Dirt.SurfaceUu(vx, vy)));
            }
        }
        foreach (var sp in Dirt.Spheres)
        {
            int px0 = (int)Math.Floor(GameUnits.WorldToPixel((sp.X - sp.R) * GameUnits.Voxel));
            int px1 = (int)Math.Ceiling(GameUnits.WorldToPixel((sp.X + sp.R) * GameUnits.Voxel));
            int py0 = (int)Math.Floor(GameUnits.WorldToPixel((sp.Y - sp.R) * GameUnits.Voxel));
            int py1 = (int)Math.Ceiling(GameUnits.WorldToPixel((sp.Y + sp.R) * GameUnits.Voxel));
            for (int py = Math.Max(py0, 0); py <= Math.Min(py1, s - 1); py++)
            for (int px = Math.Max(px0, 0); px <= Math.Min(px1, s - 1); px++)
            {
                double hx = GameUnits.PixelToWorld(px) / GameUnits.Voxel - sp.X, hy = GameUnits.PixelToWorld(py) / GameUnits.Voxel - sp.Y;
                double h2 = sp.R * sp.R - hx * hx - hy * hy;
                if (h2 <= 0) continue;
                double tz = GameUnits.VoxelToWorldZ(sp.Z + Math.Sqrt(h2));
                top[py * s + px] = Math.Max(top[py * s + px], GameUnits.Capture(tz));
            }
        }

        for (int py = 0; py < s; py++)
        for (int px = 0; px < s; px++)
        {
            int i = py * s + px;
            bool wet = UsePit && px >= pa0 + 1 && px <= pb0 - 1 && py >= pa1 + 1 && py <= pb1 - 1;
            double g = wet ? floor : top[i];
            double depth = wet ? PitDepth : 0;
            if (!wet && Water != null && Water.Bodies.Count > 0)   // standing water (format confirmed in game: Height = ground + depth + 9, Velocity.B = depth)
            {
                int vx = (int)Math.Floor(GameUnits.PixelToWorld(px) / GameUnits.Voxel), vy = (int)Math.Floor(GameUnits.PixelToWorld(py) / GameUnits.Voxel);
                depth = Water.DepthAt(vx, vy);
            }
            ground[i] = (float)(GameUnits.GroundBase - g);
            height[i] = (float)(depth > 0 ? g + depth + 9 : g);
            vr[i] = 0.5f; vg[i] = 0.5f; vb[i] = (float)Math.Max(depth, 0);
        }
        ExrWriter.Write(prefix + "_Ground.exr", ground, ground, ground, zero);
        ExrWriter.Write(prefix + "_Height.exr", height, height, height, zero);
        ExrWriter.Write(prefix + "_Velocity.exr", vr, vg, vb, zero);
    }

    void WriteJson(string path)
    {
        var data = JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://templates/base_scene.json"))!.AsObject();
        var actors = data["Actors"]!.AsArray();
        JsonNode measureTemplate = actors.First(a => Class(a).Contains("MeasureVolume")).DeepClone();
        var kept = actors.Where(a => Keep.Any(k => Class(a).Contains(k))).Select(a => a.DeepClone()).ToList();
        actors.Clear();
        foreach (var a in kept) actors.Add(a);

        var loader = actors.First(a => Tags(a).Contains("EditorStreamLevelLoader"));
        loader["Level"] = Level; loader["Background"] = 0; loader["CustomLevel"] = "";
        loader["CustomLocation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0 };
        var weather = actors.First(a => Class(a).Contains("WeatherProxy"));
        var w = Weathers.Get(Weather);
        weather["WeatherPreset"] = w.Preset;
        weather["RainParticles"] = w.Rain; weather["ThunderLightning"] = w.Thunder; weather["WindIntensity"] = w.Wind;

        // player start: where the user placed it, else on the first dirt area, else at the world centre
        var ps = actors.First(a => Class(a).Contains("PlayerStart"));
        var placedStart = Objects.FirstOrDefault(o => o.Prefab?.Kind == DrainSimMapEditor.Objects.PrefabKind.PlayerStart);
        double sx = 0, sy = 0;
        if (placedStart != null) { sx = placedStart.Position.X; sy = placedStart.Position.Y; }
        else if (Dirt.Areas.Count > 0)
        {
            var a = Dirt.Areas[0];
            sx = (a.X0 + a.X1 + 1) / 2.0 * GameUnits.Voxel; sy = (a.Y0 + a.Y1 + 1) / 2.0 * GameUnits.Voxel;
        }
        int cvx = (int)Math.Floor(sx / GameUnits.Voxel), cvy = (int)Math.Floor(sy / GameUnits.Voxel);
        double groundTop = placedStart?.Position.Z ?? Dirt.SurfaceUu(cvx, cvy);   // placed feet, or the ground / (stacked) dirt top
        // The player spawns before the voxel terrain is built: on bare voxels it falls into the dirt and stands inside it
        // (found 2026-12-09). A small mesh pad at the dirt top exists at once and holds the player.
        double padTop = groundTop + 5;
        actors.Add(Cube("Editor_SpawnPad", sx, sy, padTop - SpawnPadThick / 2, SpawnPadSize, SpawnPadSize, SpawnPadThick,
                        "/Game/TownShops/Materials/Tileable/SideWalk/MI_ConcreteStreet.MI_ConcreteStreet"));
        ps["Transform"]!["translation"] = Vec(sx, sy, padTop + 95);

        // vehicle spawn: next to the player start on free ground (the template's fixed spot can end up inside dirt, and its
        // fixed height left the truck in the air), 20 uu above the ground like on the prototype's concrete slab
        var vl = actors.FirstOrDefault(a => Class(a).Contains("VehicleLoader"));
        var placedTruck = Objects.FirstOrDefault(o => o.Prefab?.Kind == DrainSimMapEditor.Objects.PrefabKind.TruckSpawn);
        if (vl != null && placedTruck != null)
        {
            var q = placedTruck.UnrealQuat();
            vl["Transform"]!["translation"] = Vec(placedTruck.Position.X, placedTruck.Position.Y, placedTruck.Position.Z + 20);
            vl["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
        }
        else if (vl != null)
        {
            var (vx, vy) = FreeSpotNear(sx, sy);
            int gx = (int)Math.Floor(vx / GameUnits.Voxel), gy = (int)Math.Floor(vy / GameUnits.Voxel);
            vl["Transform"]!["translation"] = Vec(vx, vy, Dirt.GroundUu(gx, gy) + 20);
            vl["Transform"]!["rotation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0, ["w"] = 1 };   // straight, so its area matches the kept-free one
        }

        if (UsePit) actors.Add(MeasureArea(measureTemplate));
        int goalNo = 1;
        foreach (var g in Objects.Where(o => o.Prefab?.Kind == DrainSimMapEditor.Objects.PrefabKind.Goal))
            actors.Add(GoalArea(measureTemplate.DeepClone(), g, goalNo++));
        int n = 0;
        foreach (var o in Objects.Where(o => o.Prefab?.Kind == DrainSimMapEditor.Objects.PrefabKind.Mesh))
            actors.Add(MeshActor(o, $"Editor_{o.PrefabId}_{n++}"));
        foreach (var o in Objects.Where(o => o.Prefab?.Kind == DrainSimMapEditor.Objects.PrefabKind.Game))
            if (GameActor(o, $"Editor_{o.PrefabId}_{n++}") is JsonObject ga) actors.Add(ga);
        File.WriteAllText(path, data.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
    }

    JsonNode MeasureArea(JsonNode m)
    {
        double cx = (PitX0 + PitX1) / 2.0, cy = (PitY0 + PitY1) / 2.0;
        double x = cx * GameUnits.Voxel, y = cy * GameUnits.Voxel, z = GameUnits.VoxelToWorldZ(PitFloor + GameUnits.DefaultSurface);
        double hx = (PitX1 - PitX0) * GameUnits.Voxel / 2, halfZ = 100;
        m["QuietComponent"] = new JsonObject { ["Guid"] = Guid.NewGuid().ToString("N").ToUpperInvariant(), ["Name"] = "Editor_WaterArea" };
        m["Transform"] = new JsonObject
        {
            ["rotation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0, ["w"] = 1 },
            ["translation"] = Vec(x, y, z + halfZ),
            ["scale3D"] = new JsonObject { ["x"] = 1, ["y"] = 1, ["z"] = 1 },
        };
        m["AreaSize"] = Vec(hx, hx, halfZ);
        m["AreaLocation"] = Vec(0, 0, 0);
        m["Location"] = "Editor water pit";
        m["MaxHeight"] = PitDepth;
        m["TargetHeight"] = -100.0;
        m["ScanSize"] = Vec(hx / ScanUu, hx / ScanUu, 1);
        m["ScanLocation"] = Vec(0, 0, 0);
        m["Tags"] = new JsonArray("CheckWaterHeight", "FluxHide", "Objective");
        return m;
    }

    /// <summary>A goal area as the game's measuring area: the water in it has to go down to TargetHeight (uu of depth).
    /// MaxHeight = the deepest standing water inside it at the start.</summary>
    JsonNode GoalArea(JsonNode m, Objects.PlacedObject g, int number)
    {
        double hx = g.Size.X / 2, hy = g.Size.Y / 2, hz = g.Size.Z / 2;
        var (ax, ay, az) = g.UnrealAxes();
        double raise = g.Settings != null && g.Settings.TryGetValue("Raise", out var r) ? r : 30;   // product owner 2026-12-10: sit higher (10, 20, then 30 cm: corner draining left too thin a film)
        var c = g.Position + az * (float)(hz + raise);
        m["QuietComponent"] = new JsonObject { ["Guid"] = NewGuid(), ["Name"] = $"Editor_Goal_{number}" };
        var q = g.UnrealQuat();
        m["Transform"] = new JsonObject
        {
            ["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w },
            ["translation"] = Vec(c.X, c.Y, c.Z),
            ["scale3D"] = new JsonObject { ["x"] = 1, ["y"] = 1, ["z"] = 1 },
        };
        m["AreaSize"] = Vec(hx, hy, hz);
        m["AreaLocation"] = Vec(0, 0, 0);
        m["Location"] = $"Goal {number}";
        m["MaxHeight"] = Math.Round(StartDepth(g), 1);
        m["TargetHeight"] = g.Settings != null && g.Settings.TryGetValue("TargetHeight", out var th) ? th : 5;
        m["ScanSize"] = Vec(hx / ScanUu, hy / ScanUu, 1);
        m["ScanLocation"] = Vec(0, 0, 0);
        m["Tags"] = new JsonArray("CheckWaterHeight", "FluxHide", "Objective");
        return m;
    }

    /// <summary>Deepest standing water (uu) inside a goal area's footprint (sampled every voxel column).</summary>
    public double StartDepth(Objects.PlacedObject g)
    {
        if (Water == null) return 0;
        double hx = g.Size.X / 2, hy = g.Size.Y / 2, deep = 0;
        var (ax, ay, _) = g.UnrealAxes();
        for (double u = -hx; u <= hx; u += GameUnits.Voxel)
        for (double w = -hy; w <= hy; w += GameUnits.Voxel)
        {
            var p = g.Position + ax * (float)u + ay * (float)w;
            deep = Math.Max(deep, Water.DepthAt((int)Math.Floor(p.X / GameUnits.Voxel), (int)Math.Floor(p.Y / GameUnits.Voxel)));
        }
        return deep;
    }

    const double SpawnPadSize = 240, SpawnPadThick = 30;
    /// <summary>The vehicle area the game's editor shows around the vehicle loader (measured in game 2026-12-10: 15 m along the
    /// loader's X, where the van points, and 6 m across).</summary>
    /// Edges in the loader's own axes (uu), fitted to in-game screenshots with a 1 m ruler (2026-12-10), then widened as asked by the
    /// product owner (more margin is better): +0.75 m at both ends, +0.25 m on both sides.
    /// Then moved 0.25 m forward (+X) for an even margin at front and back (2026-12-10).
    public const double VehicleAreaMinX = -780, VehicleAreaMaxX = 680, VehicleAreaMinY = -315, VehicleAreaMaxY = 215;
    public const double VehicleAreaX = VehicleAreaMaxX - VehicleAreaMinX, VehicleAreaY = VehicleAreaMaxY - VehicleAreaMinY;

    /// <summary>First spot on rings around (x, y) where the truck's square touches no dirt area and stays inside the voxel world.</summary>
    (double, double) FreeSpotNear(double x, double y)
    {
        bool Free(double cx, double cy)
        {
            double edge = (GameUnits.HalfVoxels - DirtAreas.EdgeMargin) * GameUnits.Voxel;
            if (cx + VehicleAreaMinX < -edge || cx + VehicleAreaMaxX > edge || cy + VehicleAreaMinY < -edge || cy + VehicleAreaMaxY > edge) return false;
            foreach (var a in Dirt.Areas)
            {
                double ax0 = a.X0 * GameUnits.Voxel, ax1 = (a.X1 + 1) * GameUnits.Voxel;
                double ay0 = a.Y0 * GameUnits.Voxel, ay1 = (a.Y1 + 1) * GameUnits.Voxel;
                if (cx + VehicleAreaMaxX > ax0 && cx + VehicleAreaMinX < ax1 && cy + VehicleAreaMaxY > ay0 && cy + VehicleAreaMinY < ay1) return false;
            }
            return true;
        }
        for (double r = 800; r <= 6000; r += 300)
            for (int k = 0; k < 16; k++)
            {
                double ang = k * Math.PI / 8;
                double cx = x + r * Math.Cos(ang), cy = y + r * Math.Sin(ang);
                if (Free(cx, cy)) return (cx, cy);
            }
        return (x + 800, y);   // no free spot found: beside the start
    }

    /// <summary>A StaticMeshActor with the editor's basic cube (100 uu, centred pivot), solid, ignored by the water sim.</summary>
    static JsonObject Cube(string name, double x, double y, double z, double sx, double sy, double sz, string material) => new()
    {
        ["QuietComponent"] = new JsonObject { ["Guid"] = Guid.NewGuid().ToString("N").ToUpperInvariant(), ["Name"] = name },
        ["Class"] = "/Script/CoreUObject.Class'/Script/Engine.StaticMeshActor'",
        ["Transform"] = new JsonObject
        {
            ["rotation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0, ["w"] = 1 },
            ["translation"] = Vec(x, y, z),
            ["scale3D"] = Vec(sx / 100, sy / 100, sz / 100),
        },
        ["Tags"] = new JsonArray("FluxHide"),
        ["Hidden"] = false,
        ["Socket"] = "None",
        ["ComponentsTree"] = new JsonObject
        {
            ["Mobility"] = "Movable",
            ["CollisionProfileName"] = "BlockAll",
            ["CastShadow"] = true,
            ["Visible"] = true,
            ["HiddenInGame"] = false,
            ["StaticMesh"] = "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cube.SM_Cube'",
            ["Materials"] = new JsonArray(new JsonObject
            {
                ["Class"] = "/Script/CoreUObject.Class'/Script/Engine.MaterialInstanceConstant'",
                ["Material"] = $"/Script/Engine.MaterialInstanceConstant'{material}'",
            }),
        },
        ["AttachedActors"] = new JsonArray(),
    };

    static JsonObject _templates;

    /// <summary>
    /// A placed game object from templates/objects.json: new ids, the object's location and rotation, scale = template scale
    /// times size / default size. Attached actors (generator outlets, pump hoses) keep their offset in the object's frame.
    /// </summary>
    static JsonObject GameActor(Objects.PlacedObject o, string name)
    {
        _templates ??= JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://templates/objects.json"))!.AsObject();
        var p = o.Prefab;
        if (p?.Template == null || _templates[p.Template] is not JsonObject t) return null;
        var a = t["actor"]!.DeepClone().AsObject();
        a["QuietComponent"] = new JsonObject { ["Guid"] = NewGuid(), ["Name"] = name };
        var q = o.UnrealQuat();
        var at = o.Position;
        if (p.Shape == DrainSimMapEditor.Objects.PrefabShape.Zone)   // the game's boxes are centred on the actor: put the actor at the drawn box centre
        {
            var (zx, zy, zz) = o.UnrealAxes(); var zo = o.ScaledOffset;
            at += zx * zo.X + zy * zo.Y + zz * zo.Z;
        }
        var rot = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
        var s0 = a["Transform"]!["scale3D"]!;
        var unit = p.UnitSize ?? p.Size;   // zones: the game's box at scale 1 differs from the default placed size
        double k(double size, double def) => def > 0 ? size / def : 1;
        a["Transform"] = new JsonObject
        {
            ["rotation"] = rot,
            ["translation"] = Vec(at.X, at.Y, at.Z),
            ["scale3D"] = Vec((double)s0["x"] * k(o.Size.X, unit.X), (double)s0["y"] * k(o.Size.Y, unit.Y), (double)s0["z"] * k(o.Size.Z, unit.Z)),
        };
        if (p.TextKey != null) a[p.TextKey] = o.Text ?? p.DefaultText;
        if (o.Settings != null)
            foreach (var (key, value) in o.Settings)
            {
                if (key is "VelocityX" or "VelocityY")
                {
                    var vel = a["Velocity"] as JsonObject ?? new JsonObject { ["x"] = 0, ["y"] = 0 };
                    vel[key == "VelocityX" ? "x" : "y"] = value;
                    a["Velocity"] = vel;
                }
                else a[key] = value;
            }
        var kids = new JsonArray();
        var (ax, ay, az) = o.UnrealAxes();
        foreach (var kid in t["attached"]!.AsArray())
        {
            var c = kid!["actor"]!.DeepClone().AsObject();
            var off = kid["offset"]!.AsArray();
            var w = o.Position + ax * (float)(double)off[0] + ay * (float)(double)off[1] + az * (float)(double)off[2];
            c["QuietComponent"]!["Guid"] = NewGuid();
            c["Transform"]!["translation"] = Vec(w.X, w.Y, w.Z);
            c["Transform"]!["rotation"] = rot.DeepClone();
            kids.Add(c);
        }
        a["AttachedActors"] = kids;
        return a;
    }

    static string NewGuid() => Guid.NewGuid().ToString("N").ToUpperInvariant();

    /// <summary>A placed mesh prefab as the game's StaticMeshActor (basic shapes are 100 uu with a centred pivot).</summary>
    static JsonObject MeshActor(Objects.PlacedObject o, string name)
    {
        var p = o.Prefab;
        var a = Cube(name, o.Position.X, o.Position.Y, o.Position.Z, o.Size.X, o.Size.Y, o.Size.Z, DrainSimMapEditor.Objects.Prefabs.Material(o.Material).Path);
        var q = o.UnrealQuat();
        a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
        var tags = new JsonArray();
        if (!o.BlocksWater) tags.Add("FluxHide");
        foreach (var t in p.ExtraTags ?? Array.Empty<string>()) tags.Add(t);
        a["Tags"] = tags;
        a["ComponentsTree"]!["StaticMesh"] = p.MeshPath;
        return a;
    }

    static JsonObject Vec(double x, double y, double z) => new() { ["x"] = x, ["y"] = y, ["z"] = z };
    static string Class(JsonNode a) => a["Class"]?.GetValue<string>() ?? "";
    static string[] Tags(JsonNode a) => a["Tags"]?.AsArray().Select(t => t.GetValue<string>()).ToArray() ?? Array.Empty<string>();
}
