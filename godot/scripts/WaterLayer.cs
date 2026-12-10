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

    /// <summary>Water depth (uu) in a voxel column: the deepest of the bodies covering it; 0 when dry.</summary>
    public double DepthAt(int vx, int vy)
    {
        double depth = 0;
        foreach (var b in Bodies)
            if (vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1)
                depth = Math.Max(depth, b.Level - Dirt.SurfaceUu(vx, vy));
        return depth;
    }

    /// <summary>A body over a rectangle: its surface `depth` above the lowest ground in it.</summary>
    public Body MakeBody(Vector2I a, Vector2I b, double depth)
    {
        var r = DirtAreas.MakeArea(a, b);
        double low = double.MaxValue;
        int step = Math.Max(1, Math.Max(r.X1 - r.X0, r.Y1 - r.Y0) / 64);
        for (int x = r.X0; x <= r.X1; x += step)
        for (int y = r.Y0; y <= r.Y1; y += step)
            low = Math.Min(low, Dirt.SurfaceUu(x, y));
        return new Body(r.X0, r.Y0, r.X1, r.Y1, low + depth);
    }

    public void ShowPreview(Body? b)
    {
        _preview.Visible = b.HasValue;
        if (b.HasValue) _preview.Mesh = (Mesh)BuildMesh(b.Value, 0.05f) ?? new PlaneMesh { Size = Vector2.One * 0.01f };
    }

    public void Rebuild()
    {
        foreach (var m in _meshes) m.QueueFree();
        _meshes.Clear();
        foreach (var b in Bodies)
            if (BuildMesh(b, 0) is ArrayMesh mesh)
            {
                var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(mi); _meshes.Add(mi);
            }
    }

    /// <summary>The water surface over the wet cells of a body (cells of a few voxels).</summary>
    ArrayMesh BuildMesh(Body b, float lift)
    {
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
        }
        return quads == 0 ? null : st.Commit();
    }
}
