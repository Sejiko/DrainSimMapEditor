using System;
using System.Linq;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>One placed piece as the game's actors.</summary>
public partial class SceneExporter
{
	/// <summary>A pak's or the game's plain model: StaticMeshActor of its mesh with its own materials; scale = placed size / the mesh's size.</summary>
	internal static JsonObject OwnMeshActor(PlacedObject o, string gamePath, string name)
	{
		var p = o.Prefab;
		var a = Cube(name, o.Position.X, o.Position.Y, o.Position.Z, 100, 100, 100, "");
		var q = o.UnrealQuat();
		a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
		a["Transform"]!["scale3D"] = Vec(Math.Round(o.Size.X / p.Size.X, 5), Math.Round(o.Size.Y / p.Size.Y, 5), Math.Round(o.Size.Z / p.Size.Z, 5));
		var ct = a["ComponentsTree"]!.AsObject();
		ct["StaticMesh"] = gamePath;
		ct.Remove("Materials");   // the mesh's own materials
		if (p.Kind == PrefabKind.Pak && o.BlocksWater) a["Tags"] = new JsonArray();   // the water stands on it (a map's ground)
		return WithKept(o, a);
	}

	/// <summary>Write what an imported piece had in its scene and the editor has no field for (PlacedObject.Kept).</summary>
	static JsonObject WithKept(PlacedObject o, JsonObject a)
	{
		if (o.Kept == null || a == null) return a;
		if (o.Kept["Tags"] is JsonArray tags)
		{   // the scene's own list; whether the water sees a building piece or a pak model is the piece's "Blocks water"
			bool ask = o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Pak;
			var list = tags.Select(t => (string)t).Where(t => !ask || t != "FluxHide").ToList();
			if (ask && !o.BlocksWater) list.Insert(0, "FluxHide");
			a["Tags"] = new JsonArray(list.Select(t => (JsonNode)t).ToArray());
		}
		if (o.Kept["NoComponent"] != null) a.Remove("ComponentsTree");   // the game's own defaults
		if (a["ComponentsTree"] is JsonObject ct)
		{
			if (o.Kept["Component"] is JsonObject comp) foreach (var (k, v) in comp) ct[k] = v?.DeepClone();
			if (o.Kept["Without"] is JsonArray without) foreach (var k in without) ct.Remove((string)k);
		}
		if (o.Kept["Fields"] is JsonObject fields)
			foreach (var (k, v) in fields) a[k] = v?.DeepClone();
		return a;
	}

	/// <summary>`--box-corners` on an export: four 1.5 cm posts on the vertical edges of each game object's editor box (black,
	/// no collision, hidden from the water), to compare the editor's box with the game's own model in play and in the
	/// game's level editor. Dev aid for the model review (2026-12-12), off by default.</summary>
	public static bool BoxCorners;

	static System.Collections.Generic.IEnumerable<JsonObject> CornerPosts(PlacedObject o, int n)
	{
		const double T = 1.5;
		var (ax, ay, az) = o.UnrealAxes();
		var c = o.Position + o.TurnedOffset();
		// the box's vertical extent in the world (for tilted objects too), its corners in the ground plane
		double halfZ = Math.Abs(az.Z) * o.Size.Z / 2 + Math.Abs(ax.Z) * o.Size.X / 2 + Math.Abs(ay.Z) * o.Size.Y / 2;
		string black = Prefabs.Material("black").Path;
		int k = 0;
		foreach (int sx in new[] { -1, 1 })
			foreach (int sy in new[] { -1, 1 })
			{
				var p = c + ax * (sx * o.Size.X / 2) + ay * (sy * o.Size.Y / 2);
				var post = Cube($"Editor_box_corner_{n}_{k++}", p.X, p.Y, c.Z, T, T, Math.Max(2 * halfZ, 2), black);
				post["ComponentsTree"]!["CollisionProfileName"] = "NoCollision";
				yield return post;
			}
	}

