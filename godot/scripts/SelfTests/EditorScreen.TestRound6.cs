using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round6 dir`: the third playtest's points: the box of dirt on dirt, a Fill's gauge in the middle, the pool
/// check beside walls and its speed, the gauge from above, a held piece looking down, a room stretched with Ctrl.</summary>
public partial class EditorScreen
{
    async void TestRound6AndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(double x, double y, double z, double yaw, double pitch) => _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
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
                _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _objects.Rebuild(); _water.Bodies.Clear(); _water.Rebuild();
                _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>()); _dirt.Rebuild(); SetTool(Tool.Select); await Frames();
            }
            void Room(double cx, double cy, float high = 300)
            {
                foreach (var (dx, dy, l, yaw) in new[] { (0, 210, 480, 0), (0, -210, 480, 0), (-210, 0, 360, 90), (210, 0, 360, 90) })
                { var w = Put("wall", cx + dx, cy + dy, yaw); w.Size = new Vector3(l, 60, high); w.Position = w.Position with { Z = g0 + high / 2 }; }
            }

            // how far the drawn ruler is from the upright line over `foot`: its foot, its direction, its tab's height
            string OffAxis(Vector3 foot, Vector3 level)
            {
                var (f, t) = _gaugeLine; var a0 = Screen(foot); var a1 = Screen(level); var d = a1 - a0; string bad = "";
                if (f.DistanceTo(a0) > 2) bad += $" foot {f.DistanceTo(a0):0} px off;";
                if (d.Length() > 4 && Mathf.Abs((a1 - f).Dot((t - f).Orthogonal().Normalized())) > 2) bad += $" top beside the axis by {Mathf.Abs((a1 - f).Dot((t - f).Orthogonal().Normalized())):0} px;";
                if (d.Length() > 4 && (t - f).Dot(d) <= 0) bad += " wrong way;";
                if ((t - f).Length() < d.Length() - 2) bad += " too short;";
                return bad;
            }

            // ---- 1a: the box of dirt on dirt starts on the dirt below
            await Clear();
            _dirt.Add(new DirtAreas.Area(0, 0, 9, 9, 100, Solid: true)); await Frames();
            var above = _dirt.OnTop(new DirtAreas.Area(5, 0, 14, 9, 0, Solid: true), 50, _dirt.Areas.Count);
            _dirt.ShowPreview(above); var pre = _dirt.PreviewPoints; _dirt.ShowPreview(null);
            float preLow = pre.Where(p => p.X < 9 * 0.3f).Min(p => p.Y) * 100, preHigh = pre.Max(p => p.Y) * 100, preBeside = pre.Where(p => p.X > 11 * 0.3f).Min(p => p.Y) * 100;
            _dirt.Add(above); await Frames();
            SelectDirt(_dirt.Areas[^1]);
            var tp = (TerrainProxy)_objects.Selected.First(); float low = tp.Position.Z - tp.Size.Z / 2 - g0, high = tp.Position.Z + tp.Size.Z / 2 - g0;
            Look(-500, -500, g0 + 500, 45, -25); await Frames(3); await Shot("dirt_box");
            Check("the box of dirt on dirt is only its own height", Math.Abs(low - 100) < 2 && Math.Abs(high - 150) < 2, $"{low:0} to {high:0} cm");
            Check("so is the orange preview while drawing", preLow - g0 > 95 && Math.Abs(preBeside - g0) < 12, $"{preLow - g0:0} to {preHigh - g0:0} cm, beside it from {preBeside - g0:0}");
            // the user's picture after playtest 3: the gauge in the very middle and straight up, the lines along the dirt itself
            string off1 = "";
            foreach (var (x, y, z, yaw, pitch) in new[] { (-500f, -500f, 500f, 45f, -25f), (900f, -300f, 500f, 140f, -35f), (300f, -250f, 700f, 95f, -60f), (290f, 100f, 900f, 90f, -85f) })
            {
                Look(x, y, g0 + z, yaw, pitch); await Frames(3); await Shot($"dirt_gauge{-pitch:0}");
                // (then the next picture: its foot on the middle of the box's bottom)
                // (and the third: along the world's Z axis, whatever the view)
                string gw = OffAxis(tp.Position with { Z = g0 }, tp.Position + new Vector3(0, 0, tp.Size.Z / 2)); if (gw != "") off1 += $" {pitch}:{gw}";
            }
            Check("a dirt gauge stands on the middle of the box's bottom, along the world's Z axis", off1 == "", off1);
            var lines = _terrainOutlineMesh.GetAabb();
            Check("the orange lines go down to the ground beside the old dirt", Math.Abs(lines.Position.Y * 100 - g0) < 12 && Math.Abs(lines.End.Y * 100 - g0 - 150) < 12, $"{lines.Position.Y * 100 - g0:0} to {lines.End.Y * 100 - g0:0} cm");
            SetTerrainHeight(tp, 80); SyncTerrainProxies(); await Frames();
            Check("its height still changes from there", Math.Abs(_dirt.SurfaceUu(7, 5) - g0 - 180) < 2, $"{_dirt.SurfaceUu(7, 5) - g0:0} cm");

            await Clear();
            _dirt.Add(new DirtAreas.Area(0, 0, 9, 4, 100, Solid: true, Group: 1)); _dirt.Add(new DirtAreas.Area(0, 5, 4, 9, 100, Solid: true, Group: 1)); await Frames();
            var ell = _dirt.OutlineOf(new[] { 0, 1 });   // an L of two areas: six corners, no line where they meet
            Check("the lines of an L of two areas: 6 corners, 6 above, 6 below, none between them", ell.Count == 18 && !ell.Any(l => l.A.Y == 150 && l.B.Y == 150 && Math.Min(l.A.X, l.B.X) < 140), $"{ell.Count} lines");
            // dragging the tab: the height follows the mouse, also seen from above
            SelectDirt(_dirt.Areas[0]); string drags = "";
            foreach (float pitch in new[] { -20f, -60f })
            {
                Look(150, pitch < -40 ? -300 : -900, g0 + (pitch < -40 ? 900 : 450), 90, pitch); await Frames(3);
                var dp = (TerrainProxy)_objects.Selected.First(); double h0 = TerrainHeight(dp); var tab0 = Screen(Uu(PieceTab(dp, h0)));
                _hotHandle = 0; if (!StartPieceDrag(dp)) { drags += " no drag"; continue; }
                FeedPieceDrag(new Vector2(0, -60)); SyncTerrainProxies(); await Frames(2); var tab1 = Screen(Uu(PieceTab(dp, TerrainHeight(dp)))); EndGizmoDrag(); await Frames(2);
                if (TerrainHeight(dp) <= h0 || Mathf.Abs(tab1.Y - tab0.Y + 60) > 14) drags += $" {pitch}: {h0:0} to {TerrainHeight(dp):0} cm, tab {tab1.Y - tab0.Y:0} px";
            }
            // from straight above nothing is left of the ruler: the mouse still goes up for higher, at a usable speed
            { Look(150, 75, g0 + 1200, 90, -89); await Frames(3); var dp = (TerrainProxy)_objects.Selected.First(); double h0 = TerrainHeight(dp); _hotHandle = 0;
              if (!StartPieceDrag(dp)) drags += " no drag from above"; else { FeedPieceDrag(new Vector2(0, -60)); double up = TerrainHeight(dp) - h0; EndGizmoDrag(); await Frames(2); if (up < 30 || up > 400) drags += $" from above: {up:0} cm for 60 px"; } }
            // a goal's target the same way
            { var gl = Put("goal_area", 0, 1500); gl.Settings["TargetHeight"] = 50; gl.Size = gl.Size with { Z = 250 }; _objects.Rebuild(); _objects.SetSelection(new[] { gl });
              foreach (var (y, z, pitch) in new[] { (700f, 500f, -30f), (1500f, 1200f, -89f) })
              {
                  Look(0, y, g0 + z, 90, pitch); await Frames(3); gl.Settings["TargetHeight"] = 50; _goalHot = true; if (!StartGoalDrag()) { drags += " no goal drag"; continue; }
                  FeedGoalDrag(new Vector2(0, -40)); double t = gl.Settings["TargetHeight"]; EndGoalDrag(); if (t < 65 || t > 250) drags += $" goal {pitch}: 50 to {t:0} cm";
              } }
            Check("the gauge's tab follows the mouse", drags == "", drags);

            // ---- 1c: a Fill's gauge stands in the middle of the room
            await Clear(); Room(0, 0); _objects.Rebuild();
            Look(0, 0, g0 + 1200, 90, -89); await Frames(4);
            SetTool(Tool.DirtFill); _dirtSetRaise = 100; _aimOverride = Screen(new Vector3(0, 0, g0)); InvalidateAim(); FillDirt(_aimOverride.Value);
            Look(-700, -700, g0 + 1100, 45, -45); await Frames(3);
            var ft = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault();
            var gs = ft == null ? Vector3.Zero : GaugeSpot(ft);
            await Shot("fill_gauge");
            Check("the gauge of a Fill stands in its middle", ft != null && Math.Abs(gs.X) < 40 && Math.Abs(gs.Y) < 40, $"at {gs.X:0}, {gs.Y:0}");
            _dirtSetRaise = double.NaN;

            // ---- 2a: beside a wall outside there is no basin either, and the answer comes at once
            foreach (float off in new[] { 0f, 8f })   // walls on the water grid and off it
            {
            await Clear(); Room(0, off); _objects.Rebuild(); Look(0, -900, g0 + 700, 90, -45); await Frames(4);
            SetTool(Tool.Water); _waterPool = true; _waterDepth = 250;
            string bad = ""; double slow = 0; string slowAt = "";
            foreach (float y in new[] { -700f, -300f, -260f, -250f, -245f, -240.5f }.Select(y => y + off))
            {
                _aimOverride = Screen(new Vector3(20, y, g0)); InvalidateAim(); _poolPreview = null; _fillPreviewAt = null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                UpdateFillPreview(); double first = sw.Elapsed.TotalMilliseconds;
                bool red = PoolSaysOpen(); while (!red && sw.ElapsedMilliseconds < 4000) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); red = PoolSaysOpen(); if (_poolPreview != null && _previewJob == null && !red) break; }
                double t = sw.Elapsed.TotalMilliseconds; if (t > slow) { slow = t; slowAt = $"{y}"; }
                if (!red) bad += $" {y}:{_poolPreview?.Cells} cells, leaks {_poolPreview?.Leaks}";
            }
            // the wall's outer face, a metre up
            _aimOverride = Screen(new Vector3(20, -240 + off, g0 + 100)); InvalidateAim(); _poolPreview = null; _fillPreviewAt = null; UpdateFillPreview();
            for (int i = 0; i < 200 && !PoolSaysOpen(); i++) await Frames(1);
            if (!PoolSaysOpen()) bad += $" wall face:{_poolPreview?.Cells} cells, leaks {_poolPreview?.Leaks}";
            Check($"outside beside a wall ({off:0} cm off the grid): not closed", bad == "", bad);
            Check("open ground is answered at once", slow < 60, $"{slow:0} ms at {slowAt}");
            }
            _aimOverride = Screen(new Vector3(0, 100, g0 + 0)); Look(0, 0, g0 + 1200, 90, -89); await Frames(3); _aimOverride = Screen(new Vector3(0, 0, g0)); InvalidateAim(); _poolPreview = null; _fillPreviewAt = null;
            var sw2 = System.Diagnostics.Stopwatch.StartNew(); UpdateFillPreview(); bool wrong = PoolSaysOpen();
            while (sw2.ElapsedMilliseconds < 4000 && !(_fillPreviewAt != null && _poolPreview is { Leaks: false, Cells: > 0 })) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check("inside the room: a basin, never called open", !wrong && _poolPreview is { Leaks: false, Cells: > 0 }, $"{sw2.ElapsedMilliseconds} ms");

            // ---- 2c, and the pictures after playtest 3: a pool's and a goal's gauge stand along the world's Z axis from every side
            FillWater(WaterLayer.CellAt(WorldCoords.FromUnreal(0, 0, g0))); SelectPool(_water.Bodies[^1]); await Frames(2);
            for (int kind = 0; kind < 2; kind++)
            {
                PlacedObject goal = null; string lean = "";
                if (kind == 1) { SetTool(Tool.Select); goal = Put("goal_area", 0, 0); goal.Settings["TargetHeight"] = 100; goal.Size = goal.Size with { Z = 250 }; _objects.Rebuild(); _objects.SetSelection(new[] { goal }); }
                foreach (var (x, y, z, yaw, pitch) in new[] { (0f, 0f, 1200f, 90f, -88f), (-300f, -300f, 1200f, 90f, -80f), (350f, -200f, 1100f, 45f, -70f), (-500f, -500f, 900f, 60f, -50f), (-900f, 100f, 600f, 10f, -30f) })
                {
                    Look(x, y, g0 + z, yaw, pitch); await Frames(3);
                    Vector3 ft0, tb0;
                    if (goal != null) { ft0 = BoxBottom(goal); tb0 = ft0 + new Vector3(0, 0, 100); }
                    else { var pl = SelectedPool; var pi = InfoOf(pl); ft0 = pl.Position with { Z = (float)pi.Floor }; tb0 = pl.Position with { Z = (float)PoolLevel(pl) }; }
                    string gw = OffAxis(ft0, tb0); if (gw != "") lean += $" {pitch}:{gw}";
                    await Shot($"{(kind == 0 ? "gauge" : "goal")}{-pitch:0}");
                }
                Check($"a {(kind == 0 ? "pool" : "goal")}'s gauge stands along the world's Z axis", lean == "", lean);
            }
            _waterPool = false;

            // ---- 4b: a held piece stays at arm's length when looking down
            await Clear();
            var hb = Put("floor", 0, 500); hb.Position = hb.Position with { Z = g0 + 1200 }; _objects.Rebuild();
            Look(0, 0, g0 + 1200, 90, 0); await Frames(4);
            SetTool(Tool.Move); _objects.SetSelection(new[] { hb }); _test.LeftHeld = true; _aimOverride = mid;
            StartMove(mid); UpdateMove(); string held = "";
            float worst = 0;
            for (int i = 1; i <= 80; i++)
            {
                Look(0, 0, g0 + 1200, 90, -i); InvalidateAim(); await Frames(1); UpdateMove();
                float far = (hb.Position - new Vector3(0, 0, g0 + 1200)).Length(); worst = Mathf.Max(worst, far);
                if (i % 20 == 0) held += $" {i}: {hb.Position.Z - g0:0} up, {far:0} away;";
            }
            Check("a held floor stays at arm's length when looking down", worst < 700, held);
            EndMove(); _test.LeftHeld = null;

            // the same with a slab lying up on two walls: it sinks as far as the view, the ground behind it does not pull it down
            await Clear(); Put("wall", 0, 450); Put("wall", 0, 750); var lid = Put("floor", 0, 600); lid.Position = lid.Position with { Z = g0 + 300 + lid.HalfHeightUu() }; _objects.Rebuild();
            Look(0, -100, g0 + 600, 90, -25); await Frames(4); SetTool(Tool.Move); _objects.SetSelection(new[] { lid });
            _camera.Set(_camera.GlobalPosition, WorldCoords.YawFromUnreal(90), Mathf.DegToRad(-27)); await Frames(2);
            _test.LeftHeld = true; _aimOverride = mid; StartMove(mid); UpdateMove(); float drop = 0, before = lid.Position.Z; string sank = "";
            for (int i = 27; i <= 60; i++)
            {
                Look(0, -100, g0 + 600, 90, -i); InvalidateAim(); await Frames(1); UpdateMove();
                drop = Mathf.Max(drop, before - lid.Position.Z); before = lid.Position.Z; if (i % 8 == 0) sank += $" {i}: {lid.Position.Z - g0:0};";
            }
            Check("a slab lifted off two walls sinks slowly, no drop to the ground", drop < 90 /* 29; more when a busy machine makes a long frame; it was 242 */, $"biggest step {drop:0} cm,{sank}");
            Look(0, -100, g0 + 600, 90, -27); InvalidateAim(); await Frames(1); for (int i = 0; i < 20; i++) UpdateMove();
            EndMove(); _test.LeftHeld = null;

            // a view due north from a whole metre looks along a seam of the landscape's grid: still the grass, not the slab under it
            await Clear(); _landscape.Load(1); await Frames(4); int under = 0;
            foreach (int x in new[] { -300, 0, 300, 600 }) for (int down = 20; down < 80; down += 4)
            { Look(x, -400, -3140 + 600, 90, -down); InvalidateAim(); if (AimHits(mid) is { Count: > 0 } hs && Mathf.Abs(hs[^1].Position.Y + 31.4f) > 0.02f) under++; }
            _landscape.Load(0); await Frames(4);
            Check("the crosshair finds the grass along the grid's seams", under == 0, $"{under} of 60 went through");

            // ---- 5a: a room stretched with Ctrl on one side keeps its corners after letting go
            foreach (float turn in new[] { 0f, 30f })
                for (int axis = 0; axis < 2; axis++)
                {
                    await Clear(); _snap = true;
                    PlacedObject W(double x, double y, float len, float yaw)
                    {
                        var v = Turned(new Vector3((float)x, (float)y, 0), 0, turn);
                        var w = Put("wall", v.X, v.Y + 900, yaw + turn); w.Size = new Vector3(len, 60, 300); return w;
                    }
                    var room = new[] { W(0, 270, 600, 0), W(0, -270, 600, 0), W(270, 0, 480, 90), W(-270, 0, 480, 90) };
                    _objects.Rebuild(); Look(-500, 200, g0 + 1100, 60, -45); _objects.SetSelection(room); SetTool(Tool.Scale); _aimOverride = new Vector2(5, 5); await Frames(4);
                    _hotHandle = _handles.FindIndex(h => h.Axis == axis);
                    if (!StartGizmoDrag()) { Check($"room stretched, axis {axis}", false, "the drag did not start"); continue; }
                    _stretchDrag = true;
                    for (int i = 0; i < 12; i++) FeedGizmoDrag(_dragDir * 100 / 12 / Mathf.Max(1e-6f, _dragDir.Length()) * _dragDir.Length());
                    (float A, float B, string T) Corners()
                    {
                        var c = room.Aggregate(Vector3.Zero, (a, w) => a + w.Position) / 4; Vector3 L(int i) => Turned(room[i].Position - c, 0, -turn);
                        return (L(0).Y - room[0].Size.Y / 2 - room[2].Size.X / 2, room[0].Size.X / 2 - (L(2).X + room[2].Size.Y / 2), string.Join(" ", room.Select(w => $"{w.Size.X:0}x{w.Size.Y:0}")));
                    }
                    var during = Corners(); EndGizmoDrag(); var after = Corners(); await Frames();
                    if (turn == 0 && axis == 0) await Shot("room_ctrl");
                    Check($"room stretched with Ctrl ({turn:0} degrees, axis {axis}): the same after letting go, corners closed",
                          Mathf.Abs(after.A) < 1 && Mathf.Abs(after.B) < 1 && after.T == during.T && room.All(w => Mathf.Abs(w.Size.Y - 60) < 0.1f),
                          $"during {during.A:0.0} {during.B:0.0} [{during.T}], after {after.A:0.0} {after.B:0.0} [{after.T}]");
                }
            _aimOverride = mid;
            // ---- 4c: the wheel says the angle
            await Clear();
            Hold(Prefabs.Get("wall")); Look(0, -300, g0 + 400, 90, -30); await Frames(4); _followYaw = null; _template.Yaw = 0; OnWheel(1); OnWheel(1); await Frames(2);
            string held30 = _crosshair.Hint; await Shot("turn_hint"); SetTool(Tool.Select);
            var tw = Put("wall", 0, 600); _objects.Rebuild(); _objects.SetSelection(new[] { tw }); SetTool(Tool.Rotate); await Frames(3); OnWheel(1); await Frames(2);
            Check("turning shows the degrees", held30.Contains("30°") && _crosshair.Hint.Contains("15°"), $"'{held30}' '{_crosshair.Hint}'");

            // ---- 3a, 7a: no Spout, a stronger source; an older pushed one can be put right
            await Clear();
            var src = Put("water_source", 0, 600); _objects.Rebuild(); _objects.SetSelection(new[] { src }); OpenObjectSettings(); await Frames();
            var ready = _propsDialog.FindChildren("*", "", true, false).OfType<StreamPreset>().ToList(); await Shot("source_window");
            string names = string.Join(" ", ready.Select(b => b.Title));
            ready.Last().EmitSignal(BaseButton.SignalName.Pressed); await Frames(); double strong = src.Settings["Intensity"];
            bool push0 = _propsDialog.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == "Push forward" && l.IsVisibleInTree());
            src.Settings["VelocityX"] = 100; UpdateProps(); await Frames();
            bool push1 = _propsDialog.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == "Push forward" && l.IsVisibleInTree());
            ready = _propsDialog.FindChildren("*", "", true, false).OfType<StreamPreset>().Where(b => b.IsVisibleInTree()).ToList(); ready[1].EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            Check("sources: Torrent instead of Spout, a push only shows where there is one, a strength takes it out",
                  names == "Trickle Steady Strong Torrent" && strong == 18 && !push0 && push1 && src.Settings["VelocityX"] == 0, $"{names}, {strong}, push {push0} {push1} {src.Settings["VelocityX"]}");
            _propsDialog.Hide();

            // ---- 0b: "+" makes a folder, with levels or empty; L: the note comes once
            string root = System.IO.Path.Combine(dir, $"levels{System.Environment.ProcessId}"); string wasDir = Settings.ProjectsDirRunOverride; bool wasSeen = Settings.ImportNoticeSeen;
            Settings.ProjectsDirRunOverride = root;
            try
            {
                foreach (var t in new[] { "Harbour", "Farm" }) LevelProject.Create(root, t, "", 0).Save(0);
                var list = new BrowserScreen(_app); _ui.AddChild(list); await Frames();
                async Task Make(string name, string level)
                {
                    list.FindChildren("*", "Button", true, false).OfType<Button>().First(b => b.IsVisibleInTree() && b.Text.StartsWith("+")).EmitSignal(BaseButton.SignalName.Pressed); await Frames();
                    var d = list.GetChildren().OfType<ConfirmationDialog>().Last(x => !x.IsQueuedForDeletion()); var ed = d.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().First();
                    ed.Text = name; ed.EmitSignal(LineEdit.SignalName.TextChanged, name);
                    if (level != null) d.FindChildren("*", "CheckBox", true, false).OfType<CheckBox>().First(b => b.Text.StartsWith(level)).ButtonPressed = true;
                    if (level != null) await Shot("new_folder");
                    d.EmitSignal(AcceptDialog.SignalName.Confirmed); await Frames();
                }
                await Make("Sea", "Harbour"); string sea = string.Join(",", list.ShownTitles());
                await Make("Empty", null); string none = string.Join(",", list.ShownTitles()); await Shot("empty_folder");
                list.QueueFree(); list = new BrowserScreen(_app); _ui.AddChild(list); await Frames();
                var chips = list.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.HasMeta("folder")).Select(b => b.GetMeta("folder").AsString()).ToList();
                Check("levels: + makes a folder, with a level in it or empty, and it stays", sea == "Harbour" && none == "" && string.Join(",", chips) == "*,Empty,Sea", $"'{sea}' '{none}' {string.Join(",", chips)}");
                list.QueueFree(); await Frames();
                Settings.ImportNoticeSeen = false; int notes = 0;
                for (int i = 0; i < 2; i++)
                {
                    var im = new ImportPanel(_app); _ui.AddChild(im); im.PopupCentered(); await Frames(4);
                    notes += im.FindChildren("*", "AcceptDialog", true, false).OfType<AcceptDialog>().Count(x => x.Title == "Other people's work"); if (i == 0) await Shot("import_note");
                    im.QueueFree(); await Frames();
                }
                Check("import: the note about other people's work comes once", notes == 1 && Settings.ImportNoticeSeen, $"{notes}");
            }
            finally { Settings.ProjectsDirRunOverride = wasDir; Settings.ImportNoticeSeen = wasSeen; }
        }
        catch (Exception e) { Check("no exception", false, e.ToString()); }
        GD.Print($"round6: {fails} failed");
        GetTree().Quit(fails > 0 ? 1 : 0);
    }
}
