using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-crumble dir`: the crumbling dam wall. Its parts fit into its box and touch no loose block, in every size; the
/// scene has them with the breach's tag and physics; the import makes one wall of them again. How they fall only the game shows (the user: no physics in the editor).</summary>
public partial class EditorScreen
{
    async void TestCrumbleAndQuit(string dir)
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); }
        Directory.CreateDirectory(dir);
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); App.SavePicture(GetViewport(), Path.Combine(dir, name + ".png")); }
        void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
        try
        {
            await Frames(10);
            // ---- the parts
            static Vector3[] Corners(Slabs.Slab b) => (from i in new[] { -0.5f, 0.5f } from j in new[] { -0.5f, 0.5f } from k in new[] { -0.5f, 0.5f }
                                                       select b.Centre + b.X * (i * b.Size.X) + b.Y * (j * b.Size.Y) + b.Z * (k * b.Size.Z)).ToArray();
            static bool Apart(Slabs.Slab a, Slabs.Slab b)
            {   // some axis lies between them: a side of either, or one across an edge of each
                var ca = Corners(a); var cb = Corners(b);
                var sa = new[] { a.X, a.Y, a.Z }; var sb = new[] { b.X, b.Y, b.Z };
                return sa.Concat(sb).Concat(from x in sa from y in sb select x.Cross(y)).Where(n => n.LengthSquared() > 1e-4f).Select(n => n.Normalized()).Any(n => ca.Max(c => c.Dot(n)) < cb.Min(c => c.Dot(n)) - 0.05f || cb.Max(c => c.Dot(n)) < ca.Min(c => c.Dot(n)) - 0.05f);
            }
            var sizes = new Vector3[] { new(405, 105, 300), new(105, 405, 300), new(405, 60, 300), new(200, 45, 100), new(1500, 150, 600), new(3000, 300, 1200), new(60, 60, 800), new(100, 100, 100) };
            foreach (var s in sizes)
            {
                var shell = CrumblingWall.Shell(s); int bad = 0, most = 0;
                for (int seed = 0; seed < 20; seed++)
                {
                    var blocks = CrumblingWall.Blocks(s, seed); most = Math.Max(most, blocks.Count);
                    for (int i = 0; i < blocks.Count; i++)
                        if (blocks[i].X.Cross(blocks[i].Y).Dot(blocks[i].Z) < 0.99f || shell.Any(p => !Apart(blocks[i], p)) || blocks.Skip(i + 1).Any(b => !Apart(blocks[i], b)) || blocks[i].Size.X < 5 || blocks[i].Size.Y < 5 || blocks[i].Size.Z < 5
                            || Corners(blocks[i]).Any(c => Math.Abs(c.X) > s.X / 2 || Math.Abs(c.Y) > s.Y / 2 || Math.Abs(c.Z) > s.Z / 2)) bad++;
                }
                var all = shell.SelectMany(Corners).ToArray(); var ext = new Vector3(all.Max(c => c.X), all.Max(c => c.Y), all.Max(c => c.Z)) * 2;
                Check($"{s.X / 100} x {s.Y / 100} x {s.Z / 100} m: loose blocks lie free inside, the shell fills the box", bad == 0 && most is > 0 and <= CrumblingWall.MaxBlocks && ext.DistanceTo(s) < 0.1f, $"{most} blocks, {shell.Count} parts, {bad} bad, {ext}");
            }
            Check("too thin: a plain dam wall", !CrumblingWall.Hollow(new(405, 30, 300)) && CrumblingWall.Blocks(new(405, 30, 300), 1).Count == 0);

            // ---- the scene and back
            float g0 = (float)_dirt.SurfaceUu(0, 0);
            var o = PlacedObject.Create(Prefabs.Get(CrumblingWall.Id), Vector3.Zero); o.Position = new(0, 0, g0 + o.Size.Z / 2); o.Yaw = 30; o.Material = "rock";
            var o2 = o.Clone(); o2.Position += new Vector3(2000, 0, 0); o2.Size = new(90, 600, 450); o2.Pitch = 10;
            var thin = o.Clone(); thin.Position += new Vector3(-2000, 0, 0); thin.Size = new(405, 30, 300);
            string scene = Path.Combine(dir, "scene");
            new SceneExporter { Level = 0, Dirt = _dirt, Objects = new() { o, o2, thin }, Water = _water }.Export(scene, "crumble");
            var actors = JsonNode.Parse(File.ReadAllText(Path.Combine(scene, "crumble.json")))!["Actors"]!.AsArray().Select(a => a!).ToList();
            string NameOf(JsonNode a) => a["QuietComponent"]?["Name"]?.GetValue<string>() ?? "";
            string Tags(JsonNode a) => string.Join(",", a["Tags"]!.AsArray().Select(t => t!.GetValue<string>()));
            var wall = actors.Where(a => NameOf(a).StartsWith("Editor_crumbling_wall_0", StringComparison.Ordinal)).ToList();
            var gone = wall.Where(a => Tags(a) == "BreachActor").ToList(); var loose = wall.Where(a => a["ComponentsTree"]?["SimulatePhysics"]?.GetValue<bool>() == true).ToList();
            Check("exported: shell with the breach's tag, the rest loose blocks the water ignores", gone.Count >= 6 && loose.Count > 15 && gone.Count + loose.Count == wall.Count
                && loose.All(a => Tags(a) == "FluxHide" && a["ComponentsTree"]!["CollisionProfileName"]!.GetValue<string>() == "Ragdoll"), $"{gone.Count} + {loose.Count} of {wall.Count}");
            string Mesh(JsonNode a) => a["ComponentsTree"]!["StaticMesh"]!.GetValue<string>();
            Check("the shell is the game's cube, the loose ones its rocks, of several kinds", gone.All(a => Mesh(a).Contains("/BasicAssets/SM_Cube.")) && loose.All(a => Mesh(a).Contains("/ConstructionSite/Meshes/Ground/SM_Rock0"))
                && loose.Select(Mesh).Distinct().Count() >= 4, string.Join(" ", loose.GroupBy(Mesh).Select(g => $"{g.Key[^3..^1]}x{g.Count()}")));
            {   // each rock's middle and size, back from the scene, are its block's
                static double N(JsonNode n) => n is JsonValue v ? v.TryGetValue(out double d) ? d : v.TryGetValue(out float f) ? f : v.GetValue<int>() : 0;
                static Vector3 V(JsonNode n) => new((float)N(n["x"]), (float)N(n["y"]), (float)N(n["z"]));
                var boxes = CrumblingWall.Blocks(o.Size, CrumblingWall.Seed(o)); var (ax, ay, az) = o.UnrealAxes(); float off = 0, stretch = 0;
                for (int i = 0; i < loose.Count; i++)
                {
                    var t = loose[i]["Transform"]!; var r = t["rotation"]!; var rock = CrumblingWall.Rocks.First(x => Mesh(loose[i]).Contains(x.Name + ".")); var k = V(t["scale3D"]);
                    var q = new Quaternion((float)N(r["x"]), (float)N(r["y"]), (float)N(r["z"]), (float)N(r["w"])); var b = boxes[i];
                    var mid = V(t["translation"]) + q * (rock.Centre * k); var want = o.Position + ax * b.Centre.X + ay * b.Centre.Y + az * b.Centre.Z;
                    off = Math.Max(off, Math.Max(mid.DistanceTo(want), (rock.Size * k).DistanceTo(b.Size))); stretch = Math.Max(stretch, Math.Max(k.X, Math.Max(k.Y, k.Z)) / Math.Min(k.X, Math.Min(k.Y, k.Z)));
                }
                Check("every rock fills its block's box, not stretched much", off < 0.1f && stretch < 2.5f, $"off {off:0.000} cm, stretched up to {stretch:0.0}");
            }
            Check("too thin: one tagged piece", actors.Count(a => NameOf(a).StartsWith("Editor_crumbling_wall_2", StringComparison.Ordinal)) == 1);
            var im = new SceneImporter(Path.Combine(scene, "crumble.json")); im.Read();
            foreach (var (what, w) in new[] { ("a turned one", o), ("a tilted one along Y", o2) })
            {
                var b = im.Objects.Where(x => x.PrefabId == CrumblingWall.Id).OrderBy(x => x.Position.DistanceTo(w.Position)).FirstOrDefault();
                Check($"imported again: {what} is one wall", b != null && b.Position.DistanceTo(w.Position) < 1 && b.Size.DistanceTo(w.Size) < 0.5f && Math.Abs(b.Yaw - w.Yaw) < 0.1f && b.Material == "rock" && b.BlocksWater, $"{b?.Position} {b?.Size} {b?.Material}, all {im.Objects.Count}");
            }
            Check("imported again: no loose parts", im.Objects.Count(x => x.Prefab?.Kind == PrefabKind.Mesh) == 3, $"{im.Objects.Count(x => x.Prefab?.Kind == PrefabKind.Mesh)}");

            // ---- how it looks
            _objects.Objects.Add(o); _objects.Rebuild(); _keymapHidden = true; UpdateKeymap(); SetTool(Tool.Select);
            Look(new(-350, -800, g0 + 320), new(0, 0, g0 + 130)); await Frames(5); await Shot("1_editor");
        }
        catch (Exception e) { GD.Print("FAIL exception " + e); fails++; }
        GD.Print($"crumble: {fails} failed");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
