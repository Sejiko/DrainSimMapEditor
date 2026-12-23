using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>One section of a mesh: the triangles drawn with material slot Slot.</summary>
public sealed record MeshSection(int Slot, int FirstIndex, int Triangles);

/// <summary>
/// The geometry of a cooked StaticMesh, read from its package (Unreal 5.6 layout): the first LOD's (or, for Nanite meshes,
/// the fallback mesh's) positions in Unreal local space (cm, X forward, Y right, Z up), normals, triangle indices, the
/// sections and the material slots (package paths). Unknown layouts give null: the caller shows a box.
/// </summary>
public sealed class PakMesh
{
    public Vector3[] Positions;   // Unreal cm
    public Vector3[] Normals;     // Unreal axes
    public int[] Indices;
    public List<MeshSection> Sections = new();
    public List<string> Slots = new();   // material package path + "." + object name, per slot
    public Aabb Bounds;           // Unreal cm

    static ReadOnlySpan<byte> Stride12 => new byte[] { 12, 0, 0, 0 };

    /// <summary>The position buffer: [stride 12][count][element size 12][count] then count x 3 floats.</summary>
    static IEnumerable<(int At, int Count)> PositionBuffers(byte[] d, int from, int to)
    {
        to = Math.Min(to, d.Length - 16);
        for (int o = Math.Max(0, from); o < to; o++)
        {
            int next = d.AsSpan(o, to - o + 3).IndexOf(Stride12);
            if (next < 0) yield break;
            o += next;
            int n = BitConverter.ToInt32(d, o + 4);
            if (n < 3 || n > 20_000_000 || BitConverter.ToInt32(d, o + 8) != 12 || BitConverter.ToInt32(d, o + 12) != n) continue;
            if ((long)o + 16 + (long)n * 12 > d.Length) continue;
            yield return (o, n);
            o += 16 + n * 12 - 1;
        }
    }

    public static PakMesh Read(UPackage pkg, byte[] uexp, byte[] ubulk)
    {
        var sm = pkg.Exports.FirstOrDefault(e => e.Class == "StaticMesh");
        if (sm == null || uexp == null) return null;
        int start = (int)Math.Max(0, sm.SerialOffset - pkg.HeaderSize), end = (int)Math.Min(uexp.Length, start + sm.SerialSize);
        var mesh = new PakMesh();
        mesh.ReadSlots(pkg, uexp, start, end);

        // the largest position buffer in the mesh's own data (LOD0, or the Nanite fallback); streamed LODs sit in the .ubulk
        byte[] src = uexp;
        var found = PositionBuffers(uexp, start, end).ToList();
        if (found.Count == 0 && ubulk != null) { src = ubulk; found = PositionBuffers(ubulk, 0, ubulk.Length).ToList(); }
        if (found.Count == 0) return null;
        var (at, n) = found.OrderByDescending(f => f.Count).First();
        try
        {
            if (!mesh.ReadBuffers(src, at, n)) return null;
            // sections live with the LOD in the export data, before the buffers
            int nIndex = mesh.Indices.Length;
            var secs = FindSections(src, at, n, nIndex) ?? (src != uexp ? FindSections(uexp, end, n, nIndex, start) : null);
            mesh.Sections = secs ?? new List<MeshSection> { new(0, 0, nIndex / 3) };
        }
        catch (Exception) { return null; }
        return mesh;
    }

