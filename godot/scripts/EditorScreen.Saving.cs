using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Saving, earlier versions, the questions on the way in and out, and the level's pictures.</summary>
public partial class EditorScreen
{
    /// <summary>The level could not be saved on the way out: stay, or leave without the changes. One dialog, however often the
    /// window's close button is clicked.</summary>
    void SaveFailed(string why, Action leave)
    {
        if (_closeAsking) return;
        _closeAsking = true;
        var d = new ConfirmationDialog { Title = "Saving failed", DialogText = $"The level could not be saved:\n{why}\n\nLeave anyway and lose the changes since the last save?",
                                         OkButtonText = "Leave without saving", CancelButtonText = "Stay here", DialogAutowrap = true, MinSize = new Vector2I(520, 0), Theme = UiTheme.Shared };
        d.Confirmed += () => { d.QueueFree(); leave(); };
        d.Canceled += () => { _closeAsking = false; d.QueueFree(); };
        _ui.AddChild(d);
        d.PopupCentered();
    }

    // ---------------------------------------------------------------- earlier versions
    VersionsPanel _versions; bool _versionLoaded; static string _paksAskedFor;
    void OpenVersions() => _ui.AddChild(_versions = new VersionsPanel(_project.Folder, _project.Title, LoadVersion));
    /// <summary>A page of its own lies over the level (paks, earlier versions): keys and clicks belong to it.</summary>
    bool PageOpen => IsInstanceValid(_paksPanel) || IsInstanceValid(_versions);

    /// <summary>Go on from an autosave or an earlier save. What is not saved yet is autosaved first, so it can be loaded back.</summary>
    void LoadVersion(LevelProject.Version v)
    {
        try
        {
            var version = LevelProject.Load(_project.Folder, v.Current ? null : v.Path);   // read first: the autosave below pushes the oldest one out
            if (_dirty) { CopyToProject(); _project.Autosave(Settings.BackupsToKeep); }
            _app.ReopenEditor(version, v);
        }
        catch (Exception e) { Info(_ui, "Load a version", $"It could not be loaded:\n{e.Message}"); }
    }

    /// <summary>Set by the app after LoadVersion: this is not the saved level.</summary>
    public void ShowsVersion(LevelProject.Version v)
    {
        _versionLoaded = true;
        if (v.Current) { ShowStatus("Loaded the level as you last saved it."); return; }
        _dirty = true; UpdateSavedLabel();
        ShowStatus($"Loaded the {(v.Auto ? "autosave" : "save")} from {LevelProject.Ago(v.When)}. Save keeps it as your level; Esc > Earlier versions has the others.");
    }

