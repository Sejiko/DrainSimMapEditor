using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round13 dir`: the user's own test run through the UX plan (2026-12-25), one check per fix.</summary>
public partial class EditorScreen
{
    async void TestRound13AndQuit(string dir)
    {
        ShotsInto(dir);
        try
        {
            await Frames(5);
            _focusLost = false; _snap = false; _test.PreviewSync = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, float x, float y, float z, Vector3 size, float yaw = 0)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero); o.Size = size; o.Yaw = yaw;
                o.Position = new(x, y, g0 + z + o.HalfHeightUu()); _objects.Objects.Add(o); return o;
            }
            async Task Clear() { _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _dirt.Clear(); _water.Bodies.Clear(); _water.Rebuild(); _objects.ShapeChanged(); _objects.Rebuild(); SetTool(Tool.Select); await Frames(); }

            // ---- the gap in a basin's wall: as wide from everywhere in the room and at every depth
            foreach (var (name, wide, build) in new (string, string, Action)[]
            {
                ("a wall missing", "6.00", () => { Put("wall", 0, -330, 0, new(720, 60, 300)); Put("wall", -330, 0, 0, new(60, 600, 300)); Put("wall", 330, 0, 0, new(60, 600, 300)); }),
                ("half a wall missing", "3.00", () => { Put("wall", 0, -330, 0, new(720, 60, 300)); Put("wall", -330, 0, 0, new(60, 600, 300)); Put("wall", 330, 0, 0, new(60, 600, 300)); Put("wall", -180, 330, 0, new(360, 60, 300)); }),
                ("a big room, one piece missing", "4.05", () => { Put("wall", 0, -930, 0, new(1920, 60, 300)); Put("wall", -930, 0, 0, new(60, 1800, 300)); Put("wall", 930, 0, 0, new(60, 1800, 300)); Put("wall", -555, 930, 0, new(810, 60, 300)); Put("wall", 607, 930, 0, new(706, 60, 300)); }),
                ("a door", "1.05", () => { Put("wall", 0, -330, 0, new(720, 60, 300)); Put("wall", -330, 0, 0, new(60, 600, 300)); Put("wall", 330, 0, 0, new(60, 600, 300)); Put("wall_door", 0, 330, 0, new(720, 60, 300)); }),
            })
            {
                await Clear(); build(); _objects.ShapeChanged(); _objects.Rebuild(); await Frames();
                int r = name.StartsWith("a big") ? 54 : 16; var seen = new HashSet<string>();
                foreach (double deep in new[] { 40.0, 250, 330 })
                    for (int x = -r; x <= r; x += r) for (int y = -r; y <= r; y += r)
                    {
                        var f = WaterFill.PoolToRim(Blockers, _water.Ground, new Vector2I(x, y), g0, g0 + deep, PoolCap);
                        seen.Add(!f.Leaks ? "holds" : f.Out is { GapM: > 0 } w ? string.Join("+", w.Gaps.Select(g => $"{g.Wide:0.00}")) : $"no gap from {x},{y}");
                    }
                Check($"pool: the gap of {name} is the same from everywhere, at every depth", seen.Count == 1 && seen.First() == wide, string.Join(" | ", seen));
            }

            // ---- 2: a fresh wall is not turned round
            await Clear(); Hold(Prefabs.Get("wall")); var turns = new List<float>();
            foreach (float yaw in new[] { 0f, 90, 180, 270 }) { Look(0, 0, g0 + 200, yaw, -20); turns.Add(HeldYaw(_template)); }
            Check("a wall in hand starts at 0 or 90 degrees", turns.All(t => t is 0 or 90) && turns.Distinct().Count() == 2, string.Join(", ", turns));

            // ---- 3: a dot in every corner of a room whose floor ends at the walls
            {
                await Clear(); Put("floor", 0, 0, 10, new(405, 405, 20)); Put("wall", 0, -232.5f, 0, new(525, 60, 300)); Put("wall", 0, 232.5f, 0, new(525, 60, 300)); Put("wall", -232.5f, 0, 0, new(60, 405, 300)); Put("wall", 232.5f, 0, 0, new(60, 405, 300)); _objects.Rebuild(); await Frames();
                var feet = new List<string>(); foreach (float x in new[] { -202.5f, 202.5f }) foreach (float y in new[] { -202.5f, 202.5f }) feet.Add(DotFoot(x, y, g0 + 30, null) is float z ? $"{z - g0:0}" : "none");
                Check("grid dots: one in every corner of a room, on its floor", feet.All(f => f == "30"), string.Join(", ", feet));
            }

            // ---- 4: the depth goes in even steps
            await Clear(); SetTool(Tool.Water); _waterDepth = 200; var steps = new List<double>(); Look(0, 0, g0 + 200, 0, -40);
            for (int i = 0; i < 8; i++) { WaterDepthStep(1); steps.Add(_waterDepth); }
            Check("water: 10 cm a step between 2 and 3 m", steps.SequenceEqual(new double[] { 210, 220, 230, 240, 250, 260, 270, 280 }), string.Join(", ", steps)); _waterDepth = 100;

            // ---- 5: over the rim more depth keeps the answer (the pole's blue part stays)
            {
                await Clear(); Put("wall", 0, -330, 0, new(720, 60, 150)); Put("wall", 0, 330, 0, new(720, 60, 150)); Put("wall", -330, 0, 0, new(60, 600, 150)); Put("wall", 330, 0, 0, new(60, 600, 150)); _objects.ShapeChanged(); _objects.Rebuild();
                var f = WaterFill.PoolToRim(Blockers, _water.Ground, new Vector2I(0, 0), g0, g0 + 250, PoolCap);
                Check("pool: deeper than the walls it holds up to the rim, and higher still too", !f.Leaks && f.Wanted != null && f.Level - g0 is > 140 and <= 152 && PreviewCovers(f, new(3, 3), g0 + 400) && !PreviewCovers(f, new(3, 3), g0 + 100), $"{f.Level - g0:0}");
                var line = OutlineOf(f.Wet, (float)WaterLayer.CellUu);
                Check("pool: the level line runs once round the walls", line.Count == 4 && Math.Abs(line.Sum(l => l.A.DistanceTo(l.B)) - 2400) < 20, $"{line.Count} runs, {line.Sum(l => l.A.DistanceTo(l.B)):0} cm");
            }

            // ---- 8: letting go behind the menu puts the piece back
            {
                await Clear(); var w = Put("wall", 0, 0, 0, new(405, 60, 300)); _objects.Rebuild(); Look(new Vector3(0, -900, g0 + 400), Centre(w)); await Frames(); SetTool(Tool.Move); var at = w.Position;
                _test.LeftHeld = true; StartMove(mid); Look(new Vector3(0, -900, g0 + 400), Centre(w) + new Vector3(300, 0, 0)); UpdateMove(); bool moved = _moving;
                ToggleEscMenu(true); _test.LeftHeld = false; UpdateMove(); ToggleEscMenu(false); UpdateMove(); _test.LeftHeld = null;
                Check("Esc while dragging puts the piece back", moved && !_moving && _objects.Objects.Count == 1 && _objects.Objects[0].Position.DistanceTo(at) < 0.1f, $"{moved} {_moving} {_objects.Objects[0].Position} / {at}");
            }

            // ---- 9: a door made small and big again has both sides
            {
                await Clear(); var d = Put("wall_door", 0, 0, 0, new(405, 60, 300)); _objects.Rebuild(); await Frames();
                d.Size = d.Size with { X = 12 }; _objects.Refresh(d); d.Size = d.Size with { X = 405 }; _objects.Refresh(d); await Frames();
                var parts = Slabs.Of("wall_door", d.Size); var small = Slabs.Of("wall_door", new(20, 60, 300));
                Check("door: left and right side are alike, small ones too", Math.Abs(parts[0].Size.X - parts[1].Size.X) < 16 && Math.Abs(small[0].Size.X - small[1].Size.X) < 0.1f && Math.Abs(small[0].Centre.X + small[1].Centre.X) < 0.1f, $"{parts[0].Size.X} {parts[1].Size.X} | {small[0].Size.X} {small[1].Size.X}");
            }

            // ---- 10: V reaches both of two overlapping waters
            {
                await Clear(); _water.Bodies.Add(new(-20, -20, 20, 20, g0 + 100, Group: 1)); _water.Bodies.Add(new(-15, -15, 25, 25, g0 + 130, Group: 2)); _water.Rebuild(); await Frames();
                Look(new Vector3(0, -600, g0 + 500), new Vector3(0, 0, g0 + 100)); await Frames();
                var groups = WatersAt(mid).Select(w => w.Body.Group).ToList();
                Check("two waters at one spot: both can be picked", groups.Distinct().Count() == 2 && AimedTerrains(mid).Count(t => t.Item1 == Terrain.Water) == 2, string.Join(", ", groups));
            }

            // ---- 11, 12, 14: the E window stays after Lock, unlocks all, and moves a group
            {
                await Clear(); var a = Put("wall", 0, 0, 0, new(405, 60, 300)); var b = Put("block", 600, 0, 50, new(100, 100, 100)); _objects.Rebuild(); await Frames();
                _objects.SetSelection(new[] { a, b }); Look(new Vector3(300, -1500, g0 + 600), Centre(a)); await Frames(); OpenObjectSettings(); await Frames();
                bool open = _propsDialog.Visible, has = _fields.ContainsKey("p0") && _fields.ContainsKey("p1");
                BaseButton Named(string t) => _propsDialog.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.IsVisibleInTree() && x.Text.StartsWith(t));
                await Shot("e_group");
                var (za, zb) = (a.Position.Z, b.Position.Z); float gap = b.Position.X - a.Position.X; _props.FindChildren("*", "Label", true, false).OfType<Label>().First(l => l.Text.StartsWith("Above ground")).GetParent().GetChildren().OfType<SpinBox>().First().Value = 1.5; await Frames();
                bool up = Math.Abs(a.Position.Z - za - 150) < 1 && Math.Abs(b.Position.Z - zb - 150) < 1 && Math.Abs(b.Position.X - a.Position.X - gap) < 0.1f;
                Check("E on several pieces: a height for all of them together", open && has && up, $"{open} {has} {a.Position.Z - za} {b.Position.Z - zb}");
                Named("Lock")?.EmitSignal(BaseButton.SignalName.Pressed); await Frames(); bool stays = _propsDialog.Visible && a.Locked && b.Locked && Named("Unlock") != null;
                Named("Unlock")?.EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                Check("Lock keeps the window, Unlock frees all of them", stays && !_objects.Objects.Any(o => o.Locked) && _propsDialog.Visible, $"{stays} {_objects.Objects.Count(o => o.Locked)} locked, open {_propsDialog.Visible}");
                _propsDialog.Hide(); await Frames();
            }

            // ---- 13: the selection box over walls of different heights does not jump
            {
                await Clear(); foreach (var (x, h) in new[] { (300f, 300f), (800, 100), (1300, 500) }) Put("wall", x, 0, 0, new(60, 900, h)); _objects.Rebuild(); await Frames(); SetTool(Tool.Select);
                var eye = new Vector3(-600, -900, g0 + 900); Look(eye, new Vector3(-200, -300, g0)); await Frames(); StartSelectBox(mid); float last = -1, jump = 0, tall = 0, first = -1;
                for (int i = 1; i <= 60; i++)
                {
                    Look(eye, new Vector3(-200 + i * 30, -300 + i * 8, g0)); if (SelectRect(mid) is not var (lo, hi)) continue;
                    if (last >= 0) jump = Math.Max(jump, Math.Abs(hi.X - last)); last = hi.X; if (first < 0) first = hi.Y; tall = Math.Max(tall, Math.Abs(hi.Y - first));
                }
                _selStart = null; Check("the selection box grows evenly over uneven walls", last > 14 && jump < 0.5f && tall < 0.05f, $"to {last:0.0} m, largest step {jump:0.00} m, height {tall:0.00} m");
            }

            // ---- 15: a wall goes back into the gap it came from
            {
                await Clear(); _snap = true; Put("wall", -405, 0, 0, new(405, 60, 300)); Put("wall", 405, 0, 0, new(405, 60, 300)); _dirt.AddAreas(new[] { new DirtAreas.Area(-1, 2, 1, 4, 50) }); _objects.ShapeChanged(); _objects.Rebuild(); _dirt.Rebuild(); await Frames();
                Hold(Prefabs.Get("wall")); var off = new List<string>();
                foreach (var (eye, at) in new[] { (new Vector3(0, -700, g0 + 180), new Vector3(0, 0, g0)), (new(60, -700, g0 + 180), new(150, 0, g0 + 40)), (new(0, -700, g0 + 180), new(-190, 0, g0 + 150)), (new(0, 700, g0 + 180), new(0, 20, g0 + 30)) })
                { Look(eye, at); await Frames(); UpdateGhost(); if (_ghost == null || Math.Abs(_ghost.Position.X) > 1 || Math.Abs(_ghost.Position.Y) > 1) off.Add($"{at}: {_ghost?.Position}"); }
                Check("a wall snaps into the gap between two walls", off.Count == 0, string.Join(" | ", off)); _snap = false;
            }

            // ---- 16, 22: the Publish window keeps its size; a level only for testing is played, not exported
            {
                await Clear(); Settings.ShowExportTutorial = false; string had = _project.Description; _project.Description = ""; ToggleEscMenu(true); OpenFinish(); await Frames(20); var size = _finish.FindChildren("*", "PanelContainer", true, false).OfType<Control>().First().Size;
                _finishDescription.GrabFocus(); _finishDescription.InsertTextAtCaret("a"); await Frames(6); var one = _finish.FindChildren("*", "PanelContainer", true, false).OfType<Control>().First().Size;
                Check("Publish: typing a description leaves the window as big as it was", size == one && size.Y > 200, $"{size} -> {one}");
                _finishDescription.SelectAll(); Wrap(_finishDescription, "b"); string bold = _finishDescription.Text; _finishDescription.Text = "one\ntwo"; _finishDescription.SelectAll(); WrapList(_finishDescription, "list");
                Check("Publish: bold and list put Steam's tags in", bold == "[b]a[/b]" && _finishDescription.Text == "[list]\n[*]one\n[*]two\n[/list]" && SteamLook(_finishDescription.Text).StartsWith("[ul]one\ntwo[/ul]"), $"{bold} {_finishDescription.Text}");
                bool Blocked() => RunChecks().Any(c => c.Level == Severity.Error && c.Text.Contains("only for testing")); bool free = !Blocked(); _project.TestOnly = true; bool off = Blocked(); ToggleEscMenu(true); bool preview = _previewButton.Disabled, play = !_playButton.Disabled;
                bool? went = null; ExportScene("round13_test_only", quit: false, done: ok => went = ok);
                string f = System.IO.Path.Combine(dir, "testonly"); var p = LevelProject.Create(f, "x", "", 0); p.TestOnly = true; p.Save(1); bool kept = LevelProject.Load(p.Folder).TestOnly;
                Check("a level only for testing: no export, no preview copy, but Play", free && off && preview && play && went == false && kept, $"{free} {off} {preview} {play} {went} {kept}");
                _project.TestOnly = false;
                // publishing again asks before it replaces the level's own earlier export
                string scenes = System.IO.Path.Combine(dir, $"scenes{System.Environment.ProcessId}"), wasScenes = Settings.ScenesDirOverride; System.IO.Directory.CreateDirectory(scenes); Settings.ScenesDirOverride = scenes;
                try
                {
                    string json = System.IO.Path.Combine(scenes, SceneName + ".json"); Put("water_source", 0, -400, 0, new(100, 300, 100)); _objects.Rebuild(); await SaveProject();
                    async Task<bool> Written(DateTime than) { for (int i = 0; i < 900 && (_busy || !System.IO.File.Exists(json) || System.IO.File.GetLastWriteTimeUtc(json) <= than); i++) await Frames(1); await Frames(5); return !_busy && System.IO.File.Exists(json) && System.IO.File.GetLastWriteTimeUtc(json) > than; }
                    ConfirmationDialog Asked() => _finish.GetChildren().OfType<ConfirmationDialog>().FirstOrDefault(d => !d.IsQueuedForDeletion());
                    FinishAndExport(); bool asked1 = Asked() != null, first = await Written(DateTime.MinValue); var t1 = System.IO.File.Exists(json) ? System.IO.File.GetLastWriteTimeUtc(json) : default;
                    ShowFinishForm(); await Frames(); FinishAndExport(); await Frames(10); var q = Asked(); string title = q?.Title; await Shot("replace_export"); q?.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed); await Frames(10); bool same = !_busy && System.IO.File.GetLastWriteTimeUtc(json) == t1;
                    FinishAndExport(); await Frames(5); Asked()?.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed); bool again = await Written(t1);
                    Check("Publish again: asks first; Cancel keeps the earlier export, Replace writes the new one", !asked1 && first && title == "Replace your earlier export?" && same && again, $"{asked1} {first} '{title}' {same} {again}");
                }
                finally { Settings.ScenesDirOverride = wasScenes; }
                _project.Description = had; CloseFinish(); ToggleEscMenu(false); await Frames();
            }

            {
                string tip = _previewButton.TooltipText, own = "One.\nTwo."; var font = ThemeDB.FallbackFont; var lines = Tooltips.InLines(tip, font, 16).Split('\n');
                Check("a long tooltip is broken into lines", lines.Length >= 2 && lines.All(l => font.GetStringSize(l, HorizontalAlignment.Left, -1, 16).X <= 460) && string.Join(" ", lines) == tip && Tooltips.InLines(own, font, 16) == own, $"{lines.Length} lines");
            }

            // ---- 19: one block of settings back to its defaults
            {
                float step = Settings.TurnStep; float hold = (float)Settings.RowHoldSeconds; Settings.TurnStep = 45; Settings.RowHoldSeconds = 0.9f; OpenSettingsPage(); await ProcessFrames(3); _settingsPage.OpenPage(3); await ProcessFrames(3); await Shot("settings");
                var resets = _settingsPage.FindChildren("*", "Button", true, false).OfType<Button>().Where(x => x.IsVisibleInTree() && x.Text == "Reset to defaults").ToList(); int live = resets.Count(x => !x.Disabled);
                resets[0].EmitSignal(BaseButton.SignalName.Pressed); await ProcessFrames(3); var e = _settingsPage.Edited; var def = new AppSettings();
                Check("settings: a block goes back to its defaults, the others stay", resets.Count == 3 && live == 2 && e.TurnStep == def.TurnStep && Math.Abs(e.RowHoldSeconds - 0.9) < 0.01, $"{resets.Count} buttons, {live} live, {e.TurnStep}, {e.RowHoldSeconds}");
                Settings.TurnStep = step; Settings.RowHoldSeconds = hold; CloseSettingsPage(); await ProcessFrames(3);
            }

            // ---- 20: from Flat grass to Blank and Superflat everything stays on the ground
            {
                await Clear(); SetBaseWorld(1); await Frames(); float g1 = (float)_dirt.GroundUu(0, 0); var w = Put("wall", 0, 0, 0, new(405, 60, 300)); w.Position = w.Position with { Z = g1 + 150 }; _water.Bodies.Add(new(30, 30, 40, 40, g1 + 100, Group: 1)); _objects.Rebuild();
                SetBaseWorld(0); await Frames(); float g2 = (float)_dirt.GroundUu(0, 0); float up0 = _objects.Objects[0].Position.Z - 150 - g2; ChangeGround(true); await Frames(); float g3 = (float)_dirt.GroundUu(0, 0), up1 = _objects.Objects[0].Position.Z - 150 - g3; double water = _water.Bodies[0].Level - g3;
                Aabb line = _boundsFrame.GetNode<MeshInstance3D>("WalkBorder").Mesh.GetAabb(); float foot = line.Position.Y * 100 + 30 - g3;
                Check("Flat grass > Blank > Superflat: walls and water stay on the ground, the dotted line too", Math.Abs(g1 - g2) > 40 && Math.Abs(up0) < 0.1f && Math.Abs(up1) < 0.1f && Math.Abs(water - 100) < 0.1 && Math.Abs(foot) < 1, $"ground {g1} {g2} {g3}, wall {up0} {up1}, water {water:0}, line {foot:0.0}");
                UndoRedo(false); UndoRedo(false); await Frames(); Check("and Ctrl+Z puts all of it back", _project.BaseWorld == 1 && !_project.Superflat && Math.Abs(_objects.Objects[0].Position.Z - 150 - g1) < 0.1f, $"{_project.BaseWorld} {_objects.Objects[0].Position.Z - 150 - g1}");
            }

            // ---- the tutorial's test run: the last wall closes the room, wherever at the opening it is aimed
            {
                await Clear(); await Frames(); float gr = (float)_dirt.SurfaceUu(0, 0); g0 = gr; bool snap = _snap; _snap = true;
                Put("wall", 202.5f, 30, 0, new(405, 60, 300), 90); Put("wall", -30, 202.5f, 0, new(405, 60, 300)); Put("wall", -202.5f, -30, 0, new(405, 60, 300), 90);
                _objects.ShapeChanged(); _objects.Rebuild(); await Frames(); Hold(Prefabs.Get("wall")); var spots = new List<string>();
                foreach (var at in new Vector3[] { new(195, -180, 180), new(202, -174, 50), new(7, -180, 10), new(-172, -200, 100), new(-200, -233, 150) })
                { Look(new Vector3(100, -900, gr + 500), at with { Z = gr + at.Z }); await Frames(); UpdateGhost(); spots.Add(_ghost == null ? "none" : $"{_ghost.Position.X - 0:0} {_ghost.Position.Y:0}"); }
                Check("the last wall closes the room from every aim", spots.All(x => x == "30 -202" || x == "30 -203"), string.Join(" | ", spots)); SetTool(Tool.Select);

                // ---- carried from far away: the grabbed point stays under the crosshair
                await Clear(); var w = Put("wall", 0, 0, 0, new(405, 60, 300)); _objects.ShapeChanged(); _objects.Rebuild(); await Frames();
                Look(new Vector3(0, -2500, gr + 900), new Vector3(100, -30, gr + 220)); await Frames(); _test.LeftHeld = true; SetTool(Tool.Move); StartMove(mid); var hold = new Vector3(100, -30, gr + 220) - w.Position; float worst = 0;
                for (int i = 1; i <= 40; i++) { Look(new Vector3(0, -2500, gr + 900), new Vector3(100 + i * 12, -30 + i * 20, gr + 220)); await Frames(1); UpdateMove(); worst = Mathf.Max(worst, _camera.UnprojectPosition(WorldCoords.FromUnreal(w.Position.X + hold.X, w.Position.Y + hold.Y, w.Position.Z + hold.Z)).DistanceTo(mid)); }
                Check("carried from 25 m away: the grabbed point stays under the crosshair, the wall on the ground", worst < 25 && Math.Abs(w.Position.Z - gr - 150) < 1 && w.Position.Y > 600, $"{worst:0} pixels off, at {w.Position - new Vector3(0, 0, gr)}");
                EndMove(); _test.LeftHeld = null; _snap = snap;

                // ---- the wheel down brings it towards you
                int near = 0; foreach (float a in new[] { 0f, 90, 180, 270 }) { var eye = new Vector3(Mathf.Cos(Mathf.DegToRad(a)), Mathf.Sin(Mathf.DegToRad(a)), 0) * 1000; Look(eye + new Vector3(0, 0, gr + 300), new Vector3(0, 0, gr)); var arrow = a % 180 == 0 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0); if ((arrow * -WheelAway(arrow)).Dot(eye) > 0) near++; }
                Check("X or Y + wheel down: towards you from every side", near == 4, $"{near} of 4");

                // ---- the E window keeps its height when a width leaves the water grid
                w.Position = new(0, 0, gr + 150); w.Size = new(405, 60, 300); _objects.Rebuild(); _objects.SetSelection(new[] { w }); Look(new Vector3(0, -900, gr + 200), Centre(w)); await Frames(); OpenObjectSettings(); await ProcessFrames(3);
                int high = _propsDialog.Size.Y; bool open = _propsDialog.Visible; SetSize(w, new(410, 60, 300)); SyncPropsNumbers(); await ProcessFrames(3);
                Check("the E window keeps its height while a width is dragged", open && _propsDialog.Size.Y == high, $"{high} > {_propsDialog.Size.Y}"); _propsDialog.Hide();
            }

            // ---- the tutorial's ready-made examples: there for their steps, gone after them, never saved, not brought back by undo
            {
                await Clear(); SetBaseWorld(1); await Frames(); var own = Put("wall", 0, 0, 0, new(405, 60, 300)); own.Position = own.Position with { Z = (float)_dirt.SurfaceUu(0, 0) + 150 }; _objects.Rebuild();
                StartOnboarding(0); int StepOf(string t) => Array.FindIndex(_onbSteps, x => x.Title.StartsWith(t)); var bad = new List<string>();
                foreach (var (t, walls, dirt, water) in new[] { ("Carry", 2, 0, 0), ("V:", 4, 1, 1), ("Water level", 4, 1, 1), ("Water and windows", 7, 0, 1), ("How strong", 1, 0, 0), ("F1", 0, 0, 0) })
                {
                    GoToStep(StepOf(t)); await Frames(); int W = _objects.Objects.Count(o => o.Example && o.PrefabId == "wall"), D = _dirt.Areas.Count, B = _water.Bodies.Count;
                    if (W != walls || D != dirt || B != water) bad.Add($"{t} {W} {D} {B}");
                    CopyToProject(); if (_project.Objects.Count != 1 || _project.Areas.Count + _project.Water.Count > 0) bad.Add($"{t} would be saved");
                    if (t == "V:") { var ex = _objects.Objects.First(o => o.Example); if (ex.Clone().Example) bad.Add("a copy is an example"); Remember(); ex.Position += new Vector3(0, 0, 50); }
                }
                UndoRedo(false); if (ExampleStands || _objects.Objects.Count != 1) bad.Add("undo brought it back");
                GoToStep(StepOf("B:")); bool flat = _example == null; SetBaseWorld(2); await Frames(); UpdateOnboarding(); bool hill = _example == "hills" && _dirt.Areas.Count == 1; GoToStep(StepOf("How strong")); await Frames();
                if (!flat || !hill || _project.BaseWorld != 1 || _dirt.Areas.Count > 0) bad.Add($"hills: {flat} {hill} back on {_project.BaseWorld}, {_dirt.Areas.Count} dirt");
                StopOnboarding(); if (ExampleStands) bad.Add("left when the tutorial stops");
                Check("tutorial: the examples stand there for their steps only and are never saved", bad.Count == 0, string.Join(" | ", bad));

                // ---- select and deselect comes before the first step that needs it; B's step ticks on dirt that is selected
                await Clear(); var w = Put("wall", 0, 0, 0, new(405, 60, 300)); _objects.Rebuild(); StartOnboarding(StepOf("Select and deselect")); SetTool(Tool.Place); UpdateOnboarding(); bool held = _onbDoneAt < 0;
                StepBack(); _objects.SetSelection(new[] { w }); UpdateOnboarding(); bool sel = _onbDoneAt < 0; StepBack(); UpdateOnboarding();
                Check("tutorial: select, then right click to deselect, ticks its step", held && sel && _onbDoneAt >= 0 && StepOf("Select and deselect") < StepOf("E: everything"), $"{held} {sel} {_onbDoneAt >= 0}"); StopOnboarding();
            }

            // ---- a copy is held at the point it was grabbed at, like the original would be (it hung beside the crosshair)
            {
                var off = new List<string>(); double gr = _dirt.SurfaceUu(0, 0);
                foreach (var (id, size) in new[] { ("block", new Vector3(105, 105, 100)), ("wall", new Vector3(405, 60, 300)), ("floor", new Vector3(405, 405, 30)) })
                    foreach (bool two in new[] { false, true })
                    {
                        await Clear(); var a = Put(id, 0, 0, 0, size); a.Position = new(0, 0, (float)gr + size.Z / 2); var b = Put("block", -600, 0, 0, new(105, 105, 100)); b.Position = new(-600, 0, (float)gr + 50); _objects.Rebuild();
                        var eye = new Vector3(-200, -1100, (float)gr + 600); Look(eye, new Vector3(20, 0, (float)gr + size.Z)); await Frames();
                        if (two) _objects.SetSelection(new[] { a, b }); else _objects.SetSelection(Array.Empty<PlacedObject>());
                        var grabbed = SurfaceAt(mid) ?? default; SetTool(Tool.Duplicate); _test.LeftHeld = true; StartDuplicate(mid); var c = _movePrimary; bool beside = c.Position.DistanceTo(a.Position) > 60;
                        foreach (var to in new[] { new Vector3(150, -200, 0), new(350, -400, 0), new(500, -450, 0) }) { Look(eye, grabbed + to); await Frames(); }
                        for (int i = 0; i < 20; i++) await ProcessFrames(1);
                        var held = c.Position + grabbed - a.Position; float px = Screen(held).DistanceTo(mid); if (!beside || px > 25) off.Add($"{id} two {two}: beside {beside}, {px:0} px off"); EndMove(); _test.LeftHeld = null;
                    }
                Check("duplicate: the grabbed point stays under the crosshair", off.Count == 0, string.Join(" | ", off)); SetTool(Tool.Select);
            }

            // ---- the Esc menu's key hints: a list to choose from
            {
                ToggleEscMenu(true); await ProcessFrames(2); int was = Settings.KeyHints; var pick = _escMenu.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().FirstOrDefault(x => x.ItemCount == AppSettings.KeyHintNames.Length);
                bool shows = pick != null && pick.Selected == was; pick?.EmitSignal(OptionButton.SignalName.ItemSelected, AppSettings.KeyHintsOff);
                Check("Esc menu: key hints are chosen from a list", shows && Settings.KeyHints == AppSettings.KeyHintsOff, $"{pick?.Selected} {was} > {Settings.KeyHints}"); Settings.KeyHints = was; ToggleEscMenu(false);
            }
        }
        catch (Exception e) { _fails++; GD.Print($"FAIL {e}"); }
        GD.Print($"round13: {_fails} failed");
        GetTree().Quit(_fails > 0 ? 1 : 0);
    }
}
