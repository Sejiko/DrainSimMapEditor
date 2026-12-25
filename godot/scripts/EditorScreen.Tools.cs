using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// Phase 2 tools (docs/ui-spec.md): prefabs in hand (Tab menu, hotbar 1-9, middle click), placing with a ghost at the
/// crosshair, selecting (right click, Shift adds), the toolbelt wheel (Q, then click: select, move, rotate, scale, dirt,
/// duplicate, delete, snap), the properties panel, the keymap and one undo history for dirt and objects.
/// </summary>
public partial class EditorScreen
{
    enum Tool { Select, Move, Rotate, Scale, Dirt, DirtSphere, DirtColumn, Water, Place, Paint, Delete, Duplicate, DirtBlob, DirtFill }

    ObjectLayer _objects;
    Tool _tool = Tool.Select;
    PlacedObject _template;          // the prefab in hand (Place tool)
    PlacedObject _ghost;
    bool _snap = true;
    ToolWheel _wheel;
    /// <summary>The Q ring when it is open, else null.</summary>
    ToolWheel OpenRing => _wheel?.Visible == true ? _wheel : null;
    PrefabMenu _menu;
    Hotbar _hotbar;
    VBoxContainer _rightCol;   // top right: F1 keys, the tutorial card, the expert position bubble
    KeymapPanel _keymap;
    PanelContainer _posBubble;
    Label _posTool, _posAim, _posSel;
    PanelContainer _props;
    Label _toolLabel, _toolHint;
    /// <summary>Finding 1: the key list is closed by default (a one-line "F1 keys" chip); F1 opens the tool's keys, F1
    /// again all keys, F1 again closes it. H closes or opens it too.</summary>
    bool _keymapHidden = true, _keymapFull;
    double _sphereRadius = 6;      // voxels (0.3 m)
    // + / - held (PO: the brush size jumped in steps): after a short wait it grows / shrinks smoothly every frame
    Key _sizeKey; int _sizeDir; ulong _sizeHeldMs;
    const double SizeRatePerS = 8;   // voxels a second while held (2.4 m of radius)

    void UpdateBrushSizeHeld(double delta)
    {
        if (_sizeDir == 0) return;
        if (!(_test.SizeHeld ?? (Keys.Changed(_sizeDir > 0 ? Act.More : Act.Less) ? Keys.Held(_sizeDir > 0 ? Act.More : Act.Less) : Input.IsKeyPressed(_sizeKey))) || _tool is not (Tool.DirtSphere or Tool.DirtBlob))
        {   // let go: the key list and strip once (not every frame)
            _sizeDir = 0; _sphereRadius = Math.Round(_sphereRadius * 10) / 10;
            UpdateKeymap(); UpdatePaintStrip();
            return;
        }
        if (Time.GetTicksMsec() - _sizeHeldMs < 250) return;
        _sphereRadius = Math.Clamp(_sphereRadius + _sizeDir * SizeRatePerS * delta, 2, 30);
        ShowStatus($"Brush size {_sphereRadius * 0.6:0.0} m wide");
    }
    string _placeMaterial;         // material chosen in the prefab menu for new building pieces
    // move drag
    bool _moving;
    PlacedObject _movePrimary;
    Dictionary<PlacedObject, Vector3> _moveStart;
    Vector3 _moveGrab;   // uu: the grabbed point relative to the primary object's position
    float _moveBottom;   // uu: the moved object's lowest point relative to its position
    // history
    /// <summary>Selected: indexes into Objects (undo selects them again).</summary>
    record Snapshot(DirtAreas.Area[] Areas, DirtAreas.Sphere[] Spheres, PlacedObject[] Objects, WaterLayer.Body[] Water, int[] Selected, TerrainProxy[] SelectedTerrain, bool Superflat, int BaseWorld);
    readonly List<Snapshot> _undo = new(), _redo = new();
    string _lastOp;
    ulong _lastOpMs;

    static readonly string[] WheelTools = { "Select", "Move", "Rotate", "Scale", "Paint", "Dirt", "Water", "Duplicate", "Delete" };   // Snap: the G key
    /// <summary>B5 (round 2): only what every DrainSim level is built from: walls and floors to shape it, ramps and stairs
    /// to get around, a block, dirt to dig, water and where it comes from and goes. Left out: player start and truck
    /// spawn (placed once; the needs bar leads there), signs, pumps (the van brings the player's own), lights and other
    /// decoration (Tab has them all).</summary>
    static readonly string[] DefaultHotbar = { "wall", "floor", "ramp", "stairs", "block", "dirt", "standing_water", "water_source", "grate" };

    /// <summary>A hotbar saved before B5 (round 2): replaced by the new default (PO: old picks like the sign made no sense).</summary>
    internal static string[] MigrateHotbar(string[] saved) => DefaultHotbar.ToArray();

    /// <summary>Tools that drag a dirt rectangle (area or block).</summary>
    bool DirtMode => _tool is Tool.Dirt or Tool.DirtColumn;

    bool ToolMenusOpen => (_menu?.Visible ?? false) || OpenRing != null;
    float AngleStep => _snap ? Settings.TurnStep : 1f;   // 15° with Snap: a quarter turn is 6 wheel steps (playtest 2; it was 10°)

    // ---------------------------------------------------------------- setup
    void BuildTools()
    {
        _objects = new ObjectLayer { Name = "Objects" };
        AddChild(_objects);
        _objects.Objects.AddRange(_project.Objects.Select(o => o.Clone()));
        _objects.Rebuild();
        _dirt.BeforeChange = () => Remember();

        _wheel = new ToolWheel { Key = Keys.Name(Act.Tools) };
        FillWheel();
        _wheel.IsOn = name => name == "Snap" ? _snap : name == _tool.ToString() || (name == "Dirt" && DirtTool);
        _hud.AddChild(Fill(_wheel));

        _hotbar = new Hotbar();
        _hotbar.AnchorLeft = _hotbar.AnchorRight = 0.5f;
        _hotbar.AnchorTop = _hotbar.AnchorBottom = 1;
        _hotbar.GrowHorizontal = Control.GrowDirection.Both;
        _hotbar.GrowVertical = Control.GrowDirection.Begin;
        _hotbar.OffsetBottom = -14;
        if (Settings.HotbarVersion < 3)
        {
            if (Settings.Hotbar.Length > 0) Settings.Hotbar = MigrateHotbar(Settings.Hotbar);
            Settings.HotbarVersion = 3;
            if (Settings.ProjectsDirRunOverride == null) Settings.Save();
        }
        for (int i = 0; i < 9; i++) _hotbar.Ids[i] = Settings.Hotbar.Length > i && (Settings.Hotbar[i] == "" || Prefabs.Get(Settings.Hotbar[i]) != null) ? Settings.Hotbar[i] : DefaultHotbar[i];
        for (int i = 0; i < 9; i++) _hotbar.Mats[i] = Settings.HotbarMats.Length > i && Prefabs.Materials.Any(m => m.Id == Settings.HotbarMats[i]) ? Settings.HotbarMats[i] : "";
        _hotbar.Refresh();
        _hud.AddChild(_hotbar);

        // top right: the key bubble, and under it the position bubble (tool, where you aim, the selection); one column, so
        // both are the same width
        var right = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        right.AddThemeConstantOverride("separation", 8);
        right.AnchorLeft = right.AnchorRight = 1;
        right.GrowHorizontal = Control.GrowDirection.Begin;
        right.OffsetRight = -14; right.OffsetTop = 14;
        _hud.AddChild(right);
        _rightCol = right;
        _keymap = new KeymapPanel();
        right.AddChild(_keymap);
        _posBubble = new PanelContainer { ThemeTypeVariation = "Overlay", MouseFilter = Control.MouseFilterEnum.Ignore };
        var pb = VBox(2);
        _posTool = Lbl("", "HeaderSmall");
        _posAim = Lbl("", "Muted");
        _posSel = Lbl("", "Muted");
        pb.AddChild(_posTool); pb.AddChild(_posAim); pb.AddChild(_posSel);
        _posBubble.AddChild(pb);
        right.AddChild(_posBubble);
        // the column shrinks back when the key list gets shorter (a VBox only grows by itself)
        void Fit()
        {   // pinned 14 px from the right edge, as wide as its widest bubble
            float w = right.GetCombinedMinimumSize().X;
            right.OffsetRight = -14; right.OffsetLeft = -14 - w;
            right.OffsetBottom = right.OffsetTop + right.GetCombinedMinimumSize().Y;
        }
        _keymap.MinimumSizeChanged += () => Callable.From(Fit).CallDeferred();
        _posBubble.MinimumSizeChanged += () => Callable.From(Fit).CallDeferred();
        right.MinimumSizeChanged += () => Callable.From(Fit).CallDeferred();   // a part shown or hidden (the box marker legend: the key chip stayed as wide after F2)
        Callable.From(Fit).CallDeferred();
        ApplyExpertView();   // the position bubble: expert view only

        _props = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(430, 0) };
        _props.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        BuildObjectSettings();   // the E dialog holds it

        _menu = new PrefabMenu();
        _menu.Picked = p => { CloseMenu(); Hold(p); };
        _menu.CloseRequested = CloseMenu;
        _menu.Advanced = Settings.AdvancedPrefabs;
        _menu.AdvancedChanged = on => { Settings.AdvancedPrefabs = on; if (Settings.ProjectsDirRunOverride == null) Settings.Save(); };
        _menu.MaterialChosen = id => SetPlaceMaterial(id);
        _menu.Assigned = (slot, p, mat) =>
        {
            _onbSawAssign |= p != null; _hotbar.Ids[slot] = p?.Id ?? ""; _hotbar.Mats[slot] = mat; _hotbar.Refresh();
            if (_ownBar != null) return;   // the tutorial's bar: the player's own comes back after it
            Settings.Hotbar = _hotbar.Ids.ToArray(); Settings.HotbarMats = _hotbar.Mats.ToArray(); if (Settings.ProjectsDirRunOverride == null) Settings.Save();
        };
        _menu.HotbarIds = () => _hotbar.Ids; _menu.HotbarMats = () => _hotbar.Mats;
        _menu.SlotPicked = slot => { CloseMenu(); HoldSlot(slot); };
        _menu.PaksRequested += OpenPaks;
        _ui.AddChild(_menu);

