using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// The prefab menu's search (round 3, 19): best matches first (the name starts with it, then a word in the name, then
/// anywhere in the name, then other words for it, then group and description). Other words: what people call the thing in
/// English and German; they are never shown.
/// </summary>
public static class PrefabSearch
{
    /// <summary>How well a prefab fits the typed text (0 best), or -1. Several words: each has to fit, the worst counts.</summary>
    public static int Rank(Prefab p, string query)
    {
        int worst = 0;
        foreach (var w in query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int r = RankWord(p, w);
            if (r < 0) r = Singular(w).Select(s => RankWord(p, s)).Where(x => x is >= 0 and < 4).DefaultIfEmpty(-1).Min();   // "Pumpen", "Wände", "Lampen"
            if (r < 0) return -1;
            worst = Math.Max(worst, r);
        }
        return worst;
    }

    /// <summary>What a German or English plural may come from: its ending gone, and ä ö ü back to a o u.</summary>
    static IEnumerable<string> Singular(string w)
    {
        if (w.Length < 5) yield break;
        foreach (var end in new[] { "n", "s", "en", "er", "e", "es" })
        {
            if (!w.EndsWith(end) || w.Length - end.Length < 3) continue;
            string s = w[..^end.Length];
            yield return s;
            if (s.IndexOfAny(new[] { 'ä', 'ö', 'ü' }) >= 0) yield return s.Replace('ä', 'a').Replace('ö', 'o').Replace('ü', 'u');
        }
    }

    static int RankWord(Prefab p, string w)
    {
        string name = p.Name.ToLowerInvariant();
        if (name.StartsWith(w)) return 0;
        if (name.Split(' ', ',', '-', '(').Any(x => x.StartsWith(w))) return 1;
        string other = Words.GetValueOrDefault(p.Id, "");
        if (other.Split(' ').Any(x => x.StartsWith(w))) return 2;
        if (name.Contains(w)) return 3;
        if (p.Group.ToLowerInvariant().Contains(w)) return 4;
        return p.Hint.ToLowerInvariant().Contains(w) ? 5 : -1;
    }

    /// <summary>The prefabs that fit, best first (equal ones keep the menu's order).</summary>
    public static List<Prefab> Find(IEnumerable<Prefab> all, string query) =>
        all.Select(p => (p, r: Rank(p, query))).Where(x => x.r >= 0).OrderBy(x => x.r).Select(x => x.p).ToList();