    bool ReadBuffers(byte[] d, int at, int n)
    {
        Positions = new Vector3[n];
        int p = at + 16;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); var max = -min;
        for (int i = 0; i < n; i++, p += 12)
        {
            var v = new Vector3(BitConverter.ToSingle(d, p), BitConverter.ToSingle(d, p + 4), BitConverter.ToSingle(d, p + 8));
            if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z) || v.Abs().X > 1e7f) return false;
            Positions[i] = v; min = min.Min(v); max = max.Max(v);
        }
        Bounds = new Aabb(min, max - min);
        // static mesh vertex buffer: strip flags (2), tex coords, vertices, full precision UVs, high precision tangents
        p += 2;
        int nv = BitConverter.ToInt32(d, p + 4); bool highTangents = BitConverter.ToInt32(d, p + 12) != 0; p += 16;
        if (nv != n) return false;
        int es = BitConverter.ToInt32(d, p), cnt = BitConverter.ToInt32(d, p + 4); p += 8;
        if (cnt != n || es is not (8 or 16)) return false;
        Normals = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            int t = p + i * es + es / 2;   // TangentZ (the normal) after TangentX
            Normals[i] = highTangents
                ? new Vector3(BitConverter.ToInt16(d, t), BitConverter.ToInt16(d, t + 2), BitConverter.ToInt16(d, t + 4)).Normalized()
                : new Vector3((sbyte)d[t], (sbyte)d[t + 1], (sbyte)d[t + 2]).Normalized();
        }
        _ = highTangents;
        p += es * cnt;
        int uvEs = BitConverter.ToInt32(d, p), uvCnt = BitConverter.ToInt32(d, p + 4); p += 8 + uvEs * uvCnt;
        // colour vertex buffer: strip flags (2), stride, vertex count, then the colours when there are any
        p += 2;
        int colours = BitConverter.ToInt32(d, p + 4); p += 8;
        if (colours > 0) { int ce = BitConverter.ToInt32(d, p), cc = BitConverter.ToInt32(d, p + 4); p += 8 + ce * cc; }
        // index buffer: 32 bit flag, then the bytes
        int is32 = BitConverter.ToInt32(d, p); p += 4;
        if (is32 is not (0 or 1)) return false;
        int ies = BitConverter.ToInt32(d, p), bytes = BitConverter.ToInt32(d, p + 4); p += 8;
        if (ies != 1 || bytes <= 0 || p + bytes > d.Length) return false;
        int count = is32 == 1 ? bytes / 4 : bytes / 2;
        Indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            int v = is32 == 1 ? BitConverter.ToInt32(d, p + 4 * i) : BitConverter.ToUInt16(d, p + 2 * i);
            if (v < 0 || v >= n) return false;
            Indices[i] = v;
        }
        return count >= 3;
    }

    /// <summary>The LOD's section list: [count] then per section MaterialIndex, FirstIndex, NumTriangles, MinVertex, MaxVertex
    /// and flags (36 to 48 bytes each); found as the run whose triangles add up to the index count.</summary>
    static List<MeshSection> FindSections(byte[] d, int before, int nVert, int nIndex, int lowest = 0)
    {
        for (int s = before - 8; s >= Math.Max(lowest, before - 400_000); s--)
        {
            int c = BitConverter.ToInt32(d, s);
            if (c < 1 || c > 256) continue;
            foreach (int stride in new[] { 36, 40, 44, 48, 32 })
            {
                int o = s + 4, first = 0; var list = new List<MeshSection>();
                bool ok = true;
                for (int k = 0; k < c; k++)
                {
                    if (o + 20 > d.Length) { ok = false; break; }
                    int mat = BitConverter.ToInt32(d, o); uint fi = BitConverter.ToUInt32(d, o + 4), nt = BitConverter.ToUInt32(d, o + 8),
                        mn = BitConverter.ToUInt32(d, o + 12), mx = BitConverter.ToUInt32(d, o + 16);
                    if (fi != first || mat < 0 || mat > 255 || nt == 0 || mx >= nVert || mn > mx) { ok = false; break; }
                    list.Add(new MeshSection(mat, (int)fi, (int)nt));
                    first += (int)nt * 3; o += stride;
                }
                if (ok && first == nIndex) return list;
            }
        }
        return null;
    }

    static readonly HashSet<string> MaterialClasses = new() { "Material", "MaterialInstanceConstant", "MaterialInstanceDynamic", "MaterialInstance" };

    /// <summary>StaticMaterials: object references to material imports at an even stride near the start of the mesh's data.</summary>
    void ReadSlots(UPackage pkg, byte[] d, int start, int end)
    {
        bool IsMat(int v) => pkg.Import(v) is { } im && MaterialClasses.Contains(im.Class);
        var hits = new List<int>();
        int scan = Math.Min(end, start + 65536) - 4;
        for (int o = start; o < scan && hits.Count < 2; o++)
            if (BitConverter.ToInt32(d, o) is < 0 and var v && IsMat(v)) { hits.Add(o); o += 3; }
        if (hits.Count == 0) return;
        int stride = hits.Count > 1 ? hits[1] - hits[0] : 0;
        for (int o = hits[0]; o + 4 <= end; o += stride)
        {
            int v = BitConverter.ToInt32(d, o);
            if (!IsMat(v)) break;
            var im = pkg.Import(v);
            Slots.Add(im.PackagePath + "." + im.Name);
            if (stride == 0) break;
        }
    }

    /// <summary>One surface ready for Godot (metres, x z y).</summary>
    public sealed record Surface(Vector3[] Vertices, Vector3[] Normals, int[] Indices, int Slot);

    /// <summary>The surfaces for Godot: Unreal cm to Godot m (x, z, y), one per section, each with only the vertices it uses
    /// (every surface used to carry all of the mesh's vertices). Pure arithmetic: runs on any thread.</summary>
    public List<Surface> Surfaces()
    {
        var list = new List<Surface>(Sections.Count);
        var map = new int[Positions.Length];   // vertex -> its number in this surface + 1
        foreach (var s in Sections)
        {
            Array.Clear(map);
            var used = new List<int>(Math.Min(Positions.Length, s.Triangles * 3));
            var idx = new int[s.Triangles * 3];
            int Own(int v) { if (map[v] == 0) { used.Add(v); map[v] = used.Count; } return map[v] - 1; }
            for (int t = 0; t < s.Triangles; t++)
            {   // the axis swap mirrors the mesh: turn each triangle round so its front stays outside
                int b = s.FirstIndex + 3 * t;
                idx[3 * t] = Own(Indices[b]); idx[3 * t + 1] = Own(Indices[b + 2]); idx[3 * t + 2] = Own(Indices[b + 1]);
            }
            var verts = new Vector3[used.Count];
            var norms = Normals == null ? null : new Vector3[used.Count];
            for (int i = 0; i < verts.Length; i++)
            {
                var p = Positions[used[i]]; verts[i] = new Vector3(p.X, p.Z, p.Y) / 100;
                if (norms != null) { var n = Normals[used[i]]; norms[i] = new Vector3(n.X, n.Z, n.Y); }
            }
            list.Add(new Surface(verts, norms, idx, s.Slot));
        }
        return list;
    }

    /// <summary>A Godot mesh from prepared surfaces, coloured by `colorOf(slot)` (main thread).</summary>
    public static ArrayMesh ToGodot(List<Surface> surfaces, Func<int, Color> colorOf)
    {
        var am = new ArrayMesh();
        foreach (var s in surfaces)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = s.Vertices;
            if (s.Normals != null) arrays[(int)Mesh.ArrayType.Normal] = s.Normals;
            arrays[(int)Mesh.ArrayType.Index] = s.Indices;
            am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            am.SurfaceSetMaterial(am.GetSurfaceCount() - 1, new StandardMaterial3D { AlbedoColor = colorOf(s.Slot), Roughness = 0.85f });
        }
        return am;
    }
}
