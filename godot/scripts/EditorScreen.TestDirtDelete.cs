using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-dirt-delete` (on an opened level): aims at every dirt sphere / stroke from above-side and deletes it with
/// the Delete tool; prints what was hit when it fails.</summary>
public partial class EditorScreen
{
    async void TestDirtDeleteAndQuit()
    {
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); } }
        await Frames(10);
        _focusLost = false;
        SetTool(Tool.Delete);
        int fails = 0, tries = 0;
        GD.Print($"spheres {_dirt.Spheres.Count}, strokes {_dirt.Spheres.Select(s => s.Stroke).Distinct().Count()}");
        while (_dirt.Spheres.Count > 0 && tries++ < 60)
        {
            var sp = _dirt.Spheres[0];
            int before = _dirt.Spheres.Count;
            var c = WorldCoords.FromUnreal(sp.X * Formats.GameUnits.Voxel, sp.Y * Formats.GameUnits.Voxel, Formats.GameUnits.VoxelToWorldZ(sp.Z));
            float r = (float)(sp.R * Formats.GameUnits.Voxel / 100);
            var eye = c + new Vector3(0.5f, r + 4, 0.5f);   // from above, as one aims at dirt
            _camera.Set(eye, 0, 0); _camera.LookAt(c, Vector3.Up); await Frames();
            _aimOverride = GetViewport().GetVisibleRect().Size / 2;
            var hit = Ray(_aimOverride.Value, uint.MaxValue);
            var (kind, idx) = AimedTerrain(_aimOverride.Value);
            var obj = PickObject(_aimOverride.Value);
            DeleteAt(_aimOverride.Value); await Frames();
            if (_dirt.Spheres.Count == before)
            {
                fails++;
                GD.Print($"FAIL sphere at {sp.X:0},{sp.Y:0},{sp.Z:0} r {sp.R:0.0} stroke {sp.Stroke}: hit {(hit.Count > 0 ? hit["position"].AsVector3() * 100 : default)} collider {(hit.Count > 0 ? hit["collider"].AsGodotObject() : null)}, terrain {kind} {idx}, object {obj?.PrefabId}, status {_status.Text}");
                _dirt.Spheres.RemoveAt(0);   // go on with the next
            }
        }
        GD.Print(fails == 0 ? "DIRT DELETE ALL PASS" : $"DIRT DELETE {fails} FAILED");
        GetTree().Quit(fails);
    }
}
