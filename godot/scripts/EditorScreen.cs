using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// The editor for one level: sky, sun, base world, dirt areas, free camera, the HUD (dirt tool, save, export) and the
/// Esc menu. Saves into the level's project folder (Ctrl+S, autosave, on leaving) and exports into the level editor.
/// Command line (after "--"; opens a temporary level):
///   --level N              base world 0-7
///   --shot path.png        render the preview view, save it and quit   [--size WxH]
///   --cam x,y,z,yaw,pitch  camera in Unreal units / degrees (Unreal yaw: 0 = +X, 90 = +Y) for --shot
///   --dirt x0,y0,x1,y1[,raise]  add a dirt area in voxel coordinates, optional raise above ground in uu (repeatable)
///   --sphere x,y,z,r       add a dirt ball, voxel coordinates and radius (repeatable)
///   --game DIR             DrainSim install folder
///   --fill-water X,Y,DEPTH fill water (Water tool fill) at Unreal X,Y with DEPTH uu, save; with --export-scene then export
///   --tool NAME            start with that tool (Dirt, DirtColumn, DirtSphere, DirtBlob, Water, Select, ...; for pictures)
///   --export-scene NAME    export into the level editor's SaveScenes folder as NAME and quit
///   --box-corners          with an export: thin posts on the corners of each game object's box
/// </summary>
public partial class EditorScreen : Node3D
{
    readonly App _app;
    readonly LevelProject _project;
    readonly string[] _args;
    Landscape _landscape;
    DirtAreas _dirt;
    WaterLayer _water;
    FlyCamera _camera;
    CanvasLayer _ui;
    Control _hud, _escMenu;
    Label _dirtLabel, _status, _saved;
    Vector2I? _dragStart;
    Crosshair _crosshair;
    bool _dirty, _busy, _closeAsking;
    readonly Dictionary<(int Rects, int Shapes, int Dirt), double> _poolFloors = new();
    /// <summary>The window lost focus (Alt+Tab): the camera stays still until a click into the view.</summary>
    bool _focusLost;
    bool _selfTest;   // one of many test windows: the focus means nothing
    Label _resume;
    ModeIcon _modeIcon;
    Label _modeLabel;
    ToolIcon _toolIcon;
    PanelContainer _topLeft;
    Button _publishButton;
    Label _menuWarning;   // under it: openings that are closed for water
    Label _menuTitle;   // the level's name in the Esc menu
    /// <summary>"Publish (map name)" (PO round 2), or "Publish map" when the name is long or not set.</summary>
    string PublishLabel => _project.IsTemporary || string.IsNullOrWhiteSpace(_project.Title) || _project.Title.Length > 24 ? "Publish map" : $"Publish {_project.Title}";
    Control _dirtSep, _dirtHead;
    DateTime? _lastSave;
    double _autosaveIn, _labelTick;

    public EditorScreen(App app, LevelProject project, string[] args)
    {
        _app = app;
        _project = project;
        _args = args;
    }

    AppSettings Settings => _app.Settings;

    public override void _Ready()
    {
        BuildEnvironment();
        _landscape = new Landscape { Name = "Landscape" };
        AddChild(_landscape);
        _dirt = new DirtAreas { Name = "Dirt", Landscape = _landscape };
        _water = new WaterLayer { Name = "Water", Dirt = _dirt };
        WireWater();
        AddChild(_dirt);
        AddChild(_water);
        AddCamera();
        _selfTest = _args.Any(App.IsSelfTest);   // tests start from today's behaviour, whatever settings.json says
        if (int.TryParse(App.Arg(_args, "--grab-hand"), out int gh)) _grabPreview = gh;
        // round 2, finding 7 (like Blender, Fusion, Unreal): the gizmo starts where the object was clicked and travels with
        // it; the camera following it is an experiment (Settings > Experimental)
        GizmoFollows = true; GizmoViewFollows = Settings.CameraFollowsGizmo;
        if (_project.IsTemporary && int.TryParse(App.Arg(_args, "--level"), out int lvl)) _project.BaseWorld = Math.Clamp(lvl, 0, BaseWorlds.All.Length - 1);
        BuildHud();
        BuildEscMenu();
        BuildTools();
        BuildFinish();
        BuildMapSettings();
        UpdateModeBadge();
        _snap = Settings.SnapAtStart; _spikesToggled = Settings.DotsAtStart;
        ApplyLook();
        if (Settings.ExpertAtStart) { _expert = true; ApplyExpertView(); ShowStatus(""); }

        LoadLevel(_args);
        _autosaveIn = Settings.AutosaveMinutes * 60;
        if (!_project.IsTemporary) GetTree().AutoAcceptQuit = false;   // save before the window closes
        UpdateSavedLabel();

        FollowStartFlags(_args);
    }

