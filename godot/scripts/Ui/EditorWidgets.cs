using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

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

    static readonly System.Collections.Generic.Dictionary<string, Texture2D> _icons = new();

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

/// <summary>Radial toolbelt: shown while Q is held. Mouse movement points from the middle; the slot it points at lights up, and letting go of Q (or a click) picks it. The circle in the middle is "no choice".</summary>
public partial class ToolWheel : Control
{
    public readonly List<(string Name, string Hint)> Items = new();
    public int Hovered = -1;
    public Func<string, bool> IsOn;   // for toggles (snap)
    /// <summary>The key that holds this ring open (shown in its help line).</summary>
    public string Key = "Q";
    Vector2 _dir;   // the cursor, in mouse pixels from the middle (at most Reach)
    const float Radius = 200, Slot = 50, Reach = 120, DeadZone = 30;   // DeadZone: the no-choice circle, in mouse pixels
    const float RingScale = Radius / Reach;   // mouse pixels to ring pixels: the cursor reaches the slot centres

    public ToolWheel() { MouseFilter = MouseFilterEnum.Ignore; Visible = false; }

    /// <summary>Opens on top of the HUD (it was added before the key panel and drew under it: Select / Move / Rotate were
    /// hidden), with the rest of the screen dimmed.</summary>
    public void Open() { _dir = Vector2.Zero; Hovered = -1; Visible = true; MoveToFront(); QueueRedraw(); }



    public void Feed(Vector2 relative)
    {
        _dir += relative;
        if (_dir.Length() > Reach) _dir = _dir.Normalized() * Reach;
        int n = Items.Count;
        if (_dir.Length() < DeadZone) Hovered = -1;
        else
        {
            float a = Mathf.PosMod(Mathf.Atan2(_dir.Y, _dir.X) + Mathf.Pi / 2 + Mathf.Pi / n, Mathf.Tau);
            Hovered = (int)(a / (Mathf.Tau / n)) % n;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2;
        DrawRect(new Rect2(Vector2.Zero, Size), UiTheme.Background with { A = 0.45f });   // dims the panels behind the ring
        DrawCircle(c, Radius + 62, UiTheme.Background with { A = 0.8f });
        DrawArc(c, Radius + 62, 0, Mathf.Tau, 96, UiTheme.Border, 2, true);
        var font = ThemeDB.FallbackFont;
        int n = Items.Count;
        // the no-choice circle: letting go here changes nothing
        bool inside = Hovered < 0;
        float rIn = DeadZone * RingScale;
        for (int i = 0; i < n; i++)
        {
            float a = -Mathf.Pi / 2 + i * Mathf.Tau / n;
            var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            bool hot = i == Hovered;
            string name = Items[i].Name;
            bool on = IsOn?.Invoke(name) ?? false;
            DrawCircle(p, Slot, hot ? UiTheme.Accent : UiTheme.Panel);
            DrawArc(p, Slot, 0, Mathf.Tau, 48, hot ? UiTheme.Hover : on ? UiTheme.Ok : UiTheme.Border, on ? 3 : 2, true);
            var ink = hot ? UiTheme.Background : UiTheme.Text;
            ToolGlyph(this, name, p - new Vector2(0, 10), 15, ink);
            var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 16);
            DrawString(font, p + new Vector2(-sz.X / 2, 28), name, HorizontalAlignment.Left, -1, 16, ink);
        }
        // the pointing line: from the middle towards the slot pointed at (the no-choice zone is not drawn)
        if (_dir.Length() > 4)
        {
            var d = _dir.Normalized();
            DrawLine(c, c + d * (DeadZone * RingScale + 45), UiTheme.Accent with { A = inside ? 0.5f : 0.85f }, 4, true);   // from the middle, fixed length
        }
        // the tool's hint (or the help) below the circle
        string mid = Hovered >= 0 ? Items[Hovered].Hint : $"Point at one, then let go of {Key}\nor {(Keys.Changed(Act.Use) ? "press " + Keys.Name(Act.Use) : "click")} ({(Keys.Changed(Act.Cancel) ? Keys.Name(Act.Cancel) : "right click")}: cancel)";
        var lines = mid.Split('\n');
        for (int l = 0; l < lines.Length; l++)
        {
            var ms = font.GetStringSize(lines[l], HorizontalAlignment.Left, -1, 16);
            DrawString(font, c + new Vector2(-ms.X / 2, rIn - 14 + l * 19), lines[l], HorizontalAlignment.Left, -1, 16, UiTheme.Muted);
        }
    }

