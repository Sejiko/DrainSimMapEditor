using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The pages that lead from the export to a map in the Workshop.</summary>
public partial class EditorScreen
{
    // DrainSim facts behind pages 3 and 4 (docs/handoff.md, "Editor bridge"): the level editor is the Steam launch option
    // "Launch Level Editor"; its menu bar is File, Edit, Create, View, Tools, Play and an "Upload" tab; File > Open Scene
    // takes the name in "Level Name"; Shift+P plays, Ctrl+P stops. Workshop maps: mission board (E) > workshop icon >
    // Workshop tab > the map > Start Mission.
    (string Title, string[] Lines)[] TutorialPages => new[]
    {
        ("1  Get it ready here", new[]
        {
            "Write a description and pick a preview picture.",
            "Fix what is red in the checks. Yellow is only a hint.",
        }),
        ("2  Export to DrainSim", new[]
        {
            "\"Export for publishing\" copies your level into DrainSim's level editor.",
            "Changed something later? Publish again to replace that copy.",
        }),
        ("3  Test it in the game", new[]
        {
            $"Once: subscribe to the Workshop map \"{GamePaths.TestSlotTitle}\" (link in Settings) and start DrainSim, so it downloads.",
            "Esc > Play in DrainSim puts your level into your own copy of that map. Nobody else sees it.",
            $"In DrainSim: mission board (E) > workshop icon > Workshop tab > \"{GamePaths.TestSlotTitle}\" > Start Mission.",
            "No player start or truck placed? They stand in the middle of the map.",
            "Changed your level? Play in DrainSim again, then restart the mission.",
        }),
        ("4  Publish from DrainSim's level editor", new[]
        {
            "In Steam press Play on DrainSim and choose \"Launch Level Editor\".",
            $"File > Open Scene, type \"{SceneName}\" into Level Name and open it.",
            "Open the Upload tab and publish.",
            "DrainSim cuts long descriptions short: paste the full text on your map's Steam page (\"Copy description\" after the export).",
        }),
    };

    void ShowTutorialAsk()
    {
        ClearFinishBody();
        var b = _finishBody;
        b.AddChild(Lbl("PUBLISH", "HeaderSmall"));
        b.AddChild(Lbl("First time publishing?", "HeaderMedium"));
        b.AddChild(Lbl("Four short pages show how your level gets into the Workshop.", "Muted", wrap: true));
        var never = new CheckBox { Text = "Don't ask again", FocusMode = Control.FocusModeEnum.None };
        b.AddChild(Gap(2));
        b.AddChild(never);
        void Remember() { if (never.ButtonPressed) { Settings.ShowExportTutorial = false; Settings.Save(); } }
        b.AddChild(Gap(4));
        var buttons = HBox(12);
        buttons.AddChild(Btn("Back to editor", CloseFinish, null, 170));
        buttons.AddChild(Spacer());
        buttons.AddChild(Btn("No, skip it", () => { Remember(); ShowFinishForm(); }, null, 160));
        buttons.AddChild(Btn("Yes, show me", () => { Remember(); ShowTutorialPage(0); }, "AccentButton", 180));
        b.AddChild(buttons);
    }

    void ShowTutorialPage(int i)
    {
        ClearFinishBody();
        var b = _finishBody;
        var (title, lines) = TutorialPages[i];
        b.AddChild(Lbl($"EXPORT TUTORIAL  ·  {i + 1} / {TutorialPages.Length}", "HeaderSmall"));
        b.AddChild(Lbl(title[3..], "HeaderMedium"));
        b.AddChild(Gap(2));
        foreach (var l in lines)
        {
            var row = HBox(10);
            var dot = Lbl("•");
            dot.AddThemeColorOverride("font_color", UiTheme.Accent);
            dot.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            row.AddChild(dot);
            var t = Lbl(l, wrap: true);
            t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(t);
            b.AddChild(row);
        }
        b.AddChild(Gap(4));
        var buttons = HBox(12);
        buttons.AddChild(Btn("Skip tutorial", ShowFinishForm, "FlatButton"));
        buttons.AddChild(Spacer());
        if (i > 0) buttons.AddChild(Btn("Back", () => ShowTutorialPage(i - 1), null, 120));
        bool last = i == TutorialPages.Length - 1;
        buttons.AddChild(Btn(last ? "Got it, publish my level" : "Next", () => { if (last) ShowFinishForm(); else ShowTutorialPage(i + 1); }, "AccentButton", last ? 240 : 120));
        b.AddChild(buttons);
    }
}