	/// <summary>A StaticMeshActor with the editor's basic cube (100 uu, centred pivot), solid, ignored by the water sim.</summary>
	static JsonObject Cube(string name, double x, double y, double z, double sx, double sy, double sz, string material) => new()
	{
		["QuietComponent"] = new JsonObject { ["Guid"] = Guid.NewGuid().ToString("N").ToUpperInvariant(), ["Name"] = name },
		["Class"] = "/Script/CoreUObject.Class'/Script/Engine.StaticMeshActor'",
		["Transform"] = new JsonObject
		{
			["rotation"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["z"] = 0, ["w"] = 1 },
			["translation"] = Vec(x, y, z),
			["scale3D"] = Vec(sx / 100, sy / 100, sz / 100),
		},
		["Tags"] = new JsonArray("FluxHide"),
		["Hidden"] = false,
		["Socket"] = "None",
		["ComponentsTree"] = new JsonObject
		{
			["Mobility"] = "Movable",
			["CollisionProfileName"] = "BlockAll",
			["CastShadow"] = true,
			["Visible"] = true,
			["HiddenInGame"] = false,
			["StaticMesh"] = "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cube.SM_Cube'",
			["Materials"] = new JsonArray(new JsonObject
			{
				["Class"] = "/Script/CoreUObject.Class'/Script/Engine.MaterialInstanceConstant'",
				["Material"] = $"/Script/Engine.MaterialInstanceConstant'{material}'",
			}),
		},
		["AttachedActors"] = new JsonArray(),
	};

	static JsonObject _templates;

