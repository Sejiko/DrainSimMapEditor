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

    /// <summary>Tool name with the axis for Scale and Rotate.</summary>
    void UpdateToolLabel()
    {
        // (the axis tap is gone: the wheel turns yaw and scales all sides; hold X / Y / Z for one axis)
    }

    // ---------------------------------------------------------------- gizmo
    MeshInstance3D _gizmo;
    ImmediateMesh _gizmoMesh;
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
            return GizmoFollows && _gizmoStart != null && GizmoPrimary is PlacedObject p && _gizmoStart.TryGetValue(p, out var st) ? a + (p.Position - st.Pos) : a;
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
        // an arrow against the mouse (product owner, 2026-12-13)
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

    /// <summary>Scale's "all sides" arm: the diagonal between the red, green and blue handles.</summary>
    static Vector3 AllSidesDir(Vector3[] axes) => (axes[0] + axes[1] + axes[2]).Normalized();

    /// <summary>Rotate axes from the turn only: up (yaw), the turned Y (pitch), the turned X (roll), all level or upright.</summary>
    static Vector3[] YawFrame(float yawDeg)
    {
        float y = Mathf.DegToRad(yawDeg);
        return new[] { new Vector3(0, 0, 1), new Vector3(-Mathf.Sin(y), Mathf.Cos(y), 0), new Vector3(Mathf.Cos(y), Mathf.Sin(y), 0) };
    }


    void UpdateGizmo()
    {
        _gizmoMesh.ClearSurfaces();
        _handles.Clear();
        HidePoolTags();
        if (_snapEdge is var (ea, eb) && _tool == Tool.Place && !Behind(ea))
        {   // the edge the held piece snapped to
            float w = 6 * WorldPerPixel(G(ea));
            _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
            Line(G(ea), G(eb), w, HotColor, _camera.GlobalPosition);
            _gizmoMesh.SurfaceEnd();
        }
        DrawGoalTarget();
        DrawWaterAim();
        var o = GizmoPrimary;
        bool show = (GizmoTool || PoolInWaterTool) && o != null && !_moving && !ToolMenusOpen && !_escMenu.Visible && !FinishOpen && !MapSettingsOpen;
        if (!show) { _hotHandle = -1; return; }
        var c = GizmoCentre();
        if (Behind(c)) { _hotHandle = -1; return; }
        var gc = G(c);
        float wpp = WorldPerPixel(gc);
        float len = 95 * wpp * 100;                      // uu
        var axes = GizmoAxes(o);
        var aim = AimPoint();
        var camPos = _camera.GlobalPosition;
        if (SelectedPool is TerrainProxy pool) { DrawPoolGizmo(pool, c); return; }   // a Pool: only its level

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
            if (_tool == Tool.Scale) { var ad = AllSidesDir(axes); _handles.Add(new Handle(3, new[] { Screen(c + ad * len * 0.35f), Screen(c + ad * len) }, false)); }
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
                continue;
            }
            var tip = gc + dir * len / 100;
            OLine(gc, tip, thick * (hot ? 1.6f : 1f), col, camPos);
            if (_tool == Tool.Move) OBall(tip + dir * 9 * wpp, 10 * wpp * (hot ? 1.3f : 1f), col, wpp);   // 6.2 (PO: spheres)
            else if (_tool == Tool.Move || _tool == Tool.Scale && Stretching) OCone(tip, dir, 9 * wpp, 22 * wpp, col, wpp);   // Ctrl: stretch arrows
            else OCube(tip, 7 * wpp * (hot ? 1.4f : 1f), col, wpp);
        }
        if (_tool == Tool.Scale)
        {
            bool hot = (GizmoDragging ? _dragHandle : _hotHandle) == 3;
            // "all sides": a white arm between the three, with an arrow head, used like the others
            var wcol = hot ? HotColor : AxisColors[3] with { A = _scaleAxis == 0 ? 1f : 0.55f };
            var wdir = GDir(AllSidesDir(axes)).Normalized();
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

    /// <summary>A handle cube with a dark outline.</summary>
    /// <summary>6.1 experiment (F6): while an arrow drags, the gizmo travels with the object along the axis (and stays at
    /// the new place after); false: it stays where the object was clicked (it was so before).</summary>
    public static bool GizmoFollows;
    /// <summary>6.1, third state (with GizmoFollows): the view turns with the drag so the crosshair (the captured mouse)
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
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(a);
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(b);
        _gizmoMesh.SurfaceSetColor(col); _gizmoMesh.SurfaceAddVertex(c);
    }

    /// <summary>Left press on a handle: start dragging it. True when a handle was hit.</summary>
    bool StartGizmoDrag()
    {
        if (!(GizmoTool || PoolInWaterTool) || _hotHandle < 0 || GizmoPrimary is not PlacedObject o) return false;
        if (SelectedPool is TerrainProxy pool) return StartPoolDrag(pool);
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
        else if (h.Axis == 3) _dragDir = (Screen(c + AllSidesDir(axes) * 100) - Screen(c)).Normalized();   // outward along the white arm grows
        else
        {
            _dragAxis = axes[h.Axis].Normalized();
            _dragDir = (Screen(c + _dragAxis * 100) - Screen(c)) / 100;   // pixels per uu along the axis
        }
        _stretchDrag = _tool == Tool.Scale && h.Axis < 3 && Input.IsKeyPressed(Key.Ctrl);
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

    /// <summary>Scale with Ctrl held (product owner, 2026-12-12; was Shift): the handles stretch (the opposite side stays where it is) instead of growing both sides.</summary>
    bool Stretching => _dragHandle >= 0 && _tool == Tool.Scale ? _stretchDrag : Input.IsKeyPressed(Key.Ctrl);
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
    /// multiple of the step (10°). Wheel (`wheelDir` ±1): the next multiple in that direction (3° -> 10° -> 20°, back 3° -> 0°);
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
        _dragAcc += relative;
        var h = _handles.Count > _dragHandle ? _handles[_dragHandle] : default;
        float dl = _dragDir.LengthSquared();
        if (dl < 1e-6f) return;
        float amount = _dragAcc.Dot(_dragDir) / dl;   // uu (move / scale) or degrees (rotate)
        foreach (var (o, s) in _gizmoStart)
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
                        o.Size = (s.Size * f).Clamp(new Vector3(5, 5, 5), new Vector3(20000, 20000, 20000));
                    }
                    else if (_stretchDrag)
                    {   // stretch: the dragged side follows, the opposite side stays; with Snap the size lands on the grid while
                        // dragging (the 15 cm water grid), as the release did before
                        var sz = s.Size;
                        float v = Mathf.Clamp(sz[h.Axis] + amount, 5, 20000);
                        if (_snap) v = Mathf.Max(WaterGrid, Mathf.Snapped(v, WaterGrid));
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
            _objects.Refresh(o);
        }
        if (GizmoFollows && GizmoViewFollows && _grabPoint is Vector3 g0 && GizmoPrimary is PlacedObject vp && _gizmoStart.TryGetValue(vp, out var vs))
            _camera.LookTowards(G(g0 + (vp.Position - vs.Pos)));   // 6.1: the crosshair stays on the grabbed point
        _crosshair.Hint = _tool switch
        {
            Tool.Move => $"{amount / 100:+0.00;-0.00} m",
            Tool.Rotate => GizmoPrimary is PlacedObject r ? $"{_lastTurn:+0;-0}°   (yaw {r.Yaw:0}°, pitch {r.Pitch:0}°, roll {r.Roll:0}°)" : $"{_lastTurn:+0;-0}°",
            _ => GizmoPrimary is PlacedObject p ? $"W {p.Size.X / 100:0.00} x D {p.Size.Y / 100:0.00} x H {p.Size.Z / 100:0.00} m{(_snap && OnWaterGridShape(p) ? "   (water grid: 15 cm steps)" : "")}" : "",
        };
    }

    /// <summary>Height magnet (Snap on), PO 2026-12-19 "I don't get this properly aligned vertically": the 15 cm steps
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
    /// so the piece only grew to one side (product owner, 2026-12-18).</summary>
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
        if (_poolDrag) { EndPoolDrag(); return; }
        if (_stretchDrag && _snap && _gizmoStart != null && _handles.Count > _dragHandle && _dragHandle >= 0 && _handles[_dragHandle].Axis < 2)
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
        _objects.Rebuild();
        ObjectsChanged();
    }

    // ---------------------------------------------------------------- paint tool
    int _paintIndex;
    HBoxContainer _paintStrip;

    void BuildPaintStrip()
    {
        _paintStrip = new HBoxContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _paintStrip.AddThemeConstantOverride("separation", 6);
        _paintStrip.AnchorLeft = _paintStrip.AnchorRight = 0.5f;
        _paintStrip.AnchorTop = _paintStrip.AnchorBottom = 1;
        _paintStrip.GrowHorizontal = Control.GrowDirection.Both;
        _paintStrip.GrowVertical = Control.GrowDirection.Begin;
        _paintStrip.OffsetBottom = -112;
        _hud.AddChild(_paintStrip);
    }

    WaterHowTo _waterHowTo;

    void UpdatePaintStrip()
    {
        if (_paintStrip == null) return;
        if (_waterHowTo == null)
        {
            _waterHowTo = new WaterHowTo();
            // on the left side, centred in height (it covered the middle of the view at the bottom)
            _waterHowTo.AnchorLeft = _waterHowTo.AnchorRight = 0;
            _waterHowTo.AnchorTop = _waterHowTo.AnchorBottom = 0.5f;
            _waterHowTo.GrowHorizontal = Control.GrowDirection.End;
            _waterHowTo.GrowVertical = Control.GrowDirection.Both;
            _waterHowTo.OffsetLeft = 14;
            _hud.AddChild(_waterHowTo);
        }
        _waterHowTo.Visible = false;   // PO 2026-12-16: removed (the keys panel and hints explain the tool)
        _waterHowTo.Depth = _waterDepth;
        _waterHowTo.QueueRedraw();
        _paintStrip.Visible = _tool is Tool.Paint or Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob or Tool.Water;
        if (!_paintStrip.Visible) return;
        foreach (var c in _paintStrip.GetChildren()) c.QueueFree();
        if (_tool == Tool.Water)
        {   // the water modes, like dirt: the wheel switches
            foreach (var (pool, name, sub) in new[] { (false, "Box", "drag a rectangle"), (true, "Pool", "click: to the walls") })
            {
                bool on = pool == _waterPool;
                var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.85f }, on ? UiTheme.Accent : UiTheme.Border, 8, on ? 3 : 1, 6, 6));
                var box = Widgets.VBox(2);
                panel.AddChild(box);
                var l = Widgets.Lbl(name + (on ? $"  {_waterDepth / 100:0.0} m" : ""), on ? null : "Muted");
                l.HorizontalAlignment = HorizontalAlignment.Center; l.AddThemeFontSizeOverride("font_size", 15);
                box.AddChild(l);
                var l2 = Widgets.Lbl(sub, "Muted");
                l2.HorizontalAlignment = HorizontalAlignment.Center; l2.AddThemeFontSizeOverride("font_size", 12);
                box.AddChild(l2);
                _paintStrip.AddChild(panel);
            }
            return;
        }
        if (_tool != Tool.Paint)
        {   // dirt modes, like the paint gun's materials: the wheel switches
            foreach (var mode in DirtModes)
            {
                bool on = mode == _tool;
                var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.85f }, on ? UiTheme.Accent : UiTheme.Border, 8, on ? 3 : 1, 6, 6));
                var box = Widgets.VBox(4);
                panel.AddChild(box);
                var pic = new DirtModeIcon { Kind = Array.IndexOf(DirtModes, mode), CustomMinimumSize = new Vector2(on ? 58 : 46, on ? 40 : 32), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
                box.AddChild(pic);
                string extra = mode is Tool.DirtSphere or Tool.DirtBlob && on ? $" {_sphereRadius * 0.3:0.0} m{(mode == Tool.DirtBlob && _blobSunk ? " sunk" : "")}{(mode == Tool.DirtSphere && _brushLift != 0 ? $" h{BrushLifts[_brushLift]:0.###}" : "")}" : "";
                var l = Widgets.Lbl(DirtModeName(mode) + extra, on ? null : "Muted");
                l.HorizontalAlignment = HorizontalAlignment.Center;
                l.AddThemeFontSizeOverride("font_size", 14);
                box.AddChild(l);
                _paintStrip.AddChild(panel);
            }
            return;
        }
        for (int i = 0; i < Prefabs.Materials.Length; i++)
        {
            var m = Prefabs.Materials[i];
            bool on = i == _paintIndex;
            var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.85f }, on ? UiTheme.Accent : UiTheme.Border, 8, on ? 3 : 1, 6, 6));
            var box = Widgets.VBox(4);
            panel.AddChild(box);
            var sw = new ColorRect { Color = m.Color, CustomMinimumSize = new Vector2(on ? 58 : 46, on ? 40 : 32), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            box.AddChild(sw);
            if (m.Hint != null)
            {   // a note floating above the tile: white letters with a black outline (the light blue paint shines in game)
                var anchor = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };   // zero height, full width: the label hangs above it
                box.AddChild(anchor);
                box.MoveChild(anchor, 0);
                var h = Widgets.Lbl(m.Hint);
                h.HorizontalAlignment = HorizontalAlignment.Center;
                h.MouseFilter = Control.MouseFilterEnum.Ignore;
                h.AddThemeFontSizeOverride("font_size", 14);
                h.AddThemeColorOverride("font_color", Colors.White);
                h.AddThemeColorOverride("font_outline_color", Colors.Black);
                h.AddThemeConstantOverride("outline_size", 6);
                h.AnchorLeft = 0; h.AnchorRight = 1; h.AnchorTop = 0; h.AnchorBottom = 0;
                h.OffsetLeft = -30; h.OffsetRight = 30; h.OffsetTop = -38; h.OffsetBottom = -16;
                anchor.AddChild(h);
            }
            var l = Widgets.Lbl(m.Name, on ? null : "Muted");
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.AddThemeFontSizeOverride("font_size", 14);
            box.AddChild(l);
            _paintStrip.AddChild(panel);
        }
    }

    void ChoosePaint(int index)
    {
        _paintIndex = Mathf.PosMod(index, Prefabs.Materials.Length);
        SetPlaceMaterial(Prefabs.Materials[_paintIndex].Id);
        _menu.SetMaterial(Prefabs.Materials[_paintIndex].Id);
        UpdatePaintStrip();
        UpdateKeymap();
    }

    /// <summary>Paint the aimed building piece, or the whole selection when the aimed piece is part of it.</summary>
    void PaintAt(Vector2 screen)
    {
        var o = PickObject(screen);
        if (o == null) { ShowStatus("Aim at a building piece to paint it."); return; }
        var targets = _objects.Selected.Contains(o) ? _objects.Selected.ToList() : new List<PlacedObject> { o };
        targets = targets.Where(x => x.Prefab?.Kind == PrefabKind.Mesh).ToList();
        if (targets.Count == 0) { ShowStatus("Only building pieces (Build group, dam walls) take a material."); return; }
        var id = Prefabs.Materials[_paintIndex].Id;
        Remember();
        foreach (var x in targets) { x.Material = id; _objects.Refresh(x); }
        ShowStatus($"Painted {targets.Count} piece(s) {Prefabs.Materials[_paintIndex].Name}.");
        ObjectsChanged();
    }

    void PickPaint(Vector2 screen)
    {
        if (PickObject(screen) is PlacedObject o && o.Prefab?.Kind == PrefabKind.Mesh)
        {
            int i = Array.FindIndex(Prefabs.Materials, m => m.Id == o.Material);
            if (i >= 0) { ChoosePaint(i); ShowStatus($"Paint: {Prefabs.Materials[i].Name} (taken from the {o.Prefab.Name})."); }
        }
    }

    // ---------------------------------------------------------------- edge snapping and zoop
    static bool IsPiece(PlacedObject o) => o?.Prefab is { Kind: PrefabKind.Mesh, Shape: PrefabShape.Box };

    /// <summary>The centres of a box piece's four top edges and their outward directions (Unreal).</summary>
    static IEnumerable<(Vector3 At, Vector3 Out, float Half)> TopEdges(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        float hx = o.Size.X / 2, hy = o.Size.Y / 2, hz = o.Size.Z / 2;
        var top = o.Position + az * hz;
        yield return (top + ax * hx, ax, hy);
        yield return (top - ax * hx, -ax, hy);
        yield return (top + ay * hy, ay, hx);
        yield return (top - ay * hy, -ay, hx);
    }

    /// <summary>Line a held building piece up with an edge of the piece under the crosshair: the nearest top edge of the
    /// target meets the ghost's opposite top edge (same prefab: the ghost also takes the target's turn, so a ramp
    /// continues a ramp). Only when the crosshair is near that edge. True when it snapped.</summary>
    bool SnapToPiece(PlacedObject ghost, Vector3 aimUu)
    {
        if (!_snap || !IsPiece(ghost)) return false;
        var target = PickObject(AimPoint());
        if (!IsPiece(target)) return false;
        if (!SnapToPieceRaw(ghost, target, aimUu)) return false;
        // a piece on the water grid: the snapped one back on the grid too (edge snapping centred a smaller piece on the
        // edge's middle, off the grid). The touching sides lie on the grid already, so it stays flush.
        if (OnWaterGrid(target)) AlignToWaterGrid(ghost, size: false);
        return true;
    }

    bool SnapToPieceRaw(PlacedObject ghost, PlacedObject target, Vector3 aimUu)
    {
        if (SnapToCorner(ghost, target, aimUu)) return true;
        // pieces of another size sit flush at the aimed spot; the same piece lines up edge to edge (rows of walls, floors)
        // the same piece turned the same way (or half round) continues the row; turned 90° it is a T or an L and keeps
        // its turn (PO: blocks at 90° did not connect, the row snapping turned them back)
        // (not ramps: a ramp turned any way continues the ramp it is aimed at)
        bool inLine = ghost.PrefabId == "ramp" || Mathf.Abs(Mathf.PosMod(ghost.Yaw - target.Yaw + 45, 180) - 45) < 1;
        bool sameShape = target.PrefabId == ghost.PrefabId && (target.Size - ghost.Size).Length() < 1 && inLine;
        if (!sameShape && SurfaceHitAt(AimPoint()) is var (hp, hn) && SnapToFace(ghost, target, hp, hn)) return true;
        // upright pieces: measure across the ground, so aiming anywhere up a wall's end works (only the top edge counted,
        // so after a corner the next wall would not line up)
        var (_, _, tz0) = target.UnrealAxes();
        var aimMeasure = tz0.Z > 0.995f ? aimUu with { Z = target.Position.Z + target.Size.Z / 2 } : aimUu;
        var edge = TopEdges(target).OrderBy(e => DistToEdge(aimMeasure, e)).First();
        // only near the edge: at most a quarter of the piece across it (80 cm max), so aiming at the middle of a top stacks
        var (tax, _, _) = target.UnrealAxes();
        float across = Mathf.Abs(edge.Out.Dot(tax)) > 0.7f ? target.Size.X : target.Size.Y;
        if (DistToEdge(aimMeasure, edge) > Mathf.Min(80, across * 0.25f)) return false;
        if (target.PrefabId == ghost.PrefabId && inLine) { ghost.Yaw = target.Yaw; ghost.Pitch = target.Pitch; ghost.Roll = target.Roll; }
        var mine = TopEdges(ghost).OrderBy(e => e.Out.Dot(edge.Out)).First();
        if (mine.Out.Dot(edge.Out) > -0.8f) return false;   // turned too differently to meet
        ghost.Position += edge.At - mine.At;
        var along = edge.Out.Cross(new Vector3(0, 0, 1)).Normalized();
        _snapEdge = (edge.At - along * edge.Half, edge.At + along * edge.Half);
        return true;
    }

    /// <summary>
    /// Corner snapping (walls at 90° kept a small gap, and gaps let water out): the held piece is turned
    /// 90° to the target and the crosshair is near one of the target's ends (anywhere up its height). The held piece then
    /// butts against the target's side, on the side the crosshair is: its end touches that side face, its outer face is
    /// flush with the target's end face, the bottoms line up. No gap, no overlap. True when it snapped.
    /// </summary>
    bool SnapToCorner(PlacedObject ghost, PlacedObject target, Vector3 aimUu)
    {
        var (tx, ty, tz) = target.UnrealAxes();
        var (gx, _, gz) = ghost.UnrealAxes();
        if (tz.Z < 0.995f || gz.Z < 0.995f || Mathf.Abs(gx.Dot(tx)) > 0.2f) return false;   // both upright (a tilted ramp continues instead), turned 90°
        float hxT = target.Size.X / 2, hyT = target.Size.Y / 2, hzT = target.Size.Z / 2;
        float hxG = ghost.Size.X / 2, hyG = ghost.Size.Y / 2, hzG = ghost.Size.Z / 2;
        if (hxT < hyT * 1.5f) return false;   // the target needs a length to have ends (a wall, not a square block)
        var rel = aimUu - target.Position;
        float along = rel.Dot(tx);
        if (Mathf.Abs(along) > hxT + 20 || hxT - Mathf.Abs(along) > Mathf.Min(80, target.Size.X * 0.25f)) return false;
        float e = along >= 0 ? 1 : -1;
        float s = rel.Dot(ty) >= 0 ? 1 : -1;
        ghost.Position = target.Position + tx * (e * (hxT - hyG)) + ty * (s * (hyT + hxG)) + tz * (hzG - hzT);
        var corner = target.Position + tx * (e * hxT) + ty * (s * hyT);
        _snapEdge = (corner - tz * hzT, corner + tz * hzT);   // the corner where they meet, drawn yellow
        return true;
    }

    /// <summary>
    /// Face snapping: aimed at a side or the bottom of an upright box piece, the held piece (upright too) sits flush
    /// against that face, turned like the target (in 90° steps of its own turn; the same prefab takes the same turn).
    /// Along the face it follows the aimed point in 0.5 m steps from the target's edge, or in whole pieces where both
    /// have the same size, so blocks line up with blocks at any height and along any wall. True when it snapped.
    /// </summary>
    bool SnapToFace(PlacedObject ghost, PlacedObject target, Vector3 hit, Vector3 normal)
    {
        static bool Upright(PlacedObject o) => Mathf.Abs(o.Pitch) < 0.01f && Mathf.Abs(o.Roll) < 0.01f;
        if (!Upright(target) || !Upright(ghost)) return false;
        var (tx, ty, tz) = target.UnrealAxes();
        var axes = new[] { tx, ty, tz };
        int k = 0;
        for (int j = 1; j < 3; j++) if (Mathf.Abs(normal.Dot(axes[j])) > Mathf.Abs(normal.Dot(axes[k]))) k = j;
        float sg = Mathf.Sign(normal.Dot(axes[k]));
        if (k == 2 && sg > 0) return false;   // the top: stacking and edge snapping handle it
        int quarter = Mathf.RoundToInt(Wrap(ghost.Yaw - target.Yaw) / 90f);
        ghost.Yaw = Wrap(target.Yaw + quarter * 90);
        if (!OnWaterGridShape(ghost) && _template != null) ghost.Size = _template.Size;   // the water grid sizes only pieces in 90° steps
        bool swap = Mathf.PosMod(quarter, 2) == 1;
        var gh = (swap ? new Vector3(ghost.Size.Y, ghost.Size.X, ghost.Size.Z) : ghost.Size) / 2;   // in the target's axes
        var th = target.Size / 2;
        var c = target.Position + target.TurnedOffset();
        var rel = hit - c;
        var local = new Vector3(rel.Dot(tx), rel.Dot(ty), rel.Dot(tz));
        var centre = Vector3.Zero;
        for (int j = 0; j < 3; j++)
        {
            if (j == k) { centre[j] = sg * (th[j] + gh[j]); continue; }
            float min = local[j] - gh[j];
            if (_snap)
            {
                // whole pieces for the same size, else 45 cm (3 water grid cells: 50 cm steps left pieces off the grid)
                float step = Mathf.Abs(gh[j] - th[j]) < 0.5f ? 2 * th[j] : 3 * WaterGrid;
                min = -th[j] + Mathf.Round((min + th[j]) / step) * step;
            }
            centre[j] = min + gh[j];
        }
        var world = c + tx * centre.X + ty * centre.Y + tz * centre.Z;
        ghost.Position = world - ghost.TurnedOffset();
        var contact = c + axes[k] * (sg * th[k]) + (world - c - axes[k] * centre[k]);
        int a1 = k == 2 ? 0 : 2;   // a line along the contact face: upright on sides, along X under the target
        _snapEdge = (contact - axes[a1] * gh[a1], contact + axes[a1] * gh[a1]);
        return true;
    }

    /// <summary>
    /// Aimed at the ground beside an upright box piece (PO: blocks did not line up): the held piece, upright and turned
    /// the same way in 90° steps, standing on the same level, moves flush against the nearest side when it overlaps the
    /// piece or leaves a gap of less than half its own size. Pieces of the same size also line up in a row. True when it snapped.
    /// </summary>
    bool SnapBesidePiece(PlacedObject ghost)
    {
        static bool Upright(PlacedObject o) => Mathf.Abs(o.Pitch) < 0.01f && Mathf.Abs(o.Roll) < 0.01f;
        if (!_snap || !IsPiece(ghost) || !Upright(ghost)) return false;
        var gc = ghost.Position + ghost.TurnedOffset();
        float gBottom = gc.Z - ghost.Size.Z / 2;
        PlacedObject best = null; Vector3 bestPos = default; float bestMove = float.MaxValue; int bestAxis = 0; float bestSide = 0;
        foreach (var t in _objects.Objects)
        {
            if (t == ghost || !IsPiece(t) || !Upright(t)) continue;
            int quarter = Mathf.RoundToInt(Wrap(ghost.Yaw - t.Yaw) / 90f);
            if (Mathf.Abs(Wrap(ghost.Yaw - t.Yaw) - quarter * 90) > 0.5f) continue;   // turned differently
            var tc = t.Position + t.TurnedOffset();
            if (Mathf.Abs(tc.Z - t.Size.Z / 2 - gBottom) > 5) continue;   // not standing on the same level
            var (tx, ty, _) = t.UnrealAxes();
            bool swap = Mathf.PosMod(quarter, 2) == 1;
            float ghx = (swap ? ghost.Size.Y : ghost.Size.X) / 2, ghy = (swap ? ghost.Size.X : ghost.Size.Y) / 2;
            float thx = t.Size.X / 2, thy = t.Size.Y / 2;
            var rel = gc - tc;
            float lx = rel.Dot(tx), ly = rel.Dot(ty);
            for (int axis = 0; axis < 2; axis++)
            {
                float along = axis == 0 ? lx : ly, across = axis == 0 ? ly : lx;
                float th = axis == 0 ? thx : thy, gh = axis == 0 ? ghx : ghy;
                float thAcross = axis == 0 ? thy : thx, ghAcross = axis == 0 ? ghy : ghx;
                if (Mathf.Abs(across) >= thAcross + ghAcross) continue;   // beside it, not in front of this side
                float gap = Mathf.Abs(along) - (th + gh);
                if (gap > gh || gap < -gh * 1.5f) continue;   // too far away, or mostly inside it
                float side = along >= 0 ? 1 : -1;
                float newAlong = side * (th + gh);
                // the same size in line: centred on the piece's row; otherwise keep the aimed spot across
                float newAcross = Mathf.Abs(thAcross - ghAcross) < 0.5f && Mathf.Abs(across) < thAcross ? 0 : across;
                var off = axis == 0 ? tx * newAlong + ty * newAcross : ty * newAlong + tx * newAcross;
                var pos = tc + off;
                float move = (pos - gc).Length();
                if (move < bestMove) { bestMove = move; best = t; bestPos = pos; bestAxis = axis; bestSide = side; }
            }
        }
        if (best == null) return false;
        ghost.Yaw = Wrap(best.Yaw + Mathf.RoundToInt(Wrap(ghost.Yaw - best.Yaw) / 90f) * 90);
        ghost.Position = new Vector3(bestPos.X, bestPos.Y, ghost.Position.Z) - ghost.TurnedOffset() with { Z = 0 };
        var (bx, by, bz) = best.UnrealAxes();
        var n = bestAxis == 0 ? bx : by;
        var bc = best.Position + best.TurnedOffset();
        float bh = (bestAxis == 0 ? best.Size.X : best.Size.Y) / 2;
        var contact = new Vector3(bestPos.X, bestPos.Y, bc.Z) - n * ((bestPos - bc).Dot(n) - bestSide * bh);
        _snapEdge = (contact - bz * best.Size.Z / 2, contact + bz * best.Size.Z / 2);
        return true;
    }

    static float DistToEdge(Vector3 p, (Vector3 At, Vector3 Out, float Half) e)
    {
        var along = e.Out.Cross(new Vector3(0, 0, 1));
        if (along.LengthSquared() < 1e-4f) return p.DistanceTo(e.At);
        along = along.Normalized();
        float t = Mathf.Clamp((p - e.At).Dot(along), -e.Half, e.Half);
        return p.DistanceTo(e.At + along * t);
    }

    /// <summary>The target edge a held piece snapped to (drawn highlighted), null when it did not snap.</summary>
    (Vector3 A, Vector3 B)? _snapEdge;

    // zoop: hold left while placing a building piece and pull
    PlacedObject _zoopStart;
    List<PlacedObject> _zoopRow;
    int _zoopAxis = -1;   // -1 none yet, 0 along the piece's X (width), 1 Y (depth), 2 Z (height)
    int _zoopCount;       // pieces added after the first (signed), kept until the pull clearly passes the next step
    const float ZoopSwitchPx = 48;      // another axis takes over only when its line passes this much closer to the cursor
    const float ZoopStart = 1.1f;       // pull (in pieces from the first one's middle) that adds the first copy on a lying axis
    const float ZoopStartUp = 1.4f;     // the same upwards: stacking needs a clear pull, not a slightly raised aim
    const float ZoopSwitchPull = 1.6f;  // an axis that takes over from another must be pulled this far
    const float ZoopPxPerPiece = 25;   // screen pixels of cursor travel per extra piece, at least
    const float ZoopStepKeep = 0.25f;   // the row grows or shrinks only this far past a step (no flicker at the edge)

    bool CanZoop => _template != null && IsPiece(_template);

    void StartZoop()
    {
        if (_ghost == null) { ShowStatus("Aim at the ground to place it."); return; }
        _zoopStart = _ghost.Clone();
        _zoopAxis = -1; _zoopCount = 0;
        _zoopRow = new List<PlacedObject> { _zoopStart.Clone() };
        _zoopStartMs = Time.GetTicksMsec();
    }

    ulong _zoopStartMs;
    bool? _testZoopNow;   // test runs: skip the hold time
    const ulong ZoopDelayMs = 300;   // a row only after holding this long: a quick click places exactly one piece

    /// <summary>
    /// The row from the press point towards the cursor, along the piece's width, depth or height (ramps climb), in pieces:
    /// for the lying axes where the cursor meets the ground plane under the first piece, for the upright one the point of
    /// its line closest to the cursor ray. The axis whose line passes
    /// nearest the cursor on screen wins, among those pulled at least 60% into the next piece. It is not locked: another
    /// axis takes over once its line is clearly closer, so a wrong first pull never sticks.
    /// </summary>
    void UpdateZoop()
    {
        if (_zoopStart == null) return;
        if (Time.GetTicksMsec() - _zoopStartMs < ZoopDelayMs && _testZoopNow != true)
        {   // too soon for a row: just the one piece
            _zoopRow = new List<PlacedObject> { _zoopStart.Clone() }; _zoopCount = 0; _zoopAxis = -1;
            _objects.ShowGhosts(_zoopRow, true);
            _placeHint = "Hold and pull along the width, the depth or up for a row, or let go for one";
            return;
        }
        var s = _zoopStart;
        var (ax, ay, az) = s.UnrealAxes();
        var steps = new[] { ax * s.Size.X, ay * s.Size.Y, az * s.Size.Z };
        var at = AimPoint();
        var o = _camera.ProjectRayOrigin(at); var r = _camera.ProjectRayNormal(at);
        var rayFrom = new Vector3(o.X * 100, o.Z * 100, o.Y * 100);
        var rayDir = new Vector3(r.X, r.Z, r.Y);
        var pieces = new float[3]; var px = new float[3];
        float bottom = s.Position.Z - s.Size.Z / 2;
        Vector3? onPlane = rayDir.Z < -1e-4f ? rayFrom + rayDir * ((bottom - rayFrom.Z) / rayDir.Z) : null;
        for (int k = 0; k < 3; k++)
        {
            pieces[k] = 0; px[k] = float.MaxValue;
            var flat = steps[k] with { Z = 0 };
            Vector3 p;
            if (flat.Length() > 0.7f * steps[k].Length())
            {   // lying axis: looking along the row, where the cursor meets the ground; looking across it, the point of the
                // row's line nearest the cursor ray (there an aim a little higher or lower moves the ground point by
                // metres, which made the row jump); in between a blend of the two
                float? tPlane = onPlane is Vector3 hitP ? (hitP - s.Position).Dot(flat) / flat.LengthSquared() : null;
                float? tLine = RayLineParam(rayFrom, rayDir, s.Position with { Z = bottom }, flat);   // the row's foot, like the ground point
                var viewFlat = rayDir with { Z = 0 };
                float across = viewFlat.LengthSquared() < 1e-6f ? 0 : Mathf.Clamp((viewFlat.Normalized().Cross(flat.Normalized()).Length() - 0.35f) / 0.3f, 0, 1);
                across *= Mathf.Clamp((0.85f - Mathf.Abs(rayDir.Normalized().Z)) / 0.35f, 0, 1);   // steep views: the ground is steady
                if (tPlane is not float tp && tLine is not float) continue;
                float t = tPlane is not float a ? tLine.Value : tLine is not float b ? a : Mathf.Lerp(a, b, across);
                pieces[k] = t;
                p = s.Position with { Z = bottom } + flat * t;
            }
            else
            {   // upright axis: not while looking nearly along it (straight down), where its nearest point runs off to infinity
                if (Mathf.Abs(rayDir.Normalized().Dot(steps[k].Normalized())) > 0.9f) continue;
                if (RayLineParam(rayFrom, rayDir, s.Position, steps[k]) is not float t) continue;
                pieces[k] = t;
                p = s.Position + steps[k] * t;
            }
            if (Behind(p)) { pieces[k] = 0; continue; }
            px[k] = Screen(p).DistanceTo(at);
        }
        // an axis counts once pulled past its start (more for upwards); while one is active, another must be pulled
        // further and pass clearly closer to the cursor to take over, so small hand movements keep the row as it is
        float Start(int k) => steps[k].Normalized().Z is var up && Mathf.Abs(up) > 0.7f ? ZoopStartUp : ZoopStart;
        bool active = _zoopAxis >= 0 && Mathf.Abs(pieces[_zoopAxis]) >= Start(_zoopAxis) - ZoopStepKeep;
        int best = -1;
        for (int k = 0; k < 3; k++)
        {
            if (Mathf.Abs(pieces[k]) < (active && k != _zoopAxis ? Mathf.Max(ZoopSwitchPull, Start(k)) : Start(k))) continue;
            if (best < 0 || px[k] < px[best]) best = k;
        }
        if (active && (best < 0 || px[_zoopAxis] <= px[best] + ZoopSwitchPx)) best = _zoopAxis;
        if (best != _zoopAxis) _zoopCount = 0;
        _zoopAxis = best;
        int n = 0;
        if (best >= 0)
        {
            float pull = Mathf.Abs(pieces[best]);
            // the first copy at the axis's start pull, then one more each time the pull is 10% into the next piece
            int raw = pull < Start(best) ? 0 : Mathf.Max(1, (int)Mathf.Floor(pull - 0.1f));
            int keep = Mathf.Abs(_zoopCount);
            // hold the current count until the pull is clearly past the next (or previous) step
            if (Mathf.Sign(pieces[best]) == Mathf.Sign(_zoopCount) && keep > 0 && Mathf.Abs(raw - keep) == 1)
            {
                float edge = raw > keep ? keep + 1.1f : keep == 1 ? Start(best) : keep + 0.1f;   // the pull where raw changed
                if (Mathf.Abs(pull - edge) < ZoopStepKeep) raw = keep;
            }
            // looking along an axis (a wall's thin depth seen from its broad side) a few pixels cover metres of ground:
            // never more pieces than the cursor has moved on screen allows
            if (!Behind(s.Position)) raw = Mathf.Min(raw, (int)(Screen(s.Position).DistanceTo(at) / ZoopPxPerPiece));
            n = Mathf.Clamp((int)Mathf.Sign(pieces[best]) * Mathf.Max(raw, 0), -19, 19);
        }
        _zoopCount = n;
        _zoopRow = new List<PlacedObject>();
        for (int i = 0; i <= Mathf.Abs(n); i++)
        {
            var c = s.Clone();
            c.Position = s.Position + steps[Math.Max(best, 0)] * (n < 0 ? -i : i);
            _zoopRow.Add(c);
        }
        _objects.ShowGhosts(_zoopRow, true);
        string dir = best switch { 0 => "along its width", 1 => "along its depth", 2 => "upwards", _ => "" };
        _placeHint = _zoopRow.Count > 1 ? $"Zoop: {_zoopRow.Count} pieces {dir}, let go to place" : "Pull along the width, the depth or up for a row, or let go for one";
    }

    /// <summary>Where along the line p + t·u (t in units of u) the ray from + s·dir passes closest, for s &gt; 0;
    /// null when the two are nearly parallel or the closest point lies behind the ray's start.</summary>
    static float? RayLineParam(Vector3 from, Vector3 dir, Vector3 p, Vector3 u)
    {
        var w0 = from - p;
        float a = dir.Dot(dir), b = dir.Dot(u), c = u.Dot(u), d = dir.Dot(w0), e = u.Dot(w0);
        float denom = a * c - b * b;
        if (c < 1e-3f || denom < 1e-4f * a * c) return null;
        float sRay = (b * e - c * d) / denom;
        if (sRay <= 0) return null;
        return (a * e - b * d) / denom;
    }

    void EndZoop()
    {
        if (_zoopStart == null) return;
        var row = _zoopRow ?? new List<PlacedObject>();
        _zoopStart = null; _zoopRow = null;
        if (row.Count == 0) return;
        Remember();
        _objects.Objects.AddRange(row.Select(o => o.Clone()));
        _objects.Rebuild();
        ShowStatus(row.Count > 1 ? $"Placed {row.Count} pieces in a row." : "");
        ObjectsChanged();
    }
}

