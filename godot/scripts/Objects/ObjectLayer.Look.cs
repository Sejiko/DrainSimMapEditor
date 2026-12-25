using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>How a placed piece is drawn, with its colliders.</summary>
public partial class ObjectLayer
{
    /// <summary>The object's look alone, for the icon renderer.</summary>
    public Node3D BuildLook(PlacedObject o) => Build(o, ghost: false);

    /// <summary>Materials shared by all objects that use them (built once per colour and state).</summary>
    static readonly Dictionary<string, StandardMaterial3D> _mats = new();
    static readonly Dictionary<Snowman.Shape, Mesh> SnowmanMeshes = new();

    static StandardMaterial3D Shared(string key, System.Func<StandardMaterial3D> make)
    {
        if (!_mats.TryGetValue(key, out var m)) _mats[key] = m = make();
        return m;
    }

    static Node3D Build(PlacedObject o, bool ghost, bool ok = true) => new LookBuilder(o, ghost, ok).Root;

    /// <summary>How thick a water source's stream is drawn (m).</summary>
    public static float StreamRadius(PlacedObject o, Prefab p)
    {
        var set = o.Settings ?? p.Settings;
        return set?.GetValueOrDefault("Mode") is 1 ? 0.3f : Mathf.Clamp(0.05f * Mathf.Pow((float)System.Math.Abs(set?.GetValueOrDefault("Intensity") ?? 2) / 0.5f, 0.72f), 0.03f, 0.9f);
    }

