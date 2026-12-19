using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Start menu > Import scene: the scenes in DrainSim's SaveScenes folder and in the Workshop items the user is
/// subscribed to (each with its picture). Picking one makes a new level from it (SceneImporter), shows what was read and
/// what was left out, and opens it.</summary>
public partial class ImportPanel : AcceptDialog
{
    readonly App _app;

    public ImportPanel(App app)
    {
        _app = app;
        Title = "Import a DrainSim scene";
        OkButtonText = "Close";
        MinSize = new Vector2I(880, 620);
        var box = VBox(10);
        AddChild(box);
        var lead = Lbl("Makes a new level from a scene: the base world, weather, start, truck, goals, boxes, the game's objects, dirt and standing water. Models from paks come along when the pak is in your library (Paks).", "Muted", wrap: true);
        lead.CustomMinimumSize = new Vector2(840, 0);
        box.AddChild(lead);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(840, 480), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        box.AddChild(scroll);
        var list = VBox(6);
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(list);
        var scenes = Scenes(app.Settings);
        if (scenes.Count == 0)
            list.AddChild(Lbl(app.Settings.GameValid ? "No scenes found in the level editor's folder or your Workshop items." : "Set the DrainSim folder in Settings first.", wrap: true));
        foreach (var (json, where) in scenes) list.AddChild(Row(json, where));
    }

    /// <summary>Scene files: the level editor's own saves first, then Workshop items (newest first in each).</summary>
    public static List<(string Json, string Where)> Scenes(AppSettings s)
    {
        var found = new List<(string, string)>();
        void From(string dir, string where, bool sub)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            var files = (sub ? Directory.GetDirectories(dir).SelectMany(d => Directory.GetFiles(d, "*.json")) : Directory.GetFiles(dir, "*.json"))
                .Where(f => File.Exists(Path.ChangeExtension(f, null) + "_voxel.sav") || File.Exists(Path.ChangeExtension(f, null) + "_Height.exr"))
                .OrderByDescending(File.GetLastWriteTimeUtc);
            foreach (var f in files) found.Add((f, where));
        }
        From(s.ScenesDir, "Level editor", sub: false);
        if (s.GameValid) From(s.Game.WorkshopDir, "Workshop", sub: true);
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
