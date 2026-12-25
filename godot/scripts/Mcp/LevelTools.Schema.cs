using System.Linq;
using System.Text.Json.Nodes;

namespace DrainSimMapEditor.Mcp;

/// <summary>What LevelTools tells the AI: the instructions, and each tool's description and inputs.</summary>
public partial class LevelTools
{
    public const string Instructions = """
        Builds levels for DrainSim, a game about draining flooded places: the player arrives with a van full of pumps, hoses and tools and gets the water in the goal areas down to a target depth.

        Every level needs: one player_start, one truck_spawn (5.3 x 2.3 m of free ground, on dry land near the start), at least one goal_area lying over the water, and water (add_water, a water_source or a flood_inflow; without any the game does not load the level).

        Units: metres and degrees. x and y run from -76 to 76 (the build area, 0, 0 is its middle), z is the height of a piece's UNDERSIDE over the bare ground in the middle of the map. Leave z out and a piece stands on the ground or dirt at its x, y. Yaw 0 points along +x, 90 along +y; a size is [length along the yaw, width, height].

        How to work: create_level (Flat grass is easiest) > walls, floors, props > add_water inside closed basins > goal, start, truck > check_level > picture, then look at it and correct. Take pictures often: you see mistakes there that the numbers hide.

        Good to know:
        - Water stands only where walls or higher ground close it in all round; add_water says where it runs out. Walls that hold water must be 0.6 m thick (thinner ones leak in the game). Put wall centre lines on multiples of 0.3 m, so that water meets them without a gap.
        - The bare ground cannot be dug or sunk. A basin is walls on the ground, a valley of a hilly base world, or a ring of dirt. Only dirt can be dug.
        - The player is 1.8 m tall. Doors: wall_door (opening 1.05 x 2.1 m), windows: wall_window; both are walls and keep their opening's size when resized. A door lets water through.
        - Give the player a way over high walls and out of deep basins: stairs, ramp, ladder or climb_rungs.
        - A drain (grate, storm_drain, clogged_drain) takes water away by itself; a water_source pours it in; a dam_breach timer opens every dam_wall and crumbling_wall (the second drops loose rocks, best 1 m thick).
        - Every change is saved at once and can be taken back with undo. Levels a person made are theirs: ask before changing one, or work on a copy_level.
        - A level that is open in the editor cannot be changed. When you are done, the person opens it in the DrainSim Map Editor, looks around, and plays or publishes it from there (Esc menu).
        """;

