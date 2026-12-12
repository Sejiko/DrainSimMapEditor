using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The short tour: four cards the first time the editor opens (Esc menu: "Show the tour" again).</summary>
public partial class EditorScreen
{
    static readonly (string Title, string Text)[] TourCards =
    {
        ("Look and fly",
         "The mouse looks around. W A S D move, Space flies up, Shift flies down.\nKeep a key held and you speed up.\nF switches between flying and walking."),
        ("Tools: hold Q",
         "Hold Q, point at a tool and let go (or click).\nTab opens all prefabs; 1-9 take one from the hotbar.\nLeft click places, the wheel turns it."),
        ("Actions: hold E",
         "Hold E for Map settings, Clear dirt, Test in game and Finish level.\nCtrl+Z / Ctrl+Y undo and redo. Esc opens the menu (save, exit)."),
        ("What a level needs",
         "NEEDS, at the top of the top-left panel, shows what is still missing.\nWater is required: DrainSim only loads a level with water.\nF1 shows all keys."),
    };

    void ShowTour(int card = 0)
    {
        var (title, text) = TourCards[card];
        bool last = card == TourCards.Length - 1;
        var d = new ConfirmationDialog
        {
            Title = $"Quick tour   {card + 1} / {TourCards.Length}   ·   {title}", DialogText = text, DialogAutowrap = true,
            OkButtonText = last ? "Start editing" : "Next", CancelButtonText = "Skip the tour", MinSize = new Vector2I(560, 0),
        };
        void Seen() { Settings.TourSeen = true; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); }
        d.Confirmed += () => { d.QueueFree(); if (last) Seen(); else ShowTour(card + 1); };
        d.Canceled += () => { d.QueueFree(); Seen(); };
        _ui.AddChild(d);
        d.PopupCentered();
    }
}
