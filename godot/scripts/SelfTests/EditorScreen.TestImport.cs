using System;
using System.IO;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-import`: the scene importer is the exporter in reverse. A small level with one of each kind (boxes
/// turned on all axes, materials, a see-through piece, game objects with settings and text, zones, a goal, start and truck,
/// dirt blocks, standing water) is exported, imported back and compared: every object at its place, turn, size and
/// settings; the dirt top per column; the water depth per pixel when exported again. Also FQuat -> FRotator against
/// the editor's FRotator -> FQuat. Prints PASS / FAIL.</summary>
public partial class EditorScreen
{
    async void TestImportAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        {   // rotations: FRotator -> FQuat (export) -> FRotator (import) gives the same axes
            var rnd = new Random(7);
            double worst = 0;
            for (int i = 0; i < 2000; i++)
            {
                var o = new PlacedObject { Yaw = rnd.Next(-180, 180), Pitch = i % 50 == 0 ? 90 : rnd.Next(-89, 90), Roll = rnd.Next(-180, 180) };
                var q = o.UnrealQuat();
                var b = new PlacedObject();
                (b.Yaw, b.Pitch, b.Roll) = SceneImporter.Rotator(q.x, q.y, q.z, q.w);
                var (x1, y1, z1) = o.UnrealAxes(); var (x2, y2, z2) = b.UnrealAxes();
                worst = Math.Max(worst, Math.Max((x1 - x2).Length(), Math.Max((y1 - y2).Length(), (z1 - z2).Length())));
            }
            Check("quaternion back to yaw / pitch / roll", worst < 1e-3, $"worst axis error {worst:0.000000}");
        }
        {   // levels in paks: their rotators and foliage matrices -> FQuat give the same axes as the editor's own turn
            var rnd = new Random(11);
            double worstR = 0, worstM = 0;
            for (int i = 0; i < 2000; i++)
            {
                var o = new PlacedObject { Yaw = rnd.Next(-180, 180), Pitch = i % 50 == 0 ? 90 : rnd.Next(-89, 90), Roll = rnd.Next(-180, 180) };
                var (ax, ay, az) = o.UnrealAxes();
                var b = new PlacedObject();
                var q = Paks.PakLevel.QuatOfRotator(o.Pitch, o.Yaw, o.Roll);
                (b.Yaw, b.Pitch, b.Roll) = SceneImporter.Rotator(q.x, q.y, q.z, q.w);
                var (bx, by, bz) = b.UnrealAxes();
                worstR = Math.Max(worstR, Math.Max((ax - bx).Length(), Math.Max((ay - by).Length(), (az - bz).Length())));
                // a foliage copy's matrix: rows = the turned X, Y, Z axes
                var m = new double[] { ax.X, ax.Y, ax.Z, ay.X, ay.Y, ay.Z, az.X, az.Y, az.Z };
                q = Paks.PakLevel.QuatOfMatrix(m);
                (b.Yaw, b.Pitch, b.Roll) = SceneImporter.Rotator(q.x, q.y, q.z, q.w);
                (bx, by, bz) = b.UnrealAxes();
                worstM = Math.Max(worstM, Math.Max((ax - bx).Length(), Math.Max((ay - by).Length(), (az - bz).Length())));
            }
            Check("pak level: rotator to quaternion", worstR < 1e-3, $"worst axis error {worstR:0.000000}");
            Check("pak level: foliage matrix to quaternion", worstM < 1e-3, $"worst axis error {worstM:0.000000}");
        }

        {   // Import list: an added folder is searched itself and one level down; a scene found twice is listed once
            string root = Path.Combine(Path.GetTempPath(), $"dsme_import_dirs_{System.Environment.ProcessId}");
            string sub = Path.Combine(root, "backup");
            Directory.CreateDirectory(sub);
            foreach (var (folder, n) in new[] { (root, "top_scene"), (sub, "sub_scene") })
            { File.WriteAllText(Path.Combine(folder, n + ".json"), "{}"); File.WriteAllText(Path.Combine(folder, n + "_Height.exr"), ""); }
            File.WriteAllText(Path.Combine(root, "notes.json"), "{}");   // no _Height.exr / _voxel.sav: not a scene
            var s = new AppSettings { GameDir = "", ScenesDirOverride = sub, ImportDirs = new[] { root, Path.Combine(root, "missing") } };
            var list = Ui.ImportPanel.Scenes(s);
            var names = list.Select(x => Path.GetFileNameWithoutExtension(x.Json)).ToList();
            Check("import list: added folder and its subfolders", names.Contains("top_scene") && names.Contains("sub_scene") && !names.Contains("notes"), string.Join(",", names));
            Check("import list: no scene twice", names.Count(n => n == "sub_scene") == 1 && list.First(x => x.Json.Contains("sub_scene")).Where == "Level editor");
            Directory.Delete(root, true);
        }

        // the level
        float G = (float)GameUnits.DefaultSurfaceZ;
        PlacedObject Put(string id, float x, float y, float z, float yaw = 0, float pitch = 0, float roll = 0)
        {
            var o = PlacedObject.Create(Prefabs.Get(id), new Vector3(x, y, z));
            o.Yaw = yaw; o.Pitch = pitch; o.Roll = roll;
            return o;
        }
        var objs = new System.Collections.Generic.List<PlacedObject>
        {
            Put("wall", 0, -600, G + 150),
            Put("block", 600, 200, G + 300, 30, 20, 10),
            Put("pillar", -400, 300, G + 150, 0, 0, 90),
            Put("ball", -700, 700, G + 50),
            Put("pump", 300, -500, G, 45),
            Put("water_source", 900, -900, G + 100, 10),
            Put("goal_area", 0, 900, G, 15),
            Put("player_start", 100, 100, G, 33),
            Put("truck_spawn", -900, -900, G, 90),
            Put("water_blocker", -1200, 300, G + 100, 15),
            Put("clogged_drain", 1300, 100, G),
            Put("street_light", 1500, -300, G, 120),
            Put("hint_area", -1500, -400, G + 100),
            Put("dirt_blocker", -1200, 1300, G + 100),
        };
        // every model of data/game_props.json: exported as the game's own mesh, and found again by it
        int props0 = objs.Count;
        foreach (var (p, i) in Prefabs.All.Where(p => p.GameMesh != null).Select((p, i) => (p, i))) objs.Add(Put(p.Id, -2000 + i % 12 * 330, -3000 - i / 12 * 400, G + 10, i * 7));
        objs[props0].Size *= 1.5f;
        objs[1].Size = new Vector3(150, 80, 60); objs[1].Material = "grey"; objs[1].BlocksWater = false;
        objs[2].Material = "metal";
        objs[5].Settings = new() { ["Intensity"] = 7, ["Mode"] = 1 };
        objs[6].Size = new Vector3(800, 600, 200); objs[6].Settings = new() { ["TargetHeight"] = 12, ["Raise"] = 30 }; objs[6].Text = "Big pool";
        objs[9].Size = new Vector3(300, 100, 200);
        objs[12].Text = "Mind the drain";
        _objects.SetSelection(Array.Empty<PlacedObject>());
        foreach (var o in _objects.Objects.ToList()) _objects.Objects.Remove(o);
        _objects.Objects.AddRange(objs);
        _objects.Rebuild();
        _dirt.Areas.Clear(); _dirt.Spheres.Clear();
        _dirt.Areas.Add(new DirtAreas.Area(20, 20, 40, 30, 90, Column: true));
        _dirt.Areas.Add(new DirtAreas.Area(-60, -10, -40, 10, 45, Column: true));
        _dirt.Rebuild();
        _water.Bodies.Clear();
        _water.Bodies.Add(new WaterLayer.Body(-200, 100, -150, 160, G + 60, Group: 1));
        _water.Rebuild();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        string dir = Path.Combine(Path.GetTempPath(), $"dsme-import-{System.Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        new SceneExporter { Level = 0, Weather = 7, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.Export(dir, "import_test");
        string sceneText = File.ReadAllText(Path.Combine(dir, "import_test.json"));
        var lost = objs.Skip(props0).Where(o => !sceneText.Contains(o.Prefab.GameMesh + "." + o.Prefab.GameMesh.Split('/').Last())).ToList();
        Check("game models: exported with the game's mesh", objs.Count - props0 > 60 && lost.Count == 0, $"{objs.Count - props0} models, missing: {string.Join(" ", lost.Select(o => o.PrefabId))}");
        var im = new SceneImporter(Path.Combine(dir, "import_test.json"));
        im.Read();
        GD.Print(im.Report());
        Check("base world and weather", im.BaseWorld == 0 && im.Weather == 7 && !im.Superflat, $"world {im.BaseWorld}, weather {im.Weather}, superflat {im.Superflat}");
        Check("nothing left out", im.Skipped.Count == 0, string.Join(", ", im.Skipped.Select(k => $"{k.Key} x{k.Value}")));
        Check("one object per object", im.Objects.Count == objs.Count, $"{im.Objects.Count} of {objs.Count}: {string.Join(" ", im.Objects.Select(o => o.PrefabId))}");

        foreach (var o in objs)
        {
            var b = im.Objects.Where(x => x.PrefabId == o.PrefabId).OrderBy(x => x.Position.DistanceTo(o.Position)).FirstOrDefault();
            if (b == null) { Check($"{o.PrefabId}: found", false); continue; }
            var (x1, y1, z1) = o.UnrealAxes(); var (x2, y2, z2) = b.UnrealAxes();
            bool upright = o.PrefabId is "player_start" or "truck_spawn";
            float turn = Math.Max((x1 - x2).Length(), Math.Max((y1 - y2).Length(), (z1 - z2).Length()));
            float place = b.Position.DistanceTo(o.Position);
            float size = upright ? 0 : (b.Size - o.Size).Abs().Length();
            bool same = (o.Settings ?? new()).All(kv => kv.Key is "MudLift" or "Cover" || b.Settings != null && b.Settings.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) < 1e-6);
            bool look = o.Prefab.Kind != PrefabKind.Mesh || o.Material == b.Material && o.BlocksWater == b.BlocksWater;
            bool text = (o.Text ?? "") == (b.Text ?? "");
            Check($"{o.PrefabId}: place, turn, size, settings", place < 1.5f && turn < 2e-3f && size < 0.5f && same && look && text,
                  $"place {place:0.00} uu, turn {turn:0.0000}, size {size:0.00}, settings {same}, material {look}, text '{b.Text}'");
        }

        {   // dirt: the top per column
            var back = new DirtAreas { Superflat = im.Superflat };
            back.Areas.AddRange(im.Areas);
            double worst = 0; int differ = 0;
            for (int vy = -80; vy <= 60; vy++)
            for (int vx = -80; vx <= 60; vx++)
            {
                double d = Math.Abs(back.SurfaceUu(vx, vy) - _dirt.SurfaceUu(vx, vy));
                worst = Math.Max(worst, d);
                if (d > SceneImporter.DirtStepUu / 2) differ++;
            }
            Check("dirt tops per column", differ == 0, $"{im.Areas.Count} areas, {differ} columns off by more than {SceneImporter.DirtStepUu / 2} uu, worst {worst:0.0} uu");
            back.Free();
        }

        {   // playtest 4: an uneven hill comes back as one piece with its own height in every column, not as many boxes
            var keep = _dirt.Areas.ToList(); _dirt.Areas.Clear();
            float Raise(int x, int y) { double r = Math.Sqrt((x - 12) * (x - 12) + (y - 9) * (y - 9)); return r > 9 ? float.NaN : (float)Math.Round(300 * Math.Cos(r / 9 * 1.2) + 12 * Math.Sin(x)); }
            var raise = new float[24 * 18]; for (int y = 0; y < 18; y++) for (int x = 0; x < 24; x++) raise[y * 24 + x] = Raise(x, y);
            var hill = new DirtAreas.Area(50, 40, 73, 57, new HillMap(24, 18, raise).Max, Map: new HillMap(24, 18, raise));
            _dirt.Add(hill); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string d2 = Path.Combine(dir, "hill"); Directory.CreateDirectory(d2);
            new SceneExporter { Level = 0, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.Export(d2, "hill");
            var again = new SceneImporter(Path.Combine(d2, "hill.json")); again.Read();
            var got = new DirtAreas { Superflat = again.Superflat }; got.Areas.AddRange(again.Areas);
            double worst = 0; int off = 0;
            for (int y = 42; y < 56; y++) for (int x = 52; x < 72; x++)
                if (!float.IsNaN(Raise(x - 50, y - 40)) && Raise(x - 50, y - 40) > 60) { double q = Math.Abs(got.SurfaceUu(x, y) - _dirt.SurfaceUu(x, y)); worst = Math.Max(worst, q); if (q > 20) off++; }
            Check("a hill: exported and imported, one piece with its heights", again.Areas.Count == 1 && again.Areas[0].Map != null && off == 0, $"{again.Areas.Count} pieces, {off} columns off by more than 20 cm, worst {worst:0} cm");
            got.Free();

            string home = Path.Combine(dir, "levels"); var saved = LevelProject.Create(home, "Hill", "", 0, 0); saved.Areas.Add(hill); saved.Save(0);
            var read = LevelProject.Load(saved.Folder).Areas; bool alike = read.Count == 1 && read[0].Map != null;
            for (int y = 40; alike && y <= 57; y++) for (int x = 50; x <= 73; x++)
                if (read[0].Covers(x, y) != hill.Covers(x, y) || hill.Covers(x, y) && Math.Abs(read[0].Map.At(x - 50, y - 40, 24, 18) - Raise(x - 50, y - 40)) > 0.6) alike = false;
            Check("a hill: saved in the level and read back", alike);

            _dirt.Rebuild(); SetTool(Tool.Select); SelectDirt(hill); var tp = GizmoPrimary as TerrainProxy;
            double top0 = _dirt.HighestTopUu(0), side0 = _dirt.SurfaceUu(56, 49);
            Check("a hill: its box reaches its highest point", tp != null && Math.Abs(tp.Position.Z + tp.Size.Z / 2 - top0) < 1, $"{tp?.Position.Z + tp?.Size.Z / 2:0} of {top0:0}");
            _dirt.Areas[0] = hill with { X0 = 60, X1 = 83, Raise = hill.Raise + 100 }; _dirt.Rebuild();
            Check("a hill: moved and made higher as a whole", Math.Abs(_dirt.HighestTopUu(0) - top0 - 100) < 1 && Math.Abs(_dirt.SurfaceUu(66, 49) - side0 - 100) < 1 && Math.Abs(_dirt.SurfaceUu(53, 49) - GroundAt(53 * 30, 49 * 30)) < 1,
                  $"top {_dirt.HighestTopUu(0) - top0:0}, side {_dirt.SurfaceUu(66, 49) - side0:0}");
            _objects.SetSelection(Array.Empty<PlacedObject>()); _dirt.Areas.Clear(); _dirt.Areas.AddRange(keep); _dirt.Rebuild();
        }

        {   // playtest 5: a heap that lies in the air (on a pak's ground) keeps its underside, it is no pillar down to the ground
            var keep = _dirt.Areas.ToList(); _dirt.Areas.Clear();
            const int W = 16, H = 12; var up = new float[W * H]; var low = new float[W * H];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                double r = Math.Sqrt((x - 7.5) * (x - 7.5) / 56 + (y - 5.5) * (y - 5.5) / 30); bool none = r > 1;
                up[y * W + x] = none ? float.NaN : (float)Math.Round(900 + 40 + 110 * Math.Sqrt(1 - r * r)); low[y * W + x] = none ? float.NaN : (float)Math.Round(900 - 40 * (1 - r));
            }
            var map = new HillMap(W, H, up, low); _dirt.Add(new DirtAreas.Area(50, 40, 50 + W - 1, 40 + H - 1, map.Max, Solid: true, Map: map)); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string d3 = Path.Combine(dir, "heap"); Directory.CreateDirectory(d3);
            new SceneExporter { Level = 0, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.Export(d3, "heap");
            var again = new SceneImporter(Path.Combine(d3, "heap.json")); again.Read(); var got = again.Areas.Count == 1 ? again.Areas[0] : default; double worst = 0, thick = 0;
            if (again.Areas.Count == 1) for (int y = 2; y < H - 2; y++) for (int x = 3; x < W - 3; x++)
            {
                if (float.IsNaN(up[y * W + x])) continue; int gx = 50 + x - got.X0, gy = 40 + y - got.Y0, gw = got.X1 - got.X0 + 1, gh = got.Y1 - got.Y0 + 1;
                double t = got.Map.At(gx, gy, gw, gh), u = got.Map.UnderAt(gx, gy, gw, gh); thick = Math.Max(thick, t - u);
                worst = Math.Max(worst, double.IsNaN(u) || double.IsNaN(t) ? 9999 : Math.Max(Math.Abs(t - up[y * W + x]), Math.Abs(u - low[y * W + x])));
            }
            Check("a heap in the air: exported and imported with its top and underside", again.Areas.Count == 1 && worst < 20, $"{again.Areas.Count} pieces, worst {worst:0} cm, {thick:0} cm thick");
            string home = Path.Combine(dir, "levels"); var saved = LevelProject.Create(home, "Heap", "", 0, 0); saved.Areas.Add(_dirt.Areas[0]); saved.Save(0); var read = LevelProject.Load(saved.Folder).Areas;
            Check("a heap in the air: saved in the level and read back", read.Count == 1 && read[0].Map?.Floats == true && Math.Abs(read[0].Map.UnderAt(7, 5, W, H) - low[5 * W + 7]) < 0.6);
            _dirt.Rebuild(); SetTool(Tool.Select); SelectDirt(_dirt.Areas[0]); var tp = GizmoPrimary as TerrainProxy;
            Check("a heap in the air: its height is its own, not down to the ground", tp != null && tp.Size.Z is > 150 and < 200 && Math.Abs(TerrainHeight(tp) - tp.Size.Z) < 1, $"box {tp?.Size.Z:0} cm, gauge {(tp == null ? 0 : TerrainHeight(tp)):0} cm");
            Remember(); SetTerrainHeight(tp, TerrainHeight(tp) + 100); SyncTerrainProxies();
            Check("a heap in the air: made higher at its top only", Math.Abs(_dirt.LowestUndersideUu(0) - (GroundAt(1500, 1200) + 862)) < 6 && Math.Abs(_dirt.Areas[0].Raise - map.Max - 100) < 2, $"underside {_dirt.LowestUndersideUu(0) - GroundAt(1500, 1200):0}, raise {_dirt.Areas[0].Raise - map.Max:0}");
            // a storm drain under it: its own ball of dirt neither shows nor is written; on bare ground it does
            var sd = PlacedObject.Create(Prefabs.Get("storm_drain_dirt"), Vector3.Zero); float zb = (float)_dirt.LowestUndersideUu(0) + 60; sd.Position = new Vector3(1740, 1380, zb + sd.HalfHeightUu());
            var bare = PlacedObject.Create(Prefabs.Get("storm_drain_dirt"), Vector3.Zero); bare.Position = new Vector3(3000, 1380, (float)GroundAt(3000, 1380) + bare.HalfHeightUu());
            Check("a storm drain's ball of dirt only where no dirt lies over it", SceneExporter.DirtOver(_dirt, sd) && !SceneExporter.DirtOver(_dirt, bare));
            _objects.SetSelection(Array.Empty<PlacedObject>()); _dirt.Areas.Clear(); _dirt.Areas.AddRange(keep); _dirt.Rebuild();
        }

        {   // water: exported again, the same depth per pixel
            var a = new SceneExporter { Level = 0, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.WaterPixels().Depth;
            var kept = _water.Bodies.ToList();
            _water.Bodies.Clear(); _water.Bodies.AddRange(im.Water);
            var b = new SceneExporter { Level = 0, Dirt = _dirt, Objects = _objects.Objects, Water = _water }.WaterPixels().Depth;
            _water.Bodies.Clear(); _water.Bodies.AddRange(kept);
            int wetA = a.Count(d => d > 0), wetB = b.Count(d => d > 0), differ = 0;
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 1.01f) differ++;
            Check("water depth per pixel, exported again", wetA > 0 && differ == 0, $"wet {wetA} -> {wetB}, {differ} pixels differ, {im.Water.Count} rectangles");
        }

        {   // a scene made with another tool: names of its own, no depth in the velocity picture, pictures 12 cm over the ground
            // (as the game takes them), and a goal measured where its author wants (user, 2026-12-25: water and goals were lost)
            string other = Path.Combine(dir, "other"); Directory.CreateDirectory(other); string from = Path.Combine(dir, "import_test"), to = Path.Combine(other, "import_test");
            foreach (string end in new[] { "_voxel.sav", "_Velocity.exr", "_Height.exr", "_Ground.exr" }) File.Copy(from + end, to + end);
            var scene = System.Text.Json.Nodes.JsonNode.Parse(sceneText)!; int k = 0;
            foreach (var a in scene["Actors"]!.AsArray()) if (((string)a["QuietComponent"]?["Name"] ?? "").StartsWith("Editor_")) a["QuietComponent"]["Name"] = $"Thing {k++}";
            System.Text.Json.Nodes.JsonNode Of(System.Text.Json.Nodes.JsonNode s, string cls) => s["Actors"]!.AsArray().First(a => ((string)a["Class"]).Contains(cls));
            var goal = Of(scene, "BP_MeasureVolume"); goal["MaxHeight"] = 77; goal["Transform"]["translation"]["x"] = -2600; goal["Transform"]["translation"]["y"] = 1950; goal["ScanSize"] = new System.Text.Json.Nodes.JsonObject { ["x"] = 3, ["y"] = 2, ["z"] = 1 }; goal["ScanLocation"] = new System.Text.Json.Nodes.JsonObject { ["x"] = 10, ["y"] = 20, ["z"] = -94 };
            var drain = Of(scene, "ActorMud"); drain["FluxMultiplier"] = 3;
            Of(scene, "BP_DirtBlocker").AsObject().Remove("ComponentsTree"); Of(scene, "WaterBlocker")["ComponentsTree"].AsObject().Remove("CollisionProfileName");
            File.WriteAllText(to + ".json", scene.ToJsonString());
            var vel = ExrReader.Read(to + "_Velocity.exr", out _, out _); var hei = ExrReader.Read(to + "_Height.exr", out _, out _); var gro = ExrReader.Read(to + "_Ground.exr", out _, out _);
            var depth = vel["B"]; var none = new float[depth.Length]; var h2 = hei["R"].Select(v => v + 12).ToArray(); var g2 = gro["R"].Select(v => v - 12).ToArray();
            ExrWriter.Write(to + "_Velocity.exr", vel["R"], vel["G"], none, none); ExrWriter.Write(to + "_Height.exr", h2, h2, h2, none); ExrWriter.Write(to + "_Ground.exr", g2, g2, g2, none);
            var foreign = new SceneImporter(to + ".json"); foreign.Read();
            var fg = foreign.Objects.FirstOrDefault(x => x.PrefabId == "goal_area");
            Check("another tool's scene: read as such", fg?.Kept != null && foreign.Notes.Count == 0, string.Join(" | ", foreign.Notes));
            var kept = _water.Bodies.ToList(); _water.Bodies.Clear(); _water.Bodies.AddRange(foreign.Water);
            var ground = _dirt.Areas.ToList(); _dirt.Areas.Clear(); _dirt.Areas.AddRange(foreign.Areas); _dirt.Rebuild();
            var ex = new SceneExporter { Level = 0, Dirt = _dirt, Objects = foreign.Objects, Water = _water }; string back = Path.Combine(dir, "back"); ex.Export(back, "back");
            var d2 = ExrReader.Read(Path.Combine(back, "back_Velocity.exr"), out _, out _)["B"]; int wet = depth.Count(d => d > 0), off = 0; for (int i = 0; i < depth.Length; i++) if (Math.Abs(depth[i] - d2[i]) > 1.01f) off++;
            Check("another tool's scene: water without a depth picture, as deep as it was", wet > 1000 && off == 0, $"{wet} wet pixels, {off} differ, {foreign.Water.Count} rectangles, deepest {depth.Max():0.0} and {d2.Max():0.0}, level {G + 60:0.0} and {foreign.Water.FirstOrDefault().Level:0.0}");
            var s2 = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(back, "back.json")))!; var goal2 = Of(s2, "BP_MeasureVolume");
            Check("another tool's scene: the goal keeps its start level and measuring points", (double)goal2["MaxHeight"] == 77 && Math.Abs((double)goal2["ScanSize"]["x"] - 3) < 1e-3 && Math.Abs((double)goal2["ScanLocation"]["z"] + 94) < 1e-3, goal2.ToJsonString());
            Check("another tool's scene: what it leaves to the game's defaults stays out (a dirt blocker turned solid)", Of(s2, "BP_DirtBlocker")["ComponentsTree"] == null
                  && Of(s2, "WaterBlocker")["ComponentsTree"] is System.Text.Json.Nodes.JsonObject { Count: > 0 } wt && !wt.ContainsKey("CollisionProfileName"), Of(s2, "BP_DirtBlocker").ToJsonString());
            Check("another tool's scene: a drain keeps its strength and gets no second grate", (double)Of(s2, "ActorMud")["FluxMultiplier"] == 3 && !s2.ToJsonString().Contains("clogged_drain_grate"), "");
            _water.Bodies.Clear(); _water.Bodies.AddRange(foreign.Water.Select(b => b with { Level = b.Level + 50 })); ex.Export(back, "back");
            Check("... the water made deeper: the start level is worked out again", (double)Of(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(back, "back.json")))!, "BP_MeasureVolume")["MaxHeight"] != 77);
            _water.Bodies.Clear(); _water.Bodies.AddRange(kept); _dirt.Areas.Clear(); _dirt.Areas.AddRange(ground); _dirt.Rebuild();
        }

        Directory.Delete(dir, recursive: true);
        GD.Print(fails == 0 ? "IMPORT ALL PASS" : $"IMPORT {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    /// <summary>`--import-scene path/to/scene.json`: import a scene into a new project in the projects folder, print the
    /// report and quit (for checking the importer on real scenes).</summary>
    void ImportSceneAndQuit(string json)
    {
        var im = new SceneImporter(json) { LandscapeFor = SceneImporter.LandscapeUnder(this) };
        im.Read();
        var p = im.CreateProject(Settings.EffectiveProjectsDir);
        GD.Print($"IMPORTED {p.Folder}\n{im.Report()}");
        GetTree().Quit(0);
    }
}
