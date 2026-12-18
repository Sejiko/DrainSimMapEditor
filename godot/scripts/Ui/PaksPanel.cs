using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Paks;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// The pak library page (start screen "Paks", prefab menu "Paks..."): your paks as cards (models, size, where the file
/// is), "Add pak..." (pick the file, then say yes to its licence, then it is checked like the game checks it; a refused
/// pak says why), locate a moved pak, check again, remove (forgets it, deletes nothing).
/// PO 2026-12-18: the page was hard to read; no Workshop folder button; pick the file first, then agree to the licence.
/// </summary>
public partial class PaksPanel : Control
{
    VBoxContainer _list;
    Label _busy, _count;
    bool _working;
    public event Action Closed;

    readonly string _workshop;   // Steam's Workshop folder for DrainSim (to name a pak's map), or null

    public PaksPanel(string workshopDir = null)
    {
        _workshop = workshopDir != null && System.IO.Directory.Exists(workshopDir) ? System.IO.Path.GetFullPath(workshopDir) : null;
        Fill(this);
        Theme = UiTheme.Shared;
        MouseFilter = MouseFilterEnum.Stop;
        AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.7f }, MouseFilter = MouseFilterEnum.Stop }));
        var panel = new PanelContainer { AnchorLeft = 0.18f, AnchorRight = 0.82f, AnchorTop = 0.08f, AnchorBottom = 0.92f };
        AddChild(panel);
        var col = VBox(16);
        panel.AddChild(col);

        var head = HBox(12);
        var titles = VBox(2);
        titles.AddChild(Lbl("Paks", "HeaderMedium"));
        titles.AddChild(Lbl("Extra 3D models for your maps", "Muted"));
        head.AddChild(titles);
        head.AddChild(Spacer());
        var add = Btn("Add pak...", AddPak, "AccentButton", 160);
        add.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        add.TooltipText = "Pick a .pak file on your computer";
        head.AddChild(add);
        var close = Btn("Close", Close, null, 120);
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(close);
        col.AddChild(head);

        col.AddChild(Lbl("A pak is a file full of 3D models. Add one, and its models appear in the Tab menu under PAKS.", wrap: true));

        var listHead = HBox(10);
        listHead.AddChild(Lbl("Your paks", "HeaderSmall"));
        _count = Lbl("", "Muted");
        _count.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        listHead.AddChild(_count);
        listHead.AddChild(Spacer());
        _busy = Lbl("", "Muted");
        _busy.Visible = false;
        listHead.AddChild(_busy);
        col.AddChild(listHead);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(scroll);
        _list = VBox(8);
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_list);

        // good to know, short, at the bottom
        var foot = VBox(4);
        foot.AddChild(new HSeparator());
        foreach (var line in new[]
        {
            "Only add models you made yourself or are allowed to use. Publishing a map uploads its paks too.",
            "Exporting a map copies its paks next to the scene. Keep the original pak where it is: every export copies it from there.",
            "Making your own? Unreal Engine 5.6, one content plugin, packaged with \"Use Io Store\" and encryption both turned off.",
        })
            foot.AddChild(Lbl(line, "Muted", wrap: true));
        col.AddChild(foot);
        Refresh();
    }

    /// <summary>Where a pak's file is, short (PO 2026-12-18: "From your Workshop map X" / "In /full/folder" read oddly):
    /// "Location: Steam Workshop › Village Classic" for a downloaded Workshop map's pak, else "Location: ~/Downloads".</summary>
    string Where(string path)
    {
        string full = System.IO.Path.GetFullPath(path), dir = System.IO.Path.GetDirectoryName(full);
        if (_workshop != null && System.IO.Path.GetDirectoryName(dir) == _workshop) return $"Location: Steam Workshop  ›  {MapName(dir)}";
        return $"Location: {Short(dir)}";
    }

    /// <summary>A path with the home folder written as ~ (Linux), so the part that matters fits on the line.</summary>
    static string Short(string path)
    {
        string home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        if (OS.GetName() != "Windows" && home.Length > 1 && (path == home || path.StartsWith(home + "/"))) return "~" + path[home.Length..];
        return path;
    }

    /// <summary>A Workshop map's name (its scene file), else its Workshop number.</summary>
    static string MapName(string itemDir) =>
        (GamePaths.SceneNameIn(itemDir) is string n ? n.Replace('_', ' ') : null) ?? System.IO.Path.GetFileName(itemDir);

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); Close(); }
    }

    void Close() { if (_working) return; Closed?.Invoke(); QueueFree(); }

    static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    void Refresh()
    {
        foreach (var c in _list.GetChildren()) c.QueueFree();
        int n = PakLibrary.Paks.Count;
        _count.Text = n > 0 ? $"({n})" : "";
        if (n == 0)
        {
            var empty = new PanelContainer { ThemeTypeVariation = "Card" };
            var ev = VBox(6);
            empty.AddChild(ev);
            ev.AddChild(Lbl("No paks yet", "HeaderSmall"));
            ev.AddChild(Lbl("Click \"Add pak...\" and pick a .pak file.", "Muted", wrap: true));
            _list.AddChild(empty);
            return;
        }
        foreach (var p in PakLibrary.Paks.OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase).ToList())
            _list.AddChild(Card(p));
    }

    Control Card(PakInfo p)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card" };
        var row = HBox(14);
        card.AddChild(row);
        var text = VBox(4);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var title = HBox(12);
        title.AddChild(Lbl(System.IO.Path.GetFileNameWithoutExtension(p.FileName), "HeaderSmall"));
        if (!p.Missing)
        {
            var size = Lbl(PakLibrary.Gb(p.Size), "Muted");
            size.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            title.AddChild(size);
        }
        text.AddChild(title);
        if (p.Missing)
        {
            var ml = Lbl("File not found. Was it moved or deleted? Click \"Locate...\" to show where it is now.", wrap: true);
            ml.AddThemeColorOverride("font_color", UiTheme.Error);
            text.AddChild(ml);
            text.AddChild(Lbl($"Last location: {Short(p.Path)}", "Muted", wrap: true));
        }
        else
        {
            int boxes = p.Models.Count(m => !m.Readable);
            text.AddChild(Lbl(Plural(p.Models.Count, "model", "models") +
                              (boxes > 0 ? $"  ·  {boxes} shown as plain boxes (the editor can't read their shape; in game they look right)" : ""), wrap: true));
            text.AddChild(Lbl(Where(p.Path), "Muted", wrap: true));
        }
        if (p.Note.Length > 0) { var nl = Lbl(p.Note, wrap: true); nl.AddThemeColorOverride("font_color", UiTheme.Warning); text.AddChild(nl); }
        card.TooltipText = $"{p.Path}\nPlugin: {p.Plugin}" + (p.Unusable > 0 ? $"\n{Plural(p.Unusable, "blueprint or level", "blueprints or levels")} left out (the game can't place them)" : "");
        row.AddChild(text);

        var buttons = VBox(6);
        buttons.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var pak = p;
        if (p.Missing) buttons.AddChild(Btn("Locate...", () => PickPak($"Where is {pak.FileName} now?", path => RunCheck(path, pak)), "AccentButton", 130));
        else
        {
            var again = Btn("Check again", () => RunCheck(pak.Path, pak), null, 130);
            again.TooltipText = "Read the file again, after you changed it";
            buttons.AddChild(again);
        }
        buttons.AddChild(Btn("Remove", () => Confirm(this, "Remove pak", $"Remove {pak.FileName} from your paks?\n\nThe file itself is not deleted. " +
                                                     "Its models in your maps show as missing until you add it again.",
                                                     "Remove", () => { PakLibrary.Remove(pak); Refresh(); }), null, 130));
        row.AddChild(buttons);
        return card;
    }

    /// <summary>"Add pak...": pick the file first, then say yes to its licence (PO 2026-12-18), then it is checked.</summary>
    void AddPak()
    {
        if (_working) return;
        PickPak("Add a pak", AddPakFile);
    }

    /// <summary>A pak picked: asks for a yes on its licence (every pak, every time), then checks and adds it.</summary>
    public void AddPakFile(string path)
    {
        if (_working) return;
        Confirm(this, "Can you use these models?",
                $"{System.IO.Path.GetFileName(path)}\n\n" +
                "The models in a pak belong to the person who made them. When you publish a map, its paks are uploaded with it, " +
                "and you are responsible for what you upload.\n\n" +
                "Did you make this pak, or did its maker allow you to use it?",
                "Yes, add it", () => { PakLibrary.HintSeen = true; RunCheck(path, null); });
    }

    void PickPak(string title, Action<string> picked)
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, Title = title,
            Filters = new[] { "*.pak ; Pak files" }, UseNativeDialog = true, Size = new Vector2I(900, 600),
        };
        string start = PakLibrary.LastDir;
        if (string.IsNullOrEmpty(start) || !System.IO.Directory.Exists(start)) start = OS.GetSystemDir(OS.SystemDir.Downloads);
        if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(start)) d.CurrentDir = start;
        d.FileSelected += path =>
        {
            d.QueueFree();
            PakLibrary.LastDir = System.IO.Path.GetDirectoryName(path) ?? "";
            PakLibrary.Save();
            picked(path);
        };
        d.Canceled += () => d.QueueFree();
        AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Check a pak in the background; `replaces` is the entry it updates (Locate / Check again).</summary>
    async void RunCheck(string path, PakInfo replaces)
    {
        _working = true;
        _busy.Text = $"Reading {System.IO.Path.GetFileName(path)} ...";
        _busy.Visible = true;
        string cache = ProjectSettings.GlobalizePath(PakLibrary.CacheDir);
        var others = PakLibrary.Paks.Where(p => p != replaces).ToList();
        PakInfo info;
        try { info = await Task.Run(() => PakLibrary.Check(path, cache, others, t => Callable.From(() => _busy.Text = t).CallDeferred())); }
        catch (Exception e) { info = new PakInfo { Path = path, Reason = e.Message }; }
        _working = false;
        _busy.Visible = false;
        if (!IsInsideTree()) return;
        string name = System.IO.Path.GetFileName(path);
        if (!info.Ok) { Info(this, "This pak can't be used", $"The game would not load {name}.\n\nWhy: {info.Reason}"); return; }
        if (replaces != null && !string.Equals(replaces.Plugin, info.Plugin, StringComparison.OrdinalIgnoreCase))
        {
            Info(this, "That's a different pak", $"{name} is not {replaces.FileName} (it holds other models).\n\nTo add it as a new pak, use \"Add pak...\".");
            return;
        }
        if (replaces != null) PakLibrary.Remove(replaces);
        PakLibrary.Put(info);
        Refresh();
        if (info.Note.Length > 0) Info(this, "Pak added", info.Note);
    }
}
