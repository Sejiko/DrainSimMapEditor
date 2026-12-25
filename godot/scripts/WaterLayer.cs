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

	Body? _previewShown;

	/// <summary>The swept box's water; rebuilt only when the box changes (it was rebuilt every frame while sweeping).</summary>
	public void ShowPreview(Body? b)
	{
		_preview.Visible = b.HasValue;
		if (b == _previewShown && b.HasValue) return;
		_previewShown = b;
		if (b.HasValue) _preview.Mesh = (Mesh)BuildMesh(b.Value, 0.05f) ?? new PlaneMesh { Size = Vector2.One * 0.01f };
	}


	MeshInstance3D _pixelMesh, _outlineMesh;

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
	/// <summary>Milliseconds the last pixel rebuild took (the export's water pass runs over the whole map).</summary>
	public double LastPixelMs;

	/// <summary>A copy that only holds the bodies (not in the tree), for the background water pass.</summary>
	public WaterLayer Snapshot(DirtAreas dirt, bool pools = true)
	{
		var w = new WaterLayer { Dirt = dirt, Floor = Floor };
		w.Bodies.AddRange(pools ? Bodies : Bodies.Where(b => !b.Pool));
		return w;
	}

	/// <summary>Set: the work of a pixel rebuild on copies of the level (the dirt, water and objects at the time of the call),
	/// safe to run off the main thread, and what to free once it is done.</summary>
	public Func<(Func<(float[] Depth, double[] Ground)> Work, Action Done)> PixelJob;
	System.Threading.Tasks.Task<(SurfaceTool, SurfaceTool)> _job;
	Action _jobDone;
	int _gen, _jobGen;
	bool _again;
	/// <summary>A background rebuild is running or waiting to be shown.</summary>
	public bool Rebuilding => _job != null;

	/// <summary>Set (the editor): the export's per-pixel water pass (SceneExporter.WaterPixels) without the pools, which
	/// are drawn as simple boxes. The water is drawn from it, so the editor shows the water the game starts with.</summary>
	public Func<(float[] Depth, double[] Ground)> DrawPixels;
	/// <summary>Set: what a pool stands on (uu): its sides go down to it.</summary>
	public Func<List<Body>, double> PoolFloorOf;
	readonly Dictionary<int, (MeshInstance3D Water, MeshInstance3D Rim, int Look)> _poolBoxes = new();
	int _liftKey = int.MinValue;

	static int PoolKeyOf(Body b, int index) => b.Group > 0 ? b.Group : -1 - index;

	/// <summary>Draws the pools again (cheap: a box per rectangle); the rest of the water is untouched.</summary>
	public void RebuildPools()
	{
		_liftKey = int.MinValue;
		if (DrawPixels == null) return;
		var keep = new HashSet<int>();
		// every piece of water as boxes (PO: the editor only draws where the water is; the export's per-pixel pass, which
		// clips it at walls, runs on export and, in the background, when the Esc menu opens). Box water with the exact
		// water shown: that mesh draws it until the next change.
		var groups = Bodies.Select((b, i) => (b, i)).Where(t => t.b.Pool || !_exactShown).GroupBy(t => PoolKeyOf(t.b, t.i));
		foreach (var g in groups)
		{
			var rects = g.Select(t => t.b).ToList();
			double floor = rects[0].Pool ? PoolFloorOf?.Invoke(rects) ?? rects.Min(LowestGround) : BoxFloor(rects);
			var look = new HashCode();
			foreach (var r in rects) look.Add(r);
			look.Add(floor);
			int lookKey = look.ToHashCode();
			if (_poolBoxes.TryGetValue(g.Key, out var had) && had.Look == lookKey)
			{   // unchanged: kept (every water redraw rebuilt every pool)
				had.Water.Position = had.Rim.Position = Vector3.Zero;   // (a level drag moved it)
				keep.Add(g.Key);
				continue;
			}
			if (had.Water != null) { had.Water.QueueFree(); had.Rim.QueueFree(); _poolBoxes.Remove(g.Key); }
			var (mesh, rim) = BuildPoolBox(rects, floor);
			if (mesh == null) continue;
			var wm = new MeshInstance3D { Name = "Pool", Mesh = mesh, MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
			var rm = new MeshInstance3D { Name = "PoolRim", Mesh = rim, Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = RimMat };
			AddChild(wm); AddChild(rm);
			_poolBoxes[g.Key] = (wm, rm, lookKey);
			keep.Add(g.Key);
		}
		foreach (var k in _poolBoxes.Keys.Where(k => !keep.Contains(k)).ToList())
		{ var (w, r, _) = _poolBoxes[k]; w.QueueFree(); r.QueueFree(); _poolBoxes.Remove(k); }
	}

	/// <summary>Box water's floor, measured once per piece (its rectangles): redraws keep it.</summary>
	double BoxFloor(List<Body> rects)
	{
		var h = new HashCode(); foreach (var r in rects) h.Add(r);
		int k = h.ToHashCode();
		if (_boxFloors.TryGetValue(k, out double f)) return f;
		if (_boxFloors.Count > 512) _boxFloors.Clear();
		return _boxFloors[k] = rects.Min(LowestGround);
	}
	readonly Dictionary<int, double> _boxFloors = new();

	static StandardMaterial3D _rimMat;
	static StandardMaterial3D RimMat => _rimMat ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.85f, 0.97f, 1f), CullMode = BaseMaterial3D.CullModeEnum.Disabled };

	/// <summary>A pool as boxes: a flat top per rectangle at the level, straight sides down to its floor where the pool
	/// ends (not between its own rectangles), and a light line along the top's edge (editor only).</summary>
	static (ArrayMesh Water, ArrayMesh Rim) BuildPoolBox(List<Body> rects, double floorUu)
	{
		float v = (float)CellUu / 100, y = (float)(rects[0].Level / 100), fy = (float)(Math.Min(floorUu, rects[0].Level - 1) / 100);
		bool In(int x, int yy) { foreach (var r in rects) if (x >= r.X0 && x <= r.X1 && yy >= r.Y0 && yy <= r.Y1) return true; return false; }
		var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
		var ol = new SurfaceTool(); ol.Begin(Mesh.PrimitiveType.Triangles);
		void Tri(Vector3 p, Vector3 q, Vector3 r, Vector3 n)
		{
			if ((q - p).Cross(r - p).Dot(n) > 0) (q, r) = (r, q);
			st.SetNormal(n); st.AddVertex(p); st.SetNormal(n); st.AddVertex(q); st.SetNormal(n); st.AddVertex(r);
		}
		const float Lw = 0.04f, Up = 0.012f;
		void Side(Vector3 a, Vector3 b, Vector3 n)
		{   // a wall from the top edge a-b down to the floor, and the rim line on the top, inside
			var a2 = a with { Y = fy }; var b2 = b with { Y = fy };
			Tri(a, b, b2, n); Tri(a, b2, a2, n);
			var ua = a with { Y = y + Up }; var ub = b with { Y = y + Up }; var ia = ua - n * Lw; var ib = ub - n * Lw;
			ol.AddVertex(ua); ol.AddVertex(ub); ol.AddVertex(ib); ol.AddVertex(ua); ol.AddVertex(ib); ol.AddVertex(ia);
		}
		foreach (var r in rects)
		{
			float x0 = r.X0 * v, x1 = (r.X1 + 1) * v, z0 = r.Y0 * v, z1 = (r.Y1 + 1) * v;
			Tri(new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), Vector3.Up);
			Tri(new Vector3(x0, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), Vector3.Up);
			// sides: runs of cells along each edge whose outside neighbour is not this pool
			void Edge(bool alongX, int fixedOut, float at, Vector3 n)
			{
				int a = alongX ? r.X0 : r.Y0, e = alongX ? r.X1 : r.Y1, start = int.MinValue;
				for (int k = a; k <= e + 1; k++)
				{
					bool open = k <= e && !(alongX ? In(k, fixedOut) : In(fixedOut, k));
					if (open && start == int.MinValue) start = k;
					if (!open && start != int.MinValue)
					{
						Vector3 p = alongX ? new Vector3(start * v, y, at) : new Vector3(at, y, start * v);
						Vector3 q = alongX ? new Vector3(k * v, y, at) : new Vector3(at, y, k * v);
						Side(p, q, n); start = int.MinValue;
					}
				}
			}
			Edge(true, r.Y0 - 1, z0, Vector3.Forward); Edge(true, r.Y1 + 1, z1, Vector3.Back);
			Edge(false, r.X0 - 1, x0, Vector3.Left); Edge(false, r.X1 + 1, x1, Vector3.Right);
		}
		return (st.Commit(), ol.Commit());
	}

	/// <summary>A pool's level drag: its box moves (LiftTo) instead of being drawn again. False when it has no box.</summary>
	public bool BeginLift(IEnumerable<Body> cells)
	{
		var b = cells.FirstOrDefault();
		int key = PoolKeyOf(b, Bodies.IndexOf(b));
		if (!_poolBoxes.ContainsKey(key)) return false;
		_liftKey = key;
		return true;
	}

	/// <summary>The lifted pool's surface `delta` uu above where it was at BeginLift.</summary>
	public void LiftTo(double delta)
	{
		Version++;
		if (!_poolBoxes.TryGetValue(_liftKey, out var m)) return;
		m.Water.Position = m.Rim.Position = new Vector3(0, (float)(delta / 100), 0);
	}

	/// <summary>Rebuild without stopping the editor: the export's water pass (about 0.4 s on the dam level, over the whole
	/// map) runs on a worker thread and the new water shows when it is done. Releasing the gizmo after moving a floor that
	/// holds water froze the editor for that long ("gizmo lags after using it").</summary>
	public void RebuildSoon() => Rebuild();

	/// <summary>The exact water (the export's per-pixel pass, clipped at wall faces) in the background, shown in place of the
	/// box water when done, until the next change (the Esc menu asks for it).</summary>
	public void ShowExact()
	{
		if (PixelJob == null || !Bodies.Any(b => !b.Pool) || _exactShown) return;
		if (_job != null) { _again = true; return; }
		StartJob();
	}
	bool _exactShown;
	/// <summary>The exact water is on screen (until the next change).</summary>
	public bool ExactShown => _exactShown;
	/// <summary>Pieces of water drawn as boxes (tests).</summary>
	public int BoxCount => _poolBoxes.Count;

	/// <summary>Counters for the tests: background passes started.</summary>
	public int PassesStarted;
	void StartJob()
	{
		PassesStarted++;
		var (work, done) = PixelJob();
		_jobDone = done; _jobGen = _gen;
		_job = System.Threading.Tasks.Task.Run(() => BuildPixelTools(work()));
	}

	public override void _Process(double delta)
	{
		if (_job == null || !_job.IsCompleted) return;
		var job = _job; _job = null;
		_jobDone?.Invoke(); _jobDone = null;
		if (_jobGen != _gen) { if (_again) { _again = false; StartJob(); } return; }   // out of date: again, if still asked for
		if (!job.IsCompletedSuccessfully) { GD.PushError($"water rebuild: {job.Exception?.GetBaseException()}"); _again = false; Rebuild(); return; }
		var (st, ol) = job.Result;
		ShowPixelMeshes(st?.Commit(), ol?.Commit());
		_exactShown = true; _again = false; RebuildPools();   // the box water gives way to it
	}

	public override void _ExitTree()
	{   // the copies are freed here, not left behind when the level closes during a rebuild
		if (_job == null) return;
		try { _job.Wait(); } catch (AggregateException) { }
		_job = null; _jobDone?.Invoke(); _jobDone = null;
	}

	/// <summary>Draws all the water again, now: each piece as boxes over its filled rectangles (no calculation; the exact
	/// water is the export's, see ShowExact).</summary>
	public void Rebuild()
	{
		_gen++; _again = false;   // a background pass still running is out of date now
		Version++;
		if (DrawPixels == null) return;
		_exactShown = false;
		if (_pixelMesh != null) { _pixelMesh.Mesh = null; _outlineMesh.Mesh = null; }
		RebuildPools();
	}

	/// <summary>The exact water, now, on this thread (tests): the export's per-pixel pass.</summary>
	public void RebuildExactNow()
	{
		Rebuild();
		if (!Bodies.Any(b => !b.Pool)) return;
		var t0 = Time.GetTicksUsec();
		var px = DrawPixels();
		var (mesh, outline) = BuildPixelMesh(px);
		LastPixelMs = (Time.GetTicksUsec() - t0) / 1000.0;
		ShowPixelMeshes(mesh, outline);
		_exactShown = true; RebuildPools();
	}

	void ShowPixelMeshes(ArrayMesh mesh, ArrayMesh outline)
	{
		if (_pixelMesh == null) { _pixelMesh = new MeshInstance3D { Name = "WaterPixels", MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off }; AddChild(_pixelMesh); }
		_pixelMesh.Mesh = mesh;
		if (_outlineMesh == null)
		{   // the shape the water was worked out to: a light line around it on the surface, editor only
			_outlineMesh = new MeshInstance3D { Name = "WaterOutline", Layers = DirtAreas.EditorOnlyLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.85f, 0.97f, 1f), CullMode = BaseMaterial3D.CullModeEnum.Disabled } };
			AddChild(_outlineMesh);
		}
		_outlineMesh.Mesh = outline;
	}

	/// <summary>The wet pixels as a mesh: tops in runs along each row (same surface), sides where the neighbour is dry or lower,
	/// down to the ground or that neighbour's surface. Pixel p spans world (p - 512) * 15 .. (p - 511) * 15 uu.</summary>
	static (ArrayMesh Water, ArrayMesh Outline) BuildPixelMesh((float[] Depth, double[] Ground) w)
	{
		var (st, ol) = BuildPixelTools(w);
		return (st?.Commit(), ol?.Commit());
	}

	/// <summary>BuildPixelMesh up to the commit (pure arrays: runs on a worker thread); null where there is nothing.</summary>
	static (SurfaceTool Water, SurfaceTool Outline) BuildPixelTools((float[] Depth, double[] Ground) w)
	{
		var ol = new SurfaceTool();
		ol.Begin(Mesh.PrimitiveType.Triangles);
		int olq = 0;
		const float Lw = 0.04f, Up = 0.012f;   // 4 cm line, 1.2 cm above the surface
		void Edge(Vector3 a, Vector3 b, Vector3 inward)
		{   // a flat strip along an edge of the water's top, inside the water
			a.Y += Up; b.Y += Up;
			var a2 = a + inward * Lw; var b2 = b + inward * Lw;
			ol.AddVertex(a); ol.AddVertex(b); ol.AddVertex(b2); ol.AddVertex(a); ol.AddVertex(b2); ol.AddVertex(a2);
			olq++;
		}
		int s = GameUnits.CaptureSize;
		double px = GameUnits.CapturePixel;
		double Surf(int i) => w.Ground[i] + w.Depth[i];
		bool Wet(int x, int y) => x >= 0 && y >= 0 && x < s && y < s && w.Depth[y * s + x] > 0;
		bool WetSame(int x, int y, double top) => Wet(x, y) && Math.Abs(Surf(y * s + x) - top) < 0.5;
		float E(int p) => (float)((p - 512) * px / 100);   // pixel edge, metres
		var st = new SurfaceTool();
		st.Begin(Mesh.PrimitiveType.Triangles);
		int tris = 0;
		void Tri(Vector3 p, Vector3 q, Vector3 r, Vector3 n)
		{
			if ((q - p).Cross(r - p).Dot(n) > 0) (q, r) = (r, q);
			st.SetNormal(n); st.AddVertex(p); st.SetNormal(n); st.AddVertex(q); st.SetNormal(n); st.AddVertex(r);
			tris++;
		}
		void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n) { Tri(a, b, c, n); Tri(a, c, d, n); }
		for (int y = 0; y < s; y++)
		for (int x = 0; x < s; x++)
		{
			int i = y * s + x;
			if (w.Depth[i] <= 0) continue;
			double top = Surf(i);
			int x1 = x;   // a run of the same surface along the row
			while (Wet(x1 + 1, y) && Math.Abs(Surf(i + x1 + 1 - x) - top) < 0.5) x1++;
			float h = (float)(top / 100), z0 = E(y), z1 = E(y + 1), xa = E(x), xb = E(x1 + 1);
			Quad(new(xa, h, z0), new(xb, h, z0), new(xb, h, z1), new(xa, h, z1), Vector3.Up);
			for (int k = x; k <= x1; k++)
			{
				int j = y * s + k;
				float g = (float)(w.Ground[j] / 100);
				float Low(int qx, int qy) => Wet(qx, qy) ? Math.Max(g, (float)(Surf(qy * s + qx) / 100)) : g;
				float xl = E(k), xr = E(k + 1);
				if (k == x && !WetSame(k - 1, y, top)) Edge(new(xl, h, z0), new(xl, h, z1), Vector3.Right);
				if (k == x1 && !WetSame(k + 1, y, top)) Edge(new(xr, h, z0), new(xr, h, z1), Vector3.Left);
				if (!WetSame(k, y - 1, top)) Edge(new(xl, h, z0), new(xr, h, z0), Vector3.Back);
				if (!WetSame(k, y + 1, top)) Edge(new(xl, h, z1), new(xr, h, z1), Vector3.Forward);
				if (k == x) { float b = Low(k - 1, y); if (b < h - 0.005f) Quad(new(xl, h, z0), new(xl, h, z1), new(xl, b, z1), new(xl, b, z0), Vector3.Left); }
				if (k == x1) { float b = Low(k + 1, y); if (b < h - 0.005f) Quad(new(xr, h, z0), new(xr, h, z1), new(xr, b, z1), new(xr, b, z0), Vector3.Right); }
				{ float b = Low(k, y - 1); if (b < h - 0.005f) Quad(new(xl, h, z0), new(xr, h, z0), new(xr, b, z0), new(xl, b, z0), Vector3.Forward); }
				{ float b = Low(k, y + 1); if (b < h - 0.005f) Quad(new(xl, h, z1), new(xr, h, z1), new(xr, b, z1), new(xl, b, z1), Vector3.Back); }
			}
			x = x1;
		}
		return (tris == 0 ? null : st, olq == 0 ? null : ol);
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
	public System.Collections.Generic.List<Body> BodiesAt(int vx, int vy) => Bodies.FindAll(b => vx >= b.X0 && vx <= b.X1 && vy >= b.Y0 && vy <= b.Y1 && b.Level > Ground(vx, vy));

	/// <summary>The water surface over the wet cells of a body (cells of a few voxels), with sides where it ends.</summary>
	ArrayMesh BuildMesh(Body b, float lift, Body? preview = null)
	{
		preview ??= b;
		int step = Math.Max(1, Math.Max(b.X1 - b.X0, b.Y1 - b.Y0) / 200);
		var st = new SurfaceTool();
		st.Begin(Mesh.PrimitiveType.Triangles);
		float y = (float)(b.Level / 100) + lift, v = (float)CellUu / 100;
		int quads = 0;
		// a triangle wound so its front (Godot: clockwise seen from outside) faces n: the material culls back faces
		void Tri(Vector3 p, Vector3 q, Vector3 r, Vector3 n)
		{
			if ((q - p).Cross(r - p).Dot(n) > 0) (q, r) = (r, q);
			st.SetNormal(n); st.AddVertex(p); st.SetNormal(n); st.AddVertex(q); st.SetNormal(n); st.AddVertex(r);
		}
		for (int x = b.X0; x <= b.X1; x += step)
		for (int yy = b.Y0; yy <= b.Y1; yy += step)
		{
			if (Ground(Math.Min(x + step / 2, b.X1), Math.Min(yy + step / 2, b.Y1)) >= b.Level) continue;
			float x0 = x * v, x1 = Math.Min(x + step, b.X1 + 1) * v, z0 = yy * v, z1 = Math.Min(yy + step, b.Y1 + 1) * v;
			Tri(new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), Vector3.Up);
			Tri(new Vector3(x0, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), Vector3.Up);
			quads++;
			// sides down to the ground where the water ends (it read as a floating sheet)
			float g = (float)(Ground(Math.Min(x + step / 2, b.X1), Math.Min(yy + step / 2, b.Y1)) / 100);
			void Side(Vector3 a, Vector3 c, Vector3 n)
			{
				var a2 = a with { Y = g }; var c2 = c with { Y = g };
				Tri(a, c, c2, n); Tri(a, c2, a2, n);
			}
			if (!Wet(x - 1, yy, b.Level, preview)) Side(new Vector3(x0, y, z0), new Vector3(x0, y, z1), Vector3.Left);
			if (!Wet(Math.Min(x + step, b.X1 + 1), yy, b.Level, preview)) Side(new Vector3(x1, y, z0), new Vector3(x1, y, z1), Vector3.Right);
			if (!Wet(x, yy - 1, b.Level, preview)) Side(new Vector3(x0, y, z0), new Vector3(x1, y, z0), Vector3.Forward);
			if (!Wet(x, Math.Min(yy + step, b.Y1 + 1), b.Level, preview)) Side(new Vector3(x0, y, z1), new Vector3(x1, y, z1), Vector3.Back);
		}
		return quads == 0 ? null : st.Commit();
	}
}
