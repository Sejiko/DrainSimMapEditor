using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The tour: one card per part of the editor (flying, the Q toolbelt, the Tab prefab menu, E object settings,
/// selecting, dirt and water, the Esc menu, what a level needs). Shown the first time the editor opens; the Esc menu's
/// "Show the tour" opens it again. `--tour N` opens card N (pictures).</summary>
public partial class EditorScreen
{
    sealed record TourCard(string Title, string Lead, (string Key, string What)[] Rows);

    static readonly TourCard[] TourCards =
    {
        new("Look and fly",
            "Welcome! You build the level from the air. The mouse looks around.",
            new[]
            {
                ("W A S D", "fly forwards, left, back, right (hold a key and you speed up)"),
                ("Space / Shift", "fly up / down"),
                ("F", "walk on the ground like the player (Space jumps), F again flies"),
                ("Crosshair", "the dot in the middle is where every tool works"),
            }),
        new("Q: the toolbelt",
            "Hold Q: a ring of tools opens. Point at a tool and let go of Q (or click it). Right click closes it.",
            new[]
            {
                ("Select", "click objects to pick them; hold left and sweep a box for many"),
                ("Move / Rotate / Scale", "arrows, rings and handles on the selected object; the wheel works too"),
                ("Paint", "the wheel picks a material, a click paints a building piece"),
                ("Dirt / Water", "add ground and standing water (see the dirt and water card)"),
                ("Duplicate / Delete", "hold left to copy and carry an object / click to remove what you aim at"),
                ("G", "Snap on / off: the game's 15 cm grid, 10° turns, edges snap together"),
            }),
        new("Tab: all prefabs",
            "Tab opens the prefab menu: everything you can place, by group. Tab or Esc closes it.",
            new[]
            {
                ("Groups (left)", "Build, Dirt, Water, Gameplay, Decoration, Farm, Helpers; Advanced shows more"),
                ("Type", "searches all prefabs at once"),
                ("Click a prefab", "takes it in hand; the menu closes"),
                ("Point + 1-9", "puts that prefab on the hotbar at the bottom; 1-9 take it in hand later"),
                ("Material", "the look of new building pieces (concrete, metal, rock, grass, ...)"),
                ("Models from paks", "add your own cooked .pak files and place their models"),
            }),
        new("Placing what you hold",
            "With a prefab in hand a see-through copy follows the crosshair.",
            new[]
            {
                ("Left click", "place it; hold and pull to place a whole row"),
                ("Wheel", "turn it (10° steps with Snap); Ctrl + wheel picks the next hotbar slot"),
                ("Right click", "stop placing"),
                ("Middle click", "on a placed object: take that prefab in hand"),
            }),
        new("E: object settings",
            "Aim at any object and press E: a window with everything about it.",
            new[]
            {
                ("Position, turn, size", "exact numbers in metres and degrees; drag a label to slide a value"),
                ("Material", "a building piece's look (the Paint tool changes it too)"),
                ("Water flows around it", "off: the piece lets water through (decoration)"),
                ("Settings", "the game's own values: a water source's flow, when a breach opens, a goal's name and hint"),
                ("Hide / Lock / Delete", "hidden pieces stay in the level but out of your way; locked ones can't move"),
                ("Alt+H", "shows every hidden object again"),
            }),
        new("Selecting and fixing",
            "Most changes work on the selection (outlined in orange).",
            new[]
            {
                ("Right click", "select what you aim at (in any tool); Ctrl + click: everything of that kind"),
                ("V", "several pieces at one spot: the next one (a floor under a goal, water over dirt)"),
                ("Del", "delete the selection"),
                ("Ctrl+Z / Ctrl+Y", "undo / redo, for objects, dirt and water"),
                ("X / Y / Z (hold)", "while moving: only along that axis"),
            }),
        new("Dirt and water",
            "Both are tools on the Q ring. Their wheel switches the mode; the key list top right shows the rest.",
            new[]
            {
                ("Dirt: Area / Block", "hold left and sweep a rectangle; fly up while sweeping to raise it"),
                ("Dirt: Brush / Blob", "paint dirt where you aim / drop one round heap; + / - size"),
                ("Water: Box", "hold left and drag a rectangle; walls and higher ground stop it"),
                ("Water: Pool", "one click fills the basin around that point up to the depth (+ / -)"),
                ("Pool gauge", "select a pool and drag its gauge to raise or lower the water"),
                ("Right click", "removes the dirt or water you aim at"),
            }),
        new("Esc: the menu",
            "Esc opens the menu with everything about the level as a whole.",
            new[]
            {
                ("Save", "saves now (the level also saves itself every few minutes)"),
                ("Test in game", "plays the level in DrainSim with the truck and all tools"),
                ("Quick export", "writes it to DrainSim's level editor without the finishing steps"),
                ("Finish level", "description, picture, checks, export and how to publish it"),
                ("Map settings", "title, description, weather, base world (landscape) and ground"),
                ("And more", "show all hidden, unlock all, clear all dirt, show this tour again"),
            }),
        new("What a level needs",
            "NEEDS, at the top of the top-left panel, shows what is still missing.",
            new[]
            {
                ("Water", "required: DrainSim only loads a level that has water"),
                ("Player start / truck", "where you start and where the van stands (else the middle of the map)"),
                ("Goal area", "the area the player drains to finish the level"),
                ("Click a chip", "flies there, or takes the missing piece in hand"),
                ("Key list (top right)", "always shows the keys of the tool you hold; F1 all keys, H hides it"),
            }),
    };

    void ShowTour(int card = 0)
    {
        var c = TourCards[card];
        bool last = card == TourCards.Length - 1;
        var d = new AcceptDialog
        {
            Title = $"Tour   {card + 1} / {TourCards.Length}",
            OkButtonText = last ? "Start editing" : "Next", MinSize = new Vector2I(760, 0),
        };
        var body = VBox(8);
        body.AddChild(Lbl(c.Title.ToUpperInvariant(), "HeaderSmall"));
        var lead = Lbl(c.Lead, wrap: true);
        lead.CustomMinimumSize = new Vector2(720, 0);   // a width for the wrapping (without one the window grew off screen)
        body.AddChild(lead);
        body.AddChild(Gap(2));
        foreach (var (key, what) in c.Rows)
        {
            var row = HBox(14);
            var k = Lbl(key);
            k.CustomMinimumSize = new Vector2(210, 0);
            k.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            k.AddThemeColorOverride("font_color", UiTheme.Hover);
            row.AddChild(k);
            var w = Lbl(what, "Muted", wrap: true);
            w.CustomMinimumSize = new Vector2(496, 0);
            row.AddChild(w);
            body.AddChild(row);
        }
        d.AddChild(body);
        if (card > 0) d.AddButton("Back", false, "back");   // (each one added before Next: Skip, Back, Next)
        d.AddButton("Skip the tour", false, "skip");
        void Seen() { Settings.TourSeen = true; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); }
        d.Confirmed += () => { d.QueueFree(); if (last) Seen(); else ShowTour(card + 1); };
        d.Canceled += () => { d.QueueFree(); Seen(); };
        d.CustomAction += a =>
        {
            d.QueueFree();
            if (a == "back") ShowTour(card - 1); else Seen();
        };
        _ui.AddChild(d);
        d.ResetSize();
        d.PopupCentered();
    }
}
