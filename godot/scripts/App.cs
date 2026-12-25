using System;
using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Root of the application: applies the theme and settings and switches between the menu screens
/// (start, setup, level browser, create level) and the editor (docs/ui-spec.md, "Screens").
/// Command line (after "--"):
///   --screen start|setup|browser|create   open that screen
///   --open FOLDER          open a project folder in the editor
///   --create-level TITLE:N create a level with base world N in the projects folder and open it
///   --scenes DIR           level editor folder for this run (export target; not saved)
///   --projects DIR         use this projects folder for this run (not saved)
///   --ui-shot path.png     save the window, UI included, after it settled, and quit   [--size WxH]
///   Editor test options (open a temporary level): --level, --shot, --cam, --dirt, --sphere, --game,
///   --export-scene, --zscale (see EditorScreen).
/// </summary>
public partial class App : Node
{
	public AppSettings Settings { get; private set; }
	CanvasLayer _menuLayer;
	Control _screen;
	EditorScreen _editor;

	static readonly string[] EditorArgs = { "--level", "--shot", "--shot-list", "--cam", "--dirt", "--sphere", "--export-scene", "--zscale", "--weather", "--export-test-slot", "--test-slot", "--fps-probe" };

	/// <summary>On quit, let .NET finalise the editor's meshes and materials while the C# layer still runs: with many
	/// objects on the map, finalisers left for after its shutdown aborted the exit ("script_bindings" FATAL).</summary>
	static readonly List<System.Threading.Tasks.Task> _pictures = new();
	/// <summary>A picture of the window for a self-test: packed as PNG in the background (a tenth of a second each, a third of
	/// some tests' time); all are written before the program ends.</summary>
	public static void SavePicture(Viewport of, string path)
	{
		var img = of.GetTexture().GetImage();
		_pictures.Add(System.Threading.Tasks.Task.Run(() => img.SavePng(path)));
	}

	public override void _ExitTree()
	{
		System.Threading.Tasks.Task.WaitAll(_pictures.ToArray());
		Objects.AssetModels.Release();
		System.GC.Collect();
		System.GC.WaitForPendingFinalizers();
		System.GC.Collect();
	}

	/// <summary>The editor draws at most 60 frames a second (it drew ~180 with the focus, the GPU ran at full load), 20 in the
	/// background (another window has the focus); test runs (`--test-*`, often without focus) keep the full rate.</summary>
	static int BackgroundMaxFps => _limits?.BackgroundFps ?? 20;
	static AppSettings _limits;   // the settings, for the frame caps
	/// <summary>The frame cap with focus: the monitor's refresh rate (PO: 60 was too low on a fast screen; uncapped ran
	/// the GPU flat out), 60 if the screen does not say.</summary>
	public static int FocusMaxFps
	{
		get
		{
			if (_limits is { FpsLimit: not 0 }) return System.Math.Max(0, _limits.FpsLimit);   // (Godot: 0 = no limit)
			float hz = DisplayServer.ScreenGetRefreshRate(DisplayServer.WindowGetCurrentScreen());
			return hz > 30 ? Mathf.RoundToInt(hz) : 60;
		}
	}
	public override void _Notification(int what)
	{
		if (what == NotificationWMCloseRequest) RememberWindow();
		if (OS.GetCmdlineUserArgs().Any(a => a.StartsWith("--test"))) return;
		if (what == NotificationApplicationFocusOut) Engine.MaxFps = BackgroundMaxFps;
		else if (what == NotificationApplicationFocusIn) Engine.MaxFps = FocusMaxFps;
	}

	/// <summary>A self-test flag (`--test-build`, `--test-round1`, ...) that may run sped up. `--test-slot` is the test-slot
	/// export, not a test; walk, climb and fly measure time in frames (jump peak after 90 physics frames, a key held for
	/// N frames), so they keep the normal rate.</summary>
	public static bool IsSelfTest(string arg) => arg.StartsWith("--test-") && !arg.StartsWith("--test-slot")
		&& arg is not ("--test-walk" or "--test-climb" or "--test-fly");

