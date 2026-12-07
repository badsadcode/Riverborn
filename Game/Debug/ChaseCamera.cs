using Godot;

namespace Riverborn.Debug;

/// <summary>
/// Third-person camera around a target. In the canoe it follows the heading with a little lag and drifts back behind
/// after the player looks around (<see cref="FollowHeading"/>); on foot it orbits freely with the mouse.
/// Mouse moves orbit while captured; the wheel zooms. <see cref="Shake"/> rattles it (a falling tree).
/// Heading convention: the target looks along (sin yaw, cos yaw), Godot's rotation.y.
/// </summary>
public partial class ChaseCamera : Camera3D
{
    public Node3D? Target;
    public float Distance = 7.5f, Height = 2.6f, LookHeight = 1.0f;
    public float OrbitYaw, OrbitPitch = -0.22f;
    public bool FollowHeading = true;
    /// <summary>Keep the orbit offset (captures).</summary>
    public bool HoldOrbit;
    /// <summary>Shake strength, decays by itself.</summary>
    public float Shake;
    private float _yaw;
    private double _sinceOrbit = 10;
    private readonly RandomNumberGenerator _rng = new();

    public override void _Ready() { Far = 6000; Near = 0.08f; Fov = 62; }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            OrbitYaw -= m.Relative.X * 0.004f;
            OrbitPitch = Mathf.Clamp(OrbitPitch - m.Relative.Y * 0.003f, -1.2f, 0.25f);
            _sinceOrbit = 0;
        }
        else if (e is InputEventMouseButton { Pressed: true } b)
        {
            if (b.ButtonIndex == MouseButton.WheelUp) Distance = Mathf.Max(2.0f, Distance * 0.9f);
            if (b.ButtonIndex == MouseButton.WheelDown) Distance = Mathf.Min(120f, Distance * 1.1f);
        }
    }

    public override void _Process(double delta)
    {
        if (Target == null) return;
        float dt = (float)delta;
        _sinceOrbit += delta;
        if (FollowHeading)
        {
            if (_sinceOrbit > 3 && !HoldOrbit) OrbitYaw = Mathf.LerpAngle(OrbitYaw, 0, Mathf.Clamp(dt * 0.8f, 0, 1));
            _yaw = Mathf.LerpAngle(_yaw, Target.GlobalRotation.Y, Mathf.Clamp(dt * 2.5f, 0, 1));
        }
        float yaw = _yaw + OrbitYaw;
        var look = Target.GlobalPosition + new Vector3(0, LookHeight, 0);
        var back = new Vector3(-Mathf.Sin(yaw), 0, -Mathf.Cos(yaw));
        var dir = (back * Mathf.Cos(OrbitPitch) + Vector3.Up * -Mathf.Sin(OrbitPitch)).Normalized();
        GlobalPosition = look + dir * Distance + Vector3.Up * (Height - 1.0f) * (Distance / 7.5f) * 0.3f;
        LookAt(look, Vector3.Up);
        if (Shake > 0.001f)
        {
            GlobalPosition += new Vector3(_rng.RandfRange(-1, 1), _rng.RandfRange(-1, 1), _rng.RandfRange(-1, 1)) * Shake * 0.15f;
            Shake *= Mathf.Exp(-dt * 3);
        }
    }

    /// <summary>Jump straight to the resting position (no lag), e.g. after a teleport.</summary>
    public void Snap() { if (Target != null) _yaw = Target.GlobalRotation.Y; }

    /// <summary>Look along a heading (free orbit on foot).</summary>
    public void SetYaw(float yaw) { _yaw = yaw; OrbitYaw = 0; }
}
