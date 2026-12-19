using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// The gizmo of a selected Pool (PO 2026-12-19: "make the pool gizmo simpler, the only thing we change is the height"):
/// instead of the box with three arrows, one handle for the water level, in two styles to try (F7):
/// A arrow: one up / down arrow on the surface; B gauge: a ruler from the pool's floor to where it overflows, with a tab
/// at the level. Both show the level and depth, stop at the floor and at the overflow, and on release fill the basin
/// again at the new level (a higher level reaches over low steps and pillars, a lower one leaves them dry).
/// </summary>
public partial class EditorScreen
{
    /// <summary>F7 test: false = A (arrow), true = B (gauge).</summary>
    public static bool PoolGauge;

    static bool IsPool(TerrainProxy tp) => tp.Kind == TerrainProxy.Kinds.Water && tp.WaterBodies is { Count: > 0 } ws && ws.All(b => b.Pool);
    TerrainProxy SelectedPool => _objects.Selected.Count == 1 && GizmoPrimary is TerrainProxy tp && IsPool(tp) ? tp : null;

    /// <summary>The Water tool in Pool mode with a pool selected (the one just filled, or one clicked): its level gizmo
    /// shows there too (PO 2026-12-19: "when Pool is picked with the wheel the gizmo doesn't change with F7").</summary>
    bool PoolInWaterTool => _tool == Tool.Water && _waterPool && _waterStart == null && SelectedPool != null;

    /// <summary>Selects a pool (all rectangles of its fill) as a box, like a click with Move.</summary>
    void SelectPool(WaterLayer.Body b)
    {
        var tp = new TerrainProxy { Kind = TerrainProxy.Kinds.Water, WaterValue = b, WaterBodies = _water.GroupOf(b), PrefabId = "", Material = "" };
        FitProxy(tp);
        _objects.SetSelection(new PlacedObject[] { tp });
        _gizmoAnchor = null; _anchorFor = null;
    }

    /// <summary>Water tool, Pool mode, left press: the level handle drags; a click on a pool selects it (no second fill on
    /// top); else the basin fills and the new pool is selected. True when handled.</summary>
    bool PoolToolClick(Vector2 at)
    {
        if (PoolInWaterTool && _hotHandle >= 0 && StartGizmoDrag()) return true;
        if (AimedWater(at) is { } w && w.Body.Pool)
        {
            SelectPool(w.Body);
            ShowStatus("Pool selected: drag its handle for the water level   ·   F7: arrow / gauge   ·   click elsewhere fills a new pool");
            return true;
        }
        return false;
    }

    /// <summary>What the gizmo shows of a pool: its level, the lowest floor under it and the level it overflows at
    /// (SpillFound false: it still had not run out at the last level tried).</summary>
    sealed record PoolInfo(string Key, double Floor, double Spill, bool SpillFound, long Ms, double FirstBarrier, double Unused)
    {
        /// <summary>The top of what holds the water (the fill counts water up to 3 cm over a wall as held; Spill is past that).</summary>
        public double Rim => Spill - 4;
    }
    PoolInfo _poolInfo;
    bool _poolDrag, _poolLifted;
    List<WaterLayer.Body> _dragStartBodies;
    double _poolDragLevel;

    static string PoolKey(TerrainProxy tp) => $"{tp.WaterBodies.Count}:{tp.WaterBodies[0]}";
    static double PoolLevel(TerrainProxy tp) => tp.Position.Z + tp.Size.Z / 2;

    PoolInfo InfoOf(TerrainProxy tp)
    {
        string key = PoolKey(tp);
        if (_poolInfo?.Key == key || _poolDrag && _poolInfo != null) return _poolInfo;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double level = tp.WaterBodies[0].Level;
        double floor = PoolFloor(tp.WaterBodies, level, out _);
        var (spill, found, first) = FindSpill(tp.WaterBodies, level);
        _poolInfo = new PoolInfo(key, floor, spill, found, sw.ElapsedMilliseconds, first, double.NaN);
        if (OS.HasEnvironment("DSME_POOL_DEBUG")) GD.Print($"[pool] info {_poolInfo.Ms} ms: floor {floor:0}, overflow {spill:0} ({found})");
        return _poolInfo;
    }

