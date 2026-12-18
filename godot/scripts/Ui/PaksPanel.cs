using System;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Paks;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>
/// The pak library page (start screen "Paks", prefab menu "Paks..."): add paks (checked like the game checks them; a refused
/// pak says why), see their models and size, locate a moved pak, re-check, remove (forgets it, deletes nothing).
/// </summary>
public partial class PaksPanel : Control
{
    VBoxContainer _list;
    Label _busy;
    bool _working;
    public event Action Closed;

    public PaksPanel()
    {
        Fill(this);
        Theme = UiTheme.Shared;
        MouseFilter = MouseFilterEnum.Stop;
        var shade = Fill(new ColorRect { Color = UiTheme.Background with { A = 0.7f }, MouseFilter = MouseFilterEnum.Stop });
        AddChild(shade);
        var panel = new PanelContainer { AnchorLeft = 0.12f, AnchorRight = 0.88f, AnchorTop = 0.08f, AnchorBottom = 0.92f };
        AddChild(panel);
        var col = VBox(12);
        panel.AddChild(col);
        var head = HBox(12);
        head.AddChild(Lbl("Paks", "HeaderMedium"));
        head.AddChild(Spacer());
        head.AddChild(Btn("Add pak...", AddPak, "AccentButton", 160));
        head.AddChild(Btn("Close", Close, null, 120));
        col.AddChild(head);
        col.AddChild(Lbl("Models from your own cooked .pak files (Unreal 5.6, one content plugin, classic pak, not encrypted). " +
                         "The editor remembers where each pak is; on export the paks you used are copied beside the scene.", "Muted", wrap: true));
        var hint = Lbl("⚠  " + PakLibrary.LicenceHint, wrap: true);
        hint.AddThemeColorOverride("font_color", UiTheme.Warning);
        col.AddChild(hint);
        _busy = Lbl("", "Muted");
        _busy.Visible = false;
        col.AddChild(_busy);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(scroll);
        _list = VBox(8);
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_list);
        Refresh();
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); Close(); }
    }

    void Close() { if (_working) return; Closed?.Invoke(); QueueFree(); }

    void Refresh()
    {
        foreach (var c in _list.GetChildren()) c.QueueFree();
        if (PakLibrary.Paks.Count == 0)
            _list.AddChild(Lbl("No paks yet. Add one with \"Add pak...\".", "Muted"));
        foreach (var p in PakLibrary.Paks.ToList())
        {
            var card = new PanelContainer { ThemeTypeVariation = "Card" };
            var row = HBox(14);
            card.AddChild(row);
            var text = VBox(4);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            text.AddChild(Lbl($"{p.FileName}   ·   plugin {p.Plugin}   ·   {PakLibrary.Gb(p.Size)}", "HeaderSmall"));
            var status = p.Missing ? $"Missing: {p.Path}" : $"{p.Models.Count} model(s), {p.Models.Count(m => m.Readable)} with their shape" +
                                     (p.Unusable > 0 ? $"; {p.Unusable} blueprint(s) / level(s) not usable" : "") + $"   ·   {p.Path}";
            var sl = Lbl(status, "Muted", wrap: true);
            if (p.Missing) sl.AddThemeColorOverride("font_color", UiTheme.Error);
            text.AddChild(sl);
            if (p.Note.Length > 0) { var nl = Lbl(p.Note, wrap: true); nl.AddThemeColorOverride("font_color", UiTheme.Warning); text.AddChild(nl); }
            row.AddChild(text);
            var pak = p;
            if (p.Missing) row.AddChild(Btn("Locate...", () => PickPak($"Where is {pak.FileName}?", path => RunCheck(path, pak)), "AccentButton", 120));
            else row.AddChild(Btn("Check again", () => RunCheck(pak.Path, pak), null, 140));
            row.AddChild(Btn("Remove", () => Confirm(this, "Remove pak", $"Forget {pak.FileName}? The file stays where it is; placed models of it show as missing until you add it again.",
                                                        "Remove", () => { PakLibrary.Remove(pak); Refresh(); }), null, 110));
            _list.AddChild(card);
        }
    }

    void AddPak()
    {
        if (_working) return;
        if (!PakLibrary.HintSeen)
        {
            Confirm(this, "Before you add a pak", PakLibrary.LicenceHint, "I understand", () => { PakLibrary.HintSeen = true; PakLibrary.Save(); AddPak(); });
            return;
        }
        PickPak("Add a pak", path => RunCheck(path, null));
    }

    void PickPak(string title, Action<string> picked)
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, Title = title,
            Filters = new[] { "*.pak ; Unreal pak" }, UseNativeDialog = true, Size = new Vector2I(900, 600),
        };
        d.FileSelected += path => { d.QueueFree(); picked(path); };
        d.Canceled += () => d.QueueFree();
        AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Check a pak in the background; `replaces` is the entry it updates (Locate / Check again).</summary>
    async void RunCheck(string path, PakInfo replaces)
    {
        _working = true;
        _busy.Text = $"Checking {System.IO.Path.GetFileName(path)} ...";
        _busy.Visible = true;
        string cache = ProjectSettings.GlobalizePath(PakLibrary.CacheDir);
        var others = PakLibrary.Paks.Where(p => p != replaces).ToList();
        PakInfo info;
        try { info = await Task.Run(() => PakLibrary.Check(path, cache, others, t => Callable.From(() => _busy.Text = t).CallDeferred())); }
        catch (Exception e) { info = new PakInfo { Path = path, Reason = e.Message }; }
        _working = false;
        _busy.Visible = false;
        if (!IsInsideTree()) return;
        if (!info.Ok) { Info(this, "Pak refused", $"{System.IO.Path.GetFileName(path)} can't be used:\n\n{info.Reason}"); return; }
        if (replaces != null && !string.Equals(replaces.Plugin, info.Plugin, StringComparison.OrdinalIgnoreCase))
        {
            Info(this, "Different pak", $"This pak holds the plugin {info.Plugin}, not {replaces.Plugin}. Add it with \"Add pak...\" instead.");
            return;
        }
        if (replaces != null) PakLibrary.Remove(replaces);
        PakLibrary.Put(info);
        Refresh();
        if (info.Note.Length > 0) Info(this, "Pak added", info.Note);
    }
}
