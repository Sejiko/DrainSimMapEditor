using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Start menu: create level, edit level, settings, quit; the most recent levels for a quick start.</summary>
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
        col.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        margin.AddChild(col);

        col.AddChild(Spacer(horizontal: false));
        col.AddChild(Lbl("DRAINSIM", "HeaderSmall"));
        var title = Lbl("Map Editor", "HeaderLarge");
        title.AddThemeFontSizeOverride("font_size", 56);
        col.AddChild(title);
        col.AddChild(Lbl("Build DrainSim levels faster, with more freedom.", "Muted"));
        col.AddChild(Gap(28));

        col.AddChild(Btn("Create level", app.ShowCreate, "AccentButton", 340));
        col.AddChild(Btn("Edit level", app.ShowBrowser, null, 340));
        col.AddChild(Btn("Settings", () => app.ShowSetup(), null, 340));
        col.AddChild(Btn("Quit", () => GetTree().Quit(), null, 340));

        if (recent.Count > 0)
        {
            col.AddChild(Gap(28));
            col.AddChild(Lbl("RECENT", "HeaderSmall"));
            foreach (var p in recent.Take(3))
            {
                var b = Btn($"{p.Title}   ·   {LevelProject.Ago(p.Modified)}", () => app.OpenEditor(LevelProject.Load(p.Folder)), "FlatButton", 340);
                b.Alignment = HorizontalAlignment.Left;
                col.AddChild(b);
            }
        }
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
        link.AddThemeFontSizeOverride("font_size", 14);
        footer.AddChild(link);
        col.AddChild(footer);
    }
}
