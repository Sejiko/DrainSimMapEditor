using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>`--play FILE`: runs a list of user actions through the real input path, takes pictures and
/// prints what is on screen, so a person or an agent can try the editor without a hand on the mouse. One command a line:
/// Works on every screen (start, setup, level list, editor); --play goes with any other flags.
///   key K | keydown K | keyup K     K: A, 1, Tab, Escape, Ctrl+Z, Shift+..., Alt+H, F1, Plus, Delete, Enter, Space
///   text WORDS                      types into the focused field
///   click|down|up left|right|middle [ctrl] [double]     at the crosshair, or at the cursor while a menu is open
///   wheel up|down [N] [ctrl]
///   look DX DY                      moves the mouse (pixels; right and down positive): turns the view, or feeds the tool ring
///   aim X Y Z                       turns the view until the crosshair is on that point (metres, Z over the ground)
///   cam X Y Z YAW PITCH             puts the camera there (metres; degrees, pitch up positive)
///   point X Y  |  press TEXT        cursor to a pixel  |  click the button, tile or slot that shows TEXT
///   wait S  |  shot NAME            NAME.png beside FILE
///   state                           tool, held piece, ghost, selection, hint, status line, camera
///   objects                         every placed object, dirt and water
///   ui                              every visible text on screen with its place
/// Ends the program at the end of the file.</summary>
public partial class ScriptPlayer : Node
{
    public string File;
    public override void _Ready() => Play(File);
    static EditorScreen Find(Node n) => n is EditorScreen e && !e.IsQueuedForDeletion() ? e : n.GetChildren().Select(Find).FirstOrDefault(x => x != null);

