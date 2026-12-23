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
        _fields.Clear(); _live.Clear();
        var sel = PropsObjects();
        _props.Visible = sel.Count > 0;
        if (!_props.Visible) { _propsDialog?.Hide(); return; }
        var box = VBox(6);
        _props.AddChild(box);
        var o = sel[0];
        if (o is TerrainProxy && sel.All(x => x is TerrainProxy)) { TerrainProps(box, sel.Cast<TerrainProxy>().ToList()); return; }
        bool kind = sel.Count > 1 && sel.All(x => x is not TerrainProxy && x.PrefabId == o.PrefabId);   // round 3, 36: several of one kind share their fields
        bool sized = o.Prefab?.Kind is PrefabKind.Mesh or PrefabKind.Goal || o.Prefab?.Shape == PrefabShape.Zone && o.Prefab.Kind == PrefabKind.Game;
        // (the name is in the dialog's title bar)
        box.AddChild(Section(sel.Count == 1 ? "PLACE" : $"{sel.Count} OBJECTS"));
        if (sel.Count == 1)
        {
            Row3(box, "Position (m)", "p", () => o.Position / 100, v => o.Position = v * 100, 0.1, only: 2);
            NumRow(box, "Above ground (m)", () => AboveGround(o) / 100, v => o.Position += new Vector3(0, 0, (float)(v * 100 - AboveGround(o))), 0.05, "from the ground (or the dirt on it) to its underside");
            Row3(box, "Turn (°)", "r", () => new Vector3(o.Yaw, o.Pitch, o.Roll), v => { o.Yaw = v.X; o.Pitch = v.Y; o.Roll = v.Z; }, 1, "yaw", "pitch", "roll");
            if (sized) Row3(box, "Size (m)", "s", () => o.Size / 100, v => SetSize(o, v * 100), 0.05, "Width", "Depth", "Height");
            if (OnWaterGrid(o))
            {   // 3.2: sizes in whole 15 cm water-grid steps; exported as shown
                var wg = Lbl($"Width {o.Size.X / 100:0.0000} m, depth {o.Size.Y / 100:0.0000} m: sized to the game's 15 cm water grid (calm water needs it).", "Muted");
                wg.AutowrapMode = TextServer.AutowrapMode.WordSmart; wg.CustomMinimumSize = new Vector2(400, 0);
                box.AddChild(wg);
            }
        }
        if (kind)
        {
            Shared(box, sel, "Turn (°)", "r", x => new Vector3(x.Yaw, x.Pitch, x.Roll), (x, v) => { x.Yaw = v.X; x.Pitch = v.Y; x.Roll = v.Z; }, 1, "yaw", "pitch", "roll");
            if (sized) Shared(box, sel, "Size (m)", "s", x => x.Size / 100, (x, v) => SetSize(x, v * 100), 0.05, "Width", "Depth", "Height");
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
        if ((sel.Count == 1 || kind) && o.Prefab?.Settings is { } ps)
            foreach (var x in sel)
            {
                x.Settings ??= new();
                foreach (var (pk, pv) in ps) if (!x.Settings.ContainsKey(pk)) x.Settings[pk] = pv;
            }
        if ((sel.Count == 1 || kind) && o.Settings != null && o.Settings.Keys.Any(k => k != "MudLift"))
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
                void SetAll(double v) { Remember($"set:{k}"); foreach (var x in sel) { (x.Settings ??= new())[k] = v; _objects.Refresh(x); } ObjectsEdited(); }
                spin.ValueChanged += SetAll;
                row.AddChild(spin);
                if (sel.Any(x => x.Settings == null || !x.Settings.TryGetValue(k, out double xv) || Math.Abs(xv - o.Settings[k]) > 1e-6))
                    MixedButton(row, () => SetAll(spin.Value));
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

    /// <summary>uu from the ground (the dirt on it included) to the object's underside; what hangs counts from where it hangs.</summary>
    float AboveGround(PlacedObject o)
    {
        var c = Centre(o);
        float low = o.Prefab is { Hangs: true, Measured: false } ? o.Position.Z : o.Position.Z - o.HalfHeightUu();
        return low - (float)GroundAt(c.X, c.Y);
    }

    /// <summary>A typed size: the underside stays where it is (a higher wall grew into the ground, round 3, 35).</summary>
    static void SetSize(PlacedObject o, Vector3 size)
    {
        float low = o.Position.Z - o.HalfHeightUu();
        o.Size = size.Max(new Vector3(5, 5, 5));
        o.Position = o.Position with { Z = low + o.HalfHeightUu() };
    }

    /// <summary>One row of fields for several objects of a kind: a typed number goes to all of them, the others keep
    /// theirs; "mixed" where they differ.</summary>
    void Shared(VBoxContainer box, List<PlacedObject> sel, string label, string key, Func<PlacedObject, Vector3> get, Action<PlacedObject, Vector3> set, double step, string a, string b, string c)
    {
        var first = sel[0];
        var row = Row3(box, label, key, () => get(first), v =>
        {
            var was = get(first);
            foreach (var x in sel)
            {
                var now = get(x);
                for (int k = 0; k < 3; k++) if (!Mathf.IsEqualApprox(v[k], was[k])) now[k] = v[k];
                set(x, now);
            }
        }, step, a, b, c);
        if (sel.Any(x => (get(x) - get(first)).Length() > 0.005f))
            MixedButton(row, () => { Remember(); var v = get(first); foreach (var x in sel) { set(x, v); _objects.Refresh(x); } ObjectsChanged(); });
    }

    static void MixedButton(HBoxContainer row, Action same)
    {
        var b = Btn("mixed", () => { }, "FlatButton");
        b.Pressed += () => { same(); b.QueueFree(); };
        b.TooltipText = "They differ: the field shows the first one's. Click: all get the shown value.";
        row.AddChild(b);
    }

    readonly List<(SpinBox Field, Func<double> Get)> _live = new();   // fields kept in step while a tool changes the piece

    /// <summary>A row with one number.</summary>
    SpinBox NumRow(VBoxContainer box, string label, Func<double> get, Action<double> set, double step, string tip, double min = -100000, double grid = 0.01)
    {
        var row = HBox(4);
        var l = Lbl(label); l.CustomMinimumSize = new Vector2(176, 0); l.TooltipText = tip;
        var s = new SpinBox { MinValue = min, MaxValue = 100000, Step = grid, CustomArrowStep = step, Value = get(), CustomMinimumSize = new Vector2(100, 0), TooltipText = tip, SelectAllOnFocus = true };
        CommaIsDot(s); DragToChange(l, s);
        s.GetLineEdit().AddThemeFontSizeOverride("font_size", 15);
        s.ValueChanged += v =>
        {
            Remember($"prop:{label}");
            set(v);
            foreach (var x in _objects.Selected.ToList()) _objects.Refresh(x);
            ObjectsEdited();
        };
        _live.Add((s, get));
        row.AddChild(l); row.AddChild(s);
        box.AddChild(row);
        return s;
    }

    /// <summary>E on dirt or water (round 3, 25 and 32): its height or depth in metres, its size, and Delete.</summary>
    void TerrainProps(VBoxContainer box, List<TerrainProxy> sel)
    {
        var tp = sel[0];
        void Note(string t) { var l = Lbl(t, "Muted"); l.AutowrapMode = TextServer.AutowrapMode.WordSmart; l.CustomMinimumSize = new Vector2(400, 0); box.AddChild(l); }
        void All(Action<TerrainProxy> a) { foreach (var t in sel) a(t); SyncTerrainProxies(); }
        bool open = _propsDialog?.Visible == true || _propsOpening;   // (what a pool holds is worked out only for the window)
        if (sel.Any(t => t.Kind != tp.Kind)) { box.AddChild(Section($"{sel.Count} PIECES OF DIRT AND WATER")); Note("Different kinds: select one kind to change its height or depth."); }
        else if (tp.Kind == TerrainProxy.Kinds.Area)
        {
            box.AddChild(Section(sel.Count > 1 ? $"{sel.Count} PIECES OF DIRT" : "DIRT"));
            NumRow(box, "Height (m)", () => TerrainHeight(tp) / 100, v => All(t => SetTerrainHeight(t, Math.Max(10, v * 100))), 0.1, "above the ground it lies on", 0.1);
            if (sel.All(t => !t.Many))
            {
                foreach (int k in new[] { 0, 1 })
                    NumRow(box, k == 0 ? "Width (m)" : "Depth (m)", () => tp.Size[k] / 100, v => All(t =>
                    {   // its left / front edge stays: around the middle the edges fell between the columns
                        var s = t.Size; var p = t.Position; float now = Mathf.Max((float)V, Mathf.Snapped((float)v * 100, (float)V));
                        p[k] += (now - s[k]) / 2; s[k] = now; t.Size = s; t.Position = p;
                    }), 0.3, "in the game's 30 cm steps", 0.3);
                var flush = new CheckBox { Text = "Flush top (level, instead of following the ground)", ButtonPressed = sel.All(t => t.AreaValue.Flat), FocusMode = Control.FocusModeEnum.None };
                flush.Toggled += _ => ToggleFlush();
                box.AddChild(flush);
            }
            else Note("Filled between walls: its outline stays.");
            Note("Dirt lies on the game's 30 cm grid and always stands on the ground.");
        }
        else if (tp.Kind == TerrainProxy.Kinds.Water)
        {
            box.AddChild(Section(sel.Count > 1 ? $"{sel.Count} PIECES OF WATER" : IsPool(tp) ? "POOL" : "WATER"));
            if (sel.Count == 1 && IsPool(tp) && open)
            {
                var info = InfoOf(tp);
                double floor = info.Floor, rim = info.Rim;
                NumRow(box, "Depth (m)", () => (PoolLevel(tp) - floor) / 100, v => { if (RefillPool(tp, Math.Clamp(floor + v * 100, floor + 5, Math.Max(floor + 5, rim)))) _water.RebuildSoon(); }, 0.1, "over the lowest floor under it; the basin is filled again at that level", 0.05);
                Note($"{tp.WaterBodies.Sum(b => (b.X1 - b.X0 + 1.0) * (b.Y1 - b.Y0 + 1)) * 0.0225:#,0.0} m²   ·   {(info.SpillFound ? "it overflows at" : "it holds at least")} {(rim - floor) / 100:0.00} m");
            }
            else if (sel.All(t => !IsPool(t)))
            {
                NumRow(box, "Depth (m)", () => TerrainHeight(tp) / 100, v => All(t => SetTerrainHeight(t, Math.Max(10, v * 100))), 0.1, "over the lowest ground under it", 0.1);
                Note($"{sel.Sum(t => t.WaterBodies.Sum(b => (b.X1 - b.X0 + 1.0) * (b.Y1 - b.Y0 + 1))) * 0.0225:#,0.0} m²   ·   walls and higher ground cut it on export.");
            }
        }
        else
        {
            box.AddChild(Section(sel.Count > 1 ? $"{sel.Count} PIECES OF BRUSH DIRT" : tp.Name.ToUpperInvariant()));
            NumRow(box, "Width (m)", () => tp.Size.X / 100, v => All(t => t.Size *= Mathf.Clamp((float)v * 100 / Mathf.Max(t.Size.X, 1), 0.1f, 20f)), 0.1, "it grows evenly on all sides", 0.3);
        }
        box.AddChild(Gap(4));
        var row = HBox(8);
        row.AddChild(Btn("Duplicate", () => { _propsDialog.Hide(); Duplicate(); }));
        var del = Btn("Delete", () => { _propsDialog.Hide(); DeleteSelection(); });
        del.AddThemeColorOverride("font_color", UiTheme.Error);
        row.AddChild(del);
        box.AddChild(row);
    }
    bool _propsOpening;

    static readonly Color[] SizeAxisColors = { new(1f, 0.45f, 0.45f), new(0.5f, 0.9f, 0.5f), new(0.5f, 0.65f, 1f) };

    HBoxContainer Row3(VBoxContainer box, string label, string key, Func<Vector3> get, Action<Vector3> set, double step, string a = "x", string b = "y", string c = "z", int only = 3)
    {
        var row = HBox(4);
        var l = Lbl(label); l.CustomMinimumSize = new Vector2(120, 0);
        row.AddChild(l);
        var spins = new SpinBox[3];
        string[] names = { a, b, c };
        var v = get(); float[] vals = { v.X, v.Y, v.Z };
        for (int i = 0; i < only; i++)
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
        for (int i = 0; i < only; i++)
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
        return row;
    }

    /// <summary>Keep the panel's numbers in step while a tool changes the object (no change events).</summary>
    void SyncPropsNumbers()
    {
        foreach (var (field, get) in _live) if (IsInstanceValid(field) && !field.GetLineEdit().HasFocus() && _propsDialog?.Visible == true) field.SetValueNoSignal(get());
        if (_fields.Count == 0 || _objects.Selected.Count != 1) return;
        var o = _objects.Selected.First();
        void Set(string k, float v) { if (_fields.TryGetValue(k, out var s) && !s.GetLineEdit().HasFocus()) s.SetValueNoSignal(v); }
        Set("p0", o.Position.X / 100); Set("p1", o.Position.Y / 100);
        Set("r0", o.Yaw); Set("r1", o.Pitch); Set("r2", o.Roll);
        Set("s0", o.Size.X / 100); Set("s1", o.Size.Y / 100); Set("s2", o.Size.Z / 100);
    }
}
