using System;
using System.Linq;
using BadWorld.Godot;
using Godot;
using Riverborn.BadWorldLink;
using Riverborn.Canoe;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.Forest;
using Riverborn.Raft;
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
	private ForestPlay _forest = null!;
	private bool _ashore, _forestDemo, _loopDemo;
	private RaftBuilder _builder = null!;
	private RaftPlay _raft = null!;
	private const string CanoeHelp = "Hold W: steady paddling (A / D steer) · or time strokes yourself: A / D or mouse buttons (alternate; hold to sweep) · S back · Q pole · E hold the bank (or go ashore at the landing) · click: mouse look · Esc: release mouse · H: hide";
	private const string ForestHelp = "W A S D walk (Shift run) · hold and release the mouse or Space: swing the axe / heave the lever · Q axe / lever · F skids · E back into the canoe · H: hide";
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
		if (args.Contains("--novsync")) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); // measure real frame rates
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
		_world.Vegetation.Density = quality == Quality.Low ? 0.5f : 1f;
		if (quality == Quality.Low) _world.Markers.Count = 300;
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
		// On the water the camera stays over the water (not inside the jungle on the bank); ashore it's free.
		_camera.Blocked = p => !_ashore && !_builder.Building && _world.Env.DepthAt(p.X, p.Z) < 0.3f;
		AddChild(_camera);
		_hud = new Hud { Name = "Hud" };
		AddChild(_hud);
		_hud.Hint("Paddle upriver to the forest landing: look for the red cloth. A / D or the mouse buttons, alternating sides.", 9);
		_hud.SetHelp(CanoeHelp);

		_forest = new ForestPlay { Name = "Forest", World = _world, Camera = _camera, Hud = _hud };
		AddChild(_forest);
		_forest.Board += BoardCanoe;
		if (args.Contains("--ashore")) CallDeferred(MethodName.GoAshore);
		_forestDemo = args.Contains("--forestdemo");
		if (_forestDemo) CallDeferred(MethodName.GoAshore);

		_builder = new RaftBuilder { Name = "RaftBuilder", World = _world, Forest = _forest, Camera = _camera, Hud = _hud };
		AddChild(_builder);
		_raft = new RaftPlay { Name = "Raft", World = _world, Camera = _camera, Hud = _hud, Canoe = _canoe, Lashings = _builder.Lashings };
		AddChild(_raft);
		_forest.BuildRaft += ToggleBuild;
		_builder.Launch += LaunchRaft;
		_raft.Arrived += Arrive;
		_loopDemo = args.Contains("--loopdemo");
		if (_loopDemo) CallDeferred(MethodName.GoAshore);
		var c = Commission.MeetingHouse;
		if (_capturePath == null && _autopaddle <= 0 && !_forestDemo && !_loopDemo && !args.Contains("--badworldtest"))
			_hud.Card(c.Title, $"{c.From}:\n\n\"{c.Text}\"");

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

	public override void _Input(InputEvent e)
	{
		if (!_ashore && _atLanding && e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.E })
		{
			GoAshore();
			GetViewport().SetInputAsHandled();
		}
	}

	private void ToggleBuild()
	{
		if (_builder.Building) { _builder.End(); _forest.Resume(); _hud.SetHelp(ForestHelp); return; }
		if (!_builder.CanStart(_forest.X, _forest.Z, out var why)) { _hud.Hint(why, 4); return; }
		_forest.Leave();
		_builder.Begin();
	}

	private void LaunchRaft(System.Collections.Generic.List<LogBody> group)
	{
		_ashore = false;
		_forest.Leave();
		_raft.Autopilot = _loopDemo;
		_raft.Begin(group);
	}

	/// <summary>Home: Elder Nkasa looks the raft over.</summary>
	private void Arrive()
	{
		var logs = _raft.Sim.Parts.Select(p => p.Log).ToList();
		var d = Commission.MeetingHouse.Judge(logs);
		string lost = _raft.Sim.Lost.Count > 0 ? $"\n\n{_raft.Sim.Lost.Count} log{(_raft.Sim.Lost.Count > 1 ? "s" : "")} broke free on the way." : "";
		_hud.Card(d.Complete ? "Home to Bosambe!" : "Home to Bosambe", $"Elder Nkasa looks the raft over: {d.Logs} logs, {d.Beams} beam{(d.Beams == 1 ? "" : "s")}, worth {d.Value} cowries.\n\n{d.Reply}{lost}",
			"Enter: carry on (the village growing from your timber comes in G4)");
		GD.Print($"[arrive] {d.Logs} logs, {d.Beams} beams, complete={d.Complete}: {d.Reply}");
	}

	/// <summary>Draw the canoe up beside the chute and step ashore.</summary>
	private void GoAshore()
	{
		var L = _world.Landing;
		_canoe.Beach(L.Canoe.X, L.Canoe.Z, L.Canoe.Yaw, _world.Course.GroundAt(L.Canoe.X, L.Canoe.Z));
		_ashore = true;
		_forest.GoAshore();
		_hud.SetHelp(ForestHelp);
		_hud.SetStamina(1, 0);
	}

	/// <summary>Back into the canoe, pushed off just below the landing, bow downstream (home is that way).</summary>
	private void BoardCanoe()
	{
		var L = _world.Landing;
		_forest.Leave();
		var (x, z) = L.World(-5, -17);
		_canoe.Launch(x, z, MathF.Atan2(L.Along.X, L.Along.Z));
		_ashore = false;
		_camera.Target = _canoe; _camera.FollowHeading = true; _camera.FollowRate = 2.5f; _camera.Distance = 7.5f; _camera.OrbitPitch = -0.22f;
		_camera.Snap();
		_hud.SetHelp(CanoeHelp);
		_hud.SetPrompt("");
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (_builder.Building && e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.B }) { ToggleBuild(); return; }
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
		_world.Focus = _raft.Active ? new Vector3(_raft.Sim.X, 0, _raft.Sim.Z) : _ashore ? new Vector3(_forest.X, 0, _forest.Z) : _canoe.Position;
		if (_raft.Active)
		{
			if (_loopDemo) LoopDemo(delta);
			else if (_capturePath != null && _world.Settled && _clock > 3) Capture();
			return;
		}
		if (_clock < 0.1) _camera.Snap();

		if (_ashore)
		{
			_hud.SetObjective("The forest landing: fell a tree, cut it into logs and get them into the bay");
			_hud.SetStatus("");
			if (_forestDemo) ForestDemo(delta);
			else if (_loopDemo) LoopDemo(delta);
			else if (_capturePath != null && _world.Settled && _clock > 3) Capture();
			return;
		}
		var landing = _world.LandingPole.Origin;
		float toLanding = new Vector2(sim.X - landing.X, sim.Z - landing.Z).Length();
		float sHere = r.Project(sim.X, sim.Z).S, sLanding = r.Project(landing.X, landing.Z).S;
		if (!_atLanding) _tripTime += delta;
		if (toLanding < 30 && !_atLanding && _tripTime > 1)
		{
			_atLanding = true;
			_hud.Hint($"The forest landing, after {(int)_tripTime / 60}:{(int)_tripTime % 60:00} on the river. E to draw the canoe up and go ashore.", 8);
			GD.Print($"[trip] reached the landing in {_tripTime:0.0} s");
		}
		if (_atLanding && toLanding > 45) _atLanding = false; // paddled away again
		_hud.SetObjective(_atLanding ? "The forest landing: E to go ashore" : $"Paddle upriver to the forest landing · {Math.Max(0, sHere - sLanding):0} m");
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
			// Keep paddling through a capture, so the shot shows a stroke.
			if (_capturePath == null) { _autopaddle = 0; GetTree().Quit(); }
			else Capture();
		}
	}

	// ------------------------------------------------------------------ the scripted forest demo (--forestdemo)

	private int _demoStep;
	private double _demoAt;

	/// <summary>
	/// Fells the first great tree toward the river (notch on the river side, back cut opposite), trims the crown, cuts a
	/// log off the trunk and heaves it, printing what happens; then captures (if asked) or quits. Every stroke goes
	/// through the same code as the player's (perfect timing).
	/// </summary>
	private void ForestDemo(double delta)
	{
		if (!_world.Settled || _clock < 2) return;
		_demoAt += delta;
		var L = _world.Landing;
		var t = _forest.Stand[0];
		float toRiver = MathF.Atan2(-L.Inland.X, -L.Inland.Z);
		void Stand(float angle, float dist) => _forest.Teleport(t.X + MathF.Sin(angle) * (t.R + dist), t.Z + MathF.Cos(angle) * (t.R + dist), angle + MathF.PI);
		switch (_demoStep)
		{
			case 0: Stand(toRiver, 0.6f); _demoStep++; _demoAt = 0; GD.Print($"[forestdemo] at {Species.All[t.Species].Name}, {t.Height:0} m"); break;
			case 1 when _demoAt > 0.5: if (!_forest.DemoStrike(1)) { _demoStep++; _demoAt = 0; } else _demoAt = 0.2; break;
			case 2: Stand(toRiver + MathF.PI, 0.6f); _demoStep++; _demoAt = 0; break;
			case 3 when _demoAt > 0.5: if (!_forest.DemoStrike(1)) { _demoStep++; _demoAt = 0; GD.Print("[forestdemo] the tree is falling"); } else _demoAt = 0.2; break;
			case 4 when _forest.Felled(0):
				var log = _forest.Logs[0];
				var e = log.Ends().B;
				_forest.Teleport(e.X + 1.5f, e.Z, 0);
				GD.Print($"[forestdemo] down after {_demoAt:0.0} s: a {log.Len:0} m trunk"); _demoStep++; _demoAt = 0; break;
			case 5 when _demoAt > 0.5: if (!_forest.DemoStrike(1)) { _demoStep++; _demoAt = 0; GD.Print("[forestdemo] crown trimmed"); } else _demoAt = 0.2; break;
			case 6:
			{
				var lg = _forest.Logs[0]; var (ax, az) = lg.Axis; var (px, pz) = lg.Perp; var a = lg.Ends().A;
				float at = 6f; // a 6 m beam off the butt end
				_forest.Teleport(a.X + ax * at + px * (lg.R + 0.5f), a.Z + az * at + pz * (lg.R + 0.5f), 0);
				_demoStep++; _demoAt = 0; break;
			}
			case 7 when _demoAt > 0.5: if (!_forest.DemoStrike(1)) { _demoStep++; _demoAt = 0; GD.Print($"[forestdemo] bucked: {string.Join(", ", _forest.Logs.Select(l => $"{l.Len:0.0} m"))}"); } else _demoAt = 0.2; break;
			case 8:
			{
				var lg = _forest.Logs[0]; var (px, pz) = lg.Perp;
				_forest.Teleport(lg.X - px * (lg.R + 0.6f), lg.Z - pz * (lg.R + 0.6f), 0);
				float x0 = lg.X, z0 = lg.Z;
				_forest.DemoHeave(1); _forest.DemoHeave(1);
				_demoStep++; _demoAt = 0;
				GetTree().CreateTimer(4).Timeout += () => GD.Print($"[forestdemo] two heaves moved the log {MathF.Sqrt((lg.X - x0) * (lg.X - x0) + (lg.Z - z0) * (lg.Z - z0)):0.00} m (mud)");
				break;
			}
			case 9 when _demoAt > 5:
				_demoStep++;
				if (_capturePath != null) Capture(); else GetTree().Quit();
				break;
		}
	}

	// ------------------------------------------------------------------ the scripted loop (--loopdemo)

	private int _loopStep, _loopReport = -1;
	private double _loopAt;

	/// <summary>
	/// The last two acts unattended: a delivery of logs (three 6 m mahogany, one obeche) floats in the bay as if rolled
	/// down the chute, every touching pair is lashed (perfect), the raft launches and steers itself home at 4× speed,
	/// and the elder judges it. Prints progress; captures on arrival if asked.
	/// </summary>
	private void LoopDemo(double delta)
	{
		if (!_world.Settled && _loopStep == 0) return;
		_loopAt += delta;
		var L = _world.Landing;
		switch (_loopStep)
		{
			case 0 when _loopAt > 1:
			{
				// Side by side in the bay, along the bank.
				float yaw = MathF.Atan2(L.Along.X, L.Along.Z);
				var kinds = new[] { SpeciesId.Mahogany, SpeciesId.Mahogany, SpeciesId.Obeche, SpeciesId.Mahogany };
				for (int i = 0; i < kinds.Length; i++)
				{
					var (x, z) = L.World(-4 - i * 0.86f, 0);
					_forest.DemoAddFloating(new LogBody(kinds[i], x, z, yaw, 6, 0.42f));
				}
				_loopStep++; _loopAt = 0; GD.Print("[loopdemo] four logs afloat in the bay");
				break;
			}
			case 1 when _loopAt > 2:
				ToggleBuild();
				foreach (var spot in Rafts.Spots(_forest.Logs, _builder.Lashings)) _builder.AddLashing(spot, 1);
				GD.Print($"[loopdemo] {_builder.Lashings.Count} lashings");
				_loopStep++; _loopAt = 0;
				break;
			case 2 when _loopAt > 2:
				if (!_builder.TryLaunch()) { GD.Print("[loopdemo] could not launch"); GetTree().Quit(1); }
				Engine.TimeScale = 5;
				_loopStep++; _loopAt = 0;
				break;
			case 3:
			{
				var r = _world.Course;
				int rep = (int)(_loopAt / 10);
				if (rep != _loopReport)
				{
					_loopReport = rep;
					GD.Print($"[loopdemo] t={_loopAt:0}s s={r.Project(_raft.Sim.X, _raft.Sim.Z).S:0} speed={_raft.Sim.Speed:0.00} parts={_raft.Sim.Parts.Count} grounded={_raft.Sim.Grounded} fps={Engine.GetFramesPerSecond():0}");
				}
				if (_shot == "ride" && _capturePath != null && r.Project(_raft.Sim.X, _raft.Sim.Z).S > 1000) { Engine.TimeScale = 1; Capture(); _loopStep = 99; break; }
				if (_hud.CardOpen) { _loopStep++; _loopAt = 0; }
				if (_loopAt > 1500) { GD.Print("[loopdemo] never arrived"); GetTree().Quit(1); }
				break;
			}
			case 4 when _loopAt > 1:
				_loopStep++;
				if (_capturePath != null) Capture(); else GetTree().Quit();
				break;
		}
	}

	private string? Arg(string name) => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith($"--{name}="))?.Split('=', 2)[1];

	private void Capture()
	{
		if (_captured) return;
		_captured = true;
		var r = _world.Course;
		switch (_shot)
		{
			case "over":
			{
				// Above the forest landing, looking down the chute to the bay.
				var L = _world.Landing;
				var (cx, cz) = L.World(30, -30); var (lx, lz) = L.World(6, 0);
				_camera.Target = null;
				_camera.GlobalPosition = new Vector3(cx, _world.Course.GroundAt(cx, cz) + 48, cz);
				_camera.LookAt(new Vector3(lx, L.Eta, lz), Vector3.Up);
				break;
			}
			case "axe":
				// Close on Kito ashore, from his right front: the axe in his hand.
				_camera.Distance = 2.2f; _camera.OrbitPitch = -0.15f; _camera.SetYaw(_forest.Yaw + (Arg("side") == "left" ? -1 : 1) * MathF.PI / 2);
				if (Arg("pose") is { } pose) _forest.DemoPose("AxeChop", float.Parse(pose, System.Globalization.CultureInfo.InvariantCulture));
				break;
			case "front":
				_camera.Distance = 2.6f; _camera.HoldOrbit = true; _camera.OrbitYaw = 2.6f; _camera.OrbitPitch = -0.45f;
				break;
			case "side":
				// Close beside the canoe, looking at Kito (follows the canoe while the timer runs).
				_camera.Distance = 3.2f; _camera.HoldOrbit = true; _camera.OrbitYaw = 1.3f; _camera.OrbitPitch = -0.12f;
				break;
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
