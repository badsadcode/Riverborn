using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Riverborn.Core;

namespace Riverborn.Forest;

/// <summary>
/// One great tree of the landing's stand: Tom's model for its species scaled to the tree's height, the notch and back
/// cut drawn as dark wedges as they deepen, the fall (pivoting on its hinge toward the notch), and the stump.
/// Iroko, obeche and ebony borrow kapok, musanga and fig bodies until the packs have them.
/// </summary>
public partial class StandTreeView : Node3D
{
    public StandTree Tree = null!;
    /// <summary>Radius of the trunk as drawn (m), measured from the model at a little above the root flare.</summary>
    public float TrunkRadius { get; private set; } = 0.45f;

    /// <summary>
    /// The trunk's radius in model units: the median distance from the axis of the bark vertices between 15 % and 22 %
    /// of the tree's height (above the roots, below the crown).
    /// </summary>
    private static float MeasureTrunk(Node3D model, float height)
    {
        var mi = model as MeshInstance3D ?? model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault();
        if (mi?.Mesh == null) return 0.45f;
        var d = new List<float>();
        var verts = (Vector3[])mi.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex];
        foreach (var v in verts)
            if (v.Y > height * 0.15f && v.Y < height * 0.22f) d.Add(new Vector2(v.X, v.Z).Length());
        if (d.Count < 4) return 0.45f;
        d.Sort();
        return d[d.Count / 2] * 1.05f;
    }
    private Node3D _tilt = null!, _model = null!;
    private MeshInstance3D _notch = null!, _back = null!, _stump = null!;
    private float _ground;

    private static readonly Dictionary<SpeciesId, (string File, float Height)> Bodies = new()
    {
        [SpeciesId.Mahogany] = ("Rainforest/Trees/African_Mahogany_C.glb", 12.43f),
        [SpeciesId.Iroko] = ("Rainforest/Trees/Kapok_C.glb", 13.98f),
        [SpeciesId.Obeche] = ("Riverbank/Trees/Umbrella_Musanga_C.glb", 9.75f),
        [SpeciesId.Ebony] = ("Rainforest/Trees/Rainforest_Fig_B.glb", 7.64f),
    };

    public void Build(StandTree tree, float ground)
    {
        Tree = tree;
        _ground = ground;
        Position = new Vector3(tree.X, ground, tree.Z);
        _tilt = new Node3D { Name = "Tilt" };
        AddChild(_tilt);
        var (file, h) = Bodies[tree.Species];
        _model = GD.Load<PackedScene>("res://Assets/Vegetation/" + file).Instantiate<Node3D>();
        float scale = tree.Height / h;
        // Scaled up to great-tree height the trunks came out 0.9–1.3 m in radius (logs 2 m thick that no lever could
        // move). Keep the height, narrow the model sideways (at most to 55 %) so the trunk is ~0.6 m: a slender
        // emergent, which suits mahogany and iroko, and the roots shrink with it.
        float measured = MeasureTrunk(_model, h) * scale;
        float target = tree.Species == SpeciesId.Ebony ? 0.42f : 0.6f;
        float narrow = Math.Clamp(target / measured, 0.55f, 1f);
        _model.Scale = new Vector3(scale * narrow, scale, scale * narrow);
        TrunkRadius = Math.Clamp(measured * narrow, 0.3f, 0.8f);
        Tree = tree with { R = TrunkRadius }; // blaze, cuts and stump on the trunk as drawn
        // Sink the root flare a little into the ground (the scaled-up roots stood proud on slopes).
        Position -= new Vector3(0, 0.1f * scale, 0);
        _model.RotationDegrees = new Vector3(0, tree.Id * 53, 0);
        _tilt.AddChild(_model);
        // A pale blaze cut in the bark: these are the trees worth taking (brief: "choose your trees").
        var sp = Species.All[tree.Species];
        _tilt.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.35f, 0.5f, 0.05f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(sp.Wood.R, sp.Wood.G, sp.Wood.B).Lightened(0.35f), Roughness = 0.9f },
            Position = new Vector3(0, 1.5f, Tree.R + 0.08f),
        });
        var dark = new StandardMaterial3D { AlbedoColor = new Color(sp.Wood.R, sp.Wood.G, sp.Wood.B) * 0.8f, Roughness = 0.95f };
        _notch = new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(0.8f, 0.45f, 1) }, MaterialOverride = dark, Visible = false };
        _back = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.9f, 0.06f, 1) }, MaterialOverride = dark, Visible = false };
        _tilt.AddChild(_notch);
        _tilt.AddChild(_back);
        _stump = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = Tree.R, BottomRadius = Tree.R * 1.25f, Height = 0.75f, Material = new StandardMaterial3D { AlbedoColor = new Color(sp.Bark.R, sp.Bark.G, sp.Bark.B), Roughness = 0.9f } },
            Position = new Vector3(0, 0.37f, 0), Visible = false,
        };
        AddChild(_stump);
    }

    /// <summary>Draw the cuts at hinge height: the notch on the fall side, the back cut opposite.</summary>
    public void ShowCuts(Felling f)
    {
        const float hinge = 0.7f;
        if (f.NotchAngle is float a)
        {
            float depth = Tree.R * 0.45f * f.NotchDepth;
            _notch.Visible = f.NotchDepth > 0;
            _notch.Transform = new Transform3D(new Basis(Vector3.Up, a) * new Basis(Vector3.Right, -MathF.PI / 2).Scaled(new Vector3(1, depth / 0.45f * 2.2f, 0.25f)),
                new Vector3(MathF.Sin(a) * (Tree.R - depth * 0.5f), hinge, MathF.Cos(a) * (Tree.R - depth * 0.5f)));
        }
        if (f.BackAngle is float b)
        {
            float depth = Tree.R * 0.6f * MathF.Min(1, f.BackDepth);
            _back.Visible = true;
            _back.Transform = new Transform3D(new Basis(Vector3.Up, b).Scaled(new Vector3(1, 1, depth)),
                new Vector3(MathF.Sin(b) * (Tree.R - depth * 0.5f), hinge + 0.06f, MathF.Cos(b) * (Tree.R - depth * 0.5f)));
        }
    }

    /// <summary>Tip toward <paramref name="fallAngle"/> by θ (0 standing, π/2 lying).</summary>
    public void Tip(float fallAngle, float theta)
    {
        var axis = new Vector3(MathF.Cos(fallAngle), 0, -MathF.Sin(fallAngle)); // rotating +Y about this tips it toward the fall
        _tilt.Basis = new Basis(axis, theta);
        _tilt.Position = new Vector3(0, 0.7f, 0) - _tilt.Basis * new Vector3(0, 0.7f, 0); // pivot on the hinge
        _stump.Visible = theta > 0.05f;
    }

    /// <summary>Crown trimmed: the lying tree is replaced by its log (drawn by <see cref="LogView"/>).</summary>
    public void Limbed() => _tilt.Visible = false;
}

