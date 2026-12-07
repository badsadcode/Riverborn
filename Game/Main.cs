using System.Linq;
using BadWorld.Godot;
using Godot;
using Riverborn.BadWorldLink;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.Player;
using Riverborn.World;

namespace Riverborn;

/// <summary>
/// G0 test scene: Kito on a patch of red laterite by a placeholder river, under the full Forward+ stack.
/// Keys 1–9 play his work clips. Command line (after `--`): `--low` for the Low preset, the BadWORLD switches (see RbBadWorld),
/// `--capture path.png` to save a screenshot after a few seconds and quit (used to check builds headlessly).
/// </summary>
public partial class Main : Node3D
{
	private static readonly string[] DemoClips =
		{ "Idle", "Walk", "Run", "SweepOar", "PoleRaft", "AxeChop", "Saw", "Swim", "Wave" };

	private KitoModel _kito = null!;
	private Label _hud = null!;
	private string? _capturePath;
	private double _clock;

	public override void _Ready()
	{
		if (BadWorldExporter.FromCommandLine() is { } export)
		{
			RbBadWorld.Export(export);
			GetTree().Quit();
			return;
		}

		var args = OS.GetCmdlineUserArgs();
		var quality = Quality.FromArgs(args);
		int ci = System.Array.IndexOf(args, "--capture");
		if (ci >= 0 && ci + 1 < args.Length) _capturePath = args[ci + 1];

		var env = new EnvironmentRig { Name = "Environment" };
		AddChild(env);
		env.Build(quality);
		EnvironmentRig.ApplyViewport(GetViewport(), quality);

		RbBadWorld.Load(); // Tom's BadWORLD changes, before anything is generated
		AddChild(new TestBankView { Name = "TestBank" });

		var (start, clip) = RbBadWorld.ResolveKitoStart();
		_kito = new KitoModel { Name = "Kito", StartClip = clip, Transform = start };
		AddChild(_kito);
		AddChild(new BadWorldPlaced { Name = "BadWorldPlaced", Make = RbBadWorld.Make });
		if (System.Array.IndexOf(args, "--badworldtest") >= 0) _ = RbBadWorld.RunTest(this);

		AddChild(new OrbitCamera { Name = "Camera", Target = _kito, Current = true });

		var layer = new CanvasLayer();
		_hud = new Label { Position = new Vector2(16, 12) };
		_hud.AddThemeFontSizeOverride("font_size", 18);
		_hud.AddThemeColorOverride("font_outline_color", Colors.Black);
		_hud.AddThemeConstantOverride("outline_size", 6);
		layer.AddChild(_hud);
		AddChild(layer);
		UpdateHud(quality);
		GD.Print($"Riverborn G0: quality {quality.Name}, Kito has {_kito.Clips.Count} clips");
	}

	private void UpdateHud(Quality q) =>
		_hud.Text = $"Riverborn · G0 · {q.Name}\n" +
					string.Join("  ", DemoClips.Select((c, i) => $"{i + 1} {c}")) +
					"\nright mouse: orbit · wheel: zoom";

	public override void _UnhandledInput(InputEvent e)
	{
		if (e is InputEventKey { Pressed: true, Echo: false } k)
		{
			int n = (int)k.PhysicalKeycode - (int)Key.Key1;
			if (n >= 0 && n < DemoClips.Length) _kito.Play(DemoClips[n]);
			if (k.PhysicalKeycode == Key.Escape) GetTree().Quit();
		}
	}

	public override void _Process(double delta)
	{
		_clock += delta;
		if (_capturePath != null && _clock > 4.0)
		{
			var img = GetViewport().GetTexture().GetImage();
			img.SavePng(_capturePath);
			GD.Print($"Captured {_capturePath}");
			GetTree().Quit();
			_capturePath = null;
		}
	}
}
