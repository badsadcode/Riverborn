using System.Linq;
using Godot;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.Player;
using Riverborn.World;

namespace Riverborn;

/// <summary>
/// G0 test scene: Kito on a patch of red laterite by a placeholder river, under the full Forward+ stack.
/// Keys 1–9 play his work clips. Command line (after `--`): `--low` for the Low preset,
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
		var args = OS.GetCmdlineUserArgs();
		var quality = Quality.FromArgs(args);
		int ci = System.Array.IndexOf(args, "--capture");
		if (ci >= 0 && ci + 1 < args.Length) _capturePath = args[ci + 1];

		var env = new EnvironmentRig { Name = "Environment" };
		AddChild(env);
		env.Build(quality);
		EnvironmentRig.ApplyViewport(GetViewport(), quality);

		BuildPlaceholderGround();

		_kito = new KitoModel { Name = "Kito" };
		AddChild(_kito);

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

	/// <summary>Stand-in world until G1 brings the real river: a laterite bank, a strip of brown water, a few "trunks".</summary>
	private void BuildPlaceholderGround()
	{
		var laterite = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.27f, 0.16f), Roughness = 0.95f };
		AddChild(new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(60, 60) },
			MaterialOverride = laterite,
		});

		var water = new StandardMaterial3D
		{
			AlbedoColor = new Color(0.24f, 0.25f, 0.15f), Roughness = 0.05f, Metallic = 0.1f,
		};
		AddChild(new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(60, 14) },
			MaterialOverride = water,
			Position = new Vector3(0, 0.02f, -12f),
		});

		var bark = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.28f, 0.2f), Roughness = 0.9f };
		var leaves = new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.35f, 0.12f), Roughness = 0.8f };
		var rng = new RandomNumberGenerator { Seed = 1900 };
		for (int i = 0; i < 14; i++)
		{
			var p = new Vector3(rng.RandfRange(-22, 22), 0, rng.RandfRange(3, 22));
			float h = rng.RandfRange(8, 18);
			AddChild(new MeshInstance3D
			{
				Mesh = new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.45f, Height = h },
				MaterialOverride = bark, Position = p + new Vector3(0, h / 2, 0),
			});
			AddChild(new MeshInstance3D
			{
				Mesh = new SphereMesh { Radius = h * 0.3f, Height = h * 0.4f },
				MaterialOverride = leaves, Position = p + new Vector3(0, h, 0),
			});
		}
	}
}
