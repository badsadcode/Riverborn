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
    /// <summary>Drawn up on the bank (Kito ashore): not simulated, nobody aboard.</summary>
    public bool Beached { get; private set; }

    /// <summary>Draw the canoe up on the bank at (x, z), bow along <paramref name="yaw"/>; Kito climbs out.</summary>
    public void Beach(float x, float z, float yaw, float ground)
    {
        Beached = true;
        Sim.VX = Sim.VZ = Sim.YawRight = 0; Sim.Stroke = null; Sim.Holding = false;
        Sim.X = x; Sim.Z = z; Sim.Psi = yaw;
        Position = new Vector3(x, ground + 0.05f, z);
        Rotation = new Vector3(0, yaw, 0);
        _hull.Rotation = new Vector3(0.06f, 0, 0.08f);
        _kito.Visible = false; _paddle.Visible = false;
    }

    /// <summary>Back on the water at (x, z) heading <paramref name="psi"/>, Kito aboard.</summary>
    public void Launch(float x, float z, float psi)
    {
        Beached = false;
        Sim.X = x; Sim.Z = z; Sim.Psi = psi; Sim.VX = Sim.VZ = Sim.YawRight = 0;
        _kito.Visible = true; _paddle.Visible = true;
    }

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

        _kito = new KitoModel { Name = "Kito", FacePlusZ = true, StartClip = "SitGround", Position = new Vector3(0, 0.02f, -0.55f) };
        _hull.AddChild(_kito); // its _Ready runs here: the skeleton exists from now on
        if (_kito.Skeleton != null)
        {
            _ik = new PaddlerIK { Name = "PaddlerIK" };
            _kito.Skeleton.AddChild(_ik);
        }
        else GD.PushError("Kito has no skeleton: no paddling arms");

        _paddle = new Node3D { Name = "Paddle" };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.40f, 0.24f), Roughness = 0.7f };
        // A boy's paddle. Paddle space: the grip at the origin, the shaft running down −Y to the blade's centre.
        _paddle.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.017f, Height = 0.78f, Material = wood, RadialSegments = 6 }, Position = new Vector3(0, -0.39f, 0) });
        _paddle.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.09f, 0.03f, 0.02f), Material = wood }, Position = new Vector3(0, 0.0f, 0) });
        _paddle.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.075f, Height = 0.34f, Material = wood, RadialSegments = 8, Rings = 4 }, Scale = new Vector3(1, 1, 0.2f), Position = new Vector3(0, -PaddleLength, 0) });
        _hull.AddChild(_paddle);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Autopilot || Sim == null || Beached) return;
        if (e is InputEventKey { Echo: false } k)
        {
            var key = k.PhysicalKeycode;
            if (!k.Pressed)
            {
                if (key == Key.A) Sim.Release(PaddleSide.Left);
                if (key == Key.D) Sim.Release(PaddleSide.Right);
                return;
            }
            bool steady = Input.IsPhysicalKeyPressed(Key.W);
            switch (key)
            {
                case Key.A when !steady: Sim.Paddle(PaddleSide.Left); break; // with W held, A / D steer the steady stroke
                case Key.D when !steady: Sim.Paddle(PaddleSide.Right); break;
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
        if (Sim == null || Beached) return;
        if (!Autopilot && Input.IsPhysicalKeyPressed(Key.W))
        {
            int steer = (Input.IsPhysicalKeyPressed(Key.A) ? -1 : 0) + (Input.IsPhysicalKeyPressed(Key.D) ? 1 : 0);
            Sim.SteadyStroke(steer);
        }
        Sim.Step((float)delta, World.Env);
        foreach (var ev in Sim.DrainEvents()) Event?.Invoke(ev);
    }

    public override void _Process(double delta)
    {
        if (Sim == null || Beached) return;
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

    /// <summary>Grip to blade centre (m): sized for Kito (BadCharacters chibi: arms ~21 cm, shoulders ~0.4 m above the seat).</summary>
    private const float PaddleLength = 0.95f;
    /// <summary>Kito's shoulders in hull space (seat at y 0.02, z −0.55), from his skeleton.</summary>
    private const float ShoulderY = 0.42f, ShoulderZ = -0.55f;

    /// <summary>
    /// The stroke as Kito's two hands move (in hull space), the paddle following them: the top hand stays near his
    /// opposite shoulder as a pivot, the lower hand pulls back along the hull, and the long lever sweeps the blade
    /// through the water from beside his knees to behind his hip. Recovery lifts the blade out and brings it forward.
    /// </summary>
    private void PosePaddle()
    {
        var s = Sim.Stroke;
        Vector3 top, low;
        float twist = 0, lean = 0;
        if (s != null) _restSide = s.Side;
        float side = _restSide == PaddleSide.Left ? 1 : -1;   // +X is Kito's left
        if (s == null)
        {
            // Resting: the paddle across his lap, blade out over the last stroke's side.
            top = new Vector3(-side * 0.10f, ShoulderY - 0.16f, ShoulderZ + 0.12f);
            low = new Vector3(side * 0.12f, ShoulderY - 0.17f, ShoulderZ + 0.14f);
        }
        else
        {
            float p = s.Progress, pullEnd = CanoeSim.PullShare;
            float dir = s.Kind == StrokeKind.Back ? -1 : 1;
            float wide = s.Sweep ? 0.07f : 0f;
            float pull, lift;
            if (p < pullEnd) { pull = Noise01(p / pullEnd); lift = 0; }
            else { float t = (p - pullEnd) / (1 - pullEnd); pull = 1 - Noise01(t); lift = MathF.Sin(MathF.PI * t); }
            if (dir < 0) pull = 1 - pull;
            if (s.Kind == StrokeKind.Pole) { lift *= 0.5f; wide -= 0.03f; }
            // Hand paths, reachable from the shoulders (±0.09, ShoulderY, ShoulderZ).
            top = new Vector3(-side * 0.03f, ShoulderY + 0.16f + 0.05f * lift, ShoulderZ + 0.10f - 0.10f * pull);
            low = new Vector3(side * (0.21f + wide), ShoulderY - 0.13f + 0.12f * lift, ShoulderZ + 0.17f - 0.34f * pull);
            twist = side * 0.25f * (0.5f - pull);
            lean = 0.18f * (1 - pull) - 0.05f;
        }
        var down = (low - top).Normalized();
        var blade = top + down * PaddleLength;
        // Paddle basis: +Y up the shaft (blade → grip), the blade's face across the stroke.
        var up = -down;
        var across = up.Cross(Vector3.Back).LengthSquared() > 1e-4f ? up.Cross(Vector3.Back).Normalized() : Vector3.Right;
        _paddle.Transform = new Transform3D(new Basis(across, up, across.Cross(up)), top);
        _ = blade;

        if (_ik != null)
        {
            var g = _hull.GlobalTransform;
            // The hand on the stroke's side holds low on the shaft, the other the grip.
            bool leftLow = side > 0;
            _ik.LeftTarget = g * (leftLow ? low : top);
            _ik.RightTarget = g * (leftLow ? top : low);
            _ik.LeftPole = g.Basis * new Vector3(1, -0.7f, -0.5f);
            _ik.RightPole = g.Basis * new Vector3(-1, -0.7f, -0.5f);
            _ik.Twist = twist;
            _ik.Lean = lean;
        }
    }

    private static float Noise01(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3 - 2 * t); }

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
