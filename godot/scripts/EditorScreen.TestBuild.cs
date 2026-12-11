using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-build DIR` (temporary level): toolbelt clicks, grab-point moving, Move arrows on a turned piece,
/// zoop on any axis and face snapping. Prints PASS / FAIL, saves screenshots.</summary>
public partial class EditorScreen
{
    async void TestBuildAndQuit(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Shot(string name)
        {
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
        }
        async Task Wait(double s) { ulong end = Time.GetTicksMsec() + (ulong)(s * 1000); while (Time.GetTicksMsec() < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Look(double x, double y, double z, double yaw, double pitch) =>
            _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        var centre = GetViewport().GetVisibleRect().Size / 2;
        _aimOverride = centre; _focusLost = false;
        _testLeftHeld = true;
        await Frames(5);
        _objects.Objects.Clear(); _water.Bodies.Clear(); _objects.Rebuild();
        double G0 = GroundAt(0, 0);
        void Key(Key k, bool down) => _Input(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });

        // toolbelt: held and let go without a click picks nothing; a tap keeps it open, a click picks
        SetTool(Tool.Select);
        Key(Godot.Key.Q, true); _wheel.Feed(new Vector2(0, -100)); await Wait(0.4); Key(Godot.Key.Q, false);
        Check("toolbelt: letting go of Q runs nothing", !_wheel.Visible && _tool == Tool.Select, $"open {_wheel.Visible}, tool {_tool}");
        Key(Godot.Key.Q, true); Key(Godot.Key.Q, false);
        int moveIdx = Array.IndexOf(WheelTools, "Move");
        float ang = -Mathf.Pi / 2 + moveIdx * Mathf.Tau / WheelTools.Length;
        _wheel.Feed(new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 100);
        Check("toolbelt: a tap leaves it open", _wheel.Visible, "");
        _Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
        Check("toolbelt: a click picks the hovered tool", !_wheel.Visible && _tool == Tool.Move, $"tool {_tool}, hovered {_wheel.Hovered}");

        // grab-point move: grabbed on the top, the top follows the aimed ground (the block sinks into it); no jump at the start
        var blk = PutAt("block", 1000, 0); blk.Position = new Vector3(1000, 0, blk.Position.Z);
        _objects.Rebuild(); await Frames();
        var topPt = blk.Position + new Vector3(30, 20, blk.Size.Z / 2);
        Look(1000, -400, G0 + 400, 90, -35); await Frames();
        _aimOverride = Screen(topPt);
        StartMove(_aimOverride.Value); UpdateMove();
        var still = blk.Position;
        Check("move: no jump when grabbed off-centre (only the water-grid nudge)", (still - new Vector3(1000, 0, blk.Position.Z)).Length() < 8, $"{still}");
        var groundPt = new Vector3(1530, 220, (float)GroundAt(1530, 220));
        _aimOverride = Screen(groundPt); await Frames(1); UpdateMove();
        float blkTop = blk.Position.Z + blk.Size.Z / 2;
        Check("move: the grabbed top follows the ground, the block sinks into it", Mathf.Abs(blkTop - groundPt.Z) < 3 && Mathf.Abs(blk.Position.X - 1500) < 8 && Mathf.Abs(blk.Position.Y - 200) < 8,
              $"top {blkTop - G0:0.0} over ground {groundPt.Z - G0:0.0}, at {blk.Position.X:0},{blk.Position.Y:0}");
        EndMove();

        // Move arrows on a turned piece: along its own X
        _objects.Objects.Clear();
        var turned = PutAt("block", 0, 1500, 30); turned.Pitch = 20;
        _objects.Rebuild(); _objects.SetSelection(new[] { turned }); SetTool(Tool.Move);
        Look(-300, 1100, G0 + 450, 50, -35); await Frames();
        var (tx, ty, tz) = turned.UnrealAxes();
        UpdateGizmo();
        var arrow = _handles.First(h => h.Axis == 0).Screen;
        _aimOverride = arrow[0].Lerp(arrow[1], 0.8f); UpdateGizmo();
        var before = turned.Position;
        bool grabbed = StartGizmoDrag();
        if (grabbed) { FeedGizmoDrag(_dragDir * 150); EndGizmoDrag(); }
        var moved = turned.Position - before;
        await Shot("move_turned");
        Check("move arrows: a turned block moves along its own X", grabbed && Mathf.Abs(moved.Dot(tx) - 150) < 2 && Mathf.Abs(moved.Dot(ty)) < 1 && Mathf.Abs(moved.Dot(tz)) < 1,
              $"grabbed {grabbed}, moved {moved} (along X {moved.Dot(tx):0.0})");

        // zoop: along the length, then upwards (the axis is not locked by the first pull)
        _objects.Objects.Clear(); _objects.Rebuild(); _objects.SetSelection(Array.Empty<PlacedObject>());
        Hold(Prefabs.Get("wall")); _template.Yaw = 0;
        Look(-300, -1800, G0 + 600, 75, -15); await Frames();
        var zs = new Vector3(0, -600, (float)G0);
        _aimOverride = Screen(zs); UpdateGhost();
        StartZoop();
        var s0 = _zoopStart;
        _aimOverride = Screen(s0.Position + new Vector3(2.3f * s0.Size.X, 0, -s0.Size.Z / 2)); UpdateZoop();   // on the ground, along it
        bool alongX = _zoopRow.Count == 3 && Mathf.Abs(_zoopRow[2].Position.X - s0.Position.X - 2 * s0.Size.X) < 1;
        _aimOverride = Screen(s0.Position + new Vector3(0, 0, 2.3f * s0.Size.Z)); UpdateZoop();
        bool up = _zoopRow.Count == 3 && Mathf.Abs(_zoopRow[2].Position.Z - s0.Position.Z - 2 * s0.Size.Z) < 1 && Mathf.Abs(_zoopRow[2].Position.X - s0.Position.X) < 1;
        await Shot("zoop_up");
        Check("zoop: a row along the length", alongX, "");
        Check("zoop: then pulled up, it stacks upwards (axis not locked)", up, string.Join(" ", _zoopRow.Select(o => $"{o.Position}")));
        EndZoop();

        // face snapping: a block aimed at the side of a turned block sits flush against it, turned the same
        _objects.Objects.Clear();
        var tb = PutAt("block", 0, 3000, 30); _objects.Rebuild();
        Hold(Prefabs.Get("block"));
        var (bx, by, _) = tb.UnrealAxes();
        var sidePt = tb.Position + by * (tb.Size.Y / 2) + bx * 10;
        Look(sidePt.X + by.X * 400, sidePt.Y + by.Y * 400, sidePt.Z + 150, Mathf.RadToDeg(Mathf.Atan2(-by.Y, -by.X)), -20); await Frames();
        _aimOverride = Screen(sidePt); UpdateGhost();
        var rel = _ghost != null ? _ghost.Position - tb.Position : Vector3.Zero;
        Check("face snap: block beside a turned block, flush and turned alike", _ghost != null && Mathf.Abs(rel.Dot(by) - 100) < 1 && Mathf.Abs(rel.Dot(bx)) < 1 && Mathf.Abs(rel.Z) < 1 && Mathf.Abs(Wrap(_ghost.Yaw - 30)) < 0.1f,
              _ghost == null ? "no ghost" : $"rel x {rel.Dot(bx):0.0} y {rel.Dot(by):0.0} z {rel.Z:0.0}, yaw {_ghost.Yaw}");
        await Shot("face_snap");

        // face snapping on a wall's long side: a block at the aimed spot, in 0.5 m steps from the wall's corner
        _objects.Objects.Clear();
        var wall = PutAt("wall", 0, 4500); _objects.Rebuild();
        Hold(Prefabs.Get("block")); _template.Yaw = 0;
        var wc = wall.Position;
        var aimW = wc + new Vector3(120, -wall.Size.Y / 2, -20);
        Look(aimW.X, aimW.Y - 400, aimW.Z + 100, 90, -10); await Frames();
        _aimOverride = Screen(aimW); UpdateGhost();
        var wr = _ghost != null ? _ghost.Position - wc : Vector3.Zero;
        var gh = (_ghost?.Size ?? Vector3.One) / 2;
        float wantX = -wall.Size.X / 2 + Mathf.Round((120 - gh.X + wall.Size.X / 2) / 50) * 50 + gh.X;
        float wantZ = -wall.Size.Z / 2 + Mathf.Round((-20 - gh.Z + wall.Size.Z / 2) / 50) * 50 + gh.Z;
        Check("face snap: a block on a wall's side at the aimed spot", _ghost != null && Mathf.Abs(wr.X - wantX) < 1 && Mathf.Abs(wr.Y + wall.Size.Y / 2 + gh.Y) < 1 && Mathf.Abs(wr.Z - wantZ) < 1,
              _ghost == null ? "no ghost" : $"rel {wr}, want x {wantX:0.0} y {-wall.Size.Y / 2 - gh.Y:0.0} z {wantZ:0.0}");

        SetTool(Tool.Select);
        GD.Print(fails == 0 ? "BUILD ALL PASS" : $"BUILD {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