    static Vector2[] Drop(Vector2 c, float s)
    {
        var pts = new List<Vector2> { c + new Vector2(0, -1f) * s };
        for (int i = 0; i <= 16; i++)
        {
            float a = Mathf.Pi * (-0.15f + 1.3f * i / 16f);   // the round bottom
            pts.Add(c + new Vector2(Mathf.Cos(a) * 0.62f, 0.28f + Mathf.Sin(a) * 0.62f) * s);
        }
        return pts.ToArray();
    }

    /// <summary>Line-drawn tool symbols.</summary>
    public static void ToolGlyph(CanvasItem ci, string tool, Vector2 c, float s, Color ink)
    {
        void L(Vector2 a, Vector2 b) => ci.DrawLine(c + a * s, c + b * s, ink, 2.5f, true);
        void Arrow(Vector2 from, Vector2 to)
        {
            L(from, to);
            var d = (to - from).Normalized(); var n = new Vector2(-d.Y, d.X);
            L(to, to - d * 0.4f + n * 0.3f); L(to, to - d * 0.4f - n * 0.3f);
        }
        switch (tool)
        {
            case "Select":
                ci.DrawColoredPolygon(new[] { c + new Vector2(-0.5f, -0.9f) * s, c + new Vector2(0.6f, 0.2f) * s, c + new Vector2(0.05f, 0.25f) * s, c + new Vector2(-0.2f, 0.9f) * s }, ink);
                break;
            case "Move":
                Arrow(Vector2.Zero, new Vector2(1, 0)); Arrow(Vector2.Zero, new Vector2(-1, 0)); Arrow(Vector2.Zero, new Vector2(0, 1)); Arrow(Vector2.Zero, new Vector2(0, -1));
                break;
            case "Rotate":
                ci.DrawArc(c, s * 0.8f, -2.6f, 1.9f, 24, ink, 2.5f, true);
                var e = c + new Vector2(Mathf.Cos(1.9f), Mathf.Sin(1.9f)) * s * 0.8f;
                ci.DrawLine(e, e + new Vector2(0.45f, -0.05f) * s, ink, 2.5f, true);
                ci.DrawLine(e, e + new Vector2(0.05f, -0.45f) * s, ink, 2.5f, true);
                break;
            case "Scale":
                ci.DrawRect(new Rect2(c + new Vector2(-0.9f, -0.1f) * s, new Vector2(1, 1) * s), ink, false, 2.5f);
                Arrow(new Vector2(-0.2f, 0.2f), new Vector2(0.9f, -0.9f));
                break;
            case "Dirt":
                ci.DrawColoredPolygon(new[] { c + new Vector2(-1, 0.7f) * s, c + new Vector2(-0.4f, -0.3f) * s, c + new Vector2(0.2f, -0.5f) * s, c + new Vector2(1, 0.7f) * s }, ink);
                break;
            case "Duplicate":
                ci.DrawRect(new Rect2(c + new Vector2(-0.9f, -0.4f) * s, new Vector2(1.1f, 1.1f) * s), ink, false, 2.5f);
                ci.DrawRect(new Rect2(c + new Vector2(-0.3f, -0.9f) * s, new Vector2(1.1f, 1.1f) * s), ink, false, 2.5f);
                break;
            case "Delete":
                L(new Vector2(-0.7f, -0.6f), new Vector2(0.7f, -0.6f)); L(new Vector2(-0.2f, -0.85f), new Vector2(0.2f, -0.85f));
                L(new Vector2(-0.55f, -0.5f), new Vector2(-0.4f, 0.9f)); L(new Vector2(0.55f, -0.5f), new Vector2(0.4f, 0.9f)); L(new Vector2(-0.4f, 0.9f), new Vector2(0.4f, 0.9f));
                break;
            case "Snap":
                for (int i = -1; i <= 1; i++) { L(new Vector2(i * 0.6f, -0.9f), new Vector2(i * 0.6f, 0.9f)); L(new Vector2(-0.9f, i * 0.6f), new Vector2(0.9f, i * 0.6f)); }
                break;
            case "Water":
                ci.DrawColoredPolygon(Drop(c, s), ink);
                break;
            case "Paint":   // a paint roller
                ci.DrawRect(new Rect2(c + new Vector2(-0.9f, -0.9f) * s, new Vector2(1.5f, 0.6f) * s), ink);
                L(new Vector2(0.6f, -0.6f), new Vector2(0.9f, -0.6f)); L(new Vector2(0.9f, -0.6f), new Vector2(0.9f, -0.05f));
                L(new Vector2(0.9f, -0.05f), new Vector2(-0.1f, -0.05f)); L(new Vector2(-0.1f, -0.05f), new Vector2(-0.1f, 0.9f));
                break;
        }
    }
}

