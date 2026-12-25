using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// Round 2, B4 (replaces the tour): learn by doing. A card on the right gives one small job at a time; it ticks itself off
/// when the job is done, and the jobs together build a small example level (a walled basin with dirt and water, a
/// player start, a truck spawn and a goal). In between, four chapters of what nobody finds alone (placing, moving and changing, dirt and
/// water, keys and menus); Page Down goes on to the next chapter. Finishing the level comes last: the goal's box covers the walls. The first step
/// checks the mouse: looking up with the mouse going down offers inverted looking (PO, section 4).
/// Started from the first-start question or Esc › Tutorial, in a new flat level "My first level"; Enter skips a step,
/// Backspace goes back one, Esc › Tutorial lists them all.
/// `--onboarding` starts it in the opened level, `--onboarding-step N` at step N (tests, pictures).
/// </summary>
public partial class EditorScreen
{
    sealed record OnbStep(string Title, string Body, (string Key, string What)[] Keys, Func<bool> Done, Func<string> Progress = null, Action Enter = null, bool InfoOnly = false, string Chapter = "", Func<string> Example = null, double Linger = 1.2);   // Linger: s the done step stays, to see what it did

    OnbStep[] _onbSteps;
    int _onbStep = -1;
    double _onbDoneAt = -1;          // the step's job was done at this time: the card shows "Done" a moment, then moves on
    PanelContainer _onbCard;
    VBoxContainer _onbBox;
    bool OnboardingActive => _onbStep >= 0;

    // what the steps compare against (taken when a step starts)
    Vector3 _onbCamStart; float _onbPitchStart; bool _onbAskedInvert;
    Dictionary<string, int> _onbCounts = new();
    int _onbDirt, _onbWater, _onbObjects;
    Dictionary<PlacedObject, Vector3> _onbPos = new();
    // the hidden keys, ticked where they are handled
    bool _onbSawV, _onbSawMiddle, _onbSawUndo, _onbSawMenu, _onbSawE, _onbSawFree, _onbSawAxis, _onbSawAssign, _onbSawType;

    int CountOf(string id) => _objects.Objects.Count(o => o.PrefabId == id);
    /// <summary>Two walls one way and two across them: a row of four is no basin (UX round 6).</summary>
    bool WallsBothWays()
    {
        var yaws = _objects.Objects.Where(o => o.PrefabId == "wall").Select(o => o.Yaw).ToList();
        bool Near(float a, float b) => Mathf.Abs(Mathf.Wrap(a - b, -90, 90)) < 30;
        return yaws.Any(y => yaws.Count(x => Near(x, y)) >= 2 && yaws.Count(x => Near(x, y + 90)) >= 2);
    }
    int Added(string id) => CountOf(id) - _onbCounts.GetValueOrDefault(id);
    int DirtCount => _dirt.Areas.Count + _dirt.Spheres.Count;

    const string ChFirst = "First steps", ChPlace = "Hidden: placing", ChChange = "Hidden: moving and changing", ChGround = "Hidden: dirt and water",
                 ChKeys = "Hidden: keys and menus", ChFinish = "Finish your level";

    /// <summary>The hidden things noticed where they are handled (since the current step began).</summary>
    readonly HashSet<string> _onbSaw = new();
    static bool _onbSawNumber;   // a number changed by dragging its name (a static helper)
    void Saw(string what) { if (OnboardingActive) _onbSaw.Add(what); }

    static (string, string)[] K(params (string, string)[] keys) => keys;
    bool Has(string id) => CountOf(id) > 0;

