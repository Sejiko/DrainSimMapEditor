using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>Where the dirt balls of climb rungs and ladders sit.</summary>
public partial class ObjectLayer
{
    /// <summary>Climb rungs: the heights (uu above the zone's bottom) of the ledges' tops: RungFirst, then every RungStep, and one at the top.</summary>
    public static System.Collections.Generic.List<float> RungHeights(float height)
    {
        var list = new List<float>();
        for (float h = Prefabs.RungFirst; h < height - 30; h += Prefabs.RungStep) list.Add(h);
        list.Add(height);
        return list;
    }

    /// <summary>Ladder: the dirt balls on its +Y face as (across along X, top height above the bottom), uu.</summary>
    public static System.Collections.Generic.List<(float Across, float Top)> LadderBalls(float height)
    {
        var list = new List<(float, float)>();
        int k = 0;
        for (float h = Prefabs.ClimbFirst; h <= height + 0.5f; h += Prefabs.ClimbStep) list.Add(((k++ % 2 == 0 ? -1 : 1) * Prefabs.ClimbHalf, h));
        return list;
    }

    /// <summary>
    /// Climb rungs: the ledges alternate between the left and the right edge of the helper, so the ledge
    /// above the one the player stands on is beside the player's head, not over it (the player is 1.8 m tall and climbs at
    /// most about 1.6 m). Each ledge: top height, centre across the helper (uu along its Y), width.
    /// </summary>
    public static System.Collections.Generic.List<(float Height, float Across, float Width)> RungLayout(float width, float height)
    {
        float w = Mathf.Min(Prefabs.RungWidth, width / 2);   // ball diameter; balls at the edges (170 wide: centres 1.1 m apart, like the ladder)
        float across = width / 2 - w / 2;
        var list = new List<(float, float, float)>();
        int k = 0;
        foreach (float h in RungHeights(height)) list.Add((h, (k++ % 2 == 0 ? -1 : 1) * across, w));
        return list;
    }
}
