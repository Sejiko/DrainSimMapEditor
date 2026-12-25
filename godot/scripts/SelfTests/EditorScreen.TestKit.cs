using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>What the self-tests share: a check's PASS / FAIL line, waiting for frames, pictures and the camera.</summary>
public partial class EditorScreen
{
    int _fails;
    string _shotDir;   // where Shot saves

    /// <summary>One line per check; run_tests.sh counts them.</summary>
    void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) _fails++; }

    /// <summary>n times a physics frame and a drawn frame.</summary>
    async Task Frames(int n = 3)
    {
        for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    }

    /// <summary>n physics frames, then one drawn frame.</summary>
    async Task PhysicsFrames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task ProcessFrames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>A picture of the window, once what changed is drawn.</summary>
    async Task Shot(string name)
    {
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        App.SavePicture(GetViewport(), System.IO.Path.Combine(_shotDir, name + ".png"));
    }

    void ShotsInto(string dir) { System.IO.Directory.CreateDirectory(dir); _shotDir = dir; }

    /// <summary>The camera at a spot (Unreal, uu), turned by angles or towards a point.</summary>
    void Look(double x, double y, double z, double yaw, double pitch) =>
        _camera.Set(WorldCoords.FromUnreal(x, y, z), WorldCoords.YawFromUnreal((float)yaw), Mathf.DegToRad((float)pitch));
    void Look(Vector3 eye, Vector3 at) { _camera.Set(G(eye), 0, 0); _camera.LookTowards(G(at)); InvalidateAim(); }
}
