using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Formats;
using Godot;
using PlacedObject = DrainSimMapEditor.Objects.PlacedObject;
using PrefabKind = DrainSimMapEditor.Objects.PrefabKind;

namespace DrainSimMapEditor;

/// <summary>
/// Writes a playable DrainSim scene: the selected base world, the default dirt slab, the marked dirt areas,
/// and the minimum the game needs to load a level. Files: &lt;name&gt;.json, _voxel.sav, _Ground/_Height/_Velocity.exr,
/// _Thumbnail.jpg (see docs/handoff.md, "Scene format").
/// </summary>
public class SceneExporter
{
	// A level without a measuring area over water hangs on "Loading Meshes...". The scene gets a small
	// water pit in the far corner with a measuring area whose goal can never be met (TargetHeight below zero depth).
	const int PitX0 = -246, PitX1 = -238, PitY0 = -246, PitY1 = -238;
	const double PitFloor = -4.0, PitDepth = 90.0, ScanUu = 151.7;
	static readonly string[] Keep = { "EditorStreamLevelLoader", "PlayerStart", "WeatherProxy", "LevelController", "VehicleLoader", "PostProcessVolume" };

	public int Level;
	/// <summary>Weather preset (Weathers.All) for BP_WeatherProxy.</summary>
	public int Weather;
	/// <summary>No default dirt layer: the game's base floor is the ground.</summary>
	public bool Superflat;
	public DirtAreas Dirt;
	/// <summary>Placed objects: meshes become StaticMeshActors; a placed player start / truck spawn replaces the automatic one.</summary>
	public System.Collections.Generic.List<Objects.PlacedObject> Objects
	{
		get => _placed;   // walls with an opening go out as the plain walls they are made of
		set => _placed = value != null && value.Any(o => DrainSimMapEditor.Objects.Slabs.IsOpening(o.PrefabId)) ? DrainSimMapEditor.Objects.Slabs.Plain(value).ToList() : value;
	}
	System.Collections.Generic.List<Objects.PlacedObject> _placed = new();
	/// <summary>Standing water (may be null).</summary>
	public WaterLayer Water;
	/// <summary>Floor of the pit (world uu). On voxel dirt: a hole 4 voxels deep. Where the landscape is the ground (a base
	/// world's hills, Superflat on a landscape) the voxel hole cannot cut it: the pit's water then stands on the landscape's
	/// highest point under the pit. (tttteest on world 2: the floor was 9 m under the hill and the game
	/// pushed that water up as a column inside the measuring box.)</summary>
	double PitFloorZ
	{
		get
		{
			double hole = GameUnits.VoxelToWorldZ(PitFloor + GameUnits.DefaultSurface), high = double.MinValue;
			for (int x = PitX0; x <= PitX1 + 1; x++)
			for (int y = PitY0; y <= PitY1 + 1; y++)
				if (Dirt?.Landscape?.HeightAtUnreal(x * GameUnits.Voxel, y * GameUnits.Voxel) is double h && (Superflat || h > GameUnits.DefaultSurfaceZ))
					high = Math.Max(high, h);
			return high > double.MinValue ? Math.Max(high, hole) : hole;
		}
	}
	bool PitOnLandscape => PitFloorZ > GameUnits.VoxelToWorldZ(PitFloor + GameUnits.DefaultSurface) + 1;
	/// <summary>Real goals placed by the user replace the hidden never-met pit.</summary>
	bool UsePit => !Objects.Any(o => o.Prefab?.Kind == PrefabKind.Goal);
	public Image Thumbnail;
	/// <summary>Top-down picture for the game's minimap (written as _minimap.jpg; without it the game shows an old one).</summary>
	public Image Minimap;

	/// <summary>The project writing this scene: stored in &lt;name&gt;.dsme next to it (the game ignores that file), so the
	/// editor knows later whether a scene with this name is its own.</summary>
	public string Owner;
	/// <summary>What the game's files have no place for (LevelProject.EditorNotes): the second line of the .dsme file, so an
	/// import of the scene brings it back.</summary>
	public string EditorNotes;
	public const string OwnerSuffix = ".dsme";

	/// <summary>Who wrote this scene: the project id in its .dsme file, or null (not written by the editor, or before marks).</summary>
	public static string OwnerOf(string dir, string name)
	{
		try { var p = Path.Combine(dir, name + OwnerSuffix); return File.Exists(p) ? File.ReadLines(p).FirstOrDefault()?.Trim() : null; }
		catch (Exception) { return null; }
	}
	public static string NotesOf(string dir, string name)
	{
		try { var p = Path.Combine(dir, name + OwnerSuffix); return File.Exists(p) ? File.ReadLines(p).Skip(1).FirstOrDefault() : null; }
		catch (Exception) { return null; }
	}

	public string Export(string dir, string name)
	{
		Directory.CreateDirectory(dir);
		string prefix = Path.Combine(dir, name);
		BackUp(dir, name);
		int columns = WriteVoxels(prefix + "_voxel.sav");
		WriteImages(prefix);
		WriteJson(prefix + ".json");
		if (Owner != null) File.WriteAllText(prefix + OwnerSuffix, EditorNotes == null ? Owner : Owner + "\n" + EditorNotes);
		if (Thumbnail != null)
		{
			var t = (Image)Thumbnail.Duplicate();
			t.Resize(1920, 1080, Image.Interpolation.Bilinear);
			t.SaveJpg(prefix + "_Thumbnail.jpg", 0.9f);
		}
		if (Minimap != null)
		{
			Minimap.SaveJpg(prefix + "_minimap.jpg", 0.9f);
		}
		GD.Print($"[export] {name}: {Dirt.Areas.Count} dirt areas, {Dirt.Spheres.Where(x => x.Stroke > 0).Select(x => x.Stroke).Distinct().Count()} brush strokes, {Dirt.Spheres.Count(x => x.Stroke == 0)} blobs ({columns} columns), base world {Level}");
		return $"the scene \"{name}\"";
	}

