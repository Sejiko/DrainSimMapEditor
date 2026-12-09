using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Free camera. Default: the mouse is captured and always looks around (like Minecraft creative); the editor frees it
/// for menus and while Alt is held. Classic option (HoldToLook): look only while the right mouse button is held.
/// W/A/S/D move (key positions, so any layout works), Space/Shift up/down, Ctrl faster (walking: Space jumps, Shift runs), mouse wheel changes the speed.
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
    /// <summary>False while a tool uses the mouse wheel.</summary>
    public bool WheelChangesSpeed = true;
    /// <summary>Walk mode (double-tap Space): gravity and a player-sized body, to check jumps and gaps.</summary>
    public bool Walking { get; private set; }
    public System.Action WalkingChanged;
    CharacterBody3D _body;
    ulong _lastSpace;
    Vector3 _walkStart;
    bool _spaceHeld;
    // Unreal's default character (capsule radius 0.42 m, 1.92 m tall, eyes 1.6 m above the feet, gravity 9.8 m/s2).
    // Jump measured in game (product owner, 2026-12-10): a 0.75 m block can be jumped onto, 1.0 m not -> 0.85 m.
    // Higher ledges (tested up to 1.5 m) are climbed: Space in front of a ledge up to ClimbMax pulls the player up.
    const float Radius = 0.42f, Height = 1.92f, EyeAboveCentre = 0.64f, WalkSpeed = 4.5f, RunSpeed = 7.5f, Gravity = 9.8f;
    const float JumpHeight = 0.85f, ClimbMax = 1.6f;
    static readonly float JumpSpeed = Mathf.Sqrt(2 * Gravity * JumpHeight);
    float _yaw, _pitch;
    bool _rightHeld;

    public float Yaw => _yaw;
    public float Pitch => _pitch;

    public override void _Ready()
    {
        Far = 4000;
        Near = 0.1f;
    }

    /// <summary>
    /// Field of view like the game's: the value is horizontal for a 16:9 screen, and the vertical angle stays fixed on other
    /// screen shapes (Unreal's default), so an ultrawide screen shows more to the sides, as in DrainSim.
    /// </summary>
    public static void ApplyGameFov(Camera3D cam, float fov16x9)
    {
        cam.KeepAspect = KeepAspectEnum.Height;
        cam.Fov = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(fov16x9) / 2) * 9f / 16f));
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
            else if (mb.Pressed && WheelChangesSpeed && mb.ButtonIndex == MouseButton.WheelUp) Speed *= 1.25f;
            else if (mb.Pressed && WheelChangesSpeed && mb.ButtonIndex == MouseButton.WheelDown) Speed /= 1.25f;
        }
        else if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Space })
        {
            ulong now = Time.GetTicksMsec();
            if (now - _lastSpace < 300) { SetWalking(!Walking); _lastSpace = 0; }
            else _lastSpace = now;
        }
        else if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured && (!HoldToLook || _rightHeld))
        {
            _yaw -= mm.Relative.X * Sensitivity;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * Sensitivity * (InvertY ? -1 : 1), -1.55f, 1.55f);
            Apply();
        }
    }

    public void SetWalking(bool on)
    {
        if (on == Walking) return;
        Walking = on;
        if (on)
        {
            _body = new CharacterBody3D { Name = "Walker", CollisionLayer = 0, CollisionMask = 1u | (1u << 1), FloorSnapLength = 0.3f };
            _body.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = Radius, Height = Height } });
            GetParent().AddChild(_body);
            _body.GlobalPosition = GlobalPosition - new Vector3(0, EyeAboveCentre, 0);
            _walkStart = _body.GlobalPosition;
        }
        else { _body?.QueueFree(); _body = null; }
        WalkingChanged?.Invoke();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Walking || _body == null) return;
        float dt = (float)delta;
        var v = _body.Velocity;
        var dir = Vector3.Zero;
        if (InputEnabled)
        {
            var fwd = new Vector3(-Mathf.Sin(_yaw), 0, -Mathf.Cos(_yaw));
            var right = new Vector3(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
            if (Input.IsPhysicalKeyPressed(Key.W)) dir += fwd;
            if (Input.IsPhysicalKeyPressed(Key.S)) dir -= fwd;
            if (Input.IsPhysicalKeyPressed(Key.A)) dir -= right;
            if (Input.IsPhysicalKeyPressed(Key.D)) dir += right;
            bool space = Input.IsPhysicalKeyPressed(Key.Space);
            if (space && !_spaceHeld && (_body.IsOnFloor() || _body.IsOnWall()))   // once per key press
            {
                _spaceHeld = true;
                if (TryClimb(fwd)) return;
                if (_body.IsOnFloor()) v.Y = JumpSpeed;
            }
            if (!space) _spaceHeld = false;
        }
        float speed = Input.IsKeyPressed(Key.Shift) ? RunSpeed : WalkSpeed;   // walking: Shift runs
        dir = dir.Normalized() * speed;
        v.X = dir.X; v.Z = dir.Z;
        v.Y -= Gravity * dt;
        _body.Velocity = v;
        _body.MoveAndSlide();
        if (_body.GlobalPosition.Y < -200) { _body.GlobalPosition = _walkStart; _body.Velocity = Vector3.Zero; }
        GlobalPosition = _body.GlobalPosition + new Vector3(0, EyeAboveCentre, 0);
    }

    /// <summary>Climb (like the game): a wall right in front whose top is at most ClimbMax above the feet and with room on top.</summary>
    bool TryClimb(Vector3 fwd)
    {
        var space = _body.GetWorld3D().DirectSpaceState;
        var feet = _body.GlobalPosition - new Vector3(0, Height / 2, 0);
        var chest = feet + new Vector3(0, 0.5f, 0);
        var wall = space.IntersectRay(PhysicsRayQueryParameters3D.Create(chest, chest + fwd * 0.9f, _body.CollisionMask, new Godot.Collections.Array<Rid> { _body.GetRid() }));
        if (wall.Count == 0) return false;
        var probe = feet + fwd * (0.9f + Radius) + new Vector3(0, ClimbMax + 0.05f, 0);
        var top = space.IntersectRay(PhysicsRayQueryParameters3D.Create(probe, probe + Vector3.Down * (ClimbMax + 0.1f), _body.CollisionMask));
        if (top.Count == 0) return false;
        float h = top["position"].AsVector3().Y - feet.Y;
        if (h < 0.3f || h > ClimbMax) return false;
        _body.GlobalPosition = top["position"].AsVector3() + new Vector3(0, Height / 2 + 0.02f, 0);
        _body.Velocity = Vector3.Zero;
        GlobalPosition = _body.GlobalPosition + new Vector3(0, EyeAboveCentre, 0);
        return true;
    }

    public override void _Process(double delta)
    {
        if (!InputEnabled || Walking) return;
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
