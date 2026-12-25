using System;
using System.IO;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// The first start's setup page (text size, DrainSim, your levels), and the settings: pages by topic on the left, one row a
/// setting (name, what it does, control). Works on a copy of the settings; Save takes over what was changed. With `close` it
/// lies over an open level (Esc > Settings): the folders cannot be changed there, Back and Save return to it.
/// </summary>
public partial class SetupScreen : Control
{
    readonly App _app;
    readonly bool _firstRun;
    readonly Action<bool> _close;   // over a level: called with true after Save
    readonly AppSettings _s;
    readonly AppSettings _before;   // as the page opened: only what differs from it is saved
    LineEdit _game, _scenes, _projects;
    Label _gameStatus, _scenesStatus, _projectsStatus;
    Button _save;

    sealed record Page(string Name, string About, Action<VBoxContainer> Build, Action<AppSettings> Reset) { public VBoxContainer Box; public Button Tab; }
    readonly System.Collections.Generic.List<Page> _pages = new();
    ScrollContainer _scroll;
    Label _pageAbout;
    Button _reset;
    static int _lastPage;   // the page looked at last opens again
    int _page;

    public SetupScreen(App app, bool firstRun, Action<bool> close = null)
    {
        _app = app;
        _close = close;
        _firstRun = firstRun;
        _s = app.Settings.Clone();
        if (firstRun) { _s.GameDir = ""; _s.ScenesDirOverride = ""; _s.ProjectsDir = ""; }   // empty until the detection below fills them (PO)
        else if (string.IsNullOrWhiteSpace(_s.ProjectsDir)) _s.ProjectsDir = AppSettings.DefaultProjectsDir();
        // C1: on first start the interface size comes from the screen (shown at once; saved with Continue)
        if (firstRun && (!_s.UiScaleSaved || App.Arg(OS.GetCmdlineUserArgs(), "--screen-height") != null)) _s.UiScale = app.DetectedUiScale();
        Fill(this);
        AddChild(close == null ? Backdrop(4) : Fill(new ColorRect { Color = UiTheme.Background with { A = 0.985f } }));

        _center = Margins(40, firstRun ? 32 : 26, 40, 0);
        AddChild(Fill(_center));
        var col = VBox(14);
        _center.AddChild(col);
        if (firstRun)
        {
            _scroll = Scroll(col, out var list);
            list.AddChild(Lbl("WELCOME", "HeaderSmall"));
            list.AddChild(Lbl("Set up the editor", "HeaderLarge"));
            list.AddChild(Lbl("Three things, once. Everything else (controls, autosave, ...) is under Settings, any time.", "Muted", wrap: true));
            // the size first, so the rest of the page is read at a size that suits (PO round 2)
            SizeRow(Card(list, "1   Text size"));
            var folders = Card(list, "2   DrainSim");
            GameRow(folders); ScenesRow(folders);
            // it follows from the DrainSim folder: only its status line on the first start (Settings can change it)
            var sc = _scenes.GetParent<Control>(); sc.Visible = ((Control)folders.GetChild(sc.GetIndex() - 1)).Visible = false;
            LevelsRow(Card(list, "3   Your levels"));
        }
        else
        {
            var head = HBox(16);
            var title = Lbl("Settings"); title.AddThemeFontSizeOverride("font_size", 34);
            head.AddChild(title);
            _pageAbout = Lbl("", "Muted"); _pageAbout.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            head.AddChild(_pageAbout);
            col.AddChild(head);
            var body = HBox(18); body.SizeFlagsVertical = SizeFlags.ExpandFill;
            col.AddChild(body);
            var tabs = VBox(4); tabs.CustomMinimumSize = new Vector2(210, 0);
            body.AddChild(tabs);
            _scroll = Scroll(body, out var list);
            _pages.Add(new("Files and saving", "where your levels are, how often they are saved", FilesPage, d => { _s.AutosaveMinutes = d.AutosaveMinutes; _s.BackupsToKeep = d.BackupsToKeep; _s.UndoSteps = d.UndoSteps; }));
            _pages.Add(new("Mouse and flying", "how the camera follows your hands", FlyingPage, _s.ResetFlying));
            _pages.Add(new("Keys", "every key and mouse button", KeysPage, _ => _s.KeyChanges = ""));
            _pages.Add(new("Building", "snapping, turning, placing and carrying", BuildingPage, _s.ResetBuilding));
            _pages.Add(new("Screen", "text size, key hints and what is drawn over the level", ScreenPage, _s.ResetScreen));
            _pages.Add(new("Graphics", "looks against speed", GraphicsPage, _s.ResetGraphics));
            _pages.Add(new("DrainSim and help", "playing your level, publishing it, the tutorial", PlayPage, d => { _s.TestSlot = d.TestSlot; _s.ShowTestTutorial = _s.ShowExportTutorial = true; }));
            var group = new ButtonGroup();
            for (int i = 0; i < _pages.Count; i++)
            {
                var p = _pages[i]; int n = i;
                p.Tab = Tab(p.Name, group); p.Tab.Pressed += () => ShowPage(n);
                tabs.AddChild(p.Tab);
                p.Box = VBox(14); p.Box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                list.AddChild(p.Box);
                p.Build(p.Box);
            }
        }

        // the buttons stay on screen at the bottom (the Continue button was below the fold at bigger sizes)
        var footer = new PanelContainer();
        footer.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = UiTheme.Background with { A = 0.9f }, BorderColor = UiTheme.Border, BorderWidthTop = 1 });
        footer.AnchorLeft = 0; footer.AnchorRight = 1; footer.AnchorTop = footer.AnchorBottom = 1;
        footer.GrowVertical = GrowDirection.Begin;
        AddChild(footer);
        _footer = Margins(40, 12, 40, 12);
        footer.AddChild(_footer);
        var buttons = HBox(12);
        _footer.AddChild(buttons);
        footer.Resized += () => _center.OffsetBottom = -footer.Size.Y;
        if (!firstRun) buttons.AddChild(Btn("Back", Leave, null, 140));
        _save = Btn(firstRun ? "Continue" : "Save", SaveAndLeave, "AccentButton", 180);
        buttons.AddChild(_save);
        _saveWhy = Lbl("", "Muted");
        _saveWhy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        buttons.AddChild(_saveWhy);
        if (!firstRun)
        {
            buttons.AddChild(Spacer());
            _reset = Btn("Reset this page", ResetPage, "FlatButton");
            _reset.TooltipText = "Every setting on this page as it was when the editor was new (kept only with Save)";
            buttons.AddChild(_reset);
        }
        Resized += FitColumn;
        Ready += FitColumn;
        // live: the page grows or shrinks at once, so the size can be judged before saving (kept only on Save)
        Ready += () => _app.ApplyScale(_s.UiScale);
        TreeExiting += () => _app.ApplyScale(_app.Settings.UiScale);
        Validate();
        _before = firstRun ? app.Settings.Clone() : _s.Clone();
        if (!firstRun) ShowPage(int.TryParse(App.Arg(OS.GetCmdlineUserArgs(), "--settings-page"), out int sp) ? sp : _lastPage);
        if (firstRun) Ready += () => GetTree().CreateTimer(0.4).Timeout += () => { if (IsInstanceValid(this)) Detect(false); };
    }

    // ---------------------------------------------------------------- the pages
    void FilesPage(VBoxContainer page)
    {
        var saving = Card(page, "Saving");
        Choice(saving, "Save by itself", "An autosave never replaces your own save.", AppSettings.AutosaveChoices, _s.AutosaveMinutes, m => m == 0 ? "Off" : m == 1 ? "Every minute" : $"Every {m} minutes", v => _s.AutosaveMinutes = v);
        Number(saving, "Older versions to keep", "Of each level: autosaves and earlier saves, under Esc › Earlier versions.", 1, 50, 1, _s.BackupsToKeep, v => _s.BackupsToKeep = (int)v, v => $"{v:0}");
        Choice(saving, "Undo steps", "How far back Ctrl+Z goes. More steps need more memory in big levels.", new[] { 50, 100, 200, 500, 1000 }, _s.UndoSteps, v => $"{v}", v => _s.UndoSteps = v);
        var folders = Card(page, "Folders");
        GameRow(folders); ScenesRow(folders); LevelsRow(folders);
        if (_close == null) return;
        folders.GetParent<Control>().Visible = false;   // the open level lives in them
        page.AddChild(Lbl("The folders can be changed from the start page, while no level is open.", "Muted", wrap: true));
    }

    void FlyingPage(VBoxContainer page)
    {
        var mouse = Card(page, "Mouse");
        Number(mouse, "Mouse speed", "How far the view turns.", 0.2, 3, 0.05, _s.MouseSensitivity, v => _s.MouseSensitivity = (float)v, v => $"{v:0.00}x");
        Switch(mouse, "Invert up and down", "Mouse forward looks down.", _s.InvertY, on => _s.InvertY = on);
        var fly = Card(page, "Flying");
        Switch(fly, "Fly where you look", "On: W also climbs and sinks. Off: W stays level, Space and Shift change the height.", _s.FlyAlongView, on => _s.FlyAlongView = on);
        var slow = Number(fly, "Speed at the start", "", 1, 50, 1, _s.FlySpeedMin, v => _s.FlySpeedMin = (float)v, v => $"{v:0} m/s");
        var fast = Number(fly, "Top speed", "Reached while you keep a key held.", 5, 200, 1, _s.FlySpeedMax, v => _s.FlySpeedMax = (float)v, v => $"{v:0} m/s");
        slow.ValueChanged += v => { if (fast.Value < v) fast.Value = v; };   // the start is never faster than the top: the other one moves along
        fast.ValueChanged += v => { if (slow.Value > v) slow.Value = v; };
        Number(fly, "Time to top speed", "0 = at once.", 0, 10, 0.5, _s.FlyRampSeconds, v => _s.FlyRampSeconds = (float)v, v => $"{v:0.0} s");
        float? gameFov = _s.Game.GameFov();
        Number(Card(page, "View"), "Field of view", gameFov.HasValue ? $"DrainSim is set to {gameFov:0}°." : "Counted like DrainSim's own setting.", 60, 140, 1, _s.Fov, v => _s.Fov = (float)v, v => $"{v:0}°");
    }

    void BuildingPage(VBoxContainer page)
    {
        var snap = Card(page, "Snapping and turning");
        Switch(snap, "Snap when a level opens", "G switches it while you build, Alt turns it round while held.", _s.SnapAtStart, on => _s.SnapAtStart = on);
        Choice(snap, "One wheel step turns", "While snapping is on. Without it: 1°.", AppSettings.TurnSteps, _s.TurnStep, v => $"{v:0.#}°", v => _s.TurnStep = v);
        Switch(snap, "Grid dots in every tool", "Off: only with the dirt and water tools. F3 switches them while you build.", _s.DotsAtStart, on => _s.DotsAtStart = on);
        var place = Card(page, "Placing and moving");
        Switch(place, "Put a piece away after placing it", "On: back to Select after each click. Off: it stays in your hand for the next one.", _s.SelectAfterPlacing, on => _s.SelectAfterPlacing = on);
        Number(place, "Hold to pull a row", "How long to hold the left button before a row starts.", 0.1, 1.5, 0.05, _s.RowHoldSeconds, v => _s.RowHoldSeconds = (float)v, v => $"{v:0.00} s");
        Number(place, "Hold to carry", "How long to hold it on a piece until Move picks it up.", 0.1, 1.5, 0.05, _s.CarryHoldSeconds, v => _s.CarryHoldSeconds = (float)v, v => $"{v:0.00} s");
        Number(place, "Reach of the dirt sweep", "Ground further away does not count as the area's corner.", 5, 200, 1, _s.DirtReachM, v => _s.DirtReachM = (float)v, v => $"{v:0} m");
        Switch(place, "View turns with a dragged arrow", "Experiment: the crosshair stays on the arrow you hold.", _s.CameraFollowsGizmo, on => _s.CameraFollowsGizmo = on);
        Switch(Card(page, "Prefabs"), "Show the rare ones in Tab", "The same as Advanced at the top of the Tab page.", _s.AdvancedPrefabs, on => _s.AdvancedPrefabs = on);
    }

    void ScreenPage(VBoxContainer page)
    {
        var text = Card(page, "Text and messages");
        SizeRow(text);
        Choice(text, "Key hints", "Where the keys of the current tool show.", Enumerable.Range(0, AppSettings.KeyHintNames.Length).ToArray(), _s.KeyHints, v => AppSettings.KeyHintNames[v], v => _s.KeyHints = v);
        Choice(text, "Messages go away", "The line under the level's name.", AppSettings.MessageChoices, _s.MessageSeconds, v => v == 0 ? "With the next one" : $"After {v} seconds", v => _s.MessageSeconds = v);
        var cross = Card(page, "Crosshair");
        Choice(cross, "Colour", "", Enumerable.Range(0, AppSettings.CrosshairColors.Length).ToArray(), _s.CrosshairColor, v => AppSettings.CrosshairColors[v].Name, v => _s.CrosshairColor = v);
        Number(cross, "Size", "", 0.5, 3, 0.25, _s.CrosshairScale, v => _s.CrosshairScale = (float)v, v => $"{v * 100:0}%");
        var over = Card(page, "Over the level");
        Switch(over, "Light beams", "Over the player start, the truck and the goal. Only in the editor.", _s.ShowBeams, on => _s.ShowBeams = on);
        Switch(over, "Frame rate", "At the top of the screen.", _s.ShowFps, on => _s.ShowFps = on);
        Switch(over, "Open levels in expert view", "Positions, dirt numbers, box colours. F2 switches it while you build.", _s.ExpertAtStart, on => _s.ExpertAtStart = on);
        int screens = DisplayServer.GetScreenCount();
        if (screens < 2) return;   // one screen: nothing to choose
        var names = Enumerable.Range(-1, screens + 1).ToArray();
        Choice(Card(page, "Window"), "Open the editor on", "From the next start on. F11 switches full screen.", names, _s.Screen < screens ? _s.Screen : -1,
            v => v < 0 ? "Main screen" : $"Screen {v + 1}: {DisplayServer.ScreenGetSize(v).X} x {DisplayServer.ScreenGetSize(v).Y}", v => _s.Screen = v);
    }

    void GraphicsPage(VBoxContainer page)
    {
        var look = Card(page, "Picture");
        Number(look, "Sharpness of the 3D view", "Lower is faster and blurrier. The text stays sharp.", 0.5, 1.5, 0.05, _s.RenderScale, v => _s.RenderScale = (float)v, v => $"{v * 100:0}%");
        Choice(look, "Smooth edges", "Against stair steps on edges.", new[] { 0, 1, 2, 3 }, _s.Msaa, v => v == 0 ? "Off (fastest)" : v == 2 ? "4x (standard)" : v == 3 ? "8x (slowest)" : "2x", v => _s.Msaa = v);
        Choice(look, "Shadows", "", new[] { 0, 1, 2 }, _s.Shadows, v => v switch { 0 => "Off (fastest)", 1 => "Near you", _ => "Everywhere (standard)" }, v => _s.Shadows = v);
        Switch(look, "Rain, snow and dust", "Falling weather while you build. The game has its own.", _s.ShowWeatherFall, on => _s.ShowWeatherFall = on);
        Switch(look, "Haze", "Off: far things stay clear in fog and storms too.", _s.ShowFog, on => _s.ShowFog = on);
        var speed = Card(page, "Frames");
        Choice(speed, "Frames per second", "Fewer keep the computer cooler and quieter.", AppSettings.FpsChoices, _s.FpsLimit, v => v == 0 ? "As the screen (standard)" : v < 0 ? "No limit" : $"{v}", v => _s.FpsLimit = v);
        Choice(speed, "In the background", "While another window is in front.", AppSettings.BackgroundFpsChoices, _s.BackgroundFps, v => $"{v}", v => _s.BackgroundFps = v);
        Switch(speed, "V-Sync", "Off: the mouse reacts a little faster, the picture may tear.", _s.VSync, on => _s.VSync = on);
    }

    void PlayPage(VBoxContainer page)
    {
        // test in game: the shared test slot Workshop map (docs/test-slot-workshop.md)
        var slot = Card(page, "Play in DrainSim (F5)");
        slot.AddChild(Lbl(Keys.Say("Subscribe to this Workshop map once. F5 puts your level into your own copy of it, so you can play it with the truck."), "Muted", wrap: true));
        var edit = new LineEdit { Text = _s.TestSlot, PlaceholderText = "Workshop link or id of the test slot map", SizeFlagsHorizontal = SizeFlags.ExpandFill }; EscFrom(edit, Leave);
        var wrong = Lbl(Keys.Say("This is no Workshop link or number: F5 will not find the map."), wrap: true);
        wrong.AddThemeColorOverride("font_color", UiTheme.Warning);
        void Check() => wrong.Visible = _s.TestSlot.Length > 0 && !_s.TestSlot.All(char.IsAsciiDigit);
        Check();
        edit.TextChanged += t =>
        {   // accept the page link or the bare number
            var m = System.Text.RegularExpressions.Regex.Match(t, @"(\d{6,})");
            _s.TestSlot = m.Success ? m.Groups[1].Value : t.Trim();
            Check();
        };
        var row = HBox(10);
        row.AddChild(edit);
        row.AddChild(Btn("Open Workshop page", () => { if (_s.TestSlot.Length > 0) OS.ShellOpen($"https://steamcommunity.com/sharedfiles/filedetails/?id={_s.TestSlot}"); }));
        slot.AddChild(row);
        slot.AddChild(wrong);
        var help = Card(page, "Help");
        Switch(help, "Explain Play in DrainSim", "Shows the steps each time before it starts.", _s.ShowTestTutorial, on => _s.ShowTestTutorial = on);
        Switch(help, "Explain publishing", "Shows the steps when you open Publish.", _s.ShowExportTutorial, on => _s.ShowExportTutorial = on);
        help.AddChild(Lbl("The tutorial is in every level under Esc › Tutorial.", "Muted", wrap: true));
    }

    // ---------------------------------------------------------------- keys
    readonly System.Collections.Generic.Dictionary<Act, (Button Key, Button Back, Label Note)> _keyRows = new();
    Act? _listen;          // the action that waits for its new key
    Key _listenModifier;   // Ctrl, Alt or Shift went down: alone, or with a key that follows?

    void KeysPage(VBoxContainer page)
    {
        _listen = null; _keyRows.Clear();
        page.AddChild(Lbl("Click a key, then press the new one: a key, a mouse button or the wheel, also together with Ctrl, Alt or Shift. Esc cancels, and always stays the key for the menu.", "Muted", wrap: true));
        foreach (var group in Keys.All.GroupBy(i => i.Group))
        {
            var card = Card(page, group.Key);
            foreach (var i in group)
            {
                if (card.GetChildCount() > 1) card.AddChild(new HSeparator());
                var row = HBox(12); row.CustomMinimumSize = new Vector2(0, 42);
                var words = VBox(0); words.SizeFlagsHorizontal = SizeFlags.ExpandFill; words.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                words.AddChild(Lbl(i.Name, wrap: true));
                if (i.About.Length > 0) words.AddChild(Lbl(i.About, "Muted", wrap: true));
                var note = Lbl("", wrap: true); note.AddThemeColorOverride("font_color", UiTheme.Warning); note.Visible = false;
                words.AddChild(note);
                row.AddChild(words);
                var act = i.Act;
                var back = Btn("Default", () => Bind(act, Keys.Of(act).Default), "FlatButton", 90);
                back.TooltipText = "Back to " + Keys.Name(i.Default);
                var key = Btn("", () => Listen(act), null, 200);
                back.FocusMode = key.FocusMode = FocusModeEnum.None;
                back.SizeFlagsVertical = key.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                row.AddChild(back); row.AddChild(key);
                card.AddChild(row);
                _keyRows[act] = (key, back, note);
            }
        }
        ShowKeys();
    }

    void ShowKeys()
    {
        var changed = Keys.Parse(_s.KeyChanges);
        foreach (var (act, row) in _keyRows)
        {
            var b = Keys.Get(changed, act);
            row.Key.Text = _listen == act ? "Press a key ..." : Keys.Name(b);
            if (_listen == act) row.Key.AddThemeColorOverride("font_color", UiTheme.Accent);
            else if (b.None) row.Key.AddThemeColorOverride("font_color", UiTheme.Warning);
            else row.Key.RemoveThemeColorOverride("font_color");
            row.Back.Modulate = changed.ContainsKey(act) ? Colors.White : Colors.Transparent;   // (keeps its room: the keys stay in line)
            row.Back.MouseFilter = changed.ContainsKey(act) ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        }
    }

    void Listen(Act a) { foreach (var r in _keyRows.Values) r.Note.Visible = false; _listen = a; _listenModifier = Key.None; ShowKeys(); }

    void Bind(Act a, Keys.Bind b)
    {
        foreach (var r in _keyRows.Values) r.Note.Visible = false;
        _listen = null;
        string say = Keys.Unfit(a, b);
        if (say == null) { var changed = Keys.Parse(_s.KeyChanges); say = Keys.Set(changed, a, b); _s.KeyChanges = Keys.Write(changed); }
        if (say != null) { _keyRows[a].Note.Text = say; _keyRows[a].Note.Visible = true; }
        ShowKeys();
    }

    /// <summary>While a row waits: the next key or button is its new one, whatever it does otherwise.</summary>
    public override void _Input(InputEvent e)
    {
        if (_listen is not Act a || !IsVisibleInTree()) return;
        if (e is InputEventMouseButton m)
        {   // a left click beside the row's own button only cancels (it would have become the new key)
            if (m.ButtonIndex == MouseButton.Left && !_keyRows[a].Key.GetGlobalRect().HasPoint(m.Position)) { if (m.Pressed) { _listen = null; ShowKeys(); } return; }
            GetViewport().SetInputAsHandled();
            if (m.Pressed) Bind(a, new(Key.None, m.ButtonIndex));
        }
        else if (e is InputEventKey { Echo: false } k)
        {
            GetViewport().SetInputAsHandled();
            var code = k.Keycode != Key.None ? k.Keycode : k.PhysicalKeycode;
            if (code == Key.Escape) { if (k.Pressed) { _listen = null; ShowKeys(); } return; }
            bool modifier = code is Key.Ctrl or Key.Alt or Key.Shift or Key.Meta;
            if (k.Pressed && modifier) _listenModifier = code;
            else if (k.Pressed) Bind(a, new(code, MouseButton.None, k.CtrlPressed, k.AltPressed, k.ShiftPressed));
            else if (code == _listenModifier) Bind(a, new(code));   // let go without another key: the modifier itself
        }
    }
    /// <summary>Self-tests: an action's row as it shows.</summary>
    public (string Key, string Note) KeyRow(Act a) => (_keyRows[a].Key.Text, _keyRows[a].Note.Visible ? _keyRows[a].Note.Text : "");
    public void PressKeyRow(Act a) => Listen(a);

    void ShowPage(int n)
    {
        if (_listen != null) { _listen = null; ShowKeys(); }
        _page = _lastPage = Math.Clamp(n, 0, _pages.Count - 1);
        for (int i = 0; i < _pages.Count; i++) { _pages[i].Box.Visible = i == _page; _pages[i].Tab.SetPressedNoSignal(i == _page); }
        _pageAbout.Text = _pages[_page].About;
        _scroll.ScrollVertical = 0;
    }
    /// <summary>Self-tests and pictures.</summary>
    public int PageCount => _pages.Count;
    public string PageName(int n) => _pages[n].Name;
    public void OpenPage(int n) => ShowPage(n);
    public AppSettings Edited => _s;

    void ResetPage()
    {
        var p = _pages[_page];
        p.Reset(new AppSettings());
        foreach (var c in p.Box.GetChildren()) { p.Box.RemoveChild(c); c.QueueFree(); }
        p.Build(p.Box);
        Validate();
    }

    /// <summary>Back and Esc: straight away when nothing was changed, else it asks (the changes were lost without a word).</summary>
    public void Leave()
    {
        if (_firstRun) return;
        if (_s.SameAs(_before)) { Go(); return; }
        var d = new ConfirmationDialog { Title = "Save your changes?", DialogText = "You changed settings and did not save them.", OkButtonText = "Save", CancelButtonText = "Keep editing", MinSize = new Vector2I(460, 0), Theme = UiTheme.Shared };
        d.AddButton("Do not save", true, "drop");
        d.CustomAction += _ => { d.QueueFree(); Go(); };
        d.Confirmed += () => { d.QueueFree(); SaveAndLeave(); };
        d.Canceled += () => d.QueueFree();
        AddChild(d);
        d.PopupCentered();
        void Go() { if (_close != null) _close(false); else _app.ShowStart(); }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (_close != null || _firstRun || e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;   // (over a level: EditorScreen)
        GetViewport().SetInputAsHandled();
        Leave();
    }

    double _look;
    public override void _Process(double delta)
    {
        if (_firstRun || (_look += delta) < 0.15) return;
        _look = 0;
        if (_s.Complete) { _saveWhy.Text = _s.SameAs(_before) ? "" : "Changed, not saved yet"; _saveWhy.AddThemeColorOverride("font_color", UiTheme.Warning); }
    }

    // ---------------------------------------------------------------- the rows
    static ScrollContainer Scroll(Container parent, out VBoxContainer list)
    {
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        parent.AddChild(scroll);
        if (OS.GetCmdlineUserArgs().Contains("--scroll-end"))   // dev: UI shots of the lower sections
            scroll.Ready += () => scroll.GetTree().CreateTimer(0.3).Timeout += () => scroll.ScrollVertical = (int)scroll.GetVScrollBar().MaxValue;
        var air = Margins(0, 0, 14, 20); air.SizeFlagsHorizontal = SizeFlags.ExpandFill;   // room beside the scroll bar
        scroll.AddChild(air);
        list = VBox(14);
        air.AddChild(list);
        return scroll;
    }

    static Button Tab(string text, ButtonGroup group)
    {
        var b = new Button { Text = text, ToggleMode = true, ButtonGroup = group, Alignment = HorizontalAlignment.Left, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 44) };
        StyleBoxFlat Look(Color bg, bool bar) { var x = UiTheme.Box(bg, null, 6, 0, 16, 8); if (bar) { x.BorderWidthLeft = 4; x.BorderColor = UiTheme.Accent; } return x; }
        b.AddThemeStyleboxOverride("normal", Look(Colors.Transparent, false));
        b.AddThemeStyleboxOverride("hover", Look(UiTheme.PanelRaised with { A = 0.6f }, false));
        b.AddThemeStyleboxOverride("pressed", Look(UiTheme.PanelRaised, true));
        b.AddThemeStyleboxOverride("hover_pressed", Look(UiTheme.PanelRaised, true));
        b.AddThemeColorOverride("font_color", UiTheme.Muted);
        return b;
    }

    static VBoxContainer Card(VBoxContainer parent, string title)
    {
        var card = new PanelContainer();
        parent.AddChild(card);
        var box = VBox(4);
        card.AddChild(box);
        var head = VBox(0); head.AddChild(Lbl(Keys.Say(title), "HeaderSmall")); head.AddChild(Gap(6));
        box.AddChild(head);
        return box;
    }

    const float ControlWidth = 300;
    /// <summary>One setting: its name with a line about it on the left, the control in a column of its own on the right.</summary>
    static void Row(VBoxContainer card, string name, string about, Control control)
    {
        if (card.GetChildCount() > 1) card.AddChild(new HSeparator());
        var row = HBox(24); row.CustomMinimumSize = new Vector2(0, 46);
        var words = VBox(0); words.SizeFlagsHorizontal = SizeFlags.ExpandFill; words.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        words.AddChild(Lbl(Keys.Say(name), wrap: true));
        if (about.Length > 0) words.AddChild(Lbl(Keys.Say(about), "Muted", wrap: true));   // the player's own keys (UX round 6)
        row.AddChild(words);
        control.CustomMinimumSize = new Vector2(control is CheckButton ? 110 : ControlWidth, 0); control.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(control);
        card.AddChild(row);
    }

    static void Switch(VBoxContainer card, string name, string about, bool on, Action<bool> set)
    {
        var sw = new CheckButton { ButtonPressed = on, FocusMode = FocusModeEnum.None, Text = on ? "On" : "Off", Alignment = HorizontalAlignment.Right };
        sw.Toggled += v => { sw.Text = v ? "On" : "Off"; set(v); };
        Row(card, name, about, sw);
    }

    static HSlider Number(VBoxContainer card, string name, string about, double min, double max, double step, double value, Action<double> set, Func<double, string> fmt)
    {
        var box = HBox(12);
        var slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = value, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, Scrollable = false };   // the wheel scrolls the page, it does not turn a setting
        var shown = Lbl(fmt(value)); shown.CustomMinimumSize = new Vector2(76, 0); shown.HorizontalAlignment = HorizontalAlignment.Right;
        slider.ValueChanged += v => { set(v); shown.Text = fmt(v); };
        box.AddChild(slider); box.AddChild(shown);
        Row(card, name, about, box);
        return slider;
    }

    static OptionButton Choice<T>(VBoxContainer card, string name, string about, T[] values, T value, Func<T, string> text, Action<T> set)
    {
        var o = new OptionButton { FocusMode = FocusModeEnum.None };
        if (!values.Contains(value)) values = values.Append(value).ToArray();   // set by hand in settings.json: kept
        foreach (var v in values) o.AddItem(text(v));
        o.Select(Array.IndexOf(values, value));
        o.ItemSelected += i => set(values[i]);
        Row(card, name, about, o);
        return o;
    }

    void SizeRow(VBoxContainer card)
    {
        float detected = _app.DetectedUiScale(), fits = _app.LargestScale();
        float now = AppSettings.UiScales.OrderBy(f => Math.Abs(f - _s.UiScale)).First();
        Choice(card, "Interface size", _firstRun ? "Picked for your screen. It changes at once." : "Text, buttons and panels. It changes at once.", AppSettings.UiScales, now,
            f => $"{f * 100:0}%" + (f > fits + 0.005f ? $"  (too big for this window: shows {fits * 100:0}%)" : Math.Abs(f - detected) < 0.01f ? "  (fits this screen)" : ""), f => { _s.UiScale = f; _app.ApplyScale(f); });
    }

    void GameRow(VBoxContainer card) => _game = FolderRow(card, "DrainSim folder", _s.GameDir, _firstRun ? "" : ".../steamapps/common/DrainSim", out _gameStatus,
        d => { _game.Text = d; Validate(); }, ("Detect", () => Detect(true)));
    void ScenesRow(VBoxContainer card) => _scenes = FolderRow(card, "SaveScenes folder (DrainSim's level editor maps)", _s.ScenesDirOverride, "", out _scenesStatus,
        d => { _scenes.Text = d; Validate(); }, ("Default", () => { _scenes.Text = ""; Validate(); }));
    void LevelsRow(VBoxContainer card) => _projects = FolderRow(card, "Project folder (where your levels are kept)", _s.ProjectsDir, _firstRun ? "" : AppSettings.DefaultProjectsDir(), out _projectsStatus,
        d => { _projects.Text = d; Validate(); }, null);

    MarginContainer _center, _footer;
    Label _saveWhy;
    float ColumnMax => _firstRun ? 920 : 1120;

    void FitColumn()
    {
        float w = Size.X, side = Math.Max(32, (w - ColumnMax) / 2);
        _center.AddThemeConstantOverride("margin_left", (int)side);
        _center.AddThemeConstantOverride("margin_right", (int)side);
        if (_footer != null) { _footer.AddThemeConstantOverride("margin_left", (int)side); _footer.AddThemeConstantOverride("margin_right", (int)side); }
    }

    /// <summary>Finds DrainSim (Steam libraries) and fills the empty fields from it: the SaveScenes folder follows the
    /// game, the project folder gets its default. `pressed`: the Detect button (says so when nothing is found).</summary>
    void Detect(bool pressed)
    {
        SetStatus(_gameStatus, "Looking for DrainSim in your Steam libraries…", UiTheme.Muted);
        var found = GamePaths.Detect();
        if (found != null) _game.Text = found;
        if (found != null && _projects.Text.Trim().Length == 0) _projects.Text = AppSettings.DefaultProjectsDir();
        Validate();
        if (found == null) SetStatus(_gameStatus, pressed ? "✗  Not found in your Steam libraries. Browse to the folder that contains DrainSim.exe." :
            "Not found by itself: Browse to the folder that contains DrainSim.exe (Steam › DrainSim › Manage › Browse local files).", UiTheme.Warning);
    }

    LineEdit FolderRow(VBoxContainer parent, string label, string value, string placeholder, out Label status,
                       Action<string> picked, (string text, Action act)? extra)
    {
        var edit = new LineEdit { Text = value ?? "", PlaceholderText = placeholder, SizeFlagsHorizontal = SizeFlags.ExpandFill }; EscFrom(edit, Leave);
        edit.TextChanged += _ => Validate();
        parent.AddChild(Lbl(label));
        var row = HBox(8);
        row.AddChild(edit);
        row.AddChild(Btn("Browse", () => PickFolder(this, label, edit.Text.Length > 0 ? edit.Text : edit.PlaceholderText, picked)));
        if (extra is var (text, act)) row.AddChild(Btn(text, act));
        parent.AddChild(row);
        status = Lbl("", "Muted", wrap: true);
        parent.AddChild(status);
        parent.AddChild(Gap(4));
        return edit;
    }

    static void SetStatus(Label l, string text, Color color)
    {
        l.Text = text;
        l.AddThemeColorOverride("font_color", color);
    }

    void Validate()
    {
        if (_game == null || _scenes == null || _projects == null) return;
        _s.GameDir = _game.Text.Trim();
        _s.ScenesDirOverride = _scenes.Text.Trim();
        _s.ProjectsDir = _projects.Text.Trim();

        if (_s.GameValid) SetStatus(_gameStatus, "✓  DrainSim found", UiTheme.Ok);
        else if (_s.GameDir.Length == 0) SetStatus(_gameStatus, _firstRun ? "Looking for DrainSim…" : "Choose the folder that contains DrainSim.exe (Steam › DrainSim › Manage › Browse local files).", _firstRun ? UiTheme.Muted : UiTheme.Warning);
        else SetStatus(_gameStatus, "✗  No DrainSim.exe in this folder", UiTheme.Error);

        _scenes.PlaceholderText = _s.GameValid ? _s.Game.SaveScenesDir : "";
        string scenes = _s.ScenesDir;
        if (scenes.Length == 0) SetStatus(_scenesStatus, "Follows from the DrainSim folder.", UiTheme.Muted);
        else if (Directory.Exists(scenes))
        {
            int n = Directory.GetFiles(scenes, "*.json").Count(f => !Path.GetFileName(f).StartsWith("00_Editor_Temp"));
            SetStatus(_scenesStatus, $"✓  {n} map(s) in DrainSim's SaveScenes folder: its level editor loads maps from there, and exports go there.", UiTheme.Ok);
        }
        else SetStatus(_scenesStatus, "Not there yet. DrainSim creates it when you save a map in its level editor once; the first export creates it too.", UiTheme.Warning);

        if (_s.ProjectsDir.Length == 0) SetStatus(_projectsStatus, _s.GameValid ? "Choose where your levels are kept." : "Filled in once DrainSim is found (or Browse).", _s.GameValid ? UiTheme.Warning : UiTheme.Muted);
        else if (Directory.Exists(_s.ProjectsDir))
            SetStatus(_projectsStatus, $"✓  {LevelProject.List(_s.ProjectsDir).Count} level(s)", UiTheme.Ok);
        else SetStatus(_projectsStatus, "New folder, created when you continue.", UiTheme.Muted);

        if (_save == null) return;   // (while the page is built)
        _save.Disabled = !_s.Complete;
        if (_saveWhy != null) _saveWhy.Text = _s.Complete ? "" : !_s.GameValid ? "needs the DrainSim folder" : "needs a project folder";
    }

    void SaveAndLeave()
    {
        Validate();
        if (!_s.Complete) return;
        try { Directory.CreateDirectory(_s.ProjectsDir); }
        catch (Exception e) { Info(this, "Project folder", $"Could not create the project folder:\n{e.Message}"); return; }
        _s.FlySpeedMax = Math.Max(_s.FlySpeedMin, _s.FlySpeedMax);
        _app.Settings.TakeChanges(_before, _s);
        if (_app.Settings.ProjectsDirRunOverride == null) _app.Settings.Save();   // (--projects: a run that leaves settings.json alone)
        _app.ApplyDisplaySettings();
        if (_close != null) { _close(true); return; }
        _app.ShowStart();
    }
}
