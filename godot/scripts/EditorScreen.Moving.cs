using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Moving the selection with the mouse (the free grab).</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- moving
    /// <summary>`copyOf`: the originals of the copies that are grabbed, which stand `beside` them. They are held as if the originals themselves
    /// were moved (tutorial test: the copy hung next to the crosshair the whole way).</summary>
    void StartMove(Vector2 screen, PlacedObject only = null, bool remember = true, bool keepSelection = false, List<PlacedObject> copyOf = null, Vector3 beside = default)
    {
        var o = only ?? PickObject(screen);
        if (only != null && !keepSelection) _objects.SetSelection(new[] { only });
        else if (o != null && !_objects.Selected.Contains(o)) _objects.SetSelection(new[] { o });
        if (_objects.Selected.Count == 0) { ShowStatus("Aim at an object to move it."); return; }
        var redo = _redo.ToArray();
        if (remember) Remember();
        _moveStep = remember ? (_undo[^1], redo) : null; _moveHeld = LeftHeld();
        _moving = true; _moveMode = 0; _moveWheel = false;
        _movePrimary = o ?? _objects.Selected.First();
        _copyOf = copyOf; _copyNear = copyOf != null; _copyBeside = beside;
        _moveStart = _objects.Selected.ToDictionary(x => x, x => x.Position - beside);
        _moveTurns = _objects.Selected.ToDictionary(x => x, x => new Vector3(x.Yaw, x.Pitch, x.Roll));
        // the point under the crosshair is the handle: it follows the aimed surface, so the object keeps where it was
        // grabbed (no jump to its centre) and sinks into the ground when grabbed above its bottom
        var grab = SurfaceAt(screen) ?? _moveStart[_movePrimary];
        _moveGrab = grab - _moveStart[_movePrimary]; _moveGrabAt = grab;
        _moveDirs = MoveDirs(_movePrimary, _objects.Selected.Any(x => x is TerrainProxy));
        {   // the object's lowest point relative to its position (for resting on what is below)
            var (bx, by, bz) = _movePrimary.UnrealAxes(); var hs = _movePrimary.Size / 2;
            _moveBottom = _movePrimary.TurnedOffset().Z - (Mathf.Abs(bx.Z) * hs.X + Mathf.Abs(by.Z) * hs.Y + Mathf.Abs(bz.Z) * hs.Z);
        }
        float low = _movePrimary.Position.Z + _moveBottom; var mid = Centre(_movePrimary) - beside; var body = MovedBodies();
        _moveHold = grab.Z - low;
        _moveFree = _movePrimary is not TerrainProxy && low - SupportZ(mid.X, mid.Y, low, body) > 30;
        float far = Mathf.Max(100, ArmFar(grab));
        _moveArm = _moveFree ? far : Mathf.Max(far * 1.6f, far + 150);
        _moveGlide = Vector3.Zero;
        BeginStops();
        if (_movePrimary is not TerrainProxy) Carried(screen, body, out _);   // where it starts from
        UpdateProps();
    }

    List<PlacedObject> _copyOf; Vector3 _copyBeside;   // copies are carried: their originals, and how far beside them they appeared
    bool _copyNear;                                    // the crosshair has not left the originals yet: it looks through them

    /// <summary>What the crosshair looks through: the moved pieces, and the originals of copies until it is off them once.</summary>
    Rid[] MovedBodies()
    {
        var own = _objects.BodiesOf(_objects.Selected);
        return _copyNear ? own.Concat(_objects.BodiesOf(_copyOf)).ToArray() : own;
    }

    bool _moveHeld;   // grabbed with the button down: it drops when the button is up, also when a menu took the release
    (Snapshot Step, Snapshot[] Redo)? _moveStep;   // the undo step of this grab and what could be redone before it
    Dictionary<PlacedObject, Vector3> _moveTurns;

    ulong _pendingGrabMs;   // Move tool: when the left button went down on an object (the grab starts GrabDelayMs later)
    Vector2 _pendingGrabAt;
    const ulong CopyDelayMs = 250;
    ulong GrabDelayMs => (ulong)(Settings.CarryHoldSeconds * 1000);   // 600:   // PO: the hold ring should take longer (was 250 ms)

    /// <summary>Per frame while a piece is grabbed. Alt turns Snap the other way round, like placing.</summary>
    void UpdateMove()
    {
        bool snap = _snap;
        if (_moving && FreeHeld()) _snap = !_snap;
        try { UpdateMoveNow(); } finally { _snap = snap; }
    }

    void UpdateMoveNow()
    {
        if (_pendingGrabMs != 0 && !_moving)
        {
            bool held = LeftHeld();
            if (!held || _tool is not (Tool.Move or Tool.Duplicate)) _pendingGrabMs = 0;
            else if (_tool == Tool.Duplicate) { if (Time.GetTicksMsec() - _pendingGrabMs >= CopyDelayMs) { _pendingGrabMs = 0; StartDuplicate(_pendingGrabAt); } }
            else if (GizmoDragging) _pendingGrabMs = 0;
            else if (Time.GetTicksMsec() - _pendingGrabMs >= GrabDelayMs) { _pendingGrabMs = 0; StartMove(_pendingGrabAt); }
        }
        if (!_moving) return;
        if (_moveHeld && !LeftHeld()) { EndMove(); return; }
        var at = AimPoint();
        var start = _moveStart[_movePrimary];
        var target = start;
        if (_copyNear && SurfaceHitAt(at, _objects.BodiesOf(_objects.Selected)) == SurfaceHitAt(at, MovedBodies())) _copyNear = false;
        var body = MovedBodies();
        bool ax = Keys.Held(Act.AxisX), ay = Keys.Held(Act.AxisY), az = Keys.Held(Act.AxisZ);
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
        if (locked)
        {   // one axis held: along the piece's own arrow, to the spot nearest the crosshair
            int k = ax ? 0 : ay ? 1 : 2; var dir = _moveDirs[k];
            if (AlongAxis(at, _moveGrabAt, dir) is not float t || terrain && k == 2) return;
            if (k == 2)
            {   // down only until it stands on something
                float low = _movePrimary.TurnedOffset().Z + start.Z - _movePrimary.HalfHeightUu();
                float under = SupportZ(start.X + _movePrimary.TurnedOffset().X, start.Y + _movePrimary.TurnedOffset().Y, low, body);
                t = Mathf.Max(t, Mathf.Min(0, under - low));
            }
            if (terrain) t = Mathf.Snapped(t, (float)V);
            else if (_snap)
            {
                t = Mathf.Snapped(t, WaterGrid);
                if (k < 2 && OnWaterGridShape(_movePrimary))
                {
                    var probe = _movePrimary.Clone(); probe.Position = start + dir * t;
                    AlignToWaterGrid(probe, size: false);
                    t = (probe.Position - start).Dot(dir);
                }
            }
            if (!terrain) t = StopAlong(dir, (_movePrimary.Position - start).Dot(dir), t);
            foreach (var (o, p) in _moveStart) { o.Position = p + dir * t; _objects.UpdateTransform(o); }
            return;
        }
        _snapEdge = null;
        Vector3? on = null;
        target = terrain ? OnPlane(at) : Carried(at, body, out on);
        var delta = target - start;
        if (terrain && _copyOf != null) delta += _copyBeside * Mathf.Clamp(1 - delta.Length() / (_copyBeside.Length() * CopyCatchUp + 1), 0, 1);
        if (terrain) delta = new Vector3(Mathf.Snapped(delta.X, (float)V), Mathf.Snapped(delta.Y, (float)V), 0);   // whole dirt columns
        else if (_snap && OnWaterGridShape(_movePrimary))
        {   // the group moves so that the first piece's edges land on the water grid
            var probe = _movePrimary.Clone();
            probe.Position = start + delta;
            AlignToWaterGrid(probe, size: false);
            delta = probe.Position - start;
        }
        var was = _movePrimary.Position - start; bool aimedThere = _moveMode == 1;
        if (!terrain) _moveRaw = delta = HeldBack(_moveRaw, delta, aimedThere);   // (first the way there, then the snap: at a wall that holds it back it lines up)
        if (!terrain && delta.Length() > 1)
        {
            var snapped = SnapMoved(start + delta, on) - start;
            if (snapped != delta && (_onSlabEdge || Fits(snapped))) delta = snapped;
        }
        // a step of more than a hand's breadth (onto a wall, a snap) is seen as a quick glide; the piece itself is there at once
        var step = _movePrimary.Position - (start + delta); float dt = (float)GetProcessDeltaTime();
        _moveGlide = _moveGlide * Mathf.Exp(-18 * dt) + (step.Length() > 30 ? step : Vector3.Zero);
        if (_moveGlide.Length() < 1 || terrain || step.Length() > 30 && WayBlocked(was, delta)) _moveGlide = Vector3.Zero;   // (behind a wall: there at once, not drawn through it)
        foreach (var (o, p) in _moveStart)
        {
            o.Position = p + delta;
            _objects.UpdateTransform(o, _moveGlide);
        }
    }
    Vector3 _moveGlide;   // how far the piece is still drawn from where it is

    // ---- where the moved piece goes (playtest 4: "it jumps around everywhere"; 134 jumps of up to 6 m in six slow sweeps).
    // One rule: it hangs on an arm of fixed length along the view, and a floor nearer than that takes it. So it never runs
    // off to a far spot, and the ways to hold it meet without a step. Farther away: fly there, or the wheel.
    int _moveMode;             // 0 just grabbed, 1 on the surface under the crosshair, 2 in the air at the arm's end
    bool _moveWheel;           // the wheel took over: held at its distance until let go
    bool _moveFree;            // grabbed up in the air, or by the wheel: it does not stand on what is under it
    float _moveArm;            // the arm (uu): to the grabbed point; a piece on the ground can go 1.6 times as far
    Vector3? _moveWall;        // the spot on a wall it is aimed at
    Vector3 _moveHit0, _moveShift0;   // where it was aimed at first, and how far the piece was from standing there
    const float MoveReach = 8000;     // uu: the most a locked axis moves it
    Vector3 _moveGrabAt;              // the point it was grabbed at
    Vector3[] _moveDirs;              // its arrows (X, Y, Z) when it was grabbed

    /// <summary>The directions X, Y and Z stand for: the Move arrows as drawn (along the piece's own length and across it;
    /// dirt and water: the map's axes).</summary>
    Vector3[] MoveDirs(PlacedObject o, bool terrain) => _moveWorldAxes ? ViewFrame(new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) }) : MoveFrame(terrain ? 0 : o.Yaw);

    /// <summary>How far along a line (uu from a point on it) the crosshair is nearest to it; null when it looks along the line.</summary>
    float? AlongAxis(Vector2 at, Vector3 from, Vector3 dir)
    {
        var o = _camera.ProjectRayOrigin(at) * 100; var r = _camera.ProjectRayNormal(at);
        var ro = new Vector3(o.X, o.Z, o.Y); var rd = new Vector3(r.X, r.Z, r.Y); var w = from - ro;
        float b = dir.Dot(rd), den = 1 - b * b;
        if (den < 0.003f) return null;
        float t = (b * w.Dot(rd) - w.Dot(dir)) / den;
        return (from + dir * t - ro).Dot(rd) <= 0 ? null : Mathf.Clamp(t, -MoveReach, MoveReach);
    }

    /// <summary>Where the piece goes for a screen point. On a floor nearer than the arm: standing there, held at the grabbed point; at a wall:
    /// beside it, touching (a piece held in the air goes on past walls). Else at the arm's end, never under the ground. It does
    /// not jump there when it is grabbed: its distance to that spot closes while the crosshair moves on.</summary>
    Vector3 Carried(Vector2 at, Rid[] body, out Vector3? on)
    {
        on = null;
        var o = _movePrimary; var off = o.TurnedOffset(); float half = o.HalfHeightUu();
        var fr = _camera.ProjectRayOrigin(at) * 100; var rd = _camera.ProjectRayNormal(at);
        var from = new Vector3(fr.X, fr.Z, fr.Y); var ray = new Vector3(rd.X, rd.Z, rd.Y);
        bool first = _moveMode == 0;
        var hit = _moveWheel ? null : SurfaceHitAt(at, body); bool climbs = false;
        (float T, float Floor)? stands = _moveFree ? null : Standing(from, ray, hit, body, out climbs);
        if (first && !_moveFree && stands == null && !climbs) _moveArm = Mathf.Max(100, ArmFar(_moveGrabAt));   // grabbed above the eye: it stays as far away
        else if (first && !_moveFree)
            // the flatter the view on that height, the more a small turn moves it: no farther than 12 times the eye's height over it
            _moveArm = Mathf.Clamp(12 * (from.Z - _moveGrabAt.Z), Mathf.Min(_moveArm, _moveGrabAt.DistanceTo(from)), _moveArm);
        if (AlongRay(ray, _moveArm) is not float arm) return o.Position;   // straight up
        var p = from + ray * arm; bool wall = false; Vector3 n = default;
        if (stands is var (st, _) && st < arm) { p = from + ray * st; arm = st; } else stands = null;
        if (stands != null && hit is var (wh, wn) && Mathf.Abs(wn.Z) < 0.5f && (p - wh).Dot(wn) < HalfExtentAlong(o, wn)) arm = wh.DistanceTo(from);   // it would stick in that wall: beside it
        if (hit is var (h, hn) && h.DistanceTo(from) <= arm && (hn.Z >= 0.5f || !_moveFree && Mathf.Abs(hn.Z) < 0.5f) && !(_moveFree && OnThinTop(h)))
        {
            p = h; wall = hn.Z < 0.5f; if (!wall) on = h; stands = null;
            n = new Vector3(hn.X, hn.Y, 0).Normalized();
        }
        _moveMode = on != null || wall || stands != null ? 1 : 2; _moveWall = wall ? p : null;
        float Rest(Vector3 q) => (float)GroundAt(q.X + off.X, q.Y + off.Y) + half;
        Vector3 Grid(Vector3 q) => _snap ? new Vector3(Mathf.Snapped(q.X, WaterGrid), Mathf.Snapped(q.Y, WaterGrid), q.Z) : q;
        if (_moveFree)
        {
            var t = Grid(p - _moveGrab);
            return t with { Z = Mathf.Max(t.Z, Mathf.Max(Rest(t), on is Vector3 f ? f.Z + half : float.MinValue)) };
        }
        // the grabbed point goes under the crosshair (on a high top its middle: the crosshair is on that top)
        var spot = climbs ? p - off : p - _moveGrab;
        if (wall) spot += n * (HalfExtentAlong(o, n) + 0.5f - (spot + off - p).Dot(n));   // touching it
        if (stands is var (_, floor)) { spot.Z = floor + half; on = new Vector3(spot.X + off.X, spot.Y + off.Y, floor); }
        else if (on != null) spot.Z = p.Z + half;
        else if (wall) spot.Z = SupportZ(spot.X + off.X, spot.Y + off.Y, p.Z - 25, body) + half;
        else
        {   // over the ground at the arm's end: it stays standing until the view is clearly above that
            float rest = Rest(spot), up = p.Z - _moveHold - (rest - half);
            spot.Z = rest + (up < 40 ? 0 : up < 80 ? 2 * (up - 40) : up);
        }
        if (first) { _moveHit0 = p; _moveShift0 = o.Position - spot; }
        float gone = p.DistanceTo(_moveHit0), way = Mathf.Min(_moveShift0.Length() * (_copyOf != null ? CopyCatchUp : 1.5f), 400);
        if (gone < 1) return o.Position;
        float left = way < 1 ? 0 : Mathf.Clamp(1 - gone / way, 0, 1);
        var to = spot + _moveShift0 * left;
        if (on != null || OnWaterGridShape(o)) to = Grid(to);
        return to with { Z = Mathf.Max(to.Z, Rest(to)) };
    }

    /// <summary>A standing piece keeps the point it was grabbed at under the crosshair: how far along the view that is, and the floor
    /// it stands on there. (Its middle went to the ground seen behind it: from far away it fell metres behind the mouse, tutorial
    /// test.) Null: the view does not come down to that height. `climbs`: the crosshair is on a top too high to step on: it goes up there.</summary>
    (float T, float Floor)? Standing(Vector3 from, Vector3 ray, (Vector3 At, Vector3 Normal)? hit, Rid[] body, out bool climbs)
    {
        climbs = false;
        var o = _movePrimary; float now = o.Position.Z - o.HalfHeightUu();
        float? top = hit is var (h, hn) && hn.Z >= 0.5f ? h.Z : null;
        float? Far(float floor) => ray.Z < -0.01f && (floor + _moveHold - from.Z) / ray.Z is > 0 and var t ? t : null;
        float Under(float t, float floor)
        {
            var m = from + ray * t - _moveGrab + o.TurnedOffset();
            return Mathf.Max(SupportZ(m.X, m.Y, floor, body), (float)GroundAt(m.X, m.Y));
        }
        if (Far(now) is float t0 && Mathf.Abs(Under(t0, now) - now) < 1 && !(top > now + StepUp)) return (t0, now);   // it stays on its floor
        if (top is float a && Far(a) is float t1 && Mathf.Abs(Under(t1, a) - a) < 1) return (t1, a);                    // the floor under the crosshair
        float f = now, before = now;
        for (int i = 0; i < 6 && Far(f) is float t2; i++) { before = f; f = Under(t2, f); if (Mathf.Abs(f - before) < 0.5f) break; }
        f = Mathf.Max(f, before is var b && Mathf.Abs(f - b) < StepUp ? b : f);   // on an edge: the higher side
        climbs = top > f + StepUp;
        return climbs || Far(f) is not float t3 ? null : (t3, f);
    }
    const float StepUp = 35;
    const float CopyCatchUp = 0.6f;   // a copy is under the crosshair after this part of its way beside the original
    float _moveHold;   // how high over its underside it was grabbed

    /// <summary>On a wall's top: too narrow a floor to pull in a piece that is held in the air (passing over a wall it hopped
    /// towards you and back); it settles on the walls it comes down on instead (SettleOn).</summary>
    bool OnThinTop(Vector3 h) => _objects.Objects.Any(t => IsPiece(t) && Mathf.Min(t.Size.X, t.Size.Y) <= 61 && !_moveStart.ContainsKey(t) && ToBox(t, h).Dist < 2);

    /// <summary>A piece held in the air with its foot close to the top of a piece under it: it lies on that top (a roof on its walls).</summary>
    PlacedObject SettleOn(PlacedObject g)
    {
        float foot = g.Position.Z - g.HalfHeightUu(), best = 31; PlacedObject on = null; var (gx, gy, _) = g.UnrealAxes();
        foreach (var t in _objects.Objects)
        {
            if (_moveStart.ContainsKey(t) || t.Hidden || !IsPiece(t) || !IsUpright(t)) continue;
            float off = Mathf.Abs(Centre(t).Z + t.Size.Z / 2 - foot); if (off >= best) continue;
            var d = Centre(g) - Centre(t); var (tx, ty, _) = t.UnrealAxes();
            if (new[] { gx, gy, tx, ty }.All(n => Mathf.Abs(d.Dot(n)) < HalfExtentAlong(g, n) + HalfExtentAlong(t, n) - 1)) { best = off; on = t; }
        }
        if (on != null) g.Position = g.Position with { Z = Centre(on).Z + on.Size.Z / 2 + g.HalfHeightUu() };
        return on;
    }

    /// <summary>The wheel while moving: push away or pull closer (held in the air from then on).</summary>
    void HoldByWheel(int dir)
    {
        if (_moveStart.Keys.Any(k => k is TerrainProxy)) { ShowStatus("Dirt and water stay on the ground."); return; }
        if (!_moveWheel)
        {   // from where it is now, without a jump
            var at = AimPoint(); var o = _camera.ProjectRayOrigin(at) * 100; var r = _camera.ProjectRayNormal(at);
            var ray = new Vector3(r.X, r.Z, r.Y);
            _moveArm = Mathf.Max(100, ArmFar(Centre(_movePrimary)));
            if (AlongRay(ray, _moveArm) is float t) _moveGrab = new Vector3(o.X, o.Z, o.Y) + ray * t - _movePrimary.Position;
            _moveWheel = _moveFree = true;
        }
        _moveArm = Mathf.Clamp(_moveArm * (dir > 0 ? 1.1f : 1 / 1.1f), 100, 15000);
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

    /// <summary>How far a point is from the camera (uu), as the hand measures it: over the eye's height level (looking up
    /// lifts the piece), below it straight there (playtest 3: measured level, a piece held 5 m away was pushed to the very
    /// bottom when looking down steeply).</summary>
    float ArmFar(Vector3 p) { var d = p - CameraUu(); return d.Z < 0 ? d.Length() : new Vector2(d.X, d.Y).Length(); }

    /// <summary>How far along a view ray (unit, Unreal) the hand is; null straight up.</summary>
    static float? AlongRay(Vector3 ray, float hold)
    {
        float flat = new Vector2(ray.X, ray.Y).Length();
        return ray.Z < 0 ? hold : flat < 1e-4f ? null : hold / flat;
    }

    /// <summary>Playtest 2: a moved building piece snaps to the others like one being placed: flush against a side, its ends
    /// lined up, on a slab's or wall's top at its edges. Its turn stays; Snap off (G, or Alt held) leaves it free.</summary>
    Vector3 SnapMoved(Vector3 at, Vector3? floorHit)
    {
        var o = _movePrimary;
        if (!_snap || !IsPiece(o)) return at;
        var probe = o.Clone(); probe.Position = at;
        _snapSkip = _moveStart.Keys; _keepTurn = true; _onSlabEdge = false;
        try
        {
            if (GapAround(probe) is { } gap) { _onSlabEdge = true; return gap.Position; }   // (the floor under it is no obstacle)
            if (floorHit is Vector3 h && _objects.Objects.FirstOrDefault(t => !_moveStart.ContainsKey(t) && IsPiece(t) && IsUpright(t) && ToBox(t, h).Dist < 2) is { } under
                && (_moveFree ? LineUpOn(probe, under) : LieOnWall(probe, under, h) || StandOnTop(probe, under, h))) return probe.Position;
            if (_moveFree && IsUpright(probe) && SettleOn(probe) is { } roofed) { LineUpOn(probe, roofed); return probe.Position; }
            if (floorHit == null && !_moveFree && _moveWall is Vector3 at0 && _objects.Objects.FirstOrDefault(t => !_moveStart.ContainsKey(t) && IsPiece(t) && IsUpright(t) && ToBox(t, at0).Dist < 2) is { } face)
            {   // aimed at the middle of a side: its middle there, wherever it was grabbed
                var (fx, fy, _) = face.UnrealAxes(); var d0 = at0 - Centre(face);
                var m = Mathf.Abs(d0.Dot(fx)) - face.Size.X / 2 > Mathf.Abs(d0.Dot(fy)) - face.Size.Y / 2 ? fy : fx;
                float off = (Centre(face) - Centre(probe)).Dot(m);
                if (Mathf.Abs(d0.Dot(m)) < 30 && Mathf.Abs(off) < 80) probe.Position += m * off;
            }
            if (SnapBesidePiece(probe) && !_moveFree)
            {
                if (floorHit == null && !IsSlab(probe) && _moveWall is Vector3 w && _objects.Objects.FirstOrDefault(t => !_moveStart.ContainsKey(t) && IsPiece(t) && IsUpright(t) && ToBox(t, w).Dist < 2) is { } side
                    && OnFaceMiddle(probe, side, w)) probe.Position = probe.Position with { Z = Centre(side).Z - probe.TurnedOffset().Z };
                PushOut(probe);
            }
            return probe.Position;
        }
        finally { _snapSkip = null; _keepTurn = false; }
    }
    ICollection<PlacedObject> _snapSkip;   // pieces the snap leaves out: the ones being moved
    bool _keepTurn;                        // the held piece is not turned to fit

    Vector3 CameraUu() { var g = _camera.GlobalPosition; return new Vector3(g.X * 100, g.Z * 100, g.Y * 100); }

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
        _moving = false; _snapEdge = null; _moveGlide = Vector3.Zero;
        if (_moveStep is var (step, redo) && _undo.Count > 0 && ReferenceEquals(_undo[^1], step)
            && _moveStart.All(p => p.Key.Position.IsEqualApprox(p.Value) && _moveTurns[p.Key].IsEqualApprox(new Vector3(p.Key.Yaw, p.Key.Pitch, p.Key.Roll))))
        {   // grabbed and let go where it was: no undo step, and what was undone can still be redone
            _undo.RemoveAt(_undo.Count - 1); _redo.AddRange(redo);
        }
        _moveStep = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _objects.Rebuild();   // colliders follow
        Prof("release: objects rebuild", sw); sw.Restart();
        ObjectsChanged();
        Prof("release: objects changed", sw);
        if (_dropNote != null) ShowStatus(_dropNote);
        _dropNote = null; _copyOf = null;
    }
    string _dropNote;   // while copies are carried: what to say once they stand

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
            StartMove(at, copies[srcs.IndexOf(aimedSel)], remember: false, keepSelection: true, copyOf: srcs, beside: shift);
            _dropNote = copies.Count == 1 ? "Copied." : $"Copied {copies.Count} pieces.";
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
            StartMove(at, copy, remember: false, copyOf: new() { dsrc }, beside: copy.Position - dsrc.Position);
            _dropNote = $"Copied the {dsrc.Prefab.Name}.";
            ShowStatus($"Copy of the {dsrc.Prefab.Name}: move it and let go to drop it.");
        }
        else ShowStatus("Aim at an object to copy it.");
    }
}