	/// <summary>Files one export writes (after the scene name).</summary>
	static readonly string[] Suffixes = { ".json", "_voxel.sav", "_Ground.exr", "_Height.exr", "_Velocity.exr", "_Thumbnail.jpg", "_minimap.jpg", OwnerSuffix };
	const int BackupsToKeep = 30;

	/// <summary>Copy the scene's existing files to user://export_backups/&lt;name&gt;_&lt;time&gt;/ (outside the game folder) before
	/// they are overwritten; only the newest BackupsToKeep backups are kept.</summary>
	static void BackUp(string dir, string name)
	{
		var existing = Directory.GetFiles(dir, name + "*").Where(f =>
		{
			string rest = Path.GetFileName(f).Substring(name.Length);
			return Suffixes.Contains(rest);
		}).ToList();
		if (existing.Count == 0) return;
		string root = ProjectSettings.GlobalizePath("user://export_backups");
		string target = Path.Combine(root, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss_fff}");
		Directory.CreateDirectory(target);
		foreach (var f in existing) File.Copy(f, Path.Combine(target, Path.GetFileName(f)), overwrite: true);
		foreach (var old in Directory.GetDirectories(root).OrderByDescending(Directory.GetCreationTimeUtc).Skip(BackupsToKeep))
			Directory.Delete(old, recursive: true);
	}

	int WriteVoxels(string path)
	{
		var v = new VoxelWriter(Superflat);
		// pit: a lowered column (a depression, like the prototype's basins)
		if (UsePit && !PitOnLandscape)
			for (int x = PitX0; x <= PitX1; x++)
			for (int y = PitY0; y <= PitY1; y++)
				v.SetColumn(x, y, PitFloor + GameUnits.DefaultSurface);

		// dirt: a real distance field (ground, areas and spheres combined), so digging behaves like the game's own dirt.
		// Columns near any shape are written; values saturate 4 voxels from a surface, so a margin of 6 is enough.
		const int M = 6;
		var cols = new System.Collections.Generic.Dictionary<(int, int), (int zlo, int zhi)>();
		void Touch(int x0, int x1, int y0, int y1, int zhi)
		{
			for (int x = Math.Max(x0 - M, -256); x <= Math.Min(x1 + M, 255); x++)
			for (int y = Math.Max(y0 - M, -256); y <= Math.Min(y1 + M, 255); y++)
				cols[(x, y)] = cols.TryGetValue((x, y), out var o) ? (-16, Math.Max(o.zhi, zhi)) : (-16, zhi);
		}
		for (int i = 0; i < Dirt.Areas.Count; i++)
		{
			var a = Dirt.Areas[i];
			double maxTop = double.MinValue;
			for (int x = a.X0; x <= a.X1; x += Math.Max(1, (a.X1 - a.X0) / 32))
			for (int y = a.Y0; y <= a.Y1; y += Math.Max(1, (a.Y1 - a.Y0) / 32))
				maxTop = Math.Max(maxTop, GameUnits.WorldZToVoxel(Dirt.TopUu(i, x, y)));
			maxTop = Math.Max(maxTop, GameUnits.WorldZToVoxel(Dirt.TopUu(i, a.X1, a.Y1)));
			if (a.Map != null) maxTop = GameUnits.WorldZToVoxel(Dirt.HighestTopUu(i));   // (a hill's columns differ, and some have no dirt)
			Touch(a.X0, a.X1, a.Y0, a.Y1, (int)Math.Ceiling(maxTop) + M);
		}
		var spheres = AllSpheres();
		foreach (var sp in spheres)
			Touch((int)Math.Floor(sp.X - sp.R), (int)Math.Ceiling(sp.X + sp.R), (int)Math.Floor(sp.Y - sp.R), (int)Math.Ceiling(sp.Y + sp.R),
				  (int)Math.Ceiling(sp.Z + sp.R) + M);

		// brush strokes as one tube each along their spline (was a smooth union of every ball, ~4 per radius of stroke)
		var tubes = DirtAreas.StrokesOf(spheres).Select(t => (t, x0: t.Min(q => q.X - q.R), x1: t.Max(q => q.X + q.R), y0: t.Min(q => q.Y - q.R), y1: t.Max(q => q.Y + q.R))).ToList();
		bool usePit = UsePit;   // (a scan of every object: once, not per column)
		foreach (var ((x, y), (zlo, zhi)) in cols)
		{
			if (usePit && x >= PitX0 - M && x <= PitX1 + M && y >= PitY0 - M && y <= PitY1 + M) continue;   // keep the pit as it is
			// only the tubes that reach this column
			var near = tubes.FindAll(t => x + 0.5 >= t.x0 - 2 && x + 0.5 <= t.x1 + 2 && y + 0.5 >= t.y0 - 2 && y + 0.5 <= t.y1 + 2);
			int top = Math.Min(Math.Max(zhi, 15), 255);
			for (int z = zlo; z <= top; z++)
			{
				double d = Superflat ? 1000 : z - GameUnits.DefaultSurface;    // default ground (none on superflat levels)
				for (int i = 0; i < Dirt.Areas.Count; i++) if (!Dirt.Areas[i].Column) d = Math.Min(d, Dirt.AreaDistance(i, x, y, z) + (Dirt.Areas[i].Map?.Floats == true ? GameUnits.DirtLift : 0));   // (the lift is for what stands on the ground: a heap in the air would grow on both sides)
				foreach (var t in near) d = DirtAreas.SmoothMin(d, DirtAreas.StrokeDistance(t.t, x, y, z), 1.0);   // strokes and balls blend smoothly
				v.SetDistance(x, y, z, d);
			}
		}
		// column dirt: plain columns (no side gradient), so one dig removes a whole column (quick-to-clear walls)
		for (int i = 0; i < Dirt.Areas.Count; i++)
		{
			var a = Dirt.Areas[i];
			if (!a.Column) continue;
			for (int x = a.X0; x <= a.X1; x++)
			for (int y = a.Y0; y <= a.Y1; y++)
				v.SetColumn(x, y, GameUnits.WorldZToVoxel(Dirt.SurfaceUu(x, y)));
		}
		v.Write(path, Godot.FileAccess.GetFileAsBytes("res://templates/voxel_template.sav"));
		return cols.Count;
	}

