using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Start menu > Import scene: the scenes in DrainSim's SaveScenes folder, in the Workshop items the user is
/// subscribed to and in folders the user added (each with its picture); "Import a file" takes any scene .json. Picking one
/// makes a new level from it (SceneImporter), shows what was read and what was left out, and opens it.</summary>
public partial class ImportPanel : AcceptDialog
{
    readonly App _app;
    readonly VBoxContainer _list, _folders;
    readonly LineEdit _search;
    readonly List<(string Text, Control Row)> _rows = new();
    Label _none;

    public ImportPanel(App app)
    {
        _app = app;
        Title = "Import a DrainSim scene";
        OkButtonText = "Close";
        MinSize = new Vector2I(880, 660);
        var box = VBox(10);
        AddChild(box);
        var lead = Lbl("Makes a new level from a scene: the base world, weather, start, truck, goals, boxes, the game's objects, dirt and standing water. Models from paks come along when the pak is in your library (Paks).", "Muted", wrap: true);
        lead.CustomMinimumSize = new Vector2(840, 0);
        box.AddChild(lead);
        // playtest 3, L: loading other people's work is easy, and it is said what that means
        var mind = Lbl("Workshop maps and their paks belong to the people who made them. Look and learn; to publish something with their work in it you need their permission.", wrap: true);
        mind.CustomMinimumSize = new Vector2(840, 0); mind.AddThemeColorOverride("font_color", UiTheme.Warning);
        box.AddChild(mind);
        var buttons = HBox(10);
        _search = new LineEdit { PlaceholderText = "Search scenes", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(240, 0) };
        _search.TextChanged += _ => Sift();
        buttons.AddChild(_search);
        buttons.AddChild(Btn("Add a folder…", AddFolder, null, 160));
        buttons.AddChild(Btn("Import a file…", PickFile, null, 160));
        var where = Lbl("Searched: level editor, Workshop, Downloads", "Muted");
        where.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        buttons.AddChild(where);
        box.AddChild(buttons);
        _folders = VBox(4);
        box.AddChild(_folders);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(840, 440), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        box.AddChild(scroll);
        _list = VBox(6);
        _list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(_list);
        // --import-dir DIR (pictures and tests): an extra folder for this run, not saved
        if (App.Arg(OS.GetCmdlineUserArgs(), "--import-dir") is string extra && !app.Settings.ImportDirs.Contains(extra))
            app.Settings.ImportDirs = app.Settings.ImportDirs.Append(extra).ToArray();
        Refill();
        if (!app.Settings.ImportNoticeSeen) VisibilityChanged += FirstTime;
    }

    /// <summary>The very first time: what other people's maps and paks may be used for.</summary>
    void FirstTime()
    {
        if (!Visible || _app.Settings.ImportNoticeSeen) return;
        _app.Settings.ImportNoticeSeen = true;
        if (_app.Settings.ProjectsDirRunOverride == null) _app.Settings.Save();
        Callable.From(() => Info(this, "Other people's work", NoticeText)).CallDeferred();
    }

    public const string NoticeText = "You can open Workshop maps and paks here. They belong to the people who made them.\n\n" +
        "Opening one to look at it or to learn from it stays on your computer.\n\n" +
        "Publishing is different: when you upload, you confirm to Steam that you made it or are allowed to use it. If you are not, " +
        "Steam can remove your map and limit or close your account, and the maker can take legal steps.\n\n" +
        "So ask the maker first, or import it \"Only for testing\": such a level can be played, but not exported. This note comes only once.";

    bool? _testOnly;   // the answer for the scene being imported

    /// <summary>A scene that does not lie in your own level editor's folder: whose is it?</summary>
    bool IsMine(string json) => !string.IsNullOrEmpty(_app.Settings.ScenesDir) && Path.GetFullPath(json).StartsWith(Path.GetFullPath(_app.Settings.ScenesDir) + Path.DirectorySeparatorChar);

    void AskWhose(string json)
    {
        var parent = GetParent();
        var d = new ConfirmationDialog
        {
            Title = "Whose level is this?", OkButtonText = "Yes, I may publish it", DialogAutowrap = true, MinSize = new Vector2I(640, 0), Theme = UiTheme.Shared,
            DialogText = $"{Path.GetFileNameWithoutExtension(json)}\n\n" +
                "A level belongs to the person who made it.\n\n" +
                $"Just looking or trying it out? Choose \"{PaksPanel.TestOnlyText}\": you can change it and play it in DrainSim, but not export it to DrainSim's level editor.\n\n" +
                "Did you make this level, or did its maker allow you to publish it?",
        };
        d.GetLabel().AddThemeConstantOverride("line_spacing", 8); d.GetLabel().CustomMinimumSize = new Vector2(580, 0);
        d.AddButton(PaksPanel.TestOnlyText, true, "test");
        void Go(bool test) { d.Hide(); d.QueueFree(); _testOnly = test; Import(json, asked: false); }
        d.Confirmed += () => Go(false); d.CustomAction += _ => Go(true); d.Canceled += () => { d.QueueFree(); PopupCentered(); };
        Hide();
        parent.AddChild(d); d.PopupCentered();
    }

