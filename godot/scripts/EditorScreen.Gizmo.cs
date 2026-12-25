using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Direct handles:
/// - Gizmo for Move (X/Y/Z arrows), Rotate (yaw / pitch / roll rings) and Scale (X/Y/Z handles with cubes, a white centre
///   cube for all sides) at the selection, a constant size on screen. Aim at a handle, hold left and drag.
/// - The wheel turns about yaw (Rotate) and scales all sides (Scale); hold X / Y / Z for one axis. Move arrows follow the
///   object's own axes.
/// - Paint tool: the wheel picks a material, left click paints the aimed building piece (or the selection), middle click
///   copies an object's material.
/// - Edge snapping of building pieces (ramp to ramp, ramp to a platform edge, wall to wall, floor to floor) and zoop
///   (hold left while placing a building piece and pull: a row of up to 20 pieces end to end).
/// </summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- axis toggle
    int _scaleAxis;    // 0 all, 1 X, 2 Y, 3 Z
    int _rotateAxis;   // 0 yaw, 1 pitch, 2 roll
    bool _moveWorldAxes;   // Move arrows along world X/Y/Z instead of the object's own axes
    static readonly string[] ScaleAxisNames = { "all sides", "Width (X)", "Depth (Y)", "Height (Z)" };
    static readonly string[] RotateAxisNames = { "yaw (turn)", "pitch (tilt)", "roll" };

    // ---------------------------------------------------------------- gizmo
    MeshInstance3D _gizmo;
    ImmediateMesh _gizmoMesh, _gaugeMesh, _tabMesh;
    bool _gaugeOpen;      // _gaugeMesh has an open surface (an empty one is an error)
    bool _tabSolid;       // Tri draws the gauge's tab: into its own mesh, over everything
    bool _inGauge;        // Tri draws a gauge: solid in front, faint through what hides it
    record struct Handle(int Axis, Vector2[] Screen, bool Ring);
    readonly List<Handle> _handles = new();
    int _hotHandle = -1;
    // drag state
    int _dragHandle = -1;
    Vector2 _dragAcc;
    Vector2 _dragDir;          // screen direction per unit (move / scale: per uu; rotate: per degree)
    Vector3 _dragAxis;         // Unreal direction (move)
    Dictionary<PlacedObject, (Vector3 Pos, Vector3 Size, float Yaw, float Pitch, float Roll)> _gizmoStart;

    static readonly Color[] AxisColors = { new(0.95f, 0.30f, 0.30f), new(0.40f, 0.85f, 0.35f), new(0.35f, 0.55f, 1f), new(0.95f, 0.95f, 0.95f) };
    static readonly Color HotColor = new(1f, 0.85f, 0.25f);
    /// <summary>Rotate: each turning axis is drawn as a line like the Move arrows, with a small ring at its end (around that
    /// axis); the ring is what you grab. RingAt = where the ring sits on the line, RingR = its radius (parts of the length).
    /// (Three big rings around the middle crossed each other, and blue and green were hard to grab.)</summary>
    const float RingAt = 1.45f, RingR = 0.38f;

    bool GizmoTool => _tool is Tool.Move or Tool.Rotate or Tool.Scale;
    bool GizmoDragging => _dragHandle >= 0;

    void BuildGizmo()
    {
        _gizmoMesh = new ImmediateMesh();
        _gizmo = new MeshInstance3D
        {
            Name = "Gizmo", Mesh = _gizmoMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 100,
                DisableFog = true, DisableReceiveShadows = true, VertexColorIsSrgb = true,
            },
        };
        AddChild(_gizmo);
        // the gauges' solid copy: hidden behind walls and dirt (the gizmo's own copy shows faintly through them)
        _gaugeMesh = new ImmediateMesh();
        var gm = (StandardMaterial3D)((StandardMaterial3D)_gizmo.MaterialOverride).Duplicate();
        gm.NoDepthTest = false; gm.RenderPriority = 101;
        AddChild(new MeshInstance3D { Name = "Gauge", Mesh = _gaugeMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer, MaterialOverride = gm });
        // the tab: always over the ruler (two surfaces of one mesh are drawn in any order, and the white bar ran over the tab)
        _tabMesh = new ImmediateMesh();
        var tm = (StandardMaterial3D)gm.Duplicate(); tm.NoDepthTest = true; tm.RenderPriority = 102;
        AddChild(new MeshInstance3D { Name = "GaugeTab", Mesh = _tabMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer, MaterialOverride = tm });
    }

    static Vector3 G(Vector3 unreal) => new(unreal.X / 100, unreal.Z / 100, unreal.Y / 100);       // point, uu -> Godot m
    static Vector3 GDir(Vector3 unreal) => new(unreal.X, unreal.Z, unreal.Y);                      // direction

    /// <summary>Godot metres per screen pixel at a point.</summary>
    float WorldPerPixel(Vector3 godot)
    {
        float d = Mathf.Max(0.5f, (godot - _camera.GlobalPosition).Dot(-_camera.GlobalBasis.Z));
        return 2 * d * Mathf.Tan(Mathf.DegToRad(_camera.Fov) / 2) / GetViewport().GetVisibleRect().Size.Y;
    }

    Vector2 Screen(Vector3 unreal) => _camera.UnprojectPosition(G(unreal));
    bool Behind(Vector3 unreal) => _camera.IsPositionBehind(G(unreal));

    PlacedObject GizmoPrimary => _objects.Selected.Count > 0 ? _objects.Selected.First() : null;

    /// <summary>Where the gizmo sits: Rotate always in the middle (it turns around it); else where the object was clicked (it stays there, also while dragging and after, until the
    /// object is clicked again); else the middle of the objects' boxes.</summary>
    Vector3 GizmoCentre()
    {
        var sel = _objects.Selected;
        if (_tool != Tool.Rotate && _gizmoAnchor is Vector3 a && _anchorFor != null && sel.Count == _anchorFor.Count && sel.All(_anchorFor.Contains))
        {
            // a hold-and-drag move: the gizmo goes with the object (PO: it stayed at the old place)
            if (_moving && _movePrimary != null && _moveStart != null && _moveStart.TryGetValue(_movePrimary, out var ms)) return a + (_movePrimary.Position - ms);
            return GizmoFollows && _gizmoStart != null && GizmoPrimary is PlacedObject p && _gizmoStart.TryGetValue(p, out var st) ? a + (p.Position - st.Pos) : a;
        }
        var sum = Vector3.Zero;
        foreach (var o in sel) sum += o.Position + o.TurnedOffset();
        return sum / sel.Count;
    }

    Vector3? _gizmoAnchor;
    HashSet<PlacedObject> _anchorFor;

    /// <summary>The gizmo moves to where the crosshair hits the clicked object (called on a click that selects or keeps it).</summary>
    void AnchorGizmo(Vector2 screen)
    {
        if (SurfaceAt(screen) is Vector3 hit && _objects.Selected.Count > 0)
        { _gizmoAnchor = hit; _anchorFor = new(_objects.Selected); }
        else { _gizmoAnchor = null; _anchorFor = null; }
        _viewFresh = true;   // the arrows face the player as seen from here
    }

    /// <summary>Axis directions (Unreal) for the current tool: the object's own axes for Move (world X/Y/Z when switched)
    /// and Scale, the ring axes (world Z for yaw, own Y for pitch, own X for roll) for Rotate.</summary>
    Vector3[] GizmoAxes(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        return _tool switch
        {
            Tool.Move when _moveWorldAxes => ViewFrame(new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) }),
            Tool.Scale => ViewFrame(new[] { ax, ay, az }),   // the object's own axes (they size its own sides), ends towards you
            Tool.Move => MoveFrame(o.Yaw),
            // yaw, pitch, roll: straight (from the turn only, not the tilt) and steady while a ring is dragged
            _ => RotateFrame(new[] { new Vector3(0, 0, 1), new Vector3(0, 1, 0), new Vector3(1, 0, 0) }),   // fixed: up, world Y, world X
        };
    }

    /// <summary>One arrow per axis, in the same relation from every side (product owner's screenshots): red on the end that
    /// points right on screen, green on the end that points towards the player (against the looking direction), blue up.
    /// It depends on where you look, not where you stand: walking sideways past the object flips nothing, and from
    /// behind it you still look into the inner corner of the three.</summary>
    readonly float[] _viewSign = { 1, 1 };   // ViewFrame: which end of each flat axis is shown
    bool _viewFresh = true;                   // choose the ends again (a click on the object)
    (Tool, string) _viewKey;

    Vector3[] ViewFrame(Vector3[] axes)
    {
        var b = _camera.GlobalTransform.Basis;
        var right = new Vector3(b.X.X, b.X.Z, b.X.Y);
        var back = new Vector3(b.Z.X, b.Z.Z, b.Z.Y);   // Godot's camera looks along -Z: +Z points back at the player
        // flat arrows point towards the player, never away (product owner's screenshots); one lying across the view
        // points right. Small margins keep them from flickering; nothing turns round while dragged.
        var res = new Vector3[3];
        // chosen on a click (or a new selection / tool) only, then kept: turning the view or walking around does not flip
        // an arrow against the mouse
        var key = (_tool, string.Join(",", _objects.Selected.Select(o => o.GetHashCode())));
        if (key != _viewKey) { _viewKey = key; _viewFresh = true; }
        for (int i = 0; i < 2; i++)
        {
            if (_viewFresh)
            {
                float db = axes[i].Dot(back), dr = axes[i].Dot(right);
                _viewSign[i] = Mathf.Abs(db) < 0.2f ? (dr >= 0 ? 1 : -1) : (db >= 0 ? 1 : -1);
            }
            res[i] = axes[i] * _viewSign[i];
        }
        _viewFresh = false;
        res[2] = axes[2].Z >= 0 ? axes[2] : -axes[2];
        return res;
    }

    /// <summary>Move's arrows from the turn only (a tilted object's own axes tilted them): red level along the length,
    /// green level across, blue straight up; then the view rule picks their ends.</summary>
    Vector3[] MoveFrame(float yawDeg)
    {
        var f = YawFrame(yawDeg);   // up, turned Y, turned X
        return ViewFrame(new[] { f[2], f[1], f[0] });
    }

    /// <summary>Rotate's arms are yaw (blue, up), pitch (green, Y), roll (red, X): the same view rule, in that order.</summary>
    Vector3[] RotateFrame(Vector3[] yawPitchRoll)
    {
        var f = ViewFrame(new[] { yawPitchRoll[2], yawPitchRoll[1], yawPitchRoll[0] });
        return new[] { f[2], f[1], f[0] };
    }

    Vector3 _allSides;
    /// <summary>Scale's "all sides" arm: the diagonal that is furthest from the red, green and blue arms on the screen (the one
    /// between them lay on the red arm from some views). While dragging it stays.</summary>
    Vector3 AllSidesDir(Vector3[] axes, Vector3 c)
    {
        if (GizmoDragging && _allSides != Vector3.Zero) return _allSides;
        float len = 95 * WorldPerPixel(G(c)) * 100; var o = Screen(c);
        var arms = axes.Select(a => (Screen(c + a.Normalized() * len) - o).Normalized()).ToArray();
        var best = (axes[0] + axes[1] + axes[2]).Normalized(); float bestScore = -1;
        for (int k = 0; k < 8; k++)
        {
            var d = (axes[0] * ((k & 1) == 0 ? 1 : -1) + axes[1] * ((k & 2) == 0 ? 1 : -1) + axes[2] * ((k & 4) == 0 ? 1 : -1)).Normalized();
            var s = Screen(c + d * len) - o;
            float score = arms.Min(a => Mathf.Abs(a.AngleTo(s))) * Mathf.Min(1, s.Length() / 60) + (k == 0 ? 0.25f : 0) - ((k & 4) != 0 ? 0.15f : 0);   // long enough to grab; the old place and upwards first
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return _allSides = best;
    }

    /// <summary>Rotate axes from the turn only: up (yaw), the turned Y (pitch), the turned X (roll), all level or upright.</summary>
    static Vector3[] YawFrame(float yawDeg)
    {
        float y = Mathf.DegToRad(yawDeg);
        return new[] { new Vector3(0, 0, 1), new Vector3(-Mathf.Sin(y), Mathf.Cos(y), 0), new Vector3(Mathf.Cos(y), Mathf.Sin(y), 0) };
    }

    void UpdateGizmo()
    {
        _gizmoMesh.ClearSurfaces(); _gaugeMesh.ClearSurfaces(); _tabMesh.ClearSurfaces();
        _handles.Clear();
        HidePoolTags();
        if (_snapEdge is var (ea, eb) && (_tool == Tool.Place || _moving) && !Behind(ea))
        {   // the edge the held piece snapped to
            float w = 6 * WorldPerPixel(G(ea));   // (placing and moving)
            _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
            Line(G(ea), G(eb), w, HotColor, _camera.GlobalPosition);
            _gizmoMesh.SurfaceEnd();
        }
        DrawGoalTarget();
        DrawWaterAim();
        DrawDirtFill();
        DrawDirtAim();
        var o = GizmoPrimary;
        bool show = (GizmoTool || GaugePiece != null) && o != null && !_moving && !ToolMenusOpen && !_escMenu.Visible && !FinishOpen && !MapSettingsOpen;
        if (!show) { _hotHandle = -1; return; }
        var c = GizmoCentre();
        if (Behind(c)) { _hotHandle = -1; return; }
        var gc = G(c);
        float wpp = WorldPerPixel(gc);
        float len = 95 * wpp * 100;                      // uu
        var axes = GizmoAxes(o);
        var aim = AimPoint();
        var camPos = _camera.GlobalPosition;
        if (GaugePiece is TerrainProxy gauge) { if (IsPool(gauge)) DrawPoolGizmo(gauge, c); else DrawPieceGauge(gauge); return; }   // only its level / height

        // screen-space handles for picking
        if (_tool == Tool.Rotate)
            for (int k = 0; k < 3; k++)
            {
                var (u, v) = Perp(axes[k]);
                var pts = new Vector2[49];
                var rc = c + axes[k].Normalized() * len * RingAt;
                for (int i = 0; i <= 48; i++) { float t = i * Mathf.Tau / 48; pts[i] = Screen(rc + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * len * RingR); }
                _handles.Add(new Handle(k, pts, true));
            }
        else
        {
            // an arrow is picked on its outer part only: all three start at the object's middle, where a click grabs the
            // object itself (it took an arrow there, and the object slid along one axis instead of following the aim)
            for (int k = 0; k < 3; k++) _handles.Add(new Handle(k, new[] { Screen(c + axes[k] * len * 0.35f), Screen(c + axes[k] * len) }, false));
            if (_tool == Tool.Scale) { var ad = AllSidesDir(axes, c); _handles.Add(new Handle(3, new[] { Screen(c + ad * len * 0.35f), Screen(c + ad * len) }, false)); }
        }
        if (!GizmoDragging) _hotHandle = PickHandle(aim);

        // draw
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        float thick = 5 * wpp;
        for (int k = 0; k < 3; k++)
        {
            int idx = _handles.FindIndex(h => h.Axis == k);
            bool hot = idx == (GizmoDragging ? _dragHandle : _hotHandle);
            bool locked = _tool == Tool.Scale && _scaleAxis != 0 && _scaleAxis - 1 != k || _tool == Tool.Rotate && _rotateAxis != k;
            int ci = _tool == Tool.Rotate ? 2 - k : k;   // yaw turns around Z (blue), pitch around Y (green), roll around X (red)
            var col = hot ? HotColor : AxisColors[ci] with { A = locked ? 0.55f : 1f };
            var dir = GDir(axes[k]).Normalized();
            if (!AxisAllowed(k))
            {   // the selection can't use this axis (dirt / water limits): grey, with a padlock instead of the handle
                var gcol = new Color(0.55f, 0.57f, 0.6f, 0.8f);
                var end = _tool == Tool.Rotate ? gc + dir * len / 100 * RingAt : gc + dir * len / 100;
                OLine(gc, end, thick * 0.8f, gcol, camPos);
                DrawLock(end + dir * 12 * wpp, wpp, camPos);
                continue;
            }
            if (_tool == Tool.Rotate)
            {
                var (u, v) = Perp(axes[k]);
                var rgc = gc + dir * len / 100 * RingAt;
                OLine(gc, gc + dir * len / 100 * (RingAt - RingR), thick * 0.8f, col, camPos);   // the axis
                var ring = new Vector3[48];
                for (int i = 0; i < 48; i++)
                {
                    float t = i * Mathf.Tau / 48;
                    ring[i] = rgc + GDir(u * Mathf.Cos(t) + v * Mathf.Sin(t)).Normalized() * len / 100 * RingR;
                }
                // one closed strip with shared corners, the whole outline first and the colour over it: no dark ticks,
                // doubled blends or notches at the joints
                float rw = thick * (hot ? 1.6f : 1f);
                RingStrip(ring, rw * 1.9f, OutlineColor with { A = col.A * 0.75f }, camPos);
                RingStrip(ring, rw, col, camPos);
                PoolTag(3 + ci, Uu(rgc), "XYZ"[ci].ToString(), 2);
                continue;
            }
            var tip = gc + dir * len / 100;
            PoolTag(3 + k, Uu(tip + dir * 30 * wpp), "XYZ"[k].ToString(), 2);   // the key that locks to this axis (round 3, 44)
            OLine(gc, tip, thick * (hot ? 1.6f : 1f), col, camPos);
            if (_tool == Tool.Move) OBall(tip + dir * 9 * wpp, 10 * wpp * (hot ? 1.3f : 1f), col, wpp);   // 6.2 (PO: spheres)
            else if (_tool == Tool.Scale && Stretching) OCone(tip, dir, 9 * wpp, 22 * wpp, col, wpp);   // Ctrl: stretch arrows
            else OCube(tip, 7 * wpp * (hot ? 1.4f : 1f), col, wpp);
        }
        if (_tool == Tool.Scale)
        {
            bool hot = (GizmoDragging ? _dragHandle : _hotHandle) == 3;
            // "all sides": a white arm between the three, with an arrow head, used like the others
            var wcol = hot ? HotColor : AxisColors[3] with { A = _scaleAxis == 0 ? 1f : 0.55f };
            var wdir = GDir(AllSidesDir(axes, c)).Normalized();
            var wtip = gc + wdir * len / 100;
            if (!AxisAllowed(3)) { OLine(gc, wtip, thick * 0.8f, new Color(0.55f, 0.57f, 0.6f, 0.8f), camPos); DrawLock(wtip + wdir * 12 * wpp, wpp, camPos); _gizmoMesh.SurfaceEnd(); return; }
            OLine(gc, wtip, thick * (hot ? 1.6f : 1f), wcol, camPos);
            OCone(wtip, wdir, 11 * wpp * (hot ? 1.3f : 1f), 26 * wpp, wcol, wpp);
        }
        _gizmoMesh.SurfaceEnd();
    }

    int PickHandle(Vector2 aim)
    {
        int best = -1; float bestD = 16;
        for (int i = 0; i < _handles.Count; i++)
        {
            var h = _handles[i];
            float d = float.MaxValue;
            if (h.Screen.Length == 2 && h.Screen[0].DistanceTo(h.Screen[1]) < 20) continue;   // pointing at the player: too short to grab
            if (h.Screen.Length == 1) d = aim.DistanceTo(h.Screen[0]) - 4;   // centre cube: a bit easier to hit
            else for (int j = 0; j + 1 < h.Screen.Length; j++) d = Mathf.Min(d, SegDist(aim, h.Screen[j], h.Screen[j + 1]));
            if (_tool == Tool.Move && !h.Ring && h.Screen.Length == 2)   // 6.2: the ball's circle (+6 px) also grabs
                d = Mathf.Min(d, aim.DistanceTo(h.Screen[1] + (h.Screen[1] - h.Screen[0]).Normalized() * 9) - 16);
            if (d < bestD && AxisAllowed(h.Axis)) { bestD = d; best = i; }   // a locked axis can't be grabbed
        }
        return best;
    }

    static float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-4f ? 0 : Mathf.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0, 1);
        return p.DistanceTo(a + ab * t);
    }
}
