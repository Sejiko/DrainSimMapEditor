using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The mouse wheel: what a step does in each tool, and the sizes it changes.</summary>
public partial class EditorScreen
{
    double _sphereRadius = 6;      // voxels (0.3 m)
    // + / - held (PO: the brush size jumped in steps): after a short wait it grows / shrinks smoothly every frame
    Key _sizeKey; int _sizeDir; ulong _sizeHeldMs;
    const double SizeRatePerS = 8;   // voxels a second while held (2.4 m of radius)

    void UpdateBrushSizeHeld(double delta)
    {
        if (_sizeDir == 0) return;
        if (!(_test.SizeHeld ?? (Keys.Changed(_sizeDir > 0 ? Act.More : Act.Less) ? Keys.Held(_sizeDir > 0 ? Act.More : Act.Less) : Input.IsKeyPressed(_sizeKey))) || _tool is not (Tool.DirtSphere or Tool.DirtBlob))
        {   // let go: the key list and strip once (not every frame)
            _sizeDir = 0; _sphereRadius = Math.Round(_sphereRadius * 10) / 10;
            UpdateKeymap(); UpdatePaintStrip();
            return;
        }
        if (Time.GetTicksMsec() - _sizeHeldMs < 250) return;
        _sphereRadius = Math.Clamp(_sphereRadius + _sizeDir * SizeRatePerS * delta, 2, 30);
        ShowStatus($"Brush size {_sphereRadius * 0.6:0.0} m wide");
    }
    string _placeMaterial;         // material chosen in the prefab menu for new building pieces
    // move drag
    bool _moving;
    PlacedObject _movePrimary;
    Dictionary<PlacedObject, Vector3> _moveStart;
    Vector3 _moveGrab;   // uu: the grabbed point relative to the primary object's position

    bool WheelUsedByTool() => _tool == Tool.Select && _selStart != null || _tool is Tool.Place or Tool.Rotate or Tool.Scale or Tool.Water or Tool.Paint || DirtTool || _moving
                              || _tool == Tool.Move && AxisKeyHeld;

    /// <summary>X / Y / Z held (the key's label, so Z is Z on a German keyboard too): one axis, the same in Move, Rotate
    /// and Scale: with the wheel Move nudges along it, Rotate turns about it, Scale sizes along it; while a Move drag
    /// runs it keeps the drag on that axis.</summary>
    static bool AxisKeyHeld => Keys.Held(Act.AxisX) || Keys.Held(Act.AxisY) || Keys.Held(Act.AxisZ);

    static readonly Tool[] DirtModes = { Tool.Dirt, Tool.DirtFill, Tool.DirtSphere, Tool.DirtColumn, Tool.DirtBlob };
    static string DirtModeName(Tool t) => t switch { Tool.DirtSphere => "Brush", Tool.DirtColumn => "Block", Tool.DirtBlob => "Blob", Tool.DirtFill => "Fill", _ => "Area" };
    /// <summary>Any of the dirt types.</summary>
    bool DirtTool => _tool is Tool.Dirt or Tool.DirtFill or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob;

    /// <summary>R (round 3, 43): the next type of the dirt tool (area, fill, brush, block, blob) or of the water tool (box, pool).</summary>
    void NextType()
    {
        if (_dragStart.HasValue || _sphereStroke || _waterStart.HasValue) return;   // not in the middle of a sweep
        _onbSawType = true;
        if (_tool == Tool.Water)
        {
            _waterPool = !_waterPool; _fillPreviewAt = null;
            UpdateKeymap(); UpdatePaintStrip();
            ShowStatus(_waterPool ? "Water: Pool (click a point: fills to the walls around it)" : "Water: Box (drag a rectangle)");
            return;
        }
        SetTool(DirtModes[(Array.IndexOf(DirtModes, _tool) + 1) % DirtModes.Length]);
        ShowStatus($"Dirt: {DirtModeName(_tool)}");
    }

    void BrushSizeStep(int dir)
    {
        _sphereRadius = Math.Clamp(Math.Round(_sphereRadius) + dir, 2, 30);
        ShowStatus($"Brush size {_sphereRadius * 0.6:0.0} m wide");
        UpdateKeymap(); UpdatePaintStrip();
    }