/// <summary>A log: a bark cylinder with end grain, following its <see cref="LogBody"/> (rolling as it moves).</summary>
public partial class LogView : Node3D
{
    public LogBody Log = null!;
    private static readonly Dictionary<SpeciesId, (StandardMaterial3D Bark, StandardMaterial3D Wood)> Mats = new();

    public void Build(LogBody log)
    {
        Log = log;
        if (!Mats.TryGetValue(log.Species, out var m))
        {
            var sp = Species.All[log.Species];
            Mats[log.Species] = m = (new StandardMaterial3D { AlbedoColor = new Color(sp.Bark.R, sp.Bark.G, sp.Bark.B), Roughness = 0.9f },
                                     new StandardMaterial3D { AlbedoColor = new Color(sp.Wood.R, sp.Wood.G, sp.Wood.B), Roughness = 0.8f });
        }
        AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = log.R, BottomRadius = log.R, Height = log.Len, RadialSegments = 12, Rings = 1, Material = m.Bark, CapTop = false, CapBottom = false } });
        foreach (int end in new[] { -1, 1 })
            AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = log.R * 0.97f, BottomRadius = log.R * 0.97f, Height = 0.02f, RadialSegments = 12, Material = m.Wood }, Position = new Vector3(0, end * log.Len / 2, 0) });
        // A stripe of bare wood shows the log turning as it rolls.
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.12f, log.Len * 0.9f, 0.02f), Material = m.Wood }, Position = new Vector3(0, 0, log.R) });
        Sync();
    }

    public void Sync()
    {
        // Local +Y (the cylinder) → the log's axis, tilted by its pitch; then its own roll about that axis.
        // Rolling toward +perp turns the top toward +perp, which is a NEGATIVE turn about the axis (axis × up = −perp).
        var b = new Basis(Vector3.Up, Log.Yaw) * new Basis(Vector3.Right, MathF.PI / 2 - Log.Pitch) * new Basis(Vector3.Up, -Log.Roll);
        Transform = new Transform3D(b, new Vector3(Log.X, Log.Y, Log.Z));
        Visible = Log.State != LogState.Sunk;
    }
}

