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
///   --fill-water X,Y,DEPTH fill water (Water tool fill) at Unreal X,Y with DEPTH uu, save; with --export-scene then export
///   --tool NAME            start with that tool (Dirt, DirtColumn, DirtSphere, DirtBlob, Water, Select, ...; for pictures)
///   --export-scene NAME    export into the level editor's SaveScenes folder as NAME and quit
///   --box-corners          with an export: thin posts on the corners of each game object's box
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
    WaterLayer _water;
    FlyCamera _camera;
    CanvasLayer _ui;
    Control _hud, _escMenu;
    Label _dirtLabel, _status, _saved;
    Vector2I? _dragStart;
    Crosshair _crosshair;
    /// <summary>The mouse always looks (captured) while editing.</summary>
    const bool MouseLook = true;
    bool _dirty, _busy, _closeAsking;
    /// <summary>Goes up on every dirt change (what is worked out from the dirt, a pool's overflow, is worked out again).</summary>
    int _dirtVersion;
    /// <summary>The window lost focus (Alt+Tab): the camera stays still until a click into the view.</summary>
    bool _focusLost;
    Label _resume;
    ModeIcon _modeIcon;
    Label _modeLabel;
    ToolIcon _toolIcon;
    PanelContainer _topLeft;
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
        _water = new WaterLayer { Name = "Water", Dirt = _dirt };
        // feature 10: the placed water is drawn from the export's own per-pixel water (15 cm, clipped at wall faces)
        _water.Pixels = () => new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.WaterPixels();
        _water.PixelJob = () =>
        {   // copies, so the pass can run while the editor goes on
            var d = _dirt.Snapshot(); var w = _water.Snapshot(d, pools: false);   // pools are drawn as boxes
            var ex = new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = d, Objects = _objects.Objects.Select(o => o.Clone()).ToList(), Water = w };
            return (ex.WaterPixels, () => { w.Free(); d.Free(); });
        };
        _water.DrawPixels = () =>
        {   // the drawn water without the pools (boxes, WaterLayer.RebuildPools)
            var w = _water.Snapshot(_dirt, pools: false);
            try { return new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = _dirt, Objects = _objects.Objects, Water = w }.WaterPixels(); }
            finally { w.Free(); }
        };
        _water.PoolFloorOf = rects => PoolFloor(rects, rects[0].Level, out _);
        AddChild(_dirt);
        AddChild(_water);
        _camera = new FlyCamera
        {
            Name = "Camera",
            MinSpeed = Settings.FlySpeedMin, MaxSpeed = Math.Max(Settings.FlySpeedMin, Settings.FlySpeedMax),
            Sensitivity = 0.003f * Settings.MouseSensitivity,
            InvertY = Settings.InvertY,
            FlyAlongView = Settings.FlyAlongView,
        };
        FlyCamera.ApplyGameFov(_camera, float.TryParse(App.Arg(_args, "--fov"), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float fovArg) ? fovArg : Settings.Fov);
        AddChild(_camera);
        bool selfTest = _args.Any(App.IsSelfTest);   // tests start from today's behaviour, whatever settings.json says
        if (int.TryParse(App.Arg(_args, "--grab-hand"), out int gh)) _grabPreview = gh;
        GizmoFollows = GizmoViewFollows = false;   // PO: every start with the gizmo staying put (F6 is an experiment, not saved)
        if (_project.IsTemporary && int.TryParse(App.Arg(_args, "--level"), out int lvl)) _project.BaseWorld = Math.Clamp(lvl, 0, BaseWorlds.All.Length - 1);
        BuildHud();
        BuildEscMenu();
        BuildTools();
        BuildFinish();
        BuildMapSettings();
        UpdateModeBadge();

        // the level
        var args = _args;
        if (App.Arg(args, "--zscale") is string zs) _landscape.ZScale = double.Parse(zs, CultureInfo.InvariantCulture);
        _landscape.Load(_project.BaseWorld);
        _dirt.Superflat = _project.Superflat;
        UpdateFlyFloor();
        _boundsFrame = DirtAreas.BoundsFrame(_project.BaseWorld == 0 ? null : _landscape);
        AddChild(_boundsFrame);
        _dirt.Areas.AddRange(_project.Areas);
        _dirt.Spheres.AddRange(DirtAreas.SimplifyAll(_project.Spheres));   // older levels stored a point every quarter radius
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
        _water.Bodies.AddRange(_project.Water);
        _water.Rebuild();
        _waterShapeKey = WaterShapeKey();   // drawn for these walls: the first placed lamp or pak model needs no redraw
        UpdateRequired();   // the chips were built before the water was loaded: the Water chip stayed red
        _dirt.Changed += () => { InvalidateAim(); _dirtVersion++; _dirty = true; UpdateDirtLabel(); UpdateSavedLabel(); _waterStale = true; };   // water follows the dirt (once a frame at most, in the background)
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

        SceneExporter.BoxCorners = args.Contains("--box-corners");   // corner posts on each game object's box in the export
        if (App.Arg(args, "--shot") is string shot) TakeShotAndQuit(shot, App.Arg(args, "--size"));
        if (App.Arg(args, "--shot-list") is string shotList) TakeShotListAndQuit(shotList, App.Arg(args, "--size"));
        else if (args.Contains("--export-test-slot")) ExportTestSlot(quit: true);
        else if (App.Arg(args, "--fill-water") is string fw) FillWaterThenExport(fw, App.Arg(args, "--export-scene"));
        else if (App.Arg(args, "--export-scene") is string sceneName) ExportScene(sceneName, quit: true);
        if (args.Contains("--esc")) ToggleEscMenu(true);
        if (args.Contains("--prefab-menu")) OpenMenu();
        if (args.Contains("--map-settings")) OpenMapSettings();
        if (int.TryParse(App.Arg(args, "--weather"), out int wp)) SetWeather(wp);
        if (App.Arg(args, "--render-icons") is string iconDir) RenderIconsAndQuit(iconDir);
        if (args.Contains("--build-showcase")) BuildShowcaseAndQuit();
        if (args.Contains("--build-blocker-test")) BuildBlockerTestAndQuit();
        if (args.Contains("--build-dam-breach")) BuildDamBreachAndQuit();
        if (args.Contains("--build-water-under")) BuildWaterUnderAndQuit();
        if (args.Contains("--build-drain-test")) BuildDrainTestAndQuit();
        if (args.Contains("--add-drain-row")) AddDrainRowAndQuit();
        if (args.Contains("--build-water-45")) BuildWater45AndQuit();
        if (args.Contains("--build-gallery")) BuildGalleryAndQuit();
        if (args.Contains("--build-material-test")) BuildMaterialTestAndQuit();
        if (args.Contains("--build-model-reference")) BuildModelReferenceAndQuit();
        if (args.Contains("--build-open-models")) BuildOpenModelsAndQuit();
        if (args.Contains("--build-asset-gallery")) BuildAssetGalleryAndQuit();
        if (args.Contains("--build-barn-outlines")) BuildBarnOutlinesAndQuit();
        if (args.Contains("--build-model-outlines")) BuildModelOutlinesAndQuit();
        if (App.Arg(args, "--fps-probe") is string fp) FpsProbeAndQuit(double.Parse(fp, CultureInfo.InvariantCulture));
        if (args.Contains("--build-floor-probe")) BuildFloorProbeAndQuit();
        if (args.Contains("--build-practice")) BuildPracticeAndQuit();
        if (args.Contains("--build-mini-site")) BuildMiniSiteAndQuit();
        if (args.Contains("--finish")) { OpenFinish(); ShowFinishForm(); }
        if (App.Arg(args, "--tutorial-page") is string tp) { OpenFinish(); ShowTutorialPage(int.Parse(tp)); }
        if (args.Contains("--dirt-tool")) SetTool(Tool.Dirt);
        if (args.Contains("--paint-tool")) SetTool(Tool.Paint);
        if (args.Contains("--test-slot-check")) ExportTestSlot(quit: false);   // the needs check (a level without missing needs exports!)
        if (args.Contains("--photo")) StartPhoto();
        if (args.Contains("--take-photo")) TakePhotoAndQuit();
        if (args.Contains("--test-fly")) TestFlyAndQuit();
        if (args.Contains("--test-controls")) TestControlsAndQuit();
        if (args.Contains("--test-rename")) TestRenameAndQuit();
        if (args.Contains("--test-paks")) TestPaksAndQuit();
        if (args.Contains("--test-water-sweep")) TestWaterSweepAndQuit();
        if (args.Contains("--test-dirt-delete")) TestDirtDeleteAndQuit();
        if (args.Contains("--test-brush")) TestBrushAndQuit();
        if (args.Contains("--test-gizmo")) TestGizmoAndQuit();
        if (args.Contains("--test-aim")) TestAimAndQuit();
        if (args.Contains("--test-terrain")) TestTerrainEditAndQuit();
        if (App.Arg(args, "--test-pipe") is string tpp) TestPipeAndQuit(tpp);
        if (args.Contains("--test-dirt-drag")) TestDirtDragAndQuit();
        if (args.Contains("--test-stack")) TestStackAndQuit();
        if (args.Contains("--test-tools")) TestToolsAndQuit();
        if (App.Arg(args, "--test-round1") is string r1) TestRound1AndQuit(r1);
        if (App.Arg(args, "--test-round2") is string r2) TestRound2AndQuit(r2);
        if (App.Arg(args, "--test-build") is string tb) TestBuildAndQuit(tb);
        if (args.Contains("--test-block-snap")) TestBlockSnapAndQuit();
        if (args.Contains("--test-water-lag")) TestWaterLagAndQuit();
        if (args.Contains("--test-gizmo-lag")) TestGizmoLagAndQuit();
        if (args.Contains("--test-pool-lag")) TestPoolLagAndQuit();
        if (args.Contains("--test-pak-lag")) TestPakLagAndQuit();
        if (args.Contains("--test-delete")) TestDeleteAndQuit();
        if (args.Contains("--test-wheel")) TestWheelAndQuit();
        if (args.Contains("--test-walk")) TestWalkAndQuit();
        if (args.Contains("--test-climb")) TestClimbAndQuit();
        if (args.Contains("--wheel")) { _wheel.Open(); if (App.Arg(args, "--wheel-at") is string wa) { var xy = wa.Split(','); _wheel.Feed(new Vector2(float.Parse(xy[0]), float.Parse(xy[1]))); } else _wheel.Feed(new Vector2(60, -60)); }
        if (args.Contains("--box-markers")) ToggleBoxMarkers();
        if (App.Arg(args, "--tool") is string tn && System.Enum.TryParse<Tool>(tn, true, out var tl)) SetTool(tl);   // pictures with a tool held
        if (args.Contains("--tab")) { OpenMenu(); if (App.Arg(args, "--tab-group") is string tg) _menu.ShowGroup(tg); }
        if (int.TryParse(App.Arg(args, "--select"), out int selIndex) && selIndex < _objects.Objects.Count)
        { _objects.SetSelection(new[] { _objects.Objects[selIndex] }); SetTool(args.Contains("--scale-tool") ? Tool.Scale : args.Contains("--move-tool") ? Tool.Move : Tool.Rotate); }
        if (args.Contains("--select-terrain")) SelectTerrainForShot(args.Contains("--scale-tool") ? Tool.Scale : args.Contains("--rotate-tool") ? Tool.Rotate : Tool.Move);   // pictures of a selected pool / dirt
        if (args.Contains("--object-settings")) Callable.From(OpenObjectSettings).CallDeferred();   // screenshots of the E dialog (with --select)
        // the first time: the short tour (not in command-line runs: tests and screenshots)
        if (!Settings.TourSeen && !args.Any(a => a.StartsWith("--"))) Callable.From(() => ShowTour()).CallDeferred();
        if (App.Arg(args, "--hold") is string holdId && Objects.Prefabs.Get(holdId) is Objects.Prefab hp) Hold(hp);
        if (args.Contains("--probe-dirt")) ProbeDirtAndQuit();
    }

    public override void _ExitTree()
    {
        // a Pool preview search still running: wait for it (it reads the dirt copy), then free that copy
        if (_previewJob != null) { _previewCancel?.Cancel(); try { _previewJob.Wait(); } catch (AggregateException) { } _previewJob = null; }
        _previewDirt?.Free(); _previewDirt = null;
        GetTree().AutoAcceptQuit = true;
        Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
    }

    // ---------------------------------------------------------------- scene
    void BuildEnvironment()
    {
        AddSkyAndSun(this, _project.Weather);
        SetWeather(_project.Weather);
    }

    GpuParticles3D _fall;
    /// <summary>Sky, light and falling rain / snow / dust for a weather preset.</summary>
    void SetWeather(int preset)
    {
        _project.Weather = preset;
        Weathers.Apply(this, preset);
        _fall?.QueueFree();
        _fall = Weathers.Particles(preset);
        if (_fall != null) AddChild(_fall);
    }

    /// <summary>The editor's sky, fog and sun (also used by the 3D base-world preview).</summary>
    public static void AddSkyAndSun(Node parent, int weather = 0)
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
            // a soft glow only around things brighter than white (the light blue paint, which shines in game)
            GlowEnabled = true, GlowIntensity = 1.2f, GlowStrength = 1.1f, GlowBloom = 0f, GlowHdrThreshold = 0.95f,
            GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Softlight,
        };
        parent.AddChild(new WorldEnvironment { Name = "Env", Environment = env });

        var sun = new DirectionalLight3D { Name = "Sun", LightEnergy = 1.2f, ShadowEnabled = true, DirectionalShadowMaxDistance = 600 };
        parent.AddChild(sun);
        sun.RotationDegrees = new Vector3(-50, -30, 0);
        Weathers.Apply(parent, weather);
    }

    void PreviewView() =>
        _camera.Set(WorldCoords.FromUnreal(PreviewEyeUnreal.X, PreviewEyeUnreal.Y, PreviewEyeUnreal.Z),
                    WorldCoords.YawFromUnreal(PreviewYawUnreal), Mathf.DegToRad(PreviewPitchDeg));

    // ---------------------------------------------------------------- HUD
    void BuildHud()
    {
        _ui = new CanvasLayer { Name = "Hud" };
        AddChild(_ui);
        // dialogs under the CanvasLayer do not inherit the window's theme: give every one the blue theme
        // (and a see-through window background: its square corners showed under the rounded panel)
        _ui.ChildEnteredTree += n => { if (n is Window w) { if (w.Theme == null) w.Theme = UiTheme.Shared; w.TransparentBg = true; } };
        _hud = Fill(new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Shared });
        _ui.AddChild(_hud);

        var panel = new PanelContainer { ThemeTypeVariation = "Overlay", Position = new Vector2(14, 14), CustomMinimumSize = new Vector2(380, 0) };
        _topLeft = panel;
        _hud.AddChild(panel);
        var box = VBox(8);
        panel.AddChild(box);

        var title = Lbl(_project.Title, "HeaderMedium");
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.CustomMinimumSize = new Vector2(350, 0);
        _titleLabel = title;
        box.AddChild(title);
        _folderLabel = Lbl(FolderLine, "Muted");
        box.AddChild(_folderLabel);
        // fly / walk badge (Map settings: E menu)
        var modeRow = HBox(8);
        _modeIcon = new ModeIcon { CustomMinimumSize = new Vector2(30, 30), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        modeRow.AddChild(_modeIcon);
        _modeLabel = Lbl("");
        _modeLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        modeRow.AddChild(_modeLabel);
        box.AddChild(modeRow);

        box.AddChild(new HSeparator());
        var toolRow = HBox(10);
        _toolIcon = new ToolIcon { CustomMinimumSize = new Vector2(46, 46) };
        toolRow.AddChild(_toolIcon);
        _toolLabel = Lbl("", "HeaderSmall");
        _toolLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        toolRow.AddChild(_toolLabel);
        box.AddChild(toolRow);
        _toolHint = Lbl("", "Muted", wrap: true);
        _toolHint.CustomMinimumSize = new Vector2(350, 0);
        box.AddChild(_toolHint);
        // dirt: its own small section (it read like part of the tool's hint)
        box.AddChild(new HSeparator());
        var dirtHead = Lbl("DIRT IN THIS LEVEL", "HeaderSmall");
        dirtHead.AddThemeFontSizeOverride("font_size", 14);
        box.AddChild(dirtHead);
        _dirtLabel = Lbl("", "Muted", wrap: true);
        box.AddChild(_dirtLabel);

        box.AddChild(new HSeparator());
        _saved = Lbl("", "Muted");
        box.AddChild(_saved);
        _status = Lbl("", "Muted", wrap: true);
        _status.CustomMinimumSize = new Vector2(350, 0);
        _status.Visible = false;
        box.AddChild(_status);

        // Finish level and Test in game live in the Esc menu only (one place each, no duplicates)


        _resume = new Label { Text = "Click to continue editing", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
                              HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _resume.AddThemeFontSizeOverride("font_size", 30);
        _resume.AddThemeColorOverride("font_outline_color", UiTheme.Background);
        _resume.AddThemeConstantOverride("outline_size", 8);
        _hud.AddChild(Fill(_resume));

        _crosshair = new Crosshair { MouseFilter = Control.MouseFilterEnum.Ignore };
        _crosshair.SetAnchorsPreset(Control.LayoutPreset.Center);
        _crosshair.Size = new Vector2(420, 70);
        _crosshair.Position -= _crosshair.Size / 2;
        _crosshair.Visible = true;
        _hud.AddChild(_crosshair);
    }

/// <summary>A message on the status line (for the app: F11 while embedded in the Godot editor).</summary>
    public void Notify(string text) => ShowStatus(text);

        void ShowStatus(string text)
    {
        _status.Text = text;
        _status.Visible = text.Length > 0;
    }

    string SceneName => _project.IsTemporary ? "editor_map" : _project.Name;

    /// <summary>A file name that also works on Windows (DrainSim runs under Proton there): Linux only forbids '/'.</summary>
    static bool SafeSceneName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) < 0 && !name.Any(char.IsControl)
        && !name.EndsWith('.') && !name.EndsWith(' ')
        && !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    void UpdateDirtLabel()
    {
        int areas = _dirt.Areas.Count, strokes = _dirt.Spheres.Where(s => s.Stroke > 0).Select(s => s.Stroke).Distinct().Count(),
            blobs = _dirt.Spheres.Count(s => s.Stroke == 0);
        string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        _dirtLabel.Text = areas == 0 && strokes + blobs == 0
            ? "None yet. Hold Q and pick Dirt to add some."
            : $"{Count(areas, "area", "areas")} (swept boxes)   ·   {Count(strokes, "brush stroke", "brush strokes")}   ·   {Count(blobs, "blob", "blobs")}"
              + (areas > 0 && _objects?.Objects.Any(o => o.PrefabId == "player_start") != true ? "\nNo player start: the player starts on the first area." : "");
    }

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
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(420, 0) };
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
        var play = Btn("Test in game (test slot)", () => { ToggleEscMenu(false); TestInGame(); });
        play.TooltipText = "Play this level in DrainSim with the truck and all tools, in your copy of the test slot map.";
        box.AddChild(play);
        var quick = Btn("Quick export to the level editor", () => { ToggleEscMenu(false); ExportScene(SceneName, quit: false); });
        quick.TooltipText = "Write the level into DrainSim's level editor now, without the finishing steps (no truck when played there).";
        box.AddChild(quick);
        var fin = Btn("Finish level", OpenFinish);
        fin.Disabled = _project.IsTemporary;
        fin.TooltipText = "Description, picture, checks, export and how to publish";
        box.AddChild(fin);
        box.AddChild(Btn("Map settings", OpenMapSettings));
        // level-wide actions (the E ring had them; E now opens the aimed object's settings)
        var acts = new GridContainer { Columns = 2 };
        acts.AddThemeConstantOverride("h_separation", 8);
        acts.AddThemeConstantOverride("v_separation", 8);
        void Act(string text, Action a) { var b = Btn(text, () => { ToggleEscMenu(false); a(); }); b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; acts.AddChild(b); }
        Act("Show all hidden", () => ShowOrUnlockAll(true));
        Act("Unlock all", () => ShowOrUnlockAll(false));
        Act("Clear dirt", () => Confirm(_ui, "Clear dirt", "Remove all dirt (areas, blocks, brush strokes, blobs)? (Ctrl+Z brings them back)", "Clear", () => _dirt.Clear()));
        Act("Show the tour", () => ShowTour());
        box.AddChild(acts);
        box.AddChild(Gap(4));
        box.AddChild(Btn(_project.IsTemporary ? "Exit to menu" : "Save and exit to menu", () => _ = ExitToMenu()));
        if (!_project.IsTemporary)
        {
            var discard = Btn("Exit without saving", () => Confirm(_ui, "Exit without saving",
                "Leave the level and throw away the changes since the last save?" + (Settings.AutosaveMinutes > 0 ? $"\n(Autosave runs every {Settings.AutosaveMinutes} min; what it saved stays.)" : ""),
                "Exit without saving", () => _app.CloseEditor()), "FlatButton");
            discard.AddThemeColorOverride("font_color", UiTheme.Error);
            box.AddChild(discard);
        }
    }

    void UpdateModeBadge()
    {
        if (_modeIcon == null) return;
        bool walk = _camera.Walking;
        _modeIcon.Walking = walk;
        _modeIcon.QueueRedraw();
        _modeLabel.Text = walk ? "Walking   ·   F flies" : "Flying   ·   F walks";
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
        if (_focusLost)
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) _focusLost = false;
            if (e is InputEventMouseButton or InputEventMouseMotion) { GetViewport().SetInputAsHandled(); return; }
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (HandleFinishKeys(k)) { GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape && MapSettingsOpen) { CloseMapSettings(); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape) { ToggleEscMenu(!_escMenu.Visible); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.S && k.CtrlPressed && !_project.IsTemporary) { _ = SaveProject(); GetViewport().SetInputAsHandled(); return; }
            // undo/redo by key label (Ctrl+Z is the key printed "Z" on any layout)
            if (k.CtrlPressed && !_escMenu.Visible && !FinishOpen && (k.Keycode == Key.Z || k.Keycode == Key.Y))
            {
                bool redo = k.Keycode == Key.Y || k.ShiftPressed;
                _dragStart = null; _dirt.ShowPreview(null);
                if (!UndoRedo(redo)) ShowStatus(redo ? "Nothing to redo." : "Nothing to undo.");
                else ShowStatus("");
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        if (_escMenu.Visible || FinishOpen || MapSettingsOpen) return;
        if (HandleToolInput(e)) { GetViewport().SetInputAsHandled(); return; }
        if (!DirtMode) return;
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            var v = GroundVoxel(PointerPosition(mb.Position));
            if (mb.Pressed)
            {
                if (v is Vector2I start && DirtAreas.Inside(start))
                {
                    _dirtCornerZ = double.NaN; _dirtWheelRaise = double.NaN; _dragStart = start;
                    _dragStartCorner = _snap && GroundPoint(PointerPosition(mb.Position)) is Vector3 gp ? CornerOf(gp) : null;   // snap: on the nearest spike
                    _dirt.ShowPreview(MakeDirt(start, start));
                }
                else ShowStatus("Dirt only fits inside the red border (the 153.6 m build area).");
            }
            else if (_dragStart.HasValue)
            {
                var swept = SweptDirt(PointerPosition(mb.Position));
                _dirt.ShowPreview(null);
                _dirt.Add(swept);   // the far corner may lie outside: it stops at the frame
                _dragStart = null;
                ShowStatus("");
            }
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion mm && _dragStart.HasValue)
            _dirt.ShowPreview(_sweptDirt = SweptDirt(PointerPosition(mm.Position)));
    }

    /// <summary>Dirt sweep: the far corner, like the water box: the aimed surface when closer than 5 m, else the point
    /// 5 m ahead along the cursor ray (so it also works aiming at the sky or far away).</summary>
    Vector2I? _dragStartCorner;   // with Snap: the sweep runs from spike to spike (voxel corners), not from cell to cell

    /// <summary>The dirt being swept from the start to where the cursor reaches (DirtReach); with Snap from the start
    /// spike to the spike nearest the far corner.</summary>
    DirtAreas.Area SweptDirt(Vector2 screen)
    {
        var p = DirtReach(screen);
        _dirtCornerZ = p.Y * 100;
        if (_dragStartCorner is Vector2I c0) { var (a, b) = CornerCells(c0, CornerOf(p)); return MakeDirt(a, b); }
        return MakeDirt(_dragStart.Value, DirtAreas.VoxelAt(p));
    }
    /// <summary>The dirt sweep's far corner: the aimed surface when it is closer than the dirt reach (setting, 40 m), else the point 5 m ahead
    /// along the cursor ray, so looking over the ground (or up) raises the dirt to that height (Godot coordinates). The
    /// water box follows the aimed ground at any distance instead (WaterReach).</summary>
    Vector3 DirtReach(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        return Aim(screen, AimKind.Solid, AimKind.None, Settings.DirtReachM)?.Position ?? from + dir * WaterReachM;
    }
    DirtAreas.Area? _sweptDirt;   // the sweep's current area (crosshair hint)
    double _dirtCornerZ = double.NaN;
    double _dirtWheelRaise = double.NaN;   // uu: the height set with the wheel during this sweep (NaN: not used)   // uu: height of the sweep's far corner (the dirt rises to it, like water)

    /// <summary>A dirt rectangle for the current tool: flat area, or quick-to-dig columns of the chosen height.</summary>
    DirtAreas.Area MakeDirt(Vector2I a, Vector2I b)
    {
        var area = DirtAreas.MakeArea(a, b);
        if (_tool == Tool.DirtColumn) area = area with { Column = true };   // a block: straight sides, digs away quickly
        // the top rises to the far corner's height when that is higher than the usual 0.5 m (fly up while sweeping)
        double limit = Formats.GameUnits.MaxTopZ - _dirt.SurfaceUu(a.X, a.Y);
        // the wheel's height while sweeping, else (or when flying up reaches higher) the far corner's height
        double raise = double.IsNaN(_dirtCornerZ) ? double.NaN : _dirtCornerZ - _dirt.SurfaceUu(a.X, a.Y);
        if (!double.IsNaN(_dirtWheelRaise)) return area with { Raise = Math.Min(double.IsNaN(raise) ? _dirtWheelRaise : Math.Max(raise, _dirtWheelRaise), limit) };
        if (double.IsNaN(raise)) return area;
        return raise > _dirt.RaiseUu ? area with { Raise = Math.Min(raise, limit) } : area;
    }

    /// <summary>Where the user aims: the crosshair while the mouse is captured, else the mouse.</summary>
    Vector2 PointerPosition(Vector2 mouse) => _aimOverride ??
        (Input.MouseMode == Input.MouseModeEnum.Captured ? GetViewport().GetVisibleRect().Size / 2 : mouse);

    /// <summary>Mouse captured for looking, unless a menu or a dialog needs the cursor.</summary>
    void UpdateMouseMode()
    {
        if (_resume != null) _resume.Visible = _focusLost && !_escMenu.Visible && !FinishOpen;
        if (!DisplayServer.WindowIsFocused()) return;
        bool free = _focusLost || MapSettingsOpen || _escMenu.Visible || _finish.Visible || _menu.Visible || DialogOpen();
        var want = free ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        if (Input.MouseMode != want) Input.MouseMode = want;
    }

    /// <summary>The crosshair's hand: 2 while dragging a gizmo handle, 1 over one (a press would grab it), else 0. The Move /
    /// Scale middle belongs to the object (StartGizmoDrag), so no hand there.</summary>
    int GrabState(Vector2 at)
    {
        if (GizmoDragging) return 2;
        bool onHandle = GizmoTool && _hotHandle >= 0 && GizmoPrimary != null
                        && (_tool == Tool.Rotate || Behind(GizmoCentre()) || Screen(GizmoCentre()).DistanceTo(at) >= 24);
        return onHandle ? 1 : 0;
    }
    int? _grabPreview;

    /// <summary>Move tool: how far the hold on an object is towards starting the free grab (0..1), -1 when no hold runs.</summary>
    float HoldProgress() => _pendingGrabMs != 0 && !_moving && _tool == Tool.Move
        ? Mathf.Clamp((Time.GetTicksMsec() - _pendingGrabMs) / (float)GrabDelayMs, 0, 1) : -1;   // --grab-hand N: pictures of the hand

    bool DialogOpen() => _ui.FindChildren("*", "Window", true, false).Any(n => n is Window w && w.Visible);

    /// <summary>Crosshair: a plus, or a red X where dirt cannot go while the dirt tool is on.</summary>
    void UpdateCrosshair()
    {
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        _crosshair.Visible = captured && _hud.Visible;
        if (!captured) return;
        var center = GetViewport().GetVisibleRect().Size / 2;
        var v = GroundVoxel(center);
        // (no X for water: sweeping works anywhere; the ring marker turns red where a click would run out)
        bool blocked = (DirtMode || _tool is Tool.DirtSphere or Tool.DirtBlob) && _dragStart == null && !(v is Vector2I c && DirtAreas.Inside(c));
        _crosshair.SetBlocked(blocked, _tool == Tool.Water ? "" : "Dirt only fits inside the red border");
        // a hand over a gizmo handle (open: it can be grabbed, closed: while dragging); the Move / Scale middle belongs to the object
        _crosshair.SetGrab(_grabPreview ?? GrabState(center));
        _crosshair.Progress = _grabPreview != null && _args.Contains("--hold-ring") ? 0.6f : HoldProgress();
        if (_dragStart.HasValue) _dirt.ShowPreview(SweptDirt(center));
    }

    /// <summary>Voxel column under the mouse: hit on the landscape, else on the default dirt surface.</summary>
    Vector2I? GroundVoxel(Vector2 screen) => GroundPoint(screen) is Vector3 p ? DirtAreas.VoxelAt(p) : null;
    /// <summary>The 15 cm water cell under the crosshair's ground point.</summary>
    Vector2I? GroundCell(Vector2 screen) => GroundPoint(screen) is Vector3 p ? WaterLayer.CellAt(p) : null;

    /// <summary>The aimed surface (Godot coordinates): any hit, else the default dirt surface plane.</summary>
    Vector3? GroundPoint(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        if (Aim(screen, AimKind.Solid) is AimHit h) return h.Position;
        float y = (float)(Formats.GameUnits.DefaultSurfaceZ / 100);
        if (Mathf.Abs(dir.Y) < 1e-4f) return null;
        float t = (y - from.Y) / dir.Y;
        return t > 0 ? from + dir * t : null;
    }

    /// <summary>The voxel corner (a grid spike) nearest a Godot point: corner (i, j) lies at Unreal (30 i, 30 j).</summary>
    static Vector2I CornerOf(Vector3 godot) =>
        new(Mathf.RoundToInt(godot.X * 100 / (float)Formats.GameUnits.Voxel), Mathf.RoundToInt(godot.Z * 100 / (float)Formats.GameUnits.Voxel));

    /// <summary>The water dot (15 cm water-pixel corner) nearest a Godot point: corner (i, j) lies at Unreal (15 i, 15 j).</summary>
    static Vector2I WaterCornerOf(Vector3 godot) =>
        new(Mathf.RoundToInt(godot.X * 100 / (float)Formats.GameUnits.CapturePixel), Mathf.RoundToInt(godot.Z * 100 / (float)Formats.GameUnits.CapturePixel));

    /// <summary>The voxel columns a rectangle between two water dots covers (water is still kept per 30 cm column until
    /// feature 10; the export stops it at wall faces per 15 cm pixel).</summary>
    static (Vector2I A, Vector2I B) WaterCornerCells(Vector2I c0, Vector2I c1)
    {
        // water cells are 15 cm (feature 10): dot i is the edge between cells i - 1 and i
        int x0 = Math.Min(c0.X, c1.X), y0 = Math.Min(c0.Y, c1.Y);
        return (new Vector2I(x0, y0), new Vector2I(Math.Max(Math.Max(c0.X, c1.X) - 1, x0), Math.Max(Math.Max(c0.Y, c1.Y) - 1, y0)));
    }

    /// <summary>The columns between two voxel corners (inclusive cells; at least one column each way).</summary>
    static (Vector2I A, Vector2I B) CornerCells(Vector2I c0, Vector2I c1)
    {
        int x0 = Math.Min(c0.X, c1.X), x1 = Math.Max(c0.X, c1.X) - 1, y0 = Math.Min(c0.Y, c1.Y), y1 = Math.Max(c0.Y, c1.Y) - 1;
        return (new Vector2I(x0, y0), new Vector2I(Math.Max(x1, x0), Math.Max(y1, y0)));
    }

    public override void _Process(double delta)
    {
        if (_fall != null) _fall.GlobalPosition = _camera.GlobalPosition + Vector3.Up * 6;
        UpdateMouseMode();
        UpdateCrosshair();
        WatchWheelRelease();
        ProcessTools();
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
        if (what == NotificationApplicationFocusOut && _camera != null)
        {   // Alt+Tab: stop looking and moving; a click into the view resumes
            _focusLost = true;
            _camera.StopLooking();
            if (OpenRing != null) CloseWheel(apply: false);
        }
        if (what == NotificationWMCloseRequest && !_project.IsTemporary && !_closeAsking)
        {
            try { CopyToProject(); _project.Save(Settings.BackupsToKeep); }
            catch (Exception err)
            {   // keep the window open: quitting now would lose the work
                GD.PrintErr("Save on close failed: " + err.Message);
                Fail("Saving failed: " + err.Message, false);
                _closeAsking = true;   // one dialog, however often the window's close button is clicked
                var d = new ConfirmationDialog { Title = "Saving failed", DialogText = $"The level could not be saved:\n{err.Message}\n\nClose anyway and lose the changes since the last save?",
                                                 OkButtonText = "Close without saving", DialogAutowrap = true, MinSize = new Vector2I(460, 0) };
                d.Confirmed += () => GetTree().Quit();
                d.Canceled += () => { _closeAsking = false; d.QueueFree(); };
                _ui.AddChild(d);
                d.PopupCentered();
                return;
            }
            GetTree().Quit();
        }
    }

    // ---------------------------------------------------------------- saving
    void CopyToProject()
    {
        _project.Areas.Clear(); _project.Areas.AddRange(_dirt.Areas);
        _project.Objects.Clear(); _project.Objects.AddRange(_objects.Objects.Select(o => o.Clone()));
        _project.Water.Clear(); _project.Water.AddRange(_water.Bodies);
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

    /// <summary>
    /// The game's minimap picture: straight down, 1024 x 1024 px over 30000 uu around the map centre, +X to the left and +Y
    /// up (measured on the original Barns minimap: water blockers, trees and parked cars land within a few pixels of
    /// 511.5 - world / 29.3). Editor-only helpers are left out.
    /// </summary>
    async Task<Image> CaptureMinimap()
    {
        const int px = 1024;
        var vp = new SubViewport { Size = new Vector2I(px, px), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa2X };
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 300, Near = 1, Far = 3000, KeepAspect = Camera3D.KeepAspectEnum.Height,
                                 CullMask = 0xFFFFF & ~DirtAreas.EditorOnlyLayer,
                                 // its own clear view: the level's fog (rain, snow) washed the picture out from up there
                                 Environment = new Godot.Environment
                                 {
                                     BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.05f, 0.05f, 0.05f),
                                     AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.75f, 0.75f), AmbientLightEnergy = 0.6f,
                                     FogEnabled = false, VolumetricFogEnabled = false, TonemapMode = Godot.Environment.ToneMapper.Filmic,
                                 } };
        bool fallWas = _fall?.Visible ?? false;
        if (_fall != null) _fall.Visible = false;   // no rain streaks in the picture
        vp.AddChild(cam);
        AddChild(vp);
        // screen right = Godot -X (Unreal -X), screen up = Godot +Z (Unreal +Y), looking down
        cam.GlobalTransform = new Transform3D(new Basis(new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 1, 0)), new Vector3(0, 60, 0));
        cam.Current = true;
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        if (_fall != null) _fall.Visible = fallWas;
        img.Convert(Image.Format.Rgb8);
        return img;
    }

    /// <summary>Render the current camera view without the HUD (a second camera in a SubViewport of the same world).</summary>
    async Task<Image> Capture(Vector2I size)
    {
        var vp = new SubViewport { Size = size, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa2X };
        var cam = new Camera3D { KeepAspect = _camera.KeepAspect, Fov = _camera.Fov, Near = _camera.Near, Far = _camera.Far,
                                 CullMask = 0xFFFFF & ~DirtAreas.EditorOnlyLayer };   // no map border or drag preview in pictures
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

    void ExportScene(string name, bool quit, Action<bool> done = null)
    {
        string dir = Settings.ScenesDir;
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
        string hint = $"In DrainSim: Level editor > Load > \"{name}\".";
        bool exists = System.IO.File.Exists(System.IO.Path.Combine(dir, name + ".json"));
        if (!quit && done == null && exists && !_project.WroteScene(dir, name))   // "Finish level" lists this in its checks instead
            Confirm(_hud, "Replace scene?", $"The level editor already has a scene called \"{name}\" that this level did not write.\nReplace it?", "Replace",
                () => _ = Export(dir, name, hint, quit, markExported: true, done));
        else _ = Export(dir, name, hint, quit, markExported: true, done);
    }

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

    /// <summary>Esc > Test in game: first the steps (until "don't show again"), then into the test slot.</summary>
    void TestInGame()
    {
        if (!Settings.ShowTestTutorial) { ExportTestSlot(quit: false); return; }
        var d = new ConfirmationDialog { Title = "Test in game", OkButtonText = "Put it in the test slot", CancelButtonText = "Cancel", MinSize = new Vector2I(640, 0), Theme = UiTheme.Shared };
        var box = VBox(10);
        box.AddChild(Lbl("Play your level in DrainSim with the truck", "HeaderSmall"));
        string[] steps =
        {
            $"1.  This puts your level into your own copy of the test slot map \"{GamePaths.TestSlotTitle}\". Nothing is uploaded; nobody else sees it.",
            "2.  Start DrainSim (normally, not the level editor). Already running? Leave the mission and start it again after this.",
            "3.  Play > Continue, walk to the mission board and press E.",
            $"4.  Click the workshop icon (top left of the map), open the Workshop tab and pick \"{GamePaths.TestSlotTitle}\".",
            "5.  Press Start Mission. The truck is there with all tools.",
            "Changed something? Test in game again, then restart the mission. If a Steam update brings the original level back, test again.",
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
        var d = new AcceptDialog { Title = "Test in game", DialogAutowrap = true, MinSize = new Vector2I(560, 0), OkButtonText = "Close" };
        d.DialogText = id == ""
            ? "No test slot set up yet.\n\nIn DrainSim's own level editor a level has no truck, so there are no tools to test with. " +
              $"The test slot is the Workshop map \"{GamePaths.TestSlotTitle}\"; this editor puts your level into your own copy of it.\n\n" +
              "1. Subscribe to the test slot map on the Steam Workshop and start DrainSim once, so it downloads.\n" +
              "2. Paste its Workshop link under Settings > Test in game.\n" +
              "3. Press Esc > Test in game (test slot) here.\n" +
              $"4. In DrainSim: Play > Continue, mission board (E) > workshop icon > Workshop tab > {GamePaths.TestSlotTitle} > Start Mission."
            : $"Subscribe to the test slot map \"{GamePaths.TestSlotTitle}\" on the Steam Workshop once, start DrainSim so it " +
              "downloads, then press Test in game again.\n\nThe editor only replaces your local copy of that map; nothing is uploaded.";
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

    async Task Export(string dir, string name, string hint, bool quit, bool markExported, Action<bool> done = null)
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
            var ex = new SceneExporter { Owner = _project.IsTemporary || !markExported ? null : _project.Id, Level = _landscape.Level, Weather = _project.Weather, Superflat = _project.Superflat, Dirt = _dirt, Thumbnail = thumb, Minimap = minimap, Objects = _objects.Objects, Water = _water };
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
            if (markExported && !_project.IsTemporary)
            {
                _project.LastExported = DateTime.Now;
                _project.ExportedScene = name;
                ok = true;   // the game's files are written: a failing save after it is reported on its own (SaveProject)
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
        GD.Print($"e: {await Hold(Key.E)}   c: {await Hold(Key.C)}");
        // the ramp: hold W for 3 s, print the speed every half second
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = true });
        var ramp = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 6; i++) { await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout); ramp.Add($"{_camera.Speed:0.0}"); }
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = false });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"ramp m/s every 0.5 s: {string.Join(", ", ramp)}   (min {_camera.MinSpeed}, max {_camera.MaxSpeed}); after letting go: {_camera.Speed:0.0}");
        GetTree().Quit();
    }

    /// <summary>Test: with the mouse captured, press left at the crosshair, strafe sideways (D), release; print the new area.</summary>
    async void TestDirtDragAndQuit()
    {
        SetTool(Tool.Dirt);
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"mouse mode {Input.MouseMode}, aiming at {GroundVoxel(GetViewport().GetVisibleRect().Size / 2)}");
        int before = _dirt.Areas.Count;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(5, 5) });
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = true });
        for (int i = 0; i < 40; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = false });
        GD.Print($"aiming at {GroundVoxel(GetViewport().GetVisibleRect().Size / 2)} before release");
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(5, 5) });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print(_dirt.Areas.Count > before ? $"new area {_dirt.Areas[^1]}" : "no area added");
        GetTree().Quit();
    }

    /// <summary>Test: dirt on dirt stacks up; Ctrl+Z / Ctrl+Y (real key events) undo and redo.</summary>
    async void TestStackAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _dirt.Clear();
        double ground = _dirt.GroundUu(0, 0);
        _dirt.Add(new DirtAreas.Area(-20, -20, 20, 20));
        double one = _dirt.SurfaceUu(0, 0);
        _dirt.Add(new DirtAreas.Area(-8, -8, 8, 8));
        double two = _dirt.SurfaceUu(0, 0);
        GD.Print($"stack: ground {ground:0.0}, one area {one:0.0}, two areas {two:0.0} uu; edge of the lower one stays {_dirt.SurfaceUu(15, 15):0.0}");
        async System.Threading.Tasks.Task Key(Key key, bool shift = false)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true, CtrlPressed = true, ShiftPressed = shift });
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await Key(Godot.Key.Z); GD.Print($"after Ctrl+Z: {_dirt.Areas.Count} areas, top {_dirt.SurfaceUu(0, 0):0.0}");
        await Key(Godot.Key.Z); GD.Print($"after Ctrl+Z: {_dirt.Areas.Count} areas");
        await Key(Godot.Key.Y); GD.Print($"after Ctrl+Y: {_dirt.Areas.Count} areas");
        await Key(Godot.Key.Z, shift: true); GD.Print($"after Ctrl+Shift+Z: {_dirt.Areas.Count} areas, top {_dirt.SurfaceUu(0, 0):0.0}");
        GetTree().Quit();
    }

    /// <summary>Test: walk mode from the air lands on the ground at eye height; double Space switches back.</summary>
    async void TestWalkAndQuit()
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"start: camera y {_camera.Position.Y:0.00} m, ground {_dirt.SurfaceUu(DirtAreas.VoxelAt(_camera.Position).X, DirtAreas.VoxelAt(_camera.Position).Y) / 100:0.00} m");
        _camera.SetWalking(true);
        for (int i = 0; i < 240; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"walking {_camera.Walking}: camera y {_camera.Position.Y:0.00} m (eye 1.65 m above the feet)");
        _camera.SetWalking(false);
        GD.Print($"walking {_camera.Walking}");
        GetTree().Quit();
    }

    /// <summary>Test: jump height on flat ground, then climbing a 1.25 m block and failing at a 2 m wall (real key events).</summary>
    async void TestClimbAndQuit()
    {
        async System.Threading.Tasks.Task Phys(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); }
        void Key(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
        float G = (float)(Formats.GameUnits.DefaultSurfaceZ);
        _objects.Objects.Clear();
        _objects.Objects.Add(new Objects.PlacedObject { PrefabId = "block", Position = new Vector3(300, 0, G + 62.5f), Size = new Vector3(100, 300, 125), Material = "white" });
        _objects.Objects.Add(new Objects.PlacedObject { PrefabId = "block", Position = new Vector3(300, 600, G + 100), Size = new Vector3(100, 300, 200), Material = "white" });
        _objects.Rebuild();
        _camera.Set(WorldCoords.FromUnreal(0, 0, G + 160), WorldCoords.YawFromUnreal(0), 0);
        _camera.SetWalking(true);
        await Phys(90);
        float floorEye = _camera.Position.Y, peak = floorEye;
        Key(Godot.Key.Space, true); await Phys(2); Key(Godot.Key.Space, false);
        for (int i = 0; i < 90; i++) { await Phys(1); peak = Mathf.Max(peak, _camera.Position.Y); }
        GD.Print($"jump: {peak - floorEye:0.00} m");
        Key(Godot.Key.W, true); await Phys(40); Key(Godot.Key.Space, true); await Phys(3); Key(Godot.Key.Space, false); Key(Godot.Key.W, false);
        await Phys(30);
        GD.Print($"climb 1.25 m block: eye {_camera.Position.Y - floorEye:0.00} m above the floor eye height");
        _camera.SetWalking(false);
        _camera.Set(WorldCoords.FromUnreal(0, 600, G + 160), WorldCoords.YawFromUnreal(0), 0);
        _camera.SetWalking(true);
        await Phys(60);
        Key(Godot.Key.W, true); await Phys(40); Key(Godot.Key.Space, true); await Phys(3); Key(Godot.Key.Space, false); Key(Godot.Key.W, false);
        await Phys(60);
        GD.Print($"2 m wall: eye {_camera.Position.Y - floorEye:0.00} m above the floor eye height");
        GetTree().Quit();
    }

    /// <summary>Test: the phase 2 tools through real input events, then an export.</summary>
    async void TestToolsAndQuit()
    {
        async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async System.Threading.Tasks.Task Key(Key k, bool ctrl = false)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, CtrlPressed = ctrl });
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
            await Frames(2);
        }
        async System.Threading.Tasks.Task Click(MouseButton b, bool pressed = true, bool release = true)
        {
            var c = GetViewport().GetVisibleRect().Size / 2;
            if (pressed) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = c });
            if (release) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = c });
            await Frames(3);
        }
        string Desc(Objects.PlacedObject o) => $"{o.PrefabId} at ({o.Position.X:0},{o.Position.Y:0},{o.Position.Z:0}) yaw {o.Yaw:0} size ({o.Size.X:0},{o.Size.Y:0},{o.Size.Z:0})";
        await Frames(10);
        _objects.Objects.Clear(); _objects.Rebuild();
        await Key(Godot.Key.Key1);
        GD.Print($"1: tool {_tool}, holding {_template?.PrefabId}, ghost {(_ghost != null ? Desc(_ghost) : "none")}");
        if (_ghost != null) GD.Print($"   ground under the snapped spot {_landscape.HeightAtUnreal(_ghost.Position.X, _ghost.Position.Y) ?? Formats.GameUnits.DefaultSurfaceZ:0}, wall bottom {_ghost.Position.Z - _ghost.HalfHeightUu():0}");
        await Click(MouseButton.Left);
        GD.Print($"placed: {_objects.Objects.Count} -> {Desc(_objects.Objects[0])}");
        SetTool(Tool.Rotate);
        await Click(MouseButton.WheelUp);
        GD.Print($"rotate aimed (nothing selected): {Desc(_objects.Objects[0])}, hint '{_crosshair.Hint}'");
        await Click(MouseButton.Right);
        GD.Print($"right click: tool {_tool}, selected {_objects.Selected.Count}");
        SetTool(Tool.Rotate);
        await Click(MouseButton.WheelUp); await Click(MouseButton.WheelUp);
        GD.Print($"rotate x2: {Desc(_objects.Objects[0])}");
        SetTool(Tool.Scale);
        await Click(MouseButton.WheelUp);
        GD.Print($"scale: {Desc(_objects.Objects[0])}");
        await Key(Godot.Key.D, ctrl: true);
        GD.Print($"ctrl+d: {_objects.Objects.Count} objects, tool {_tool}, selected {_objects.Selected.Count}");
        await Key(Godot.Key.Delete);
        GD.Print($"del: {_objects.Objects.Count} objects");
        await Key(Godot.Key.Z, ctrl: true);
        GD.Print($"ctrl+z: {_objects.Objects.Count} objects");
        await Key(Godot.Key.Y, ctrl: true);
        GD.Print($"ctrl+y: {_objects.Objects.Count} objects");
        await Key(Godot.Key.Key8);
        await Click(MouseButton.Left);
        await Key(Godot.Key.Key9);
        await Click(MouseButton.Left);
        GD.Print($"spawns: {string.Join(", ", _objects.Objects.Select(Desc))}");
        if (App.Arg(_args, "--scenes") != null) ExportScene("tools_test", quit: true);
        else GetTree().Quit();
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
        foreach (float fy in new[] { 0.42f, 0.46f, 0.5f, 0.6f, 0.75f, 0.9f })
        {
            var p = new Vector2(size.X * fx, size.Y * fy);
            if (GroundVoxel(p) is not Vector2I v) { GD.Print($"{p}: no hit"); continue; }
            var area = DirtAreas.MakeArea(v, v);   // what a click places (clamped to the dirt square)
            bool inside = v.X >= DirtAreas.MinVoxel && v.X <= DirtAreas.MaxVoxel && v.Y >= DirtAreas.MinVoxel && v.Y <= DirtAreas.MaxVoxel;
            double top = _dirt.SurfaceUu(area.X0, area.Y0) + _dirt.RaiseUu;
            var world = new Vector3((area.X0 + 0.5f) * 0.3f, (float)(top / 100), (area.Y0 + 0.5f) * 0.3f);
            GD.Print($"   inside dirt square: {inside}");
            var back = _camera.UnprojectPosition(world);
            GD.Print($"click {p.X:0},{p.Y:0} -> voxel {v} -> dirt drawn at screen {back.X:0},{back.Y:0}  (off by {(back - p).Length():0.0} px)");
        }
        GetTree().Quit();
    }

    /// <summary>`--select-terrain` (with `--cam`, `--shot`): selects the water or dirt under the screen's centre once the
    /// colliders are in place, with the Move tool (`--scale-tool`, `--rotate-tool` for the others).</summary>
    async void SelectTerrainForShot(Tool tool)
    {
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _focusLost = false;
        var tp = TerrainProxyAt(GetViewport().GetVisibleRect().Size / 2);
        GD.Print($"select-terrain: {(tp == null ? "nothing under the centre" : tp.Name)}");
        if (tp == null) return;
        _objects.SetSelection(new Objects.PlacedObject[] { tp }); SetTool(tool);
        if (App.Arg(_args, "--tool") == "Water") { SetTool(Tool.Water); _waterPool = true; _objects.SetSelection(new Objects.PlacedObject[] { tp }); UpdateKeymap(); UpdatePaintStrip(); }   // the Water tool's Pool mode
        if (App.Arg(_args, "--cam2") is string cam)
        {   // then look from here (the first --cam only had to aim at it)
            var cv = cam.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            _camera.Set(WorldCoords.FromUnreal(cv[0], cv[1], cv[2]), WorldCoords.YawFromUnreal(cv[3]), Mathf.DegToRad(cv[4]));
        }
    }

    async void TakeShotAndQuit(string path, string size)
    {
        if (size != null)
        {
            var wh = size.Split('x').Select(int.Parse).ToArray();
            DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
        }
        _ui.Visible = _args.Contains("--shot-ui");   // --shot-ui: keep the interface in the picture
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"saved {path}");
        GetTree().Quit();
    }

    /// <summary>`--shot-list FILE`: one picture per line `path x y z yaw pitch` (camera in Unreal cm and degrees, as
    /// --cam), all in one run.</summary>
    async void TakeShotListAndQuit(string file, string size)
    {
        if (size != null)
        {
            var wh = size.Split('x').Select(int.Parse).ToArray();
            DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
        }
        _ui.Visible = false;
        _objects.SetSelection(Array.Empty<Objects.PlacedObject>());
        SetTool(Tool.Select);
        _gizmo.Visible = false;   // no handles or midpoint dots in the pictures
        _noMidpoints = true;
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        foreach (var line in System.IO.File.ReadAllLines(file))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 6) continue;
            double D(int k) => double.Parse(f[k], CultureInfo.InvariantCulture);
            _camera.Set(WorldCoords.FromUnreal(D(1), D(2), D(3)), WorldCoords.YawFromUnreal((float)D(4)), Mathf.DegToRad((float)D(5)));
            for (int i = 0; i < 8; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(f[0]);
        }
        GD.Print($"saved the pictures of {file}");
        GetTree().Quit();
    }
}

