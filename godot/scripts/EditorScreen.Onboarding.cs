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
    sealed record OnbStep(string Title, string Body, (string Key, string What)[] Keys, Func<bool> Done, Func<string> Progress = null, Action Enter = null, bool InfoOnly = false, string Chapter = "");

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
            "Welcome! First you build a small level, then you try every helper that is easy to miss, then you finish the level. Now move the mouse: look up at the sky.",
            new[] { ("Mouse", "look around") },
            () => _camera.Pitch > _onbPitchStart + 0.45f && _camera.Pitch > 0.35f,
            Enter: () => { _onbPitchStart = _camera.Pitch; _onbAskedInvert = false; }),
        new("Fly",
            "Fly a little: W A S D move you, Space goes up, Shift goes down. Hold a key and you speed up. Then come down close to the ground: that is where you build.",
            new[] { ("W A S D", "fly"), ("Space / Shift", "up / down") },
            () => _camera.GlobalPosition.DistanceTo(_onbCamStart) > 12,
            () => $"{Mathf.Min(12, _camera.GlobalPosition.DistanceTo(_onbCamStart)):0} / 12 m",
            () => _onbCamStart = _camera.GlobalPosition),
        new("The red and the yellow line",
            "Two lines run around your level. Red is the edge of the build area: dirt and water only work inside it. The yellow dotted line, a few steps further in, is how far players can walk in the game. Keep what they have to reach inside the yellow line; behind it is room for scenery.",
            K(("Red line", "end of dirt and water"), ("Yellow dotted line", "players are stopped here")),
            () => false, InfoOnly: true),
        new("Build a basin: walls",
            "Press 1 to take a wall in hand and click to place it. Point near its end, or just past it: the next wall jumps flush against it (yellow line). Four walls round a square make a basin: " + $"turn two of them with the wheel ({90 / Settings.TurnStep:0.#} steps are a quarter turn).",
            new[] { ("1", "wall"), ("Left click", "place"), ("Wheel", "turn it"), ("Right click", "one step back: stop placing") },
            () => Added("wall") >= 4 && WallsBothWays(), () => Added("wall") < 4 ? $"{Added("wall")} / 4 walls" : "Turn two of the walls: a basin needs two each way."),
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
            "Press 7 (Water). Hold left and drag a rectangle inside the walls: standing water the player has to pump out. The wheel sets how deep; afterwards drag the tab on its scale. R switches to Pool: one click fills a basin up to its walls.",
            new[] { ("7", "water"), ("Hold left", "drag a box"), ("Wheel", "depth"), ("R", "box / pool"), ("E on water", "its exact depth") },
            () => _water.Bodies.Count > _onbWater, Enter: () => _onbWater = _water.Bodies.Count),
        new("Tab: every prefab",
            "Press Tab: everything you can place, by group, and a search field. The building pieces and their materials are under Build, the tools the player finds in the level under Hand tools. Advanced shows the rare variants. Pick anything and place it.",
            new[] { ("Tab", "all prefabs"), ("Type", "search every group") },
            () => _onbSawMenu && _objects.Objects.Count > _onbObjects,
            Enter: () => { _onbSawMenu = false; _onbObjects = _objects.Objects.Count; }));
        // ---- what nobody finds alone, by the thing you are doing
        Chapter(ChPlace,
        new("Alt: place it freely",
            "Snapping in the way? Take a wall (1) and hold Alt: it stands exactly where you point. Let go and it snaps again. G switches snapping off for longer.",
            new[] { ("1, hold Alt", "no snapping while held"), ("G", "snapping on / off") },
            () => _onbSawFree, Enter: () => _onbSawFree = false),
        new("Pull a whole row",
            "Take a wall or a floor (1 or 2), hold left where the row starts and look along the ground: the pieces line up until you let go. A right click while you hold gives up the row. Walls stay at one height so that they hold water; fences, hedges and trees follow the ground.",
            K(("1, hold left + pull", "a row of walls"), ("Right click", "give up the row")),
            () => _onbSaw.Contains("row")),
        new("Up on the side of a wall",
            "A small piece snaps to the bottom, the middle or the top of a wall, whichever is nearest. Take a block (5), aim half way up a wall and click: it stays up there. Building pieces need nothing under them.",
            K(("5", "block"), ("Aim low, half way, high", "bottom, middle, top"), ("Hold Alt", "no snapping")),
            () => _objects.Objects.Count > _onbObjects && _objects.Objects.Skip(_onbObjects).Any(o => o.PrefabId == "block" && AboveGround(o) > 30),
            Enter: () => _onbObjects = _objects.Objects.Count),
        new("+ and -: tilt a ramp",
            "Take a ramp (3). The wheel turns it like everything else; + and - tilt it, 5° at a time, while you hold it.",
            K(("3", "ramp"), ("+ / -", "tilt"), ("Wheel", "turn")),
            () => _onbSaw.Contains("tilt")),
        new("Middle click: the same again",
            "Middle click a placed object: you hold the same one, with its turn, size and material. No need to look for it in Tab. Try it on a wall.",
            new[] { ("Middle click", "take that prefab"), ("Paint tool", "takes its material"), ("Water tool", "takes its depth") },
            () => _onbSawMiddle, Enter: () => _onbSawMiddle = false),
        new("Your own hotbar",
            "Open Tab and drag something you use a lot onto one of the nine slots at the bottom, or point at it and press a number from 1 to 9. A slot keeps the material you chose on the Build page too. While you search, Enter takes the first one found.",
            new[] { ("Tab, drag", "onto a slot (right click empties it)"), ("Tab, point + 1-9", "put it on that slot"), ("Ctrl + wheel", "scroll through the bar") },
            () => _onbSawAssign, Enter: () => _onbSawAssign = false),
        new("Paint",
            "Hold Q and choose Paint. The wheel picks a material, a click paints the piece you aim at. If that piece is part of a selection, all selected pieces are painted.",
            K(("Q, Paint", "the paint tool"), ("Wheel", "next material"), ("Middle click", "take a piece's material")),
            () => _onbSaw.Contains("paint")));
        Chapter(ChChange,
        new("Carry a piece",
            "With Move (Q), hold left on a piece for a moment: it follows your view and stands on what you aim at. Now turn the wheel: it hangs in the air, further away or closer. Walls stop it; with snapping off (G) it goes through. Ctrl+Z afterwards puts the wall back, so your basin stays closed.",
            K(("Hold left", "carry it"), ("Wheel (carrying)", "further / closer, in the air"), ("Hold X / Y / Z", "only along that axis"), ("Right click (carrying)", "back to where it was")),
            () => _onbSaw.Contains("carry") && !_moving),
        new("X, Y, Z + wheel: exact steps",
            "With Move (Q), hold Z and turn the wheel: the selection goes up or down in exact steps. X and Y move it along its red and green arrow. In Rotate and Scale the same keys pick the axis. Ctrl+Z puts it back.",
            new[] { ("Hold Z + wheel", "up / down"), ("Hold X or Y + wheel", "along that arrow"), ("Hold X / Y / Z (dragging)", "only that way") },
            () => _onbSawAxis, Enter: () => _onbSawAxis = false),
        new("Ctrl: stretch one side",
            "Choose Scale (Q) and click a wall. A handle makes it bigger on both sides. Hold Ctrl first and drag the handle: only that side moves, the other one stays where it is. Ctrl+Z puts it back.",
            K(("Q, Scale", "the scale tool"), ("Ctrl + drag a handle", "one side only"), ("Wheel", "bigger / smaller, all sides")),
            () => _onbSaw.Contains("stretch")),
        new("Drag a number",
            "Aim at a piece, press E and drag the name of a field to the left or right, for example Above ground: the number runs along. Or click into the field and type.",
            K(("E", "settings"), ("Drag a field's name", "change it"), ("Shift while dragging", "fine steps"), ("Several selected", "E changes all of one kind")),
            () => _onbSawNumber, Enter: () => _onbSawNumber = false),
        new("Many at once",
            "Right click until the Select tool is back. Then double click a wall: it and the walls connected to it are selected. Ctrl + click adds one more or takes it out. Or hold left and sweep a box over things. Move, Rotate, Paint, Duplicate and Delete then act on all of them.",
            new[] { ("Double click", "the connected ones of its kind"), ("Ctrl + click", "add / take out"), ("Hold left + sweep", "all in a box (Ctrl: adds)"), ("Wheel (sweeping)", "box height"), ("Del", "delete the selection") },
            () => _tool != Tool.Place && _objects.Selected.Count >= 2, () => $"{_objects.Selected.Count} selected",
            () => _objects.SetSelection(Array.Empty<PlacedObject>())),
        new("Pull off a copy",
            "Choose Duplicate (Q), hold left on a piece and pull: a copy comes off and moves with your view. Let go and it stands. On a selected piece you copy the whole selection.",
            K(("Q, Duplicate", "the copy tool"), ("Hold left + pull", "copy and move")),
            () => _tool == Tool.Duplicate && !_moving && _objects.Objects.Count > _onbObjects,
            Enter: () => _onbObjects = _objects.Objects.Count),
        new("Hide what is in the way",
            "Press E on a wall and choose Hide: you see behind it while you work, and it is still part of the level. Alt+H shows everything again. Lock keeps a piece from being clicked or moved by mistake.",
            K(("E, Hide", "out of sight"), ("Alt+H", "show all hidden"), ("E, Lock", "clicks go through it"), ("Esc, Unlock all", "unlock everything")),
            () => _onbSaw.Contains("unhide")),
        new("V: the next piece at one spot",
            "Dirt under water, a block in a wall: aim at such a spot and press V. Each press picks the next piece there. Try it on your water.",
            new[] { ("V", "the next piece at the aimed spot") },
            () => _onbSawV, Enter: () => _onbSawV = false));
        Chapter(ChGround,
        new("The wheel sets the height, R the type",
            "Press 6 for dirt and press R: Area, Fill, Brush, Block, Blob. Fill puts dirt up to the walls around a point with one click. The brush paints heaps like in a drawing program: the wheel sets how high, + and - how big. The Water tool switches between Box and Pool with R too.",
            new[] { ("6, then R", "area / fill / brush / block / blob"), ("Wheel", "height or depth"), ("+ / -", "brush size") },
            () => _onbSawType, Enter: () => _onbSawType = false),
        new("The tab on the scale",
            "Right click until the Select tool is back and click your water: a scale with a tab shows. Drag the tab up or down: that is the water level. Dirt has the same tab for its height.",
            K(("Click water or dirt", "shows its scale"), ("Drag the tab", "level or height"), ("E", "type the exact number")),
            () => _onbSaw.Contains("tab"), () => _water.Bodies.Count + DirtCount == 0 ? "Place some water (7) or dirt (6) first." : null),
        new("B: a level top for dirt",
            "Dirt follows the ground, bumps and all. Aim at a dirt area with the dirt tool (or select it) and press B: its top is level now. B again and it follows the ground. If water stands over the dirt, a click takes the water: aim, press V, then click.",
            K(("V, then click", "dirt under water"), ("B", "level top / follow the ground")),
            () => _onbSaw.Contains("flush"), () => _dirt.Areas.Count == 0 ? "Sweep some dirt (6) first." : null),
        new("How strong a source pours",
            "Place a water source (8), then press E on it and pick a strength: Trickle, Steady, Strong or Torrent. It pours without end unless you set a duration. Give the water a way out: a drain (9).",
            K(("8", "water source"), ("E on it", "strength, duration, delay"), ("9", "drain")),
            () => _onbSaw.Contains("strength"), () => Has("water_source") ? null : "Place a water source (8) first."),
        new("Water and windows",
            "DrainSim's water sees no holes: a wall piece above an opening closes it down to the floor, even where you can swim through. \"Wall with window\" and \"Wall with door\" (Tab) are open for water. If you build one by hand, press E on the piece above the hole and switch \"Blocks water\" off. That piece then holds no water at all; dashed light blue edges mark it. The Esc menu tells you when an opening is closed.",
            K(("Wall with window", "water gets through"), ("Built by hand", "closed for water"), ("E, Blocks water off", "open for water")),
            () => false, InfoOnly: true));
        Chapter(ChKeys,
        new("F1: all keys, any time",
            "F1 opens the keys of the tool you hold. Press it again for the full list, and once more to close it. Every key can be changed under Esc › Settings › Keys.",
            K(("F1", "this tool's keys, all keys, closed"), ("H", "the list on / off")),
            () => _onbSaw.Contains("allkeys") && !_keymapFull),
        new("More keys worth knowing",
            "You will not need them every minute, but they save time.",
            K(("Ctrl+S", "save (autosaves run by themselves)"), ("Del", "delete what you aim at"), ("F2", "expert view: positions, dirt numbers, box markers"),
              ("F3", "grid dots in every tool"), ("F11", "full screen"), ("Ctrl + wheel", "scroll through the hotbar"), ("Shift (walking)", "run")),
            () => false, InfoOnly: true),
        new("What the Esc menu hides",
            "Esc opens the menu. Worth a look:",
            K(("Earlier versions", "autosaves and older saves"), ("Map settings", "title, weather, ground"), ("Preview", "look at it in DrainSim's level editor"),
              ("Key hints", "move the key list or hide it"), ("Clear dirt", "all dirt at once (Ctrl+Z brings it back)"), ("Settings", "mouse, speed, field of view, size")),
            () => false, InfoOnly: true),
        new("Outside your level",
            "Three things wait on the start page and in Tab.",
            K(("Import scene", "a DrainSim scene becomes a level"), ("Paks", "models from your own .pak files"), ("Edit level", "folders, copy, rename, trash")),
            () => false, InfoOnly: true));
        Chapter(ChFinish,
        new("Walk your level",
            "Press F: you walk on the ground like the player (Space jumps). F again flies. Look at your basin from down there.",
            new[] { ("F", "walk / fly") },
            () => _camera.Walking),
        new("What a level needs",
            "The game only loads a level that has these, and the NEEDS chips at the top left show what is missing. Place a Player start, a Truck spawn and a Goal area (Tab › Start & goal). Put the goal over your water: that is where it must go down.",
            new[] { ("Start & goal", "player start, truck spawn, goal") },
            () => MissingNeeds().Count == 0, () => $"{3 - MissingNeeds().Count} / 3 placed"),
        new("How far the water must go down",
            "Click your goal: the orange ring marks its centre, the yellow plane its target. Drag the tab on its scale: the goal is reached when the water is down to it. E gives the goal a name.",
            K(("Click the goal", "shows its scale"), ("Drag the tab", "target depth"), ("E", "name, exact depth")),
            () => _onbSaw.Contains("goaltab"), () => Has("goal_area") ? null : "Place a goal area (Tab › Start & goal) first."),
        new("Play it",
            "Your first level is built. F5 puts it into DrainSim, where you play it like any other mission. When it is ready: Esc › Publish. This tutorial stays under Esc › Tutorial, with a list of all steps. Have fun building!",
            K(("F5", "play in DrainSim"), ("Esc › Publish", "description, picture, checks, export")),
            () => false));
        return all.ToArray();
    }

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
        bool infoOnly = s.InfoOnly || _onbStep == _onbSteps.Length - 1;
        _onbBox.AddChild(Lbl(_onbStep == _onbSteps.Length - 1 ? "Enter: end the tutorial" : (infoOnly || _onbAgain ? "Enter: next" : "Enter: skip") + (_onbStep > 0 ? "   ·   Backspace: back" : "") + "\nPage Down: next chapter   ·   Esc › Tutorial: all steps", "Muted", wrap: true));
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
