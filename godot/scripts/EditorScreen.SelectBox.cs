using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Box select (Select tool): hold left and sweep. The start and end corners are aimed ground points and form a flat
/// rectangle; its height (from the lower corner up) is set with the wheel while sweeping. Aiming at the sky changes
/// nothing (the corner stays where the ground was last aimed). Letting go selects every object whose position lies
/// inside the box. A click without sweeping selects the aimed object.
/// </summary>
public partial class EditorScreen
{
    Vector3? _selStart;   // Godot: where the sweep started
    Vector2 _selStartScreen; Transform3D _selStartCam;   // a click: neither the aim nor the view moved
    MeshInstance3D _selBox;

    void StartSelectBox(Vector2 at)
    {
        _selLast = null;
        _selStart = GroundAt(at);   // null on the sky: then it is only a click
        _selStartScreen = at; _selStartCam = _camera.GlobalTransform;
    }

    bool SelectIsClick(Vector2 at) => at.DistanceTo(_selStartScreen) < 6 && _camera.GlobalTransform.IsEqualApprox(_selStartCam);

    /// <summary>The swept ground rectangle (Godot x/z) and its height range, or null when it is only a click.</summary>
    (Vector3 Min, Vector3 Max)? SelectRect(Vector2 at)
    {
        if (_selStart is not Vector3 a || SelectIsClick(at)) return null;
        if (GroundAt(at) is Vector3 g) _selLast = g;
        if (_selLast is not Vector3 b) return null;
        float bottom = Mathf.Min(a.Y, b.Y) - 0.2f;
        var min = new Vector3(Mathf.Min(a.X, b.X), bottom, Mathf.Min(a.Z, b.Z));
        var max = new Vector3(Mathf.Max(a.X, b.X), bottom + _selHeight, Mathf.Max(a.Z, b.Z));
        if (max.X - min.X < 0.3f && max.Z - min.Z < 0.3f) return null;   // a click: the aim did not move
        return (min, max);
    }

    /// <summary>The aimed surface (Godot), or null on the sky.</summary>
    Vector3? GroundAt(Vector2 at)
    {
        var from = _camera.ProjectRayOrigin(at);
        var dir = _camera.ProjectRayNormal(at);
        using var q = PhysicsRayQueryParameters3D.Create(from, from + dir * 3000);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count > 0 ? hit["position"].AsVector3() : null;
    }
    Vector3? _selLast;   // the last aimed ground corner
    float _selHeight = 3;   // m: the box's height, wheel while sweeping

    void EndSelectBox(Vector2 at, bool same)
    {
        var rect = SelectRect(at);
        _selStart = null;
        if (_selBox != null) _selBox.Visible = false;
        if (rect is not var (min, max)) { SelectAt(at, false, same); return; }
        var inside = _objects.Objects.Where(o => !o.Hidden && !o.Locked).Where(o =>
        {
            float x = o.Position.X / 100, z = o.Position.Y / 100, y = o.Position.Z / 100;   // Unreal x/y/z -> Godot x/z/y
            return x >= min.X && x <= max.X && z >= min.Z && z <= max.Z && y >= min.Y && y <= max.Y;
        }).ToList();
        _objects.SetSelection(inside);
        UpdateProps();
        ShowStatus(inside.Count == 0 ? "Nothing inside the box." : $"Selected {inside.Count} object{(inside.Count == 1 ? "" : "s")}.");
    }

    void UpdateSelectBox()
    {
        if (_selStart != null && (_tool != Tool.Select || !(_testLeftHeld ?? Input.IsMouseButtonPressed(MouseButton.Left)))) { EndSelectBox(AimPoint(), false); return; }
        var rect = _selStart == null ? null : SelectRect(AimPoint());
        if (rect is not var (min, max)) { if (_selBox != null) _selBox.Visible = false; return; }
        if (_selBox == null)
        {
            _selBox = new MeshInstance3D
            {
                Name = "SelectBox", Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Ui.UiTheme.Accent with { A = 0.18f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
            };
            AddChild(_selBox);
        }
        float bottom = min.Y, top = max.Y;
        var size = new Vector3(max.X - min.X, top - bottom, max.Z - min.Z);
        if (_selBox.Mesh is not BoxMesh bm || bm.Size != size) _selBox.Mesh = new BoxMesh { Size = size };
        _selBox.Position = new Vector3((min.X + max.X) / 2, (bottom + top) / 2, (min.Z + max.Z) / 2);
        _selBox.Visible = true;
    }
}
