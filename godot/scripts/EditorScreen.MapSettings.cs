using System.Linq;
using System;
using System.Collections.Generic;
using DrainSimMapEditor.Formats;
using DrainSimMapEditor.Objects;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// Map settings (split from the Esc menu): title, description, weather and ground (superflat). Opened by
/// the "Map settings" button in the top panel (hold Alt and click it) or from the Esc menu; Esc closes it.
/// </summary>
public partial class EditorScreen
{
    Control _mapPanel;
    Label _titleLabel, _folderLabel;
    string FolderLine => BaseWorlds.Get(_project.BaseWorld).Name + (_project.IsTemporary ? "   ·   temporary level" : $"   ·   projects/{_project.Name}");

    /// <summary>4.3: the full rename (title, folder, scene name) of the open level; saves first. Every path is derived
    /// from the project folder, so only the labels and the window title need updating.</summary>
    void RenameLevel(string t)
    {
        string oldScene = SceneName;
        bool exported = _project.LastExported.HasValue;
        try
        {
            CopyToProject();
            _project.Rename(t);   // moves the folder when the name changes, saves level.json
            _dirty = false; _lastSave = DateTime.Now;
        }
        catch (Exception e) { ShowStatus("Rename failed: " + e.Message); return; }
        _titleLabel.Text = _project.Title; if (_menuTitle != null) _menuTitle.Text = _project.Title;
        if (_publishButton != null) _publishButton.Text = PublishLabel;
        _folderLabel.Text = FolderLine;
        DisplayServer.WindowSetTitle($"DrainSim Map Editor - {_project.Title}");
        UpdateSavedLabel();
        if (MapSettingsOpen) OpenMapSettings();
        ShowStatus(SceneName == oldScene ? $"Renamed to \"{_project.Title}\"."
            : exported ? $"Renamed. DrainSim's editor still has the old scene \"{oldScene}\"; the next export writes \"{SceneName}\"."
            : $"Renamed. Folder and scene name: {SceneName}.");
    }

    bool MapSettingsOpen => _mapPanel?.Visible ?? false;

    void BuildMapSettings()
    {
        _mapPanel = Fill(new Control { Visible = false, Theme = UiTheme.Shared });
        _ui.AddChild(_mapPanel);
    }

    void OpenMapSettings()
    {
        _escMenu.Visible = false;
        _camera.StopLooking();
        _camera.InputEnabled = false;
        _dragStart = null; _dirt.ShowPreview(null);
        foreach (var c in _mapPanel.GetChildren()) c.QueueFree();
        _mapPanel.AddChild(Fill(new ColorRect { Color = UiTheme.Background with { A = 0.6f } }));
        var center = Fill(new CenterContainer());
        _mapPanel.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(720, 0) };
        center.AddChild(panel);
        var box = VBox(10);
        panel.AddChild(box);
        box.AddChild(Lbl("MAP SETTINGS", "HeaderSmall"));

        box.AddChild(Lbl("Title"));
        var title = new LineEdit { Text = _project.Title, MaxLength = 60 };
        title.TextChanged += t => { if (t.Trim().Length == 0) return; _project.Title = t.Trim(); _titleLabel.Text = _project.Title; if (_menuTitle != null) _menuTitle.Text = _project.Title; if (_publishButton != null) _publishButton.Text = PublishLabel; _dirty = true; UpdateSavedLabel(); };
        box.AddChild(title);
        if (!_project.IsTemporary)
        {
            var rrow = HBox(10);
            var note = Lbl($"Title only. Folder and scene name: {_project.Name}", "Muted");
            note.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; note.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            rrow.AddChild(note);
            var rb = Btn("Rename level…", () => Prompt(this, "Rename level", "New title (the folder and scene name follow it). This also saves the level.", _project.Title, "Rename", RenameLevel, LevelProject.TitleMax));
            rb.TooltipText = "Title, project folder and the scene name in DrainSim's level editor";
            rrow.AddChild(rb);
            box.AddChild(rrow);
        }

