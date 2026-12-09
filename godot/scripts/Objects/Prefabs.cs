using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

public enum PrefabKind { Mesh, PlayerStart, TruckSpawn, DirtTool }
public enum PrefabShape { Box, Cylinder, Sphere, Capsule, Truck, None }

/// <summary>A material the game's level editor offers, with the colour the editor draws it in (a lookalike, not the texture).</summary>
public record GameMaterial(string Id, string Name, string Path, Color Color);

/// <summary>
/// Something the user can place. Mesh prefabs export as the game's StaticMeshActor with one of the level editor's basic
/// shapes (100 uu, centred pivot); `Size` is the default size in uu (Unreal X = length, Y = width, Z = height).
/// </summary>
public record Prefab(string Id, string Name, string Group, PrefabKind Kind, PrefabShape Shape, Vector3 Size,
                     string Material = "concrete", bool BlocksWater = true, bool Unique = false, string Hint = "")
{
    public string MeshPath => Shape switch
    {
        PrefabShape.Cylinder => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cylinder.SM_Cylinder'",
        PrefabShape.Sphere => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Sphere.SM_sphere'",
        _ => "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cube.SM_Cube'",
    };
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

    public static readonly Prefab[] All =
    {
        new("wall", "Wall", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 30, 300), Hint: "4 m long, 3 m high"),
        new("floor", "Floor", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 400, 20), Hint: "4 x 4 m slab"),
        new("block", "Block", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(100, 100, 100), Hint: "1 m cube"),
        new("ramp", "Ramp", "Building", PrefabKind.Mesh, PrefabShape.Box, new Vector3(400, 200, 20), Hint: "tilt it with the rotate tool"),
        new("pillar", "Pillar", "Building", PrefabKind.Mesh, PrefabShape.Cylinder, new Vector3(50, 50, 300), Hint: "3 m high"),
        new("pipe", "Pipe section", "Building", PrefabKind.Mesh, PrefabShape.Cylinder, new Vector3(100, 100, 400), "grey", Hint: "lay it down with the rotate tool"),
        new("ball", "Ball", "Building", PrefabKind.Mesh, PrefabShape.Sphere, new Vector3(100, 100, 100), "white", Hint: "1 m"),
        new("dirt", "Dirt area", "Dirt", PrefabKind.DirtTool, PrefabShape.None, Vector3.Zero, Hint: "hold left and sweep over the ground"),
        new("player_start", "Player start", "Spawns", PrefabKind.PlayerStart, PrefabShape.Capsule, new Vector3(70, 70, 180), Unique: true, Hint: "where the player appears"),
        new("truck_spawn", "Truck spawn", "Spawns", PrefabKind.TruckSpawn, PrefabShape.Truck, new Vector3(600, 260, 300), Unique: true, Hint: "where the truck and tools appear"),
    };

    public static readonly string[] Groups = { "Building", "Dirt", "Spawns" };

    public static Prefab Get(string id) => All.FirstOrDefault(p => p.Id == id);
}
