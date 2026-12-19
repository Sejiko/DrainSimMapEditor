using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// `--test-round1 DIR` (on a temporary level, e.g. `--level 0 --test-round1 /tmp/shots`): checks the round 1
/// tools without a person: water fill (closed and open room), gizmo drags (move, rotate, scale), the axis toggle, ramp
/// edge snapping and zoop, the paint tool, the goal's properties. Prints PASS / FAIL lines and saves screenshots to DIR.
/// </summary>
public partial class EditorScreen
{
    async void TestRound1AndQuit(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        int fails = 0; _testZoopNow = true;   // rows at once (the hold time is tested in --test-pipe)
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Shot(string name)
        {
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
        }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        // the screen centre from the current window size: the window can still grow after the test starts (it opened at
        // 1280 x 720 and became 2304 x 1296 on the product owner's display, so a centre taken once aimed beside the room)
        Vector2 Centre() => GetViewport().GetVisibleRect().Size / 2;
        _aimOverride = Centre();
        _focusLost = false;
        _testLeftHeld = true;   // the left button counts as held (zoop rows end when it is up)

        await Frames(5);
        _objects.Objects.Clear(); _water.Bodies.Clear();
        double G0 = GroundAt(0, 0);

        // ---- water fill: a closed 6 x 4 m room, then the same with a gap
        Piece("wall", 0, 0, 600, 0, 200, 60); Piece("wall", 600, 0, 600, 400, 200, 60);
        Piece("wall", 600, 400, 0, 400, 200, 60); var gapWall = Piece("wall", 0, 400, 0, 0, 200, 60);
        _objects.Rebuild(); await Frames();
        _waterDepth = 50;
        FillWater(new Vector2I(CellOf(300), CellOf(200)));
        int cells = 0;
        for (int x = CellOf(-100); x <= CellOf(700); x++) for (int y = CellOf(-100); y <= CellOf(500); y++) if (_water.DepthAt(x, y) > 1) cells++;
        Check("fill closed room", _water.Bodies.Count > 0 && cells is > 600 and < 1040, $"bodies {_water.Bodies.Count}, wet 15 cm cells {cells} (inside about 816): {_status.Text}");
        _water.Rebuild();
        Look(-500, -500, G0 + 600, 40, -35); await Frames(); await Shot("water_fill");
        Look(300, 200, G0 + 800, 0, -89); await Frames();
        _aimOverride = Centre();
        {   // the Pool gizmo (PO 2026-12-19: only the level changes): one handle, stops at the floor and the overflow, fills again
            var tp = TerrainProxyAt(Centre());
            _objects.SetSelection(new PlacedObject[] { tp }); SetTool(Tool.Move); await Frames(2);
            bool snapWasP = _snap; _snap = true;
            foreach (bool gauge in new[] { false, true })
            {
                PoolGauge = gauge; _poolInfo = null; UpdateGizmo();
                var info = InfoOf(SelectedPool);
                string style = gauge ? "B gauge" : "A arrow";
                Check($"Pool gizmo {style}: one level handle, floor and overflow found", _handles.Count == 1 && Math.Abs(info.Floor - G0) < 20
                      && info.SpillFound && Math.Abs(info.Spill - (G0 + 200)) < 20, $"handles {_handles.Count}, floor {info.Floor - G0:0}, overflow {info.Spill - G0:0} cm above ground ({info.Ms} ms)");
                double lv0 = _water.Bodies[0].Level;
                _hotHandle = 0; StartGizmoDrag(); FeedGizmoDrag(_dragDir * 60); EndGizmoDrag(); await Frames(2);
                double lv1 = _water.Bodies[0].Level;
                Check($"Pool gizmo {style}: drag up 60 cm raises the level (15 cm steps), the room fills again", lv1 - lv0 is > 45 and < 75
                      && Math.Abs(lv1 / 15 - Math.Round(lv1 / 15)) < 1e-3 && _water.Bodies.All(b => b.Pool && b.Level == lv1) && SelectedPool != null,
                      $"{lv0 - G0:0} -> {lv1 - G0:0} cm, bodies {_water.Bodies.Count}: {_status.Text}");
                _hotHandle = 0; StartGizmoDrag(); FeedGizmoDrag(_dragDir * 5000); EndGizmoDrag(); await Frames(2);
                double lv2 = _water.Bodies[0].Level;
                Check($"Pool gizmo {style}: dragged far up it stops at the wall top", Math.Abs(lv2 - (G0 + 200)) < 2, $"{lv2 - G0:0} cm (walls 200)");
                _hotHandle = 0; StartGizmoDrag(); FeedGizmoDrag(_dragDir * -5000); EndGizmoDrag(); await Frames(2);
                double lv3 = _water.Bodies[0].Level;
                Check($"Pool gizmo {style}: dragged far down it stops above the floor", _water.Bodies.Count > 0 && lv3 > G0 && lv3 < G0 + 20, $"{lv3 - G0:0} cm");
                UndoRedo(false); UndoRedo(false); UndoRedo(false); await Frames(2);
                Check($"Pool gizmo {style}: undo brings the level back", _water.Bodies.Count > 0 && Math.Abs(_water.Bodies[0].Level - lv0) < 0.5, $"{_water.Bodies[0].Level - G0:0} cm (was {lv0 - G0:0})");
                _objects.SetSelection(new PlacedObject[] { TerrainProxyAt(Centre()) }); await Frames(2);
            }
            {   // the Water tool in Pool mode (the wheel): a click on the pool selects it, its gizmo shows, F7 switches it
                SetTool(Tool.Water); _waterPool = true; _objects.SetSelection(System.Array.Empty<PlacedObject>()); PoolGauge = false;
                bool took = PoolToolClick(Centre());
                Look(300, -500, G0 + 400, 90, -30); await Frames(); UpdateGizmo();   // from the side: the handle is upright
                float segA = _handles.Count == 1 ? _handles[0].Screen[0].DistanceTo(_handles[0].Screen[^1]) : 0;
                HandleToolInput(new InputEventKey { Keycode = Key.F7, Pressed = true }); UpdateGizmo();
                float segB = _handles.Count == 1 ? _handles[0].Screen[0].DistanceTo(_handles[0].Screen[^1]) : 0;
                Check("Water tool, Pool mode: a click on a pool shows its level gizmo, F7 switches arrow / gauge", took && PoolInWaterTool && PoolGauge && segA > 0 && segB > 0 && Math.Abs(segA - segB) > 5,
                      $"took {took}, handle {segA:0} px -> {segB:0} px, gauge {PoolGauge}");
                Look(300, 200, G0 + 800, 0, -89); await Frames();
                double wl0 = _water.Bodies[0].Level;
                _hotHandle = 0; bool wd = PoolToolClick(Centre()); FeedGizmoDrag(_dragDir * 30); EndGizmoDrag(); await Frames(2);
                Check("Water tool, Pool mode: dragging the handle sets the level (no new fill)", wd && _water.Bodies[0].Level - wl0 is > 20 and < 40 && _water.GroupOf(_water.Bodies[0]).Count == _water.Bodies.Count,
                      $"{wl0 - G0:0} -> {_water.Bodies[0].Level - G0:0} cm, bodies {_water.Bodies.Count}");
                UndoRedo(false); await Frames(2);
                gapWall = _objects.Objects.First(o => o.PrefabId == "wall" && o.Position == gapWall.Position);
                SetTool(Tool.Move); _waterPool = false;
            }
            PoolGauge = false; _snap = snapWasP; _objects.SetSelection(System.Array.Empty<PlacedObject>());
            // a floor piece under the pool: the click takes the water in front of it, V then the floor (PO 2026-12-19:
            // after the Q wheel a click on the dam's pool selected the floor under it, so F7 had no Pool gizmo to switch)
            var under = Piece("floor", 150, 200, 450, 200, 20, 200); _objects.Rebuild(); await Frames();
            _cycleKey = null; _cycle = 0;
            var first = TerrainProxyAt(Centre());
            Check("click on a pool over a floor piece takes the water", PickObject(Centre()) == null && first is { Kind: TerrainProxy.Kinds.Water },
                  $"object {PickObject(Centre())?.PrefabId ?? "none"}, terrain {first?.Name ?? "none"}");
            CycleAimedObject();
            Check("V after it: the floor piece", PickObject(Centre()) == under, $"object {PickObject(Centre())?.PrefabId ?? "none"}");
            _cycleKey = null; _cycle = 0;
            _objects.Objects.Remove(under); _objects.Rebuild(); await Frames();
            gapWall = _objects.Objects.First(o => o.PrefabId == "wall" && o.Position == gapWall.Position);   // undo put copies in the list
        }
        RemoveWaterAt(Centre());
        Check("remove water", _water.Bodies.Count == 0, $"bodies {_water.Bodies.Count}");
        _objects.Objects.Remove(gapWall); _objects.Rebuild(); await Frames();
        ulong t0 = Time.GetTicksMsec();
        FillWater(new Vector2I(CellOf(300), CellOf(200)));
        ulong ms = Time.GetTicksMsec() - t0;
        // product owner 2026-12-16 (later): Pool needs an enclosing basin; the map edge is no border; capped (no freeze)
        var swp = System.Diagnostics.Stopwatch.StartNew();
        for (int k = 0; k < 5; k++) ComputeFill(new Vector2I(CellOf(300) + k * 200, CellOf(200)), PreviewCap, rays: 1, edgeLeaks: true);
        Check("Pool preview on open ground is cheap (flying with the Pool tool)", swp.ElapsedMilliseconds / 5 < 40, $"{swp.ElapsedMilliseconds / 5} ms per aim");
        Check("Pool in an open room: refused (not enclosed), quickly", _water.Bodies.Count == 0 && _status.Text.Contains("not enclosed") && ms < 1500, $"{ms} ms, {_status.Text}");
        _water.Bodies.Clear(); _water.Rebuild();

        // ---- gizmo: move along X
        _objects.Objects.Clear(); _objects.Rebuild();
        var block = PutAt("block", -800, 0);
        _objects.Rebuild(); await Frames();
        _objects.SetSelection(new[] { block });
        SetTool(Tool.Move);
        Look(-1400, -350, G0 + 350, 30, -25); await Frames();
        UpdateGizmo();
        await Shot("gizmo_move");
        _aimOverride = _handles[0].Screen[1];   // the X arrow's tip
        UpdateGizmo();
        Check("move: X arrow under the aim", _hotHandle == 0, $"hot {_hotHandle}");
        var p0 = block.Position;
        StartGizmoDrag();
        FeedGizmoDrag(_dragDir.Normalized() * _dragDir.Length() * 200);   // 200 uu along X
        EndGizmoDrag();
        // with Snap on, building pieces land on the game's 15 cm water grid
        Check("move: 2 m along the X arrow (on the end facing you), on the water grid", Mathf.Abs(Mathf.Abs(block.Position.X - p0.X) - 200) < WaterGrid && Mathf.Abs(block.Position.Y - p0.Y) < WaterGrid
              && Mathf.Abs(Mathf.PosMod(block.Position.X - block.Size.X / 2 + 0.5f, WaterGrid) - 0.5f) < 0.01f, $"{p0} -> {block.Position}");

        // ---- rotate ring (yaw) and the axis toggle
        SetTool(Tool.Rotate); _aimOverride = Centre(); await Frames(); UpdateGizmo();
        await Shot("gizmo_rotate");
        _aimOverride = _handles[0].Screen[6];
        UpdateGizmo();
        float yaw0 = block.Yaw;
        bool grabbed = StartGizmoDrag();
        FeedGizmoDrag(_dragDir.Normalized() * _dragDir.Length() * 30);   // +30 degrees
        EndGizmoDrag();
        Check("rotate: yaw ring +30°", grabbed && Mathf.Abs(Mathf.Wrap(block.Yaw - yaw0 - 30, -180, 180)) < 0.5f, $"{yaw0} -> {block.Yaw}");

        // ---- scale: Z handle, axis toggle
        SetTool(Tool.Scale); _aimOverride = Centre(); await Frames(); UpdateGizmo();
        UpdateGizmo(); await Shot("gizmo_scale");
        _scaleAxis = 0;
        _aimOverride = _handles.First(h => h.Axis == 2).Screen[1];
        UpdateGizmo();
        var s0 = block.Size;
        StartGizmoDrag();
        FeedGizmoDrag(_dragDir.Normalized() * _dragDir.Length() * 50);   // handle +50 uu: height +100
        EndGizmoDrag();
        Check("scale: Z handle about +1 m height (on the 15 cm water grid with Snap)", Mathf.Abs(block.Size.Z - s0.Z - 100) <= WaterGrid / 2 + 0.5f && Mathf.Abs(block.Size.X - s0.X) < 0.1f, $"{s0} -> {block.Size}");

        // ---- paint
        SetTool(Tool.Paint);
        int metal = Array.FindIndex(Prefabs.Materials, m => m.Id == "metal");
        ChoosePaint(metal);
        await Frames();
        _aimOverride = Screen(block.Position);
        PaintAt(_aimOverride.Value);
        Check("paint: block becomes metal", block.Material == "metal", block.Material);
        _aimOverride = Centre(); await Frames(); await Shot("paint_strip");

        // ---- ramp edge snapping and zoop
        _objects.SetSelection(Array.Empty<PlacedObject>());
        var ramp = PutAt("ramp", -800, 1200);
        ramp.Pitch = 15;
        ramp.Position = ramp.Position with { Z = (float)(G0 + 60) };
        _objects.Rebuild(); await Frames();
        var (ax, ay, az) = ramp.UnrealAxes();
        var high = ramp.Position + ax * ramp.Size.X / 2 + az * ramp.Size.Z / 2;   // the high end's top edge
        Look(high.X - 30, high.Y, high.Z + 250, 0, -89);
        await Frames();
        _aimOverride = Screen(high - ax * 20);
        Hold(Prefabs.Get("ramp"));
        _template.Pitch = 0; _template.Yaw = 90; _followYaw = null;   // turned differently: the snap takes the target's turn
        var ghost = _template.Clone();
        ghost.Position = high;
        bool snapped = SnapToPiece(ghost, high - ax * 20);
        var low = ghost.Position - ghost.UnrealAxes().X * ghost.Size.X / 2 + ghost.UnrealAxes().Z * ghost.Size.Z / 2;
        Check("snap: ramp continues the ramp", snapped && low.DistanceTo(high) < 1 && Mathf.Abs(ghost.Pitch - 15) < 0.01f, $"gap {low.DistanceTo(high):0.0} uu, pitch {ghost.Pitch}");
        // zoop: start at the snapped ghost, pull three ramp lengths further along
        _ghost = ghost;
        StartZoop();
        var far = ghost.Position + new Vector3(ax.X, ax.Y, 0).Normalized() * ghost.Size.X * Mathf.Cos(Mathf.DegToRad(15)) * 3.3f;
        Look(far.X, far.Y, G0 + 900, 0, -89); await Frames();
        _aimOverride = Centre();
        UpdateZoop();
        Check("zoop: a row of 4", _zoopRow?.Count == 4, $"row {_zoopRow?.Count}");
        int before = _objects.Objects.Count;
        EndZoop();
        Check("zoop: placed", _objects.Objects.Count == before + 4, $"{before} -> {_objects.Objects.Count}");
        SetTool(Tool.Select);
        _objects.Rebuild();
        Look(-800, -400, G0 + 400, 90, -10); await Frames(); await Shot("zoop_ramps");

        // ---- goal: size row and name field
        var goal = PutAt("goal_area", 1500, 0);
        _objects.Rebuild(); await Frames();
        _objects.SetSelection(new[] { goal });
        UpdateProps();
        Check("goal: size row", _fields.ContainsKey("s0"), "");
        Check("goal: name field", _props.FindChildren("*", "LineEdit", true, false).Any(n => n is LineEdit le && le.PlaceholderText.StartsWith("Goal")), "");
        Look(1000, -700, G0 + 500, 55, -25); await Frames(); await Shot("goal_props");

        GD.Print(fails == 0 ? "ROUND1 ALL PASS" : $"ROUND1 {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
