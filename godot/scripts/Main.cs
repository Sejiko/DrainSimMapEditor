using System;
using System.Linq;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Base-world viewer: sky, sun, the selected landscape, a free camera and a base-world picker.
/// Command line (after "--"): --level N  --shot path.png  [--size WxH]
///   renders the preview view of level N, saves it and quits (used to compare with in-game screenshots).
/// </summary>
public partial class Main : Node3D
{
    // The in-game preview camera (see docs/handoff.md, "Game bridge and base-world previews"):
    // platform top 2314 uu at (-6600, -6600), eye about 160 uu above it, looking 45 deg towards the centre, about 7 deg down.
    static readonly Vector3 PreviewEyeUnreal = new(-6600, -6600, 2314 + 160);
    const float PreviewYawUnreal = 45f, PreviewPitchDeg = -7f;

    static readonly string[] LevelNames =
    {
        "0  Blank (no landscape)", "1  Flat grass", "2  Grass hills", "3  Grass hills with trees",
        "4  High hills", "5  Rough hills", "6  Basin", "7  Basin with trees",
    };

    Landscape _landscape;
    FlyCamera _camera;
    OptionButton _levelPicker;

    public override void _Ready()
    {
        BuildEnvironment();
        _landscape = new Landscape { Name = "Landscape" };
        AddChild(_landscape);
        _camera = new FlyCamera { Name = "Camera" };
        AddChild(_camera);
        BuildUi();

        var args = OS.GetCmdlineUserArgs();
        int level = IntArg(args, "--level") ?? 2;
        if (StrArg(args, "--zscale") is string zs) _landscape.ZScale = double.Parse(zs, System.Globalization.CultureInfo.InvariantCulture);
        SetLevel(level);
        PreviewView();

        string shot = StrArg(args, "--shot");
        if (shot != null) TakeShotAndQuit(shot, StrArg(args, "--size"));
    }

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

        var sun = new DirectionalLight3D
        {
            Name = "Sun",
            LightEnergy = 1.2f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 600,
        };
        AddChild(sun);
        sun.RotationDegrees = new Vector3(-50, -30, 0);
    }

    void BuildUi()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var panel = new PanelContainer { Position = new Vector2(12, 12) };
        layer.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        box.AddChild(new Label { Text = "Base world" });
        _levelPicker = new OptionButton();
        foreach (var n in LevelNames) _levelPicker.AddItem(n);
        _levelPicker.ItemSelected += i => SetLevel((int)i);
        box.AddChild(_levelPicker);
        var previewButton = new Button { Text = "Preview camera" };
        previewButton.Pressed += PreviewView;
        box.AddChild(previewButton);
        box.AddChild(new Label { Text = "Right mouse: look   WASD/QE: move   Shift: fast   Wheel: speed" });
    }

    void SetLevel(int level)
    {
        level = Math.Clamp(level, 0, LevelNames.Length - 1);
        _landscape.Load(level);
        _levelPicker.Select(level);
    }

    void PreviewView() =>
        _camera.Set(WorldCoords.FromUnreal(PreviewEyeUnreal.X, PreviewEyeUnreal.Y, PreviewEyeUnreal.Z),
                    WorldCoords.YawFromUnreal(PreviewYawUnreal), Mathf.DegToRad(PreviewPitchDeg));

    async void TakeShotAndQuit(string path, string size)
    {
        if (size != null)
        {
            var wh = size.Split('x').Select(int.Parse).ToArray();
            DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
        }
        foreach (var c in GetChildren().OfType<CanvasLayer>()) c.Visible = false;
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
