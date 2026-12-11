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
    enum Tool { Select, Move, Rotate, Scale, Dirt, DirtSphere, DirtColumn, Water, Place, Paint, Delete, Duplicate }

    ObjectLayer _objects;
    Tool _tool = Tool.Select;
    PlacedObject _template;          // the prefab in hand (Place tool)
    PlacedObject _ghost;
    bool _snap = true;
    ToolWheel _wheel;
    PrefabMenu _menu;
    Hotbar _hotbar;
    KeymapPanel _keymap;
    PanelContainer _props;
    Label _toolLabel, _toolHint;
    bool _keymapHidden;
    double _sphereRadius = 6;      // voxels (0.3 m)
    string _placeMaterial;         // material chosen in the prefab menu for new building pieces
    double _columnHeight = 200;    // uu above what lies under it
    double _waterDepth = 50;       // uu of water above the lowest ground in the swept rectangle
    Vector2I? _waterStart;
    double _waterStartZ;           // uu: height of the point where the sweep started
    const float WaterReachM = 5;   // sweep: the box corner follows the cursor at most 5 m in front of the camera

    /// <summary>Water sweep: where the box's far corner is: the aimed surface when it is closer than
    /// 5 m, else the point 5 m in front of the camera along the cursor ray (Godot coordinates).</summary>
    Vector3 WaterReach(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        var q = PhysicsRayQueryParameters3D.Create(from, from + dir * WaterReachM);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count > 0 ? hit["position"].AsVector3() : from + dir * WaterReachM;
    }

    /// <summary>The box being swept: from the start column to the cursor's reach point; the water fills it up to its higher
    /// corner, and at least the wheel's depth over the lowest ground in it.</summary>
    WaterLayer.Body? SweptWater(Vector2 screen)
    {
        if (_waterStart is not Vector2I s0) return null;
        var end = WaterReach(screen);
        var v = DirtAreas.VoxelAt(end);
        return _water.MakeBody(s0, v, _waterDepth, Math.Max(_waterStartZ, end.Y * 100));
    }
    // move drag
    bool _moving;
    PlacedObject _movePrimary;
    Dictionary<PlacedObject, Vector3> _moveStart;
    Vector3 _moveGrab;   // uu: the grabbed point relative to the primary object's position
    float _moveLift;
    // history
    record Snapshot(DirtAreas.Area[] Areas, DirtAreas.Sphere[] Spheres, PlacedObject[] Objects, WaterLayer.Body[] Water);
    readonly List<Snapshot> _undo = new(), _redo = new();
    string _lastOp;
    ulong _lastOpMs;

    static readonly string[] WheelTools = { "Select", "Move", "Rotate", "Scale", "Paint", "Dirt", "Duplicate", "Delete", "Snap" };
    static readonly string[] DefaultHotbar = { "wall", "floor", "block", "ramp", "pillar", "stairs", "dirt", "player_start", "truck_spawn" };

    /// <summary>Tools that drag a dirt rectangle (flat area or columns).</summary>
    bool DirtMode => _tool is Tool.Dirt or Tool.DirtColumn;
    bool ToolMenusOpen => (_menu?.Visible ?? false) || (_wheel?.Visible ?? false);
    float AngleStep => _snap ? 5f : 1f;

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
        _wheel.IsOn = name => name == "Snap" ? _snap : name == _tool.ToString() || (name == "Dirt" && _tool is Tool.DirtSphere or Tool.DirtColumn);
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

        _keymap = new KeymapPanel();
        _keymap.AnchorLeft = _keymap.AnchorRight = 1;
        _keymap.GrowHorizontal = Control.GrowDirection.Begin;
        _keymap.OffsetRight = -14; _keymap.OffsetTop = 14;
        _hud.AddChild(_keymap);

        _props = new PanelContainer { ThemeTypeVariation = "Overlay", Visible = false, CustomMinimumSize = new Vector2(400, 0) };
        _props.AnchorLeft = _props.AnchorRight = 1;
        _props.GrowHorizontal = Control.GrowDirection.Begin;
        _props.OffsetRight = -14; _props.OffsetTop = 14;   // top right, where the key list is (it hides meanwhile), clear of the hotbar
        _hud.AddChild(_props);

        _menu = new PrefabMenu();
        _menu.Picked = p => { CloseMenu(); Hold(p); };
        _menu.CloseRequested = CloseMenu;
        _menu.Advanced = Settings.AdvancedPrefabs;
        _menu.AdvancedChanged = on => { Settings.AdvancedPrefabs = on; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _menu.MaterialChosen = id => SetPlaceMaterial(id);
        _menu.Assigned = (slot, p) => { _hotbar.Ids[slot] = p.Id; _hotbar.Refresh(); Settings.Hotbar = _hotbar.Ids.ToArray(); if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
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
        "Dirt" => "Flat dirt area\n(sphere and column: Tab > Dirt)",
        "Duplicate" => "Click an object to copy it\ninto your hand",
        "Delete" => "Delete tool: left click\nremoves what you aim at",
        "Snap" => "0.5 m grid (walls and floors: the\ngame's 15 cm water grid), 5° steps\nand edge snapping on / off",
        "Paint" => "Paint building pieces:\nwheel picks, click paints",
        _ => "",
    };

    void SetTool(Tool t)
    {
        if (_moving) EndMove();
        if (GizmoDragging) EndGizmoDrag();
        _zoopStart = null; _zoopRow = null;
        _tool = t;
        if (t != Tool.Place) { _template = null; _objects.ShowGhost(null, true); _hotbar.Active = -1; _hotbar.Refresh(); }
        if (t is not (Tool.Dirt or Tool.DirtColumn)) { _dragStart = null; _dirt.ShowPreview(null); }
        if (t != Tool.Water) { _waterStart = null; _water?.ShowPreview(null); }
        _toolLabel.Text = t switch
        {
            Tool.Place => $"Placing: {_template?.Prefab?.Name}",
            Tool.DirtSphere => "Tool: Dirt sphere",
            Tool.DirtColumn => "Tool: Dirt column",
            Tool.Water => "Tool: Standing water",
            Tool.Paint => "Tool: Paint",
            Tool.Delete => "Tool: Delete",
            Tool.Duplicate => "Tool: Duplicate",
            Tool.Dirt => "Tool: Dirt area",
            _ => $"Tool: {t}",
        };
        _toolHint.Text = t switch
        {
            Tool.Select => "Click selects an object. Shift+click adds more, Ctrl+click selects all of the same kind.",
            Tool.Move => $"Drag an arrow (they follow the object's turn; tap {EditorKeys.AxisToggleName} for world axes), or hold left on an object and look: the point you grabbed follows the crosshair, also into the ground.",
            Tool.Rotate => $"Drag a ring, or aim at an object (or select some) and scroll. Tap {EditorKeys.AxisToggleName} for the axis.",
            Tool.Scale => $"Drag a handle, or aim at an object (or select some) and scroll. Tap {EditorKeys.AxisToggleName} for the axis.",
            Tool.Delete => "Left click removes what you aim at: an object (it glows), a dirt area, a dirt ball or water. Ctrl+Z brings it back. Del removes the selection.",
            Tool.Duplicate => "Left click copies the object you aim at into your hand: place the copy with another click. Ctrl+D copies the selection at once.",
            Tool.Paint => "Wheel picks the material, left click paints the aimed piece (or the selection), middle click copies a material.",
            Tool.Dirt => "Hold left and sweep the crosshair over the ground.",
            Tool.DirtSphere => "Left click places a ball of dirt; hold and sweep for a line of them. Scroll changes the size.",
            Tool.DirtColumn => "Hold left and sweep: quick-to-dig columns. Scroll sets the height.",
            Tool.Water => "Click inside a room or basin to fill it, or hold left and sweep a box: its corner follows the cursor, at most 5 m in front of you, and the water rises to the higher corner (on a hill: aim uphill). It spreads from where you pressed and stops at walls and higher ground, so a box over a dam fills only your side. Scroll sets the least depth. Right click removes water.",
            Tool.Place => "Left click places it. Wheel turns it. Right click: stop placing.",
            _ => "",
        };
        UpdateToolLabel();
        UpdatePaintStrip();
        if (t == Tool.Paint && _placeMaterial != null) _paintIndex = Math.Max(0, Array.FindIndex(Prefabs.Materials, m => m.Id == _placeMaterial));
        _toolIcon?.Set(t switch
        {
            Tool.Place => null, Tool.Delete => "Delete", Tool.DirtSphere or Tool.DirtColumn or Tool.Dirt => "Dirt", Tool.Water => "Water", _ => t.ToString(),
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
        if (like == null) _template.Yaw = _camera != null ? Mathf.Round(Mathf.RadToDeg(-_camera.Yaw) / 90f) * 90f - 90f : 0;
        _tool = Tool.Place;
        _objects.SetSelection(Array.Empty<PlacedObject>());
        SetTool(Tool.Place);
        _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id);
        _hotbar.Refresh();
    }

    // ---------------------------------------------------------------- keymap
    void UpdateKeymap()
    {
        if (_keymap == null) return;
        _keymap.Visible = !_keymapHidden && !(_props?.Visible ?? false);
        // the tool's own keys first, then a few lines for everything else (the list must fit a 768 px high screen)
        var keys = new List<(string, string)>();
        switch (_tool)
        {
            case Tool.Place:
                keys.Add(("Left click", CanZoop ? "place  (hold and pull: a row)" : "place"));
                if (_template?.PrefabId == "ramp") { keys.Add(("Wheel", "tilt 5°")); keys.Add(("Z + wheel", $"turn {AngleStep:0}°")); }
                else keys.Add(("Wheel", $"turn {AngleStep:0}°"));
                keys.Add(("Right click", "stop placing"));
                break;
            case Tool.Move:
                keys.Add(("Left (drag arrow)", "move along it")); keys.Add(("Left (hold)", "drag where you grabbed it"));
                keys.Add(("Wheel (while dragging)", "raise / lower")); keys.Add(("X / Y / Z (hold)", "only along that axis"));
                keys.Add(($"{EditorKeys.AxisToggleName} (tap)", $"arrows: {(_moveWorldAxes ? "world" : "the object's own")}"));
                break;
            case Tool.Rotate: keys.Add(("Left (drag ring)", "turn")); keys.Add(("Wheel", $"turn {AngleStep:0}°")); keys.Add(($"{EditorKeys.AxisToggleName} (tap)", $"axis: {RotateAxisNames[_rotateAxis]}")); break;
            case Tool.Scale: keys.Add(("Left (drag handle)", "resize")); keys.Add(("Wheel", "bigger / smaller")); keys.Add(($"{EditorKeys.AxisToggleName} (tap)", $"axis: {ScaleAxisNames[_scaleAxis]}")); break;
            case Tool.Delete: keys.Add(("Left click", "delete what you aim at (object, dirt, water)")); break;
            case Tool.Duplicate: keys.Add(("Left click", "copy what you aim at into your hand")); break;
            case Tool.Paint: keys.Add(("Wheel", $"material: {Prefabs.Materials[_paintIndex].Name}")); keys.Add(("Left click", "paint")); keys.Add(("Middle click", "copy a material")); break;
            case Tool.Dirt: keys.Add(("Left (hold)", "sweep dirt")); keys.Add(("Right click", "remove that dirt")); break;
            case Tool.DirtSphere: keys.Add(("Right click", "remove that dirt")); keys.Add(("Left click", "place ball")); keys.Add(("Left (hold, sweep)", "a line of balls")); keys.Add(("Wheel", $"size {_sphereRadius * 0.3:0.0} m")); break;
            case Tool.DirtColumn: keys.Add(("Right click", "remove that dirt")); keys.Add(("Left (hold)", "sweep columns")); keys.Add(("Wheel", $"height {_columnHeight / 100:0.0} m")); break;
            case Tool.Water: keys.Add(("Left click", "fill a room")); keys.Add(("Left (hold)", "sweep a rectangle")); keys.Add(("Wheel", $"depth {_waterDepth:0} cm")); keys.Add(("Right click / Del", "remove water")); keys.Add(("Middle click", "take its depth")); break;
            default: keys.Add(("Left click", "select  (Shift adds, Ctrl: same kind)")); break;
        }
        if (_tool is not (Tool.Place or Tool.Water or Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn)) keys.Add(("Right click", "select object"));
        if (_tool is not (Tool.Paint or Tool.Water)) keys.Add(("Middle click", "take that prefab"));
        keys.Add(("", ""));
        keys.Add(("Q / Tab / 1-9", "toolbelt / prefabs / hotbar"));
        keys.Add(("W A S D, Space / Shift", _camera?.Walking == true ? "walk, jump / run   (F: fly)" : "fly, up / down   (F: walk)"));
        keys.Add(("Ctrl+Z / Y, Ctrl+D, Del", "undo / redo, copy, delete"));
        keys.Add(("Alt (hold) / Esc", "free mouse / menu"));
        _keymap.Show($"{_toolLabel.Text.Replace("Tool: ", "")}   ·   snap {(_snap ? "on" : "off")}", keys);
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

    Snapshot Capture() => new(_dirt.Areas.ToArray(), _dirt.Spheres.ToArray(), _objects.Objects.Select(o => o.Clone()).ToArray(), _water.Bodies.ToArray());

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
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _objects.Rebuild();
        _water.Bodies.Clear(); _water.Bodies.AddRange(s.Water);
        _dirt.SetState(s.Areas, s.Spheres);
        _water.Rebuild();
        ObjectsChanged();
        return true;
    }

    void ObjectsChanged()
    {
        _fillPreviewAt = null; _lastFillWetKeep = null; _lastFillSeenLeak = null;   // pieces changed: the fill preview searches again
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
        WatchAxisKey(e);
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
            if (k.Keycode == Key.Tab && k.Pressed && !k.AltPressed && !Input.IsKeyPressed(Key.Alt)) { if (_menu.Visible) CloseMenu(); else OpenMenu(); GetViewport().SetInputAsHandled(); return; }
            if (_menu.Visible)
            {
                if (k.Pressed && k.Keycode == Key.Escape) { CloseMenu(); GetViewport().SetInputAsHandled(); }
                return;   // typing in the search box
            }
            if (k.Keycode == Key.Q && !k.CtrlPressed)
            {
                // the ring is open while Q is held; letting go picks the slot the cursor points at (none in the middle
                // circle). A click picks too. While a mouse button is held (zoop, move, a water box) Q waits.
                // X11 (also Godot's Game tab) can send a release and a new press while a held key repeats: a release only
                // counts when no press follows within WheelReleaseMs (checked in WatchWheelRelease)
                GD.Print($"[wheel] Q {(k.Pressed ? "down" : "up")} open={_wheel.Visible} hovered={_wheel.Hovered} t={Time.GetTicksMsec()}");
                if (k.Pressed && _wheel.Visible) _wheelReleaseMs = null;   // a repeat pair: still held
                else if (k.Pressed && !AnyMouseButtonHeld()) { _wheel.Open(); _wheelReleaseMs = null; _camera.InputEnabled = false; }
                else if (!k.Pressed && _wheel.Visible) _wheelReleaseMs = Time.GetTicksMsec();
                GetViewport().SetInputAsHandled();
            }
            else if (k.Pressed && k.Keycode == Key.Escape && _wheel.Visible) { CloseWheel(apply: false); GetViewport().SetInputAsHandled(); }
        }
        else if (e is InputEventMouseMotion mm && _wheel.Visible)
        {
            _wheel.Feed(mm.Relative);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton { Pressed: true } wb && _wheel.Visible)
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
        if (_wheelReleaseMs is not ulong at || !_wheel.Visible) { _wheelReleaseMs = null; return; }
        if (Time.GetTicksMsec() - at < WheelReleaseMs) return;
        _wheelReleaseMs = null;
        GD.Print($"[wheel] let go: picks {(_wheel.Hovered >= 0 ? WheelTools[_wheel.Hovered] : "nothing")}");
        CloseWheel(apply: true);
    }

    bool AnyMouseButtonHeld() => _testLeftHeld ?? (Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right)
                                                   || Input.IsMouseButtonPressed(MouseButton.Middle));

    /// <summary>A text or number field has the keyboard: no tool keys, no flying.</summary>
    bool TypingInField() => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit or SpinBox;

    void OpenMenu() { _camera.StopLooking(); _camera.InputEnabled = false; _menu.Open(); }
    void CloseMenu() { _menu.Close(); _camera.InputEnabled = true; }

    void CloseWheel(bool apply)
    {
        int pick = _wheel.Hovered;
        _wheelReleaseMs = null;
        _wheel.Visible = false;
        _camera.InputEnabled = true;
        if (!apply || pick < 0) return;
        switch (WheelTools[pick])
        {
            case "Select": SetTool(Tool.Select); break;
            case "Move": SetTool(Tool.Move); break;
            case "Rotate": SetTool(Tool.Rotate); break;
            case "Scale": SetTool(Tool.Scale); break;
            case "Paint": SetTool(Tool.Paint); break;
            case "Dirt": SetTool(Tool.Dirt); break;
            case "Duplicate": SetTool(Tool.Duplicate); break;
            case "Delete": SetTool(Tool.Delete); break;
            case "Snap": _snap = !_snap; ShowStatus($"Snap {(_snap ? "on: 0.5 m grid, 5° steps" : "off")}"); UpdateKeymap(); break;
        }
        if (WheelTools[pick] != "Snap") ShowStatus($"{WheelTools[pick]} tool");
    }

    /// <summary>Tool keys and clicks (called from _UnhandledInput). True when handled.</summary>
    bool HandleToolInput(InputEvent e)
    {
        if (ToolMenusOpen) return false;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.Keycode is >= Key.Key1 and <= Key.Key9 && !k.CtrlPressed)
            {
                int slot = (int)(k.Keycode - Key.Key1);
                if (Prefabs.Get(_hotbar.Ids[slot] ?? "") is Prefab p) { Hold(p); _hotbar.Active = slot; _hotbar.Refresh(); }
                return true;
            }
            if (k.Keycode == Key.H && !k.CtrlPressed) { _keymapHidden = !_keymapHidden; UpdateKeymap(); return true; }
            if (k.Keycode == Key.D && k.CtrlPressed) { Duplicate(); return true; }
            if (k.Keycode is Key.Delete or Key.Backspace && _tool == Tool.Water) { RemoveWaterAt(AimPoint()); return true; }
            if (k.Keycode is Key.Delete or Key.Backspace) { DeleteSelection(); return true; }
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
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _moving) { EndMove(); return true; }
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _zoopStart != null) { EndZoop(); return true; }
            if (mb.ButtonIndex == MouseButton.Left && _tool == Tool.Water)
            {
                var wv = GroundVoxel(at);
                if (mb.Pressed)
                {
                    if (wv is Vector2I w0 && DirtAreas.Inside(w0))
                    {
                        _waterStart = w0;
                        var sh = Ray(at, uint.MaxValue);
                        _waterStartZ = sh.Count > 0 ? sh["position"].AsVector3().Y * 100 : _dirt.SurfaceUu(w0.X, w0.Y);
                    }
                    else ShowStatus("Water only fits inside the red border (the 153.6 m build area).");
                }
                else if (_waterStart.HasValue)
                {
                    // click or sweep: decided from the same box corner the preview shows (also when aiming at the sky)
                    var d = (DirtAreas.VoxelAt(WaterReach(at)) - _waterStart.Value).Abs();
                    if (d.X <= 1 && d.Y <= 1) FillWater(_waterStart.Value);   // a click (aim did not move): fill the room or basin
                    else
                    {
                        // the box: water from the start column, inside the box, up to its level; walls (a dam) stop it
                        var box = SweptWater(at).Value;
                        var (rects, cells, _) = ComputeFill(_waterStart.Value, int.MaxValue, rays: 5, clip: box);
                        if (cells == 0) ShowStatus("No water here: the start is above the box's water surface or inside a wall.");
                        else
                        {
                            Remember();
                            _water.Bodies.AddRange(rects);
                            ShowStatus($"Filled {cells * 0.09:0.0} m² inside the box; walls and higher ground stop the water." + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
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
            if (!mb.Pressed) return false;
            switch (mb.ButtonIndex)
            {
                case MouseButton.Right when _tool == Tool.Water:
                    RemoveWaterAt(at);
                    return true;
                case MouseButton.Right when _tool is Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn:
                    if (!RemoveAimedTerrain(at)) ShowStatus("Aim at dirt to remove it.");
                    return true;
                case MouseButton.Right:
                    if (_tool == Tool.Place || _tool == Tool.Dirt) SetTool(Tool.Select);
                    SelectAt(at, mb.ShiftPressed, mb.CtrlPressed);
                    return true;
                case MouseButton.Middle:
                    if (_tool == Tool.Paint) { PickPaint(at); return true; }
                    if (_tool == Tool.Water)
                    {
                        if (AimedWater(at) is { } wb)
                        { _waterDepth = Math.Clamp(Math.Round((wb.Body.Level - _water.LowestGround(wb.Body)) / 10) * 10, 10, 500); UpdateKeymap(); ShowStatus($"Depth {_waterDepth:0} cm (taken from that water)."); }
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
                                if (dsrc.Prefab.Unique) ShowStatus("The player start and the truck spawn exist only once.");
                                else { Hold(dsrc.Prefab, dsrc); ShowStatus($"A copy of the {dsrc.Prefab.Name} is in your hand: click to place it."); }
                            }
                            else ShowStatus("Aim at an object to copy it.");
                            return true;
                        case Tool.DirtSphere: PlaceDirtSphere(); return true;
                        case Tool.Move: StartMove(at); return true;
                        case Tool.Select: case Tool.Rotate: case Tool.Scale: SelectAt(at, mb.ShiftPressed, mb.CtrlPressed); return true;
                    }
                    break;
            }
        }
        return false;
    }

    bool WheelUsedByTool() => _tool is Tool.Place or Tool.Rotate or Tool.Scale or Tool.DirtSphere or Tool.DirtColumn or Tool.Water or Tool.Paint || _moving;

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
        if (_moving) { _moveLift += dir * (_snap ? 25 : 10); return; }
        if (_tool == Tool.Place && _template != null)
        {
            if (_template.PrefabId == "ramp" && !az) { _template.Pitch = Mathf.Clamp(_template.Pitch + dir * 5, 0, 45); ShowStatus($"Ramp tilt {_template.Pitch:0}°  (hold Z and scroll to turn it)"); }
            else _template.Yaw = Mathf.PosMod(_template.Yaw + dir * AngleStep, 360);
            return;
        }
        if (_tool == Tool.Paint) { ChoosePaint(_paintIndex - dir); return; }
        if (_tool == Tool.Rotate && !ax && !ay) { ax = _rotateAxis == 2; ay = _rotateAxis == 1; }
        if (_tool == Tool.Scale && !ax && !ay && !az) { ax = _scaleAxis == 1; ay = _scaleAxis == 2; az = _scaleAxis == 3; }
        if (_tool == Tool.DirtSphere) { _sphereRadius = Math.Clamp(_sphereRadius + dir, 2, 30); UpdateKeymap(); return; }
        if (_tool == Tool.DirtColumn) { _columnHeight = Math.Clamp(_columnHeight + dir * 50, 50, 1500); UpdateKeymap(); return; }
        if (_tool == Tool.Water) { _waterDepth = Math.Clamp(_waterDepth + dir * 10, 10, 500); _fillPreviewAt = null; UpdateKeymap(); UpdatePaintStrip(); return; }
        // the aimed object wins over a selection it is not part of (scrolling at one object turned another, selected one)
        var aimedObj = PickObject(AimPoint());
        var targets = aimedObj != null && !_objects.Selected.Contains(aimedObj) ? new List<PlacedObject> { aimedObj } : Targets();
        if (targets.Count == 0) { ShowStatus("Aim at an object (or select some) first."); return; }
        Remember(_tool == Tool.Rotate ? "rotate" : "scale");
        foreach (var o in targets)
        {
            if (_tool == Tool.Rotate)
            {
                float d = dir * AngleStep;
                if (ax) o.Roll = Wrap(o.Roll + d); else if (ay) o.Pitch = Wrap(o.Pitch + d); else o.Yaw = Wrap(o.Yaw + d);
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
    Godot.Collections.Dictionary Ray(Vector2 screen, uint mask, Rid[] exclude = null)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var q = PhysicsRayQueryParameters3D.Create(from, from + _camera.ProjectRayNormal(screen) * 3000, mask);
        if (exclude != null) q.Exclude = new Godot.Collections.Array<Rid>(exclude);
        return GetWorld3D().DirectSpaceState.IntersectRay(q);
    }

    PlacedObject PickObject(Vector2 screen)
    {
        var hit = Ray(screen, ObjectLayer.PickLayer);
        return hit.Count > 0 ? _objects.ObjectOf(hit["rid"].AsRid()) : null;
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

    /// <summary>Snap to the 0.5 m grid and read the surface height again at the snapped spot (on slopes and edges the
    /// height under the crosshair is not the height under the snapped point).</summary>
    Vector3 Snapped(Vector3 uu, Rid[] exclude = null)
    {
        if (!_snap) return uu;
        var s = new Vector3(Mathf.Snapped(uu.X, 50), Mathf.Snapped(uu.Y, 50), uu.Z);
        var top = WorldCoords.FromUnreal(s.X, s.Y, uu.Z + 300);
        var q = PhysicsRayQueryParameters3D.Create(top, top + Vector3.Down * 6, 1u | ObjectLayer.PickLayer);
        if (exclude != null) q.Exclude = new Godot.Collections.Array<Rid>(exclude);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count > 0) s.Z = hit["position"].AsVector3().Y * 100;
        return s;
    }

    void SelectAt(Vector2 screen, bool add, bool same = false)
    {
        var o = PickObject(screen);
        if (same && o != null)
        {   // every object of the same kind: same prefab, size and material
            var all = _objects.Objects.Where(x => x.PrefabId == o.PrefabId && x.Material == o.Material && (x.Size - o.Size).Length() < 1).ToList();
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
        var pos = Snapped(hit);
        pos.Z += _ghost.HalfHeightUu();
        _ghost.Position = pos;
        AlignToWaterGrid(_ghost, size: true);   // edges on the game's water grid
        StackOnPiece(_ghost, hit, at);
        if (_ghost.Prefab?.Kind == PrefabKind.Goal) LiftGoalOverDirt(_ghost);
        bool snapped = SnapToPiece(_ghost, hit);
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

    /// <summary>Dirt sphere at the crosshair: centre a little below the surface, so it sits half buried like the game's brush.</summary>
    Vector3? DirtSphereAt()
    {
        if (GroundVoxel(AimPoint()) is not Vector2I v || !DirtAreas.Inside(v)) return null;
        var hit = SurfaceAt(AimPoint());
        double surface = hit.HasValue ? hit.Value.Z : _dirt.SurfaceUu(v.X, v.Y);
        double z = Formats.GameUnits.WorldZToVoxel(surface) + _sphereRadius * 0.4;
        return new Vector3(v.X + 0.5f, v.Y + 0.5f, (float)z);
    }

    // drag stroke: hold left and sweep to lay spheres in a line
    bool _sphereStroke;
    bool? _testLeftHeld;   // test runs: the left button "held"
    ulong _lastSphereMs;
    Vector3 _lastSphere;
    double _strokeLift;   // the stroke's height above the ground (voxels), so a stroke does not climb its own spheres

    void PlaceDirtSphere()
    {
        if (DirtSphereAt() is not Vector3 c) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        var sp = new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius);
        _sphereStroke = true;
        _lastSphere = c;
        _strokeLift = c.Z - Formats.GameUnits.WorldZToVoxel(_dirt.GroundUu((int)Math.Floor(c.X), (int)Math.Floor(c.Y)));
        if (_dirt.SphereCovered(sp)) { ShowStatus("There is dirt like this here already."); return; }
        _dirt.AddSphere(sp);
        ShowStatus("Hold and sweep to lay more in a line.");
    }

    /// <summary>While the left button stays down: another sphere each time the crosshair moved 1.2 radii, at the
    /// stroke's height, skipped where it would only overlap existing dirt.</summary>
    void UpdateSphereStroke()
    {
        if (!_sphereStroke) return;
        if (_tool != Tool.DirtSphere || !(_testLeftHeld ?? Input.IsMouseButtonPressed(MouseButton.Left))) { _sphereStroke = false; return; }
        if (GroundVoxel(AimPoint()) is not Vector2I v || !DirtAreas.Inside(v)) return;
        var c = new Vector3(v.X + 0.5f, v.Y + 0.5f, (float)(Formats.GameUnits.WorldZToVoxel(_dirt.GroundUu(v.X, v.Y)) + _strokeLift));
        // one ball per 1.2 radii and at most one per 0.1 s (3/4 radius felt too fast)
        if (new Vector2(c.X - _lastSphere.X, c.Y - _lastSphere.Y).Length() < _sphereRadius * 1.2) return;
        if (Time.GetTicksMsec() - _lastSphereMs < 100) return;
        _lastSphereMs = Time.GetTicksMsec();
        _lastSphere = c;
        var sp = new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius);
        if (_dirt.SphereCovered(sp)) return;
        _dirt.AddSphereToStroke(sp);
    }

    // ---------------------------------------------------------------- water fill
    /// <summary>Fill the room or basin around a column with water `_waterDepth` deep (above that column's ground): every
    /// column reachable from it whose ground lies below the water level and that no water-blocking piece (building pieces
    /// with "Water flows around it", water blockers) stands in. Stored as rectangles of one level. Refuses when the water
    /// would run out of the map or spread too far (no walls around).</summary>
    void FillWater(Vector2I start)
    {
        if (!DirtAreas.Inside(start)) { ShowStatus("Water only fits inside the red border (the 153.6 m build area)."); return; }
        var (rects, cells, leaks) = ComputeFill(start, 40000, rays: 5);
        if (leaks) { ShowStatus("The water would run away here (no walls all around). Close the gaps, or sweep a rectangle instead."); return; }
        if (cells == 0) { ShowStatus("Nothing to fill here."); return; }
        Remember();
        _water.Bodies.AddRange(rects);
        _water.Rebuild();
        ObjectsChanged();
        ShowStatus($"Filled {cells * 0.09:0.0} m² with {_waterDepth:0} cm of water. Right click removes it." + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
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
    (List<WaterLayer.Body> Rects, int Cells, bool Leaks) ComputeFill(Vector2I start, int maxCells, int rays, WaterLayer.Body? clip = null)
    {
        _blockerIndex = BlockerIndex();
        try { return ComputeFillInner(start, maxCells, rays, clip); }
        finally { _blockerIndex = null; }
    }

    (List<WaterLayer.Body> Rects, int Cells, bool Leaks) ComputeFillInner(Vector2I start, int maxCells, int rays, WaterLayer.Body? clip)
    {
        _lastFillSeen = null; _lastFillWet = null;
        var rects = new List<WaterLayer.Body>();
        double level = clip?.Level ?? WaterStartGround(start) + _waterDepth;
        var seen = new HashSet<Vector2I> { start };
        var queue = new Queue<Vector2I>();
        queue.Enqueue(start);
        var wet = new List<Vector2I>();
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            if (clip is WaterLayer.Body cb && (c.X < cb.X0 || c.X > cb.X1 || c.Y < cb.Y0 || c.Y > cb.Y1)) continue;
            if (!DirtAreas.Inside(c) || wet.Count > maxCells) { _lastFillSeen = seen; return (rects, wet.Count, true); }
            if (_dirt.SurfaceUu(c.X, c.Y) >= level) continue;
            int blocked = WaterBlockedRays(c, level, rays);
            if (blocked == rays) continue;
            wet.Add(c);
            if (blocked > 0) continue;   // a wall stands in part of it (a dry strip along walls off the 30 cm grid):
                                         // wet up to the wall, but the water does not spread on from here (thin walls still hold)
            foreach (var step in Neighbours)
                if (seen.Add(c + step)) queue.Enqueue(c + step);
        }
        _lastFillWet = new HashSet<Vector2I>(wet);
        if (wet.Count == 0) return (rects, 0, false);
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
        return (rects, wet.Count, false);
    }

    HashSet<Vector2I> _lastFillSeen, _lastFillWet, _lastFillSeenLeak, _lastFillWetKeep;
    double _lastFillLevel = double.NaN;

    // live preview of a click (the text alone did not explain the tool)
    Vector2I? _fillPreviewAt;
    ulong _fillPreviewMs;
    bool _fillLeaks;

    void UpdateFillPreview()
    {
        if (_tool != Tool.Water || _waterStart.HasValue || ToolMenusOpen) { if (_fillPreviewAt != null) { _fillPreviewAt = null; _fillLeaks = false; _water.ShowPreviewMany(null); } return; }
        if (GroundVoxel(AimPoint()) is not Vector2I v || !DirtAreas.Inside(v)) { _water.ShowPreviewMany(null); _fillPreviewAt = null; return; }
        ulong now = Time.GetTicksMsec();
        if (_fillPreviewAt == v) return;
        // still inside what the last search covered, at the same ground height: same answer, no new search (it lagged)
        double level = WaterStartGround(v) + _waterDepth;
        bool sameLevel = Math.Abs(level - _lastFillLevel) < 1;
        if (_fillPreviewAt != null && sameLevel && (_fillLeaks ? _lastFillSeenLeak?.Contains(v) == true : _lastFillWetKeep?.Contains(v) == true)) { _fillPreviewAt = v; return; }
        if (now - _fillPreviewMs < 200) return;
        _fillPreviewAt = v; _fillPreviewMs = now;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (rects, cells, leaks) = ComputeFill(v, 2500, rays: 5);   // the same five rays as the fill: one ray slipped past walls on the grid lines
        Prof("preview: fill search", sw); sw.Restart();
        _lastFillLevel = level;
        _lastFillWetKeep = leaks ? null : _lastFillWet;
        _lastFillSeenLeak = leaks ? _lastFillSeen : null;
        _fillLeaks = leaks;
        _water.ShowPreviewMany(leaks ? null : rects);
        Prof("preview: meshes", sw);
        _fillCells = cells;
    }
    int _fillCells;

    /// <summary>The ground a fill started at this column measures its depth from: the surface under the crosshair when it
    /// aims into this column (a floor piece), else the dirt.</summary>
    double WaterStartGround(Vector2I c)
    {
        double dirt = _dirt.SurfaceUu(c.X, c.Y);
        if (_aimOverride == null && GroundVoxel(AimPoint()) == c && SurfaceAt(AimPoint()) is Vector3 hit && hit.Z > dirt) return hit.Z;
        return dirt;
    }

    static readonly (float X, float Y)[] ColumnSamples = { (0.5f, 0.5f), (0.1f, 0.1f), (0.9f, 0.1f), (0.1f, 0.9f), (0.9f, 0.9f) };

    /// <summary>How many of the column's sample points (centre, then corners) lie in a water-blocking piece just under the
    /// water level: only a piece that reaches up through the surface (a wall) blocks; one whose top lies below it (a
    /// floor) is the ground the water stands on. The same answer as rays down from the surface hitting a piece at once,
    /// without the physics queries (the click preview took 100-150 ms per search with them).</summary>
    int WaterBlockedRays(Vector2I c, double level, int rays = 5)
    {
        var index = _blockerIndex ?? BlockerIndex();
        float v = (float)Formats.GameUnits.Voxel, z = (float)level - 1;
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
        double v = Formats.GameUnits.Voxel;
        WaterLayer.Body? best = null; float bestT = float.MaxValue;
        if (dir.Z < -1e-4f)
            foreach (var b in _water.Bodies)
            {
                float t = ((float)b.Level - from.Z) / dir.Z;
                if (t <= 0 || t >= bestT || t > solidDist + 1) continue;
                var p = from + dir * t;
                int cx = (int)Math.Floor(p.X / v), cy = (int)Math.Floor(p.Y / v);
                if (cx < b.X0 || cx > b.X1 || cy < b.Y0 || cy > b.Y1 || b.Level <= _dirt.SurfaceUu(cx, cy)) continue;
                best = b; bestT = t;
            }
        if (best is WaterLayer.Body hit) return (hit, bestT);
        if (GroundVoxel(screen) is Vector2I gv && _water.BodiesAt(gv.X, gv.Y) is { Count: > 0 } under) return (under[0], solidDist);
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
        // a filled room is several rectangles of one level that touch: remove them together
        var level = aimed.Body.Level;
        var group = new List<WaterLayer.Body> { aimed.Body };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var b in _water.Bodies)
                if (!group.Contains(b) && Math.Abs(b.Level - level) < 0.01 && group.Any(g => b.X0 <= g.X1 + 1 && g.X0 <= b.X1 + 1 && b.Y0 <= g.Y1 + 1 && g.Y0 <= b.Y1 + 1))
                { group.Add(b); grew = true; }
        }
        Remember();
        _water.Bodies.RemoveAll(group.Contains);
        _water.Rebuild();
        ObjectsChanged();
        ShowStatus("Water removed. Ctrl+Z brings it back.");
    }

    // ---------------------------------------------------------------- moving
    void StartMove(Vector2 screen)
    {
        var o = PickObject(screen);
        if (o != null && !_objects.Selected.Contains(o)) _objects.SetSelection(new[] { o });
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object to move it."); return; }
        Remember();
        _moving = true;
        _movePrimary = o ?? _objects.Selected.First();
        _moveStart = _objects.Selected.ToDictionary(x => x, x => x.Position);
        _moveLift = 0;
        // the point under the crosshair is the handle: it follows the aimed surface, so the object keeps where it was
        // grabbed (no jump to its centre) and sinks into the ground when grabbed above its bottom
        var grab = SurfaceAt(screen) ?? _movePrimary.Position;
        _moveGrab = grab - _movePrimary.Position;
        UpdateProps();
    }

    void UpdateMove()
    {
        if (!_moving) return;
        var at = AimPoint();
        var start = _moveStart[_movePrimary];
        var target = start;
        bool ax = Input.IsKeyLabelPressed(Key.X), ay = Input.IsKeyLabelPressed(Key.Y), az = Input.IsKeyLabelPressed(Key.Z);
        if (!az && SurfaceAt(at, _objects.BodiesOf(_objects.Selected)) is Vector3 hit)
        {
            target = hit - _moveGrab;
            if (_snap) target = new Vector3(Mathf.Snapped(target.X, 50), Mathf.Snapped(target.Y, 50), target.Z);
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
        delta.Z += _moveLift;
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

    void EndMove()
    {
        _moving = false;
        _objects.Rebuild();   // colliders follow
        ObjectsChanged();
    }

    // ---------------------------------------------------------------- duplicate / delete
    void Duplicate()
    {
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
    (Terrain Kind, int Index) AimedTerrain(Vector2 screen)
    {
        if (AimedWater(screen) != null) return (Terrain.Water, 0);
        var hit = Ray(screen, 1u);
        if (hit.Count == 0) return (Terrain.None, -1);
        var g = hit["position"].AsVector3();
        double ux = g.X * 100, uy = g.Z * 100, uz = g.Y * 100;
        double vx = ux / Formats.GameUnits.Voxel, vy = uy / Formats.GameUnits.Voxel, vz = Formats.GameUnits.WorldZToVoxel(uz);
        int ball = -1; double best = 1.5;   // voxels outside the ball's surface still count as hitting it
        for (int i = 0; i < _dirt.Spheres.Count; i++)
        {
            var sp = _dirt.Spheres[i];
            double d = Math.Sqrt((vx - sp.X) * (vx - sp.X) + (vy - sp.Y) * (vy - sp.Y) + (vz - sp.Z) * (vz - sp.Z)) - sp.R;
            if (d < best) { best = d; ball = i; }
        }
        if (ball >= 0) return (Terrain.Ball, ball);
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

    static string TerrainName(Terrain k) => k switch { Terrain.Water => "water", Terrain.Ball => "dirt ball", Terrain.Area => "dirt area", _ => "" };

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
        var sel = _objects.Selected.ToList();
        _props.Visible = sel.Count > 0 && _tool != Tool.Place && _tool != Tool.Dirt;
        if (_keymap != null) _keymap.Visible = !_keymapHidden && !_props.Visible;   // the panel takes the right side
        if (!_props.Visible) return;
        var box = VBox(6);
        _props.AddChild(box);
        var o = sel[0];
        box.AddChild(Lbl(sel.Count == 1 ? o.Prefab?.Name ?? o.PrefabId : $"{sel.Count} objects", "HeaderSmall"));
        box.AddChild(Lbl("Hold Alt to edit with the mouse.", "Muted"));
        if (sel.Count == 1)
        {
            Row3(box, "Position (m)", "p", o.Position / 100, v => o.Position = v * 100, 0.1);
            Row3(box, "Turn (°)", "r", new Vector3(o.Yaw, o.Pitch, o.Roll), v => { o.Yaw = v.X; o.Pitch = v.Y; o.Roll = v.Z; }, 1, "yaw", "pitch", "roll");
            if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Goal || o.Prefab?.Shape == PrefabShape.Zone && o.Prefab.Kind == PrefabKind.Game)
                Row3(box, "Size (m)", "s", o.Size / 100, v => o.Size = new Vector3(Mathf.Max(v.X, 0.05f), Mathf.Max(v.Y, 0.05f), Mathf.Max(v.Z, 0.05f)) * 100, 0.05);
        }
        if (sel.Count == 1 && o.Prefab?.Kind == PrefabKind.Goal)
        {   // the game shows it as the goal's location ("Goal 1" when empty)
            var row = HBox(6);
            var l = Lbl("Name"); l.CustomMinimumSize = new Vector2(120, 0);
            row.AddChild(l);
            int no = _objects.Objects.Where(x => x.Prefab?.Kind == PrefabKind.Goal).ToList().IndexOf(o) + 1;
            var name = new LineEdit { Text = o.Text ?? "", PlaceholderText = $"Goal {no}", CustomMinimumSize = new Vector2(260, 0), MaxLength = 40,
                                      TooltipText = "shown in game as the goal's name" };
            name.TextChanged += t => { Remember("set:text"); o.Text = t; _dirty = true; UpdateSavedLabel(); };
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
            text.TextChanged += t => { Remember("set:text"); o.Text = t; _dirty = true; UpdateSavedLabel(); };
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
            box.AddChild(Lbl("GAME SETTINGS", "HeaderSmall"));
            foreach (var key in o.Settings.Keys.ToList())
            {
                var row = HBox(6);
                var l = Lbl(key); l.CustomMinimumSize = new Vector2(120, 0); l.TooltipText = Prefabs.SettingHint(key);
                row.AddChild(l);
                var spin = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = key is "Mode" or "Volume" ? 1 : 0.5, Value = o.Settings[key],
                                         CustomMinimumSize = new Vector2(110, 0), TooltipText = Prefabs.SettingHint(key), SelectAllOnFocus = true };
                string k = key;
                spin.ValueChanged += v => { Remember($"set:{k}"); o.Settings[k] = v; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
                row.AddChild(spin);
                box.AddChild(row);
                if (Prefabs.SettingHint(key) is { Length: > 0 } h)
                {   // under the field, wrapped (beside it the panel grew wider than the screen)
                    var hint = Lbl(h, "Muted"); hint.AddThemeFontSizeOverride("font_size", 14);
                    hint.AutowrapMode = TextServer.AutowrapMode.WordSmart; hint.CustomMinimumSize = new Vector2(380, 0);
                    box.AddChild(hint);
                }
            }
        }
        if (sel.All(x => x.Prefab?.Kind == PrefabKind.Mesh))
        {
            // the material is set with the Paint tool now; the panel only shows it
            var names = sel.Select(x => Prefabs.Material(x.Material).Name).Distinct().ToList();
            var row = HBox(8); var l = Lbl("Material"); l.CustomMinimumSize = new Vector2(120, 0); row.AddChild(l);
            row.AddChild(Lbl(names.Count == 1 ? names[0] : "mixed"));
            row.AddChild(Lbl("(Paint tool changes it)", "Muted"));
            box.AddChild(row);
            var water = new CheckBox { Text = "Water flows around it", ButtonPressed = sel.All(x => x.BlocksWater), FocusMode = Control.FocusModeEnum.None };
            water.Toggled += on => { Remember(); foreach (var x in sel) x.BlocksWater = on; ObjectsChanged(); };
            box.AddChild(water);
        }
    }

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
        string name = aimed?.Prefab?.Name;
        if (GizmoDragging || _goalDrag) return;
        if (_goalHot && GoalSelected is PlacedObject gs) { _crosshair.Hint = $"Hold left and drag: target water depth {TargetOf(gs):0} cm"; return; }
        if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle)
        {
            int a = _handles[_hotHandle].Axis;
            _crosshair.Hint = _tool switch
            {
                Tool.Move => $"Hold left and drag: move along {"XYZ"[a]}",
                Tool.Rotate => $"Hold left and drag: {RotateAxisNames[a]}",
                _ => a == 3 ? "Hold left and drag: all sides" : $"Hold left and drag: {ScaleAxisNames[a + 1]}",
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
                Tool.Select => name != null ? $"Click to select the {name}" : "",
                Tool.Duplicate => name != null ? $"Click to copy the {name}" : "Aim at an object",
                Tool.Delete => name != null ? $"Click to delete the {name}"
                    : AimedTerrain(AimPoint()).Kind is var tk and not Terrain.None ? $"Click to delete this {TerrainName(tk)}" : "Aim at an object, dirt or water",
                Tool.Place when _zoopStart != null || _placeHint != null && _snapEdge != null => _placeHint,
                Tool.Place when _template?.PrefabId == "ramp" => $"Ramp tilt {_template.Pitch:0}°: scroll to change",
                Tool.Place => _placeHint ?? "",
                Tool.DirtSphere => $"Click: dirt ball, {_sphereRadius * 0.6:0.0} m wide",
                Tool.DirtColumn => $"Sweep: columns {_columnHeight / 100:0.0} m high",
                Tool.Water when swept is WaterLayer.Body wb =>
                    $"{(wb.X1 - wb.X0 + 1) * 0.3:0.0} x {(wb.Y1 - wb.Y0 + 1) * 0.3:0.0} m, surface {(wb.Level - _water.LowestGround(wb)) / 100:0.0} m over the lowest ground   ·   the corner follows the cursor, 5 m ahead",
                Tool.Water when _fillLeaks => "No walls all around here: a click would run out   ·   sweep a rectangle instead",
                Tool.Water when _fillPreviewAt != null && _fillCells > 0 => $"Click: fill the blue area, {_fillCells * 0.09:0.0} m², {_waterDepth:0} cm deep",
                Tool.Water => $"Click: fill this room {_waterDepth:0} cm deep   ·   or sweep a rectangle",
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
    }

    /// <summary>Per frame: ghost, move drag, wheel speed, panel numbers.</summary>
    void ProcessTools()
    {
        _camera.WheelChangesSpeed = !WheelUsedByTool();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        UpdateGhost(); Prof("ghost", sw); sw.Restart();
        UpdateHoverAndHint(); Prof("hover and hint", sw); sw.Restart();
        UpdateMove();
        UpdateSphereStroke();
        UpdateFillPreview(); Prof("fill preview", sw); sw.Restart();
        UpdateGizmo(); Prof("gizmo", sw);
        SyncPropsNumbers();
    }
}
