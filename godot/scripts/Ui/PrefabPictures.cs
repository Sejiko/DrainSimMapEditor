using System;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// Hand-drawn icon pictures for game objects whose plain shape (a box, a slab) says nothing: tools, water pieces,
/// vehicles, buildings. Coordinates are in units of `u` around the icon centre `m`, y down; pictures stay within about
/// ±1.3 u. Returns false for prefabs without a picture (the shape is drawn instead).
/// </summary>
public static class PrefabPictures
{
    static readonly Color Water = new(0.35f, 0.65f, 1f), WaterDark = new(0.16f, 0.36f, 0.72f), Steel = new(0.62f, 0.65f, 0.70f),
        SteelDark = new(0.32f, 0.34f, 0.38f), Wood = new(0.66f, 0.49f, 0.30f), WoodDark = new(0.45f, 0.32f, 0.19f),
        Tyre = new(0.10f, 0.10f, 0.11f), Glass = new(0.70f, 0.85f, 0.95f), Lamp = new(1f, 0.92f, 0.60f), Mud = new(0.40f, 0.29f, 0.17f),
        Leaf = new(0.80f, 0.55f, 0.15f), LeafGreen = new(0.45f, 0.62f, 0.22f), Ink = new(0, 0, 0, 0.35f);

    public static bool Draw(CanvasItem ci, Prefab p, Vector2 m, float u, Color c)
    {
        Vector2 At(float x, float y) => m + new Vector2(x, y) * u;
        void Poly(Color col, params (float X, float Y)[] pts) => ci.DrawColoredPolygon(pts.Select(q => At(q.X, q.Y)).ToArray(), col);
        void Stroke(Color col, float w, params (float X, float Y)[] pts) => ci.DrawPolyline(pts.Select(q => At(q.X, q.Y)).ToArray(), col, w * u, true);
        void Rect(float x, float y, float w, float h, Color col) => ci.DrawRect(new Rect2(At(x, y), new Vector2(w, h) * u), col);
        void Frame(float x, float y, float w, float h, Color col, float lw = 0.06f) => ci.DrawRect(new Rect2(At(x, y), new Vector2(w, h) * u), col, false, lw * u);
        void Dot(float x, float y, float r, Color col) => ci.DrawCircle(At(x, y), r * u, col);
        void Ring(float x, float y, float r, Color col, float w) => ci.DrawArc(At(x, y), r * u, 0, Mathf.Tau, 32, col, w * u, true);
        void Arc(float x, float y, float r, float a0, float a1, Color col, float w) => ci.DrawArc(At(x, y), r * u, Mathf.DegToRad(a0), Mathf.DegToRad(a1), 24, col, w * u, true);
        void Wheel(float x, float y, float r) { Dot(x, y, r, Tyre); Dot(x, y, r * 0.45f, Steel); }
        void Drop(float x, float y, float s, Color col)
        {
            Dot(x, y, s, col);
            Poly(col, (x - s * 0.92f, y - s * 0.35f), (x, y - s * 2.1f), (x + s * 0.92f, y - s * 0.35f));
            Dot(x - s * 0.35f, y - s * 0.2f, s * 0.28f, Colors.White with { A = 0.6f });
        }
        void Wave(float y, float amp, Color col, float w)
        {
            var pts = new (float, float)[17];
            for (int i = 0; i <= 16; i++) { float x = -1.15f + i * 2.3f / 16; pts[i] = (x, y + Mathf.Sin(x * 5.5f) * amp); }
            Stroke(col, w, pts);
        }
        void Box3(float x, float y, float w, float h, float d, Color col)   // a small box: front, top and side
        {
            Poly(col.Lightened(0.25f), (x, y), (x + d, y - d), (x + w + d, y - d), (x + w, y));
            Poly(col.Darkened(0.3f), (x + w, y), (x + w + d, y - d), (x + w + d, y + h - d), (x + w, y + h));
            Rect(x, y, w, h, col);
            Frame(x, y, w, h, Ink, 0.04f);
        }
        void Grate(float x, float y, float w, float h)
        {
            Rect(x, y, w, h, SteelDark);
            for (int i = 0; i < 5; i++) Rect(x + w * (0.12f + i * 0.17f), y + h * 0.15f, w * 0.08f, h * 0.7f, Tyre);
            Frame(x, y, w, h, Steel, 0.09f);
        }
        void Car(Color body, float roof = 0)
        {
            Poly(body, (-1.25f, 0.45f), (-1.25f, 0.05f), (-1.05f, -0.1f), (-0.55f - roof * 0.2f, -0.12f), (-0.35f, -0.6f), (0.55f + roof, -0.6f),
                 (0.8f + roof, -0.12f), (1.2f, -0.05f), (1.25f, 0.45f));
            Poly(Glass, (-0.25f, -0.15f), (-0.1f, -0.5f), (0.2f + roof * 0.5f, -0.5f), (0.2f + roof * 0.5f, -0.15f));
            Poly(Glass, (0.3f + roof * 0.5f, -0.15f), (0.3f + roof * 0.5f, -0.5f), (0.5f + roof, -0.5f), (0.7f + roof, -0.15f));
            Rect(-1.25f, 0.2f, 2.5f, 0.08f, body.Darkened(0.3f));
            Wheel(-0.7f, 0.45f, 0.28f); Wheel(0.75f, 0.45f, 0.28f);
        }

        switch (p.Id)
        {
            // ---- water
            case "water_source":
                Rect(-1.1f, -1.0f, 1.25f, 0.34f, Steel); Rect(-0.05f, -1.0f, 0.4f, 0.62f, Steel);
                Rect(-0.15f, -1.12f, 0.12f, 0.12f, SteelDark); Rect(-0.35f, -1.2f, 0.5f, 0.1f, Color.FromHtml("#c0392b"));
                Drop(0.15f, -0.05f, 0.17f, Water); Drop(0.15f, 0.6f, 0.22f, Water);
                Stroke(WaterDark, 0.08f, (-0.9f, 1.0f), (1.0f, 1.0f));
                return true;
            case "flood_inflow":
                Wave(0.15f, 0.12f, WaterDark, 0.16f); Wave(0.55f, 0.12f, Water, 0.16f); Wave(0.95f, 0.12f, Water.Lightened(0.2f), 0.14f);
                Stroke(Colors.White, 0.16f, (0f, -0.25f), (0f, -1.15f)); Poly(Colors.White, (-0.35f, -0.8f), (0f, -1.25f), (0.35f, -0.8f));
                return true;
            case "water_sink":
                Dot(0, 0.1f, 1.05f, WaterDark); Ring(0, 0.1f, 1.05f, Steel, 0.12f);
                Arc(0, 0.1f, 0.75f, 200, 470, Water, 0.12f); Arc(0, 0.1f, 0.45f, 20, 290, Water, 0.12f);
                Stroke(Colors.White, 0.14f, (0, -0.25f), (0, 0.35f)); Poly(Colors.White, (-0.25f, 0.2f), (0, 0.55f), (0.25f, 0.2f));
                return true;
            case "grate": case "grate_cover":
                Grate(-1.05f, -0.75f, 2.1f, 1.5f);
                if (p.Id == "grate") { Stroke(Water, 0.1f, (-0.5f, -1.05f), (-0.3f, -0.85f)); Stroke(Water, 0.1f, (0.5f, -1.05f), (0.3f, -0.85f)); }
                return true;
            case "clogged_drain":
                Grate(-1.05f, -0.65f, 2.1f, 1.4f);
                Poly(Mud, (-0.9f, 0.55f), (-0.6f, -0.2f), (-0.1f, -0.45f), (0.5f, -0.3f), (0.85f, 0.2f), (0.75f, 0.6f));
                foreach (var (x, y, a, col) in new[] { (-0.5f, 0.15f, 20f, Leaf), (0.1f, -0.1f, -30f, LeafGreen), (0.45f, 0.3f, 60f, Leaf), (-0.1f, 0.45f, -70f, Leaf.Darkened(0.2f)) })
                {
                    var d = Vector2.FromAngle(Mathf.DegToRad(a)) * 0.32f; var n = new Vector2(-d.Y, d.X) * 0.45f;
                    Poly(col, (x - d.X, y - d.Y), (x + n.X, y + n.Y), (x + d.X, y + d.Y), (x - n.X, y - n.Y));
                }
                return true;
            case "broken_pipe":
                Rect(-1.2f, -0.2f, 1.15f, 0.5f, Steel); Rect(0.15f, -0.2f, 1.05f, 0.5f, Steel);
                Rect(-1.2f, -0.12f, 2.4f, 0.1f, Steel.Lightened(0.3f));
                Poly(SteelDark, (-0.05f, -0.2f), (0.05f, 0.05f), (-0.05f, 0.3f), (0.15f, 0.3f), (0.15f, -0.2f));
                foreach (var a in new[] { -120f, -95f, -70f, -50f })
                {
                    var d = Vector2.FromAngle(Mathf.DegToRad(a));
                    Stroke(Water, 0.09f, (0.05f + d.X * 0.3f, -0.25f + d.Y * 0.3f), (0.05f + d.X * 1.0f, -0.25f + d.Y * 1.0f));
                }
                Dot(-0.6f, -1.0f, 0.08f, Water); Dot(0.75f, -0.95f, 0.08f, Water);
                return true;
            case "hydrant":
            {
                var red = Color.FromHtml("#c8352b");
                Rect(-0.75f, 1.0f, 1.5f, 0.18f, red.Darkened(0.35f));
                Rect(-0.45f, -0.55f, 0.9f, 1.6f, red); Rect(-0.3f, -0.55f, 0.15f, 1.6f, red.Lightened(0.2f));
                Dot(0, -0.55f, 0.45f, red); Rect(-0.55f, -0.62f, 1.1f, 0.18f, red.Darkened(0.2f));
                Rect(-0.12f, -1.12f, 0.24f, 0.2f, red.Darkened(0.2f));
                Rect(-0.82f, -0.05f, 0.4f, 0.36f, red.Darkened(0.15f)); Rect(0.42f, -0.05f, 0.4f, 0.36f, red.Darkened(0.15f));
                Dot(0, 0.15f, 0.2f, red.Darkened(0.3f));
                return true;
            }
            case "dam_wall":
                Rect(-1.2f, -0.8f, 2.4f, 1.7f, c);
                for (int row = 0; row < 5; row++)
                {
                    float y = -0.8f + row * 0.34f;
                    Rect(-1.2f, y, 2.4f, 0.04f, c.Darkened(0.35f));
                    for (float x = -1.2f + (row % 2 == 0 ? 0.3f : 0.6f); x < 1.2f; x += 0.6f) Rect(x, y, 0.04f, 0.34f, c.Darkened(0.35f));
                }
                Stroke(Tyre, 0.08f, (-0.1f, -0.8f), (0.1f, -0.35f), (-0.1f, 0.05f), (0.15f, 0.45f), (0f, 0.9f));
                Wave(1.05f, 0.06f, Water, 0.12f);
                return true;

            // ---- tools and machines
            case "wrench":
                Stroke(Steel, 0.32f, (-0.85f, 0.85f), (0.45f, -0.45f));
                Dot(0.6f, -0.6f, 0.45f, Steel); Poly(Color.FromHtml("#16364A"), (0.55f, -0.65f), (0.75f, -1.2f), (1.2f, -0.75f));
                Dot(-0.85f, 0.85f, 0.25f, Steel); Dot(-0.85f, 0.85f, 0.1f, SteelDark);
                return true;
            case "rake":
                Stroke(Wood, 0.14f, (-0.15f, 1.15f), (-0.15f, -0.55f));
                Rect(-1.05f, -0.72f, 1.8f, 0.2f, Steel);
                for (int i = 0; i < 8; i++) Rect(-1.0f + i * 0.237f, -0.52f, 0.09f, 0.4f, Steel);
                return true;
            case "shovel":
                Stroke(Wood, 0.14f, (-0.85f, -0.85f), (0.3f, 0.3f));
                Ring(-0.95f, -0.95f, 0.18f, WoodDark, 0.08f);
                Poly(Steel, (0.1f, 0.35f), (0.4f, 0.05f), (1.0f, 0.65f), (1.1f, 1.1f), (0.65f, 1.0f));
                Poly(Steel.Lightened(0.25f), (0.25f, 0.25f), (0.4f, 0.1f), (0.9f, 0.6f), (0.75f, 0.75f));
                return true;
            case "squeegee":
                Stroke(Wood, 0.13f, (-0.9f, -1.05f), (0.1f, 0.55f));
                Rect(-0.9f, 0.55f, 2.0f, 0.22f, c); Rect(-0.9f, 0.77f, 2.0f, 0.12f, Tyre);
                Wave(1.1f, 0.05f, Water, 0.1f);
                return true;
            case "bucket":
                Poly(c, (-0.75f, -0.5f), (0.75f, -0.5f), (0.55f, 0.95f), (-0.55f, 0.95f));
                Poly(c.Lightened(0.2f), (-0.55f, -0.5f), (-0.35f, -0.5f), (-0.3f, 0.95f), (-0.45f, 0.95f));
                PrefabIcon.DrawEllipse(ci, At(0, -0.5f), 0.75f * u, 0.22f * u, WaterDark);
                Arc(0, -0.5f, 0.75f, 180, 360, SteelDark, 0.07f);
                return true;
            case "sandbag":
                foreach (var (x, y) in new[] { (-0.55f, 0.45f), (0.55f, 0.45f), (0f, -0.25f) })
                {
                    PrefabIcon.DrawEllipse(ci, At(x, y), 0.62f * u, 0.36f * u, c);
                    PrefabIcon.DrawEllipse(ci, At(x - 0.1f, y - 0.1f), 0.42f * u, 0.18f * u, c.Lightened(0.2f));
                    Stroke(c.Darkened(0.35f), 0.05f, (x + 0.45f, y - 0.2f), (x + 0.45f, y + 0.2f));
                }
                return true;
            case "water_vacuum":
                Rect(-0.75f, -0.7f, 0.9f, 1.55f, c); Rect(-0.62f, -0.7f, 0.18f, 1.55f, c.Lightened(0.2f));
                PrefabIcon.DrawEllipse(ci, At(-0.3f, -0.7f), 0.45f * u, 0.15f * u, c.Darkened(0.25f));
                Wheel(-0.6f, 0.95f, 0.13f); Wheel(0f, 0.95f, 0.13f);
                Stroke(Tyre, 0.12f, (0.15f, -0.3f), (0.6f, -0.6f), (0.9f, -0.2f), (0.9f, 0.6f), (1.15f, 0.95f));
                return true;
            case "inflatable_barrier":
                Wave(0.95f, 0.05f, Water, 0.14f);
                Rect(-1.15f, -0.2f, 2.3f, 0.95f, c); Dot(-1.15f, 0.275f, 0.475f, c); Dot(1.15f, 0.275f, 0.475f, c);
                Rect(-1.15f, -0.05f, 2.3f, 0.12f, c.Lightened(0.3f));
                for (float x = -0.6f; x <= 0.6f; x += 0.6f) Rect(x, -0.2f, 0.05f, 0.95f, c.Darkened(0.3f));
                return true;
            case "pump": case "pump_mk2": case "pump_mk3": case "pump_mk4":
                Box3(-0.9f, -0.4f, 1.35f, 1.05f, 0.35f, c);
                Rect(-0.65f, -0.15f, 0.85f, 0.4f, c.Darkened(0.4f)); Dot(-0.45f, 0.05f, 0.1f, Lamp);
                Stroke(Tyre, 0.16f, (0.6f, 0.2f), (1.0f, 0.2f), (1.15f, 0.7f), (0.9f, 1.05f));
                Stroke(Tyre, 0.16f, (-0.9f, 0.3f), (-1.2f, 0.45f), (-1.2f, 1.0f));
                return true;
            case "generator": case "generator_small":
                Box3(-1.0f, -0.45f, 1.6f, 1.1f, 0.4f, c);
                Rect(-0.8f, -0.25f, 0.75f, 0.7f, c.Darkened(0.45f));
                Dot(-0.6f, 0.05f, 0.12f, Steel); Dot(-0.25f, 0.05f, 0.12f, Steel);
                Poly(Lamp, (0.3f, -0.3f), (0.05f, 0.15f), (0.25f, 0.15f), (0.1f, 0.5f), (0.45f, 0f), (0.25f, 0f), (0.4f, -0.3f));
                Wheel(-0.7f, 0.72f, 0.16f); Wheel(0.35f, 0.72f, 0.16f);
                return true;
            case "site_light":
                Stroke(SteelDark, 0.09f, (0, -0.55f), (0, 0.6f)); Stroke(SteelDark, 0.08f, (0, 0.5f), (-0.7f, 1.05f)); Stroke(SteelDark, 0.08f, (0, 0.5f), (0.7f, 1.05f));
                Dot(0, -0.8f, 0.6f, Lamp with { A = 0.25f });
                Rect(-0.45f, -1.1f, 0.9f, 0.6f, c); Rect(-0.35f, -1.0f, 0.7f, 0.4f, Lamp);
                return true;

            // ---- decoration
            case "road_closed":
            {
                var red = Color.FromHtml("#d0352a");
                Stroke(SteelDark, 0.1f, (-0.8f, -0.2f), (-0.95f, 1.05f)); Stroke(SteelDark, 0.1f, (0.8f, -0.2f), (0.95f, 1.05f));
                Rect(-1.2f, -0.85f, 2.4f, 0.75f, Colors.White);
                for (int i = 0; i < 5; i++) { float x = -1.2f + i * 0.55f; Poly(red, (x, -0.1f), (x + 0.3f, -0.85f), (Mathf.Min(x + 0.58f, 1.2f), -0.85f), (Mathf.Min(x + 0.28f, 1.2f), -0.1f)); }
                Frame(-1.2f, -0.85f, 2.4f, 0.75f, Ink, 0.05f);
                return true;
            }
            case "pallets":
                for (int k = 0; k < 3; k++)
                {
                    float y = 0.55f - k * 0.5f;
                    Rect(-1.15f, y, 2.3f, 0.12f, Wood);
                    foreach (float x in new[] { -1.05f, -0.12f, 0.8f }) Rect(x, y + 0.12f, 0.3f, 0.2f, WoodDark);
                    Rect(-1.15f, y + 0.32f, 2.3f, 0.08f, Wood.Darkened(0.15f));
                }
                return true;
            case "crate_pile":
                Box3(-1.15f, 0.05f, 0.95f, 0.85f, 0.25f, c); Box3(-0.05f, 0.15f, 0.85f, 0.75f, 0.25f, c.Darkened(0.1f));
                Box3(-0.7f, -0.75f, 0.85f, 0.8f, 0.25f, Wood);
                Stroke(c.Darkened(0.35f), 0.05f, (-0.7f, -0.35f), (0.15f, -0.35f));
                return true;
            case "wheelbarrow":
                Poly(c, (-1.15f, -0.45f), (0.75f, -0.45f), (0.45f, 0.35f), (-0.75f, 0.35f));
                Poly(c.Lightened(0.25f), (-1.15f, -0.45f), (0.75f, -0.45f), (0.68f, -0.3f), (-1.05f, -0.3f));
                Stroke(SteelDark, 0.08f, (-0.75f, 0.35f), (-0.9f, 0.95f)); Stroke(SteelDark, 0.08f, (0.3f, 0.3f), (1.2f, -0.15f));
                Wheel(0.55f, 0.7f, 0.32f);
                return true;
            case "car": Car(c); return true;
            case "police_car":
                Car(Colors.White);
                Rect(-0.35f, -0.62f, 1.0f, 0.06f, Tyre);
                Rect(-0.1f, -0.78f, 0.25f, 0.16f, new Color(0.2f, 0.4f, 1f)); Rect(0.15f, -0.78f, 0.25f, 0.16f, new Color(1f, 0.2f, 0.2f));
                Rect(-1.0f, 0.0f, 2.1f, 0.12f, new Color(0.15f, 0.25f, 0.55f));
                return true;
            case "passenger_van":
                Poly(c, (-1.25f, 0.45f), (-1.25f, -0.75f), (0.55f, -0.75f), (1.2f, -0.15f), (1.25f, 0.45f));
                Poly(Glass, (0.6f, -0.6f), (1.05f, -0.18f), (0.6f, -0.18f));
                for (float x = -1.1f; x < 0.4f; x += 0.5f) Rect(x, -0.6f, 0.4f, 0.35f, Glass);
                Wheel(-0.7f, 0.45f, 0.28f); Wheel(0.75f, 0.45f, 0.28f);
                return true;
            case "bulldozer":
                Rect(-1.0f, 0.35f, 1.7f, 0.5f, Tyre);
                for (float x = -0.8f; x < 0.7f; x += 0.4f) Dot(x, 0.6f, 0.15f, SteelDark);
                Rect(-0.9f, -0.2f, 1.45f, 0.55f, c); Rect(-0.75f, -0.9f, 0.8f, 0.7f, c); Rect(-0.62f, -0.78f, 0.55f, 0.42f, Glass);
                Poly(SteelDark, (0.75f, -0.35f), (1.25f, -0.45f), (1.25f, 0.85f), (0.85f, 0.85f));
                Stroke(SteelDark, 0.1f, (0.55f, 0.1f), (0.9f, 0.1f));
                return true;
            case "fountain":
                PrefabIcon.DrawEllipse(ci, At(0, 0.65f), 1.2f * u, 0.38f * u, c);
                PrefabIcon.DrawEllipse(ci, At(0, 0.55f), 1.0f * u, 0.26f * u, Water);
                Rect(-0.12f, -0.4f, 0.24f, 0.95f, c);
                Arc(-0.5f, -0.4f, 0.5f, 180, 360, Water, 0.1f); Arc(0.5f, -0.4f, 0.5f, 180, 360, Water, 0.1f);
                Stroke(Water, 0.1f, (0, -0.4f), (0, -1.15f));
                return true;
            case "utility_box":
                Box3(-0.75f, -0.85f, 1.3f, 1.75f, 0.3f, c);
                Frame(-0.62f, -0.72f, 1.04f, 1.5f, c.Darkened(0.35f), 0.05f);
                Poly(Lamp, (0.05f, -0.55f), (-0.3f, 0.1f), (-0.02f, 0.1f), (-0.2f, 0.6f), (0.32f, -0.1f), (0.04f, -0.1f), (0.2f, -0.55f));
                return true;
            case "fridge":
                Rect(-0.6f, -1.15f, 1.2f, 2.2f, c); Rect(-0.6f, -0.35f, 1.2f, 0.05f, c.Darkened(0.3f));
                Rect(0.35f, -0.95f, 0.08f, 0.45f, SteelDark); Rect(0.35f, -0.15f, 0.08f, 0.6f, SteelDark);
                Frame(-0.6f, -1.15f, 1.2f, 2.2f, Ink, 0.04f);
                return true;
            case "tv":
                Rect(-1.2f, -0.85f, 2.4f, 1.45f, Tyre); Rect(-1.08f, -0.73f, 2.16f, 1.21f, new Color(0.18f, 0.32f, 0.5f));
                Poly(new Color(0.35f, 0.55f, 0.8f), (-1.08f, -0.73f), (-0.2f, -0.73f), (-1.08f, 0.2f));
                Rect(-0.08f, 0.6f, 0.16f, 0.3f, SteelDark); Rect(-0.55f, 0.9f, 1.1f, 0.1f, SteelDark);
                return true;
            case "radio":
                Stroke(SteelDark, 0.06f, (0.5f, -0.45f), (0.95f, -1.15f));
                Rect(-1.1f, -0.45f, 2.2f, 1.25f, c.Lightened(0.15f)); Rect(-1.1f, -0.45f, 2.2f, 0.15f, SteelDark);
                Dot(-0.45f, 0.2f, 0.38f, SteelDark); Dot(-0.45f, 0.2f, 0.2f, Tyre);
                Rect(0.15f, -0.15f, 0.75f, 0.3f, Lamp); Dot(0.35f, 0.45f, 0.1f, Steel); Dot(0.7f, 0.45f, 0.1f, Steel);
                return true;
            case "safe":
                Box3(-0.9f, -0.85f, 1.5f, 1.75f, 0.3f, c.Lightened(0.15f));
                Ring(-0.15f, 0.0f, 0.38f, Steel, 0.08f); Dot(-0.15f, 0.0f, 0.12f, Steel);
                Rect(0.35f, -0.25f, 0.08f, 0.5f, Steel);
                return true;
            case "point_light":
                Dot(0, -0.2f, 1.15f, Lamp with { A = 0.22f });
                Dot(0, -0.3f, 0.6f, Lamp); Dot(-0.2f, -0.5f, 0.18f, Colors.White);
                Poly(Lamp.Darkened(0.1f), (-0.32f, 0.15f), (0.32f, 0.15f), (0.22f, 0.45f), (-0.22f, 0.45f));
                Rect(-0.22f, 0.45f, 0.44f, 0.35f, Steel);
                for (int i = 0; i < 3; i++) Rect(-0.22f, 0.52f + i * 0.1f, 0.44f, 0.03f, SteelDark);
                return true;
            case "hanging_light":
                Stroke(SteelDark, 0.06f, (0, -1.2f), (0, -0.35f));
                Poly(c.Lightened(0.2f), (-0.25f, -0.35f), (0.25f, -0.35f), (0.75f, 0.25f), (-0.75f, 0.25f));
                Poly(Lamp with { A = 0.25f }, (-0.75f, 0.25f), (0.75f, 0.25f), (1.15f, 1.15f), (-1.15f, 1.15f));
                Dot(0, 0.28f, 0.2f, Lamp);
                return true;
            case "flood_lights":
                Rect(-1.1f, 0.5f, 1.6f, 0.4f, c); Wheel(-0.3f, 0.95f, 0.18f);
                Stroke(SteelDark, 0.07f, (0.5f, 0.7f), (1.2f, 0.85f));
                Stroke(SteelDark, 0.1f, (-0.3f, 0.5f), (-0.3f, -0.75f));
                Dot(-0.3f, -0.95f, 0.75f, Lamp with { A = 0.2f });
                foreach (float x in new[] { -0.8f, -0.3f, 0.2f }) { Rect(x - 0.22f, -1.15f, 0.44f, 0.35f, SteelDark); Rect(x - 0.15f, -1.08f, 0.3f, 0.21f, Lamp); }
                return true;
            case "windmill":
                Poly(Wood, (-0.55f, 1.1f), (-0.15f, -0.35f), (0.15f, -0.35f), (0.55f, 1.1f), (0.38f, 1.1f), (0.05f, -0.15f), (-0.05f, -0.15f), (-0.38f, 1.1f));
                Stroke(WoodDark, 0.05f, (-0.42f, 0.6f), (0.42f, 0.6f)); Stroke(WoodDark, 0.05f, (-0.28f, 0.1f), (0.28f, 0.1f));
                Dot(0, -0.55f, 0.65f, Steel with { A = 0.35f });
                for (int i = 0; i < 12; i++)
                {
                    var d = Vector2.FromAngle(i * Mathf.Tau / 12);
                    Stroke(Steel, 0.07f, (d.X * 0.15f, -0.55f + d.Y * 0.15f), (d.X * 0.65f, -0.55f + d.Y * 0.65f));
                }
                Dot(0, -0.55f, 0.13f, SteelDark);
                Poly(SteelDark, (0.1f, -0.6f), (0.85f, -0.7f), (0.85f, -0.45f), (0.1f, -0.5f));
                return true;
            case "water_depot": case "water_depot_2": case "water_depot_3":
                foreach (float x in new[] { -0.7f, -0.25f, 0.25f, 0.7f }) Stroke(WoodDark, 0.08f, (x * 0.85f, 0.2f), (x, 1.1f));
                Stroke(WoodDark, 0.05f, (-0.62f, 0.7f), (0.62f, 0.7f));
                Rect(-0.85f, -0.9f, 1.7f, 1.15f, c); PrefabIcon.DrawEllipse(ci, At(0, -0.9f), 0.85f * u, 0.22f * u, c.Lightened(0.25f));
                for (int i = 0; i < 3; i++) Rect(-0.85f, -0.6f + i * 0.35f, 1.7f, 0.05f, WoodDark);
                PrefabIcon.DrawEllipse(ci, At(0, 0.25f), 0.85f * u, 0.18f * u, c.Darkened(0.2f));
                return true;
        }
        if (p.Id.StartsWith("barn_"))
        {
            bool roofOnly = false;
            var roof = new Color(0.30f, 0.30f, 0.33f);
            if (p.Id == "barn_1" || p.Id == "barn_6_roof")
            {   // open sides: posts and beams under the roof
                foreach (float x in new[] { -1.0f, -0.35f, 0.35f, 1.0f }) Rect(x - 0.06f, -0.2f, 0.12f, 1.25f, Wood);
                Rect(-1.05f, -0.2f, 2.1f, 0.12f, WoodDark);
                Stroke(WoodDark, 0.06f, (-1.0f, 0.3f), (-0.35f, -0.15f)); Stroke(WoodDark, 0.06f, (1.0f, 0.3f), (0.35f, -0.15f));
                roofOnly = true;
            }
            if (p.Id == "barn_4") c = Wood.Darkened(0.1f);
            if (p.Id == "barn_3") c = c.Lightened(0.1f);
            if (!roofOnly)
            {
                Rect(-1.05f, -0.2f, 2.1f, 1.25f, c);
                for (float x = -0.95f; x < 1.05f; x += 0.2f) Rect(x, -0.2f, 0.03f, 1.25f, c.Darkened(0.2f));
                Rect(-0.42f, 0.25f, 0.84f, 0.8f, c.Darkened(0.35f));
                Stroke(Colors.White, 0.07f, (-0.42f, 0.25f), (0.42f, 1.05f)); Stroke(Colors.White, 0.07f, (0.42f, 0.25f), (-0.42f, 1.05f));
                Frame(-0.42f, 0.25f, 0.84f, 0.8f, Colors.White, 0.07f);
                if (p.Id == "barn_5") { Rect(-0.85f, 0.0f, 0.3f, 0.25f, Glass); Rect(0.55f, 0.0f, 0.3f, 0.25f, Glass); }
                if (p.Id == "barn_3") { Frame(-1.05f, -0.2f, 2.1f, 1.25f, Colors.White, 0.08f); }
                if (p.Id == "barn_4") { Rect(0.6f, 0.4f, 0.35f, 0.65f, c.Darkened(0.4f)); }
            }
            
            {
                float dy = 0;
                Poly(roof, (-1.25f, -0.15f + dy), (-0.9f, -0.75f + dy), (0f, -1.15f + dy), (0.9f, -0.75f + dy), (1.25f, -0.15f + dy));
                Poly(roof.Lightened(0.2f), (-1.25f, -0.15f + dy), (-0.9f, -0.75f + dy), (0f, -1.15f + dy), (-0.05f, -0.95f + dy), (-0.82f, -0.6f + dy), (-1.08f, -0.15f + dy));
                if (p.Id != "barn_6_roof" && p.Id != "barn_1") { Rect(-0.15f, -0.65f, 0.3f, 0.3f, c.Darkened(0.35f)); Frame(-0.15f, -0.65f, 0.3f, 0.3f, Colors.White, 0.05f); }
            }
            return true;
        }
        return false;
    }
}
