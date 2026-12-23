using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The standing water tool: Box sweeps and Pool fills, their preview and the aim drawn for them.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- water fill
    /// <summary>Fill the room or basin around a column with water `_waterDepth` deep (above that column's ground): every
    /// column reachable from it whose ground lies below the water level and that no water-blocking piece (building pieces
    /// with "Water flows around it", water blockers) stands in. Stored as rectangles of one level. Refuses when the water
    /// would run out of the map or spread too far (no walls around).</summary>
    void FillWater(Vector2I start, WaterFill.Result pre = null)
    {
        if (!WaterLayer.Inside(start)) { ShowStatus("Water only fits inside the red border (the 153.6 m build area)."); return; }
        // Pool: one sample per cell, its centre: a cell is water when its centre is clear of walls (as close to turned walls
        // as the grid allows); the bodies are marked so the export keeps exactly these cells
        // capped: an open area froze the editor; the preview's search when it covers this click (no second search)
        var (rects, cells, leaks) = pre != null ? (pre.Rects, pre.Cells, pre.Leaks) : ComputeFill(start, PoolCap, rays: 1, edgeLeaks: true);
        if (pre != null) { _fillLeakEdge = pre.LeakEdge; _fillWay = pre.Out; }
        if (leaks)
        {   // say which: the way out (to close it), or the size ("can't add a pool into the dam")
            ShowStatus(_fillWay is { GapM: > 0 } way
                ? $"No pool here: the water gets out through a gap of {way.GapM:0.0#} m at x {way.Gap.X * WaterLayer.CellUu / 100:0.0}, y {way.Gap.Y * WaterLayer.CellUu / 100:0.0} m (red ring). Close it, or use Box (R)."
                : _fillLeakEdge is Vector2I edge
                ? $"No pool here: the water is not enclosed, it runs out of the build area at x {edge.X * WaterLayer.CellUu / 100:0.0}, y {edge.Y * WaterLayer.CellUu / 100:0.0} m (the map edge is no wall). Close the basin there with a wall or higher ground."
                : $"No pool here: the water is not enclosed within {PoolCap * 0.0225:#,0} m² (an open area, or a bigger basin). Close it with walls or higher ground, or use Box (R).");
            return;
        }
        if (cells == 0) { ShowStatus("Nothing to fill here."); return; }
        Remember();
        int grp = _water.NewGroup(); _water.Bodies.AddRange(rects.Select(r => r with { Pool = true, Group = grp }));
        _water.RebuildSoon();   // the drawn water in the background (the whole map's pass: ~0.45 s on the dam)
        ObjectsChanged();
        ShowStatus($"Filled {cells * 0.0225:0.0} m² with {_waterDepth:0} cm of water. Del on it removes it." + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
    }

    /// <summary>The warning when the level's standing water is over the played limit (WaterLayer.VolumeLimitM3); else null.</summary>
    string WaterVolumeWarning()
    {
        double v = _water.VolumeM3();
        return v > WaterLayer.VolumeLimitM3
            ? $"Too much standing water: {v:#,0} m³ (the game starts about {WaterLayer.VolumeLimitM3:#,0} m³ without spikes, e.g. 52 x 52 m, 50 m deep). Above that the water can glitch at the start."
            : null;
    }

    /// <summary>The water-blocking boxes by 4 m tile, built again only when the pieces changed (it was built per fill
    /// and handed around in a field). Never changed after it is built: the Pool preview's worker reads it.</summary>
    Dictionary<Vector2I, List<WaterFill.BlockerBox>> Blockers
    {
        get
        {
            var key = (_objects.ShapeVersion, _objects.Objects.Count);
            if (_blockers == null || key != _blockersKey) { _blockers = WaterFill.BuildIndex(_objects.Objects); _blockersKey = key; }
            return _blockers;
        }
    }
    Dictionary<Vector2I, List<WaterFill.BlockerBox>> _blockers;
    (int, int) _blockersKey;

    /// <summary>The fill around a column: every column reachable from it whose ground lies below the water level
    /// (`_waterDepth` above the start's ground) and that no water-blocking piece stands in, as merged rectangles. Leaks
    /// when it reaches the map edge or more than maxCells columns. With `clip` (the swept box): the water surface is the
    /// box's level and the fill stays inside the box; its edge only limits the water (no leak), so a valley closed by a
    /// dam fills on the dam's side only.</summary>
    (List<WaterLayer.Body> Rects, int Cells, bool Leaks) ComputeFill(Vector2I start, int maxCells, int rays, WaterLayer.Body? clip = null, bool edgeLeaks = false)
    {
        if (clip is WaterLayer.Body box) start = FreeStart(start, box, rays);
        return ComputeFillInner(start, maxCells, rays, clip, edgeLeaks);
    }

    /// <summary>A box sweep starts at the column of its first dot. With the dot on (or just inside) a wall face that column is
    /// partly wall: it gets wet but does not spread, and the whole box came out as one column (Shattered Dam Wall, walls
    /// 5 cm off the water grid). So the fill starts from the nearest column in the box that no wall touches and whose ground
    /// is below the surface (within 10 columns; else the given one).</summary>
    Vector2I FreeStart(Vector2I start, WaterLayer.Body box, int rays)
    {
        bool Free(Vector2I c) => c.X >= box.X0 && c.X <= box.X1 && c.Y >= box.Y0 && c.Y <= box.Y1
            && _water.Ground(c.X, c.Y) < box.Level && WaterBlockedRays(c, box.Level, rays) == 0;
        if (Free(start)) return start;
        for (int r = 1; r <= 20; r++)
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && Free(start + new Vector2I(dx, dy))) return start + new Vector2I(dx, dy);
        return start;
    }

    (List<WaterLayer.Body> Rects, int Cells, bool Leaks) ComputeFillInner(Vector2I start, int maxCells, int rays, WaterLayer.Body? clip, bool edgeLeaks = false)
    {
        double level = clip?.Level ?? WaterStartGround(start) + _waterDepth;
        var r = WaterFill.Run(Blockers, _water.Ground, start, level, maxCells, rays, clip, edgeLeaks, wayOut: clip == null);
        _fillLeakEdge = r.LeakEdge; _fillWay = r.Out;
        _lastFillSeen = r.Leaks ? r.Seen : null;
        _lastFillWet = r.Leaks ? null : r.Wet;
        return (r.Rects, r.Cells, r.Leaks);
    }

    /// <summary>Where the last fill ran out of the build area (null: it did not, or it stopped at the size cap).</summary>
    Vector2I? _fillLeakEdge;
    /// <summary>The way out of the last fill that did not hold.</summary>
    WaterFill.Way _fillWay;
    HashSet<Vector2I> _lastFillSeen, _lastFillWet;

    // live preview of a click (the text alone did not explain the tool)
    Vector2I? _fillPreviewAt;
    bool _fillLeaks;
    int _fillCells;
    /// <summary>The Pool preview's last search (a blue circle in the middle of the basin before placing). It
    /// runs on a worker thread over a dirt snapshot, up to PoolCap (the dam's 3,776 m² basin: ~0.25 s, which froze aiming
    /// when it ran here; the preview stopped at 338 m² before), and is kept while the aim stays in the same basin at the
    /// same level, so aiming around costs nothing. A click inside it places from it at once.</summary>
    WaterFill.Result _poolPreview;
    System.Threading.Tasks.Task<WaterFill.Result> _previewJob;
    DirtAreas _previewDirt;
    System.Threading.CancellationTokenSource _previewCancel;
    System.Diagnostics.Stopwatch _previewStarted;
    int _previewWorld, _previewJobWorld;

    bool PreviewCovers(WaterFill.Result r, Vector2I v, double level) =>
        r != null && Math.Abs(r.Level - level) < 1 && (r.Leaks ? r.Seen?.Contains(v) == true : r.Wet?.Contains(v) == true);

    void ApplyPreview(WaterFill.Result r)
    {
        _poolPreview = r;
        _fillLeaks = r.Leaks; _fillCells = r.Cells;
    }

    void UpdateFillPreview()
    {
        if (_test.PreviewSync && _previewJob != null)
        {   // tests: a search the frames started is waited for and dropped, this one runs now
            try { _previewJob.Wait(); } catch (AggregateException) { }
            _previewJob = null; _previewDirt?.Free(); _previewDirt = null; _poolPreview = null;
        }
        if (_previewJob is { IsCompleted: true } job)
        {   // a search ended: shown unless the pieces or dirt changed meanwhile
            _previewJob = null; _previewDirt?.Free(); _previewDirt = null;
            if (OS.HasEnvironment("DSME_POOL_DEBUG") && job.IsCompletedSuccessfully)
                GD.Print($"[pool] preview search {_previewStarted.ElapsedMilliseconds} ms, {job.Result.Cells} cells, leaks {job.Result.Leaks}");
            if (job.IsCompletedSuccessfully && _previewJobWorld == _previewWorld) ApplyPreview(job.Result);
            else _poolPreview = null;
        }
        if (_tool != Tool.Water || !_waterPool || _waterStart.HasValue || ToolMenusOpen)
        { _fillPreviewAt = null; _poolPreview = null; _fillLeaks = false; return; }
        if (GroundCell(AimPoint()) is not Vector2I v || !WaterLayer.Inside(v)) { _fillPreviewAt = null; _poolPreview = null; return; }
        if (AimedWater(AimPoint()) is { Body.Pool: true })
        {   // aiming at a pool: a click selects it (its gauge), no new basin to show
            _fillPreviewAt = null;
            return;
        }
        double level = WaterStartGround(v) + _waterDepth;
        if (PreviewCovers(_poolPreview, v, level)) { if (_fillPreviewAt == null) ApplyPreview(_poolPreview); _fillPreviewAt = v; return; }
        _fillPreviewAt = null;   // another basin
        if (_previewJob != null) return;   // the aim of the frame it ends in is searched next
        var index = Blockers;
        if (_test.PreviewSync) { ApplyPreview(WaterFill.Run(index, _water.Ground, v, level, PoolCap, 1, null, true, wayOut: true)); _fillPreviewAt = v; return; }
        var d = _dirt.Snapshot(); _previewDirt = d;
        _previewJobWorld = _previewWorld;
        _previewStarted = System.Diagnostics.Stopwatch.StartNew();
        _previewCancel = new System.Threading.CancellationTokenSource();
        var cancel = _previewCancel.Token;
        var ground = WaterLayer.GroundOf(d);
        _previewJob = System.Threading.Tasks.Task.Run(() => WaterFill.Run(index, ground, v, level, PoolCap, 1, null, true, cancel, wayOut: true));
    }

    /// <summary>The ground a fill started at this column measures its depth from: the surface under the crosshair when it
    /// aims into this column (a floor piece), else the dirt.</summary>
    double WaterStartGround(Vector2I c)
    {
        double dirt = _water.Ground(c.X, c.Y);
        if (_aimOverride == null && GroundCell(AimPoint()) == c && SurfaceAt(AimPoint()) is Vector3 hit && hit.Z > dirt) return hit.Z;
        return dirt;
    }

    /// <summary>How many of the column's sample points (centre, then corners) lie in a water-blocking piece just under the
    /// water level: only a piece that reaches up through the surface (a wall) blocks; one whose top lies below it (a
    /// floor) is the ground the water stands on. The same answer as rays down from the surface hitting a piece at once,
    /// without the physics queries (the click preview took 100-150 ms per search with them).</summary>
    int WaterBlockedRays(Vector2I c, double level, int rays = 5) => WaterFill.BlockedRays(Blockers, c, level, rays);

    /// <summary>The water under the crosshair and how far away its surface is (uu): where the view ray crosses a body's
    /// surface over a wet column, unless ground or an object is in front of it. Water has no collider, so the ground ray
    /// passes through it; at a low angle that ray lands beyond the water's edge, which is why water could not be removed.
    /// Falls back to the water standing in the column the ground ray hits (the camera inside the water, looking down).</summary>
    (WaterLayer.Body Body, float Dist)? AimedWater(Vector2 screen) => AimMemo("water", screen, () => AimedWaterNow(screen));

    (WaterLayer.Body Body, float Dist)? AimedWaterNow(Vector2 screen)
    {
        var o = _camera.ProjectRayOrigin(screen); var r = _camera.ProjectRayNormal(screen);
        var from = new Vector3(o.X * 100, o.Z * 100, o.Y * 100); var dir = new Vector3(r.X, r.Z, r.Y);
        var solid = Ray(screen, uint.MaxValue);
        float solidDist = solid.Count > 0 ? solid["position"].AsVector3().DistanceTo(o) * 100 : float.MaxValue;
        double v = WaterLayer.CellUu;
        WaterLayer.Body? best = null; float bestT = float.MaxValue;
        if (dir.Z < -1e-4f)
            foreach (var b in _water.Bodies)
            {
                float t = ((float)b.Level - from.Z) / dir.Z;
                if (t <= 0 || t >= bestT || t > solidDist + 1) continue;
                var p = from + dir * t;
                int cx = (int)Math.Floor(p.X / v), cy = (int)Math.Floor(p.Y / v);
                if (cx < b.X0 || cx > b.X1 || cy < b.Y0 || cy > b.Y1 || b.Level <= _water.Ground(cx, cy)) continue;
                best = b; bestT = t;
            }
        if (best is WaterLayer.Body hit) return (hit, bestT);
        if (GroundCell(screen) is Vector2I gv && _water.BodiesAt(gv.X, gv.Y) is { Count: > 0 } under) return (under[0], solidDist);
        return null;
    }

    /// <summary>How far away the object under the crosshair is (uu), MaxValue when none.</summary>
    float ObjectDist(Vector2 screen) => AimMemo("objdist", screen, () =>
    {
        var hit = Ray(screen, ObjectLayer.PickLayer);
        return hit.Count > 0 ? hit["position"].AsVector3().DistanceTo(_camera.ProjectRayOrigin(screen)) * 100 : float.MaxValue;
    });

    /// <summary>Water in front of the aimed object (or no object aimed): the delete tool and Del take the water.</summary>
    bool WaterBeforeObject(Vector2 screen) => AimedWater(screen) is { } w && w.Dist < ObjectDist(screen);

    void RemoveWaterAt(Vector2 screen)
    {
        if (AimedWater(screen) is not { } aimed) { ShowStatus("Aim at water to remove it."); return; }
        var group = _water.GroupOf(aimed.Body);   // one fill is several rectangles: remove them together
        Remember();
        _water.Bodies.RemoveAll(group.Contains);
        _water.RebuildSoon();
        ObjectsChanged();
        ShowStatus("Water removed. Ctrl+Z brings it back.");
    }

    /// <summary>Water tool: a circle around the snapped point (the spike a sweep starts from:
    /// the nearest voxel corner with Snap, else the aimed column's centre) and a blue square at the height the water would
    /// reach there. While sweeping: the start and the far corner each get a circle.</summary>
    void DrawWaterAim()
    {
        if (_tool != Tool.Water || ToolMenusOpen || GroundCell(AimPoint()) is not Vector2I v) return;
        float vox = (float)WaterLayer.CellUu;   // a water cell (15 cm)
        var aimTop = AimedTop(AimPoint());
        Vector3 SnapPoint(Vector3 godot, Vector2I cell)
        {   // on the ground under the snap point, like the dots (aiming at a wall face, the hit is up the wall: the circle
            // floated there and looked one dot off)
            float wg = (float)Formats.GameUnits.CapturePixel;   // every water dot (15 cm) can be snapped to
            var p = _snap ? new Vector3(Mathf.Round(godot.X * 100 / wg) * wg, Mathf.Round(godot.Z * 100 / wg) * wg, godot.Y * 100)
                          : new Vector3((cell.X + 0.5f) * vox, (cell.Y + 0.5f) * vox, godot.Y * 100);
            return DotFoot(p.X, p.Y, p.Z, aimTop) is float z ? p with { Z = z } : p;
        }
        var cam = _camera.GlobalPosition;
        var white = new Color(1, 1, 1, 0.95f);
        var red = new Color(0.95f, 0.3f, 0.25f, 0.95f);   // the circle (product owner: red)
        var blue = new Color(0.35f, 0.75f, 1f, 0.95f);
        void Circle(Vector3 p, Color col)
        {
            p.Z += 2;
            if (Behind(p)) return;
            float wpp = WorldPerPixel(G(p));
            Vector3 prev = default;
            for (int i = 0; i <= 32; i++)
            {
                float t = i * Mathf.Tau / 32;
                var q = G(p + new Vector3(Mathf.Cos(t), Mathf.Sin(t), 0) * 12);
                if (i > 0) Line(prev, q, 2 * wpp, col, cam);
                prev = q;
            }
        }
        void Level(Vector3 p, double level)
        {   // the water's surface there: a 30 cm blue square
            var c = new Vector3(p.X, p.Y, (float)level);
            if (Behind(c)) return;
            float wpp = WorldPerPixel(G(c)), h = vox / 2;
            var k = new[] { new Vector3(-h, -h, 0), new Vector3(h, -h, 0), new Vector3(h, h, 0), new Vector3(-h, h, 0) };
            for (int i = 0; i < 4; i++) Line(G(c + k[i]), G(c + k[(i + 1) % 4]), 2 * wpp, blue, cam);
        }
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Cube(G(new Vector3(0, 0, -100000)), 0.001f, white);   // (an empty surface is an error: one tiny cube far below)
        if (_waterStart is Vector2I s0)
        {
            float wg = (float)Formats.GameUnits.CapturePixel;
            var sp = _waterStartCorner is Vector2I c0 ? new Vector3(c0.X * wg, c0.Y * wg, (float)_waterStartZ) : new Vector3((s0.X + 0.5f) * vox, (s0.Y + 0.5f) * vox, (float)_waterStartZ);
            Circle(sp, red);
            if (SweptWater(AimPoint()) is WaterLayer.Body box) Level(sp, box.Level);
            if (_waterEnd is Vector3 r) Circle(SnapPoint(r, WaterLayer.CellAt(r)), red);
        }
        else if (_waterPool && _poolPreview is { Leaks: false, Cells: > 0 } pv && _fillPreviewAt != null)
        {   // Pool, the basin found: a blue circle on the planned surface at the crosshair (not the basin's
            // middle: on the dam that was far off to the side)
            var m = new Vector3((v.X + 0.5f) * vox, (v.Y + 0.5f) * vox, (float)pv.Level + 2);
            if (!Behind(m))
            {
                var gm = G(m); float wpp = WorldPerPixel(gm), r = 22 * wpp;
                var ring = new Vector3[48];
                for (int i = 0; i < 48; i++) { float t = i * Mathf.Tau / 48; ring[i] = gm + new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)) * r; }
                for (int i = 0; i < 48; i++) Tri(gm, ring[i], ring[(i + 1) % 48], new Color(0.15f, 0.45f, 1f, 0.9f));
                RingStrip(ring, 6 * wpp, OutlineColor with { A = 0.8f }, cam);
                RingStrip(ring, 3 * wpp, Colors.White, cam);
                PoolTag(0, Uu(gm + Vector3.Up * r), $"Pool {pv.Cells * 0.0225:#,0} m²   ·   {_waterDepth / 100:0.00} m deep   ·   click fills", 0);
            }
        }
        else if (_waterPool && _poolPreview is { Leaks: true, Out: { } way } leak && _fillPreviewAt != null) DrawWayOut(way, leak.Level, leak.LeakEdge != null);
        else if (_waterPool) { }   // Pool, still looking: nothing
        else if (GroundPoint(AimPoint()) is Vector3 gp)
        {
            var p = SnapPoint(gp, v);
            Circle(p, red);
            Level(p, WaterStartGround(v) + _waterDepth);
        }
        _gizmoMesh.SurfaceEnd();
    }

    // ---------------------------------------------------------------- the sweep's state and depth
    double _waterDepth = 250;      // uu of water above the lowest ground in the swept rectangle
    Vector2I? _waterStart;
    double _waterStartZ;           // uu: height of the point where the sweep started
    const float WaterReachM = 5;   // sweep aimed at the sky: the box corner is 5 m in front of the camera

    /// <summary>Water sweep: where the box's far corner is: the aimed surface at any distance (big boxes reach far), else
    /// (aiming at the sky) the point 5 m in front of the camera along the cursor ray (Godot coordinates).</summary>
    Vector3 WaterReach(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        return Aim(screen, AimKind.Solid)?.Position ?? from + dir * WaterReachM;
    }

    Vector2I? _waterStartCorner;   // with Snap: the sweep runs from water dot to water dot (15 cm corners, WaterCornerOf)
    Vector3? _waterEnd;            // Godot: the last aimed ground corner (aiming at the sky keeps it)

    /// <summary>Water sweep, like the select box: the far corner is the aimed ground (any distance); aiming at the sky keeps
    /// the last one. The rectangle is flat; the wheel sets the depth over its lowest ground (no longer the corner's height).</summary>
    Vector3? WaterGroundCorner(Vector2 screen)
    {
        if (Aim(screen, AimKind.Solid) is AimHit h) _waterEnd = h.Position;
        return _waterEnd;
    }

    /// <summary>Debug (to check which dots a sweep used against the export): the two snapped water
    /// dots of the sweep just made, in metres, also appended to water-dots.log in the project folder with the columns and
    /// the level. Returns the short text for the status line.</summary>
    string LogWaterDots(WaterLayer.Body box)
    {
        double g = Formats.GameUnits.CapturePixel / 100, v = WaterLayer.CellUu / 100;
        string D(Vector2I c) => $"({c.X * g:0.00}, {c.Y * g:0.00})";
        Vector2I? end = _waterEnd is Vector3 e ? WaterCornerOf(e) : null;
        string text = _waterStartCorner is Vector2I c0
            ? $"dots {D(c0)} to {(end is Vector2I c1 ? D(c1) : "?")} m"
            : "no snap (Snap off): columns only";
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}  ->  cells x {box.X0}..{box.X1} ({box.X0 * v:0.00}..{(box.X1 + 1) * v:0.00} m), "
                    + $"y {box.Y0}..{box.Y1} ({box.Y0 * v:0.00}..{(box.Y1 + 1) * v:0.00} m), level {box.Level / 100:0.00} m";
        GD.Print("water-dots: " + line);
        if (!_project.IsTemporary)
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(_project.Folder, "water-dots.log"), line + System.Environment.NewLine); }
            catch (Exception err) { GD.PrintErr("water-dots.log: " + err.Message); }
        return text;
    }

    /// <summary>The swept rectangle's columns (inclusive) and the column the fill starts from (inside it).</summary>
    (Vector2I A, Vector2I B, Vector2I Start)? SweptWaterCells(Vector2 screen)
    {
        if (_waterStart is not Vector2I s0) return null;
        if (WaterGroundCorner(screen) is not Vector3 end) return (s0, s0, s0);
        if (_waterStartCorner is not Vector2I c0) return (s0, WaterLayer.CellAt(end), s0);
        var c1 = WaterCornerOf(end);
        var (a, b) = WaterCornerCells(c0, c1);
        return (a, b, new Vector2I(c1.X >= c0.X ? a.X : b.X, c1.Y >= c0.Y ? a.Y : b.Y));   // the column at the start dot
    }

    /// <summary>The box being swept: the flat rectangle, filled to the wheel's depth over the lowest ground in it.</summary>
    WaterLayer.Body? SweptWater(Vector2 screen)
    {
        if (SweptWaterCells(screen) is not var (a, b, s0)) return null;
        // started on a floor above the dirt (a raised basin): the depth counts from that floor, not from the dirt under it
        double top = _waterStartZ > _dirt.SurfaceUu(s0.X, s0.Y) + 5 ? _waterStartZ + _waterDepth : double.MinValue;
        return _water.MakeBody(a, b, _waterDepth, top);
    }

    /// <summary>One step of the water depth (10 cm up to 2 m, then 50 cm, from 10 m 1 m), up to the water ceiling.</summary>
    void WaterDepthStep(int dir)
    {
        double step = _waterDepth + (dir < 0 ? -1 : 0) < 200 ? 10 : _waterDepth + (dir < 0 ? -1 : 0) < 1000 ? 50 : 100;   // 10 cm up to 2 m, then 50 cm, from 10 m 1 m
        // at most up to the game's water ceiling: the surface stops at WaterCeilingZ over the
        // ground under the sweep's start (or the aim)
        double ground = _waterStart != null ? _waterStartZ
            : GroundCell(AimPoint()) is Vector2I av ? WaterStartGround(av) : Formats.GameUnits.DefaultSurfaceZ;
        double cap = Math.Max(10, Math.Floor((Formats.GameUnits.WaterCeilingZ - ground) / 10) * 10);
        _waterDepth = Math.Clamp(_waterDepth + dir * step, 10, cap);
        _fillPreviewAt = null; UpdateKeymap(); UpdatePaintStrip();
        if (_waterDepth >= cap && dir > 0) ShowStatus($"Water depth {_waterDepth / 100:0.0} m: the surface is at the water ceiling ({Formats.GameUnits.WaterCeilingZ / 100:0.##} m), the game sees no ground above it");
        else if (_waterStart != null) ShowStatus($"Water depth {_waterDepth / 100:0.0} m (wheel)");
    }
    /// <summary>Water mode: Pool (one point, filled to the walls around it) or Box (a dragged rectangle).</summary>
    bool _waterPool;
    /// <summary>The most cells a Pool may fill (about 9,000 m², 95 x 95 m); more counts as not enclosed. Was 100,000
    /// (2,250 m²): the dam's 3,776 m² basin (153 x 25 m) was refused. A fill takes about 1.4 ms per
    /// 1,000 cells (240 ms for the dam), so a click on open ground costs at most about 0.6 s.</summary>
    const int PoolCap = 400000;
    bool _waterStale;

    /// <summary>Left button with the water tool: Pool fills at the click; Box starts the sweep on press and fills it on
    /// release.</summary>
    bool WaterToolClick(InputEventMouseButton mb, Vector2 at)
    {
        var wv = GroundCell(at);
        if (mb.Pressed && _waterPool)
        {   // Pool: one click, no box
            if (PoolToolClick(at)) return true;
            if (wv is Vector2I p0 && WaterLayer.Inside(p0))
            {
                int before = _water.Bodies.Count;
                var pre = PreviewCovers(_poolPreview, p0, WaterStartGround(p0) + _waterDepth) && _previewJob == null ? _poolPreview : null;
                FillWater(p0, pre); _fillPreviewAt = null; _poolPreview = null; _water.RebuildSoon();
                if (_water.Bodies.Count > before) SelectPool(_water.Bodies[^1]);   // its level gizmo shows at once
            }
            else ShowStatus("Water only fits inside the red border (the 153.6 m build area).");
            return true;
        }
        if (mb.Pressed)
        {
            if (wv is Vector2I w0 && WaterLayer.Inside(w0))
            {
                _waterStart = w0;
                _waterEnd = null;
                _waterStartCorner = _snap && GroundPoint(at) is Vector3 wp ? WaterCornerOf(wp) : null;   // snap: on the nearest water dot
                var sh = Ray(at, uint.MaxValue);
                _waterStartZ = sh.Count > 0 ? sh["position"].AsVector3().Y * 100 : _water.Ground(w0.X, w0.Y);
            }
            else ShowStatus("Water only fits inside the red border (the 153.6 m build area).");
        }
        else if (_waterStart.HasValue)
        {
            // click or sweep: decided from the same box corner the preview shows (also when aiming at the sky)
            var cells = SweptWaterCells(at).Value;
            var d = (cells.B - cells.A).Abs();
            if (d.X <= 2 && d.Y <= 2) ShowStatus("Box: hold left and drag a rectangle.   ·   R: Pool fills from one point to the walls.");
            else
            {
                // the box: water from the start column, inside the box, up to its level; walls (a dam) stop it
                var box = SweptWater(at).Value;
                var (rects, filled, _) = ComputeFill(cells.Start, int.MaxValue, rays: 5, clip: box);
                if (filled == 0) ShowStatus("No water here: the start is above the box's water surface or inside a wall.");
                else
                {
                    Remember();
                    int grp = _water.NewGroup(); _water.Bodies.AddRange(rects.Select(r => r with { Group = grp }));
                    string dots = LogWaterDots(box);
                    if (_waterStartZ > Formats.GameUnits.WaterCeilingZ) dots += $"   ·   WARNING: this floor is above {Formats.GameUnits.WaterCeilingZ / 100:0} m: DrainSim's water does not see it, the water falls through";
                    ShowStatus($"Filled {filled * 0.0225:0.0} m² inside the box; walls and higher ground stop the water.   ·   {dots}" + (WaterVolumeWarning() is string w ? "   ·   " + w : ""));
                }
                _lastFillSeen = null; _lastFillWet = null; _fillPreviewAt = null;   // the preview cache must not reuse the box's search
            }
            _waterStart = null;
            _water.ShowPreview(null);
            _water.RebuildSoon();
            ObjectsChanged();
        }
        return true;
    }
}
