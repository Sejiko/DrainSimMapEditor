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
        UpdateToolLabel();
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

    // ---------------------------------------------------------------- history (dirt and objects)
    /// <summary>Remember the state before a change. Steps of the same kind in quick succession (wheel notches, typing a number) merge.</summary>
    void Remember(string op = null)
    {
        ulong now = Time.GetTicksMsec();
        if (op != null && op == _lastOp && now - _lastOpMs < 900) { _lastOpMs = now; return; }
        _lastOp = op; _lastOpMs = now;
        _undo.Add(Capture());
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
    }

    Snapshot Capture() => new(_dirt.Areas.ToArray(), _dirt.Spheres.ToArray(), _objects.Objects.Select(o => o.Clone()).ToArray(), _water.Bodies.ToArray(),
        _objects.Objects.Select((o, i) => (o, i)).Where(t => _objects.Selected.Contains(t.o)).Select(t => t.i).ToArray());

    bool UndoRedo(bool redo)
    {
        var from = redo ? _redo : _undo;
        var to = redo ? _undo : _redo;
        if (from.Count == 0) return false;
        if (_moving) EndMove();
        to.Add(Capture());
        var s = from[^1]; from.RemoveAt(from.Count - 1);
        _lastOp = null;
        _objects.Objects.Clear();
        _objects.Objects.AddRange(s.Objects.Select(o => o.Clone()));
        _objects.Rebuild();
        _objects.SetSelection(s.Selected.Where(i => i < _objects.Objects.Count).Select(i => _objects.Objects[i]));   // the selection comes back too
        UpdateProps();
        _water.Bodies.Clear(); _water.Bodies.AddRange(s.Water);
        _dirt.SetState(s.Areas, s.Spheres);
        _water.Rebuild();
        ObjectsChanged();
        return true;
    }

    /// <summary>One step of the water depth (10 cm up to 2 m, then 50 cm, from 10 m 1 m), up to the water ceiling.</summary>
    void WaterDepthStep(int dir)
    {
            double step = _waterDepth + (dir < 0 ? -1 : 0) < 200 ? 10 : _waterDepth + (dir < 0 ? -1 : 0) < 1000 ? 50 : 100;   // 10 cm up to 2 m, then 50 cm, from 10 m 1 m
            // at most up to the game's water ceiling (product owner 2026-12-16): the surface stops at WaterCeilingZ over the
            // ground under the sweep's start (or the aim)
            double ground = _waterStart != null ? _waterStartZ
                : GroundCell(AimPoint()) is Vector2I av ? WaterStartGround(av) : Formats.GameUnits.DefaultSurfaceZ;
            double cap = Math.Max(10, Math.Floor((Formats.GameUnits.WaterCeilingZ - ground) / 10) * 10);
            _waterDepth = Math.Clamp(_waterDepth + dir * step, 10, cap);
            _fillPreviewAt = null; UpdateKeymap(); UpdatePaintStrip();
            if (_waterDepth >= cap && dir > 0) ShowStatus($"Water depth {_waterDepth / 100:0.0} m: the surface is at the water ceiling ({Formats.GameUnits.WaterCeilingZ / 100:0.##} m), the game sees no ground above it");
            else if (_waterStart != null) ShowStatus($"Water depth {_waterDepth / 100:0.0} m (wheel)");
    }
    /// <summary>Water mode: Pool (one point, filled to the walls around it) or Box (a dragged rectangle).</summary>
    bool _waterPool;
    /// <summary>The most cells a Pool may fill (about 9,000 m², 95 x 95 m); more counts as not enclosed. Was 100,000
    /// (2,250 m²): the dam's 3,776 m² basin (153 x 25 m) was refused (PO 2026-12-19). A fill takes about 1.4 ms per
    /// 1,000 cells (240 ms for the dam), so a click on open ground costs at most about 0.6 s.</summary>
    const int PoolCap = 400000;
    /// <summary>The most cells the aim preview searches (about 340 m²); bigger basins show no preview, the click checks them.</summary>
    const int PreviewCap = 15000;
    int _fillTried = PoolCap;
    bool _waterStale;
    string _waterShapeKey;

    /// <summary>What the export's water depends on among the objects (SceneExporter.WriteImages): water-holding building
    /// pieces and water blockers, with their place, turn, size and settings; plus the water bodies themselves.</summary>
    string WaterShapeKey()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in _objects.Objects)
            if (o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater || o.PrefabId == "water_blocker")
                sb.Append(o.PrefabId).Append(o.Position).Append(o.Size).Append(o.Yaw).Append(',').Append(o.Pitch).Append(',').Append(o.Roll)
                  .Append(o.Settings == null ? "" : string.Join(",", o.Settings.Select(kv => kv.Key + "=" + kv.Value))).Append(';');
        foreach (var b in _water.Bodies) sb.Append(b).Append('|');
        return sb.ToString();
    }
    void ObjectsChanged()
    {
        _fillPreviewAt = null; _poolPreview = null; _previewWorld++;   // pieces changed: the fill preview searches again
        // the drawn water is the export's: walls cut it (redrawn once per frame at most). Only pieces that hold water and
        // water blockers shape it: placing a pak model, cone or lamp redrew it too, ~0.6 s a click on the dam level (PO
        // 2026-12-18: "placing models down is laggy")
        string key = WaterShapeKey();
        if (key != _waterShapeKey) { _waterShapeKey = key; _waterStale = _water.Bodies.Count > 0; }
        UpdateRequired();
        _dirty = true;
        UpdateSavedLabel();
        UpdateDirtLabel();
        UpdateProps();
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
        else if (e is InputEventMouseButton && MouseLook && Input.MouseMode == Input.MouseModeEnum.Captured)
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
                        FillWater(p0, pre); _fillPreviewAt = null; _poolPreview = null; _water.ShowPreviewMany(null); _water.RebuildSoon();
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
                    _water.Rebuild();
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
            _waterPool = !_waterPool; _fillPreviewAt = null; _water.ShowPreviewMany(null);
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

    // ---------------------------------------------------------------- picking
    /// <summary>The aim ray as a physics-style result (position, normal, rid; empty when nothing), read from the shared
    /// aim model (00-a): the mask says what is looked for, see KindsOfMask.</summary>
    Godot.Collections.Dictionary Ray(Vector2 screen, uint mask, Rid[] exclude = null)
    {
        var (kinds, blockers) = KindsOfMask(mask);
        return AimDict(Aim(screen, kinds, blockers, AimMaxM, exclude));
    }
    static Godot.Collections.Dictionary AimDict(AimHit? h) => h is AimHit a
        ? new Godot.Collections.Dictionary { ["position"] = a.Position, ["normal"] = a.Normal, ["rid"] = a.Rid }
        : new Godot.Collections.Dictionary();

    /// <summary>The object the tools act on: the nearest pickable one in front of dirt and ground, or the one V cycled to
    /// (feature 8: objects at the same spot).</summary>
    PlacedObject PickObject(Vector2 screen)
    {
        var list = PickCandidates(screen);
        if (list.Count == 0) return null;
        string key = CycleKey(list) + TerrainCycleKey(screen);
        if (_cycleKey != key) { _cycleKey = key; _cycle = 0; }
        int total = list.Count + AimedTerrains(screen).Count;
        int i = _cycle % total;
        // water whose surface is in front of the object (a pool over a floor piece) comes first: water has no collider, so
        // the ray went through it and a click took the floor under the pool (PO 2026-12-19: no Pool gizmo, F7 did nothing)
        if (WaterBeforeObject(screen)) return i >= 1 && i <= list.Count ? list[i - 1] : null;
        return i < list.Count ? list[i] : null;   // null: V cycled to the dirt / water behind (SelectAt takes its box)
    }

    /// <summary>Surface point under the crosshair (ground, dirt or objects) in Unreal uu, null when nothing is hit.</summary>
    Vector3? SurfaceAt(Vector2 screen, Rid[] exclude = null)
    {
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer, exclude);
        if (hit.Count == 0) return null;
        var p = hit["position"].AsVector3();
        return new Vector3(p.X * 100, p.Z * 100, p.Y * 100);
    }

    /// <summary>Surface point and its normal (both Unreal) under the crosshair.</summary>
    (Vector3 Point, Vector3 Normal)? SurfaceHitAt(Vector2 screen, Rid[] exclude = null)
    {
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer, exclude);
        if (hit.Count == 0) return null;
        var p = hit["position"].AsVector3(); var n = hit["normal"].AsVector3();
        return (new Vector3(p.X * 100, p.Z * 100, p.Y * 100), new Vector3(n.X, n.Z, n.Y));
    }

    /// <summary>Snap to the water grid (15 cm; PO: was 0.5 m) and read the surface height again at the snapped spot (on slopes and edges the
    /// height under the crosshair is not the height under the snapped point).</summary>
    Vector3 Snapped(Vector3 uu, Rid[] exclude = null)
    {
        if (!_snap) return uu;
        var s = new Vector3(Mathf.Snapped(uu.X, WaterGrid), Mathf.Snapped(uu.Y, WaterGrid), uu.Z);
        var top = WorldCoords.FromUnreal(s.X, s.Y, uu.Z + 300);
        using var q = PhysicsRayQueryParameters3D.Create(top, top + Vector3.Down * 6, 1u | ObjectLayer.PickLayer);
        q.Exclude = WithZones(exclude);   // volumes (goal area) are no floor
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count > 0) s.Z = hit["position"].AsVector3().Y * 100;
        return s;
    }

    void SelectAt(Vector2 screen, bool add, bool same = false)
    {
        PlacedObject o = PickObject(screen);
        if (o == null && TerrainProxyAt(screen) is TerrainProxy tp)
        {   // dirt or water: its box (blue); the same piece clicked again stays the same box
            o = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault(x => SameTerrain(x, tp)) ?? tp;
            same = false;
            ShowStatus($"Selected the {tp.Name}{(tp.CanTurn ? "" : tp.Kind is TerrainProxy.Kinds.Blob ? " (moves and scales evenly)" : (tp.Kind is TerrainProxy.Kinds.Water ? " (moves and resizes in 15 cm cells, no turning)" : " (moves and resizes in 30 cm columns, no turning)"))}.");
        }
        if (same && o != null)
        {   // every object of the same kind: same prefab, size and material
            var all = _objects.Objects.Where(x => !x.Hidden && !x.Locked && x.PrefabId == o.PrefabId && x.Material == o.Material && (x.Size - o.Size).Length() < 1).ToList();
            _objects.SetSelection(all);
            ShowStatus($"Selected {all.Count} × {o.Prefab?.Name ?? o.PrefabId} (same size and material).");
            UpdateProps();
            return;
        }
        var sel = add ? _objects.Selected.ToList() : new List<PlacedObject>();
        if (o != null) { if (add && sel.Contains(o)) sel.Remove(o); else sel.Add(o); }
        _objects.SetSelection(sel);
        UpdateProps();
    }

    // ---------------------------------------------------------------- placing
    string _placeHint;

    void UpdateGhost()
    {
        // a zoop ends on the left button's release; when that release went to a panel instead, the editor stayed
        // in zoop mode and nothing snapped any more. The button's state decides now.
        if (_zoopStart != null && !(_testLeftHeld ?? Input.IsMouseButtonPressed(MouseButton.Left))) EndZoop();
        if (_zoopStart != null && _tool == Tool.Place) { UpdateZoop(); return; }
        if (_tool != Tool.Place || _template == null || ToolMenusOpen) { _snapEdge = null; if (_ghost != null) { _objects.ShowGhost(null, true); _ghost = null; } return; }
        FollowView();
        var at = AimPoint();   // the crosshair (or the mouse when it is free; tests set it)
        if (SurfaceAt(at) is not Vector3 hit) { _objects.ShowGhost(null, true); _ghost = null; return; }
        _snapEdge = null;
        _ghost = _template.Clone();
        if (_ghost.Prefab?.Sticks == true && SurfaceHitAt(at) is var (sp, sn))
        {   // stick to the aimed surface, facing out of it
            _ghost.FaceAlong(sn);
            _ghost.Position = sp;
            _objects.ShowGhost(_ghost, true);
            return;
        }
        if (_ghost.Prefab?.WallMount == true && SurfaceHitAt(at) is var (wp, wn) && Mathf.Abs(wn.Z) < 0.5f)
        {   // on a wall: the back against it, upright
            _ghost.MountAt(wp, wn);
            _objects.ShowGhost(_ghost, true);
            return;
        }
        if (_ghost.Prefab?.StandsOn == true && SurfaceHitAt(at) is var (gp, gn) && gn.Z > 0.5f)   // slopes up to 60°; walls: upright as usual
        {   // stand on the aimed surface, upright along its normal
            _ghost.StandOn(gn);
            _ghost.Position = gp + _ghost.UnrealAxes().Z * _ghost.BottomLiftUu();
            _objects.ShowGhost(_ghost, true);
            return;
        }
        if (!IsPiece(_ghost) && SurfaceHitAt(at) is var (fp, fn) && Mathf.Abs(fn.Z) < 0.5f)
        {   // aimed at the side of a wall or object: centred on the aimed spot at its height (a pipe goes through the
            // wall). The grid snap moved the point into the wall and then found the wall's top: the piece landed up there.
            _ghost.Position = fp - _ghost.TurnedOffset();   // the visual centre on the spot (game objects pivot at their base)
            _objects.ShowGhost(_ghost, true);
            _placeHint = "On the side: centred on the aimed spot   ·   move it with the Move tool";
            return;
        }
        var pos = Snapped(hit);
        pos.Z += _ghost.HalfHeightUu();
        _ghost.Position = pos;
        AlignToWaterGrid(_ghost, size: true);   // edges on the game's water grid
        StackOnPiece(_ghost, hit, at);
        if (_ghost.Prefab?.Kind == PrefabKind.Goal) LiftGoalOverDirt(_ghost);
        bool snapped = SnapToPiece(_ghost, hit);
        if (!snapped && PickObject(at) is null) snapped = SnapBesidePiece(_ghost);   // aimed at the ground beside a piece
        if (_zoopStart != null) { UpdateZoop(); return; }
        _objects.ShowGhost(_ghost, true);
        _placeHint = snapped ? "Snapped (yellow: where they meet)   ·   aim at the middle to stack instead"
            : CanZoop ? "Click to place   ·   hold and pull for a row" : null;
    }

    /// <summary>
    /// Stacking (a wall aimed at the middle of a wall's top landed on the ground next to it, because the grid
    /// snap read the height at the snapped spot, off the thin top): aimed at the top face of an upright building piece,
    /// the held piece stands on that top. Same footprint: exactly on it, with the same turn. Edge snapping still wins near
    /// the edges (it runs after this).
    /// </summary>
    void StackOnPiece(PlacedObject ghost, Vector3 hit, Vector2 at)
    {
        if (!IsPiece(ghost) || PickObject(at) is not PlacedObject under || !IsPiece(under)) return;
        var (_, _, uz) = under.UnrealAxes();
        if (uz.Z < 0.995f) return;   // only level tops
        var c = under.Position + under.TurnedOffset();
        float top = c.Z + under.Size.Z / 2;
        if (hit.Z < top - 2) return;   // aimed at a side, not the top
        bool same = (Mathf.Abs(ghost.Size.X - under.Size.X) < 1 && Mathf.Abs(ghost.Size.Y - under.Size.Y) < 1)
                    || (Mathf.Abs(ghost.Size.X - under.Size.Y) < 1 && Mathf.Abs(ghost.Size.Y - under.Size.X) < 1);
        if (_snap && same && Mathf.Abs(ghost.Pitch) < 0.01f && Mathf.Abs(ghost.Roll) < 0.01f)
        {
            if (Mathf.Abs(ghost.Size.X - under.Size.X) < 1) ghost.Yaw = under.Yaw; else ghost.Yaw = under.Yaw + 90;
            ghost.Position = new Vector3(c.X, c.Y, top + ghost.HalfHeightUu()) - ghost.TurnedOffset() with { Z = 0 };
            return;
        }
        ghost.Position = ghost.Position with { Z = top + ghost.HalfHeightUu() };
    }

    void PlaceHeld()
    {
        if (_ghost == null) { ShowStatus("Aim at the ground to place it."); return; }
        Remember();
        var o = _ghost.Clone();
        if (o.Prefab.Unique) _objects.Objects.RemoveAll(x => x.PrefabId == o.PrefabId);
        _objects.Objects.Add(o);
        _objects.Rebuild();
        ShowStatus(o.Prefab.Unique ? $"{o.Prefab.Name} placed (there is only one)." : "");
        ObjectsChanged();
    }

    /// <summary>Dirt brush at the crosshair: centre a little below the surface, so it sits half buried like the game's brush.
    /// 2.2: column and height come from one aimed point, the nearest of: the physics hit (ground, placed dirt, objects),
    /// the stroke being painted (it has no colliders until let go; its recent tail is skipped, else a stroke would climb
    /// its own end), and a dirt ball the camera is inside (rays do not see a shape they start in: its inner wall).</summary>
    Vector3? DirtSphereAt()
    {
        var screen = AimPoint();
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        float best = float.MaxValue;
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer);
        if (hit.Count > 0) best = hit["position"].AsVector3().DistanceTo(from);
        void Ball(double x, double y, double z, double r, bool onlyInside)
        {
            var c = WorldCoords.FromUnreal(x * Formats.GameUnits.Voxel, y * Formats.GameUnits.Voxel, Formats.GameUnits.VoxelToWorldZ(z));
            float rr = (float)(r * Formats.GameUnits.Voxel / 100);
            var oc = from - c;
            float b = oc.Dot(dir), q = oc.LengthSquared() - rr * rr, disc = b * b - q;
            if (disc < 0) return;
            float sq = Mathf.Sqrt(disc), t = q < 0 ? -b + sq : -b - sq;   // inside: where the ray leaves the ball
            if (onlyInside && q >= 0 || t <= 0) return;
            if (t < best) best = t;
        }
        foreach (var sp in _dirt.Spheres) Ball(sp.X, sp.Y, sp.Z, sp.R, onlyInside: true);
        if (_sphereStroke && _strokePath.Count > 1)
        {
            float tail = 0; int i = _strokePath.Count - 1;
            for (; i > 0 && tail < _sphereRadius * 2.5; i--)
                tail += new Vector2(_strokePath[i].X - _strokePath[i - 1].X, _strokePath[i].Y - _strokePath[i - 1].Y).Length();
            for (int k = 0; k <= i && tail >= _sphereRadius * 2.5; k++) Ball(_strokePath[k].X, _strokePath[k].Y, _strokePath[k].Z, _sphereRadius, false);
        }
        Vector3? aimed = best < float.MaxValue ? from + dir * best : GroundPoint(screen);
        if (aimed is not Vector3 p) return null;
        var v = DirtAreas.VoxelAt(p);
        if (!DirtAreas.Inside(v)) return null;
        double surface = best < float.MaxValue ? p.Y * 100 : _dirt.SurfaceUu(v.X, v.Y);
        double lift = _sphereRadius * BrushLifts[_brushLift];   // the B height: the centre this part of the radius above the surface (voxels)
        double z = Formats.GameUnits.WorldZToVoxel(surface) + lift;
        return new Vector3(v.X + 0.5f, v.Y + 0.5f, (float)z);
    }


    /// <summary>2.3 brush height (product owner): B toggles three states, the centre 0, 0.333 or 0.5 of the radius above the
    /// aimed surface (half sunk, a third of the radius up, halfway between bottom and middle on the surface). Session only.</summary>
    int _brushLift;
    static readonly double[] BrushLifts = { 0, 0.4, 0.65 };
    string LiftText => _brushLift == 0 ? "0 (centre on the surface)" : $"{BrushLifts[_brushLift]:0.0#} (centre {BrushLifts[_brushLift]:0.0#} of the radius up)";

    bool _blobSunk;   // Blob: sunk into the ground halfway instead of sitting on top
    double _blobSurface;   // voxel z of the surface under the blob (for the preview's ground ring)

    /// <summary>Blob (the old single-ball mode): one ball of dirt on top of the aimed surface (its bottom touching it, a
    /// tenth of a radius sunk so it joins), or with B sunk in halfway (centre on the surface).</summary>
    Vector3? BlobAt()
    {
        if (GroundVoxel(AimPoint()) is not Vector2I v || !DirtAreas.Inside(v)) return null;
        var hit = SurfaceAt(AimPoint());
        double surface = hit.HasValue ? hit.Value.Z : _dirt.SurfaceUu(v.X, v.Y);
        _blobSurface = Formats.GameUnits.WorldZToVoxel(surface);
        double z = _blobSurface + (_blobSunk ? 0 : _sphereRadius * 0.9);
        return new Vector3(v.X + 0.5f, v.Y + 0.5f, (float)z);
    }

    void PlaceBlob()
    {
        if (BlobAt() is not Vector3 c) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        var sp = new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius);
        if (_dirt.SphereCovered(sp)) { ShowStatus("There is a blob like this here already."); return; }
        _dirt.AddSphere(sp);
        ShowStatus("");
    }

    /// <summary>Sphere brush, pressed: start recording a stroke (nothing is placed until the button is let go).</summary>
    void PlaceDirtSphere()
    {
        if (DirtSphereAt() is not Vector3 c) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        _sphereStroke = true;
        _strokePath.Clear();
        _strokePath.Add(c);
        _strokeStartMs = Time.GetTicksMsec();
        _dirt.ShowStrokePreview(new[] { new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius) });
        ShowStatus("Paint the path; let go to place it as one smooth stroke (hold still to make it taller).");
    }

    // the stroke being recorded (voxel coordinates of the sphere centres along the aim)
    bool _sphereStroke;
    bool? _testLeftHeld;   // test runs: the left button "held"
    readonly List<Vector3> _strokePath = new();
    ulong _strokeStartMs;

    /// <summary>While the button is held: record the path where the crosshair hits (a point each quarter radius sideways)
    /// and show it as a see-through tube. Let go: the path becomes a smooth spline, placed evenly as one stroke (one undo
    /// step, drawn as one tube). A press without moving makes one sphere; holding it longer makes it taller.</summary>
    void UpdateSphereStroke()
    {
        if (!_sphereStroke) return;
        bool held = _tool == Tool.DirtSphere && (_testLeftHeld ?? Input.IsMouseButtonPressed(MouseButton.Left));
        if (!held) { FinishStroke(); return; }
        if (DirtSphereAt() is not Vector3 c) return;
        var last = _strokePath[^1];
        if (new Vector2(c.X - last.X, c.Y - last.Y).Length() < _sphereRadius * 0.25) return;
        _strokePath.Add(c);
        // the preview is the same smooth spline the stroke will be (the raw points showed every wobble of the aim)
        _dirt.ShowStrokePreview(SmoothStroke(_strokePath, (float)_sphereRadius).Select(p => new DirtAreas.Sphere(p.X, p.Y, p.Z, _sphereRadius)).ToList());
    }

    void FinishStroke()
    {
        _sphereStroke = false;
        _dirt.ShowStrokePreview(null);
        if (_strokePath.Count == 0) return;
        int id = _dirt.NextStrokeId();
        float r = (float)_sphereRadius;
        var spheres = new List<DirtAreas.Sphere>();
        float length = 0;
        for (int i = 1; i < _strokePath.Count; i++) length += new Vector2(_strokePath[i].X - _strokePath[i - 1].X, _strokePath[i].Y - _strokePath[i - 1].Y).Length();
        if (length < r * 0.5f)
        {   // a press in place: one sphere, taller the longer it was held (0.12 radii per 0.1 s, at most 4 radii)
            var c = _strokePath[0];
            int extra = (int)Math.Min(33, (Time.GetTicksMsec() - _strokeStartMs) / 100);
            for (int k = 0; k <= extra; k++) spheres.Add(new DirtAreas.Sphere(c.X, c.Y, c.Z + k * r * 0.12f, r, extra > 0 ? id : 0));
        }
        else
            spheres.AddRange(SmoothStroke(_strokePath, r).Select(q => new DirtAreas.Sphere(q.X, q.Y, q.Z, r, id)));
        _dirt.AddStroke(DirtAreas.SimplifyStroke(spheres));   // only the points the shape needs (straight parts: one segment)
        _strokePath.Clear();
        ShowStatus(spheres.Count > 1 ? "Stroke placed. Ctrl+Z takes it back; right click removes it." : "");
    }

    /// <summary>A recorded path made smooth: points kept about 0.75 radii apart, a Catmull-Rom spline through them, and
    /// a point every quarter radius along it (the stroke's spheres, and its preview).</summary>
    static List<Vector3> SmoothStroke(IReadOnlyList<Vector3> path, float r)
    {
        var keys = new List<Vector3> { path[0] };
        foreach (var p in path.Skip(1))
            if (new Vector2(p.X - keys[^1].X, p.Y - keys[^1].Y).Length() >= r * 0.75f) keys.Add(p);
        if (path.Count > 1 && keys[^1] != path[^1]) keys.Add(path[^1]);
        var fine = new List<Vector3>();
        for (int i = 0; i + 1 < keys.Count; i++)
        {
            Vector3 p0 = keys[Math.Max(i - 1, 0)], p1 = keys[i], p2 = keys[i + 1], p3 = keys[Math.Min(i + 2, keys.Count - 1)];
            for (int s = 0; s < 16; s++) fine.Add(CatmullRom(p0, p1, p2, p3, s / 16f));
        }
        fine.Add(keys[^1]);
        float step = r * 0.25f, carry = 0;
        var outp = new List<Vector3> { fine[0] };
        for (int i = 1; i < fine.Count; i++)
        {
            float seg = fine[i].DistanceTo(fine[i - 1]);
            if (seg < 1e-5f) continue;
            float pos = step - carry;
            while (pos <= seg) { outp.Add(fine[i - 1].Lerp(fine[i], pos / seg)); pos += step; }
            carry = seg - (pos - step);
        }
        if (outp[^1].DistanceTo(fine[^1]) > step * 0.3f) outp.Add(fine[^1]);
        return outp;
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (3 * p1 - p0 - 3 * p2 + p3) * t3);
    }

    // ---------------------------------------------------------------- water fill
    /// <summary>Fill the room or basin around a column with water `_waterDepth` deep (above that column's ground): every
    /// column reachable from it whose ground lies below the water level and that no water-blocking piece (building pieces
    /// with "Water flows around it", water blockers) stands in. Stored as rectangles of one level. Refuses when the water
    /// would run out of the map or spread too far (no walls around).</summary>
    void FillWater(Vector2I start, FillResult pre = null)
    {
        if (!WaterLayer.Inside(start)) { ShowStatus("Water only fits inside the red border (the 153.6 m build area)."); return; }
        // Pool: one sample per cell, its centre: a cell is water when its centre is clear of walls (as close to turned walls
        // as the grid allows); the bodies are marked so the export keeps exactly these cells
        // capped: an open area froze the editor; the preview's search when it covers this click (no second search)
        var (rects, cells, leaks) = pre != null ? (pre.Rects, pre.Cells, pre.Leaks) : ComputeFill(start, PoolCap, rays: 1, edgeLeaks: true);
        if (pre != null) _fillLeakEdge = pre.LeakEdge;
        if (leaks)
        {   // say which: the way out (to close it), or the size (PO 2026-12-19: "can't add a pool into the dam")
            ShowStatus(_fillLeakEdge is Vector2I edge
                ? $"No pool here: the water is not enclosed, it runs out of the build area at x {edge.X * WaterLayer.CellUu / 100:0.0}, y {edge.Y * WaterLayer.CellUu / 100:0.0} m (the map edge is no wall). Close the basin there with a wall or higher ground."
                : $"No pool here: the water is not enclosed within {PoolCap * 0.0225:#,0} m² (an open area, or a bigger basin). Close it with walls or higher ground, or use Box (wheel).");
            return;
        }
        if (cells == 0) { ShowStatus("Nothing to fill here."); return; }
        Remember();
        int grp = _water.NewGroup(); _water.Bodies.AddRange(rects.Select(r => r with { Pool = true, Group = grp }));
        _water.RebuildSoon();   // the drawn water in the background (the whole map's pass: ~0.45 s on the dam)
        ObjectsChanged();
        ShowStatus($"Filled {cells * 0.0225:0.0} m² with {_waterDepth:0} cm of water. Right click removes it." + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
    }

    /// <summary>The warning when the level's standing water is over the played limit (WaterLayer.VolumeLimitM3); else null.</summary>
    string WaterVolumeWarning()
    {
        double v = _water.VolumeM3();
        return v > WaterLayer.VolumeLimitM3
            ? $"Too much standing water: {v:#,0} m³ (the game starts about {WaterLayer.VolumeLimitM3:#,0} m³ without spikes, e.g. 52 x 52 m, 50 m deep). Above that the water can glitch at the start."
            : null;
    }

    static readonly Vector2I[] Neighbours = { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down };
    /// <summary>A water-blocking piece's collision box (Unreal: centre, unit axes, half sizes).</summary>
    readonly record struct BlockerBox(Vector3 C, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Half);
    Dictionary<Vector2I, List<BlockerBox>> _blockerIndex;   // during a fill: the boxes by 4 m tile
    const float BlockerTileUu = 400;
    static Vector2I BlockerTile(float x, float y) => new(Mathf.FloorToInt(x / BlockerTileUu), Mathf.FloorToInt(y / BlockerTileUu));

    /// <summary>The collision boxes of the water-blocking pieces (building pieces that hold water, water blockers) in
    /// every 4 m tile they may reach into.</summary>
    Dictionary<Vector2I, List<BlockerBox>> BlockerIndex()
    {
        var index = new Dictionary<Vector2I, List<BlockerBox>>();
        foreach (var o in _objects.Objects)
        {
            if (!(o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater || o.PrefabId == "water_blocker")) continue;
            var (ax, ay, az) = o.UnrealAxes();
            var half = o.Size.Max(new Vector3(20, 20, 20)) / 2;   // the colliders are at least 20 cm
            var box = new BlockerBox(o.Position + o.TurnedOffset(), ax, ay, az, half);
            float r = half.Length() + 1;
            var t0 = BlockerTile(box.C.X - r, box.C.Y - r); var t1 = BlockerTile(box.C.X + r, box.C.Y + r);
            for (int x = t0.X; x <= t1.X; x++)
            for (int y = t0.Y; y <= t1.Y; y++)
            {
                var key = new Vector2I(x, y);
                if (!index.TryGetValue(key, out var list)) index[key] = list = new List<BlockerBox>();
                list.Add(box);
            }
        }
        return index;
    }

    /// <summary>The fill around a column: every column reachable from it whose ground lies below the water level
    /// (`_waterDepth` above the start's ground) and that no water-blocking piece stands in, as merged rectangles. Leaks
    /// when it reaches the map edge or more than maxCells columns. With `clip` (the swept box): the water surface is the
    /// box's level and the fill stays inside the box; its edge only limits the water (no leak), so a valley closed by a
    /// dam fills on the dam's side only.</summary>
    (List<WaterLayer.Body> Rects, int Cells, bool Leaks) ComputeFill(Vector2I start, int maxCells, int rays, WaterLayer.Body? clip = null, bool edgeLeaks = false)
    {
        _blockerIndex = BlockerIndex();
        try
        {
            if (clip is WaterLayer.Body box) start = FreeStart(start, box, rays);
            return ComputeFillInner(start, maxCells, rays, clip, edgeLeaks);
        }
        finally { _blockerIndex = null; }
    }

    /// <summary>A box sweep starts at the column of its first dot. With the dot on (or just inside) a wall face that column is
    /// partly wall: it gets wet but does not spread, and the whole box came out as one column (Shattered Dam Wall, walls
    /// 5 cm off the water grid). So the fill starts from the nearest column in the box that no wall touches and whose ground
    /// is below the surface (within 10 columns; else the given one).</summary>
    Vector2I FreeStart(Vector2I start, WaterLayer.Body box, int rays)
    {
        bool Free(Vector2I c) => c.X >= box.X0 && c.X <= box.X1 && c.Y >= box.Y0 && c.Y <= box.Y1
            && _water.Ground(c.X, c.Y) < box.Level && WaterBlockedRays(c, box.Level, rays) == 0;
        if (Free(start)) return start;
        for (int r = 1; r <= 20; r++)
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && Free(start + new Vector2I(dx, dy))) return start + new Vector2I(dx, dy);
        return start;
    }

    (List<WaterLayer.Body> Rects, int Cells, bool Leaks) ComputeFillInner(Vector2I start, int maxCells, int rays, WaterLayer.Body? clip, bool edgeLeaks = false)
    {
        double level = clip?.Level ?? WaterStartGround(start) + _waterDepth;
        var r = RunFill(_blockerIndex ?? BlockerIndex(), _water.Ground, start, level, maxCells, rays, clip, edgeLeaks);
        _fillLeakEdge = r.LeakEdge;
        _lastFillSeen = r.Leaks ? r.Seen : null;
        _lastFillWet = r.Leaks ? null : r.Wet;
        return (r.Rects, r.Cells, r.Leaks);
    }

    /// <summary>A fill search's answer: the rectangles, the wet columns (or, when it leaked, the columns it saw), where it
    /// ran out of the build area, and the wet column nearest the middle of the wet ones (the preview's circle).</summary>
    sealed record FillResult(List<WaterLayer.Body> Rects, int Cells, bool Leaks, HashSet<Vector2I> Wet, HashSet<Vector2I> Seen,
                             Vector2I? LeakEdge, Vector2I Middle, double Level);

    /// <summary>The fill search on its own (no editor state: the blocker boxes and the ground come in), so the Pool preview
    /// runs it on a worker thread with a dirt snapshot. See ComputeFill.</summary>
    static FillResult RunFill(Dictionary<Vector2I, List<BlockerBox>> index, Func<int, int, double> ground, Vector2I start, double level,
                              int maxCells, int rays, WaterLayer.Body? clip, bool edgeLeaks, System.Threading.CancellationToken cancel = default)
    {
        var rects = new List<WaterLayer.Body>();
        var seen = new HashSet<Vector2I> { start };
        var queue = new Queue<Vector2I>();
        queue.Enqueue(start);
        var wet = new List<Vector2I>();
        while (queue.Count > 0)
        {
            if ((wet.Count & 4095) == 0 && cancel.IsCancellationRequested) return new FillResult(rects, wet.Count, true, null, seen, null, start, level);
            var c = queue.Dequeue();
            if (clip is WaterLayer.Body cb && (c.X < cb.X0 || c.X > cb.X1 || c.Y < cb.Y0 || c.Y > cb.Y1)) continue;
            if (!WaterLayer.Inside(c)) { if (edgeLeaks) return new FillResult(rects, wet.Count, true, null, seen, c, start, level); continue; }   // Box: the map edge holds water like a wall; Pool: it is no border (PO 2026-12-16)
            if (wet.Count > maxCells) return new FillResult(rects, wet.Count, true, null, seen, null, start, level);   // too big to work out
            if (ground(c.X, c.Y) >= level) continue;
            int blocked = BlockedRays(index, c, level, rays);
            if (blocked == rays) continue;
            wet.Add(c);
            if (blocked > 0) continue;   // a wall stands in part of it (a dry strip along walls off the 30 cm grid):
                                         // wet up to the wall, but the water does not spread on from here (thin walls still hold)
            foreach (var step in Neighbours)
                if (seen.Add(c + step)) queue.Enqueue(c + step);
        }
        var wetSet = new HashSet<Vector2I>(wet);
        if (wet.Count == 0) return new FillResult(rects, 0, false, wetSet, null, null, start, level);
        // the middle: the wet column nearest the wet columns' mean (a bent basin: still on the water)
        double mx = 0, my = 0; foreach (var c in wet) { mx += c.X; my += c.Y; }
        mx /= wet.Count; my /= wet.Count;
        var middle = wet[0]; double bestD = double.MaxValue;
        foreach (var c in wet) { double d = (c.X - mx) * (c.X - mx) + (c.Y - my) * (c.Y - my); if (d < bestD) { bestD = d; middle = c; } }
        // runs of columns per row, merged with the same run of the row before into rectangles
        var open = new Dictionary<(int Y0, int Y1), (int X0, int LastX)>();
        void Close((int Y0, int Y1) r, (int X0, int LastX) o) => rects.Add(new WaterLayer.Body(o.X0, r.Y0, o.LastX, r.Y1, level));
        foreach (var row in wet.GroupBy(c => c.X).OrderBy(g => g.Key))
        {
            var ys = row.Select(c => c.Y).OrderBy(y => y).ToList();
            var runs = new List<(int, int)>();
            int ra = ys[0], rb = ys[0];
            foreach (int y in ys.Skip(1)) { if (y == rb + 1) rb = y; else { runs.Add((ra, rb)); ra = rb = y; } }
            runs.Add((ra, rb));
            foreach (var r in runs)
            {
                if (open.TryGetValue(r, out var o) && o.LastX == row.Key - 1) open[r] = (o.X0, row.Key);
                else { if (open.TryGetValue(r, out var old)) Close(r, old); open[r] = (row.Key, row.Key); }
            }
            foreach (var key in open.Keys.ToList()) if (open[key].LastX < row.Key) { Close(key, open[key]); open.Remove(key); }
        }
        foreach (var (r, o) in open) Close(r, o);
        return new FillResult(rects, wet.Count, false, wetSet, null, null, middle, level);
    }

    /// <summary>Where the last fill ran out of the build area (null: it did not, or it stopped at the size cap).</summary>
    Vector2I? _fillLeakEdge;
    HashSet<Vector2I> _lastFillSeen, _lastFillWet;

    // live preview of a click (the text alone did not explain the tool)
    Vector2I? _fillPreviewAt;
    bool _fillLeaks;
    int _fillCells;
    /// <summary>The Pool preview's last search (PO 2026-12-19: a blue circle in the middle of the basin before placing). It
    /// runs on a worker thread over a dirt snapshot, up to PoolCap (the dam's 3,776 m² basin: ~0.25 s, which froze aiming
    /// when it ran here; the preview stopped at 338 m² before), and is kept while the aim stays in the same basin at the
    /// same level, so aiming around costs nothing. A click inside it places from it at once.</summary>
    FillResult _poolPreview;
    System.Threading.Tasks.Task<FillResult> _previewJob;
    DirtAreas _previewDirt;
    int _previewWorld, _previewJobWorld;
    /// <summary>Tests: the preview search runs at once, on this thread.</summary>
    bool _previewSync;
    /// <summary>A preview this big is shown as the circle only (one mesh per rectangle).</summary>
    const int PreviewMaxRects = 300;

    bool PreviewCovers(FillResult r, Vector2I v, double level) =>
        r != null && Math.Abs(r.Level - level) < 1 && (r.Leaks ? r.Seen?.Contains(v) == true : r.Wet?.Contains(v) == true);

    void ApplyPreview(FillResult r)
    {
        _poolPreview = r;
        _fillLeaks = r.Leaks; _fillCells = r.Cells; _fillTried = PoolCap;
        _water.ShowPreviewMany(r.Leaks || r.Rects.Count > PreviewMaxRects ? null : r.Rects);
    }

    void UpdateFillPreview()
    {
        if (_previewSync && _previewJob != null)
        {   // tests: a search the frames started is waited for and dropped, this one runs now
            try { _previewJob.Wait(); } catch (AggregateException) { }
            _previewJob = null; _previewDirt?.Free(); _previewDirt = null; _poolPreview = null;
        }
        if (_previewJob is { IsCompleted: true } job)
        {   // a search ended: shown unless the pieces or dirt changed meanwhile
            _previewJob = null; _previewDirt?.Free(); _previewDirt = null;
            if (job.IsCompletedSuccessfully && _previewJobWorld == _previewWorld) ApplyPreview(job.Result);
            else _poolPreview = null;
        }
        if (_tool != Tool.Water || !_waterPool || _waterStart.HasValue || ToolMenusOpen)
        { if (_fillPreviewAt != null || _poolPreview != null) { _fillPreviewAt = null; _poolPreview = null; _fillLeaks = false; _water.ShowPreviewMany(null); } return; }
        if (GroundCell(AimPoint()) is not Vector2I v || !WaterLayer.Inside(v)) { _water.ShowPreviewMany(null); _fillPreviewAt = null; _poolPreview = null; return; }
        if (AimedWater(AimPoint()) is { Body.Pool: true })
        {   // aiming at a pool: a click selects it (its gauge), no new basin to show
            if (_fillPreviewAt != null) { _water.ShowPreviewMany(null); _fillPreviewAt = null; }
            return;
        }
        double level = WaterStartGround(v) + _waterDepth;
        if (PreviewCovers(_poolPreview, v, level)) { if (_fillPreviewAt == null) ApplyPreview(_poolPreview); _fillPreviewAt = v; return; }
        if (_fillPreviewAt != null) { _water.ShowPreviewMany(null); _fillPreviewAt = null; }   // another basin: the old one's area goes
        if (_previewJob != null) return;   // the aim of the frame it ends in is searched next
        var index = BlockerIndex();
        if (_previewSync) { ApplyPreview(RunFill(index, _water.Ground, v, level, PoolCap, 1, null, true)); _fillPreviewAt = v; return; }
        var d = _dirt.Snapshot(); _previewDirt = d;
        _previewJobWorld = _previewWorld;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _previewJob = System.Threading.Tasks.Task.Run(() =>
        {
            var r = RunFill(index, (x, y) => d.SurfaceUu(x >> 1, y >> 1), v, level, PoolCap, 1, null, true);
            if (OS.HasEnvironment("DSME_POOL_DEBUG")) GD.Print($"[pool] preview search {sw.ElapsedMilliseconds} ms, {r.Cells} cells, leaks {r.Leaks}");
            return r;
        });
    }

    /// <summary>The ground a fill started at this column measures its depth from: the surface under the crosshair when it
    /// aims into this column (a floor piece), else the dirt.</summary>
    double WaterStartGround(Vector2I c)
    {
        double dirt = _water.Ground(c.X, c.Y);
        if (_aimOverride == null && GroundCell(AimPoint()) == c && SurfaceAt(AimPoint()) is Vector3 hit && hit.Z > dirt) return hit.Z;
        return dirt;
    }

    static readonly (float X, float Y)[] ColumnSamples = { (0.5f, 0.5f), (0.1f, 0.1f), (0.9f, 0.1f), (0.1f, 0.9f), (0.9f, 0.9f) };

    /// <summary>How many of the column's sample points (centre, then corners) lie in a water-blocking piece just under the
    /// water level: only a piece that reaches up through the surface (a wall) blocks; one whose top lies below it (a
    /// floor) is the ground the water stands on. The same answer as rays down from the surface hitting a piece at once,
    /// without the physics queries (the click preview took 100-150 ms per search with them).</summary>
    int WaterBlockedRays(Vector2I c, double level, int rays = 5) => BlockedRays(_blockerIndex ?? BlockerIndex(), c, level, rays);

    static int BlockedRays(Dictionary<Vector2I, List<BlockerBox>> index, Vector2I c, double level, int rays)
    {
        float v = (float)WaterLayer.CellUu, z = (float)level - 1;
        int hits = 0;
        for (int k = 0; k < rays; k++)
        {
            var p = new Vector3((c.X + ColumnSamples[k].X) * v, (c.Y + ColumnSamples[k].Y) * v, z);
            if (!index.TryGetValue(BlockerTile(p.X, p.Y), out var boxes)) continue;
            foreach (var b in boxes)
            {
                var d = p - b.C;
                float lx = d.Dot(b.X), ly = d.Dot(b.Y), lz = d.Dot(b.Z);
                if (Mathf.Abs(lx) <= b.Half.X && Mathf.Abs(ly) <= b.Half.Y && lz >= -b.Half.Z && lz <= b.Half.Z + 3) { hits++; break; }
            }
        }
        return hits;
    }

    /// <summary>The water under the crosshair and how far away its surface is (uu): where the view ray crosses a body's
    /// surface over a wet column, unless ground or an object is in front of it. Water has no collider, so the ground ray
    /// passes through it; at a low angle that ray lands beyond the water's edge, which is why water could not be removed.
    /// Falls back to the water standing in the column the ground ray hits (the camera inside the water, looking down).</summary>
    (WaterLayer.Body Body, float Dist)? AimedWater(Vector2 screen)
    {
        var o = _camera.ProjectRayOrigin(screen); var r = _camera.ProjectRayNormal(screen);
        var from = new Vector3(o.X * 100, o.Z * 100, o.Y * 100); var dir = new Vector3(r.X, r.Z, r.Y);
        var solid = Ray(screen, uint.MaxValue);
        float solidDist = solid.Count > 0 ? solid["position"].AsVector3().DistanceTo(o) * 100 : float.MaxValue;
        double v = WaterLayer.CellUu;
        WaterLayer.Body? best = null; float bestT = float.MaxValue;
        if (dir.Z < -1e-4f)
            foreach (var b in _water.Bodies)
            {
                float t = ((float)b.Level - from.Z) / dir.Z;
                if (t <= 0 || t >= bestT || t > solidDist + 1) continue;
                var p = from + dir * t;
                int cx = (int)Math.Floor(p.X / v), cy = (int)Math.Floor(p.Y / v);
                if (cx < b.X0 || cx > b.X1 || cy < b.Y0 || cy > b.Y1 || b.Level <= _water.Ground(cx, cy)) continue;
                best = b; bestT = t;
            }
        if (best is WaterLayer.Body hit) return (hit, bestT);
        if (GroundCell(screen) is Vector2I gv && _water.BodiesAt(gv.X, gv.Y) is { Count: > 0 } under) return (under[0], solidDist);
        return null;
    }

    /// <summary>How far away the object under the crosshair is (uu), MaxValue when none.</summary>
    float ObjectDist(Vector2 screen)
    {
        var hit = Ray(screen, ObjectLayer.PickLayer);
        return hit.Count > 0 ? hit["position"].AsVector3().DistanceTo(_camera.ProjectRayOrigin(screen)) * 100 : float.MaxValue;
    }

    /// <summary>Water in front of the aimed object (or no object aimed): the delete tool and Del take the water.</summary>
    bool WaterBeforeObject(Vector2 screen) => AimedWater(screen) is { } w && w.Dist < ObjectDist(screen);

    void RemoveWaterAt(Vector2 screen)
    {
        if (AimedWater(screen) is not { } aimed) { ShowStatus("Aim at water to remove it."); return; }
        var group = _water.GroupOf(aimed.Body);   // one fill is several rectangles: remove them together
        Remember();
        _water.Bodies.RemoveAll(group.Contains);
        _water.Rebuild();
        ObjectsChanged();
        ShowStatus("Water removed. Ctrl+Z brings it back.");
    }

    // ---------------------------------------------------------------- moving
    void StartMove(Vector2 screen, PlacedObject only = null, bool remember = true)
    {
        var o = only ?? PickObject(screen);
        if (only != null) _objects.SetSelection(new[] { only });
        else if (o != null && !_objects.Selected.Contains(o)) _objects.SetSelection(new[] { o });
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object to move it."); return; }
        if (remember) Remember();
        _moving = true;
        _movePrimary = o ?? _objects.Selected.First();
        _moveStart = _objects.Selected.ToDictionary(x => x, x => x.Position);
        // the point under the crosshair is the handle: it follows the aimed surface, so the object keeps where it was
        // grabbed (no jump to its centre) and sinks into the ground when grabbed above its bottom
        var grab = SurfaceAt(screen) ?? _movePrimary.Position;
        _moveGrab = grab - _movePrimary.Position;
        {   // the object's lowest point relative to its position (for resting on what is below)
            var (bx, by, bz) = _movePrimary.UnrealAxes(); var hs = _movePrimary.Size / 2;
            _moveBottom = _movePrimary.TurnedOffset().Z - (Mathf.Abs(bx.Z) * hs.X + Mathf.Abs(by.Z) * hs.Y + Mathf.Abs(bz.Z) * hs.Z);
        }
        var cam = CameraUu();
        _moveHold = Mathf.Max(100, new Vector2(grab.X - cam.X, grab.Y - cam.Y).Length());
        UpdateProps();
    }

    ulong _pendingGrabMs;   // Move tool: when the left button went down on an object (the grab starts GrabDelayMs later)
    Vector2 _pendingGrabAt;
    const ulong GrabDelayMs = 600;   // PO: the hold ring should take longer (was 250 ms)

    void UpdateMove()
    {
        if (_pendingGrabMs != 0 && !_moving)
        {
            bool held = _testLeftHeld ?? Input.IsMouseButtonPressed(MouseButton.Left);
            if (!held || _tool != Tool.Move) _pendingGrabMs = 0;
            else if (GizmoDragging) _pendingGrabMs = 0;
            else if (Time.GetTicksMsec() - _pendingGrabMs >= GrabDelayMs) { _pendingGrabMs = 0; StartMove(_pendingGrabAt); }
        }
        if (!_moving) return;
        var at = AimPoint();
        var start = _moveStart[_movePrimary];
        var target = start;
        bool ax = Input.IsKeyLabelPressed(Key.X), ay = Input.IsKeyLabelPressed(Key.Y), az = Input.IsKeyLabelPressed(Key.Z);
        if (!az && HeldPoint(at, _moveHold) is Vector3 hit)
        {   // the grabbed point stays under the crosshair, held at the holding distance: looking up lifts it, looking down
            // lowers it until it rests on what is below (ground or another object), then it slides closer on that (the
            // wheel pushes / pulls)
            target = hit - _moveGrab;
            if (_snap) target = new Vector3(Mathf.Snapped(target.X, WaterGrid), Mathf.Snapped(target.Y, WaterGrid), target.Z);
        }
        if (_movePrimary.Prefab?.WallMount == true && _moveStart.Count == 1 && !az
            && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) is var (wp2, wn2) && Mathf.Abs(wn2.Z) < 0.5f)
        {   // slides along walls with its back against them
            _movePrimary.MountAt(wp2, wn2);
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        if (_movePrimary.Prefab?.StandsOn == true && _moveStart.Count == 1 && !az
            && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) is var (sp2, sn2) && sn2.Z > 0.5f)
        {   // slides over surfaces, standing upright on them
            _movePrimary.StandOn(sn2);
            _movePrimary.Position = sp2 + _movePrimary.UnrealAxes().Z * _movePrimary.BottomLiftUu();
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        if (_movePrimary.Prefab?.Sticks == true && _moveStart.Count == 1 && !az
            && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) is var (mp, mn))
        {   // a sticking object slides over surfaces and turns with them
            _movePrimary.FaceAlong(mn);
            _movePrimary.Position = mp;
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        var delta = target - start;
        if (ax) delta = new Vector3(delta.X, 0, 0);
        else if (ay) delta = new Vector3(0, delta.Y, 0);
        else if (az) delta = Vector3.Zero;
        if (_snap && OnWaterGridShape(_movePrimary))
        {   // the group moves so that the first piece's edges land on the water grid
            var probe = _movePrimary.Clone();
            probe.Position = start + delta;
            AlignToWaterGrid(probe, size: false);
            delta = probe.Position - start;
        }
        foreach (var (o, p) in _moveStart)
        {
            o.Position = p + delta;
            _objects.UpdateTransform(o);
        }
    }

    Vector3 CameraUu() { var g = _camera.GlobalPosition; return new Vector3(g.X * 100, g.Z * 100, g.Y * 100); }

    /// <summary>Where the grabbed point is held for a screen point: on the view ray at the horizontal holding distance,
    /// unless the object would sink into what is below it there; then where the ray meets the height at which the object
    /// rests on that (closer). The two meet without a jump.</summary>
    Vector3? HeldPoint(Vector2 screen, float hold)
    {
        var o = _camera.ProjectRayOrigin(screen); var r = _camera.ProjectRayNormal(screen);
        var from = new Vector3(o.X * 100, o.Z * 100, o.Y * 100);
        var dir = new Vector3(r.X, r.Z, r.Y);
        float flat = new Vector2(dir.X, dir.Y).Length();
        if (flat < 1e-4f) return null;   // straight up or down
        var p = from + dir * (hold / flat);
        var exclude = _objects.BodiesOf(_objects.Selected);
        for (int i = 0; i < 4; i++)
        {   // the resting height depends on what is under the object there: settle in a few steps
            var objAt = p - _moveGrab + _movePrimary.TurnedOffset();
            float rest = SupportZ(objAt.X, objAt.Y, p.Z - _moveGrab.Z + _moveBottom, exclude) - _moveBottom + _moveGrab.Z;   // grab height when resting
            if (p.Z >= rest - 0.5f) return p;
            if (dir.Z >= -1e-4f) return p with { Z = rest };
            float t = (rest - from.Z) / dir.Z;
            if (t <= 0) return p with { Z = rest };
            p = from + dir * t;
        }
        return p;
    }

    /// <summary>Height (uu) of the first surface below a point (objects in `exclude` ignored), else the ground.</summary>
    float SupportZ(float x, float y, float fromZ, Rid[] exclude)
    {
        var top = WorldCoords.FromUnreal(x, y, fromZ + 30);
        using var q = PhysicsRayQueryParameters3D.Create(top, top + Vector3.Down * 200, 1u | ObjectLayer.PickLayer);
        q.Exclude = WithZones(exclude);   // volumes (goal area) are no floor
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count > 0 ? hit["position"].AsVector3().Y * 100 : (float)GroundAt(x, y);
    }

    void EndMove()
    {
        _moving = false;
        _objects.Rebuild();   // colliders follow
        ObjectsChanged();
    }

    // ---------------------------------------------------------------- duplicate / delete
    void Duplicate()
    {
        if (_objects.Selected.Any(o => o is TerrainProxy)) { ShowStatus("Dirt and water can't be duplicated yet: select objects only."); return; }
        if (_objects.Selected.Count == 0 && Targets() is { Count: > 0 } aimed) _objects.SetSelection(aimed);
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object (or select some) to duplicate it."); return; }
        if (_objects.Selected.Any(o => o.Prefab?.Unique == true)) { ShowStatus("The player start and the truck spawn exist only once."); return; }
        Remember();
        var copies = _objects.Selected.Select(o => { var c = o.Clone(); c.Position += new Vector3(100, 100, 0); return c; }).ToList();
        _objects.Objects.AddRange(copies);
        _objects.SetSelection(copies);
        _objects.Rebuild();
        SetTool(Tool.Move);
        ShowStatus($"Duplicated {copies.Count} object(s). Hold left on one to move them.");
        ObjectsChanged();
    }

    /// <summary>Delete tool: remove only the object under the crosshair (never the selection), on a left click.</summary>
    void DeleteAt(Vector2 screen)
    {
        if (BallBeforeObject(screen)) { RemoveAimedTerrain(screen); return; }
        if (WaterBeforeObject(screen)) { RemoveWaterAt(screen); return; }
        if (PickObject(screen) is not PlacedObject o)
        {
            if (!RemoveAimedTerrain(screen)) ShowStatus("Aim at an object, dirt or water to delete it.");
            return;
        }
        Remember();
        _objects.Objects.Remove(o);
        _objects.SetSelection(_objects.Selected.Where(x => x != o).ToList());
        _objects.Rebuild();
        ShowStatus($"Deleted the {o.Prefab?.Name ?? o.PrefabId}. Ctrl+Z brings it back.");
        ObjectsChanged();
    }

    // ---------------------------------------------------------------- removing dirt and water
    enum Terrain { None, Water, Ball, Area }

    /// <summary>The dirt or water under the crosshair: water when the aimed column holds some, else the dirt ball the
    /// ground ray hits, else the topmost dirt area in that column whose top is where the ray hit.</summary>
    /// <summary>The dirt ball (or brush stroke) the crosshair's ray hits, and how far away (uu); null when the ray hits
    /// something else first. Water has no collider: a ball under water is hit through it.</summary>
    (int Index, float Dist)? AimedBall(Vector2 screen)
    {
        var hit = Ray(screen, 1u);
        if (hit.Count == 0) return null;
        var g = hit["position"].AsVector3();
        double ux = g.X * 100, uy = g.Z * 100, uz = g.Y * 100;
        double vx = ux / Formats.GameUnits.Voxel, vy = uy / Formats.GameUnits.Voxel, vz = Formats.GameUnits.WorldZToVoxel(uz);
        int ball = -1; double best = 1.5;   // voxels outside the ball's surface still count as hitting it
        for (int i = 0; i < _dirt.Spheres.Count; i++)
        {   // a stroke counts as its whole tube (its points can lie far apart), a loose ball as itself
            var sp = _dirt.Spheres[i];
            if (sp.Stroke > 0 && i > 0 && _dirt.Spheres[i - 1].Stroke == sp.Stroke) continue;
            int j = i; while (sp.Stroke > 0 && j + 1 < _dirt.Spheres.Count && _dirt.Spheres[j + 1].Stroke == sp.Stroke) j++;
            double d = DirtAreas.StrokeDistance(_dirt.Spheres.GetRange(i, j - i + 1), vx, vy, vz);
            if (d < best) { best = d; ball = i; }
        }
        return ball < 0 ? null : (ball, g.DistanceTo(_camera.ProjectRayOrigin(screen)) * 100);
    }

    /// <summary>A dirt ball is aimed at and nothing (no object) stands in front of it.</summary>
    bool BallBeforeObject(Vector2 screen) => AimedBall(screen) is { } b && b.Dist <= ObjectDist(screen) + 1;

    (Terrain Kind, int Index) AimedTerrain(Vector2 screen)
    {
        // a ball under water: the ball (the visible dirt; the water is removed by aiming beside it)
        if (AimedBall(screen) is { } ab) return (Terrain.Ball, ab.Index);
        if (AimedWater(screen) != null) return (Terrain.Water, 0);
        return AimedArea(screen);
    }

    /// <summary>Every piece of dirt and water at the aim, in AimedTerrain's order (ball, water, area): V cycles
    /// through them (PO: water over a dirt area could not be reached).</summary>
    List<(Terrain Kind, int Index)> AimedTerrains(Vector2 screen)
    {
        var list = new List<(Terrain, int)>();
        if (AimedBall(screen) is { } ab) list.Add((Terrain.Ball, ab.Index));
        if (AimedWater(screen) != null) list.Add((Terrain.Water, 0));
        if (AimedArea(screen) is { Kind: Terrain.Area } ar) list.Add(ar);
        return list;
    }

    (Terrain Kind, int Index) AimedArea(Vector2 screen)
    {
        var hit = Ray(screen, 1u);
        if (hit.Count == 0) return (Terrain.None, -1);
        // 2 cm into the dirt: a hit on an area's side lies exactly on its border and fell into the next column
        var g = hit["position"].AsVector3() + _camera.ProjectRayNormal(screen) * 0.02f;
        double vx = g.X * 100 / Formats.GameUnits.Voxel, vy = g.Z * 100 / Formats.GameUnits.Voxel, uz = g.Y * 100;
        int cx = (int)Math.Floor(vx), cy = (int)Math.Floor(vy), area = -1;
        double top = double.MinValue;
        for (int i = 0; i < _dirt.Areas.Count; i++)
        {
            if (!_dirt.Areas[i].Covers(cx, cy)) continue;
            double t = _dirt.TopUu(i, cx, cy);
            if (!double.IsNaN(t) && t >= top && t >= uz - 40) { top = t; area = i; }
        }
        return area >= 0 ? (Terrain.Area, area) : (Terrain.None, -1);
    }

    static string TerrainName(Terrain k) => k switch { Terrain.Water => "water", Terrain.Ball => "brush dirt", Terrain.Area => "dirt area", _ => "" };

    /// <summary>Remove the dirt or water under the crosshair. True when something was removed.</summary>
    bool RemoveAimedTerrain(Vector2 screen)
    {
        var (kind, i) = AimedTerrain(screen);
        switch (kind)
        {
            case Terrain.Water: RemoveWaterAt(screen); return true;
            case Terrain.Ball: _dirt.RemoveSphere(i); break;
            case Terrain.Area: _dirt.RemoveArea(i); break;
            default: return false;
        }
        _water.Rebuild();
        ShowStatus($"Removed the {TerrainName(kind)}. Ctrl+Z brings it back.");
        return true;
    }

    void DeleteSelection()
    {
        if (DeleteSelectedTerrain()) return;
        if (_objects.Selected.Count == 0 && BallBeforeObject(AimPoint())) { RemoveAimedTerrain(AimPoint()); return; }
        if (_objects.Selected.Count == 0 && WaterBeforeObject(AimPoint())) { RemoveWaterAt(AimPoint()); return; }
        if (_objects.Selected.Count == 0 && Targets() is { Count: > 0 } aimed) _objects.SetSelection(aimed);
        if (_objects.Selected.Count == 0 && RemoveAimedTerrain(AimPoint())) return;
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object, dirt or water (or select objects) to delete it."); return; }
        Remember();
        int n = _objects.Selected.Count;
        _objects.Objects.RemoveAll(o => _objects.Selected.Contains(o));
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _objects.Rebuild();
        ShowStatus($"Deleted {n} object(s). Ctrl+Z brings them back.");
        ObjectsChanged();
    }

    // ---------------------------------------------------------------- properties panel
    readonly Dictionary<string, SpinBox> _fields = new();

    void UpdateProps()
    {
        if (_props == null) return;
        foreach (var c in _props.GetChildren()) { _props.RemoveChild(c); c.QueueFree(); }
        _fields.Clear();
        var sel = PropsObjects();
        _props.Visible = sel.Count > 0;
        if (!_props.Visible) { _propsDialog?.Hide(); return; }
        var box = VBox(6);
        _props.AddChild(box);
        var o = sel[0];
        // (the name is in the dialog's title bar)
        box.AddChild(Section(sel.Count == 1 ? "PLACE" : $"{sel.Count} OBJECTS"));
        if (sel.Count == 1)
        {
            Row3(box, "Position (m)", "p", o.Position / 100, v => o.Position = v * 100, 0.1);
            Row3(box, "Turn (°)", "r", new Vector3(o.Yaw, o.Pitch, o.Roll), v => { o.Yaw = v.X; o.Pitch = v.Y; o.Roll = v.Z; }, 1, "yaw", "pitch", "roll");
            if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Goal || o.Prefab?.Shape == PrefabShape.Zone && o.Prefab.Kind == PrefabKind.Game)
                Row3(box, "Size (m)", "s", o.Size / 100, v => o.Size = new Vector3(Mathf.Max(v.X, 0.05f), Mathf.Max(v.Y, 0.05f), Mathf.Max(v.Z, 0.05f)) * 100, 0.05, "Width", "Depth", "Height");
            if (OnWaterGrid(o))
            {   // 3.2: sizes in whole 15 cm water-grid steps; exported as shown
                var wg = Lbl($"Width {o.Size.X / 100:0.0000} m, depth {o.Size.Y / 100:0.0000} m: sized to the game's 15 cm water grid (calm water needs it).", "Muted");
                wg.AutowrapMode = TextServer.AutowrapMode.WordSmart; wg.CustomMinimumSize = new Vector2(400, 0);
                box.AddChild(wg);
            }
        }
        if (sel.Count == 1 && o.Prefab?.Kind == PrefabKind.Goal)
        {   // the game shows it as the goal's location ("Goal 1" when empty)
            var row = HBox(6);
            var l = Lbl("Name"); l.CustomMinimumSize = new Vector2(120, 0);
            row.AddChild(l);
            int no = _objects.Objects.Where(x => x.Prefab?.Kind == PrefabKind.Goal).ToList().IndexOf(o) + 1;
            var name = new LineEdit { Text = o.Text ?? "", PlaceholderText = $"Goal {no}", CustomMinimumSize = new Vector2(260, 0), MaxLength = 40,
                                      TooltipText = "shown in game as the goal's name" };
            name.TextChanged += t => { Remember("set:text"); o.Text = t; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
            row.AddChild(name);
            box.AddChild(row);
        }
        if (sel.Count == 1 && o.Prefab?.TextKey != null)
        {
            var row = HBox(6);
            var l = Lbl("Hint text"); l.CustomMinimumSize = new Vector2(120, 0);
            row.AddChild(l);
            var text = new LineEdit { Text = o.Text ?? "", PlaceholderText = o.Prefab.DefaultText, CustomMinimumSize = new Vector2(260, 0),
                                      TooltipText = "shown on screen when the player walks in" };
            text.TextChanged += t => { Remember("set:text"); o.Text = t; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
            row.AddChild(text);
            box.AddChild(row);
        }
        if (sel.Count == 1 && o.Prefab?.NotInGame != null)
        {
            var w = Lbl(o.Prefab.NotInGame, "Muted"); w.AddThemeColorOverride("font_color", UiTheme.Warning); w.AutowrapMode = TextServer.AutowrapMode.WordSmart; w.CustomMinimumSize = new Vector2(400, 0);
            box.AddChild(w);
        }
        if (sel.Count == 1 && o.Prefab?.Kind == PrefabKind.Game && o.Prefab.Hint.Length > 60)
        {   // helpers: the full description, since they are invisible in game
            var d = Lbl(o.Prefab.Hint, "Muted"); d.AutowrapMode = TextServer.AutowrapMode.WordSmart; d.CustomMinimumSize = new Vector2(400, 0);
            box.AddChild(d);
        }
        if (sel.Count == 1 && o.Settings != null)
        {
            box.AddChild(Gap(4));
            box.AddChild(Section("GAME SETTINGS"));
            // two columns: one setting per cell (name, field, hint under it); one long column was taller than the screen
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 18);
            grid.AddThemeConstantOverride("v_separation", 10);
            box.AddChild(grid);
            foreach (var key in o.Settings.Keys.ToList())
            {
                var cell = VBox(2);
                cell.CustomMinimumSize = new Vector2(230, 0);
                grid.AddChild(cell);
                var row = HBox(6);
                var l = Lbl(key); l.CustomMinimumSize = new Vector2(100, 0); l.TooltipText = Prefabs.SettingHint(key);
                row.AddChild(l);
                var spin = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = key is "Mode" or "Volume" ? 1 : 0.5, Value = o.Settings[key],
                                         CustomMinimumSize = new Vector2(110, 0), TooltipText = Prefabs.SettingHint(key), SelectAllOnFocus = true };
                string k = key;
                spin.ValueChanged += v => { Remember($"set:{k}"); o.Settings[k] = v; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
                row.AddChild(spin);
                DragToChange(l, spin);
                cell.AddChild(row);
                if (Prefabs.SettingHint(key) is { Length: > 0 } h)
                {   // under the field, wrapped
                    var hint = Lbl(h, "Muted"); hint.AddThemeFontSizeOverride("font_size", 13);
                    hint.AutowrapMode = TextServer.AutowrapMode.WordSmart; hint.CustomMinimumSize = new Vector2(230, 0);
                    cell.AddChild(hint);
                }
            }
        }
        if (sel.All(x => x.Prefab?.Kind == PrefabKind.Mesh))
        {
            // the material is set with the Paint tool now; the panel only shows it
            box.AddChild(Gap(4));
            box.AddChild(Section("LOOK"));
            var names = sel.Select(x => Prefabs.Material(x.Material).Name).Distinct().ToList();
            var row = HBox(8); var l = Lbl("Material"); l.CustomMinimumSize = new Vector2(120, 0); row.AddChild(l);
            row.AddChild(Lbl(names.Count == 1 ? names[0] : "mixed"));
            row.AddChild(Lbl("(Paint tool changes it)", "Muted"));
            box.AddChild(row);
            var water = new CheckBox { Text = "Water flows around it", ButtonPressed = sel.All(x => x.BlocksWater), FocusMode = Control.FocusModeEnum.None };
            water.Toggled += on => { Remember(); foreach (var x in sel) x.BlocksWater = on; ObjectsChanged(); };
            box.AddChild(water);
        }
        AddSelectionButtons(box);
        if (sel.Any(x => x.Locked || x.Hidden))
        {   // shown, not editable, until it is unlocked / shown again
            LockFields(box);
            var l = Lbl(sel.Any(x => x.Locked) ? "Locked: unlock it to change these." : "Hidden: unhide it to change these.", "Muted"); l.AddThemeColorOverride("font_color", UiTheme.Warning);
            box.AddChild(l); box.MoveChild(l, 0);
        }
    }

    static readonly Color[] SizeAxisColors = { new(1f, 0.45f, 0.45f), new(0.5f, 0.9f, 0.5f), new(0.5f, 0.65f, 1f) };

    void Row3(VBoxContainer box, string label, string key, Vector3 v, Action<Vector3> set, double step, string a = "x", string b = "y", string c = "z")
    {
        var row = HBox(4);
        var l = Lbl(label); l.CustomMinimumSize = new Vector2(120, 0);
        row.AddChild(l);
        var spins = new SpinBox[3];
        string[] names = { a, b, c };
        float[] vals = { v.X, v.Y, v.Z };
        for (int i = 0; i < 3; i++)
        {
            var s = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = step, Value = vals[i], CustomMinimumSize = new Vector2(84, 0), TooltipText = names[i], SelectAllOnFocus = true };
            s.GetLineEdit().AddThemeFontSizeOverride("font_size", 15);
            spins[i] = s;
            _fields[$"{key}{i}"] = s;
            bool full = key == "s";   // sizes show their whole name (Width / Depth / Height) in the gizmo's axis colours
            var axis = Lbl(full || names[i].Length <= 1 ? names[i] : names[i][..1], "Muted");   // drag it left / right to change the value
            axis.CustomMinimumSize = new Vector2(52, 0);   // one label column for every row, so the fields line up
            axis.HorizontalAlignment = HorizontalAlignment.Right;
            s.CustomMinimumSize = new Vector2(72, 0);
            if (full) axis.AddThemeColorOverride("font_color", SizeAxisColors[i]);
            DragToChange(axis, s);
            row.AddChild(axis);
            row.AddChild(s);
        }
        foreach (var s in spins)
            s.ValueChanged += _ =>
            {
                Remember($"prop:{key}");
                set(new Vector3((float)spins[0].Value, (float)spins[1].Value, (float)spins[2].Value));
                foreach (var x in _objects.Selected.ToList()) _objects.Refresh(x);
                _dirty = true; UpdateSavedLabel();
            };
        box.AddChild(row);
    }

    /// <summary>Keep the panel's numbers in step while a tool changes the object (no change events).</summary>
    void SyncPropsNumbers()
    {
        if (_fields.Count == 0 || _objects.Selected.Count != 1) return;
        var o = _objects.Selected.First();
        void Set(string k, float v) { if (_fields.TryGetValue(k, out var s) && !s.GetLineEdit().HasFocus()) s.SetValueNoSignal(v); }
        Set("p0", o.Position.X / 100); Set("p1", o.Position.Y / 100); Set("p2", o.Position.Z / 100);
        Set("r0", o.Yaw); Set("r1", o.Pitch); Set("r2", o.Roll);
        Set("s0", o.Size.X / 100); Set("s1", o.Size.Y / 100); Set("s2", o.Size.Z / 100);
    }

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
