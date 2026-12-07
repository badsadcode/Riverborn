using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Riverborn.Canoe;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.Player;
using Riverborn.UI;
using Riverborn.World;

namespace Riverborn.Raft;

/// <summary>
/// Act 3: the raft home (PLAN idea 2: the raft is home on the way back). The river does the work. Kito walks the deck
/// in the raft's frame; at the stern he takes the long sweep oar (E) and swings it with A / D or the mouse buttons;
/// Space poles off the bottom toward where the camera looks; Tab lets the river hurry. The canoe rides on top.
/// Hard knocks loosen lashings; a log that breaks free drifts on down the river.
/// </summary>
public partial class RaftPlay : Node3D
{
    public RiverWorld World = null!;
    public ChaseCamera Camera = null!;
    public Hud Hud = null!;
    public CanoeNode Canoe = null!;
    public List<Lashing> Lashings = null!;
    public RaftSim Sim { get; private set; } = null!;
    public bool Active { get; private set; }
    /// <summary>Autopilot (tests): steer for the channel's middle.</summary>
    public bool Autopilot;
    public event Action? Arrived;

    private Node3D _frame = null!, _oar = null!, _deck = null!;
    private KitoModel _kito = null!;
    /// <summary>Kito on the deck, in the raft node's local space (X = left, Z = forward).</summary>
    private float _nx, _nz, _yawLocal, _speed;
    private bool _atOar = true, _arrived;
    private float _autoPoleWait;

