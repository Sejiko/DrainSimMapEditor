using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// The editor's dark water-blue theme (docs/ui-spec.md, "Theme"), built in code and set on the root window so every
/// screen, popup and dialog shares it. Type variations: HeaderLarge/HeaderMedium/HeaderSmall and Muted (Label),
/// AccentButton (Button), Card and CardSelected (PanelContainer), Overlay (PanelContainer, translucent).
/// </summary>
public static class UiTheme
{
    public static readonly Color Background = new("#0B1A24");
    public static readonly Color Panel = new("#12293A");
    public static readonly Color PanelRaised = new("#183449");
    public static readonly Color Border = new("#25506A");
    public static readonly Color Accent = new("#3BB3DB");
    public static readonly Color Hover = new("#5FD0F0");
    public static readonly Color Text = new("#DCEBF2");
    public static readonly Color Muted = new("#8FB3C6");
    public static readonly Color Warning = new("#F2B544");
    public static readonly Color Error = new("#E8645A");
    public static readonly Color Ok = new("#5CCB8F");

    static Theme _shared;
    /// <summary>The one theme instance. Controls under a CanvasLayer do not inherit the window's theme, so every
    /// root control of a screen or HUD sets Theme = UiTheme.Shared.</summary>
    public static Theme Shared => _shared ??= Build();

