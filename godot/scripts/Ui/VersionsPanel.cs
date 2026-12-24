using System;
using System.Globalization;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>"Earlier versions" of a level (playtest 1, 55: like Satisfactory's load list): the saved level, its autosaves and
/// the saves before it, newest first, each with its age and what is in it. Opened from Esc and from the level list.</summary>
public partial class VersionsPanel : Control
{
    public VersionsPanel(string folder, string title, Action<LevelProject.Version> load)
    {
        Fill(this);
        Theme = UiTheme.Shared;
        MouseFilter = MouseFilterEnum.Stop;
        AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.7f }, MouseFilter = MouseFilterEnum.Stop }));
        var center = Fill(new CenterContainer { MouseFilter = MouseFilterEnum.Ignore });
        AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(780, 0) };
        center.AddChild(panel);
        var col = VBox(12);
        panel.AddChild(col);
        var head = HBox(12);
        var titles = VBox(2);
        titles.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titles.AddChild(Lbl("EARLIER VERSIONS", "HeaderSmall"));
        var t = Lbl(title, "HeaderMedium"); t.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        titles.AddChild(t);
        head.AddChild(titles);
        var close = Btn("Close", QueueFree, null, 120); close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(close);
        col.AddChild(head);
        var note = Lbl("Load one to look at it or go on from there. Nothing is overwritten until you save, and what was saved before stays in this list.", "Muted", wrap: true);
        note.CustomMinimumSize = new Vector2(740, 0);
        col.AddChild(note);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(scroll);
        var list = VBox(6);
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(list);
        var all = LevelProject.Versions(folder);
        foreach (var v in all) list.AddChild(Row(v, load));
        if (all.Count == 0) list.AddChild(Lbl("Nothing saved yet.", "Muted"));
        Ready += () => Callable.From(() => scroll.CustomMinimumSize = new Vector2(0, Math.Min(list.GetCombinedMinimumSize().Y, GetViewportRect().Size.Y - 320))).CallDeferred();
    }

    Control Row(LevelProject.Version v, Action<LevelProject.Version> load)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card" };
        var row = HBox(14);
        card.AddChild(row);
        var kind = Lbl(v.Current ? "Saved level" : v.Auto ? "Autosave" : "Earlier save");
        kind.CustomMinimumSize = new Vector2(120, 0);
        kind.AddThemeColorOverride("font_color", v.Current ? UiTheme.Ok : v.Auto ? UiTheme.Accent : UiTheme.Muted);
        row.AddChild(kind);
        var when = VBox(0);
        when.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        when.AddChild(Lbl($"{LevelProject.Ago(v.When)}   ·   {v.When.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture)}"));
        static string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        var what = Lbl(v.Problem != null ? "This file cannot be read: " + v.Problem : $"{N(v.Objects, "object", "objects")}, {N(v.Dirt, "piece of dirt", "pieces of dirt")}, {N(v.Water, "water area", "water areas")}", "Muted", wrap: true);
        if (v.Problem != null) what.AddThemeColorOverride("font_color", UiTheme.Error);
        when.AddChild(what);
        row.AddChild(when);
        var b = Btn("Load", () => { QueueFree(); load(v); }, null, 100);
        b.Disabled = v.Problem != null; b.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(b);
        return card;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); QueueFree(); }
    }
}
