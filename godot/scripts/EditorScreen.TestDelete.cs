using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-delete` (on an opened level): deletes every object with the Delete tool and with the Del key, then
/// removes water by aiming at its surface, all through the viewport's full input path (GUI included), like real clicks.
/// Prints PASS / FAIL with counts.</summary>
public partial class EditorScreen
{
    async void TestDeleteAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 2) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Push(InputEvent ev) => GetViewport().PushInput(ev, true);
        void Click(Vector2 at, MouseButton b = MouseButton.Left)
        {
            Push(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = at, GlobalPosition = at });
            Push(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = at, GlobalPosition = at });
        }
        void KeyTap(Key k)
        {
            Push(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
            Push(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
        }
        // camera 7 m off the point, 30° down, facing it; the point lands in the screen centre
        void LookAt(Vector3 p, float fromYaw)
        {
            float r = 700, yaw = Mathf.DegToRad(fromYaw), pitch = Mathf.DegToRad(30);
            var eye = p - new Vector3(Mathf.Cos(yaw) * Mathf.Cos(pitch), Mathf.Sin(yaw) * Mathf.Cos(pitch), -Mathf.Sin(pitch)) * r;
            _camera.Set(WorldCoords.FromUnreal(eye.X, eye.Y, eye.Z), WorldCoords.YawFromUnreal(fromYaw), -pitch);
        }
        for (int i = 0; i < 20; i++) await Frames(1);
        _focusLost = false;
        var centre = GetViewport().GetVisibleRect().Size / 2;
        var saved = _objects.Objects.Select(o => o.Clone()).ToList();
        if (saved.Count < 6) { GD.Print($"FAIL the test level has {saved.Count} objects; --test-delete needs a level with at least 6 (DSME_TEST_MAP)"); GetTree().Quit(1); return; }

        // F11 in the editor: fullscreen on, then off again (also with a tool and the mouse captured)
        {
            var m0 = DisplayServer.WindowGetMode();
            KeyTap(Key.F11); await Frames(6);
            var m1 = DisplayServer.WindowGetMode();
            KeyTap(Key.F11); await Frames(6);
            var m2 = DisplayServer.WindowGetMode();
            bool F(DisplayServer.WindowMode m) => m == DisplayServer.WindowMode.Fullscreen;
            Check("F11 in the editor toggles fullscreen", F(m1) != F(m0) && F(m2) == F(m0), $"{m0} -> {m1} -> {m2}");
        }

        // 1) Delete tool, one click per object, aimed at its middle, clicking at the speed of a person (a few frames apart)
        SetTool(Tool.Delete);
        int n = _objects.Objects.Count, gone = 0; var missed = new System.Collections.Generic.List<string>();
        for (int guard = 0; _objects.Objects.Count > 0 && guard < 3 * n; guard++)
        {   // aim at the first one left (a piece in front of it may go first: that still counts as one deletion)
            var o = _objects.Objects[0];
            var c = o.Position + o.TurnedOffset();
            LookAt(c, 40);
            await Frames(3);
            _aimOverride = Screen(c);
            int before = _objects.Objects.Count;
            Click(_aimOverride.Value);
            await Frames(3);
            if (_objects.Objects.Count == before - 1) gone++;
            else missed.Add($"{o.PrefabId} status='{_status.Text}'");
        }
        Check($"delete tool: every click deleted one object ({gone} clicks, {_objects.Objects.Count} of {n} left)", missed.Count == 0 && _objects.Objects.Count == 0, string.Join(" | ", missed.Take(4)));

        // 2) Del key with nothing selected: the aimed object
        _objects.Objects.Clear(); _objects.Objects.AddRange(saved.Select(o => o.Clone())); _objects.Rebuild(); await Frames();
        SetTool(Tool.Select);
        gone = 0; missed.Clear(); n = _objects.Objects.Count;
        for (int guard = 0; _objects.Objects.Count > 0 && guard < 3 * n; guard++)
        {
            var o = _objects.Objects[0];
            var c = o.Position + o.TurnedOffset();
            LookAt(c, 220);
            await Frames(3);
            _aimOverride = Screen(c);
            int before = _objects.Objects.Count;
            KeyTap(Key.Delete);
            await Frames(3);
            if (_objects.Objects.Count == before - 1) gone++;
            else missed.Add($"{o.PrefabId} selected={_objects.Selected.Count} status='{_status.Text}'");
        }
        Check($"Del key: every press deleted one object ({gone} presses, {_objects.Objects.Count} of {n} left)", missed.Count == 0 && _objects.Objects.Count == 0, string.Join(" | ", missed.Take(4)));

        // 2b) Del key after a size was typed into the properties panel (its field keeps the keyboard), then a click in the view
        _objects.Objects.Clear(); _objects.Objects.AddRange(saved.Select(o => o.Clone())); _objects.Rebuild(); await Frames();
        SetTool(Tool.Select);
        {
            var a = _objects.Objects[3]; var ca = a.Position + a.TurnedOffset();
            LookAt(ca, 220); await Frames(3);
            _aimOverride = Screen(ca); Click(_aimOverride.Value); await Frames(2);
            var field = _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().FirstOrDefault();
            field?.GetLineEdit().GrabFocus(); await Frames(2);
            var b = _objects.Objects[5]; var cb = b.Position + b.TurnedOffset();
            LookAt(cb, 220); await Frames(5);
            _aimOverride = Screen(cb);
            Click(_aimOverride.Value); await Frames(2);   // select the next one in the view
            KeyTap(Key.Delete); await Frames(3);
            Check("Del key after typing in the properties panel and clicking in the view", field != null && !_objects.Objects.Contains(b),
                  $"field {field != null}, focus {GetViewport().GuiGetFocusOwner()?.GetType().Name ?? "none"}, status '{_status.Text}'");
        }

        // 3) water: a pool of water on a floor slab; aim at the surface from steep and shallow angles
        _objects.Objects.Clear(); _objects.Objects.AddRange(saved.Select(o => o.Clone())); _objects.Rebuild(); await Frames();
        var floorAt = new Vector3(0, 0, (float)GroundAt(0, 0));
        int waterOk = 0, waterTries = 0; missed.Clear();
        foreach (var (tool, yaw, pitchDist) in new[] { (Tool.Delete, 0f, 0f), (Tool.Delete, 90f, 1f), (Tool.Water, 180f, 0f), (Tool.Water, 270f, 1f), (Tool.Select, 45f, 1f) })
        {
            var v = DirtAreas.VoxelAt(WorldCoords.FromUnreal(floorAt.X, floorAt.Y, floorAt.Z));
            _water.Bodies.Clear();
            _water.Bodies.Add(new WaterLayer.Body(v.X - 10, v.Y - 10, v.X + 10, v.Y + 10, floorAt.Z + 80));   // 6 x 6 m, 80 cm deep
            _water.Rebuild(); await Frames();
            var surf = new Vector3(floorAt.X + 100, floorAt.Y + 50, floorAt.Z + 80);
            float r = pitchDist > 0 ? 1200 : 500, pitch = Mathf.DegToRad(pitchDist > 0 ? 12 : 45), yr = Mathf.DegToRad(yaw);
            var eye = surf - new Vector3(Mathf.Cos(yr) * Mathf.Cos(pitch), Mathf.Sin(yr) * Mathf.Cos(pitch), -Mathf.Sin(pitch)) * r;
            _camera.Set(WorldCoords.FromUnreal(eye.X, eye.Y, eye.Z), WorldCoords.YawFromUnreal(yaw), -pitch);
            SetTool(tool); await Frames(3);
            _aimOverride = Screen(surf);
            waterTries++;
            if (tool == Tool.Water) Click(_aimOverride.Value, MouseButton.Right);
            else if (tool == Tool.Delete) Click(_aimOverride.Value);
            else KeyTap(Key.Delete);
            await Frames(3);
            if (_water.Bodies.Count == 0) waterOk++;
            else missed.Add($"{tool} {(pitchDist > 0 ? "shallow" : "steep")}: '{_status.Text}'");
        }
        Check($"water: removed {waterOk} of {waterTries} times by aiming at its surface", waterOk == waterTries, string.Join(" | ", missed));

        // 4) a pool: water over a floor slab; the delete tool aimed at the water takes the water, not the floor under it
        {
            var v = DirtAreas.VoxelAt(WorldCoords.FromUnreal(floorAt.X, floorAt.Y, floorAt.Z));
            _objects.Objects.Clear();
            var slab = PutAt("floor", floorAt.X + 100, floorAt.Y + 50); _objects.Rebuild();
            _water.Bodies.Clear();
            _water.Bodies.Add(new WaterLayer.Body(v.X - 10, v.Y - 10, v.X + 10, v.Y + 10, floorAt.Z + 80));
            _water.Rebuild(); await Frames();
            var surf = new Vector3(floorAt.X + 100, floorAt.Y + 50, floorAt.Z + 80);
            LookAt(surf, 0); SetTool(Tool.Delete); await Frames(3);
            _aimOverride = Screen(surf);
            Click(_aimOverride.Value); await Frames(3);
            bool first = _water.Bodies.Count == 0 && _objects.Objects.Contains(slab);
            Click(_aimOverride.Value); await Frames(3);
            Check("pool: the first click takes the water, the second the floor under it", first && !_objects.Objects.Contains(slab), $"status '{_status.Text}'");
        }

        GD.Print(fails == 0 ? "DELETE ALL PASS" : $"DELETE {fails} FAILED");
        GetTree().Quit();
    }
}
