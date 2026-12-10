using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

public enum PrefabKind { Mesh, Game, PlayerStart, TruckSpawn, DirtArea, DirtSphere, DirtColumn, Goal, WaterFill }
public enum PrefabShape { Spot, Box, Cylinder, Sphere, Capsule, Truck, Cone, Tree, Fir, Steps, Lamp, Pipe, Glow, Dirt, Plate, Zone }

/// <summary>A material the game's level editor offers, with the colour the editor draws it in (a lookalike, not the texture).</summary>
public record GameMaterial(string Id, string Name, string Path, Color Color);

/// <summary>
/// Something the user can place.
/// Mesh: the level editor's basic shapes (100 uu, centred pivot), exported as StaticMeshActor with a material.
/// Game: a game object exported from templates/objects.json (`Template`), pivot at its base; drawn as a lookalike `Shape`
/// in `Color`. Size is in uu (Unreal X = length, Y = width, Z = height); for game objects it is the lookalike's size at scale 1.
/// </summary>
public record Prefab(string Id, string Name, string Group, PrefabKind Kind, PrefabShape Shape, Vector3 Size,
                     string Material = "concrete", bool BlocksWater = true, bool Unique = false, string Hint = "",
                     string Template = null, Color? Color = null, float Pitch = 0, float Lift = 0)
{
    /// <summary>Centre of the model's box relative to the pivot (uu, the object's own axes). Measured from the game's mesh
    /// (data/prefab_sizes.json) where known; else the bottom sits on the pivot (game objects) or the pivot is the centre.</summary>
    public Vector3 Offset { get; init; }
    /// <summary>True when Size and Offset come from the game's own mesh.</summary>
    public bool Measured { get; init; }
    /// <summary>Sticks to any surface (wall, pipe, ground): the pivot sits on the aimed point and the object's X points away from it.</summary>
    public bool Sticks { get; init; }
    /// <summary>Stands on slopes and ramps (up to 60°): the bottom sits on the aimed point and the object's up follows the surface.</summary>
    public bool StandsOn { get; init; }
    /// <summary>Hangs on walls with its back against them (front = local +Y out of the wall, upright); on the ground it stands as usual.</summary>
    public bool WallMount { get; init; }
    /// <summary>Editable settings written onto the game actor (e.g. a water source's Intensity); VelocityX/Y go into Velocity.</summary>
    public System.Collections.Generic.Dictionary<string, double> Settings { get; init; }
    /// <summary>A basic shape other than the one the drawing shape implies (the flat plane).</summary>
    public string MeshOverride { get; init; }
    public string MeshPath => MeshOverride ?? Shape switch
    {
        PrefabShape.Cone => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cone.SM_Cone'",
        PrefabShape.Cylinder => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cylinder.SM_Cylinder'",
        PrefabShape.Sphere => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Sphere.SM_sphere'",
        _ => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cube.SM_Cube'",
    };

    public bool IsDirt => Kind is PrefabKind.DirtArea or PrefabKind.DirtSphere or PrefabKind.DirtColumn;
    /// <summary>Pivot at the bottom (game objects, spawns) instead of the centre (basic shapes).</summary>
    public bool BasePivot => (Kind == PrefabKind.Game && Shape != PrefabShape.Glow) || Kind is PrefabKind.PlayerStart or PrefabKind.TruckSpawn or PrefabKind.Goal;
    /// <summary>Water sources and lights hang in the air: their centre sits `Lift` above the aimed surface.</summary>
    public bool Hangs => Kind == PrefabKind.Game && Lift > 0;
}

