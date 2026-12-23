using System;
using Microsoft.Win32.SafeHandles;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DrainSimMapEditor.Paks;

/// <summary>A file inside a pak. Offset: where its serialized entry header starts; Blocks: compressed blocks (start relative
/// to Offset, length).</summary>
public sealed record PakEntry(string Path, long Offset, long Size, long CompressedSize, string Method, bool Encrypted,
                              int Header, (long Start, long Length)[] Blocks);

public sealed class PakException : Exception { public PakException(string m) : base(m) { } }

/// <summary>
/// Reads an Unreal pak (version 11, as Unreal 5.x writes it): the footer, the index and its full directory index, and the
/// bytes of single files (stored or Zlib / Gzip compressed; Oodle can't be decoded here). Only the index and the files asked
/// for are read, never the whole pak (paks can be many GB).
/// </summary>
public sealed class PakFile : IDisposable
{
    public const uint Magic = 0x5A6F12E1;
    public string FilePath { get; private set; }
    public long FileSize { get; private set; }
    public int Version { get; private set; }
    public bool IndexEncrypted { get; private set; }
    public string MountPoint { get; private set; } = "";
    public string[] Methods { get; private set; } = Array.Empty<string>();
    public List<PakEntry> Entries { get; } = new();

    public static PakFile Open(string path)
    {
        var p = new PakFile { FilePath = path, _file = File.OpenHandle(path, options: FileOptions.RandomAccess) };
        try
        {
            p.FileSize = RandomAccess.GetLength(p._file);
            p.ReadIndex(p._file);
        }
        catch { p.Dispose(); throw; }
        return p;
    }

    /// <summary>Kept open while the pak is read (every file used to open it again); positioned reads, so several threads
    /// can read at once.</summary>
    SafeFileHandle _file;
    public void Dispose() => _file?.Dispose();

    void ReadIndex(SafeFileHandle f)
    {
        if (FileSize < 221) throw new PakException("Not a pak file (too small).");
        int tail = (int)Math.Min(FileSize, 512);
        var t = ReadAt(f, FileSize - tail, tail);
        int at = -1;
        for (int i = tail - 4; i >= 0; i--)
            if (BitConverter.ToUInt32(t, i) == Magic) { at = i; break; }
        if (at < 1) throw new PakException("Not a pak file (no pak footer).");
        IndexEncrypted = t[at - 1] != 0;
        Version = BitConverter.ToInt32(t, at + 4);
        long indexOffset = BitConverter.ToInt64(t, at + 8), indexSize = BitConverter.ToInt64(t, at + 16);
        var methods = new List<string>();
        for (int o = at + 4 + 20 + 20; o + 32 <= tail; o += 32)
        {
            int end = Array.IndexOf(t, (byte)0, o, 32);
            var name = Encoding.ASCII.GetString(t, o, (end < 0 ? o + 32 : end) - o);
            if (name.Length > 0) methods.Add(name);
        }
        Methods = methods.ToArray();
        if (Version != 11) throw new PakException($"Pak version {Version}: DrainSim reads version 11 (Unreal 5.x). Rebuild the pak with Unreal 5.6.");
        if (IndexEncrypted) throw new PakException("Encrypted pak index: rebuild the pak unencrypted with Unreal 5.6.");
        if (indexOffset <= 0 || indexSize <= 0 || indexOffset + indexSize > FileSize) throw new PakException("Broken pak (index outside the file).");

        var idx = ReadAt(f, indexOffset, (int)indexSize);
        int p = 0;
        MountPoint = Str(idx, ref p);
        p += 4 + 8;                                     // file count, path hash seed
        if (BitConverter.ToInt32(idx, p) != 0) p += 4 + 8 + 8 + 20; else p += 4;   // path hash index
        bool hasFull = BitConverter.ToInt32(idx, p) != 0; p += 4;
        if (!hasFull) throw new PakException("The pak has no directory index: rebuild it with Unreal 5.6's default settings.");
        long fdiOffset = BitConverter.ToInt64(idx, p), fdiSize = BitConverter.ToInt64(idx, p + 8); p += 16 + 20;
        int encSize = BitConverter.ToInt32(idx, p); p += 4;
        int encStart = p;
        var fdi = ReadAt(f, fdiOffset, (int)fdiSize);
        int q = 0;
        int dirs = BitConverter.ToInt32(fdi, q); q += 4;
        for (int d = 0; d < dirs; d++)
        {
            string dir = Str(fdi, ref q);
            int files = BitConverter.ToInt32(fdi, q); q += 4;
            for (int k = 0; k < files; k++)
            {
                string name = Str(fdi, ref q);
                int eo = BitConverter.ToInt32(fdi, q); q += 4;
                if (eo < 0 || eo >= encSize) continue;
                Entries.Add(Decode(idx, encStart + eo, MountPoint + dir + name));
            }
        }
    }