/// <summary>The current tool in the top panel: its symbol, or the prefab in hand while placing.</summary>
public partial class ToolIcon : Control
{
    string _tool;
    Prefab _prefab;
    public string Mat;   // see PrefabIcon.Material_
    public ToolIcon() { MouseFilter = MouseFilterEnum.Ignore; }
    public void Set(string tool, Prefab prefab) { _tool = tool; _prefab = prefab; QueueRedraw(); }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        if (_prefab != null) { PrefabIcon.DrawPrefab(this, r, _prefab, Mat); return; }
        DrawStyleBox(UiTheme.Box(UiTheme.Accent, UiTheme.Accent, 8), r);
        if (_tool != null) ToolWheel.ToolGlyph(this, _tool, r.GetCenter(), Size.X * 0.3f, UiTheme.Background);
    }
}

/// <summary>Flying (wings) or walking (a boot) badge in the top panel.</summary>
public partial class ModeIcon : Control
{
    public bool Walking;
    public ModeIcon() { MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        var c = r.GetCenter();
        float u = Size.X / 2;
        DrawCircle(c, u, Walking ? UiTheme.Ok : UiTheme.Accent);
        var ink = UiTheme.Background;
        if (Walking)
        {   // a boot: shaft and sole
            DrawRect(new Rect2(c + new Vector2(-0.35f, -0.6f) * u, new Vector2(0.45f, 0.85f) * u), ink);
            DrawRect(new Rect2(c + new Vector2(-0.35f, 0.15f) * u, new Vector2(0.95f, 0.38f) * u), ink);
        }
        else
        {   // a paper plane
            DrawColoredPolygon(new[] { c + new Vector2(-0.7f, 0.05f) * u, c + new Vector2(0.7f, -0.55f) * u, c + new Vector2(-0.1f, 0.15f) * u }, ink);
            DrawColoredPolygon(new[] { c + new Vector2(-0.1f, 0.15f) * u, c + new Vector2(0.7f, -0.55f) * u, c + new Vector2(0.1f, 0.65f) * u }, ink.Lightened(0.25f));
        }
    }
}

/// <summary>Bottom-centre hotbar: nine prefab slots (keys 1-9).</summary>
public partial class Hotbar : HBoxContainer
{
    readonly HotbarSlot[] _slots = new HotbarSlot[9];
    public string[] Ids = new string[9];
    /// <summary>Each slot's own material ("": the piece's normal one); choosing another in Tab does not change it (playtest 1).</summary>
    public string[] Mats = System.Linq.Enumerable.Repeat("", 9).ToArray();
    public int Active = -1;

    public Hotbar()
    {
        AddThemeConstantOverride("separation", 6);
        MouseFilter = MouseFilterEnum.Ignore;
        for (int i = 0; i < 9; i++) { _slots[i] = new HotbarSlot { Number = i + 1 }; AddChild(_slots[i]); }
    }

    public void Refresh()
    {
        for (int i = 0; i < 9; i++)
        {
            _slots[i].Prefab = Prefabs.Get(Ids[i] ?? ""); _slots[i].Mat = Mats[i] ?? "";
            _slots[i].Active = i == Active;
            _slots[i].QueueRedraw();
        }
    }
}

public partial class HotbarSlot : Control
{
    public int Number;
    public Prefab Prefab;
    public string Mat = "";
    public bool Active;
    public HotbarSlot() { CustomMinimumSize = new Vector2(76, 88); MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        DrawStyleBox(UiTheme.Box(UiTheme.Background with { A = 0.85f }, Active ? UiTheme.Accent : UiTheme.Border, 9, Active ? 3 : 1), r);
        PrefabIcon.DrawPrefab(this, new Rect2(9, 6, Size.X - 18, Size.X - 22), Prefab, Mat);
        var font = ThemeDB.FallbackFont;
        var slot = Act.Slot1 + (Number - 1);
        DrawString(font, new Vector2(6, 16), Keys.Changed(slot) ? Keys.Name(slot, true) : Number.ToString(), HorizontalAlignment.Left, Size.X - 10, 14, Active ? UiTheme.Hover : UiTheme.Muted);
        string name = ShortName(font, Prefab, Size.X - 8);
        var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 13);
        DrawString(font, new Vector2((Size.X - sz.X) / 2, Size.Y - 7), name, HorizontalAlignment.Left, -1, 13, Active ? UiTheme.Text : UiTheme.Muted);
    }

    static readonly Dictionary<string, string> Shorts = new()
    {
        ["cone"] = "Cone", ["wall_door"] = "Door wall", ["wall_window"] = "Window", ["road_closed"] = "Sign", ["standing_water"] = "Water", ["player_start"] = "Player", ["truck_spawn"] = "Truck",
        ["drainsim_street_light"] = "Street light", ["construction_light"] = "Mast light", ["inflatable_barrier"] = "Barrier",
        ["water_vacuum"] = "Vacuum", ["water_source"] = "Source", ["clogged_drain"] = "Clogged", ["broken_pipe"] = "Leak", ["flood_inflow"] = "Inflow",
    };

    /// <summary>The prefab's name when it fits the slot, else a known short name, else its first word.</summary>
    public static string ShortName(Font font, Prefab p, float width)
    {
        if (p == null) return "";
        bool Fits(string t) => font.GetStringSize(t, HorizontalAlignment.Left, -1, 13).X <= width;
        if (Shorts.TryGetValue(p.Id, out var pick) && p.Id == "water_source") return pick;   // two "Water ..." slots side by side
        if (Fits(p.Name)) return p.Name;
        if (Shorts.TryGetValue(p.Id, out var s) && Fits(s)) return s;
        return p.Name.Split(' ', ',')[0];
    }
}

