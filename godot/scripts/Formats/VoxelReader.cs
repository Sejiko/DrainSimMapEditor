using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DrainSimMapEditor.Formats;

/// <summary>
/// Reads a scene's diggable terrain (&lt;scene&gt;_voxel.sav) back: the zlib-compressed Voxel Plugin world inside the GVAS
/// save: values of 16³ chunks, a list of uniform-chunk values, then one record per chunk (centre x, y, z, offset of its
/// values or -1). VoxelWriter writes every chunk and no uniform ones; the game's newer saves only the chunks that changed
/// (a missing chunk is the generator's flat ground). See VoxelWriter for the value scale.
/// </summary>
public class VoxelReader
{
    const int ChunkValues = 16 * 16 * 16;
    readonly Dictionary<(int x, int y, int z), short[]> _chunks = new();

    public int ChunkCount => _chunks.Count;

    public VoxelReader(string path)
    {
        byte[] t = File.ReadAllBytes(path);
        int i = IndexOf(t, Encoding.ASCII.GetBytes("VoxelCompressedWorldSave"), 0);
        int j = i < 0 ? -1 : IndexOf(t, new byte[] { 0xEF, 0xBE, 0xAD, 0xDE }, i);
        if (j < 0) throw new InvalidDataException("not a voxel save");
        long csize = BitConverter.ToInt64(t, j + 4);
        byte[] raw;
        using (var z = new ZLibStream(new MemoryStream(t, j + 92, (int)csize), CompressionMode.Decompress))
        using (var ms = new MemoryStream()) { z.CopyTo(ms); raw = ms.ToArray(); }
        int nvals = BitConverter.ToInt32(raw, 44);
        // after the values: a list of single values for uniform chunks (empty in the layout VoxelWriter writes; the game's
        // newer saves list all-air / untouched chunks there and store only the chunks that changed), 20 bytes, the records
        int o = 48 + 2 * nvals;
        int uniform = BitConverter.ToInt32(raw, o);
        if (uniform < 0 || o + 4 + 2L * uniform + 24 > raw.Length) throw new InvalidDataException("voxel save: unknown layout");
        o += 4 + 2 * uniform;
        int n = BitConverter.ToInt32(raw, o + 20);
        int r = o + 24;
        if (n < 0 || r + 24L * n > raw.Length) throw new InvalidDataException("voxel save: chunk list does not fit");
        for (int k = 0; k < n; k++, r += 24)
        {
            int cx = BitConverter.ToInt32(raw, r), cy = BitConverter.ToInt32(raw, r + 4), cz = BitConverter.ToInt32(raw, r + 8);
            int off = BitConverter.ToInt32(raw, r + 12);
            if (off < 0 || off + ChunkValues > nvals) continue;   // -1: the chunk was never written (the generator's ground)
            var c = new short[ChunkValues];
            Buffer.BlockCopy(raw, 48 + 2 * off, c, 0, ChunkValues * 2);
            _chunks[(cx, cy, cz)] = c;
        }
    }

    /// <summary>The stored value of one cell; null where its chunk was never written.</summary>
    public short? Cell(int vx, int vy, int z)
    {
        int cx = VoxelWriter.ChunkCentre(vx), cy = VoxelWriter.ChunkCentre(vy), cz = VoxelWriter.ChunkCentre(z);
        return _chunks.TryGetValue((cx, cy, cz), out var c) ? c[(vx - (cx - 8)) + 16 * (vy - (cy - 8)) + 256 * (z - (cz - 8))] : null;
    }

    /// <summary>The dirt of every column from the top down (index (vy + 256) * 512 + vx + 256): where each solid stretch begins
    /// and ends, in voxel z where the value crosses zero (the editor's dirt top is this minus GameUnits.DirtLift); Bottom is NaN
    /// where it goes down to the ground. Null: nothing there. Heaps made with the game's brush can lie high up with air under them
    /// (playtest 5: only the top was read, and a 2 m heap on a pak's ground became a 44 m pillar). -32768 is far from any
    /// surface: solid deep under the ground (below voxel z -4, see VoxelWriter.CellValue), air everywhere else. The brush's slopes are steeper than the ground's 8191.43 a voxel.</summary>
    public List<(double Top, double Bottom)>[] Runs()
    {
        const int S = 2 * GameUnits.HalfVoxels; const double Per = 8191.43;
        static bool Clear(int v) => v > -32767 && v < 32767;
        var runs = new List<(double, double)>[S * S];
        var stacks = new Dictionary<(int, int), List<int>>();
        foreach (var (cx, cy, cz) in _chunks.Keys)
        {
            if (!stacks.TryGetValue((cx, cy), out var l)) stacks[(cx, cy)] = l = new List<int>();
            l.Add(cz);
        }
        foreach (var ((cx, cy), layers) in stacks)
        {
            layers.Sort((a, b) => b.CompareTo(a));   // highest first
            for (int ly = 0; ly < 16; ly++)
            for (int lx = 0; lx < 16; lx++)
            {
                List<(double, double)> found = null;
                bool solid = false; double top = 0; int above = short.MinValue, last = int.MaxValue;
                foreach (int cz in layers)
                {
                    if (last != int.MaxValue && cz != last - 16)
                    {   // chunks between were never written: the untouched world, air up here
                        if (solid) { (found ??= new()).Add((top, double.NaN)); solid = false; }
                        above = short.MinValue;
                    }
                    last = cz;
                    var c = _chunks[(cx, cy, cz)];
                    for (int lz = 15; lz >= 0; lz--)
                    {
                        int v = c[lx + 16 * ly + 256 * lz], z = cz - 8 + lz;
                        if (!solid)
                        {
                            if (Clear(v) && v <= 0) { top = z + (Clear(above) && above > 0 ? -v / (double)(above - v) : Math.Min(1, -v / Per)); solid = true; }
                            else if ((v == -32767 || v == short.MinValue && z < -4) && Clear(above) && above > 0) { top = z + 1 - Math.Min(1, above / Per); solid = true; }
                        }
                        else if (v > 0 || v == short.MinValue && z >= -4)
                        {
                            double bottom = v == short.MinValue ? z + 0.5 : Clear(above) ? Clear(v) ? z + v / (double)(v - above) : z + 1 - Math.Min(1, -above / Per) : z + Math.Min(1, v / Per);
                            (found ??= new()).Add((top, bottom)); solid = false;
                        }
                        above = v;
                    }
                }
                if (solid) (found ??= new()).Add((top, double.NaN));
                runs[(cy - 8 + ly + GameUnits.HalfVoxels) * S + cx - 8 + lx + GameUnits.HalfVoxels] = found;
            }
        }
        return runs;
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