/// <summary>Centre-screen crosshair; a red X with a hint where dirt cannot be placed.</summary>
public partial class Crosshair : Control
{
    bool _blocked;
    string _hint = "";
    FontVariation _thin;
    /// <summary>Short line under the crosshair: what the current tool would do here.</summary>
    public string Hint { get => _hint; set { if (value != _hint) { _hint = value ?? ""; QueueRedraw(); } } }

    string _blockedText = "";
    int _grab;   // 0 crosshair, 1 open hand (over a gizmo handle), 2 closed hand (dragging one)
    public int Grab => _grab;
    public void SetGrab(int g) { if (g == _grab) return; _grab = g; QueueRedraw(); }

    float _progress = -1;
    /// <summary>A ring around the crosshair filling up while a hold runs (Move: until the free grab starts); -1 hides it.</summary>
    public float Progress { get => _progress; set { if (Mathf.IsEqualApprox(value, _progress)) return; _progress = value; QueueRedraw(); } }

    /// <summary>A hand, palm at c: open (four fingers and a thumb) or closed (a fist), with a dark outline.</summary>
    void DrawHand(Vector2 c, bool closed)
    {
        var shadow = new Color(0, 0, 0, 0.6f); var white = new Color(1, 1, 1, 0.95f);
        foreach (var (w, col) in new[] { (5f, shadow), (2.5f, white) })
        {
            var palm = new Rect2(c + new Vector2(-8, -2), new Vector2(16, 13));
            DrawRect(palm, col, false, w);
            for (int i = 0; i < 4; i++)
            {
                float x = -6 + i * 4;
                float top = closed ? -6 : -13 + (i is 1 or 2 ? -2 : 0);
                DrawLine(c + new Vector2(x, -2), c + new Vector2(x, top), col, w, true);
            }
            DrawLine(c + new Vector2(-8, 5), c + new Vector2(closed ? -11 : -14, closed ? 1 : -1), col, w, true);   // thumb
        }
        if (closed) DrawRect(new Rect2(c + new Vector2(-7, -5), new Vector2(14, 15)), new Color(1, 1, 1, 0.35f));
    }
    public void SetBlocked(bool blocked, string text = "Dirt only fits inside the red border")
    {
        if (blocked == _blocked && text == _blockedText) return;
        _blocked = blocked;
        _blockedText = text;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2;
        var shadow = new Color(0, 0, 0, 0.55f);
        if (_blocked)
        {
            var red = UiTheme.Error;
            foreach (var (w, col) in new[] { (4f, shadow), (2f, red) })
            {
                DrawLine(c + new Vector2(-8, -8), c + new Vector2(8, 8), col, w, true);
                DrawLine(c + new Vector2(-8, 8), c + new Vector2(8, -8), col, w, true);
            }
            var font = GetThemeDefaultFont();
            string text = _blockedText;
            var size = font.GetStringSize(text, HorizontalAlignment.Left, -1, 16);
            var pos = c + new Vector2(-size.X / 2, 30);
            DrawString(font, pos + new Vector2(1, 1), text, HorizontalAlignment.Left, -1, 16, shadow);
            DrawString(font, pos, text, HorizontalAlignment.Left, -1, 16, red);
        }
        else if (_grab > 0) DrawHand(c, _grab == 2);
        else
        {
            foreach (var (w, col) in new[] { (4f, shadow), (2f, new Color(1, 1, 1, 0.9f)) })
            {
                DrawLine(c + new Vector2(-9, 0), c + new Vector2(9, 0), col, w);
                DrawLine(c + new Vector2(0, -9), c + new Vector2(0, 9), col, w);
            }
        }
        if (_progress >= 0)
        {
            const float r = 20;
            DrawArc(c, r, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.45f), 6, true);                              // track
            if (_progress > 0) DrawArc(c, r, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * _progress, 48, UiTheme.Ok, 3.5f, true);   // filled part, clockwise from the top
        }
        if (!_blocked && _hint.Length > 0)
        {
            _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };   // bolder strokes over a lighter plate (PO)
            var f = _thin;
            // on a dark rounded plate (PO 2026-12-16: hard to read over bright ground and water)
            const int Fs = 15;
            var hs = f.GetStringSize(_hint, HorizontalAlignment.Left, -1, Fs);
            var hp = c + new Vector2(-hs.X / 2, 40);
            var plate = new Rect2(hp + new Vector2(-10, -f.GetAscent(Fs) - 5), new Vector2(hs.X + 20, f.GetHeight(Fs) + 10));
            DrawStyleBox(new StyleBoxFlat { BgColor = new Color(0.06f, 0.08f, 0.11f, 0.45f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 }, plate);
            DrawString(f, hp + new Vector2(1, 1), _hint, HorizontalAlignment.Left, -1, Fs, new Color(0, 0, 0, 0.6f));
            DrawString(f, hp, _hint, HorizontalAlignment.Left, -1, Fs, Colors.White);   // lighter than bold white (PO)
        }
    }
}