    public static StyleBoxFlat Box(Color bg, Color? border = null, int radius = 6, int borderWidth = 1, int padH = 12, int padV = 8)
    {
        var sb = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border ?? bg,
            ContentMarginLeft = padH, ContentMarginRight = padH,
            ContentMarginTop = padV, ContentMarginBottom = padV,
            AntiAliasing = true,
        };
        sb.SetBorderWidthAll(border.HasValue ? borderWidth : 0);
        sb.SetCornerRadiusAll(radius);
        return sb;
    }

    public static Theme Build()
    {
        var t = new Theme { DefaultFontSize = 18 };

        // text
        foreach (var type in new[] { "Label", "Button", "CheckBox", "CheckButton", "OptionButton", "MenuButton", "LineEdit", "TextEdit", "ItemList", "PopupMenu", "LinkButton", "SpinBox", "Tree" })
        {
            t.SetColor("font_color", type, Text);
        }
        t.SetColor("font_placeholder_color", "LineEdit", Muted with { A = 0.7f });
        t.SetColor("font_placeholder_color", "TextEdit", Muted with { A = 0.7f });
        t.SetColor("caret_color", "LineEdit", Hover);
        t.SetColor("selection_color", "LineEdit", Accent with { A = 0.35f });
        t.SetColor("selection_color", "TextEdit", Accent with { A = 0.35f });

        // headers
        t.SetTypeVariation("HeaderLarge", "Label");
        t.SetFontSize("font_size", "HeaderLarge", 44);
        t.SetColor("font_color", "HeaderLarge", Text);
        t.SetTypeVariation("HeaderMedium", "Label");
        t.SetFontSize("font_size", "HeaderMedium", 27);
        t.SetTypeVariation("HeaderSmall", "Label");
        t.SetFontSize("font_size", "HeaderSmall", 19);
        t.SetColor("font_color", "HeaderSmall", Accent);
        t.SetTypeVariation("Muted", "Label");
        t.SetColor("font_color", "Muted", Muted);
        t.SetFontSize("font_size", "Muted", 16);

        // dialog windows: the blue panel and an accent frame instead of Godot's grey
        foreach (var wt in new[] { "Window", "AcceptDialog", "ConfirmationDialog" })
        {
            // the frame reaches 6 px past the window on every side: the window's own content is square, and only a frame
            // around it can show rounded corners
            StyleBoxFlat Frame(Color edge)
            {
                var f = Box(Panel, edge, 12, 2, 10, 10);
                f.ContentMarginTop = 40; f.ExpandMarginTop = 36 + 6;   // the title bar sits in the frame
                f.ExpandMarginLeft = f.ExpandMarginRight = f.ExpandMarginBottom = 6;
                return f;
            }
            var frame = Frame(Accent with { A = 0.8f });
            t.SetStylebox("embedded_border", wt, frame);
            var dim = Frame(Border);
            t.SetStylebox("embedded_unfocused_border", wt, dim);
            t.SetConstant("title_height", wt, 36);
            t.SetColor("title_color", wt, Text);
            t.SetFontSize("title_font_size", wt, 19);
        }
        t.SetStylebox("panel", "AcceptDialog", Box(Panel, null, 0, 0, 18, 14));
        t.SetStylebox("panel", "ConfirmationDialog", Box(Panel, null, 0, 0, 18, 14));

        // panels
        t.SetStylebox("panel", "PanelContainer", Box(Panel, Border, 8, 1, 16, 14));
        t.SetStylebox("panel", "Panel", Box(Panel, Border, 8));
        t.SetTypeVariation("Card", "PanelContainer");
        t.SetStylebox("panel", "Card", Box(Panel, Border, 10, 1, 10, 10));
        t.SetTypeVariation("CardSelected", "PanelContainer");
        t.SetStylebox("panel", "CardSelected", Box(PanelRaised, Accent, 10, 3, 10, 10));
        t.SetTypeVariation("CardHover", "PanelContainer");
        t.SetStylebox("panel", "CardHover", Box(PanelRaised, Hover with { A = 0.7f }, 10, 1, 10, 10));
        t.SetTypeVariation("Overlay", "PanelContainer");
        t.SetStylebox("panel", "Overlay", Box(Background with { A = 0.86f }, Border, 8, 1, 14, 10));

        // buttons
        void ButtonStyles(string type, Color normal, Color hover, Color pressed, Color border, Color font, Color fontHover)
        {
            t.SetStylebox("normal", type, Box(normal, border, 6, 1, 16, 8));
            t.SetStylebox("hover", type, Box(hover, Hover, 6, 1, 16, 8));
            t.SetStylebox("pressed", type, Box(pressed, Accent, 6, 1, 16, 8));
            t.SetStylebox("hover_pressed", type, Box(pressed, Hover, 6, 1, 16, 8));
            t.SetStylebox("disabled", type, Box(Panel with { A = 0.6f }, Border with { A = 0.5f }, 6, 1, 16, 8));
            t.SetStylebox("focus", type, Box(Colors.Transparent, Hover, 6, 2, 16, 8));
            t.SetColor("font_color", type, font);
            t.SetColor("font_hover_color", type, fontHover);
            t.SetColor("font_pressed_color", type, fontHover);
            t.SetColor("font_hover_pressed_color", type, fontHover);
            t.SetColor("font_focus_color", type, font);
            t.SetColor("font_disabled_color", type, Muted with { A = 0.5f });
        }
        ButtonStyles("Button", PanelRaised, new Color("#1F4560"), new Color("#0E3A52"), Border, Text, Colors.White);
        ButtonStyles("OptionButton", PanelRaised, new Color("#1F4560"), new Color("#0E3A52"), Border, Text, Colors.White);
        ButtonStyles("MenuButton", Colors.Transparent, new Color("#1F4560"), new Color("#0E3A52"), Colors.Transparent, Text, Colors.White);
        t.SetTypeVariation("AccentButton", "Button");
        t.SetStylebox("normal", "AccentButton", Box(Accent, Accent, 6, 1, 20, 10));
        t.SetStylebox("hover", "AccentButton", Box(Hover, Hover, 6, 1, 20, 10));
        t.SetStylebox("pressed", "AccentButton", Box(new Color("#2A8FB3"), Hover, 6, 1, 20, 10));
        t.SetStylebox("hover_pressed", "AccentButton", Box(new Color("#2A8FB3"), Hover, 6, 1, 20, 10));
        t.SetStylebox("disabled", "AccentButton", Box(Accent with { A = 0.3f }, Accent with { A = 0.3f }, 6, 1, 20, 10));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            t.SetColor(c, "AccentButton", Background);
        t.SetColor("font_disabled_color", "AccentButton", Background with { A = 0.6f });
        t.SetTypeVariation("FlatButton", "Button");
        t.SetStylebox("normal", "FlatButton", Box(Colors.Transparent, null, 6, 0, 12, 6));
        t.SetStylebox("hover", "FlatButton", Box(PanelRaised, null, 6, 0, 12, 6));
        t.SetStylebox("pressed", "FlatButton", Box(new Color("#0E3A52"), null, 6, 0, 12, 6));
        t.SetStylebox("hover_pressed", "FlatButton", Box(new Color("#0E3A52"), null, 6, 0, 12, 6));
        t.SetColor("font_color", "FlatButton", Muted);
        t.SetColor("font_hover_color", "FlatButton", Text);

        foreach (var type in new[] { "CheckBox", "CheckButton" })
        {
            t.SetStylebox("normal", type, Box(Colors.Transparent, null, 6, 0, 4, 4));
            t.SetStylebox("hover", type, Box(PanelRaised with { A = 0.6f }, null, 6, 0, 4, 4));
            t.SetStylebox("pressed", type, Box(Colors.Transparent, null, 6, 0, 4, 4));
            t.SetStylebox("hover_pressed", type, Box(PanelRaised with { A = 0.6f }, null, 6, 0, 4, 4));
            t.SetColor("font_hover_color", type, Colors.White);
            t.SetColor("font_pressed_color", type, Text);
            t.SetColor("font_hover_pressed_color", type, Colors.White);
        }

        // text input
        foreach (var type in new[] { "LineEdit", "TextEdit" })
        {
            t.SetStylebox("normal", type, Box(Background, Border, 6, 1, 10, 7));
            t.SetStylebox("focus", type, Box(Colors.Transparent, Accent, 6, 2, 10, 7));
            t.SetStylebox("read_only", type, Box(Panel, Border with { A = 0.5f }, 6, 1, 10, 7));
        }

        // popups and windows
        t.SetStylebox("panel", "PopupMenu", Box(PanelRaised, Border, 6, 1, 6, 6));
        t.SetStylebox("hover", "PopupMenu", Box(Accent with { A = 0.25f }, null, 4, 0, 6, 4));
        t.SetColor("font_hover_color", "PopupMenu", Colors.White);
        t.SetStylebox("panel", "PopupPanel", Box(PanelRaised, Border, 8, 1, 12, 10));
        t.SetStylebox("embedded_border", "Window", WithExpand(Box(Panel, Border, 8, 1, 8, 8), 30));
        t.SetStylebox("embedded_unfocused_border", "Window", WithExpand(Box(Panel, Border, 8, 1, 8, 8), 30));
        t.SetColor("title_color", "Window", Text);
        t.SetStylebox("panel", "AcceptDialog", Box(Panel, null, 0, 0, 16, 14));
        t.SetStylebox("panel", "TooltipPanel", Box(PanelRaised, Border, 4, 1, 8, 5));
        t.SetColor("font_color", "TooltipLabel", Text);

        // lists, scroll, sliders, separators
        t.SetStylebox("panel", "ItemList", Box(Background, Border, 6, 1, 6, 6));
        t.SetStylebox("panel", "ScrollContainer", new StyleBoxEmpty());
        t.SetStylebox("scroll", "VScrollBar", Box(Background with { A = 0.5f }, null, 4, 0, 4, 0));
        t.SetStylebox("grabber", "VScrollBar", Box(Border, null, 4, 0, 4, 0));
        t.SetStylebox("grabber_highlight", "VScrollBar", Box(Accent, null, 4, 0, 4, 0));
        t.SetStylebox("grabber_pressed", "VScrollBar", Box(Hover, null, 4, 0, 4, 0));
        t.SetStylebox("slider", "HSlider", Box(Background, Border, 3, 1, 0, 3));
        t.SetStylebox("grabber_area", "HSlider", Box(Accent, null, 3, 0, 0, 3));
        t.SetStylebox("grabber_area_highlight", "HSlider", Box(Hover, null, 3, 0, 0, 3));
        t.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = Border, Thickness = 1 });
        t.SetConstant("separation", "HSeparator", 14);
        t.SetConstant("separation", "VBoxContainer", 8);
        t.SetConstant("separation", "HBoxContainer", 8);
        return t;
    }

    static StyleBoxFlat WithExpand(StyleBoxFlat sb, int title)
    {
        sb.ExpandMarginTop = title;
        sb.ExpandMarginLeft = sb.ExpandMarginRight = sb.ExpandMarginBottom = 6;
        return sb;
    }
}
