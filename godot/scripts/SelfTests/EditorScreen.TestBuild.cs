using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-build DIR` (temporary level): toolbelt clicks, grab-point moving, Move arrows on a turned piece,
/// zoop on any axis and face snapping. Prints PASS / FAIL, saves screenshots.</summary>
public partial class EditorScreen
{
    /// <summary>Runs the build test; a crash prints it and still quits (a crashed test left its window hanging open).</summary>
    async void TestBuildAndQuit(string dir)
    {
        try { await TestBuildBody(dir); }
        catch (Exception e) { GD.PrintErr(e.ToString()); GD.Print("BUILD CRASHED"); GetTree().Quit(1); }
    }

    async Task TestBuildBody(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        int fails = 0; _test.ZoopNow = true;   // rows at once (the hold time is tested in --test-pipe)
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Shot(string name)
        {
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, name + ".png"));
        }
        async Task Wait(double s) { ulong end = Time.GetTicksMsec() + (ulong)(s * 1000); while (Time.GetTicksMsec() < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        var centre = GetViewport().GetVisibleRect().Size / 2;
        _aimOverride = centre; _focusLost = false;
        _test.LeftHeld = true;
        await Frames(5);
        _objects.Objects.Clear(); _water.Bodies.Clear(); _objects.Rebuild();
        double G0 = GroundAt(0, 0);
        void Key(Key k, bool down) => _Input(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });

        // toolbelt: held, a slip near the middle and letting go picks nothing; a quick tap picks nothing either; pointing at a
        // tool and letting go picks it; a click picks it too
        SetTool(Tool.Select);
        _test.LeftHeld = false;   // no button held: Q opens the ring
        Key(Godot.Key.Q, true); _wheel.Feed(new Vector2(0, -20)); await Wait(0.4); Key(Godot.Key.Q, false); await Wait(0.15);
        Check("toolbelt: letting go of Q in the middle circle runs nothing", !_wheel.Visible && _tool == Tool.Select, $"open {_wheel.Visible}, tool {_tool}");
        Key(Godot.Key.Q, true); Key(Godot.Key.Q, false); await Wait(0.15);
        Check("toolbelt: a quick tap opens and closes it, nothing changes", !_wheel.Visible && _tool == Tool.Select, $"open {_wheel.Visible}, tool {_tool}");
        int moveIdx = Array.IndexOf(WheelTools, "Move");
        float ang = -Mathf.Pi / 2 + moveIdx * Mathf.Tau / WheelTools.Length;
        Key(Godot.Key.Q, true); _wheel.Feed(new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 80); Key(Godot.Key.Q, false); await Wait(0.15);
        Check("toolbelt: pointing at Move and letting go picks it", !_wheel.Visible && _tool == Tool.Move, $"tool {_tool}");
        SetTool(Tool.Select);
        Key(Godot.Key.Q, true); _wheel.Feed(new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 100);
        _Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
        Check("toolbelt: a click picks the hovered tool", !_wheel.Visible && _tool == Tool.Move, $"tool {_tool}, hovered {_wheel.Hovered}");
        Key(Godot.Key.Q, false);
        _test.LeftHeld = true;

        // round 3, 7: a grabbed piece does not jump, then stands on the floor where the crosshair points; against a wall it
        // touches it; the sky and the wheel hold it in the air
        var blk = PutAt("wall", 1000, 0); blk.Position = new Vector3(1000, 0, blk.Position.Z);
        _objects.Rebuild(); await Frames();
        float wallZ0 = blk.Position.Z;
        var topPt = blk.Position + blk.TurnedOffset();
        Look(1000, -700, G0 + 300, 90, -15); await Frames();
        bool snapWas = _snap; _snap = false;   // Snap moves it onto the grid, away from the exact crosshair point
        _aimOverride = Screen(topPt);
        StartMove(_aimOverride.Value); UpdateMove();
        var still = blk.Position;
        Check("move: no jump when grabbed", (still - new Vector3(1000, 0, wallZ0)).Length() < 8, $"{still}");
        float jump = 0; var last = blk.Position;
        for (int i = 1; i <= 40; i++)
        {   // the crosshair glides over the floor to another spot
            var g1 = new Vector3(1000 + 12 * i, 700 - 14 * i, (float)G0);   // (within the arm, 1.6 times as far as it was grabbed)
            _aimOverride = Screen(g1); UpdateMove();
            if (i > 1) jump = Mathf.Max(jump, (blk.Position - last).Length()); last = blk.Position;
        }
        Check("move: it stands on the floor at the crosshair", new Vector2(blk.Position.X - 1480, blk.Position.Y - 140).Length() < 3 && Mathf.Abs(blk.Position.Z - wallZ0) < 1 && jump < 120,
              $"at {blk.Position.X:0},{blk.Position.Y:0}, z {blk.Position.Z - wallZ0:0.0} cm from the start, largest step {jump:0} cm");
        // looking up over the horizon: lifted at its distance
        _aimOverride = Screen(blk.Position + new Vector3(0, 0, 450)); await Frames(1); UpdateMove();
        var inAir = blk.Position;
        _aimOverride += new Vector2(0, -200); UpdateMove();
        Check("move: looking up at the sky lifts it", blk.Position.Z - inAir.Z > 40 && Mathf.Abs(blk.Position.Z - wallZ0) > 40, $"rose {blk.Position.Z - inAir.Z:0} cm, {blk.Position.Z - wallZ0:0} over the floor");
        // the wheel pushes it away, and it stays held at that distance when the crosshair is on the floor again
        var camNow = CameraUu(); float Away() => new Vector2(blk.Position.X - camNow.X, blk.Position.Y - camNow.Y).Length();
        float d0 = Away(); OnWheel(1); OnWheel(1); UpdateMove(); float d1 = Away();
        Check("move: the wheel pushes it further away", d1 > d0 * 1.1f, $"{d0:0} -> {d1:0} uu");
        EndMove();
        {   // aimed at a wall's side: beside it, touching, on the floor
            _objects.Objects.Clear();
            var stand = PutAt("wall", 1000, 450); var box = PutAt("crate_pile", 300, 0); _objects.Rebuild(); await Frames(2);
            Look(700, -700, G0 + 250, 70, -10); await Frames(2);
            _aimOverride = Screen(box.Position + box.TurnedOffset()); StartMove(_aimOverride.Value); UpdateMove();
            var side = stand.Position + stand.TurnedOffset() - stand.UnrealAxes().Y * stand.Size.Y / 2;
            _aimOverride = Screen(side); await Frames(1); UpdateMove();
            var (_, wy, _) = stand.UnrealAxes();
            float gap = Mathf.Abs((Centre(box) - Centre(stand)).Dot(wy)) - stand.Size.Y / 2 - HalfExtentAlong(box, wy);
            Check("move: aimed at a wall it stands beside it, touching", gap is > -1 and < 3 && Mathf.Abs(box.Position.Z - box.HalfHeightUu() - (float)G0) < 3, $"gap {gap:0.0} cm, bottom {box.Position.Z - box.HalfHeightUu() - G0:0.0} cm over the floor");
            // a right click puts it back
            var was = _moveStart[box]; ToolClick(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true });
            Check("move: a right click while dragging puts it back", !_moving && _objects.Objects.Any(o => o.PrefabId == "crate_pile" && o.Position.IsEqualApprox(was)) && _redo.Count == 0, _status.Text);
        }
        // a floating wall comes down onto the floor once the crosshair is on it nearer than the hand (playtest 2: farther away it stays in the air)
        {
            _objects.Objects.Clear();
            var fl = PutAt("wall", 1000, 0); fl.Position = new Vector3(1000, 0, fl.Position.Z + 300); _objects.Rebuild(); await Frames(2);
            float groundZ = fl.Position.Z - 300;
            Look(1000, -700, G0 + 450, 90, 5); await Frames(2);
            _aimOverride = Screen(fl.Position + fl.TurnedOffset());
            StartMove(_aimOverride.Value); UpdateMove();
            float lowest = float.MaxValue;
            for (int i = 0; i <= 17; i++) { _aimOverride = Screen(new Vector3(1000 + 30 * i, 1500 - 100 * i, (float)G0)); await Frames(1); UpdateMove(); lowest = Mathf.Min(lowest, fl.Position.Z); }
            Check("move: a floating wall comes down onto the floor (never below)", Mathf.Abs(fl.Position.Z - groundZ) < 2 && lowest > groundZ - 2, $"{fl.Position.Z - groundZ:0.0} cm over the floor, lowest {lowest - groundZ:0.0}");
            EndMove();
        }
        _snap = snapWas;

        // arrows with Snap: a building piece lands with its edges on the water grid, a prop on the 0.5 m grid (props moved
        // in 0.5 m steps from an off-grid start)
        foreach (var pid in new[] { "block", "cone" })
        {
            _objects.Objects.Clear();
            var ab = PutAt(pid, 1013, 377); ab.Position = new Vector3(1013, 377, ab.Position.Z); _objects.Rebuild(); await Frames();
            bool sw0 = _snap; _snap = true;
            _objects.SetSelection(new[] { ab }); SetTool(Tool.Move);
            Look(1013, -300, G0 + 300, 90, -20); await Frames(2);
            UpdateGizmo();
            int xi = _handles.FindIndex(h => h.Axis == 0);
            _hotHandle = xi; _aimOverride = _handles[xi].Screen[1];
            bool started = StartGizmoDrag();
            FeedGizmoDrag(_dragDir * 137);
            float x = ab.Position.X;
            float x0 = x - ab.Size.X / 2;   // a piece's edge on the water grid (its length need not be whole steps)
            bool onGrid = pid == "block" ? Mathf.Abs(x0 - Mathf.Snapped(x0, WaterGrid)) < 0.5f : Mathf.Abs(x - Mathf.Snapped(x, WaterGrid)) < 0.5f;
            EndGizmoDrag(); _snap = sw0;
            Check($"move: an arrow drag with Snap puts the {pid} on its grid ({("water grid")})", started && onGrid && Mathf.Abs(x - 1013) > 40,
                  $"started {started}, x {x:0.0}");
            _aimOverride = centre;
        }

        // Dirt area: like the water box, the far corner follows the crosshair at most 5 m ahead (also aiming at the sky)
        {
            _objects.Objects.Clear(); _objects.Rebuild();
            SetTool(Tool.Dirt);
            int areas0 = _dirt.Areas.Count;
            for (int attempt = 0; attempt < 3 && _dirt.Areas.Count == areas0; attempt++)
            {   // up to 3 tries: with 12 test windows at once a frame can be missed between press and release
                Look(0, -1200, G0 + 250, 90, -60); await Frames(3);
                var startPt = new Vector3(0, -1080, (float)G0);   // just in front of the feet
                _aimOverride = Screen(startPt);
                _test.LeftHeld = true;   // the button stays down while looking up (the sweep ends early otherwise)
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
                await Frames(2);   // the sweep starts on the next frame
                Look(0, -1200, G0 + 250, 90, 25); await Frames(3);   // looking up at the sky
                _aimOverride = centre; await Frames(2);
                _test.LeftHeld = false;
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = centre });
                await Frames(2); _test.LeftHeld = null;
            }
            var a = _dirt.Areas.Count > areas0 ? _dirt.Areas[^1] : default;
            int along = a.Y1 - a.Y0 + 1;
            Check("dirt: released while aiming at the sky, the area reaches towards the crosshair (5 m ahead), not one column",
                  _dirt.Areas.Count == areas0 + 1 && along >= 6, $"areas {areas0} -> {_dirt.Areas.Count}, area {a.X0},{a.Y0} .. {a.X1},{a.Y1}");
            _aimOverride = centre;
            SetTool(Tool.Select);
        }

        // Dirt area: aimed ground 20 m away is the far corner (reach 40 m, was 5 m)
        {
            SetTool(Tool.Dirt);
            Look(300, -1200, G0 + 250, 90, -30); await Frames(3);   // beside the previous test's tall strip at x = 0
            int areas0 = _dirt.Areas.Count;
            _aimOverride = Screen(new Vector3(300, -1080, (float)G0));
            _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
            await Frames(2);
            _aimOverride = Screen(new Vector3(300, 920, (float)G0));
            _UnhandledInput(new InputEventMouseMotion { Position = _aimOverride.Value }); await Frames(2);
            _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _aimOverride.Value });
            await Frames(2);
            var a = _dirt.Areas.Count > areas0 ? _dirt.Areas[^1] : default;
            float alongM = (a.Y1 - a.Y0 + 1) * 0.3f;
            Check("dirt: a sweep to ground 20 m away reaches it", _dirt.Areas.Count == areas0 + 1 && alongM >= 19, $"{alongM:0.0} m, area {a.X0},{a.Y0} .. {a.X1},{a.Y1}");
            _aimOverride = centre;
            SetTool(Tool.Select);
        }

        // Dirt area: flying up while sweeping raises the dirt to the far corner's height (like water)
        {
            SetTool(Tool.Dirt);
            Look(2000, -1200, G0 + 250, 90, -60); await Frames(3);
            int areas0 = _dirt.Areas.Count;
            _aimOverride = Screen(new Vector3(2000, -1080, (float)G0));
            _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
            Look(2000, -1200, G0 + 550, 90, 0); await Frames(3);   // 3 m higher, looking straight ahead
            _aimOverride = centre; await Frames(2);
            _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = centre });
            await Frames(2);
            var a = _dirt.Areas.Count > areas0 ? _dirt.Areas[^1] : default;
            double raise = double.IsNaN(a.Raise) ? _dirt.RaiseUu : a.Raise;
            Check("dirt: flying up while sweeping raises it to the corner's height", _dirt.Areas.Count == areas0 + 1 && raise > 400,
                  $"raise {raise:0} uu (default {_dirt.RaiseUu:0})");
            _aimOverride = centre;
            // released while looking at ground about 12 m away
            {
                int n0 = _dirt.Areas.Count;
                Look(3000, -1200, G0 + 250, 90, -60); await Frames(3);
                _aimOverride = Screen(new Vector3(3000, -1080, (float)G0));
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
                Look(3000, -1200, G0 + 250, 90, -12); await Frames(3);   // ground about 12 m ahead
                _aimOverride = centre; await Frames(2);
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = centre });
                await Frames(2);
                var fa = _dirt.Areas.Count > n0 ? _dirt.Areas[^1] : default;
                double fr = double.IsNaN(fa.Raise) ? _dirt.RaiseUu : fa.Raise;
                // 1.1 (2026-12-15): ground within the dirt reach (40 m) is the corner, at the normal height (the wheel raises it)
                float farM = (fa.Y1 - fa.Y0 + 1) * 0.3f;
                Check("dirt: looking at ground 12 m ahead while sweeping reaches it (dirt reach)", _dirt.Areas.Count == n0 + 1 && farM >= 9 && fr > 0,
                      $"{farM:0.0} m, raise {fr:0} uu");
            }
            // the wheel while sweeping sets the height: 4 steps up from 0.5 m = 2.5 m
            {
                int n1 = _dirt.Areas.Count;
                Look(4000, -1200, G0 + 250, 90, -60); await Frames(3);
                _aimOverride = Screen(new Vector3(4000, -1080, (float)G0));
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
                _aimOverride = Screen(new Vector3(4200, -900, (float)G0)); await Frames(2);
                for (int i = 0; i < 4; i++) OnWheel(1);
                await Frames(2);
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _aimOverride.Value });
                await Frames(2);
                var wa = _dirt.Areas.Count > n1 ? _dirt.Areas[^1] : default;
                Check("dirt: the wheel while sweeping sets the height (4 steps: 2.5 m)", _dirt.Areas.Count == n1 + 1 && Math.Abs(wa.Raise - 250) < 1,
                      $"raise {wa.Raise:0} uu, tool {_tool}");
            }
            _aimOverride = centre; SetTool(Tool.Select);
            // the sphere brush: holding still keeps painting and builds up; + / - change its size
            {
                SetTool(Tool.DirtSphere);
                Look(3500, -1200, G0 + 300, 90, -50); await Frames(3);
                _aimOverride = Screen(new Vector3(3500, -900, (float)G0));
                double r0 = _sphereRadius;
                _UnhandledInput(new InputEventKey { Keycode = Godot.Key.Plus, PhysicalKeycode = Godot.Key.Plus, Pressed = true });
                bool bigger = _sphereRadius == r0 + 1;
                _UnhandledInput(new InputEventKey { Keycode = Godot.Key.Minus, PhysicalKeycode = Godot.Key.Minus, Pressed = true });
                bool back = _sphereRadius == r0;
                int n0 = _dirt.Spheres.Count;
                _test.LeftHeld = true;
                PlaceDirtSphere();
                await ToSignal(GetTree().CreateTimer(1.4), SceneTreeTimer.SignalName.Timeout);
                _test.LeftHeld = false; UpdateSphereStroke(); await Frames(2);   // let go: the stroke is placed
                _test.LeftHeld = true;   // back to this test's default (the zoop checks need it)
                var made = _dirt.Spheres.Skip(n0).ToList();
                double rise = made.Count > 1 ? made.Max(s => s.Z) - made[0].Z : 0;
                Check("dirt sphere: + / - change the size; a press held in place stays one ball (the wheel sets the height)", bigger && back && made.Count == 1 && rise == 0,
                      $"size {(bigger ? "ok" : "no")} / {(back ? "ok" : "no")}, {made.Count} spheres, top rose {rise:0.0} voxels");
                _aimOverride = centre;
            }
            // the block: swept like an area, rises when you fly up, straight sides (Column)
            {
                SetTool(Tool.DirtColumn);
                Look(5000, -1200, G0 + 250, 90, -60); await Frames(3);
                int a0 = _dirt.Areas.Count;
                _aimOverride = Screen(new Vector3(5000, -1080, (float)G0));
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
                Look(5000, -1200, G0 + 550, 90, 0); await Frames(3);
                _aimOverride = centre; await Frames(2);
                _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = centre });
                await Frames(2);
                var ba = _dirt.Areas.Count > a0 ? _dirt.Areas[^1] : default;
                Check("dirt block: swept like an area, it rises when you fly up and has straight sides", _dirt.Areas.Count == a0 + 1 && ba.Column && ba.Raise > 400,
                      $"column {ba.Column}, raise {ba.Raise:0}");
                _aimOverride = centre; SetTool(Tool.Select);
            }
            // the blob (the old single-ball mode): reached with the wheel; a click puts a ball on top of the ground, B sinks it in
            {
                SetTool(Tool.DirtColumn); _UnhandledInput(new InputEventKey { Keycode = Godot.Key.R, PhysicalKeycode = Godot.Key.R, Pressed = true });
                bool reached = _tool == Tool.DirtBlob;
                // pictures of the preview: on top, then sunk in halfway
                Look(6500, -1500, G0 + 220, 90, -18); await Frames(2);
                _aimOverride = Screen(new Vector3(6500, -800, (float)G0)); await Frames(3); await Shot("blob_top");
                _ballHigh[1] = _sphereRadius * V; await Frames(3); await Shot("blob_sunk"); _ballHigh[1] = double.NaN;
                Look(6500, -1200, G0 + 300, 90, -50); await Frames(3);
                _aimOverride = Screen(new Vector3(6500, -900, (float)G0));
                double groundV = Formats.GameUnits.WorldZToVoxel(G0);
                int nb = _dirt.Spheres.Count;
                PlaceBlob(); var top = _dirt.Spheres.Count > nb ? _dirt.Spheres[^1] : default;
                _aimOverride = Screen(new Vector3(6900, -900, (float)G0));
                double r0b = _sphereRadius;
                _UnhandledInput(new InputEventKey { Keycode = Godot.Key.Plus, PhysicalKeycode = Godot.Key.Plus, Pressed = true });
                _ballHigh[1] = _sphereRadius * V;
                PlaceBlob(); var sunk = _dirt.Spheres.Count > nb + 1 ? _dirt.Spheres[^1] : default;
                _UnhandledInput(new InputEventKey { Keycode = Godot.Key.Minus, PhysicalKeycode = Godot.Key.Minus, Pressed = true });
                _ballHigh[1] = double.NaN;
                bool onTop = Math.Abs(top.Z - top.R - groundV) < top.R * 0.2, half = Math.Abs(sunk.Z - groundV) < 0.6;
                Check("dirt blob: R reaches it; a click puts a ball on top of the ground, the height sinks it in halfway, + makes it bigger",
                      reached && onTop && half && sunk.R == r0b + 1 && top.Stroke == 0,
                      $"tool {_tool}, on top: bottom {top.Z - top.R - groundV:0.00} voxels over the ground, sunk: centre {sunk.Z - groundV:0.00}, r {top.R} -> {sunk.R}");
                _aimOverride = centre; SetTool(Tool.Select);
            }
            _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());   // later checks aim over clean ground
        }

        // Paint: the hover glow on a floating wall goes away when the aim leaves it
        {
            _objects.Objects.Clear();
            var fw = PutAt("wall", 300, 300); fw.Position += new Vector3(0, 0, 300); _objects.Rebuild(); await Frames(3);
            SetTool(Tool.Paint);
            Look(300, -500, G0 + 450, 90, -5); await Frames(2);
            _aimOverride = Screen(fw.Position + fw.TurnedOffset()); for (int i = 0; i < 6; i++) await Frames(1);
            bool on = _objects.Hovered == fw && _objects.Glows(fw);
            var sky = Screen(fw.Position + fw.TurnedOffset() + new Vector3(0, 0, 900));
            _aimOverride = sky; for (int i = 0; i < 6; i++) await Frames(1);
            bool offSky = _objects.Hovered == null && !_objects.Glows(fw);
            _aimOverride = Screen(fw.Position + fw.TurnedOffset()); for (int i = 0; i < 6; i++) await Frames(1);
            _aimOverride = Screen(new Vector3(1500, 300, (float)G0)); for (int i = 0; i < 6; i++) await Frames(1);
            bool offGround = _objects.Hovered == null && !_objects.Glows(fw);
            Check("paint: a floating wall glows while aimed and stops when the aim moves to the sky or the ground", on && offSky && offGround,
                  $"on {on}, off (sky) {offSky}, off (ground) {offGround}, hovered now {_objects.Hovered?.PrefabId ?? "none"}");
            _aimOverride = centre;
        }

        // Rotate: axis lines with a small ring at each end; the rings are apart on screen and each turns its own angle
        {
            _objects.Objects.Clear();
            var rw = PutAt("wall", 400, 400); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { rw }); SetTool(Tool.Rotate);
            Look(-300, -200, G0 + 350, 40, -20); await Frames(2);
            UpdateGizmo();
            float minGap = float.MaxValue;
            for (int a = 0; a < 3; a++) for (int b = a + 1; b < 3; b++)
                foreach (var pa in _handles[a].Screen) foreach (var pb in _handles[b].Screen) minGap = Mathf.Min(minGap, pa.DistanceTo(pb));
            Check("rotate: the three rings are apart on screen", minGap > 8, $"closest {minGap:0.0} px");
            string ringTurned = ""; bool allOk = true, steady = true;
            for (int a = 0; a < 3; a++)
            {
                rw.Yaw = rw.Pitch = rw.Roll = 0; _objects.UpdateTransform(rw); UpdateGizmo();
                int hi = _handles.FindIndex(h => h.Axis == a);
                _hotHandle = hi; _aimOverride = _handles[hi].Screen[6];
                var cBefore = GizmoCentre();
                bool st = StartGizmoDrag();
                FeedGizmoDrag(_dragDir * 30);
                var axDuring = GizmoAxes(rw);
                steady &= GizmoCentre().DistanceTo(rw.Position + rw.TurnedOffset()) < 0.5f && Mathf.Abs(axDuring[1].Z) < 1e-3f && Mathf.Abs(axDuring[2].Z) < 1e-3f;
                float[] rAng = { rw.Yaw, rw.Pitch, rw.Roll };
                EndGizmoDrag();
                bool ok = st && Mathf.Abs(Mathf.Abs(rAng[a]) - 30) < 1.5f && Enumerable.Range(0, 3).Where(i => i != a).All(i => Mathf.Abs(rAng[i]) < 0.5f);
                allOk &= ok; ringTurned += $"{RotateAxisNames[a]}: {rAng[0]:0.0}/{rAng[1]:0.0}/{rAng[2]:0.0}  ";
            }
            Check("rotate: dragging each ring 30 degrees turns only its own angle by 30", allOk, ringTurned);
            Check("rotate: while turning, the gizmo stays on the centre and its pitch / roll lines stay level", steady, "");
            rw.Yaw = 0; rw.Pitch = 0; rw.Roll = 0; _objects.UpdateTransform(rw);
            var armsA = GizmoAxes(rw); rw.Yaw = 70; _objects.UpdateTransform(rw); var armsB = GizmoAxes(rw); rw.Yaw = 0; _objects.UpdateTransform(rw);
            Check("rotate: the red and green arms stay put when the object turns", Enumerable.Range(0, 3).All(k => armsA[k].DistanceTo(armsB[k]) < 1e-3f), "");
            _objects.SetSelection(Array.Empty<PlacedObject>()); _aimOverride = centre;
        }

        // the gizmo rules: one arrow per axis in the same relation from every side: red right on screen,
        // green towards the player, blue up; walking sideways past the object flips nothing; always at the centre
        {
            _objects.Objects.Clear();
            var fw2 = PutAt("wall", 400, 400); fw2.Yaw = 30; _objects.Rebuild(); await Frames();
            bool relOk = true, noFlip = true; string finfo = "";
            foreach (var tool in new[] { Tool.Move, Tool.Rotate, Tool.Scale })
            {
                SetTool(tool); _objects.SetSelection(new[] { fw2 });
                foreach (var (cx, cy) in new[] { (400.0, -300.0), (400.0, 1100.0), (-300.0, 400.0), (1100.0, 400.0) })
                {
                    double yaw = Mathf.RadToDeg(Mathf.Atan2((float)(400 - cy), (float)(400 - cx)));
                    Look(cx, cy, G0 + 250, yaw, -15); _viewFresh = true; await Frames(2);   // a click from here
                    var c0 = Screen(GizmoCentre()); var ax = GizmoAxes(fw2);
                    int ri = tool == Tool.Rotate ? 2 : 0, bi = tool == Tool.Rotate ? 0 : 2;   // Rotate: yaw (blue), pitch, roll (red)
                    var r = Screen(GizmoCentre() + ax[ri] * 100) - c0; var bl = Screen(GizmoCentre() + ax[bi] * 100) - c0;
                    var toCam = CameraUu() - GizmoCentre();
                    int gi = 1; var gr = Screen(GizmoCentre() + ax[gi] * 100) - c0;
                    // one flat arrow points right, the other towards the player (none away), blue up
                    // no flat arrow points away from the player (a little sideways slack)
                    var tc = new Vector3(toCam.X, toCam.Y, 0).Normalized();
                    bool ok = bl.Y < 0 && ax[ri].Dot(tc) > -0.25f && ax[gi].Dot(tc) > -0.25f;
                    relOk &= ok; if (!ok) finfo += $"{tool} ({cx},{cy}) red {r.X:0} blue {bl.Y:0}; ";
                    // walk 6 m to the left and to the right (same looking direction): nothing flips
                    var side = new Vector3(-Mathf.Sin(Mathf.DegToRad((float)yaw)), Mathf.Cos(Mathf.DegToRad((float)yaw)), 0) * 600;
                    foreach (var s in new[] { -1f, 1f })
                    {
                        Look(cx + side.X * s, cy + side.Y * s, G0 + 250, yaw, -15); await Frames(1);
                        var ax2 = GizmoAxes(fw2);
                        bool same = Enumerable.Range(0, 3).All(k => ax2[k].DistanceTo(ax[k]) < 1e-3f);
                        noFlip &= same; if (!same) finfo += $"{tool} flips walking {(s < 0 ? "right" : "left")} from ({cx},{cy}); ";
                    }
                }
            }
            Check("gizmos: flat arrows towards the player (none away), blue up from every side", relOk, finfo);
            Check("gizmos: walking sideways past the object flips no arrow", noFlip, finfo);
            var car = PutAt("car", 900, -600); _objects.Rebuild(); await Frames();
            bool steadyOk = true; string oinfo = "";
            foreach (var tool in new[] { Tool.Rotate, Tool.Scale })
            {
                SetTool(tool); _objects.SetSelection(new[] { car }); car.Yaw = 0; car.Size = PlacedObject.Create(car.Prefab, Vector3.Zero).Size; _objects.UpdateTransform(car);
                Look(900, -1600, G0 + 300, 90, -12); await Frames(2); UpdateGizmo();
                var c0 = GizmoCentre();
                bool atMiddle = c0.DistanceTo(car.Position + car.TurnedOffset()) < 0.5f;
                int hi = tool == Tool.Rotate ? _handles.FindIndex(h => h.Axis == 0) : _handles.FindIndex(h => h.Axis == 3);
                _hotHandle = hi; _aimOverride = _handles[hi].Screen[^1];
                bool st = StartGizmoDrag(); FeedGizmoDrag(_dragDir * (tool == Tool.Rotate ? 60 : 40));
                bool held = GizmoCentre().DistanceTo(car.Position + car.TurnedOffset()) < 0.5f;   // on the centre while dragging
                bool changed = tool == Tool.Rotate ? Mathf.Abs(car.Yaw) > 10 : car.Size.X > 1.05f * PlacedObject.Create(car.Prefab, Vector3.Zero).Size.X;
                EndGizmoDrag();
                bool ok2 = atMiddle && st && held && changed;
                steadyOk &= ok2; oinfo += $"{tool}: middle {atMiddle}, held {held}, changed {changed}; ";
            }
            Check("rotate / scale: the gizmo sits on the object's centre, also while dragging", steadyOk && car.TurnedOffset().Length() > 1, oinfo);
            _aimOverride = centre;
            _objects.SetSelection(Array.Empty<PlacedObject>());
        }

        // height magnet (PO 2026-12-19: wall tops could not be lined up): two walls on the same ground, 11.10 and 11.30 m high. Stretching the lower one's top, scaling it on both sides and moving it up land its top on the other's.
        {
            _objects.Objects.Clear();
            var wa = PutAt("wall", 400, 400); var wb = PutAt("wall", 400 + 405, 400);
            wa.Size = wa.Size with { Z = 1110 }; wb.Size = wb.Size with { Z = 1130 };   // 20 cm apart: no 15 cm step meets it
            wa.Position = wa.Position with { Z = (float)G0 + 555 }; wb.Position = wb.Position with { Z = (float)G0 + 565 };
            _objects.Rebuild(); await Frames();
            float Top(PlacedObject o) => o.Position.Z + o.Size.Z / 2;
            float Bottom(PlacedObject o) => o.Position.Z - o.Size.Z / 2;
            bool snapWasH = _snap; _snap = true;
            var startPos = wa.Position; var startSize = wa.Size;
            string res = "";
            bool ok = true;
            foreach (var (tool, ctrl, name) in new[] { (Tool.Scale, true, "stretch"), (Tool.Scale, false, "both sides"), (Tool.Move, false, "move") })
            {
                wa.Position = startPos; wa.Size = startSize; _objects.UpdateTransform(wa);
                _objects.SetSelection(new[] { wa }); SetTool(tool);
                Look(400, -1400, G0 + 900, 90, 0); await Frames(2); UpdateGizmo();
                int zi = _handles.FindIndex(h => h.Axis == 2);
                if (zi < 0) { ok = false; res += $"{name}: no up handle; "; continue; }
                _hotHandle = zi; _aimOverride = _handles[zi].Screen[1];
                if (ctrl) { Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Ctrl, PhysicalKeycode = Godot.Key.Ctrl, Pressed = true }); await Frames(1); }
                bool st = StartGizmoDrag();
                FeedGizmoDrag(_dragDir * (tool == Tool.Move ? 8 : 12));
                EndGizmoDrag();
                if (ctrl) { Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Ctrl, PhysicalKeycode = Godot.Key.Ctrl, Pressed = false }); await Frames(1); }
                bool good = st && Mathf.Abs(Top(wa) - Top(wb)) < 0.01f && (name != "stretch" || Mathf.Abs(Bottom(wa) - Bottom(wb)) < 0.01f);
                ok &= good;
                res += $"{name}: started {st}, top {Top(wa) - Top(wb):+0.00;-0.00} from the other's, bottom {Bottom(wa) - Bottom(wb):+0.00;-0.00}; ";
            }
            _snap = snapWasH;
            _objects.SetSelection(Array.Empty<PlacedObject>());
            Check("height magnet: stretching, scaling or moving a wall up puts its top on the neighbour's top", ok, res);
        }

        // Scale: the white "all sides" arm
        {
            _objects.Objects.Clear();
            var sw = PutAt("wall", 400, 400); sw.Yaw = 30; _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { sw }); SetTool(Tool.Scale);
            // the white "all sides" arm: up-left on screen; dragging it outward grows every side by the same factor
            Look(400, -300, G0 + 250, 90, -15); await Frames(2);
            UpdateGizmo();
            int wi = _handles.FindIndex(h => h.Axis == 3);
            var wseg = _handles[wi].Screen; var wv = wseg[1] - Screen(GizmoCentre());
            var size0 = sw.Size;
            _hotHandle = wi; _aimOverride = wseg[1];
            bool wst = StartGizmoDrag();
            FeedGizmoDrag(_dragDir * 60);
            var size1 = sw.Size; EndGizmoDrag();
            float fx = size1.X / size0.X, fy = size1.Y / size0.Y, fz = size1.Z / size0.Z;
            float MinAng(Vector2 v) => Enumerable.Range(0, 3).Min(k => Mathf.Abs(Mathf.RadToDeg(v.AngleTo(_handles[_handles.FindIndex(h => h.Axis == k)].Screen[1] - Screen(GizmoCentre())))));
            float apart = MinAng(wv);
            // Ctrl: stretch: the dragged side follows, the opposite side stays; with Snap the size is on the grid already while dragging
            {
                sw.Size = PlacedObject.Create(sw.Prefab, Vector3.Zero).Size; sw.Yaw = 0; sw.Pitch = 0; sw.Roll = 0; _objects.UpdateTransform(sw);
                Look(400, -300, G0 + 250, 90, -15); await Frames(2); UpdateGizmo();
                bool snapWas2 = _snap; _snap = true;
                int ri = _handles.FindIndex(h => h.Axis == 0);
                _hotHandle = ri; _aimOverride = _handles[ri].Screen[1];
                var axR = GizmoAxes(sw)[0];
                var far0 = sw.Position - axR * sw.Size.X / 2;   // the side opposite the red handle
                Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Ctrl, PhysicalKeycode = Godot.Key.Ctrl, Pressed = true }); await Frames(1);
                bool st2 = StartGizmoDrag();
                FeedGizmoDrag(_dragDir * 73);
                var far1 = sw.Position - axR * sw.Size.X / 2; float during = sw.Size.X;
                EndGizmoDrag();
                Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Ctrl, PhysicalKeycode = Godot.Key.Ctrl, Pressed = false }); await Frames(1);
                var far2 = sw.Position - axR * sw.Size.X / 2;
                float step = OnWaterGridShape(sw) ? WaterGrid : 10;
                bool onGrid = Mathf.Abs(sw.Size.X - Mathf.Snapped(sw.Size.X, step)) < 0.01f && Mathf.Abs(during - Mathf.Snapped(during, step)) < 0.01f;
                _snap = snapWas2;
                Check("scale with Ctrl: stretching keeps the opposite side; with Snap the size is on the grid while dragging", st2 && far1.DistanceTo(far0) < 0.5f && far2.DistanceTo(far0) < 0.5f
                      && Mathf.Abs(during - (size0X(sw) + 73)) <= step && onGrid, $"started {st2}, far side moved {far1.DistanceTo(far0):0.0} / {far2.DistanceTo(far0):0.0}, size {during:0.0} -> {sw.Size.X:0.0} (step {step:0.00})");
                float size0X(PlacedObject o) => PlacedObject.Create(o.Prefab, Vector3.Zero).Size.X;
                _aimOverride = centre;
            }
            Check("scale: the white arm stands apart from the three on screen, and dragging it out grows a wall's length and height, not its thickness", wst && apart > 25 && fx > 1.15f
                  && Mathf.Abs(fy - 1) < 0.01f && Mathf.Abs(fx - fz) < 0.02f, $"arm {wv.X:0},{wv.Y:0} px, {apart:0}° from the nearest handle, factors {fx:0.00}/{fy:0.00}/{fz:0.00}");
            _aimOverride = centre;
            _objects.SetSelection(Array.Empty<PlacedObject>());
        }

        // Move on a selected object aimed at its middle: the click grabs the object, not an arrow (they all start there)
        {
            _objects.Objects.Clear();
            var mb = PutAt("block", 600, 900); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { mb }); SetTool(Tool.Move);
            Look(600, 500, G0 + 300, 90, -25); await Frames();
            _aimOverride = Screen(mb.Position + mb.TurnedOffset()); UpdateGizmo();
            _Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
            _UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value });
            _test.LeftHeld = true; await ToSignal(GetTree().CreateTimer(GrabDelayMs / 1000.0 + 0.15), SceneTreeTimer.SignalName.Timeout); await Frames();   // the grab starts after a short hold
            bool grabbedObject = _moving && !GizmoDragging;
            if (_moving) EndMove(); if (GizmoDragging) EndGizmoDrag();
            Check("move: a click on the middle of a selected object grabs the object, not an arrow", grabbedObject, $"moving {_moving}, arrow {_dragHandle}");
            // rotate with the wheel: the aimed object turns, even while another one is selected
            var other = PutAt("block", 1200, 900); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { mb }); SetTool(Tool.Rotate);
            _aimOverride = Screen(other.Position + other.TurnedOffset()); await Frames(1);
            float y0 = other.Yaw, s0y = mb.Yaw;
            OnWheel(1);
            Check("rotate: the wheel turns the aimed object, not the other selected one", Mathf.Abs(Wrap(other.Yaw - y0)) > 1 && Mathf.Abs(Wrap(mb.Yaw - s0y)) < 0.01f, $"aimed {other.Yaw}, selected {mb.Yaw}");
            // Snap: turns land on multiples of 15° (3° -> 15° -> 30°; back from 3° -> 0°); a pitch on a square piece too
            bool snap5 = _snap; _snap = true;
            other.Yaw = 3; OnWheel(1); float w1 = other.Yaw; OnWheel(1); float w2 = other.Yaw;
            other.Yaw = 3; OnWheel(-1); float w3 = other.Yaw;
            Check("rotate: with Snap the wheel lands on multiples of 15°", Mathf.Abs(w1 - 15) < 0.01f && Mathf.Abs(w2 - 30) < 0.01f && Mathf.Abs(Wrap(w3)) < 0.01f, $"{w1} {w2} {w3}");
            other.Yaw = 0; other.Pitch = 3; Turn(other, 1, SnapTurn(other, 1, 0, 1));
            Check("rotate: pitch on a square piece lands on 15° too", Mathf.Abs(Mathf.Abs(other.Pitch) - 15) < 0.01f || Mathf.Abs(other.Pitch) < 0.01f, $"pitch {other.Pitch}");
            other.Pitch = 0; _snap = snap5;
        }

        // Move arrows on a turned piece: along its own X
        _objects.Objects.Clear();
        var turned = PutAt("block", 0, 1500, 30); turned.Pitch = 20;
        _objects.Rebuild(); _objects.SetSelection(new[] { turned }); SetTool(Tool.Move);
        Look(-300, 1100, G0 + 450, 50, -35); await Frames();
        var (tx, ty, tz) = turned.UnrealAxes();
        UpdateGizmo();
        var arrow = _handles.First(h => h.Axis == 0).Screen;
        _aimOverride = arrow[0].Lerp(arrow[1], 0.8f); UpdateGizmo();
        var before = turned.Position;
        bool grabbed = StartGizmoDrag();
        if (grabbed) { FeedGizmoDrag(_dragDir * 150); EndGizmoDrag(); }
        var moved = turned.Position - before;
        await Shot("move_turned");
        var level = new Vector3(Mathf.Cos(Mathf.DegToRad(30)), Mathf.Sin(Mathf.DegToRad(30)), 0);
        var mAx = GizmoAxes(turned);
        Check("move arrows on a tilted block: red level, blue straight up", Mathf.Abs(mAx[0].Z) < 1e-3f && mAx[2].DistanceTo(new Vector3(0, 0, 1)) < 1e-3f,
              $"red {mAx[0]}, blue {mAx[2]}");
        SetTool(Tool.Rotate); _objects.SetSelection(new[] { turned }); var rAx = GizmoAxes(turned);   // yaw (blue), pitch, roll (red)
        SetTool(Tool.Scale); _objects.SetSelection(new[] { turned }); var sAx = GizmoAxes(turned);
        bool rotFixed = rAx[0].DistanceTo(new Vector3(0, 0, 1)) < 1e-3f && Mathf.Abs(Mathf.Abs(rAx[1].Y) - 1) < 1e-3f && Mathf.Abs(Mathf.Abs(rAx[2].X) - 1) < 1e-3f;
        bool scaleOwn = Mathf.Abs(Mathf.Abs(sAx[0].Dot(tx)) - 1) < 1e-3f && Mathf.Abs(Mathf.Abs(sAx[1].Dot(ty)) - 1) < 1e-3f && Mathf.Abs(Mathf.Abs(sAx[2].Dot(tz)) - 1) < 1e-3f;
        Check("rotate arms are fixed (up, world Y, world X); scale arrows follow the tilted block", rotFixed && scaleOwn,
              $"rotate {rAx[0]} {rAx[1]} {rAx[2]}, scale {sAx[0]} {sAx[1]} {sAx[2]}");
        {   // the world-axis turn reads its angles back exactly, also on a turned and tilted object
            var probe = turned.Clone(); var (p0x, p0y, p0z) = probe.UnrealAxes();
            Turn(probe, 1, 25); Turn(probe, 2, -40); Turn(probe, 2, 40); Turn(probe, 1, -25);
            var (p1x, p1y, p1z) = probe.UnrealAxes();
            Check("rotate: turning around world Y / X and back restores the object exactly", p0x.DistanceTo(p1x) < 1e-3f && p0y.DistanceTo(p1y) < 1e-3f && p0z.DistanceTo(p1z) < 1e-3f,
                  $"{p0x} -> {p1x}");
            var probe2 = turned.Clone(); var before2 = probe2.UnrealAxes();
            Turn(probe2, 1, 30);
            var after2 = probe2.UnrealAxes();
            var w = new Vector3(0, 1, 0);
            bool aroundY = Mathf.Abs(before2.X.Dot(w) - after2.X.Dot(w)) < 1e-3f && Mathf.Abs(before2.Z.Dot(w) - after2.Z.Dot(w)) < 1e-3f;
            Check("rotate: the green ring turns around the fixed world Y (it keeps the axes' Y parts)", aroundY, "");
            // 9: base-pivot objects turn about their visual centre (where the rings are), not around their foot
            var pp = Prefabs.All.First(x => x.BasePivot && x.Kind == PrefabKind.Game && !x.Hangs);
            var pump = PlacedObject.Create(pp, new Vector3(100, 200, -3000));
            var c0 = pump.Position + pump.TurnedOffset(); var foot0 = pump.Position;
            TurnAboutCentre(pump, 1, 40); TurnAboutCentre(pump, 2, -25); TurnAboutCentre(pump, 0, 30);
            var c1 = pump.Position + pump.TurnedOffset();
            Check($"rotate: a base-pivot object ({pp.Id}) turns about its centre, the centre stays put", c0.DistanceTo(c1) < 0.01f && foot0.DistanceTo(pump.Position) > 1,
                  $"centre {c0} -> {c1}, pivot moved {foot0.DistanceTo(pump.Position):0.0} uu");
        }
        SetTool(Tool.Move); _objects.SetSelection(new[] { turned });
        Check("move arrows: a turned, tilted block moves level along its length (red)", grabbed && Mathf.Abs(Mathf.Abs(moved.Dot(level)) - 150) < 2 && Mathf.Abs(moved.Z) < 1,
              $"grabbed {grabbed}, moved {moved} (along X {moved.Dot(tx):0.0})");

        // zoop: along the length, then upwards (the axis is not locked by the first pull)
        _objects.Objects.Clear(); _objects.Rebuild(); _objects.SetSelection(Array.Empty<PlacedObject>());
        Hold(Prefabs.Get("wall")); _template.Yaw = 0; _followYaw = null;
        Look(-300, -1800, G0 + 600, 75, -15); await Frames();
        var zs = new Vector3(0, -600, (float)G0);
        _aimOverride = Screen(zs); UpdateGhost();
        StartZoop();
        var s0 = _zoopStart;
        _aimOverride = Screen(s0.Position + new Vector3(2.3f * s0.Size.X, 0, -s0.Size.Z / 2)); UpdateZoop();   // on the ground, along it
        bool alongX = _zoopRow.Count == 3 && Mathf.Abs(_zoopRow[2].Position.X - s0.Position.X - 2 * s0.Size.X) < 1;
        _aimOverride = Screen(s0.Position + new Vector3(0, 0, 2.3f * s0.Size.Z)); UpdateZoop();
        bool up = _zoopRow.Count == 3 && Mathf.Abs(_zoopRow[2].Position.Z - s0.Position.Z - 2 * s0.Size.Z) < 1 && Mathf.Abs(_zoopRow[2].Position.X - s0.Position.X) < 1;
        await Shot("zoop_up");
        Check("zoop: a row along the length", alongX, "");
        Check("zoop: then pulled up, it stacks upwards (axis not locked)", up, string.Join(" ", _zoopRow.Select(o => $"{o.Position}")));
        _zoopStart = null; _zoopRow = null; _objects.ShowGhosts(null, true);

        // PO: dragging a wall up stacked it behind (the thin depth also points up on screen seen from above): up stays up
        foreach (var pitch in new[] { -20, -35, -55 })
        {
            Look(0, -1500, G0 + 300 + (-pitch) * 25, 90, pitch); await Frames();
            _aimOverride = Screen(zs); UpdateGhost();
            StartZoop(); var w0 = _zoopStart;
            var axes = new System.Collections.Generic.List<int>(); var top = Screen(w0.Position);
            for (int k = 20; k <= 400; k += 20) { _aimOverride = top + new Vector2(0, -k); UpdateZoop(); axes.Add(_zoopAxis); }
            Check($"zoop: a wall pulled straight up on screen stacks upwards, never behind (view {pitch}°)", w0 != null && !axes.Contains(1) && axes.Contains(2),
                  $"axes {string.Join(",", axes)}");
            _zoopStart = null; _zoopRow = null; _objects.ShowGhosts(null, true);
        }

        // zoop steadiness: a row along the length keeps its axis and length while the aim wobbles (up, sideways, along)
        _aimOverride = Screen(zs); UpdateGhost();
        StartZoop();
        s0 = _zoopStart;
        Vector3 Along(float t, float side = 0, float lift = 0) => s0.Position + new Vector3(t * s0.Size.X, side, -s0.Size.Z / 2 + lift);
        _aimOverride = Screen(Along(3.4f)); UpdateZoop();
        int row = _zoopRow.Count, wobbles = 0;
        foreach (var (t, side, lift) in new[] { (3.45f, 0f, 80f), (3.35f, 40f, 0f), (3.5f, -40f, 160f), (3.4f, 0f, 250f), (3.3f, 25f, 120f) })
        {
            _aimOverride = Screen(Along(t, side, lift)); UpdateZoop();
            if (_zoopAxis != 0 || _zoopRow.Count != row) wobbles++;
        }
        Check("zoop: small wobbles of the aim keep the row (axis and length)", row == 4 && wobbles == 0, $"row {row}, changed {wobbles} times, axis {_zoopAxis}");
        _aimOverride = Screen(Along(4.15f));  UpdateZoop(); int e1 = _zoopRow.Count;   // just past the step to 5
        _aimOverride = Screen(Along(4.5f));  UpdateZoop(); int e2 = _zoopRow.Count;    // clearly past it
        _aimOverride = Screen(Along(4.0f));  UpdateZoop(); int e3 = _zoopRow.Count;    // just back under it
        Check("zoop: the row grows or shrinks only clearly past a step (no flicker)", e1 == 4 && e2 == 5 && e3 == 5, $"{e1} {e2} {e3}");
        _zoopStart = null; _zoopRow = null; _objects.ShowGhosts(null, true);

        // face snapping: a block aimed at the side of a turned block sits flush against it, turned the same
        _objects.Objects.Clear();
        var tb = PutAt("block", 0, 3000, 30); _objects.Rebuild();
        Hold(Prefabs.Get("block"));
        var (bx, by, _) = tb.UnrealAxes();
        var sidePt = tb.Position + by * (tb.Size.Y / 2) + bx * 10;
        Look(sidePt.X + by.X * 400, sidePt.Y + by.Y * 400, sidePt.Z + 150, Mathf.RadToDeg(Mathf.Atan2(-by.Y, -by.X)), -20); await Frames();
        _aimOverride = Screen(sidePt); UpdateGhost();
        var rel = _ghost != null ? _ghost.Position - tb.Position : Vector3.Zero;
        Check("face snap: block beside a turned block, flush and turned alike", _ghost != null && Mathf.Abs(rel.Dot(by) - 100) < 1 && Mathf.Abs(rel.Dot(bx)) < 1 && Mathf.Abs(rel.Z) < 1 && Mathf.Abs(Wrap(_ghost.Yaw - 30)) < 0.1f,
              _ghost == null ? "no ghost" : $"rel x {rel.Dot(bx):0.0} y {rel.Dot(by):0.0} z {rel.Z:0.0}, yaw {_ghost.Yaw}");
        await Shot("face_snap");

        // face snapping on a wall's long side: a block at the aimed spot along the wall, in 45 cm steps (3 water grid cells)
        // from the wall's corner, on the nearest level of the wall: here its middle (playtest 6; before: always on the ground)
        _objects.Objects.Clear();
        var wall = PutAt("wall", 0, 4500); _objects.Rebuild();
        Hold(Prefabs.Get("block")); _template.Yaw = 0; _followYaw = null;
        var wc = wall.Position;
        var aimW = wc + new Vector3(120, -wall.Size.Y / 2, -20);
        Look(aimW.X, aimW.Y - 400, aimW.Z + 100, 90, -10); await Frames();
        _aimOverride = Screen(aimW); UpdateGhost();
        var wr = _ghost != null ? _ghost.Position - wc : Vector3.Zero;
        var gh = (_ghost?.Size ?? Vector3.One) / 2;
        float wantX = -wall.Size.X / 2 + Mathf.Round((120 - gh.X + wall.Size.X / 2) / (3 * WaterGrid)) * (3 * WaterGrid) + gh.X;
        float wantZ = 0;
        Check("face snap: a block on a wall's side at the aimed spot, half way up", _ghost != null && Mathf.Abs(wr.X - wantX) < 1 && Mathf.Abs(wr.Y + wall.Size.Y / 2 + gh.Y) < 1 && Mathf.Abs(wr.Z - wantZ) < 1,
              _ghost == null ? "no ghost" : $"rel {wr}, want x {wantX:0.0} y {-wall.Size.Y / 2 - gh.Y:0.0} z {wantZ:0.0}");

        // PO round 2: nothing hangs at the aimed height. A game object aimed at a wall's side stands beside it on the
        // ground, its back touching the wall; the snap dot it took is named "beside"
        Hold(Prefabs.Get("pump"));
        var aimP = wc + new Vector3(-60, -wall.Size.Y / 2, 60);
        Look(aimP.X, aimP.Y - 400, aimP.Z + 100, 90, -10); await Frames();
        _aimOverride = Screen(aimP); UpdateGhost(); UpdateSnapDots();
        if (_ghost != null)
        {
            var pc = _ghost.Position + _ghost.TurnedOffset();
            float back = pc.Y + HalfExtentAlong(_ghost, new Vector3(0, 1, 0));
            float foot = _ghost.Position.Z - _ghost.HalfHeightUu();
            Check("a game object aimed at a wall's side stands beside it on the ground", Mathf.Abs(back - (wc.Y - wall.Size.Y / 2)) < 2
                  && Mathf.Abs(foot - (float)GroundAt(pc.X, pc.Y)) < 2 && _snapLabel.Visible && _snapLabel.Text == "beside",
                  $"back {back:0.0} vs face {wc.Y - wall.Size.Y / 2:0.0}, foot {foot:0.0} vs ground {GroundAt(pc.X, pc.Y):0.0}, label {_snapLabel.Text} {_snapLabel.Visible}");
        }
        else Check("a game object aimed at a wall's side stands beside it on the ground", false, "no ghost");
        await Shot("beside_wall");

        // aimed at the underside of a raised floor (a platform 2 m up): a block stands on the ground below it
        _objects.Objects.Clear();
        var deck = Piece("floor", -300, 6000, 300, 6000, 20, 600, z0: 200); _objects.Rebuild(); await Frames();
        Hold(Prefabs.Get("block")); _template.Yaw = 0; _followYaw = null;
        var under = deck.Position - new Vector3(0, 0, deck.Size.Z / 2);
        Look(under.X, under.Y - 500, under.Z - 120, 90, 12); await Frames();
        _aimOverride = Screen(under); UpdateGhost();
        float uFoot = _ghost == null ? float.NaN : _ghost.Position.Z + _ghost.TurnedOffset().Z - _ghost.Size.Z / 2;
        Check("a block aimed at a platform's underside stands on the ground below", _ghost != null && Mathf.Abs(uFoot - (float)GroundAt(under.X, under.Y)) < 2,
              $"foot {uFoot:0.0} vs ground {GroundAt(under.X, under.Y):0.0}, hint {_placeHint}");

        SetTool(Tool.Select);
        GD.Print(fails == 0 ? "BUILD ALL PASS" : $"BUILD {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
