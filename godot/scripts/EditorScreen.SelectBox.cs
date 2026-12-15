using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Box select (Select tool), like the standing-water box: hold left and sweep; the box's far corner follows the cursor
/// (the aimed surface; aiming at the sky keeps the last one) and a see-through box shows it. Letting go selects every object whose position
/// lies inside the box's ground rectangle, at any height. A click without sweeping selects the aimed object.
/// </summary>
public partial class EditorScreen
{
    Vector3? _selStart;   // Godot: where the sweep started
    Vector2 _selStartScreen; Transform3D _selStartCam;   // a click: neither the aim nor the view moved
    MeshInstance3D _selBox;

    void StartSelectBox(Vector2 at)
    {
        _selStart = WaterReach(at);   // the same reach rule as the corner it is compared with
        _selLast = null;
        _selStartScreen = at; _selStartCam = _camera.GlobalTransform;
    }

    bool SelectIsClick(Vector2 at) => at.DistanceTo(_selStartScreen) < 6 && _camera.GlobalTransform.IsEqualApprox(_selStartCam);

    /// <summary>The swept ground rectangle (Godot x/z) and its height range, or null when it is only a click.</summary>
    (Vector3 Min, Vector3 Max)? SelectRect(Vector2 at)
    {
        if (_selStart is not Vector3 a || SelectIsClick(at)) return null;
        var b = SelectCorner(at);
        var min = new Vector3(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y), Mathf.Min(a.Z, b.Z));
        var max = new Vector3(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y), Mathf.Max(a.Z, b.Z));
        if (max.X - min.X < 0.3f && max.Z - min.Z < 0.3f) return null;   // a click: the aim did not move
        return (min, max);
    }

    /// <summary>The box's far corner: the aimed surface; aiming at the sky keeps the last aimed ground (the 5 m-ahead point
    /// the water box uses jumped back towards the camera when looking up, and the box flipped over).</summary>
    Vector3 SelectCorner(Vector2 at)
    {
        var from = _camera.ProjectRayOrigin(at);
        var dir = _camera.ProjectRayNormal(at);
        using var q = PhysicsRayQueryParameters3D.Create(from, from + dir * 3000);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count > 0) return (_selLast = hit["position"].AsVector3()).Value;
        return _selLast ?? from + dir * WaterReachM;
    }
    Vector3? _selLast;

    void EndSelectBox(Vector2 at, bool same)
    {
        var rect = SelectRect(at);
        _selStart = null;
        if (_selBox != null) _selBox.Visible = false;
        if (rect is not var (min, max)) { SelectAt(at, false, same); return; }
        var inside = _objects.Objects.Where(o => !o.Hidden && !o.Locked).Where(o =>
        {
            float x = o.Position.X / 100, z = o.Position.Y / 100;   // Unreal x/y -> Godot x/z
            return x >= min.X && x <= max.X && z >= min.Z && z <= max.Z;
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
        float bottom = min.Y - 0.2f, top = max.Y + 2.5f;   // shows "at any height" without hiding the view
        var size = new Vector3(max.X - min.X, top - bottom, max.Z - min.Z);
        if (_selBox.Mesh is not BoxMesh bm || bm.Size != size) _selBox.Mesh = new BoxMesh { Size = size };
        _selBox.Position = new Vector3((min.X + max.X) / 2, (bottom + top) / 2, (min.Z + max.Z) / 2);
        _selBox.Visible = true;
    }
}
