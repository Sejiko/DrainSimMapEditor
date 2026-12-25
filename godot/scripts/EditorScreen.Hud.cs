using System;
using System.Linq;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>What lies over the view: the top left panel, status line, labels and the crosshair's state.</summary>
public partial class EditorScreen
{
    void BuildHud()
    {
        _ui = new CanvasLayer { Name = "Hud" };
        AddChild(_ui);
        // dialogs under the CanvasLayer do not inherit the window's theme: give every one the blue theme
        // (and a see-through window background: its square corners showed under the rounded panel)
        _ui.ChildEnteredTree += n => { if (n is Window w) { if (w.Theme == null) w.Theme = UiTheme.Shared; w.TransparentBg = true; } };
        _hud = Fill(new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Shared });
        _ui.AddChild(_hud);

        var panel = new PanelContainer { ThemeTypeVariation = "Overlay", Position = new Vector2(14, 14), CustomMinimumSize = new Vector2(380, 0) };
        _topLeft = panel;
        _hud.AddChild(panel);
        var box = VBox(8);
        panel.AddChild(box);

        var title = Lbl(_project.Title, "HeaderSmall");
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.CustomMinimumSize = new Vector2(350, 0);
        _titleLabel = title;
        box.AddChild(title);
        _folderLabel = Lbl(FolderLine, "Muted");
        box.AddChild(_folderLabel);
        // PO round 2 (finding 1, B2): one status row, flying / walking and the tool side by side; the tool's description
        // is a hover hint (the cursor hint and F1 carry the rest)
        var row = HBox(8);
        _modeIcon = new ModeIcon { CustomMinimumSize = new Vector2(26, 26), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        row.AddChild(_modeIcon);
        _modeLabel = Lbl("");
        _modeLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(_modeLabel);
        row.AddChild(new VSeparator());
        _toolIcon = new ToolIcon { CustomMinimumSize = new Vector2(30, 30), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        row.AddChild(_toolIcon);
        _toolLabel = Lbl("", "HeaderSmall");
        _toolLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _toolLabel.MouseFilter = Control.MouseFilterEnum.Pass;
        row.AddChild(_toolLabel);
        box.AddChild(row);
        _toolHint = Lbl("", "Muted", wrap: true);   // kept for the text; shown only as the tool's hover hint
        _toolHint.Visible = false;
        box.AddChild(_toolHint);
        // dirt numbers: expert view only (F2)
        _dirtSep = new HSeparator();
        box.AddChild(_dirtSep);
        _dirtHead = Lbl("DIRT IN THIS LEVEL", "HeaderSmall");
        _dirtHead.AddThemeFontSizeOverride("font_size", 14);
        box.AddChild(_dirtHead);
        _dirtLabel = Lbl("", "Muted", wrap: true);
        box.AddChild(_dirtLabel);

        _saved = Lbl("", "Muted");
        box.AddChild(_saved);
        ApplyExpertView();
        _status = Lbl("", "Muted", wrap: true);
        _status.CustomMinimumSize = new Vector2(350, 0);
        _status.Visible = false;
        box.AddChild(_status);

        // Finish level and Play in DrainSim live in the Esc menu only (one place each, no duplicates)

        _resume = new Label { Text = "Click to continue editing", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
                              HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _resume.AddThemeFontSizeOverride("font_size", 30);
        _resume.AddThemeColorOverride("font_outline_color", UiTheme.Background);
        _resume.AddThemeConstantOverride("outline_size", 8);
        _hud.AddChild(Fill(_resume));

        _crosshair = new Crosshair { MouseFilter = Control.MouseFilterEnum.Ignore };
        _crosshair.SetAnchorsPreset(Control.LayoutPreset.Center);
        _crosshair.Size = new Vector2(420, 70);
        _crosshair.Position -= _crosshair.Size / 2;
        _crosshair.Visible = true;
        _hud.AddChild(_crosshair);
    }

/// <summary>A message on the status line (for the app: F11 while embedded in the Godot editor).</summary>
    public void Notify(string text) => ShowStatus(text);

    void ShowStatus(string text)
    {
        text = Keys.Say(text);
        _status.AddThemeColorOverride("font_color", UiTheme.Muted);   // an error's red is for that message only
        _status.Text = text;
        _status.Visible = text.Length > 0;
        _statusSince = Time.GetTicksMsec();
    }
    ulong _statusSince;

    string SceneName => _project.IsTemporary ? "editor_map" : _project.Name;

    /// <summary>A file name that also works on Windows (DrainSim runs under Proton there): Linux only forbids '/'.</summary>
    static bool SafeSceneName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) < 0 && !name.Any(char.IsControl)
        && !name.EndsWith('.') && !name.EndsWith(' ')
        && !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    void UpdateDirtLabel()
    {
        int areas = _dirt.Areas.Count, strokes = _dirt.Spheres.Where(s => s.Stroke > 0).Select(s => s.Stroke).Distinct().Count(),
            blobs = _dirt.Spheres.Count(s => s.Stroke == 0);
        string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        _dirtLabel.Text = areas == 0 && strokes + blobs == 0
            ? Keys.Say("None yet. Hold Q and pick Dirt to add some.")
            : $"{Count(areas, "area", "areas")} (swept boxes)   ·   {Count(strokes, "brush stroke", "brush strokes")}   ·   {Count(blobs, "blob", "blobs")}"
              + (areas > 0 && _objects?.Objects.Any(o => o.PrefabId == "player_start") != true ? "\nNo player start: the player starts on the first area." : "");
    }

    void UpdateSavedLabel()
    {
        if (_saved == null) return;
        if (_project.IsTemporary) { _saved.Text = "Not saved (temporary level)"; return; }
        string when = _lastSave.HasValue ? $"Saved {LevelProject.Ago(_lastSave.Value)}" : $"Saved {LevelProject.Ago(_project.Modified)}";
        _saved.Text = !_dirty ? when : _lastAutosave.HasValue ? $"Unsaved changes (autosaved {LevelProject.Ago(_lastAutosave.Value)})" : "Unsaved changes";
        _saved.AddThemeColorOverride("font_color", _dirty ? UiTheme.Warning : UiTheme.Muted);
    }

    void UpdateModeBadge()
    {
        if (_modeIcon == null) return;
        bool walk = _camera.Walking;
        _modeIcon.Walking = walk;
        _modeIcon.QueueRedraw();
        _modeLabel.Text = Keys.Say(walk ? "Walking   ·   F flies" : "Flying   ·   F walks");
    }

    /// <summary>The crosshair's hand: 2 while dragging a gizmo handle, 1 over one (a press would grab it), else 0. The Move /
    /// Scale middle belongs to the object (StartGizmoDrag), so no hand there.</summary>
    int GrabState(Vector2 at)
    {
        if (GizmoDragging) return 2;
        bool onHandle = (GizmoTool || GaugePiece != null) && _hotHandle >= 0 && GizmoPrimary != null
                        && (GaugePiece != null || _tool == Tool.Rotate || Behind(GizmoCentre()) || Screen(GizmoCentre()).DistanceTo(at) >= 24);
        return onHandle ? 1 : 0;
    }
    int? _grabPreview;

    /// <summary>Move tool: how far the hold on an object is towards starting the free grab (0..1), -1 when no hold runs.</summary>
    float HoldProgress() => _pendingGrabMs != 0 && !_moving && _tool is Tool.Move or Tool.Duplicate && _pendingGrabMs != 0
        ? Mathf.Clamp((Time.GetTicksMsec() - _pendingGrabMs) / (float)(_tool == Tool.Move ? GrabDelayMs : CopyDelayMs), 0, 1) : -1;   // --grab-hand N: pictures of the hand

    /// <summary>Crosshair: a plus, or a red X where dirt cannot go while the dirt tool is on.</summary>
    void UpdateCrosshair()
    {
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        // (a test window without the focus never catches the mouse: there the crosshair shows whenever it would be caught)
        _crosshair.Visible = (captured || _selfTest && !DisplayServer.WindowIsFocused() && !(_escMenu.Visible || _finish.Visible || _menu.Visible || PageOpen || MapSettingsOpen || DialogOpen())) && _hud.Visible;
        if (!captured) return;
        var center = GetViewport().GetVisibleRect().Size / 2;
        var v = GroundVoxel(center);
        // (no X for water: sweeping works anywhere; the ring marker turns red where a click would run out)
        bool blocked = (DirtMode || _tool is Tool.DirtSphere or Tool.DirtBlob) && _dragStart == null && !(v is Vector2I c && DirtAreas.Inside(c));
        _crosshair.SetBlocked(blocked, _tool == Tool.Water ? "" : "Dirt only fits inside the red border");
        // a hand over a gizmo handle (open: it can be grabbed, closed: while dragging); the Move / Scale middle belongs to the object
        _crosshair.SetGrab(_grabPreview ?? GrabState(center));
        _crosshair.Progress = _grabPreview != null && _args.Contains("--hold-ring") ? 0.6f : HoldProgress();
        if (_dragStart.HasValue) _dirt.ShowPreview(_sweptDirt = SweptDirt(center));
    }

    /// <summary>Voxel column under the mouse: hit on the landscape, else on the default dirt surface.</summary>
    Vector2I? GroundVoxel(Vector2 screen) => GroundPoint(screen) is Vector3 p ? DirtAreas.VoxelAt(p) : null;
    /// <summary>The 15 cm water cell under the crosshair's ground point.</summary>
    Vector2I? GroundCell(Vector2 screen) => GroundPoint(screen) is Vector3 p ? WaterLayer.CellAt(p) : null;

    /// <summary>The aimed surface (Godot coordinates): any hit, else the default dirt surface plane.</summary>
    Vector3? GroundPoint(Vector2 screen)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var dir = _camera.ProjectRayNormal(screen);
        if (Aim(screen, AimKind.Solid) is AimHit h) return h.Position;
        float y = (float)(Formats.GameUnits.DefaultSurfaceZ / 100);
        if (Mathf.Abs(dir.Y) < 1e-4f) return null;
        float t = (y - from.Y) / dir.Y;
        return t > 0 ? from + dir * t : null;
    }

    /// <summary>The voxel corner (a grid spike) nearest a Godot point: corner (i, j) lies at Unreal (30 i, 30 j).</summary>
    static Vector2I CornerOf(Vector3 godot) =>
        new(Mathf.RoundToInt(godot.X * 100 / (float)Formats.GameUnits.Voxel), Mathf.RoundToInt(godot.Z * 100 / (float)Formats.GameUnits.Voxel));

    /// <summary>The water dot (15 cm water-pixel corner) nearest a Godot point: corner (i, j) lies at Unreal (15 i, 15 j).</summary>
    static Vector2I WaterCornerOf(Vector3 godot) =>
        new(Mathf.RoundToInt(godot.X * 100 / (float)Formats.GameUnits.CapturePixel), Mathf.RoundToInt(godot.Z * 100 / (float)Formats.GameUnits.CapturePixel));
}
