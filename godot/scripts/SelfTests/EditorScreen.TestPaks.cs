using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Paks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-paks` (feature 13): small paks written by the test (PakWriter) go through the check: each rule the game
/// enforces refuses its pak with a reason; a good pak lists its model with shape, box and colour. The model is placed,
/// drawn turned like the export, exported with MountedPaks and copied beside the scene; a missing pak keeps the object
/// but leaves it out of the export. Uses its own library and folders under the system temp folder. Prints PASS / FAIL.</summary>
public partial class EditorScreen
{
    async void TestPaksAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        string tmp = Path.Combine(Path.GetTempPath(), $"dsme-paks-{System.Environment.ProcessId}");
        Directory.CreateDirectory(tmp);
        PakLibrary.LibraryFile = Path.Combine(tmp, "lib.json");
        PakLibrary.CacheDir = Path.Combine(tmp, "cache");
        PakLibrary.Reset();
        string cache = PakLibrary.CacheDir;

        // a 4-vertex arrow: tip at +X 100 cm, base 40 cm wide (Y) and 30 cm high (Z); two sections, two material slots
        var pos = new[] { new Vector3(100, 0, 10), new Vector3(0, -20, 0), new Vector3(0, 20, 0), new Vector3(0, 0, 30) };
        var nor = new[] { new Vector3(1, 0, 0), new Vector3(0, -1, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) };
        var tri = new[] { 0, 1, 2, 0, 2, 3, 0, 3, 1, 1, 3, 2 };
        PakWriter.File_ Mesh(string plugin, int legacy = -9)
        {
            var imps = new List<PakWriter.Imp>
            {
                new("/Script/CoreUObject", "Package", 0, "/Script/Engine"),
                new("/Script/CoreUObject", "Class", -1, "StaticMesh"),
                new("/Script/CoreUObject", "Package", 0, $"/{plugin}/Materials/M_Red"),
                new("/Script/Engine", "Material", -3, "M_Red"),
                new("/Script/CoreUObject", "Package", 0, "/Game/Other/M_Steel"),
                new("/Script/Engine", "Material", -5, "M_Steel"),
            };
            var data = PakWriter.MeshData(pos, nor, tri, new[] { (0, 2), (1, 2) }, new[] { -4, -6 });
            var head = PakWriter.Package($"/{plugin}/Meshes/SM_Arrow", legacy, imps, -2, "SM_Arrow", data.Length);
            return new PakWriter.File_($"DrainSim/Plugins/{plugin}/Content/Meshes/SM_Arrow.uasset", head);
        }
        PakWriter.File_ MeshExp(string plugin) =>
            new($"DrainSim/Plugins/{plugin}/Content/Meshes/SM_Arrow.uexp", PakWriter.MeshData(pos, nor, tri, new[] { (0, 2), (1, 2) }, new[] { -4, -6 }), Zlib: true);
        PakWriter.File_ Material(string plugin) => new($"DrainSim/Plugins/{plugin}/Content/Materials/M_Red.uasset",
            PakWriter.Package($"/{plugin}/Materials/M_Red", -9, new() { new("/Script/CoreUObject", "Package", 0, "/Script/Engine"), new("/Script/CoreUObject", "Class", -1, "Material") }, -2, "M_Red", 0));
        PakWriter.File_ Registry(string plugin) => new($"DrainSim/Plugins/{plugin}/AssetRegistry.bin", new byte[64]);
        List<PakWriter.File_> Good(string plugin) => new() { Registry(plugin), Mesh(plugin), MeshExp(plugin), Material(plugin) };

        PakInfo Try(string file, IEnumerable<PakWriter.File_> files, int version = 11, bool encrypted = false)
        {
            string p = Path.Combine(tmp, file);
            PakWriter.Write(p, files, version, encrypted);
            return PakLibrary.Check(p, cache, PakLibrary.Paks);
        }
        void Refused(string what, PakInfo r, string word) =>
            Check($"refused: {what}", !r.Ok && r.Reason.Contains(word, StringComparison.OrdinalIgnoreCase), r.Ok ? "accepted" : r.Reason);

        // ---- the rules
        Refused("pak version 8", Try("Old.pak", Good("Old"), version: 8), "version 8");
        Refused("encrypted index", Try("Secret.pak", Good("Secret"), encrypted: true), "Encrypted");
        Refused("two plugins", Try("Two.pak", Good("TwoA").Concat(Good("TwoB"))), "exactly one content plugin");
        Refused("a config file", Try("Conf.pak", Good("Conf").Append(new PakWriter.File_("DrainSim/Plugins/Conf/Config/DefaultGame.ini", new byte[8]))), "refuses");
        Refused("a dll", Try("Code.pak", Good("Code").Append(new PakWriter.File_("DrainSim/Plugins/Code/Content/x.dll", new byte[8]))), "refuses");
        Refused("outside a plugin", Try("Loose.pak", Good("Loose").Append(new PakWriter.File_("DrainSim/Content/Maps/x.umap", new byte[8]))), "outside");
        Refused("no asset registry", Try("NoReg.pak", Good("NoReg").Skip(1)), "AssetRegistry");
        Refused("reserved name", Try("Engine.pak", Good("Engine")), "reserved");
        Refused("upper / lower case twins", Try("Case.pak", Good("Case").Append(new PakWriter.File_("DrainSim/Plugins/Case/Content/Meshes/sm_arrow.uasset", new byte[8]))), "case");
        Refused("no models", Try("Empty.pak", new List<PakWriter.File_> { Registry("Empty"), Material("Empty") }), "No models");
        Refused("older Unreal package format", Try("Ue50.pak", new List<PakWriter.File_> { Registry("Ue50"), Mesh("Ue50", -8), MeshExp("Ue50"), Material("Ue50") }), "another Unreal version");
        File.WriteAllBytes(Path.Combine(tmp, "Io.utoc"), new byte[4]);
        Refused("IoStore", Try("Io.pak", Good("Io")), "IoStore");

        // ---- a good pak
        var good = Try("TestKit.pak", Good("TestKit"));
        Check("good pak accepted", good.Ok && good.Plugin == "TestKit", good.Reason);
        var model = good.Models.FirstOrDefault();
        Check("its model is listed with its shape", good.Models.Count == 1 && model?.Readable == true && model.Asset == "/TestKit/Meshes/SM_Arrow", model?.Asset);
        Check("model box from the mesh", model != null && model.Min.IsEqualApprox(new Vector3(0, -20, 0)) && model.Max.IsEqualApprox(new Vector3(100, 20, 30)), $"{model?.Min} {model?.Max}");
        Check("colour: red from M_Red (half), steel from M_Steel (half)", model != null && model.Color.R > model.Color.B + 0.05f, model?.Color.ToHtml(false));
        PakLibrary.Put(good);
        Refused("plugin name already in the library", Try("TestKitCopy.pak", Good("TestKit")), "taken");
        Check("library saved and read back", File.Exists(PakLibrary.LibraryFile) && Reload().Any(p => p.Plugin == "TestKit" && p.Models.Count == 1), PakLibrary.LibraryFile);
        static IReadOnlyList<PakInfo> Reload() { PakLibrary.Reset(); return PakLibrary.Paks; }

        string id = PakLibrary.IdOf(PakLibrary.ByPlugin("TestKit"), PakLibrary.ByPlugin("TestKit").Models[0]);
        var prefab = Prefabs.Get(id);
        Check("prefab from the library", prefab is { Kind: PrefabKind.Pak } && prefab.Size.IsEqualApprox(new Vector3(100, 40, 30)) && prefab.Offset.IsEqualApprox(new Vector3(50, 0, 15)), $"{prefab?.Size} {prefab?.Offset}");
        Check("prefab menu offers it", Prefabs.Menu(false).Contains(prefab) && PakLibrary.Groups().Contains("Pak: TestKit"), "");

        // ---- placed: drawn turned like the export
        var o = PlacedObject.Create(prefab, new Vector3(1000, 2000, (float)GameUnits.BaseFloorZ));
        o.Yaw = 90; o.Size = new Vector3(200, 40, 30);   // twice as long
        _objects.Objects.Add(o);
        _objects.Rebuild();
        var node = _objects.BuildLook(o);   // the same drawing, in the world for its global transform
        AddChild(node);
        var mi = node?.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().FirstOrDefault(m => m.Mesh is ArrayMesh);
        Check("drawn with its shape (two surfaces)", mi != null && mi.Mesh.GetSurfaceCount() == 2, mi == null ? "no mesh" : $"{mi.Mesh.GetSurfaceCount()} surfaces");
        if (mi != null)
        {   // the tip (Unreal local +X 100) is 200 cm along the turned X: yaw 90 points it along Unreal +Y
            var tipGodot = mi.GlobalTransform * (new Vector3(100, 10, 0) / 100);
            var want = WorldCoords.FromUnreal(1000, 2000 + 200, (float)GameUnits.BaseFloorZ + 10);
            Check("tip points along Unreal +Y after a 90° turn, stretched x2", tipGodot.DistanceTo(want) < 0.02f, $"{tipGodot} vs {want}");
        }

        // ---- export
        string scenes = Path.Combine(tmp, "scenes");
        var ex = new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = _dirt, Objects = _objects.Objects, Water = _water };
        ex.Export(scenes, "pak_test");
        string copied = PakLibrary.CopyBeside(scenes, ex.UsedPaks);
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(scenes, "pak_test.json")))!;
        var mounted = json["MountedPaks"]!.AsArray().Select(n => (string)n).ToList();
        Check("MountedPaks lists the pak by file name", mounted.SequenceEqual(new[] { "TestKit.pak" }), string.Join(",", mounted));
        var actor = json["Actors"]!.AsArray().FirstOrDefault(a => ((string)a["ComponentsTree"]?["StaticMesh"] ?? "").Contains("/TestKit/"));
        Check("actor uses the pak mesh", (string)actor?["ComponentsTree"]?["StaticMesh"] == "/Script/Engine.StaticMesh'/TestKit/Meshes/SM_Arrow.SM_Arrow'", (string)actor?["ComponentsTree"]?["StaticMesh"]);
        var tr = actor?["Transform"];
        Check("actor at the pivot, turned 90°, scale 2 x 1 x 1", tr != null && Math.Abs((double)tr["translation"]["x"] - 1000) < 0.01 && Math.Abs((double)tr["translation"]["y"] - 2000) < 0.01
              && Math.Abs((double)tr["rotation"]["z"] - Math.Sqrt(0.5)) < 1e-4 && Math.Abs((double)tr["scale3D"]["x"] - 2) < 1e-4 && Math.Abs((double)tr["scale3D"]["y"] - 1) < 1e-4,
              tr?.ToJsonString());
        Check("actor keeps the pak's own materials", actor?["ComponentsTree"]?["Materials"] == null, "");
        Check("pak copied beside the scene", File.Exists(Path.Combine(scenes, "TestKit.pak")) && new FileInfo(Path.Combine(scenes, "TestKit.pak")).Length == new FileInfo(good.Path).Length, copied);
        string again = PakLibrary.CopyBeside(scenes, ex.UsedPaks);
        Check("second export: the copy is already there", again.Contains("0 copied") && again.Contains("1 already there"), again);

        {   // a map's ground can be a pak model (user, 2026-12-25: "water/goals/bottom didnt work" after importing one): the water
            // stands on the model's real shape, and what its scene says about it (collision, tags) survives import and export
            Check("a placed pak model lets water through at first", !o.BlocksWater && PakFloor.Of(_objects.Objects) == null && actor["Tags"].AsArray().Any(t => (string)t == "FluxHide"));
            o.BlocksWater = true;
            var floor = PakFloor.Of(_objects.Objects); int hit = 0; double worst = 0;
            for (int py = 0; py < GameUnits.CaptureSize; py++) for (int px = 0; px < GameUnits.CaptureSize; px++)
            {   // seen from above: a roof with its ridge from 30 cm down to the tip at 10 cm, turned 90° and twice as long
                double along = (GameUnits.PixelToWorld(py) - 2000) / 2, side = Math.Abs(GameUnits.PixelToWorld(px) - 1000), z = 30 - 0.2 * along - 1.5 * side, low = 10 * along / 100;
                float got = floor == null ? 0 : floor[py * GameUnits.CaptureSize + px]; bool inside = along >= 0 && along <= 100 && z >= low;
                if (inside != !float.IsNegativeInfinity(got)) worst = 999; else if (inside) { hit++; worst = Math.Max(worst, Math.Abs(got - GameUnits.BaseFloorZ - z)); }
            }
            Check("a pak model that blocks water: its real shape is the ground", hit > 5 && worst < 0.1, $"{hit} pixels, worst {worst:0.00} cm");
            string s2 = Path.Combine(tmp, "scene2"); ex.Export(s2, "ground"); string file = Path.Combine(s2, "ground.json");
            var j2 = JsonNode.Parse(File.ReadAllText(file))!; var a2 = j2["Actors"]!.AsArray().First(a => ((string)a["ComponentsTree"]?["StaticMesh"] ?? "").Contains("/TestKit/"));
            Check("... and it is exported without FluxHide", a2["Tags"].AsArray().Count == 0, a2["Tags"].ToJsonString());
            a2["Tags"] = new JsonArray("BreachActor"); a2["ComponentsTree"]["CollisionProfileName"] = "NoCollision"; a2["ComponentsTree"]["SimulatePhysics"] = true; a2["ComponentsTree"]["RenderInMainPass"] = true;
            File.WriteAllText(file, j2.ToJsonString()); o.BlocksWater = false;
            var im = new SceneImporter(file); im.Read(); var back = im.Objects.FirstOrDefault(x => x.PrefabId == id);
            back = back == null ? null : PlacedObject.FromJson(JsonNode.Parse(back.ToJson().ToJsonString()));   // as saved in the level and opened again
            Check("imported: it blocks the water, tags and collision are kept, usual values are not", back is { BlocksWater: true } && back.Kept?["Component"]?.AsObject().Count == 2, back?.Kept?.ToJsonString());
            if (back != null)
            {
                string s3 = Path.Combine(tmp, "scene3"); new SceneExporter { Dirt = _dirt, Objects = new() { back }, Water = _water }.Export(s3, "again");
                var a3 = JsonNode.Parse(File.ReadAllText(Path.Combine(s3, "again.json")))!["Actors"]!.AsArray().First(a => ((string)a["ComponentsTree"]?["StaticMesh"] ?? "").Contains("/TestKit/"));
                Check("exported again: the same tags, collision and physics", a3["Tags"].ToJsonString() == "[\"BreachActor\"]" && (string)a3["ComponentsTree"]["CollisionProfileName"] == "NoCollision" && (bool)a3["ComponentsTree"]["SimulatePhysics"], a3.ToJsonString());
                back.BlocksWater = false; new SceneExporter { Dirt = _dirt, Objects = new() { back }, Water = _water }.Export(s3, "again");
                a3 = JsonNode.Parse(File.ReadAllText(Path.Combine(s3, "again.json")))!["Actors"]!.AsArray().First(a => ((string)a["ComponentsTree"]?["StaticMesh"] ?? "").Contains("/TestKit/"));
                Check("\"Blocks water\" off: FluxHide is added, the other tags stay", a3["Tags"].ToJsonString() == "[\"FluxHide\",\"BreachActor\"]", a3["Tags"].ToJsonString());
            }
        }

        // ---- the pak goes missing
        File.Move(good.Path, good.Path + ".moved");
        PakLibrary.ClearMeshes();
        Check("missing pak: not usable, still known", PakLibrary.Usable(id) == null && Prefabs.Get(id)?.Kind == PrefabKind.Pak && !Prefabs.Menu(false).Any(p => p.Id == id), "");
        ex.Export(scenes, "pak_test");
        json = JsonNode.Parse(File.ReadAllText(Path.Combine(scenes, "pak_test.json")))!;
        Check("missing pak: left out of the export", json["MountedPaks"]!.AsArray().Count == 0 && !json["Actors"]!.AsArray().Any(a => ((string)a["ComponentsTree"]?["StaticMesh"] ?? "").Contains("/TestKit/")), "");
        Check("missing pak: the Finish check says so", RunChecks().Any(c => c.Level == Severity.Warning && c.Text.Contains("pak", StringComparison.OrdinalIgnoreCase) && c.Text.Contains("missing")),
              string.Join(" | ", RunChecks().Select(c => c.Text).Where(t => t.Contains("pak", StringComparison.OrdinalIgnoreCase))));
        File.Move(good.Path + ".moved", good.Path);
        var unknown = Prefabs.Get("pak:Nowhere:/Nowhere/SM_X");
        Check("model of a pak never added: red box marked missing", unknown?.NotInGame != null && unknown.Kind == PrefabKind.Pak, unknown?.Name);
        Check("level keeps the object id", o.ToJson()["prefab"]?.ToString() == id, "");
        node.QueueFree();
        _objects.Objects.Remove(o);
        _objects.Rebuild();

        // the Paks page: the paks found in Workshop maps are offered (playtest 3); "Add pak..." opens
        // the file picker first; a picked pak asks for a yes on its licence every time, and Cancel adds nothing
        {
            string ws = Path.Combine(tmp, "workshop"), item = Path.Combine(ws, "3000000001");
            Directory.CreateDirectory(item);
            File.WriteAllText(Path.Combine(item, "Kit_Map.json"), "{}");
            PakWriter.Write(Path.Combine(item, "WsKit.pak"), Good("WsKit"), 11, false);
            PakLibrary.HintSeen = true;   // seen before: it asks anyway
            var page = new Ui.PaksPanel(ws);
            AddChild(page);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            List<Node> All(Node n) { var l = new List<Node> { n }; foreach (var c in n.GetChildren()) l.AddRange(All(c)); return l; }
            for (int i = 0; i < 600 && !All(page).OfType<Label>().Any(l => l.Text.StartsWith("WsKit   (")); i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check("Paks page: a Workshop map's pak is found and offered with its map's name",
                  All(page).OfType<Label>().Any(l => l.Text.StartsWith("WsKit   (")) && All(page).OfType<Label>().Any(l => l.Text.Contains("Kit Map")) && All(page).OfType<Button>().Any(b => b.Text == "Add"), "");
            {
                var lost = new Ui.PaksPanel(ws, new() { ("WsKit", 2) }); AddChild(lost);
                for (int i = 0; i < 600 && !All(lost).OfType<Button>().Any(b => b.Text == "Add it"); i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var it = All(lost).OfType<Button>().FirstOrDefault(b => b.Text == "Add it"); it?.EmitSignal(BaseButton.SignalName.Pressed);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var ask = All(lost).OfType<ConfirmationDialog>().FirstOrDefault(d => d is not FileDialog && d.Visible && d.OkButtonText == "Yes, add it");
                Check("Paks page: a level's missing pak is found by itself, one click adds it", it != null && ask?.DialogText.Contains("WsKit.pak") == true, "");
                lost.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            {   // playtest 4: "only for testing" is kept with the pak and said on its card
                string file = PakLibrary.LibraryFile, own = Path.Combine(tmp, "try.json"); PakLibrary.LibraryFile = own; PakLibrary.Reset();
                var trying = new Ui.PaksPanel(ws, new() { ("WsKit", 0) }) { CloseWhenComplete = true }; bool closed = false; trying.Closed += () => closed = true; AddChild(trying);
                trying.AddPakFile(Path.Combine(item, "WsKit.pak")); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                All(trying).OfType<ConfirmationDialog>().First(d => d is not FileDialog).EmitSignal(AcceptDialog.SignalName.CustomAction, "test");   // (its buttons are internal children)
                for (int i = 0; i < 600 && !closed; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                PakLibrary.Reset(); bool kept = PakLibrary.ByPlugin("WsKit")?.TestOnly == true;
                var card = new Ui.PaksPanel(ws); AddChild(card); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Check("Paks page: \"Only for testing\" is kept and shown; the page closes when the scene's paks are there",
                      closed && kept && All(card).OfType<Label>().Any(l => l.Text.StartsWith("Only for testing")) && All(card).OfType<Button>().Any(b => b.Text == "I may publish it"), $"closed {closed}, kept {kept}");
                card.QueueFree(); PakLibrary.LibraryFile = file; PakLibrary.Reset();
            }
            {   // playtest 4: "SM_Grass_2" is stored as a text and a number; without the number the model was lost
                var head = PakWriter.Package("/K/SM_Grass_2", -9, new() { new("/Script/CoreUObject", "Package", 0, "/K/M_Leaf_0"), new("/Script/CoreUObject", "Class", -1, "StaticMesh"), new("/Script/CoreUObject", "Package", 0, "/K/T_Bark_01") }, -2, "SM_Grass_2", 0);
                var p = UPackage.Parse(head); var old = new PakModel { Asset = "/K/SM_Grass_2", Object = "SM_Grass" };
                Check("pak names: with their number, also from an older library", p.Exports[0].Name == "SM_Grass_2" && p.Imports[0].Name == "/K/M_Leaf_0" && p.Imports[2].Name == "/K/T_Bark_01" && old.Name == "SM_Grass_2",
                      $"{p.Exports[0].Name} {p.Imports[0].Name} {p.Imports[2].Name} {old.Name}");
            }
            var addPak = All(page).OfType<Button>().First(b => b.Text == "Add pak...");
            addPak.EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var picker = All(page).OfType<FileDialog>().FirstOrDefault();
            bool askedFirst = All(page).OfType<ConfirmationDialog>().Any(d => d is not FileDialog && d.Visible);
            Check("Paks page: Add pak opens the file picker first", picker != null && !askedFirst, $"picker {picker != null}, asked first {askedFirst}");
            picker?.EmitSignal(AcceptDialog.SignalName.Canceled);
            int asked = 0, before = PakLibrary.Paks.Count;
            for (int round = 0; round < 2; round++)
            {
                page.AddPakFile(Path.Combine(item, "WsKit.pak"));
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var dlg = All(page).OfType<ConfirmationDialog>().FirstOrDefault(d => d is not FileDialog && d.Visible && d.OkButtonText == "Yes, add it");
                if (dlg != null && dlg.DialogText.Contains("WsKit.pak")) asked++;
                dlg?.EmitSignal(AcceptDialog.SignalName.Canceled);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Check("Paks page: a picked pak asks for a yes on its licence every time, naming the file; Cancel adds nothing",
                  asked == 2 && PakLibrary.Paks.Count == before, $"asked {asked} of 2, paks {before} -> {PakLibrary.Paks.Count}");
            page.QueueFree();
            var wsInfo = PakLibrary.Check(Path.Combine(item, "WsKit.pak"), cache, PakLibrary.Paks);
            PakLibrary.Put(wsInfo);
            var ws1 = PakLibrary.ByPlugin("WsKit");
            Check("a pak added is in the Tab menu at once", ws1 != null && Prefabs.Menu(false).Any(p => p.Id == PakLibrary.IdOf(ws1, ws1.Models[0])), wsInfo.Reason);
        }

        // placing a pak model (or any object that holds no water) leaves the drawn water alone
        // (PO 2026-12-18: "placing models down is laggy": every click redrew the water, ~0.6 s on the dam level)
        {
            _water.Bodies.Clear(); _water.Bodies.Add(new WaterLayer.Body(-10, -10, 10, 10, GroundAt(0, 0) + 100));
            _waterStale = false; ObjectsChanged(); _waterStale = false;
            var ws1 = PakLibrary.ByPlugin("WsKit");
            var pakObj = PlacedObject.Create(Prefabs.Get(PakLibrary.IdOf(ws1, ws1.Models[0])), new Vector3(300, 300, (float)GroundAt(300, 300)));
            _objects.Objects.Add(pakObj); _objects.Rebuild(); ObjectsChanged();
            bool afterPak = _waterStale;
            var wall = PlacedObject.Create(Prefabs.Get("wall"), new Vector3(-300, 300, (float)GroundAt(-300, 300) + 150));
            _objects.Objects.Add(wall); _objects.Rebuild(); ObjectsChanged();
            bool afterWall = _waterStale;   // drawn as placed: a wall does not redraw it either (the export and Esc compute), a changed water does
            _water.Bodies.Add(new WaterLayer.Body(20, 20, 30, 30, GroundAt(0, 0) + 100)); ObjectsChanged();
            Check("water: a placed pak model or wall does not redraw it, changed water does", !afterPak && !afterWall && _waterStale, $"after pak {afterPak}, after wall {afterWall}, after water {_waterStale}");
            _objects.Objects.Remove(pakObj); _objects.Objects.Remove(wall); _water.Bodies.Clear(); _objects.Rebuild(); ObjectsChanged();
        }

        try { Directory.Delete(tmp, true); } catch (Exception) { }
        GD.Print(fails == 0 ? "paks: all passed" : $"paks: {fails} failed");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