/// <summary>Tab menu (bigger, a grid of tiles): groups on the left, the group's prefabs as tiles on the
/// right, search and material on top, the hovered prefab's description and the hotbar's slots at the bottom. Click picks;
/// a tile dragged onto a slot, or pointed at with 1-9 pressed, goes on the hotbar.</summary>
public partial class PrefabMenu : Control
{
    public Action<Prefab> Picked;
    /// <summary>A hotbar slot was clicked: take it, with its material.</summary>
    public Action<int> SlotPicked;
    /// <summary>A click outside the panel: close the menu.</summary>
    public Action CloseRequested;
    /// <summary>A hotbar slot gets a prefab (null: emptied).</summary>
    public Action<int, Prefab, string> Assigned;
    /// <summary>What the hotbar's slots hold now.</summary>
    public Func<string[]> HotbarIds, HotbarMats;
    readonly MenuSlot[] _slots = new MenuSlot[9];
    public Action<string> MaterialChosen;
    /// <summary>The Advanced switch changed (the editor saves it in the settings).</summary>
    public Action<bool> AdvancedChanged;
    readonly Button _advanced;
    public Prefab HoveredPrefab;
    readonly LineEdit _search;
    readonly VBoxContainer _groups;
    readonly GridContainer _items;
    readonly ScrollContainer _scroll;
    readonly Label _groupTitle, _detailName, _detailHint;
    readonly PrefabIcon _detailIcon;
    readonly OptionButton _material;
    readonly Label _more;
    string _group = Prefabs.Groups[0];
    const float Tile = 150;

