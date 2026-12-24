using System.Linq;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Settings from the setup page, stored in user://settings.json. Folders: the DrainSim install (everything else is
/// derived from it), an optional override for the level editor folder, and the folder holding the editor's projects.
/// </summary>
public class AppSettings
{
    const string Path_ = "user://settings.json";
    public static readonly int[] AutosaveChoices = { 0, 1, 2, 5, 10 };

    public string GameDir = "";
    /// <summary>Level editor folder (SaveScenes); empty = derived from the DrainSim folder.</summary>
    public string ScenesDirOverride = "";
    public string ProjectsDir = "";
    /// <summary>Minutes between autosaves; 0 = off.</summary>
    public int AutosaveMinutes = 2;
    public int BackupsToKeep = 5;
    /// <summary>The first-start tour was shown (or skipped).</summary>
    public bool TourSeen;
    /// <summary>The tutorial step reached last (0-based); its list opens there.</summary>
    public int TourStep;
    public float MouseSensitivity = 1f;   // 1 = default speed
    public bool InvertY;
    /// <summary>Fly where you look (W also climbs and sinks). Off (default): level flying, height only with Space / Shift.</summary>
    public bool FlyAlongView;
    /// <summary>Fly speed (m/s) at the start of a move and the most it ramps up to.</summary>
    public float FlySpeedMin = 5f, FlySpeedMax = 40f;
    /// <summary>How far an aimed surface counts as the dirt sweep's corner (m); beyond it the corner is 5 m ahead in the air.</summary>
    public float DirtReachM = 40f;
    public float Fov = 90f;               // like the game's setting: horizontal on a 16:9 screen
    /// <summary>Screen to open the window on (-1 = the main screen).</summary>
    public int Screen = -1;
    public int LastScreen = -1;
    public bool Maximized;
    /// <summary>F11: fullscreen (remembered).</summary>
    public bool Fullscreen;
    public float UiScale = 1f;
    /// <summary>Which default hotbar the saved one was made from (3: round 2's clean-up, B5).</summary>
    public int HotbarVersion = 3;
    /// <summary>Settings > Experimental: the view turns with a Move drag so the crosshair stays on the grabbed handle.</summary>
    public bool CameraFollowsGizmo;
    /// <summary>The key list of the current tool (PO round 2): in a corner (bottom left by default; top left sits under
    /// the info panel, top right under the key / tutorial column), beside the crosshair, or off.</summary>
    public int KeyHints;
    public const int KeyHintsBottomLeft = 0, KeyHintsBottomRight = 1, KeyHintsTopLeft = 2, KeyHintsTopRight = 3, KeyHintsBeside = 4, KeyHintsOff = 5;
    public static readonly string[] KeyHintNames = { "Bottom left", "Bottom right", "Top left", "Top right", "Beside the crosshair", "Off" };
    /// <summary>False until the interface size was saved once (first start: picked from the screen, see DetectUiScale).</summary>
    public bool UiScaleSaved;
    /// <summary>The interface sizes offered (Setup page), up to 300 % for 4K and big TVs.</summary>
    public static readonly float[] UiScales = { 0.75f, 0.9f, 1f, 1.15f, 1.25f, 1.33f, 1.5f, 1.75f, 2f, 2.5f, 3f };

    /// <summary>C1: the interface size for a screen: from its height (1080 -> 100 %, 1440 -> 133 %, 2160 -> 200 %) or
    /// the desktop's own scale, whichever is larger, rounded to the nearest size offered.</summary>
    public static float DetectUiScale(int screenHeight, float desktopScale)
    {
        float want = System.Math.Max(screenHeight / 1080f, desktopScale > 0 ? desktopScale : 1f);
        want = System.Math.Clamp(want, 1f, 3f);
        return UiScales.OrderBy(f => System.Math.Abs(f - want)).First();
    }
    public bool ShowExportTutorial = true;
    /// <summary>Show the "Play in DrainSim" steps before putting the level into the test slot.</summary>
    public bool ShowTestTutorial = true;
    /// <summary>How the level list is sorted (BrowserScreen.Sorts).</summary>
    public int LevelSort;
    /// <summary>The note about other people's work was shown (first opening of Import scene).</summary>
    public bool ImportNoticeSeen;
    /// <summary>Workshop id of the test slot (GamePaths.TestSlotItem unless set in settings.json as "test_slot").</summary>
    public string TestSlot = GamePaths.TestSlotItem;
    /// <summary>Prefab ids on the hotbar (keys 1-9).</summary>
    public string[] Hotbar = System.Array.Empty<string>(), HotbarMats = System.Array.Empty<string>();
    /// <summary>The prefab menu's Advanced switch: show the extra groups.</summary>
    public bool AdvancedPrefabs;
    /// <summary>Extra folders the Import scene list searches (added with "Add a folder"), besides SaveScenes and the Workshop.</summary>
    public string[] ImportDirs = System.Array.Empty<string>();