        BuildGizmo();
        BuildPaintStrip();
        BuildRequired();
        _camera.WalkingChanged = () => { UpdateKeymap(); ShowStatus(_camera.Walking ? "Walking: W A S D, Space jumps, Shift runs. F flies again." : "Flying again."); UpdateModeBadge(); };
        SetTool(Tool.Select);
    }

    void FillWheel() { _wheel.Items.Clear(); foreach (var t in WheelTools) _wheel.Items.Add((t, Keys.Say(WheelHint(t)))); }

    static string WheelHint(string t) => t switch
    {
        "Select" => "Click objects to select them",
        "Move" => "Drag the arrows, or hold\nleft where you grab it and look",
        "Rotate" => "Drag a ring, or aim\nand scroll the wheel",
        "Scale" => "Drag a handle, or aim\nand scroll the wheel",
        "Dirt" => "Dirt: R switches area / fill /\nbrush / block / blob",
        "Water" => "Standing water: R switches\nBox / Pool, the wheel is the depth",
        "Duplicate" => "Hold left on an object: the\ncopy moves like with Move",
        "Delete" => "Delete tool: left click\nremoves what you aim at",
        "Snap" => "the game's 15 cm water grid,\n15° steps and edge snapping on / off",
        "Paint" => "Paint building pieces:\nwheel picks, click paints",
        _ => "",
    };

    Tool _lastDirt = Tool.Dirt;

    void SetTool(Tool t)
    {
        if (_moving) EndMove();
        if (GizmoDragging) EndGizmoDrag();
        _zoopStart = null; _zoopRow = null;
        _selStart = null; if (_selBox != null) _selBox.Visible = false;
        bool wasDirt = DirtTool;
        _tool = t;
        if (DirtTool) _lastDirt = t;
        if (!wasDirt) _dirtSetRaise = double.NaN;   // the dirt tool taken up again: the height follows the aim until it is set
        if (t != Tool.Place) { _template = null; _objects.ShowGhost(null, true); _hotbar.Active = -1; _hotbar.Refresh(); }
        if (t is not (Tool.Dirt or Tool.DirtColumn)) { _dragStart = null; _dirt.ShowPreview(null); }
        if (t != Tool.Water) { _waterStart = null; _water?.ShowPreview(null); }
        _toolLabel.Text = t switch
        {
            Tool.Place => $"Placing: {_template?.Prefab?.Name}",
            Tool.DirtSphere => "Tool: Dirt brush",
            Tool.DirtBlob => "Tool: Dirt blob",
            Tool.DirtColumn => "Tool: Dirt block",
            Tool.DirtFill => "Tool: Dirt fill",
            Tool.Water => "Tool: Standing water",
            Tool.Paint => "Tool: Paint",
            Tool.Delete => "Tool: Delete",
            Tool.Duplicate => "Tool: Duplicate",
            Tool.Dirt => "Tool: Dirt area",
            _ => $"Tool: {t}",
        };
        _toolHint.Text = t switch   // one short line each (the panel ran behind the hotbar on 720 px); the key list has the rest
        {
            Tool.Select => "Click or sweep a box to select.",
            Tool.Move => "Drag an arrow, or hold left on an object.",
            Tool.Rotate => "Drag a ring, or aim and scroll.",
            Tool.Scale => "Drag a handle, or aim and scroll.",
            Tool.Delete => "Click removes what you aim at.",
            Tool.Duplicate => "Hold left on an object to copy it.",
            Tool.Paint => "Wheel picks a material, click paints.",
            Tool.Dirt => "Hold left and sweep a dirt area.",
            Tool.DirtSphere => "Hold left to paint dirt.",
            Tool.DirtBlob => "Click puts a ball of dirt.",
            Tool.DirtColumn => "Hold left and sweep a dirt block.",
            Tool.DirtFill => "Click inside walls: dirt up to the walls.",
            Tool.Water => $"Box: drag a rectangle. Pool: click inside a closed basin (max {PoolCap * 0.0225:#,0} m²). R switches.",
            Tool.Place => "Click places it, the wheel turns it.",
            _ => "",
        };
        _toolHint.Text = Keys.Say(_toolHint.Text);
        _toolLabel.TooltipText = _toolHint.Text;   // the description as a hover hint (finding 1)
        UpdatePaintStrip();
        _toolIcon?.Set(t switch
        {
            Tool.Place => null, Tool.Delete => "Delete", Tool.DirtSphere or Tool.DirtColumn or Tool.Dirt or Tool.DirtBlob or Tool.DirtFill => "Dirt", Tool.Water => "Water", _ => t.ToString(),
        }, t == Tool.Place ? _template?.Prefab : null);
        UpdateKeymap();
        UpdateProps();
    }

    /// <summary>The material for new building pieces (Tab › Build; the Paint tool has its own, round 3, 39).</summary>
    void SetPlaceMaterial(string id)
    {
        _placeMaterial = id;
        PrefabIcon.PlaceMaterial = id;
        if (_template?.Prefab?.Kind == PrefabKind.Mesh) _template.Material = id ?? PlacedObject.Create(_template.Prefab, Vector3.Zero).Material;
        _hotbar.Refresh();
        _toolIcon?.QueueRedraw();
    }

    /// <summary>A hotbar slot in hand, in the slot's own material.</summary>
    void HoldSlot(int slot)
    {
        if (Prefabs.Get(_hotbar.Ids[slot] ?? "") is not Prefab p) return;
        if (p.Id == "dirt" && !_hotbar.Ids.Any(i => i != "dirt" && i != null && Prefabs.Get(i)?.IsDirt == true))
        {   // the bar's only dirt slot: the type used last (playtest 2, 6)
            SetTool(_lastDirt);
            _hotbar.Active = slot; _hotbar.Refresh();
            return;
        }
        Hold(p);
        if (_template?.Prefab?.Kind == PrefabKind.Mesh && _tool == Tool.Place)
        {
            _template.Material = _hotbar.Mats[slot] is { Length: > 0 } m ? m : PlacedObject.Create(p, Vector3.Zero).Material;
            if (_toolIcon != null) { _toolIcon.Mat = _hotbar.Mats[slot] ?? ""; _toolIcon.QueueRedraw(); }
        }
        _hotbar.Active = slot; _hotbar.Refresh();
    }

    void Hold(Prefab p, PlacedObject like = null)
    {
        if (_toolIcon != null) _toolIcon.Mat = null;
        if (p.Kind == PrefabKind.WaterFill)
        {
            SetTool(Tool.Water);
            _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id); _hotbar.Refresh();
            return;
        }
        if (p.IsDirt)
        {
            SetTool(p.Kind switch { PrefabKind.DirtSphere => Tool.DirtSphere, PrefabKind.DirtColumn => Tool.DirtColumn, _ => Tool.Dirt });
            _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id); _hotbar.Refresh();
            return;
        }
        _template = like?.Clone() ?? PlacedObject.Create(p, Vector3.Zero);
        if (like == null && _placeMaterial != null && p.Kind == PrefabKind.Mesh) _template.Material = _placeMaterial;
        _followYaw = null; _wheelTurned = false;
        if (like == null) { _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw; }   // 3.1: follows the view until turned
        _tool = Tool.Place;
        SetTool(Tool.Place);   // the selection holds (PO: "make selection hold when switching tools")
        _hotbar.Active = Array.IndexOf(_hotbar.Ids, p.Id);
        _hotbar.Refresh();
    }

    /// <summary>
    /// 3.1: a freshly picked piece keeps its broad side (its length, Unreal X) across the view, in 90° steps. While
    /// `_followYaw` equals the template's yaw the piece follows the camera; any other change of the yaw (the wheel, a test,
    /// a taken prefab) fixes the turn until a prefab is picked again.
    /// </summary>
    float? _followYaw;
    bool _wheelTurned;   // the held piece was turned with the wheel (not only taken with its turn from another one)
    float ViewYaw() => _camera != null ? Mathf.PosMod(Mathf.Round(Mathf.RadToDeg(-_camera.Yaw) / 90f) * 90f, 360) : 0;
    void FollowView()
    {
        if (_template == null || _followYaw is not float f) return;
        if (!Mathf.IsEqualApprox(_template.Yaw, f) || _zoopStart != null) { _followYaw = null; return; }
        _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw;
    }

    /// <summary>The turn a held piece follows: walls across the view; a tilted piece (a ramp) along it,
    /// its high end away from the camera (you look up the ramp).</summary>
    float HeldYaw(PlacedObject t)
    {
        float y = ViewYaw();
        if (_camera != null && FrontOf(t.PrefabId) is float front)
        {   // round 3, 5: the front towards you (stairs: the lowest step, so they climb away from you)
            var v = _camera.GlobalBasis.Z;   // from the aimed spot back to the camera
            return Mathf.PosMod(Mathf.Round(Mathf.RadToDeg(Mathf.Atan2(v.Z, v.X)) / 90f) * 90f - front, 360);
        }
        if (Mathf.IsZeroApprox(t.Pitch) || _camera == null) return y;
        var f = -_camera.GlobalBasis.Z;   // Godot forward; Unreal x = Godot x, Unreal y = Godot z
        foreach (float d in new[] { 90f, 270f })
        {
            var (ax, _, _) = new PlacedObject { Yaw = Mathf.PosMod(y + d, 360), Pitch = t.Pitch }.UnrealAxes();
            if (ax.X * f.X + ax.Y * f.Z > 0 == ax.Z > 0) return Mathf.PosMod(y + d, 360);   // +X rises: it points away
        }
        return y;
    }

    /// <summary>Which way a prefab's front points at turn 0 (degrees from its +X), read from the game's meshes: a couch's
    /// back rest, a toilet's tank, a screen's flat side. Null: no front, or not known.</summary>
    static float? FrontOf(string id) => id switch
    {
        "couch" or "tv" or "old_tv" or "fridge" or "snowman" => 0,
        "stairs" or "outside_chair" => 180,
        "toilet" or "radio" => 270,
        "prop_shelf_tall" or "prop_shelf_narrow" or "prop_shelf_low" or "prop_workbench" or "prop_rack" or "prop_rack_b" or "sewer_shelf"
            or "prop_water_heater" or "prop_fuse_box" => 90,
        _ => null,
    };

    // ---------------------------------------------------------------- keymap
    /// <summary>B1: the keys of what you can do right now, beside the crosshair (checked against the input code, PO
    /// round 2: some were wrong). At most five lines; Q (tools) comes last when there is room. Mouse keys: LMB / RMB / MMB /
    /// Wheel, "Hold" in front for a held button. The full list stays on F1.</summary>
    (string, string)[] ToolChips()
    {
        bool dragging = GizmoDragging || _moving;
        // aimed at one of several selected objects: the click acts on all of them (PO), and the label says so
        int nSel = _objects.Selected.Count;
        bool onSel = _tool is Tool.Delete or Tool.Duplicate or Tool.Paint && nSel > 1 && !dragging && AimedInSelection(AimPoint());
        // labels say what happens, in a few words; "Hold" = keep the button down, "X / Y / Z + Wheel" = hold one of
        // them while scrolling (one axis; the same in Move, Rotate and Scale)
        var c = _tool switch
        {
            Tool.Place when _template?.PrefabId == "ramp" => new[] { ("LMB", "place"), ("+ / -", "tilt"), ("Wheel", "turn"), ("Hold Alt", _snap ? "no snapping" : "snap"), ("RMB", "stop placing") },
            Tool.Place when _zoopStart != null => new[] { ("RMB", "cancel") },
            Tool.Place => CanZoop ? new[] { ("LMB", "place, hold: a row"), ("Wheel", "turn"), ("Hold Alt", _snap ? "no snapping" : "snap"), ("RMB", "stop placing") }
                                  : new[] { ("LMB", "place"), ("Wheel", "turn"), ("Hold Alt", _snap ? "no snapping" : "snap"), ("RMB", "stop placing") },
            Tool.Select when _selStart != null => new[] { ("Wheel", "box height") },
            Tool.Select when _objects.Selected.Count > 0 => new[] { ("LMB", "select"), ("Ctrl + LMB", "add / take out"), ("E", "settings"), ("Del", "delete") },
            Tool.Select => new[] { ("LMB", "select"), ("Hold LMB", "box select"), ("Ctrl + LMB", "add / take out"), ("E", "settings") },
            Tool.Move when dragging => new[] { ("Wheel", "closer / further"), ("Hold X / Y / Z", "only along one axis"), ("RMB", "cancel") },
            Tool.Move => new[] { ("Hold LMB", "move"), ("X / Y / Z + Wheel", "nudge"), ("E", "object settings") },
            Tool.Rotate => new[] { ("Wheel", "turn"), ("X / Y / Z + Wheel", "one axis"), ("Hold LMB", "drag a ring") },
            Tool.Scale => new[] { ("Wheel", "bigger / smaller"), ("X / Y / Z + Wheel", "one axis"), ("Hold LMB", "drag a handle"), ("Hold Ctrl", "drag one side only") },
            Tool.Delete => new[] { ("LMB", onSel ? $"delete all {nSel} selected" : "delete"), ("V", "next object here") },
            Tool.Duplicate => new[] { ("Hold LMB", onSel ? $"copy all {nSel} selected and move" : "copy and move") },
            Tool.Paint => new[] { ("LMB", onSel ? $"paint all {nSel} selected" : "paint"), ("Wheel", "next material"), ("MMB", "take its material") },
            Tool.Dirt or Tool.DirtColumn when _dragStart != null => new[] { ("Wheel", "dirt height"), ("RMB", "cancel") },
            Tool.Dirt or Tool.DirtColumn => new[] { ("Hold LMB", "draw dirt"), ("Wheel", "height"), ("R", "dirt type"), ("Del", "remove dirt") },
            Tool.DirtFill => new[] { ("LMB", "fill up to the walls"), ("Wheel", "height"), ("R", "dirt type"), ("Del", "remove dirt") },
            Tool.DirtSphere => new[] { ("Hold LMB", "paint dirt"), ("Wheel", "height"), ("+ / -", "brush size"), ("R", "dirt type") },
            Tool.DirtBlob => new[] { ("LMB", "place a blob"), ("Wheel", "height"), ("+ / -", "blob size"), ("R", "dirt type") },
            Tool.Water when _waterStart != null => new[] { ("Wheel", "depth"), ("RMB", "cancel") },
            Tool.Water => new[] { _waterPool ? ("LMB", "fill a basin") : ("Hold LMB", "draw water"), ("Wheel", "depth"), ("R", "box / pool"), ("Del", "remove water") },
            _ => System.Array.Empty<(string, string)>(),
        };
        // a selected dirt area: B switches its top (PO: on selections only)
        if (FlushKeyTool && !dragging && _selStart == null && _dragStart == null && SelectedDirtAreas().Count > 0)
            c = c.Take(1).Append(("B", "level top / follow ground")).Concat(c.Skip(1)).Take(5).ToArray();
        return c.Length < 5 && !(dragging || _zoopStart != null || _selStart != null || _dragStart != null) ? c.Append(("Hold Q", "tools")).ToArray() : c;
    }

    /// <summary>The tools where B switches a dirt area's top.</summary>
    bool FlushKeyTool => _tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale || DirtTool;
    /// <summary>What B works on: the selected dirt areas; with a dirt tool in hand the area aimed at first (the one just drawn).</summary>
    List<TerrainProxy> FlushAreas()
    {
        if (DirtTool && _dragStart == null && TerrainProxyAt(AimPoint()) is { Kind: TerrainProxy.Kinds.Area, Many: false } aimed && _dirt.Areas.Contains(aimed.AreaValue))
            return new() { SelectedDirtAreas().Find(t => SameTerrain(t, aimed)) ?? aimed };
        return SelectedDirtAreas();
    }
    List<TerrainProxy> SelectedDirtAreas() => _objects.Selected.OfType<TerrainProxy>().Where(t => t.Kind == TerrainProxy.Kinds.Area && !t.Many && _dirt.Areas.Contains(t.AreaValue)).ToList();

    /// <summary>B on selected dirt areas (PO): a flush (level) top, raise above the highest ground under it, or back to a
    /// top that follows the ground. Any that follows the ground: all become flush; else all follow again.</summary>
    void ToggleFlush()
    {
        var sel = FlushAreas();
        bool flat = sel.Any(t => !t.AreaValue.Flat);
        Remember();
        foreach (var tp in sel)
        {
            int i = _dirt.Areas.IndexOf(tp.AreaValue);
            var na = tp.AreaValue with { Flat = flat };
            _dirt.Areas[i] = na; tp.AreaValue = na; tp.AreaParts = new() { na };
        }
        Saw("flush");
        _dirt.Rebuild();
        foreach (var tp in sel) FitProxy(tp);   // the box takes the new top
        ObjectsChanged();
        ShowStatus(flat ? "Dirt: level top" : "Dirt: follows the ground");
        UpdateKeymap();
    }

    /// <summary>PO round 2: the key list sits in the bottom right corner by default (beside the crosshair it seemed to
    /// move with the cursor); Settings.KeyHints puts it beside the crosshair or hides it. Hidden while the full key list
    /// (H / F1) is open: that says the same.</summary>
    void RefreshChips()
    {
        if (_crosshair == null) return;
        _crosshair.ChipsWhere = Settings.KeyHints;
        // top left under the info panel, top right under the right column (they grow: F2, the tutorial card)
        _crosshair.TopLeftBelow = _topLeft?.GetGlobalRect().End.Y ?? 0;
        _crosshair.TopRightBelow = _rightCol?.GetGlobalRect().End.Y ?? 0;
        _crosshair.StripShown = _paintStrip?.Visible == true;
        _crosshair.HotbarRect = _hotbar != null && _hotbar.Visible ? _hotbar.GetGlobalRect() : default;
        _crosshair.Chips = Settings.KeyHints == AppSettings.KeyHintsOff || !_keymapHidden ? System.Array.Empty<(string, string)>()
                         : (HandleChips() ?? ToolChips()).Select(c => (Keys.Say(c.Item1), c.Item2)).ToArray();
    }

    /// <summary>On a gizmo handle (or dragging one): what that handle does first, then the tool's other keys (PO: the
    /// list must not vanish on a handle). Null when no handle is aimed at.</summary>
    (string, string)[] HandleChips()
    {
        (string, string)? line = null; (string, string)[] extra = System.Array.Empty<(string, string)>();
        if (_goalHot || _goalDrag) line = ("Hold LMB", "target water depth");
        else if (_hotHandle >= 0 && GaugePiece is TerrainProxy gt) line = ("Hold LMB", gt.Kind == TerrainProxy.Kinds.Water ? "water level" : "dirt height");
        else if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle && (_tool == Tool.Scale || _handles[_hotHandle].Axis < 3))
        {   // (Scale's all-sides handle, axis 3, stays one frame after a switch to Move / Rotate: "XYZ"[3] threw every frame)
            int a = _handles[_hotHandle].Axis;
            line = _tool switch
            {
                Tool.Move => ("Hold LMB", $"move along {"XYZ"[a]}"),
                Tool.Rotate => ("Hold LMB", $"turn about {"ZYX"[a]}"),
                _ => ("Hold LMB", a == 3 ? "resize all sides" : $"resize {new[] { "width", "depth", "height" }[a]}"),
            };
            if (_tool == Tool.Scale && a != 3) extra = new[] { ("Hold Ctrl", "one side only") };
        }
        if (line == null) return null;
        var list = new List<(string, string)> { line.Value };
        list.AddRange(extra);
        if (!GizmoDragging && !_goalDrag)   // while dragging: only what the drag can do
            list.AddRange(ToolChips().Where(c => !c.Item1.Contains("LMB") && !list.Any(l => l.Item1 == c.Item1)));
        return list.Take(5).ToArray();
    }

    const string DirtTypes = "type: area / fill / brush / block / blob";

    void UpdateKeymap()
    {
        RefreshChips();
        if (_keymap == null) return;
        if (_keymapHidden) { _keymap.Show("F1  keys", System.Array.Empty<(string, string)>(), null); return; }
        // the tool's own keys first, then a few lines for everything else (the list must fit a 768 px high screen)
        var keys = new List<(string, string)>();
        switch (_tool)
        {
            case Tool.Place:
                keys.Add(("Left click", CanZoop ? "place  (hold and pull: a row)" : "place"));
                if (_template?.PrefabId == "ramp") keys.Add(("+ / -", $"tilt 5° (now {_template.Pitch:0}°)"));
                keys.Add(("Wheel", _followYaw != null ? $"turn {AngleStep:0.#}° (fixes the turn; until then it faces you)" : $"turn {AngleStep:0}°"));
                keys.Add(("Right click", "stop placing"));
                break;
            case Tool.Move:
                keys.Add(("Left (drag a ball)", "move along its axis")); keys.Add(("Left (hold)", "drag where you grabbed it"));
                keys.Add(("Aim (dragging)", "it stands on what you aim at")); keys.Add(("Wheel (while dragging)", "hold it in the air: further / closer")); keys.Add(("X / Y / Z (hold) + wheel", "nudge along that axis")); keys.Add(("X / Y / Z (hold, dragging)", "only along that axis (Z: up / down)"));
                if (SelectedPool != null) keys.Add(("Drag the gauge", "water level of the selected pool"));
                break;
            case Tool.Rotate: keys.Add(("Left (drag ring)", "turn")); keys.Add(("Wheel", $"turn {AngleStep:0}°")); keys.Add(("X / Y / Z (hold) + wheel", "turn about that axis")); break;
            case Tool.Scale: keys.Add(("Left (drag handle)", "resize")); keys.Add(("Ctrl + drag", "stretch: the other side stays")); keys.Add(("Wheel", "bigger / smaller")); keys.Add(("X / Y / Z (hold) + wheel", "only width / depth / height")); break;
            case Tool.Delete: keys.Add(("Left click", "delete what you aim at (object, dirt, water); on a selected one, the whole selection")); break;
            case Tool.Duplicate: keys.Add(("Left (hold)", "copy what you aim at and move the copy; on a selected one, the whole selection")); break;
            case Tool.Paint: keys.Add(("Wheel", $"material: {Prefabs.Materials[_paintIndex].Name}")); keys.Add(("Left click", "paint")); keys.Add(("Middle click", "copy a material")); break;
            case Tool.Dirt: keys.Add(("Left (hold)", "sweep dirt")); keys.Add(("Wheel", "height, 0.5 m steps (also while sweeping)")); keys.Add(("+ / -", "height, 0.1 m steps")); keys.Add(("R", DirtTypes)); keys.Add(("Del", "remove the aimed dirt")); break;
            case Tool.DirtFill: keys.Add(("Left click", "fill with dirt up to the walls and a little under them")); keys.Add(("Wheel", "height, 0.5 m steps")); keys.Add(("+ / -", "height, 0.1 m steps")); keys.Add(("R", DirtTypes)); keys.Add(("Del", "remove the aimed dirt")); break;
            case Tool.DirtBlob: keys.Add(("Left click", "place a blob")); keys.Add(("Wheel", $"how far it sticks out: {BallHigh / 100:0.0} m")); keys.Add(("+ / -", $"size {_sphereRadius * 0.6:0.0} m wide")); keys.Add(("R", DirtTypes)); keys.Add(("Del", "remove the aimed dirt")); break;
            case Tool.DirtSphere: keys.Add(("Left (hold)", "paint dirt where you aim (builds up)")); keys.Add(("Wheel", $"how high it builds: {BallHigh / 100:0.0} m")); keys.Add(("+ / -", $"size {_sphereRadius * 0.6:0.0} m wide")); keys.Add(("R", DirtTypes)); keys.Add(("Del", "remove the aimed dirt")); break;
            case Tool.DirtColumn: keys.Add(("Left (hold)", "sweep a block: straight sides, digs away quickly")); keys.Add(("Wheel", "height, 0.5 m steps (also while sweeping)")); keys.Add(("+ / -", "height, 0.1 m steps")); keys.Add(("R", DirtTypes)); keys.Add(("Del", "remove the aimed dirt")); break;
            case Tool.Water:
                if (_waterPool) { keys.Add(("Left click", "Pool: fill the basin around this point")); keys.Add(("Pool needs", $"walls or higher ground all round, at most {PoolCap * 0.0225:#,0} m² (the map edge is no wall)")); }
                if (_waterPool && SelectedPool != null) { keys.Add(("Drag the gauge", "water level of the selected pool")); }
                else if (!_waterPool) keys.Add(("Left (hold)", "Box: drag a rectangle"));
                keys.Add(("Wheel, + / -", $"depth {_waterDepth:0} cm")); keys.Add(("R", "type: box / pool")); keys.Add(("E on water", "its exact depth")); keys.Add(("Del", "remove the aimed water")); keys.Add(("Middle click", "take its depth")); break;
            default: keys.Add(("Left click", "select")); keys.Add(("Ctrl + click", "add to the selection / take out")); keys.Add(("Double click", "the connected pieces of its kind")); keys.Add(("Left (hold)", "sweep a box: selects all inside (Ctrl: adds)")); keys.Add(("Wheel (sweeping)", "box height")); break;
        }
        if (_tool != Tool.Place) keys.Add(("Right click", _tool == Tool.Select ? "clear the selection; while dragging: cancel" : "put the tool away; while dragging: cancel"));
        if (_tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale or Tool.Paint or Tool.Delete or Tool.Duplicate)
            keys.Add(("V", "pieces at one spot (objects, then dirt / water): aim at the next one"));
        if (_tool is not (Tool.Paint or Tool.Water)) keys.Add(("Middle click", "take that prefab"));
        // short by default (the tool's own keys): it covered the needs bar and half a 1280 px screen. F1: everything.
        if (!_keymapFull) { _keymap.Show("Keys", keys, "F1: all keys   ·   E: settings of the aimed object"); return; }
        keys.Add(("", ""));
        keys.Add(("Q (hold)", "tools"));
        keys.Add(("E", "settings of the object you aim at"));
        if (FlushKeyTool && (DirtTool || SelectedDirtAreas().Count > 0)) keys.Add(("B", DirtTool ? "aimed dirt area: level top / follow the ground" : "selected dirt area: level top / follow the ground"));
        keys.Add(("Tab / 1-9", "prefabs / hotbar"));
        keys.Add(("G / hold Alt", $"snap {(_snap ? "off" : "on")} / only while held (placing)"));
        keys.Add(("W A S D, Space / Shift", _camera?.Walking == true ? "walk, jump / run   (F: fly)" : "fly (speeds up), up / down   (F: walk)"));
        keys.Add(("Ctrl+Z / Ctrl+Y", "undo / redo"));
        keys.Add(("Ctrl+S", "save"));
        keys.Add(("Ctrl + wheel", "scroll through the hotbar"));
        keys.Add(("Del", "delete what you aim at, or the selection when you aim at it or at nothing"));
        keys.Add(("Alt+H", "show hidden objects again"));
        keys.Add(("Esc", "menu"));
        keys.Add(("F3", $"grid dots in every tool {(_spikesToggled ? "off" : "on")} (dirt 30 cm, water 15 cm; always on with those tools)"));
        keys.Add(("F5 / F11", "play in DrainSim / full screen"));
        keys.Add(("H", "this list on / off"));
        keys.Add(("F2", $"expert view {(_expert ? "off" : "on")}: dirt numbers, positions, folder, box markers, FPS"));
        _keymap.Show($"All keys   ·   snap {(_snap ? "on" : "off")}", keys, "F1: close", small: true);
    }

    // ---------------------------------------------------------------- input
    /// <summary>Keys that must work even while a text field has focus or before the GUI sees them (wheel, Tab).</summary>
    public override void _Input(InputEvent raw)
    {
        if (_escMenu.Visible || FinishOpen || MapSettingsOpen || PageOpen) return;
        var e = Keys.In(raw, TypingInField());
        EarlyInput(e);
        // a key for a mouse button or the other way round: Godot only knows the real one, so the rest of the way is gone here
        if (ReferenceEquals(raw, e) || GetViewport().IsInputHandled() || raw is InputEventKey == e is InputEventKey) return;
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F11 }) { _app._Input(e); return; }
        if (e is InputEventKey) _camera.TakeInput(e);
        TakeInput(e, null);
        GetViewport().SetInputAsHandled();
    }

    void EarlyInput(InputEvent e)
    {
        // Enter / Esc leave a text field in the properties panel, so flying and the tool keys work again at once
        // (Enter is applied by the field first; Esc only leaves it and does not open the Esc menu)
        if (e is InputEventKey { Pressed: true, Echo: false } fk && TypingInField() && !_menu.Visible && GetViewport().GuiGetFocusOwner() is Control field)
        {
            if (fk.Keycode is Key.Enter or Key.KpEnter) Callable.From(field.ReleaseFocus).CallDeferred();
            else if (fk.Keycode == Key.Escape) { field.ReleaseFocus(); GetViewport().SetInputAsHandled(); return; }
        }
        if (_goalDrag)
        {
            if (e is InputEventMouseMotion gd) { FeedGoalDrag(gd.Relative); GetViewport().SetInputAsHandled(); return; }
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) { EndGoalDrag(); GetViewport().SetInputAsHandled(); return; }
        }
        if (GizmoDragging)
        {
            if (e is InputEventMouseMotion gm) { FeedGizmoDrag(gm.Relative); GetViewport().SetInputAsHandled(); return; }
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) { EndGizmoDrag(); GetViewport().SetInputAsHandled(); return; }
        }
        if (e is InputEventKey { Echo: false } k)
        {
            // letters belong to a text field (Q/G opened the toolbelt while typing); but Tab and Esc still close the prefab
            // menu, whose search box has the keyboard (the menu got stuck)
            if (TypingInField() && !_menu.Visible) return;
            if (k.Keycode == Key.Tab && k.Pressed && !k.AltPressed && !Input.IsKeyPressed(Key.Alt)) { if (_menu.Visible) CloseMenu(); else OpenMenu(); GetViewport().SetInputAsHandled(); return; }
            if (_menu.Visible)
            {
                if (k.Pressed && k.Keycode == Key.Escape) { CloseMenu(); GetViewport().SetInputAsHandled(); }
                return;   // typing in the search box
            }
            if (k.Keycode == Key.E && !k.CtrlPressed && k.Pressed && OpenRing == null) { OpenObjectSettings(); GetViewport().SetInputAsHandled(); }
            else if (k.Keycode == Key.Q && !k.CtrlPressed)
            {
                // the ring is open while Q is held; letting go picks the slot the cursor points at
                // (none in the middle circle). A click picks too. While a mouse button is held (zoop, move, a water box) it waits.
                // X11 (also Godot's Game tab) can send a release and a new press while a held key repeats: a release only
                // counts when no press follows within WheelReleaseMs (checked in WatchWheelRelease)
                var ring = _wheel;
                var open = OpenRing;
                if (k.Pressed && open == ring) _wheelReleaseMs = null;   // a repeat pair: still held
                else if (k.Pressed && open == null && !AnyMouseButtonHeld()) { ring.Open(); _wheelReleaseMs = null; _camera.InputEnabled = false; }
                else if (!k.Pressed && open == ring) _wheelReleaseMs = Time.GetTicksMsec();
                GetViewport().SetInputAsHandled();
            }
            else if (k.Pressed && k.Keycode == Key.Escape && OpenRing != null) { CloseWheel(apply: false); GetViewport().SetInputAsHandled(); }
        }
        else if (e is InputEventMouseMotion mm && OpenRing is ToolWheel fed)
        {
            fed.Feed(mm.Relative);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton { Pressed: true } wb && OpenRing != null)
        {
            if (wb.ButtonIndex == MouseButton.Left) CloseWheel(apply: true);
            else if (wb.ButtonIndex == MouseButton.Right) CloseWheel(apply: false);
            GetViewport().SetInputAsHandled();
        }
        // while the mouse is captured for looking, its clicks belong to the view: the tools get them before any panel can.
        // The hidden pointer keeps a screen position of its own, and a panel under it would otherwise take the click.
        else if (e is InputEventMouseButton && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            TakeInput(e, null);
            GetViewport().SetInputAsHandled();
        }
    }

    ulong? _wheelReleaseMs;
    const ulong WheelReleaseMs = 60;

    /// <summary>Each frame: Q was let go (and not pressed again right after) -> pick what is highlighted.</summary>
    void WatchWheelRelease()
    {
        if (_wheelReleaseMs is not ulong at || OpenRing == null) { _wheelReleaseMs = null; return; }
        if (Time.GetTicksMsec() - at < WheelReleaseMs) return;
        _wheelReleaseMs = null;
        CloseWheel(apply: true);
    }

    bool AnyMouseButtonHeld() => _test.LeftHeld ?? (Keys.Held(Act.Use) || Keys.Held(Act.Cancel) || Keys.Held(Act.Take));

    /// <summary>A text or number field has the keyboard: no tool keys, no flying.</summary>
    bool TypingInField() => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit or SpinBox;

    Ui.PaksPanel _paksPanel;

    /// <summary>The pak library page over the prefab menu; on closing, models of changed paks are drawn again.</summary>
    void OpenPaks()
    {
        if (IsInstanceValid(_paksPanel)) return;
        _paksPanel = new Ui.PaksPanel(Settings.GameValid ? Settings.Game.WorkshopDir : null, MissingPaks(), Settings.PakDirs());
        int edits = Paks.PakLibrary.Edits;
        _paksPanel.Closed += () =>
        {
            if (Paks.PakLibrary.Edits == edits) return;   // only looked: nothing to load again
            Paks.PakLibrary.ClearMeshes(); _objects.Rebuild(); _menu.Refresh(); _hotbar.Refresh(); UpdateProps();
        };
        if (_menu.Visible) _menu.AddChild(_paksPanel); else { _camera.InputEnabled = false; _paksPanel.TreeExited += () => { if (IsInsideTree() && !ToolMenusOpen) _camera.InputEnabled = true; }; _ui.AddChild(_paksPanel); }   // (also from the question when a level opens)
    }

    void OpenMenu() { _camera.StopLooking(); _camera.InputEnabled = false; _menu.Open(); }
    void CloseMenu() { _menu.Close(); _camera.InputEnabled = true; }

    PanelContainer _markerLegend;

    /// <summary>F2: the box markers (ObjectLayer.BoxMarkers) and their colour legend, in the right column.</summary>
    Label _fpsLabel;

    /// <summary>Finding 8: the expert view (F2): the numbers a player does not need (dirt counts, the aim and the
    /// selection in metres, the project folder) plus the box markers and the frame rate. Off by default, not saved.</summary>
    bool _expert;

    void ApplyExpertView()
    {
        foreach (var c in new Control[] { _folderLabel, _dirtSep, _dirtHead, _dirtLabel, _posBubble }) if (c != null) c.Visible = _expert;
        if (_keymap != null && ObjectLayer.BoxMarkers != _expert) ToggleBoxMarkers();
    }

    void ToggleBoxMarkers()
    {
        ObjectLayer.BoxMarkers = !ObjectLayer.BoxMarkers;
        _objects.Rebuild();
        if (_markerLegend == null)
        {
            _markerLegend = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            _markerLegend.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
            var box = new VBoxContainer();
            box.AddChild(new Label { Text = Keys.Say("Box markers (F2)") });
            foreach (var (name, color) in ObjectLayer.MarkerLegend)
            {
                var row = new HBoxContainer();
                row.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(18, 18) });
                row.AddChild(new Label { Text = name });
                box.AddChild(row);
            }
            _markerLegend.AddChild(box);
            _rightCol.AddChild(_markerLegend);   // round 3, 44: on the left it hid the key hints and the hotbar's first slots
        }
        _markerLegend.Visible = ObjectLayer.BoxMarkers;
        UpdateFpsLabel();
        UpdateKeymap();
        ShowStatus(ObjectLayer.BoxMarkers ? "Expert view on: folder, dirt numbers, positions, box markers, FPS   (F2)" : "Expert view off   (F2)");
    }

    void UpdateFpsLabel()
    {
        bool show = ObjectLayer.BoxMarkers || Settings.ShowFps;
        if (_fpsLabel == null && show)
        {   // the frame rate, top middle (F2 together with the box markers)
            _fpsLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
            _fpsLabel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
            _fpsLabel.Position = new Vector2(-60, 12); _fpsLabel.CustomMinimumSize = new Vector2(120, 0);
            _fpsLabel.AddThemeFontSizeOverride("font_size", 20);
            _fpsLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
            _fpsLabel.AddThemeConstantOverride("outline_size", 6);
            _hud.AddChild(_fpsLabel);
        }
        if (_fpsLabel != null) _fpsLabel.Visible = show;
    }

    void ToggleSnap()
    {
        _snap = !_snap;
        ShowStatus(_snap ? $"Snap on: 15 cm water grid, {Settings.TurnStep:0.#}° steps, edge snapping   (G)" : "Snap off   (G)");
        UpdateKeymap();
    }

    void CloseWheel(bool apply)
    {
        var ring = OpenRing;
        if (ring == null) return;
        int pick = ring.Hovered;
        _wheelReleaseMs = null;
        ring.Visible = false;
        _camera.InputEnabled = true;
        if (!apply || pick < 0) return;
        // the selection holds from tool to tool (PO round 2; it was cleared here); the hover glow starts clean
        _objects.SetHover(null);
        UpdateProps();
        switch (WheelTools[pick])
        {
            case "Select": SetTool(Tool.Select); break;
            case "Move": SetTool(Tool.Move); break;
            case "Rotate": SetTool(Tool.Rotate); break;
            case "Scale": SetTool(Tool.Scale); break;
            case "Paint": SetTool(Tool.Paint); break;
            case "Dirt": SetTool(_lastDirt); break;   // the type used last
            case "Water": SetTool(Tool.Water); break;
            case "Duplicate": SetTool(Tool.Duplicate); break;
            case "Delete": SetTool(Tool.Delete); break;
        }
        ShowStatus("");   // the tool is named in the panel; "Delete tool" stayed there long after
    }

    /// <summary>Tool keys and clicks (called from _UnhandledInput). True when handled.</summary>
    bool HandleToolInput(InputEvent e)
    {
        if (ToolMenusOpen) return false;
        if (e is InputEventKey { Pressed: true, Echo: false } ok && OnboardingKey(ok)) return true;   // Enter: the tutorial's next step
        if (e is InputEventKey { Pressed: true, Echo: false } k && ToolKey(k)) return true;
        return e is InputEventMouseButton mb && ToolClick(mb);
    }

    /// <summary>A key pressed with a tool: hotbar slots, view toggles, each tool's own keys, Delete.</summary>
    bool ToolKey(InputEventKey k)
    {
        if (k.Keycode is >= Key.Key1 and <= Key.Key9 or >= Key.Kp1 and <= Key.Kp9 && !k.CtrlPressed)
        {
            int slot = k.Keycode >= Key.Kp1 ? (int)(k.Keycode - Key.Kp1) : (int)(k.Keycode - Key.Key1);   // number row or number block
            HoldSlot(slot);
            return true;
        }
        if (k.Keycode == Key.H && k.AltPressed) { ShowOrUnlockAll(true); return true; }   // Alt+H: show every hidden object
        if (k.Keycode == Key.H && !k.CtrlPressed) { _keymapHidden = !_keymapHidden; _keymapFull = false; UpdateKeymap(); return true; }
        if (k.Keycode == Key.G && !k.CtrlPressed) { ToggleSnap(); return true; }
        if (k.Keycode == Key.V && !k.CtrlPressed) { _onbSawV = true; CycleAimedObject(); return true; }   // feature 8: the next object at this spot
        if (k.Keycode == Key.F2) { _expert = !_expert; ApplyExpertView(); UpdateKeymap(); return true; }
        if (k.Keycode == Key.F3) { ToggleSpikes(); return true; }
        if (k.Keycode == Key.F5) { TestInGame(); return true; }   // round 2, finding 5: Play in DrainSim
        if (k.Keycode == Key.F1)
        {   // closed -> the tool's keys -> all keys -> closed
            if (_keymapHidden) { _keymapHidden = false; _keymapFull = false; }
            else if (!_keymapFull) { _keymapFull = true; Saw("allkeys"); }
            else { _keymapHidden = true; _keymapFull = false; }
            UpdateKeymap(); return true;
        }
        if (FlushKeyTool && k.Keycode == Key.B && !k.CtrlPressed)
        {
            if (_dragStart != null) return true;
            if (FlushAreas().Count > 0) { ToggleFlush(); return true; }
            if (DirtTool) { ShowStatus("B makes the top of a dirt area level: aim at one from Area, Block or Fill."); return true; }
        }
        if (_tool == Tool.Place && _template?.PrefabId == "ramp" && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
        {   // the ramp's tilt (the wheel turns it, like a wall)
            _template.Pitch = Mathf.Clamp(_template.Pitch + (k.Keycode is Key.Minus or Key.KpSubtract ? -5 : 5), 0, 45);
            if (_followYaw != null) { _template.Yaw = HeldYaw(_template); _followYaw = _template.Yaw; }
            Saw("tilt");
            ShowStatus($"Ramp tilt {_template.Pitch:0}°");
            UpdateKeymap();
            return true;
        }
        if (_tool == Tool.Water && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
        {   // the water depth (the wheel switches Box / Pool)
            WaterDepthStep(k.Keycode is Key.Minus or Key.KpSubtract ? -1 : 1);
            return true;
        }
        if (_tool is Tool.DirtSphere or Tool.DirtBlob && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
        {   // the brush size (the wheel switches the dirt mode)
            int d = k.Keycode is Key.Minus or Key.KpSubtract ? -1 : 1;
            BrushSizeStep(d);   // a tap: one step
            _sizeKey = k.Keycode; _sizeDir = d; _sizeHeldMs = Time.GetTicksMsec();
            return true;
        }
        if (DirtTool && k.Keycode is Key.Plus or Key.KpAdd or Key.Equal or Key.Minus or Key.KpSubtract)
        {   // area, block, fill: the height in 10 cm steps (the wheel: 50 cm)
            DirtHeightStep(k.Keycode is Key.Minus or Key.KpSubtract ? -1 : 1, 10);
            return true;
        }
        if (k.Keycode == Key.R && !k.CtrlPressed && (DirtTool || _tool == Tool.Water)) { NextType(); return true; }
        if (k.Keycode == Key.Delete && _tool == Tool.Water && AimedWater(AimPoint()) != null) { RemoveWaterAt(AimPoint()); return true; }
        if (k.Keycode == Key.Delete) { DeleteKey(); return true; }
        return false;
    }

    /// <summary>A mouse button with a tool: the wheel, ends of drags, then each tool's press.</summary>
    bool ToolClick(InputEventMouseButton mb)
    {
        var at = PointerPosition(mb.Position);
        if (mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && (_tool == Tool.Place || !Keys.Held(Act.Free)))   // (Place: Alt = no snapping, the wheel still turns)
        {
            int wd = mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            // Ctrl + wheel scrolls the hotbar (only that); the plain wheel belongs to the tool
            if (mb.CtrlPressed && _selStart == null) ScrollHotbar(-wd);   // (Ctrl + sweep adds a box: the wheel sets its height)
            else if (WheelUsedByTool()) OnWheel(wd);
            return true;
        }
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _pendingGrabMs != 0)
        {
            _pendingGrabMs = 0;
            if (_tool == Tool.Duplicate) ShowStatus("Hold left and drag to pull a copy off it.");
            return true;
        }
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _moving) { EndMove(); return true; }
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _zoopStart != null) { EndZoop(); return true; }
        if (mb.ButtonIndex == MouseButton.Left && _tool == Tool.Water) return WaterToolClick(mb, at);
        if (!mb.Pressed && mb.ButtonIndex == MouseButton.Left && _selStart != null) { EndSelectBox(at, mb.CtrlPressed); return true; }
        if (!mb.Pressed) return false;
        switch (mb.ButtonIndex)
        {
            case MouseButton.Right: StepBack(); return true;   // round 3, 40: one step back, in every tool
            case MouseButton.Middle:
                if (_tool == Tool.Paint) { PickPaint(at); return true; }
                if (_tool == Tool.Water)
                {
                    if (AimedWater(at) is { } wb)
                    { _waterDepth = Math.Clamp(Math.Round((wb.Body.Level - _water.LowestGround(wb.Body)) / 10) * 10, 10, Formats.GameUnits.MaxTopZ - Formats.GameUnits.Z0); UpdateKeymap(); ShowStatus($"Depth {_waterDepth:0} cm (taken from that water)."); }
                    return true;
                }
                if (PickObject(at) is PlacedObject src && src.Prefab != null) { _onbSawMiddle = true; Hold(src.Prefab, src); }
                return true;
            case MouseButton.Left:
                if (StartGoalDrag()) return true;
                if (!(mb.CtrlPressed && (_tool is Tool.Move or Tool.Rotate)) && StartGizmoDrag()) return true;   // Ctrl+click picks the piece behind the arrows (Scale: Ctrl stretches)
                switch (_tool)
                {
                    case Tool.Place when CanZoop: StartZoop(); return true;
                    case Tool.Place: PlaceHeld(); return true;
                    case Tool.Paint: PaintAt(at); return true;
                    case Tool.Delete: DeleteAt(at); return true;
                    case Tool.Duplicate:   // a short hold pulls the copy off (three quick clicks left three copies on one spot)
                        if (PickObject(at) == null && TerrainProxyAt(at) == null) { ShowStatus("Aim at an object to copy it."); return true; }
                        _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at;
                        return true;
                    case Tool.DirtSphere: PlaceDirtSphere(); return true;
                    case Tool.DirtBlob: PlaceBlob(); return true;
                    case Tool.DirtFill: FillDirt(at); return true;
                    case Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale when mb.DoubleClick && !mb.CtrlPressed && PickObject(at) != null:
                        SelectAt(at, false, same: true); AnchorGizmo(at); return true;   // round 3, 13: all of the same kind
                    case Tool.Move when mb.CtrlPressed: SelectAt(at, add: true); AnchorGizmo(at); return true;
                    case Tool.Move:   // the grab starts after a short hold: a quick press on an arrow (over the object) is not a grab
                        if (PickObject(at) == null && TerrainProxyAt(at) != null)
                        {   // dirt / water: its arrows, and held it is grabbed (a pool only has its level)
                            if (!AimedInSelection(at)) SelectAt(at, false);
                            AnchorGizmo(at);
                            if (SelectedPool == null) { _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at; }
                            return true;
                        }
                        if (PickObject(at) is PlacedObject mo)
                        {   // selected at once (its arrows show); held, it is grabbed
                            if (Misclick(at, false)) return true;
                            if (!_objects.Selected.Contains(mo)) SelectAt(at, false);
                            AnchorGizmo(at);
                            _pendingGrabMs = Time.GetTicksMsec(); _pendingGrabAt = at;
                        }
                        return true;
                    case Tool.Select: StartSelectBox(at); return true;
                    case Tool.Rotate: case Tool.Scale:   // a click on a selected piece keeps the whole selection (it lost all but that one)
                        if (mb.CtrlPressed || !AimedInSelection(at)) SelectAt(at, add: mb.CtrlPressed); else _lookSelected = null;
                        AnchorGizmo(at); return true;
                }
                break;
        }
        return false;
    }

    bool WheelUsedByTool() => _tool == Tool.Select && _selStart != null || _tool is Tool.Place or Tool.Rotate or Tool.Scale or Tool.Water or Tool.Paint || DirtTool || _moving
                              || _tool == Tool.Move && AxisKeyHeld;

    /// <summary>X / Y / Z held (the key's label, so Z is Z on a German keyboard too): one axis, the same in Move, Rotate
    /// and Scale: with the wheel Move nudges along it, Rotate turns about it, Scale sizes along it; while a Move drag
    /// runs it keeps the drag on that axis.</summary>
    static bool AxisKeyHeld => Keys.Held(Act.AxisX) || Keys.Held(Act.AxisY) || Keys.Held(Act.AxisZ);

    static readonly Tool[] DirtModes = { Tool.Dirt, Tool.DirtFill, Tool.DirtSphere, Tool.DirtColumn, Tool.DirtBlob };
    static string DirtModeName(Tool t) => t switch { Tool.DirtSphere => "Brush", Tool.DirtColumn => "Block", Tool.DirtBlob => "Blob", Tool.DirtFill => "Fill", _ => "Area" };
    /// <summary>Any of the dirt types.</summary>
    bool DirtTool => _tool is Tool.Dirt or Tool.DirtFill or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob;

    /// <summary>R (round 3, 43): the next type of the dirt tool (area, fill, brush, block, blob) or of the water tool (box, pool).</summary>
    void NextType()
    {
        if (_dragStart.HasValue || _sphereStroke || _waterStart.HasValue) return;   // not in the middle of a sweep
        _onbSawType = true;
        if (_tool == Tool.Water)
        {
            _waterPool = !_waterPool; _fillPreviewAt = null;
            UpdateKeymap(); UpdatePaintStrip();
            ShowStatus(_waterPool ? "Water: Pool (click a point: fills to the walls around it)" : "Water: Box (drag a rectangle)");
            return;
        }
        SetTool(DirtModes[(Array.IndexOf(DirtModes, _tool) + 1) % DirtModes.Length]);
        ShowStatus($"Dirt: {DirtModeName(_tool)}");
    }

    void BrushSizeStep(int dir)
    {
        _sphereRadius = Math.Clamp(Math.Round(_sphereRadius) + dir, 2, 30);
        ShowStatus($"Brush size {_sphereRadius * 0.6:0.0} m wide");
        UpdateKeymap(); UpdatePaintStrip();
    }

    /// <summary>How far the brush (0) or the blob (1) sticks out of the aimed surface (uu; NaN: not set, half of the ball or
    /// nearly all of it). The wheel sets it, + / - the size (playtest 1).</summary>
    readonly double[] _ballHigh = { double.NaN, double.NaN };
    double BallHigh
    {
        get
        {
            double r = _sphereRadius * V; int i = _tool == Tool.DirtBlob ? 1 : 0;
            return Math.Clamp(double.IsNaN(_ballHigh[i]) ? r * (i == 1 ? 1.9 : 1) : _ballHigh[i], 10, r * 1.9);
        }
    }
    void BallHeightStep(int dir)
    {
        double max = _sphereRadius * V * 1.9, h = BallHigh;
        h = dir > 0 ? Math.Floor(h / 10 + 1.001) * 10 : Math.Ceiling(h / 10 - 1.001) * 10;
        _ballHigh[_tool == Tool.DirtBlob ? 1 : 0] = Math.Clamp(h, 10, max);
        ShowStatus(h > max ? $"{max / 100:0.0} m is this size's full height: + makes it bigger." : $"{(_tool == Tool.DirtBlob ? "Blob" : "Brush")} height {BallHigh / 100:0.0} m");
        UpdateKeymap(); UpdatePaintStrip();
    }

    /// <summary>The height set with the wheel (uu, NaN: not set, then the aim sets it as before) for the next dirt areas,
    /// blocks and fills. The wheel goes to the next half metre, + / - by 10 cm; while sweeping it changes the sweep too.</summary>
    double _dirtSetRaise = double.NaN;
    void DirtHeightStep(int dir, double step)
    {
        double h = !double.IsNaN(_dirtSetRaise) ? _dirtSetRaise : _dragStart.HasValue && _sweptDirt is DirtAreas.Area sa ? _dirt.RaiseOf(sa) - _sweepUnder : _dirt.RaiseUu;
        h = dir > 0 ? Math.Floor(h / step + 1.001) * step : Math.Ceiling(h / step - 1.001) * step;
        _dirtSetRaise = _dirtWheelRaise = Math.Clamp(h, 10, 2000);
        UpdateCrosshair();
        UpdateKeymap(); UpdatePaintStrip();
        ShowStatus($"Dirt height {_dirtSetRaise / 100:0.0} m");
    }

    /// <summary>Take the next (dir 1) or previous (-1) filled hotbar slot in hand.</summary>
    void ScrollHotbar(int dir)
    {
        int start = _hotbar.Active >= 0 ? _hotbar.Active : dir > 0 ? -1 : 9;
        for (int i = 1; i <= 9; i++)
        {
            int slot = Mathf.PosMod(start + dir * i, 9);
            if (Prefabs.Get(_hotbar.Ids[slot] ?? "") is Prefab p)
            {
                HoldSlot(slot);
                return;
            }
        }
    }

    ulong _turnedMs, _scaledMs;   // when the wheel turned / resized something last
    bool JustScaled => _scaledMs != 0 && Time.GetTicksMsec() - _scaledMs < 2500;
    float _turnSum; int _turnAxis; HashSet<PlacedObject> _turnOf;   // the wheel's steps on the same pieces, added up

    void CountTurn(List<PlacedObject> what, int axis, float deg)
    {
        if (_turnOf == null || _turnAxis != axis || !_turnOf.SetEquals(what)) { _turnOf = what.ToHashSet(); _turnAxis = axis; _turnSum = 0; }
        _turnSum += deg; _turnedMs = Time.GetTicksMsec();
    }
    string TurnedText => $"{_turnSum:+0.#;-0.#;0}°";

    /// <summary>The size of what is selected: one piece's own, several pieces' together.</summary>
    string SizeText()
    {
        var sel = _objects.Selected.ToList();
        if (sel.Count == 0) return "";
        Vector3 s = sel[0].Size;
        if (sel.Count > 1)
            for (int k = 0; k < 3; k++)
            {
                var n = k == 0 ? new Vector3(1, 0, 0) : k == 1 ? new Vector3(0, 1, 0) : new Vector3(0, 0, 1);
                s[k] = sel.Max(o => Centre(o).Dot(n) + HalfExtentAlong(o, n)) - sel.Min(o => Centre(o).Dot(n) - HalfExtentAlong(o, n));
            }
        return $"{s.X / 100:0.00} × {s.Y / 100:0.00} m, {s.Z / 100:0.00} m high";
    }

    /// <summary>How far a carried piece is from where it was (a copy: from its original).</summary>
    string CarriedText()
    {
        if (_movePrimary == null || _moveStart == null || !_moveStart.TryGetValue(_movePrimary, out var from)) return "";
        var d = _movePrimary.Position - (_copyOf ?? from);
        float flat = new Vector2(d.X, d.Y).Length() / 100;
        return $"{flat:0.00} m{(Mathf.Abs(d.Z) > 1 ? $", {d.Z / 100:+0.00;-0.00} m up" : "")}";
    }
    bool JustTurned => _turnedMs != 0 && Time.GetTicksMsec() - _turnedMs < 2500;
    /// <summary>A piece's turn in degrees, and its tilt when it has one (playtest 3).</summary>
    static string AngleText(PlacedObject o)
    {
        static string D(float a) => $"{Mathf.PosMod(Mathf.Round(a * 10) / 10, 360):0.#}°";
        string tilt = Mathf.Abs(Wrap(o.Pitch)) > 0.05f || Mathf.Abs(Wrap(o.Roll)) > 0.05f ? $"   ·   tilted {Wrap(o.Pitch):0.#}° / {Wrap(o.Roll):0.#}°" : "";
        return $"Turned {D(o.Yaw)}{tilt}";
    }

    void OnWheel(int dir)
    {
        bool ax = Keys.Held(Act.AxisX), ay = Keys.Held(Act.AxisY), az = Keys.Held(Act.AxisZ);
        if (_moving) { Saw("carry"); HoldByWheel(dir); return; }   // push away / pull closer
        if (_tool == Tool.Place && _template != null)
        {
            if (_zoopStart != null) return;   // a row keeps the turn it began with
            _template.Yaw = Mathf.PosMod(_template.Yaw + SnapTurn(_template, 0, 0, dir), 360);
            _wheelTurned = true;
            if (_followYaw != null) { _followYaw = null; UpdateKeymap(); }   // 3.1: the wheel fixes the turn
            _turnedMs = Time.GetTicksMsec();
            return;
        }
        if (_tool == Tool.Select && _selStart != null)
        {   // sweeping a select box: the wheel sets its height
            _selHeight = Mathf.Clamp(_selHeight + dir * 0.5f, 0.5f, 50);
            ShowStatus($"Box height {_selHeight:0.0} m (wheel)");
            return;
        }
        if (_tool == Tool.Paint) { ChoosePaint(_paintIndex - dir); return; }
        if (_tool == Tool.Rotate && !ax && !ay && !az) { ax = _rotateAxis == 2; ay = _rotateAxis == 1; }
        if (_tool == Tool.Scale && !ax && !ay && !az) { ax = _scaleAxis == 1; ay = _scaleAxis == 2; az = _scaleAxis == 3; }
        if (_dragStart.HasValue && _tool is Tool.Dirt or Tool.DirtColumn)
        {   // while sweeping: the wheel sets the dirt's height in 0.5 m steps (shown live)
            DirtHeightStep(dir, 50);
            return;
        }
        // round 3, 43: the wheel is the height of the dirt or the depth (water); R steps
        // through the types
        if (_tool is Tool.DirtSphere or Tool.DirtBlob) { BallHeightStep(dir); return; }
        if (DirtTool) { DirtHeightStep(dir, 50); return; }
        if (_tool == Tool.Water) { WaterDepthStep(dir); return; }
        // what the last key or notch acted on stays the target until you look elsewhere (playtest 1: a wall nudged out of the
        // crosshair handed the wheel to the wall behind it); in Move the chosen piece goes, not another one under the
        // crosshair; else the aimed object wins over a selection it is not part of
        var aimedObj = PickObject(AimPoint());
        var targets = HeldTargets() is { } heldOn ? heldOn : _tool == Tool.Move && _objects.Selected.Any(InView) ? _objects.Selected.ToList()
            : aimedObj != null && !_objects.Selected.Contains(aimedObj) ? new List<PlacedObject> { aimedObj } : Targets();
        if (aimedObj == null && targets.Count == 0 && TerrainProxyAt(AimPoint()) is TerrainProxy aimedTp)
        {   // dirt or water under the crosshair, nothing selected
            _objects.SetSelection(new PlacedObject[] { aimedTp }); targets = Targets();
        }
        if (targets.Count == 0) { ShowStatus("Aim at an object (or select some) first."); return; }
        if (AxisKeyHeld) _onbSawAxis = true;
        if (!targets.All(_objects.Selected.Contains) || targets.Count != _objects.Selected.Count)
        {   // the gizmo goes where the wheel acts
            _objects.SetSelection(targets); _lookSelected = targets.Count == 1 ? targets[0] : null; _gizmoAnchor = null; _anchorFor = null; _viewFresh = true;
            UpdateProps();
        }
        HoldTargets(targets);
        if (_tool == Tool.Move)
        {   // X / Y / Z + wheel: a step along that axis (with Snap: one grid step)
            float step = (_snap ? WaterGrid : 10) * dir;
            if (targets.Any(t => t is TerrainProxy)) step = (float)V * dir;   // dirt and water move in whole 30 cm columns
            if (az && targets.All(t => t is TerrainProxy { Kind: TerrainProxy.Kinds.Area })) { ShowStatus("Dirt stands on the ground: its height is Scale's (or E)."); return; }
            int k = ax ? 0 : ay ? 1 : 2;
            var d = MoveDirs(GizmoPrimary ?? targets[0], targets.Any(t => t is TerrainProxy))[k] * step;   // along the arrow you see
            Remember("move");
            if (_gizmoAnchor is Vector3 anchor) _gizmoAnchor = anchor + d;
            foreach (var o in targets) { o.Position += d; _objects.UpdateTransform(o); }
            ObjectsChanged();
            ShowStatus($"Moved {step / 100:+0.00;-0.00} m along {(ax ? "X" : ay ? "Y" : "Z")}");
            return;
        }
        Remember(_tool == Tool.Rotate ? "rotate" : "scale");
        if (targets.Count > 1)
        {   // round 3, 8: as one piece, about its middle
            var start = targets.ToDictionary(x => x, x => (x.Position, x.Size, x.Yaw, x.Pitch, x.Roll));
            if (_tool == Tool.Rotate) { TurnGroup(start, ax ? 2 : ay ? 1 : 0, 0, dir); CountTurn(targets, ax ? 2 : ay ? 1 : 0, _lastTurn); }
            else { ScaleGroup(start, ax ? 0 : ay ? 1 : az ? 2 : 3, dir > 0 ? 1.1f : 1 / 1.1f, false); _scaledMs = Time.GetTicksMsec(); }
            ObjectsChanged();
            return;
        }
        foreach (var o in targets)
        {
            if (o is TerrainProxy tp) { WheelTerrain(tp, dir, ax, ay); continue; }
            if (_tool == Tool.Rotate)
            {
                int axis = ax ? 2 : ay ? 1 : 0;
                float deg = SnapTurn(o, axis, 0, dir);
                TurnAboutCentre(o, axis, deg); CountTurn(targets, axis, deg);   // with Snap: onto the next multiple of 15°   // around the fixed world directions, like the gizmo's rings
            }
            else if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Game or PrefabKind.Goal)
            {
                float f = dir > 0 ? 1.1f : 1 / 1.1f;
                var s = o.Size;
                if (ax) s.X *= f; else if (ay) s.Y *= f; else if (az) s.Z *= f; else s = ScaledAll(o, s, f);
                ResizeOnFoot(o, s); _scaledMs = Time.GetTicksMsec();
            }
            _objects.Refresh(o);
        }
        ObjectsChanged();
    }

    /// <summary>Move / Rotate / Scale (PO: "make it simpler"): the gizmo goes to the object you look at, no click
    /// needed, so its handles can be grabbed at once. It stays while the crosshair is on or near its own handles (on the
    /// way from the object to an arrow tip) and while something is dragged. A selection made on purpose (a click, a box,
    /// or one brought from another tool) holds: the gizmo only follows the look while nothing else is selected (PO:
    /// "make selection hold when switching tools"). Dirt and water still take a click.</summary>
    void GizmoToAimed(PlacedObject aimed)
    {
        if (!GizmoTool || HeldTargets() != null) return;
        if (AxisKeyHeld && _objects.Selected.Count > 0 && !_moving && !ToolMenusOpen) { HoldTargets(_objects.Selected.ToList()); return; }
        if (aimed == null || aimed is TerrainProxy || aimed.Locked || _objects.Selected.Contains(aimed)) return;
        bool byLook = _objects.Selected.Count == 0 || _objects.Selected.Count == 1 && _lookSelected != null && _objects.Selected.Contains(_lookSelected);
        if (!byLook || GizmoDragging || _moving || _pendingGrabMs != 0 || LeftHeld() || ToolMenusOpen) return;
        if (_hotHandle >= 0 || NearGizmo(AimPoint())) return;
        _objects.SetSelection(new[] { aimed }); _lookSelected = aimed;
        _gizmoAnchor = null; _anchorFor = null;   // in the object's middle (the click point is gone)
        _viewFresh = true;
        UpdateProps();
    }

    // what X / Y / Z or the wheel last acted on, and the view from which it did
    List<PlacedObject> _nudged;
    Tool _nudgeTool;
    (Vector3 Pos, Vector3 Dir) _nudgeView;

    void HoldTargets(List<PlacedObject> of) { _nudged = of; _nudgeTool = _tool; _nudgeView = (_camera.GlobalPosition, -_camera.GlobalBasis.Z); }

    /// <summary>The pieces the axis keys and the wheel stay on: while a key is held, and after a notch until you look or go
    /// somewhere else, use another tool or select something. Null: none.</summary>
    List<PlacedObject> HeldTargets()
    {
        if (_nudged == null) return null;
        bool ours = _tool == _nudgeTool && _nudged.Count == _objects.Selected.Count && _nudged.All(_objects.Selected.Contains);
        bool still = AxisKeyHeld || _camera.GlobalPosition.DistanceTo(_nudgeView.Pos) < 0.3f && (-_camera.GlobalBasis.Z).Dot(_nudgeView.Dir) > 0.999f;   // 2.5 degrees
        if (!ours || !still) return _nudged = null;
        if (AxisKeyHeld) HoldTargets(_nudged);
        return _nudged;
    }

    PlacedObject _lookSelected;   // the object the gizmo went to by looking (a selection by look, not on purpose)

    /// <summary>The crosshair within 40 px of the current gizmo's handles.</summary>
    bool NearGizmo(Vector2 at) => _objects.Selected.Count > 0 && _handles.Any(h => h.Screen.Any(p => p.DistanceTo(at) < 40));

    /// <summary>What a tool acts on: the selection, else the object under the crosshair.</summary>
    List<PlacedObject> Targets()
    {
        if (_objects.Selected.Count > 0) return _objects.Selected.ToList();
        var o = PickObject(AimPoint());
        return o != null ? new List<PlacedObject> { o } : new List<PlacedObject>();
    }

    /// <summary>Test runs aim here instead of the crosshair / mouse.</summary>
    Vector2? _aimOverride;
    Vector2 AimPoint() => _aimOverride ?? (Input.MouseMode == Input.MouseModeEnum.Captured ? GetViewport().GetVisibleRect().Size / 2 : GetViewport().GetMousePosition());

    static float Wrap(float deg) => Mathf.PosMod(deg + 180, 360) - 180;

    /// <summary>Glow on the object a tool would act on, and a short hint under the crosshair.</summary>
    void UpdateHoverAndHint()
    {
        RefreshChips();   // follows the sweep (dirt: wheel = height)
        _crosshair.Warn = false;
        bool objectTool = _tool is Tool.Select or Tool.Move or Tool.Rotate or Tool.Scale or Tool.Paint or Tool.Delete or Tool.Duplicate;
        var aimed = objectTool && !_moving && !ToolMenusOpen ? PickObject(AimPoint()) : null;
        if (_tool == Tool.Delete && aimed != null && WaterBeforeObject(AimPoint())) aimed = null;   // the water in front goes first
        if (_noMidpoints) aimed = null;   // pictures: nothing lit up
        _objects.SetHover(aimed);
        GizmoToAimed(aimed);
        UpdateTerrainHover(objectTool && !_noMidpoints, aimed);
        string name = aimed?.Prefab?.Name;
        if (GizmoDragging || _goalDrag) return;
        if (_goalHot && GoalSelected is PlacedObject gs) { _crosshair.Hint = ""; return; }   // (its label says it)
        if (_hotHandle >= 0 && GaugePiece is TerrainProxy ght) { _crosshair.Hint = ""; return; }
        if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle && Settings.KeyHints != AppSettings.KeyHintsOff)
        { _crosshair.Hint = ""; return; }   // the key list says what this handle does
        if (_hotHandle >= 0 && GizmoTool && _handles.Count > _hotHandle && (_tool == Tool.Scale || _handles[_hotHandle].Axis < 3))
        {
            int a = _handles[_hotHandle].Axis;
            _crosshair.Hint = _tool switch
            {
                Tool.Move => $"This handle: move along {"XYZ"[a]}",
                Tool.Rotate => $"This ring: {RotateAxisNames[a]}",
                _ => a == 3 ? "This handle: all sides"
                    : Stretching ? $"This handle: stretch {ScaleAxisNames[a + 1]} (the other side stays)" : $"This handle: {ScaleAxisNames[a + 1]}",
            };
            return;
        }
        var swept = _tool == Tool.Water ? SweptWater(AimPoint()) : null;   // once per frame: hint and preview
        // PO round 2: the hint only carries live values (sizes, depths, what a snap does); the keys are in the list
        // beside the crosshair and the aimed object's name is on its tag
        _crosshair.Hint = _moving ? CarriedText()
            : _tool switch
            {
                Tool.Select when _selStart != null && SelectRect(AimPoint()) is var (smin, smax) =>
                    $"{smax.X - smin.X:0.0} × {smax.Z - smin.Z:0.0} m, {_selHeight:0.0} m high",
                Tool.Delete when name == null && AimedTerrain(AimPoint()).Kind is var tk and not Terrain.None => $"This {TerrainName(tk)}",
                Tool.Place when _template?.PrefabId == "ramp" && _zoopStart == null => $"Tilt {_template.Pitch:0}°",
                Tool.Place => JustTurned && _template != null ? AngleText(_ghost ?? _template) + (string.IsNullOrEmpty(_placeHint) ? "" : $"   ·   {_placeHint}") : _placeHint ?? "",
                Tool.Rotate when JustTurned && _turnOf?.SetEquals(_objects.Selected) == true => TurnedText,   // your turn, not the compass
                Tool.Scale when JustScaled && _objects.Selected.Count > 0 => SizeText(),
                Tool.DirtSphere => $"Brush {_sphereRadius * 0.6:0.0} m wide, {BallHigh / 100:0.0} m high",
                Tool.DirtBlob => $"Blob {_sphereRadius * 0.6:0.0} m wide, {BallHigh / 100:0.0} m high",
                Tool.Dirt or Tool.DirtColumn when _dragStart.HasValue && _sweptDirt is DirtAreas.Area sa =>
                    $"{(sa.X1 - sa.X0 + 1) * 0.3:0.0} × {(sa.Y1 - sa.Y0 + 1) * 0.3:0.0} m, {(_dirt.RaiseOf(sa) - _sweepUnder) / 100:0.0#} m high{(_sweepUnder > 5 ? " on the dirt here, level top" : "")}",
                Tool.DirtFill => DirtFillHint(),
                Tool.Water when swept is WaterLayer.Body wb =>
                    $"{(wb.X1 - wb.X0 + 1) * 0.15:0.0} × {(wb.Y1 - wb.Y0 + 1) * 0.15:0.0} m, {(wb.Level - _water.LowestGround(wb)) / 100:0.0} m deep",
                Tool.Water when _waterPool && PoolSaysOpen() => _poolPreview?.Out is { GapM: > 0 } gap ? $"Not closed: {(gap.Gaps.Count > 1 ? $"{gap.Gaps.Count} gaps" : $"a gap of {gap.GapM:0.0#} m")} (red)" : "No basin here: a Pool needs walls or higher ground all round",
                Tool.Water when _waterPool && _fillPreviewAt != null && _fillCells > 0 => _poolPreview?.Wanted != null
                    ? $"Pool {_fillCells * 0.0225:#,0.0} m², as deep as it holds: {_waterDepth / 100:0.0} m would run out"
                    : $"Pool {_fillCells * 0.0225:#,0.0} m², {_waterDepth / 100:0.0} m deep",
                Tool.Water when _waterPool && _previewJob != null => "Looking at the basin ...",
                Tool.Water when _waterPool && AimedWater(AimPoint()) is { Body.Pool: true } && SelectedPool != null => "",   // its gauge says how deep
                Tool.Water when _waterPool && AimedWater(AimPoint()) is { Body.Pool: true } aw =>   // its real depth, not the tool's (round 3, 32)
                    $"This pool: {PoolDepthOf(aw.Body) / 100:0.00} m deep",
                Tool.Water => _waterPool ? $"Pool, {_waterDepth / 100:0.0} m deep" : "",   // (box: the pole at the crosshair says it)
                _ => "",
            };
        if (_test.Hint != null) _crosshair.Hint = _test.Hint;
        _crosshair.Warn = !_moving && (_tool == Tool.DirtFill && DirtFillAt(AimPoint()) is { Leaks: true } || _tool == Tool.Water && _waterPool && PoolSaysOpen());
        if (swept is WaterLayer.Body wcur)
        {
            var psw = System.Diagnostics.Stopwatch.StartNew();
            _water.ShowPreview(wcur);
            Prof("sweep: box mesh", psw);
        }
        if (_tool == Tool.DirtSphere && !ToolMenusOpen && DirtSphereAt() is Vector3 sc)
            _dirt.ShowSpherePreview(new DirtAreas.Sphere(sc.X, sc.Y, sc.Z, _sphereRadius));
        else _dirt.ShowSpherePreview(null);
        if (_tool == Tool.DirtBlob && !ToolMenusOpen && BlobAt() is Vector3 bc)
            _dirt.ShowBlobPreview(new DirtAreas.Sphere(bc.X, bc.Y, bc.Z, _sphereRadius), _blobSurface);
        else _dirt.ShowBlobPreview(null);
    }

    /// <summary>Time per part of the frame, summed while a lag probe runs (`_profiling`).</summary>
    readonly Dictionary<string, double> _profMs = new();
    bool _profiling;
    void Prof(string key, System.Diagnostics.Stopwatch sw) { if (_profiling) _profMs[key] = _profMs.GetValueOrDefault(key) + sw.Elapsed.TotalMilliseconds; }

    /// <summary>Per frame: ghost, move drag, wheel speed, panel numbers.</summary>
    void ProcessTools()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (_waterStale && !_moving) { _waterStale = false; _water.RebuildSoon(); Prof("water redraw", sw); sw.Restart(); }
        UpdateGhost(); Prof("ghost", sw); sw.Restart();
        UpdateHoverAndHint(); Prof("hover and hint", sw); sw.Restart();
        UpdateMove(); Prof("move", sw); sw.Restart();
        if (Settings.MessageSeconds > 0 && _status.Visible && Time.GetTicksMsec() - _statusSince > (ulong)Settings.MessageSeconds * 1000 && !_busy) _status.Visible = false;
        if (_fpsLabel?.Visible == true) _fpsLabel.Text = $"{Engine.GetFramesPerSecond():0} FPS";
        UpdateBrushSizeHeld(GetProcessDeltaTime());
        UpdateSphereStroke();
        UpdateFillPreview(); Prof("fill preview", sw); sw.Restart();
        UpdateSelectBox();
        UpdateGizmo(); Prof("gizmo", sw); sw.Restart();
        UpdateSpikes(); Prof("grid spikes", sw); sw.Restart();
        if (_domesFor != (_objects.Version, _dirt.Version)) { _domesFor = (_objects.Version, _dirt.Version); _objects.ShowDomes(o => !SceneExporter.DirtOver(_dirt, o)); }
        UpdateMidpoints(); Prof("midpoints", sw); sw.Restart();
        UpdateSnapDots();
        UpdateOnboarding();
        _objects.UpdateIntersections(); Prof("intersections", sw); sw.Restart();   // yellow lines where the selection cuts into another block
        SyncTerrainProxies(); Prof("terrain proxies", sw); sw.Restart();   // dirt / water boxes write their changes into the dirt and water
        UpdatePositionBubble(); Prof("position bubble", sw); sw.Restart();
        SyncPropsNumbers(); Prof("props numbers", sw);
    }
}

