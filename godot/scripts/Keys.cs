using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

namespace DrainSimMapEditor;

/// <summary>Everything a key or mouse button does while you build. Each can get another key under Settings › Keys.</summary>
public enum Act
{
    Forward, Back, Left, Right, Up, Down, Walk,
    Use, Cancel, Take, WheelUp, WheelDown, Add, OneSide, HotbarScroll, Fine,
    Tools, Prefabs, Settings, Snap, Free, Next, Level, Type, More, Less, Delete, AxisX, AxisY, AxisZ, ShowHidden,
    Slot1, Slot2, Slot3, Slot4, Slot5, Slot6, Slot7, Slot8, Slot9,
    Save, Undo, Redo, Play, KeyList, HideList, Expert, Dots, FullScreen,
    TutorialNext, TutorialBack, NextChapter, LastChapter, Picture,
}

/// <summary>
/// The player's keys. The code asks for the default keys everywhere; In() turns an event of a changed key into the event of the
/// default one, where input comes in. With nothing changed every event passes as it is. Esc is fixed: it always leads out.
/// </summary>
public static class Keys
{
    /// <summary>A key or a mouse button (one of the two), for keys also the modifiers held with it. Neither: no key.</summary>
    public readonly record struct Bind(Key Code, MouseButton Button = MouseButton.None, bool Ctrl = false, bool Alt = false, bool Shift = false)
    {
        public bool None => Code == Key.None && Button == MouseButton.None;
        public bool Wheel => Button is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;
        public bool Modifier => Code is Key.Ctrl or Key.Alt or Key.Shift or Key.Meta;
        /// <summary>For the settings file: "Ctrl+G", "Mouse8", "" = none.</summary>
        public string Text => None ? "" : Button != MouseButton.None ? $"Mouse{(int)Button}" : (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + OS.GetKeycodeString(Code);
        public static bool TryParse(string s, out Bind b)
        {
            b = default;
            if (s.Length == 0) return true;
            if (s.StartsWith("Mouse") && int.TryParse(s[5..], out int n)) { b = new(Key.None, (MouseButton)n); return n is > 0 and < 10; }
            bool Off(string m) { if (!s.StartsWith(m) || s.Length == m.Length) return false; s = s[m.Length..]; return true; }
            bool c = Off("Ctrl+"), a = Off("Alt+"), h = Off("Shift+");
            b = new(OS.FindKeycodeFromString(s), Ctrl: c, Alt: a, Shift: h);
            return b.Code != Key.None;
        }
    }

    /// <summary>`Hold`: works while it is held (no wheel, no Ctrl+...). `Family`: actions of one family may share a key, they never
    /// happen at once. `Alone`: used in a place of its own (a window, the photo view), it clashes with nothing.</summary>
    public sealed record Info(Act Act, string Group, string Name, string About, Bind Default, bool Hold = false, int Family = 0, bool Alone = false, bool Physical = false);

    static Info K(Act a, string group, string name, Key key, string about = "", bool hold = false, bool ctrl = false, bool alt = false, bool alone = false, bool physical = false, int family = 0)
        => new(a, group, name, about, new(key, Ctrl: ctrl, Alt: alt), hold, family, alone, physical);
    static Info M(Act a, string name, MouseButton b, string about, bool hold = false) => new(a, "Mouse", name, about, new(Key.None, b), hold);

    public static readonly Info[] All =
    {
        K(Act.Forward, "Flying and walking", "Forward", Key.W, hold: true, physical: true), K(Act.Back, "Flying and walking", "Back", Key.S, hold: true, physical: true),
        K(Act.Left, "Flying and walking", "Left", Key.A, hold: true, physical: true), K(Act.Right, "Flying and walking", "Right", Key.D, hold: true, physical: true),
        K(Act.Up, "Flying and walking", "Up", Key.Space, "Jump while walking.", hold: true, physical: true), K(Act.Down, "Flying and walking", "Down", Key.Shift, "Run while walking.", hold: true, physical: true),
        K(Act.Walk, "Flying and walking", "Walk / fly", Key.F, physical: true),
        M(Act.Use, "Use the tool", MouseButton.Left, "Select, place, drag, draw.", hold: true),
        M(Act.Cancel, "Cancel, put away", MouseButton.Right, "One step back in every tool."),
        M(Act.Take, "Take the aimed prefab", MouseButton.Middle, "With Paint: its material. With Water: its depth."),
        M(Act.WheelUp, "Turn, bigger, higher", MouseButton.WheelUp, "What the wheel does, one step up."),
        M(Act.WheelDown, "Turn back, smaller, lower", MouseButton.WheelDown, "What the wheel does, one step down."),
        K(Act.Add, "Mouse", "Hold: add to the selection", Key.Ctrl, "With a click or a box.", hold: true, family: 1),
        K(Act.OneSide, "Mouse", "Hold: scale one side only", Key.Ctrl, "While you drag a handle.", hold: true, family: 1),
        K(Act.HotbarScroll, "Mouse", "Hold: wheel scrolls the hotbar", Key.Ctrl, hold: true, family: 1),
        K(Act.Fine, "Mouse", "Hold: fine steps", Key.Shift, "While you drag a field's name in Object settings.", hold: true, alone: true),
        K(Act.Tools, "Building", "Tool ring", Key.Q, "Hold it, point, let go.", hold: true), K(Act.Prefabs, "Building", "Prefabs", Key.Tab),
        K(Act.Settings, "Building", "Object settings", Key.E, "Of what you aim at."), K(Act.Delete, "Building", "Delete", Key.Delete, "What you aim at, or the selection."),
        K(Act.Snap, "Building", "Snapping on / off", Key.G), K(Act.Free, "Building", "Hold: snapping the other way round", Key.Alt, "While you place.", hold: true),
        K(Act.Next, "Building", "Next piece at this spot", Key.V), K(Act.Level, "Building", "Dirt: level top", Key.B, "Again: it follows the ground."),
        K(Act.Type, "Building", "Type of dirt or water", Key.R, "Area, fill, brush ... / box, pool."),
        K(Act.More, "Building", "More", Key.Plus, "Brush size, ramp tilt, fine height.", hold: true), K(Act.Less, "Building", "Less", Key.Minus, hold: true),
        K(Act.AxisX, "Building", "Hold: only along X", Key.X, "With the wheel or while dragging.", hold: true), K(Act.AxisY, "Building", "Hold: only along Y", Key.Y, hold: true),
        K(Act.AxisZ, "Building", "Hold: only up and down", Key.Z, hold: true), K(Act.ShowHidden, "Building", "Show everything hidden", Key.H, alt: true),
        K(Act.Slot1, "Hotbar", "Slot 1", Key.Key1), K(Act.Slot2, "Hotbar", "Slot 2", Key.Key2), K(Act.Slot3, "Hotbar", "Slot 3", Key.Key3),
        K(Act.Slot4, "Hotbar", "Slot 4", Key.Key4), K(Act.Slot5, "Hotbar", "Slot 5", Key.Key5), K(Act.Slot6, "Hotbar", "Slot 6", Key.Key6),
        K(Act.Slot7, "Hotbar", "Slot 7", Key.Key7), K(Act.Slot8, "Hotbar", "Slot 8", Key.Key8), K(Act.Slot9, "Hotbar", "Slot 9", Key.Key9),
        K(Act.Save, "Level and view", "Save", Key.S, ctrl: true), K(Act.Undo, "Level and view", "Undo", Key.Z, "With Shift: redo.", ctrl: true), K(Act.Redo, "Level and view", "Redo", Key.Y, ctrl: true),
        K(Act.Play, "Level and view", "Play in DrainSim", Key.F5), K(Act.KeyList, "Level and view", "Key list", Key.F1, "This tool's keys, all keys, closed."),
        K(Act.HideList, "Level and view", "Key list on / off", Key.H), K(Act.Expert, "Level and view", "Expert view", Key.F2), K(Act.Dots, "Level and view", "Grid dots in every tool", Key.F3),
        K(Act.FullScreen, "Level and view", "Full screen", Key.F11),
        K(Act.TutorialNext, "Tutorial and picture", "Tutorial: next step", Key.Enter), K(Act.TutorialBack, "Tutorial and picture", "Tutorial: step before", Key.Backspace),
        K(Act.NextChapter, "Tutorial and picture", "Tutorial: next chapter", Key.Pagedown), K(Act.LastChapter, "Tutorial and picture", "Tutorial: chapter before", Key.Pageup),
        K(Act.Picture, "Tutorial and picture", "Take the level's picture", Key.Enter, "After Publish › Take a picture.", alone: true),
    };
    static readonly Dictionary<Act, Info> ByAct = All.ToDictionary(i => i.Act);
    public static Info Of(Act a) => ByAct[a];

    // ---------------------------------------------------------------- which key an action has
    static Dictionary<Act, Bind> _changed = new();
    /// <summary>Only the changed ones, from the settings' text ("Settings=T;Snap=Ctrl+G").</summary>
    public static Dictionary<Act, Bind> Parse(string text)
    {
        var d = new Dictionary<Act, Bind>();
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = part.IndexOf('=');
            if (at > 0 && Enum.TryParse(part[..at], out Act a) && ByAct.TryGetValue(a, out var info) && Bind.TryParse(part[(at + 1)..], out var b) && b != info.Default && b.Code != Key.Escape) d[a] = b;
        }
        return d;
    }
    public static string Write(Dictionary<Act, Bind> changed) => string.Join(";", changed.Where(c => c.Value != Of(c.Key).Default).OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value.Text}"));
    public static void Use(string text) { _changed = Parse(text); _down.Clear(); }
    public static Bind Get(Dictionary<Act, Bind> changed, Act a) => changed.TryGetValue(a, out var b) ? b : Of(a).Default;
    static Bind Get(Act a) => Get(_changed, a);
    public static bool Changed(Act a) => _changed.ContainsKey(a);

