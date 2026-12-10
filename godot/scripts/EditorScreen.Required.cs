using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// The three things every level needs (feedback round 2: they must not be missed): player start, truck spawn and goal
/// area. A "Level needs" bar at the top centre shows each one with its icon, ticked when placed. Clicking (hold Alt) a
/// missing one takes it in hand, a placed one flies the camera there. Placed ones get a tall light beam in the 3D view.
/// </summary>
public partial class EditorScreen
{
    static readonly (string Id, string Name)[] Required = { ("player_start", "Player start"), ("truck_spawn", "Truck spawn"), ("goal_area", "Goal area") };
    HBoxContainer _needsBar;
    PanelContainer _needsPanel;
    Node3D _beacons;

    void BuildRequired()
    {
        var panel = new PanelContainer { ThemeTypeVariation = "Overlay" };
        _needsPanel = panel;
        // right of the top-left panel (centred, it overlapped that panel on 125% screens)
        void Place() => panel.Position = new Vector2(_topLeft.Position.X + _topLeft.Size.X + 14, 14);
        _topLeft.Resized += Place;
        Place();
        _hud.AddChild(panel);
        _needsBar = HBox(6);
        panel.AddChild(_needsBar);
        _beacons = new Node3D { Name = "Beacons" };
        AddChild(_beacons);
        UpdateRequired();
    }

    void UpdateRequired()
    {
        if (_needsBar == null) return;
        foreach (var c in _needsBar.GetChildren()) { _needsBar.RemoveChild(c); c.QueueFree(); }
        var title = Lbl("NEEDS", "HeaderSmall");
        title.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _needsBar.AddChild(title);
        foreach (var (id, name) in Required)
        {
            var p = Prefabs.Get(id);
            var placed = _objects.Objects.FirstOrDefault(o => o.PrefabId == id);
            var b = new Button { FocusMode = Control.FocusModeEnum.None, Flat = false, Text = (placed != null ? "✓  " : "") + name,
                                 TooltipText = placed != null ? $"{name} placed: click (hold Alt) to fly there" : $"Missing: click (hold Alt) to take a {name} in hand",
                                 IconAlignment = HorizontalAlignment.Left, ExpandIcon = false };
            b.AddThemeColorOverride("font_color", placed != null ? UiTheme.Ok : UiTheme.Warning);
            b.AddThemeColorOverride("font_hover_color", placed != null ? UiTheme.Ok.Lightened(0.3f) : UiTheme.Warning.Lightened(0.3f));
            if (placed == null)
                b.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Warning with { A = 0.15f }, UiTheme.Warning, 6, 2, 12, 6));
            var icon = new PrefabIcon(p, 26) { MouseFilter = Control.MouseFilterEnum.Ignore };
            var row = HBox(6);
            row.AddChild(icon);
            row.AddChild(b);
            if (placed != null) b.Pressed += () => FlyTo(placed);
            else b.Pressed += () => Hold(p);
            _needsBar.AddChild(row);
        }
        UpdateBeacons();
        // a hand-placed container keeps its widest size: shrink it to its content again (it grew over the key list)
        Callable.From(() => { if (IsInstanceValid(_needsPanel)) _needsPanel.Size = Vector2.Zero; }).CallDeferred();
    }

    void FlyTo(PlacedObject o)
    {
        var target = o.Position;
        _camera.SetWalking(false);
        _camera.Set(WorldCoords.FromUnreal(target.X - 900, target.Y - 900, target.Z + 700), WorldCoords.YawFromUnreal(45), Mathf.DegToRad(-30));
        _objects.SetSelection(new[] { o });
        UpdateProps();
    }

    /// <summary>A tall see-through light beam over each placed required object, so they are easy to find.</summary>
    void UpdateBeacons()
    {
        foreach (var c in _beacons.GetChildren()) c.QueueFree();
        foreach (var (id, _) in Required)
            foreach (var o in _objects.Objects.Where(x => x.PrefabId == id))
            {
                var col = id switch { "player_start" => new Color(0.30f, 0.65f, 0.95f), "truck_spawn" => new Color(0.95f, 0.62f, 0.20f), _ => new Color(0.3f, 0.95f, 0.5f) };
                var beam = new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.35f, Height = 40, RadialSegments = 12 },
                    Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = col with { A = 0.35f }, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DisableFog = true,
                    },
                };
                _beacons.AddChild(beam);
                beam.GlobalPosition = WorldCoords.FromUnreal(o.Position.X, o.Position.Y, o.Position.Z) + Vector3.Up * 20;
            }
    }
}
