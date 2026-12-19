using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-gizmo-lag` (on an opened level): selects the object nearest the view's centre, drags it with the Move
/// gizmo for 60 frames, releases, and prints frame times before, during and after with where the time went.</summary>
public partial class EditorScreen
{
    async void TestGizmoLagAndQuit()
    {
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        for (int i = 0; i < 30; i++) await Frame();
        _focusLost = false;
        var mid = GetViewport().GetVisibleRect().Size / 2;
        var o = _objects.Objects.Where(p => !p.Hidden && !p.Locked && !Behind(p.Position))
            .OrderBy(p => Screen(p.Position + p.TurnedOffset()).DistanceTo(mid)).FirstOrDefault();
        if (o == null) { GD.Print("GIZMOLAG no object"); GetTree().Quit(); return; }
        _objects.SetSelection(new[] { o }); SetTool(Tool.Move);
        for (int i = 0; i < 5; i++) await Frame();
        async Task<List<double>> Run(string what, int n, System.Action each = null)
        {
            _profMs.Clear(); _profiling = true;
            var t = new List<double>(); ulong last = Time.GetTicksUsec();
            for (int i = 0; i < n; i++) { each?.Invoke(); await Frame(); ulong now = Time.GetTicksUsec(); t.Add((now - last) / 1000.0); last = now; }
            _profiling = false;
            var s = t.OrderBy(x => x).ToList();
            GD.Print($"GIZMOLAG {what}: median {s[s.Count / 2]:0.0} ms, max {s[^1]:0.0} ms, first 8: {string.Join(" ", t.Take(8).Select(x => x.ToString("0")))}");
            foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(8)) GD.Print($"GIZMOLAG   {what} {k}: {v / n:0.00} ms/frame");
            return t;
        }
        string Water0() { var m = _water.GetNodeOrNull<MeshInstance3D>("WaterPixels")?.Mesh; return m == null ? "none" : $"{m.GetAabb()} {((ArrayMesh)m).SurfaceGetArrayLen(0)}"; }
        string before = Water0();
        await Run("before", 60);
        UpdateGizmo();
        int xi = _handles.FindIndex(h => h.Axis == 0);
        _hotHandle = xi; _aimOverride = _handles[xi].Screen[1];
        bool started = StartGizmoDrag();
        GD.Print($"GIZMOLAG {o.PrefabId} drag started {started}");
        await Run("dragging", 60, () => FeedGizmoDrag(_dragDir * 10f));
        var sw = Stopwatch.StartNew();
        EndGizmoDrag();
        GD.Print($"GIZMOLAG release: {sw.Elapsed.TotalMilliseconds:0} ms");
        _aimOverride = null;
        await Run("after", 120);
        await Run("later", 120);
        string Water() { var m = _water.GetNodeOrNull<MeshInstance3D>("WaterPixels")?.Mesh; return m == null ? "none" : $"{m.GetAabb()} {((ArrayMesh)m).SurfaceGetArrayLen(0)}"; }
        bool busy0 = _water.Rebuilding; int waited = 0;
        while (_water.Rebuilding && waited < 600) { await Frame(); waited++; }
        bool busy = _water.Rebuilding; string bg = Water();
        _water.Rebuild();
        string sync = Water();
        GD.Print($"GIZMOLAG {(bg == sync && !busy ? "PASS" : "FAIL")} the background water equals a direct rebuild: {bg} / {sync}, busy {busy} (busy after 240 frames: {busy0}, then {waited} more), before the drag: {before}");
        // a piece standing in the water moves: the background redraw shows the changed water, the same as a direct rebuild
        var wb = _water.Bodies[0];
        var inWater = _objects.Objects.FirstOrDefault(p => p.BlocksWater && p.Prefab?.Kind == PrefabKind.Mesh
            && p.Position.X > wb.X0 * 15 + 200 && p.Position.X < wb.X1 * 15 - 200 && p.Position.Y > wb.Y0 * 15 + 200 && p.Position.Y < wb.Y1 * 15 - 200);
        if (inWater == null)
        {   // none: a block put into it
            inWater = PutAt("block", (wb.X0 + wb.X1) * 7.5, (wb.Y0 + wb.Y1) * 7.5); inWater.Size = new Vector3(300, 300, 3000);
            _objects.Rebuild(); ObjectsChanged();
            for (int i = 0; i < 3; i++) await Frame();
            while (_water.Rebuilding) await Frame();
        }
        string w0 = Water();
        inWater.Position += new Vector3(450, 0, 0); _objects.Refresh(inWater); ObjectsChanged();
        ulong f0 = Time.GetTicksUsec(); await Frame(); double hitch = (Time.GetTicksUsec() - f0) / 1000.0;
        while (_water.Rebuilding) await Frame();
        string w1 = Water();
        _water.Rebuild();
        string w2 = Water();
        GD.Print($"GIZMOLAG {(w1 != w0 && w1 == w2 && hitch < 50 ? "PASS" : "FAIL")} moving a piece in the water: frame {hitch:0} ms, water {w0} -> {w1}, direct {w2}");
        GetTree().Quit();
    }
}