    /// <summary>For a Workshop map: a line in the report about whose it is.</summary>
    string Whose(string json) => _app.Settings.GameValid && Path.GetFullPath(json).StartsWith(Path.GetFullPath(_app.Settings.Game.WorkshopDir) + Path.DirectorySeparatorChar)
        ? "\n\nThis map belongs to the person who made it: ask them before you publish anything with their work in it." : "";

    /// <summary>Only the scenes that fit the search.</summary>
    void Sift()
    {
        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries); int shown = 0;
        foreach (var (text, row) in _rows) if (row.Visible = words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase))) shown++;
        if (_none != null) _none.Visible = shown == 0 && _rows.Count > 0;
    }

    void Refill()
    {
        _rows.Clear();
        foreach (var c in _folders.GetChildren()) c.QueueFree();
        foreach (var c in _list.GetChildren()) c.QueueFree();
        foreach (var dir in _app.Settings.ImportDirs)
        {
            var row = HBox(10);
            var l = Lbl($"Folder: {dir}" + (Directory.Exists(dir) ? "" : "  (not found)"), "Muted");
            l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            l.ClipText = true;
            l.TooltipText = dir;
            row.AddChild(l);
            row.AddChild(Btn("Remove", () => SetDirs(_app.Settings.ImportDirs.Where(d => d != dir).ToArray()), null, 110));
            _folders.AddChild(row);
        }
        var scenes = Scenes(_app.Settings);
        if (scenes.Count == 0)
            _list.AddChild(Lbl(_app.Settings.GameValid || _app.Settings.ImportDirs.Length > 0
                ? "No scenes found. Add the folder that holds a scene (its .json and _Height.exr files), or import the file itself."
                : "Set the DrainSim folder in Settings first, or add a folder with scenes.", wrap: true));
        foreach (var (json, where) in scenes) { var row = Row(json, where); _list.AddChild(row); _rows.Add(($"{Path.GetFileNameWithoutExtension(json).Replace('_', ' ')} {Path.GetFileNameWithoutExtension(json)} {where}", row)); }
        _none = Lbl("No scene fits.", "Muted"); _list.AddChild(_none);
        Sift();
    }

    void SetDirs(string[] dirs)
    {
        _app.Settings.ImportDirs = dirs;
        if (_app.Settings.ProjectsDirRunOverride == null) _app.Settings.Save();
        Refill();
    }

    void AddFolder() => PickFolder(this, "A folder with DrainSim scenes", _app.Settings.ImportDirs.LastOrDefault() ?? _app.Settings.ScenesDir, dir =>
    {
        dir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
        if (!_app.Settings.ImportDirs.Contains(dir)) SetDirs(_app.Settings.ImportDirs.Append(dir).ToArray());
    });

    void PickFile()
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = "A DrainSim scene (.json)",
            Filters = new[] { "*.json ; DrainSim scene" },
            UseNativeDialog = true,
            Size = new Vector2I(900, 600),
        };
        if (Directory.Exists(_app.Settings.ScenesDir)) d.CurrentDir = _app.Settings.ScenesDir;
        d.FileSelected += f => { d.QueueFree(); Import(f); };
        d.Canceled += () => d.QueueFree();
        AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Scene files: the level editor's own saves first, then Workshop items, then the added folders (newest
    /// first in each). An added folder is searched itself and one level down (a copied Workshop or SaveScenes folder).</summary>
    public static List<(string Json, string Where)> Scenes(AppSettings s)
    {
        var found = new List<(string, string)>();
        var seen = new HashSet<string>();
        void From(string dir, string where, bool top, bool sub)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            IEnumerable<string> files = Array.Empty<string>();
            try
            {
                if (top) files = files.Concat(Directory.GetFiles(dir, "*.json"));
                if (sub) files = files.Concat(Directory.GetDirectories(dir).SelectMany(d => Directory.GetFiles(d, "*.json")));
                files = files.Where(f => File.Exists(Path.ChangeExtension(f, null) + "_voxel.sav") || File.Exists(Path.ChangeExtension(f, null) + "_Height.exr"))
                    .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            foreach (var f in files) if (seen.Add(Path.GetFullPath(f))) found.Add((f, where));
        }
        From(s.ScenesDir, "Level editor", top: true, sub: false);
        if (s.GameValid) From(s.Game.WorkshopDir, "Workshop", top: false, sub: true);
        if (s.ProjectsDirRunOverride == null) From(OS.GetSystemDir(OS.SystemDir.Downloads), "Downloads", top: true, sub: true);   // (not in tests and pictures)
        foreach (var dir in s.ImportDirs ?? Array.Empty<string>()) From(dir, Path.GetFileName(dir.TrimEnd('/', '\\')) is { Length: > 0 } n ? n : dir, top: true, sub: true);
        return found;
    }

    Control Row(string json, string where)
    {
        string name = Path.GetFileNameWithoutExtension(json);
        var card = new PanelContainer { ThemeTypeVariation = "Card" };
        var row = HBox(14);
        card.AddChild(row);
        string thumb = Path.Combine(Path.GetDirectoryName(json)!, name + "_Thumbnail.jpg");
        Texture2D tex = null;
        if (File.Exists(thumb))
        {
            var img = Image.LoadFromFile(thumb);
            if (img != null) { img.Resize(192, 108, Image.Interpolation.Bilinear); tex = ImageTexture.CreateFromImage(img); }   // small: a list of big JPGs held a lot of memory
        }
        row.AddChild(new TextureRect { Texture = tex, CustomMinimumSize = new Vector2(192, 108), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered });
        var text = VBox(4);
        text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        text.AddChild(Lbl(name, "HeaderMedium"));
        text.AddChild(Lbl($"{where}  ·  {File.GetLastWriteTime(json):yyyy-MM-dd}", "Muted"));
        row.AddChild(text);
        var go = Btn("Import", () => Import(json), "AccentButton", 140);
        go.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(go);
        return card;
    }

    /// <summary>The scene needs paks the library does not have: they can be added first, then it is imported with their models.</summary>
    void AskForPaks(string json, SceneImporter im)
    {
        string names = string.Join(", ", im.NeededPaks.Keys.Select(k => k + ".pak")); bool one = im.NeededPaks.Count == 1;
        var parent = GetParent();
        var d = new ConfirmationDialog { Title = one ? "A pak is missing" : "Paks are missing", DialogAutowrap = true, OkButtonText = one ? "Add the pak first..." : "Add the paks first...", CancelButtonText = "Import without", MinSize = new Vector2I(600, 0), Theme = UiTheme.Shared,
            DialogText = $"\"{im.Title}\" is built with models from {names}, and {(one ? "it is" : "they are")} not in your paks.\n\nWithout {(one ? "it" : "them")} these models are left out of the level." };
        d.Confirmed += () =>
        {
            d.QueueFree();
            var s = _app.Settings;
            var page = new PaksPanel(s.GameValid ? s.Game.WorkshopDir : null, im.NeededPaks.Select(k => (k.Key, k.Value)).ToList(), s.PakDirs().Append(Path.GetDirectoryName(json)).ToArray()) { CloseWhenComplete = true };
            page.Closed += () => Import(json, asked: true);
            parent.AddChild(page);
        };
        d.Canceled += () => { d.QueueFree(); Import(json, asked: true); };
        Hide();
        parent.AddChild(d); d.PopupCentered();
    }

    public void Import(string json) { _testOnly = null; if (IsMine(json)) Import(json, asked: false); else AskWhose(json); }
    void Import(string json, bool asked)
    {
        SceneImporter im;
        LevelProject p;
        try
        {
            im = new SceneImporter(json) { LandscapeFor = SceneImporter.LandscapeUnder(this) };
            im.Read();
            if (!asked && im.NeededPaks.Count > 0) { AskForPaks(json, im); return; }
            im.TestOnly = _testOnly == true;
            p = im.CreateProject(_app.Settings.EffectiveProjectsDir);
        }
        catch (Exception e)
        {
            Info(GetParent(), "Import failed", $"\"{Path.GetFileNameWithoutExtension(json)}\" could not be read: {e.Message}");
            return;
        }
        var parent = GetParent();
        Hide();
        QueueFree();
        var d = new AcceptDialog { Title = $"Imported: {p.Title}", DialogText = im.Report() + (im.TestOnly ? "\n\nOnly for testing: you can play it, but not export it to DrainSim's level editor." : Whose(json)), DialogAutowrap = true, OkButtonText = "Open the level", MinSize = new Vector2I(720, 0) };
        d.AddCancelButton("Back to the menu");
        d.Canceled += () => _app.ShowStart();   // the new level is in the list
        d.Confirmed += () => _app.OpenEditor(LevelProject.Load(p.Folder));
        parent.AddChild(d);
        d.PopupCentered();
    }
}
