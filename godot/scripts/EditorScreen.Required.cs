using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// The three things every level needs (they must not be missed): player start, truck spawn and goal
/// area. A "Level needs" bar at the top centre shows each one with its icon, ticked when placed. Clicking (hold Alt) a
/// missing one takes it in hand, a placed one flies the camera there. Placed ones get a tall light beam in the 3D view.
/// </summary>
public partial class EditorScreen
{
    static readonly (string Id, string Name)[] Required = { ("player_start", "Player start"), ("truck_spawn", "Truck spawn"), ("goal_area", "Goal area") };
    /// <summary>What counts as water for the level: standing water, a water source or a flood inflow (the broken pipe /
    /// faucet does not pour in game).</summary>
    static readonly string[] WaterIds = { "water_source", "flood_inflow" };
    /// <summary>The needs not met yet, each with why the level needs it (for the test slot hint).</summary>
    System.Collections.Generic.List<string> MissingNeeds()
    {
        var why = new System.Collections.Generic.Dictionary<string, string>
        {
            ["player_start"] = "Player start: where you appear. Without it you start somewhere on the map, maybe far away or inside something.",
            ["truck_spawn"] = "Truck spawn: the van with the pump and all tools. Without it you have nothing to drain with.",
            ["goal_area"] = "Goal area: the mission is won when the water in it is drained. Without it the level can never be finished.",
        };
        var list = Required.Where(r => !_objects.Objects.Any(o => o.PrefabId == r.Id)).Select(r => why[r.Id]).ToList();
        if (!HasWater()) list.Add("Water: standing water, a water source or a flood inflow. Without it there is nothing to drain (the broken pipe does not pour in game).");
        return list;
    }

