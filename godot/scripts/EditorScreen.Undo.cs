using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Undo and redo: one history of objects, water and dirt.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- history (dirt and objects)
    /// <summary>Remember the state before a change. Steps of the same kind in quick succession (wheel notches, typing a number) merge.</summary>
    void Remember(string op = null)
    {
        ulong now = Time.GetTicksMsec();
        if (op != null && op == _lastOp && now - _lastOpMs < 900) { _lastOpMs = now; return; }
        _lastOp = op; _lastOpMs = now;
        _undo.Add(Capture());
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
    }

    Snapshot Capture() => new(_dirt.Areas.ToArray(), _dirt.Spheres.ToArray(), _objects.Objects.Select(o => o.Clone()).ToArray(), _water.Bodies.ToArray(),
        _objects.Objects.Select((o, i) => (o, i)).Where(t => _objects.Selected.Contains(t.o)).Select(t => t.i).ToArray());

    bool UndoRedo(bool redo)
    {
        var from = redo ? _redo : _undo;
        var to = redo ? _undo : _redo;
        if (from.Count == 0) return false;
        if (_moving) EndMove();
        to.Add(Capture());
        var s = from[^1]; from.RemoveAt(from.Count - 1);
        _lastOp = null;
        _objects.Objects.Clear();
        _objects.Objects.AddRange(s.Objects.Select(o => o.Clone()));
        _objects.Rebuild();
        _objects.SetSelection(s.Selected.Where(i => i < _objects.Objects.Count).Select(i => _objects.Objects[i]));   // the selection comes back too
        UpdateProps();
        _water.Bodies.Clear(); _water.Bodies.AddRange(s.Water);
        _dirt.SetState(s.Areas, s.Spheres);
        _waterStale = true;   // one redraw (the dirt's Changed asks for it too)
        ObjectsChanged();
        return true;
    }

    /// <summary>One step of the water depth (10 cm up to 2 m, then 50 cm, from 10 m 1 m), up to the water ceiling.</summary>
    void WaterDepthStep(int dir)
    {
            double step = _waterDepth + (dir < 0 ? -1 : 0) < 200 ? 10 : _waterDepth + (dir < 0 ? -1 : 0) < 1000 ? 50 : 100;   // 10 cm up to 2 m, then 50 cm, from 10 m 1 m
            // at most up to the game's water ceiling (product owner 2026-12-16): the surface stops at WaterCeilingZ over the
            // ground under the sweep's start (or the aim)
            double ground = _waterStart != null ? _waterStartZ
                : GroundCell(AimPoint()) is Vector2I av ? WaterStartGround(av) : Formats.GameUnits.DefaultSurfaceZ;
            double cap = Math.Max(10, Math.Floor((Formats.GameUnits.WaterCeilingZ - ground) / 10) * 10);
            _waterDepth = Math.Clamp(_waterDepth + dir * step, 10, cap);
            _fillPreviewAt = null; UpdateKeymap(); UpdatePaintStrip();
            if (_waterDepth >= cap && dir > 0) ShowStatus($"Water depth {_waterDepth / 100:0.0} m: the surface is at the water ceiling ({Formats.GameUnits.WaterCeilingZ / 100:0.##} m), the game sees no ground above it");
            else if (_waterStart != null) ShowStatus($"Water depth {_waterDepth / 100:0.0} m (wheel)");
    }
    /// <summary>Water mode: Pool (one point, filled to the walls around it) or Box (a dragged rectangle).</summary>
    bool _waterPool;
    /// <summary>The most cells a Pool may fill (about 9,000 m², 95 x 95 m); more counts as not enclosed. Was 100,000
    /// (2,250 m²): the dam's 3,776 m² basin (153 x 25 m) was refused (PO 2026-12-19). A fill takes about 1.4 ms per
    /// 1,000 cells (240 ms for the dam), so a click on open ground costs at most about 0.6 s.</summary>
    const int PoolCap = 400000;
    /// <summary>The most cells the aim preview searches (about 340 m²); bigger basins show no preview, the click checks them.</summary>
    const int PreviewCap = 15000;
    int _fillTried = PoolCap;
    bool _waterStale;
    string _waterShapeKey;

    /// <summary>What the export's water depends on among the objects (SceneExporter.WriteImages): water-holding building
    /// pieces and water blockers, with their place, turn, size and settings; plus the water bodies themselves.</summary>
    string WaterShapeKey()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in _objects.Objects)
            if (o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater || o.PrefabId == "water_blocker")
                sb.Append(o.PrefabId).Append(o.Position).Append(o.Size).Append(o.Yaw).Append(',').Append(o.Pitch).Append(',').Append(o.Roll)
                  .Append(o.Settings == null ? "" : string.Join(",", o.Settings.Select(kv => kv.Key + "=" + kv.Value))).Append(';');
        foreach (var b in _water.Bodies) sb.Append(b).Append('|');
        return sb.ToString();
    }
    void ObjectsChanged()
    {
        InvalidateAim();
        _fillPreviewAt = null; _poolPreview = null; _previewWorld++;   // pieces changed: the fill preview searches again
        _previewCancel?.Cancel();   // (a search still running is out of date)
        // the drawn water is the export's: walls cut it (redrawn once per frame at most). Only pieces that hold water and
        // water blockers shape it: placing a pak model, cone or lamp redrew it too, ~0.6 s a click on the dam level (PO
        // 2026-12-18: "placing models down is laggy")
        string key = WaterShapeKey();
        if (key != _waterShapeKey) { _waterShapeKey = key; _waterStale = _water.Bodies.Count > 0; }
        UpdateRequired();
        _dirty = true;
        UpdateSavedLabel();
        UpdateDirtLabel();
        UpdateProps();
    }
}
