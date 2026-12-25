using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Writing the scene for DrainSim: the export, the test slot and F5.</summary>
public partial class EditorScreen
{
    /// <summary>`--fill-water x,y,depth` (uu; dev aid): the Water tool's fill at that spot, saved to the project; then
    /// `--export-scene NAME` when given, else quits.</summary>
    async void FillWaterThenExport(string arg, string scene)
    {
        var v = arg.Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
        // like a click: the camera 30 m above the spot looks straight down, so the fill starts on the surface there (a floor
        // piece's top, not the dirt under it)
        _camera.Set(WorldCoords.FromUnreal((float)v[0], (float)v[1], 6000), 0, -1.5707f);
        _focusLost = false;
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);   // colliders in place
        _waterDepth = v.Length > 2 ? v[2] : 50;
        int before = _water.Bodies.Count;
        var cell = WaterLayer.CellAt(WorldCoords.FromUnreal((float)v[0], (float)v[1], (float)_dirt.SurfaceUu(0, 0)));
        GD.Print($"fill-water: aim cell {GroundCell(AimPoint())} (spot {cell}), surface {(SurfaceAt(AimPoint()) is Vector3 h ? h.Z.ToString("0") : "none")} uu");
        FillWater(cell);
        GD.Print($"fill-water: {_water.Bodies.Count - before} bodies added, {_water.VolumeM3():0} m³; status '{_status.Text}'");
        if (_water.Bodies.Count > before) { CopyToProject(); _project.Save(Settings.BackupsToKeep); }
        if (scene != null) ExportScene(scene, quit: true); else GetTree().Quit();
    }

    /// <summary>Write the map into the level editor's SaveScenes folder (open it in DrainSim's editor).</summary>
    void ExportScene(string name, bool quit, Action<bool> done = null, bool preview = false)
    {
        string dir = Settings.ScenesDir;
        if (TestOnlyText() is string only) { Fail(only, quit); done?.Invoke(false); return; }
        if (string.IsNullOrEmpty(dir))
        {
            Fail("Set the DrainSim folder in Settings first.", quit);
            done?.Invoke(false);
            return;
        }
        if (!SafeSceneName(name))
        {
            Fail("Choose a scene name without special characters (no \\ / : * ? \" < > |, not ending in a dot or space).", quit);
            done?.Invoke(false);
            return;
        }
        string hint = $"In DrainSim's level editor: File > Open Scene, type \"{name}\" into Level Name and open it.";
        bool exists = System.IO.File.Exists(System.IO.Path.Combine(dir, name + ".json"));
        if (!quit && done == null && exists && !_project.WroteScene(dir, name))   // "Finish level" asks itself (FinishAndExport)
            Confirm(_hud, "Replace scene?", $"The level editor already has a scene called \"{name}\" that this level did not write.\nReplace it?", "Replace",
                () => _ = Export(dir, name, hint, quit, markExported: true, done, preview), careful: true);
        else _ = Export(dir, name, hint, quit, markExported: true, done, preview);
    }

    /// <summary>Playtest 2, B: the quick copy goes into a scene of its own, so it never replaces the one that is published.</summary>
    string PreviewScene => SceneName + "_preview";
    void ExportPreview() => ExportScene(PreviewScene, quit: false, preview: true);

    /// <summary>Overwrite the local copy of the shared test slot workshop map with this level (see GamePaths.TestSlotItem).</summary>
    void ExportTestSlot(bool quit, bool checkedNeeds = false)
    {
        if (!quit && !checkedNeeds && !CheckNeedsForTest(() => ExportTestSlot(quit, checkedNeeds: true))) return;
        if (!Settings.GameValid) { Fail("Set the DrainSim folder in Settings first.", quit); return; }
        string id = App.Arg(_args, "--test-slot") ?? Settings.TestSlot;   // --test-slot: try another item (dev)
        string dir = string.IsNullOrEmpty(id) ? null : Settings.Game.WorkshopItemDir(id);
        string scene = dir == null ? null : GamePaths.SceneNameIn(dir);
        if (scene == null)
        {
            if (quit) { Fail(id == "" ? "No test slot set up yet." : $"Test slot not subscribed: {dir}", quit); return; }
            ShowTestSlotHelp(id);
            return;
        }
        _ = Export(dir, scene, $"In DrainSim: mission board > Workshop > {GamePaths.TestSlotTitle}. If a Steam update brings the original level back, test again.",
                   quit, markExported: false);
    }

    /// <summary>Esc > Play in DrainSim: first the steps (until "don't show again"), then into the test slot.</summary>
    void TestInGame()
    {
        if (!Settings.ShowTestTutorial) { ExportTestSlot(quit: false); return; }
        var d = new ConfirmationDialog { Title = "Play in DrainSim", OkButtonText = "Put it in the test slot", CancelButtonText = "Cancel", MinSize = new Vector2I(640, 0), Theme = UiTheme.Shared };
        var box = VBox(10);
        box.AddChild(Lbl("Test your level in the game", "HeaderSmall"));
        string[] steps =
        {
            $"1.  This puts your level into your own copy of the test slot map \"{GamePaths.TestSlotTitle}\". Nothing is uploaded; nobody else sees it.",
            "2.  Start DrainSim (normally, not the level editor). Already running? Leave the mission and start it again after this.",
            "3.  Play > Continue, walk to the mission board and press E.",
            $"4.  Click the workshop icon (top left of the map), open the Workshop tab and pick \"{GamePaths.TestSlotTitle}\".",
            "5.  Press Start Mission. The truck is there with all tools.",
            "Changed your level? Export and test it again: Play in DrainSim does both, then restart the mission. The same if a Steam update brings the original map back.",
        };
        foreach (var t in steps) { var l = Lbl(t, wrap: true); l.CustomMinimumSize = new Vector2(600, 0); box.AddChild(l); }
        var never = new CheckBox { Text = "Don't show this again", FocusMode = Control.FocusModeEnum.None };
        box.AddChild(never);
        d.AddChild(box);
        d.Confirmed += () => { if (never.ButtonPressed) { Settings.ShowTestTutorial = false; Settings.Save(); } d.QueueFree(); ExportTestSlot(quit: false); };
        d.Canceled += () => d.QueueFree();
        _ui.AddChild(d);
        d.PopupCentered();
    }

    void ShowTestSlotHelp(string id)
    {
        var d = new AcceptDialog { Title = "Play in DrainSim", DialogAutowrap = true, MinSize = new Vector2I(560, 0), OkButtonText = "Close" };
        d.DialogText = id == ""
            ? "No test slot set up yet.\n\nIn DrainSim's own level editor a level has no truck, so there are no tools to test with. " +
              $"The test slot is the Workshop map \"{GamePaths.TestSlotTitle}\"; this editor puts your level into your own copy of it.\n\n" +
              "1. Subscribe to the test slot map on the Steam Workshop and start DrainSim once, so it downloads.\n" +
              "2. Paste its Workshop link under Settings > DrainSim and help.\n" +
              "3. Press Esc > Play in DrainSim here.\n" +
              $"4. In DrainSim: Play > Continue, mission board (E) > workshop icon > Workshop tab > {GamePaths.TestSlotTitle} > Start Mission."
            : $"Subscribe to the test slot map \"{GamePaths.TestSlotTitle}\" on the Steam Workshop once, start DrainSim so it " +
              "downloads, then press Play in DrainSim again.\n\nThe editor only replaces your local copy of that map; nothing is uploaded.";
        if (id != "")
        {
            string url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";
            d.AddButton("Open the Workshop page", true, "open");
            d.CustomAction += a => { if (a == "open") OS.ShellOpen(url); };
        }
        d.Confirmed += () => d.QueueFree();
        d.Canceled += () => d.QueueFree();
        _ui.AddChild(d);
        d.PopupCentered();
    }

    void Fail(string msg, bool quit)
    {
        ShowStatus(msg);
        _status.AddThemeColorOverride("font_color", UiTheme.Error);
        if (quit) { GD.PrintErr(msg); GetTree().Quit(1); }
    }

    async Task Export(string dir, string name, string hint, bool quit, bool markExported, Action<bool> done = null, bool preview = false)
    {
        if (_busy) { done?.Invoke(false); return; }
        bool ok = false;
        ShowStatus("Exporting...");
        _status.AddThemeColorOverride("font_color", UiTheme.Muted);
        try
        {
            // the picture chosen in "Finish level", else the current view
            Image thumb = _project.HasPreview ? Image.LoadFromFile(_project.PreviewPath) : null;
            if (thumb == null || thumb.IsEmpty()) thumb = await Capture(new Vector2I(1920, 1080));
            if (_project.Badge) thumb = Badge.Stamp(thumb, await Badge.Render(this));
            var minimap = await CaptureMinimap();
            var ex = new SceneExporter { Owner = _project.IsTemporary || !markExported ? null : _project.Id, EditorNotes = _project.EditorNotes(_objects.Objects, _water.Bodies), Level = _landscape.Level, Weather = _project.Weather, Superflat = _project.Superflat, Dirt = _dirt, Thumbnail = thumb, Minimap = minimap, Objects = _objects.Objects, Water = _water };
            string msg = ex.Export(dir, name);
            if (ex.UsedPaks.Count > 0)
            {   // the paks go beside the scene JSON (GBs: copied in the background)
                var paks = ex.UsedPaks.ToList();
                ShowStatus($"Copying {paks.Count} pak(s) beside the scene ...");
                msg += await Task.Run(() => Paks.PakLibrary.CopyBeside(dir, paks, t => Callable.From(() => ShowStatus(t)).CallDeferred()));
            }
            ShowStatus($"Exported {msg}.\n{hint}");
            _status.AddThemeColorOverride("font_color", UiTheme.Ok);
            GD.Print(_status.Text);
            if (markExported && !preview && !_project.IsTemporary)
            {
                _project.LastExported = DateTime.Now;
                _project.ExportedScene = name;
                ok = true;   // the game's files are written: a failing save after it is reported on its own (SaveProject)
                await SaveProject(keepStatus: true);   // (it wiped the "Exported ..." message)
            }
            ok = true;
        }
        catch (Exception err)
        {
            Fail("Export failed: " + err.Message, false);
            GD.PrintErr(err.ToString());
        }
        done?.Invoke(ok);
        if (quit) GetTree().Quit();
    }
}
