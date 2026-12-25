using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;

namespace DrainSimMapEditor;

/// <summary>The keys shown for the current tool: the chips beside the crosshair and the F1 list.</summary>
public partial class EditorScreen
{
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
}
