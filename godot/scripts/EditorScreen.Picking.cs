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

    /// <summary>Two pieces' boxes meet (up to 3 cm apart, turned pieces too): no direction separates them.</summary>
    static bool Touches(PlacedObject a, PlacedObject b)
    {
        const float gap = 3;
        var d = Centre(b) - Centre(a);
        if (d.Length() > (a.Size.Length() + b.Size.Length()) / 2 + gap) return false;
        var (ax, ay, az) = a.UnrealAxes(); var (bx, by, bz) = b.UnrealAxes();
        var A = new[] { ax, ay, az }; var B = new[] { bx, by, bz };
        foreach (var n in A.Concat(B).Concat(A.SelectMany(u => B.Select(v => u.Cross(v)))))
            if (n.LengthSquared() > 0.01f && Mathf.Abs(d.Dot(n.Normalized())) > HalfExtentAlong(a, n.Normalized()) + HalfExtentAlong(b, n.Normalized()) + gap) return false;
        return true;
    }

    /// <summary>A click with a selecting tool. add (Ctrl): the aimed one joins the selection or leaves it; same (double
    /// click): the pieces of its kind connected to it.</summary>
    /// <summary>Playtest 4: a misclick lost several selected pieces. In Move, Rotate and Scale a click beside everything, or one that
    /// just misses a handle, changes nothing (in Scale also with Ctrl held, which there means "one side only": it took the wall
    /// behind the missed handle out). What a click does let go comes back with Ctrl+Z.</summary>
    bool Misclick(Vector2 at, bool ctrl)
    {
        if (_objects.Selected.Count < 2 || !GizmoTool) return false;
        if (_tool == Tool.Scale && ctrl) return true;
        return !ctrl && !AimedInSelection(at) && (_handles.Any(h => h.Screen.Any(p => p.DistanceTo(at) < 24)) || PickObject(at) == null && TerrainProxyAt(at) == null);
    }

    (List<PlacedObject> Pieces, object Step)? _letGo;   // the selection a click replaced, and the last undo step then
    object LastStep => _undo.Count > 0 ? _undo[^1] : null;

    /// <summary>Ctrl+Z right after a click that let several pieces go: they are selected again. False when something was changed since.</summary>
    bool SelectionBack()
    {
        if (_letGo is not var (was, step)) return false;
        _letGo = null;
        if (step != LastStep || !was.All(p => p is TerrainProxy || _objects.Objects.Contains(p)) || was.All(_objects.Selected.Contains)) return false;
        _objects.SetSelection(was); _lookSelected = null; _gizmoAnchor = null; _anchorFor = null;
        UpdateProps(); ShowStatus($"{was.Count} pieces selected again.");
        return true;
    }

    void SelectAt(Vector2 screen, bool add, bool same = false)
    {
        if (Misclick(screen, add)) return;
        var had = _objects.Selected.ToList();
        SelectNow(screen, add, same);
        if (!add && had.Count > 1 && !had.All(_objects.Selected.Contains)) { _letGo = (had, LastStep); ShowStatus($"{had.Count} pieces let go. Ctrl+Z selects them again."); }
    }

    void SelectNow(Vector2 screen, bool add, bool same)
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
        {   // same prefab and material, any size (UX round 5, C), and touching: a zooped row, a floor (playtest 1: it reached across the whole map)
            var kin = _objects.Objects.Where(x => !x.Hidden && !x.Locked && x.PrefabId == o.PrefabId && x.Material == o.Material).ToList();
            var all = new List<PlacedObject> { o }; kin.Remove(o);
            for (int i = 0; i < all.Count; i++)
            {
                var next = kin.Where(x => Touches(all[i], x)).ToList();
                all.AddRange(next); kin.RemoveAll(next.Contains);
            }
            _objects.SetSelection(all);
            ShowStatus(all.Count == 1 ? $"Selected the {o.Prefab?.Name ?? o.PrefabId}: no piece of the same kind and material touches it." : $"Selected {all.Count} connected {o.Prefab?.Name ?? o.PrefabId} pieces.");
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