        box.AddChild(Lbl("Description"));
        var desc = new TextEdit { Text = _project.Description, CustomMinimumSize = new Vector2(0, 90), WrapMode = TextEdit.LineWrappingMode.Boundary,
                                  PlaceholderText = "What is this level about? You can reuse it for the Workshop page." };
        desc.TextChanged += () => { _project.Description = desc.Text; _dirty = true; UpdateSavedLabel(); };
        box.AddChild(desc);

        var weatherRow = HBox(10);
        var wl = Lbl("Weather"); wl.CustomMinimumSize = new Vector2(120, 0); wl.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        weatherRow.AddChild(wl);
        var weather = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None };
        foreach (var w in Weathers.All) weather.AddItem(w.Name, w.Preset);
        weather.Select(weather.GetItemIndex(_project.Weather));
        weather.ItemSelected += i => { SetWeather(weather.GetItemId((int)i)); _dirty = true; UpdateSavedLabel(); };
        weatherRow.AddChild(weather);
        box.AddChild(weatherRow);

        var worldRow = HBox(10);
        var wol = Lbl("Base world"); wol.CustomMinimumSize = new Vector2(120, 0); wol.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        worldRow.AddChild(wol);
        var world = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None,
                                       TooltipText = "The landscape under the map. Objects, dirt and water keep their heights: check them after a change." };
        foreach (var bw in BaseWorlds.All) world.AddItem(bw.Name, bw.Level);
        world.Select(world.GetItemIndex(_project.BaseWorld));
        world.ItemSelected += i =>
        {   // warn first: heights stay, the user fixes what no longer fits
            int to = world.GetItemId((int)i);
            if (to == _project.BaseWorld) return;
            world.Select(world.GetItemIndex(_project.BaseWorld));   // stays until confirmed
            Confirm(this, "Change base world?", BaseWorldWarning(to), $"Switch to {BaseWorlds.Get(to).Name}", () => { SetBaseWorld(to); world.Select(world.GetItemIndex(to)); });
        };
        worldRow.AddChild(world);
        box.AddChild(worldRow);

        box.AddChild(Lbl("Ground"));
        var grounds = HBox(12);
        box.AddChild(grounds);
        var cards = new List<(PanelContainer, bool)>();
        void Select(bool flat)
        {
            foreach (var (c, f) in cards) c.ThemeTypeVariation = f == flat ? "CardSelected" : "Card";
            if (_project.Superflat == flat) return;
            ChangeGround(flat);
        }
        foreach (var (flat, name, note) in new[] { (false, "Dirt ground", "The 153.6 m dirt square"), (true, "Superflat", "Base floor, dirt only where placed") })
        {
            var card = new PanelContainer { ThemeTypeVariation = "Card", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Stop };
            var row = HBox(10);
            card.AddChild(row);
            row.AddChild(new GroundSwatch(flat) { CustomMinimumSize = new Vector2(96, 56), MouseFilter = Control.MouseFilterEnum.Ignore });
            var t = VBox(2);
            t.AddChild(Lbl(name));
            t.AddChild(Lbl(note, "Muted"));
            row.AddChild(t);
            bool f = flat;
            card.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Select(f); };
            cards.Add((card, flat));
            grounds.AddChild(card);
        }
        Select(_project.Superflat);

        box.AddChild(Gap(4));
        var buttons = HBox(10);
        buttons.AddChild(Spacer());
        buttons.AddChild(Btn("Done", CloseMapSettings, "AccentButton", 140));
        box.AddChild(buttons);
        _mapPanel.Visible = true;
    }

    void CloseMapSettings()
    {
        _mapPanel.Visible = false;
        _camera.InputEnabled = true;
    }
    MeshInstance3D _boundsFrame;
    MeshInstance3D NewBoundsFrame() => DirtAreas.BoundsFrame(_project.BaseWorld == 0 ? null : _landscape, _project.Superflat);
    /// <summary>The red and the yellow line on the ground of now.</summary>
    void ShowBounds() { _boundsFrame?.QueueFree(); AddChild(_boundsFrame = NewBoundsFrame()); }

    /// <summary>What a switch to another base world does to this map: objects, brush dirt and water keep their heights.</summary>
    string BaseWorldWarning(int to)
    {
        int objs = _objects.Objects.Count, brush = _dirt.Spheres.Count, areas = _dirt.Areas.Count;
        int water = WaterPieceCount;
        var parts = new List<string>();
        if (BaseWorlds.IsFlat(_project.BaseWorld) && BaseWorlds.IsFlat(to))
        {
            if (objs + brush + areas + water > 0) parts.Add("Everything you built moves up or down with the ground");
            objs = brush = areas = water = 0;
        }
        if (objs > 0) parts.Add($"{objs} object(s) keep their height: they may float or end up in a hill");
        if (brush > 0) parts.Add($"{brush} brush / blob dirt piece(s) keep their height");
        if (areas > 0) parts.Add($"{areas} dirt area(s) follow the new ground");
        if (water > 0) parts.Add($"{water} water piece(s) keep their height: fix their source and depth afterwards");
        return $"From {BaseWorlds.Get(_project.BaseWorld).Name} to {BaseWorlds.Get(to).Name}: the landscape under the map changes.\n\n"
             + (parts.Count == 0 ? "The map is empty: nothing else changes." : "• " + string.Join("\n• ", parts) + ".")
             + "\n\nYou can switch back afterwards.";
    }

    /// <summary>Dirt ground or Superflat. The ground is 14 cm lower on Superflat: everything goes down (or up) with the ground
    /// under it, water too where the ground under all of it moves by the same amount. One undo step (UX round 5).</summary>
    void ChangeGround(bool flat)
    {
        Remember();
        int kept = MoveWithGround(_dirt, _objects.Objects, _dirt.Spheres, _water.Bodies, () => { _project.Superflat = flat; _dirt.Superflat = flat; ShowBounds(); });
        _objects.SetSelection(_objects.Selected.Where(o => o is not TerrainProxy).ToList());   // the boxes of dirt and water are at the old height
        _objects.Rebuild(); _dirt.Rebuild(); _water.RebuildSoon();
        UpdateFlyFloor(); ObjectsChanged();
        _dirty = true; UpdateSavedLabel();
        ShowStatus($"Ground: {(flat ? "Superflat" : "Dirt ground")}. What stood on it moved with it."
            + (kept > 0 ? $" {kept} water area(s) on uneven ground kept their height: check them." : "") + " Ctrl+Z takes it back.");
    }

    /// <summary>`change` moves the ground (dirt layer or not): everything on it goes along. The number of waters that kept their
    /// height because the ground under them moves unevenly.</summary>
    /// <param name="evenOnly">Only when the ground moves by the same amount under all of it (else -1 and nothing moves).</param>
    public static int MoveWithGround(DirtAreas dirt, List<PlacedObject> objects, List<DirtAreas.Sphere> spheres, List<WaterLayer.Body> bodies, Action change, bool evenOnly = false)
    {
        double At(double x, double y) => dirt.GroundUu((int)Math.Floor(x / GameUnits.Voxel), (int)Math.Floor(y / GameUnits.Voxel));
        double[] Heights() => objects.Select(o => At(o.Position.X, o.Position.Y)).ToArray();
        double[] BallHeights() => spheres.Select(s => At(s.X * GameUnits.Voxel, s.Y * GameUnits.Voxel)).ToArray();
        double[][] PoolHeights() => bodies.Select(b => new[] { b.X0, (b.X0 + b.X1) / 2, b.X1 }.SelectMany(x => new[] { b.Y0, (b.Y0 + b.Y1) / 2, b.Y1 }.Select(y => dirt.GroundUu(x >> 1, y >> 1))).ToArray()).ToArray();
        var (objs, balls, pools) = (Heights(), BallHeights(), PoolHeights());
        change();
        var (objs2, balls2, pools2) = (Heights(), BallHeights(), PoolHeights());
        if (evenOnly)
        {
            var all = objs2.Zip(objs, (b, a) => b - a).Concat(balls2.Zip(balls, (b, a) => b - a)).Concat(pools2.SelectMany((p, i) => p.Zip(pools[i], (b, a) => b - a))).ToList();
            if (all.Count > 0 && all.Max() - all.Min() > 0.1) return -1;
        }
        for (int i = 0; i < objs.Length; i++) { var o = objects[i]; o.Position = o.Position with { Z = o.Position.Z + (float)(objs2[i] - objs[i]) }; }
        for (int i = 0; i < balls.Length; i++) spheres[i] = spheres[i] with { Z = spheres[i].Z + (balls2[i] - balls[i]) / GameUnits.Voxel };
        // a stroke crossing the change keeps its shape: all its points move like the first
        foreach (var g in Enumerable.Range(0, balls.Length).Where(i => spheres[i].Stroke > 0).GroupBy(i => spheres[i].Stroke))
        {
            double first = balls2[g.First()] - balls[g.First()];
            foreach (int i in g) spheres[i] = spheres[i] with { Z = spheres[i].Z + (first - (balls2[i] - balls[i])) / GameUnits.Voxel };
        }
        int kept = 0;
        foreach (var g in Enumerable.Range(0, bodies.Count).GroupBy(i => bodies[i].Group > 0 ? bodies[i].Group : -1 - i).ToList())
        {
            var moved = g.SelectMany(i => pools2[i].Zip(pools[i], (b, a) => b - a)).ToList();
            if (moved.Max() - moved.Min() > 0.1) { kept++; continue; }
            foreach (int i in g) bodies[i] = bodies[i] with { Level = bodies[i].Level + moved[0] };
        }
        return kept;
    }

    /// <summary>Switch the map's base world (feature 4.4): the landscape, border, dirt, water and the
    /// flying floor follow; objects, brush dirt and water keep their absolute heights; the user fixes water source and depth.</summary>
    void SetBaseWorld(int level)
    {
        if (_project.BaseWorld == level) return;
        Remember();
        // from flat to flat all of it goes along (Flat grass lies 46 cm over Blank: walls and floors hung in the air)
        bool flat = BaseWorlds.IsFlat(_project.BaseWorld) && BaseWorlds.IsFlat(level);
        if (flat) flat = MoveWithGround(_dirt, _objects.Objects, _dirt.Spheres, _water.Bodies, () => ShowBaseWorld(level), evenOnly: true) == 0;
        else ShowBaseWorld(level);
        if (flat)
        {
            _objects.SetSelection(_objects.Selected.Where(o => o is not TerrainProxy).ToList());
            _objects.Rebuild(); _dirt.Rebuild(); _water.RebuildSoon();
        }
        ObjectsChanged();
        _dirty = true; UpdateSavedLabel();
        int pieces = WaterPieceCount;
        if (flat) { ShowStatus($"Base world: {BaseWorlds.Get(level).Name}. What stood on the ground moved with it. Ctrl+Z takes it back."); return; }
        ShowStatus($"Base world: {BaseWorlds.Get(level).Name}. Objects, dirt and water kept their heights" + (pieces > 0 ? $"; check the {pieces} water piece(s) and fix their source and depth." : "."));
    }

    void ShowBaseWorld(int level)
    {
        _project.BaseWorld = level;
        _landscape.Load(level);
        ShowBounds();
        _dirt.ClearCache(); _dirt.Rebuild();
        _water.Rebuild();
        UpdateFlyFloor();
    }

    void UpdateFlyFloor()
    {
        if (_camera == null) return;
        _camera.FlyFloorY = _landscape.LowestZ is double z ? WorldCoords.FromUnreal(0, 0, (float)z).Y : null;
    }

    /// <summary>How many pieces of standing water there are (one fill is several rectangles of one group).</summary>
    int WaterPieceCount => _water.Bodies.Select(b => b.Group).Distinct().Count();
}
