using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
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


    /// <summary>Axis directions (Unreal) for the current tool: the object's own axes for Move (world X/Y/Z when switched)
    /// and Scale, the ring axes (world Z for yaw, own Y for pitch, own X for roll) for Rotate.</summary>
    Vector3? _gizmoAnchor;
    System.Collections.Generic.HashSet<PlacedObject> _anchorFor;

    /// <summary>The gizmo moves to where the crosshair hits the clicked object (called on a click that selects or keeps it).</summary>
    void AnchorGizmo(Vector2 screen)
    {
        if (SurfaceAt(screen) is Vector3 hit && _objects.Selected.Count > 0)
        { _gizmoAnchor = hit; _anchorFor = new(_objects.Selected); }
        else { _gizmoAnchor = null; _anchorFor = null; }
        _viewFresh = true;   // the arrows face the player as seen from here
    }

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

    /// <summary>A small padlock facing the camera (about 18 px): a body and a shackle, dark outline under light grey.</summary>
    void DrawLock(Vector3 at, float wpp, Vector3 cam)
    {
        var b = _camera.GlobalTransform.Basis;
        var r = b.X.Normalized(); var u = b.Y.Normalized();
        float s = 9 * wpp;
        foreach (var (col, grow) in new[] { (new Color(0.05f, 0.07f, 0.1f, 0.85f), 1.6f * wpp), (new Color(0.9f, 0.92f, 0.95f, 1f), 0f) })
        {
            // body
            var c0 = at - u * s * 0.35f;
            float hw = s * 0.75f + grow, hh = s * 0.55f + grow;
            Tri(c0 - r * hw - u * hh, c0 + r * hw - u * hh, c0 + r * hw + u * hh, col);
            Tri(c0 - r * hw - u * hh, c0 + r * hw + u * hh, c0 - r * hw + u * hh, col);
            // shackle: a half ring over the body
            var sc = c0 + u * s * 0.55f; float sr = s * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                float t0 = Mathf.Pi * i / 8, t1 = Mathf.Pi * (i + 1) / 8;
                Line(sc + (r * Mathf.Cos(t0) + u * Mathf.Sin(t0)) * sr, sc + (r * Mathf.Cos(t1) + u * Mathf.Sin(t1)) * sr, s * 0.28f + grow * 1.2f, col, cam);
            }
            Line(sc + r * sr, sc + r * sr - u * s * 0.3f, s * 0.28f + grow * 1.2f, col, cam);
            Line(sc - r * sr, sc - r * sr - u * s * 0.3f, s * 0.28f + grow * 1.2f, col, cam);
        }
    }

    static (Vector3 U, Vector3 V) Perp(Vector3 axis)
    {
        var a = axis.Normalized();
        var u = Mathf.Abs(a.Z) < 0.9f ? a.Cross(new Vector3(0, 0, 1)).Normalized() : a.Cross(new Vector3(1, 0, 0)).Normalized();
        return (u, a.Cross(u).Normalized());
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

    /// <summary>A gizmo line with a dark outline under it (readable on bright and selected objects).</summary>
    void OLine(Vector3 a, Vector3 b, float w, Color col, Vector3 cam)
    {
        Line(a, b, w * 1.9f, new Color(0.05f, 0.07f, 0.1f, col.A * 0.75f), cam);
        Line(a, b, w, col, cam);
    }

    void Line(Vector3 a, Vector3 b, float w, Color col, Vector3 cam)
    {
        var side = (b - a).Cross(cam - a).Normalized() * (w / 2);
        Tri(a - side, a + side, b + side, col); Tri(a - side, b + side, b - side, col);
    }

    /// <summary>A closed loop as one camera-facing strip; each corner faces the camera with its neighbours' mean direction.</summary>
    void RingStrip(Vector3[] pts, float w, Color col, Vector3 cam)
    {
        int n = pts.Length;
        var l = new Vector3[n]; var r = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            var tan = (pts[(i + 1) % n] - pts[(i + n - 1) % n]).Normalized();
            var side = tan.Cross(cam - pts[i]).Normalized() * (w / 2);
            l[i] = pts[i] - side; r[i] = pts[i] + side;
        }
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Tri(l[i], r[i], r[j], col); Tri(l[i], r[j], l[j], col);
        }
    }

    static readonly Color OutlineColor = new(0.05f, 0.07f, 0.1f);

    /// <summary>An arrow head with a dark outline (a slightly bigger dark cone behind it).</summary>
    void OCone(Vector3 tip, Vector3 dir, float r, float h, Color col, float wpp)
    {
        Cone(tip + dir * 2.5f * wpp, dir, r + 2.5f * wpp, h + 5f * wpp, OutlineColor with { A = col.A * 0.75f });
        Cone(tip, dir, r, h, col);
    }

    /// <summary>While an arrow drags, the gizmo travels with the object along the axis (and stays at the new place after);
    /// it starts where the object was clicked. Always on since round 2 (finding 7); false only in tests.</summary>
    public static bool GizmoFollows;
    /// <summary>Settings > Experimental, "Camera follows the gizmo" (with GizmoFollows): the view turns with the drag so the crosshair (the captured mouse)
    /// stays on the grabbed point of the handle.</summary>
    public static bool GizmoViewFollows;
    Vector3? _grabPoint;   // Unreal: the point of the handle under the crosshair when the drag started

    /// <summary>A shaded ball facing the camera, with a dark outline (discs: outline, colour, darker lower rim, highlight).</summary>
    void OBall(Vector3 c, float r, Color col, float wpp)
    {
        var right = _camera.GlobalBasis.X; var up = _camera.GlobalBasis.Y;
        void Disc(Vector3 at, float rr, Color cc)
        {
            const int n = 20;
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
                Tri(at, at + (right * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * rr, at + (right * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * rr, cc);
            }
        }
        Disc(c, r + 2.5f * wpp, OutlineColor with { A = col.A * 0.75f });
        Disc(c, r, col.Darkened(0.25f));
        Disc(c + up * r * 0.12f, r * 0.86f, col);
        Disc(c + (up - right) * r * 0.35f, r * 0.28f, col.Lightened(0.45f));
    }

    /// <summary>A handle cube with a dark outline.</summary>
    void OCube(Vector3 c, float h, Color col, float wpp)
    {
        Cube(c, h + 2.5f * wpp, OutlineColor with { A = col.A * 0.75f });
        Cube(c, h, col);
    }

    void Cone(Vector3 tip, Vector3 dir, float r, float h, Color col)
    {
        var u = dir.Cross(Mathf.Abs(dir.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
        var v = dir.Cross(u).Normalized();
        var apex = tip + dir * h;
        for (int i = 0; i < 12; i++)
        {
            float a0 = i * Mathf.Tau / 12, a1 = (i + 1) * Mathf.Tau / 12;
            var p0 = tip + (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * r;
            var p1 = tip + (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * r;
            Tri(p0, p1, apex, col);
            Tri(p0, p1, tip, col.Darkened(0.3f));
        }
    }

    void Cube(Vector3 c, float h, Color col)
    {
        Vector3[] n = { Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Back, Vector3.Forward };
        foreach (var f in n)
        {
            var u = f.Cross(Mathf.Abs(f.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized() * h;
            var v = f.Cross(u).Normalized() * h;
            var fc = c + f * h;
            var shade = f == Vector3.Up ? col.Lightened(0.2f) : f == Vector3.Down ? col.Darkened(0.3f) : col;
            Tri(fc - u - v, fc + u - v, fc + u + v, shade); Tri(fc - u - v, fc + u + v, fc - u + v, shade);
        }
    }

    void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        if (_tabSolid) { foreach (var q in new[] { a, b, c }) { _tabMesh.SurfaceSetColor(col); _tabMesh.SurfaceAddVertex(q); } return; }
        if (_inGauge)
        {
            if (!_gaugeOpen) { _gaugeMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles); _gaugeOpen = true; }
            foreach (var q in new[] { a, b, c }) { _gaugeMesh.SurfaceSetColor(col); _gaugeMesh.SurfaceAddVertex(q); }
            col.A *= 0.22f;
        }
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(a);
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(b);
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(c);
    }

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
