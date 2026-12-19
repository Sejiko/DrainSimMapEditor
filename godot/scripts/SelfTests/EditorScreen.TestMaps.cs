using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Test maps built from the command line on a fresh level (best on the Blank world), saved, then the editor quits:
///   --build-blocker-test  six doorways in a long wall, one helper in each (see BuildBlockerTestAndQuit)
///   --build-dam-breach    a reservoir behind a dam of Dam walls, a walled yard below it, a Dam breach on the dam
///   --build-practice      "Flooded workshop": the reference map of the map creation test (docs/map-creation-test.md)
///   --build-model-reference  the game's objects for the prefabs whose stand-in model is not chosen yet
///   --build-asset-gallery  every prefab with a chosen stand-in model, sorted by size
///   --build-water-under  three walled basins with 1 m of water: bare ground, a brush blob, a floor piece (point 2 of
///                        feature 10: does the game's water treat brush dirt and floors as ground?)
///   --build-water-45     two basins turned 45° (6 x 6 m inside, 3 m walls), 1 m of water: A filled with Pool, B with Box
///   --build-open-models  the game's objects whose model is still open, numbered by black cubes
///   --build-model-outlines  every game-model prefab (no barns) in a black frame of its editor box, a white cube in front
/// e.g. `--create-level "Blocker test:0" --build-blocker-test`.
/// </summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- shared helpers
    double GroundAt(double x, double y) => _dirt.SurfaceUu((int)Math.Floor(x / Formats.GameUnits.Voxel), (int)Math.Floor(y / Formats.GameUnits.Voxel));
    static int VoxOf(double uu) => (int)Math.Floor(uu / Formats.GameUnits.Voxel);
    /// <summary>The 15 cm water cell of a coordinate (uu).</summary>
    /// <summary>The export's standing water per pixel, pools included (what the game starts with).</summary>
    (float[] Depth, double[] Ground) ExportWaterPixels() =>
        new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.WaterPixels();

    static int CellOf(double uu) => (int)Math.Floor(uu / WaterLayer.CellUu);

    PlacedObject PutAt(string id, double x, double y, double yaw = 0)
    {
        var p = Prefabs.Get(id) ?? throw new Exception($"no prefab {id}");
        var o = PlacedObject.Create(p, Vector3.Zero);
        o.Yaw = (float)yaw;
        o.Position = new Vector3((float)x, (float)y, (float)GroundAt(x, y) + o.HalfHeightUu());
        _objects.Objects.Add(o);
        return o;
    }

    /// <summary>A box-shaped piece (wall, dam wall, zone) from (x0,y0) to (x1,y1) on the ground, `thick` across, `height`
    /// high, its bottom `z0` above the ground. Returns the piece.</summary>
    PlacedObject Piece(string id, double x0, double y0, double x1, double y1, double height, double thick, double z0 = 0)
    {
        double dx = x1 - x0, dy = y1 - y0, len = Math.Sqrt(dx * dx + dy * dy);
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        var o = PutAt(id, cx, cy, Mathf.RadToDeg((float)Math.Atan2(dy, dx)));
        o.Size = new Vector3((float)len, (float)thick, (float)height);
        o.Position = o.Position with { Z = (float)(GroundAt(cx, cy) + z0 + o.HalfHeightUu()) };
        return o;
    }

    async System.Threading.Tasks.Task FinishTestMap(string what, double camX, double camY, double camZ, double yaw, double pitch, int areas = 0)
    {
        _water.Rebuild();
        _objects.Rebuild();
        _camera.Set(WorldCoords.FromUnreal(camX, camY, camZ), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await SaveProject();
        GD.Print($"{what}: {_objects.Objects.Count} objects, {areas} dirt areas, {_water.Bodies.Count} water bodies.");
        GetTree().Quit();
    }

    // ---------------------------------------------------------------- water over brush dirt and floors
    /// <summary>`--build-water-under`: three basins of 6 x 6 m inside walls on the 15 cm grid, 1 m of water each, along X:
    /// A bare ground (control), B a brush blob (1.2 m radius) in the middle, C a floor piece (4.05 m, 20 cm) in the middle.
    /// In game: does the water stand on the blob and the floor (shallower there), or flow through them?</summary>
    async void BuildWaterUnderAndQuit()
    {
        _objects.Objects.Clear(); _water.Bodies.Clear();
        double V = Formats.GameUnits.Voxel;
        for (int k = 0; k < 3; k++)
        {
            double x0 = k * 1200, y0 = 0, w = 600;
            Piece("wall", x0 - 60, y0 - 30, x0 + w + 60, y0 - 30, 300, 60);
            Piece("wall", x0 - 60, y0 + w + 30, x0 + w + 60, y0 + w + 30, 300, 60);
            Piece("wall", x0 - 30, y0, x0 - 30, y0 + w, 300, 60);
            Piece("wall", x0 + w + 30, y0, x0 + w + 30, y0 + w, 300, 60);
            double g = GroundAt(x0 + w / 2, y0 + w / 2);
            if (k == 1) _dirt.AddStroke(new List<DirtAreas.Sphere> { new((x0 + w / 2) / V, (y0 + w / 2) / V, Formats.GameUnits.WorldZToVoxel(g), 4) });
            if (k == 2) PutAt("floor", x0 + w / 2 - 7.5, y0 + w / 2 - 7.5);
            _water.Bodies.Add(new WaterLayer.Body((int)(x0 / WaterLayer.CellUu), (int)(y0 / WaterLayer.CellUu), (int)((x0 + w) / WaterLayer.CellUu) - 1, (int)((y0 + w) / WaterLayer.CellUu) - 1, g + 100));
        }
        await FinishTestMap("Water under", 1200, -900, GroundAt(0, 0) + 900, 90, -40);
    }

    // ---------------------------------------------------------------- 45° basins
    /// <summary>`--build-water-45`: two square basins turned 45° (inner faces 6 x 6 m, walls 3 m high, 60 cm thick), 1 m of
    /// water: A (x 0) filled with Pool (every 15 cm cell whose centre is clear of the walls), B (x 2000) with Box (a rectangle
    /// over the basin, the fill's five samples per cell). In game: does A start calm enough, and how does B compare?</summary>
    async void BuildWater45AndQuit()
    {
        _objects.Objects.Clear(); _water.Bodies.Clear();
        _waterDepth = 100;
        for (int k = 0; k < 2; k++)
        {
            double cx = k * 2000, cy = 0, d = 330 * Math.Sqrt(2);   // wall centre lines 330 from the centre
            var corners = new[] { (cx + d, cy), (cx, cy + d), (cx - d, cy), (cx, cy - d) };
            for (int i = 0; i < 4; i++)
            {
                var (ax, ay) = corners[i]; var (bx, by) = corners[(i + 1) % 4];
                double ux = (bx - ax) / (2 * d / Math.Sqrt(2)), uy = (by - ay) / (2 * d / Math.Sqrt(2));   // unit along the wall
                double e = 30;   // longer by half a thickness at each end: the corners close
                Piece("wall", ax - ux * e, ay - uy * e, bx + ux * e, by + uy * e, 300, 60);
            }
        }
        _objects.Rebuild();
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        FillWater(new Vector2I(CellOf(0) , CellOf(0)));   // A: Pool
        var g = _water.Ground(CellOf(2000), 0);
        var box = new WaterLayer.Body(CellOf(2000 - 450), CellOf(-450), CellOf(2000 + 450), CellOf(450), g + 100);
        var (rects, _, _) = ComputeFill(new Vector2I(CellOf(2000), 0), int.MaxValue, rays: 5, clip: box);
        int grp = _water.NewGroup(); _water.Bodies.AddRange(rects.Select(r => r with { Group = grp }));   // B: Box
        await FinishTestMap("Water 45", 1000, -1600, GroundAt(0, 0) + 1100, 90, -35);
    }

    // ---------------------------------------------------------------- gallery
    /// <summary>`--build-gallery`: every prefab of the menu (Advanced included), one row per group along X, for checking
    /// models and sizes side by side. Dirt and standing water are left out (they are swept, not placed).</summary>
    async void BuildGalleryAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());   // a rebuild must not stand on the old dirt
        double y = -6000;
        foreach (var g in System.Linq.Enumerable.Concat(Prefabs.Groups, Prefabs.AdvancedGroups))
        {
            double x = -6000, rowW = 0;
            foreach (var p in Prefabs.Menu(true))
            {
                if (p.Group != g || p.IsDirt || p.Kind == PrefabKind.WaterFill) continue;
                var probe = PlacedObject.Create(p, Vector3.Zero);
                var off = probe.ScaledOffset;
                var o = PutAt(p.Id, x + p.Size.X / 2 - off.X, y - off.Y);
                if (p.Id == "hint_area") o.Text = "Gallery hint";
                x += p.Size.X + 300;
                rowW = Math.Max(rowW, p.Size.Y);
            }
            y += Math.Max(rowW, 400) + 700;
        }
        await FinishTestMap("Gallery", -7000, -7500, GroundAt(0, 0) + 1200, 45, -20);
    }

    /// <summary>`--build-material-test`: one block, wall and floor per paint material in a row, for checking the
    /// textures (PaintMaterials).</summary>
    async void BuildMaterialTestAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        double x = -2200;
        foreach (var m in Prefabs.Materials)
        {
            var wall = PutAt("wall", x, 300); wall.Material = m.Id;
            var floor = PutAt("floor", x, -150); floor.Material = m.Id;
            var block = PutAt("block", x, -150); block.Material = m.Id; block.Size = new Vector3(150, 150, 150);
            block.Position = block.Position with { Z = (float)GroundAt(x, -150) + 20 + 75 };
            x += 500;
        }
        await FinishTestMap("Materials", 0, -1600, GroundAt(0, 0) + 500, 90, -15);
    }

    // ---------------------------------------------------------------- model reference
    /// <summary>`--build-model-reference` (best on a superflat level): the game's own objects for the prefabs whose stand-in
    /// model is not chosen yet, one row per kind, each with a hint area in front of it that shows its name when the player
    /// walks in. The drains and the pumps stand in walled pools of standing water so they can be tried; the barns get a
    /// row of their own with wide gaps. For comparing with the model candidates in DrainSim (2026-12-11).</summary>
    async void BuildModelReferenceAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        // (ids, gap between neighbours, pool of water around the row)
        (string[] Ids, double Gap, bool Pool)[] rows =
        {
            (new[] { "grate", "grate_cover", "clogged_drain" }, 250, true),
            (new[] { "pump", "pump_mk2", "pump_mk3", "pump_mk4" }, 250, true),
            (new[] { "generator", "generator_small", "sandbag", "inflatable_barrier", "water_vacuum", "utility_box", "fridge", "tv", "radio" }, 150, false),
            (new[] { "crate_pile", "wheelbarrow", "flood_lights" }, 250, false),
            (new[] { "car", "police_car", "passenger_van" }, 400, false),
            (new[] { "lamp_post", "drainsim_street_light", "street_light", "townsquare_light", "hanging_light", "fountain" }, 400, false),
            (new[] { "barn_1", "barn_2", "barn_3", "barn_4" }, 600, false),   // two rows: one row is wider than the build area
            (new[] { "barn_5", "barn_6_roof" }, 600, false),
        };
        PutAt("player_start", -6600, -6600);
        double y = -6000;
        foreach (var (ids, gap, pool) in rows)
        {
            if (ids[0] == "barn_1") y += 600;   // the barns: apart from the rest
            double x = ids[0].StartsWith("barn") ? -7000 : -6000, rowW = 0, yBack = y;
            if (ids[0] == "barn_5") { x = -1500; y = -6400; }   // beside the small rows (they end at x -25 m): inside the build area
            foreach (var id in ids) rowW = Math.Max(rowW, Prefabs.Get(id).Size.Y);
            double x0 = x;
            foreach (var id in ids)
            {
                var p = Prefabs.Get(id);
                double slot = Math.Max(p.Size.X, 120);
                var off = PlacedObject.Create(p, Vector3.Zero).ScaledOffset;
                PutAt(id, x + slot / 2 - off.X, y + rowW / 2 - off.Y);
                var hint = PutAt("hint_area", x + slot / 2, y - 200);   // walk in: the name shows
                hint.Text = $"{p.Name} ({p.Id})";
                hint.Size = new Vector3((float)slot, 150, 250);
                x += slot + gap;
            }
            if (pool)
            {   // low walls around the row and its hint areas, 30 cm of water inside
                double px0 = x0 - 300, px1 = x - gap + 300, py0 = y - 450, py1 = y + rowW + 300;
                Piece("wall", px0, py0, px1, py0, 60, 60);
                Piece("wall", px0, py1, px1, py1, 60, 60);
                Piece("wall", px0, py0, px0, py1, 60, 60);
                Piece("wall", px1, py0, px1, py1, 60, 60);
                _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(px0) + 2, VoxOf(py0) + 2) * 2, new Vector2I(VoxOf(px1) - 2, VoxOf(py1) - 2) * 2 + Vector2I.One, 30));   // voxel corners -> 15 cm water cells
            }
            y = ids[0] == "barn_5" ? yBack : y + rowW + (pool ? 1100 : 800);
        }
        await FinishTestMap("Model reference", -7500, -7500, GroundAt(0, 0) + 900, 45, -15);
    }

    /// <summary>`--build-open-models` (best on a superflat level): the game's objects whose stand-in model is still open
    /// (no candidate fit, or "need reference"), three short rows. Hint text does not work in the game, so small black
    /// cubes in front of each object count its place in the row (1-6), left to right seen from the player start.</summary>
    async void BuildOpenModelsAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        string[][] rows =
        {
            new[] { "pump", "pump_mk2", "pump_mk3", "pump_mk4", "generator", "generator_small" },
            new[] { "water_vacuum", "inflatable_barrier", "fridge", "sandbag", "grate", "grate_cover" },
            new[] { "crate_pile", "wheelbarrow", "lamp_post", "drainsim_street_light", "street_light", "townsquare_light" },
            new[] { "squeegee", "shovel", "site_light", "wrench" },   // pick-up check for the tools whose tags were fixed
        };
        // the player stands at -X looking along +X; rows go away from the player, item 1 on the left (-Y)
        PutAt("player_start", -1200, 0);
        double x = 0;
        foreach (var ids in rows)
        {
            double depth = 0;
            foreach (var id in ids) depth = Math.Max(depth, Prefabs.Get(id).Size.X);
            double y = 0, slotW = 350;
            double y0 = (ids.Length - 1) * slotW / 2;
            for (int k = 0; k < ids.Length; k++)
            {
                var p = Prefabs.Get(ids[k]);
                var off = PlacedObject.Create(p, Vector3.Zero).ScaledOffset;
                y = -y0 + k * slotW;   // Unreal +Y is to the right of a player looking along +X
                if (p.WallMount && p.MountBackPlusY)
                {   // the town square lamp hangs on a 9 m wall (its mount 7 m up), the arm out towards the player
                    double wx = x + depth;
                    Piece("wall", wx, y - 150, wx, y + 150, 900, 30);
                    var lamp = PutAt(ids[k], wx - 15, y, 0);
                    lamp.MountAt(new Vector3((float)(wx - 15), (float)y, (float)GroundAt(wx, y) + 700), new Vector3(-1, 0, 0));
                }
                else
                PutAt(ids[k], x + depth / 2 - off.X, y - off.Y, ids[k] == "fridge" ? 0 : 180);   // facing the player (the fridge's doors are on its -X side)
                for (int n = 0; n <= k; n++)
                {
                    var c = PutAt("block", x - 120, y - (k * 40) / 2.0 + n * 40);
                    c.Size = new Vector3(25, 25, 25);
                    c.Material = "black";
                    c.Position = c.Position with { Z = (float)GroundAt(x - 120, y) + 12.5f };
                }
            }
            x += depth + 700;
        }
        await FinishTestMap("Open models", -1600, 0, GroundAt(0, 0) + 400, 0, -12);
    }

    /// <summary>`--build-asset-gallery` (best on a superflat level): every prefab with a chosen stand-in model
    /// (assets/models/manifest.json) plus the ones drawn in the editor, sorted by size into rows (small near the player
    /// start, barns at the back), for looking at the downloaded models side by side.</summary>
    async void BuildAssetGalleryAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        var ids = new List<string>();
        string man = ProjectSettings.GlobalizePath("res://assets/models/manifest.json");
        var m = Json.ParseString(System.IO.File.ReadAllText(man)).AsGodotDictionary();
        foreach (var (key, _) in m["models"].AsGodotDictionary()) ids.Add((string)key);
        foreach (var d in m["drawn_in_editor"].AsGodotArray()) ids.Add((string)d);
        ids = ids.Where(id => Prefabs.Get(id) != null).OrderBy(id => { var z = Prefabs.Get(id).Size; return Math.Max(z.X, z.Y); }).ToList();
        // `--gallery-copies N`: each non-barn model N times (frame-rate stress test)
        int copies = int.TryParse(App.Arg(OS.GetCmdlineUserArgs(), "--gallery-copies"), out int gc) ? gc : 1;
        if (copies > 1) ids = ids.SelectMany(id => Enumerable.Repeat(id, id.StartsWith("barn") ? 1 : copies)).ToList();
        PutAt("player_start", -7000, 0);
        const double RowLimit = 14000;   // stay inside the 153.6 m build area
        double x = -6000, y = -RowLimit / 2, rowDepth = 0;
        foreach (var id in ids)
        {
            var p = Prefabs.Get(id);
            double w = p.Size.Y, d = p.Size.X, gap = Math.Max(200, Math.Max(w, d) * 0.3);
            if (y + w > RowLimit / 2) { x += rowDepth + 400; y = -RowLimit / 2; rowDepth = 0; }
            var off = PlacedObject.Create(p, Vector3.Zero).ScaledOffset;
            if (p.WallMount && p.MountBackPlusY)
            {   // the wall lamp on a short wall
                Piece("wall", x + d, y, x + d, y + w + 100, 900, 30);
                var lamp = PutAt(id, x, y + w / 2, 0);
                lamp.MountAt(new Vector3((float)(x + d - 15), (float)(y + w / 2), (float)GroundAt(x, y) + 700), new Vector3(-1, 0, 0));
            }
            else PutAt(id, x + d / 2 - off.X, y + w / 2 - off.Y, 180);
            rowDepth = Math.Max(rowDepth, d);
            y += w + gap;
        }
        await FinishTestMap("Asset gallery", -7300, 0, GroundAt(0, 0) + 600, 0, -10);
    }

    /// <summary>`--build-model-outlines` (on a superflat level): every game-model prefab in the menu except the barns and the
    /// invisible zones, each at yaw 0 inside the 12 edges of its editor box (black 3 cm bars, not blocking water) with a
    /// white 20 cm cube against the middle of its +X (front) face on the ground. In the game's editor a model that fills its
    /// frame and faces its white cube checks out for position, height and turn. Rows along Y, smallest first; the order
    /// is printed and written to model_outlines.txt in the project folder.</summary>
    async void BuildModelOutlinesAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        var ids = Prefabs.All
            .Where(p => p.Kind == PrefabKind.Game && p.Shape != PrefabShape.Zone && !p.Legacy && !p.Id.StartsWith("barn"))
            .OrderBy(p => Math.Max(p.Size.X, p.Size.Y)).Select(p => p.Id).ToList();
        const double T = 3, RowLimit = 13000;
        PutAt("player_start", -7000, 0);
        var legend = new System.Text.StringBuilder();
        double x = -6000, y = -RowLimit / 2, rowDepth = 0;
        int row = 1, col = 0;
        foreach (var id in ids)
        {
            var p = Prefabs.Get(id);
            double w = p.Size.Y, d = p.Size.X, gap = Math.Max(250, Math.Max(w, d) * 0.4);
            if (y + w > RowLimit / 2) { x += rowDepth + 500; y = -RowLimit / 2; rowDepth = 0; row++; col = 0; }
            var off = PlacedObject.Create(p, Vector3.Zero).ScaledOffset;
            var o = PutAt(id, x + d / 2 - off.X, y + w / 2 - off.Y, 0);
            var (ax, ay, az) = o.UnrealAxes();
            var c = o.Position + o.TurnedOffset();
            var h = o.Size / 2;
            PlacedObject Block(Vector3 at, Vector3 size, string material)
            {
                var b = PutAt("block", at.X, at.Y, 0);
                b.Size = size; b.Material = material; b.BlocksWater = false; b.Position = at;
                return b;
            }
            foreach (int s1 in new[] { -1, 1 })
            foreach (int s2 in new[] { -1, 1 })
            {
                Block(c + ay * (s1 * h.Y) + az * (s2 * h.Z), new Vector3(o.Size.X + (float)T, (float)T, (float)T), "black");
                Block(c + ax * (s1 * h.X) + az * (s2 * h.Z), new Vector3((float)T, o.Size.Y + (float)T, (float)T), "black");
                Block(c + ax * (s1 * h.X) + ay * (s2 * h.Y), new Vector3((float)T, (float)T, o.Size.Z + (float)T), "black");
            }
            float g = (float)GroundAt(c.X, c.Y);
            Block(new Vector3(c.X + h.X + 10 + (float)T, c.Y, g + 10), new Vector3(20, 20, 20), "white");   // front (+X) marker
            col++;
            legend.AppendLine($"row {row} #{col}: {id} ({p.Name}) box {o.Size.X:0}x{o.Size.Y:0}x{o.Size.Z:0} centre {c.X:0},{c.Y:0},{c.Z - g:0} above ground");
            rowDepth = Math.Max(rowDepth, d);
            y += w + gap;
        }
        GD.Print(legend.ToString());
        System.IO.File.WriteAllText(System.IO.Path.Combine(_project.Folder, "model_outlines.txt"), legend.ToString());
        await FinishTestMap("Model outlines", -7300, 0, GroundAt(0, 0) + 600, 0, -10);
    }

    /// <summary>`--build-barn-outlines` (on a superflat level): each barn with the 12 edges of its editor box as thin
    /// black bars (blocks placed in the editor, 3 cm thick, not blocking water), plus posts measured from the game's own
    /// barn (data/barn_markers.json, python/barn_markers.py): black 15 cm posts on the wall corners, white 15 cm posts on
    /// each door leaf's hinge with a bar over each pair of doors. Two rows of three, all facing +X.</summary>
    async void BuildBarnOutlinesAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        string[] ids = { "barn_1", "barn_2", "barn_3", "barn_4", "barn_5", "barn_6_roof" };
        var markers = FileAccess.FileExists("res://data/barn_markers.json")
            ? Json.ParseString(FileAccess.GetFileAsString("res://data/barn_markers.json")).AsGodotDictionary()["barns"].AsGodotDictionary() : null;
        const double T = 3;   // bar thickness, uu
        PutAt("player_start", -6500, 0);
        for (int k = 0; k < ids.Length; k++)
        {
            double x = k < 3 ? -2500 : 3000, y = -4500 + (k % 3) * 4500;
            var barn = PutAt(ids[k], x, y, 0);
            // the box's centre and half sizes in the world (yaw only)
            var (ax, ay, az) = barn.UnrealAxes();
            var c = barn.Position + barn.TurnedOffset();
            var h = barn.Size / 2;
            void Bar(Vector3 at, Vector3 size)
            {
                var b = PutAt("block", at.X, at.Y, barn.Yaw);
                b.Size = size;
                b.Material = "black";
                b.BlocksWater = false;
                b.Position = at;
            }
            foreach (int s1 in new[] { -1, 1 })
            foreach (int s2 in new[] { -1, 1 })
            {
                Bar(c + ay * (s1 * h.Y) + az * (s2 * h.Z), new Vector3(barn.Size.X + (float)T, (float)T, (float)T));   // along the length
                Bar(c + ax * (s1 * h.X) + az * (s2 * h.Z), new Vector3((float)T, barn.Size.Y + (float)T, (float)T));   // across
                Bar(c + ax * (s1 * h.X) + ay * (s2 * h.Y), new Vector3((float)T, (float)T, barn.Size.Z + (float)T));   // upright
            }
            // the game's walls and doors (barn-local uu around the actor pivot)
            if (markers?.GetValueOrDefault(ids[k]).AsGodotDictionary() is { Count: > 0 } m)
            {
                Vector3 W(double lx, double ly, double lz) => barn.Position + ax * (float)lx + ay * (float)ly + az * (float)lz;
                void Post(double lx, double ly, double z0, double z1, string material, double thick = 15)
                {
                    var b = PutAt("block", 0, 0, barn.Yaw);
                    b.Size = new Vector3((float)thick, (float)thick, (float)(z1 - z0));
                    b.Material = material;
                    b.BlocksWater = false;
                    b.Position = W(lx, ly, (z0 + z1) / 2);
                }
                double floor = (double)m["floor"], top = (double)m["top"];
                var lo = m["min"].AsFloat64Array(); var hi = m["max"].AsFloat64Array();
                foreach (double cx in new[] { lo[0], hi[0] })
                foreach (double cy in new[] { lo[1], hi[1] })
                    Post(cx, cy, floor, top, "black");
                var doors = m["doors"].AsGodotArray().Select(v => v.AsGodotDictionary()).ToList();
                foreach (var d in doors) Post((double)d["x"], (double)d["y"], (double)d["z0"], (double)d["z1"], "white");
                for (int i = 0; i < doors.Count; i++)
                for (int j = i + 1; j < doors.Count; j++)
                {   // two hinges on one wall line, up to 8 m apart: a bar over the opening
                    double x1 = (double)doors[i]["x"], y1 = (double)doors[i]["y"], x2 = (double)doors[j]["x"], y2 = (double)doors[j]["y"];
                    double dist = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                    if (dist > 800 || (Math.Abs(x2 - x1) > 30 && Math.Abs(y2 - y1) > 30)) continue;
                    var b = PutAt("block", 0, 0, barn.Yaw);
                    bool alongX = Math.Abs(x2 - x1) > Math.Abs(y2 - y1);
                    b.Size = alongX ? new Vector3((float)dist, 15, 15) : new Vector3(15, (float)dist, 15);
                    b.Material = "white";
                    b.BlocksWater = false;
                    b.Position = W((x1 + x2) / 2, (y1 + y2) / 2, Math.Max((double)doors[i]["z1"], (double)doors[j]["z1"]));
                }
            }
        }
        await FinishTestMap("Barn outlines", -6800, 0, GroundAt(0, 0) + 1500, 0, -15);
    }

    /// <summary>`--fps-probe SECONDS` (with `--open` and `--cam`): waits 3 s for loading, then prints the average and the
    /// lowest frame rate over the given time (worst single frame) and quits.</summary>
    async void FpsProbeAndQuit(double seconds)
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
        int frames = 0; double worst = 0; ulong t0 = Time.GetTicksUsec(), last = t0;
        while ((Time.GetTicksUsec() - t0) / 1e6 < seconds)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ulong now = Time.GetTicksUsec(); worst = Math.Max(worst, (now - last) / 1e6); last = now; frames++;
        }
        double secs = (Time.GetTicksUsec() - t0) / 1e6;
        GD.Print($"FPS avg {frames / secs:F1}, worst frame {worst * 1000:F1} ms ({frames} frames)");
        GetTree().Quit();
    }

    // ---------------------------------------------------------------- base floor probe
    /// <summary>`--build-floor-probe` (on a superflat level): 1 m plates at known heights in a row in front of a spawn pad,
    /// to read the game's base floor height in play: the plates below the floor are hidden.</summary>
    async void BuildFloorProbeAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());   // a rebuild must not stand on the old dirt
        string[] mats = { "black", "white", "metal", "lightblue", "grass", "soil", "rock", "grey", "cement" };
        double[] zs = { -3200, -3190, -3180, -3170, -3160, -3150, -3140, -3130, -3120 };
        for (int k = 0; k < zs.Length; k++)
        {
            var b = PutAt("block", 600, -800 + k * 200);
            b.Size = new Vector3(150, 150, 4);
            b.Material = mats[k];
            b.Position = b.Position with { Z = (float)(zs[k] + 2) };   // top of the plate at zs[k] + 4
        }
        var pad = PutAt("floor", 0, 0);
        pad.Position = pad.Position with { Z = -3000 };
        var start = PutAt("player_start", 0, 0);
        start.Position = start.Position with { Z = -2990 };
        PutAt("truck_spawn", -2500, 0);
        await FinishTestMap("Floor probe", -600, 0, -2900, 0, -15);
    }

    // ---------------------------------------------------------------- blocker test
    /// <summary>
    /// A 4 m high wall along Unreal Y at x = 0 with six doorways (2 m wide, 2.5 m high), 10 m apart; behind each a closed
    /// room (8 m deep). The player starts in front, facing the wall (+X). Small cubes beside each doorway count 1-6:
    ///   1 nothing (control)          2 player blocker: you cannot walk through
    ///   3 water blocker; its room holds 80 cm of water that must stay inside
    ///   4 dirt blocker (3 m deep through the doorway); a dirt pile in front to shovel from: you cannot dump dirt in it
    ///   5 hose blocker; its room holds 50 cm of water, a grate outside: a pump hose cannot be laid out through the doorway
    ///   6 hint area: a text appears when you walk through
    /// </summary>
    async void BuildBlockerTestAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());   // a rebuild must not stand on the old dirt
        var areas = new List<DirtAreas.Area>();
        const double H = 400, T = 60, DoorW = 200, DoorH = 250, Gap = 1000, Depth = 800;   // 60 cm walls: 30 cm ones let the water out
        double[] doorY = { -2500, -1500, -500, 500, 1500, 2500 };
        double y0 = doorY[0] - Gap / 2, y1 = doorY[^1] + Gap / 2;

        // the long wall with the doorways, lintels over them, and the rooms behind (side walls between doors, back wall)
        double y = y0;
        foreach (double dy in doorY)
        {
            Piece("wall", 0, y, 0, dy - DoorW / 2, H, T);
            Piece("wall", 0, dy - DoorW / 2, 0, dy + DoorW / 2, H - DoorH, T, DoorH);
            y = dy + DoorW / 2;
        }
        Piece("wall", 0, y, 0, y1, H, T);
        for (int k = 0; k <= doorY.Length; k++)
        {
            double wy = k < doorY.Length ? doorY[k] - Gap / 2 : y1;
            Piece("wall", T / 2, wy, Depth, wy, H, T);
        }
        Piece("wall", Depth, y0, Depth, y1, H, T);

        // number cubes in front, to the right of each doorway (seen from the player)
        for (int k = 0; k < doorY.Length; k++)
            for (int n = 0; n <= k; n++)
            {
                var c = PutAt("block", -60, doorY[k] + DoorW / 2 + 60 + n * 40);
                c.Size = new Vector3(30, 30, 30);
                c.Material = "black";
                c.Position = c.Position with { Z = (float)GroundAt(-60, doorY[k]) + 15 };
            }

        // 2  player blocker in the doorway
        Piece("player_blocker", -40, doorY[1] - DoorW / 2, -40, doorY[1] + DoorW / 2, DoorH, 60);
        // 3  water blocker in the doorway, 80 cm of water in its room
        Piece("water_blocker", 0, doorY[2] - DoorW / 2 - 20, 0, doorY[2] + DoorW / 2 + 20, H, 100);   // full height, 1 m thick (workshop maps use tall ones)
        _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(T) + 1, VoxOf(doorY[2] - Gap / 2) + 2) * 2, new Vector2I(VoxOf(Depth) - 2, VoxOf(doorY[2] + Gap / 2) - 2) * 2 + Vector2I.One, 80));   // voxel corners -> 15 cm water cells
        // 4  dirt blocker (no-dig zone) through the doorway, 1.5 m each side: a 60 cm dirt mound inside it cannot be dug;
        //    the dirt pile in front (outside the zone) can, for comparison
        Piece("dirt_blocker", -150, doorY[3], 150, doorY[3], 200, DoorW + 40);
        areas.Add(new DirtAreas.Area(VoxOf(-700), VoxOf(doorY[3] - 150), VoxOf(-400), VoxOf(doorY[3] + 150), 60));
        areas.Add(new DirtAreas.Area(VoxOf(-140), VoxOf(doorY[3] - 90), VoxOf(-50), VoxOf(doorY[3] + 90), 60));   // dig here: should fail
        // 5  hose blocker through the doorway; 25 cm of water in the room held by a 40 cm curb in the doorway (the hose blocker
        //    does not stop water), a drain grate outside
        Piece("hose_blocker", -150, doorY[4], 150, doorY[4], 250, DoorW + 40);
        Piece("wall", 0, doorY[4] - DoorW / 2, 0, doorY[4] + DoorW / 2, 40, T);
        _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(T) + 1, VoxOf(doorY[4] - Gap / 2) + 2) * 2, new Vector2I(VoxOf(Depth) - 2, VoxOf(doorY[4] + Gap / 2) - 2) * 2 + Vector2I.One, 25));   // voxel corners -> 15 cm water cells
        PutAt("grate", -500, doorY[4]);
        // 6  hint area in the doorway
        var hint = Piece("hint_area", -100, doorY[5], 100, doorY[5], DoorH, DoorW);
        hint.Text = "Hint area works: you walked through doorway 6.";

        // dig lab (round 7, the two no-dig options): four 60 cm dirt mounds (1.5 x 1.5 m) at x = -2000 (left of the tower view),
        // counted by white cubes: 1 nothing   2 Dirt blocker box 1 m bigger than the mound   3 one No-dig plate on the top
        //   4 No-dig plates on the top and all four sides
        PlacedObject Plate(double x, double y, double z, Vector3 normal, float w, float h)
        {
            var pl = PlacedObject.Create(Prefabs.Get("nodig_plate"), Vector3.Zero);
            pl.FaceAlong(normal);
            pl.Size = new Vector3(pl.Size.X, w, h);
            pl.Position = new Vector3((float)x, (float)y, (float)z);
            _objects.Objects.Add(pl);
            return pl;
        }
        for (int k = 0; k < 4; k++)
        {
            double my = -2600 + k * 900, mx = -2000;
            areas.Add(new DirtAreas.Area(VoxOf(mx - 75), VoxOf(my - 75), VoxOf(mx + 75), VoxOf(my + 75), 60));
            for (int n = 0; n <= k; n++)
            {
                var c = PutAt("block", mx - 300, my - 60 + n * 40);
                c.Size = new Vector3(30, 30, 30); c.Material = "white";
                c.Position = c.Position with { Z = (float)GroundAt(mx - 300, my) + 15 };
            }
            double g = GroundAt(mx, my);
            if (k == 1) Piece("dirt_blocker", mx - 175, my, mx + 175, my, 210, 350);
            if (k == 2) Plate(mx, my, g + 60, new Vector3(0, 0, 1), 180, 180);
            if (k == 3)
            {   // the plates overlap at the corners and edges (round 7 left gaps for diagonal digs): each plate reaches
                // 45 cm past the dirt edge, the side plates up into the top plate
                Plate(mx, my, g + 60, new Vector3(0, 0, 1), 240, 240);
                Plate(mx + 75, my, g + 40, new Vector3(1, 0, 0), 240, 110);
                Plate(mx - 75, my, g + 40, new Vector3(-1, 0, 0), 240, 110);
                Plate(mx, my + 75, g + 40, new Vector3(0, 1, 0), 240, 110);
                Plate(mx, my - 75, g + 40, new Vector3(0, -1, 0), 240, 110);
            }
        }

        // the player starts on a 4.5 m viewing tower in front of doorways 3 and 4 (look over the wall into the water rooms,
        // then jump down); the van behind, a generator and a pump near doorway 5
        var tower = Piece("block", -650, -150, -650, 150, 450, 300);
        tower.Material = "grey";
        var start = PutAt("player_start", -650, 0);
        start.Position = start.Position with { Z = (float)(GroundAt(-650, 0) + 450) };
        PutAt("truck_spawn", -3600, 0);   // its free square clear of the dig lab
        PutAt("generator", -700, doorY[4] - 300);
        PutAt("pump", -700, doorY[4] + 300);
        _dirt.SetState(areas, Array.Empty<DirtAreas.Sphere>());
        await FinishTestMap("Blocker test", -2200, -3400, GroundAt(0, 0) + 700, 50, -15, areas.Count);
    }

    // ---------------------------------------------------------------- dam breach
    /// <summary>
    /// A reservoir (20 x 30 m, walls 3 m, 2 m of water) whose west side is a dam of Dam walls; a Dam breach on the dam
    /// (45 s). Below it a yard (40 x 40 m, walls 1.5 m) with the van, the player, a goal over the whole yard (drain it to
    /// 5 cm), a flood zone on the map and a hint at the start. When the dam opens the yard floods (about 75 cm).
    /// </summary>
    async void BuildDamBreachAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());   // a rebuild must not stand on the old dirt
        const double RX0 = 1500, RX1 = 3500, RY = 1500, RH = 300, YX0 = -2500, YY = 2000, YH = 150, T = 40;

        // reservoir: three concrete walls and the dam (west side, x = RX0) of 4 m dam walls
        Piece("wall", RX0, -RY, RX1, -RY, RH, T);
        Piece("wall", RX0, RY, RX1, RY, RH, T);
        Piece("wall", RX1, -RY, RX1, RY, RH, T);
        for (double y = -RY; y < RY - 1; y += 400)
            Piece("dam_wall", RX0, y, RX0, Math.Min(y + 400, RY), RH, 60);
        _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(RX0) + 2, VoxOf(-RY) + 2) * 2, new Vector2I(VoxOf(RX1) - 2, VoxOf(RY) - 2) * 2 + Vector2I.One, 200));   // voxel corners -> 15 cm water cells
        var breach = PutAt("dam_breach", RX0, 0);
        breach.Settings["BreachTime"] = 45;

        // the yard below the dam: low walls on three sides, the dam side open to the reservoir
        Piece("wall", YX0, -YY, RX0, -YY, YH, T);
        Piece("wall", YX0, YY, RX0, YY, YH, T);
        Piece("wall", YX0, -YY, YX0, YY, YH, T);
        Piece("wall", RX0, -YY, RX0, -RY, YH, T);   // close the gaps between the yard walls and the reservoir
        Piece("wall", RX0, RY, RX0, YY, YH, T);

        var goal = PutAt("goal_area", (YX0 + RX0) / 2, 0);
        goal.Size = new Vector3((float)(RX0 - YX0 - 200), (float)(2 * YY - 200), 200);
        var zone = PutAt("flood_zone", (YX0 + RX0) / 2, 0);
        zone.Size = new Vector3((float)(RX0 - YX0), (float)(2 * YY), 100);
        zone.Position = zone.Position with { Z = (float)GroundAt(0, 0) + 50 };
        PutAt("truck_spawn", -1700, -800);
        PutAt("player_start", -1000, 900);
        var hint = PutAt("hint_area", -1000, 900);
        hint.Size = new Vector3(400, 400, 300);
        hint.Position = hint.Position with { Z = (float)GroundAt(-1000, 900) + 150 };
        hint.Text = "The dam breaks in 45 seconds! Get the pumps from the van ready.";
        PutAt("generator", -300, -1200);
        PutAt("grate", -2000, 1500);
        PutAt("construction_light", 1100, -1200);
        await FinishTestMap("Dam breach", -2300, -1900, GroundAt(0, 0) + 900, 35, -18);
    }

    // ---------------------------------------------------------------- practice map (map creation test)
    /// <summary>
    /// `--build-practice`: "Flooded workshop", the map rebuilt by hand in docs/map-creation-test.md.
    /// Every placement here is one the guide walks through with the editor's own tools, so keep the two in step.
    /// A 10 x 12 m workshop (60 cm cement walls, 3 m, a 2 m doorway on the west with a lintel and a water blocker), 50 cm of
    /// standing water inside, a 3 x 3 x 1 m platform with a ramp and the generator on it, a leak on the east wall, a water
    /// source over the room that starts after 30 s, the goal over the room. Outside: player start, van, pump, drain grate,
    /// a 1 m dirt mound (two stacked areas), three dirt spheres, a dirt column wall, cones, sign, lights, a car, trees, a
    /// player blocker behind the start and a hint at the door. Weather: Rain.
    /// </summary>
    async void BuildPracticeAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());   // a rebuild must not stand on the old dirt
        const double H = 300, T = 60;

        // workshop walls (cement), doorway y -100..100 in the west wall, lintel over it (2.5 m clear)
        foreach (var w in new[]
        {
            Piece("wall", 0, -600, 0, -100, H, T), Piece("wall", 0, 100, 0, 600, H, T),
            Piece("wall", 0, 600, 1000, 600, H, T), Piece("wall", 1000, 600, 1000, -600, H, T), Piece("wall", 1000, -600, 0, -600, H, T),
            Piece("wall", 0, -100, 0, 100, 50, T, 250),
        }) w.Material = "cement";
        Piece("water_blocker", 0, -120, 0, 120, H, 100);
        _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(T) + 1, VoxOf(-600 + T) + 1) * 2, new Vector2I(VoxOf(1000 - T) - 1, VoxOf(600 - T) - 1) * 2 + Vector2I.One, 50));   // voxel corners -> 15 cm water cells

        // platform with a ramp up from the west (the default 15° ramp, 4 m), generator on top
        var plat = Piece("block", 650, 400, 950, 400, 100, 300);
        plat.Material = "grey";
        var ramp = PutAt("ramp", 457, 400);
        ramp.Position = ramp.Position with { Z = (float)(GroundAt(457, 400) + 52) };
        ramp.Material = "metal";
        var gen = PutAt("generator", 800, 400, 180);
        gen.Position = gen.Position with { Z = gen.Position.Z + 100 };
        PutAt("pallets", 200, -400, 90);

        // the leak on the inside of the east wall, 1.5 m up; a water source over the room (starts after 30 s, runs 40 s)
        var leak = PlacedObject.Create(Prefabs.Get("broken_pipe"), Vector3.Zero);
        leak.FaceAlong(new Vector3(-1, 0, 0));
        leak.Position = new Vector3((float)(1000 - T / 2 - leak.Size.X / 2), -200, (float)(GroundAt(900, -200) + 150));
        _objects.Objects.Add(leak);
        var src = PutAt("water_source", 300, 200);
        src.Position = src.Position with { Z = (float)(GroundAt(300, 200) + 350) };
        src.Settings["DelayAtStart"] = 30;
        src.Settings["Duration"] = 40;

        var goal = PutAt("goal_area", 500, 0);
        goal.Size = new Vector3(800, 1000, 200);
        var zone = PutAt("flood_zone", 500, 0);
        zone.Size = new Vector3(1000, 1200, 100);
        var hint = Piece("hint_area", -250, -150, -250, 150, 250, 300);
        hint.Text = "Pump the workshop dry. The generator waits on the platform.";

        // yard: start, van, pump, drain grate
        PutAt("player_start", -2500, 0);
        PutAt("truck_spawn", -2500, -1600);
        PutAt("pump", -400, -400);
        PutAt("grate", -600, 500);
        Piece("player_blocker", -3500, -2000, -3500, 2000, H, 60);

        // dirt: a 1 m mound (two 50 cm areas stacked, the top one smaller), three dirt spheres, a 1.5 m dirt column wall
        var areas = new List<DirtAreas.Area>
        {
            new(VoxOf(-1800), VoxOf(900), VoxOf(-1000), VoxOf(1500)),
            new(VoxOf(-1650), VoxOf(1050), VoxOf(-1150), VoxOf(1350)),
            new(VoxOf(-1000), VoxOf(-1260), VoxOf(1000), VoxOf(-1200), 150, true),
        };
        _dirt.SetState(areas, Array.Empty<DirtAreas.Sphere>());
        var spheres = new List<DirtAreas.Sphere>();
        foreach (double sx in new[] { -2000.0, -1700, -1400 })
        {
            int vx = VoxOf(sx), vy = VoxOf(-700);
            spheres.Add(new DirtAreas.Sphere(vx + 0.5, vy + 0.5, Formats.GameUnits.WorldZToVoxel(GroundAt(sx, -700)) + 6 * 0.4, 6));
        }
        _dirt.SetState(areas, spheres);

        // decoration: five cones 2 m apart along the column wall, a road closed sign, lights, a car, a tree and bushes
        for (int k = 0; k < 5; k++) PutAt("cone", -800 + k * 400, -1500);
        PutAt("road_closed", -1300, -1500, 90);
        PutAt("lamp_post", -700, -800);
        PutAt("construction_light", -1500, -200);
        PutAt("car", 1800, -1900);
        PutAt("beech_tree", 2000, 1500);
        PutAt("bush", 1500, 900);
        PutAt("bush", 1700, 650);

        SetWeather(5);
        await FinishTestMap("Practice (Flooded workshop)", -2600, -2200, GroundAt(0, 0) + 900, 35, -20, areas.Count);
    }
}