    async void Play(string file)
    {
        EditorScreen Ed() => Find(GetTree().Root);
        var inv = CultureInfo.InvariantCulture;
        float F(string s) => float.Parse(s, inv);
        async Task Frames(int n = 2) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        await Frames(15);
        Vector2 cursor = GetViewport().GetVisibleRect().Size / 2;
        var held = new HashSet<string>();
        bool Free() => Ed()?.PlayFree() ?? true;
        Vector2 Spot() => Free() ? cursor : GetViewport().GetVisibleRect().Size / 2;
        void Send(InputEvent e)
        {   // window pixels: the interface may be scaled
            if (e is InputEventMouse me) { me.Position = GetWindow().GetFinalTransform() * me.Position; me.GlobalPosition = me.Position; }
            Input.ParseInputEvent(e); Input.FlushBufferedEvents();
        }
        Key KeyOf(string s) => s.ToLowerInvariant() switch { "esc" => Key.Escape, "del" => Key.Delete, "return" => Key.Enter, "+" => Key.Plus, "-" => Key.Minus, { Length: 1 } d when char.IsDigit(d[0]) => Key.Key0 + (d[0] - '0'), var o => Enum.Parse<Key>(o, true) };
        void KeyEvent(string combo, bool down)
        {
            var parts = combo.Length == 1 ? new[] { combo } : combo.Split('+', StringSplitOptions.RemoveEmptyEntries);
            var k = KeyOf(parts[^1]); bool Has(string m) => parts.SkipLast(1).Any(p => p.Equals(m, StringComparison.OrdinalIgnoreCase)) || held.Contains(m);
            Send(new InputEventKey { Keycode = k, PhysicalKeycode = k, KeyLabel = k, Pressed = down, CtrlPressed = Has("ctrl"), ShiftPressed = Has("shift"), AltPressed = Has("alt") });
            if (parts.Length == 1) { if (down) held.Add(combo.ToLowerInvariant()); else held.Remove(combo.ToLowerInvariant()); }
        }
        void Mouse(MouseButton b, bool down, bool ctrl, bool twice = false)
        {
            var at = Spot(); var m = new InputEventMouseButton { ButtonIndex = b, Pressed = down, Position = at, GlobalPosition = at, CtrlPressed = ctrl || held.Contains("ctrl"), DoubleClick = twice };
            // a hidden test window never captures the mouse: the view's clicks go straight to the tools, as when it does
            if (Free()) Send(m); else { Send(new InputEventMouseButton { ButtonIndex = b, Pressed = down, Position = new Vector2(-50, -50), CtrlPressed = m.CtrlPressed, DoubleClick = twice }); }
        }
        MouseButton Button(string s) => s switch { "right" => MouseButton.Right, "middle" => MouseButton.Middle, _ => MouseButton.Left };
        IEnumerable<Control> Shown(Node n) => n.GetChildren(true).SelectMany(c => (c is Control k && k.IsVisibleInTree() ? new[] { k } : Array.Empty<Control>()).Concat(c is CanvasItem ci && !ci.Visible || c is Window w && !w.Visible ? Array.Empty<Control>() : Shown(c)));
        string TextOf(Control c) => c switch { Ui.StreamPreset sp => sp.Title, OptionButton o => o.Text, Godot.Button b => b.Text, Label l => l.Text, LineEdit e => e.Text.Length > 0 ? $"[{e.Text}]" : $"[{e.PlaceholderText}]", RichTextLabel r => r.GetParsedText(), _ => "" };
        Rect2 RectOf(Control c) { var r = c.GetGlobalRect(); if (c.GetWindow() is Window w && w != GetWindow()) r.Position += w.Position; return r; }
        int line = 0;
        try
        {
            foreach (var raw in System.IO.File.ReadAllLines(file))
            {
                line++;
                var s = raw.Trim(); if (s.Length == 0 || s[0] == '#') continue;
                var a = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                Ed()?.PlayPrepare();
                bool ctrl = a.Contains("ctrl");
                switch (a[0])
                {
                    case "key": KeyEvent(a[1], true); await Frames(); KeyEvent(a[1], false); break;
                    case "keydown": KeyEvent(a[1], true); break;
                    case "keyup": KeyEvent(a[1], false); break;
                    case "text": foreach (char ch in s[5..]) { Send(new InputEventKey { Unicode = ch, Pressed = true, Keycode = Key.None }); } break;
                    case "click": Mouse(Button(a[1]), true, ctrl, a.Contains("double")); await Frames(3); Mouse(Button(a[1]), false, ctrl); break;
                    case "down": Mouse(Button(a[1]), true, ctrl); break;
                    case "up": Mouse(Button(a[1]), false, ctrl); break;
                    case "wheel":
                        for (int i = a.Length > 2 && int.TryParse(a[2], out int n) ? n : 1; i > 0; i--)
                        { var b = a[1] == "up" ? MouseButton.WheelUp : MouseButton.WheelDown; Mouse(b, true, ctrl); Mouse(b, false, ctrl); await Frames(1); }
                        break;
                    case "look": case "aim": case "cam": case "state": case "objects":
                        if (Ed() is EditorScreen ed) ed.PlayCommand(a, line); else GD.Print($"[{line}] {a[0]}: no level is open");
                        break;
                    case "point": { var was = cursor; cursor = new Vector2(F(a[1]), F(a[2])); Send(new InputEventMouseMotion { Position = cursor, GlobalPosition = cursor, Relative = cursor - was, ButtonMask = Input.IsMouseButtonPressed(MouseButton.Left) ? MouseButtonMask.Left : 0 }); break; }
                    case "press":
                    {
                        var want = s[6..].Trim();
                        var all = Shown(GetTree().Root).Where(c => TextOf(c).Length > 0).ToList(); string shows;
                        var hit = all.FirstOrDefault(c => TextOf(c).Trim() == want) ?? all.FirstOrDefault(c => TextOf(c).Contains(want, StringComparison.OrdinalIgnoreCase));
                        if (hit == null) { GD.Print($"[{line}] press: nothing on screen shows \"{want}\""); break; }
                        cursor = RectOf(hit).GetCenter(); shows = TextOf(hit);
                        Send(new InputEventMouseMotion { Position = cursor, GlobalPosition = cursor }); await Frames();
                        foreach (bool d in new[] { true, false }) { Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = d, Position = cursor, GlobalPosition = cursor }); await Frames(); }
                        GD.Print($"[{line}] pressed \"{shows}\" at {cursor.X:0},{cursor.Y:0}");
                        break;
                    }
                    case "wait": { ulong end = Time.GetTicksMsec() + (ulong)(F(a[1]) * 1000); while (Time.GetTicksMsec() < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); break; }
                    case "shot":
                        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        var path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file)), a[1] + ".png");
                        GetViewport().GetTexture().GetImage().SavePng(path); GD.Print($"[{line}] picture {path}");
                        break;
                    case "ui":
                        GD.Print($"[{line}] on screen:");
                        foreach (var c in Shown(GetTree().Root)) if (TextOf(c).Trim() is { Length: > 0 } t) { var r = RectOf(c); GD.Print($"    {c.GetClass()} \"{t.Replace("\n", " / ")}\" at {r.Position.X:0},{r.Position.Y:0} size {r.Size.X:0}x{r.Size.Y:0}"); }
                        break;
                    default: GD.Print($"[{line}] unknown command: {a[0]}"); break;
                }
                await Frames();
            }
        }
        catch (Exception e) { GD.Print($"[{line}] stopped: {e.Message}"); GD.PrintErr(e.ToString()); }
        GetTree().Quit();
    }
}

