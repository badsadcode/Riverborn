using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BadWorld.Bridge;
using BadWorld.Godot;
using Godot;
using Riverborn.Core;
using Riverborn.World;

namespace Riverborn.BadWorldLink;

/// <summary>
/// Riverborn's side of the BadWORLD round-trip (D:\Sage\BadWORLD\docs\GAME_INTEGRATION.md). The generic part is the
/// kit in <c>Game/BadWorld/Kit</c> and <c>Bridge</c> (installed copies: never edit, rerun BadWORLD's install.ps1);
/// this file holds only what is Riverborn's.
/// <list type="bullet">
/// <item>World <c>kavela</c>: the river valley. Overrides: <c>data/world/kavela.overrides.json</c> (+ Tom's CHANGES.md).</item>
/// <item>Rocks and snags: id = their obstacle slot. Delete, move, turn, swap; rocks also scale (their radius). They stay
///   obstacles for the canoe and the current: a moved rock takes its eddy along (the field is baked after this).</item>
/// <item>Bosambe's huts: id = their index. Delete, move, turn, scale, swap.</item>
/// <item>Markers: the trip's start (the canoe) and the forest landing.</item>
/// </list>
/// Command line (after <c>--</c>): <c>--badworld-export=&lt;dir&gt;</c>, <c>--badworldtest</c>, <c>--nooverrides</c>.
/// </summary>
public static class RbBadWorld
{
    public const string Game = "riverborn";
    public const string World = "kavela";
    public const string OverridesPath = "res://data/world/kavela.overrides.json";

    public const string RockAsset = Game + ":rock/placeholder", SnagAsset = Game + ":snag/placeholder", HutAsset = Game + ":hut/placeholder";
    public const string StartMarker = Game + ":start", LandingMarker = Game + ":landing";
    public const string StartId = Game + ":start/canoe", LandingId = Game + ":landing/forest";
    public static string ObstacleId(RiverCourse.Obstacle o) => $"{Game}:obstacle/{o.Index}";
    public static string HutId(int i) => $"{Game}:village/hut/{i}";
    static string AssetOf(RiverCourse.Obstacle o) => o.Kind == RiverCourse.ObstacleKind.Rock ? RockAsset : SnagAsset;

    /// <summary>Obstacles Tom moved or turned: drawn with his transform as is.</summary>
    private static readonly Dictionary<int, Transform3D> _drawnAs = new();
    /// <summary>Obstacles Tom swapped for another model: still solid, but drawn by <see cref="BadWorldPlaced"/>.</summary>
    private static readonly HashSet<int> _foreign = new();

    public static void DefineMarkers()
    {
        BadWorldMarkers.Define(new MarkerType
        {
            Id = StartMarker, Name = "Trip start", Color = "#e8731c", Shape = MarkerType.Point, Placeable = false,
            Description = "Where Kito's canoe starts, and its heading.",
        });
        BadWorldMarkers.Define(new MarkerType
        {
            Id = LandingMarker, Name = "Forest landing", Color = "#c0281e", Shape = MarkerType.Point, Placeable = false,
            Description = "Where Kito goes ashore to fell trees (the red cloth).",
        });
    }

    /// <summary>Load Tom's changes (unless <c>--nooverrides</c>). Call before the world is built.</summary>
    public static void Load()
    {
        DefineMarkers();
        if (OS.GetCmdlineUserArgs().Contains("--nooverrides")) { GD.Print("[badworld] overrides off (--nooverrides)"); return; }
        BadWorldOverrides.Load(OverridesPath);
    }

    // ------------------------------------------------------------------ applying

