using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-gizmo` (temporary level): 6.1 experiment (the Move gizmo stays put or travels with the dragged object) and the
/// 6.2 sphere Move handles, which grab their own axis from several camera angles.</summary>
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

        Check("finding 7: the gizmo travels with the object by default; camera follow is the setting",
              GizmoFollows && GizmoViewFollows == Settings.CameraFollowsGizmo, $"{GizmoFollows} {GizmoViewFollows}");
        // 6.1: the same arrow drag with the gizmo staying put and travelling with the object
        var results = new System.Collections.Generic.List<Vector3>();
        foreach (bool follow in new[] { false, true })
        {
            GizmoFollows = follow;
            _objects.Objects.Clear();
            var b = PutAt("block", 1000, 400); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { b }); SetTool(Tool.Move); _snap = false;
            Look(1000, -300, G0 + 300, 90, -20); await Frames(2);
            var mid = GetViewport().GetVisibleRect().Size / 2;
            AnchorGizmo(Screen(b.Position + b.TurnedOffset()));   // as a click on the block sets it
            UpdateGizmo();
            var c0 = GizmoCentre(); var p0 = b.Position;
            int xi = _handles.FindIndex(h => h.Axis == 0);
            _hotHandle = xi; _aimOverride = _handles[xi].Screen[1];
            bool started = StartGizmoDrag();
            FeedGizmoDrag(_dragDir * 173);
            var during = GizmoCentre() - c0; var moved = b.Position - p0;
            EndGizmoDrag();
            var after = GizmoCentre() - c0;
            results.Add(b.Position);
            if (follow) Check("6.1 follow: the gizmo travels with the object along the axis while dragging, and stays there after", started && moved.Length() > 50 && during.DistanceTo(moved) < 0.5f && after.DistanceTo(moved) < 0.5f,
                              $"object moved {moved}, gizmo {during} / after {after}");
            else Check("6.1 stay: the gizmo stays where the block was clicked while dragging", started && moved.Length() > 50 && during.Length() < 0.5f && after.Length() < 0.5f, $"object moved {moved}, gizmo {during}");
        }
        Check("6.1: the same drag ends at the same place with either gizmo", results[0].DistanceTo(results[1]) < 0.01f, $"{results[0]} / {results[1]}");
        GizmoFollows = false;

        // 6.1 third state: the view follows, so the crosshair stays on the grabbed point through a drag in steps
        {
            GizmoFollows = GizmoViewFollows = true;
            _objects.Objects.Clear();
            var b = PutAt("block", 1000, 400); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { b }); SetTool(Tool.Move); _snap = false;
            Look(1000, -300, G0 + 300, 90, -20); await Frames(2);
            AnchorGizmo(Screen(b.Position + b.TurnedOffset())); UpdateGizmo();
            int xi = _handles.FindIndex(h => h.Axis == 0);
            var mid = GetViewport().GetVisibleRect().Size / 2;
            _hotHandle = xi; _aimOverride = _handles[xi].Screen[1];
            var yaw0 = _camera.Rotation.Y; var p0 = b.Position;
            bool started = StartGizmoDrag(); var g0 = _grabPoint;
            float worst = 0;
            for (int i = 0; i < 10; i++)
            {
                FeedGizmoDrag(_dragDir * 20); await Frames(1);
                if (g0 is Vector3 g) worst = Mathf.Max(worst, Screen(g + (b.Position - p0)).DistanceTo(mid));
            }
            EndGizmoDrag();
            Check("6.1 view follows: the view turns with the drag and the crosshair stays on the grabbed point", started && g0 != null && (b.Position - p0).Length() > 100 && worst < 3 && Mathf.Abs(_camera.Rotation.Y - yaw0) > 0.05f,
                  $"moved {(b.Position - p0).Length():0} uu, crosshair off by at most {worst:0.0} px, view turned {Mathf.RadToDeg(_camera.Rotation.Y - yaw0):0.0}°");
            GizmoFollows = GizmoViewFollows = false; _aimOverride = null;
        }

        // 6.2: each sphere handle grabs its own axis, from five camera angles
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
        {   // the crosshair turns into a hand over a handle, a closed one while dragging, a cross elsewhere
            UpdateGizmo();
            int hi = _handles.FindIndex(h => h.Axis == 0);
            var sh = _handles[hi].Screen; var ballAt = sh[1] + (sh[1] - sh[0]).Normalized() * 9;
            _hotHandle = PickHandle(ballAt); int over = GrabState(ballAt);
            _aimOverride = ballAt; bool st = StartGizmoDrag(); int dragging = GrabState(ballAt); EndGizmoDrag(); _aimOverride = null;
            var away = new Vector2(20, 20); _hotHandle = PickHandle(away); int off = GrabState(away);
            Check("grab hand: open over a handle, closed while dragging it, a cross elsewhere", over == 1 && st && dragging == 2 && off == 0, $"over {over}, dragging {dragging}, elsewhere {off}");
        }
        Check("6.2: clicking each sphere handle grabs its own axis (5 camera angles)", tries >= 10 && wrong == 0, $"{tries} clicks, {wrong} wrong {string.Join("; ", notes)}");

        {   // Move: the hold ring fills while the left button is held on an object, until the free grab starts
            SetTool(Tool.Move);
            float none = HoldProgress();
            _pendingGrabMs = Time.GetTicksMsec() - GrabDelayMs / 2; float half = HoldProgress();
            _pendingGrabMs = 0; float after = HoldProgress();
            Check("hold ring: hidden, about half full halfway through the hold, hidden again", none < 0 && half > 0.4f && half < 0.65f && after < 0, $"{none:0.00} / {half:0.00} / {after:0.00}");
        }

        // scale handle (no Ctrl) with Snap on a water-grid wall: it grows on both sides, edges on the grid (PO 2026-12-18:
        // dragging the red axis only grew the dam wall to the right)
        {
            _objects.Objects.Clear();
            var w = PutAt("dam_wall", 1000, 400);
            _snap = true; AlignToWaterGrid(w, size: true); _objects.Rebuild(); await Frames();
            _objects.SetSelection(new[] { w }); SetTool(Tool.Scale);
            Look(1000, -400, G0 + 300, 90, -20); await Frames(2);
            AnchorGizmo(Screen(w.Position + w.TurnedOffset())); UpdateGizmo();
            float l0 = w.Position.X - w.Size.X / 2, r0 = w.Position.X + w.Size.X / 2;
            int xi = _handles.FindIndex(h => h.Axis == 0);
            _hotHandle = xi; _aimOverride = _handles[xi].Screen[1];
            bool started = StartGizmoDrag();
            int lopsided = 0, offGrid = 0, steps = 0;
            string worst = "";
            for (int i = 0; i < 12; i++)
            {
                FeedGizmoDrag(_dragDir * 6);   // 6 uu more along X each time
                float l = w.Position.X - w.Size.X / 2, r = w.Position.X + w.Size.X / 2;
                if (Mathf.Abs((l0 - l) - (r - r0)) > 0.5f) { lopsided++; worst = $"left {l0 - l:0.0} out, right {r - r0:0.0} out"; }
                if (!OnWaterGrid(w)) offGrid++;
                steps++;
            }
            EndGizmoDrag();
            float grew = w.Size.X - (r0 - l0);
            Check("scale handle with Snap: a water-grid wall grows on both sides, edges stay on the grid", started && grew >= 60 && lopsided == 0 && offGrid == 0,
                  $"grew {grew:0} uu over {steps} steps, lopsided {lopsided} ({worst}), off the grid {offGrid}");
            _snap = false; _aimOverride = null;
        }

        {   // a scale drag stretches the drawn model and builds it once at the end (review pass 2, #8: it was built again
            // on every mouse move)
            var w = Piece("wall", 600, 1200, 1200, 1200, 300, 30);
            _objects.Rebuild(); await Frames();
            var n0 = _objects.NodeOf(w);
            _objects.ResizeLive = true;
            w.Size = w.Size with { X = w.Size.X * 2 }; _objects.Refresh(w);
            var n1 = _objects.NodeOf(w);
            float sx = n1?.Transform.Basis.X.Length() ?? 0;
            _objects.ResizeLive = false; _objects.Rebuild(); await Frames();
            var n2 = _objects.NodeOf(w);
            float sx2 = n2?.Transform.Basis.X.Length() ?? 0;
            Check("scale drag: stretched while dragging, built once at the end", n1 == n0 && Mathf.Abs(sx - 2) < 0.01f && n2 != n0 && Mathf.Abs(sx2 - 1) < 0.01f,
                  $"same node while dragging {n1 == n0}, stretch {sx:0.00}; rebuilt after {n2 != n0}, scale {sx2:0.00}");
            _objects.Objects.Remove(w); _objects.Rebuild();
        }
        GD.Print(fails == 0 ? "GIZMO ALL PASS" : $"GIZMO {fails} FAILED");
        GetTree().Quit(fails);
    }
}
