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
/// player start, a truck spawn and a goal). Then the helpers nobody finds alone (Alt, V, middle click, many at once, one axis, the hotbar, tool modes). The first step
/// checks the mouse: looking up with the mouse going down offers inverted looking (PO, section 4).
/// Started from the first-start question or Esc › Tutorial, in a new flat level "My first level"; Enter skips a step,
/// Backspace goes back one, Esc › Tutorial lists them all.
/// `--onboarding` starts it in the opened level, `--onboarding-step N` at step N (tests, pictures).
/// </summary>
public partial class EditorScreen
{
    sealed record OnbStep(string Title, string Body, (string Key, string What)[] Keys, Func<bool> Done, Func<string> Progress = null, Action Enter = null, bool InfoOnly = false);
    const string OnbHidden = "Hidden helpers";   // the steps from here on: what you do not find by yourself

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
    int Added(string id) => CountOf(id) - _onbCounts.GetValueOrDefault(id);
    int DirtCount => _dirt.Areas.Count + _dirt.Spheres.Count;

    OnbStep[] BuildOnbSteps() => new OnbStep[]
    {
        new("Look up at the sky",
            "Welcome! You build your level from the air. Move the mouse to look around: look up at the sky.",
            new[] { ("Mouse", "look around") },
            () => _camera.Pitch > _onbPitchStart + 0.45f && _camera.Pitch > 0.35f,
            Enter: () => { _onbPitchStart = _camera.Pitch; _onbAskedInvert = false; }),
        new("Fly",
            "Fly a little: W A S D move you, Space goes up, Shift goes down. Hold a key and you speed up. Then come down close to the ground: that is where you build.",
            new[] { ("W A S D", "fly"), ("Space / Shift", "up / down") },
            () => _camera.GlobalPosition.DistanceTo(_onbCamStart) > 12,
            () => $"{Mathf.Min(12, _camera.GlobalPosition.DistanceTo(_onbCamStart)):0} / 12 m",
            () => _onbCamStart = _camera.GlobalPosition),
        new("Build a basin: walls",
            "Press 1 to take a wall in hand and click to place it. Point near its end, or just past it: the next wall jumps flush against it (yellow line). Four walls round a square make a basin.",
            new[] { ("1", "wall"), ("Left click", "place"), ("Wheel", "turn it"), ("Hold left + pull", "a whole row"), ("Right click", "one step back: stop placing") },
            () => Added("wall") >= 4, () => $"{Math.Min(4, Added("wall"))} / 4 walls"),
        new("Alt: place it freely",
            "Snapping in the way? Take a wall (1) and hold Alt: it stands exactly where you point. Let go and it snaps again. G switches snapping off for longer.",
            new[] { ("1, hold Alt", "no snapping while held"), ("G", "snapping on / off") },
            () => _onbSawFree, Enter: () => _onbSawFree = false),
        new("E: everything about an object",
            "Aim at one of your walls and press E. The window shows its exact place, turn, size and material. Close it again with Esc.",
            new[] { ("E", "settings of the aimed object") },
            () => _onbSawE && !_propsDialog.Visible, Enter: () => _onbSawE = false),
        new("Q: the tools",
            "Hold Q: a ring of tools opens. Point at Move and let go. Then click a wall and drag one of its arrows.",
            new[] { ("Hold Q", "tools"), ("Left on an arrow", "move along it"), ("Hold left on it", "it stands where you aim"), ("Right click", "cancel, then put the tool away") },
            () => _tool == Tool.Move && !GizmoDragging && _onbPos.Any(kv => _objects.Objects.Contains(kv.Key) && kv.Key.Position.DistanceTo(kv.Value) > 5),
            Enter: () => _onbPos = _objects.Objects.ToDictionary(o => o, o => o.Position)),
        new("Ctrl+Z: undo",
            "Moved it too far? Ctrl+Z takes the last change back, Ctrl+Y does it again. Press Ctrl+Z now.",
            new[] { ("Ctrl+Z", "undo"), ("Ctrl+Y", "redo") },
            () => _onbSawUndo, Enter: () => _onbSawUndo = false),
        new("Dirt",
            "Press 6 (Dirt area). Hold left and sweep over the ground inside your basin: dirt the player digs away. The wheel makes it higher or lower (0.5 m steps), before and while you sweep.",
            new[] { ("6", "dirt area"), ("Hold left", "sweep"), ("Wheel", "height"), ("R", "area / fill / brush / block / blob"), ("Del", "remove what you aim at") },
            () => DirtCount > _onbDirt, Enter: () => _onbDirt = DirtCount),
        new("Water",
            "Press 7 (Water). Hold left and drag a rectangle inside the walls: standing water the player has to pump out. The wheel sets how deep. R switches to Pool: one click fills a basin up to its walls.",
            new[] { ("7", "water"), ("Hold left", "drag a box"), ("Wheel", "depth"), ("R", "box / pool"), ("E on water", "its exact depth") },
            () => _water.Bodies.Count > _onbWater, Enter: () => _onbWater = _water.Bodies.Count),
        new("Tab: every prefab",
            "Press Tab: everything you can place, by group, and a search field. The building pieces and their materials are under Build, the tools the player finds in the level under Hand tools. Pick anything and place it.",
            new[] { ("Tab", "all prefabs"), ("Type", "search every group") },
            () => _onbSawMenu && _objects.Objects.Count > _onbObjects,
            Enter: () => { _onbSawMenu = false; _onbObjects = _objects.Objects.Count; }),
        new("V: the next piece at one spot",
            "Now the helpers nobody finds alone. Dirt under water, a block in a wall: aim at such a spot and press V. Each press picks the next piece there. Try it on your water.",
            new[] { ("V", "the next piece at the aimed spot") },
            () => _onbSawV, Enter: () => _onbSawV = false),
        new("Middle click: the same again",
            "Middle click a placed object: you hold the same one, with its turn, size and material. No need to look for it in Tab. Try it on a wall.",
            new[] { ("Middle click", "take that prefab"), ("Paint tool", "takes its material"), ("Water tool", "takes its depth") },
            () => _onbSawMiddle, Enter: () => _onbSawMiddle = false),
        new("Many at once",
            "Right click to put the wall away. Then double click a wall: all walls like it are selected. Ctrl + click adds one more or takes it out. Or hold left and sweep a box over things. Move, Rotate, Paint, Duplicate and Delete then act on all of them.",
            new[] { ("Double click", "all of the same kind"), ("Ctrl + click", "add / take out"), ("Hold left + sweep", "all in a box (Ctrl: adds)"), ("Wheel (sweeping)", "box height"), ("Del", "delete the selection") },
            () => _tool != Tool.Place && _objects.Selected.Count >= 2, () => $"{_objects.Selected.Count} selected",
            () => _objects.SetSelection(Array.Empty<PlacedObject>())),
        new("X, Y, Z + wheel: exact steps",
            "With Move (Q), hold Z and turn the wheel: the selection goes up or down in exact steps. X and Y move it sideways. In Rotate and Scale the same keys pick the axis.",
            new[] { ("Hold Z + wheel", "up / down"), ("Hold X or Y + wheel", "sideways"), ("Hold X / Y / Z (dragging)", "only that way") },
            () => _onbSawAxis, Enter: () => _onbSawAxis = false),
        new("Your own hotbar",
            "Open Tab and drag something you use a lot onto one of the nine slots at the bottom, or point at it and press a number from 1 to 9.",
            new[] { ("Tab, drag", "onto a slot (right click empties it)"), ("Tab, point + 1-9", "put it on that slot"), ("Ctrl + wheel", "scroll through the bar") },
            () => _onbSawAssign, Enter: () => _onbSawAssign = false),
        new("The wheel sets the size, R the type",
            "Press 6 for dirt and press R: Area, Fill, Brush, Block, Blob. Fill puts dirt up to the walls around a point with one click. The brush paints heaps like in a drawing program; the wheel makes it bigger. The Water tool switches between Box and Pool with R too.",
            new[] { ("6, then R", "area / fill / brush / block / blob"), ("Wheel", "height, depth or brush size"), ("B", "brush height") },
            () => _onbSawType, Enter: () => _onbSawType = false),
        new("More keys worth knowing",
            "You will not need them every minute, but they save time. F1 shows the keys of the tool you hold, a second F1 shows all.",
            new[]
            {
                ("B", "selected dirt area: level top / follow the ground"), ("Ctrl + drag a handle", "Scale: one side only"),
                ("E › Hide, Lock", "out of the way while you work"), ("Alt+H", "show all hidden again"),
                ("F2", "expert view: numbers, box markers"), ("F3", "grid spikes"), ("F11", "full screen"), ("Esc", "menu: save, publish, map settings"),
            },
            () => false, InfoOnly: true),
        new("Walk your level",
            "Press F: you walk on the ground like the player (Space jumps). F again flies. Walk into your basin.",
            new[] { ("F", "walk / fly") },
            () => _camera.Walking),
        new("What a level needs",
            "The game only loads a level that has these, and the NEEDS chips at the top left show what is missing. Place a Player start, a Truck spawn and a Goal area (Tab › Start & goal). The goal: put it where the water must go down.",
            new[] { ("Start & goal", "player start, truck spawn, goal") },
            () => MissingNeeds().Count == 0, () => $"{3 - MissingNeeds().Count} / 3 placed"),
        new("Play it",
            "Your first level is built. F5 plays it in DrainSim with the truck and all tools. When it is ready: Esc › Publish. Have fun building!",
            new[] { ("F5", "play in DrainSim"), ("Esc › Publish", "description, picture, checks, export") },
            () => false),
    };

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
        _keymap.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;   // the card is wider: the key chip keeps its own size
        Settings.TourSeen = true;   // the first-start question is not asked again
        if (Settings.ProjectsDirRunOverride == null) Settings.Save();
        GoToStep(Math.Clamp(step, 0, _onbSteps.Length - 1));
    }

    void StopOnboarding()
    {
        _onbStep = -1;
        if (_onbCard != null) _onbCard.Visible = false;
        _keymap.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        RefitRightColumn();
    }

    bool _onbAgain;   // a step shown again whose job is already done: it waits for Enter instead of ticking off at once

    void GoToStep(int i, bool again = false)
    {
        if (i >= _onbSteps.Length) { StopOnboarding(); ShowStatus("Tutorial done. Esc › Tutorial starts it again."); return; }
        _onbStep = i; _onbDoneAt = -1;
        _onbCounts = new[] { "wall", "player_start", "truck_spawn", "goal_area" }.ToDictionary(id => id, CountOf);
        _onbCamStart = _camera.GlobalPosition;
        _onbSteps[i].Enter?.Invoke();
        _onbAgain = again && _onbSteps[i].Done();
        _onbCard.Visible = true;
        DrawOnbCard(false);
    }

    void DrawOnbCard(bool done)
    {
        var s = _onbSteps[_onbStep];
        foreach (var c in _onbBox.GetChildren()) { _onbBox.RemoveChild(c); c.QueueFree(); }
        int hidden = Array.FindIndex(_onbSteps, x => x.Title.StartsWith("V:")), last = Array.FindIndex(_onbSteps, x => x.InfoOnly);
        var head = Lbl($"TUTORIAL   {_onbStep + 1} / {_onbSteps.Length}{(_onbStep >= hidden && _onbStep <= last ? "   ·   " + OnbHidden.ToUpper() : "")}", "HeaderSmall");
        head.AddThemeFontSizeOverride("font_size", 13);
        _onbBox.AddChild(head);
        var t = Lbl(done ? "✓  " + s.Title : s.Title, "HeaderMedium");
        t.AddThemeFontSizeOverride("font_size", 22);
        if (done) t.AddThemeColorOverride("font_color", UiTheme.Ok);
        _onbBox.AddChild(t);
        var body = Lbl(s.Body, null, wrap: true);
        body.CustomMinimumSize = new Vector2(400, 0);
        _onbBox.AddChild(body);
        foreach (var (key, what) in s.Keys)
        {
            var row = HBox(10);
            var k = Lbl(key); k.CustomMinimumSize = new Vector2(150, 0);
            k.AddThemeFontSizeOverride("font_size", 15); k.AddThemeColorOverride("font_color", UiTheme.Hover);
            row.AddChild(k);
            row.AddChild(Lbl(what, "Muted"));
            _onbBox.AddChild(row);
        }
        if (s.Progress?.Invoke() is string p && !done)
        {
            var pl = Lbl(p); pl.AddThemeColorOverride("font_color", UiTheme.Accent);
            _onbBox.AddChild(pl);
        }
        bool infoOnly = s.InfoOnly || _onbStep == _onbSteps.Length - 1;
        _onbBox.AddChild(Lbl(_onbStep == _onbSteps.Length - 1 ? "Enter: end the tutorial" : (infoOnly || _onbAgain ? "Enter: next" : "Enter: skip") + (_onbStep > 0 ? "   ·   Backspace: back" : "") + "   ·   Esc › Tutorial: all steps", "Muted"));
        RefitRightColumn();
    }

    /// <summary>The right column sizes itself on its children's changes; the card's text changes it too.</summary>
    void RefitRightColumn() => Callable.From(() => { if (IsInstanceValid(_keymap)) _keymap.EmitSignal(Control.SignalName.MinimumSizeChanged); }).CallDeferred();

    /// <summary>Every frame: the step's job done? Then "Done" a moment, then the next step. Also the mouse check.</summary>
    void UpdateOnboarding()
    {
        if (!OnboardingActive) return;
        if (_menu.Visible) _onbSawMenu = true;
        if (_propsDialog.Visible) _onbSawE = true;
        if (_tool == Tool.Place && _ghost != null && _zoopStart == null && FreeHeld()) _onbSawFree = true;
        var s = _onbSteps[_onbStep];
        double now = Time.GetTicksMsec() / 1000.0;
        if (_onbDoneAt >= 0) { if (now - _onbDoneAt > 1.2) GoToStep(_onbStep + 1); return; }
        if (_onbStep == 0) CheckInvertedLook();
        if (_onbAgain && !s.Done()) { _onbAgain = false; DrawOnbCard(false); }
        if (!_onbAgain && s.Done())
        {
            _onbDoneAt = now;
            DrawOnbCard(true);
            return;
        }
        if (s.Progress != null && Engine.GetProcessFrames() % 15 == 0) DrawOnbCard(false);
    }

    /// <summary>Asked to look up, the view went down a good way: the player probably flies with an inverted mouse. Ask
    /// once; Yes flips the setting (saved; Settings › Controls has it too).</summary>
    void CheckInvertedLook()
    {
        if (_onbAskedInvert || _camera.Pitch > _onbPitchStart - 0.5f || _camera.Pitch > -0.3f) return;
        _onbAskedInvert = true;
        Confirm(_ui, "Inverted mouse?",
            "You were asked to look up, and the view went down. Do you fly with an inverted mouse (mouse down looks up)?\n\nYou can change it later under Settings › Controls.",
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
        if (!OnboardingActive || k.Keycode is not (Key.Enter or Key.KpEnter)) return false;
        GoToStep(_onbStep + 1);
        return true;
    }

    /// <summary>First start of the editor (no command-line run): offer the tutorial, in a new flat level.</summary>
    void OfferOnboarding()
    {
        var d = new ConfirmationDialog
        {
            Title = "New to the editor?", OkButtonText = "Start the tutorial", CancelButtonText = "Not now", Theme = UiTheme.Shared, MinSize = new Vector2I(560, 0),
            DialogText = "Build a small example level step by step: walls, dirt, water, what a level needs, and the hidden helpers that save time. About 10 minutes.\n\nIt opens a new level, \"My first level\". Esc › Tutorial starts it any time.",
            DialogAutowrap = true,
        };
        d.Confirmed += () => _ = OpenTutorialLevel();
        d.Canceled += () => { Settings.TourSeen = true; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _ui.AddChild(d);
        d.PopupCentered();
    }

    /// <summary>All steps of the running tutorial: double click or Go to jump to one, or stop it.</summary>
    void ShowOnbSteps()
    {
        var d = new ConfirmationDialog { Title = "Tutorial", OkButtonText = "Go to this step", CancelButtonText = "Close", Theme = UiTheme.Shared, MinSize = new Vector2I(520, 0) };
        var list = new ItemList { CustomMinimumSize = new Vector2(480, 420) };
        for (int i = 0; i < _onbSteps.Length; i++) list.AddItem($"{i + 1}   {_onbSteps[i].Title}");
        list.Select(_onbStep); list.EnsureCurrentIsVisible();
        d.AddChild(list);
        void Go(long i) { d.QueueFree(); GoToStep((int)i, again: true); }
        list.ItemActivated += Go;
        d.Confirmed += () => Go(list.GetSelectedItems().FirstOrDefault());
        d.Canceled += () => d.QueueFree();
        d.AddButton("Stop the tutorial", false, "stop");
        d.CustomAction += a => { if (a == "stop") { d.QueueFree(); StopOnboarding(); ShowStatus("Tutorial stopped. Esc › Tutorial starts it again."); } };
        _ui.AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Esc › Tutorial: its list of steps when it runs, else start it (in a new flat level; the current one is saved first).</summary>
    void TutorialFromMenu()
    {
        if (OnboardingActive) { ShowOnbSteps(); return; }
        Confirm(_ui, "Tutorial", "Build a small example level step by step? It opens a new level, \"My first level\"." +
                (_project.IsTemporary ? "" : " This level is saved first."), "Start the tutorial", () => _ = OpenTutorialLevel());
    }

    async Task OpenTutorialLevel()
    {
        if (!_project.IsTemporary && _dirty) await SaveProject();
        _app.CloseEditor();   // this editor goes; the new one opens in the tutorial level
        _app.OpenTutorial();
    }
}
