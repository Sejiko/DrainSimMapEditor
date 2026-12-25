using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>The rows the settings pages are built from, and the folder rows' checks.</summary>
public partial class SetupScreen
{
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

    /// <summary>A block of settings. `reset`: puts this block's settings back to the given ones (the button in its corner).</summary>
    VBoxContainer Card(VBoxContainer parent, string title, Action<AppSettings> reset = null)
    {
        var card = new PanelContainer();
        parent.AddChild(card);
        var box = VBox(4);
        card.AddChild(box);
        var head = VBox(0); var line = HBox(12); head.AddChild(line); head.AddChild(Gap(6));
        var name = Lbl(Keys.Say(title), "HeaderSmall"); name.SizeFlagsHorizontal = SizeFlags.ExpandFill; name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(name);
        if (reset != null && !_firstRun)
        {
            var b = Btn("Reset to defaults", () => { reset(new AppSettings()); RebuildPage(); }, "FlatButton");
            b.FocusMode = FocusModeEnum.None; b.AddThemeFontSizeOverride("font_size", 14);
            b.TooltipText = $"Only \"{Keys.Say(title)}\". Kept once you press Save.";
            line.AddChild(b); _resets.Add((b, reset));
            ShowReset(b, reset);
        }
        box.AddChild(head);
        return box;
    }
    readonly System.Collections.Generic.List<(Button Button, Action<AppSettings> Reset)> _resets = new();

    /// <summary>Grey while there is nothing to put back.</summary>
    void ShowReset(Button b, Action<AppSettings> reset)
    {   // what the block's own reset would change
        var now = _s; var probe = _s.Clone();
        try { _s = probe; reset(new AppSettings()); } finally { _s = now; }
        bool same = probe.SameAs(now);
        b.Disabled = same;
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
        var o = new OptionButton { FocusMode = FocusModeEnum.None };
        var sizes = new List<(float Value, string Text)>();
        void Fill()
        {
            if (!IsInstanceValid(o)) return;
            (sizes, int at) = SizeChoices(_app.LargestScale(), _s.UiScale, _app.DetectedUiScale());
            o.Clear(); foreach (var (_, text) in sizes) o.AddItem(text);
            o.Select(at);
        }
        Fill();
        o.ItemSelected += i => { _s.UiScale = sizes[(int)i].Value; _app.ApplyScale(_s.UiScale); };
        var window = _app.GetTree().Root; void Resized() => Callable.From(Fill).CallDeferred();   // a bigger window has more to choose from
        window.SizeChanged += Resized; o.TreeExiting += () => window.SizeChanged -= Resized;
        Row(card, "Interface size", _firstRun ? "Picked for your screen. It changes at once." : "Text, buttons and panels. It changes at once.", o);
    }

    /// <summary>The interface sizes to choose from: the steps that fit the window, and last the largest it can show. A larger saved
    /// size stays saved behind that last one, for a bigger window. With the entry in use.</summary>
    public static (List<(float Value, string Text)> Sizes, int At) SizeChoices(float fits, float now, float recommended)
    {
        var all = AppSettings.UiScales; now = all.OrderBy(f => Math.Abs(f - now)).First();
        bool whole = fits >= all[^1];
        var list = all.Where(f => whole || f < fits * 0.97f).Select(f => (f, $"{f * 100:0}%" + (Math.Abs(f - recommended) < 0.01f ? "  (recommended)" : ""))).ToList();
        int at = list.FindIndex(x => x.f == now);
        if (!whole)
        {
            float last = at < 0 ? now : all.First(f => f >= fits * 0.97f);
            list.Add((last, $"{Math.Min(last, fits) * 100:0}%  (largest for this window)"));
            if (at < 0) at = list.Count - 1;
        }
        return (list, at);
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
        if (_firstRun && !_app.Settings.TourSeen) _app.AskTutorial();
    }
}