    /// <summary>name | read only | description | properties (JSON) | required</summary>
    static readonly (string Name, bool Reads, string About, string Props, string Required)[] Tools =
    {
        ("list_prefabs", true, "What can be placed. Without arguments: all ids by group and the wall materials. With `group` or `search`: sizes, notes and settings of those.",
            """{"group":{"type":"string","description":"e.g. Build, Water, Nature"},"search":{"type":"string","description":"part of a name or note, e.g. light"}}""", ""),
        ("list_levels", true, "All levels in the editor's level folder.", "{}", ""),
        ("create_level", false, "Make a new, empty level. Never overwrites one: a taken name gets a number. Returns the name to use as `level` in the other tools.",
            """{"title":{"type":"string"},"description":{"type":"string","description":"shown to players"},"base_world":{"type":"string","enum":["Blank","Flat grass","Grass hills","Grass hills with trees","High hills","Rough hills","Basin","Basin with trees"],"default":"Flat grass"},"weather":{"type":"string","description":"e.g. Clear skies, Overcast, Rain, Thunderstorm, Snow"},"superflat":{"type":"boolean","default":true,"description":"true: bare ground. false: a layer of diggable dirt over the whole map"}}""", "title"),
        ("copy_level", false, "Copy a level under a new title, to try something without touching the original.", """{"level":LEVEL,"title":{"type":"string"}}""", "level"),
        ("change_level", false, "Change a level's description, weather or dirt layer.", """{"level":LEVEL,"description":{"type":"string"},"weather":{"type":"string"},"superflat":{"type":"boolean"}}""", "level"),
        ("describe_level", true, "Everything in a level with ids (o = object, d = dirt, w = water), places and sizes, and how hilly its ground is.",
            """{"level":LEVEL,"prefab":{"type":"string","description":"only these"},"near":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3,"description":"[x, y, radius]: only what is there"},"offset":{"type":"integer"},"limit":{"type":"integer","default":200}}""", "level"),
        ("ground_heights", true, "Height of the ground (with the dirt on it) at places, and the water over it. Ask before building on a hilly base world.",
            """{"level":LEVEL,"points":{"type":"array","items":{"type":"array","items":{"type":"number"},"minItems":2,"maxItems":2},"description":"[[x, y], ...]"}}""", "level,points"),
        ("place_objects", false, "Place pieces: all of the list or, when one is wrong, none. A piece without z stands on the ground; `on` puts it on top of another piece. player_start and truck_spawn exist once: placing them again moves them.",
            """{"level":LEVEL,"objects":{"type":"array","items":{"type":"object","properties":{"prefab":{"type":"string"},"x":{"type":"number"},"y":{"type":"number"},FIELDS},"required":["prefab","x","y"]}}}""", "level,objects"),
        ("build_walls", false, "Build walls along a line of points (the walls' centre line), corners joined tightly: a house, a basin, a dam. The inside of a closed basin is half a thickness smaller on each side.",
            """{"level":LEVEL,"points":{"type":"array","items":{"type":"array","items":{"type":"number"},"minItems":2,"maxItems":2},"description":"[[x, y], ...]"},"closed":{"type":"boolean","default":false,"description":"also a wall from the last point back to the first"},"height":{"type":"number","default":3},"thickness":{"type":"number","default":0.6},"z":{"type":"number","description":"height of the underside; default: the lowest ground along the line"},"material":{"type":"string"},"prefab":{"type":"string","enum":["wall","dam_wall","crumbling_wall","water_blocker","player_blocker"],"default":"wall"}}""", "level,points"),
        ("change_objects", false, "Change objects: `move` shifts them by [dx, dy, dz]; the other fields are set on each of them.",
            """{"level":LEVEL,"ids":IDS,"move":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3},"x":{"type":"number"},"y":{"type":"number"},"on_ground":{"type":"boolean","description":"set down on the ground at its x, y"},FIELDS}""", "level,ids"),
        ("copy_objects", false, "Copy objects as a group: each copy shifted by `move` and turned by `turn` degrees around the group's middle, `times` copies one after the other (a fence, a row of houses).",
            """{"level":LEVEL,"ids":IDS,"move":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3},"turn":{"type":"number"},"times":{"type":"integer","default":1}}""", "level,ids"),
        ("remove", false, "Remove objects, dirt or water by id. undo brings them back.", """{"level":LEVEL,"ids":IDS}""", "level,ids"),
        ("add_dirt", false, "Add diggable dirt. Types: area (rectangle x0, y0, x1, y1), hill (round mound: x, y, radius), fill (the walled-in room around x, y), ball (x, y, radius) and stroke (a thick line along points, radius: a ridge or bank). It stacks on dirt that is there. Dirt lies in a 0.3 m grid.",
            """{"level":LEVEL,"dirt":{"type":"array","items":{"type":"object","properties":{"type":{"type":"string","enum":["area","hill","fill","ball","stroke"]},"height":{"type":"number","description":"area, hill, fill: m over what lies there"},"x0":{"type":"number"},"y0":{"type":"number"},"x1":{"type":"number"},"y1":{"type":"number"},"level_top":{"type":"boolean","description":"area: a flat top instead of one that follows the ground"},"x":{"type":"number"},"y":{"type":"number"},"z":{"type":"number","description":"ball: height of its middle; default: on the ground, half sunk in"},"radius":{"type":"number"},"points":{"type":"array","items":{"type":"array","items":{"type":"number"}},"description":"stroke: [[x, y], ...] or [[x, y, z], ...]"}},"required":["type"]}}}""", "level,dirt"),
        ("add_water", false, "Fill the basin around x, y with standing water up to a depth or surface height. When the place does not hold water, nothing is added and the answer says where it runs out. Water that was in the basin is replaced.",
            """{"level":LEVEL,"x":{"type":"number"},"y":{"type":"number"},"depth":{"type":"number","description":"m over the ground at x, y"},"surface":{"type":"number","description":"instead of depth: height of the water's surface"}}""", "level,x,y"),
        ("check_level", true, "What is missing or looks wrong: needs, goals without water, a start inside a wall, pieces in the air or under the ground.", """{"level":LEVEL}""", "level"),
        ("picture", true, "Look at the level: `overview` (all of it from the side, `yaw` = the direction to look), `top` (from above) or a `camera` of your own. Up to 4 `views` in one call are much faster than one by one. Takes a few seconds.",
            """{"level":LEVEL,VIEW,"markers":{"type":"boolean","default":true,"description":"false: without the goal boxes, helper zones and light beams, for a look inside rooms"},"views":{"type":"array","maxItems":4,"items":{"type":"object","properties":{VIEW}}}}""", "level"),
        ("undo", false, "Take back the last change to a level (up to 100, since this server started).", """{"level":LEVEL}""", "level"),
    };

    const string Level_ = """{"type":"string","description":"the level's name from list_levels or create_level"}""";
    const string Ids_ = """{"type":"array","items":{"type":"string"},"description":"e.g. [\"o3\", \"o4\"]"}""";
    const string Fields_ = """
        "z":{"type":"number","description":"height of the underside over the map's zero"},"on":{"type":"string","description":"id of the piece to stand on"},"yaw":{"type":"number"},"pitch":{"type":"number"},"roll":{"type":"number"},"size":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3,"description":"[length, width, height]"},"material":{"type":"string","description":"Build pieces only"},"blocks_water":{"type":"boolean","description":"Build pieces only"},"text":{"type":"string","description":"a goal's name"},"settings":{"type":"object","additionalProperties":{"type":"number"},"description":"e.g. {\"TargetHeight\": 5}; list_prefabs shows them"}
        """;
    const string View_ = """
        "view":{"type":"string","enum":["overview","top","camera"]},"yaw":{"type":"number"},"pitch":{"type":"number"},"around":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3,"description":"overview, top: [x, y, radius] instead of the whole level"},"camera":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3,"description":"[x, y, z]"},"look_at":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3,"description":"[x, y, z]"}
        """;

    public static bool Has(string name) => Tools.Any(t => t.Name == name);

    public static JsonArray Describe() => new(Tools.Select(t => (JsonNode)new JsonObject
    {
        ["name"] = t.Name,
        ["description"] = t.About,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = JsonNode.Parse(t.Props.Replace("LEVEL", Level_).Replace("IDS", Ids_).Replace("FIELDS", Fields_.Trim()).Replace("VIEW", View_.Trim())),
            ["required"] = new JsonArray(t.Required.Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(r => (JsonNode)r).ToArray()),
        },
        ["annotations"] = new JsonObject { ["readOnlyHint"] = t.Reads, ["destructiveHint"] = t.Name == "remove", ["openWorldHint"] = false },
    }).ToArray());
}
