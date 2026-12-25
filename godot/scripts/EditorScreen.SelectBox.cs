using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Box select (Select tool): hold left and sweep. The start and end corners are aimed ground points and form a flat
/// rectangle; its height (from the lower corner up) is set with the wheel while sweeping. Aiming at the sky changes
/// nothing (the corner stays where the ground was last aimed). Letting go selects every object whose position lies
/// inside the box, and the dirt and water lying wholly in it; with Ctrl they join the selection. A click without sweeping selects the aimed object.
/// </summary>
public partial class EditorScreen
{
    Vector3? _selStart;   // Godot: where the sweep started
    Vector2 _selStartScreen; Transform3D _selStartCam;   // a click: neither the aim nor the view moved
    MeshInstance3D _selBox;

    void StartSelectBox(Vector2 at)
    {
        _selLast = null;
        _selAimed = GroundAt(at);   // null on the sky: then it is only a click
        _selStart = SelectFloor(at);
        _selStartScreen = at; _selStartCam = _camera.GlobalTransform;
    }

    /// <summary>A click, not a sweep: the start point is still (nearly) under the crosshair. It had to be the very same
    /// view, so a hair of mouse movement or flying on made a tiny box of nothing (PO: select worked half the time).</summary>
    bool SelectIsClick(Vector2 at)
    {
        if (at.DistanceTo(_selStartScreen) < 6 && _camera.GlobalTransform.IsEqualApprox(_selStartCam)) return true;
        return _selAimed is Vector3 a && !_camera.IsPositionBehind(a) && _camera.UnprojectPosition(a).DistanceTo(at) < 24;
    }

