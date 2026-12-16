using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// 9 object midpoints: a small cross in the object's own axis colours (red X, green Y, blue Z) at every object's visual
/// centre (Position + TurnedOffset), about 14 px on screen, drawn on top; faint, full strength for the hovered and selected
/// objects. Hovered/selected objects whose pivot (the game actor's location) lies more than 1 cm from the centre also get
/// a small ring at the pivot, joined to the centre by a thin line. Within 30 m, fading out. F4 toggles; default on.
/// Rebuilt every frame from the transforms, so moving, turning, scaling and undo keep it right. Editor-only layer.
/// </summary>
public partial class EditorScreen
{
    const float MidpointRangeM = 30, MidpointFadeM = 8, MidpointPx = 14;
    static readonly Color PivotColor = new(1f, 0.85f, 0.2f);

    public bool MidpointsOn = true;   // F4
    ImmediateMesh _midMesh;
    MeshInstance3D _midNode;

    void ToggleMidpoints()
    {
        MidpointsOn = !MidpointsOn;
        ShowStatus(MidpointsOn ? "Object midpoints on: a cross at each object's centre, a yellow ring at its pivot when apart   (F4)"
                               : "Object midpoints off   (F4)");
        UpdateKeymap();
    }

    void UpdateMidpoints()
    {
        if (_midNode == null)
        {
            _midMesh = new ImmediateMesh();
            _midNode = new MeshInstance3D
            {
                Name = "Midpoints", Mesh = _midMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 90,
                    DisableFog = true, DisableReceiveShadows = true, VertexColorIsSrgb = true,
                },
            };
            AddChild(_midNode);
        }
        _midMesh.ClearSurfaces();
        if (!MidpointsOn || _camera == null || ToolMenusOpen) return;
        var cam = _camera.GlobalPosition;
        bool any = false;
        foreach (var o in _objects.Objects)
        {
            bool strong = o == _objects.Hovered || _objects.Selected.Contains(o);
            var centre = o.Position + o.TurnedOffset();
            var gc = G(centre);
            float dist = gc.DistanceTo(cam);
            if (dist > MidpointRangeM || _camera.IsPositionBehind(gc)) continue;
            float fade = Mathf.Clamp((MidpointRangeM - dist) / MidpointFadeM, 0, 1);
            float alpha = (strong ? 1f : 0.6f) * fade;
            if (o.Hidden && !strong) alpha *= 0.5f;
            if (alpha < 0.02f) continue;
            if (!any) { _midMesh.SurfaceBegin(Mesh.PrimitiveType.Lines); any = true; }
            float arm = MidpointPx * WorldPerPixel(gc) / 2;
            var (ax, ay, az) = o.UnrealAxes();
            Vector3[] axes = { GDir(ax).Normalized(), GDir(ay).Normalized(), GDir(az).Normalized() };
            for (int i = 0; i < 3; i++)
            {
                var col = AxisColors[i] with { A = alpha };
                _midMesh.SurfaceSetColor(col); _midMesh.SurfaceAddVertex(gc - axes[i] * arm);
                _midMesh.SurfaceSetColor(col); _midMesh.SurfaceAddVertex(gc + axes[i] * arm);
            }
            if (!strong || o.TurnedOffset().Length() < 1) continue;
            // pivot: a ring facing the camera, and a thin line to the centre
            var gp = G(o.Position);
            var pc = PivotColor with { A = fade };
            _midMesh.SurfaceSetColor(pc); _midMesh.SurfaceAddVertex(gp);
            _midMesh.SurfaceSetColor(pc with { A = fade * 0.6f }); _midMesh.SurfaceAddVertex(gc);
            float r = 5 * WorldPerPixel(gp);
            var right = _camera.GlobalBasis.X; var up = _camera.GlobalBasis.Y;
            const int n = 16;
            for (int k = 0; k < n; k++)
            {
                float a0 = k * Mathf.Tau / n, a1 = (k + 1) * Mathf.Tau / n;
                _midMesh.SurfaceSetColor(pc); _midMesh.SurfaceAddVertex(gp + (right * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * r);
                _midMesh.SurfaceSetColor(pc); _midMesh.SurfaceAddVertex(gp + (right * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * r);
            }
        }
        if (any) _midMesh.SurfaceEnd();
    }
}
