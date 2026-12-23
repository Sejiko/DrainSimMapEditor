using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-drag-lag` (on an opened level): frame times while a wall is held and dragged with Move, and while a
/// row of walls is pulled out with Place, and what letting go costs (PO: "walls that are dragged: a noticeable lag").</summary>
public partial class EditorScreen
{
    async void TestDragLagAndQuit()
    {
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        for (int i = 0; i < 30; i++) await Frame();
        _focusLost = false;
        var mid = GetViewport().GetVisibleRect().Size / 2;
        async Task<List<double>> Run(string what, int n, System.Action each = null)
        {
            _profMs.Clear(); _profiling = true;
            var t = new List<double>(); ulong last = Time.GetTicksUsec();
            for (int i = 0; i < n; i++) { each?.Invoke(); await Frame(); ulong now = Time.GetTicksUsec(); t.Add((now - last) / 1000.0); last = now; }
            _profiling = false;
            var s = t.OrderBy(x => x).ToList();
            GD.Print($"DRAGLAG {what}: median {s[s.Count / 2]:0.0} ms, max {s[^1]:0.0} ms, first 8: {string.Join(" ", t.Take(8).Select(x => x.ToString("0")))}");
            foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"DRAGLAG   {what} {k}: {v / n:0.00} ms/frame");
            return t;
        }
        await Run("idle", 30);
        // 1. Move: hold on a wall and drag it (turning the view moves the aim)
        var wall = _objects.Objects.Where(p => !p.Hidden && !p.Locked && !Behind(p.Position) && p.PrefabId == "wall")
            .OrderBy(p => Screen(p.Position + p.TurnedOffset()).DistanceTo(mid)).FirstOrDefault()
            ?? _objects.Objects.Where(p => !p.Hidden && !p.Locked && !Behind(p.Position)).OrderBy(p => Screen(p.Position).DistanceTo(mid)).FirstOrDefault();
        if (wall != null)
        {
            SetTool(Tool.Move); await Frame();
            var at = Screen(wall.Position + wall.TurnedOffset()); _aimOverride = at;
            _test.LeftHeld = true; StartMove(at);
            int k = 0;
            await Run($"move-drag {wall.PrefabId}", 60, () => { k++; _aimOverride = at + new Vector2(k * 3, 0); });
            _profMs.Clear(); _profiling = true;
            var sw = Stopwatch.StartNew();
            _test.LeftHeld = false;
            HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _aimOverride.Value });
            if (_moving) EndMove();
            double rel = sw.Elapsed.TotalMilliseconds; await Frame();
            _profiling = false;
            GD.Print($"DRAGLAG move release: {rel:0} ms, with the next frame {sw.Elapsed.TotalMilliseconds:0} ms (moving {_moving})");
            foreach (var (pk, pv) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"DRAGLAG   release {pk}: {pv:0.00} ms");
            await Run("after move", 30);
            _test.LeftHeld = null;
        }
        // 2. Place: pull a row of walls
        SetTool(Tool.Select); _objects.SetSelection(System.Array.Empty<PlacedObject>());
        Hold(Prefabs.Get("wall")); _followYaw = null; await Frame();
        _aimOverride = mid + new Vector2(0, 120); UpdateGhost();
        if (_ghost != null)
        {
            _test.LeftHeld = true; StartZoop();
            var hold = Stopwatch.StartNew(); while (hold.ElapsedMilliseconds < 400) await Frame();   // a row starts after 300 ms
            int k = 0;
            await Run("row-pull", 60, () => { k++; _aimOverride = mid + new Vector2(k * 6, 120); });
            GD.Print($"DRAGLAG row: {_zoopRow?.Count} pieces");
            var sw = Stopwatch.StartNew();
            _test.LeftHeld = false; await Frame();
            GD.Print($"DRAGLAG row release frame: {sw.Elapsed.TotalMilliseconds:0} ms, objects now {_objects.Objects.Count}");
            await Run("after row", 30);
        }
        else GD.Print("DRAGLAG no ghost for the row");
        GetTree().Quit();
    }
}
