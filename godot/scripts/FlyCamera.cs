using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Free camera. Default: the mouse is captured and always looks around (like Minecraft creative); the editor frees it
/// for menus and while Alt is held. Classic option (HoldToLook): look only while the right mouse button is held.
/// W/A/S/D move (key positions, so any layout works), Space/Shift up/down, Ctrl faster, mouse wheel changes the speed.
/// Field of view is horizontal like Unreal's, so views match the game.
/// </summary>
public partial class FlyCamera : Camera3D
{
    [Export] public float Speed = 20f;          // metres per second
    [Export] public float Sensitivity = 0.003f; // radians per pixel

    public bool InvertY;
    /// <summary>Classic mode: look only while the right mouse button is held.</summary>
    public bool HoldToLook;
    /// <summary>False while a menu is open: no looking or moving.</summary>
    public bool InputEnabled = true;
    float _yaw, _pitch;
    bool _rightHeld;

    public float Yaw => _yaw;
    public float Pitch => _pitch;

    public override void _Ready()
    {
        KeepAspect = KeepAspectEnum.Width;
        Far = 4000;
        Near = 0.1f;
    }

    /// <summary>Place the camera. yaw/pitch in radians (Godot yaw: 0 looks along -Z).</summary>
    public void Set(Vector3 position, float yaw, float pitch)
    {
        Position = position; _yaw = yaw; _pitch = pitch; Apply();
    }

    /// <summary>Stop looking around (a menu opened) and give the mouse back.</summary>
    public void StopLooking()
    {
        _rightHeld = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    void Apply() => Rotation = new Vector3(_pitch, _yaw, 0);

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputEnabled) return;
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right && HoldToLook)
            {
                _rightHeld = mb.Pressed;
                Input.MouseMode = _rightHeld ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) Speed *= 1.25f;
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) Speed /= 1.25f;
        }
        else if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured && (!HoldToLook || _rightHeld))
        {
            _yaw -= mm.Relative.X * Sensitivity;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * Sensitivity * (InvertY ? -1 : 1), -1.55f, 1.55f);
            Apply();
        }
    }

    public override void _Process(double delta)
    {
        if (!InputEnabled) return;
        // Ctrl = fly faster, like sprinting: only forward, up and down, so Ctrl+S/Z/D shortcuts never move the camera
        bool fast = Input.IsKeyPressed(Key.Ctrl);
        var dir = Vector3.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W)) dir -= Transform.Basis.Z;
        if (!fast && Input.IsPhysicalKeyPressed(Key.S)) dir += Transform.Basis.Z;
        if (!fast && Input.IsPhysicalKeyPressed(Key.A)) dir -= Transform.Basis.X;
        if (!fast && Input.IsPhysicalKeyPressed(Key.D)) dir += Transform.Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.Space)) dir += Vector3.Up;
        if (Input.IsPhysicalKeyPressed(Key.Shift)) dir -= Vector3.Up;
        if (dir == Vector3.Zero) return;
        float s = Speed * (fast ? 4f : 1f);
        Position += dir.Normalized() * s * (float)delta;
    }
}
