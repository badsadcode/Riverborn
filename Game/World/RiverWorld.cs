using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>
/// The one seamless world (PLAN.md idea 1): the river course, its baked field, and the ground and water streamed in
/// chunks around <see cref="Focus"/> (the canoe, later Kito on foot). Near chunks (64 m) come in four levels of detail;
/// beyond them one coarse "far" mesh reaches the mountains, with a hole where the near chunks are.
/// Mesh data is computed on worker threads and turned into Godot meshes on the main thread, a few per frame.
/// </summary>
public partial class RiverWorld : Node3D
{
    public const float ChunkSize = 64f;
    public const float NearRadius = 704f;
    private const float FarSpacing = 8f, FarHalf = 2560f, FarHole = NearRadius - 192f, FarRebuildAfter = 96f;
    private const int MaxUploadsPerFrame = 6, MaxJobs = 8;

    public RiverCourse Course { get; private set; } = null!;
    public RiverField Field { get; private set; } = null!;
    public FieldEnv Env { get; private set; } = null!;
    public FieldTextures Textures { get; private set; } = null!;
    public ShaderMaterial WaterMaterial { get; private set; } = null!;
    public ShaderMaterial TerrainMaterial { get; private set; } = null!;
    public VegetationStreamer Vegetation { get; private set; } = null!;
    /// <summary>Leaves, twigs and foam drifting with the current around the focus.</summary>
    public FlowMarkers Markers { get; private set; } = null!;
    public Landing Landing { get; private set; } = null!;
    /// <summary>The red-cloth pole (BadWORLD's landing marker).</summary>
    public Transform3D LandingPole { get; private set; }

    /// <summary>Where the world is built around (set every frame by whoever the player is).</summary>
    public Vector3 Focus;
    /// <summary>All near chunks within reach are built (for captures and tests).</summary>
    public bool Settled => _pending.Count == 0 && _jobs == 0 && _wanted == _chunks.Count && _farBuilt && Vegetation.Settled;

    private sealed class Chunk { public int Lod; public MeshInstance3D? Ground, Water; public bool Building; }
    private sealed record Built(int Cx, int Cz, int Lod, MeshData Ground, MeshData? Water);
    private sealed record MeshData(Vector3[] V, Vector3[] N, int[] I);

    private readonly Dictionary<(int, int), Chunk> _chunks = new();
    private readonly ConcurrentQueue<Built> _done = new();
    private readonly ConcurrentQueue<(MeshData G, MeshData? W, Vector2 At)> _farDone = new();
    private readonly List<(int, int, int)> _pending = new();
    private int _jobs, _wanted;
    private Node3D _waterRoot = null!;
    private MeshInstance3D? _far, _farWater;
    private Vector2 _farAt = new(float.MaxValue, 0);
    private bool _farBuilding, _farBuilt;

    public void Build(ulong seed = 1900)
    {
        Course = new RiverCourse(seed);
        BadWorldLink.RbBadWorld.ApplyObstacles(Course); // Tom's moved rocks take their eddies along
        // The forest landing follows its BadWORLD marker; its chute is cut into the ground before the field is baked.
        LandingPole = BadWorldLink.RbBadWorld.ResolveLanding(Course);
        var lp = Course.Project(LandingPole.Origin.X, LandingPole.Origin.Z);
        Landing = new Landing(Course, Math.Clamp(lp.S, 60, Course.Length - 60), lp.N >= 0 ? 1 : -1);
        Course.GroundEdits.Add(Landing);
        Field = new RiverField(Course);
        Env = new FieldEnv(Course, Field);
        Textures = new FieldTextures(Field);

        WaterMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/River.gdshader") };
        Textures.Apply(WaterMaterial);
        WaterMaterial.SetShaderParameter("ripple_large", ProceduralTextures.WaterNormals(512, 11, 4, 7f));
        WaterMaterial.SetShaderParameter("ripple_small", ProceduralTextures.WaterNormals(512, 23, 8, 10f));
        WaterMaterial.SetShaderParameter("foam_tex", ProceduralTextures.Foam(512, 37));
        // A brown-green tropical river (brief §10): murkier than River's temperate water.
        WaterMaterial.SetShaderParameter("absorption", new Vector3(0.55f, 0.62f, 0.95f));
        WaterMaterial.SetShaderParameter("scatter_color", new Color(0.16f, 0.14f, 0.07f));
        WaterMaterial.SetShaderParameter("scatter_density", 0.9f);
        WaterMaterial.SetShaderParameter("turbidity", 1.8f);
        SetRocks();

        TerrainMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Terrain.gdshader") };
        TerrainMaterial.SetShaderParameter("shape_tex", Textures.ShapeTex);
        TerrainMaterial.SetShaderParameter("field_origin", new Vector2(Field.OX, Field.OZ));
        TerrainMaterial.SetShaderParameter("field_size", Textures.Size);
        TerrainMaterial.SetShaderParameter("field_cell", Field.Cell);

        // Water meshes are built in field-local coordinates (the shader samples the field with the model position).
        _waterRoot = new Node3D { Name = "Water", Position = new Vector3(Field.OX, 0, Field.OZ) };
        AddChild(_waterRoot);
        AddChild(new RiverProps(this) { Name = "Props" });
        Vegetation = new VegetationStreamer { Name = "Vegetation", World = this };
        AddChild(Vegetation);
        Markers = new FlowMarkers { Name = "FlowMarkers", World = this };
        AddChild(Markers);
    }

