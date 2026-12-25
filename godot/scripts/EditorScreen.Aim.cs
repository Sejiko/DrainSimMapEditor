using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DrainSimMapEditor.Objects;

namespace DrainSimMapEditor;

/// <summary>00-a shared aim model: one ray from the camera through everything, giving the ordered hits tagged by kind.
/// Every tool asks it "the first hit of these kinds, where those kinds block", so all tools agree on what the crosshair
/// is on. Rules (00-a approved):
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
        Zone = 16,    // a volume (goal area, glow): pickable, but no surface: you place and paint inside it
        Solid = Object | Locked | Dirt | Ground,
    }

    public readonly record struct AimHit(AimKind Kind, Vector3 Position, Vector3 Normal, Rid Rid, PlacedObject Object, float Dist);

    const float AimMaxM = 3000;
    const int AimMaxHits = 8;

    // one query per frame and aim point: the hint, crosshair, preview and bubble share it
    ulong _aimFrame = ulong.MaxValue; Vector2 _aimAt; List<AimHit> _aimCache;

    // the answers built on it (pick candidates, aimed water / ball / dirt area, object distance), also once per frame and
    // aim point: hover, hint, ghost, snapping and the delete tool each asked again, several times a frame
    // Kept while the frame and what the answers depend on (objects with selection and hover, dirt, water) are the same.
    readonly Dictionary<(string What, Vector2 At), object> _aimMemo = new();
    (ulong Frame, int Objects, int Dirt, int Water) _aimMemoKey = (ulong.MaxValue, 0, 0, 0);

    T AimMemo<T>(string what, Vector2 screen, Func<T> work)
    {
        var key = (Engine.GetProcessFrames(), _objects.Version, _dirt.Version, _water.Version);
        if (key != _aimMemoKey) { _aimMemo.Clear(); _aimMemoKey = key; }
        if (_aimMemo.TryGetValue((what, screen), out var known)) return (T)known;
        var r = work();
        _aimMemo[(what, screen)] = r;
        return r;
    }

    /// <summary>Objects, dirt or water changed: the aim answers of this frame are out of date.</summary>
    void InvalidateAim() { _aimCache = null; _aimMemo.Clear(); }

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
        var space = GetWorld3D().DirectSpaceState; bool nudged = false;
        for (int i = 0; i < AimMaxHits; i++)
        {
            using var q = PhysicsRayQueryParameters3D.Create(from, from + dir * maxM, ~ObjectLayer.WalkLayer);
            q.Exclude = skip;
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) break;
            var rid = hit["rid"].AsRid();
            var pos = hit["position"].AsVector3();
            var obj = _objects.AnyObjectOf(rid);
            var kind = obj != null ? (obj.Prefab?.Shape is PrefabShape.Zone or PrefabShape.Glow ? (obj.Locked ? AimKind.None : AimKind.Zone) : obj.Locked ? AimKind.Locked : AimKind.Object) : KindOfCollider(hit["collider"].AsGodotObject());
            if (kind == AimKind.None) { skip.Add(rid); i--; if (skip.Count > 64) break; continue; }   // not really there
            list.Add(new AimHit(kind, pos, hit["normal"].AsVector3(), rid, obj, from.DistanceTo(pos)));
            if (kind is AimKind.Ground)
            {   // a ray exactly along a seam of the landscape's grid (view due north from a whole metre) slips through it onto the
                // dirt slab 46 cm below: once more, half a millimetre beside it
                if (!nudged && _landscape.HeightAtUnreal(pos.X * 100, pos.Z * 100) is double land && land > pos.Y * 100 + 1)
                { nudged = true; from += new Vector3(0.0005f, 0, 0.0005f); list.RemoveAt(list.Count - 1); i--; continue; }
                break;   // nothing behind the ground matters
            }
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

    // ---------------------------------------------------------------- feature 8: overlapping objects
    /// <summary>The pickable objects along the aim, in front of dirt and ground, each once, in pick order: nearest first;
    /// hits within 2 cm of each other count as the same spot, where the selected one comes first (a click keeps the
    /// selection), then the smaller, then the newest.</summary>
    public List<PlacedObject> PickCandidates(Vector2 screen) => AimMemo("pick", screen, () => PickCandidatesNow(screen));

    List<PlacedObject> PickCandidatesNow(Vector2 screen)
    {
        var hits = new List<AimHit>(); float ground = 200;
        foreach (var h in AimHits(screen))
        {
            if (h.Kind is AimKind.Dirt or AimKind.Ground) { ground = h.Dist; break; }
            if (h.Kind is AimKind.Object or AimKind.Zone && !hits.Exists(x => x.Object == h.Object)) hits.Add(h);
        }
        // a water source: the drawn stream and the ring where it lands count as the source, up to the ground behind them (UX round
        // 5: only its box 2.5 m up did). Without a collider: things are still placed on the ground under it
        var from = _camera.ProjectRayOrigin(screen); var dir = _camera.ProjectRayNormal(screen);
        foreach (var o in _objects.Objects.Where(o => o.PrefabId == "water_source" && !o.Hidden && !o.Locked && !hits.Exists(h => h.Object == o)))
        {
            var inv = o.GodotTransform().AffineInverse(); Vector3 a = inv * from, d = inv.Basis * dir;
            float drop = o.Prefab.Lift / 100f, r = ObjectLayer.StreamRadius(o, o.Prefab), wide = Mathf.Max(r, 0.2f), foot = r * 1.6f + 0.25f;
            float? t = RayBox(a, d, new Aabb(new Vector3(-wide, -drop, -wide), new Vector3(2 * wide, drop, 2 * wide)));
            if (RayBox(a, d, new Aabb(new Vector3(-foot, -drop - 0.02f, -foot), new Vector3(2 * foot, 0.1f, 2 * foot))) is float t2 && (t == null || t2 < t)) t = t2;
            if (t is not float at) continue;
            float dist = (inv.Basis.Inverse() * (d * at)).Length();
            if (dist < ground + 0.15f) hits.Add(new AimHit(AimKind.Object, from + dir * dist, Vector3.Up, default, o, dist));
        }
        hits.Sort((x, y) => x.Dist.CompareTo(y.Dist));
        var order = new List<AimHit>();
        for (int i = 0; i < hits.Count;)
        {   // a group of hits within 2 cm of the first one
            int j = i; while (j < hits.Count && hits[j].Dist - hits[i].Dist < 0.02f) j++;
            order.AddRange(hits.GetRange(i, j - i)
                .OrderByDescending(h => _objects.Selected.Contains(h.Object))
                .ThenBy(h => h.Object.Size.X * h.Object.Size.Y * h.Object.Size.Z)
                .ThenByDescending(h => _objects.Objects.IndexOf(h.Object)));
            i = j;
        }
        // nearest first, volumes (goal area, glow) too (a goal area on a floor piece took the floor first;
        // volumes used to go last); an object inside or behind one: V
        return order.Select(h => h.Object).ToList();
    }
    int _cycle; int? _cycleKey;

    /// <summary>What stands at the aim (the objects, then the dirt / water behind them): V's count restarts when it
    /// changes. A number, not a string: it is worked out several times a frame.</summary>
    int CycleKey(List<PlacedObject> list, Vector2 screen)
    {
        var h = new HashCode();
        foreach (var o in list) h.Add(o);
        h.Add('#');
        foreach (var t in AimedTerrains(screen)) { h.Add(t.Kind); h.Add(t.Index); }
        return h.ToHashCode();
    }

    /// <summary>V: the next object under the crosshair (they stand at the same spot or behind each other); after the
    /// objects comes the dirt or water behind them (brush stroke, blob, water, dirt area: its blue box).</summary>
    void CycleAimedObject()
    {
        var screen = AimPoint();
        var list = PickCandidates(screen);
        var terr = AimedTerrains(screen);
        int total = list.Count + terr.Count;
        if (total < 2) { ShowStatus(total == 1 ? "Only one piece here." : "Nothing here."); return; }
        int key = CycleKey(list, screen);
        if (_cycleKey != key) { _cycleKey = key; _cycle = 0; }
        _cycle = (_cycle + 1) % total;
        string name = PickObject(screen) is PlacedObject o ? o.Prefab?.Name ?? o.PrefabId : TerrainProxyAt(screen)?.Name ?? "dirt";   // (water in front counts first)
        ShowStatus($"{_cycle + 1} of {total} pieces here: the {name}   (V: next)");
    }

    /// <summary>`exclude` plus the colliders of zone objects (goal area, glow): downward height probes pass through them.</summary>
    Godot.Collections.Array<Rid> WithZones(Rid[] exclude)
    {
        if (_zones == null || _zonesVersion != _objects.ShapeVersion)
        {   // the zone colliders, found again only when the objects changed (it was every call, several a frame)
            _zones = new Godot.Collections.Array<Rid>(_objects.BodiesOf(_objects.Objects.Where(o => o.Prefab?.Shape is PrefabShape.Zone or PrefabShape.Glow)));
            _zonesVersion = _objects.ShapeVersion;
        }
        if (exclude == null || exclude.Length == 0) return _zones;
        var list = _zones.Duplicate();
        foreach (var r in exclude) list.Add(r);
        return list;
    }
    Godot.Collections.Array<Rid> _zones;
    int _zonesVersion;

    /// <summary>What a physics mask meant before 00-a, as aim kinds: objects only = pickable objects, blocked by dirt and
    /// ground; layer 1 only = dirt and ground (objects pass); anything else = the first solid surface.</summary>
    static (AimKind Kinds, AimKind Blockers) KindsOfMask(uint mask) => mask switch
    {
        ObjectLayer.PickLayer => (AimKind.Object | AimKind.Zone, AimKind.Dirt | AimKind.Ground),
        1u => (AimKind.Dirt | AimKind.Ground, AimKind.None),
        _ => (AimKind.Solid, AimKind.None),
    };
}
