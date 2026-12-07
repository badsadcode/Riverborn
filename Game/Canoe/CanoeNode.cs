using System;
using Godot;
using Riverborn.Core;
using Riverborn.Player;
using Riverborn.World;

namespace Riverborn.Canoe;

/// <summary>
/// The dugout on the river: steps <see cref="CanoeSim"/> at the physics rate, rides the shader's waves, and seats Kito
/// with a paddle that follows each stroke (catch, pull, recovery).
/// Canoe local space: bow +Z, up +Y, the paddler's LEFT is +X (Godot: rotation.y = ψ points +Z along the heading).
/// Input: A / D or left / right mouse = stroke on that side (hold to sweep), S back stroke, Q pole, E hold the bank.
/// </summary>
public partial class CanoeNode : Node3D
{
    public RiverWorld World = null!;
    public CanoeSim Sim = null!;
    /// <summary>Set by tests and captures: no player input.</summary>
    public bool Autopilot;
    public event Action<CanoeEvent>? Event;

    private Node3D _hull = null!, _paddle = null!;
    private KitoModel _kito = null!;
    private PaddlerIK? _ik;
    private float _clock;
    private PaddleSide _restSide = PaddleSide.Right;

    public override void _Ready()
    {
        _hull = new Node3D { Name = "Hull" };
        AddChild(_hull);
        _hull.AddChild(new MeshInstance3D { Name = "Dugout", Mesh = DugoutMesh(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.24f, 0.15f), Roughness = 0.8f, CullMode = BaseMaterial3D.CullModeEnum.Disabled } });

        _kito = new KitoModel { Name = "Kito", FacePlusZ = true, StartClip = "SitGround", Position = new Vector3(0, -0.16f, -0.55f) };
        _hull.AddChild(_kito);
        _kito.Ready += () =>
        {
            if (_kito.Skeleton == null) return;
            _ik = new PaddlerIK { Name = "PaddlerIK" };
            _kito.Skeleton.AddChild(_ik);
        };

