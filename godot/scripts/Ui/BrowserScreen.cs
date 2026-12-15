using System;
using System.IO;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Level browser ("Edit level"): one card per project, newest first, with open, duplicate, rename and delete.</summary>
public partial class BrowserScreen : Control
{
    readonly App _app;
    HFlowContainer _grid;

    public BrowserScreen(App app)
    {
        _app = app;
        Fill(this);
        AddChild(Backdrop(2));

        var margin = Fill(Margins(96, 48, 96, 32));
        AddChild(margin);
        var col = VBox(16);
        margin.AddChild(col);

        var back = Btn("‹  Back", app.ShowStart, "FlatButton");
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        col.AddChild(back);
        var head = HBox(12);
        head.AddChild(Lbl("Your levels", "HeaderLarge"));
        head.AddChild(Spacer());
        var openFolder = Btn("Open project folder", OpenProjectsFolder, "FlatButton");
        openFolder.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(openFolder);
        col.AddChild(head);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(scroll);
        _grid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("h_separation", 18);
        _grid.AddThemeConstantOverride("v_separation", 18);
        scroll.AddChild(_grid);
        Refresh();
    }

    void Refresh()
    {
        foreach (var c in _grid.GetChildren()) c.QueueFree();
        var projects = LevelProject.List(_app.Settings.EffectiveProjectsDir);
        if (projects.Count == 0)
        {
            var empty = VBox(12);
            empty.AddChild(Gap(60));
            empty.AddChild(Lbl("No levels yet.", "HeaderMedium"));
            empty.AddChild(Lbl($"Levels are kept in {_app.Settings.EffectiveProjectsDir}", "Muted"));
            var create = Btn("Create level", _app.ShowCreate, "AccentButton", 200);
            create.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            empty.AddChild(create);
            _grid.AddChild(empty);
            return;
        }
        foreach (var p in projects) _grid.AddChild(Card(p));
    }

    Control Card(LevelProject p)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(320, 0), MouseFilter = MouseFilterEnum.Stop };
        static Label Line(string text)
        {
            var l = Lbl(text, "Muted");
            l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            l.TooltipText = text;
            l.MouseFilter = MouseFilterEnum.Pass;
            return l;
        }
        var box = VBox(6);
        card.AddChild(box);
        var tex = LoadImage(p.CardImagePath) ?? LoadImage(BaseWorlds.PreviewPath(p.BaseWorld));
        box.AddChild(Picture(tex, new Vector2(300, 169)));
        var title = Lbl(p.Title);
        title.AddThemeFontSizeOverride("font_size", 20);
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.CustomMinimumSize = new Vector2(170, 0);
        var row = HBox(4);
        row.AddChild(title);
        var rename = Btn("Rename", () => OnMenu(p, 2), "FlatButton");   // 4.3: renaming was hidden in the ••• menu
        rename.TooltipText = "Rename (the folder and scene name follow the title)";
        rename.FocusMode = FocusModeEnum.None;
        row.AddChild(rename);
        row.AddChild(Spacer());
        var menu = new MenuButton { Text = "•••", Flat = true, TooltipText = "More" };
        var pop = menu.GetPopup();
        pop.AddItem("Open", 0);
        pop.AddItem("Duplicate", 1);
        pop.AddItem("Rename", 2);
        pop.AddItem("Show in file manager", 3);
        pop.AddSeparator();
        pop.AddItem("Delete", 4);
        pop.IdPressed += id => OnMenu(p, (int)id);
        var del = Btn("Delete", () => OnMenu(p, 4), "FlatButton");
        del.TooltipText = "Move this level to the trash (asks first)";
        del.AddThemeColorOverride("font_color", UiTheme.Error);
        del.AddThemeColorOverride("font_hover_color", UiTheme.Error.Lightened(0.3f));
        del.FocusMode = FocusModeEnum.None;
        row.AddChild(del);
        row.AddChild(menu);
        box.AddChild(row);
        box.AddChild(Line($"{BaseWorlds.Get(p.BaseWorld).Name}   ·   edited {LevelProject.Ago(p.Modified)}"));
        box.AddChild(Line(p.LastExported.HasValue ? $"projects/{p.Name}   ·   exported {LevelProject.Ago(p.LastExported.Value)}" : $"projects/{p.Name}   ·   not exported yet"));

        card.MouseEntered += () => card.ThemeTypeVariation = "CardHover";
        card.MouseExited += () => card.ThemeTypeVariation = "Card";
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) Open(p);
        };
        return card;
    }

    void Open(LevelProject p)
    {
        try { _app.OpenEditor(LevelProject.Load(p.Folder)); }
        catch (Exception e) { Info(this, "Open level", $"Could not open {p.Name}:\n{e.Message}"); }
    }

    void OnMenu(LevelProject p, int id)
    {
        switch (id)
        {
            case 0: Open(p); break;
            case 1:
                Prompt(this, "Duplicate level", "Title of the copy:", p.Title + " copy", "Duplicate", t =>
                {
                    try { p.Duplicate(t); Refresh(); }
                    catch (Exception e) { Info(this, "Duplicate", e.Message); }
                });
                break;
            case 2:
                Prompt(this, "Rename level", "New title (the folder and scene name follow it):", p.Title, "Rename", t =>
                {
                    try { p.Rename(t); Refresh(); }
                    catch (Exception e) { Info(this, "Rename", e.Message); }
                });
                break;
            case 3: OS.ShellShowInFileManager(p.Folder); break;
            case 4:
                Confirm(this, "Delete level", $"Move \"{p.Title}\" (projects/{p.Name}) to the trash?\n\nScenes already exported to the level editor stay there.", "Move to trash", () =>
                {
                    var err = OS.MoveToTrash(p.Folder);
                    if (err != Error.Ok) Info(this, "Delete", $"Could not move it to the trash ({err}).");
                    Refresh();
                });
                break;
        }
    }

    void OpenProjectsFolder()
    {
        string dir = _app.Settings.EffectiveProjectsDir;
        Directory.CreateDirectory(dir);
        OS.ShellOpen(dir);
    }
}
