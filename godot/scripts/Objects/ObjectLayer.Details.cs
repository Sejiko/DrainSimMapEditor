using System;
using Godot;

namespace DrainSimMapEditor.Objects;

/// <summary>
/// Lookalike models for game objects that would otherwise be plain boxes: a few primitives each, inside the measured box,
/// enough to tell them apart ("a tiny bit closer to its counterpart"). Godot local axes inside the model:
/// x = length (Unreal X), y = up, z = width (Unreal Y); c0 = box centre (x = z = 0), bottom = lowest point.
/// </summary>
public partial class ObjectLayer
{
    const string DomeName = "StormDirtDome";
    /// <summary>The dome of dirt on storm drains: only where the export adds it (not under dirt that lies there already).</summary>
    public void ShowDomes(Func<PlacedObject, bool> show)
    {
        foreach (var o in Objects)
            if (o.PrefabId == "storm_drain_dirt" && _nodes.TryGetValue(o, out var e))
                foreach (var g in e.Geometry) if (g is MeshInstance3D { Mesh: SphereMesh { ResourceName: DomeName } }) g.Visible = show(o);
    }

    public delegate void PartFn(Mesh mesh, Vector3 at, StandardMaterial3D m = null, Vector3? rot = null, bool editorOnly = false);
    public delegate CylinderMesh CylFn(float r, float h, float top = -1);

