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
            GetViewport().GetTexture().GetImage().SavePng(shot);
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
            GetViewport().GetTexture().GetImage().SavePng(wshot.Replace(".png", "-water.png"));
            // two bodies side by side at different levels (PO: stripes on the side where they meet)
            var keep = _water.Bodies.ToList(); var selKeep = _objects.Selected.ToList(); _objects.SetSelection(new PlacedObject[0]);
            int bx = (int)(2500 / WaterLayer.CellUu);
            _water.Bodies.Add(new WaterLayer.Body(bx, -40, bx + 31, 41, G0 + 120)); _water.Bodies.Add(new WaterLayer.Body(bx + 32, -40, bx + 61, 41, G0 + 60)); _water.Rebuild();
            var ui = _ui.Visible; _ui.Visible = false;
            Look(2500 + 30 * V, -1500, G0 + 500, 75, -20); await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(wshot.Replace(".png", "-stripes.png"));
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
        }

        _aimOverride = null;
        GD.Print(fails == 0 ? "TERRAIN ALL PASS" : $"TERRAIN {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
