using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// The crumbling dam wall: a hollow shell of boxes with loose rocks inside: the game's plain cube and rock models. A Dam breach removes
/// every part tagged BreachActor at once, so the shell and the shelves go and the blocks, which have physics, drop. The game's
/// breach gives no push. The blocks lie on hidden shelves, so that they fall from the wall's whole height and not from a
/// heap at its bottom. Nothing touches anything at the start: physics runs from then on, and overlapping pieces are thrown out.
/// </summary>
public static class CrumblingWall
{
    public const string Id = "crumbling_wall", ShellName = "_shell_", BlockName = "_loose_";
    public const float Skin = 8, Shelf = 4;
    /// <summary>Loose blocks per wall at most; a larger wall gets larger ones.</summary>
    public const int MaxBlocks = 48;
    const float Gap = 2, Cell = 52, MinRoom = 24;

    /// <summary>A rock model of the game (its own files, no pak): the middle and size of its shape around its pivot (uu, measured in
    /// the game's files). One convex hull each, which physics needs; 08 to 14 are pebbles or several hulls.</summary>
    public record struct Rock(string Name, Vector3 Centre, Vector3 Size)
    {
        public string Path => $"/Script/Engine.StaticMesh'/Game/ConstructionSite/Meshes/Ground/{Name}.{Name}'";
    }
    public static readonly Rock[] Rocks =
    {
        new("SM_Rock01", new(0.0f, 0.0f, 29.6f), new(140.3f, 102.3f, 99.5f)),
        new("SM_Rock02", new(0.0f, 0.0f, 16.3f), new(126.0f, 99.3f, 91.8f)),
        new("SM_Rock03", new(0.0f, 0.0f, 27.2f), new(94.0f, 69.3f, 68.4f)),
        new("SM_Rock04", new(0.0f, 0.0f, 9.6f), new(74.0f, 81.6f, 39.3f)),
        new("SM_Rock05", new(0.0f, 0.0f, 7.1f), new(68.7f, 59.9f, 31.1f)),
        new("SM_Rock06", new(0.0f, 0.0f, 10.8f), new(41.2f, 41.1f, 43.6f)),
        new("SM_Rock07", new(0.0f, 0.0f, 3.6f), new(37.3f, 43.3f, 20.3f)),
    };

    /// <summary>The rock for a loose block's box: one of the three that need the least stretching.</summary>
    public static Rock RockFor(Vector3 box, int pick) => Rocks.OrderBy(r =>
    {
        var k = box / r.Size;
        return Math.Max(k.X, Math.Max(k.Y, k.Z)) / Math.Min(k.X, Math.Min(k.Y, k.Z));
    }).ElementAt(pick % 3);

    /// <summary>Room for blocks inside; a smaller wall is a plain Dam wall.</summary>
    public static bool Hollow(Vector3 s) => Math.Min(s.X, Math.Min(s.Y, s.Z)) - 2 * Skin >= MinRoom;

    static bool AlongX(Vector3 s) => s.X >= s.Y;
    /// <summary>A vector along the wall, across it and up as the object's own x, y, z.</summary>
    static Vector3 Own(Vector3 s, float along, float across, float up) => AlongX(s) ? new(along, across, up) : new(-across, along, up);

    static (int Cols, int Rows) Grid(Vector3 s)
    {
        float len = Math.Max(s.X, s.Y) - 2 * Skin, high = s.Z - 2 * Skin, cell = Cell;
        while (true)
        {
            int c = Math.Max(1, Mathf.FloorToInt(len / cell)), r = Math.Max(1, Mathf.RoundToInt(high / (cell * 1.25f)));
            if (c * r <= MaxBlocks) return (c, r);
            cell *= 1.05f;
        }
    }

