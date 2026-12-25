using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The scene file: the template's kept actors, start, truck, goals and every placed piece.</summary>
public partial class SceneExporter
{
	void WriteJson(string path)
	{
		var data = JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://templates/base_scene.json"))!.AsObject();
		var actors = data["Actors"]!.AsArray();
		JsonNode measureTemplate = actors.First(a => Class(a).Contains("MeasureVolume")).DeepClone();
		var kept = actors.Where(a => Keep.Any(k => Class(a).Contains(k))).Select(a => a.DeepClone()).ToList();
		actors.Clear();
		foreach (var a in kept) actors.Add(a);

		var loader = actors.First(a => Tags(a).Contains("EditorStreamLevelLoader"));
		loader["Level"] = Level; loader["Background"] = 0; loader["CustomLevel"] = "";
		loader["CustomLocation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0 };
		var weather = actors.First(a => Class(a).Contains("WeatherProxy"));
		var w = Weathers.Get(Weather);
		weather["WeatherPreset"] = w.Preset;
		weather["RainParticles"] = w.Rain; weather["ThunderLightning"] = w.Thunder; weather["WindIntensity"] = w.Wind;

		var (sx, sy) = PlaceStart(actors);
		PlaceTruck(actors, sx, sy);

		if (UsePit) actors.Add(MeasureArea(measureTemplate));
		int goalNo = 1;
		foreach (var g in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Goal))
			actors.Add(GoalArea(measureTemplate.DeepClone(), g, goalNo++));
		int n = 0;   // numbers the actors' names
		AddBuildingPieces(actors, ref n);
		foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Game)) AddGamePiece(actors, o, ref n, data);
		AddPakModels(actors, ref n);
		data["MountedPaks"] = new JsonArray(UsedPaks.Select(p => (JsonNode)p.FileName).ToArray());
		File.WriteAllText(path, data.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
	}

	/// <summary>Player start: where the user placed it, else on the first dirt area, else at the world centre. Returns the spot (uu).</summary>
	(double X, double Y) PlaceStart(JsonArray actors)
	{
		var ps = actors.First(a => Class(a).Contains("PlayerStart"));
		var placedStart = Objects.FirstOrDefault(o => o.Prefab?.Kind == PrefabKind.PlayerStart);
		double sx = 0, sy = 0;
		if (placedStart != null) { sx = placedStart.Position.X; sy = placedStart.Position.Y; }
		else if (Dirt.Areas.Count > 0)
		{
			var a = Dirt.Areas[0];
			sx = (a.X0 + a.X1 + 1) / 2.0 * GameUnits.Voxel; sy = (a.Y0 + a.Y1 + 1) / 2.0 * GameUnits.Voxel;
		}
		int cvx = (int)Math.Floor(sx / GameUnits.Voxel), cvy = (int)Math.Floor(sy / GameUnits.Voxel);
		double groundTop = placedStart?.Position.Z ?? Dirt.SurfaceUu(cvx, cvy);   // placed feet, or the ground / (stacked) dirt top
		// The player spawns before the voxel terrain is built: on bare voxels it falls into the dirt and stands inside it
		// A small mesh pad at the dirt top exists at once and holds the player.
		double padTop = groundTop + 5;
		// on dirt the game builds the dirt DirtLift higher than the editor draws it: the pad z-fought with it
		double dirtHere = Dirt.SurfaceUu(cvx, cvy);
		bool onDirt = Math.Abs(groundTop - dirtHere) < 5 && (!Superflat || dirtHere > GameUnits.BaseFloorZ + 1);
		if (onDirt) padTop += GameUnits.DirtLift * GameUnits.Voxel;
		actors.Add(Cube("Editor_SpawnPad", sx, sy, padTop - SpawnPadThick / 2, SpawnPadSize, SpawnPadSize, SpawnPadThick,
						"/Game/TownShops/Materials/Tileable/SideWalk/MI_ConcreteStreet.MI_ConcreteStreet"));
		ps["Transform"]!["translation"] = Vec(sx, sy, padTop + 95);
		if (placedStart != null)   // the facing was never exported, the player always looked along +X
		{
			var upright = placedStart.Clone(); upright.Pitch = upright.Roll = 0;   // only the turn: a tilted start spawned the player tilted
			var pq = upright.UnrealQuat();
			ps["Transform"]!["rotation"] = new JsonObject { ["x"] = pq.x, ["y"] = pq.y, ["z"] = pq.z, ["w"] = pq.w };
		}
		return (sx, sy);
	}

	/// <summary>Vehicle spawn: next to the player start on free ground (the template's fixed spot can end up inside dirt, and its
	/// fixed height left the truck in the air), 20 uu above the ground like on the prototype's concrete slab.</summary>
	void PlaceTruck(JsonArray actors, double sx, double sy)
	{
		var vl = actors.FirstOrDefault(a => Class(a).Contains("VehicleLoader"));
		var placedTruck = Objects.FirstOrDefault(o => o.Prefab?.Kind == PrefabKind.TruckSpawn);
		if (vl != null && placedTruck != null)
		{
			var uprightTruck = placedTruck.Clone(); uprightTruck.Pitch = uprightTruck.Roll = 0;
			var q = uprightTruck.UnrealQuat();
			vl["Transform"]!["translation"] = Vec(placedTruck.Position.X, placedTruck.Position.Y, placedTruck.Position.Z + 20);
			vl["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
		}
		else if (vl != null)
		{
			var (vx, vy) = FreeSpotNear(sx, sy);
			int gx = (int)Math.Floor(vx / GameUnits.Voxel), gy = (int)Math.Floor(vy / GameUnits.Voxel);
			vl["Transform"]!["translation"] = Vec(vx, vy, Dirt.GroundUu(gx, gy) + 20);
			vl["Transform"]!["rotation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0, ["w"] = 1 };   // straight, so its area matches the kept-free one
		}
	}

	void AddBuildingPieces(JsonArray actors, ref int n)
	{
		foreach (var o in Objects.Where(o => Slabs.IsSlabbed(o.PrefabId)))
			foreach (var sa in SlabActors(o, $"Editor_{o.PrefabId}_{n++}")) actors.Add(sa);
		foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Mesh && !Slabs.IsSlabbed(o.PrefabId)))
		{
			if (o.PrefabId == CrumblingWall.Id && CrumblingWall.Hollow(o.Size))
			{
				foreach (var part in CrumblingActors(o, $"Editor_{o.PrefabId}_{n++}")) actors.Add(part);
				continue;
			}
			actors.Add(MeshActor(o, $"Editor_{o.PrefabId}_{n++}"));
			if (o.PrefabId == "ladder")
				foreach (var core in LadderCores(o))
					if (GameActor(core, $"Editor_ladder_core_{n++}") is JsonObject cb) actors.Add(cb);
		}
	}

	void AddGamePiece(JsonArray actors, PlacedObject o, ref int n, JsonObject data)
	{
		if (o.PrefabId == "climb_rungs")
		{   // dirt balls in the voxel world (RungSpheres), with a blocker core in each
			foreach (var core in LadderCores(o))
				if (GameActor(core, $"Editor_rung_core_{n++}") is JsonObject rc) actors.Add(rc);
			return;
		}
		if (o.PrefabId == Snowman.Id)
		{
			foreach (var sa in SnowmanActors(o, $"Editor_snowman_{n++}", data)) actors.Add(sa);
			return;
		}
		if (o.PrefabId == "water_sink")
		{   // one round drain per circle inside the box (the game's patch is round)
			var (dx, dy, _) = o.UnrealAxes();
			foreach (var (at, d) in Slabs.DrainCircles(o.Size))
			{
				var c = o.Clone();
				c.Size = new Vector3(d, d, o.Size.Z);
				c.Position = o.Position + dx * at.X + dy * at.Y;
				if (GameActor(c, $"Editor_water_sink_{n++}") is JsonObject da) actors.Add(da);
			}
			return;
		}
		if (GameActor(o, $"Editor_{o.PrefabId}_{n++}") is JsonObject ga)
		{
			actors.Add(ga);
			if (BoxCorners) foreach (var post in CornerPosts(o, n)) actors.Add(post);
		}
		AddDrainCover(actors, o, ref n);
	}

	/// <summary>The game's mud and dig drains are only effects: a grate (the game's mesh) under them so they look like a drain.</summary>
	static void AddDrainCover(JsonArray actors, PlacedObject o, ref int n)
	{
		bool withCover = !(o.Settings != null && o.Settings.TryGetValue("Cover", out var cv) && cv == 0);   // Cover 0: no grate (flicker check)
		if (withCover && o.Prefab?.Template is "clogged_drain" or "mud_drain_2" or "dig_spot" && o.PrefabId != "dig_spot" && Prefabs.Get("grate_cover") is { } gc)
		{
			var cover = PlacedObject.Create(gc, Vector3.Zero);
			cover.Yaw = o.Yaw;
			bool storm = o.PrefabId == "storm_drain_dirt";
			if (storm) cover.Size *= 2;   // the big cover: twice the grate's
			cover.Position = new Vector3(o.Position.X, o.Position.Y, o.Position.Z - o.HalfHeightUu() + cover.HalfHeightUu() + CoverClearance);
			if (GameActor(cover, $"Editor_{o.PrefabId}_grate_{n++}") is JsonObject gca)
			{
				if (storm && gca["ComponentsTree"] is JsonObject gct) { gct["CollisionProfileName"] = "NoCollision"; gct["CollisionEnabled"] = "NoCollision"; }   // the dig drain looks for dirt over it
				actors.Add(gca);
			}
		}
	}

	/// <summary>Models from the user's paks: the pak's own mesh at the object's pivot (its origin), the pak listed in MountedPaks
	/// (by file name; the game looks for it beside the scene JSON, Export copies it there).</summary>
	void AddPakModels(JsonArray actors, ref int n)
	{
		UsedPaks.Clear();
		foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Pak))
		{
			var pak = Paks.PakLibrary.Usable(o.PrefabId);
			if (pak == null) continue;   // pak missing: left out (the Finish window says so)
			var (_, model) = Paks.PakLibrary.Find(o.PrefabId);
			actors.Add(OwnMeshActor(o, model.GamePath, $"Editor_pak_{n++}"));
			if (!UsedPaks.Contains(pak)) UsedPaks.Add(pak);
		}
	}

	/// <summary>The paks the last WriteJson listed in MountedPaks.</summary>
	public readonly List<Paks.PakInfo> UsedPaks = new();

	JsonNode MeasureArea(JsonNode m)
	{
		double cx = (PitX0 + PitX1) / 2.0, cy = (PitY0 + PitY1) / 2.0;
		double x = cx * GameUnits.Voxel, y = cy * GameUnits.Voxel, z = PitFloorZ;
		double hx = (PitX1 - PitX0) * GameUnits.Voxel / 2, halfZ = 100;
		m["QuietComponent"] = new JsonObject { ["Guid"] = Guid.NewGuid().ToString("N").ToUpperInvariant(), ["Name"] = "Editor_WaterArea" };
		m["Transform"] = new JsonObject
		{
			["rotation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0, ["w"] = 1 },
			["translation"] = Vec(x, y, z + halfZ),
			["scale3D"] = new JsonObject { ["x"] = 1, ["y"] = 1, ["z"] = 1 },
		};
		m["AreaSize"] = Vec(hx, hx, halfZ);
		m["AreaLocation"] = Vec(0, 0, 0);
		m["Location"] = "Editor water pit";
		m["MaxHeight"] = PitDepth;
		m["TargetHeight"] = -100.0;
		m["ScanSize"] = Vec(hx / ScanUu, hx / ScanUu, 1);
		m["ScanLocation"] = Vec(0, 0, 0);
		m["Tags"] = new JsonArray("CheckWaterHeight", "FluxHide", "Objective");
		return m;
	}

	/// <summary>A goal area as the game's measuring area: the water in it has to go down to TargetHeight (uu of depth).
	/// MaxHeight = the deepest standing water inside it at the start.</summary>
	JsonNode GoalArea(JsonNode m, PlacedObject g, int number)
	{
		double hx = g.Size.X / 2, hy = g.Size.Y / 2, hz = g.Size.Z / 2;
		var (_, _, az) = g.UnrealAxes();
		double raise = g.Settings != null && g.Settings.TryGetValue("Raise", out var r) ? r : 30;   // 30 cm: lower goals left too thin a film to pump in the corners
		var c = g.Position + az * (float)(hz + raise);
		m["QuietComponent"] = new JsonObject { ["Guid"] = NewGuid(), ["Name"] = $"Editor_Goal_{number}" };
		var q = g.UnrealQuat();
		m["Transform"] = new JsonObject
		{
			["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w },
			["translation"] = Vec(c.X, c.Y, c.Z),
			["scale3D"] = new JsonObject { ["x"] = 1, ["y"] = 1, ["z"] = 1 },
		};
		m["AreaSize"] = Vec(hx, hy, hz);
		m["AreaLocation"] = Vec(0, 0, 0);
		m["Location"] = string.IsNullOrWhiteSpace(g.Text) ? $"Goal {number}" : g.Text.Trim();
		m["MaxHeight"] = Math.Round(StartDepth(g), 1);
		m["TargetHeight"] = g.Settings != null && g.Settings.TryGetValue("TargetHeight", out var th) ? th : 5;
		m["ScanSize"] = Vec(hx / ScanUu, hy / ScanUu, 1);
		m["ScanLocation"] = Vec(0, 0, 0);
		if (g.Kept is { } kept)
		{   // an imported goal: where and how its author measures, stretched with the area
			double K(string key, string axis) => (double)kept[key]![axis]!;
			double fx = g.Size.X / K("Size", "x"), fy = g.Size.Y / K("Size", "y");
			m["ScanSize"] = Vec(K("ScanSize", "x") * fx, K("ScanSize", "y") * fy, K("ScanSize", "z"));
			m["ScanLocation"] = Vec(K("ScanLocation", "x") * fx, K("ScanLocation", "y") * fy, K("ScanLocation", "z"));
			// its start level is the author's too, as long as the water over it is
			if (Water != null && Math.Abs(HighestWater(g, Water.Bodies) - (double)kept["Water"]!) < 1) m["MaxHeight"] = (double)kept["MaxHeight"]!;
		}
		m["Tags"] = new JsonArray("CheckWaterHeight", "FluxHide", "Objective");
		return m;
	}

	/// <summary>The highest water surface (uu) near a goal area; 0 without water.</summary>
	internal static double HighestWater(PlacedObject g, IEnumerable<WaterLayer.Body> bodies)
	{
		double r = Math.Min(g.Size.X, g.Size.Y) / 2, u = WaterLayer.CellUu;
		return bodies.Where(b => b.X1 * u >= g.Position.X - r && b.X0 * u <= g.Position.X + r && b.Y1 * u >= g.Position.Y - r && b.Y0 * u <= g.Position.Y + r)
			.Select(b => b.Level).DefaultIfEmpty(0).Max();
	}

	/// <summary>Deepest standing water (uu) inside a goal area's footprint (sampled every voxel column).</summary>
	public double StartDepth(PlacedObject g)
	{
		if (Water == null) return 0;
		double hx = g.Size.X / 2, hy = g.Size.Y / 2, deep = 0;
		var (ax, ay, _) = g.UnrealAxes();
		for (double u = -hx; u <= hx; u += WaterLayer.CellUu)
		for (double w = -hy; w <= hy; w += WaterLayer.CellUu)
		{
			var p = g.Position + ax * (float)u + ay * (float)w;
			int vx = (int)Math.Floor(p.X / WaterLayer.CellUu), vy = (int)Math.Floor(p.Y / WaterLayer.CellUu);
			double level = Water.LevelAt(vx, vy);
			if (double.IsNaN(level)) continue;
			double groundZ = Water.Dirt.WaterGroundUu(vx, vy);
			if (!Superflat || groundZ > GameUnits.BaseFloorZ + 1) groundZ += GameUnits.DirtLift * GameUnits.Voxel;   // the dirt as the game builds it
			groundZ = Math.Max(groundZ, WaterLayer.FloorAt(Water.Floor, vx, vy));
			deep = Math.Max(deep, level - groundZ);
		}
		return deep;
	}

	public const double SpawnPadSize = 240, SpawnPadThick = 30;
	/// <summary>The vehicle area the game's editor shows around the vehicle loader (measured in game: 15 m along the
	/// loader's X, where the van points, and 6 m across).</summary>
	/// Edges in the loader's own axes (uu), fitted to in-game screenshots with a 1 m ruler, then widened for more margin: +0.75 m at both ends, +0.25 m on both sides.
	/// Then moved 0.25 m forward (+X) for an even margin at front and back.
	public const double VehicleAreaMinX = -780, VehicleAreaMaxX = 680, VehicleAreaMinY = -315, VehicleAreaMaxY = 215;
	public const double VehicleAreaX = VehicleAreaMaxX - VehicleAreaMinX, VehicleAreaY = VehicleAreaMaxY - VehicleAreaMinY;

	/// <summary>First spot on rings around (x, y) where the truck's square touches no dirt area and stays inside the voxel world.</summary>
	(double, double) FreeSpotNear(double x, double y)
	{
		bool Free(double cx, double cy)
		{
			double edge = (GameUnits.HalfVoxels - DirtAreas.EdgeMargin) * GameUnits.Voxel;
			if (cx + VehicleAreaMinX < -edge || cx + VehicleAreaMaxX > edge || cy + VehicleAreaMinY < -edge || cy + VehicleAreaMaxY > edge) return false;
			foreach (var a in Dirt.Areas)
			{
				double ax0 = a.X0 * GameUnits.Voxel, ax1 = (a.X1 + 1) * GameUnits.Voxel;
				double ay0 = a.Y0 * GameUnits.Voxel, ay1 = (a.Y1 + 1) * GameUnits.Voxel;
				if (cx + VehicleAreaMaxX > ax0 && cx + VehicleAreaMinX < ax1 && cy + VehicleAreaMaxY > ay0 && cy + VehicleAreaMinY < ay1) return false;
			}
			return true;
		}
		for (double r = 800; r <= 6000; r += 300)
			for (int k = 0; k < 16; k++)
			{
				double ang = k * Math.PI / 8;
				double cx = x + r * Math.Cos(ang), cy = y + r * Math.Sin(ang);
				if (Free(cx, cy)) return (cx, cy);
			}
		return (x + 800, y);   // no free spot found: beside the start
	}
}
