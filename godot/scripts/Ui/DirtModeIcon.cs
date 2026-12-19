using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>A small picture of a dirt mode for the strip: a flat slab, a ball, a row of columns.</summary>
public partial class DirtModeIcon : Control
{
    public int Kind;   // 0 area, 1 ball, 2 columns
    public override void _Draw()
    {
        var s = Size; var soil = new Color(0.55f, 0.4f, 0.28f); var dark = soil.Darkened(0.3f);
        switch (Kind)
        {
            case 1:
                DrawCircle(new Vector2(s.X / 2, s.Y * 0.55f), s.Y * 0.38f, soil);
                break;
            case 3:   // blob: a ball sitting on the ground line
                DrawRect(new Rect2(s.X * 0.08f, s.Y * 0.8f, s.X * 0.84f, s.Y * 0.08f), dark);
                DrawCircle(new Vector2(s.X / 2, s.Y * 0.5f), s.Y * 0.3f, soil);
                break;
            case 2:
                for (int i = 0; i < 4; i++) DrawRect(new Rect2(s.X * (0.14f + i * 0.19f), s.Y * (0.2f + (i % 2) * 0.12f), s.X * 0.14f, s.Y * (0.7f - (i % 2) * 0.12f)), i % 2 == 0 ? soil : dark);
                break;
            default:
                DrawRect(new Rect2(s.X * 0.08f, s.Y * 0.5f, s.X * 0.84f, s.Y * 0.35f), soil);
                DrawRect(new Rect2(s.X * 0.08f, s.Y * 0.5f, s.X * 0.84f, s.Y * 0.08f), soil.Lightened(0.2f));
                break;
        }
    }
}