    /// <summary>What the drawn water is worked out from: the export's own water per pixel (15 cm, clipped at wall faces).</summary>
    void WireWater()
    {
        _water.PixelJob = () =>
        {   // copies, so the pass can run while the editor goes on
            var d = _dirt.Snapshot(); var w = _water.Snapshot(d, pools: false);   // pools are drawn as boxes
            var ex = new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = d, Objects = _objects.Objects.Select(o => o.Clone()).ToList(), Water = w };
            return (ex.WaterPixels, () => { w.Free(); d.Free(); });
        };
        _water.DrawPixels = () =>
        {   // the drawn water without the pools (boxes, WaterLayer.RebuildPools)
            var w = _water.Snapshot(_dirt, pools: false);
            try { return new SceneExporter { Level = _landscape.Level, Superflat = _project.Superflat, Dirt = _dirt, Objects = _objects.Objects, Water = w }.WaterPixels(); }
            finally { w.Free(); }
        };
        _water.PoolFloorOf = rects =>
        {   // the same pool, pieces and dirt: the floor found before (PoolFloor samples up to 64 x 64 columns a rectangle)
            var h = new HashCode(); foreach (var r in rects) h.Add(r);
            var key = (h.ToHashCode(), 0, 0);   // measured once per pool, not again after every wall move or dirt edit (drawn as placed)
            if (_poolFloors.TryGetValue(key, out double f)) return f;
            if (_poolFloors.Count > 64) _poolFloors.Clear();
            return _poolFloors[key] = PoolFloor(rects, rects[0].Level, out _);
        };
    }

    void AddCamera()
    {
        _camera = new FlyCamera
        {
            Name = "Camera",
            MinSpeed = Settings.FlySpeedMin, MaxSpeed = Math.Max(Settings.FlySpeedMin, Settings.FlySpeedMax),
            Sensitivity = 0.003f * Settings.MouseSensitivity,
            InvertY = Settings.InvertY,
            FlyAlongView = Settings.FlyAlongView, RampSeconds = Settings.FlyRampSeconds,
        };
        FlyCamera.ApplyGameFov(_camera, float.TryParse(App.Arg(_args, "--fov"), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float fovArg) ? fovArg : Settings.Fov);
        AddChild(_camera);
    }

    void LoadLevel(string[] args)
    {
        if (App.Arg(args, "--zscale") is string zs) _landscape.ZScale = double.Parse(zs, CultureInfo.InvariantCulture);
        _landscape.Load(_project.BaseWorld);
        _dirt.Superflat = _project.Superflat;
        UpdateFlyFloor();
        _boundsFrame = DirtAreas.BoundsFrame(_project.BaseWorld == 0 ? null : _landscape);
        AddChild(_boundsFrame);
        _dirt.Areas.AddRange(_project.Areas);
        _dirt.Spheres.AddRange(DirtAreas.SimplifyAll(_project.Spheres));   // older levels stored a point every quarter radius
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--dirt")
            {
                var v = args[i + 1].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                var area = DirtAreas.MakeArea(new Vector2I((int)v[0], (int)v[1]), new Vector2I((int)v[2], (int)v[3]));
                if (v.Length > 4) area = area with { Raise = v[4] };
                _dirt.Areas.Add(area);
            }
            else if (args[i] == "--sphere")
            {
                var v = args[i + 1].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                _dirt.Spheres.Add(new DirtAreas.Sphere(v[0], v[1], v[2], v[3]));
            }
        _dirt.Rebuild();
        _water.Bodies.AddRange(_project.Water);
        _water.Floor = Paks.PakFloor.Of(_objects.Objects);
        _water.Rebuild();
        _waterShapeKey = WaterShapeKey();   // drawn for these walls: the first placed lamp or pak model needs no redraw
        UpdateRequired();   // the chips were built before the water was loaded: the Water chip stayed red
        _dirt.Changed += () => { _dirty = true; UpdateDirtLabel(); UpdateSavedLabel(); _waterStale |= _water.ExactShown; };   // the exact water (Esc) is out of date; the box water is drawn as placed
        UpdateDirtLabel();

        if (_project.Camera is { Length: 5 } c) _camera.Set(new Vector3(c[0], c[1], c[2]), c[3], c[4]);
        else PreviewView();
        if (App.Arg(args, "--cam") is string cam)
        {
            var cv = cam.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            _camera.Set(WorldCoords.FromUnreal(cv[0], cv[1], cv[2]), WorldCoords.YawFromUnreal(cv[3]), Mathf.DegToRad(cv[4]));
        }
    }

    public override void _ExitTree()
    {
        _project.MarkClosed();
        if (_windows != null) { GetTree().NodeAdded -= WindowAdded; GetTree().NodeRemoved -= WindowRemoved; _windows = null; }
        // a Pool preview search still running: wait for it (it reads the dirt copy), then free that copy
        if (_previewJob != null) { _previewCancel?.Cancel(); try { _previewJob.Wait(); } catch (AggregateException) { } _previewJob = null; }
        _previewDirt?.Free(); _previewDirt = null;
        GetTree().AutoAcceptQuit = true;
        Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
    }

    // ---------------------------------------------------------------- input
    public override void _UnhandledInput(InputEvent e) => TakeInput(Keys.In(e, TypingInField()), e as InputEventKey);

    /// <summary>An event with the default keys (Keys.In); `pressed`: the key as it is, for the photo view's own.</summary>
    void TakeInput(InputEvent e, InputEventKey pressed)
    {
        if (pressed is { Pressed: true, Echo: false } && !PageOpen && HandleFinishKeys(pressed)) { GetViewport().SetInputAsHandled(); return; }
        if (_focusLost)
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) _focusLost = false;
            if (e is InputEventMouseButton or InputEventMouseMotion) { GetViewport().SetInputAsHandled(); return; }
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (PageOpen) return;
            if (pressed == null && HandleFinishKeys(k)) { GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape && SettingsPageOpen) { _settingsPage.Leave(); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.Escape && MapSettingsOpen) { CloseMapSettings(); ToggleEscMenu(true); GetViewport().SetInputAsHandled(); return; }   // one step back, like Settings and Earlier versions
            if (k.Keycode == Key.Escape) { ToggleEscMenu(!_escMenu.Visible); GetViewport().SetInputAsHandled(); return; }
            if (k.Keycode == Key.S && k.CtrlPressed && !_project.IsTemporary) { _ = SaveProject(); GetViewport().SetInputAsHandled(); return; }
            // undo/redo by key label (Ctrl+Z is the key printed "Z" on any layout)
            if (k.CtrlPressed && !_escMenu.Visible && !FinishOpen && (k.Keycode == Key.Z || k.Keycode == Key.Y))
            {
                bool redo = k.Keycode == Key.Y || k.ShiftPressed;
                _dragStart = null; _dirt.ShowPreview(null);
                if (!redo && SelectionBack()) { }
                else if (!UndoRedo(redo)) ShowStatus(redo ? "Nothing to redo." : "Nothing to undo.");
                else ShowStatus("");
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        if (_escMenu.Visible || FinishOpen || MapSettingsOpen || PageOpen) return;
        if (HandleToolInput(e)) { GetViewport().SetInputAsHandled(); return; }
        if (!DirtMode) return;
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            var v = GroundVoxel(PointerPosition(mb.Position));
            if (mb.Pressed)
            {
                if (v is Vector2I start && DirtAreas.Inside(start))
                {
                    if (GaugePiece != null) { _objects.SetSelection(Array.Empty<Objects.PlacedObject>()); UpdateProps(); }
                    _dirtCornerZ = double.NaN; _dirtWheelRaise = _dirtSetRaise; _dragStart = start;   // a height set before the sweep holds
                    _dirtFar = Aim(PointerPosition(mb.Position), AimKind.Solid) is AimHit fh && fh.Position.DistanceTo(_camera.GlobalPosition) > Settings.DirtReachM ? fh.Position : null;
                    _dragStartCorner = _snap && GroundPoint(PointerPosition(mb.Position)) is Vector3 gp ? CornerOf(gp) : null;   // snap: on the nearest spike
                    _dirt.ShowPreview(_sweptDirt = MakeDirt(start, start));
                }
                else ShowStatus("Dirt only fits inside the red border (the 153.6 m build area).");
            }
            else if (_dragStart.HasValue)
            {
                var swept = SweptDirt(PointerPosition(mb.Position));
                _dirt.ShowPreview(null);
                _dirt.Add(swept);   // the far corner may lie outside: it stops at the frame
                _dragStart = null;
                SelectDirt(swept);   // its gauge shows at once (playtest 1)
                ShowStatus("");
            }
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion mm && _dragStart.HasValue)
            _dirt.ShowPreview(_sweptDirt = SweptDirt(PointerPosition(mm.Position)));
    }

    /// <summary>Where the user aims: the crosshair while the mouse is captured, else the mouse.</summary>
    Vector2 PointerPosition(Vector2 mouse) => _aimOverride ??
        (Input.MouseMode == Input.MouseModeEnum.Captured ? GetViewport().GetVisibleRect().Size / 2 : mouse);

    /// <summary>Mouse captured for looking, unless a menu or a dialog needs the cursor.</summary>
    void UpdateMouseMode()
    {
        if (_resume != null) _resume.Visible = _focusLost && !_escMenu.Visible && !FinishOpen;
        if (!DisplayServer.WindowIsFocused()) return;
        bool free = _focusLost || MapSettingsOpen || _escMenu.Visible || _finish.Visible || _menu.Visible || PageOpen || DialogOpen();
        // a number field dragged up or down catches the mouse itself while the button is held (it got the mouse back each frame and stopped at the screen edge)
        if (free && Input.MouseMode == Input.MouseModeEnum.Captured && LeftHeld() && _propsDialog?.Visible == true) return;
        var want = free ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        if (Input.MouseMode != want) Input.MouseMode = want;
    }

    /// <summary>A dialog (any Window under the UI) is showing. The windows are tracked as they enter and leave the tree;
    /// the whole UI tree was searched every frame.</summary>
    bool DialogOpen()
    {
        if (_windows == null)
        {
            _windows = new(_ui.FindChildren("*", "Window", true, false).OfType<Window>());
            GetTree().NodeAdded += WindowAdded;
            GetTree().NodeRemoved += WindowRemoved;
        }
        foreach (var w in _windows) if (IsInstanceValid(w) && w.Visible) return true;
        return false;
    }
    HashSet<Window> _windows;
    void WindowAdded(Node n) { if (n is Window w && _ui.IsAncestorOf(w)) _windows.Add(w); }
    void WindowRemoved(Node n) { if (n is Window w) _windows.Remove(w); }

    /// <summary>The voxel columns a rectangle between two water dots covers (water is still kept per 30 cm column until
    /// feature 10; the export stops it at wall faces per 15 cm pixel).</summary>
    static (Vector2I A, Vector2I B) WaterCornerCells(Vector2I c0, Vector2I c1)
    {
        // water cells are 15 cm (feature 10): dot i is the edge between cells i - 1 and i
        int x0 = Math.Min(c0.X, c1.X), y0 = Math.Min(c0.Y, c1.Y);
        return (new Vector2I(x0, y0), new Vector2I(Math.Max(Math.Max(c0.X, c1.X) - 1, x0), Math.Max(Math.Max(c0.Y, c1.Y) - 1, y0)));
    }

    /// <summary>The columns between two voxel corners (inclusive cells; at least one column each way).</summary>
    static (Vector2I A, Vector2I B) CornerCells(Vector2I c0, Vector2I c1)
    {
        int x0 = Math.Min(c0.X, c1.X), x1 = Math.Max(c0.X, c1.X) - 1, y0 = Math.Min(c0.Y, c1.Y), y1 = Math.Max(c0.Y, c1.Y) - 1;
        return (new Vector2I(x0, y0), new Vector2I(Math.Max(x1, x0), Math.Max(y1, y0)));
    }

    public override void _Process(double delta)
    {
        if (_fall != null) _fall.GlobalPosition = _camera.GlobalPosition + Vector3.Up * 6;
        UpdateMouseMode();
        UpdateCrosshair();
        WatchWheelRelease();
        ProcessTools();
        _labelTick -= delta;
        if (_labelTick <= 0) { _labelTick = 5; UpdateSavedLabel(); }
        if (_project.IsTemporary || Settings.AutosaveMinutes <= 0) return;
        _autosaveIn -= delta;
        if (_autosaveIn > 0) return;
        _autosaveIn = Settings.AutosaveMinutes * 60;
        if (_dirty && !_busy && !_escMenu.Visible) _ = SaveProject(autosave: true);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut && _camera != null && !_selfTest)   // (tests: each new test window takes the focus from the others)
        {   // Alt+Tab: stop looking and moving; a click into the view resumes
            _focusLost = true;
            _camera.StopLooking();
            if (OpenRing != null) CloseWheel(apply: false);
        }
        if (what == NotificationWMCloseRequest && !_project.IsTemporary && !_closeAsking)
        {
            try { CopyToProject(); _project.Save(Settings.BackupsToKeep); }
            catch (Exception err)
            {   // keep the window open: quitting now would lose the work
                GD.PrintErr("Save on close failed: " + err.Message);
                Fail("Saving failed: " + err.Message, false);
                SaveFailed(err.Message, () => GetTree().Quit());
                return;
            }
            GetTree().Quit();
        }
    }
}