    PakEntry Decode(byte[] b, int o, string path)
    {
        uint flags = BitConverter.ToUInt32(b, o); o += 4;
        if ((flags & 0x3F) == 0x3F) o += 4;          // block size written separately
        bool off32 = (flags >> 31 & 1) != 0, usz32 = (flags >> 30 & 1) != 0, csz32 = (flags >> 29 & 1) != 0;
        int method = (int)(flags >> 23 & 0x3F);
        bool encrypted = (flags >> 22 & 1) != 0;
        int blocks = (int)(flags >> 6 & 0xFFFF);
        long off = off32 ? BitConverter.ToUInt32(b, o) : BitConverter.ToInt64(b, o); o += off32 ? 4 : 8;
        long usz = usz32 ? BitConverter.ToUInt32(b, o) : BitConverter.ToInt64(b, o); o += usz32 ? 4 : 8;
        long csz = usz;
        if (method != 0) { csz = csz32 ? BitConverter.ToUInt32(b, o) : BitConverter.ToInt64(b, o); o += csz32 ? 4 : 8; }
        int header = 53 + (method != 0 ? 4 + 16 * blocks : 0);   // the serialized entry in front of the data
        var spans = new (long, long)[method != 0 ? blocks : 0];
        if (method != 0)
        {
            if (blocks == 1 && !encrypted) spans[0] = (header, csz);
            else
            {
                long start = header;
                for (int i = 0; i < blocks; i++)
                {
                    uint n = BitConverter.ToUInt32(b, o); o += 4;
                    spans[i] = (start, n);
                    start += encrypted ? (n + 15) / 16 * 16 : n;
                }
            }
        }
        string m = method == 0 ? "None" : method - 1 < Methods.Length ? Methods[method - 1] : $"#{method}";
        return new PakEntry(path, off, usz, csz, m, encrypted, header, spans);
    }

    public static bool CanDecode(string method) => method is "None" or "Zlib" or "Gzip";

    /// <summary>The bytes of one file, or null when its compression can't be decoded here (Oodle) or it is encrypted.</summary>
    public byte[] Read(PakEntry e)
    {
        if (e.Encrypted || !CanDecode(e.Method)) return null;
        if (e.Method == "None") return ReadAt(_file, e.Offset + e.Header, (int)e.Size);
        var outBuf = new byte[e.Size];
        int at = 0;
        foreach (var block in e.Blocks) at += Unpack(e, block, outBuf, at);
        return outBuf;
    }

    /// <summary>Unpack one compressed block into `to` from `at` on; how many bytes it held.</summary>
    int Unpack(PakEntry e, (long Start, long Length) block, byte[] to, int at)
    {
        using var ms = new MemoryStream(ReadAt(_file, e.Offset + block.Start, (int)block.Length));
        using Stream z = e.Method == "Zlib" ? new ZLibStream(ms, CompressionMode.Decompress) : new GZipStream(ms, CompressionMode.Decompress);
        int n, from = at;
        while (at < to.Length && (n = z.Read(to, at, to.Length - at)) > 0) at += n;
        return at - from;
    }

    const int BlockSize = 65536;   // Unreal's compression block

    /// <summary>The first and the last bytes of a file (up to a compression block each; the whole file twice when it is
    /// small): a texture's colour needs its format name and its last mip, not the megabytes between.</summary>
    public (byte[] Head, byte[] Tail)? ReadEnds(PakEntry e)
    {
        if (e.Encrypted || !CanDecode(e.Method)) return null;
        if (e.Size <= 3 * BlockSize) { var all = Read(e); return (all, all); }
        if (e.Method == "None") return (ReadAt(_file, e.Offset + e.Header, BlockSize), ReadAt(_file, e.Offset + e.Header + e.Size - BlockSize, BlockSize));
        byte[] Part(int first, int count)
        {
            var b = new byte[count * BlockSize]; int at = 0;
            for (int i = first; i < first + count; i++) at += Unpack(e, e.Blocks[i], b, at);
            return at == b.Length ? b : b[..at];
        }
        return (Part(0, 1), Part(e.Blocks.Length - 2, 2));   // two at the end: the last one can hold a few bytes only
    }

    static byte[] ReadAt(SafeFileHandle f, long at, int n)
    {
        var b = new byte[n];
        int got = 0;
        while (got < n) { int r = RandomAccess.Read(f, b.AsSpan(got), at + got); if (r <= 0) throw new PakException("Broken pak (cut short)."); got += r; }
        return b;
    }

    public static string Str(byte[] b, ref int o)
    {
        int n = BitConverter.ToInt32(b, o); o += 4;
        if (n == 0) return "";
        if (n < 0) { var s = Encoding.Unicode.GetString(b, o, -2 * n).TrimEnd('\0'); o += -2 * n; return s; }
        var a = Encoding.Latin1.GetString(b, o, n).TrimEnd('\0'); o += n; return a;
    }
}
