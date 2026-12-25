using System;
using System.Globalization;
using System.Linq;
using Godot;

namespace DrainSimMapEditor;

public partial class EditorScreen
{
    /// <summary>Command-line flags that open something at the start, for pictures and tests, and the jobs that quit when done.</summary>
    void FollowStartFlags(string[] args)
    {
        SceneExporter.BoxCorners = args.Contains("--box-corners");   // corner posts on each game object's box in the export
        if (App.Arg(args, "--shot") is string shot) TakeShotAndQuit(shot, App.Arg(args, "--size"));
        if (App.Arg(args, "--shot-list") is string shotList) TakeShotListAndQuit(shotList, App.Arg(args, "--size"));
        else if (args.Contains("--export-test-slot")) ExportTestSlot(quit: true);
        else if (App.Arg(args, "--fill-water") is string fw) FillWaterThenExport(fw, App.Arg(args, "--export-scene"));
        else if (App.Arg(args, "--export-scene") is string sceneName) ExportScene(sceneName, quit: true);
        if (args.Contains("--esc")) ToggleEscMenu(true);
        if (args.Contains("--prefab-menu")) OpenMenu();
        if (args.Contains("--map-settings")) OpenMapSettings();
        if (int.TryParse(App.Arg(args, "--weather"), out int wp)) SetWeather(wp);
        StartJobs(args, BuildJobs);   // command-line jobs: levels and pictures (SelfTests/EditorScreen.Jobs.cs)
        if (args.Contains("--finish")) { OpenFinish(); ShowFinishForm(); }
        if (App.Arg(args, "--tutorial-page") is string tp) { OpenFinish(); ShowTutorialPage(int.Parse(tp)); }
        // the tutorial: --onboarding-start (opened from the first-start question or Esc › Tutorial), --onboarding[-step N] (tests, pictures)
        if (args.Contains("--onboarding-start") && _project.Camera == null)   // close to the building place (it began 53 m up)
            _camera.Set(WorldCoords.FromUnreal(0, -1400, (float)GroundAt(0, -1400) + 500), WorldCoords.YawFromUnreal(90), Mathf.DegToRad(-14));
        if (args.Contains("--onboarding-start") || args.Contains("--onboarding") || App.Arg(args, "--onboarding-step") != null)
            Callable.From(() => StartOnboarding(int.TryParse(App.Arg(args, "--onboarding-step"), out int os) ? os : 0)).CallDeferred();
        if (args.Contains("--dirt-tool")) SetTool(Tool.Dirt);
        if (args.Contains("--paint-tool")) SetTool(Tool.Paint);
        if (args.Contains("--test-slot-check")) ExportTestSlot(quit: false);   // the needs check (a level without missing needs exports!)
        if (args.Contains("--photo")) StartPhoto();
        StartJobs(args, TestJobs);   // command-line jobs: self-tests and probes
        if (args.Contains("--wheel")) { _wheel.Open(); if (App.Arg(args, "--wheel-at") is string wa) { var xy = wa.Split(','); _wheel.Feed(new Vector2(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture))); } else _wheel.Feed(new Vector2(60, -60)); }
        if (args.Contains("--box-markers")) ToggleBoxMarkers();
        if (App.Arg(args, "--tool") is string tn && System.Enum.TryParse<Tool>(tn, true, out var tl)) SetTool(tl);   // pictures with a tool held
        if (args.Contains("--tab")) { OpenMenu(); if (App.Arg(args, "--tab-group") is string tg) _menu.ShowGroup(tg); }
        if (int.TryParse(App.Arg(args, "--select"), out int selIndex) && selIndex < _objects.Objects.Count)
        { _objects.SetSelection(new[] { _objects.Objects[selIndex] }); SetTool(args.Contains("--scale-tool") ? Tool.Scale : args.Contains("--move-tool") ? Tool.Move : Tool.Rotate); }
        if (args.Contains("--select-terrain")) SelectTerrainForShot(args.Contains("--scale-tool") ? Tool.Scale : args.Contains("--rotate-tool") ? Tool.Rotate : Tool.Move);   // pictures of a selected pool / dirt
        if (args.Contains("--object-settings")) Callable.From(OpenObjectSettings).CallDeferred();   // screenshots of the E dialog (with --select)
        if (!_project.IsTemporary) OpeningNotices(quiet: args.Length > 0);
        if (App.Arg(args, "--hold") is string holdId && Objects.Prefabs.Get(holdId) is Objects.Prefab hp) Hold(hp);
    }
}
