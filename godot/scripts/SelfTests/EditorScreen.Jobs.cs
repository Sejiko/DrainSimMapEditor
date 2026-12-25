using System;
using System.Globalization;
using System.Linq;

namespace DrainSimMapEditor;

/// <summary>The command-line jobs: flag, whether it takes a value (`--flag value`), and what it starts. Each job runs
/// on the opened level and quits when done (tests print PASS / FAIL lines; run_tests.sh starts them).</summary>
public partial class EditorScreen
{
    void StartJobs(string[] args, (string Flag, bool TakesValue, Action<string> Run)[] jobs)
    {
        foreach (var (flag, takesValue, run) in jobs)
        {
            if (takesValue) { if (App.Arg(args, flag) is string v) run(v); }
            else if (args.Contains(flag)) run(null);
        }
    }

    /// <summary>Levels and pictures built for the docs and for checks in the game.</summary>
    (string Flag, bool TakesValue, Action<string> Run)[] BuildJobs => new (string, bool, Action<string>)[]
    {
        ("--render-icons", true, v => RenderIconsAndQuit(v)),
        ("--build-showcase", false, v => BuildShowcaseAndQuit()),
        ("--build-blocker-test", false, v => BuildBlockerTestAndQuit()),
        ("--build-dam-breach", false, v => BuildDamBreachAndQuit()),
        ("--build-water-under", false, v => BuildWaterUnderAndQuit()),
        ("--build-drain-test", false, v => BuildDrainTestAndQuit()),
        ("--add-drain-row", false, v => AddDrainRowAndQuit()),
        ("--build-water-45", false, v => BuildWater45AndQuit()),
        ("--build-gallery", false, v => BuildGalleryAndQuit()),
        ("--build-material-test", false, v => BuildMaterialTestAndQuit()),
        ("--build-model-reference", false, v => BuildModelReferenceAndQuit()),
        ("--build-open-models", false, v => BuildOpenModelsAndQuit()),
        ("--build-asset-gallery", false, v => BuildAssetGalleryAndQuit()),
        ("--build-barn-outlines", false, v => BuildBarnOutlinesAndQuit()),
        ("--build-model-outlines", false, v => BuildModelOutlinesAndQuit()),
        ("--fps-probe", true, v => FpsProbeAndQuit(double.Parse(v, CultureInfo.InvariantCulture))),
        ("--build-floor-probe", false, v => BuildFloorProbeAndQuit()),
        ("--build-practice", false, v => BuildPracticeAndQuit()),
        ("--build-mini-site", false, v => BuildMiniSiteAndQuit()),
    };

    /// <summary>Self-tests and probes.</summary>
    (string Flag, bool TakesValue, Action<string> Run)[] TestJobs => new (string, bool, Action<string>)[]
    {
        ("--take-photo", false, v => TakePhotoAndQuit()),
        ("--test-fly", false, v => TestFlyAndQuit()),
        ("--test-controls", false, v => TestControlsAndQuit()),
        ("--test-rename", false, v => TestRenameAndQuit()),
        ("--test-paks", false, v => TestPaksAndQuit()),
        ("--test-water-sweep", false, v => TestWaterSweepAndQuit()),
        ("--test-dirt-delete", false, v => TestDirtDeleteAndQuit()),
        ("--test-brush", false, v => TestBrushAndQuit()),
        ("--test-gizmo", false, v => TestGizmoAndQuit()),
        ("--test-aim", false, v => TestAimAndQuit()),
        ("--test-terrain", false, v => TestTerrainEditAndQuit()),
        ("--test-pipe", true, v => TestPipeAndQuit(v)),
        ("--test-dirt-drag", false, v => TestDirtDragAndQuit()),
        ("--test-stack", false, v => TestStackAndQuit()),
        ("--test-round1", true, v => TestRound1AndQuit(v)),
        ("--test-round2", true, v => TestRound2AndQuit(v)),
        ("--test-build", true, v => TestBuildAndQuit(v)),
        ("--test-block-snap", false, v => TestBlockSnapAndQuit()),
        ("--test-snap-feel", false, v => TestSnapFeelAndQuit()),
        ("--test-water-lag", false, v => TestWaterLagAndQuit()),
        ("--test-gizmo-lag", false, v => TestGizmoLagAndQuit()),
        ("--test-drag-lag", false, v => TestDragLagAndQuit()),
        ("--test-pool-lag", false, v => TestPoolLagAndQuit()),
        ("--test-pak-lag", false, v => TestPakLagAndQuit()),
        ("--test-round3", true, v => TestRound3AndQuit(v)),
        ("--test-round4", true, v => TestRound4AndQuit(v)),
        ("--test-round5", true, v => TestRound5AndQuit(v)),
        ("--test-round6", true, v => TestRound6AndQuit(v)),
        ("--test-round7", true, v => TestRound7AndQuit(v)),
        ("--test-round8", true, v => TestRound8AndQuit(v)),
        ("--test-round9", true, v => TestRound9AndQuit(v)),
        ("--test-round10", true, v => TestRound10AndQuit(v)),
        ("--test-round11", true, v => TestRound11AndQuit(v)),
        ("--test-round12", true, v => TestRound12AndQuit(v)),
        ("--test-round13", true, v => TestRound13AndQuit(v)),
        ("--test-crumble", true, v => TestCrumbleAndQuit(v)),
        ("--test-fit", true, v => TestFitAndQuit(v)),
        ("--test-mcp", true, v => TestMcpAndQuit(v)),
        ("--test-settings", true, v => TestSettingsAndQuit(v)),
        ("--test-delete", false, v => TestDeleteAndQuit()),
        ("--test-wheel", false, v => TestWheelAndQuit()),
        ("--test-walk", false, v => TestWalkAndQuit()),
        ("--test-climb", false, v => TestClimbAndQuit()),
        ("--probe-dirt", false, v => ProbeDirtAndQuit()),
        ("--test-import", false, v => TestImportAndQuit()),
        ("--import-scene", true, v => ImportSceneAndQuit(v)),
    };
}
