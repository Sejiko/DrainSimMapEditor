using Godot;

namespace DrainSimMapEditor;

/// <summary>
/// Free camera: the mouse is captured and always looks around (like Minecraft creative); the editor frees it for menus.
/// W/A/S/D move (key positions), level by default (FlyAlongView: along the view); Space up, Shift down. Flying starts at
/// MinSpeed and speeds up to MaxSpeed over RampSeconds while a move key stays held. Ctrl held stops moving (shortcuts).
/// Walking: Space jumps, Shift runs. F: walk / fly.
/// Field of view is horizontal like Unreal's, so views match the game.
/// </summary>
public partial class FlyCamera : Camera3D
{
    /// <summary>Fly speed (m/s) when a move key is first pressed, and the most it ramps up to.</summary>
    public float MinSpeed = 5f, MaxSpeed = 40f;
    public float RampSeconds = 3.5f;   // a bit longer: the top speed is not reached by accident
    float _moveTime;
    /// <summary>The current fly speed (m/s), for tests and the HUD.</summary>
    public float Speed => MinSpeed + (MaxSpeed - MinSpeed) * Mathf.SmoothStep(0f, 1f, RampSeconds <= 0 ? 1f : Mathf.Clamp(_moveTime / RampSeconds, 0f, 1f));
    [Export] public float Sensitivity = 0.003f; // radians per pixel

    public bool InvertY;
    /// <summary>W/S follow the view up and down (classic fly). Off: level flying, like creative mode.</summary>
    public bool FlyAlongView;
    ulong _ignoreMotionUntil;
    Input.MouseModeEnum _lastMode;
    /// <summary>False while a menu is open: no looking or moving.</summary>
    public bool InputEnabled = true;

    /// <summary>No movement keys: a text field has the keyboard, or a dialog is open (the E settings are a window of their
    /// own; Shift for a capital letter flew the camera down there, and the PO wants no flying while E is open at all).</summary>
    bool Typing()
    {
        static bool IsText(Control c) => c is LineEdit or TextEdit or SpinBox;
        if (IsText(GetViewport().GuiGetFocusOwner())) return true;
        foreach (var w in GetViewport().GetEmbeddedSubwindows())
            if (w.Visible) return true;
        return false;
    }
    /// <summary>Walk mode (F): gravity and a player-sized body, to check jumps and gaps.</summary>
    public bool Walking { get; private set; }
    public System.Action WalkingChanged;
    CharacterBody3D _body;
    Vector3 _walkStart;
    bool _spaceHeld;
    // Unreal's default character (capsule radius 0.42 m, 1.92 m tall, eyes 1.6 m above the feet, gravity 9.8 m/s2).
    // Jump measured in game: a 0.75 m block can be jumped onto, 1.0 m not -> 0.85 m.
    // Higher ledges (tested up to 1.5 m) are climbed: Space in front of a ledge up to ClimbMax pulls the player up.
    const float Radius = 0.42f, Height = 1.92f, EyeAboveCentre = 0.64f, WalkSpeed = 4.5f, RunSpeed = 7.5f, Gravity = 9.8f;
    const float JumpHeight = 0.85f, ClimbMax = 1.6f;
    static readonly float JumpSpeed = Mathf.Sqrt(2 * Gravity * JumpHeight);
    float _yaw, _pitch;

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

