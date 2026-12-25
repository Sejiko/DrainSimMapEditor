using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Writes a playable DrainSim scene: the selected base world, the default dirt slab, the marked dirt areas,
/// and the minimum the game needs to load a level. Files: &lt;name&gt;.json, _voxel.sav, _Ground/_Height/_Velocity.exr,
/// _Thumbnail.jpg (see docs/handoff.md, "Scene format").
/// </summary>
public partial class SceneExporter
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
	public List<PlacedObject> Objects
	{
		get => _placed;   // walls with an opening go out as the plain walls they are made of
		set => _placed = value != null && value.Any(o => Slabs.IsOpening(o.PrefabId)) ? Slabs.Plain(value).ToList() : value;
	}
	List<PlacedObject> _placed = new();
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
		var cols = new Dictionary<(int, int), (int zlo, int zhi)>();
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
}
