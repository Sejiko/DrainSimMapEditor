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
/// crosshair, selecting (right click, Ctrl adds), the toolbelt wheel (hold Q or G: select, move, rotate, scale, dirt,
/// duplicate, delete, snap), the properties panel, the keymap and one undo history for dirt and objects.
/// </summary>
public partial class EditorScreen
{
    enum Tool { Select, Move, Rotate, Scale, Dirt, DirtSphere, DirtColumn, Water, Place }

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
    // move drag
    bool _moving;
    PlacedObject _movePrimary;
    Dictionary<PlacedObject, Vector3> _moveStart;
    float _moveLift;
    // history
    record Snapshot(DirtAreas.Area[] Areas, DirtAreas.Sphere[] Spheres, PlacedObject[] Objects, WaterLayer.Body[] Water);
    readonly List<Snapshot> _undo = new(), _redo = new();
    string _lastOp;
    ulong _lastOpMs;

    static readonly string[] WheelTools = { "Select", "Move", "Rotate", "Scale", "Dirt", "Duplicate", "Delete", "Snap" };
    static readonly string[] DefaultHotbar = { "wall", "floor", "block", "ramp", "pillar", "stairs", "dirt", "player_start", "truck_spawn" };

    /// <summary>Tools that drag a dirt rectangle (flat area or columns).</summary>
    bool DirtMode => _tool is Tool.Dirt or Tool.DirtColumn;
    bool ToolMenusOpen => (_menu?.Visible ?? false) || (_wheel?.Visible ?? false);
    float AngleStep => _snap ? 15f : 5f;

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
        _keymap.OffsetRight = -14; _keymap.OffsetTop = 64;
        _hud.AddChild(_keymap);

        _props = new PanelContainer { ThemeTypeVariation = "Overlay", Visible = false, CustomMinimumSize = new Vector2(330, 0) };
        _props.AnchorLeft = _props.AnchorRight = 1;
        _props.AnchorTop = _props.AnchorBottom = 1;
        _props.GrowHorizontal = Control.GrowDirection.Begin;
        _props.GrowVertical = Control.GrowDirection.Begin;
        _props.OffsetRight = -14; _props.OffsetBottom = -14;
        _hud.AddChild(_props);