    /// <summary>Turn the view to look at a point (Godot coordinates), keeping the position.</summary>
    public void LookTowards(Vector3 target)
    {
        var d = (target - GlobalPosition).Normalized();
        if (d.LengthSquared() < 1e-6f) return;
        _yaw = Mathf.Atan2(-d.X, -d.Z);
        _pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(d.Y, -1, 1)), -1.55f, 1.55f);
        Apply();
    }

    /// <summary>Stop looking around (a menu opened) and give the mouse back.</summary>
    public void StopLooking()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    void Apply() => Rotation = new Vector3(_pitch, _yaw, 0);

    public override void _UnhandledInput(InputEvent e) => TakeInput(Keys.In(e, Typing()));
    /// <summary>An event with the default keys (Keys.In).</summary>
    public void TakeInput(InputEvent e)
    {
        if (!InputEnabled) return;
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F, CtrlPressed: false, AltPressed: false })
            SetWalking(!Walking);
        else if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured
                 && Time.GetTicksMsec() >= _ignoreMotionUntil)   // the first motion after (re)capturing jumps: skip it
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
            _body = new CharacterBody3D { Name = "Walker", CollisionLayer = 0, CollisionMask = 1u | Objects.ObjectLayer.WalkLayer, FloorSnapLength = 0.3f };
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
        if (InputEnabled && !Typing())
        {
            var fwd = new Vector3(-Mathf.Sin(_yaw), 0, -Mathf.Cos(_yaw));
            var right = new Vector3(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
            if (Keys.Held(Act.Forward)) dir += fwd;
            if (Keys.Held(Act.Back)) dir -= fwd;
            if (Keys.Held(Act.Left)) dir -= right;
            if (Keys.Held(Act.Right)) dir += right;
            bool space = Keys.Held(Act.Up);
            if (space && !_spaceHeld && (_body.IsOnFloor() || _body.IsOnWall()))   // once per key press
            {
                _spaceHeld = true;
                if (TryClimb(fwd)) return;
                if (_body.IsOnFloor()) v.Y = JumpSpeed;
            }
            if (!space) _spaceHeld = false;
        }
        float speed = Keys.Held(Act.Down) ? RunSpeed : WalkSpeed;   // walking: Shift runs
        dir = dir.Normalized() * speed;
        v.X = dir.X; v.Z = dir.Z;
        v.Y -= Gravity * dt;
        _body.Velocity = v;
        StepUp(dir * dt);
        _body.MoveAndSlide();
        _eyeLag *= Mathf.Exp(-14 * dt);
        if (_body.GlobalPosition.Y < -200) { _body.GlobalPosition = _walkStart; _body.Velocity = Vector3.Zero; }
        GlobalPosition = _body.GlobalPosition + new Vector3(0, EyeAboveCentre, 0) + _eyeLag;
    }

    const float StepMax = 0.45f;   // Unreal's character walks up edges this high without a jump
    Vector3 _eyeLag;               // the eyes follow a step softly

    /// <summary>Walking against a low edge (a floor piece, the foot of a ramp, a kerb) steps onto it.</summary>
    void StepUp(Vector3 move)
    {
        if (move == Vector3.Zero || !_body.IsOnFloor()) return;
        var hit = new KinematicCollision3D(); var at = _body.GlobalTransform;
        if (!_body.TestMove(at, move, hit) || hit.GetNormal().Y > 0.7f) return;   // free, or a slope it walks up by itself
        var fwd = move.Normalized(); var feet = at.Origin - new Vector3(0, Height / 2, 0);
        var over = feet + fwd * (Radius + 0.1f) + new Vector3(0, StepMax + 0.05f, 0);
        using var q = PhysicsRayQueryParameters3D.Create(over, over + Vector3.Down * (StepMax + 0.05f), _body.CollisionMask, new Godot.Collections.Array<Rid> { _body.GetRid() });
        var top = _body.GetWorld3D().DirectSpaceState.IntersectRay(q);
        if (top.Count == 0 || top["normal"].AsVector3().Y < 0.7f) return;
        float h = top["position"].AsVector3().Y - feet.Y;
        if (h < 0.02f || h > StepMax) return;
        var up = new Vector3(0, h + 0.02f, 0); var on = fwd * 0.17f;   // far enough in that the round foot rests on the edge
        if (_body.TestMove(at, up) || _body.TestMove(at.Translated(up), on)) return;
        _body.GlobalPosition += up + on; _eyeLag -= up + on;
    }

    /// <summary>Flying never goes below the ground (dirt or landscape, layer 1): the eye stays at least FloorClearance above
    /// it. No auto landing any more: the camera keeps flying; walking is switched on by hand.</summary>
    public const float FloorClearance = 0.5f;
    public Vector3 TestKeepAbove(Vector3 target) => KeepAboveGround(target);

    /// <summary>On a landscape map: flying goes through hills and stops only at the map's lowest point
    /// (Godot Y); null: stay above the ground under the camera.</summary>
    public float? FlyFloorY;

    Vector3 KeepAboveGround(Vector3 target)
    {
        if (FlyFloorY is float ff) return target.Y < ff + FloorClearance ? target with { Y = ff + FloorClearance } : target;
        var space = GetWorld3D().DirectSpaceState;
        using var hq = PhysicsRayQueryParameters3D.Create(target + Vector3.Up * 3, target - Vector3.Up * 50, 1u);   // disposed: undisposed queries crashed the exit
        var hit = space.IntersectRay(hq);
        if (hit.Count == 0) return target;
        float floor = hit["position"].AsVector3().Y + FloorClearance;
        return target.Y < floor ? target with { Y = floor } : target;
    }

    /// <summary>Climb (like the game): a wall right in front whose top is at most ClimbMax above the feet and with room on top.</summary>
    bool TryClimb(Vector3 fwd)
    {
        var space = _body.GetWorld3D().DirectSpaceState;
        var feet = _body.GlobalPosition - new Vector3(0, Height / 2, 0);
        var chest = feet + new Vector3(0, 0.5f, 0);
        using var wq = PhysicsRayQueryParameters3D.Create(chest, chest + fwd * 0.9f, _body.CollisionMask, new Godot.Collections.Array<Rid> { _body.GetRid() });
        var wall = space.IntersectRay(wq);
        if (wall.Count == 0) return false;
        var probe = feet + fwd * (0.9f + Radius) + new Vector3(0, ClimbMax + 0.05f, 0);
        using var tq = PhysicsRayQueryParameters3D.Create(probe, probe + Vector3.Down * (ClimbMax + 0.1f), _body.CollisionMask);
        var top = space.IntersectRay(tq);
        if (top.Count == 0) return false;
        float h = top["position"].AsVector3().Y - feet.Y;
        if (h < 0.3f || h > ClimbMax) return false;
        _body.GlobalPosition = top["position"].AsVector3() + new Vector3(0, Height / 2 + 0.02f, 0);
        _body.Velocity = Vector3.Zero;
        GlobalPosition = _body.GlobalPosition + new Vector3(0, EyeAboveCentre, 0);
        return true;
    }

    /// <summary>A self-test: flies although another window has the keyboard.</summary>
    public bool AnyFocus;

    public override void _Process(double delta)
    {
        var mode = Input.MouseMode;
        if (mode != _lastMode && mode == Input.MouseModeEnum.Captured) _ignoreMotionUntil = Time.GetTicksMsec() + 120;
        _lastMode = mode;
        if (!InputEnabled || Walking || !(AnyFocus || DisplayServer.WindowIsFocused())) { _moveTime = 0; return; }
        // typing in a text field (hint text, goal name): the letters must not fly the camera
        if (Typing()) { _moveTime = 0; return; }
        // Ctrl held: shortcuts (Ctrl+S/Z/Y/D), never movement
        if (Keys.ShortcutHeld) { _moveTime = 0; return; }
        var dir = Vector3.Zero;
        var back = FlyAlongView ? Transform.Basis.Z : new Vector3(Mathf.Sin(_yaw), 0, Mathf.Cos(_yaw));
        var right = FlyAlongView ? Transform.Basis.X : new Vector3(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
        if (Keys.Held(Act.Forward)) dir -= back;
        if (Keys.Held(Act.Back)) dir += back;
        if (Keys.Held(Act.Left)) dir -= right;
        if (Keys.Held(Act.Right)) dir += right;
        if (Keys.Held(Act.Up)) dir += Vector3.Up;
        if (Keys.Held(Act.Down)) dir -= Vector3.Up;
        if (dir == Vector3.Zero) { _moveTime = 0; return; }
        _moveTime += (float)delta;   // speeds up while a move key stays held
        var step = dir.Normalized() * Speed * (float)delta;
        Position = KeepAboveGround(Position + step);
    }
}
