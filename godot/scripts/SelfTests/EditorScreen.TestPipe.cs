using System.Linq;
using DrainSimMapEditor.Objects;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-pipe DIR`: a pipe laid through a wall; screenshots of the pipe, its box and the move gizmo.</summary>
public partial class EditorScreen
{
    async void TestPipeAndQuit(string dir)
    {
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png")); }
        void Look(double x, double y, double z, double yaw, double pitch) => _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        _aimOverride = GetViewport().GetVisibleRect().Size / 2; _focusLost = false;
        await Frames(10);
        _objects.Objects.Clear();
        double g = GroundAt(0, 0);
        Piece("wall", 0, -300, 0, 300, 300, 30);
        var p = PutAt("pipe", 0, 0);
        GD.Print($"pipe upright: pos {p.Position}, size {p.Size}, offset {p.ScaledOffset}, half {p.HalfHeightUu()}");
        p.Pitch = 90; p.Position = new Vector3(0, 0, (float)g + 100);
        GD.Print($"pipe laid: pos {p.Position}, turned offset {p.TurnedOffset()}, axes {p.UnrealAxes()}");
        _objects.Rebuild(); await Frames();
        _objects.SetSelection(new[] { p });
        foreach (var (t, n) in new[] { (Tool.Select, "sel"), (Tool.Move, "move"), (Tool.Rotate, "rot"), (Tool.Scale, "scale") })
        {
            SetTool(t); await Frames(); UpdateGizmo();
            Look(-200, -700, g + 300, 70, -15); await Frames(); UpdateGizmo(); await Shot("pipe_" + n);
        }
        // placing a laid pipe aimed at the wall's side
        _objects.SetSelection(new PlacedObject[0]);
        _objects.Objects.Remove(p); _objects.Rebuild();
        var held = p.Clone(); held.Position = Vector3.Zero;
        Hold(held.Prefab, held); SetTool(Tool.Place);
        Look(-500, 0, g + 100, 0, 0); await Frames(); UpdateGhost(); await Frames();
        var at0 = AimPoint(); var h0 = SurfaceAt(at0);
        GD.Print($"hit {h0}, snapped {(h0 is Vector3 hh ? Snapped(hh) : default)}, half {held.HalfHeightUu()}, gridshape {OnWaterGridShape(held)}, piece {IsPiece(held)}, picked {PickObject(at0)?.PrefabId}");
        GD.Print($"ghost aimed at wall side: pos {_ghost?.Position}, pitch {_ghost?.Pitch}");
        bool ok = _ghost != null && Mathf.Abs(_ghost.Position.X - h0.Value.X) < 1 && Mathf.Abs(_ghost.Position.Z - h0.Value.Z) < 1;
        var keep = _ghost.Clone(); _objects.Objects.Add(keep); _objects.Rebuild();
        Look(-400, -500, g + 250, 45, -15); await Frames(); SetTool(Tool.Select); await Frames(); await Shot("pipe_place");
        // a pipe section placed on open ground (upright as it comes, and laid down)
        foreach (var pitch in new[] { 0f, 90f })
        {
            var ps = PlacedObject.Create(Prefabs.Get("pipe"), Vector3.Zero); ps.Pitch = pitch;
            Hold(ps.Prefab, ps); SetTool(Tool.Place);
            Look(-1500, 1500, g + 300, 0, -30); await Frames(); UpdateGhost(); await Frames();
            int n0 = _objects.Objects.Count;
            _test.LeftHeld = true; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _aimOverride.Value }); await Frames();
            _test.LeftHeld = false; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _aimOverride.Value }); await Frames(); _test.LeftHeld = null;
            bool onGround = _objects.Objects.Count == n0 + 1;
            GD.Print(onGround ? $"PASS pipe section (pitch {pitch}) placed on the ground" : $"FAIL pipe section (pitch {pitch}): {n0} -> {_objects.Objects.Count}, ghost {_ghost?.Position}, status {_status.Text}");
            ok &= onGround;
        }
        // the concrete pipe (a game object, its pivot at the bottom) laid across the wall the same way
        var cp = PlacedObject.Create(Prefabs.Get("concrete_pipe"), Vector3.Zero); cp.Yaw = 0;
        Hold(cp.Prefab, cp); SetTool(Tool.Place);
        Look(-500, 0, g + 150, 0, 0); await Frames(); UpdateGhost(); await Frames();
        var h1 = SurfaceAt(AimPoint());
        var cc = _ghost == null ? default : _ghost.Position + _ghost.TurnedOffset();
        bool ok2 = _ghost != null && h1 is Vector3 hv && cc.DistanceTo(hv) < 2;
        GD.Print(ok2 ? "PASS concrete pipe aimed at a wall's side: its centre on the aimed spot" : $"FAIL concrete pipe: centre {cc} vs hit {h1}, pos {_ghost?.Position}, offset {_ghost?.TurnedOffset()}");
        if (_ghost != null) { _objects.Objects.Add(_ghost.Clone()); _objects.Rebuild(); }
        Look(-600, -600, g + 300, 45, -15); SetTool(Tool.Select); await Frames(); await Shot("concrete_place");
        ok &= ok2;
        // Move tool: a quick press on the object is no grab; held GrabDelayMs (600 ms) it is
        var placed = _objects.Objects[^1];
        _objects.SetSelection(new[] { placed }); SetTool(Tool.Move);
        Look(-600, 0, g + 150, 0, 0); await Frames();
        _aimOverride = _camera.UnprojectPosition(WorldCoords.FromUnreal(placed.Position.X + placed.TurnedOffset().X, placed.Position.Y - 80, placed.Position.Z + placed.TurnedOffset().Z - 60)); await Frames();
        void Btn(bool down) => HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = _aimOverride.Value });
        _objects.SetSelection(new PlacedObject[0]); await Frames();
        _test.LeftHeld = true; Btn(true); await Frames(2); bool early = _moving; bool selNow = _objects.Selected.Count == 1;
        _test.LeftHeld = false; Btn(false); await Frames(2);
        _test.LeftHeld = true; Btn(true); await ToSignal(GetTree().CreateTimer(GrabDelayMs / 1000.0 + 0.15), SceneTreeTimer.SignalName.Timeout); await Frames(2); bool late = _moving;
        _test.LeftHeld = false; Btn(false); await Frames(2); _test.LeftHeld = null;
        bool ok3 = !early && late && !_moving && selNow;
        GD.Print(ok3 ? $"PASS move: a press selects at once (arrows), only a {GrabDelayMs} ms hold grabs" : $"FAIL move grab delay: early {early}, selected at press {selNow}, late {late}, after {_moving}");
        ok &= ok3;
        // slab pieces: the quaternion helper agrees with the objects' own rotation
        bool quatOk = true;
        var rng = new System.Random(3);
        for (int i = 0; i < 20; i++)
        {
            var t = PlacedObject.Create(Prefabs.Get("block"), Vector3.Zero);
            t.Yaw = rng.Next(-180, 180); t.Pitch = rng.Next(-89, 89); t.Roll = rng.Next(-180, 180);
            var (qx, qy, qz) = t.UnrealAxes(); var q1 = Slabs.Quat(qx, qy, qz); var q0 = t.UnrealQuat();
            double dot = Mathf.Abs((float)(q1.x * q0.x + q1.y * q0.y + q1.z * q0.z + q1.w * q0.w));
            quatOk &= dot > 0.9999;
        }
        GD.Print(quatOk ? "PASS slab rotation = object rotation" : "FAIL slab rotation differs from the object's");
        ok &= quatOk;
        var wpp = PutAt("wall_pipe", -200, 400); wpp.Size = new Vector3(300, 160, 100); wpp.Position = wpp.Position with { Z = (float)g + 50 };
        var spw = PutAt("spillway", 300, 900);
        _objects.Rebuild(); SetTool(Tool.Select); Look(-450, 650, g + 160, -45, -15); await Frames(); await Shot("wall_pipe");
        Look(300, 500, g + 450, 90, -45); await Frames(); await Shot("spillway");
        // aiming into the funnel reaches the ground inside (dirt can go in), not a lid
        Look(300, 900, g + 600, 90, -89); await Frames(4);
        _aimOverride = GetViewport().GetVisibleRect().Size / 2;
        var inside = SurfaceAt(_aimOverride.Value);
        bool open = inside is Vector3 iv && iv.Z < g + 30;
        GD.Print(open ? "PASS spillway: aiming inside reaches its throat" : $"FAIL spillway: aim inside hit {inside} (ground {g})");
        ok &= open;
        // the gizmo sits where the object was clicked and stays there while an arrow is dragged
        var blk = PutAt("block", 1500, 0); _objects.Rebuild(); await Frames();
        _objects.SetSelection(new PlacedObject[0]); SetTool(Tool.Move);
        Look(1500 - 500, -300, g + 250, 30, -15); await Frames();
        var clickAt = _camera.UnprojectPosition(WorldCoords.FromUnreal(blk.Position.X - 50, blk.Position.Y - 30, blk.Position.Z + 20));
        _aimOverride = clickAt; await Frames();
        var hitPt = SurfaceAt(clickAt);
        _test.LeftHeld = true; Btn(true); _test.LeftHeld = false; Btn(false); await Frames();
        var anchor = GizmoCentre();
        bool atClick = hitPt is Vector3 hp && anchor.DistanceTo(hp) < 1 && anchor.DistanceTo(blk.Position) > 10;
        UpdateGizmo();
        var arrow = _handles.First(h => h.Axis == 0); _aimOverride = arrow.Screen[1]; UpdateGizmo();   // aim at the red arrow's tip
        var before = blk.Position;
        _hotHandle = _handles.FindIndex(h => h.Axis == 0); bool dragging = StartGizmoDrag(); FeedGizmoDrag(new Vector2(200, 0)); await Frames();
        // round 2 finding 7: the gizmo travels with the object (it keeps the clicked point's offset), with GizmoFollows off it stays
        var want = GizmoFollows ? anchor + (blk.Position - before) : anchor;
        bool stays = GizmoCentre().DistanceTo(want) < 0.01f && blk.Position.DistanceTo(new Vector3(1500, 0, blk.Position.Z)) > 10;
        EndGizmoDrag();
        bool okG = atClick && stays && dragging;
        GD.Print(okG ? "PASS gizmo at the clicked point, keeps that offset while dragging" : $"FAIL gizmo anchor: at click {atClick} ({anchor} vs {hitPt}), stays {stays} (object {blk.Position})");
        ok &= okG;
        _gizmoAnchor = null; SetTool(Tool.Move); _objects.SetSelection(new[] { blk });
        foreach (var yawDeg in new[] { 0, 60, 135, 220, 300 })
        {
            float yr = Mathf.DegToRad(yawDeg);
            Look(blk.Position.X - Mathf.Cos(yr) * 600, blk.Position.Y - Mathf.Sin(yr) * 600, g + 400, yawDeg, -30); _viewFresh = true; await Frames(); UpdateGizmo(); await Frames();
            await Shot($"gizmo_{yawDeg}");
        }
        // after the click the arrows keep their ends: walking round to the other side does not flip them
        var axBefore = GizmoAxes(blk);
        Look(blk.Position.X + 600, blk.Position.Y, g + 400, 180, -30); await Frames(); UpdateGizmo();
        var axAfter = GizmoAxes(blk);
        bool kept = Enumerable.Range(0, 3).All(k => axAfter[k].DistanceTo(axBefore[k]) < 1e-3f);
        GD.Print(kept ? "PASS gizmo arrows keep their ends until the next click" : "FAIL gizmo arrows flipped without a click");
        ok &= kept;
        // zoop: a quick click places one wall even when the aim moved; held 0.3 s the row grows
        {
            _objects.Objects.Clear(); _objects.Rebuild(); _objects.SetSelection(new PlacedObject[0]); await Frames();
            Hold(Prefabs.Get("wall")); SetTool(Tool.Place);
            Look(-2000, -2000, g + 300, 0, -20); await Frames();
            _aimOverride = GetViewport().GetVisibleRect().Size / 2; UpdateGhost(); await Frames();
            _test.ZoopNow = false; _test.LeftHeld = true;
            StartZoop();
            Look(-2000, -2000, g + 300, 35, -20); await Frames(); UpdateZoop();   // the aim ran far along the row (the wall's length, across the view) at once
            int quick = _zoopRow?.Count ?? 0;
            await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout); UpdateZoop();
            int heldN = _zoopRow?.Count ?? 0;
            int axisSeen = _zoopAxis; float yawSeen = _zoopStart?.Yaw ?? -1;
            _test.LeftHeld = false; EndZoop(); _test.LeftHeld = null;
            bool zOk = quick == 1 && heldN > 1;
            GD.Print(zOk ? $"PASS zoop: a quick click is one piece, held 0.3 s a row ({heldN})" : $"FAIL zoop: quick {quick}, held {heldN}, axis {axisSeen}, yaw {yawSeen}, hint {_placeHint}");
            ok &= zOk;
            _aimOverride = GetViewport().GetVisibleRect().Size / 2;
        }
        // the drain: a box scaled like a hitbox; exported scale = size / 1 m
        {
            var dr = PutAt("water_sink", 2500, 2500); dr.Size = new Vector3(400, 200, 100);
            dr.Position = dr.Position with { Z = (float)g + 50 };
            _objects.Rebuild(); SetTool(Tool.Select); Look(2500, 1900, g + 500, 90, -45); await Frames(); await Shot("drain");
            var circles = Slabs.DrainCircles(dr.Size);
            bool inBox = circles.All(c => System.Math.Abs(c.At.X) + c.D / 2 <= 200.01f && System.Math.Abs(c.At.Y) + c.D / 2 <= 100.01f);
            bool touch = circles.Count == 2 && System.Math.Abs(circles[1].At.X - circles[0].At.X - circles[0].D) < 0.01f;
            var odd = Slabs.DrainCircles(new Vector3(500, 200, 100));   // 5 x 2 m: 3 circles of 1.67 m, touching
            bool oddOk = odd.Count == 3 && odd.All(c => System.Math.Abs(c.D - 500f / 3) < 0.01f) && System.Math.Abs(odd[1].At.X - odd[0].At.X - odd[0].D) < 0.01f;
            bool dOk = touch && inBox && oddOk;
            GD.Print(dOk ? "PASS drain: circles touch, never overlap, all inside the box (4 x 2 m: 2; 5 x 2 m: 3)" : $"FAIL drain circles {string.Join(", ", circles)} / {string.Join(", ", odd)}");
            ok &= dOk;
        }
        ToggleBoxMarkers(); await Frames(30); await Shot("fps");
        bool fpsOk = _fpsLabel.Visible && _fpsLabel.Text.EndsWith("FPS");
        GD.Print(fpsOk ? $"PASS F2 shows the frame rate ({_fpsLabel.Text})" : $"FAIL F2 frame rate: '{_fpsLabel?.Text}'");
        ok &= fpsOk;
        GD.Print(ok ? "PASS pipe aimed at a wall's side: centred on the aimed spot" : $"FAIL pipe test: some checks above failed (last ghost {_ghost?.Position}, hit {h0})");
        GetTree().Quit(ok ? 0 : 1);
    }
}
