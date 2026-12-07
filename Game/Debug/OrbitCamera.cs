using Godot;

namespace Riverborn.Debug;

/// <summary>Third-person orbit camera around a target: right mouse drag to orbit, wheel to zoom.</summary>
public partial class OrbitCamera : Camera3D
{
    public Node3D? Target;
    public Vector3 TargetOffset = new(0, 0.7f, 0);
    public float Distance = 3.2f;
    public float Yaw = Mathf.DegToRad(155f); // in front of Kito (he faces -Z), a little to his left
    public float Pitch = Mathf.DegToRad(-8f);

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && Input.IsMouseButtonPressed(MouseButton.Right))
        {
            Yaw -= m.Relative.X * 0.005f;
            Pitch = Mathf.Clamp(Pitch - m.Relative.Y * 0.005f, -1.3f, 0.4f);
        }
        else if (e is InputEventMouseButton b && b.Pressed)
        {
            if (b.ButtonIndex == MouseButton.WheelUp) Distance = Mathf.Max(1.2f, Distance * 0.9f);
            if (b.ButtonIndex == MouseButton.WheelDown) Distance = Mathf.Min(40f, Distance * 1.1f);
        }
    }

    public override void _Process(double delta)
    {
        var center = (Target?.GlobalPosition ?? Vector3.Zero) + TargetOffset;
        var dir = new Basis(Vector3.Up, Yaw) * new Basis(Vector3.Right, Pitch) * Vector3.Back;
        GlobalPosition = center + dir * Distance;
        LookAt(center, Vector3.Up);
    }
}
