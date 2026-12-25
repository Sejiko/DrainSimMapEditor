using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Centre-screen crosshair; a red X with a hint where dirt cannot be placed.</summary>
public partial class Crosshair : Control
{
    /// <summary>Settings > Screen.</summary>
    public Color Tint = Colors.White; public float Big = 1;
    bool _blocked;
    string _hint = "";
    FontVariation _thin;
    /// <summary>Short line under the crosshair: what the current tool would do here.</summary>
    public string Hint { get => _hint; set { if (value != _hint) { _hint = value ?? ""; QueueRedraw(); } } }
    bool _warn;
    /// <summary>The hint says why a click does nothing here: a red plate right under the crosshair (playtest 2).</summary>
    public bool Warn { get => _warn; set { if (value != _warn) { _warn = value; QueueRedraw(); } } }

    (string Key, string What)[] _chips = System.Array.Empty<(string, string)>();
    /// <summary>B1: two or three key chips above the hotbar, the current tool's main keys ([LMB] place · [Wheel] turn ·
    /// [Q] tools). Empty hides them.</summary>
    public (string Key, string What)[] Chips
    {
        get => _chips;
        set { value ??= System.Array.Empty<(string, string)>(); if (value.SequenceEqual(_chips)) return; _chips = value; QueueRedraw(); }
    }

    /// <summary>The chip row's centre, in pixels above the bottom of the screen (just over the hotbar).</summary>
    public float ChipsAboveBottom = 152;

    string _blockedText = "";
    int _grab;   // 0 crosshair, 1 open hand (over a gizmo handle), 2 closed hand (dragging one)
    public int Grab => _grab;
    public void SetGrab(int g) { if (g == _grab) return; _grab = g; QueueRedraw(); }

    float _progress = -1;
    /// <summary>A ring around the crosshair filling up while a hold runs (Move: until the free grab starts); -1 hides it.</summary>
    public float Progress { get => _progress; set { if (Mathf.IsEqualApprox(value, _progress)) return; _progress = value; QueueRedraw(); } }

