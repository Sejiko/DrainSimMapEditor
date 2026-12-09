using System;
using System.Collections.Generic;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Areas of diggable dirt marked on the map. Each area is a rectangle on the voxel grid (30 uu = 0.3 m);
/// its dirt follows the ground (landscape or default dirt surface) and rises `RaiseUu` above it, so it shows
/// and can be dug in the game. Also draws the default dirt slab and the bounds of the voxel world.
/// </summary>
public partial class DirtAreas : Node3D
{
    /// <summary>Rectangle in voxel coordinates, inclusive (x0 <= x1, y0 <= y1); x = Unreal +X, y = Unreal +Y.</summary>
    /// <summary>Raise: dirt top above the ground in uu (NaN = use RaiseUu).</summary>
    public record struct Area(int X0, int Y0, int X1, int Y1, double Raise = double.NaN);

    public readonly List<Area> Areas = new();
    /// <summary>How far the dirt top rises above the ground under it, in uu.</summary>
    public double RaiseUu = 50;
    /// <summary>Voxels kept free along the world edge (the edge of the voxel world).</summary>
    public const int EdgeMargin = 2;

    public Landscape Landscape;
    readonly List<MeshInstance3D> _meshes = new();
    MeshInstance3D _preview;
    StandardMaterial3D _dirtMat, _previewMat, _slabMat;

    public override void _Ready()
    {
        _dirtMat = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.33f, 0.22f), Roughness = 1, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _previewMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.85f, 0.55f, 0.25f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _slabMat = new StandardMaterial3D { AlbedoColor = new Color(0.40f, 0.30f, 0.21f), Roughness = 1 };
        _preview = new MeshInstance3D { Name = "Preview", MaterialOverride = _previewMat, Visible = false };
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
    }

    public static int MinVoxel => -GameUnits.HalfVoxels + EdgeMargin;
    public static int MaxVoxel => GameUnits.HalfVoxels - 1 - EdgeMargin;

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
        double ground = GameUnits.DefaultSurfaceZ;
        if (Landscape?.HeightAtUnreal(x, y) is double h) ground = Math.Max(ground, h);
        return ground;
    }

    /// <summary>Dirt top (uu) of a column inside an area.</summary>
    public double DirtTopUu(int vx, int vy, Area a) =>
        Math.Min(GroundUu(vx, vy) + (double.IsNaN(a.Raise) ? RaiseUu : a.Raise), GameUnits.MaxTopZ);

    public void Add(Area a) { Areas.Add(a); Rebuild(); }
    public void UndoLast() { if (Areas.Count > 0) { Areas.RemoveAt(Areas.Count - 1); Rebuild(); } }
    public void Clear() { Areas.Clear(); Rebuild(); }

    public void ShowPreview(Area? a)
    {
        _preview.Visible = a.HasValue;
        if (a.HasValue) _preview.Mesh = BuildMesh(a.Value, 0.15f);
    }

    /// <summary>Rebuild all area meshes (after a change or when the landscape changed).</summary>
    public void Rebuild()
    {
        foreach (var m in _meshes) m.QueueFree();
        _meshes.Clear();
        foreach (var a in Areas)
        {
            var m = new MeshInstance3D { Mesh = BuildMesh(a, 0), MaterialOverride = _dirtMat };
            AddChild(m); _meshes.Add(m);
        }
    }

    /// <summary>Top surface of an area sampled every few voxels, plus skirts down to the ground.</summary>
    ArrayMesh BuildMesh(Area a, float lift)
    {
        int step = Math.Max(1, Math.Max(a.X1 - a.X0, a.Y1 - a.Y0) / 120);
        var xs = Samples(a.X0, a.X1 + 1, step); var ys = Samples(a.Y0, a.Y1 + 1, step);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(int vx, int vy, bool top)
        {
            int cx = Math.Clamp(vx, a.X0, a.X1), cy = Math.Clamp(vy, a.Y0, a.Y1);
            double z = top ? DirtTopUu(cx, cy, a) : GroundUu(cx, cy) - 30;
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
