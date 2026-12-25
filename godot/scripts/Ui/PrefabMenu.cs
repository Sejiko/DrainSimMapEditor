using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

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