/// <summary>What the script player needs from the editor.</summary>
public partial class EditorScreen
{
    internal bool PlayFree() => MapSettingsOpen || _escMenu.Visible || _finish.Visible || _menu.Visible || DialogOpen();
    internal void PlayPrepare() { _focusLost = false; _aimOverride = PlayFree() ? null : GetViewport().GetVisibleRect().Size / 2; }

    internal void PlayCommand(string[] a, int line)
    {
        float F(string v) => float.Parse(v, CultureInfo.InvariantCulture);
        float ground = (float)GroundAt(0, 0);
        string P(PlacedObject o) => $"{o.PrefabId} at {o.Position.X / 100:0.00},{o.Position.Y / 100:0.00}, bottom {(o.Position.Z - ground - o.HalfHeightUu()) / 100:0.00}, yaw {o.Yaw:0} pitch {o.Pitch:0}, size {o.Size.X / 100:0.00}x{o.Size.Y / 100:0.00}x{o.Size.Z / 100:0.00} {o.Material}";
        switch (a[0])
        {
            case "look":
                if (OpenRing is Ui.ToolWheel ring) ring.Feed(new Vector2(F(a[1]), F(a[2])));
                else _camera.Set(_camera.GlobalPosition, _camera.Rotation.Y - F(a[1]) * _camera.Sensitivity, Mathf.Clamp(_camera.Pitch - F(a[2]) * _camera.Sensitivity, -1.55f, 1.55f));
                if (GizmoDragging) FeedGizmoDrag(new Vector2(F(a[1]), F(a[2])));
                break;
            case "aim":
                var to = (WorldCoords.FromUnreal(F(a[1]) * 100, F(a[2]) * 100, ground + F(a[3]) * 100) - _camera.GlobalPosition).Normalized();
                _camera.Set(_camera.GlobalPosition, Mathf.Atan2(-to.X, -to.Z), Mathf.Asin(to.Y));
                break;
            case "cam": _camera.Set(WorldCoords.FromUnreal(F(a[1]) * 100, F(a[2]) * 100, ground + F(a[3]) * 100), WorldCoords.YawFromUnreal(F(a[4])), Mathf.DegToRad(F(a[5]))); break;
            case "state":
                var c = CameraUu();
                GD.Print($"[{line}] tool {_tool}, snap {(_snap ? "on" : "off")}, held {_template?.PrefabId ?? "-"}, menu or dialog open {PlayFree()}, left held {Input.IsMouseButtonPressed(MouseButton.Left)}, camera {c.X / 100:0.0},{c.Y / 100:0.0},{(c.Z - ground) / 100:0.0}, {(_camera.Walking ? "walking" : "flying")}");
                GD.Print($"    ghost: {(_ghost == null ? "-" : P(_ghost))}\n    aimed: {(PickObject(AimPoint()) is PlacedObject ao ? P(ao) : "-")}\n    selected {_objects.Selected.Count}: {string.Join("; ", _objects.Selected.Take(8).Select(P))}\n    hint: {_crosshair.Hint.Replace("\n", " / ")}\n    keys: {string.Join(", ", (_crosshair.Chips ?? System.Array.Empty<(string, string)>()).Select(c => c.Item1 + " " + c.Item2))}\n    status: {_status?.Text}");
                break;
            case "objects":
                GD.Print($"[{line}] {_objects.Objects.Count} objects, {_dirt.Areas.Count} dirt areas, {_dirt.Spheres.Count} brush balls, {_water.Bodies.Count} water");
                foreach (var o in _objects.Objects.Take(80)) GD.Print("    " + P(o));
                foreach (var d in _dirt.Areas.Take(20)) GD.Print($"    dirt {d.X0},{d.Y0}..{d.X1},{d.Y1} raise {_dirt.RaiseOf(d):0} top {(_dirt.SurfaceUu((d.X0 + d.X1) / 2, (d.Y0 + d.Y1) / 2) - ground) / 100:0.00}{(d.Solid ? " solid" : "")}{(d.Flat ? " flat" : "")}");
                foreach (var s in _dirt.Spheres.Take(20)) GD.Print($"    ball r {s.R * 0.3:0.00} m");
                foreach (var w in _water.Bodies.Take(20)) GD.Print($"    water {w.X0},{w.Y0}..{w.X1},{w.Y1} level {(w.Level - ground) / 100:0.00}{(w.Pool ? " pool" : "")}");
                break;
        }
    }
}
