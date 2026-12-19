using System;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>What follows a change of the objects, water or dirt: the drawn water, the needs, the labels, the panel.</summary>
public partial class EditorScreen
{
    (int Pieces, int Bodies) _waterShapeKey;

    /// <summary>What the export's water depends on (SceneExporter.WriteImages): the water-holding building pieces and
    /// water blockers, with their place, turn, size and settings; and the water bodies. Two hashes: a change of the
    /// pieces also means the fill's blocker boxes and a pool's overflow are out of date.</summary>
    (int Pieces, int Bodies) WaterShapeKey()
    {
        var pieces = new HashCode();
        foreach (var o in _objects.Objects)
            if (o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater || o.PrefabId == "water_blocker")
            {
                pieces.Add(o.PrefabId); pieces.Add(o.Position); pieces.Add(o.Size); pieces.Add(o.Yaw); pieces.Add(o.Pitch); pieces.Add(o.Roll);
                if (o.Settings != null) foreach (var kv in o.Settings) { pieces.Add(kv.Key); pieces.Add(kv.Value); }
            }
        var bodies = new HashCode();
        foreach (var b in _water.Bodies) bodies.Add(b);
        return (pieces.ToHashCode(), bodies.ToHashCode());
    }
    /// <summary>Objects, water or dirt changed: everything that follows them (water, needs, labels, the panel).</summary>
    void ObjectsChanged()
    {
        ObjectsEdited();
        UpdateProps();
    }

    /// <summary>ObjectsChanged without rebuilding the properties panel: for a change typed into that panel (rebuilding
    /// it would take the field being typed in away).</summary>
    void ObjectsEdited()
    {
        InvalidateAim();
        _fillPreviewAt = null; _poolPreview = null; _previewWorld++;   // pieces changed: the fill preview searches again
        _previewCancel?.Cancel();   // (a search still running is out of date)
        // the drawn water is the export's: walls cut it (redrawn once per frame at most). Only pieces that hold water and
        // water blockers shape it: placing a pak model, cone or lamp redrew it too, ~0.6 s a click on the dam level (PO
        // 2026-12-18: "placing models down is laggy")
        var key = WaterShapeKey();
        if (key.Pieces != _waterShapeKey.Pieces) _objects.ShapeChanged();   // e.g. "water flows around it" toggled
        if (key != _waterShapeKey) { _waterShapeKey = key; _waterStale = _water.Bodies.Count > 0; }
        UpdateRequired();
        _dirty = true;
        UpdateSavedLabel();
        UpdateDirtLabel();
    }
}
