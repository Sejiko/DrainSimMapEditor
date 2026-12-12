using System;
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
    /// <summary>A locked object shown in the dialog (read only); null: the dialog shows the selection.</summary>
    System.Collections.Generic.List<PlacedObject> _propsTarget;
    System.Collections.Generic.List<PlacedObject> PropsObjects() => _propsTarget ?? _objects.Selected.ToList();

    void BuildObjectSettings()
    {
        _propsDialog = new AcceptDialog { Title = "Object settings", Exclusive = false, Unresizable = false, MinSize = new Vector2I(470, 0) };
        // one way out: the X in the title bar (or Esc); no Close button at the bottom
        _propsDialog.GetOkButton().Visible = false;
        _propsDialog.AddChild(_props);
        _propsDialog.VisibilityChanged += () => { if (!_propsDialog.Visible) { GetViewport().GuiReleaseFocus(); _propsTarget = null; } };
        _ui.AddChild(_propsDialog);
    }

    void OpenObjectSettings()
    {
        var hit = Ray(AimPoint(), ObjectLayer.PickLayer);
        var aimed = hit.Count > 0 ? _objects.AnyObjectOf(hit["rid"].AsRid()) : null;
        // a locked object is shown, not selected (a selection could be moved with the gizmo)
        _propsTarget = aimed is { Locked: true } ? new() { aimed } : null;
        if (aimed is { Locked: false } && !_objects.Selected.Contains(aimed)) _objects.SetSelection(new[] { aimed });
        if (_propsTarget == null && _objects.Selected.Count == 0) { ShowStatus("Aim at an object and press E for its settings."); return; }
        UpdateProps();
        var sel = PropsObjects();
        _propsDialog.Title = sel.Count == 1 ? $"{sel[0].Prefab?.Name ?? sel[0].PrefabId}: settings" : $"{sel.Count} objects: settings";
        _propsDialog.ResetSize();
        _propsDialog.PopupCentered();
    }

    /// <summary>Hide or lock the selection (E dialog).</summary>
    void HideOrLockSelection(bool hide)
    {
        var sel = _objects.Selected.ToList();
        if (sel.Count == 0) { ShowStatus("Select objects first."); return; }
        Remember();
        foreach (var o in sel) { if (hide) o.Hidden = true; else o.Locked = true; }
        _objects.SetSelection(Array.Empty<PlacedObject>());
        _objects.Rebuild(); UpdateProps(); ObjectsChanged();
        _propsDialog?.Hide();
        ShowStatus($"{(hide ? "Hid" : "Locked")} {sel.Count} object{(sel.Count == 1 ? "" : "s")}.   (Esc menu: {(hide ? "Show all" : "Unlock all")})");
    }

    /// <summary>Show every hidden object or unlock every locked one (Esc menu).</summary>
    void ShowOrUnlockAll(bool show)
    {
        var hit = _objects.Objects.Where(o => show ? o.Hidden : o.Locked).ToList();
        if (hit.Count == 0) { ShowStatus(show ? "Nothing is hidden." : "Nothing is locked."); return; }
        Remember();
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
        bool locked = objs.Any(o => o.Locked);
        var hide = Btn("Hide", () => HideOrLockSelection(true)); hide.Disabled = locked; row.AddChild(hide);
        row.AddChild(locked ? Btn("Unlock", () => UnlockShown(objs)) : Btn("Lock", () => HideOrLockSelection(false)));
        var del = Btn("Delete", () => { _propsDialog.Hide(); DeleteSelection(); });
        del.AddThemeColorOverride("font_color", UiTheme.Error);
        del.Disabled = locked;
        row.AddChild(del);
        box.AddChild(row);
        var note = Lbl("Hide: not drawn in the editor, still in the game (Alt+H shows all again). Lock: clicks pass through it.", "Muted");
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart; note.CustomMinimumSize = new Vector2(420, 0);
        box.AddChild(note);
    }

    /// <summary>Unlock the objects shown in the dialog; it stays open with the inputs enabled again.</summary>
    void UnlockShown(System.Collections.Generic.List<PlacedObject> objs)
    {
        Remember();
        foreach (var o in objs) o.Locked = false;
        _propsTarget = null;
        _objects.Rebuild(); ObjectsChanged();
        _objects.SetSelection(objs);
        UpdateProps();
        ShowStatus($"Unlocked {objs.Count} object{(objs.Count == 1 ? "" : "s")}.");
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
