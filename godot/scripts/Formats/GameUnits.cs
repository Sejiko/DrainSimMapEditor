using System;

namespace DrainSimMapEditor.Formats;

/// <summary>
/// Calibrated constants of DrainSim's level editor world (see docs/handoff.md, "Coordinates").
/// All values in Unreal units (uu, 1 uu = 1 cm).
/// </summary>
public static class GameUnits
{
    /// <summary>Edge length of one voxel.</summary>
    public const double Voxel = 30.0;
    /// <summary>World z of voxel z = 0.</summary>
    public const double Z0 = -3195.0;
    /// <summary>Voxel z of the default dirt surface (the zero crossing of the default slab values).</summary>
    public const double DefaultSurface = 0.304;
    /// <summary>World z of the default dirt surface (about -3186).</summary>
    public static double DefaultSurfaceZ => Z0 + Voxel * DefaultSurface;
    /// <summary>The dirt is written this many voxels higher than the surface objects are placed on, so walls and other
    /// objects sink a little into it (a thin gap showed under walls in game).</summary>
    public const double DirtLift = 0.5;
    /// <summary>Superflat levels: no dirt layer, the game's base floor is the ground. Measured in game (floor probe:
    /// a plate with its bottom at -3200 lay flush on the floor, one at -3190 floated): about 14 uu below the default dirt.</summary>
    public const double BaseFloorZ = -3200.0;
    /// <summary>Voxel world: 32 x 32 x 32 chunks of 16 voxels, chunk centres -248 .. 248.</summary>
    public const int ChunkSize = 16, Chunks = 32, HalfVoxels = Chunks * ChunkSize / 2;   // 256 voxels each side
    public static double HalfWorld => HalfVoxels * Voxel;                                 // 7680 uu
    /// <summary>Where the player is stopped (uu from the middle): the inner faces of the invisible walls (BP_Blocking_Border, 14600 x
    /// 14600, corners rounded with 4 m) in the game's UltraDynamicLevel, the map every editor level is played in (read from the pak 2026-12-25).</summary>
    public const double WalkHalf = 7300, WalkCorner = 400;
    /// <summary>Highest dirt top (voxel z): the voxel world reaches voxel z 255 (chunk layers up to 248).</summary>
    public const double MaxTopVoxel = 250.0;
    public static double MaxTopZ => Z0 + MaxTopVoxel * Voxel;

    /// <summary>Water-sim capture images: 1024 x 1024 pixels, pixel = 511.5 + world / 15 (1024 x 15 uu = the 153.6 m voxel world; measured from the game's own capture of FeatureTests 2026-12-15: four wall bands fit 15.0 exactly, 15.36 missed each by 3-6 px).</summary>
    public const int CaptureSize = 1024;
    public const double CapturePixel = 15.0;
    public static double WorldToPixel(double w) => 511.5 + w / CapturePixel;
    public static double PixelToWorld(double p) => (p - 511.5) * CapturePixel;
    /// <summary>Capture value of a height (Height.exr stores this; Ground.exr stores 4491 - this).</summary>
    public static double Capture(double z) => z + 1741.0;
    public const double GroundBase = 4491.0;
    /// <summary>Highest ground (world z, uu) DrainSim's water sees. The game's own capture of shattered_wall (2026-12-16)
    /// kept every piece top up to 21.15 m and lost every one from 22.9 m up (walls at 35-45 m, a basin floor at 35.6 m: it
    /// saw the landscape below them), so water on a floor above this falls through. The true limit lies in 21.15..22.9 m.</summary>
    public const double WaterCeilingZ = 2115;

    /// <summary>Voxel value of default flat ground at voxel height z for a surface at voxel height `surface`
    /// (negative = solid, positive = air; zero crossing at surface + 0.304).</summary>
    public static int GroundValue(double z, double surface) =>
        (int)Math.Round(-2491 + 8191.43 * (z - surface), MidpointRounding.ToEven);

    public static double WorldZToVoxel(double z) => (z - Z0) / Voxel;
    public static double VoxelToWorldZ(double v) => Z0 + v * Voxel;
}
