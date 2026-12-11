using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-water-lag` (on an opened level): holds the standing water tool, sweeps the aim over the screen for
/// 240 frames and prints frame times and the time spent in the fill preview. A frame over 33 ms counts as a hitch.</summary>
public partial class EditorScreen
{
    readonly Dictionary<string, double> _profMs = new();
    bool _profiling;
    void Prof(string key, Stopwatch sw) { if (_profiling) _profMs[key] = _profMs.GetValueOrDefault(key) + sw.Elapsed.TotalMilliseconds; }

    async void TestWaterLagAndQuit()
    {
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        for (int i = 0; i < 20; i++) await Frame();
        _focusLost = false;
        var holdSw = Stopwatch.StartNew();
        Hold(Objects.Prefabs.Get("standing_water"));
        GD.Print($"WATERLAG taking the tool in hand: {holdSw.Elapsed.TotalMilliseconds:0} ms");
        _profiling = true;
        var first = new List<double>();
        ulong l0 = Time.GetTicksUsec();
        for (int i = 0; i < 10; i++) { await Frame(); ulong n0 = Time.GetTicksUsec(); first.Add((n0 - l0) / 1000.0); l0 = n0; }
        GD.Print($"WATERLAG first 10 frames after: {string.Join(" ", first.Select(x => x.ToString("0")))} ms");
        foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value)) GD.Print($"WATERLAG   after select {k}: {v:0} ms");
        _profMs.Clear();
        // tool held, standing still for 60 frames
        var still = new List<double>();
        for (int i = 0; i < 60; i++) { await Frame(); ulong n0 = Time.GetTicksUsec(); still.Add((n0 - l0) / 1000.0); l0 = n0; }
        GD.Print($"WATERLAG standing still: max {still.Max():0.0} ms, median {still.OrderBy(x => x).ElementAt(30):0.0} ms");
        _profMs.Clear();
        var size = GetViewport().GetVisibleRect().Size;
        var times = new List<double>();
        _profiling = true;
        ulong last = Time.GetTicksUsec();
        for (int i = 0; i < 240; i++)
        {
            float t = i / 240f;
            _aimOverride = new Vector2(size.X * (0.1f + 0.8f * t), size.Y * (0.55f + 0.3f * Mathf.Sin(t * 12)));
            await Frame();
            ulong now = Time.GetTicksUsec();
            times.Add((now - last) / 1000.0); last = now;
        }
        _profiling = false;
        foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value)) GD.Print($"WATERLAG   aim {k}: {v:0} ms total");
        times.Sort();
        // a sweep: press, drag the box corner around for 120 frames (not released)
        _profMs.Clear(); _profiling = true;
        var press = new Vector2(size.X * 0.5f, size.Y * 0.8f);
        _aimOverride = press;
        HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = press, GlobalPosition = press });
        var sweep = new List<double>();
        last = Time.GetTicksUsec();
        for (int i = 0; i < 120; i++)
        {
            float t = i / 120f;
            _aimOverride = new Vector2(size.X * (0.5f + 0.35f * Mathf.Sin(t * 6)), size.Y * (0.8f - 0.35f * t));
            await Frame();
            ulong now = Time.GetTicksUsec();
            sweep.Add((now - last) / 1000.0); last = now;
        }
        _profiling = false;
        sweep.Sort();
        GD.Print($"WATERLAG sweep {sweep.Count} frames: median {sweep[sweep.Count / 2]:0.0} ms, 95% {sweep[(int)(sweep.Count * 0.95)]:0.0} ms, max {sweep[^1]:0.0} ms");
        foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value)) GD.Print($"WATERLAG   sweep {k}: {v:0} ms total");
        _profMs.Clear();
        GD.Print($"WATERLAG frames {times.Count}: median {times[times.Count / 2]:0.0} ms, 95% {times[(int)(times.Count * 0.95)]:0.0} ms, max {times[^1]:0.0} ms, hitches (>33 ms) {times.Count(x => x > 33)}");
        GetTree().Quit();
    }
}
