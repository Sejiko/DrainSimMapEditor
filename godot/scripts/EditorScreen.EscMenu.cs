using System;
using System.Threading.Tasks;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The Esc menu, the settings page opened from it, and what a changed setting does at once.</summary>
public partial class EditorScreen
{
    void BuildEscMenu()
    {
        _escMenu = Fill(new Control { Visible = false, Theme = UiTheme.Shared });
        _ui.AddChild(_escMenu);
        _escMenu.AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.6f } }));
        var center = Fill(new CenterContainer());
        _escMenu.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(420, 0) };
        center.AddChild(panel);
        var box = VBox(10);
        panel.AddChild(box);
        box.AddChild(Lbl("MENU", "HeaderSmall"));
        var t = _menuTitle = Lbl(_project.Title, "HeaderMedium");
        t.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(t);
        _menuWarning = Lbl("", wrap: true); _menuWarning.AddThemeColorOverride("font_color", UiTheme.Warning); _menuWarning.Visible = false;
        box.AddChild(_menuWarning);
        box.AddChild(Gap(6));
        // round 2, finding 5: playing is the main thing; the names say what each does
        box.AddChild(Btn("Resume", () => ToggleEscMenu(false)));
        var play = _playButton = Btn(Keys.Say(PlayLabel), () => { ToggleEscMenu(false); TestInGame(); }, "AccentButton");
        play.TooltipText = "Test your level in the game itself, with the truck and all tools. It goes into your copy of the test slot map; nothing is uploaded.";
        box.AddChild(play);
        var save = Btn("Save", () => _ = SaveProject());
        save.Disabled = _project.IsTemporary;
        box.AddChild(save);
        var vers = Btn("Earlier versions ...", OpenVersions);
        vers.Disabled = _project.IsTemporary;
        vers.TooltipText = "Load an autosave or an earlier save of this level";
        box.AddChild(vers);
        var quick = Btn("Preview in DrainSim's level editor", () => { ToggleEscMenu(false); ExportPreview(); });
        _previewButton = quick; ShowPreviewButton();
        box.AddChild(quick);
        var fin = Btn(PublishLabel, OpenFinish);
        fin.Disabled = _project.IsTemporary;
        fin.TooltipText = "Description, picture, checks, then export for the Workshop";
        _publishButton = fin;
        box.AddChild(fin);
        box.AddChild(Btn("Map settings", OpenMapSettings));
        // level-wide actions (the E ring had them; E now opens the aimed object's settings)
        var acts = new GridContainer { Columns = 2 };
        acts.AddThemeConstantOverride("h_separation", 8);
        acts.AddThemeConstantOverride("v_separation", 8);
        void Act(string text, Action a) { var b = Btn(text, () => { ToggleEscMenu(false); a(); }); b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; acts.AddChild(b); }
        Act("Show all hidden", () => ShowOrUnlockAll(true));
        Act("Unlock all", () => ShowOrUnlockAll(false));
        Act("Clear dirt", () => Confirm(_ui, "Clear dirt", "Remove all dirt (areas, blocks, brush strokes, blobs)? (Ctrl+Z brings them back)", "Clear", () => _dirt.Clear(), careful: true));
        Act("Tutorial", TutorialFromMenu);
        {
            var set = Btn("Settings", OpenSettingsPage);
            set.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            set.TooltipText = "Keys, mouse, fly speed, field of view, autosave, interface size";
            acts.AddChild(set);
        }
        {   // the key list's place (PO round 2): one click steps through bottom right / beside the crosshair / off; saved
            string Text() => $"Key hints: {AppSettings.KeyHintNames[Settings.KeyHints]}";
            Button hb = null;
            hb = Btn(Text(), () => { Settings.KeyHints = (Settings.KeyHints + 1) % AppSettings.KeyHintNames.Length; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); hb.Text = Text(); });
            _showKeyHints = () => hb.Text = Text();
            hb.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            hb.TooltipText = "Where the current tool's keys show while you edit";
            acts.AddChild(hb);
        }
        box.AddChild(acts);
        box.AddChild(Gap(4));
        box.AddChild(Btn(_project.IsTemporary ? "Exit to menu" : "Save and exit to menu", () => _ = ExitToMenu()));
        if (!_project.IsTemporary)
        {
            var discard = Btn("Exit without saving", () => Confirm(_ui, "Exit without saving",
                "Leave the level and throw away the changes since the last save?" + (Settings.AutosaveMinutes > 0 ? "\n(The autosaves stay under Earlier versions.)" : ""),
                "Exit without saving", () => _app.CloseEditor(), careful: true), "FlatButton");
            discard.AddThemeColorOverride("font_color", UiTheme.Error);
            box.AddChild(discard);
        }
    }

    Action _showKeyHints;
    Button _playButton;
    const string PlayLabel = "Play in DrainSim   (F5)";
    SetupScreen _settingsPage;
    bool _dotsBefore;
    bool SettingsPageOpen => _settingsPage != null && IsInstanceValid(_settingsPage);

    /// <summary>Esc > Settings (round 3, 41): the settings page over the open level, without the folders. Save applies it here
    /// at once; Back, Save and Esc return to the menu.</summary>
    void OpenSettingsPage()
    {
        if (SettingsPageOpen) return;
        _dotsBefore = Settings.DotsAtStart;
        _settingsPage = new SetupScreen(_app, false, saved => { if (saved) ApplySettings(); CloseSettingsPage(); }) { Theme = UiTheme.Shared };
        _ui.AddChild(_settingsPage);
    }

    void CloseSettingsPage() { if (SettingsPageOpen) _settingsPage.QueueFree(); _settingsPage = null; }

    /// <summary>What the editor took from the settings when it opened, once more.</summary>
    void ApplySettings()
    {
        // the texts that name keys
        _playButton.Text = Keys.Say(PlayLabel); _wheel.Key = Keys.Name(Act.Tools); FillWheel(); _hotbar.Refresh(); UpdateModeBadge();
        if (OnboardingActive) DrawOnbCard(false);
        if (Settings.DotsAtStart != _dotsBefore) { _spikesToggled = Settings.DotsAtStart; _spikeCell = null; }   // changed on the page: for this level too
        _camera.MinSpeed = Settings.FlySpeedMin; _camera.MaxSpeed = Math.Max(Settings.FlySpeedMin, Settings.FlySpeedMax);
        _camera.Sensitivity = 0.003f * Settings.MouseSensitivity;
        _camera.InvertY = Settings.InvertY; _camera.FlyAlongView = Settings.FlyAlongView; _camera.RampSeconds = Settings.FlyRampSeconds;
        FlyCamera.ApplyGameFov(_camera, Settings.Fov);
        GizmoViewFollows = Settings.CameraFollowsGizmo;
        _autosaveIn = Settings.AutosaveMinutes * 60;
        _showKeyHints?.Invoke();
        RefreshChips();
        ApplyLook();
        SetWeather(_project.Weather);
        _hotbar.Refresh();
        ShowStatus("Settings saved.");
    }

    /// <summary>The settings page's choices for the screen and the graphics.</summary>
    void ApplyLook()
    {
        _crosshair.Tint = AppSettings.CrosshairColors[Settings.CrosshairColor].Color; _crosshair.Big = Settings.CrosshairScale;
        _crosshair.QueueRedraw();
        if (_beacons != null) _beacons.Visible = Settings.ShowBeams;
        UpdateFpsLabel();
        if (GetNodeOrNull<DirectionalLight3D>("Sun") is not { } sun) return;
        sun.ShadowEnabled = Settings.Shadows > 0;
        sun.DirectionalShadowMaxDistance = Settings.Shadows == 1 ? 60 : 200;
        sun.DirectionalShadowMode = Settings.Shadows == 1 ? DirectionalLight3D.ShadowMode.Parallel2Splits : DirectionalLight3D.ShadowMode.Parallel4Splits;
    }

    Button _previewButton;
    /// <summary>The quick copy for DrainSim's level editor: off for a level or pak that is only for testing.</summary>
    void ShowPreviewButton()
    {
        string only = _objects == null ? null : TestOnlyText();
        _previewButton.Disabled = only != null;
        _previewButton.TooltipText = only ?? $"Copies the level as \"{PreviewScene}\" so you can look at it in DrainSim's own level editor, without the checks. The scene you publish stays as it is. No truck when played there.";
    }

    void ToggleEscMenu(bool show)
    {
        if (show) ShowPreviewButton();
        if (show) CancelDrag();   // whatever is being dragged goes back to where it was (it was dropped where it hung when the button came up)
        _escMenu.Visible = show;
        _camera.InputEnabled = !show;
        if (show) { _camera.StopLooking(); _dirt.ShowPreview(null); _water.ShowExact(); ShowMenuWarning(ClosedOpeningsText()); }   // PO: the exact water on Esc (and on export)
    }

    async Task ExitToMenu()
    {
        if (!_project.IsTemporary && !await SaveProject()) { SaveFailed(_saveError, () => _app.CloseEditor()); return; }   // it left without a word and the work was lost
        _app.CloseEditor();
    }
}
