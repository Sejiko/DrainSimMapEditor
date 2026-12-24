using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Dirt type Fill (round 3, 26): one click fills the room or trench around the aimed spot with dirt up to its walls,
/// like the Pool does with water, and reaching a little under the walls so no strip stays open beside them. Also the red
/// line to the place where a room or basin is not closed (dirt and water).</summary>
public partial class EditorScreen
{
    /// <summary>The most a Fill covers, in water cells (about 1,350 m²): it is worked out while aiming.</summary>
    const int DirtFillCap = 60000;
    double DirtFillHeight => double.IsNaN(_dirtSetRaise) ? _dirt.RaiseUu : _dirtSetRaise;

    WaterFill.Result _dirtFill;
    List<(int X0, int Y0, int X1, int Y1)> _dirtFillRects;
    (int, int) _dirtFillWorld;

    /// <summary>What a click at this spot would fill: the last search again while the aim stays in the same room.</summary>
    WaterFill.Result DirtFillAt(Vector2 at)
    {
        if (WaterCell(at) is not Vector2I c || !DirtAreas.Inside(new Vector2I(c.X >> 1, c.Y >> 1))) return null;
        double level = _water.Ground(c.X, c.Y) + DirtFillHeight;
        if (WaterFoot(at) is Vector3 f) c = WaterFill.FreeCell(Blockers, _water.Ground, c, new Vector2(f.X * 100, f.Z * 100), level);
        var world = (_objects.ShapeVersion, _dirt.Version);
        if (world == _dirtFillWorld && PreviewCovers(_dirtFill, c, level)) return _dirtFill;
        _dirtFillWorld = world;
        _dirtFill = WaterFill.Run(Blockers, _water.Ground, c, level, DirtFillCap, 1, null, true, wayOut: true);
        _dirtFillRects = _dirtFill.Leaks || _dirtFill.Cells == 0 ? null
            : WaterFill.Rectangles(_dirtFill.Wet.Select(w => new Vector2I(w.X >> 1, w.Y >> 1)).Where(DirtAreas.Inside).ToHashSet());
        return _dirtFill;
    }

    static string GapText(WaterFill.Way way) => way.Gaps.Count > 1 ? $"{way.Gaps.Count} gaps" : $"a gap of {way.GapM:0.0#} m";

    string DirtFillHint()
    {
        var f = DirtFillAt(AimPoint());
        if (f is { Leaks: true }) return f.Out is { GapM: > 0 } way ? $"Not closed: {GapText(way)} (red)" : "Not walled in: a click fills nothing here";
        return f == null || f.Cells == 0 ? $"{DirtFillHeight / 100:0.0} m high" : $"Fill {f.Cells * 0.0225:#,0.0} m², {DirtFillHeight / 100:0.0} m high";
    }

    void FillDirt(Vector2 at)
    {
        var f = DirtFillAt(at);
        if (f == null) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        if (f.Leaks)
        {
            ShowStatus(f.Out is { GapM: > 0 } way ? $"Not filled: the walls have {GapText(way)} (red). Close {(way.Gaps.Count > 1 ? "them" : "it")}, or use Area (R)."
                : $"Not filled: this spot is not walled in (or it is more than {DirtFillCap * 0.0225:#,0} m²). Use Area (R).");
            return;
        }
        if (_dirtFillRects is not { Count: > 0 } rects) { ShowStatus("Nothing to fill here."); return; }
        int group = rects.Count > 1 ? _dirt.NewAreaGroup() : 0;
        // a level top at the height counted from the aimed spot, like water: over dirt that lies there already it is one block
        var areas = rects.Select(r =>
        {
            var a = new DirtAreas.Area(r.X0, r.Y0, r.X1, r.Y1, 10, Flat: true, Group: group, Solid: true);
            return a with { Raise = Math.Max(10, f.Level - _dirt.HighestSurfaceUu(a)) };
        }).ToList();
        _dirt.AddAreas(areas);
        SelectDirt(areas[0]);
        ShowStatus($"Filled {f.Cells * 0.0225:0.0} m² with {DirtFillHeight / 100:0.0} m of dirt.");
    }

    /// <summary>The dirt a click would fill, see-through on its top.</summary>
    void DrawDirtFill()
    {
        if (_tool != Tool.DirtFill || ToolMenusOpen || DirtFillAt(AimPoint()) is not { } f) return;
        if (f is { Leaks: true, Out: { GapM: > 0 } way })
        {   // where it is open, like the Pool shows it
            _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
            Cube(G(new Vector3(0, 0, -100000)), 0.001f, Colors.White);
            DrawWayOut(way, f.Level);
            _gizmoMesh.SurfaceEnd();
        }
        if (f.Leaks || _dirtFillRects == null) return;
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Cube(G(new Vector3(0, 0, -100000)), 0.001f, Colors.White);   // (an empty surface is an error)
        var col = new Color(0.75f, 0.5f, 0.28f, 0.55f);
        foreach (var r in _dirtFillRects.Take(400))
        {
            Vector3 P(int x, int y) => G(new Vector3((float)(x * V), (float)(y * V), (float)f.Level));
            Tri(P(r.X0, r.Y0), P(r.X1 + 1, r.Y0), P(r.X1 + 1, r.Y1 + 1), col);
            Tri(P(r.X0, r.Y0), P(r.X1 + 1, r.Y1 + 1), P(r.X0, r.Y1 + 1), col);
        }
        _gizmoMesh.SurfaceEnd();
    }

    /// <summary>Playtest 1: the hole in a basin's walls: a red sheet across it from the ground to the water level, with its
    /// width (into the gizmo's open surface). Open ground without walls shows nothing.</summary>
    void DrawWayOut(WaterFill.Way way, double level)
    {
        var cam = _camera.GlobalPosition;
        var red = new Color(1f, 0.25f, 0.2f, 0.95f);
        float c = (float)WaterLayer.CellUu;
        for (int i = 0; i < way.Gaps.Count; i++)
        {
            var (ca, cb, wide) = way.Gaps[i];
            var a = new Vector2(ca.X + 0.5f, ca.Y + 0.5f) * c; var b = new Vector2(cb.X + 0.5f, cb.Y + 0.5f) * c;
            var d = (b - a).LengthSquared() > 0 ? (b - a).Normalized() * c / 2 : new Vector2(c / 2, 0);
            a -= d; b += d;
            float za = (float)_water.Ground(ca.X, ca.Y) + 2, zb = (float)_water.Ground(cb.X, cb.Y) + 2, top = (float)level;
            var p = new[] { new Vector3(a.X, a.Y, za), new Vector3(b.X, b.Y, zb), new Vector3(b.X, b.Y, top), new Vector3(a.X, a.Y, top) };
            if (p.Any(Behind)) continue;
            Tri(G(p[0]), G(p[1]), G(p[2]), red with { A = 0.35f }); Tri(G(p[0]), G(p[2]), G(p[3]), red with { A = 0.35f });
            for (int k = 0; k < 4; k++) Line(G(p[k]), G(p[(k + 1) % 4]), 3 * WorldPerPixel(G(p[k])), red, cam);
            if (i < 2) PoolTag(6 + i, (p[2] + p[3]) / 2, $"Gap {wide:0.0#} m", 0);
        }
    }
}
