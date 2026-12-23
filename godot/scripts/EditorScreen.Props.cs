using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The properties panel of the selection.</summary>
public partial class EditorScreen
{
    // ---------------------------------------------------------------- properties panel
    readonly Dictionary<string, SpinBox> _fields = new();

    void UpdateProps()
    {
        if (_props == null) return;
        foreach (var c in _props.GetChildren()) { _props.RemoveChild(c); c.QueueFree(); }
        _fields.Clear();
        var sel = PropsObjects();
        _props.Visible = sel.Count > 0;
        if (!_props.Visible) { _propsDialog?.Hide(); return; }
        var box = VBox(6);
        _props.AddChild(box);
        var o = sel[0];
        // (the name is in the dialog's title bar)
        box.AddChild(Section(sel.Count == 1 ? "PLACE" : $"{sel.Count} OBJECTS"));
        if (sel.Count == 1)
        {
            Row3(box, "Position (m)", "p", () => o.Position / 100, v => o.Position = v * 100, 0.1);
            Row3(box, "Turn (°)", "r", () => new Vector3(o.Yaw, o.Pitch, o.Roll), v => { o.Yaw = v.X; o.Pitch = v.Y; o.Roll = v.Z; }, 1, "yaw", "pitch", "roll");
            if (o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Goal || o.Prefab?.Shape == PrefabShape.Zone && o.Prefab.Kind == PrefabKind.Game)
                Row3(box, "Size (m)", "s", () => o.Size / 100, v => o.Size = new Vector3(Mathf.Max(v.X, 0.05f), Mathf.Max(v.Y, 0.05f), Mathf.Max(v.Z, 0.05f)) * 100, 0.05, "Width", "Depth", "Height");
            if (OnWaterGrid(o))
            {   // 3.2: sizes in whole 15 cm water-grid steps; exported as shown
                var wg = Lbl($"Width {o.Size.X / 100:0.0000} m, depth {o.Size.Y / 100:0.0000} m: sized to the game's 15 cm water grid (calm water needs it).", "Muted");
                wg.AutowrapMode = TextServer.AutowrapMode.WordSmart; wg.CustomMinimumSize = new Vector2(400, 0);
                box.AddChild(wg);
            }
        }
        if (sel.Count == 1 && o.Prefab?.Kind == PrefabKind.Goal)
        {   // the game shows it as the goal's location ("Goal 1" when empty)
            var row = HBox(6);
            var l = Lbl("Name"); l.CustomMinimumSize = new Vector2(120, 0);
            row.AddChild(l);
            int no = _objects.Objects.Where(x => x.Prefab?.Kind == PrefabKind.Goal).ToList().IndexOf(o) + 1;
            var name = new LineEdit { Text = o.Text ?? "", PlaceholderText = $"Goal {no}", CustomMinimumSize = new Vector2(260, 0), MaxLength = 40,
                                      TooltipText = "shown in game as the goal's name" };
            name.TextChanged += t => { Remember("set:text"); o.Text = t; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
            row.AddChild(name);
            box.AddChild(row);
        }
        if (sel.Count == 1 && o.Prefab?.TextKey != null)
        {
            var row = HBox(6);
            var l = Lbl("Hint text"); l.CustomMinimumSize = new Vector2(120, 0);
            row.AddChild(l);
            var text = new LineEdit { Text = o.Text ?? "", PlaceholderText = o.Prefab.DefaultText, CustomMinimumSize = new Vector2(260, 0),
                                      TooltipText = "shown on screen when the player walks in" };
            text.TextChanged += t => { Remember("set:text"); o.Text = t; _objects.Refresh(o); _dirty = true; UpdateSavedLabel(); };
            row.AddChild(text);
            box.AddChild(row);
        }
        if (sel.Count == 1 && o.Prefab?.NotInGame != null)
        {
            var w = Lbl(o.Prefab.NotInGame, "Muted"); w.AddThemeColorOverride("font_color", UiTheme.Warning); w.AutowrapMode = TextServer.AutowrapMode.WordSmart; w.CustomMinimumSize = new Vector2(400, 0);
            box.AddChild(w);
        }
        if (sel.Count == 1 && o.Prefab?.Kind == PrefabKind.Game && o.Prefab.Hint.Length > 60)
        {   // helpers: the full description, since they are invisible in game
            var d = Lbl(o.Prefab.Hint, "Muted"); d.AutowrapMode = TextServer.AutowrapMode.WordSmart; d.CustomMinimumSize = new Vector2(400, 0);
            box.AddChild(d);
        }
        // settings a prefab gained later (MudCount on the mud drains, round 2): placed objects get them at the prefab's value
        if (sel.Count == 1 && o.Prefab?.Settings is { } ps)
        {
            o.Settings ??= new();
            foreach (var (pk, pv) in ps) if (!o.Settings.ContainsKey(pk)) o.Settings[pk] = pv;
        }
        if (sel.Count == 1 && o.Settings != null && o.Settings.Keys.Any(k => k != "MudLift"))
        {
            box.AddChild(Gap(4));
            box.AddChild(Section("GAME SETTINGS"));
            // two columns: one setting per cell (name, field, hint under it); one long column was taller than the screen
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 18);
            grid.AddThemeConstantOverride("v_separation", 10);
            box.AddChild(grid);
            foreach (var key in o.Settings.Keys.Where(k => k != "MudLift").OrderBy(k => k == "GrowTime" ? 1 : 0).ToList())   // MudLift: fixed at 10 cm (PO round 2)
            {
                var cell = VBox(2);
                cell.CustomMinimumSize = new Vector2(230, 0);
                grid.AddChild(cell);
                var row = HBox(6);
                var l = Lbl(key); l.CustomMinimumSize = new Vector2(100, 0); l.TooltipText = Prefabs.SettingHint(key);
                row.AddChild(l);
                var spin = new SpinBox { MinValue = key == "MudCount" ? 1 : -100000, MaxValue = 100000, Step = key is "Mode" or "Volume" or "MudCount" ? 1 : 0.5, Value = o.Settings[key],
                                         CustomMinimumSize = new Vector2(110, 0), TooltipText = Prefabs.SettingHint(key), SelectAllOnFocus = true };
                CommaIsDot(spin);
                string k = key;
                spin.ValueChanged += v => { Remember($"set:{k}"); o.Settings[k] = v; _objects.Refresh(o); ObjectsEdited(); };
                row.AddChild(spin);
                DragToChange(l, spin);
                cell.AddChild(row);
                if (Prefabs.SettingHint(key) is { Length: > 0 } h)
                {   // under the field, wrapped
                    var hint = Lbl(h, "Muted"); hint.AddThemeFontSizeOverride("font_size", 13);
                    hint.AutowrapMode = TextServer.AutowrapMode.WordSmart; hint.CustomMinimumSize = new Vector2(230, 0);
                    cell.AddChild(hint);
                }
            }
        }
        if (sel.All(x => x.Prefab?.Kind == PrefabKind.Mesh))
        {
            // the material is set with the Paint tool now; the panel only shows it
            box.AddChild(Gap(4));
            box.AddChild(Section("LOOK"));
            var names = sel.Select(x => Prefabs.Material(x.Material).Name).Distinct().ToList();
            var row = HBox(8); var l = Lbl("Material"); l.CustomMinimumSize = new Vector2(120, 0); row.AddChild(l);
            row.AddChild(Lbl(names.Count == 1 ? names[0] : "mixed"));
            row.AddChild(Lbl("(Paint tool changes it)", "Muted"));
            box.AddChild(row);
            var water = new CheckBox { Text = "Water flows around it", ButtonPressed = sel.All(x => x.BlocksWater), FocusMode = Control.FocusModeEnum.None };
            water.Toggled += on => { Remember(); foreach (var x in sel) x.BlocksWater = on; ObjectsChanged(); };
            box.AddChild(water);
        }
        AddSelectionButtons(box);
        if (sel.Any(x => x.Locked || x.Hidden))
        {   // shown, not editable, until it is unlocked / shown again
            LockFields(box);
            var l = Lbl(sel.Any(x => x.Locked) ? "Locked: unlock it to change these." : "Hidden: unhide it to change these.", "Muted"); l.AddThemeColorOverride("font_color", UiTheme.Warning);
            box.AddChild(l); box.MoveChild(l, 0);
        }
    }

