using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// PO round 2: while placing, the object under the crosshair shows where a held object can go: a small dot on its top,
/// on the middle of each top edge and at the foot of each side. The dot the ghost took is larger, with its name to the
/// right ("on top", "top edge", "beside"). Editor-only, drawn on top, rebuilt every frame (at most nine dots).
/// </summary>
public partial class EditorScreen
{
    static readonly Color SnapDotColor = new(0.36f, 0.85f, 0.95f), SnapDotChosen = new(1f, 1f, 1f);
    ImmediateMesh _snapMesh;
    MeshInstance3D _snapNode;
    Label3D _snapLabel;

    /// <summary>The snap points of an object, Unreal: the top's middle, the middles of its top edges, the feet of its sides.</summary>
    static (Vector3 At, string Name)[] SnapPoints(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        var c = o.Position + o.TurnedOffset();
        var h = o.Size / 2;
        var top = c + az * h.Z; var foot = c - az * h.Z;
        return new[]
        {
            (top, "on top"),
            (top + ax * h.X, "top edge"), (top - ax * h.X, "top edge"), (top + ay * h.Y, "top edge"), (top - ay * h.Y, "top edge"),
            (foot + ax * h.X, "beside"), (foot - ax * h.X, "beside"), (foot + ay * h.Y, "beside"), (foot - ay * h.Y, "beside"),
            (c + ax * h.X, "middle"), (c - ax * h.X, "middle"), (c + ay * h.Y, "middle"), (c - ay * h.Y, "middle"),
        };
    }

    void UpdateSnapDots()
    {
        if (_snapNode == null)
        {
            _snapMesh = new ImmediateMesh();
            _snapNode = new MeshInstance3D
            {
                Name = "SnapDots", Mesh = _snapMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 91, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    DisableFog = true, DisableReceiveShadows = true, VertexColorIsSrgb = true,
                },
            };
            AddChild(_snapNode);
            _snapLabel = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0011f,
                FontSize = 22, OutlineSize = 8, Modulate = SnapDotChosen, OutlineModulate = new Color(0, 0, 0, 0.85f),
                HorizontalAlignment = HorizontalAlignment.Left, RenderPriority = 92, OutlineRenderPriority = 91,
                Layers = DirtAreas.EditorOnlyLayer, Visible = false,
            };
            AddChild(_snapLabel);
        }
        _snapMesh.ClearSurfaces();
        _snapLabel.Visible = false; _crosshair.KeepClear = default;
        if (_tool != Tool.Place || _ghost == null || _zoopStart != null || ToolMenusOpen || _camera == null) return;
        var target = PickObject(AimPoint());
        if (target == null || target.Prefab?.Kind == PrefabKind.Pak) return;
        var pts = SnapPoints(target);
        // the point the ghost took: the one nearest the ghost's foot (or its side's foot for "beside")
        var gc = _ghost.Position + _ghost.TurnedOffset();
        var gFoot = gc - _ghost.UnrealAxes().Z * (_ghost.Size.Z / 2);
        int chosen = -1; float best = float.MaxValue;
        float reach = Mathf.Max(_ghost.Size.X, Mathf.Max(_ghost.Size.Y, _ghost.Size.Z));
        for (int i = 0; i < pts.Length; i++)
        {
            float d = pts[i].At.DistanceTo(gFoot);
            if (d < best) { best = d; chosen = i; }
        }
        if (best > reach) chosen = -1;   // the ghost went elsewhere (the floor below a wall's middle is still "beside")
        if (chosen < 0 || _camera.IsPositionBehind(G(pts[chosen].At))) return;
        _snapMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < pts.Length; i++)
        {
            var p = G(pts[i].At);
            if (_camera.IsPositionBehind(p)) continue;
            bool on = i == chosen; if (!on) continue;   // (playtest 4: only the one it takes)
            float px = on ? 7 : 4.5f;
            MidDisc(p, px + 2, new Color(0, 0, 0, 0.75f), _snapMesh);
            MidDisc(p, px, on ? SnapDotChosen : SnapDotColor with { A = 0.9f }, _snapMesh);
        }
        _snapMesh.SurfaceEnd();
        var at = G(pts[chosen].At);
        _snapLabel.Text = pts[chosen].Name;
        _snapLabel.GlobalPosition = at + _camera.GlobalBasis.X * (14 * WorldPerPixel(at));   // its name to the right of the dot
        _snapLabel.Visible = true;
        var dot = Screen(pts[chosen].At) - _crosshair.GlobalPosition; var word = ThemeDB.FallbackFont.GetStringSize(_snapLabel.Text, HorizontalAlignment.Left, -1, 22);
        _crosshair.KeepClear = new Rect2(dot + new Vector2(-9, -word.Y / 2), new Vector2(26 + word.X, word.Y));
    }
}
