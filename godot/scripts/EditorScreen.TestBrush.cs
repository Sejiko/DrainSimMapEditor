using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-brush` (temporary level): 2.2, the dirt brush aimed at dirt in front of the floor must land on that dirt
/// (placed stroke, raised area face, the stroke being painted, standing inside a ball). Prints PASS / FAIL.</summary>
public partial class EditorScreen
{
    async void TestBrushAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        await Frames(5);
        _focusLost = false; _aimOverride = GetViewport().GetVisibleRect().Size / 2;
        _objects.Objects.Clear(); _objects.Rebuild();
        SetTool(Tool.DirtSphere); _sphereRadius = 6;
        double G0 = GroundAt(0, 0), gz = Formats.GameUnits.WorldZToVoxel(G0);
        string Info(Vector3? c) => c is Vector3 v ? $"brush at voxel ({v.X:0.0}, {v.Y:0.0}, z {v.Z:0.0}), ground z {gz:0.0}" : "no brush";

        // A: a finished mound (stroke) 5 m ahead, aimed at its near side from eye height
        _dirt.AddStroke(Enumerable.Range(0, 12).Select(i => new DirtAreas.Sphere(1000 / 30.0, (-300 + i * 50) / 30.0, gz + 2, 6, 77)).ToList());
        await Frames();
        Look(500, 0, G0 + 170, 0, -5); await Frames();
        var a = DirtSphereAt();
        Check("A: brush aimed at a placed stroke's side lands on the stroke, not the floor behind", a is Vector3 va && va.Z > gz + 2 && va.X < 1000 / 30.0,
              Info(a));

        // B: a dirt area raised 1.5 m, aimed at its front face
        _dirt.Add(new DirtAreas.Area(60, 30, 80, 50, 150));
        await Frames();
        Look(1350, 1200, G0 + 170, 0, -3); await Frames();
        var hb = SurfaceAt(_aimOverride.Value);
        var b = DirtSphereAt();
        Check("B: brush aimed at a raised area's front face lands on the face", b is Vector3 vb && vb.Z > gz + 1 && vb.X <= 61,
              $"{Info(b)}, aimed hit {hb}");

        // C: painting back over the stroke being drawn (from above): it should build on itself
        Look(-1500, -1500, G0 + 600, 0, -89); await Frames();
        _testLeftHeld = true;
        PlaceDirtSphere();
        var first = _strokePath[0];
        for (int i = 1; i <= 10; i++) { Look(-1500 + i * 30, -1500, G0 + 600, 0, -89); await Frames(1); UpdateSphereStroke(); }
        for (int i = 10; i >= 0; i--) { Look(-1500 + i * 30, -1500, G0 + 600, 0, -89); await Frames(1); UpdateSphereStroke(); }
        var c = DirtSphereAt();
        Check("C: brush aimed back over the stroke being painted lands on that stroke", c is Vector3 vc && vc.Z > first.Z + 1,
              $"{Info(c)}, first point z {first.Z:0.0}");
        _testLeftHeld = false; UpdateSphereStroke(); await Frames();

        // E: a plain forward stroke on flat ground stays flat (the aim must not climb the stroke's own end)
        Look(-1500, 1500, G0 + 600, 0, -89); await Frames();
        _testLeftHeld = true; PlaceDirtSphere();
        float z0 = _strokePath[0].Z;
        for (int i = 1; i <= 30; i++) { Look(-1500 + i * 30, 1500, G0 + 600, 0, -89); await Frames(1); UpdateSphereStroke(); }
        float zMax = _strokePath.Max(q => q.Z);
        Check("E: a forward stroke on flat ground stays flat", zMax - z0 < 0.5f, $"{_strokePath.Count} points, z {z0:0.0} .. {zMax:0.0}");
        _testLeftHeld = false; UpdateSphereStroke(); await Frames();

        // D: the camera inside a ball, aiming out at the ground through it
        _dirt.AddStroke(new[] { new DirtAreas.Sphere(-3000 / 30.0, 0, gz, 8, 0) });
        await Frames();
        Look(-3000, 0, G0 + 60, 0, 10); await Frames();   // looking a little up at its inner wall
        var d = DirtSphereAt();
        Check("D: inside a ball, looking at its wall, the brush lands on the ball (not the sky or far ground)", d is Vector3 vd && vd.X > -3000 / 30.0 && vd.X < -3000 / 30.0 + 9 && vd.Z > gz + 1, Info(d));

        GD.Print(fails == 0 ? "BRUSH ALL PASS" : $"BRUSH {fails} FAILED");
        GetTree().Quit(fails);
    }
}
