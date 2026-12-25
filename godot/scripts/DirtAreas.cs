using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Areas of diggable dirt marked on the map. Each area is a rectangle on the voxel grid (30 uu = 0.3 m) whose top
/// rises `Raise` above what lies under it: the ground (landscape or default dirt surface), or the dirt of earlier areas
/// where it overlaps them, so dirt placed on dirt stacks up. Also draws the default dirt slab and the map border
/// (the edge of the voxel world) and gives the dirt collision so it can be aimed at. The editor keeps the undo history.
/// </summary>
public partial class DirtAreas : Node3D
{
    /// <summary>Rectangle in voxel coordinates, inclusive (x0 ≤ x1, y0 ≤ y1); x = Unreal +X, y = Unreal +Y.
    /// Raise: dirt top above what lies under it, in uu (NaN = use RaiseUu).
    /// Flat: one level top (PO: "flush"), Raise above the highest ground under it, instead of following the ground.</summary>
    /// Solid (playtest 1): Raise counts from the ground itself, and where it overlaps other dirt the higher top wins, so
    /// overlapping pieces are one solid block. Areas of older levels (not solid) stack on what lies under them.
    public record struct Area(int X0, int Y0, int X1, int Y1, double Raise = double.NaN, bool Column = false, bool Flat = false, int Group = 0, bool Solid = false, HillMap Map = null)
    {
        public bool Covers(int vx, int vy) => vx >= X0 && vx <= X1 && vy >= Y0 && vy <= Y1 && (Map == null || !float.IsNaN(Map.At(vx - X0, vy - Y0, X1 - X0 + 1, Y1 - Y0 + 1)));
    }

    public readonly List<Area> Areas = new();
    /// <summary>Stroke: spheres of one brush stroke share a number (0 = a single sphere); a stroke is drawn as one smooth
    /// tube and removed as a whole.</summary>
    public record struct Sphere(double X, double Y, double Z, double R, int Stroke = 0);
    /// <summary>Dirt balls (voxel coordinates, radius in voxels), like the game editor's dirt brush.</summary>
    public readonly List<Sphere> Spheres = new();
    /// <summary>Rounding radius of area edges in voxels (smooth edges dig like the game's own dirt).</summary>
    public const double EdgeRound = 1.0;
    /// <summary>How far a dirt area rises above what lies under it, in uu.</summary>
    public double RaiseUu = 50;
    /// <summary>Voxels kept free along the world edge (the edge of the voxel world).</summary>
    public const int EdgeMargin = 2;

    public Landscape Landscape;
    /// <summary>No default dirt layer: the ground is the landscape or the game's base floor.</summary>
    public bool Superflat { get => _superflat; set { _superflat = value; ClearTops(); UpdateSlab(); } }
    bool _superflat;
    MeshInstance3D _slab;
    StaticBody3D _slabBody;
    readonly List<Node3D> _meshes = new();
    MeshInstance3D _preview;
    StandardMaterial3D _dirtMat, _columnMat, _previewMat, _slabMat, _brushPreviewMat;
    /// <summary>Per column: the areas covering it (indices, in order) and their tops. Only the covering ones: an array with a
    /// slot for every area, per column, took gigabytes on an imported map with 3000 areas.</summary>
    readonly Dictionary<(int, int), (int[] Index, double[] Top)> _tops = new();
    /// <summary>Area indices per 16 x 16 voxel block (built when needed): a column only tests the areas near it.</summary>
    List<int>[] _blocks;
    int _blocksFor = -1;
    const int Block = 16, Blocks = 2 * GameUnits.HalfVoxels / Block;
    void ClearTops() { _brushTops = null; _waterZ = null; _tops.Clear(); _blocks = null; _flat.Clear(); _rims.Clear(); }
    /// <summary>Flat areas: the level of their top (uu), per area index.</summary>
    readonly Dictionary<int, double> _flat = new();

