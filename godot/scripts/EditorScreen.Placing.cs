using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Placing the held prefab: the ghost, stacking and snapping it, and the click that places it.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- placing
    string _placeHint;
    const string SnappedHint = "";   // (playtest 4: "bombarded with hints": the dot's name and the yellow line say it, Alt is in the key list)

    void UpdateGhost()
    {
        bool snap = _snap;
        _snap ^= _tool == Tool.Place && _zoopStart == null && FreeHeld();   // held Alt: Snap the other way round
        try { UpdateGhostNow(); } finally { _snap = snap; }
    }

    bool FreeHeld() => _test.FreeHeld ?? Keys.Held(Act.Free);

    void UpdateGhostNow()
    {
        // a zoop ends on the left button's release; when that release went to a panel instead, the editor stayed
        // in zoop mode and nothing snapped any more. The button's state decides now.
        if (_zoopStart != null && (ToolMenusOpen || _escMenu.Visible)) CancelDrag();   // Esc or Tab in the middle of a row: nothing is placed
        if (_zoopStart != null && !LeftHeld()) EndZoop();
        if (_zoopStart != null && _tool == Tool.Place) { UpdateZoop(); return; }
        if (_tool != Tool.Place || _template == null || ToolMenusOpen) { _snapEdge = null; if (_ghost != null) { _objects.ShowGhost(null, true); _ghost = null; } return; }
        FollowView();
        var at = AimPoint();   // the crosshair (or the mouse when it is free; tests set it)
        var aimed = SurfaceAt(at);
        _snapEdge = null; _onSlabEdge = false;
        if (InAimedGap(_template, at, aimed) is PlacedObject fits)
        {   // back into the gap it was taken out of
            _ghost = fits;
            var (gx, _, gz) = fits.UnrealAxes(); var foot = Centre(fits) - gz * fits.Size.Z / 2;
            _snapEdge = (foot - gx * fits.Size.X / 2, foot + gx * fits.Size.X / 2);
            _objects.ShowGhost(_ghost, true);
            _placeHint = SnappedHint;
            return;
        }
        if (IsPiece(_template) && NearMiss(at, aimed) is var (missed, near))
        {   // just past a piece: that piece counts, not the ground far behind it
            _ghost = _template.Clone();
            _ghost.Position = near;
            AlignToWaterGrid(_ghost, size: true);
            if (SnapToMissed(_ghost, missed, near))
            {
                PushOut(_ghost);
                _objects.ShowGhost(_ghost, true);
                _placeHint = SnappedHint;
                return;
            }
        }
        if (aimed is not Vector3 hit) { _objects.ShowGhost(null, true); _ghost = null; return; }
        _ghost = _template.Clone();
        if (_ghost.Prefab?.Sticks == true && SurfaceHitAt(at) is var (sp, sn))
        {   // stick to the aimed surface, facing out of it
            _ghost.FaceAlong(sn);
            _ghost.Position = sp;
            _objects.ShowGhost(_ghost, true);
            return;
        }
        if (_ghost.Prefab?.WallMount == true && SurfaceHitAt(at) is var (wp, wn) && Mathf.Abs(wn.Z) < 0.5f)
        {   // on a wall: the back against it, upright
            _ghost.MountAt(wp, wn);
            _objects.ShowGhost(_ghost, true);
            return;
        }
        if (_ghost.Prefab?.StandsOn == true && SurfaceHitAt(at) is var (gp, gn) && gn.Z > 0.5f)   // slopes up to 60°; walls: upright as usual
        {   // stand on the aimed surface, upright along its normal
            _ghost.StandOn(gn);
            _ghost.Position = gp + _ghost.UnrealAxes().Z * _ghost.BottomLiftUu();
            _objects.ShowGhost(_ghost, true);
            return;
        }
        if (!IsPiece(_ghost) && SurfaceHitAt(at) is var (fp, fn) && fn.Z < 0.5f)
        {   // aimed at the side or the underside of something (PO round 2: nothing hangs at the aimed height any more)
            if (fn.Z > -0.5f && IsLaidPipe(_ghost))
            {   // a lying pipe goes through the wall: centred on the aimed spot (the wall holds it)
                Vector3 Axis() { var (ax, _, az) = _ghost.UnrealAxes(); return _ghost.Prefab.Shape == PrefabShape.Pipe ? ax : az; }
                var flat = (fn with { Z = 0 }).Normalized();
                if (_followYaw != null)   // not turned by hand: across the wall (it lay along it)
                    _ghost.Yaw = Mathf.PosMod(_ghost.Yaw + Mathf.RadToDeg(Mathf.Atan2(flat.Y, flat.X) - Mathf.Atan2(Axis().Y, Axis().X)), 180);
                _ghost.Position = fp - _ghost.TurnedOffset();
                _placeHint = Mathf.Abs(Axis().Dot(flat)) > 0.5f ? "Through the wall" : null;
            }
            else _placeHint = PlaceAgainst(_ghost, fp, fn);
            _objects.ShowGhost(_ghost, true);
            return;
        }
        var pos = Snapped(hit);
        pos.Z += _ghost.HalfHeightUu();
        if (!IsPiece(_ghost)) pos -= _ghost.TurnedOffset() with { Z = 0 };   // its middle at the crosshair, not the mesh's own zero point
        _ghost.Position = pos;
        AlignToWaterGrid(_ghost, size: true);   // edges on the game's water grid
        StackOnPiece(_ghost, hit, at);
        if (_ghost.Prefab?.Kind == PrefabKind.Goal) LiftGoalOverDirt(_ghost);
        bool snapped = SnapToPiece(_ghost, hit);
        string against = null;
        if (!snapped && SurfaceHitAt(at) is var (ap, an) && an.Z < 0.5f) against = PlaceAgainst(_ghost, ap, an);   // a side or underside no snap took
        if (!snapped && against == null && PickObject(at) is null) snapped = SnapBesidePiece(_ghost);   // aimed at the ground beside a piece
        PushOut(_ghost);
        _objects.ShowGhost(_ghost, true);
        _placeHint = snapped ? SnappedHint
            : against;   // the keys (click, hold for a row) are in the list beside the crosshair
    }

    /// <summary>
    /// PO round 2: aimed at the floor an object stands on the floor; aimed at an object it takes a snap point of it, never
    /// the aimed height in the air. Aimed at a side: it touches that side at the aimed spot and stands on whatever is
    /// under it there (the floor, or a piece). Aimed at an underside (a platform from below): on the floor below.
    /// Returns the hint.
    /// </summary>
    string PlaceAgainst(PlacedObject g, Vector3 hit, Vector3 normal)
    {
        if (normal.Z <= -0.5f)
        {
            g.Position = hit - g.TurnedOffset();
            DropToSupport(g, hit.Z - 10);
            return "";
        }
        var n = new Vector3(normal.X, normal.Y, 0).Normalized();
        g.Position = hit + n * (HalfExtentAlong(g, n) + 0.5f) - g.TurnedOffset();
        DropToSupport(g, hit.Z);
        return "";
    }

    /// <summary>Half the object's size along a direction (Unreal), from its turned box.</summary>
    static float HalfExtentAlong(PlacedObject g, Vector3 n)
    {
        var (ax, ay, az) = g.UnrealAxes();
        return 0.5f * (Mathf.Abs(ax.Dot(n)) * g.Size.X + Mathf.Abs(ay.Dot(n)) * g.Size.Y + Mathf.Abs(az.Dot(n)) * g.Size.Z);
    }

    /// <summary>Lower the object onto the first surface under its middle, searching down from fromZ (uu).</summary>
    void DropToSupport(PlacedObject g, float fromZ)
    {
        var c = g.Position + g.TurnedOffset();
        g.Position = g.Position with { Z = SupportZ(c.X, c.Y, fromZ - 25, null) + g.HalfHeightUu() };
    }

    /// <summary>A pipe lying down (its long axis level: X for pipe shapes, Z for cylinders): it may go through a wall at the aimed spot.</summary>
    static bool IsLaidPipe(PlacedObject g)
    {
        var (ax, _, az) = g.UnrealAxes();
        return g.Prefab?.Shape switch { PrefabShape.Pipe => Mathf.Abs(ax.Z) < 0.5f, PrefabShape.Cylinder => Mathf.Abs(az.Z) < 0.5f, _ => false };
    }

    /// <summary>
    /// Stacking (a wall aimed at the middle of a wall's top landed on the ground next to it, because the grid
    /// snap read the height at the snapped spot, off the thin top): aimed at the top face of an upright building piece,
    /// the held piece stands on that top. Same footprint: exactly on it, with the same turn. Edge snapping still wins near
    /// the edges (it runs after this).
    /// </summary>
    void StackOnPiece(PlacedObject ghost, Vector3 hit, Vector2 at)
    {
        if (!IsPiece(ghost) || PickObject(at) is not PlacedObject under || !IsPiece(under)) return;
        var (_, _, uz) = under.UnrealAxes();
        if (uz.Z < 0.995f) return;   // only level tops
        var c = under.Position + under.TurnedOffset();
        float top = c.Z + under.Size.Z / 2;
        if (hit.Z < top - 2) return;   // aimed at a side, not the top
        bool same = (Mathf.Abs(ghost.Size.X - under.Size.X) < 1 && Mathf.Abs(ghost.Size.Y - under.Size.Y) < 1)
                    || (Mathf.Abs(ghost.Size.X - under.Size.Y) < 1 && Mathf.Abs(ghost.Size.Y - under.Size.X) < 1);
        // turned by hand to lie across it: that turn stays (UX round 5)
        bool across = _wheelTurned && Mathf.Abs(Mathf.Wrap(ghost.Yaw - under.Yaw - (Mathf.Abs(ghost.Size.X - under.Size.X) < 1 ? 0 : 90), -90, 90)) > 0.5f && Mathf.Abs(under.Size.X - under.Size.Y) > 1;
        if (_snap && same && !across && Mathf.Abs(ghost.Pitch) < 0.01f && Mathf.Abs(ghost.Roll) < 0.01f)
        {
            if (Mathf.Abs(ghost.Size.X - under.Size.X) < 1) ghost.Yaw = under.Yaw; else ghost.Yaw = under.Yaw + 90;
            ghost.Position = new Vector3(c.X, c.Y, top + ghost.HalfHeightUu()) - ghost.TurnedOffset() with { Z = 0 };
            return;
        }
        ghost.Position = ghost.Position with { Z = top + ghost.HalfHeightUu() };
    }

    void PlaceHeld()
    {
        if (_ghost == null) { ShowStatus("Aim at the ground to place it."); return; }
        Remember();
        var o = _ghost.Clone();
        if (o.Prefab.Unique) _objects.Objects.RemoveAll(x => x.PrefabId == o.PrefabId);
        _objects.Objects.Add(o);
        _objects.Rebuild();
        if (o.Prefab.Kind == PrefabKind.Goal) { _objects.SetSelection(new[] { o }); _lookSelected = null; UpdateProps(); }   // its gauge shows at once (playtest 1)
        ShowStatus(o.Prefab.Unique ? $"{o.Prefab.Name} placed (there is only one)." : "");
        ObjectsChanged();
        if (Settings.SelectAfterPlacing) SetTool(Tool.Select);
    }

    /// <summary>Dirt brush at the crosshair: centre a little below the surface, so it sits half buried like the game's brush.
    /// 2.2: column and height come from one aimed point, the nearest of: the physics hit (ground, placed dirt, objects),
    /// the stroke being painted (it has no colliders until let go; its recent tail is skipped, else a stroke would climb
    /// its own end), and a dirt ball the camera is inside (rays do not see a shape they start in: its inner wall).</summary>
    Vector3? DirtSphereAt()
    {
        var screen = AimPoint();
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        float best = float.MaxValue;
        var hit = Ray(screen, 1u | ObjectLayer.PickLayer);
        if (hit.Count > 0) best = hit["position"].AsVector3().DistanceTo(from);
        void Ball(double x, double y, double z, double r, bool onlyInside)
        {
            var c = WorldCoords.FromUnreal(x * Formats.GameUnits.Voxel, y * Formats.GameUnits.Voxel, Formats.GameUnits.VoxelToWorldZ(z));
            float rr = (float)(r * Formats.GameUnits.Voxel / 100);
            var oc = from - c;
            float b = oc.Dot(dir), q = oc.LengthSquared() - rr * rr, disc = b * b - q;
            if (disc < 0) return;
            float sq = Mathf.Sqrt(disc), t = q < 0 ? -b + sq : -b - sq;   // inside: where the ray leaves the ball
            if (onlyInside && q >= 0 || t <= 0) return;
            if (t < best) best = t;
        }
        foreach (var sp in _dirt.Spheres) Ball(sp.X, sp.Y, sp.Z, sp.R, onlyInside: true);
        if (_sphereStroke && _strokePath.Count > 1)
        {
            float tail = 0; int i = _strokePath.Count - 1;
            for (; i > 0 && tail < _sphereRadius * 2.5; i--)
                tail += new Vector2(_strokePath[i].X - _strokePath[i - 1].X, _strokePath[i].Y - _strokePath[i - 1].Y).Length();
            for (int k = 0; k <= i && tail >= _sphereRadius * 2.5; k++) Ball(_strokePath[k].X, _strokePath[k].Y, _strokePath[k].Z, _sphereRadius, false);
        }
        Vector3? aimed = best < float.MaxValue ? from + dir * best : GroundPoint(screen);
        if (aimed is not Vector3 p) return null;
        var v = DirtAreas.VoxelAt(p);
        if (!DirtAreas.Inside(v)) return null;
        double surface = best < float.MaxValue ? p.Y * 100 : _dirt.SurfaceUu(v.X, v.Y);
        double z = Formats.GameUnits.WorldZToVoxel(surface) + BallHigh / V - _sphereRadius;   // so that it sticks out as high as the wheel says
        return new Vector3(v.X + 0.5f, v.Y + 0.5f, (float)z);
    }


    double _blobSurface;   // voxel z of the surface under the blob (for the preview's ground ring)

    /// <summary>Blob (the old single-ball mode): one ball of dirt on top of the aimed surface (its bottom touching it, a
    /// tenth of a radius sunk so it joins), or deeper: the wheel says how far it sticks out.</summary>
    Vector3? BlobAt()
    {
        if (GroundVoxel(AimPoint()) is not Vector2I v || !DirtAreas.Inside(v)) return null;
        var hit = SurfaceAt(AimPoint());
        double surface = hit.HasValue ? hit.Value.Z : _dirt.SurfaceUu(v.X, v.Y);
        _blobSurface = Formats.GameUnits.WorldZToVoxel(surface);
        double z = _blobSurface + BallHigh / V - _sphereRadius;
        return new Vector3(v.X + 0.5f, v.Y + 0.5f, (float)z);
    }

    void PlaceBlob()
    {
        if (BlobAt() is not Vector3 c) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        var sp = new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius);
        if (_dirt.SphereCovered(sp)) { ShowStatus("There is a blob like this here already."); return; }
        _dirt.AddSphere(sp);
        ShowStatus("");
    }

    /// <summary>Sphere brush, pressed: start recording a stroke (nothing is placed until the button is let go).</summary>
    void PlaceDirtSphere()
    {
        if (DirtSphereAt() is not Vector3 c) { ShowStatus("Dirt only fits inside the red border (the 153.6 m build area)."); return; }
        _sphereStroke = true;
        _strokePath.Clear();
        _strokePath.Add(c);
        _dirt.ShowStrokePreview(new[] { new DirtAreas.Sphere(c.X, c.Y, c.Z, _sphereRadius) });
        ShowStatus("Paint the path; let go to place it as one smooth stroke. The wheel changes its height.");
    }

    // the stroke being recorded (voxel coordinates of the sphere centres along the aim)
    bool _sphereStroke;
    readonly List<Vector3> _strokePath = new();

    /// <summary>While the button is held: record the path where the crosshair hits (a point each quarter radius sideways)
    /// and show it as a see-through tube. Let go: the path becomes a smooth spline, placed evenly as one stroke (one undo
    /// step, drawn as one tube). A press without moving makes one sphere.</summary>
    void UpdateSphereStroke()
    {
        if (!_sphereStroke) return;
        bool held = _tool == Tool.DirtSphere && LeftHeld();
        if (!held) { FinishStroke(); return; }
        if (DirtSphereAt() is not Vector3 c) return;
        var last = _strokePath[^1];
        if (new Vector2(c.X - last.X, c.Y - last.Y).Length() < _sphereRadius * 0.25) return;
        _strokePath.Add(c);
        // the preview is the same smooth spline the stroke will be (the raw points showed every wobble of the aim)
        _dirt.ShowStrokePreview(SmoothStroke(_strokePath, (float)_sphereRadius).Select(p => new DirtAreas.Sphere(p.X, p.Y, p.Z, _sphereRadius)).ToList());
    }

    void FinishStroke()
    {
        _sphereStroke = false;
        _dirt.ShowStrokePreview(null);
        if (_strokePath.Count == 0) return;
        int id = _dirt.NextStrokeId();
        float r = (float)_sphereRadius;
        var spheres = new List<DirtAreas.Sphere>();
        float length = 0;
        for (int i = 1; i < _strokePath.Count; i++) length += new Vector2(_strokePath[i].X - _strokePath[i - 1].X, _strokePath[i].Y - _strokePath[i - 1].Y).Length();
        if (length < r * 0.5f)
            spheres.Add(new DirtAreas.Sphere(_strokePath[0].X, _strokePath[0].Y, _strokePath[0].Z, r));   // a press in place: one ball
        else
            spheres.AddRange(SmoothStroke(_strokePath, r).Select(q => new DirtAreas.Sphere(q.X, q.Y, q.Z, r, id)));
        _dirt.AddStroke(DirtAreas.SimplifyStroke(spheres));   // only the points the shape needs (straight parts: one segment)
        _strokePath.Clear();
        ShowStatus(spheres.Count > 1 ? "Stroke placed. Ctrl+Z takes it back; Del on it removes it." : "");
    }

    /// <summary>A recorded path made smooth: points kept about 0.75 radii apart, a Catmull-Rom spline through them, and
    /// a point every quarter radius along it (the stroke's spheres, and its preview).</summary>
    static List<Vector3> SmoothStroke(IReadOnlyList<Vector3> path, float r)
    {
        var keys = new List<Vector3> { path[0] };
        foreach (var p in path.Skip(1))
            if (new Vector2(p.X - keys[^1].X, p.Y - keys[^1].Y).Length() >= r * 0.75f) keys.Add(p);
        if (path.Count > 1 && keys[^1] != path[^1]) keys.Add(path[^1]);
        var fine = new List<Vector3>();
        for (int i = 0; i + 1 < keys.Count; i++)
        {
            Vector3 p0 = keys[Math.Max(i - 1, 0)], p1 = keys[i], p2 = keys[i + 1], p3 = keys[Math.Min(i + 2, keys.Count - 1)];
            for (int s = 0; s < 16; s++) fine.Add(CatmullRom(p0, p1, p2, p3, s / 16f));
        }
        fine.Add(keys[^1]);
        float step = r * 0.25f, carry = 0;
        var outp = new List<Vector3> { fine[0] };
        for (int i = 1; i < fine.Count; i++)
        {
            float seg = fine[i].DistanceTo(fine[i - 1]);
            if (seg < 1e-5f) continue;
            float pos = step - carry;
            while (pos <= seg) { outp.Add(fine[i - 1].Lerp(fine[i], pos / seg)); pos += step; }
            carry = seg - (pos - step);
        }
        if (outp[^1].DistanceTo(fine[^1]) > step * 0.3f) outp.Add(fine[^1]);
        return outp;
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (3 * p1 - p0 - 3 * p2 + p3) * t3);
    }
}
