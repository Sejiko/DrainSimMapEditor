using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// 9 object midpoints: a small cross in the object's own axis colours (red X, green Y, blue Z) at every object's visual
/// centre (Position + TurnedOffset), about 36 px on screen, 4 px thick with a dark outline, drawn on top; faint, full strength for the hovered and selected
/// objects. Hovered/selected objects whose pivot (the game actor's location) lies more than 1 cm from the centre also get
/// a small ring at the pivot, joined to the centre by a thin line. Within 40 m, fading out. Always on (product owner: part of the default view, no key).
/// Rebuilt every frame from the transforms, so moving, turning, scaling and undo keep it right. Editor-only layer.
/// </summary>
public partial class EditorScreen
{
    const float MidpointRangeM = 40, MidpointFadeM = 10, MidpointPx = 36, MidpointThickPx = 4;
    static readonly Color PivotColor = new(1f, 0.85f, 0.2f);

    ImmediateMesh _midMesh;
    MeshInstance3D _midNode;

    /// <summary>A thick screen-facing strip from a to b (`px` pixels wide at a), as two triangles.</summary>
    void MidStrip(Vector3 a, Vector3 b, float px, Color col)
    {
        var view = (a - _camera.GlobalPosition).Normalized();
        var side = (b - a).Cross(view);
        if (side.LengthSquared() < 1e-12f) return;
        side = side.Normalized() * px * WorldPerPixel(a) / 2;
        foreach (var v in new[] { a - side, a + side, b + side, a - side, b + side, b - side })
        { _midMesh.SurfaceSetColor(col); _midMesh.SurfaceAddVertex(v); }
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
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 90, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    DisableFog = true, DisableReceiveShadows = true, VertexColorIsSrgb = true,
                },
            };
            AddChild(_midNode);
        }
        _midMesh.ClearSurfaces();
        if (_camera == null || ToolMenusOpen) return;
        var cam = _camera.GlobalPosition;
        bool any = false;
        foreach (var o in _objects.Objects)
        {
            bool strong = o == _objects.Hovered || _objects.Selected.Contains(o);
            var gc = G(o.Position + o.TurnedOffset());
            float dist = gc.DistanceTo(cam);
            if (dist > MidpointRangeM || _camera.IsPositionBehind(gc)) continue;
            float fade = Mathf.Clamp((MidpointRangeM - dist) / MidpointFadeM, 0, 1);
            float alpha = (strong ? 1f : 0.75f) * fade;
            if (o.Hidden && !strong) alpha *= 0.5f;
            if (alpha < 0.02f) continue;
            if (!any) { _midMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles); any = true; }
            float arm = MidpointPx * WorldPerPixel(gc) / 2, thick = strong ? MidpointThickPx + 1 : MidpointThickPx;
            var (ax, ay, az) = o.UnrealAxes();
            Vector3[] axes = { GDir(ax).Normalized(), GDir(ay).Normalized(), GDir(az).Normalized() };
            for (int i = 0; i < 3; i++)
            {   // dark outline first, then the colour on top
                MidStrip(gc - axes[i] * arm * 1.08f, gc + axes[i] * arm * 1.08f, thick + 3, new Color(0, 0, 0, alpha * 0.7f));
            }
            for (int i = 0; i < 3; i++)
                MidStrip(gc - axes[i] * arm, gc + axes[i] * arm, thick, AxisColors[i] with { A = alpha });
            if (!strong || o.TurnedOffset().Length() < 1) continue;
            // pivot: a ring facing the camera, and a line to the centre
            var gp = G(o.Position);
            var pc = PivotColor with { A = fade };
            MidStrip(gp, gc, 2, pc with { A = fade * 0.7f });
            float r = 8 * WorldPerPixel(gp);
            var right = _camera.GlobalBasis.X; var up = _camera.GlobalBasis.Y;
            const int n = 20;
            for (int k = 0; k < n; k++)
            {
                float a0 = k * Mathf.Tau / n, a1 = (k + 1) * Mathf.Tau / n;
                MidStrip(gp + (right * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * r, gp + (right * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * r, 3, pc);
            }
        }
        if (any) _midMesh.SurfaceEnd();
    }
}
