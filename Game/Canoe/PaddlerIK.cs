using System.Linq;
using Godot;

namespace Riverborn.Canoe;

/// <summary>
/// Puts Kito's hands on the paddle. BadCharacters has no canoe-paddling clip, so the legs and body come from a
/// seated clip and this modifier (it runs after the AnimationPlayer) bends both arms with analytic two-bone IK to
/// grip targets, and turns the chest into the stroke. Targets are set every frame by <see cref="CanoeNode"/>, in
/// global space. BadCharacters bones have identity rest rotations (docs/RIG.md), which keeps this simple.
/// </summary>
public partial class PaddlerIK : SkeletonModifier3D
{
    public Vector3 LeftTarget, RightTarget;
    /// <summary>Where the elbows should point (global): outward and down.</summary>
    public Vector3 LeftPole, RightPole;
    /// <summary>Chest twist (rad, + turns left) and forward lean (rad).</summary>
    public float Twist, Lean;
    public bool Debug = OS.GetCmdlineUserArgs().Contains("--ikdebug");

    private int _lu = -1, _ll, _lh, _ru, _rl, _rh, _chest;

    public override void _ProcessModificationWithDelta(double delta)
    {
        var sk = GetSkeleton();
        if (sk == null) return;
        if (_lu < 0)
        {
            _lu = sk.FindBone("LeftUpperArm"); _ll = sk.FindBone("LeftLowerArm"); _lh = sk.FindBone("LeftHand");
            _ru = sk.FindBone("RightUpperArm"); _rl = sk.FindBone("RightLowerArm"); _rh = sk.FindBone("RightHand");
            _chest = sk.FindBone("Chest");
            if (_lu < 0 || _ru < 0) { GD.PushError("PaddlerIK: arm bones not found"); return; }
        }
        if (_chest >= 0)
        {
            var rot = new Quaternion(Vector3.Up, Twist) * new Quaternion(Vector3.Right, Lean);
            sk.SetBonePoseRotation(_chest, rot * sk.GetBonePoseRotation(_chest));
        }
        var toSkel = sk.GlobalTransform.AffineInverse();
        Solve(sk, _lu, _ll, _lh, toSkel * LeftTarget, toSkel.Basis * LeftPole);
        Solve(sk, _ru, _rl, _rh, toSkel * RightTarget, toSkel.Basis * RightPole);
        if (Debug && Engine.GetProcessFrames() % 60 == 0)
        {
            var hand = sk.GetBoneGlobalPose(_lh).Origin; var sh = sk.GetBoneGlobalPose(_lu).Origin;
            GD.Print($"[ik] L target(skel) {toSkel * LeftTarget} hand {hand} shoulder {sh} arm {(sk.GetBoneGlobalPose(_ll).Origin - sh).Length():0.000}+{(hand - sk.GetBoneGlobalPose(_ll).Origin).Length():0.000} skelScale {sk.GlobalTransform.Basis.Scale}");
        }
    }

    /// <summary>Two-bone IK in skeleton space: aim the upper arm so the elbow bends toward the pole, then the forearm at the target.</summary>
    private static void Solve(Skeleton3D sk, int upper, int lower, int hand, Vector3 target, Vector3 pole)
    {
        var s = sk.GetBoneGlobalPose(upper).Origin;
        var e = sk.GetBoneGlobalPose(lower).Origin;
        var h = sk.GetBoneGlobalPose(hand).Origin;
        float a = (e - s).Length(), b = (h - e).Length();
        if (a < 1e-4f || b < 1e-4f) return;
        var toT = target - s;
        float d = Mathf.Clamp(toT.Length(), 0.01f, (a + b) * 0.999f);
        var dir = toT.Normalized();
        float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2 * a * d), -1f, 1f);
        var perp = (pole - dir * pole.Dot(dir));
        perp = perp.LengthSquared() < 1e-6f ? dir.Cross(Vector3.Up).Normalized() : perp.Normalized();
        var elbow = s + dir * (a * cosA) + perp * (a * Mathf.Sqrt(1 - cosA * cosA));

        Aim(sk, upper, e - s, elbow - s);
        var e2 = sk.GetBoneGlobalPose(lower).Origin;
        var h2 = sk.GetBoneGlobalPose(hand).Origin;
        Aim(sk, lower, h2 - e2, s + dir * d - e2);
    }

    /// <summary>Rotate a bone (in skeleton space) so its current child direction <paramref name="from"/> points along <paramref name="to"/>.</summary>
    private static void Aim(Skeleton3D sk, int bone, Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f) return;
        var delta = new Quaternion(from.Normalized(), to.Normalized());
        var global = sk.GetBoneGlobalPose(bone);
        var newBasis = new Basis(delta) * global.Basis;
        int parent = sk.GetBoneParent(bone);
        var parentBasis = parent >= 0 ? sk.GetBoneGlobalPose(parent).Basis : Basis.Identity;
        var local = (parentBasis.Inverse() * newBasis).Orthonormalized();
        sk.SetBonePoseRotation(bone, local.GetRotationQuaternion());
    }
}
