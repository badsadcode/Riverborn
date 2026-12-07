using Godot;
using Riverborn.BadWorldLink;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>Draws <see cref="TestBank"/>: the ground from its height function, the water, and the trees after Tom's BadWORLD changes.</summary>
public partial class TestBankView : Node3D
{
    private static StandardMaterial3D? _bark, _leaves;

    public override void _Ready()
    {
        AddChild(BuildGround());
        AddChild(new MeshInstance3D
        {
            Name = "Water",
            Mesh = new PlaneMesh { Size = new Vector2(TestBank.Size, 2 * TestBank.RiverHalfWidth + 4) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.25f, 0.15f), Roughness = 0.05f, Metallic = 0.1f },
            Position = new Vector3(0, TestBank.WaterLevel, TestBank.RiverZ),
        });

        var trees = new Node3D { Name = "Trees" };
        AddChild(trees);
        for (int i = 0; i < TestBank.TreeCount; i++)
            if (RbBadWorld.ResolveTree(TestBank.Tree(i)) is { } xf)
            {
                var tree = MakeTree();
                tree.Name = $"Tree_{i}";
                tree.Transform = xf;
                trees.AddChild(tree);
            }
    }

    /// <summary>The placeholder tree, <see cref="TestBank.TreeModelHeight"/> tall, pivot at the foot.</summary>
    public static Node3D MakeTree()
    {
        _bark ??= new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.28f, 0.2f), Roughness = 0.9f };
        _leaves ??= new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.35f, 0.12f), Roughness = 0.8f };
        float h = TestBank.TreeModelHeight;
        var root = new Node3D();
        root.AddChild(new MeshInstance3D
        {
            Name = "Trunk", Mesh = new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.45f, Height = h, Material = _bark },
            Position = new Vector3(0, h / 2, 0),
        });
        root.AddChild(new MeshInstance3D
        {
            Name = "Crown", Mesh = new SphereMesh { Radius = h * 0.3f, Height = h * 0.4f, Material = _leaves },
            Position = new Vector3(0, h, 0),
        });
        return root;
    }

    private static MeshInstance3D BuildGround()
    {
        const int n = 120; // cells per side (0.5 m)
        float half = TestBank.Size / 2, step = TestBank.Size / n;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int j = 0; j <= n; j++)
        for (int i = 0; i <= n; i++)
        {
            float x = -half + i * step, z = -half + j * step;
            st.SetUV(new Vector2(i, j) / n);
            st.AddVertex(new Vector3(x, TestBank.Height(x, z), z));
        }
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
            st.AddIndex(a); st.AddIndex(b); st.AddIndex(c);
            st.AddIndex(b); st.AddIndex(d); st.AddIndex(c);
        }
        st.GenerateNormals();
        return new MeshInstance3D
        {
            Name = "Ground",
            Mesh = st.Commit(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.27f, 0.16f), Roughness = 0.95f },
        };
    }
}
