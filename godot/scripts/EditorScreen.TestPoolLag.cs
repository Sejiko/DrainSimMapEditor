using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-pool-lag` (on an opened level with a pool under the view's centre): frame times in the Water tool's
/// Pool mode, the camera turning slowly over the pool, without and with the pool selected, and in the Move tool.</summary>
public partial class EditorScreen
{
    async void TestPoolLagAndQuit()
    {
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        for (int i = 0; i < 30; i++) await Frame();
        _focusLost = false;
        var mid = GetViewport().GetVisibleRect().Size / 2;
        var pool = AimedWater(mid) is { } w ? w.Body : (WaterLayer.Body?)null;
        if (App.Arg(_args, "--mid-shot") != null) _ui.Visible = false;
        GD.Print($"POOLLAG pool under the centre: {pool != null}, bodies {_water.Bodies.Count}");
        var cam0 = _camera.GlobalTransform;
        async Task Run(string what, int n)
        {
            _camera.GlobalTransform = cam0;
            _profMs.Clear(); _profiling = true;
            var t = new List<double>(); ulong last = Time.GetTicksUsec();
            for (int i = 0; i < n; i++)
            {   // turn a little each frame: the aim moves over the pool like a player looking around
                _camera.RotateY(0.004f);
                await Frame(); ulong now = Time.GetTicksUsec(); t.Add((now - last) / 1000.0); last = now;
            }
            _profiling = false;
            var s = t.OrderBy(x => x).ToList();
            GD.Print($"POOLLAG {what}: median {s[s.Count / 2]:0.0} ms, 90% {s[s.Count * 9 / 10]:0.0} ms, max {s[^1]:0.0} ms");
            foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"POOLLAG   {what} {k}: {v / n:0.00} ms/frame");
        }
        SetTool(Tool.Move); _objects.SetSelection(System.Array.Empty<PlacedObject>());
        await Run("move tool, nothing selected", 90);
        SetTool(Tool.Water); _waterPool = true;
        if (App.Arg(_args, "--clear-water") != null) { _water.Bodies.Clear(); _water.Rebuild(); ObjectsChanged(); }   // aiming at the empty basin
        await Run("water pool mode, nothing selected", 90);
        GD.Print($"POOLLAG preview: {(_poolPreview == null ? "none" : $"{_poolPreview.Cells} cells, leaks {_poolPreview.Leaks}, middle {_poolPreview.Middle}")}, job {_previewJob != null}");
        if (App.Arg(_args, "--preview-shot") is string ps)
        {
            _camera.GlobalTransform = cam0; _ui.Visible = true;
            for (int i = 0; i < 60 && (_previewJob != null || _poolPreview == null); i++) await Frame();
            for (int i = 0; i < 5; i++) await Frame();
            GetViewport().GetTexture().GetImage().SavePng(ps); GetTree().Quit(); return;
        }
        if (pool is WaterLayer.Body pb) SelectPool(pb);
        await Run("water pool mode, pool selected", 90);
        SetTool(Tool.Move); if (pool is WaterLayer.Body pb2) SelectPool(pb2);
        await Run("move tool, pool selected", 90);
        UpdateGizmo(); _hotHandle = 0;
        if (StartGizmoDrag())
        {
            _camera.GlobalTransform = cam0;
            var t = new List<double>(); ulong last = Time.GetTicksUsec(); _profMs.Clear(); _profiling = true;
            for (int i = 0; i < 60; i++) { FeedGizmoDrag(_dragDir.Normalized() * 3); await Frame();
                if (i == 40 && App.Arg(_args, "--mid-shot") is string ms) { await Frame(); await Frame(); GetViewport().GetTexture().GetImage().SavePng(ms); } ulong now = Time.GetTicksUsec(); t.Add((now - last) / 1000.0); last = now; }
            _profiling = false;
            ulong r0 = Time.GetTicksUsec(); EndGizmoDrag(); double rel = (Time.GetTicksUsec() - r0) / 1000.0;
            var s = t.OrderBy(x => x).ToList();
            GD.Print($"POOLLAG dragging the level: median {s[s.Count / 2]:0.0} ms, max {s[^1]:0.0} ms; release {rel:0} ms");
            foreach (var (k, v) in _profMs.OrderByDescending(kv => kv.Value).Take(6)) GD.Print($"POOLLAG   drag {k}: {v / 60:0.00} ms/frame");
            var ta = new List<double>(); ulong la = Time.GetTicksUsec();
            for (int i = 0; i < 60; i++) { await Frame(); ulong now = Time.GetTicksUsec(); ta.Add((now - la) / 1000.0); la = now; }
            if (App.Arg(_args, "--after-shot") is string as2) { for (int i = 0; i < 40; i++) await Frame(); GetViewport().GetTexture().GetImage().SavePng(as2); }
            GD.Print($"POOLLAG after release: max {ta.Max():0.0} ms, level {_water.Bodies[0].Level:0}, rebuilding {_water.Rebuilding}");
        }
        GetTree().Quit();
    }
}