    bool HasWater() => _water.Bodies.Count > 0 || _objects.Objects.Any(o => WaterIds.Contains(o.PrefabId));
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
        _needsBar = HBox(8);
        panel.AddChild(_needsBar);
        _beacons = new Node3D { Name = "Beacons" };
        AddChild(_beacons);
        UpdateRequired();
    }

    /// <summary>The "Needs" bar, compact: a small chip per need (icon, short name, tick when done). A done chip flies the
    /// camera there, a missing one takes it in hand; the full text is in the tooltip.</summary>
    void UpdateRequired()
    {
        if (_needsBar == null) return;
        foreach (var c in _needsBar.GetChildren()) { _needsBar.RemoveChild(c); c.QueueFree(); }
        var title = Lbl("NEEDS", "HeaderSmall");
        title.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        title.AddThemeFontSizeOverride("font_size", 13);
        _needsBar.AddChild(title);
        void Chip(Prefab p, string shortName, string tip, bool done, System.Action pressed)
        {
            var b = new Button { FocusMode = Control.FocusModeEnum.None, Text = (done ? "✓ " : "") + shortName, TooltipText = tip,
                                 Icon = null, Flat = false };
            b.AddThemeFontSizeOverride("font_size", 14);
            b.AddThemeColorOverride("font_color", done ? UiTheme.Ok : UiTheme.Warning);
            b.AddThemeColorOverride("font_hover_color", (done ? UiTheme.Ok : UiTheme.Warning).Lightened(0.3f));
            var col = done ? UiTheme.Ok : UiTheme.Warning;
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(col with { A = done ? 0.08f : 0.15f }, col with { A = 0.6f }, 5, 1, 6, 2));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(col with { A = 0.22f }, col, 5, 1, 6, 2));
            var row = HBox(2);
            row.AddChild(new PrefabIcon(p, 20) { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
            row.AddChild(b);
            b.Pressed += pressed;
            _needsBar.AddChild(row);
        }
        foreach (var (id, name) in Required)
        {
            var p = Prefabs.Get(id);
            var placed = _objects.Objects.FirstOrDefault(o => o.PrefabId == id);
            Chip(p, name.Split(' ')[0], placed != null ? $"{name} placed: click (hold Alt) to fly there" : $"Missing: click (hold Alt) to take a {name} in hand",
                 placed != null, placed != null ? () => FlyTo(placed) : () => Hold(p));
        }
        {   // water: standing water, a water source or a flood inflow
            var src = _objects.Objects.FirstOrDefault(o => WaterIds.Contains(o.PrefabId));
            bool done = HasWater();
            var p = Prefabs.Get("water_source");
            Chip(p, "Water", done ? "Water placed (standing water, a water source or a flood inflow)" + (src != null ? ": click to fly to the source" : "")
                                  : "Missing water: add standing water, a water source or a flood inflow (the broken pipe does not pour in game). Click to take a water source in hand",
                 done, done ? () => { if (src != null) FlyTo(src); } : () => Hold(p));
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

    /// <summary>Over each placed required object: a thin beam fading upwards (seen from far away), a floating diamond
    /// that bobs and turns just above it, and a soft ring on the ground around it. Editor only.</summary>
    void UpdateBeacons()
    {
        foreach (var c in _beacons.GetChildren()) c.QueueFree();
        foreach (var (id, _) in Required)
            foreach (var o in _objects.Objects.Where(x => x.PrefabId == id))
            {
                var col = id switch { "player_start" => new Color(0.30f, 0.65f, 0.95f), "truck_spawn" => new Color(0.95f, 0.62f, 0.20f), _ => new Color(0.3f, 0.95f, 0.5f) };
                float radius = Mathf.Max(o.Size.X, o.Size.Y) / 200 * 0.75f;
                var ground = WorldCoords.FromUnreal(o.Position.X, o.Position.Y, o.Position.Z - o.HalfHeightUu());   // the pivot may be centre or feet
                var top = ground + Vector3.Up * (o.Size.Z / 100 + 0.6f);
                var marker = new Node3D();
                _beacons.AddChild(marker);
                marker.GlobalPosition = top;
                MeshInstance3D Add(Mesh mesh, Shader shader, Vector3 at)
                {
                    var mat = new ShaderMaterial { Shader = shader };
                    mat.SetShaderParameter("col", col);
                    var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = at,
                        Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                    marker.AddChild(mi);
                    return mi;
                }
                Add(new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.07f, Height = 30, RadialSegments = 10, CapTop = false, CapBottom = false },
                    BeamShader, Vector3.Up * 15.6f);
                Add(new SphereMesh { Radius = 0.22f, Height = 0.6f, RadialSegments = 4, Rings = 2 }, DiamondShader, Vector3.Up * 0.3f);
                Add(new PlaneMesh { Size = new Vector2(radius * 2 + 1, radius * 2 + 1) }, RingShader, ground - top + Vector3.Up * 0.09f)
                    .SetInstanceShaderParameter("ring", radius / (radius + 0.5f));
            }
    }

    static Shader _beam, _diamond, _ring;
    static Shader BeamShader => _beam ??= new Shader { Code = @"shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;
uniform vec4 col : source_color;
void fragment() {
    float h = UV.y;                                            // 0 top, 1 bottom
    float edge = pow(abs(dot(NORMAL, VIEW)), 1.5);              // soft sides
    ALBEDO = col.rgb * 1.3;
    ALPHA = edge * pow(h, 1.6) * 0.75;
}" };
    static Shader DiamondShader => _diamond ??= new Shader { Code = @"shader_type spatial;
render_mode unshaded, shadows_disabled, fog_disabled;
uniform vec4 col : source_color;
void vertex() {
    float a = TIME * 1.2;
    VERTEX.xz = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * VERTEX.xz;
    VERTEX.y += sin(TIME * 2.0) * 0.08;
}
void fragment() {
    float rim = 1.0 - abs(dot(NORMAL, VIEW));
    ALBEDO = mix(col.rgb, vec3(1.0), 0.25 + rim * 0.5);
}" };
    static Shader RingShader => _ring ??= new Shader { Code = @"shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;
uniform vec4 col : source_color;
instance uniform float ring = 0.8;
void fragment() {
    float r = length(UV - 0.5) * 2.0;
    float band = smoothstep(ring - 0.08, ring, r) * (1.0 - smoothstep(ring, ring + 0.06, r));
    float pulse = 0.75 + 0.25 * sin(TIME * 2.5);
    float glow = smoothstep(ring, 0.0, r) * 0.12;
    ALBEDO = col.rgb;
    ALPHA = (band * 0.9 * pulse + glow) * step(r, 1.0);
}" };
}
