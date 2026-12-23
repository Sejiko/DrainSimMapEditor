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
