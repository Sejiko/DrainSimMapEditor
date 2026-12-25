using System;
using System.Collections.Generic;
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
/// the page was hard to read; no Workshop folder button; pick the file first, then agree to the licence.
/// </summary>
public partial class PaksPanel : Control
{
    VBoxContainer _list;
    Label _busy, _count;
    bool _working;
    public event Action Closed;

    readonly string _workshop;   // Steam's Workshop folder for DrainSim (to name a pak's map), or null

    readonly List<(string Plugin, int Count)> _needed;   // paks the open level uses and the editor does not have

    /// <summary>Paks found on the computer (null: still looking) and where to look besides the Workshop folder.</summary>
    List<PakFinder.Found> _found;
    readonly string[] _alsoIn;

    public PaksPanel(string workshopDir = null, List<(string Plugin, int Count)> needed = null, params string[] alsoIn)
    {
        _needed = needed ?? new(); _alsoIn = alsoIn;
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
        Look();
    }

    /// <summary>Looks for paks in the background, so that they are one click away (playtest 3).</summary>
    async void Look()
    {
        var dirs = new[] { _workshop }.Concat(_alsoIn ?? Array.Empty<string>()).Append(OS.GetSystemDir(OS.SystemDir.Downloads)).Append(PakLibrary.LastDir)
            .Concat(PakLibrary.Paks.Select(p => System.IO.Path.GetDirectoryName(p.Path))).ToList();
        var found = await Task.Run(() => PakFinder.Find(dirs));
        if (!IsInstanceValid(this) || !IsInsideTree()) return;
        _found = found; Refresh();
    }

    PakFinder.Found FoundOf(string plugin) => _found?.FirstOrDefault(f => string.Equals(f.Plugin, plugin, StringComparison.OrdinalIgnoreCase));

    /// <summary>The paks lying on the computer that are not in the library yet.</summary>
    void AddFound()
    {
        var head = HBox(10); head.AddChild(Lbl("Found on your computer", "HeaderSmall"));
        _list.AddChild(Gap(6)); _list.AddChild(head);
        if (_found == null) { _list.AddChild(Lbl("Looking in your Workshop maps, Downloads and DrainSim's scenes ...", "Muted")); return; }
        var rest = _found.Where(f => PakLibrary.ByPlugin(f.Plugin) == null && !_needed.Any(n => string.Equals(n.Plugin, f.Plugin, StringComparison.OrdinalIgnoreCase))).ToList();
        if (rest.Count == 0) _list.AddChild(Lbl("No other paks in your Workshop maps, Downloads and DrainSim's scenes. \"Add pak...\" takes one from anywhere.", "Muted", wrap: true));
        foreach (var f in rest)
        {
            var card = new PanelContainer { ThemeTypeVariation = "Card", TooltipText = f.Path };
            var row = HBox(14); card.AddChild(row);
            var text = VBox(2); text.SizeFlagsHorizontal = SizeFlags.ExpandFill; row.AddChild(text);
            text.AddChild(Lbl($"{System.IO.Path.GetFileNameWithoutExtension(f.Path)}   ({PakLibrary.Gb(f.Size)})"));
            text.AddChild(Lbl(Where(f.Path), "Muted", wrap: true));
            var path = f.Path;
            var add = Btn("Add", () => AddPakFile(path), null, 130); add.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(add);
            _list.AddChild(card);
        }
    }

    /// <summary>Where a pak's file is, short ("From your Workshop map X" / "In /full/folder" read oddly):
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