    public override void _Ready()
    {
        _frame = new Node3D { Name = "RaftFrame" };
        AddChild(_frame);
        _deck = new Node3D { Name = "Deck" };
        _frame.AddChild(_deck);
        _oar = new Node3D { Name = "SternOar" };
        _frame.AddChild(_oar);
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.5f, 0.4f, 0.27f), Roughness = 0.8f };
        // Oar space: pivot at the stern, the loom running back (−Z) to the blade.
        _oar.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.035f, Height = 4.2f, Material = wood, RadialSegments = 6 }, Transform = new Transform3D(new Basis(Vector3.Right, MathF.PI / 2 - 0.25f), new Vector3(0, -0.25f, -1.7f)) });
        _oar.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.32f, 0.9f), Material = wood }, Position = new Vector3(0, -0.75f, -3.6f), RotationDegrees = new Vector3(-14, 0, 0) });
        _kito = new KitoModel { Name = "KitoOnRaft", FacePlusZ = true, Visible = false };
        _frame.AddChild(_kito);
    }

    /// <summary>Lashed and launched: the group becomes one raft, pointed downstream.</summary>
    public void Begin(List<LogBody> group)
    {
        Sim = new RaftSim(group, Lashings);
        var r = World.Course;
        var c = r.At(r.Project(Sim.X, Sim.Z).S);
        if (MathF.Cos(Sim.Psi - c.Theta) < 0) Sim.FlipFrame();
        Active = true;
        _atOar = true;
        _nx = 0; _nz = -Sim.Length / 2 + 0.6f; _yawLocal = 0;
        _kito.Visible = true;
        BuildDeck();
        Camera.Target = _frame; Camera.FollowHeading = true; Camera.Distance = 14; Camera.OrbitPitch = -0.36f; Camera.HoldOrbit = false;
        Camera.FollowRate = 0.7f; // a raft swings slowly; so does the view
        Camera.Snap();
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Hud.SetHelp("At the oar: A / D or mouse buttons swing it · E leave the oar and walk the deck (W A S D) · Space pole toward where you look · Tab let the river hurry · H hide");
        Hud.Hint("Afloat and away! The river carries you home. A / D swing the stern oar (the raft turns slowly: plan bends early). Space poles off the bottom, Tab lets the river hurry.", 12);
    }

    /// <summary>Cross poles over the logs (the deck Kito walks on) and the oar's crutch at the stern.</summary>
    private void BuildDeck()
    {
        foreach (var c in _deck.GetChildren()) c.QueueFree();
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.33f, 0.22f), Roughness = 0.85f };
        float top = DeckTop();
        for (int i = 0; i < 3; i++)
        {
            float z = (i - 1) * Sim.Length * 0.35f;
            _deck.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = Sim.Width + 0.3f, Material = wood, RadialSegments = 6 }, Transform = new Transform3D(new Basis(Vector3.Back, MathF.PI / 2), new Vector3(0, top - 0.02f, z)) });
        }
        _deck.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.06f, Height = 0.8f, Material = wood }, Position = new Vector3(0, top + 0.4f, -Sim.Length / 2 + 0.15f) });
    }

    /// <summary>Height of the deck above the water surface (the tops of the logs).</summary>
    private float DeckTop() => Sim.Parts.Max(p => p.Log.R * 2) - Sim.Draft + 0.05f;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Active || Autopilot) return;
        if (e is InputEventKey { Echo: false } k)
        {
            if (k.Pressed && k.PhysicalKeycode == Key.E)
            {
                _atOar = !_atOar;
                Sim.OarInput = 0;
                Hud.Hint(_atOar ? "At the oar." : "Walking the deck. E at the stern to take the oar again.", 3);
                if (_atOar) { _nx = 0; _nz = -Sim.Length / 2 + 0.6f; _yawLocal = 0; }
            }
            if (k.Pressed && k.PhysicalKeycode == Key.Space)
            {
                var cb = Camera.GlobalBasis;
                Sim.Pole(MathF.Atan2(-cb.Z.X, -cb.Z.Z), World.Env);
                _kito.PlayFrom("PoleRaft", 0, 1.2f);
            }
            if (k.PhysicalKeycode == Key.Tab) Engine.TimeScale = k.Pressed && !Sim.Grounded ? 3 : 1;
        }
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b && _atOar && Input.MouseMode == Input.MouseModeEnum.Captured)
            Sim.OarInput = b.Pressed ? (b.ButtonIndex == MouseButton.Left ? -1 : 1) : 0;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Active) return;
        float dt = (float)delta;
        if (_atOar && !Autopilot)
        {
            bool left = Input.IsPhysicalKeyPressed(Key.A), right = Input.IsPhysicalKeyPressed(Key.D);
            if (left || right) Sim.OarInput = left == right ? 0 : left ? -1 : 1;
            else if (!Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right)) Sim.OarInput = 0;
        }
        if (Autopilot) Steer();
        Sim.Step(dt, World.Env);
        foreach (var ev in Sim.DrainEvents())
            switch (ev)
            {
                case RaftEvent.Bump: Camera.Shake = MathF.Max(Camera.Shake, 0.15f); break;
                case RaftEvent.Ground: Hud.Hint("Aground on the sandbar! Pole off (Space) toward deeper water.", 4); break;
                case RaftEvent.Loosen: Hud.Hint("A lashing is working loose: steer clear of snags and rocks.", 4); break;
                case RaftEvent.Lost: Camera.Shake = 0.4f; Hud.Hint("A lashing gave way and a log broke free! It drifts on down the river…", 6); break;
                case RaftEvent.TooDeep: Hud.Hint("Too deep for the pole here.", 2); break;
                case RaftEvent.ScrapedFree: Camera.Shake = 0.2f; Hud.Hint("With a long scrape the raft slides over the snag's branches and the river takes it on.", 5); break;
                case RaftEvent.Pinned: Hud.Hint("Pinned on a snag by the current! Pole off (Space) to one side, or swing the oar.", 5); break;
            }
        if (!_atOar) WalkDeck(dt);
        // The logs follow the raft (their views are drawn by the forest's log views).
        float eta = SurfaceAt(Sim.X, Sim.Z);
        foreach (var p in Sim.Parts)
        {
            var (wx, wz) = Sim.ToWorld(p.Lx, p.Lz);
            p.Log.X = wx; p.Log.Z = wz; p.Log.Yaw = Sim.Psi + p.Lyaw; p.Log.Y = eta + p.Log.R - Sim.Draft;
        }
        // Home: Bosambe's landing stage.
        var r = World.Course;
        if (!_arrived && r.Project(Sim.X, Sim.Z).S > r.Village.S - 25)
        {
            _arrived = true;
            Engine.TimeScale = 1;
            Arrived?.Invoke();
        }
    }

    private float SurfaceAt(float x, float z) => World.Field.Contains(x, z) ? World.Field.Sample(World.Field.Eta, x, z) : 0;

    /// <summary>Autopilot: keep to the deeper middle of the channel a little ahead, with the oar.</summary>
    private void Steer()
    {
        var r = World.Course;
        var ahead = r.At(r.Project(Sim.X, Sim.Z).S + 25);
        var (tx, tz) = r.PointAt(ahead.S, 0); // the middle: the outer bank of a bend pulls a wide raft onto it
        float err = Felling.AngleDiff(MathF.Atan2(tx - Sim.X, tz - Sim.Z), Sim.Psi); // + = target to the left
        // A sensible hand on the oar: proportional, eased, not slammed from side to side.
        float want = Math.Clamp(-err * 2.5f, -1, 1);
        Sim.OarInput += (want - Sim.OarInput) * 0.05f;
        // A raft goes where the current goes: to get across to the deep line, pole (as a player would).
        float off = MathF.Sqrt((tx - Sim.X) * (tx - Sim.X) + (tz - Sim.Z) * (tz - Sim.Z));
        var here = r.Project(Sim.X, Sim.Z);
        float lateral = MathF.Abs(here.N - r.Project(tx, tz).N);
        _autoPoleWait -= 1 / 60f;
        if ((Sim.Grounded || Sim.Pinned || lateral > 4) && _autoPoleWait <= 0)
        {
            // Pole across toward the middle, a little downstream: the current does the rest.
            var (cx, cz) = r.PointAt(here.S + 6, 0);
            _autoPoleWait = 2.5f; Sim.Pole(MathF.Atan2(cx - Sim.X, cz - Sim.Z), World.Env);
        }
        _ = off;
    }

    /// <summary>
    /// Walking the deck, all in the raft node's local space (X = the raft's left, Z = forward), where directions are
    /// (sin a, cos a) as everywhere else: a camera heading c in the world is c − ψ here.
    /// </summary>
    private void WalkDeck(float dt)
    {
        var cb = Camera.GlobalBasis;
        float rel = MathF.Atan2(-cb.Z.X, -cb.Z.Z) - Sim.Psi;
        float fx = MathF.Sin(rel), fz = MathF.Cos(rel), rx = -MathF.Cos(rel), rz = MathF.Sin(rel);
        float mx = 0, mz = 0;
        if (Input.IsPhysicalKeyPressed(Key.W)) { mx += fx; mz += fz; }
        if (Input.IsPhysicalKeyPressed(Key.S)) { mx -= fx; mz -= fz; }
        if (Input.IsPhysicalKeyPressed(Key.D)) { mx += rx; mz += rz; }
        if (Input.IsPhysicalKeyPressed(Key.A)) { mx -= rx; mz -= rz; }
        float len = MathF.Sqrt(mx * mx + mz * mz);
        _speed += ((len > 1e-3f ? 2.2f : 0) - _speed) * MathF.Min(1, dt * 8);
        if (len > 1e-3f) _yawLocal += Felling.AngleDiff(MathF.Atan2(mx, mz), _yawLocal) * MathF.Min(1, dt * 10);
        _nx = Math.Clamp(_nx + MathF.Sin(_yawLocal) * _speed * dt, -Sim.Width / 2 + 0.25f, Sim.Width / 2 - 0.25f);
        _nz = Math.Clamp(_nz + MathF.Cos(_yawLocal) * _speed * dt, -Sim.Length / 2 + 0.3f, Sim.Length / 2 - 0.3f);
    }

    public override void _Process(double delta)
    {
        if (!Active) return;
        float eta = SurfaceAt(Sim.X, Sim.Z);
        _frame.Position = new Vector3(Sim.X, eta, Sim.Z);
        _frame.Rotation = new Vector3(0, Sim.Psi, 0);
        float top = DeckTop();
        _kito.Position = new Vector3(_nx, top, _nz);
        _kito.Rotation = new Vector3(0, _atOar ? MathF.PI : _yawLocal, 0); // at the oar he faces back along it
        _oar.Position = new Vector3(0, top + 0.75f, -Sim.Length / 2 + 0.15f);
        _oar.Rotation = new Vector3(0, -Sim.Oar * 0.8f, 0);
        if (Sim.Poling) { }
        else if (_atOar) _kito.Play("SweepOar", 0.2f);
        else _kito.Play(_speed > 0.2f ? "Walk" : "Idle", 0.2f);
        // The canoe rides on top, off to one side.
        var (cx, cz) = Sim.ToWorld(Sim.Width / 2 - 0.45f, 0.4f);
        Canoe.Beach(cx, cz, Sim.Psi, eta + top - 0.1f);

        var r = World.Course;
        float toGo = MathF.Max(0, r.Village.S - r.Project(Sim.X, Sim.Z).S);
        Hud.SetObjective(_arrived ? "Home at Bosambe" : $"Float home to Bosambe · {toGo:0} m");
        var live = Sim.Lashings.Where(L => L.Strength > 0).ToList();
        float weakest = live.Count > 0 ? live.Min(L => L.Strength) : 0;
        var st = Rafts.Stats(Sim.Parts.Select(p => p.Log).ToList(), Commission.MeetingHouse.BeamLength);
        Hud.SetStamina(weakest, 0);
        Hud.SetStatus($"{Sim.Speed * 3.6f:0.0} km/h{(Sim.Grounded ? " · aground" : "")}{(Engine.TimeScale > 1 ? " · hurrying" : "")}");
        Hud.SetPanel($"Raft: {st.Logs} logs · {st.Beams}/{Commission.MeetingHouse.Beams} beams{(Sim.Lost.Count > 0 ? $" · {Sim.Lost.Count} lost on the way" : "")} · lashings hold {weakest * 100:0}%");
    }
}
