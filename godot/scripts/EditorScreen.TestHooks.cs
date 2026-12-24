using Godot;

namespace DrainSimMapEditor;

/// <summary>The few places where a self-test (SelfTests/) stands in for the user's hands: all in one object, null /
/// false in normal use.</summary>
public partial class EditorScreen
{
    sealed class TestHooks
    {
        /// <summary>The left mouse button counts as held (true) or let go (false); null: the real button.</summary>
        public bool? LeftHeld;
        /// <summary>Alt held while placing (Snap the other way round).</summary>
        public bool? FreeHeld;
        /// <summary>The brush size key (+ / -) counts as held; null: the real key.</summary>
        public bool? SizeHeld;
        /// <summary>Zoop starts at once, without the hold time.</summary>
        public bool? ZoopNow;
        /// <summary>The Pool preview runs on the main thread and is ready at once (no background job).</summary>
        public bool PreviewSync;
        /// <summary>This text under the crosshair, whatever the tool says.</summary>
        public string Hint;
    }
    readonly TestHooks _test = new();

    /// <summary>The left mouse button is held (or a test says so).</summary>
    bool LeftHeld() => _test.LeftHeld ?? Input.IsMouseButtonPressed(MouseButton.Left);
}
