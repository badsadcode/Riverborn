using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>
/// Tom's vegetation packs (Assets/Vegetation) streamed around the focus in 128 m blocks, one MultiMesh per model per
/// block. Placement (<see cref="Vegetation.Scatter"/>) runs on worker threads and is cached per block; the meshes
/// follow the block's distance tier:
///   0 (&lt; 110 m): full models, every layer · 1 (&lt; 240 m): trees as LOD1, every layer · 2 (&lt; 520 m): LOD1 trees only.
/// </summary>
public partial class VegetationStreamer : Node3D
{
    public const float BlockSize = 128f, Radius = 520f;
    private const int MaxJobs = 4, MaxUploadsPerFrame = 2;

    public RiverWorld World = null!;
    public float Density = 1f;
    public Vector3 Focus;
    public bool Settled => _jobs == 0 && _queue.IsEmpty && _blocks.Values.All(b => b.Tier == b.Wanted && b.Placed != null);

    private sealed class Block { public List<Vegetation.Plant>? Placed; public int Tier = -1, Wanted = -1; public bool Busy; public Node3D? Node; }
    private readonly Dictionary<(int, int), Block> _blocks = new();
    private readonly ConcurrentQueue<((int, int) Key, List<Vegetation.Plant> Plants)> _queue = new();
    private int _jobs;
    private Mesh?[] _full = Array.Empty<Mesh?>(), _lod1 = Array.Empty<Mesh?>();

    public override void _Ready()
    {
        int n = Vegetation.Models.Count;
        _full = new Mesh?[n]; _lod1 = new Mesh?[n];
        foreach (var m in Vegetation.Models)
        {
            _full[m.Index] = LoadMesh(m.File);
            _lod1[m.Index] = m.Lod1 != null ? LoadMesh(m.Lod1) : null;
        }
        GD.Print($"[vegetation] {n} models loaded ({_full.Count(x => x != null)} full, {_lod1.Count(x => x != null)} LOD1)");
    }

    private static Mesh? LoadMesh(string file)
    {
        string path = "res://Assets/Vegetation/" + file;
        if (!ResourceLoader.Exists(path)) { GD.PushWarning($"[vegetation] missing {path}"); return null; }
        var scene = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        var mi = scene as MeshInstance3D ?? scene.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault();
        var mesh = mi?.Mesh;
        scene.Free();
        return mesh;
    }

    private static int TierFor(float d) => d < 110 ? 0 : d < 240 ? 1 : d < Radius ? 2 : -1;

    public override void _Process(double delta)
    {
        if (World?.Course == null) return;
        int r = (int)MathF.Ceiling(Radius / BlockSize);
        int fx = (int)MathF.Floor(Focus.X / BlockSize), fz = (int)MathF.Floor(Focus.Z / BlockSize);
        var want = new HashSet<(int, int)>();
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            var key = (fx + dx, fz + dz);
            int tier = TierFor(Distance(key));
            if (tier < 0) continue;
            want.Add(key);
            if (!_blocks.TryGetValue(key, out var b)) _blocks[key] = b = new Block();
            b.Wanted = tier;
        }
        foreach (var key in _blocks.Keys.ToList())
            if (!want.Contains(key) && !_blocks[key].Busy) { _blocks[key].Node?.QueueFree(); _blocks.Remove(key); }

        // Place (workers), nearest first.
        foreach (var (key, b) in _blocks.Where(kv => kv.Value.Placed == null && !kv.Value.Busy).OrderBy(kv => Distance(kv.Key)).ToList())
        {
            if (_jobs >= MaxJobs) break;
            b.Busy = true; _jobs++;
            var k = key; var course = World.Course; var field = World.Field; var landing = World.Landing; float density = Density;
            Task.Run(() =>
            {
                var plants = Vegetation.Scatter(course, field, k.Item1 * BlockSize, k.Item2 * BlockSize, BlockSize, density, landing: landing);
                _queue.Enqueue((k, BadWorldLink.RbBadWorld.ApplyPlants(plants)));
            });
        }
        while (_queue.TryDequeue(out var done))
        {
            _jobs--;
            if (_blocks.TryGetValue(done.Key, out var b)) { b.Placed = done.Plants; b.Busy = false; }
        }
        // Build meshes for blocks whose tier changed, nearest first.
        int uploads = 0;
        foreach (var (key, b) in _blocks.Where(kv => kv.Value.Placed != null && kv.Value.Tier != kv.Value.Wanted).OrderBy(kv => Distance(kv.Key)).ToList())
        {
            if (uploads++ >= MaxUploadsPerFrame) break;
            b.Node?.QueueFree();
            b.Node = BuildBlock(b.Placed!, b.Wanted);
            b.Node.Name = $"Veg_{key.Item1}_{key.Item2}";
            AddChild(b.Node);
            b.Tier = b.Wanted;
        }
    }

    private float Distance((int, int) key) =>
        new Vector2((key.Item1 + 0.5f) * BlockSize - Focus.X, (key.Item2 + 0.5f) * BlockSize - Focus.Z).Length();

    private Node3D BuildBlock(List<Vegetation.Plant> plants, int tier)
    {
        var node = new Node3D();
        foreach (var group in plants.GroupBy(p => p.Model))
        {
            var model = Vegetation.Models[group.Key];
            bool tree = model.Layer == Vegetation.Layer.Canopy || model.Family == "Bamboo";
            if (!tree && tier == 2) continue;
            var mesh = tier == 0 || model.Lod1 == null ? _full[group.Key] : _lod1[group.Key];
            if (mesh == null) continue;
            var list = group.ToList();
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                mm.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, p.Yaw).Scaled(Vector3.One * p.Scale), new Vector3(p.X, p.Y, p.Z)));
            }
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm,
                // Only trees cast shadows (the sun's shadows reach 120 m anyway); small plants just receive them.
                CastShadow = tree && tier < 2 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                // Not voxelised into SDFGI: thousands of streamed instances made every GI update expensive.
                // They still receive the bounced light.
                GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            });
        }
        return node;
    }
}