    static bool Clash(Info a, Info b) => a.Act != b.Act && !a.Alone && !b.Alone && (a.Family == 0 || a.Family != b.Family);

    /// <summary>Why this key does not suit the action, or null.</summary>
    public static string Unfit(Act a, Bind b)
    {
        var i = Of(a);
        if (b.Code == Key.Escape) return "Esc always opens the menu and closes windows. Take another key.";
        if (i.Hold && b.Wheel) return "This one is held down: the wheel cannot do that.";
        if (i.Hold && (b.Ctrl || b.Alt || b.Shift)) return "This one is held down: take a single key.";
        if (!i.Hold && b.Modifier) return "Ctrl, Alt and Shift only work for what is held down, or together with another key.";
        return null;
    }

    /// <summary>Gives the action this key. Whoever had it gets the old one in exchange, or none when that does not suit it.
    /// Returns a sentence about it, or null when the key was free.</summary>
    public static string Set(Dictionary<Act, Bind> changed, Act a, Bind b)
    {
        var old = Get(changed, a);
        if (b == old) return null;
        var had = All.Where(i => Clash(i, Of(a)) && Get(changed, i.Act) == b).ToList();
        void Put(Act x, Bind k) { if (k == Of(x).Default) changed.Remove(x); else changed[x] = k; }
        Put(a, b);
        if (b.None) return null;
        foreach (var i in had)
        {
            bool fits = !old.None && Unfit(i.Act, old) == null && !All.Any(o => o.Act != a && Clash(o, i) && !had.Contains(o) && Get(changed, o.Act) == old);
            Put(i.Act, fits ? old : default);
        }
        if (had.Count == 0) return null;
        var now = Get(changed, had[0].Act);
        string who = string.Join(" and ", had.Select(i => $"\"{i.Name}\""));
        return now.None ? $"{who} had {Name(b)} and has no key now." : $"{who} had {Name(b)}: the two changed places, it is on {Name(now)} now.";
    }

