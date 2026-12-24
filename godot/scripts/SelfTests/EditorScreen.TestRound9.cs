using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round9 dir`: the decisions of UX round 5: B with the dirt tool, the tutorial's list, keys of one's own, rows
/// that follow the ground.</summary>
public partial class EditorScreen
{
    async void TestRound9AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
        void Send(InputEvent e) { Input.ParseInputEvent(e); Input.FlushBufferedEvents(); }
        void Raw(Key k, bool down, bool ctrl = false, bool shift = false) => Send(new InputEventKey { Keycode = k, PhysicalKeycode = k, KeyLabel = k, Pressed = down, CtrlPressed = ctrl, ShiftPressed = shift });
        async Task Tap(Key k, bool ctrl = false) { Raw(k, true, ctrl); await Frames(2); Raw(k, false, ctrl); await Frames(1); }
        void Btn(MouseButton b, bool down) => Send(new InputEventMouseButton { ButtonIndex = b, Pressed = down, Position = new(-50, -50), GlobalPosition = new(-50, -50) });
        try
        {
            await Frames(5);
            _focusLost = false; _snap = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);

            // ---- B with a dirt tool in hand: the area aimed at, without a selection
            SetTool(Tool.Dirt); _dirt.Add(MakeDirt(new Vector2I(-10, -10), new Vector2I(10, 10))); _dirt.Rebuild(); await Frames();
            Look(new(0, -900, g0 + 700), new(0, 0, g0 + 50)); await Frames();
            bool was = _dirt.Areas[0].Flat; await Tap(Key.B); bool flat = _dirt.Areas[0].Flat;
            await Tap(Key.B);
            Check("B: level top with the dirt tool in hand, again: back", !was && flat && !_dirt.Areas[0].Flat && _tool == Tool.Dirt, $"{was} {flat} {_dirt.Areas[0].Flat}, {_tool}");
            Look(new(0, -900, g0 + 700), new(0, -6000, g0 + 5000)); _objects.SetSelection(Array.Empty<PlacedObject>()); await Frames(); await Tap(Key.B);
            Check("B on nothing says what it needs", _status.Text.StartsWith("B makes"), _status.Text);
            _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); SetTool(Tool.Select); await Frames();

            // ---- F: the list without a running tutorial, and a start in the middle
            TutorialFromMenu(); await Frames();
            var list = _ui.GetChildren().OfType<ConfirmationDialog>().LastOrDefault(d => d.Visible && d.Title == "Tutorial");
            Check("Esc > Tutorial: the list of steps, also when it does not run", list?.OkButtonText == "Start at this step" && !OnboardingActive);
            await Shot("steps"); list?.QueueFree(); await Frames();

            // ---- I: a row of hedges down a step, a row of walls stays level
            _objects.Objects.Clear();
            var step = PlacedObject.Create(Prefabs.Get("floor") ?? Prefabs.Get("wall"), Vector3.Zero); step.Size = new(2000, 2000, 100); step.Position = new(-1000, 0, g0 + 50); _objects.Objects.Add(step); _objects.Rebuild(); await Frames();
            var model = Prefabs.Get("hedge");
            List<PlacedObject> Row(Prefab p)
            {
                Hold(p); var o = _template.Clone(); o.Yaw = 0; o.Position = new(-300, 0, 0); var low = o.Position + o.TurnedOffset() - new Vector3(0, 0, o.HalfHeightUu());
                o.Position += new Vector3(0, 0, g0 + 100 - low.Z);
                Look(new(200, -1500, g0 + 700), new(-300, 0, g0 + 110)); _aimOverride = Screen(o.Position); _test.ZoopNow = true; _test.LeftHeld = true;
                _zoopStart = o; _zoopRow = new() { o }; _zoopAxis = -1; _zoopCount = 0; _zoopStartMs = 0;
                _aimOverride = Screen(o.Position + new Vector3(900, 0, 0)); UpdateZoop();
                var row = _zoopRow?.ToList() ?? new(); _zoopStart = null; _zoopRow = null; _test.LeftHeld = null; _test.ZoopNow = null; SetTool(Tool.Select); return row;
            }
            float Foot(PlacedObject o) => (o.Position + o.TurnedOffset()).Z - o.HalfHeightUu() - g0;
            GD.Print($"step: {step.PrefabId} {step.Size} at {step.Position}, support left {SupportZ(-300, 0, g0 + 200, null) - g0:0}, right {SupportZ(300, 0, g0 + 200, null) - g0:0}; model {model.Id} {model.Kind} {model.Group} row model {IsRowModel(PlacedObject.Create(model, Vector3.Zero))}");
            var hedges = Row(model); var walls = Row(Prefabs.Get("wall"));
            Check($"a row of \"{model.Name}\" stands on the ground, up and down", hedges.Count >= 2 && hedges[^1].Position.X > 0 && hedges.All(o => Math.Abs(Foot(o) - (o.Position.X + o.TurnedOffset().X < 0 ? 100 : 0)) < 8), string.Join(", ", hedges.Select(o => $"x {o.Position.X:0}: {Foot(o):0}")));
            Check("a row of walls keeps one height", walls.Count >= 2 && walls.All(o => Math.Abs(Foot(o) - Foot(walls[0])) < 0.1f), string.Join(", ", walls.Select(o => $"{Foot(o):0}")));
            _objects.Objects.Clear(); _objects.Rebuild(); _aimOverride = mid; await Frames();

            // ---- A: openings closed for water: said in the menu only
            {
                PlacedObject Piece(string id, float x, float z, Vector3 size, bool blocks = true, float yaw = 0, float y = 0) { var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero); o.Size = size; o.Yaw = yaw; o.Position = new(x, y, g0 + z + size.Z / 2); o.BlocksWater = blocks; return o; }
                PlacedObject[] Window(bool blocks, float sill = 90) => new[] { Piece("wall", -150, 0, new(180, 60, 300)), Piece("wall", 150, 0, new(180, 60, 300)), Piece("wall", 0, 210, new(120, 60, 90), blocks) }.Concat(sill > 0 ? new[] { Piece("wall", 0, 0, new(120, 60, sill)) } : Array.Empty<PlacedObject>()).ToArray();
                async Task<int> Closed(params PlacedObject[] put) { _objects.Objects.Clear(); _objects.Objects.AddRange(put); _objects.Rebuild(); await Frames(); return WaterFill.ClosedOpenings(Blockers, _water.Ground, _objects.Objects).Count; }
                Vector3 full = new(405, 60, 300);
                await Closed(Piece("wall", 0, 0, full), Piece("wall", 450, 0, full, false), Piece("wall_window", 900, 0, full));
                string Marks() => string.Join(" ", _objects.Objects.Select(o => _objects.WaterMarks(o)));
                string marks = Marks(); _objects.SetSelection(new[] { _objects.Objects[0] }); UpdateProps(); await Frames();
                var box = _propsDialog.FindChildren("*", nameof(CheckBox), true, false).Cast<CheckBox>().First(c => c.Text == "Blocks water"); box.ButtonPressed = false; await Frames(); string after = Marks();
                UndoRedo(false); await Frames(); string undone = Marks(); _objects.SetSelection(Array.Empty<PlacedObject>());
                Check("pieces that let water through are marked, at once when switched, and back with undo", (marks, after, undone) == ("0 1 1", "1 1 1", "0 1 1"), $"{marks} / {after} / {undone}");
                int byHand = await Closed(Window(true)), passes = await Closed(Window(false)), door = await Closed(Window(true, 0)), noTop = await Closed(Window(true).Where(o => o.Position.Z < g0 + 200).ToArray());
                Check("a window or door built by hand is closed for water, with the switch off or nothing above it is open", (byHand, passes, door, noTop) == (1, 0, 1, 0), $"{byHand} {passes} {door} {noTop}");
                int own = await Closed(Piece("wall_window", 0, 0, full), Piece("wall_door", 405, 0, full), Piece("wall", 810, 0, full), Piece("wall", 810, 300, full));
                int beam = await Closed(Piece("wall", 0, 210, new(400, 60, 90))), roof = await Closed(Window(false).Append(Piece("floor", 0, 300, new(405, 405, 20))).ToArray());
                Check("our own window and door, walls on walls, a free beam, a roof: no warning", (own, beam, roof) == (0, 0, 0), $"{own} {beam} {roof}");
                var turned = Window(true); foreach (var o in turned) { o.Position = new(o.Position.X * 0.866f, o.Position.X * 0.5f, o.Position.Z); o.Yaw = 30; }
                int two = await Closed(Piece("wall", -150, 0, new(180, 60, 300)), Piece("wall", 250, 0, new(180, 60, 300)), Piece("wall", 0, 210, new(120, 60, 90)), Piece("wall", 110, 210, new(100, 60, 90))), slanted = await Closed(turned);
                Check("a turned one, and one with two pieces above it, count once", (slanted, two) == (1, 1), $"{slanted} {two}");
                ToggleEscMenu(true); bool dry = _menuWarning.Visible; ToggleEscMenu(false);
                _objects.Objects.Add(Piece("water_source", 0, 300, new(100, 300, 100), y: -600)); _objects.Rebuild(); await Frames(); string before = _status.Text;
                ToggleEscMenu(true); await Frames(); await Shot("window_warning"); string said = _menuWarning.Text; bool wet = _menuWarning.Visible;
                Check("the Esc menu and the publish checks say it, once there is water, and nothing else does", !dry && wet && said.StartsWith("1 opening lets no water through") && RunChecks().Any(c => c.Level == Severity.Warning && c.Text == said) && _status.Text == before, $"{dry} {wet} {said}");
                ToggleEscMenu(false); _objects.Objects.Clear(); _objects.Rebuild(); _aimOverride = mid; await Frames();
            }

            // ---- H: the page: press a row, press a key
            OpenSettingsPage(); await Frames();
            for (int i = 0; i < _settingsPage.PageCount; i++) if (_settingsPage.PageName(i) == "Keys") _settingsPage.OpenPage(i);
            async Task Give(Act a, Key k, bool ctrl = false) { _settingsPage.PressKeyRow(a); await Tap(k, ctrl); }
            await Shot("keys");
            await Give(Act.Settings, Key.T); Check("a free key is taken", _settingsPage.KeyRow(Act.Settings) == ("T", ""), $"{_settingsPage.KeyRow(Act.Settings)}");
            await Give(Act.Snap, Key.V); Check("a key in use: the two change places, and it says so", _settingsPage.KeyRow(Act.Snap).Key == "V" && _settingsPage.KeyRow(Act.Next).Key == "G" && _settingsPage.KeyRow(Act.Snap).Note.Contains("changed places"), $"{_settingsPage.KeyRow(Act.Snap)}");
            await Shot("keys_swapped");
            _settingsPage.PressKeyRow(Act.Tools); Btn(MouseButton.Xbutton1, true); Btn(MouseButton.Xbutton1, false); await Frames();
            Check("a mouse button for a key", _settingsPage.KeyRow(Act.Tools).Key == "Mouse 4", $"{_settingsPage.KeyRow(Act.Tools)}");
            _settingsPage.PressKeyRow(Act.Forward); Btn(MouseButton.WheelUp, true); await Frames();
            Check("the wheel cannot be held: it says so and nothing changes", _settingsPage.KeyRow(Act.Forward) is { Key: "W", Note.Length: > 10 }, $"{_settingsPage.KeyRow(Act.Forward)}");
            await Give(Act.Down, Key.Ctrl); Check("Ctrl alone for what is held; those that had it get Shift", _settingsPage.KeyRow(Act.Down).Key == "Ctrl" && _settingsPage.KeyRow(Act.Add).Key == "Shift" && _settingsPage.KeyRow(Act.OneSide).Key == "Shift", $"{_settingsPage.KeyRow(Act.Down)} {_settingsPage.KeyRow(Act.Add)}");
            await Give(Act.Use, Key.J); await Give(Act.Undo, Key.U, ctrl: true); await Give(Act.WheelUp, Key.Pageup); await Give(Act.Slot1, Key.F6);
            _settingsPage.PressKeyRow(Act.Walk); await Tap(Key.Escape);
            Check("Esc only cancels", SettingsPageOpen && _settingsPage.KeyRow(Act.Walk) == ("F", ""), $"{SettingsPageOpen}");
            Check("nothing works differently before Save", !Keys.Changed(Act.Settings));
            _settingsPage.FindChildren("*", "", true, false).OfType<Button>().First(b => b.Text == "Save").EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            GD.Print("keys: " + Settings.KeyChanges);
            if (_escMenu.Visible) ToggleEscMenu(false);

            // ---- and they work, with real events
            Keys.TestInView = true;
            var w = PlacedObject.Create(Prefabs.Get("wall"), Vector3.Zero); w.Position = new(0, 0, g0 + w.HalfHeightUu()); _objects.Objects.Add(w); _objects.Rebuild(); await Frames();
            Look(new(0, -900, g0 + 500), Centre(w)); await Frames();
            await Tap(Key.E); bool old = _propsDialog.Visible; await Tap(Key.T); bool now = _propsDialog.Visible; _propsDialog.Hide(); await Frames();
            Check("the new key opens the settings, the old one does nothing", !old && now, $"{old} {now}");
            await Tap(Key.V); bool off = !_snap; await Tap(Key.V); Check("swapped: V switches snapping", off && _snap);
            Btn(MouseButton.Xbutton1, true); await Frames(); bool open = _wheel.Visible; Btn(MouseButton.Xbutton1, false); await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
            Check("the tool ring on a mouse button: open while held", open && !_wheel.Visible, $"{open} {_wheel.Visible}");
            await Tap(Key.J); Check("a key for the left button selects", _objects.Selected.Contains(w), $"{_objects.Selected.Count}");
            _objects.SetSelection(Array.Empty<PlacedObject>()); Btn(MouseButton.Left, true); Btn(MouseButton.Left, false); await Frames(); Check("the left button itself does nothing then", _objects.Selected.Count == 0);
            await Tap(Key.F6); Check("a hotbar slot on another key", _tool == Tool.Place, $"{_tool}");
            _aimOverride = mid; float yaw = _template?.Yaw ?? 0; await Tap(Key.Pageup); Check("a key for one wheel step turns the held piece", _template != null && Math.Abs(_template.Yaw - yaw) > 1, $"{yaw} -> {_template?.Yaw}");
            SetTool(Tool.Select); Remember(); _objects.Objects.Remove(w); _objects.Rebuild(); await Tap(Key.Z, ctrl: true); int gone = _objects.Objects.Count; await Tap(Key.U, ctrl: true);
            Check("undo on Ctrl+U, not on Ctrl+Z", gone == 0 && _objects.Objects.Count == 1, $"{gone} {_objects.Objects.Count}");
            _camera.AnyFocus = true; float up = _camera.Position.Y; Raw(Key.Ctrl, true); await Frames(12); Raw(Key.Ctrl, false); float down = _camera.Position.Y; Raw(Key.Shift, true); await Frames(8); Raw(Key.Shift, false);
            Check("Ctrl flies down, Shift does not any more", down < up - 0.05f && Math.Abs(_camera.Position.Y - down) < 0.02f, $"{up:0.00} {down:0.00} {_camera.Position.Y:0.00}");

            // ---- and every text says them
            UpdateKeymap(); string chips = string.Join(", ", _crosshair.Chips.Select(c => c.Key + " " + c.What));
            Check("the key hints name the new keys", chips.Contains("J select") && chips.Contains("T settings") && chips.Contains("Hold Mouse 4 tools") && !chips.Contains("LMB"), chips);
            string s1 = Keys.Say("Press 1 (wall), hold left; E: settings. Turn the wheel, hold Ctrl. Ctrl+Z puts it back, Ctrl+Y again.", true);
            Check("sentences too", s1 == "Press F6 (wall), hold J; T: settings. Turn Page Up / Wheel down, hold Shift. Ctrl+U puts it back, Ctrl+Y again.", s1);
            StartOnboarding(3); _keymapHidden = false; _keymapFull = true; UpdateKeymap(); await Frames(); await Shot("texts"); _keymapFull = false; _keymapHidden = true; UpdateKeymap(); await Frames(); await Shot("card"); StopOnboarding();
            var back = Keys.Parse(Settings.KeyChanges); Check("the settings file keeps them", Keys.Write(back) == Settings.KeyChanges && back.Count >= 12, Settings.KeyChanges);
            Check("a broken line in it is left out", Keys.Write(Keys.Parse("Snap=;Nonsense=Q;Tools=Escape;Next=Nokey;;=;Level=K")) == "Snap=;Level=K", Keys.Write(Keys.Parse("Snap=;Nonsense=Q;Tools=Escape;Next=Nokey;;=;Level=K")));
            Settings.KeyChanges = ""; Keys.Use(""); Keys.TestInView = false; await Tap(Key.E); Check("back to the standard keys", _propsDialog.Visible || _status.Text.Length > 0);
        }
        catch (Exception e) { GD.Print("FAIL exception " + e); fails++; }
        GD.Print($"round9: {fails} failed");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
