using System.Linq;
using System;
using System.Collections.Generic;
using DrainSimMapEditor.Formats;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Drawing the water: the preview, pools as boxes at once, the exact pixels after them.</summary>
public partial class WaterLayer
{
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
