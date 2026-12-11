using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Keys that may become rebindable; everything that reads them goes through here.</summary>
public static class EditorKeys
{
    /// <summary>Tap (press and let go alone) to cycle the axis of the Scale and Rotate tools.</summary>
    public static Key AxisToggle = Key.Ctrl;
    public static string AxisToggleName => AxisToggle.ToString();
}

/// <summary>
/// Direct handles:
/// - Gizmo for Move (X/Y/Z arrows), Rotate (yaw / pitch / roll rings) and Scale (X/Y/Z handles with cubes, a white centre
///   cube for all sides) at the selection, a constant size on screen. Aim at a handle, hold left and drag.
/// - Axis toggle: tap Ctrl in Scale (all / X / Y / Z) and Rotate (yaw / pitch / roll); the wheel and the handles follow it.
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
    ulong _axisKeyDownMs;
    bool _axisKeyClean;
    static readonly string[] ScaleAxisNames = { "all sides", "X (length)", "Y (width)", "Z (height)" };
    static readonly string[] RotateAxisNames = { "yaw (turn)", "pitch (tilt)", "roll" };

    /// <summary>Watch for a lone tap of the axis key (Ctrl): pressed and let go quickly with nothing else in between.</summary>
    void WatchAxisKey(InputEvent e)
    {
        if (e is InputEventKey { Echo: false } k)
        {
            if (k.Keycode == EditorKeys.AxisToggle)
            {
                if (k.Pressed) { _axisKeyDownMs = Time.GetTicksMsec(); _axisKeyClean = true; }
                else if (_axisKeyClean && Time.GetTicksMsec() - _axisKeyDownMs < 350) CycleAxis();
                if (!k.Pressed) _axisKeyClean = false;
            }
            else if (k.Pressed) _axisKeyClean = false;
        }
        else if (e is InputEventMouseButton { Pressed: true }) _axisKeyClean = false;
    }

    void CycleAxis()
    {
        if (_tool == Tool.Scale) { _scaleAxis = (_scaleAxis + 1) % 4; ShowStatus($"Scale axis: {ScaleAxisNames[_scaleAxis]}  ({EditorKeys.AxisToggleName} changes it)"); }
        else if (_tool == Tool.Rotate) { _rotateAxis = (_rotateAxis + 1) % 3; ShowStatus($"Rotate axis: {RotateAxisNames[_rotateAxis]}  ({EditorKeys.AxisToggleName} changes it)"); }
        else return;
        UpdateToolLabel();
        UpdateKeymap();
    }

    /// <summary>Tool name with the axis for Scale and Rotate.</summary>
    void UpdateToolLabel()
    {
        if (_tool == Tool.Scale) _toolLabel.Text = $"Tool: Scale   ·   {ScaleAxisNames[_scaleAxis]}";
        else if (_tool == Tool.Rotate) _toolLabel.Text = $"Tool: Rotate   ·   {RotateAxisNames[_rotateAxis]}";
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

    Vector3 GizmoCentre()
    {
        var sel = _objects.Selected;
        var sum = Vector3.Zero;
        foreach (var o in sel) sum += o.Position + o.TurnedOffset();
        return sum / sel.Count;
    }

    /// <summary>Axis directions (Unreal) for the current tool: world X/Y/Z for Move, the object's own axes for Scale,
    /// the ring axes (world Z for yaw, own Y for pitch, own X for roll) for Rotate.</summary>
    Vector3[] GizmoAxes(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        return _tool switch
        {
            Tool.Move => new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) },
            Tool.Scale => new[] { ax, ay, az },
            _ => new[] { new Vector3(0, 0, 1), ay, ax },   // yaw, pitch, roll
        };
    }

    void UpdateGizmo()
    {
        _gizmoMesh.ClearSurfaces();
        _handles.Clear();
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
        bool show = GizmoTool && o != null && !_moving && !ToolMenusOpen && !_escMenu.Visible && !FinishOpen && !MapSettingsOpen;
        if (!show) { _hotHandle = -1; return; }
        var c = GizmoCentre();
        if (Behind(c)) { _hotHandle = -1; return; }
        var gc = G(c);
        float wpp = WorldPerPixel(gc);
        float len = 95 * wpp * 100;                      // uu
        var axes = GizmoAxes(o);
        var aim = AimPoint();
        var camPos = _camera.GlobalPosition;

        // screen-space handles for picking
        if (_tool == Tool.Rotate)
            for (int k = 0; k < 3; k++)
            {
                var (u, v) = Perp(axes[k]);
                var pts = new Vector2[49];
                for (int i = 0; i <= 48; i++) { float t = i * Mathf.Tau / 48; pts[i] = Screen(c + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * len * 0.85f); }
                _handles.Add(new Handle(k, pts, true));
            }
        else
        {
            for (int k = 0; k < 3; k++) _handles.Add(new Handle(k, new[] { Screen(c), Screen(c + axes[k] * len) }, false));
            if (_tool == Tool.Scale) _handles.Add(new Handle(3, new[] { Screen(c) }, false));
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
            var col = hot ? HotColor : AxisColors[ci] with { A = locked ? 0.3f : 0.95f };
            var dir = GDir(axes[k]).Normalized();
            if (_tool == Tool.Rotate)
            {
                var (u, v) = Perp(axes[k]);
                Vector3 prev = default;
                for (int i = 0; i <= 48; i++)
                {
                    float t = i * Mathf.Tau / 48;
                    var p = gc + GDir(u * Mathf.Cos(t) + v * Mathf.Sin(t)).Normalized() * len / 100 * 0.85f;
                    if (i > 0) Line(prev, p, thick * (hot ? 1.6f : 1f), col, camPos);
                    prev = p;
                }
                continue;
            }
            var tip = gc + dir * len / 100;
            Line(gc, tip, thick * (hot ? 1.6f : 1f), col, camPos);
            if (_tool == Tool.Move) Cone(tip, dir, 9 * wpp, 22 * wpp, col);
            else Cube(tip, 7 * wpp * (hot ? 1.4f : 1f), col);
        }
        if (_tool == Tool.Scale)
        {
            bool hot = (GizmoDragging ? _dragHandle : _hotHandle) == 3;
            Cube(gc, 8 * wpp * (hot ? 1.4f : 1f), hot ? HotColor : AxisColors[3] with { A = _scaleAxis == 0 ? 0.95f : 0.4f });
        }
        _gizmoMesh.SurfaceEnd();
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
            if (h.Screen.Length == 1) d = aim.DistanceTo(h.Screen[0]) - 4;   // centre cube: a bit easier to hit
            else for (int j = 0; j + 1 < h.Screen.Length; j++) d = Mathf.Min(d, SegDist(aim, h.Screen[j], h.Screen[j + 1]));
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    static float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-4f ? 0 : Mathf.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0, 1);
        return p.DistanceTo(a + ab * t);
    }

    void Line(Vector3 a, Vector3 b, float w, Color col, Vector3 cam)
    {
        var side = (b - a).Cross(cam - a).Normalized() * (w / 2);
        Tri(a - side, a + side, b + side, col); Tri(a - side, b + side, b - side, col);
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
        if (!GizmoTool || _hotHandle < 0 || GizmoPrimary is not PlacedObject o) return false;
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
            float t = bestI * Mathf.Tau / 48, r = (h.Screen.Length > 0 ? 1 : 0) * 95 * WorldPerPixel(G(c)) * 100 * 0.85f;
            var p = c + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * r;
            var test = o.Clone();
            Turn(test, h.Axis, 1);
            var (ax0, ay0, az0) = o.UnrealAxes();
            var (ax1, ay1, az1) = test.UnrealAxes();
            var rel = p - o.Position;
            var p1 = o.Position + ax1 * rel.Dot(ax0) + ay1 * rel.Dot(ay0) + az1 * rel.Dot(az0);
            _dragDir = Screen(p1) - Screen(p);   // pixels for +1 degree
        }
        else if (h.Axis == 3) _dragDir = new Vector2(1, -1).Normalized();
        else
        {
            _dragAxis = axes[h.Axis].Normalized();
            _dragDir = (Screen(c + _dragAxis * 100) - Screen(c)) / 100;   // pixels per uu along the axis
        }
        _camera.InputEnabled = false;
        return true;
    }

    static void Turn(PlacedObject o, int axis, float deg)
    {
        if (axis == 0) o.Yaw = Wrap(o.Yaw + deg);
        else if (axis == 1) o.Pitch = Wrap(o.Pitch + deg);
        else o.Roll = Wrap(o.Roll + deg);
    }

    void FeedGizmoDrag(Vector2 relative)
    {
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
                    float m = _snap ? Mathf.Snapped(amount, OnWaterGridShape(o) ? WaterGrid : 50) : amount;
                    o.Position = s.Pos + _dragAxis * m;
                    AlignToWaterGrid(o, size: false);
                    break;
                case Tool.Rotate:
                    o.Yaw = s.Yaw; o.Pitch = s.Pitch; o.Roll = s.Roll;
                    Turn(o, h.Axis, _snap ? Mathf.Snapped(amount, AngleStep) : amount);
                    break;
                case Tool.Scale when o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game or PrefabKind.Goal:
                    if (h.Axis == 3)
                    {
                        float f = Mathf.Exp(_dragAcc.Dot(_dragDir) / 250f);
                        o.Size = (s.Size * f).Clamp(new Vector3(5, 5, 5), new Vector3(20000, 20000, 20000));
                    }
                    else
                    {
                        float d = 2 * amount;   // the handle sits at the centre: the size grows on both sides
                        var sz = s.Size;
                        float v = Mathf.Clamp(sz[h.Axis] + d, 5, 20000);
                        if (_snap) v = Mathf.Max(5, Mathf.Snapped(v, 10));
                        sz[h.Axis] = v;
                        o.Size = sz;
                        if (h.Axis < 2) AlignToWaterGrid(o, size: true);   // width / length in whole water-grid steps
                    }
                    break;
            }
            _objects.Refresh(o);
        }
        _crosshair.Hint = _tool switch
        {
            Tool.Move => $"{amount / 100:+0.00;-0.00} m",
            Tool.Rotate => $"{(_snap ? Mathf.Snapped(amount, AngleStep) : amount):+0;-0}°",
            _ => GizmoPrimary is PlacedObject p ? $"{p.Size.X / 100:0.00} x {p.Size.Y / 100:0.00} x {p.Size.Z / 100:0.00} m" : "",
        };
    }

    void EndGizmoDrag()
    {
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
            _waterHowTo.AnchorLeft = _waterHowTo.AnchorRight = 0.5f;
            _waterHowTo.AnchorTop = _waterHowTo.AnchorBottom = 1;
            _waterHowTo.GrowHorizontal = Control.GrowDirection.Both;
            _waterHowTo.GrowVertical = Control.GrowDirection.Begin;
            _waterHowTo.OffsetBottom = -112;
            _hud.AddChild(_waterHowTo);
        }
        _waterHowTo.Visible = _tool == Tool.Water;
        _waterHowTo.Depth = _waterDepth;
        _waterHowTo.QueueRedraw();
        _paintStrip.Visible = _tool == Tool.Paint;
        if (!_paintStrip.Visible) return;
        foreach (var c in _paintStrip.GetChildren()) c.QueueFree();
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
        if (SnapToCorner(ghost, target, aimUu)) return true;
        // upright pieces: measure across the ground, so aiming anywhere up a wall's end works (only the top edge counted,
        // so after a corner the next wall would not line up)
        var (_, _, tz0) = target.UnrealAxes();
        var aimMeasure = tz0.Z > 0.995f ? aimUu with { Z = target.Position.Z + target.Size.Z / 2 } : aimUu;
        var edge = TopEdges(target).OrderBy(e => DistToEdge(aimMeasure, e)).First();
        // only near the edge: at most a quarter of the piece across it (80 cm max), so aiming at the middle of a top stacks
        var (tax, _, _) = target.UnrealAxes();
        float across = Mathf.Abs(edge.Out.Dot(tax)) > 0.7f ? target.Size.X : target.Size.Y;
        if (DistToEdge(aimMeasure, edge) > Mathf.Min(80, across * 0.25f)) return false;
        if (target.PrefabId == ghost.PrefabId) { ghost.Yaw = target.Yaw; ghost.Pitch = target.Pitch; ghost.Roll = target.Roll; }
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
    int _zoopAxis;   // 0 not yet, 1 along X, 2 along Y

    bool CanZoop => _template != null && IsPiece(_template);

    void StartZoop()
    {
        if (_ghost == null) { ShowStatus("Aim at the ground to place it."); return; }
        _zoopStart = _ghost.Clone();
        _zoopAxis = 0;
        _zoopRow = new List<PlacedObject> { _zoopStart.Clone() };
    }

    /// <summary>The row from the press point towards the crosshair: along the piece's length (X) or width (Y), whichever
    /// the pull follows more; each copy one piece further (ramps climb).</summary>
    void UpdateZoop()
    {
        if (_zoopStart == null) return;
        var s = _zoopStart;
        if (SurfaceAt(AimPoint()) is not Vector3 hit) return;
        var (ax, ay, _) = s.UnrealAxes();
        var pull = hit - s.Position; pull.Z = 0;
        Vector3 Flat(Vector3 v) => new Vector3(v.X, v.Y, 0);
        float px = Flat(ax).Length() > 0.1f ? pull.Dot(Flat(ax).Normalized()) / (s.Size.X * Flat(ax).Length()) : 0;
        float py = Flat(ay).Length() > 0.1f ? pull.Dot(Flat(ay).Normalized()) / (s.Size.Y * Flat(ay).Length()) : 0;
        // a copy only once the pull reaches 60% of the next piece; the direction locks with the first copy
        if (_zoopAxis == 0 && Mathf.Max(Mathf.Abs(px), Mathf.Abs(py)) >= 1.1f && !(s.Size.Y < s.Size.X * 0.6f || Mathf.Abs(s.Pitch) > 1 || Mathf.Abs(s.Roll) > 1))
            _zoopAxis = Mathf.Abs(px) >= Mathf.Abs(py) ? 1 : 2;
        // walls and other long pieces, and tilted ramps, only go along their length (pulling forward made a stack of
        // thin wall copies); square pieces (floors, blocks) go either way
        bool lengthOnly = s.Size.Y < s.Size.X * 0.6f || Mathf.Abs(s.Pitch) > 1 || Mathf.Abs(s.Roll) > 1;
        if (lengthOnly && _zoopAxis == 0 && Mathf.Abs(px) >= 1.1f) _zoopAxis = 1;
        if (lengthOnly && _zoopAxis == 2) _zoopAxis = 1;
        bool alongX = _zoopAxis != 2;
        float pv = alongX ? px : py;
        int n = Mathf.Clamp((int)(Mathf.Sign(pv) * Mathf.Max(0, Mathf.Floor(Mathf.Abs(pv) - 0.1f))), -19, 19);   // copy i spans i-0.5..i+0.5: added at i+0.1
        if (_zoopAxis == 0) n = 0;
        var step = alongX ? ax * s.Size.X : ay * s.Size.Y;
        _zoopRow = new List<PlacedObject>();
        for (int i = 0; i <= Mathf.Abs(n); i++)
        {
            var c = s.Clone();
            c.Position = s.Position + step * (n < 0 ? -i : i);
            _zoopRow.Add(c);
        }
        _objects.ShowGhosts(_zoopRow, true);
        _placeHint = _zoopRow.Count > 1 ? $"Zoop: {_zoopRow.Count} pieces, let go to place" : "Pull further for a row, or let go for one";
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

    /// <summary>Water tool: a marker where the water starts from: a ring on the aimed column and a
    /// stick up to the water level; while sweeping, the start corner too.</summary>
    void DrawWaterAim()
    {
        if (_tool != Tool.Water || ToolMenusOpen || GroundVoxel(AimPoint()) is not Vector2I v) return;
        float vox = (float)Formats.GameUnits.Voxel;
        void Marker(Vector2I c, Color col, float size)
        {
            double ground = _dirt.SurfaceUu(c.X, c.Y);
            var p = new Vector3((c.X + 0.5f) * vox, (c.Y + 0.5f) * vox, (float)ground + 2);
            if (Behind(p)) return;
            float wpp = WorldPerPixel(G(p));
            var cam = _camera.GlobalPosition;
            Vector3 prev = default;
            for (int i = 0; i <= 32; i++)
            {
                float t = i * Mathf.Tau / 32;
                var q = G(p + new Vector3(Mathf.Cos(t), Mathf.Sin(t), 0) * size);
                if (i > 0) Line(prev, q, 4 * wpp, col, cam);
                prev = q;
            }
            Line(G(p), G(p + new Vector3(0, 0, (float)_waterDepth)), 4 * wpp, col, cam);
            Cube(G(p + new Vector3(0, 0, (float)_waterDepth)), 5 * wpp, col);
        }
        Vector3 Spot(Vector2I c) => new((c.X + 0.5f) * vox, (c.Y + 0.5f) * vox, (float)_dirt.SurfaceUu(c.X, c.Y) + 2);
        if (Behind(Spot(v))) return;   // (an empty surface is an error)
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        var blue = new Color(0.35f, 0.75f, 1f, 0.95f);
        if (_waterStart is Vector2I s0)
        {
            Marker(s0, HotColor, 40);
            var r = WaterReach(AimPoint());   // the box corner: the cursor, 5 m ahead
            var rp = new Vector3(r.X * 100, r.Z * 100, r.Y * 100);
            if (!Behind(rp)) Cube(G(rp), 8 * WorldPerPixel(G(rp)), blue);
        }
        else Marker(v, _fillLeaks ? new Color(0.95f, 0.35f, 0.3f) : blue, 40);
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