    // ---------------------------------------------------------------- floor and overflow
    static WaterLayer.Body Unbounded(double level) => new(-1_000_000, -1_000_000, 1_000_000, 1_000_000, level);

    /// <summary>The boxes of the water-blocking pieces that stand in a column (its centre), with their bottom and top (uu).</summary>
    IEnumerable<(float Bottom, float Top)> PiecesIn(Vector2I c)
    {
        _blockerIndex ??= BlockerIndex();
        float v = (float)WaterLayer.CellUu;
        var p = new Vector2((c.X + 0.5f) * v, (c.Y + 0.5f) * v);
        if (!_blockerIndex.TryGetValue(BlockerTile(p.X, p.Y), out var boxes)) yield break;
        foreach (var b in boxes)
        {
            var d = new Vector3(p.X - b.C.X, p.Y - b.C.Y, 0);
            if (Mathf.Abs(d.Dot(b.X)) > b.Half.X || Mathf.Abs(d.Dot(b.Y)) > b.Half.Y) continue;
            float ext = Mathf.Abs(b.X.Z) * b.Half.X + Mathf.Abs(b.Y.Z) * b.Half.Y + Mathf.Abs(b.Z.Z) * b.Half.Z;
            yield return (b.C.Z - ext, b.C.Z + ext);
        }
    }

    /// <summary>What the water stands on in a column: the dirt, or a piece's top under the level (a floor piece).</summary>
    double FloorUnder(Vector2I c, double level)
    {
        double f = _water.Ground(c.X, c.Y);
        foreach (var (_, top) in PiecesIn(c)) if (top < level && top > f) f = top;
        return f;
    }

    /// <summary>The level at which water standing next to this column runs into it: over the ground and over the
    /// pieces (walls stacked on walls too) that hold it now.</summary>
    double Barrier(Vector2I c, double level)
    {
        if (!WaterLayer.Inside(c)) return level;   // the map edge is no wall
        double z = Math.Max(level, _water.Ground(c.X, c.Y));
        for (int it = 0; it < 8; it++)
        {
            bool raised = false;
            foreach (var (bottom, top) in PiecesIn(c))
                if (z - 1 >= bottom && z - 1 <= top + 3) { z = top + 4; raised = true; }
            if (!raised) break;
        }
        return z;
    }

    static IEnumerable<Vector2I> CellsOf(IEnumerable<WaterLayer.Body> rects)
    {
        foreach (var r in rects)
            for (int x = r.X0; x <= r.X1; x++)
            for (int y = r.Y0; y <= r.Y1; y++)
                yield return new Vector2I(x, y);
    }

    /// <summary>The lowest floor under the pool, and its column (where a fill at another level starts).</summary>
    double PoolFloor(IEnumerable<WaterLayer.Body> rects, double level, out Vector2I deepest)
    {
        _blockerIndex = BlockerIndex();
        try
        {
            double low = double.MaxValue; deepest = default;
            foreach (var r in rects)
            {
                int step = Math.Max(1, Math.Max(r.X1 - r.X0, r.Y1 - r.Y0) / 64);
                for (int x = r.X0; x <= r.X1; x += step)
                for (int y = r.Y0; y <= r.Y1; y += step)
                {
                    var c = new Vector2I(x, y);
                    double f = FloorUnder(c, level);
                    if (f < low) { low = f; deepest = c; }
                }
            }
            return low;
        }
        finally { _blockerIndex = null; }
    }

    /// <summary>The highest floor under the pool (every column): below it a lower level leaves ground dry.</summary>
    double PoolFloorMax(IEnumerable<WaterLayer.Body> rects, double level)
    {
        _blockerIndex = BlockerIndex();
        try
        {
            double high = double.MinValue;
            foreach (var c in CellsOf(rects)) high = Math.Max(high, FloorUnder(c, level));
            return high;
        }
        finally { _blockerIndex = null; }
    }

