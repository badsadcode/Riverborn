using System;
using System.Linq;
using BadWorld.Godot;
using Godot;
using Riverborn.BadWorldLink;
using Riverborn.Canoe;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.UI;
using Riverborn.World;

namespace Riverborn;

/// <summary>
/// G1: the Kavela, one seamless world. Kito's canoe starts at Bosambe facing upriver; paddle to the forest landing.
/// Command line (after <c>--</c>): <c>--low</c> Low preset · <c>--capture path.png</c> screenshot once the world is
/// built, then quit · <c>--shot=aerial|landing</c> where the capture looks from (default: behind the canoe) ·
/// <c>--autopaddle=secs</c> paddle upriver on autopilot first (prints progress) · the BadWORLD switches (RbBadWorld).
/// </summary>
public partial class Main : Node3D
{
    private RiverWorld _world = null!;
    private CanoeNode _canoe = null!;
    private ChaseCamera _camera = null!;
    private Hud _hud = null!;
    private string? _capturePath, _shot;
    private float _autopaddle;
    private double _clock, _tripTime;
    private bool _atLanding, _captured;
    private int _lastReport = -1;

    public override void _Ready()
    {
        if (BadWorldExporter.FromCommandLine() is { } export)
        {
            RbBadWorld.Export(export);
            GetTree().Quit();
            return;
        }
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) => args.FirstOrDefault(a => a.StartsWith($"--{name}="))?.Split('=', 2)[1];
        var quality = Quality.FromArgs(args);
        int ci = Array.IndexOf(args, "--capture");
        if (ci >= 0 && ci + 1 < args.Length) _capturePath = args[ci + 1];
        _shot = Arg("shot");
        if (Arg("autopaddle") is { } ap) _autopaddle = float.Parse(ap, System.Globalization.CultureInfo.InvariantCulture);

        var env = new EnvironmentRig { Name = "Environment" };
        AddChild(env);
        env.Build(quality);
        EnvironmentRig.ApplyViewport(GetViewport(), quality);

        RbBadWorld.Load(); // Tom's BadWORLD changes, before anything is generated
        _world = new RiverWorld { Name = "River" };
        AddChild(_world);
        ulong t0 = Time.GetTicksMsec();
        _world.Build();
        GD.Print($"[river] course + field ({_world.Field.Nx}x{_world.Field.Nz}) in {Time.GetTicksMsec() - t0} ms, {_world.Course.Obstacles.Count} rocks and snags");

        var start = RbBadWorld.ResolveStart(_world.Course);
        _canoe = new CanoeNode
        {
            Name = "Canoe", World = _world, Autopilot = _autopaddle > 0 || _capturePath != null,
            Sim = new CanoeSim(start.Origin.X, start.Origin.Z, BadWorldGodot.YawOf(start)),
        };
        AddChild(_canoe);
        _canoe.Event += OnCanoeEvent;
        AddChild(new BadWorldPlaced { Name = "BadWorldPlaced", Make = RbBadWorld.Make });

        _camera = new ChaseCamera { Name = "Camera", Target = _canoe, Current = true };
        AddChild(_camera);
        _hud = new Hud { Name = "Hud" };
        AddChild(_hud);
        _hud.Hint("Paddle upriver to the forest landing: look for the red cloth. A / D or the mouse buttons, alternating sides.", 9);

