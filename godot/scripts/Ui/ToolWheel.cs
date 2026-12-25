using System;
using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Radial toolbelt: shown while Q is held. Mouse movement points from the middle; the slot it points at lights up, and letting go of Q (or a click) picks it. The circle in the middle is "no choice".</summary>
public partial class ToolWheel : Control
{
    public readonly List<(string Name, string Hint)> Items = new();
    public int Hovered = -1;
    public Func<string, bool> IsOn;   // for toggles (snap)
    /// <summary>The key that holds this ring open (shown in its help line).</summary>
    public string Key = "Q";
    Vector2 _dir;   // the cursor, in mouse pixels from the middle (at most Reach)
    const float Radius = 200, Slot = 50, Reach = 120, DeadZone = 30;   // DeadZone: the no-choice circle, in mouse pixels
    const float RingScale = Radius / Reach;   // mouse pixels to ring pixels: the cursor reaches the slot centres

    public ToolWheel() { MouseFilter = MouseFilterEnum.Ignore; Visible = false; }

    /// <summary>Opens on top of the HUD (it was added before the key panel and drew under it: Select / Move / Rotate were
    /// hidden), with the rest of the screen dimmed.</summary>
    public void Open() { _dir = Vector2.Zero; Hovered = -1; Visible = true; MoveToFront(); QueueRedraw(); }

    public void Feed(Vector2 relative)
    {
        _dir += relative;
        if (_dir.Length() > Reach) _dir = _dir.Normalized() * Reach;
        int n = Items.Count;
        if (_dir.Length() < DeadZone) Hovered = -1;
        else
        {
            float a = Mathf.PosMod(Mathf.Atan2(_dir.Y, _dir.X) + Mathf.Pi / 2 + Mathf.Pi / n, Mathf.Tau);
            Hovered = (int)(a / (Mathf.Tau / n)) % n;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2;
        DrawRect(new Rect2(Vector2.Zero, Size), UiTheme.Background with { A = 0.45f });   // dims the panels behind the ring
        DrawCircle(c, Radius + 62, UiTheme.Background with { A = 0.8f });
        DrawArc(c, Radius + 62, 0, Mathf.Tau, 96, UiTheme.Border, 2, true);
        var font = ThemeDB.FallbackFont;
        int n = Items.Count;
        // the no-choice circle: letting go here changes nothing
        bool inside = Hovered < 0;
        float rIn = DeadZone * RingScale;
        for (int i = 0; i < n; i++)
        {
            float a = -Mathf.Pi / 2 + i * Mathf.Tau / n;
            var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            bool hot = i == Hovered;
            string name = Items[i].Name;
            bool on = IsOn?.Invoke(name) ?? false;
            DrawCircle(p, Slot, hot ? UiTheme.Accent : UiTheme.Panel);
            DrawArc(p, Slot, 0, Mathf.Tau, 48, hot ? UiTheme.Hover : on ? UiTheme.Ok : UiTheme.Border, on ? 3 : 2, true);
            var ink = hot ? UiTheme.Background : UiTheme.Text;
            ToolGlyph(this, name, p - new Vector2(0, 10), 15, ink);
            var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 16);
            DrawString(font, p + new Vector2(-sz.X / 2, 28), name, HorizontalAlignment.Left, -1, 16, ink);
        }
        // the pointing line: from the middle towards the slot pointed at (the no-choice zone is not drawn)
        if (_dir.Length() > 4)
        {
            var d = _dir.Normalized();
            DrawLine(c, c + d * (DeadZone * RingScale + 45), UiTheme.Accent with { A = inside ? 0.5f : 0.85f }, 4, true);   // from the middle, fixed length
        }
        // the tool's hint (or the help) below the circle
        string mid = Hovered >= 0 ? Items[Hovered].Hint : $"Point at one, then let go of {Key}\nor {(Keys.Changed(Act.Use) ? "press " + Keys.Name(Act.Use) : "click")} ({(Keys.Changed(Act.Cancel) ? Keys.Name(Act.Cancel) : "right click")}: cancel)";
        var lines = mid.Split('\n');
        for (int l = 0; l < lines.Length; l++)
        {
            var ms = font.GetStringSize(lines[l], HorizontalAlignment.Left, -1, 16);
            DrawString(font, c + new Vector2(-ms.X / 2, rIn - 14 + l * 19), lines[l], HorizontalAlignment.Left, -1, 16, UiTheme.Muted);
        }
    }