        _paddle = new Node3D { Name = "Paddle" };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.40f, 0.24f), Roughness = 0.7f };
        // Paddle space: shaft along +Y from the blade's centre (origin) to the grip at +1.35 m.
        _paddle.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.022f, Height = 1.2f, Material = wood, RadialSegments = 6 }, Position = new Vector3(0, 0.75f, 0) });
        _paddle.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.11f, Height = 0.5f, Material = wood, RadialSegments = 8, Rings = 4 }, Scale = new Vector3(1, 1, 0.18f) });
        _hull.AddChild(_paddle);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Autopilot || Sim == null) return;
        if (e is InputEventKey { Echo: false } k)
        {
            var key = k.PhysicalKeycode;
            if (!k.Pressed)
            {
                if (key == Key.A) Sim.Release(PaddleSide.Left);
                if (key == Key.D) Sim.Release(PaddleSide.Right);
                return;
            }
            switch (key)
            {
                case Key.A: Sim.Paddle(PaddleSide.Left); break;
                case Key.D: Sim.Paddle(PaddleSide.Right); break;
                case Key.S: Sim.BackPaddle(); break;
                case Key.Q: Sim.Pole(World.Env); break;
                case Key.E: Sim.ToggleHold(World.Env); break;
            }
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            var side = b.ButtonIndex == MouseButton.Left ? PaddleSide.Left : PaddleSide.Right;
            if (b.Pressed) Sim.Paddle(side); else Sim.Release(side);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Sim == null) return;
        Sim.Step((float)delta, World.Env);
        foreach (var ev in Sim.DrainEvents()) Event?.Invoke(ev);
    }

    public override void _Process(double delta)
    {
        if (Sim == null) return;
        _clock = (float)Time.GetTicksMsec() / 1000f; // the water shader's wave_time
        var f = World.Field;
        float fx = MathF.Sin(Sim.Psi), fz = MathF.Cos(Sim.Psi);
        float Surface(float x, float z)
        {
            if (!f.Contains(x, z)) return 0;
            float eta = f.Sample(f.Eta, x, z);
            return eta + SurfaceWaves.Height(x, z, _clock, f.Sample(f.VelX, x, z), f.Sample(f.VelZ, x, z), f.Sample(f.Depth, x, z), f.Sample(f.Eddy, x, z));
        }
        float bow = Surface(Sim.X + fx * 2, Sim.Z + fz * 2), stern = Surface(Sim.X - fx * 2, Sim.Z - fz * 2);
        float y = 0.5f * (bow + stern) - (Sim.Grounded ? 0.05f : 0);
        Position = new Vector3(Sim.X, y, Sim.Z);
        // Pitch with the waves; roll a little into each stroke (a dugout is tippy).
        float pitch = MathF.Atan2(stern - bow, 4f);
        float roll = 0;
        if (Sim.Stroke is { } s && s.Progress < CanoeSim.PullShare)
            roll = (s.Side == PaddleSide.Left ? 1 : -1) * 0.05f * MathF.Sin(MathF.PI * s.Progress / CanoeSim.PullShare);
        Rotation = new Vector3(0, Sim.Psi, 0);
        _hull.Rotation = _hull.Rotation.Lerp(new Vector3(pitch, 0, roll), Mathf.Clamp((float)delta * 8, 0, 1));
        PosePaddle();
    }

    /// <summary>
    /// The paddle through a stroke, in hull space: catch forward and wide, pull back along the hull with the blade
    /// buried, then lift and swing forward. At rest it lies across the gunwales.
    /// </summary>
    private void PosePaddle()
    {
        var s = Sim.Stroke;
        Vector3 blade, grip;
        float twist = 0, lean = 0;
        if (s == null)
        {
            // Resting across the gunwales in the paddler's lap.
            blade = new Vector3(_restSide == PaddleSide.Left ? 0.55f : -0.55f, 0.18f, -0.2f);
            grip = new Vector3(_restSide == PaddleSide.Left ? -0.55f : 0.55f, 0.2f, -0.25f);
        }
        else
        {
            _restSide = s.Side;
            float side = s.Side == PaddleSide.Left ? 1 : -1;
            float p = s.Progress;
            float pullEnd = CanoeSim.PullShare;
            if (s.Kind == StrokeKind.Pole)
            {
                // The paddle stands in for the pole: planted on the bottom behind and pushed.
                float k = MathF.Sin(MathF.PI * p);
                blade = new Vector3(side * 0.5f, -0.9f * k, -0.6f - 0.6f * p);
                grip = blade + new Vector3(-side * 0.25f, 1.35f, 0.35f);
                lean = 0.35f * k;
            }
            else
            {
                float dirZ = s.Kind == StrokeKind.Back ? -1 : 1;
                float z, depth, wide;
                if (p < pullEnd)
                {
                    float t = p / pullEnd;
                    z = dirZ * (0.55f - 1.15f * t) - 0.35f;
                    depth = -0.28f * MathF.Sin(MathF.PI * MathF.Min(1, t * 1.25f)) - 0.05f;
                    wide = s.Sweep ? 0.55f + 0.5f * MathF.Sin(MathF.PI * t) : 0.52f;
                    lean = 0.25f * (1 - t) * dirZ;
                    twist = side * 0.35f * (0.6f - t) * dirZ;
                }
                else
                {
                    float t = (p - pullEnd) / (1 - pullEnd);
                    z = dirZ * (-0.6f + 1.15f * t) - 0.35f;
                    depth = 0.15f * MathF.Sin(MathF.PI * t);
                    wide = 0.6f;
                    twist = side * 0.35f * (t - 0.4f) * dirZ;
                }
                blade = new Vector3(side * wide, depth, z);
                grip = new Vector3(side * 0.12f, 1.05f, blade.Z + 0.1f);
                var shaft = (grip - blade).Normalized();
                grip = blade + shaft * 1.35f;
            }
        }
        var up = (grip - blade).Normalized();
        var fwd = Vector3.Forward.Cross(up).LengthSquared() > 1e-4f ? up.Cross(Vector3.Right).Normalized() : Vector3.Back;
        _paddle.Transform = new Transform3D(new Basis(up.Cross(fwd).Normalized(), up, fwd), blade);

        if (_ik != null)
        {
            var g = _hull.GlobalTransform;
            var top = g * grip;
            var low = g * (blade + (grip - blade) * 0.58f);
            // The hand on the far side of the stroke holds the top of the shaft.
            bool leftStroke = s == null ? _restSide == PaddleSide.Left : s.Side == PaddleSide.Left;
            _ik.LeftTarget = leftStroke ? low : top;
            _ik.RightTarget = leftStroke ? top : low;
            _ik.LeftPole = g.Basis * new Vector3(1, -0.6f, -0.4f);
            _ik.RightPole = g.Basis * new Vector3(-1, -0.6f, -0.4f);
            _ik.Twist = twist;
            _ik.Lean = lean;
        }
    }

    /// <summary>A dugout: a hollowed log, U-shaped section, pointed and raised at both ends. Bow at +Z.</summary>
    private static ArrayMesh DugoutMesh()
    {
        const int rings = 24, around = 14;
        const float length = CanoeSim.Length, beam = 0.36f, depth = 0.42f, wall = 0.05f;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        // Outer and inner skins: half-ellipse sections from gunwale to gunwale, both meeting at the rim.
        Vector3 P(int r, int a, bool inner)
        {
            float u = (float)r / rings;                 // 0 stern .. 1 bow
            float z = (u - 0.5f) * length;
            float taper = MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp(u, 0.02f, 0.98f)), 0.55f);
            float sheer = 0.12f * MathF.Pow(MathF.Abs(2 * u - 1), 3);  // ends rise
            float ang = MathF.PI * a / around;          // 0 left gunwale .. π right gunwale
            float w = beam * taper - (inner ? wall : 0), d = depth * MathF.Pow(taper, 0.6f) - (inner ? wall : 0);
            w = MathF.Max(w, 0.01f); d = MathF.Max(d, 0.01f);
            float top = 0.18f + sheer;
            return new Vector3(MathF.Cos(ang) * w, top - MathF.Sin(ang) * d, z);
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            st.AddVertex(a); st.AddVertex(b); st.AddVertex(c);
            st.AddVertex(b); st.AddVertex(d); st.AddVertex(c);
        }
        for (int r = 0; r < rings; r++)
        for (int a = 0; a < around; a++)
        {
            Quad(P(r, a, false), P(r + 1, a, false), P(r, a + 1, false), P(r + 1, a + 1, false));
            Quad(P(r, a + 1, true), P(r + 1, a + 1, true), P(r, a, true), P(r + 1, a, true));
        }
        // The rim (top of the walls).
        for (int r = 0; r < rings; r++)
        foreach (int a in new[] { 0, around })
            Quad(P(r, a, true), P(r + 1, a, true), P(r, a, false), P(r + 1, a, false));
        st.GenerateNormals();
        return st.Commit();
    }
}
