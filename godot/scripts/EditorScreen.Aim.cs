using System;
using System.Collections.Generic;
using Godot;
using DrainSimMapEditor.Objects;

namespace DrainSimMapEditor;

/// <summary>00-a shared aim model: one ray from the camera through everything, giving the ordered hits tagged by kind.
/// Every tool asks it "the first hit of these kinds, where those kinds block", so all tools agree on what the crosshair
/// is on. Rules (PO 2026-12-16, 00-a approved):
/// - Dirt and ground block picking: an object behind a dirt mound can't be selected, moved or deleted through it.
/// - Locked objects let clicks pass (as the E dialog says) but are still surfaces to build on.
/// - Hidden objects have no collider (nothing hits them).
/// Water has no collider; AimedWater adds it with maths on the water planes.</summary>
public partial class EditorScreen
{
    [Flags]
    public enum AimKind
    {
        None = 0,
        Object = 1,   // a placed object that can be picked
        Locked = 2,   // a locked object: clicks pass through, but it is a surface
        Dirt = 4,     // dirt areas, blocks, brush strokes, blobs
        Ground = 8,   // landscape, slab, superflat floor
        Solid = Object | Locked | Dirt | Ground,
    }

    public readonly record struct AimHit(AimKind Kind, Vector3 Position, Vector3 Normal, Rid Rid, PlacedObject Object, float Dist);

    const float AimMaxM = 3000;
    const int AimMaxHits = 8;

    // one query per frame and aim point: the hint, crosshair, preview and bubble share it
    ulong _aimFrame = ulong.MaxValue; Vector2 _aimAt; List<AimHit> _aimCache;

    /// <summary>The hits along the aim ray through `screen`, nearest first (at most 8), within `maxM` metres.</summary>
    public List<AimHit> AimHits(Vector2 screen, float maxM = AimMaxM, Rid[] exclude = null)
    {
        bool cacheable = exclude == null && maxM >= AimMaxM;
        ulong frame = Engine.GetProcessFrames();
        if (cacheable && _aimCache != null && _aimFrame == frame && _aimAt == screen) return _aimCache;
        var list = new List<AimHit>();
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        var skip = new Godot.Collections.Array<Rid>();
        if (exclude != null) foreach (var r in exclude) skip.Add(r);
        var space = GetWorld3D().DirectSpaceState;
        for (int i = 0; i < AimMaxHits; i++)
        {
            using var q = PhysicsRayQueryParameters3D.Create(from, from + dir * maxM, uint.MaxValue);
            q.Exclude = skip;
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) break;
            var rid = hit["rid"].AsRid();
            var pos = hit["position"].AsVector3();
            var obj = _objects.AnyObjectOf(rid);
            var kind = obj != null ? (obj.Locked ? AimKind.Locked : AimKind.Object) : KindOfCollider(hit["collider"].AsGodotObject());
            if (kind == AimKind.None) { skip.Add(rid); i--; if (skip.Count > 64) break; continue; }   // not really there
            list.Add(new AimHit(kind, pos, hit["normal"].AsVector3(), rid, obj, from.DistanceTo(pos)));
            if (kind is AimKind.Ground) break;   // nothing behind the ground matters
            skip.Add(rid);
        }
        if (cacheable) { _aimCache = list; _aimFrame = frame; _aimAt = screen; }
        return list;
    }

    /// <summary>A collider that is no live object: dirt, the ground, or None for what only looks like an object (the held
    /// piece's ghost, an object just deleted whose node is freed at the end of the frame). PO: the aim ray stopped at
    /// objects that were not there.</summary>
    AimKind KindOfCollider(GodotObject c) => c switch
    {
        Node n when _objects.IsAncestorOf(n) || n.IsQueuedForDeletion() => AimKind.None,
        Node n when n.Name != "DefaultSlabCollision" && _dirt.IsAncestorOf(n) => AimKind.Dirt,
        _ => AimKind.Ground,
    };

    /// <summary>The first hit of `kinds`, unless a hit of `blockers` comes first. Kinds in neither pass through.</summary>
    public AimHit? Aim(Vector2 screen, AimKind kinds, AimKind blockers = AimKind.None, float maxM = AimMaxM, Rid[] exclude = null)
    {
        foreach (var h in AimHits(screen, maxM, exclude))
        {
            if (h.Dist > maxM) break;
            if ((kinds & h.Kind) != 0) return h;
            if ((blockers & h.Kind) != 0) return null;
        }
        return null;
    }

    /// <summary>What a physics mask meant before 00-a, as aim kinds: objects only = pickable objects, blocked by dirt and
    /// ground; layer 1 only = dirt and ground (objects pass); anything else = the first solid surface.</summary>
    static (AimKind Kinds, AimKind Blockers) KindsOfMask(uint mask) => mask switch
    {
        ObjectLayer.PickLayer => (AimKind.Object, AimKind.Dirt | AimKind.Ground),
        1u => (AimKind.Dirt | AimKind.Ground, AimKind.None),
        _ => (AimKind.Solid, AimKind.None),
    };
}