    public PrefabMenu()
    {
        Fill(this);
        Visible = false;
        Theme = UiTheme.Shared;
        var shade = Fill(new ColorRect { Color = UiTheme.Background with { A = 0.55f }, MouseFilter = MouseFilterEnum.Stop });
        shade.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) CloseRequested?.Invoke(); };   // click outside closes
        AddChild(shade);
        var panel = new PanelContainer { AnchorLeft = 0.07f, AnchorRight = 0.93f, AnchorTop = 0.06f, AnchorBottom = 0.94f };
        AddChild(panel);
        var col = VBox(12);
        panel.AddChild(col);
        var head = HBox(12);
        head.AddChild(Lbl("Prefabs", "HeaderMedium"));
        head.AddChild(Spacer());
        _search = new LineEdit { PlaceholderText = "Search... (Enter: first one)", CustomMinimumSize = new Vector2(340, 0) };
        // rebuilt 150 ms after the last key (every key rebuilt the whole grid)
        var searchDelay = new Timer { OneShot = true, WaitTime = 0.15 };
        AddChild(searchDelay);
        searchDelay.Timeout += Build;
        _search.TextChanged += _ => searchDelay.Start();
        _search.TextSubmitted += q =>
        {   // Enter takes the first one found (it did nothing)
            if (q.Trim().Length > 0 && PrefabSearch.Find(Prefabs.Menu(_advanced.ButtonPressed).ToList(), q.Trim()).FirstOrDefault() is Prefab first) Picked?.Invoke(first);
        };
        head.AddChild(_search);
        // material for new building pieces
        _material = new OptionButton { TooltipText = "Material for new building pieces", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(210, 0) };
        _material.AddItem("Material: default", 0);
        for (int i = 0; i < Prefabs.Materials.Length; i++)
        {
            var m = Prefabs.Materials[i];
            var img = Image.CreateEmpty(18, 18, false, Image.Format.Rgb8);
            img.Fill(m.Color);
            _material.AddIconItem(ImageTexture.CreateFromImage(img), m.Hint == null ? m.Name : $"{m.Name} ({m.Hint})", i + 1);
        }
        _material.ItemSelected += i => { MaterialChosen?.Invoke(i == 0 ? null : Prefabs.Materials[i - 1].Id); Build(); };
        col.AddChild(head);
        _advanced = new Button { Text = "Advanced", ToggleMode = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(140, 0),
                                      TooltipText = "Also show the rarely needed variants of each group" };
        _advanced.Toggled += on => { Build(); AdvancedChanged?.Invoke(on); };
        // a framed toggle left of the search: plain when off, accent filled with a tick when on
        _advanced.AddThemeFontSizeOverride("font_size", 18);
        _advanced.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.PanelRaised, UiTheme.Accent with { A = 0.7f }, 8, 2, 14, 6));
        _advanced.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelRaised.Lightened(0.1f), UiTheme.Hover, 8, 2, 14, 6));
        _advanced.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent with { A = 0.35f }, UiTheme.Accent, 8, 2, 14, 6));
        _advanced.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(UiTheme.Accent with { A = 0.45f }, UiTheme.Hover, 8, 2, 14, 6));
        _advanced.AddThemeColorOverride("font_color", UiTheme.Text);
        _advanced.AddThemeColorOverride("font_pressed_color", Colors.White);
        _advanced.AddThemeColorOverride("font_hover_pressed_color", Colors.White);
        _advanced.Toggled += on => _advanced.Text = on ? "✓ Advanced" : "Advanced";
        head.AddChild(_advanced);
        head.MoveChild(_advanced, _search.GetIndex());   // left of the search

        var body = HBox(16);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(body);
        var left = VBox(8);
        left.CustomMinimumSize = new Vector2(250, 0);
        // the group list scrolls too: its height pushed the menu past the bottom of a 900 px window
        var leftScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill,
                                               CustomMinimumSize = new Vector2(262, 0) };
        leftScroll.AddChild(left);
        body.AddChild(leftScroll);
        _groups = VBox(1);
        left.AddChild(_groups);
        left.AddChild(Spacer(false));
        body.AddChild(new VSeparator());
        var right = VBox(8);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(right);
        // the group's title; on the Build page also the material (PO: only building pieces take one, on top of every group
        // it looked as if it applied to all of them)
        var titleRow = HBox(12);
        titleRow.CustomMinimumSize = new Vector2(0, 40);   // the same height with and without the picker
        _groupTitle = Lbl("", "HeaderSmall");
        _groupTitle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        titleRow.AddChild(_groupTitle);
        titleRow.AddChild(Spacer());
        titleRow.AddChild(_material);
        right.AddChild(titleRow);
        _scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        right.AddChild(_scroll);
        _items = new GridContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Columns = 4 };
        _items.AddThemeConstantOverride("h_separation", 12);
        _items.AddThemeConstantOverride("v_separation", 12);
        var page = VBox(10);
        page.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        page.AddChild(_items);
        _more = Lbl("", "Muted");
        page.AddChild(_more);
        _scroll.AddChild(page);
        _scroll.Resized += FitColumns;

        // the hovered prefab, described at the bottom
        var detail = new PanelContainer { ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(0, 96) };
        var drow = HBox(14);
        detail.AddChild(drow);
        _detailIcon = new PrefabIcon(null, 72);
        drow.AddChild(_detailIcon);
        var dtext = VBox(4);
        dtext.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detailName = Lbl("", "HeaderSmall");
        _detailHint = Lbl("", "Muted", wrap: true);
        dtext.AddChild(_detailName);
        dtext.AddChild(_detailHint);
        drow.AddChild(dtext);
        right.AddChild(detail);   // (over the whole width it took the group list's height)
        // the hotbar (round 3, 21): drop a tile on a slot, drag slots onto each other, right click empties one
        var bar = HBox(6);
        for (int i = 0; i < 9; i++)
        {
            int n = i;
            var s = _slots[i] = new MenuSlot { Number = i + 1 };
            s.Dropped = (from, p, mat) =>
            {
                if (from == n) return;
                if (from >= 0) Assign(from, _slots[n].Prefab, _slots[n].Mat);
                Assign(n, p, mat);
            };
            s.Emptied = () => { Assign(n, null, ""); ShowDetail(null); };
            s.Clicked = _ => SlotPicked?.Invoke(n);
            s.MouseEntered += () => { if (s.Prefab != null) ShowDetail(s.Prefab); };
            bar.AddChild(s);
        }
        var help = Lbl("Drag a prefab onto a slot, or point at it and press 1-9. Right click empties a slot. A slot keeps the material the piece had.", "Muted", wrap: true);
        help.AddThemeFontSizeOverride("font_size", 15);
        help.HorizontalAlignment = HorizontalAlignment.Center;
        bar.Alignment = BoxContainer.AlignmentMode.Center;   // under the hotbar's own place (playtest 1)
        var barBox = VBox(4);
        barBox.AddChild(bar); barBox.AddChild(help);
        col.AddChild(barBox);
        Build();
        ShowDetail(null);
    }

    void Assign(int slot, Prefab p, string mat) { Assigned?.Invoke(slot, p, p?.Kind == PrefabKind.Mesh ? mat ?? "" : ""); ShowSlots(); }

    void ShowSlots()
    {
        var ids = HotbarIds?.Invoke(); var mats = HotbarMats?.Invoke();
        for (int i = 0; i < 9; i++) { _slots[i].Prefab = ids == null ? null : Prefabs.Get(ids[i] ?? ""); _slots[i].Mat = mats?[i] ?? ""; _slots[i].QueueRedraw(); }
    }

    void FitColumns() => _items.Columns = Math.Max(2, (int)((_scroll.Size.X - 16) / (Tile + 12)));

    void ShowDetail(Prefab p)
    {
        _detailIcon.Prefab = p; _detailIcon.QueueRedraw();
        _detailName.Text = p?.Name ?? "Point at a prefab";
        _detailHint.Text = p == null ? "Its description appears here." : (p.Hint.Length > 0 ? p.Hint : p.Group) + (p.Kind == PrefabKind.Mesh ? "   ·   Building piece: takes the chosen material." : "")
                           + (p.Kind == PrefabKind.Pak ? "   ·   " + Paks.PakLibrary.LicenceHint : "");
    }

    public void Open() { Visible = true; _search.Text = ""; Build(); ShowSlots(); _search.CallDeferred(Control.MethodName.GrabFocus); }
    /// <summary>Show one group (for screenshots: `--tab --tab-group Helpers`).</summary>
    public void ShowGroup(string g)
    {
        if (Array.IndexOf(Prefabs.Groups, g) >= 0 || Paks.PakLibrary.Groups().Contains(g)) { _group = g; _search.Text = ""; Build(); }
    }
    public bool Advanced { get => _advanced.ButtonPressed; set { _advanced.SetPressedNoSignal(value); _advanced.Text = value ? "✓ Advanced" : "Advanced"; } }
    /// <summary>Show a material chosen elsewhere (the paint tool).</summary>
    public void SetMaterial(string id) => _material.Select(id == null ? 0 : Array.FindIndex(Prefabs.Materials, m => m.Id == id) + 1);
    public void Close() { Visible = false; HoveredPrefab = null; _search.ReleaseFocus(); }
    /// <summary>"Manage paks..." was clicked.</summary>
    public event Action PaksRequested;
    /// <summary>Show the menu again after the pak library changed.</summary>
    public void Refresh() => Build();

    void Build()
    {
        foreach (var c in _groups.GetChildren()) c.QueueFree();
        foreach (var c in _items.GetChildren()) c.QueueFree();
        string q = _search.Text.Trim();
        bool adv = _advanced.ButtonPressed;
        var pakGroups = Paks.PakLibrary.Groups().ToList();
        var all = Prefabs.Menu(true).ToList();
        var offered = all.Where(p => adv || !p.Advanced).ToList();
        var counts = offered.GroupBy(p => p.Group).ToDictionary(g => g.Key, g => g.Count());
        var groups = Prefabs.Groups.Concat(pakGroups).ToList();
        foreach (var g in groups)
        {
            string heading = pakGroups.Count > 0 && g == pakGroups[0] ? "PAKS" : Prefabs.Sections.FirstOrDefault(s => s.Groups[0] == g).Heading;
            if (heading != null) { var sep = Lbl(heading, "Muted"); sep.AddThemeFontSizeOverride("font_size", 13); _groups.AddChild(sep); }
            int count = counts.GetValueOrDefault(g);
            var b = Btn($"{g}   ({count})", () => { _group = g; _search.Text = ""; Build(); }, g == _group && q.Length == 0 ? "AccentButton" : "FlatButton");
            b.Alignment = HorizontalAlignment.Left;
            Low(b);
            _groups.AddChild(b);
        }
        var manage = Btn(pakGroups.Count == 0 ? "+ Models from paks..." : "Manage paks...", () => PaksRequested?.Invoke(), "FlatButton");
        manage.Alignment = HorizontalAlignment.Left;
        Low(manage);
        manage.TooltipText = "Add your own cooked .pak files and place their models";
        _groups.AddChild(manage);
        if (!groups.Contains(_group)) _group = Prefabs.Groups[0];
        var items = q.Length > 0
            ? PrefabSearch.Find(offered, q)
            : offered.Where(p => p.Group == _group).ToList();
        _material.Visible = q.Length == 0 && _group == Prefabs.PaintGroup;
        int hidden = adv ? 0 : all.Count(p => p.Advanced && (q.Length > 0 ? PrefabSearch.Rank(p, q) >= 0 : p.Group == _group));
        _more.Visible = hidden > 0;
        _more.Text = $"{hidden} more with Advanced on (top right).";
        _groupTitle.Text = q.Length > 0 ? $"SEARCH: {items.Count} FOUND" : _group.ToUpperInvariant();
        foreach (var p in items) _items.AddChild(Item(p));
        FitColumns();
    }

    /// <summary>A lower button, so every group is on the page at once (the last ones were cut off).</summary>
    static void Low(Button b)
    {
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = (StyleBox)UiTheme.Shared.GetStylebox(state, UiTheme.Shared.HasStylebox(state, b.ThemeTypeVariation) ? b.ThemeTypeVariation : "Button").Duplicate();
            box.ContentMarginTop = box.ContentMarginBottom = 4;
            b.AddThemeStyleboxOverride(state, box);
        }
        b.AddThemeFontSizeOverride("font_size", 17);
    }

    Control Item(Prefab p)
    {
        var card = new PrefabTile { Prefab = p, ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(Tile, 0), MouseFilter = MouseFilterEnum.Stop };
        var box = VBox(6);
        card.AddChild(box);
        var icon = new PrefabIcon(p, Tile - 30) { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        box.AddChild(icon);
        var name = Lbl(p.Name);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.CustomMinimumSize = new Vector2(Tile - 24, 0);
        box.AddChild(name);
        card.MouseEntered += () => { card.ThemeTypeVariation = "CardHover"; HoveredPrefab = p; ShowDetail(p); };
        card.MouseExited += () => { card.ThemeTypeVariation = "Card"; if (HoveredPrefab == p) HoveredPrefab = null; };
        card.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } mb && new Rect2(Vector2.Zero, card.Size).HasPoint(mb.Position)) Picked?.Invoke(p); };   // on release: a press may start a drag onto the hotbar
        return card;
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || Keys.In(e, _search.HasFocus()) is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is >= Key.Key1 and <= Key.Key9 && HoveredPrefab != null && !k.CtrlPressed)
        {
            // round 3, 18: "pump 2" is a search: a digit that still finds something is typed, any other goes to the slot
            int n = (int)(k.Keycode - Key.Key1);
            if (_search.HasFocus() && _search.Text.Trim().Length > 0 && Prefabs.Menu(_advanced.ButtonPressed).Any(p => PrefabSearch.Rank(p, _search.Text + (n + 1)) is >= 0 and < 4)) return;
            Assign(n, HoveredPrefab, PrefabIcon.PlaceMaterial);
            GetViewport().SetInputAsHandled();
        }
    }
}

