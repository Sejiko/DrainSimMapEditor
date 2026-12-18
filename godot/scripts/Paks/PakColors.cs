using System;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

namespace DrainSimMapEditor.Paks;

/// <summary>
/// A basic colour per material: the base colour texture's smallest mip (its average) when the material or its parent has a
/// texture in the same pak, else a colour from words in the material's name (wood, steel, snow ...), else grey.
/// </summary>
public static class PakColors
{
    public static readonly Color Grey = new(0.62f, 0.62f, 0.60f);

    static readonly (string Words, Color C)[] Named =
    {
        ("rust", new Color(0.50f, 0.30f, 0.20f)),
        ("wood|timber|plank|pier|bark|log|crate|barrel|cask|board", new Color(0.55f, 0.40f, 0.26f)),
        ("brass|gold|bronze|copper", new Color(0.78f, 0.62f, 0.25f)),
        ("steel|iron|metal|pipe|chrome|alumin|tin", new Color(0.52f, 0.54f, 0.57f)),
        ("coal|black|void|tar|asphalt|soot", new Color(0.10f, 0.10f, 0.11f)),
        ("snow|ivory|white|ice|frost|plaster", new Color(0.92f, 0.93f, 0.95f)),
        ("carrot|orange", new Color(0.92f, 0.45f, 0.10f)),
        ("red|brick|heraldry|banner", new Color(0.66f, 0.18f, 0.14f)),
        ("green|fir|moss|grass|fern|sedge|leaf|leaves|foliage|bush|tree|cattail|ivy|hedge", new Color(0.30f, 0.45f, 0.22f)),
        ("blue", new Color(0.25f, 0.40f, 0.75f)),
        ("glass|window", new Color(0.60f, 0.75f, 0.85f)),
        ("water|river|pond", new Color(0.30f, 0.50f, 0.70f)),
        ("light|glow|ember|flame|fire|lamp|emissive", new Color(1.00f, 0.85f, 0.50f)),
        ("earth|dirt|mud|soil|gravel|riverbed|sand|clay|ground|terrain", new Color(0.45f, 0.36f, 0.26f)),
        ("stone|rock|ashlar|concrete|masonry|cement|cobble|pave|slate|wall", new Color(0.56f, 0.54f, 0.50f)),
        ("yellow", new Color(0.90f, 0.78f, 0.20f)),
        ("dark", new Color(0.22f, 0.22f, 0.24f)),
    };