    /// <summary>Tom's changes to rocks and snags, applied to the course itself (before the field is baked).</summary>
    public static void ApplyObstacles(RiverCourse r)
    {
        _drawnAs.Clear(); _foreign.Clear();
        if (!BadWorldOverrides.Active) return;
        for (int i = r.Obstacles.Count - 1; i >= 0; i--)
        {
            var o = r.Obstacles[i];
            var res = BadWorldOverrides.Resolve(ObstacleId(o), RiverProps.ObstacleTransform(r, o), AssetOf(o));
            if (res.Outcome == Outcome.Delete) { r.Obstacles.RemoveAt(i); continue; }
            if (res.Outcome != Outcome.Change) continue;
            var t = BadWorldGodot.ToGodot(res.Xform);
            var c = r.At(r.Project(t.Origin.X, t.Origin.Z).S);
            float radius = o.Kind == RiverCourse.ObstacleKind.Rock ? BadWorldGodot.ScaleOf(t) : o.R;
            // A snag's trunk follows Tom's transform (its model runs along +Z from the tip to the bank).
            var along = t.Basis.Z.Normalized();
            var (tx, tz) = o.Kind == RiverCourse.ObstacleKind.Snag ? RiverCourse.Obstacle.Trunk(t.Origin.X, t.Origin.Z, along.X, along.Z) : (t.Origin.X, t.Origin.Z);
            r.Obstacles[i] = o with { X = t.Origin.X, Z = t.Origin.Z, R = radius, DX = MathF.Sin(c.Theta), DZ = MathF.Cos(c.Theta), TX = tx, TZ = tz };
            if (res.Asset != AssetOf(o)) { _foreign.Add(o.Index); BadWorldOverrides.AddForeign(ObstacleId(o), res.Asset, res.Xform); }
            else _drawnAs[o.Index] = t;
        }
    }

    /// <summary>How to draw an obstacle (after <see cref="ApplyObstacles"/>), or null if another model stands in for it.</summary>
    public static Transform3D? ObstacleDrawn(RiverCourse r, RiverCourse.Obstacle o) =>
        _foreign.Contains(o.Index) ? null : _drawnAs.TryGetValue(o.Index, out var t) ? t : RiverProps.ObstacleTransform(r, o);

    public static Transform3D? ResolveHut(RiverCourse r, int i)
    {
        var xf = RiverProps.HutTransform(r, i);
        var res = BadWorldOverrides.Resolve(HutId(i), xf, HutAsset);
        if (res.Outcome == Outcome.Delete) return null;
        if (res.Outcome != Outcome.Change) return xf;
        if (res.Asset != HutAsset) { BadWorldOverrides.AddForeign(HutId(i), res.Asset, res.Xform); return null; }
        return BadWorldGodot.ToGodot(res.Xform);
    }

    public static Transform3D StartTransform(RiverCourse r)
    {
        float s = r.Village.S - 12;
        var (x, z) = r.PointAt(s, 0);
        return BadWorldGodot.Placed(new Vector3(x, r.NormalSurfaceAt(s), z), r.At(s).Theta + MathF.PI); // facing upriver
    }

    public static Transform3D ResolveStart(RiverCourse r)
    {
        var m = BadWorldMarkers.Resolve(StartId, StartTransform(r), StartMarker);
        return m.Outcome == Outcome.Delete ? StartTransform(r) : m.Transform;
    }

    public static Transform3D ResolveLanding(RiverCourse r)
    {
        var m = BadWorldMarkers.Resolve(LandingId, RiverProps.LandingTransform(r), LandingMarker);
        return m.Outcome == Outcome.Delete ? RiverProps.LandingTransform(r) : m.Transform;
    }

    // ------------------------------------------------------------------ vegetation

    /// <summary>Plants BadWORLD can edit: canopy trees and lily colonies (understory, reeds and vines are too many).</summary>
    public static bool Editable(Vegetation.Plant p) => p.Layer is Vegetation.Layer.Canopy or Vegetation.Layer.Water && p.Sub == 0;
    public static string PlantId(Vegetation.Plant p) => $"{Game}:plant/{p.Layer.ToString().ToLowerInvariant()}/{p.Cx}_{p.Cz}";
    public static string FloraAsset(int model) => $"{Game}:flora/{BadWorldGodot.Slug(System.IO.Path.GetFileNameWithoutExtension(Vegetation.Models[model].File))}";
    public static Transform3D PlantTransform(Vegetation.Plant p) => BadWorldGodot.Placed(new Vector3(p.X, p.Y, p.Z), p.Yaw, p.Scale);

