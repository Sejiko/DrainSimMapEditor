using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>What the tools act on: picking objects and the surface under the crosshair.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- picking
    /// <summary>The aim ray as a physics-style result (position, normal, rid; empty when nothing), read from the shared
    /// aim model (00-a): the mask says what is looked for, see KindsOfMask.</summary>
    Godot.Collections.Dictionary Ray(Vector2 screen, uint mask, Rid[] exclude = null)
    {
        var (kinds, blockers) = KindsOfMask(mask);
        return AimDict(Aim(screen, kinds, blockers, AimMaxM, exclude));
    }
    static Godot.Collections.Dictionary AimDict(AimHit? h) => h is AimHit a
        ? new Godot.Collections.Dictionary { ["position"] = a.Position, ["normal"] = a.Normal, ["rid"] = a.Rid }
        : new Godot.Collections.Dictionary();

    /// <summary>The object the tools act on: the nearest pickable one in front of dirt and ground, or the one V cycled to
    /// (feature 8: objects at the same spot).</summary>
    PlacedObject PickObject(Vector2 screen)
    {
        var list = PickCandidates(screen);
        if (list.Count == 0) return null;
        int key = CycleKey(list, screen);
        if (_cycleKey != key) { _cycleKey = key; _cycle = 0; }
        int total = list.Count + AimedTerrains(screen).Count;
        int i = _cycle % total;
        // water whose surface is in front of the object (a pool over a floor piece) comes first: water has no collider, so
        // the ray went through it and a click took the floor under the pool (no Pool gizmo, F7 did nothing)
        if (WaterBeforeObject(screen)) return i >= 1 && i <= list.Count ? list[i - 1] : null;
        return i < list.Count ? list[i] : null;   // null: V cycled to the dirt / water behind (SelectAt takes its box)
    }

    /// <summary>Surface point under the crosshair (ground, dirt or objects) in Unreal uu, null when nothing is hit.</summary>
    Vector3? SurfaceAt(Vector2 screen, Rid[] exclude = null)
    {
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer, exclude);
        if (hit.Count == 0) return null;
        var p = hit["position"].AsVector3();
        return new Vector3(p.X * 100, p.Z * 100, p.Y * 100);
    }

    /// <summary>Surface point and its normal (both Unreal) under the crosshair.</summary>
    (Vector3 Point, Vector3 Normal)? SurfaceHitAt(Vector2 screen, Rid[] exclude = null)
    {
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer, exclude);
        if (hit.Count == 0) return null;
        var p = hit["position"].AsVector3(); var n = hit["normal"].AsVector3();
        return (new Vector3(p.X * 100, p.Z * 100, p.Y * 100), new Vector3(n.X, n.Z, n.Y));
    }

    /// <summary>Snap to the water grid (15 cm; PO: was 0.5 m) and read the surface height again at the snapped spot (on slopes and edges the
    /// height under the crosshair is not the height under the snapped point).</summary>
    Vector3 Snapped(Vector3 uu, Rid[] exclude = null)
    {
        if (!_snap) return uu;
        var s = new Vector3(Mathf.Snapped(uu.X, WaterGrid), Mathf.Snapped(uu.Y, WaterGrid), uu.Z);
        var top = WorldCoords.FromUnreal(s.X, s.Y, uu.Z + 300);
        using var q = PhysicsRayQueryParameters3D.Create(top, top + Vector3.Down * 6, 1u | ObjectLayer.PickLayer);
        q.Exclude = WithZones(exclude);   // volumes (goal area) are no floor
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count > 0) s.Z = hit["position"].AsVector3().Y * 100;
        return s;
    }

    /// <summary>The object (or dirt / water piece) under the crosshair is part of the selection: then a tool click acts on
    /// the whole selection (PO: "when things are selected use the tools also on all of them"). Dirt or water in front of
    /// an object counts first, as in the Delete tool.</summary>
    bool AimedInSelection(Vector2 screen)
    {
        if (_objects.Selected.Count == 0) return false;
        bool terrainFirst = BallBeforeObject(screen) || WaterBeforeObject(screen);
        if (!terrainFirst && PickObject(screen) is PlacedObject o) return _objects.Selected.Contains(o);
        return TerrainProxyAt(screen) is TerrainProxy tp && _objects.Selected.OfType<TerrainProxy>().Any(x => SameTerrain(x, tp));
    }

    /// <summary>A click with a selecting tool. add (Ctrl): the aimed one joins the selection or leaves it; same (double
    /// click): every object of its kind.</summary>
    void SelectAt(Vector2 screen, bool add, bool same = false)
    {
        bool byLook = _lookSelected != null && _objects.Selected.Count == 1 && _objects.Selected.Contains(_lookSelected);
        _lookSelected = null;   // a click selects on purpose: it holds (also in Move / Rotate / Scale)
        PlacedObject o = PickObject(screen);
        if (o == null && TerrainProxyAt(screen) is TerrainProxy tp)
        {   // dirt or water: its box (blue); the same piece clicked again stays the same box
            o = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault(x => SameTerrain(x, tp)) ?? tp;
            same = false;
            ShowStatus($"Selected the {tp.Name}{(tp.CanTurn ? "" : tp.Kind is TerrainProxy.Kinds.Blob ? " (moves and scales evenly)" : (tp.Kind is TerrainProxy.Kinds.Water ? " (moves and resizes in 15 cm cells, no turning)" : " (moves and resizes in 30 cm columns, no turning)"))}.");
        }
        if (same && o != null)
        {   // every object of the same kind: same prefab, size and material
            var all = _objects.Objects.Where(x => !x.Hidden && !x.Locked && x.PrefabId == o.PrefabId && x.Material == o.Material && (x.Size - o.Size).Length() < 1).ToList();
            _objects.SetSelection(all);
            ShowStatus($"Selected {all.Count} × {o.Prefab?.Name ?? o.PrefabId} (same size and material).");
            UpdateProps();
            return;
        }
        if (add && byLook) _objects.SetSelection(Array.Empty<PlacedObject>());   // the gizmo only looked at it: not chosen yet
        var sel = add ? _objects.Selected.ToList() : new List<PlacedObject>();
        if (o != null) { if (add && sel.Contains(o)) sel.Remove(o); else sel.Add(o); }
        _objects.SetSelection(sel);
        if (add) ShowStatus(sel.Count == 1 ? "1 selected." : $"{sel.Count} selected.");
        UpdateProps();
    }
}