    /// <summary>The lowest barrier around a set of wet columns.</summary>
    double LowestBarrier(HashSet<Vector2I> wet, double level)
    {
        _blockerIndex = BlockerIndex();
        try
        {
            double low = double.MaxValue;
            foreach (var c in wet)
                foreach (var s in Neighbours)
                {
                    var n = c + s;
                    if (!wet.Contains(n)) low = Math.Min(low, Barrier(n, level));
                }
            return low;
        }
        finally { _blockerIndex = null; }
    }

    /// <summary>The level at which the pool overflows: the lowest barrier around it, checked with a fill just above it;
    /// when the water only spread over a low step or pillar inside the basin, the next barrier around that (up to 5 times).</summary>
    (double Spill, bool Found, double First) FindSpill(List<WaterLayer.Body> rects, double level)
    {
        var wet = new HashSet<Vector2I>(CellsOf(rects));
        double spill = LowestBarrier(wet, level), first = spill;
        PoolFloor(rects, level, out var start);
        for (int i = 0; i < 5 && spill < GameUnits.MaxTopZ; i++)
        {
            var (_, cells, leaks) = ComputeFill(start, wet.Count + 20000, rays: 1, clip: Unbounded(spill + 1), edgeLeaks: true);
            if (leaks) return (spill, true, first);
            if (_lastFillWet == null || cells <= wet.Count) return (spill, false, first);
            wet = _lastFillWet;
            spill = LowestBarrier(wet, spill + 1);
        }
        return (Math.Min(spill, GameUnits.MaxTopZ), false, first);
    }

    // ---------------------------------------------------------------- drawing
    PanelContainer[] _poolTags;
    Label[] _poolTagText;

    void HidePoolTags()
    {
        if (_poolTags == null) return;
        foreach (var t in _poolTags) t.Visible = false;
    }

    /// <summary>A small label beside a point of the gizmo (0 main, 1 overflow, 2 floor); `side` 0 centred above, 1 right of it.</summary>
    void PoolTag(int i, Vector3 at, string text, int side)
    {
        if (_poolTags == null)
        {
            _poolTags = new PanelContainer[3]; _poolTagText = new Label[3];
            for (int k = 0; k < 3; k++)
            {
                _poolTags[k] = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
                _poolTagText[k] = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
                if (k > 0) _poolTagText[k].AddThemeFontSizeOverride("font_size", 13);
                _poolTags[k].AddChild(_poolTagText[k]);
                _hud.AddChild(_poolTags[k]);
            }
        }
        if (Behind(at)) return;
        var t = _poolTags[i];
        if (_poolTagText[i].Text != text) { _poolTagText[i].Text = text; t.ResetSize(); }
        var s = Screen(at); var sz = t.GetCombinedMinimumSize();
        t.Position = side == 0 ? s - new Vector2(sz.X / 2, sz.Y + 14) : s + new Vector2(22, -sz.Y / 2);
        t.Visible = true;
    }

    void Quad(Vector3 c, Vector3 r, Vector3 u, Color col) { Tri(c - r - u, c + r - u, c + r + u, col); Tri(c - r - u, c + r + u, c - r + u, col); }

    string PoolText(double level, PoolInfo info) => $"Water {level / 100:0.00} m   ·   {(level - info.Floor) / 100:0.00} m deep";

