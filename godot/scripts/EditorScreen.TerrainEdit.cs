using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>A box standing in for a brush stroke, a blob, a water body or a dirt area, so the selection, the gizmo, the
/// wheel, undo and delete work on them like on objects. Not in the level's object list, never saved or
/// exported: the edits go to the dirt and water data. Outlined in blue. What the game allows (see the feature 7.1 page):
/// strokes move, turn and scale evenly; blobs move and scale evenly; water and dirt areas move and resize on their
/// 30 cm columns, never turn (axis-aligned rectangles in the game); the top of water (level) and of an area (raise) moves
/// with the box's top.</summary>
public sealed class TerrainProxy : PlacedObject
{
    public enum Kinds { Stroke, Blob, Water, Area }
    public Kinds Kind;
    public int StrokeId;                      // Stroke
    public DirtAreas.Sphere BlobValue;        // Blob
    public WaterLayer.Body WaterValue;        // Water (one of its rectangles)
    public List<WaterLayer.Body> WaterBodies, StartWater;   // Water: all rectangles of the fill (one piece)
    public DirtAreas.Area AreaValue;          // Area
    public List<DirtAreas.Area> AreaParts, StartAreas;      // Area: all areas of a fill (one piece); one for a drawn area
    public double StartRaise;
    public double Below;   // uu: dirt under this piece (its height counts from there; Raise counts from the ground)
    // the state the box was made from (edits are applied from it, so nothing drifts)
    public List<DirtAreas.Sphere> StartSpheres;
    public (Vector3 Pos, Vector3 Size, float Yaw, float Pitch, float Roll) Start;
    public (Vector3 Pos, Vector3 Size, float Yaw, float Pitch, float Roll) Applied;

    public string Name => Kind switch { Kinds.Stroke => "brush stroke", Kinds.Blob => "blob", Kinds.Water => "water", _ => AreaParts is { Count: > 1 } ? "dirt fill" : AreaValue.Column ? "dirt block" : "dirt area" };
    /// <summary>A piece of several rectangles (a fill): it moves and changes its height as one, its outline stays.</summary>
    public bool Many => Kind == Kinds.Water ? WaterBodies is { Count: > 1 } : AreaParts is { Count: > 1 };
    public bool CanTurn => Kind == Kinds.Stroke;
    public bool EvenScaleOnly => Kind is Kinds.Stroke or Kinds.Blob;
}

public partial class EditorScreen
{
    static double V => GameUnits.Voxel;

    /// <summary>Whether the current tool may use this gizmo axis on the selection (false: drawn grey with a lock).</summary>
    bool AxisAllowed(int axis)
    {
        if (GizmoPrimary is not TerrainProxy tp) return true;
        return _tool switch
        {
            Tool.Rotate => tp.CanTurn,
            Tool.Scale => tp.EvenScaleOnly ? axis == 3 : !tp.Many || axis == 2,
            Tool.Move => !(tp.Kind == TerrainProxy.Kinds.Area && axis == 2),   // a dirt area stands on the ground: its height is Scale's
            _ => true,
        };
    }

    /// <summary>The terrain under the crosshair as a box, or null.</summary>
    TerrainProxy TerrainProxyAt(Vector2 screen)
    {
        var all = AimedTerrains(screen);
        if (all.Count == 0) return null;
        // V may have cycled past the objects to the 2nd, 3rd ... piece of dirt / water here
        var objs = PickCandidates(screen);
        int key = CycleKey(objs, screen);
        int i = _cycleKey == key ? _cycle % (objs.Count + all.Count) : 0;
        if (objs.Count > 0 && WaterBeforeObject(screen) && all.FindIndex(t => t.Kind == Terrain.Water) is int w and >= 0)
        {   // the water in front comes first, then the objects, then the other dirt (PickObject counts the same way)
            if (i == 0) return TerrainProxyOf(screen, all[w]);
            var rest = all.Where((_, j) => j != w).ToList();
            if (rest.Count == 0) return null;
            return TerrainProxyOf(screen, rest[Math.Clamp(i - objs.Count - 1, 0, rest.Count - 1)]);
        }
        int k = i - objs.Count;
        return TerrainProxyOf(screen, all[Math.Clamp(k, 0, all.Count - 1)]);
    }

