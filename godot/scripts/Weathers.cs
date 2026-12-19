using System;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// The game's weather presets (enum E_Weather, used by BP_WeatherProxy.WeatherPreset; order read from the enum asset).
/// The editor shows each as a sky look (colours, sun, fog, falling rain / snow / dust) that only resembles the game's.
/// Rain / Thunder / Wind are the proxy's extra values written on export: the thunderstorm values are from a workshop map,
/// the others are guesses (to check in game).
/// </summary>
public static class Weathers
{
    public enum Fall { None, Rain, Snow, Dust }

    public record Info(int Preset, string Name, Color Top, Color Horizon, float Sun, float Fog, Color FogColor, Fall Falls, float Amount,
        float Rain = 0, float Thunder = 0, float Wind = 0);

    static readonly Color Haze = new(0.70f, 0.80f, 0.90f), Grey = new(0.72f, 0.74f, 0.76f), Sand = new(0.80f, 0.68f, 0.50f), White = new(0.86f, 0.88f, 0.91f);

    public static readonly Info[] All =
    {
        new(0, "Clear skies", new(0.30f, 0.55f, 0.86f), new(0.72f, 0.82f, 0.90f), 1.2f, 0.0005f, Haze, Fall.None, 0),
        new(4, "Partly cloudy", new(0.36f, 0.56f, 0.80f), new(0.76f, 0.81f, 0.86f), 1.0f, 0.0006f, Haze, Fall.None, 0),
        new(1, "Cloudy", new(0.46f, 0.55f, 0.66f), new(0.76f, 0.79f, 0.82f), 0.7f, 0.0009f, Grey, Fall.None, 0),
        new(3, "Overcast", new(0.50f, 0.53f, 0.57f), new(0.68f, 0.70f, 0.72f), 0.4f, 0.0015f, Grey, Fall.None, 0),
        new(2, "Foggy", new(0.68f, 0.70f, 0.72f), new(0.80f, 0.81f, 0.82f), 0.45f, 0.012f, Grey, Fall.None, 0),
        new(6, "Light rain", new(0.45f, 0.49f, 0.54f), new(0.63f, 0.66f, 0.69f), 0.45f, 0.002f, Grey, Fall.Rain, 0.35f, Rain: 3, Wind: 1),
        new(5, "Rain", new(0.35f, 0.38f, 0.42f), new(0.55f, 0.58f, 0.60f), 0.3f, 0.003f, Grey, Fall.Rain, 0.7f, Rain: 6, Wind: 2),
        new(7, "Thunderstorm", new(0.18f, 0.20f, 0.25f), new(0.38f, 0.40f, 0.44f), 0.15f, 0.004f, new(0.45f, 0.47f, 0.50f), Fall.Rain, 1f, Rain: 10, Thunder: 10, Wind: 10),
        new(12, "Light snow", new(0.55f, 0.64f, 0.76f), new(0.80f, 0.84f, 0.88f), 0.6f, 0.002f, White, Fall.Snow, 0.35f),
        new(10, "Snow", new(0.62f, 0.66f, 0.72f), new(0.82f, 0.85f, 0.88f), 0.45f, 0.004f, White, Fall.Snow, 0.7f),
        new(11, "Blizzard", new(0.75f, 0.78f, 0.82f), new(0.88f, 0.90f, 0.92f), 0.25f, 0.015f, White, Fall.Snow, 1f, Wind: 8),
        new(8, "Dusty", new(0.62f, 0.60f, 0.52f), new(0.85f, 0.75f, 0.58f), 0.8f, 0.003f, Sand, Fall.Dust, 0.4f, Wind: 2),
        new(9, "Sand storm", new(0.62f, 0.48f, 0.32f), new(0.78f, 0.60f, 0.40f), 0.35f, 0.015f, Sand, Fall.Dust, 1f, Wind: 8),
    };

    public static Info Get(int preset) => Array.Find(All, w => w.Preset == preset) ?? All[0];

