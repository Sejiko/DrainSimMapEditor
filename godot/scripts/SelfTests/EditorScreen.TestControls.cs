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
        _test.LeftHeld = true;
        StartSelectBox(Screen(-300, -100));
        _aimOverride = Screen(100, 100); await Frames();
        bool boxShown = _selBox?.Visible == true;
        EndSelectBox(Screen(100, 100), false); _test.LeftHeld = null;
        Check("sweep selects the objects inside", _objects.Selected.SetEquals(new[] { a, b }), $"selected {_objects.Selected.Count}, box shown {boxShown}");
        Check("the see-through box shows while sweeping", boxShown);

        // a click (no sweep) on the third: only it
        _test.LeftHeld = true;
        StartSelectBox(Screen(200, 0));
        EndSelectBox(Screen(200, 0), false); _test.LeftHeld = null;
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

        // a locked object: E still opens it, read only; Unlock enables the fields
        b.Locked = true; _objects.Rebuild(); await Frames();
        _aimOverride = Screen(0, 0);
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await Frames();
        var spins = _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().ToList();
        bool readOnly = _propsDialog.Visible && spins.Count > 0 && spins.All(x => !x.Editable) && !_objects.Selected.Contains(b);
        var unlock = _props.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == "Unlock");
        unlock?.EmitSignal(BaseButton.SignalName.Pressed); await Frames();
        bool editable = !b.Locked && _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().All(x => x.Editable);
        _propsDialog.Hide();
        Check("E on a locked object: read-only settings, Unlock enables them", readOnly && editable, $"open/readonly {readOnly}, unlock button {unlock != null}, after {editable}");

        // a hidden object (no colliders): E still finds it; Unhide shows it again
        c.Hidden = true; _objects.Rebuild(); await Frames();
        _aimOverride = Screen(200, 0);
        _Input(new InputEventKey { Keycode = Key.E, Pressed = true }); await Frames();
        bool hOpen = _propsDialog.Visible && _props.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().All(x => !x.Editable);
        var unhide = _props.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == "Unhide");
        unhide?.EmitSignal(BaseButton.SignalName.Pressed); await Frames();
        _propsDialog.Hide();
        Check("E on a hidden object: read-only settings, Unhide shows it", hOpen && unhide != null && !c.Hidden, $"open {hOpen}, unhide {unhide != null}, hidden {c.Hidden}");

        {   // the tour: Next, Back and Skip
            AcceptDialog Tour() => _ui.GetChildren().OfType<AcceptDialog>().FirstOrDefault(x => x.Visible && x.Title.StartsWith("Tour") && !x.IsQueuedForDeletion());
            void Press(AcceptDialog d, string text) => d?.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == text)?.EmitSignal(BaseButton.SignalName.Pressed);
            bool seen = Settings.TourSeen; Settings.TourSeen = false;
            ShowTour(1); await Frames();
            string t0 = Tour()?.Title;
            Press(Tour(), "Back"); await Frames();
            string t1 = Tour()?.Title;
            Tour()?.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            string t2 = Tour()?.Title;
            Press(Tour(), "Skip the tour"); await Frames();
            bool gone = Tour() == null, marked = Settings.TourSeen;
            Settings.TourSeen = seen;
            Check("tour: Back, Next and Skip", t0 == "Tour   2 / 9" && t1 == "Tour   1 / 9" && t2 == "Tour   2 / 9" && gone && marked,
                  $"'{t0}' -> back '{t1}' -> next '{t2}', closed {gone}, seen {marked}");
        }

        GD.Print(fails == 0 ? "CONTROLS ALL PASS" : $"CONTROLS {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }
}
