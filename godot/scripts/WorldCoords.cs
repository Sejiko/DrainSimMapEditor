using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Conversion between DrainSim/Unreal world units and Godot space.
/// Unreal: centimetres, Z up, left-handed (X forward, Y right). Godot: metres, Y up, right-handed.
/// Mapping (x, y, z)_ue -> (x, z, y)_godot / 100. Swapping two axes flips handedness, so the scene is not mirrored:
/// looking along +X, Unreal's +Y (right) becomes Godot's +Z, which is also on the right.
/// </summary>
public static class WorldCoords
{
    public const float UnitsPerMetre = 100f;

    public static Vector3 FromUnreal(double x, double y, double z) =>
        new((float)(x / UnitsPerMetre), (float)(z / UnitsPerMetre), (float)(y / UnitsPerMetre));

    /// <summary>Godot yaw (rotation around +Y, radians) that looks along an Unreal yaw in degrees.</summary>
    public static float YawFromUnreal(float unrealYawDeg)
    {
        float r = Mathf.DegToRad(unrealYawDeg);
        var dir = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));   // Unreal (cos, sin) on X/Y -> Godot X/Z
        return Mathf.Atan2(-dir.X, -dir.Z);                     // Godot cameras look along -Z
    }
}
