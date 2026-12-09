using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Small drawn icon for a prefab: its colour and a hint of its shape.</summary>
public partial class PrefabIcon : Control
{
    public Prefab Prefab;
    public PrefabIcon(Prefab p, float size = 44) { Prefab = p; CustomMinimumSize = new Vector2(size, size); MouseFilter = MouseFilterEnum.Ignore; }

    public static Color ColorOf(Prefab p) => p.Kind switch
    {
        PrefabKind.PlayerStart => new Color(0.30f, 0.65f, 0.95f),
        PrefabKind.TruckSpawn => new Color(0.95f, 0.62f, 0.20f),
        PrefabKind.DirtTool => new Color(0.45f, 0.33f, 0.22f),
        _ => Prefabs.Material(p.Material).Color,
    };

    public override void _Draw()
    {
        var s = Size;
        DrawStyleBox(UiTheme.Box(UiTheme.Background, UiTheme.Border, 6), new Rect2(Vector2.Zero, s));
        if (Prefab == null) return;
        var c = ColorOf(Prefab);
        var m = s / 2;
        float u = Mathf.Min(s.X, s.Y) * 0.3f;
        switch (Prefab.Shape)
        {
            case PrefabShape.Box:
                var len = Prefab.Size.X; var h = Prefab.Size.Z;
                float k = u * 1.3f / Mathf.Max(len, h);
                var r = new Rect2(m - new Vector2(len, h) * k, new Vector2(len, h) * 2 * k);
                if (r.Size.Y < 4) r = new Rect2(r.Position.X, m.Y - 2, r.Size.X, 4);
                DrawRect(r, c);
                break;
            case PrefabShape.Cylinder:
                float w = u * 0.8f, hh = u * 1.2f;
                DrawRect(new Rect2(m.X - w, m.Y - hh, 2 * w, 2 * hh), c);
                DrawCircle(new Vector2(m.X, m.Y - hh), w, c.Lightened(0.2f));
                break;
            case PrefabShape.Sphere: DrawCircle(m, u * 1.1f, c); break;
            case PrefabShape.Capsule:
                DrawCircle(new Vector2(m.X, m.Y - u * 0.8f), u * 0.45f, c);
                DrawRect(new Rect2(m.X - u * 0.5f, m.Y - u * 0.25f, u, u * 1.3f), c);
                break;
            case PrefabShape.Truck:
                DrawRect(new Rect2(m.X - u * 1.3f, m.Y - u * 0.6f, u * 1.7f, u * 1.2f), c);
                DrawRect(new Rect2(m.X + u * 0.5f, m.Y - u * 0.2f, u * 0.8f, u * 0.8f), c.Darkened(0.2f));
                DrawCircle(new Vector2(m.X - u * 0.8f, m.Y + u * 0.7f), u * 0.3f, Colors.Black);
                DrawCircle(new Vector2(m.X + u * 0.8f, m.Y + u * 0.7f), u * 0.3f, Colors.Black);
                break;
            case PrefabShape.None:   // dirt
                DrawRect(new Rect2(m.X - u * 1.3f, m.Y, u * 2.6f, u * 0.9f), c);
                DrawRect(new Rect2(m.X - u * 0.7f, m.Y - u * 0.6f, u * 1.4f, u * 0.6f), c.Lightened(0.1f));
                break;
        }
    }
}

/// <summary>Radial toolbelt: shown while Q/G is held; the (captured) mouse movement points at a slot, releasing picks it.</summary>
public partial class ToolWheel : Control
{
    public readonly List<(string Name, string Hint)> Items = new();
    public int Hovered = -1;
    Vector2 _dir;
    const float Radius = 190;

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
        DrawCircle(c, Radius + 50, UiTheme.Background with { A = 0.78f });
        DrawArc(c, Radius + 50, 0, Mathf.Tau, 96, UiTheme.Border, 2, true);
        var font = ThemeDB.FallbackFont;
        int n = Items.Count;
        for (int i = 0; i < n; i++)
        {
            float a = -Mathf.Pi / 2 + i * Mathf.Tau / n;
            var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            bool hot = i == Hovered;
            DrawCircle(p, 44, hot ? UiTheme.Accent : UiTheme.Panel);
            DrawArc(p, 44, 0, Mathf.Tau, 48, hot ? UiTheme.Hover : UiTheme.Border, 2, true);
            var name = Items[i].Name;
            var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 16);
            DrawString(font, p + new Vector2(-sz.X / 2, 6), name, HorizontalAlignment.Left, -1, 16, hot ? UiTheme.Background : UiTheme.Text);
        }
        string mid = Hovered >= 0 ? Items[Hovered].Hint : "Move the mouse to a tool, release Q / G";
        var ms = font.GetStringSize(mid, HorizontalAlignment.Left, -1, 15);
        DrawString(font, c + new Vector2(-ms.X / 2, 5), mid, HorizontalAlignment.Left, -1, 15, UiTheme.Muted);
    }
}

