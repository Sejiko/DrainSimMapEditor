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
    /// <summary>What a missing need means (test slot dialog), wording checked by the product owner. Water is checked
    /// apart: without it DrainSim does not load the level at all.</summary>
    static readonly System.Collections.Generic.Dictionary<string, string> MissingMeans = new()
    {
        ["player_start"] = "is missing, so you start in the middle of the map.",
        ["truck_spawn"] = "is missing, so the van with the pump and tools stands in the middle of the map.",
        ["goal_area"] = "is missing, so the level has nothing to finish.",
    };

    /// <summary>The placeable needs not met yet (water apart).</summary>
    System.Collections.Generic.List<(string Id, string Name)> MissingNeeds() =>
        Required.Where(r => !_objects.Objects.Any(o => o.PrefabId == r.Id)).ToList();

    /// <summary>A dialog in the editor's look: a coloured header (red: blocked, orange: warning), a text, one row per
    /// item with its icon, and the buttons. `cancelText` null: only the OK button.</summary>
    void NeedsDialog(Color tone, string title, string intro, System.Collections.Generic.IEnumerable<(Prefab P, string Bb)> rows, string note,
                     string okText, string cancelText, System.Action onOk)
    {
        AcceptDialog d = cancelText == null ? new AcceptDialog() : new ConfirmationDialog { CancelButtonText = cancelText };
        d.Title = ""; d.OkButtonText = okText; d.Theme = UiTheme.Shared; d.MinSize = new Vector2I(560, 0); d.Borderless = true; d.Transparent = true; d.TransparentBg = true;
        var outer = new PanelContainer();
        outer.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Panel, tone, 14, 2, 0, 0));
        var box = VBox(0);
        outer.AddChild(box);
        var head = new PanelContainer();
        head.AddThemeStyleboxOverride("panel", UiTheme.Box(tone with { A = 0.18f }, null, 12, 0, 18, 12));
        var hrow = HBox(12);
        var mark = Lbl("!"); mark.AddThemeFontSizeOverride("font_size", 26); mark.AddThemeColorOverride("font_color", tone);
        var ht = Lbl(title, "HeaderSmall"); ht.AddThemeFontSizeOverride("font_size", 22); ht.AddThemeColorOverride("font_color", tone);
        ht.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        hrow.AddChild(mark); hrow.AddChild(ht);
        head.AddChild(hrow);
        box.AddChild(head);
        var body = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) body.AddThemeConstantOverride("margin_" + side, 20);
        body.AddThemeConstantOverride("margin_top", 14); body.AddThemeConstantOverride("margin_bottom", 10);
        var col = VBox(12);
        body.AddChild(col);
        box.AddChild(body);
        RichTextLabel Rich(string bb, string color = null)
        {
            var r = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                                        Text = bb, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            r.AddThemeFontSizeOverride("normal_font_size", 17); r.AddThemeFontSizeOverride("bold_font_size", 17);
            if (color != null) r.AddThemeColorOverride("default_color", new Color(color));
            return r;
        }
        if (intro != null) col.AddChild(Rich(intro));
        foreach (var (p, bb) in rows)
        {
            var row = HBox(12);
            row.AddChild(new PrefabIcon(p, 36) { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
            var t = Rich(bb); t.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(t);
            col.AddChild(row);
        }
        if (note != null) col.AddChild(Rich($"[i]{note}[/i]", UiTheme.Muted.ToHtml()));
        // our own rounded buttons, bottom right inside the frame (the dialog's own row is hidden)
        var buttons = HBox(10);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        Button Btn(string text, bool main, System.Action act)
        {
            var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(110, 0) };
            b.AddThemeFontSizeOverride("font_size", 16);
            var bg = main ? tone with { A = 0.25f } : UiTheme.PanelRaised;
            var edge = main ? tone : UiTheme.Border;
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(bg, edge, 14, 2, 18, 7));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(bg.Lightened(0.15f), edge.Lightened(0.2f), 14, 2, 18, 7));
            b.AddThemeStyleboxOverride("pressed", UiTheme.Box(bg.Darkened(0.2f), edge, 14, 2, 18, 7));
            b.AddThemeColorOverride("font_color", main ? tone.Lightened(0.25f) : UiTheme.Text);
            b.Pressed += () => { d.Hide(); d.QueueFree(); act?.Invoke(); };
            buttons.AddChild(b);
            return b;
        }
        if (cancelText != null) Btn(cancelText, false, null);
        Btn(okText, true, onOk);
        col.AddChild(buttons);
        d.AddChild(outer);
        d.GetOkButton().Visible = false;
        d.GetOkButton().GetParent<Control>().Visible = false;   // the whole row, or its height stays as a dark strip
        if (d is ConfirmationDialog cd) cd.GetCancelButton().Visible = false;
        d.Canceled += () => d.QueueFree();   // Esc / closing
        d.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());   // only our own framed panel shows
        _ui.AddChild(d);   // under the UI: DialogOpen() frees the mouse cursor for it
        d.PopupCentered(new Vector2I(580, 10));
        // the wrapped texts know their height only once laid out at the final width: shrink to the content, centre again
        async void Fit()   // (a lambda here would hand Godot its Task: "not supported for conversion to Variant")
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(d)) return;
            d.Size = new Vector2I(580, 10);
            d.ResetSize();
            d.PopupCentered(new Vector2I(580, (int)d.GetContentsMinimumSize().Y));
        }
        Callable.From(Fit).CallDeferred();
    }

    /// <summary>Before the test slot: no water blocks (DrainSim does not load it); missing player start, truck spawn or
    /// goal area warn. True: go on exporting.</summary>
    bool CheckNeedsForTest(System.Action testAnyway)
    {
        if (!HasWater())
        {
            NeedsDialog(UiTheme.Error, "Water is missing",
                "DrainSim only loads a level that has water.\nAdd standing water, a water source or a flood inflow, then test again.",
                new[] { (Prefabs.Get("water_source"), "[b]Water[/b] is missing.") },
                "The broken pipe does not count: it does not pour water in game.", "OK", null, null);
            return false;
        }
        var missing = MissingNeeds();
        if (missing.Count == 0) return true;
        NeedsDialog(UiTheme.Warning, "Not everything is placed yet", "Your level can be tested, but some things are missing.",
            missing.Select(m => (Prefabs.Get(m.Id), $"[b]{m.Name}[/b] {MissingMeans[m.Id]}")), null, "Test anyway", "Place them first", testAnyway);
        return false;
    }

    /// <summary>Yellow, not red (playtest 1): the level loads as long as there is water somewhere in it.</summary>
    public static string DryGoalsText(System.Collections.Generic.IReadOnlyList<PlacedObject> objects, WaterLayer water)
    {
        var goals = objects.Where(o => o.Prefab?.Kind == PrefabKind.Goal).ToList();
        var dry = goals.Where(g => !TouchesWater(g, objects, water)).ToList();
        if (dry.Count == 0) return null;
        string Name(PlacedObject g) => string.IsNullOrWhiteSpace(g.Text) ? $"Goal {goals.IndexOf(g) + 1}" : g.Text;
        return dry.Count == goals.Count ? "No goal area touches the water. The level loads, but it cannot be finished."
            : $"{string.Join(", ", dry.Select(g => $"\"{Name(g)}\""))} {(dry.Count == 1 ? "does" : "do")} not touch the water. The level loads, but it cannot be finished.";
    }

    /// <summary>The goal areas without water, as a sentence; null: each has some.</summary>
    string DryGoals() => DryGoalsText(_objects.Objects, _water);
    /// <summary>A goal area has standing water in its box, or a source or inflow in, over or right beside it (UX round 6: a goal
    /// high over the pool counted too).</summary>
    static bool TouchesWater(PlacedObject g, System.Collections.Generic.IReadOnlyList<PlacedObject> objects, WaterLayer water)
    {
        {
            var (ax, ay, _) = g.UnrealAxes();
            float hx = g.Size.X / 2, hy = g.Size.Y / 2;
            float low = Mathf.Min(g.Position.Z, BoxBottom(g).Z), top = BoxBottom(g).Z + g.Size.Z;
            foreach (var s in objects.Where(o => WaterIds.Contains(o.PrefabId)))
            {
                var d = s.Position - g.Position; float r = Mathf.Max(s.Size.X, s.Size.Y) / 2;
                if (s.Position.Z + s.Size.Z < low) continue;
                if (Mathf.Abs(d.Dot(ax)) <= hx + r && Mathf.Abs(d.Dot(ay)) <= hy + r) return true;
            }
            if (water.Bodies.Count == 0) return false;
            float step = Mathf.Max((float)WaterLayer.CellUu, Mathf.Min(hx, hy) / 20);
            for (float u = -hx; u <= hx; u += step)
            for (float w = -hy; w <= hy; w += step)
            {
                var p = g.Position + ax * u + ay * w;
                int cx = (int)System.Math.Floor(p.X / WaterLayer.CellUu), cy = (int)System.Math.Floor(p.Y / WaterLayer.CellUu);
                if (water.LevelAt(cx, cy) is var level && level > low && water.Ground(cx, cy) < top) return true;   // (NaN: dry)
            }
        }
        return false;
    }

    bool HasWater() => HasWater(_objects.Objects, _water.Bodies.Count);
    public static bool HasWater(System.Collections.Generic.IReadOnlyList<PlacedObject> objects, int bodies) => bodies > 0 || objects.Any(o => WaterIds.Contains(o.PrefabId));
    HBoxContainer _needsBar;
    Label _needsWhy;   // why the Water chip is yellow
    Node3D _beacons;

    void BuildRequired()
    {
        // the top section of the top-left panel: a "NEEDS" header and the chips in one line, a line under them
        var box = (VBoxContainer)_topLeft.GetChild(0);
        var header = Lbl("NEEDS  (what the level must have)", "HeaderSmall");
        header.AddThemeFontSizeOverride("font_size", 14);
        _needsBar = new HBoxContainer();
        _needsBar.AddThemeConstantOverride("separation", 6);
        var sep = new HSeparator();
        box.AddChild(header); box.MoveChild(header, 0);
        box.AddChild(_needsBar); box.MoveChild(_needsBar, 1);
        _needsWhy = Lbl("", wrap: true); _needsWhy.Visible = false; _needsWhy.CustomMinimumSize = new Vector2(300, 0);
        _needsWhy.AddThemeFontSizeOverride("font_size", 14); _needsWhy.AddThemeColorOverride("font_color", UiTheme.Warning);
        box.AddChild(_needsWhy); box.MoveChild(_needsWhy, 2);
        box.AddChild(sep); box.MoveChild(sep, 3);
        _beacons = new Node3D { Name = "Beacons" };
        AddChild(_beacons);
        UpdateRequired();
    }

    /// <summary>The needs chips: a flat symbol and a short name each, ticked when done; red = the level does not load
    /// without it, yellow = optional. The full text is in the tooltip.</summary>
    int _needsKey; bool _needsKeySet;

    void UpdateRequired()
    {
        if (_needsBar == null) return;
        // built again only when a need's object, its place or the water's state changed (it was on every change)
        var key = new System.HashCode();
        foreach (var (id, _) in Required) { var o = _objects.Objects.FirstOrDefault(x => x.PrefabId == id); key.Add(o); key.Add(o?.Position); }
        key.Add(HasWater()); key.Add(DryGoals()); key.Add(_objects.Objects.FirstOrDefault(o => WaterIds.Contains(o.PrefabId)));
        if (key.ToHashCode() == _needsKey && _needsKeySet) return;
        _needsKey = key.ToHashCode(); _needsKeySet = true;
        foreach (var c in _needsBar.GetChildren()) { _needsBar.RemoveChild(c); c.QueueFree(); }
        void Chip(Prefab p, string shortName, string tip, bool done, System.Action pressed, bool required = false, bool hint = false)
        {
            var col = done && !hint ? UiTheme.Ok : done ? UiTheme.Warning : required ? UiTheme.Error : UiTheme.Warning;
            var chip = new PanelContainer { TooltipText = tip, MouseFilter = Control.MouseFilterEnum.Pass };
            chip.AddThemeStyleboxOverride("panel", UiTheme.Box(col with { A = done ? 0.10f : 0.18f }, col with { A = 0.7f }, 6, 1, 6, 3));
            var row = HBox(6);
            row.AddChild(new NeedGlyph(p?.Id ?? "", col) { CustomMinimumSize = new Vector2(20, 20), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
            var l = Lbl((done ? "✓ " : "") + shortName);
            l.AddThemeFontSizeOverride("font_size", 15);
            l.AddThemeColorOverride("font_color", col);
            l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(l);
            chip.AddChild(row);
            _needsBar.AddChild(chip);
        }
        foreach (var (id, name) in Required)
        {
            var p = Prefabs.Get(id);
            var placed = _objects.Objects.FirstOrDefault(o => o.PrefabId == id);
            string what = id switch
            {
                "player_start" => "Where you start. Without it you start in the middle of the map.",
                "truck_spawn" => "Where the van with the pump and tools stands. Without it the van stands in the middle of the map.",
                _ => "The area you drain to finish the level.",
            };
            Chip(p, name.Split(' ')[0], what + "\n" + (placed != null ? "Placed." : "Missing."),
                 placed != null, placed != null ? () => FlyTo(placed) : () => Hold(p));
        }
        {   // water: standing water, a water source or a flood inflow
            var src = _objects.Objects.FirstOrDefault(o => WaterIds.Contains(o.PrefabId));
            bool done = HasWater(); string dry = done ? DryGoals() : null; bool dryGoals = dry != null;
            _needsWhy.Visible = dryGoals; _needsWhy.Text = dry == null ? "" : dry[..(dry.IndexOf(". ") + 1)];   // (the tooltip has the rest)
            var p = Prefabs.Get("water_source");
            Chip(p, "Water", "Required: DrainSim only loads a level that has water (standing water, a water source or a flood inflow).\n" +
                             (!done ? "Missing." : dryGoals ? dry : "Placed."),
                 done, done ? () => { if (src != null) FlyTo(src); } : () => Hold(p), required: true, hint: dryGoals);
        }
        UpdateBeacons();
        // a hand-placed container keeps its widest size: shrink it to its content again (it grew over the key list)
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
                if (id != "goal_area")   // the goal's box shows its area already (PO: the green ring removed)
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
    ALPHA = edge * pow(clamp(h, 0.0, 1.0), 1.6) * 0.75;        // (just under 0 at the very top: not a number, the glow made a white blob of it)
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
