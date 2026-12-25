using System.IO;
using DrainSimMapEditor.Ui;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor;

/// <summary>The map's picture in the Publish window.</summary>
public partial class EditorScreen
{
    void UpdatePicture()
    {
        if (_finishPicture == null) return;   // the dialog was not built yet
        bool has = _project.HasPreview;
        if (has)
        {
            _finishPicture.Texture = LoadImage(_project.PreviewPath);
            if (_project.Badge && _finishPicture.Texture != null) _ = ShowBadgeOnPicture(_finishPicture, Image.LoadFromFile(_project.PreviewPath));
        }
        else _ = ShowViewAsPicture();
        _finishPictureNote.Text = has
            ? "The level's thumbnail in DrainSim."
            : "None chosen: your current view is used (images are cropped to 16:9).";
        _removePicture.Visible = has;
    }

    /// <summary>No picture chosen: the view the export takes then (the box showed the last save's, UX round 5).</summary>
    async System.Threading.Tasks.Task ShowViewAsPicture()
    {
        var target = _finishPicture;
        var img = await Capture(new Vector2I(960, 540));
        if (img == null || img.IsEmpty() || !IsInstanceValid(target) || target != _finishPicture || _project.HasPreview) return;
        target.Texture = ImageTexture.CreateFromImage(img);
        if (_project.Badge) await ShowBadgeOnPicture(target, img);
    }

    /// <summary>Show the picture as it will be exported: with the badge stamped in.</summary>
    async System.Threading.Tasks.Task ShowBadgeOnPicture(TextureRect target, Image img)
    {
        var badge = await Badge.Render(this);
        if (img == null || img.IsEmpty() || !IsInstanceValid(target)) return;
        target.Texture = ImageTexture.CreateFromImage(Badge.Stamp(img, badge));
    }

    Control _zoomed;
    /// <summary>The preview picture large, over everything; a click or Esc closes it.</summary>
    void ZoomPicture()
    {
        if (_finishPicture?.Texture == null) return;
        var over = _zoomed = Fill(new Control { MouseFilter = Control.MouseFilterEnum.Stop });
        over.AddChild(Fill(new ColorRect { Color = new Color(0, 0, 0, 0.85f), MouseFilter = Control.MouseFilterEnum.Ignore }));
        var pic = Fill(new TextureRect
        {
            Texture = _finishPicture.Texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        pic.OffsetLeft = pic.OffsetTop = 40; pic.OffsetRight = pic.OffsetBottom = -40;
        over.AddChild(pic);
        over.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true }) over.QueueFree();   // (Esc: HandleFinishKeys)
        };
        over.FocusMode = Control.FocusModeEnum.All;
        _finish.AddChild(over);
        over.GrabFocus();
    }

    void RemovePicture()
    {
        if (_project.HasPreview) File.Delete(_project.PreviewPath);
        UpdatePicture();
        RefreshChecks();
    }

    void PickPictureFile()
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = "Preview picture",
            Filters = new[] { "*.png, *.jpg, *.jpeg, *.webp ; Images" },
            UseNativeDialog = true,
            Size = new Vector2I(900, 600),
        };
        d.FileSelected += path =>
        {
            d.QueueFree();
            var img = Image.LoadFromFile(path);
            if (img == null || img.IsEmpty()) { Info(_finish, "Preview picture", "This file could not be read as an image."); return; }
            SavePreview(img);
        };
        d.Canceled += () => d.QueueFree();
        _finish.AddChild(d);
        d.PopupCentered();
    }

    /// <summary>Crop to 16:9 (centre), scale to 1920 x 1080 and store as the level's preview.jpg.</summary>
    void SavePreview(Image img)
    {
        img.Convert(Image.Format.Rgb8);
        int w = img.GetWidth(), h = img.GetHeight();
        int cw = w, ch = w * 9 / 16;
        if (ch > h) { ch = h; cw = h * 16 / 9; }
        var cropped = img.GetRegion(new Rect2I((w - cw) / 2, (h - ch) / 2, cw, ch));
        cropped.Resize(1920, 1080, Image.Interpolation.Lanczos);
        cropped.SaveJpg(_project.PreviewPath, 0.9f);
        UpdatePicture();
        RefreshChecks();
    }
}
