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

    public override void _Draw() => Draw(this, new Rect2(Vector2.Zero, Size), Prefab);

    /// <summary>Draw a prefab picture into a rectangle of any control.</summary>
    public static void Draw(CanvasItem ci, Rect2 r, Prefab p)
    {
        var bg = UiTheme.Box(new Color("#16364A"), UiTheme.Border, 7);
        ci.DrawStyleBox(bg, r);
        if (p == null) return;
        var c = Prefabs.ColorOf(p);
        var light = c.Lightened(0.25f);
        var dark = c.Darkened(0.35f);
        var line = new Color(0, 0, 0, 0.35f);
        var m = r.GetCenter() + new Vector2(0, r.Size.Y * 0.06f);
        float u = Mathf.Min(r.Size.X, r.Size.Y) * 0.32f;

        // a little ground shadow under everything
        DrawEllipse(ci, m + new Vector2(0, u * 0.95f), u * 1.1f, u * 0.22f, new Color(0, 0, 0, 0.25f));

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

/// <summary>Radial toolbelt: shown while Q/G is held; the (captured) mouse movement points at a slot, releasing picks it.</summary>
public partial class ToolWheel : Control
{
    public readonly List<(string Name, string Hint)> Items = new();
    public int Hovered = -1;
    public Func<string, bool> IsOn;   // for toggles (snap)
    Vector2 _dir;
    const float Radius = 200, Slot = 50;

    public ToolWheel() { MouseFilter = MouseFilterEnum.Ignore; Visible = false; }

    public void Open() { _dir = Vector2.Zero; Hovered = -1; Visible = true; QueueRedraw(); }

    public void Feed(Vector2 relative)
    {
        _dir += relative;
        if (_dir.Length() > 120) _dir = _dir.Normalized() * 120;
        int n = Items.Count;
        if (_dir.Length() < 25) Hovered = -1;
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
        DrawCircle(c, Radius + 62, UiTheme.Background with { A = 0.8f });
        DrawArc(c, Radius + 62, 0, Mathf.Tau, 96, UiTheme.Border, 2, true);
        var font = ThemeDB.FallbackFont;
        int n = Items.Count;
        if (_dir.Length() > 25) DrawLine(c, c + _dir.Normalized() * (Radius - Slot - 6), UiTheme.Accent with { A = 0.6f }, 3, true);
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
            var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 14);
            DrawString(font, p + new Vector2(-sz.X / 2, 28), name, HorizontalAlignment.Left, -1, 14, ink);
        }
        string mid = Hovered >= 0 ? Items[Hovered].Hint : "Move the mouse towards a tool,\nthen let go of Q / G";
        var lines = mid.Split('\n');
        for (int l = 0; l < lines.Length; l++)
        {
            var ms = font.GetStringSize(lines[l], HorizontalAlignment.Left, -1, 15);
            DrawString(font, c + new Vector2(-ms.X / 2, 5 + (l - (lines.Length - 1) / 2f) * 20), lines[l], HorizontalAlignment.Left, -1, 15, UiTheme.Muted);
        }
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
        }
    }
}

/// <summary>Bottom-centre hotbar: nine prefab slots (keys 1-9).</summary>
public partial class Hotbar : HBoxContainer
{
    readonly HotbarSlot[] _slots = new HotbarSlot[9];
    public string[] Ids = new string[9];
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
            _slots[i].Prefab = Prefabs.Get(Ids[i] ?? "");
            _slots[i].Active = i == Active;
            _slots[i].QueueRedraw();
        }
    }
}

public partial class HotbarSlot : Control
{
    public int Number;
    public Prefab Prefab;
    public bool Active;
    public HotbarSlot() { CustomMinimumSize = new Vector2(68, 78); MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        DrawStyleBox(UiTheme.Box(UiTheme.Background with { A = 0.85f }, Active ? UiTheme.Accent : UiTheme.Border, 9, Active ? 3 : 1), r);
        PrefabIcon.Draw(this, new Rect2(9, 6, Size.X - 18, Size.X - 22), Prefab);
        var font = ThemeDB.FallbackFont;
        DrawString(font, new Vector2(6, 16), Number.ToString(), HorizontalAlignment.Left, -1, 12, Active ? UiTheme.Hover : UiTheme.Muted);
        string name = Prefab == null ? "" : Prefab.Name.Split(' ', ',')[0];
        var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 11);
        DrawString(font, new Vector2((Size.X - sz.X) / 2, Size.Y - 7), name, HorizontalAlignment.Left, -1, 11, Active ? UiTheme.Text : UiTheme.Muted);
    }
}

