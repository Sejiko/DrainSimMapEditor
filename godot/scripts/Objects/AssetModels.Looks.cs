using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>The table of fits, turns, recolours, cuts and stacks per model.</summary>
public static partial class AssetModels
{
    /// <summary>How a model fills its region: Uniform (one scale, fits inside), Stretch (fills every axis), Long (fills
    /// the region's longest side, the rest uniform: the rake's handle reaches both ends), Height (one scale from the
    /// height only: a person in T-pose whose arms would shrink it).</summary>
    enum Fit { Uniform, Stretch, Long, Height }

    /// <summary>One piece of a prefab's look: model `Model` of the manifest entry (0 = first) fitted into a region of the
    /// game's box, given as fractions (x = length, y = height, z = width; Godot local axes), turned `Yaw` degrees more,
    /// or turned as `Orient` says (see AxisMap) instead of the automatic turn.</summary>
    record Part(int Model, float X0 = 0, float X1 = 1, float Y0 = 0, float Y1 = 1, float Z0 = 0, float Z1 = 1, float Yaw = 0, string Orient = null);

    /// <summary>A prefab's look. Parts: several models in regions of the box (default: model 0 filling it). Turn: extra
    /// yaw after the automatic turn. Pre: the model's own turn first (Euler degrees; straightens a model lying at a slant
    /// in its file). Orient: a fixed turn instead of the automatic one (AxisMap). NoTip: never laid down by the automatic
    /// turn. Hide: model nodes left out (name contains). Tint: recolour (replaces the model's colours). Paint: colour for
    /// a model without any. Stack: copies on top up to the box's height. ModelOf: use another prefab's model.</summary>
    record Look(Part[] Parts = null, Fit Fit = Fit.Uniform, float Turn = 0, Vector3? Pre = null, string Orient = null,
                bool NoTip = false, string Hide = null, bool Stand = false, System.Func<Aabb, bool> Keep = null, System.Func<Vector3, bool> Clip = null,
                (System.Func<Aabb, bool> Which, System.Func<Vector3, Aabb, Vector3> To)? Morph = null, Dictionary<string, Color> Recolor = null, bool MirrorTop = false, bool LowPolyDrum = false, float? CutBelowZ = null, Color? Tint = null, Color? Paint = null, bool Stack = false, string ModelOf = null);

    static readonly Color ReviewRed = new(0.85f, 0.18f, 0.15f);

