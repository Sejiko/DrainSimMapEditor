using System.Linq;
using System.Text.RegularExpressions;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The description in the Publish window: Steam's own tags from buttons, and how it looks on the map's Steam page.</summary>
public partial class EditorScreen
{
    void AddDescription(Control b)
    {
        var bar = HBox(6);
        var edit = _finishDescription = new TextEdit
        {
            Text = _project.Description,
            PlaceholderText = "What should players do? Any tips?",
            CustomMinimumSize = new Vector2(0, 130),
            WrapMode = TextEdit.LineWrappingMode.Boundary,
        };
        var look = new RichTextLabel { BbcodeEnabled = true, Visible = false, CustomMinimumSize = edit.CustomMinimumSize, FocusMode = Control.FocusModeEnum.None };
        look.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Background, UiTheme.Border, 6, 1, 12, 8));
        look.AddThemeFontOverride("bold_font", new FontVariation { BaseFont = edit.GetThemeFont("font"), VariationEmbolden = 0.8f });
        look.AddThemeFontOverride("italics_font", new FontVariation { BaseFont = edit.GetThemeFont("font"), VariationTransform = new Transform2D(new Vector2(1, 0.2f), new Vector2(0, 1), Vector2.Zero) });
        void Tag(string text, string tip, System.Action<TextEdit> put)
        {
            var t = Btn(text, () => { put(edit); edit.GrabFocus(); }, null, 0);
            t.FocusMode = Control.FocusModeEnum.None; t.TooltipText = tip; bar.AddChild(t);
        }
        Tag("Heading", "[h1] a heading", e => Wrap(e, "h1"));
        Tag("Bold", "[b] bold text", e => Wrap(e, "b"));
        Tag("Italic", "[i] slanted text", e => Wrap(e, "i"));
        Tag("• List", "[list] each marked line becomes a point", e => WrapList(e, "list"));
        Tag("1. List", "[olist] each marked line gets a number", e => WrapList(e, "olist"));
        bar.AddChild(Spacer());
        var show = new Button { Text = "Show as on Steam", ToggleMode = true, FocusMode = Control.FocusModeEnum.None };
        show.Toggled += on =>
        {
            look.Text = SteamLook(edit.Text); look.Visible = on; edit.Visible = !on; show.Text = on ? "Back to writing" : "Show as on Steam";
            foreach (var t in bar.GetChildren().OfType<Button>()) if (t != show) t.Disabled = on;
        };
        bar.AddChild(show);
        bool had = !string.IsNullOrWhiteSpace(edit.Text);
        edit.TextChanged += () =>
        {
            _project.Description = edit.Text; _dirty = true;
            if (had == !string.IsNullOrWhiteSpace(edit.Text)) return;
            had = !had; RefreshChecks();   // only when there is one or none now: every letter ran all checks
        };
        b.AddChild(bar); b.AddChild(edit); b.AddChild(look);
        b.AddChild(Lbl("Write all of it here: DrainSim's level editor cuts long descriptions short when you upload. After the export you can copy it from here to your map's Steam page.", "Muted", wrap: true));
    }

    /// <summary>The marked text in a tag; nothing marked: an empty tag to write into.</summary>
    static void Wrap(TextEdit e, string tag) => Put(e, $"[{tag}]", e.GetSelectedText(), $"[/{tag}]");

    /// <summary>Each marked line as a point of a list.</summary>
    static void WrapList(TextEdit e, string tag) =>
        Put(e, $"[{tag}]\n", string.Join("\n", e.GetSelectedText().Split('\n').Select(l => "[*]" + l.TrimStart())), $"\n[/{tag}]");

    static void Put(TextEdit e, string before, string text, string after)
    {
        e.BeginComplexOperation();
        if (e.HasSelection()) e.DeleteSelection();
        e.InsertTextAtCaret(before + text);
        int line = e.GetCaretLine(), column = e.GetCaretColumn();
        e.InsertTextAtCaret(after);
        e.SetCaretLine(line); e.SetCaretColumn(column);   // where you go on writing
        e.EndComplexOperation();
    }

    /// <summary>Steam's tags as Godot's: headings big, list points on lines of their own.</summary>
    static string SteamLook(string text)
    {
        text = Regex.Replace(text ?? "", @"\[h1\](.*?)\[/h1\]\n?", "[font_size=24][b]$1[/b][/font_size]\n", RegexOptions.Singleline);
        return Regex.Replace(text, @"\[(o?)list\](.*?)\[/\1list\]\n?", m =>
        {
            string kind = m.Groups[1].Value == "o" ? "ol" : "ul";
            return $"[{kind}]{string.Join("\n", m.Groups[2].Value.Split("[*]", System.StringSplitOptions.TrimEntries | System.StringSplitOptions.RemoveEmptyEntries))}[/{kind}]\n";
        }, RegexOptions.Singleline);
    }
}
