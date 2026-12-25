using System.Collections.Generic;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Drawn icon for a prefab: a small shaded picture of its shape in its colour.</summary>
public partial class PrefabIcon : Control
{
    public Prefab Prefab;
    public PrefabIcon(Prefab p, float size = 44) { Prefab = p; CustomMinimumSize = new Vector2(size, size); MouseFilter = MouseFilterEnum.Ignore; }

    public override void _EnterTree() => Paks.PakIcons.Rendered += QueueRedraw;
    public override void _ExitTree() => Paks.PakIcons.Rendered -= QueueRedraw;

    /// <summary>A material of its own ("": the piece's normal one); null: the one chosen for new pieces.</summary>
    public string Material_;
    public override void _Draw() => DrawPrefab(this, new Rect2(Vector2.Zero, Size), Prefab, Material_);

    /// <summary>Material for new building pieces (prefab menu / paint tool): building-piece icons show its colour.</summary>
    public static string PlaceMaterial;

    /// <summary>Draw a prefab picture into a rectangle of any control.</summary>
    public static void DrawPrefab(CanvasItem ci, Rect2 r, Prefab p, string material = null)
    {
        DrawPicture(ci, r, p, material == null ? PlaceMaterial : material == "" ? null : material);
        if (p?.NotInGame != null)
        {   // not supported by the game: a red X over the picture
            float k = Mathf.Min(r.Size.X, r.Size.Y) * 0.22f, w = Mathf.Max(2f, k * 0.28f);
            var c = r.GetCenter(); var red = new Color(0.9f, 0.2f, 0.2f, 0.95f);
            ci.DrawLine(c + new Vector2(-k, -k), c + new Vector2(k, k), red, w, true);
            ci.DrawLine(c + new Vector2(-k, k), c + new Vector2(k, -k), red, w, true);
        }
    }

    static readonly Dictionary<string, Texture2D> _icons = new();

    /// <summary>The rendered icon of a prefab (assets/icons/&lt;id&gt;.png), or null.</summary>
    static Texture2D Icon(Prefab p)
    {
        if (p.Kind == PrefabKind.Pak) return Paks.PakIcons.Get(p);   // rendered on first use, kept in the pak cache
        if (_icons.TryGetValue(p.Id, out var t)) return t;
        string file = LooseFiles.Path($"res://assets/icons/{p.Id}.png");
        if (System.IO.File.Exists(file) && Image.LoadFromFile(file) is Image img) { img.GenerateMipmaps(); t = ImageTexture.CreateFromImage(img); }
        return _icons[p.Id] = t;
    }

