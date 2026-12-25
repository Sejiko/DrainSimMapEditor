using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Dragging the gizmo's handles: move, turn and size, with their snapping.</summary>
public partial class EditorScreen
{
    /// <summary>While an arrow drags, the gizmo travels with the object along the axis (and stays at the new place after);
    /// it starts where the object was clicked. Always on since round 2 (finding 7); false only in tests.</summary>
    public static bool GizmoFollows;
    /// <summary>Settings > Experimental, "Camera follows the gizmo" (with GizmoFollows): the view turns with the drag so the crosshair (the captured mouse)
    /// stays on the grabbed point of the handle.</summary>
    public static bool GizmoViewFollows;
    Vector3? _grabPoint;   // Unreal: the point of the handle under the crosshair when the drag started

    /// <summary>Left press on a handle: start dragging it. True when a handle was hit.</summary>
    bool StartGizmoDrag()
    {
        if (!(GizmoTool || GaugePiece != null) || _hotHandle < 0 || GizmoPrimary is not PlacedObject o) return false;
        if (GaugePiece is TerrainProxy gauge) return IsPool(gauge) ? StartPoolDrag(gauge) : StartPieceDrag(gauge);
        // the gizmo's middle belongs to the object (after a click the gizmo sits under the crosshair, and a short arrow
        // pointing at the player took the next press there)
        if (_tool != Tool.Rotate && !Behind(GizmoCentre()) && Screen(GizmoCentre()).DistanceTo(AimPoint()) < 24) return false;
        var h = _handles[_hotHandle];
        Remember();
        _dragHandle = _hotHandle;
        _dragAcc = Vector2.Zero;
        _gizmoStart = _objects.Selected.ToDictionary(x => x, x => (x.Position, x.Size, x.Yaw, x.Pitch, x.Roll));
        var c = GizmoCentre();
        var axes = GizmoAxes(o);
        if (_tool == Tool.Rotate)
        {   // pixels per degree along the ring at the grabbed point (closest ring point to the aim)
            var aim = AimPoint();
            int bestI = 0; float bestD = float.MaxValue;
            for (int i = 0; i < h.Screen.Length; i++) { float d = aim.DistanceTo(h.Screen[i]); if (d < bestD) { bestD = d; bestI = i; } }
            var (u, v) = Perp(axes[h.Axis]);
            float len = 95 * WorldPerPixel(G(c)) * 100;
            float t = bestI * Mathf.Tau / 48, r = len * RingR;
            var p = c + axes[h.Axis].Normalized() * len * RingAt + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * r;
            var test = o.Clone();
            Turn(test, h.Axis, 1);
            var (ax0, ay0, az0) = o.UnrealAxes();
            var (ax1, ay1, az1) = test.UnrealAxes();
            var rel = p - c;   // the rings turn the object about the gizmo centre (its visual centre)
            var p1 = c + ax1 * rel.Dot(ax0) + ay1 * rel.Dot(ay0) + az1 * rel.Dot(az0);
            _dragDir = Screen(p1) - Screen(p);   // pixels for +1 degree
        }
        else if (h.Axis == 3) _dragDir = (Screen(c + AllSidesDir(axes, c) * 100) - Screen(c)).Normalized();   // outward along the white arm grows
        else
        {
            _dragAxis = axes[h.Axis].Normalized();
            _dragDir = (Screen(c + _dragAxis * 100) - Screen(c)) / 100;   // pixels per uu along the axis
        }
        _stretchDrag = _tool == Tool.Scale && h.Axis < 3 && Keys.Held(Act.OneSide);
        _grabPoint = null;
        if (_tool == Tool.Move && h.Axis < 3)
        {   // the point on the dragged axis nearest the aim ray: what the crosshair is on
            var from = _camera.ProjectRayOrigin(AimPoint()) * 100; var rd = _camera.ProjectRayNormal(AimPoint());
            var ro = new Vector3(from.X, from.Z, from.Y); var rdir = new Vector3(rd.X, rd.Z, rd.Y);
            var ad = axes[h.Axis].Normalized(); var w = c - ro;
            float b = ad.Dot(rdir), den = 1 - b * b;
            float ta = den < 1e-6f ? 0 : (b * w.Dot(rdir) - w.Dot(ad)) / den;
            _grabPoint = c + ad * ta;
        }
        _camera.InputEnabled = false;
        return true;
    }

