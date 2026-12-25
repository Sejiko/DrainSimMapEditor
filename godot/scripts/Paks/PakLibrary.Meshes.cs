using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>The models' meshes, kept in a cache on the disk.</summary>
public static partial class PakLibrary
{
    static string CacheName(string asset) => asset.Trim('/').Replace('/', '_') + ".mesh";

    static void WriteCache(string file, PakMesh m, List<Color> colours)
    {
        using var w = new BinaryWriter(File.Create(file));
        w.Write(0x48534D44);   // "DMSH"
        w.Write(m.Positions.Length);
        w.Write(MemoryMarshal.AsBytes(m.Positions.AsSpan()));   // x, y, z floats
        bool normals = m.Normals != null;
        w.Write(normals);
        if (normals) w.Write(MemoryMarshal.AsBytes(m.Normals.AsSpan()));
        w.Write(m.Indices.Length);
        w.Write(MemoryMarshal.AsBytes(m.Indices.AsSpan()));
        w.Write(m.Sections.Count);
        foreach (var s in m.Sections) { w.Write(s.Slot); w.Write(s.FirstIndex); w.Write(s.Triangles); }
        w.Write(colours.Count);
        foreach (var c in colours) { w.Write(c.R); w.Write(c.G); w.Write(c.B); }
    }

    static (PakMesh Mesh, List<Color> Colours)? ReadCache(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var r = new BinaryReader(File.OpenRead(file));
            if (r.ReadInt32() != 0x48534D44) return null;
            var m = new PakMesh();
            int n = r.ReadInt32();
            m.Positions = Many<Vector3>(r, n);
            if (r.ReadBoolean()) m.Normals = Many<Vector3>(r, n);
            m.Indices = Many<int>(r, r.ReadInt32());
            int sc = r.ReadInt32();
            for (int i = 0; i < sc; i++) m.Sections.Add(new MeshSection(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
            var cols = new List<Color>();
            int cc = r.ReadInt32();
            for (int i = 0; i < cc; i++) cols.Add(new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            return (m, cols);
        }
        catch (Exception) { return null; }
    }

    static T[] Many<T>(BinaryReader r, int n) where T : unmanaged
    {
        var a = new T[n];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(a.AsSpan()));
        return a;
    }

    static readonly Dictionary<string, ArrayMesh> _meshes = new();

    /// <summary>A model's shape read from the cache and prepared for Godot; any thread.</summary>
    public sealed record Prepared(List<PakMesh.Surface> Surfaces, List<Color> Colours, Color Fallback)
    {
        public ArrayMesh Build() => PakMesh.ToGodot(Surfaces, slot => slot < Colours.Count ? Colours[slot] : Fallback);
    }

    /// <summary>The cache file of a readable model, or null.</summary>
    static string MeshFile(PakInfo pak, PakModel model) =>
        pak != null && model.Readable ? System.IO.Path.Combine(ProjectSettings.GlobalizePath(CacheDir), pak.CacheKey, CacheName(model.Asset)) : null;

    static Prepared Prepare(string file, Color fallback) => file != null && ReadCache(file) is var (mesh, cols) ? new Prepared(mesh.Surfaces(), cols, fallback) : null;

    /// <summary>Read and prepare a model's shape in the background (null result: no shape, draw the box).</summary>
    public static Task<Prepared> PrepareAsync(string prefabId)
    {
        var (pak, model) = Find(prefabId);
        string file = MeshFile(pak, model);
        return file == null ? Task.FromResult<Prepared>(null) : Task.Run(() => Prepare(file, model.Color));
    }

    /// <summary>The model's points (Unreal cm, its own origin) and triangles, or nulls when it could not be read; any thread.</summary>
    public static (Vector3[] Points, int[] Triangles) Shape(string prefabId)
    {
        var (pak, model) = Find(prefabId);
        return MeshFile(pak, model) is string file && ReadCache(file) is var (mesh, _) ? (mesh.Positions, mesh.Indices) : default;
    }

    /// <summary>The model's shape for the editor (Godot metres, its own origin as pivot), or null (draw the box).</summary>
    public static ArrayMesh GodotMesh(string prefabId)
    {
        if (_meshes.TryGetValue(prefabId, out var am)) return am;
        var (pak, model) = Find(prefabId);
        return _meshes[prefabId] = pak == null ? null : Prepare(MeshFile(pak, model), model.Color)?.Build();
    }

    /// <summary>Load the shapes a level needs before it is drawn: read and prepared side by side, a few at a time so the
    /// memory stays low (one after the other, a level with many big models stood still for seconds).</summary>
    public static void Preload(IEnumerable<string> prefabIds)
    {
        var want = prefabIds.Where(IsPakId).Distinct().Where(id => !_meshes.ContainsKey(id)).ToList();
        foreach (var part in want.Chunk(16))
        {
            var tasks = part.Select(id => (Id: id, Task: PrepareAsync(id))).ToList();
            foreach (var (id, t) in tasks) _meshes[id] = t.GetAwaiter().GetResult()?.Build();
        }
    }

    /// <summary>Re-read every pak whose cache is gone (the cache folder was cleared): runs Check again in the caller's thread.</summary>
    public static bool CacheMissing(PakInfo p) =>
        p.Models.Any(m => m.Readable) && !Directory.Exists(System.IO.Path.Combine(ProjectSettings.GlobalizePath(CacheDir), p.CacheKey));
}