        _menu = new PrefabMenu();
        _menu.Picked = p => { CloseMenu(); Hold(p); };
        _menu.Advanced = Settings.AdvancedPrefabs;
        _menu.AdvancedChanged = on => { Settings.AdvancedPrefabs = on; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _menu.MaterialChosen = id => { _placeMaterial = id; if (_template?.Prefab?.Kind == PrefabKind.Mesh) _template.Material = id; };
        _menu.Assigned = (slot, p) => { _hotbar.Ids[slot] = p.Id; _hotbar.Refresh(); Settings.Hotbar = _hotbar.Ids.ToArray(); if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _ui.AddChild(_menu);

        _camera.WalkingChanged = () => { UpdateKeymap(); ShowStatus(_camera.Walking ? "Walking: W A S D, Space jumps, Shift runs. Double Space flies again." : "Flying again."); };
        SetTool(Tool.Select);
    }

    static string WheelHint(string t) => t switch
    {
        "Select" => "Click objects to select them",
        "Move" => "Aim at an object,\nhold left and look around",
        "Rotate" => "Aim at an object,\nscroll the mouse wheel",
        "Scale" => "Aim at an object,\nscroll the mouse wheel",
        "Dirt" => "Flat dirt area\n(sphere and column: Tab > Dirt)",
        "Duplicate" => "Copy the selection or\nthe aimed object (Ctrl+D)",
        "Delete" => "Remove the selection or\nthe aimed object (Del)",
        "Snap" => "0.5 m grid and 15° steps\non / off",
        _ => "",
    };

    void SetTool(Tool t)
    {
        if (_moving) EndMove();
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
            Tool.Dirt => "Tool: Dirt area",
            _ => $"Tool: {t}",
        };
        _toolHint.Text = t switch
        {
            Tool.Select => "Click objects to select them. Ctrl+click adds more.",
            Tool.Move => "Aim at an object, hold left and look where it should go.",
            Tool.Rotate => "Aim at an object (or select some) and scroll. Hold X or Y for the other axes.",
            Tool.Scale => "Aim at an object (or select some) and scroll. Hold X, Y or Z for one side.",
            Tool.Dirt => "Hold left and sweep the crosshair over the ground.",
            Tool.DirtSphere => "Left click places a ball of dirt. Scroll changes its size.",
            Tool.DirtColumn => "Hold left and sweep: quick-to-dig columns. Scroll sets the height.",
            Tool.Water => "Hold left and sweep a rectangle: it fills up to the water level. Scroll sets the depth.",
            Tool.Place => "Left click places it. Wheel turns it. Right click: stop placing.",
            _ => "",
        };
        UpdateKeymap();
        UpdateProps();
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
        _keymap.Visible = !_keymapHidden;
        var keys = new List<(string, string)>
        {
            ("Mouse", "look"), ("W A S D", "move"),
            _camera?.Walking == true ? ("Space", "jump") : ("Space / Shift", "up / down"),
            _camera?.Walking == true ? ("Shift", "run") : ("Ctrl", "faster"),
            ("Double Space", _camera?.Walking == true ? "back to flying" : "walk (gravity)"),
            ("Q or G (hold)", "toolbelt"), ("Tab", "prefabs"), ("1 - 9", "hotbar"),
        };
        switch (_tool)
        {
            case Tool.Place:
                keys.Add(("Left click", "place"));
                if (_template?.PrefabId == "ramp") { keys.Add(("Wheel", "tilt 5°")); keys.Add(("Z + wheel", $"turn {AngleStep:0}°")); }
                else keys.Add(("Wheel", $"turn {AngleStep:0}°"));
                keys.Add(("Right click", "stop placing"));
                break;
            case Tool.Move: keys.Add(("Left (hold)", "drag")); keys.Add(("Wheel (drag)", "raise / lower")); keys.Add(("X / Y (hold)", "only along X / Y")); keys.Add(("Z (hold)", "only up / down")); break;
            case Tool.Rotate: keys.Add(("Wheel", $"turn {AngleStep:0}°")); keys.Add(("X / Y (hold)", "roll / pitch")); break;
            case Tool.Scale: keys.Add(("Wheel", "bigger / smaller")); keys.Add(("X / Y / Z (hold)", "one side only")); break;
            case Tool.Dirt: keys.Add(("Left (hold)", "sweep dirt")); break;
            case Tool.DirtSphere: keys.Add(("Left click", "place ball")); keys.Add(("Wheel", $"size {_sphereRadius * 0.3:0.0} m")); break;
            case Tool.DirtColumn: keys.Add(("Left (hold)", "sweep columns")); keys.Add(("Wheel", $"height {_columnHeight / 100:0.0} m")); break;
            case Tool.Water: keys.Add(("Left (hold)", "sweep water")); keys.Add(("Wheel", $"depth {_waterDepth:0} cm")); break;
            default: keys.Add(("Left click", "select")); keys.Add(("Ctrl + click", "add to selection")); break;
        }
        if (_tool != Tool.Place) keys.Add(("Right click", "select object"));
        keys.Add(("Middle click", "take that prefab"));
        keys.Add(("Ctrl+D / Del", "duplicate / delete"));
        keys.Add(("Ctrl+Z / Ctrl+Y", "undo / redo"));
        keys.Add(("Alt (hold)", "mouse for panels"));
        keys.Add(("Esc", "menu"));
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
        _dirty = true;
        UpdateSavedLabel();
        UpdateDirtLabel();
        UpdateProps();
    }

    // ---------------------------------------------------------------- input
    /// <summary>Keys that must work even while a text field has focus or before the GUI sees them (wheel, Tab).</summary>
    public override void _Input(InputEvent e)
    {
        if (_escMenu.Visible || FinishOpen) return;
        if (e is InputEventKey { Echo: false } k)
        {
            if (k.Keycode == Key.Tab && k.Pressed) { if (_menu.Visible) CloseMenu(); else OpenMenu(); GetViewport().SetInputAsHandled(); return; }
            if (_menu.Visible)
            {
                if (k.Pressed && k.Keycode == Key.Escape) { CloseMenu(); GetViewport().SetInputAsHandled(); }
                return;   // typing in the search box
            }
            if (k.Keycode is Key.Q or Key.G && !k.CtrlPressed)
            {
                if (k.Pressed && !_wheel.Visible) { _wheel.Open(); _camera.InputEnabled = false; }
                else if (!k.Pressed && _wheel.Visible) CloseWheel(apply: true);
                GetViewport().SetInputAsHandled();
            }
        }
        else if (e is InputEventMouseMotion mm && _wheel.Visible)
        {
            _wheel.Feed(mm.Relative);
            GetViewport().SetInputAsHandled();
        }
    }