    /// <summary>Rocks for the water shader's pillows and hollows (field-local, up to 64).</summary>
    private void SetRocks()
    {
        var rocks = new Godot.Collections.Array<Vector4>();
        var flows = new Godot.Collections.Array<Vector2>();
        foreach (var o in Course.Obstacles)
        {
            if (rocks.Count >= 64) break;
            float top = o.Kind == RiverCourse.ObstacleKind.Rock ? 0.4f : -0.2f;
            rocks.Add(new Vector4(o.X - Field.OX, o.Z - Field.OZ, o.R, top));
            var (fx, fz) = Course.FlowAt(o.X - o.DX * o.R * 2.5f, o.Z - o.DZ * o.R * 2.5f);
            flows.Add(new Vector2(fx, fz));
        }
        WaterMaterial.SetShaderParameter("rocks", rocks);
        WaterMaterial.SetShaderParameter("rock_flow", flows);
        WaterMaterial.SetShaderParameter("rock_count", rocks.Count);
    }

    public override void _Process(double delta)
    {
        if (Course == null) return;
        WaterMaterial.SetShaderParameter("wave_time", (float)Time.GetTicksMsec() / 1000f);
        Vegetation.Focus = Focus;
        Markers.Focus = Focus;
        UpdateChunks();
        UpdateFar();
    }

    // ------------------------------------------------------------------ near chunks

    private static int LodFor(float dist) => dist < 160 ? 1 : dist < 352 ? 2 : dist < 544 ? 4 : 8;

    private void UpdateChunks()
    {
        int r = (int)MathF.Ceiling(NearRadius / ChunkSize);
        int fcx = (int)MathF.Floor(Focus.X / ChunkSize), fcz = (int)MathF.Floor(Focus.Z / ChunkSize);
        var want = new HashSet<(int, int)>();
        _pending.Clear();
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            int cx = fcx + dx, cz = fcz + dz;
            float d = ChunkDistance(cx, cz);
            if (d > NearRadius) continue;
            want.Add((cx, cz));
            int lod = LodFor(d);
            if (!_chunks.TryGetValue((cx, cz), out var c)) _chunks[(cx, cz)] = c = new Chunk { Lod = 0 };
            if (c.Lod != lod && !c.Building) _pending.Add((cx, cz, lod));
        }
        _wanted = want.Count;
        foreach (var key in new List<(int, int)>(_chunks.Keys))
            if (!want.Contains(key) && !_chunks[key].Building) { Free(_chunks[key]); _chunks.Remove(key); }

        _pending.Sort((a, b) => ChunkDistance(a.Item1, a.Item2).CompareTo(ChunkDistance(b.Item1, b.Item2)));
        foreach (var (cx, cz, lod) in _pending)
        {
            if (_jobs >= MaxJobs) break;
            _chunks[(cx, cz)].Building = true;
            _jobs++;
            Task.Run(() => _done.Enqueue(new Built(cx, cz, lod, GroundMesh(cx * ChunkSize, cz * ChunkSize, ChunkSize, lod, 1.5f), WaterMesh(cx * ChunkSize, cz * ChunkSize, ChunkSize, lod))));
        }

