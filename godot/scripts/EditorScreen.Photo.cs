using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>Photo mode: fly to a view and take the map's picture.</summary>
public partial class EditorScreen
{
    void BuildPhotoMode()
    {
        _photo = Fill(new Control { Visible = false, Theme = UiTheme.Shared, MouseFilter = Control.MouseFilterEnum.Ignore });
        _ui.AddChild(_photo);
        var frame = new PhotoFrame { MouseFilter = Control.MouseFilterEnum.Ignore };
        _photo.AddChild(Fill(frame));
        var bar = new PanelContainer { ThemeTypeVariation = "Overlay" };
        bar.AnchorLeft = bar.AnchorRight = 0.5f;
        bar.AnchorTop = bar.AnchorBottom = 1;
        bar.GrowHorizontal = Control.GrowDirection.Both;
        bar.GrowVertical = Control.GrowDirection.Begin;
        bar.OffsetBottom = -18;
        var box = HBox(14);
        bar.AddChild(box);
        var hint = Lbl("Fly to the view you want:  mouse looks  ·  W A S D  ·  Space / Shift up and down", "Muted");
        hint.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        box.AddChild(hint);
        var cancel = Btn("Cancel  (Esc)", EndPhoto, null, 140);
        var take = Btn("Take picture  (Enter)", () => _ = TakePhoto(), "AccentButton", 200);
        cancel.FocusMode = take.FocusMode = Control.FocusModeEnum.None;   // Space and Enter belong to flying and the shot
        box.AddChild(cancel);
        box.AddChild(take);
        _photo.AddChild(bar);
    }

    void StartPhoto()
    {
        if (_project.IsTemporary) return;
        _finish.Visible = false;
        _escMenu.Visible = false;
        _hud.Visible = false;
        _photo.Visible = true;
        _camera.CullMask &= ~DirtAreas.EditorOnlyLayer;   // what the picture leaves out: goal boxes, beams, the border
        _camera.InputEnabled = true;
        // ready at once: no button keeps the keyboard, the mouse looks without a click first
        GetViewport().GuiReleaseFocus();
        _focusLost = false;
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    void EndPhoto()
    {
        _photo.Visible = false;
        _camera.CullMask |= DirtAreas.EditorOnlyLayer;
        _hud.Visible = true;
        _camera.StopLooking();
        _camera.InputEnabled = false;
        _finish.Visible = true;
    }

    async System.Threading.Tasks.Task TakePhoto()
    {
        var img = await Capture(new Vector2I(1920, 1080));
        SavePreview(img);
        EndPhoto();
    }
}
