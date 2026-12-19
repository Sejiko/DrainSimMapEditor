using System;
using System.Collections.Generic;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// `--build-drain-test` (use with `--create-level "Drain test:0"`, add `--superflat` for the ground without dirt): every
/// drain side by side, for a test in game (PO 2026-12-16). Five basins of 4.2 x 4.2 m (the clogging drain's 12.6 x 12.6 m; walls 1 m high, 30 cm thick, inner
/// faces on the 15 cm grid) along X, 80 cm of water in each (the game measures a goal from 30 cm up), one drain in the
/// middle of each floor, on the ground as the editor places it (on the dirt, or on the floor without dirt):
/// Drain grate, Storm drain, Storm drain (dirt in it), Clogged drain (clogs again), Clogged drain (stays open).
/// Each basin has its own goal, named after its drain. North of the basins, on dry ground, three clogged drains with the
/// mud at -10, 0 and 10 cm (west to east): which sits right in game? Behind them the flicker check basin (A to E, west to
/// east, see below). Player, van, generator and pump south of the row.
/// </summary>
public partial class EditorScreen
{
    /// <summary>`--add-drain-row` (with `--open` a level): the five drains in a dry row on the ground, 6 m apart at y -2200
    /// (left to right from the player start: Drain grate, Storm drain, Storm drain (dirt in it), Clogged drain (clogs
    /// again), Clogged drain (stays open)), placed like the editor places them, then saves (PO 2026-12-16: do they sit on
    /// the dirt?).</summary>
    async void AddDrainRowAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        string[] ids = { "grate", "storm_drain", "storm_drain_dirt", "clogged_drain", "clogged_drain_open" };
        for (int k = 0; k < ids.Length; k++) PutAt(ids[k], (2 - k) * 600, -2200);   // +X is on the left seen from the start
        _objects.Rebuild();
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await SaveProject();
        GD.Print($"Drain row added: {ids.Length} drains at y -2200, ground {GroundAt(0, -2200):0.0}.");
        GetTree().Quit();
    }

    async void BuildDrainTestAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        const double Half = 210, T = 30, H = 100, Depth = 80, Pitch = 600;   // inner half width, wall, basin spacing
        var drains = new[]
        {
            ("grate", "Drain grate"), ("storm_drain", "Storm drain"), ("storm_drain_dirt", "Storm drain (dirt in it)"),
            ("clogged_drain", "Clogged drain (clogs again)"), ("clogged_drain_open", "Clogged drain (stays open)"),
        };

        // the clogging drain's basin is three times as wide (PO 2026-12-16): more water, time to see the mud grow back
        double[] halves = { Half, Half, Half, 3 * Half, Half };
        const double Gap = Pitch - 2 * Half;   // between neighbouring basins
        double width = 0;
        foreach (double hw in halves) width += 2 * hw + Gap;
        double left = -(width - Gap) / 2;
        for (int k = 0; k < drains.Length; k++)
        {
            double half = halves[k], cx = left + half;
            left += 2 * half + Gap;
            var (id, name) = drains[k];
            foreach (var w in new[]
            {
                Piece("wall", cx - half - T, -half - T / 2, cx + half + T, -half - T / 2, H, T),
                Piece("wall", cx - half - T, half + T / 2, cx + half + T, half + T / 2, H, T),
                Piece("wall", cx - half - T / 2, -half, cx - half - T / 2, half, H, T),
                Piece("wall", cx + half + T / 2, -half, cx + half + T / 2, half, H, T),
            }) w.Material = "concrete";
            double floor = GroundAt(cx, 0);
            _water.Bodies.Add(new WaterLayer.Body(CellOf(cx - half), CellOf(-half), CellOf(cx + half) - 1, CellOf(half) - 1, floor + Depth));
            PutAt(id, cx, 0);

            var goal = PutAt("goal_area", cx, 0);
            goal.Size = new Vector3((float)(2 * half - 30), (float)(2 * half - 30), 100);
            goal.Position = goal.Position with { Z = (float)(floor + 50) };
            goal.Text = name;
        }

        // the mud height check: the same drain with its mud 10 cm under, at and 10 cm over the ground
        double[] lifts = { -10, 0, 10 };
        for (int k = 0; k < lifts.Length; k++)
            PutAt("clogged_drain", (k - 1) * 300, 800).Settings["MudLift"] = lifts[k];

        // the flicker check (PO: the mud of the clogging drain flickers / looks see-through while it grows back): five clogging
        // drains 9 m apart in one huge basin (48 x 24 m, 50 cm water), left to right from the start side (east to west): A our settings at +10 cm (as the basins),
        // B the same without the grate under it, C our settings at -15 cm (where other maps put this mud), D the game's
        // newer mud settings at +10 cm, E the newer settings at -7 cm (where Eldwick, Glasshouse Cascade put theirs)
        {
            const double x0 = -2400, x1 = 2400, y0 = 1200, y1 = 3600;   // 48 x 24 m (PO: extremely large)
            foreach (var w in new[]
            {
                Piece("wall", x0 - T, y0 - T / 2, x1 + T, y0 - T / 2, H, T), Piece("wall", x0 - T, y1 + T / 2, x1 + T, y1 + T / 2, H, T),
                Piece("wall", x0 - T / 2, y0, x0 - T / 2, y1, H, T), Piece("wall", x1 + T / 2, y0, x1 + T / 2, y1, H, T),
            }) w.Material = "concrete";
            double floor = GroundAt(0, (y0 + y1) / 2);
            _water.Bodies.Add(new WaterLayer.Body(CellOf(x0), CellOf(y0), CellOf(x1) - 1, CellOf(y1) - 1, floor + 50));
            var checks = new (string id, double lift, bool cover)[]
                { ("clogged_drain", 10, true), ("clogged_drain", 10, false), ("clogged_drain", -15, true), ("clogged_drain_v2", 10, true), ("clogged_drain_v2", -7, true) };
            for (int k = 0; k < checks.Length; k++)
            {
                var d = PutAt(checks[k].id, (2 - k) * 900, (y0 + y1) / 2);   // A on the left as seen from the player start (+X is left there)
                d.Settings["MudLift"] = checks[k].lift;
                if (!checks[k].cover) d.Settings["Cover"] = 0;
            }
        }

        PutAt("player_start", -300, -900, 90);
        PutAt("truck_spawn", 900, -1300);
        PutAt("generator_small", -600, -700);
        PutAt("pump", 0, -700);

        await FinishTestMap(_project.Superflat ? "Drain test (no dirt)" : "Drain test", 0, -1900, GroundAt(0, 0) + 900, 90, -35);
    }
}
