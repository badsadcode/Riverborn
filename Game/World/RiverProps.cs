using System;
using Godot;
using Riverborn.BadWorldLink;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>
/// Placeholder props along the river: rocks and snags (fallen trees) where the course puts its obstacles, the forest
/// landing (a pole with a red cloth, as in the browser version) and Bosambe, the village. Real art comes later.
/// Every prop has one placement function (used by the game AND the BadWORLD export) and a model built at unit size,
/// so BadWORLD can move, turn, scale or swap it (Game/BadWorld/RbBadWorld.cs).
/// </summary>
public partial class RiverProps : Node3D
{
    public const int HutCount = 7;
    private readonly RiverWorld? _w;
    public RiverProps() { }
    public RiverProps(RiverWorld w) => _w = w;

    private static StandardMaterial3D? _stone, _wood, _wall, _thatch, _pole, _cloth;
    private static StandardMaterial3D Mat(ref StandardMaterial3D? m, Color c, float rough = 0.85f) =>
        m ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    public override void _Ready()
    {
        if (_w == null) return;
        var r = _w.Course;
        foreach (var o in r.Obstacles)
            if (RbBadWorld.ObstacleDrawn(r, o) is { } xf)
            {
                var m = o.Kind == RiverCourse.ObstacleKind.Rock ? MakeRock() : MakeSnag();
                m.Name = $"{o.Kind}_{o.Index}";
                m.Transform = xf;
                AddChild(m);
            }
        var landing = MakeLanding();
        landing.Transform = RbBadWorld.ResolveLanding(r);
        AddChild(landing);
        for (int i = 0; i < HutCount; i++)
            if (RbBadWorld.ResolveHut(r, i) is { } xf)
            {
                var hut = MakeHut();
                hut.Name = $"Hut_{i}";
                hut.Transform = xf;
                AddChild(hut);
            }
    }

    // ------------------------------------------------------------------ placement (game and export)

    public static Vector3 OnBank(RiverCourse r, float s, int side, float beyond)
    {
        var (x, z) = r.PointAt(s, side * (r.At(s).Width / 2 + beyond));
        return new Vector3(x, r.GroundAt(x, z), z);
    }

    /// <summary>
    /// Where an obstacle's model goes. Rocks: a random heading, scaled by their radius (the model is 1 m). Snags: the
    /// trunk (+Z) runs from the water toward their bank and downstream; unscaled.
    /// </summary>
    public static Transform3D ObstacleTransform(RiverCourse r, RiverCourse.Obstacle o)
    {
        var p = r.Project(o.X, o.Z);
        float eta = r.NormalSurfaceAt(p.S);
        if (o.Kind == RiverCourse.ObstacleKind.Rock)
            return new Transform3D(new Basis(Vector3.Up, Core.Noise.Hash01(r.Seed, o.Index, 9) * Mathf.Tau).Scaled(Vector3.One * o.R), new Vector3(o.X, eta - 0.1f, o.Z));
        float toBank = MathF.Sign(p.N == 0 ? 1 : p.N);
        var c = p.Sample;
        var across = new Vector3(MathF.Cos(c.Theta), 0, -MathF.Sin(c.Theta)) * toBank;
        var dir = (across * 0.8f + new Vector3(o.DX, 0, o.DZ) * 0.6f).Normalized();
        return new Transform3D(Basis.LookingAt(dir, Vector3.Up, true), new Vector3(o.X, eta - 0.15f, o.Z));
    }

    /// <summary>The forest landing's pole, on its bank, a little back from the water.</summary>
    public static Transform3D LandingTransform(RiverCourse r) =>
        new(Basis.Identity, OnBank(r, r.Forest.S, r.Forest.Side, 2.5f));

    /// <summary>Hut i of Bosambe: along the village's bank, each from its own seed.</summary>
    public static Transform3D HutTransform(RiverCourse r, int i)
    {
        float s = r.Village.S - 30 + i * 11 + 4 * Core.Noise.Hash01(r.Seed, i, 21);
        var p = OnBank(r, s, r.Village.Side, 12 + 10 * Core.Noise.Hash01(r.Seed, i, 22));
        return new Transform3D(new Basis(Vector3.Up, Core.Noise.Hash01(r.Seed, i, 23) * Mathf.Tau), p);
    }

    // ------------------------------------------------------------------ models (unit size, pivot on the ground)

    /// <summary>A boulder of radius 1 m, mostly under water.</summary>
    public static Node3D MakeRock()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 1, Height = 1.3f, RadialSegments = 10, Rings = 6, Material = Mat(ref _stone, new Color(0.30f, 0.28f, 0.25f), 0.7f) },
            Scale = new Vector3(1.0f, 0.9f, 1.25f),
        });
        return root;
    }

    /// <summary>A fallen tree, half sunk: the trunk runs along +Z toward the bank, with a few broken limbs.</summary>
    public static Node3D MakeSnag()
    {
        var wood = Mat(ref _wood, new Color(0.30f, 0.23f, 0.16f));
        const float len = 11f;
        var root = new Node3D();
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.28f, BottomRadius = 0.4f, Height = len, Material = wood, RadialSegments = 8 },
            RotationDegrees = new Vector3(90 - 6, 0, 0),
            Position = new Vector3(0, 0.2f, len / 2 - 1.5f),
        });
        for (int b = 0; b < 3; b++)
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.12f, Height = 2.2f, Material = wood, RadialSegments = 6 },
                Position = new Vector3(b % 2 == 0 ? 0.6f : -0.6f, 0.7f, -1f + b * 2.2f),
                RotationDegrees = new Vector3(20, 0, b % 2 == 0 ? -40 : 40),
            });
        return root;
    }

    /// <summary>The landing marker: a pole with a red cloth, visible from downstream.</summary>
    public static Node3D MakeLanding()
    {
        var root = new Node3D { Name = "ForestLanding" };
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.07f, Height = 4.5f, Material = Mat(ref _pole, new Color(0.4f, 0.3f, 0.2f)) },
            Position = new Vector3(0, 2.25f, 0),
        });
        _cloth ??= new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.08f, 0.06f), Roughness = 0.9f, EmissionEnabled = true, Emission = new Color(0.25f, 0.02f, 0.01f) };
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.7f, 1.0f), Material = _cloth }, Position = new Vector3(0, 4.0f, 0.5f) });
        return root;
    }

    /// <summary>A round hut with a conical thatch roof. Placeholder.</summary>
    public static Node3D MakeHut()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 2.2f, BottomRadius = 2.3f, Height = 2.2f, Material = Mat(ref _wall, new Color(0.55f, 0.36f, 0.22f)) }, Position = new Vector3(0, 1.0f, 0) });
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 3.0f, Height = 2.4f, Material = Mat(ref _thatch, new Color(0.62f, 0.52f, 0.30f), 0.95f) }, Position = new Vector3(0, 3.3f, 0) });
        return root;
    }
}
