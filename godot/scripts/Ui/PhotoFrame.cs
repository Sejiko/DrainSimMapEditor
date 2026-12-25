using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Thin rule-of-thirds lines over the part of the screen the 16:9 picture will show.</summary>
public partial class PhotoFrame : Control
{
    public override void _Draw()
    {
        var size = Size;
        float h = size.X * 9 / 16, top = (size.Y - h) / 2;
        var r = new Rect2(0, top, size.X, h);
        var dim = new Color(0, 0, 0, 0.45f);
        if (top > 0) { DrawRect(new Rect2(0, 0, size.X, top), dim); DrawRect(new Rect2(0, top + h, size.X, top), dim); }
        var line = new Color(1, 1, 1, 0.35f);
        for (int i = 1; i < 3; i++)
        {
            DrawLine(new Vector2(r.Position.X + r.Size.X * i / 3, r.Position.Y), new Vector2(r.Position.X + r.Size.X * i / 3, r.End.Y), line, 1);
            DrawLine(new Vector2(r.Position.X, r.Position.Y + r.Size.Y * i / 3), new Vector2(r.End.X, r.Position.Y + r.Size.Y * i / 3), line, 1);
        }
        DrawRect(r.Grow(-2), new Color(UiTheme.Accent, 0.8f), false, 3);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}