    /// <summary>Scale with Ctrl held (was Shift): the handles stretch (the opposite side stays where it is) instead of growing both sides.</summary>
    bool Stretching => _dragHandle >= 0 && _tool == Tool.Scale ? _stretchDrag : Keys.Held(Act.OneSide);
    bool _stretchDrag;

    /// <summary>Turn like `Turn`, about the object's visual centre (Position + TurnedOffset) instead of its pivot: the
    /// Rotate rings and wheel turn it where the gizmo is drawn; a base-pivot object no longer swings around its foot.</summary>
    static void TurnAboutCentre(PlacedObject o, int axis, float deg)
    {
        var centre = o.Position + o.TurnedOffset();
        Turn(o, axis, deg);
        o.Position = centre - o.TurnedOffset();
    }

    /// <summary>Turn around a fixed world direction: 0 = straight up (the turn), 1 = world Y, 2 = world X. The Rotate
    /// gizmo's arms stay put (they did turn with the object), so its rings and the wheel turn around those directions:
    /// the object's three axes are turned and its angles read back from them.</summary>
    static void Turn(PlacedObject o, int axis, float deg)
    {
        if (axis == 0) { o.Yaw = Wrap(o.Yaw + deg); return; }
        var w = axis == 1 ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
        float a = Mathf.DegToRad(deg), c = Mathf.Cos(a), s = Mathf.Sin(a);
        Vector3 R(Vector3 v) => v * c + w.Cross(v) * s + w * w.Dot(v) * (1 - c);
        var (ax, ay, az) = o.UnrealAxes();
        SetAngles(o, R(ax), R(ay), R(az));
    }

    /// <summary>
    /// The turn (degrees, around the fixed direction `axis`) to apply to `o` with Snap: the turned angle lands on a
    /// multiple of the step (15°). Wheel (`wheelDir` ±1): the next multiple in that direction (3° -> 15° -> 30°, back 3° -> 0°);
    /// drag (`wheelDir` 0): start + `amount` rounded. Pitch / roll of a tilted object whose other angles are not on 90°
    /// steps (compound angles) keep relative steps. Snap off: 1° (wheel) or the exact amount.
    /// </summary>
    float SnapTurn(PlacedObject o, int axis, float amount, int wheelDir)
    {
        if (!_snap) return wheelDir != 0 ? wheelDir * AngleStep : amount;
        var probe = o.Clone();
        Turn(probe, axis, 1);
        float[] a0 = { o.Yaw, o.Pitch, o.Roll }, a1 = { probe.Yaw, probe.Pitch, probe.Roll };
        int k = 0; float slope = 0;
        for (int i = 0; i < 3; i++) { float d = Mathf.Wrap(a1[i] - a0[i], -180, 180); if (Mathf.Abs(d) > Mathf.Abs(slope)) { slope = d; k = i; } }
        bool square = true;
        for (int i = 0; i < 3; i++) if (i != k && Mathf.Abs(Mathf.Wrap(a0[i], -45, 45)) > 0.01f) square = false;
        if (axis != 0 && !square || Mathf.Abs(Mathf.Abs(slope) - 1) > 0.05f)
            return wheelDir != 0 ? wheelDir * AngleStep : Mathf.Snapped(amount, AngleStep);   // compound angle: relative steps
        float u0 = a0[k] / slope;   // the turned angle, counted in the turn's direction
        float u1 = wheelDir > 0 ? Mathf.Floor(u0 / AngleStep + 1e-3f) * AngleStep + AngleStep : wheelDir < 0 ? Mathf.Ceil(u0 / AngleStep - 1e-3f) * AngleStep - AngleStep : Mathf.Snapped(u0 + amount, AngleStep);
        return u1 - u0;
    }

