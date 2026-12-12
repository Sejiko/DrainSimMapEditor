using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-controls`: box select (sweep in the Select tool), a click still selecting one, the E action ring, and the
/// removed keys (Backspace, the Ctrl axis tap).</summary>
public partial class EditorScreen
{
    async void TestControlsAndQuit()
    {
        int fails = 0;
        void Check(string what, bool ok, string detail = "") { GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {detail}"); if (!ok) fails++; }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        await Frames(10);
        // three blocks in a row 2 m apart, the camera 4 m above the middle one looking straight down
        _objects.Objects.Clear();
        double g = _dirt.SurfaceUu(0, 0);
        PlacedObject Put(float x)
        {
            var o = PlacedObject.Create(Prefabs.Get("block"), Vector3.Zero);
            o.Position = new Vector3(x, 0, (float)g + o.HalfHeightUu());
            _objects.Objects.Add(o);
            return o;
        }
        var a = Put(-200); var b = Put(0); var c = Put(200);
        _objects.Rebuild();
        _camera.Set(WorldCoords.FromUnreal(0, 0, g + 400), 0, -1.5f);
        SetTool(Tool.Select);
        await Frames();
        Vector2 Screen(float x, float y) => _camera.UnprojectPosition(WorldCoords.FromUnreal(x, y, g + 1));

        // a sweep from beside the first block to between the second and the third: the first two
        _testLeftHeld = true;
        StartSelectBox(Screen(-300, -100));
        _aimOverride = Screen(100, 100); await Frames();
        bool boxShown = _selBox?.Visible == true;
        EndSelectBox(Screen(100, 100), false); _testLeftHeld = null;
        Check("sweep selects the objects inside", _objects.Selected.SetEquals(new[] { a, b }), $"selected {_objects.Selected.Count}, box shown {boxShown}");
        Check("the see-through box shows while sweeping", boxShown);

        // a click (no sweep) on the third: only it
        _testLeftHeld = true;
        StartSelectBox(Screen(200, 0));
        EndSelectBox(Screen(200, 0), false); _testLeftHeld = null;
        Check("a click selects the aimed object only", _objects.Selected.Count == 1 && _objects.Selected.Contains(c), $"selected {_objects.Selected.Count}");

        // Backspace no longer deletes
        int n0 = _objects.Objects.Count;
        HandleToolInput(new InputEventKey { Keycode = Key.Backspace, Pressed = true });
        Check("Backspace does not delete", _objects.Objects.Count == n0, $"{n0} -> {_objects.Objects.Count}");

        // E on an object: its settings dialog, for that object
        _objects.SetSelection(System.Array.Empty<PlacedObject>());
        _aimOverride = Screen(-200, 0);
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await Frames();
        bool eOpen = _propsDialog.Visible && _objects.Selected.Count == 1 && _objects.Selected.Contains(a);
        bool hasFields = _props.FindChildren("*", "SpinBox", true, false).Count >= 6;
        _propsDialog.Hide(); await Frames();
        Check("E on an object opens its settings dialog", eOpen && hasFields, $"open {eOpen}, fields {hasFields}");
        _aimOverride = Screen(0, 900);   // nothing there
        _objects.SetSelection(System.Array.Empty<PlacedObject>());
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await Frames();
        Check("E aimed at nothing opens nothing", !_propsDialog.Visible, "");

        GD.Print(fails == 0 ? "CONTROLS ALL PASS" : $"CONTROLS {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
