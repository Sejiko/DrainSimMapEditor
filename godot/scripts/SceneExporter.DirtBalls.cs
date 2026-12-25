using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Dirt balls that come with a piece: storm drains, climb rungs and ladders.</summary>
public partial class SceneExporter
{
	/// <summary>Mud drains: the mud actor this far over the drain's bottom (cm). 30 and 50 floated in game (PO's screenshots,
	/// 2026-12-16; the earlier "too low" was the grate sunk in the ground); Eldwick has its mud at the ground (0 to -24).
	/// The check row (-10 / 0 / 10 cm) settled it: 10 cm looks right in game. A setting per drain (MudLift,
	/// not written to the game).</summary>
	public const double MudDrainLift = 10;
	/// <summary>Grate covers and frames lie this far over the ground (cm): resting on it, their bars flickered against the
	/// ground; at 2 cm the metal still looked sunk in the dirt, so 1 cm more.</summary>
	public const float CoverClearance = 3;
	public static double MudLiftOf(PlacedObject o) =>
		o.Settings != null && o.Settings.TryGetValue("MudLift", out var v) ? v : MudDrainLift;

	/// <summary>Storm drain (dirt in it): the dirt ball over the dig drain (voxels), half sunk at its bottom.</summary>
	public static DirtAreas.Sphere StormDirt(PlacedObject o)
	{
		double bottom = o.Position.Z - o.HalfHeightUu();
		double r = Math.Min(o.Size.X, o.Size.Y) / 2 / GameUnits.Voxel + 0.5;
		return new DirtAreas.Sphere(o.Position.X / GameUnits.Voxel, o.Position.Y / GameUnits.Voxel, GameUnits.WorldZToVoxel(bottom), r);
	}

	/// <summary>
	/// The rungs of a Climb rungs helper as dirt balls (voxel units), like the Ladder's (only dirt
	/// can be climbed; balls of 30 cm radius sticking out 65 cm, 1.1 m apart left/right, first top 1.3 m, then every 1.8 m). Tops at ObjectLayer.RungHeights above the helper's bottom; the
	/// outer side of each ball at the helper's front (its depth = how far the balls stick out).
	/// </summary>
	public static System.Collections.Generic.IEnumerable<DirtAreas.Sphere> RungSpheres(PlacedObject o)
	{
		var (ax, ay, az) = o.UnrealAxes();
		var off = o.ScaledOffset;
		var centre = o.Position + ax * off.X + ay * off.Y + az * off.Z;
		var bottom = centre - az * (o.Size.Z / 2);
		foreach (var (h, across, width) in ObjectLayer.RungLayout(o.Size.Y, o.Size.Z))
		{
			float r = width / 2;
			var c = bottom + ax * (o.Size.X / 2 - r) + ay * across + az * (h - r);
			yield return new DirtAreas.Sphere(c.X / GameUnits.Voxel, c.Y / GameUnits.Voxel, GameUnits.WorldZToVoxel(c.Z), r / GameUnits.Voxel);
		}
	}

	/// <summary>Ladder: its frame (centre, axes) and the dirt balls on its +Y face (voxel units).</summary>
	public static System.Collections.Generic.IEnumerable<DirtAreas.Sphere> LadderSpheres(PlacedObject o)
	{
		var (ax, ay, az) = o.UnrealAxes();
		var centre = o.Position + o.TurnedOffset();
		float r = Prefabs.ClimbBallR;
		foreach (var (across, top) in ObjectLayer.LadderBalls(o.Size.Z))
		{
			var c = centre + ax * across + ay * (o.Size.Y / 2 + Prefabs.ClimbOut - r) + az * (-o.Size.Z / 2 + top - r);
			yield return new DirtAreas.Sphere(c.X / GameUnits.Voxel, c.Y / GameUnits.Voxel, GameUnits.WorldZToVoxel(c.Z), r / GameUnits.Voxel);
		}
	}

	/// <summary>Ladder: a dirt blocker cube (70 cm, corners poke out) in the core of each ball (inside the dirt, so the surface stays climbable;
	/// the shovel stops at the core, which stays as a foothold).</summary>
	public static System.Collections.Generic.IEnumerable<PlacedObject> LadderCores(PlacedObject o) =>
		BallCores(o.PrefabId == "ladder" ? LadderSpheres(o) : RungSpheres(o), o);

	/// <summary>A dirt blocker cube in the core of each ball (the first one doubled, turned 45°: it can be dug from the ground).</summary>
	static System.Collections.Generic.IEnumerable<PlacedObject> BallCores(IEnumerable<DirtAreas.Sphere> balls, PlacedObject o)
	{
		float c = Prefabs.ClimbCore;
		bool first = true;
		foreach (var sp in balls)
		{
			var centre = new Vector3((float)(sp.X * GameUnits.Voxel), (float)(sp.Y * GameUnits.Voxel), (float)(GameUnits.Z0 + sp.Z * GameUnits.Voxel));
			foreach (float turn in first ? new[] { 0f, 45f } : new[] { 0f })
			{
				var b = PlacedObject.Create(Prefabs.Get("dirt_blocker"), Vector3.Zero);
				b.Yaw = o.Yaw + turn; b.Pitch = o.Pitch; b.Roll = o.Roll;
				b.Size = new Vector3(c, c, c);
				b.Position = centre - b.TurnedOffset();
				yield return b;
			}
			first = false;
		}
	}

	/// <summary>Dirt lies over this drain already (an imported scene's own): a ball more would stick out of it.</summary>
	bool Dug(PlacedObject o) => DirtOver(Dirt, o);
	public static bool DirtOver(DirtAreas dirt, PlacedObject o) => dirt.SurfaceUu((int)Math.Floor(o.Position.X / GameUnits.Voxel), (int)Math.Floor(o.Position.Y / GameUnits.Voxel)) > o.Position.Z - o.HalfHeightUu() + 15;

	/// <summary>Placed dirt balls plus the climb rungs' and ladders' balls.</summary>
	List<DirtAreas.Sphere> AllSpheres() =>
		Dirt.Spheres.Concat(Objects?.Where(o => o.PrefabId == "climb_rungs").SelectMany(RungSpheres) ?? Enumerable.Empty<DirtAreas.Sphere>())
			.Concat(Objects?.Where(o => o.PrefabId == "storm_drain_dirt" && !Dug(o)).Select(StormDirt) ?? Enumerable.Empty<DirtAreas.Sphere>())
					.Concat(Objects?.Where(o => o.PrefabId == "ladder").SelectMany(LadderSpheres) ?? Enumerable.Empty<DirtAreas.Sphere>()).ToList();
}
