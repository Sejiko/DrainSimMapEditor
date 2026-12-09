using System;
using System.Globalization;
using System.Linq;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Editor main scene: sky, sun, base world, dirt areas, free camera, and the side panel
/// (base world, dirt tool, DrainSim folder, export to the Barns test slot).
/// Command line (after "--"):
///   --level N              base world 0-7
///   --shot path.png        render the preview view, save it and quit   [--size WxH]
///   --cam x,y,z,yaw,pitch  camera in Unreal units / degrees (Unreal yaw: 0 = +X, 90 = +Y) for --shot
///   --dirt x0,y0,x1,y1[,raise]  add a dirt area in voxel coordinates, optional raise above ground in uu (repeatable)
///   --sphere x,y,z,r       add a dirt ball, voxel coordinates and radius (repeatable)
///   --game DIR             DrainSim install folder
///   --export-barns         export to the Barns slot and quit (after --dirt/--level)
///   --export-scene NAME    export into the level editor's SaveScenes folder as NAME and quit
/// </summary>
public partial class Main : Node3D
{
    // The in-game preview camera (see docs/handoff.md, "Game bridge and base-world previews"):
    // platform top 2314 uu at (-6600, -6600), eye about 160 uu above it, looking 45 deg towards the centre, about 7 deg down.
    static readonly Vector3 PreviewEyeUnreal = new(-6600, -6600, 2314 + 160);
    const float PreviewYawUnreal = 45f, PreviewPitchDeg = -7f;
    const string SettingsPath = "user://settings.json";

    static readonly string[] LevelNames =
    {
        "0  Blank (no landscape)", "1  Flat grass", "2  Grass hills", "3  Grass hills with trees",
        "4  High hills", "5  Rough hills", "6  Basin", "7  Basin with trees",
    };

    Landscape _landscape;
    DirtAreas _dirt;
    FlyCamera _camera;
    CanvasLayer _ui;
    OptionButton _levelPicker;
    CheckButton _dirtMode;
    Label _dirtLabel, _status;
    LineEdit _gameDir, _sceneName;
    FileDialog _browse;
    Vector2I? _dragStart;

    public override void _Ready()
    {
        BuildEnvironment();
        _landscape = new Landscape { Name = "Landscape" };
        AddChild(_landscape);
        _dirt = new DirtAreas { Name = "Dirt", Landscape = _landscape };
        AddChild(_dirt);
        _camera = new FlyCamera { Name = "Camera" };
        AddChild(_camera);
        BuildUi();
        LoadSettings();

        var args = OS.GetCmdlineUserArgs();
        if (StrArg(args, "--zscale") is string zs) _landscape.ZScale = double.Parse(zs, CultureInfo.InvariantCulture);
        if (StrArg(args, "--game") is string g) _gameDir.Text = g;
        SetLevel(IntArg(args, "--level") ?? 2);
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--dirt")
            {
                var v = args[i + 1].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                var area = DirtAreas.MakeArea(new Vector2I((int)v[0], (int)v[1]), new Vector2I((int)v[2], (int)v[3]));
                if (v.Length > 4) area = area with { Raise = v[4] };
                _dirt.Add(area);
            }
            else if (args[i] == "--sphere")
            {
                var v = args[i + 1].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                _dirt.AddSphere(new DirtAreas.Sphere(v[0], v[1], v[2], v[3]));
            }
        UpdateDirtLabel();
        PreviewView();
        if (StrArg(args, "--cam") is string cam)
        {
            var c = cam.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            _camera.Set(WorldCoords.FromUnreal(c[0], c[1], c[2]), WorldCoords.YawFromUnreal(c[3]), Mathf.DegToRad(c[4]));
        }

        if (StrArg(args, "--shot") is string shot) TakeShotAndQuit(shot, StrArg(args, "--size"));
        else if (args.Contains("--export-barns")) ExportBarns(quit: true);
        else if (StrArg(args, "--export-scene") is string sceneName) ExportScene(sceneName, quit: true);
    }

    // ---------------------------------------------------------------- scene
    void BuildEnvironment()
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
        AddChild(new WorldEnvironment { Environment = env });

