using System;
using System.IO;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// Setup page (first launch) and settings: folders, autosave, controls, display. Edits a copy of the settings and
/// stores it on Save / Continue. With `close` it lies over an open level (Esc > Settings): no folders, Back and Save return there.
/// </summary>
public partial class SetupScreen : Control
{
    readonly App _app;
    readonly bool _firstRun;
    readonly Action<bool> _close;   // over a level: called with true after Save
    readonly AppSettings _s;
    LineEdit _game, _scenes, _projects;
    Label _gameStatus, _scenesStatus, _projectsStatus;
    Button _save;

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
        AddChild(close == null ? Backdrop(4) : Fill(new ColorRect { Color = UiTheme.Background with { A = 0.93f } }));

        var scroll = Fill(new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled });
        AddChild(scroll);
        if (OS.GetCmdlineUserArgs().Contains("--scroll-end"))   // dev: UI shots of the lower sections
            scroll.Ready += () => scroll.GetTree().CreateTimer(0.3).Timeout += () => scroll.ScrollVertical = (int)scroll.GetVScrollBar().MaxValue;
        // one centred column, at most ColumnMax wide; narrower windows (or a big interface size) shrink it, nothing
        // is cut off at the right any more
        _center = Margins(40, 48, 40, 40);
        _center.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_center);
        var col = VBox(16);
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _center.AddChild(col);
        Resized += FitColumn;
        Ready += FitColumn;

        col.AddChild(Lbl(firstRun ? "WELCOME" : "SETTINGS", "HeaderSmall"));
        col.AddChild(Lbl(firstRun ? "Set up the editor" : "Settings", "HeaderLarge"));
        if (firstRun)
            col.AddChild(Lbl("Three things, once. Everything else (controls, autosave, ...) is under Settings, any time.", "Muted", wrap: true));

        // folders
        var folders = Section(col, firstRun ? "2   DrainSim" : "Folders");
        _game = FolderRow(folders, "DrainSim folder", _s.GameDir, firstRun ? "" : ".../steamapps/common/DrainSim", out _gameStatus,
            d => { _game.Text = d; Validate(); }, ("Detect", () => Detect(true)));
        _scenes = FolderRow(folders, "SaveScenes folder (DrainSim's level editor maps)", _s.ScenesDirOverride, "", out _scenesStatus,
            d => { _scenes.Text = d; Validate(); }, ("Default", () => { _scenes.Text = ""; Validate(); }));
        if (firstRun)
        {   // it follows from the DrainSim folder: only its status line on the first start (Settings can change it)
            var sc = _scenes.GetParent<Control>();
            var label = (Control)folders.GetChild(sc.GetIndex() - 1);
            sc.Visible = label.Visible = false;
        }
        var levels = firstRun ? Section(col, "3   Your levels") : folders;
        _projects = FolderRow(levels, "Project folder (where your levels are kept)", _s.ProjectsDir, firstRun ? "" : AppSettings.DefaultProjectsDir(), out _projectsStatus,
            d => { _projects.Text = d; Validate(); }, null);

        if (close != null) folders.GetParent<Control>().Visible = false;   // the open level lives in them: changed from the start menu

        // the rest: Settings only (the first start asks just the three things)
        var more = VBox(16);
        col.AddChild(more);
        more.Visible = !firstRun;
        // autosave
        var autosave = Section(more, "Autosave");
        var every = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        foreach (int m in AppSettings.AutosaveChoices) every.AddItem(m == 0 ? "Off" : m == 1 ? "Every minute" : $"Every {m} minutes");
        every.Select(Math.Max(0, Array.IndexOf(AppSettings.AutosaveChoices, _s.AutosaveMinutes)));
        every.ItemSelected += i => _s.AutosaveMinutes = AppSettings.AutosaveChoices[i];
        Row(autosave, "Save automatically", every, null);
        var keep = new SpinBox { MinValue = 1, MaxValue = 50, Value = _s.BackupsToKeep, Suffix = "versions", CustomMinimumSize = new Vector2(220, 0) };
        keep.ValueChanged += v => _s.BackupsToKeep = (int)v;
        Row(autosave, "Backups to keep", keep, Lbl("Older versions of each level, in its backups folder.", "Muted"));

        // controls
        var controls = Section(more, "Controls");
        SliderRow(controls, "Mouse sensitivity", 0.2, 3, 0.05, _s.MouseSensitivity, v => _s.MouseSensitivity = (float)v, v => $"{v:0.00}x");
        var invert = new CheckBox { Text = "Invert mouse up/down", ButtonPressed = _s.InvertY };
        invert.Toggled += on => _s.InvertY = on;
        Row(controls, "", invert, null);
        var along = new CheckBox { Text = "Fly where you look (W also climbs and sinks). Off: level flying, Space / Shift change the height", ButtonPressed = _s.FlyAlongView };
        along.Toggled += on => _s.FlyAlongView = on;
        Row(controls, "", along, null);
        SliderRow(controls, "Fly speed at start", 1, 50, 1, _s.FlySpeedMin, v => _s.FlySpeedMin = (float)v, v => $"{v:0} m/s");
        SliderRow(controls, "Fly speed after 3.5 s", 5, 200, 1, _s.FlySpeedMax, v => _s.FlySpeedMax = (float)v, v => $"{v:0} m/s   (speeds up while you keep moving)");
        SliderRow(controls, "Dirt sweep reach", 5, 200, 1, _s.DirtReachM, v => _s.DirtReachM = (float)v, v => $"{v:0} m   (how far aimed ground counts as the dirt area's corner)");
        float? gameFov = _s.Game.GameFov();
        SliderRow(controls, "Field of view", 60, 140, 1, _s.Fov, v => _s.Fov = (float)v,
            v => $"{v:0}°" + (gameFov.HasValue ? $"   (DrainSim is set to {gameFov:0}°)" : "   (like DrainSim's setting)"));

        // test in game: the shared test slot Workshop map (docs/test-slot-workshop.md)
        var slot = Section(more, "Play in DrainSim");
        var slotEdit = new LineEdit { Text = _s.TestSlot, PlaceholderText = "Workshop link or id of the test slot map", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        slotEdit.TextChanged += t =>
        {   // accept the page link or the bare number
            var m = System.Text.RegularExpressions.Regex.Match(t, @"(\d{6,})");
            _s.TestSlot = m.Success ? m.Groups[1].Value : t.Trim();
        };
        var openPage = Btn("Open Workshop page", () => { if (_s.TestSlot.Length > 0) OS.ShellOpen($"https://steamcommunity.com/sharedfiles/filedetails/?id={_s.TestSlot}"); }, "FlatButton");
        var slotRow = HBox(10);
        slotRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        slotRow.AddChild(slotEdit);
        slotRow.AddChild(openPage);
        Row(slot, "Test slot map", slotRow, null);
        // the note goes on its own line under the box: in the row it got no width and wrapped after every letter
        var slotNote = HBox(12);
        slotNote.AddChild(HGap(200));
        var noteText = Lbl("Subscribe to this map once. Esc > Play in DrainSim puts your level into your own copy of it, so you can play it with the truck.", "Muted", wrap: true);
        noteText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        slotNote.AddChild(noteText);
        slot.AddChild(slotNote);

        // display
        var display = Section(firstRun ? col : more, firstRun ? "1   Text size" : "Display");
        var scale = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        float[] scales = AppSettings.UiScales;
        float detected = _app.DetectedUiScale();
        foreach (var f in scales) scale.AddItem($"{f * 100:0}%" + (Math.Abs(f - detected) < 0.01f ? "  (fits this screen)" : ""));
        int cur = Array.FindIndex(scales, f => Math.Abs(f - _s.UiScale) < 0.01f);
        if (cur < 0) cur = Array.FindIndex(scales, f => Math.Abs(f - detected) < 0.01f);
        scale.Select(Math.Max(0, cur));
        // live: the page grows or shrinks at once, so the size can be judged before saving (kept only on Save)
        scale.ItemSelected += i => { _s.UiScale = scales[i]; GetTree().Root.ContentScaleFactor = scales[i]; };
        Ready += () => GetTree().Root.ContentScaleFactor = Math.Clamp(_s.UiScale, 0.5f, 3f);
        TreeExiting += () => { if (GetTree()?.Root is Window r) r.ContentScaleFactor = Math.Clamp(_app.Settings.UiScale, 0.5f, 3f); };
        Row(display, "Interface size", scale, Lbl(_firstRun ? "picked for your screen; it changes at once" : "it changes at once", "Muted"));
        if (!firstRun)
        {   // the tool's key list (PO round 2); also in the editor's Esc menu
            var hints = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
            foreach (var n in AppSettings.KeyHintNames) hints.AddItem(n);
            hints.Select(_s.KeyHints);
            hints.ItemSelected += i => _s.KeyHints = (int)i;
            Row(display, "Key hints", hints, Lbl("the current tool's keys while you edit", "Muted"));
        }
        var screen = new OptionButton { CustomMinimumSize = new Vector2(320, 0) };
        screen.AddItem("Main screen", 0);
        int screens = DisplayServer.GetScreenCount();
        for (int i = 0; i < screens; i++)
        {
            var size = DisplayServer.ScreenGetSize(i);
            screen.AddItem($"Screen {i + 1}: {size.X} x {size.Y}" + (i == DisplayServer.GetPrimaryScreen() ? " (main)" : ""), i + 1);
        }
        screen.Select(_s.Screen >= 0 && _s.Screen < screens ? _s.Screen + 1 : 0);
        screen.ItemSelected += i => _s.Screen = (int)i - 1;
        Row(display, "Open the editor on", screen, null);
        if (screens < 2) screen.GetParent<Control>().Visible = false;   // one screen: nothing to choose
        // experimental (round 2, finding 7): off by default, saved
        var exp = Section(more, "Experimental");
        var camFollow = new CheckBox { Text = "Camera follows the Move gizmo while dragging", ButtonPressed = _s.CameraFollowsGizmo, FocusMode = FocusModeEnum.None };
        camFollow.Toggled += on => _s.CameraFollowsGizmo = on;
        exp.AddChild(camFollow);
        exp.AddChild(Lbl("The view turns with the drag so the crosshair stays on the arrow you hold. Try it and tell us.", "Muted", wrap: true));

        // first start: the size first, so the rest of the page is read at a size that suits (PO round 2)
        if (firstRun) col.MoveChild(display.GetParent(), folders.GetParent().GetIndex());
        else col.MoveChild(more, folders.GetParent().GetIndex() + 1);

        // buttons
        // the buttons stay on screen at the bottom (the Continue button was below the fold at bigger sizes)
        var footer = new PanelContainer { ThemeTypeVariation = "Overlay" };
        footer.AnchorLeft = 0; footer.AnchorRight = 1; footer.AnchorTop = footer.AnchorBottom = 1;
        footer.GrowVertical = GrowDirection.Begin;
        AddChild(footer);
        _footer = Margins(40, 12, 40, 12);
        footer.AddChild(_footer);
        var buttons = HBox(12);
        _footer.AddChild(buttons);
        footer.Resized += () => scroll.OffsetBottom = -footer.Size.Y;
        if (!firstRun) buttons.AddChild(Btn("Back", () => { if (_close != null) _close(false); else app.ShowStart(); }, null, 140));
        _save = Btn(firstRun ? "Continue" : "Save", SaveAndLeave, "AccentButton", 180);
        buttons.AddChild(_save);
        _saveWhy = Lbl("", "Muted");
        _saveWhy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        buttons.AddChild(_saveWhy);
        Validate();
        if (firstRun) Ready += () => GetTree().CreateTimer(0.4).Timeout += () => { if (IsInstanceValid(this)) Detect(false); };
    }

    MarginContainer _center, _footer;
    Label _saveWhy;
    const float ColumnMax = 920;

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

    static VBoxContainer Section(VBoxContainer parent, string title)
    {
        var card = new PanelContainer();
        parent.AddChild(card);
        var box = VBox(10);
        card.AddChild(box);
        box.AddChild(Lbl(title, "HeaderMedium"));
        return box;
    }

    static void Row(VBoxContainer parent, string label, Control control, Control after)
    {
        var row = HBox(12);
        var l = Lbl(label);
        l.CustomMinimumSize = new Vector2(200, 0);
        row.AddChild(l);
        row.AddChild(control);
        if (control is CheckBox cb) { cb.AutowrapMode = TextServer.AutowrapMode.WordSmart; cb.SizeFlagsHorizontal = SizeFlags.ExpandFill; }
        if (after is Label al) { al.AutowrapMode = TextServer.AutowrapMode.WordSmart; al.SizeFlagsHorizontal = SizeFlags.ExpandFill; al.CustomMinimumSize = new Vector2(120, 0); }   // long notes wrap: they pushed the page past the window
        if (after != null) row.AddChild(after);
        parent.AddChild(row);
    }

    static void SliderRow(VBoxContainer parent, string label, double min, double max, double step, double value, Action<double> set, Func<double, string> fmt)
    {
        var slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = value, CustomMinimumSize = new Vector2(320, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var shown = Lbl(fmt(value));
        slider.ValueChanged += v => { set(v); shown.Text = fmt(v); };
        Row(parent, label, slider, shown);
    }

    LineEdit FolderRow(VBoxContainer parent, string label, string value, string placeholder, out Label status,
                       Action<string> picked, (string text, Action act)? extra)
    {
        var edit = new LineEdit { Text = value ?? "", PlaceholderText = placeholder, SizeFlagsHorizontal = SizeFlags.ExpandFill };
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

        _save.Disabled = !_s.Complete;
        if (_saveWhy != null) _saveWhy.Text = _s.Complete ? "" : !_s.GameValid ? "needs the DrainSim folder" : "needs a project folder";
    }

    void SaveAndLeave()
    {
        Validate();
        if (!_s.Complete) return;
        try { Directory.CreateDirectory(_s.ProjectsDir); }
        catch (Exception e) { Info(this, "Project folder", $"Could not create the project folder:\n{e.Message}"); return; }
        _s.ProjectsDirRunOverride = _app.Settings.ProjectsDirRunOverride;
        _app.Settings.GameDir = _s.GameDir;
        _app.Settings.ScenesDirOverride = _s.ScenesDirOverride;
        _app.Settings.ProjectsDir = _s.ProjectsDir;
        _app.Settings.AutosaveMinutes = _s.AutosaveMinutes;
        _app.Settings.BackupsToKeep = _s.BackupsToKeep;
        _app.Settings.MouseSensitivity = _s.MouseSensitivity;
        _app.Settings.InvertY = _s.InvertY;
        _app.Settings.FlyAlongView = _s.FlyAlongView;
        _app.Settings.TestSlot = _s.TestSlot;
        _app.Settings.FlySpeedMin = _s.FlySpeedMin;
        _app.Settings.DirtReachM = _s.DirtReachM;
        _app.Settings.FlySpeedMax = Math.Max(_s.FlySpeedMin, _s.FlySpeedMax);
        _app.Settings.Fov = _s.Fov;
        _app.Settings.UiScale = _s.UiScale;
        _app.Settings.CameraFollowsGizmo = _s.CameraFollowsGizmo;
        _app.Settings.KeyHints = _s.KeyHints;
        _app.Settings.Screen = _s.Screen;
        _app.Settings.Save();
        if (_close != null) { GetTree().Root.ContentScaleFactor = Math.Clamp(_s.UiScale, 0.5f, 3f); _close(true); return; }
        _app.ApplyDisplaySettings();
        _app.ShowStart();
    }
}