        for (int n = 0; n < MaxUploadsPerFrame && _done.TryDequeue(out var b); n++)
        {
            _jobs--;
            if (!_chunks.TryGetValue((b.Cx, b.Cz), out var c)) continue;
            Free(c);
            c.Lod = b.Lod; c.Building = false;
            c.Ground = new MeshInstance3D { Mesh = ToMesh(b.Ground), MaterialOverride = TerrainMaterial, GIMode = b.Lod <= 2 ? GeometryInstance3D.GIModeEnum.Static : GeometryInstance3D.GIModeEnum.Disabled };
            AddChild(c.Ground);
            if (b.Water != null)
            {
                c.Water = new MeshInstance3D { Mesh = ToMesh(b.Water), MaterialOverride = WaterMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, GIMode = GeometryInstance3D.GIModeEnum.Disabled };
                _waterRoot.AddChild(c.Water);
            }
        }
    }

    private float ChunkDistance(int cx, int cz)
    {
        float x = (cx + 0.5f) * ChunkSize, z = (cz + 0.5f) * ChunkSize;
        return new Vector2(x - Focus.X, z - Focus.Z).Length();
    }

    private static void Free(Chunk c)
    {
        c.Ground?.QueueFree(); c.Water?.QueueFree();
        c.Ground = null; c.Water = null;
    }

    /// <summary>A ground grid with normals, and a skirt hanging below its edges (hides cracks between detail levels).</summary>
    private MeshData GroundMesh(float x0, float z0, float size, float step, float skirt)
    {
        int n = (int)(size / step);
        int w = n + 3; // one extra sample each side for normals
        var h = new float[w * w];
        for (int j = 0; j < w; j++)
        for (int i = 0; i < w; i++)
            h[j * w + i] = Course.GroundAt(x0 + (i - 1) * step, z0 + (j - 1) * step);
        int vn = (n + 1) * (n + 1);
        var v = new List<Vector3>(vn + 4 * (n + 1));
        var nm = new List<Vector3>(v.Capacity);
        for (int j = 0; j <= n; j++)
        for (int i = 0; i <= n; i++)
        {
            int k = (j + 1) * w + (i + 1);
            v.Add(new Vector3(x0 + i * step, h[k], z0 + j * step));
            nm.Add(new Vector3(h[k - 1] - h[k + 1], 2 * step, h[k - w] - h[k + w]).Normalized());
        }
        var idx = new List<int>(n * n * 6 + n * 24);
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
            idx.AddRange(new[] { a, b, c, b, d, c });
        }
        // Skirts: each edge's vertices copied downward, joined to the edge.
        void Skirt(Func<int, int> edge, bool flip)
        {
            int start = v.Count;
            for (int t = 0; t <= n; t++)
            {
                var p = v[edge(t)];
                v.Add(new Vector3(p.X, p.Y - skirt, p.Z)); nm.Add(nm[edge(t)]);
            }
            for (int t = 0; t < n; t++)
            {
                int a = edge(t), b = edge(t + 1), c = start + t, d = start + t + 1;
                if (flip) idx.AddRange(new[] { a, c, b, b, c, d }); else idx.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        Skirt(t => t, true);                       // north edge (j = 0)
        Skirt(t => n * (n + 1) + t, false);        // south edge
        Skirt(t => t * (n + 1), false);            // west edge
        Skirt(t => t * (n + 1) + n, true);         // east edge
        return new MeshData(v.ToArray(), nm.ToArray(), idx.ToArray());
    }

    /// <summary>The water surface over this square, in field-local coordinates; null if there's no water here.</summary>
    private MeshData? WaterMesh(float x0, float z0, float size, float step)
    {
        if (x0 + size < Field.OX || z0 + size < Field.OZ || x0 > Field.OX + Field.Nx * Field.Cell || z0 > Field.OZ + Field.Nz * Field.Cell) return null;
        int n = (int)(size / step);
        var v = new Vector3[(n + 1) * (n + 1)];
        var wet = new bool[v.Length];
        bool any = false;
        for (int j = 0; j <= n; j++)
        for (int i = 0; i <= n; i++)
        {
            float x = x0 + i * step, z = z0 + j * step;
            int k = j * (n + 1) + i;
            bool inside = Field.Contains(x, z);
            float eta = inside ? Field.Sample(Field.Eta, x, z) : 0;
            wet[k] = inside && Field.Sample(Field.Depth, x, z) > -0.4f - step * 0.3f;
            any |= wet[k];
            v[k] = new Vector3(x - Field.OX, eta, z - Field.OZ);
        }
        if (!any) return null;
        var idx = new List<int>();
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
            if (wet[a] || wet[b] || wet[c] || wet[d]) idx.AddRange(new[] { a, b, c, b, d, c });
        }
        var nm = new Vector3[v.Length];
        Array.Fill(nm, Vector3.Up);
        return new MeshData(v, nm, idx.ToArray());
    }

    private static ArrayMesh ToMesh(MeshData d)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = d.V;
        arrays[(int)Mesh.ArrayType.Normal] = d.N;
        arrays[(int)Mesh.ArrayType.Index] = d.I;
        var m = new ArrayMesh();
        if (d.I.Length > 0) m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }

    // ------------------------------------------------------------------ far ground

    private void UpdateFar()
    {
        while (_farDone.TryDequeue(out var f))
        {
            _far?.QueueFree(); _farWater?.QueueFree();
            _far = new MeshInstance3D { Name = "FarGround", Mesh = ToMesh(f.G), MaterialOverride = TerrainMaterial };
            AddChild(_far);
            if (f.W != null)
            {
                _farWater = new MeshInstance3D { Name = "FarWater", Mesh = ToMesh(f.W), MaterialOverride = WaterMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                _waterRoot.AddChild(_farWater);
            }
            _farBuilding = false;
            _farBuilt = true;
        }
        var at = new Vector2(Focus.X, Focus.Z);
        if (_farBuilding || at.DistanceTo(_farAt) < FarRebuildAfter) return;
        _farBuilding = true;
        _farAt = at;
        Task.Run(() => _farDone.Enqueue(FarMeshes(at)));
    }

    /// <summary>The far ground (and far water) on an 8 m lattice around the river, minus a disc around <paramref name="at"/>.</summary>
    private (MeshData, MeshData?, Vector2) FarMeshes(Vector2 at)
    {
        float cx = MathF.Round((Field.OX + Field.Nx * Field.Cell / 2) / FarSpacing) * FarSpacing;
        float cz = MathF.Round((Field.OZ + Field.Nz * Field.Cell / 2) / FarSpacing) * FarSpacing;
        int n = (int)(2 * FarHalf / FarSpacing);
        float x0 = cx - FarHalf, z0 = cz - FarHalf;
        var h = new float[(n + 1) * (n + 1)];
        Parallel.For(0, n + 1, j =>
        {
            for (int i = 0; i <= n; i++) h[j * (n + 1) + i] = Course.GroundAt(x0 + i * FarSpacing, z0 + j * FarSpacing);
        });
        var v = new Vector3[h.Length];
        var nm = new Vector3[h.Length];
        for (int j = 0; j <= n; j++)
        for (int i = 0; i <= n; i++)
        {
            int k = j * (n + 1) + i;
            float hl = h[j * (n + 1) + Math.Max(i - 1, 0)], hr = h[j * (n + 1) + Math.Min(i + 1, n)];
            float hu = h[Math.Max(j - 1, 0) * (n + 1) + i], hd = h[Math.Min(j + 1, n) * (n + 1) + i];
            v[k] = new Vector3(x0 + i * FarSpacing, h[k], z0 + j * FarSpacing);
            nm[k] = new Vector3(hl - hr, 2 * FarSpacing, hu - hd).Normalized();
        }
        var idx = new List<int>();
        var widx = new List<int>();
        var wv = new List<Vector3>();
        var wmap = new Dictionary<int, int>();
        int W(int k)
        {
            if (wmap.TryGetValue(k, out int m)) return m;
            var p = v[k];
            float eta = Field.Contains(p.X, p.Z) ? Field.Sample(Field.Eta, p.X, p.Z) : 0;
            wmap[k] = wv.Count; wv.Add(new Vector3(p.X - Field.OX, eta, p.Z - Field.OZ));
            return wmap[k];
        }
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            float mx = x0 + (i + 0.5f) * FarSpacing, mz = z0 + (j + 0.5f) * FarSpacing;
            if (new Vector2(mx - at.X, mz - at.Y).Length() < FarHole) continue;
            int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
            idx.AddRange(new[] { a, b, c, b, d, c });
            if (Field.Contains(mx, mz) && Field.Sample(Field.Depth, mx, mz) > -1f)
                widx.AddRange(new[] { W(a), W(b), W(c), W(b), W(d), W(c) });
        }
        var ground = new MeshData(v, nm, idx.ToArray());
        MeshData? water = null;
        if (widx.Count > 0)
        {
            var wn = new Vector3[wv.Count];
            Array.Fill(wn, Vector3.Up);
            water = new MeshData(wv.ToArray(), wn, widx.ToArray());
        }
        return (ground, water, at);
    }
}
