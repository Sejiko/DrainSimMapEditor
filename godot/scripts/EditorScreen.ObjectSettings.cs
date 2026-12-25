using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// E: the settings of the object you look at (or the selection) in a dialog: position, turn, size, name / hint text, game
/// settings, material, water, and Hide / Lock / Delete. The properties used to sit in a panel at the top right.
/// The level-wide actions (clear dirt, show all, unlock all) are in the Esc menu.
/// </summary>
public partial class EditorScreen
{
    AcceptDialog _propsDialog;
    ScrollContainer _propsScroll;
    /// <summary>A locked object shown in the dialog (read only); null: the dialog shows the selection.</summary>
    List<PlacedObject> _propsTarget;
    List<PlacedObject> PropsObjects() => _propsTarget ?? _objects.Selected.ToList();

    void BuildObjectSettings()
    {
        _propsDialog = new AcceptDialog { Title = "Object settings", Exclusive = false, Unresizable = false, MinSize = new Vector2I(470, 0) };
        // one way out: the X in the title bar (or Esc); no Close button at the bottom
        _propsDialog.GetOkButton().Visible = false;
        // the content scrolls when it is taller than the window (a water source has many settings)
        _propsScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _propsScroll.AddChild(_props);
        _propsDialog.AddChild(_propsScroll);
        _propsDialog.VisibilityChanged += () => { if (!_propsDialog.Visible) { GetViewport().GuiReleaseFocus(); _propsTarget = null; } };
        _propsDialog.FocusExited += ApplyTypedNumber;
        _propsDialog.WindowInput += PropsKeys;
        _ui.AddChild(_propsDialog);
    }

    /// <summary>A number still being typed counts as soon as you leave the window, also by a click beside it (UX round 5).</summary>
    void ApplyTypedNumber()
    {
        if (_propsDialog?.Visible == true && _propsDialog.GuiGetFocusOwner() is LineEdit { } edit && edit.GetParent() is SpinBox spin) spin.Apply();
    }