    void OpenMenu() { _camera.StopLooking(); _camera.InputEnabled = false; _menu.Open(); }
    void CloseMenu() { _menu.Close(); _camera.InputEnabled = true; }

    void CloseWheel(bool apply)
    {
        int pick = _wheel.Hovered;
        _wheel.Visible = false;
        _camera.InputEnabled = true;
        if (!apply || pick < 0) return;
        switch (WheelTools[pick])
        {
            case "Select": SetTool(Tool.Select); break;
            case "Move": SetTool(Tool.Move); break;
            case "Rotate": SetTool(Tool.Rotate); break;
            case "Scale": SetTool(Tool.Scale); break;
            case "Dirt": SetTool(Tool.Dirt); break;
            case "Duplicate": Duplicate(); break;
            case "Delete": DeleteSelection(); break;
            case "Snap": _snap = !_snap; ShowStatus($"Snap {(_snap ? "on: 0.5 m grid, 15° steps" : "off")}"); UpdateKeymap(); break;
        }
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
            if (k.Keycode is Key.Delete or Key.Backspace) { DeleteSelection(); return true; }
        }
        if (e is InputEventMouseButton mb)
        {
            var at = PointerPosition(mb.Position);
            if (mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && WheelUsedByTool())
            {
                OnWheel(mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
                return true;
            }
            if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _moving) { EndMove(); return true; }
            if (mb.ButtonIndex == MouseButton.Left && _tool == Tool.Water)
            {
                var wv = GroundVoxel(at);
                if (mb.Pressed)
                {
                    if (wv is Vector2I w0 && DirtAreas.Inside(w0)) _waterStart = w0;
                    else ShowStatus("Water only fits inside the map border.");
                }
                else if (_waterStart.HasValue)
                {
                    Remember();
                    _water.Bodies.Add(_water.MakeBody(_waterStart.Value, wv ?? _waterStart.Value, _waterDepth));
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
                case MouseButton.Right:
                    if (_tool == Tool.Place || _tool == Tool.Dirt) SetTool(Tool.Select);
                    SelectAt(at, mb.CtrlPressed);
                    return true;
                case MouseButton.Middle:
                    if (PickObject(at) is PlacedObject src && src.Prefab != null) Hold(src.Prefab, src);
                    return true;
                case MouseButton.Left:
                    switch (_tool)
                    {
                        case Tool.Place: PlaceHeld(); return true;
                        case Tool.DirtSphere: PlaceDirtSphere(); return true;
                        case Tool.Move: StartMove(at); return true;
                        case Tool.Select: case Tool.Rotate: case Tool.Scale: SelectAt(at, mb.CtrlPressed); return true;
                    }
                    break;
            }
        }
        return false;
    }

    bool WheelUsedByTool() => _tool is Tool.Place or Tool.Rotate or Tool.Scale or Tool.DirtSphere or Tool.DirtColumn or Tool.Water || _moving;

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
        if (_tool == Tool.DirtSphere) { _sphereRadius = Math.Clamp(_sphereRadius + dir, 2, 30); UpdateKeymap(); return; }
        if (_tool == Tool.DirtColumn) { _columnHeight = Math.Clamp(_columnHeight + dir * 50, 50, 1500); UpdateKeymap(); return; }
        if (_tool == Tool.Water) { _waterDepth = Math.Clamp(_waterDepth + dir * 10, 10, 500); UpdateKeymap(); return; }
        var targets = Targets();
        if (targets.Count == 0) { ShowStatus("Aim at an object (or select some) first."); return; }
        Remember(_tool == Tool.Rotate ? "rotate" : "scale");
        foreach (var o in targets)
        {
            if (_tool == Tool.Rotate)
            {
                float d = dir * AngleStep;
                if (ax) o.Roll = Wrap(o.Roll + d); else if (ay) o.Pitch = Wrap(o.Pitch + d); else o.Yaw = Wrap(o.Yaw + d);
            }
            else if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game)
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

    Vector2 AimPoint() => Input.MouseMode == Input.MouseModeEnum.Captured ? GetViewport().GetVisibleRect().Size / 2 : GetViewport().GetMousePosition();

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