    /// <summary>All steps in their order, each with its chapter.</summary>
    OnbStep[] BuildOnbSteps()
    {
        var all = new List<OnbStep>();
        void Chapter(string name, params OnbStep[] steps) => all.AddRange(steps.Select(s => s with { Chapter = name }));
        Chapter(ChFirst,
        new("Look up at the sky",
            "Welcome! You build a small level first, then try the hidden helpers. Move the mouse and look up.",
            K(),
            () => _camera.Pitch > _onbPitchStart + 0.45f && _camera.Pitch > 0.35f,
            Enter: () => { _onbPitchStart = _camera.Pitch; _onbAskedInvert = false; }),
        new("Fly",
            "Fly around, then come down close to the ground.",
            K(("W A S D", "fly"), ("Space / Shift", "up / down")),
            () => _camera.GlobalPosition.DistanceTo(_onbCamStart) > 12,
            () => $"{Mathf.Min(12, _camera.GlobalPosition.DistanceTo(_onbCamStart)):0} / 12 m",
            () => _onbCamStart = _camera.GlobalPosition),
        new("The red and the yellow line",
            "The two lines around your level:",
            K(("Red", "dirt and water end here"), ("Yellow dotted", "players can walk up to here"), ("Beyond them", "blocks stand there as scenery only")),
            () => false, InfoOnly: true),
        new("Build a basin: walls",
            "Close a square with four walls. Aim at the end of a wall and the next one snaps to it.",
            K(("1", "take a wall"), ("Left click", "place"), ("Wheel", "turn it for a corner"), ("Right click", "stop placing")),
            () => CountOf("wall") >= 4 && WallsBothWays(), () => CountOf("wall") < 4 ? $"{CountOf("wall")} / 4 walls" : "Your walls stand in a row: a square has two walls each way."),
        new("Select and deselect",
            "Tools work on what is selected. Put the wall away (right click), click a wall, then right click to deselect it.",
            K(("Click", "select: it gets a yellow outline"), ("Right click", "first puts the tool away, then deselects"), ("Ctrl + click", "add one more / take it out")),
            () => _onbSaw.Contains("select") && _tool == Tool.Select && _objects.Selected.Count == 0,
            () => _tool == Tool.Place ? "Right click: put the piece away." : _objects.Selected.Count > 0 ? "Selected. Now right click to deselect." : "Click a wall.", Example: WallToTry),
        new("E: everything about an object",
            "Aim at a wall and press E: place, size, material. Esc closes it.",
            K(),
            () => _onbSawE && !_propsDialog.Visible, Enter: () => _onbSawE = false, Example: WallToTry),
        new("Q: the tools",
            "Hold Q, point at Move, let go. Then click a wall and drag an arrow.",
            K(("Right click", "cancel / put the tool away")),
            () => _tool == Tool.Move && !GizmoDragging && _onbPos.Any(kv => _objects.Objects.Contains(kv.Key) && kv.Key.Position.DistanceTo(kv.Value) > 5),
            Enter: () => _onbPos = _objects.Objects.ToDictionary(o => o, o => o.Position), Example: WallToTry),
        new("Ctrl+Z: undo",
            "Undo your last change.",
            K(("Ctrl+Z", "undo"), ("Ctrl+Y", "redo")),
            () => _onbSawUndo, Enter: () => _onbSawUndo = false),
        new("Dirt",
            "Dirt is what players dig away. Put some on the open ground, next to your basin.",
            K(("6", "dirt"), ("Hold left", "sweep over the ground"), ("Wheel", "height")),
            () => DirtCount > _onbDirt, Enter: () => _onbDirt = DirtCount),
        new("Water",
            "Water is what players pump out. Fill the inside of your basin.",
            K(("7", "water"), ("Hold left", "drag a box"), ("Wheel", "depth"), ("R", "Pool: one click fills it")),
            () => _water.Bodies.Count > _onbWater, Enter: () => _onbWater = _water.Bodies.Count,
            Example: () => CountOf("wall") - _objects.Objects.Count(o => o.Example) >= 4 ? null : "basin"),
        new("Tab: every prefab",
            "Press Tab, pick anything and place it. Just type to search.",
            K(),
            () => _onbSawMenu && _objects.Objects.Count > _onbObjects,
            Enter: () => { _onbSawMenu = false; _onbObjects = _objects.Objects.Count; }));
        // ---- what nobody finds alone, by the thing you are doing
        Chapter(ChPlace,
        new("Alt: place it freely",
            "Snapping in the way? Take a wall (1) and hold Alt.",
            K(("Hold Alt", "no snapping"), ("G", "snapping on / off")),
            () => _onbSawFree, Enter: () => _onbSawFree = false),
        new("Pull a whole row",
            "Take a wall (1), hold left and pull along the ground.",
            K(("Right click", "give up the row")),
            () => _onbSaw.Contains("row")),
        new("Up on the side of a wall",
            "Take a block (5), aim half way up a wall and click. It stays up there.",
            K(),
            () => _objects.Objects.Count > _onbObjects && _objects.Objects.Skip(_onbObjects).Any(o => o.PrefabId == "block" && AboveGround(o) > 30),
            Enter: () => _onbObjects = _objects.Objects.Count),
        new("+ and -: change what you hold",
            "They tilt a ramp, set the size of the dirt brush and the depth of water. Try it with a ramp (3).",
            K(("+ / -", "steeper / flatter"), ("Wheel", "turn")),
            () => _onbSaw.Contains("tilt")),
        new("Middle click: the same again",
            "Middle click a wall: you hold a copy, same size and material.",
            K(),
            () => _onbSawMiddle, Enter: () => _onbSawMiddle = false),
        new("Your own hotbar",
            "Open Tab and drag a piece onto a slot at the bottom.",
            K(("Point + 1-9", "does the same"), ("Right click a slot", "empties it")),
            () => _onbSawAssign, Enter: () => _onbSawAssign = false),
        new("Paint",
            "Hold Q, choose Paint. Turn the wheel to another material than concrete and click a wall.",
            K(("Wheel", "other material"), ("Middle click", "copy a material")),
            () => _onbSaw.Contains("paint")));
        Chapter(ChChange,
        new("Carry a piece",
            "Hold Q, choose Move, then hold left on a piece: it follows your view.",
            K(("Wheel (carrying)", "further / closer"), ("Right click (carrying)", "put it back")),
            () => _onbSaw.Contains("carry") && !_moving),
        new("X, Y, Z + wheel: exact steps",
            "With Move, select a piece, hold Z and turn the wheel.",
            K(("Hold Z + wheel", "up / down"), ("Hold X or Y + wheel", "away from you / towards you, or sideways")),
            () => _onbSawAxis, Enter: () => _onbSawAxis = false),
        new("Ctrl: stretch one side",
            "Hold Q, choose Scale and click a wall. Hold Ctrl and drag a coloured handle: only that side moves.",
            K(("Coloured handle", "longer or shorter at both ends (blue: height)"), ("Ctrl + handle", "only at that end"), ("White arrow", "all sides at once (a wall stays as thick)")),
            () => _onbSaw.Contains("stretch")),
        new("Drag a number",
            "Press E on a piece and drag a field's name left or right.",
            K(("Shift while dragging", "fine steps")),
            () => _onbSawNumber, Enter: () => _onbSawNumber = false),
        new("Many at once",
            "Select two or more pieces. Tools then work on all of them.",
            K(("Right click", "until no tool is held"), ("Double click", "all connected walls"), ("Ctrl + click", "add / take out"), ("Hold left + sweep", "all in a box")),
            () => _tool != Tool.Place && _objects.Selected.Count >= 2, () => $"{_objects.Selected.Count} selected",
            () => _objects.SetSelection(Array.Empty<PlacedObject>())),
        new("Pull off a copy",
            "Hold Q, choose Duplicate, then hold left on a piece and pull.",
            K(),
            () => _tool == Tool.Duplicate && !_moving && _objects.Objects.Count > _onbObjects,
            Enter: () => _onbObjects = _objects.Objects.Count),
        new("Hide what is in the way",
            "Press E on a wall and choose Hide. Then bring it back.",
            K(("Alt+H", "show all hidden")),
            () => _onbSaw.Contains("unhide")),
        new("V: the next piece at one spot",
            "In this basin dirt lies under the water. Aim at it and press V: it switches between the two.",
            K(),
            () => _onbSawV, Enter: () => _onbSawV = false));
        Chapter(ChGround,
        new("The wheel sets the height, R the type",
            "Press 6, then R to go through the kinds of dirt.",
            K(("Fill", "up to the walls, one click"), ("Brush", "paint hills; + / - sets its size")),
            () => _onbSawType, Enter: () => _onbSawType = false),
        new("Water level and dirt height",
            "With Select, click the water. A scale appears beside it: drag its handle up or down.",
            K(("Right click", "back to Select"), ("E", "type the exact number")),
            () => _onbSaw.Contains("tab"), () => _water.Bodies.Count + DirtCount == 0 ? "Place some water (7) or dirt (6) first." : null),
        new("B: a level top for dirt",
            "Dirt is as bumpy as the ground below it. B fills it up to one level, like a floor. B again undoes that.",
            K(("Right click", "until no tool is held"), ("Click the dirt", "select it"), ("B", "level top / follow the ground")),
            () => _onbSaw.Contains("flush"),
            () => BaseWorlds.IsFlat(_project.BaseWorld) ? "First pick a hilly ground: Esc › Map settings › Base world › Grass hills. Your level gets its own ground back after this step."
                : SelectedDirtAreas().Count > 0 ? "Selected. Now press B and look at its top." : "This dirt copies the hill under it. Click it to select it first.",
            () => { if (BaseWorlds.IsFlat(_project.BaseWorld)) _groundBefore = _project.BaseWorld; }, Linger: 5),
        new("How strong a source pours",
            "Press E on this water source and pick a strength.",
            K(("8", "place a source"), ("9", "drain: takes water away")),
            () => _onbSaw.Contains("strength")),
        new("Water and windows",
            "This window is built from single walls. In the game no water gets out through it. Press E on the piece above the hole and switch \"Blocks water\" off.",
            K(("Why", "a piece also blocks all water below it"), ("Dashed blue edges", "water gets through"), ("Wall with window / door", "always open, nothing to switch")),
            () => _objects.Objects.Any(o => o.Example && !o.BlocksWater) && !_propsDialog.Visible, Linger: 4));
        Chapter(ChKeys,
        new("F1: all keys, any time",
            "Press F1 for this tool's keys, again for all keys, again to close.",
            K(),
            () => _onbSaw.Contains("allkeys") && !_keymapFull),
        new("More keys worth knowing",
            "Good to know:",
            K(("Ctrl+S", "save"), ("Del", "delete what you aim at"), ("F2", "positions and numbers"), ("F3", "grid dots"), ("F11", "full screen")),
            () => false, InfoOnly: true),
        new("What the Esc menu hides",
            "Worth a look:",
            K(("Earlier versions", "older saves"), ("Map settings", "title, weather, ground"), ("Settings", "mouse, keys, interface size")),
            () => false, InfoOnly: true),
        new("Outside your level",
            "On the start page:",
            K(("Import scene", "open a DrainSim scene"), ("Paks", "add your own models"), ("Edit level", "copy, rename, delete levels")),
            () => false, InfoOnly: true));
        Chapter(ChFinish,
        new("Walk your level",
            "Press F to walk like the player. F again flies.",
            K(),
            () => _camera.Walking),
        new("What a level needs",
            "Place these three (Tab › Start & goal). The goal goes over your water.",
            K(("Player start", "where players begin"), ("Truck spawn", "where the truck stands"), ("Goal area", "what must be drained")),
            () => MissingNeeds().Count == 0, () => $"{3 - MissingNeeds().Count} / 3 placed"),
        new("How far the water must go down",
            "Click your goal and drag the handle on its scale: the water must drop to that line.",
            K(),
            () => _onbSaw.Contains("goaltab"), () => Has("goal_area") ? null : "Place a goal area (Tab › Start & goal) first."),
        new("Play it",
            "Your first level is done. Have fun building!",
            K(("F5", "play it in DrainSim"), ("Esc › Publish", "share it"), ("Esc › Tutorial", "all steps again")),
            () => false));
        // the ready-made examples: one for the pieces chapters, one with dirt and water, one each for a source and a window
        string group = null;
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            if (s.Chapter is ChPlace or ChChange) group = s.Title.StartsWith("V:") ? "pool" : "pieces";
            else if (s.Chapter != ChGround) group = null;
            else group = s.Title.StartsWith("B:") ? "hills" : s.Title.StartsWith("How strong") ? "source" : s.Title.StartsWith("Water and windows") ? "window" : "pool";
            if (s.Example == null && group != null) { var g = group; all[i] = s with { Example = () => g }; }
        }
        return all.ToArray();
    }

    /// <summary>The first steps work on the player's own walls; one who skipped them gets some.</summary>
    string WallToTry() => _objects.Objects.Any(o => o.PrefabId == "wall" && !o.Example) ? null : "pieces";

    void StartOnboarding(int step = 0)
    {
        _onbSteps ??= BuildOnbSteps();
        if (_onbCard == null)
        {
            _onbCard = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(430, 0) };
            _onbBox = VBox(6);
            _onbCard.AddChild(_onbBox);
            var column = (Control)_keymap.GetParent();   // the right-hand column: under the key chip
            column.AddChild(_onbCard);
            column.MoveChild(_onbCard, _keymap.GetIndex() + 1);
        }
        TutorialBar();
        _keymap.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;   // the card is wider: the key chip keeps its own size
        Settings.TourSeen = true;   // the first-start question is not asked again
        if (Settings.ProjectsDirRunOverride == null) Settings.Save();
        GoToStep(Math.Clamp(step, 0, _onbSteps.Length - 1));
    }

    (string[] Ids, string[] Mats)? _ownBar;   // the player's hotbar while the tutorial shows the standard one

    /// <summary>The steps say "press 1 for a wall": while the tutorial runs the hotbar is the standard one, whatever the player
    /// keeps in theirs (playtest 1). It comes back at the end; one who has none of their own keeps what they make here.</summary>
    void TutorialBar()
    {
        if (_hotbar.Ids.SequenceEqual(DefaultHotbar) && _hotbar.Mats.All(string.IsNullOrEmpty)) return;
        _ownBar ??= (_hotbar.Ids.ToArray(), _hotbar.Mats.ToArray());
        DefaultHotbar.CopyTo(_hotbar.Ids, 0); Array.Fill(_hotbar.Mats, "");
        _hotbar.Refresh();
    }

    void StopOnboarding()
    {
        if (_ownBar is (var ids, var mats)) { ids.CopyTo(_hotbar.Ids, 0); mats.CopyTo(_hotbar.Mats, 0); _ownBar = null; _hotbar.Refresh(); }
        _onbStep = -1;
        DropExample(); GroundBack();
        if (_onbCard != null) _onbCard.Visible = false;
        _keymap.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        RefitRightColumn();
    }

    bool _onbAgain;   // a step shown again whose job is already done: it waits for Enter instead of ticking off at once

    void GoToStep(int i, bool again = false)
    {
        bool over = i >= _onbSteps.Length; Settings.TourStep = over ? 0 : i;
        if (Settings.ProjectsDirRunOverride == null) Settings.Save();
        if (over) { StopOnboarding(); ShowStatus("Tutorial done. Esc › Tutorial starts any step again."); return; }
        if (i != _onbStep) TutorialBar();   // a slot changed on the hotbar's own card: the later cards name the standard ones
        _onbStep = i; _onbDoneAt = -1;
        GroundBack();
        ShowExample(_onbSteps[i].Example?.Invoke());
        _onbCounts = new[] { "wall", "player_start", "truck_spawn", "goal_area" }.ToDictionary(id => id, CountOf);
        _onbCamStart = _camera.GlobalPosition;
        _onbSaw.Clear();
        _onbSteps[i].Enter?.Invoke();
        _onbAgain = again && _onbSteps[i].Done();
        _onbCard.Visible = true;
        DrawOnbCard(false);
    }

    void DrawOnbCard(bool done)
    {
        var s = _onbSteps[_onbStep];
        foreach (var c in _onbBox.GetChildren()) { _onbBox.RemoveChild(c); c.QueueFree(); }
        var head = Lbl($"TUTORIAL   {_onbStep + 1} / {_onbSteps.Length}   ·   {s.Chapter.ToUpper()}", "HeaderSmall");
        head.AddThemeFontSizeOverride("font_size", 13);
        _onbBox.AddChild(head);
        var t = Lbl((done ? "✓  " : "") + Keys.Say(s.Title, true), "HeaderMedium");
        t.AddThemeFontSizeOverride("font_size", 22);
        if (done) t.AddThemeColorOverride("font_color", UiTheme.Ok);
        _onbBox.AddChild(t);
        var body = Lbl(Keys.Say(s.Body, true), null, wrap: true);
        body.CustomMinimumSize = new Vector2(400, 0);
        _onbBox.AddChild(body);
        foreach (var (key, what) in s.Keys)
        {
            var row = HBox(10);
            var k = Lbl(Keys.Say(key, true), wrap: true); k.CustomMinimumSize = new Vector2(150, 0); k.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            k.AddThemeFontSizeOverride("font_size", 15); k.AddThemeColorOverride("font_color", UiTheme.Hover);
            row.AddChild(k);
            var w = Lbl(Keys.Say(what), "Muted", wrap: true); w.CustomMinimumSize = new Vector2(240, 0); w.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(w);
            _onbBox.AddChild(row);
        }
        if (s.Progress?.Invoke() is string p && !done)
        {
            var pl = Lbl(Keys.Say(p, true), wrap: true); pl.AddThemeColorOverride("font_color", UiTheme.Accent);
            _onbBox.AddChild(pl);
        }
        if (_example != null && !done)
        {
            var note = Lbl("The example in front of you goes away by itself.", "Muted", wrap: true); note.AddThemeFontSizeOverride("font_size", 14);
            _onbBox.AddChild(note);
        }
        bool infoOnly = s.InfoOnly || _onbStep == _onbSteps.Length - 1;
        var foot = Lbl(_onbStep == _onbSteps.Length - 1 ? "Enter: end the tutorial" : (infoOnly || _onbAgain ? "Enter: next" : "Enter: skip") + (_onbStep > 0 ? "  ·  Backspace: back" : "") + "  ·  Page Down: next chapter", "Muted", wrap: true);
        foot.AddThemeFontSizeOverride("font_size", 14); _onbBox.AddChild(foot);
        RefitRightColumn();
    }

    /// <summary>The right column sizes itself on its children's changes; the card's text changes it too.</summary>
    void RefitRightColumn() => Callable.From(() => { if (IsInstanceValid(_keymap)) _keymap.EmitSignal(Control.SignalName.MinimumSizeChanged); }).CallDeferred();

    /// <summary>Every frame: the step's job done? Then "Done" a moment, then the next step. Also the mouse check.</summary>
    void UpdateOnboarding()
    {
        if (!OnboardingActive) return;
        _onbCard.Visible = !_keymapFull || !_keymap.Visible;   // both together covered the hotbar and left the screen
        if (_menu.Visible) _onbSawMenu = true;
        if (_propsDialog.Visible) _onbSawE = true;
        if (_tool == Tool.Select && _objects.Selected.Count > 0) Saw("select");
        if (_tool == Tool.Place && _ghost != null && _zoopStart == null && FreeHeld()) _onbSawFree = true;
        var s = _onbSteps[_onbStep];
        double now = Time.GetTicksMsec() / 1000.0;
        if (_onbDoneAt >= 0) { if (now - _onbDoneAt > _onbSteps[_onbStep].Linger) GoToStep(_onbStep + 1); return; }
        if (_onbStep == 0) CheckInvertedLook();
        if (_example == null && !MapSettingsOpen && !_escMenu.Visible && s.Example?.Invoke() == "hills") ShowExample("hills");   // the player picked a hilly ground
        if (_onbAgain && !s.Done()) { _onbAgain = false; DrawOnbCard(false); }
        if (!_onbAgain && s.Done())
        {
            _onbDoneAt = now;
            if (_example == "window") _objects.SetSelection(Array.Empty<PlacedObject>());   // the selection's frame hid the blue edges
            DrawOnbCard(true);
            return;
        }
        if (s.Progress != null && Engine.GetProcessFrames() % 15 == 0) DrawOnbCard(false);
    }

    /// <summary>Asked to look up, the view went down a good way: the player probably flies with an inverted mouse. Ask
    /// once; Yes flips the setting (saved; Settings › Mouse and flying has it too).</summary>
    void CheckInvertedLook()
    {
        if (_onbAskedInvert || _camera.Pitch > _onbPitchStart - 0.5f || _camera.Pitch > -0.3f) return;
        _onbAskedInvert = true;
        Confirm(_ui, "Inverted mouse?",
            "You were asked to look up, and the view went down. Do you fly with an inverted mouse (mouse down looks up)?\n\nYou can change it later under Settings › Mouse and flying.",
            "Yes, invert it", () =>
            {
                Settings.InvertY = !Settings.InvertY;
                _camera.InvertY = Settings.InvertY;
                if (Settings.ProjectsDirRunOverride == null) Settings.Save();
                _onbPitchStart = _camera.Pitch;
                ShowStatus(Settings.InvertY ? "Mouse inverted: mouse down looks up." : "Mouse normal: mouse up looks up.");
            });
    }

    /// <summary>Enter while the tutorial runs: on to the next step (skips the current job); Backspace: the step before (round 3, 3).</summary>
    bool OnboardingKey(InputEventKey k)
    {
        if (OnboardingActive && k.Keycode == Key.Backspace) { GoToStep(Math.Max(0, _onbStep - 1), again: true); return true; }
        if (OnboardingActive && k.Keycode is Key.Pagedown or Key.Pageup) { GoToChapter(k.Keycode == Key.Pagedown ? 1 : -1); return true; }
        if (!OnboardingActive || k.Keycode is not (Key.Enter or Key.KpEnter)) return false;
        GoToStep(_onbStep + 1);
        return true;
    }

    /// <summary>Page Down: the next chapter's first step; Page Up: this chapter's first step, from there the chapter before.</summary>
    void GoToChapter(int dir)
    {
        var starts = Enumerable.Range(0, _onbSteps.Length).Where(i => i == 0 || _onbSteps[i].Chapter != _onbSteps[i - 1].Chapter).ToList();
        int to = dir > 0 ? starts.FirstOrDefault(i => i > _onbStep, -1) : starts.LastOrDefault(i => i < _onbStep, 0);
        if (to < 0) { ShowStatus("This is the last chapter."); return; }
        GoToStep(to, again: true);
    }

    /// <summary>The level the tutorial made: a step can go on in it.</summary>
    bool InTutorialLevel => _project.Title.StartsWith("My first level");

    /// <summary>All steps of the tutorial: double click or the button jumps to one. Not running (UX round 5, F): it starts there, in
    /// this level when the tutorial made it, else in a new one.</summary>
    void ShowOnbSteps()
    {
        _onbSteps ??= BuildOnbSteps();
        bool runs = OnboardingActive, here = runs || InTutorialLevel;
        var d = new ConfirmationDialog { Title = "Tutorial", OkButtonText = runs ? "Go to this step" : "Start at this step", CancelButtonText = "Close", Theme = UiTheme.Shared, MinSize = new Vector2I(520, 0) };
        var box = VBox(8);
        var list = new ItemList { CustomMinimumSize = new Vector2(480, 380) };
        var rows = new List<int>();   // which step a line stands for (-1: a chapter's name)
        for (int i = 0; i < _onbSteps.Length; i++)
        {
            if (i == 0 || _onbSteps[i].Chapter != _onbSteps[i - 1].Chapter)
            {
                int h = list.AddItem(_onbSteps[i].Chapter.ToUpper(), selectable: false); rows.Add(-1);
                list.SetItemCustomFgColor(h, UiTheme.Hover); list.SetItemTooltipEnabled(h, false);
            }
            list.AddItem($"   {i + 1}   {Keys.Say(_onbSteps[i].Title, true)}"); rows.Add(i);
        }
        list.Select(rows.IndexOf(runs ? _onbStep : Math.Clamp(Settings.TourStep, 0, _onbSteps.Length - 1)));
        box.AddChild(list);
        if (!runs)
        {
            var where = Lbl(here ? "It goes on in this level." : "It opens a new level, \"My first level\"." + (_project.IsTemporary ? "" : " This level is saved first.") + " A step that needs something (a basin, some dirt) says so.", "Muted", wrap: true);
            where.CustomMinimumSize = new Vector2(480, 0); box.AddChild(where);
        }
        d.AddChild(box);
        void Go(long line)
        {
            if (line < 0 || line >= rows.Count || rows[(int)line] < 0) return;
            int step = rows[(int)line]; d.QueueFree();
            if (runs) GoToStep(step, again: true);
            else if (here) { if (_escMenu.Visible) ToggleEscMenu(false); StartOnboarding(step); }
            else _ = OpenTutorialLevel(step);
        }
        list.ItemActivated += Go;
        d.Confirmed += () => Go(list.GetSelectedItems().FirstOrDefault(-1));
        d.Canceled += () => d.QueueFree();
        if (runs) d.AddButton("Stop the tutorial", false, "stop");
        d.CustomAction += a => { if (a == "stop") { d.QueueFree(); StopOnboarding(); ShowStatus("Tutorial stopped. Esc › Tutorial goes on where you were."); } };
        _ui.AddChild(d);
        d.PopupCentered();
        list.GrabFocus();   // the arrow keys choose a step
        list.EnsureCurrentIsVisible();
    }

    /// <summary>Esc › Tutorial: always the list of steps.</summary>
    void TutorialFromMenu() => ShowOnbSteps();

    async Task OpenTutorialLevel(int step)
    {
        if (!_project.IsTemporary && _dirty) await SaveProject();
        _app.CloseEditor();   // this editor goes; the new one opens in the tutorial level
        _app.OpenTutorial(step);
    }
}
