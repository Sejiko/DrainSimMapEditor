using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// 3.3 grid spikes, drawn as dots (product owner: dots, not poles): small green dots on the cell corners around the aimed point, standing on whatever surface is
/// there (ground, dirt, a floor's top). Dirt tools show the 30 cm voxel grid, the Water tool the 15 cm water-pixel grid
/// (two greens). F3 shows them in every tool (the grid of the last dirt or water tool). Editor-only render layer: never in
/// pictures or exports. Rebuilt only when the aimed cell changes.
/// </summary>
public partial class EditorScreen
{
    const float SpikeRadiusUu = 50, DotRadiusUu = 2.5f;
    static readonly Color DirtSpike = new(0.35f, 1f, 0.35f), WaterSpike = new(0.55f, 1f, 0.8f);

    MultiMeshInstance3D _spikes;
    bool _spikesToggled;     // F3
    bool _spikesWater;       // the grid last used: water pixels (true) or dirt voxels
    (bool Water, int X, int Y, Vector2 Snap, bool On)? _spikeCell;

    /// <summary>The height (uu) a grid dot at Unreal (x, y) lies at: the open ground at that corner, also on a wall's face
    /// line (any of the probes around it finding ground counts; the lowest wins); null when it is wholly on a wall or piece
    /// (except `aimTop`, the piece whose top is aimed at). `aimZ`: the aimed height.</summary>
    float? DotFoot(float x, float y, float aimZ, Rid? aimTop)
    {
        var space = GetWorld3D().DirectSpaceState;
        float? foot = null, below = null;
        foreach (var (ox, oy) in Probes)   // the spot first: on open ground that is the only ray (fast while dragging)
        {
            var from = WorldCoords.FromUnreal(x + ox, y + oy, aimZ + 400);
            using var q = PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 10, 1u | ObjectLayer.PickLayer);
            q.Exclude = WithZones(null);   // volumes (goal area) are no floor
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) continue;
            float z = hit["position"].AsVector3().Y * 100;
            var rid = hit["rid"].AsRid();
            if (_objects.ObjectOf(rid) != null && rid != aimTop && Mathf.Abs(z - aimZ) > 3 || z > aimZ + 50) continue;   // on a wall or piece (a floor piece level with the aimed spot is ground)
            if (Mathf.Abs(z - aimZ) <= 3) return z;   // level with the aimed spot
            if (ox == 0 && oy == 0)
            {   // open ground: no probes needed; but lower it may be the slit between a floor piece and a wall (two corners of a room had no dot)
                if (z > aimZ) return z;
                below = z; continue;
            }
            if (foot is not float lo || z < lo) foot = z;
        }
        return below ?? foot;
    }

    /// <summary>The aimed piece top (for DotFoot): the object hit from above under the aim, else null.</summary>
    Rid? AimedTop(Vector2 screen)
    {
        var h = Ray(screen, 1u | ObjectLayer.PickLayer);
        return h.Count > 0 && h["normal"].AsVector3().Y > 0.7f ? h["rid"].AsRid() : null;
    }

    /// <summary>The spot grid dots go by (Godot): the aimed one, or on a wall's face the floor right at its foot. (Taken up the wall, the
    /// dots on a floor piece were gone, and in a corner none was left to start from.)</summary>
    Vector3? GridPoint(Vector2 screen) => GroundPoint(screen) is Vector3 p ? WaterFoot(screen) is Vector3 f ? p with { Y = f.Y } : p : null;

    static readonly (float, float)[] Probes = { (0, 0), (3, 3), (-3, 3), (3, -3), (-3, -3) };


    void ToggleSpikes()
    {
        _spikesToggled = !_spikesToggled;
        _spikeCell = null;
        ShowStatus(_spikesToggled ? $"Grid dots on in every tool ({(_spikesWater ? "water grid, 15 cm" : "dirt grid, 30 cm")}); F3 hides them"
                                  : "Grid dots only with the dirt and water tools (F3 shows them everywhere)");
        UpdateKeymap();
    }

    void UpdateSpikes()
    {
        if (_tool == Tool.Water) _spikesWater = true;
        else if (DirtTool) _spikesWater = false;
        bool poolAim = _tool == Tool.Water && _waterPool && _waterStart == null;   // Pool: the circle only
        bool show = (_tool == Tool.Water && !poolAim || DirtTool || _spikesToggled) && (_spikesToggled || !GizmoDragging && !(_hotHandle >= 0 && GaugePiece != null) /* at a gauge's tab nothing is drawn on the grid */) && !ToolMenusOpen && _camera != null;
        Vector3? aim = show && SurfaceAt(AimPoint()) != null && GridPoint(AimPoint()) is Vector3 gp ? Uu(gp) : null;
        if (aim is not Vector3 at) { if (_spikes != null) _spikes.Visible = false; _spikeCell = null; return; }
        float g = _spikesWater ? (float)GameUnits.CapturePixel : (float)GameUnits.Voxel;
        var cell = (_spikesWater, Mathf.FloorToInt(at.X / g), Mathf.FloorToInt(at.Y / g));
        // the snap dot: the dot of this grid nearest the aim (dirt: 30 cm corners, water: every 15 cm dot)
        var snapAt = new Vector2(Mathf.Round(at.X / g) * g, Mathf.Round(at.Y / g) * g);
        if (_spikes == null)
        {
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = false,
            };
            var pole = new SphereMesh { Radius = DotRadiusUu / 100, Height = DotRadiusUu / 50, RadialSegments = 8, Rings = 4, Material = mat };   // a dot (product owner: dots, not spikes)
            _spikes = new MultiMeshInstance3D
            {
                Name = "GridSpikes", Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = pole },
            };
            AddChild(_spikes);
        }
        _spikes.Visible = true;
        var key = (cell.Item1, cell.Item2, cell.Item3, snapAt, _snap);
        if (_spikeCell == key) return;
        _spikeCell = key;

        int r = Mathf.CeilToInt(SpikeRadiusUu / g);
        var mm = _spikes.Multimesh;
        mm.InstanceCount = (2 * r + 2) * (2 * r + 2);
        int n = 0;
        var colour = _spikesWater ? WaterSpike : DirtSpike;
        // dots stay off placed objects (walls, their tops and edges), except the top of the object aimed at from above
        Rid? aimTop = AimedTop(AimPoint());
        for (int iy = -r; iy <= r + 1; iy++)
        for (int ix = -r; ix <= r + 1; ix++)
        {
            float x = (cell.Item2 + ix) * g, y = (cell.Item3 + iy) * g;   // cell corners: where area and water edges sit
            float d = new Vector2(x - at.X, y - at.Y).Length();
            if (d > SpikeRadiusUu) continue;
            // the dot's spot and 3 cm around it: on a wall's face line (or corner) the spot itself misses the wall top and
            // finds the ground at its foot, but a probe beside it lands on the top; any probe up there leaves the dot out
            // a dot on a wall's face line or corner (where water and dirt edges belong) stays on the ground beside the wall:
            // it is shown when any probe finds open ground, at the lowest such foot; only dots wholly on a wall are left out
            if (DotFoot(x, y, at.Z, aimTop) is not float fz) continue;
            var f = WorldCoords.FromUnreal(x, y, fz);   // exactly on the corner
            bool aimed = _snap && Mathf.Abs(x - snapAt.X) < 1 && Mathf.Abs(y - snapAt.Y) < 1;
            mm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(Vector3.One * (aimed ? 2 : 1)), f + Vector3.Up * 0.01f));
            float fade = 1 - d / SpikeRadiusUu;
            mm.SetInstanceColor(n, aimed ? Colors.White with { A = 1 } : colour with { A = 0.25f + 0.65f * fade });
            n++;
        }
        mm.VisibleInstanceCount = n;
    }
}