/// <summary>Bottom-centre hotbar: nine prefab slots (keys 1-9).</summary>
public partial class Hotbar : HBoxContainer
{
    readonly PanelContainer[] _slots = new PanelContainer[9];
    public string[] Ids = new string[9];
    public int Active = -1;

    public Hotbar()
    {
        AddThemeConstantOverride("separation", 6);
        MouseFilter = MouseFilterEnum.Ignore;
        for (int i = 0; i < 9; i++)
        {
            _slots[i] = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(64, 74) };
            AddChild(_slots[i]);
        }
    }

    public void Refresh()
    {
        for (int i = 0; i < 9; i++)
        {
            var slot = _slots[i];
            foreach (var c in slot.GetChildren()) c.QueueFree();
            slot.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.82f }, i == Active ? UiTheme.Accent : UiTheme.Border, 8, i == Active ? 3 : 1, 4, 4));
            var box = VBox(2);
            box.MouseFilter = MouseFilterEnum.Ignore;
            var p = Prefabs.Get(Ids[i] ?? "");
            var top = HBox(2);
            var num = Lbl($"{i + 1}", "Muted");
            num.AddThemeFontSizeOverride("font_size", 12);
            top.AddChild(num);
            box.AddChild(top);
            var icon = new PrefabIcon(p, 36) { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
            box.AddChild(icon);
            var name = Lbl(p == null ? "" : p.Name.Split(' ')[0], "Muted");   // short: "Player", "Truck", "Pipe"
            name.AddThemeFontSizeOverride("font_size", 11);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.ClipText = true;
            name.CustomMinimumSize = new Vector2(56, 0);
            box.AddChild(name);
            slot.AddChild(box);
        }
    }
}

/// <summary>Tab menu: prefabs grouped, with search; click picks, pointing at an item and pressing 1-9 puts it on the hotbar.</summary>
public partial class PrefabMenu : Control
{
    public Action<Prefab> Picked;
    public Action<int, Prefab> Assigned;
    public Prefab HoveredPrefab;
    readonly LineEdit _search;
    readonly VBoxContainer _list;

    public PrefabMenu()
    {
        Fill(this);
        Visible = false;
        Theme = UiTheme.Shared;
        AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.55f } }));
        var center = Fill(new CenterContainer());
        AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(760, 560) };
        center.AddChild(panel);
        var col = VBox(10);
        panel.AddChild(col);
        var head = HBox(12);
        head.AddChild(Lbl("Prefabs", "HeaderMedium"));
        head.AddChild(Spacer());
        _search = new LineEdit { PlaceholderText = "Search...", CustomMinimumSize = new Vector2(260, 0) };
        _search.TextChanged += _ => Build();
        head.AddChild(_search);
        col.AddChild(head);
        col.AddChild(Lbl("Click to take it in hand.   Point at one and press 1-9 to put it on the hotbar.   Tab or Esc closes.", "Muted"));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(scroll);
        _list = VBox(12);
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_list);
        Build();
    }

    public void Open() { Visible = true; _search.Text = ""; Build(); _search.CallDeferred(Control.MethodName.GrabFocus); }
    public void Close() { Visible = false; HoveredPrefab = null; _search.ReleaseFocus(); }

    void Build()
    {
        foreach (var c in _list.GetChildren()) c.QueueFree();
        string q = _search.Text.Trim().ToLowerInvariant();
        foreach (var g in Prefabs.Groups)
        {
            var items = Prefabs.All.Where(p => p.Group == g && (q.Length == 0 || p.Name.ToLowerInvariant().Contains(q) || g.ToLowerInvariant().Contains(q))).ToList();
            if (items.Count == 0) continue;
            _list.AddChild(Lbl(g.ToUpperInvariant(), "HeaderSmall"));
            var flow = new HFlowContainer();
            flow.AddThemeConstantOverride("h_separation", 10);
            flow.AddThemeConstantOverride("v_separation", 10);
            foreach (var p in items) flow.AddChild(Item(p));
            _list.AddChild(flow);
        }
    }

    Control Item(Prefab p)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(226, 0), MouseFilter = MouseFilterEnum.Stop };
        var row = HBox(10);
        card.AddChild(row);
        row.AddChild(new PrefabIcon(p, 48));
        var text = VBox(2);
        text.AddChild(Lbl(p.Name));
        var hint = Lbl(p.Hint, "Muted");
        hint.AddThemeFontSizeOverride("font_size", 12);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(150, 0);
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