    /// <summary>Tom's changes to one block's plants (worker threads: thread-safe). A deleted tree takes its vine along.</summary>
    public static List<Vegetation.Plant> ApplyPlants(List<Vegetation.Plant> plants)
    {
        if (!BadWorldOverrides.Active) return plants;
        var result = new List<Vegetation.Plant>(plants.Count);
        var gone = new HashSet<(int, int)>();
        foreach (var p in plants)
        {
            if (!Editable(p)) { if (!(p.Layer == Vegetation.Layer.Vines && gone.Contains((p.Cx, p.Cz)))) result.Add(p); continue; }
            var res = BadWorldOverrides.Resolve(PlantId(p), PlantTransform(p), FloraAsset(p.Model));
            if (res.Outcome == Outcome.Delete) { gone.Add((p.Cx, p.Cz)); continue; }
            if (res.Outcome != Outcome.Change) { result.Add(p); continue; }
            var t = BadWorldGodot.ToGodot(res.Xform);
            int model = Vegetation.Models.FindIndex(m => FloraAsset(m.Index) == res.Asset);
            if (model < 0) { gone.Add((p.Cx, p.Cz)); BadWorldOverrides.AddForeign(PlantId(p), res.Asset, res.Xform); continue; }
            result.Add(p with { Model = model, X = t.Origin.X, Y = t.Origin.Y, Z = t.Origin.Z, Yaw = BadWorldGodot.YawOf(t), Scale = BadWorldGodot.ScaleOf(t) });
        }
        return result;
    }

    /// <summary>Models for hand-placed objects: our own props; Tom's imports are found by the kit.</summary>
    public static Node3D? Make(string asset) => asset switch
    {
        RockAsset => RiverProps.MakeRock(),
        SnagAsset => RiverProps.MakeSnag(),
        HutAsset => RiverProps.MakeHut(),
        _ when Vegetation.Models.FindIndex(m => FloraAsset(m.Index) == asset) is int i and >= 0 =>
            GD.Load<PackedScene>("res://Assets/Vegetation/" + Vegetation.Models[i].File).Instantiate<Node3D>(),
        _ => null,
    };

    // ------------------------------------------------------------------ export

