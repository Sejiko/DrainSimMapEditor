using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// How the paint materials (Prefabs.Materials) look on building pieces: CC0 textures from Poly Haven
/// (assets/textures, credits in CREDITS.md) projected from all sides (triplanar, in world space, so tiles keep their
/// size on any box), resembling the game's materials. White / Grey / Black / Light blue: one plaster texture brought
/// to their colour. Metal: smooth shiny steel, no texture.
/// </summary>
public static class PaintMaterials
{
    record Set(Texture2D Albedo, Texture2D Normal, Texture2D Rough, Color Mean);
    static readonly Dictionary<string, Set> _sets = new();

    /// <summary>Metres one texture tile covers, per texture.</summary>
    static readonly Dictionary<string, float> Tile = new() { ["concrete"] = 1.5f, ["cement"] = 1.5f, ["rock"] = 3f, ["soil"] = 2f, ["grass"] = 2.5f, ["painted"] = 2f };

    /// <summary>Textures shown calmer (less contrast and bump): the owner found them too rough.</summary>
    static readonly HashSet<string> Calm = new() { "concrete", "cement" };

    static string TextureOf(string material) => material switch
    {
        "concrete" or "cement" or "rock" or "soil" or "grass" => material,
        "white" or "grey" or "black" or "lightblue" => "painted",
        _ => null,
    };

    static Set Load(string name)
    {
        if (_sets.TryGetValue(name, out var s)) return s;
        Texture2D Tex(string file, bool srgbMean, out Color mean)
        {
            mean = Colors.White;
            string path = ProjectSettings.GlobalizePath($"res://assets/textures/{name}/{file}.jpg");
            if (!System.IO.File.Exists(path)) return null;
            var img = Image.LoadFromFile(path);
            if (srgbMean && name == "painted")
            {   // the tinted base: grey, its average lifted to 0.8 with the contrast kept, so any colour keeps the plaster's pattern
                var sm = (Image)img.Duplicate(); sm.Resize(1, 1, Image.Interpolation.Cubic); float avg = sm.GetPixel(0, 0).Luminance;
                img.Convert(Image.Format.Rgb8);
                for (int y = 0; y < img.GetHeight(); y++)
                for (int x = 0; x < img.GetWidth(); x++)
                {
                    float l = img.GetPixel(x, y).Luminance;
                    float v = Mathf.Clamp(0.8f + (l - avg) * 1.4f, 0, 1);
                    img.SetPixel(x, y, new Color(v, v, v));
                }
            }
            if (srgbMean && Calm.Contains(name))
            {   // smoother look: the albedo's contrast halved around its average colour
                var sm = (Image)img.Duplicate(); sm.Resize(1, 1, Image.Interpolation.Cubic); var avg = sm.GetPixel(0, 0);
                img.Convert(Image.Format.Rgb8);
                for (int y = 0; y < img.GetHeight(); y++)
                for (int x = 0; x < img.GetWidth(); x++)
                    img.SetPixel(x, y, avg.Lerp(img.GetPixel(x, y), 0.5f));
            }
            if (srgbMean)
            {   // the texture's average colour: tinted textures are scaled so their average lands on the wanted colour
                var small = (Image)img.Duplicate(); small.Resize(1, 1, Image.Interpolation.Cubic); mean = small.GetPixel(0, 0);
            }
            img.GenerateMipmaps();
            return ImageTexture.CreateFromImage(img);
        }
        var a = Tex("albedo", true, out var m);
        s = a == null ? null : new Set(a, Tex("normal", false, out _), Tex("roughness", false, out _), m);
        if (OS.HasEnvironment("DSME_MODEL_DEBUG")) GD.Print($"[paint] {name} mean {m}");
        _sets[name] = s;
        return s;
    }

    /// <summary>A material for a building piece painted `material` with the colour `color` (Prefabs.Material), or null
    /// to keep the plain colour.</summary>
    /// <summary>Shared: one material per paint and colour (callers must not change it).</summary>
    public static StandardMaterial3D Make(string material, Color color)
    {
        var key = (material, color);
        if (!_made.TryGetValue(key, out var made)) _made[key] = made = Create(material, color);
        return made;
    }
    static readonly System.Collections.Generic.Dictionary<(string, Color), StandardMaterial3D> _made = new();

    static StandardMaterial3D Create(string material, Color color)
    {
        if (material == "metal")
            return new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.80f, 0.83f), Metallic = 1f, Roughness = 0.22f, MetallicSpecular = 0.6f };
        if (TextureOf(material) is not string name || Load(name) is not Set set) return null;
        var m = new StandardMaterial3D
        {
            AlbedoTexture = set.Albedo, RoughnessTexture = set.Rough, Roughness = 1f,
            NormalEnabled = set.Normal != null, NormalTexture = set.Normal, NormalScale = Calm.Contains(name) ? 0.3f : 0.8f,
            Uv1Triplanar = true, Uv1WorldTriplanar = true, Uv1TriplanarSharpness = 4f,
            Uv1Scale = Vector3.One / Tile.GetValueOrDefault(name, 2f),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        // painted colours: the plaster texture's grey scaled onto the wanted colour (its pattern stays)
        if (name == "painted")
        {
            var mean = set.Mean;
            m.AlbedoColor = new Color(Mathf.Min(color.R / Mathf.Max(mean.R, 0.05f), 4f), Mathf.Min(color.G / Mathf.Max(mean.G, 0.05f), 4f),
                                      Mathf.Min(color.B / Mathf.Max(mean.B, 0.05f), 4f));
            m.RoughnessTexture = null; m.Roughness = 0.8f;
        }
        if (material == "lightblue")
        {   // shines like a neon sign in game: lit from inside, with the editor's soft glow (Environment glow) around it
            m.EmissionEnabled = true; m.Emission = new Color(0.55f, 1f, 0.98f); m.EmissionEnergyMultiplier = 1.15f;   // near-white cyan like the game
        }
        return m;
    }
}
