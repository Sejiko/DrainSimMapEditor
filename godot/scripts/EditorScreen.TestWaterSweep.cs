using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-water-sweep`: sweeping standing water on open ground (no walls), and while the camera stands inside the box.</summary>
public partial class EditorScreen
{
    async void TestWaterSweepAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        await Frames(10);
        _objects.Objects.Clear(); _objects.Rebuild();
        double g = _dirt.SurfaceUu(0, 0);
        SetTool(Tool.Water);
        Vector2 Screen(float x, float y) => _camera.UnprojectPosition(WorldCoords.FromUnreal(x, y, g + 1));
        void Press(bool down) => HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = _aimOverride ?? Vector2.Zero });

        async Task Sweep(string what, Vector3 cam, float yaw, float pitch, (float, float) a, (float, float) b, float? yaw2 = null, float? pitch2 = null)
        {
            _water.Bodies.Clear(); _water.Rebuild();
            _camera.Set(cam, yaw, pitch); await Frames();
            _aimOverride = Screen(a.Item1, a.Item2);
            _testLeftHeld = true; Press(true); await Frames();
            if (yaw2 != null) { _camera.Set(cam, yaw2.Value, pitch2.Value); await Frames(); }
            _aimOverride = Screen(b.Item1, b.Item2); await Frames();
            Press(false); _testLeftHeld = null; await Frames();
            Check(what, _water.Bodies.Count > 0, $"bodies {_water.Bodies.Count}, status: {_status.Text}");
        }
        // open ground, seen from above
        await Sweep("sweep on open ground (no walls)", WorldCoords.FromUnreal(0, 0, g + 600), 0, -1.5f, (-150, -150), (150, 150));
        // standing inside the box, eye height, looking down at the start then at the far corner
        await Sweep("sweep while standing inside the box", WorldCoords.FromUnreal(0, 0, g + 170), 0, -0.9f, (-100, -100), (150, 150));
        // a big box (30 m) around the camera, the far corner aimed at on the ground far away
        // look down at the feet, press, look up to the far ground (the crosshair, as in mouse look), release
        _water.Bodies.Clear(); _water.Rebuild();
        var eye = WorldCoords.FromUnreal(0, 0, g + 170);
        var mid = GetViewport().GetVisibleRect().Size / 2;
        _camera.Set(eye, 0, -1.4f); await Frames(); _aimOverride = mid;
        _testLeftHeld = true; Press(true); await Frames();
        _camera.Set(eye, 0, -0.08f); await Frames();
        Press(false); _testLeftHeld = null; await Frames();
        Check("big sweep around me", _water.Bodies.Count > 0, $"bodies {_water.Bodies.Count}, status: {_status.Text}");
        var bb = _water.Bodies.Count > 0 ? _water.Bodies[0] : default;
        Check("big sweep reaches the far corner", _water.Bodies.Count > 0 && System.Math.Max(bb.X1 - bb.X0, bb.Y1 - bb.Y0) * Formats.GameUnits.Voxel > 1400, $"x {bb.X0}..{bb.X1}, y {bb.Y0}..{bb.Y1}");
        // a raised basin: a floor 1 m over the dirt, 2 m walls around it; sweep a box on the floor from inside
        _water.Bodies.Clear();
        var fl = Piece("floor", -800, 0, 800, 0, 20, 1600, 100);
        Piece("wall", -800, -800, 800, -800, 300, 30, 100); Piece("wall", 800, -800, 800, 800, 300, 30, 100);
        Piece("wall", 800, 800, -800, 800, 300, 30, 100); Piece("wall", -800, 800, -800, -800, 300, 30, 100);
        _objects.Rebuild(); await Frames(5);
        double floorTop = fl.Position.Z + fl.HalfHeightUu();
        _waterDepth = 50;
        var eye2 = WorldCoords.FromUnreal(0, 0, floorTop + 170);
        _camera.Set(eye2, 0, -1.4f); await Frames(); _aimOverride = mid;
        _testLeftHeld = true; Press(true); await Frames();
        _camera.Set(eye2, 0.6f, -0.5f); await Frames();
        Press(false); _testLeftHeld = null; await Frames();
        double lvl = _water.Bodies.Count > 0 ? _water.Bodies[0].Level : 0;
        Check("box on a raised floor: water stands on the floor", _water.Bodies.Count > 0 && lvl > floorTop + 30, $"bodies {_water.Bodies.Count}, level {lvl - floorTop:0} cm over the floor, status: {_status.Text}");
        GD.Print(fails == 0 ? "WATER SWEEP ALL PASS" : $"WATER SWEEP {fails} FAILED");
        GetTree().Quit(fails);
    }
}
