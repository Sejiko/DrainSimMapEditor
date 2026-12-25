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
    bool _dirty, _busy, _closeAsking;
    readonly System.Collections.Generic.Dictionary<(int Rects, int Shapes, int Dirt), double> _poolFloors = new();
    /// <summary>The window lost focus (Alt+Tab): the camera stays still until a click into the view.</summary>
    bool _focusLost;
    bool _selfTest;   // one of many test windows: the focus means nothing
    Label _resume;
    ModeIcon _modeIcon;
    Label _modeLabel;
    ToolIcon _toolIcon;
    PanelContainer _topLeft;
    Button _publishButton;
    /// <summary>"Publish (map name)" (PO round 2), or "Publish map" when the name is long or not set.</summary>
    Label _menuWarning;   // under it: openings that are closed for water
    Label _menuTitle;   // the level's name in the Esc menu
    string PublishLabel => _project.IsTemporary || string.IsNullOrWhiteSpace(_project.Title) || _project.Title.Length > 24 ? "Publish map" : $"Publish {_project.Title}";
    Control _dirtSep, _dirtHead;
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
        _water.PoolFloorOf = rects =>
        {   // the same pool, pieces and dirt: the floor found before (PoolFloor samples up to 64 x 64 columns a rectangle)
            var h = new HashCode(); foreach (var r in rects) h.Add(r);
            var key = (h.ToHashCode(), 0, 0);   // measured once per pool, not again after every wall move or dirt edit (drawn as placed)
            if (_poolFloors.TryGetValue(key, out double f)) return f;
            if (_poolFloors.Count > 64) _poolFloors.Clear();
            return _poolFloors[key] = PoolFloor(rects, rects[0].Level, out _);
        };
        AddChild(_dirt);
        AddChild(_water);
        _camera = new FlyCamera
        {
            Name = "Camera",
            MinSpeed = Settings.FlySpeedMin, MaxSpeed = Math.Max(Settings.FlySpeedMin, Settings.FlySpeedMax),
            Sensitivity = 0.003f * Settings.MouseSensitivity,
            InvertY = Settings.InvertY,
            FlyAlongView = Settings.FlyAlongView, RampSeconds = Settings.FlyRampSeconds,
        };
        FlyCamera.ApplyGameFov(_camera, float.TryParse(App.Arg(_args, "--fov"), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float fovArg) ? fovArg : Settings.Fov);
        AddChild(_camera);
        bool selfTest = _selfTest = _args.Any(App.IsSelfTest);   // tests start from today's behaviour, whatever settings.json says
        if (int.TryParse(App.Arg(_args, "--grab-hand"), out int gh)) _grabPreview = gh;
        // round 2, finding 7 (like Blender, Fusion, Unreal): the gizmo starts where the object was clicked and travels with
        // it; the camera following it is an experiment (Settings > Experimental)
        GizmoFollows = true; GizmoViewFollows = Settings.CameraFollowsGizmo;
        if (_project.IsTemporary && int.TryParse(App.Arg(_args, "--level"), out int lvl)) _project.BaseWorld = Math.Clamp(lvl, 0, BaseWorlds.All.Length - 1);
        BuildHud();
        BuildEscMenu();
        BuildTools();
        BuildFinish();
        BuildMapSettings();
        UpdateModeBadge();
        _snap = Settings.SnapAtStart; _spikesToggled = Settings.DotsAtStart;
        ApplyLook();
        if (Settings.ExpertAtStart) { _expert = true; ApplyExpertView(); ShowStatus(""); }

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
        _water.Floor = Paks.PakFloor.Of(_objects.Objects);
        _water.Rebuild();
        _waterShapeKey = WaterShapeKey();   // drawn for these walls: the first placed lamp or pak model needs no redraw
        UpdateRequired();   // the chips were built before the water was loaded: the Water chip stayed red
        _dirt.Changed += () => { _dirty = true; UpdateDirtLabel(); UpdateSavedLabel(); _waterStale |= _water.ExactShown; };   // the exact water (Esc) is out of date; the box water is drawn as placed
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
        StartJobs(args, BuildJobs);   // command-line jobs: levels and pictures (SelfTests/EditorScreen.Jobs.cs)
        if (args.Contains("--finish")) { OpenFinish(); ShowFinishForm(); }
        if (App.Arg(args, "--tutorial-page") is string tp) { OpenFinish(); ShowTutorialPage(int.Parse(tp)); }
        // the tutorial: --onboarding-start (opened from the first-start question or Esc › Tutorial), --onboarding[-step N] (tests, pictures)
        if (args.Contains("--onboarding-start") && _project.Camera == null)   // close to the building place (it began 53 m up)
            _camera.Set(WorldCoords.FromUnreal(0, -1400, (float)GroundAt(0, -1400) + 500), WorldCoords.YawFromUnreal(90), Mathf.DegToRad(-14));
        if (args.Contains("--onboarding-start") || args.Contains("--onboarding") || App.Arg(args, "--onboarding-step") != null)
            Callable.From(() => StartOnboarding(int.TryParse(App.Arg(args, "--onboarding-step"), out int os) ? os : 0)).CallDeferred();
        if (args.Contains("--dirt-tool")) SetTool(Tool.Dirt);
        if (args.Contains("--paint-tool")) SetTool(Tool.Paint);
        if (args.Contains("--test-slot-check")) ExportTestSlot(quit: false);   // the needs check (a level without missing needs exports!)
        if (args.Contains("--photo")) StartPhoto();
        StartJobs(args, TestJobs);   // command-line jobs: self-tests and probes
        if (args.Contains("--wheel")) { _wheel.Open(); if (App.Arg(args, "--wheel-at") is string wa) { var xy = wa.Split(','); _wheel.Feed(new Vector2(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture))); } else _wheel.Feed(new Vector2(60, -60)); }
        if (args.Contains("--box-markers")) ToggleBoxMarkers();
        if (App.Arg(args, "--tool") is string tn && System.Enum.TryParse<Tool>(tn, true, out var tl)) SetTool(tl);   // pictures with a tool held
        if (args.Contains("--tab")) { OpenMenu(); if (App.Arg(args, "--tab-group") is string tg) _menu.ShowGroup(tg); }
        if (int.TryParse(App.Arg(args, "--select"), out int selIndex) && selIndex < _objects.Objects.Count)
        { _objects.SetSelection(new[] { _objects.Objects[selIndex] }); SetTool(args.Contains("--scale-tool") ? Tool.Scale : args.Contains("--move-tool") ? Tool.Move : Tool.Rotate); }
        if (args.Contains("--select-terrain")) SelectTerrainForShot(args.Contains("--scale-tool") ? Tool.Scale : args.Contains("--rotate-tool") ? Tool.Rotate : Tool.Move);   // pictures of a selected pool / dirt
        if (args.Contains("--object-settings")) Callable.From(OpenObjectSettings).CallDeferred();   // screenshots of the E dialog (with --select)
        if (!_project.IsTemporary) OpeningNotices(quiet: args.Length > 0);
        if (App.Arg(args, "--hold") is string holdId && Objects.Prefabs.Get(holdId) is Objects.Prefab hp) Hold(hp);
    }

    public override void _ExitTree()
    {
        _project.MarkClosed();
        if (_windows != null) { GetTree().NodeAdded -= WindowAdded; GetTree().NodeRemoved -= WindowRemoved; _windows = null; }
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
        _fall = Settings.ShowWeatherFall ? Weathers.Particles(preset) : null;
        if (GetNodeOrNull<WorldEnvironment>("Env")?.Environment is { } env) env.FogEnabled = Settings.ShowFog;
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

        // the sun's shadow over 200 m (the build area is 153.6 m): over 600 m the near shadows were coarse and faint
        var sun = new DirectionalLight3D
        {
            Name = "Sun", LightEnergy = 1.2f, ShadowEnabled = true, DirectionalShadowMaxDistance = 200,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits, ShadowBlur = 1.5f,
        };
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

        var title = Lbl(_project.Title, "HeaderSmall");
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.CustomMinimumSize = new Vector2(350, 0);
        _titleLabel = title;
        box.AddChild(title);
        _folderLabel = Lbl(FolderLine, "Muted");
        box.AddChild(_folderLabel);
        // PO round 2 (finding 1, B2): one status row, flying / walking and the tool side by side; the tool's description
        // is a hover hint (the cursor hint and F1 carry the rest)
        var row = HBox(8);
        _modeIcon = new ModeIcon { CustomMinimumSize = new Vector2(26, 26), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        row.AddChild(_modeIcon);
        _modeLabel = Lbl("");
        _modeLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(_modeLabel);
        row.AddChild(new VSeparator());
        _toolIcon = new ToolIcon { CustomMinimumSize = new Vector2(30, 30), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        row.AddChild(_toolIcon);
        _toolLabel = Lbl("", "HeaderSmall");
        _toolLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _toolLabel.MouseFilter = Control.MouseFilterEnum.Pass;
        row.AddChild(_toolLabel);
        box.AddChild(row);
        _toolHint = Lbl("", "Muted", wrap: true);   // kept for the text; shown only as the tool's hover hint
        _toolHint.Visible = false;
        box.AddChild(_toolHint);
        // dirt numbers: expert view only (F2)
        _dirtSep = new HSeparator();
        box.AddChild(_dirtSep);
        _dirtHead = Lbl("DIRT IN THIS LEVEL", "HeaderSmall");
        _dirtHead.AddThemeFontSizeOverride("font_size", 14);
        box.AddChild(_dirtHead);
        _dirtLabel = Lbl("", "Muted", wrap: true);
        box.AddChild(_dirtLabel);

        _saved = Lbl("", "Muted");
        box.AddChild(_saved);
        ApplyExpertView();
        _status = Lbl("", "Muted", wrap: true);
        _status.CustomMinimumSize = new Vector2(350, 0);
        _status.Visible = false;
        box.AddChild(_status);

        // Finish level and Play in DrainSim live in the Esc menu only (one place each, no duplicates)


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
        text = Keys.Say(text);
        _status.AddThemeColorOverride("font_color", UiTheme.Muted);   // an error's red is for that message only
        _status.Text = text;
        _status.Visible = text.Length > 0;
        _statusSince = Time.GetTicksMsec();
    }
    ulong _statusSince;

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
            ? Keys.Say("None yet. Hold Q and pick Dirt to add some.")
            : $"{Count(areas, "area", "areas")} (swept boxes)   ·   {Count(strokes, "brush stroke", "brush strokes")}   ·   {Count(blobs, "blob", "blobs")}"
              + (areas > 0 && _objects?.Objects.Any(o => o.PrefabId == "player_start") != true ? "\nNo player start: the player starts on the first area." : "");
    }

    void UpdateSavedLabel()
    {
        if (_saved == null) return;
        if (_project.IsTemporary) { _saved.Text = "Not saved (temporary level)"; return; }
        string when = _lastSave.HasValue ? $"Saved {LevelProject.Ago(_lastSave.Value)}" : $"Saved {LevelProject.Ago(_project.Modified)}";
        _saved.Text = !_dirty ? when : _lastAutosave.HasValue ? $"Unsaved changes (autosaved {LevelProject.Ago(_lastAutosave.Value)})" : "Unsaved changes";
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
        var t = _menuTitle = Lbl(_project.Title, "HeaderMedium");
        t.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(t);
        _menuWarning = Lbl("", wrap: true); _menuWarning.AddThemeColorOverride("font_color", UiTheme.Warning); _menuWarning.Visible = false;
        box.AddChild(_menuWarning);
        box.AddChild(Gap(6));
        // round 2, finding 5: playing is the main thing; the names say what each does
        box.AddChild(Btn("Resume", () => ToggleEscMenu(false)));
        var play = _playButton = Btn(Keys.Say(PlayLabel), () => { ToggleEscMenu(false); TestInGame(); }, "AccentButton");
        play.TooltipText = "Plays your level with the truck and all tools, in your copy of the test slot map.";
        box.AddChild(play);
        var save = Btn("Save", () => _ = SaveProject());
        save.Disabled = _project.IsTemporary;
        box.AddChild(save);
        var vers = Btn("Earlier versions ...", OpenVersions);
        vers.Disabled = _project.IsTemporary;
        vers.TooltipText = "Load an autosave or an earlier save of this level";
        box.AddChild(vers);
        var quick = Btn("Preview in DrainSim's level editor", () => { ToggleEscMenu(false); ExportPreview(); });
        quick.TooltipText = $"Copies the level as \"{PreviewScene}\" so you can look at it in DrainSim's own level editor, without the checks. The scene you publish stays as it is. No truck when played there.";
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

    void UpdateModeBadge()
    {
        if (_modeIcon == null) return;
        bool walk = _camera.Walking;
        _modeIcon.Walking = walk;
        _modeIcon.QueueRedraw();
        _modeLabel.Text = Keys.Say(walk ? "Walking   ·   F flies" : "Flying   ·   F walks");
    }

    void ToggleEscMenu(bool show)
    {
        _escMenu.Visible = show;
        _camera.InputEnabled = !show;
        if (show) { _camera.StopLooking(); if (_dragStart.HasValue || _waterStart.HasValue) CancelDrag(); _dirt.ShowPreview(null); _water.ShowExact(); ShowMenuWarning(ClosedOpeningsText()); }   // PO: the exact water on Esc (and on export)
    }

    async Task ExitToMenu()
    {
        if (!_project.IsTemporary && !await SaveProject()) { SaveFailed(_saveError, () => _app.CloseEditor()); return; }   // it left without a word and the work was lost
        _app.CloseEditor();
    }

    // ---------------------------------------------------------------- input
    public override void _UnhandledInput(InputEvent e) => TakeInput(Keys.In(e, TypingInField()), e as InputEventKey);

    /// <summary>An event with the default keys (Keys.In); `pressed`: the key as it is, for the photo view's own.</summary>
    void TakeInput(InputEvent e, InputEventKey pressed)
    {
        if (pressed is { Pressed: true, Echo: false } && !PageOpen && HandleFinishKeys(pressed)) { GetViewport().SetInputAsHandled(); return; }
        if (_focusLost)
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) _focusLost = false;
            if (e is InputEventMouseButton or InputEventMouseMotion) { GetViewport().SetInputAsHandled(); return; }
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (PageOpen) return;
            if (pressed == null && HandleFinishKeys(k)) { GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape && SettingsPageOpen) { _settingsPage.Leave(); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape && MapSettingsOpen) { CloseMapSettings(); ToggleEscMenu(true); GetViewport().SetInputAsHandled(); return; }   // one step back, like Settings and Earlier versions
            if (k.Keycode == Key.Escape) { ToggleEscMenu(!_escMenu.Visible); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.S && k.CtrlPressed && !_project.IsTemporary) { _ = SaveProject(); GetViewport().SetInputAsHandled(); return; }
            // undo/redo by key label (Ctrl+Z is the key printed "Z" on any layout)
            if (k.CtrlPressed && !_escMenu.Visible && !FinishOpen && (k.Keycode == Key.Z || k.Keycode == Key.Y))
            {
                bool redo = k.Keycode == Key.Y || k.ShiftPressed;
                _dragStart = null; _dirt.ShowPreview(null);
                if (!redo && SelectionBack()) { }
                else if (!UndoRedo(redo)) ShowStatus(redo ? "Nothing to redo." : "Nothing to undo.");
                else ShowStatus("");
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        if (_escMenu.Visible || FinishOpen || MapSettingsOpen || PageOpen) return;
        if (HandleToolInput(e)) { GetViewport().SetInputAsHandled(); return; }
        if (!DirtMode) return;
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            var v = GroundVoxel(PointerPosition(mb.Position));
            if (mb.Pressed)
            {
                if (v is Vector2I start && DirtAreas.Inside(start))
                {
                    if (GaugePiece != null) { _objects.SetSelection(Array.Empty<Objects.PlacedObject>()); UpdateProps(); }
                    _dirtCornerZ = double.NaN; _dirtWheelRaise = _dirtSetRaise; _dragStart = start;   // a height set before the sweep holds
                    _dirtFar = Aim(PointerPosition(mb.Position), AimKind.Solid) is AimHit fh && fh.Position.DistanceTo(_camera.GlobalPosition) > Settings.DirtReachM ? fh.Position : null;
                    _dragStartCorner = _snap && GroundPoint(PointerPosition(mb.Position)) is Vector3 gp ? CornerOf(gp) : null;   // snap: on the nearest spike
                    _dirt.ShowPreview(_sweptDirt = MakeDirt(start, start));
                }
                else ShowStatus("Dirt only fits inside the red border (the 153.6 m build area).");
            }
            else if (_dragStart.HasValue)
            {
                var swept = SweptDirt(PointerPosition(mb.Position));
                _dirt.ShowPreview(null);
                _dirt.Add(swept);   // the far corner may lie outside: it stops at the frame
                _dragStart = null;
                SelectDirt(swept);   // its gauge shows at once (playtest 1)
                ShowStatus("");
            }
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion mm && _dragStart.HasValue)
            _dirt.ShowPreview(_sweptDirt = SweptDirt(PointerPosition(mm.Position)));
    }

    /// <summary>Where the user aims: the crosshair while the mouse is captured, else the mouse.</summary>
    Vector2 PointerPosition(Vector2 mouse) => _aimOverride ??
        (Input.MouseMode == Input.MouseModeEnum.Captured ? GetViewport().GetVisibleRect().Size / 2 : mouse);

    /// <summary>Mouse captured for looking, unless a menu or a dialog needs the cursor.</summary>
    void UpdateMouseMode()
    {
        if (_resume != null) _resume.Visible = _focusLost && !_escMenu.Visible && !FinishOpen;
        if (!DisplayServer.WindowIsFocused()) return;
        bool free = _focusLost || MapSettingsOpen || _escMenu.Visible || _finish.Visible || _menu.Visible || PageOpen || DialogOpen();
        // a number field dragged up or down catches the mouse itself while the button is held (it got the mouse back each frame and stopped at the screen edge)
        if (free && Input.MouseMode == Input.MouseModeEnum.Captured && LeftHeld() && _propsDialog?.Visible == true) return;
        var want = free ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        if (Input.MouseMode != want) Input.MouseMode = want;
    }

    /// <summary>The crosshair's hand: 2 while dragging a gizmo handle, 1 over one (a press would grab it), else 0. The Move /
    /// Scale middle belongs to the object (StartGizmoDrag), so no hand there.</summary>
    int GrabState(Vector2 at)
    {
        if (GizmoDragging) return 2;
        bool onHandle = (GizmoTool || GaugePiece != null) && _hotHandle >= 0 && GizmoPrimary != null
                        && (GaugePiece != null || _tool == Tool.Rotate || Behind(GizmoCentre()) || Screen(GizmoCentre()).DistanceTo(at) >= 24);
        return onHandle ? 1 : 0;
    }
    int? _grabPreview;

    /// <summary>Move tool: how far the hold on an object is towards starting the free grab (0..1), -1 when no hold runs.</summary>
    float HoldProgress() => _pendingGrabMs != 0 && !_moving && _tool is Tool.Move or Tool.Duplicate && _pendingGrabMs != 0
        ? Mathf.Clamp((Time.GetTicksMsec() - _pendingGrabMs) / (float)(_tool == Tool.Move ? GrabDelayMs : CopyDelayMs), 0, 1) : -1;   // --grab-hand N: pictures of the hand

    /// <summary>A dialog (any Window under the UI) is showing. The windows are tracked as they enter and leave the tree;
    /// the whole UI tree was searched every frame.</summary>
    bool DialogOpen()
    {
        if (_windows == null)
        {
            _windows = new(_ui.FindChildren("*", "Window", true, false).OfType<Window>());
            GetTree().NodeAdded += WindowAdded;
            GetTree().NodeRemoved += WindowRemoved;
        }
        foreach (var w in _windows) if (IsInstanceValid(w) && w.Visible) return true;
        return false;
    }
    System.Collections.Generic.HashSet<Window> _windows;
    void WindowAdded(Node n) { if (n is Window w && _ui.IsAncestorOf(w)) _windows.Add(w); }
    void WindowRemoved(Node n) { if (n is Window w) _windows.Remove(w); }

    /// <summary>Crosshair: a plus, or a red X where dirt cannot go while the dirt tool is on.</summary>
    void UpdateCrosshair()
    {
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        // (a test window without the focus never catches the mouse: there the crosshair shows whenever it would be caught)
        _crosshair.Visible = (captured || _selfTest && !DisplayServer.WindowIsFocused() && !(_escMenu.Visible || _finish.Visible || _menu.Visible || PageOpen || MapSettingsOpen || DialogOpen())) && _hud.Visible;
        if (!captured) return;
        var center = GetViewport().GetVisibleRect().Size / 2;
        var v = GroundVoxel(center);
        // (no X for water: sweeping works anywhere; the ring marker turns red where a click would run out)
        bool blocked = (DirtMode || _tool is Tool.DirtSphere or Tool.DirtBlob) && _dragStart == null && !(v is Vector2I c && DirtAreas.Inside(c));
        _crosshair.SetBlocked(blocked, _tool == Tool.Water ? "" : "Dirt only fits inside the red border");
        // a hand over a gizmo handle (open: it can be grabbed, closed: while dragging); the Move / Scale middle belongs to the object
        _crosshair.SetGrab(_grabPreview ?? GrabState(center));
        _crosshair.Progress = _grabPreview != null && _args.Contains("--hold-ring") ? 0.6f : HoldProgress();
        if (_dragStart.HasValue) _dirt.ShowPreview(_sweptDirt = SweptDirt(center));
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
        if (what == NotificationApplicationFocusOut && _camera != null && !_selfTest)   // (tests: each new test window takes the focus from the others)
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
                SaveFailed(err.Message, () => GetTree().Quit());
                return;
            }
            GetTree().Quit();
        }
    }

    /// <summary>The level could not be saved on the way out: stay, or leave without the changes. One dialog, however often the
    /// window's close button is clicked.</summary>
    void SaveFailed(string why, Action leave)
    {
        if (_closeAsking) return;
        _closeAsking = true;
        var d = new ConfirmationDialog { Title = "Saving failed", DialogText = $"The level could not be saved:\n{why}\n\nLeave anyway and lose the changes since the last save?",
                                         OkButtonText = "Leave without saving", CancelButtonText = "Stay here", DialogAutowrap = true, MinSize = new Vector2I(520, 0), Theme = UiTheme.Shared };
        d.Confirmed += () => { d.QueueFree(); leave(); };
        d.Canceled += () => { _closeAsking = false; d.QueueFree(); };
        _ui.AddChild(d);
        d.PopupCentered();
    }

    // ---------------------------------------------------------------- earlier versions
    VersionsPanel _versions; bool _versionLoaded; static string _paksAskedFor;
    void OpenVersions() => _ui.AddChild(_versions = new VersionsPanel(_project.Folder, _project.Title, LoadVersion));
    /// <summary>A page of its own lies over the level (paks, earlier versions): keys and clicks belong to it.</summary>
    bool PageOpen => IsInstanceValid(_paksPanel) || IsInstanceValid(_versions);

    /// <summary>Go on from an autosave or an earlier save. What is not saved yet is autosaved first, so it can be loaded back.</summary>
    void LoadVersion(LevelProject.Version v)
    {
        try
        {
            var version = LevelProject.Load(_project.Folder, v.Current ? null : v.Path);   // read first: the autosave below pushes the oldest one out
            if (_dirty) { CopyToProject(); _project.Autosave(Settings.BackupsToKeep); }
            _app.ReopenEditor(version, v);
        }
        catch (Exception e) { Info(_ui, "Load a version", $"It could not be loaded:\n{e.Message}"); }
    }

    /// <summary>Set by the app after LoadVersion: this is not the saved level.</summary>
    public void ShowsVersion(LevelProject.Version v)
    {
        _versionLoaded = true;
        if (v.Current) { ShowStatus("Loaded the level as you last saved it."); return; }
        _dirty = true; UpdateSavedLabel();
        ShowStatus($"Loaded the {(v.Auto ? "autosave" : "save")} from {LevelProject.Ago(v.When)}. Save keeps it as your level; Esc > Earlier versions has the others.");
    }

    /// <summary>What the player should know when a level opens: it is open in another window, the editor did not close properly
    /// and there is a newer autosave, or paks are missing. One after the other. `quiet`: command-line runs only mark it open.</summary>
    async void OpeningNotices(bool quiet)
    {
        if (_args.Contains("--background")) return;   // only takes pictures
        var (elsewhere, crashed) = _project.MarkOpen();
        if (quiet) return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_versionLoaded) _paksAskedFor = null;
        if (elsewhere && !_versionLoaded)
            await Ask("Open twice", $"\"{_project.Title}\" is already open in another editor window.\n\nIf you save in both, the last one wins. The other one's level stays under Esc > Earlier versions.", "OK", null);
        if (crashed && !_versionLoaded && _project.NewerAutosave() is { } auto
            && await Ask("Newer autosave", $"The editor did not close properly last time. There is an autosave from {LevelProject.Ago(auto.When)} that is newer than your saved level.\n\nLoad the autosave?", "Load the autosave", "Open the saved level"))
        { LoadVersion(auto); return; }
        if (!IsInsideTree()) return;
        var lost = MissingPaks();
        if (lost.Count == 0 || _paksAskedFor == _project.Folder) return;
        _paksAskedFor = _project.Folder;   // once per opening, not again for each earlier version looked at
        if (await Ask("Models are missing", "This level uses models from paks the editor does not have:\n\n" + string.Join("\n", lost.Select(l => $"•  {l.Plugin}   ({l.Count} {(l.Count == 1 ? "model" : "models")})"))
                         + "\n\nThey show as boxes and are left out when you export. Do you have the .pak file?", "Find the pak...", "Open without them"))
            OpenPaks();
    }

    static bool NoPak(Objects.PlacedObject o) => Paks.PakLibrary.IsPakId(o.PrefabId) && Paks.PakLibrary.Usable(o.PrefabId) == null;

    /// <summary>The paks this level's models come from that are not in the library (or whose file is gone), with how many models.</summary>
    System.Collections.Generic.List<(string Plugin, int Count)> MissingPaks() =>
        _objects.Objects.Where(NoPak)
            .GroupBy(o => Paks.PakLibrary.PluginOf(o.PrefabId)).Select(g => (g.Key, g.Count())).ToList();

    Task<bool> Ask(string title, string text, string ok, string cancel)
    {
        var done = new TaskCompletionSource<bool>(); bool yes = false;
        AcceptDialog d = cancel == null ? new AcceptDialog() : new ConfirmationDialog { CancelButtonText = cancel };
        d.Title = title; d.DialogText = text; d.OkButtonText = ok; d.DialogAutowrap = true; d.MinSize = new Vector2I(600, 0); d.Theme = UiTheme.Shared;
        d.TreeExited += () => done.TrySetResult(yes);   // the next question only once this one is gone
        d.Confirmed += () => { yes = true; d.QueueFree(); };
        d.Canceled += d.QueueFree;
        _ui.AddChild(d);
        d.PopupCentered();
        return done.Task;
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
    async Task<bool> SaveProject(bool autosave = false, bool keepStatus = false)
    {
        if (_project.IsTemporary) return true;
        if (_busy) { _saveError = "the editor is still busy with the last save or export"; return false; }
        if (autosave)
        {
            try { CopyToProject(); if (_project.Autosave(Settings.BackupsToKeep)) _lastAutosave = DateTime.Now; }
            catch (Exception err) { ShowStatus("Autosave failed: " + err.Message); GD.PrintErr(err.ToString()); }
            UpdateSavedLabel();
            return true;
        }
        _busy = true; bool ok = false;
        try
        {
            CopyToProject();
            _project.Save(Settings.BackupsToKeep);
            _dirty = false; ok = true;
            _lastSave = DateTime.Now; _lastAutosave = null;
            var thumb = await Capture(new Vector2I(640, 360));
            thumb.SaveJpg(_project.ThumbnailPath, 0.85f);
            if (_project.ReplacedOther) ShowStatus("Another window had saved this level meanwhile. Its version is under Esc > Earlier versions.");
            else if (!keepStatus) ShowStatus("");
        }
        catch (Exception err)
        {
            _saveError = err.Message;
            Fail("Saving failed: " + err.Message, false);
            GD.PrintErr(err.ToString());
        }
        finally { _busy = false; UpdateSavedLabel(); }
        return ok;
    }
    string _saveError = "";
    DateTime? _lastAutosave;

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
        box.AddChild(Lbl("Play your level in DrainSim with the truck", "HeaderSmall"));
        string[] steps =
        {
            $"1.  This puts your level into your own copy of the test slot map \"{GamePaths.TestSlotTitle}\". Nothing is uploaded; nobody else sees it.",
            "2.  Start DrainSim (normally, not the level editor). Already running? Leave the mission and start it again after this.",
            "3.  Play > Continue, walk to the mission board and press E.",
            $"4.  Click the workshop icon (top left of the map), open the Workshop tab and pick \"{GamePaths.TestSlotTitle}\".",
            "5.  Press Start Mission. The truck is there with all tools.",
            "Changed something? Play in DrainSim again, then restart the mission. If a Steam update brings the original level back, test again.",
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

/// <summary>Centre-screen crosshair; a red X with a hint where dirt cannot be placed.</summary>
public partial class Crosshair : Control
{
    /// <summary>Settings > Screen.</summary>
    public Color Tint = Colors.White; public float Big = 1;
    bool _blocked;
    string _hint = "";
    FontVariation _thin;
    /// <summary>Short line under the crosshair: what the current tool would do here.</summary>
    public string Hint { get => _hint; set { if (value != _hint) { _hint = value ?? ""; QueueRedraw(); } } }
    bool _warn;
    /// <summary>The hint says why a click does nothing here: a red plate right under the crosshair (playtest 2).</summary>
    public bool Warn { get => _warn; set { if (value != _warn) { _warn = value; QueueRedraw(); } } }

    (string Key, string What)[] _chips = System.Array.Empty<(string, string)>();
    /// <summary>B1: two or three key chips above the hotbar, the current tool's main keys ([LMB] place · [Wheel] turn ·
    /// [Q] tools). Empty hides them.</summary>
    public (string Key, string What)[] Chips
    {
        get => _chips;
        set { value ??= System.Array.Empty<(string, string)>(); if (value.SequenceEqual(_chips)) return; _chips = value; QueueRedraw(); }
    }

    /// <summary>The chip row's centre, in pixels above the bottom of the screen (just over the hotbar).</summary>
    public float ChipsAboveBottom = 152;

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
            float l = 9 * Big;
            foreach (var (w, col) in new[] { (4f, shadow), (2f, Tint with { A = 0.9f }) })
            {
                DrawLine(c + new Vector2(-l, 0), c + new Vector2(l, 0), col, w * Mathf.Max(1, Big * 0.8f));
                DrawLine(c + new Vector2(0, -l), c + new Vector2(0, l), col, w * Mathf.Max(1, Big * 0.8f));
            }
        }
        if (_progress >= 0)
        {
            const float r = 20;
            DrawArc(c, r, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.45f), 6, true);                              // track
            if (_progress > 0) DrawArc(c, r, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * _progress, 48, UiTheme.Ok, 3.5f, true);   // filled part, clockwise from the top
        }
        if (_chips.Length > 0) DrawChips(c); else ChipsRect = default;   // on a handle too (HandleChips says what it does)
        if (ChipsWhere != AppSettings.KeyHintsOff && HotbarRect.HasArea() && !StripShown) DrawHotbarHint(); else HotbarHintRect = default;
        if (!_blocked && _hint.Length > 0) DrawHint(c);
    }

    /// <summary>Where the chips were drawn last (global; empty when none): the name tags keep out of it.</summary>
    public Rect2 ChipsRect { get; private set; }

    public static readonly Color Amber = new(1f, 0.70f, 0.16f), Cyan = new(0.35f, 0.85f, 1f);
    static readonly Color PillBg = new(0.10f, 0.13f, 0.19f, 0.88f), PillText = new(0.86f, 0.90f, 0.95f);
    FontVariation _bold;

    static StyleBoxFlat Rounded(Color bg, float r) => new()
    {
        BgColor = bg, CornerRadiusTopLeft = (int)r, CornerRadiusTopRight = (int)r, CornerRadiusBottomLeft = (int)r, CornerRadiusBottomRight = (int)r,
        AntiAliasing = true,
    };

    /// <summary>The key chips (PO round 2, after a building game's cursor list, then less cluttered): one action per line
    /// right of the crosshair, the first line level with it, hanging on a thin amber bar. The pills share one width: the
    /// action in capitals on the left, the keys in one column on the right (a small cyan HOLD for held keys, SCROLL for
    /// the wheel, the key in amber, mouse buttons as a small mouse with the pressed button cyan).</summary>
    /// <summary>Where the key list goes: AppSettings.KeyHintsCorner or KeyHintsBeside.</summary>
    public int ChipsWhere { get => _where; set { if (_where != value) { _where = value; QueueRedraw(); } } }
    /// <summary>Global: where the info panel (top left) and the key column (top right) end, and the hotbar.</summary>
    public float TopLeftBelow { get => _tlBelow; set { if (_tlBelow != value) { _tlBelow = value; QueueRedraw(); } } }
    public float TopRightBelow { get => _trBelow; set { if (_trBelow != value) { _trBelow = value; QueueRedraw(); } } }
    public Rect2 HotbarRect { get => _hotbarRect; set { if (_hotbarRect != value) { _hotbarRect = value; QueueRedraw(); } } }
    /// <summary>The material / type strip is over the hotbar: no room for the hotbar's own hint.</summary>
    public bool StripShown { get => _strip; set { if (_strip != value) { _strip = value; QueueRedraw(); } } }
    bool _strip;
    int _where; float _tlBelow, _trBelow; Rect2 _hotbarRect;
    const float CornerMargin = 24;
    void DrawChips(Vector2 c)
    {
        _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };
        _bold ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.9f };
        const int Fs = 16, KeyFs = 16, TagFs = 13; const float Row = 28, Space = 3, BarX = 40, PadL = 12, PadR = 11, MouseW = 15, MouseH = 21;   // round 3, 44: 12 / 9 px were hard to read
        float total = _chips.Length * Row + (_chips.Length - 1) * Space;
        // the keys of a line as pieces, left to right: a small cyan HOLD for held keys; keys joined by " + "; a mouse key
        // as a small mouse (pressed button cyan) with SCROLL / CLICK in front for the wheel / middle button
        float PieceW((int Kind, string Text, int Button) p) => p.Kind switch
        {
            0 => _bold.GetStringSize(p.Text, HorizontalAlignment.Left, -1, TagFs).X,
            1 => _bold.GetStringSize(p.Text, HorizontalAlignment.Left, -1, KeyFs).X,
            2 => _thin.GetStringSize(p.Text, HorizontalAlignment.Left, -1, Fs).X,
            _ => MouseW,
        };
        var rows = _chips.Select(ch =>
        {
            var pieces = new System.Collections.Generic.List<(int Kind, string Text, int Button)>();   // 0 tag, 1 key, 2 plus, 3 mouse
            string keys = ch.Key;
            if (keys.StartsWith("Hold ")) { pieces.Add((0, "HOLD", 0)); keys = keys[5..]; }
            var parts = keys.Split(" + ");
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) pieces.Add((2, "+", 0));
                if (MouseKey(parts[i]) is { } mk)
                {
                    int button = mk.Button;
                    if (parts[i] == "Wheel") pieces.Add((0, "SCROLL", 0)); else if (parts[i] == "MMB") pieces.Add((0, "CLICK", 0));
                    pieces.Add((3, "", button));
                }
                else pieces.Add((1, parts[i], 0));
            }
            float keysW = pieces.Sum(PieceW) + (pieces.Count - 1) * 4;
            string label = ch.What.ToUpperInvariant();
            return (label, pieces, keysW, labelW: _thin.GetStringSize(label, HorizontalAlignment.Left, -1, Fs).X);
        }).ToArray();
        float w = PadL + rows.Max(r => r.labelW) + 14 + rows.Max(r => r.keysW) + PadR;
        // where (PO): a corner (bottom left by default; top left under the info panel, top right under the key column),
        // or beside the crosshair with the first line level with it. Bottom corners stay clear of the hotbar.
        var view = GetViewportRect().Size - GlobalPosition;   // the visible area's bottom right, in this control's space
        float left = -GlobalPosition.X + CornerMargin, right = view.X - CornerMargin - w - 4;
        float bottom = view.Y - CornerMargin - total;
        var (bar, top) = ChipsWhere switch
        {
            AppSettings.KeyHintsBeside => (c.X + BarX + 80, c.Y - Row / 2),   // room for the snap dot's word
            AppSettings.KeyHintsBottomRight => (right, bottom),
            AppSettings.KeyHintsTopLeft => (left, TopLeftBelow - GlobalPosition.Y + 12),
            AppSettings.KeyHintsTopRight => (right, TopRightBelow - GlobalPosition.Y + 12),
            _ => (left, bottom),
        };
        var hot = new Rect2(HotbarRect.Position - GlobalPosition, HotbarRect.Size);
        if (HotbarRect.HasArea() && new Rect2(bar - 3, top - 4, w + 9, total + 8).Intersects(hot)) top = hot.Position.Y - 10 - total;
        float y = top;
        var bg = Rounded(PillBg with { A = 0.72f }, Row / 2);
        foreach (var r in rows)
        {
            var pill = new Rect2(new Vector2(bar + 4, y), new Vector2(w, Row));
            DrawStyleBox(bg, pill);
            float mid = y + Row / 2;
            float Base(Font f, int fs) => mid - f.GetHeight(fs) / 2 + f.GetAscent(fs);
            DrawString(_thin, new Vector2(pill.Position.X + PadL, Base(_thin, Fs)), r.label, HorizontalAlignment.Left, -1, Fs, PillText);
            float x = pill.End.X - PadR - r.keysW;   // the keys' column: right-aligned
            foreach (var p in r.pieces)
            {
                switch (p.Kind)
                {
                    case 0: DrawString(_bold, new Vector2(x, Base(_bold, TagFs)), p.Text, HorizontalAlignment.Left, -1, TagFs, Cyan); break;
                    case 1: DrawString(_bold, new Vector2(x, Base(_bold, KeyFs)), p.Text, HorizontalAlignment.Left, -1, KeyFs, Amber); break;
                    case 2: DrawString(_thin, new Vector2(x, Base(_thin, Fs)), p.Text, HorizontalAlignment.Left, -1, Fs, PillText); break;
                    default: DrawMouse(new Rect2(x, mid - MouseH / 2, MouseW, MouseH), p.Button); break;
                }
                x += PieceW(p) + 4;
            }
            y += Row + Space;
        }
        DrawRect(new Rect2(bar - 1, top - 2, 3, total + 4), Amber with { A = 0.9f });   // the bar the list hangs on
        ChipsRect = new Rect2(GlobalPosition + new Vector2(bar - 3, top - 4), new Vector2(w + 9, total + 8));
    }

    /// <summary>Ctrl + scroll for the hotbar (PO: it was nowhere): one small pill on the hotbar's top right edge, in the
    /// key list's look; left out where the key list is.</summary>
    void DrawHotbarHint()
    {
        _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };
        _bold ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.9f };
        const int Fs = 14, KeyFs = 15, TagFs = 12; const float Row = 26, MouseW = 14, MouseH = 19;
        string label = "HOTBAR", hold = Keys.Name(Act.HotbarScroll);
        bool wheel = !Keys.Changed(Act.WheelUp) && !Keys.Changed(Act.WheelDown); string turn = wheel ? "SCROLL" : Keys.Say("Wheel");
        float lw = _thin.GetStringSize(label, HorizontalAlignment.Left, -1, Fs).X;
        float kw = _bold.GetStringSize(hold, HorizontalAlignment.Left, -1, KeyFs).X, pw = _thin.GetStringSize("+", HorizontalAlignment.Left, -1, Fs).X;
        float tw = _bold.GetStringSize(turn, HorizontalAlignment.Left, -1, TagFs).X;
        float w = 10 + lw + 12 + kw + 4 + pw + 4 + tw + 4 + MouseW + 9;
        var hb = new Rect2(HotbarRect.Position - GlobalPosition, HotbarRect.Size);
        var pill = new Rect2(hb.End.X - w - 4, hb.Position.Y - Row - 6, w, Row);
        if (ChipsRect.HasArea() && new Rect2(pill.Position + GlobalPosition, pill.Size).Intersects(ChipsRect)) { HotbarHintRect = default; return; }
        DrawStyleBox(Rounded(PillBg with { A = 0.72f }, Row / 2), pill);
        float mid = pill.Position.Y + Row / 2;
        float Base(Font f, int fs) => mid - f.GetHeight(fs) / 2 + f.GetAscent(fs);
        float x = pill.Position.X + 10;
        DrawString(_thin, new Vector2(x, Base(_thin, Fs)), label, HorizontalAlignment.Left, -1, Fs, PillText); x += lw + 12;
        DrawString(_bold, new Vector2(x, Base(_bold, KeyFs)), hold, HorizontalAlignment.Left, -1, KeyFs, Amber); x += kw + 4;
        DrawString(_thin, new Vector2(x, Base(_thin, Fs)), "+", HorizontalAlignment.Left, -1, Fs, PillText); x += pw + 4;
        DrawString(_bold, new Vector2(x, Base(_bold, TagFs)), turn, HorizontalAlignment.Left, -1, TagFs, Cyan); x += tw + 4;
        if (wheel) DrawMouse(new Rect2(x, mid - MouseH / 2, MouseW, MouseH), MouseKey("Wheel")!.Value.Button);
        HotbarHintRect = new Rect2(pill.Position + GlobalPosition, pill.Size);
    }
    public Rect2 HotbarHintRect;

    /// <summary>Where a plate drawn by `c` (its own coordinates) has to start so that all of it is on the screen.</summary>
    public static Vector2 OnScreen(Control c, Rect2 plate)
    {
        var view = c.GetViewportRect().Size; var at = c.GlobalPosition;
        return (plate.Position + at).Clamp(new Vector2(6, 6), (view - plate.Size - new Vector2(6, 6)).Max(new Vector2(6, 6))) - at;
    }

    /// <summary>Where the hint was drawn last (global).</summary>
    public Rect2 HintRect { get; private set; }
    /// <summary>Where the snap dot and its word are (in this control): the hint goes under them.</summary>
    public Rect2 KeepClear { get => _keepClear; set { if (!_keepClear.IsEqualApprox(value)) { _keepClear = value; QueueRedraw(); } } }
    Rect2 _keepClear;

    /// <summary>The live values (sizes, depths, what a snap does) in one small line: under the key list, else under the
    /// crosshair.</summary>
    void DrawHint(Vector2 c)
    {
        _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };
        int Fs = _warn ? 19 : 16;
        var hs = _thin.GetStringSize(_hint, HorizontalAlignment.Left, -1, Fs);
        var local = ChipsRect.HasArea() && ChipsWhere == AppSettings.KeyHintsBeside ? new Rect2(ChipsRect.Position - GlobalPosition, ChipsRect.Size) : default;
        if (_warn) local = default;
        var pos = local.HasArea() ? new Vector2(local.Position.X + 3, local.End.Y + 6) : c + new Vector2(-hs.X / 2 - 10, 26);
        var plate = new Rect2(pos, new Vector2(hs.X + 20, _thin.GetHeight(Fs) + 8));
        if (KeepClear.HasArea() && plate.Grow(4).Intersects(KeepClear)) plate.Position = new Vector2(plate.Position.X, KeepClear.End.Y + 4);   // under the snap dot's word
        plate.Position = pos = OnScreen(this, plate);
        HintRect = new Rect2(plate.Position + GlobalPosition, plate.Size);
        DrawStyleBox(Rounded(_warn ? new Color(0.72f, 0.12f, 0.1f, 0.94f) : PillBg with { A = 0.72f }, plate.Size.Y / 2), plate);
        DrawString(_thin, pos + new Vector2(10, 4 + _thin.GetAscent(Fs)), _hint, HorizontalAlignment.Left, -1, Fs, Colors.White);
        if (local.HasArea()) ChipsRect = ChipsRect.Merge(new Rect2(plate.Position + GlobalPosition, plate.Size));   // tags keep out of it too
    }

    /// <summary>A mouse key ("LMB", "Hold LMB", "RMB", "MMB", "Wheel", "LMB ring"): which button to light (0 left, 1 right,
    /// 2 middle / wheel) and the words beside the mouse; null for a keyboard key.</summary>
    static (int Button, string Words)? MouseKey(string key)
    {
        foreach (var (name, b) in new[] { ("LMB", 0), ("RMB", 1), ("MMB", 2), ("Wheel", 2) })
            if (key.Split(' ').Contains(name)) return (b, string.Join(" ", key.Split(' ').Where(w => w != name)).ToLowerInvariant());
        return null;
    }

    /// <summary>A small mouse in amber: rounded body, the button split, the given button filled (2: the wheel).</summary>
    void DrawMouse(Rect2 r, int button)
    {
        var body = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0), BorderColor = Amber, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
                                      CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, AntiAliasing = true };
        float mid = r.Position.X + r.Size.X / 2, split = r.Position.Y + r.Size.Y * 0.45f;
        if (button < 2)
        {
            var lit = new StyleBoxFlat { BgColor = Cyan, AntiAliasing = true };   // the pressed button, in cyan like HOLD
            if (button == 0) { lit.CornerRadiusTopLeft = 5; DrawStyleBox(lit, new Rect2(r.Position + new Vector2(1, 1), new Vector2(r.Size.X / 2 - 1, split - r.Position.Y - 1))); }
            else { lit.CornerRadiusTopRight = 5; DrawStyleBox(lit, new Rect2(new Vector2(mid, r.Position.Y + 1), new Vector2(r.Size.X / 2 - 1, split - r.Position.Y - 1))); }
        }
        DrawStyleBox(body, r);
        DrawLine(new Vector2(r.Position.X + 1, split), new Vector2(r.End.X - 1, split), Amber, 1.5f);
        if (button == 2) DrawLine(new Vector2(mid, r.Position.Y + 3), new Vector2(mid, split - 2), Cyan, 3.5f);   // the wheel
        else DrawLine(new Vector2(mid, r.Position.Y + 1), new Vector2(mid, split), Amber, 1.5f);
    }

}