	/// <summary>
	/// A placed game object from templates/objects.json: new ids, the object's location and rotation, scale = template scale
	/// times size / default size. Attached actors (generator outlets, pump hoses) keep their offset in the object's frame.
	/// </summary>
	internal static JsonObject GameActor(PlacedObject o, string name)
	{
		_templates ??= JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://templates/objects.json"))!.AsObject();
		var p = o.Prefab;
		if (p?.GameMesh is string gm) return OwnMeshActor(o, $"/Script/Engine.StaticMesh'{gm}.{gm[(gm.LastIndexOf('/') + 1)..]}'", name);
		if (p?.Template == null || _templates[p.Template] is not JsonObject t) return null;
		var a = t["actor"]!.DeepClone().AsObject();
		// the hint area keeps the game editor's empty name: the only difference to a game-saved hint whose text shows
		a["QuietComponent"] = new JsonObject { ["Guid"] = NewGuid(), ["Name"] = p.TextKey == "Volume" ? "" : name };
		var q = o.UnrealQuat();
		if (p.GameYaw != 0)
		{   // turn about the actor's own up axis: q * (rotation about z)
			double h = p.GameYaw * Math.PI / 360, bz = Math.Sin(h), bw = Math.Cos(h);
			q = (q.x * bw + q.y * bz, q.y * bw - q.x * bz, q.z * bw + q.w * bz, q.w * bw - q.z * bz);
		}
		var at = o.Position;
		// the mud drain sat too low in game: its actor 50 cm over the drain's bottom (was the box centre,
		// 17.5 cm); the game's own test level has it 0 to 76 cm over the ground. Estimate, check in game
		if (p.Template is "clogged_drain" or "mud_drain_2") at = at with { Z = o.Position.Z - o.HalfHeightUu() + (float)MudLiftOf(o) };
		if (o.PrefabId == "storm_drain_dirt") at = at with { Z = o.Position.Z - o.HalfHeightUu() };   // on the ground, under its dirt
		if (p.Template == "grate") at = at with { Z = at.Z + CoverClearance };   // the frame clear of the ground (no flicker)
		if (p.Shape == PrefabShape.Zone)   // the game's boxes are centred on the actor: put the actor at the drawn box centre
		{
			var (zx, zy, zz) = o.UnrealAxes(); var zo = o.ScaledOffset;
			at += zx * zo.X + zy * zo.Y + zz * zo.Z;
		}
		var rot = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
		var s0 = a["Transform"]!["scale3D"]!;
		var unit = p.UnitSize ?? p.Size;   // zones: the game's box at scale 1 differs from the default placed size
		double k(double size, double def) => def > 0 ? size / def : 1;
		a["Transform"] = new JsonObject
		{
			["rotation"] = rot,
			["translation"] = Vec(at.X, at.Y, at.Z),
			["scale3D"] = Vec((double)s0["x"] * k(o.Size.X, unit.X), (double)s0["y"] * k(o.Size.Y, unit.Y), (double)s0["z"] * k(o.Size.Z, unit.Z)),
		};
		if (p.Collision != null && a["ComponentsTree"] is JsonObject ct) ct["CollisionProfileName"] = p.Collision;   // no-hose plate: IgnoreOnlyPawn
		if (p.ExtraTags != null && p.Kind == PrefabKind.Game)   // e.g. the no-hose plate's NoPlace
		{
			var tags = a["Tags"] as JsonArray ?? new JsonArray();
			foreach (var tg in p.ExtraTags) if (!tags.Any(x => x?.GetValue<string>() == tg)) tags.Add(tg);
			a["Tags"] = tags;
		}
		if (p.TextKey != null) a[p.TextKey] = o.Text ?? p.DefaultText;
		// copper pipe: invisible in game; a tiny movable object with gravity most likely fell through the ground
		if (p.Id == "copper_pipe" && a["ComponentsTree"] is JsonObject cpp) cpp["Gravity"] = false;
		if (o.Settings != null)
			foreach (var (key, value) in o.Settings)
			{
				if (key is "VelocityX" or "VelocityY")
				{
					var vel = a["Velocity"] as JsonObject ?? new JsonObject { ["x"] = 0, ["y"] = 0 };
					vel[key == "VelocityX" ? "x" : "y"] = value;
					a["Velocity"] = vel;
				}
				else if (key is not ("MudLift" or "Cover")) a[key] = value;   // MudLift, Cover: the editor's, not the game's
			}
		var kids = new JsonArray();
		var (ax, ay, az) = o.UnrealAxes();
		foreach (var kid in t["attached"]!.AsArray())
		{
			var c = kid!["actor"]!.DeepClone().AsObject();
			var off = (o.Kept?["Attached"]?[kids.Count] ?? kid["offset"])!.AsArray();
			var w = o.Position + ax * (float)(double)off[0] + ay * (float)(double)off[1] + az * (float)(double)off[2];
			c["QuietComponent"]!["Guid"] = NewGuid();
			c["Transform"]!["translation"] = Vec(w.X, w.Y, w.Z);
			c["Transform"]!["rotation"] = rot.DeepClone();
			if (c["Transform"]!["scale3D"] is JsonObject ks)
			{   // a bigger drain grate (the storm drain): its sink grows with it
				ks["x"] = (double)ks["x"]! * k(o.Size.X, unit.X);
				ks["y"] = (double)ks["y"]! * k(o.Size.Y, unit.Y);
			}
			kids.Add(c);
		}
		if (p.Id == "safe" && _templates["concrete_pipe"]?["actor"] is JsonObject meshActor)
		{   // BP_DS_Safe brings only door, handle and lock: the body is a plain mesh, added as a movable mesh actor
			var body = meshActor.DeepClone().AsObject();
			body["QuietComponent"] = new JsonObject { ["Guid"] = NewGuid(), ["Name"] = name + "_Body" };
			body["Transform"] = new JsonObject { ["rotation"] = rot.DeepClone(), ["translation"] = Vec(at.X, at.Y, at.Z), ["scale3D"] = Vec(1, 1, 1) };
			body["Tags"] = new JsonArray();
			var bt = body["ComponentsTree"]!.AsObject();
			bt["StaticMesh"] = "/Script/Engine.StaticMesh'/Game/HeistPack/Meshes/SM_Safe02.SM_Safe02'";
			bt["Materials"] = new JsonArray(new JsonObject
			{
				["Class"] = "/Script/CoreUObject.Class'/Script/Engine.MaterialInstanceConstant'",
				["Material"] = "/Script/Engine.MaterialInstanceConstant'/Game/HeistPack/Materials/MI_SafeBody.MI_SafeBody'",
			});
			bt["Gravity"] = false;   // stays with the door the blueprint draws
			kids.Add(body);
		}
		a["AttachedActors"] = kids;
		return WithKept(o, a);
	}

	/// <summary>A hollow slab piece (wall pipe, spillway funnel) as one cube actor per slab, in the object's material
	/// (the funnel: concrete). FluxHide: the water sim ignores the slabs (a heightfield cannot see inside a pipe).</summary>
	static System.Collections.Generic.IEnumerable<JsonObject> SlabActors(PlacedObject o, string name)
	{
		var (ax, ay, az) = o.UnrealAxes();
		string mat = Prefabs.Material(o.Prefab.Kind == PrefabKind.Mesh ? o.Material : "concrete").Path;
		int k = 0;
		foreach (var sl in Slabs.Of(o.PrefabId, o.Size))
		{
			var c = o.Position + ax * sl.Centre.X + ay * sl.Centre.Y + az * sl.Centre.Z;
			Vector3 W(Vector3 v) => ax * v.X + ay * v.Y + az * v.Z;
			var a = Cube($"{name}_{k++}", c.X, c.Y, c.Z, sl.Size.X, sl.Size.Y, sl.Size.Z, mat);
			var q = Slabs.Quat(W(sl.X), W(sl.Y), W(sl.Z));
			a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
			yield return a;   // Cube() already tags FluxHide
		}
	}

