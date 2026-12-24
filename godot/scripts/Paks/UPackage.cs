using System;
using System.Collections.Generic;
using System.Text;

namespace DrainSimMapEditor.Paks;

/// <summary>An import of a package: Class (e.g. "Material"), Name, and the package path it comes from.</summary>
public sealed record UImport(string Class, string Name, int Outer)
{
    public string PackagePath;
}

/// <summary>An export of a package: its class name, object name, and where its data sits in uasset+uexp (SerialOffset counts
/// from the start of the .uasset; the .uexp follows the header).</summary>
public sealed record UExport(string Class, string Name, long SerialSize, long SerialOffset);

/// <summary>
/// The header of a cooked package (.uasset), as Unreal 5.x writes it (legacy version -8 or -9, unversioned): name table,
/// imports and exports. Enough to find a package's models, their materials and textures.
/// </summary>
public sealed class UPackage
{
    public int Legacy, Ue4, Ue5, Licensee;
    public bool Unversioned => Ue4 == 0 && Ue5 == 0;
    public int HeaderSize;
    public string Name = "";
    public uint Flags;
    public List<string> Names = new();
    public List<UImport> Imports = new();
    public List<UExport> Exports = new();

    public static bool LooksLikePackage(byte[] b) => b != null && b.Length > 32 && BitConverter.ToUInt32(b, 0) == 0x9E2A83C1;

    public static UPackage Parse(byte[] b)
    {
        if (!LooksLikePackage(b)) throw new PakException("Not an Unreal package.");
        var p = new UPackage();
        p.Legacy = BitConverter.ToInt32(b, 4);
        if (p.Legacy > -8 || p.Legacy < -9) throw new PakException($"Package format {p.Legacy}: not Unreal 5.");
        int o = 8;
        o += 4;                                   // legacy UE3 version
        p.Ue4 = BitConverter.ToInt32(b, o); o += 4;
        p.Ue5 = BitConverter.ToInt32(b, o); o += 4;
        p.Licensee = BitConverter.ToInt32(b, o); o += 4;
        if (p.Legacy <= -9) { o += 20; p.HeaderSize = BitConverter.ToInt32(b, o); o += 4; }   // saved hash, header size
        int customs = BitConverter.ToInt32(b, o); o += 4 + customs * 20;
        if (p.Legacy > -9) { p.HeaderSize = BitConverter.ToInt32(b, o); o += 4; }
        p.Name = PakFile.Str(b, ref o);
        p.Flags = BitConverter.ToUInt32(b, o); o += 4;
        int nameCount = BitConverter.ToInt32(b, o), nameOffset = BitConverter.ToInt32(b, o + 4); o += 8;
        // soft object paths (count, offset) in UE5 ... localization id (cooked: none), gatherable text (count, offset)
        // then exports (count, offset), imports (count, offset): the same order as the -9 layout read below
        int softCount = BitConverter.ToInt32(b, o), softOffset = BitConverter.ToInt32(b, o + 4); o += 8;
        o += 8;                                   // gatherable text count, offset
        int exportCount = BitConverter.ToInt32(b, o), exportOffset = BitConverter.ToInt32(b, o + 4); o += 8;
        int importCount = BitConverter.ToInt32(b, o), importOffset = BitConverter.ToInt32(b, o + 4);
        _ = softCount; _ = softOffset;

        int q = nameOffset;
        for (int i = 0; i < nameCount && q < b.Length; i++)
        {
            int n = BitConverter.ToInt32(b, q); q += 4;
            if (n < 0) { p.Names.Add(Encoding.Unicode.GetString(b, q, -2 * n).TrimEnd('\0')); q += -2 * n; }
            else { p.Names.Add(Encoding.Latin1.GetString(b, q, Math.Max(0, n - 1))); q += n; }
            q += 4;                               // hashes
        }
        // a name is its text and a number: "SM_Grass_2" is "SM_Grass" with number 3 (playtest 4: without it, numbered models of
        // a pak map were left out)
        string N(int at)
        {
            int i = BitConverter.ToInt32(b, at), number = BitConverter.ToInt32(b, at + 4);
            return i < 0 || i >= p.Names.Count ? "" : number > 0 ? $"{p.Names[i]}_{number - 1}" : p.Names[i];
        }
        // FObjectImport (UE 5.6, cooked): ClassPackage, ClassName (FName = index + number), Outer, ObjectName, PackageName
        // (editor only, skipped when cooked? it is written: 8 bytes), bImportOptional (4)
        int importSize = importCount > 0 && exportOffset > importOffset ? (exportOffset - importOffset) / importCount : 32;
        for (int i = 0; i < importCount; i++)
        {
            int at = importOffset + importSize * i;
            int outer = BitConverter.ToInt32(b, at + 16);
            p.Imports.Add(new UImport(N(at + 8), N(at + 20), outer));
        }
        foreach (var im in p.Imports)
        {   // the package an import lives in: follow Outer up to the package import
            var cur = im; int guard = 0;
            while (cur.Outer < 0 && -cur.Outer - 1 < p.Imports.Count && guard++ < 16) cur = p.Imports[-cur.Outer - 1];
            im.PackagePath = cur.Class == "Package" ? cur.Name : "";
        }
        // FObjectExport: ClassIndex, SuperIndex, TemplateIndex, OuterIndex, ObjectName (8), ObjectFlags, SerialSize (8), SerialOffset (8)
        const int exportSize = 96;   // UE 5.6
        for (int i = 0; i < exportCount; i++)
        {
            int at = exportOffset + exportSize * i;
            if (at + 40 > b.Length) break;
            int cls = BitConverter.ToInt32(b, at);
            long size = BitConverter.ToInt64(b, at + 28), off = BitConverter.ToInt64(b, at + 36);
            p.Exports.Add(new UExport(p.ClassOf(cls), N(at + 16), size, off));
        }
        return p;
    }

    /// <summary>The class name an object index points at (an import "Class" entry, or an export in this package).</summary>
    public string ClassOf(int index)
    {
        if (index < 0 && -index - 1 < Imports.Count) return Imports[-index - 1].Name;
        if (index > 0 && index - 1 < Exports.Count) return Exports[index - 1].Name;
        return "";
    }

    public UImport Import(int index) => index < 0 && -index - 1 < Imports.Count ? Imports[-index - 1] : null;
}