        if (args.Contains("--badworldtest")) _ = RbBadWorld.RunTest(this, () => _world.Settled);
    }

    private void OnCanoeEvent(CanoeEvent e)
    {
        switch (e)
        {
            case CanoeEvent.Rushed: _hud.Hint("Too quick: let each stroke finish before the next.", 3); break;
            case CanoeEvent.TooDeep: _hud.Hint("Too deep to pole here. The pole only reaches the bottom in the shallows.", 3); break;
            case CanoeEvent.Tired: _hud.Hint("You're tiring. Rest your arms: drift, or hold on to the bank or a snag (E).", 4); break;
            case CanoeEvent.Ground: _hud.Hint("Scraping the sandbar. Back off (S) or pole off (Q).", 3); break;
            case CanoeEvent.Grab: _hud.Hint("Holding on. Catch your breath; E to let go.", 3); break;
            case CanoeEvent.NoGrip: _hud.Hint("Nothing to hold on to here. Get close to the bank, a rock or a snag.", 3); break;
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && Input.MouseMode != Input.MouseModeEnum.Captured)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
            GetViewport().SetInputAsHandled();
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.PhysicalKeycode == Key.Escape)
            {
                if (Input.MouseMode == Input.MouseModeEnum.Captured) Input.MouseMode = Input.MouseModeEnum.Visible;
                else GetTree().Quit();
            }
            if (k.PhysicalKeycode == Key.H) _hud.ToggleHelp();
        }
    }

    public override void _Process(double delta)
    {
        if (_world == null) return;
        _clock += delta;
        var sim = _canoe.Sim;
        var r = _world.Course;
        _world.Focus = _canoe.Position;
        if (_clock < 0.1) _camera.Snap();

        var landing = RbBadWorld.ResolveLanding(r).Origin;
        float toLanding = new Vector2(sim.X - landing.X, sim.Z - landing.Z).Length();
        float sHere = r.Project(sim.X, sim.Z).S, sLanding = r.Project(landing.X, landing.Z).S;
        if (!_atLanding) _tripTime += delta;
        if (toLanding < 30 && !_atLanding)
        {
            _atLanding = true;
            _hud.Hint($"The forest landing, after {(int)_tripTime / 60}:{(int)_tripTime % 60:00} on the river. (Going ashore comes in G2.)", 8);
            GD.Print($"[trip] reached the landing in {_tripTime:0.0} s");
        }
        _hud.SetObjective(_atLanding ? "The forest landing" : $"Paddle upriver to the forest landing · {Math.Max(0, sHere - sLanding):0} m");
        _hud.SetStamina(sim.Stamina, sim.Streak);
        _hud.SetStatus($"{sim.Speed * 3.6f:0.0} km/h{(sim.Holding ? " · holding on" : sim.Grounded ? " · aground" : "")}");

        if (_autopaddle > 0) Autopaddle(delta);
        else if (_capturePath != null && _world.Settled && _clock > 3) Capture();
    }

    /// <summary>Autopilot: paddle upriver on the inside line (like the tests), then capture or quit.</summary>
    private void Autopaddle(double delta)
    {
        var sim = _canoe.Sim; var r = _world.Course;
        if (_clock > 1 && (sim.Stroke == null || sim.Stroke.T > sim.Stroke.Dur * 0.94f))
        {
            var ahead = r.At(r.Project(sim.X, sim.Z).S - 12);
            var (tx, tz) = r.PointAt(ahead.S, 0.45f * MathF.Sign(ahead.Kappa == 0 ? 1 : ahead.Kappa) * ahead.Width / 2);
            float err = MathF.Atan2(tx - sim.X, tz - sim.Z) - sim.Psi;
            while (err > MathF.PI) err -= MathF.Tau;
            while (err < -MathF.PI) err += MathF.Tau;
            var side = err > 0.06f ? PaddleSide.Right : err < -0.06f ? PaddleSide.Left : sim.LastSide == PaddleSide.Left ? PaddleSide.Right : PaddleSide.Left;
            sim.Paddle(side); sim.Release(side);
        }
        if ((int)(_clock / 10) != _lastReport)
        {
            _lastReport = (int)(_clock / 10);
            GD.Print($"[autopaddle] t={_clock:0}s s={r.Project(sim.X, sim.Z).S:0} speed={sim.Speed:0.00} stamina={sim.Stamina:0.00} fps={Engine.GetFramesPerSecond():0}");
        }
        if (_clock > _autopaddle)
        {
            _autopaddle = 0;
            if (_capturePath == null) GetTree().Quit();
        }
    }

    private void Capture()
    {
        if (_captured) return;
        _captured = true;
        var r = _world.Course;
        switch (_shot)
        {
            case "aerial":
                _camera.Target = null;
                _camera.GlobalPosition = _canoe.Position + new Vector3(70, 110, 90);
                _camera.LookAt(_canoe.Position + new Vector3(0, 0, -80), Vector3.Up);
                break;
            case "landing":
            {
                var l = RbBadWorld.ResolveLanding(r).Origin;
                _camera.Target = null;
                var c = r.At(r.Project(l.X, l.Z).S + 60);
                _camera.GlobalPosition = new Vector3(c.X, r.SurfaceAt(c.S) + 4, c.Z);
                _camera.LookAt(l + new Vector3(0, 2, 0), Vector3.Up);
                break;
            }
        }
        // A few frames for the camera and the GPU to settle, then save.
        GetTree().CreateTimer(1.0).Timeout += () =>
        {
            GetViewport().GetTexture().GetImage().SavePng(_capturePath);
            GD.Print($"Captured {_capturePath} (fps {Engine.GetFramesPerSecond():0})");
            GetTree().Quit();
        };
    }
}
