namespace DrainSimMapEditor;

/// <summary>The level editor's base worlds (BP_EditorStreamLevelLoader "Level"), with names and short notes for the menus.</summary>
public static class BaseWorlds
{
    /// <summary>Flat all over: between two such worlds everything can move with the ground.</summary>
    public static bool IsFlat(int level) => level is 0 or 1;

    public record Info(int Level, string Name, string Note)
    {
        /// <summary>The game draws trees on this world (fixed spots); the editor draws simple stand-ins (LandscapeTrees).</summary>
        public bool HasTrees => Level is 3 or 7;
    }

    public static readonly Info[] All =
    {
        new(0, "Blank", "No landscape, just the flat dirt square."),
        new(1, "Flat grass", "Flat grass terrain."),
        new(2, "Grass hills", "Grass and hills with some elevation."),
        new(3, "Grass hills with trees", "Like Grass hills, with trees around."),
        new(4, "High hills", "More elevation, no trees."),
        new(5, "Rough hills", "Coarse hills, a bit flatter."),
        new(6, "Basin", "A big grass basin, like a meteor crater."),
        new(7, "Basin with trees", "The basin, with trees around."),
    };

    public static Info Get(int level) => level >= 0 && level < All.Length ? All[level] : All[0];

    /// <summary>Preview image rendered by the editor itself (see docs/handoff.md).</summary>
    public static string PreviewPath(int level) => $"res://data/previews/level{level}.jpg";

    /// <summary>Relief map from the height data, play area outlined (none for the blank world).</summary>
    public static string MapPath(int level) => level > 0 ? $"res://data/previews/level{level}_map.png" : null;
}
