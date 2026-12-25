using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DrainSimMapEditor.Formats;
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
    enum Severity { Ok, Info, Warning, Error }
    record Check(Severity Level, string Text);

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
        ClearFinishBody();
        var b = _finishBody;
        b.AddChild(Lbl("PUBLISH", "HeaderSmall"));
        var title = Lbl(_project.Title, "HeaderMedium");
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
        _finishDescription = new TextEdit
        {
            Text = _project.Description,
            PlaceholderText = "What should players do? Any tips?",
            CustomMinimumSize = new Vector2(0, 60),
            WrapMode = TextEdit.LineWrappingMode.Boundary,
        };
        _finishDescription.TextChanged += () => { _project.Description = _finishDescription.Text; _dirty = true; RefreshChecks(); };
        b.AddChild(_finishDescription);

        // preview picture
        b.AddChild(Gap(2));
        b.AddChild(Lbl("Preview picture", "HeaderSmall"));
        var row = HBox(16);
        b.AddChild(row);
        var frame = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        _finishPicture = Picture(null, new Vector2(320, 180));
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
        G(Btn("Zoom", ZoomPicture));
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

    // ---------------------------------------------------------------- export tutorial
    // DrainSim facts behind pages 3 and 4 (docs/handoff.md, "Editor bridge"): the level editor is the Steam launch option
    // "Launch Level Editor"; its menu bar is File, Edit, Create, View, Tools, Play and an "Upload" tab; File > Open Scene
    // takes the name in "Level Name"; Shift+P plays, Ctrl+P stops. Workshop maps: mission board (E) > workshop icon >
    // Workshop tab > the map > Start Mission.
    (string Title, string[] Lines)[] TutorialPages => new[]
    {
        ("1  Get it ready here", new[]
        {
            "Publish checks your level and gets it ready for DrainSim.",
            "Write a short description: what should players do, any tips?",
            "Pick a preview picture: fly to a nice view and take a picture, or use an image file. It becomes the thumbnail.",
            "Look at the checks. Red items must be fixed first; yellow ones are only hints.",
        }),
        ("2  Export to DrainSim", new[]
        {
            "\"Export for publishing\" writes your level into DrainSim's own level editor, as a scene with the same name as your level.",
            "Your level stays in this editor too: keep working on it any time.",
            "Changed something later? Use Publish again. It replaces the scene in DrainSim.",
        }),
        ("3  Play it with the truck (test slot)", new[]
        {
            "DrainSim's own level editor has no truck, so there are no pumps or hoses to test with there.",
            $"The test slot is the Workshop map \"{GamePaths.TestSlotTitle}\". Subscribe to it once (Settings has the link) and start DrainSim once so it downloads.",
            "Esc > Play in DrainSim puts your level into your own copy of that map. Nothing is uploaded and nobody else sees it.",
            $"In DrainSim: Play > Continue, walk to the mission board and press E, click the workshop icon (top left of the map), open the Workshop tab, pick \"{GamePaths.TestSlotTitle}\" and press Start Mission.",
            "Changed something? Press Play in DrainSim again and start the mission again. If a Steam update brings the original level back, test again.",
        }),
        ("4  Publish from DrainSim's level editor", new[]
        {
            "Open DrainSim's level editor: in Steam press Play on DrainSim and choose \"Launch Level Editor\". (It is only reachable this way, not from the game's menus.)",
            $"Click File (top left) > Open Scene, type the scene name \"{SceneName}\" into Level Name and open it.",
            "Shift+P plays it inside the editor, Ctrl+P stops (still without the truck; the test slot is the real test).",
            "Open the Upload tab (at the end of the menu bar, after Play) to publish it to the Steam Workshop. Paste your description there.",
        }),
    };

    void ShowTutorialAsk()
    {
        ClearFinishBody();
        var b = _finishBody;
        b.AddChild(Lbl("PUBLISH", "HeaderSmall"));
        b.AddChild(Lbl("Do you want a short export tutorial?", "HeaderMedium"));
        b.AddChild(Lbl("Four quick pages: how finishing works, where your level goes, how to play it with the truck, and how to publish it from DrainSim's editor.", "Muted", wrap: true));
        var never = new CheckBox { Text = "Don't ask again (the tutorial stays in the Publish window)", FocusMode = Control.FocusModeEnum.None };
        b.AddChild(Gap(2));
        b.AddChild(never);
        void Remember() { if (never.ButtonPressed) { Settings.ShowExportTutorial = false; Settings.Save(); } }
        b.AddChild(Gap(4));
        var buttons = HBox(12);
        buttons.AddChild(Btn("Back to editor", CloseFinish, null, 170));
        buttons.AddChild(Spacer());
        buttons.AddChild(Btn("No, skip it", () => { Remember(); ShowFinishForm(); }, null, 160));
        buttons.AddChild(Btn("Yes, show me", () => { Remember(); ShowTutorialPage(0); }, "AccentButton", 180));
        b.AddChild(buttons);
    }

    void ShowTutorialPage(int i)
    {
        ClearFinishBody();
        var b = _finishBody;
        var (title, lines) = TutorialPages[i];
        b.AddChild(Lbl($"EXPORT TUTORIAL  ·  {i + 1} / {TutorialPages.Length}", "HeaderSmall"));
        b.AddChild(Lbl(title[3..], "HeaderMedium"));
        b.AddChild(Gap(2));
        foreach (var l in lines)
        {
            var row = HBox(10);
            var dot = Lbl("•");
            dot.AddThemeColorOverride("font_color", UiTheme.Accent);
            dot.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            row.AddChild(dot);
            var t = Lbl(l, wrap: true);
            t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(t);
            b.AddChild(row);
        }
        b.AddChild(Gap(4));
        var buttons = HBox(12);
        buttons.AddChild(Btn("Skip tutorial", ShowFinishForm, "FlatButton"));
        buttons.AddChild(Spacer());
        if (i > 0) buttons.AddChild(Btn("Back", () => ShowTutorialPage(i - 1), null, 120));
        bool last = i == TutorialPages.Length - 1;
        buttons.AddChild(Btn(last ? "Got it, publish my level" : "Next", () => { if (last) ShowFinishForm(); else ShowTutorialPage(i + 1); }, "AccentButton", last ? 240 : 120));
        b.AddChild(buttons);
    }

    void UpdatePicture()
    {
        if (_finishPicture == null) return;   // the dialog was not built yet
        bool has = _project.HasPreview;
        if (has)
        {
            _finishPicture.Texture = LoadImage(_project.PreviewPath);
            if (_project.Badge && _finishPicture.Texture != null) _ = ShowBadgeOnPicture(_finishPicture, Image.LoadFromFile(_project.PreviewPath));
        }
        else _ = ShowViewAsPicture();
        _finishPictureNote.Text = has
            ? "The level's thumbnail in DrainSim."
            : "None chosen: your current view is used (images are cropped to 16:9).";
        _removePicture.Visible = has;
    }

    /// <summary>No picture chosen: the view the export takes then (the box showed the last save's, UX round 5).</summary>
    async System.Threading.Tasks.Task ShowViewAsPicture()
    {
        var target = _finishPicture;
        var img = await Capture(new Vector2I(960, 540));
        if (img == null || img.IsEmpty() || !IsInstanceValid(target) || target != _finishPicture || _project.HasPreview) return;
        target.Texture = ImageTexture.CreateFromImage(img);
        if (_project.Badge) await ShowBadgeOnPicture(target, img);
    }

    /// <summary>Show the picture as it will be exported: with the badge stamped in.</summary>
    async System.Threading.Tasks.Task ShowBadgeOnPicture(TextureRect target, Image img)
    {
        var badge = await Badge.Render(this);
        if (img == null || img.IsEmpty() || !IsInstanceValid(target)) return;
        target.Texture = ImageTexture.CreateFromImage(Badge.Stamp(img, badge));
    }

    Control _zoomed;
    /// <summary>The preview picture large, over everything; a click or Esc closes it.</summary>
    void ZoomPicture()
    {
        if (_finishPicture?.Texture == null) return;
        var over = _zoomed = Fill(new Control { MouseFilter = Control.MouseFilterEnum.Stop });
        over.AddChild(Fill(new ColorRect { Color = new Color(0, 0, 0, 0.85f), MouseFilter = Control.MouseFilterEnum.Ignore }));
        var pic = Fill(new TextureRect
        {
            Texture = _finishPicture.Texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        pic.OffsetLeft = pic.OffsetTop = 40; pic.OffsetRight = pic.OffsetBottom = -40;
        over.AddChild(pic);
        over.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true }) over.QueueFree();   // (Esc: HandleFinishKeys)
        };
        over.FocusMode = Control.FocusModeEnum.All;
        _finish.AddChild(over);
        over.GrabFocus();
    }

    void RemovePicture()
    {
        if (_project.HasPreview) File.Delete(_project.PreviewPath);
        UpdatePicture();
        RefreshChecks();
    }

    void PickPictureFile()
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = "Preview picture",
            Filters = new[] { "*.png, *.jpg, *.jpeg, *.webp ; Images" },
            UseNativeDialog = true,
            Size = new Vector2I(900, 600),
        };
        d.FileSelected += path =>
        {
            d.QueueFree();
            var img = Image.LoadFromFile(path);
            if (img == null || img.IsEmpty()) { Info(_finish, "Preview picture", "This file could not be read as an image."); return; }
            SavePreview(img);
        };
        d.Canceled += () => d.QueueFree();
        _finish.AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Crop to 16:9 (centre), scale to 1920 x 1080 and store as the level's preview.jpg.</summary>
    void SavePreview(Image img)
    {
        img.Convert(Image.Format.Rgb8);
        int w = img.GetWidth(), h = img.GetHeight();
        int cw = w, ch = w * 9 / 16;
        if (ch > h) { ch = h; cw = h * 16 / 9; }
        var cropped = img.GetRegion(new Rect2I((w - cw) / 2, (h - ch) / 2, cw, ch));
        cropped.Resize(1920, 1080, Image.Interpolation.Lanczos);
        cropped.SaveJpg(_project.PreviewPath, 0.9f);
        UpdatePicture();
        RefreshChecks();
    }

    // ---------------------------------------------------------------- checks
    List<Check> RunChecks()
    {
        var list = new List<Check>();
        string scenes = Settings.ScenesDir;
        if (string.IsNullOrEmpty(scenes)) list.Add(new(Severity.Error, "No SaveScenes folder: set it in Settings."));

        if (_dirt.Areas.Count == 0 && _dirt.Spheres.Count == 0)
            list.Add(new(Severity.Warning, "No diggable dirt placed yet."));
        else
            list.Add(new(Severity.Ok, $"Diggable dirt: {_dirt.Areas.Count} area(s), {_dirt.Spheres.Where(s => s.Stroke > 0).Select(s => s.Stroke).Distinct().Count()} brush stroke(s), {_dirt.Spheres.Count(s => s.Stroke == 0)} blob(s)."));

        int floating = _dirt.Spheres.Count(sp =>
            sp.Z - sp.R > GameUnits.WorldZToVoxel(_dirt.GroundUu((int)Math.Floor(sp.X), (int)Math.Floor(sp.Y))) + 1.0);
        if (floating > 0)
            list.Add(new(Severity.Warning, $"{floating} dirt blob(s) float above the ground."));

        bool hasStart = _objects.Objects.Any(o => o.Prefab?.Kind == Objects.PrefabKind.PlayerStart);
        bool hasTruck = _objects.Objects.Any(o => o.Prefab?.Kind == Objects.PrefabKind.TruckSpawn);
        list.Add(hasStart ? new(Severity.Ok, "Player start placed.")
            : new(Severity.Info, _dirt.Areas.Count > 0 ? "No player start: goes on the first dirt area." : "No player start: goes in the middle of the map."));
        list.Add(hasTruck ? new(Severity.Ok, "Truck spawn placed.")
            : new(Severity.Info, "No truck spawn: goes next to the player start."));
        int meshes = _objects.Objects.Count(o => o.Prefab?.Kind == Objects.PrefabKind.Mesh);
        if (meshes > 0) list.Add(new(Severity.Ok, $"{meshes} building piece(s)."));
        var goals = _objects.Objects.Where(o => o.Prefab?.Kind == Objects.PrefabKind.Goal).ToList();
        if (goals.Count == 0)
            list.Add(new(Severity.Warning, "No goal area: the level never ends. Add one (Tab › Start & goal)."));
        // playtest 1: the map needs water somewhere (without any it does not load); a goal needs none, that is only a hint
        if (!HasWater())
            list.Add(new(Severity.Error, "No water in the level: DrainSim does not load it. Add standing water, a water source or a flood inflow."));
        else if (DryGoals() is string dry)
            list.Add(new(Severity.Warning, dry));
        var probe = new SceneExporter { Water = _water };
        var starts = goals.Select(probe.StartDepth).ToList();
        for (int i = 0; i < goals.Count; i++)
        {
            var g = goals[i];
            double start = starts[i];
            double target = g.Settings != null && g.Settings.TryGetValue("TargetHeight", out var t) ? t : 5;
            string name = string.IsNullOrWhiteSpace(g.Text) ? $"Goal {i + 1}" : $"Goal \"{g.Text}\"";
            if (start <= 0)
                list.Add(new(Severity.Info, $"{name}: dry at the start."));
            else if (start <= target)
                list.Add(new(Severity.Warning, $"{name}: already met at the start ({start:0} cm, target {target:0} cm)."));
            else
                list.Add(new(Severity.Ok, $"{name}: drain {start:0} cm down to {target:0} cm."));
        }
        if (_water.Bodies.Count > 0) list.Add(new(Severity.Ok, $"Standing water: {_water.Bodies.Count} area(s)."));
        foreach (var (pool, fill) in WaterFill.OpenPools(Blockers, _water.Ground, _water.Bodies, PoolCap))
            list.Add(new(Severity.Warning, $"A pool ({PoolDepthOf(pool) / 100:0.0} m deep) is not closed in any more{(fill.Leaks && fill.Out is { GapM: > 0 } way ? $": there is a gap of {way.GapM:0.0#} m" : "")}. The water runs out when the level starts. Close the walls around it, or fill it again."));
        if (ClosedOpeningsText() is string shut) list.Add(new(Severity.Warning, shut));
        foreach (var o in _objects.Objects.Where(o => o.Prefab?.Kind is Objects.PrefabKind.PlayerStart or Objects.PrefabKind.TruckSpawn))
            if (_water.LevelAt((int)Math.Floor(o.Position.X / WaterLayer.CellUu), (int)Math.Floor(o.Position.Y / WaterLayer.CellUu)) is double wet && wet > o.Position.Z + 20)
                list.Add(new(Severity.Warning, $"The {(o.Prefab.Kind == Objects.PrefabKind.TruckSpawn ? "truck" : "player")} starts in water {(wet - o.Position.Z) / 100:0.0} m deep. Put it on dry ground."));
        if (WaterVolumeWarning() is string tooMuch) list.Add(new(Severity.Warning, tooMuch));
        var unknown = _objects.Objects.Where(o => o.Prefab == null).Select(o => o.PrefabId).Distinct().ToList();
        if (unknown.Count > 0)
            list.Add(new(Severity.Warning, $"{_objects.Objects.Count(o => o.Prefab == null)} unknown object(s) ({string.Join(", ", unknown)}): not exported."));
        // models from paks: which paks get copied beside the scene (and uploaded with it), which are missing
        var pakObjects = _objects.Objects.Where(o => o.Prefab?.Kind == Objects.PrefabKind.Pak).ToList();
        if (pakObjects.Count > 0)
        {
            var usedPaks = pakObjects.Select(o => Paks.PakLibrary.Usable(o.PrefabId)).Where(p => p != null).Distinct().ToList();
            var lost = pakObjects.Where(o => Paks.PakLibrary.Usable(o.PrefabId) == null).ToList();
            if (usedPaks.Where(p => p.TestOnly).Select(p => p.FileName).ToList() is { Count: > 0 } trying)
                list.Add(new(Severity.Warning, $"Only for testing: {string.Join(", ", trying)}. Playing is fine; ask the maker before you publish this map (Tab > Manage paks)."));
            if (usedPaks.Count > 0)
                list.Add(new(Severity.Ok, $"{pakObjects.Count - lost.Count} model(s) from {usedPaks.Count} pak(s): " +
                                          string.Join(", ", usedPaks.Select(p => $"{p.FileName} ({Paks.PakLibrary.Gb(p.Size)})")) +
                                          $". They are copied beside the scene and uploaded with it (about {Paks.PakLibrary.Gb(usedPaks.Sum(p => p.Size))})."));
            if (lost.Count > 0)
                list.Add(new(Severity.Warning, $"{lost.Count} pak model(s) whose pak is missing ({string.Join(", ", lost.Select(o => Paks.PakLibrary.PluginOf(o.PrefabId)).Distinct())}): " +
                                               "left out of the export. Add or locate the pak under Tab > Manage paks."));
            if (usedPaks.Count > 0) list.Add(new(Severity.Info, Paks.PakLibrary.LicenceHint));
        }
        int thinBlockers = _objects.Objects.Count(o => o.PrefabId == "water_blocker" && o.Size.Y < 95);
        // the game's water sees no ground above about 21 m (GameUnits.WaterCeilingZ): water on a floor up there falls through
        int high = _objects.Objects.Count(o => o.Prefab?.Kind == Objects.PrefabKind.Mesh && o.BlocksWater && o.Position.Z + o.Size.Z / 2 > GameUnits.WaterCeilingZ
            && _water.Bodies.Any(b => o.Position.X >= b.X0 * WaterLayer.CellUu - Mathf.Max(o.Size.X, o.Size.Y) / 2 && o.Position.X <= (b.X1 + 1) * WaterLayer.CellUu + Mathf.Max(o.Size.X, o.Size.Y) / 2
                                   && o.Position.Y >= b.Y0 * WaterLayer.CellUu - Mathf.Max(o.Size.X, o.Size.Y) / 2 && o.Position.Y <= (b.Y1 + 1) * WaterLayer.CellUu + Mathf.Max(o.Size.X, o.Size.Y) / 2));
        if (high > 0) list.Add(new(Severity.Warning, $"{high} piece(s) at water are above {GameUnits.WaterCeilingZ / 100:0} m: the game's water ignores them."));
        if (thinBlockers > 0) list.Add(new(Severity.Warning, $"{thinBlockers} water blocker(s) thinner than 1 m: water can get past."));

        if (string.IsNullOrWhiteSpace(_project.Description))
            list.Add(new(Severity.Warning, "No description yet."));
        else
            list.Add(new(Severity.Ok, "Description written."));
        list.Add(_project.HasPreview
            ? new(Severity.Ok, "Preview picture chosen.")
            : new(Severity.Warning, "No preview picture: the editor view is used."));

        if (!string.IsNullOrEmpty(scenes) && File.Exists(Path.Combine(scenes, SceneName + ".json")) && !_project.WroteScene(scenes, SceneName))
            list.Add(new(Severity.Warning, $"A scene \"{SceneName}\" from elsewhere exists in DrainSim; it will be replaced."));
        return list;
    }

    /// <summary>Windows and doors built by hand that no water gets through (decision A): said in the Esc menu and on the publish
    /// page, never while building (the user's wish). Null: none, or no water in the level.</summary>
    string ClosedOpeningsText()
    {
        if (!HasWater()) return null;
        int n = WaterFill.ClosedOpenings(Blockers, _water.Ground, _objects.Objects).Count;
        return n == 0 ? null : Keys.Say(ClosedText(n));
    }

    static string ClosedText(int n) => (n == 1 ? "1 opening lets" : $"{n} openings let") + " no water through. Piece above: E, \"Blocks water\" off.";
    /// <summary>The Esc menu's yellow line; the buttons move a little closer for it, so that the menu still fits a small window.</summary>
    void ShowMenuWarning(string text)
    {
        _menuWarning.Text = text ?? ""; _menuWarning.Visible = text != null;
        ((VBoxContainer)_menuWarning.GetParent()).AddThemeConstantOverride("separation", text != null ? 7 : 10);
    }

    bool _passedOpen;
    Label _finishWhy;   // beside the export button: what still blocks it
    void RefreshChecks()
    {
        if (_finishChecks == null) return;
        foreach (var c in _finishChecks.GetChildren()) c.QueueFree();
        // round 3, 50: what needs you first, then hints; what passed is one line that opens
        var checks = RunChecks().OrderByDescending(c => c.Level switch { Severity.Error => 3, Severity.Warning => 2, Severity.Info => 1, _ => 0 }).ToList();
        int passed = checks.Count(c => c.Level == Severity.Ok);
        bool folded = false;
        foreach (var c in checks)
        {
            if (c.Level == Severity.Ok && !folded)
            {
                folded = true;
                string Text() => $"✓   {passed} {(passed == 1 ? "check" : "checks")} passed   {(_passedOpen ? "▴" : "▾")}";
                var line = Btn(Text(), () => { _passedOpen = !_passedOpen; RefreshChecks(); }, "FlatButton");
                line.Alignment = HorizontalAlignment.Left;
                line.AddThemeColorOverride("font_color", UiTheme.Ok);
                _finishChecks.AddChild(line);
            }
            if (c.Level == Severity.Ok && !_passedOpen) continue;
            var (mark, color) = c.Level switch
            {
                Severity.Ok => ("✓", UiTheme.Ok),
                Severity.Info => ("i", UiTheme.Accent),
                Severity.Warning => ("!", UiTheme.Warning),
                _ => ("✗", UiTheme.Error),
            };
            var row = HBox(10);
            var m = Lbl(mark);
            m.CustomMinimumSize = new Vector2(18, 0);
            m.HorizontalAlignment = HorizontalAlignment.Center;
            m.AddThemeColorOverride("font_color", color);
            row.AddChild(m);
            var t = Lbl(c.Text, wrap: true);
            t.AddThemeConstantOverride("line_spacing", 4);
            t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            if (c.Level == Severity.Info) t.AddThemeColorOverride("font_color", UiTheme.Muted);
            row.AddChild(t);
            _finishChecks.AddChild(row);
        }
        Callable.From(FitFinishScroll).CallDeferred();
        if (_finishExport != null)
        {
            bool blocked = checks.Any(c => c.Level == Severity.Error);
            _finishExport.Disabled = blocked;
            _finishExport.TooltipText = blocked ? "Fix the red items first." : "";
            if (_finishWhy != null)
            {
                int red = checks.Count(c => c.Level == Severity.Error);
                _finishWhy.Text = blocked ? checks[0].Text + (red > 1 ? $"  (+{red - 1} more)" : "") : "";
                _finishWhy.Visible = blocked;
            }
        }
    }

    /// <summary>The form's scroll area: as tall as its content, but no taller than the window leaves room for.</summary>
    void FitFinishScroll()
    {
        if (_finishScroll == null || !IsInstanceValid(_finishScroll) || _finishScroll.GetChildCount() == 0) return;
        var content = (Control)_finishScroll.GetChild(0);
        float room = GetViewport().GetVisibleRect().Size.Y - 260;   // header lines, buttons, panel margins
        _finishScroll.CustomMinimumSize = new Vector2(0, Mathf.Max(120, Mathf.Min(content.GetCombinedMinimumSize().Y, room)));
        if (OS.GetCmdlineUserArgs().Contains("--scroll-end"))   // screenshots of the checks at the end of the form
        {
            var sc = _finishScroll;
            GetTree().CreateTimer(0.3).Timeout += () => { if (IsInstanceValid(sc)) sc.ScrollVertical = (int)sc.GetVScrollBar().MaxValue; };
        }
    }

    // ---------------------------------------------------------------- export and next steps
    void FinishAndExport()
    {
        if (!string.IsNullOrEmpty(Settings.ScenesDir) && System.IO.File.Exists(System.IO.Path.Combine(Settings.ScenesDir, SceneName + ".json")) && !_project.WroteScene(Settings.ScenesDir, SceneName))
            Confirm(_finish, "Replace scene?", $"DrainSim already has a scene called \"{SceneName}\" that this level did not write. DrainSim will not have it any more; the editor keeps a copy of its files for a while (export_backups in its data folder).\nReplace it?", "Replace", ExportNow, careful: true);
        else ExportNow();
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
            "1.  Test it with the truck first: Esc > Play in DrainSim.",
            "2.  Open DrainSim's level editor: Steam > Play > \"Launch Level Editor\".",
            $"3.  File > Open Scene, type \"{SceneName}\" into Level Name, open it.",
            "4.  Publish it with the Upload tab (at the end of the menu bar).",
        };
        foreach (var l in lines) steps.AddChild(Lbl(l, wrap: true));
        steps.AddChild(Lbl("Changed something later? Use Publish again; it replaces the scene.", "Muted", wrap: true));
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

    // ---------------------------------------------------------------- photo mode
    void BuildPhotoMode()
    {
        _photo = Fill(new Control { Visible = false, Theme = UiTheme.Shared, MouseFilter = Control.MouseFilterEnum.Ignore });
        _ui.AddChild(_photo);
        var frame = new PhotoFrame { MouseFilter = Control.MouseFilterEnum.Ignore };
        _photo.AddChild(Fill(frame));
        var bar = new PanelContainer { ThemeTypeVariation = "Overlay" };
        bar.AnchorLeft = bar.AnchorRight = 0.5f;
        bar.AnchorTop = bar.AnchorBottom = 1;
        bar.GrowHorizontal = Control.GrowDirection.Both;
        bar.GrowVertical = Control.GrowDirection.Begin;
        bar.OffsetBottom = -18;
        var box = HBox(14);
        bar.AddChild(box);
        var hint = Lbl("Fly to the view you want:  mouse looks  ·  W A S D  ·  Space / Shift up and down", "Muted");
        hint.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        box.AddChild(hint);
        var cancel = Btn("Cancel  (Esc)", EndPhoto, null, 140);
        var take = Btn("Take picture  (Enter)", () => _ = TakePhoto(), "AccentButton", 200);
        cancel.FocusMode = take.FocusMode = Control.FocusModeEnum.None;   // Space and Enter belong to flying and the shot
        box.AddChild(cancel);
        box.AddChild(take);
        _photo.AddChild(bar);
    }

    void StartPhoto()
    {
        if (_project.IsTemporary) return;
        _finish.Visible = false;
        _escMenu.Visible = false;
        _hud.Visible = false;
        _photo.Visible = true;
        _camera.CullMask &= ~DirtAreas.EditorOnlyLayer;   // what the picture leaves out: goal boxes, beams, the border
        _camera.InputEnabled = true;
        // ready at once: no button keeps the keyboard, the mouse looks without a click first
        GetViewport().GuiReleaseFocus();
        _focusLost = false;
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    void EndPhoto()
    {
        _photo.Visible = false;
        _camera.CullMask |= DirtAreas.EditorOnlyLayer;
        _hud.Visible = true;
        _camera.StopLooking();
        _camera.InputEnabled = false;
        _finish.Visible = true;
    }

    async System.Threading.Tasks.Task TakePhoto()
    {
        var img = await Capture(new Vector2I(1920, 1080));
        SavePreview(img);
        EndPhoto();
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

/// <summary>Thin rule-of-thirds lines over the part of the screen the 16:9 picture will show.</summary>
public partial class PhotoFrame : Control
{
    public override void _Draw()
    {
        var size = Size;
        float h = size.X * 9 / 16, top = (size.Y - h) / 2;
        var r = new Rect2(0, top, size.X, h);
        var dim = new Color(0, 0, 0, 0.45f);
        if (top > 0) { DrawRect(new Rect2(0, 0, size.X, top), dim); DrawRect(new Rect2(0, top + h, size.X, top), dim); }
        var line = new Color(1, 1, 1, 0.35f);
        for (int i = 1; i < 3; i++)
        {
            DrawLine(new Vector2(r.Position.X + r.Size.X * i / 3, r.Position.Y), new Vector2(r.Position.X + r.Size.X * i / 3, r.End.Y), line, 1);
            DrawLine(new Vector2(r.Position.X, r.Position.Y + r.Size.Y * i / 3), new Vector2(r.End.X, r.Position.Y + r.Size.Y * i / 3), line, 1);
        }
        DrawRect(r.Grow(-2), new Color(UiTheme.Accent, 0.8f), false, 3);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}
