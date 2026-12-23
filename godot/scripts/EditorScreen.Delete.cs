using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Duplicating and deleting, and removing the dirt or water under the crosshair.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- duplicate / delete
    void Duplicate()
    {
        if (_objects.Selected.Count == 0 && Targets() is { Count: > 0 } aimed) _objects.SetSelection(aimed);
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object (or select some) to duplicate it."); return; }
        if (_objects.Selected.Any(o => o.Prefab?.Unique == true)) { ShowStatus("The player start and the truck spawn exist only once."); return; }
        Remember();
        float by = _objects.Selected.Any(o => o is TerrainProxy) ? 90 : 100;   // whole dirt columns
        var copies = AddCopies(_objects.Selected.ToList(), new Vector3(by, by, 0));
        SetTool(Tool.Move);
        ShowStatus($"Duplicated {copies.Count} object(s). Hold left on one to move them.");
        ObjectsChanged();
    }

    /// <summary>Copies of these pieces, moved by `shift` (with dirt or water: whole 30 cm columns), in the level and selected.</summary>
    List<PlacedObject> AddCopies(List<PlacedObject> of, Vector3 shift)
    {
        var copies = new List<PlacedObject>();
        foreach (var o in of)
            if (o is TerrainProxy tp) copies.Add(CopyTerrain(tp, shift));
            else { var c = o.Clone(); c.Position += shift; _objects.Objects.Add(c); copies.Add(c); }
        if (of.Any(o => o is TerrainProxy))
        {
            _dirt.Rebuild(); _water.RebuildSoon();
            foreach (var t in copies.OfType<TerrainProxy>()) FitProxy(t);
        }
        _objects.SetSelection(copies);
        _objects.Rebuild();
        return copies;
    }

    /// <summary>Delete tool, a left click: the object (or dirt / water) under the crosshair; when it is part of the
    /// selection, the whole selection (PO). Another object goes alone and the selection stays.</summary>
    void DeleteAt(Vector2 screen)
    {
        if (AimedInSelection(screen)) { DeleteSelection(); return; }
        if (BallBeforeObject(screen)) { RemoveAimedTerrain(screen); return; }
        if (WaterBeforeObject(screen)) { RemoveWaterAt(screen); return; }
        if (PickObject(screen) is not PlacedObject o)
        {
            if (!RemoveAimedTerrain(screen)) ShowStatus("Aim at an object, dirt or water to delete it.");
            return;
        }
        Remember();
        _objects.Objects.Remove(o);
        _objects.SetSelection(_objects.Selected.Where(x => x != o).ToList());
        _objects.Rebuild();
        ShowStatus($"Deleted the {o.Prefab?.Name ?? o.PrefabId}. Ctrl+Z brings it back.");
        ObjectsChanged();
    }

    // ---------------------------------------------------------------- removing dirt and water
    enum Terrain { None, Water, Ball, Area }

    /// <summary>The dirt ball (or brush stroke) the crosshair's ray hits, and how far away (uu); null when the ray hits
    /// something else first. Water has no collider: a ball under water is hit through it.</summary>
    (int Index, float Dist)? AimedBall(Vector2 screen) => AimMemo("ball", screen, () => AimedBallNow(screen));

    (int Index, float Dist)? AimedBallNow(Vector2 screen)
    {
        var hit = Ray(screen, 1u);
        if (hit.Count == 0) return null;
        var g = hit["position"].AsVector3();
        double ux = g.X * 100, uy = g.Z * 100, uz = g.Y * 100;
        double vx = ux / Formats.GameUnits.Voxel, vy = uy / Formats.GameUnits.Voxel, vz = Formats.GameUnits.WorldZToVoxel(uz);
        int ball = -1; double best = 1.5;   // voxels outside the ball's surface still count as hitting it
        foreach (var (i, j, lo, hi) in BallBoxes())
        {   // a stroke counts as its whole tube (its points can lie far apart), a loose ball as itself; only those whose
            // box (grown by the 1.5 voxels) holds the hit are measured
            if (vx < lo.X - best || vy < lo.Y - best || vz < lo.Z - best || vx > hi.X + best || vy > hi.Y + best || vz > hi.Z + best) continue;
            double d = j == i ? DirtAreas.StrokeDistance(new[] { _dirt.Spheres[i] }, vx, vy, vz) : DirtAreas.StrokeDistance(_dirt.Spheres.GetRange(i, j - i + 1), vx, vy, vz);
            if (d < best) { best = d; ball = i; }
        }
        return ball < 0 ? null : (ball, g.DistanceTo(_camera.ProjectRayOrigin(screen)) * 100);
    }

    /// <summary>Each loose ball and each stroke (first and last sphere index) with its bounding box in voxels, balls'
    /// radius included; kept while the dirt is the same.</summary>
    List<(int First, int Last, Vector3 Lo, Vector3 Hi)> BallBoxes()
    {
        if (_ballBoxes != null && _ballBoxesVersion == _dirt.Version) return _ballBoxes;
        var boxes = new List<(int, int, Vector3, Vector3)>();
        var s = _dirt.Spheres;
        for (int i = 0; i < s.Count; i++)
        {
            int j = i; while (s[i].Stroke > 0 && j + 1 < s.Count && s[j + 1].Stroke == s[i].Stroke) j++;
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var hi = -lo;
            for (int k = i; k <= j; k++)
            {
                var r = (float)s[k].R;
                lo = lo.Min(new Vector3((float)s[k].X - r, (float)s[k].Y - r, (float)s[k].Z - r));
                hi = hi.Max(new Vector3((float)s[k].X + r, (float)s[k].Y + r, (float)s[k].Z + r));
            }
            boxes.Add((i, j, lo, hi));
            i = j;
        }
        _ballBoxesVersion = _dirt.Version;
        return _ballBoxes = boxes;
    }
    List<(int First, int Last, Vector3 Lo, Vector3 Hi)> _ballBoxes;
    int _ballBoxesVersion;

    /// <summary>A dirt ball is aimed at and nothing (no object) stands in front of it.</summary>
    bool BallBeforeObject(Vector2 screen) => AimedBall(screen) is { } b && b.Dist <= ObjectDist(screen) + 1;

    /// <summary>The dirt or water under the crosshair: water when the aimed column holds some, else the dirt ball the
    /// ground ray hits, else the topmost dirt area in that column whose top is where the ray hit.</summary>
    (Terrain Kind, int Index) AimedTerrain(Vector2 screen)
    {
        // a ball under water: the ball (the visible dirt; the water is removed by aiming beside it)
        if (AimedBall(screen) is { } ab) return (Terrain.Ball, ab.Index);
        if (AimedWater(screen) != null) return (Terrain.Water, 0);
        return AimedArea(screen);
    }

    /// <summary>Every piece of dirt and water at the aim, in AimedTerrain's order (ball, water, area): V cycles
    /// through them (PO: water over a dirt area could not be reached).</summary>
    List<(Terrain Kind, int Index)> AimedTerrains(Vector2 screen)
    {
        var list = new List<(Terrain, int)>();
        if (AimedBall(screen) is { } ab) list.Add((Terrain.Ball, ab.Index));
        if (AimedWater(screen) != null) list.Add((Terrain.Water, 0));
        if (AimedArea(screen) is { Kind: Terrain.Area } ar) list.Add(ar);
        return list;
    }

    (Terrain Kind, int Index) AimedArea(Vector2 screen) => AimMemo("area", screen, () => AimedAreaNow(screen));

    (Terrain Kind, int Index) AimedAreaNow(Vector2 screen)
    {
        var hit = Ray(screen, 1u);
        if (hit.Count == 0) return (Terrain.None, -1);
        // 2 cm into the dirt: a hit on an area's side lies exactly on its border and fell into the next column
        var g = hit["position"].AsVector3() + _camera.ProjectRayNormal(screen) * 0.02f;
        double vx = g.X * 100 / Formats.GameUnits.Voxel, vy = g.Z * 100 / Formats.GameUnits.Voxel, uz = g.Y * 100;
        int cx = (int)Math.Floor(vx), cy = (int)Math.Floor(vy), area = -1;
        double top = double.MinValue;
        for (int i = 0; i < _dirt.Areas.Count; i++)
        {
            if (!_dirt.Areas[i].Covers(cx, cy)) continue;
            double t = _dirt.TopUu(i, cx, cy);
            if (!double.IsNaN(t) && t >= top && t >= uz - 40) { top = t; area = i; }
        }
        return area >= 0 ? (Terrain.Area, area) : (Terrain.None, -1);
    }

    static string TerrainName(Terrain k) => k switch { Terrain.Water => "water", Terrain.Ball => "brush dirt", Terrain.Area => "dirt area", _ => "" };

    /// <summary>Remove the dirt or water under the crosshair. True when something was removed.</summary>
    bool RemoveAimedTerrain(Vector2 screen)
    {
        var (kind, i) = AimedTerrain(screen);
        switch (kind)
        {
            case Terrain.Water: RemoveWaterAt(screen); return true;
            case Terrain.Ball: _dirt.RemoveSphere(i); break;
            case Terrain.Area: _dirt.RemoveArea(i); break;
            default: return false;
        }
        ShowStatus($"Removed the {TerrainName(kind)}. Ctrl+Z brings it back.");
        return true;
    }

    void DeleteSelection()
    {
        if (_objects.Selected.Any(o => o is TerrainProxy))
        {   // dirt / water and objects selected together go together, as one undo step (the objects stayed before)
            int objs = _objects.Selected.Count(o => o is not TerrainProxy);
            DeleteSelectedTerrain();
            if (objs == 0) return;
            DeleteObjects(remember: false);
            ShowStatus($"Deleted the selection ({objs} object(s) with the dirt / water). Ctrl+Z brings it back.");
            return;
        }
        if (_objects.Selected.Count == 0 && BallBeforeObject(AimPoint())) { RemoveAimedTerrain(AimPoint()); return; }
        if (_objects.Selected.Count == 0 && WaterBeforeObject(AimPoint())) { RemoveWaterAt(AimPoint()); return; }
        if (_objects.Selected.Count == 0 && Targets() is { Count: > 0 } aimed) _objects.SetSelection(aimed);
        if (_objects.Selected.Count == 0 && RemoveAimedTerrain(AimPoint())) return;
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object, dirt or water (or select objects) to delete it."); return; }
        DeleteObjects(remember: true);
    }

    void DeleteObjects(bool remember)
    {
        if (remember) Remember();
        int n = _objects.Selected.Count;
        _objects.Objects.RemoveAll(o => _objects.Selected.Contains(o));
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _objects.Rebuild();
        ShowStatus($"Deleted {n} object(s). Ctrl+Z brings them back.");
        ObjectsChanged();
    }
}
