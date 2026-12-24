using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>
/// Test helper (`--test-paks`): writes small version 11 paks and cooked-looking packages in the layout the readers expect,
/// so the checks and the mesh reader are tested without shipping anyone's content. Not a general pak writer.
/// </summary>
public static class PakWriter
{
    public sealed record File_(string Path, byte[] Data, bool Zlib = false);

    public static void Write(string path, IEnumerable<File_> files, int version = 11, bool encryptedIndex = false)
    {
        using var f = new BinaryWriter(File.Create(path));
        var enc = new MemoryStream(); var ew = new BinaryWriter(enc);
        var dirs = new SortedDictionary<string, List<(string Name, int Enc)>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            long offset = f.BaseStream.Position;
            byte[] stored = file.Data;
            if (file.Zlib)
            {
                var ms = new MemoryStream();
                using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(file.Data);
                stored = ms.ToArray();
            }
            int header = 53 + (file.Zlib ? 4 + 16 : 0);
            f.Write(new byte[header]);   // the serialized entry (the reader skips it)
            f.Write(stored);
            int encAt = (int)enc.Position;
            uint flags = (1u << 31) | (1u << 30) | (1u << 29) | ((file.Zlib ? 1u : 0u) << 23) | ((file.Zlib ? 1u : 0u) << 6) | (file.Zlib ? 32u : 0u);
            ew.Write(flags); ew.Write((uint)offset); ew.Write((uint)file.Data.Length);
            if (file.Zlib) ew.Write((uint)stored.Length);
            int slash = file.Path.LastIndexOf('/');
            string dir = file.Path[..(slash + 1)], name = file.Path[(slash + 1)..];
            if (!dirs.TryGetValue(dir, out var list)) dirs[dir] = list = new();
            list.Add((name, encAt));
        }
        // full directory index
        var fdi = new MemoryStream(); var fw = new BinaryWriter(fdi);
        fw.Write(dirs.Count);
        foreach (var (dir, list) in dirs)
        {
            Str(fw, dir); fw.Write(list.Count);
            foreach (var (n, e) in list) { Str(fw, n); fw.Write(e); }
        }
        long fdiOffset = f.BaseStream.Position;
        f.Write(fdi.ToArray());
        // primary index
        var idx = new MemoryStream(); var iw = new BinaryWriter(idx);
        Str(iw, "../../../");
        iw.Write(dirs.Values.Sum(l => l.Count)); iw.Write(0UL);
        iw.Write(0);                                   // no path hash index
        iw.Write(1); iw.Write(fdiOffset); iw.Write(fdi.Length); iw.Write(new byte[20]);
        iw.Write((int)enc.Length); iw.Write(enc.ToArray());
        iw.Write(0);                                   // no unencoded entries
        long indexOffset = f.BaseStream.Position;
        f.Write(idx.ToArray());
        // footer
        f.Write(new byte[16]); f.Write((byte)(encryptedIndex ? 1 : 0)); f.Write(PakFile.Magic); f.Write(version);
        f.Write(indexOffset); f.Write(idx.Length); f.Write(new byte[20]);
        foreach (var m in new[] { "Zlib", "", "", "", "" })
        {
            var b = new byte[32]; Encoding.ASCII.GetBytes(m).CopyTo(b, 0); f.Write(b);
        }
    }

    static void Str(BinaryWriter w, string s)
    {
        var b = Encoding.ASCII.GetBytes(s + "\0");
        w.Write(b.Length); w.Write(b);
    }

    // ---------------------------------------------------------------- packages
    public sealed record Imp(string ClassPackage, string Class, int Outer, string Name);

    /// <summary>A cooked package header (.uasset) with the given imports and one export of class import `exportClass`
    /// (whose data, `serialSize` bytes, follows in the .uexp).</summary>
    public static byte[] Package(string name, int legacy, List<Imp> imports, int exportClass, string exportName, long serialSize)
    {
        // like Unreal: "SM_Grass_2" is kept as "SM_Grass" and the number 3
        static (string Text, int Number) Split(string n)
        {
            int u = n.LastIndexOf('_'); string tail = n[(u + 1)..];
            return u > 0 && tail.Length is > 0 and < 9 && tail.All(char.IsAsciiDigit) && (tail == "0" || tail[0] != '0') ? (n[..u], int.Parse(tail) + 1) : (n, 0);
        }
        var names = new List<string> { name, "None" };
        foreach (var n in imports.SelectMany(i => new[] { i.ClassPackage, i.Class, i.Name }).Prepend(exportName)) if (!names.Contains(Split(n).Text)) names.Add(Split(n).Text);
        byte[] N(string n) { var (text, number) = Split(n); return BitConverter.GetBytes(names.IndexOf(text)).Concat(BitConverter.GetBytes(number)).ToArray(); }

        byte[] Build(int nameOffset, int importOffset, int exportOffset, int headerSize)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(0x9E2A83C1u); w.Write(legacy); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            if (legacy <= -9) { w.Write(new byte[20]); w.Write(headerSize); }
            w.Write(0);                                // custom versions
            if (legacy > -9) w.Write(headerSize);
            Str(w, name);
            w.Write(0x80000000u);                      // cooked (editor-only data filtered)
            w.Write(names.Count); w.Write(nameOffset);
            w.Write(0); w.Write(importOffset);         // soft object paths
            w.Write(0); w.Write(0);                    // gatherable text
            w.Write(1); w.Write(exportOffset);
            w.Write(imports.Count); w.Write(importOffset);
            while (ms.Length < nameOffset) w.Write((byte)0);
            foreach (var n in names) { Str(w, n); w.Write(0); }
            while (ms.Length < importOffset) w.Write((byte)0);
            foreach (var i in imports) { w.Write(N(i.ClassPackage)); w.Write(N(i.Class)); w.Write(i.Outer); w.Write(N(i.Name)); w.Write(0); }
            while (ms.Length < exportOffset) w.Write((byte)0);
            var ex = new byte[96];
            BitConverter.GetBytes(exportClass).CopyTo(ex, 0); N(exportName).CopyTo(ex, 16);
            BitConverter.GetBytes(serialSize).CopyTo(ex, 28); BitConverter.GetBytes((long)headerSize).CopyTo(ex, 36);
            w.Write(ex);
            return ms.ToArray();
        }
        var first = Build(200, 0, 0, 0);               // measure the name table
        int nameOffset = 200, importOffset = first.Length + 16, exportOffset = importOffset + 32 * imports.Count;
        int size = exportOffset + 96;
        return Build(nameOffset, importOffset, exportOffset, size);
    }

    /// <summary>A StaticMesh's data in the layout PakMesh reads: material slot references, sections, LOD buffers.</summary>
    public static byte[] MeshData(Vector3[] pos, Vector3[] normals, int[] indices, (int Slot, int Tris)[] sections, int[] slotImports)
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(new byte[7]);
        foreach (var s in slotImports) { w.Write(s); w.Write(new byte[8]); }
        w.Write(new byte[24]);
        w.Write(sections.Length);
        int first = 0;
        foreach (var (slot, tris) in sections)
        {
            w.Write(slot); w.Write(first); w.Write(tris); w.Write(0); w.Write(pos.Length - 1); w.Write(new byte[16]);
            first += tris * 3;
        }
        w.Write(new byte[10]);
        w.Write(12); w.Write(pos.Length); w.Write(12); w.Write(pos.Length);
        foreach (var p in pos) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        w.Write((short)0); w.Write(1); w.Write(pos.Length); w.Write(0); w.Write(0);
        w.Write(8); w.Write(pos.Length);
        foreach (var n in normals)
        {
            w.Write(new byte[] { 127, 0, 0, 0 });
            w.Write(new[] { (byte)(sbyte)Mathf.RoundToInt(n.X * 127), (byte)(sbyte)Mathf.RoundToInt(n.Y * 127), (byte)(sbyte)Mathf.RoundToInt(n.Z * 127), (byte)127 });
        }
        w.Write(4); w.Write(pos.Length); w.Write(new byte[4 * pos.Length]);
        w.Write((short)0); w.Write(0); w.Write(0);     // no vertex colours
        w.Write(0); w.Write(1); w.Write(indices.Length * 2);
        foreach (var i in indices) w.Write((ushort)i);
        w.Write(new byte[32]);
        return ms.ToArray();
    }
}
