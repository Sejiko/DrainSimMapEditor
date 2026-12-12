using System;
using System.Collections.Generic;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Standing water: rectangles (voxel columns, like dirt areas) filled up to a water surface. Every column in the rectangle
/// whose surface (ground or dirt) lies below the water surface is wet; depth = surface level - ground. Exported into the
/// EXR files in the format confirmed in game (Height = ground + depth + 9, Velocity.B = depth).
/// </summary>
public partial class WaterLayer : Node3D
{
    /// <summary>Rectangle in voxel columns (inclusive) and the water surface in uu.</summary>
    public record struct Body(int X0, int Y0, int X1, int Y1, double Level);

    public readonly List<Body> Bodies = new();
    public DirtAreas Dirt;
    readonly List<Node3D> _meshes = new();
    MeshInstance3D _preview;
    StandardMaterial3D _mat, _previewMat;

    public override void _Ready()
    {
        _mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.20f, 0.45f, 0.75f, 0.6f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.1f, Metallic = 0.1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _previewMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.35f, 0.7f, 1f, 0.45f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _preview = new MeshInstance3D { Name = "WaterPreview", MaterialOverride = _previewMat, Visible = false, Layers = DirtAreas.EditorOnlyLayer };
        AddChild(_preview);
    }

    /// <summary>Played limit: one walled basin of 52.2 x 52.2 m with 50 m of standing
    /// water (about 136,000 m³) was the most that started without spikes; above that the water glitches.</summary>
    public const double VolumeLimitM3 = 136000;

    /// <summary>All standing water in the level (m³): per 30 cm column the highest body over its ground, counted once.</summary>
    public double VolumeM3()
    {
        var grid = LevelGrid();
        int min = DirtAreas.MinVoxel, w = GridWidth;
        double cell = GameUnits.Voxel / 100 * GameUnits.Voxel / 100, sum = 0;
        for (int i = 0; i < grid.Length; i++)
            if (!double.IsNaN(grid[i])) sum += (grid[i] - Dirt.SurfaceUu(min + i % w, min + i / w)) / 100 * cell;
        return sum;
    }

    static int GridWidth => DirtAreas.MaxVoxel - DirtAreas.MinVoxel + 1;

    /// <summary>LevelAt for every column of the build area at once (row-major from MinVoxel; NaN where dry).</summary>
    public double[] LevelGrid()
    {
        int min = DirtAreas.MinVoxel, w = GridWidth;
        var grid = new double[w * w];
        Array.Fill(grid, double.NaN);
        foreach (var b in Bodies)
            for (int y = Math.Max(b.Y0, min); y <= Math.Min(b.Y1, DirtAreas.MaxVoxel); y++)
            for (int x = Math.Max(b.X0, min); x <= Math.Min(b.X1, DirtAreas.MaxVoxel); x++)
            {
                int i = (y - min) * w + x - min;
                if (b.Level > Dirt.SurfaceUu(x, y) && !(grid[i] >= b.Level)) grid[i] = b.Level;
            }
        return grid;
    }

    /// <summary>A column's level from a LevelGrid (NaN when dry or outside the build area).</summary>
    public static double LevelIn(double[] grid, int vx, int vy)
    {
        int min = DirtAreas.MinVoxel, w = GridWidth;
        if (vx < min || vy < min || vx > DirtAreas.MaxVoxel || vy > DirtAreas.MaxVoxel) return double.NaN;
        return grid[(vy - min) * w + vx - min];
    }

    /// <summary>Water depth (uu) in a voxel column: the deepest of the bodies covering it; 0 when dry.</summary>
    public double DepthAt(int vx, int vy)
    {
        double depth = 0;
        foreach (var b in Bodies)
            if (vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1)
                depth = Math.Max(depth, b.Level - Dirt.SurfaceUu(vx, vy));
        return depth;
    }

    /// <summary>The water surface (uu) over a voxel column: the highest body covering it that is wet there; NaN when dry.</summary>
    public double LevelAt(int vx, int vy)
    {
        double level = double.NaN;
        foreach (var b in Bodies)
            if (vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1 && b.Level > Dirt.SurfaceUu(vx, vy) && !(level >= b.Level))
                level = b.Level;
        return level;
    }

    /// <summary>A body over the rectangle a-b: `depth` over its lowest ground, or up to `top` (uu) when that is higher
    /// (the swept box's top corner: on a slope the water reaches the point the player aims at).</summary>
    public Body MakeBody(Vector2I a, Vector2I b, double depth, double top = double.MinValue)
    {
        var r = DirtAreas.MakeArea(a, b);
        var body = new Body(r.X0, r.Y0, r.X1, r.Y1, 0);
        return body with { Level = Math.Max(LowestGround(body) + depth, top) };
    }

    /// <summary>The lowest ground (uu) in a body's rectangle (sampled on big ones).</summary>
    public double LowestGround(Body r)
    {
        double low = double.MaxValue;
        int step = Math.Max(1, Math.Max(r.X1 - r.X0, r.Y1 - r.Y0) / 64);
        for (int x = r.X0; ; x = Math.Min(x + step, r.X1))
        {
            for (int y = r.Y0; ; y = Math.Min(y + step, r.Y1))
            {
                low = Math.Min(low, Dirt.SurfaceUu(x, y));
                if (y == r.Y1) break;
            }
            if (x == r.X1) break;
        }
        return low;
    }

    readonly List<MeshInstance3D> _previews = new();

    /// <summary>Preview of several bodies (the water tool's fill preview); null hides it.</summary>
    public void ShowPreviewMany(List<Body> bodies)
    {
        foreach (var m in _previews) m.QueueFree();
        _previews.Clear();
        if (bodies == null) return;
        foreach (var b in bodies)
            if (BuildMesh(b, 0.05f) is ArrayMesh mesh)
            {
                var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = _previewMat, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(mi); _previews.Add(mi);
            }
    }

