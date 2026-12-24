using System;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>One of a water source's ready-made strengths (playtest 2: the names alone did not say what they do): a button
/// with a picture of the water it pours, its name and how much that is.</summary>
public partial class StreamPreset : Button
{
    readonly string _name, _amount;
    readonly float _width;      // the stream's, pixels
    readonly bool _drops, _on;

    public StreamPreset() { }
    public string Title => _name;
    public StreamPreset(string name, string amount, double intensity, bool on)
    {
        _name = name; _amount = amount; _on = on;
        _drops = intensity < 1; _width = intensity < 1 ? 5 : (float)Math.Clamp(7 * Math.Sqrt(intensity), 6, 32);
        CustomMinimumSize = new Vector2(112, 118);
        FocusMode = FocusModeEnum.None;
    }

    public override void _Draw()
    {
        var water = new Color(0.36f, 0.72f, 1f); var light = new Color(0.75f, 0.92f, 1f); var metal = new Color(0.62f, 0.68f, 0.74f);
        float cx = Size.X / 2, top = 14, foot = 68;
        if (_on)
        {
            var frame = new StyleBoxFlat { DrawCenter = false, BorderColor = UiTheme.Accent };
            frame.SetBorderWidthAll(2); frame.SetCornerRadiusAll(6);
            DrawStyleBox(frame, new Rect2(Vector2.Zero, Size));
        }
        float puddle = 12 + _width * 0.9f;
        Puddle(cx, foot, puddle, water);
        if (_drops)
            for (int i = 0; i < 4; i++)
            {
                float y = top + 16 + i * 12;
                DrawCircle(new Vector2(cx, y), 3, water); DrawLine(new Vector2(cx, y - 6), new Vector2(cx, y), water, 2, true);
            }
        else
        {
            DrawRect(new Rect2(cx - _width / 2, top + 6, _width, foot - top - 6), water);
            DrawLine(new Vector2(cx - _width / 5, top + 8), new Vector2(cx - _width / 5, foot - 2), light, 2, true);
        }
        float w = Mathf.Max(_width + 8, 16);
        DrawRect(new Rect2(cx - w / 2, top - 6, w, 10), metal);
        DrawRect(new Rect2(cx - w / 2 - 3, top + 3, w + 6, 5), metal.Darkened(0.25f));
        var font = GetThemeDefaultFont();
        void Text(string t, float y, int size, Color col) => DrawString(font, new Vector2(0, y), t, HorizontalAlignment.Center, Size.X, size, col);
        Text(_name, 92, 16, _on ? UiTheme.Accent : Colors.White);
        Text(_amount, 110, 13, UiTheme.Muted);
    }

    void Puddle(float x, float y, float half, Color col)
    {
        var p = new Vector2[24];
        for (int i = 0; i < 24; i++) { float a = i * Mathf.Tau / 24; p[i] = new Vector2(x + Mathf.Cos(a) * half, y + Mathf.Sin(a) * 5); }
        DrawColoredPolygon(p, col.Darkened(0.25f));
    }
}
