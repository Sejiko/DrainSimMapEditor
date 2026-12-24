using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round8 dir`: the bugs of UX round 5 (docs/ux-round-5.md).</summary>
public partial class EditorScreen
{
    async void TestRound8AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
        try
        {
            await Frames(5);
            _focusLost = false; _snap = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, double x, double y, float yaw = 0, float up = 0, Vector3? size = null)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero);
                if (size is Vector3 s) o.Size = s;
                o.Yaw = yaw; o.Position = new Vector3((float)x, (float)y, g0 + up + o.HalfHeightUu());
                _objects.Objects.Add(o); return o;
            }
            async Task Clear()
            {
                _propsDialog.Hide(); _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _objects.Rebuild(); _water.Bodies.Clear(); _water.Rebuild();
                _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); SetTool(Tool.Select); await Frames();
            }
            PlacedObject[] Room(float half = 300) => new[]
            {
                Put("wall", 0, half, size: new(2 * half + 60, 60, 300)), Put("wall", 0, -half, size: new(2 * half + 60, 60, 300)),
                Put("wall", half, 0, 90, size: new(2 * half - 60, 60, 300)), Put("wall", -half, 0, 90, size: new(2 * half - 60, 60, 300)),
            };
            void Fill(double depth) { _waterPool = true; _waterDepth = depth; FillWater(WaterLayer.CellAt(G(new Vector3(0, 0, g0)))); }
            float Bottom(PlacedObject o) => o.Position.Z - o.HalfHeightUu() - g0;

            // ---- 2: a ring painted with the brush holds water, up to its rim
            var ring = new List<DirtAreas.Sphere>(); double v = GameUnits.Voxel;
            for (int a = 0; a < 360; a += 6) ring.Add(new DirtAreas.Sphere(600 / v * Math.Cos(a * Math.PI / 180), 600 / v * Math.Sin(a * Math.PI / 180), GameUnits.WorldZToVoxel(g0), 200 / v, 1));
            _dirt.SetState(Array.Empty<DirtAreas.Area>(), ring); _dirt.Rebuild(); await Frames();
            Fill(100); double low = _water.Bodies.Count > 0 ? _water.Bodies[0].Level - g0 : 0;
            _water.Bodies.Clear(); Fill(250); double full = _water.Bodies.Count > 0 ? _water.Bodies[0].Level - g0 : 0;
            Check("brush dirt: a ring holds a pool, and a deeper one is filled to the rim", Math.Abs(low - 100) < 3 && full is > 150 and < 202, $"{low:0} cm, then {full:0} cm; {_status.Text}");

            // ---- 3, 10, 11, 12: the E window
            await Clear(); var w = Put("wall", 0, 0); _objects.Rebuild(); await Frames();
            Look(new(0, -900, g0 + 500), Centre(w)); await Frames(); OpenObjectSettings(); await Frames();
            SpinBox Field(Vector3 size, int k) => _fields[$"s{k}"];
            Remember();   // (the test placed the wall itself)
            var high = Field(w.Size, 2); high.GetLineEdit().GrabFocus(); high.GetLineEdit().Text = "5"; ApplyTypedNumber(); await Frames();
            Check("settings: a number still being typed counts when you leave the window", Mathf.Abs(w.Size.Z - 500) < 1 && Mathf.Abs(Bottom(w)) < 1, $"{w.Size.Z:0}");
            PropsKeys(new InputEventKey { Keycode = Key.Z, CtrlPressed = true, Pressed = true }); await Frames(); w = _objects.Objects[0];
            Check("settings: Ctrl+Z in the window takes it back and the field shows it", Mathf.Abs(w.Size.Z - 300) < 1 && _propsDialog.Visible && Math.Abs(_fields["s2"].Value - 3) < 0.01, $"{w.Size.Z:0}, field {(_fields.TryGetValue("s2", out var fz) ? fz.Value : -1)}");
            _fields["s2"].Value = 999999; _fields["p0"].Value = 5000; await Frames();
            Check("settings: a size ends at 200 m, a place at 300 m", w.Size.Z <= 20001 && w.Position.X <= 30001, $"{w.Size.Z:0}, {w.Position.X:0}");
            _propsDialog.Hide(); await Clear(); w = Put("wall", 0, 0); _objects.Rebuild(); _objects.SetSelection(new[] { w }); _lookSelected = null;
            Look(new(0, -900, g0 + 200), new(0, -2000, g0 + 900)); await Frames(); OpenObjectSettings(); await Frames();
            Check("E on nothing does not open a piece behind you", !_propsDialog.Visible && _status.Text.Contains("out of view"), _status.Text);

            // ---- 4, 22, 38: the wheel on one wall
            Look(new(0, -900, g0 + 400), Centre(w)); _objects.SetSelection(new[] { w }); SetTool(Tool.Scale); await Frames(); OnWheel(1); OnWheel(1); await Frames(1); UpdateHoverAndHint();
            string sized = _crosshair.Hint;
            Check("scale: one wall keeps its foot and its thickness, and says its size", w.Size.X > 480 && Mathf.Abs(w.Size.Y - 60) < 0.1f && Mathf.Abs(Bottom(w)) < 0.5f && sized.Contains($"{w.Size.X / 100:0.00}"), $"{w.Size}, bottom {Bottom(w):0.0}, \"{sized}\"");
            for (int i = 0; i < 40; i++) OnWheel(-1); for (int i = 0; i < 20; i++) OnWheel(1);
            Check("scale: far down and up again it is still a wall", Mathf.Abs(w.Size.Y - 60) < 0.1f && w.Size.X > 200, $"{w.Size}");
            SetTool(Tool.Rotate); await Frames(); for (int i = 0; i < 3; i++) OnWheel(1); UpdateHoverAndHint(); string turned = _crosshair.Hint;
            Check("rotate: the steps are added up", turned == $"+{3 * AngleStep:0.#}°", turned);

            // ---- 40: the white arm
            await Clear(); w = Put("wall", 0, 0); _objects.Rebuild(); _objects.SetSelection(new[] { w }); SetTool(Tool.Scale); float worst = 999;
            foreach (var eye in new[] { new Vector3(500, -700, 500), new(-400, -600, 700), new(0, -900, 300), new(700, 600, 500), new(100, -200, 900) })
            {
                Look(eye with { Z = eye.Z + g0 }, Centre(w)); await Frames(1); UpdateGizmo();
                Vector2 Arm(int k) { var h = _handles.First(q => q.Axis == k); return h.Screen[1] - h.Screen[0]; }
                if (_handles.Count >= 4) worst = Mathf.Min(worst, new[] { 0, 1, 2 }.Min(k => Mathf.RadToDeg(Mathf.Abs(Arm(3).AngleTo(Arm(k))))));
            }
            Check("scale: the white arm lies on none of the others from any side", worst is > 20 and < 200, $"{worst:0}° at the least");

            // ---- 5, 7, 8, 13: water
            await Clear(); var room = Room(); _objects.Rebuild(); await Frames(); Fill(100); await Frames();
            Look(new(0, -200, g0 + 900), new(0, 0, g0 + 100)); await Frames(); SetTool(Tool.Water); SelectAt(mid, false); bool had = _objects.Selected.Any(o => o is TerrainProxy);
            RemoveAimedTerrain(mid); await Frames();
            Check("water: a removed pool is not selected any more", had && _water.Bodies.Count == 0 && !_objects.Selected.Any(o => o is TerrainProxy), $"selected {had}, bodies {_water.Bodies.Count}, then {_objects.Selected.Count}");
            Fill(100); Put("truck_spawn", 0, 0); Put("player_start", 900, 0); var goal = Put("goal_area", 0, 0); var goal2 = Put("goal_area", 2500, 0); _objects.Rebuild(); await Frames();
            string Said() => string.Join(" | ", RunChecks().Select(c => c.ToString())); string first = Said();
            Check("publish: the truck in deep water is named", first.Contains("ruck") && first.Contains("water"), first);
            Check("goal: a second one without water is named", DryGoals()?.Contains("\"Goal 2\"") == true, DryGoals() ?? "none");
            _objects.Objects.Remove(room[0]); _objects.Rebuild(); await Frames(); string open = Said();
            Check("publish: a pool that lost a wall is named", !first.Contains("not closed in") && open.Contains("not closed in"), open);

            // ---- 6: the ground goes down, everything with it
            await Clear(); w = Put("wall", 0, 0); var hang = Put("block", 500, 0, up: 200); _objects.Rebuild(); bool was = _project.Superflat; float z0 = w.Position.Z, h0 = hang.Position.Z; double ground = _dirt.SurfaceUu(0, 0);
            ChangeGround(!was); await Frames(); double by = _dirt.SurfaceUu(0, 0) - ground; w = _objects.Objects[0];
            Check("ground: what stands on it moves with it", Math.Abs(by) > 5 && Math.Abs(w.Position.Z - z0 - by) < 0.5 && Math.Abs(_objects.Objects[1].Position.Z - h0 - by) < 0.5, $"ground {by:0.0}, wall {w.Position.Z - z0:0.0}");
            UndoRedo(false); await Frames();
            Check("ground: one undo takes it back", _project.Superflat == was && _dirt.Superflat == was && Mathf.Abs(_objects.Objects[0].Position.Z - z0) < 0.5f, $"{_objects.Objects[0].Position.Z - z0:0.0}");

            // ---- 9: a turn made with the wheel stays on top of a wall
            await Clear(); w = Put("wall", 0, 0); _objects.Rebuild(); Hold(Prefabs.Get("wall")); SetTool(Tool.Place); _template.Yaw = 0; _followYaw = null;
            Look(new(0, -500, g0 + 700), new(20, 0, g0 + 300)); await Frames(); UpdateGhost(); float along = _ghost?.Yaw ?? -1;
            for (int i = 0; i < Mathf.RoundToInt(90 / AngleStep); i++) OnWheel(1); UpdateGhost();
            Check("placing: a wall turned across the one below stays across", _ghost != null && Mathf.Abs(Mathf.Wrap(along, -90, 90)) < 0.5f && Mathf.Abs(Mathf.Wrap(_ghost.Yaw - 90, -90, 90)) < 0.5f, $"{along:0}, then {_ghost?.Yaw:0}");

            // ---- 14: a room with a window says how deep it holds
            await Clear(); room = Room(); _objects.Objects.Remove(room[1]); Put("wall_window", 0, -300, size: new(660, 60, 300)); _objects.Rebuild(); await Frames(); Fill(250);
            Check("water: a room with a window fills up to the sill, and says so", _water.Bodies.Count > 0 && _water.Bodies.All(b => b.Level - g0 is > 80 and <= 90) && _status.Text.Contains("as deep as it holds"), $"{(_water.Bodies.Count > 0 ? _water.Bodies[0].Level - g0 : 0):0} {_status.Text}");

            // ---- 28: the stream and the ring of a water source
            await Clear(); var src = Put("water_source", 0, 0); src.Position = src.Position with { Z = g0 + src.Prefab.Lift }; _objects.Rebuild(); await Frames();
            Look(new(0, -500, g0 + 180), new(0, 0, g0 + 100)); await Frames(); bool stream = PickObject(mid) == src;
            Look(new(0, -300, g0 + 180), new(0, -20, g0)); await Frames(); bool foot = PickObject(mid) == src;
            Look(new(0, -300, g0 + 180), new(300, 0, g0)); await Frames(); bool beside = PickObject(mid) == src;
            Check("water source: its stream and its ring can be aimed at, the ground beside not", stream && foot && !beside, $"{stream} {foot} {beside}");

            // ---- 39: a copy says so when it stands
            await Clear(); w = Put("wall", 0, 0); _objects.Rebuild(); Look(new(0, -900, g0 + 400), Centre(w)); await Frames(); SetTool(Tool.Duplicate); StartDuplicate(mid); await Frames(1); string carried = CarriedText(); EndMove();
            Check("duplicate: the distance shows, and the message changes when it stands", carried.EndsWith(" m") && _status.Text == "Copied the Wall.", $"\"{carried}\", \"{_status.Text}\"");

            // ---- 18: what only the editor knows, through the .dsme line
            w = _objects.Objects[0]; w.Locked = true; _objects.Objects[1].Hidden = true; _project.Description = "Two walls"; string line = _project.EditorNotes(_objects.Objects);
            var back = LevelProject.Temporary(0); back.Objects.AddRange(_objects.Objects.Select(o => { var c = o.Clone(); c.Locked = c.Hidden = false; return c; }));
            Check("import: description, lock and hide come back", back.TakeEditorNotes(line) && back.Description == "Two walls" && back.Objects[0].Locked && !back.Objects[0].Hidden && back.Objects[1].Hidden && !back.TakeEditorNotes("rubbish"), line);

            // ---- 26, 42: titles; 45: search
            string levels = System.IO.Path.Combine(dir, "titles"); if (System.IO.Directory.Exists(levels)) System.IO.Directory.Delete(levels, true);
            var t1 = LevelProject.Create(levels, "Old mill", "", 0); var t2 = LevelProject.Create(levels, "old mill", "", 0); t1.Rename("Old mill"); var t3 = LevelProject.Create(levels, new string('x', 250), "", 0);
            Check("levels: a taken title gets a number, its own is kept, a long one is cut", t1.Title == "Old mill" && t2.Title == "old mill 2" && t3.Title.Length == LevelProject.TitleMax, $"{t1.Title}, {t2.Title}, {t3.Title.Length}");
            string None = string.Join(" ", new[] { "Pumpen", "Lampen", "Wände", "Schlauch", "Hinweis", "Sprossen", "walls" }.Where(q => PrefabSearch.Find(Prefabs.Menu(true), q).Count == 0));
            Check("search: plurals and German words find something, nonsense nothing", None == "" && PrefabSearch.Find(Prefabs.Menu(true), "qwertzen").Count == 0, None);
            await Clear(); await Shot("end");
        }
        catch (Exception e) { GD.Print("FAIL exception " + e); fails++; }
        GD.Print($"round8: {fails} failed");
        GetTree().Quit(fails > 0 ? 1 : 0);
    }
}