	/// <summary>A crumbling dam wall: its shell (tagged for the breach) and the loose rocks in it, in the rocks' own material. They have the settings of a
	/// Workshop map's falling bricks (the player and the water pass through them), but tumble more freely.</summary>
	internal static System.Collections.Generic.IEnumerable<JsonObject> CrumblingActors(PlacedObject o, string name)
	{
		var (ax, ay, az) = o.UnrealAxes();
		Vector3 W(Vector3 v) => ax * v.X + ay * v.Y + az * v.Z;
		int k = 0;
		foreach (var sl in CrumblingWall.Shell(o.Size))
		{
			var part = o.Clone(); part.Size = sl.Size; part.Position = o.Position + W(sl.Centre);
			var a = MeshActor(part, $"{name}{CrumblingWall.ShellName}{k++}");
			var q = Slabs.Quat(W(sl.X), W(sl.Y), W(sl.Z));   // the shelves lean
			a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
			yield return a;
		}
		k = 0;
		foreach (var sl in CrumblingWall.Blocks(o.Size, CrumblingWall.Seed(o)))
		{
			// a rock that fills the block's box, every second one turned round
			var rock = CrumblingWall.RockFor(sl.Size, k * 5 + k / 3); float way = k % 2 == 0 ? 1 : -1;
			Vector3 rx = W(sl.X) * way, ry = W(sl.Y) * way, rz = W(sl.Z), s = sl.Size / rock.Size;
			var c = o.Position + W(sl.Centre) - rx * (rock.Centre.X * s.X) - ry * (rock.Centre.Y * s.Y) - rz * (rock.Centre.Z * s.Z);
			var a = Cube($"{name}{CrumblingWall.BlockName}{k++}", c.X, c.Y, c.Z, s.X * 100, s.Y * 100, s.Z * 100, Prefabs.Material("rock").Path);
			var q = Slabs.Quat(rx, ry, rz);
			a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
			var t = a["ComponentsTree"]!;
			t["StaticMesh"] = rock.Path; t["CollisionProfileName"] = "Ragdoll"; t["CanCharacterStepUpOn"] = "ECB_No"; t["GenerateOverlapEvents"] = false;
			t["SimulatePhysics"] = true; t["Gravity"] = true; t["LinearDamping"] = 0.35; t["AngularDamping"] = 0.3;
			t["IgnoreRadialImpulse"] = true; t["IgnoreRadialForce"] = true;
			yield return a;   // Cube() already tags FluxHide
		}
	}

	static string NewGuid() => Guid.NewGuid().ToString("N").ToUpperInvariant();

	static JsonObject _tint;

