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
        if (GroundCell(at) is not Vector2I c || !DirtAreas.Inside(new Vector2I(c.X >> 1, c.Y >> 1))) return null;
        double level = _water.Ground(c.X, c.Y) + DirtFillHeight;
        var world = (_objects.ShapeVersion, _dirt.Version);
        if (world == _dirtFillWorld && PreviewCovers(_dirtFill, c, level)) return _dirtFill;
        _dirtFillWorld = world;
        _dirtFill = WaterFill.Run(Blockers, _water.Ground, c, level, DirtFillCap, 1, null, true, wayOut: true);
        _dirtFillRects = _dirtFill.Leaks || _dirtFill.Cells == 0 ? null
            : WaterFill.Rectangles(_dirtFill.Wet.Select(w => new Vector2I(w.X >> 1, w.Y >> 1)).Where(DirtAreas.Inside).ToHashSet());
        return _dirtFill;
    }

    string DirtFillHint()
    {
        var f = DirtFillAt(AimPoint());
        string high = $"{DirtFillHeight / 100:0.0} m high";
        return f == null ? "" : f.Leaks ? f.Out is { GapM: > 0 } g ? $"Not closed: a gap of {g.GapM:0.0#} m (red ring)" : "No walls around this spot"
            : f.Cells == 0 ? "" : $"Fill {f.Cells * 0.0225:#,0.0} m², {high}";
    }

    void FillDirt(Vector2 at)
    {
        var f = DirtFillAt(at);
        if (f == null) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        if (f.Leaks)
        {
            ShowStatus(f.Out is { GapM: > 0 } g ? $"Not filled: there is a gap of {g.GapM:0.0#} m in the walls (red ring). Close it, or use Area (R)."
                                                : $"Not filled: no walls around this spot (or more than {DirtFillCap * 0.0225:#,0} m²). Use Area (R).");
            return;
        }
        if (_dirtFillRects is not { Count: > 0 } rects) { ShowStatus("Nothing to fill here."); return; }
        int group = rects.Count > 1 ? _dirt.NewAreaGroup() : 0;
        _dirt.AddAreas(rects.Select(r => new DirtAreas.Area(r.X0, r.Y0, r.X1, r.Y1, DirtFillHeight, Group: group)).ToList());
        ShowStatus($"Filled {f.Cells * 0.0225:0.0} m² with {DirtFillHeight / 100:0.0} m of dirt.");
    }

    /// <summary>The dirt a click would fill, see-through on its top, or the way out.</summary>
    void DrawDirtFill()
    {
        if (_tool != Tool.DirtFill || ToolMenusOpen || DirtFillAt(AimPoint()) is not { } f) return;
        if (f.Leaks && f.Out == null || !f.Leaks && _dirtFillRects == null) return;
        _gizmoMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Cube(G(new Vector3(0, 0, -100000)), 0.001f, Colors.White);   // (an empty surface is an error)
        if (f.Leaks) DrawWayOut(f.Out, f.Level, f.LeakEdge != null);
        else
        {
            var col = new Color(0.75f, 0.5f, 0.28f, 0.55f);
            foreach (var r in _dirtFillRects.Take(400))
            {
                float z = (float)(_dirt.SurfaceUu((r.X0 + r.X1) / 2, (r.Y0 + r.Y1) / 2) + DirtFillHeight);
                Vector3 P(int x, int y) => G(new Vector3((float)(x * V), (float)(y * V), z));
                Tri(P(r.X0, r.Y0), P(r.X1 + 1, r.Y0), P(r.X1 + 1, r.Y1 + 1), col);
                Tri(P(r.X0, r.Y0), P(r.X1 + 1, r.Y1 + 1), P(r.X0, r.Y1 + 1), col);
            }
        }
        _gizmoMesh.SurfaceEnd();
    }

    /// <summary>Round 3, 30 and 33: a red line from the aimed spot to where it runs out, a ring and the width at the gap
    /// (into the gizmo's open surface).</summary>
    void DrawWayOut(WaterFill.Way way, double level, bool atBorder)
    {
        var cam = _camera.GlobalPosition;
        var red = new Color(1f, 0.25f, 0.2f, 0.95f);
        float c = (float)WaterLayer.CellUu;
        Vector3 P(Vector2I v) => new((v.X + 0.5f) * c, (v.Y + 0.5f) * c, (float)level + 4);
        int step = Math.Max(1, way.Path.Count / 200);
        Vector3? prev = null;
        for (int i = 0; ; i = Math.Min(i + step, way.Path.Count - 1))
        {
            var p = P(way.Path[i]);
            if (prev is Vector3 q && !Behind(p) && !Behind(q)) OLine(G(q), G(p), 4 * WorldPerPixel(G(p)), red, cam);
            prev = p;
            if (i == way.Path.Count - 1) break;
        }
        var at = P(way.GapM > 0 ? way.Gap : way.Path[^1]);
        if (Behind(at)) return;
        var g = G(at); float wpp = WorldPerPixel(g), r = Mathf.Max(20 * wpp, (float)way.GapM / 2);
        var ring = new Vector3[40];
        for (int i = 0; i < 40; i++) { float t = i * Mathf.Tau / 40; ring[i] = g + new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)) * r; }
        RingStrip(ring, 8 * wpp, OutlineColor with { A = 0.8f }, cam);
        RingStrip(ring, 5 * wpp, red, cam);
        PoolTag(0, Uu(g + Vector3.Up * 14 * wpp), way.GapM > 0 ? $"Gap {way.GapM:0.0#} m" : atBorder ? "Runs out of the build area here" : "Still open here", 0);
    }
}