/// <summary>A tile of the prefab menu: it can be dragged onto a hotbar slot.</summary>
public partial class PrefabTile : PanelContainer
{
    public Prefab Prefab;
    public override Variant _GetDragData(Vector2 at)
    {
        SetDragPreview(new PrefabIcon(Prefab, 64));
        return new Godot.Collections.Dictionary { ["prefab"] = Prefab.Id, ["slot"] = -1, ["mat"] = PrefabIcon.PlaceMaterial ?? "" };
    }
}

/// <summary>A hotbar slot inside the prefab menu: takes a dropped tile or another slot, right click empties it.</summary>
public partial class MenuSlot : HotbarSlot
{
    public Action<int, Prefab, string> Dropped;   // from which slot (-1: a tile), what
    public Action Emptied;
    public Action<Prefab> Clicked;

    public MenuSlot() { CustomMinimumSize = new Vector2(66, 76); MouseFilter = MouseFilterEnum.Stop; }

    public override void _Ready()
    {
        MouseEntered += () => { Active = true; QueueRedraw(); };
        MouseExited += () => { Active = false; QueueRedraw(); };
    }

    public override Variant _GetDragData(Vector2 at)
    {
        if (Prefab == null) return default;
        SetDragPreview(new PrefabIcon(Prefab, 64) { Material_ = Mat });
        return new Godot.Collections.Dictionary { ["prefab"] = Prefab.Id, ["slot"] = Number - 1, ["mat"] = Mat };
    }

