using System.Linq;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// "Finish level": description, preview picture (taken in the editor from an angle the user picks, or an image file),
/// checks, then export and the steps to publish from DrainSim's level editor.
/// </summary>
public partial class EditorScreen
{
    Control _finish, _finishBody, _photo;
    TextEdit _finishDescription;
    TextureRect _finishPicture;
    Label _finishPictureNote;
    VBoxContainer _finishChecks;
    Button _finishExport, _removePicture;
    ScrollContainer _finishScroll;

    bool FinishOpen => (_finish?.Visible ?? false) || (_photo?.Visible ?? false);

    void BuildFinish()
    {
        _finish = Fill(new Control { Visible = false, Theme = UiTheme.Shared });
        _ui.AddChild(_finish);
        _finish.AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.7f } }));
        var center = Fill(new CenterContainer());
        _finish.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(880, 0) };
        center.AddChild(panel);
        _finishBody = VBox(8);
        panel.AddChild(_finishBody);
        BuildPhotoMode();
    }

    void OpenFinish()
    {
        DropExample(); GroundBack();
        if (_project.IsTemporary) return;
        _escMenu.Visible = false;
        _camera.StopLooking();
        _camera.InputEnabled = false;
        _dragStart = null; _dirt.ShowPreview(null);
        if (Settings.ShowExportTutorial) ShowTutorialAsk(); else ShowFinishForm();
        _finish.Visible = true;
    }

    void CloseFinish()
    {
        _finish.Visible = false;
        _camera.InputEnabled = true;
    }

    void ClearFinishBody()
    {
        foreach (var c in _finishBody.GetChildren()) { _finishBody.RemoveChild(c); c.QueueFree(); }
    }

    // ---------------------------------------------------------------- the form
    void ShowFinishForm()
    {
        ClearFinishBody(); _finishTall = 0;
        var b = _finishBody;
        var title = Lbl($"Publish \"{_project.Title}\"", "HeaderMedium");
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        b.AddChild(title);
        b.AddChild(Lbl($"Scene name in DrainSim: {SceneName}", "Muted"));

        // everything from here to the buttons scrolls when the window is too low, so the buttons always stay on screen
        _finishScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        b.AddChild(_finishScroll);
        var form = VBox(8);
        form.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _finishScroll.AddChild(form);
        b = form;

        // description
        b.AddChild(Gap(2));
        b.AddChild(Lbl("Description", "HeaderSmall"));
        AddDescription(b);

        // preview picture
        b.AddChild(Gap(2));
        b.AddChild(Lbl("Preview picture", "HeaderSmall"));
        var row = HBox(16);
        b.AddChild(row);
        var frame = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        _finishPicture = Picture(null, new Vector2(320, 180));
        _finishPicture.MouseFilter = Control.MouseFilterEnum.Stop; _finishPicture.MouseDefaultCursorShape = Control.CursorShape.PointingHand; _finishPicture.TooltipText = "Click to see it large";
        _finishPicture.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) ZoomPicture(); };
        frame.AddChild(_finishPicture);
        row.AddChild(frame);
        var side = VBox(8);
        side.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(side);
        _finishPictureNote = Lbl("", "Muted", wrap: true);
        side.AddChild(_finishPictureNote);
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 8);
        side.AddChild(grid);
        Button G(Button x) { x.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; grid.AddChild(x); return x; }
        G(Btn("Take a picture", StartPhoto));
        G(Btn("Use an image file...", PickPictureFile));
        _removePicture = G(Btn("Remove picture", RemovePicture, "FlatButton"));
        var badge = new CheckBox { Text = "\"Made with DrainSimMapEditor\" badge", ButtonPressed = _project.Badge, FocusMode = Control.FocusModeEnum.None };
        badge.Toggled += on => { _project.Badge = on; _dirty = true; UpdatePicture(); };
        side.AddChild(badge);
        UpdatePicture();

        // checks
        b.AddChild(Gap(2));
        b.AddChild(Lbl("Checks", "HeaderSmall"));
        _finishChecks = VBox(6);
        _finishChecks.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        b.AddChild(_finishChecks);

        // buttons
        b = _finishBody;
        b.AddChild(Gap(4));
        var buttons = HBox(12);
        buttons.AddChild(Btn("Back to editor", CloseFinish, null, 170));
        buttons.AddChild(Btn("How does export work?", () => ShowTutorialPage(0), "FlatButton"));
        _finishWhy = Lbl("", "Muted");
        _finishWhy.AddThemeColorOverride("font_color", UiTheme.Error);
        _finishWhy.HorizontalAlignment = HorizontalAlignment.Right;
        _finishWhy.AutowrapMode = TextServer.AutowrapMode.WordSmart;   // a line of its own over the buttons: beside them it was cut off
        b.AddChild(_finishWhy);
        buttons.AddChild(Spacer());
        _finishExport = Btn("Export for publishing", FinishAndExport, "AccentButton", 220);
        buttons.AddChild(_finishExport);
        b.AddChild(buttons);
        RefreshChecks();
    }

    // ---------------------------------------------------------------- export and next steps
    void FinishAndExport()
    {
        string dir = Settings.ScenesDir, file = string.IsNullOrEmpty(dir) ? null : System.IO.Path.Combine(dir, SceneName + ".json");
        if (file == null || !System.IO.File.Exists(file)) { ExportNow(); return; }
        const string kept = "The editor keeps a copy of the old files for a while (export_backups in its data folder).";
        if (_project.WroteScene(dir, SceneName))   // the user: publishing again replaced the earlier export without a word
            Confirm(_finish, "Replace your earlier export?", $"\"{SceneName}\" is already in DrainSim's level editor (saved {LevelProject.Ago(System.IO.File.GetLastWriteTime(file))}). This export replaces it, and anything you changed on it there is gone.\n\n{kept}", "Replace", ExportNow, careful: true);
        else
            Confirm(_finish, "Replace scene?", $"DrainSim already has a scene called \"{SceneName}\" that this level did not write. DrainSim will not have it any more.\n\n{kept}", "Replace", ExportNow, careful: true);
    }

    void ExportNow()
    {
        _finishExport.Disabled = true;
        _finishExport.Text = "Exporting...";
        ExportScene(SceneName, quit: false, ok =>
        {
            _finish.Visible = true;
            if (ok) ShowFinishDone();
            else { ShowFinishForm(); Info(_finish, "Export failed", _status.Text); }
        });
    }

    void ShowFinishDone()
    {
        ClearFinishBody();
        var b = _finishBody;
        b.AddChild(Lbl("READY TO PUBLISH", "HeaderSmall"));
        b.AddChild(Lbl($"{_project.Title} is in DrainSim's level editor", "HeaderMedium"));
        var row = HBox(16);
        b.AddChild(row);
        var frame = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        string picPath = _project.HasPreview ? _project.PreviewPath : _project.ThumbnailPath;
        var donePic = Picture(LoadImage(picPath), new Vector2(320, 180));
        frame.AddChild(donePic);
        if (_project.Badge) _ = ShowBadgeOnPicture(donePic, Image.LoadFromFile(picPath));
        row.AddChild(frame);
        var steps = VBox(8);
        steps.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(steps);
        steps.AddChild(Lbl("To publish it:", "HeaderSmall"));
        string[] lines =
        {
            "1.  Test it in the game first: Esc > Play in DrainSim.",
            "2.  Open DrainSim's level editor: Steam > Play > \"Launch Level Editor\".",
            $"3.  File > Open Scene, type \"{SceneName}\" into Level Name, open it.",
            "4.  Publish it with the Upload tab (at the end of the menu bar).",
            "5.  DrainSim cuts a long description short. Open your map's page in Steam afterwards, edit the description there and paste all of it (\"Copy description\" below).",
        };
        foreach (var l in lines) steps.AddChild(Lbl(l, wrap: true));
        steps.AddChild(Lbl("Changed your level later? Test it again, then use Publish again: it replaces the scene.", "Muted", wrap: true));
        // the yellow checks once more, at the very end (playtest 1)
        var hints = RunChecks().Where(c => c.Level == Severity.Warning).ToList();
        if (hints.Count > 0)
        {
            b.AddChild(Gap(2));
            var hh = Lbl(hints.Count == 1 ? "One hint before you upload it" : "Hints before you upload it", "HeaderSmall"); hh.AddThemeColorOverride("font_color", UiTheme.Warning);
            b.AddChild(hh);
            foreach (var h in hints.Take(5)) b.AddChild(Lbl("•  " + h.Text, wrap: true));
            if (hints.Count > 5) b.AddChild(Lbl($"and {hints.Count - 5} more, see the checks.", "Muted"));
        }

        b.AddChild(Gap(4));
        var buttons = HBox(12);
        var copy = Btn("Copy description", () => DisplayServer.ClipboardSet(_project.Description ?? ""));
        copy.Disabled = string.IsNullOrWhiteSpace(_project.Description);
        buttons.AddChild(copy);
        buttons.AddChild(Btn("Open SaveScenes folder", () => OS.ShellOpen(Settings.ScenesDir)));
        buttons.AddChild(Spacer());
        buttons.AddChild(Btn("Back to editor", CloseFinish, null, 160));
        buttons.AddChild(Btn("Exit to menu", () => _ = ExitToMenu(), "AccentButton", 160));
        b.AddChild(buttons);
    }

    /// <summary>Esc/Enter while the finish dialog or photo mode is open. True when handled.</summary>
    bool HandleFinishKeys(InputEventKey k)
    {
        if (_photo.Visible)
        {
            if (k.Keycode == Key.Escape) { EndPhoto(); return true; }
            if (Keys.Is(k, Act.Picture)) { _ = TakePhoto(); return true; }
            return false;
        }
        if (_finish.Visible && k.Keycode == Key.Escape)
        {   // one step back: from the large picture to the page, from the page to the menu it was opened from
            if (IsInstanceValid(_zoomed) && !_zoomed.IsQueuedForDeletion()) { _zoomed.QueueFree(); return true; }
            CloseFinish(); ToggleEscMenu(true); return true;
        }
        return false;
    }
}
