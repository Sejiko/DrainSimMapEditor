using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Draws the placed objects (lookalike shapes in their material's colour), gives each a collider on its own physics layer
/// for picking, outlines the selection, and shows the "ghost" of the prefab in hand.
/// </summary>
public partial class ObjectLayer : Node3D
{
    /// <summary>Physics layer of placed objects (layer 1 = ground and dirt).</summary>
    public const uint PickLayer = 1u << 1;
    /// <summary>What the walker (F) bumps into: every piece's collider, for stairs a slope over the steps instead of their box.</summary>
    public const uint WalkLayer = 1u << 2;

    public readonly List<PlacedObject> Objects = new();
    public readonly HashSet<PlacedObject> Selected = new();
    /// <summary>One drawn object: its node, the look it was built for, its pick colliders and meshes (for the glow).</summary>
    sealed class Entry
    {
        public Node3D Node; public string Key; public Rid[] Bodies; public uint[] Layers; public GeometryInstance3D[] Geometry; public int Glow; public bool Ghosted;
        public Vector3 BuiltSize;   // the size the node was built at (ResizeLive stretches it to the object's size)
    }
    readonly Dictionary<PlacedObject, Entry> _nodes = new();
    readonly Dictionary<Rid, PlacedObject> _byBody = new();
    Node3D _ghost;

    /// <summary>While a scale drag runs: an object whose size alone changed is stretched (its node scaled), not built
    /// again; every drag step reloaded the whole model. The drag's end rebuilds it at its new size.</summary>
    public bool ResizeLive;

    /// <summary>Everything Build reads apart from the position and turn: objects with the same key look the same.</summary>
    static string LookKey(PlacedObject o) => LookKey(o, o.Size);
    static string LookKey(PlacedObject o, Vector3 size) =>
        $"{o.PrefabId}|{size}|{o.Material}|{o.Text}|{o.BlocksWater}|{BoxMarkers}|{(o.Settings == null ? "" : string.Join(",", o.Settings.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value)))}";

    /// <summary>Goes up whenever objects, their look, the selection or the hover may have changed: what is drawn from
    /// them (midpoint dots) is built again only then.</summary>
    public int Version { get; private set; }
    /// <summary>Goes up when objects were added, removed, moved or resized (not on hover or selection): what is worked
    /// out from their shapes (the water blockers, a pool's overflow) is worked out again only then.</summary>
    public int ShapeVersion { get; private set; }

    /// <summary>Bring the drawn objects in line with Objects: unchanged ones are only moved, nodes of removed objects are
    /// reused for new objects that look the same (undo restores copies), and only the rest is built. A full rebuild of every
    /// model on each click was slow on maps with many models.</summary>
    public void Rebuild()
    {
        Version++; ShapeVersion++;
        var live = new HashSet<PlacedObject>(Objects);
        Selected.RemoveWhere(o => !live.Contains(o) && o is not TerrainProxy);   // dirt / water boxes are not in Objects
        var spare = new Dictionary<string, Stack<Entry>>();
        void Spare(PlacedObject o, Entry e)
        {
            _nodes.Remove(o);
            foreach (var r in e.Bodies) _byBody.Remove(r);
            if (!spare.TryGetValue(e.Key, out var st)) spare[e.Key] = st = new Stack<Entry>();
            st.Push(e);
        }
        foreach (var (o, e) in _nodes.ToList())
            if (!live.Contains(o) || e.Key != LookKey(o)) Spare(o, e);
        Paks.PakLibrary.Preload(Objects.Where(o => Paks.PakLibrary.IsPakId(o.PrefabId) && !_nodes.ContainsKey(o)).Select(o => o.PrefabId));
        foreach (var o in Objects)
        {
            if (_nodes.TryGetValue(o, out var e)) { e.Node.Transform = o.GodotTransform(); continue; }
            if (spare.TryGetValue(LookKey(o), out var st) && st.Count > 0)
            {
                e = st.Pop();
                e.Node.Transform = o.GodotTransform();
                _nodes[o] = e;
                foreach (var r in e.Bodies) _byBody[r] = o;
            }
            else Add(o);
        }
        foreach (var st in spare.Values) foreach (var e in st) e.Node.QueueFree();
        foreach (var k in _partBoxes.Keys.Where(k => !live.Contains(k)).ToList()) _partBoxes.Remove(k);
        foreach (var o in Objects) { ApplyGlow(o); ApplyHidden(o); }
    }

    static readonly StringName LayersMeta = "layers_shown";
    /// <summary>Hidden objects: only a faint see-through shape with a light outline (so you still see where they are), no
    /// shadow, and their colliders off (picking and the ground ray pass through).</summary>
    void ApplyHidden(PlacedObject o)
    {
        if (!_nodes.TryGetValue(o, out var e)) return;
        if (e.Ghosted != o.Hidden)
        {
            e.Ghosted = o.Hidden;
            foreach (var g in e.Geometry)
            {
                if (!IsInstanceValid(g)) continue;
                g.Transparency = o.Hidden ? 0.97f : 0f;
                g.CastShadow = o.Hidden ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
                // out of pictures too: the ghost shows only in the editor's own view
                if (o.Hidden) { g.SetMeta(LayersMeta, g.Layers); g.Layers = DirtAreas.EditorOnlyLayer; }
                else if (g.HasMeta(LayersMeta)) { g.Layers = g.GetMeta(LayersMeta).AsUInt32(); g.RemoveMeta(LayersMeta); }
            }
            for (int i = 0; i < e.Bodies.Length; i++) PhysicsServer3D.BodySetCollisionLayer(e.Bodies[i], o.Hidden ? 0 : e.Layers[i]);
        }
        ApplyGlow(o);
    }

    /// <summary>Refresh one object after it moved or changed (rebuilt only when its look changed).</summary>
    public void Refresh(PlacedObject o)
    {
        Version++;
        if (_nodes.ContainsKey(o)) ShapeVersion++;   // a placed object (a dirt / water box being dragged is none)
        if (_nodes.TryGetValue(o, out var e))
        {
            if (Objects.Contains(o) && (e.Key == LookKey(o) || ResizeLive && !Slabs.IsSlabbed(o.PrefabId) && e.Key == LookKey(o, e.BuiltSize)))   // (a door is built anew: its opening keeps its size, and one built tiny came out one-sided when stretched)
            { Show(o, e); ApplyGlow(o); ApplyHidden(o); return; }
            _nodes.Remove(o);
            foreach (var r in e.Bodies) _byBody.Remove(r);
            e.Node.QueueFree();
        }
        if (Objects.Contains(o)) { Add(o); ApplyGlow(o); ApplyHidden(o); }
    }

    void Add(PlacedObject o)
    {
        var node = Build(o, ghost: false);
        AddChild(node);
        var bodies = node.FindChildren("*", "StaticBody3D", true, false).Cast<StaticBody3D>().ToList();
        var e = new Entry
        {
            Node = node, Key = LookKey(o), BuiltSize = o.Size,
            Bodies = bodies.Select(b => b.GetRid()).ToArray(), Layers = bodies.Select(b => b.CollisionLayer).ToArray(),
            Geometry = node.FindChildren("*", nameof(GeometryInstance3D), true, false).Cast<GeometryInstance3D>().Where(g => !g.HasMeta(WaterMark)).ToArray(),
        };
        _nodes[o] = e;
        foreach (var r in e.Bodies) _byBody[r] = o;
    }

    /// <summary>Tests: the node drawing an object (null when it has none).</summary>
    public Node3D NodeOf(PlacedObject o) => _nodes.TryGetValue(o, out var e) ? e.Node : null;

    int _intersectionsVersion = -1;

    /// <summary>Move an object's visuals without rebuilding (its colliders are children and follow).
    /// `drawnOff`: drawn that far (Unreal) from where it is, while it glides there.</summary>
    public void UpdateTransform(PlacedObject o, Vector3 drawnOff = default)
    {
        Version++;
        if (_nodes.TryGetValue(o, out var e)) { ShapeVersion++; Show(o, e); if (drawnOff != default) e.Node.Position += new Vector3(drawnOff.X, drawnOff.Z, drawnOff.Y) / 100; }
    }

    /// <summary>Something about the objects' shapes changed that Refresh / Rebuild did not see (a setting such as
    /// "Blocks water"): what is worked out from the shapes is worked out again.</summary>
    public void ShapeChanged() { Version++; ShapeVersion++; }

    void Show(PlacedObject o, Entry e)
    {
        var t = o.GodotTransform();
        if (o.Size != e.BuiltSize && e.BuiltSize.X > 0 && e.BuiltSize.Y > 0 && e.BuiltSize.Z > 0)
        {   // stretched (ResizeLive): the node's own axes are Unreal X, Z, Y
            var r = new Vector3(o.Size.X / e.BuiltSize.X, o.Size.Z / e.BuiltSize.Z, o.Size.Y / e.BuiltSize.Y);
            t.Basis *= Basis.FromScale(r);
        }
        e.Node.Transform = t;
    }

    /// <summary>The object of a collider, locked ones included (E opens a locked object's settings, read only).</summary>
    public PlacedObject AnyObjectOf(Rid body) => _byBody.TryGetValue(body, out var o) ? o : null;
    public PlacedObject ObjectOf(Rid body) => _byBody.TryGetValue(body, out var o) && !o.Hidden && !o.Locked ? o : null;

    public Rid[] BodiesOf(IEnumerable<PlacedObject> objects) =>
        objects.Where(_nodes.ContainsKey).SelectMany(o => _nodes[o].Bodies).ToArray();

    public void SetSelection(IEnumerable<PlacedObject> objects)
    {
        Version++;
        var before = Selected.ToList();
        Selected.Clear();
        foreach (var o in objects) Selected.Add(o);
        foreach (var o in before.Concat(Selected).Distinct().ToList()) ApplyGlow(o);
    }

    // ---------------------------------------------------------------- ghost
    public void ShowGhost(PlacedObject o, bool ok) => ShowGhosts(o == null ? null : new[] { o }, ok);

    /// <summary>Several see-through copies at once (zoop: a row of building pieces). Rebuilt only when its look changes (prefab, size, material, settings, placeable); otherwise only moved.
    /// Rebuilding on every mouse move loaded a whole model per frame (slow with the street lamps).</summary>
    public void ShowGhosts(IReadOnlyList<PlacedObject> list, bool ok)
    {
        string key = list == null || list.Count == 0 ? null
            : ok + "|" + string.Join(";", list.Select(o => $"{o.PrefabId},{o.Size},{o.Material},{(o.Settings == null ? "" : string.Join(",", o.Settings.Select(kv => kv.Key + "=" + kv.Value)))}"));
        if (key != null && key == _ghostKey && IsInstanceValid(_ghost) && _ghost.GetChildCount() == list.Count)
        {
            for (int i = 0; i < list.Count; i++) ((Node3D)_ghost.GetChild(i)).Transform = list[i].GodotTransform();
            return;
        }
        _ghost?.QueueFree();
        _ghost = null;
        _ghostKey = key;
        if (key == null) return;
        _ghost = new Node3D { Name = "Ghosts" };
        foreach (var o in list) _ghost.AddChild(Build(o, ghost: true, ok));
        AddChild(_ghost);
    }
    string _ghostKey;

    // ---------------------------------------------------------------- hover
    PlacedObject _hover;
    readonly HashSet<PlacedObject> _preview = new();
    /// <summary>Box select: the objects the box would take, lit like the hover while sweeping (PO: nothing showed until
    /// the button was let go).</summary>
    public void SetPreview(IEnumerable<PlacedObject> objects)
    {
        var next = objects?.ToHashSet() ?? new HashSet<PlacedObject>();
        if (next.SetEquals(_preview)) return;
        var changed = _preview.Concat(next).Distinct().ToList();
        _preview.Clear(); _preview.UnionWith(next);
        Version++;
        foreach (var o in changed) ApplyGlow(o);
    }
    public IReadOnlyCollection<PlacedObject> Preview => _preview;
    public PlacedObject Hovered => _hover;
    /// <summary>Tests: does the object's node show the hover or selection glow?</summary>
    public bool Glows(PlacedObject o) => _nodes.TryGetValue(o, out var e) && e.Glow is 1 or 2;
    /// <summary>Light glow on the object a tool would act on (under the crosshair).</summary>
    public void SetHover(PlacedObject o)
    {
        if (o == _hover) return;
        var old = _hover; _hover = o;
        if (old != o) Version++;
        if (old != null) ApplyGlow(old);
        if (o != null) ApplyGlow(o);
    }
}