	/// <summary>Self-tests mostly wait for physics frames (fixed at 60 a second): run physics TestTicks times a second
	/// and draw without vsync, so the same frame waits pass sooner (round 2: 9 s -> 4 s). Movement scales with the step,
	/// and the tests' timed waits (zoop hold, grab delay) use real time, so the checks still see the same behaviour.</summary>
	static void SpeedUpSelfTest()
	{
		Engine.PhysicsTicksPerSecond = TestTicks;
		Engine.MaxPhysicsStepsPerFrame = 32;
		DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
	}

	/// <summary>Self-tests are `async void`: an exception inside one is only logged and the window never quits (the runner
	/// then waited 180 s per test). After WatchdogSeconds the test fails and quits; every test takes under 10 s.</summary>
	void StartTestWatchdog()
	{
		GetTree().CreateTimer(WatchdogSeconds, processAlways: true, ignoreTimeScale: true).Timeout += () =>
		{
			GD.Print($"FAIL the test did not finish within {WatchdogSeconds} s (an exception or a hang: see the log above)");
			GetTree().Quit(1);
		};
	}
	const double WatchdogSeconds = 30;
	const int TestTicks = 600;

	public override void _Ready()
	{
		var args = OS.GetCmdlineUserArgs();
		GetTree().NodeAdded += Tooltips.Wrap;
		if (args.Contains("--clean-start")) AppSettings.MoveAside();   // a first start (the Godot toolbar's run modes, play.sh clean)
		Settings = _limits = AppSettings.Load();
		Keys.Use(Settings.KeyChanges);
		if (args.Any(IsSelfTest))
		{
			Settings.DefaultsForTests();
			SpeedUpSelfTest(); StartTestWatchdog();
			// a window behind the other tests' windows is not drawn on Wayland: what a control notes while it draws stayed old
			GetTree().ProcessFrame += () => { if (!DisplayServer.WindowCanDraw()) RenderingServer.ForceDraw(false); };
		}
		else if (!args.Any(a => a.StartsWith("--test"))) Engine.MaxFps = FocusMaxFps;   // from the start, not only after a focus change
		if (Paks.PakCli.Run(args, GetTree())) return;
		if (Arg(args, "--projects") is string pd) Settings.ProjectsDirRunOverride = pd;
		if (Arg(args, "--game") is string g) Settings.GameDir = g;
		if (Arg(args, "--scenes") is string sd) Settings.ScenesDirOverride = sd;
		if (Arg(args, "--size") is string size && Arg(args, "--shot") == null)
		{
			var wh = size.Split('x').Select(int.Parse).ToArray();
			DisplayServer.WindowSetSize(new Vector2I(wh[0], wh[1]));
		}

		if (Arg(args, "--shot") == null && Arg(args, "--size") == null && !Engine.IsEmbeddedInEditor() && !args.Any(a => a.StartsWith("--test")))
		{   // the Game tab places it; the window manager places a new window itself, so again once it is shown
			PlaceWindow();
			GetTree().CreateTimer(0.3).Timeout += PlaceWindow;
		}
		if (args.Contains("--list-screens"))
			for (int i = 0; i < DisplayServer.GetScreenCount(); i++)
				GD.Print($"screen {i}: {DisplayServer.ScreenGetSize(i)} at {DisplayServer.ScreenGetPosition(i)}{(i == DisplayServer.GetPrimaryScreen() ? " primary" : "")}");
		if (args.Contains("--list-screens")) GetTree().CreateTimer(2).Timeout += () => GD.Print($"window on screen {DisplayServer.WindowGetCurrentScreen()} at {DisplayServer.WindowGetPosition()} (2 s after start)");
		if (args.Contains("--mcp")) { AddChild(new Mcp.McpServer(this)); return; }   // no window: an AI builds levels (mcp.sh)
		if (args.Contains("--background"))
		{   // pictures for the MCP server: the window stays out of the way (minimized, it is not drawn by itself)
			GetTree().CreateTimer(55, processAlways: true, ignoreTimeScale: true).Timeout += () => GetTree().Quit(1);   // never left behind when the server is gone
			DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.NoFocus, true);
			DisplayServer.WindowSetMode(DisplayServer.WindowMode.Minimized);
			GetTree().ProcessFrame += () => { if (!DisplayServer.WindowCanDraw()) RenderingServer.ForceDraw(false); };
		}
		GetTree().Root.Theme = UiTheme.Shared;
		ApplyDisplaySettings();
		RenderingServer.SetDefaultClearColor(UiTheme.Background);
		_menuLayer = new CanvasLayer { Name = "Menus" };
		AddChild(_menuLayer);

