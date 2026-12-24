using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round3 dir`: the picks of the third UX round (docs/proposal-round-3): one step back, Del only on what you
/// see, groups that move, turn and scale as one, dirt Fill and the gap in a room, dirt and water in the selection box and
/// as copies, their settings windows, slabs on walls, fronts, the prefab menu's search and slots, the tutorial's back key,
/// the settings page over a level and the order of the publish checks. Pictures go into `dir`.</summary>
public partial class EditorScreen
{
    async void TestRound3AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(double x, double y, double z, double yaw, double pitch) => _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        void RightClick() => HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = _aimOverride ?? Vector2.Zero });
        void Tap(Key k) => HandleToolInput(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
        try
        {
            await Frames(5);
            _focusLost = false; _snap = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, double x, double y, float yaw = 0)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero);
                o.Yaw = yaw; o.Position = new Vector3((float)x, (float)y, g0 + o.HalfHeightUu());
                _objects.Objects.Add(o); return o;
            }
            async Task Clear()
            {
                _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _objects.Rebuild(); _water.Bodies.Clear();
                _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); SetTool(Tool.Select); await Frames();
            }

            // ---- 39 / 40: one step back, Del only on what is in view
            await Clear();
            var a = Put("block", 0, 0); var b = Put("block", 600, 0); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { a }); SetTool(Tool.Dirt);
            RightClick(); bool put = _tool == Tool.Select && _objects.Selected.Count == 1;
            RightClick();
            Check("right click: the tool first, then the selection", put && _objects.Selected.Count == 0, $"{_tool}, {_objects.Selected.Count} selected");
            _objects.SetSelection(new[] { a });
            Look(-300, 0, g0 + 400, 180, 60); await Frames();   // away from both, at the sky
            DeleteKey();
            Check("Del: a selection out of view stays", _objects.Objects.Count == 2 && _status.Text.StartsWith("Nothing deleted"), _status.Text);
            Look(600, 0, g0 + 900, 0, -89); await Frames(); DeleteKey();
            Check("Del: the aimed piece goes, the selected one stays", _objects.Objects.Count == 1 && _objects.Objects[0] == a, $"{_objects.Objects.Count} left");

            // ---- 8: several pieces turn and scale as one
            await Clear();
            var w1 = Put("block", 0, 0); var w2 = Put("block", 300, 0); var w3 = Put("block", 0, 300); _objects.Rebuild(); await Frames();
            var all = new[] { w1, w2, w3 };
            float Dist(PlacedObject p, PlacedObject q) => Centre(p).DistanceTo(Centre(q));
            var before = (Dist(w1, w2), Dist(w1, w3)); var dir12 = Centre(w2) - Centre(w1);
            _objects.SetSelection(all); SetTool(Tool.Rotate);
            for (int i = 0; i < 6; i++) OnWheel(1);   // a quarter turn in 15° steps
            var after12 = Centre(w2) - Centre(w1);
            Check("turn: the group keeps its shape and turns about its middle", Mathf.Abs(Dist(w1, w2) - before.Item1) < 1 && Mathf.Abs(Dist(w1, w3) - before.Item2) < 1 && Mathf.Abs(after12.Dot(dir12)) < 0.02f * dir12.LengthSquared(),
                  $"{before} -> {Dist(w1, w2):0}, {Dist(w1, w3):0}; {dir12} -> {after12}");
            SetTool(Tool.Scale); float s0 = w1.Size.X, d0 = Dist(w1, w2); OnWheel(1);
            Check("scale: sizes and distances grow alike", w1.Size.X > s0 && Mathf.Abs(w1.Size.X / s0 - Dist(w1, w2) / d0) < 0.12f, $"size x{w1.Size.X / s0:0.00}, distance x{Dist(w1, w2) / d0:0.00}");

            // ---- 26 / 30 / 33: Fill closed walls, find the gap in open ones
            await Clear();
            PlacedObject Side(double x, double y, float yaw) { var o = Put("wall", x, y, yaw); return o; }
            var wl = Prefabs.Get("wall").Size; float L = Mathf.Max(wl.X, wl.Y), T = Mathf.Min(wl.X, wl.Y);
            bool alongX = wl.X > wl.Y; float yx = alongX ? 0 : 90, yy = alongX ? 90 : 0;
            Side(0, L / 2, yx); Side(0, -L / 2, yx); Side(L / 2, 0, yy); var last = Side(-L / 2, 0, yy);
            foreach (var o in _objects.Objects) { var s = o.Size; if (s.X > s.Y) s.X += T; else s.Y += T; o.Size = s; }   // over the corners
            _objects.Rebuild(); await Frames(4);
            SetTool(Tool.DirtFill); Look(0, 0, g0 + 1100, 0, -89); await Frames(3);
            string closed = DirtFillHint(); await Shot("fill_closed");
            ToolClick(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = mid }); await Frames();
            int areas = _dirt.Areas.Count; double raise = areas > 0 ? _dirt.Areas[0].Raise : 0;
            var f0 = _dirt.Areas.Count > 0 ? (_dirt.Areas.Min(r => r.X0) * V, (_dirt.Areas.Max(r => r.X1) + 1) * V) : (0, 0);
            Check("dirt fill: one click fills the room up to its walls", areas > 0 && f0.Item1 < -(L / 2 - T) + 1 && f0.Item2 > L / 2 - T - 1 && f0.Item1 > -(L / 2 + T) - 30, $"{closed}; {areas} areas, x {f0.Item1:0}..{f0.Item2:0}, room ±{L / 2 - T / 2:0}, {raise:0} cm high");
            UndoRedo(false); await Frames();
            Check("dirt fill: one undo takes all of it back", _dirt.Areas.Count == 0, $"{_dirt.Areas.Count}");
            last = _objects.Objects[3];   // (undo put copies back)
            { var s = last.Size; if (s.X > s.Y) s.X -= T + 120; else s.Y -= T + 120; last.Size = s; last.Position += new Vector3(0, -60, 0); }
            _objects.Rebuild(); _objects.Refresh(last); await Frames(4);
            string open = DirtFillHint(); await Frames(); await Shot("fill_gap");
            ToolClick(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = mid });
            Check("dirt fill: an open room is not filled, and the gap is named and drawn", open.Contains("gap") && _dirt.Areas.Count == 0 && _dirtFill is { Leaks: true, Out.GapM: > 0 }, open);
            SetTool(Tool.Water); _waterPool = true; for (var sw = System.Diagnostics.Stopwatch.StartNew(); sw.ElapsedMilliseconds < 3000 && _poolPreview == null;) await Frames(1); await Frames(); await Shot("pool_gap");
            Check("pool: the same gap, in a second", _poolPreview is { Leaks: true, Out: { GapM: > 0.5 and < 2 } } && _previewStarted.ElapsedMilliseconds < 1500, $"{_previewStarted?.ElapsedMilliseconds} ms, gap {_poolPreview?.Out?.GapM:0.00} m");
            _waterPool = false;

            // ---- 13 / 14: dirt and water in the selection box, as copies; 25 / 32 their settings
            await Clear();
            _dirt.Add(new DirtAreas.Area(0, 0, 9, 9, 60)); _dirt.Rebuild();
            var body = _water.MakeBody(new Vector2I(40, 0), new Vector2I(59, 19), 50); _water.Bodies.Add(body); _water.Rebuild();
            var near = Put("block", 450, 450); _objects.Rebuild(); await Frames(4);
            var found = TerrainInBox(G(new Vector3(-100, -100, g0 - 200)).Min(G(new Vector3(1000, 400, g0 + 500))), G(new Vector3(-100, -100, g0 - 200)).Max(G(new Vector3(1000, 400, g0 + 500))));
            Check("selection box: takes dirt and water", found.Count == 2 && found.Any(t => t.Kind == TerrainProxy.Kinds.Area) && found.Any(t => t.Kind == TerrainProxy.Kinds.Water), string.Join(" ", found.Select(t => t.Name)));
            _objects.SetSelection(found.ToArray()); Duplicate(); await Frames();
            Check("duplicate: copies dirt and water", _dirt.Areas.Count == 2 && _water.Bodies.Count == 2, $"{_dirt.Areas.Count} dirt, {_water.Bodies.Count} water");
            UndoRedo(false); await Frames();
            Check("duplicate: one undo", _dirt.Areas.Count == 1 && _water.Bodies.Count == 1, $"{_dirt.Areas.Count} dirt, {_water.Bodies.Count} water");

            SpinBox Field(string label) => _propsDialog.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.Text == label && l.IsVisibleInTree())
                .Select(l => l.GetParent().GetChildren().OfType<SpinBox>().FirstOrDefault()).FirstOrDefault(s => s != null);
            void ClosePropsWindow() { _propsDialog.Hide(); _objects.SetSelection(Array.Empty<PlacedObject>()); }
            Look(150, 150, g0 + 700, 0, -89); await Frames(4);
            _objects.SetSelection(Array.Empty<PlacedObject>());   // (the undo selected the dirt and the water again)
            OpenObjectSettings(); await Frames(); await Shot("settings_dirt");
            var h = Field("Height (m)");
            if (h != null) h.Value = 1.5; await Frames();
            var wd = Field("Width (m)"); if (wd != null) wd.Value = 1.5; await Frames();
            Check("E on dirt: height and width in metres", h != null && wd != null && _dirt.Areas.Count == 1 && Math.Abs(_dirt.Areas[0].Raise - 150) < 1 && _dirt.Areas[0].X1 - _dirt.Areas[0].X0 + 1 == 5,
                  $"fields {h != null} {wd != null}; raise {_dirt.Areas.FirstOrDefault().Raise:0}, {_dirt.Areas.FirstOrDefault().X1 - _dirt.Areas.FirstOrDefault().X0 + 1} columns wide");
            ClosePropsWindow();
            Look(750, 150, g0 + 700, 0, -89); await Frames(4);
            OpenObjectSettings(); await Frames(); await Shot("settings_water");
            var dp = Field("Depth (m)"); double lv = _water.Bodies[0].Level; double show = dp?.Value ?? 0;
            if (dp != null) dp.Value = show + 0.5; await Frames();
            Check("E on water: its depth in metres", dp != null && Math.Abs(show - 0.5) < 0.06 && Math.Abs(_water.Bodies[0].Level - lv - 50) < 2, $"showed {show:0.00} m; level {lv:0} -> {_water.Bodies[0].Level:0}");
            ClosePropsWindow();

            // ---- 35 / 36: above ground, shared fields
            near = _objects.Objects[0];   // (undo put copies back)
            Look(450, 450, g0 + 700, 0, -89); await Frames(4);
            OpenObjectSettings(); await Frames(); await Shot("settings_block");
            var ab = Field("Above ground (m)"); double was = ab?.Value ?? -1; if (ab != null) ab.Value = 1; await Frames();
            Check("settings: above ground, from the underside", ab != null && Math.Abs(was) < 0.02 && Mathf.Abs(near.Position.Z - near.HalfHeightUu() - g0 - 100) < 1.5f, $"{was:0.00} m, then {(near.Position.Z - near.HalfHeightUu() - g0) / 100:0.00} m");
            ClosePropsWindow();
            await Clear();
            var c1 = Put("wall", 0, 0); var c2 = Put("wall", 0, 600, 30); _objects.Rebuild(); _objects.SetSelection(new[] { c1, c2 }); await Frames();
            Look(0, 300, g0 + 900, 0, -60); await Frames();
            OpenObjectSettings(); await Frames(); await Shot("settings_two_walls");
            var mixed = _propsDialog.FindChildren("*", "Button", true, false).OfType<Button>().Count(x => x.Text.StartsWith("mixed") && x.IsVisibleInTree());
            var sizeRow = _propsDialog.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().Where(x => x.IsVisibleInTree()).ToList();
            float bottom = c2.Position.Z - c2.HalfHeightUu(), hz = c1.Size.Z;
            var tall = sizeRow.FirstOrDefault(x => Math.Abs(x.Value - hz / 100) < 0.006);
            if (tall != null) tall.Value = hz / 100 + 1; await Frames();
            Check("settings of two walls: shared fields, 'mixed' where they differ, both change and keep their underside", mixed == 1 && tall != null && Mathf.Abs(c1.Size.Z - hz - 100) < 1 && Mathf.Abs(c2.Size.Z - hz - 100) < 1 && Mathf.Abs(c2.Position.Z - c2.HalfHeightUu() - bottom) < 1 && Mathf.Abs(c2.Yaw - 30) < 0.1f,
                  $"{mixed} mixed, heights {c1.Size.Z:0} {c2.Size.Z:0}, turn {c2.Yaw:0}");
            ClosePropsWindow();

            // ---- 4 / 5: a slab lies on a wall, fronts face you
            await Clear();
            var wall = Put("wall", 0, 0); _objects.Rebuild(); await Frames(4);
            var (wx, wy, _) = wall.UnrealAxes(); var across = wall.Size.X < wall.Size.Y ? wx : wy; float thin = Mathf.Min(wall.Size.X, wall.Size.Y);
            Hold(Prefabs.Get("floor")); var topMid = Centre(wall) + new Vector3(0, 0, wall.Size.Z / 2) + across * thin * 0.2f;
            var eye = topMid + across * 350 + new Vector3(0, 0, 350);
            _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(topMid)); await Frames(4); UpdateGhost(); await Frames(); await Shot("slab_on_wall");
            float under = _ghost == null ? 0 : _ghost.Position.Z - _ghost.HalfHeightUu() - (Centre(wall).Z + wall.Size.Z / 2);
            float edge = _ghost == null ? 0 : (Centre(_ghost) - Centre(wall)).Dot(across) - HalfExtentAlong(_ghost, across) + thin / 2;
            Check("floor on a wall: lies on it, edge flush with its far side, towards you", _ghost != null && Mathf.Abs(under) < 1 && Mathf.Abs(edge) < 1, $"{under:0.0} cm over the top, edge {edge:0.0} cm off; {_ghost?.Position}");
            foreach (var (id, front) in new[] { ("couch", 0f), ("stairs", 180f), ("toilet", 270f) })
            {
                Hold(Prefabs.Get(id)); Look(-900, 0, g0 + 400, 0, -25); await Frames(4); UpdateGhost();
                // you stand at -X: the front has to point to -X
                float facing = Mathf.PosMod((_ghost?.Yaw ?? -999) + front, 360);
                Check($"{id}: held with its front to you", Mathf.Abs(facing - 180) < 1, $"yaw {_ghost?.Yaw:0}, front points to {facing:0}°");
                await Shot("front_" + id);
            }
            SetTool(Tool.Select);

            // ---- 18 / 19 / 21: search order, other words, digits, slots
            var menu = Prefabs.Menu(true).ToList();
            string First(string q) => PrefabSearch.Find(menu, q).FirstOrDefault()?.Id;
            Check("search: the name first, German and other words too", First("wall") == "wall" && First("leiter") is "ladder" or "steel_ladder" && First("sofa") == "couch" && PrefabSearch.Find(menu, "pump 2").Count > 0 && PrefabSearch.Find(menu, "zzz").Count == 0,
                  $"wall: {First("wall")}, leiter: {First("leiter")}, sofa: {First("sofa")}, pump 2: {First("pump 2")}");
            var ids = _hotbar.Ids.ToArray(); var saved = Settings.Hotbar;
            OpenMenu(); await Frames(); await Shot("menu_slots");
            var slots = _menu.FindChildren("*", "Control", true, false).OfType<MenuSlot>().OrderBy(s => s.Number).ToList();
            slots[2]._DropData(Vector2.Zero, new Godot.Collections.Dictionary { ["prefab"] = "couch", ["slot"] = -1 });
            bool dropped = _hotbar.Ids[2] == "couch";
            slots[0]._DropData(Vector2.Zero, new Godot.Collections.Dictionary { ["prefab"] = "couch", ["slot"] = 2 });
            bool swapped = _hotbar.Ids[0] == "couch" && _hotbar.Ids[2] == ids[0];
            slots[0].Emptied();
            Check("menu slots: drop, swap, empty", slots.Count == 9 && dropped && swapped && _hotbar.Ids[0] == "" && Settings.Hotbar[0] == "", $"{slots.Count} slots, {dropped} {swapped}, '{_hotbar.Ids[0]}'");
            for (int i = 0; i < 9; i++) _hotbar.Ids[i] = ids[i]; Settings.Hotbar = saved; _hotbar.Refresh();
            SetPlaceMaterial("metal"); _menu.Refresh(); await Frames(); await Shot("menu_material"); SetPlaceMaterial(null);
            CloseMenu(); await Frames();

            // ---- 3: Backspace; a step that is already done waits for Enter
            StartOnboarding(0); await Frames();
            int needs = Array.FindIndex(_onbSteps, s => s.Title.StartsWith("Walk"));
            GoToStep(needs + 1); _camera.SetWalking(true); Tap(Key.Backspace); await Frames(); UpdateOnboarding();
            Check("tutorial: Backspace goes back, a done step does not tick off by itself", _onbStep == needs && _onbDoneAt < 0 && _onbAgain, $"step {_onbStep} want {needs}, again {_onbAgain}");
            _camera.SetWalking(false); await Shot("tutorial_back"); TutorialFromMenu(); await Frames(); await Shot("tutorial_steps");
            var stepsDialog = _ui.GetChildren().OfType<ConfirmationDialog>().FirstOrDefault(x => x.Title == "Tutorial");
            Check("tutorial: the list of steps opens", stepsDialog != null); stepsDialog?.QueueFree(); StopOnboarding(); await Frames();

            // ---- 41: the settings page over the level
            ToggleEscMenu(true); await Frames(); await Shot("esc_menu"); OpenSettingsPage(); await Frames(4); await Shot("settings_over_level");
            _UnhandledInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }); await Frames();
            Check("settings over the level: Esc closes them, the menu stays", !SettingsPageOpen && _escMenu.Visible, $"{SettingsPageOpen} {_escMenu.Visible}");
            ToggleEscMenu(false);

            // ---- 50: the checks' order
            await Clear(); Put("goal_area", 0, 0); Put("player_start", 800, 0); _objects.Rebuild();   // a goal without water blocks the export
            Settings.ShowExportTutorial = false; OpenFinish(); await Frames(4); await Shot("publish_checks");
            Check("publish: the first thing that blocks stands beside the button, passed checks are folded", _finishExport.Disabled && _finishWhy.Text.Length > 0
                  && _finishChecks.GetChildren().OfType<Button>().Any(x => !x.IsQueuedForDeletion() && x.Text.Contains("passed")), _finishWhy.Text);
            CloseFinish();
            // ---- 44: letters on the arrows
            await Clear(); var bl = Put("block", 0, 0); _objects.Rebuild(); _objects.SetSelection(new[] { bl }); SetTool(Tool.Move); Look(-500, -400, g0 + 350, 40, -25); await Frames(4); await Shot("arrow_letters");
        }
        catch (Exception e) { Check("no exception", false, e.ToString()); }
        GD.Print($"round3: {fails} failed");
        GetTree().Quit(fails > 0 ? 1 : 0);
    }
}
