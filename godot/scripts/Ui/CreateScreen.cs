using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Create level: title, optional description, base world picked from preview images.</summary>
public partial class CreateScreen : Control
{
    readonly App _app;
    readonly LineEdit _title;
    readonly TextEdit _description;
    readonly Label _folder;
    readonly Button _create;
    readonly List<PanelContainer> _cards = new();
    readonly List<(PanelContainer Card, int Preset)> _weatherCards = new();
    int _world = 2, _weather = 0;
    bool _superflat;
    readonly List<(PanelContainer Card, bool Flat)> _groundCards = new();

    public CreateScreen(App app)
    {
        _app = app;
        Fill(this);
        AddChild(Fill(new ColorRect { Color = UiTheme.Background }));

        // two columns (at 125% on a wide, low screen the single column needed scrolling): the form on the
        // left, the pictures on the right; the scroll stays only for small windows
        var scroll = Fill(new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled });
        AddChild(scroll);
        var margin = Margins(56, 22, 56, 22);
        margin.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(margin);
        var page = VBox(10);
        margin.AddChild(page);

        var head = HBox(18);
        var back = Btn("‹  Back", app.ShowStart, "FlatButton");
        back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(back);
        head.AddChild(Lbl("Create level", "HeaderLarge"));
        page.AddChild(head);

        var body = HBox(32);
        page.AddChild(body);
        var form = VBox(6);
        form.CustomMinimumSize = new Vector2(460, 0);
        body.AddChild(form);
        var right = VBox(8);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(right);

        // left: title over description, ground, buttons
        form.AddChild(Lbl("Title", "HeaderSmall"));
        _title = new LineEdit { PlaceholderText = "e.g. Water slide", MaxLength = 60 }; EscFrom(_title, OnEsc);
        _title.TextChanged += _ => UpdateForm();
        _title.TextSubmitted += _ => Create();
        form.AddChild(_title);
        _folder = Lbl("", "Muted", wrap: true);
        form.AddChild(_folder);
        form.AddChild(Gap(2));
        form.AddChild(Lbl("Description (optional)", "HeaderSmall"));
        _description = new TextEdit { PlaceholderText = "What is this level about? You can reuse it for the Workshop page.", CustomMinimumSize = new Vector2(0, 84), WrapMode = TextEdit.LineWrappingMode.Boundary }; EscFrom(_description, OnEsc);
        form.AddChild(_description);
        form.AddChild(Gap(2));
        form.AddChild(Lbl("Ground", "HeaderSmall"));
        form.AddChild(GroundCard(false, "Dirt ground", "The usual 153.6 m dirt square. Players dig anywhere; you add more dirt on top."));
        form.AddChild(GroundCard(true, "Superflat", "No dirt layer: the game's flat base floor is the ground. Dirt only where you place it."));
        SelectGround(false);
        form.AddChild(Gap(8));
        var buttons = HBox(12);
        form.AddChild(buttons);
        buttons.AddChild(Btn("Cancel", app.ShowStart, null, 140));
        _create = Btn("Create and open", Create, "AccentButton", 220);
        buttons.AddChild(_create);

        // right: base world and weather
        right.AddChild(Lbl("Base world", "HeaderSmall"));
        // legend: the hills of a base world are about 500 m across, but dirt, digging and water only work in the
        // 153.6 m square in its middle (the game's voxel world and water grid); the editor draws that square's edge in red
        var legend = HBox(10);
        legend.AddChild(new ColorRect { Color = UiTheme.Error, CustomMinimumSize = new Vector2(22, 22), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });
        var legendText = Lbl("Red square: the build area, 153.6 x 153.6 m in the middle of every world (a red border in the editor). Dirt, digging and standing water only work inside it. Outside it you can still place buildings and objects as background scenery. Players walk up to the yellow dotted line, 3.8 m inside the red border.", "Muted", wrap: true);
        legendText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        legend.AddChild(legendText);
        right.AddChild(legend);
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        right.AddChild(grid);
        foreach (var w in BaseWorlds.All) grid.AddChild(WorldCard(w));
        void Columns()
        {   // as many worlds beside each other as the window has room for (the fourth ran off a small one)
            form.CustomMinimumSize = new Vector2(Size.X < 1400 ? 380 : 460, 0);
            float card = System.Linq.Enumerable.OfType<Control>(grid.GetChildren()).Max(c => c.GetCombinedMinimumSize().X), room = Size.X - 112 - form.CustomMinimumSize.X - 32 - 12;
            grid.Columns = Math.Clamp((int)((room + 12) / (card + 12)), 2, 4);
        }
        Resized += Columns; Ready += Columns;
        right.AddChild(Gap(2));
        var wrow = HBox(12);
        wrow.AddChild(Lbl("Weather", "HeaderSmall"));
        var wnote = Lbl("Sets the sky in the editor and in the game; change it later under Map settings.", "Muted");
        wnote.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        wrow.AddChild(wnote);
        right.AddChild(wrow);
        var weathers = new HFlowContainer();
        weathers.AddThemeConstantOverride("h_separation", 8);
        weathers.AddThemeConstantOverride("v_separation", 8);
        right.AddChild(weathers);
        foreach (var w in Weathers.All) weathers.AddChild(WeatherCard(w));
        SelectWeather(_weather);

