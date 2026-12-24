using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-block-snap`: blocks placed next to blocks sit flush (no gap, no overlap) and on the 15 cm water grid,
/// aimed at the ground beside a block or at its side (PO: "blocks don't line up and off grid sometimes").</summary>
public partial class EditorScreen
{
    async void TestBlockSnapAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            await Frames(5);
            _objects.Objects.Clear(); _water.Bodies.Clear(); _objects.Rebuild();
            float g = WaterGrid;
            bool OnGrid(float v) => Mathf.Abs(v - Mathf.Round(v / g) * g) < 0.5f;
            bool EdgesOnGrid(PlacedObject o) => OnGrid(o.Position.X - o.Size.X / 2) && OnGrid(o.Position.Y - o.Size.Y / 2);
            double G0 = GroundAt(0, 0);
            var block = Prefabs.Get("block");

            // the first block, placed through the tool (aimed at the ground at 0,0)
            void LookDownAt(double x, double y) => _camera.Set(WorldCoords.FromUnreal(x - 400, y, G0 + 500), WorldCoords.YawFromUnreal(0), Mathf.DegToRad(-50));
            void AimAt(double x, double y, double z) => _aimOverride = _camera.UnprojectPosition(WorldCoords.FromUnreal(x, y, z));
            Hold(block);
            LookDownAt(0, 0); await Frames();
            AimAt(3, 4, G0); await Frames(); UpdateGhost();
            PlaceHeld(); await Frames();
            var a = _objects.Objects.Last();
            Check("first block: edges on the grid", EdgesOnGrid(a), $"{a.Position} size {a.Size}");

            // the next one aimed at the ground just beside it (+X), a little off: flush against it
            foreach (var (dx, dy, what) in new[] { (a.Size.X / 2 + 40, 10f, "+X 40 cm out"), (a.Size.X / 2 + 70, -20f, "+X 70 cm out"), (5f, -(a.Size.Y / 2 + 45), "-Y 45 cm out"), (a.Size.X / 2 + 10, 0f, "+X 10 cm out (overlapping)") })
            {
                // look from the aimed side, so the ground beside the block is in view and not hidden behind it
                var outDir = new Vector2(dx, dy).Normalized();
                var eye = new Vector2(a.Position.X + dx, a.Position.Y + dy) + outDir * 400;
                _camera.Set(WorldCoords.FromUnreal(eye.X, eye.Y, G0 + 500), WorldCoords.YawFromUnreal(Mathf.RadToDeg(Mathf.Atan2(-outDir.Y, -outDir.X))), Mathf.DegToRad(-50));
                await Frames();
                AimAt(a.Position.X + dx, a.Position.Y + dy, G0); await Frames(); UpdateGhost();
                var gh = _ghost;
                float gapX = Mathf.Abs(gh.Position.X - a.Position.X) - (gh.Size.X + a.Size.X) / 2;
                float gapY = Mathf.Abs(gh.Position.Y - a.Position.Y) - (gh.Size.Y + a.Size.Y) / 2;
                bool flush = (Mathf.Abs(gapX) < 0.5f && Mathf.Abs(gh.Position.Y - a.Position.Y) < 0.5f)
                          || (Mathf.Abs(gapY) < 0.5f && Mathf.Abs(gh.Position.X - a.Position.X) < 0.5f);
                Check($"ground beside a block ({what}): flush and in line", flush, $"ghost {gh.Position} gap x {gapX:0.0} y {gapY:0.0}");
                Check($"ground beside a block ({what}): on the grid", EdgesOnGrid(gh), $"{gh.Position}");
            }

            // a long wall-like block (3 x 1 m) and a 1 m block aimed at its side, part way along: on the grid
            var longOne = PlacedObject.Create(block, new Vector3(0, 600, 0));
            longOne.Size = new Vector3(300, 105, 105); longOne.Position = new Vector3(0, 600, (float)G0 + 52.5f);
            AlignToWaterGrid(longOne, size: true);
            _objects.Objects.Add(longOne); _objects.Rebuild(); await Frames();
            LookDownAt(0, 600); await Frames();
            AimAt(longOne.Position.X + 37, longOne.Position.Y - longOne.Size.Y / 2 - 1, G0 + 50); await Frames(); UpdateGhost();
            Check("side of a longer block: on the grid", _ghost != null && EdgesOnGrid(_ghost), $"{_ghost?.Position} size {_ghost?.Size} long {longOne.Position} {longOne.Size} hint {_placeHint} picked {PickObject(_aimOverride.Value)?.PrefabId}");

            // two long blocks at 90° (PO: "blocks 90 degree to each other won't connect"): aimed at the side of the first,
            // the held one keeps its turn and its end sits flush against that side (a T); aimed near the first's end: an L
            _objects.Objects.Remove(longOne); _objects.Rebuild(); await Frames();
            var bar = PlacedObject.Create(block, new Vector3(0, 1500, 0));
            bar.Size = new Vector3(300, 105, 105); bar.Position = new Vector3(0, 1500, (float)G0 + 52.5f);
            AlignToWaterGrid(bar, size: true);
            _objects.Objects.Add(bar); _objects.Rebuild(); await Frames();
            Hold(block); _template.Size = new Vector3(300, 105, 105); _template.Yaw = 90; _followYaw = null;
            foreach (var (ax, what) in new[] { (0f, "middle of the side (T)"), (120f, "near the end of the side (L)") })
            {
                var aimP = new Vector3(bar.Position.X + ax, bar.Position.Y - bar.Size.Y / 2 - 1, (float)G0 + 50);
                _camera.Set(WorldCoords.FromUnreal(aimP.X, aimP.Y - 500, G0 + 300), WorldCoords.YawFromUnreal(90), Mathf.DegToRad(-25));
                await Frames();
                AimAt(aimP.X, aimP.Y, aimP.Z); await Frames(); UpdateGhost();
                var gh = _ghost;
                bool turned = gh != null && Mathf.Abs(Mathf.PosMod(gh.Yaw - 90 + 45, 180) - 45) < 0.5f;
                // turned 90°: its world footprint is 105 along X, 300 along Y; its +Y end touches the bar's -Y side
                float endGap = gh == null ? 999 : (bar.Position.Y - bar.Size.Y / 2) - (gh.Position.Y + gh.Size.X / 2);
                Check($"90° block at the {what}: keeps its turn", turned, $"yaw {gh?.Yaw}");
                Check($"90° block at the {what}: flush against the side", Mathf.Abs(endGap) < 0.5f, $"gap {endGap:0.0}, ghost {gh?.Position}");
                Check($"90° block at the {what}: on the grid", gh != null && OnWaterGrid(gh), $"{gh?.Position}");
            }

            // a goal area is no surface: a block aimed at the ground inside it lands on the ground, not on the box
            Hold(Prefabs.Get("goal_area"));
            LookDownAt(2000, 0); await Frames();
            AimAt(2000, 0, G0); await Frames(); UpdateGhost(); PlaceHeld(); await Frames();
            var goal = _objects.Objects.Last();
            Hold(block);
            AimAt(2000 + 50, 30, G0); await Frames(); UpdateGhost();
            float bottom = _ghost == null ? float.NaN : _ghost.Position.Z - _ghost.HalfHeightUu();
            Check("inside a goal area a block stands on the ground", _ghost != null && Mathf.Abs(bottom - (float)GroundAt(_ghost.Position.X, _ghost.Position.Y)) < 2,
                  $"bottom {bottom:0.0} ground {GroundAt(2050, 30):0.0} goal {goal.Position} size {goal.Size}");
            // the goal itself: its box stands on the ground (bottom at the ground) when placed
            var gc = goal.Position.Z;
            // E on the goal, the name field focused: Shift (a capital letter) must not fly the camera down
            SetTool(Tool.Select); _objects.SetSelection(new[] { goal }); 
            AimAt(goal.Position.X, goal.Position.Y, goal.Position.Z + 50); await Frames();
            OpenObjectSettings(); await Frames();
            var field = _props.FindChildren("*", "LineEdit", true, false).Cast<LineEdit>().FirstOrDefault()
                     ?? (Control)_props.FindChildren("*", "TextEdit", true, false).Cast<TextEdit>().FirstOrDefault();
            field?.GrabFocus(); await Frames();
            var camBefore = _camera.GlobalPosition;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = true });
            for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            float sank = camBefore.Y - _camera.GlobalPosition.Y;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = false });
            Check("E open, typing: Shift does not fly the camera down", field != null && _propsDialog.Visible && Mathf.Abs(sank) < 0.01f,
                  $"field {field?.GetType().Name}, dialog {_propsDialog.Visible}, sank {sank:0.000} m");
            // E open, nothing focused: Shift still does not fly down (PO: block it while E is open)
            GetViewport().GuiReleaseFocus(); _propsDialog.GetViewport()?.GuiReleaseFocus(); await Frames();
            camBefore = _camera.GlobalPosition;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = true });
            for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            float sank2 = camBefore.Y - _camera.GlobalPosition.Y;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = false });
            Check("E open, no field focused: Shift does not fly the camera down", _propsDialog.Visible && Mathf.Abs(sank2) < 0.01f, $"sank {sank2:0.000} m");
            _propsDialog.Hide(); await Frames(); _camera.AnyFocus = true;
            camBefore = _camera.GlobalPosition;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = true });
            for (int i = 0; i < 30 || i < 400 && camBefore.Y - _camera.GlobalPosition.Y <= 0.05f; i++)
            {   // (30 frames can be over in no time; another test's window that takes the focus lets go of all keys)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!Input.IsPhysicalKeyPressed(Key.Shift)) Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = true });
            }
            float sank3 = camBefore.Y - _camera.GlobalPosition.Y;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = false });
            Check("E closed: Shift flies down again", sank3 > 0.05f, $"sank {sank3:0.000} m");
            GD.Print($"goal placed at z {gc:0.0}, ground {G0:0.0}, raise {(goal.Settings != null && goal.Settings.TryGetValue("Raise", out var rz) ? rz : 0)}");
            if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--shot-dialog=")) is string sd)
            {   // the base world warning, for a look at its style
                Ui.Widgets.Confirm(this, "Change base world?", BaseWorldWarning(1), $"Switch to {BaseWorlds.Get(1).Name}", () => { });
                for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(sd["--shot-dialog=".Length..]);
            }
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); fails++; }
        GD.Print(fails == 0 ? "BLOCK SNAP OK" : $"BLOCK SNAP FAILED ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
