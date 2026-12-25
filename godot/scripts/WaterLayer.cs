using System.Linq;
using System;
using System.Collections.Generic;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Standing water: rectangles (voxel columns, like dirt areas) filled up to a water surface. Every column in the rectangle
/// whose surface (ground or dirt) lies below the water surface is wet; depth = surface level - ground. Exported into the
/// EXR files in the format confirmed in game (Height = ground + depth + 9, Velocity.B = depth).
/// </summary>
public partial class WaterLayer : Node3D
{
	/// <summary>Rectangle in 15 cm water cells (inclusive) and the water surface in uu. Cell c spans Unreal 15 c .. 15 (c + 1),
	/// the game's water pixel c + 512 (feature 10; it was 30 cm voxel columns, which ran 15 cm into walls on the water grid).</summary>
	public record struct Body(int X0, int Y0, int X1, int Y1, double Level, bool Pool = false, int Group = 0);
	// Group: the rectangles of one fill share it (> 0): the editor selects, moves and deletes them as one piece of water
	// Pool: placed by the Pool mode (one point, filled to the walls at that height): the export keeps every pixel whose
	// centre is clear of the walls, also at turned walls (slight ripples there; 45° basins must work)

	/// <summary>Size of a water cell (uu): the game's water pixel.</summary>
	public const double CellUu = 15;
	/// <summary>The 30 cm voxel column a water cell lies in (two cells per column).</summary>
	public static int Vox(int c) => c >> 1;
	/// <summary>The water cell under a Godot position.</summary>
	public static Vector2I CellAt(Vector3 godot) => new((int)Math.Floor(godot.X * 100 / CellUu), (int)Math.Floor(godot.Z * 100 / CellUu));
	public static int MinCell => DirtAreas.WaterMinVoxel * 2;
	public static int MaxCell => DirtAreas.WaterMaxVoxel * 2 + 1;
	public static bool Inside(Vector2I c) => c.X >= MinCell && c.X <= MaxCell && c.Y >= MinCell && c.Y <= MaxCell;
	/// <summary>The ground (uu) under a water cell: the dirt surface of its voxel column, or a pak model that holds water.</summary>
	public double Ground(int cx, int cy) => Math.Max(Dirt.WaterGroundUu(cx, cy), FloorAt(Floor, cx, cy));

	/// <summary>The pak models the water stands on (Paks.PakFloor.Of; null: none).</summary>
	public float[] Floor;
	public static double FloorAt(float[] floor, int cx, int cy)
	{
		int s = GameUnits.CaptureSize, x = cx + s / 2, y = cy + s / 2;
		return floor == null || x < 0 || y < 0 || x >= s || y >= s ? double.NegativeInfinity : floor[y * s + x];
	}

	/// <summary>The same ground over another dirt (a copy for a worker thread): a water cell is half a voxel.</summary>
	public Func<int, int, double> GroundOver(DirtAreas dirt)
	{
		var floor = Floor;
		return floor == null ? dirt.WaterGroundUu : (x, y) => Math.Max(dirt.WaterGroundUu(x, y), FloorAt(floor, x, y));
	}

	public readonly List<Body> Bodies = new();
	/// <summary>Goes up whenever the water is drawn again or lifted (every change to Bodies ends in one of them): the aim
	/// answers of the frame are worked out again.</summary>
	public int Version { get; private set; }
	public DirtAreas Dirt;
	MeshInstance3D _preview;
	/// <summary>Tests: a preview area is drawn.</summary>
	public bool PreviewVisible => _preview?.Visible == true;
	StandardMaterial3D _mat, _previewMat;

