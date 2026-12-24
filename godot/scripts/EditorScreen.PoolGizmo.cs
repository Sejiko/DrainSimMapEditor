using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// The gizmo of a selected Pool ("make the pool gizmo simpler, the only thing we change is the height"):
/// instead of the box with three arrows, a gauge: a ruler from the pool's floor to where it overflows, with a tab at the
/// level (PO picked it over one up / down arrow). It shows the level and depth, stops at the floor and at the overflow,
/// and on release fills the basin again at the new level (a higher level reaches over low steps and pillars, a lower
/// one leaves them dry).
/// </summary>
public partial class EditorScreen
{

    static bool IsPool(TerrainProxy tp) => tp.Kind == TerrainProxy.Kinds.Water && tp.WaterBodies is { Count: > 0 } ws && ws.All(b => b.Pool);
    TerrainProxy SelectedPool => _objects.Selected.Count == 1 && GizmoPrimary is TerrainProxy tp && IsPool(tp) ? tp : null;

    /// <summary>The Water tool in Pool mode with a pool selected (the one just filled, or one clicked): its level gizmo
    /// shows there too ("when Pool is picked with the wheel the gizmo doesn't change with F7").</summary>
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
            ShowStatus("");   // (playtest 4: too many hints; its gauge shows what to do)
            return true;
        }
        return false;
    }

    /// <summary>What the gizmo shows of a pool: its level, the lowest floor under it and the level it overflows at
    /// (SpillFound false: it still had not run out at the last level tried).</summary>
    sealed record PoolInfo(string Key, double Floor, double Spill, bool SpillFound, long Ms, double FirstBarrier)
    {
        /// <summary>The top of what holds the water (the fill counts water up to 3 cm over a wall as held; Spill is past that).</summary>
        public double Rim => Spill - 4;
    }
    PoolInfo _poolInfo;
    bool _poolDrag, _poolLifted;
    List<WaterLayer.Body> _dragStartBodies;
    double _poolDragLevel;

    /// <summary>The pool and what shapes it (pieces, dirt): moving a wall works its overflow out again (the old key, the
    /// pool alone, kept the spill height of before).</summary>
    string PoolKey(TerrainProxy tp) => $"{tp.WaterBodies.Count}:{tp.WaterBodies[0]}:{_objects.ShapeVersion}:{_dirt.Version}";
    static double PoolLevel(TerrainProxy tp) => tp.Position.Z + tp.Size.Z / 2;

    PoolInfo InfoOf(TerrainProxy tp)
    {
        string key = PoolKey(tp);
        if (_poolInfo?.Key == key || _poolDrag && _poolInfo != null) return _poolInfo;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double level = tp.WaterBodies[0].Level;
        double floor = PoolFloor(tp.WaterBodies, level, out _);
        var (spill, found, first) = FindSpill(tp.WaterBodies, level);
        _poolInfo = new PoolInfo(key, floor, spill, found, sw.ElapsedMilliseconds, first);
        if (OS.HasEnvironment("DSME_POOL_DEBUG")) GD.Print($"[pool] info {_poolInfo.Ms} ms: floor {floor:0}, overflow {spill:0} ({found})");
        return _poolInfo;
    }

    // ---------------------------------------------------------------- floor and overflow
    static WaterLayer.Body Unbounded(double level) => new(-1_000_000, -1_000_000, 1_000_000, 1_000_000, level);

    /// <summary>The boxes of the water-blocking pieces that stand in a column (its centre), with their bottom and top (uu).</summary>
    IEnumerable<(float Bottom, float Top)> PiecesIn(Vector2I c)
    {
        float v = (float)WaterLayer.CellUu;
        var p = new Vector2((c.X + 0.5f) * v, (c.Y + 0.5f) * v);
        if (!Blockers.TryGetValue(WaterFill.Tile(p.X, p.Y), out var boxes)) yield break;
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

    /// <summary>How deep a pool really is (uu): its level over the lowest floor under it.</summary>
    double PoolDepthOf(WaterLayer.Body b)
    {
        var key = (b, _water.Version, _dirt.Version, _objects.ShapeVersion);
        if (_poolDepthKey != key) { _poolDepthKey = key; _poolDepth = b.Level - PoolFloor(_water.GroupOf(b), b.Level, out _); }
        return _poolDepth;
    }
    (WaterLayer.Body, int, int, int) _poolDepthKey;
    double _poolDepth;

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

    /// <summary>The highest floor under the pool (every column): below it a lower level leaves ground dry.</summary>
    double PoolFloorMax(IEnumerable<WaterLayer.Body> rects, double level)
    {
        double high = double.MinValue;
        foreach (var c in CellsOf(rects)) high = Math.Max(high, FloorUnder(c, level));
        return high;
    }

    /// <summary>The lowest barrier around a set of wet columns.</summary>
    double LowestBarrier(CellSet wet, double level)
    {
        double low = double.MaxValue;
        foreach (var c in wet)
            foreach (var s in WaterFill.Neighbours)
            {
                var n = c + s;
                if (!wet.Contains(n)) low = Math.Min(low, Barrier(n, level));
            }
        return low;
    }

    /// <summary>The level at which the pool overflows: the lowest barrier around it, checked with a fill just above it;
    /// when the water only spread over a low step or pillar inside the basin, the next barrier around that (up to 5 times).</summary>
    (double Spill, bool Found, double First) FindSpill(List<WaterLayer.Body> rects, double level)
    {
        var wet = new CellSet(CellsOf(rects));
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

    /// <summary>A small label beside a point of the gizmo (0 main, 1 overflow, 2 floor, 3 to 5 the arrows' letters, 6 and 7 at the crosshair's spot); `side` 0 centred above, 1 right of it, 2 on it.</summary>
    void PoolTag(int i, Vector3 at, string text, int side)
    {
        if (_poolTags == null)
        {
            _poolTags = new PanelContainer[8]; _poolTagText = new Label[8];
            for (int k = 0; k < 8; k++)
            {
                _poolTags[k] = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
                _poolTagText[k] = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
                if (k > 0) _poolTagText[k].AddThemeFontSizeOverride("font_size", 14);
                if (k is > 2 and < 6)
                {   // a letter on the arrow, no plate behind it
                    _poolTags[k].AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
                    _poolTagText[k].AddThemeFontSizeOverride("font_size", 18);
                    _poolTagText[k].AddThemeColorOverride("font_color", AxisColors[k - 3].Lightened(0.35f));
                    _poolTagText[k].AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
                    _poolTagText[k].AddThemeConstantOverride("outline_size", 6);
                }
                _poolTags[k].AddChild(_poolTagText[k]);
                _hud.AddChild(_poolTags[k]);
            }
        }
        if (Behind(at)) return;
        var t = _poolTags[i];
        if (_poolTagText[i].Text != text) { _poolTagText[i].Text = text; t.ResetSize(); }
        var s = Screen(at); var sz = t.GetCombinedMinimumSize();
        t.Position = side == 0 ? s - new Vector2(sz.X / 2, sz.Y + 14) : side == 2 ? s - sz / 2 : s + new Vector2(22, -sz.Y / 2);
        var view = GetViewport().GetVisibleRect().Size;
        if (side == 1 && t.Position.X + sz.X > view.X - 8) t.Position = s - new Vector2(22 + sz.X, sz.Y / 2);   // no room right of the tab: left of it
        if (i != 6 && !new Rect2(Vector2.Zero, view).HasPoint(s)) return;   // its point is off the screen: no half of a label at the edge
        {   // whole on the screen (the height at the crosshair also when its top is above it)
            t.Position = t.Position.Clamp(new Vector2(8, 8), view - sz - new Vector2(8, 8));
        }
        t.Visible = true;
    }

    void Quad(Vector3 c, Vector3 r, Vector3 u, Color col) { Tri(c - r - u, c + r - u, c + r + u, col); Tri(c - r - u, c + r + u, c - r + u, col); }

    string PoolText(double level, PoolInfo info) => $"{(level - info.Floor) / 100:0.00} m deep";

    /// <summary>Draws the pool's gauge (instead of the three arrows) and its picking handle: all of the ruler.</summary>
    void DrawPoolGizmo(TerrainProxy pool, Vector3 centre)
    {
        var info = InfoOf(pool);
        double level = PoolLevel(pool);
        bool hot = (GizmoDragging ? _dragHandle : _hotHandle) == 0;
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Gauge(centre, info.Floor, level, info.Rim + 50, PoolText(level, info), hot, AxisColors[2], info.Rim,
              info.SpillFound ? $"overflows at {(info.Rim - info.Floor) / 100:0.00} m" : $"holds at least {(info.Rim - info.Floor) / 100:0.00} m", info.SpillFound);
        _gizmoMesh.SurfaceEnd();
        _handles.Add(new Handle(0, new[] { Screen(Uu(OnGauge(centre, info.Floor))), Screen(Uu(OnGauge(centre, info.Rim + 50))) }, false));
        if (!GizmoDragging) _hotHandle = PickHandle(AimPoint());
    }

    /// <summary>A gauge (playtest 1: the same for pools, water boxes, dirt and goals): a ruler from the floor up, a mark every
    /// metre (half a metre on short ones), a tab at the level with its height over the floor, and a dashed red line where a
    /// pool overflows.</summary>
    void Gauge(Vector3 at, double floor, double level, double top, string text, bool hot, Color col, double rim = double.NaN, string rimText = null, bool rimSure = true, float small = 1, bool over = false)
    {
        var cam = _camera.GlobalPosition;
        Vector3 P(double z) => OnGauge(at, z);
        var ink = new Color(0.88f, 0.92f, 0.96f);
        top = Math.Max(top, level);
        var g0 = P(floor); var g1 = P(top); var gat = P(level);
        // playtest 2: marks and tab stand square to the ruler (they followed the camera's tilt and looked crooked)
        var (right, up) = Upright(gat);
        _gaugeLine = (Screen(Uu(g0)), Screen(Uu(g1)));
        void Ruler()
        {
            OLine(g0, g1, 5 * small * WorldPerPixel((g0 + g1) / 2), ink, cam);
            double step = top - floor > 3000 ? 500 : top - floor > 300 ? 100 : 50;
            for (double h = 0; h <= top - floor + 0.1; h += step)
            {
                var p = P(floor + h); float pw = WorldPerPixel(p) * (h % 100 == 0 ? 1 : 0.6f) * small;
                OLine(p - right * 8 * pw, p + right * 8 * pw, 2 * pw, ink, cam);
            }
        }
        if (over || _camera.GlobalBasis.Z.Y > 0.87f) Ruler(); else InFront(Ruler);   // from above the ruler lies in the surface it measures: drawn over it
        float wpp = WorldPerPixel(gat) * (hot ? 1.2f : 1) * small;
        void Tab()
        {
            Quad(gat, right * 17 * wpp, up * 9 * wpp, OutlineColor);
            Quad(gat, right * 14 * wpp, up * 6 * wpp, hot ? HotColor : col);
            Line(gat - right * 7 * wpp, gat + right * 7 * wpp, 2 * wpp, OutlineColor with { A = 0.7f }, cam);   // a grip line
        }
        _tabSolid = true; _tabMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        try { Tab(); } finally { _tabSolid = false; _tabMesh.SurfaceEnd(); }
        var sl = Screen(Uu(gat));
        if (!double.IsNaN(rim))
        {
            var sp = P(rim); float sw = WorldPerPixel(sp);
            var red = new Color(1f, 0.32f, 0.28f, rimSure ? 1 : 0.5f);
            for (int k = -3; k < 3; k++) Line(sp + right * (k * 12 + 2) * sw, sp + right * (k * 12 + 9) * sw, 4 * sw, red, cam);
            if (GizmoDragging && rim - level > 40) { }   // while dragging the red line is enough until the level comes near it
            else if (Screen(Uu(sp)).DistanceTo(sl) < 42) text += $"   ·   {rimText}";
            else PoolTag(1, Uu(sp), rimText, 1);
        }
        // with a dirt or water tool in hand its own text stands at the crosshair: the label was drawn over it (UX round 5)
        if (!hot && (DirtTool || _tool == Tool.Water) && _crosshair.Hint.Length > 0 && (sl - AimPoint()).Abs() is var off && off.X < 260 && off.Y < 70) return;
        PoolTag(0, Uu(gat + right * 6 * wpp), text, 1);
    }

    /// <summary>A point of a gauge at height z (Godot): straight over its foot, along the world's Z axis from every view. (The
    /// user, after three pictures: turned to stand upright on the screen, it looked as if it leaned out of the box.)</summary>
    static Vector3 OnGauge(Vector3 at, double z) => G(new Vector3(at.X, at.Y, (float)z));

    /// <summary>Screen pixels for one uu up at a gauge's tab: what a drag on it goes by. Looking nearly along the ruler hardly a
    /// pixel is left of it: then the mouse goes up and down the screen.</summary>
    Vector2 GaugeDragDir(Vector3 at, double level)
    {
        var p = OnGauge(at, level); float full = 0.01f / WorldPerPixel(p);
        var d = (Screen(Uu(OnGauge(at, level + 50))) - Screen(Uu(OnGauge(at, level - 50)))) / 100;
        return d.Length() < full * 0.25f ? new Vector2(0, -full * 0.5f) : d;
    }

    (Vector2 Foot, Vector2 Top) _gaugeLine;   // the ruler as drawn last (screen)

    /// <summary>Right and up of a sign on an upright post at a point (Godot), turned to the camera; looking straight down
    /// the post, the camera's own.</summary>
    (Vector3 Right, Vector3 Up) Upright(Vector3 at)
    {
        var to = (_camera.GlobalPosition - at).Normalized();
        var right = Vector3.Up.Cross(to);
        if (right.Length() < 0.12f) return (_camera.GlobalBasis.X.Normalized(), _camera.GlobalBasis.Y.Normalized());
        right = right.Normalized();
        return (right, to.Cross(right).Normalized());
    }

    /// <summary>Draws lines solid where they are in view and faint where a wall or dirt hides them.</summary>
    void InFront(Action draw)
    {
        _inGauge = true;
        try { draw(); }
        finally { _inGauge = false; if (_gaugeOpen) { _gaugeMesh.SurfaceEnd(); _gaugeOpen = false; } }
    }

    /// <summary>Before placing (playtest 1: the wheel's height showed nothing until something was placed): a thin pole from the
    /// aimed spot up to the height, a square there and the number (into the gizmo's open surface).</summary>
    void HeightMark(Vector3 foot, double height, float size, Color col, string text)
    {
        var cam = _camera.GlobalPosition;
        var top = foot + new Vector3(0, 0, (float)height);
        if (Behind(foot)) return;
        // playtest 2: a height over the camera or out of the picture left nothing: the pole then ends at the edge, with an
        // arrow up and the number there
        bool Seen(Vector3 p) => !Behind(p) && GetViewport().GetVisibleRect().Grow(-60).HasPoint(Screen(p));
        bool cut = !Seen(top) && Seen(foot);
        if (cut)
        {
            float a = 0, b = 1;
            for (int i = 0; i < 14; i++) { float m = (a + b) / 2; if (Seen(foot.Lerp(top, m))) a = m; else b = m; }
            top = foot.Lerp(top, a);
        }
        else if (Behind(top)) return;
        float wpp = WorldPerPixel(G(top)), h = size / 2;
        InFront(() => OLine(G(foot), G(top), 2.5f * WorldPerPixel(G((foot + top) / 2)), col, cam));
        if (cut)
        {
            var (right, up) = Upright(G(top)); var t = G(top);
            foreach (var (k, cc) in new[] { (1.35f, OutlineColor), (1f, col) })
                Tri(t + up * 14 * k * wpp, t - right * 11 * k * wpp - up * 6 * k * wpp, t + right * 11 * k * wpp - up * 6 * k * wpp, cc);
        }
        else
        {
            var k = new[] { new Vector3(-h, -h, 0), new Vector3(h, -h, 0), new Vector3(h, h, 0), new Vector3(-h, h, 0) };
            Tri(G(top + k[0]), G(top + k[1]), G(top + k[2]), col with { A = 0.45f }); Tri(G(top + k[0]), G(top + k[2]), G(top + k[3]), col with { A = 0.45f });
            for (int i = 0; i < 4; i++) Line(G(top + k[i]), G(top + k[(i + 1) % 4]), 2 * wpp, col, cam);
        }
        PoolTag(6, top, text, 1);
    }

    /// <summary>The dirt tools before a sweep: how high the dirt will be at the aimed spot.</summary>
    void DrawDirtAim()
    {
        if (_tool is not (Tool.Dirt or Tool.DirtColumn or Tool.DirtFill) || ToolMenusOpen || GizmoDragging || _dragStart != null || GaugePiece != null && _hotHandle >= 0) return;
        if (_tool == Tool.DirtFill && DirtFillAt(AimPoint()) is { Leaks: false, Cells: > 0 }) return;   // its own preview shows
        if (GroundPoint(AimPoint()) is not Vector3 p || DirtAreas.VoxelAt(p) is var v && !DirtAreas.Inside(v) || OnGaugePiece(p)) return;
        double h = double.IsNaN(_dirtSetRaise) ? _dirt.RaiseUu : _dirtSetRaise;
        var foot = new Vector3((float)((v.X + 0.5) * V), (float)((v.Y + 0.5) * V), (float)_dirt.SurfaceUu(v.X, v.Y));
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Cube(G(new Vector3(0, 0, -100000)), 0.001f, Colors.White);   // (an empty surface is an error)
        bool open = _tool == Tool.DirtFill && DirtFillAt(AimPoint()) is { Leaks: true };   // a Fill that has nothing to fill here
        HeightMark(foot, h, (float)V, open ? new Color(1f, 0.32f, 0.28f) : new Color(0.95f, 0.72f, 0.42f), open ? "not walled in" : $"{h / 100:0.0} m high");
        _gizmoMesh.SurfaceEnd();
    }

    // ---------------------------------------------------------------- the gauge of dirt and water boxes
    /// <summary>The selected piece whose gauge shows: a pool with Move, Rotate, Scale and Select and in the water tool; a water
    /// box or dirt with Select and in its own tool (Move and Scale have their arrows for those).</summary>
    TerrainProxy GaugePiece
    {
        get
        {
            if (_waterStart != null || _dragStart != null || _sphereStroke || _selStart != null) return null;
            if (_objects.Selected.Count != 1 || GizmoPrimary is not TerrainProxy tp || tp.Kind is not (TerrainProxy.Kinds.Water or TerrainProxy.Kinds.Area)) return null;
            bool own = tp.Kind == TerrainProxy.Kinds.Water ? _tool == Tool.Water : DirtTool;
            return own || _tool == Tool.Select || GizmoTool && IsPool(tp) ? tp : null;
        }
    }

    /// <summary>The aim is on (or right beside) the piece whose gauge shows: that one says the height there.</summary>
    bool OnGaugePiece(Vector3 godot) => GaugePiece is TerrainProxy tp
        && Math.Abs(godot.X * 100 - tp.Position.X) < tp.Size.X / 2 + 45 && Math.Abs(godot.Z * 100 - tp.Position.Y) < tp.Size.Y / 2 + 45;

    void SelectDirt(DirtAreas.Area a)
    {
        var tp = new TerrainProxy { Kind = TerrainProxy.Kinds.Area, AreaValue = a, AreaParts = _dirt.GroupOf(a), PrefabId = "", Material = "" };
        FitProxy(tp);
        _objects.SetSelection(new PlacedObject[] { tp });
        _gizmoAnchor = null; _anchorFor = null;
        UpdateProps();
    }

    static string GaugeText(TerrainProxy tp, double h) => $"{h / 100:0.00} m {(tp.Kind == TerrainProxy.Kinds.Water ? "deep" : "high")}";

    /// <summary>The gauge of a water box or of dirt: only its tab is grabbed, so a new piece can start right beside it.</summary>
    void DrawPieceGauge(TerrainProxy tp)
    {
        double h = TerrainHeight(tp), top = tp.Position.Z + tp.Size.Z / 2;
        bool hot = (GizmoDragging ? _dragHandle : _hotHandle) == 0;
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        var at = GaugeSpot(tp);
        double floor = PieceFloor(tp);
        Gauge(at, floor, top, top + 50 * GaugeSmall(tp), top - floor > h + 5 ? $"{(top - floor) / 100:0.00} m high   ·   {h / 100:0.00} m on the dirt" : GaugeText(tp, h), hot, tp.Kind == TerrainProxy.Kinds.Water ? AxisColors[2] : new Color(0.95f, 0.62f, 0.3f),
              small: GaugeSmall(tp), over: tp.Kind == TerrainProxy.Kinds.Area && !GaugeHidden(tp, at, top));
        _gizmoMesh.SurfaceEnd();
        _handles.Add(new Handle(0, new[] { Screen(Uu(PieceTab(tp, h))) }, false));
        if (!GizmoDragging) _hotHandle = PickHandle(AimPoint());
    }

    /// <summary>Where a piece's gauge stands: in its very middle (the user, after playtest 3; on dirt it stood at the side
    /// towards the camera).</summary>
    static Vector3 GaugeSpot(TerrainProxy tp)
    {
        if (tp.Kind != TerrainProxy.Kinds.Area || !tp.Many) return tp.Position;
        // a Fill of several rectangles: the middle of the room, or of its largest part when the middle is not in it
        int mx = Mathf.FloorToInt(tp.Position.X / (float)V), my = Mathf.FloorToInt(tp.Position.Y / (float)V);
        if (tp.AreaParts.Any(a => mx >= a.X0 && mx <= a.X1 && my >= a.Y0 && my <= a.Y1)) return tp.Position;
        var big = tp.AreaParts.MaxBy(a => (a.X1 - a.X0 + 1) * (a.Y1 - a.Y0 + 1));
        return new Vector3((float)((big.X0 + big.X1 + 1) * V / 2), (float)((big.Y0 + big.Y1 + 1) * V / 2), tp.Position.Z);
    }

    /// <summary>Where a piece's tab is (Godot) at a height: up the ruler from the middle of the piece's bottom.</summary>
    Vector3 PieceTab(TerrainProxy tp, double height)
    {
        return OnGauge(GaugeSpot(tp), tp.Position.Z + tp.Size.Z / 2 - TerrainHeight(tp) + height);
    }

    /// <summary>Where a piece's gauge stands: where its height counts from; dirt partly on older dirt reaches down beside it, so
    /// there it is the bottom of its outline (the ground), not the older dirt's top.</summary>
    double PieceFloor(TerrainProxy tp)
    {
        double from = tp.Position.Z + tp.Size.Z / 2 - TerrainHeight(tp);
        return tp.Kind == TerrainProxy.Kinds.Area && tp.Below != 0 && DirtLines(tp) is { Length: > 0 } lines ? Math.Min(from, lines.Min(l => Math.Min(l.Item1.Y, l.Item2.Y)) * 100) : from;
    }

    /// <summary>Another piece or dirt stands between the camera and this piece's top (its own dirt does not count: the ruler
    /// stands inside it).</summary>
    bool GaugeHidden(TerrainProxy tp, Vector3 at, double top)
    {
        using var q = PhysicsRayQueryParameters3D.Create(_camera.GlobalPosition, G(at with { Z = (float)top + 5 }), 1u | ObjectLayer.PickLayer);
        q.Exclude = WithZones(null);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count == 0) return false;
        var d = (Uu(hit["position"].AsVector3()) - tp.Position).Abs();
        return d.X > tp.Size.X / 2 + 10 || d.Y > tp.Size.Y / 2 + 10 || d.Z > tp.Size.Z / 2 + 10;
    }

    /// <summary>The gauge's size on a piece (playtest 2: on a small one it covered the piece): full from 160 pixels across.</summary>
    float GaugeSmall(TerrainProxy tp)
    {
        var top = tp.Position + new Vector3(0, 0, tp.Size.Z / 2);
        if (Behind(top)) return 1;
        float px = Mathf.Max(tp.Size.X, tp.Size.Y) / 100 / WorldPerPixel(G(top));
        return Mathf.Clamp(px / 160, 0.4f, 1);
    }

    bool _gaugeDrag;
    double _gaugeStart;

    bool StartPieceDrag(TerrainProxy tp)
    {
        if (_hotHandle < 0) return false;
        Remember();
        _gaugeDrag = true;
        _gaugeStart = TerrainHeight(tp);
        _dragHandle = _hotHandle;
        _dragAcc = Vector2.Zero;
        _gizmoStart = new() { [tp] = (tp.Position, tp.Size, tp.Yaw, tp.Pitch, tp.Roll) };
        _dragDir = GaugeDragDir(GaugeSpot(tp), tp.Position.Z + tp.Size.Z / 2);   // pixels the tab moves per uu
        _stretchDrag = false; _grabPoint = null;
        _camera.InputEnabled = false;
        return true;
    }

    void FeedPieceDrag(Vector2 relative)
    {
        if (GaugePiece is not TerrainProxy tp) return;
        _dragAcc += relative;
        double h = _gaugeStart + _dragAcc.Dot(_dragDir) / _dragDir.LengthSquared();
        if (_snap) h = Math.Round(h / 10) * 10;
        SetTerrainHeight(tp, Math.Clamp(h, 10, 2000));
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
        _dragDir = GaugeDragDir(c, _poolDragLevel);   // pixels per uu up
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
        else if (Math.Abs(level - _poolDragLevel) > 0.5) { FitProxy(pool); _poolInfo = info with { Key = PoolKey(pool) }; ShowStatus($"Pool {(level - info.Floor) / 100:0.00} m deep." + (WaterVolumeWarning() is string w ? "   ·   " + w : "")); }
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
        if (leaks || cells == 0) { ShowStatus($"{(level - floor) / 100:0.00} m deep, the water would run out of the basin: it keeps its outline."); return false; }
        int grp = pool.WaterBodies[0].Group;
        if (grp == 0) grp = _water.NewGroup();
        _water.Bodies.RemoveAll(pool.WaterBodies.Contains);
        var nb = rects.Select(r => r with { Pool = true, Group = grp }).ToList();
        _water.Bodies.AddRange(nb);
        pool.WaterBodies = nb; pool.WaterValue = nb[0];
        FitProxy(pool);
        _objects.Refresh(pool);
        ShowStatus($"Pool: {cells * 0.0225:0.0} m², {(level - floor) / 100:0.00} m deep." + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
        if (OS.HasEnvironment("DSME_POOL_DEBUG")) GD.Print($"[pool] refill {sw.ElapsedMilliseconds} ms, {cells} cells");
        return true;
    }
}
