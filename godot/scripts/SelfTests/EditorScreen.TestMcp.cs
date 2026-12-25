using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-mcp DIR`: a real MCP server (this program with --mcp) over its pipes, as an AI's program runs it: both
/// kinds of handshake, every tool, wrong input, and a level that is open in the editor or was changed there.</summary>
public partial class EditorScreen
{
    async void TestMcpAndQuit(string dir)
    {
        int ok = 0, bad = 0;
        void Check(string what, bool good, string got = "") { if (good) ok++; else bad++; GD.Print($"{(good ? "PASS" : "FAIL")} {what}{(got.Length > 0 ? "   " + got.Replace('\n', ' ')[..Math.Min(300, got.Length)] : "")}"); }
        System.Diagnostics.Process p = null;
        try
        {
            dir = System.IO.Path.GetFullPath(dir); System.IO.Directory.CreateDirectory(dir);
            string levels = System.IO.Path.Combine(dir, "levels"); System.IO.Directory.CreateDirectory(levels);
            var info = new System.Diagnostics.ProcessStartInfo(OS.GetExecutablePath()) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardInputEncoding = new System.Text.UTF8Encoding(false) };
            var from = OS.HasFeature("template") ? Array.Empty<string>() : new[] { "--path", ProjectSettings.GlobalizePath("res://") };   // (a released program has its own project and refuses another)
            foreach (var a in new[] { "--headless", "--quiet", "--no-header" }.Concat(from).Concat(new[] { "--", "--mcp", "--projects", levels })) info.ArgumentList.Add(a);
            p = System.Diagnostics.Process.Start(info); _ = p.StandardError.ReadToEndAsync();
            int next = 0, stray = 0;
            async Task<JsonObject> Rpc(string method, JsonObject args = null)
            {
                int id = ++next;
                p.StandardInput.WriteLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString()); p.StandardInput.Flush();
                while (await p.StandardOutput.ReadLineAsync() is string line)
                {
                    JsonObject m = null; try { m = JsonNode.Parse(line) as JsonObject; } catch (System.Text.Json.JsonException) { }
                    if (m == null) { stray++; continue; }
                    if (m["id"] is JsonValue v && v.TryGetValue(out int got) && got == id) return m;
                }
                throw new Exception("the server ended");
            }
            async Task<(bool Failed, string Text, JsonArray All)> Tool(string name, string args)
            {
                var m = await Rpc("tools/call", new JsonObject { ["name"] = name, ["arguments"] = JsonNode.Parse(args) });
                if (m["result"] is not JsonObject r) return (true, m["error"]?.ToJsonString() ?? "?", null);
                var c = r["content"].AsArray();
                return ((bool?)r["isError"] ?? false, string.Join("\n", c.Where(x => (string)x["type"] == "text").Select(x => (string)x["text"])), c);
            }
            async Task Good(string what, string tool, string args, params string[] says) { var r = await Tool(tool, args); Check(what, !r.Failed && says.All(r.Text.Contains), r.Text); }
            async Task Bad(string what, string tool, string args, params string[] says) { var r = await Tool(tool, args); Check(what, r.Failed && says.All(r.Text.Contains), r.Text); }
            LevelProject Disk(string n) => LevelProject.Load(System.IO.Path.Combine(levels, n));

            // the protocol
            var init = await Rpc("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } });
            Check("older clients: initialize answers in their version", (string)init["result"]?["protocolVersion"] == "2025-06-18" && ((string)init["result"]["instructions"]).Contains("metres"));
            JsonObject New(string version) => new() { ["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = version, ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject() } };
            var found = await Rpc("server/discover", New("2026-07-28"));
            Check("newer clients: server/discover", (string)found["result"]?["supportedVersions"]?[0] == "2026-07-28" && (string)found["result"]["resultType"] == "complete");
            Check("an unknown version is refused with the known ones", (int?)(await Rpc("tools/list", New("1900-01-01")))["error"]?["code"] == -32022);
            var tools = (await Rpc("tools/list", New("2026-07-28")))["result"]["tools"].AsArray();
            Check("every tool has a description and a schema", tools.Count >= 16 && tools.All(t => ((string)t["description"]).Length > 20 && (string)t["inputSchema"]["type"] == "object"), $"{tools.Count} tools");
            Check("an unknown method is an error", (int?)(await Rpc("no/such"))["error"]?["code"] == -32601);

            // building
            await Good("prefabs by group", "list_prefabs", "{}", "wall_door", "goal_area", "Materials");
            await Good("prefabs: details", "list_prefabs", """{"search":"goal"}""", "TargetHeight=5");
            await Good("a new level", "create_level", """{"title":"Mcp test"}""", "mcp_test");
            await Good("a taken name gets a number", "create_level", """{"title":"Mcp test"}""", "mcp_test_2");
            await Good("an empty level lacks things", "check_level", """{"level":"mcp_test"}""", "No water", "No player_start", "No truck_spawn", "No goal_area");
            await Good("a closed basin", "build_walls", """{"level":"mcp_test","points":[[-6,-4.5],[6,-4.5],[6,4.5],[-6,4.5]],"closed":true,"height":3}""", "Built 4 walls");
            {   // corners: no gap, no overlap
                var w = Disk("mcp_test").Objects; bool Covers(float x, float y) => w.Count(o => { var (ax, ay, _) = o.UnrealAxes(); var d = new Vector3(x * 100, y * 100, 0) - o.Position with { Z = 0 }; return Math.Abs(d.Dot(ax)) <= o.Size.X / 2 && Math.Abs(d.Dot(ay)) <= o.Size.Y / 2; }) == 1;
                Check("its corners are closed and nowhere double", new[] { -1, 1 }.All(sx => new[] { -1, 1 }.All(sy => Covers(sx * 6.25f, sy * 4.75f) && Covers(sx * 5.75f, sy * 4.25f) && Covers(sx * 5.75f, sy * 4.75f) && Covers(sx * 6.25f, sy * 4.25f))));
            }
            await Good("water in it", "add_water", """{"level":"mcp_test","x":0,"y":0,"depth":1.5}""", "surface at 1.5", "95.8 m²");
            await Good("other water replaces it", "add_water", """{"level":"mcp_test","x":2,"y":1,"depth":2}""", "instead of");
            Check("one water in the file", Disk("mcp_test").Water.Select(b => b.Group).Distinct().Count() == 1 && Disk("mcp_test").Water.All(b => b.Pool));
            await Bad("water over the walls is refused", "add_water", """{"level":"mcp_test","x":0,"y":0,"depth":4}""", "too low");
            await Bad("water on open ground is refused", "add_water", """{"level":"mcp_test","x":30,"y":0,"depth":1}""", "open ground");
            await Good("start, van, goal, a car, a lamp on a wall piece", "place_objects", """{"level":"mcp_test","objects":[{"prefab":"player_start","x":-14,"y":0},{"prefab":"truck_spawn","x":-16,"y":6},{"prefab":"goal_area","x":0,"y":0,"size":[11,8,2],"settings":{"TargetHeight":10}},{"prefab":"car","x":2,"y":-10,"yaw":30},{"prefab":"cone","x":0,"y":-4.5,"on":"o1"}]}""", "Placed 5", "TargetHeight=10", "cone x 0 y -4.5 z 3");
            await Good("everything is there", "check_level", """{"level":"mcp_test"}""", "Everything the game needs is there");
            await Good("placing the start again moves it", "place_objects", """{"level":"mcp_test","objects":[{"prefab":"player_start","x":-15,"y":0}]}""", "moved");
            Check("still one start", Disk("mcp_test").Objects.Count(o => o.PrefabId == "player_start") == 1);
            int before = Disk("mcp_test").Objects.Count;
            await Bad("one wrong piece: none is placed", "place_objects", """{"level":"mcp_test","objects":[{"prefab":"block","x":20,"y":0},{"prefab":"blok","x":21,"y":0}]}""", "objects[1]", "Nothing was placed");
            Check("the file is as before", Disk("mcp_test").Objects.Count == before);
            await Bad("a material on a game model is refused", "place_objects", """{"level":"mcp_test","objects":[{"prefab":"car","x":20,"y":0,"material":"white"}]}""", "keeps its own look");
            await Bad("a text for a number is refused", "place_objects", """{"level":"mcp_test","objects":[{"prefab":"block","x":"here","y":0}]}""", "must be a number");
            await Good("move, turn and paint", "change_objects", """{"level":"mcp_test","ids":["o2"],"move":[0,0,1],"material":"metal"}""", "z 1", "metal");
            await Good("and back", "undo", """{"level":"mcp_test"}""", "Took back");
            await Good("the id still names the wall", "describe_level", """{"level":"mcp_test","prefab":"wall"}""", "o2 wall x 6");
            await Good("copies in a row", "copy_objects", """{"level":"mcp_test","ids":["o1"],"move":[0,-20,0],"times":3}""", "y -64.5");
            await Bad("removing what is not there removes nothing", "remove", """{"level":"mcp_test","ids":["o1","o999"]}""", "o999");
            await Good("dirt of every kind", "add_dirt", """{"level":"mcp_test","dirt":[{"type":"hill","x":16,"y":-10,"radius":6,"height":2},{"type":"area","x0":9,"y0":2,"x1":14,"y1":8,"height":0.6},{"type":"stroke","points":[[-4,12],[0,14],[5,12]],"radius":1},{"type":"ball","x":20,"y":20,"radius":1}]}""", "hill", "brush stroke", "ball");
            await Good("heights over it", "ground_heights", """{"level":"mcp_test","points":[[16,-10],[11,5],[0,0]]}""", "16, -10: 2", "11, 5: 0.6", "under water up to 2");
            await Bad("dirt outside the build area is refused", "add_dirt", """{"level":"mcp_test","dirt":[{"type":"area","x0":70,"y0":0,"x1":90,"y1":5}]}""", "build area");
            await Good("a room filled with dirt", "build_walls", """{"level":"mcp_test","points":[[-30,-30],[-24,-30],[-24,-24],[-30,-24],[-30,-30]]}""", "Built 4 walls");
            await Good("(the fill)", "add_dirt", """{"level":"mcp_test","dirt":[{"type":"fill","x":-27,"y":-27,"height":1}]}""", "1 m high");
            {
                var r = await Tool("picture", """{"level":"mcp_test","views":[{"view":"overview"},{"view":"top","around":[0,0,12]}],"markers":false}""");
                var pics = r.All?.Where(x => (string)x["type"] == "image").Select(x => Convert.FromBase64String((string)x["data"])).ToList();
                for (int i = 0; i < (pics?.Count ?? 0); i++) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"picture{i + 1}.jpg"), pics[i]);
                var img = new Image(); bool blue = pics?.Count == 2 && img.LoadJpgFromBuffer(pics[1]) == Error.Ok && img.GetPixel(640, 330) is var c && c.B > c.R + 0.1f;
                Check("two pictures, water in the middle of the one from above", blue && img.GetWidth() == 1280, r.Text);
                Check("the level list has a picture of it", System.IO.File.Exists(System.IO.Path.Combine(levels, "mcp_test", "thumbnail.jpg")));
            }
            Check("one backup for all the changes, not one each", System.IO.Directory.GetFiles(System.IO.Path.Combine(levels, "mcp_test", "backups")).Length == 1);

            // a hilly world
            await Good("a hilly world says so", "create_level", """{"title":"Hills","base_world":"Basin","weather":"Rain"}""", "The bare ground lies between");
            await Good("a piece without z stands on the slope", "place_objects", """{"level":"hills","objects":[{"prefab":"block","x":40,"y":10}]}""", "Placed 1");
            { var there = await Tool("ground_heights", """{"level":"hills","points":[[40,10]]}"""); string z = there.Text.Trim().Split(": ")[^1]; Check("(at the ground's height there)", (await Tool("describe_level", """{"level":"hills"}""")).Text.Contains($"block x 40 y 10 z {z} "), z); }

            // a level the player works on
            await Bad("no way out of the level folder", "describe_level", """{"level":"../levels/mcp_test"}""", "not a level name");
            var mine = Disk("mcp_test"); mine.MarkOpen();
            await Bad("open in the editor: not changed", "remove", """{"level":"mcp_test","ids":["o1"]}""", "open in the editor");
            await Good("but it can be looked at", "describe_level", """{"level":"mcp_test"}""", "o1 wall");
            mine.Objects.RemoveAll(o => o.PrefabId == "car"); mine.Save(3); mine.MarkClosed();
            await Good("changed in the editor: read again, nothing lost", "place_objects", """{"level":"mcp_test","objects":[{"prefab":"block","x":25,"y":25}]}""", "was changed in the editor");
            Check("both changes are in the file", Disk("mcp_test").Objects is var both && both.Any(o => o.PrefabId == "block") && both.All(o => o.PrefabId != "car"));
            await Good("a copy", "copy_level", """{"level":"mcp_test","title":"Other"}""", "other");
            await Good("the list", "list_levels", "{}", "mcp_test_2", "other", "Basin");
            Check("nothing but the protocol on stdout", stray == 0, $"{stray} other lines");
            p.StandardInput.Close();
            var left = System.Diagnostics.Stopwatch.StartNew(); while (!p.HasExited && left.ElapsedMilliseconds < 5000) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check("it ends when its input closes", p.HasExited && p.ExitCode == 0);
        }
        catch (Exception e) { bad++; GD.Print("FAIL " + e); }
        finally { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); }
        GD.Print($"MCP {ok} passed, {bad} failed");
        GetTree().Quit(bad == 0 ? 0 : 1);
    }
}