    static void DrawPicture(CanvasItem ci, Rect2 r, Prefab p, string mat)
    {
        var bg = UiTheme.Box(new Color("#16364A"), UiTheme.Border, 7);
        ci.DrawStyleBox(bg, r);
        if (p == null) return;
        if (Icon(p) is Texture2D tex)
        {   // a render of the editor's look (EditorScreen.Icons, assets/icons)
            var inner = r.Grow(-Mathf.Min(r.Size.X, r.Size.Y) * 0.06f);
            ci.DrawTextureRect(tex, inner, false);
            if (p.Kind == PrefabKind.Mesh && mat != null)
            {   // round 3, 22: the same picture in every material, the chosen one as a dot in the corner
                float d = Mathf.Max(5, Mathf.Min(r.Size.X, r.Size.Y) * 0.1f);
                var at = r.End - new Vector2(d + 4, d + 4);
                ci.DrawCircle(at, d + 1.5f, new Color(1, 1, 1, 0.9f), true, -1, true);
                ci.DrawCircle(at, d, Prefabs.Material(mat).Color, true, -1, true);
            }
            return;
        }
        var c = p.Kind == PrefabKind.Mesh && mat != null ? Prefabs.Material(mat).Color : Prefabs.ColorOf(p);
        var light = c.Lightened(0.25f);
        var dark = c.Darkened(0.35f);
        var line = new Color(0, 0, 0, 0.35f);
        var m = r.GetCenter() + new Vector2(0, r.Size.Y * 0.06f);
        float u = Mathf.Min(r.Size.X, r.Size.Y) * 0.32f;

        // a little ground shadow under everything
        DrawEllipse(ci, m + new Vector2(0, u * 0.95f), u * 1.1f, u * 0.22f, new Color(0, 0, 0, 0.25f));
        if (PrefabPictures.Draw(ci, p, m, u, c)) return;

        void Cube(Vector2 at, float w, float h, float d)   // simple cabinet projection: front, top, side
        {
            var front = new Rect2(at.X - w / 2 - d / 4, at.Y - h / 2 + d / 4, w, h);
            var o = new Vector2(d / 2, -d / 2);
            ci.DrawColoredPolygon(new[] { front.Position, front.Position + o, front.Position + new Vector2(w, 0) + o, front.Position + new Vector2(w, 0) }, light);
            ci.DrawColoredPolygon(new[] { front.Position + new Vector2(w, 0), front.Position + new Vector2(w, 0) + o, front.End + o, front.End }, dark);
            ci.DrawRect(front, c);
            ci.DrawRect(front, line, false, 1);
        }
        void Cylinder(Vector2 at, float rad, float h, Color col)
        {
            var top = at - new Vector2(0, h / 2);
            ci.DrawRect(new Rect2(at.X - rad, top.Y, rad * 2, h), col);
            DrawEllipse(ci, at + new Vector2(0, h / 2), rad, rad * 0.35f, col.Darkened(0.2f));
            ci.DrawRect(new Rect2(at.X - rad * 0.55f, top.Y, rad * 0.25f, h), col.Lightened(0.18f));
            DrawEllipse(ci, top, rad, rad * 0.35f, col.Lightened(0.3f));
        }
        void Ball(Vector2 at, float rad, Color col)
        {
            ci.DrawCircle(at, rad, col.Darkened(0.15f));
            ci.DrawCircle(at - new Vector2(rad * 0.15f, rad * 0.15f), rad * 0.8f, col);
            ci.DrawCircle(at - new Vector2(rad * 0.35f, rad * 0.35f), rad * 0.25f, col.Lightened(0.45f));
        }
        void Cone(Vector2 at, float rad, float h, Color col)
        {
            ci.DrawColoredPolygon(new[] { at + new Vector2(0, -h / 2), at + new Vector2(rad, h / 2), at + new Vector2(-rad, h / 2) }, col);
            ci.DrawColoredPolygon(new[] { at + new Vector2(0, -h / 2), at + new Vector2(rad * 0.1f, h / 2), at + new Vector2(-rad * 0.45f, h / 2) }, col.Lightened(0.2f));
        }

        switch (p.Shape)
        {
            case PrefabShape.Box:
            {
                float l = p.Size.X, h = p.Size.Z, k = u * 1.5f / Mathf.Max(l, h);
                Cube(m, Mathf.Max(l * k, 4), Mathf.Max(h * k, 4), u * 0.6f);
                if (Slabs.IsOpening(p.Id))   // the hole
                    foreach (bool win in new[] { p.Id == "wall_window" })
                        ci.DrawRect(new Rect2(m.X - u * 0.15f - (win ? 37 : 52) * k, m.Y + u * 0.15f + h * k / 2 - (win ? 275 : 210) * k, (win ? 75 : 105) * k, (win ? 185 : 210) * k), new Color("#16364A"));
                break;
            }
            case PrefabShape.Cylinder:
            {
                float k = u * 1.6f / Mathf.Max(p.Size.X, p.Size.Z);
                Cylinder(m, Mathf.Max(p.Size.X * k / 2, u * 0.25f), Mathf.Max(p.Size.Z * k, u * 0.5f), c);
                break;
            }
            case PrefabShape.Pipe:
                Cylinder(m + new Vector2(0, u * 0.2f), u * 0.5f, u * 1.0f, c);
                DrawEllipse(ci, m + new Vector2(0, u * 0.2f - u * 0.5f), u * 0.3f, u * 0.1f, dark);
                break;
            case PrefabShape.Sphere: Ball(m, u * 0.95f, c); break;
            case PrefabShape.Zone:
                ci.DrawRect(new Rect2(m - new Vector2(u, u * 0.8f), new Vector2(u * 2, u * 1.6f)), c with { A = 0.3f });
                ci.DrawRect(new Rect2(m - new Vector2(u, u * 0.8f), new Vector2(u * 2, u * 1.6f)), c, false, 2.5f);
                if (ZoneSymbols.Get(p.Id) is { } sign) ci.DrawTextureRect(sign, new Rect2(m - new Vector2(u * 0.75f, u * 0.75f), new Vector2(u * 1.5f, u * 1.5f)), false);
                else ci.DrawDashedLine(m - new Vector2(u, u * 0.8f), m + new Vector2(u, u * 0.8f), c, 1.5f, 4);
                break;
            case PrefabShape.Glow:
                ci.DrawCircle(m, u * 1.05f, c with { A = 0.25f });
                ci.DrawCircle(m, u * 0.7f, c with { A = 0.55f });
                ci.DrawCircle(m, u * 0.35f, Colors.White with { A = 0.9f });
                break;
            case PrefabShape.Cone:
                Cone(m, u * 0.75f, u * 1.7f, c);
                ci.DrawRect(new Rect2(m.X - u * 0.9f, m.Y + u * 0.85f, u * 1.8f, u * 0.15f), dark);
                break;
            case PrefabShape.Spot:
                ci.DrawColoredPolygon(new[] { m + new Vector2(-u * 0.3f, -u * 0.3f), m + new Vector2(u * 1.1f, -u * 0.9f), m + new Vector2(u * 1.1f, u * 0.9f), m + new Vector2(-u * 0.3f, u * 0.3f) }, c with { A = 0.35f });
                ci.DrawRect(new Rect2(m.X - u * 0.9f, m.Y - u * 0.4f, u * 0.65f, u * 0.8f), dark);
                ci.DrawRect(new Rect2(m.X - u * 0.3f, m.Y - u * 0.3f, u * 0.12f, u * 0.6f), c);
                break;
            case PrefabShape.Tree:
                ci.DrawRect(new Rect2(m.X - u * 0.12f, m.Y, u * 0.24f, u * 0.95f), new Color(0.40f, 0.30f, 0.20f));
                Ball(m - new Vector2(0, u * 0.35f), u * 0.85f, c);
                break;
            case PrefabShape.Fir:
                ci.DrawRect(new Rect2(m.X - u * 0.1f, m.Y + u * 0.55f, u * 0.2f, u * 0.4f), new Color(0.38f, 0.28f, 0.18f));
                Cone(m - new Vector2(0, u * 0.2f), u * 0.8f, u * 1.5f, c);
                break;
            case PrefabShape.Steps:
                for (int i = 0; i < 4; i++)
                    Cube(new Vector2(m.X - u * 0.75f + i * u * 0.5f, m.Y + u * 0.7f - i * u * 0.22f), u * 0.5f, u * 0.45f * (i + 1) * 0.9f, u * 0.45f);
                break;
            case PrefabShape.Lamp:
                ci.DrawRect(new Rect2(m.X - u * 0.08f, m.Y - u * 1.0f, u * 0.16f, u * 1.95f), dark);
                ci.DrawRect(new Rect2(m.X - u * 0.08f, m.Y - u * 1.05f, u * 0.75f, u * 0.2f), dark);
                ci.DrawCircle(m + new Vector2(u * 0.55f, -u * 0.78f), u * 0.22f, new Color(1f, 0.92f, 0.6f));
                break;
            case PrefabShape.Capsule:   // a person
                ci.DrawCircle(m - new Vector2(0, u * 0.75f), u * 0.32f, light);
                ci.DrawColoredPolygon(new[] { m + new Vector2(-u * 0.5f, u * 0.95f), m + new Vector2(-u * 0.45f, -u * 0.3f), m + new Vector2(u * 0.45f, -u * 0.3f), m + new Vector2(u * 0.5f, u * 0.95f) }, c);
                break;
            case PrefabShape.Truck:
                Cube(m + new Vector2(-u * 0.3f, -u * 0.05f), u * 1.3f, u * 0.95f, u * 0.5f);
                ci.DrawRect(new Rect2(m.X + u * 0.45f, m.Y - u * 0.15f, u * 0.6f, u * 0.75f), dark);
                ci.DrawRect(new Rect2(m.X + u * 0.6f, m.Y - u * 0.05f, u * 0.35f, u * 0.25f), new Color(0.7f, 0.85f, 0.95f));
                foreach (float wx in new[] { -u * 0.7f, u * 0.65f })
                {
                    ci.DrawCircle(m + new Vector2(wx, u * 0.62f), u * 0.24f, new Color(0.08f, 0.08f, 0.08f));
                    ci.DrawCircle(m + new Vector2(wx, u * 0.62f), u * 0.1f, new Color(0.5f, 0.5f, 0.5f));
                }
                break;
            case PrefabShape.Dirt:
                if (p.Kind == PrefabKind.DirtColumn)
                {
                    for (int i = 0; i < 3; i++) Cube(new Vector2(m.X - u * 0.6f + i * u * 0.6f, m.Y), u * 0.5f, u * 1.6f, u * 0.4f);
                }
                else
                {
                    ci.DrawColoredPolygon(new[] { m + new Vector2(-u * 1.2f, u * 0.8f), m + new Vector2(-u * 0.6f, -u * 0.2f), m + new Vector2(u * 0.1f, -u * 0.45f), m + new Vector2(u * 0.8f, -u * 0.1f), m + new Vector2(u * 1.2f, u * 0.8f) }, c);
                    ci.DrawColoredPolygon(new[] { m + new Vector2(-u * 0.6f, -u * 0.2f), m + new Vector2(u * 0.1f, -u * 0.45f), m + new Vector2(u * 0.3f, -u * 0.05f), m + new Vector2(-u * 0.4f, u * 0.1f) }, light);
                }
                break;
        }
    }

    public static void DrawEllipse(CanvasItem ci, Vector2 c, float rx, float ry, Color col)
    {
        var pts = new Vector2[24];
        for (int i = 0; i < pts.Length; i++)
        {
            float a = i * Mathf.Tau / pts.Length;
            pts[i] = c + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
        }
        ci.DrawColoredPolygon(pts, col);
    }
}
