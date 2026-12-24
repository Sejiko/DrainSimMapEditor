using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-terrain` (temporary level): brush strokes, blobs, water and dirt areas get a blue box that the tools
/// move / turn / scale within the game's limits; locked axes can't be grabbed; Delete and undo work.</summary>
public partial class EditorScreen
{
    async void TestTerrainEditAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        await Frames(5);
        _focusLost = false;
        double G0 = GroundAt(0, 0), V = GameUnits.Voxel;
        var mid = GetViewport().GetVisibleRect().Size / 2;
        _aimOverride = mid; _objects.Objects.Clear(); _objects.Rebuild();

        // a stroke of 5 balls along X at x 6..9 m, y 0
        double zb = GameUnits.WorldZToVoxel(G0 + 40);
        _dirt.AddStroke(Enumerable.Range(0, 5).Select(i => new DirtAreas.Sphere((600 + i * 75) / V, 0, zb, 3, 7)).ToList());
        await Frames(3);
        SetTool(Tool.Move); Look(750, -500, G0 + 150, 90, -10); await Frames(3);
        SelectAt(mid, false); await Frames(2);
        var tp = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault();
        Check("clicking a brush stroke selects it as a box", tp?.Kind == TerrainProxy.Kinds.Stroke, $"{tp?.Kind}");
        if (tp == null) { GD.Print("TERRAIN 1 FAILED"); GetTree().Quit(1); return; }
        if (App.Arg(_args, "--terrain-shot") is string shot)
        {   // a picture of the blue box and the padlocks (Scale), for the product owner
            SetTool(Tool.Scale); Look(750, -1100, G0 + 300, 90, -12); _aimOverride = mid + new Vector2(0, 250); await Frames(4);
            App.SavePicture(GetViewport(), shot);
            _aimOverride = mid; SetTool(Tool.Move); Look(750, -500, G0 + 150, 90, -10); await Frames(2);
        }
        var before = _dirt.Spheres.Where(s => s.Stroke == 7).Select(s => s.X).ToArray();
        tp.Position += new Vector3(300, 0, 0); await Frames(2);
        var after = _dirt.Spheres.Where(s => s.Stroke == 7).Select(s => s.X).ToArray();
        Check("moving the box moves the whole stroke", after.Length == 5 && after.Zip(before, (a, b) => (a - b) * V).All(d => Mathf.Abs((float)d - 300) < 1), "");
        tp.Yaw = 90; await Frames(2);
        var ys = _dirt.Spheres.Where(s => s.Stroke == 7).Select(s => s.Y * V).ToArray();
        Check("turning the box turns the stroke (now along Y)", ys.Max() - ys.Min() > 250, $"y span {ys.Max() - ys.Min():0}");
        var r0 = _dirt.Spheres.First(s => s.Stroke == 7).R;
        tp.Size = new Vector3(tp.Size.X * 2, tp.Size.Y, tp.Size.Z); await Frames(2);
        var r1 = _dirt.Spheres.First(s => s.Stroke == 7).R;
        Check("scaling one side scales the stroke evenly (balls twice as big)", Mathf.Abs((float)(r1 / r0) - 2) < 0.05f && Mathf.IsEqualApprox(tp.Size.Y / tp.Start.Size.Y, 2, 0.05f), $"r {r0:0.00} -> {r1:0.00}");

        // the locks
        SetTool(Tool.Scale); UpdateGizmo();
        Check("scale: a stroke's own axes are locked, the all-sides handle is not", !AxisAllowed(0) && !AxisAllowed(1) && !AxisAllowed(2) && AxisAllowed(3), "");

        // water: moves in whole 15 cm cells, can't turn
        _objects.SetSelection(new PlacedObject[0]);
        var gv = WaterLayer.CellAt(WorldCoords.FromUnreal(2000, 0, G0));
        _water.Bodies.Add(new WaterLayer.Body(gv.X - 10, gv.Y - 10, gv.X + 11, gv.Y + 11, G0 + 60)); _water.Rebuild();
        SetTool(Tool.Move); Look(2000, -700, G0 + 400, 90, -25); await Frames(3);
        SelectAt(mid, false); await Frames(2);
        var wp = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault();
        Check("clicking water selects it as a box", wp?.Kind == TerrainProxy.Kinds.Water, $"{wp?.Kind}");
        if (App.Arg(_args, "--terrain-shot") is string wshot)
        {   // the water box, for the PO's look at its contrast next to water
            await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            App.SavePicture(GetViewport(), wshot.Replace(".png", "-water.png"));
            // two bodies side by side at different levels (PO: stripes on the side where they meet)
            var keep = _water.Bodies.ToList(); var selKeep = _objects.Selected.ToList(); _objects.SetSelection(new PlacedObject[0]);
            int bx = (int)(2500 / WaterLayer.CellUu);
            _water.Bodies.Add(new WaterLayer.Body(bx, -40, bx + 31, 41, G0 + 120)); _water.Bodies.Add(new WaterLayer.Body(bx + 32, -40, bx + 61, 41, G0 + 60)); _water.Rebuild();
            var ui = _ui.Visible; _ui.Visible = false;
            Look(2500 + 30 * V, -1500, G0 + 500, 75, -20); await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            App.SavePicture(GetViewport(), wshot.Replace(".png", "-stripes.png"));
            _ui.Visible = ui; _water.Bodies.Clear(); _water.Bodies.AddRange(keep); _water.Rebuild(); _objects.SetSelection(selKeep);
            Look(750, -500, G0 + 150, 90, -10); await Frames(3);
        }
        if (wp != null)
        {
            var b0 = wp.WaterValue;
            wp.Position += new Vector3(100, 0, 0); await Frames(2);   // 1 m: 7 water cells (6.67)
            var b1 = wp.WaterValue;
            Check("moving water shifts it by whole 15 cm cells", b1.X0 - b0.X0 == 7 && b1.X1 - b0.X1 == 7 && Mathf.Abs(wp.Position.X - (float)((b1.X0 + b1.X1 + 1) * WaterLayer.CellUu / 2)) < 0.5f, $"{b0.X0}..{b0.X1} -> {b1.X0}..{b1.X1}, box x {wp.Position.X:0.0} want {(b1.X0 + b1.X1 + 1) * WaterLayer.CellUu / 2:0.0}");
            wp.Yaw = 30; await Frames(2);
            SetTool(Tool.Rotate); UpdateGizmo();
            Check("water can't turn: the turn is undone and the rings are locked", wp.Yaw == 0 && !AxisAllowed(0) && !AxisAllowed(2), $"yaw {wp.Yaw}");
            wp.Position += new Vector3(0, 0, 40); await Frames(2);
            Check("raising the box raises the water level", Mathf.Abs((float)(wp.WaterValue.Level - (G0 + 100))) < 1, $"level {wp.WaterValue.Level - G0:0}");
            // delete and undo
            int nw = _water.Bodies.Count;
            DeleteSelection(); await Frames(2);
            bool gone = _water.Bodies.Count == nw - 1;
            UndoRedo(false); await Frames(2);
            Check("Delete removes the selected water, Ctrl+Z brings it back", gone && _water.Bodies.Count == nw, $"{nw} -> gone {gone} -> {_water.Bodies.Count}");
        }

        // a dirt area: whole columns, its top with the box
        _objects.SetSelection(new PlacedObject[0]); _water.Bodies.Clear(); _water.Rebuild();
        var av = DirtAreas.VoxelAt(WorldCoords.FromUnreal(-1500, 0, G0));
        _dirt.Add(new DirtAreas.Area(av.X - 4, av.Y - 4, av.X + 4, av.Y + 4, 100)); await Frames(2);
        SetTool(Tool.Move); Look(-1500, -800, G0 + 400, 90, -25); await Frames(3);
        SelectAt(mid, false); await Frames(2);
        var ap = _objects.Selected.OfType<TerrainProxy>().FirstOrDefault();
        Check("clicking a dirt area selects it as a box", ap?.Kind == TerrainProxy.Kinds.Area, $"{ap?.Kind}");
        if (ap != null)
        {
            ap.Size = new Vector3(ap.Size.X + 60, ap.Size.Y, ap.Size.Z + 50); ap.Position += new Vector3(30, 0, 25); await Frames(2);
            var a1 = ap.AreaValue;
            Check("resizing a dirt area: 2 columns wider, 50 cm higher", a1.X1 - a1.X0 == 10 && Mathf.Abs((float)a1.Raise - 150) < 1, $"{a1}");
            // PO: moving a dirt area stretched it (up: taller from the ground; half a column across: one column wider).
            // Moving keeps its size and height above the ground; only Scale changes them.
            ap.Start = ap.Applied = (ap.Position, ap.Size, ap.Yaw, ap.Pitch, ap.Roll);
            ap.StartRaise = _dirt.RaiseOf(a1);
            foreach (var (dx, dz) in new[] { (45f, 120f), (-15f, -60f), (75f, 300f) })
            {
                var prev = ap.AreaValue; var sz = ap.Size;
                ap.Position += new Vector3(dx, 0, dz); await Frames(2);
                var a2 = ap.AreaValue;
                Check($"moving a dirt area ({dx:+0;-0} cm across, {dz:+0;-0} cm up): same size and height",
                      a2.X1 - a2.X0 == prev.X1 - prev.X0 && a2.Y1 - a2.Y0 == prev.Y1 - prev.Y0 && a2.Y0 == prev.Y0
                      && Mathf.Abs((float)(_dirt.RaiseOf(a2) - _dirt.RaiseOf(prev))) < 1 && ap.Size.IsEqualApprox(sz),
                      $"{prev} -> {a2}, box {sz} -> {ap.Size}");
            }
            {   // the same with the gizmo: the red arrow dragged across; the up arrow is locked for a dirt area
                var prev = ap.AreaValue; double raise0 = _dirt.RaiseOf(prev);
                UpdateGizmo(); int hx = _handles.FindIndex(h => h.Axis == 0);
                bool zLocked = !AxisAllowed(2) && AxisAllowed(0);
                if (hx >= 0)
                {
                    _aimOverride = _handles[hx].Screen[1]; UpdateGizmo(); _hotHandle = _handles.FindIndex(h => h.Axis == 0);
                    bool dragging = StartGizmoDrag();
                    for (int k = 1; k <= 10; k++) { FeedGizmoDrag(new Vector2(25, 0)); await Frames(1); }   // small steps, like a mouse
                    EndGizmoDrag(); await Frames(2);
                    var a3 = ap.AreaValue;
                    Check("gizmo drag of a dirt area: moves by whole columns, same size and height; up arrow locked",
                          dragging && zLocked && a3.X0 != prev.X0 && a3.X1 - a3.X0 == prev.X1 - prev.X0 && a3.Y0 == prev.Y0 && a3.Y1 == prev.Y1 && Mathf.Abs((float)(_dirt.RaiseOf(a3) - raise0)) < 1,
                          $"dragging {dragging}, z locked {zLocked}: {prev} -> {a3}");
                }
                else Check("gizmo drag of a dirt area: an X arrow", false);
            }
        }

        {   // PO: B in the dirt area tool: a flush (level) top instead of one that follows what lies under it
            _objects.SetSelection(new PlacedObject[0]); _aimOverride = null;
            var fv = DirtAreas.VoxelAt(WorldCoords.FromUnreal(3000, 2000, G0));
            _dirt.Add(new DirtAreas.Area(fv.X - 6, fv.Y - 5, fv.X - 1, fv.Y + 5, 150)); await Frames(2);   // a 1.5 m step under the left half
            void PressB() { Input.ParseInputEvent(new InputEventKey { Keycode = Key.B, PhysicalKeycode = Key.B, Pressed = true }); Input.FlushBufferedEvents();
                            Input.ParseInputEvent(new InputEventKey { Keycode = Key.B, PhysicalKeycode = Key.B, Pressed = false }); Input.FlushBufferedEvents(); }
            // a new sweep over other dirt: one level top (playtest 2); B only on selections
            SetTool(Tool.Dirt); await Frames(); PressB(); await Frames();
            _dirtCornerZ = double.NaN; _dirtWheelRaise = double.NaN;
            var area = MakeDirt(new Vector2I(fv.X - 10, fv.Y - 3), new Vector2I(fv.X + 6, fv.Y + 3));
            Check("Dirt tool: a sweep over other dirt gets one level top above it; B does nothing to it", area.Flat && System.Math.Abs(area.Raise - 150 - _dirt.RaiseUu) < 1 && !_crosshair.Chips.Any(c => c.Key == "B"), string.Join(", ", _crosshair.Chips.Select(c => $"{c.Key} {c.What}")));
            area = area with { Solid = false, Flat = false, Raise = _dirt.RaiseUu };   // an area of an older level: it stacks on the dirt under it (a new one stands on the ground)
            _dirt.Add(area); await Frames(2);
            System.Collections.Generic.List<double> Tops() { int i = _dirt.Areas.IndexOf(_dirt.Areas.First(x => x.X0 == area.X0 && x.Y0 == area.Y0 && x.X1 == area.X1)); var t = new System.Collections.Generic.List<double>();
                                  var a = _dirt.Areas[i]; for (int x = a.X0; x <= a.X1; x++) for (int y = a.Y0; y <= a.Y1; y++) t.Add(_dirt.TopUu(i, x, y)); return t; }
            var t0 = Tops();
            // select it as a box and press B
            SetTool(Tool.Select); await Frames();
            var fp = new TerrainProxy { Kind = TerrainProxy.Kinds.Area, AreaValue = area, PrefabId = "", Material = "" }; FitProxy(fp);
            _objects.SetSelection(new PlacedObject[] { fp }); UpdateKeymap(); await Frames();
            var chips = string.Join(", ", _crosshair.Chips.Select(c => $"{c.Key} {c.What}"));
            bool chip = _crosshair.Chips.Any(c => c.Key == "B" && c.What == "flush top / follow ground");
            PressB(); await Frames(2);
            var flat = fp.AreaValue; var tops = Tops();
            double want = G0 + 150 + _dirt.RaiseUu;
            Check("Selected dirt area, B: flush top, level over the step (raise above its highest ground)", flat.Flat && t0.Max() - t0.Min() > 100 && tops.All(t => System.Math.Abs(t - want) < 1),
                  $"flat {flat.Flat}, before {t0.Min() - G0:0}..{t0.Max() - G0:0}, after {tops.Min() - G0:0}..{tops.Max() - G0:0} want {want - G0:0}");
            Check("Selected dirt area: the key list says B flush top / follow ground (PO)", chip, chips);
            Check("Selected dirt area, B: its box spans the level top down to the ground", System.Math.Abs(fp.Position.Z + fp.Size.Z / 2 - want) < 1 && fp.Position.Z - fp.Size.Z / 2 <= G0 + 1,
                  $"box {fp.Position.Z - fp.Size.Z / 2 - G0:0}..{fp.Position.Z + fp.Size.Z / 2 - G0:0}");
            Look(3000, 600, G0 + 500, 90, -20); await Frames(3);
            if (System.Environment.GetEnvironmentVariable("DSME_SHOTS") is string sd)
            {   for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(sd, "terrain"));
                App.SavePicture(GetViewport(), System.IO.Path.Combine(sd, "terrain", "dirt_flush_top.png")); }
            PressB(); await Frames(2);
            var back0 = Tops();
            Check("Selected dirt area, B again: follows the ground again", !fp.AreaValue.Flat && back0.Max() - back0.Min() > 100, $"{back0.Min() - G0:0}..{back0.Max() - G0:0}");
            UndoRedo(false); await Frames(2);
            Check("Ctrl+Z brings the flush top back", _dirt.Areas.Any(x => x.X0 == area.X0 && x.Y0 == area.Y0 && x.Flat), "");
            // saved and loaded
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dsme-flat-{System.Environment.ProcessId}");
            System.IO.Directory.CreateDirectory(dir);
            var proj = LevelProject.Create(dir, "Flat test", "", 0); proj.Areas.Add(flat); proj.Save(0);
            var back = LevelProject.Load(proj.Folder);
            Check("Dirt area: flush top is kept in the level file", back.Areas.Count == 1 && back.Areas[0].Flat, $"{back.Areas.FirstOrDefault()}");
            System.IO.Directory.Delete(dir, true);
        }

        {   // PO: "nothing to compute" while editing dirt: one more area on a level with 3000 (an imported map)
            _objects.SetSelection(new PlacedObject[0]);
            _dirt.Areas.Clear(); _dirt.Spheres.Clear();
            var rnd = new System.Random(7);
            for (int i = 0; i < 3000; i++) { int x = rnd.Next(-480, 470), y = rnd.Next(-480, 470); _dirt.Areas.Add(new DirtAreas.Area(x, y, x + rnd.Next(1, 6), y + rnd.Next(1, 6), rnd.Next(20, 200))); }
            var sw = System.Diagnostics.Stopwatch.StartNew(); _dirt.Rebuild(); double load = sw.Elapsed.TotalMilliseconds;
            await Frames(3);
            double add = 1e9, frame = 1e9, remove = 1e9;
            for (int t = 0; t < 3; t++)
            {   // the best of three: the other tests run at the same time
                sw.Restart(); _dirt.Add(new DirtAreas.Area(10, 10, 30, 30, 100)); add = System.Math.Min(add, sw.Elapsed.TotalMilliseconds);
                sw.Restart(); await Frames(1); frame = System.Math.Min(frame, sw.Elapsed.TotalMilliseconds);
                sw.Restart(); _dirt.RemoveArea(_dirt.Areas.Count - 1); remove = System.Math.Min(remove, sw.Elapsed.TotalMilliseconds);
                await Frames(1);
            }
            GD.Print($"[dirt timing] 3000 areas: build {load:0} ms, add one {add:0.0} ms, next frame {frame:0.0} ms, remove one {remove:0.0} ms");
            Check("dirt: one more area on a level with 3000 is quick (under 30 ms)", add < 30 && remove < 30, $"add {add:0.0} ms, remove {remove:0.0} ms, next frame {frame:0.0} ms");
            Check("dirt: only the area that changed and its neighbours were drawn again", _dirt.LastRebuiltAreas <= 10, $"{_dirt.LastRebuiltAreas}");
            // stacked: B lies on A; A gets higher -> B's top (and mesh) goes up although B itself did not change
            _dirt.Areas.Clear(); _dirt.Rebuild();
            _dirt.Areas.Add(new DirtAreas.Area(100, 100, 110, 110, 100)); _dirt.Areas.Add(new DirtAreas.Area(105, 105, 115, 115, 100)); _dirt.Areas.Add(new DirtAreas.Area(108, 108, 120, 120, 100));
            _dirt.Rebuild();
            float top0 = _dirt.AreaMeshBounds(2)?.End.Y ?? float.NaN;
            _dirt.Areas[0] = _dirt.Areas[0] with { Raise = 300 }; _dirt.Rebuild();
            float top1 = _dirt.AreaMeshBounds(2)?.End.Y ?? float.NaN;
            Check("dirt: a change under stacked dirt redraws what lies on it (two deep)", top1 - top0 > 1.9f, $"top of the third {top0:0.00} -> {top1:0.00} m");
            _dirt.Areas.Clear(); _dirt.Rebuild();
        }

        _aimOverride = null;
        GD.Print(fails == 0 ? "TERRAIN ALL PASS" : $"TERRAIN {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
