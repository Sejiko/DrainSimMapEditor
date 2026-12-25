using System.Linq;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Tooltips in lines of a readable length: Godot draws a tooltip as one line, a long one ran across the whole screen.</summary>
public static class Tooltips
{
    const float Widest = 460;

    /// <summary>For the tree's NodeAdded: the label of a tooltip about to show (its size is taken after this).</summary>
    public static void Wrap(Node n)
    {
        if (n is Label { ThemeTypeVariation: var v } l && v == "TooltipLabel")
            l.Text = InLines(l.Text, l.GetThemeFont("font"), l.GetThemeFontSize("font_size"));
    }

    /// <summary>The text with line breaks between words; its own breaks stay.</summary>
    public static string InLines(string text, Font font, int size, float widest = Widest)
    {
        float Wide(string s) => font.GetStringSize(s, HorizontalAlignment.Left, -1, size).X;
        return string.Join("\n", text.Split('\n').Select(line =>
        {
            float all = Wide(line);
            if (all <= widest) return line;
            float each = Mathf.Min(widest, all / Mathf.Ceil(all / widest) * 1.12f);   // about even: no single word on the last line
            string done = "", now = "";
            foreach (var word in line.Split(' '))
            {
                string next = now.Length == 0 ? word : now + " " + word;
                if (now.Length > 0 && Wide(next) > each) { done += now + "\n"; now = word; } else now = next;
            }
            return done + now;
        }));
    }
}
