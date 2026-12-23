using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>The Paint tool: material strip and painting pieces.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- paint tool
    int _paintIndex;
    HBoxContainer _paintStrip;

    void BuildPaintStrip()
    {
        _paintStrip = new HBoxContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _paintStrip.AddThemeConstantOverride("separation", 6);
        _paintStrip.AnchorLeft = _paintStrip.AnchorRight = 0.5f;
        _paintStrip.AnchorTop = _paintStrip.AnchorBottom = 1;
        _paintStrip.GrowHorizontal = Control.GrowDirection.Both;
        _paintStrip.GrowVertical = Control.GrowDirection.Begin;
        _paintStrip.OffsetBottom = -112;
        _hud.AddChild(_paintStrip);
    }


    Label _waterMoreHint;

    void UpdatePaintStrip()
    {
        if (_paintStrip == null) return;
        _paintStrip.Visible = _tool is Tool.Paint or Tool.Dirt or Tool.DirtSphere or Tool.DirtColumn or Tool.DirtBlob or Tool.Water;
        // the key chips go above the mode strip while it shows (they sat on top of each other)
        if (_crosshair != null) { _crosshair.ChipsAboveBottom = _paintStrip.Visible ? 212 : 152; _crosshair.QueueRedraw(); }
        if (!_paintStrip.Visible) return;
        foreach (var c in _paintStrip.GetChildren()) c.QueueFree();
        if (_tool == Tool.Water)
        {   // the water modes, like dirt: the wheel switches
            foreach (var (pool, name, sub) in new[] { (false, "Box", "drag a rectangle"), (true, "Pool", "click: to the walls") })
            {
                bool on = pool == _waterPool;
                var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.85f }, on ? UiTheme.Accent : UiTheme.Border, 8, on ? 3 : 1, 6, 6));
                var box = Widgets.VBox(2);
                panel.AddChild(box);
                var l = Widgets.Lbl(name + (on ? $"  {_waterDepth / 100:0.0} m" : ""), on ? null : "Muted");
                l.HorizontalAlignment = HorizontalAlignment.Center; l.AddThemeFontSizeOverride("font_size", 15);
                box.AddChild(l);
                var l2 = Widgets.Lbl(sub, "Muted");
                l2.HorizontalAlignment = HorizontalAlignment.Center; l2.AddThemeFontSizeOverride("font_size", 12);
                box.AddChild(l2);
                _paintStrip.AddChild(panel);
            }
            // finding 4 (round 2): Tab holds every water thing; this tool is the shortcut for standing water
            var more = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            more.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.6f }, UiTheme.Border with { A = 0.5f }, 8, 1, 6, 6));
            var ml = Widgets.Lbl("Sources & drains:  Tab › Water", "Muted");
            ml.AddThemeFontSizeOverride("font_size", 13);
            more.AddChild(ml);
            _waterMoreHint = ml;
            _paintStrip.AddChild(more);
            return;
        }
        if (_tool != Tool.Paint)
        {   // dirt modes, like the paint gun's materials: the wheel switches
            foreach (var mode in DirtModes)
            {
                bool on = mode == _tool;
                var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.85f }, on ? UiTheme.Accent : UiTheme.Border, 8, on ? 3 : 1, 6, 6));
                var box = Widgets.VBox(4);
                panel.AddChild(box);
                var pic = new DirtModeIcon { Kind = Array.IndexOf(DirtModes, mode), CustomMinimumSize = new Vector2(on ? 58 : 46, on ? 40 : 32), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
                box.AddChild(pic);
                string extra = mode is Tool.DirtSphere or Tool.DirtBlob && on ? $" {_sphereRadius * 0.3:0.0} m{(mode == Tool.DirtBlob && _blobSunk ? " sunk" : "")}{(mode == Tool.DirtSphere && _brushLift != 0 ? $" h{BrushLifts[_brushLift]:0.###}" : "")}" : "";
                var l = Widgets.Lbl(DirtModeName(mode) + extra, on ? null : "Muted");
                l.HorizontalAlignment = HorizontalAlignment.Center;
                l.AddThemeFontSizeOverride("font_size", 14);
                box.AddChild(l);
                _paintStrip.AddChild(panel);
            }
            return;
        }
        for (int i = 0; i < Prefabs.Materials.Length; i++)
        {
            var m = Prefabs.Materials[i];
            bool on = i == _paintIndex;
            var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Background with { A = 0.85f }, on ? UiTheme.Accent : UiTheme.Border, 8, on ? 3 : 1, 6, 6));
            var box = Widgets.VBox(4);
            panel.AddChild(box);
            var sw = new ColorRect { Color = m.Color, CustomMinimumSize = new Vector2(on ? 58 : 46, on ? 40 : 32), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            box.AddChild(sw);
            if (m.Hint != null)
            {   // a note floating above the tile: white letters with a black outline (the light blue paint shines in game)
                var anchor = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };   // zero height, full width: the label hangs above it
                box.AddChild(anchor);
                box.MoveChild(anchor, 0);
                var h = Widgets.Lbl(m.Hint);
                h.HorizontalAlignment = HorizontalAlignment.Center;
                h.MouseFilter = Control.MouseFilterEnum.Ignore;
                h.AddThemeFontSizeOverride("font_size", 14);
                h.AddThemeColorOverride("font_color", Colors.White);
                h.AddThemeColorOverride("font_outline_color", Colors.Black);
                h.AddThemeConstantOverride("outline_size", 6);
                h.AnchorLeft = 0; h.AnchorRight = 1; h.AnchorTop = 0; h.AnchorBottom = 0;
                h.OffsetLeft = -30; h.OffsetRight = 30; h.OffsetTop = -38; h.OffsetBottom = -16;
                anchor.AddChild(h);
            }
            var l = Widgets.Lbl(m.Name, on ? null : "Muted");
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.AddThemeFontSizeOverride("font_size", 14);
            box.AddChild(l);
            _paintStrip.AddChild(panel);
        }
    }

    void ChoosePaint(int index)
    {
        _paintIndex = Mathf.PosMod(index, Prefabs.Materials.Length);
        SetPlaceMaterial(Prefabs.Materials[_paintIndex].Id);
        _menu.SetMaterial(Prefabs.Materials[_paintIndex].Id);
        UpdatePaintStrip();
        UpdateKeymap();
    }

    /// <summary>Paint the aimed building piece, or the whole selection when the aimed piece is part of it.</summary>
    void PaintAt(Vector2 screen)
    {
        var o = PickObject(screen);
        if (o == null) { ShowStatus("Aim at a building piece to paint it."); return; }
        var targets = _objects.Selected.Contains(o) ? _objects.Selected.ToList() : new List<PlacedObject> { o };
        targets = targets.Where(x => x.Prefab?.Kind == PrefabKind.Mesh).ToList();
        if (targets.Count == 0) { ShowStatus("Only building pieces (Tab › Build) take a material."); return; }
        var id = Prefabs.Materials[_paintIndex].Id;
        Remember();
        foreach (var x in targets) { x.Material = id; _objects.Refresh(x); }
        ShowStatus($"Painted {targets.Count} piece(s) {Prefabs.Materials[_paintIndex].Name}.");
        ObjectsChanged();
    }

    void PickPaint(Vector2 screen)
    {
        if (PickObject(screen) is PlacedObject o && o.Prefab?.Kind == PrefabKind.Mesh)
        {
            int i = Array.FindIndex(Prefabs.Materials, m => m.Id == o.Material);
            if (i >= 0) { ChoosePaint(i); ShowStatus($"Paint: {Prefabs.Materials[i].Name} (taken from the {o.Prefab.Name})."); }
        }
    }
}
