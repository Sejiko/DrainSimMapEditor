using System;
using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Round sign textures for the invisible helpers: what a blocker stops, crossed out in red (water drop, person, dirt pile,
/// hose), and plain signs for the others (hint "!", flood waves, cracked dam, hose crossing). Drawn per pixel once and cached;
/// used on the zone boxes in the 3D view (billboard) and in the prefab menu.
/// </summary>
public static class ZoneSymbols
{
    const int N = 128;
    static readonly Dictionary<string, ImageTexture> Cache = new();

    /// <summary>True for the helpers whose sign is crossed out (they stop something).</summary>
    public static bool IsBlocker(string id) => id.StartsWith("dirt_blocker") || id == "nodig_plate" || id is "water_blocker" or "player_blocker" or "dirt_blocker" or "hose_blocker" or "no_hose_plate";

    public static bool Has(string id) => id.StartsWith("dirt_blocker") || id == "nodig_plate" || id is "water_blocker" or "player_blocker" or "dirt_blocker" or "hose_blocker" or "no_hose_plate"
        or "hint_area" or "flood_zone" or "dam_breach" or "nav_link" or "climb_rungs";

    public static ImageTexture Get(string id)
    {
        if (id.StartsWith("dirt_blocker_") || id == "nodig_plate") id = "dirt_blocker";
        if (!Has(id)) return null;
        if (Cache.TryGetValue(id, out var t)) return t;
        var img = Image.CreateEmpty(N, N, false, Image.Format.Rgba8);
        var symbol = Symbol(id);
        bool cross = IsBlocker(id);
        var red = new Color(0.86f, 0.12f, 0.10f);
        for (int py = 0; py < N; py++)
        for (int px = 0; px < N; px++)
        {
            // 4x supersampling for smooth edges
            var acc = new Color(0, 0, 0, 0);
            for (int s = 0; s < 4; s++)
            {
                float x = (px + 0.25f + 0.5f * (s & 1)) / N * 2 - 1, y = (py + 0.25f + 0.5f * (s >> 1)) / N * 2 - 1;   // -1..1, y down
                float r = MathF.Sqrt(x * x + y * y);
                Color c = new(0, 0, 0, 0);
                if (r < 0.98f) c = new Color(0.98f, 0.98f, 0.96f);                               // white disc
                if (symbol(x, y) is Color sc) c = sc;
                if (cross)
                {
                    if (r is > 0.80f and < 0.98f) c = red;                                       // red ring
                    if (r < 0.82f && MathF.Abs(x + y) / MathF.Sqrt(2) < 0.09f) c = red;           // slash, top-left to bottom-right
                }
                else if (r is > 0.90f and < 0.98f) c = new Color(0.15f, 0.15f, 0.17f);          // dark rim
                acc += c * 0.25f;
            }
            img.SetPixel(px, py, acc);
        }
        t = ImageTexture.CreateFromImage(img);
        Cache[id] = t;
        return t;
    }

    // ------------------------------------------------------------------ shapes (x right, y down, both -1..1)
    static float Seg(float x, float y, float ax, float ay, float bx, float by)
    {
        float vx = bx - ax, vy = by - ay, wx = x - ax, wy = y - ay;
        float t = Math.Clamp((wx * vx + wy * vy) / (vx * vx + vy * vy), 0, 1);
        float dx = wx - vx * t, dy = wy - vy * t;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    static Func<float, float, Color?> Symbol(string id)
    {
        var blue = new Color(0.16f, 0.52f, 0.92f);
        var dark = new Color(0.16f, 0.16f, 0.18f);
        var brown = new Color(0.50f, 0.34f, 0.18f);
        var green = new Color(0.20f, 0.55f, 0.25f);
        var amber = new Color(0.92f, 0.62f, 0.10f);
        switch (id)
        {
            case "water_blocker":   // a water drop: a circle with a point on top
                return (x, y) =>
                {
                    float cy = 0.18f, rr = 0.36f;
                    bool round = x * x + (y - cy) * (y - cy) < rr * rr;
                    bool tip = y < cy && y > -0.58f && MathF.Abs(x) < rr * (y + 0.58f) / (cy + 0.58f);
                    return round || tip ? blue : null;
                };
            case "player_blocker":  // a person: head, body, arms, legs
                return (x, y) =>
                {
                    if (x * x + (y + 0.42f) * (y + 0.42f) < 0.15f * 0.15f) return dark;
                    if (Seg(x, y, 0, -0.22f, 0, 0.18f) < 0.11f) return dark;
                    if (Seg(x, y, -0.3f, -0.02f, 0.3f, -0.02f) < 0.07f) return dark;
                    if (Seg(x, y, 0, 0.16f, -0.2f, 0.58f) < 0.08f || Seg(x, y, 0, 0.16f, 0.2f, 0.58f) < 0.08f) return dark;
                    return null;
                };
            case "dirt_blocker":    // a dirt pile with a shovel stuck in it (crossed out: no digging here)
                return (x, y) =>
                {
                    if (y > 0.05f && y < 0.5f && (x * x) / 0.42f + (y - 0.5f) * (y - 0.5f) / 0.2f < 1) return brown;
                    if (Seg(x, y, 0.08f, 0.1f, 0.32f, -0.55f) < 0.05f) return dark;                       // handle
                    if (Seg(x, y, 0.22f, -0.6f, 0.42f, -0.5f) < 0.05f) return dark;                       // grip
                    if (Seg(x, y, 0.02f, 0.28f, 0.1f, 0.06f) < 0.11f) return new Color(0.55f, 0.58f, 0.62f); // blade
                    return null;
                };
            case "hose_blocker":    // a wavy hose with a nozzle
            case "no_hose_plate":
            case "nav_link":
                return (x, y) =>
                {
                    bool crossing = id == "nav_link";
                    float wave = crossing ? 0.35f - 0.7f * MathF.Exp(-x * x / 0.08f) : 0.18f * MathF.Sin(x * 5.5f);   // over a bump
                    if (crossing && y > 0.35f && y < 0.62f && MathF.Abs(x) < 0.22f) return new Color(0.55f, 0.56f, 0.58f);  // the obstacle
                    if (x > -0.62f && x < 0.45f && MathF.Abs(y - wave) < 0.08f) return crossing ? green : amber;
                    if (x >= 0.45f && x < 0.62f && MathF.Abs(y - (crossing ? 0.35f : 0.18f * MathF.Sin(0.45f * 5.5f))) < 0.11f) return dark;
                    return null;
                };
            case "climb_rungs":     // a ladder
                return (x, y) =>
                {
                    var c = new Color(0.16f, 0.16f, 0.18f);
                    if (MathF.Abs(MathF.Abs(x) - 0.32f) < 0.07f && MathF.Abs(y) < 0.66f) return c;
                    foreach (float r in new[] { -0.4f, 0f, 0.4f })
                        if (MathF.Abs(y - r) < 0.06f && MathF.Abs(x) < 0.32f) return c;
                    return null;
                };
            case "hint_area":       // "!"
                return (x, y) =>
                {
                    if (MathF.Abs(x) < 0.1f + 0.05f * (-y - 0.1f) && y > -0.62f && y < 0.22f) return amber;
                    if (x * x + (y - 0.45f) * (y - 0.45f) < 0.12f * 0.12f) return amber;
                    return null;
                };
            case "flood_zone":      // three waves
                return (x, y) =>
                {
                    if (MathF.Abs(x) > 0.66f) return null;
                    foreach (float row in new[] { -0.3f, 0.05f, 0.4f })
                        if (MathF.Abs(y - row - 0.09f * MathF.Sin(x * 9f)) < 0.07f) return blue;
                    return null;
                };
            case "dam_breach":      // a wall with a crack and water coming out
                return (x, y) =>
                {
                    if (y > 0.25f && y < 0.6f && MathF.Abs(x) < 0.55f && MathF.Abs(y - 0.42f - 0.08f * MathF.Sin(x * 10f)) < 0.07f) return blue;
                    if (y < 0.2f && y > -0.55f && MathF.Abs(x) < 0.6f)
                    {
                        float crack = 0.12f * MathF.Sin(y * 14f);
                        if (MathF.Abs(x - crack) < 0.06f) return null;                                   // the crack shows the disc
                        bool mortar = MathF.Abs((y + 0.55f) % 0.25f) < 0.03f;
                        return mortar ? new Color(0.85f, 0.85f, 0.82f) : new Color(0.62f, 0.38f, 0.28f);
                    }
                    return null;
                };
        }
        return (_, _) => null;
    }
}