    static readonly Dictionary<string, string> Words = new()
    {
        ["wall"] = "wand mauer", ["wall_door"] = "wand mauer tür türe doorway entrance eingang opening", ["wall_window"] = "wand mauer fenster opening", ["floor"] = "boden decke platte slab ceiling roof dach", ["block"] = "cube box würfel quader klotz", ["ladder"] = "leiter climb",
        ["ramp"] = "rampe slope schräge", ["pillar"] = "säule column post pfeiler", ["pipe"] = "rohr tube", ["ball"] = "kugel sphere", ["basic_cone"] = "kegel",
        ["plane"] = "ebene fläche", ["stairs"] = "treppe stufen steps", ["dirt"] = "erde dreck soil mud matsch", ["dirt_sphere"] = "erde dreck soil mud pinsel",
        ["dirt_column"] = "erde dreck soil mud", ["standing_water"] = "wasser pool pfütze puddle", ["dam_wall"] = "damm staumauer", [CrumblingWall.Id] = "damm staumauer bröckelnd einsturz trümmer debris rubble collapse breach break bricks", ["dam_breach"] = "damm bruch",
        ["player_start"] = "spieler spawn begin", ["truck_spawn"] = "lkw laster lorry wagen", ["goal_area"] = "ziel target finish win",
        ["bucket"] = "eimer", ["wrench"] = "schraubenschlüssel spanner", ["rake"] = "rechen harke", ["shovel"] = "schaufel spaten spade", ["sandbag"] = "sandsack",
        ["squeegee"] = "abzieher wischer", ["water_vacuum"] = "sauger staubsauger hoover", ["inflatable_barrier"] = "barriere sperre", ["wheelbarrow"] = "schubkarre",
        ["pump"] = "pumpe", ["pump_mk2"] = "pumpe", ["pump_mk3"] = "pumpe", ["pump_mk4"] = "pumpe", ["generator"] = "stromerzeuger aggregat power strom",
        ["generator_small"] = "stromerzeuger aggregat power strom", ["water_source"] = "wasser quelle tap hahn spring", ["water_sink"] = "wasser abfluss ablauf drain",
        ["storm_drain"] = "gully abfluss kanal", ["storm_drain_dirt"] = "gully abfluss kanal", ["clogged_drain"] = "verstopft abfluss blocked", ["clogged_drain_open"] = "verstopft abfluss blocked",
        ["broken_pipe"] = "leck rohrbruch kaputt burst", ["flood_inflow"] = "zufluss flut inlet", ["flood_zone"] = "flut überschwemmung", ["grate"] = "gitter rost", ["grate_cover"] = "gitter rost deckel",
        ["hydrant"] = "feuerwehr fire", ["fountain"] = "brunnen", ["concrete_pipe"] = "betonrohr", ["copper_pipe"] = "kupferrohr", ["storage_pipe"] = "rohr", ["small_pipe"] = "rohr",
        ["cone"] = "pylone hütchen leitkegel", ["road_closed"] = "schild sign baustelle sperrung", ["pallets"] = "palette", ["crate_pile"] = "kisten boxes",
        ["car"] = "auto", ["passenger_van"] = "auto bus transporter", ["cargo_van"] = "auto transporter", ["police_car"] = "auto polizei cop", ["bulldozer"] = "bagger raupe digger",
        ["street_light"] = "laterne lampe lamp", ["drainsim_street_light"] = "laterne lampe lamp", ["lamp_post"] = "laterne lampe light", ["townsquare_light"] = "laterne lampe lamp",
        ["site_light"] = "scheinwerfer lampe lamp", ["construction_light"] = "scheinwerfer lampe lamp", ["flood_lights"] = "scheinwerfer lampe lamp", ["hanging_light"] = "lampe lamp",
        ["point_light"] = "lampe lamp licht", ["spot_light"] = "lampe lamp licht strahler", ["sewer_light"] = "licht light", ["fluorescent_light"] = "leuchtstoffröhre licht light neon",
        ["fridge"] = "kühlschrank refrigerator", ["tv"] = "fernseher television", ["old_tv"] = "fernseher television", ["safe"] = "tresor", ["radio"] = "musik",
        ["utility_box"] = "schaltkasten electric", ["snowman"] = "schneemann", ["windmill"] = "windrad mühle", ["water_depot"] = "tank wassertank", ["water_depot_2"] = "tank wassertank", ["water_depot_3"] = "tank wassertank",
        ["hose_blocker"] = "schlauch sperre", ["no_hose_plate"] = "schlauch sperre platte", ["nav_link"] = "schlauch übergang kreuzung", ["climb_rungs"] = "sprossen leiter klettern", ["hint_area"] = "hinweis tipp text hilfe help",
        ["bush"] = "busch strauch", ["fern"] = "farn", ["fir_large"] = "tanne baum tree pine", ["fir_medium"] = "tanne baum tree pine", ["beech_tree"] = "buche baum",
        ["cedar_large"] = "zeder baum tree", ["cedar_medium"] = "zeder baum tree", ["cedar_small"] = "zeder baum tree", ["palm"] = "palme baum tree", ["hedge"] = "hecke",
        ["house_plant"] = "zimmerpflanze topf", ["flowers"] = "blumen", ["wood_planter"] = "blumenkasten kübel", ["rock_large"] = "fels stein stone", ["rock_flat"] = "fels stein stone",
        ["rock_medium"] = "fels stein stone", ["boulder"] = "fels stein stone rock findling",
        ["prop_shelf_tall"] = "regal", ["prop_shelf_narrow"] = "regal", ["prop_shelf_low"] = "regal", ["prop_workbench"] = "regal werkbank workbench table", ["prop_rack"] = "regal shelf",
        ["prop_rack_b"] = "regal shelf", ["sewer_shelf"] = "regal", ["prop_step_ladder"] = "leiter trittleiter", ["prop_water_heater"] = "boiler warmwasser", ["prop_fuse_box"] = "sicherungskasten electric",
        ["prop_crate"] = "kiste box", ["prop_trunk"] = "truhe chest", ["prop_trunk_small"] = "truhe chest", ["prop_trash_bin"] = "mülleimer garbage", ["prop_toolbox"] = "werkzeugkasten",
        ["toolbox_metal"] = "werkzeugkasten", ["prop_plant_pot"] = "blumentopf", ["prop_metal_bucket"] = "eimer", ["prop_canister"] = "kanister jerrycan", ["prop_canister_small"] = "kanister jerrycan",
        ["prop_paint_can"] = "farbeimer farbe", ["prop_spray_can"] = "sprühdose", ["prop_paint_roller"] = "farbrolle", ["prop_paper_pile"] = "papier", ["prop_axe"] = "axt beil",
        ["prop_hammer"] = "werkzeug", ["prop_pliers"] = "zange", ["prop_screwdriver"] = "schraubenzieher", ["prop_flashlight"] = "taschenlampe torch", ["prop_garden_fork"] = "gartengabel",
        ["couch"] = "sofa", ["coffee_table"] = "tisch couchtisch", ["outside_chair"] = "stuhl gartenstuhl", ["umbrella_table"] = "tisch sonnenschirm", ["toilet"] = "klo wc loo",
        ["cardboard_box"] = "karton", ["plastic_barrel"] = "fass tonne drum", ["big_grate"] = "gitter rost", ["street_drain"] = "gully rinne", ["street_drain_short"] = "gully rinne",
        ["kerb_drain"] = "bordstein curb gully", ["street_piece"] = "straße road", ["sidewalk"] = "gehweg bürgersteig pavement", ["site_fence"] = "zaun bauzaun", ["privacy_fence"] = "zaun",
        ["railing"] = "geländer handrail", ["site_barrier"] = "absperrung schranke", ["metal_door"] = "tür", ["steel_ladder"] = "leiter", ["tunnel_arch"] = "bogen gewölbe", ["wall_duct"] = "lüftung vent",
        ["barn_1"] = "scheune", ["barn_2"] = "scheune", ["barn_3"] = "scheune", ["barn_4"] = "scheune", ["barn_5"] = "scheune", ["barn_6_roof"] = "scheune dach",
    };
}
