using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--test-settings DIR`: the settings page (2026-12-24): its controls change the editor, Reset, the question on
/// leaving, and settings.json keeps every one of them.</summary>
public partial class EditorScreen
{
    async void TestSettingsAndQuit(string dir)
    {
        int pass = 0, fail = 0;
        System.IO.Directory.CreateDirectory(dir);
        void Check(string what, bool ok, string note = "") { if (ok) pass++; else fail++; GD.Print($"{(ok ? "PASS" : "FAIL")} {what} {note}"); }
        async Task Frames(int n = 3) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            await Frames(5); _focusLost = false;
            // the control of the row called `name`
            T Of<T>(string name) where T : Control
            {
                var label = _settingsPage.FindChildren("*", "Label", true, false).OfType<Label>().First(l => l.Text == name);
                return label.GetParent().GetParent().FindChildren("*", "", true, false).OfType<T>().First();
            }
            void Pick(string name, string text) { var o = Of<OptionButton>(name); int i = Enumerable.Range(0, o.ItemCount).First(k => o.GetItemText(k).StartsWith(text)); o.Select(i); o.EmitSignal(OptionButton.SignalName.ItemSelected, i); }
            Button Named(string text) => _settingsPage.FindChildren("*", "", true, false).OfType<Button>().First(b => b.Text == text);
            void Press(string text) => Named(text).EmitSignal(BaseButton.SignalName.Pressed);

            // ---- every row is there once, with a control
            OpenSettingsPage(); await Frames();
            var names = _settingsPage.FindChildren("*", "HSlider", true, false).Count + _settingsPage.FindChildren("*", "OptionButton", true, false).Count + _settingsPage.FindChildren("*", "CheckButton", true, false).Count;
            Check("the page offers its settings in seven groups", _settingsPage.PageCount == 7 && names >= 35, $"{_settingsPage.PageCount} groups, {names} controls");
            Check("over a level the folders cannot be changed", _settingsPage.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().Count(l => l.IsVisibleInTree()) == 0);

            // ---- change, save: the editor follows at once
            Of<HSlider>("Mouse speed").Value = 2; Of<CheckButton>("Fly where you look").ButtonPressed = true; Of<HSlider>("Time to top speed").Value = 0;
            Pick("One wheel step turns", "45"); Of<HSlider>("Hold to carry").Value = 0.2; Of<CheckButton>("Put a piece away after placing it").ButtonPressed = true;
            Of<CheckButton>("Light beams").ButtonPressed = false; Of<CheckButton>("Frame rate").ButtonPressed = true; Pick("Colour", "Green"); Pick("Shadows", "Off"); Pick("Smooth edges", "8x"); Pick("Key hints", "Off"); Pick("Undo steps", "50");
            await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
            bool said = _settingsPage.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text.StartsWith("Changed, not saved"));
            Check("a change is announced as not saved, and nothing has changed yet", said && Settings.TurnStep == 15 && _camera.Sensitivity < 0.004f);
            Press("Save"); await Frames();
            Check("Save closes the page", !SettingsPageOpen);
            Check("mouse, flying", Mathf.IsEqualApprox(_camera.Sensitivity, 0.006f) && _camera.FlyAlongView && Mathf.IsEqualApprox(_camera.Speed, _camera.MaxSpeed), $"{_camera.Sensitivity} {_camera.Speed} of {_camera.MaxSpeed}");
            Check("building: wheel step, hold time", AngleStep == 45 && GrabDelayMs == 200, $"{AngleStep} {GrabDelayMs}");
            Check("screen: beams, frame rate, crosshair, key hints", !_beacons.Visible && _fpsLabel?.Visible == true && _crosshair.Tint == AppSettings.CrosshairColors[2].Color && Settings.KeyHints == AppSettings.KeyHintsOff);
            Check("graphics: shadows, edges", !GetNode<DirectionalLight3D>("Sun").ShadowEnabled && GetTree().Root.Msaa3D == Viewport.Msaa.Msaa8X);
            Hold(Prefabs.Get("wall")); _camera.Set(WorldCoords.FromUnreal(-600, -600, (float)GroundAt(0, 0) + 250), Mathf.DegToRad(45), -0.5f); await Frames();
            _aimOverride = GetViewport().GetVisibleRect().Size / 2; UpdateGhost(); int n0 = _objects.Objects.Count; float yaw0 = _ghost?.Yaw ?? 0;
            OnWheel(1); UpdateGhost(); float turned = Mathf.PosMod((_ghost?.Yaw ?? 0) - yaw0, 45);
            PlaceHeld();
            Check("a placed piece is put away", _objects.Objects.Count == n0 + 1 && _tool == Tool.Select, $"{_tool}, turn off the 45 grid by {turned}");
            for (int i = 0; i < 70; i++) Remember();
            Check("undo keeps the chosen number of steps", _undo.Count == 50, $"{_undo.Count}");
            _aimOverride = null;

            // ---- leaving with changes asks; Do not save forgets them
            OpenSettingsPage(); await Frames(); _settingsPage.Leave(); await Frames();
            Check("leaving without a change closes at once", !SettingsPageOpen);
            OpenSettingsPage(); await Frames(); Of<HSlider>("Mouse speed").Value = 0.5; _settingsPage.Leave(); await Frames();
            var ask = _settingsPage?.GetChildren().OfType<ConfirmationDialog>().FirstOrDefault(d => d.Visible);
            Check("leaving with a change asks", SettingsPageOpen && ask != null);
            App.SavePicture(GetViewport(), System.IO.Path.Combine(dir, "ask.png"));
            ask?.EmitSignal(AcceptDialog.SignalName.CustomAction, "drop"); await Frames();
            Check("Do not save: the old value stays", !SettingsPageOpen && Settings.MouseSensitivity == 2, $"{Settings.MouseSensitivity}");

            // ---- reset: this page only
            OpenSettingsPage(); await Frames(); _settingsPage.OpenPage(3); Press("Reset this page"); await Frames();
            Check("reset shows and sets the standard values of this page only", _settingsPage.Edited.TurnStep == 15 && !_settingsPage.Edited.SelectAfterPlacing && Of<OptionButton>("One wheel step turns").Text == "15°" && _settingsPage.Edited.MouseSensitivity == 2);
            for (int p = 0; p < _settingsPage.PageCount; p++) { _settingsPage.OpenPage(p); Press("Reset this page"); }
            await Frames(); _settingsPage.OpenPage(0); Press("Save"); await Frames();
            Check("everything reset is back in the editor", AngleStep == 15 && _beacons.Visible && _fpsLabel?.Visible == false && GetNode<DirectionalLight3D>("Sun").ShadowEnabled && GetTree().Root.Msaa3D == Viewport.Msaa.Msaa4X && !_camera.FlyAlongView);

            // ---- the file keeps every setting: each saved field changed, written, read again
            var a = Settings.Clone(); var skip = new[] { "ProjectsDirRunOverride", "UiScaleSaved", "GameDir", "ScenesDirOverride", "ProjectsDir", "TestSlot", "Hotbar", "HotbarMats", "ImportDirs", "HotbarVersion" };
            var fields = typeof(AppSettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Where(f => !skip.Contains(f.Name)).ToList();
            foreach (var f in fields) f.SetValue(a, f.GetValue(a) switch { bool b => !b, int i => f.Name == "Msaa" ? 3 : f.Name == "Shadows" ? 1 : f.Name == "FpsLimit" ? 60 : i + 1, float x => x + 0.25f, var o => o });
            string file = System.IO.Path.Combine(dir, "settings.json"); a.Save(file); var back = AppSettings.Load(file);
            var lost = fields.Where(f => f.GetValue(a) is float x ? !Mathf.IsEqualApprox(x, (float)f.GetValue(back)) : !Equals(f.GetValue(a), f.GetValue(back))).Select(f => $"{f.Name}: {f.GetValue(a)} > {f.GetValue(back)}").ToList();
            Check("settings.json keeps every setting", lost.Count == 0 && fields.Count > 40, $"{fields.Count} fields; lost: {string.Join(", ", lost)}");
        }
        catch (Exception e) { fail++; GD.Print("FAIL exception " + e); }
        GD.Print($"SETTINGS {pass} passed, {fail} failed");
        GetTree().Quit(fail == 0 ? 0 : 1);
    }
}