	/// <summary>The standing water the export writes, per 15 cm pixel (1024 x 1024, row = Unreal Y): depth (uu, 0 = dry; the
	/// hidden pit left out) and the ground under it (world uu). The editor draws its water from this (feature 10: the
	/// editor drew 30 cm columns, 15 cm inside wall faces the game's water stops at).</summary>
	public (float[] Depth, double[] Ground) WaterPixels()
	{
		_keep = true; WriteImages(null); _keep = false;
		return (_keptDepth, _keptGround);
	}
	bool _keep; float[] _keptDepth; double[] _keptGround;

	/// <summary>Water-sim state: dry everywhere (Height = ground), standing water in the pit (Pools 2 format).</summary>
	void WriteImages(string prefix)
	{
		var pakFloor = DrainSimMapEditor.Paks.PakFloor.Of(Objects);
		if (Water != null) Water.Floor = pakFloor;
		int s = GameUnits.CaptureSize, n = s * s;
		var ground = new float[n]; var height = new float[n];
		var vr = new float[n]; var vg = new float[n]; var vb = new float[n]; var zero = new float[n];
		double flat = GameUnits.Capture(Superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ);
		double floor = GameUnits.Capture(PitFloorZ);
		double pa0 = GameUnits.WorldToPixel(PitX0 * GameUnits.Voxel), pa1 = GameUnits.WorldToPixel(PitY0 * GameUnits.Voxel);
		double pb0 = GameUnits.WorldToPixel(PitX1 * GameUnits.Voxel), pb1 = GameUnits.WorldToPixel(PitY1 * GameUnits.Voxel);

		// dirt tops per pixel (pixels are 15 uu, voxels 30 uu)
		// the ground per pixel: the base world's landscape where there is one (with the flat
		// base floor everywhere, on hills Velocity.B said ~17 m of water where 1 m stood and the game threw spikes)
		var top = new double[n];
		var land = new bool[n];   // ground from the landscape, not dirt: gets no dirt lift
		var landscape = Dirt.Landscape;
		for (int py = 0; py < s; py++)
		for (int px = 0; px < s; px++)
		{
			int i = py * s + px;
			top[i] = flat;
			if (landscape?.HeightAtUnreal(GameUnits.PixelToWorld(px), GameUnits.PixelToWorld(py)) is double h)
			{
				double g = Superflat ? h : Math.Max(h, GameUnits.DefaultSurfaceZ);
				if (Superflat || h > GameUnits.DefaultSurfaceZ) { top[i] = GameUnits.Capture(g); land[i] = true; }
			}
		}
		double dirtAt(int i, double z) { if (z > top[i] + 0.01) land[i] = false; return Math.Max(top[i], z); }
		foreach (var a in Dirt.Areas)
		{
			int px0 = (int)Math.Ceiling(GameUnits.WorldToPixel(a.X0 * GameUnits.Voxel));
			int px1 = (int)Math.Floor(GameUnits.WorldToPixel((a.X1 + 1) * GameUnits.Voxel));
			int py0 = (int)Math.Ceiling(GameUnits.WorldToPixel(a.Y0 * GameUnits.Voxel));
			int py1 = (int)Math.Floor(GameUnits.WorldToPixel((a.Y1 + 1) * GameUnits.Voxel));
			for (int py = Math.Max(py0, 0); py <= Math.Min(py1, s - 1); py++)
			for (int px = Math.Max(px0, 0); px <= Math.Min(px1, s - 1); px++)
			{
				int vx = (int)Math.Floor(GameUnits.PixelToWorld(px) / GameUnits.Voxel);
				int vy = (int)Math.Floor(GameUnits.PixelToWorld(py) / GameUnits.Voxel);
				vx = Math.Clamp(vx, a.X0, a.X1); vy = Math.Clamp(vy, a.Y0, a.Y1);
				top[py * s + px] = dirtAt(py * s + px, GameUnits.Capture(Dirt.SurfaceUu(vx, vy)));
			}
		}
		foreach (var tube in DirtAreas.StrokesOf(AllSpheres()))
		{   // the stroke tube's top (the same tube the voxel dirt has)
			int px0 = (int)Math.Floor(GameUnits.WorldToPixel(tube.Min(q => q.X - q.R) * GameUnits.Voxel));
			int px1 = (int)Math.Ceiling(GameUnits.WorldToPixel(tube.Max(q => q.X + q.R) * GameUnits.Voxel));
			int py0 = (int)Math.Floor(GameUnits.WorldToPixel(tube.Min(q => q.Y - q.R) * GameUnits.Voxel));
			int py1 = (int)Math.Ceiling(GameUnits.WorldToPixel(tube.Max(q => q.Y + q.R) * GameUnits.Voxel));
			for (int py = Math.Max(py0, 0); py <= Math.Min(py1, s - 1); py++)
			for (int px = Math.Max(px0, 0); px <= Math.Min(px1, s - 1); px++)
			{
				double tv = DirtAreas.StrokeTop(tube, GameUnits.PixelToWorld(px) / GameUnits.Voxel, GameUnits.PixelToWorld(py) / GameUnits.Voxel);
				if (double.IsNaN(tv)) continue;
				double tz = GameUnits.VoxelToWorldZ(tv);
				top[py * s + px] = dirtAt(py * s + px, GameUnits.Capture(tz));
			}
		}

		// the true ground at the start (the water sloshed when the level started, because these images
		// knew neither the walls nor the dirt lift): dirt where the game builds it (DirtLift higher than the editor draws it),
		// and the tops of water-blocking building pieces that stand on the ground (hanging ones, a lintel, stay open below)
		double lift = GameUnits.DirtLift * GameUnits.Voxel;
		for (int k = 0; k < n; k++) if (!land[k] && (!Superflat || top[k] > flat + 0.01)) top[k] += lift;
		var under = (double[])top.Clone();   // the ground without building pieces
		// the standing water's surface (uu) over each pixel, NaN where dry
		double[] levelPx = null;
		if (Water != null && Water.Bodies.Count > 0)
		{
			var grid = Water.LevelGrid();
			levelPx = new double[n];
			for (int py = 0; py < s; py++)
			for (int px = 0; px < s; px++)
				levelPx[py * s + px] = WaterLayer.LevelIn(grid, px - 512, py - 512);   // pixel p = water cell p - 512 (15 cm, feature 10)
		}
		// pixels of Pool water: wet wherever the pixel's centre is clear of pieces, also at turned or off-grid
		// walls (no partly-covered dry pixels, no margin): a 45° basin keeps its water up to the wall, with slight ripples
		var poolPx = new bool[n];
		if (levelPx != null)
			foreach (var b in Water.Bodies.Where(b => b.Pool))
				for (int cy = Math.Max(b.Y0, -512); cy <= Math.Min(b.Y1, s - 513); cy++)
				for (int cx = Math.Max(b.X0, -512); cx <= Math.Min(b.X1, s - 513); cx++)
				{
					int i = (cy + 512) * s + cx + 512;
					if (Math.Abs(levelPx[i] - b.Level) < 0.01) poolPx[i] = true;
				}
		// a piece only "hangs" (water passes below, a lintel) when its bottom is above the standing water around it; one
		// reaching down into that water is solid ground to its top, as the game sees it
		var pieceTop = new double[n];        // highest top of a water-holding piece over each pixel, also where it hangs
		Array.Fill(pieceTop, double.MinValue);
		if (Objects != null)
			foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater).OrderBy(Bottom))
				RasterTop(o, top, s, pieceTop: pieceTop, levelPx: levelPx);   // bottom first: a wall on a floor stands on that floor, it does not hang
		if (pakFloor != null)   // pak models that hold water: their real shape is the ground, a basin in them stays open
			for (int i = 0; i < n; i++)
				if (!float.IsNegativeInfinity(pakFloor[i]))
				{
					double z = GameUnits.Capture(pakFloor[i]);
					top[i] = Math.Max(top[i], z); pieceTop[i] = Math.Max(pieceTop[i], z);
				}
		// pieces off the water grid: only the pixels they partly cover stay dry (pieces on the grid: the water touches their faces)
		var partialTop = new double[n];   // pixels partly under an off-grid piece in 90° steps
		Array.Fill(partialTop, double.MinValue);
		if (Objects != null)
		{
			var scratch = (double[])top.Clone();
			foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Mesh && o.BlocksWater && !OnPixelGrid(o)).OrderBy(Bottom))
			{
				// off the grid (as close as possible, at any angle): no margin, only the pixels the
				// piece partly covers stay dry. Each side grows by a half pixel's reach along that side's normal (7.5 uu at
				// 90° steps, up to 10.6 at 45°), so a pixel square touching the piece has its centre inside the grown piece.
				var (ax, ay, _) = o.UnrealAxes();
				float px = (float)GameUnits.CapturePixel;
				var grown = o.Clone();
				grown.Size = new Vector3(o.Size.X + px * (Math.Abs(ax.X) + Math.Abs(ax.Y)) - 0.1f,
										 o.Size.Y + px * (Math.Abs(ay.X) + Math.Abs(ay.Y)) - 0.1f, o.Size.Z);
				RasterTop(grown, scratch, s, pieceTop: partialTop, levelPx: levelPx);
			}
		}
		// water blockers keep water out per image pixel (a per-voxel check left a dry 15 cm strip in front of
		// walls whose face cut through a voxel)
		var blockTop = (double[])top.Clone();
		if (Objects != null)
			foreach (var o in Objects.Where(o => o.PrefabId == "water_blocker"))
				RasterTop(o, blockTop, s, hanging: true);

		bool usePit = UsePit;   // (a scan of all objects: once, not per pixel)
		for (int py = 0; py < s; py++)
		for (int px = 0; px < s; px++)
		{
			int i = py * s + px;
			// the editor's drawing (_keep) needs only the standing water: dry pixels are skipped (most of the map)
			if (_keep && (levelPx == null || double.IsNaN(levelPx[i]))) { ground[i] = (float)(GameUnits.GroundBase - top[i]); continue; }
			bool wet = usePit && px >= pa0 + 1 && px <= pb0 - 1 && py >= pa1 + 1 && py <= pb1 - 1;
			double g = wet ? floor : top[i];
			double depth = wet ? PitDepth : 0;
			if (!wet && levelPx != null)   // standing water (format confirmed in game: Height = ground + depth + 9, Velocity.B = depth)
			{
				double level = levelPx[i];
				depth = double.IsNaN(level) ? 0 : Math.Max(0, GameUnits.Capture(level) - g);   // to the same surface, over the true ground
				if (depth > 0 && blockTop[i] >= GameUnits.Capture(level)) depth = 0;   // inside a water blocker
				// (the 30 cm strip along turned pieces is gone: partly covered pixels only, at any angle)
				// no water under or inside a piece that reaches over the
				// surface. The export counted such a piece as hanging (water below it), but the game's water has one height
				// per pixel: it put that water on the piece's top, and it poured down and stirred up the lake.
				if (depth > 0 && pieceTop[i] >= GameUnits.Capture(level)) depth = 0;
				if (depth > 0 && !poolPx[i] && partialTop[i] >= GameUnits.Capture(level)) depth = 0;   // partly under an off-grid wall
			}
			ground[i] = (float)(GameUnits.GroundBase - g);
			// dry: the start surface is the ground, except on the landscape: there it starts 1 m below it (where
			// our hill height was a little above the game's own terrain, the game made a thin film of water on every
			// slope and it spiked all over the map; the old flat floor was always below the hills)
			height[i] = (float)(depth > 0 ? g + depth + 9 : land[i] && top[i] <= under[i] + 1 ? g - LandDrop : g);
			vr[i] = 0.5f; vg[i] = 0.5f; vb[i] = (float)Math.Max(depth, 0);
		}
		if (_keep)
		{
			_keptDepth = (float[])vb.Clone(); _keptGround = new double[n];
			for (int i = 0; i < n; i++) _keptGround[i] = GameUnits.GroundBase - ground[i] - 1741.0;   // back to world uu
			if (usePit)
				for (int py = (int)pa1; py <= (int)pb1 + 1; py++)
				for (int px = (int)pa0; px <= (int)pb0 + 1; px++)
					if (px >= 0 && py >= 0 && px < s && py < s) _keptDepth[py * s + px] = 0;
			return;
		}
		// the game rasterizes walls a little differently (its own pixel grid). Wherever we wrote a wall top
		// as the start Height but the game sees floor, it spawned a column of water as high as the wall: water outside the
		// house and splashes along the inner wall faces. So a pixel under a piece starts at the surface of the water next to
		// it (or at the bare ground when it touches no water): whether the game sees wall or floor there, nothing spills.
		var start = (float[])height.Clone();
		const int reach = 3;
		for (int py = 0; py < s; py++)
		for (int px = 0; px < s; px++)
		{
			int i = py * s + px;
			if (top[i] <= under[i] + 1 || vb[i] > 0) continue;
			// the water's side of the wall (nearer to a wet pixel than to open dry ground) starts at the water surface
			double surface = double.NaN;
			int wetDist = int.MaxValue, dryDist = int.MaxValue;
			for (int dy = -reach; dy <= reach; dy++)
			for (int dx = -reach; dx <= reach; dx++)
			{
				int qx = px + dx, qy = py + dy;
				if (qx < 0 || qy < 0 || qx >= s || qy >= s) continue;
				int q = qy * s + qx, d = Math.Max(Math.Abs(dx), Math.Abs(dy));
				if (vb[q] > 0) { wetDist = Math.Min(wetDist, d); if (!(start[q] <= surface)) surface = start[q]; }   // also water on a floor piece
				else if (top[q] <= under[q] + 1 || top[q] < top[i] - 30) dryDist = Math.Min(dryDist, d);              // open ground, or a lower floor
			}
			height[i] = (float)(double.IsNaN(surface) || wetDist > dryDist ? under[i] - (land[i] ? LandDrop : 0) : Math.Min(surface, top[i]));
		}
		ExrWriter.Write(prefix + "_Ground.exr", ground, ground, ground, zero);
		ExrWriter.Write(prefix + "_Height.exr", height, height, height, zero);
		ExrWriter.Write(prefix + "_Velocity.exr", vr, vg, vb, zero);
	}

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

		// player start: where the user placed it, else on the first dirt area, else at the world centre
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

		// vehicle spawn: next to the player start on free ground (the template's fixed spot can end up inside dirt, and its
		// fixed height left the truck in the air), 20 uu above the ground like on the prototype's concrete slab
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

		if (UsePit) actors.Add(MeasureArea(measureTemplate));
		int goalNo = 1;
		foreach (var g in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Goal))
			actors.Add(GoalArea(measureTemplate.DeepClone(), g, goalNo++));
		int n = 0;
		foreach (var o in Objects.Where(o => DrainSimMapEditor.Objects.Slabs.IsSlabbed(o.PrefabId)))
			foreach (var sa in SlabActors(o, $"Editor_{o.PrefabId}_{n++}")) actors.Add(sa);
		foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Mesh && !DrainSimMapEditor.Objects.Slabs.IsSlabbed(o.PrefabId)))
		{
			if (o.PrefabId == DrainSimMapEditor.Objects.CrumblingWall.Id && DrainSimMapEditor.Objects.CrumblingWall.Hollow(o.Size))
			{
				foreach (var part in CrumblingActors(o, $"Editor_{o.PrefabId}_{n++}")) actors.Add(part);
				continue;
			}
			actors.Add(MeshActor(o, $"Editor_{o.PrefabId}_{n++}"));
			if (o.PrefabId == "ladder")
				foreach (var core in LadderCores(o))
					if (GameActor(core, $"Editor_ladder_core_{n++}") is JsonObject cb) actors.Add(cb);
		}
		foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Game))
		{
			if (o.PrefabId == "climb_rungs")
			{   // dirt balls in the voxel world (RungSpheres), with a blocker core in each
				foreach (var core in LadderCores(o))
					if (GameActor(core, $"Editor_rung_core_{n++}") is JsonObject rc) actors.Add(rc);
				continue;
			}
			if (o.PrefabId == DrainSimMapEditor.Objects.Snowman.Id)
			{
				foreach (var sa in SnowmanActors(o, $"Editor_snowman_{n++}", data)) actors.Add(sa);
				continue;
			}
			if (o.PrefabId == "water_sink")
			{   // one round drain per circle inside the box (the game's patch is round)
				var (dx, dy, _) = o.UnrealAxes();
				foreach (var (at, d) in DrainSimMapEditor.Objects.Slabs.DrainCircles(o.Size))
				{
					var c = o.Clone();
					c.Size = new Vector3(d, d, o.Size.Z);
					c.Position = o.Position + dx * at.X + dy * at.Y;
					if (GameActor(c, $"Editor_water_sink_{n++}") is JsonObject da) actors.Add(da);
				}
				continue;
			}
			if (GameActor(o, $"Editor_{o.PrefabId}_{n++}") is JsonObject ga)
			{
				actors.Add(ga);
				if (BoxCorners) foreach (var post in CornerPosts(o, n)) actors.Add(post);
			}
			bool withCover = !(o.Settings != null && o.Settings.TryGetValue("Cover", out var cv) && cv == 0);   // Cover 0: no grate (flicker check)
			if (withCover && o.Prefab?.Template is "clogged_drain" or "mud_drain_2" or "dig_spot" && o.PrefabId != "dig_spot" && DrainSimMapEditor.Objects.Prefabs.Get("grate_cover") is { } gc)
			{   // the game's mud and dig drains are only effects: a grate (the game's mesh) under them so they look like a drain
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
		// models from the user's paks: the pak's own mesh at the object's pivot (its origin), the pak listed in MountedPaks
		// (by file name; the game looks for it beside the scene JSON, Export copies it there)
		UsedPaks.Clear();
		foreach (var o in Objects.Where(o => o.Prefab?.Kind == PrefabKind.Pak))
		{
			var pak = DrainSimMapEditor.Paks.PakLibrary.Usable(o.PrefabId);
			if (pak == null) continue;   // pak missing: left out (the Finish window says so)
			var (_, model) = DrainSimMapEditor.Paks.PakLibrary.Find(o.PrefabId);
			actors.Add(OwnMeshActor(o, model.GamePath, $"Editor_pak_{n++}"));
			if (!UsedPaks.Contains(pak)) UsedPaks.Add(pak);
		}
		data["MountedPaks"] = new JsonArray(UsedPaks.Select(p => (JsonNode)p.FileName).ToArray());
		File.WriteAllText(path, data.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
	}

	/// <summary>The paks the last WriteJson listed in MountedPaks.</summary>
	public readonly System.Collections.Generic.List<DrainSimMapEditor.Paks.PakInfo> UsedPaks = new();

	/// <summary>A pak's or the game's plain model: StaticMeshActor of its mesh with its own materials; scale = placed size / the mesh's size.</summary>
	internal static JsonObject OwnMeshActor(Objects.PlacedObject o, string gamePath, string name)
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
		foreach (var (h, across, width) in DrainSimMapEditor.Objects.ObjectLayer.RungLayout(o.Size.Y, o.Size.Z))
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
		float r = DrainSimMapEditor.Objects.Prefabs.ClimbBallR;
		foreach (var (across, top) in DrainSimMapEditor.Objects.ObjectLayer.LadderBalls(o.Size.Z))
		{
			var c = centre + ax * across + ay * (o.Size.Y / 2 + DrainSimMapEditor.Objects.Prefabs.ClimbOut - r) + az * (-o.Size.Z / 2 + top - r);
			yield return new DirtAreas.Sphere(c.X / GameUnits.Voxel, c.Y / GameUnits.Voxel, GameUnits.WorldZToVoxel(c.Z), r / GameUnits.Voxel);
		}
	}

	/// <summary>Ladder: a dirt blocker cube (70 cm, corners poke out) in the core of each ball (inside the dirt, so the surface stays climbable;
	/// the shovel stops at the core, which stays as a foothold).</summary>
	public static System.Collections.Generic.IEnumerable<PlacedObject> LadderCores(PlacedObject o) =>
		BallCores(o.PrefabId == "ladder" ? LadderSpheres(o) : RungSpheres(o), o);

	/// <summary>A dirt blocker cube in the core of each ball (the first one doubled, turned 45°: it can be dug from the ground).</summary>
	static System.Collections.Generic.IEnumerable<PlacedObject> BallCores(System.Collections.Generic.IEnumerable<DirtAreas.Sphere> balls, PlacedObject o)
	{
		float c = DrainSimMapEditor.Objects.Prefabs.ClimbCore;
		bool first = true;
		foreach (var sp in balls)
		{
			var centre = new Vector3((float)(sp.X * GameUnits.Voxel), (float)(sp.Y * GameUnits.Voxel), (float)(GameUnits.Z0 + sp.Z * GameUnits.Voxel));
			foreach (float turn in first ? new[] { 0f, 45f } : new[] { 0f })
			{
				var b = PlacedObject.Create(DrainSimMapEditor.Objects.Prefabs.Get("dirt_blocker"), Vector3.Zero);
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
	System.Collections.Generic.List<DirtAreas.Sphere> AllSpheres() =>
		Dirt.Spheres.Concat(Objects?.Where(o => o.PrefabId == "climb_rungs").SelectMany(RungSpheres) ?? Enumerable.Empty<DirtAreas.Sphere>())
			.Concat(Objects?.Where(o => o.PrefabId == "storm_drain_dirt" && !Dug(o)).Select(StormDirt) ?? Enumerable.Empty<DirtAreas.Sphere>())
					.Concat(Objects?.Where(o => o.PrefabId == "ladder").SelectMany(LadderSpheres) ?? Enumerable.Empty<DirtAreas.Sphere>()).ToList();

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
	JsonNode GoalArea(JsonNode m, Objects.PlacedObject g, int number)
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
	internal static double HighestWater(PlacedObject g, System.Collections.Generic.IEnumerable<WaterLayer.Body> bodies)
	{
		double r = Math.Min(g.Size.X, g.Size.Y) / 2, u = WaterLayer.CellUu;
		return bodies.Where(b => b.X1 * u >= g.Position.X - r && b.X0 * u <= g.Position.X + r && b.Y1 * u >= g.Position.Y - r && b.Y0 * u <= g.Position.Y + r)
			.Select(b => b.Level).DefaultIfEmpty(0).Max();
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

	/// <summary>Raise the capture ground to a building piece's top face where the piece stands on the ground there.</summary>
	static double Bottom(PlacedObject o)
	{
		var (ax, ay, az) = o.UnrealAxes();
		return o.Position.Z - Math.Abs(az.Z) * o.Size.Z / 2 - Math.Abs(ax.Z) * o.Size.X / 2 - Math.Abs(ay.Z) * o.Size.Y / 2;
	}

	/// <summary>About 3 m: how far around a piece the standing water counts when deciding whether it hangs above it.</summary>
	const int NearDeepPx = 20;

	/// <summary>Upright, turned in 90° steps, every edge on the water pixels' edges (multiples of 15 uu, within 1 uu).</summary>
	static bool OnPixelGrid(PlacedObject o)
	{
		if (Math.Abs(o.Pitch) > 0.01f || Math.Abs(o.Roll) > 0.01f || Math.Abs(Mathf.Wrap(o.Yaw, -45, 45)) > 0.01f) return false;
		bool swap = Mathf.PosMod(Mathf.RoundToInt(o.Yaw / 90f), 2) == 1;
		double sx = swap ? o.Size.Y : o.Size.X, sy = swap ? o.Size.X : o.Size.Y, g = GameUnits.CapturePixel;
		double cx = o.Position.X, cy = o.Position.Y;   // building pieces pivot at their centre
		bool On(double v) => Math.Abs(v - Math.Round(v / g) * g) < 1;
		return On(cx - sx / 2) && On(cx + sx / 2) && On(cy - sy / 2) && On(cy + sy / 2);
	}

	const double LandDrop = 100;   // uu: dry landscape pixels start this far below our hill height

	static void RasterTop(PlacedObject o, double[] top, int s, bool hanging = false, double[] pieceTop = null, double[] levelPx = null)
	{
		var (ax, ay, az) = o.UnrealAxes();
		float hx = o.Size.X / 2, hy = o.Size.Y / 2, hz = o.Size.Z / 2;
		var c = o.Position;
		double det = ax.X * ay.Y - ay.X * ax.Y;
		if (Math.Abs(det) < 0.2) return;   // lying on its side: skip
		double bottom = c.Z - Math.Abs(az.Z) * hz - Math.Abs(ax.Z) * hx - Math.Abs(ay.Z) * hy;
		double r = Math.Sqrt(hx * hx + hy * hy) + hz;
		int p0x = Math.Max(0, (int)Math.Floor(GameUnits.WorldToPixel(c.X - r))), p1x = Math.Min(s - 1, (int)Math.Ceiling(GameUnits.WorldToPixel(c.X + r)));
		int p0y = Math.Max(0, (int)Math.Floor(GameUnits.WorldToPixel(c.Y - r))), p1y = Math.Min(s - 1, (int)Math.Ceiling(GameUnits.WorldToPixel(c.Y + r)));
		double solidBelow = double.MinValue;   // the highest standing water around the piece (its own pixels are often dry)
		if (levelPx != null)
			for (int py = Math.Max(0, p0y - NearDeepPx); py <= Math.Min(s - 1, p1y + NearDeepPx); py++)
			for (int px = Math.Max(0, p0x - NearDeepPx); px <= Math.Min(s - 1, p1x + NearDeepPx); px++)
				if (levelPx[py * s + px] > solidBelow) solidBelow = levelPx[py * s + px];
		for (int py = p0y; py <= p1y; py++)
		for (int px = p0x; px <= p1x; px++)
		{
			double dx = GameUnits.PixelToWorld(px) - c.X, dy = GameUnits.PixelToWorld(py) - c.Y;
			double lx = (dx * ay.Y - dy * ay.X) / det, ly = (ax.X * dy - ax.Y * dx) / det;
			if (Math.Abs(lx) > hx || Math.Abs(ly) > hy) continue;
			int i = py * s + px;
			double groundZ = top[i] - GameUnits.Capture(0);
			double z = c.Z + ax.Z * lx + ay.Z * ly + az.Z * hz;
			if (pieceTop != null) pieceTop[i] = Math.Max(pieceTop[i], GameUnits.Capture(z));
			if (!hanging && bottom > groundZ + 30 && bottom > solidBelow) continue;   // hangs above the ground and the water: water passes below
			top[i] = Math.Max(top[i], GameUnits.Capture(z));
		}
	}

	/// <summary>Deepest standing water (uu) inside a goal area's footprint (sampled every voxel column).</summary>
	public double StartDepth(Objects.PlacedObject g)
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

	/// <summary>`--box-corners` on an export: four 1.5 cm posts on the vertical edges of each game object's editor box (black,
	/// no collision, hidden from the water), to compare the editor's box with the game's own model in play and in the
	/// game's level editor. Dev aid for the model review (2026-12-12), off by default.</summary>
	public static bool BoxCorners;

	static System.Collections.Generic.IEnumerable<JsonObject> CornerPosts(Objects.PlacedObject o, int n)
	{
		const double T = 1.5;
		var (ax, ay, az) = o.UnrealAxes();
		var c = o.Position + o.TurnedOffset();
		// the box's vertical extent in the world (for tilted objects too), its corners in the ground plane
		double halfZ = Math.Abs(az.Z) * o.Size.Z / 2 + Math.Abs(ax.Z) * o.Size.X / 2 + Math.Abs(ay.Z) * o.Size.Y / 2;
		string black = DrainSimMapEditor.Objects.Prefabs.Material("black").Path;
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
	internal static JsonObject GameActor(Objects.PlacedObject o, string name)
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
		if (p.Shape == DrainSimMapEditor.Objects.PrefabShape.Zone)   // the game's boxes are centred on the actor: put the actor at the drawn box centre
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
	static System.Collections.Generic.IEnumerable<JsonObject> SlabActors(Objects.PlacedObject o, string name)
	{
		var (ax, ay, az) = o.UnrealAxes();
		string mat = DrainSimMapEditor.Objects.Prefabs.Material(o.Prefab.Kind == PrefabKind.Mesh ? o.Material : "concrete").Path;
		int k = 0;
		foreach (var sl in DrainSimMapEditor.Objects.Slabs.Of(o.PrefabId, o.Size))
		{
			var c = o.Position + ax * sl.Centre.X + ay * sl.Centre.Y + az * sl.Centre.Z;
			Vector3 W(Vector3 v) => ax * v.X + ay * v.Y + az * v.Z;
			var a = Cube($"{name}_{k++}", c.X, c.Y, c.Z, sl.Size.X, sl.Size.Y, sl.Size.Z, mat);
			var q = DrainSimMapEditor.Objects.Slabs.Quat(W(sl.X), W(sl.Y), W(sl.Z));
			a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
			yield return a;   // Cube() already tags FluxHide
		}
	}

	/// <summary>A crumbling dam wall: its shell (tagged for the breach) and the loose rocks in it, in the rocks' own material. They have the settings of a
	/// Workshop map's falling bricks (the player and the water pass through them), but tumble more freely.</summary>
	internal static System.Collections.Generic.IEnumerable<JsonObject> CrumblingActors(Objects.PlacedObject o, string name)
	{
		var (ax, ay, az) = o.UnrealAxes();
		Vector3 W(Vector3 v) => ax * v.X + ay * v.Y + az * v.Z;
		int k = 0;
		foreach (var sl in DrainSimMapEditor.Objects.CrumblingWall.Shell(o.Size))
		{
			var part = o.Clone(); part.Size = sl.Size; part.Position = o.Position + W(sl.Centre);
			var a = MeshActor(part, $"{name}{DrainSimMapEditor.Objects.CrumblingWall.ShellName}{k++}");
			var q = DrainSimMapEditor.Objects.Slabs.Quat(W(sl.X), W(sl.Y), W(sl.Z));   // the shelves lean
			a["Transform"]!["rotation"] = new JsonObject { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w };
			yield return a;
		}
		k = 0;
		foreach (var sl in DrainSimMapEditor.Objects.CrumblingWall.Blocks(o.Size, DrainSimMapEditor.Objects.CrumblingWall.Seed(o)))
		{
			// a rock that fills the block's box, every second one turned round
			var rock = DrainSimMapEditor.Objects.CrumblingWall.RockFor(sl.Size, k * 5 + k / 3); float way = k % 2 == 0 ? 1 : -1;
			Vector3 rx = W(sl.X) * way, ry = W(sl.Y) * way, rz = W(sl.Z), s = sl.Size / rock.Size;
			var c = o.Position + W(sl.Centre) - rx * (rock.Centre.X * s.X) - ry * (rock.Centre.Y * s.Y) - rz * (rock.Centre.Z * s.Z);
			var a = Cube($"{name}{DrainSimMapEditor.Objects.CrumblingWall.BlockName}{k++}", c.X, c.Y, c.Z, s.X * 100, s.Y * 100, s.Z * 100, DrainSimMapEditor.Objects.Prefabs.Material("rock").Path);
			var q = DrainSimMapEditor.Objects.Slabs.Quat(rx, ry, rz);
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
	static System.Collections.Generic.IEnumerable<JsonObject> SnowmanActors(Objects.PlacedObject o, string name, JsonObject data)
	{
		var (ax, ay, az) = o.UnrealAxes();
		Vector3 W(Vector3 v) => ax * v.X + ay * v.Y + az * v.Z;
		const string Basic = "/Script/Engine.StaticMesh'/Game/QuietRuntimeEditor/UserContent/BasicAssets/";
		int k = 0;
		foreach (var sp in DrainSimMapEditor.Objects.Snowman.Of(o.Size))
		{
			var c = o.Position + W(sp.Centre);
			var q = DrainSimMapEditor.Objects.Slabs.Quat(W(sp.X), W(sp.Y), W(sp.Z));
			JsonObject a;
			if (sp.Shape == DrainSimMapEditor.Objects.Snowman.Shape.Shovel)
			{   // the game's shovel at its own scale (its box 20 x 6 x 134), keeping its own material
				a = Cube($"{name}_shovel", c.X, c.Y, c.Z, 100, 100, 100, "");
				a["Transform"]!["scale3D"] = Vec(sp.Size.X / 20, sp.Size.Y / 6, sp.Size.Z / 134);
				var ct = a["ComponentsTree"]!.AsObject();
				ct["StaticMesh"] = DrainSimMapEditor.Objects.Snowman.ShovelMesh;
				ct.Remove("Materials");
			}
			else
			{
				a = Cube($"{name}_{k++}", c.X, c.Y, c.Z, sp.Size.X, sp.Size.Y, sp.Size.Z, "");
				var ct = a["ComponentsTree"]!.AsObject();
				ct["StaticMesh"] = Basic + sp.Shape switch
				{
					DrainSimMapEditor.Objects.Snowman.Shape.Sphere => "SM_Sphere.SM_sphere'",
					DrainSimMapEditor.Objects.Snowman.Shape.Cylinder => "SM_Cylinder.SM_Cylinder'",
					DrainSimMapEditor.Objects.Snowman.Shape.Cone => "SM_Cone.SM_Cone'",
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
	internal static JsonObject MeshActor(Objects.PlacedObject o, string name)
	{
		var p = o.Prefab;
		var a = Cube(name, o.Position.X, o.Position.Y, o.Position.Z, o.Size.X, o.Size.Y, o.Size.Z, DrainSimMapEditor.Objects.Prefabs.Material(o.Material).Path);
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