    /// <summary>A hand, palm at c: open (four fingers and a thumb) or closed (a fist), with a dark outline.</summary>
    void DrawHand(Vector2 c, bool closed)
    {
        var shadow = new Color(0, 0, 0, 0.6f); var white = new Color(1, 1, 1, 0.95f);
        foreach (var (w, col) in new[] { (5f, shadow), (2.5f, white) })
        {
            var palm = new Rect2(c + new Vector2(-8, -2), new Vector2(16, 13));
            DrawRect(palm, col, false, w);
            for (int i = 0; i < 4; i++)
            {
                float x = -6 + i * 4;
                float top = closed ? -6 : -13 + (i is 1 or 2 ? -2 : 0);
                DrawLine(c + new Vector2(x, -2), c + new Vector2(x, top), col, w, true);
            }
            DrawLine(c + new Vector2(-8, 5), c + new Vector2(closed ? -11 : -14, closed ? 1 : -1), col, w, true);   // thumb
        }
        if (closed) DrawRect(new Rect2(c + new Vector2(-7, -5), new Vector2(14, 15)), new Color(1, 1, 1, 0.35f));
    }
    public void SetBlocked(bool blocked, string text = "Dirt only fits inside the red border")
    {
        if (blocked == _blocked && text == _blockedText) return;
        _blocked = blocked;
        _blockedText = text;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2;
        var shadow = new Color(0, 0, 0, 0.55f);
        if (_blocked)
        {
            var red = UiTheme.Error;
            foreach (var (w, col) in new[] { (4f, shadow), (2f, red) })
            {
                DrawLine(c + new Vector2(-8, -8), c + new Vector2(8, 8), col, w, true);
                DrawLine(c + new Vector2(-8, 8), c + new Vector2(8, -8), col, w, true);
            }
            var font = GetThemeDefaultFont();
            string text = _blockedText;
            var size = font.GetStringSize(text, HorizontalAlignment.Left, -1, 16);
            var pos = c + new Vector2(-size.X / 2, 30);
            DrawString(font, pos + new Vector2(1, 1), text, HorizontalAlignment.Left, -1, 16, shadow);
            DrawString(font, pos, text, HorizontalAlignment.Left, -1, 16, red);
        }
        else if (_grab > 0) DrawHand(c, _grab == 2);
        else
        {
            float l = 9 * Big;
            foreach (var (w, col) in new[] { (4f, shadow), (2f, Tint with { A = 0.9f }) })
            {
                DrawLine(c + new Vector2(-l, 0), c + new Vector2(l, 0), col, w * Mathf.Max(1, Big * 0.8f));
                DrawLine(c + new Vector2(0, -l), c + new Vector2(0, l), col, w * Mathf.Max(1, Big * 0.8f));
            }
        }
        if (_progress >= 0)
        {
            const float r = 20;
            DrawArc(c, r, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.45f), 6, true);                              // track
            if (_progress > 0) DrawArc(c, r, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * _progress, 48, UiTheme.Ok, 3.5f, true);   // filled part, clockwise from the top
        }
        if (_chips.Length > 0) DrawChips(c); else ChipsRect = default;   // on a handle too (HandleChips says what it does)
        if (ChipsWhere != AppSettings.KeyHintsOff && HotbarRect.HasArea() && !StripShown) DrawHotbarHint(); else HotbarHintRect = default;
        if (!_blocked && _hint.Length > 0) DrawHint(c);
    }

    /// <summary>Where the chips were drawn last (global; empty when none): the name tags keep out of it.</summary>
    public Rect2 ChipsRect { get; private set; }

    public static readonly Color Amber = new(1f, 0.70f, 0.16f), Cyan = new(0.35f, 0.85f, 1f);
    static readonly Color PillBg = new(0.10f, 0.13f, 0.19f, 0.88f), PillText = new(0.86f, 0.90f, 0.95f);
    FontVariation _bold;

    static StyleBoxFlat Rounded(Color bg, float r) => new()
    {
        BgColor = bg, CornerRadiusTopLeft = (int)r, CornerRadiusTopRight = (int)r, CornerRadiusBottomLeft = (int)r, CornerRadiusBottomRight = (int)r,
        AntiAliasing = true,
    };

    /// <summary>Where the key list goes: AppSettings.KeyHintsCorner or KeyHintsBeside.</summary>
    public int ChipsWhere { get => _where; set { if (_where != value) { _where = value; QueueRedraw(); } } }
    /// <summary>Global: where the info panel (top left) and the key column (top right) end, and the hotbar.</summary>
    public float TopLeftBelow { get => _tlBelow; set { if (_tlBelow != value) { _tlBelow = value; QueueRedraw(); } } }
    public float TopRightBelow { get => _trBelow; set { if (_trBelow != value) { _trBelow = value; QueueRedraw(); } } }
    public Rect2 HotbarRect { get => _hotbarRect; set { if (_hotbarRect != value) { _hotbarRect = value; QueueRedraw(); } } }
    /// <summary>The material / type strip is over the hotbar: no room for the hotbar's own hint.</summary>
    public bool StripShown { get => _strip; set { if (_strip != value) { _strip = value; QueueRedraw(); } } }
    bool _strip;
    int _where; float _tlBelow, _trBelow; Rect2 _hotbarRect;
    const float CornerMargin = 24;
    /// <summary>The key chips (PO round 2, after a building game's cursor list, then less cluttered): one action per line
    /// right of the crosshair, the first line level with it, hanging on a thin amber bar. The pills share one width: the
    /// action in capitals on the left, the keys in one column on the right (a small cyan HOLD for held keys, SCROLL for
    /// the wheel, the key in amber, mouse buttons as a small mouse with the pressed button cyan).</summary>
    void DrawChips(Vector2 c)
    {
        _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };
        _bold ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.9f };
        const int Fs = 16, KeyFs = 16, TagFs = 13; const float Row = 28, Space = 3, BarX = 40, PadL = 12, PadR = 11, MouseW = 15, MouseH = 21;   // round 3, 44: 12 / 9 px were hard to read
        float total = _chips.Length * Row + (_chips.Length - 1) * Space;
        // the keys of a line as pieces, left to right: a small cyan HOLD for held keys; keys joined by " + "; a mouse key
        // as a small mouse (pressed button cyan) with SCROLL / CLICK in front for the wheel / middle button
        float PieceW((int Kind, string Text, int Button) p) => p.Kind switch
        {
            0 => _bold.GetStringSize(p.Text, HorizontalAlignment.Left, -1, TagFs).X,
            1 => _bold.GetStringSize(p.Text, HorizontalAlignment.Left, -1, KeyFs).X,
            2 => _thin.GetStringSize(p.Text, HorizontalAlignment.Left, -1, Fs).X,
            _ => MouseW,
        };
        var rows = _chips.Select(ch =>
        {
            var pieces = new List<(int Kind, string Text, int Button)>();   // 0 tag, 1 key, 2 plus, 3 mouse
            string keys = ch.Key;
            if (keys.StartsWith("Hold ")) { pieces.Add((0, "HOLD", 0)); keys = keys[5..]; }
            var parts = keys.Split(" + ");
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) pieces.Add((2, "+", 0));
                if (MouseKey(parts[i]) is { } mk)
                {
                    int button = mk.Button;
                    if (parts[i] == "Wheel") pieces.Add((0, "SCROLL", 0)); else if (parts[i] == "MMB") pieces.Add((0, "CLICK", 0));
                    pieces.Add((3, "", button));
                }
                else pieces.Add((1, parts[i], 0));
            }
            float keysW = pieces.Sum(PieceW) + (pieces.Count - 1) * 4;
            string label = ch.What.ToUpperInvariant();
            return (label, pieces, keysW, labelW: _thin.GetStringSize(label, HorizontalAlignment.Left, -1, Fs).X);
        }).ToArray();
        float w = PadL + rows.Max(r => r.labelW) + 14 + rows.Max(r => r.keysW) + PadR;
        // where (PO): a corner (bottom left by default; top left under the info panel, top right under the key column),
        // or beside the crosshair with the first line level with it. Bottom corners stay clear of the hotbar.
        var view = GetViewportRect().Size - GlobalPosition;   // the visible area's bottom right, in this control's space
        float left = -GlobalPosition.X + CornerMargin, right = view.X - CornerMargin - w - 4;
        float bottom = view.Y - CornerMargin - total;
        var (bar, top) = ChipsWhere switch
        {
            AppSettings.KeyHintsBeside => (c.X + BarX + 80, c.Y - Row / 2),   // room for the snap dot's word
            AppSettings.KeyHintsBottomRight => (right, bottom),
            AppSettings.KeyHintsTopLeft => (left, TopLeftBelow - GlobalPosition.Y + 12),
            AppSettings.KeyHintsTopRight => (right, TopRightBelow - GlobalPosition.Y + 12),
            _ => (left, bottom),
        };
        var hot = new Rect2(HotbarRect.Position - GlobalPosition, HotbarRect.Size);
        if (HotbarRect.HasArea() && new Rect2(bar - 3, top - 4, w + 9, total + 8).Intersects(hot)) top = hot.Position.Y - 10 - total;
        float y = top;
        var bg = Rounded(PillBg with { A = 0.72f }, Row / 2);
        foreach (var r in rows)
        {
            var pill = new Rect2(new Vector2(bar + 4, y), new Vector2(w, Row));
            DrawStyleBox(bg, pill);
            float mid = y + Row / 2;
            float Base(Font f, int fs) => mid - f.GetHeight(fs) / 2 + f.GetAscent(fs);
            DrawString(_thin, new Vector2(pill.Position.X + PadL, Base(_thin, Fs)), r.label, HorizontalAlignment.Left, -1, Fs, PillText);
            float x = pill.End.X - PadR - r.keysW;   // the keys' column: right-aligned
            foreach (var p in r.pieces)
            {
                switch (p.Kind)
                {
                    case 0: DrawString(_bold, new Vector2(x, Base(_bold, TagFs)), p.Text, HorizontalAlignment.Left, -1, TagFs, Cyan); break;
                    case 1: DrawString(_bold, new Vector2(x, Base(_bold, KeyFs)), p.Text, HorizontalAlignment.Left, -1, KeyFs, Amber); break;
                    case 2: DrawString(_thin, new Vector2(x, Base(_thin, Fs)), p.Text, HorizontalAlignment.Left, -1, Fs, PillText); break;
                    default: DrawMouse(new Rect2(x, mid - MouseH / 2, MouseW, MouseH), p.Button); break;
                }
                x += PieceW(p) + 4;
            }
            y += Row + Space;
        }
        DrawRect(new Rect2(bar - 1, top - 2, 3, total + 4), Amber with { A = 0.9f });   // the bar the list hangs on
        ChipsRect = new Rect2(GlobalPosition + new Vector2(bar - 3, top - 4), new Vector2(w + 9, total + 8));
    }

    /// <summary>Ctrl + scroll for the hotbar (PO: it was nowhere): one small pill on the hotbar's top right edge, in the
    /// key list's look; left out where the key list is.</summary>
    void DrawHotbarHint()
    {
        _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };
        _bold ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.9f };
        const int Fs = 14, KeyFs = 15, TagFs = 12; const float Row = 26, MouseW = 14, MouseH = 19;
        string label = "HOTBAR", hold = Keys.Name(Act.HotbarScroll);
        bool wheel = !Keys.Changed(Act.WheelUp) && !Keys.Changed(Act.WheelDown); string turn = wheel ? "SCROLL" : Keys.Say("Wheel");
        float lw = _thin.GetStringSize(label, HorizontalAlignment.Left, -1, Fs).X;
        float kw = _bold.GetStringSize(hold, HorizontalAlignment.Left, -1, KeyFs).X, pw = _thin.GetStringSize("+", HorizontalAlignment.Left, -1, Fs).X;
        float tw = _bold.GetStringSize(turn, HorizontalAlignment.Left, -1, TagFs).X;
        float w = 10 + lw + 12 + kw + 4 + pw + 4 + tw + 4 + MouseW + 9;
        var hb = new Rect2(HotbarRect.Position - GlobalPosition, HotbarRect.Size);
        var pill = new Rect2(hb.End.X - w - 4, hb.Position.Y - Row - 6, w, Row);
        if (ChipsRect.HasArea() && new Rect2(pill.Position + GlobalPosition, pill.Size).Intersects(ChipsRect)) { HotbarHintRect = default; return; }
        DrawStyleBox(Rounded(PillBg with { A = 0.72f }, Row / 2), pill);
        float mid = pill.Position.Y + Row / 2;
        float Base(Font f, int fs) => mid - f.GetHeight(fs) / 2 + f.GetAscent(fs);
        float x = pill.Position.X + 10;
        DrawString(_thin, new Vector2(x, Base(_thin, Fs)), label, HorizontalAlignment.Left, -1, Fs, PillText); x += lw + 12;
        DrawString(_bold, new Vector2(x, Base(_bold, KeyFs)), hold, HorizontalAlignment.Left, -1, KeyFs, Amber); x += kw + 4;
        DrawString(_thin, new Vector2(x, Base(_thin, Fs)), "+", HorizontalAlignment.Left, -1, Fs, PillText); x += pw + 4;
        DrawString(_bold, new Vector2(x, Base(_bold, TagFs)), turn, HorizontalAlignment.Left, -1, TagFs, Cyan); x += tw + 4;
        if (wheel) DrawMouse(new Rect2(x, mid - MouseH / 2, MouseW, MouseH), MouseKey("Wheel")!.Value.Button);
        HotbarHintRect = new Rect2(pill.Position + GlobalPosition, pill.Size);
    }
    public Rect2 HotbarHintRect;

    /// <summary>Where a plate drawn by `c` (its own coordinates) has to start so that all of it is on the screen.</summary>
    public static Vector2 OnScreen(Control c, Rect2 plate)
    {
        var view = c.GetViewportRect().Size; var at = c.GlobalPosition;
        return (plate.Position + at).Clamp(new Vector2(6, 6), (view - plate.Size - new Vector2(6, 6)).Max(new Vector2(6, 6))) - at;
    }

    /// <summary>Where the hint was drawn last (global).</summary>
    public Rect2 HintRect { get; private set; }
    /// <summary>Where the snap dot and its word are (in this control): the hint goes under them.</summary>
    public Rect2 KeepClear { get => _keepClear; set { if (!_keepClear.IsEqualApprox(value)) { _keepClear = value; QueueRedraw(); } } }
    Rect2 _keepClear;

    /// <summary>The live values (sizes, depths, what a snap does) in one small line: under the key list, else under the
    /// crosshair.</summary>
    void DrawHint(Vector2 c)
    {
        _thin ??= new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = 0.2f };
        int Fs = _warn ? 19 : 16;
        var hs = _thin.GetStringSize(_hint, HorizontalAlignment.Left, -1, Fs);
        var local = ChipsRect.HasArea() && ChipsWhere == AppSettings.KeyHintsBeside ? new Rect2(ChipsRect.Position - GlobalPosition, ChipsRect.Size) : default;
        if (_warn) local = default;
        var pos = local.HasArea() ? new Vector2(local.Position.X + 3, local.End.Y + 6) : c + new Vector2(-hs.X / 2 - 10, 26);
        var plate = new Rect2(pos, new Vector2(hs.X + 20, _thin.GetHeight(Fs) + 8));
        if (KeepClear.HasArea() && plate.Grow(4).Intersects(KeepClear)) plate.Position = new Vector2(plate.Position.X, KeepClear.End.Y + 4);   // under the snap dot's word
        plate.Position = pos = OnScreen(this, plate);
        HintRect = new Rect2(plate.Position + GlobalPosition, plate.Size);
        DrawStyleBox(Rounded(_warn ? new Color(0.72f, 0.12f, 0.1f, 0.94f) : PillBg with { A = 0.72f }, plate.Size.Y / 2), plate);
        DrawString(_thin, pos + new Vector2(10, 4 + _thin.GetAscent(Fs)), _hint, HorizontalAlignment.Left, -1, Fs, Colors.White);
        if (local.HasArea()) ChipsRect = ChipsRect.Merge(new Rect2(plate.Position + GlobalPosition, plate.Size));   // tags keep out of it too
    }

    /// <summary>A mouse key ("LMB", "Hold LMB", "RMB", "MMB", "Wheel", "LMB ring"): which button to light (0 left, 1 right,
    /// 2 middle / wheel) and the words beside the mouse; null for a keyboard key.</summary>
    static (int Button, string Words)? MouseKey(string key)
    {
        foreach (var (name, b) in new[] { ("LMB", 0), ("RMB", 1), ("MMB", 2), ("Wheel", 2) })
            if (key.Split(' ').Contains(name)) return (b, string.Join(" ", key.Split(' ').Where(w => w != name)).ToLowerInvariant());
        return null;
    }

    /// <summary>A small mouse in amber: rounded body, the button split, the given button filled (2: the wheel).</summary>
    void DrawMouse(Rect2 r, int button)
    {
        var body = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0), BorderColor = Amber, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
                                      CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, AntiAliasing = true };
        float mid = r.Position.X + r.Size.X / 2, split = r.Position.Y + r.Size.Y * 0.45f;
        if (button < 2)
        {
            var lit = new StyleBoxFlat { BgColor = Cyan, AntiAliasing = true };   // the pressed button, in cyan like HOLD
            if (button == 0) { lit.CornerRadiusTopLeft = 5; DrawStyleBox(lit, new Rect2(r.Position + new Vector2(1, 1), new Vector2(r.Size.X / 2 - 1, split - r.Position.Y - 1))); }
            else { lit.CornerRadiusTopRight = 5; DrawStyleBox(lit, new Rect2(new Vector2(mid, r.Position.Y + 1), new Vector2(r.Size.X / 2 - 1, split - r.Position.Y - 1))); }
        }
        DrawStyleBox(body, r);
        DrawLine(new Vector2(r.Position.X + 1, split), new Vector2(r.End.X - 1, split), Amber, 1.5f);
        if (button == 2) DrawLine(new Vector2(mid, r.Position.Y + 3), new Vector2(mid, split - 2), Cyan, 3.5f);   // the wheel
        else DrawLine(new Vector2(mid, r.Position.Y + 1), new Vector2(mid, split), Amber, 1.5f);
    }

}
