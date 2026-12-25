using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-controls`: box select (sweep in the Select tool), a click still selecting one, the E action ring, and the
/// removed keys (Backspace, the Ctrl axis tap).</summary>
public partial class EditorScreen
{
    async void TestControlsAndQuit()
    {
        async Task Drawn() { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }   // what a control notes while it draws
        await ProcessFrames(10);
        // three blocks in a row 2 m apart, the camera 4 m above the middle one looking straight down
        _objects.Objects.Clear();
        double g = _dirt.SurfaceUu(0, 0);
        PlacedObject Put(float x)
        {
            var o = PlacedObject.Create(Prefabs.Get("block"), Vector3.Zero);
            o.Position = new Vector3(x, 0, (float)g + o.HalfHeightUu());
            _objects.Objects.Add(o);
            return o;
        }
        var a = Put(-200); var b = Put(0); var c = Put(200);
        _objects.Rebuild();
        _camera.Set(WorldCoords.FromUnreal(0, 0, g + 400), 0, -1.5f);
        SetTool(Tool.Select);
        await ProcessFrames(3);
        Vector2 Screen(float x, float y) => _camera.UnprojectPosition(WorldCoords.FromUnreal(x, y, g + 1));

        // a sweep from beside the first block to between the second and the third: the first two
        _test.LeftHeld = true;
        StartSelectBox(Screen(-300, -100));
        _aimOverride = Screen(100, 100); await ProcessFrames(3);
        bool boxShown = _selBox?.Visible == true;
        EndSelectBox(Screen(100, 100), false); _test.LeftHeld = null;
        Check("sweep selects the objects inside", _objects.Selected.SetEquals(new[] { a, b }), $"selected {_objects.Selected.Count}, box shown {boxShown}");
        Check("the see-through box shows while sweeping", boxShown);

        // a click (no sweep) on the third: only it
        _test.LeftHeld = true;
        StartSelectBox(Screen(200, 0));
        EndSelectBox(Screen(200, 0), false); _test.LeftHeld = null;
        Check("a click selects the aimed object only", _objects.Selected.Count == 1 && _objects.Selected.Contains(c), $"selected {_objects.Selected.Count}");

        // Backspace no longer deletes
        int n0 = _objects.Objects.Count;
        HandleToolInput(new InputEventKey { Keycode = Key.Backspace, Pressed = true });
        Check("Backspace does not delete", _objects.Objects.Count == n0, $"{n0} -> {_objects.Objects.Count}");

        // E on an object: its settings dialog, for that object
        _objects.SetSelection(System.Array.Empty<PlacedObject>());
        _aimOverride = Screen(-200, 0);
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await ProcessFrames(3);
        bool eOpen = _propsDialog.Visible && _objects.Selected.Count == 1 && _objects.Selected.Contains(a);
        bool hasFields = _props.FindChildren("*", "SpinBox", true, false).Count >= 6;
        _propsDialog.Hide(); await ProcessFrames(3);
        Check("E on an object opens its settings dialog", eOpen && hasFields, $"open {eOpen}, fields {hasFields}");
        _aimOverride = Screen(0, 900);   // nothing there
        _objects.SetSelection(System.Array.Empty<PlacedObject>());
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await ProcessFrames(3);
        Check("E aimed at nothing opens nothing", !_propsDialog.Visible, "");

        // a locked object: E still opens it, read only; Unlock enables the fields
        b.Locked = true; _objects.Rebuild(); await ProcessFrames(3);
        _aimOverride = Screen(0, 0);
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await ProcessFrames(3);
        var spins = _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().ToList();
        bool readOnly = _propsDialog.Visible && spins.Count > 0 && spins.All(x => !x.Editable) && !_objects.Selected.Contains(b);
        var unlock = _props.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == "Unlock");
        unlock?.EmitSignal(BaseButton.SignalName.Pressed); await ProcessFrames(3);
        bool editable = !b.Locked && _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().All(x => x.Editable);
        _propsDialog.Hide();
        Check("E on a locked object: read-only settings, Unlock enables them", readOnly && editable, $"open/readonly {readOnly}, unlock button {unlock != null}, after {editable}");

        // a hidden object (no colliders): E still finds it; Unhide shows it again
        c.Hidden = true; _objects.Rebuild(); await ProcessFrames(3);
        _aimOverride = Screen(200, 0);
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await ProcessFrames(3);
        bool hOpen = _propsDialog.Visible && _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().All(x => !x.Editable);
        var unhide = _props.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == "Unhide");
        unhide?.EmitSignal(BaseButton.SignalName.Pressed); await ProcessFrames(3);
        _propsDialog.Hide();
        Check("E on a hidden object: read-only settings, Unhide shows it", hOpen && unhide != null && !c.Hidden, $"open {hOpen}, unhide {unhide != null}, hidden {c.Hidden}");


        // round 2 (findings 1 and 8): the key list starts closed; F1 opens the tool's keys, then all keys, then closes.
        // F2: the expert view (folder, dirt numbers, the position bubble, box markers)
        int Rows() => _keymap.GetChild(0).GetChildren().Count(c => c is HBoxContainer);
        var shots = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("DSME_SHOTS") ?? OS.GetUserDataDir(), "controls");
        ShotsInto(shots);

        {   // Tab: the material picker only with the building pieces, every hand tool in one group, each prefab in a group that exists
            OpenMenu(); await ProcessFrames(3);
            var picker = _menu.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().First();
            var wrong = Prefabs.Groups.Where(gr => { _menu.ShowGroup(gr); return picker.IsVisibleInTree() != (gr == Prefabs.PaintGroup); }).ToList();
            Check("Tab: the material picker shows only in Build", wrong.Count == 0, string.Join(", ", wrong));
            var tools = new[] { "bucket", "wrench", "rake", "shovel", "sandbag", "squeegee", "water_vacuum", "inflatable_barrier" };
            Check("Tab: all hand tools in one group", tools.All(t => Prefabs.Get(t)?.Group == "Hand tools"), string.Join(" ", tools.Where(t => Prefabs.Get(t)?.Group != "Hand tools")));
            var stray = Prefabs.Menu(true).Where(p => !Prefabs.Groups.Contains(p.Group) && p.Kind != PrefabKind.Pak).ToList();
            Check("Tab: every prefab is in a group of the menu", stray.Count == 0, string.Join(" ", stray.Select(p => p.Id + ":" + p.Group)));
            var paint = Prefabs.Menu(true).Where(p => p.Kind == PrefabKind.Mesh && p.Group != Prefabs.PaintGroup).ToList();
            Check("Tab: everything that takes a material is in Build", paint.Count == 0, string.Join(" ", paint.Select(p => p.Id)));
            CloseMenu(); await ProcessFrames(3);
        }

        {   // B4: the tutorial (replaces the tour): steps tick themselves off, the mouse check, Enter skips, the hidden keys
            bool seen = Settings.TourSeen;
            var pos = _camera.GlobalPosition; float yaw = _camera.Rotation.Y;
            _camera.Set(pos, yaw, 0); StartOnboarding(0); await ProcessFrames(3);
            bool shown = _onbCard.Visible && _onbStep == 0;
            await Shot("tutorial_first");
            _camera.Set(pos, yaw, -0.9f); UpdateOnboarding(); await ProcessFrames(3);
            var ask = _ui.GetChildren().OfType<ConfirmationDialog>().FirstOrDefault(x => x.Visible && x.Title == "Inverted mouse?");
            await Shot("tutorial_invert");
            ask?.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed); await ProcessFrames(3);
            Check("tutorial: first step shown, looking down when asked to look up offers inverted mouse", shown && ask != null, $"card {shown}, ask {ask != null}");
            _camera.Set(pos, yaw, 0.6f); UpdateOnboarding();
            Check("tutorial: looking up ticks the step off", _onbDoneAt >= 0, "");
            GoToStep(System.Array.FindIndex(_onbSteps, x => x.Title.StartsWith("Build a basin"))); int walls = 0;
            for (int i = 0; i < 4; i++) { var w = Put(2000 + i * 300); w.PrefabId = "wall"; w.Size = w.Prefab.Size; walls++; }
            _objects.Rebuild(); UpdateOnboarding(); await ProcessFrames(3); bool row = _onbDoneAt >= 0;
            foreach (var w in _objects.Objects.Where(o => o.PrefabId == "wall").TakeLast(2)) w.Yaw += 90;
            _objects.Rebuild(); UpdateOnboarding(); await ProcessFrames(3); await Shot("tutorial_walls");
            Check("tutorial: four walls tick the basin step, a row of four does not", !row && _onbDoneAt >= 0 && _onbSteps[_onbStep].Title.StartsWith("Build a basin"), $"step {_onbStep}, done {_onbDoneAt >= 0}");
            int StepOf(string title) => System.Array.FindIndex(_onbSteps, x => x.Title.StartsWith(title));
            GoToStep(StepOf("Ctrl+Z")); UndoRedo(false); UpdateOnboarding();
            bool undo = _onbDoneAt >= 0;
            GoToStep(StepOf("V:")); ToolKey(new InputEventKey { Keycode = Key.V, Pressed = true }); UpdateOnboarding();
            Check("tutorial: Ctrl+Z and V are noticed", undo && _onbDoneAt >= 0, $"undo {undo}, V {_onbDoneAt >= 0}");
            Hold(Prefabs.Get("wall")); GoToStep(StepOf("Alt:")); _camera.Set(WorldCoords.FromUnreal(-600, -600, g + 250), Mathf.DegToRad(45), -0.5f); await ProcessFrames(3); _aimOverride = GetViewport().GetVisibleRect().Size / 2; _test.FreeHeld = true; UpdateGhost(); UpdateOnboarding(); bool free = _onbDoneAt >= 0; _test.FreeHeld = null;
            SetTool(Tool.Select); GoToStep(StepOf("Many")); bool before = _onbDoneAt >= 0; Put(2000); Put(2300); _objects.SetSelection(_objects.Objects.TakeLast(2).ToList()); UpdateOnboarding(); bool many = _onbDoneAt >= 0;
            {   // undo of the level's only water: it is drawn once more (it stayed on screen); the water step's own words
                Remember(); _water.Bodies.Add(_water.MakeBody(new Vector2I(400, 400), new Vector2I(420, 420), 100)); ObjectsChanged(); await ProcessFrames(3); UndoRedo(false);
                Check("undo of the only water redraws it", _water.Bodies.Count == 0 && _waterStale, $"{_water.Bodies.Count} water, redraw {_waterStale}"); await ProcessFrames(3);
            }
            Check("tutorial: the goal comes after the clicks on walls (its box covers them)", StepOf("Middle") < StepOf("What a level") && StepOf("Many") < StepOf("What a level") && StepOf("Walk") < StepOf("What a level"), "");
            SetTool(Tool.Dirt); GoToStep(StepOf("The wheel")); OnWheel(1); ToolKey(new InputEventKey { Keycode = Key.R, Pressed = true }); UpdateOnboarding(); bool wheel = _onbDoneAt >= 0; SetTool(Tool.Select);
            Check("tutorial: Alt while placing, many selected and the wheel's modes are noticed", free && !before && many && wheel, $"alt {free}, many {many}, wheel {wheel}, aimed at something {_ghost != null}");
            {   // the hidden helpers (playtest 6): each is noticed when it is really used
                void Press(Key k, bool alt = false) => HandleToolInput(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, AltPressed = alt });
                bool Done(string step, System.Action use) { GoToStep(StepOf(step)); UpdateOnboarding(); if (_onbDoneAt >= 0) return false; use(); UpdateOnboarding(); return _onbDoneAt >= 0; }
                var missed = new List<string>();
                void Step(string step, System.Action use) { if (!Done(step, use)) missed.Add(step); }
                Hold(Prefabs.Get("ramp")); Step("+ and -", () => ToolKey(new InputEventKey { Keycode = Key.Plus, Pressed = true })); SetTool(Tool.Select);
                Step("F1", () => { Press(Key.F1); Press(Key.F1); Press(Key.F1); });
                Step("Up on the side", () => { var b = Put(2900); b.PrefabId = "block"; b.Size = b.Prefab.Size; b.Position += new Vector3(0, 0, 150); _objects.Rebuild(); });
                Step("Hide", () => { _objects.Objects[^1].Hidden = true; _objects.Rebuild(); Press(Key.H, alt: true); });
                Step("B:", () => { _dirt.Add(new DirtAreas.Area(300, 300, 310, 310, 100)); SelectDirt(_dirt.Areas[^1]); Press(Key.B); });
                _objects.SetSelection(System.Array.Empty<PlacedObject>()); _dirt.RemoveArea(_dirt.Areas.Count - 1);
                Check("tutorial: tilting, F1, a block up a wall, hiding and the level top are noticed", missed.Count == 0, "not noticed: " + string.Join(", ", missed));
                var chapters = _onbSteps.Select(x => x.Chapter).Distinct().ToList(); var seenAt = new List<string>();
                GoToStep(0); for (int i = 0; i < chapters.Count; i++) { seenAt.Add(_onbSteps[_onbStep].Chapter); if (i < chapters.Count - 1) Press(Key.Pagedown); }
                Press(Key.Pageup); bool back = _onbSteps[_onbStep].Chapter == chapters[^2];
                Check("tutorial: Page Down goes through its chapters, Page Up back", chapters.Count == 6 && chapters.All(c => !string.IsNullOrEmpty(c)) && seenAt.SequenceEqual(chapters) && back, string.Join(" > ", seenAt) + $", back {back}");
            }
            Check("tutorial: every group it names is in Tab", new[] { "Start & goal", "Build", "Hand tools" }.All(Prefabs.Groups.Contains) && !_onbSteps.Any(x => x.Body.Contains("Gameplay")), "");
            foreach (var (t, f) in new[] { ("Build a basin", "walls_text"), ("Many", "many"), ("Your own", "hotbar") }) { GoToStep(StepOf(t)); await ProcessFrames(3); await Shot("tutorial_" + f); }
            int keysStep = StepOf("More keys"); GoToStep(keysStep); await ProcessFrames(3); await Shot("tutorial_keys");
            HandleToolInput(new InputEventKey { Keycode = Key.Enter, Pressed = true });
            Check("tutorial: Enter goes on to the next step", _onbStep == keysStep + 1, $"{_onbStep}");
            GoToStep(_onbSteps.Length - 1); HandleToolInput(new InputEventKey { Keycode = Key.Enter, Pressed = true });
            Check("tutorial: Enter on the last step ends it", !OnboardingActive && !_onbCard.Visible, "");
            _objects.Objects.RemoveAll(o => o.Position.X >= 2000); _objects.Rebuild();
            _camera.Set(pos, yaw, 0); Settings.TourSeen = seen;
        }
        _camera.Set(WorldCoords.FromUnreal(-600, -600, g + 250), Mathf.DegToRad(45), -0.3f);
        await ProcessFrames(3);
        Check("keys: closed by default (one line)", _keymapHidden && Rows() == 0, $"rows {Rows()}");
        await Shot("hud_default");
        void F(Key k) => HandleToolInput(new InputEventKey { Keycode = k, Pressed = true });
        F(Key.F1); await ProcessFrames(3); int toolRows = Rows(); await Shot("hud_f1");
        F(Key.F1); await ProcessFrames(3); int allRows = Rows();
        F(Key.F1); await ProcessFrames(3); int closedRows = Rows();
        Check("keys: F1 opens the tool's keys, then all, then closes", toolRows > 0 && allRows > toolRows && closedRows == 0, $"{toolRows} / {allRows} / {closedRows}");
        Check("HUD: expert parts hidden by default", !_folderLabel.Visible && !_dirtLabel.Visible && !_posBubble.Visible && !ObjectLayer.BoxMarkers);
        Check("HUD: tool description is a hover hint", !_toolHint.Visible && _toolLabel.TooltipText == _toolHint.Text && _toolHint.Text != "", _toolLabel.TooltipText);
        F(Key.F2); await ProcessFrames(3); await Shot("hud_f2_expert");
        Check("F2: expert view shows folder, dirt, position, box markers", _folderLabel.Visible && _dirtLabel.Visible && _posBubble.Visible && ObjectLayer.BoxMarkers);
        F(Key.F2); await ProcessFrames(3);
        Check("F2 again: back to the slim HUD", !_folderLabel.Visible && !_posBubble.Visible && !ObjectLayer.BoxMarkers);

        // B1: key chips under the crosshair, the tool's main keys and Q, changing with the tool
        SetTool(Tool.Select); await ProcessFrames(3);
        var selChips = _crosshair.Chips;
        Hold(Prefabs.Get("block")); await ProcessFrames(3);
        var placeChips = _crosshair.Chips;
        Check("chips: the tool's keys and Q", selChips.Length is >= 2 and <= 5 && selChips[^1].Key == "Hold Q" && selChips[0] == ("LMB", "select"),
              string.Join(" ", selChips.Select(c => $"[{c.Key}] {c.What}")));
        Check("chips: change with the tool", placeChips.Any(c => c.Key == "Wheel" && c.What == "turn") && placeChips[0].What.StartsWith("place"),
              string.Join(" ", placeChips.Select(c => $"[{c.Key}] {c.What}")));
        _camera.Set(WorldCoords.FromUnreal(-600, -600, g + 250), Mathf.DegToRad(45), -0.3f); await ProcessFrames(3); await Shot("chips_place");
        {   // PO: a corner (bottom left by default; top left under the info panel, top right under the key column), beside
            // the crosshair, or off; bottom corners clear of the hotbar
            Check("key hints: bottom left by default", new AppSettings().KeyHints == AppSettings.KeyHintsBottomLeft);
            var vs = GetViewport().GetVisibleRect().Size; var hb = _hotbar.GetGlobalRect();
            var tl = _topLeft.GetGlobalRect(); var tr = _rightCol.GetGlobalRect();
            foreach (var (where, name) in new[] { (AppSettings.KeyHintsBottomLeft, "bottom left"), (AppSettings.KeyHintsBottomRight, "bottom right"),
                                                  (AppSettings.KeyHintsTopLeft, "top left"), (AppSettings.KeyHintsTopRight, "top right") })
            {
                Settings.KeyHints = where; await ProcessFrames(3); await Drawn();
                var cr = _crosshair.ChipsRect;
                bool leftSide = cr.Position.X < 40, rightSide = vs.X - cr.End.X < 40;
                bool ok = cr.HasArea() && !cr.Intersects(hb) && where switch
                {
                    AppSettings.KeyHintsBottomLeft => leftSide && (vs.Y - cr.End.Y < 40 || Mathf.Abs(hb.Position.Y - cr.End.Y) < 20),   // over the hotbar where the view is too narrow for both
                    AppSettings.KeyHintsBottomRight => rightSide && (vs.Y - cr.End.Y < 40 || Mathf.Abs(hb.Position.Y - cr.End.Y) < 20),
                    AppSettings.KeyHintsTopLeft => leftSide && cr.Position.Y >= tl.End.Y && cr.Position.Y < tl.End.Y + 30,
                    _ => rightSide && cr.Position.Y >= tr.End.Y && cr.Position.Y < tr.End.Y + 30,
                };
                Check($"key hints: {name}", ok, $"chips {cr}, view {vs}, hotbar {hb}, info panel {tl}, key column {tr}");
                if (where == AppSettings.KeyHintsBottomLeft) await Shot("key_hints_bottom_left");
                if (where == AppSettings.KeyHintsTopLeft) await Shot("key_hints_top_left");
            }
            {
                var hh = _crosshair.HotbarHintRect;
                Check("hotbar: Ctrl + scroll shown just above it (PO)", hh.HasArea() && hh.End.Y <= hb.Position.Y && hh.End.Y > hb.Position.Y - 20 && hh.End.X <= hb.End.X + 1, $"{hh} over {hb}");
            }
            Settings.KeyHints = AppSettings.KeyHintsOff; await ProcessFrames(3); await Drawn();
            Check("key hints: Off hides them", _crosshair.Chips.Length == 0 && !_crosshair.ChipsRect.HasArea(), $"{_crosshair.Chips.Length} {_crosshair.ChipsRect}");
            Settings.KeyHints = AppSettings.KeyHintsBottomLeft;
            SetTool(Tool.Move); await ProcessFrames(3);
            Check("key hints: Move says X / Y / Z with the wheel", _crosshair.Chips.Any(c => c.Key == "X / Y / Z + Wheel"), string.Join(" | ", _crosshair.Chips.Select(c => c.Key)));
        }
        SetTool(Tool.Select);
        Settings.KeyHints = AppSettings.KeyHintsBeside;   // the checks below: beside the crosshair, tags keep out of it

        // finding 3: object dots only near the cursor, the nearest with a name tag to their right
        SetTool(Tool.Select); _objects.SetSelection(System.Array.Empty<PlacedObject>());
        _camera.Set(WorldCoords.FromUnreal(100, 0, g + 1000), 0, -1.5f); await ProcessFrames(3);
        _aimOverride = Screen(100, 0); _objects.SetHover(null); _midKey = default; UpdateMidpoints();   // between two blocks
        var near = _midTags.Names;
        Check("dots: no name tags unless an object is aimed at (PO: clutter)", near.Length == 0, string.Join(", ", near));
        _aimOverride = GetViewport().GetVisibleRect().Size - new Vector2(5, 5); _objects.SetHover(null); _midKey = default; UpdateMidpoints();   // hovered / selected ones always show
        Check("dots: none far from the cursor", _midTags.Count == 0, string.Join(", ", _midTags.Names));
        _aimOverride = null; _objects.SetHover(null); _midKey = default; await ProcessFrames(3); await Shot("dots_near_cursor");
        {   // PO: the chips right of the crosshair, above the tool hint, and the name tags never on top of them
            _midTags.QueueRedraw(); await ProcessFrames(3);
            var cr = _crosshair.ChipsRect; var cc = _crosshair.GlobalPosition + _crosshair.Size / 2;
            bool clear = _midTags.Drawn.All(t => !t.Intersects(cr));
            Check("chips: right of the crosshair, no name tag on them", cr.HasArea() && cr.Position.X > cc.X + 20 && clear,
                  $"chips {cr}, centre {cc}, tags {string.Join(" ", _midTags.Drawn)}");
        }
        {   // the aimed object's info card: up and right, a line to its dot; its own name tag goes; nothing overlaps
            var blk = _objects.Objects.Where(o => o.PrefabId == "block" && !_camera.IsPositionBehind(G(o.Position))).OrderBy(o => _camera.UnprojectPosition(G(o.Position)).DistanceTo(GetViewport().GetVisibleRect().Size / 2)).FirstOrDefault();
            if (blk != null)
            {
                var bc = G(blk.Position + blk.TurnedOffset());
                _camera.LookTowards(bc); await ProcessFrames(3);
                _aimOverride = null; _midKey = default; await ProcessFrames(4);
                var cr = _crosshair.ChipsRect;
                bool clear = _midTags.Drawn.All(t => !t.Intersects(cr));
                var cc = _crosshair.GlobalPosition + _crosshair.Size / 2;
                Check("aimed tag: only the aimed block's, clear of the key list; the list starts level with the crosshair",
                      _midTags.Names.SequenceEqual(new[] { blk.Prefab.Name }) && clear && Mathf.Abs(cr.Position.Y + 4 + 14 - cc.Y) < 2,
                      $"tags {string.Join(", ", _midTags.Names)}, chips {cr}, centre {cc}, drawn {string.Join(" ", _midTags.Drawn)}");
                await Shot("info_card");
            }
        }
        Settings.KeyHints = AppSettings.KeyHintsBottomLeft;
        {   // X / Y / Z: the same meaning in Move, Rotate and Scale. Move: + wheel nudges; held while dragging, Z is up / down
            var blk = _objects.Objects.FirstOrDefault(o => o.PrefabId == "block" && !_camera.IsPositionBehind(G(o.Position)));
            if (blk != null)
            {
                void Axis(Key k, bool down) { Input.ParseInputEvent(new InputEventKey { Keycode = k, KeyLabel = k, PhysicalKeycode = k, Pressed = down }); Input.FlushBufferedEvents(); }
                {   // PO: "select does only work half the time": a click whose view turned a hair (mouse jitter, flying on)
                    // became a tiny box select of nothing. From far away, as in a real level.
                    SetTool(Tool.Select); _objects.SetSelection(System.Array.Empty<PlacedObject>());
                    var bp = G(blk.Position + blk.TurnedOffset());
                    _camera.GlobalPosition = bp + new Vector3(18, 9, 18); _camera.LookTowards(bp);
                    _aimOverride = GetViewport().GetVisibleRect().Size / 2; await ProcessFrames(3);
                    void Press(bool down) => HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = _aimOverride.Value });
                    int hits = 0; var misses = new List<string>();
                    foreach (var turn in new[] { 0f, 0.3f, 0.6f, -0.8f })
                    {
                        _objects.SetSelection(System.Array.Empty<PlacedObject>()); _camera.LookTowards(bp); await ProcessFrames(3);
                        _test.LeftHeld = true; Press(true);
                        _camera.RotateY(Mathf.DegToRad(turn)); await ProcessFrames(2);
                        _test.LeftHeld = false; Press(false); await ProcessFrames(3);
                        if (_objects.Selected.Contains(blk)) hits++; else misses.Add($"{turn}°: {string.Join(",", _objects.Selected.Select(o => o.PrefabId))}");
                    }
                    _test.LeftHeld = null;
                    Check("Select: a click selects even when the view turned a hair", hits == 4, string.Join(" | ", misses));
                    _objects.SetSelection(System.Array.Empty<PlacedObject>());
                }
                {   // PO: "select area does only work half the time". Blocks on the ground and one up on a 3 m wall; the sweep
                    // starts on a block's top and ends on the ground: every block inside the swept rectangle is taken.
                    SetTool(Tool.Select); _objects.SetSelection(System.Array.Empty<PlacedObject>());
                    double gg = _dirt.SurfaceUu(0, 0);
                    PlacedObject PutBlock(float x, float y, float lift = 0)
                    {
                        var o = PlacedObject.Create(Prefabs.Get("block"), Vector3.Zero);
                        o.Position = new Vector3(x, y, (float)gg + o.HalfHeightUu() + lift); _objects.Objects.Add(o); return o;
                    }
                    var row = new[] { PutBlock(3000, 0), PutBlock(3200, 0), PutBlock(3400, 0), PutBlock(3200, 200, 300) };
                    var outside = PutBlock(3800, 0);
                    // PO: everything that touches the box. A long wall poking in (its middle well outside); a wall turned 45°
                    // past the far corner: its bounds overlap the box, the wall itself does not
                    var poke = PutBlock(3200, -200); poke.Size = new Vector3(60, 400, 100);   // from y -400 to 0: 30 cm into the box (it starts at -30)
                    var turned = PutBlock(3560, 390); turned.Size = new Vector3(400, 20, 100); turned.Yaw = -45;   // along (1, -1): 85 cm past the corner (3500, 330)
                    if (turned.UnrealAxes().Item1.Y > 0) turned.Yaw = 45;
                    _objects.Rebuild();
                    _objects.Rebuild();
                    _camera.Set(WorldCoords.FromUnreal(3200, 100, gg + 1800), 0, -1.5f); await ProcessFrames(3);
                    var b0 = row[0];
                    var sa = _camera.UnprojectPosition(G(new Vector3(b0.Position.X - 30, b0.Position.Y - 30, b0.Position.Z + b0.Size.Z / 2)));   // on the first block's top
                    var sb = _camera.UnprojectPosition(G(new Vector3(3500, 330, (float)gg)));   // the ground past the last one
                    _aimOverride = sa; await ProcessFrames(3);
                    var startHit = GroundAt(sa);
                    _test.LeftHeld = true; StartSelectBox(sa);
                    _aimOverride = sb; await ProcessFrames(3);
                    var lit = _objects.Preview.ToList();
                    Check("Select box: what it would take is lit while sweeping (PO)", row.All(lit.Contains) && row.All(_objects.Glows) && !lit.Contains(outside),
                          $"lit {lit.Count}");
                    _test.LeftHeld = false; EndSelectBox(sb, false); _test.LeftHeld = null; _aimOverride = null;
                    var got = _objects.Selected.ToList();
                    Check("Select box: the live light is gone after letting go", _objects.Preview.Count == 0, $"{_objects.Preview.Count}");
                    Check("Select box: everything touching it (a block up on a wall, a wall poking in), nothing that only comes close",
                          row.All(got.Contains) && got.Contains(poke) && !got.Contains(outside) && !got.Contains(turned),
                          $"start hit {startHit}, got {got.Count}: {string.Join(" ", got.Select(o => o.Position))}");
                    {   // outline probe shots: a selected wall beside another (flush), seen straight and at a steep angle
                        var w1 = PutBlock(3200, 1500); w1.Size = new Vector3(400, 20, 300); w1.Position = w1.Position with { Z = (float)gg + 150 };
                        var w2 = PutBlock(3600, 1500); w2.Size = new Vector3(400, 20, 300); w2.Position = w2.Position with { Z = (float)gg + 150 };
                        var fl = PutBlock(3400, 1800); fl.Size = new Vector3(800, 400, 20); fl.Position = fl.Position with { Z = (float)gg + 10 };
                        _objects.Rebuild(); _objects.SetSelection(new[] { w1, fl }); await ProcessFrames(3);
                        _camera.GlobalPosition = G(new Vector3(3400, 1000, (float)gg + 250)); _camera.LookTowards(G(new Vector3(3400, 1500, (float)gg + 150))); await ProcessFrames(3); await Shot("outline_front");
                        _camera.GlobalPosition = G(new Vector3(2600, 1450, (float)gg + 200)); _camera.LookTowards(G(new Vector3(3400, 1550, (float)gg + 120))); await ProcessFrames(3); await Shot("outline_steep");
                        _camera.GlobalPosition = G(new Vector3(3400, 2600, (float)gg + 700)); _camera.LookTowards(G(new Vector3(3400, 1600, (float)gg))); await ProcessFrames(3); await Shot("outline_above");
                        // both walls selected (PO: gaps where they meet, uneven lines), from above like the PO's view
                        _objects.SetSelection(new[] { w1, w2 }); await ProcessFrames(3);
                        _camera.GlobalPosition = G(new Vector3(3400, 900, (float)gg + 900)); _camera.LookTowards(G(new Vector3(3400, 1500, (float)gg + 150))); await ProcessFrames(3); await Shot("outline_multi");
                        _camera.GlobalPosition = G(new Vector3(3400, 1250, (float)gg + 420)); _camera.LookTowards(G(new Vector3(3400, 1500, (float)gg + 300))); await ProcessFrames(3); await Shot("outline_multi_close");
                        foreach (var o in new[] { w1, w2, fl }) _objects.Objects.Remove(o);
                    }
                    foreach (var o in row.Append(outside).Append(poke).Append(turned)) _objects.Objects.Remove(o);
                    _objects.SetSelection(System.Array.Empty<PlacedObject>()); _objects.Rebuild(); await ProcessFrames(3);
                }
                SetTool(Tool.Move); _objects.SetSelection(System.Array.Empty<PlacedObject>());
                _camera.GlobalPosition = G(blk.Position + blk.TurnedOffset()) + new Vector3(4, 3, 4);   // near it (earlier shots leave the camera anywhere)
                _camera.LookTowards(G(blk.Position + blk.TurnedOffset())); _aimOverride = GetViewport().GetVisibleRect().Size / 2; await ProcessFrames(3);
                await Shot("key_hints_move");
                SetTool(Tool.Scale); await ProcessFrames(3); await Shot("key_hints_scale");
                SetTool(Tool.Move); _objects.SetSelection(new[] { blk }); await ProcessFrames(3);
                var p0 = blk.Position; float step = _snap ? WaterGrid : 10;
                Axis(Key.X, true); bool used = WheelUsedByTool(); OnWheel(1); Axis(Key.X, false);
                Check("X + wheel in Move: one step along X", used && Mathf.Abs(blk.Position.X - p0.X - step) < 0.01f && blk.Position.Y == p0.Y && blk.Position.Z == p0.Z,
                      $"used {used}, {p0} -> {blk.Position}");
                // the gizmo: over a handle the key list hides (PO)
                UpdateGizmo(); int hi = _handles.FindIndex(h => h.Axis == 0);
                if (hi >= 0) { _aimOverride = _handles[hi].Screen[1]; await ProcessFrames(3); }
                Check("key hints: on a gizmo handle they stay and say what it does (PO)", hi >= 0 && _hotHandle >= 0 && _crosshair.Chips.Length >= 2
                      && _crosshair.Chips[0] == ("Hold LMB", $"move along {"XYZ"[_handles[_hotHandle].Axis]}") && _crosshair.Chips.Any(c => c.Key == "X / Y / Z + Wheel"),
                      $"handle {hi}, hot {_hotHandle}: {string.Join(" | ", _crosshair.Chips.Select(c => $"{c.Key}: {c.What}"))}");
                await Shot("key_hints_on_handle");
                _aimOverride = null; await ProcessFrames(3);
                // Z held while dragging: up / down only (it froze the object before)
                var bc = G(blk.Position + blk.TurnedOffset()); _camera.LookTowards(bc); await ProcessFrames(3);
                var at = GetViewport().GetVisibleRect().Size / 2; _aimOverride = at;
                StartMove(at); var m0 = blk.Position;
                Axis(Key.Z, true); UpdateMove();
                _camera.Rotation = _camera.Rotation with { X = _camera.Rotation.X + 0.15f }; await ProcessFrames(3); UpdateMove();
                var m1 = blk.Position;
                Axis(Key.Z, false); EndMove(); _aimOverride = null;
                Check("Z held while dragging: up / down only", _moving == false && Mathf.Abs(m1.X - m0.X) < 0.01f && Mathf.Abs(m1.Y - m0.Y) < 0.01f && m1.Z > m0.Z + 5,
                      $"{m0} -> {m1}");
                _objects.SetSelection(System.Array.Empty<PlacedObject>()); SetTool(Tool.Select);
            }
            else Check("X / Y / Z checks: a block in view", false);
        }
        {   // PO: in Move the gizmo goes to the object looked at (no click), stays while aiming at its own arrows, and goes
            // with the object when it is held and dragged
            double gz = _dirt.SurfaceUu(0, 0);
            PlacedObject Box(float x, float y) { var o = PlacedObject.Create(Prefabs.Get("block"), Vector3.Zero); o.Position = new Vector3(x, y, (float)gz + o.HalfHeightUu()); _objects.Objects.Add(o); return o; }
            var ga = Box(-3000, 3000); var gb = Box(-3000, 4200);
            _objects.Rebuild(); SetTool(Tool.Move); _objects.SetSelection(System.Array.Empty<PlacedObject>()); await ProcessFrames(3);
            _camera.GlobalPosition = G(new Vector3(-3900, 3600, (float)gz + 500)); _aimOverride = null;
            _camera.LookTowards(G(ga.Position)); await ProcessFrames(3);
            Check("Move: with nothing selected, looking at an object puts the gizmo on it", _objects.Selected.SequenceEqual(new[] { ga }), "");
            UpdateGizmo(); var tip = _handles.Count > 0 ? _handles[0].Screen[^1] : Vector2.Zero;
            _camera.LookTowards(G(gb.Position)); await ProcessFrames(3);
            Check("Move: looking at another object puts the gizmo on it", _objects.Selected.SequenceEqual(new[] { gb }), string.Join(",", _objects.Selected.Select(o => o.Position)));
            // aiming near its own arrow tip (another object right behind it would not take the gizmo)
            UpdateGizmo(); int h0 = _handles.FindIndex(h => h.Axis == 0);
            if (h0 >= 0) { _aimOverride = _handles[h0].Screen[^1] + new Vector2(25, 0); await ProcessFrames(3); }
            Check("Move: near its own arrows the gizmo stays", h0 >= 0 && _objects.Selected.SequenceEqual(new[] { gb }), $"handle {h0}");
            _aimOverride = null; _camera.LookTowards(G(gb.Position)); await ProcessFrames(2);
            var at = GetViewport().GetVisibleRect().Size / 2; _aimOverride = at;
            AnchorGizmo(at); var c0 = GizmoCentre(); var p0 = gb.Position;
            StartMove(at); _camera.RotateY(Mathf.DegToRad(8)); await ProcessFrames(2); UpdateMove();
            var moved = gb.Position - p0; var cMid = GizmoCentre();
            EndMove(); var cEnd = GizmoCentre(); _aimOverride = null;
            Check("Move: a held drag takes the gizmo along", moved.Length() > 20 && (cMid - c0 - moved).Length() < 1 && (cEnd - c0 - moved).Length() < 1,
                  $"object moved {moved}, gizmo {c0} -> {cMid} -> {cEnd}");
            // PO: "make selection hold when switching tools": selected in Select, Q > Move: still selected, and looking
            // at another object does not take it away (a selection made on purpose holds)
            SetTool(Tool.Select); _objects.SetSelection(System.Array.Empty<PlacedObject>());
            _camera.LookTowards(G(ga.Position)); await ProcessFrames(2);
            SelectAt(GetViewport().GetVisibleRect().Size / 2, false); await ProcessFrames(3);
            bool picked = _objects.Selected.SequenceEqual(new[] { ga });
            _wheel.Visible = true; _wheel.Hovered = System.Array.IndexOf(WheelTools, "Move"); CloseWheel(true); await ProcessFrames(2);
            bool kept = _tool == Tool.Move && _objects.Selected.SequenceEqual(new[] { ga });
            _camera.LookTowards(G(gb.Position)); await ProcessFrames(3);
            bool held = _objects.Selected.SequenceEqual(new[] { ga });
            _wheel.Visible = true; _wheel.Hovered = System.Array.IndexOf(WheelTools, "Rotate"); CloseWheel(true); await ProcessFrames(2);
            bool rot = _tool == Tool.Rotate && _objects.Selected.SequenceEqual(new[] { ga });
            Hold(Prefabs.Get("wall")); await ProcessFrames(3);
            bool place = _objects.Selected.SequenceEqual(new[] { ga });
            Check("selection holds when switching tools (Select -> Move -> Rotate -> placing)", picked && kept && held && rot && place,
                  $"picked {picked}, Move {kept}, looked away {held}, Rotate {rot}, placing {place}");
            // PO: "when things are selected use the tools also on all of them": a click on one of the selected objects
            // keeps the selection in Rotate / Scale, copies all of them, deletes all of them
            {
                var gc = Box(-2400, 3600); _objects.Rebuild(); await ProcessFrames(3);
                async Task ClickOn(PlacedObject o, bool hold = false)
                {
                    _camera.LookTowards(G(o.Position)); await ProcessFrames(2);
                    var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
                    _test.LeftHeld = true; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = mid }); await ProcessFrames(2);
                    if (hold) { ulong end = Time.GetTicksMsec() + CopyDelayMs + 60; while (Time.GetTicksMsec() < end) await ProcessFrames(1); }
                    _test.LeftHeld = false; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = mid }); await ProcessFrames(2);
                    _test.LeftHeld = null; if (_moving) EndMove(); _aimOverride = null;
                }
                var pair = new[] { ga, gb };
                bool Pair() => _objects.Selected.Count == 2 && _objects.Selected.Contains(ga) && _objects.Selected.Contains(gb);
                SetTool(Tool.Rotate); _objects.SetSelection(pair); await ClickOn(ga); bool rotKeeps = Pair();
                SetTool(Tool.Scale); _objects.SetSelection(pair); await ClickOn(gb); bool scaleKeeps = Pair();
                SetTool(Tool.Rotate); _objects.SetSelection(pair); await ClickOn(gc); bool otherTakes = _objects.Selected.SequenceEqual(new[] { gc });
                Check("Rotate / Scale: a click on a selected object keeps the whole selection (another object is picked alone)",
                      rotKeeps && scaleKeeps && otherTakes, $"rotate {rotKeeps}, scale {scaleKeeps}, other {otherTakes}: {_objects.Selected.Count}");
                SetTool(Tool.Duplicate); _objects.SetSelection(pair); int dupN0 = _objects.Objects.Count;
                await ClickOn(ga); bool clickOnly = _objects.Objects.Count == dupN0;   // a click copies nothing (question 17)
                await ClickOn(ga, hold: true);
                var copies = _objects.Objects.Skip(dupN0).ToList();
                Check("Duplicate: a hold on a selected object copies the whole selection, a click nothing", clickOnly && copies.Count == 2 && _objects.Selected.Count == 2
                      && copies.All(_objects.Selected.Contains) && System.Math.Min((copies[1].Position - copies[0].Position - (gb.Position - ga.Position)).Length(),
                                                                       (copies[0].Position - copies[1].Position - (gb.Position - ga.Position)).Length()) < 1,
                      $"{copies.Count} copies, selected {_objects.Selected.Count}");
                foreach (var cp in copies) _objects.Objects.Remove(cp);
                _objects.Rebuild();
                SetTool(Tool.Delete); _objects.SetSelection(pair); await ProcessFrames(3);
                _camera.LookTowards(G(ga.Position)); _aimOverride = GetViewport().GetVisibleRect().Size / 2; await ProcessFrames(3);
                var chipOn = _crosshair.Chips.FirstOrDefault().What;
                _camera.LookTowards(G(gc.Position)); await ProcessFrames(3);
                var chipOff = _crosshair.Chips.FirstOrDefault().What; _aimOverride = null;
                Check("Delete: the key hint says when the click takes the whole selection", chipOn == "delete all 2 selected" && chipOff == "delete",
                      $"on a selected one \"{chipOn}\", on another \"{chipOff}\"");
                await ClickOn(gc); bool aloneGone = !_objects.Objects.Contains(gc) && Pair() && _objects.Objects.Contains(ga);
                await ClickOn(ga); bool bothGone = !_objects.Objects.Contains(ga) && !_objects.Objects.Contains(gb) && _objects.Selected.Count == 0;
                Check("Delete: a click on a selected object deletes the whole selection (another object goes alone)", aloneGone && bothGone,
                      $"other alone {aloneGone}, both {bothGone}");
                _objects.Objects.Remove(gc);
            }
            SetTool(Tool.Select);
            _objects.Objects.Remove(ga); _objects.Objects.Remove(gb); _objects.SetSelection(System.Array.Empty<PlacedObject>()); _objects.Rebuild(); SetTool(Tool.Select); await ProcessFrames(3);
        }
        // too far from the camera: no dot even at the cursor (25 m up, looking down at the blocks)
        _camera.Set(WorldCoords.FromUnreal(100, 0, g + 2500), 0, -1.5f); await ProcessFrames(3);
        _aimOverride = Screen(100, 0); _objects.SetHover(null); _midKey = default; UpdateMidpoints();
        Check("dots: none when too far from the camera", _midTags.Count == 0, string.Join(", ", _midTags.Names));
        _aimOverride = null;
        _camera.Set(WorldCoords.FromUnreal(0, 0, g + 400), 0, -1.5f);

        // B5: the default hotbar holds what a level is built from; a hotbar saved before keeps the slots its user changed
        Check("hotbar: all defaults exist", DefaultHotbar.All(id => Prefabs.Get(id) != null), string.Join(",", DefaultHotbar.Where(id => Prefabs.Get(id) == null)));
        Check("hotbar: no once-only or decoration items", !DefaultHotbar.Intersect(new[] { "player_start", "truck_spawn", "road_closed", "pump", "point_light" }).Any());
        Hold(Prefabs.Get("standing_water")); bool water = _tool == Tool.Water; await ProcessFrames(3); await Shot("hotbar_active");
        Check("finding 4: the water strip points to Tab › Water", _waterMoreHint != null && IsInstanceValid(_waterMoreHint) && _waterMoreHint.IsVisibleInTree() && _waterMoreHint.Text.Contains("Tab"));
        Hold(Prefabs.Get("dirt")); bool dirt = _tool == Tool.Dirt;
        Check("hotbar: water and dirt slots switch to their tools", water && dirt);
        SetTool(Tool.Select);

        // finding 7: F6 is gone (it switched the gizmo mode)
        bool f0 = GizmoFollows; F(Key.F6); await ProcessFrames(3);
        Check("finding 7: F6 no longer changes the gizmo", GizmoFollows == f0 && GizmoFollows);
        // finding 5: the Esc menu wording
        var escTexts = _escMenu.FindChildren("*", "Button", true, false).Cast<Button>().Select(b => b.Text).ToArray();
        Check("finding 5: Esc menu says Play in DrainSim, Preview in the level editor, Publish",
              escTexts.Any(t => t.StartsWith("Play in DrainSim")) && escTexts.Contains("Preview in DrainSim's level editor") && escTexts.Any(t => t.StartsWith("Publish"))
              && !escTexts.Any(t => t.Contains("Test in game") || t == "Finish level"), string.Join(" | ", escTexts));
        ToggleEscMenu(true); await ProcessFrames(3); await Shot("esc_menu"); ToggleEscMenu(false);

        // round 2: the clogged drain's E menu sets MudCount (also on a drain placed before it had the setting), and the
        // export carries it into the game's mud actor
        {
            var drain = Put(600); drain.PrefabId = "clogged_drain"; drain.Size = drain.Prefab.Size; drain.Settings = new() { ["MudLift"] = 10 };   // as saved before
            _objects.Rebuild(); _objects.SetSelection(new[] { drain }); UpdateProps(); await ProcessFrames(3);
            var spin = _props.FindChildren("*", "SpinBox", true, false).Cast<SpinBox>().FirstOrDefault(sb => sb.TooltipText.StartsWith("how much mud"));
            Check("drain E menu: a mud count field", spin != null && spin.Value == 100, spin == null ? "none" : $"{spin.Value}");
            var tips = _props.FindChildren("*", "SpinBox", true, false).Cast<SpinBox>().Select(sb => sb.TooltipText).ToArray();
            Check("drain E menu: grow time, no mud lift", tips.Any(t => t.StartsWith("seconds per step")) && !tips.Any(t => t.StartsWith("cm the mud")), string.Join(" | ", tips));
            if (spin != null) spin.Value = 170;
            _aimOverride = new Vector2(-10, -10); OpenObjectSettings(); await ProcessFrames(5); await Shot("drain_e_menu"); _propsDialog.Hide(); _aimOverride = null;
            var dir = System.IO.Path.Combine(OS.GetUserDataDir(), "test_mud_export");
            new SceneExporter { Level = 0, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.Export(dir, "mud_test");
            string json = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "mud_test.json"));
            Check("drain export: MudCount 170 in the game's actor", System.Text.RegularExpressions.Regex.IsMatch(json, "\"MudCount\":\\s*170"), "");
            System.IO.Directory.Delete(dir, true);
            _objects.Objects.Remove(drain); _objects.Rebuild(); _objects.SetSelection(System.Array.Empty<PlacedObject>());
        }

        // C1: the first-start interface size from the screen
        Check("ui scale: 1080 -> 100 %, 1440 -> 133 %, 2160 -> 200 %, 4320 -> 300 %",
              AppSettings.DetectUiScale(1080, 1) == 1f && AppSettings.DetectUiScale(1440, 1) == 1.33f && AppSettings.DetectUiScale(2160, 1) == 2f && AppSettings.DetectUiScale(4320, 1) == 3f);
        Check("ui scale: the desktop's own scale wins when larger (1080 at 150 %)", AppSettings.DetectUiScale(1080, 1.5f) == 1.5f);
        Check("ui scale: small screens stay at 100 %", AppSettings.DetectUiScale(768, 1) == 1f);
        // only sizes that fit the window are offered; a larger saved one stays saved behind the last entry
        var (small, smallAt) = Ui.SetupScreen.SizeChoices(1.14f, 1.33f, 1.33f); var (mid100, mid100At) = Ui.SetupScreen.SizeChoices(1.14f, 1f, 1f); var (big, bigAt) = Ui.SetupScreen.SizeChoices(3.2f, 1.33f, 1.33f);
        Check("ui scale: the list has only sizes that fit", string.Join(" | ", small.Select(s => s.Text)) == "75% | 90% | 100% | 114%  (largest for this window)" && smallAt == 3 && small[3].Value == 1.33f
              && mid100[mid100At].Text == "100%  (recommended)" && mid100[^1].Value == 1.15f && big.Count == AppSettings.UiScales.Length && big[bigAt].Text == "133%  (recommended)" && Ui.SetupScreen.SizeChoices(1.367f, 1f, 1f).Sizes[^1].Text == "133%  (largest for this window)", string.Join(" | ", small.Select(s => s.Text)));

        GD.Print(_fails == 0 ? "CONTROLS ALL PASS" : $"CONTROLS {_fails} FAILED");
        GetTree().Quit(_fails == 0 ? 0 : 1);
    }
}