    static Vector2[] Drop(Vector2 c, float s)
    {
        var pts = new List<Vector2> { c + new Vector2(0, -1f) * s };
        for (int i = 0; i <= 16; i++)
        {
            float a = Mathf.Pi * (-0.15f + 1.3f * i / 16f);   // the round bottom
            pts.Add(c + new Vector2(Mathf.Cos(a) * 0.62f, 0.28f + Mathf.Sin(a) * 0.62f) * s);
        }
        return pts.ToArray();
    }

    /// <summary>Line-drawn tool symbols.</summary>
    public static void ToolGlyph(CanvasItem ci, string tool, Vector2 c, float s, Color ink)
    {
        void L(Vector2 a, Vector2 b) => ci.DrawLine(c + a * s, c + b * s, ink, 2.5f, true);
        void Arrow(Vector2 from, Vector2 to)
        {
            L(from, to);
            var d = (to - from).Normalized(); var n = new Vector2(-d.Y, d.X);
            L(to, to - d * 0.4f + n * 0.3f); L(to, to - d * 0.4f - n * 0.3f);
        }
        switch (tool)
        {
            case "Select":
                ci.DrawColoredPolygon(new[] { c + new Vector2(-0.5f, -0.9f) * s, c + new Vector2(0.6f, 0.2f) * s, c + new Vector2(0.05f, 0.25f) * s, c + new Vector2(-0.2f, 0.9f) * s }, ink);
                break;
            case "Move":
                Arrow(Vector2.Zero, new Vector2(1, 0)); Arrow(Vector2.Zero, new Vector2(-1, 0)); Arrow(Vector2.Zero, new Vector2(0, 1)); Arrow(Vector2.Zero, new Vector2(0, -1));
                break;
            case "Rotate":
                ci.DrawArc(c, s * 0.8f, -2.6f, 1.9f, 24, ink, 2.5f, true);
                var e = c + new Vector2(Mathf.Cos(1.9f), Mathf.Sin(1.9f)) * s * 0.8f;
                ci.DrawLine(e, e + new Vector2(0.45f, -0.05f) * s, ink, 2.5f, true);
                ci.DrawLine(e, e + new Vector2(0.05f, -0.45f) * s, ink, 2.5f, true);
                break;
            case "Scale":
                ci.DrawRect(new Rect2(c + new Vector2(-0.9f, -0.1f) * s, new Vector2(1, 1) * s), ink, false, 2.5f);
                Arrow(new Vector2(-0.2f, 0.2f), new Vector2(0.9f, -0.9f));
                break;
            case "Dirt":
                ci.DrawColoredPolygon(new[] { c + new Vector2(-1, 0.7f) * s, c + new Vector2(-0.4f, -0.3f) * s, c + new Vector2(0.2f, -0.5f) * s, c + new Vector2(1, 0.7f) * s }, ink);
                break;
            case "Duplicate":
                ci.DrawRect(new Rect2(c + new Vector2(-0.9f, -0.4f) * s, new Vector2(1.1f, 1.1f) * s), ink, false, 2.5f);
                ci.DrawRect(new Rect2(c + new Vector2(-0.3f, -0.9f) * s, new Vector2(1.1f, 1.1f) * s), ink, false, 2.5f);
                break;
            case "Delete":
                L(new Vector2(-0.7f, -0.6f), new Vector2(0.7f, -0.6f)); L(new Vector2(-0.2f, -0.85f), new Vector2(0.2f, -0.85f));
                L(new Vector2(-0.55f, -0.5f), new Vector2(-0.4f, 0.9f)); L(new Vector2(0.55f, -0.5f), new Vector2(0.4f, 0.9f)); L(new Vector2(-0.4f, 0.9f), new Vector2(0.4f, 0.9f));
                break;
            case "Snap":
                for (int i = -1; i <= 1; i++) { L(new Vector2(i * 0.6f, -0.9f), new Vector2(i * 0.6f, 0.9f)); L(new Vector2(-0.9f, i * 0.6f), new Vector2(0.9f, i * 0.6f)); }
                break;
            case "Water":
                ci.DrawColoredPolygon(Drop(c, s), ink);
                break;
            case "Paint":   // a paint roller
                ci.DrawRect(new Rect2(c + new Vector2(-0.9f, -0.9f) * s, new Vector2(1.5f, 0.6f) * s), ink);
                L(new Vector2(0.6f, -0.6f), new Vector2(0.9f, -0.6f)); L(new Vector2(0.9f, -0.6f), new Vector2(0.9f, -0.05f));
                L(new Vector2(0.9f, -0.05f), new Vector2(-0.1f, -0.05f)); L(new Vector2(-0.1f, -0.05f), new Vector2(-0.1f, 0.9f));
                break;
        }
    }
}
