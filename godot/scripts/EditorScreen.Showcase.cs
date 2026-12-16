using System;
using System.Collections.Generic;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// `--build-showcase`: fills the open level with one of everything the editor can make, in rows (lines) along X, each object on
/// its own spot, then saves and quits. A test map for checking every prefab, dirt kind and water feature in game.
/// Best on the Blank world (flat ground).
/// </summary>
public partial class EditorScreen
{
    const double ShowX0 = -6400, ShowGap = 400;
    /// <summary>The viewing slab with the player start: centre (Unreal) and top height above the ground.</summary>
    public const double ShowViewX = -2700, ShowViewY = -7200, ShowViewHeight = 3000;

    async void BuildShowcaseAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        var areas = new List<DirtAreas.Area>();
        var spheres = new List<DirtAreas.Sphere>();
        _water.Bodies.Clear();

        double Ground(double x, double y) => _dirt.SurfaceUu((int)Math.Floor(x / Formats.GameUnits.Voxel), (int)Math.Floor(y / Formats.GameUnits.Voxel));
        int Vox(double uu) => (int)Math.Floor(uu / Formats.GameUnits.Voxel);

        PlacedObject Put(string id, double x, double y, double yaw = 0)
        {
            var p = Prefabs.Get(id) ?? throw new Exception($"no prefab {id}");
            var o = PlacedObject.Create(p, Vector3.Zero);
            o.Yaw = (float)yaw;
            o.Position = new Vector3((float)x, (float)y, (float)Ground(x, y) + o.HalfHeightUu());
            _objects.Objects.Add(o);
            return o;
        }

        // a row: objects side by side along X, their boxes centred on the row line
        double Row(double y, double x, params string[] ids)
        {
            foreach (var id in ids)
            {
                var p = Prefabs.Get(id);
                var probe = PlacedObject.Create(p, Vector3.Zero);
                var off = probe.ScaledOffset;
                Put(id, x + p.Size.X / 2 - off.X, y - off.Y);
                x += p.Size.X + ShowGap + (id == "truck_spawn" ? 900 : 0);   // the van needs its free square
            }
            return x;
        }

        // a wall piece (rot 0): front face at y - 15, normal -Y; returns the face's y and the wall's ground
        (double FaceY, double G) WallAt(double x, double y)
        {
            var w = Put("wall", x, y);
            return (y - w.Size.Y / 2, Ground(x, y));
        }
        var outOfWall = new Vector3(0, -1, 0);

        // 1  spawns and building pieces
        double x = Row(-4800, ShowX0 + 900, "truck_spawn");
        {   // the player starts on a concrete slab 30 m up beside the rows; turned 90 deg right (+Y) the player looks across all of them
            var slab = Put("floor", ShowViewX, ShowViewY);
            slab.Size = new Vector3(800, 800, 40);
            slab.Position = slab.Position with { Z = (float)(Ground(ShowViewX, ShowViewY) + ShowViewHeight - 20) };
            var start = Put("player_start", ShowViewX, ShowViewY);
            start.Position = start.Position with { Z = (float)(Ground(ShowViewX, ShowViewY) + ShowViewHeight) };
        }
        Row(-4800, x, "wall", "floor", "block", "ramp", "pillar", "pipe", "ball", "basic_cone", "plane", "stairs");

        // 2  machines, tools and props
        Row(-3300, ShowX0, "pump", "generator", "bucket", "wrench", "rake", "cone", "road_closed", "construction_light",
            "pallets", "concrete_pipe", "storage_pipe", "copper_pipe", "hydrant", "grate_cover");

        // 3  lights; a wall with the spot light and the light switch box; a ramp with both cones standing on it
        x = Row(-1800, ShowX0, "lamp_post", "drainsim_street_light", "street_light", "point_light");
        {   // town square lamp: an arm only, on a 7 m pillar at its pivot
            var pillar = Put("pillar", x + 100, -1800);
            pillar.Size = new Vector3(40, 40, 700);
            pillar.Position = pillar.Position with { Z = (float)Ground(x + 100, -1800) + 350 };
            Put("townsquare_light", x + 100, -1800);
            x += 600;
        }
        {
            double wx = x + 200;
            var (face, g) = WallAt(wx, -1800);
            var spot = PlacedObject.Create(Prefabs.Get("spot_light"), Vector3.Zero);
            spot.FaceAlong(outOfWall);
            spot.Position = new Vector3((float)wx + 100, (float)face, (float)g + 230);
            _objects.Objects.Add(spot);
            var box = PlacedObject.Create(Prefabs.Get("utility_box"), Vector3.Zero);
            box.MountAt(new Vector3((float)wx - 100, (float)face, (float)g + 130), outOfWall);
            _objects.Objects.Add(box);
            x = wx + 200 + ShowGap + 200;
        }
        {
            double rx = x + 200;
            var ramp = Put("ramp", rx, -1800);
            var (ax, _, az) = ramp.UnrealAxes();
            ramp.Position = ramp.Position with { Z = (float)(Ground(rx, -1800) + ramp.Size.X / 2 * Math.Sin(Mathf.DegToRad(ramp.Pitch)) + ramp.Size.Z / 2) };
            Vector3 Top(float u) => ramp.Position + ax * u + az * (ramp.Size.Z / 2);
            foreach (var (id, u) in new[] { ("cone", -100f), ("basic_cone", 90f) })
            {
                var c = PlacedObject.Create(Prefabs.Get(id), Vector3.Zero);
                c.StandOn(az);
                c.Position = Top(u) + c.UnrealAxes().Z * c.BottomLiftUu();
                _objects.Objects.Add(c);
            }
        }