    public override void _Ready()
    {
        _dirtMat = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.33f, 0.22f), Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _columnMat = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.25f, 0.16f), Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _previewMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.85f, 0.55f, 0.25f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        // 2.2 brush ball and stroke preview: drawn normally where it is in sight, only faint where dirt or objects hide it
        // (the always-on-top look made a ball behind dirt look as if it sat on it)
        _brushPreviewMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.85f, 0.55f, 0.25f, 0.6f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            NextPass = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.85f, 0.55f, 0.25f, 0.15f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        _slabMat = new StandardMaterial3D { AlbedoColor = new Color(0.40f, 0.30f, 0.21f), Roughness = 1 };
        _preview = new MeshInstance3D { Name = "Preview", MaterialOverride = _previewMat, Visible = false, Layers = EditorOnlyLayer };
        AddChild(_preview);

        // default dirt slab of every editor scene: the whole voxel world at the default surface
        double half = GameUnits.HalfWorld;
        var slab = new MeshInstance3D
        {
            Name = "DefaultSlab",
            Mesh = new PlaneMesh { Size = new Vector2((float)(2 * half / 100), (float)(2 * half / 100)) },
            MaterialOverride = _slabMat,
            Position = new Vector3(0, (float)(GameUnits.DefaultSurfaceZ / 100), 0),
        };
        AddChild(slab);
        var slabBody = new StaticBody3D { Name = "DefaultSlabCollision", Position = slab.Position - new Vector3(0, 0.5f, 0) };
        slabBody.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3((float)(2 * half / 100), 1, (float)(2 * half / 100)) } });
        AddChild(slabBody);
        _slab = slab; _slabBody = slabBody;
        UpdateSlab();
    }

    /// <summary>The default dirt slab, or on superflat levels the game's base floor (grey, at its own height).</summary>
    void UpdateSlab()
    {
        if (_slab == null) return;
        double z = _superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ;
        _slab.Position = new Vector3(0, (float)(z / 100), 0);
        _slabBody.Position = _slab.Position - new Vector3(0, 0.5f, 0);
        _slab.MaterialOverride = _superflat ? GridFloor() : _slabMat;
    }

    /// <summary>The superflat floor: grey with the 15 cm water grid (PO: lines on the snap points), stronger 1.5 m and 7.5 m lines (the plain grey gave no
    /// sense of position or height).</summary>
    static ShaderMaterial GridFloor()
    {
        var sh = new Shader
        {
            Code = @"shader_type spatial;
varying vec3 wp;
void vertex() { wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
float lines(vec2 p) { vec2 g = abs(fract(p - 0.5) - 0.5) / fwidth(p); return 1.0 - min(min(g.x, g.y), 1.0); }
void fragment() {
    vec3 c = vec3(0.50, 0.50, 0.49);
    // on the water grid (15 cm, from the origin like Snapped): fine lines every cell, fading out where they would blur
    // into grey, then every 10 cells (1.5 m) and every 50 (7.5 m)
    vec2 f = wp.xz / 0.15;
    float fine = clamp(1.6 - length(fwidth(f)) * 2.0, 0.0, 1.0);
    c = mix(c, c * 0.82, lines(f) * 0.5 * fine);
    c = mix(c, c * 0.70, lines(f / 10.0) * 0.75);
    c = mix(c, vec3(0.22, 0.24, 0.26), lines(f / 50.0) * 0.85);
    ALBEDO = c;
    ROUGHNESS = 1.0;
}",
        };
        return new ShaderMaterial { Shader = sh };
    }

    /// <summary>Render layer of editor-only helpers (map border, drag preview): pictures and exports leave it out.</summary>
    public const uint EditorOnlyLayer = 1u << 1;

    /// <summary>Water reaches the red border itself (the game's water image covers all ±7680 uu); only dirt keeps EdgeMargin.</summary>
    public static int WaterMinVoxel => -GameUnits.HalfVoxels;
    public static int WaterMaxVoxel => GameUnits.HalfVoxels - 1;

    public static int MinVoxel => -GameUnits.HalfVoxels + EdgeMargin;
    public static int MaxVoxel => GameUnits.HalfVoxels - 1 - EdgeMargin;

    /// <summary>Can dirt go into this column? Dirt only exists inside the voxel world (the 153.6 m square).</summary>
    public static bool Inside(Vector2I v) => v.X >= MinVoxel && v.X <= MaxVoxel && v.Y >= MinVoxel && v.Y <= MaxVoxel;

    /// <summary>
    /// The map border: a red wall around the build area (the dirt square), strong at the ground and fading out upwards,
    /// following the ground of the landscape (null: flat). Outside it dirt, digging and water do not work (red).
    /// </summary>
    public static MeshInstance3D BoundsFrame(Landscape land, bool superflat = false)
    {
        double half = GameUnits.HalfWorld;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int n = 96;
        var bottom = Ui.UiTheme.Error with { A = 0.8f };
        var line = new Color(0.85f, 0.08f, 0.08f);
        var top = Ui.UiTheme.Error with { A = 0.12f };   // up to the water ceiling, see-through
        Vector3 P(double x, double y)
        {
            double z = BareGround(land, superflat, x, y);
            return new Vector3((float)(x / 100), (float)(z / 100) + 0.05f, (float)(y / 100));
        }
        // the top edge: the game's water ceiling (water above it falls through), at least 6 m over the ground
        Vector3 Up(Vector3 p) => new(p.X, Math.Max((float)(GameUnits.WaterCeilingZ / 100), p.Y + 6), p.Z);
        void V(Vector3 p, Color c) { st.SetColor(c); st.AddVertex(p); }
        var corners = new[] { (-half, -half), (half, -half), (half, half), (-half, half) };
        
        for (int c = 0; c < 4; c++)
        {
            var (x0, y0) = corners[c]; var (x1, y1) = corners[(c + 1) % 4];
            for (int i = 0; i < n; i++)
            {
                double t0 = (double)i / n, t1 = (double)(i + 1) / n;
                var a = P(x0 + (x1 - x0) * t0, y0 + (y1 - y0) * t0);
                var b = P(x0 + (x1 - x0) * t1, y0 + (y1 - y0) * t1);
                var bt = Up(b); var at = Up(a);
                V(a, bottom); V(b, bottom); V(bt, top);
                V(a, bottom); V(bt, top); V(at, top);
                Vector3 high = Vector3.Up * 0.25f, dip = Vector3.Down * 0.3f;   // a solid line along the ground: the see-through wall alone looked like pink sky
                V(a + dip, line); V(b + dip, line); V(b + high, line);
                V(a + dip, line); V(b + high, line); V(a + high, line);
            }
        }
        var frame = new MeshInstance3D
        {
            Name = "MapBorder",
            Mesh = st.Commit(),
            Layers = EditorOnlyLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                VertexColorIsSrgb = true,   // else the red is washed out to pink
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        frame.AddChild(WalkFrame(land, superflat));
        return frame;
    }

    /// <summary>Points along the line the player can walk up to (uu), `step` apart, with the direction the line runs in.</summary>
    public static IEnumerable<(double X, double Y, double Dx, double Dy)> WalkLine(double step)
    {
        const double R = GameUnits.WalkCorner, S = GameUnits.WalkHalf - R;   // straight for 2 S, then a quarter circle
        double side = 2 * S + Math.PI / 2 * R; int n = (int)Math.Round(4 * side / step);
        for (int i = 0; i < n; i++)
        {
            double at = 4 * side * i / n; int k = (int)(at / side); at -= k * side;
            double x, y, dx, dy;   // the side at +x, turned k quarters
            if (at < 2 * S) (x, y, dx, dy) = (S + R, at - S, 0, 1);
            else { double a = (at - 2 * S) / R; (x, y, dx, dy) = (S + R * Math.Cos(a), S + R * Math.Sin(a), -Math.Sin(a), Math.Cos(a)); }
            for (; k > 0; k--) (x, y, dx, dy) = (-y, x, -dy, dx);
            yield return (x, y, dx, dy);
        }
    }

    /// <summary>The dotted line on the ground where the player is stopped in the game, 3.8 m inside the red border (user, 2026-12-25:
    /// "mismatch water vs walking border"). Near the camera it also shows faintly through walls and dirt standing on it.</summary>
    public static MeshInstance3D WalkFrame(Landscape land, bool superflat = false)
    {
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        const float Long = 0.35f, Wide = 0.09f, High = 0.16f;   // half length, half width, height (m) of a dash
        double Z(double x, double y) => BareGround(land, superflat, x, y) / 100;
        foreach (var (x, y, dx, dy) in WalkLine(130))
        {
            Vector3 along = new((float)dx, 0, (float)dy), across = new((float)-dy, 0, (float)dx);
            Vector3 End(int way) { var e = new Vector3((float)(x / 100), 0, (float)(y / 100)) + along * (Long * way); return e with { Y = (float)Z(e.X * 100, e.Z * 100) }; }
            Vector3 a = End(-1), b = End(1), s = across * Wide, up = Vector3.Up * High, down = Vector3.Down * 0.3f;
            void Quad(Vector3 p, Vector3 q, Vector3 r, Vector3 t) { st.AddVertex(p); st.AddVertex(q); st.AddVertex(r); st.AddVertex(p); st.AddVertex(r); st.AddVertex(t); }
            Quad(a - s + up, b - s + up, b + s + up, a + s + up);
            Quad(a - s + down, b - s + down, b - s + up, a - s + up); Quad(a + s + down, b + s + down, b + s + up, a + s + up);
            Quad(a - s + down, a + s + down, a + s + up, a - s + up); Quad(b - s + down, b + s + down, b + s + up, b - s + up);
        }
        var through = new StandardMaterial3D
        {
            AlbedoColor = WalkColor with { A = 0.3f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DistanceFadeMode = BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha, DistanceFadeMinDistance = 40, DistanceFadeMaxDistance = 25,
        };
        return new MeshInstance3D
        {
            Name = "WalkBorder", Mesh = st.Commit(), Layers = EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = WalkColor, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled, NextPass = through },
        };
    }
    public static readonly Color WalkColor = new(1f, 0.84f, 0.2f);

    public static Area MakeArea(Vector2I a, Vector2I b) =>
        new(Math.Clamp(Math.Min(a.X, b.X), MinVoxel, MaxVoxel), Math.Clamp(Math.Min(a.Y, b.Y), MinVoxel, MaxVoxel),
            Math.Clamp(Math.Max(a.X, b.X), MinVoxel, MaxVoxel), Math.Clamp(Math.Max(a.Y, b.Y), MinVoxel, MaxVoxel));

    /// <summary>Voxel column under a Godot position.</summary>
    public static Vector2I VoxelAt(Vector3 godot) =>
        new((int)Math.Floor(godot.X * 100 / GameUnits.Voxel), (int)Math.Floor(godot.Z * 100 / GameUnits.Voxel));

    /// <summary>Ground height (uu) under the centre of a voxel column: the landscape or the default dirt surface.</summary>
    public double GroundUu(int vx, int vy)
    {
        double x = (vx + 0.5) * GameUnits.Voxel, y = (vy + 0.5) * GameUnits.Voxel;
        return BareGround(Landscape, _superflat, x, y);
    }

    static double BareGround(Landscape land, bool superflat, double x, double y)
    {
        double? h = land?.HeightAtUnreal(x, y);
        return superflat ? h ?? GameUnits.BaseFloorZ : Math.Max(h ?? GameUnits.DefaultSurfaceZ, GameUnits.DefaultSurfaceZ);
    }

    /// <summary>A copy of the dirt (not in the tree) whose ground and dirt tops can be read off the main thread.</summary>
    public DirtAreas Snapshot()
    {
        var d = new DirtAreas { Landscape = Landscape, RaiseUu = RaiseUu, Superflat = Superflat };
        d.Areas.AddRange(Areas); d.Spheres.AddRange(Spheres);
        (d._waterZ, d._waterZFor) = (WaterGrid(), _waterZFor);   // what either of them works out, the other has too
        return d;
    }

    /// <summary>A free number for the areas of one fill: they share it (> 0) and are selected, moved and deleted as one piece.</summary>
    public int NewAreaGroup() => Areas.Count == 0 ? 1 : Areas.Max(a => a.Group) + 1;
    /// <summary>The areas of the piece a belongs to (one fill), or a alone.</summary>
    public List<Area> GroupOf(Area a) => a.Group > 0 ? Areas.Where(o => o.Group == a.Group).ToList() : new List<Area> { a };

    public double RaiseOf(Area a) => double.IsNaN(a.Raise) ? RaiseUu : a.Raise;
    /// <summary>The raise in one column: a hill has its own in each; Raise is its highest one (changed, the whole hill goes along).</summary>
    double RaiseAt(Area a, int vx, int vy) => a.Map == null ? RaiseOf(a)
        : a.Map.At(vx - a.X0, vy - a.Y0, a.X1 - a.X0 + 1, a.Y1 - a.Y0 + 1) is var r && float.IsNaN(r) ? double.NaN
            : Math.Max(a.Map.UnderAt(vx - a.X0, vy - a.Y0, a.X1 - a.X0 + 1, a.Y1 - a.Y0 + 1) is var u && !float.IsNaN(u) ? u + 2 : 1, r + RaiseOf(a) - a.Map.Max);

    /// <summary>The underside (uu) of a hill that lies in the air there; NaN: it goes down to the ground.</summary>
    public double UndersideUu(int i, int vx, int vy) => Areas[i] is { Map: { } m } a && m.UnderAt(vx - a.X0, vy - a.Y0, a.X1 - a.X0 + 1, a.Y1 - a.Y0 + 1) is var u && !float.IsNaN(u) ? GroundUu(vx, vy) + u : double.NaN;

    /// <summary>The lowest underside (uu) of a hill that lies in the air; NaN: some of it goes down to the ground.</summary>
    public double LowestUndersideUu(int i)
    {
        var a = Areas[i]; if (a.Map?.Floats != true) return double.NaN; double lo = double.MaxValue;
        for (int x = a.X0; x <= a.X1; x++) for (int y = a.Y0; y <= a.Y1; y++) if (a.Covers(x, y)) { double u = UndersideUu(i, x, y); if (double.IsNaN(u)) return u; lo = Math.Min(lo, u); }
        return lo;
    }

    /// <summary>The highest top (uu) of a hill.</summary>
    public double HighestTopUu(int i)
    {
        var a = Areas[i]; double hi = double.MinValue;
        for (int x = a.X0; x <= a.X1; x++) for (int y = a.Y0; y <= a.Y1; y++) if (TopUu(i, x, y) is var t && t > hi) hi = t;
        return hi;
    }

    static int BlockOf(int v) => Math.Clamp((v + GameUnits.HalfVoxels) / Block, 0, Blocks - 1);

    (int[] Index, double[] Top) ColumnTops(int vx, int vy)
    {
        if (_tops.TryGetValue((vx, vy), out var t)) return t;
        EnsureBlocks();
        var near = _blocks[BlockOf(vy) * Blocks + BlockOf(vx)];
        var idx = new List<int>(); var top = new List<double>();
        double under = GroundUu(vx, vy);
        if (near != null)
            foreach (int i in near)   // in area order: later areas stack on earlier ones
            {
                if (!Areas[i].Covers(vx, vy)) continue;
                double h = TopOver(i, under, vx, vy);
                idx.Add(i); top.Add(h);
                under = Math.Max(under, h);
            }
        t = (idx.ToArray(), top.ToArray());
        _tops[(vx, vy)] = t;
        return t;
    }

    /// <summary>Area i's top over `under` (what lies below it in that column).</summary>
    double TopOver(int i, double under, int vx, int vy) => Areas[i].Flat ? Math.Max(FlatTopUu(i), under)
        : Areas[i].Solid ? Math.Max(OwnTopUu(Areas[i], vx, vy), under) : Math.Min(under + RaiseAt(Areas[i], vx, vy), GameUnits.MaxTopZ);

    /// <summary>A solid area's own top in a column (uu), whatever other dirt is there.</summary>
    public double OwnTopUu(Area a, int vx, int vy) => Math.Min(GroundUu(vx, vy) + RaiseAt(a, vx, vy), GameUnits.MaxTopZ);

    /// <summary>A flat area's level: its raise above the highest ground (and earlier dirt) it covers.</summary>
    public double FlatTopUu(int i)
    {
        if (_flat.TryGetValue(i, out double f)) return f;
        EnsureBlocks();
        var a = Areas[i]; double hi = double.MinValue;
        for (int x = a.X0; x <= a.X1; x++) for (int y = a.Y0; y <= a.Y1; y++) hi = Math.Max(hi, a.Solid ? GroundUu(x, y) : UnderUu(i, x, y));
        return _flat[i] = Math.Min(hi + RaiseOf(a), GameUnits.MaxTopZ);
    }

    /// <summary>What lies under area i in a column: the ground and the areas placed before it.</summary>
    double UnderUu(int i, int vx, int vy)
    {
        double under = GroundUu(vx, vy);
        var near = _blocks[BlockOf(vy) * Blocks + BlockOf(vx)];
        if (near != null)
            foreach (int j in near)
            {
                if (j >= i) break;
                if (Areas[j].Covers(vx, vy)) under = Math.Max(under, TopOver(j, under, vx, vy));
            }
        return under;
    }

    /// <summary>The highest surface under a rectangle (uu), counting the areas placed before number `before` only, and
    /// whether there is such dirt under it.</summary>
    public (double Top, double Ground, bool OnDirt) HighestUnderUu(Area a, int before)
    {
        EnsureBlocks();
        double hi = double.MinValue, ground = double.MinValue; bool dirt = false;
        for (int x = a.X0; x <= a.X1; x++)
        for (int y = a.Y0; y <= a.Y1; y++)
        {
            double g = GroundUu(x, y), u = UnderUu(before, x, y);
            ground = Math.Max(ground, g); hi = Math.Max(hi, u); dirt |= u > g + 0.5;
        }
        return (hi, ground, dirt);
    }

    /// <summary>Playtest 2, "one level top": a solid piece `height` uu high. Where it touches earlier dirt the whole piece
    /// gets one flat top, that much above the highest dirt under it; on bare ground it follows the ground.</summary>
    public Area OnTop(Area a, double height, int before)
    {
        var (top, ground, dirt) = HighestUnderUu(a, before);
        return dirt ? a with { Solid = true, Flat = true, Raise = Math.Min(top + height, GameUnits.MaxTopZ) - ground } : a with { Solid = true, Raise = height };
    }

    /// <summary>The lowest ground (and earlier dirt) under area i (uu): a flat area's box reaches down to it.</summary>
    public double LowestUnderUu(int i)
    {
        EnsureBlocks();
        var a = Areas[i]; double lo = double.MaxValue;
        for (int x = a.X0; x <= a.X1; x++) for (int y = a.Y0; y <= a.Y1; y++) lo = Math.Min(lo, UnderUu(i, x, y));
        return lo;
    }

    void EnsureBlocks()
    {
        if (_blocks == null || _blocksFor != Areas.Count)
        {
            _blocks = new List<int>[Blocks * Blocks];
            for (int i = 0; i < Areas.Count; i++)
            {
                var a = Areas[i];
                for (int by = BlockOf(a.Y0); by <= BlockOf(a.Y1); by++)
                for (int bx = BlockOf(a.X0); bx <= BlockOf(a.X1); bx++)
                    (_blocks[by * Blocks + bx] ??= new List<int>()).Add(i);
            }
            _blocksFor = Areas.Count;
            _tops.Clear(); _flat.Clear(); _rims.Clear();
        }
    }

    /// <summary>Top (uu) of area `index` in a column it covers (NaN where it does not): stacked on the ground and on earlier
    /// areas there.</summary>
    public double TopUu(int index, int vx, int vy)
    {
        var (idx, top) = ColumnTops(vx, vy);
        int k = Array.IndexOf(idx, index);
        return k >= 0 ? top[k] : double.NaN;
    }

    /// <summary>The highest surface in a column: the ground or the top of the dirt there (uu).</summary>
    public double SurfaceUu(int vx, int vy)
    {
        double s = GroundUu(vx, vy);
        foreach (double t in ColumnTops(vx, vy).Top) s = Math.Max(s, t);
        return s;
    }

    /// <summary>The ground water stands on in a 15 cm water cell (uu): the areas' surface, or the top of brush and blob dirt
    /// there (UX round 5: a painted ring held no water in the editor, though the export writes it as ground).</summary>
    public double WaterGroundUu(int cx, int cy)
    {
        const int half = GameUnits.HalfVoxels * 2, side = half * 2;
        int x = cx + half, y = cy + half;
        if ((uint)x >= side || (uint)y >= side) return WaterGroundNow(cx, cy);
        var grid = WaterGrid(); double z = grid[y * side + x];
        return double.IsNaN(z) ? grid[y * side + x] = WaterGroundNow(cx, cy) : z;
    }
    /// <summary>WaterGroundUu per water cell of the build area, NaN where nobody asked yet. A copy of the dirt shares it: the pool
    /// search worked every height out again for each aim. A change to the dirt starts a new one, so a search on a copy keeps its own.</summary>
    double[] _waterZ;
    (int, int, Landscape) _waterZFor;
    double[] WaterGrid()
    {
        var key = (Areas.Count, Spheres.Count, Landscape);
        if (_waterZ is { } had && _waterZFor == key) return had;
        var grid = new double[GameUnits.HalfVoxels * GameUnits.HalfVoxels * 16]; Array.Fill(grid, double.NaN);
        _waterZFor = key;
        return _waterZ = grid;
    }
    double WaterGroundNow(int cx, int cy)
    {
        int vx = cx >> 1, vy = cy >> 1;
        EnsureBlocks();
        double s = _blocks[BlockOf(vy) * Blocks + BlockOf(vx)] == null ? GroundUu(vx, vy) : SurfaceUu(vx, vy);
        if (Spheres.Count == 0) return s;
        return (_brushTops ??= BrushTops()).TryGetValue((cx, cy), out double b) ? Math.Max(s, b) : s;
    }
    /// <summary>Per water cell: the highest brush or blob dirt over its middle (uu). Worked out when first asked for.</summary>
    Dictionary<(int, int), double> _brushTops;
    Dictionary<(int, int), double> BrushTops()
    {
        var res = new Dictionary<(int, int), double>();
        var pair = new List<Sphere>(2);
        foreach (var tube in StrokesOf(Spheres))
            for (int i = tube.Count == 1 ? 0 : 1; i < tube.Count; i++)
            {   // segment by segment: a long stroke's whole rectangle is mostly empty
                pair.Clear(); if (i > 0) pair.Add(tube[i - 1]); pair.Add(tube[i]);
                double x0 = pair.Min(q => q.X - q.R), x1 = pair.Max(q => q.X + q.R), y0 = pair.Min(q => q.Y - q.R), y1 = pair.Max(q => q.Y + q.R);
                for (int cy = (int)Math.Floor(y0 * 2); cy <= (int)Math.Floor(y1 * 2); cy++)
                for (int cx = (int)Math.Floor(x0 * 2); cx <= (int)Math.Floor(x1 * 2); cx++)
                {
                    double t = StrokeTop(pair, (cx + 0.5) / 2, (cy + 0.5) / 2);
                    if (double.IsNaN(t)) continue;
                    double z = GameUnits.VoxelToWorldZ(t);
                    if (!res.TryGetValue((cx, cy), out double had) || z > had) res[(cx, cy)] = z;
                }
            }
        return res;
    }

    /// <summary>The top of the dirt in a column (uu); NaN where no area covers it.</summary>
    double DirtTopUu(int vx, int vy)
    {
        var tops = ColumnTops(vx, vy).Top;
        if (tops.Length == 0) return double.NaN;
        double s = double.MinValue;
        foreach (double t in tops) s = Math.Max(s, t);
        return s;
    }

    /// <summary>Neighbouring dirt columns whose tops differ by at most this much (uu) meet in a slope instead of a step
    /// (drawn; the export's distance field joins them anyway). An imported hillside is many areas a few cm apart: drawn flat
    /// each, it was a staircase.</summary>
    public const double SmoothSeamUu = 30;

    /// <summary>Top a new area would get in this column (it stacks on everything already there).</summary>
    double NewTopUu(Area a, int vx, int vy) => a.Flat ? Math.Max(NewFlatTopUu(a), SurfaceUu(vx, vy)) : a.Solid ? Math.Max(OwnTopUu(a, vx, vy), SurfaceUu(vx, vy)) : Math.Min(SurfaceUu(vx, vy) + RaiseOf(a), GameUnits.MaxTopZ);

    /// <summary>The highest surface (ground and dirt) under a rectangle (uu).</summary>
    public double HighestSurfaceUu(Area a)
    {
        double hi = double.MinValue;
        for (int x = a.X0; x <= a.X1; x++) for (int y = a.Y0; y <= a.Y1; y++) hi = Math.Max(hi, a.Solid ? GroundUu(x, y) : SurfaceUu(x, y));
        return hi;
    }
    (Area A, double Top) _newFlat;
    /// <summary>A new flat area's level (the sweep preview; kept for the same rectangle).</summary>
    double NewFlatTopUu(Area a)
    {
        if (_newFlat.A != a) _newFlat = (a, Math.Min(HighestSurfaceUu(a) + RaiseOf(a), GameUnits.MaxTopZ));
        return _newFlat.Top;
    }

    // ---------------------------------------------------------------- changes and history
    /// <summary>Raised after every change to the areas or spheres (for saving).</summary>
    public event Action Changed;
    /// <summary>Called before every change: the editor keeps one undo history for dirt, water and objects.</summary>
    public Action BeforeChange;

    /// <summary>Replace all dirt (undo/redo from the editor's history).</summary>
    public void SetState(IEnumerable<Area> areas, IEnumerable<Sphere> spheres) => Restore((areas.ToArray(), spheres.ToArray()));

    void Remember() => BeforeChange?.Invoke();

    void Restore((Area[] areas, Sphere[] spheres) s)
    {
        Areas.Clear(); Areas.AddRange(s.areas);
        Spheres.Clear(); Spheres.AddRange(s.spheres);
        Rebuild();
        Changed?.Invoke();
    }

    public void Add(Area a) { Remember(); Areas.Add(a); Rebuild(); Changed?.Invoke(); }
    /// <summary>Several areas as one step (a fill between walls).</summary>
    public void AddAreas(IReadOnlyList<Area> areas) { if (areas.Count == 0) return; Remember(); Areas.AddRange(areas); Rebuild(); Changed?.Invoke(); }
    /// <summary>Remove an area, and the rest of its fill with it.</summary>
    public void RemoveArea(int i) { Remember(); var g = GroupOf(Areas[i]); Areas.RemoveAll(g.Contains); Rebuild(); Changed?.Invoke(); }
    public void RemoveSphere(int i)
    {
        Remember();
        int stroke = Spheres[i].Stroke;
        if (stroke > 0) Spheres.RemoveAll(s => s.Stroke == stroke); else Spheres.RemoveAt(i);
        Rebuild(); Changed?.Invoke();
    }
    /// <summary>A whole brush stroke at once: one undo step.</summary>
    public void AddStroke(IReadOnlyList<Sphere> spheres) { if (spheres.Count == 0) return; Remember(); Spheres.AddRange(spheres); Rebuild(); Changed?.Invoke(); }
    public int NextStrokeId() => Spheres.Count == 0 ? 1 : Spheres.Max(s => s.Stroke) + 1;
    public void AddSphere(Sphere sp) { Remember(); Spheres.Add(sp); Rebuild(); Changed?.Invoke(); }
    /// <summary>Would this sphere add (almost) nothing? True when an existing sphere at least as big has its centre within
    /// `within` radii of this one's (0.5: mostly inside; a brush stroke uses less, so its close stamps still count).</summary>
    public bool SphereCovered(Sphere sp, double within = 0.5) => Spheres.Exists(o => o.R >= sp.R * 0.9 &&
        Math.Sqrt((o.X - sp.X) * (o.X - sp.X) + (o.Y - sp.Y) * (o.Y - sp.Y) + (o.Z - sp.Z) * (o.Z - sp.Z)) + sp.R * (1 - within) <= o.R);
    public void Clear() { if (Areas.Count == 0 && Spheres.Count == 0) return; Remember(); Areas.Clear(); Spheres.Clear(); Rebuild(); Changed?.Invoke(); }
}
