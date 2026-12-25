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
        if (_dirtFar is Vector3 last)   // begun on ground beyond the reach: the aimed ground at any distance (one click made a block 40 m wide and 32 m high)
        {
            if (Aim(screen, AimKind.Solid) is AimHit far0) _dirtFar = last = far0.Position;
            return last;
        }
        if (Aim(screen, AimKind.Solid, AimKind.None, Settings.DirtReachM)?.Position is Vector3 hit) return hit;
        // past the red border there is no ground: where the ray comes down to the height the sweep began at, as if it went on
        // (it became the point 5 m ahead: a thin slab metres high)
        if (dir.Y < 0 && _dragStart is Vector2I s && (float)_dirt.SurfaceUu(s.X, s.Y) / 100 is var floor && (floor - from.Y) / dir.Y is var far && far > 0 && far <= Settings.DirtReachM
            && from + dir * far is var on && Mathf.Max(Mathf.Abs(on.X), Mathf.Abs(on.Z)) * 100 >= Formats.GameUnits.HalfWorld - 30) return on;
        return from + dir * WaterReachM;
    }
    Vector3? _dirtFar;   // a sweep that began beyond the reach: the last ground aimed at
    double _sweepUnder;   // uu: how high the dirt under the sweep is (0: bare ground)
    DirtAreas.Area? _sweptDirt;   // the sweep's current area (crosshair hint)
    double _dirtCornerZ = double.NaN;
    double _dirtWheelRaise = double.NaN;   // uu: the height of this sweep when it was set with the wheel or + / - (NaN: the far corner sets it)

    /// <summary>A dirt rectangle for the current tool: flat area, or quick-to-dig columns of the chosen height.</summary>
    DirtAreas.Area MakeDirt(Vector2I a, Vector2I b)
    {
        var area = DirtAreas.MakeArea(a, b);
        if (_tool == Tool.DirtColumn) area = area with { Column = true };   // a block: straight sides, digs away quickly
        // the top rises to the far corner's height when that is higher than the usual 0.5 m (fly up while sweeping),
        // counted from the highest dirt the piece touches (playtest 2: one level top), else from where the sweep starts
        var (top, ground, onDirt) = Under(area);
        var s0 = new Vector2I(Math.Clamp(_dragStart?.X ?? a.X, area.X0, area.X1), Math.Clamp(_dragStart?.Y ?? a.Y, area.Y0, area.Y1));
        double baseUu = onDirt ? top : _dirt.SurfaceUu(s0.X, s0.Y);
        _sweepUnder = onDirt ? top - ground : 0;
        double limit = Formats.GameUnits.MaxTopZ - baseUu;
        // the height set with the wheel, whatever the aim does (round 3, 24); else the far corner's height
        double raise = double.IsNaN(_dirtCornerZ) ? _dirt.RaiseUu : Math.Max(_dirtCornerZ - baseUu, _dirt.RaiseUu);
        double h = Math.Max(10, Math.Min(double.IsNaN(_dirtWheelRaise) ? raise : _dirtWheelRaise, limit));
        return area with { Solid = true, Flat = onDirt, Raise = _sweepUnder + h };
    }

    ((DirtAreas.Area, int, int) Key, (double Top, double Ground, bool OnDirt) Under) _sweepUnderKept;
    /// <summary>What lies under a swept rectangle, kept while it stays the same (asked every frame).</summary>
    (double Top, double Ground, bool OnDirt) Under(DirtAreas.Area a)
    {
        var key = (a, _dirt.Version, _dirt.Areas.Count);
        if (_sweepUnderKept.Key != key) _sweepUnderKept = (key, _dirt.HighestUnderUu(a, _dirt.Areas.Count));
        return _sweepUnderKept.Under;
    }
}
