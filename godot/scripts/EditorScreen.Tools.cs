using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// Phase 2 tools (docs/ui-spec.md): prefabs in hand (Tab menu, hotbar 1-9, middle click), placing with a ghost at the
/// crosshair, selecting (right click, Shift adds), the toolbelt wheel (Q, then click: select, move, rotate, scale, dirt,
/// duplicate, delete, snap), the properties panel, the keymap and one undo history for dirt and objects.
/// </summary>
public partial class EditorScreen
{
    enum Tool { Select, Move, Rotate, Scale, Dirt, DirtSphere, DirtColumn, Water, Place, Paint, Delete, Duplicate, DirtBlob }

    ObjectLayer _objects;
    Tool _tool = Tool.Select;
    PlacedObject _template;          // the prefab in hand (Place tool)
    PlacedObject _ghost;
    bool _snap = true;
    ToolWheel _wheel;
    /// <summary>The Q ring when it is open, else null.</summary>
    ToolWheel OpenRing => _wheel?.Visible == true ? _wheel : null;
    PrefabMenu _menu;
    Hotbar _hotbar;
    KeymapPanel _keymap;
    PanelContainer _posBubble;
    Label _posTool, _posAim, _posSel;
    PanelContainer _props;
    Label _toolLabel, _toolHint;
    bool _keymapHidden, _keymapFull;
    double _sphereRadius = 6;      // voxels (0.3 m)
    // + / - held (PO: the brush size jumped in steps): after a short wait it grows / shrinks smoothly every frame
    Key _sizeKey; int _sizeDir; ulong _sizeHeldMs;
    const double SizeRatePerS = 8;   // voxels a second while held (2.4 m of radius)

    void UpdateBrushSizeHeld(double delta)
    {
        if (_sizeDir == 0) return;
        if (!(_testSizeHeld ?? Input.IsKeyPressed(_sizeKey)) || _tool is not (Tool.DirtSphere or Tool.DirtBlob))
        {   // let go: the key list and strip once (not every frame)
            _sizeDir = 0; _sphereRadius = Math.Round(_sphereRadius * 10) / 10;
            UpdateKeymap(); UpdatePaintStrip();
            return;
        }
        if (Time.GetTicksMsec() - _sizeHeldMs < 250) return;
        _sphereRadius = Math.Clamp(_sphereRadius + _sizeDir * SizeRatePerS * delta, 2, 30);
        ShowStatus($"Brush size {_sphereRadius * 0.3:0.0} m");
    }
    bool? _testSizeHeld;
    string _placeMaterial;         // material chosen in the prefab menu for new building pieces
    double _waterDepth = 250;      // uu of water above the lowest ground in the swept rectangle
    Vector2I? _waterStart;
    double _waterStartZ;           // uu: height of the point where the sweep started
    const float WaterReachM = 5;   // sweep aimed at the sky: the box corner is 5 m in front of the camera

    /// <summary>Water sweep: where the box's far corner is: the aimed surface at any distance (big boxes reach far), else
    /// (aiming at the sky) the point 5 m in front of the camera along the cursor ray (Godot coordinates).</summary>
    Vector3 WaterReach(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        return Aim(screen, AimKind.Solid)?.Position ?? from + dir * WaterReachM;
    }

    Vector2I? _waterStartCorner;   // with Snap: the sweep runs from water dot to water dot (15 cm corners, WaterCornerOf)
    Vector3? _waterEnd;            // Godot: the last aimed ground corner (aiming at the sky keeps it)

    /// <summary>Water sweep, like the select box: the far corner is the aimed ground (any distance); aiming at the sky keeps
    /// the last one. The rectangle is flat; the wheel sets the depth over its lowest ground (no longer the corner's height).</summary>
    Vector3? WaterGroundCorner(Vector2 screen)
    {
        if (Aim(screen, AimKind.Solid) is AimHit h) _waterEnd = h.Position;
        return _waterEnd;
    }

