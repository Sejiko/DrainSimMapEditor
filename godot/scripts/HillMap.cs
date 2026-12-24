using System;
using System.Collections.Generic;

namespace DrainSimMapEditor;

/// <summary>The heights of an uneven piece of dirt, a value per column (playtest 4: an imported hill was thousands of small
/// boxes with rounded heights). Never changed once made: undo steps and copies share it.</summary>
public sealed class HillMap
{
    public readonly int W, H;
    readonly float[] _raise;   // uu over what lies under it, row by row; NaN: no dirt in this column
    readonly float[] _under;   // uu over what lies under it where the dirt ends below; NaN: it goes down to the ground. Null: all of it does
    public readonly float Max;
    /// <summary>Lies (partly) in the air: a heap on a model.</summary>
    public bool Floats => _under != null;

    public HillMap(int w, int h, float[] raise, float[] under = null)
    {
        if (w < 1 || h < 1 || raise.Length != w * h || under != null && under.Length != w * h) throw new ArgumentException("not a height map");
        W = w; H = h; _raise = raise; _under = under != null && Array.Exists(under, u => !float.IsNaN(u)) ? under : null; Max = 0;
        foreach (float r in raise) if (r > Max) Max = r;
    }

    /// <summary>The raise in column (x, y) of a piece that is `w` x `h` columns now (stretched: the nearest of its columns).</summary>
    public float At(int x, int y, int w, int h) => x < 0 || y < 0 || x >= w || y >= h ? float.NaN : _raise[(int)((long)y * H / h) * W + (int)((long)x * W / w)];

    /// <summary>The underside there; NaN: down to the ground (or no dirt).</summary>
    public float UnderAt(int x, int y, int w, int h) => _under == null || x < 0 || y < 0 || x >= w || y >= h ? float.NaN : _under[(int)((long)y * H / h) * W + (int)((long)x * W / w)];

    /// <summary>For the level file: whole centimetres, two bytes per column (65535: no dirt).</summary>
    public string Pack() => Pack(_raise);
    public string PackUnder() => _under == null ? null : Pack(_under);
    static string Pack(float[] a)
    {
        var b = new byte[a.Length * 2];
        for (int i = 0; i < a.Length; i++) BitConverter.TryWriteBytes(b.AsSpan(i * 2), float.IsNaN(a[i]) ? ushort.MaxValue : (ushort)Math.Clamp(Math.Round(a[i]), 0, 65534));
        return Convert.ToBase64String(b);
    }

    public static HillMap Unpack(int w, int h, string raise, string under = null) => new(w, h, Read(raise), under == null ? null : Read(under));
    static float[] Read(string s)
    {
        var b = Convert.FromBase64String(s); var r = new float[b.Length / 2];
        for (int i = 0; i < r.Length; i++) { ushort v = BitConverter.ToUInt16(b, i * 2); r[i] = v == ushort.MaxValue ? float.NaN : v; }
        return r;
    }
}