/// <summary>
/// Goal areas: a pillar in the middle of a selected goal and a plane at its target water depth; drag
/// the plane's handle up and down to set TargetHeight. Placed on dirt, a goal's bottom clears the highest dirt under it.
/// </summary>
public partial class EditorScreen
{
    Vector2? _goalHandleScreen;
    bool _goalHot, _goalDrag;
    double _goalStartTarget;
    Vector2 _goalAcc, _goalDragDir;

    PlacedObject GoalSelected => _objects.Selected.Count == 1 && _objects.Selected.First().Prefab?.Kind == PrefabKind.Goal ? _objects.Selected.First() : null;
    static double TargetOf(PlacedObject g) => g.Settings != null && g.Settings.TryGetValue("TargetHeight", out var t) ? t : 5;
    /// <summary>The middle of the goal box's bottom face (the box is lifted by Raise above its pivot).</summary>
    static Vector3 BoxBottom(PlacedObject g) => g.Position + new Vector3(0, 0, (float)RaiseOf(g));

    static double RaiseOf(PlacedObject g) => g.Settings != null && g.Settings.TryGetValue("Raise", out var r) ? r : 30;

    /// <summary>Drawn into the gizmo mesh as its own surface.</summary>
    void DrawGoalTarget()
    {
        _goalHandleScreen = null;
        var g = GoalSelected;
        if (g == null || _tool is Tool.Place or Tool.Water || ToolMenusOpen || Behind(g.Position)) { _goalHot = false; return; }
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        // inside the goal box (the plane showed below the box): measured from the box's bottom
        var basePos = BoxBottom(g);
        float top = g.Size.Z;
        var level = basePos + new Vector3(0, 0, (float)Math.Min(TargetOf(g), g.Size.Z));
        float wpp = WorldPerPixel(G(basePos));
        var cam = _camera.GlobalPosition;
        // the pillar, from the ground to the top of the goal box
        Line(G(basePos), G(basePos + new Vector3(0, 0, top)), 4 * wpp, new Color(1, 1, 1, 0.9f), cam);
        // the target plane over the goal's footprint
        var (ax, ay, _) = g.UnrealAxes();
        float hx = g.Size.X / 2, hy = g.Size.Y / 2;
        var c0 = G(level - ax * hx - ay * hy); var c1 = G(level + ax * hx - ay * hy); var c2 = G(level + ax * hx + ay * hy); var c3 = G(level - ax * hx + ay * hy);
        var plane = new Color(1f, 0.85f, 0.25f, _goalHot || _goalDrag ? 0.45f : 0.28f);
        Tri(c0, c1, c2, plane); Tri(c0, c2, c3, plane);
        var rim = new Color(1f, 0.85f, 0.25f, 0.95f);
        Line(c0, c1, 3 * wpp, rim, cam); Line(c1, c2, 3 * wpp, rim, cam); Line(c2, c3, 3 * wpp, rim, cam); Line(c3, c0, 3 * wpp, rim, cam);
        // the handle where the plane meets the pillar
        Cube(G(level), 9 * wpp * (_goalHot || _goalDrag ? 1.4f : 1f), _goalHot || _goalDrag ? HotColor : new Color(1f, 0.85f, 0.25f));
        _gizmoMesh.SurfaceEnd();
        _goalHandleScreen = Screen(level);
        if (!_goalDrag) _goalHot = AimPoint().DistanceTo(_goalHandleScreen.Value) < 18;
    }