    /// <summary>The per-model reviews (2026-12-11/12). Barns are fitted to the game's own buildings: regions measured from
    /// each barn blueprint's parts (walls, roofs, sheds; barn_markers.py in the dev folder) as fractions of the prefab's box, which
    /// also holds swung-open doors and helpers, checked against the game's level editor.</summary>
    static readonly Dictionary<string, Look> Looks = new()
    {
        // Barn 1: the metal barn along Y (its door end to -Y), the wooden stable as the open shed at the front (+X)
        // and a small one at the +Y end
        ["barn_1"] = new(Fit: Fit.Stretch, NoTip: true, Parts: new[] {
            new Part(0, X0: 0.139f, X1: 0.671f, Z0: 0.040f, Z1: 0.882f, Orient: "x>-X y>+Y"),
            new Part(1, X0: 0.641f, X1: 1f, Y1: 0.543f, Z0: 0.402f, Z1: 0.618f),
            new Part(1, X0: 0.258f, X1: 0.562f, Y1: 0.535f, Z0: 0.872f, Z1: 1f) }),
        // Barn 2: the side that faced the back (red) faces right (blue); stretched onto the measured walls (the model's low
        // walls under a big roof made it look sunk in when only scaled evenly)
        ["barn_2"] = new(Fit: Fit.Stretch, NoTip: true, Parts: new[] { new Part(0, X0: 0.027f, X1: 0.973f, Z0: 0.055f, Z1: 0.946f, Yaw: 270) }),
        // Barn 3: the red barn along Y (doors at both Y ends), an open shed at the front (+X) right of the middle and one
        // at the back (-X) flush with the +Y end; each building turned 180; the red barn's decorations (hay, fence) stick
        // out past its ends, so the stretched building stopped short of its region
        ["barn_3"] = new(Fit: Fit.Stretch, NoTip: true, Hide: "Decorations", Parts: new[] {
            new Part(0, X0: 0.249f, X1: 0.745f, Yaw: 180),
            new Part(1, X0: 0.726f, X1: 0.930f, Y1: 0.47f, Z0: 0.430f, Z1: 0.741f, Yaw: 180),
            new Part(1, X0: 0.086f, X1: 0.274f, Y1: 0.47f, Z0: 0.593f, Z1: 1f) }),
        // Barn 4: one barn on the measured walls (side storages to +-X, doors to +-Y); the model stands on a 14 m grass plane
        ["barn_4"] = new(Fit: Fit.Stretch, NoTip: true, Hide: "land_grass", Parts: new[] {
            new Part(0, X0: 0.020f, X1: 0.990f, Z0: 0.052f, Z1: 0.947f, Orient: "x>+X y>+Y") }),
        // Barn 5: three red barns side by side along X, each along Y with its doors to +-Y, turned 180; the middle one taller
        ["barn_5"] = new(Fit: Fit.Stretch, NoTip: true, Hide: "Decorations", Parts: new[] {
            new Part(0, X1: 0.362f, Y1: 0.847f, Z0: 0.074f, Z1: 0.840f, Yaw: 180),
            new Part(0, X0: 0.319f, X1: 0.681f, Z0: 0.074f, Z1: 0.840f, Yaw: 180),
            new Part(0, X0: 0.638f, Y1: 0.847f, Z0: 0.074f, Z1: 0.840f, Yaw: 180) }),
        // Barn 6: walls and roof (its box no longer holds the light blocker); doors to +-Y
        ["barn_6_roof"] = new(Fit: Fit.Stretch, NoTip: true, Parts: new[] { new Part(0, Z0: 0.016f, Z1: 0.986f, Orient: "x>+X y>+Y") }),
        // the worker: the file's bind pose is a T-pose; arms lowered, the hammer left out, sized by height
        ["player_start"] = new(Fit: Fit.Height, NoTip: true, Stand: true, Turn: 270),   // faces the start's +X, the way the game spawns the player (at 180 it faced +Y: 90° off in game)
        // the town square lamp: the game's is the street light's arm with its head, hung on a wall; the file is a whole street
        // light, so its pole is sliced off below the arm's clamp (12.25 m in the file's units; the pole's top part stays)
        ["townsquare_light"] = new(NoTip: true, CutBelowZ: 1225, Turn: 180),   // faced the wrong way on placement
        ["street_light"] = new(Turn: 180),   // the city street light faced the wrong way too
        // the farm tanks: one of the two tanks of "Elevated Water Tank" each (left: tank 2, right: tank 3), the upright drum
        // laid flat on its stand and made longer, the stands coloured like the game's (green wood, red steel)
        // (the drum replaced by a plain low-poly tank like the game's, grey with a hatch on top; the stand's ladder is cut off)
        ["water_depot_2"] = new(NoTip: true, Keep: a => a.End.X < 0, Morph: (a => a.Size.Y < 0.8f, LayDrum), LowPolyDrum: true,
            Clip: v => !(v.X > -0.86f && v.X < -0.56f && Mathf.Abs(v.Z) < 0.12f && v.Y > 0.6f),
            Recolor: new() { ["WaterTankMetal"] = new Color(0.33f, 0.40f, 0.22f), ["WaterTankCylinder"] = new Color(0.72f, 0.72f, 0.70f) }),
        ["water_depot_3"] = new(NoTip: true, ModelOf: "water_depot_2", Keep: a => a.Position.X > 0, Morph: (a => a.Size.Y < 0.8f, LayDrum), LowPolyDrum: true,
            Clip: v => !(v.X > 1.14f && v.X < 1.44f && Mathf.Abs(v.Z) < 0.12f && v.Y > 0.6f),
            Recolor: new() { ["WaterTankMetal.001"] = new Color(0.62f, 0.18f, 0.14f), ["WaterTankCylinder.001"] = new Color(0.72f, 0.72f, 0.70f) }),
        ["drainsim_street_light"] = new(NoTip: true, Turn: 180),   // its arm pointed the wrong way on placement
        ["water_depot"] = new(NoTip: true),
        ["storage_pipe"] = new(Fit: Fit.Stretch), ["copper_pipe"] = new(Fit: Fit.Stretch),
        ["bulldozer"] = new(Fit: Fit.Stretch), ["flood_lights"] = new(Fit: Fit.Stretch),
        ["rake"] = new(Fit: Fit.Long),
        // on its edge like the game's, the jaw up, the head towards the back (red); 41° about x puts its length along z
        ["wrench"] = new(Pre: new Vector3(41.1f, 0, 0), Orient: "y>-Y z>-X", Tint: ReviewRed),
        ["windmill"] = new(Turn: 90),          // faced right (blue), now front (green)
        ["passenger_van"] = new(Turn: 180),    // faced back (red), now front
        ["hydrant"] = new(Turn: 90),           // its nozzle faced front (green), now left (yellow)
        ["site_light"] = new(Turn: -90),       // the lamps faced left (yellow), now front (green)
        ["construction_light"] = new(Turn: -90, ModelOf: "site_light"),   // the game's looks exactly like the site light
        ["squeegee"] = new(Turn: 180),         // the blade lay on the left (yellow), now right (blue)
        ["fridge"] = new(Turn: 90),            // opened to the right (blue), now front (green; the game's is turned to match, GameYaw)
        ["pallets"] = new(Stack: true),        // one pallet modelled, a stack in the game
        ["bucket"] = new(Paint: new Color(0.30f, 0.55f, 0.85f)),   // no colour in its file: the editor's bucket blue
        ["utility_box"] = new(Tint: ReviewRed), ["hanging_light"] = new(Tint: ReviewRed),
        ["generator"] = new(Tint: new Color(0.9f, 0.25f, 0.2f)), ["generator_small"] = new(Tint: new Color(0.98f, 0.82f, 0.25f)),
        ["inflatable_barrier"] = new(Tint: new Color(1f, 0.55f, 0.15f)),
        // the game's props that look like a model we already have (the others are plain shapes until models are picked)
        ["cedar_large"] = new(ModelOf: "fir_large", Fit: Fit.Stretch), ["cedar_medium"] = new(ModelOf: "fir_large", Fit: Fit.Stretch),
        ["cedar_small"] = new(ModelOf: "fir_large", Fit: Fit.Stretch), ["hedge"] = new(ModelOf: "bush", Fit: Fit.Stretch),
        ["house_plant"] = new(ModelOf: "fern"), ["cargo_van"] = new(ModelOf: "passenger_van", Turn: 180, Fit: Fit.Stretch),
        ["prop_metal_bucket"] = new(ModelOf: "bucket", Tint: new Color(0.62f, 0.65f, 0.70f)),
    };

    static Look LookOf(string id) => Looks.GetValueOrDefault(id) ?? new Look();
}