    /// <summary>Write the foundation and quit: <c>--badworld-export=&lt;dir&gt;</c>.</summary>
    public static void Export(BadWorldExporter export)
    {
        DefineMarkers();
        var r = new RiverCourse();
        float minX = r.Samples.Min(s => s.X) - 120, maxX = r.Samples.Max(s => s.X) + 120;
        float minZ = r.Samples.Min(s => s.Z) - 120, maxZ = r.Samples.Max(s => s.Z) + 120;
        export.Begin(Game, World, r.Seed.ToString(), new Rect2(minX, minZ, maxX - minX, maxZ - minZ),
            note: "Riverborn: the Kavela runs south (+Z) from the mountains; the village is downstream, the forest landing upstream. Y up, metres.",
            north: "-Z");

        // Terrain: the game's own ground function on a 2 m lattice; water where the river is (normal level).
        var reg = export.Region;
        const int samples = 129; const float spacing = 2f;
        float tile = (samples - 1) * spacing;
        int tx = (int)MathF.Ceiling(reg.Size.X / tile), tz = (int)MathF.Ceiling(reg.Size.Y / tile);
        export.Terrain(reg.Position, tx, tz, samples, spacing, r.GroundAt, (x, z) =>
        {
            var p = r.Project(x, z);
            float eta = r.SurfaceAt(p.S);
            return eta - r.GroundAt(x, z, p) > 0 ? eta : float.NaN;
        });
        var pts = new List<Vector3>(); var widths = new List<float>();
        for (float s = 0; s <= r.Length; s += 10)
        {
            var c = r.At(s);
            pts.Add(new Vector3(c.X, r.NormalSurfaceAt(s), c.Z)); widths.Add(c.Width);
        }
        export.Spline($"{Game}:river/kavela", "river", pts, widths);

        export.NodeAsset(RockAsset, "Rock (placeholder)", "river", BadWorldExporter.ForGltf(RiverProps.MakeRock()));
        export.NodeAsset(SnagAsset, "Snag (placeholder)", "river", BadWorldExporter.ForGltf(RiverProps.MakeSnag()));
        export.NodeAsset(HutAsset, "Hut (placeholder)", "village", BadWorldExporter.ForGltf(RiverProps.MakeHut()));

        export.Writer.NameLayer("river", "Rocks and snags");
        foreach (var o in r.Obstacles)
        {
            bool rock = o.Kind == RiverCourse.ObstacleKind.Rock;
            // Rocks scale evenly (their radius); snags keep their size (the canoe's collision radius).
            string[] locks = rock ? new[] { Placement.LockScaleAxes } : new[] { Placement.LockScale };
            export.AddLocked("river", ObstacleId(o), AssetOf(o), RiverProps.ObstacleTransform(r, o), $"{(rock ? "Rock" : "Snag")} {o.Index}", locks, rock ? "rock" : "snag");
        }
        export.Writer.NameLayer("village", "Bosambe");
        for (int i = 0; i < RiverProps.HutCount; i++)
            export.Add("village", HutId(i), HutAsset, RiverProps.HutTransform(r, i), $"Hut {i + 1}", $"{Game}:place/bosambe");

        // Vegetation: every model is a placeable asset (Tom can plant more by hand); canopy trees and lily colonies
        // are objects. Plants keep only a heading (no tilt) and scale evenly.
        foreach (var m in Vegetation.Models)
            export.SceneAsset(FloraAsset(m.Index), $"{m.Family} {System.IO.Path.GetFileNameWithoutExtension(m.File)[^1]}", $"flora/{m.Layer.ToString().ToLowerInvariant()}", "res://Assets/Vegetation/" + m.File);
        var landing = new Landing(r);
        r.GroundEdits.Add(landing); // the chute is part of the ground
        var field = new RiverField(r);
        export.Writer.NameLayer("trees", "Trees");
        export.Writer.NameLayer("lilies", "Water lilies");
        const float block = 128f;
        for (float bz = MathF.Floor(reg.Position.Y / block) * block; bz < reg.End.Y; bz += block)
        for (float bx = MathF.Floor(reg.Position.X / block) * block; bx < reg.End.X; bx += block)
            foreach (var p in Vegetation.Scatter(r, field, bx, bz, block, landing: landing))
                if (Editable(p))
                    export.AddLocked(p.Layer == Vegetation.Layer.Water ? "lilies" : "trees", PlantId(p), FloraAsset(p.Model), PlantTransform(p), null,
                        new[] { Placement.LockTilt, Placement.LockScaleAxes }, Vegetation.Models[p.Model].Family.ToLowerInvariant());

        export.Writer.NameLayer("markers", "Markers");
        export.AddMarker("markers", StartId, StartMarker, StartTransform(r), null, null, "Trip start", Placement.LockDelete);
        export.AddMarker("markers", LandingId, LandingMarker, RiverProps.LandingTransform(r), null, null, "Forest landing", Placement.LockDelete);
        export.Save();
    }

    /// <summary><c>--badworldtest</c>: let the world build, print what was applied, quit with 1 on conflicts.</summary>
    public static async Task RunTest(Node main, Func<bool> ready)
    {
        while (!ready()) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
        for (int f = 0; f < 10; f++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
        int conflicts = BadWorldReport.Print(main.GetChildren().OfType<BadWorldPlaced>().FirstOrDefault());
        GD.Print(conflicts == 0 ? "[badworldtest] OK" : $"[badworldtest] {conflicts} conflict(s)");
        main.GetTree().Quit(conflicts == 0 ? 0 : 1);
    }
}
