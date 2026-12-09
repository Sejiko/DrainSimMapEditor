using System;
using System.IO;
using System.Text;

namespace DrainSimMapEditor.Formats;

/// <summary>
/// Writes DrainSim's water-sim capture images: OpenEXR, 1024 x 1024, channels A,B,G,R as 32-bit float,
/// no compression, scanlines stored one per chunk. The header matches the files the game writes itself.
/// </summary>
public static class ExrWriter
{
    public static void Write(string path, float[] r, float[] g, float[] b, float[] a, int size = GameUnits.CaptureSize)
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write(new byte[] { 0x76, 0x2f, 0x31, 0x01, 0x02, 0x00, 0x00, 0x00 });   // magic, version 2, scanline file

        void Attr(string name, string type, byte[] value)
        {
            w.Write(Encoding.ASCII.GetBytes(name)); w.Write((byte)0);
            w.Write(Encoding.ASCII.GetBytes(type)); w.Write((byte)0);
            w.Write(value.Length); w.Write(value);
        }
        byte[] Ints(params int[] v) { var o = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, o, 0, o.Length); return o; }
        byte[] Floats(params float[] v) { var o = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, o, 0, o.Length); return o; }

        var ch = new MemoryStream();
        foreach (var c in "ABGR")
        {
            ch.WriteByte((byte)c); ch.WriteByte(0);
            ch.Write(Ints(2), 0, 4);                     // FLOAT
            ch.Write(new byte[] { 0, 0, 0, 0 }, 0, 4);   // pLinear + reserved
            ch.Write(Ints(1, 1), 0, 8);                  // x/y sampling
        }
        ch.WriteByte(0);
        Attr("channels", "chlist", ch.ToArray());
        Attr("chromaticities", "chromaticities", Floats(0.68f, 0.32f, 0.265f, 0.69f, 0.15f, 0.06f, 0.3127f, 0.329f));
        Attr("compression", "compression", new byte[] { 0 });
        Attr("dataWindow", "box2i", Ints(0, 0, size - 1, size - 1));
        Attr("displayWindow", "box2i", Ints(0, 0, size - 1, size - 1));
        Attr("lineOrder", "lineOrder", new byte[] { 0 });
        Attr("pixelAspectRatio", "float", Floats(1f));
        Attr("screenWindowCenter", "v2f", Floats(0f, 0f));
        Attr("screenWindowWidth", "float", Floats(1f));
        w.Write((byte)0);

        int lineBytes = 4 * size * 4;
        long tableStart = fs.Position, dataStart = tableStart + 8L * size;
        for (int y = 0; y < size; y++) w.Write(dataStart + (long)y * (8 + lineBytes));

        var line = new byte[size * 4];
        for (int y = 0; y < size; y++)
        {
            w.Write(y); w.Write(lineBytes);
            foreach (var src in new[] { a, b, g, r })
            {
                Buffer.BlockCopy(src, y * size * 4, line, 0, line.Length);
                w.Write(line);
            }
        }
    }
}
