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
        var buttons = HBox(10);
        buttons.AddChild(Btn("Add a folder…", AddFolder, null, 200));
        buttons.AddChild(Btn("Import a file…", PickFile, null, 200));
        var where = Lbl("Also searched: the level editor's folder and your Workshop items.", "Muted");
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
    }

    void Refill()
    {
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
        foreach (var (json, where) in scenes) _list.AddChild(Row(json, where));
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

    void Import(string json)
    {
        SceneImporter im;
        LevelProject p;
        try
        {
            im = new SceneImporter(json) { LandscapeFor = SceneImporter.LandscapeUnder(this) };
            im.Read();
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
        var d = new AcceptDialog { Title = $"Imported: {p.Title}", DialogText = im.Report(), DialogAutowrap = true, OkButtonText = "Open the level", MinSize = new Vector2I(720, 0) };
        d.AddCancelButton("Back to the menu");
        d.Confirmed += () => _app.OpenEditor(LevelProject.Load(p.Folder));
        parent.AddChild(d);
        d.PopupCentered();
    }
}