    /// <summary>The keys that differ from the default ones (Keys.Parse).</summary>
    public string KeyChanges = "";

    // ---- the settings page's further choices (2026-12-24). Every default is what the editor did before there was a choice.
    /// <summary>How far undo goes back.</summary>
    public int UndoSteps = 200;
    /// <summary>Seconds a held key needs to reach the top fly speed.</summary>
    public float FlyRampSeconds = 3.5f;
    /// <summary>Degrees of one wheel step while snapping is on.</summary>
    public float TurnStep = 15f;
    public static readonly float[] TurnSteps = { 5, 10, 15, 22.5f, 30, 45, 90 };
    /// <summary>How a level opens: snapping (G), the grid dots in every tool (F3), the expert view (F2).</summary>
    public bool SnapAtStart = true, DotsAtStart, ExpertAtStart;
    /// <summary>Seconds the button is held until a row starts, and until Move picks a piece up.</summary>
    public float RowHoldSeconds = 0.3f, CarryHoldSeconds = 0.6f;
    /// <summary>After placing one piece the Select tool comes back (off: the piece stays in hand).</summary>
    public bool SelectAfterPlacing;
    /// <summary>Seconds until a message under the level's name goes away; 0 = it stays until the next one.</summary>
    public int MessageSeconds;
    public static readonly int[] MessageChoices = { 0, 5, 10, 20, 30 };
    public int CrosshairColor;
    public static readonly (string Name, Color Color)[] CrosshairColors = { ("White", Colors.White), ("Yellow", new("#FFE14D")), ("Green", new("#5CFF7A")), ("Cyan", new("#4DE8FF")), ("Orange", new("#FF9A3D")), ("Pink", new("#FF6BD6")) };
    public float CrosshairScale = 1f;
    /// <summary>The beams over start, truck and goal; the frame rate at the top; falling rain, snow and dust; haze.</summary>
    public bool ShowBeams = true, ShowFps, ShowWeatherFall = true, ShowFog = true;
    /// <summary>Frames a second: 0 = as many as the screen shows, -1 = no limit.</summary>
    public int FpsLimit;
    public static readonly int[] FpsChoices = { 0, 30, 60, 90, 120, 144, 240, -1 };
    public int BackgroundFps = 20;
    public static readonly int[] BackgroundFpsChoices = { 5, 10, 20, 30, 60 };
    public bool VSync = true;
    /// <summary>Edge smoothing: 0 off, 1 = 2x, 2 = 4x, 3 = 8x (Viewport.Msaa).</summary>
    public int Msaa = 2;
    /// <summary>0 off, 1 near the camera only, 2 the whole build area.</summary>
    public int Shadows = 2;
    /// <summary>The 3D view's resolution, 0.5 to 1.5 of the window's.</summary>
    public float RenderScale = 1f;

    static readonly System.Reflection.FieldInfo[] Fields = typeof(AppSettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);

    public bool SameAs(AppSettings o) => Fields.All(f => Equals(f.GetValue(this), f.GetValue(o)));
    /// <summary>Takes over what differs between `before` and `after`: what a settings page changed, nothing else (the window's
    /// state or the hotbar may have changed meanwhile).</summary>
    public void TakeChanges(AppSettings before, AppSettings after)
    {
        foreach (var f in Fields) if (!Equals(f.GetValue(before), f.GetValue(after))) f.SetValue(this, f.GetValue(after));
        Keys.Use(KeyChanges);
    }