        // 4  nature
        Row(-300, ShowX0, "beech_tree", "fir_large", "fir_medium", "bush", "fern");

        // 5  dirt: an area, an area stacked on an area, a sphere, a quick-to-dig column
        {
            int vy = Vox(1300), vx = Vox(ShowX0);
            areas.Add(new DirtAreas.Area(vx, vy - 6, vx + 12, vy + 6));                       // 4 x 4 m, default height
            vx += 12 + 14;
            areas.Add(new DirtAreas.Area(vx, vy - 6, vx + 12, vy + 6));                       // stacked: a smaller one on top
            areas.Add(new DirtAreas.Area(vx + 3, vy - 3, vx + 9, vy + 3, 100));
            vx += 12 + 14;
            spheres.Add(new DirtAreas.Sphere(vx + 6.5, vy + 0.5, Formats.GameUnits.WorldZToVoxel(Ground(vx * 30, vy * 30)) + 2, 6));
            vx += 12 + 14;
            areas.Add(new DirtAreas.Area(vx, vy - 3, vx + 6, vy + 3, 200, Column: true)); // 2 x 2 m column, 2 m high
        }

        // 6  water: a pool with a goal; a pool with a sink draining it; a water source over drains; a leak on a wall
        _dirt.SetState(areas, spheres);
        void Basin(int cvx, int cvy, double depth, string centre)
        {
            foreach (var (x0, y0, x1, y1) in new[] { (-13, -13, -11, 13), (11, -13, 13, 13), (-10, -13, 10, -11), (-10, 11, 10, 13) })
                areas.Add(new DirtAreas.Area(cvx + x0, cvy + y0, cvx + x1, cvy + y1, 150));
            _dirt.SetState(areas, spheres);
            _water.Bodies.Add(_water.MakeBody(new Vector2I(cvx - 10, cvy - 10) * 2, new Vector2I(cvx + 10, cvy + 10) * 2 + Vector2I.One, depth));   // water cells: 2 per column
            var o = Put(centre, (cvx + 0.5) * 30, (cvy + 0.5) * 30);
            if (centre == "goal_area") o.Size = new Vector3(630, 630, 200);
        }
        {
            int vy = Vox(3200), vx = Vox(ShowX0) + 13;
            Basin(vx, vy, 60, "goal_area");          // drain it with the pump: the goal completes
            vx += 27 + 14;
            Basin(vx, vy, 40, "water_sink");         // the sink drains it by itself
            double sx = (vx + 13 + 14) * 30 + 300;
            Put("grate", sx, 3200);
            Put("grate", sx + 150, 3200);
            var src = Put("water_source", sx + 75, 3200);
            src.Settings["Duration"] = 30;           // pours for 30 s, then stops (the grates take it away)
            var (face, g) = WallAt(sx + 900, 3200);
            var leak = PlacedObject.Create(Prefabs.Get("broken_pipe"), Vector3.Zero);
            leak.FaceAlong(outOfWall);
            leak.Position = new Vector3((float)sx + 900, (float)face, (float)g + 120);
            _objects.Objects.Add(leak);
        }

        // 7  invisible helpers (outlined boxes in the editor)
        Row(5600, ShowX0, "flood_zone", "dam_breach", "water_blocker", "dirt_blocker", "nav_link", "dig_spot");

        _dirt.SetState(areas, spheres);
        _water.Rebuild();
        _objects.Rebuild();
        _camera.Set(WorldCoords.FromUnreal(ShowX0 - 600, -6200, Ground(0, 0) + 900), WorldCoords.YawFromUnreal(60), Mathf.DegToRad(-12));
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await SaveProject();
        GD.Print($"Showcase: {_objects.Objects.Count} objects, {areas.Count} dirt areas, {spheres.Count} spheres, {_water.Bodies.Count} water bodies.");
        GetTree().Quit();
    }
}