    /// <summary>What a water source does, drawn in the editor (playtest 2): the water falling from it to the ground, as wide
    /// as it is strong, with arrows the way it runs (up where it takes water away). A changed setting draws it again.</summary>
    static void AddStream(Node3D target, PlacedObject o, Prefab p, Vector3 size, Vector3 c0, bool ghost)
    {
        var set = o.Settings ?? p.Settings;
        double much = set?.GetValueOrDefault("Intensity") ?? 2;
        bool holds = set?.GetValueOrDefault("Mode") is 1, takes = much < 0 && !holds;
        float drop = p.Lift / 100f, r = StreamRadius(o, p);
        var tint = takes ? new Color(0.25f, 0.4f, 0.75f) : new Color(0.4f, 0.78f, 1f);
        StandardMaterial3D See(string id, float a) => Shared($"stream|{id}|{takes}|{ghost}", () => new StandardMaterial3D
            { AlbedoColor = tint with { A = ghost ? a * 0.6f : a }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
        void Add(Mesh m, Vector3 at, Material mat, Vector3 turn = default) =>
            target.AddChild(new MeshInstance3D { Mesh = m, Position = at, RotationDegrees = turn, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = DirtAreas.EditorOnlyLayer });
        static Mesh Cyl(float r, float h, float top = -1) => new CylinderMesh { BottomRadius = r, TopRadius = top < 0 ? r : top, Height = h, RadialSegments = 20 };
        Add(new BoxMesh { Size = size }, c0, See("box", 0.16f));            // the area it pours over
        Add(Cyl(r, drop), new Vector3(0, -drop / 2, 0), See("water", 0.6f));
        Add(Cyl(r * 1.6f + 0.25f, 0.04f), new Vector3(0, -drop + 0.03f, 0), See("foot", 0.5f));   // where it lands
        var arrow = See("arrow", 0.95f);
        foreach (float at in new[] { 0.3f, 0.6f })
            Add(Cyl(r + 0.16f, 0.32f, 0.01f), new Vector3(0, -drop * at, 0), arrow, new Vector3(takes ? 0 : 180, 0, 0));
    }

    /// <summary>F2: thin see-through walls on the sides of each game object's box (editor only), coloured by purpose, to check
    /// a model's size, turn and front against the game's box. Colours: see MarkerLegend.</summary>
    public static bool BoxMarkers;
    public static readonly (string Name, Color Color)[] MarkerLegend =
    {
        ("Front (+X, the way the game object faces)", new Color(0.20f, 0.85f, 0.30f)),
        ("Back (-X)", new Color(0.90f, 0.20f, 0.20f)),
        ("Right side (+Y)", new Color(0.20f, 0.45f, 0.95f)),
        ("Left side (-Y)", new Color(0.95f, 0.85f, 0.20f)),
        ("Wall side (wall-mounted objects)", new Color(0.70f, 0.30f, 0.90f)),
        ("Bottom (where it stands)", new Color(0.55f, 0.55f, 0.55f)),
    };

    const string WaterMark = "water_mark";
    /// <summary>Tests: how many parts of an object are marked as letting water through.</summary>
    public int WaterMarks(PlacedObject o) => NodeOf(o)?.FindChildren("*", nameof(MeshInstance3D), true, false).Count(n => n.HasMeta(WaterMark)) ?? 0;

    /// <summary>A piece the water passes through ("Blocks water" off): thin dashed light blue edges, only near by, in the editor alone
    /// (not in pictures). The user wants it subtle.</summary>
    static void AddWaterMark(Node3D target, Vector3 size, Transform3D at)
    {
        const float Dash = 0.14f, Thick = 0.011f;
        var h = size / 2 + Vector3.One * 0.004f;   // just outside the faces
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        void Stroke(Vector3 a, Vector3 b)
        {   // two crossed strips: seen from every side
            var d = (b - a).Normalized(); var u = (Mathf.Abs(d.Y) > 0.9f ? Vector3.Right : Vector3.Up) * (Thick / 2); var v = d.Cross(u);
            foreach (var w in new[] { u + v, u - v }) foreach (var p in new[] { a - w, a + w, b + w, a - w, b + w, b - w }) st.AddVertex(p);
        }
        void Edge(Vector3 a, Vector3 b)
        {   // starts and ends with a dash, so that the corners are drawn
            float len = a.DistanceTo(b); int n = Mathf.Max(1, Mathf.RoundToInt((len / Dash + 1) / 2)) * 2 - 1;
            for (int i = 0; i < n; i += 2) Stroke(a.Lerp(b, i / (float)n), a.Lerp(b, (i + 1) / (float)n));
        }
        foreach (int i in new[] { -1, 1 })
        foreach (int j in new[] { -1, 1 })
        {
            Edge(new(-h.X, i * h.Y, j * h.Z), new(h.X, i * h.Y, j * h.Z));
            Edge(new(i * h.X, -h.Y, j * h.Z), new(i * h.X, h.Y, j * h.Z));
            Edge(new(i * h.X, j * h.Y, -h.Z), new(i * h.X, j * h.Y, h.Z));
        }
        var mi = new MeshInstance3D
        {
            Mesh = st.Commit(), Transform = at, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 40, MaterialOverride = Shared("watermark", () => new()
            {
                AlbedoColor = new Color(0.45f, 0.8f, 1f, 0.75f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            }),
        };
        mi.SetMeta(WaterMark, true);
        target.AddChild(mi);
    }

    /// <summary>A very faint blue over a piece that lets water through, all of it: seen beside pieces that hold it.</summary>
    static void AddWaterTint(Node3D target, Vector3 size, Vector3 at)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size + Vector3.One * 0.006f }, Position = at, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 80, MaterialOverride = Shared("watertint", () => new()
            {
                AlbedoColor = new Color(0.3f, 0.65f, 1f, 0.09f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            }),
        };
        mi.SetMeta(WaterMark, true);
        target.AddChild(mi);
    }

    /// <summary>Cracks on both faces of a crumbling dam wall, one per 2 m, in the editor alone: in the game it looks like any wall.</summary>
    static void AddCracks(Node3D target, Vector3 size, Vector3 at)
    {
        bool alongX = size.X >= size.Z; float len = alongX ? size.X : size.Z, thick = alongX ? size.Z : size.X, high = size.Y;
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 At(Vector2 p, float side) { float o = side * (thick / 2 + 0.006f); return alongX ? new(p.X, p.Y, o) : new(o, p.Y, p.X); }
        void Strip(Vector2 a, Vector2 b, float wa, float wb)
        {
            var n = (b - a).Normalized().Orthogonal();
            foreach (int side in new[] { -1, 1 })
                foreach (var v in new[] { a - n * wa, a + n * wa, b + n * wb, a - n * wa, b + n * wb, b - n * wb }) st.AddVertex(At(v, side));
        }
        int count = Mathf.Clamp(Mathf.RoundToInt(len / 2), 1, 30); float w = Mathf.Min(0.035f, high * 0.02f), step = high / 7, sway = Mathf.Min(0.22f, len * 0.1f);
        for (int c = 0; c < count; c++)
        {
            float x = (c + 0.5f) * len / count - len / 2; var from = new Vector2(x, high / 2);
            for (int i = 1; i <= 6; i++)
            {
                var to = new Vector2(x + sway * ((i * 5 + c * 3) % 7 / 3f - 1), high / 2 - step * i);
                Strip(from, to, w * (7 - i) / 6, w * (6 - i) / 6 + 0.002f);
                if (i % 2 == 0) Strip(from, from + new Vector2((i + c) % 4 < 2 ? sway * 1.6f : -sway * 1.6f, -step * 0.7f), w * 0.6f, 0.002f);   // a side crack
                from = to;
            }
        }
        target.AddChild(new MeshInstance3D
        {
            Mesh = st.Commit(), Position = at, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = Shared("cracks", () => new() { AlbedoColor = new Color(0.08f, 0.07f, 0.06f), Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled }),
        });
    }

    static void AddBoxMarkers(Node3D target, Prefab p, Vector3 size, Vector3 c0)
    {
        const float T = 0.01f;   // 1 cm thin
        StandardMaterial3D M(Color c) => Shared($"marker|{c}", () => new()
        {
            AlbedoColor = c with { A = 0.28f }, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        void Wall(Vector3 sz, Vector3 at, int legend)
        {
            var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = sz }, MaterialOverride = M(MarkerLegend[legend].Color), Position = at,
                Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "BoxMarker" };
            target.AddChild(mi);
        }
        // Godot local: x = Unreal X (front +), z = Unreal Y (right +)
        int wallSide = !p.WallMount ? 0 : p.MountBackPlusY ? 1 : -1;   // which Y face goes against the wall
        Wall(new Vector3(T, size.Y, size.Z), c0 + new Vector3(size.X / 2, 0, 0), 0);
        Wall(new Vector3(T, size.Y, size.Z), c0 - new Vector3(size.X / 2, 0, 0), 1);
        Wall(new Vector3(size.X, size.Y, T), c0 + new Vector3(0, 0, size.Z / 2), wallSide == 1 ? 4 : 2);
        Wall(new Vector3(size.X, size.Y, T), c0 - new Vector3(0, 0, size.Z / 2), wallSide == -1 ? 4 : 3);
        Wall(new Vector3(size.X, T, size.Z), c0 - new Vector3(0, size.Y / 2, 0), 5);
    }
}
