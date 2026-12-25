using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>The current tool in the top panel: its symbol, or the prefab in hand while placing.</summary>
public partial class ToolIcon : Control
{
    string _tool;
    Prefab _prefab;
    public string Mat;   // see PrefabIcon.Material_
    public ToolIcon() { MouseFilter = MouseFilterEnum.Ignore; }
    public void Set(string tool, Prefab prefab) { _tool = tool; _prefab = prefab; QueueRedraw(); }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        if (_prefab != null) { PrefabIcon.DrawPrefab(this, r, _prefab, Mat); return; }
        DrawStyleBox(UiTheme.Box(UiTheme.Accent, UiTheme.Accent, 8), r);
        if (_tool != null) ToolWheel.ToolGlyph(this, _tool, r.GetCenter(), Size.X * 0.3f, UiTheme.Background);
    }
}

/// <summary>Flying (wings) or walking (a boot) badge in the top panel.</summary>
public partial class ModeIcon : Control
{
    public bool Walking;
    public ModeIcon() { MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        var c = r.GetCenter();
        float u = Size.X / 2;
        DrawCircle(c, u, Walking ? UiTheme.Ok : UiTheme.Accent);
        var ink = UiTheme.Background;
        if (Walking)
        {   // a boot: shaft and sole
            DrawRect(new Rect2(c + new Vector2(-0.35f, -0.6f) * u, new Vector2(0.45f, 0.85f) * u), ink);
            DrawRect(new Rect2(c + new Vector2(-0.35f, 0.15f) * u, new Vector2(0.95f, 0.38f) * u), ink);
        }
        else
        {   // a paper plane
            DrawColoredPolygon(new[] { c + new Vector2(-0.7f, 0.05f) * u, c + new Vector2(0.7f, -0.55f) * u, c + new Vector2(-0.1f, 0.15f) * u }, ink);
            DrawColoredPolygon(new[] { c + new Vector2(-0.1f, 0.15f) * u, c + new Vector2(0.7f, -0.55f) * u, c + new Vector2(0.1f, 0.65f) * u }, ink.Lightened(0.25f));
        }
    }
}
