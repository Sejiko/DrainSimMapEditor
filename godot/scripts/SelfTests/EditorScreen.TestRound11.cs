using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round11 dir`: a pool against a slope goes up to its walls, the pool search on big areas is quick, the dotted
/// walking border.</summary>
public partial class EditorScreen
{
    async void TestRound11AndQuit(string dir)
    {
        int fails = 0; double longest = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        System.IO.Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png")); }
        void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
        try
        {
            await Frames(5);
            _focusLost = false; _snap = false; _test.PreviewSync = true;
            var mid = GetViewport().GetVisibleRect().Size / 2; _aimOverride = mid;
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            PlacedObject Put(string id, float x, float y, float z, Vector3 size)
            {
                var o = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero); o.Size = size;
                o.Position = new(x, y, g0 + z + o.HalfHeightUu()); _objects.Objects.Add(o); return o;
            }
            void Room(float half, float high, float gap = 0)
            {   // walls all round, standing on the ground, with an opening in the one at +x
                Put("wall", 0, half, 0, new(2 * half + 60, 60, high)); Put("wall", 0, -half, 0, new(2 * half + 60, 60, high)); Put("wall", -half, 0, 0, new(60, 2 * half, high));
                if (gap == 0) { Put("wall", half, 0, 0, new(60, 2 * half, high)); return; }
                float len = half - gap / 2; Put("wall", half, gap / 2 + len / 2, 0, new(60, len, high)); Put("wall", half, -gap / 2 - len / 2, 0, new(60, len, high));
            }
            async Task Clear() { _objects.SetSelection(Array.Empty<PlacedObject>()); _objects.Objects.Clear(); _dirt.Clear(); _water.Bodies.Clear(); _water.Rebuild(); _objects.Rebuild(); SetTool(Tool.Select); await Frames(); }

            // ---- the pool search as the preview runs it (over a fresh copy of the dirt), on big areas
            (WaterFill.Result R, double Ms, double First) Time(double deep)
            {
                double best = double.MaxValue, first = 0; WaterFill.Result r = null;
                for (int i = 0; i < 3; i++)
                {
                    var d = _dirt.Snapshot(); var sw = System.Diagnostics.Stopwatch.StartNew();
                    r = WaterFill.PoolToRim(Blockers, _water.GroundOver(d), new Vector2I(3, 3), g0, g0 + deep, PoolCap);
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds); if (i == 0) first = sw.Elapsed.TotalMilliseconds; d.Free();
                }
                return (r, best, first);
            }
            string Say((WaterFill.Result R, double Ms, double First) t) => $"{t.First:0} ms, then {t.Ms:0} ms, {t.R.Cells} cells, leaks {t.R.Leaks}, gap {t.R.Out?.GapM ?? 0:0.00}, level {t.R.Level - g0:0}";
            async Task Pillars() { for (int x = -4; x <= 4; x++) for (int y = -4; y <= 4; y++) Put("wall", x * 600 + 300, y * 600 + 300, 0, new(405, 60, 300)); _objects.Rebuild(); await Frames(); }
            Room(4500, 300); await Pillars(); var closed = Time(100); GD.Print("big closed basin: " + Say(closed));
            var over = Time(500); GD.Print("the same, deeper than its walls: " + Say(over));
            await Clear(); Room(4500, 300, 150); await Pillars(); var gap = Time(100); GD.Print("the same with a gap: " + Say(gap));
            await Clear(); await Pillars(); var open = Time(100); GD.Print("open ground: " + Say(open));
            Check("big basin: the answers", !closed.R.Leaks && closed.R.Cells > 340000 && !over.R.Leaks && Math.Abs(over.R.Level - g0 - 300) < 1 && gap.R.Leaks && gap.R.Out is { GapM: > 1.2 and < 1.8 } && open.R.Leaks && open.R.Out is not { GapM: > 0 });
            Check("big basin: quick", new[] { closed, over, gap, open }.All(t => t.First < 700), string.Join(", ", new[] { closed, over, gap, open }.Select(t => $"{t.First:0}")));

            // ---- the same by hand: aim, click, select, raise, with the longest frame on the way
            await Clear(); Room(4500, 300); await Pillars(); _test.PreviewSync = false;
            async Task<string> Step(string what, Action act, Func<bool> done)
            {
                double worst = 0; var all = System.Diagnostics.Stopwatch.StartNew(); var one = System.Diagnostics.Stopwatch.StartNew();
                act(); int n = 0;
                do { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); worst = Math.Max(worst, one.Elapsed.TotalMilliseconds); one.Restart(); n++; } while (n < 400 && (!done() || n < 5));
                longest = Math.Max(longest, worst);
                return $"{what} {all.ElapsedMilliseconds} ms (frame {worst:0} ms{(done() ? "" : ", NOT DONE")})";
            }
            GD.Print("idle: " + await Step("", () => { }, () => true)); longest = 0;
            Look(new(-300, -900, g0 + 600), new(0, 0, g0)); await Frames();
            _waterPool = true; _waterDepth = 100; var steps = new System.Collections.Generic.List<string>();
            steps.Add(await Step("aim", () => SetTool(Tool.Water), () => _fillPreviewAt != null && _poolPreview != null));
            steps.Add(await Step("click", () => FillWater(_fillPreviewAt.Value, _poolPreview), () => _water.Bodies.Count > 0));
            await Frames(20);
            steps.Add(await Step("select", () => { SetTool(Tool.Select); SelectPool(_water.Bodies[0]); }, () => SelectedPool != null));
            var big = SelectedPool; steps.Add(await Step("raise", () => { Remember(); RefillPool(big, g0 + 250); _water.RebuildSoon(); ObjectsChanged(); }, () => Math.Abs(_water.Bodies[0].Level - g0 - 250) < 1));
            Check("big basin by hand: no long stop", longest < 700 && !steps.Any(t => t.Contains("NOT DONE")), string.Join(", ", steps));
            _test.PreviewSync = true;

            // ---- a pool against a slope (NewLevel, 2026-12-25: "holds at least 0.56 m", its walls were 2.8 m high)
            await Clear(); Room(900, 300);
            for (int i = 0; i < 20; i++) _dirt.Add(new DirtAreas.Area(5 + i, -40, 5 + i, 40, 10 + i * 12, Solid: true, Column: true));
            _objects.Rebuild(); await Frames();
            var room = WaterFill.PoolToRim(Blockers, _water.Ground, new Vector2I(-20, 0), g0, g0 + 50, PoolCap);
            _water.Bodies.AddRange(room.Rects.Select(b => b with { Pool = true, Group = 1 })); _water.Rebuild(); await Frames();
            var (spill, found, _) = FindSpill(_water.Bodies.ToList(), g0 + 50);
            Check("a pool against a slope overflows at its walls", found && Math.Abs(spill - 4 - g0 - 300) < 1, $"{spill - 4 - g0:0.0} cm, found {found}");

            // ---- the walking border: 73 m from the middle, rounded corners, not in pictures
            await Clear();
            var line = DirtAreas.WalkLine(130).ToList(); var walk = FindChildren("WalkBorder", "MeshInstance3D", true, false).OfType<MeshInstance3D>().FirstOrDefault();
            double Round(double x, double y) { double qx = Math.Abs(x) - 6900, qy = Math.Abs(y) - 6900; return Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) + Math.Min(Math.Max(qx, qy), 0) - 400; }
            Check("walking border: on the game's walls all the way round", line.Count > 430 && line.All(q => Math.Abs(Round(q.X, q.Y)) < 0.1) && line.Any(q => q.X > 7299) && line.Any(q => q.X < -7299) && line.Any(q => q.Y > 7299) && line.Any(q => q.Y < -7299), $"{line.Count} dashes");
            Check("walking border: drawn, for the editor only", walk != null && walk.IsVisibleInTree() && walk.Layers == DirtAreas.EditorOnlyLayer);
            Put("wall", 7400, -600, 0, new(60, 405, 300)); Put("wall", 7100, 700, 0, new(60, 405, 300)); _objects.Rebuild();
            _aimOverride = null; Look(new(6300, -1500, g0 + 500), new(7400, 300, g0)); await Frames(); await Shot("walk_line");
            Look(new(5900, 5900, g0 + 700), new(7300, 7300, g0)); await Frames(); await Shot("walk_corner");
        }
        catch (Exception e) { GD.Print("FAIL exception " + e); fails++; }
        GD.Print($"round11: {fails} failed");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
