using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// The small "Made with DrainSimMapEditor" badge stamped into the bottom-right corner of an exported thumbnail
/// (optional per level, see Finish level). Drawn by the editor itself: a drain-grate logo and two lines of text.
/// </summary>
public static class Badge
{
    public const string Line1 = "Made with DrainSimMapEditor", Line2 = "Map editor by Sejiko";   // credits the tool, not the map
    static Image _cached;

    /// <summary>The badge as an RGBA image for a 1920 x 1080 picture (rendered once, then cached).</summary>
    public static async Task<Image> Render(Node host)
    {
        if (_cached != null) return _cached;
        var art = new BadgeArt();
        var vp = new SubViewport { TransparentBg = true, Size = art.Measure(), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        vp.AddChild(art);
        art.Size = vp.Size;
        host.AddChild(vp);
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        _cached = vp.GetTexture().GetImage();
        _cached.Convert(Image.Format.Rgba8);
        vp.QueueFree();
        return _cached;
    }

    /// <summary>A copy of the picture with the badge in its bottom-right corner (sized for its width).</summary>
    public static Image Stamp(Image picture, Image badge)
    {
        var img = (Image)picture.Duplicate();
        img.Convert(Image.Format.Rgba8);
        var b = badge;
        float scale = img.GetWidth() / 1920f;
        if (Mathf.Abs(scale - 1) > 0.01f)
        {
            b = (Image)badge.Duplicate();
            b.Resize(Mathf.Max(1, (int)(badge.GetWidth() * scale)), Mathf.Max(1, (int)(badge.GetHeight() * scale)), Image.Interpolation.Lanczos);
        }
        int margin = (int)(28 * scale);
        var at = new Vector2I(img.GetWidth() - b.GetWidth() - margin, img.GetHeight() - b.GetHeight() - margin);
        img.BlendRect(b, new Rect2I(0, 0, b.GetWidth(), b.GetHeight()), at);
        img.Convert(Image.Format.Rgb8);
        return img;
    }
}

/// <summary>Draws the badge: dark translucent pill, blue drain-grate logo, two text lines.</summary>
public partial class BadgeArt : Control
{
    const int Pad = 12, Icon = 52, Size1 = 22, Size2 = 17;

    Font F => ThemeDB.FallbackFont;

    public Vector2I Measure()
    {
        float w = Mathf.Max(F.GetStringSize(Badge.Line1, HorizontalAlignment.Left, -1, Size1).X,
                            F.GetStringSize(Badge.Line2, HorizontalAlignment.Left, -1, Size2).X);
        return new Vector2I((int)(Pad + Icon + 14 + w + Pad + 6), Pad * 2 + Icon);
    }

    public override void _Draw()
    {
        var size = Size;
        DrawStyleBox(UiTheme.Box(UiTheme.Background with { A = 0.74f }, UiTheme.Border with { A = 0.8f }, 14, 1), new Rect2(Vector2.Zero, size));

        // logo: a round drain with a grate, on a blue tile
        var tile = new Rect2(Pad, Pad, Icon, Icon);
        DrawStyleBox(UiTheme.Box(UiTheme.Accent, null, 11), tile);
        var c = tile.GetCenter();
        DrawArc(c, 18, 0, Mathf.Tau, 48, Colors.White, 3.5f, true);
        for (int i = -1; i <= 1; i++)
        {
            float x = c.X + i * 8;
            float h = i == 0 ? 11 : 8.5f;
            DrawLine(new Vector2(x, c.Y - h), new Vector2(x, c.Y + h), Colors.White, 3.5f, true);
        }

        float tx = Pad + Icon + 14;
        DrawString(F, new Vector2(tx, Pad + 24), Badge.Line1, HorizontalAlignment.Left, -1, Size1, Colors.White);
        DrawString(F, new Vector2(tx, Pad + 47), Badge.Line2, HorizontalAlignment.Left, -1, Size2, UiTheme.Muted);
    }
}