public partial class EditorScreen
{
    /// <summary>The position bubble: the tool, the aimed point and the selection, in metres (game axes x / y / z).</summary>
    void UpdatePositionBubble()
    {
        if (_posBubble == null || !_posBubble.Visible) return;
        // the numbers of the Details panel in DrainSim's level editor (cm, flat ground is about -3141), then the height people think in
        string M(Vector3 u, float foot) => $"x {u.X:0.#;-0.#;0}   y {u.Y:0.#;-0.#;0}   z {u.Z:0.#;-0.#;0}   ({(foot - GroundAt(u.X, u.Y)) / 100:0.0;-0.0;0.0} m up)";
        string tool = _toolLabel.Text.Replace("Tool: ", "");
        if (_posTool.Text != tool) _posTool.Text = tool;
        var hit = ToolMenusOpen ? new Godot.Collections.Dictionary() : Ray(AimPoint(), uint.MaxValue);
        string aim = hit.Count > 0 && hit["position"].AsVector3() is var g ? "Aim:   " + M(new Vector3(g.X * 100, g.Z * 100, g.Y * 100), g.Y * 100) : "Aim:   (sky)";
        if (_posAim.Text != aim) _posAim.Text = aim;
        var sel = _objects.Selected;
        string s = sel.Count == 0 ? "" : sel.Count == 1 && sel.First() is var o ? $"{(o is TerrainProxy tpb ? tpb.Name : o.Prefab?.Name ?? o.PrefabId)}:   {M(o.Position, o is TerrainProxy ? o.Position.Z : (o.Position + o.TurnedOffset()).Z - o.HalfHeightUu())}" : $"{sel.Count} objects selected";
        if (_posSel.Text != s) { _posSel.Text = s; _posSel.Visible = s != ""; }
    }
}