    /// <summary>Water tool (product owner 2026-12-15): a circle around the snapped point (the spike a sweep starts from:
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
        {   // Pool, the basin found (PO 2026-12-19): a blue circle on the water's surface in the middle of the basin
            var m = new Vector3((pv.Middle.X + 0.5f) * vox, (pv.Middle.Y + 0.5f) * vox, (float)pv.Level + 2);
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
        else if (_waterPool && GroundPoint(AimPoint()) is Vector3 pp)
        {   // Pool (PO): only a blue circle floating where the water's surface would be
            var p = SnapPoint(pp, v);
            p.Z = (float)(WaterStartGround(v) + _waterDepth);
            p.Z += 2;
            if (!Behind(p))
            {   // a filled dark blue disc, 18 cm across (PO)
                var col = new Color(0.05f, 0.15f, 0.55f, 0.95f);
                for (int i = 0; i < 32; i++)
                {
                    float t0 = i * Mathf.Tau / 32, t1 = (i + 1) * Mathf.Tau / 32;
                    Tri(G(p), G(p + new Vector3(Mathf.Cos(t0), Mathf.Sin(t0), 0) * 18), G(p + new Vector3(Mathf.Cos(t1), Mathf.Sin(t1), 0) * 18), col);
                }
            }
        }
        else if (GroundPoint(AimPoint()) is Vector3 gp)
        {
            var p = SnapPoint(gp, v);
            Circle(p, red);
            Level(p, WaterStartGround(v) + _waterDepth);
        }
        _gizmoMesh.SurfaceEnd();
    }

