using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-round2 DIR` (temporary level): the editor tools. Prints PASS / FAIL, saves screenshots.</summary>
public partial class EditorScreen
{
    async void TestRound2AndQuit(string dir)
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
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        var centre = GetViewport().GetVisibleRect().Size / 2;
        _aimOverride = centre; _focusLost = false;
        _test.LeftHeld = true;   // the left button counts as held (zoop rows end when it is up)
        await Frames(5);
        _objects.Objects.Clear(); _water.Bodies.Clear();
        double G0 = GroundAt(0, 0);

        // required bar: nothing placed -> three warnings; then place all three
        UpdateRequired();
        Check("needs bar: 3 items", _needsBar.GetChildCount() >= 4, $"{_needsBar.GetChildCount()} children");
        Look(-600, -600, G0 + 500, 45, -25); await Frames(); await Shot("needs_missing");
        PutAt("player_start", -300, 0); PutAt("truck_spawn", -300, -600);
        var goal = PutAt("goal_area", 300, 300);
        _objects.Rebuild(); ObjectsChanged(); await Frames();
        Check("beacons: 3", _beacons.GetChildCount() == 3, $"{_beacons.GetChildCount()}");
        Look(-1500, -1500, G0 + 700, 45, -15); await Frames(); await Shot("needs_done");

        // delete tool: only the aimed object, on a click
        var a = PutAt("block", 1500, 0); var b = PutAt("block", 1500, 300);
        _objects.Rebuild(); await Frames();
        _objects.SetSelection(new[] { b });
        SetTool(Tool.Delete);
        Look(1500, 0, G0 + 500, 0, -89); await Frames();
        centre = GetViewport().GetVisibleRect().Size / 2; _aimOverride = centre;
        DeleteAt(centre);
        Check("delete tool: aimed one gone, selected one stays", !_objects.Objects.Contains(a) && _objects.Objects.Contains(b), "");
        Check("delete tool: hotbar unfocused", _hotbar.Active == -1, "");

        // snap: a 1 m block, aim at the middle of its top -> stacks; near an edge -> snaps
        _objects.Objects.Clear(); _objects.Rebuild();
        var blk = PutAt("block", 0, 2000);
        _objects.Rebuild(); await Frames();
        Hold(Prefabs.Get("block"));
        var top = blk.Position + new Vector3(0, 0, blk.Size.Z / 2);
        Look(top.X, top.Y, top.Z + 300, 0, -89); await Frames();
        var g1 = _template.Clone(); g1.Position = top;
        Check("snap: middle of a 1 m top stacks", !SnapToPiece(g1, top), "");
        var nearEdge = top + new Vector3(40, 0, 0);
        _aimOverride = Screen(nearEdge);
        var g2 = _template.Clone(); g2.Position = nearEdge;
        Check("snap: 10 cm from the edge snaps", SnapToPiece(g2, nearEdge), $"{g2.Position}");
        _aimOverride = centre;

        // corner snap: a wall along X, a second wall turned 90°, aimed at the first one's +X end, +Y side
        _objects.Objects.Clear(); _objects.Rebuild();
        var w1 = PutAt("wall", 0, 4000);
        w1.Size = new Vector3(400, 30, 300);
        w1.Position = w1.Position with { Z = (float)(G0 + 150) };
        _objects.Rebuild(); await Frames();
        Hold(Prefabs.Get("wall"));
        var g3 = _template.Clone(); g3.Yaw = 90; g3.Size = new Vector3(400, 30, 300);
        var aimC = new Vector3(190, 4005, (float)(G0 + 300));
        Look(aimC.X - 200, aimC.Y + 300, aimC.Z + 200, -55, -35); await Frames();
        _aimOverride = Screen(aimC);
        bool cs = SnapToPiece(g3, aimC);
        // expected: g3 spans y 4015..4415 (end on w1's side face), x 170..200 (outer face on w1's end face), same bottom
        var gc = g3.Position;
        Check("corner snap: flush, no gap", cs && Mathf.Abs(gc.X - 185) < 0.5f && Mathf.Abs(gc.Y - 4215) < 0.5f && Mathf.Abs(gc.Z - w1.Position.Z) < 0.5f,
              $"snapped {cs}, centre {gc} (want 185, 4215, {w1.Position.Z})");
        _objects.Objects.Add(g3); _objects.Rebuild(); _snapEdge = null;
        await Frames();
        // continue the corner wall: same turn, aimed at its far end half way up -> its end meets the far end
        var g4 = _template.Clone(); g4.Yaw = 90; g4.Size = new Vector3(400, 30, 300);
        var aimF = new Vector3(185, 4405, (float)(G0 + 150));
        _aimOverride = Screen(aimF);
        bool cont = SnapToPiece(g4, aimF);
        Check("after a corner: the next wall continues it", cont && Mathf.Abs(g4.Position.X - 185) < 0.5f && Mathf.Abs(g4.Position.Y - 4615) < 0.5f,
              $"snapped {cont}, centre {g4.Position} (want 185, 4615)");
        _aimOverride = centre;
        await Frames(); await Shot("corner_snap");
        _objects.Objects.Clear(); _objects.Rebuild();

        // zoop of a wall: any axis; sideways (across its thickness) gives thin copies, then along its length a row
        Hold(Prefabs.Get("wall"));
        _template.Yaw = 0; _followYaw = null;
        Look(0, -6000, G0 + 600, 0, -89); await Frames(); UpdateGhost();
        StartZoop();
        var wz = _zoopStart.Position;
        Look(wz.X, wz.Y + 300, G0 + 600, 0, -89); await Frames(); UpdateZoop();
        int sideways = _zoopRow.Count;
        Look(wz.X + 2.2f * _zoopStart.Size.X, wz.Y + 300, G0 + 600, 0, -89); await Frames(); UpdateZoop();
        Check("zoop: a wall goes sideways too, then along its length", sideways > 1 && _zoopRow.Count == 3 && _zoopRow.All(r => Mathf.Abs(r.Position.Y - wz.Y) < 1), $"sideways {sideways}, along {_zoopRow.Count}");
        _zoopStart = null; _zoopRow = null; SetTool(Tool.Select);

        // zoop: half a piece pull -> still one; 1.7 pieces -> two
        Hold(Prefabs.Get("floor"));
        Look(0, -2000, G0 + 600, 0, -89); await Frames(); UpdateGhost();
        StartZoop();
        var z0 = _zoopStart.Position;
        foreach (var (pull, want) in new[] { (0.5f, 1), (1.7f, 2), (3.2f, 4) })
        {
            Look(z0.X + pull * _zoopStart.Size.X, z0.Y, G0 + 600, 0, -89); await Frames();
            UpdateZoop();
            Check($"zoop: pull {pull} pieces -> {want}", _zoopRow.Count == want, $"{_zoopRow.Count}");
        }
        _zoopStart = null; _zoopRow = null; SetTool(Tool.Select);

        // dirt sphere brush: nothing is placed while sweeping; on release the path becomes one smooth, continuous stroke;
        // a second stroke over it sits on top
        SetTool(Tool.DirtSphere);
        int s0 = _dirt.Spheres.Count;
        Look(-3000, 3000, G0 + 800, 0, -89); await Frames();
        _test.LeftHeld = true;
        PlaceDirtSphere();
        for (int i = 1; i <= 20; i++) { Look(-3000 + i * 30, 3000, G0 + 800, 0, -89); await Frames(1); UpdateSphereStroke(); }
        int during = _dirt.Spheres.Count - s0;
        _test.LeftHeld = false; UpdateSphereStroke(); await Frames(2);
        var line = _dirt.Spheres.Skip(s0).ToList();
        float maxGap = 0; for (int i = 1; i < line.Count; i++) maxGap = Mathf.Max(maxGap, new Vector3((float)(line[i].X - line[i - 1].X), (float)(line[i].Y - line[i - 1].Y), (float)(line[i].Z - line[i - 1].Z)).Length());
        Check("sphere brush: nothing is placed while sweeping; on release one stroke (one stroke number, a straight sweep stored as its 2-3 end points)",
              during == 0 && line.Count >= 2 && line.Count <= 3 && line.All(s => s.Stroke == line[0].Stroke && s.Stroke > 0),
              $"during {during}, {line.Count} spheres, widest gap {maxGap:0.00} voxels, strokes {string.Join(",", line.Select(s => s.Stroke).Distinct())}");
        SetTool(Tool.Select); Look(-2850, 2100, G0 + 600, 90, -30); await Frames(3); await Shot("brush_stroke"); SetTool(Tool.DirtSphere);
        // a wobbly (zigzag) aim: the preview tube is already the smooth spline, without kinks
        {
            _test.LeftHeld = true; Look(-3000, 3600, G0 + 800, 0, -89); await Frames(2);
            PlaceDirtSphere();
            for (int i = 1; i <= 24; i++) { Look(-3000 + i * 30, 3600 + (i % 2 == 0 ? 25 : -25), G0 + 800, 0, -89); await Frames(1); UpdateSphereStroke(); }
            var prev = SmoothStroke(_strokePath, (float)_sphereRadius);
            float maxTurn = 0;
            for (int i = 2; i < prev.Count; i++)
            {
                var u1 = new Vector2(prev[i - 1].X - prev[i - 2].X, prev[i - 1].Y - prev[i - 2].Y); var u2 = new Vector2(prev[i].X - prev[i - 1].X, prev[i].Y - prev[i - 1].Y);
                if (u1.Length() > 1e-3f && u2.Length() > 1e-3f) maxTurn = Mathf.Max(maxTurn, Mathf.RadToDeg(Mathf.Abs(u1.AngleTo(u2))));
            }
            Look(-2850, 3100, G0 + 600, 90, -30); await Frames(2); await Shot("brush_preview");
            Check("sphere brush: the preview of a wobbly stroke is smooth (no kinks)", prev.Count > 5 && maxTurn < 20, $"{prev.Count} points, sharpest turn {maxTurn:0}°");
            _test.LeftHeld = false; UpdateSphereStroke(); await Frames(2);
        }
        int s1 = _dirt.Spheres.Count;
        _test.LeftHeld = true; Look(-3000, 3000, G0 + 800, 0, -89); await Frames(2);
        PlaceDirtSphere();
        for (int i = 1; i <= 20; i++) { Look(-3000 + i * 30, 3000, G0 + 800, 0, -89); await Frames(1); UpdateSphereStroke(); }
        _test.LeftHeld = false; UpdateSphereStroke(); await Frames(2);
        var second = _dirt.Spheres.Skip(s1).ToList();
        int afterSweep = line.Count;
        Check("sphere brush: a second stroke over the first sits on top of it", second.Count >= 2 && second.Average(s => s.Z) > line.Average(s => s.Z) + 1,
              $"first z {line.Average(s => s.Z):0.0}, second z {(second.Count > 0 ? second.Average(s => s.Z) : 0):0.0}");
        // right click on a stroke removes the whole stroke
        int sphBefore = _dirt.Spheres.Count;
        int iStroke = _dirt.Spheres.FindIndex(s => s.Stroke == second[0].Stroke);
        _dirt.RemoveSphere(iStroke);
        Check("sphere brush: removing a stroke removes all of it", _dirt.Spheres.Count == sphBefore - second.Count, $"{sphBefore} -> {_dirt.Spheres.Count}");
        Look(-3300, 2600, G0 + 500, 50, -35); await Frames(); await Shot("sphere_stroke");

        // water preview in rooms of default walls (30 cm thick) at several offsets to the 30 cm grid: must not leak
        foreach (int off in new[] { 0, 5, 10, 15, 20, 25 })
        {
            _objects.Objects.Clear();
            double x0 = 4500 + off, y0 = off, x1 = x0 + 600, y1 = y0 + 400;
            Piece("wall", x0, y0, x1, y0, 300, 30); Piece("wall", x1, y0, x1, y1, 300, 30);
            Piece("wall", x1, y1, x0, y1, 300, 30); Piece("wall", x0, y1, x0, y0, 300, 30);
            _objects.Rebuild(); await Frames();
            SetTool(Tool.Water); _waterPool = true; _waterDepth = 50;
            Look(x0 + 300, y0 + 200, G0 + 900, 0, -89); await Frames();
            centre = GetViewport().GetVisibleRect().Size / 2; _aimOverride = centre;
            _fillPreviewAt = null; _poolPreview = null; _test.PreviewSync = true; UpdateFillPreview(); _test.PreviewSync = false;
            Check($"water preview: 30 cm walls hold (offset {off})", !_fillLeaks && _fillCells > 100, $"leaks {_fillLeaks}, {_fillCells} cells");
        }
        _objects.Objects.Clear(); _objects.Rebuild(); await Frames();

        // water: preview inside a closed room, leak outside
        SetTool(Tool.Water); _waterPool = true; _waterDepth = 50;
        Piece("wall", 3000, 0, 3600, 0, 200, 60); Piece("wall", 3600, 0, 3600, 400, 200, 60);
        Piece("wall", 3600, 400, 3000, 400, 200, 60); Piece("wall", 3000, 400, 3000, 0, 200, 60);
        _objects.Rebuild(); await Frames();
        Look(3300, 200, G0 + 900, 0, -89); await Frames();
        _fillPreviewAt = null; _poolPreview = null; _test.PreviewSync = true; UpdateFillPreview(); _test.PreviewSync = false;
        Check("water preview: room", !_fillLeaks && _fillCells > 150, $"{_fillCells} cells");
        {   // PO 2026-12-19: the blue circle in the basin's middle; a click places from the preview's search, the new pool
            // is selected (its gauge shows)
            var pv = _poolPreview;
            bool circleIn = pv != null && GroundCell(AimPoint()) is Vector2I aimCell && pv.Wet.Contains(aimCell) && !_water.PreviewVisible;
            _test.LeftHeld = true; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = GetViewport().GetVisibleRect().Size / 2 });
            _test.LeftHeld = null;
            int wetNow = 0; foreach (var wb in _water.Bodies) wetNow += (wb.X1 - wb.X0 + 1) * (wb.Y1 - wb.Y0 + 1);
            Check("Pool preview: circle at the crosshair (no blue area), a click fills from it and selects the new pool", circleIn && pv != null && wetNow == pv.Cells && SelectedPool != null,
                  $"aim in the basin, no area: {circleIn}, filled {wetNow} of {pv?.Cells} cells, selected pool {SelectedPool != null}: {_status.Text}");
            _water.Bodies.Clear(); _water.Rebuild(); _objects.SetSelection(System.Array.Empty<PlacedObject>());
        }
        {   // "Blocks water" off on one wall (the props checkbox: BlocksWater, then ObjectsChanged): the room
            // no longer holds water. The fill's blocker cache kept the old wall (review pass 2, #1).
            var wall = _objects.Objects.First(o => o.PrefabId == "wall" && Math.Abs(o.Position.X - 3300) < 1 && Math.Abs(o.Position.Y) < 1);
            wall.BlocksWater = false; ObjectsChanged();
            _fillPreviewAt = null; _poolPreview = null; _test.PreviewSync = true; UpdateFillPreview(); _test.PreviewSync = false;
            bool leaks = _fillLeaks;
            wall.BlocksWater = true; ObjectsChanged();
            Check("water preview: a wall set to let water through no longer holds it", leaks, $"leaks {leaks}");
        }
        Look(3000, 200, G0 + 1500, 0, -60); await Frames(); UpdateHoverAndHint(); await Shot("water_preview");
        Look(3300, -1500, G0 + 900, 0, -89); await Frames();
        _fillPreviewAt = null; _poolPreview = null; _test.PreviewSync = true; UpdateFillPreview(); _test.PreviewSync = false;
        Check("water preview: open ground leaks", _fillLeaks, "");
        UpdateHoverAndHint(); await Shot("water_leak");

        // water to the brim: a room with 3 m walls (inner faces at x 30..570, y 30..370 uu), filled 300 cm deep
        _water.Bodies.Clear();
        _objects.Objects.Clear();
        Piece("wall", 0, 0, 600, 0, 300, 60); Piece("wall", 600, 0, 600, 400, 300, 60);
        Piece("wall", 600, 400, 0, 400, 300, 60); Piece("wall", 0, 400, 0, 0, 300, 60);
        _objects.Rebuild(); await Frames();
        _waterDepth = 300;
        FillWater(new Vector2I(CellOf(300), CellOf(200)));
        int wx0 = int.MaxValue, wx1 = int.MinValue, wy0 = int.MaxValue, wy1 = int.MinValue;
        for (int x = -6; x <= 45; x++) for (int y = -6; y <= 33; y++)
            if (_water.DepthAt(x, y) > 1) { wx0 = Math.Min(wx0, x); wx1 = Math.Max(wx1, x); wy0 = Math.Min(wy0, y); wy1 = Math.Max(wy1, y); }
        double lvl = _water.Bodies.Count > 0 ? _water.Bodies[0].Level - G0 : 0;
        // 15 cm cells 2..37 and 2..24 hold water: exactly the inner faces (30..570, 30..370 uu)
        Check("brim: water reaches every wall", wx0 == 2 && wx1 == 37 && wy0 == 2 && wy1 == 24, $"x {wx0}..{wx1}, y {wy0}..{wy1}, level {lvl:0} cm, {_status.Text}");
        _water.Rebuild();
        Look(300, -500, G0 + 700, 90, -45); await Frames(); await Shot("water_brim");
        _waterDepth = 50;

        // flying: no auto landing, but never below the ground (eye at least FlyCamera.FloorClearance above it)
        SetTool(Tool.Select);
        _camera.SetWalking(false);
        var flyUnder = _camera.TestKeepAbove(WorldCoords.FromUnreal(-2000, -2000, G0 - 100));
        Check("flying: a move into the ground stops above it, still flying", !_camera.Walking && Mathf.Abs(flyUnder.Y - (float)(G0 / 100 + FlyCamera.FloorClearance)) < 0.05f, $"y {flyUnder.Y:0.00}, ground {G0 / 100:0.00}");
        var high = WorldCoords.FromUnreal(-2000, -2000, G0 + 400);
        Check("flying: 4 m up stays where it is", _camera.TestKeepAbove(high).DistanceTo(high) < 0.01f && !_camera.Walking, "");

        // PO 2026-12-16: on a landscape map flying goes through hills and stops only at the map's lowest point
        _landscape.Load(1); UpdateFlyFloor();
        if (_landscape.LowestZ is double lz && _camera.FlyFloorY is float ffy)
        {
            var below = _camera.TestKeepAbove(WorldCoords.FromUnreal(0, 0, (float)lz - 500));
            var inHill = WorldCoords.FromUnreal(0, 0, (float)lz + 300);
            Check("landscape: flying stops at the lowest point, passes through hills", Mathf.Abs(below.Y - (ffy + FlyCamera.FloorClearance)) < 0.05f && _camera.TestKeepAbove(inHill).DistanceTo(inHill) < 0.01f,
                  $"below -> {below.Y:0.00}, floor {ffy:0.00}");
        }
        else Check("landscape: flying floor set", false, "no landscape 1");
        _landscape.Load(3);
        {   // the base world's trees: fixed spots from the level (96 cedars, 56 far pines on world 3)
            var cedars = _landscape.FindChild("Cedars", true, false) as MultiMeshInstance3D;
            var pines = _landscape.FindChild("Pines", true, false) as MultiMeshInstance3D;
            Check("world 3: tree stand-ins at the game's spots (96 cedars, 56 background pines)", cedars?.Multimesh.InstanceCount == 96 && pines?.Multimesh.InstanceCount == 56,
                  $"cedars {cedars?.Multimesh.InstanceCount}, pines {pines?.Multimesh.InstanceCount}");
        }
        _landscape.Load(0); UpdateFlyFloor();
        // 3.1: a held ramp runs along the view, rising away from the camera; for each of four view directions
        {
            bool ok = true; string why = "";
            foreach (float vy in new[] { 0f, 90f, 180f, 270f })
            {
                Look(0, 0, G0 + 300, vy, -20); await Frames();
                Hold(Prefabs.Get("ramp")); FollowView();
                var (ax, _, _) = _template.UnrealAxes();
                var f = -_camera.GlobalBasis.Z;
                float along = ax.X * f.X + ax.Y * f.Z;
                if (!(along > 0.9f && ax.Z > 0)) { ok = false; why += $" view {vy}: along {along:0.00} up {ax.Z:0.00};"; }
            }
            SetTool(Tool.Select);
            Check("held ramp: along the view, rising away from the camera", ok, why);
        }
        // feature 4.4: switching the base world from the map settings
        {
            int objs = _objects.Objects.Count;
            SetBaseWorld(2); await Frames(2);
            bool sf = _project.Superflat; _project.Superflat = true; UpdateFlyFloor();
            var hillIn = WorldCoords.FromUnreal(0, 0, (float)(_landscape.HeightAtUnreal(0, 0) ?? 0) - 100);
            Check("base world with Superflat: flying passes through the hills", _camera.TestKeepAbove(hillIn).DistanceTo(hillIn) < 0.01f || hillIn.Y < (_camera.FlyFloorY ?? 1e9f) + 1, $"floor {_camera.FlyFloorY}");
            _project.Superflat = sf; UpdateFlyFloor();
            bool on = _landscape.Level == 2 && _project.BaseWorld == 2 && _camera.FlyFloorY != null && IsInstanceValid(_boundsFrame) && _objects.Objects.Count == objs;
            SetBaseWorld(0); await Frames(2);
            Check("base world: switch to Grass hills and back (landscape, border, flying floor; objects kept)", on && _landscape.Level == 0 && _camera.FlyFloorY == null && _project.BaseWorld == 0, $"level {_landscape.Level}");
        }

        // superflat grid
        _project.Superflat = true; _dirt.Superflat = true; _dirt.Rebuild();
        Look(0, -3000, -3200 + 400, 90, -20); await Frames(); await Shot("superflat_grid");
        Check("superflat: grid material", _dirt.FindChildren("*", "MeshInstance3D", true, false).Any(n => n is MeshInstance3D m && m.MaterialOverride is ShaderMaterial), "");

        // goal: lifted over dirt; its target height by dragging the handle
        _objects.Objects.Clear(); _water.Bodies.Clear();
        _dirt.SetState(new[] { new DirtAreas.Area(VoxOf(-6300), VoxOf(-6300), VoxOf(-5700), VoxOf(-5700), 80) }, Array.Empty<DirtAreas.Sphere>());
        var gl = PlacedObject.Create(Prefabs.Get("goal_area"), Vector3.Zero);
        gl.Position = new Vector3(-6000, -6000, (float)G0);
        LiftGoalOverDirt(gl);
        double dirtTop = _dirt.SurfaceUu(VoxOf(-6000), VoxOf(-6000));
        Check("goal on dirt: 5 cm over the game dirt", Mathf.Abs(gl.Position.Z - (float)(dirtTop + 20)) < 0.5f, $"goal {gl.Position.Z:0}, dirt {dirtTop:0}");
        _objects.Objects.Add(gl); _objects.Rebuild(); _objects.SetSelection(new[] { gl }); UpdateProps();
        SetTool(Tool.Select);
        Look(-6900, -6900, gl.Position.Z + 500, 45, -25); await Frames(); UpdateGizmo();
        _aimOverride = _goalHandleScreen; UpdateGizmo();
        bool gd = StartGoalDrag();
        FeedGoalDrag(_goalDragDir.Normalized() * _goalDragDir.Length() * 50);
        EndGoalDrag();
        Check("goal: drag the target up 50 cm", gd && Math.Abs(TargetOf(gl) - 55) < 0.5, $"grabbed {gd}, target {TargetOf(gl)}");
        // the target plane never goes below the box: dragging far down stops at the box's bottom
        StartGoalDrag();
        FeedGoalDrag(-_goalDragDir.Normalized() * _goalDragDir.Length() * 500);
        EndGoalDrag();
        Check("goal: the plane stays inside the box", TargetOf(gl) >= 0 && BoxBottom(gl).Z + TargetOf(gl) >= BoxBottom(gl).Z, $"target {TargetOf(gl)}, box bottom {BoxBottom(gl).Z:0}");

        _aimOverride = centre;
        await Frames(); UpdateGizmo(); await Shot("goal_target");
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());

        // climb rungs: a 4.9 m helper -> tops 1.3 / 3.1 / 4.9 m, 1.1 m apart, sticking out 65 cm
        var cr = PlacedObject.Create(Prefabs.Get("climb_rungs"), Vector3.Zero);   // yaw 0: sticks out along +X from its pivot
        cr.Position = new Vector3(0, 0, (float)(G0 + 245));
        var balls = SceneExporter.RungSpheres(cr).ToList();
        var bottom = cr.Position + cr.TurnedOffset() - new Vector3(0, 0, cr.Size.Z / 2);
        var face = cr.Position + cr.TurnedOffset() - new Vector3(cr.Size.X / 2, 0, 0);
        var tops = balls.Select(b => Formats.GameUnits.Z0 + (b.Z + b.R) * Formats.GameUnits.Voxel - bottom.Z).ToList();
        Check("climb rungs: 3 balls, tops at 1.3 / 3.1 / 4.9 m", balls.Count == 3 && Math.Abs(tops[0] - 130) < 1 && Math.Abs(tops[1] - 310) < 1 && Math.Abs(tops[2] - 490) < 1,
              string.Join(", ", tops.Select(t => $"{t:0}")));
        var sides = balls.Select(b => b.Y * Formats.GameUnits.Voxel - cr.Position.Y).ToList();
        double outMost = (balls[0].X + balls[0].R) * Formats.GameUnits.Voxel - face.X;
        Check("climb rungs: r 30 cm, alternate left / right 1.1 m apart, stick out 65 cm, a core in each", Math.Abs(balls[0].R * Formats.GameUnits.Voxel - 30) < 0.5
              && sides[0] * sides[1] < 0 && sides[0] * sides[2] > 0 && Math.Abs(Math.Abs(sides[0]) - 55) < 0.5 && Math.Abs(outMost - 65) < 0.5
              && SceneExporter.LadderCores(cr).Count() == balls.Count + 1,
              $"sides {string.Join(", ", sides.Select(t => $"{t:0}"))}, out {outMost:0.0}");

        // ladder: 8.5 m -> 5 dirt balls, tops 1.3 / 3.1 / 4.9 / 6.7 / 8.5 m, 110 cm apart, 65 cm out of its +Y face
        var cw = PlacedObject.Create(Prefabs.Get("ladder"), new Vector3(0, 0, (float)G0 + 425));
        var cwb = SceneExporter.LadderSpheres(cw).ToList();
        double cwBottom = cw.Position.Z - cw.Size.Z / 2, cwFace = cw.Position.Y + cw.Size.Y / 2;
        var cwTops = cwb.Select(b => Formats.GameUnits.Z0 + (b.Z + b.R) * Formats.GameUnits.Voxel - cwBottom).ToList();
        var cwOut = cwb.Select(b => (b.Y + b.R) * Formats.GameUnits.Voxel - cwFace).ToList();
        var cwSide = cwb.Select(b => b.X * Formats.GameUnits.Voxel - cw.Position.X).ToList();
        Check("ladder: 5 balls 1.3 / 3.1 / 4.9 / 6.7 / 8.5 m, 65 cm out, 110 cm apart", cwb.Count == 5 && Math.Abs(cwTops[0] - 130) < 1 && Math.Abs(cwTops[1] - 310) < 1
              && Math.Abs(cwTops[4] - 850) < 1 && cwOut.All(v => Math.Abs(v - 65) < 0.5) && Math.Abs(cwSide[0] + 55) < 0.5 && Math.Abs(cwSide[1] - 55) < 0.5,
              $"tops {string.Join(", ", cwTops.Select(t => $"{t:0}"))}, out {cwOut[0]:0.0}, sides {cwSide[0]:0}/{cwSide[1]:0}");
        var cores = SceneExporter.LadderCores(cw).ToList();
        // the bottom ball has two cores (0° and 45°), the others one
        var coreBalls = new[] { cwb[0] }.Concat(cwb).ToList();
        bool coresInside = cores.Count == cwb.Count + 1 && Mathf.Abs(Mathf.Wrap(cores[1].Yaw - cores[0].Yaw, -180, 180) - 45) < 0.01f && cores.Zip(coreBalls).All(t =>
        {
            var cc = t.First.Position + t.First.TurnedOffset();
            var bc = new Vector3((float)(t.Second.X * Formats.GameUnits.Voxel), (float)(t.Second.Y * Formats.GameUnits.Voxel), (float)(Formats.GameUnits.Z0 + t.Second.Z * Formats.GameUnits.Voxel));
            // the cube fills the ball as the game builds it (r 30 + 15 dirt lift): its faces stay inside, the corners may poke out
            // (a bigger core leaves less dirt to dig)
            return cc.DistanceTo(bc) < 0.5f && t.First.Size.X / 2 < (t.Second.R + Formats.GameUnits.DirtLift) * Formats.GameUnits.Voxel;
        });
        Check("ladder: a dirt blocker core inside every ball, the bottom one doubled at 45°", coresInside, $"{cores.Count} cores, size {(cores.Count > 0 ? cores[0].Size : default)}");

        // walls stack (a wall aimed at the middle of a wall's top did not land on it)
        _objects.Objects.Clear();
        bool ssnapW = _snap; _snap = true;
        Hold(Prefabs.Get("wall"));
        var sw1 = _template.Clone(); sw1.Yaw = 0; _template.Yaw = 0; _followYaw = null; sw1.Position = new Vector3(180f, 30f, (float)G0 + sw1.Size.Z / 2); AlignToWaterGrid(sw1, size: true);
        _objects.Objects.Add(sw1); _objects.Rebuild(); await Frames();
        var swTop = sw1.Position + new Vector3(37, 4, sw1.Size.Z / 2);   // off-centre on the top face
        Look(swTop.X - 150, swTop.Y, swTop.Z + 250, 0, -60); await Frames();
        _aimOverride = Screen(swTop); SetTool(Tool.Place);
        UpdateGhost();
        var sg2 = _ghost;
        Check("walls stack: a wall aimed at a wall's top sits exactly on it", sg2 != null && Mathf.Abs(sg2.Position.X - sw1.Position.X) < 0.5f && Mathf.Abs(sg2.Position.Y - sw1.Position.Y) < 0.5f
              && Mathf.Abs(sg2.Position.Z - sg2.Size.Z / 2 - (sw1.Position.Z + sw1.Size.Z / 2)) < 0.5f, sg2 == null ? "no ghost" : $"wall {sw1.Position}, ghost {sg2.Position}");
        sw1.Yaw = 90; _objects.Rebuild(); await Frames();
        swTop = sw1.Position + new Vector3(4, 37, sw1.Size.Z / 2);   // the wall now runs along Y
        Look(swTop.X - 150, swTop.Y, swTop.Z + 250, 0, -60); await Frames();
        _aimOverride = Screen(swTop); UpdateGhost(); sg2 = _ghost;
        Check("walls stack: also when the lower wall is turned 90°", sg2 != null && Mathf.Abs(Mathf.Wrap(sg2.Yaw - 90, -180, 180)) < 0.1f && Mathf.Abs(sg2.Position.X - sw1.Position.X) < 0.5f && Mathf.Abs(sg2.Position.Y - sw1.Position.Y) < 0.5f
              && Mathf.Abs(sg2.Position.Z - sg2.Size.Z / 2 - (sw1.Position.Z + sw1.Size.Z / 2)) < 0.5f, sg2 == null ? "no ghost" : $"wall {sw1.Position} yaw 90, ghost {sg2.Position} yaw {sg2.Yaw}");
        // after a zoop, the next wall still snaps to the end of the row (it did not)
        _objects.Objects.Clear(); _objects.Rebuild(); await Frames();
        Look(0, -600, G0 + 900, 0, -70); await Frames();
        var zs = new Vector3(180f, 30f, (float)G0); _aimOverride = Screen(zs); UpdateGhost();
        StartZoop();
        _aimOverride = Screen(zs + new Vector3(2.3f * 400f, 0, 0)); UpdateZoop(); EndZoop(); await Frames();
        var last = _objects.Objects.OrderBy(o => o.Position.X).Last();
        var endAim = last.Position + new Vector3(last.Size.X / 2 - 15, 0, last.Size.Z / 2);
        Look(endAim.X - 300, endAim.Y - 300, endAim.Z + 400, 45, -50); await Frames();
        _aimOverride = Screen(endAim); UpdateGhost();
        var sg3 = _ghost;
        Check("zoop then snap: the next wall continues the row", _objects.Objects.Count == 3 && sg3 != null
              && Mathf.Abs(sg3.Position.X - (last.Position.X + last.Size.X)) < 1 && Mathf.Abs(sg3.Position.Y - last.Position.Y) < 1 && Mathf.Abs(sg3.Position.Z - last.Position.Z) < 1,
              sg3 == null ? $"{_objects.Objects.Count} walls, no ghost" : $"{_objects.Objects.Count} walls, last {last.Position}, ghost {sg3.Position}");
        SetTool(Tool.Select); _objects.Objects.Clear(); _objects.Rebuild(); _snap = ssnapW; _aimOverride = centre;

        // water grid: wall edges land on the game's 15 cm water grid, at 0° and 90°; a 45° wall is left alone
        bool snapWas = _snap; _snap = true;
        var wg = PlacedObject.Create(Prefabs.Get("wall"), new Vector3(123.4f, 77.7f, (float)G0 + 150));
        wg.Size = new Vector3(407, 58, 300);
        AlignToWaterGrid(wg, size: true);
        Check("water grid: wall at 0° on the grid", OnWaterGrid(wg) && Mathf.Abs(wg.Size.X - 405f) < 0.01f && Mathf.Abs(wg.Size.Y - 60f) < 0.01f, $"{wg.Position} {wg.Size}");
        wg.Yaw = 90; wg.Position = new Vector3(531.1f, -212.9f, wg.Position.Z);
        AlignToWaterGrid(wg, size: false);
        Check("water grid: wall at 90° on the grid", OnWaterGrid(wg), $"{wg.Position}");
        wg.Yaw = 45;
        Check("water grid: 45° wall left alone, counts as off the grid", !AlignToWaterGrid(wg, size: true) && !OnWaterGrid(wg), "");
        _snap = snapWas;

        // typing in a text field does not fly
        var field = new LineEdit();
        _hud.AddChild(field);
        field.GrabFocus();
        await Frames();
        var before = _camera.Position;
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.C, PhysicalKeycode = Key.C, Pressed = true });
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.C, PhysicalKeycode = Key.C, Pressed = false });
        Check("typing: C in a text field does not sink the camera", _camera.Position.DistanceTo(before) < 0.01f, $"moved {_camera.Position.DistanceTo(before):0.00} m");
        field.QueueFree();

        // removing dirt and water: Delete tool on water, a ball, an area; Del in a dirt tool; undo
        _objects.Objects.Clear(); _objects.Rebuild(); _water.Bodies.Clear();
        _dirt.SetState(new[] { new DirtAreas.Area(VoxOf(5000), VoxOf(5000), VoxOf(5600), VoxOf(5600), 60) },
                       new[] { new DirtAreas.Sphere(VoxOf(6500) + 0.5, VoxOf(5300) + 0.5, Formats.GameUnits.WorldZToVoxel(G0) + 2, 6) });
        _water.Bodies.Add(_water.MakeBody(new Vector2I(CellOf(5000), CellOf(6500)), new Vector2I(CellOf(5600), CellOf(7000)), 40));
        _water.Rebuild(); await Frames();
        SetTool(Tool.Delete);
        async Task<Vector2> AimDown(double x, double y) { Look(x, y, G0 + 900, 0, -89); await Frames(); centre = GetViewport().GetVisibleRect().Size / 2; _aimOverride = centre; return centre; }
        var at1 = await AimDown(5300, 6750);
        string tk1 = AimedTerrain(at1).Kind.ToString();
        DeleteAt(at1);
        Check("delete tool: water", _water.Bodies.Count == 0, $"aimed {tk1}, {_status.Text}");
        var at2 = await AimDown(6500, 5300);
        string tk2 = AimedTerrain(at2).Kind.ToString();
        DeleteAt(at2);
        Check("delete tool: dirt ball", _dirt.Spheres.Count == 0, $"aimed {tk2}, {_status.Text}");
        _dirt.Rebuild(); await Frames();
        var at3 = await AimDown(5300, 5300);
        SetTool(Tool.DirtSphere);
        HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = at3 });
        Check("right click in a dirt tool puts it away and removes nothing", _tool == Tool.Select && _dirt.Areas.Count == 1, $"{_tool}, {_status.Text}");
        SetTool(Tool.DirtSphere);
        bool rc = HandleToolInput(new InputEventKey { Keycode = Key.Delete, Pressed = true });
        Check("Del in a dirt tool: dirt area", rc && _dirt.Areas.Count == 0, $"{_status.Text}");
        UndoRedo(false);
        Check("undo brings the area back", _dirt.Areas.Count == 1, "");
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        SetTool(Tool.Select);

        // double click: the connected objects of the same kind (playtest 1; it took every one on the map)
        _objects.Objects.Clear();
        float bw = Prefabs.Get("block").Size.X;
        for (int k = 0; k < 4; k++) PutAt("block", 7000 + k * bw, -7000);
        var odd = PutAt("block", 7000, -7000 - bw * 1.5f); odd.Size *= 2;   // touches, another size
        PutAt("block", 7000 + 6 * bw, -7000);                              // the same, apart
        var paint = PutAt("block", 7000 - bw, -7000); paint.Material = "steel";   // touches, another material
        _objects.Rebuild(); await Frames();
        await AimDown(7000, -7000);
        var cAim = Screen(new Vector3(7000, -7000, (float)(G0 + 20)));
        SelectAt(cAim, false, same: true);
        Check("double click: the 5 connected blocks of that material, of every size", _objects.Selected.Count == 5 && _objects.Selected.Contains(odd) && !_objects.Selected.Contains(paint), $"{_objects.Selected.Count}");
        _objects.SetSelection(Array.Empty<PlacedObject>());
        // water sweep: a flat rectangle between aimed ground points, like the select box; the
        // wheel sets the depth while sweeping; aiming at the sky keeps the last ground corner
        SetTool(Tool.Water); _waterPool = false;
        _water.Bodies.Clear(); _waterDepth = 10;
        bool snapWas2 = _snap; _snap = true;
        Look(5000, -5000, G0 + 300, 0, -25); await Frames();
        void Mouse(Vector2 at, bool down)
        {
            _aimOverride = at;
            HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
        }
        var mid = GetViewport().GetVisibleRect().Size / 2;
        float gs = (float)_dirt.SurfaceUu(180, -170);   // the collision surface (aiming at G0 landed a corner further)
        Mouse(Screen(new Vector3(5400, -5100, gs)), true); await Frames();
        _aimOverride = Screen(new Vector3(5700, -4800, gs)); UpdateHoverAndHint(); await Frames();
        OnWheel(1); OnWheel(1); await Frames();   // 10 -> 30 cm while sweeping
        Look(5000, -5000, G0 + 300, 0, 30); _aimOverride = mid; await Frames();   // now aiming at the sky
        Mouse(mid, false); await Frames();
        var sb = _water.Bodies.Count == 1 ? _water.Bodies[0] : default;
        Check("water sweep: flat box from spike to spike, the sky keeps the ground corner, the wheel sets the depth",
            _water.Bodies.Count == 1 && sb.X0 == 360 && sb.X1 == 379 && sb.Y0 == -340 && sb.Y1 == -321 && Math.Abs(sb.Level - (_dirt.SurfaceUu(180, -170) + 30)) < 2,
            $"{_water.Bodies.Count} bodies, x {sb.X0}..{sb.X1} want 360..379, y {sb.Y0}..{sb.Y1} want -340..-321, depth {sb.Level - _dirt.SurfaceUu(180, -170):0} want 30");
        _snap = snapWas2;
        {   // Shattered Dam Wall: a wall face 3 cm off the water grid; the sweep's first dot lies just inside the wall, so its
            // column is partly wall. The box came out as that one column; the fill now starts from the nearest free column.
            _water.Bodies.Clear();
            Piece("wall", 7052, -5000, 7052, -4000, 300, 100); _objects.Rebuild(); await Frames();   // face at x 7002
            var c0 = new Vector2I(467, -333); var c1 = new Vector2I(440, -300);   // dots (70.05, -49.95) and (66.00, -45.00) m
            var (wa, wb) = WaterCornerCells(c0, c1);
            var wst = new Vector2I(wb.X, wa.Y);
            var wbox = new WaterLayer.Body(wa.X, wa.Y, wb.X, wb.Y, _water.Ground(wa.X, wa.Y) + 50);
            var (_, wcells, _) = ComputeFill(wst, int.MaxValue, rays: 5, clip: wbox);
            int want = (wb.X - wa.X + 1) * (wb.Y - wa.Y + 1);
            Check("water sweep: a first dot just inside a wall still fills the box", wcells >= want - (wb.Y - wa.Y + 1), $"{wcells} of {want} columns, start {wst}");
            _objects.Objects.Clear(); _objects.Rebuild(); await Frames();
        }
        // the same sweep with a wall across the box        // the same sweep with a wall across the box: water only on the start's side (a dam at an angle in a valley)
        _water.Bodies.Clear();
        Piece("wall", 5460, -5400, 5460, -4600, 300, 60); _objects.Rebuild(); await Frames();
        Look(5000, -5000, G0 + 200, 0, -10); await Frames();
        Mouse(Screen(new Vector3(5300, -5000, (float)G0)), true); await Frames();
        _aimOverride = mid; await Frames();
        Mouse(mid, false); await Frames();
        int wxMax = _water.Bodies.Count > 0 ? _water.Bodies.Max(b => b.X1) : -1, wxMin = _water.Bodies.Count > 0 ? _water.Bodies.Min(b => b.X0) : -1;
        Check("water sweep: a wall across the box stops the water", _water.Bodies.Count > 0 && Math.Abs(wxMin - CellOf(5300)) <= 2 && wxMax < CellOf(5430),
            $"{_water.Bodies.Count} bodies, x {wxMin}..{wxMax}, wall face at cell {CellOf(5430)}, {_status.Text}");
        _objects.Objects.Clear(); _objects.Rebuild(); await Frames();
        {   // a valley-sized box (60 x 60 m): how long the release takes
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var big = new WaterLayer.Body(CellOf(-3000), CellOf(-3000), CellOf(3000), CellOf(3000), G0 + 300);
            var (_, bigCells, _) = ComputeFill(new Vector2I(CellOf(0), CellOf(0)), int.MaxValue, rays: 5, clip: big);
            GD.Print($"INFO water sweep 60 x 60 m box: {bigCells} cells in {sw.ElapsedMilliseconds} ms");
            Check("water sweep: a 60 x 60 m box fills in under 2 s", bigCells > 120000 && sw.ElapsedMilliseconds < 2000, $"{bigCells} cells, {sw.ElapsedMilliseconds} ms");
        }
        _water.Bodies.Clear(); _water.Rebuild(); _waterDepth = 50;
        // standing water volume limit: 136,000 m³ played; 30 cm columns
        _water.Bodies.Clear();
        _water.Bodies.Add(new WaterLayer.Body(0, 0, 19, 19, _dirt.SurfaceUu(0, 0) + 100));   // 3 x 3 m, 1 m deep
        double v9 = _water.VolumeM3();
        _water.Bodies.Add(new WaterLayer.Body(0, 0, 19, 19, _dirt.SurfaceUu(0, 0) + 100));   // the same again: counted once
        double v9b = _water.VolumeM3();
        _water.Bodies.Clear(); _water.Bodies.Add(new WaterLayer.Body(-400, -400, -61, -61, G0 + 5000));   // 51 x 51 m, 50 m
        bool under = WaterVolumeWarning() == null;
        _water.Bodies.Clear(); _water.Bodies.Add(new WaterLayer.Body(-400, -400, -41, -41, G0 + 5000));   // 54 x 54 m, 50 m
        string over = WaterVolumeWarning();
        Check("water volume: 3 x 3 x 1 m = 9 m³ (overlap once); warning above 136,000 m³ only",
            Math.Abs(v9 - 9) < 0.01 && Math.Abs(v9b - 9) < 0.01 && under && over != null, $"{v9:0.00} / {v9b:0.00} m³, under ok {under}, over: {over}");
        _water.Bodies.Clear(); _water.Rebuild();
        // water tool: the aim marker shows while holding the tool
        Look(7300, -7600, G0 + 500, 90, -40); await Frames(); UpdateGizmo(); await Shot("water_marker");
        SetTool(Tool.Select);

        // prefab menu: Tab closes it while its search box has the keyboard; a click outside the panel closes it
        _aimOverride = null;
        OpenMenu(); await Frames(); await Frames();
        bool focused = TypingInField();
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Tab, PhysicalKeycode = Key.Tab, Pressed = true });
        await Frames();
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Tab, PhysicalKeycode = Key.Tab, Pressed = false });
        Check("prefab menu: Tab closes it (search focused)", focused && !_menu.Visible, $"search focused {focused}, open {_menu.Visible}");
        OpenMenu(); await Frames(); await Frames();
        var corner = new Vector2(8, GetViewport().GetVisibleRect().Size.Y - 8);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = corner, GlobalPosition = corner });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = corner, GlobalPosition = corner });
        await Frames();
        Check("prefab menu: a click outside closes it", !_menu.Visible, "");
        if (_menu.Visible) CloseMenu();
        _aimOverride = centre;

        // hotbar scrolling: from nothing in hand, down -> slot 1, again -> slot 2, up -> slot 1
        SetTool(Tool.Select);
        ScrollHotbar(1); int h1 = _hotbar.Active; var p1 = _template?.PrefabId;
        ScrollHotbar(1); int h2 = _hotbar.Active;
        ScrollHotbar(-1); int h3 = _hotbar.Active;
        Check("hotbar scroll", h1 == 0 && h2 == 1 && h3 == 0 && p1 == _hotbar.Ids[0], $"{h1} {h2} {h3} ({p1})");
        SetTool(Tool.Select);

        // Test in game shows its steps first
        Settings.ShowTestTutorial = true;
        TestInGame();
        await Frames(); await Shot("test_tutorial");
        Check("test in game: steps dialog", DialogOpen(), "");
        await Frames();
        Check("needs bar: inside the top-left panel", _needsBar.GetParent()?.GetParent() == _topLeft, "");

        GD.Print(fails == 0 ? "ROUND2 ALL PASS" : $"ROUND2 {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
