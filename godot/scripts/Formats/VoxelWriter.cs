using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DrainSimMapEditor.Formats;

/// <summary>
/// Writes a scene's diggable terrain (&lt;scene&gt;_voxel.sav): a GVAS save holding a zlib-compressed Voxel Plugin world.
/// The GVAS wrapper is copied from a save the game wrote itself (its default_voxel.sav in the user's Saved folder),
/// the 32768 chunk records follow the game's own order (a Morton curve over x, y, z). See docs/handoff.md.
/// </summary>
public class VoxelWriter
{
    const int ChunkValues = 16 * 16 * 16;
    static readonly byte[] Magic = { 0xEF, 0xBE, 0xAD, 0xDE };

    /// <summary>Chunk values keyed by chunk centre (voxel coordinates, -248 .. 248 in steps of 16).</summary>
    public readonly Dictionary<(int x, int y, int z), short[]> Chunks = new();

    public static int ChunkCentre(int voxel) => (int)Math.Floor((voxel + GameUnits.HalfVoxels) / 16.0) * 16 - GameUnits.HalfVoxels + 8;

    /// <summary>Morton order of the game's 32 x 32 x 32 chunk grid: bit b of x, y, z -> bits 3b, 3b+1, 3b+2.</summary>
    public static IEnumerable<(int x, int y, int z)> ChunkOrder()
    {
        for (int i = 0; i < GameUnits.Chunks * GameUnits.Chunks * GameUnits.Chunks; i++)
        {
            int x = 0, y = 0, z = 0;
            for (int b = 0; b < 5; b++)
            {
                x |= ((i >> (3 * b)) & 1) << b;
                y |= ((i >> (3 * b + 1)) & 1) << b;
                z |= ((i >> (3 * b + 2)) & 1) << b;
            }
            yield return (x * 16 - 248, y * 16 - 248, z * 16 - 248);
        }
    }

    /// <summary>The default dirt slab: chunk layers -8 and 8 for every column (as the game's own full saves store it).</summary>
    public static short[] DefaultSlabChunk(int cz)
    {
        var o = new short[ChunkValues];
        Array.Fill(o, (short)-32768);
        for (int z = 0; z < 16; z++)
        {
            int v = GameUnits.GroundValue(cz - 8 + z, 0);
            if (v < -32767 || v > 32767) continue;
            for (int i = 0; i < 256; i++) o[i + 256 * z] = (short)v;
        }
        return o;
    }

    public void AddDefaultSlab()
    {
        var lo = DefaultSlabChunk(-8); var hi = DefaultSlabChunk(8);
        for (int cx = -248; cx <= 248; cx += 16)
        for (int cy = -248; cy <= 248; cy += 16)
        {
            Chunks[(cx, cy, -8)] = (short[])lo.Clone();
            Chunks[(cx, cy, 8)] = (short[])hi.Clone();
        }
    }

    public short[] Chunk(int cx, int cy, int cz)
    {
        if (!Chunks.TryGetValue((cx, cy, cz), out var c))
        {
            c = new short[ChunkValues]; Array.Fill(c, (short)-32768);
            Chunks[(cx, cy, cz)] = c;
        }
        return c;
    }

    /// <summary>
    /// Make one voxel column solid up to `top` (voxel z, fractional) and air above it, for voxel z from `bottom` up.
    /// Values follow the default ground profile; outside the int16 range they become "untouched" where the game's
    /// generator gives the same result (solid below the slab, air above the default surface).
    /// </summary>
    public void SetColumn(int vx, int vy, double top, int bottom = -16)
    {
        double surface = top - GameUnits.DefaultSurface;
        int cx = ChunkCentre(vx), cy = ChunkCentre(vy);
        int lx = vx - (cx - 8), ly = vy - (cy - 8);
        int zTop = (int)Math.Ceiling(top) + 1;
        for (int z = bottom; z <= Math.Max(zTop, 15); z++)
        {
            int cz = ChunkCentre(z);
            var c = Chunk(cx, cy, cz);
            int v = GameUnits.GroundValue(z, surface);
            if (v < -32767) v = z >= -4 ? -32767 : -32768;
            else if (v > 32767) v = z <= 1 ? 32767 : -32768;
            c[lx + 16 * ly + 256 * (z - (cz - 8))] = (short)v;
        }
    }

    /// <summary>Write the save. `template` = a voxel save written by the game (for its GVAS wrapper).</summary>
    public void Write(string path, string template)
    {
        byte[] t = File.ReadAllBytes(template);
        int i = IndexOf(t, Encoding.ASCII.GetBytes("VoxelCompressedWorldSave"), 0);
        int j = IndexOf(t, Magic, i);
        if (i < 0 || j < 0) throw new InvalidDataException($"{template}: not a voxel save");
        int k = j + 92;
        long csizeOld = BitConverter.ToInt64(t, j + 4);
        byte[] trailer = t[(int)(k + csizeOld)..];

        byte[] traw;
        using (var zin = new ZLibStream(new MemoryStream(t, k, (int)csizeOld), CompressionMode.Decompress))
        using (var ms = new MemoryStream()) { zin.CopyTo(ms); traw = ms.ToArray(); }
        // template raw: head(44) | nvals | values | pre(24) | nchunks | records(24 each) | tail
        int nvals = BitConverter.ToInt32(traw, 44);
        int o = 48 + 2 * nvals;
        byte[] head = traw[..44], pre = traw[o..(o + 24)];
        int tn = BitConverter.ToInt32(traw, o + 24);
        byte[] tail = traw[(o + 28 + 24 * tn)..];

        var raw = new MemoryStream();
        var rw = new BinaryWriter(raw);
        var order = new List<(int, int, int)>(ChunkOrder());
        var stored = order.FindAll(Chunks.ContainsKey);
        rw.Write(head);
        rw.Write(stored.Count * ChunkValues);
        var buf = new byte[ChunkValues * 2];
        foreach (var key in stored) { Buffer.BlockCopy(Chunks[key], 0, buf, 0, buf.Length); rw.Write(buf); }
        rw.Write(pre);
        rw.Write(order.Count);
        int n = 0;
        foreach (var key in order)
        {
            rw.Write(key.Item1); rw.Write(key.Item2); rw.Write(key.Item3);
            rw.Write(Chunks.ContainsKey(key) ? n++ * ChunkValues : -1);
            rw.Write(-1); rw.Write(0);
        }
        rw.Write(tail);
        rw.Flush();
        byte[] rawBytes = raw.ToArray();

        byte[] comp;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(rawBytes);
            comp = ms.ToArray();
        }

        byte[] hdr = t[j..k];
        BitConverter.GetBytes((long)comp.Length).CopyTo(hdr, 4);
        BitConverter.GetBytes((long)rawBytes.Length).CopyTo(hdr, 12);
        BitConverter.GetBytes((long)comp.Length).CopyTo(hdr, 28);
        byte[] front = t[..j];
        int arrLen = 4 + hdr.Length + comp.Length;
        BitConverter.GetBytes(arrLen).CopyTo(front, front.Length - 8);
        BitConverter.GetBytes(arrLen + 28).CopyTo(front, front.Length - 37);

        using var fs = File.Create(path);
        fs.Write(front); fs.Write(hdr); fs.Write(comp); fs.Write(trailer);
    }

    static int IndexOf(byte[] hay, byte[] needle, int start)
    {
        for (int p = start; p <= hay.Length - needle.Length; p++)
        {
            int q = 0;
            while (q < needle.Length && hay[p + q] == needle[q]) q++;
            if (q == needle.Length) return p;
        }
        return -1;
    }
}
