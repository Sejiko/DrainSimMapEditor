using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>Pak: a model from a pak in the user's pak library (Paks/PakLibrary), exported as a StaticMeshActor of its mesh.</summary>
public enum PrefabKind { Mesh, Game, PlayerStart, TruckSpawn, DirtArea, DirtSphere, DirtColumn, Goal, WaterFill, Pak }
public enum PrefabShape { Spot, Box, Cylinder, Sphere, Capsule, Truck, Cone, Tree, Fir, Steps, Lamp, Pipe, Glow, Dirt, Plate, Zone }

/// <summary>A paint material the game's level editor offers, with the colour the editor draws it in (a lookalike, not the
/// texture). Hint: a short note shown with its name (e.g. "emits light").</summary>
public record GameMaterial(string Id, string Name, string Path, Color Color, string Hint = null);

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
    /// <summary>With WallMount: the back is the local +Y side instead (the front, local -Y, points out of the wall) and the
    /// mount is centred on the aimed point in height.</summary>
    public bool MountBackPlusY { get; init; }
    /// <summary>The game actor is turned this much more about its up axis on export (its mesh faces the other way than the
    /// editor's front, +X); the measured box in data/prefab_sizes.json is given in the editor's frame.</summary>
    public float GameYaw { get; init; }
    /// <summary>Editable settings written onto the game actor (e.g. a water source's Intensity); VelocityX/Y go into Velocity.</summary>
    public System.Collections.Generic.Dictionary<string, double> Settings { get; init; }
    /// <summary>A plain model of the game (data/game_props.json): its mesh path ("/Game/Dir/SM_X"), exported as a mesh actor
    /// with the mesh's own materials.</summary>
    public string GameMesh { get; init; }
    /// <summary>A rarely needed variant: in the prefab menu only with its Advanced switch on.</summary>
    public bool Advanced { get; init; }
    /// <summary>Hidden from the prefab menu (kept so older levels still load and export it).</summary>
    public bool Legacy { get; init; }
    /// <summary>The game's size at template scale 1 (uu), when it differs from the default placed size (zones). Export scale =
    /// template scale x size / UnitSize.</summary>
    public Vector3? UnitSize { get; init; }
    /// <summary>A text setting written onto the game actor under this property name (the hint area's text: "Volume").</summary>
    public string TextKey { get; init; }
    public string DefaultText { get; init; } = "";
    /// <summary>Something the game does not support for this prefab: its icon is crossed out and this shows in its panel.</summary>
    public string NotInGame { get; init; }
    /// <summary>Extra actor tags on export (the dam wall: "BreachActor", found by the dam breach).</summary>
    public string[] ExtraTags { get; init; }
    /// <summary>Overrides the template's CollisionProfileName on export (game helpers).</summary>
    public string Collision { get; init; }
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
    public bool BasePivot => (Kind == PrefabKind.Game && Shape is not (PrefabShape.Glow or PrefabShape.Zone)) || Kind is PrefabKind.PlayerStart or PrefabKind.TruckSpawn or PrefabKind.Goal;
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
        new("lightblue", "Light blue", "/Game/QuietRuntimeEditor/UserContent/Materials/CubicMaterials/MI_CubicLightBlue.MI_CubicLightBlue", new Color(0.55f, 0.75f, 0.90f), "emits light"),
        new("rock", "Rock", "/Game/ConstructionSite/Materials/Ground/MI_Rock01.MI_Rock01", new Color(0.47f, 0.45f, 0.42f)),
        new("soil", "Soil", "/Game/ResidentialHouses/Materials/Tileable/Soil/MI_Soil.MI_Soil", new Color(0.42f, 0.32f, 0.22f)),
        new("grass", "Grass", "/Game/AutoLandScapeMaterial/LandscapeMaterial/MI_Grass_Smol.MI_Grass_Smol", new Color(0.45f, 0.52f, 0.28f)),
    };

    /// <summary>Boxes that were re-measured after projects were saved with them (old box, uu): a loaded object that still has
    /// the old default size gets the new one, so it keeps exporting at the game's scale 1 (a resized one keeps its size). Barn 6: the old box held a light
    /// blocker reaching 11 m past its -Y wall (2026-12-12).</summary>
    public static readonly System.Collections.Generic.Dictionary<string, Vector3> OldSizes = new()
    {
        ["barn_6_roof"] = new Vector3(1377, 3219, 996),
    };

    public static GameMaterial Material(string id) => Materials.FirstOrDefault(m => m.Id == id) ?? Materials[0];

    static Prefab G(string id, string name, string group, PrefabShape shape, float l, float w, float h, Color c, string hint = "", float lift = 0) =>
        new(id, name, group, PrefabKind.Game, shape, new Vector3(l, w, h), Hint: hint, Template: id, Color: c, Lift: lift);

    /// <summary>The game's barns (BarnyardStructures): one blueprint each, assembled from many meshes in game, so the
    /// editor shows a box of all its parts (data/prefab_sizes.json; the game's barns stand up to 3.6 m below their origin).</summary>
    static Prefab Barn(string id, string name, string what) =>
        G(id, name, "Farm", PrefabShape.Box, 1600, 1100, 1000, new Color(0.62f, 0.20f, 0.15f), what + "; size from all its game parts");

    static readonly Color Orange = new(0.95f, 0.50f, 0.12f), Yellow = new(0.95f, 0.78f, 0.20f), Red = new(0.80f, 0.15f, 0.12f),
        Steel = new(0.55f, 0.58f, 0.62f), Dark = new(0.20f, 0.21f, 0.22f), Green = new(0.30f, 0.45f, 0.22f), Wood = new(0.62f, 0.47f, 0.30f),
        Water = new(0.30f, 0.60f, 0.95f), Light = new(1.0f, 0.92f, 0.60f);

    // Zones (helpers): invisible boxes centred on the actor. UnitSize = the game's box at scale 1 (read from the blueprints): blocker and hint boxes are Unreal's default box (extent 32 = 64 uu), the water blocker the 100 uu engine cube.
    static Prefab Z(string id, string name, string group, float l, float w, float h, float unit, Color c, string hint) =>
        new Prefab(id, name, group, PrefabKind.Game, PrefabShape.Zone, new Vector3(l, w, h), Hint: hint, Template: id, Color: c)
            { UnitSize = new Vector3(unit, unit, unit) };

    /// <summary>Rarely needed variants, shown in their own group with the menu's Advanced switch on. (Above `All`: it is read while that is built.)</summary>
    static readonly System.Collections.Generic.HashSet<string> AdvancedIds = new()
        { "pipe", "ball", "basic_cone", "plane", "grate_cover", "copper_pipe", "storage_pipe", "townsquare_light", "street_light", "fir_medium" };
    /// <summary>The catalogue. Menu order = this order. `Legacy` prefabs are hidden from the menu (older levels still load and
    /// export them); the menu keeps what suits casual map making.</summary>
    public static readonly Prefab[] All = ApplyMeasured(new Prefab[]
    {
        // ---- Build: the level editor's basic shapes
        // 60 cm: in game 30 cm walls let deep water through (a 2.5 m deep house drained empty)
        new("wall", "Wall", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(405, 60, 300), Hint: "4.05 m long (27 water pixels), 3 m high, 60 cm thick (thinner walls leak water in game); change its size with Scale or with E"),
        new("wall_door", "Wall with door", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(405, 60, 300), Hint: "a wall with a door opening, 1.05 m wide and 2.10 m high; the opening keeps its size when you resize the wall. Water flows through it"),
        new("wall_window", "Wall with window", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(405, 60, 300), Hint: "a wall with a window opening to swim through, 0.75 x 1.85 m (the smallest the player fits through), 90 cm above its foot; the opening keeps its size when you resize the wall. Holds water up to the sill"),
        new("floor", "Floor", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(405, 405, 20), Hint: "4.05 x 4.05 m slab (on the water grid)"),
        new("block", "Block", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(100, 100, 100), Hint: "1 m cube"),
        new("ladder", "Ladder", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(180, 60, 850), "rock",
            Hint: "a narrow wall with dirt balls to climb on one side (walk into the next ball and press Space); a small dirt blocker cube in each ball keeps a foothold if the shovel digs the ball"),
        new("ramp", "Ramp", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 200, 20), Hint: "4 m slab, tilted (+ / - while holding it)", Pitch: 15),
        new("pillar", "Pillar", "Build", PrefabKind.Mesh, PrefabShape.Cylinder, new Vector3(50, 50, 300), Hint: "3 m high"),
        G("stairs", "Stairs", "Build", PrefabShape.Steps, 300, 145, 200, Steel, "the game's metal stairs, 2 m up"),
        new("pipe", "Pipe section", "Build", PrefabKind.Mesh, PrefabShape.Cylinder, new Vector3(100, 100, 400), "grey", Hint: "solid; lay it down with the rotate tool"),
        new("ball", "Ball", "Build", PrefabKind.Mesh, PrefabShape.Sphere, new Vector3(100, 100, 100), "white", Hint: "1 m"),
        new("basic_cone", "Cone", "Build", PrefabKind.Mesh, PrefabShape.Cone, new Vector3(100, 100, 100), "white", Hint: "1 m, the editor's basic cone; stands on slopes") { StandsOn = true },
        new("plane", "Flat plane", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(100, 100, 1), "white", Hint: "a paper-thin square, seen from above only")
            { MeshOverride = "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Plane.SM_Plane'" },
        // ---- Dirt
        new("dirt", "Dirt area", "Dirt", PrefabKind.DirtArea, PrefabShape.Dirt, Vector3.Zero, Hint: "flat dirt the player can dig: hold left and sweep over the ground"),
        new("dirt_sphere", "Dirt brush", "Dirt", PrefabKind.DirtSphere, PrefabShape.Sphere, Vector3.Zero, Hint: "sphere brush like the game editor's: hold to paint dirt where you aim, it builds up; + / - change the size"),
        new("dirt_column", "Dirt block", "Dirt", PrefabKind.DirtColumn, PrefabShape.Dirt, Vector3.Zero, Hint: "a block of dirt with straight sides that digs away quickly; sweep it like an area, fly up to raise it"),
        // ---- Water
        new("standing_water", "Standing water", "Water", PrefabKind.WaterFill, PrefabShape.Zone, Vector3.Zero, Hint: "water that is there from the start: sweep a rectangle, it fills up to the water level; the wheel sets the depth", Color: Water),
        G("water_source", "Water source", "Water", PrefabShape.Glow, 100, 300, 100, Water, "pours water in, forever or for a set time", lift: 300) with { Settings = WaterSettings(2, 0) },
        G("flood_inflow", "Flood inflow", "Water", PrefabShape.Glow, 400, 400, 100, new Color(0.20f, 0.45f, 0.85f),
            "holds a round area at a water level (E: Water level, about cm) and floods everything around it up to that level, like water coming in from outside; tested in game", lift: 100)
            with { Template = "water_source", Settings = InflowSettings(150) },
        // a box you scale like a hitbox; the game drains the oval inside it (its source patch is round, sized by the scale:
        // asset-survey.md, 2026-12-10), so it never reaches past the box. Actor scale = size / 1 m (the template's Y scale is 3).
        new Prefab("water_sink", "Water drain", "Water", PrefabKind.Game, PrefabShape.Zone, new Vector3(200, 200, 100),
                   Template: "water_source", Color: new Color(0.15f, 0.25f, 0.55f),
                   Hint: "drains the oval inside its box by itself (negative intensity): scale the box to the area")
            { Settings = WaterSettings(-40, 0), UnitSize = new Vector3(100, 300, 100) },
        G("spillway", "Spillway drain", "Water", PrefabShape.Pipe, 300, 300, 200, new Color(0.62f, 0.62f, 0.60f),
            "a concrete funnel with a drain in its throat: water that reaches it runs away; fill it with dirt to plug it")
            with { Template = "water_source", Settings = WaterSettings(-60, 0) },
        // the drains (after a test in game; Eldwick, a Workshop map, uses the game's mud drain and dig drain):
        // BP_Grate is an openable grate, a way in (into a building: ), not a drain; our sink under it always
        // drains. Each drain is marked with a game model (grate, grate cover)
        G("grate", "Drain grate", "Water", PrefabShape.Box, 60, 60, 8, Dark,
            "a drain under the game's grate: water that reaches it runs away from the start (a sink under it, intensity -40). The grate opens with E like a hatch, a way in (into a building, a cellar); opening it does not change the drain"),
        G("storm_drain", "Storm drain", "Water", PrefabShape.Box, 154.4f, 299.6f, 12, Dark,
            "a big open drain, twice the drain grate: the grate's frame and its sink at double size; drains from the start")
            with { Template = "grate", UnitSize = new Vector3(77.2f, 149.8f, 6) },   // its box: data/prefab_sizes.json
        G("storm_drain_dirt", "Storm drain (dirt in it)", "Water", PrefabShape.Box, 120, 240, 60, new Color(0.40f, 0.30f, 0.18f),
            "a big drain with a ball of dirt in it (the game's dig drain, as in the Eldwick map): it drains once the player digs the dirt out. Not yet checked in game")
            with { Template = "dig_spot", UnitSize = new Vector3(320, 320, 60), Settings = new() { ["FluxMultiplier"] = 16, ["TraceRadius"] = 60 } },
        G("clogged_drain", "Clogged drain (clogs again)", "Water", PrefabShape.Box, 80, 80, 25, new Color(0.40f, 0.30f, 0.18f),
            "a drain blocked with leaves and mud (the game's mud drain): the player clears it, then it drains; left alone, the mud grows back")
            with { Settings = new() { ["MudCount"] = 100, ["GrowTime"] = 10 } },
        G("clogged_drain_open", "Clogged drain (stays open)", "Water", PrefabShape.Box, 100, 130, 35, new Color(0.45f, 0.34f, 0.20f),
            "a drain blocked with mud (the game's mud drain): once the player clears it, it stays open (the mud does not grow back). Not yet checked in game")
            with { Template = "clogged_drain", Settings = new() { ["MudCount"] = 100, ["GrowTime"] = 100000 } },
        // flicker check (2026-12-16): the mud drain with the game's newer default settings (mud_drain_2), hidden from the menu
        G("clogged_drain_v2", "Clogged drain (newer mud settings)", "Water", PrefabShape.Box, 100, 130, 35, new Color(0.40f, 0.30f, 0.18f),
            "the mud drain with the settings the newest Workshop maps use (Eldwick, Glasshouse Cascade): a flicker check")
            with { Template = "mud_drain_2", Settings = new() { ["MudCount"] = 100, ["GrowTime"] = 10 }, Legacy = true },
        G("broken_pipe", "Leak (broken pipe)", "Water", PrefabShape.Plate, 4, 40, 40, Steel, "sprays water until the player fixes it with the wrench; sticks to walls, pipes and the ground") with { Sticks = true },
        G("hydrant", "Hydrant", "Water", PrefabShape.Cylinder, 35, 35, 90, Red, "the game's fire hydrant"),
        new("dam_wall", "Dam wall", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(405, 60, 300), "soil",
            Hint: "a wall that a Dam breach (Helpers) opens when its countdown ends; build the dam from these") { ExtraTags = new[] { "BreachActor" } },
        new(CrumblingWall.Id, "Crumbling dam wall", "Build", PrefabKind.Mesh, PrefabShape.Box, new Vector3(405, 105, 300), "concrete",
            Hint: "a Dam wall with loose rocks hidden inside: when a Dam breach (Helpers) ends its countdown, the wall goes and the rocks tumble down. At least 0.4 m thick, or no rocks fit") { ExtraTags = new[] { "BreachActor" } },
        G("grate_cover", "Grate cover", "Street & site", PrefabShape.Box, 60, 60, 6, Steel, "just the grate, no drain"),
        // ---- Gameplay
        new("player_start", "Player start", "Start & goal", PrefabKind.PlayerStart, PrefabShape.Capsule, new Vector3(70, 70, 180), Unique: true, Hint: "where the player appears, facing the way it is turned"),
        new("truck_spawn", "Truck spawn", "Start & goal", PrefabKind.TruckSpawn, PrefabShape.Truck, new Vector3(530, 230, 240), Unique: true, Hint: "the van with the player's tools; keep the marked square free"),
        new("goal_area", "Goal area", "Start & goal", PrefabKind.Goal, PrefabShape.Zone, new Vector3(600, 600, 200),
            Hint: "the level's goal: drain the water in this box down to the target depth", Color: new Color(0.3f, 0.95f, 0.5f))
            { Settings = new() { ["TargetHeight"] = 5, ["Raise"] = 30 } },
        G("pump", "Pump", "Pumps & power", PrefabShape.Box, 80, 60, 60, new Color(0.62f, 0.63f, 0.65f), "an extra pump lying in the level (the van brings the player's own)"),
        G("generator", "Generator", "Pumps & power", PrefabShape.Box, 120, 80, 90, Orange, "power for pumps and lights, with outlets"),
        G("bucket", "Bucket", "Hand tools", PrefabShape.Cylinder, 30, 30, 35, Water, "scoops water by hand"),
        G("wrench", "Wrench", "Hand tools", PrefabShape.Box, 50, 10, 5, Steel, "fixes leaks"),
        G("rake", "Rake", "Hand tools", PrefabShape.Box, 160, 40, 8, Wood, "clears grates and dirt"),
        G("shovel", "Shovel", "Hand tools", PrefabShape.Box, 20, 6, 134, Wood, "digs dirt; lies in the level for the player to pick up"),
        G("sandbag", "Sandbag", "Hand tools", PrefabShape.Box, 37, 60, 17, new Color(0.72f, 0.62f, 0.42f), "the player carries and stacks sandbags into a barrier against water"),
        G("squeegee", "Squeegee", "Hand tools", PrefabShape.Box, 80, 150, 9, Yellow, "pushes water across a floor"),
        G("water_vacuum", "Water vacuum", "Hand tools", PrefabShape.Box, 40, 40, 100, Red, "sucks up puddles") with { GameYaw = 180 },
        G("inflatable_barrier", "Inflatable barrier", "Hand tools", PrefabShape.Box, 84, 96, 27, Orange, "a folded tube the player lays out and inflates into a water barrier"),
        G("site_light", "Site light", "Pumps & power", PrefabShape.Lamp, 75, 65, 174, Yellow, "a standing work light; plug it into a generator"),
        // ---- Decoration
        G("cone", "Traffic cone", "Street & site", PrefabShape.Cone, 40, 40, 70, Orange, "stands upright on slopes and ramps") with { StandsOn = true },
        G("road_closed", "Road closed sign", "Street & site", PrefabShape.Box, 150, 40, 120, Red),
        G("construction_light", "Construction light", "Lights", PrefabShape.Lamp, 100, 100, 300, Yellow, "a light mast with two lamps"),
        G(Snowman.Id, "Snowwie (snowman)", "Nature", PrefabShape.Box, Snowman.DefaultSize.X, Snowman.DefaultSize.Y, Snowman.DefaultSize.Z, Snowman.Snow,
            "Snowwie the snowman: top hat, carrot nose, scarf, twig arms and a shovel in his hand. Built from the game's basic shapes; the shovel is only for looks (the player can't pick it up)")
            with { Template = null },
        G("pallets", "Pallet stack", "Street & site", PrefabShape.Box, 120, 100, 60, Wood),
        G("crate_pile", "Box pile", "Furniture & props", PrefabShape.Box, 120, 80, 80, new Color(0.70f, 0.55f, 0.35f), "cardboard boxes and a crate (size estimated)"),
        G("wheelbarrow", "Wheelbarrow", "Street & site", PrefabShape.Box, 185, 76, 84, new Color(0.30f, 0.45f, 0.65f)),
        G("police_car", "Police car", "Vehicles", PrefabShape.Box, 540, 211, 169, new Color(0.92f, 0.92f, 0.94f), "with flashing lights"),
        G("car", "Car", "Vehicles", PrefabShape.Box, 540, 219, 154, new Color(0.55f, 0.15f, 0.12f), "a parked car"),
        G("fountain", "Fountain", "Street & site", PrefabShape.Cylinder, 865, 839, 500, new Color(0.70f, 0.70f, 0.68f), "a town fountain with running water, 8.5 m wide"),
        G("concrete_pipe", "Concrete pipe", "Street & site", PrefabShape.Pipe, 250, 250, 250, new Color(0.65f, 0.64f, 0.60f), "a big hollow pipe to walk or flow through"),
        G("lamp_post", "Lamp post", "Lights", PrefabShape.Lamp, 35, 60, 390, Dark, "town style, 3.9 m; on at night"),
        G("drainsim_street_light", "Street light", "Lights", PrefabShape.Lamp, 36, 290, 640, Dark, "6.3 m with a 2.7 m arm; on at night"),
        G("point_light", "Point light", "Lights", PrefabShape.Glow, 30, 30, 30, Light, "a bulb that glows in all directions (the dark plate is where it is fixed); the switch box turns it on and off; sticks to walls, ceilings and the ground")
            with { Sticks = true, Offset = new Vector3(15, 0, 0) },   // the bulb just off the surface, its mount on it
        G("spot_light", "Spot light", "Lights", PrefabShape.Spot, 30, 25, 25, Light, "shines one way (the arrow); sticks to walls, ceilings and the ground") with { Sticks = true },
        G("utility_box", "Light switch box", "Lights", PrefabShape.Box, 80, 40, 120, Red, "the red power box: its switch turns the point and spot lights on or off; hangs on walls") with { WallMount = true },
        G("beech_tree", "Tree", "Nature", PrefabShape.Tree, 600, 600, 1200, Green, "a beech"),
        G("fir_large", "Fir", "Nature", PrefabShape.Fir, 500, 500, 1500, new Color(0.18f, 0.32f, 0.20f), "a tall fir"),
        G("bush", "Bush", "Nature", PrefabShape.Sphere, 150, 150, 100, Green),
        G("storage_pipe", "Storage pipe", "Street & site", PrefabShape.Pipe, 100, 100, 300, Steel),
        // built from wall slabs (Slabs.cs): hollow for the player, any wall material, scales per axis; the water sim ignores it
        new Prefab("wall_pipe", "Wall pipe", "Build", PrefabKind.Mesh, PrefabShape.Pipe, new Vector3(200, 60, 60), BlocksWater: false,
                   Hint: "hollow, made of wall slabs: walk through it, paint it, scale each side; water is not stopped by it"),
        G("copper_pipe", "Copper pipe", "Street & site", PrefabShape.Pipe, 12, 12, 50, new Color(0.75f, 0.45f, 0.25f)),
        G("townsquare_light", "Town square lamp", "Lights", PrefabShape.Lamp, 35, 285, 125, Dark, "a street lamp arm with its head; hangs on walls (its mount against the wall)") with { WallMount = true, MountBackPlusY = true },
        G("street_light", "City street light", "Lights", PrefabShape.Lamp, 75, 145, 1085, Dark, "tall city street light (10.8 m)"),
        G("fir_medium", "Fir, medium", "Nature", PrefabShape.Fir, 350, 350, 900, new Color(0.20f, 0.35f, 0.22f)),
        G("fern", "Fern", "Nature", PrefabShape.Sphere, 80, 80, 50, new Color(0.35f, 0.55f, 0.25f)),
        // ---- stronger machines, buildings, more props
        G("pump_mk2", "Pump MK2", "Pumps & power", PrefabShape.Box, 80, 60, 60, new Color(0.20f, 0.42f, 0.85f), "the stronger pump from the shop") with { Template = "pump_mk2" },
        G("pump_mk3", "Pump MK3", "Pumps & power", PrefabShape.Box, 80, 60, 60, new Color(0.95f, 0.80f, 0.15f), "stronger again"),
        G("pump_mk4", "Pump MK4", "Pumps & power", PrefabShape.Box, 80, 60, 60, new Color(0.85f, 0.18f, 0.15f), "the strongest pump"),
        G("generator_small", "Small generator", "Pumps & power", PrefabShape.Box, 73, 102, 66, new Color(0.85f, 0.30f, 0.15f), "the old generator, 2 outlets"),
        G("passenger_van", "Passenger van", "Vehicles", PrefabShape.Box, 599, 210, 274, Steel, "a parked van (decoration, not the player's truck)"),
        G("bulldozer", "Bulldozer", "Vehicles", PrefabShape.Box, 788, 271, 343, Yellow),
        Barn("barn_1", "Barn 1", "open timber frame"),
        Barn("barn_2", "Barn 2", "closed, one piece"),
        Barn("barn_3", "Barn 3", "closed, with a front facade"),
        Barn("barn_4", "Barn 4", "with a side door"),
        Barn("barn_5", "Barn 5", "long, with plank walls"),
        Barn("barn_6_roof", "Barn 6", "an open-sided gabled barn with doors in its gable ends (the game calls it Barn 6 Roof)"),
        G("windmill", "Windmill", "Farm", PrefabShape.Box, 892, 861, 2076, Wood, "a farm windmill, 21 m"),
        G("water_depot", "Water tank", "Farm", PrefabShape.Cylinder, 307, 200, 227, Wood, "a farm water tank on legs"),
        G("water_depot_2", "Water tank 2", "Farm", PrefabShape.Cylinder, 307, 200, 227, Wood, "another farm water tank"),
        G("water_depot_3", "Water tank 3", "Farm", PrefabShape.Cylinder, 307, 200, 227, Wood, "another farm water tank"),
        G("fridge", "Fridge", "Furniture & props", PrefabShape.Box, 79, 107, 200, new Color(0.92f, 0.92f, 0.90f), "a kitchen fridge") with { GameYaw = 180 },
        G("tv", "TV", "Furniture & props", PrefabShape.Box, 32, 160, 96, Dark),
        G("radio", "Radio", "Furniture & props", PrefabShape.Box, 30, 15, 20, Dark, "plays music; size estimated"),
        G("safe", "Safe", "Furniture & props", PrefabShape.Box, 80, 80, 120, Dark, "size estimated"),
        G("flood_lights", "Flood light trailer", "Lights", PrefabShape.Lamp, 397, 158, 415, Yellow, "a light tower on a generator trailer"),
        G("hanging_light", "Hanging lamp", "Lights", PrefabShape.Lamp, 43, 43, 160, Dark, "hangs 1.6 m down from its top; put it under a ceiling"),
        // ---- Helpers: invisible in game; drawn as see-through boxes with a symbol of what they do (blockers: crossed out)
        Z("water_blocker", "Water blocker", "Helpers", 400, 100, 400, 100, new Color(0.3f, 0.85f, 0.9f),
            "An invisible wall for water only. The player, tools and hoses pass through it, water does not. Put it in a doorway or the open side of a pool to hold the water back. Scale it to the opening."),
        Z("player_blocker", "Player blocker", "Helpers", 400, 60, 300, 64, new Color(0.95f, 0.55f, 0.25f),
            "An invisible wall for the player only (the game's 'Pawn' collision, as in workshop maps). Water passes. Use it to keep players out of places (the level edge, a deep pit, a roof) without changing how the water flows."),
        Z("dirt_blocker", "Dirt blocker", "Helpers", 300, 300, 200, 64, new Color(0.75f, 0.5f, 0.25f),
            "A no-dig zone for a whole area: an invisible solid box; the shovel hits it like stone, so the dirt inside cannot be dug. Make it clearly bigger than the dirt on every side, or the dirt can be dug from the side or at an angle. The player cannot walk through it or climb it, so keep it off paths. Resize it with the scale tool (hold X, Y or Z for one side)."),
        Z("nodig_plate", "No-dig plate", "Helpers", 30, 200, 200, 64, new Color(0.75f, 0.5f, 0.25f),
            "A thin invisible plate that protects the dirt behind it from the shovel: stick it onto any dirt surface (top or side), wall or object; it stands a little off the surface. Solid, the player can walk on it. Make it bigger than you would expect, and let plates overlap well at corners and edges, or the shovel gets through at an angle. For a whole area the Dirt blocker box is safer.")
            with { Template = "dirt_blocker", Sticks = true },
        Z("climb_rungs", "Climb rungs", "Helpers", 65, 170, 490, 64, new Color(0.55f, 0.85f, 0.95f),
            "Makes a wall climbable: stick it onto the wall. In game it becomes dirt balls like the Ladder's (30 cm radius, sticking out as far as the helper is deep, 65 cm by default): the first at 1.3 m, then every 1.8 m, alternating left and right 1.1 m apart, the last one level with its top. Walk into the next ball and press Space. Make it as high as the wall; 1.7 m wide gives the 1.1 m spacing. A dirt blocker core in each ball keeps a foothold when the shovel digs it.")
            with { Template = "dirt_blocker", Sticks = true },
        Z("hose_blocker", "Hose blocker", "Helpers", 300, 300, 200, 64, new Color(0.85f, 0.85f, 0.3f),
            "Hoses and power cables route around this area (tested in game), but hose ends can still be put inside it: to keep them off a spot, use the No-hose plate. The player and water pass."),
        Z("no_hose_plate", "No-hose plate", "Helpers", 200, 200, 20, 64, new Color(0.95f, 0.75f, 0.2f),
            "An invisible plate: hose ends, power cords and barriers cannot be put on it (tested in game). Hang it a little over a drain grate, bigger than the grate, so the hose must lie beside the drain and the water has to be led in. Water and the player pass through it.")
            with { Template = "dirt_blocker", ExtraTags = new[] { "NoPlace" }, Collision = "IgnoreOnlyPawn" },
        Z("nav_link", "Hose crossing", "Helpers", 50, 50, 50, 50, new Color(0.6f, 0.9f, 0.4f),
            "Lets pump hoses cross an obstacle (a wall, a ditch) from this box to its target 1 m away, where they would otherwise go around."),
        Z("hint_area", "Hint area", "Helpers", 300, 300, 250, 64, new Color(0.95f, 0.9f, 0.4f),
            "Shows a text on screen when the player walks in. Not supported by DrainSim yet: the game always shows \"example hint\", in its own level editor too, whatever text you write (checked in game).")
            with { TextKey = "Volume", DefaultText = "example hint",
                   NotInGame = "DrainSim does not support custom hint text yet: the game always shows \"example hint\" (checked in game)." },
        Z("flood_zone", "Flood zone", "Helpers", 1000, 1000, 100, 100, new Color(0.25f, 0.55f, 1f),
            "Marks the flooded area on the player's tablet map (a blue patch). It adds no water: use Water source or Flood inflow for that. Scale it over the area that floods."),
        Z("dam_breach", "Dam breach", "Helpers", 200, 200, 200, 100, new Color(0.95f, 0.35f, 0.3f),
            "A timed dam break: the player sees a 'Time till flood' countdown (E: Breaks after). When it runs out, every Dam wall and Crumbling dam wall (Build group) disappears and the water behind rushes out (tested in game).")
            with { Settings = new() { ["BreachTime"] = 60 } },
        Z("dig_spot", "Dig spot", "Helpers", 320, 320, 30, 320, new Color(0.55f, 0.4f, 0.25f), "a spot to dig out (mud effect)")
            with { Settings = new() { ["FluxMultiplier"] = 100, ["TraceRadius"] = 40 }, Legacy = true },
    });

    /// <summary>Sizes and pivots measured from the game's meshes (see data/prefab_sizes.json).</summary>
    static Prefab[] ApplyMeasured(Prefab[] raw)
    {
        Godot.Collections.Dictionary measured = null;
        if (FileAccess.FileExists("res://data/prefab_sizes.json"))
            measured = Json.ParseString(FileAccess.GetFileAsString("res://data/prefab_sizes.json")).AsGodotDictionary()["prefabs"].AsGodotDictionary();
        return raw.Concat(GameProps()).Select(p => p with { Advanced = p.Advanced || AdvancedIds.Contains(p.Id) }).Select(p =>
        {
            if (p.GameMesh != null) return p;   // its box is in its own file
            if (measured != null && measured.ContainsKey(p.Id))
            {
                var m = measured[p.Id].AsGodotDictionary();
                var mn = m["min"].AsGodotArray(); var mx = m["max"].AsGodotArray();
                var lo = new Vector3((float)mn[0], (float)mn[1], (float)mn[2]);
                var hi = new Vector3((float)mx[0], (float)mx[1], (float)mx[2]);
                return p with { Size = (hi - lo).Max(new Vector3(1, 1, 1)), Offset = (lo + hi) / 2, Measured = true };
            }
            if (p.Id == "climb_rungs") return p with { Offset = new Vector3(p.Size.X / 2, 0, 0) };   // balls right against the wall
            if (p.Sticks && p.Shape == PrefabShape.Zone) return p with { Offset = new Vector3(p.Size.X / 2 + 10, 0, 0) };   // no-dig plate: stands 10 uu off the surface (touching it let the shovel through)
            if (p.Sticks) return p with { Offset = new Vector3(p.Size.X / 2, 0, 0) };   // plate lies on the surface, facing out along X
            return p.BasePivot ? p with { Offset = new Vector3(0, 0, p.Size.Z / 2) } : p;
        }).ToArray();
    }

    /// <summary>The game's plain models (data/game_props.json): the level editor's own collection and what map makers use.</summary>
    static System.Collections.Generic.IEnumerable<Prefab> GameProps()
    {
        const string file = "res://data/game_props.json";
        if (!FileAccess.FileExists(file)) yield break;
        foreach (var v in Json.ParseString(FileAccess.GetFileAsString(file)).AsGodotDictionary()["props"].AsGodotArray())
        {
            var d = v.AsGodotDictionary();
            Vector3 At(string k) { var a = d[k].AsGodotArray(); return new Vector3((float)a[0], (float)a[1], (float)a[2]); }
            var lo = At("min"); var hi = At("max");
            string id = d["id"].AsString();
            yield return new Prefab(id, d["name"].AsString(), d["group"].AsString(), PrefabKind.Game, System.Enum.Parse<PrefabShape>(d["shape"].AsString()),
                                    (hi - lo).Max(new Vector3(1, 1, 1)), Hint: d["hint"].AsString(), Color: Godot.Color.FromHtml(d["color"].AsString()))
                { Offset = (lo + hi) / 2, Measured = true, GameMesh = d["mesh"].AsString(), Advanced = d.ContainsKey("advanced") };
        }
    }

    /// <summary>The water source's settings as the game stores them (Volume, Mode, Edge as in the game's own default).</summary>
    static System.Collections.Generic.Dictionary<string, double> WaterSettings(double intensity, double velocityX) => new()
    {
        ["Intensity"] = intensity, ["VelocityX"] = velocityX, ["VelocityY"] = 0, ["Duration"] = -1, ["DelayAtStart"] = 0,
        ["Edge"] = 10, ["Volume"] = 2, ["Mode"] = 0,
    };

    /// <summary>Flood inflow: the water source in Mode 1 (Set) holds its round area at Intensity (tested in game:
    /// 1 kept it dry, 150 flooded the surroundings).</summary>
    static System.Collections.Generic.Dictionary<string, double> InflowSettings(double level) => new()
    {
        ["Intensity"] = level, ["VelocityX"] = 0, ["VelocityY"] = 0, ["Duration"] = -1, ["DelayAtStart"] = 0,
        ["Edge"] = 10, ["Volume"] = 1, ["Mode"] = 1,
    };

    /// <summary>A setting's name for the properties panel (the game's own names are keys).</summary>
    public static string SettingName(string key, bool holds = false) => key switch
    {
        "Intensity" => holds ? "Water level (cm)" : "Strength", "Raise" => "Lift of the box (cm)",
        "VelocityX" => "Push forward", "VelocityY" => "Push sideways", "Duration" => "Runs for (s)", "DelayAtStart" => "Starts after (s)",
        "BreachTime" => "Breaks after (s)", "TargetHeight" => "Target (cm)", "FluxMultiplier" => "Strength", "TraceRadius" => "Radius (cm)", "GrowTime" => "Grow time (s)", "MudCount" => "Mud amount",
        _ => key,
    };

    /// <summary>The numbers a setting's field takes (UX round 5: anything went).</summary>
    public static (double Least, double Most) SettingLimits(string key, bool holds = false) => key switch
    {
        "Intensity" => holds ? (0, 10000) : (-1000, 1000),
        "Duration" => (-1, 86400), "DelayAtStart" or "BreachTime" => (0, 86400),
        "TargetHeight" or "Raise" => (0, 10000), "Edge" => (0, 1000), "Volume" => (0, 10), "Mode" => (0, 2),
        "FluxMultiplier" => (0, 100000), "TraceRadius" => (1, 2000), "Cover" => (0, 1), "GrowTime" => (0, 100000), "MudCount" => (1, 10000),
        _ => (-100000, 100000),
    };

    /// <summary>Short explanation of a setting for the properties panel.</summary>
    public static string SettingHint(string key, bool holds = false) => key switch
    {
        "Intensity" => holds ? "how high the water stands around it" : "how much water (2 = steady, below 0 takes water away)",
        "VelocityX" => "makes water spikes in the game; 0 takes it out",
        "VelocityY" => "makes water spikes in the game; 0 takes it out",
        "Duration" => "-1 = forever",
        "DelayAtStart" => "0 = from the start",
        "Edge" => "softness of the edge",
        "Volume" => "game value (1 or 2 seen; effect unknown)",
        "Mode" => "0 add water, 1 hold a level, 2 adjust (untested)",
        "BreachTime" => "seconds until the dam breaks",
        "TargetHeight" => "goal: water depth in cm to get down to",
        "Raise" => "cm between the ground and the goal box (a thin film pumps badly)",
        "FluxMultiplier" => "strength (100 by default)",
        "TraceRadius" => "radius in cm (40 by default)",
        "MudLift" => "cm the mud sits over the ground (editor setting, not a game value)",
        "Cover" => "1 = a game grate under the mud, 0 = none (editor setting)",
        "GrowTime" => "seconds per step the cleared mud grows back (game default 10; Eldwick 3.5; 100000 = stays open)",
        "MudCount" => "how much mud the player has to clear (game default 100; Eldwick uses 170)",
        _ => "",
    };

    /// <summary>Ladder: dirt balls r 30 cm sticking out 65 cm, 110 cm apart
    /// left/right, first top at 1.3 m, then every 1.8 m.</summary>
    public const float ClimbBallR = 30, ClimbOut = 65, ClimbHalf = 55, ClimbFirst = 130, ClimbStep = 180, ClimbCore = 70;
    /// <summary>Climb rungs helper: the same balls as the ladder (diameter, first top, step).</summary>
    public const float RungStep = ClimbStep, RungFirst = ClimbFirst, RungWidth = 2 * ClimbBallR;

    /// <summary>The prefab menu's groups by what they are for, under a heading each (PO 2026-12-22: the "More ..." groups split
    /// things that belong together, e.g. the tools).</summary>
    public static readonly (string Heading, string[] Groups)[] Sections =
    {
        ("SHAPE THE LEVEL", new[] { "Build", "Dirt", "Water" }),
        ("PLAY", new[] { "Start & goal", "Hand tools", "Pumps & power", "Helpers" }),
        ("SCENERY", new[] { "Lights", "Street & site", "Furniture & props", "Nature", "Vehicles", "Farm" }),
    };
    public static readonly string[] Groups = Sections.SelectMany(s => s.Groups).ToArray();
    /// <summary>Building pieces take a material (and the Paint tool); nothing else does.</summary>
    public const string PaintGroup = "Build";

    /// <summary>What the prefab menu offers: every group's prefabs, the advanced variants only when asked (never legacy prefabs).</summary>
    public static System.Collections.Generic.IEnumerable<Prefab> Menu(bool advanced) =>
        All.Where(p => !p.Legacy && (advanced || !p.Advanced)).Concat(Paks.PakLibrary.Prefabs());

    static readonly System.Collections.Generic.Dictionary<string, Prefab> _byId = All.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());

    /// <summary>A prefab by id: the catalogue, or a model from the pak library ("pak:Plugin:/Plugin/Dir/SM_X").</summary>
    public static Prefab Get(string id) => id == null ? null : _byId.TryGetValue(id, out var p) ? p : Paks.PakLibrary.Get(id);

    public static Color ColorOf(Prefab p) => p.Kind switch
    {
        PrefabKind.PlayerStart => new Color(0.30f, 0.65f, 0.95f),
        PrefabKind.TruckSpawn => new Color(0.95f, 0.62f, 0.20f),
        PrefabKind.DirtArea or PrefabKind.DirtSphere or PrefabKind.DirtColumn => new Color(0.45f, 0.33f, 0.22f),
        PrefabKind.Game or PrefabKind.Goal or PrefabKind.WaterFill or PrefabKind.Pak => p.Color ?? Steel,
        _ => Material(p.Material).Color,
    };
}
