using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DrainSimMapEditor.Formats;

/// <summary>
/// Writes a scene's diggable terrain (&lt;scene&gt;_voxel.sav): a GVAS save holding a zlib-compressed Voxel Plugin world.
/// The GVAS wrapper comes from res://templates/voxel_template.sav: an empty world in the older save format (engine build
/// and custom versions as in the prototype saves that work). The game's current default_voxel.sav announces a newer data
/// layout; with that wrapper the game drops our data (tested in the in-game editor, 2026-12-09).
/// The world is written in full, like the prototype saves that work in game: all 32768 chunk records in the game's
/// Morton order, and every column of chunk layers -8 and 8 written explicitly (default ground where nothing is placed).
/// Sparse saves (only changed chunks) are ignored by the game when we write them (tested in the editor, 2026-12-09).
/// See docs/handoff.md, "Voxel dirt in play mode".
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

    /// <param name="superflat">No default dirt: layers -8 and 8 are written as explicit air (a full save, as the game needs).</param>
    public VoxelWriter(bool superflat = false) => AddGround(superflat ? -100 : GameUnits.DirtLift);

    /// <summary>Default ground (surface at voxel z 0.304 + lift) written explicitly into chunk layers -8 and 8 of every column.</summary>
    void AddGround(double lift)
    {
        var lo = new short[ChunkValues]; var hi = new short[ChunkValues];
        for (int z = -16; z < 16; z++)
        {
            short v = (short)CellValue(z, lift);
            var c = z < 0 ? lo : hi;
            int lz = z < 0 ? z + 16 : z;
            for (int i = 0; i < 256; i++) c[i + 256 * lz] = v;
        }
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
    /// Make one voxel column solid up to `top` (voxel z, fractional) and air above it, over the whole column of chunk
    /// layers -8 and 8 (and higher layers when the top reaches them).
    /// </summary>
    public void SetColumn(int vx, int vy, double top)
    {
        top = Math.Min(top + GameUnits.DirtLift, GameUnits.MaxTopVoxel);
        double surface = top - GameUnits.DefaultSurface;
        int cx = ChunkCentre(vx), cy = ChunkCentre(vy);
        int lx = vx - (cx - 8), ly = vy - (cy - 8);
        int last = Math.Max((int)Math.Ceiling(top) + 2, 15);
        for (int z = -16; z <= last; z++)
        {
            int cz = ChunkCentre(z);
            var c = Chunk(cx, cy, cz);
            c[lx + 16 * ly + 256 * (z - (cz - 8))] = (short)CellValue(z, surface);
        }
    }

    /// <summary>
    /// Write one cell from a signed distance in voxels (negative = inside dirt). The game's scale is about 8191 per voxel
    /// (the default ground is exactly this with the surface at 0.304); values beyond int16 use the prototype's clamp rule.
    /// </summary>
    public void SetDistance(int vx, int vy, int z, double d)
    {
        int cx = ChunkCentre(vx), cy = ChunkCentre(vy), cz = ChunkCentre(z);
        Chunk(cx, cy, cz)[(vx - (cx - 8)) + 16 * (vy - (cy - 8)) + 256 * (z - (cz - 8))] = (short)DistanceValue(d - GameUnits.DirtLift, z);
    }

    public static int DistanceValue(double d, int z)
    {
        int v = (int)Math.Round(-2491 + 8191.43 * (d + GameUnits.DefaultSurface), MidpointRounding.ToEven);
        if (v < -32767) return z >= -4 ? -32767 : -32768;
        if (v > 32767) return z <= 1 ? 32767 : -32768;
        return v;
    }

    /// <summary>
    /// Value of one cell for ground with the given surface: the default ground profile clamped to int16, with the
    /// prototype's rule for the clamped cells (proven in game): solid from voxel z -4 up is -32767, deeper solid stays
    /// -32768; air at voxel z &lt;= 1 is 32767, higher air stays -32768.
    /// </summary>
    public static int CellValue(int z, double surface)
    {
        int v = GameUnits.GroundValue(z, surface);
        if (v < -32767) return z >= -4 ? -32767 : -32768;
        if (v > 32767) return z <= 1 ? 32767 : -32768;
        return v;
    }

    /// <summary>Write the save. `t` = bytes of a voxel save in the right format (for its GVAS wrapper and raw header).</summary>
    public void Write(string path, byte[] t)
    {
        int i = IndexOf(t, Encoding.ASCII.GetBytes("VoxelCompressedWorldSave"), 0);
        int j = IndexOf(t, Magic, i);
        if (i < 0 || j < 0) throw new InvalidDataException("voxel template: not a voxel save");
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
        rw.Write(order.Count);                     // all 32768 records; -1 = no data for that chunk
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
