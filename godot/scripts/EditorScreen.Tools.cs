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
            if (Settings.Hotbar.Length > 0) Settings.Hotbar = DefaultHotbar.ToArray();   // saved before B5 (round 2): replaced (PO: old picks like the sign made no sense)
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