    /// <summary>How far the brush (0) or the blob (1) sticks out of the aimed surface (uu; NaN: not set, half of the ball or
    /// nearly all of it). The wheel sets it, + / - the size (playtest 1).</summary>
    readonly double[] _ballHigh = { double.NaN, double.NaN };
    double BallHigh
    {
        get
        {
            double r = _sphereRadius * V; int i = _tool == Tool.DirtBlob ? 1 : 0;
            return Math.Clamp(double.IsNaN(_ballHigh[i]) ? r * (i == 1 ? 1.9 : 1) : _ballHigh[i], 10, r * 1.9);
        }
    }
    void BallHeightStep(int dir)
    {
        double max = _sphereRadius * V * 1.9, h = BallHigh;
        h = dir > 0 ? Math.Floor(h / 10 + 1.001) * 10 : Math.Ceiling(h / 10 - 1.001) * 10;
        _ballHigh[_tool == Tool.DirtBlob ? 1 : 0] = Math.Clamp(h, 10, max);
        ShowStatus(h > max ? $"{max / 100:0.0} m is this size's full height: + makes it bigger." : $"{(_tool == Tool.DirtBlob ? "Blob" : "Brush")} height {BallHigh / 100:0.0} m");
        UpdateKeymap(); UpdatePaintStrip();
    }

    /// <summary>The height set with the wheel (uu, NaN: not set, then the aim sets it as before) for the next dirt areas,
    /// blocks and fills. The wheel goes to the next half metre, + / - by 10 cm; while sweeping it changes the sweep too.</summary>
    double _dirtSetRaise = double.NaN;
    void DirtHeightStep(int dir, double step)
    {
        double h = !double.IsNaN(_dirtSetRaise) ? _dirtSetRaise : _dragStart.HasValue && _sweptDirt is DirtAreas.Area sa ? _dirt.RaiseOf(sa) - _sweepUnder : _dirt.RaiseUu;
        h = dir > 0 ? Math.Floor(h / step + 1.001) * step : Math.Ceiling(h / step - 1.001) * step;
        _dirtSetRaise = _dirtWheelRaise = Math.Clamp(h, 10, 2000);
        UpdateCrosshair();
        UpdateKeymap(); UpdatePaintStrip();
        ShowStatus($"Dirt height {_dirtSetRaise / 100:0.0} m");
    }

    /// <summary>Take the next (dir 1) or previous (-1) filled hotbar slot in hand.</summary>
    void ScrollHotbar(int dir)
    {
        int start = _hotbar.Active >= 0 ? _hotbar.Active : dir > 0 ? -1 : 9;
        for (int i = 1; i <= 9; i++)
        {
            int slot = Mathf.PosMod(start + dir * i, 9);
            if (Prefabs.Get(_hotbar.Ids[slot] ?? "") != null)
            {
                HoldSlot(slot);
                return;
            }
        }
    }

    ulong _turnedMs, _scaledMs;   // when the wheel turned / resized something last
    bool JustScaled => _scaledMs != 0 && Time.GetTicksMsec() - _scaledMs < 2500;
    float _turnSum; int _turnAxis; HashSet<PlacedObject> _turnOf;   // the wheel's steps on the same pieces, added up

    void CountTurn(List<PlacedObject> what, int axis, float deg)
    {
        if (_turnOf == null || _turnAxis != axis || !_turnOf.SetEquals(what)) { _turnOf = what.ToHashSet(); _turnAxis = axis; _turnSum = 0; }
        _turnSum += deg; _turnedMs = Time.GetTicksMsec();
    }
    string TurnedText => $"{_turnSum:+0.#;-0.#;0}°";

    bool JustTurned => _turnedMs != 0 && Time.GetTicksMsec() - _turnedMs < 2500;

    /// <summary>1: the wheel up moves along this level arrow, -1: against it. Up is away from you (or to the right, for one lying
    /// across the view), down comes closer (tutorial test).</summary>
    int WheelAway(Vector3 arrow)
    {
        var b = _camera.GlobalTransform.Basis;
        var right = new Vector3(b.X.X, b.X.Z, 0).Normalized(); var ahead = new Vector3(right.Y, -right.X, 0);
        float a = arrow.Dot(ahead), r = arrow.Dot(right);
        return (Mathf.Abs(a) < 0.35f ? r : a) >= 0 ? 1 : -1;
    }