    /// <summary>Yaw / pitch / roll (degrees) from an object's three axes (the inverse of `PlacedObject.UnrealAxes`).</summary>
    static void SetAngles(PlacedObject o, Vector3 ax, Vector3 ay, Vector3 az)
    {
        float pitch = Mathf.Asin(Mathf.Clamp(ax.Z, -1, 1));
        float cp = Mathf.Cos(pitch);
        float yaw, roll;
        if (cp > 1e-4f) { yaw = Mathf.Atan2(ax.Y, ax.X); roll = Mathf.Atan2(-ay.Z, az.Z); }
        else { roll = 0; yaw = Mathf.Atan2(-ay.X, ay.Y); }   // straight up or down: the turn goes into the yaw
        o.Pitch = Wrap(Mathf.RadToDeg(pitch)); o.Yaw = Wrap(Mathf.RadToDeg(yaw)); o.Roll = Wrap(Mathf.RadToDeg(roll));
    }

    float _lastTurn;

    void FeedGizmoDrag(Vector2 relative)
    {
        if (_poolDrag) { FeedPoolDrag(relative); return; }
        if (_gaugeDrag) { FeedPieceDrag(relative); return; }
        _dragAcc += relative;
        var h = _handles.Count > _dragHandle ? _handles[_dragHandle] : default;
        float dl = _dragDir.LengthSquared();
        if (dl < 1e-6f) return;
        float amount = _dragAcc.Dot(_dragDir) / dl;   // uu (move / scale) or degrees (rotate)
        if (_gizmoStart.Count > 1)
        {   // round 3, 8: several move, turn and scale as one piece
            _objects.ResizeLive = _tool == Tool.Scale;
            if (_tool == Tool.Move) MoveGroup(_gizmoStart, amount);
            else if (_tool == Tool.Rotate) TurnGroup(_gizmoStart, h.Axis, amount, 0);
            else ScaleGroup(_gizmoStart, h.Axis, h.Axis == 3 ? Mathf.Exp(_dragAcc.Dot(_dragDir) / 250f)
                : 1 + (_stretchDrag || h.Axis == 2 ? 1 : 2) * amount / Mathf.Max(GroupExtent(_gizmoStart, _dragAxis), 1), _stretchDrag);
        }
        else foreach (var (o, s) in _gizmoStart)
        {
            switch (_tool)
            {
                case Tool.Move:
                    float m = _snap ? Mathf.Snapped(amount, WaterGrid) : amount;
                    o.Position = s.Pos + _dragAxis * m;
                    if (_snap && !AlignToWaterGrid(o, size: false))
                    {   // Snap: along a world-aligned arrow the object lands on the water grid itself (not steps from wherever
                        // it started); PO: every snap uses the water grid (was 0.5 m for props)
                        var q = o.Position;
                        if (Mathf.Abs(_dragAxis.X) > 0.99f) q.X = Mathf.Snapped(q.X, WaterGrid);
                        if (Mathf.Abs(_dragAxis.Y) > 0.99f) q.Y = Mathf.Snapped(q.Y, WaterGrid);
                        if (Mathf.Abs(_dragAxis.Z) > 0.99f) q.Z = Mathf.Snapped(q.Z, WaterGrid);
                        o.Position = q;
                    }
                    if (_snap && Mathf.Abs(_dragAxis.Z) > 0.99f) SnapHeight(o, 0);   // up / down: top or bottom onto a neighbour's
                    break;
                case Tool.Rotate:
                    o.Yaw = s.Yaw; o.Pitch = s.Pitch; o.Roll = s.Roll; o.Position = s.Pos;
                    _lastTurn = SnapTurn(o, h.Axis, amount, 0);
                    TurnAboutCentre(o, h.Axis, _lastTurn);
                    break;
                case Tool.Scale when o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game or PrefabKind.Goal || o is TerrainProxy:
                    if (h.Axis == 3)
                    {
                        float f = Mathf.Exp(_dragAcc.Dot(_dragDir) / 250f);
                        o.Size = s.Size; o.Position = s.Pos;
                        if (o is TerrainProxy) o.Size = (s.Size * f).Clamp(new Vector3(5, 5, 5), new Vector3(20000, 20000, 20000));
                        else ResizeOnFoot(o, ScaledAll(o, s.Size, f));
                    }
                    else if (_stretchDrag || h.Axis == 2 && o is TerrainProxy)   // dirt and water: only the top moves (round 3, 24)
                    {   // stretch: the dragged side follows, the opposite side stays; with Snap the size lands on the grid while
                        // dragging (the 15 cm water grid), as the release did before
                        var sz = s.Size;
                        float v = Mathf.Clamp(sz[h.Axis] + amount, 5, 20000);
                        if (_snap && o is TerrainProxy) v = Mathf.Max(10, s.Size[h.Axis] + Mathf.Snapped(amount, 10));
                        else if (_snap) v = Mathf.Max(WaterGrid, Mathf.Snapped(v, WaterGrid));
                        sz[h.Axis] = v;
                        o.Size = sz;
                        o.Position = s.Pos + _dragAxis * ((v - s.Size[h.Axis]) / 2);
                        if (_snap && h.Axis == 2 && Mathf.Abs(_dragAxis.Z) > 0.99f) SnapHeight(o, _dragAxis.Z > 0 ? 1 : -1);   // the dragged face
                    }
                    else
                    {
                        ScaleBothSides(o, s.Pos, s.Size, h.Axis, 2 * amount);   // the handle sits at the centre
                        if (_snap && h.Axis == 2) SnapHeight(o, 2);
                    }
                    break;
            }
            _objects.ResizeLive = _tool == Tool.Scale;   // stretched while dragging, built once at the end
            _objects.Refresh(o);
        }
        if (GizmoFollows && GizmoViewFollows && _grabPoint is Vector3 g0 && GizmoPrimary is PlacedObject vp && _gizmoStart.TryGetValue(vp, out var vs))
            _camera.LookTowards(G(g0 + (vp.Position - vs.Pos)));   // 6.1: the crosshair stays on the grabbed point
        _crosshair.Hint = _tool switch
        {
            Tool.Move => $"{amount / 100:+0.00;-0.00} m",
            Tool.Rotate => GizmoPrimary is PlacedObject r ? $"{_lastTurn:+0;-0}°   (yaw {r.Yaw:0}°, pitch {r.Pitch:0}°, roll {r.Roll:0}°)" : $"{_lastTurn:+0;-0}°",
            _ when _gizmoStart.Count > 1 => $"{_gizmoStart.Count} pieces, {_groupFactor * 100:0} %",
            _ when GizmoPrimary is TerrainProxy { Kind: TerrainProxy.Kinds.Area } dt => $"{dt.Size.X / 100:0.0} x {dt.Size.Y / 100:0.0} m, {(dt.StartRaise + dt.Position.Z + dt.Size.Z / 2 - dt.Start.Pos.Z - dt.Start.Size.Z / 2) / 100:0.00} m high",
            _ => GizmoPrimary is PlacedObject p ? $"W {p.Size.X / 100:0.00} x D {p.Size.Y / 100:0.00} x H {p.Size.Z / 100:0.00} m{(_snap && OnWaterGridShape(p) ? "   (water grid: 15 cm steps)" : "")}" : "",
        };
    }