    Body? _previewShown;

    /// <summary>The swept box's water; rebuilt only when the box changes (it was rebuilt every frame while sweeping).</summary>
    public void ShowPreview(Body? b)
    {
        _preview.Visible = b.HasValue;
        if (b == _previewShown && b.HasValue) return;
        _previewShown = b;
        if (b.HasValue) _preview.Mesh = (Mesh)BuildMesh(b.Value, 0.05f) ?? new PlaneMesh { Size = Vector2.One * 0.01f };
    }

    /// <summary>Meshes by body, the other bodies and the ground under it: a dirt edit rebuilds only the water it touched.</summary>
    Dictionary<(Body, int, int), MeshInstance3D> _built = new();

    public void Rebuild()
    {
        foreach (var m in _meshes) m.QueueFree();
        _meshes.Clear();
        int all = 0;
        foreach (var b in Bodies) all = HashCode.Combine(all, b);
        var next = new Dictionary<(Body, int, int), MeshInstance3D>();
        foreach (var b in Bodies)
        {
            int step = Math.Max(1, Math.Max(b.X1 - b.X0, b.Y1 - b.Y0) / 100);
            var h = new HashCode();
            for (int x = b.X0 - 1; x <= b.X1 + 1; x += step)   // the ground the mesh reads (cells and their sides)
            for (int y = b.Y0 - 1; y <= b.Y1 + 1; y += step)
                h.Add(Dirt.SurfaceUu(x, y));
            var key = (b, all, h.ToHashCode());
            if (_built.Remove(key, out var kept) && !next.ContainsKey(key)) { next[key] = kept; continue; }
            if (BuildMesh(b, 0) is ArrayMesh mesh)
            {
                var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(mi);
                if (next.ContainsKey(key)) _meshes.Add(mi); else next[key] = mi;
            }
        }
        foreach (var mi in _built.Values) mi.QueueFree();
        _built = next;
    }

    /// <summary>A column is under water at this level: inside the given body or any placed body, and its ground lower.</summary>
    bool Wet(int vx, int vy, double level, Body? within)
    {
        if (Dirt.SurfaceUu(vx, vy) >= level) return false;
        if (within is Body w && vx >= w.X0 && vx <= w.X1 && vy >= w.Y0 && vy <= w.Y1) return true;
        foreach (var o in Bodies) if (vx >= o.X0 && vx <= o.X1 && vy >= o.Y0 && vy <= o.Y1 && Math.Abs(o.Level - level) < 1) return true;
        return false;
    }

    /// <summary>The bodies covering a voxel column.</summary>
    public System.Collections.Generic.List<Body> BodiesAt(int vx, int vy) => Bodies.FindAll(b => vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1 && b.Level > Dirt.SurfaceUu(vx, vy));

    /// <summary>The water surface over the wet cells of a body (cells of a few voxels), with sides where it ends.</summary>
    ArrayMesh BuildMesh(Body b, float lift, Body? preview = null)
    {
        preview ??= b;
        int step = Math.Max(1, Math.Max(b.X1 - b.X0, b.Y1 - b.Y0) / 100);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float y = (float)(b.Level / 100) + lift, v = (float)GameUnits.Voxel / 100;
        int quads = 0;
        for (int x = b.X0; x <= b.X1; x += step)
        for (int yy = b.Y0; yy <= b.Y1; yy += step)
        {
            if (Dirt.SurfaceUu(Math.Min(x + step / 2, b.X1), Math.Min(yy + step / 2, b.Y1)) >= b.Level) continue;
            float x0 = x * v, x1 = Math.Min(x + step, b.X1 + 1) * v, z0 = yy * v, z1 = Math.Min(yy + step, b.Y1 + 1) * v;
            st.SetNormal(Vector3.Up);
            st.AddVertex(new Vector3(x0, y, z0)); st.AddVertex(new Vector3(x1, y, z0)); st.AddVertex(new Vector3(x1, y, z1));
            st.AddVertex(new Vector3(x0, y, z0)); st.AddVertex(new Vector3(x1, y, z1)); st.AddVertex(new Vector3(x0, y, z1));
            quads++;
            // sides down to the ground where the water ends (it read as a floating sheet)
            float g = (float)(Dirt.SurfaceUu(Math.Min(x + step / 2, b.X1), Math.Min(yy + step / 2, b.Y1)) / 100);
            void Side(Vector3 a, Vector3 c, Vector3 n)
            {
                st.SetNormal(n);
                var a2 = a with { Y = g }; var c2 = c with { Y = g };
                st.AddVertex(a); st.AddVertex(c); st.AddVertex(c2);
                st.AddVertex(a); st.AddVertex(c2); st.AddVertex(a2);
            }
            if (!Wet(x - 1, yy, b.Level, preview)) Side(new Vector3(x0, y, z0), new Vector3(x0, y, z1), Vector3.Left);
            if (!Wet(Math.Min(x + step, b.X1 + 1), yy, b.Level, preview)) Side(new Vector3(x1, y, z0), new Vector3(x1, y, z1), Vector3.Right);
            if (!Wet(x, yy - 1, b.Level, preview)) Side(new Vector3(x0, y, z0), new Vector3(x1, y, z0), Vector3.Forward);
            if (!Wet(x, Math.Min(yy + step, b.Y1 + 1), b.Level, preview)) Side(new Vector3(x0, y, z1), new Vector3(x1, y, z1), Vector3.Back);
        }
        return quads == 0 ? null : st.Commit();
    }
}
