using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Goal areas: a pillar in the middle of a selected goal and a plane at its target water depth; drag
/// the plane's handle up and down to set TargetHeight. Placed on dirt, a goal's bottom clears the highest dirt under it.
/// </summary>
public partial class EditorScreen
{
    Vector2? _goalHandleScreen;
    bool _goalHot, _goalDrag;
    double _goalStartTarget;
    Vector2 _goalAcc, _goalDragDir;

    PlacedObject GoalSelected => _objects.Selected.Count == 1 && _objects.Selected.First().Prefab?.Kind == PrefabKind.Goal ? _objects.Selected.First() : null;
    static double TargetOf(PlacedObject g) => g.Settings != null && g.Settings.TryGetValue("TargetHeight", out var t) ? t : 5;
    /// <summary>The middle of the goal box's bottom face (the box is lifted by Raise above its pivot).</summary>
    static Vector3 BoxBottom(PlacedObject g) => g.Position + new Vector3(0, 0, (float)RaiseOf(g));

    static double RaiseOf(PlacedObject g) => g.Settings != null && g.Settings.TryGetValue("Raise", out var r) ? r : 30;

    /// <summary>Drawn into the gizmo mesh as its own surface.</summary>
    void DrawGoalTarget()
    {
        _goalHandleScreen = null;
        var g = GoalSelected;
        if (g == null || _tool is Tool.Place or Tool.Water || ToolMenusOpen || Behind(g.Position)) { _goalHot = false; return; }
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        // inside the goal box (the plane showed below the box): measured from the box's bottom
        var basePos = BoxBottom(g);
        float top = g.Size.Z;
        var level = basePos + new Vector3(0, 0, (float)Math.Min(TargetOf(g), g.Size.Z));
        float wpp = WorldPerPixel(G(basePos));
        var cam = _camera.GlobalPosition;
        // the pillar, from the ground to the top of the goal box
        Line(G(basePos), G(basePos + new Vector3(0, 0, top)), 4 * wpp, new Color(1, 1, 1, 0.9f), cam);
        // the target plane over the goal's footprint
        var (ax, ay, _) = g.UnrealAxes();
        float hx = g.Size.X / 2, hy = g.Size.Y / 2;
        var c0 = G(level - ax * hx - ay * hy); var c1 = G(level + ax * hx - ay * hy); var c2 = G(level + ax * hx + ay * hy); var c3 = G(level - ax * hx + ay * hy);
        var plane = new Color(1f, 0.85f, 0.25f, _goalHot || _goalDrag ? 0.45f : 0.28f);
        Tri(c0, c1, c2, plane); Tri(c0, c2, c3, plane);
        var rim = new Color(1f, 0.85f, 0.25f, 0.95f);
        Line(c0, c1, 3 * wpp, rim, cam); Line(c1, c2, 3 * wpp, rim, cam); Line(c2, c3, 3 * wpp, rim, cam); Line(c3, c0, 3 * wpp, rim, cam);
        // the handle where the plane meets the pillar
        Cube(G(level), 9 * wpp * (_goalHot || _goalDrag ? 1.4f : 1f), _goalHot || _goalDrag ? HotColor : new Color(1f, 0.85f, 0.25f));
        _gizmoMesh.SurfaceEnd();
        _goalHandleScreen = Screen(level);
        if (!_goalDrag) _goalHot = AimPoint().DistanceTo(_goalHandleScreen.Value) < 18;
    }

    bool StartGoalDrag()
    {
        if (!_goalHot || GoalSelected is not PlacedObject g) return false;
        Remember();
        _goalDrag = true;
        _goalAcc = Vector2.Zero;
        _goalStartTarget = TargetOf(g);
        var level = BoxBottom(g) + new Vector3(0, 0, (float)_goalStartTarget);
        _goalDragDir = (Screen(level + new Vector3(0, 0, 100)) - Screen(level)) / 100;   // pixels per cm upwards
        _camera.InputEnabled = false;
        return true;
    }

    void FeedGoalDrag(Vector2 relative)
    {
        var g = GoalSelected;
        if (g == null) return;
        _goalAcc += relative;
        float dl = _goalDragDir.LengthSquared();
        if (dl < 1e-6f) return;
        double t = _goalStartTarget + _goalAcc.Dot(_goalDragDir) / dl;
        if (_snap) t = Math.Round(t / 5) * 5;
        t = Math.Clamp(t, 0, g.Size.Z);   // the plane stays inside the box
        g.Settings ??= new();
        g.Settings["TargetHeight"] = t;
        _crosshair.Hint = $"Goal: drain the water down to {t:0} cm";
        SyncGoalField(t);
    }

    void EndGoalDrag()
    {
        _goalDrag = false;
        _camera.InputEnabled = !ToolMenusOpen;
        UpdateProps();
        ObjectsChanged();
    }

    void SyncGoalField(double t)
    {
        foreach (var n in _props.FindChildren("*", "SpinBox", true, false))
            if (n is SpinBox sb && sb.TooltipText == Prefabs.SettingHint("TargetHeight")) sb.SetValueNoSignal(t);
    }

    /// <summary>A goal placed on dirt: its bottom goes above the highest dirt under its footprint, plus the dirt lift the
    /// game adds (on a mound the box sank into the dirt).</summary>
    void LiftGoalOverDirt(PlacedObject g)
    {
        var (ax, ay, _) = g.UnrealAxes();
        float hx = g.Size.X / 2, hy = g.Size.Y / 2;
        double high = double.MinValue;
        for (float u = -1; u <= 1.001f; u += 0.25f)
        for (float v = -1; v <= 1.001f; v += 0.25f)
        {
            var p = g.Position + ax * (u * hx) + ay * (v * hy);
            high = Math.Max(high, _dirt.SurfaceUu((int)Math.Floor(p.X / Formats.GameUnits.Voxel), (int)Math.Floor(p.Y / Formats.GameUnits.Voxel)));
        }
        double bottom = high + Formats.GameUnits.DirtLift * Formats.GameUnits.Voxel + 5;   // 5 cm over the game's dirt
        if (g.Position.Z < bottom) g.Position = g.Position with { Z = (float)bottom };
    }
}