    /// <summary>Debug (product owner 2026-12-15, to check which dots a sweep used against the export): the two snapped water
    /// dots of the sweep just made, in metres, also appended to water-dots.log in the project folder with the columns and
    /// the level. Returns the short text for the status line.</summary>
    string LogWaterDots(WaterLayer.Body box)
    {
        double g = Formats.GameUnits.CapturePixel / 100, v = WaterLayer.CellUu / 100;
        string D(Vector2I c) => $"({c.X * g:0.00}, {c.Y * g:0.00})";
        Vector2I? end = _waterEnd is Vector3 e ? WaterCornerOf(e) : null;
        string text = _waterStartCorner is Vector2I c0
            ? $"dots {D(c0)} to {(end is Vector2I c1 ? D(c1) : "?")} m"
            : "no snap (Snap off): columns only";
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}  ->  cells x {box.X0}..{box.X1} ({box.X0 * v:0.00}..{(box.X1 + 1) * v:0.00} m), "
                    + $"y {box.Y0}..{box.Y1} ({box.Y0 * v:0.00}..{(box.Y1 + 1) * v:0.00} m), level {box.Level / 100:0.00} m";
        GD.Print("water-dots: " + line);
        if (!_project.IsTemporary)
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(_project.Folder, "water-dots.log"), line + System.Environment.NewLine); }
            catch (Exception err) { GD.PrintErr("water-dots.log: " + err.Message); }
        return text;
    }

    /// <summary>The swept rectangle's columns (inclusive) and the column the fill starts from (inside it).</summary>
    (Vector2I A, Vector2I B, Vector2I Start)? SweptWaterCells(Vector2 screen)
    {
        if (_waterStart is not Vector2I s0) return null;
        if (WaterGroundCorner(screen) is not Vector3 end) return (s0, s0, s0);
        if (_waterStartCorner is not Vector2I c0) return (s0, WaterLayer.CellAt(end), s0);
        var c1 = WaterCornerOf(end);
        var (a, b) = WaterCornerCells(c0, c1);
        return (a, b, new Vector2I(c1.X >= c0.X ? a.X : b.X, c1.Y >= c0.Y ? a.Y : b.Y));   // the column at the start dot
    }

    /// <summary>The box being swept: the flat rectangle, filled to the wheel's depth over the lowest ground in it.</summary>
    WaterLayer.Body? SweptWater(Vector2 screen)
    {
        if (SweptWaterCells(screen) is not var (a, b, s0)) return null;
        // started on a floor above the dirt (a raised basin): the depth counts from that floor, not from the dirt under it
        double top = _waterStartZ > _dirt.SurfaceUu(s0.X, s0.Y) + 5 ? _waterStartZ + _waterDepth : double.MinValue;
        return _water.MakeBody(a, b, _waterDepth, top);
    }
    // move drag
    bool _moving;
    PlacedObject _movePrimary;
    Dictionary<PlacedObject, Vector3> _moveStart;
    Vector3 _moveGrab;   // uu: the grabbed point relative to the primary object's position
    float _moveHold;
    float _moveBottom;   // uu: the moved object's lowest point relative to its position   // uu: horizontal distance from the camera at which the grabbed point is held (wheel: push / pull)
    // history
    /// <summary>Selected: indexes into Objects (undo selects them again).</summary>
    record Snapshot(DirtAreas.Area[] Areas, DirtAreas.Sphere[] Spheres, PlacedObject[] Objects, WaterLayer.Body[] Water, int[] Selected);
    readonly List<Snapshot> _undo = new(), _redo = new();
    string _lastOp;
    ulong _lastOpMs;

    static readonly string[] WheelTools = { "Select", "Move", "Rotate", "Scale", "Paint", "Dirt", "Water", "Duplicate", "Delete" };   // Snap: the G key
    static readonly string[] DefaultHotbar = { "wall", "floor", "block", "ramp", "pillar", "stairs", "dirt", "player_start", "truck_spawn" };

    /// <summary>Tools that drag a dirt rectangle (area or block).</summary>
    bool DirtMode => _tool is Tool.Dirt or Tool.DirtColumn;
    static string GizmoModeText => !GizmoFollows ? "stays where the object was clicked" : GizmoViewFollows ? "travels with the object, the view follows it" : "travels with the object along the axis";

    bool ToolMenusOpen => (_menu?.Visible ?? false) || OpenRing != null;
    float AngleStep => _snap ? 10f : 1f;   // product owner 2026-12-15: 10° with Snap (5° felt slow)

    // ---------------------------------------------------------------- setup
    void BuildTools()
    {
        _objects = new ObjectLayer { Name = "Objects" };
        AddChild(_objects);
        _objects.Objects.AddRange(_project.Objects.Select(o => o.Clone()));
        _objects.Rebuild();
        _dirt.BeforeChange = () => Remember();

        _wheel = new ToolWheel();
        foreach (var t in WheelTools) _wheel.Items.Add((t, WheelHint(t)));
        _wheel.IsOn = name => name == "Snap" ? _snap : name == _tool.ToString() || (name == "Dirt" && _tool is Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob);
        _hud.AddChild(Fill(_wheel));

        _hotbar = new Hotbar();
        _hotbar.AnchorLeft = _hotbar.AnchorRight = 0.5f;
        _hotbar.AnchorTop = _hotbar.AnchorBottom = 1;
        _hotbar.GrowHorizontal = Control.GrowDirection.Both;
        _hotbar.GrowVertical = Control.GrowDirection.Begin;
        _hotbar.OffsetBottom = -14;
        for (int i = 0; i < 9; i++) _hotbar.Ids[i] = Settings.Hotbar.Length > i && Prefabs.Get(Settings.Hotbar[i]) != null ? Settings.Hotbar[i] : DefaultHotbar[i];
        _hotbar.Refresh();
        _hud.AddChild(_hotbar);

        // top right: the key bubble, and under it the position bubble (tool, where you aim, the selection); one column, so
        // both are the same width
        var right = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        right.AddThemeConstantOverride("separation", 8);
        right.AnchorLeft = right.AnchorRight = 1;
        right.GrowHorizontal = Control.GrowDirection.Begin;
        right.OffsetRight = -14; right.OffsetTop = 14;
        _hud.AddChild(right);
        _keymap = new KeymapPanel();
        right.AddChild(_keymap);
        _posBubble = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = Control.MouseFilterEnum.Ignore };
        var pb = VBox(2);
        _posTool = Lbl("", "HeaderSmall");
        _posAim = Lbl("", "Muted");
        _posSel = Lbl("", "Muted");
        pb.AddChild(_posTool); pb.AddChild(_posAim); pb.AddChild(_posSel);
        _posBubble.AddChild(pb);
        right.AddChild(_posBubble);
        // the column shrinks back when the key list gets shorter (a VBox only grows by itself)
        void Fit()
        {   // pinned 14 px from the right edge, as wide as its widest bubble
            float w = right.GetCombinedMinimumSize().X;
            right.OffsetRight = -14; right.OffsetLeft = -14 - w;
            right.OffsetBottom = right.OffsetTop + right.GetCombinedMinimumSize().Y;
        }
        _keymap.MinimumSizeChanged += () => Callable.From(Fit).CallDeferred();
        _posBubble.MinimumSizeChanged += () => Callable.From(Fit).CallDeferred();
        Callable.From(Fit).CallDeferred();

        _props = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(430, 0) };
        _props.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        BuildObjectSettings();   // the E dialog holds it

        _menu = new PrefabMenu();
        _menu.Picked = p => { CloseMenu(); Hold(p); };
        _menu.CloseRequested = CloseMenu;
        _menu.Advanced = Settings.AdvancedPrefabs;
        _menu.AdvancedChanged = on => { Settings.AdvancedPrefabs = on; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _menu.MaterialChosen = id => SetPlaceMaterial(id);
        _menu.Assigned = (slot, p) => { _hotbar.Ids[slot] = p.Id; _hotbar.Refresh(); Settings.Hotbar = _hotbar.Ids.ToArray(); if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _menu.PaksRequested += OpenPaks;
        _ui.AddChild(_menu);

        BuildGizmo();
        BuildPaintStrip();
        BuildRequired();
        _camera.WalkingChanged = () => { UpdateKeymap(); ShowStatus(_camera.Walking ? "Walking: W A S D, Space jumps, Shift runs. F flies again." : "Flying again."); UpdateModeBadge(); };
        SetTool(Tool.Select);
    }

    static string WheelHint(string t) => t switch
    {
        "Select" => "Click objects to select them",
        "Move" => "Drag the arrows, or hold\nleft where you grab it and look",
        "Rotate" => "Drag a ring, or aim\nand scroll the wheel",
        "Scale" => "Drag a handle, or aim\nand scroll the wheel",
        "Dirt" => "Dirt: the wheel switches\narea / brush / block / blob",
        "Water" => "Standing water: the wheel\nswitches Box / Pool, + / - depth",
        "Duplicate" => "Hold left on an object: the\ncopy moves like with Move",
        "Delete" => "Delete tool: left click\nremoves what you aim at",
        "Snap" => "the game's 15 cm water grid,\n10° steps and edge snapping on / off",
        "Paint" => "Paint building pieces:\nwheel picks, click paints",
        _ => "",
    };

    void SetTool(Tool t)
    {
        if (_moving) EndMove();
        if (GizmoDragging) EndGizmoDrag();
        _zoopStart = null; _zoopRow = null;
        _selStart = null; if (_selBox != null) _selBox.Visible = false;
        _tool = t;
        if (t != Tool.Place) { _template = null; _objects.ShowGhost(null, true); _hotbar.Active = -1; _hotbar.Refresh(); }
        if (t is not (Tool.Dirt or Tool.DirtColumn)) { _dragStart = null; _dirt.ShowPreview(null); }
        if (t != Tool.Water) { _waterStart = null; _water?.ShowPreview(null); }
        _toolLabel.Text = t switch
        {
            Tool.Place => $"Placing: {_template?.Prefab?.Name}",
            Tool.DirtSphere => "Tool: Dirt brush",
            Tool.DirtBlob => "Tool: Dirt blob",
            Tool.DirtColumn => "Tool: Dirt block",
            Tool.Water => "Tool: Standing water",
            Tool.Paint => "Tool: Paint",
            Tool.Delete => "Tool: Delete",
            Tool.Duplicate => "Tool: Duplicate",
            Tool.Dirt => "Tool: Dirt area",
            _ => $"Tool: {t}",
        };
        _toolHint.Text = t switch   // one short line each (the panel ran behind the hotbar on 720 px); the key list has the rest
        {
            Tool.Select => "Click or sweep a box to select.",
            Tool.Move => "Drag an arrow, or hold left on an object.",
            Tool.Rotate => "Drag a ring, or aim and scroll.",
            Tool.Scale => "Drag a handle, or aim and scroll.",
            Tool.Delete => "Click removes what you aim at.",
            Tool.Duplicate => "Hold left on an object to copy it.",
            Tool.Paint => "Wheel picks a material, click paints.",
            Tool.Dirt => "Hold left and sweep a dirt area.",
            Tool.DirtSphere => "Hold left to paint dirt.",
            Tool.DirtBlob => "Click puts a ball of dirt.",
            Tool.DirtColumn => "Hold left and sweep a dirt block.",
            Tool.Water => $"Box: drag a rectangle. Pool: click inside a closed basin (max {PoolCap * 0.0225:#,0} m²). The wheel switches.",
            Tool.Place => "Click places it, the wheel turns it.",
            _ => "",
        };
        UpdatePaintStrip();
        if (t == Tool.Paint && _placeMaterial != null) _paintIndex = Math.Max(0, Array.FindIndex(Prefabs.Materials, m => m.Id == _placeMaterial));
        _toolIcon?.Set(t switch
        {
            Tool.Place => null, Tool.Delete => "Delete", Tool.DirtSphere or Tool.DirtColumn or Tool.Dirt or Tool.DirtBlob => "Dirt", Tool.Water => "Water", _ => t.ToString(),
        }, t == Tool.Place ? _template?.Prefab : null);
        UpdateKeymap();
        UpdateProps();
    }

    /// <summary>The material for new building pieces (prefab menu and paint tool share it); building-piece icons follow it.</summary>
    void SetPlaceMaterial(string id)
    {
        _placeMaterial = id;
        PrefabIcon.PlaceMaterial = id;
        if (_template?.Prefab?.Kind == PrefabKind.Mesh && id != null) _template.Material = id;
        _hotbar.Refresh();
        _toolIcon?.QueueRedraw();
    }

    void Hold(Prefab p, PlacedObject like = null)
    {
        if (p.Kind == PrefabKind.WaterFill)
        {
            SetTool(Tool.Water);
            _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id); _hotbar.Refresh();
            return;
        }
        if (p.IsDirt)
        {
            SetTool(p.Kind switch { PrefabKind.DirtSphere => Tool.DirtSphere, PrefabKind.DirtColumn => Tool.DirtColumn, _ => Tool.Dirt });
            _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id); _hotbar.Refresh();
            return;
        }
        _template = like?.Clone() ?? PlacedObject.Create(p, Vector3.Zero);
        if (like == null && _placeMaterial != null && p.Kind == PrefabKind.Mesh) _template.Material = _placeMaterial;
        _followYaw = null;
        if (like == null) { _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw; }   // 3.1: follows the view until turned
        _tool = Tool.Place;
        _objects.SetSelection(Array.Empty<PlacedObject>());
        SetTool(Tool.Place);
        _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id);
        _hotbar.Refresh();
    }

    /// <summary>
    /// 3.1: a freshly picked piece keeps its broad side (its length, Unreal X) across the view, in 90° steps. While
    /// `_followYaw` equals the template's yaw the piece follows the camera; any other change of the yaw (the wheel, a test,
    /// a taken prefab) fixes the turn until a prefab is picked again.
    /// </summary>
    float? _followYaw;
    float ViewYaw() => _camera != null ? Mathf.PosMod(Mathf.Round(Mathf.RadToDeg(-_camera.Yaw) / 90f) * 90f, 360) : 0;
    void FollowView()
    {
        if (_template == null || _followYaw is not float f) return;
        if (!Mathf.IsEqualApprox(_template.Yaw, f) || _zoopStart != null) { _followYaw = null; return; }
        _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw;
    }

    /// <summary>The turn a held piece follows: walls across the view; a tilted piece (a ramp, PO 2026-12-16) along it,
    /// its high end away from the camera (you look up the ramp).</summary>
    float HeldYaw(PlacedObject t)
    {
        float y = ViewYaw();
        if (Mathf.IsZeroApprox(t.Pitch) || _camera == null) return y;
        var f = -_camera.GlobalBasis.Z;   // Godot forward; Unreal x = Godot x, Unreal y = Godot z
        foreach (float d in new[] { 90f, 270f })
        {
            var (ax, _, _) = new PlacedObject { Yaw = Mathf.PosMod(y + d, 360), Pitch = t.Pitch }.UnrealAxes();
            if (ax.X * f.X + ax.Y * f.Z > 0 == ax.Z > 0) return Mathf.PosMod(y + d, 360);   // +X rises: it points away
        }
        return y;
    }

    // ---------------------------------------------------------------- keymap
    void UpdateKeymap()
    {
        if (_keymap == null) return;
        _keymap.Visible = !_keymapHidden;
        // the tool's own keys first, then a few lines for everything else (the list must fit a 768 px high screen)
        var keys = new List<(string, string)>();
        switch (_tool)
        {
            case Tool.Place:
                keys.Add(("Left click", CanZoop ? "place  (hold and pull: a row)" : "place"));
                if (_template?.PrefabId == "ramp") keys.Add(("+ / -", $"tilt 5° (now {_template.Pitch:0}°)"));
                else keys.Add(("Wheel", _followYaw != null ? $"turn {AngleStep:0}° (fixes the turn; until then it faces you)" : $"turn {AngleStep:0}°"));
                keys.Add(("Right click", "stop placing"));
                break;
            case Tool.Move:
                keys.Add(("Left (drag a ball)", "move along its axis")); keys.Add(("Left (hold)", "drag where you grabbed it"));
                keys.Add(("Look up / down (dragging)", "lift / slide on the floor")); keys.Add(("Wheel (while dragging)", "push away / pull closer")); keys.Add(("X / Y / Z (hold)", "only along that axis"));
                keys.Add(("F6 (experiment)", $"gizmo while dragging: {GizmoModeText}"));
                if (SelectedPool != null) keys.Add(("Drag the gauge", "water level of the selected pool"));
                break;
            case Tool.Rotate: keys.Add(("Left (drag ring)", "turn")); keys.Add(("Wheel", $"turn {AngleStep:0}°")); break;
            case Tool.Scale: keys.Add(("Left (drag handle)", "resize")); keys.Add(("Ctrl + drag", "stretch: the other side stays")); keys.Add(("Wheel", "bigger / smaller")); break;
            case Tool.Delete: keys.Add(("Left click", "delete what you aim at (object, dirt, water)")); break;
            case Tool.Duplicate: keys.Add(("Left (hold)", "copy what you aim at and move the copy")); break;
            case Tool.Paint: keys.Add(("Wheel", $"material: {Prefabs.Materials[_paintIndex].Name}")); keys.Add(("Left click", "paint")); keys.Add(("Middle click", "copy a material")); break;
            case Tool.Dirt: keys.Add(("Left (hold)", "sweep dirt (fly up to raise it)")); keys.Add(("Wheel (sweeping)", "dirt height, 0.5 m steps")); keys.Add(("Right click", "remove that dirt")); keys.Add(("Wheel", "mode: area / brush / block / blob")); break;
            case Tool.DirtBlob: keys.Add(("Left click", $"a blob {(_blobSunk ? "sunk in halfway" : "on top of the ground")}")); keys.Add(("+ / -", $"size {_sphereRadius * 0.3:0.0} m")); keys.Add(("B", _blobSunk ? "on top instead" : "sunk in halfway")); keys.Add(("Right click", "remove that dirt")); keys.Add(("Wheel", "mode: area / brush / block / blob")); break;
            case Tool.DirtSphere: keys.Add(("Left (hold)", "paint dirt where you aim (builds up)")); keys.Add(("+ / -", $"size {_sphereRadius * 0.3:0.0} m")); keys.Add(("B", $"brush height, now {LiftText}")); keys.Add(("Right click", "remove that dirt")); keys.Add(("Wheel", "mode: area / brush / block / blob")); break;
            case Tool.DirtColumn: keys.Add(("Left (hold)", "sweep a block: straight sides, digs away quickly (fly up to raise it)")); keys.Add(("Right click", "remove that dirt")); keys.Add(("Wheel", "mode: area / brush / block / blob")); break;
            case Tool.Water:
                if (_waterPool) { keys.Add(("Left click", "Pool: fill the basin around this point")); keys.Add(("Pool needs", $"walls or higher ground all round, at most {PoolCap * 0.0225:#,0} m² (the map edge is no wall)")); }
                if (_waterPool && SelectedPool != null) { keys.Add(("Drag the gauge", "water level of the selected pool")); }
                else { keys.Add(("Left (hold)", "Box: drag a rectangle")); keys.Add(("Wheel (dragging)", "depth")); }
                keys.Add(("+ / -", $"depth {_waterDepth:0} cm")); keys.Add(("Wheel", "mode: box / pool")); keys.Add(("Right click / Del", "remove water")); keys.Add(("Middle click", "take its depth")); break;
            default: keys.Add(("Left click", "select  (Ctrl: all of the same kind)")); keys.Add(("Left (hold)", "sweep a box: selects all inside")); keys.Add(("Wheel (sweeping)", "box height")); break;
        }
        if (_tool is not (Tool.Place or Tool.Water or Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob)) keys.Add(("Right click", "select object"));
        if (_tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale or Tool.Paint or Tool.Delete or Tool.Duplicate)
            keys.Add(("V", "pieces at one spot (objects, then dirt / water): aim at the next one"));
        if (_tool is not (Tool.Paint or Tool.Water)) keys.Add(("Middle click", "take that prefab"));
        // short by default (the tool's own keys): it covered the needs bar and half a 1280 px screen. F1: everything.
        if (!_keymapFull) { _keymap.Show("Keys", keys, "F1: all keys   ·   E: settings of the aimed object"); return; }
        keys.Add(("", ""));
        keys.Add(("Q (hold)", "tools"));
        keys.Add(("E", "settings of the object you aim at"));
        keys.Add(("Tab / 1-9", "prefabs / hotbar"));
        keys.Add(("G", $"snap {(_snap ? "off" : "on")}"));
        keys.Add(("W A S D, Space / Shift", _camera?.Walking == true ? "walk, jump / run   (F: fly)" : "fly (speeds up), up / down   (F: walk)"));
        keys.Add(("Ctrl+Z / Ctrl+Y", "undo / redo"));
        keys.Add(("Del", "delete the selection"));
        keys.Add(("Alt+H", "show hidden objects again"));
        keys.Add(("Esc", "menu"));
        keys.Add(("F3", $"grid spikes in every tool {(_spikesToggled ? "off" : "on")} (dirt 30 cm, water 15 cm; always on with those tools)"));
        keys.Add(("F6", $"test: Move gizmo while dragging, now: {GizmoModeText}"));
        keys.Add(("F2", $"box markers and FPS {(ObjectLayer.BoxMarkers ? "off" : "on")} (the game's box, coloured by side)"));
        _keymap.Show($"All keys   ·   snap {(_snap ? "on" : "off")}", keys, "F1: fewer keys   ·   H hides this");
    }

    // ---------------------------------------------------------------- input
    /// <summary>Keys that must work even while a text field has focus or before the GUI sees them (wheel, Tab).</summary>
    public override void _Input(InputEvent e)
    {
        if (_escMenu.Visible || FinishOpen || MapSettingsOpen) return;
        // Enter / Esc leave a text field in the properties panel, so flying and the tool keys work again at once
        // (Enter is applied by the field first; Esc only leaves it and does not open the Esc menu)
        if (e is InputEventKey { Pressed: true, Echo: false } fk && TypingInField() && !_menu.Visible && GetViewport().GuiGetFocusOwner() is Control field)
        {
            if (fk.Keycode is Key.Enter or Key.KpEnter) Callable.From(field.ReleaseFocus).CallDeferred();
            else if (fk.Keycode == Key.Escape) { field.ReleaseFocus(); GetViewport().SetInputAsHandled(); return; }
        }
        if (_goalDrag)
        {
            if (e is InputEventMouseMotion gd) { FeedGoalDrag(gd.Relative); GetViewport().SetInputAsHandled(); return; }
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) { EndGoalDrag(); GetViewport().SetInputAsHandled(); return; }
        }
        if (GizmoDragging)
        {
            if (e is InputEventMouseMotion gm) { FeedGizmoDrag(gm.Relative); GetViewport().SetInputAsHandled(); return; }
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) { EndGizmoDrag(); GetViewport().SetInputAsHandled(); return; }
        }
        if (e is InputEventKey { Echo: false } k)
        {
            // letters belong to a text field (Q/G opened the toolbelt while typing); but Tab and Esc still close the prefab
            // menu, whose search box has the keyboard (the menu got stuck)
            if (TypingInField() && !_menu.Visible) return;
            if (IsInstanceValid(_paksPanel)) return;   // the pak library page (over the menu) handles its keys
            if (k.Keycode == Key.Tab && k.Pressed && !k.AltPressed && !Input.IsKeyPressed(Key.Alt)) { if (_menu.Visible) CloseMenu(); else OpenMenu(); GetViewport().SetInputAsHandled(); return; }
            if (_menu.Visible)
            {
                if (k.Pressed && k.Keycode == Key.Escape) { CloseMenu(); GetViewport().SetInputAsHandled(); }
                return;   // typing in the search box
            }
            if (k.Keycode == Key.E && !k.CtrlPressed && k.Pressed && OpenRing == null) { OpenObjectSettings(); GetViewport().SetInputAsHandled(); }
            else if (k.Keycode == Key.Q && !k.CtrlPressed)
            {
                // the ring is open while Q (tools) or E (actions) is held; letting go picks the slot the cursor points at
                // (none in the middle circle). A click picks too. While a mouse button is held (zoop, move, a water box) it waits.
                // X11 (also Godot's Game tab) can send a release and a new press while a held key repeats: a release only
                // counts when no press follows within WheelReleaseMs (checked in WatchWheelRelease)
                var ring = _wheel;
                var open = OpenRing;
                if (k.Pressed && open == ring) _wheelReleaseMs = null;   // a repeat pair: still held
                else if (k.Pressed && open == null && !AnyMouseButtonHeld()) { ring.Open(); _wheelReleaseMs = null; _camera.InputEnabled = false; }
                else if (!k.Pressed && open == ring) _wheelReleaseMs = Time.GetTicksMsec();
                GetViewport().SetInputAsHandled();
            }
            else if (k.Pressed && k.Keycode == Key.Escape && OpenRing != null) { CloseWheel(apply: false); GetViewport().SetInputAsHandled(); }
        }
        else if (e is InputEventMouseMotion mm && OpenRing is ToolWheel fed)
        {
            fed.Feed(mm.Relative);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton { Pressed: true } wb && OpenRing != null)
        {
            if (wb.ButtonIndex == MouseButton.Left) CloseWheel(apply: true);
            else if (wb.ButtonIndex == MouseButton.Right) CloseWheel(apply: false);
            GetViewport().SetInputAsHandled();
        }
        // while the mouse is captured for looking, its clicks belong to the view: the tools get them before any panel can.
        // The hidden pointer keeps a screen position of its own, and a panel under it would otherwise take the click.
        else if (e is InputEventMouseButton && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            _UnhandledInput(e);
            GetViewport().SetInputAsHandled();
        }
    }

    ulong? _wheelReleaseMs;
    const ulong WheelReleaseMs = 60;

    /// <summary>Each frame: Q was let go (and not pressed again right after) -> pick what is highlighted.</summary>
    void WatchWheelRelease()
    {
        if (_wheelReleaseMs is not ulong at || OpenRing == null) { _wheelReleaseMs = null; return; }
        if (Time.GetTicksMsec() - at < WheelReleaseMs) return;
        _wheelReleaseMs = null;
        CloseWheel(apply: true);
    }

    bool AnyMouseButtonHeld() => _testLeftHeld ?? (Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right)
                                                   || Input.IsMouseButtonPressed(MouseButton.Middle));

    /// <summary>A text or number field has the keyboard: no tool keys, no flying.</summary>
    bool TypingInField() => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit or SpinBox;

    Ui.PaksPanel _paksPanel;

    /// <summary>The pak library page over the prefab menu; on closing, models of changed paks are drawn again.</summary>
    void OpenPaks()
    {
        if (IsInstanceValid(_paksPanel)) return;
        _paksPanel = new Ui.PaksPanel(Settings.GameValid ? Settings.Game.WorkshopDir : null);
        _paksPanel.Closed += () => { Paks.PakLibrary.ClearMeshes(); _objects.Rebuild(); _menu.Refresh(); _hotbar.Refresh(); };
        _menu.AddChild(_paksPanel);
    }

    void OpenMenu() { _camera.StopLooking(); _camera.InputEnabled = false; _menu.Open(); }
    void CloseMenu() { _menu.Close(); _camera.InputEnabled = true; }

    PanelContainer _markerLegend;

    /// <summary>F2: the box markers (ObjectLayer.BoxMarkers) and their colour legend, bottom left.</summary>
    Label _fpsLabel;

    void ToggleBoxMarkers()
    {
        ObjectLayer.BoxMarkers = !ObjectLayer.BoxMarkers;
        _objects.Rebuild();
        if (_markerLegend == null)
        {
            _markerLegend = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            _markerLegend.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
            _markerLegend.Position = new Vector2(16, -16);
            _markerLegend.GrowVertical = Control.GrowDirection.Begin;
            var box = new VBoxContainer();
            box.AddChild(new Label { Text = "Box markers (F2)" });
            foreach (var (name, color) in ObjectLayer.MarkerLegend)
            {
                var row = new HBoxContainer();
                row.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(18, 18) });
                row.AddChild(new Label { Text = name });
                box.AddChild(row);
            }
            _markerLegend.AddChild(box);
            _hud.AddChild(_markerLegend);
        }
        _markerLegend.Visible = ObjectLayer.BoxMarkers;
        if (_fpsLabel == null)
        {   // the frame rate, top middle (F2 together with the box markers)
            _fpsLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
            _fpsLabel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
            _fpsLabel.Position = new Vector2(-60, 12); _fpsLabel.CustomMinimumSize = new Vector2(120, 0);
            _fpsLabel.AddThemeFontSizeOverride("font_size", 20);
            _fpsLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
            _fpsLabel.AddThemeConstantOverride("outline_size", 6);
            _hud.AddChild(_fpsLabel);
        }
        _fpsLabel.Visible = ObjectLayer.BoxMarkers;
        UpdateKeymap();
        ShowStatus($"Box markers and FPS {(ObjectLayer.BoxMarkers ? "on: the game's box of each object, coloured by side" : "off")}   (F2)");
    }

    void ToggleSnap()
    {
        _snap = !_snap;
        ShowStatus($"Snap {(_snap ? "on: 15 cm water grid, 10° steps, edge snapping" : "off")}   (G)");
        UpdateKeymap();
    }

    void CloseWheel(bool apply)
    {
        var ring = OpenRing;
        if (ring == null) return;
        int pick = ring.Hovered;
        _wheelReleaseMs = null;
        ring.Visible = false;
        _camera.InputEnabled = true;
        if (!apply || pick < 0) return;
        // a tool picked by the player starts clean: no selection or hover glow left over from the last tool (it hid the
        // paint and looked like the object was still in use)
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _objects.SetHover(null);
        UpdateProps();
        switch (WheelTools[pick])
        {
            case "Select": SetTool(Tool.Select); break;
            case "Move": SetTool(Tool.Move); break;
            case "Rotate": SetTool(Tool.Rotate); break;
            case "Scale": SetTool(Tool.Scale); break;
            case "Paint": SetTool(Tool.Paint); break;
            case "Dirt": SetTool(Tool.Dirt); break;
            case "Water": SetTool(Tool.Water); break;
            case "Duplicate": SetTool(Tool.Duplicate); break;
            case "Delete": SetTool(Tool.Delete); break;
        }
        ShowStatus($"{WheelTools[pick]} tool");
    }

    /// <summary>Tool keys and clicks (called from _UnhandledInput). True when handled.</summary>
    bool HandleToolInput(InputEvent e)
    {
        if (ToolMenusOpen) return false;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.Keycode is >= Key.Key1 and <= Key.Key9 or >= Key.Kp1 and <= Key.Kp9 && !k.CtrlPressed)
            {
                int slot = k.Keycode >= Key.Kp1 ? (int)(k.Keycode - Key.Kp1) : (int)(k.Keycode - Key.Key1);   // number row or number block
                if (Prefabs.Get(_hotbar.Ids[slot] ?? "") is Prefab p) { Hold(p); _hotbar.Active = slot; _hotbar.Refresh(); }
                return true;
            }
            if (k.Keycode == Key.H && k.AltPressed) { ShowOrUnlockAll(true); return true; }   // Alt+H: show every hidden object
            if (k.Keycode == Key.H && !k.CtrlPressed) { _keymapHidden = !_keymapHidden; UpdateKeymap(); return true; }
            if (k.Keycode == Key.G && !k.CtrlPressed) { ToggleSnap(); return true; }
            if (k.Keycode == Key.V && !k.CtrlPressed) { CycleAimedObject(); return true; }   // feature 8: the next object at this spot
            if (k.Keycode == Key.F2) { ToggleBoxMarkers(); return true; }
            if (k.Keycode == Key.F3) { ToggleSpikes(); return true; }
            if (k.Keycode == Key.F6)
            {   // 6.1 experiment: the Move gizmo stays put / travels with the dragged object
                // three states: stays put -> travels -> travels and the view follows -> stays put
                (GizmoFollows, GizmoViewFollows) = (GizmoFollows, GizmoViewFollows) switch { (false, _) => (true, false), (true, false) => (true, true), _ => (false, false) };
                ShowStatus($"Move gizmo: {GizmoModeText}   (F6)");
                UpdateKeymap(); return true;
            }
            if (k.Keycode == Key.F1) { _keymapFull = !_keymapFull; _keymapHidden = false; UpdateKeymap(); return true; }
            if (_tool == Tool.DirtBlob && k.Keycode == Key.B && !k.CtrlPressed)
            {
                _blobSunk = !_blobSunk;
                ShowStatus(_blobSunk ? "Blob: sunk into the ground halfway" : "Blob: on top of the ground");
                UpdateKeymap(); UpdatePaintStrip();
                return true;
            }
            if (_tool == Tool.DirtSphere && k.Keycode == Key.B && !k.CtrlPressed)
            {   // 2.3 brush lift: B raises the brush 30 cm above the aimed surface, Shift+B lowers it
                _brushLift = (_brushLift + 1) % BrushLifts.Length;
                ShowStatus($"Brush height: {LiftText}   (B: next of 0 / 0.4 / 0.65)");
                UpdateKeymap(); UpdatePaintStrip();
                return true;
            }
            if (_tool == Tool.Place && _template?.PrefabId == "ramp" && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
            {   // the ramp's tilt (PO 2026-12-16: the wheel turns it, like a wall)
                _template.Pitch = Mathf.Clamp(_template.Pitch + (k.Keycode is Key.Minus or Key.KpSubtract ? -5 : 5), 0, 45);
                if (_followYaw != null) { _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw; }
                ShowStatus($"Ramp tilt {_template.Pitch:0}°");
                UpdateKeymap();
                return true;
            }
            if (_tool == Tool.Water && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
            {   // the water depth (the wheel switches Box / Pool)
                WaterDepthStep(k.Keycode is Key.Minus or Key.KpSubtract ? -1 : 1);
                return true;
            }
            if (_tool is Tool.DirtSphere or Tool.DirtBlob && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
            {   // the brush size (the wheel switches the dirt mode)
                int d = k.Keycode is Key.Minus or Key.KpSubtract ? -1 : 1;
                _sphereRadius = Math.Clamp(Math.Round(_sphereRadius) + d, 2, 30);   // a tap: one step
                _sizeKey = k.Keycode; _sizeDir = d; _sizeHeldMs = Time.GetTicksMsec();
                ShowStatus($"Brush size {_sphereRadius * 0.3:0.0} m");
                UpdateKeymap(); UpdatePaintStrip();
                return true;
            }
            if (k.Keycode == Key.Delete && _tool == Tool.Water) { RemoveWaterAt(AimPoint()); return true; }
            if (k.Keycode == Key.Delete) { DeleteSelection(); return true; }
        }
        if (e is InputEventMouseButton mb)
        {
            var at = PointerPosition(mb.Position);
            if (mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && !Input.IsKeyPressed(Key.Alt))
            {
                int wd = mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
                // Ctrl + wheel scrolls the hotbar (only that); the plain wheel belongs to the tool
                if (mb.CtrlPressed) ScrollHotbar(-wd);
                else if (WheelUsedByTool()) OnWheel(wd);
                return true;
            }
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _pendingGrabMs != 0) { _pendingGrabMs = 0; return true; }
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _moving) { EndMove(); return true; }
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _zoopStart != null) { EndZoop(); return true; }
            if (mb.ButtonIndex == MouseButton.Left && _tool == Tool.Water)
            {
                var wv = GroundCell(at);
                if (mb.Pressed && _waterPool)
                {   // Pool: one click, no box
                    if (PoolToolClick(at)) return true;
                    if (wv is Vector2I p0 && WaterLayer.Inside(p0))
                    {
                        int before = _water.Bodies.Count;
                        var pre = PreviewCovers(_poolPreview, p0, WaterStartGround(p0) + _waterDepth) && _previewJob == null ? _poolPreview : null;
                        FillWater(p0, pre); _fillPreviewAt = null; _poolPreview = null; _water.RebuildSoon();
                        if (_water.Bodies.Count > before) SelectPool(_water.Bodies[^1]);   // its level gizmo shows at once
                    }
                    else ShowStatus("Water only fits inside the red border (the 153.6 m build area).");
                    return true;
                }
                if (mb.Pressed)
                {
                    if (wv is Vector2I w0 && WaterLayer.Inside(w0))
                    {
                        _waterStart = w0;
                        _waterEnd = null;
                        _waterStartCorner = _snap && GroundPoint(at) is Vector3 wp ? WaterCornerOf(wp) : null;   // snap: on the nearest water dot
                        var sh = Ray(at, uint.MaxValue);
                        _waterStartZ = sh.Count > 0 ? sh["position"].AsVector3().Y * 100 : _water.Ground(w0.X, w0.Y);
                    }
                    else ShowStatus("Water only fits inside the red border (the 153.6 m build area).");
                }
                else if (_waterStart.HasValue)
                {
                    // click or sweep: decided from the same box corner the preview shows (also when aiming at the sky)
                    var cells = SweptWaterCells(at).Value;
                    var d = (cells.B - cells.A).Abs();
                    if (d.X <= 2 && d.Y <= 2) ShowStatus("Box: hold left and drag a rectangle.   ·   Wheel: Pool mode fills from one point to the walls.");
                    else
                    {
                        // the box: water from the start column, inside the box, up to its level; walls (a dam) stop it
                        var box = SweptWater(at).Value;
                        var (rects, filled, _) = ComputeFill(cells.Start, int.MaxValue, rays: 5, clip: box);
                        if (filled == 0) ShowStatus("No water here: the start is above the box's water surface or inside a wall.");
                        else
                        {
                            Remember();
                            int grp = _water.NewGroup(); _water.Bodies.AddRange(rects.Select(r => r with { Group = grp }));
                            string dots = LogWaterDots(box);
                            if (_waterStartZ > Formats.GameUnits.WaterCeilingZ) dots += $"   ·   WARNING: this floor is above {Formats.GameUnits.WaterCeilingZ / 100:0} m: DrainSim's water does not see it, the water falls through";
                            ShowStatus($"Filled {filled * 0.0225:0.0} m² inside the box; walls and higher ground stop the water.   ·   {dots}" + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
                        }
                        _lastFillSeen = null; _lastFillWet = null; _fillPreviewAt = null;   // the preview cache must not reuse the box's search
                    }
                    _waterStart = null;
                    _water.ShowPreview(null);
                    _water.RebuildSoon();
                    ObjectsChanged();
                }
                return true;
            }
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _selStart != null) { EndSelectBox(at, mb.CtrlPressed); return true; }
            if (!mb.Pressed) return false;
            switch (mb.ButtonIndex)
            {
                case MouseButton.Right when _tool == Tool.Water:
                    RemoveWaterAt(at);
                    return true;
                case MouseButton.Right when _tool is Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob:
                    if (!RemoveAimedTerrain(at)) ShowStatus("Aim at dirt to remove it.");
                    return true;
                case MouseButton.Right:
                    if (_tool == Tool.Place || _tool == Tool.Dirt) SetTool(Tool.Select);
                    SelectAt(at, false, mb.CtrlPressed);
                    return true;
                case MouseButton.Middle:
                    if (_tool == Tool.Paint) { PickPaint(at); return true; }
                    if (_tool == Tool.Water)
                    {
                        if (AimedWater(at) is { } wb)
                        { _waterDepth = Math.Clamp(Math.Round((wb.Body.Level - _water.LowestGround(wb.Body)) / 10) * 10, 10, Formats.GameUnits.MaxTopZ - Formats.GameUnits.Z0); UpdateKeymap(); ShowStatus($"Depth {_waterDepth:0} cm (taken from that water)."); }
                        return true;
                    }
                    if (PickObject(at) is PlacedObject src && src.Prefab != null) Hold(src.Prefab, src);
                    return true;
                case MouseButton.Left:
                    if (StartGoalDrag()) return true;
                    if (StartGizmoDrag()) return true;
                    switch (_tool)
                    {
                        case Tool.Place when CanZoop: StartZoop(); return true;
                        case Tool.Place: PlaceHeld(); return true;
                        case Tool.Paint: PaintAt(at); return true;
                        case Tool.Delete: DeleteAt(at); return true;
                        case Tool.Duplicate:
                            if (PickObject(at) is PlacedObject dsrc && dsrc.Prefab != null)
                            {
                                if (dsrc.Prefab.Unique) { ShowStatus("The player start and the truck spawn exist only once."); return true; }
                                // the copy appears on the original and is grabbed like with Move: it follows the crosshair
                                // and drops where the button is let go
                                Remember();
                                var copy = dsrc.Clone();
                                {   // it starts next to the original on the player's side, not inside it
                                    var toCam = CameraUu() - (copy.Position + copy.TurnedOffset());
                                    var towards = new Vector3(toCam.X, toCam.Y, 0).Normalized();
                                    var (cx, cy, _) = copy.UnrealAxes();
                                    float depth = Mathf.Abs(cx.Dot(towards)) * copy.Size.X + Mathf.Abs(cy.Dot(towards)) * copy.Size.Y;
                                    copy.Position += towards * (depth + 20);
                                }
                                _objects.Objects.Add(copy);
                                _objects.Rebuild();
                                StartMove(at, copy, remember: false);
                                ShowStatus($"Copy of the {dsrc.Prefab.Name}: move it and let go to drop it.");
                            }
                            else ShowStatus("Aim at an object to copy it.");
                            return true;
                        case Tool.DirtSphere: PlaceDirtSphere(); return true;
                        case Tool.DirtBlob: PlaceBlob(); return true;
                        case Tool.Move:   // the grab starts after a short hold: a quick press on an arrow (over the object) is not a grab
                            if (PickObject(at) == null && TerrainProxyAt(at) != null) { SelectAt(at, false); AnchorGizmo(at); return true; }   // dirt / water: its arrows
                            if (PickObject(at) is PlacedObject mo)
                            {   // selected at once (its arrows show); held, it is grabbed
                                if (!_objects.Selected.Contains(mo)) { _objects.SetSelection(new[] { mo }); UpdateProps(); }
                                AnchorGizmo(at);
                                _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at;
                            }
                            return true;
                        case Tool.Select: StartSelectBox(at); return true;
                        case Tool.Rotate: case Tool.Scale: SelectAt(at, false, mb.CtrlPressed); AnchorGizmo(at); return true;
                    }
                    break;
            }
        }
        return false;
    }

    bool WheelUsedByTool() => _tool == Tool.Select && _selStart != null || _tool is Tool.Place or Tool.Rotate or Tool.Scale or Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob or Tool.Water or Tool.Paint || _moving;

    static readonly Tool[] DirtModes = { Tool.Dirt, Tool.DirtSphere, Tool.DirtColumn, Tool.DirtBlob };
    static string DirtModeName(Tool t) => t switch { Tool.DirtSphere => "Brush", Tool.DirtColumn => "Block", Tool.DirtBlob => "Blob", _ => "Area" };

    /// <summary>Take the next (dir 1) or previous (-1) filled hotbar slot in hand.</summary>
    void ScrollHotbar(int dir)
    {
        int start = _hotbar.Active >= 0 ? _hotbar.Active : dir > 0 ? -1 : 9;
        for (int i = 1; i <= 9; i++)
        {
            int slot = Mathf.PosMod(start + dir * i, 9);
            if (Prefabs.Get(_hotbar.Ids[slot] ?? "") is Prefab p)
            {
                Hold(p);
                _hotbar.Active = slot;
                _hotbar.Refresh();
                return;
            }
        }
    }

    void OnWheel(int dir)
    {
        bool ax = Input.IsKeyLabelPressed(Key.X), ay = Input.IsKeyLabelPressed(Key.Y), az = Input.IsKeyLabelPressed(Key.Z);
        if (_moving) { _moveHold = Mathf.Clamp(_moveHold * (dir > 0 ? 1.1f : 1 / 1.1f), 100, 15000); return; }   // push away / pull closer
        if (_tool == Tool.Place && _template != null)
        {
            _template.Yaw = Mathf.PosMod(_template.Yaw + SnapTurn(_template, 0, 0, dir), 360);
            if (_followYaw != null) { _followYaw = null; UpdateKeymap(); }   // 3.1: the wheel fixes the turn
            return;
        }
        if (_tool == Tool.Select && _selStart != null)
        {   // sweeping a select box: the wheel sets its height
            _selHeight = Mathf.Clamp(_selHeight + dir * 0.5f, 0.5f, 50);
            ShowStatus($"Box height {_selHeight:0.0} m (wheel)");
            return;
        }
        if (_tool == Tool.Paint) { ChoosePaint(_paintIndex - dir); return; }
        if (_tool == Tool.Rotate && !ax && !ay) { ax = _rotateAxis == 2; ay = _rotateAxis == 1; }
        if (_tool == Tool.Scale && !ax && !ay && !az) { ax = _scaleAxis == 1; ay = _scaleAxis == 2; az = _scaleAxis == 3; }
        // dirt, like the paint gun: the wheel switches the mode (area / sphere / block); + / - set the sphere's size
        if (_dragStart.HasValue && _tool is Tool.Dirt or Tool.DirtColumn)
        {   // while sweeping: the wheel sets the dirt's height in 0.5 m steps (shown live)
            _dirtWheelRaise = Math.Clamp((double.IsNaN(_dirtWheelRaise) ? _dirt.RaiseUu : _dirtWheelRaise) + dir * 50, 10, 2000);
            UpdateCrosshair();
            ShowStatus($"Dirt height {_dirtWheelRaise / 100:0.0} m (wheel)");
            return;
        }
        if (_tool is Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob)
        {
            int i = Array.IndexOf(DirtModes, _tool);
            SetTool(DirtModes[Mathf.PosMod(i - dir, DirtModes.Length)]);
            ShowStatus($"Dirt: {DirtModeName(_tool)}");
            return;
        }

        if (_tool == Tool.Water && _waterStart == null)
        {   // like dirt: the wheel switches the mode (Box / Pool); + / - set the depth (the wheel too while dragging a box)
            _waterPool = !_waterPool; _fillPreviewAt = null;
            UpdateKeymap(); UpdatePaintStrip();
            ShowStatus(_waterPool ? "Water: Pool (click a point: fills to the walls around it)" : "Water: Box (drag a rectangle)");
            return;
        }
        if (_tool == Tool.Water) { WaterDepthStep(dir); return; }   // while sweeping: the box is flat, the wheel sets how deep it fills
        // the aimed object wins over a selection it is not part of (scrolling at one object turned another, selected one)
        var aimedObj = PickObject(AimPoint());
        var targets = aimedObj != null && !_objects.Selected.Contains(aimedObj) ? new List<PlacedObject> { aimedObj } : Targets();
        if (targets.Count == 0) { ShowStatus("Aim at an object (or select some) first."); return; }
        Remember(_tool == Tool.Rotate ? "rotate" : "scale");
        foreach (var o in targets)
        {
            if (_tool == Tool.Rotate)
            {
                int axis = ax ? 2 : ay ? 1 : 0;
                TurnAboutCentre(o, axis, SnapTurn(o, axis, 0, dir));   // with Snap: onto the next multiple of 10°   // around the fixed world directions, like the gizmo's rings
            }
            else if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game or PrefabKind.Goal)
            {
                float f = dir > 0 ? 1.1f : 1 / 1.1f;
                var s = o.Size;
                if (ax) s.X *= f; else if (ay) s.Y *= f; else if (az) s.Z *= f; else s *= f;
                o.Size = new Vector3(Mathf.Clamp(s.X, 5, 20000), Mathf.Clamp(s.Y, 5, 20000), Mathf.Clamp(s.Z, 5, 20000));
            }
            _objects.Refresh(o);
        }
        ObjectsChanged();
    }

    /// <summary>What a tool acts on: the selection, else the object under the crosshair.</summary>
    List<PlacedObject> Targets()
    {
        if (_objects.Selected.Count > 0) return _objects.Selected.ToList();
        var o = PickObject(AimPoint());
        return o != null ? new List<PlacedObject> { o } : new List<PlacedObject>();
    }

    /// <summary>Test runs aim here instead of the crosshair / mouse.</summary>
    Vector2? _aimOverride;
    Vector2 AimPoint() => _aimOverride ?? (Input.MouseMode == Input.MouseModeEnum.Captured ? GetViewport().GetVisibleRect().Size / 2 : GetViewport().GetMousePosition());

    static float Wrap(float deg) => Mathf.PosMod(deg + 180, 360) - 180;

    /// <summary>Glow on the object a tool would act on, and a short hint under the crosshair.</summary>
    void UpdateHoverAndHint()
    {
        bool objectTool = _tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale or Tool.Paint or Tool.Delete or Tool.Duplicate;
        var aimed = objectTool && !_moving && !ToolMenusOpen ? PickObject(AimPoint()) : null;
        if (_tool == Tool.Delete && aimed != null && WaterBeforeObject(AimPoint())) aimed = null;   // the water in front goes first
        _objects.SetHover(aimed);
        UpdateTerrainHover(objectTool, aimed);
        string name = aimed?.Prefab?.Name;
        if (GizmoDragging || _goalDrag) return;
        if (_goalHot && GoalSelected is PlacedObject gs) { _crosshair.Hint = $"Hold left and drag: target water depth {TargetOf(gs):0} cm"; return; }
        if (_hotHandle >= 0 && !GizmoDragging && SelectedPool != null) { _crosshair.Hint = "Hold left and drag: water level up / down"; return; }
        if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle)
        {
            int a = _handles[_hotHandle].Axis;
            _crosshair.Hint = _tool switch
            {
                Tool.Move => $"Hold left and drag: move along {"XYZ"[a]}",
                Tool.Rotate => $"Hold left and drag: {RotateAxisNames[a]}",
                _ => a == 3 ? "Hold left and drag: all sides"
                    : Stretching ? $"Hold left and drag: stretch {ScaleAxisNames[a + 1]} (the other side stays)" : $"Hold left and drag: {ScaleAxisNames[a + 1]}   ·   Ctrl: stretch",
            };
            return;
        }
        var swept = _tool == Tool.Water ? SweptWater(AimPoint()) : null;   // once per frame: hint and preview
        _crosshair.Hint = _moving ? "Let go to drop it"
            : _tool switch
            {
                Tool.Rotate => name != null ? $"Scroll to turn the {name}" : _objects.Selected.Count > 0 ? "Scroll to turn the selection" : "Aim at an object",
                Tool.Scale => name != null ? $"Scroll to resize the {name}" : _objects.Selected.Count > 0 ? "Scroll to resize the selection" : "Aim at an object",
                Tool.Move => name != null ? $"Hold left to move the {name}" : "Aim at an object",
                Tool.Select when _selStart != null && SelectRect(AimPoint()) is var (smin, smax) =>
                    $"{smax.X - smin.X:0.0} x {smax.Z - smin.Z:0.0} m, {_selHeight:0.0} m high   ·   wheel: height",
                Tool.Select => name != null ? $"Click to select the {name}" : "",
                Tool.Duplicate => name != null ? $"Hold left to copy and move the {name}" : "Aim at an object",
                Tool.Delete => name != null ? $"Click to delete the {name}"
                    : AimedTerrain(AimPoint()).Kind is var tk and not Terrain.None ? $"Click to delete this {TerrainName(tk)}" : "Aim at an object, dirt or water",
                Tool.Place when _template?.PrefabId == "ramp" && _zoopStart == null => $"Ramp: tilt {_template.Pitch:0}° (+ / -), wheel turns",
                Tool.Place when _zoopStart != null || _placeHint != null && _snapEdge != null => _placeHint,
                Tool.Place => _placeHint ?? "",
                Tool.DirtSphere => $"Hold: paint dirt, brush {_sphereRadius * 0.6:0.0} m wide, height {BrushLifts[_brushLift]:0.###}   ·   + / - size, B height",
                Tool.DirtBlob => $"Click: a blob {_sphereRadius * 0.6:0.0} m wide {(_blobSunk ? "sunk in halfway" : "on top")}   ·   + / - size, B sunk",
                Tool.Dirt or Tool.DirtColumn when _dragStart.HasValue && _sweptDirt is DirtAreas.Area sa =>
                    $"{(sa.X1 - sa.X0 + 1) * 0.3:0.0} x {(sa.Y1 - sa.Y0 + 1) * 0.3:0.0} m, {(double.IsNaN(_dirtWheelRaise) ? (double.IsNaN(sa.Raise) ? _dirt.RaiseUu : sa.Raise) : _dirtWheelRaise) / 100:0.0} m high   ·   wheel: height",
                Tool.DirtColumn => "Sweep: a block (straight sides, digs away quickly)   ·   fly up to raise it",
                Tool.Water when swept is WaterLayer.Body wb =>
                    $"{(wb.X1 - wb.X0 + 1) * 0.15:0.0} x {(wb.Y1 - wb.Y0 + 1) * 0.15:0.0} m, surface {(wb.Level - _water.LowestGround(wb)) / 100:0.0} m over the lowest ground   ·   the corner follows the cursor",
                Tool.Water when _waterPool && _fillLeaks => $"Pool: no preview: open to the map edge, or over {_fillTried * 0.0225:#,0} m² (a click checks up to {PoolCap * 0.0225:#,0} m²)",
                Tool.Water when _waterPool && _fillPreviewAt != null && _fillCells > 0 => $"Pool: click fills the basin (blue circle), {_fillCells * 0.0225:#,0.0} m², {_waterDepth:0} cm deep   ·   + / - depth",
                Tool.Water when _waterPool && _previewJob != null => "Pool: looking at the basin ...",
                Tool.Water => _waterPool ? $"Pool: click inside a closed basin (max {PoolCap * 0.0225:#,0} m²), {_waterDepth:0} cm deep   ·   + / - depth   ·   wheel: Box" : $"Box: drag a rectangle, {_waterDepth:0} cm deep   ·   wheel: Pool",
                _ => "",
            };
        if (swept is WaterLayer.Body wcur)
        {
            var psw = System.Diagnostics.Stopwatch.StartNew();
            _water.ShowPreview(wcur);
            Prof("sweep: box mesh", psw);
        }
        if (_tool == Tool.DirtSphere && !ToolMenusOpen && DirtSphereAt() is Vector3 sc)
            _dirt.ShowSpherePreview(new DirtAreas.Sphere(sc.X, sc.Y, sc.Z, _sphereRadius));
        else _dirt.ShowSpherePreview(null);
        if (_tool == Tool.DirtBlob && !ToolMenusOpen && BlobAt() is Vector3 bc)
            _dirt.ShowBlobPreview(new DirtAreas.Sphere(bc.X, bc.Y, bc.Z, _sphereRadius), _blobSurface);
        else _dirt.ShowBlobPreview(null);
    }

    /// <summary>Time per part of the frame, summed while a lag probe runs (`_profiling`).</summary>
    readonly Dictionary<string, double> _profMs = new();
    bool _profiling;
    void Prof(string key, System.Diagnostics.Stopwatch sw) { if (_profiling) _profMs[key] = _profMs.GetValueOrDefault(key) + sw.Elapsed.TotalMilliseconds; }

    /// <summary>Per frame: ghost, move drag, wheel speed, panel numbers.</summary>
    void ProcessTools()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (_waterStale && !_moving) { _waterStale = false; _water.RebuildSoon(); Prof("water redraw", sw); sw.Restart(); }
        UpdateGhost(); Prof("ghost", sw); sw.Restart();
        UpdateHoverAndHint(); Prof("hover and hint", sw); sw.Restart();
        UpdateMove(); Prof("move", sw); sw.Restart();
        if (_fpsLabel?.Visible == true) _fpsLabel.Text = $"{Engine.GetFramesPerSecond():0} FPS";
        UpdateBrushSizeHeld(GetProcessDeltaTime());
        UpdateSphereStroke();
        UpdateFillPreview(); Prof("fill preview", sw); sw.Restart();
        UpdateSelectBox();
        UpdateGizmo(); Prof("gizmo", sw); sw.Restart();
        UpdateSpikes(); Prof("grid spikes", sw); sw.Restart();
        UpdateMidpoints(); Prof("midpoints", sw); sw.Restart();
        _objects.UpdateIntersections(); Prof("intersections", sw); sw.Restart();   // yellow lines where the selection cuts into another block
        SyncTerrainProxies(); Prof("terrain proxies", sw); sw.Restart();   // dirt / water boxes write their changes into the dirt and water
        UpdatePositionBubble(); Prof("position bubble", sw); sw.Restart();
        SyncPropsNumbers(); Prof("props numbers", sw);
    }
}