		if (Arg(args, "--open") is string folder)
			OpenEditor(LevelProject.Load(folder), args);
		else if (args.Contains("--tutorial"))
			OpenTutorial();   // play.sh tutorial: straight into the tutorial, in a new level
		else if (Arg(args, "--create-level") is string spec)
		{
			int colon = spec.LastIndexOf(':');
			var created = LevelProject.Create(Settings.EffectiveProjectsDir, spec[..colon], "", int.Parse(spec[(colon + 1)..]));
			if (args.Contains("--superflat")) { created.Superflat = true; created.Save(Settings.BackupsToKeep); }
			OpenEditor(created, args);
		}
		else if (args.Any(a => EditorArgs.Contains(a)))
			OpenEditor(LevelProject.Temporary(2), args);
		else
			switch (Arg(args, "--screen"))
			{
				case "setup": ShowSetup(); break;
				case "setup-first": ShowSetup(firstRun: true); break;   // dev: the first-start page (nothing is saved unless Continue)
				case "browser": ShowBrowser(); break;
				case "create":
					ShowCreate();
					if (int.TryParse(Arg(args, "--preview-world"), out int pw)) ((CreateScreen)_screen).ShowWorld(BaseWorlds.Get(pw));
					break;
				case "start": ShowStart(); break;
				default:
					if (Settings.Complete || Settings.ProjectsDirRunOverride != null) ShowStart();
					else ShowSetup(firstRun: true);   // the interface size: picked from the screen there (C1)
					break;
			}

