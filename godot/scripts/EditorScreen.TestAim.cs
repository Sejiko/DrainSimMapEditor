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

        _aimOverride = null;
        GD.Print(fails == 0 ? "AIM ALL PASS" : $"AIM {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