    /// <summary>Ctrl+Z and Ctrl+Y while the window has the keyboard: the level's history, and the window shows the values then.</summary>
    void PropsKeys(InputEvent e)
    {
        // a click on a button of the window too: it built the fields again and the number was gone (UX round 7)
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb && _propsDialog.GuiGetFocusOwner() is LineEdit le && !le.GetGlobalRect().HasPoint(mb.Position)) ApplyTypedNumber();
        if (Keys.In(e, _propsDialog.GuiGetFocusOwner() is LineEdit or TextEdit) is not InputEventKey { Pressed: true, CtrlPressed: true } k || k.Keycode is not (Key.Z or Key.Y)) return;
        _propsDialog.SetInputAsHandled();
        bool redo = k.Keycode == Key.Y || k.ShiftPressed;
        ApplyTypedNumber();
        _propsDialog.GuiReleaseFocus();
        ShowStatus(UndoRedo(redo) ? redo ? "Redone." : "Undone." : redo ? "Nothing to redo." : "Nothing to undo.");
        UpdateProps();
    }

    void OpenObjectSettings()
    {
        var at = AimPoint();
        var hit = AimDict(Aim(at, AimKind.Object | AimKind.Zone | AimKind.Locked, AimKind.Dirt | AimKind.Ground));   // locked ones too (read only)
        var aimed = hit.Count > 0 ? _objects.AnyObjectOf(hit["rid"].AsRid()) : null;
        aimed ??= PickCandidates(at).FirstOrDefault(o => o.PrefabId == "water_source");   // its stream has no collider
        // hidden objects have no colliders (everything passes through them): their boxes are tested here
        var from = _camera.ProjectRayOrigin(at); var dir = _camera.ProjectRayNormal(at);
        float best = hit.Count > 0 ? from.DistanceTo(hit["position"].AsVector3()) : 200f;
        foreach (var o in _objects.Objects.Where(x => x.Hidden))
        {
            var inv = o.GodotTransform().AffineInverse();
            var off = o.ScaledOffset; var c = new Vector3(off.X / 100, off.Z / 100, off.Y / 100);
            var box = new Aabb(c - o.GodotSize / 2, o.GodotSize);
            if (RayBox(inv * from, inv.Basis * dir, box) is float t)
            {
                float d = from.DistanceTo(o.GodotTransform() * (inv * from + inv.Basis * dir * t));
                if (d < best) { best = d; aimed = o; }
            }
        }
        // UX round 6: what V picked here; else the water when it is in front, or aimed at with the Water tool or as the selected piece (a
        // goal's box over it was taken instead; with a wall behind the water neither was)
        TerrainProxy ground = null;
        var picks = PickCandidates(at);
        if (_cycle > 0 && _cycleKey == CycleKey(picks, at) && picks.Count + AimedTerrains(at).Count > 1)
        {
            aimed = PickObject(at);
            if (aimed == null) ground = TerrainProxyAt(at);
        }
        else if (AimedWater(at) is { } aw && !(aimed is { Hidden: true } && best * 100 < aw.Dist)
                 && (WaterBeforeObject(at) || _tool == Tool.Water || _objects.Selected.OfType<TerrainProxy>().Any(t => t.WaterBodies?.Contains(aw.Body) == true)))
        {
            ground = TerrainProxyOf(at, (Terrain.Water, 0));
            if (ground != null) aimed = null;
        }
        if (aimed == null) ground ??= TerrainProxyAt(at);
        // a locked object is shown, not selected (a selection could be moved with the gizmo)
        _propsTarget = aimed is { Locked: true } or { Hidden: true } ? new() { aimed } : null;
        if (aimed is { Locked: false, Hidden: false } && !_objects.Selected.Contains(aimed)) _objects.SetSelection(new[] { aimed });
        if (aimed == null && ground is TerrainProxy tp && !_objects.Selected.OfType<TerrainProxy>().Any(x => SameTerrain(x, tp)))
            _objects.SetSelection(new PlacedObject[] { tp });   // dirt or water under the crosshair (round 3, 25 and 32)
        if (_propsTarget == null && aimed == null && ground == null && _objects.Selected.Count > 0 && !_objects.Selected.Any(InView))
        {   // UX round 5: it opened a piece behind your back
            ShowStatus($"What you selected is out of view. Aim at an object, dirt or water and press E for its settings.");
            return;
        }
        if (_propsTarget == null && _objects.Selected.Count == 0) { ShowStatus("Aim at an object, dirt or water and press E for its settings."); return; }
        _propsOpening = true; UpdateProps(); _propsOpening = false;
        var sel = PropsObjects();
        _propsDialog.Title = sel.Count > 1 ? sel.All(x => x.PrefabId == sel[0].PrefabId) && sel[0].Prefab != null ? $"{sel.Count} × {sel[0].Prefab.Name}: settings" : $"{sel.Count} pieces: settings"
            : sel[0] is TerrainProxy t1 ? $"{char.ToUpper(t1.Name[0])}{t1.Name[1..]}: settings" : $"{sel[0].Prefab?.Name ?? sel[0].PrefabId}: settings";
        FitPropsDialog();
        _propsDialog.PopupCentered();
    }

    /// <summary>The window as big as its content, at most the screen's height.</summary>
    void FitPropsDialog()
    {
        var content = _props.GetCombinedMinimumSize();
        float room = GetViewport().GetVisibleRect().Size.Y - 120;   // title bar and margins
        _propsScroll.CustomMinimumSize = new Vector2(content.X + 14, Mathf.Min(content.Y, room));
        _propsDialog.ResetSize();
        if (_propsDialog.Visible) _propsDialog.MoveToCenter();
    }

    /// <summary>Where a ray first enters a box (slab test), as the ray parameter; null when it misses.</summary>
    static float? RayBox(Vector3 o, Vector3 d, Aabb b)
    {
        float t0 = 0, t1 = float.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            float lo = b.Position[i], hi = b.End[i];
            if (Mathf.Abs(d[i]) < 1e-8f) { if (o[i] < lo || o[i] > hi) return null; continue; }
            float a = (lo - o[i]) / d[i], c = (hi - o[i]) / d[i];
            if (a > c) (a, c) = (c, a);
            t0 = Mathf.Max(t0, a); t1 = Mathf.Min(t1, c);
            if (t0 > t1) return null;
        }
        return t0;
    }

    /// <summary>Hide or lock the selection (E dialog).</summary>
    void HideOrLockSelection(bool hide)
    {
        var sel = _objects.Selected.Where(o => o is not TerrainProxy).ToList();
        if (sel.Count == 0) { ShowStatus("Select objects first."); return; }
        Remember();
        foreach (var o in sel) { if (hide) o.Hidden = true; else o.Locked = true; }
        bool open = _propsDialog?.Visible == true;
        if (open) _propsTarget = sel;   // the window stays, with Unlock or Unhide for all of them
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _objects.Rebuild(); ObjectsChanged();
        if (open) FitPropsDialog();
        ShowStatus($"{(hide ? "Hid" : "Locked")} {sel.Count} object{(sel.Count == 1 ? "" : "s")}.   (Esc menu: {(hide ? "Show all" : "Unlock all")})");
    }

    /// <summary>Show every hidden object or unlock every locked one (Esc menu).</summary>
    void ShowOrUnlockAll(bool show)
    {
        var hit = _objects.Objects.Where(o => show ? o.Hidden : o.Locked).ToList();
        if (hit.Count == 0) { ShowStatus(show ? "Nothing is hidden." : "Nothing is locked."); return; }
        Remember();
        if (show) Saw("unhide");
        foreach (var o in hit) { if (show) o.Hidden = false; else o.Locked = false; }
        _objects.Rebuild(); ObjectsChanged();
        ShowStatus($"{(show ? "Showing" : "Unlocked")} {hit.Count} object{(hit.Count == 1 ? "" : "s")} again.");
    }

    /// <summary>Buttons at the end of the settings dialog.</summary>
    void AddSelectionButtons(VBoxContainer box)
    {
        box.AddChild(Gap(4));
        box.AddChild(Section("EDITOR"));
        var row = HBox(8);
        var objs = PropsObjects();
        bool locked = objs.Any(o => o.Locked), hidden = objs.Any(o => o.Hidden);
        row.AddChild(hidden ? Btn("Unhide", () => UnlockShown(objs, unhide: true)) : DisabledIf(Btn("Hide", () => HideOrLockSelection(true)), locked));
        row.AddChild(locked ? Btn("Unlock", () => UnlockShown(objs)) : DisabledIf(Btn("Lock", () => HideOrLockSelection(false)), hidden));
        int all = _objects.Objects.Count(o => o.Locked);
        if (locked && all > objs.Count(o => o.Locked)) row.AddChild(Btn($"Unlock all {all}", () => { var every = _objects.Objects.Where(o => o.Locked).ToList(); UnlockShown(every); FitPropsDialog(); }));
        var del = Btn("Delete", () => { _propsDialog.Hide(); DeleteSelection(); });
        del.AddThemeColorOverride("font_color", UiTheme.Error);
        del.Disabled = locked || hidden;
        row.AddChild(del);
        box.AddChild(row);
        var note = Lbl(Keys.Say("Hide: not drawn in the editor, still in the game (Alt+H shows all again). Lock: clicks pass through it."), "Muted");
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart; note.CustomMinimumSize = new Vector2(420, 0);
        box.AddChild(note);
    }

    /// <summary>Unlock the objects shown in the dialog; it stays open with the inputs enabled again.</summary>
    static Button DisabledIf(Button b, bool off) { b.Disabled = off; return b; }

    void UnlockShown(List<PlacedObject> objs, bool unhide = false)
    {
        Remember();
        foreach (var o in objs) { if (unhide) o.Hidden = false; else o.Locked = false; }
        if (objs.Any(o => o.Locked || o.Hidden)) { _objects.Rebuild(); ObjectsChanged(); UpdateProps(); return; }   // still locked or hidden: stays read only
        _propsTarget = null;
        _objects.Rebuild(); _objects.SetSelection(objs);   // selected first: with nothing to show the window closed
        ObjectsChanged();
        ShowStatus($"{(unhide ? "Showing" : "Unlocked")} {objs.Count} object{(objs.Count == 1 ? "" : "s")}.");
    }

    /// <summary>Locked: every field in the dialog read only (the Unlock button stays).</summary>
    void LockFields(Control root)
    {
        foreach (var n in root.FindChildren("*", "", true, false))
            switch (n)
            {
                case SpinBox sp: sp.Editable = false; break;
                case LineEdit le when le.GetParent() is not SpinBox: le.Editable = false; break;
                case CheckBox cb: cb.Disabled = true; break;
            }
    }

    /// <summary>A small section header with a line, for the settings dialog.</summary>
    static Control Section(string title)
    {
        var l = Lbl(title, "HeaderSmall");
        l.AddThemeFontSizeOverride("font_size", 14);
        return l;
    }
}
