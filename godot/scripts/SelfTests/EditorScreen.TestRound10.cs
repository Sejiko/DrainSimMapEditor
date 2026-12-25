using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round10 dir`: what UX round 6 found (docs/ux-round-6.md): E on water, the E window's own piece, pictures without editor
/// marks, water begun on a wall, goals over the water, Enter and Esc in windows, the key list, the imported pool.</summary>
public partial class EditorScreen
{
    async void TestRound10AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
        void Raw(Key k, bool down) { Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, KeyLabel = k, Pressed = down }); Input.FlushBufferedEvents(); }
        async Task Tap(Key k) { Raw(k, true); await Frames(2); Raw(k, false); await Frames(2); }
        try
        {
            await Frames(5);
            _focusLost = false; _snap = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, float x, float y, float z = 0, Vector3? size = null, float yaw = 0)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero); if (size is Vector3 s) o.Size = s; o.Yaw = yaw;
                o.Position = new(x, y, g0 + z + o.HalfHeightUu()); _objects.Objects.Add(o); return o;
            }
            async Task Clear() { _propsDialog.Hide(); _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _water.Bodies.Clear(); _water.Rebuild(); _objects.Rebuild(); SetTool(Tool.Select); await Frames(); }
            void Pool(double level) { _water.Bodies.Add(new WaterLayer.Body(-20, -20, 19, 19, g0 + level, Group: _water.NewGroup())); _water.Rebuild(); }
            async Task<string> E() { InvalidateAim(); _propsDialog.Hide(); await Frames(); OpenObjectSettings(); await Frames(); return _propsDialog.Visible ? _propsDialog.Title : "none: " + _status.Text; }

            // ---- 1, 2: E on water
            var back = Put("wall", 0, 330, 0, new(900, 60, 300)); _objects.Rebuild(); Pool(200);
            Look(new(0, -500, g0 + 700), new(0, 200, g0 + 200)); await Frames();
            string e1 = await E(); await Shot("e_water");
            Check("E on water with a wall behind it opens the water", e1 == "Water: settings", e1);
            _objects.SetSelection(Array.Empty<PlacedObject>()); back.Locked = true; _objects.Rebuild(); string e1l = await E();
            Check("also with a locked wall behind it", e1l == "Water: settings", e1l); back.Locked = false;
            var goal = Put("goal_area", 0, 0); _objects.Rebuild(); _objects.SetSelection(Array.Empty<PlacedObject>()); await Frames();
            SetTool(Tool.Water); string e2 = await E(); SetTool(Tool.Select); _objects.SetSelection(Array.Empty<PlacedObject>()); string e3 = await E();
            Check("E on water under a goal: the water with the Water tool, else the goal in front", e2 == "Water: settings" && e3 == "Goal area: settings", $"{e2} / {e3}");
            _objects.SetSelection(Array.Empty<PlacedObject>()); _propsDialog.Hide(); await Frames(); var names = new List<string>();
            for (int i = 0; i < 3; i++) { _propsDialog.Hide(); await Frames(); await Tap(Key.V); names.Add(await E()); }
            Check("V picks the next piece there, E opens that one", names.Contains("Water: settings") && names.Distinct().Count() >= 2, string.Join(" / ", names));
            await Clear();

            // ---- 3: a locked piece shows its own numbers
            var sel = Put("wall", -300, 0); var locked = Put("wall", 300, 0, 0, new(300, 60, 200)); locked.Locked = true; _objects.Rebuild(); _objects.SetSelection(new[] { sel });
            Look(new(300, -900, g0 + 500), Centre(locked)); await Frames(); await E(); await Frames(10);
            double Field(string k) => _fields.TryGetValue(k, out var f) ? f.Value : double.NaN;
            Check("E on a locked piece: its own numbers", Math.Abs(Field("p0") - 3) < 0.01 && Math.Abs(Field("s0") - 3) < 0.01 && Math.Abs(Field("s2") - 2) < 0.01, $"x {Field("p0")}, size {Field("s0")} x {Field("s2")}");
            await Clear();

            // ---- 14, 19: lines that follow the numbers
            var w14 = Put("wall", 0, 0, 0, new(405, 60, 300)); AlignToWaterGrid(w14, size: true); _objects.Rebuild(); _objects.SetSelection(new[] { w14 }); UpdateProps(); OpenObjectSettings(); await Frames();
            string Line(string with) => _liveLines.Select(l => l.Line).FirstOrDefault(l => l.Visible && l.Text.Contains(with))?.Text;
            string was = Line("water grid"); w14.Size = w14.Size with { X = 600 }; AlignToWaterGrid(w14, size: true); await Frames(); string now = Line("water grid"); w14.Size = w14.Size with { X = 611 }; await Frames(); string off = Line("water grid");
            Check("the water-grid line follows the size, and goes when it is off the grid", was?.StartsWith("Width 4.05 m") == true && now?.StartsWith("Width 6.0") == true && off == null, $"{was} / {now} / {off}");
            await Clear();
            var cw = Put(CrumblingWall.Id, 0, 0); _objects.Rebuild(); _objects.SetSelection(new[] { cw }); UpdateProps(); OpenObjectSettings(); await Frames(); bool thick = Line("Too thin") == null; cw.Size = cw.Size with { Y = 30 }; await Frames();
            Check("a crumbling wall too thin for rocks says so", thick && Line("Too thin") != null, $"{thick}"); await Shot("thin");
            await Clear();

            // ---- 4: a picture shows no editor marks
            {
                Look(new(0, -900, g0 + 400), new(0, 0, g0 + 150));
                var plain = await Capture(new(480, 270));
                var hid = Put("wall", 0, 0); hid.Hidden = true; _objects.Rebuild(); await Frames(); var ghost = await Capture(new(480, 270));
                hid.Hidden = false; _objects.Rebuild(); await Frames(); _objects.SetHover(null); var clean = await Capture(new(480, 270));
                hid.Locked = true; _objects.Rebuild(); await Frames(); var lockedPic = await Capture(new(480, 270)); hid.Locked = false;
                _objects.SetSelection(new[] { hid }); await Frames(); var chosen = await Capture(new(480, 270)); await Shot("marks_in_editor"); chosen.SavePng(System.IO.Path.Combine(dir, "picture.png"));
                static int Differ(Image a, Image b) { int n = 0; for (int y = 0; y < a.GetHeight(); y += 2) for (int x = 0; x < a.GetWidth(); x += 2) { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 0.12f) n++; } return n; }
                int wall = Differ(plain, clean), g = Differ(plain, ghost), l = Differ(clean, lockedPic), s = Differ(clean, chosen);
                Check("pictures: no ghost of a hidden piece, no frame of a locked or selected one", wall > 1000 && g < 20 && l < 20 && s < 20, $"wall {wall}, hidden {g}, locked {l}, selected {s} points differ");
                await Clear();
            }

            // ---- 5: a water box begun on a wall's top
            {
                async Task<double> Sweep(Vector3 from, Vector3 to, Vector3 eye)
                {
                    _water.Bodies.Clear(); _water.Rebuild(); SetTool(Tool.Water); _waterPool = false; _waterDepth = 250; Look(eye, from); await Frames();
                    void Btn(bool down) { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = mid, GlobalPosition = mid }); Input.FlushBufferedEvents(); }
                    Btn(true); await Frames(); Look(eye, to); await Frames(); Btn(false); await Frames();
                    return _water.Bodies.Count == 0 ? double.NaN : _water.Bodies.Max(b => b.Level) - g0;
                }
                foreach (var (x, y, yaw) in new[] { (0f, 195f, 0f), (0f, -195f, 0f), (-225f, 0f, 90f), (225f, 0f, 90f) }) Put("wall", x, y, 0, new(yaw == 0 ? 510 : 330, 60, 300), yaw);
                _objects.Rebuild(); await Frames(); var eye = new Vector3(0, -500, g0 + 1300);
                double onWall = await Sweep(new(0, -195, g0 + 300), new(100, 50, g0), eye), inside = await Sweep(new(-100, -100, g0), new(100, 50, g0), eye);
                Check("a water box begun on a wall is as deep as one begun beside it", Math.Abs(onWall - 250) < 6 && Math.Abs(inside - 250) < 6, $"{onWall:0} and {inside:0} uu"); await Shot("from_wall");
                Put("floor", 0, 0, 0, new(390, 330, 90)); _objects.Rebuild(); await Frames();
                double raised = await Sweep(new(0, -195, g0 + 300), new(100, 50, g0 + 90), eye), floor = await Sweep(new(-100, -100, g0 + 90), new(100, 50, g0 + 90), eye);
                Check("over a raised floor the depth counts from the floor, begun on the wall or on the floor", Math.Abs(raised - 340) < 6 && Math.Abs(floor - 340) < 6, $"{raised:0} and {floor:0} uu");
                await Clear();
            }

            // ---- 6: a goal over the water is not in it
            {
                Pool(200); var g = Put("goal_area", 0, 0); _objects.Rebuild(); bool on = DryGoals() == null; g.Position += new Vector3(0, 0, 300); bool up = DryGoals() != null; g.Position += new Vector3(0, 0, 1200); bool high = DryGoals() != null;
                g.Position = g.Position with { Z = g0 + 150 }; bool half = DryGoals() == null;
                _water.Bodies.Clear(); _water.Rebuild(); g.Position = new(0, 0, g0); var src = Put("water_source", 0, 0); _objects.Rebuild(); bool under = DryGoals() == null; g.Position += new Vector3(0, 0, 2000); bool over = DryGoals() != null;
                Check("a goal counts as wet only where the water reaches it", on && up && high && half && under && over, $"{on} {up} {high} {half} {under} {over}");
                await Clear();
            }

            // ---- 7: Enter keeps the level
            {
                bool left = false; Widgets.Confirm(_ui, "Exit without saving", "Test", "Exit without saving", () => left = true, careful: true); await Frames();
                var d = _ui.GetChildren().OfType<ConfirmationDialog>().Last(x => x.Visible); bool focus = d.GetCancelButton().HasFocus();
                await Tap(Key.Enter); Check("Enter in \"Exit without saving\" goes back to the level", focus && !left && (!IsInstanceValid(d) || !d.Visible), $"{focus} {left}");
            }

            // ---- 8, 15, 16: the key list
            {
                var h = Put("wall", 0, 0); _objects.Rebuild(); _objects.SetSelection(new[] { h }); Look(new(0, -900, g0 + 500), Centre(h)); SetTool(Tool.Move); await Frames(); UpdateKeymap();
                bool free = _crosshair.ChipsRect.HasArea(); _grabPreview = 1; await Frames(6); bool hand = _crosshair.ChipsRect.HasArea(); _grabPreview = null;
                Check("the key list stays while the hand is on a handle", free && hand, $"{free} {hand}");
                await Clear(); string Keys2() => string.Join(", ", ToolChips().Select(c => c.Item1));
                _dirt.Add(MakeDirt(new Vector2I(-10, -10), new Vector2I(10, 10))); _dirt.Rebuild(); SelectDirt(_dirt.Areas[0]); await Frames(); string select = Keys2(); SetTool(Tool.Dirt); SelectDirt(_dirt.Areas[0]); string dirt = Keys2();
                Check("a selected dirt area keeps R and Del in the list", select.Contains("Del") && dirt.Contains("R,") && dirt.Contains("Del"), $"{select} / {dirt}");
                _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild();
                Hold(Prefabs.Get("stairs")); string st = Keys2(); Hold(Prefabs.Get("ramp")); string ra = Keys2(); SetTool(Tool.Select);
                Check("stairs and ramps: Alt is in the list", st.Contains("Hold Alt") && ra.Contains("Hold Alt"), $"{st} / {ra}");
            }

            // ---- 11: hotbar names of a room's pieces differ
            {
                var ids = new[] { "wall", "wall_door", "wall_window" }; var got = ids.Select(i => HotbarSlot.ShortName(ThemeDB.FallbackFont, Prefabs.Get(i), 60)).ToArray();
                Check("wall, door wall and window wall have names of their own in the hotbar", got.Distinct().Count() == 3, string.Join(", ", got));
                foreach (var same in Prefabs.All.GroupBy(p => HotbarSlot.ShortName(ThemeDB.FallbackFont, p, 60)).Where(x => x.Count() > 1)) GD.Print($"same hotbar name {same.Key}: {string.Join(", ", same.Select(p => p.Name))}");
            }

            // ---- 12, 26: Esc is one step back
            {
                Settings.ShowExportTutorial = false; ToggleEscMenu(true); OpenFinish(); await Frames(20); ZoomPicture(); await Frames(); bool zoom = IsInstanceValid(_zoomed);
                await Tap(Key.Escape); bool page = _finish.Visible && !(IsInstanceValid(_zoomed)); await Tap(Key.Escape); bool menu = !_finish.Visible && _escMenu.Visible;
                OpenMapSettings(); await Frames(); await Tap(Key.Escape); bool map = !MapSettingsOpen && _escMenu.Visible; await Tap(Key.Escape); bool level = !_escMenu.Visible && _camera.InputEnabled;
                Check("Esc: large picture > publish page > menu; map settings > menu > level", zoom && page && menu && map && level, $"{zoom} {page} {menu} {map} {level}");
            }

            // ---- 22: a pool between walls comes back as wide as it was
            {
                const int n = 80; var surface = new double[n * n]; var dry = new float[n * n];
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    bool wet = x is >= 20 and <= 40 && y is >= 25 and <= 50, wall = !wet && x is >= 16 and <= 44 && y is >= 21 and <= 54;
                    surface[y * n + x] = wet ? 200 : double.NaN; dry[y * n + x] = wall ? 300 : 0;
                }
                var got = SceneImporter.WaterRectangles(surface, dry, n, n, 5);
                Check("an imported pool ends at its walls", got.Count == 1 && got[0] is { X0: 20 - 512, X1: 40 - 512, Y0: 25 - 512, Y1: 50 - 512 }, string.Join("; ", got.Select(b => $"{b.X0 + 512}..{b.X1 + 512}, {b.Y0 + 512}..{b.Y1 + 512}")));
            }
        }
        catch (Exception e) { GD.Print("FAIL exception " + e); fails++; }
        GD.Print($"round10: {fails} failed");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
