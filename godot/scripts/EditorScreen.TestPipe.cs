using DrainSimMapEditor.Objects;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-pipe DIR`: a pipe laid through a wall; screenshots of the pipe, its box and the move gizmo.</summary>
public partial class EditorScreen
{
    async void TestPipeAndQuit(string dir)
    {
        async Task Frames(int n = 4) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png")); }
        void Look(double x, double y, double z, double yaw, double pitch) => _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
        _aimOverride = GetViewport().GetVisibleRect().Size / 2; _focusLost = false;
        await Frames(10);
        _objects.Objects.Clear();
        double g = GroundAt(0, 0);
        Piece("wall", 0, -300, 0, 300, 300, 30);
        var p = PutAt("pipe", 0, 0);
        GD.Print($"pipe upright: pos {p.Position}, size {p.Size}, offset {p.ScaledOffset}, half {p.HalfHeightUu()}");
        p.Pitch = 90; p.Position = new Vector3(0, 0, (float)g + 100);
        GD.Print($"pipe laid: pos {p.Position}, turned offset {p.TurnedOffset()}, axes {p.UnrealAxes()}");
        _objects.Rebuild(); await Frames();
        _objects.SetSelection(new[] { p });
        foreach (var (t, n) in new[] { (Tool.Select, "sel"), (Tool.Move, "move"), (Tool.Rotate, "rot"), (Tool.Scale, "scale") })
        {
            SetTool(t); await Frames(); UpdateGizmo();
            Look(-200, -700, g + 300, 70, -15); await Frames(); UpdateGizmo(); await Shot("pipe_" + n);
        }
        // placing a laid pipe aimed at the wall's side
        _objects.SetSelection(new PlacedObject[0]);
        _objects.Objects.Remove(p); _objects.Rebuild();
        var held = p.Clone(); held.Position = Vector3.Zero;
        Hold(held.Prefab, held); SetTool(Tool.Place);
        Look(-500, 0, g + 100, 0, 0); await Frames(); UpdateGhost(); await Frames();
        var at0 = AimPoint(); var h0 = SurfaceAt(at0);
        GD.Print($"hit {h0}, snapped {(h0 is Vector3 hh ? Snapped(hh) : default)}, half {held.HalfHeightUu()}, gridshape {OnWaterGridShape(held)}, piece {IsPiece(held)}, picked {PickObject(at0)?.PrefabId}");
        GD.Print($"ghost aimed at wall side: pos {_ghost?.Position}, pitch {_ghost?.Pitch}");
        bool ok = _ghost != null && Mathf.Abs(_ghost.Position.X - h0.Value.X) < 1 && Mathf.Abs(_ghost.Position.Z - h0.Value.Z) < 1;
        var keep = _ghost.Clone(); _objects.Objects.Add(keep); _objects.Rebuild();
        Look(-400, -500, g + 250, 45, -15); await Frames(); SetTool(Tool.Select); await Frames(); await Shot("pipe_place");
        // the concrete pipe (a game object, its pivot at the bottom) laid across the wall the same way
        var cp = PlacedObject.Create(Prefabs.Get("concrete_pipe"), Vector3.Zero); cp.Yaw = 0;
        Hold(cp.Prefab, cp); SetTool(Tool.Place);
        Look(-500, 0, g + 150, 0, 0); await Frames(); UpdateGhost(); await Frames();
        var h1 = SurfaceAt(AimPoint());
        var cc = _ghost == null ? default : _ghost.Position + _ghost.TurnedOffset();
        bool ok2 = _ghost != null && h1 is Vector3 hv && cc.DistanceTo(hv) < 2;
        GD.Print(ok2 ? "PASS concrete pipe aimed at a wall's side: its centre on the aimed spot" : $"FAIL concrete pipe: centre {cc} vs hit {h1}, pos {_ghost?.Position}, offset {_ghost?.TurnedOffset()}");
        if (_ghost != null) { _objects.Objects.Add(_ghost.Clone()); _objects.Rebuild(); }
        Look(-600, -600, g + 300, 45, -15); SetTool(Tool.Select); await Frames(); await Shot("concrete_place");
        ok &= ok2;
        GD.Print(ok ? "PASS pipe aimed at a wall's side: centred on the aimed spot" : $"FAIL pipe aimed at a wall's side: {_ghost?.Position} vs hit {h0}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