    /// <summary>Height magnet (Snap on), "I don't get this properly aligned vertically": the 15 cm steps
    /// count from where the piece started (Move) or keep its middle (Scale), so a top could never meet a neighbour's top
    /// that lies 7.5 cm off those steps. Within 12 cm (more than half a step, so it always catches) the moving face lands
    /// exactly on the top or bottom of an upright box piece nearby. mode 0: move the piece (top or bottom, whichever is
    /// nearer); 1 / -1: only the top / bottom (the other face stays); 2: top or bottom, the size changes on both sides.</summary>
    void SnapHeight(PlacedObject o, int mode)
    {
        static bool Upright(PlacedObject p) => Mathf.Abs(p.Pitch) < 0.01f && Mathf.Abs(p.Roll) < 0.01f;
        if (!IsPiece(o) || !Upright(o)) return;
        const float Reach = 12;
        var c = o.Position + o.TurnedOffset();
        float half = o.Size.Z / 2, bottom = c.Z - half, top = c.Z + half;
        float rO = new Vector2(o.Size.X, o.Size.Y).Length() / 2;
        float best = Reach + 1, delta = 0; int face = 0;
        foreach (var t in _objects.Objects)
        {
            if (t == o || _gizmoStart?.ContainsKey(t) == true || t.Hidden || !IsPiece(t) || !Upright(t)) continue;
            var tc = t.Position + t.TurnedOffset();
            float rT = new Vector2(t.Size.X, t.Size.Y).Length() / 2;
            if (new Vector2(tc.X - c.X, tc.Y - c.Y).Length() > rO + rT + 200) continue;   // near: within 2 m beside it
            foreach (float hgt in new[] { tc.Z - t.Size.Z / 2, tc.Z + t.Size.Z / 2 })
            {
                if (mode != -1 && Mathf.Abs(hgt - top) < best) { best = Mathf.Abs(hgt - top); delta = hgt - top; face = 1; }
                if (mode != 1 && Mathf.Abs(hgt - bottom) < best) { best = Mathf.Abs(hgt - bottom); delta = hgt - bottom; face = -1; }
            }
        }
        if (best > Reach || Mathf.Abs(delta) < 1e-3f) return;
        if (mode == 0) { o.Position += new Vector3(0, 0, delta); return; }
        var sz = o.Size;
        if (mode == 2)
        {   // both sides: the size grows by twice the gap, the middle stays
            sz.Z = Mathf.Max(5, sz.Z + 2 * face * delta);
            o.Size = sz;
            return;
        }
        sz.Z = Mathf.Max(5, sz.Z + face * delta);   // one face moves, the other stays
        o.Position += new Vector3(0, 0, delta / 2);
        o.Size = sz;
    }