    /// <summary>The self-tests check the editor as it comes, whatever the player chose here.</summary>
    public void DefaultsForTests()
    {
        var d = new AppSettings();
        KeyChanges = ""; Keys.Use("");
        UndoSteps = d.UndoSteps; FlyRampSeconds = d.FlyRampSeconds; ResetBuilding(d); ResetScreen(d); ResetGraphics(d);
    }
    public void ResetFlying(AppSettings d)
    {
        MouseSensitivity = d.MouseSensitivity; InvertY = d.InvertY; FlyAlongView = d.FlyAlongView; FlySpeedMin = d.FlySpeedMin; FlySpeedMax = d.FlySpeedMax;
        FlyRampSeconds = d.FlyRampSeconds; Fov = Game.GameFov() ?? d.Fov;
    }
    public void ResetBuilding(AppSettings d)
    {
        TurnStep = d.TurnStep; SnapAtStart = d.SnapAtStart; DotsAtStart = d.DotsAtStart; RowHoldSeconds = d.RowHoldSeconds; CarryHoldSeconds = d.CarryHoldSeconds;
        SelectAfterPlacing = d.SelectAfterPlacing; DirtReachM = d.DirtReachM; CameraFollowsGizmo = d.CameraFollowsGizmo; AdvancedPrefabs = d.AdvancedPrefabs;
    }
    /// <summary>(Not the interface size and the screen: they fit this computer.)</summary>
    public void ResetScreen(AppSettings d)
    {
        KeyHints = d.KeyHints; MessageSeconds = d.MessageSeconds; CrosshairColor = d.CrosshairColor; CrosshairScale = d.CrosshairScale;
        ShowBeams = d.ShowBeams; ShowFps = d.ShowFps; ExpertAtStart = d.ExpertAtStart;
    }
    public void ResetGraphics(AppSettings d)
    {
        FpsLimit = d.FpsLimit; BackgroundFps = d.BackgroundFps; VSync = d.VSync; Msaa = d.Msaa; Shadows = d.Shadows; RenderScale = d.RenderScale;
        ShowWeatherFall = d.ShowWeatherFall; ShowFog = d.ShowFog;
    }

    /// <summary>Not saved: a different projects folder for this run only (command line --projects).</summary>
    public string ProjectsDirRunOverride;

    /// <summary>Where paks may lie besides the Workshop folder: DrainSim's scenes and the folders added to Import scene.</summary>
    public string[] PakDirs() => (ImportDirs ?? System.Array.Empty<string>()).Append(ScenesDir).ToArray();

    public GamePaths Game => new(GameDir ?? "");
    public bool GameValid => !string.IsNullOrWhiteSpace(GameDir) && Game.IsValid;
    public string ScenesDir => !string.IsNullOrWhiteSpace(ScenesDirOverride) ? ScenesDirOverride
        : GameValid ? Game.SaveScenesDir : "";
    public string EffectiveProjectsDir => ProjectsDirRunOverride ?? ProjectsDir;
    /// <summary>Everything the editor needs before it can be used.</summary>
    public bool Complete => GameValid && !string.IsNullOrWhiteSpace(ProjectsDir);

