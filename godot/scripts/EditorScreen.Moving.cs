using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Moving the selection with the mouse (the free grab).</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- moving
    void StartMove(Vector2 screen, PlacedObject only = null, bool remember = true, bool keepSelection = false)
    {
        var o = only ?? PickObject(screen);
        if (only != null && !keepSelection) _objects.SetSelection(new[] { only });
        else if (o != null && !_objects.Selected.Contains(o)) _objects.SetSelection(new[] { o });
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object to move it."); return; }
        if (remember) Remember();
        _moving = true;
        _movePrimary = o ?? _objects.Selected.First();
        _moveStart = _objects.Selected.ToDictionary(x => x, x => x.Position);
        // the point under the crosshair is the handle: it follows the aimed surface, so the object keeps where it was
        // grabbed (no jump to its centre) and sinks into the ground when grabbed above its bottom
        var grab = SurfaceAt(screen) ?? _movePrimary.Position;
        _moveGrab = grab - _movePrimary.Position;
        {   // the object's lowest point relative to its position (for resting on what is below)
            var (bx, by, bz) = _movePrimary.UnrealAxes(); var hs = _movePrimary.Size / 2;
            _moveBottom = _movePrimary.TurnedOffset().Z - (Mathf.Abs(bx.Z) * hs.X + Mathf.Abs(by.Z) * hs.Y + Mathf.Abs(bz.Z) * hs.Z);
        }
        var cam = CameraUu();
        _moveHold = Mathf.Max(100, new Vector2(grab.X - cam.X, grab.Y - cam.Y).Length());
        UpdateProps();
    }

    ulong _pendingGrabMs;   // Move tool: when the left button went down on an object (the grab starts GrabDelayMs later)
    Vector2 _pendingGrabAt;
    const ulong GrabDelayMs = 600;   // PO: the hold ring should take longer (was 250 ms)

    void UpdateMove()
    {
        if (_pendingGrabMs != 0 && !_moving)
        {
            bool held = LeftHeld();
            if (!held || _tool != Tool.Move) _pendingGrabMs = 0;
            else if (GizmoDragging) _pendingGrabMs = 0;
            else if (Time.GetTicksMsec() - _pendingGrabMs >= GrabDelayMs) { _pendingGrabMs = 0; StartMove(_pendingGrabAt); }
        }
        if (!_moving) return;
        var at = AimPoint();
        var start = _moveStart[_movePrimary];
        var target = start;
        bool ax = Input.IsKeyLabelPressed(Key.X), ay = Input.IsKeyLabelPressed(Key.Y), az = Input.IsKeyLabelPressed(Key.Z);
        bool locked = ax || ay || az;   // one axis: no sliding over walls / floors, only the held point's move along it
        if (HeldPoint(at, _moveHold) is Vector3 hit)
        {   // the grabbed point stays under the crosshair, held at the holding distance: looking up lifts it, looking down
            // lowers it until it rests on what is below (ground or another object), then it slides closer on that (the
            // wheel pushes / pulls)
            target = hit - _moveGrab;
            if (_snap) target = new Vector3(Mathf.Snapped(target.X, WaterGrid), Mathf.Snapped(target.Y, WaterGrid), target.Z);
        }
        if (_movePrimary.Prefab?.WallMount == true && _moveStart.Count == 1 && !locked
            && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) is var (wp2, wn2) && Mathf.Abs(wn2.Z) < 0.5f)
        {   // slides along walls with its back against them
            _movePrimary.MountAt(wp2, wn2);
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        if (_movePrimary.Prefab?.StandsOn == true && _moveStart.Count == 1 && !locked
            && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) is var (sp2, sn2) && sn2.Z > 0.5f)
        {   // slides over surfaces, standing upright on them
            _movePrimary.StandOn(sn2);
            _movePrimary.Position = sp2 + _movePrimary.UnrealAxes().Z * _movePrimary.BottomLiftUu();
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        if (_movePrimary.Prefab?.Sticks == true && _moveStart.Count == 1 && !locked
            && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) is var (mp, mn))
        {   // a sticking object slides over surfaces and turns with them
            _movePrimary.FaceAlong(mn);
            _movePrimary.Position = mp;
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        var delta = target - start;
        if (_snap && OnWaterGridShape(_movePrimary))
        {   // the group moves so that the first piece's edges land on the water grid
            var probe = _movePrimary.Clone();
            probe.Position = start + delta;
            AlignToWaterGrid(probe, size: false);
            delta = probe.Position - start;
        }
        // one axis held: only that part of the move (after the grid, which shifted the other axes too)
        if (ax) delta = new Vector3(delta.X, 0, 0);
        else if (ay) delta = new Vector3(0, delta.Y, 0);
        else if (az) delta = new Vector3(0, 0, delta.Z);   // Z: up / down only (look up / down); it froze the object before
        foreach (var (o, p) in _moveStart)
        {
            o.Position = p + delta;
            _objects.UpdateTransform(o);
        }
    }

    Vector3 CameraUu() { var g = _camera.GlobalPosition; return new Vector3(g.X * 100, g.Z * 100, g.Y * 100); }

    /// <summary>Where the grabbed point is held for a screen point: on the view ray at the horizontal holding distance,
    /// unless the object would sink into what is below it there; then where the ray meets the height at which the object
    /// rests on that (closer). The two meet without a jump.</summary>
    Vector3? HeldPoint(Vector2 screen, float hold)
    {
        var o = _camera.ProjectRayOrigin(screen); var r = _camera.ProjectRayNormal(screen);
        var from = new Vector3(o.X * 100, o.Z * 100, o.Y * 100);
        var dir = new Vector3(r.X, r.Z, r.Y);
        float flat = new Vector2(dir.X, dir.Y).Length();
        if (flat < 1e-4f) return null;   // straight up or down
        var p = from + dir * (hold / flat);
        var exclude = _objects.BodiesOf(_objects.Selected);
        for (int i = 0; i < 4; i++)
        {   // the resting height depends on what is under the object there: settle in a few steps
            var objAt = p - _moveGrab + _movePrimary.TurnedOffset();
            float rest = SupportZ(objAt.X, objAt.Y, p.Z - _moveGrab.Z + _moveBottom, exclude) - _moveBottom + _moveGrab.Z;   // grab height when resting
            if (p.Z >= rest - 0.5f) return p;
            if (dir.Z >= -1e-4f) return p with { Z = rest };
            float t = (rest - from.Z) / dir.Z;
            if (t <= 0) return p with { Z = rest };
            p = from + dir * t;
        }
        return p;
    }

    /// <summary>Height (uu) of the first surface below a point (objects in `exclude` ignored), else the ground.</summary>
    float SupportZ(float x, float y, float fromZ, Rid[] exclude)
    {
        var top = WorldCoords.FromUnreal(x, y, fromZ + 30);
        using var q = PhysicsRayQueryParameters3D.Create(top, top + Vector3.Down * 200, 1u | ObjectLayer.PickLayer);
        q.Exclude = WithZones(exclude);   // volumes (goal area) are no floor
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count > 0 ? hit["position"].AsVector3().Y * 100 : (float)GroundAt(x, y);
    }

    void EndMove()
    {
        // the gizmo stays where the object went (it is anchored where the object was clicked)
        if (_gizmoAnchor is Vector3 ga && _movePrimary != null && _moveStart != null && _moveStart.TryGetValue(_movePrimary, out var ms))
            _gizmoAnchor = ga + (_movePrimary.Position - ms);
        _moving = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _objects.Rebuild();   // colliders follow
        Prof("release: objects rebuild", sw); sw.Restart();
        ObjectsChanged();
        Prof("release: objects changed", sw);
    }

    /// <summary>Duplicate tool: a copy of the aimed object appears next to it and is grabbed like with Move (it drops where
    /// the button is let go).</summary>
    void StartDuplicate(Vector2 at)
    {
        if (_objects.Selected.Count > 1 && PickObject(at) is PlacedObject aimedSel && _objects.Selected.Contains(aimedSel))
        {   // on a selected object: the whole selection is copied and grabbed together (PO)
            var srcs = _objects.Selected.ToList();
            if (srcs.Any(x => x is TerrainProxy)) { ShowStatus("Dirt and water can't be duplicated yet: select objects only."); return; }
            if (srcs.Any(x => x.Prefab?.Unique == true)) { ShowStatus("The player start and the truck spawn exist only once."); return; }
            Remember();
            // the copies start next to the group on the player's side, not inside it
            var toCam = CameraUu() - (aimedSel.Position + aimedSel.TurnedOffset());
            var towards = new Vector3(toCam.X, toCam.Y, 0).Normalized();
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var x in srcs)
            {
                var (cx, cy, _) = x.UnrealAxes();
                float c = (x.Position + x.TurnedOffset()).Dot(towards);
                float h = (Mathf.Abs(cx.Dot(towards)) * x.Size.X + Mathf.Abs(cy.Dot(towards)) * x.Size.Y) / 2;
                lo = Mathf.Min(lo, c - h); hi = Mathf.Max(hi, c + h);
            }
            var shift = towards * (hi - lo + 20);
            var copies = srcs.Select(x => { var c = x.Clone(); c.Position += shift; return c; }).ToList();
            _objects.Objects.AddRange(copies);
            _objects.SetSelection(copies);
            _objects.Rebuild();
            StartMove(at, copies[srcs.IndexOf(aimedSel)], remember: false, keepSelection: true);
            ShowStatus($"Copy of the {copies.Count} selected objects: move them and let go to drop them.");
            return;
        }
        if (PickObject(at) is PlacedObject dsrc && dsrc.Prefab != null)
        {
            if (dsrc.Prefab.Unique) { ShowStatus("The player start and the truck spawn exist only once."); return; }
            // the copy appears on the original and is grabbed like with Move: it follows the crosshair
            // and drops where the button is let go
            Remember();
            var copy = dsrc.Clone();
            {   // it starts next to the original on the player's side, not inside it
                var toCam = CameraUu() - (copy.Position + copy.TurnedOffset());
                var towards = new Vector3(toCam.X, toCam.Y, 0).Normalized();
                var (cx, cy, _) = copy.UnrealAxes();
                float depth = Mathf.Abs(cx.Dot(towards)) * copy.Size.X + Mathf.Abs(cy.Dot(towards)) * copy.Size.Y;
                copy.Position += towards * (depth + 20);
            }
            _objects.Objects.Add(copy);
            _objects.Rebuild();
            StartMove(at, copy, remember: false);
            ShowStatus($"Copy of the {dsrc.Prefab.Name}: move it and let go to drop it.");
        }
        else ShowStatus("Aim at an object to copy it.");
    }
}
