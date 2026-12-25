using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Flat symbols for the needs chips (the prefab renders were too small at chip size): a person (player start),
/// a van (truck spawn), a flag (goal), a drop (water).</summary>
public partial class NeedGlyph : Control
{
    readonly string _id; readonly Color _ink;
    public NeedGlyph(string id, Color ink) { _id = id; _ink = ink; MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var c = Size / 2; float s = Mathf.Min(Size.X, Size.Y) / 2 - 1;
        Vector2 P(float x, float y) => c + new Vector2(x, y) * s;
        switch (_id)
        {
            case "player_start":
                DrawCircle(P(0, -0.62f), s * 0.3f, _ink);
                DrawColoredPolygon(new[] { P(-0.55f, 0.95f), P(-0.45f, -0.15f), P(0.45f, -0.15f), P(0.55f, 0.95f) }, _ink);
                break;
            case "truck_spawn":
                DrawRect(new Rect2(P(-1f, -0.55f), new Vector2(1.25f, 0.95f) * s), _ink);
                DrawColoredPolygon(new[] { P(0.3f, -0.25f), P(0.7f, -0.25f), P(1f, 0.1f), P(1f, 0.4f), P(0.3f, 0.4f) }, _ink);
                DrawCircle(P(-0.55f, 0.6f), s * 0.22f, _ink); DrawCircle(P(0.6f, 0.6f), s * 0.22f, _ink);
                break;
            case "goal_area":
                DrawLine(P(-0.6f, -0.95f), P(-0.6f, 0.95f), _ink, Mathf.Max(2, s * 0.16f), true);
                DrawColoredPolygon(new[] { P(-0.55f, -0.95f), P(0.85f, -0.6f), P(-0.55f, -0.2f) }, _ink);
                break;
            default:   // water
                var pts = new List<Vector2> { P(0, -1f) };
                for (int i = 0; i <= 16; i++)
                {
                    float a = Mathf.Pi * (-0.15f + 1.3f * i / 16f);
                    pts.Add(P(Mathf.Cos(a) * 0.62f, 0.3f + Mathf.Sin(a) * 0.62f));
                }
                DrawColoredPolygon(pts.ToArray(), _ink);
                break;
        }
    }
}