    public override void _Input(InputEvent e)   // before the Tab search behind it, which took the first Esc
    {
        if (IsVisibleInTree() && e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); Close(); }
    }

    void Close() { if (_working) return; Closed?.Invoke(); QueueFree(); }

    static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    void Refresh()
    {
        foreach (var c in _list.GetChildren()) c.QueueFree();
        int n = PakLibrary.Paks.Count;
        _count.Text = n > 0 ? $"({n})" : "";
        foreach (var (plugin, count) in _needed.Where(x => PakLibrary.ByPlugin(x.Plugin) == null))
        {   // not in the library at all (one whose file moved has its own card with "Locate...")
            var card = new PanelContainer { ThemeTypeVariation = "Card" };
            var row = HBox(14); card.AddChild(row);
            var text = VBox(4); text.SizeFlagsHorizontal = SizeFlags.ExpandFill; row.AddChild(text);
            text.AddChild(Lbl(plugin, "HeaderSmall"));
            var why = Lbl(count > 0 ? $"This level uses {Plural(count, "model", "models")} from this pak, but it is not in your paks." : "This map is built in this pak, but it is not in your paks.", wrap: true); why.AddThemeColorOverride("font_color", UiTheme.Error);
            text.AddChild(why);
            var here = FoundOf(plugin);
            if (here != null) text.AddChild(Lbl($"Found it.  {Where(here.Path)}", wrap: true));
            else if (_found == null) text.AddChild(Lbl("Looking for it on your computer ...", "Muted"));
            var ways = VBox(6); ways.SizeFlagsVertical = SizeFlags.ShrinkCenter; row.AddChild(ways);
            if (here != null) ways.AddChild(Btn("Add it", () => AddPakFile(here.Path), "AccentButton", 130));
            ways.AddChild(Btn(here != null ? "Another file..." : "Find it...", () => { if (!_working) PickPak($"Where is the pak \"{plugin}\"?", AddPakFile); }, here != null ? "FlatButton" : "AccentButton", 130));
            _list.AddChild(card);
        }
        if (n == 0 && _needed.Count == 0)
        {
            var empty = new PanelContainer { ThemeTypeVariation = "Card" };
            var ev = VBox(6);
            empty.AddChild(ev);
            ev.AddChild(Lbl("No paks yet", "HeaderSmall"));
            ev.AddChild(Lbl("Click \"Add pak...\" and pick a .pak file.", "Muted", wrap: true));
            _list.AddChild(empty);
            AddFound();
            return;
        }
        foreach (var p in PakLibrary.Paks.OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase).ToList())
            _list.AddChild(Card(p));
        AddFound();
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
        if (!p.Ok && !p.Missing) { var bad = Lbl($"The game would not load it any more: {p.Reason} Its models are left out of exports.", wrap: true); bad.AddThemeColorOverride("font_color", UiTheme.Error); text.AddChild(bad); }
        if (p.TestOnly) { var tl = Lbl("Only for testing: levels with it can be played, but not exported to DrainSim's level editor.", wrap: true); tl.AddThemeColorOverride("font_color", UiTheme.Warning); text.AddChild(tl); }
        if (p.Note.Length > 0) { var nl = Lbl(p.Note, wrap: true); nl.AddThemeColorOverride("font_color", UiTheme.Warning); text.AddChild(nl); }
        card.TooltipText = $"{p.Path}\nPlugin: {p.Plugin}" + (p.Unusable > 0 ? $"\n{Plural(p.Unusable, "blueprint or level", "blueprints or levels")} left out (the game can't place them)" : "");
        row.AddChild(text);

        var buttons = VBox(6);
        buttons.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var pak = p;
        if (p.Missing && FoundOf(p.Plugin) is { } moved)
        {
            text.AddChild(Lbl($"Found it.  {Where(moved.Path)}", wrap: true));
            buttons.AddChild(Btn("Use this one", () => { if (!_working) RunCheck(moved.Path, pak); }, "AccentButton", 130));
        }
        if (p.Missing) buttons.AddChild(Btn("Locate...", () => PickPak($"Where is {pak.FileName} now?", path => RunCheck(path, pak)), FoundOf(p.Plugin) != null ? "FlatButton" : "AccentButton", 130));
        else
        {
            var again = Btn("Check again", () => RunCheck(pak.Path, pak), null, 130);
            again.TooltipText = "Read the file again, after you changed it";
            buttons.AddChild(again);
        }
        if (p.TestOnly)
            buttons.AddChild(Btn("I may publish it", () => Confirm(this, "Allowed to publish", $"Did you make {pak.FileName}, or did its maker allow you to publish it?", "Yes",
                                                                   () => { pak.TestOnly = false; PakLibrary.Save(); Refresh(); }), null, 130));
        buttons.AddChild(Btn("Remove", () => Confirm(this, "Remove pak", $"Remove {pak.FileName} from your paks?\n\nThe file itself is not deleted. " +
                                                     "Its models in your maps show as missing until you add it again.",
                                                     "Remove", () => { PakLibrary.Remove(pak); Refresh(); }), null, 130));
        row.AddChild(buttons);
        return card;
    }

    /// <summary>"Add pak...": pick the file first, then say yes to its licence, then it is checked.</summary>
    void AddPak()
    {
        if (_working) return;
        PickPak("Add a pak", AddPakFile);
    }

    /// <summary>A pak picked: asks for a yes on its licence (every pak, every time), then checks and adds it.</summary>
    public void AddPakFile(string path)
    {
        if (_working) return;
        var d = new ConfirmationDialog
        {
            Title = "Whose models are these?", OkButtonText = "Yes, add it", DialogAutowrap = true, MinSize = new Vector2I(640, 0), Theme = UiTheme.Shared,
            DialogText = $"{System.IO.Path.GetFileName(path)}\n\n" +
                "The models in a pak belong to the person who made them.\n\n" +
                "Just trying them out? Choose \"Only for testing\": you can play a level with them in DrainSim, but not export it to DrainSim's level editor.\n\n" +
                "Publishing a map uploads its paks too, and you confirm to Steam that you made them or are allowed to use them. If you are not, " +
                "Steam can remove your map and limit or close your account, and the maker can take legal steps.\n\n" +
                "Did you make this pak, or did its maker allow you to use it?",
        };
        d.GetLabel().AddThemeConstantOverride("line_spacing", 8); d.GetLabel().CustomMinimumSize = new Vector2(580, 0);
        d.AddButton(TestOnlyText, true, "test");
        void Go(bool test) { d.Hide(); d.QueueFree(); PakLibrary.HintSeen = true; RunCheck(path, null, test); }
        d.Confirmed += () => Go(false); d.CustomAction += _ => Go(true); d.Canceled += () => d.QueueFree();
        AddChild(d); d.PopupCentered();
    }
    public const string TestOnlyText = "Only for testing";

    /// <summary>Opened to add the paks a scene needs: closes by itself once they are all there.</summary>
    public bool CloseWhenComplete;

    void PickPak(string title, Action<string> picked)
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, Title = title,
            Filters = new[] { "*.pak ; Pak files" }, UseNativeDialog = !OS.GetCmdlineUserArgs().Any(App.IsSelfTest), Size = new Vector2I(900, 600),   // (Windows waits for a person in its own dialog)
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
    async void RunCheck(string path, PakInfo replaces, bool testOnly = false)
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
        if (!info.Ok && replaces != null) { PakLibrary.MarkBad(replaces, info.Reason); Refresh(); }
        if (!info.Ok) { Info(this, "This pak can't be used", $"The game would not load {name}.\n\nWhy: {info.Reason}"); return; }
        if (replaces != null && !string.Equals(replaces.Plugin, info.Plugin, StringComparison.OrdinalIgnoreCase))
        {
            Info(this, "That's a different pak", $"{name} is not {replaces.FileName} (it holds other models).\n\nTo add it as a new pak, use \"Add pak...\".");
            return;
        }
        info.TestOnly = replaces?.TestOnly ?? testOnly;
        if (replaces != null) PakLibrary.Remove(replaces);
        PakLibrary.Put(info);
        Refresh();
        if (CloseWhenComplete && _needed.All(n => PakLibrary.ByPlugin(n.Plugin) is { Ok: true, Missing: false })) { Close(); return; }
        if (info.Note.Length > 0) Info(this, "Pak added", info.Note);
    }
}