    void OnWheel(int dir)
    {
        bool ax = Keys.Held(Act.AxisX), ay = Keys.Held(Act.AxisY), az = Keys.Held(Act.AxisZ);
        if (_moving) { Saw("carry"); HoldByWheel(dir); return; }   // push away / pull closer
        if (_tool == Tool.Place && _template != null)
        {
            if (_zoopStart != null) return;   // a row keeps the turn it began with
            _template.Yaw = Mathf.PosMod(_template.Yaw + SnapTurn(_template, 0, 0, dir), 360);
            _wheelTurned = true;
            if (_followYaw != null) { _followYaw = null; UpdateKeymap(); }   // 3.1: the wheel fixes the turn
            _turnedMs = Time.GetTicksMsec();
            return;
        }
        if (_tool == Tool.Select && _selStart != null)
        {   // sweeping a select box: the wheel sets its height
            _selHeight = Mathf.Clamp(_selHeight + dir * 0.5f, 0.5f, 50);
            ShowStatus($"Box height {_selHeight:0.0} m (wheel)");
            return;
        }
        if (_tool == Tool.Paint) { ChoosePaint(_paintIndex - dir); return; }
        if (_tool == Tool.Rotate && !ax && !ay && !az) { ax = _rotateAxis == 2; ay = _rotateAxis == 1; }
        if (_tool == Tool.Scale && !ax && !ay && !az) { ax = _scaleAxis == 1; ay = _scaleAxis == 2; az = _scaleAxis == 3; }
        if (_dragStart.HasValue && _tool is Tool.Dirt or Tool.DirtColumn)
        {   // while sweeping: the wheel sets the dirt's height in 0.5 m steps (shown live)
            DirtHeightStep(dir, 50);
            return;
        }
        // round 3, 43: the wheel is the height of the dirt or the depth (water); R steps
        // through the types
        if (_tool is Tool.DirtSphere or Tool.DirtBlob) { BallHeightStep(dir); return; }
        if (DirtTool) { DirtHeightStep(dir, 50); return; }
        if (_tool == Tool.Water) { WaterDepthStep(dir); return; }
        // what the last key or notch acted on stays the target until you look elsewhere (playtest 1: a wall nudged out of the
        // crosshair handed the wheel to the wall behind it); in Move the chosen piece goes, not another one under the
        // crosshair; else the aimed object wins over a selection it is not part of
        var aimedObj = PickObject(AimPoint());
        var targets = HeldTargets() is { } heldOn ? heldOn : _tool == Tool.Move && _objects.Selected.Any(InView) ? _objects.Selected.ToList()
            : aimedObj != null && !_objects.Selected.Contains(aimedObj) ? new List<PlacedObject> { aimedObj } : Targets();
        if (aimedObj == null && targets.Count == 0 && TerrainProxyAt(AimPoint()) is TerrainProxy aimedTp)
        {   // dirt or water under the crosshair, nothing selected
            _objects.SetSelection(new PlacedObject[] { aimedTp }); targets = Targets();
        }
        if (targets.Count == 0) { ShowStatus("Aim at an object (or select some) first."); return; }
        if (AxisKeyHeld) _onbSawAxis = true;
        if (!targets.All(_objects.Selected.Contains) || targets.Count != _objects.Selected.Count)
        {   // the gizmo goes where the wheel acts
            _objects.SetSelection(targets); _lookSelected = targets.Count == 1 ? targets[0] : null; _gizmoAnchor = null; _anchorFor = null; _viewFresh = true;
            UpdateProps();
        }
        HoldTargets(targets);
        if (_tool == Tool.Move)
        {   // X / Y / Z + wheel: a step along that axis (with Snap: one grid step)
            float step = (_snap ? WaterGrid : 10) * dir;
            if (targets.Any(t => t is TerrainProxy)) step = (float)V * dir;   // dirt and water move in whole 30 cm columns
            if (az && targets.All(t => t is TerrainProxy { Kind: TerrainProxy.Kinds.Area })) { ShowStatus("Dirt stands on the ground: its height is Scale's (or E)."); return; }
            int k = ax ? 0 : ay ? 1 : 2;
            var along = MoveDirs(GizmoPrimary ?? targets[0], targets.Any(t => t is TerrainProxy))[k];   // the arrow you see
            if (k < 2 && WheelAway(along) < 0) step = -step;   // wheel down: towards you
            var d = along * step;
            Remember("move");
            if (_gizmoAnchor is Vector3 anchor) _gizmoAnchor = anchor + d;
            foreach (var o in targets) { o.Position += d; _objects.UpdateTransform(o); }
            ObjectsChanged();
            ShowStatus($"Moved {step / 100:+0.00;-0.00} m along {(ax ? "X" : ay ? "Y" : "Z")}");
            return;
        }
        Remember(_tool == Tool.Rotate ? "rotate" : "scale");
        if (targets.Count > 1)
        {   // round 3, 8: as one piece, about its middle
            var start = targets.ToDictionary(x => x, x => (x.Position, x.Size, x.Yaw, x.Pitch, x.Roll));
            if (_tool == Tool.Rotate) { TurnGroup(start, ax ? 2 : ay ? 1 : 0, 0, dir); CountTurn(targets, ax ? 2 : ay ? 1 : 0, _lastTurn); }
            else { ScaleGroup(start, ax ? 0 : ay ? 1 : az ? 2 : 3, dir > 0 ? 1.1f : 1 / 1.1f, false); _scaledMs = Time.GetTicksMsec(); }
            ObjectsChanged();
            return;
        }
        foreach (var o in targets)
        {
            if (o is TerrainProxy tp) { WheelTerrain(tp, dir, ax, ay); continue; }
            if (_tool == Tool.Rotate)
            {
                int axis = ax ? 2 : ay ? 1 : 0;
                float deg = SnapTurn(o, axis, 0, dir);
                TurnAboutCentre(o, axis, deg); CountTurn(targets, axis, deg);   // with Snap: onto the next multiple of 15°   // around the fixed world directions, like the gizmo's rings
            }
            else if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game or PrefabKind.Goal)
            {
                float f = dir > 0 ? 1.1f : 1 / 1.1f;
                var s = o.Size;
                if (ax) s.X *= f; else if (ay) s.Y *= f; else if (az) s.Z *= f; else s = ScaledAll(o, s, f);
                ResizeOnFoot(o, s); _scaledMs = Time.GetTicksMsec();
            }
            _objects.Refresh(o);
        }
        ObjectsChanged();
    }

    /// <summary>Move / Rotate / Scale (PO: "make it simpler"): the gizmo goes to the object you look at, no click
    /// needed, so its handles can be grabbed at once. It stays while the crosshair is on or near its own handles (on the
    /// way from the object to an arrow tip) and while something is dragged. A selection made on purpose (a click, a box,
    /// or one brought from another tool) holds: the gizmo only follows the look while nothing else is selected (PO:
    /// "make selection hold when switching tools"). Dirt and water still take a click.</summary>
    void GizmoToAimed(PlacedObject aimed)
    {
        if (!GizmoTool || HeldTargets() != null) return;
        if (AxisKeyHeld && _objects.Selected.Count > 0 && !_moving && !ToolMenusOpen) { HoldTargets(_objects.Selected.ToList()); return; }
        if (aimed == null || aimed is TerrainProxy || aimed.Locked || _objects.Selected.Contains(aimed)) return;
        bool byLook = _objects.Selected.Count == 0 || _objects.Selected.Count == 1 && _lookSelected != null && _objects.Selected.Contains(_lookSelected);
        if (!byLook || GizmoDragging || _moving || _pendingGrabMs != 0 || LeftHeld() || ToolMenusOpen) return;
        if (_hotHandle >= 0 || NearGizmo(AimPoint())) return;
        _objects.SetSelection(new[] { aimed }); _lookSelected = aimed;
        _gizmoAnchor = null; _anchorFor = null;   // in the object's middle (the click point is gone)
        _viewFresh = true;
        UpdateProps();
    }

    // what X / Y / Z or the wheel last acted on, and the view from which it did
    List<PlacedObject> _nudged;
    Tool _nudgeTool;
    (Vector3 Pos, Vector3 Dir) _nudgeView;

    void HoldTargets(List<PlacedObject> of) { _nudged = of; _nudgeTool = _tool; _nudgeView = (_camera.GlobalPosition, -_camera.GlobalBasis.Z); }

    /// <summary>The pieces the axis keys and the wheel stay on: while a key is held, and after a notch until you look or go
    /// somewhere else, use another tool or select something. Null: none.</summary>
    List<PlacedObject> HeldTargets()
    {
        if (_nudged == null) return null;
        bool ours = _tool == _nudgeTool && _nudged.Count == _objects.Selected.Count && _nudged.All(_objects.Selected.Contains);
        bool still = AxisKeyHeld || _camera.GlobalPosition.DistanceTo(_nudgeView.Pos) < 0.3f && (-_camera.GlobalBasis.Z).Dot(_nudgeView.Dir) > 0.999f;   // 2.5 degrees
        if (!ours || !still) return _nudged = null;
        if (AxisKeyHeld) HoldTargets(_nudged);
        return _nudged;
    }

    PlacedObject _lookSelected;   // the object the gizmo went to by looking (a selection by look, not on purpose)

    /// <summary>The crosshair within 40 px of the current gizmo's handles.</summary>
    bool NearGizmo(Vector2 at) => _objects.Selected.Count > 0 && _handles.Any(h => h.Screen.Any(p => p.DistanceTo(at) < 40));
}
