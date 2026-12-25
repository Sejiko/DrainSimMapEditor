using System;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Keys and clicks for the tools: `_Input` first, then `HandleToolInput` with `ToolKey` and `ToolClick`.</summary>
public partial class EditorScreen
{
    /// <summary>Keys that must work even while a text field has focus or before the GUI sees them (wheel, Tab).</summary>
    public override void _Input(InputEvent raw)
    {
        if (_escMenu.Visible || FinishOpen || MapSettingsOpen || PageOpen) return;
        var e = Keys.In(raw, TypingInField());
        EarlyInput(e);
        // a key for a mouse button or the other way round: Godot only knows the real one, so the rest of the way is gone here
        if (ReferenceEquals(raw, e) || GetViewport().IsInputHandled() || raw is InputEventKey == e is InputEventKey) return;
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F11 }) { _app._Input(e); return; }
        if (e is InputEventKey) _camera.TakeInput(e);
        TakeInput(e, null);
        GetViewport().SetInputAsHandled();
    }

    void EarlyInput(InputEvent e)
    {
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
            if (k.Keycode == Key.Tab && k.Pressed && !k.AltPressed && !Input.IsKeyPressed(Key.Alt)) { if (_menu.Visible) CloseMenu(); else OpenMenu(); GetViewport().SetInputAsHandled(); return; }
            if (_menu.Visible)
            {
                if (k.Pressed && k.Keycode == Key.Escape) { CloseMenu(); GetViewport().SetInputAsHandled(); }
                return;   // typing in the search box
            }
            if (k.Keycode == Key.E && !k.CtrlPressed && k.Pressed && OpenRing == null) { OpenObjectSettings(); GetViewport().SetInputAsHandled(); }
            else if (k.Keycode == Key.Q && !k.CtrlPressed)
            {
                // the ring is open while Q is held; letting go picks the slot the cursor points at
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
            TakeInput(e, null);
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

    bool AnyMouseButtonHeld() => _test.LeftHeld ?? (Keys.Held(Act.Use) || Keys.Held(Act.Cancel) || Keys.Held(Act.Take));

    /// <summary>A text or number field has the keyboard: no tool keys, no flying.</summary>
    bool TypingInField() => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit or SpinBox;

    Ui.PaksPanel _paksPanel;

    /// <summary>The pak library page over the prefab menu; on closing, models of changed paks are drawn again.</summary>
    void OpenPaks()
    {
        if (IsInstanceValid(_paksPanel)) return;
        _paksPanel = new Ui.PaksPanel(Settings.GameValid ? Settings.Game.WorkshopDir : null, MissingPaks(), Settings.PakDirs());
        int edits = Paks.PakLibrary.Edits;
        _paksPanel.Closed += () =>
        {
            if (Paks.PakLibrary.Edits == edits) return;   // only looked: nothing to load again
            Paks.PakLibrary.ClearMeshes(); _objects.Rebuild(); _menu.Refresh(); _hotbar.Refresh(); UpdateProps();
        };
        if (_menu.Visible) _menu.AddChild(_paksPanel); else { _camera.InputEnabled = false; _paksPanel.TreeExited += () => { if (IsInsideTree() && !ToolMenusOpen) _camera.InputEnabled = true; }; _ui.AddChild(_paksPanel); }   // (also from the question when a level opens)
    }

    void OpenMenu() { CancelDrag(); _camera.StopLooking(); _camera.InputEnabled = false; _menu.Open(); }
    void CloseMenu() { _menu.Close(); _camera.InputEnabled = true; }

    PanelContainer _markerLegend;

    /// <summary>F2: the box markers (ObjectLayer.BoxMarkers) and their colour legend, in the right column.</summary>
    Label _fpsLabel;

    /// <summary>Finding 8: the expert view (F2): the numbers a player does not need (dirt counts, the aim and the
    /// selection in metres, the project folder) plus the box markers and the frame rate. Off by default, not saved.</summary>
    bool _expert;

    void ApplyExpertView()
    {
        foreach (var c in new Control[] { _folderLabel, _dirtSep, _dirtHead, _dirtLabel, _posBubble }) if (c != null) c.Visible = _expert;
        if (_keymap != null && ObjectLayer.BoxMarkers != _expert) ToggleBoxMarkers();
    }

    void ToggleBoxMarkers()
    {
        ObjectLayer.BoxMarkers = !ObjectLayer.BoxMarkers;
        _objects.Rebuild();
        if (_markerLegend == null)
        {
            _markerLegend = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            _markerLegend.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
            var box = new VBoxContainer();
            box.AddChild(new Label { Text = Keys.Say("Box markers (F2)") });
            foreach (var (name, color) in ObjectLayer.MarkerLegend)
            {
                var row = new HBoxContainer();
                row.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(18, 18) });
                row.AddChild(new Label { Text = name });
                box.AddChild(row);
            }
            _markerLegend.AddChild(box);
            _rightCol.AddChild(_markerLegend);   // round 3, 44: on the left it hid the key hints and the hotbar's first slots
        }
        _markerLegend.Visible = ObjectLayer.BoxMarkers;
        UpdateFpsLabel();
        UpdateKeymap();
        ShowStatus(ObjectLayer.BoxMarkers ? "Expert view on: folder, dirt numbers, positions, box markers, FPS   (F2)" : "Expert view off   (F2)");
    }

    void UpdateFpsLabel()
    {
        bool show = ObjectLayer.BoxMarkers || Settings.ShowFps;
        if (_fpsLabel == null && show)
        {   // the frame rate, top middle (F2 together with the box markers)
            _fpsLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
            _fpsLabel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
            _fpsLabel.Position = new Vector2(-60, 12); _fpsLabel.CustomMinimumSize = new Vector2(120, 0);
            _fpsLabel.AddThemeFontSizeOverride("font_size", 20);
            _fpsLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
            _fpsLabel.AddThemeConstantOverride("outline_size", 6);
            _hud.AddChild(_fpsLabel);
        }
        if (_fpsLabel != null) _fpsLabel.Visible = show;
    }

    void ToggleSnap()
    {
        _snap = !_snap;
        ShowStatus(_snap ? $"Snap on: 15 cm water grid, {Settings.TurnStep:0.#}° steps, edge snapping   (G)" : "Snap off   (G)");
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
        // the selection holds from tool to tool (PO round 2; it was cleared here); the hover glow starts clean
        _objects.SetHover(null);
        UpdateProps();
        switch (WheelTools[pick])
        {
            case "Select": SetTool(Tool.Select); break;
            case "Move": SetTool(Tool.Move); break;
            case "Rotate": SetTool(Tool.Rotate); break;
            case "Scale": SetTool(Tool.Scale); break;
            case "Paint": SetTool(Tool.Paint); break;
            case "Dirt": SetTool(_lastDirt); break;   // the type used last
            case "Water": SetTool(Tool.Water); break;
            case "Duplicate": SetTool(Tool.Duplicate); break;
            case "Delete": SetTool(Tool.Delete); break;
        }
        ShowStatus("");   // the tool is named in the panel; "Delete tool" stayed there long after
    }

    /// <summary>Tool keys and clicks (called from _UnhandledInput). True when handled.</summary>
    bool HandleToolInput(InputEvent e)
    {
        if (ToolMenusOpen) return false;
        if (e is InputEventKey { Pressed: true, Echo: false } ok && OnboardingKey(ok)) return true;   // Enter: the tutorial's next step
        if (e is InputEventKey { Pressed: true, Echo: false } k && ToolKey(k)) return true;
        return e is InputEventMouseButton mb && ToolClick(mb);
    }

    /// <summary>A key pressed with a tool: hotbar slots, view toggles, each tool's own keys, Delete.</summary>
    bool ToolKey(InputEventKey k)
    {
        if (k.Keycode is >= Key.Key1 and <= Key.Key9 or >= Key.Kp1 and <= Key.Kp9 && !k.CtrlPressed)
        {
            int slot = k.Keycode >= Key.Kp1 ? (int)(k.Keycode - Key.Kp1) : (int)(k.Keycode - Key.Key1);   // number row or number block
            HoldSlot(slot);
            return true;
        }
        if (k.Keycode == Key.H && k.AltPressed) { ShowOrUnlockAll(true); return true; }   // Alt+H: show every hidden object
        if (k.Keycode == Key.H && !k.CtrlPressed) { _keymapHidden = !_keymapHidden; _keymapFull = false; UpdateKeymap(); return true; }
        if (k.Keycode == Key.G && !k.CtrlPressed) { ToggleSnap(); return true; }
        if (k.Keycode == Key.V && !k.CtrlPressed) { _onbSawV = true; CycleAimedObject(); return true; }   // feature 8: the next object at this spot
        if (k.Keycode == Key.F2) { _expert = !_expert; ApplyExpertView(); UpdateKeymap(); return true; }
        if (k.Keycode == Key.F3) { ToggleSpikes(); return true; }
        if (k.Keycode == Key.F5) { TestInGame(); return true; }   // round 2, finding 5: Play in DrainSim
        if (k.Keycode == Key.F1)
        {   // closed -> the tool's keys -> all keys -> closed
            if (_keymapHidden) { _keymapHidden = false; _keymapFull = false; }
            else if (!_keymapFull) { _keymapFull = true; Saw("allkeys"); }
            else { _keymapHidden = true; _keymapFull = false; }
            UpdateKeymap(); return true;
        }
        if (FlushKeyTool && k.Keycode == Key.B && !k.CtrlPressed)
        {
            if (_dragStart != null) return true;
            if (FlushAreas().Count > 0) { ToggleFlush(); return true; }
            if (DirtTool) { ShowStatus("B makes the top of a dirt area level: aim at one from Area, Block or Fill."); return true; }
        }
        if (_tool == Tool.Place && _template?.PrefabId == "ramp" && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
        {   // the ramp's tilt (the wheel turns it, like a wall)
            _template.Pitch = Mathf.Clamp(_template.Pitch + (k.Keycode is Key.Minus or Key.KpSubtract ? -5 : 5), 0, 45);
            if (_followYaw != null) { _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw; }
            Saw("tilt");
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
            BrushSizeStep(d);   // a tap: one step
            _sizeKey = k.Keycode; _sizeDir = d; _sizeHeldMs = Time.GetTicksMsec();
            return true;
        }
        if (DirtTool && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
        {   // area, block, fill: the height in 10 cm steps (the wheel: 50 cm)
            DirtHeightStep(k.Keycode is Key.Minus or Key.KpSubtract ? -1 : 1, 10);
            return true;
        }
        if (k.Keycode == Key.R && !k.CtrlPressed && (DirtTool || _tool == Tool.Water)) { NextType(); return true; }
        if (k.Keycode == Key.Delete && _tool == Tool.Water && AimedWater(AimPoint()) != null) { RemoveWaterAt(AimPoint()); return true; }
        if (k.Keycode == Key.Delete) { DeleteKey(); return true; }
        return false;
    }

    /// <summary>A mouse button with a tool: the wheel, ends of drags, then each tool's press.</summary>
    bool ToolClick(InputEventMouseButton mb)
    {
        var at = PointerPosition(mb.Position);
        if (mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && (_tool == Tool.Place || !Keys.Held(Act.Free)))   // (Place: Alt = no snapping, the wheel still turns)
        {
            int wd = mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            // Ctrl + wheel scrolls the hotbar (only that); the plain wheel belongs to the tool
            if (mb.CtrlPressed && _selStart == null) ScrollHotbar(-wd);   // (Ctrl + sweep adds a box: the wheel sets its height)
            else if (WheelUsedByTool()) OnWheel(wd);
            return true;
        }
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _pendingGrabMs != 0)
        {
            _pendingGrabMs = 0;
            if (_tool == Tool.Duplicate) ShowStatus("Hold left and drag to pull a copy off it.");
            return true;
        }
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _moving) { EndMove(); return true; }
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _zoopStart != null) { EndZoop(); return true; }
        if (mb.ButtonIndex == MouseButton.Left && _tool == Tool.Water) return WaterToolClick(mb, at);
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _selStart != null) { EndSelectBox(at, mb.CtrlPressed); return true; }
        if (!mb.Pressed) return false;
        switch (mb.ButtonIndex)
        {
            case MouseButton.Right: StepBack(); return true;   // round 3, 40: one step back, in every tool
            case MouseButton.Middle:
                if (_tool == Tool.Paint) { PickPaint(at); return true; }
                if (_tool == Tool.Water)
                {
                    if (AimedWater(at) is { } wb)
                    { _waterDepth = Math.Clamp(Math.Round((wb.Body.Level - _water.LowestGround(wb.Body)) / 10) * 10, 10, Formats.GameUnits.MaxTopZ - Formats.GameUnits.Z0); UpdateKeymap(); ShowStatus($"Depth {_waterDepth:0} cm (taken from that water)."); }
                    return true;
                }
                if (PickObject(at) is PlacedObject src && src.Prefab != null) { _onbSawMiddle = true; Hold(src.Prefab, src); }
                return true;
            case MouseButton.Left:
                if (StartGoalDrag()) return true;
                if (!(mb.CtrlPressed && (_tool is Tool.Move or Tool.Rotate)) && StartGizmoDrag()) return true;   // Ctrl+click picks the piece behind the arrows (Scale: Ctrl stretches)
                switch (_tool)
                {
                    case Tool.Place when CanZoop: StartZoop(); return true;
                    case Tool.Place: PlaceHeld(); return true;
                    case Tool.Paint: PaintAt(at); return true;
                    case Tool.Delete: DeleteAt(at); return true;
                    case Tool.Duplicate:   // a short hold pulls the copy off (three quick clicks left three copies on one spot)
                        if (PickObject(at) == null && TerrainProxyAt(at) == null) { ShowStatus("Aim at an object to copy it."); return true; }
                        _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at;
                        return true;
                    case Tool.DirtSphere: PlaceDirtSphere(); return true;
                    case Tool.DirtBlob: PlaceBlob(); return true;
                    case Tool.DirtFill: FillDirt(at); return true;
                    case Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale when mb.DoubleClick && !mb.CtrlPressed && PickObject(at) != null:
                        SelectAt(at, false, same: true); AnchorGizmo(at); return true;   // round 3, 13: all of the same kind
                    case Tool.Move when mb.CtrlPressed: SelectAt(at, add: true); AnchorGizmo(at); return true;
                    case Tool.Move:   // the grab starts after a short hold: a quick press on an arrow (over the object) is not a grab
                        if (PickObject(at) == null && TerrainProxyAt(at) != null)
                        {   // dirt / water: its arrows, and held it is grabbed (a pool only has its level)
                            if (!AimedInSelection(at)) SelectAt(at, false);
                            AnchorGizmo(at);
                            if (SelectedPool == null) { _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at; }
                            return true;
                        }
                        if (PickObject(at) is PlacedObject mo)
                        {   // selected at once (its arrows show); held, it is grabbed
                            if (Misclick(at, false)) return true;
                            if (!_objects.Selected.Contains(mo)) SelectAt(at, false);
                            AnchorGizmo(at);
                            _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at;
                        }
                        return true;
                    case Tool.Select: StartSelectBox(at); return true;
                    case Tool.Rotate: case Tool.Scale:   // a click on a selected piece keeps the whole selection (it lost all but that one)
                        if (mb.CtrlPressed || !AimedInSelection(at)) SelectAt(at, add: mb.CtrlPressed); else _lookSelected = null;
                        AnchorGizmo(at); return true;
                }
                break;
        }
        return false;
    }
}