    /// <summary>What the key is called on screen; `brief`: the mouse as LMB, RMB, MMB.</summary>
    public static string Name(Bind b, bool brief = false)
    {
        if (b.None) return "no key";
        if (b.Button != MouseButton.None) return b.Button switch
        {
            MouseButton.Left => brief ? "LMB" : "Left click", MouseButton.Right => brief ? "RMB" : "Right click", MouseButton.Middle => brief ? "MMB" : "Middle click",
            MouseButton.WheelUp => "Wheel up", MouseButton.WheelDown => "Wheel down", MouseButton.WheelLeft => "Wheel left", MouseButton.WheelRight => "Wheel right",
            MouseButton.Xbutton1 => "Mouse 4", MouseButton.Xbutton2 => "Mouse 5", _ => $"Mouse {(int)b.Button - 2}",
        };
        string key = b.Code switch { Key.Plus => "+", Key.Minus => "-", Key.Delete => "Del", Key.Pagedown => "Page Down", Key.Pageup => "Page Up", Key.Comma => ",", Key.Period => ".", _ => OS.GetKeycodeString(b.Code) };
        return (b.Ctrl ? "Ctrl+" : "") + (b.Alt ? "Alt+" : "") + (b.Shift ? "Shift+" : "") + key;
    }
    public static string Name(Act a, bool brief = false) => Name(Get(a), brief);

