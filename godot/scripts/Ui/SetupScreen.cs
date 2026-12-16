using System;
using System.IO;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// Setup page (first launch) and settings: folders, autosave, controls, display. Edits a copy of the settings and
/// stores it on Save / Continue.
/// </summary>
public partial class SetupScreen : Control
{
    readonly App _app;
    readonly bool _firstRun;
    readonly AppSettings _s;
    LineEdit _game, _scenes, _projects;
    Label _gameStatus, _scenesStatus, _projectsStatus;
    Button _save;

    public SetupScreen(App app, bool firstRun)
    {
        _app = app;
        _firstRun = firstRun;
        _s = app.Settings.Clone();
        if (string.IsNullOrWhiteSpace(_s.ProjectsDir)) _s.ProjectsDir = AppSettings.DefaultProjectsDir();
        Fill(this);
        AddChild(Backdrop(4));

        var scroll = Fill(new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled });
        AddChild(scroll);
        if (OS.GetCmdlineUserArgs().Contains("--scroll-end"))   // dev: UI shots of the lower sections
            scroll.Ready += () => scroll.GetTree().CreateTimer(0.3).Timeout += () => scroll.ScrollVertical = (int)scroll.GetVScrollBar().MaxValue;
        var center = Margins(96, 56, 96, 40);
        center.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(center);
        var col = VBox(14);
        col.CustomMinimumSize = new Vector2(860, 0);
        col.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        center.AddChild(col);

        col.AddChild(Lbl(firstRun ? "WELCOME" : "SETTINGS", "HeaderSmall"));
        col.AddChild(Lbl(firstRun ? "Set up the editor" : "Settings", "HeaderLarge"));
        if (firstRun)
            col.AddChild(Lbl("Pick your folders once. You can change everything later under Settings.", "Muted"));

        // folders
        var folders = Section(col, "Folders");
        _game = FolderRow(folders, "DrainSim folder", _s.GameDir, ".../steamapps/common/DrainSim", out _gameStatus,
            d => { _game.Text = d; Validate(); }, ("Detect", () => { _game.Text = GamePaths.Detect() ?? _game.Text; Validate(); }));
        _scenes = FolderRow(folders, "SaveScenes folder", _s.ScenesDirOverride, "", out _scenesStatus,
            d => { _scenes.Text = d; Validate(); }, ("Default", () => { _scenes.Text = ""; Validate(); }));
        _projects = FolderRow(folders, "Project folder", _s.ProjectsDir, AppSettings.DefaultProjectsDir(), out _projectsStatus,
            d => { _projects.Text = d; Validate(); }, null);

        // autosave
        var autosave = Section(col, "Autosave");
        var every = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        foreach (int m in AppSettings.AutosaveChoices) every.AddItem(m == 0 ? "Off" : m == 1 ? "Every minute" : $"Every {m} minutes");
        every.Select(Math.Max(0, Array.IndexOf(AppSettings.AutosaveChoices, _s.AutosaveMinutes)));
        every.ItemSelected += i => _s.AutosaveMinutes = AppSettings.AutosaveChoices[i];
        Row(autosave, "Save automatically", every, null);
        var keep = new SpinBox { MinValue = 1, MaxValue = 50, Value = _s.BackupsToKeep, Suffix = "versions", CustomMinimumSize = new Vector2(220, 0) };
        keep.ValueChanged += v => _s.BackupsToKeep = (int)v;
        Row(autosave, "Backups to keep", keep, Lbl("Older versions of each level, in its backups folder.", "Muted"));

        // controls
        var controls = Section(col, "Controls");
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
        var slot = Section(col, "Test in game");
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
        var noteText = Lbl("Subscribe to this map once. Esc > Test in game puts your level into your own copy of it, so you can play it with the truck.", "Muted", wrap: true);
        noteText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        slotNote.AddChild(noteText);
        slot.AddChild(slotNote);

        // display
        var display = Section(col, "Display");
        var scale = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        float[] scales = { 0.75f, 0.9f, 1f, 1.15f, 1.25f, 1.5f, 1.75f, 2f };
        foreach (var f in scales) scale.AddItem($"{f * 100:0}%");
        scale.Select(Math.Max(0, Array.FindIndex(scales, f => Math.Abs(f - _s.UiScale) < 0.01f)));
        scale.ItemSelected += i => _s.UiScale = scales[i];
        Row(display, "Interface size", scale, null);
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

        // buttons
        var buttons = HBox(12);
        col.AddChild(Gap(4));
        col.AddChild(buttons);
        if (!firstRun) buttons.AddChild(Btn("Back", app.ShowStart, null, 140));
        _save = Btn(firstRun ? "Continue" : "Save", SaveAndLeave, "AccentButton", 180);
        buttons.AddChild(_save);
        Validate();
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
        var row = HBox(8);
        var l = Lbl(label);
        l.CustomMinimumSize = new Vector2(200, 0);
        row.AddChild(l);
        row.AddChild(edit);
        row.AddChild(Btn("Browse", () => PickFolder(this, label, edit.Text.Length > 0 ? edit.Text : edit.PlaceholderText, picked)));
        if (extra is var (text, act)) row.AddChild(Btn(text, act));
        parent.AddChild(row);
        status = Lbl("", "Muted");
        var indent = HBox(12);
        indent.AddChild(HGap(200));
        indent.AddChild(status);
        parent.AddChild(indent);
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
        else if (_s.GameDir.Length == 0) SetStatus(_gameStatus, "Choose the folder that contains DrainSim.exe (Steam > DrainSim > Manage > Browse local files).", UiTheme.Warning);
        else SetStatus(_gameStatus, "✗  No DrainSim.exe in this folder", UiTheme.Error);

        _scenes.PlaceholderText = _s.GameValid ? _s.Game.SaveScenesDir : "found from the DrainSim folder";
        string scenes = _s.ScenesDir;
        if (scenes.Length == 0) SetStatus(_scenesStatus, "Set the DrainSim folder first.", UiTheme.Muted);
        else if (Directory.Exists(scenes))
        {
            int n = Directory.GetFiles(scenes, "*.json").Count(f => !Path.GetFileName(f).StartsWith("00_Editor_Temp"));
            SetStatus(_scenesStatus, $"✓  {n} map(s). DrainSim's level editor loads its maps from here; exports go here.", UiTheme.Ok);
        }
        else SetStatus(_scenesStatus, "Not there yet. DrainSim creates it when you save a map in its level editor once; the first export creates it too.", UiTheme.Warning);

        if (_s.ProjectsDir.Length == 0) SetStatus(_projectsStatus, "Choose where your levels are kept.", UiTheme.Warning);
        else if (Directory.Exists(_s.ProjectsDir))
            SetStatus(_projectsStatus, $"✓  {LevelProject.List(_s.ProjectsDir).Count} level(s)", UiTheme.Ok);
        else SetStatus(_projectsStatus, "New folder, created when you continue.", UiTheme.Muted);

        _save.Disabled = !_s.Complete;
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
        _app.Settings.Screen = _s.Screen;
        _app.Settings.Save();
        _app.ApplyDisplaySettings();
        _app.ShowStart();
    }
}