public static class Prefabs
{
    public static readonly GameMaterial[] Materials =
    {
        new("concrete", "Concrete", "/Game/TownShops/Materials/Tileable/SideWalk/MI_ConcreteStreet.MI_ConcreteStreet", new Color(0.62f, 0.61f, 0.58f)),
        new("cement", "Cement", "/Game/ResidentialHouses/Materials/Tileable/Cement/MI_Cement.MI_Cement", new Color(0.70f, 0.68f, 0.64f)),
        new("white", "White", "/Game/QuietRuntimeEditor/UserContent/Materials/CubicMaterials/MI_CubicWhite.MI_CubicWhite", new Color(0.90f, 0.90f, 0.90f)),
        new("grey", "Grey", "/Game/QuietRuntimeEditor/UserContent/Materials/CubicMaterials/MI_CubicGrey2.MI_CubicGrey2", new Color(0.45f, 0.46f, 0.48f)),
        new("black", "Black", "/Game/QuietRuntimeEditor/UserContent/Materials/CubicMaterials/MI_CubicBlack.MI_CubicBlack", new Color(0.12f, 0.12f, 0.13f)),
        new("metal", "Metal", "/Game/QuietRuntimeEditor/UserContent/Materials/CubicMaterials/MI_CubicMetal.MI_CubicMetal", new Color(0.55f, 0.58f, 0.62f)),
        new("lightblue", "Light blue", "/Game/QuietRuntimeEditor/UserContent/Materials/CubicMaterials/MI_CubicLightBlue.MI_CubicLightBlue", new Color(0.55f, 0.75f, 0.90f)),
        new("rock", "Rock", "/Game/ConstructionSite/Materials/Ground/MI_Rock01.MI_Rock01", new Color(0.47f, 0.45f, 0.42f)),
        new("soil", "Soil", "/Game/ResidentialHouses/Materials/Tileable/Soil/MI_Soil.MI_Soil", new Color(0.42f, 0.32f, 0.22f)),
        new("grass", "Grass", "/Game/AutoLandScapeMaterial/LandscapeMaterial/MI_Grass_Smol.MI_Grass_Smol", new Color(0.45f, 0.52f, 0.28f)),
    };

    public static GameMaterial Material(string id) => Materials.FirstOrDefault(m => m.Id == id) ?? Materials[0];

    static Prefab G(string id, string name, string group, PrefabShape shape, float l, float w, float h, Color c, string hint = "", float lift = 0) =>
        new(id, name, group, PrefabKind.Game, shape, new Vector3(l, w, h), Hint: hint, Template: id, Color: c, Lift: lift);

    static readonly Color Orange = new(0.95f, 0.50f, 0.12f), Yellow = new(0.95f, 0.78f, 0.20f), Red = new(0.80f, 0.15f, 0.12f),
        Steel = new(0.55f, 0.58f, 0.62f), Dark = new(0.20f, 0.21f, 0.22f), Green = new(0.30f, 0.45f, 0.22f), Wood = new(0.62f, 0.47f, 0.30f),
        Water = new(0.30f, 0.60f, 0.95f), Light = new(1.0f, 0.92f, 0.60f);