        var sun = new DirectionalLight3D { Name = "Sun", LightEnergy = 1.2f, ShadowEnabled = true, DirectionalShadowMaxDistance = 600 };
        AddChild(sun);
        sun.RotationDegrees = new Vector3(-50, -30, 0);
    }

    // ---------------------------------------------------------------- UI
    void BuildUi()
    {
        _ui = new CanvasLayer();
        AddChild(_ui);
        var panel = new PanelContainer { Position = new Vector2(12, 12), CustomMinimumSize = new Vector2(330, 0) };
        _ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);

        box.AddChild(Header("Base world"));
        _levelPicker = new OptionButton();
        foreach (var n in LevelNames) _levelPicker.AddItem(n);
        _levelPicker.ItemSelected += i => SetLevel((int)i);
        box.AddChild(_levelPicker);
        box.AddChild(MakeButton("Preview camera", PreviewView));

        box.AddChild(new HSeparator());
        box.AddChild(Header("Diggable dirt"));
        _dirtMode = new CheckButton { Text = "Place dirt (left-drag on the ground)" };
        box.AddChild(_dirtMode);
        var row = new HBoxContainer();
        row.AddChild(MakeButton("Undo last", () => { _dirt.UndoLast(); UpdateDirtLabel(); }));
        row.AddChild(MakeButton("Clear all", () => { _dirt.Clear(); UpdateDirtLabel(); }));
        box.AddChild(row);
        _dirtLabel = new Label();
        box.AddChild(_dirtLabel);

        box.AddChild(new HSeparator());
        box.AddChild(Header("DrainSim folder"));
        var dirRow = new HBoxContainer();
        _gameDir = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, PlaceholderText = ".../steamapps/common/DrainSim" };
        _gameDir.TextChanged += _ => SaveSettings();
        dirRow.AddChild(_gameDir);
        _browse = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, Title = "DrainSim folder", Size = new Vector2I(900, 600) };
        _browse.DirSelected += d => { _gameDir.Text = d; SaveSettings(); };
        _ui.AddChild(_browse);
        dirRow.AddChild(MakeButton("Browse", () => _browse.PopupCentered()));
        box.AddChild(dirRow);

        var nameRow = new HBoxContainer();
        _sceneName = new LineEdit { Text = "editor_map", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, PlaceholderText = "scene name" };
        nameRow.AddChild(_sceneName);
        nameRow.AddChild(MakeButton("Export to level editor", () => ExportScene(_sceneName.Text.Trim(), quit: false)));
        box.AddChild(nameRow);
        box.AddChild(MakeButton("Export to Barns test map", () => ExportBarns(quit: false)));
        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(320, 0) };
        box.AddChild(_status);

        box.AddChild(new HSeparator());
        box.AddChild(new Label { Text = "Right mouse: look   WASD/QE: move\nShift: fast   Wheel: speed" });
    }

    static Label Header(string t) => new() { Text = t, ThemeTypeVariation = "HeaderSmall" };

    static Button MakeButton(string text, Action onPressed)
    {
        var b = new Button { Text = text };
        b.Pressed += onPressed;
        return b;
    }

    void UpdateDirtLabel() => _dirtLabel.Text = _dirt.Areas.Count == 0
        ? "No dirt areas. Dirt fits inside the default dirt square (153.6 m)."
        : $"{_dirt.Areas.Count} dirt area(s); the player starts on the first one.";

    void SetLevel(int level)
    {
        level = Math.Clamp(level, 0, LevelNames.Length - 1);
        _landscape.Load(level);
        _levelPicker.Select(level);
        _dirt.Rebuild();
    }

    void PreviewView() =>
        _camera.Set(WorldCoords.FromUnreal(PreviewEyeUnreal.X, PreviewEyeUnreal.Y, PreviewEyeUnreal.Z),
                    WorldCoords.YawFromUnreal(PreviewYawUnreal), Mathf.DegToRad(PreviewPitchDeg));

    // ---------------------------------------------------------------- dirt tool
    public override void _UnhandledInput(InputEvent e)
    {
        if (!_dirtMode.ButtonPressed) return;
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
                UpdateDirtLabel();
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

    // ---------------------------------------------------------------- export
    /// <summary>Write the map into the level editor's SaveScenes folder (open it in DrainSim's editor).</summary>
    void ExportScene(string name, bool quit)
    {
        var paths = new GamePaths(_gameDir.Text.Trim());
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            _status.Text = "Choose a scene name without special characters.";
            if (quit) GetTree().Quit(1);
            return;
        }
        Export(paths, paths.SaveScenesDir, name, "In DrainSim: level editor > load \"" + name + "\".", quit);
    }

    void ExportBarns(bool quit)
    {
        var paths = new GamePaths(_gameDir.Text.Trim());
        if (paths.IsValid && !System.IO.Directory.Exists(paths.BarnsDir))
        {
            _status.Text = $"Barns is not subscribed: {paths.BarnsDir} is missing.";
            if (quit) { GD.PrintErr(_status.Text); GetTree().Quit(1); }
            return;
        }
        Export(paths, paths.BarnsDir, GamePaths.BarnsName, "In DrainSim: mission board > Workshop > Barns.", quit);
    }

    async void Export(GamePaths paths, string dir, string name, string hint, bool quit)
    {
        if (!paths.IsValid)
        {
            _status.Text = "Choose the DrainSim folder first (the one with DrainSim.exe).";
            if (quit) { GD.PrintErr(_status.Text); GetTree().Quit(1); }
            return;
        }
        _status.Text = "Exporting...";
        _ui.Visible = false;
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var thumb = GetViewport().GetTexture().GetImage();
        _ui.Visible = true;
        try
        {
            var ex = new SceneExporter { Level = _landscape.Level, Dirt = _dirt, Thumbnail = thumb };
            string msg = ex.Export(dir, name);
            _status.Text = $"Exported {msg}.\n{hint}";
            GD.Print(_status.Text);
        }
        catch (Exception err)
        {
            _status.Text = "Export failed: " + err.Message;
            GD.PrintErr(err.ToString());
        }
        if (quit) GetTree().Quit();
    }

    // ---------------------------------------------------------------- settings
    void LoadSettings()
    {
        string dir = null;
        if (FileAccess.FileExists(SettingsPath))
        {
            var d = Json.ParseString(FileAccess.GetFileAsString(SettingsPath)).AsGodotDictionary();
            if (d.ContainsKey("game_dir")) dir = d["game_dir"].AsString();
        }
        _gameDir.Text = string.IsNullOrEmpty(dir) ? GamePaths.Detect() ?? "" : dir;
    }

    void SaveSettings()
    {
        using var f = FileAccess.Open(SettingsPath, FileAccess.ModeFlags.Write);
        f?.StoreString(Json.Stringify(new Godot.Collections.Dictionary { ["game_dir"] = _gameDir.Text }));
    }

    // ---------------------------------------------------------------- command line helpers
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

    static string StrArg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static int? IntArg(string[] args, string name) => int.TryParse(StrArg(args, name), out int v) ? v : null;
}
