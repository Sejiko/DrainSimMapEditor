using System;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Round 3, 39 and 40: the right mouse button goes one step back in every tool (a running drag, then the tool, then
/// the selection), and Del never removes something you do not see.</summary>
public partial class EditorScreen
{
    /// <summary>Right click: a running drag is cancelled (everything as before it); else the tool is put away; else the
    /// selection is cleared.</summary>
    void StepBack()
    {
        if (CancelDrag()) { ShowStatus("Cancelled."); UpdateKeymap(); return; }
        if (_tool != Tool.Select) { SetTool(Tool.Select); return; }
        if (_objects.Selected.Count == 0) return;
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _lookSelected = null;
        UpdateProps();
        ShowStatus("");
    }

    /// <summary>Stop whatever is being dragged and take back what it did. False when nothing was dragged.</summary>
    bool CancelDrag()
    {
        if (_pendingGrabMs != 0) { _pendingGrabMs = 0; return true; }
        if (_zoopStart != null) { _zoopStart = null; _zoopRow = null; _zoopCount = 0; _zoopAxis = -1; return true; }
        if (_selStart != null)
        {
            _selStart = null; _previewRect = null; _previewTerrain.Clear(); _objects.SetPreview(null);
            if (_selBox != null) _selBox.Visible = false;
            return true;
        }
        if (_dragStart.HasValue) { _dragStart = null; _sweptDirt = null; _dirt.ShowPreview(null); return true; }
        if (_waterStart.HasValue) { _waterStart = null; _waterEnd = null; _water.ShowPreview(null); return true; }
        if (_sphereStroke) { _sphereStroke = false; _strokePath.Clear(); _dirt.ShowStrokePreview(null); return true; }
        if (!_moving && !GizmoDragging && !_goalDrag) return false;
        bool lifted = _poolLifted;
        _moving = false; _dropNote = null; _copyOf = null; _copyNear = false; _goalDrag = false; _poolDrag = false; _gaugeDrag = false; _poolLifted = false;
        _dragHandle = -1; _gizmoStart = null; _stretchDrag = false;
        _objects.ResizeLive = false;
        _camera.InputEnabled = !ToolMenusOpen;
        // the state from before the drag, without leaving a step to redo (and it is not the tutorial's undo)
        bool saw = _onbSawUndo;
        UndoRedo(redo: false);
        if (_redo.Count > 0) _redo.RemoveAt(_redo.Count - 1);
        _onbSawUndo = saw;
        if (lifted) _water.RebuildSoon();
        UpdateProps();
        return true;
    }

    /// <summary>Del: what the crosshair is on, when that is not part of the selection; else the selection, but only when
    /// some of it is in view.</summary>
    void DeleteKey()
    {
        var at = AimPoint();
        if (DirtTool || _tool == Tool.Water)
        {   // these tools remove dirt and water only (Del took a wall selected earlier with another tool)
            if (!AimedInSelection(at) && AimedTerrain(at).Kind != Terrain.None) { RemoveAimedTerrain(at); return; }
            if (_objects.Selected.Count > 0 && _objects.Selected.All(x => x is TerrainProxy && InView(x))) { DeleteSelection(); return; }
            ShowStatus("Aim at dirt or water to remove it. (Objects: Q > Select or Delete.)");
            return;
        }
        if (_objects.Selected.Count == 0) { DeleteSelection(); return; }
        if (!AimedInSelection(at) && (PickObject(at) != null || AimedTerrain(at).Kind != Terrain.None)) { DeleteAt(at); return; }
        if (_objects.Selected.Any(InView)) { DeleteSelection(); return; }
        var o = _objects.Selected.OrderBy(x => Centre(x).DistanceTo(CameraUu())).First();
        int n = _objects.Selected.Count;
        var to = Centre(o) - CameraUu();
        ShowStatus($"Nothing deleted: the selection ({(n == 1 ? o is TerrainProxy tp ? tp.Name : o.Prefab?.Name ?? o.PrefabId : $"{n} pieces")}) is out of view or behind something, {to.Length() / 100:0} m {Direction(to)}. Look at it, or clear it with a right click.");
    }

    /// <summary>Some of the object is on the screen (its middle or a corner of its box) and nothing stands before it there.</summary>
    bool InView(PlacedObject o)
    {
        var (ax, ay, az) = o.UnrealAxes();
        var h = o.Size / 2; var c = Centre(o);
        Godot.Collections.Array<Rid> own = null;
        var view = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size);
        for (int i = -1; i < 8; i++)
        {
            var p = i < 0 ? c : c + ax * ((i & 1) != 0 ? h.X : -h.X) + ay * ((i & 2) != 0 ? h.Y : -h.Y) + az * ((i & 4) != 0 ? h.Z : -h.Z);
            if (Behind(p) || !view.HasPoint(Screen(p))) continue;
            own ??= WithZones(_objects.BodiesOf(new[] { o }));
            var q = i < 0 ? p : p.Lerp(c, 0.04f);   // a little inside, so a neighbour's face or the ground does not hide the corner
            using var see = PhysicsRayQueryParameters3D.Create(_camera.GlobalPosition, G(q), 1u | ObjectLayer.PickLayer, own);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(see);
            if (hit.Count == 0 || hit["position"].AsVector3().DistanceTo(_camera.GlobalPosition) >= G(q).DistanceTo(_camera.GlobalPosition) - (o is TerrainProxy ? Mathf.Max(0.6f, h.Length() / 100 * 1.2f) : 0.1f)) return true;
        }
        // so near or big that every corner is off the screen: standing in it, or the crosshair on it
        var inv = CameraUu() - c;
        return Mathf.Abs(inv.Dot(ax)) <= h.X && Mathf.Abs(inv.Dot(ay)) <= h.Y && Mathf.Abs(inv.Dot(az)) <= h.Z;
    }

    /// <summary>Where a direction (Unreal) lies from the view: in front, behind you, to the left or right.</summary>
    string Direction(Vector3 to)
    {
        var f = -_camera.GlobalBasis.Z; var r = _camera.GlobalBasis.X;
        float ahead = to.X * f.X + to.Y * f.Z, right = to.X * r.X + to.Y * r.Z;
        if (Mathf.Abs(right) > Mathf.Abs(ahead)) return right > 0 ? "to your right" : "to your left";
        return ahead > 0 ? "ahead" : "behind you";
    }
}
