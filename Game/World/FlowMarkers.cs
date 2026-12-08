using System;
using Godot;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>
/// The current made visible (Tom: "the player should be able to visually identify the current"): leaves, twigs and
/// flecks of foam drifting on the surface around <see cref="Focus"/>, each carried by the river field's real flow.
/// They race past in the fast water, crawl in slack water, turn in eddies and come to rest in the shallows. Foam is
/// likelier where the water is fast; twigs line up with the flow. One MultiMesh with per-instance colours.
/// </summary>
public partial class FlowMarkers : MultiMeshInstance3D
{
    public RiverWorld World = null!;
    public Vector3 Focus;
    public int Count = 600;
    public float Radius = 70;

    private enum Kind { Leaf, Twig, Foam }
    private struct Bit { public float X, Z, Yaw, Age, Life, Size; public Kind Kind; public Color Color; public float Spin; }
    private Bit[] _bits = Array.Empty<Bit>();
    private readonly RandomNumberGenerator _rng = new() { Seed = 1900 };
    private bool _started;

    public override void _Ready()
    {
        // A soft oval: foam reads as froth, leaves as leaves, not as paper squares.
        const int n = 64;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float u = (x + 0.5f) / n * 2 - 1, v = (y + 0.5f) / n * 2 - 1;
            float d = MathF.Sqrt(u * u + v * v);
            float a = Math.Clamp((1 - d) * 3.5f, 0, 1);
            img.SetPixel(x, y, new Color(1, 1, 1, a));
        }
        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, Roughness = 0.75f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass,
        };
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
            Mesh = new PlaneMesh { Size = Vector2.One, Material = mat },
        };
        CastShadow = ShadowCastingSetting.Off;
        GIMode = GIModeEnum.Disabled;
    }

    private void Spawn(ref Bit b, bool anywhere)
    {
        var f = World.Field;
        for (int tries = 0; tries < 30; tries++)
        {
            // Mostly upstream of the focus (they drift toward the player), sometimes anywhere around.
            float a = _rng.Randf() * Mathf.Tau, r = Radius * MathF.Sqrt(_rng.Randf());
            float x = Focus.X + MathF.Cos(a) * r, z = Focus.Z + MathF.Sin(a) * r;
            if (!f.Contains(x, z) || f.Sample(f.Depth, x, z) < 0.3f) continue;
            float vx = f.Sample(f.VelX, x, z), vz = f.Sample(f.VelZ, x, z), speed = MathF.Sqrt(vx * vx + vz * vz);
            // Foam belongs to fast water; leaves and twigs are everywhere (fewer in the fastest water: swept on).
            float pFoam = Math.Clamp((speed - 0.6f) * 0.9f + f.Sample(f.Foam, x, z), 0, 0.85f);
            b.Kind = _rng.Randf() < pFoam ? Kind.Foam : _rng.Randf() < 0.3f ? Kind.Twig : Kind.Leaf;
            if (b.Kind != Kind.Foam && _rng.Randf() < speed * 0.25f) continue;
            b.X = x; b.Z = z;
            b.Yaw = _rng.Randf() * Mathf.Tau;
            b.Spin = _rng.RandfRange(-0.6f, 0.6f);
            b.Age = anywhere ? _rng.Randf() * 10 : 0;
            b.Life = _rng.RandfRange(25, 70);
            b.Size = b.Kind switch { Kind.Foam => _rng.RandfRange(0.2f, 0.5f), Kind.Twig => _rng.RandfRange(0.35f, 0.7f), _ => _rng.RandfRange(0.18f, 0.32f) };
            b.Color = b.Kind switch
            {
                Kind.Foam => new Color(0.86f, 0.85f, 0.80f, 0.75f),
                Kind.Twig => new Color(0.30f, 0.22f, 0.14f) * _rng.RandfRange(0.8f, 1.2f),
                _ => _rng.Randf() < 0.5f ? new Color(0.28f, 0.42f, 0.13f) * _rng.RandfRange(0.8f, 1.15f) : new Color(0.55f, 0.38f, 0.16f) * _rng.RandfRange(0.8f, 1.15f),
            };
            return;
        }
        b.Life = 0; // nowhere wet nearby (ashore, far from the river): try again next frame
    }

    public override void _Process(double delta)
    {
        if (World?.Field == null) return;
        if (_bits.Length != Count) { _bits = new Bit[Count]; Multimesh.InstanceCount = Count; _started = false; } // Count may be set after _Ready (Low preset)
        float dt = (float)delta;
        var f = World.Field;
        float clock = (float)Time.GetTicksMsec() / 1000f;
        var mm = Multimesh;
        for (int i = 0; i < _bits.Length; i++)
        {
            ref var b = ref _bits[i];
            b.Age += dt;
            float dx = b.X - Focus.X, dz = b.Z - Focus.Z;
            if (!_started || b.Age > b.Life || dx * dx + dz * dz > Radius * Radius * 1.3f) Spawn(ref b, !_started);
            if (b.Life <= 0 || !f.Contains(b.X, b.Z)) { mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * 0.001f), Vector3.Down * 1000)); continue; }
            float vx = f.Sample(f.VelX, b.X, b.Z), vz = f.Sample(f.VelZ, b.X, b.Z), depth = f.Sample(f.Depth, b.X, b.Z);
            float speed = MathF.Sqrt(vx * vx + vz * vz);
            if (depth > 0.08f) { b.X += vx * dt; b.Z += vz * dt; }  // stranded in the shallows: it stays
            // Twigs and leaves line up with the current a little; foam turns slowly on its own.
            if (b.Kind == Kind.Twig && speed > 0.05f) b.Yaw = Mathf.LerpAngle(b.Yaw, MathF.Atan2(vx, vz), Math.Clamp(dt * speed, 0, 1));
            else b.Yaw += b.Spin * dt * (0.3f + speed);
            float eta = f.Sample(f.Eta, b.X, b.Z);
            float wave = SurfaceWaves.Height(b.X, b.Z, clock, vx, vz, depth, f.Sample(f.Eddy, b.X, b.Z));
            float fade = MathF.Min(1, MathF.Min(b.Age * 0.5f, (b.Life - b.Age) * 0.5f));
            float sx = b.Size * fade, sz = b.Kind == Kind.Twig ? 0.06f * fade : b.Size * (b.Kind == Kind.Leaf ? 0.6f : 0.8f) * fade;
            var basis = new Basis(Vector3.Up, b.Yaw).Scaled(new Vector3(b.Kind == Kind.Twig ? 0.06f * fade : sx, 1, b.Kind == Kind.Twig ? b.Size * fade : sz));
            mm.SetInstanceTransform(i, new Transform3D(basis, new Vector3(b.X, eta + wave + 0.02f, b.Z)));
            mm.SetInstanceColor(i, b.Color);
        }
        _started = true;
    }
}