        SelectWorld(_world);
        UpdateForm();
        _title.CallDeferred(Control.MethodName.GrabFocus);
    }

    Control WorldCard(BaseWorlds.Info w)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop };
        var box = VBox(4);
        card.AddChild(box);
        var pic = new Control { CustomMinimumSize = new Vector2(0, 100), MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
        pic.AddChild(Fill(Picture(LoadImage(BaseWorlds.PreviewPath(w.Level)), Vector2.Zero)));
        if (LoadImage(BaseWorlds.MapPath(w.Level)) is Texture2D map)
        {
            var mapFrame = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = MouseFilterEnum.Ignore, TooltipText = "" };
            mapFrame.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background, UiTheme.Border, 4, 1, 2, 2));
            mapFrame.AnchorLeft = mapFrame.AnchorRight = 1;
            mapFrame.GrowHorizontal = GrowDirection.Begin;
            mapFrame.OffsetRight = -8; mapFrame.OffsetTop = 8;
            mapFrame.AddChild(Picture(map, new Vector2(64, 64)));
            pic.AddChild(mapFrame);
        }
        if (w.HasTrees)
        {
            var badge = new PanelContainer { ThemeTypeVariation = "Overlay", Position = new Vector2(8, 8), MouseFilter = MouseFilterEnum.Ignore, TooltipText = "" };
            badge.AddChild(Lbl("+ trees in game", "Muted"));
            pic.AddChild(badge);
        }
        box.AddChild(pic);
        var nameRow = HBox(6);
        var name = Lbl(w.Name);
        name.AddThemeFontSizeOverride("font_size", 19);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart; name.CustomMinimumSize = new Vector2(112, 0);   // a long name takes two lines, not a wider card
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill; name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        nameRow.AddChild(name);
        var view = Btn("3D view", () => ShowWorld(w));   // a real button: as flat text it read like a label
        view.TooltipText = "Look around this world in 3D";
        view.FocusMode = FocusModeEnum.None;
        nameRow.AddChild(view);
        box.AddChild(nameRow);
        card.TooltipText = w.Note;
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                SelectWorld(w.Level);
                if (mb.DoubleClick) Create();
            }
        };
        card.MouseEntered += () => { if (_world != w.Level) card.ThemeTypeVariation = "CardHover"; };
        card.MouseExited += () => { if (_world != w.Level) card.ThemeTypeVariation = "Card"; };
        _cards.Add(card);
        return card;
    }

    Control GroundCard(bool flat, string name, string note)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop, TooltipText = "" };
        var row = HBox(14);
        card.AddChild(row);
        row.AddChild(new GroundSwatch(flat) { CustomMinimumSize = new Vector2(110, 62), MouseFilter = MouseFilterEnum.Ignore });
        var text = VBox(4);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var title = Lbl(name);
        title.AddThemeFontSizeOverride("font_size", 20);
        text.AddChild(title);
        text.AddChild(Lbl(note, "Muted", wrap: true));
        row.AddChild(text);
        card.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) SelectGround(flat); };
        card.MouseEntered += () => { if (_superflat != flat) card.ThemeTypeVariation = "CardHover"; };
        card.MouseExited += () => { if (_superflat != flat) card.ThemeTypeVariation = "Card"; };
        _groundCards.Add((card, flat));
        return card;
    }

    void SelectGround(bool flat)
    {
        _superflat = flat;
        foreach (var (card, f) in _groundCards) card.ThemeTypeVariation = f == flat ? "CardSelected" : "Card";
    }

    Control WeatherCard(Weathers.Info w)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", MouseFilter = MouseFilterEnum.Stop, TooltipText = "" };
        var box = VBox(4);
        card.AddChild(box);
        box.AddChild(new WeatherSwatch(w) { CustomMinimumSize = new Vector2(92, 46), MouseFilter = MouseFilterEnum.Ignore });
        var name = Lbl(w.Name);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(name);
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) SelectWeather(w.Preset);
        };
        card.MouseEntered += () => { if (_weather != w.Preset) card.ThemeTypeVariation = "CardHover"; };
        card.MouseExited += () => { if (_weather != w.Preset) card.ThemeTypeVariation = "Card"; };
        _weatherCards.Add((card, w.Preset));
        return card;
    }

    void SelectWeather(int preset)
    {
        _weather = preset;
        foreach (var (card, p) in _weatherCards) card.ThemeTypeVariation = p == preset ? "CardSelected" : "Card";
    }

    public void ShowWorld(BaseWorlds.Info w) => AddChild(new WorldPreview(w, () => SelectWorld(w.Level), _weather));

    void SelectWorld(int level)
    {
        _world = level;
        for (int i = 0; i < _cards.Count; i++) _cards[i].ThemeTypeVariation = i == level ? "CardSelected" : "Card";
    }

    void UpdateForm()
    {
        string t = _title.Text.Trim();
        string dir = _app.Settings.EffectiveProjectsDir;
        _create.Disabled = t.Length == 0 || LevelProject.Slug(t).Length == 0 || string.IsNullOrWhiteSpace(dir);
        _folder.Text = t.Length == 0 ? "Saved in your project folder."
            : LevelProject.Slug(t).Length == 0 ? "Use at least one letter or digit."
            : $"Saved as projects/{System.IO.Path.GetFileName(LevelProject.FreeFolder(dir, t))}  (also the scene name in the level editor)";
    }

    void Create()
    {
        UpdateForm();
        if (_create.Disabled) return;
        try
        {
            var p = LevelProject.Create(_app.Settings.EffectiveProjectsDir, _title.Text, _description.Text, _world, _weather);
            if (_superflat) { p.Superflat = true; p.Save(_app.Settings.BackupsToKeep); }
            _app.OpenEditor(p);
        }
        catch (Exception e) { Info(this, "Create level", $"Could not create the level:\n{e.Message}"); }
    }

    /// <summary>Esc = one page back (UX round 5, E); it asks when something was typed.</summary>
    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); OnEsc(); }
    }
    void OnEsc()
    {
        if (_title.Text.Trim().Length == 0 && _description.Text.Trim().Length == 0) { _app.ShowStart(); return; }
        Confirm(this, "Leave this page?", "The level is not created yet. What you typed is lost.", "Leave", _app.ShowStart, careful: true);
    }
}