    TerrainProxy TerrainProxyOf(Vector2 screen, (Terrain Kind, int Index) t)
    {
        var (kind, i) = t;
        TerrainProxy tp = null;
        switch (kind)
        {
            case Terrain.Ball when i >= 0 && i < _dirt.Spheres.Count:
                var sp = _dirt.Spheres[i];
                tp = sp.Stroke > 0 ? new TerrainProxy { Kind = TerrainProxy.Kinds.Stroke, StrokeId = sp.Stroke } : new TerrainProxy { Kind = TerrainProxy.Kinds.Blob, BlobValue = sp };
                break;
            case Terrain.Water when AimedWater(screen) is { } w:
                tp = new TerrainProxy { Kind = TerrainProxy.Kinds.Water, WaterValue = w.Body, WaterBodies = _water.GroupOf(w.Body) };
                break;
            case Terrain.Area when i >= 0 && i < _dirt.Areas.Count:
                tp = new TerrainProxy { Kind = TerrainProxy.Kinds.Area, AreaValue = _dirt.Areas[i], AreaParts = _dirt.GroupOf(_dirt.Areas[i]) };
                break;
        }
        if (tp == null) return null;
        tp.PrefabId = ""; tp.Material = "";
        FitProxy(tp);
        return tp;
    }

    List<DirtAreas.Sphere> ProxySpheres(TerrainProxy tp) => tp.Kind == TerrainProxy.Kinds.Stroke
        ? _dirt.Spheres.Where(s => s.Stroke == tp.StrokeId).ToList()
        : new List<DirtAreas.Sphere> { tp.BlobValue };

