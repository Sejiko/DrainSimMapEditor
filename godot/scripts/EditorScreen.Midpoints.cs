using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// 9 object midpoints (round 2, finding 3: only near the cursor, within a circle of a fifth of the screen height round
/// the aim point, fading towards its rim; the ones nearest the cursor get a name tag to their right): a yellow dot (dark rim, 9 px radius; lighter and larger when hovered or selected) at every object's visual
/// centre (pak models: only hovered or selected ones) (Position + TurnedOffset), constant screen size, drawn on top.
/// A goal's centre shows up to 50 m away wherever the cursor is, with an orange ring around it (playtest 6). Within 20 m of the camera (selected: 50 m), fading out. Always on (product owner: part of the default view, no key).
/// Rebuilt every frame from the transforms, so moving, turning, scaling and undo keep it right. Editor-only layer.
/// </summary>
public partial class EditorScreen
{
    /// <summary>Dots show up to MidpointNearM from the camera (fading over the last MidpointFadeM); selected objects keep
    /// theirs up to MidpointRangeM (PO round 2: far dots only cluttered the view).</summary>
    const float MidpointRangeM = 50, MidpointNearM = 20, MidpointFadeM = 5, MidpointDotPx = 6;
    static readonly Color MidpointColor = new(1f, 0.85f, 0.1f), MidpointStrong = new(1f, 0.95f, 0.45f);
    static readonly Color GoalColor = new(1f, 0.5f, 0.1f);

    (int, int) _domesFor = (-1, -1);   // the objects and dirt the storm drains' domes were last set for
    ImmediateMesh _midMesh;
    MeshInstance3D _midNode;
    /// <summary>Name tags of the dots nearest the cursor (at most MidTagCount), drawn on the HUD.</summary>
    MidTags _midTags;
    const int MidTagCount = 5;
    /// <summary>The circle round the aim point in which dots show, as a share of the screen height.</summary>
    const float MidpointNearShare = 0.2f;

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
    void MidDisc(Vector3 p, float px, Color col, ImmediateMesh mesh = null)
    {
        mesh ??= _midMesh;
        float r = px * WorldPerPixel(p);
        var right = _camera.GlobalBasis.X * r; var up = _camera.GlobalBasis.Y * r;
        const int n = 16;
        for (int k = 0; k < n; k++)
        {
            float a0 = k * Mathf.Tau / n, a1 = (k + 1) * Mathf.Tau / n;
            mesh.SurfaceSetColor(col); mesh.SurfaceAddVertex(p);
            mesh.SurfaceSetColor(col); mesh.SurfaceAddVertex(p + right * Mathf.Cos(a0) + up * Mathf.Sin(a0));
            mesh.SurfaceSetColor(col); mesh.SurfaceAddVertex(p + right * Mathf.Cos(a1) + up * Mathf.Sin(a1));
        }
    }

    /// <summary>Off for comparison pictures (--shot-list).</summary>
    bool _noMidpoints;
    (bool, int, int, Transform3D, Vector2, Vector2) _midKey;

