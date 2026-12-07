using System;

namespace Riverborn.Core;

/// <summary>
/// The G0 test world: a laterite bank beside a straight strip of river, with a few placeholder trees.
/// Thrown away when G1 brings the real valley, but built the way every generator here should be
/// (see docs/PLAN.md, "BadWORLD rules"): a pure height function, one placement function shared by the game and the
/// BadWORLD export, and a seed per object so deleting or moving one tree never changes another.
/// Space: right-handed, +Y up, metres; the river runs along X.
/// </summary>
public static class TestBank
{
    public const float RiverZ = -12f, RiverHalfWidth = 7f, WaterLevel = -0.35f, BedDepth = -1.6f;
    public const float Size = 60f; // the square the scene covers, centred on the origin
    public const int TreeCount = 14;
    /// <summary>Placeholder trees are modelled this tall; a tree's scale is its height / this.</summary>
    public const float TreeModelHeight = 12f;

    public readonly record struct TreeSpot(int Index, float X, float Z, float Yaw, float Height);

    /// <summary>Ground height: a gently rolling bank that slopes down into the river bed.</summary>
    public static float Height(float x, float z)
    {
        float fromEdge = MathF.Abs(z - RiverZ) - RiverHalfWidth;           // < 0 in the channel
        float bank = 0.25f * MathF.Sin(x * 0.21f) * MathF.Sin(z * 0.17f + 1.3f);
        float t = Math.Clamp((fromEdge + 2f) / 4f, 0f, 1f);                // 2 m of slope either side of the edge
        t = t * t * (3 - 2 * t);
        return BedDepth + (bank - BedDepth) * t;
    }

    /// <summary>Water surface height, or NaN where dry.</summary>
    public static float Water(float x, float z) => Height(x, z) < WaterLevel ? WaterLevel : float.NaN;

    /// <summary>Tree <paramref name="i"/>: its own seed, so it doesn't depend on any other tree.</summary>
    public static TreeSpot Tree(int i)
    {
        float x = -22f + 44f * Rand(i, 0);
        float z = 3f + 19f * Rand(i, 1);
        return new TreeSpot(i, x, z, MathF.Tau * Rand(i, 2), 8f + 10f * Rand(i, 3));
    }

    /// <summary>Where Kito starts (until G1 has a canoe to put him in).</summary>
    public static (float X, float Z, float Yaw) KitoStart => (0f, 0f, 0f);

    /// <summary>Deterministic hash → [0, 1). SplitMix64 on (seed, index, channel); never System.Random.</summary>
    public static float Rand(int index, int channel, ulong seed = 1900)
    {
        ulong z = seed ^ ((ulong)(uint)index << 20) ^ ((ulong)(uint)channel * 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 40) / (float)(1UL << 24);
    }
}
