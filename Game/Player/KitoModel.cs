using System.Collections.Generic;
using Godot;

namespace Riverborn.Player;

/// <summary>
/// Kito's body: the BadCharacters chibi GLB (Assets/Characters/Kito, regenerate with tools/make-kito.ts)
/// and its animation player. The GLB's native forward is +Z; this node turns it to face -Z like Godot's cameras.
/// </summary>
public partial class KitoModel : Node3D
{
    public const string ScenePath = "res://Assets/Characters/Kito/Kito.glb";

    /// <summary>Clips that repeat; BadCharacters exports everything as play-once.</summary>
    private static readonly HashSet<string> Looping = new()
    {
        "Idle", "Walk", "Run", "Sprint", "Swim", "Float", "SweepOar", "SweepOarHold", "PoleRaft",
        "AxeChop", "Saw", "SitIdle", "SitGround", "PushCart",
    };

    /// <summary>The clip he starts with (BadWORLD's start marker can choose it).</summary>
    public string StartClip { get; set; } = "Idle";

    /// <summary>Face +Z (the GLB's own forward, e.g. sitting in the canoe) instead of Godot's usual −Z.</summary>
    public bool FacePlusZ { get; set; }

    private AnimationPlayer? _anim;
    public Skeleton3D? Skeleton { get; private set; }

    public IReadOnlyList<string> Clips => _anim?.GetAnimationList() ?? System.Array.Empty<string>();
    public string Current => _anim?.CurrentAnimation ?? "";

    public override void _Ready()
    {
        var model = GD.Load<PackedScene>(ScenePath).Instantiate<Node3D>();
        if (!FacePlusZ) model.RotationDegrees = new Vector3(0, 180, 0);
        AddChild(model);
        Skeleton = FindSkeleton(model);
        _anim = FindAnimationPlayer(model);
        if (_anim == null) { GD.PushError("Kito.glb has no AnimationPlayer"); return; }

        foreach (var name in _anim.GetAnimationList())
            if (Looping.Contains(name)) _anim.GetAnimation(name).LoopMode = Animation.LoopModeEnum.Linear;
        Play(StartClip, 0);
    }

    public void Play(string clip, float blend = 0.25f)
    {
        if (_anim == null || !_anim.HasAnimation(clip)) { GD.PushWarning($"Kito has no clip '{clip}'"); return; }
        _anim.Play(clip, blend);
    }

    private static Skeleton3D? FindSkeleton(Node n)
    {
        if (n is Skeleton3D s) return s;
        foreach (var c in n.GetChildren())
            if (FindSkeleton(c) is { } found) return found;
        return null;
    }

    private static AnimationPlayer? FindAnimationPlayer(Node n)
    {
        if (n is AnimationPlayer ap) return ap;
        foreach (var c in n.GetChildren())
            if (FindAnimationPlayer(c) is { } found) return found;
        return null;
    }
}