    /// <summary>Set sky, fog and sun of the WorldEnvironment "Env" and light "Sun" under `parent` (made by EditorScreen.AddSkyAndSun).</summary>
    public static void Apply(Node parent, int preset)
    {
        var w = Get(preset);
        if (parent.GetNodeOrNull<WorldEnvironment>("Env")?.Environment is Godot.Environment env)
        {
            if (env.Sky?.SkyMaterial is ProceduralSkyMaterial sky)
            {
                sky.SkyTopColor = w.Top;
                sky.SkyHorizonColor = w.Horizon;
                sky.GroundHorizonColor = w.Horizon.Lerp(w.Top, 0.3f);
                sky.GroundBottomColor = w.Top.Darkened(0.1f);
                sky.SunAngleMax = w.Sun > 0.9f ? 20 : 8;
                sky.SunCurve = w.Sun > 0.9f ? 0.15f : 0.4f;
            }
            env.FogLightColor = w.FogColor;
            env.FogDensity = w.Fog;
            env.FogSkyAffect = w.Fog > 0.005f ? 0.6f : 0.15f;
            env.AmbientLightSkyContribution = 0.8f;
            env.AmbientLightEnergy = 0.6f + 0.6f * (1 - Mathf.Clamp(w.Sun, 0, 1));   // grey days: flat light from the whole sky
        }
        if (parent.GetNodeOrNull<DirectionalLight3D>("Sun") is { } sun)
        {
            sun.LightEnergy = w.Sun;
            sun.ShadowOpacity = Mathf.Clamp(w.Sun + 0.3f, 0.6f, 1f);   // shadows stay readable on grey days (was down to 0.3)
        }
    }

    /// <summary>Falling rain, snow or dust in a box around `follow` (editor only; null when the weather is dry).</summary>
    public static GpuParticles3D Particles(int preset)
    {
        var w = Get(preset);
        if (w.Falls == Fall.None) return null;
        var (color, size, speed, len) = w.Falls switch
        {
            Fall.Rain => (new Color(0.75f, 0.82f, 0.92f, 0.35f), 0.008f, 14f, 0.4f),
            Fall.Snow => (new Color(1f, 1f, 1f, 0.9f), 0.035f, 1.6f, 0.035f),
            _ => (new Color(0.80f, 0.66f, 0.45f, 0.45f), 0.04f, 3f, 0.04f),
        };
        var pm = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(18, 8, 18),
            Direction = w.Falls == Fall.Dust ? new Vector3(1, -0.1f, 0.3f) : new Vector3(w.Wind * 0.03f, -1, 0),
            Spread = w.Falls == Fall.Snow ? 15 : 3,
            InitialVelocityMin = speed * 0.8f, InitialVelocityMax = speed * 1.2f,
            Gravity = Vector3.Zero,
        };
        if (w.Falls == Fall.Snow) { pm.TurbulenceEnabled = true; pm.TurbulenceNoiseStrength = 0.6f; }
        var mat = new StandardMaterial3D
        {
            AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            DistanceFadeMode = BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha, DistanceFadeMinDistance = 1.5f, DistanceFadeMaxDistance = 5f,   // nothing right in the face
        };
        Mesh quad = w.Falls == Fall.Snow
            ? new SphereMesh { Radius = size, Height = size * 2, RadialSegments = 6, Rings = 3, Material = mat }   // round flakes
            : new QuadMesh { Size = new Vector2(size, Math.Max(size, len)), Material = mat };
        if (w.Falls == Fall.Snow) mat.BillboardMode = BaseMaterial3D.BillboardModeEnum.Disabled;
        if (w.Falls == Fall.Rain) mat.BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY;   // streaks stay upright
        return new GpuParticles3D
        {
            Name = "WeatherFall",
            Amount = (int)(6000 * w.Amount) + 200,
            Lifetime = w.Falls == Fall.Rain ? 1.2f : 6f,
            Preprocess = 6,
            ProcessMaterial = pm,
            DrawPass1 = quad,
            VisibilityAabb = new Aabb(new Vector3(-30, -30, -30), new Vector3(60, 60, 60)),
            Layers = DirtAreas.EditorOnlyLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }
}
