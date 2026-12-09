using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Free camera: hold the right mouse button to look around, W/A/S/D to move, Q/E down/up, Shift faster,
/// mouse wheel changes the speed. Field of view is horizontal like Unreal's, so views match the game.
/// </summary>
public partial class FlyCamera : Camera3D
{
    [Export] public float Speed = 20f;          // metres per second
    [Export] public float Sensitivity = 0.003f; // radians per pixel

    float _yaw, _pitch;
    bool _looking;

    public override void _Ready()
    {
        KeepAspect = KeepAspectEnum.Width;
        Fov = 90;
        Far = 4000;
        Near = 0.1f;
    }

    /// <summary>Place the camera. yaw/pitch in radians (Godot yaw: 0 looks along -Z).</summary>
    public void Set(Vector3 position, float yaw, float pitch)
    {
        Position = position; _yaw = yaw; _pitch = pitch; Apply();
    }

    void Apply() => Rotation = new Vector3(_pitch, _yaw, 0);

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
            {
                _looking = mb.Pressed;
                Input.MouseMode = _looking ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) Speed *= 1.25f;
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) Speed /= 1.25f;
        }
        else if (e is InputEventMouseMotion mm && _looking)
        {
            _yaw -= mm.Relative.X * Sensitivity;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * Sensitivity, -1.55f, 1.55f);
            Apply();
        }
    }

    public override void _Process(double delta)
    {
        var dir = Vector3.Zero;
        if (Input.IsKeyPressed(Key.W)) dir -= Transform.Basis.Z;
        if (Input.IsKeyPressed(Key.S)) dir += Transform.Basis.Z;
        if (Input.IsKeyPressed(Key.A)) dir -= Transform.Basis.X;
        if (Input.IsKeyPressed(Key.D)) dir += Transform.Basis.X;
        if (Input.IsKeyPressed(Key.E)) dir += Vector3.Up;
        if (Input.IsKeyPressed(Key.Q)) dir -= Vector3.Up;
        if (dir == Vector3.Zero) return;
        float s = Speed * (Input.IsKeyPressed(Key.Shift) ? 4f : 1f);
        Position += dir.Normalized() * s * (float)delta;
    }
}