    /// <summary>Scale handle without Ctrl: the size changes by `d` along `axis`, half on each side, from the drag's start
    /// (`pos0`, `size0`). With Snap a water-grid piece changes in 30 cm steps (15 cm, one water pixel, on each side) so both
    /// edges stay on the grid; 15 cm steps put the centre half a pixel off and the grid alignment then pinned one edge,
    /// so the piece only grew to one side.</summary>
    void ScaleBothSides(PlacedObject o, Vector3 pos0, Vector3 size0, int axis, float d)
    {
        o.Position = pos0;
        var sz = size0;
        bool grid = _snap && axis < 2 && OnWaterGridShape(o);
        if (grid) d = Mathf.Snapped(d, 2 * WaterGrid);
        float v = Mathf.Clamp(sz[axis] + d, 5, 20000);
        if (_snap) v = Mathf.Max(WaterGrid, grid ? v : Mathf.Snapped(v, WaterGrid));
        sz[axis] = v;
        o.Size = sz;
        if (axis < 2) AlignToWaterGrid(o, size: true);   // width / length in whole water-grid steps, edges on the grid
    }

    void EndGizmoDrag()
    {
        if (_poolDrag) { Saw("tab"); EndPoolDrag(); return; }
        if (_stretchDrag) Saw("stretch");
        if (_gaugeDrag) { Saw("tab"); _gaugeDrag = false; SyncTerrainProxies(); foreach (var gp0 in _objects.Selected.OfType<TerrainProxy>()) FitProxy(gp0); }
        if (_stretchDrag && _snap && _gizmoStart is { Count: 1 } && _handles.Count > _dragHandle && _dragHandle >= 0 && _handles[_dragHandle].Axis < 2)
        {   // width / length on the water grid (the height may sit on a neighbour's top: SnapHeight)
            int axis = _handles[_dragHandle].Axis;
            foreach (var (o, s) in _gizmoStart)
            {
                float step = WaterGrid;
                float v = Mathf.Max(step, Mathf.Snapped(o.Size[axis], step));
                var sz = o.Size; sz[axis] = v; o.Size = sz;
                o.Position = s.Pos + _dragAxis * ((v - s.Size[axis]) / 2);
                _objects.UpdateTransform(o);
            }
        }
        if (GizmoFollows && _gizmoAnchor is Vector3 ga && GizmoPrimary is PlacedObject gp && _gizmoStart != null && _gizmoStart.TryGetValue(gp, out var gs))
            _gizmoAnchor = ga + (gp.Position - gs.Pos);   // 6.1: the gizmo stays where it travelled to
        _stretchDrag = false;
        _dragHandle = -1;
        _gizmoStart = null;
        _camera.InputEnabled = !ToolMenusOpen;
        _objects.ResizeLive = false;
        _objects.Rebuild();
        ObjectsChanged();
    }
}
