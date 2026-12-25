using Godot;

namespace DrainSimMapEditor;

/// <summary>The 3D surroundings: sky, sun, weather and the view the pictures are taken from.</summary>
public partial class EditorScreen
{
    // The in-game preview camera (see docs/handoff.md, "Game bridge and base-world previews"):
    // platform top 2314 uu at (-6600, -6600), eye about 160 uu above it, looking 45 deg towards the centre, about 7 deg down.
    static readonly Vector3 PreviewEyeUnreal = new(-6600, -6600, 2314 + 160);
    const float PreviewYawUnreal = 45f, PreviewPitchDeg = -7f;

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
}
