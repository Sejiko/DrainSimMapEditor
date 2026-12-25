using System.Collections.Generic;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Top-right list of the keys that matter for the current tool (H hides it).</summary>
public partial class KeymapPanel : PanelContainer
{
    readonly VBoxContainer _box;
    public KeymapPanel()
    {
        ThemeTypeVariation = "Overlay";
        MouseFilter = MouseFilterEnum.Ignore;
        _box = VBox(3);
        AddChild(_box);
    }

    /// <summary>`small`: the full list, 25 lines and more: closer together, it has to end above the hotbar.</summary>
    public void Show(string title, IEnumerable<(string Key, string What)> keys, string footer = "H hides this", bool small = false)
    {
        foreach (var c in _box.GetChildren()) { _box.RemoveChild(c); c.QueueFree(); }
        _box.AddThemeConstantOverride("separation", small ? 0 : 3);
        _box.AddChild(Lbl(Keys.Say(title).ToUpperInvariant(), "HeaderSmall"));
        foreach (var (key, what) in keys.Select(x => (Keys.Say(x.Key), Keys.Say(x.What))))
        {
            var row = HBox(10);
            var k = Lbl(key);
            k.CustomMinimumSize = new Vector2(140, 0);
            k.AddThemeFontSizeOverride("font_size", small ? 13 : 16);
            k.AddThemeColorOverride("font_color", UiTheme.Hover);
            row.AddChild(k);
            var w = Lbl(what, "Muted");
            if (small) w.AddThemeFontSizeOverride("font_size", 13);
            if (small && key.Length == 0) k.AddThemeFontSizeOverride("font_size", 6);   // the gap between the tool's keys and the rest
            if (small && key.Length == 0) w.AddThemeFontSizeOverride("font_size", 6);
            row.AddChild(w);
            _box.AddChild(row);
        }
        if (!string.IsNullOrEmpty(footer)) _box.AddChild(Lbl(Keys.Say(footer), "Muted"));
    }
}