    /// <summary>Snap to the 0.5 m grid and read the surface height again at the snapped spot (on slopes and edges the
    /// height under the crosshair is not the height under the snapped point).</summary>
    /// <summary>Surface point and its normal (both Unreal) under the crosshair.</summary>
    (Vector3 Point, Vector3 Normal)? SurfaceHitAt(Vector2 screen, Rid[] exclude = null)
    {
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer, exclude);
        if (hit.Count == 0) return null;
        var p = hit["position"].AsVector3(); var n = hit["normal"].AsVector3();
        return (new Vector3(p.X * 100, p.Z * 100, p.Y * 100), new Vector3(n.X, n.Z, n.Y));
    }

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

    void SelectAt(Vector2 screen, bool add)
    {
        var o = PickObject(screen);
        var sel = add ? _objects.Selected.ToList() : new List<PlacedObject>();
        if (o != null) { if (add && sel.Contains(o)) sel.Remove(o); else sel.Add(o); }
        _objects.SetSelection(sel);
        UpdateProps();
    }

    // ---------------------------------------------------------------- placing
    void UpdateGhost()
    {
        if (_tool != Tool.Place || _template == null || ToolMenusOpen) { if (_ghost != null) { _objects.ShowGhost(null, true); _ghost = null; } return; }
        var center = GetViewport().GetVisibleRect().Size / 2;
        var at = Input.MouseMode == Input.MouseModeEnum.Captured ? center : GetViewport().GetMousePosition();
        if (SurfaceAt(at) is not Vector3 hit) { _objects.ShowGhost(null, true); _ghost = null; return; }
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
        _objects.ShowGhost(_ghost, true);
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

    void PlaceDirtSphere()
    {
        if (DirtSphereAt() is not Vector3 c) { ShowStatus("Dirt only fits inside the map border."); return; }
        _dirt.AddSphere(new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius));
        ShowStatus("");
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
        UpdateProps();
    }

    void UpdateMove()
    {
        if (!_moving) return;
        var center = GetViewport().GetVisibleRect().Size / 2;
        var at = Input.MouseMode == Input.MouseModeEnum.Captured ? center : GetViewport().GetMousePosition();
        var start = _moveStart[_movePrimary];
        var target = start;
        bool ax = Input.IsKeyLabelPressed(Key.X), ay = Input.IsKeyLabelPressed(Key.Y), az = Input.IsKeyLabelPressed(Key.Z);
        if (!az && SurfaceAt(at, _objects.BodiesOf(_objects.Selected)) is Vector3 hit)
        {
            target = Snapped(hit, _objects.BodiesOf(_objects.Selected));
            target.Z += _movePrimary.HalfHeightUu();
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

    void DeleteSelection()
    {
        if (_objects.Selected.Count == 0 && Targets() is { Count: > 0 } aimed) _objects.SetSelection(aimed);
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object (or select some) to delete it."); return; }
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
            if (o.Prefab?.Kind == PrefabKind.Mesh || o.Prefab?.Shape == PrefabShape.Zone && o.Prefab.Kind == PrefabKind.Game)
                Row3(box, "Size (m)", "s", o.Size / 100, v => o.Size = new Vector3(Mathf.Max(v.X, 0.05f), Mathf.Max(v.Y, 0.05f), Mathf.Max(v.Z, 0.05f)) * 100, 0.05);
        }
        if (sel.Count == 1 && o.Prefab?.TextKey != null)
        {
            var row = HBox(6);
            var l = Lbl("Hint text"); l.CustomMinimumSize = new Vector2(96, 0);
            row.AddChild(l);
            var text = new LineEdit { Text = o.Text ?? "", PlaceholderText = o.Prefab.DefaultText, CustomMinimumSize = new Vector2(260, 0),
                                      TooltipText = "shown on screen when the player walks in" };
            text.TextChanged += t => { Remember("set:text"); o.Text = t; _dirty = true; UpdateSavedLabel(); };
            row.AddChild(text);
            box.AddChild(row);
        }
        if (sel.Count == 1 && o.Prefab?.Kind == PrefabKind.Game && o.Prefab.Hint.Length > 60)
        {   // helpers: the full description, since they are invisible in game
            var d = Lbl(o.Prefab.Hint, "Muted"); d.AutowrapMode = TextServer.AutowrapMode.WordSmart; d.CustomMinimumSize = new Vector2(330, 0);
            box.AddChild(d);
        }
        if (sel.Count == 1 && o.Settings != null)
        {
            box.AddChild(Lbl("GAME SETTINGS", "HeaderSmall"));
            foreach (var key in o.Settings.Keys.ToList())
            {
                var row = HBox(6);
                var l = Lbl(key); l.CustomMinimumSize = new Vector2(96, 0); l.TooltipText = Prefabs.SettingHint(key);
                row.AddChild(l);
                var spin = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = key is "Mode" or "Volume" ? 1 : 0.5, Value = o.Settings[key],
                                         CustomMinimumSize = new Vector2(96, 0), TooltipText = Prefabs.SettingHint(key), SelectAllOnFocus = true };
                string k = key;
                spin.ValueChanged += v => { Remember($"set:{k}"); o.Settings[k] = v; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
                row.AddChild(spin);
                var hint = Lbl(Prefabs.SettingHint(key), "Muted"); hint.AddThemeFontSizeOverride("font_size", 11);
                row.AddChild(hint);
                box.AddChild(row);
            }
        }
        if (sel.All(x => x.Prefab?.Kind == PrefabKind.Mesh))
        {
            var mat = new OptionButton { FocusMode = Control.FocusModeEnum.None };
            for (int i = 0; i < Prefabs.Materials.Length; i++) mat.AddItem(Prefabs.Materials[i].Name, i);
            mat.Select(Array.FindIndex(Prefabs.Materials, m => m.Id == o.Material));
            mat.ItemSelected += i => { Remember(); foreach (var x in sel) { x.Material = Prefabs.Materials[i].Id; _objects.Refresh(x); } ObjectsChanged(); };
            var row = HBox(8); var l = Lbl("Material"); l.CustomMinimumSize = new Vector2(96, 0); row.AddChild(l); row.AddChild(mat);
            box.AddChild(row);
            var water = new CheckBox { Text = "Water flows around it", ButtonPressed = sel.All(x => x.BlocksWater), FocusMode = Control.FocusModeEnum.None };
            water.Toggled += on => { Remember(); foreach (var x in sel) x.BlocksWater = on; ObjectsChanged(); };
            box.AddChild(water);
        }
    }

    void Row3(VBoxContainer box, string label, string key, Vector3 v, Action<Vector3> set, double step, string a = "x", string b = "y", string c = "z")
    {
        var row = HBox(4);
        var l = Lbl(label); l.CustomMinimumSize = new Vector2(96, 0);
        row.AddChild(l);
        var spins = new SpinBox[3];
        string[] names = { a, b, c };
        float[] vals = { v.X, v.Y, v.Z };
        for (int i = 0; i < 3; i++)
        {
            var s = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = step, Value = vals[i], CustomMinimumSize = new Vector2(70, 0), TooltipText = names[i], SelectAllOnFocus = true };
            s.GetLineEdit().AddThemeFontSizeOverride("font_size", 13);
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
        bool objectTool = _tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale;
        var aimed = objectTool && !_moving && !ToolMenusOpen ? PickObject(AimPoint()) : null;
        _objects.SetHover(aimed);
        string name = aimed?.Prefab?.Name;
        _crosshair.Hint = _moving ? "Let go to drop it"
            : _tool switch
            {
                Tool.Rotate => name != null ? $"Scroll to turn the {name}" : _objects.Selected.Count > 0 ? "Scroll to turn the selection" : "Aim at an object",
                Tool.Scale => name != null ? $"Scroll to resize the {name}" : _objects.Selected.Count > 0 ? "Scroll to resize the selection" : "Aim at an object",
                Tool.Move => name != null ? $"Hold left to move the {name}" : "Aim at an object",
                Tool.Select => name != null ? $"Click to select the {name}" : "",
                Tool.Place when _template?.PrefabId == "ramp" => $"Ramp tilt {_template.Pitch:0}°: scroll to change",
                Tool.DirtSphere => $"Click: dirt ball, {_sphereRadius * 0.6:0.0} m wide",
                Tool.DirtColumn => $"Sweep: columns {_columnHeight / 100:0.0} m high",
                Tool.Water => $"Sweep: water {_waterDepth:0} cm deep",
                _ => "",
            };
        if (_tool == Tool.Water && _waterStart.HasValue && GroundVoxel(AimPoint()) is Vector2I wcur)
            _water.ShowPreview(_water.MakeBody(_waterStart.Value, wcur, _waterDepth));
        if (_tool == Tool.DirtSphere && !ToolMenusOpen && DirtSphereAt() is Vector3 sc)
            _dirt.ShowSpherePreview(new DirtAreas.Sphere(sc.X, sc.Y, sc.Z, _sphereRadius));
        else _dirt.ShowSpherePreview(null);
    }

    /// <summary>Per frame: ghost, move drag, wheel speed, panel numbers.</summary>
    void ProcessTools()
    {
        _camera.WheelChangesSpeed = !WheelUsedByTool();
        UpdateGhost();
        UpdateHoverAndHint();
        UpdateMove();
        SyncPropsNumbers();
    }
}
