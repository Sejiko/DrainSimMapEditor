using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// The editor for one level: sky, sun, base world, dirt areas, free camera, the HUD (dirt tool, save, export) and the
/// Esc menu. Saves into the level's project folder (Ctrl+S, autosave, on leaving) and exports into the level editor.
/// Command line (after "--"; opens a temporary level):
///   --level N              base world 0-7
///   --shot path.png        render the preview view, save it and quit   [--size WxH]
///   --cam x,y,z,yaw,pitch  camera in Unreal units / degrees (Unreal yaw: 0 = +X, 90 = +Y) for --shot
///   --dirt x0,y0,x1,y1[,raise]  add a dirt area in voxel coordinates, optional raise above ground in uu (repeatable)
///   --sphere x,y,z,r       add a dirt ball, voxel coordinates and radius (repeatable)
///   --game DIR             DrainSim install folder
///   --export-barns         export to the Barns slot and quit (after --dirt/--level)
///   --export-scene NAME    export into the level editor's SaveScenes folder as NAME and quit
/// </summary>
public partial class EditorScreen : Node3D
{
    // The in-game preview camera (see docs/handoff.md, "Game bridge and base-world previews"):
    // platform top 2314 uu at (-6600, -6600), eye about 160 uu above it, looking 45 deg towards the centre, about 7 deg down.
    static readonly Vector3 PreviewEyeUnreal = new(-6600, -6600, 2314 + 160);
    const float PreviewYawUnreal = 45f, PreviewPitchDeg = -7f;

    readonly App _app;
    readonly LevelProject _project;
    readonly string[] _args;
    Landscape _landscape;
    DirtAreas _dirt;
    FlyCamera _camera;
    CanvasLayer _ui;
    Control _hud, _escMenu;
    CheckButton _dirtMode;
    Label _dirtLabel, _status, _saved;
    Vector2I? _dragStart;
    bool _dirty, _busy;
    DateTime? _lastSave;
    double _autosaveIn, _labelTick;

    public EditorScreen(App app, LevelProject project, string[] args)
    {
        _app = app;
        _project = project;
        _args = args;
    }

    AppSettings Settings => _app.Settings;

    public override void _Ready()
    {
        BuildEnvironment();
        _landscape = new Landscape { Name = "Landscape" };
        AddChild(_landscape);
        _dirt = new DirtAreas { Name = "Dirt", Landscape = _landscape };
        AddChild(_dirt);
        _camera = new FlyCamera
        {
            Name = "Camera",
            Speed = Settings.FlySpeed,
            Sensitivity = 0.003f * Settings.MouseSensitivity,
            InvertY = Settings.InvertY,
            Fov = Settings.Fov,
        };
        AddChild(_camera);
        BuildHud();
        BuildEscMenu();
        BuildFinish();

        // the level
        var args = _args;
        if (App.Arg(args, "--zscale") is string zs) _landscape.ZScale = double.Parse(zs, CultureInfo.InvariantCulture);
        if (_project.IsTemporary && int.TryParse(App.Arg(args, "--level"), out int lvl)) _project.BaseWorld = Math.Clamp(lvl, 0, BaseWorlds.All.Length - 1);
        _landscape.Load(_project.BaseWorld);
        _dirt.Areas.AddRange(_project.Areas);
        _dirt.Spheres.AddRange(_project.Spheres);
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--dirt")
            {
                var v = args[i + 1].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                var area = DirtAreas.MakeArea(new Vector2I((int)v[0], (int)v[1]), new Vector2I((int)v[2], (int)v[3]));
                if (v.Length > 4) area = area with { Raise = v[4] };
                _dirt.Areas.Add(area);
            }
            else if (args[i] == "--sphere")
            {
                var v = args[i + 1].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                _dirt.Spheres.Add(new DirtAreas.Sphere(v[0], v[1], v[2], v[3]));
            }
        _dirt.Rebuild();
        _dirt.Changed += () => { _dirty = true; UpdateDirtLabel(); UpdateSavedLabel(); };
        UpdateDirtLabel();

        if (_project.Camera is { Length: 5 } c) _camera.Set(new Vector3(c[0], c[1], c[2]), c[3], c[4]);
        else PreviewView();
        if (App.Arg(args, "--cam") is string cam)
        {
            var cv = cam.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            _camera.Set(WorldCoords.FromUnreal(cv[0], cv[1], cv[2]), WorldCoords.YawFromUnreal(cv[3]), Mathf.DegToRad(cv[4]));
        }

        _autosaveIn = Settings.AutosaveMinutes * 60;
        if (!_project.IsTemporary) GetTree().AutoAcceptQuit = false;   // save before the window closes
        UpdateSavedLabel();

        if (App.Arg(args, "--shot") is string shot) TakeShotAndQuit(shot, App.Arg(args, "--size"));
        else if (args.Contains("--export-barns")) ExportBarns(quit: true);
        else if (App.Arg(args, "--export-scene") is string sceneName) ExportScene(sceneName, quit: true);
        if (args.Contains("--esc")) ToggleEscMenu(true);
        if (args.Contains("--finish")) OpenFinish();
        if (args.Contains("--photo")) StartPhoto();
        if (args.Contains("--take-photo")) TakePhotoAndQuit();
        if (args.Contains("--test-fly")) TestFlyAndQuit();
        if (args.Contains("--probe-dirt")) ProbeDirtAndQuit();
    }