    // ---------------------------------------------------------------- input
    /// <summary>The mouse looks around (its clicks belong to the view). A hidden test window never catches it: a test says so.</summary>
    public static bool TestInView;
    static bool InView => TestInView || Input.MouseMode == Input.MouseModeEnum.Captured;
    static readonly InputEvent Nothing = new InputEventAction();
    /// <summary>What each key or button that is down was turned into, so that letting go ends the same thing.</summary>
    static readonly Dictionary<(Key, MouseButton), Act> _down = new();

    /// <summary>The event the code knows for what the player pressed. `typing`: a text field has the keyboard, letters are letters.</summary>
    public static InputEvent In(InputEvent e, bool typing = false)
    {
        if (_changed.Count == 0) return e;
        if (e is InputEventKey k)
        {
            if (k.Keycode == Key.Escape || typing && !k.CtrlPressed && !k.AltPressed && (long)k.Keycode < (long)Key.Special) return e;
            return Turn(e, (Code(k), MouseButton.None), k.Pressed, k.Echo, k.CtrlPressed, k.AltPressed, k.ShiftPressed, k.PhysicalKeycode, typing);
        }
        if (e is InputEventMouseButton m && (InView || !m.Pressed && _down.ContainsKey((Key.None, m.ButtonIndex))))
            return Turn(e, (Key.None, m.ButtonIndex), m.Pressed, false, m.CtrlPressed, m.AltPressed, m.ShiftPressed, Key.None, false);
        return e;
    }
    static Key Code(InputEventKey k) => k.Keycode != Key.None ? k.Keycode : k.PhysicalKeycode;