    /// <summary>The parts that a breach removes: front (0), back (1), the ends, bottom, top, then the shelves.</summary>
    public static List<Slabs.Slab> Shell(Vector3 s)
    {
        var list = new List<Slabs.Slab>();
        float len = Math.Max(s.X, s.Y), thick = Math.Min(s.X, s.Y), high = s.Z, room = thick - 2 * Skin;
        void Add(float along, float across, float up, float l, float t, float h) =>
            list.Add(new(Own(s, along, across, up), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), Own(s, l, t, h).Abs()));
        foreach (int side in new[] { -1, 1 }) Add(0, side * (thick - Skin) / 2, 0, len, Skin, high);
        foreach (int side in new[] { -1, 1 }) Add(side * (len - Skin) / 2, 0, 0, Skin, room, high);
        foreach (int side in new[] { -1, 1 }) Add(0, 0, side * (high - Skin) / 2, len - 2 * Skin, room, Skin);
        int rows = Grid(s).Rows;
        for (int r = 1; r < rows; r++)
        {
            float t = Lean(s, r), wide = (room - Shelf * Mathf.Sin(Math.Abs(t))) / Mathf.Cos(t);
            list.Add(new(Own(s, 0, 0, Floor(s, r)), Own(s, 1, 0, 0), Own(s, 0, Mathf.Cos(t), Mathf.Sin(t)), Own(s, 0, -Mathf.Sin(t), Mathf.Cos(t)), new(len - 2 * Skin, wide, Shelf)));
        }
        return list;
    }

    /// <summary>Middle of shelf r (0: the top of the bottom, Rows: the underside of the top).</summary>
    static float Floor(Vector3 s, int r) => -s.Z / 2 + Skin + r * (s.Z - 2 * Skin) / Grid(s).Rows;

    /// <summary>The shelves lean to the front and to the back in turn (radians): blocks that lie flat would fall straight down
    /// and could stay stacked, leaning ones land on an edge and tip outwards. Friction holds them until then.</summary>
    static float Lean(Vector3 s, int r)
    {
        int rows = Grid(s).Rows; if (r <= 0 || r >= rows) return 0;
        float room = Math.Min(s.X, s.Y) - 2 * Skin, step = (s.Z - 2 * Skin) / rows;
        return (r % 2 == 0 ? -1 : 1) * Math.Min(Mathf.DegToRad(32), Mathf.Atan(0.6f * step / room));
    }

    /// <summary>The loose blocks: on their shelf's lower side, each turned a little, no two alike. The same wall always gets the same ones.</summary>
    public static List<Slabs.Slab> Blocks(Vector3 s, int seed)
    {
        var list = new List<Slabs.Slab>();
        if (!Hollow(s)) return list;
        var rnd = new Random(seed);
        float R(float a, float b) => a + (b - a) * (float)rnd.NextDouble();
        float len = Math.Max(s.X, s.Y) - 2 * Skin, room = Math.Min(s.X, s.Y) - 2 * Skin - 2 * Gap;
        var (cols, rows) = Grid(s);
        float wide = len / cols - 2 * Gap, step = (s.Z - 2 * Skin) / rows;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            float t = Lean(s, r), ct = Mathf.Cos(t), st = Mathf.Sin(t), lift = r == 0 ? Gap / 2 : (Shelf + Gap) / 2;
            float turn = R(-0.6f, 0.6f), cos = Mathf.Cos(turn), sin = Mathf.Abs(Mathf.Sin(turn));
            float a = wide * R(0.75f, 1.05f), b = Math.Min(a * R(0.6f, 1f), Math.Max(room * R(0.45f, 0.65f), 12)), h = Math.Min(Math.Max(a, b) * R(0.6f, 1.1f), step * 0.8f);
            for (int tries = 0; tries < 40; tries++, h *= 0.93f)
            {
                // the block's outline on the shelf, turned; standing upright on a leaning shelf it also reaches sideways
                float free = (room - (lift + h) * Math.Abs(st)) / ct;
                float k = Math.Min(1, Math.Min(wide / (a * cos + b * sin), free / (a * sin + b * cos)));
                if (k <= 0) continue;
                float ka = a * k, kb = b * k, halfA = (ka * cos + kb * sin) / 2, halfB = (ka * sin + kb * cos) / 2;
                // from the shelf's lower end (t > 0: the back is higher)
                if (Math.Min(ka, kb) < 5) continue;
                float slack = free - 2 * halfB, off = r == 0 ? R(0, slack) : R(0, Math.Min(slack, step * 0.15f));
                float v = t >= 0 ? (-room / 2 + (lift + h) * Math.Max(0, st)) / ct + halfB + off : (room / 2 + (lift + h) * st) / ct - halfB - off;
                var mid = new Vector2(v * ct - (lift + h / 2) * st, Floor(s, r) + v * st + (lift + h / 2) * ct);   // across, up
                // under the shelf above, over its whole width
                float reach = halfB * ct + h / 2 * Math.Abs(st), top = mid.Y + halfB * Math.Abs(st) + h / 2 * ct, t1 = Lean(s, r + 1), up1 = Floor(s, r + 1) - (r + 1 < rows ? Shelf / 2 / Mathf.Cos(t1) : 0);
                if (top + Gap > up1 + Math.Min((mid.X - reach) * Mathf.Tan(t1), (mid.X + reach) * Mathf.Tan(t1))) continue;
                Vector3 On(float x, float y) => Own(s, x, y * ct, y * st);   // a direction in the shelf's plane
                float along = -len / 2 + (c + 0.5f) * len / cols + R(-1, 1) * (wide / 2 - halfA), sn = Mathf.Sin(turn);
                list.Add(new(Own(s, along, mid.X, mid.Y), On(cos, sn), On(-sn, cos), Own(s, 0, -st, ct), new(ka, kb, h)));
                break;
            }
        }
        return list;
    }

    public static int Seed(PlacedObject o) =>
        unchecked(Mathf.RoundToInt(o.Position.X) * 73856093 ^ Mathf.RoundToInt(o.Position.Y) * 19349663 ^ Mathf.RoundToInt(o.Position.Z) * 83492791) & 0x7fffffff;
}