    static readonly Color[] SizeAxisColors = { new(1f, 0.45f, 0.45f), new(0.5f, 0.9f, 0.5f), new(0.5f, 0.65f, 1f) };

    void Row3(VBoxContainer box, string label, string key, Func<Vector3> get, Action<Vector3> set, double step, string a = "x", string b = "y", string c = "z")
    {
        var row = HBox(4);
        var l = Lbl(label); l.CustomMinimumSize = new Vector2(120, 0);
        row.AddChild(l);
        var spins = new SpinBox[3];
        string[] names = { a, b, c };
        var v = get(); float[] vals = { v.X, v.Y, v.Z };
        for (int i = 0; i < 3; i++)
        {
            var s = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = 0.01, CustomArrowStep = step, Value = vals[i], CustomMinimumSize = new Vector2(84, 0), TooltipText = names[i], SelectAllOnFocus = true };
            CommaIsDot(s);
            s.GetLineEdit().AddThemeFontSizeOverride("font_size", 15);
            spins[i] = s;
            _fields[$"{key}{i}"] = s;
            bool full = key == "s";   // sizes show their whole name (Width / Depth / Height) in the gizmo's axis colours
            var axis = Lbl(full || names[i].Length <= 1 ? names[i] : names[i][..1], "Muted");   // drag it left / right to change the value
            axis.CustomMinimumSize = new Vector2(52, 0);   // one label column for every row, so the fields line up
            axis.HorizontalAlignment = HorizontalAlignment.Right;
            s.CustomMinimumSize = new Vector2(72, 0);
            if (full) axis.AddThemeColorOverride("font_color", SizeAxisColors[i]);
            DragToChange(axis, s);
            row.AddChild(axis);
            row.AddChild(s);
        }
        for (int i = 0; i < 3; i++)
        {
            int axisNo = i;
            spins[i].ValueChanged += to =>
            {
                Remember($"prop:{key}");
                var now = get(); now[axisNo] = (float)to;   // only this axis: the fields are rounded, the others keep their exact value
                set(now);
                foreach (var x in _objects.Selected.ToList()) _objects.Refresh(x);
                ObjectsEdited();   // the drawn water follows a typed wall position too
            };
        }
        box.AddChild(row);
    }

    /// <summary>Keep the panel's numbers in step while a tool changes the object (no change events).</summary>
    void SyncPropsNumbers()
    {
        if (_fields.Count == 0 || _objects.Selected.Count != 1) return;
        var o = _objects.Selected.First();
        void Set(string k, float v) { if (_fields.TryGetValue(k, out var s) && !s.GetLineEdit().HasFocus()) s.SetValueNoSignal(v); }
        Set("p0", o.Position.X / 100); Set("p1", o.Position.Y / 100); Set("p2", o.Position.Z / 100);
        Set("r0", o.Yaw); Set("r1", o.Pitch); Set("r2", o.Roll);
        Set("s0", o.Size.X / 100); Set("s1", o.Size.Y / 100); Set("s2", o.Size.Z / 100);
    }
}