    /// <summary>Set the box from the data (and take it as the new start).</summary>
    void FitProxy(TerrainProxy tp)
    {
        Vector3 lo, hi;
        float yaw = 0;
        switch (tp.Kind)
        {
            case TerrainProxy.Kinds.Stroke or TerrainProxy.Kinds.Blob:
            {
                var s = ProxySpheres(tp);
                tp.StartSpheres = s;
                lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); hi = -lo;
                foreach (var b in s)
                {
                    var c = SphereUu(b); float r = (float)(b.R * V);
                    lo = lo.Min(c - new Vector3(r, r, r)); hi = hi.Max(c + new Vector3(r, r, r));
                }
                break;
            }
            case TerrainProxy.Kinds.Water:
            {
                tp.WaterBodies ??= _water.GroupOf(tp.WaterValue);
                tp.StartWater = tp.WaterBodies.ToList();
                double C = WaterLayer.CellUu;   // water: 15 cm cells (feature 10); the box around the whole fill
                var ws = tp.WaterBodies;
                double ground = ws.Min(b => _water.LowestGround(b));
                lo = new Vector3((float)(ws.Min(b => b.X0) * C), (float)(ws.Min(b => b.Y0) * C), (float)ground);
                hi = new Vector3((float)((ws.Max(b => b.X1) + 1) * C), (float)((ws.Max(b => b.Y1) + 1) * C), (float)tp.WaterValue.Level);
                // the box turned to fit the water (a pool in a 45° basin: the box lines up with the basin's walls, PO)
                var pts = ws.SelectMany(b => new[] { new Vector2(b.X0, b.Y0), new Vector2(b.X1 + 1, b.Y0), new Vector2(b.X0, b.Y1 + 1), new Vector2(b.X1 + 1, b.Y1 + 1) })
                            .Select(q => q * (float)C).Distinct().ToList();
                float best = (hi.X - lo.X) * (hi.Y - lo.Y) * 0.97f;   // turned only when clearly tighter
                for (int a = 1; a < 90; a++)
                {
                    var (ax, ay, _) = new PlacedObject { Yaw = a }.UnrealAxes();
                    float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
                    foreach (var q in pts)
                    {
                        float u = q.X * ax.X + q.Y * ax.Y, v = q.X * ay.X + q.Y * ay.Y;
                        u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
                    }
                    if ((u1 - u0) * (v1 - v0) >= best) continue;
                    best = (u1 - u0) * (v1 - v0); yaw = a;
                    var mid = ax * ((u0 + u1) / 2) + ay * ((v0 + v1) / 2);
                    lo = new Vector3(mid.X - (u1 - u0) / 2, mid.Y - (v1 - v0) / 2, lo.Z);
                    hi = new Vector3(mid.X + (u1 - u0) / 2, mid.Y + (v1 - v0) / 2, hi.Z);
                }
                break;
            }
            default:
            {
                var a = tp.AreaValue;
                tp.AreaParts ??= _dirt.GroupOf(a);
                tp.StartAreas = tp.AreaParts.ToList();
                if (tp.AreaParts.Count > 1)
                {   // a fill between walls: one box around all its rectangles
                    tp.StartRaise = _dirt.RaiseOf(a);
                    double t1 = double.MinValue, b1 = double.MaxValue;
                    foreach (var part in tp.AreaParts)
                    {
                        double s = _dirt.SurfaceUu((part.X0 + part.X1) / 2, (part.Y0 + part.Y1) / 2);
                        if (part.Solid && _dirt.Areas.IndexOf(part) is int pi and >= 0) s = part.Flat ? _dirt.FlatTopUu(pi) : _dirt.OwnTopUu(part, (part.X0 + part.X1) / 2, (part.Y0 + part.Y1) / 2);
                        t1 = Math.Max(t1, s); b1 = Math.Min(b1, s - _dirt.RaiseOf(part));
                    }
                    tp.Below = 0;
                    if (tp.AreaParts.All(q => q.Solid && q.Flat))
                    {   // a fill on dirt: its height counts from the highest dirt under it
                        double u1 = double.MinValue; bool on = false;
                        foreach (var part in tp.AreaParts)
                        {
                            int pi = _dirt.Areas.IndexOf(part);
                            var u = _dirt.HighestUnderUu(part, pi < 0 ? _dirt.Areas.Count : pi);
                            u1 = Math.Max(u1, u.Top); on |= u.OnDirt;
                        }
                        if (on && t1 - u1 >= 10) { tp.Below = tp.StartRaise - (t1 - u1); b1 = u1; }
                    }
                    lo = new Vector3((float)(tp.AreaParts.Min(q => q.X0) * V), (float)(tp.AreaParts.Min(q => q.Y0) * V), (float)b1);
                    hi = new Vector3((float)((tp.AreaParts.Max(q => q.X1) + 1) * V), (float)((tp.AreaParts.Max(q => q.Y1) + 1) * V), (float)t1);
                    break;
                }
                int idx = _dirt.Areas.IndexOf(a);
                int cx = (a.X0 + a.X1) / 2, cy = (a.Y0 + a.Y1) / 2;
                double top = idx >= 0 ? _dirt.TopUu(idx, cx, cy) : _dirt.SurfaceUu(cx, cy);
                if (double.IsNaN(top)) top = _dirt.SurfaceUu(cx, cy);
                if (a.Map != null && idx >= 0) top = _dirt.HighestTopUu(idx);
                else if (a.Solid) top = _dirt.OwnTopUu(a, cx, cy);   // its own height, not that of higher dirt over it
                tp.StartRaise = _dirt.RaiseOf(a);
                tp.Below = 0;
                double bottom = top - tp.StartRaise;
                if (idx >= 0 && _dirt.LowestUndersideUu(idx) is var lowest && !double.IsNaN(lowest)) { tp.Below = tp.StartRaise - (top - lowest); bottom = lowest; }   // a heap in the air: its own height
                if (a.Flat && idx >= 0) { top = _dirt.FlatTopUu(idx); bottom = Math.Min(top - tp.StartRaise, _dirt.LowestUnderUu(idx)); }   // reaches down to the lowest ground
                if (a.Flat && a.Solid && idx >= 0 && _dirt.HighestUnderUu(a, idx) is { OnDirt: true } on1 && top - on1.Top >= 10)
                { tp.Below = tp.StartRaise - (top - on1.Top); bottom = on1.Top; }   // playtest 3: the box is the piece's own height, from the dirt below up
                lo = new Vector3((float)(a.X0 * V), (float)(a.Y0 * V), (float)bottom);
                hi = new Vector3((float)((a.X1 + 1) * V), (float)((a.Y1 + 1) * V), (float)top);
                break;
            }
        }
        tp.Position = (lo + hi) / 2; tp.Size = hi - lo; tp.Yaw = yaw; tp.Pitch = tp.Roll = 0;
        tp.Start = tp.Applied = (tp.Position, tp.Size, yaw, 0, 0);
    }

    static Vector3 SphereUu(DirtAreas.Sphere s) => new((float)(s.X * V), (float)(s.Y * V), (float)GameUnits.VoxelToWorldZ(s.Z));

    /// <summary>Every frame: a selected box whose position / size / turn changed (gizmo, wheel) writes the change into the
    /// dirt or water, within what the game allows, and the box shows the result.</summary>
    void SyncTerrainProxies()
    {
        bool dirt = false, water = false;
        var movedAreas = new List<TerrainProxy>();
        foreach (var tp in _objects.Selected.OfType<TerrainProxy>().ToList())
        {
            var now = (tp.Position, tp.Size, tp.Yaw, tp.Pitch, tp.Roll);
            if (now == tp.Applied) continue;
            if (!tp.CanTurn) { tp.Yaw = tp.Start.Yaw; tp.Pitch = tp.Start.Pitch; tp.Roll = tp.Start.Roll; }
            switch (tp.Kind)
            {
                case TerrainProxy.Kinds.Stroke or TerrainProxy.Kinds.Blob:
                {
                    // even scale only: the side that changed most leads, all sides follow
                    var r0 = tp.Start.Size; var r1 = tp.Size;
                    float k = 1;
                    for (int ax = 0; ax < 3; ax++) { float q = r1[ax] / Mathf.Max(r0[ax], 1e-3f); if (Mathf.Abs(q - 1) > Mathf.Abs(k - 1)) k = q; }
                    k = Mathf.Clamp(k, 0.1f, 20f);
                    tp.Size = r0 * k;
                    var turn = Turn(tp.Yaw, tp.Pitch, tp.Roll) * Turn(tp.Start.Yaw, tp.Start.Pitch, tp.Start.Roll).Inverse();
                    var c0 = tp.Start.Pos; var c1 = tp.Position;
                    var moved = tp.StartSpheres.Select(s =>
                    {
                        var p = c1 + turn * ((SphereUu(s) - c0) * k);
                        return s with { X = p.X / V, Y = p.Y / V, Z = GameUnits.WorldZToVoxel(p.Z), R = s.R * k };
                    }).ToList();
                    var cur = ProxySpheres(tp);
                    int at = cur.Count > 0 ? _dirt.Spheres.IndexOf(cur[0]) : _dirt.Spheres.Count;
                    _dirt.Spheres.RemoveAll(s => cur.Contains(s));
                    _dirt.Spheres.InsertRange(Math.Min(Math.Max(at, 0), _dirt.Spheres.Count), moved);
                    if (tp.Kind == TerrainProxy.Kinds.Blob) tp.BlobValue = moved[0];
                    dirt = true;
                    break;
                }
                case TerrainProxy.Kinds.Area when tp.StartAreas is { Count: > 1 } parts:
                {   // a fill of many rectangles: it moves, and its height changes, as one
                    int dx = (int)Math.Round((tp.Position.X - tp.Start.Pos.X) / V), dy = (int)Math.Round((tp.Position.Y - tp.Start.Pos.Y) / V);
                    double grow = (tp.Position.Z + tp.Size.Z / 2) - (tp.Start.Pos.Z + tp.Start.Size.Z / 2);
                    if (Mathf.Abs(tp.Size.Z - tp.Start.Size.Z) < 0.01f) grow = 0;   // moved, not made higher
                    var now2 = parts.Select(q => q with { X0 = q.X0 + dx, X1 = q.X1 + dx, Y0 = q.Y0 + dy, Y1 = q.Y1 + dy, Raise = grow == 0 ? q.Raise : Math.Max(10, _dirt.RaiseOf(q) + grow) }).ToList();
                    if (!now2.SequenceEqual(tp.AreaParts))
                    {
                        _dirt.Areas.RemoveAll(tp.AreaParts.Contains);
                        _dirt.Areas.AddRange(now2);
                        tp.AreaParts = now2; tp.AreaValue = now2[0]; dirt = true;
                        if (grow == 0) movedAreas.Add(tp);
                    }
                    tp.Size = new Vector3(tp.Start.Size.X, tp.Start.Size.Y, tp.Size.Z);
                    tp.Position = new Vector3(tp.Start.Pos.X + (float)(dx * V), tp.Start.Pos.Y + (float)(dy * V), grow == 0 ? tp.Applied.Pos.Z : tp.Position.Z);
                    break;
                }
                default:
                {
                    // whole cells (water 15 cm, dirt areas 30 cm columns); the box's top is the water level / the area's top
                    var lo = tp.Position - tp.Size / 2; var hi = tp.Position + tp.Size / 2;
                    double U = tp.Kind == TerrainProxy.Kinds.Water ? WaterLayer.CellUu : V;
                    int x0 = (int)Math.Round(lo.X / U), x1 = Math.Max(x0, (int)Math.Round(hi.X / U) - 1);
                    int y0 = (int)Math.Round(lo.Y / U), y1 = Math.Max(y0, (int)Math.Round(hi.Y / U) - 1);
                    double dTop = (tp.Position.Z + tp.Size.Z / 2) - (tp.Start.Pos.Z + tp.Start.Size.Z / 2);
                    // a move (the box kept its size): whole cells from the last applied place, the width kept (each edge
                    // rounded on its own made it a column wider or narrower, PO: "move dirt stretches it")
                    bool move = tp.Size.IsEqualApprox(tp.Applied.Size);
                    if (move && tp.Kind != TerrainProxy.Kinds.Water || move && tp.StartWater is not { Count: > 1 })
                    {
                        int mx = (int)Math.Round((tp.Position.X - tp.Applied.Pos.X) / U), my = (int)Math.Round((tp.Position.Y - tp.Applied.Pos.Y) / U);
                        var (cx0, cy0, cx1, cy1) = tp.Kind == TerrainProxy.Kinds.Water ? (tp.WaterValue.X0, tp.WaterValue.Y0, tp.WaterValue.X1, tp.WaterValue.Y1)
                                                                                       : (tp.AreaValue.X0, tp.AreaValue.Y0, tp.AreaValue.X1, tp.AreaValue.Y1);
                        (x0, y0, x1, y1) = (cx0 + mx, cy0 + my, cx1 + mx, cy1 + my);
                        if (tp.Kind == TerrainProxy.Kinds.Area && mx == 0 && my == 0)
                        {   // not a whole column yet (or only up / down, which dirt does not do): nothing to draw again
                            tp.Position = tp.Applied.Pos;
                            break;
                        }
                    }
                    if (tp.Kind == TerrainProxy.Kinds.Water && tp.StartWater is { Count: > 1 } sw)
                    {   // a fill of many rectangles: moves and its level changes as one (its shape stays)
                        int dx = (int)Math.Round((tp.Position.X - tp.Start.Pos.X) / U), dy = (int)Math.Round((tp.Position.Y - tp.Start.Pos.Y) / U);
                        var startLevel = tp.Start.Pos.Z + tp.Start.Size.Z / 2;
                        double lvl = Math.Clamp(startLevel + dTop, GameUnits.Z0, GameUnits.MaxTopZ);
                        _water.Bodies.RemoveAll(tp.WaterBodies.Contains);
                        var moved = sw.Select(b => b with { X0 = b.X0 + dx, X1 = b.X1 + dx, Y0 = b.Y0 + dy, Y1 = b.Y1 + dy, Level = lvl }).ToList();
                        _water.Bodies.AddRange(moved);
                        tp.WaterBodies = moved; tp.WaterValue = moved[0]; water = true;
                        // the box keeps its shape and turn, moved by whole cells
                        tp.Size = tp.Start.Size with { Z = tp.Size.Z };   // (the height reset itself: E's depth jumped back and the box stayed)
                        tp.Position = new Vector3(tp.Start.Pos.X + (float)(dx * U), tp.Start.Pos.Y + (float)(dy * U), tp.Position.Z);
                        tp.Applied = (tp.Position, tp.Size, tp.Yaw, tp.Pitch, tp.Roll);
                        break;
                    }
                    else if (tp.Kind == TerrainProxy.Kinds.Water)
                    {
                        int i = _water.Bodies.IndexOf(tp.WaterValue);
                        if (i < 0) break;
                        var startLevel = tp.Start.Pos.Z + tp.Start.Size.Z / 2;
                        // `with`: a pool stays a pool (its mark and group were lost, and its level drag fell back to the slow redraw)
                        var nb = tp.WaterValue with { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Level = Math.Clamp(startLevel + dTop, GameUnits.Z0, GameUnits.MaxTopZ) };
                        _water.Bodies[i] = nb; tp.WaterValue = nb; tp.WaterBodies = new() { nb }; water = true;
                    }
                    else
                    {
                        int i = _dirt.Areas.IndexOf(tp.AreaValue);
                        if (i < 0) break;
                        // moved: the same height above the ground of its new place (up / down stretched it from the
                        // ground, PO); resized: the box's top is the area's top
                        var na = move && tp.AreaValue.Solid && (tp.Below > 0 || !tp.AreaValue.Flat)
                                      ? _dirt.OnTop(tp.AreaValue with { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Flat = false }, tp.StartRaise - tp.Below, i)   // on other dirt it lies on that
                                      : move ? tp.AreaValue with { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 }
                                      : tp.AreaValue with { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Raise = Math.Max(10, tp.StartRaise + dTop) };
                        _dirt.Areas[i] = na; tp.AreaValue = na; tp.AreaParts = new() { na }; dirt = true;
                        if (move) movedAreas.Add(tp);
                    }
                    // the box shows the columns it now covers
                    tp.Position = new Vector3((float)((x0 + x1 + 1) * U / 2), (float)((y0 + y1 + 1) * U / 2), tp.Position.Z);
                    tp.Size = new Vector3((float)((x1 - x0 + 1) * U), (float)((y1 - y0 + 1) * U), tp.Size.Z);
                    break;
                }
            }
            tp.Applied = (tp.Position, tp.Size, tp.Yaw, tp.Pitch, tp.Roll);
        }
        if (dirt) _dirt.Rebuild();
        foreach (var tp in movedAreas)
        {   // the box sits on the ground of the new place
            FitProxy(tp);
        }
        if (dirt || water)
        {   // a pool's level drag: its cells lifted in the last water pass, the mesh only (a whole pass per 15 cm step froze ~0.5 s)
            bool lifted = water && !dirt && _poolLifted && SelectedPool is TerrainProxy lp && lp.StartWater is { Count: > 0 } sw0;
            if (lifted) _water.LiftTo(SelectedPool.WaterBodies[0].Level - SelectedPool.StartWater[0].Level);
            else _waterStale = true;   // in the background, once a frame at most (it was the whole pass, every frame of a drag)
            // a gizmo drag: once on release (EndGizmoDrag / EndPoolDrag); the aim sees the change now
            if (!lifted && !GizmoDragging) ObjectsChanged(); else InvalidateAim();
        }
        UpdateTerrainOutline();
    }

    static Basis Turn(float yaw, float pitch, float roll)
    {
        var o = new PlacedObject { Yaw = yaw, Pitch = pitch, Roll = roll };
        var (x, y, z) = o.UnrealAxes();
        return new Basis(x, y, z);
    }

    // ---------------------------------------------------------------- blue outline
    MeshInstance3D _terrainOutline;
    ImmediateMesh _terrainOutlineMesh;
    static readonly Color TerrainOutlineColor = new(1f, 0.5f, 0.05f);   // PO: orange like the object outline (was dark blue)

    /// <summary>Orange outline (colour given as sRGB, else it showed yellow) of the selected (and hovered) dirt and water boxes: their edges, drawn on top.</summary>
    int _outlineKey; bool _outlineKeySet;
    StandardMaterial3D _outlineOver, _outlineSeen;   // drawn over everything; only where nothing is in front

    void UpdateTerrainOutline()
    {
        if (_terrainOutline == null)
        {
            _terrainOutlineMesh = new ImmediateMesh();
            var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, NoDepthTest = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                RenderPriority = 127 };   // after the see-through water, which drew over the box edges on its sides
            _outlineOver = mat; _outlineSeen = (StandardMaterial3D)mat.Duplicate(); _outlineSeen.NoDepthTest = false;
            _terrainOutline = new MeshInstance3D { Name = "TerrainOutline", Mesh = _terrainOutlineMesh, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_terrainOutline);
        }
        var boxes = _objects.Selected.OfType<TerrainProxy>().Select(t => (t, 1f)).ToList();
        foreach (var pt in _previewTerrain) if (!boxes.Any(b => SameTerrain(b.t, pt))) boxes.Add((pt, 0.8f));   // a box select being swept
        if (_hoverTerrain != null && !boxes.Any(b => SameTerrain(b.t, _hoverTerrain))) boxes.Add((_hoverTerrain, 0.8f));
        // unchanged boxes and view: the outline stays (it was built again every frame)
        var key = new HashCode();
        key.Add(_camera.GlobalTransform); key.Add(GetViewport().GetVisibleRect().Size);
        foreach (var (tp, a) in boxes) { key.Add(tp.Position); key.Add(tp.Size); key.Add(tp.Yaw); key.Add(tp.Pitch); key.Add(tp.Roll); key.Add(a); key.Add(IsPool(tp)); if (tp.Kind == TerrainProxy.Kinds.Area) { key.Add(tp.AreaValue); key.Add(_dirt.Version); } }
        int k = key.ToHashCode();
        if (k == _outlineKey && _outlineKeySet) return;
        _outlineKey = k; _outlineKeySet = true;
        _terrainOutlineMesh.ClearSurfaces();
        if (boxes.Count == 0) return;
        var cam = _camera.GlobalPosition;
        void Edge(Vector3 p, Vector3 q, float a, float bold)
        {   // PO: low contrast next to water: a dark rim (7 px) under a 4 px orange core, like the object outline
            float px = WorldPerPixel((p + q) / 2) * bold;
            var dir = (q - p).Cross(cam - p).Normalized();
            var along = (q - p).Normalized();
            foreach (var (w, cc) in new[] { (7 * px, new Color(0.08f, 0.05f, 0.02f, a * 0.85f)), (4 * px, TerrainOutlineColor with { A = a }) })
            {
                var side = dir * (w / 2); var ext = along * ((w - 4 * px) / 2);   // the rim also caps the line ends
                void V3(Vector3 v) { _terrainOutlineMesh.SurfaceSetColor(cc); _terrainOutlineMesh.SurfaceAddVertex(v); }
                Vector3 p0 = p - ext, q0 = q + ext;
                V3(p0 - side); V3(p0 + side); V3(q0 + side); V3(p0 - side); V3(q0 + side); V3(q0 - side);
            }
        }
        _terrainOutlineMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _outlineOver);
        bool seen = false;
        foreach (var (tp, a) in boxes)
        {
            float bold = a < 1 ? 0.75f : 1;
            if (tp.Kind == TerrainProxy.Kinds.Area && DirtLines(tp) is { } dirt)
            {   // dirt: along the dirt itself, not the box around it; what lies behind something is faint
                foreach (var (p, q) in dirt) Edge(p, q, a * 0.22f, bold);
                seen = true; continue;
            }
            var (ax, ay, az) = tp.UnrealAxes();
            var h = tp.Size / 2; var c = tp.Position;
            Vector3 P(int sx, int sy, int sz) => G(c + ax * h.X * sx + ay * h.Y * sy + az * h.Z * sz);
            bool pool = IsPool(tp);   // a Pool: only the rim (its level is all that changes; the box down to the ground was clutter)
            foreach (var (p, q) in (pool ? new[] { (P(-1,-1,1),P(1,-1,1)),(P(-1,1,1),P(1,1,1)),(P(-1,-1,1),P(-1,1,1)),(P(1,-1,1),P(1,1,1)) } : new[] {
                (P(-1,-1,-1),P(1,-1,-1)),(P(-1,1,-1),P(1,1,-1)),(P(-1,-1,1),P(1,-1,1)),(P(-1,1,1),P(1,1,1)),
                (P(-1,-1,-1),P(-1,1,-1)),(P(1,-1,-1),P(1,1,-1)),(P(-1,-1,1),P(-1,1,1)),(P(1,-1,1),P(1,1,1)),
                (P(-1,-1,-1),P(-1,-1,1)),(P(1,-1,-1),P(1,-1,1)),(P(-1,1,-1),P(-1,1,1)),(P(1,1,-1),P(1,1,1)) }))
                Edge(p, q, a, bold);
        }
        _terrainOutlineMesh.SurfaceEnd();
        if (!seen) return;
        _terrainOutlineMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _outlineSeen);
        foreach (var (tp, a) in boxes)
            if (tp.Kind == TerrainProxy.Kinds.Area && DirtLines(tp) is { } dirt)
                foreach (var (p, q) in dirt)
                {   // a few cm towards the camera: the lines lie in the dirt's own faces
                    Vector3 Near(Vector3 v) => v + (cam - v).Normalized() * Mathf.Min(0.08f, v.DistanceTo(cam) * 0.1f);
                    Edge(Near(p), Near(q), a, a < 1 ? 0.75f : 1);
                }
        _terrainOutlineMesh.SurfaceEnd();
    }

    readonly Dictionary<DirtAreas.Area, (Vector3, Vector3)[]> _dirtLines = new(); int _dirtLinesFor = -1;
    /// <summary>The edges of a dirt piece (Godot), worked out once per change of the dirt; null when it is no longer there.</summary>
    (Vector3, Vector3)[] DirtLines(TerrainProxy tp)
    {
        if (_dirtLinesFor != _dirt.Version) { _dirtLines.Clear(); _dirtLinesFor = _dirt.Version; }
        if (_dirtLines.TryGetValue(tp.AreaValue, out var got)) return got;
        var nums = (tp.AreaParts ?? new() { tp.AreaValue }).Select(a => _dirt.Areas.IndexOf(a)).ToList();
        return _dirtLines[tp.AreaValue] = nums.Contains(-1) ? null : _dirt.OutlineOf(nums).Select(l => (G(l.A), G(l.B))).ToArray();
    }

    TerrainProxy _hoverTerrain;

    static bool SameTerrain(TerrainProxy a, TerrainProxy b) => a.Kind == b.Kind && a.Kind switch
    {
        TerrainProxy.Kinds.Stroke => a.StrokeId == b.StrokeId,
        TerrainProxy.Kinds.Blob => a.BlobValue == b.BlobValue,
        TerrainProxy.Kinds.Water => a.WaterBodies != null && b.WaterBodies != null ? a.WaterBodies.Contains(b.WaterValue) : a.WaterValue == b.WaterValue,
        _ => a.AreaParts != null ? a.AreaParts.Contains(b.AreaValue) : a.AreaValue == b.AreaValue,
    };

    /// <summary>Hover for the object tools when no object is aimed: the dirt or water under the crosshair (faint blue).</summary>
    void UpdateTerrainHover(bool objectTool, PlacedObject aimedObject)
    {
        var t = objectTool && aimedObject == null && _tool != Tool.Delete && !_moving && !ToolMenusOpen ? TerrainProxyAt(AimPoint()) : null;
        _hoverTerrain = t;
    }

    /// <summary>After undo / redo or a removal the boxes no longer match the data: drop them from the selection.</summary>
    void DropStaleTerrainSelection()
    {
        var stale = _objects.Selected.OfType<TerrainProxy>().Where(tp => tp.Kind switch
        {
            TerrainProxy.Kinds.Stroke => !_dirt.Spheres.Any(s => s.Stroke == tp.StrokeId),
            TerrainProxy.Kinds.Blob => !_dirt.Spheres.Contains(tp.BlobValue),
            TerrainProxy.Kinds.Water => !_water.Bodies.Contains(tp.WaterValue),   // moves keep WaterValue current
            _ => !_dirt.Areas.Contains(tp.AreaValue),
        }).ToList();
        if (stale.Count > 0) _objects.SetSelection(_objects.Selected.Except(stale).ToList());
    }

    /// <summary>A copy of a piece of dirt or water in the level's data, moved by whole 30 cm columns.</summary>
    TerrainProxy CopyTerrain(TerrainProxy tp, Vector3 shift)
    {
        int dx = Mathf.RoundToInt(shift.X / V), dy = Mathf.RoundToInt(shift.Y / V);
        var c = new TerrainProxy { Kind = tp.Kind, PrefabId = "", Material = "" };
        switch (tp.Kind)
        {
            case TerrainProxy.Kinds.Stroke or TerrainProxy.Kinds.Blob:
                int id = tp.Kind == TerrainProxy.Kinds.Stroke ? _dirt.NextStrokeId() : 0;
                var balls = ProxySpheres(tp).Select(s => s with { X = s.X + dx, Y = s.Y + dy, Stroke = id }).ToList();
                _dirt.Spheres.AddRange(balls);
                c.StrokeId = id; c.BlobValue = balls.Count > 0 ? balls[0] : default;
                break;
            case TerrainProxy.Kinds.Water:
                int g = _water.NewGroup();
                c.WaterBodies = tp.WaterBodies.Select(b => b with { X0 = b.X0 + 2 * dx, X1 = b.X1 + 2 * dx, Y0 = b.Y0 + 2 * dy, Y1 = b.Y1 + 2 * dy, Group = g }).ToList();
                c.WaterValue = c.WaterBodies[0];
                _water.Bodies.AddRange(c.WaterBodies);
                break;
            default:
                int ag = tp.Many ? _dirt.NewAreaGroup() : 0;
                c.AreaParts = (tp.AreaParts ?? new() { tp.AreaValue }).Select(a => a with { X0 = a.X0 + dx, X1 = a.X1 + dx, Y0 = a.Y0 + dy, Y1 = a.Y1 + dy, Group = ag }).ToList();
                c.AreaValue = c.AreaParts[0];
                _dirt.Areas.AddRange(c.AreaParts);
                break;
        }
        return c;
    }

    /// <summary>The wheel with Rotate or Scale on one piece of dirt or water: a stroke turns; Scale changes the height in
    /// 10 cm steps, with X or Y held the width or depth in 30 cm columns; blobs and strokes grow evenly.</summary>
    void WheelTerrain(TerrainProxy tp, int dir, bool ax, bool ay)
    {
        if (_tool == Tool.Rotate)
        {
            if (!tp.CanTurn) { ShowStatus($"The {tp.Name} lies on the game's grid: it does not turn."); return; }
            TurnAboutCentre(tp, 0, dir * AngleStep);
        }
        else if (tp.EvenScaleOnly) tp.Size *= dir > 0 ? 1.1f : 1 / 1.1f;
        else if (IsPool(tp))
        {
            var info = InfoOf(tp);
            double level = Math.Clamp(PoolLevel(tp) + dir * 10, info.Floor + 10, Math.Max(info.Floor + 10, info.Rim));
            if (RefillPool(tp, level)) _water.RebuildSoon();
            return;
        }
        else if ((ax || ay) && !tp.Many)
        {
            int k = ax ? 0 : 1; var s = tp.Size;
            s[k] = Mathf.Max((float)V, s[k] + dir * (float)V);
            tp.Position += (ax ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0)) * ((s[k] - tp.Size[k]) / 2);
            tp.Size = s;
        }
        else SetTerrainHeight(tp, Math.Max(10, TerrainHeight(tp) + dir * 10));
        SyncTerrainProxies();
        ShowStatus($"{char.ToUpper(tp.Name[0])}{tp.Name[1..]}: {tp.Size.X / 100:0.0} × {tp.Size.Y / 100:0.0} m, {TerrainHeight(tp) / 100:0.00} m {(tp.Kind == TerrainProxy.Kinds.Water ? "deep" : "high")}");
    }

    /// <summary>Dirt: its height over what it lies on; water: its depth over the lowest ground (uu).</summary>
    double TerrainHeight(TerrainProxy tp) => tp.Kind == TerrainProxy.Kinds.Area
        ? tp.StartRaise - tp.Below + (tp.Position.Z + tp.Size.Z / 2) - (tp.Start.Pos.Z + tp.Start.Size.Z / 2) : tp.Size.Z;

    /// <summary>Move the top so that the piece is `height` (uu) high; the bottom stays.</summary>
    void SetTerrainHeight(TerrainProxy tp, double height)
    {
        float d = (float)(height - TerrainHeight(tp));
        tp.Size += new Vector3(0, 0, d);
        tp.Position += new Vector3(0, 0, d / 2);
    }

    /// <summary>Delete selected dirt / water boxes (with Del or the Delete key path). True when any.</summary>
    bool DeleteSelectedTerrain()
    {
        var tps = _objects.Selected.OfType<TerrainProxy>().ToList();
        if (tps.Count == 0) return false;
        Remember();
        foreach (var tp in tps)
            switch (tp.Kind)
            {
                case TerrainProxy.Kinds.Stroke: _dirt.Spheres.RemoveAll(s => s.Stroke == tp.StrokeId); break;
                case TerrainProxy.Kinds.Blob: _dirt.Spheres.Remove(tp.BlobValue); break;
                case TerrainProxy.Kinds.Water: _water.Bodies.RemoveAll((tp.WaterBodies ?? new() { tp.WaterValue }).Contains); break;
                default: _dirt.Areas.RemoveAll((tp.AreaParts ?? new() { tp.AreaValue }).Contains); break;
            }
        _objects.SetSelection(_objects.Selected.Except(tps).ToList());
        _dirt.Rebuild(); _water.RebuildSoon(); ObjectsChanged();
        ShowStatus($"Deleted {tps.Count} dirt / water piece(s). Ctrl+Z brings them back.");
        return true;
    }
}
