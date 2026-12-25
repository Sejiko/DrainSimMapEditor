using System.Linq;
using Godot;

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
        while (_undo.Count > Settings.UndoSteps) _undo.RemoveAt(0);
        _redo.Clear();
    }

    Snapshot Capture() => new(_dirt.Areas.ToArray(), _dirt.Spheres.ToArray(), _objects.Objects.Select(o => o.Clone(same: true)).ToArray(), _water.Bodies.ToArray(),
        _objects.Objects.Select((o, i) => (o, i)).Where(t => _objects.Selected.Contains(t.o)).Select(t => t.i).ToArray(),
        _objects.Selected.OfType<TerrainProxy>().Select(t => new TerrainProxy { PrefabId = "", Material = "", Kind = t.Kind, StrokeId = t.StrokeId, BlobValue = t.BlobValue, WaterValue = t.WaterValue, AreaValue = t.AreaValue }).ToArray(),
        _dirt.Superflat, _project.BaseWorld);

    bool UndoRedo(bool redo)
    {
        if (!redo) _onbSawUndo = true;
        var from = redo ? _redo : _undo;
        var to = redo ? _undo : _redo;
        if (_moving) EndMove();   // (first: a grab that moved nothing takes its own step away)
        if (from.Count == 0) return false;
        to.Add(Capture());
        var s = from[^1]; from.RemoveAt(from.Count - 1);
        _lastOp = null;
        if (s.BaseWorld != _project.BaseWorld) ShowBaseWorld(s.BaseWorld);
        var shown = _propsTarget?.Select(o => _objects.Objects.IndexOf(o)).ToList();
        _objects.Objects.Clear();
        _objects.Objects.AddRange(s.Objects.Select(o => o.Clone(same: true)));
        _objects.Rebuild();
        _water.Bodies.Clear(); _water.Bodies.AddRange(s.Water);
        if (s.Superflat != _dirt.Superflat) { _project.Superflat = _dirt.Superflat = s.Superflat; UpdateFlyFloor(); ShowBounds(); }
        _dirt.SetState(s.Areas, s.Spheres);
        // the selection comes back too, dirt and water included (as far as they are there again)
        var terrain = s.SelectedTerrain.Where(t => t.Kind switch
        {
            TerrainProxy.Kinds.Stroke => _dirt.Spheres.Any(b => b.Stroke == t.StrokeId),
            TerrainProxy.Kinds.Blob => _dirt.Spheres.Contains(t.BlobValue),
            TerrainProxy.Kinds.Water => _water.Bodies.Contains(t.WaterValue),
            _ => _dirt.Areas.Contains(t.AreaValue),
        }).Select(t => new TerrainProxy { PrefabId = "", Material = "", Kind = t.Kind, StrokeId = t.StrokeId, BlobValue = t.BlobValue, WaterValue = t.WaterValue, AreaValue = t.AreaValue,
                                          AreaParts = t.Kind == TerrainProxy.Kinds.Area ? _dirt.GroupOf(t.AreaValue) : null }).ToList();
        foreach (var t in terrain) FitProxy(t);
        _objects.SetSelection(s.Selected.Where(i => i < _objects.Objects.Count).Select(i => _objects.Objects[i]).Concat(terrain));
        if (shown != null)
        {   // the E window's locked or hidden pieces: the same ones, as they are now
            var now = shown.Where(i => i >= 0 && i < _objects.Objects.Count).Select(i => _objects.Objects[i]).ToList();
            _propsTarget = now.Any(o => o.Locked || o.Hidden) ? now : null;
            if (_propsTarget == null && _objects.Selected.Count == 0) _objects.SetSelection(now);
        }
        _waterStale = true;   // one redraw (the dirt's Changed asks for it too)
        ObjectsChanged();
        if (_example == null) DropExample();   // a tutorial example that was taken away does not come back
        return true;
    }
}
