using DrainSimMapEditor.Ui;
using Godot;

namespace DrainSimMapEditor;

public partial class EditorScreen
{
    /// <summary>Drag a field's label left / right to change its value, like other editors (one step per 4 pixels; Shift
    /// for fine steps). Two small arrows beside the name show it, brighter under the cursor. At the edge of the screen the
    /// number keeps running while the button is held.</summary>
    static void DragToChange(Label label, SpinBox spin)
    {
        label.MouseFilter = Control.MouseFilterEnum.Stop;
        label.MouseDefaultCursorShape = Control.CursorShape.Hsize;
        label.TooltipText = (string.IsNullOrEmpty(label.TooltipText) ? "" : label.TooltipText + "\n") + "Drag left / right to change (Shift: fine)";
        bool dragging = false, hover = false; float acc = 0;
        void Step(float by)
        {
            acc += by;
            int steps = (int)acc;
            if (steps == 0 || !spin.Editable) return;
            _onbSawNumber = true;
            acc -= steps; spin.Value += steps * (spin.CustomArrowStep > 0 ? spin.CustomArrowStep : spin.Step);
        }
        var edge = new Timer { WaitTime = 0.05, OneShot = false };
        label.AddChild(edge);
        edge.Timeout += () =>
        {
            if (!dragging) return;
            float x = label.GetViewport().GetMousePosition().X + (label.GetWindow() is { } w && w != label.GetTree().Root ? w.Position.X : 0), wide = label.GetTree().Root.GetVisibleRect().Size.X;
            if (x <= 3) Step(-1); else if (x >= wide - 4) Step(1);
        };
        label.MouseEntered += () => { hover = true; label.QueueRedraw(); };
        label.MouseExited += () => { hover = false; label.QueueRedraw(); };
        label.Draw += () =>
        {   // left of a right-aligned name, else at the label's right end
            bool right = label.HorizontalAlignment == HorizontalAlignment.Right;
            var col = UiTheme.Accent with { A = dragging || hover ? 1f : 0.5f };
            float x = right ? 5 : label.Size.X - 12, y = label.Size.Y / 2;
            foreach (int d in new[] { -1, 1 })
                label.DrawColoredPolygon(new[] { new Vector2(x + d * 6, y), new Vector2(x + d * 1.5f, y - 4), new Vector2(x + d * 1.5f, y + 4) }, col);
        };
        label.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                dragging = mb.Pressed; acc = 0; if (dragging) edge.Start(); else edge.Stop();
                label.QueueRedraw(); label.AcceptEvent();
            }
            else if (e is InputEventMouseMotion mm && dragging) { Step(mm.Relative.X / (Keys.Held(Act.Fine, mm.ShiftPressed) ? 40f : 4f)); label.AcceptEvent(); }
        };
    }
}
