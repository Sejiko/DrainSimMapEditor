using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DrainSimMapEditor.Formats;

/// <summary>Reads the water-sim pictures of a scene (_Height.exr, _Velocity.exr): scanline OpenEXR with uncompressed
/// 32-bit float channels, as both the game and ExrWriter write them. Other kinds (compressed, half floats) are refused.</summary>
public static class ExrReader
{
    /// <summary>The channels by name ("R", "G", ...), each width x height floats, row y = image row y.</summary>
    public static Dictionary<string, float[]> Read(string path, out int width, out int height)
    {
        byte[] b = File.ReadAllBytes(path);
        if (b.Length < 8 || BitConverter.ToInt32(b, 0) != 20000630) throw new InvalidDataException("not an OpenEXR file");
        int i = 8;
        var names = new List<string>();
        int x0 = 0, y0 = 0, x1 = -1, y1 = -1;
        string Str() { int e = Array.IndexOf(b, (byte)0, i); string s = Encoding.ASCII.GetString(b, i, e - i); i = e + 1; return s; }
        while (b[i] != 0)
        {
            string name = Str(); Str();   // (the type)
            int size = BitConverter.ToInt32(b, i); i += 4;
            int v = i;
            switch (name)
            {
                case "channels":
                    while (b[v] != 0)
                    {
                        int e = Array.IndexOf(b, (byte)0, v);
                        names.Add(Encoding.ASCII.GetString(b, v, e - v));
                        if (BitConverter.ToInt32(b, e + 1) != 2) throw new InvalidDataException("only 32-bit float channels are read");
                        v = e + 1 + 16;
                    }
                    break;
                case "compression":
                    if (b[v] != 0) throw new InvalidDataException("compressed EXR files are not read");
                    break;
                case "dataWindow":
                    x0 = BitConverter.ToInt32(b, v); y0 = BitConverter.ToInt32(b, v + 4);
                    x1 = BitConverter.ToInt32(b, v + 8); y1 = BitConverter.ToInt32(b, v + 12);
                    break;
            }
            i += size;
        }
        i++;
        width = x1 - x0 + 1; height = y1 - y0 + 1;
        if (width <= 0 || height <= 0 || names.Count == 0) throw new InvalidDataException("EXR without pixels");
        var outp = new Dictionary<string, float[]>();
        foreach (var n in names) outp[n] = new float[width * height];
        for (int row = 0; row < height; row++)
        {
            long at = BitConverter.ToInt64(b, i + 8 * row);
            int y = BitConverter.ToInt32(b, (int)at) - y0;
            int p = (int)at + 8;
            foreach (var n in names)   // stored in the header's (alphabetical) order
            {
                Buffer.BlockCopy(b, p, outp[n], y * width * 4, width * 4);
                p += width * 4;
            }
        }
        return outp;
    }
}
