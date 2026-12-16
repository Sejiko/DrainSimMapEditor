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
    public float MouseSensitivity = 1f;   // 1 = default speed
    public bool InvertY;
    /// <summary>Classic look: only while the right mouse button is held (default: mouse always looks, Alt frees it).</summary>
    /// <summary>Fly where you look (W also climbs and sinks). Off (default): level flying, height only with Space / Shift.</summary>
    public bool FlyAlongView;
    /// <summary>6.1 experiment (F6): the Move gizmo travels with the object along the dragged axis (false: it stays where
    /// the object was clicked).</summary>
    public bool GizmoFollows;
    /// <summary>6.1, third state: the view also turns so the crosshair stays on the dragged handle.</summary>
    public bool GizmoViewFollows;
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
    public bool ShowExportTutorial = true;
    /// <summary>Show the "Test in game" steps before putting the level into the test slot.</summary>
    public bool ShowTestTutorial = true;
    /// <summary>Workshop id of the test slot (GamePaths.TestSlotItem unless set in settings.json as "test_slot").</summary>
    public string TestSlot = GamePaths.TestSlotItem;
    /// <summary>Prefab ids on the hotbar (keys 1-9).</summary>
    public string[] Hotbar = System.Array.Empty<string>();
    /// <summary>The prefab menu's Advanced switch: show the extra groups.</summary>
    public bool AdvancedPrefabs;

    /// <summary>Not saved: a different projects folder for this run only (command line --projects).</summary>
    public string ProjectsDirRunOverride;

    public GamePaths Game => new(GameDir ?? "");
    public bool GameValid => !string.IsNullOrWhiteSpace(GameDir) && Game.IsValid;
    public string ScenesDir => !string.IsNullOrWhiteSpace(ScenesDirOverride) ? ScenesDirOverride
        : GameValid ? Game.SaveScenesDir : "";
    public string EffectiveProjectsDir => ProjectsDirRunOverride ?? ProjectsDir;
    /// <summary>Everything the editor needs before it can be used.</summary>
    public bool Complete => GameValid && !string.IsNullOrWhiteSpace(ProjectsDir);

    public static string DefaultProjectsDir() =>
        System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "DrainSimMapEditor", "projects");

    public static AppSettings Load()
    {
        var s = new AppSettings();
        if (FileAccess.FileExists(Path_))
        {
            var d = Json.ParseString(FileAccess.GetFileAsString(Path_)).AsGodotDictionary();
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
                s.GizmoFollows = d.ContainsKey("gizmo_follows") && d["gizmo_follows"].AsBool();
                s.GizmoViewFollows = d.ContainsKey("gizmo_view_follows") && d["gizmo_view_follows"].AsBool();
                s.TourSeen = d.ContainsKey("tour_seen") && d["tour_seen"].AsBool();
                s.FlySpeedMin = (float)Num("fly_speed_min", s.FlySpeedMin);
                s.DirtReachM = Mathf.Clamp((float)Num("dirt_reach", s.DirtReachM), 5, 200);
                s.FlySpeedMax = Mathf.Max(s.FlySpeedMin, (float)Num("fly_speed_max", s.FlySpeedMax));
                s.Fov = (float)Num("fov", s.Game.GameFov() ?? s.Fov);
                s.Screen = (int)Num("screen", -1);
                s.LastScreen = (int)Num("last_screen", -1);
                s.Maximized = d.ContainsKey("maximized") && d["maximized"].AsBool();
                s.UiScale = (float)Num("ui_scale", s.UiScale);
                if (d.ContainsKey("hotbar")) s.Hotbar = d["hotbar"].AsStringArray();
                s.AdvancedPrefabs = d.ContainsKey("advanced_prefabs") && d["advanced_prefabs"].AsBool();
                s.ShowExportTutorial = !d.ContainsKey("show_export_tutorial") || d["show_export_tutorial"].AsBool();
                s.ShowTestTutorial = !d.ContainsKey("show_test_tutorial") || d["show_test_tutorial"].AsBool();
                if (d.ContainsKey("test_slot") && d["test_slot"].AsString() is { Length: > 0 } slot) s.TestSlot = slot;
            }
        }
        if (string.IsNullOrWhiteSpace(s.GameDir)) s.GameDir = GamePaths.Detect() ?? "";
        if (!FileAccess.FileExists(Path_) && s.Game.GameFov() is float gameFov) s.Fov = gameFov;
        return s;
    }

    public void Save()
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
            ["gizmo_follows"] = GizmoFollows,
            ["gizmo_view_follows"] = GizmoViewFollows,
            ["tour_seen"] = TourSeen,
            ["fly_speed_min"] = FlySpeedMin,
            ["fly_speed_max"] = FlySpeedMax,
            ["dirt_reach"] = DirtReachM,
            ["fov"] = Fov,
            ["screen"] = Screen,
            ["last_screen"] = LastScreen,
            ["maximized"] = Maximized,
            ["ui_scale"] = UiScale,
            ["show_export_tutorial"] = ShowExportTutorial,
            ["show_test_tutorial"] = ShowTestTutorial,
            ["test_slot"] = TestSlot == GamePaths.TestSlotItem ? "" : TestSlot ?? "",
            ["hotbar"] = Hotbar ?? System.Array.Empty<string>(),
            ["advanced_prefabs"] = AdvancedPrefabs,
        };
        using var f = FileAccess.Open(Path_, FileAccess.ModeFlags.Write);
        f?.StoreString(Json.Stringify(d, "  "));
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
