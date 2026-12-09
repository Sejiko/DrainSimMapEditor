using System;
using System.Collections.Generic;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Create level: title, optional description, base world picked from preview images.</summary>
public partial class CreateScreen : Control
{
    readonly App _app;
    readonly LineEdit _title;
    readonly TextEdit _description;
    readonly Label _folder;
    readonly Button _create;
    readonly List<PanelContainer> _cards = new();
    int _world = 2;

    public CreateScreen(App app)
    {
        _app = app;
        Fill(this);
        AddChild(Fill(new ColorRect { Color = UiTheme.Background }));

        var scroll = Fill(new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled });
        AddChild(scroll);
        var margin = Margins(96, 40, 96, 32);
        margin.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(margin);
        var col = VBox(12);
        margin.AddChild(col);

        var back = Btn("‹  Back", app.ShowStart, "FlatButton");
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        col.AddChild(back);
        col.AddChild(Lbl("Create level", "HeaderLarge"));

        var form = HBox(24);
        col.AddChild(form);
        var left = VBox(6);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1;
        form.AddChild(left);
        left.AddChild(Lbl("Title", "HeaderSmall"));
        _title = new LineEdit { PlaceholderText = "e.g. Water slide", MaxLength = 60 };
        _title.TextChanged += _ => UpdateForm();
        _title.TextSubmitted += _ => Create();
        left.AddChild(_title);
        _folder = Lbl("", "Muted");
        left.AddChild(_folder);

        var right = VBox(6);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.SizeFlagsStretchRatio = 1.4f;
        form.AddChild(right);
        right.AddChild(Lbl("Description (optional)", "HeaderSmall"));
        _description = new TextEdit { PlaceholderText = "What is this level about? You can reuse it for the Workshop page.", CustomMinimumSize = new Vector2(0, 74), WrapMode = TextEdit.LineWrappingMode.Boundary };
        right.AddChild(_description);

        col.AddChild(Gap(4));
        col.AddChild(Lbl("Base world", "HeaderSmall"));
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        col.AddChild(grid);
        foreach (var w in BaseWorlds.All) grid.AddChild(WorldCard(w));

        var buttons = HBox(12);
        col.AddChild(Gap(6));
        col.AddChild(buttons);
        buttons.AddChild(Btn("Cancel", app.ShowStart, null, 140));
        _create = Btn("Create and open", Create, "AccentButton", 220);
        buttons.AddChild(_create);

        SelectWorld(_world);
        UpdateForm();
        _title.CallDeferred(Control.MethodName.GrabFocus);
    }

    Control WorldCard(BaseWorlds.Info w)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop };
        var box = VBox(4);
        card.AddChild(box);
        var pic = new Control { CustomMinimumSize = new Vector2(0, 160), MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
        pic.AddChild(Fill(Picture(LoadImage(BaseWorlds.PreviewPath(w.Level)), Vector2.Zero)));
        if (LoadImage(BaseWorlds.MapPath(w.Level)) is Texture2D map)
        {
            var mapFrame = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = MouseFilterEnum.Ignore, TooltipText = "" };
            mapFrame.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background, UiTheme.Border, 4, 1, 2, 2));
            mapFrame.AnchorLeft = mapFrame.AnchorRight = 1;
            mapFrame.GrowHorizontal = GrowDirection.Begin;
            mapFrame.OffsetRight = -8; mapFrame.OffsetTop = 8;
            mapFrame.AddChild(Picture(map, new Vector2(64, 64)));
            pic.AddChild(mapFrame);
        }
        if (w.HasTrees)
        {
            var badge = new PanelContainer { ThemeTypeVariation = "Overlay", Position = new Vector2(8, 8), MouseFilter = MouseFilterEnum.Ignore, TooltipText = "" };
            badge.AddChild(Lbl("+ trees in game", "Muted"));
            pic.AddChild(badge);
        }
        box.AddChild(pic);
        var nameRow = HBox(6);
        var name = Lbl(w.Name);
        name.AddThemeFontSizeOverride("font_size", 17);
        nameRow.AddChild(name);
        nameRow.AddChild(Spacer());
        var view = Btn("3D view", () => ShowWorld(w), "FlatButton");
        view.TooltipText = "Look around this world in 3D";
        nameRow.AddChild(view);
        box.AddChild(nameRow);
        box.AddChild(Lbl(w.Note, "Muted", wrap: true));
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                SelectWorld(w.Level);
                if (mb.DoubleClick) Create();
            }
        };
        card.MouseEntered += () => { if (_world != w.Level) card.ThemeTypeVariation = "CardHover"; };
        card.MouseExited += () => { if (_world != w.Level) card.ThemeTypeVariation = "Card"; };
        _cards.Add(card);
        return card;
    }

    public void ShowWorld(BaseWorlds.Info w) => AddChild(new WorldPreview(w, () => SelectWorld(w.Level)));

    void SelectWorld(int level)
    {
        _world = level;
        for (int i = 0; i < _cards.Count; i++) _cards[i].ThemeTypeVariation = i == level ? "CardSelected" : "Card";
    }

    void UpdateForm()
    {
        string t = _title.Text.Trim();
        string dir = _app.Settings.EffectiveProjectsDir;
        _create.Disabled = t.Length == 0 || LevelProject.Slug(t).Length == 0 || string.IsNullOrWhiteSpace(dir);
        _folder.Text = t.Length == 0 ? "Saved in your project folder."
            : LevelProject.Slug(t).Length == 0 ? "Use at least one letter or digit."
            : $"Saved as projects/{System.IO.Path.GetFileName(LevelProject.FreeFolder(dir, t))}  (also the scene name in the level editor)";
    }

    void Create()
    {
        UpdateForm();
        if (_create.Disabled) return;
        try
        {
            var p = LevelProject.Create(_app.Settings.EffectiveProjectsDir, _title.Text, _description.Text, _world);
            _app.OpenEditor(p);
        }
        catch (Exception e) { Info(this, "Create level", $"Could not create the level:\n{e.Message}"); }
    }
}
