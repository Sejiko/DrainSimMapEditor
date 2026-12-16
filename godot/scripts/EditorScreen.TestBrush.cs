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

        // F: 2.3 height: B cycles the centre 0 -> 0.4 r -> 0.65 r above the surface -> 0 (real key events)
        Look(1500, -1500, G0 + 600, 0, -89); await Frames();
        _brushLift = 0;
        void PressB() => _UnhandledInput(new InputEventKey { Keycode = Key.B, PhysicalKeycode = Key.B, Pressed = true });
        var h = new System.Collections.Generic.List<float>();
        for (int k = 0; k < 4; k++) { h.Add(DirtSphereAt()?.Z ?? float.NaN); PressB(); }
        float surf = h[0], r6 = (float)_sphereRadius;
        Check("F: B cycles the brush centre 0 / 0.4 / 0.65 of the radius above the surface, then back to 0",
              Mathf.Abs(h[1] - surf - 0.4f * r6) < 0.01f && Mathf.Abs(h[2] - surf - 0.65f * r6) < 0.01f && Mathf.Abs(h[3] - surf) < 0.01f,
              $"centre z {string.Join(" -> ", h.Select(q => q.ToString("0.00")))} voxels, r {r6}");
        _brushLift = 2; _testLeftHeld = true; PlaceDirtSphere(); _testLeftHeld = false; UpdateSphereStroke(); await Frames();
        var placed = _dirt.Spheres[^1];
        Check("F: the placed dirt sits at the brush height", Mathf.Abs((float)placed.Z - surf - 0.65f * r6) < 0.01f, $"placed z {placed.Z:0.00}");
        _brushLift = 0;

        // G: export field of a straight stroke (24 balls of r 6, 1.5 voxels apart): top over the middle of the stroke and
        // how much it ripples, for the old ball union and the tube; the editor's tube top is centre z + r
        {
            var st = Enumerable.Range(0, 24).Select(i => new DirtAreas.Sphere(i * 1.5, 0, 10, 6, 5)).ToList();
            double Old(double x, double z) { double d = 1000; foreach (var b in st) d = DirtAreas.SmoothMin(d, DirtAreas.SphereDistance(b, (int)x, 0, (int)z), 1.0); return d; }
            double New(double x, double z) => DirtAreas.StrokeDistance(st, x, 0, z);
            double TopOf(System.Func<double, double, double> f, double x) { double lo = 10, hi = 30; for (int k = 0; k < 40; k++) { double m = (lo + hi) / 2; if (f(x, m) < 0) lo = m; else hi = m; } return lo; }
            // the old field is only defined on whole voxels: compare on whole voxels for both
            double oldTop = TopOf((x, z) => Old(x, Mathf.Floor((float)z)) + (Old(x, Mathf.Floor((float)z) + 1) - Old(x, Mathf.Floor((float)z))) * (z - Mathf.Floor((float)z)), 17);
            double newTop = TopOf(New, 17);
            double ripple = Enumerable.Range(0, 7).Select(i => TopOf(New, 15 + i * 0.25)).Max() - Enumerable.Range(0, 7).Select(i => TopOf(New, 15 + i * 0.25)).Min();
            GD.Print($"INFO stroke export: editor tube top 16.0, old ball union {oldTop:0.00}, tube {newTop:0.00} voxels; tube ripple {ripple:0.000}");
            Check("G: the exported stroke is the editor's tube (top within 0.05 voxels, no ripple)", Mathf.Abs((float)newTop - 16) < 0.05f && ripple < 0.01, $"tube top {newTop:0.00}, ripple {ripple:0.000}");
        }

        // H: a stored stroke keeps at most a tenth of its spline points; the tube through them stays within 5 % of the radius
        {
            var dense = Enumerable.Range(0, 200).Select(i => new DirtAreas.Sphere(i * 1.5, 12 * Mathf.Sin(i / 25f), 10 + 2 * Mathf.Sin(i / 40f), 6, 3)).ToList();
            var sparse = DirtAreas.SimplifyStroke(dense);
            double worst = dense.Max(p => System.Math.Abs(DirtAreas.StrokeDistance(sparse, p.X, p.Y, p.Z) + p.R));
            Check("H: a long wavy stroke is stored with at most 10 % of its points, the tube within 5 % of the radius",
                  sparse.Count <= dense.Count / 10 && worst <= 0.05 * 6 + 1e-6, $"{dense.Count} -> {sparse.Count} points, worst {worst:0.000} voxels");
            var straight = Enumerable.Range(0, 100).Select(i => new DirtAreas.Sphere(i * 1.5, 0, 10, 6, 4)).ToList();
            Check("H: a straight stroke keeps its 2 end points", DirtAreas.SimplifyStroke(straight).Count == 2, "");
        }

        {   // I: changing the brush size (+ / -) must not stutter (PO 2026-12-16): the slowest frame while stepping
            SetTool(Tool.DirtSphere); Look(0, 0, G0 + 400, 0, -40); await Frames();
            var sw = new System.Diagnostics.Stopwatch(); double worstStep = 0, worstFrame = 0;
            for (int i = 0; i < 24; i++)
            {
                var key = new InputEventKey { Keycode = i < 12 ? Key.Plus : Key.Minus, Pressed = true };
                sw.Restart(); HandleToolInput(key); worstStep = System.Math.Max(worstStep, sw.Elapsed.TotalMilliseconds);
                sw.Restart(); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                worstFrame = System.Math.Max(worstFrame, sw.Elapsed.TotalMilliseconds);
            }
            Check("I: a brush size step costs under 4 ms", worstStep < 4, $"worst step {worstStep:0.0} ms, worst frame {worstFrame:0.0} ms");
        }
        {   // K: + held: after a short wait the size grows smoothly (small steps each frame), and stops when let go
            SetTool(Tool.DirtSphere); _sphereRadius = 6; await Frames();
            _testSizeHeld = true; HandleToolInput(new InputEventKey { Keycode = Key.Plus, Pressed = true });
            double r0 = _sphereRadius, prev = r0, biggest = 0;
            var t0 = Time.GetTicksMsec();
            while (Time.GetTicksMsec() - t0 < 900)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                biggest = System.Math.Max(biggest, _sphereRadius - prev); prev = _sphereRadius;
            }
            _testSizeHeld = false; await Frames(2); double after = _sphereRadius; await Frames(4);
            Check("K: + held grows the brush smoothly", _sphereRadius > r0 + 2 && biggest < 1, $"from {r0} to {_sphereRadius:0.0}, biggest frame step {biggest:0.00} voxels");
            Check("K: let go, it stops", System.Math.Abs(_sphereRadius - after) < 0.001, $"{after:0.00} -> {_sphereRadius:0.00}");
        }
        {   // J: painting a long stroke with a big brush must not stutter: the slowest preview update while it grows
            SetTool(Tool.DirtSphere); _sphereRadius = 20; _dirt.Spheres.Clear(); _dirt.Rebuild();
            Look(0, -1500, G0 + 1500, 0, -60); await Frames();
            var mid = GetViewport().GetVisibleRect().Size / 2;
            _testLeftHeld = true; PlaceDirtSphere();
            var sw = new System.Diagnostics.Stopwatch(); double worst = 0; int pts = 0;
            for (int i = 0; i < 400; i++)
            {
                _aimOverride = mid + new Vector2(-700 + i * 3.5f, 200 * Mathf.Sin(i * 0.05f));
                sw.Restart(); UpdateSphereStroke(); worst = System.Math.Max(worst, sw.Elapsed.TotalMilliseconds);
                pts = _strokePath.Count;
            }
            _testLeftHeld = false; sw.Restart(); UpdateSphereStroke(); double fin = sw.Elapsed.TotalMilliseconds; _aimOverride = mid;
            Check("J: a long big-brush stroke updates its preview in under 4 ms a step", worst < 4, $"worst {worst:0.0} ms over {pts} points");
            Check("J: letting go of it takes under 50 ms", fin < 50, $"{fin:0.0} ms");
        }
        GD.Print(fails == 0 ? "BRUSH ALL PASS" : $"BRUSH {fails} FAILED");
        GetTree().Quit(fails);
    }
}
