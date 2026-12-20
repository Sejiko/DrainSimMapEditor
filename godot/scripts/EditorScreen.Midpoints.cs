using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// 9 object midpoints: a yellow dot (dark rim, 9 px radius; lighter and larger when hovered or selected) at every object's visual
/// centre (pak models: only hovered or selected ones) (Position + TurnedOffset), constant screen size, drawn on top. Hovered/selected objects whose pivot (the game actor's location) lies more than 1 cm from the centre also get
/// a small orange ring at the pivot, joined to the centre by a thin line. Within 50 m, fading out. Always on (product owner: part of the default view, no key).
/// Rebuilt every frame from the transforms, so moving, turning, scaling and undo keep it right. Editor-only layer.
/// </summary>
public partial class EditorScreen
{
    const float MidpointRangeM = 50, MidpointFadeM = 8, MidpointDotPx = 9;
    static readonly Color MidpointColor = new(1f, 0.85f, 0.1f), MidpointStrong = new(1f, 0.95f, 0.45f);
    static readonly Color PivotColor = new(1f, 0.5f, 0.1f);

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

    /// <summary>A screen-facing disc of `px` pixels radius at p, as a triangle fan.</summary>
    void MidDisc(Vector3 p, float px, Color col)
    {
        float r = px * WorldPerPixel(p);
        var right = _camera.GlobalBasis.X * r; var up = _camera.GlobalBasis.Y * r;
        const int n = 16;
        for (int k = 0; k < n; k++)
        {
            float a0 = k * Mathf.Tau / n, a1 = (k + 1) * Mathf.Tau / n;
            _midMesh.SurfaceSetColor(col); _midMesh.SurfaceAddVertex(p);
            _midMesh.SurfaceSetColor(col); _midMesh.SurfaceAddVertex(p + right * Mathf.Cos(a0) + up * Mathf.Sin(a0));
            _midMesh.SurfaceSetColor(col); _midMesh.SurfaceAddVertex(p + right * Mathf.Cos(a1) + up * Mathf.Sin(a1));
        }
    }

    /// <summary>Off for comparison pictures (--shot-list).</summary>
    bool _noMidpoints;
    (bool, int, int, Transform3D, Vector2) _midKey;

    void UpdateMidpoints()
    {
        if (_noMidpoints) { if (_midNode != null) _midNode.Visible = false; return; }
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
        bool off = _camera == null || ToolMenusOpen
                   || _tool == Tool.Water && _waterPool && _waterStart == null && SelectedPool == null;   // Pool aiming: the circle only
        // the dots depend on the objects, the hover / selection and the view: unchanged, the mesh stays (it was built
        // again every frame, two discs per object in range)
        var key = (off, _objects.Version, _objects.Objects.Count, _camera?.GlobalTransform ?? default, GetViewport().GetVisibleRect().Size);
        if (key.Equals(_midKey)) return;
        _midKey = key;
        _midMesh.ClearSurfaces();
        if (off) return;
        var cam = _camera.GlobalPosition;
        bool any = false;
        foreach (var o in _objects.Objects)
        {
            bool strong = o == _objects.Hovered || _objects.Selected.Contains(o);
            // pak models: only when hovered or selected (an imported level brings thousands: rocks, plants, grass)
            if (!strong && o.Prefab?.Kind == PrefabKind.Pak) continue;
            var gc = G(o.Position + o.TurnedOffset());
            float dist = gc.DistanceTo(cam);
            if (dist > MidpointRangeM || _camera.IsPositionBehind(gc)) continue;
            float fade = Mathf.Clamp((MidpointRangeM - dist) / MidpointFadeM, 0, 1);
            float alpha = (strong ? 1f : 0.85f) * fade;
            if (o.Hidden && !strong) alpha *= 0.5f;
            if (alpha < 0.02f) continue;
            if (!any) { _midMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles); any = true; }
            float dot = strong ? MidpointDotPx + 2 : MidpointDotPx;
            MidDisc(gc, dot + 2.5f, new Color(0, 0, 0, alpha * 0.8f));   // dark rim
            MidDisc(gc, dot, (strong ? MidpointStrong : MidpointColor) with { A = alpha });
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
