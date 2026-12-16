using System.Linq;
using System;
using Godot;

namespace DrainSimMapEditor;

/// <summary>1.2 target indicator: a small yellow disc lying on the surface the current tool acts on, at the real hit of
/// the shared aim (00-a). Constant size on screen (about 7 px), drawn on top, editor-only (not in pictures or exports).
/// Hidden on the sky, beyond reach, with a menu open, or where the tool has nothing to act on.</summary>
public partial class EditorScreen
{
    MeshInstance3D _targetDot;
    const float TargetDotPx = 16;   // wider than the crosshair's middle so it shows around it

    void UpdateTargetDot()
    {
        if (_targetDot == null)
        {
            var mat = new ShaderMaterial { Shader = new Shader { Code = @"
shader_type spatial;
render_mode unshaded, depth_test_disabled, cull_disabled, blend_mix, shadows_disabled;
void fragment() {
    float r = length(UV - 0.5) * 2.0;
    float edge = fwidth(r);
    float a = 1.0 - smoothstep(1.0 - edge, 1.0, r);
    vec3 col = mix(vec3(1.0, 0.86, 0.2), vec3(0.12, 0.09, 0.0), smoothstep(0.62 - edge, 0.62, r));
    ALBEDO = col; ALPHA = a * 0.95;
}" } };
            _targetDot = new MeshInstance3D { Name = "TargetDot", Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = mat,
                Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            AddChild(_targetDot);
        }
        var hit = TargetHit(AimPoint());
        _targetDot.Visible = hit != null;
        if (hit is not var (p, n)) return;
        float px = _camera.GlobalPosition.DistanceTo(p) * 2 * Mathf.Tan(Mathf.DegToRad(_camera.Fov) / 2) / GetViewport().GetVisibleRect().Size.Y;
        float size = px * TargetDotPx;
        // half towards the camera: flat on the surface it vanished at grazing angles; the remaining tilt still shows the slope
        var toCam = (_camera.GlobalPosition - p).Normalized();
        var z = (n.Normalized() * 0.6f + toCam).Normalized(); var x = Mathf.Abs(z.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up.Cross(z).Normalized();
        var y = z.Cross(x);
        _targetDot.GlobalTransform = new Transform3D(new Basis(x * size, y * size, z * size), p + n.Normalized() * 0.002f);
    }

    /// <summary>The point (and its surface normal, Godot) the current tool acts on, or null.</summary>
    (Vector3 Point, Vector3 Normal)? TargetHit(Vector2 screen)
    {
        if (ToolMenusOpen || _moving || GizmoDragging) return null;
        (Vector3, Vector3)? Of(AimHit? h) => h is AimHit a ? (a.Position, a.Normal) : null;
        (Vector3, Vector3)? Water()
        {
            if (AimedWater(screen) is not { } w) return null;
            var o = _camera.ProjectRayOrigin(screen); var d = _camera.ProjectRayNormal(screen);
            return (o + d * (w.Dist / 100), Vector3.Up);
        }
        switch (_tool)
        {
            case Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale or Tool.Paint or Tool.Duplicate:
                return Of(Aim(screen, AimKind.Object, AimKind.Dirt | AimKind.Ground));
            case Tool.Delete:
                if (WaterBeforeObject(screen)) return Water();
                return Of(Aim(screen, AimKind.Object | AimKind.Dirt, AimKind.Ground));
            case Tool.Water:
                return Water() ?? Of(Aim(screen, AimKind.Solid));
            case Tool.Dirt or Tool.DirtColumn:
            {   // PO: the dot where the tool acts: the middle of the 30 cm column the sweep starts / ends on, on its surface
                if (Aim(screen, AimKind.Solid, AimKind.None, Settings.DirtReachM) is not AimHit h) return null;
                var c = DirtAreas.VoxelAt(h.Position); double v = Formats.GameUnits.Voxel;
                double cx = (c.X + 0.5) * v, cy = (c.Y + 0.5) * v;
                return (WorldCoords.FromUnreal(cx, cy, Math.Max(_dirt.SurfaceUu(c.X, c.Y), h.Position.Y * 100)), Vector3.Up);
            }
            case Tool.Place when _ghost != null:
                // where the held piece lands (snapped to the grid, on the surface): its base point
            {
                var g = _ghost; var c = g.Position + g.TurnedOffset();
                var (ax, ay, az) = g.UnrealAxes();
                float halfUp = (Mathf.Abs(ax.Z) * g.Size.X + Mathf.Abs(ay.Z) * g.Size.Y + Mathf.Abs(az.Z) * g.Size.Z) / 2;
                return (WorldCoords.FromUnreal(c.X, c.Y, c.Z - halfUp), Vector3.Up);   // the middle of its underside
            }
            default:
                return Of(Aim(screen, AimKind.Solid));
        }
    }
}