    bool StartGoalDrag()
    {
        if (!_goalHot || GoalSelected is not PlacedObject g) return false;
        Remember();
        _goalDrag = true;
        _goalAcc = Vector2.Zero;
        _goalStartTarget = TargetOf(g);
        var level = BoxBottom(g) + new Vector3(0, 0, (float)_goalStartTarget);
        _goalDragDir = (Screen(level + new Vector3(0, 0, 100)) - Screen(level)) / 100;   // pixels per cm upwards
        _camera.InputEnabled = false;
        return true;
    }

    void FeedGoalDrag(Vector2 relative)
    {
        var g = GoalSelected;
        if (g == null) return;
        _goalAcc += relative;
        float dl = _goalDragDir.LengthSquared();
        if (dl < 1e-6f) return;
        double t = _goalStartTarget + _goalAcc.Dot(_goalDragDir) / dl;
        if (_snap) t = Math.Round(t / 5) * 5;
        t = Math.Clamp(t, 0, g.Size.Z);   // the plane stays inside the box
        g.Settings ??= new();
        g.Settings["TargetHeight"] = t;
        _crosshair.Hint = $"Goal: drain the water down to {t:0} cm";
        SyncGoalField(t);
    }

    void EndGoalDrag()
    {
        _goalDrag = false;
        _camera.InputEnabled = !ToolMenusOpen;
        UpdateProps();
        ObjectsChanged();
    }