public partial class EditorScreen
{
    /// <summary>Drag a field's label left / right to change its value, like other editors (one step per 4 pixels; Shift
    /// for fine steps). Two small arrows beside the name show it, brighter under the cursor. At the edge of the screen the
    /// number keeps running while the button is held.</summary>
    static void DragToChange(Label label, SpinBox spin)
    {
        label.MouseFilter = Control.MouseFilterEnum.Stop;
        label.MouseDefaultCursorShape = Control.CursorShape.Hsize;
        label.TooltipText = (string.IsNullOrEmpty(label.TooltipText) ? "" : label.TooltipText + "\n") + "Drag left / right to change (Shift: fine)";
        bool dragging = false, hover = false; float acc = 0;
        void Step(float by)
        {
            acc += by;
            int steps = (int)acc;
            if (steps == 0 || !spin.Editable) return;
            _onbSawNumber = true;
            acc -= steps; spin.Value += steps * (spin.CustomArrowStep > 0 ? spin.CustomArrowStep : spin.Step);
        }
        var edge = new Timer { WaitTime = 0.05, OneShot = false };
        label.AddChild(edge);
        edge.Timeout += () =>
        {
            if (!dragging) return;
            float x = label.GetViewport().GetMousePosition().X + (label.GetWindow() is { } w && w != label.GetTree().Root ? w.Position.X : 0), wide = label.GetTree().Root.GetVisibleRect().Size.X;
            if (x <= 3) Step(-1); else if (x >= wide - 4) Step(1);
        };
        label.MouseEntered += () => { hover = true; label.QueueRedraw(); };
        label.MouseExited += () => { hover = false; label.QueueRedraw(); };
        label.Draw += () =>
        {   // left of a right-aligned name, else at the label's right end
            bool right = label.HorizontalAlignment == HorizontalAlignment.Right;
            var col = UiTheme.Accent with { A = dragging || hover ? 1f : 0.5f };
            float x = right ? 5 : label.Size.X - 12, y = label.Size.Y / 2;
            foreach (int d in new[] { -1, 1 })
                label.DrawColoredPolygon(new[] { new Vector2(x + d * 6, y), new Vector2(x + d * 1.5f, y - 4), new Vector2(x + d * 1.5f, y + 4) }, col);
        };
        label.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                dragging = mb.Pressed; acc = 0; if (dragging) edge.Start(); else edge.Stop();
                label.QueueRedraw(); label.AcceptEvent();
            }
            else if (e is InputEventMouseMotion mm && dragging) { Step(mm.Relative.X / (Keys.Held(Act.Fine, mm.ShiftPressed) ? 40f : 4f)); label.AcceptEvent(); }
        };
    }
}