    public static readonly Prefab[] All = ApplyMeasured(new Prefab[]
    {
        // building: the level editor's basic shapes
        new("wall", "Wall", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 30, 300), Hint: "4 m long, 3 m high"),
        new("floor", "Floor", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 400, 20), Hint: "4 x 4 m slab"),
        new("block", "Block", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(100, 100, 100), Hint: "1 m cube"),
        new("ramp", "Ramp", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 200, 20), Hint: "4 m slab, tilted 15°", Pitch: 15),
        new("pillar", "Pillar", "Building", PrefabKind.Mesh, PrefabShape.Cylinder, new Vector3(50, 50, 300), Hint: "3 m high"),
        new("pipe", "Pipe section", "Building", PrefabKind.Mesh, PrefabShape.Cylinder, new Vector3(100, 100, 400), "grey", Hint: "solid; lay it down with the rotate tool"),
        new("ball", "Ball", "Building", PrefabKind.Mesh, PrefabShape.Sphere, new Vector3(100, 100, 100), "white", Hint: "1 m"),
        new("basic_cone", "Cone", "Building", PrefabKind.Mesh, PrefabShape.Cone, new Vector3(100, 100, 100), "white", Hint: "1 m, the editor's basic cone; stands on slopes") { StandsOn = true },
        new("plane", "Flat plane", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(100, 100, 1), "white",
            Hint: "a paper-thin square, seen from above only; scale it into a sheet")
            { MeshOverride = "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Plane.SM_Plane'" },
        G("stairs", "Stairs", "Building", PrefabShape.Steps, 300, 145, 200, Steel, "the game's stairs"),
        // dirt
        new("dirt", "Dirt area", "Dirt", PrefabKind.DirtArea, PrefabShape.Dirt, Vector3.Zero, Hint: "flat dirt: hold left and sweep over the ground"),
        new("dirt_sphere", "Dirt sphere", "Dirt", PrefabKind.DirtSphere, PrefabShape.Sphere, Vector3.Zero, Hint: "a ball of dirt; wheel changes the size"),
        new("dirt_column", "Dirt column", "Dirt", PrefabKind.DirtColumn, PrefabShape.Dirt, Vector3.Zero, Hint: "quick-to-dig wall: one dig removes a whole column; wheel sets the height"),
        // water
        G("grate", "Drain grate", "Water", PrefabShape.Box, 60, 60, 8, Dark, "a drain that takes water away"),
        G("grate_cover", "Grate cover", "Water", PrefabShape.Box, 60, 60, 6, Steel, "just the grate, no drain"),
        G("water_source", "Water source", "Water", PrefabShape.Glow, 100, 300, 100, Water, "pours water into the level", lift: 300) with { Settings = WaterSettings(2, 0) },
        G("water_sink", "Water sink", "Water", PrefabShape.Glow, 100, 100, 100, new Color(0.15f, 0.25f, 0.55f), "removes water (negative intensity)", lift: 0)
            with { Template = "water_source", Settings = WaterSettings(-40, 0) },
        new("standing_water", "Standing water", "Water", PrefabKind.WaterFill, PrefabShape.Zone, Vector3.Zero, Hint: "sweep a rectangle: it fills up to the water level; scroll sets the depth", Color: Water),
        new("goal_area", "Goal area", "Water", PrefabKind.Goal, PrefabShape.Zone, new Vector3(600, 600, 200),
            Hint: "the level's goal: drain the water in this box down to the target depth", Color: new Color(0.3f, 0.95f, 0.5f))
            { Settings = new() { ["TargetHeight"] = 5, ["Raise"] = 30 } },
        G("hydrant", "Hydrant", "Water", PrefabShape.Cylinder, 35, 35, 90, Red),
        // water helpers from the game's editor (asset_dump, 2026-12-10); invisible in game, drawn as outlined boxes here
        G("flood_zone", "Flood zone", "Water", PrefabShape.Zone, 400, 400, 100, new Color(0.25f, 0.55f, 1f), "marks an area that floods (size it with scale)"),
        G("dam_breach", "Dam breach", "Water", PrefabShape.Zone, 200, 200, 200, new Color(0.95f, 0.35f, 0.3f), "where a dam breaks open after BreachTime")
            with { Settings = new() { ["BreachTime"] = 0 } },
        G("water_blocker", "Water blocker", "Water", PrefabShape.Zone, 100, 100, 100, new Color(0.3f, 0.85f, 0.9f), "invisible wall for water only (players pass); scale it into a wall"),
        // helpers
        G("dirt_blocker", "Dirt blocker", "Helpers", PrefabShape.Zone, 100, 100, 100, new Color(0.75f, 0.5f, 0.25f), "area where no dirt can be placed or dug"),
        G("nav_link", "Hose crossing", "Helpers", PrefabShape.Zone, 50, 50, 50, new Color(0.6f, 0.9f, 0.4f), "lets pump hoses cross an obstacle (start and target 1 m apart)"),
        G("dig_spot", "Dig spot", "Helpers", PrefabShape.Zone, 320, 320, 30, new Color(0.55f, 0.4f, 0.25f), "a spot to dig out (mud effect)")
            with { Settings = new() { ["FluxMultiplier"] = 100, ["TraceRadius"] = 40 } },
        G("broken_pipe", "Leak (broken pipe)", "Water", PrefabShape.Plate, 4, 40, 40, Steel, "sprays water until the player fixes it; sticks to walls, pipes and the ground") with { Sticks = true },
        // machines and tools
        G("pump", "Pump", "Machines & tools", PrefabShape.Box, 80, 60, 60, Yellow, "pick-up pump with hoses"),
        G("generator", "Generator", "Machines & tools", PrefabShape.Box, 120, 80, 90, Orange, "power, with outlets"),
        G("bucket", "Bucket", "Machines & tools", PrefabShape.Cylinder, 30, 30, 35, Water),
        G("wrench", "Wrench", "Machines & tools", PrefabShape.Box, 50, 10, 5, Steel),
        G("rake", "Rake", "Machines & tools", PrefabShape.Box, 160, 40, 8, Wood),
        // props
        G("cone", "Traffic cone", "Props", PrefabShape.Cone, 40, 40, 70, Orange, "stands upright on slopes and ramps") with { StandsOn = true },
        G("road_closed", "Road closed sign", "Props", PrefabShape.Box, 150, 40, 120, Red),
        G("construction_light", "Construction light", "Props", PrefabShape.Lamp, 100, 100, 300, Yellow),
        G("pallets", "Pallet stack", "Props", PrefabShape.Box, 120, 100, 60, Wood),
        G("concrete_pipe", "Concrete pipe", "Props", PrefabShape.Pipe, 250, 250, 250, new Color(0.65f, 0.64f, 0.60f)),
        G("storage_pipe", "Storage pipe", "Props", PrefabShape.Pipe, 100, 100, 300, Steel),
        G("copper_pipe", "Copper pipe", "Props", PrefabShape.Pipe, 12, 12, 50, new Color(0.75f, 0.45f, 0.25f)),
        // lights
        G("utility_box", "Light switch box", "Lights", PrefabShape.Box, 80, 40, 120, Red, "the red power box: its switch turns the point and spot lights on or off (the street lamps follow day and night); hangs on walls") with { WallMount = true },
        G("lamp_post", "Lamp post", "Lights", PrefabShape.Lamp, 35, 60, 390, Dark, "the game's lamp post (town style, 3.9 m)"),
        G("drainsim_street_light", "Street light", "Lights", PrefabShape.Lamp, 36, 290, 640, Dark, "the game's street light, arm 2.7 m long (6.3 m)"),
        G("townsquare_light", "Town square lamp", "Lights", PrefabShape.Lamp, 35, 285, 125, Dark, "lamp arm only, hangs 6.5 m up: mount it on a pole or wall"),
        G("street_light", "City street light", "Lights", PrefabShape.Lamp, 75, 145, 1085, Dark, "tall city street light (10.8 m)"),
        G("point_light", "Point light", "Lights", PrefabShape.Glow, 30, 30, 30, Light, "glows in all directions", lift: 200),
        G("spot_light", "Spot light", "Lights", PrefabShape.Spot, 30, 25, 25, Light, "shines one way (the arrow); sticks to walls, ceilings and the ground") with { Sticks = true },
        // nature
        G("beech_tree", "Beech tree", "Nature", PrefabShape.Tree, 600, 600, 1200, Green),
        G("fir_large", "Fir, large", "Nature", PrefabShape.Fir, 500, 500, 1500, new Color(0.18f, 0.32f, 0.20f)),
        G("fir_medium", "Fir, medium", "Nature", PrefabShape.Fir, 350, 350, 900, new Color(0.20f, 0.35f, 0.22f)),
        G("bush", "Bush", "Nature", PrefabShape.Sphere, 150, 150, 100, Green),
        G("fern", "Fern", "Nature", PrefabShape.Sphere, 80, 80, 50, new Color(0.35f, 0.55f, 0.25f)),
        // spawns
        new("player_start", "Player start", "Spawns", PrefabKind.PlayerStart, PrefabShape.Capsule, new Vector3(70, 70, 180), Unique: true, Hint: "where the player appears"),
        new("truck_spawn", "Truck spawn", "Spawns", PrefabKind.TruckSpawn, PrefabShape.Truck, new Vector3(530, 230, 240), Unique: true, Hint: "the van and its tools; keep the square free"),
    });

    /// <summary>Sizes and pivots measured from the game's meshes (see data/prefab_sizes.json).</summary>
    static Prefab[] ApplyMeasured(Prefab[] raw)
    {
        Godot.Collections.Dictionary measured = null;
        if (FileAccess.FileExists("res://data/prefab_sizes.json"))
            measured = Json.ParseString(FileAccess.GetFileAsString("res://data/prefab_sizes.json")).AsGodotDictionary()["prefabs"].AsGodotDictionary();
        return raw.Select(p =>
        {
            if (measured != null && measured.ContainsKey(p.Id))
            {
                var m = measured[p.Id].AsGodotDictionary();
                var mn = m["min"].AsGodotArray(); var mx = m["max"].AsGodotArray();
                var lo = new Vector3((float)mn[0], (float)mn[1], (float)mn[2]);
                var hi = new Vector3((float)mx[0], (float)mx[1], (float)mx[2]);
                return p with { Size = (hi - lo).Max(new Vector3(1, 1, 1)), Offset = (lo + hi) / 2, Measured = true };
            }
            if (p.Sticks) return p with { Offset = new Vector3(p.Size.X / 2, 0, 0) };   // plate lies on the surface, facing out along X
            return p.BasePivot ? p with { Offset = new Vector3(0, 0, p.Size.Z / 2) } : p;
        }).ToArray();
    }

    /// <summary>The water source's settings as the game stores them (Volume, Mode, Edge as in the game's own default).</summary>
    static System.Collections.Generic.Dictionary<string, double> WaterSettings(double intensity, double velocityX) => new()
    {
        ["Intensity"] = intensity, ["VelocityX"] = velocityX, ["VelocityY"] = 0, ["Duration"] = -1, ["DelayAtStart"] = 0,
        ["Edge"] = 10, ["Volume"] = 2, ["Mode"] = 0,
    };

    /// <summary>Short explanation of a setting for the properties panel.</summary>
    public static string SettingHint(string key) => key switch
    {
        "Intensity" => "water per second; below 0 removes water",
        "VelocityX" => "push forward (the object's X): spout / waterfall",
        "VelocityY" => "push sideways (the object's Y)",
        "Duration" => "seconds it runs; -1 = forever",
        "DelayAtStart" => "seconds before it starts",
        "Edge" => "softness of the edge",
        "Volume" => "game value (1 or 2 seen)",
        "Mode" => "game value (0 seen)",
        "BreachTime" => "seconds until the dam breaks",
        "TargetHeight" => "goal: water depth in cm to get down to",
        "Raise" => "cm between the ground and the goal box (a thin film pumps badly)",
        "FluxMultiplier" => "strength (100 by default)",
        "TraceRadius" => "radius in cm (40 by default)",
        _ => "",
    };

    public static readonly string[] Groups = { "Building", "Dirt", "Water", "Machines & tools", "Props", "Lights", "Nature", "Helpers", "Spawns" };

    public static Prefab Get(string id) => All.FirstOrDefault(p => p.Id == id);

    public static Color ColorOf(Prefab p) => p.Kind switch
    {
        PrefabKind.PlayerStart => new Color(0.30f, 0.65f, 0.95f),
        PrefabKind.TruckSpawn => new Color(0.95f, 0.62f, 0.20f),
        PrefabKind.DirtArea or PrefabKind.DirtSphere or PrefabKind.DirtColumn => new Color(0.45f, 0.33f, 0.22f),
        PrefabKind.Game or PrefabKind.Goal or PrefabKind.WaterFill => p.Color ?? Steel,
        _ => Material(p.Material).Color,
    };
}