    public override bool _CanDropData(Vector2 at, Variant data) => data.VariantType == Variant.Type.Dictionary && data.AsGodotDictionary().ContainsKey("prefab");
    public override void _DropData(Vector2 at, Variant data)
    {
        var d = data.AsGodotDictionary();
        if (Prefabs.Get(d["prefab"].AsString()) is Prefab p) Dropped?.Invoke(d["slot"].AsInt32(), p, d.TryGetValue("mat", out var m) ? m.AsString() : "");
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb || Prefab == null) return;
        if (mb.ButtonIndex == MouseButton.Right && mb.Pressed) { Emptied?.Invoke(); AcceptEvent(); }
        else if (mb.ButtonIndex == MouseButton.Left && !mb.Pressed && new Rect2(Vector2.Zero, Size).HasPoint(mb.Position)) { Clicked?.Invoke(Prefab); AcceptEvent(); }
    }
}

/// <summary>Top-right list of the keys that matter for the current tool (H hides it).</summary>
public partial class KeymapPanel : PanelContainer
{
    readonly VBoxContainer _box;
    public KeymapPanel()
    {
        ThemeTypeVariation = "Overlay";
        MouseFilter = MouseFilterEnum.Ignore;
        _box = VBox(3);
        AddChild(_box);
    }

