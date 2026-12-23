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
        _moving = true; _moveMode = 0; _moveWheel = false;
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
        var body = _objects.BodiesOf(_objects.Selected);
        if (SurfaceHitAt(screen, body) is var (hp, hn) && hp.DistanceTo(cam) < MoveReach) OnSurface(hp, hn, body);   // where it starts from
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
        var body = _objects.BodiesOf(_objects.Selected);
        bool ax = Input.IsKeyLabelPressed(Key.X), ay = Input.IsKeyLabelPressed(Key.Y), az = Input.IsKeyLabelPressed(Key.Z);
        bool locked = ax || ay || az;   // one axis: no sliding over walls / floors, only the held point's move along it
        if (_movePrimary.Prefab?.WallMount == true && _moveStart.Count == 1 && !locked
            && SurfaceHitAt(at, body) is var (wp2, wn2) && Mathf.Abs(wn2.Z) < 0.5f)
        {   // slides along walls with its back against them
            _movePrimary.MountAt(wp2, wn2);
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        if (_movePrimary.Prefab?.StandsOn == true && _moveStart.Count == 1 && !locked
            && SurfaceHitAt(at, body) is var (sp2, sn2) && sn2.Z > 0.5f)
        {   // slides over surfaces, standing upright on them
            _movePrimary.StandOn(sn2);
            _movePrimary.Position = sp2 + _movePrimary.UnrealAxes().Z * _movePrimary.BottomLiftUu();
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        if (_movePrimary.Prefab?.Sticks == true && _moveStart.Count == 1 && !locked
            && SurfaceHitAt(at, body) is var (mp, mn))
        {   // a sticking object slides over surfaces and turns with them
            _movePrimary.FaceAlong(mn);
            _movePrimary.Position = mp;
            _objects.UpdateTransform(_movePrimary);
            return;
        }
        bool terrain = _moveStart.Keys.Any(k => k is TerrainProxy);
        target = terrain ? OnPlane(at) : !locked && !_moveWheel && SurfaceHitAt(at, body) is var (hp, hn) && hp.DistanceTo(CameraUu()) < MoveReach
            ? OnSurface(hp, hn, body) : InHand(at);
        var delta = target - start;
        if (terrain) delta = new Vector3(Mathf.Snapped(delta.X, (float)V), Mathf.Snapped(delta.Y, (float)V), 0);   // whole dirt columns
        else if (_snap && OnWaterGridShape(_movePrimary))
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

    // ---- where the moved piece goes (round 3, 7): it stands where the crosshair points; X / Y / Z, the wheel or the open
    // sky hold it in the air at a distance instead
    int _moveMode;             // 0 just grabbed, 1 on the surface under the crosshair, 2 held in the air
    bool _moveWheel;           // the wheel took over: held at its distance until let go
    Vector3 _moveHit0, _moveShift0;   // surface: where it was aimed at first, and how far the piece was from standing there
    const float MoveReach = 8000;     // uu: farther away the ground is no place to send it

    /// <summary>Standing at the aimed spot: on a floor its middle there, at a wall beside it, touching. The piece does not
    /// jump there when it is grabbed: its distance to that spot closes while the crosshair moves on.</summary>
    Vector3 OnSurface(Vector3 hit, Vector3 normal, Rid[] body)
    {
        var o = _movePrimary; var now = o.Position; var off = o.TurnedOffset();
        float low = now.Z - o.HalfHeightUu();
        bool floor = normal.Z >= 0.5f, wall = Mathf.Abs(normal.Z) < 0.5f;
        var spot = hit - off;
        if (wall) { var n = new Vector3(normal.X, normal.Y, 0).Normalized(); spot += n * (HalfExtentAlong(o, n) + 0.5f); }
        float under = floor ? hit.Z : hit.Z - 25;   // look for the floor from here down
        float Stand(Vector3 p, float from) => SupportZ(p.X + off.X, p.Y + off.Y, from, body) + o.HalfHeightUu();
        if (_moveMode != 1)
        {
            _moveMode = 1; _moveHit0 = hit;
            _moveShift0 = new Vector3(now.X - spot.X, now.Y - spot.Y, now.Z - Stand(now, low));
        }
        float gone = hit.DistanceTo(_moveHit0), way = Mathf.Min(_moveShift0.Length() * 1.5f, 400);
        if (gone < 1) return now;
        float left = way < 1 ? 0 : Mathf.Clamp(1 - gone / way, 0, 1);
        var p = new Vector3(spot.X + _moveShift0.X * left, spot.Y + _moveShift0.Y * left, 0);
        if (_snap && (floor || OnWaterGridShape(o))) p = new Vector3(Mathf.Snapped(p.X, WaterGrid), Mathf.Snapped(p.Y, WaterGrid), 0);
        return p with { Z = Stand(p, Mathf.Lerp(under, low, left)) + _moveShift0.Z * left };
    }

    /// <summary>Held in the air at a distance: looking up lifts it, looking down lowers it until it rests on something.</summary>
    Vector3 InHand(Vector2 at)
    {
        TakeInHand(at);
        if (HeldPoint(at, _moveHold) is not Vector3 p) return _movePrimary.Position;
        var t = p - _moveGrab;
        return _snap ? new Vector3(Mathf.Snapped(t.X, WaterGrid), Mathf.Snapped(t.Y, WaterGrid), t.Z) : t;
    }

    /// <summary>From standing on a surface to held in the air, without a jump: its distance now is the one it is held at.</summary>
    void TakeInHand(Vector2 at)
    {
        if (_moveMode == 1)
        {
            var o = _camera.ProjectRayOrigin(at) * 100; var r = _camera.ProjectRayNormal(at);
            var cam = CameraUu(); var c = Centre(_movePrimary);
            float flat = new Vector2(r.X, r.Z).Length();
            _moveHold = Mathf.Max(100, new Vector2(c.X - cam.X, c.Y - cam.Y).Length());
            if (flat > 1e-4f) _moveGrab = new Vector3(o.X, o.Z, o.Y) + new Vector3(r.X, r.Z, r.Y) * (_moveHold / flat) - _movePrimary.Position;
        }
        _moveMode = 2;
    }

    /// <summary>The wheel while moving: push away or pull closer (held in the air from then on).</summary>
    void HoldByWheel(int dir)
    {
        if (_moveStart.Keys.Any(k => k is TerrainProxy)) { ShowStatus("Dirt and water stay on the ground."); return; }
        TakeInHand(AimPoint());
        _moveWheel = true;
        _moveHold = Mathf.Clamp(_moveHold * (dir > 0 ? 1.1f : 1 / 1.1f), 100, 15000);
    }

    /// <summary>Dirt or water in the selection: the grabbed point slides on its own height (the ground under the crosshair is
    /// the dirt being moved).</summary>
    Vector3 OnPlane(Vector2 at)
    {
        var o = _camera.ProjectRayOrigin(at) * 100; var r = _camera.ProjectRayNormal(at);
        float z = _moveStart[_movePrimary].Z + _moveGrab.Z;
        if (Mathf.Abs(r.Y) < 1e-3f) return _movePrimary.Position;
        float t = (z - o.Y) / r.Y;
        return t <= 0 || t > MoveReach * 2 ? _movePrimary.Position : new Vector3(o.X + r.X * t, o.Z + r.Z * t, z) - _moveGrab;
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
        var aimedSel = PickObject(at);
        if (aimedSel == null && TerrainProxyAt(at) is TerrainProxy atp)
        {   // dirt or water (round 3, 14): alone, or with the selection it is part of
            aimedSel = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault(x => SameTerrain(x, atp));
            if (aimedSel == null) { aimedSel = atp; _objects.SetSelection(new[] { aimedSel }); }
        }
        if (aimedSel != null && _objects.Selected.Contains(aimedSel) && (_objects.Selected.Count > 1 || aimedSel is TerrainProxy))
        {   // on a selected object: the whole selection is copied and grabbed together (PO)
            var srcs = _objects.Selected.ToList();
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
            if (srcs.Any(x => x is TerrainProxy)) shift = new Vector3(Mathf.Ceil(Mathf.Abs(shift.X) / 30) * 30 * Mathf.Sign(shift.X), Mathf.Ceil(Mathf.Abs(shift.Y) / 30) * 30 * Mathf.Sign(shift.Y), 0);
            var copies = AddCopies(srcs, shift);
            StartMove(at, copies[srcs.IndexOf(aimedSel)], remember: false, keepSelection: true);
            ShowStatus($"{(copies.Count == 1 ? "Copy" : $"Copies of {copies.Count} pieces")}: move and let go to drop.");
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