	public override void _Ready()
	{
		_mat = new StandardMaterial3D
		{
			AlbedoColor = new Color(0.20f, 0.45f, 0.75f, 0.6f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			// PO: stripes / teeth: with both sides drawn the far walls showed through the top in triangle order (and a depth
			// pre-pass left teeth along the top edges). Only the outside faces are drawn now (the mesh winds them outward).
			Roughness = 0.1f, Metallic = 0.1f, CullMode = BaseMaterial3D.CullModeEnum.Back,
		};
		_previewMat = new StandardMaterial3D
		{
			AlbedoColor = new Color(0.35f, 0.7f, 1f, 0.45f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
		};
		_preview = new MeshInstance3D { Name = "WaterPreview", MaterialOverride = _previewMat, Visible = false, Layers = DirtAreas.EditorOnlyLayer };
		AddChild(_preview);
	}

	/// <summary>Played limit: one walled basin of 52.2 x 52.2 m with 50 m of standing
	/// water (about 136,000 m³) was the most that started without spikes; above that the water glitches.</summary>
	public const double VolumeLimitM3 = 136000;

	/// <summary>All standing water in the level (m³): per 30 cm column the highest body over its ground, counted once.</summary>
	public double VolumeM3()
	{
		var grid = LevelGrid();
		int min = MinCell, w = GridWidth;
		double cell = CellUu / 100 * CellUu / 100, sum = 0;
		for (int i = 0; i < grid.Length; i++)
			if (!double.IsNaN(grid[i])) sum += (grid[i] - Ground(min + i % w, min + i / w)) / 100 * cell;
		return sum;
	}

	static int GridWidth => MaxCell - MinCell + 1;

	/// <summary>LevelAt for every column of the build area at once (row-major from MinVoxel; NaN where dry).</summary>
	public double[] LevelGrid()
	{
		int min = MinCell, w = GridWidth;
		var grid = new double[w * w];
		Array.Fill(grid, double.NaN);
		foreach (var b in Bodies)
			for (int y = Math.Max(b.Y0, min); y <= Math.Min(b.Y1, MaxCell); y++)
			for (int x = Math.Max(b.X0, min); x <= Math.Min(b.X1, MaxCell); x++)
			{
				int i = (y - min) * w + x - min;
				if (b.Level > Ground(x, y) && !(grid[i] >= b.Level)) grid[i] = b.Level;
			}
		return grid;
	}

	/// <summary>A column's level from a LevelGrid (NaN when dry or outside the build area).</summary>
	public static double LevelIn(double[] grid, int vx, int vy)
	{
		int min = MinCell, w = GridWidth;
		if (vx < min || vy < min || vx > MaxCell || vy > MaxCell) return double.NaN;
		return grid[(vy - min) * w + vx - min];
	}

	/// <summary>Water depth (uu) in a water cell: the deepest of the bodies covering it; 0 when dry.</summary>
	public double DepthAt(int vx, int vy)
	{
		double depth = 0;
		foreach (var b in Bodies)
			if (vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1)
				depth = Math.Max(depth, b.Level - Ground(vx, vy));
		return depth;
	}

	/// <summary>The water surface (uu) over a water cell: the highest body covering it that is wet there; NaN when dry.</summary>
	public double LevelAt(int vx, int vy)
	{
		double level = double.NaN;
		foreach (var b in Bodies)
			if (vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1 && b.Level > Ground(vx, vy) && !(level >= b.Level))
				level = b.Level;
		return level;
	}

	/// <summary>A body over the rectangle a-b: `depth` over its lowest ground, or up to `top` (uu) when that is higher
	/// (the swept box's top corner: on a slope the water reaches the point the player aims at).</summary>
	public Body MakeBody(Vector2I a, Vector2I b, double depth, double top = double.MinValue)
	{
		int C(int v) => Math.Clamp(v, MinCell, MaxCell);
		var body = new Body(C(Math.Min(a.X, b.X)), C(Math.Min(a.Y, b.Y)), C(Math.Max(a.X, b.X)), C(Math.Max(a.Y, b.Y)), 0);
		return body with { Level = Math.Max(LowestGround(body) + depth, top) };
	}

	/// <summary>The lowest ground (uu) in a body's rectangle (sampled on big ones).</summary>
	public double LowestGround(Body r)
	{
		double low = double.MaxValue;
		int step = Math.Max(1, Math.Max(r.X1 - r.X0, r.Y1 - r.Y0) / 128);
		for (int x = r.X0; ; x = Math.Min(x + step, r.X1))
		{
			for (int y = r.Y0; ; y = Math.Min(y + step, r.Y1))
			{
				low = Math.Min(low, Ground(x, y));
				if (y == r.Y1) break;
			}
			if (x == r.X1) break;
		}
		return low;
	}

	/// <summary>A fresh group id for a new fill.</summary>
	public int NewGroup() => Bodies.Count == 0 ? 1 : Bodies.Max(b => b.Group) + 1;

	/// <summary>All rectangles of the piece of water b belongs to: its group, or (old levels, group 0) the rectangles of its
	/// level that touch it.</summary>
	public List<Body> GroupOf(Body b)
	{
		if (b.Group > 0) return Bodies.Where(o => o.Group == b.Group).ToList();
		var group = new List<Body> { b };
		bool grew = true;
		while (grew)
		{
			grew = false;
			foreach (var o in Bodies)
				if (o.Group == 0 && !group.Contains(o) && Math.Abs(o.Level - b.Level) < 0.01 && group.Any(g => o.X0 <= g.X1 + 1 && g.X0 <= o.X1 + 1 && o.Y0 <= g.Y1 + 1 && g.Y0 <= o.Y1 + 1))
				{ group.Add(o); grew = true; }
		}
		return group;
	}
	/// <summary>A column is under water at this level: inside the given body or any placed body, and its ground lower.</summary>
	bool Wet(int vx, int vy, double level, Body? within)
	{
		if (Ground(vx, vy) >= level) return false;
		if (within is Body w && vx >= w.X0 && vx <= w.X1 && vy >= w.Y0 && vy <= w.Y1) return true;
		foreach (var o in Bodies) if (vx >= o.X0 && vx <= o.X1 && vy >= o.Y0 && vy <= o.Y1 && Math.Abs(o.Level - level) < 1) return true;
		return false;
	}

	/// <summary>The bodies covering a voxel column.</summary>
	public List<Body> BodiesAt(int vx, int vy) => Bodies.FindAll(b => vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1 && b.Level > Ground(vx, vy));
}
