using System;
using System.Collections.Generic;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// `--build-mini-site` (use with `--create-level "Name:0"`): "Mini construction site", the small public test-slot level.
/// Story: a storm night on a building site. The new building's basement (10.5 x 12 m, 2.5 m walls) stands under 1.8 m of
/// water (its floor drain is clogged). East of it, the neighbour's excavation is full (2 m) and only a temporary soil wall
/// holds it back: it gives way after 3 minutes. The site is fenced; the van stays on the road, and the only drain is a
/// grate on a 1.5 m plinth by the gate. Power comes from one small generator (two outlets). Climb rungs lead out of the
/// basement; sandbags and a barrier can shore up the soil wall. Goal: the basement drained.
/// </summary>
public partial class EditorScreen
{
    async void BuildMiniSiteAndQuit()
    {
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _objects.Objects.Clear();
        _water.Bodies.Clear();
        _dirt.SetState(Array.Empty<DirtAreas.Area>(), Array.Empty<DirtAreas.Sphere>());
        const double FX0 = -900, FX1 = 2100, FY = 1200, FH = 200, FT = 30;      // site fence (2 m)
        const double PX0 = 0, PX1 = 1050, PY = 600, PH = 250, PT = 60;           // basement (inner faces on the 15 cm grid)
        const double RX1 = 1710, RH = 280;                                       // neighbour's excavation

        // site fence, a 4 m gate in the west side
        foreach (var w in new[]
        {
            Piece("wall", FX0, -FY, FX1, -FY, FH, FT), Piece("wall", FX0, FY, FX1, FY, FH, FT),
            Piece("wall", FX1, -FY, FX1, FY, FH, FT),
            Piece("wall", FX0, -FY, FX0, -200, FH, FT), Piece("wall", FX0, 200, FX0, FY, FH, FT),
        }) w.Material = "metal";

        // basement walls (concrete) and the neighbour's excavation (its north, south, east walls)
        foreach (var w in new[]
        {
            Piece("wall", PX0 - PT, -PY - PT / 2, PX1, -PY - PT / 2, PH, PT),
            Piece("wall", PX0 - PT, PY + PT / 2, PX1, PY + PT / 2, PH, PT),
            Piece("wall", PX0 - PT / 2, -PY, PX0 - PT / 2, PY, PH, PT),
        }) w.Material = "concrete";
        foreach (var w in new[]
        {
            Piece("wall", PX1, -PY - PT / 2, RX1 + PT, -PY - PT / 2, RH, PT),
            Piece("wall", PX1, PY + PT / 2, RX1 + PT, PY + PT / 2, RH, PT),
            Piece("wall", RX1 + PT / 2, -PY, RX1 + PT / 2, PY, RH, PT),
        }) w.Material = "soil";
        // the temporary soil wall between them: dam walls that vanish after 180 s
        for (double y = -PY; y < PY - 1; y += 400)
            Piece("dam_wall", PX1 + PT / 2, y, PX1 + PT / 2, Math.Min(y + 400, PY), RH, PT).Material = "soil";
        var breach = PutAt("dam_breach", PX1 + PT / 2, 0);
        breach.Settings["BreachTime"] = 180;
        _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(PX0) + 1, VoxOf(-PY) + 1) * 2, new Vector2I(VoxOf(PX1) - 1, VoxOf(PY) - 1) * 2 + Vector2I.One, 180));
        _water.Bodies.Add(_water.MakeBody(new Vector2I(VoxOf(PX1 + PT) + 1, VoxOf(-PY) + 1) * 2, new Vector2I(VoxOf(RX1) - 1, VoxOf(PY) - 1) * 2 + Vector2I.One, 200));

        PutAt("clogged_drain", 700, -300);   // the basement's floor drain

        // climb rungs on the inside of the west wall: the only way out of the basement
        var rungs = PlacedObject.Create(Prefabs.Get("climb_rungs"), Vector3.Zero);
        rungs.FaceAlong(new Vector3(1, 0, 0));
        rungs.Size = rungs.Size with { Z = (float)PH };
        rungs.Position = new Vector3((float)PX0, -400, (float)(GroundAt(PX0, -400) + PH / 2));
        _objects.Objects.Add(rungs);

        // on site: one small generator (2 outlets), a spare pump in the container corner, sandbags and a barrier by the soil wall
        PutAt("generator_small", -300, -900, 0);
        PutAt("pump", 1800, 1000);
        PutAt("crate_pile", 1900, 800);
        for (int k = 0; k < 10; k++) PutAt("sandbag", 1250 + (k % 5) * 60, -950 + (k / 5) * 80);
        PutAt("inflatable_barrier", 1750, -950);
        PutAt("site_light", -150, 750);
        PutAt("site_light", 1200, 750, 180);

        // spoil heap from digging the basement, the excavator that dug it
        var areas = new List<DirtAreas.Area> { new(VoxOf(-750), VoxOf(600), VoxOf(-150), VoxOf(1110)), new(VoxOf(-600), VoxOf(750), VoxOf(-300), VoxOf(960)) };
        _dirt.SetState(areas, Array.Empty<DirtAreas.Sphere>());
        PutAt("bulldozer", -450, 430, 90);   // parked at the foot of the spoil heap, bucket towards it
        PutAt("wheelbarrow", -650, -700, 60);
        PutAt("pallets", 400, 950);

        // the road outside: van, a raised drain grate by the gate, cones, start
        PutAt("truck_spawn", -1700, -700);
        var plinth = Piece("block", -1500, -500, -1100, -500, 150, 400);   // the drain grate sits on it 1.5 m up: pump uphill
        plinth.Material = "concrete";
        var drain = PutAt("grate", -1300, -500);
        drain.Position = drain.Position with { Z = drain.Position.Z + 150 };
        PutAt("player_start", -1400, 0, 0);
        for (int k = 0; k < 4; k++) PutAt("cone", -1100, -1150 + k * 120);
        PutAt("road_closed", -1100, 800, 90);

        var goal = PutAt("goal_area", (PX0 + PX1) / 2, 0);
        goal.Size = new Vector3((float)(PX1 - PX0 - 100), (float)(2 * PY - 100), 200);
        var zone = PutAt("flood_zone", (PX0 + PX1) / 2, 0);
        zone.Size = new Vector3((float)(PX1 - PX0), (float)(2 * PY), 100);

        SetWeather(7);   // thunderstorm
        await FinishTestMap("Mini construction site", -2200, -1700, GroundAt(0, 0) + 1000, 25, -25, areas.Count);
    }
}
