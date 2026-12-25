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
    /// <summary>Per column: the top of every area there (NaN where an area does not cover it), in placing order.</summary>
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
    public static MeshInstance3D BoundsFrame(Landscape land)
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
            double z = Math.Max(land?.HeightAtUnreal(x, y) ?? GameUnits.DefaultSurfaceZ, GameUnits.DefaultSurfaceZ);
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
        frame.AddChild(WalkFrame(land));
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
    public static MeshInstance3D WalkFrame(Landscape land)
    {
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        const float Long = 0.35f, Wide = 0.09f, High = 0.16f;   // half length, half width, height (m) of a dash
        double Z(double x, double y) => Math.Max(land?.HeightAtUnreal(x, y) ?? GameUnits.DefaultSurfaceZ, GameUnits.DefaultSurfaceZ) / 100;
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
        double ground = _superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ;
        if (Landscape?.HeightAtUnreal(x, y) is double h) ground = _superflat ? h : Math.Max(ground, h);
        return ground;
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

    // ---------------------------------------------------------------- distance field (export)
    /// <summary>
    /// Signed distance (voxels, negative inside) from a cell to the dirt of area `index`: a box whose top follows what lies
    /// under it (plus the raise), with rounded edges. Samples are at integer voxel coordinates; columns X0..X1 lie inside.
    /// </summary>
    public double AreaDistance(int index, int vx, int vy, int z)
    {
        var a = Areas[index];
        double dx = Math.Max(a.X0 - 0.5 - vx, vx - (a.X1 + 0.5));
        double dy = Math.Max(a.Y0 - 0.5 - vy, vy - (a.Y1 + 0.5));
        double ox = Math.Max(dx, 0), oy = Math.Max(dy, 0);
        double dh = Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(dx, dy), 0);   // horizontal distance to the rectangle
        int ix = Math.Clamp(vx, a.X0, a.X1), iy = Math.Clamp(vy, a.Y0, a.Y1);
        if (a.Map != null) { (dh, ix, iy) = RimOf(index, vx, vy); if (ix == int.MinValue) return 1000; }
        double dz = z - GameUnits.WorldZToVoxel(TopUu(index, ix, iy));               // vertical distance to the top
        if (UndersideUu(index, ix, iy) is var under && !double.IsNaN(under)) dz = Math.Max(dz, GameUnits.WorldZToVoxel(under) - z);   // a heap in the air
        double r = EdgeRound;
        double qx = dh + r, qz = dz + r;
        return Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qz, 0) * Math.Max(qz, 0)) + Math.Min(Math.Max(qx, qz), 0) - r;
    }

    readonly Dictionary<(int, int, int), (double, int, int)> _rims = new();
    /// <summary>A hill's distance (voxels, sideways, negative inside) in a column, and its column nearest to that one (int.MinValue:
    /// none within 6).</summary>
    (double Dist, int X, int Y) RimOf(int index, int vx, int vy)
    {
        if (_rims.TryGetValue((index, vx, vy), out var r)) return r;
        var a = Areas[index]; bool inside = a.Covers(vx, vy); const int Far = 6;
        double best = double.MaxValue; int bx = int.MinValue, by = 0;
        for (int dx = -Far; dx <= Far; dx++) for (int dy = -Far; dy <= Far; dy++)
        {
            if (a.Covers(vx + dx, vy + dy) == inside) continue;
            double ex = Math.Max(Math.Abs(dx) - 0.5, 0), ey = Math.Max(Math.Abs(dy) - 0.5, 0), d = Math.Sqrt(ex * ex + ey * ey);
            if (d < best) { best = d; bx = vx + dx; by = vy + dy; }
        }
        r = inside ? (best == double.MaxValue ? -Far : -best, vx, vy) : (best, bx, by);
        return _rims[(index, vx, vy)] = r;
    }

    /// <summary>Smooth union of two distance values (k voxels of blending): spheres flow into each other and into the ground
    /// instead of leaving dents between them (brush strokes looked chunky).</summary>
    public static double SmoothMin(double a, double b, double k)
    {
        double h = Math.Clamp(0.5 + 0.5 * (b - a) / k, 0, 1);
        return b + (a - b) * h - k * h * (1 - h);
    }

    /// <summary>Distance (voxels) from (vx, vy, z) to a brush stroke as one tube: capsules along its spline points (the
    /// stroke's spheres in order), radius interpolated. Exactly the smooth tube the editor draws; the old union of every
    /// ball with SmoothMin swelled the stroke where many balls overlap.</summary>
    public static double StrokeDistance(IReadOnlyList<Sphere> s, double vx, double vy, double z)
    {
        if (s.Count == 1) return Math.Sqrt((vx - s[0].X) * (vx - s[0].X) + (vy - s[0].Y) * (vy - s[0].Y) + (z - s[0].Z) * (z - s[0].Z)) - s[0].R;
        double best = double.MaxValue;
        for (int i = 1; i < s.Count; i++)
        {
            var a = s[i - 1]; var b = s[i];
            double ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z, px = vx - a.X, py = vy - a.Y, pz = z - a.Z;
            double l2 = ex * ex + ey * ey + ez * ez;
            double t = l2 < 1e-9 ? 0 : Math.Clamp((px * ex + py * ey + pz * ez) / l2, 0, 1);
            double dx = px - ex * t, dy = py - ey * t, dz = pz - ez * t;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) - (a.R + (b.R - a.R) * t);
            if (d < best) best = d;
        }
        return best;
    }

    /// <summary>A stroke reduced to the points its shape needs (Douglas-Peucker on the centres, 5 % of the radius): the
    /// tube between kept points is straight, so a straight stroke keeps 2 points and curves keep about one per bend.
    /// Strokes were stored as a point every quarter radius (413 "balls" for a few strokes).</summary>
    public static List<Sphere> SimplifyStroke(IReadOnlyList<Sphere> s, double tolerance = 0.05)
    {
        if (s.Count <= 2) return s.ToList();
        var keep = new bool[s.Count]; keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>(); stack.Push((0, s.Count - 1));
        while (stack.Count > 0)
        {
            var (i0, i1) = stack.Pop();
            var a = s[i0]; var b = s[i1];
            double ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z, l2 = ex * ex + ey * ey + ez * ez;
            int worst = -1; double wd = 0;
            for (int i = i0 + 1; i < i1; i++)
            {
                var p = s[i];
                double px = p.X - a.X, py = p.Y - a.Y, pz = p.Z - a.Z;
                double t = l2 < 1e-9 ? 0 : Math.Clamp((px * ex + py * ey + pz * ez) / l2, 0, 1);
                double dx = px - ex * t, dy = py - ey * t, dz = pz - ez * t;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) + Math.Abs(p.R - (a.R + (b.R - a.R) * t));
                if (d > wd) { wd = d; worst = i; }
            }
            if (worst >= 0 && wd > tolerance * Math.Max(a.R, b.R)) { keep[worst] = true; stack.Push((i0, worst)); stack.Push((worst, i1)); }
        }
        return s.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>Every stroke in `spheres` simplified (loose balls kept), stroke order kept.</summary>
    public static List<Sphere> SimplifyAll(IEnumerable<Sphere> spheres) => StrokesOf(spheres).SelectMany(t => t.Count > 1 && t[0].Stroke > 0 ? SimplifyStroke(t) : t).ToList();

    /// <summary>Top of a stroke tube (voxels) over the point (vx, vy), NaN where the tube does not reach: per segment the
    /// point nearest in plan view, plus the height of the round cross-section there.</summary>
    public static double StrokeTop(IReadOnlyList<Sphere> s, double vx, double vy)
    {
        double top = double.NaN;
        for (int i = 0; i < s.Count; i++)
        {
            var a = s[Math.Max(0, i - 1)]; var b = s[i];
            double ex = b.X - a.X, ey = b.Y - a.Y, px = vx - a.X, py = vy - a.Y;
            double l2 = ex * ex + ey * ey;
            double t = l2 < 1e-9 ? 1 : Math.Clamp((px * ex + py * ey) / l2, 0, 1);
            double dx = px - ex * t, dy = py - ey * t, r = a.R + (b.R - a.R) * t;
            double h2 = r * r - dx * dx - dy * dy;
            if (h2 <= 0) continue;
            double z = a.Z + (b.Z - a.Z) * t + Math.Sqrt(h2);
            if (double.IsNaN(top) || z > top) top = z;
        }
        return top;
    }

    /// <summary>Brush dirt as export primitives: each stroke (spheres sharing a stroke number, in order) one tube, each loose
    /// ball (blobs, rungs, ladders) itself.</summary>
    public static List<List<Sphere>> StrokesOf(IEnumerable<Sphere> spheres)
    {
        var res = new List<List<Sphere>>();
        var byStroke = new Dictionary<int, List<Sphere>>();
        foreach (var sp in spheres)
        {
            if (sp.Stroke == 0) { res.Add(new List<Sphere> { sp }); continue; }
            if (!byStroke.TryGetValue(sp.Stroke, out var l)) { byStroke[sp.Stroke] = l = new List<Sphere>(); res.Add(l); }
            l.Add(sp);
        }
        return res;
    }

    public static double SphereDistance(Sphere sp, int vx, int vy, int z)
    {
        double dx = vx - sp.X, dy = vy - sp.Y, dz = z - sp.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz) - sp.R;
    }

    // ---------------------------------------------------------------- drawing
    /// <summary>Outline of the area being dragged, on top of everything already there.</summary>
    Area? _previewShown;

    /// <summary>Outline of the area being dragged; rebuilt only when the area changes (not every frame).</summary>
    /// <summary>The preview's corners (metres, Godot; tests).</summary>
    public Vector3[] PreviewPoints => _preview.Mesh is ArrayMesh { } m ? m.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array() : Array.Empty<Vector3>();
    public void ShowPreview(Area? a)
    {
        _preview.Visible = a.HasValue;
        if (a == _previewShown && a.HasValue) return;
        _previewShown = a;
        if (!a.HasValue) return;
        // playtest 3: on other dirt it starts on that dirt, beside it on the ground
        bool onDirt = a.Value is { Flat: true, Solid: true } && HighestUnderUu(a.Value, Areas.Count).OnDirt;
        _preview.Mesh = BuildMesh(a.Value, (x, y) => NewTopUu(a.Value, x, y), onDirt ? 0.02f : 0.15f, bottomUu: onDirt ? SurfaceUu : null);
    }

    MeshInstance3D _spherePreview;
    /// <summary>See-through ball where a dirt sphere would go.</summary>
    public void ShowSpherePreview(Sphere? sp)
    {
        if (_spherePreview == null)
        {
            _spherePreview = new MeshInstance3D { Name = "SpherePreview", MaterialOverride = _brushPreviewMat, Layers = EditorOnlyLayer, Visible = false };
            AddChild(_spherePreview);
        }
        _spherePreview.Visible = sp.HasValue;
        if (!sp.HasValue) return;
        float rr = (float)(sp.Value.R * GameUnits.Voxel / 100);
        // one unit ball, scaled (a new mesh at every size made resizing stutter)
        _spherePreview.Mesh ??= new SphereMesh { Radius = 1, Height = 2 };
        _spherePreview.Scale = Vector3.One * rr;
        _spherePreview.Position = WorldCoords.FromUnreal(sp.Value.X * GameUnits.Voxel, sp.Value.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(sp.Value.Z));
    }

    MeshInstance3D _blobPreview, _blobRing;
    StandardMaterial3D _blobMat, _ringMat;
    /// <summary>Blob preview with depth: a lit, see-through ball that the ground hides where it is buried, and a bright ring
    /// where it meets the surface (drawn on top), so "on top" and "sunk in halfway" read at a glance. surfaceZ: voxel z.</summary>
    public void ShowBlobPreview(Sphere? sp, double surfaceZ = 0)
    {
        if (_blobPreview == null)
        {
            _blobMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.9f, 0.6f, 0.3f, 0.7f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.6f, RimEnabled = true, Rim = 0.6f,
            };
            _ringMat = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.9f, 0.3f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true };
            _blobPreview = new MeshInstance3D { Name = "BlobPreview", MaterialOverride = _blobMat, Layers = EditorOnlyLayer, Visible = false };
            _blobRing = new MeshInstance3D { Name = "BlobRing", MaterialOverride = _ringMat, Layers = EditorOnlyLayer, Visible = false };
            AddChild(_blobPreview); AddChild(_blobRing);
        }
        _blobPreview.Visible = sp.HasValue;
        _blobRing.Visible = false;
        if (!sp.HasValue) return;
        var s = sp.Value;
        float rr = (float)(s.R * GameUnits.Voxel / 100);
        _blobPreview.Mesh ??= new SphereMesh { Radius = 1, Height = 2 };
        _blobPreview.Scale = Vector3.One * rr;
        _blobPreview.Position = WorldCoords.FromUnreal(s.X * GameUnits.Voxel, s.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(s.Z));
        double d = s.Z - surfaceZ;   // centre over the surface (voxels)
        if (Math.Abs(d) >= s.R) return;
        float ringR = (float)(Math.Sqrt(s.R * s.R - d * d) * GameUnits.Voxel / 100);
        float w = Math.Max(0.025f, rr * 0.04f);
        if (_blobRing.Mesh is not TorusMesh tm || Math.Abs(tm.OuterRadius - (ringR + w)) > 0.001f)
            _blobRing.Mesh = new TorusMesh { InnerRadius = Math.Max(0.001f, ringR - w), OuterRadius = ringR + w, Rings = 48, RingSegments = 8 };
        _blobRing.Position = WorldCoords.FromUnreal(s.X * GameUnits.Voxel, s.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(surfaceZ) + 1);
        _blobRing.Visible = true;
    }

    /// <summary>Drop the kept meshes (the ground under them changed: a base world swap); the next Rebuild makes all anew.</summary>
    public void ClearCache()
    {
        foreach (var b in _built) if (b != null) foreach (var n in b.Nodes) n.QueueFree();
        _built.Clear();
    }

    /// <summary>Rebuild all meshes and colliders (after a change or when the landscape changed).</summary>
    /// <summary>Goes up on every rebuild of the dirt (every change ends in one): what is worked out from the dirt (a
    /// pool's floor and overflow, the aim) is worked out again.</summary>
    public int Version { get; private set; }

    public void Rebuild()
    {
        Version++;
        ClearTops();
        foreach (var m in _meshes) m.QueueFree();
        _meshes.Clear();
        RebuildAreas();
        foreach (var sp in Spheres) if (sp.Stroke == 0) AddSphereNode(sp);
        foreach (var g in Spheres.Where(s => s.Stroke > 0).GroupBy(s => s.Stroke))
        {   // a brush stroke: one smooth tube (with round ends) to look at, a capsule collider per segment to aim at and stand on
            var list = g.ToList();
            var m = new MeshInstance3D { Mesh = _tubes.TryGetValue(string.Join(";", list), out var tube) ? tube : BuildTube(list), MaterialOverride = _dirtMat };
            _tubesNext[string.Join(";", list)] = (ArrayMesh)m.Mesh;
            AddChild(m); _meshes.Add(m);
            for (int i = 0; i < list.Count; i++)
            {
                var a = SpherePos(list[Math.Max(0, i - 1)]); var b = SpherePos(list[i]);
                float rr = (float)(Math.Max(list[Math.Max(0, i - 1)].R, list[i].R) * GameUnits.Voxel / 100), len = a.DistanceTo(b);
                var body = new StaticBody3D { Position = (a + b) / 2 };
                Shape3D shape = len < 0.01f ? new SphereShape3D { Radius = rr } : new CapsuleShape3D { Radius = rr, Height = len + 2 * rr };
                var cs = new CollisionShape3D { Shape = shape };
                if (len >= 0.01f) cs.Basis = new Basis(new Quaternion(Vector3.Up, (b - a) / len));   // the capsule's axis along the segment
                body.AddChild(cs);
                AddChild(body); _meshes.Add(body);
            }
        }
        (_tubes, _tubesNext) = (_tubesNext, _tubes);
        _tubesNext.Clear();
    }
    /// <summary>The areas as last drawn, in order: the area, a hash of its tops, a hash of its look (tops and the seams to
    /// the dirt around it), and its mesh and collider.</summary>
    sealed record Built(Area A, int TopHash, int LookHash, Node3D[] Nodes);
    List<Built> _built = new();
    (double Raise, bool Flat) _builtFor;
    /// <summary>Area i's drawn mesh bounds (tests).</summary>
    public Aabb? AreaMeshBounds(int i) => i < _built.Count && _built[i]?.Nodes[0] is MeshInstance3D m && m.Mesh != null ? m.Mesh.GetAabb() : null;
    /// <summary>Areas drawn again by the last rebuild (tests).</summary>
    public int LastRebuiltAreas;

    /// <summary>Only the areas a change can reach are worked out again (PO: "nothing to compute" while editing; one more
    /// area on a map of 3000 redid all 3000, ~100 ms): the added and removed ones, then every area within a column of
    /// them, and on from each whose own top moved (dirt stacked on it, a flat top over it). The rest keep their mesh.</summary>
    void RebuildAreas()
    {
        if (_builtFor != (RaiseUu, Superflat)) { ClearCache(); _builtFor = (RaiseUu, Superflat); }
        int n = Areas.Count;
        var next = new Built[n];
        var old = new Dictionary<Area, Queue<Built>>();
        foreach (var b in _built) if (b != null) { if (!old.TryGetValue(b.A, out var q)) old[b.A] = q = new Queue<Built>(); q.Enqueue(b); }
        var dirty = new List<(int X0, int Y0, int X1, int Y1)>();
        for (int i = 0; i < n; i++)
            if (old.TryGetValue(Areas[i], out var q) && q.Count > 0) next[i] = q.Dequeue();
            else dirty.Add((Areas[i].X0, Areas[i].Y0, Areas[i].X1, Areas[i].Y1));
        foreach (var q in old.Values) foreach (var b in q) { dirty.Add((b.A.X0, b.A.Y0, b.A.X1, b.A.Y1)); foreach (var nd in b.Nodes) nd.QueueFree(); }
        int rebuilt = 0;
        for (int k = 0; k < dirty.Count; k++)
        {
            var d = dirty[k];
            for (int i = 0; i < n; i++)
            {
                var area = Areas[i];
                if (area.X1 < d.X0 - 1 || area.X0 > d.X1 + 1 || area.Y1 < d.Y0 - 1 || area.Y0 > d.Y1 + 1) continue;   // seams look one column out
                var (th, lh) = Hashes(i);
                var had = next[i];
                if (had == null || had.LookHash != lh)
                {
                    if (had != null) foreach (var nd in had.Nodes) nd.QueueFree();
                    int index = i;
                    var mesh = area.Map != null ? BuildHill(index) : BuildMesh(area, (x, y) => TopUu(index, x, y), 0, smooth: !area.Column);
                    var m = new MeshInstance3D { Mesh = mesh, MaterialOverride = area.Column ? _columnMat : _dirtMat };
                    var body = new StaticBody3D { Name = "DirtCollision" };
                    body.AddChild(new CollisionShape3D { Shape = mesh.CreateTrimeshShape() });
                    AddChild(m); AddChild(body);
                    next[i] = new Built(area, th, lh, new Node3D[] { m, body });
                    rebuilt++;
                }
                if (had != null && had.TopHash != th) dirty.Add((area.X0, area.Y0, area.X1, area.Y1));   // its top moved: on from it
            }
        }
        _built = next.ToList();
        LastRebuiltAreas = rebuilt;
    }

    (int Top, int Look) Hashes(int index)
    {
        var area = Areas[index];
        var top = new HashCode();
        for (int x = area.X0; x <= area.X1; x++) for (int y = area.Y0; y <= area.Y1; y++) top.Add(TopUu(index, x, y));
        int th = top.ToHashCode();
        var look = new HashCode(); look.Add(th);
        if (!area.Column)
        {   // its seams follow the dirt around it
            for (int x = area.X0 - 1; x <= area.X1 + 1; x++) { look.Add(DirtTopUu(x, area.Y0 - 1)); look.Add(DirtTopUu(x, area.Y1 + 1)); }
            for (int y = area.Y0; y <= area.Y1; y++) { look.Add(DirtTopUu(area.X0 - 1, y)); look.Add(DirtTopUu(area.X1 + 1, y)); }
        }
        return (th, look.ToHashCode());
    }
    Dictionary<string, ArrayMesh> _tubes = new(), _tubesNext = new();

    static Vector3 SpherePos(Sphere sp) => WorldCoords.FromUnreal(sp.X * GameUnits.Voxel, sp.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(sp.Z));

    /// <summary>A tube through sphere centres (Godot metres): rings of 20 around each centre, turned along the path
    /// (parallel transport, so it does not twist), closed with half balls at both ends.</summary>
    static ArrayMesh BuildTube(IReadOnlyList<Sphere> path)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int Seg = 20;
        var pts = path.Select(SpherePos).ToList();
        var rad = path.Select(s => (float)(s.R * GameUnits.Voxel / 100)).ToList();
        if (pts.Count == 1) { pts.Add(pts[0] + Vector3.Up * 0.001f); rad.Add(rad[0]); }
        var rings = new List<Vector3[]>();
        var normals = new List<Vector3[]>();
        Vector3 prevN = Vector3.Zero;
        for (int i = 0; i < pts.Count; i++)
        {
            var tdir = (pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]).Normalized();
            if (tdir.LengthSquared() < 1e-6f) tdir = Vector3.Up;
            var n = i == 0 ? (Mathf.Abs(tdir.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up).Cross(tdir).Normalized()
                           : (prevN - tdir * prevN.Dot(tdir)).Normalized();
            if (n.LengthSquared() < 1e-6f) n = tdir.Cross(Vector3.Right).Normalized();
            prevN = n;
            var b = tdir.Cross(n).Normalized();
            var ring = new Vector3[Seg]; var nr = new Vector3[Seg];
            for (int k = 0; k < Seg; k++)
            {
                float a = k * Mathf.Tau / Seg;
                var d = n * Mathf.Cos(a) + b * Mathf.Sin(a);
                ring[k] = pts[i] + d * rad[i]; nr[k] = d;
            }
            rings.Add(ring); normals.Add(nr);
        }
        void V(Vector3 p, Vector3 nn) { st.SetNormal(nn); st.AddVertex(p); }
        for (int i = 0; i + 1 < rings.Count; i++)
            for (int k = 0; k < Seg; k++)
            {
                int k2 = (k + 1) % Seg;
                V(rings[i][k], normals[i][k]); V(rings[i + 1][k], normals[i + 1][k]); V(rings[i + 1][k2], normals[i + 1][k2]);
                V(rings[i][k], normals[i][k]); V(rings[i + 1][k2], normals[i + 1][k2]); V(rings[i][k2], normals[i][k2]);
            }
        // round ends: a ball at each end
        foreach (var (c, r) in new[] { (pts[0], rad[0]), (pts[^1], rad[^1]) })
        {
            const int Lat = 10, Lon = 20;
            for (int la = 0; la < Lat; la++)
            for (int lo = 0; lo < Lon; lo++)
            {
                Vector3 P(int a, int o)
                {
                    float th = Mathf.Pi * a / Lat, ph = Mathf.Tau * o / Lon;
                    return new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                }
                var p00 = P(la, lo); var p01 = P(la, lo + 1); var p10 = P(la + 1, lo); var p11 = P(la + 1, lo + 1);
                V(c + p00 * r, p00); V(c + p10 * r, p10); V(c + p11 * r, p11);
                V(c + p00 * r, p00); V(c + p11 * r, p11); V(c + p01 * r, p01);
            }
        }
        return st.Commit();
    }

    MeshInstance3D _strokePreview;
    /// <summary>See-through tube along the path a brush stroke is recording (null hides it).</summary>
    public void ShowStrokePreview(IReadOnlyList<Sphere> path)
    {
        if (_strokePreview == null)
        {
            _strokePreview = new MeshInstance3D { Name = "StrokePreview", MaterialOverride = _brushPreviewMat, Layers = EditorOnlyLayer, Visible = false };
            AddChild(_strokePreview);
        }
        _strokePreview.Visible = path != null && path.Count > 0;
        if (_strokePreview.Visible) _strokePreview.Mesh = BuildTube(path);
    }

    void AddSphereNode(Sphere sp)
    {
        float rr = (float)(sp.R * GameUnits.Voxel / 100);
        var pos = WorldCoords.FromUnreal(sp.X * GameUnits.Voxel, sp.Y * GameUnits.Voxel, GameUnits.VoxelToWorldZ(sp.Z));
        var m = new MeshInstance3D { Mesh = new SphereMesh { Radius = rr, Height = 2 * rr }, MaterialOverride = _dirtMat, Position = pos };
        AddChild(m); _meshes.Add(m);
        var body = new StaticBody3D { Position = pos };
        body.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = rr } });
        AddChild(body); _meshes.Add(body);
    }

    /// <summary>Top surface of an area sampled every few voxels, plus skirts down to the ground.</summary>
    /// <summary>smooth: a top corner on a seam takes the mean of the dirt tops around it that lie within SmoothSeamUu (blocks
    /// and the placing preview keep straight edges).</summary>
    /// <summary>The edges of a piece of dirt as it is seen (uu, Unreal): around its top, and where its sides end below: on the
    /// ground, on earlier dirt under it, or on dirt beside it. `parts`: the numbers of its areas (a Fill has several).</summary>
    public List<(Vector3 A, Vector3 B)> OutlineOf(IReadOnlyList<int> parts)
    {
        var lines = new List<(Vector3, Vector3)>();
        EnsureBlocks();
        var ps = parts.Select(i => Areas[i]).ToList(); int first = parts.Min(); bool hill = ps.Count == 1 && ps[0].Map != null, floats = hill && ps[0].Map.Floats;
        int PartAt(int x, int y) { for (int k = ps.Count - 1; k >= 0; k--) if (ps[k].Covers(x, y)) return parts[k]; return -1; }
        double RimUu(int i, int x, int y) => UndersideUu(i, x, y) is var u && double.IsNaN(u) ? Own(i, x, y) : (Own(i, x, y) + u) / 2;
        // a piece's own top in one of its columns (not that of dirt drawn over it later)
        double Own(int i, int x, int y) => Areas[i].Flat ? FlatTopUu(i) : Areas[i].Solid ? OwnTopUu(Areas[i], x, y) : TopUu(i, x, y);
        double CornerTop(int i, int x, int y, int vx, int vy)
        {   // columns a few cm apart are drawn as a slope: their common corner
            double own = Own(i, x, y), sum = 0; int n = 0;
            for (int qx = vx - 1; qx <= vx; qx++) for (int qy = vy - 1; qy <= vy; qy++)
                if (PartAt(qx, qy) is int p and >= 0 && (floats ? RimUu(p, qx, qy) : Own(p, qx, qy)) is double t && (hill || Math.Abs(t - own) <= SmoothSeamUu)) { sum += t; n++; }
            return sum / n;
        }
        double CornerGround(int vx, int vy) => (GroundUu(vx - 1, vy - 1) + GroundUu(vx, vy - 1) + GroundUu(vx - 1, vy) + GroundUu(vx, vy)) / 4;
        double Foot(int x, int y, int ox, int oy, int vx, int vy)
        {   // the dirt under the piece's side or right beside it; bare: the ground at the corner itself
            double u = UnderUu(first, x, y), g = CornerGround(vx, vy); if (u > GroundUu(x, y) + 0.5) g = Math.Max(g, u);
            foreach (double t in ColumnTops(ox, oy).Top) g = Math.Max(g, t);
            return g;
        }
        // one straight side: the columns u0..u1 along it, all inside the piece with none of it beside them
        void Side(bool alongX, int line, int inside, int outside, int u0, int u1)
        {
            float C(int v) => v * (float)GameUnits.Voxel;
            Vector3 P(double u, double z) => alongX ? new Vector3((float)(u * GameUnits.Voxel), C(line), (float)z) : new Vector3(C(line), (float)(u * GameUnits.Voxel), (float)z);
            var top = new List<Vector3>(); var foot = new List<Vector3>();
            for (int u = u0; u <= u1; u++)
            {
                int x = alongX ? u : inside, y = alongX ? inside : u, i = PartAt(x, y), ox = alongX ? u : outside, oy = alongX ? outside : u;
                for (int e = 0; e < 2; e++)
                {
                    int vx = alongX ? u + e : line, vy = alongX ? line : u + e;
                    double t = CornerTop(i, x, y, vx, vy);
                    top.Add(P(u + e, t)); foot.Add(P(u + e, Math.Min(t, Foot(x, y, ox, oy, vx, vy))));
                }
            }
            if (!hill) foreach (int e in new[] { 0, top.Count - 1 })   // two sides share a corner: one line (the longer one)
            {
                int k = lines.FindIndex(l => l.Item1.X == l.Item2.X && l.Item1.Y == l.Item2.Y && l.Item1.X == top[e].X && l.Item1.Y == top[e].Y && Mathf.Abs(l.Item2.Z - top[e].Z) < 3);
                if (k < 0) lines.Add((foot[e], top[e])); else if (foot[e].Z < lines[k].Item1.Z) lines[k] = (foot[e], top[e]);
            }
            foreach (var l in floats ? new[] { top } : new[] { top, foot })   // (top and underside meet at the rim)
            {   // one line as far as it is straight (to 3 cm); steps stay steps
                int from = 0;
                while (from < l.Count - 1)
                {
                    int to = from + 1;
                    while (to + 1 < l.Count && Straight(l, from, to + 1, alongX)) to++;
                    lines.Add((l[from], l[to])); from = to;
                }
            }
        }
        static bool Straight(List<Vector3> l, int a, int b, bool alongX)
        {
            float U(Vector3 v) => alongX ? v.X : v.Y; float len = U(l[b]) - U(l[a]);
            if (len < 1) return true;   // straight up a step
            for (int i = a; i <= b; i++) if (Mathf.Abs(l[i].Z - Mathf.Lerp(l[a].Z, l[b].Z, (U(l[i]) - U(l[a])) / len)) > 3) return false;
            return true;
        }
        void Sides(bool alongX)
        {
            // every area's two long edges in this direction; where another part of the piece lies beside it there is no edge
            var done = new HashSet<(int, int, int)>();
            foreach (var a in ps)
                foreach (int s in new[] { -1, 1 })
                {
                    int inside = alongX ? s < 0 ? a.Y0 : a.Y1 : s < 0 ? a.X0 : a.X1, outside = inside + s, line = s < 0 ? inside : inside + 1;
                    int from = alongX ? a.X0 : a.Y0, to = alongX ? a.X1 : a.Y1;
                    bool Edge(int u) => (alongX ? PartAt(u, inside) >= 0 && PartAt(u, outside) < 0 : PartAt(inside, u) >= 0 && PartAt(outside, u) < 0);
                    for (int u = from; u <= to; u++)
                    {
                        if (!Edge(u)) continue;
                        int lo = u, hi = u; while (Edge(lo - 1)) lo--; while (Edge(hi + 1)) hi++;   // across to the next area of the piece in the same line
                        if (done.Add((line, s, lo))) Side(alongX, line, inside, outside, lo, hi);
                        u = hi;
                    }
                }
        }
        if (!hill) { Sides(true); Sides(false); }
        else
        {   // a hill: along every stretch of its rim, no upright line at each of its many corners
            var a = ps[0];
            foreach (bool alongX in new[] { true, false })
                for (int line = alongX ? a.Y0 : a.X0; line <= (alongX ? a.Y1 : a.X1); line++)
                    foreach (int s in new[] { -1, 1 })
                    {
                        bool Edge(int u) => alongX ? a.Covers(u, line) && !a.Covers(u, line + s) : a.Covers(line, u) && !a.Covers(line + s, u);
                        int end = alongX ? a.X1 : a.Y1;
                        for (int u = alongX ? a.X0 : a.Y0; u <= end; u++)
                        {
                            if (!Edge(u)) continue;
                            int hi = u; while (hi < end && Edge(hi + 1)) hi++;
                            Side(alongX, s < 0 ? line : line + 1, line, line + s, u, hi); u = hi;
                        }
                    }
        }
        return lines.Where(l => l.Item1.DistanceSquaredTo(l.Item2) > 1).ToList();
    }

    /// <summary>A hill as one smooth skin: neighbouring columns share their corners, and the light follows the slope over the whole
    /// piece. Its rim goes straight down to the ground.</summary>
    ArrayMesh BuildHill(int index)
    {
        var a = Areas[index]; int w = a.X1 - a.X0 + 1, h = a.Y1 - a.Y0 + 1; const float V = (float)(GameUnits.Voxel / 100);
        var top = new float[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) top[y * w + x] = a.Covers(a.X0 + x, a.Y0 + y) ? (float)(TopUu(index, a.X0 + x, a.Y0 + y) / 100) : float.NaN;
        var low = new float[w * h]; bool floats = a.Map.Floats;   // its underside; NaN: the ground
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) low[y * w + x] = floats ? (float)(UndersideUu(index, a.X0 + x, a.Y0 + y) / 100) : float.NaN;
        float Top(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? float.NaN : top[y * w + x];
        var at = new int[(w + 1) * (h + 1)]; Array.Fill(at, -1);
        var pos = new List<Vector3>(); var nor = new List<Vector3>(); var idx = new List<int>();
        float CornerZ(int x, int y)
        {
            float sum = 0; int n = 0; bool rim = false, air = floats; float mids = 0;
            for (int q = 0; q < 4; q++)
            {
                int cx = x - (q & 1), cy = y - (q >> 1); float t = Top(cx, cy);
                if (float.IsNaN(t)) { rim = true; continue; }
                float u = low[cy * w + cx]; if (float.IsNaN(u)) air = false; else mids += (t + u) / 2;
                sum += t; n++;
            }
            return n == 0 ? float.NaN : rim && air ? mids / n : sum / n;   // a heap in the air: top and underside meet at its rim
        }
        float LowZ(int x, int y)
        {
            float sum = 0; int n = 0; bool rim = false;
            for (int q = 0; q < 4; q++)
            {
                int cx = x - (q & 1), cy = y - (q >> 1); if (float.IsNaN(Top(cx, cy))) { rim = true; continue; }
                float u = low[cy * w + cx]; if (float.IsNaN(u)) return CornerZ(x, y); sum += u; n++;
            }
            return rim ? CornerZ(x, y) : sum / n;
        }
        int Corner(int x, int y)
        {
            ref int k = ref at[y * (w + 1) + x]; if (k >= 0) return k;
            float z = CornerZ(x, y);
            float D(int dx, int dy)
            {
                float p = CornerZ(x + dx, y + dy), m = CornerZ(x - dx, y - dy);
                return float.IsNaN(p) ? float.IsNaN(m) ? 0 : (z - m) / V : float.IsNaN(m) ? (p - z) / V : (p - m) / (2 * V);
            }
            pos.Add(new Vector3((a.X0 + x) * V, z, (a.Y0 + y) * V)); nor.Add(new Vector3(-D(1, 0), 1, -D(0, 1)).Normalized());
            return k = pos.Count - 1;
        }
        void Side(int ax, int ay, int bx, int by, int cx, int cy, Vector3 n)
        {
            float foot = (float)(GroundUu(a.X0 + cx, a.Y0 + cy) - 30) / 100; int k = pos.Count;
            var pa = new Vector3((a.X0 + ax) * V, CornerZ(ax, ay), (a.Y0 + ay) * V); var pb = new Vector3((a.X0 + bx) * V, CornerZ(bx, by), (a.Y0 + by) * V);
            foreach (var p in new[] { pa with { Y = foot }, pb with { Y = foot }, pb, pa }) { pos.Add(p); nor.Add(n); }
            idx.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
        }
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            if (float.IsNaN(Top(x, y))) continue;
            int p0 = Corner(x, y), p1 = Corner(x + 1, y), p2 = Corner(x + 1, y + 1), p3 = Corner(x, y + 1);
            // the diagonal that bends less
            if (Mathf.Abs(pos[p0].Y - pos[p2].Y) <= Mathf.Abs(pos[p1].Y - pos[p3].Y)) idx.AddRange(new[] { p0, p1, p2, p0, p2, p3 }); else idx.AddRange(new[] { p0, p1, p3, p1, p2, p3 });
            if (!float.IsNaN(low[y * w + x]))
            {   // the underside; no side at a rim, there it meets the top
                int k = pos.Count;
                foreach (var (cx, cy) in new[] { (x, y), (x, y + 1), (x + 1, y + 1), (x + 1, y) }) { pos.Add(new Vector3((a.X0 + cx) * V, LowZ(cx, cy), (a.Y0 + cy) * V)); nor.Add(Vector3.Down); }
                idx.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                continue;
            }
            if (float.IsNaN(Top(x, y - 1))) Side(x, y, x + 1, y, x, y, Vector3.Forward);
            if (float.IsNaN(Top(x, y + 1))) Side(x + 1, y + 1, x, y + 1, x, y, Vector3.Back);
            if (float.IsNaN(Top(x - 1, y))) Side(x, y + 1, x, y, x, y, Vector3.Left);
            if (float.IsNaN(Top(x + 1, y))) Side(x + 1, y, x + 1, y + 1, x, y, Vector3.Right);
        }
        var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray(); arrays[(int)Mesh.ArrayType.Normal] = nor.ToArray(); arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    ArrayMesh BuildMesh(Area a, Func<int, int, double> topUu, float lift, bool smooth = false, Func<int, int, double> bottomUu = null)
    {
        int step = Math.Max(1, Math.Max(a.X1 - a.X0, a.Y1 - a.Y0) / 120);
        var xs = Samples(a.X0, a.X1 + 1, step); var ys = Samples(a.Y0, a.Y1 + 1, step);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(int vx, int vy, bool top)
        {
            int cx = Math.Clamp(vx, a.X0, a.X1), cy = Math.Clamp(vy, a.Y0, a.Y1);
            double z = top ? topUu(cx, cy) : bottomUu?.Invoke(cx, cy) ?? GroundUu(cx, cy) - 30;
            bool seam = vx <= a.X0 || vx >= a.X1 || vy <= a.Y0 || vy >= a.Y1;   // inside, the area's own columns meet
            if (top && smooth && seam)
            {   // the corner between columns vx-1..vx, vy-1..vy
                double own = z, sum = 0; int n = 0;
                for (int qx = vx - 1; qx <= vx; qx++)
                for (int qy = vy - 1; qy <= vy; qy++)
                {
                    double t = qx >= a.X0 && qx <= a.X1 && qy >= a.Y0 && qy <= a.Y1 ? topUu(qx, qy) : DirtTopUu(qx, qy);
                    if (double.IsNaN(t) || Math.Abs(t - own) > SmoothSeamUu) continue;
                    sum += t; n++;
                }
                if (n > 0) z = sum / n;
            }
            return new Vector3(vx * (float)GameUnits.Voxel / 100, (float)(z / 100) + lift, vy * (float)GameUnits.Voxel / 100);
        }
        void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)   // p0..p3 clockwise seen from outside
        {
            st.AddVertex(p0); st.AddVertex(p1); st.AddVertex(p2);
            st.AddVertex(p0); st.AddVertex(p2); st.AddVertex(p3);
        }
        for (int i = 0; i < xs.Count - 1; i++)
        for (int j = 0; j < ys.Count - 1; j++)
            Quad(P(xs[i], ys[j], true), P(xs[i + 1], ys[j], true), P(xs[i + 1], ys[j + 1], true), P(xs[i], ys[j + 1], true));
        for (int i = 0; i < xs.Count - 1; i++)
        {
            Quad(P(xs[i], ys[0], false), P(xs[i + 1], ys[0], false), P(xs[i + 1], ys[0], true), P(xs[i], ys[0], true));
            int y = ys[^1];
            Quad(P(xs[i + 1], y, false), P(xs[i], y, false), P(xs[i], y, true), P(xs[i + 1], y, true));
        }
        for (int j = 0; j < ys.Count - 1; j++)
        {
            Quad(P(xs[0], ys[j + 1], false), P(xs[0], ys[j], false), P(xs[0], ys[j], true), P(xs[0], ys[j + 1], true));
            int x = xs[^1];
            Quad(P(x, ys[j], false), P(x, ys[j + 1], false), P(x, ys[j + 1], true), P(x, ys[j], true));
        }
        st.GenerateNormals();
        return st.Commit();
    }

    static List<int> Samples(int from, int to, int step)
    {
        var l = new List<int>();
        for (int v = from; v < to; v += step) l.Add(v);
        l.Add(to);
        return l;
    }
}