    void SyncGoalField(double t)
    {
        foreach (var n in _props.FindChildren("*", "SpinBox", true, false))
            if (n is SpinBox sb && sb.TooltipText == Prefabs.SettingHint("TargetHeight")) sb.SetValueNoSignal(t);
    }

    /// <summary>A goal placed on dirt: its bottom goes above the highest dirt under its footprint, plus the dirt lift the
    /// game adds (on a mound the box sank into the dirt).</summary>
    void LiftGoalOverDirt(PlacedObject g)
    {
        var (ax, ay, _) = g.UnrealAxes();
        float hx = g.Size.X / 2, hy = g.Size.Y / 2;
        double high = double.MinValue;
        for (float u = -1; u <= 1.001f; u += 0.25f)
        for (float v = -1; v <= 1.001f; v += 0.25f)
        {
            var p = g.Position + ax * (u * hx) + ay * (v * hy);
            high = Math.Max(high, _dirt.SurfaceUu((int)Math.Floor(p.X / Formats.GameUnits.Voxel), (int)Math.Floor(p.Y / Formats.GameUnits.Voxel)));
        }
        double bottom = high + Formats.GameUnits.DirtLift * Formats.GameUnits.Voxel + 5;   // 5 cm over the game's dirt
        if (g.Position.Z < bottom) g.Position = g.Position with { Z = (float)bottom };
    }
}

