using System;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Small builders shared by the menu screens and the editor HUD.</summary>
public static class Widgets
{
    /// <summary>A comma typed into a number field (German keyboards) counts as the dot; Godot dropped all after it.</summary>
    public static void CommaIsDot(SpinBox spin)
    {
        var line = spin.GetLineEdit();
        line.TextChanged += t =>
        {
            if (!t.Contains(',')) return;
            int caret = line.CaretColumn;
            line.Text = t.Replace(',', '.'); line.CaretColumn = caret;
        };
    }

    public static Label Lbl(string text, string variation = null, bool wrap = false)
    {
        var l = new Label { Text = text };
        if (variation != null) l.ThemeTypeVariation = variation;
        if (wrap) l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return l;
    }

    public static Button Btn(string text, Action onPressed, string variation = null, float minWidth = 0)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(minWidth, 0), FocusMode = Control.FocusModeEnum.None };
        if (variation != null) b.ThemeTypeVariation = variation;
        if (onPressed != null) b.Pressed += onPressed;
        return b;
    }

    public static Control Spacer(bool horizontal = true) => new Control
    {
        SizeFlagsHorizontal = horizontal ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill,
        SizeFlagsVertical = horizontal ? Control.SizeFlags.Fill : Control.SizeFlags.ExpandFill,
    };

    /// <summary>Vertical space (in a VBox).</summary>
    public static Control Gap(float px) => new Control { CustomMinimumSize = new Vector2(0, px), MouseFilter = Control.MouseFilterEnum.Ignore };
    /// <summary>Horizontal space (in an HBox).</summary>
    public static Control HGap(float px) => new Control { CustomMinimumSize = new Vector2(px, 0), MouseFilter = Control.MouseFilterEnum.Ignore };

    public static T Fill<T>(T c) where T : Control
    {
        c.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return c;
    }

    /// <summary>Puts `content` in a frame as tall as it is, or as the window less `spare` when it is taller: then it scrolls
    /// (a menu at a large interface size: Settings, the way back, was out of reach).</summary>
    public static ScrollContainer ScrollIfTall(Control content, float spare)
    {
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(content);
        void Fit() { if (scroll.IsInsideTree()) scroll.CustomMinimumSize = new Vector2(0, Mathf.Min(content.GetCombinedMinimumSize().Y, scroll.GetViewportRect().Size.Y - spare)); }
        content.MinimumSizeChanged += Fit;
        Viewport view = null;
        scroll.TreeEntered += () => { view = scroll.GetViewport(); view.SizeChanged += Fit; Fit(); };
        scroll.TreeExiting += () => { if (view != null) view.SizeChanged -= Fit; view = null; };
        return scroll;
    }

    public static MarginContainer Margins(int left, int top, int right, int bottom)
    {
        var m = new MarginContainer();
        m.AddThemeConstantOverride("margin_left", left);
        m.AddThemeConstantOverride("margin_top", top);
        m.AddThemeConstantOverride("margin_right", right);
        m.AddThemeConstantOverride("margin_bottom", bottom);
        return m;
    }

    public static VBoxContainer VBox(int separation = -1)
    {
        var b = new VBoxContainer();
        if (separation >= 0) b.AddThemeConstantOverride("separation", separation);
        return b;
    }

    public static HBoxContainer HBox(int separation = -1)
    {
        var b = new HBoxContainer();
        if (separation >= 0) b.AddThemeConstantOverride("separation", separation);
        return b;
    }

    /// <summary>Texture from a res:// or disk path: the image file itself when it is there (an imported copy can be
    /// stale when the project runs without the Godot editor), else the imported resource (exported builds). Null if missing.</summary>
    public static Texture2D LoadImage(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (!FileAccess.FileExists(path))
            return path.StartsWith("res://") && ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        var bytes = FileAccess.GetFileAsBytes(path);
        var img = new Image();
        var err = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? img.LoadPngFromBuffer(bytes) : img.LoadJpgFromBuffer(bytes);
        return err == Error.Ok ? ImageTexture.CreateFromImage(img) : null;
    }

    /// <summary>Image filling its box (cropped to keep the aspect).</summary>
    public static TextureRect Picture(Texture2D tex, Vector2 minSize) => new()
    {
        Texture = tex,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        CustomMinimumSize = minSize,
        ClipContents = true,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    /// <summary>Menu background: a base-world preview behind a water-blue gradient (dark on the left).</summary>
    public static Control Backdrop(int level)
    {
        var root = Fill(new Control { MouseFilter = Control.MouseFilterEnum.Ignore });
        root.AddChild(Fill(new ColorRect { Color = UiTheme.Background, MouseFilter = Control.MouseFilterEnum.Ignore }));
        if (LoadImage(BaseWorlds.PreviewPath(level)) is Texture2D tex)
        {
            var pic = Fill(Picture(tex, Vector2.Zero));
            pic.Modulate = new Color(0.75f, 0.9f, 1f);
            root.AddChild(pic);
        }
        var g = new Gradient();
        g.SetColor(0, UiTheme.Background with { A = 0.97f });
        g.SetColor(1, UiTheme.Background with { A = 0.55f });
        g.AddPoint(0.45f, UiTheme.Background with { A = 0.9f });
        var shade = Fill(new TextureRect
        {
            Texture = new GradientTexture2D { Gradient = g, FillFrom = new Vector2(0, 0), FillTo = new Vector2(1, 0), Width = 256, Height = 4 },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        root.AddChild(shade);
        return root;
    }

    /// <summary>Folder picker (the system's own dialog where available).</summary>
    public static void PickFolder(Node parent, string title, string current, Action<string> onPicked)
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = title,
            UseNativeDialog = true,
            Size = new Vector2I(900, 600),
        };
        if (!string.IsNullOrWhiteSpace(current) && System.IO.Directory.Exists(current)) d.CurrentDir = current;
        d.DirSelected += dir => { onPicked(dir); d.QueueFree(); };
        d.Canceled += () => d.QueueFree();
        parent.AddChild(d);
        d.PopupCentered();
    }

    public static void Confirm(Node parent, string title, string text, string okText, Action onOk, bool careful = false)
    {
        var d = new ConfirmationDialog { Title = title, DialogText = text, OkButtonText = okText, DialogAutowrap = true, MinSize = new Vector2I(DialogWidth, 0), Theme = UiTheme.Shared };   // the editor's look: under a 3D node a dialog got the gray default
        Readable(d);
        d.Confirmed += () => { onOk(); d.QueueFree(); };
        d.Canceled += () => d.QueueFree();
        parent.AddChild(d);
        d.PopupCentered();
        // something would be lost: Enter keeps it (UX round 6: Enter in "Exit without saving" threw the changes away)
        if (careful) Callable.From(() => { if (GodotObject.IsInstanceValid(d)) d.GetCancelButton().GrabFocus(); }).CallDeferred();
    }

    /// <summary>Dialog text: wide enough for a sentence a line, a little air between lines and around the text (
    /// the pak dialogs were hard to read).</summary>
    const int DialogWidth = 600;
    static void Readable(AcceptDialog d)
    {
        var l = d.GetLabel();
        l.AddThemeConstantOverride("line_spacing", 8);
        l.CustomMinimumSize = new Vector2(DialogWidth - 60, 0);
    }

    /// <summary>A focused text field keeps the first Esc for itself: with this it goes where the page's Esc goes.</summary>
    public static void EscFrom(Control field, Action esc) => field.GuiInput += e =>
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) { field.AcceptEvent(); esc(); }
    };

    public static void Info(Node parent, string title, string text)
    {
        var d = new AcceptDialog { Title = title, DialogText = text, DialogAutowrap = true, MinSize = new Vector2I(DialogWidth, 0), Theme = UiTheme.Shared };
        Readable(d);
        d.Confirmed += () => d.QueueFree();
        d.Canceled += () => d.QueueFree();
        parent.AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Ask for a line of text.</summary>
    public static void Prompt(Node parent, string title, string label, string initial, string okText, Action<string> onOk, int max = 0)
    {
        var d = new ConfirmationDialog { Title = title, OkButtonText = okText, MinSize = new Vector2I(460, 0), Theme = UiTheme.Shared };
        var box = VBox();
        box.AddChild(Lbl(label));
        var edit = new LineEdit { Text = initial ?? "", SelectAllOnFocus = true, MaxLength = max };
        box.AddChild(edit);
        d.AddChild(box);
        d.RegisterTextEnter(edit);
        d.Confirmed += () => { if (edit.Text.Trim().Length > 0) onOk(edit.Text.Trim()); d.QueueFree(); };
        d.Canceled += () => d.QueueFree();
        parent.AddChild(d);
        d.PopupCentered();
        edit.GrabFocus();
    }
}
