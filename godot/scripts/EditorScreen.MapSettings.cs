using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>
/// Map settings (feedback round 1: split from the Esc menu): title, description, weather and ground (superflat). Opened by
/// the "Map settings" button in the top panel (hold Alt and click it) or from the Esc menu; Esc closes it.
/// </summary>
public partial class EditorScreen
{
    Control _mapPanel;
    Label _titleLabel;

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
        title.TextChanged += t => { if (t.Trim().Length == 0) return; _project.Title = t.Trim(); _titleLabel.Text = _project.Title; _dirty = true; UpdateSavedLabel(); };
        box.AddChild(title);
        if (!_project.IsTemporary) box.AddChild(Lbl($"The project folder stays projects/{_project.Name}.", "Muted"));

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

        box.AddChild(Lbl("Ground"));
        var grounds = HBox(12);
        box.AddChild(grounds);
        var cards = new System.Collections.Generic.List<(PanelContainer, bool)>();
        void Select(bool flat)
        {
            foreach (var (c, f) in cards) c.ThemeTypeVariation = f == flat ? "CardSelected" : "Card";
            if (_project.Superflat == flat) return;
            _project.Superflat = flat; _dirt.Superflat = flat; _dirt.Rebuild(); _water.Rebuild(); _dirty = true; UpdateSavedLabel();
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
}