/// <summary>A small picture of a dirt mode for the strip: a flat slab, a ball, a row of columns.</summary>
public partial class DirtModeIcon : Control
{
    public int Kind;   // 0 area, 1 ball, 2 columns
    public override void _Draw()
    {
        var s = Size; var soil = new Color(0.55f, 0.4f, 0.28f); var dark = soil.Darkened(0.3f);
        switch (Kind)
        {
            case 1:
                DrawCircle(new Vector2(s.X / 2, s.Y * 0.55f), s.Y * 0.38f, soil);
                break;
            case 3:   // blob: a ball sitting on the ground line
                DrawRect(new Rect2(s.X * 0.08f, s.Y * 0.8f, s.X * 0.84f, s.Y * 0.08f), dark);
                DrawCircle(new Vector2(s.X / 2, s.Y * 0.5f), s.Y * 0.3f, soil);
                break;
            case 2:
                for (int i = 0; i < 4; i++) DrawRect(new Rect2(s.X * (0.14f + i * 0.19f), s.Y * (0.2f + (i % 2) * 0.12f), s.X * 0.14f, s.Y * (0.7f - (i % 2) * 0.12f)), i % 2 == 0 ? soil : dark);
                break;
            default:
                DrawRect(new Rect2(s.X * 0.08f, s.Y * 0.5f, s.X * 0.84f, s.Y * 0.35f), soil);
                DrawRect(new Rect2(s.X * 0.08f, s.Y * 0.5f, s.X * 0.84f, s.Y * 0.08f), soil.Lightened(0.2f));
                break;
        }
    }
}