    /// <summary>`small`: the full list, 25 lines and more: closer together, it has to end above the hotbar.</summary>
    public void Show(string title, IEnumerable<(string Key, string What)> keys, string footer = "H hides this", bool small = false)
    {
        foreach (var c in _box.GetChildren()) { _box.RemoveChild(c); c.QueueFree(); }
        _box.AddThemeConstantOverride("separation", small ? 0 : 3);
        _box.AddChild(Lbl(Keys.Say(title).ToUpperInvariant(), "HeaderSmall"));
        foreach (var (key, what) in keys.Select(x => (Keys.Say(x.Key), Keys.Say(x.What))))
        {
            var row = HBox(10);
            var k = Lbl(key);
            k.CustomMinimumSize = new Vector2(140, 0);
            k.AddThemeFontSizeOverride("font_size", small ? 13 : 16);
            k.AddThemeColorOverride("font_color", UiTheme.Hover);
            row.AddChild(k);
            var w = Lbl(what, "Muted");
            if (small) w.AddThemeFontSizeOverride("font_size", 13);
            if (small && key.Length == 0) k.AddThemeFontSizeOverride("font_size", 6);   // the gap between the tool's keys and the rest
            if (small && key.Length == 0) w.AddThemeFontSizeOverride("font_size", 6);
            row.AddChild(w);
            _box.AddChild(row);
        }
        if (!string.IsNullOrEmpty(footer)) _box.AddChild(Lbl(Keys.Say(footer), "Muted"));
    }
}
/// <summary>Flat symbols for the needs chips (the prefab renders were too small at chip size): a person (player start),
/// a van (truck spawn), a flag (goal), a drop (water).</summary>
public partial class NeedGlyph : Control
{
    readonly string _id; readonly Color _ink;
    public NeedGlyph(string id, Color ink) { _id = id; _ink = ink; MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var c = Size / 2; float s = Mathf.Min(Size.X, Size.Y) / 2 - 1;
        Vector2 P(float x, float y) => c + new Vector2(x, y) * s;
        switch (_id)
        {
            case "player_start":
                DrawCircle(P(0, -0.62f), s * 0.3f, _ink);
                DrawColoredPolygon(new[] { P(-0.55f, 0.95f), P(-0.45f, -0.15f), P(0.45f, -0.15f), P(0.55f, 0.95f) }, _ink);
                break;
            case "truck_spawn":
                DrawRect(new Rect2(P(-1f, -0.55f), new Vector2(1.25f, 0.95f) * s), _ink);
                DrawColoredPolygon(new[] { P(0.3f, -0.25f), P(0.7f, -0.25f), P(1f, 0.1f), P(1f, 0.4f), P(0.3f, 0.4f) }, _ink);
                DrawCircle(P(-0.55f, 0.6f), s * 0.22f, _ink); DrawCircle(P(0.6f, 0.6f), s * 0.22f, _ink);
                break;
            case "goal_area":
                DrawLine(P(-0.6f, -0.95f), P(-0.6f, 0.95f), _ink, Mathf.Max(2, s * 0.16f), true);
                DrawColoredPolygon(new[] { P(-0.55f, -0.95f), P(0.85f, -0.6f), P(-0.55f, -0.2f) }, _ink);
                break;
            default:   // water
                var pts = new System.Collections.Generic.List<Vector2> { P(0, -1f) };
                for (int i = 0; i <= 16; i++)
                {
                    float a = Mathf.Pi * (-0.15f + 1.3f * i / 16f);
                    pts.Add(P(Mathf.Cos(a) * 0.62f, 0.3f + Mathf.Sin(a) * 0.62f));
                }
                DrawColoredPolygon(pts.ToArray(), _ink);
                break;
        }
    }
}