/// <summary>Tab menu: groups on the left, the group's prefabs on the right, search on top. Click picks; pointing at an
/// item and pressing 1-9 puts it on the hotbar.</summary>
public partial class PrefabMenu : Control
{
    public Action<Prefab> Picked;
    public Action<int, Prefab> Assigned;
    public Action<string> MaterialChosen;
    /// <summary>The Advanced switch changed (the editor saves it in the settings).</summary>
    public Action<bool> AdvancedChanged;
    readonly CheckButton _advanced;
    public Prefab HoveredPrefab;
    readonly LineEdit _search;
    readonly VBoxContainer _groups;
    readonly HFlowContainer _items;
    readonly Label _groupTitle;
    string _group = Prefabs.Groups[0];

    public PrefabMenu()
    {
        Fill(this);
        Visible = false;
        Theme = UiTheme.Shared;
        AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.55f } }));
        var center = Fill(new CenterContainer());
        AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(940, 580) };
        center.AddChild(panel);
        var col = VBox(10);
        panel.AddChild(col);
        var head = HBox(12);
        head.AddChild(Lbl("Prefabs", "HeaderMedium"));
        head.AddChild(Spacer());
        _search = new LineEdit { PlaceholderText = "Search all prefabs...", CustomMinimumSize = new Vector2(280, 0) };
        _search.TextChanged += _ => Build();
        head.AddChild(_search);
        // material for new building pieces (top right corner)
        var mat = new OptionButton { TooltipText = "Material for new building pieces", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(170, 0) };
        mat.AddItem("Material: default", 0);
        for (int i = 0; i < Prefabs.Materials.Length; i++)
        {
            var m = Prefabs.Materials[i];
            var img = Image.CreateEmpty(16, 16, false, Image.Format.Rgb8);
            img.Fill(m.Color);
            mat.AddIconItem(ImageTexture.CreateFromImage(img), m.Name, i + 1);
        }
        mat.ItemSelected += i => MaterialChosen?.Invoke(i == 0 ? null : Prefabs.Materials[i - 1].Id);
        head.AddChild(mat);
        col.AddChild(head);
        _advanced = new CheckButton { Text = "Advanced", FocusMode = FocusModeEnum.None,
                                      TooltipText = "Show more groups: extra building shapes, stronger pumps, vehicles and buildings, more props and lights" };
        _advanced.Toggled += on => { if (!on && Array.IndexOf(Prefabs.Groups, _group) < 0) _group = Prefabs.Groups[0]; Build(); AdvancedChanged?.Invoke(on); };

        var body = HBox(14);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(body);
        var left = VBox(8);
        left.CustomMinimumSize = new Vector2(210, 0);
        body.AddChild(left);
        _groups = VBox(4);
        left.AddChild(_groups);
        left.AddChild(Spacer());
        left.AddChild(_advanced);
        body.AddChild(new VSeparator());
        var right = VBox(8);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(right);
        _groupTitle = Lbl("", "HeaderSmall");
        right.AddChild(_groupTitle);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        right.AddChild(scroll);
        _items = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _items.AddThemeConstantOverride("h_separation", 10);
        _items.AddThemeConstantOverride("v_separation", 10);
        scroll.AddChild(_items);
        col.AddChild(Lbl("Click to take it in hand.   Point at one and press 1-9 to put it on the hotbar.   Tab or Esc closes.", "Muted"));
        Build();
    }

    public void Open() { Visible = true; _search.Text = ""; Build(); _search.CallDeferred(Control.MethodName.GrabFocus); }
    /// <summary>Show one group (for screenshots: `--tab --tab-group Helpers`).</summary>
    public void ShowGroup(string g)
    {
        if (Array.IndexOf(Prefabs.AdvancedGroups, g) >= 0) _advanced.ButtonPressed = true;
        if (Array.IndexOf(Prefabs.Groups, g) >= 0 || Array.IndexOf(Prefabs.AdvancedGroups, g) >= 0) { _group = g; _search.Text = ""; Build(); }
    }
    public bool Advanced { get => _advanced.ButtonPressed; set => _advanced.SetPressedNoSignal(value); }
    public void Close() { Visible = false; HoveredPrefab = null; _search.ReleaseFocus(); }

    void Build()
    {
        foreach (var c in _groups.GetChildren()) c.QueueFree();
        foreach (var c in _items.GetChildren()) c.QueueFree();
        string q = _search.Text.Trim().ToLowerInvariant();
        bool adv = _advanced.ButtonPressed;
        var groups = adv ? Prefabs.Groups.Concat(Prefabs.AdvancedGroups) : Prefabs.Groups;
        foreach (var g in groups)
        {
            if (g == Prefabs.AdvancedGroups[0])
            {
                var sep = Lbl("ADVANCED", "Muted"); sep.AddThemeFontSizeOverride("font_size", 11);
                _groups.AddChild(sep);
            }
            int count = Prefabs.Menu(adv).Count(p => p.Group == g);
            var b = Btn($"{g}   ({count})", () => { _group = g; _search.Text = ""; Build(); }, g == _group && q.Length == 0 ? "AccentButton" : "FlatButton");
            b.Alignment = HorizontalAlignment.Left;
            _groups.AddChild(b);
        }
        var items = q.Length > 0
            ? Prefabs.Menu(adv).Where(p => p.Name.ToLowerInvariant().Contains(q) || p.Group.ToLowerInvariant().Contains(q) || p.Hint.ToLowerInvariant().Contains(q)).ToList()
            : Prefabs.Menu(adv).Where(p => p.Group == _group).ToList();
        _groupTitle.Text = q.Length > 0 ? $"SEARCH: {items.Count} FOUND" : _group.ToUpperInvariant();
        foreach (var p in items) _items.AddChild(Item(p));
    }

    Control Item(Prefab p)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(330, 0), MouseFilter = MouseFilterEnum.Stop };
        var row = HBox(12);
        card.AddChild(row);
        row.AddChild(new PrefabIcon(p, 64));
        var text = VBox(2);
        text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        text.AddChild(Lbl(p.Name));
        var hint = Lbl(p.Hint.Length > 0 ? p.Hint : p.Group, "Muted");
        hint.AddThemeFontSizeOverride("font_size", 12);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(230, 0);
        text.AddChild(hint);
        row.AddChild(text);
        card.MouseEntered += () => { card.ThemeTypeVariation = "CardHover"; HoveredPrefab = p; };
        card.MouseExited += () => { card.ThemeTypeVariation = "Card"; if (HoveredPrefab == p) HoveredPrefab = null; };
        card.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Picked?.Invoke(p); };
        return card;
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is >= Key.Key1 and <= Key.Key9 && HoveredPrefab != null)
        {
            Assigned?.Invoke((int)(k.Keycode - Key.Key1), HoveredPrefab);
            GetViewport().SetInputAsHandled();
        }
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

    public void Show(string title, IEnumerable<(string Key, string What)> keys)
    {
        foreach (var c in _box.GetChildren()) c.QueueFree();
        _box.AddChild(Lbl(title.ToUpperInvariant(), "HeaderSmall"));
        foreach (var (key, what) in keys)
        {
            var row = HBox(10);
            var k = Lbl(key);
            k.CustomMinimumSize = new Vector2(118, 0);
            k.AddThemeFontSizeOverride("font_size", 14);
            k.AddThemeColorOverride("font_color", UiTheme.Hover);
            row.AddChild(k);
            row.AddChild(Lbl(what, "Muted"));
            _box.AddChild(row);
        }
        _box.AddChild(Lbl("H hides this", "Muted"));
    }
}