    /// <summary>A colour from the words in a material's name, or null.</summary>
    public static Color? FromName(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var (w, c) in Named)
            if (Regex.IsMatch(n, w)) return c;
        return null;
    }

    static readonly Regex NotColour = new(@"normal|_n$|_nrm|_orm|_arm|rough|metal|mask|_ao$|height|_h$|disp|_r$|_m$|opacity|alpha|emiss|noise|_mra|_rma", RegexOptions.IgnoreCase);
    static readonly Regex IsColour = new(@"colou?r|albedo|diffuse|basecolor|_d$|_bc$|_c$|_a$|_col$|palette", RegexOptions.IgnoreCase);

    /// <summary>The colour of a material (package path "/Plugin/Dir/M_X"), read from the pak `files`.</summary>
    public static Color Of(PakContent files, string materialPath, int depth = 0)
    {
        string name = materialPath[(materialPath.LastIndexOf('/') + 1)..];
        if (depth < 3 && files.Package(materialPath) is { } pkg)
        {
            var textures = pkg.Imports.Where(i => i.Class is "Texture2D" or "TextureCube" && files.Has(i.PackagePath))
                                      .Select(i => i.PackagePath).Distinct().ToList();
            var pick = textures.FirstOrDefault(t => IsColour.IsMatch(Short(t)) && !NotColour.IsMatch(Short(t)))
                       ?? textures.FirstOrDefault(t => !NotColour.IsMatch(Short(t)));
            if (pick != null && TextureColour(files, pick) is Color tc) return tc;
            // a material instance: its parent's colour
            foreach (var parent in pkg.Imports.Where(i => i.Class is "Material" or "MaterialInstanceConstant" && i.PackagePath != materialPath && files.Has(i.PackagePath)))
                if (Of(files, parent.PackagePath, depth + 1) is var pc && pc != Grey) return pc;
        }
        return FromName(name) ?? Grey;
    }

    static string Short(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>The 1 x 1 mip of a cooked texture (stored last in its .uexp: block data, then SizeX 1, SizeY 1, SizeZ 1).</summary>
    public static Color? TextureColour(PakContent files, string texturePath)
    {
        var d = files.Read(texturePath, ".uexp");
        if (d == null) return null;
        int f = IndexOf(d, "PF_"u8.ToArray(), 0);
        if (f < 0) return null;
        int fe = Array.IndexOf(d, (byte)0, f);
        string format = System.Text.Encoding.ASCII.GetString(d, f, fe - f);
        int bs = format switch
        {
            "PF_DXT1" or "PF_BC4" => 8, "PF_DXT5" or "PF_BC7" or "PF_DXT3" => 16, "PF_B8G8R8A8" or "PF_R8G8B8A8" => 4, "PF_G8" => 1,
            _ => 0,
        };
        if (bs == 0) return null;
        var ones = new byte[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
        int at = LastIndexOf(d, ones, Math.Max(0, d.Length - 400));
        if (at < bs) return null;
        int b = at - bs;
        return format switch
        {
            "PF_DXT1" => Dxt1(d, b),
            "PF_DXT5" or "PF_DXT3" => Dxt1(d, b + 8),
            "PF_BC7" => Bc7(d, b),
            "PF_BC4" => new Color(d[b] / 255f, d[b] / 255f, d[b] / 255f),
            "PF_B8G8R8A8" => new Color(d[b + 2] / 255f, d[b + 1] / 255f, d[b] / 255f),
            "PF_R8G8B8A8" => new Color(d[b] / 255f, d[b + 1] / 255f, d[b + 2] / 255f),
            "PF_G8" => new Color(d[b] / 255f, d[b] / 255f, d[b] / 255f),
            _ => null,
        };
    }

    static Color From565(ushort c) => new(((c >> 11) & 31) / 31f, ((c >> 5) & 63) / 63f, (c & 31) / 31f);

    /// <summary>The first texel of a BC1 block.</summary>
    static Color Dxt1(byte[] d, int b)
    {
        ushort a = BitConverter.ToUInt16(d, b), c = BitConverter.ToUInt16(d, b + 2);
        Color c0 = From565(a), c1 = From565(c);
        int idx = d[b + 4] & 3;
        return idx switch
        {
            0 => c0, 1 => c1,
            2 => a > c ? c0.Lerp(c1, 1 / 3f) : c0.Lerp(c1, 0.5f),
            _ => a > c ? c0.Lerp(c1, 2 / 3f) : Colors.Black,
        };
    }

    /// <summary>BC7: the endpoints' middle for the single-subset modes 4, 5 and 6 (the encoders' choice for a flat 1 x 1 mip).</summary>
    static Color? Bc7(byte[] d, int b)
    {
        ulong lo = BitConverter.ToUInt64(d, b);
        int bit = 0;
        uint Take(int n) { uint v = (uint)((lo >> bit) & ((1UL << n) - 1)); bit += n; return v; }
        int mode = 0;
        while (mode < 8 && Take(1) == 0) mode++;
        switch (mode)
        {
            case 6:
            {
                uint r0 = Take(7), r1 = Take(7), g0 = Take(7), g1 = Take(7), b0 = Take(7), b1 = Take(7);
                return new Color((r0 + r1) / 254f, (g0 + g1) / 254f, (b0 + b1) / 254f);
            }
            case 5:
            {
                Take(2);
                uint r0 = Take(7), r1 = Take(7), g0 = Take(7), g1 = Take(7), b0 = Take(7), b1 = Take(7);
                return new Color((r0 + r1) / 254f, (g0 + g1) / 254f, (b0 + b1) / 254f);
            }
            case 4:
            {
                Take(3);
                uint r0 = Take(5), r1 = Take(5), g0 = Take(5), g1 = Take(5), b0 = Take(5), b1 = Take(5);
                return new Color((r0 + r1) / 62f, (g0 + g1) / 62f, (b0 + b1) / 62f);
            }
            default: return null;
        }
    }

    static int IndexOf(byte[] d, byte[] pat, int from)
    {
        for (int i = from; i <= d.Length - pat.Length; i++)
        {
            int k = 0;
            while (k < pat.Length && d[i + k] == pat[k]) k++;
            if (k == pat.Length) return i;
        }
        return -1;
    }

    static int LastIndexOf(byte[] d, byte[] pat, int lowest)
    {
        for (int i = d.Length - pat.Length; i >= lowest; i--)
        {
            int k = 0;
            while (k < pat.Length && d[i + k] == pat[k]) k++;
            if (k == pat.Length) return i;
        }
        return -1;
    }
}