    /// <summary>What the player should know when a level opens: it is open in another window, the editor did not close properly
    /// and there is a newer autosave, or paks are missing. One after the other. `quiet`: command-line runs only mark it open.</summary>
    async void OpeningNotices(bool quiet)
    {
        if (_args.Contains("--background")) return;   // only takes pictures
        var (elsewhere, crashed) = _project.MarkOpen();
        if (quiet) return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_versionLoaded) _paksAskedFor = null;
        if (elsewhere && !_versionLoaded)
            await Ask("Open twice", $"\"{_project.Title}\" is already open in another editor window.\n\nIf you save in both, the last one wins. The other one's level stays under Esc > Earlier versions.", "OK", null);
        if (crashed && !_versionLoaded && _project.NewerAutosave() is { } auto
            && await Ask("Newer autosave", $"The editor did not close properly last time. There is an autosave from {LevelProject.Ago(auto.When)} that is newer than your saved level.\n\nLoad the autosave?", "Load the autosave", "Open the saved level"))
        { LoadVersion(auto); return; }
        if (!IsInsideTree()) return;
        var lost = MissingPaks();
        if (lost.Count == 0 || _paksAskedFor == _project.Folder) return;
        _paksAskedFor = _project.Folder;   // once per opening, not again for each earlier version looked at
        if (await Ask("Models are missing", "This level uses models from paks the editor does not have:\n\n" + string.Join("\n", lost.Select(l => $"•  {l.Plugin}   ({l.Count} {(l.Count == 1 ? "model" : "models")})"))
                         + "\n\nThey show as boxes and are left out when you export. Do you have the .pak file?", "Find the pak...", "Open without them"))
            OpenPaks();
    }

    static bool NoPak(Objects.PlacedObject o) => Paks.PakLibrary.IsPakId(o.PrefabId) && Paks.PakLibrary.Usable(o.PrefabId) == null;

    /// <summary>The paks this level's models come from that are not in the library (or whose file is gone), with how many models.</summary>
    List<(string Plugin, int Count)> MissingPaks() =>
        _objects.Objects.Where(NoPak)
            .GroupBy(o => Paks.PakLibrary.PluginOf(o.PrefabId)).Select(g => (g.Key, g.Count())).ToList();

    Task<bool> Ask(string title, string text, string ok, string cancel)
    {
        var done = new TaskCompletionSource<bool>(); bool yes = false;
        AcceptDialog d = cancel == null ? new AcceptDialog() : new ConfirmationDialog { CancelButtonText = cancel };
        d.Title = title; d.DialogText = text; d.OkButtonText = ok; d.DialogAutowrap = true; d.MinSize = new Vector2I(600, 0); d.Theme = UiTheme.Shared;
        d.TreeExited += () => done.TrySetResult(yes);   // the next question only once this one is gone
        d.Confirmed += () => { yes = true; d.QueueFree(); };
        d.Canceled += d.QueueFree;
        _ui.AddChild(d);
        d.PopupCentered();
        return done.Task;
    }

    // ---------------------------------------------------------------- saving
    void CopyToProject()
    {
        _project.Areas.Clear(); _project.Areas.AddRange(_dirt.Areas.Where(a => !IsExample(a)));
        _project.Objects.Clear(); _project.Objects.AddRange(_objects.Objects.Where(o => !o.Example).Select(o => o.Clone()));
        _project.Water.Clear(); _project.Water.AddRange(_water.Bodies.Where(b => !IsExample(b)));
        _project.Spheres.Clear(); _project.Spheres.AddRange(_dirt.Spheres);
        var p = _camera.Position;
        _project.Camera = new[] { p.X, p.Y, p.Z, _camera.Yaw, _camera.Pitch };
    }

    /// <summary>Save level.json (previous version to backups/) and a fresh thumbnail from the current view.</summary>
    async Task<bool> SaveProject(bool autosave = false, bool keepStatus = false)
    {
        if (_project.IsTemporary) return true;
        if (_busy) { _saveError = "the editor is still busy with the last save or export"; return false; }
        if (autosave)
        {
            try { CopyToProject(); if (_project.Autosave(Settings.BackupsToKeep)) _lastAutosave = DateTime.Now; }
            catch (Exception err) { ShowStatus("Autosave failed: " + err.Message); GD.PrintErr(err.ToString()); }
            UpdateSavedLabel();
            return true;
        }
        _busy = true; bool ok = false;
        try
        {
            CopyToProject();
            _project.Save(Settings.BackupsToKeep);
            _dirty = false; ok = true;
            _lastSave = DateTime.Now; _lastAutosave = null;
            var thumb = await Capture(new Vector2I(640, 360));
            thumb.SaveJpg(_project.ThumbnailPath, 0.85f);
            if (_project.ReplacedOther) ShowStatus("Another window had saved this level meanwhile. Its version is under Esc > Earlier versions.");
            else if (!keepStatus) ShowStatus("");
        }
        catch (Exception err)
        {
            _saveError = err.Message;
            Fail("Saving failed: " + err.Message, false);
            GD.PrintErr(err.ToString());
        }
        finally { _busy = false; UpdateSavedLabel(); }
        return ok;
    }
    string _saveError = "";
    DateTime? _lastAutosave;

    /// <summary>
    /// The game's minimap picture: straight down, 1024 x 1024 px over 30000 uu around the map centre, +X to the left and +Y
    /// up (measured on the original Barns minimap: water blockers, trees and parked cars land within a few pixels of
    /// 511.5 - world / 29.3). Editor-only helpers are left out.
    /// </summary>
    async Task<Image> CaptureMinimap()
    {
        const int px = 1024;
        var vp = new SubViewport { Size = new Vector2I(px, px), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa2X };
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 300, Near = 1, Far = 3000, KeepAspect = Camera3D.KeepAspectEnum.Height,
                                 CullMask = 0xFFFFF & ~DirtAreas.EditorOnlyLayer,
                                 // its own clear view: the level's fog (rain, snow) washed the picture out from up there
                                 Environment = new Godot.Environment
                                 {
                                     BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.05f, 0.05f, 0.05f),
                                     AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.75f, 0.75f), AmbientLightEnergy = 0.6f,
                                     FogEnabled = false, VolumetricFogEnabled = false, TonemapMode = Godot.Environment.ToneMapper.Filmic,
                                 } };
        bool fallWas = _fall?.Visible ?? false;
        if (_fall != null) _fall.Visible = false;   // no rain streaks in the picture
        vp.AddChild(cam);
        AddChild(vp);
        // screen right = Godot -X (Unreal -X), screen up = Godot +Z (Unreal +Y), looking down
        cam.GlobalTransform = new Transform3D(new Basis(new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 1, 0)), new Vector3(0, 60, 0));
        cam.Current = true;
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        if (_fall != null) _fall.Visible = fallWas;
        img.Convert(Image.Format.Rgb8);
        return img;
    }

    /// <summary>Render the current camera view without the HUD (a second camera in a SubViewport of the same world).</summary>
    async Task<Image> Capture(Vector2I size)
    {
        var vp = new SubViewport { Size = size, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa2X };
        var cam = new Camera3D { KeepAspect = _camera.KeepAspect, Fov = _camera.Fov, Near = _camera.Near, Far = _camera.Far,
                                 CullMask = 0xFFFFF & ~DirtAreas.EditorOnlyLayer };   // no map border or drag preview in pictures
        vp.AddChild(cam);
        AddChild(vp);
        cam.GlobalTransform = _camera.GlobalTransform;
        cam.Current = true;
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = vp.GetTexture().GetImage();
        vp.QueueFree();
        return img;
    }
}