    static InputEvent Turn(InputEvent e, (Key Code, MouseButton Button) raw, bool pressed, bool echo, bool ctrl, bool alt, bool shift, Key physical, bool typing)
    {
        Act? hit = null;
        if (!pressed) { if (_down.TryGetValue(raw, out var was)) hit = was; }
        else
        {
            if (raw.Code == Key.Ctrl) ctrl = false; if (raw.Code == Key.Alt) alt = false; if (raw.Code == Key.Shift) shift = false;
            // Ctrl held for flying is no Ctrl+key
            bool plain = !ctrl || FlyKey(Key.Ctrl);
            int best = -1;
            foreach (var i in All)
            {
                if (i.Alone) continue;
                var b = Get(i.Act);
                bool same = raw.Button != MouseButton.None ? b.Button == raw.Button : b.Button == MouseButton.None && b.Code != Key.None && b.Code == (i.Physical && !Changed(i.Act) ? physical : raw.Code);
                if (!same || b.Ctrl && !ctrl || b.Alt && !alt || b.Shift && !shift || raw.Button == MouseButton.None && !b.Ctrl && !plain) continue;
                int mods = (b.Ctrl ? 1 : 0) + (b.Alt ? 1 : 0) + (b.Shift ? 1 : 0);
                if (mods > best) { best = mods; hit = i.Act; }
            }
            if (hit is Act now) _down[raw] = now; else _down.Remove(raw);
        }
        // (an unchanged key with Ctrl held to fly: without the Ctrl, or Z would be Ctrl+Z)
        if (hit is Act a) return Changed(a) || e is InputEventMouseButton || ctrl && !Of(a).Default.Ctrl ? Event(e, Of(a).Default, pressed, echo, shift, typing) : e;
        // the old key of an action that has another one now does nothing
        bool freed = _changed.Keys.Any(x => Of(x) is { Alone: false } i && (raw.Button != MouseButton.None ? i.Default.Button == raw.Button
            : i.Default.Button == MouseButton.None && i.Default.Code == raw.Code && (!i.Default.Ctrl || ctrl) && (!i.Default.Alt || alt)));
        return freed ? Nothing : e;
    }

    static InputEvent Event(InputEvent raw, Bind to, bool pressed, bool echo, bool shift, bool typing)
    {
        if (to.Button == MouseButton.None)
            return new InputEventKey { Keycode = to.Code, PhysicalKeycode = to.Code, KeyLabel = to.Code, Pressed = pressed, Echo = echo, CtrlPressed = to.Ctrl, AltPressed = to.Alt, ShiftPressed = shift };
        if (raw is InputEventKey && (typing || !InView)) return Nothing;   // a menu is open: a key is no click there
        bool wheel = to.Wheel;
        if (echo && !wheel) return Nothing;
        var old = raw as InputEventMouseButton;
        ulong ms = Time.GetTicksMsec(); bool twice = old == null && pressed && !wheel && ms - _lastPress < 400;   // a key pressed twice = a double click
        if (old == null && pressed && !wheel) _lastPress = twice ? 0 : ms;
        var at = old?.Position ?? (Engine.GetMainLoop() as SceneTree)?.Root.GetMousePosition() ?? default;
        return new InputEventMouseButton { ButtonIndex = to.Button, Pressed = pressed, Position = at, GlobalPosition = at, Factor = old is { Factor: > 0 } ? old.Factor : 1, DoubleClick = twice || old?.DoubleClick == true && !wheel,
            CtrlPressed = Held(wheel ? Act.HotbarScroll : Act.Add) };
    }

    static ulong _lastPress;

    static bool FlyKey(Key k) => All.Any(i => i.Group == "Flying and walking" && Get(i.Act).Code == k);
    /// <summary>Ctrl is down for a shortcut, not to fly.</summary>
    public static bool ShortcutHeld => Input.IsKeyPressed(Key.Ctrl) && !FlyKey(Key.Ctrl);

    /// <summary>The action's key is down now.</summary>
    public static bool Held(Act a)
    {
        var b = Get(a);
        if (b.None) return false;
        if (b.Button != MouseButton.None) return Input.IsMouseButtonPressed(b.Button);
        return Changed(a) ? Input.IsKeyPressed(b.Code) : Of(a).Physical ? Input.IsPhysicalKeyPressed(b.Code) : a is Act.AxisX or Act.AxisY or Act.AxisZ ? Input.IsKeyLabelPressed(b.Code) : Input.IsKeyPressed(b.Code);
    }
    /// <summary>The event says whether the modifier was held; with another key for it the key itself does.</summary>
    public static bool Held(Act a, bool inEvent) => Changed(a) ? Held(a) : inEvent;

