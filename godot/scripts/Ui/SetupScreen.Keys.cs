using System.Collections.Generic;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>The Keys page: every action's key, changed by pressing the new one.</summary>
public partial class SetupScreen
{
    readonly Dictionary<Act, (Button Key, Button Back, Label Note)> _keyRows = new();
    Act? _listen;          // the action that waits for its new key
    Key _listenModifier;   // Ctrl, Alt or Shift went down: alone, or with a key that follows?

    void KeysPage(VBoxContainer page)
    {
        _listen = null; _keyRows.Clear();
        page.AddChild(Lbl("Click a key, then press the new one: a key, a mouse button or the wheel, also together with Ctrl, Alt or Shift. Esc cancels, and always stays the key for the menu.", "Muted", wrap: true));
        foreach (var group in Keys.All.GroupBy(i => i.Group))
        {
            var acts = group.Select(i => i.Act).ToHashSet();
            var card = Card(page, group.Key, _ => { var changed = Keys.Parse(_s.KeyChanges); foreach (var a in acts) changed.Remove(a); _s.KeyChanges = Keys.Write(changed); });
            foreach (var i in group)
            {
                if (card.GetChildCount() > 1) card.AddChild(new HSeparator());
                var row = HBox(12); row.CustomMinimumSize = new Vector2(0, 42);
                var words = VBox(0); words.SizeFlagsHorizontal = SizeFlags.ExpandFill; words.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                words.AddChild(Lbl(i.Name, wrap: true));
                if (i.About.Length > 0) words.AddChild(Lbl(i.About, "Muted", wrap: true));
                var note = Lbl("", wrap: true); note.AddThemeColorOverride("font_color", UiTheme.Warning); note.Visible = false;
                words.AddChild(note);
                row.AddChild(words);
                var act = i.Act;
                var back = Btn("Default", () => Bind(act, Keys.Of(act).Default), "FlatButton", 90);
                back.TooltipText = "Back to " + Keys.Name(i.Default);
                var key = Btn("", () => Listen(act), null, 200);
                back.FocusMode = key.FocusMode = FocusModeEnum.None;
                back.SizeFlagsVertical = key.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                row.AddChild(back); row.AddChild(key);
                card.AddChild(row);
                _keyRows[act] = (key, back, note);
            }
        }
        ShowKeys();
    }

    void ShowKeys()
    {
        var changed = Keys.Parse(_s.KeyChanges);
        foreach (var (act, row) in _keyRows)
        {
            var b = Keys.Get(changed, act);
            row.Key.Text = _listen == act ? "Press a key ..." : Keys.Name(b);
            if (_listen == act) row.Key.AddThemeColorOverride("font_color", UiTheme.Accent);
            else if (b.None) row.Key.AddThemeColorOverride("font_color", UiTheme.Warning);
            else row.Key.RemoveThemeColorOverride("font_color");
            row.Back.Modulate = changed.ContainsKey(act) ? Colors.White : Colors.Transparent;   // (keeps its room: the keys stay in line)
            row.Back.MouseFilter = changed.ContainsKey(act) ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        }
    }

    void Listen(Act a) { foreach (var r in _keyRows.Values) r.Note.Visible = false; _listen = a; _listenModifier = Key.None; ShowKeys(); }

    void Bind(Act a, Keys.Bind b)
    {
        foreach (var r in _keyRows.Values) r.Note.Visible = false;
        _listen = null;
        string say = Keys.Unfit(a, b);
        if (say == null) { var changed = Keys.Parse(_s.KeyChanges); say = Keys.Set(changed, a, b); _s.KeyChanges = Keys.Write(changed); }
        if (say != null) { _keyRows[a].Note.Text = say; _keyRows[a].Note.Visible = true; }
        ShowKeys();
    }

    /// <summary>While a row waits: the next key or button is its new one, whatever it does otherwise.</summary>
    public override void _Input(InputEvent e)
    {
        if (_listen is not Act a || !IsVisibleInTree()) return;
        if (e is InputEventMouseButton m)
        {   // a left click beside the row's own button only cancels (it would have become the new key)
            if (m.ButtonIndex == MouseButton.Left && !_keyRows[a].Key.GetGlobalRect().HasPoint(m.Position)) { if (m.Pressed) { _listen = null; ShowKeys(); } return; }
            GetViewport().SetInputAsHandled();
            if (m.Pressed) Bind(a, new(Key.None, m.ButtonIndex));
        }
        else if (e is InputEventKey { Echo: false } k)
        {
            GetViewport().SetInputAsHandled();
            var code = k.Keycode != Key.None ? k.Keycode : k.PhysicalKeycode;
            if (code == Key.Escape) { if (k.Pressed) { _listen = null; ShowKeys(); } return; }
            bool modifier = code is Key.Ctrl or Key.Alt or Key.Shift or Key.Meta;
            if (k.Pressed && modifier) _listenModifier = code;
            else if (k.Pressed) Bind(a, new(code, MouseButton.None, k.CtrlPressed, k.AltPressed, k.ShiftPressed));
            else if (code == _listenModifier) Bind(a, new(code));   // let go without another key: the modifier itself
        }
    }
    /// <summary>Self-tests: an action's row as it shows.</summary>
    public (string Key, string Note) KeyRow(Act a) => (_keyRows[a].Key.Text, _keyRows[a].Note.Visible ? _keyRows[a].Note.Text : "");
    public void PressKeyRow(Act a) => Listen(a);
}