    /// <summary>The swept ground rectangle (Godot x/z) and its height range, or null when it is only a click.</summary>
    (Vector3 Min, Vector3 Max)? SelectRect(Vector2 at)
    {
        if (_selStart is not Vector3 a || SelectIsClick(at)) return null;
        if (SelectCorner(at, a) is Vector3 g) _selLast = g;
        if (_selLast is not Vector3 b) return null;
        // from just under the lower corner to the box height over the higher one (a sweep that started on a block's top
        // lifted the whole box off the ground)
        float bottom = Mathf.Min(a.Y, b.Y) - 0.5f;
        var min = new Vector3(Mathf.Min(a.X, b.X), bottom, Mathf.Min(a.Z, b.Z));
        var max = new Vector3(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y) + _selHeight, Mathf.Max(a.Z, b.Z));
        if (max.X - min.X < 0.3f && max.Z - min.Z < 0.3f) return null;   // a click: the aim did not move
        return (min, max);
    }

    Vector3? _selAimed;   // Godot: the very spot the press was on (_selStart: the floor there)

    /// <summary>The floor the box starts on: the ground or a floor piece as aimed; on a wall or another piece the floor at its foot.</summary>
    Vector3? SelectFloor(Vector2 at)
    {
        if (SurfaceHitAt(at) is not var (p, n)) return null;
        if (n.Z <= 0.5f) return WaterFoot(at) ?? G(p);
        if (_objects.ObjectOf(Ray(at, 1u | ObjectLayer.PickLayer)["rid"].AsRid()) is not PlacedObject on || IsPiece(on) && IsSlab(on)) return G(p);
        return G(p with { Z = Mathf.Min(p.Z, SupportZ(p.X, p.Y, on.Position.Z - on.HalfHeightUu() + 25, _objects.BodiesOf(new[] { on }))) });
    }

    /// <summary>The far corner: the ground under the crosshair, or the level of the floor it started on. Pieces in between don't count:
    /// over walls of different heights the box jumped from top to top.</summary>
    Vector3? SelectCorner(Vector2 at, Vector3 start)
    {
        const float Far = 250;
        var from = _camera.ProjectRayOrigin(at); var dir = _camera.ProjectRayNormal(at);
        var hit = Ray(at, 1u); Vector3? ground = hit.Count > 0 ? hit["position"].AsVector3() : null;
        if (Mathf.Abs(start.Y - (float)GroundAt(start.X * 100, start.Z * 100) / 100) < 0.05f) return ground;
        float t = Mathf.Abs(dir.Y) < 1e-4f ? -1 : (start.Y - from.Y) / dir.Y;
        if (t <= 0 || t > Far) return ground;
        return ground is Vector3 g && g.DistanceTo(from) < t ? g : from + dir * t;   // (a hill in front of it)
    }

    /// <summary>The aimed surface (Godot), or null on the sky.</summary>
    Vector3? GroundAt(Vector2 at)
    {
        return Aim(at, AimKind.Solid)?.Position;
    }
    Vector3? _selLast;   // the last aimed ground corner
    float _selHeight = 5;   // m: the box's height over the higher corner, wheel while sweeping

    void EndSelectBox(Vector2 at, bool add)
    {
        var rect = SelectRect(at);
        _selStart = null; _previewRect = null; _objects.SetPreview(null);
        if (_selBox != null) _selBox.Visible = false;
        if (rect is not var (min, max)) { SelectAt(at, add); return; }
        // PO: everything that touches the box (its middle had to be inside: a wall reaching in was missed). The objects'
        // own turned boxes, not their bounds: a turned wall that only comes close stays out.
        var inside = ObjectsInBox(min, max);
        var terrain = TerrainInBox(min, max);
        _previewTerrain.Clear();
        _objects.SetPreview(null);
        var sel = add && !(_lookSelected != null && _objects.Selected.Count == 1) ? _objects.Selected.ToList() : new List<PlacedObject>();
        int had = sel.Count;
        sel.AddRange(inside.Where(o => !sel.Contains(o)));
        sel.AddRange(terrain.Where(t => !sel.OfType<TerrainProxy>().Any(x => SameTerrain(x, t))));
        _lookSelected = null;
        _objects.SetSelection(sel);
        _gizmoAnchor = null; _anchorFor = null;
        UpdateProps();
        string what = $"{inside.Count} object{(inside.Count == 1 ? "" : "s")}" + (terrain.Count > 0 ? $" and {terrain.Count} piece{(terrain.Count == 1 ? "" : "s")} of dirt or water" : "");
        ShowStatus(inside.Count + terrain.Count == 0 ? "Nothing inside the box." : had > 0 ? $"Added {what}: {sel.Count} selected." : $"Selected {what}.");
    }

    /// <summary>Whether an object's (turned) box touches an upright box (centre, half sizes; Unreal uu): no separating
    /// axis among the two boxes' sides and their edge crossings.</summary>
    static bool Touches(PlacedObject o, Vector3 bc, Vector3 bh)
    {
        var (ax, ay, az) = o.UnrealAxes();
        var oa = new[] { ax.Normalized(), ay.Normalized(), az.Normalized() };
        var oh = o.Size / 2;
        var d = o.Position + o.TurnedOffset() - bc;
        var world = new[] { Vector3.Right, Vector3.Up, Vector3.Back };   // Unreal X, Y, Z as plain axes
        var axes = new List<Vector3>(world);
        axes.AddRange(oa);
        foreach (var w in world) foreach (var a in oa) { var c = w.Cross(a); if (c.LengthSquared() > 1e-6f) axes.Add(c.Normalized()); }
        foreach (var l in axes)
        {
            float rb = Mathf.Abs(l.X) * bh.X + Mathf.Abs(l.Y) * bh.Y + Mathf.Abs(l.Z) * bh.Z;
            float ro = Mathf.Abs(l.Dot(oa[0])) * oh.X + Mathf.Abs(l.Dot(oa[1])) * oh.Y + Mathf.Abs(l.Dot(oa[2])) * oh.Z;
            if (Mathf.Abs(l.Dot(d)) > rb + ro) return false;
        }
        return true;
    }

    List<PlacedObject> ObjectsInBox(Vector3 min, Vector3 max)
    {
        var bc = new Vector3((min.X + max.X) / 2 * 100, (min.Z + max.Z) / 2 * 100, (min.Y + max.Y) / 2 * 100);   // Godot -> Unreal uu
        var bh = new Vector3((max.X - min.X) / 2 * 100, (max.Z - min.Z) / 2 * 100, (max.Y - min.Y) / 2 * 100);
        return _objects.Objects.Where(o => !o.Hidden && !o.Locked && Touches(o, bc, bh)).ToList();
    }
    (Vector3, Vector3)? _previewRect;
    readonly List<TerrainProxy> _previewTerrain = new();   // the dirt and water the box being swept would take

    /// <summary>Dirt and water that lie wholly inside the box seen from above (round 3, 14): a big area the box only
    /// touches stays out, objects standing on it are what was meant then.</summary>
    List<TerrainProxy> TerrainInBox(Vector3 min, Vector3 max)
    {
        double x0 = min.X * 100 - 1, x1 = max.X * 100 + 1, y0 = min.Z * 100 - 1, y1 = max.Z * 100 + 1, z0 = min.Y * 100, z1 = max.Y * 100;   // Godot -> Unreal uu
        bool In(double ax, double ay, double bx, double by) => ax >= x0 && bx <= x1 && ay >= y0 && by <= y1;
        double C = WaterLayer.CellUu;
        var list = new List<TerrainProxy>();
        void Take(TerrainProxy tp)
        {
            tp.PrefabId = ""; tp.Material = "";
            FitProxy(tp);
            if (tp.Position.Z + tp.Size.Z / 2 >= z0 && tp.Position.Z - tp.Size.Z / 2 <= z1) list.Add(tp);
        }
        foreach (var g in _dirt.Areas.GroupBy(a => a.Group > 0 ? (a.Group, default(DirtAreas.Area)) : (0, a)))
            if (g.All(a => In(a.X0 * V, a.Y0 * V, (a.X1 + 1) * V, (a.Y1 + 1) * V)))
                Take(new TerrainProxy { Kind = TerrainProxy.Kinds.Area, AreaValue = g.First(), AreaParts = g.Key.Item1 > 0 ? g.ToList() : new() { g.First() } });
        foreach (var g in _dirt.Spheres.GroupBy(s => s.Stroke > 0 ? (s.Stroke, default(DirtAreas.Sphere)) : (0, s)))
            if (g.All(s => In((s.X - s.R) * V, (s.Y - s.R) * V, (s.X + s.R) * V, (s.Y + s.R) * V)))
                Take(g.Key.Item1 > 0 ? new TerrainProxy { Kind = TerrainProxy.Kinds.Stroke, StrokeId = g.Key.Item1 } : new TerrainProxy { Kind = TerrainProxy.Kinds.Blob, BlobValue = g.First() });
        var seen = new HashSet<WaterLayer.Body>();
        foreach (var b in _water.Bodies)
        {
            if (seen.Contains(b) || !In(b.X0 * C, b.Y0 * C, (b.X1 + 1) * C, (b.Y1 + 1) * C)) continue;
            var group = _water.GroupOf(b);
            foreach (var q in group) seen.Add(q);
            if (group.All(q => In(q.X0 * C, q.Y0 * C, (q.X1 + 1) * C, (q.Y1 + 1) * C)))
                Take(new TerrainProxy { Kind = TerrainProxy.Kinds.Water, WaterValue = b, WaterBodies = group });
        }
        return list;
    }

    void UpdateSelectBox()
    {
        if (_selStart != null && (_tool != Tool.Select || !LeftHeld())) { EndSelectBox(AimPoint(), Keys.Held(Act.Add)); return; }
        var rect = _selStart == null ? null : SelectRect(AimPoint());
        if (rect is not var (min, max)) { if (_selBox != null) _selBox.Visible = false; _objects.SetPreview(null); _previewRect = null; _previewTerrain.Clear(); return; }
        if (_previewRect != rect) 
        {   // lit live while sweeping
            _previewRect = rect; _objects.SetPreview(ObjectsInBox(min, max));
            _previewTerrain.Clear(); _previewTerrain.AddRange(TerrainInBox(min, max).Take(60));   // (outlines: a few are enough to see it)
        }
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
