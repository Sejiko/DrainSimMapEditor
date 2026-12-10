using System;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Water grid (feedback round 10): the game's water runs on a 15.36 cm pixel grid (pixel edges at multiples of 15.36 uu).
/// Played in game: a basin whose wall faces lie on that grid starts calm; half a pixel off, water runs over the walls at
/// the start; turned 45° it is worst. With Snap on, water-blocking building pieces turned in 90° steps get their edges on
/// that grid and their width and length in whole grid steps. Turned pieces are left as they are (Finish level warns).
/// </summary>
public partial class EditorScreen
{
    static float WaterGrid => (float)GameUnits.CapturePixel;

    /// <summary>A building piece that holds water, standing upright and turned in 90° steps.</summary>
    static bool OnWaterGridShape(PlacedObject o) =>
        o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater && Mathf.Abs(o.Pitch) < 0.01f && Mathf.Abs(o.Roll) < 0.01f
        && Mathf.Abs(Mathf.Wrap(o.Yaw, -45, 45)) < 0.01f;

    /// <summary>Width along world X and Y (uu), with the size axes swapped for 90° / 270° turns.</summary>
    static (float X, float Y, bool Swap) WorldFootprint(PlacedObject o)
    {
        bool swap = Mathf.PosMod(Mathf.RoundToInt(o.Yaw / 90f), 2) == 1;
        return swap ? (o.Size.Y, o.Size.X, true) : (o.Size.X, o.Size.Y, false);
    }

    /// <summary>With Snap on: put the piece's edges on the water grid (and its width / length in whole grid steps when
    /// `size` is set). Returns false for pieces it leaves alone.</summary>
    bool AlignToWaterGrid(PlacedObject o, bool size)
    {
        if (!_snap || !OnWaterGridShape(o)) return false;
        float g = WaterGrid;
        var (sx, sy, swap) = WorldFootprint(o);
        if (size)
        {
            sx = Mathf.Max(g, Mathf.Round(sx / g) * g);
            sy = Mathf.Max(g, Mathf.Round(sy / g) * g);
            o.Size = swap ? new Vector3(sy, sx, o.Size.Z) : new Vector3(sx, sy, o.Size.Z);
        }
        var c = o.Position;
        float x0 = Mathf.Round((c.X - sx / 2) / g) * g, y0 = Mathf.Round((c.Y - sy / 2) / g) * g;
        o.Position = new Vector3(x0 + sx / 2, y0 + sy / 2, c.Z);
        return true;
    }

    /// <summary>Whether a piece's edges lie on the water grid (within 1 uu) and its turn is a 90° step.</summary>
    static bool OnWaterGrid(PlacedObject o)
    {
        if (!OnWaterGridShape(o)) return false;
        float g = WaterGrid;
        var (sx, sy, _) = WorldFootprint(o);
        bool On(float v) => Mathf.Abs(v - Mathf.Round(v / g) * g) < 1f;
        return On(o.Position.X - sx / 2) && On(o.Position.X + sx / 2) && On(o.Position.Y - sy / 2) && On(o.Position.Y + sy / 2);
    }
}