	/// <summary>A tinted material in the scene (the game's cubic material, not metallic, Diffuse Color = `c` in linear
	/// light), shared by everything of that colour: its key in "Materials" (and "DynamicMaterialLibrary").</summary>
	static string Tint(JsonObject data, Color c)
	{
		_tint ??= JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://templates/tint_material.json"))!["material"]!.AsObject();
		var lin = c.SrgbToLinear();
		string tag = $"{(int)(c.R * 255):X2}{(int)(c.G * 255):X2}{(int)(c.B * 255):X2}";
		var mats = data["Materials"] as JsonObject ?? (JsonObject)(data["Materials"] = new JsonObject());
		var lib = data["DynamicMaterialLibrary"] as JsonObject ?? (JsonObject)(data["DynamicMaterialLibrary"] = new JsonObject());
		// keys are GUIDs (32 hex digits) in every map the game wrote; "EDITORTINT..." keys crashed the game
		string key = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.ASCII.GetBytes("DSME tint " + tag)));
		if (mats.ContainsKey(key)) return key;
		var m = _tint.DeepClone().AsObject();
		string name = $"MID_MI_CubicMetal_{9000 + mats.Count}";   // the game's own pattern: MID_<parent>_<number>
		m["Name"] = name;
		foreach (var v in m["VectorParameters"]!.AsArray())
			if (v!["parameterInfo"]!["name"]!.GetValue<string>() == "Diffuse Color")
				v["parameterValue"] = new JsonObject { ["r"] = lin.R, ["g"] = lin.G, ["b"] = lin.B, ["a"] = 0 };
		mats[key] = m;
		lib[key] = new JsonObject { ["Material"] = $"/Script/Engine.MaterialInstanceDynamic'/Engine/Transient.{name}'", ["Guid"] = NewGuid(), ["Name"] = "MI_CubicMetal_Child" };
		return key;
	}

	/// <summary>Snowwie the snowman (Objects/Snowman.cs): one basic-shape actor per part in its tinted colour, the shovel
	/// as the game's own mesh. Tiny parts (eyes, buttons, fingers) don't collide; nothing blocks the water.</summary>
	static System.Collections.Generic.IEnumerable<JsonObject> SnowmanActors(PlacedObject o, string name, JsonObject data)
	{
		var (ax, ay, az) = o.UnrealAxes();
		Vector3 W(Vector3 v) => ax * v.X + ay * v.Y + az * v.Z;
		const string Basic = "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/";
		int k = 0;
		foreach (var sp in Snowman.Of(o.Size))
		{
			var c = o.Position + W(sp.Centre);
			var q = Slabs.Quat(W(sp.X), W(sp.Y), W(sp.Z));
			JsonObject a;
			if (sp.Shape == Snowman.Shape.Shovel)
			{   // the game's shovel at its own scale (its box 20 x 6 x 134), keeping its own material
				a = Cube($"{name}_shovel", c.X, c.Y, c.Z, 100, 100, 100, "");
				a["Transform"]!["scale3D"] = Vec(sp.Size.X / 20, sp.Size.Y / 6, sp.Size.Z / 134);
				var ct = a["ComponentsTree"]!.AsObject();
				ct["StaticMesh"] = Snowman.ShovelMesh;
				ct.Remove("Materials");
			}
			else
			{
				a = Cube($"{name}_{k++}", c.X, c.Y, c.Z, sp.Size.X, sp.Size.Y, sp.Size.Z, "");
				var ct = a["ComponentsTree"]!.AsObject();
				ct["StaticMesh"] = Basic + sp.Shape switch
				{
					Snowman.Shape.Sphere => "SM_Sphere.SM_sphere'",
					Snowman.Shape.Cylinder => "SM_Cylinder.SM_Cylinder'",
					Snowman.Shape.Cone => "SM_Cone.SM_Cone'",
					_ => "SM_Cube.SM_Cube'",
				};
				ct["Materials"] = new JsonArray(new JsonObject
				{
					["Class"] = "/Script/CoreUObject.Class'/Script/Engine.MaterialInstanceDynamic'",
					["Material"] = Tint(data, sp.Color),
				});
				if (sp.Size.X < 10 && sp.Size.Y < 10 && sp.Size.Z < 20) ct["CollisionProfileName"] = "NoCollision";
			}
			a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
			yield return a;
		}
	}

	/// <summary>A placed mesh prefab as the game's StaticMeshActor (basic shapes are 100 uu with a centred pivot).</summary>
	internal static JsonObject MeshActor(PlacedObject o, string name)
	{
		var p = o.Prefab;
		var a = Cube(name, o.Position.X, o.Position.Y, o.Position.Z, o.Size.X, o.Size.Y, o.Size.Z, Prefabs.Material(o.Material).Path);
		var q = o.UnrealQuat();
		a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
		var tags = new JsonArray();
		if (!o.BlocksWater) tags.Add("FluxHide");
		foreach (var t in p.ExtraTags ?? Array.Empty<string>()) tags.Add(t);
		a["Tags"] = tags;
		a["ComponentsTree"]!["StaticMesh"] = p.MeshPath;
		return WithKept(o, a);
	}

	static JsonObject Vec(double x, double y, double z) => new() { ["x"] = x, ["y"] = y, ["z"] = z };
	static string Class(JsonNode a) => a["Class"]?.GetValue<string>() ?? "";
	static string[] Tags(JsonNode a) => a["Tags"]?.AsArray().Select(t => t.GetValue<string>()).ToArray() ?? Array.Empty<string>();
}
