using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-gizmo` (temporary level): the 6.1 / 6.2 experiments. Smoothed drag ends exactly where Direct does and
/// only the drawing lags while dragging; sphere Move handles grab their own axis from several camera angles.</summary>
public partial class EditorScreen
{
    async void TestGizmoAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        await Frames(5);
        _focusLost = false;
        double G0 = GroundAt(0, 0);

        // 6.1: the same arrow drag (snap off) in Direct and in Smoothed
        var results = new System.Collections.Generic.List<Vector3>();
        foreach (bool smooth in new[] { false, true })
        {
            ObjectLayer.Smooth = smooth;
            _objects.Objects.Clear();
            var b = PutAt("block", 1000, 400); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { b }); SetTool(Tool.Move); _snap = false;
            Look(1000, -300, G0 + 300, 90, -20); await Frames(2);
            UpdateGizmo();
            int xi = _handles.FindIndex(h => h.Axis == 0);
            _hotHandle = xi; _aimOverride = _handles[xi].Screen[1];
            bool started = StartGizmoDrag();
            _objects.Gliding = true;
            FeedGizmoDrag(_dragDir * 173);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var shown = _objects.ShownTransform(b).Value.Origin;
            var exact = b.GodotTransform().Origin;
            float lag = shown.DistanceTo(exact);
            EndGizmoDrag(); _objects.Gliding = false;
            float after = _objects.ShownTransform(b).Value.Origin.DistanceTo(b.GodotTransform().Origin);
            results.Add(b.Position);
            if (smooth) Check("6.1 smoothed: while dragging the drawn block lags behind its exact place; on release it is exact", started && lag > 0.05f && after < 1e-4f, $"lag {lag:0.00} m, after {after:0.0000} m");
            else Check("6.1 direct: the drawn block is exactly at its place while dragging", started && lag < 1e-4f && after < 1e-4f, $"lag {lag:0.0000} m");
        }
        Check("6.1: the same drag ends at the same place in Direct and Smoothed", results[0].DistanceTo(results[1]) < 0.01f, $"{results[0]} / {results[1]}");
        ObjectLayer.Smooth = false;

        // 6.2: each sphere handle grabs its own axis, from five camera angles
        MoveSpheres = true;
        _objects.Objects.Clear();
        var blk = PutAt("block", 0, 0); _objects.Rebuild(); await Frames();
        _objects.SetSelection(new[] { blk }); SetTool(Tool.Move);
        int wrong = 0, tries = 0; var notes = new System.Collections.Generic.List<string>();
        foreach (var (yaw, pitch, name) in new[] { (90.0, -15.0, "front"), (0.0, -15.0, "side"), (45.0, -80.0, "top"), (60.0, -3.0, "low"), (-90.0, -20.0, "behind") })
        {
            double a = Mathf.DegToRad((float)yaw), dist = 600;
            double z = G0 + 50 + dist * Mathf.Sin(Mathf.DegToRad((float)-pitch));
            Look(-Mathf.Cos((float)a) * dist, -Mathf.Sin((float)a) * dist, z, yaw, pitch); await Frames(2);
            UpdateGizmo(); await Frames(1); UpdateGizmo();
            for (int k = 0; k < 3; k++)
            {
                int hi = _handles.FindIndex(h => h.Axis == k);
                if (hi < 0 || _handles[hi].Screen[0].DistanceTo(_handles[hi].Screen[1]) < 20) continue;   // axis pointing at the camera: no handle
                var s = _handles[hi].Screen;
                var ball = s[1] + (s[1] - s[0]).Normalized() * 9;
                int got = PickHandle(ball);
                tries++;
                if (got < 0 || _handles[got].Axis != k) { wrong++; notes.Add($"{name} axis {k} -> {(got < 0 ? "none" : _handles[got].Axis.ToString())}"); }
            }
        }
        Check("6.2: clicking each sphere handle grabs its own axis (5 camera angles)", tries >= 10 && wrong == 0, $"{tries} clicks, {wrong} wrong {string.Join("; ", notes)}");
        MoveSpheres = false;

        GD.Print(fails == 0 ? "GIZMO ALL PASS" : $"GIZMO {fails} FAILED");
        GetTree().Quit(fails);
    }
}
