using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-wheel` (on an opened level): the Q toolbelt through the viewport's full input path (GUI included), before
/// and after placing a wall and zooping it into a row. Prints PASS / FAIL.</summary>
public partial class EditorScreen
{
    async void TestWheelAndQuit()
    {
        if (_objects.Objects.Count == 0) { GD.Print("FAIL the test level has no objects; --test-wheel needs walls in it (DSME_TEST_MAP)"); GetTree().Quit(1); return; }
        void Push(InputEvent ev) => GetViewport().PushInput(ev, true);
        void Key(Key k, bool down) => Push(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
        var centre = GetViewport().GetVisibleRect().Size / 2;
        void Mouse(MouseButton b, bool down) => Push(new InputEventMouseButton { ButtonIndex = b, Pressed = down, Position = centre, GlobalPosition = centre });
        void Move(Vector2 rel) => Push(new InputEventMouseMotion { Relative = rel, Position = centre, GlobalPosition = centre });
        async Task<string> TapQ()
        {
            Key(Godot.Key.Q, true); await ProcessFrames(2);
            string r = $"open {_wheel.Visible}, focus {GetViewport().GuiGetFocusOwner()?.GetType().Name ?? "none"}, tool {_tool}";
            Key(Godot.Key.Q, false); await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout);
            return r;
        }
        for (int i = 0; i < 20; i++) await ProcessFrames(1);
        _focusLost = false;
        _camera.Set(WorldCoords.FromUnreal(-600, 0, GroundAt(0, 0) + 400), WorldCoords.YawFromUnreal(0), Mathf.DegToRad(-30));
        await ProcessFrames(3);

        var r0 = await TapQ();
        Check("Q opens the toolbelt at the start", r0.StartsWith("open True"), r0);

        // 3.1: the held wall's length lies across the view (broad side to the player) until the wheel turns it
        Hold(Objects.Prefabs.Get("wall"));
        foreach (float deg in new[] { 0f, 90f, 180f, 270f, 44f, 46f })
        {
            _camera.Set(_camera.GlobalPosition, Mathf.DegToRad(deg), Mathf.DegToRad(-30)); await ProcessFrames(2);
            var fwd = -_camera.GlobalBasis.Z; var view = new Vector3(fwd.X, fwd.Z, 0).Normalized();   // Unreal X/Y
            float along = Mathf.Abs(_template.UnrealAxes().X.Dot(view));
            Check($"held wall faces the view at camera yaw {deg}°", along < 0.75f, $"|X·view| {along:0.00}, yaw {_template.Yaw}");
        }
        float y0 = _template.Yaw; OnWheel(1); await ProcessFrames(1); float y1 = _template.Yaw;
        _camera.Set(_camera.GlobalPosition, Mathf.DegToRad(135), Mathf.DegToRad(-30)); await ProcessFrames(3);
        Check("a wheel turn fixes the held wall's turn", Mathf.IsEqualApprox(_template.Yaw, y1) && !Mathf.IsEqualApprox(y0, y1), $"{y0} -> {y1} -> {_template.Yaw}");
        _camera.Set(WorldCoords.FromUnreal(-600, 0, GroundAt(0, 0) + 400), WorldCoords.YawFromUnreal(0), Mathf.DegToRad(-30));
        Hold(Objects.Prefabs.Get("wall"));
        await ProcessFrames(4);
        _aimOverride = centre;
        _test.LeftHeld = true;
        Mouse(MouseButton.Left, true); await ProcessFrames(2);
        var s0 = _zoopStart;
        for (int i = 1; i <= 20 && s0 != null; i++)
        {
            Move(new Vector2(6, 0));
            _aimOverride = Screen(s0.Position + new Vector3(i * 0.15f * s0.Size.X, 0, -s0.Size.Z / 2)); await ProcessFrames(1);
        }
        _test.LeftHeld = false;
        Mouse(MouseButton.Left, false); await ProcessFrames(3);
        _test.LeftHeld = null; _aimOverride = null;
        Check("the zoop placed a row", _objects.Objects.Count > 1, $"{_objects.Objects.Count} objects, status '{_status.Text}'");
        var r1 = await TapQ();
        Check("Q opens the toolbelt after zooping a wall", r1.StartsWith("open True"), r1);

        Key(Godot.Key.Q, true); await ProcessFrames(2);
        bool heldOpen = _wheel.Visible; Key(Godot.Key.Q, false); await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout);
        Check("Q held opens it after zooping", heldOpen, $"tool {_tool}");
        Check("a quick press closes it again", !_wheel.Visible, "");

        // the product owner's steps: walls placed, wall still held; hold Q, move onto Delete, let go of Q, click a wall
        Input.MouseMode = Input.MouseModeEnum.Visible;
        Hold(Objects.Prefabs.Get("wall")); await ProcessFrames(3);
        async Task ReleaseOn(string item, float pull)
        {
            Key(Godot.Key.Q, true); await ProcessFrames(2);
            int idx = System.Array.IndexOf(WheelTools, item); float a = -Mathf.Pi / 2 + idx * Mathf.Tau / WheelTools.Length;
            for (int i = 0; i < 5; i++) { Move(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * pull / 5); await ProcessFrames(1); }
            await ToSignal(GetTree().CreateTimer(0.45), SceneTreeTimer.SignalName.Timeout);
            Key(Godot.Key.Q, false); await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout); await ProcessFrames(2);
        }
        await ReleaseOn("Delete", 110);
        Check("hold Q, move onto Delete, let go: the Delete tool", _tool == Tool.Delete && !_wheel.Visible, $"tool {_tool}, open {_wheel.Visible}");
        var wall0 = _objects.Objects[0]; int n0 = _objects.Objects.Count;
        _aimOverride = Screen(wall0.Position + wall0.TurnedOffset()); Mouse(MouseButton.Left, true); Mouse(MouseButton.Left, false); await ProcessFrames(3); _aimOverride = null;
        Check("then a click deletes the wall (places none)", _objects.Objects.Count == n0 - 1, $"{n0} -> {_objects.Objects.Count}");
        Hold(Objects.Prefabs.Get("wall")); await ProcessFrames(2);
        await ReleaseOn("Delete", 20);
        Check("a small slip towards a tool and letting go picks nothing", _tool == Tool.Place, $"tool {_tool}");
        // X11 key repeat while Q is held: release + press pairs; the ring must stay, keep the pointing and pick on the real release
        SetTool(Tool.Select);
        Key(Godot.Key.Q, true); await ProcessFrames(2);
        { int di = System.Array.IndexOf(WheelTools, "Delete"); float da = -Mathf.Pi / 2 + di * Mathf.Tau / WheelTools.Length;
          for (int i = 0; i < 5; i++) { Move(new Vector2(Mathf.Cos(da), Mathf.Sin(da)) * 20); await ProcessFrames(1); } }
        bool stayed = true;
        for (int i = 0; i < 6; i++) { Key(Godot.Key.Q, false); Key(Godot.Key.Q, true); await ProcessFrames(1); stayed &= _wheel.Visible && _wheel.Hovered >= 0; }
        Key(Godot.Key.Q, false); await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout); await ProcessFrames(1);
        Check("key-repeat pairs while Q is held keep the ring; letting go then picks Delete", stayed && _tool == Tool.Delete && !_wheel.Visible, $"stayed {stayed}, tool {_tool}");
        Hold(Objects.Prefabs.Get("wall")); await ProcessFrames(2);

        // picking a tool keeps the selection (PO, 2026-12-22: "make selection hold when switching tools"; it was cleared)
        {
            SetTool(Tool.Select);
            var gw = _objects.Objects[0]; _objects.SetSelection(new[] { gw }); await ProcessFrames(2);
            bool glowBefore = _objects.Glows(gw);
            await ReleaseOn("Paint", 110);
            Check("picking a tool keeps the selection", glowBefore && _tool == Tool.Paint && _objects.Selected.SequenceEqual(new[] { gw }) && _objects.Glows(gw),
                  $"before {glowBefore}, tool {_tool}, selected {_objects.Selected.Count}, glows {_objects.Glows(gw)}");
            Hold(Objects.Prefabs.Get("wall")); await ProcessFrames(2);
        }

        bool snap0 = _snap;
        Key(Godot.Key.G, true); Key(Godot.Key.G, false); await ProcessFrames(2);
        Check("G toggles Snap (the held wall stays)", _snap != snap0 && _tool == Tool.Place && !_wheel.Visible, $"snap {snap0} -> {_snap}, tool {_tool}");
        Check("Snap is no longer in the toolbelt", System.Array.IndexOf(WheelTools, "Snap") < 0, "");
        _snap = snap0;
        // Duplicate only selects: picking it copies nothing; a click on an object then puts a copy in the hand
        int nd = _objects.Objects.Count;
        await ReleaseOn("Duplicate", 110);
        Check("letting go on Duplicate only selects it (nothing copied)", _tool == Tool.Duplicate && _objects.Objects.Count == nd, $"tool {_tool}, {nd} -> {_objects.Objects.Count}");
        var camUu = CameraUu();   // the wall nearest in front of the camera (the level's order changes with the steps above)
        var dw = _objects.Objects.Where(o => o.PrefabId == "wall" && o.Position.X > camUu.X + 300).OrderBy(o => new Vector2(o.Position.X - camUu.X, o.Position.Y - camUu.Y).Length()).FirstOrDefault() ?? _objects.Objects[0];
        var dw0 = dw.Position;
        _aimOverride = Screen(dw.Position + dw.TurnedOffset()); _test.LeftHeld = true;
        Mouse(MouseButton.Left, true); { ulong end = Time.GetTicksMsec() + CopyDelayMs + 60; while (Time.GetTicksMsec() < end) await ProcessFrames(1); }
        var copyObj = _objects.Objects.Count > nd ? _objects.Objects[^1] : null;
        var startCopy = copyObj?.Position;
        _aimOverride = Screen(dw.Position + dw.TurnedOffset() + new Vector3(250, 180, 0)); for (int i = 0; i < 3; i++) await ProcessFrames(1);
        _test.LeftHeld = false; Mouse(MouseButton.Left, false); await ProcessFrames(3); _test.LeftHeld = null; _aimOverride = null;
        Check("the copy starts on the player's side of the original", startCopy is Vector3 sc0 && new Vector2(sc0.X - CameraUu().X, sc0.Y - CameraUu().Y).Length() < new Vector2(dw0.X - CameraUu().X, dw0.Y - CameraUu().Y).Length() - 50,
              $"copy {startCopy}, original {dw0}, camera {CameraUu()}");
        Check("then holding left on a wall makes a copy beside it that moves like with Move; the original stays", copyObj != null && _objects.Objects.Count == nd + 1
              && startCopy is Vector3 sc && sc.DistanceTo(dw0) > 50 && Mathf.Abs(sc.Z - dw0.Z) < 1 && copyObj.Position.DistanceTo(sc) > 50 && dw.Position == dw0 && _tool == Tool.Duplicate && !_moving,
              $"copies {_objects.Objects.Count - nd}, copy start {startCopy}, now {copyObj?.Position}, original {dw.Position}, tool {_tool}, status '{_status.Text}'");
        UndoRedo(false); await ProcessFrames(2);
        Check("Ctrl+Z takes the copy back in one step", _objects.Objects.Count == nd, $"{_objects.Objects.Count} objects");
        Hold(Objects.Prefabs.Get("wall")); await ProcessFrames(2);   // the next checks build with a wall in the hand
        _test.LeftHeld = true; Key(Godot.Key.Q, true); await ProcessFrames(2); bool openedWhileHeld = _wheel.Visible; Key(Godot.Key.Q, false); _test.LeftHeld = null;
        Check("Q waits while a mouse button is held (zoop, move)", !openedWhileHeld, "");

        // the same with the mouse captured for looking (flying), as when building
        Input.MouseMode = Input.MouseModeEnum.Captured; await ProcessFrames(3);
        int before = _objects.Objects.Count;
        _aimOverride = centre; _test.LeftHeld = true;
        Mouse(MouseButton.Left, true); await ProcessFrames(2);
        var s1 = _zoopStart;
        for (int i = 1; i <= 20 && s1 != null; i++) { Move(new Vector2(6, 0)); _aimOverride = Screen(s1.Position + new Vector3(i * 0.15f * s1.Size.X, 0, -s1.Size.Z / 2)); await ProcessFrames(1); }
        _test.LeftHeld = false; Mouse(MouseButton.Left, false); await ProcessFrames(3); _test.LeftHeld = null; _aimOverride = null;
        // (no check on the row here: with the mouse captured the test's moves turn the view instead of dragging the zoop,
        // so it never placed more than one; the uncaptured zoop above checks the row)
        var r2 = await TapQ();
        Check("captured: Q opens the toolbelt after zooping", r2.StartsWith("open True"), r2 + $", mouse {Input.MouseMode}");
        Key(Godot.Key.Q, true); await ProcessFrames(2);
        int moveIdx = System.Array.IndexOf(WheelTools, "Move"); float ang = -Mathf.Pi / 2 + moveIdx * Mathf.Tau / WheelTools.Length;
        for (int i = 0; i < 5; i++) { Move(new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 30); await ProcessFrames(1); }
        Mouse(MouseButton.Left, true); await ProcessFrames(1); Mouse(MouseButton.Left, false); await ProcessFrames(2);
        Key(Godot.Key.Q, false); await ProcessFrames(2);
        Check("captured: a click in the toolbelt picks Move after zooping", _tool == Tool.Move && !_wheel.Visible, $"tool {_tool}, open {_wheel.Visible}, hovered {_wheel.Hovered}");

        // the product owner's flow, captured: wall in hand; hold Q, point at Delete, let go; THEN turn the camera onto a
        // wall and click it (no aim override: the crosshair in the screen middle aims)
        Hold(Objects.Prefabs.Get("wall")); await ProcessFrames(2);
        _aimOverride = null;
        Key(Godot.Key.Q, true); await ProcessFrames(2);
        { int di = System.Array.IndexOf(WheelTools, "Delete"); float da = -Mathf.Pi / 2 + di * Mathf.Tau / WheelTools.Length;
          for (int i = 0; i < 5; i++) { Move(new Vector2(Mathf.Cos(da), Mathf.Sin(da)) * 25); await ProcessFrames(1); } }
        Key(Godot.Key.Q, false); await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout); await ProcessFrames(2);
        var target = _objects.Objects[^1]; var tc = target.Position + target.TurnedOffset();
        // turn the camera with mouse movement towards the wall (as a player would), then settle it exactly on it
        for (int i = 0; i < 10; i++) { Move(new Vector2(15, 5)); await ProcessFrames(1); }
        var eye = tc - new Vector3(600, 0, -250);
        _camera.Set(WorldCoords.FromUnreal(eye.X, eye.Y, eye.Z), WorldCoords.YawFromUnreal(0), Mathf.DegToRad(-22.6f));
        await ProcessFrames(4);
        int nBefore = _objects.Objects.Count;
        Mouse(MouseButton.Left, true); await ProcessFrames(1); Mouse(MouseButton.Left, false); await ProcessFrames(3);
        Check("captured: pick Delete, aim at a wall, click: a wall is deleted", _tool == Tool.Delete && _objects.Objects.Count == nBefore - 1,
              $"tool {_tool}, {nBefore} -> {_objects.Objects.Count}, target gone {!_objects.Objects.Contains(target)}, status '{_status.Text}'");

        GD.Print(_fails == 0 ? "WHEEL ALL PASS" : $"WHEEL {_fails} FAILED");
        GetTree().Quit();
    }
}