public static class ForestProps
{
    private static StandardMaterial3D? _skid, _vine;

    /// <summary>A skid laid as a rail.</summary>
    public static Node3D Skid(Skid k, float y0, float y1)
    {
        _skid ??= new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.36f, 0.24f), Roughness = 0.85f };
        var a = new Vector3(k.X1, y0 + 0.07f, k.Z1); var b = new Vector3(k.X2, y1 + 0.07f, k.Z2);
        var mid = (a + b) / 2; var dir = (b - a).Normalized();
        var basis = Basis.LookingAt(dir, Vector3.Up, true) * new Basis(Vector3.Right, MathF.PI / 2);
        return new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = (b - a).Length(), RadialSegments = 6, Material = _skid }, Transform = new Transform3D(basis, mid) };
    }

    /// <summary>The skid pile: thin poles stacked by the top of the chute.</summary>
    public static Node3D Pile(int count, float yaw)
    {
        _skid ??= new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.36f, 0.24f), Roughness = 0.85f };
        var root = new Node3D();
        for (int i = 0; i < count; i++)
        {
            int row = i < 4 ? 0 : i < 7 ? 1 : 2;
            int col = i < 4 ? i : i < 7 ? i - 4 : i - 7;
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = 3, RadialSegments = 6, Material = _skid },
                Transform = new Transform3D(new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, MathF.PI / 2), new Vector3(0, 0.07f + row * 0.13f, (col - 1.5f + row * 0.5f) * 0.15f).Rotated(Vector3.Up, yaw)),
            });
        }
        return root;
    }

    /// <summary>The vine boom: short floating poles chained round the river side of the bay.</summary>
    public static Node3D Boom(Landing l, float eta)
    {
        _vine ??= new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.28f, 0.17f), Roughness = 0.9f };
        var root = new Node3D { Name = "Boom" };
        var (bx, bz, r) = l.Bay;
        // An arc from the bank upstream of the bay round to the bank downstream, through the river side.
        var pts = new List<Vector3>();
        for (int i = 0; i <= 14; i++)
        {
            float a = MathF.PI * i / 14;             // 0: upstream bank, π: downstream bank
            float u = -7 - (r + 1) * MathF.Sin(a);   // out into the river
            float v = -(r + 1) * MathF.Cos(a);
            var (x, z) = l.World(u + 7 * MathF.Pow(MathF.Cos(a), 2), v);
            pts.Add(new Vector3(x, eta + 0.05f, z));
        }
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[i + 1];
            var basis = Basis.LookingAt((b - a).Normalized(), Vector3.Up, true) * new Basis(Vector3.Right, MathF.PI / 2);
            root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.12f, Height = (b - a).Length() * 0.95f, RadialSegments = 6, Material = _vine }, Transform = new Transform3D(basis, (a + b) / 2) });
        }
        return root;
    }
}