    public override void _ExitTree() => GetTree().AutoAcceptQuit = true;

    // ---------------------------------------------------------------- scene
    void BuildEnvironment() => AddSkyAndSun(this);

    /// <summary>The editor's sky, fog and sun (also used by the 3D base-world preview).</summary>
    public static void AddSkyAndSun(Node parent)
    {
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.30f, 0.55f, 0.86f),
            SkyHorizonColor = new Color(0.72f, 0.82f, 0.90f),
            GroundHorizonColor = new Color(0.62f, 0.76f, 0.90f),
            GroundBottomColor = new Color(0.45f, 0.62f, 0.85f),
            SunAngleMax = 20,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.8f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = true,
            FogLightColor = new Color(0.70f, 0.80f, 0.90f),
            FogDensity = 0.0005f,
            FogSkyAffect = 0.15f,
            FogAerialPerspective = 0.4f,
        };
        parent.AddChild(new WorldEnvironment { Environment = env });

        var sun = new DirectionalLight3D { Name = "Sun", LightEnergy = 1.2f, ShadowEnabled = true, DirectionalShadowMaxDistance = 600 };
        parent.AddChild(sun);
        sun.RotationDegrees = new Vector3(-50, -30, 0);
    }

    void PreviewView() =>
        _camera.Set(WorldCoords.FromUnreal(PreviewEyeUnreal.X, PreviewEyeUnreal.Y, PreviewEyeUnreal.Z),
                    WorldCoords.YawFromUnreal(PreviewYawUnreal), Mathf.DegToRad(PreviewPitchDeg));

    // ---------------------------------------------------------------- HUD
    void BuildHud()
    {
        _ui = new CanvasLayer { Name = "Hud" };
        AddChild(_ui);
        _hud = Fill(new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Shared });
        _ui.AddChild(_hud);

        var panel = new PanelContainer { ThemeTypeVariation = "Overlay", Position = new Vector2(14, 14), CustomMinimumSize = new Vector2(340, 0) };
        _hud.AddChild(panel);
        var box = VBox(8);
        panel.AddChild(box);

        var title = Lbl(_project.Title, "HeaderMedium");
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.CustomMinimumSize = new Vector2(310, 0);
        box.AddChild(title);
        box.AddChild(Lbl(BaseWorlds.Get(_project.BaseWorld).Name + (_project.IsTemporary ? "   ·   temporary level" : $"   ·   projects/{_project.Name}"), "Muted"));

        box.AddChild(new HSeparator());
        box.AddChild(Lbl("DIGGABLE DIRT", "HeaderSmall"));
        _dirtMode = new CheckButton { Text = "Place dirt (left-drag on the ground)", FocusMode = Control.FocusModeEnum.None };
        box.AddChild(_dirtMode);
        var row = HBox();
        row.AddChild(Btn("Undo last", () => _dirt.UndoLast()));
        row.AddChild(Btn("Clear all", () => Confirm(_hud, "Clear dirt", "Remove all dirt areas and spheres?", "Clear", () => _dirt.Clear())));
        box.AddChild(row);
        _dirtLabel = Lbl("", "Muted", wrap: true);
        box.AddChild(_dirtLabel);

        box.AddChild(new HSeparator());
        _saved = Lbl("", "Muted");
        box.AddChild(_saved);
        _status = Lbl("", "Muted", wrap: true);
        _status.CustomMinimumSize = new Vector2(310, 0);
        _status.Visible = false;
        box.AddChild(_status);

        // the one place to finish the level (top right)
        var finish = Btn("Finish level", OpenFinish, "AccentButton", 180);
        finish.Disabled = _project.IsTemporary;
        finish.AnchorLeft = finish.AnchorRight = 1;
        finish.OffsetRight = -14; finish.OffsetTop = 14;
        finish.GrowHorizontal = Control.GrowDirection.Begin;
        _hud.AddChild(finish);

        var help = new PanelContainer { ThemeTypeVariation = "Overlay" };
        help.AnchorTop = help.AnchorBottom = 1;
        help.OffsetLeft = 14; help.OffsetBottom = -14;
        help.GrowVertical = Control.GrowDirection.Begin;
        help.AddChild(Lbl("Right mouse: look   ·   W A S D: move   ·   Space / Shift: up / down   ·   Ctrl: faster   ·   Wheel: speed   ·   Ctrl+S: save   ·   Esc: menu", "Muted"));
        _hud.AddChild(help);
    }

    void ShowStatus(string text)
    {
        _status.Text = text;
        _status.Visible = text.Length > 0;
    }

    string SceneName => _project.IsTemporary ? "editor_map" : _project.Name;

    void UpdateDirtLabel() => _dirtLabel.Text = _dirt.Areas.Count == 0 && _dirt.Spheres.Count == 0
        ? "No dirt yet. Dirt fits inside the default dirt square (153.6 m)."
        : $"{_dirt.Areas.Count} area(s), {_dirt.Spheres.Count} sphere(s). The player starts on the first area.";

    void UpdateSavedLabel()
    {
        if (_saved == null) return;
        if (_project.IsTemporary) { _saved.Text = "Not saved (temporary level)"; return; }
        string when = _lastSave.HasValue ? $"Saved {LevelProject.Ago(_lastSave.Value)}" : $"Saved {LevelProject.Ago(_project.Modified)}";
        _saved.Text = _dirty ? "Unsaved changes" : when;
        _saved.AddThemeColorOverride("font_color", _dirty ? UiTheme.Warning : UiTheme.Muted);
    }

    // ---------------------------------------------------------------- Esc menu
    void BuildEscMenu()
    {
        _escMenu = Fill(new Control { Visible = false, Theme = UiTheme.Shared });
        _ui.AddChild(_escMenu);
        _escMenu.AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.6f } }));
        var center = Fill(new CenterContainer());
        _escMenu.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(380, 0) };
        center.AddChild(panel);
        var box = VBox(10);
        panel.AddChild(box);
        box.AddChild(Lbl("MENU", "HeaderSmall"));
        var t = Lbl(_project.Title, "HeaderMedium");
        t.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(t);
        box.AddChild(Gap(6));
        box.AddChild(Btn("Resume", () => ToggleEscMenu(false), "AccentButton"));
        var save = Btn("Save", () => _ = SaveProject());
        save.Disabled = _project.IsTemporary;
        box.AddChild(save);
        var quick = Btn("Quick export (test in game)", () => { ToggleEscMenu(false); ExportScene(SceneName, quit: false); });
        quick.TooltipText = "Write the level into DrainSim's level editor now, without the finishing steps.";
        box.AddChild(quick);
        if (Settings.GameValid && System.IO.Directory.Exists(Settings.Game.BarnsDir))
            box.AddChild(Btn("Export to Barns test map (dev)", () => { ToggleEscMenu(false); ExportBarns(quit: false); }, "FlatButton"));
        box.AddChild(Btn(_project.IsTemporary ? "Exit to menu" : "Save and exit to menu", () => _ = ExitToMenu()));
        box.AddChild(Gap(4));
        box.AddChild(Lbl("Finish level is at the top right.", "Muted"));
    }

    void ToggleEscMenu(bool show)
    {
        _escMenu.Visible = show;
        _camera.InputEnabled = !show;
        if (show) { _camera.StopLooking(); _dragStart = null; _dirt.ShowPreview(null); }
    }

    async Task ExitToMenu()
    {
        if (!_project.IsTemporary) await SaveProject();
        _app.CloseEditor();
    }

    // ---------------------------------------------------------------- input
    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (HandleFinishKeys(k)) { GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape) { ToggleEscMenu(!_escMenu.Visible); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.S && k.CtrlPressed && !_project.IsTemporary) { _ = SaveProject(); GetViewport().SetInputAsHandled(); return; }
        }
        if (_escMenu.Visible || FinishOpen || !_dirtMode.ButtonPressed) return;
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            var v = GroundVoxel(mb.Position);
            if (mb.Pressed && v.HasValue) { _dragStart = v; _dirt.ShowPreview(DirtAreas.MakeArea(v.Value, v.Value)); }
            else if (!mb.Pressed && _dragStart.HasValue)
            {
                var end = v ?? _dragStart.Value;
                _dirt.ShowPreview(null);
                _dirt.Add(DirtAreas.MakeArea(_dragStart.Value, end));
                _dragStart = null;
            }
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion mm && _dragStart.HasValue && GroundVoxel(mm.Position) is Vector2I cur)
            _dirt.ShowPreview(DirtAreas.MakeArea(_dragStart.Value, cur));
    }

    /// <summary>Voxel column under the mouse: hit on the landscape, else on the default dirt surface.</summary>
    Vector2I? GroundVoxel(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        var q = PhysicsRayQueryParameters3D.Create(from, from + dir * 3000);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (hit.Count > 0) return DirtAreas.VoxelAt(hit["position"].AsVector3());
        float y = (float)(Formats.GameUnits.DefaultSurfaceZ / 100);
        if (Mathf.Abs(dir.Y) < 1e-4f) return null;
        float t = (y - from.Y) / dir.Y;
        return t > 0 ? DirtAreas.VoxelAt(from + dir * t) : null;
    }

    public override void _Process(double delta)
    {
        _labelTick -= delta;
        if (_labelTick <= 0) { _labelTick = 5; UpdateSavedLabel(); }
        if (_project.IsTemporary || Settings.AutosaveMinutes <= 0) return;
        _autosaveIn -= delta;
        if (_autosaveIn > 0) return;
        _autosaveIn = Settings.AutosaveMinutes * 60;
        if (_dirty && !_busy && !_escMenu.Visible) _ = SaveProject(autosave: true);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest && !_project.IsTemporary)
        {
            try { CopyToProject(); _project.Save(Settings.BackupsToKeep); }
            catch (Exception err) { GD.PrintErr("Save on close failed: " + err.Message); }
            GetTree().Quit();
        }
    }

    // ---------------------------------------------------------------- saving
    void CopyToProject()
    {
        _project.Areas.Clear(); _project.Areas.AddRange(_dirt.Areas);
        _project.Spheres.Clear(); _project.Spheres.AddRange(_dirt.Spheres);
        var p = _camera.Position;
        _project.Camera = new[] { p.X, p.Y, p.Z, _camera.Yaw, _camera.Pitch };
    }

    /// <summary>Save level.json (previous version to backups/) and a fresh thumbnail from the current view.</summary>
    async Task SaveProject(bool autosave = false)
    {
        if (_project.IsTemporary || _busy) return;
        _busy = true;
        try
        {
            CopyToProject();
            _project.Save(Settings.BackupsToKeep);
            _dirty = false;
            _lastSave = DateTime.Now;
            var thumb = await Capture(new Vector2I(640, 360));
            thumb.SaveJpg(_project.ThumbnailPath, 0.85f);
            if (!autosave) ShowStatus("");
        }
        catch (Exception err)
        {
            ShowStatus("Saving failed: " + err.Message);
            GD.PrintErr(err.ToString());
        }
        finally { _busy = false; UpdateSavedLabel(); }
    }

    /// <summary>Render the current camera view without the HUD (a second camera in a SubViewport of the same world).</summary>
    async Task<Image> Capture(Vector2I size)
    {
        var vp = new SubViewport { Size = size, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa2X };
        var cam = new Camera3D { KeepAspect = Camera3D.KeepAspectEnum.Width, Fov = _camera.Fov, Near = _camera.Near, Far = _camera.Far };
        vp.AddChild(cam);
        AddChild(vp);
        cam.GlobalTransform = _camera.GlobalTransform;
        cam.Current = true;
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        return img;
    }

    // ---------------------------------------------------------------- export
    /// <summary>Write the map into the level editor's SaveScenes folder (open it in DrainSim's editor).</summary>
    void ExportScene(string name, bool quit, Action<bool> done = null)
    {
        string dir = Settings.ScenesDir;
        if (string.IsNullOrEmpty(dir))
        {
            Fail("Set the DrainSim folder in Settings first.", quit);
            done?.Invoke(false);
            return;
        }
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            Fail("Choose a scene name without special characters.", quit);
            done?.Invoke(false);
            return;
        }
        string hint = $"In DrainSim: Level editor > Load > \"{name}\".";
        bool exists = System.IO.File.Exists(System.IO.Path.Combine(dir, name + ".json"));
        if (!quit && done == null && exists && _project.LastExported == null)   // "Finish level" lists this in its checks instead
            Confirm(_hud, "Replace scene?", $"The level editor already has a scene called \"{name}\" that this level did not write.\nReplace it?", "Replace",
                () => _ = Export(dir, name, hint, quit, markExported: true, done));
        else _ = Export(dir, name, hint, quit, markExported: true, done);
    }

    void ExportBarns(bool quit)
    {
        if (!Settings.GameValid) { Fail("Set the DrainSim folder in Settings first.", quit); return; }
        var paths = Settings.Game;
        if (!System.IO.Directory.Exists(paths.BarnsDir)) { Fail($"Barns is not subscribed: {paths.BarnsDir} is missing.", quit); return; }
        _ = Export(paths.BarnsDir, GamePaths.BarnsName, "In DrainSim: mission board > Workshop > Barns.", quit, markExported: false);
    }

    void Fail(string msg, bool quit)
    {
        ShowStatus(msg);
        _status.AddThemeColorOverride("font_color", UiTheme.Error);
        if (quit) { GD.PrintErr(msg); GetTree().Quit(1); }
    }

    async Task Export(string dir, string name, string hint, bool quit, bool markExported, Action<bool> done = null)
    {
        if (_busy) { done?.Invoke(false); return; }
        bool ok = false;
        ShowStatus("Exporting...");
        _status.AddThemeColorOverride("font_color", UiTheme.Muted);
        // the picture chosen in "Finish level", else the current view
        Image thumb = _project.HasPreview ? Image.LoadFromFile(_project.PreviewPath) : await Capture(new Vector2I(1920, 1080));
        try
        {
            var ex = new SceneExporter { Level = _landscape.Level, Dirt = _dirt, Thumbnail = thumb };
            string msg = ex.Export(dir, name);
            ShowStatus($"Exported {msg}.\n{hint}");
            _status.AddThemeColorOverride("font_color", UiTheme.Ok);
            GD.Print(_status.Text);
            if (markExported && !_project.IsTemporary)
            {
                _project.LastExported = DateTime.Now;
                await SaveProject();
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

    // ---------------------------------------------------------------- command line helpers
    /// <summary>Test: hold Space, Shift, then Ctrl+S through the real input path and report how the camera moved.</summary>
    async void TestFlyAndQuit()
    {
        async System.Threading.Tasks.Task<Vector3> Hold(params Key[] keys)
        {
            var start = _camera.Position;
            foreach (var k in keys) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, CtrlPressed = keys.Contains(Key.Ctrl) });
            for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var k in keys) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            return _camera.Position - start;
        }
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"space: {await Hold(Key.Space)}");
        GD.Print($"shift: {await Hold(Key.Shift)}");
        GD.Print($"ctrl+s: {await Hold(Key.Ctrl, Key.S)}");
        GD.Print($"ctrl+w: {await Hold(Key.Ctrl, Key.W)}");
        GetTree().Quit();
    }

    /// <summary>Test: take the finish picture from the current view (as photo mode does) and quit.</summary>
    async void TakePhotoAndQuit()
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        StartPhoto();
        await TakePhoto();
        GD.Print($"preview saved: {_project.HasPreview}");
        GetTree().Quit();
    }

    /// <summary>Test: for a grid of screen points, where does a click land, and where does the placed dirt show on screen?</summary>
    async void ProbeDirtAndQuit()
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var size = GetViewport().GetVisibleRect().Size;
        GD.Print($"viewport {size}, window {DisplayServer.WindowGetSize()}, scale factor {GetTree().Root.ContentScaleFactor}");
        foreach (float fx in new[] { 0.3f, 0.5f, 0.7f })
        foreach (float fy in new[] { 0.6f, 0.75f, 0.9f })
        {
            var p = new Vector2(size.X * fx, size.Y * fy);
            if (GroundVoxel(p) is not Vector2I v) { GD.Print($"{p}: no hit"); continue; }
            var area = DirtAreas.MakeArea(v, v);
            double top = _dirt.DirtTopUu(v.X, v.Y, area);
            var world = new Vector3((v.X + 0.5f) * 0.3f, (float)(top / 100), (v.Y + 0.5f) * 0.3f);
            var back = _camera.UnprojectPosition(world);
            GD.Print($"click {p.X:0},{p.Y:0} -> voxel {v} -> dirt drawn at screen {back.X:0},{back.Y:0}  (off by {(back - p).Length():0.0} px)");
        }
        GetTree().Quit();
    }

    async void TakeShotAndQuit(string path, string size)
    {
        if (size != null)
        {
            var wh = size.Split('x').Select(int.Parse).ToArray();
            DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
        }
        _ui.Visible = false;
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"saved {path}");
        GetTree().Quit();
    }
}
