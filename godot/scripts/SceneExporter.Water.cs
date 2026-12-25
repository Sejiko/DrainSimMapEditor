using System;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The water simulation's start pictures: ground, height and depth per 15 cm pixel.</summary>
public partial class SceneExporter
{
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
		var pakFloor = Paks.PakFloor.Of(Objects);
		if (Water != null) Water.Floor = pakFloor;
		int s = GameUnits.CaptureSize, n = s * s;
		var ground = new float[n]; var height = new float[n];
		var vr = new float[n]; var vg = new float[n]; var vb = new float[n]; var zero = new float[n];
		double flat = GameUnits.Capture(Superflat ? GameUnits.BaseFloorZ : GameUnits.DefaultSurfaceZ);
		double floor = GameUnits.Capture(PitFloorZ);
		double pa0 = GameUnits.WorldToPixel(PitX0 * GameUnits.Voxel), pa1 = GameUnits.WorldToPixel(PitY0 * GameUnits.Voxel);
		double pb0 = GameUnits.WorldToPixel(PitX1 * GameUnits.Voxel), pb1 = GameUnits.WorldToPixel(PitY1 * GameUnits.Voxel);

		var land = new bool[n];   // ground from the landscape, not dirt: gets no dirt lift
		var top = GroundTops(s, flat, land);
		var under = (double[])top.Clone();   // the ground without building pieces
		var levelPx = WaterLevels(s);
		var poolPx = PoolPixels(s, levelPx);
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
		var partialTop = PartlyCovered(s, top, levelPx);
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
			KeepForDrawing(s, ground, vb, usePit, (int)pa0, (int)pa1, (int)pb0, (int)pb1);
			return;
		}
		StartUnderPieces(s, height, vb, top, under, land);
		ExrWriter.Write(prefix + "_Ground.exr", ground, ground, ground, zero);
		ExrWriter.Write(prefix + "_Height.exr", height, height, height, zero);
		ExrWriter.Write(prefix + "_Velocity.exr", vr, vg, vb, zero);
	}

	/// <summary>The ground per pixel: the base world, the dirt on it, and the lift the game builds dirt with. `land` marks the
	/// pixels that stay the landscape's.</summary>
	double[] GroundTops(int s, double flat, bool[] land)
	{
		// dirt tops per pixel (pixels are 15 uu, voxels 30 uu)
		// the ground per pixel: the base world's landscape where there is one (with the flat
		// base floor everywhere, on hills Velocity.B said ~17 m of water where 1 m stood and the game threw spikes)
		var top = new double[s * s];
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
		for (int k = 0; k < top.Length; k++) if (!land[k] && (!Superflat || top[k] > flat + 0.01)) top[k] += lift;
		return top;
	}

	/// <summary>The standing water's surface (uu) over each pixel, NaN where dry; null without water.</summary>
	double[] WaterLevels(int s)
	{
		if (Water == null || Water.Bodies.Count == 0) return null;
		var grid = Water.LevelGrid();
		var levelPx = new double[s * s];
		for (int py = 0; py < s; py++)
		for (int px = 0; px < s; px++)
			levelPx[py * s + px] = WaterLayer.LevelIn(grid, px - 512, py - 512);   // pixel p = water cell p - 512 (15 cm, feature 10)
		return levelPx;
	}

	/// <summary>Pixels of Pool water: wet wherever the pixel's centre is clear of pieces, also at turned or off-grid
	/// walls (no partly-covered dry pixels, no margin): a 45° basin keeps its water up to the wall, with slight ripples.</summary>
	bool[] PoolPixels(int s, double[] levelPx)
	{
		var poolPx = new bool[s * s];
		if (levelPx != null)
			foreach (var b in Water.Bodies.Where(b => b.Pool))
				for (int cy = Math.Max(b.Y0, -512); cy <= Math.Min(b.Y1, s - 513); cy++)
				for (int cx = Math.Max(b.X0, -512); cx <= Math.Min(b.X1, s - 513); cx++)
				{
					int i = (cy + 512) * s + cx + 512;
					if (Math.Abs(levelPx[i] - b.Level) < 0.01) poolPx[i] = true;
				}
		return poolPx;
	}

	/// <summary>Pieces off the water grid: only the pixels they partly cover stay dry (pieces on the grid: the water touches
	/// their faces). The highest top of such a piece over each pixel.</summary>
	double[] PartlyCovered(int s, double[] top, double[] levelPx)
	{
		var partialTop = new double[s * s];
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
		return partialTop;
	}

	/// <summary>What the editor draws its water from: depth and ground, the hidden pit left out.</summary>
	void KeepForDrawing(int s, float[] ground, float[] depth, bool usePit, int pa0, int pa1, int pb0, int pb1)
	{
		_keptDepth = (float[])depth.Clone(); _keptGround = new double[s * s];
		for (int i = 0; i < _keptGround.Length; i++) _keptGround[i] = GameUnits.GroundBase - ground[i] - 1741.0;   // back to world uu
		if (usePit)
			for (int py = pa1; py <= pb1 + 1; py++)
			for (int px = pa0; px <= pb0 + 1; px++)
				if (px >= 0 && py >= 0 && px < s && py < s) _keptDepth[py * s + px] = 0;
	}

	/// <summary>The game rasterizes walls a little differently (its own pixel grid). Wherever we wrote a wall top
	/// as the start Height but the game sees floor, it spawned a column of water as high as the wall: water outside the
	/// house and splashes along the inner wall faces. So a pixel under a piece starts at the surface of the water next to
	/// it (or at the bare ground when it touches no water): whether the game sees wall or floor there, nothing spills.</summary>
	static void StartUnderPieces(int s, float[] height, float[] vb, double[] top, double[] under, bool[] land)
	{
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
	}

	/// <summary>A piece's lowest point (uu).</summary>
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

	/// <summary>Raise the capture ground to a building piece's top face where the piece stands on the ground there.</summary>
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
}