    public static string DefaultProjectsDir() =>
        System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "DrainSimMapEditor", "projects");

    /// <summary>A first start for testing: settings.json becomes settings.json.bak-DATE (move it back to restore).</summary>
    public static void MoveAside()
    {
        if (!FileAccess.FileExists(Path_)) return;
        string to = $"{Path_}.bak-{System.DateTime.Now:yyyyMMdd-HHmmss}";
        if (DirAccess.RenameAbsolute(ProjectSettings.GlobalizePath(Path_), ProjectSettings.GlobalizePath(to)) == Error.Ok)
            GD.Print($"settings moved to {ProjectSettings.GlobalizePath(to)}");
    }

    public static AppSettings Load(string file = Path_)
    {
        var s = new AppSettings();
        if (FileAccess.FileExists(file))
        {
            var d = Json.ParseString(FileAccess.GetFileAsString(file)).AsGodotDictionary();
            if (d != null)
            {
                string Str(string k, string def) => d.ContainsKey(k) ? d[k].AsString() : def;
                double Num(string k, double def) => d.ContainsKey(k) ? d[k].AsDouble() : def;
                s.GameDir = Str("game_dir", "");
                s.ScenesDirOverride = Str("scenes_dir", "");
                s.ProjectsDir = Str("projects_dir", "");
                s.AutosaveMinutes = (int)Num("autosave_minutes", s.AutosaveMinutes);
                s.BackupsToKeep = (int)Num("backups_to_keep", s.BackupsToKeep);
                s.MouseSensitivity = (float)Num("mouse_sensitivity", s.MouseSensitivity);
                s.InvertY = d.ContainsKey("invert_y") && d["invert_y"].AsBool();
                s.Fullscreen = d.ContainsKey("fullscreen") && d["fullscreen"].AsBool();
                s.FlyAlongView = d.ContainsKey("fly_along_view") && d["fly_along_view"].AsBool();
                s.TourSeen = d.ContainsKey("tour_seen") && d["tour_seen"].AsBool(); s.TourStep = System.Math.Max(0, (int)Num("tour_step", 0));
                s.FlySpeedMin = (float)Num("fly_speed_min", s.FlySpeedMin);
                s.DirtReachM = Mathf.Clamp((float)Num("dirt_reach", s.DirtReachM), 5, 200);
                s.FlySpeedMax = Mathf.Max(s.FlySpeedMin, (float)Num("fly_speed_max", s.FlySpeedMax));
                s.Fov = (float)Num("fov", s.Game.GameFov() ?? s.Fov);
                s.Screen = (int)Num("screen", -1);
                s.LastScreen = (int)Num("last_screen", -1);
                s.Maximized = d.ContainsKey("maximized") && d["maximized"].AsBool();
                s.UiScaleSaved = d.ContainsKey("ui_scale");
                s.UiScale = (float)Num("ui_scale", s.UiScale);
                if (d.ContainsKey("hotbar")) s.Hotbar = d["hotbar"].AsStringArray();
                if (d.ContainsKey("hotbar_materials")) s.HotbarMats = d["hotbar_materials"].AsStringArray();
                s.HotbarVersion = (int)Num("hotbar_version", 1);
                s.CameraFollowsGizmo = d.ContainsKey("camera_follows_gizmo") && d["camera_follows_gizmo"].AsBool();
                s.KeyHints = System.Math.Clamp((int)Num("key_hints", KeyHintsBottomLeft), 0, KeyHintNames.Length - 1);
                if (d.ContainsKey("import_notice_seen")) s.ImportNoticeSeen = d["import_notice_seen"].AsBool();
                if (d.ContainsKey("import_dirs")) s.ImportDirs = d["import_dirs"].AsStringArray();
                s.AdvancedPrefabs = d.ContainsKey("advanced_prefabs") && d["advanced_prefabs"].AsBool();
                s.ShowExportTutorial = !d.ContainsKey("show_export_tutorial") || d["show_export_tutorial"].AsBool();
                s.ShowTestTutorial = !d.ContainsKey("show_test_tutorial") || d["show_test_tutorial"].AsBool();
                s.LevelSort = (int)Num("level_sort", 0);
                s.KeyChanges = Keys.Write(Keys.Parse(Str("keys", "")));
                bool Flag(string k, bool def) => d.ContainsKey(k) ? d[k].AsBool() : def;
                float Between(string k, float def, float lo, float hi) => Mathf.Clamp((float)Num(k, def), lo, hi);
                s.UndoSteps = (int)Between("undo_steps", s.UndoSteps, 20, 1000);
                s.FlyRampSeconds = Between("fly_ramp", s.FlyRampSeconds, 0, 10);
                s.TurnStep = Between("turn_step", s.TurnStep, 1, 90);
                s.SnapAtStart = Flag("snap_at_start", s.SnapAtStart); s.DotsAtStart = Flag("dots_at_start", s.DotsAtStart); s.ExpertAtStart = Flag("expert_at_start", s.ExpertAtStart);
                s.RowHoldSeconds = Between("row_hold", s.RowHoldSeconds, 0.1f, 1.5f); s.CarryHoldSeconds = Between("carry_hold", s.CarryHoldSeconds, 0.1f, 1.5f);
                s.SelectAfterPlacing = Flag("select_after_placing", s.SelectAfterPlacing);
                s.MessageSeconds = (int)Between("message_seconds", s.MessageSeconds, 0, 60);
                s.CrosshairColor = (int)Between("crosshair_color", 0, 0, CrosshairColors.Length - 1); s.CrosshairScale = Between("crosshair_scale", 1, 0.5f, 3);
                s.ShowBeams = Flag("show_beams", true); s.ShowFps = Flag("show_fps", false); s.ShowWeatherFall = Flag("show_weather_fall", true); s.ShowFog = Flag("show_fog", true);
                s.FpsLimit = (int)Num("fps_limit", 0); if (s.FpsLimit is not (0 or -1)) s.FpsLimit = System.Math.Clamp(s.FpsLimit, 15, 1000);
                s.BackgroundFps = (int)Between("background_fps", s.BackgroundFps, 5, 240);
                s.VSync = Flag("vsync", true); s.Msaa = (int)Between("msaa", s.Msaa, 0, 3); s.Shadows = (int)Between("shadows", s.Shadows, 0, 2); s.RenderScale = Between("render_scale", 1, 0.5f, 1.5f);
                if (d.ContainsKey("test_slot") && d["test_slot"].AsString() is { Length: > 0 } slot) s.TestSlot = slot;
            }
        }
        if (string.IsNullOrWhiteSpace(s.GameDir)) s.GameDir = GamePaths.Detect() ?? "";
        if (!FileAccess.FileExists(file) && s.Game.GameFov() is float gameFov) s.Fov = gameFov;
        return s;
    }

    public void Save(string file = Path_)
    {
        var d = new Godot.Collections.Dictionary
        {
            ["game_dir"] = GameDir ?? "",
            ["scenes_dir"] = ScenesDirOverride ?? "",
            ["projects_dir"] = ProjectsDir ?? "",
            ["autosave_minutes"] = AutosaveMinutes,
            ["backups_to_keep"] = BackupsToKeep,
            ["mouse_sensitivity"] = MouseSensitivity,
            ["invert_y"] = InvertY,
            ["fullscreen"] = Fullscreen,
            ["fly_along_view"] = FlyAlongView,
            ["tour_seen"] = TourSeen, ["tour_step"] = TourStep,
            ["fly_speed_min"] = FlySpeedMin,
            ["fly_speed_max"] = FlySpeedMax,
            ["dirt_reach"] = DirtReachM,
            ["fov"] = Fov,
            ["screen"] = Screen,
            ["last_screen"] = LastScreen,
            ["maximized"] = Maximized,
            ["ui_scale"] = UiScale,
            ["hotbar_version"] = HotbarVersion,
            ["camera_follows_gizmo"] = CameraFollowsGizmo,
            ["key_hints"] = KeyHints,
            ["show_export_tutorial"] = ShowExportTutorial,
            ["show_test_tutorial"] = ShowTestTutorial,
            ["level_sort"] = LevelSort, ["keys"] = KeyChanges ?? "",
            ["test_slot"] = TestSlot == GamePaths.TestSlotItem ? "" : TestSlot ?? "",
            ["hotbar"] = Hotbar ?? System.Array.Empty<string>(),
            ["hotbar_materials"] = HotbarMats ?? System.Array.Empty<string>(),
            ["advanced_prefabs"] = AdvancedPrefabs,
            ["import_notice_seen"] = ImportNoticeSeen,
            ["undo_steps"] = UndoSteps, ["fly_ramp"] = FlyRampSeconds, ["turn_step"] = TurnStep,
            ["snap_at_start"] = SnapAtStart, ["dots_at_start"] = DotsAtStart, ["expert_at_start"] = ExpertAtStart,
            ["row_hold"] = RowHoldSeconds, ["carry_hold"] = CarryHoldSeconds, ["select_after_placing"] = SelectAfterPlacing,
            ["message_seconds"] = MessageSeconds, ["crosshair_color"] = CrosshairColor, ["crosshair_scale"] = CrosshairScale,
            ["show_beams"] = ShowBeams, ["show_fps"] = ShowFps, ["show_weather_fall"] = ShowWeatherFall, ["show_fog"] = ShowFog,
            ["fps_limit"] = FpsLimit, ["background_fps"] = BackgroundFps, ["vsync"] = VSync, ["msaa"] = Msaa, ["shadows"] = Shadows, ["render_scale"] = RenderScale,
            ["import_dirs"] = ImportDirs ?? System.Array.Empty<string>(),
        };
        using var f = FileAccess.Open(file, FileAccess.ModeFlags.Write);
        f?.StoreString(Json.Stringify(d, "  "));
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
