using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>What the Publish window checks before the export.</summary>
public partial class EditorScreen
{
    enum Severity { Ok, Info, Warning, Error }
    record CheckResult(Severity Level, string Text);

    // ---------------------------------------------------------------- checks
    List<CheckResult> RunChecks()
    {
        var list = new List<CheckResult>();
        string scenes = Settings.ScenesDir;
        if (string.IsNullOrEmpty(scenes)) list.Add(new(Severity.Error, "No SaveScenes folder: set it in Settings."));

        if (_dirt.Areas.Count == 0 && _dirt.Spheres.Count == 0)
            list.Add(new(Severity.Warning, "No diggable dirt placed yet."));
        else
            list.Add(new(Severity.Ok, $"Diggable dirt: {_dirt.Areas.Count} area(s), {_dirt.Spheres.Where(s => s.Stroke > 0).Select(s => s.Stroke).Distinct().Count()} brush stroke(s), {_dirt.Spheres.Count(s => s.Stroke == 0)} blob(s)."));

        int floating = _dirt.Spheres.Count(sp =>
            sp.Z - sp.R > GameUnits.WorldZToVoxel(_dirt.GroundUu((int)Math.Floor(sp.X), (int)Math.Floor(sp.Y))) + 1.0);
        if (floating > 0)
            list.Add(new(Severity.Warning, $"{floating} dirt blob(s) float above the ground."));

        bool hasStart = _objects.Objects.Any(o => o.Prefab?.Kind == Objects.PrefabKind.PlayerStart);
        bool hasTruck = _objects.Objects.Any(o => o.Prefab?.Kind == Objects.PrefabKind.TruckSpawn);
        list.Add(hasStart ? new(Severity.Ok, "Player start placed.")
            : new(Severity.Info, _dirt.Areas.Count > 0 ? "No player start: goes on the first dirt area." : "No player start: goes in the middle of the map."));
        list.Add(hasTruck ? new(Severity.Ok, "Truck spawn placed.")
            : new(Severity.Info, "No truck spawn: goes next to the player start."));
        int meshes = _objects.Objects.Count(o => o.Prefab?.Kind == Objects.PrefabKind.Mesh);
        if (meshes > 0) list.Add(new(Severity.Ok, $"{meshes} building piece(s)."));
        var goals = _objects.Objects.Where(o => o.Prefab?.Kind == Objects.PrefabKind.Goal).ToList();
        if (goals.Count == 0)
            list.Add(new(Severity.Warning, "No goal area: the level never ends. Add one (Tab › Start & goal)."));
        // playtest 1: the map needs water somewhere (without any it does not load); a goal needs none, that is only a hint
        if (!HasWater())
            list.Add(new(Severity.Error, "No water in the level: DrainSim does not load it. Add standing water, a water source or a flood inflow."));
        else if (DryGoals() is string dry)
            list.Add(new(Severity.Warning, dry));
        var probe = new SceneExporter { Water = _water };
        var starts = goals.Select(probe.StartDepth).ToList();
        for (int i = 0; i < goals.Count; i++)
        {
            var g = goals[i];
            double start = starts[i];
            double target = g.Settings != null && g.Settings.TryGetValue("TargetHeight", out var t) ? t : 5;
            string name = string.IsNullOrWhiteSpace(g.Text) ? $"Goal {i + 1}" : $"Goal \"{g.Text}\"";
            if (start <= 0)
                list.Add(new(Severity.Info, $"{name}: dry at the start."));
            else if (start <= target)
                list.Add(new(Severity.Warning, $"{name}: already met at the start ({start:0} cm, target {target:0} cm)."));
            else
                list.Add(new(Severity.Ok, $"{name}: drain {start:0} cm down to {target:0} cm."));
        }
        if (_water.Bodies.Count > 0) list.Add(new(Severity.Ok, $"Standing water: {_water.Bodies.Count} area(s)."));
        foreach (var (pool, fill) in WaterFill.OpenPools(Blockers, _water.Ground, _water.Bodies, PoolCap))
            list.Add(new(Severity.Warning, $"A pool ({PoolDepthOf(pool) / 100:0.0} m deep) is not closed in any more{(fill.Leaks && fill.Out is { GapM: > 0 } way ? $": there is a gap of {way.GapM:0.0#} m" : "")}. The water runs out when the level starts. Close the walls around it, or fill it again."));
        if (ClosedOpeningsText() is string shut) list.Add(new(Severity.Warning, shut));
        foreach (var o in _objects.Objects.Where(o => o.Prefab?.Kind is Objects.PrefabKind.PlayerStart or Objects.PrefabKind.TruckSpawn))
            if (_water.LevelAt((int)Math.Floor(o.Position.X / WaterLayer.CellUu), (int)Math.Floor(o.Position.Y / WaterLayer.CellUu)) is double wet && wet > o.Position.Z + 20)
                list.Add(new(Severity.Warning, $"The {(o.Prefab.Kind == Objects.PrefabKind.TruckSpawn ? "truck" : "player")} starts in water {(wet - o.Position.Z) / 100:0.0} m deep. Put it on dry ground."));
        if (WaterVolumeWarning() is string tooMuch) list.Add(new(Severity.Warning, tooMuch));
        var unknown = _objects.Objects.Where(o => o.Prefab == null).Select(o => o.PrefabId).Distinct().ToList();
        if (unknown.Count > 0)
            list.Add(new(Severity.Warning, $"{_objects.Objects.Count(o => o.Prefab == null)} unknown object(s) ({string.Join(", ", unknown)}): not exported."));
        // models from paks: which paks get copied beside the scene (and uploaded with it), which are missing
        var pakObjects = _objects.Objects.Where(o => o.Prefab?.Kind == Objects.PrefabKind.Pak).ToList();
        if (pakObjects.Count > 0)
        {
            var usedPaks = pakObjects.Select(o => Paks.PakLibrary.Usable(o.PrefabId)).Where(p => p != null).Distinct().ToList();
            var lost = pakObjects.Where(o => Paks.PakLibrary.Usable(o.PrefabId) == null).ToList();
            if (usedPaks.Count > 0)
                list.Add(new(Severity.Ok, $"{pakObjects.Count - lost.Count} model(s) from {usedPaks.Count} pak(s): " +
                                          string.Join(", ", usedPaks.Select(p => $"{p.FileName} ({Paks.PakLibrary.Gb(p.Size)})")) +
                                          $". They are copied beside the scene and uploaded with it (about {Paks.PakLibrary.Gb(usedPaks.Sum(p => p.Size))})."));
            if (lost.Count > 0)
                list.Add(new(Severity.Warning, $"{lost.Count} pak model(s) whose pak is missing ({string.Join(", ", lost.Select(o => Paks.PakLibrary.PluginOf(o.PrefabId)).Distinct())}): " +
                                               "left out of the export. Add or locate the pak under Tab > Manage paks."));
            if (usedPaks.Count > 0) list.Add(new(Severity.Info, Paks.PakLibrary.LicenceHint));
        }
        if (TestOnlyText() is string only) list.Add(new(Severity.Error, only));
        int thinBlockers = _objects.Objects.Count(o => o.PrefabId == "water_blocker" && o.Size.Y < 95);
        // the game's water sees no ground above about 21 m (GameUnits.WaterCeilingZ): water on a floor up there falls through
        int high = _objects.Objects.Count(o => o.Prefab?.Kind == Objects.PrefabKind.Mesh && o.BlocksWater && o.Position.Z + o.Size.Z / 2 > GameUnits.WaterCeilingZ
            && _water.Bodies.Any(b => o.Position.X >= b.X0 * WaterLayer.CellUu - Mathf.Max(o.Size.X, o.Size.Y) / 2 && o.Position.X <= (b.X1 + 1) * WaterLayer.CellUu + Mathf.Max(o.Size.X, o.Size.Y) / 2
                                   && o.Position.Y >= b.Y0 * WaterLayer.CellUu - Mathf.Max(o.Size.X, o.Size.Y) / 2 && o.Position.Y <= (b.Y1 + 1) * WaterLayer.CellUu + Mathf.Max(o.Size.X, o.Size.Y) / 2));
        if (high > 0) list.Add(new(Severity.Warning, $"{high} piece(s) at water are above {GameUnits.WaterCeilingZ / 100:0} m: the game's water ignores them."));
        if (thinBlockers > 0) list.Add(new(Severity.Warning, $"{thinBlockers} water blocker(s) thinner than 1 m: water can get past."));

        if (string.IsNullOrWhiteSpace(_project.Description))
            list.Add(new(Severity.Warning, "No description yet."));
        else
            list.Add(new(Severity.Ok, "Description written."));
        list.Add(_project.HasPreview
            ? new(Severity.Ok, "Preview picture chosen.")
            : new(Severity.Warning, "No preview picture: the editor view is used."));

        if (!string.IsNullOrEmpty(scenes) && File.Exists(Path.Combine(scenes, SceneName + ".json")) && !_project.WroteScene(scenes, SceneName))
            list.Add(new(Severity.Warning, $"A scene \"{SceneName}\" from elsewhere exists in DrainSim; it will be replaced."));
        return list;
    }

    /// <summary>Windows and doors built by hand that no water gets through (decision A): said in the Esc menu and on the publish
    /// page, never while building (the user's wish). Null: none, or no water in the level.</summary>
    string ClosedOpeningsText()
    {
        if (!HasWater()) return null;
        int n = WaterFill.ClosedOpenings(Blockers, _water.Ground, _objects.Objects).Count;
        return n == 0 ? null : Keys.Say(ClosedText(n));
    }

    static string ClosedText(int n) => $"Water can't flow through {(n == 1 ? "1 opening" : $"{n} openings")}. Aim at the piece above it, press E and switch \"Blocks water\" off.";

    /// <summary>Why the level may be played but not exported (an "Only for testing" level or pak), or null.</summary>
    string TestOnlyText()
    {
        var paks = _objects.Objects.Where(o => o.Prefab?.Kind == Objects.PrefabKind.Pak).Select(o => o.PrefabId).Distinct().Select(Paks.PakLibrary.Usable).Where(p => p is { TestOnly: true }).Select(p => p.FileName).Distinct().ToList();
        if (_project.TestOnly) return "This level is only for testing: you can play it, but not export it.";
        return paks.Count == 0 ? null : $"Only for testing: {string.Join(", ", paks)}. You can play this level, but not export it. Allowed to publish {(paks.Count == 1 ? "it" : "them")}? Say so in Tab > Manage paks.";
    }

    void AskMayPublish() => Confirm(_finish, "Allowed to publish", $"Did you make \"{_project.Title}\", or did its maker allow you to publish it?", "Yes", () => { _project.TestOnly = false; _dirty = true; UpdateSavedLabel(); RefreshChecks(); });

    /// <summary>The Esc menu's yellow line; the buttons move a little closer for it, so that the menu still fits a small window.</summary>
    void ShowMenuWarning(string text)
    {
        _menuWarning.Text = text ?? ""; _menuWarning.Visible = text != null;
        ((VBoxContainer)_menuWarning.GetParent()).AddThemeConstantOverride("separation", text != null ? 7 : 10);
    }

    bool _passedOpen;
    float _finishTall;
    Label _finishWhy;   // beside the export button: what still blocks it
    void RefreshChecks()
    {
        if (_finishChecks == null) return;
        foreach (var c in _finishChecks.GetChildren()) { _finishChecks.RemoveChild(c); c.QueueFree(); }   // at once: old and new lines together made the window jump
        // round 3, 50: what needs you first, then hints; what passed is one line that opens
        var checks = RunChecks().OrderByDescending(c => c.Level switch { Severity.Error => 3, Severity.Warning => 2, Severity.Info => 1, _ => 0 }).ToList();
        int passed = checks.Count(c => c.Level == Severity.Ok);
        bool folded = false;
        foreach (var c in checks)
        {
            if (c.Level == Severity.Ok && !folded)
            {
                folded = true;
                string Text() => $"✓   {passed} {(passed == 1 ? "check" : "checks")} passed   {(_passedOpen ? "▴" : "▾")}";
                var line = Btn(Text(), () => { _passedOpen = !_passedOpen; RefreshChecks(); }, "FlatButton");
                line.Alignment = HorizontalAlignment.Left;
                line.AddThemeColorOverride("font_color", UiTheme.Ok);
                _finishChecks.AddChild(line);
            }
            if (c.Level == Severity.Ok && !_passedOpen) continue;
            var (mark, color) = c.Level switch
            {
                Severity.Ok => ("✓", UiTheme.Ok),
                Severity.Info => ("i", UiTheme.Accent),
                Severity.Warning => ("!", UiTheme.Warning),
                _ => ("✗", UiTheme.Error),
            };
            var row = HBox(10);
            var m = Lbl(mark);
            m.CustomMinimumSize = new Vector2(18, 0);
            m.HorizontalAlignment = HorizontalAlignment.Center;
            m.AddThemeColorOverride("font_color", color);
            row.AddChild(m);
            var t = Lbl(c.Text, wrap: true);
            t.AddThemeConstantOverride("line_spacing", 4);
            t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            if (c.Level == Severity.Info) t.AddThemeColorOverride("font_color", UiTheme.Muted);
            row.AddChild(t);
            _finishChecks.AddChild(row);
            if (_project.TestOnly && c.Level == Severity.Error && c.Text == TestOnlyText()) row.AddChild(Btn("I may publish it", AskMayPublish));
        }
        Callable.From(FitFinishScroll).CallDeferred();
        if (_finishExport != null)
        {
            bool blocked = checks.Any(c => c.Level == Severity.Error);
            _finishExport.Disabled = blocked;
            _finishExport.TooltipText = blocked ? "Fix the red items first." : "";
            if (_finishWhy != null)
            {
                int red = checks.Count(c => c.Level == Severity.Error);
                _finishWhy.Text = blocked ? checks[0].Text + (red > 1 ? $"  (+{red - 1} more)" : "") : "";
                _finishWhy.Visible = blocked;
            }
        }
    }

    /// <summary>The form's scroll area: as tall as its content, but no taller than the window leaves room for.</summary>
    void FitFinishScroll()
    {
        if (_finishScroll == null || !IsInstanceValid(_finishScroll) || _finishScroll.GetChildCount() == 0) return;
        var content = (Control)_finishScroll.GetChild(0);
        float room = GetViewport().GetVisibleRect().Size.Y - 260;   // header lines, buttons, panel margins
        _finishTall = Mathf.Max(_finishTall, content.GetCombinedMinimumSize().Y);   // never lower again while it is open: a check less moved the whole window
        _finishScroll.CustomMinimumSize = new Vector2(0, Mathf.Max(120, Mathf.Min(_finishTall, room)));
        if (OS.GetCmdlineUserArgs().Contains("--scroll-end"))   // screenshots of the checks at the end of the form
        {
            var sc = _finishScroll;
            GetTree().CreateTimer(0.3).Timeout += () => { if (IsInstanceValid(sc)) sc.ScrollVertical = (int)sc.GetVScrollBar().MaxValue; };
        }
    }
}