/// <summary>A small cross-section of the ground: a thick dirt layer on the base floor, or the bare base floor (superflat).</summary>
public partial class GroundSwatch : Control
{
    readonly bool _flat;
    public GroundSwatch(bool flat) => _flat = flat;

    public override void _Draw()
    {
        var s = Size;
        DrawRect(new Rect2(Vector2.Zero, s), new Color(0.45f, 0.62f, 0.80f));                                   // sky
        float floorTop = s.Y * 0.78f;
        DrawRect(new Rect2(0, floorTop, s.X, s.Y - floorTop), new Color(0.80f, 0.62f, 0.38f));                  // base floor (sand tiles)
        for (float x = 8; x < s.X; x += 16) DrawLine(new Vector2(x, floorTop), new Vector2(x, s.Y), new Color(0, 0, 0, 0.15f), 1);
        if (!_flat)
        {
            DrawRect(new Rect2(0, s.Y * 0.42f, s.X, floorTop - s.Y * 0.42f), new Color(0.42f, 0.30f, 0.20f));   // dirt layer
            DrawRect(new Rect2(0, s.Y * 0.42f, s.X, 4), new Color(0.52f, 0.38f, 0.25f));
        }
        else
        {   // a dirt pile placed by hand
            DrawColoredPolygon(new[] { new Vector2(s.X * 0.55f, floorTop), new Vector2(s.X * 0.68f, s.Y * 0.55f), new Vector2(s.X * 0.8f, s.Y * 0.52f), new Vector2(s.X * 0.92f, floorTop) },
                               new Color(0.42f, 0.30f, 0.20f));
        }
        DrawRect(new Rect2(Vector2.Zero, s), UiTheme.Border, false, 1);
    }
}

