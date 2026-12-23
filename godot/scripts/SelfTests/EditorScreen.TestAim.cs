using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-aim` (temporary level): 00-a shared aim model. An object behind a dirt blob can't be picked through it,
/// a locked object lets picking pass but is a surface, and every tool reads the same hit.</summary>
public partial class EditorScreen
{
    async void TestAimAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        await Frames(5);
        _focusLost = false;
        double G0 = GroundAt(0, 0);
        var mid = GetViewport().GetVisibleRect().Size / 2;
        _aimOverride = mid;
        void KeyTap(Key key) { foreach (bool down in new[] { true, false }) { var ev = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down }; _Input(ev); _UnhandledInput(ev); } }

        // 1) a block behind a dirt blob: not pickable through the dirt; surfaces stop at the dirt
        _objects.Objects.Clear();
        var blk = PutAt("block", 1000, 0); _objects.Rebuild();
        _dirt.AddSphere(new DirtAreas.Sphere(600 / Formats.GameUnits.Voxel, 0, Formats.GameUnits.WorldZToVoxel(blk.Position.Z), 5));   // voxel units: 1.5 m radius
        Look(0, 0, blk.Position.Z, 0, 0); await Frames(4);
        var hits = AimHits(mid);
        Check("hits are ordered and tagged: dirt first, then the block", hits.Count >= 2 && hits[0].Kind == AimKind.Dirt && hits.Any(h => h.Object == blk),
              string.Join(", ", hits.Select(h => $"{h.Kind} {h.Dist:0.0} m")));
        Check("an object behind dirt can't be picked through it", PickObject(mid) == null, $"picked {PickObject(mid)?.PrefabId}");
        Check("the surface under the crosshair is the dirt", SurfaceAt(mid) is Vector3 s && s.X < 700, $"{SurfaceAt(mid)}");
        _dirt.Clear(); await Frames(3);
        Check("without the dirt the block is picked", PickObject(mid) == blk, $"picked {PickObject(mid)?.PrefabId}");

        // 2) a locked wall in front of a block: picking passes through to the block; placing lands on the wall
        _objects.Objects.Clear();
        var wall = PutAt("block", 600, 0); wall.Locked = true;
        var behind = PutAt("block", 1000, 0); _objects.Rebuild(); Look(0, 0, behind.Position.Z, 0, 0); await Frames(4);
        Check("a locked object lets picking pass to the one behind", PickObject(mid) == behind, $"picked {(PickObject(mid) == wall ? "the locked one" : PickObject(mid)?.PrefabId)}");
        Check("a locked object is still a surface to build on", SurfaceAt(mid) is Vector3 s2 && s2.X < 700, $"{SurfaceAt(mid)}");

        // 3) the same aim gives the same answer to every helper (one query per frame)
        var a = AimHits(mid); var b = AimHits(mid);
        Check("one query per frame is shared", ReferenceEquals(a, b), "");

        // 4) PO: the hint said "delete the Goal area" but the click took the water around it: hint and click agree
        _objects.Objects.Clear();
        var goal = PutAt("goal_area", 2000, 0); _objects.Rebuild();
        var gv = WaterLayer.CellAt(WorldCoords.FromUnreal(2000, 0, G0));
        int agree = 0, tries = 0; var bad = new System.Collections.Generic.List<string>();
        foreach (var (dx, dy, dz, pitch) in new[] { (-900.0, 0.0, 300.0, -15.0), (-600.0, 0.0, 500.0, -40.0), (-300.0, 0.0, 800.0, -70.0), (-1500.0, 0.0, 150.0, -5.0), (-500.0, 200.0, 250.0, -20.0) })
        {
            _water.Bodies.Clear(); _water.Bodies.Add(new WaterLayer.Body(gv.X - 50, gv.Y - 50, gv.X + 50, gv.Y + 50, G0 + 60)); _water.Rebuild();
            if (!_objects.Objects.Contains(goal)) { _objects.Objects.Add(goal); _objects.Rebuild(); }
            SetTool(Tool.Delete);
            Look(2000 + dx, dy, G0 + dz, 0, pitch); await Frames(3);
            UpdateHoverAndHint(); string hint = _crosshair.Hint ?? "";
            bool saysGoal = _objects.Hovered == goal;   // round 2: the aimed object is named by its tag (glow), not the hint
            DeleteAt(mid); await Frames(2);
            bool goalGone = !_objects.Objects.Contains(goal), waterGone = _water.Bodies.Count == 0;
            tries++;
            if (saysGoal == goalGone && (saysGoal || waterGone == hint.Contains("water"))) agree++;
            else bad.Add($"pitch {pitch}: hint '{hint}', goal gone {goalGone}, water gone {waterGone}");
        }
        Check($"delete: hint and click agree ({agree} of {tries})", agree == tries, string.Join(" | ", bad));

        // 5) PO: the ray pointed at an object that wasn't there: a deleted one (node freed at the frame's end) and the
        // held piece's see-through ghost are not hits
        _objects.Objects.Clear(); _water.Bodies.Clear(); _water.Rebuild();
        var gone = PutAt("block", 600, 0); _objects.Rebuild(); Look(0, 0, gone.Position.Z, 0, 0); await Frames(4);
        bool seenBefore = AimHits(mid, AimMaxM, new Rid[0]).Any(h => h.Object == gone);
        _objects.Objects.Remove(gone); _objects.Rebuild();
        var sameFrame = AimHits(mid, AimMaxM, new Rid[0]);
        Check("a deleted object is no hit, even in the same frame", seenBefore && sameFrame.All(h => h.Position.X * 100 > 700),
              string.Join(", ", sameFrame.Select(h => $"{h.Kind} at {h.Position.X * 100:0}")));
        SetTool(Tool.Place); Hold(Objects.Prefabs.Get("wall")); await Frames(4);
        var withGhost = AimHits(mid, AimMaxM, new Rid[0]);
        Check("the held piece's ghost is no hit", withGhost.All(h => h.Object == null && h.Position.X * 100 > 700), string.Join(", ", withGhost.Select(h => $"{h.Kind} at {h.Position.X * 100:0}")));
        SetTool(Tool.Select);

        // 7) feature 8: two blocks at the same spot and one behind: V reaches each; the selected one is first at a tie
        {
            _objects.Objects.Clear(); _objects.SetSelection(new PlacedObject[0]);
            var a1 = PutAt("block", 600, 0); var a2 = PutAt("block", 600, 0); a2.Position = a1.Position;
            var back = PutAt("block", 1000, 0); _objects.Rebuild(); SetTool(Tool.Select);
            Look(0, 0, a1.Position.Z, 0, 0); await Frames(4);
            var cand = PickCandidates(mid);
            var seen = new System.Collections.Generic.List<PlacedObject> { PickObject(mid) };
            for (int i = 0; i < 2; i++) { KeyTap(Key.V); seen.Add(PickObject(mid)); }
            KeyTap(Key.V); bool wraps = PickObject(mid) == seen[0];
            Check("V cycles through every object at the spot (two coincident blocks and one behind), then wraps", cand.Count == 3 && seen.Distinct().Count() == 3 && seen.Contains(back) && wraps,
                  $"{cand.Count} candidates, saw {seen.Distinct().Count()}, wraps {wraps}, status '{_status.Text}'");
            _objects.SetSelection(new[] { a2 }); _cycleKey = null;
            Check("at a tie the selected one comes first (a click keeps the selection)", PickCandidates(mid)[0] == a2, "");
            _objects.SetSelection(new PlacedObject[0]);
        }

        // 7b) PO: V also reaches the dirt behind the objects (here a blob behind a block); a click then selects its blue box
        {
            _objects.Objects.Clear(); _objects.SetSelection(new PlacedObject[0]); _cycleKey = null;
            var fb = PutAt("block", 600, 0); _objects.Rebuild();
            _dirt.AddStroke(new System.Collections.Generic.List<DirtAreas.Sphere> { new DirtAreas.Sphere(1000 / Formats.GameUnits.Voxel, 0, Formats.GameUnits.WorldZToVoxel(fb.Position.Z + 50), 4) });
            Look(0, 0, fb.Position.Z + 50, 0, 0); await Frames(4);
            bool first = PickObject(mid) == fb;
            KeyTap(Key.V); bool toDirt = PickObject(mid) == null && _status.Text.Contains("2 of 2");
            SelectAt(mid, false); var selBox = _objects.Selected.FirstOrDefault() as TerrainProxy;
            KeyTap(Key.V); bool back = PickObject(mid) == fb;
            Check("V cycles from the block to the dirt blob behind it (click selects its box) and back", first && toDirt && selBox?.Kind == TerrainProxy.Kinds.Blob && back,
                  $"first {first}, toDirt {toDirt}, box {selBox?.Kind}, back {back}, status '{_status.Text}'");
            // PO: water and dirt at one spot: V reaches both
            _objects.Objects.Clear(); _objects.Rebuild(); _objects.SetSelection(new PlacedObject[0]); _cycleKey = null;
            _water.Bodies.Add(new WaterLayer.Body(56, -12, 79, 13, fb.Position.Z + 250)); _water.Rebuild();
            Look(0, 0, fb.Position.Z + 50, 0, 0); await Frames(4);
            var kinds = new System.Collections.Generic.List<TerrainProxy.Kinds?>();
            for (int n = 0; n < 2; n++) { SelectAt(mid, false); kinds.Add((_objects.Selected.FirstOrDefault() as TerrainProxy)?.Kind); KeyTap(Key.V); }
            Check("V cycles between water and the dirt under it", kinds.Contains(TerrainProxy.Kinds.Water) && kinds.Contains(TerrainProxy.Kinds.Blob),
                  $"{string.Join(", ", kinds)}, terrain here {AimedTerrains(mid).Count}, status '{_status.Text}'");
            _water.Bodies.Clear(); _water.Rebuild();
            _objects.SetSelection(new PlacedObject[0]);
        }

        // 8) PO: nothing could be placed in a goal area: a zone is pickable but no surface; a click inside places on the ground
        {
            _objects.Objects.Clear(); var gz = PutAt("goal_area", 1500, 0); _objects.Rebuild();
            SetTool(Tool.Select); Look(1000, 0, G0 + 400, 0, -45); await Frames(4);
            bool picks = PickObject(mid) == gz;
            SetTool(Tool.Place); Hold(Objects.Prefabs.Get("block")); await Frames(4);
            int n0 = _objects.Objects.Count;
            _test.LeftHeld = true; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = mid }); await Frames(2);
            _test.LeftHeld = false; HandleToolInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = mid }); await Frames(2); _test.LeftHeld = null;
            var placed = _objects.Objects.Count > n0 ? _objects.Objects[^1] : null;
            Check("a goal area is selectable, and a block placed inside it lands on the ground (not on the zone's top)", picks && placed != null && placed.Position.Z < gz.Position.Z + 150,
                  $"picks {picks}, placed {placed?.Position}, goal {gz.Position}, status '{_status.Text}'");
            SetTool(Tool.Select);
        }

        // 8b) PO 2026-12-19: a goal area standing on a floor piece: the floor was picked first (volumes went last). The one in
        // front comes first, V goes on to the one behind
        {
            _objects.Objects.Clear();
            var fl = PutAt("floor", 1500, 0); fl.Size = new Vector3(1200, 1200, 20); fl.Position = fl.Position with { Z = (float)(G0 + 10) };
            var gz = PutAt("goal_area", 1500, 0); gz.Position = gz.Position with { Z = (float)(G0 + 20) };
            _objects.Rebuild(); _objects.SetSelection(new PlacedObject[0]);
            SetTool(Tool.Select); Look(1000, 0, G0 + 700, 0, -50); await Frames(4);
            _cycleKey = null; _cycle = 0;
            var first = PickObject(mid);
            CycleAimedObject();
            var second = PickObject(mid);
            Check("goal area on a floor piece: the goal (in front) first, V then the floor", first == gz && second == fl,
                  $"first {first?.PrefabId ?? "none"}, after V {second?.PrefabId ?? "none"}");
            _cycleKey = null; _cycle = 0;
        }

        // 9) feature 10: the editor draws the placed water on the export's 15 cm pixels: a wall face at x -2025 cuts the voxel
        // column -2040..-2010; the drawn water must stop at the face (it ran 15 cm into the wall), as the export's does
        {
            _objects.Objects.Clear(); _water.Bodies.Clear();
            var w = PutAt("wall", -1995, 0, 90); _objects.Rebuild();
            double gz = _dirt.SurfaceUu(-70, 0);
            _water.Bodies.Add(new WaterLayer.Body(-160, -6, -134, 7, gz + 100)); _water.RebuildExactNow(); await Frames(2);   // the exact water (Esc / export)
            var (depth, _) = ExportWaterPixels();
            int cs = Formats.GameUnits.CaptureSize, py = (int)Formats.GameUnits.WorldToPixel(0), last = -1;
            for (int x = 0; x < cs; x++) if (depth[py * cs + x] > 0) last = x;
            double wetEdge = (last - 511) * Formats.GameUnits.CapturePixel;
            var aabb = (_water.FindChild("WaterPixels", false, false) as MeshInstance3D)?.Mesh?.GetAabb();
            double drawnEdge = aabb is Aabb bb ? bb.End.X * 100 : double.NaN;
            Check("the exact water (Esc) is drawn on the export's pixels and stops at a wall face that cuts a 30 cm column (x -2025)",
                  System.Math.Abs(wetEdge + 2025) < 1 && System.Math.Abs(drawnEdge + 2025) < 1, $"export wet to {wetEdge}, drawn to {drawnEdge:0.#}, rebuild {_water.LastPixelMs:0} ms");
            _water.Bodies.Clear(); _water.Rebuild(); _objects.Objects.Clear(); _objects.Rebuild();
        }

        // 10) PO: Pool water in a basin turned 45°: every cell whose centre is clear of the walls is water, and the export keeps
        // all of them (no dry strip along the turned walls); a Box fill of the same basin keeps fewer
        {
            _objects.Objects.Clear(); _water.Bodies.Clear();
            double d = 330 * System.Math.Sqrt(2);
            var corners = new[] { (d, 0.0), (0.0, d), (-d, 0.0), (0.0, -d) };
            for (int i = 0; i < 4; i++)
            {
                var (ax, ay) = corners[i]; var (bx, by) = corners[(i + 1) % 4];
                double ux = (bx - ax) / 660, uy = (by - ay) / 660;
                Piece("wall", ax - ux * 30, ay - uy * 30, bx + ux * 30, by + uy * 30, 300, 60);
            }
            _objects.Rebuild(); await Frames(2);
            _waterDepth = 100;
            FillWater(new Vector2I(0, 0));
            int poolCells = _water.Bodies.Sum(b => (b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1));
            int poolWet = ExportWaterPixels().Depth.Count(v => v > 0);
            var tpw = new TerrainProxy { Kind = TerrainProxy.Kinds.Water, WaterValue = _water.Bodies[^1], WaterBodies = _water.GroupOf(_water.Bodies[^1]) }; FitProxy(tpw);
            Check("Pool fill is one piece: its selection box covers all its rectangles", _water.Bodies.Count > 1 && tpw != null && tpw.WaterBodies.Count == _water.Bodies.Count,
                  $"bodies {_water.Bodies.Count}, in the box {tpw?.WaterBodies?.Count}");
            Check("Pool in a 45° basin: its box is turned like the basin (45°), about 6 x 6 m", Mathf.Abs(tpw.Yaw - 45) < 1.5f && tpw.Size.X < 640 && tpw.Size.Y < 640,
                  $"yaw {tpw.Yaw}, size {tpw.Size.X:0} x {tpw.Size.Y:0}");
            _water.Bodies.Clear();
            var g = _water.Ground(0, 0);
            var (rects, _, _) = ComputeFill(new Vector2I(0, 0), int.MaxValue, rays: 5, clip: new WaterLayer.Body(-40, -40, 40, 40, g + 100));
            _water.Bodies.AddRange(rects);
            int boxWet = ExportWaterPixels().Depth.Count(v => v > 0);
            // inside: a 6 x 6 m square = 36 m² = 1600 cells; cells whose centre is inside it: about that many
            Check("Pool in a 45° basin: the export keeps every filled cell (none dried along the turned walls), more than Box",
                  poolCells > 1450 && poolWet == poolCells && boxWet < poolWet, $"pool cells {poolCells}, exported {poolWet}, box exported {boxWet}");
            _water.Bodies.Clear(); _water.Rebuild(); _objects.Objects.Clear(); _objects.Rebuild();
        }

        _aimOverride = null;
        GD.Print(fails == 0 ? "AIM ALL PASS" : $"AIM {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
