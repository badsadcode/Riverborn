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
/// <item>Overrides: <c>data/world/testbank.overrides.json</c> (Tom's CHANGES.md next to it), applied at load.</item>
/// <item>Trees: id = their index. Delete, move, turn, scale (evenly) or swap for another model.</item>
/// <item>Kito's start: a marker (not placeable: there is one Kito). Move it and choose the clip he starts with.</item>
/// </list>
/// Command line (after <c>--</c>): <c>--badworld-export=&lt;dir&gt;</c>, <c>--badworldtest</c>, <c>--nooverrides</c>.
/// </summary>
public static class RbBadWorld
{
    public const string Game = "riverborn";
    public const string World = "testbank";
    public const string OverridesPath = "res://data/world/testbank.overrides.json";

    public const string TreeAsset = Game + ":tree/placeholder";
    public const string StartMarker = Game + ":start";
    public static string TreeId(int i) => $"{Game}:tree/{i}";
    public const string KitoStartId = Game + ":start/kito";

    public static readonly string[] StartClips = { "Idle", "Wave", "SweepOar", "PoleRaft", "AxeChop", "Saw", "SitGround" };

    /// <summary>Marker types: define before resolving or exporting.</summary>
    public static void DefineMarkers() => BadWorldMarkers.Define(new MarkerType
    {
        Id = StartMarker, Name = "Kito's start", Color = "#e8731c", Shape = MarkerType.Point, Placeable = false,
        Description = "Where Kito stands when the scene starts.",
        Fields = { new MarkerField { Name = "clip", Label = "Starts with", Type = "enum", Default = "Idle", Options = StartClips.ToList() } },
    });

    /// <summary>Load Tom's changes (unless <c>--nooverrides</c>). Call before any generator runs.</summary>
    public static void Load()
    {
        DefineMarkers();
        if (OS.GetCmdlineUserArgs().Contains("--nooverrides")) { GD.Print("[badworld] overrides off (--nooverrides)"); return; }
        BadWorldOverrides.Load(OverridesPath);
    }

    /// <summary>The transform the game draws a tree with: the export and the game both use this.</summary>
    public static Transform3D TreeTransform(TestBank.TreeSpot t) =>
        BadWorldGodot.Placed(new Vector3(t.X, TestBank.Height(t.X, t.Z), t.Z), t.Yaw, t.Height / TestBank.TreeModelHeight);

    /// <summary>
    /// A tree as the game should build it after Tom's changes: null if he deleted it or swapped it for another model
    /// (that one is spawned by <see cref="BadWorldPlaced"/>). Tom's transform wins as is, height included.
    /// </summary>
    public static Transform3D? ResolveTree(TestBank.TreeSpot t)
    {
        var xf = TreeTransform(t);
        var r = BadWorldOverrides.Resolve(TreeId(t.Index), xf, TreeAsset);
        if (r.Outcome == Outcome.Delete) return null;
        if (r.Outcome == Outcome.Change)
        {
            if (r.Asset != TreeAsset) { BadWorldOverrides.AddForeign(TreeId(t.Index), r.Asset, r.Xform); return null; }
            return BadWorldGodot.ToGodot(r.Xform);
        }
        return xf;
    }

    public static Transform3D KitoStartTransform()
    {
        var (x, z, yaw) = TestBank.KitoStart;
        return BadWorldGodot.Placed(new Vector3(x, TestBank.Height(x, z), z), yaw);
    }

    /// <summary>Kito's start after Tom's changes: where, and which clip he starts with.</summary>
    public static (Transform3D At, string Clip) ResolveKitoStart()
    {
        var m = BadWorldMarkers.Resolve(KitoStartId, KitoStartTransform(), StartMarker);
        return m.Outcome == Outcome.Delete ? (KitoStartTransform(), "Idle") : (m.Transform, m.Text("clip", "Idle"));
    }

    /// <summary>Models for hand-placed objects: our own tree; Tom's imports are found by the kit.</summary>
    public static Node3D? Make(string asset) => asset == TreeAsset ? TestBankView.MakeTree() : null;

    /// <summary>Write the foundation and quit: <c>--badworld-export=&lt;dir&gt;</c>.</summary>
    public static void Export(BadWorldExporter export)
    {
        DefineMarkers();
        float half = TestBank.Size / 2;
        export.Begin(Game, World, "1900", new Rect2(-half, -half, TestBank.Size, TestBank.Size),
            note: "Riverborn G0 test bank: river along X at z = -12, the bank to +Z. Y up, metres.", north: "-Z");

        // Terrain: the game's own height function, 1 m samples (2 × 2 tiles of 31 cells).
        export.Terrain(new Vector2(-half, -half), 2, 2, 31, 1f, TestBank.Height, TestBank.Water);
        export.Spline($"{Game}:river/test", "river",
            new[] { new Vector3(-half, TestBank.WaterLevel, TestBank.RiverZ), new Vector3(half, TestBank.WaterLevel, TestBank.RiverZ) },
            new[] { 2 * TestBank.RiverHalfWidth, 2 * TestBank.RiverHalfWidth });

        export.NodeAsset(TreeAsset, "Placeholder tree", "flora/trees", BadWorldExporter.ForGltf(TestBankView.MakeTree()));

        export.Writer.NameLayer("trees", "Trees");
        // Trees are scaled evenly by height; their models can't be stretched along one axis.
        for (int i = 0; i < TestBank.TreeCount; i++)
            export.AddLocked("trees", TreeId(i), TreeAsset, TreeTransform(TestBank.Tree(i)), $"Tree {i + 1}", new[] { Placement.LockScaleAxes });

        export.Writer.NameLayer("markers", "Markers");
        export.AddMarker("markers", KitoStartId, StartMarker, KitoStartTransform(), null, null, "Kito's start", Placement.LockDelete);
        export.Save();
    }

    /// <summary><c>--badworldtest</c>: let the scene build, print what was applied, quit with 1 on conflicts.</summary>
    public static async Task RunTest(Node main)
    {
        for (int f = 0; f < 30; f++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
        int conflicts = BadWorldReport.Print(main.GetChildren().OfType<BadWorldPlaced>().FirstOrDefault());
        GD.Print(conflicts == 0 ? "[badworldtest] OK" : $"[badworldtest] {conflicts} conflict(s)");
        main.GetTree().Quit(conflicts == 0 ? 0 : 1);
    }
}