/// <summary>A small painted sky for a weather preset: its sky colours, a sun or clouds, and rain, snow, fog or dust.</summary>
public partial class WeatherSwatch : Control
{
    readonly Weathers.Info _w;
    public WeatherSwatch(Weathers.Info w) => _w = w;

    public override void _Draw()
    {
        var s = Size;
        const int bands = 16;
        for (int i = 0; i < bands; i++)   // sky: top colour to horizon
            DrawRect(new Rect2(0, s.Y * 0.78f * i / bands, s.X, s.Y * 0.78f / bands + 1), _w.Top.Lerp(_w.Horizon, (float)i / (bands - 1)));
        DrawRect(new Rect2(0, s.Y * 0.78f, s.X, s.Y * 0.22f), new Color(0.36f, 0.42f, 0.30f).Lerp(_w.Horizon, 0.35f));   // ground
        var rng = new RandomNumberGenerator { Seed = (ulong)(_w.Preset * 7919 + 13) };
        if (_w.Sun > 0.9f) { DrawCircle(new Vector2(s.X * 0.75f, s.Y * 0.28f), 11, new Color(1f, 0.93f, 0.6f)); }
        else if (_w.Sun > 0.55f) DrawCircle(new Vector2(s.X * 0.75f, s.Y * 0.28f), 9, new Color(1f, 0.93f, 0.7f, 0.7f));
        int clouds = _w.Sun > 1.1f ? 0 : _w.Sun > 0.9f ? 2 : _w.Sun > 0.5f ? 3 : 5;
        var cloud = _w.Sun < 0.3f ? new Color(0.30f, 0.32f, 0.36f) : new Color(0.92f, 0.93f, 0.95f, 0.9f);
        for (int i = 0; i < clouds; i++)
        {
            var c = new Vector2(rng.RandfRange(0.1f, 0.9f) * s.X, rng.RandfRange(0.12f, 0.4f) * s.Y);
            DrawCircle(c, 8, cloud); DrawCircle(c + new Vector2(9, 2), 7, cloud); DrawCircle(c + new Vector2(-9, 3), 6, cloud);
        }
        if (_w.Fog > 0.005f)
            for (int i = 0; i < 4; i++) DrawRect(new Rect2(0, s.Y * (0.45f + i * 0.09f), s.X, 4), _w.FogColor with { A = 0.55f });
        int n = (int)(28 * _w.Amount);
        for (int i = 0; i < n; i++)
        {
            var p = new Vector2(rng.Randf() * s.X, rng.Randf() * s.Y * 0.95f);
            switch (_w.Falls)
            {
                case Weathers.Fall.Rain: DrawLine(p, p + new Vector2(-2, 7), new Color(0.8f, 0.88f, 1f, 0.8f), 1.2f); break;
                case Weathers.Fall.Snow: DrawCircle(p, 1.6f, Colors.White); break;
                case Weathers.Fall.Dust: DrawLine(p, p + new Vector2(6, 1), new Color(0.85f, 0.7f, 0.45f, 0.7f), 1.5f); break;
            }
        }
        if (_w.Thunder > 0)
            DrawPolyline(new[] { new Vector2(s.X * 0.3f, s.Y * 0.2f), new Vector2(s.X * 0.25f, s.Y * 0.45f), new Vector2(s.X * 0.32f, s.Y * 0.45f), new Vector2(s.X * 0.26f, s.Y * 0.72f) }, new Color(1f, 0.95f, 0.5f), 2f);
    }
}
