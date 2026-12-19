using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Command-line probes and screenshot jobs (tests, pictures for the docs); started from the job table.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- command line helpers
    /// <summary>Test: hold Space, Shift, then Ctrl+S through the real input path and report how the camera moved.</summary>
    async void TestFlyAndQuit()
    {
        async System.Threading.Tasks.Task<Vector3> Hold(params Key[] keys)
        {
            var start = _camera.Position;
            foreach (var k in keys) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, CtrlPressed = keys.Contains(Key.Ctrl) });
            for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var k in keys) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            return _camera.Position - start;
        }
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"space: {await Hold(Key.Space)}");
        GD.Print($"shift: {await Hold(Key.Shift)}");
        GD.Print($"ctrl+s: {await Hold(Key.Ctrl, Key.S)}");
        GD.Print($"ctrl+w: {await Hold(Key.Ctrl, Key.W)}");
        GD.Print($"e: {await Hold(Key.E)}   c: {await Hold(Key.C)}");
        // the ramp: hold W for 3 s, print the speed every half second
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = true });
        var ramp = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 6; i++) { await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout); ramp.Add($"{_camera.Speed:0.0}"); }
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = false });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"ramp m/s every 0.5 s: {string.Join(", ", ramp)}   (min {_camera.MinSpeed}, max {_camera.MaxSpeed}); after letting go: {_camera.Speed:0.0}");
        GetTree().Quit();
    }

    /// <summary>Test: with the mouse captured, press left at the crosshair, strafe sideways (D), release; print the new area.</summary>
    async void TestDirtDragAndQuit()
    {
        SetTool(Tool.Dirt);
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"mouse mode {Input.MouseMode}, aiming at {GroundVoxel(GetViewport().GetVisibleRect().Size / 2)}");
        int before = _dirt.Areas.Count;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(5, 5) });
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = true });
        for (int i = 0; i < 40; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = false });
        GD.Print($"aiming at {GroundVoxel(GetViewport().GetVisibleRect().Size / 2)} before release");
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(5, 5) });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print(_dirt.Areas.Count > before ? $"new area {_dirt.Areas[^1]}" : "no area added");
        GetTree().Quit();
    }

    /// <summary>Test: dirt on dirt stacks up; Ctrl+Z / Ctrl+Y (real key events) undo and redo.</summary>
    async void TestStackAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _dirt.Clear();
        double ground = _dirt.GroundUu(0, 0);
        _dirt.Add(new DirtAreas.Area(-20, -20, 20, 20));
        double one = _dirt.SurfaceUu(0, 0);
        _dirt.Add(new DirtAreas.Area(-8, -8, 8, 8));
        double two = _dirt.SurfaceUu(0, 0);
        GD.Print($"stack: ground {ground:0.0}, one area {one:0.0}, two areas {two:0.0} uu; edge of the lower one stays {_dirt.SurfaceUu(15, 15):0.0}");
        async System.Threading.Tasks.Task Key(Key key, bool shift = false)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true, CtrlPressed = true, ShiftPressed = shift });
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await Key(Godot.Key.Z); GD.Print($"after Ctrl+Z: {_dirt.Areas.Count} areas, top {_dirt.SurfaceUu(0, 0):0.0}");
        await Key(Godot.Key.Z); GD.Print($"after Ctrl+Z: {_dirt.Areas.Count} areas");
        await Key(Godot.Key.Y); GD.Print($"after Ctrl+Y: {_dirt.Areas.Count} areas");
        await Key(Godot.Key.Z, shift: true); GD.Print($"after Ctrl+Shift+Z: {_dirt.Areas.Count} areas, top {_dirt.SurfaceUu(0, 0):0.0}");
        GetTree().Quit();
    }

    /// <summary>Test: walk mode from the air lands on the ground at eye height; double Space switches back.</summary>
    async void TestWalkAndQuit()
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"start: camera y {_camera.Position.Y:0.00} m, ground {_dirt.SurfaceUu(DirtAreas.VoxelAt(_camera.Position).X, DirtAreas.VoxelAt(_camera.Position).Y) / 100:0.00} m");
        _camera.SetWalking(true);
        for (int i = 0; i < 240; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"walking {_camera.Walking}: camera y {_camera.Position.Y:0.00} m (eye 1.65 m above the feet)");
        _camera.SetWalking(false);
        GD.Print($"walking {_camera.Walking}");
        GetTree().Quit();
    }

    /// <summary>Test: jump height on flat ground, then climbing a 1.25 m block and failing at a 2 m wall (real key events).</summary>
    async void TestClimbAndQuit()
    {
        async System.Threading.Tasks.Task Phys(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); }
        void Key(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
        float G = (float)(Formats.GameUnits.DefaultSurfaceZ);
        _objects.Objects.Clear();
        _objects.Objects.Add(new Objects.PlacedObject { PrefabId = "block", Position = new Vector3(300, 0, G + 62.5f), Size = new Vector3(100, 300, 125), Material = "white" });
        _objects.Objects.Add(new Objects.PlacedObject { PrefabId = "block", Position = new Vector3(300, 600, G + 100), Size = new Vector3(100, 300, 200), Material = "white" });
        _objects.Rebuild();
        _camera.Set(WorldCoords.FromUnreal(0, 0, G + 160), WorldCoords.YawFromUnreal(0), 0);
        _camera.SetWalking(true);
        await Phys(90);
        float floorEye = _camera.Position.Y, peak = floorEye;
        Key(Godot.Key.Space, true); await Phys(2); Key(Godot.Key.Space, false);
        for (int i = 0; i < 90; i++) { await Phys(1); peak = Mathf.Max(peak, _camera.Position.Y); }
        GD.Print($"jump: {peak - floorEye:0.00} m");
        Key(Godot.Key.W, true); await Phys(40); Key(Godot.Key.Space, true); await Phys(3); Key(Godot.Key.Space, false); Key(Godot.Key.W, false);
        await Phys(30);
        GD.Print($"climb 1.25 m block: eye {_camera.Position.Y - floorEye:0.00} m above the floor eye height");
        _camera.SetWalking(false);
        _camera.Set(WorldCoords.FromUnreal(0, 600, G + 160), WorldCoords.YawFromUnreal(0), 0);
        _camera.SetWalking(true);
        await Phys(60);
        Key(Godot.Key.W, true); await Phys(40); Key(Godot.Key.Space, true); await Phys(3); Key(Godot.Key.Space, false); Key(Godot.Key.W, false);
        await Phys(60);
        GD.Print($"2 m wall: eye {_camera.Position.Y - floorEye:0.00} m above the floor eye height");
        GetTree().Quit();
    }

    /// <summary>Test: the phase 2 tools through real input events, then an export.</summary>
    async void TestToolsAndQuit()
    {
        async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async System.Threading.Tasks.Task Key(Key k, bool ctrl = false)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, CtrlPressed = ctrl });
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
            await Frames(2);
        }
        async System.Threading.Tasks.Task Click(MouseButton b, bool pressed = true, bool release = true)
        {
            var c = GetViewport().GetVisibleRect().Size / 2;
            if (pressed) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = c });
            if (release) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = c });
            await Frames(3);
        }
        string Desc(Objects.PlacedObject o) => $"{o.PrefabId} at ({o.Position.X:0},{o.Position.Y:0},{o.Position.Z:0}) yaw {o.Yaw:0} size ({o.Size.X:0},{o.Size.Y:0},{o.Size.Z:0})";
        await Frames(10);
        _objects.Objects.Clear(); _objects.Rebuild();
        await Key(Godot.Key.Key1);
        GD.Print($"1: tool {_tool}, holding {_template?.PrefabId}, ghost {(_ghost != null ? Desc(_ghost) : "none")}");
        if (_ghost != null) GD.Print($"   ground under the snapped spot {_landscape.HeightAtUnreal(_ghost.Position.X, _ghost.Position.Y) ?? Formats.GameUnits.DefaultSurfaceZ:0}, wall bottom {_ghost.Position.Z - _ghost.HalfHeightUu():0}");
        await Click(MouseButton.Left);
        GD.Print($"placed: {_objects.Objects.Count} -> {Desc(_objects.Objects[0])}");
        SetTool(Tool.Rotate);
        await Click(MouseButton.WheelUp);
        GD.Print($"rotate aimed (nothing selected): {Desc(_objects.Objects[0])}, hint '{_crosshair.Hint}'");
        await Click(MouseButton.Right);
        GD.Print($"right click: tool {_tool}, selected {_objects.Selected.Count}");
        SetTool(Tool.Rotate);
        await Click(MouseButton.WheelUp); await Click(MouseButton.WheelUp);
        GD.Print($"rotate x2: {Desc(_objects.Objects[0])}");
        SetTool(Tool.Scale);
        await Click(MouseButton.WheelUp);
        GD.Print($"scale: {Desc(_objects.Objects[0])}");
        await Key(Godot.Key.D, ctrl: true);
        GD.Print($"ctrl+d: {_objects.Objects.Count} objects, tool {_tool}, selected {_objects.Selected.Count}");
        await Key(Godot.Key.Delete);
        GD.Print($"del: {_objects.Objects.Count} objects");
        await Key(Godot.Key.Z, ctrl: true);
        GD.Print($"ctrl+z: {_objects.Objects.Count} objects");
        await Key(Godot.Key.Y, ctrl: true);
        GD.Print($"ctrl+y: {_objects.Objects.Count} objects");
        await Key(Godot.Key.Key8);
        await Click(MouseButton.Left);
        await Key(Godot.Key.Key9);
        await Click(MouseButton.Left);
        GD.Print($"spawns: {string.Join(", ", _objects.Objects.Select(Desc))}");
        if (App.Arg(_args, "--scenes") != null) ExportScene("tools_test", quit: true);
        else GetTree().Quit();
    }

    /// <summary>Test: take the finish picture from the current view (as photo mode does) and quit.</summary>
    async void TakePhotoAndQuit()
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        StartPhoto();
        await TakePhoto();
        GD.Print($"preview saved: {_project.HasPreview}");
        GetTree().Quit();
    }

    /// <summary>Test: for a grid of screen points, where does a click land, and where does the placed dirt show on screen?</summary>
    async void ProbeDirtAndQuit()
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var size = GetViewport().GetVisibleRect().Size;
        GD.Print($"viewport {size}, window {DisplayServer.WindowGetSize()}, scale factor {GetTree().Root.ContentScaleFactor}");
        foreach (float fx in new[] { 0.3f, 0.5f, 0.7f })
        foreach (float fy in new[] { 0.42f, 0.46f, 0.5f, 0.6f, 0.75f, 0.9f })
        {
            var p = new Vector2(size.X * fx, size.Y * fy);
            if (GroundVoxel(p) is not Vector2I v) { GD.Print($"{p}: no hit"); continue; }
            var area = DirtAreas.MakeArea(v, v);   // what a click places (clamped to the dirt square)
            bool inside = v.X >= DirtAreas.MinVoxel && v.X <= DirtAreas.MaxVoxel && v.Y >= DirtAreas.MinVoxel && v.Y <= DirtAreas.MaxVoxel;
            double top = _dirt.SurfaceUu(area.X0, area.Y0) + _dirt.RaiseUu;
            var world = new Vector3((area.X0 + 0.5f) * 0.3f, (float)(top / 100), (area.Y0 + 0.5f) * 0.3f);
            GD.Print($"   inside dirt square: {inside}");
            var back = _camera.UnprojectPosition(world);
            GD.Print($"click {p.X:0},{p.Y:0} -> voxel {v} -> dirt drawn at screen {back.X:0},{back.Y:0}  (off by {(back - p).Length():0.0} px)");
        }
        GetTree().Quit();
    }

    /// <summary>`--select-terrain` (with `--cam`, `--shot`): selects the water or dirt under the screen's centre once the
    /// colliders are in place, with the Move tool (`--scale-tool`, `--rotate-tool` for the others).</summary>
    async void SelectTerrainForShot(Tool tool)
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _focusLost = false;
        var tp = TerrainProxyAt(GetViewport().GetVisibleRect().Size / 2);
        GD.Print($"select-terrain: {(tp == null ? "nothing under the centre" : tp.Name)}");
        if (tp == null) return;
        _objects.SetSelection(new Objects.PlacedObject[] { tp }); SetTool(tool);
        if (App.Arg(_args, "--tool") == "Water") { SetTool(Tool.Water); _waterPool = true; _objects.SetSelection(new Objects.PlacedObject[] { tp }); UpdateKeymap(); UpdatePaintStrip(); }   // the Water tool's Pool mode
        if (App.Arg(_args, "--cam2") is string cam)
        {   // then look from here (the first --cam only had to aim at it)
            var cv = cam.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            _camera.Set(WorldCoords.FromUnreal(cv[0], cv[1], cv[2]), WorldCoords.YawFromUnreal(cv[3]), Mathf.DegToRad(cv[4]));
        }
    }

    async void TakeShotAndQuit(string path, string size)
    {
        if (size != null)
        {
            var wh = size.Split('x').Select(int.Parse).ToArray();
            DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
        }
        _ui.Visible = _args.Contains("--shot-ui");   // --shot-ui: keep the interface in the picture
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"saved {path}");
        GetTree().Quit();
    }

    /// <summary>`--shot-list FILE`: one picture per line `path x y z yaw pitch` (camera in Unreal cm and degrees, as
    /// --cam), all in one run.</summary>
    async void TakeShotListAndQuit(string file, string size)
    {
        if (size != null)
        {
            var wh = size.Split('x').Select(int.Parse).ToArray();
            DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
        }
        _ui.Visible = false;
        _objects.SetSelection(Array.Empty<Objects.PlacedObject>());
        SetTool(Tool.Select);
        _gizmo.Visible = false;   // no handles or midpoint dots in the pictures
        _noMidpoints = true;
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        foreach (var line in System.IO.File.ReadAllLines(file))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 6) continue;
            double D(int k) => double.Parse(f[k], CultureInfo.InvariantCulture);
            _camera.Set(WorldCoords.FromUnreal(D(1), D(2), D(3)), WorldCoords.YawFromUnreal((float)D(4)), Mathf.DegToRad((float)D(5)));
            for (int i = 0; i < 8; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(f[0]);
        }
        GD.Print($"saved the pictures of {file}");
        GetTree().Quit();
    }
}