    /// <summary>Draws the pool's level handle (instead of the three arrows) and its picking handle.</summary>
    void DrawPoolGizmo(TerrainProxy pool, Vector3 centre)
    {
        var info = InfoOf(pool);
        double level = PoolLevel(pool);
        var at = new Vector3(centre.X, centre.Y, (float)level);
        var gat = G(at);
        float wpp = WorldPerPixel(gat);
        var cam = _camera.GlobalPosition;
        var right = _camera.GlobalBasis.X.Normalized(); var upCam = _camera.GlobalBasis.Y.Normalized();
        var up = Vector3.Up;
        bool hot = (GizmoDragging ? _dragHandle : _hotHandle) == 0;
        var col = hot ? HotColor : AxisColors[2];
        string over = info.SpillFound ? $"overflows at {info.Rim / 100:0.00} m" : $"holds to at least {info.Rim / 100:0.00} m";
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        if (!PoolGauge)
        {   // A: one arrow, both ways
            float len = 70 * wpp, th = 5 * wpp * (hot ? 1.5f : 1f);
            var top = gat + up * len; var bot = gat - up * len;
            OLine(bot, top, th, col, cam);
            OCone(top, up, 10 * wpp, 22 * wpp, col, wpp);
            OCone(bot, -up, 10 * wpp, 22 * wpp, col, wpp);
            OBall(gat, 7 * wpp, Colors.White, wpp);
            _handles.Add(new Handle(0, new[] { Screen(Uu(bot - up * 22 * wpp)), Screen(Uu(top + up * 22 * wpp)) }, false));
            PoolTag(0, Uu(top + up * 26 * wpp), PoolText(level, info), 0);
            PoolTag(1, Uu(bot - up * 40 * wpp), $"drag up / down   ·   {over}", 0);
        }
        else
        {   // B: a gauge from the floor to the overflow, a tab at the level
            double hi = info.Rim + 50;
            var g0 = G(new Vector3(at.X, at.Y, (float)info.Floor)); var g1 = G(new Vector3(at.X, at.Y, (float)hi));
            float w = WorldPerPixel((g0 + g1) / 2);
            OLine(g0, g1, 5 * w, new Color(0.88f, 0.92f, 0.96f), cam);
            double stepM = (hi - info.Floor) / 100 > 30 ? 5 : 1;
            for (double z = Math.Ceiling(info.Floor / 100 / stepM) * stepM * 100; z <= hi; z += stepM * 100)
            {
                var p = G(new Vector3(at.X, at.Y, (float)z)); float pw = WorldPerPixel(p);
                OLine(p - right * 8 * pw, p + right * 8 * pw, 2 * pw, new Color(0.88f, 0.92f, 0.96f), cam);
            }
            var sp = G(new Vector3(at.X, at.Y, (float)info.Rim)); float sw = WorldPerPixel(sp);
            var red = new Color(1f, 0.32f, 0.28f);
            for (int k = -3; k < 3; k++) Line(sp + right * (k * 12 + 2) * sw, sp + right * (k * 12 + 9) * sw, 4 * sw, info.SpillFound ? red : red with { A = 0.5f }, cam);
            Quad(gat, right * 17 * wpp, upCam * 9 * wpp, OutlineColor);
            Quad(gat, right * 14 * wpp, upCam * 6 * wpp, col);
            Line(gat + right * 14 * wpp, gat + right * 24 * wpp, 3 * wpp, col, cam);
            _handles.Add(new Handle(0, new[] { Screen(Uu(g0)), Screen(Uu(g1)) }, false));
            PoolTag(0, Uu(gat + right * 6 * wpp), PoolText(level, info), 1);
            PoolTag(1, Uu(sp), over + "   ·   drag the tab", 1);
            PoolTag(2, Uu(g0), $"floor {info.Floor / 100:0.00} m", 1);
        }
        _gizmoMesh.SurfaceEnd();
        if (!GizmoDragging) _hotHandle = PickHandle(AimPoint());
    }

    static Vector3 Uu(Vector3 godot) => new(godot.X * 100, godot.Z * 100, godot.Y * 100);

    // ---------------------------------------------------------------- dragging
    bool StartPoolDrag(TerrainProxy pool)
    {
        if (_hotHandle < 0) return false;
        Remember();
        _poolDrag = true;
        _poolDragLevel = PoolLevel(pool);
        _poolLifted = _water.BeginLift(pool.WaterBodies);   // the drag moves only the pool's own mesh
        _dragStartBodies = pool.WaterBodies.ToList();
        InfoOf(pool);
        _dragHandle = _hotHandle;
        _dragAcc = Vector2.Zero;
        _gizmoStart = new() { [pool] = (pool.Position, pool.Size, pool.Yaw, pool.Pitch, pool.Roll) };
        var c = new Vector3(GizmoCentre().X, GizmoCentre().Y, (float)_poolDragLevel);
        _dragAxis = new Vector3(0, 0, 1);
        _dragDir = (Screen(c + _dragAxis * 100) - Screen(c)) / 100;   // pixels per uu up
        if (_dragDir.LengthSquared() < 1e-6f) _dragDir = new Vector2(0, -0.2f);   // looking straight down: drag the mouse up
        _stretchDrag = false; _grabPoint = null;
        _camera.InputEnabled = false;
        return true;
    }

