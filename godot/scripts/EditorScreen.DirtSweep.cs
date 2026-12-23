using System;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The dirt rectangle tools (Dirt, DirtColumn): the swept area from the start to the far corner.</summary>
public partial class EditorScreen
{
    /// <summary>Dirt sweep: the far corner, like the water box: the aimed surface when closer than 5 m, else the point
    /// 5 m ahead along the cursor ray (so it also works aiming at the sky or far away).</summary>
    Vector2I? _dragStartCorner;   // with Snap: the sweep runs from spike to spike (voxel corners), not from cell to cell

    /// <summary>The dirt being swept from the start to where the cursor reaches (DirtReach); with Snap from the start
    /// spike to the spike nearest the far corner.</summary>
    DirtAreas.Area SweptDirt(Vector2 screen)
    {
        var p = DirtReach(screen);
        _dirtCornerZ = p.Y * 100;
        if (_dragStartCorner is Vector2I c0) { var (a, b) = CornerCells(c0, CornerOf(p)); return MakeDirt(a, b); }
        return MakeDirt(_dragStart.Value, DirtAreas.VoxelAt(p));
    }
    /// <summary>The dirt sweep's far corner: the aimed surface when it is closer than the dirt reach (setting, 40 m), else the point 5 m ahead
    /// along the cursor ray, so looking over the ground (or up) raises the dirt to that height (Godot coordinates). The
    /// water box follows the aimed ground at any distance instead (WaterReach).</summary>
    Vector3 DirtReach(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        return Aim(screen, AimKind.Solid, AimKind.None, Settings.DirtReachM)?.Position ?? from + dir * WaterReachM;
    }
    DirtAreas.Area? _sweptDirt;   // the sweep's current area (crosshair hint)
    double _dirtCornerZ = double.NaN;
    double _dirtWheelRaise = double.NaN;   // uu: the height set with the wheel during this sweep (NaN: not used)   // uu: height of the sweep's far corner (the dirt rises to it, like water)

    /// <summary>A dirt rectangle for the current tool: flat area, or quick-to-dig columns of the chosen height.</summary>
    DirtAreas.Area MakeDirt(Vector2I a, Vector2I b)
    {
        var area = DirtAreas.MakeArea(a, b);
        if (_tool == Tool.DirtColumn) area = area with { Column = true };   // a block: straight sides, digs away quickly
        // the top rises to the far corner's height when that is higher than the usual 0.5 m (fly up while sweeping)
        double baseUu = _dirt.SurfaceUu(a.X, a.Y);
        double limit = Formats.GameUnits.MaxTopZ - baseUu;
        // the wheel's height while sweeping, else (or when flying up reaches higher) the far corner's height
        double raise = double.IsNaN(_dirtCornerZ) ? double.NaN : _dirtCornerZ - baseUu;
        if (!double.IsNaN(_dirtWheelRaise)) return area with { Raise = Math.Min(double.IsNaN(raise) ? _dirtWheelRaise : Math.Max(raise, _dirtWheelRaise), limit) };
        if (double.IsNaN(raise)) return area;
        return raise > _dirt.RaiseUu ? area with { Raise = Math.Min(raise, limit) } : area;
    }
}
