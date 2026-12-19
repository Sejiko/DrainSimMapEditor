using System.Linq;
using System;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// One of DrainSim's editor base worlds (BP_EditorStreamLevelLoader "Level" 1-7), drawn from the height grids in
/// res://data/landscapes (see landscapes.json for the format). Level 0 is the blank world: no landscape.
/// The look comes from our own shader (res://shaders/terrain.gdshader), not from game textures.
/// </summary>
public partial class Landscape : Node3D
{
    const string DataDir = "res://data/landscapes";

    MeshInstance3D _mesh;
    StaticBody3D _body;
    Node3D _trees;   // the base world's trees (3 and 7): simple stand-ins at the game's spots
    ShaderMaterial _material;

    public int Level { get; private set; } = -1;
    /// <summary>Unreal landscape Z scale (uu per 128 height steps); 100 is the value stored in the level.</summary>
    public double ZScale = 100.0;
    public Godot.Collections.Dictionary Meta { get; private set; }

    // height grid of the loaded level, Unreal units (for dirt areas and export)
    // one object, swapped whole: background water passes read it while a level loads
    sealed record HeightGrid(float[] Z, int W, int H, double Ox, double Oy, double Spacing);   // Z in uu
    HeightGrid _grid;

    /// <summary>The lowest landscape height in uu, null without a landscape.</summary>
    public double? LowestZ => _grid?.Z.Min();

    /// <summary>Landscape height in uu at Unreal (x, y), bilinear; null when there is no landscape there.</summary>
    public double? HeightAtUnreal(double x, double y)
    {
        if (_grid is not HeightGrid g) return null;
        double fx = (x - g.Ox) / g.Spacing, fy = (y - g.Oy) / g.Spacing;
        if (fx < 0 || fy < 0 || fx > g.W - 1 || fy > g.H - 1) return null;
        int x0 = Math.Min((int)fx, g.W - 2), y0 = Math.Min((int)fy, g.H - 2);
        double tx = fx - x0, ty = fy - y0;
        double a = g.Z[y0 * g.W + x0], b = g.Z[y0 * g.W + x0 + 1];
        double c = g.Z[(y0 + 1) * g.W + x0], d = g.Z[(y0 + 1) * g.W + x0 + 1];
        return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
    }

    public override void _Ready()
    {
        Meta = Json.ParseString(FileAccess.GetFileAsString($"{DataDir}/landscapes.json")).AsGodotDictionary();
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terrain.gdshader") };
        _mesh = new MeshInstance3D { Name = "Mesh", MaterialOverride = _material };
        AddChild(_mesh);
    }

    public void Load(int level)
    {
        Level = level;
        _body?.QueueFree(); _body = null;
        _trees?.QueueFree(); _trees = null;
        _grid = null;
        if (level <= 0) { _mesh.Mesh = null; return; }

        var levels = Meta["levels"].AsGodotDictionary();
        var info = levels[level.ToString()].AsGodotDictionary();
        var size = info["size"].AsGodotArray();
        int w = size[0].AsInt32(), h = size[1].AsInt32();
        double z0 = info["z0"].AsDouble();
        var origin = Meta["origin_xy"].AsGodotArray();
        double ox = origin[0].AsDouble(), oy = origin[1].AsDouble();
        double spacing = Meta["spacing"].AsDouble();

        _material.SetShaderParameter("height_low", (float)(info["z_min"].AsDouble() / WorldCoords.UnitsPerMetre));
        _material.SetShaderParameter("height_high", (float)(info["z_max"].AsDouble() / WorldCoords.UnitsPerMetre));

        byte[] raw = FileAccess.GetFileAsBytes($"{DataDir}/{info["file"].AsString()}");
        if (raw.Length != w * h * 2) throw new Exception($"level{level}: expected {w * h * 2} bytes, got {raw.Length}");

        // heights in Godot metres (mesh) and uu (queries)
        var heights = new float[w * h];
        var gridZ = new float[w * h];
        for (int i = 0; i < w * h; i++)
        {
            int v = raw[2 * i] | (raw[2 * i + 1] << 8);
            gridZ[i] = (float)(z0 + (v - 32768) * ZScale / 128.0);
            heights[i] = (float)(gridZ[i] / WorldCoords.UnitsPerMetre);
        }
        _grid = new HeightGrid(gridZ, w, h, ox, oy, spacing);

        float step = (float)(spacing / WorldCoords.UnitsPerMetre);
        var verts = new Vector3[w * h];
        var normals = new Vector3[w * h];
        var uvs = new Vector2[w * h];
        for (int row = 0; row < h; row++)          // row = Unreal +Y = Godot +Z
        for (int col = 0; col < w; col++)          // col = Unreal +X = Godot +X
        {
            int i = row * w + col;
            var p = WorldCoords.FromUnreal(ox + col * spacing, oy + row * spacing, 0);
            verts[i] = new Vector3(p.X, heights[i], p.Z);
            float hl = heights[row * w + Math.Max(col - 1, 0)], hr = heights[row * w + Math.Min(col + 1, w - 1)];
            float hd = heights[Math.Max(row - 1, 0) * w + col], hu = heights[Math.Min(row + 1, h - 1) * w + col];
            normals[i] = new Vector3(hl - hr, 2 * step, hd - hu).Normalized();
            uvs[i] = new Vector2(col, row) / (w - 1);
        }

        var indices = new int[(w - 1) * (h - 1) * 6];
        int k = 0;
        for (int row = 0; row < h - 1; row++)
        for (int col = 0; col < w - 1; col++)
        {
            int a = row * w + col, b = a + 1, c = a + w, d = c + 1;
            // clockwise seen from above (+Y): Godot's front-face winding
            indices[k++] = a; indices[k++] = b; indices[k++] = c;
            indices[k++] = b; indices[k++] = d; indices[k++] = c;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mesh.Mesh = mesh;

        // collision, so the camera and later placement tools can hit the ground
        var shape = new HeightMapShape3D { MapWidth = w, MapDepth = h, MapData = heights };
        _body = new StaticBody3D { Name = "Collision" };
        var cs = new CollisionShape3D { Shape = shape };
        // HeightMapShape3D is centred on its node with 1 m cells: scale to the grid spacing and move to the grid centre
        cs.Scale = new Vector3(step, 1, step);
        cs.Position = (verts[0] + new Vector3((w - 1) * step / 2, 0, (h - 1) * step / 2)) with { Y = 0 };   // parentheses: "with" binds tighter than "+"
        _body.AddChild(cs);
        AddChild(_body);
        _trees = LandscapeTrees.Build(level);
        if (_trees != null) AddChild(_trees);
    }
}