public partial class EditorScreen
{
    /// <summary>The position bubble: the tool, the aimed point and the selection, in metres (game axes x / y / z).</summary>
    void UpdatePositionBubble()
    {
        if (_posBubble == null) return;
        static string M(Vector3 u) => $"x {u.X / 100:0.0}   y {u.Y / 100:0.0}   z {u.Z / 100:0.0} m";
        string tool = _toolLabel.Text.Replace("Tool: ", "");
        if (_posTool.Text != tool) _posTool.Text = tool;
        var hit = ToolMenusOpen ? new Godot.Collections.Dictionary() : Ray(AimPoint(), uint.MaxValue);
        string aim = hit.Count > 0 && hit["position"].AsVector3() is var g ? "Aim:   " + M(new Vector3(g.X * 100, g.Z * 100, g.Y * 100)) : "Aim:   (sky)";
        if (_posAim.Text != aim) _posAim.Text = aim;
        var sel = _objects.Selected;
        string s = sel.Count == 0 ? "" : sel.Count == 1 && sel.First() is var o ? $"{(o is TerrainProxy tpb ? tpb.Name : o.Prefab?.Name ?? o.PrefabId)}:   {M(o.Position)}" : $"{sel.Count} objects selected";
        if (_posSel.Text != s) { _posSel.Text = s; _posSel.Visible = s != ""; }
    }
}

public partial class EditorScreen
{
    /// <summary>Drag a field's label left / right to change its value, like other editors (one step per 4 pixels; Shift
    /// for fine steps). The cursor turns into a left-right arrow over the label.</summary>
    static void DragToChange(Label label, SpinBox spin)
    {
        label.MouseFilter = Control.MouseFilterEnum.Stop;
        label.MouseDefaultCursorShape = Control.CursorShape.Hsize;
        label.TooltipText = (string.IsNullOrEmpty(label.TooltipText) ? "" : label.TooltipText + "\n") + "Drag left / right to change (Shift: fine)";
        bool dragging = false; float acc = 0;
        label.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb) { dragging = mb.Pressed; acc = 0; label.AcceptEvent(); }
            else if (e is InputEventMouseMotion mm && dragging)
            {
                acc += mm.Relative.X / (mm.ShiftPressed ? 40f : 4f);
                int steps = (int)acc;
                if (steps != 0) { acc -= steps; spin.Value += steps * spin.Step; }
                label.AcceptEvent();
            }
        };
    }
}
