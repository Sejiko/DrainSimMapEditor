using System;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Preview of the trees DrainSim draws on base worlds 3 and 7: they are painted into those levels at fixed spots
/// (InstancedFoliageActor, read into data/landscapes/trees.json). Simple models made here, not the game's meshes: a cedar
/// (trunk and three green cones) per spot, a tall thin pine for the far background cards. Editor only, no collision.</summary>
public static class LandscapeTrees
{
    const string DataFile = "res://data/landscapes/trees.json";
    const float CedarHeight = 11f, PineHeight = 18f;   // metres (a guess; the game's meshes are not read)

    public static Node3D Build(int level)
    {
        if (!FileAccess.FileExists(DataFile)) return null;
        var levels = Json.ParseString(FileAccess.GetFileAsString(DataFile)).AsGodotDictionary()["levels"].AsGodotDictionary();
        if (!levels.ContainsKey(level.ToString())) return null;
        var d = levels[level.ToString()].AsGodotDictionary();
        var types = d["foliage_types"].AsStringArray();
        var trees = d["trees"].AsGodotArray();
        var root = new Node3D { Name = "Trees" };
        var cedar = Cedar(); var pine = Pine();
        var seen = new System.Collections.Generic.HashSet<(int, int)>();   // the three cedar sizes share their spots: one tree there
        var cedars = new System.Collections.Generic.List<Transform3D>(); var pines = new System.Collections.Generic.List<Transform3D>();
        // which foliage type is the far background card: the three cedar sizes share their spots, the card's spots are its own
        // (the arrays' order does not follow the names in the imports)
        var spotsOf = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.HashSet<(int, int)>>();
        foreach (var tv in trees)
        {
            var t = tv.AsGodotArray();
            int k = t[5].AsInt32();
            if (!spotsOf.TryGetValue(k, out var hs)) spotsOf[k] = hs = new();
            hs.Add(((int)Math.Round(t[0].AsDouble()), (int)Math.Round(t[1].AsDouble())));
        }
        var lone = new System.Collections.Generic.HashSet<int>();
        foreach (var (k, hs) in spotsOf)
        {
            bool shared = false;
            foreach (var (k2, hs2) in spotsOf) if (k2 != k && hs.Overlaps(hs2)) shared = true;
            if (!shared && spotsOf.Count > 1) lone.Add(k);
        }
        foreach (var tv in trees)
        {
            var t = tv.AsGodotArray();
            double x = t[0].AsDouble(), y = t[1].AsDouble(), z = t[2].AsDouble();
            float yaw = (float)t[3].AsDouble(), sc = (float)t[4].AsDouble();
            int kind = t[5].AsInt32();
            bool distant = lone.Contains(kind);
            if (!distant && !seen.Add(((int)Math.Round(x), (int)Math.Round(y)))) continue;
            var basis = new Basis(Vector3.Up, Mathf.DegToRad(-yaw)).Scaled(Vector3.One * sc);
            (distant ? pines : cedars).Add(new Transform3D(basis, WorldCoords.FromUnreal(x, y, z)));
        }
        root.AddChild(Multi("Cedars", cedar, cedars));
        root.AddChild(Multi("Pines", pine, pines));
        return root;
    }

    static MultiMeshInstance3D Multi(string name, Mesh mesh, System.Collections.Generic.List<Transform3D> xf)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = xf.Count };
        for (int i = 0; i < xf.Count; i++) mm.SetInstanceTransform(i, xf[i]);
        return new MultiMeshInstance3D { Name = name, Multimesh = mm };
    }

    static Mesh Cedar()
    {
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        var bark = new Color(0.36f, 0.25f, 0.16f); var leaf = new Color(0.16f, 0.36f, 0.18f);
        Cone(st, 0, 3.2f, 0.35f, 0.25f, bark, 6);                       // trunk
        Cone(st, 1.6f, 4.6f, 3.0f, 0f, leaf, 10);                        // three layers of branches
        Cone(st, 4.0f, 4.0f, 2.3f, 0f, leaf * 1.1f, 10);
        Cone(st, 6.4f, CedarHeight - 6.4f, 1.5f, 0f, leaf * 1.2f, 10);
        return Commit(st);
    }

    static Mesh Pine()
    {
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        Cone(st, 0, 2.5f, 0.3f, 0.2f, new Color(0.33f, 0.23f, 0.15f), 5);
        Cone(st, 2.0f, PineHeight - 2.0f, 2.2f, 0f, new Color(0.13f, 0.30f, 0.17f), 8);
        return Commit(st);
    }

    /// <summary>A cone or frustum from y0 up by h, radius r0 at the bottom to r1 at the top, with a bottom cap.</summary>
    static void Cone(SurfaceTool st, float y0, float h, float r0, float r1, Color c, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
            var b0 = new Vector3(Mathf.Cos(a0) * r0, y0, Mathf.Sin(a0) * r0); var b1 = new Vector3(Mathf.Cos(a1) * r0, y0, Mathf.Sin(a1) * r0);
            var t0 = new Vector3(Mathf.Cos(a0) * r1, y0 + h, Mathf.Sin(a0) * r1); var t1 = new Vector3(Mathf.Cos(a1) * r1, y0 + h, Mathf.Sin(a1) * r1);
            var nrm = new Vector3(Mathf.Cos((a0 + a1) / 2) * h, r0 - r1, Mathf.Sin((a0 + a1) / 2) * h).Normalized();
            void V(Vector3 p, Vector3 nn) { st.SetColor(c); st.SetNormal(nn); st.AddVertex(p); }
            V(b0, nrm); V(t1, nrm); V(t0, nrm);
            if (r1 > 0) { V(b0, nrm); V(b1, nrm); V(t1, nrm); }
            else V(b1, nrm);   // (degenerate second triangle avoided: b0, b1, t1 covers the side with t0 == t1)
            var cb = new Vector3(0, y0, 0);
            V(cb, Vector3.Down); V(b0, Vector3.Down); V(b1, Vector3.Down);
        }
    }

    static Mesh Commit(SurfaceTool st)
    {
        var m = st.Commit();
        m.SurfaceSetMaterial(0, new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f, CullMode = BaseMaterial3D.CullModeEnum.Disabled });
        return m;
    }
}
