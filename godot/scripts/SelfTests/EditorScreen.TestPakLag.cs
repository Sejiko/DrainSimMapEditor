using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-pak-lag` (on an opened level, with a pak library): holds pak models (a small one and the biggest),
/// sweeps the aim, places a row of them and sweeps again, printing frame times. PO 2026-12-18: "placing models down is
/// laggy". A frame over 33 ms counts as a hitch.</summary>
public partial class EditorScreen
{
    async void TestPakLagAndQuit()
    {
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        for (int i = 0; i < 20; i++) await Frame();
        _focusLost = false;
        var paks = Paks.PakLibrary.Prefabs().ToList();
        if (paks.Count == 0) { GD.Print("PAKLAG no pak models in the library"); GetTree().Quit(1); return; }
        var size = GetViewport().GetVisibleRect().Size;
        string Stats(List<double> t) { var s = t.OrderBy(x => x).ToList(); return $"median {s[s.Count / 2]:0.0} ms, max {s[^1]:0.0} ms, {t.Count(x => x > 33)} over 33 ms of {t.Count}"; }
        async Task<List<double>> Sweep(int n)
        {
            var times = new List<double>();
            ulong last = Time.GetTicksUsec();
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                _aimOverride = new Vector2(size.X * (0.2f + 0.6f * t), size.Y * (0.6f + 0.2f * Mathf.Sin(t * 12)));
                await Frame();
                ulong now = Time.GetTicksUsec(); times.Add((now - last) / 1000.0); last = now;
            }
            return times;
        }
        // the Tab menu's pak group for the first time: the click itself, then frames until every picture is there
        foreach (var run in new[] { "first", "second" })
        {
            var opening = Stopwatch.StartNew();
            OpenMenu(); _menu.ShowGroup(paks[0].Group);
            double click = opening.Elapsed.TotalMilliseconds;
            var frames = new List<double>(); ulong at = Time.GetTicksUsec(); double ready = -1;
            for (int i = 0; i < 3000 && ready < 0; i++)
            {
                await Frame();
                ulong now = Time.GetTicksUsec(); frames.Add((now - at) / 1000.0); at = now;
                if (Paks.PakIcons.Pending == 0 && i > 2) ready = opening.Elapsed.TotalMilliseconds;
            }
            GD.Print($"PAKLAG menu, {run} time: click {click:0} ms, all pictures after {ready:0} ms; frames {Stats(frames)}");
            CloseMenu();
            await Frame();
        }
        GD.Print($"PAKLAG memory {OS.GetStaticMemoryUsage() / 1e6:0} MB static, {System.GC.GetTotalMemory(false) / 1e6:0} MB managed, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.BufferMemUsed) / 1e6:0} MB buffers");
        var picks = new[] { paks.OrderBy(p => p.Size.Length()).ElementAt(paks.Count / 2), paks.OrderByDescending(p => p.Size.Length()).First() };
        var mixed = paks.Where((_, i) => i % 15 == 0).Take(30).ToList();
        foreach (var p in picks)
        {
            _profMs.Clear(); _profiling = true;
            var hold = Stopwatch.StartNew();
            Hold(p);
            GD.Print($"PAKLAG {p.Name} ({p.Size.X / 100:0.#} x {p.Size.Y / 100:0.#} x {p.Size.Z / 100:0.#} m): taking it in hand {hold.Elapsed.TotalMilliseconds:0} ms");
            GD.Print($"PAKLAG   sweep while held: {Stats(await Sweep(120))}");
            foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"PAKLAG     {k}: {v:0} ms total");
            _profiling = false;
        }
        // place a row of different models: time each click and the frames after it
        var place = new List<double>(); var after = new List<double>();
        _profMs.Clear(); _profiling = true;
        for (int i = 0; i < mixed.Count; i++)
        {
            Hold(mixed[i]);
            _aimOverride = new Vector2(size.X * (0.15f + 0.7f * i / mixed.Count), size.Y * 0.7f);
            await Frame(); await Frame();
            var sw = Stopwatch.StartNew();
            PlaceHeld();
            place.Add(sw.Elapsed.TotalMilliseconds);
            ulong l0 = Time.GetTicksUsec();
            for (int k = 0; k < 3; k++) { await Frame(); ulong n0 = Time.GetTicksUsec(); after.Add((n0 - l0) / 1000.0); l0 = n0; }
        }
        GD.Print($"PAKLAG placing {mixed.Count} models: click {Stats(place)}; frames after: {Stats(after)}");
        foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"PAKLAG     {k}: {v:0} ms total");
        _profiling = false;
        Hold(picks[0]);
        _profMs.Clear(); _profiling = true;
        GD.Print($"PAKLAG sweep with {_objects.Objects.Count} placed: {Stats(await Sweep(120))}");
        foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"PAKLAG     {k}: {v:0} ms total");
        GD.Print($"PAKLAG fps {Engine.GetFramesPerSecond()}, draw calls {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)}, " +
                 $"primitives {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)}");
        GetTree().Quit(0);
    }
}
