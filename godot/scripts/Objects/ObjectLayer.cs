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

    public readonly List<PlacedObject> Objects = new();
    public readonly HashSet<PlacedObject> Selected = new();
    readonly Dictionary<PlacedObject, Node3D> _nodes = new();
    readonly Dictionary<Rid, PlacedObject> _byBody = new();
    Node3D _ghost;
    StandardMaterial3D _outline;

    public override void _Ready()
    {
        _outline = new StandardMaterial3D
        {
            AlbedoColor = Ui.UiTheme.Hover,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Front,
            Grow = true, GrowAmount = 0.04f,
        };
    }

    public void Rebuild()
    {
        foreach (var n in _nodes.Values) n.QueueFree();
        _nodes.Clear(); _byBody.Clear();
        Selected.RemoveWhere(o => !Objects.Contains(o));
        foreach (var o in Objects) Add(o);
    }

    /// <summary>Refresh one object after it moved or changed.</summary>
    public void Refresh(PlacedObject o)
    {
        if (_nodes.Remove(o, out var old))
        {
            foreach (var kv in _byBody.Where(kv => kv.Value == o).ToList()) _byBody.Remove(kv.Key);
            old.QueueFree();
        }
        if (Objects.Contains(o)) Add(o);
    }

    void Add(PlacedObject o)
    {
        var node = Build(o, ghost: false, Selected.Contains(o));
        AddChild(node);
        _nodes[o] = node;
        foreach (var body in node.FindChildren("*", "StaticBody3D", true, false).Cast<StaticBody3D>())
            _byBody[body.GetRid()] = o;
    }

    /// <summary>Move an object's visuals without rebuilding (colliders follow on Rebuild).</summary>
    public void UpdateTransform(PlacedObject o)
    {
        if (_nodes.TryGetValue(o, out var n)) n.Transform = o.GodotTransform();
    }

    public PlacedObject ObjectOf(Rid body) => _byBody.TryGetValue(body, out var o) ? o : null;

    public Rid[] BodiesOf(IEnumerable<PlacedObject> objects) =>
        objects.Where(_nodes.ContainsKey)
               .SelectMany(o => _nodes[o].FindChildren("*", "StaticBody3D", true, false).Cast<StaticBody3D>())
               .Select(b => b.GetRid()).ToArray();

    public void SetSelection(IEnumerable<PlacedObject> objects)
    {
        var before = Selected.ToList();
        Selected.Clear();
        foreach (var o in objects) Selected.Add(o);
        foreach (var o in before.Concat(Selected).Distinct().ToList()) Refresh(o);
    }

    // ---------------------------------------------------------------- ghost
    public void ShowGhost(PlacedObject o, bool ok)
    {
        _ghost?.QueueFree();
        _ghost = null;
        if (o == null) return;
        _ghost = Build(o, ghost: true, false, ok);
        AddChild(_ghost);
    }

    // ---------------------------------------------------------------- visuals
    Node3D Build(PlacedObject o, bool ghost, bool selected, bool ok = true)
    {
        var p = o.Prefab;
        var root = new Node3D { Name = p?.Id ?? "object" };
        root.Transform = o.GodotTransform();
        if (p == null) return root;
        var size = o.GodotSize;
        Color color = p.Kind switch
        {
            PrefabKind.PlayerStart => new Color(0.30f, 0.65f, 0.95f),
            PrefabKind.TruckSpawn => new Color(0.95f, 0.62f, 0.20f),
            _ => Prefabs.Material(o.Material).Color,
        };
        var mat = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.9f };
        if (selected)
        {
            mat.EmissionEnabled = true;
            mat.Emission = Ui.UiTheme.Accent;
            mat.EmissionEnergyMultiplier = 0.45f;
        }
        if (ghost)
        {
            mat.AlbedoColor = (ok ? color : Ui.UiTheme.Error) with { A = 0.45f };
            mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        }

        void Part(Mesh mesh, Vector3 at, Shape3D shape)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = at };
            if (ghost) mi.Layers = DirtAreas.EditorOnlyLayer;
            if (selected) mi.MaterialOverlay = _outline;
            root.AddChild(mi);
            if (ghost || shape == null) return;
            var body = new StaticBody3D { CollisionLayer = PickLayer, CollisionMask = 0, Position = at };
            body.AddChild(new CollisionShape3D { Shape = shape });
            root.AddChild(body);
        }

        switch (p.Shape)
        {
            case PrefabShape.Box:
                Part(new BoxMesh { Size = size }, Vector3.Zero, new BoxShape3D { Size = size });
                break;
            case PrefabShape.Cylinder:
                Part(new CylinderMesh { TopRadius = size.X / 2, BottomRadius = size.X / 2, Height = size.Y, RadialSegments = 32 },
                     Vector3.Zero, new CylinderShape3D { Radius = Mathf.Max(size.X, size.Z) / 2, Height = size.Y });
                break;
            case PrefabShape.Sphere:
                Part(new SphereMesh { Radius = size.X / 2, Height = size.Y }, Vector3.Zero, new SphereShape3D { Radius = Mathf.Max(size.X, size.Y) / 2 });
                break;
            case PrefabShape.Capsule:   // player start: a person-sized capsule standing on Position, with a nose showing the facing
                Part(new CapsuleMesh { Radius = size.X / 2, Height = size.Y }, new Vector3(0, size.Y / 2, 0),
                     new CapsuleShape3D { Radius = size.X / 2, Height = size.Y });
                Part(new BoxMesh { Size = new Vector3(0.25f, 0.12f, 0.12f) }, new Vector3(size.X / 2, size.Y * 0.85f, 0), null);
                break;
            case PrefabShape.Truck:     // truck spawn: a truck-sized box standing on Position, cab at the front (+X)
                Part(new BoxMesh { Size = new Vector3(size.X * 0.7f, size.Y * 0.8f, size.Z) }, new Vector3(-size.X * 0.15f, size.Y * 0.4f + 0.2f, 0),
                     new BoxShape3D { Size = new Vector3(size.X, size.Y, size.Z) });
                Part(new BoxMesh { Size = new Vector3(size.X * 0.28f, size.Y * 0.7f, size.Z * 0.95f) }, new Vector3(size.X * 0.35f, size.Y * 0.35f + 0.2f, 0), null);
                break;
        }
        return root;
    }
}