    void FeedPoolDrag(Vector2 relative)
    {
        if (SelectedPool is not TerrainProxy pool || _gizmoStart == null || !_gizmoStart.TryGetValue(pool, out var s)) return;
        _dragAcc += relative;
        float dl = _dragDir.LengthSquared();
        double level = _poolDragLevel + _dragAcc.Dot(_dragDir) / dl;
        if (_snap) level = Math.Round(level / WaterGrid) * WaterGrid;
        var info = InfoOf(pool);
        level = Math.Clamp(level, info.Floor + 5, Math.Max(info.Floor + 5, info.Rim));
        pool.Position = s.Pos + new Vector3(0, 0, (float)(level - _poolDragLevel));
        _objects.Refresh(pool);
        _crosshair.Hint = $"{PoolText(level, info)}   ({(level - _poolDragLevel) / 100:+0.00;-0.00} m)";
    }

    void EndPoolDrag()
    {
        var pool = SelectedPool;
        _poolDrag = false;
        bool lifted = _poolLifted; _poolLifted = false;
        _dragHandle = -1;
        _gizmoStart = null;
        _camera.InputEnabled = !ToolMenusOpen;
        if (pool == null) { if (lifted) _water.RebuildSoon(); return; }
        _poolLifted = lifted; SyncTerrainProxies(); _poolLifted = false;
        double level = pool.WaterBodies[0].Level;
        var info = _poolInfo;   // from the drag's start (the level changed, so InfoOf would work it out again)
        // the outline stays when going up no wall top or step around it was passed, and going down no floor inside it
        // (straight walls: the dam); else the basin is filled again (~0.25 s on the dam)
        bool same = info != null && (level >= _poolDragLevel ? level < info.FirstBarrier : level > PoolFloorMax(_dragStartBodies, level));
        if (Math.Abs(level - _poolDragLevel) > 0.5 && !same) RefillPool(pool, level);
        else if (Math.Abs(level - _poolDragLevel) > 0.5) { FitProxy(pool); _poolInfo = info with { Key = PoolKey(pool) }; ShowStatus($"Pool at {level / 100:0.00} m, {(level - info.Floor) / 100:0.00} m deep." + (WaterVolumeWarning() is string w ? "   ·   " + w : "")); }
        if (lifted || Math.Abs(level - _poolDragLevel) > 0.5) _water.RebuildSoon();   // the real water, in the background
        ObjectsChanged();
    }

    /// <summary>The basin filled again at a new level, from its deepest column: a higher level reaches over low steps
    /// inside it, a lower one leaves them dry. Kept as it is when that fails (it ran out, or nothing is below the level).</summary>
    bool RefillPool(TerrainProxy pool, double level)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double floor = PoolFloor(pool.WaterBodies, level, out var start);
        if (floor >= level) { ShowStatus("The water is below the pool's floor."); return false; }
        var (rects, cells, leaks) = ComputeFill(start, PoolCap, rays: 1, clip: Unbounded(level), edgeLeaks: true);
        if (leaks || cells == 0) { ShowStatus($"At {level / 100:0.00} m the water would run out of the basin: it keeps its outline."); return false; }
        int grp = pool.WaterBodies[0].Group;
        if (grp == 0) grp = _water.NewGroup();
        _water.Bodies.RemoveAll(pool.WaterBodies.Contains);
        var nb = rects.Select(r => r with { Pool = true, Group = grp }).ToList();
        _water.Bodies.AddRange(nb);
        pool.WaterBodies = nb; pool.WaterValue = nb[0];
        FitProxy(pool);
        _objects.Refresh(pool);
        ShowStatus($"Pool at {level / 100:0.00} m: {cells * 0.0225:0.0} m², {(level - floor) / 100:0.00} m deep." + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
        if (OS.HasEnvironment("DSME_POOL_DEBUG")) GD.Print($"[pool] refill {sw.ElapsedMilliseconds} ms, {cells} cells");
        return true;
    }
}
