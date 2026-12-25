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
            "Publish checks your level and gets it ready for DrainSim.",
            "Write a short description: what should players do, any tips?",
            "Pick a preview picture: fly to a nice view and take a picture, or use an image file. It becomes the thumbnail.",
            "Look at the checks. Red items must be fixed first; yellow ones are only hints.",
        }),
        ("2  Export to DrainSim", new[]
        {
            "\"Export for publishing\" writes your level into DrainSim's own level editor, as a scene with the same name as your level.",
            "Your level stays in this editor too: keep working on it any time.",
            "Changed something later? Use Publish again. It replaces the scene in DrainSim.",
        }),
        ("3  Play it with the truck (test slot)", new[]
        {
            "DrainSim's own level editor has no truck, so there are no pumps or hoses to test with there.",
            $"The test slot is the Workshop map \"{GamePaths.TestSlotTitle}\". Subscribe to it once (Settings has the link) and start DrainSim once so it downloads.",
            "Esc > Play in DrainSim puts your level into your own copy of that map. Nothing is uploaded and nobody else sees it.",
            $"In DrainSim: Play > Continue, walk to the mission board and press E, click the workshop icon (top left of the map), open the Workshop tab, pick \"{GamePaths.TestSlotTitle}\" and press Start Mission.",
            "Changed something? Press Play in DrainSim again and start the mission again. If a Steam update brings the original level back, test again.",
        }),
        ("4  Publish from DrainSim's level editor", new[]
        {
            "Open DrainSim's level editor: in Steam press Play on DrainSim and choose \"Launch Level Editor\". (It is only reachable this way, not from the game's menus.)",
            $"Click File (top left) > Open Scene, type the scene name \"{SceneName}\" into Level Name and open it.",
            "Shift+P plays it inside the editor, Ctrl+P stops (still without the truck; the test slot is the real test).",
            "Open the Upload tab (at the end of the menu bar, after Play) to publish it to the Steam Workshop. Paste your description there.",
        }),
    };

    void ShowTutorialAsk()
    {
        ClearFinishBody();
        var b = _finishBody;
        b.AddChild(Lbl("PUBLISH", "HeaderSmall"));
        b.AddChild(Lbl("Do you want a short export tutorial?", "HeaderMedium"));
        b.AddChild(Lbl("Four quick pages: how finishing works, where your level goes, how to play it with the truck, and how to publish it from DrainSim's editor.", "Muted", wrap: true));
        var never = new CheckBox { Text = "Don't ask again (the tutorial stays in the Publish window)", FocusMode = Control.FocusModeEnum.None };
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
