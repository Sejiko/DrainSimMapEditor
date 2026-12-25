using System.Collections.Generic;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Start menu: tutorial, create level, edit level, import a scene, paks, settings, quit; the most recent levels for a quick start.</summary>
public partial class StartScreen : Control
{
    readonly App _app;

    public StartScreen(App app)
    {
        _app = app;
        Fill(this);
        var recent = LevelProject.List(app.Settings.EffectiveProjectsDir);
        AddChild(Backdrop(recent.FirstOrDefault()?.BaseWorld ?? 2));

        var margin = Fill(Margins(96, 80, 96, 40));
        AddChild(margin);
        var col = VBox(10);
        col.SizeFlagsHorizontal = col.SizeFlagsVertical = SizeFlags.ExpandFill;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };   // large interface sizes
        scroll.AddChild(col);
        margin.AddChild(scroll);

        col.AddChild(Spacer(horizontal: false));
        col.AddChild(Lbl("DRAINSIM", "HeaderSmall"));
        var title = Lbl("Map Editor", "HeaderLarge");
        title.AddThemeFontSizeOverride("font_size", 56);
        col.AddChild(title);
        col.AddChild(Lbl("Build DrainSim levels faster, with more freedom.", "Muted"));
        col.AddChild(Gap(28));

        // round 3, 2: the tutorial has its own button; while there is no level yet it is the first and highlighted one
        bool first = recent.Count == 0;
        var tutorial = Btn("Tutorial", app.OpenTutorial, first ? "AccentButton" : null, 340);
        tutorial.TooltipText = "Build a small level step by step, in a new level \"My first level\". The first steps take about 10 minutes; chapters with every hidden helper follow.";
        if (first) col.AddChild(tutorial);
        col.AddChild(Btn("Create level", app.ShowCreate, first ? null : "AccentButton", 340));
        col.AddChild(Btn("Edit level", app.ShowBrowser, null, 340));
        col.AddChild(Btn("Import scene", () => { var d = new ImportPanel(app); AddChild(d); d.PopupCentered(); }, null, 340));
        col.AddChild(Btn("Paks", () => AddChild(new PaksPanel(app.Settings.GameValid ? app.Settings.Game.WorkshopDir : null, null, app.Settings.PakDirs())), null, 340));
        if (!first) col.AddChild(tutorial);
        col.AddChild(Btn("Settings", () => app.ShowSetup(), null, 340));
        col.AddChild(Btn("Quit", app.QuitApp, null, 340));

        if (!app.Settings.GameValid)
        {
            col.AddChild(Gap(12));
            var warn = Lbl("DrainSim folder not set. Open Settings to choose it.", wrap: true);
            warn.AddThemeColorOverride("font_color", UiTheme.Warning);
            col.AddChild(warn);
        }
        col.AddChild(Spacer(horizontal: false));

        var footer = HBox(18);
        footer.AddChild(Lbl($"v{app.Version}", "Muted"));
        footer.AddChild(Lbl("Fan project, not affiliated with Codepeas.", "Muted"));
        var link = new LinkButton { Text = "GitHub", Uri = "https://github.com/Sejiko/DrainSimMapEditor", Underline = LinkButton.UnderlineMode.OnHover };
        link.AddThemeColorOverride("font_color", UiTheme.Accent);
        link.AddThemeColorOverride("font_hover_color", UiTheme.Hover);
        link.AddThemeFontSizeOverride("font_size", 16);
        footer.AddChild(link);
        col.AddChild(footer);

        if (recent.Count > 0) AddRecent(recent);
        if (OS.GetCmdlineUserArgs().Contains("--import-panel"))   // pictures of the import list
            Callable.From(() => { var d = new ImportPanel(app); AddChild(d); d.PopupCentered(); }).CallDeferred();
    }

    /// <summary>Right side: the most recent levels with their pictures, one click to continue.</summary>
    void AddRecent(List<LevelProject> recent)
    {
        var side = Margins(0, 80, 96, 40);
        side.AnchorLeft = 1; side.AnchorRight = 1; side.AnchorBottom = 1;
        side.GrowHorizontal = GrowDirection.Begin;
        side.OffsetLeft = -620;
        AddChild(side);
        void Fit() => side.Visible = Size.X >= 1175;   // else it would cover the buttons; the levels are under "Edit level" too
        Resized += Fit; Ready += Fit;
        var col = VBox(12);
        side.AddChild(col);
        col.AddChild(Spacer(horizontal: false));
        var head = HBox();
        head.AddChild(Lbl("CONTINUE", "HeaderSmall"));
        head.AddChild(Spacer());
        if (recent.Count > 3) head.AddChild(Btn($"All {recent.Count} levels  ›", _app.ShowBrowser, "FlatButton"));
        col.AddChild(head);
        foreach (var p in recent.Take(3)) col.AddChild(RecentRow(p, big: p == recent[0]));
        col.AddChild(Spacer(horizontal: false));
    }

    Control RecentRow(LevelProject p, bool big)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand };
        var row = HBox(14);
        card.AddChild(row);
        var tex = LoadImage(p.CardImagePath) ?? LoadImage(BaseWorlds.PreviewPath(p.BaseWorld));
        row.AddChild(Picture(tex, big ? new Vector2(288, 162) : new Vector2(176, 99)));
        var text = VBox(4);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var title = Lbl(p.Title, big ? "HeaderMedium" : null);
        if (!big) title.AddThemeFontSizeOverride("font_size", 20);
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.TooltipText = p.Title; title.MouseFilter = MouseFilterEnum.Pass;
        if (big) { title.AutowrapMode = TextServer.AutowrapMode.WordSmart; title.MaxLinesVisible = 2; }   // a longer name takes two lines (UX round 6)
        title.CustomMinimumSize = new Vector2(big ? 200 : 120, 0);
        text.AddChild(title);
        text.AddChild(Lbl(BaseWorlds.Get(p.BaseWorld).Name, "Muted"));
        text.AddChild(Lbl($"edited {LevelProject.Ago(p.Modified)}", "Muted"));
        row.AddChild(text);
        card.MouseEntered += () => card.ThemeTypeVariation = "CardHover";
        card.MouseExited += () => card.ThemeTypeVariation = "Card";
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
                _app.OpenEditor(LevelProject.Load(p.Folder));
        };
        return card;
    }
}