    /// <summary>True when the object got its own model (the shape switch is skipped).</summary>
    static bool DetailModel(string id, Vector3 size, Vector3 c0, float bottom, Func<Color, StandardMaterial3D> Mat,
                            StandardMaterial3D mat, StandardMaterial3D dark, PartFn Part, CylFn Cyl)
    {
        float L = size.X, H = size.Y, W = size.Z, top = bottom + H;
        BoxMesh Box(float x, float y, float z) => new() { Size = new Vector3(Mathf.Max(x, 0.005f), Mathf.Max(y, 0.005f), Mathf.Max(z, 0.005f)) };
        var black = Mat(new Color(0.08f, 0.08f, 0.09f));
        var steel = Mat(new Color(0.55f, 0.58f, 0.62f));
        var white = Mat(new Color(0.92f, 0.92f, 0.90f));
        var glass = Mat(new Color(1f, 0.95f, 0.7f));
        switch (id)
        {
            case "storm_drain_dirt":   // a big grate on the ground under a dome of dirt (the ball the export adds)
            {
                var steelBar = Mat(new Color(0.62f, 0.64f, 0.67f));
                Part(Box(L - 0.04f, 0.01f, W - 0.04f), new Vector3(0, bottom + 0.005f, 0), black);
                float fw = Mathf.Min(L, W) * 0.05f;
                foreach (float s in new[] { -1f, 1f })
                {
                    Part(Box(fw, 0.05f, W), new Vector3(s * (L / 2 - fw / 2), bottom + 0.025f, 0), steelBar);
                    Part(Box(L, 0.05f, fw), new Vector3(0, bottom + 0.025f, s * (W / 2 - fw / 2)), steelBar);
                }
                float r = Mathf.Min(L, W) / 2 + 0.15f;   // SceneExporter.StormDirt: half the short side + half a voxel
                var dome = new SphereMesh { ResourceName = DomeName, Radius = r, Height = r, IsHemisphere = true, RadialSegments = 24, Rings = 8 };
                Part(dome, new Vector3(0, bottom, 0), Mat(new Color(0.42f, 0.31f, 0.20f)));
                return true;
            }
            case "storm_drain": // the big grate: drawn like the grate
            case "grate":       // the game's grate (product owner's screenshot, 2026-12-11): a steel frame with a mesh of round
            case "grate_cover": // bars both ways; the drain also gets a dark hole under it. Low poly: 6-sided bars
            {
                var steelBar = Mat(new Color(0.62f, 0.64f, 0.67f));
                if (id is "grate" or "storm_drain") Part(Box(L - 0.04f, 0.01f, W - 0.04f), new Vector3(0, bottom + 0.005f, 0), black);
                float fw = Mathf.Min(L, W) * 0.05f;   // frame width
                foreach (float s in new[] { -1f, 1f })
                {
                    Part(Box(fw, H, W), new Vector3(s * (L / 2 - fw / 2), c0.Y, 0), steelBar);
                    Part(Box(L, H, fw), new Vector3(0, c0.Y, s * (W / 2 - fw / 2)), steelBar);
                }
                float br = Mathf.Min(H * 0.3f, 0.008f), il = L - 2 * fw, iw = W - 2 * fw;
                CylinderMesh Bar(float len) => new() { TopRadius = br, BottomRadius = br, Height = len, RadialSegments = 6, Rings = 1 };
                int nx = il >= iw ? 13 : 10, nz = il >= iw ? 10 : 13;   // the game's mesh: 13 x 10 openings
                for (int i = 1; i < nx; i++)   // bars across the width, lower layer
                    Part(Bar(iw), new Vector3(-il / 2 + il * i / nx, c0.Y - br, 0), steelBar, new Vector3(90, 0, 0));
                for (int i = 1; i < nz; i++)   // bars along the length, upper layer
                    Part(Bar(il), new Vector3(0, c0.Y + br, -iw / 2 + iw * i / nz), steelBar, new Vector3(0, 0, 90));
                return true;
            }
            case "pump_mk2":
            case "pump_mk3":
            case "pump_mk4":
            case "pump":        // the game's submersible pump (product owner's screenshots, 2026-12-11): a ring on the ground,
            {                   // four legs up to the intake plate, the coloured lower housing, a steel body, a coloured band,
                                // a cap with a carry handle, the corrugated hose leaving the housing low on one side
                float R = Mathf.Min(L, W) / 2, r = R * 0.52f;
                float plateY = bottom + H * 0.2f;
                var ring = new TorusMesh { InnerRadius = R - 0.025f, OuterRadius = R, Rings = 32, RingSegments = 8 };
                Part(ring, new Vector3(0, bottom + 0.0125f, 0), mat);
                Part(Cyl(R * 0.78f, 0.015f), new Vector3(0, plateY, 0), mat);   // the intake plate
                float legH = plateY - bottom, rIn = R * 0.74f, tilt = Mathf.RadToDeg(Mathf.Atan2(R - 0.0125f - rIn, legH));
                for (int i = 0; i < 4; i++)
                {
                    float phi = 45 + 90 * i, a = Mathf.DegToRad(phi), mid = (R - 0.0125f + rIn) / 2;
                    Part(Box(0.022f, legH / Mathf.Cos(Mathf.DegToRad(tilt)), 0.012f),
                         new Vector3(mid * Mathf.Cos(a), bottom + legH / 2, -mid * Mathf.Sin(a)), mat, new Vector3(0, phi, tilt));
                }
                Part(Cyl(r * 1.4f, H * 0.26f, r * 1.02f), new Vector3(0, plateY + H * 0.13f, 0), mat);    // lower housing, flared like a bell
                Part(Cyl(r, H * 0.36f), new Vector3(0, plateY + H * 0.26f + H * 0.18f, 0), steel);        // the body
                float bandY = plateY + H * 0.62f;
                Part(Cyl(r * 1.06f, H * 0.08f), new Vector3(0, bandY + H * 0.04f, 0), mat);
                Part(Cyl(r * 0.95f, H * 0.06f), new Vector3(0, bandY + H * 0.11f, 0), steel);               // the cap
                float capTop = bandY + H * 0.14f;
                foreach (float s in new[] { -1f, 1f }) Part(Box(0.015f, top - capTop, 0.015f), new Vector3(s * r * 0.7f, (capTop + top) / 2, 0), black);
                Part(Box(r * 1.4f + 0.015f, 0.015f, 0.015f), new Vector3(0, top - 0.0075f, 0), black);       // handle bar
                // hose stub: out of the housing on the left (-Y, yellow; product owner's review 2026-12-12), ribbed like the game's
                float hy = plateY + H * 0.12f, hr = 0.03f;
                Part(Cyl(hr, R - r * 0.9f), new Vector3(0, hy, -(r * 0.9f + R) / 2), steel, new Vector3(90, 0, 0));
                for (int i = 0; i < 4; i++)
                    Part(Cyl(hr + 0.006f, 0.008f), new Vector3(0, hy, -(r * 1.15f + (R - r * 1.15f) * i / 3f)), dark, new Vector3(90, 0, 0));
                return true;
            }
            case "generator_small":
            case "generator":   // body in a tube frame, a dark control panel, an exhaust
            {
                Part(Box(L * 0.86f, H * 0.78f, W * 0.86f), new Vector3(0, bottom + H * 0.45f, 0));
                var tube = black;
                foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    Part(Box(0.03f, H, 0.03f), new Vector3(sx * (L / 2 - 0.015f), c0.Y, sz * (W / 2 - 0.015f)), tube);
                foreach (float sx in new[] { -1f, 1f })
                {
                    Part(Box(0.03f, 0.03f, W), new Vector3(sx * (L / 2 - 0.015f), top - 0.015f, 0), tube);
                    Part(Box(0.03f, 0.03f, W), new Vector3(sx * (L / 2 - 0.015f), bottom + 0.015f, 0), tube);
                }
                Part(Box(0.01f, H * 0.3f, W * 0.4f), new Vector3(L * 0.43f + 0.006f, bottom + H * 0.5f, -W * 0.15f), dark);
                foreach (int i in new[] { 0, 1, 2 }) Part(Box(0.02f, 0.05f, 0.05f), new Vector3(L * 0.43f + 0.012f, bottom + H * 0.42f, W * (0.05f + 0.1f * i)), black);   // outlets
                Part(Cyl(0.025f, 0.12f), new Vector3(-L * 0.25f, top - 0.02f, W * 0.3f), steel);
                return true;
            }
            case "bucket":      // wider at the top, a rim and a handle
            {
                float r = Mathf.Min(L, W) / 2;
                Part(Cyl(r * 0.8f, H * 0.92f, r * 0.97f), new Vector3(0, bottom + H * 0.46f, 0));
                Part(Cyl(r, 0.025f), new Vector3(0, top - H * 0.08f, 0), dark);
                Part(Cyl(r * 0.9f, 0.01f), new Vector3(0, top - H * 0.09f + 0.013f, 0), black);   // the opening
                Part(Cyl(0.008f, r * 2f), new Vector3(0, top + 0.04f, 0), steel, new Vector3(90, 0, 0));
                return true;
            }
            case "wrench":      // a long handle with an open jaw at one end
            {
                Part(Box(L * 0.75f, H, W * 0.35f), new Vector3(-L * 0.12f, c0.Y, 0));
                foreach (float s in new[] { -1f, 1f }) Part(Box(L * 0.18f, H, W * 0.2f), new Vector3(L * 0.38f, c0.Y, s * W * 0.3f));
                Part(Box(L * 0.05f, H, W * 0.8f), new Vector3(L * 0.27f, c0.Y, 0));
                return true;
            }
            case "rake":        // lying flat: a long handle along the width, the head with teeth at one end
            {
                Part(Cyl(0.014f, W * 0.85f), new Vector3(0, c0.Y, W * 0.07f), mat, new Vector3(90, 0, 0));
                Part(Box(L, 0.03f, 0.04f), new Vector3(0, c0.Y, -W / 2 + 0.06f), dark);
                int teeth = 10;
                for (int i = 0; i < teeth; i++)
                    Part(Box(0.008f, 0.008f, 0.06f), new Vector3(-L / 2 + L * (i + 0.5f) / teeth, c0.Y, -W / 2 + 0.02f), dark);
                return true;
            }
            case "utility_box": // the red power box: a door seam, a lever and a warning sign on the front (+z = Unreal +Y)
            {
                Part(Box(L, H, W), c0);
                float front = W / 2 + 0.004f;
                Part(Box(0.006f, H * 0.9f, 0.006f), new Vector3(0, c0.Y, front), dark);
                Part(Box(L * 0.9f, 0.006f, 0.006f), new Vector3(0, top - H * 0.05f, front), dark);
                Part(Box(0.05f, 0.12f, 0.05f), new Vector3(L * 0.32f, c0.Y + H * 0.1f, front + 0.025f), black);   // the switch
                Part(Box(0.12f, 0.12f, 0.004f), new Vector3(-L * 0.25f, c0.Y + H * 0.22f, front + 0.002f), Mat(new Color(0.95f, 0.8f, 0.15f)));
                return true;
            }
            case "road_closed": // a barrier board with red and white stripes on two A-frames
            {
                float boardH = H * 0.3f;
                int stripes = 6;
                for (int i = 0; i < stripes; i++)
                    Part(Box(L / stripes, boardH, 0.03f), new Vector3(-L / 2 + L * (i + 0.5f) / stripes, top - boardH / 2, 0), i % 2 == 0 ? mat : white);
                float a = Mathf.RadToDeg(Mathf.Atan2(W / 2, H)), leg = Mathf.Sqrt(W * W / 4 + H * H);
                foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    Part(Box(0.04f, leg, 0.04f), new Vector3(sx * L * 0.42f, c0.Y, sz * W / 4), white, new Vector3(sz * a, 0, 0));
                return true;
            }
            case "pallets":     // a stack of pallets: deck boards on three runners each
            {
                int n = Math.Max(1, (int)Mathf.Round(H / 0.15f));
                float h = H / n;
                for (int i = 0; i < n; i++)
                {
                    float y0 = bottom + i * h;
                    for (int b = 0; b < 5; b++)
                        Part(Box(L, 0.025f, W / 5 * 0.75f), new Vector3(0, y0 + h - 0.0125f, -W / 2 + W * (b + 0.5f) / 5), mat);
                    foreach (float z in new[] { -W / 2 + 0.05f, 0, W / 2 - 0.05f })
                        Part(Box(L, h - 0.03f, 0.09f), new Vector3(0, y0 + (h - 0.03f) / 2, z), dark);
                }
                return true;
            }
            case "hydrant":     // body, a dome cap, side nozzles, a foot flange
            {
                float r = Mathf.Min(L, W) / 2 * 0.7f, h = H * 0.68f;
                Part(Cyl(r * 1.35f, 0.05f), new Vector3(0, bottom + 0.025f, 0), dark);
                Part(Cyl(r, h), new Vector3(0, bottom + h / 2, 0));
                Part(new SphereMesh { Radius = r * 1.05f, Height = r * 1.4f }, new Vector3(0, bottom + h, 0));
                Part(Cyl(0.02f, 0.06f), new Vector3(0, bottom + h + r * 0.75f, 0), dark);
                foreach (float s in new[] { -1f, 1f }) Part(Cyl(r * 0.35f, W * 0.3f), new Vector3(0, bottom + h * 0.72f, s * (r + W * 0.1f)), dark, new Vector3(90, 0, 0));
                Part(Cyl(r * 0.45f, 0.1f), new Vector3(r + 0.04f, bottom + h * 0.6f, 0), dark, new Vector3(0, 0, 90));
                return true;
            }
            case "construction_light":   // a light mast on three legs, two lamp heads at the top
            {
                float mastH = H * 0.85f;
                Part(Cyl(0.025f, mastH), new Vector3(0, bottom + mastH / 2, 0), dark);
                for (int i = 0; i < 3; i++)
                {
                    float ang = i * 120f;
                    var dir = new Vector3(Mathf.Cos(Mathf.DegToRad(ang)), 0, Mathf.Sin(Mathf.DegToRad(ang)));
                    float spread = Mathf.Min(L, W) * 0.45f, legH = H * 0.35f, len = Mathf.Sqrt(spread * spread + legH * legH);
                    Part(Cyl(0.015f, len), dir * spread / 2 + new Vector3(0, bottom + legH / 2, 0), dark,
                         new Vector3(0, -ang, Mathf.RadToDeg(Mathf.Atan2(spread, legH))));
                }
                Part(Box(L * 0.9f, 0.04f, 0.04f), new Vector3(0, top - H * 0.12f, 0), dark);
                foreach (float s in new[] { -1f, 1f })
                {
                    Part(Box(L * 0.35f, H * 0.16f, 0.1f), new Vector3(s * L * 0.25f, top - H * 0.08f, 0), mat);
                    Part(Box(L * 0.3f, H * 0.12f, 0.01f), new Vector3(s * L * 0.25f, top - H * 0.08f, -0.055f), glass);
                }
                return true;
            }
            case "concrete_pipe":   // hollow: dark openings at both ends
            case "storage_pipe":
            {
                float r = Mathf.Min(H, W) / 2;
                Part(Cyl(r, L), new Vector3(0, bottom + r, 0), mat, new Vector3(0, 0, 90));
                foreach (float s in new[] { -1f, 1f })
                    Part(Cyl(r * 0.8f, 0.01f), new Vector3(s * (L / 2 + 0.004f), bottom + r, 0), black, new Vector3(0, 0, 90));
                return true;
            }
            // ---------------- survey assets
            case "shovel":      // upright: a handle with a grip, the blade at the bottom
                Part(Cyl(0.018f, H * 0.75f), new Vector3(0, top - H * 0.375f, 0));
                Part(Box(L * 0.9f, 0.025f, 0.025f), new Vector3(0, top - 0.01f, 0), dark);
                Part(Box(L, H * 0.25f, W * 0.5f), new Vector3(0, bottom + H * 0.125f, 0), steel);
                return true;
            case "sandbag":     // a stuffed sack: a rounded slab, tied at one end
                Part(Box(L * 0.92f, H * 0.8f, W * 0.86f), new Vector3(0, bottom + H * 0.4f, 0));
                Part(Box(L * 0.75f, H * 0.95f, W * 0.7f), new Vector3(0, bottom + H * 0.475f, 0));
                Part(Box(L * 0.4f, H * 0.4f, W * 0.08f), new Vector3(0, bottom + H * 0.5f, W * 0.47f), dark);
                return true;
            case "squeegee":    // lying flat: a rubber bar along the length at one end, the handle along the width
                Part(Box(L, H, 0.06f), new Vector3(0, c0.Y, -W / 2 + 0.03f), black);
                Part(Cyl(0.014f, W * 0.95f), new Vector3(0, c0.Y, 0.03f), mat, new Vector3(90, 0, 0));
                return true;
            case "water_vacuum": // a tank on wheels with a hose wand
                Part(Cyl(Mathf.Min(L, W) * 0.45f, H * 0.6f), new Vector3(0, bottom + H * 0.32f, 0));
                Part(Cyl(Mathf.Min(L, W) * 0.47f, 0.04f), new Vector3(0, bottom + H * 0.63f, 0), dark);
                Part(Cyl(0.02f, H * 0.5f), new Vector3(L * 0.35f, bottom + H * 0.7f, 0), black, new Vector3(0, 0, -20));
                return true;
            case "inflatable_barrier":   // the folded tube: three flattened layers
                for (int i = 0; i < 3; i++) Part(Box(L * (0.95f - i * 0.08f), H / 3 * 0.9f, W * (0.95f - i * 0.05f)), new Vector3(0, bottom + H / 6 + i * H / 3, 0));
                return true;
            case "site_light":  // a small tripod with one lamp head
                Part(Cyl(0.02f, H * 0.85f), new Vector3(0, bottom + H * 0.43f, 0), dark);
                for (int i = 0; i < 3; i++)
                {
                    float a = i * 120f; var d = new Vector3(Mathf.Cos(Mathf.DegToRad(a)), 0, Mathf.Sin(Mathf.DegToRad(a)));
                    Part(Cyl(0.012f, H * 0.4f), d * Mathf.Min(L, W) * 0.2f + new Vector3(0, bottom + H * 0.18f, 0), dark, new Vector3(0, -a, 30));
                }
                Part(Box(L * 0.45f, H * 0.16f, 0.12f), new Vector3(0, top - H * 0.08f, 0));
                Part(Box(L * 0.4f, H * 0.12f, 0.01f), new Vector3(0, top - H * 0.08f, -0.065f), glass);
                return true;
            case "crate_pile":  // cardboard boxes and a crate
                Part(Box(L * 0.45f, H * 0.5f, W * 0.55f), new Vector3(-L * 0.25f, bottom + H * 0.25f, -W * 0.2f));
                Part(Box(L * 0.4f, H * 0.42f, W * 0.5f), new Vector3(L * 0.25f, bottom + H * 0.21f, W * 0.2f));
                Part(Box(L * 0.35f, H * 0.4f, W * 0.4f), new Vector3(-L * 0.15f, bottom + H * 0.7f, -W * 0.15f));
                Part(Box(L * 0.45f, H * 0.26f, W * 0.45f), new Vector3(L * 0.25f, bottom + H * 0.55f, W * 0.2f), Mat(new Color(0.55f, 0.42f, 0.28f)));
                return true;
            case "wheelbarrow": // a tray on one front wheel, two handles at the back
                Part(Box(L * 0.5f, H * 0.4f, W), new Vector3(L * 0.05f, bottom + H * 0.7f, 0));
                Part(Cyl(H * 0.26f, W * 0.2f), new Vector3(L * 0.38f, bottom + H * 0.26f, 0), black, new Vector3(90, 0, 0));
                foreach (float sz in new[] { -1f, 1f })
                {
                    Part(Box(L * 0.75f, 0.035f, 0.035f), new Vector3(-L * 0.1f, bottom + H * 0.5f, sz * W * 0.4f), steel);
                    Part(Box(0.035f, H * 0.5f, 0.035f), new Vector3(-L * 0.05f, bottom + H * 0.25f, sz * W * 0.4f), steel);
                }
                return true;
            case "police_car":  // a car body, a cabin, wheels; light bar on the roof
            case "car":
            case "passenger_van":
            {
                bool van = id == "passenger_van";
                float wr = H * (van ? 0.15f : 0.2f), body = H * (van ? 0.45f : 0.42f);
                Part(Box(L, body, W * 0.96f), new Vector3(0, bottom + wr * 0.9f + body / 2, 0));
                float cabL = van ? L * 0.85f : L * 0.5f, cabH = H - wr * 0.9f - body;
                Part(Box(cabL, cabH, W * 0.86f), new Vector3(van ? -L * 0.05f : -L * 0.05f, top - cabH / 2, 0));
                Part(Box(cabL * 1.01f, cabH * 0.55f, W * 0.88f), new Vector3(van ? -L * 0.05f : -L * 0.05f, top - cabH * 0.45f, 0), Mat(new Color(0.25f, 0.32f, 0.40f)));
                foreach (float wx in new[] { -L * 0.32f, L * 0.32f })
                foreach (float wz in new[] { -W * 0.42f, W * 0.42f })
                    Part(Cyl(wr, W * 0.14f), new Vector3(wx, bottom + wr, wz), black, new Vector3(90, 0, 0));
                if (id == "police_car")
                {
                    Part(Box(0.25f, 0.08f, W * 0.3f), new Vector3(-L * 0.05f, top + 0.04f, -W * 0.15f), Mat(new Color(0.9f, 0.1f, 0.1f)));
                    Part(Box(0.25f, 0.08f, W * 0.3f), new Vector3(-L * 0.05f, top + 0.04f, W * 0.15f), Mat(new Color(0.1f, 0.3f, 0.95f)));
                    Part(Box(L * 0.5f, body * 0.3f, W * 0.97f), new Vector3(0, bottom + wr * 0.9f + body * 0.45f, 0), Mat(new Color(0.08f, 0.08f, 0.1f)));
                }
                return true;
            }
            case "fountain":    // a round basin, a middle bowl and a top bowl on a column, water in the bowls
            {
                float r = Mathf.Min(L, W) / 2;
                var water = Mat(new Color(0.35f, 0.6f, 0.85f));
                Part(Cyl(r, H * 0.1f), new Vector3(0, bottom + H * 0.05f, 0));
                Part(Cyl(r * 0.92f, 0.02f), new Vector3(0, bottom + H * 0.1f, 0), water);
                Part(Cyl(r * 0.08f, H * 0.75f), new Vector3(0, bottom + H * 0.45f, 0));
                Part(Cyl(r * 0.3f, H * 0.06f, r * 0.15f), new Vector3(0, bottom + H * 0.45f, 0));
                Part(Cyl(r * 0.18f, H * 0.05f, r * 0.08f), new Vector3(0, bottom + H * 0.65f, 0));
                Part(new SphereMesh { Radius = r * 0.06f, Height = r * 0.12f }, new Vector3(0, top - r * 0.06f, 0));
                return true;
            }
            case "bulldozer":   // two tracks, the body, a cab, the blade at the front
                foreach (float sz in new[] { -1f, 1f }) Part(Box(L * 0.75f, H * 0.25f, W * 0.22f), new Vector3(-L * 0.05f, bottom + H * 0.125f, sz * W * 0.39f), black);
                Part(Box(L * 0.6f, H * 0.3f, W * 0.6f), new Vector3(-L * 0.08f, bottom + H * 0.4f, 0));
                Part(Box(L * 0.3f, H * 0.4f, W * 0.5f), new Vector3(-L * 0.22f, top - H * 0.2f, 0));
                Part(Box(L * 0.31f, H * 0.25f, W * 0.52f), new Vector3(-L * 0.22f, top - H * 0.17f, 0), Mat(new Color(0.25f, 0.32f, 0.40f)));
                Part(Box(L * 0.05f, H * 0.35f, W), new Vector3(L * 0.45f, bottom + H * 0.18f, 0), dark);
                return true;
            case "windmill":    // four legs leaning in, the fan wheel and tail vane on top (pivot under the tower)
            {
                float top0 = top - H * 0.18f, sp = Mathf.Min(L, W) * 0.3f;
                foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    float lean = Mathf.RadToDeg(Mathf.Atan2(sp * 0.8f, top0 - bottom));
                    Part(Box(0.08f, top0 - bottom, 0.08f), new Vector3(sx * sp * 0.6f, (top0 + bottom) / 2, sz * sp * 0.6f), dark, new Vector3(-sz * lean, 0, sx * lean));
                }
                Part(Cyl(Mathf.Min(H * 0.17f, W * 0.42f), 0.08f), new Vector3(L * 0.1f, top - H * 0.17f, 0), mat, new Vector3(0, 0, 90));
                Part(Box(L * 0.35f, 0.5f, 0.03f), new Vector3(-L * 0.2f, top - H * 0.17f, 0), mat);
                return true;
            }
            case "water_depot": // a round tank on four legs
            {
                float r = Mathf.Min(L, W) / 2 * 0.95f;
                Part(Cyl(r, H * 0.55f), new Vector3(0, top - H * 0.275f, 0));
                Part(Cyl(r * 1.02f, 0.04f), new Vector3(0, top - H * 0.15f, 0), dark);
                foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    Part(Box(0.08f, H * 0.45f, 0.08f), new Vector3(sx * r * 0.6f, bottom + H * 0.225f, sz * r * 0.6f), dark);
                return true;
            }
            case "street_light": // the tall city light (product owner's screenshot, 2026-12-11): a tapered grey pole on a base
            {                    // plate with an access hatch, a collar at the top, a short arm and a flat round head (orange lens)
                // measured box: pole at Unreal (0, 0); the box spans Unreal Y -28..115, so the pole sits at z = -(centre Y)
                float pz = -(W / 2 - 0.277f), headR = Mathf.Min(L, W) / 2 * 0.95f, headZ = W / 2 - headR;
                var grey = Mat(new Color(0.42f, 0.42f, 0.43f));
                Part(Box(0.42f, 0.05f, 0.42f), new Vector3(0, bottom + 0.025f, pz), grey);                       // base plate
                foreach (float sx in new[] { -1f, 1f }) foreach (float sz in new[] { -1f, 1f })
                    Part(Cyl(0.025f, 0.05f), new Vector3(sx * 0.15f, bottom + 0.07f, pz + sz * 0.15f), dark);   // bolts
                float poleH = H - 0.25f;
                Part(Cyl(0.11f, poleH, 0.06f), new Vector3(0, bottom + 0.05f + poleH / 2, pz), grey);           // tapered pole
                Part(Box(0.05f, 0.35f, 0.12f), new Vector3(0.11f, bottom + 0.55f, pz), grey);                    // access hatch
                float headY = top - 0.12f;
                Part(Cyl(0.075f, 0.16f), new Vector3(0, headY, pz), grey);                                       // collar
                Part(Box(0.08f, 0.08f, headZ - pz), new Vector3(0, headY, (pz + headZ) / 2), grey);              // short arm
                Part(Cyl(headR, 0.2f), new Vector3(0, headY, headZ), grey);                                     // round head
                Part(Cyl(headR * 0.85f, 0.01f), new Vector3(0, headY - 0.1f - 0.005f, headZ), Mat(new Color(0.95f, 0.45f, 0.2f)));   // lens
                return true;
            }
            case "townsquare_light": // the wall arm only, inside its box (no pole or guide): mount plate on the +z side (Unreal +Y,
            {                        // the wall), the arm rising out along -z to the flat cobra head, a brace rod above it
                float back = W / 2, front = -W / 2;
                Part(Box(0.12f, H * 0.7f, 0.03f), new Vector3(0, c0.Y, back - 0.015f), dark);                     // mount plate
                var armStart = new Vector3(0, bottom + H * 0.15f, back - 0.03f);
                var armEnd = new Vector3(0, top - H * 0.25f, front + W * 0.32f);
                var d = armEnd - armStart;
                Part(Box(0.06f, 0.06f, d.Length()), (armStart + armEnd) / 2, mat, new Vector3(Mathf.RadToDeg(Mathf.Atan2(d.Y, -d.Z)), 0, 0));   // arm
                Part(Box(L * 0.9f, H * 0.22f, W * 0.3f), new Vector3(0, top - H * 0.2f, front + W * 0.16f), mat);    // head
                Part(Box(L * 0.6f, 0.01f, W * 0.24f), new Vector3(0, top - H * 0.31f - 0.006f, front + W * 0.16f), glass);   // lens
                var rodStart = new Vector3(0, top - H * 0.05f, back - 0.03f);
                var rodEnd = new Vector3(0, top - H * 0.2f, (back + front) / 2);
                var r = rodEnd - rodStart;
                Part(Box(0.015f, 0.015f, r.Length()), (rodStart + rodEnd) / 2, steel, new Vector3(Mathf.RadToDeg(Mathf.Atan2(r.Y, -r.Z)), 0, 0));   // brace rod
                return true;
            }
            case "fridge":      // a tall box, freezer seam, handles; the game's doors are on its -X side, hinged at -Y
            {
                float f = -L / 2;
                Part(Box(L, H, W), c0);
                Part(Box(0.01f, 0.01f, W * 0.95f), new Vector3(f - 0.005f, top - H * 0.31f, 0), dark);
                Part(Box(0.03f, H * 0.2f, 0.03f), new Vector3(f - 0.02f, top - H * 0.45f, W * 0.4f), steel);
                Part(Box(0.03f, H * 0.1f, 0.03f), new Vector3(f - 0.02f, top - H * 0.15f, W * 0.4f), steel);
                return true;
            }
            case "tv":          // a thin screen on a foot
                Part(Box(L * 0.3f, H * 0.82f, W), new Vector3(0, top - H * 0.41f, 0));
                Part(Box(0.005f, H * 0.75f, W * 0.95f), new Vector3(L * 0.15f + 0.003f, top - H * 0.41f, 0), black);
                Part(Box(L, 0.02f, W * 0.3f), new Vector3(0, bottom + 0.01f, 0), dark);
                Part(Box(0.04f, H * 0.18f, 0.06f), new Vector3(0, bottom + H * 0.09f, 0), dark);
                return true;
            case "radio":       // a box with a speaker and an antenna
                Part(Box(L, H, W), c0);
                Part(Cyl(H * 0.3f, 0.01f), new Vector3(L / 2 + 0.005f, c0.Y, -W * 0.2f), black, new Vector3(0, 0, 90));
                Part(Cyl(0.004f, H * 1.2f), new Vector3(0, top + H * 0.6f, W * 0.35f), steel, new Vector3(20, 0, 0));
                return true;
            case "safe":        // a heavy box with a dial and a handle on the door
                Part(Box(L, H, W), c0);
                Part(Cyl(W * 0.1f, 0.03f), new Vector3(L / 2 + 0.015f, c0.Y + H * 0.1f, 0), steel, new Vector3(0, 0, 90));
                Part(Box(0.04f, 0.04f, W * 0.3f), new Vector3(L / 2 + 0.02f, c0.Y - H * 0.1f, 0), steel);
                return true;
            case "flood_lights": // a generator trailer on two wheels with a mast and a lamp panel
                Part(Box(L * 0.55f, H * 0.3f, W * 0.9f), new Vector3(0, bottom + H * 0.25f, 0));
                foreach (float sz in new[] { -1f, 1f }) Part(Cyl(H * 0.09f, W * 0.1f), new Vector3(0, bottom + H * 0.09f, sz * W * 0.45f), black, new Vector3(90, 0, 0));
                Part(Box(L * 0.45f, 0.05f, 0.05f), new Vector3(L * 0.45f - L * 0.225f + L * 0.05f, bottom + H * 0.15f, 0), dark);   // tow bar
                Part(Cyl(0.04f, H * 0.6f), new Vector3(-L * 0.15f, bottom + H * 0.7f, 0), dark);
                Part(Box(0.12f, H * 0.14f, W * 0.9f), new Vector3(-L * 0.15f, top - H * 0.07f, 0), mat);
                Part(Box(0.01f, H * 0.11f, W * 0.85f), new Vector3(-L * 0.15f + 0.065f, top - H * 0.07f, 0), glass);
                return true;
            case "hanging_light": // a cord down from the pivot and a lamp shade at the bottom
                Part(Cyl(0.006f, H * 0.8f), new Vector3(0, top - H * 0.4f, 0), black);
                Part(Cyl(Mathf.Min(L, W) * 0.15f, H * 0.18f, Mathf.Min(L, W) * 0.48f), new Vector3(0, bottom + H * 0.09f, 0), mat, new Vector3(180, 0, 0));
                Part(new SphereMesh { Radius = 0.05f, Height = 0.1f }, new Vector3(0, bottom + 0.04f, 0), glass);
                return true;
        }
        return false;
    }
}