    void UpdateMidpoints()
    {
        if (_noMidpoints) { if (_midNode != null) _midNode.Visible = false; _midTags?.Set(null); return; }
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
        bool off = _camera == null || ToolMenusOpen || GizmoDragging   // dragging a handle: only what it changes (playtest 5)
                   || _tool == Tool.Water && _waterPool && _waterStart == null && SelectedPool == null;   // Pool aiming: the circle only
        // the dots depend on the objects, the hover / selection and the view: unchanged, the mesh stays (it was built
        // again every frame, two discs per object in range)
        var aim = AimPoint();
        var key = (off, _objects.Version, _objects.Objects.Count, _camera?.GlobalTransform ?? default, GetViewport().GetVisibleRect().Size, aim);
        if (_midTags != null && _crosshair != null) _midTags.Avoid = new[] { _crosshair.ChipsRect };   // the key list: tags step aside
        if (key.Equals(_midKey)) return;
        _midKey = key;
        _midMesh.ClearSurfaces();
        if (_midTags == null && _hud != null) { _midTags = new MidTags(); _hud.AddChild(_midTags); _hud.MoveChild(_midTags, 0); }
        _midTags?.Set(null);
        if (off) return;
        var cam = _camera.GlobalPosition;
        bool any = false;
        float nearPx = MidpointNearShare * GetViewport().GetVisibleRect().Size.Y;
        var tags = new System.Collections.Generic.List<(float D, Vector2 At, string Name, float A, string Detail)>();
        foreach (var o in _objects.Objects)
        {
            bool strong = o == _objects.Hovered || _objects.Selected.Contains(o), goal = o.Prefab?.Kind == PrefabKind.Goal;
            // pak models: only when hovered or selected (an imported level brings thousands: rocks, plants, grass)
            if (!strong && o.Prefab?.Kind == PrefabKind.Pak) continue;
            var gc = G(o.Position + o.TurnedOffset());
            float dist = gc.DistanceTo(cam);
            float range = goal || _objects.Selected.Contains(o) ? MidpointRangeM : MidpointNearM;
            if (dist > range || _camera.IsPositionBehind(gc)) continue;
            float fade = Mathf.Clamp((range - dist) / MidpointFadeM, 0, 1);
            var sp = _camera.UnprojectPosition(gc);
            float sd = sp.DistanceTo(aim);
            if (!strong && !goal && _tool == Tool.Place) continue;   // placing: only the snap point it takes (playtest 4)
            if (!strong && !goal)
            {   // near the cursor only: full inside 70 % of the circle, fading out to its rim
                if (sd > nearPx) continue;
                fade *= Mathf.Clamp((nearPx - sd) / (0.3f * nearPx), 0, 1);
            }
            float alpha = (strong ? 1f : 0.85f) * fade;
            if (o.Hidden && !strong) alpha *= 0.5f;
            if (alpha < 0.02f) continue;
            if (!any) { _midMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles); any = true; }
            float dot = strong ? MidpointDotPx + 2 : MidpointDotPx;
            MidDisc(gc, dot + 2f, new Color(0, 0, 0, alpha * 0.7f));   // dark rim
            MidDisc(gc, dot, (strong ? MidpointStrong : MidpointColor) with { A = alpha });
            if (o == _objects.Hovered)   // PO round 2: one tag, the aimed object's (a tag on every dot was clutter)
                tags.Add((-1, sp + new Vector2(dot + 6, 0), o.Prefab?.Name ?? o.PrefabId, alpha, ""));   // the aimed one first
            if (!goal) continue;
            // playtest 6: a goal's centre has an orange ring, always (the ring stood at a hovered piece's origin before, which nothing goes by)
            var pc = GoalColor with { A = fade };
            float r = (dot + 9) * WorldPerPixel(gc);
            var right = _camera.GlobalBasis.X; var up = _camera.GlobalBasis.Y;
            const int n = 24;
            for (int k = 0; k < n; k++)
            {
                float a0 = k * Mathf.Tau / n, a1 = (k + 1) * Mathf.Tau / n;
                MidStrip(gc + (right * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * r, gc + (right * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * r, 4, pc);
            }
        }
        if (any) _midMesh.SurfaceEnd();
        tags.Sort((a, b) => a.D.CompareTo(b.D));
        _midTags?.Set(tags.Take(MidTagCount).Select(t => (t.At, t.Name, t.A, t.Detail)).ToArray());
    }
}

/// <summary>Name tags right of the nearest object dots (screen positions from UpdateMidpoints), on a dark plate each.</summary>
public partial class MidTags : Control
{
    (Vector2 At, string Name, float A, string Detail)[] _tags = System.Array.Empty<(Vector2, string, float, string)>();
    public int Count => _tags.Length;
    public string[] Names => _tags.Select(t => t.Name).ToArray();
    public MidTags() { MouseFilter = MouseFilterEnum.Ignore; SetAnchorsPreset(LayoutPreset.FullRect); }
    public void Set((Vector2, string, float, string)[] tags) { _tags = tags ?? System.Array.Empty<(Vector2, string, float, string)>(); QueueRedraw(); }
    Rect2[] _avoid = System.Array.Empty<Rect2>();
    /// <summary>Global rectangles the tags keep out of (the key list): a tag that would cut into one goes to the left of
    /// its dot, and if that cuts in too it is left out.</summary>
    public Rect2[] Avoid { get => _avoid; set { value ??= System.Array.Empty<Rect2>(); if (value.SequenceEqual(_avoid)) return; _avoid = value; QueueRedraw(); } }
    /// <summary>The tags as drawn last (global rectangles), for tests.</summary>
    public System.Collections.Generic.List<Rect2> Drawn { get; } = new();

    /// <summary>A small dark plate right of the dot (left of it when the key list is there) with the name, a thin
    /// yellow edge (the dot's colour) on the dot's side.</summary>
    public override void _Draw()
    {
        var f = GetThemeDefaultFont(); const int Fs = 13;
        Drawn.Clear();
        var avoid = _avoid.Where(r => r.HasArea()).Select(r => new Rect2(r.Position - GlobalPosition, r.Size)).ToArray();
        float edge = GetViewportRect().Size.X - GlobalPosition.X;
        bool Hits(Rect2 p) => p.End.X > edge || avoid.Any(r => r.Intersects(p));   // (off the right edge of the screen: left of its dot too)
        foreach (var (at, name, a, _) in _tags)
        {
            var size = f.GetStringSize(name, HorizontalAlignment.Left, -1, Fs);
            var top = at + new Vector2(0, -f.GetHeight(Fs) / 2);
            var plate = new Rect2(top + new Vector2(-5, -2), size + new Vector2(10, 4));
            bool left = Hits(plate);
            if (left)
            {   // left of the dot instead (at is the dot's right edge plus 6 px): the plate ends 8 px left of the dot
                top.X -= size.X + 41;
                plate = new Rect2(top + new Vector2(-5, -2), size + new Vector2(10, 4));
                if (Hits(plate)) continue;
            }
            Drawn.Add(new Rect2(plate.Position + GlobalPosition, plate.Size));
            DrawStyleBox(new StyleBoxFlat { BgColor = new Color(0.06f, 0.08f, 0.11f, 0.6f * a), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 }, plate);
            DrawRect(new Rect2(left ? plate.End.X - 2 : plate.Position.X, plate.Position.Y, 2, plate.Size.Y), new Color(1f, 0.85f, 0.1f, 0.9f * a));
            DrawString(f, top + new Vector2(0, f.GetAscent(Fs)), name, HorizontalAlignment.Left, -1, Fs, new Color(1, 1, 1, 0.95f * a));
        }
    }
}