    /// <summary>A key press is this action, for the places with keys of their own (the photo view).</summary>
    public static bool Is(InputEventKey k, Act a)
    {
        var b = Get(a);
        return b.Code != Key.None && (Code(k) == b.Code || a is Act.Picture && !Changed(a) && k.Keycode == Key.KpEnter) && k.CtrlPressed == b.Ctrl && k.AltPressed == b.Alt;
    }

    // ---------------------------------------------------------------- texts
    static string Two(Act a, Act b) => Name(a) + " / " + Name(b);
    static readonly Act[] Slots = Enumerable.Range(0, 9).Select(i => Act.Slot1 + i).ToArray();
    /// <summary>The words for default keys in a text, longest first, with what they stand for.</summary>
    static readonly (string Pattern, Act[] Acts, Func<Match, string> To)[] Words =
    {
        (@"Alt\+H", new[] { Act.ShowHidden }, _ => Name(Act.ShowHidden)), (@"Ctrl\+Z", new[] { Act.Undo }, _ => Name(Act.Undo)), (@"Ctrl\+Y", new[] { Act.Redo }, _ => Name(Act.Redo)), (@"Ctrl\+S", new[] { Act.Save }, _ => Name(Act.Save)),
        (@"Ctrl(?= \+ [Ww]heel)", new[] { Act.HotbarScroll }, _ => Name(Act.HotbarScroll)), (@"Ctrl(?= \+ (LMB|click))|Ctrl(?=: adds)", new[] { Act.Add }, _ => Name(Act.Add)), (@"\bCtrl(?!\+)", new[] { Act.OneSide }, _ => Name(Act.OneSide)),
        (@"Shift(?= while dragging)|Shift(?=: fine)", new[] { Act.Fine }, _ => Name(Act.Fine)), (@"\bShift(?!\+)", new[] { Act.Down }, _ => Name(Act.Down)), (@"\bSpace\b", new[] { Act.Up }, _ => Name(Act.Up)), (@"\bAlt(?!\+)", new[] { Act.Free }, _ => Name(Act.Free)),
        (@"W A S D", new[] { Act.Forward, Act.Left, Act.Back, Act.Right }, _ => string.Join(" ", new[] { Act.Forward, Act.Left, Act.Back, Act.Right }.Select(a => Name(a)))),
        (@"X / Y / Z", new[] { Act.AxisX, Act.AxisY, Act.AxisZ }, _ => $"{Name(Act.AxisX)} / {Name(Act.AxisY)} / {Name(Act.AxisZ)}"),
        (@"\+ / -", new[] { Act.More, Act.Less }, _ => Two(Act.More, Act.Less)), (@"\+ and -", new[] { Act.More, Act.Less }, _ => Name(Act.More) + " and " + Name(Act.Less)),
        (@"1-9|a number from 1 to 9", Slots, _ => "a slot's key"),
        (@"\bTab\b", new[] { Act.Prefabs }, _ => Name(Act.Prefabs)), (@"\bDel\b", new[] { Act.Delete }, _ => Name(Act.Delete)), (@"\bEnter\b", new[] { Act.TutorialNext }, _ => Name(Act.TutorialNext)), (@"\bBackspace\b", new[] { Act.TutorialBack }, _ => Name(Act.TutorialBack)),
        (@"\bPage Down\b", new[] { Act.NextChapter }, _ => Name(Act.NextChapter)), (@"\bPage Up\b", new[] { Act.LastChapter }, _ => Name(Act.LastChapter)),
        (@"\bF11\b", new[] { Act.FullScreen }, _ => Name(Act.FullScreen)), (@"\bF1\b", new[] { Act.KeyList }, _ => Name(Act.KeyList)), (@"\bF2\b", new[] { Act.Expert }, _ => Name(Act.Expert)), (@"\bF3\b", new[] { Act.Dots }, _ => Name(Act.Dots)), (@"\bF5\b", new[] { Act.Play }, _ => Name(Act.Play)),
        (@"\bLMB\b", new[] { Act.Use }, _ => Name(Act.Use, true)), (@"\bRMB\b", new[] { Act.Cancel }, _ => Name(Act.Cancel, true)), (@"\bMMB\b", new[] { Act.Take }, _ => Name(Act.Take, true)),
        (@"Left click|left click|(?<=[Hh]old )left\b|\bLeft(?= \(| on )", new[] { Act.Use }, _ => Name(Act.Use, true)), (@"[Rr]ight click", new[] { Act.Cancel }, _ => Name(Act.Cancel)), (@"[Mm]iddle click", new[] { Act.Take }, _ => Name(Act.Take)),
        (@"[Tt]he wheel\b|\b[Ww]heel\b", new[] { Act.WheelUp, Act.WheelDown }, _ => Two(Act.WheelUp, Act.WheelDown)),
        (@"(?<![\w'+-])E(?![\w'-])", new[] { Act.Settings }, _ => Name(Act.Settings)), (@"(?<![\w'+-])Q(?![\w'-])", new[] { Act.Tools }, _ => Name(Act.Tools)), (@"(?<![\w'+-])G(?![\w'-])", new[] { Act.Snap }, _ => Name(Act.Snap)),
        (@"(?<![\w'+-])V(?![\w'-])", new[] { Act.Next }, _ => Name(Act.Next)), (@"(?<![\w'+-])B(?![\w'-])", new[] { Act.Level }, _ => Name(Act.Level)), (@"(?<![\w'+-])R(?![\w'-])", new[] { Act.Type }, _ => Name(Act.Type)),
        (@"(?<![\w'+-])F(?![\w'-])", new[] { Act.Walk }, _ => Name(Act.Walk)), (@"(?<![\w'+-])H(?![\w'-])", new[] { Act.HideList }, _ => Name(Act.HideList)),
        (@"(?<![\w'+-])X(?![\w'-])", new[] { Act.AxisX }, _ => Name(Act.AxisX)), (@"(?<![\w'+-])Y(?![\w'-])", new[] { Act.AxisY }, _ => Name(Act.AxisY)), (@"(?<![\w'+-])Z(?![\w'-])", new[] { Act.AxisZ }, _ => Name(Act.AxisZ)),
    };
    /// <summary>In the tutorial also a slot's number: "Press 7", "(1)", "6, then R", "8".</summary>
    static readonly (string, Act[], Func<Match, string>) Digit = (@"(?<=[Pp]ress |\()[1-9](?=\)|\b(?!-))|^[1-9](?=$|,)", Slots, m => Name(Act.Slot1 + (m.Value[0] - '1')));
    static readonly Regex Plain = Join(Words), WithSlots = Join(Words.Append(Digit).ToArray());
    static Regex Join((string Pattern, Act[], Func<Match, string>)[] w) => new(string.Join("|", w.Select((x, i) => $"(?<w{i}>{x.Pattern})")), RegexOptions.ExplicitCapture);

    /// <summary>A text written with the default keys, with the player's own.</summary>
    public static string Say(string text, bool slots = false)
    {
        if (_changed.Count == 0 || string.IsNullOrEmpty(text)) return text;
        return (slots ? WithSlots : Plain).Replace(text, m =>
        {
            for (int i = 0; i <= Words.Length; i++)
            {
                if (!m.Groups[$"w{i}"].Success) continue;
                var w = i < Words.Length ? Words[i] : Digit;
                return w.Item2.Any(Changed) ? w.Item3(m) : m.Value;
            }
            return m.Value;
        });
    }
}