		if (args.Contains("--paks-page"))
		{   // dev: UI shots of the pak library page (--paks-dialog: with the licence question shown after a pak is picked)
			var pp = new PaksPanel(Settings.GameValid ? Settings.Game.WorkshopDir : null, null, Settings.PakDirs());
			_menuLayer.AddChild(pp);
			if (args.Contains("--paks-dialog")) pp.AddPakFile("/home/me/Downloads/FantasyVillage.pak");
		}
		if (Arg(args, "--ui-shot") is string shot) UiShotAndQuit(shot);
		if (Arg(args, "--play") is string script) AddChild(new ScriptPlayer { File = script });
	}

	/// <summary>Open on the chosen screen (default: the main screen), centred, maximized if it was.</summary>
	void PlaceWindow()
	{
		int target = Settings.Screen >= 0 && Settings.Screen < DisplayServer.GetScreenCount() ? Settings.Screen : DisplayServer.GetPrimaryScreen();
		if (target < 0) return;
		if (DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Windowed) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);   // a maximized window does not move
		DisplayServer.WindowSetCurrentScreen(target);
		var size = DisplayServer.WindowGetSize();
		var area = DisplayServer.ScreenGetUsableRect(target);
		DisplayServer.WindowSetPosition(area.Position + (area.Size - size) / 2);
		if (Settings.Maximized) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
		if (Settings.Fullscreen) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
	}

	/// <summary>F11 anywhere: fullscreen on / off (remembered for the next start). Run inside the Godot editor's Game tab
	/// the window cannot go fullscreen (Godot refuses it for embedded games), so F11 says how instead of doing nothing.</summary>
	public override void _Input(InputEvent e)
	{
		if (Keys.In(e, GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.F11 }) return;
		GetViewport().SetInputAsHandled();
		if (Engine.IsEmbeddedInEditor())
		{
			const string how = "Fullscreen is not possible while this runs inside Godot's Game tab. In the Game tab's menu turn off " +
							   "\"Embed Game on Next Play\" (or pick \"Make Game Workspace Floating\") and run again; then F11 works.";
			if (_editor != null) _editor.Notify(how); else Widgets.Info(this, "Fullscreen", how);
			return;
		}
		bool full = DisplayServer.WindowGetMode() is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen;
		DisplayServer.WindowSetMode(full ? (Settings.Maximized ? DisplayServer.WindowMode.Maximized : DisplayServer.WindowMode.Windowed) : DisplayServer.WindowMode.Fullscreen);
		Settings.Fullscreen = !full;
		if (Settings.ProjectsDirRunOverride == null) Settings.Save();
	}

	/// <summary>Remember the window's screen and state for the next start.</summary>
	public void RememberWindow()
	{
		if (Engine.IsEmbeddedInEditor()) return;   // the Game tab's window says nothing about the user's own window
		Settings.LastScreen = DisplayServer.WindowGetCurrentScreen();
		var mode = DisplayServer.WindowGetMode();
		if (mode != DisplayServer.WindowMode.Fullscreen) Settings.Maximized = mode == DisplayServer.WindowMode.Maximized;
		Settings.Fullscreen = mode == DisplayServer.WindowMode.Fullscreen;
		if (Settings.ProjectsDirRunOverride == null) Settings.Save();
	}

	public void QuitApp()
	{
		RememberWindow();
		GetTree().Quit();
	}


	/// <summary>C1: the interface size for the screen the window is on (`--screen-height H` pretends another screen).</summary>
	public float DetectedUiScale()
	{
		int scr = DisplayServer.WindowGetCurrentScreen();
		int h = int.TryParse(Arg(OS.GetCmdlineUserArgs(), "--screen-height"), out int fake) ? fake : DisplayServer.ScreenGetSize(scr).Y;
		return AppSettings.DetectUiScale(h, DisplayServer.ScreenGetScale(scr));
	}

	/// <summary>The biggest interface size at which every menu still fits the window.</summary>
	public float LargestScale() => GetTree()?.Root is Window root ? Math.Max(0.85f, Math.Min(root.Size.Y / 790f, root.Size.X / 1180f)) : 3;

	float _wantScale = 1; bool _scaleFollows;
	/// <summary>The interface size, but never so big that a menu does not fit the window (150 % in a small window put Settings,
	/// the way back, out of reach). Follows the window's size.</summary>
	public void ApplyScale(float want)
	{
		_wantScale = want;
		if (GetTree()?.Root is not Window root) return;
		if (!_scaleFollows) { _scaleFollows = true; root.SizeChanged += () => ApplyScale(_wantScale); }
		float f = Math.Clamp(Math.Min(want, LargestScale()), 0.5f, 3f);
		if (!Mathf.IsEqualApprox(root.ContentScaleFactor, f)) root.ContentScaleFactor = f;
	}

	public void ApplyDisplaySettings()
	{
		ApplyScale(Settings.UiScale);
		var root = GetTree().Root;
		root.Msaa3D = (Viewport.Msaa)Settings.Msaa; root.Scaling3DScale = Settings.RenderScale;
		var args = OS.GetCmdlineUserArgs();
		if (!args.Any(a => a.StartsWith("--test")))
		{
			DisplayServer.WindowSetVsyncMode(Settings.VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
			Engine.MaxFps = FocusMaxFps;
		}
		DisplayServer.WindowSetTitle("DrainSim Map Editor");
	}

	// ---------------------------------------------------------------- screens
	void SetScreen(Control screen)
	{
		_screen?.QueueFree();
		_screen = screen;
		if (screen == null) return;
		screen.Theme = UiTheme.Shared;
		_menuLayer.AddChild(screen);
	}

	public void ShowStart() => SetScreen(new StartScreen(this));
	public void ShowSetup(bool firstRun = false) => SetScreen(new SetupScreen(this, firstRun));
	public void ShowBrowser() => SetScreen(new BrowserScreen(this));
	public void ShowCreate() => SetScreen(new CreateScreen(this));

	public void OpenEditor(LevelProject project, string[] args = null)
	{
		SetScreen(null);
		_editor = new EditorScreen(this, project, args ?? Array.Empty<string>()) { Name = "Editor" };
		AddChild(_editor);
		DisplayServer.WindowSetTitle($"DrainSim Map Editor - {project.Title}");
	}

	/// <summary>The open level again from another of its files (Earlier versions).</summary>
	public void ReopenEditor(LevelProject project, LevelProject.Version version)
	{
		Callable.From(() =>
		{
			if (_editor is { } old) { RemoveChild(old); old.QueueFree(); _editor = null; }   // out of the tree at once: it lets go of the level before the new one marks it open
			OpenEditor(project);
			_editor.ShowsVersion(version);
		}).CallDeferred();
	}

	/// <summary>Once, right after the first settings: the tutorial?</summary>
	public void AskTutorial()
	{
		Settings.TourSeen = true;
		if (Settings.ProjectsDirRunOverride == null) Settings.Save();
		var d = new ConfirmationDialog
		{
			Title = "New to the editor?", OkButtonText = "Start the tutorial", CancelButtonText = "Not now", DialogAutowrap = true, MinSize = new Vector2I(600, 0), Theme = UiTheme.Shared,
			DialogText = "The tutorial builds a small level with you, step by step. The first steps take about 10 minutes, and you can stop at any time.\n\nLater you find it on the start page and under Esc › Tutorial.",
		};
		d.GetLabel().AddThemeConstantOverride("line_spacing", 8); d.GetLabel().CustomMinimumSize = new Vector2(540, 0);
		d.Confirmed += () => { d.QueueFree(); OpenTutorial(); };
		d.Canceled += () => d.QueueFree();
		_screen.AddChild(d); d.PopupCentered();
	}

	/// <summary>The tutorial (B4): a new flat level "My first level", the tutorial running in it.</summary>
	public void OpenTutorial() => OpenTutorial(0);
	public void OpenTutorial(int step)
	{
		Settings.TourSeen = true;
		if (Settings.ProjectsDirRunOverride == null) Settings.Save();
		var p = LevelProject.Create(Settings.EffectiveProjectsDir, "My first level", "Made in the tutorial", 1);   // Flat grass: on the hills four walls of one basin had tops 27 cm apart
		p.Superflat = true;
		p.Save(Settings.BackupsToKeep);
		OpenEditor(p, new[] { "--onboarding-start", "--onboarding-step", step.ToString() });
	}

	public void CloseEditor()
	{
		_editor?.QueueFree();
		_editor = null;
		Input.MouseMode = Input.MouseModeEnum.Visible;
		DisplayServer.WindowSetTitle("DrainSim Map Editor");
		ShowStart();
	}

	public string Version => ProjectSettings.GetSetting("application/config/version", "0.1.0").AsString();

	// ---------------------------------------------------------------- command line
	async void UiShotAndQuit(string path)
	{
		for (int i = 0; i < 40; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (double.TryParse(Arg(OS.GetCmdlineUserArgs(), "--ui-shot-wait"), System.Globalization.CultureInfo.InvariantCulture, out double wait))
			await ToSignal(GetTree().CreateTimer(wait), SceneTreeTimer.SignalName.Timeout);   // dev: after a delayed step (setup detection)
		GetViewport().GetTexture().GetImage().SavePng(path);
		GD.Print($"saved {path}");
		GetTree().Quit();
	}

	public static string Arg(string[] args, string name)
	{
		int i = Array.IndexOf(args, name);
		return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
	}
}
