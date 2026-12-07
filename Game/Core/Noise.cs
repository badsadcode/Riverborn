using System;

namespace Riverborn.Core;

/// <summary>Deterministic hashing and 2D gradient noise. No state, no System.Random: same seed, same world, everywhere.</summary>
public static class Noise
{
    /// <summary>SplitMix64-style hash of (seed, a, b) → [0, 1).</summary>
    public static float Hash01(ulong seed, int a, int b = 0)
    {
        ulong z = seed ^ ((ulong)(uint)a * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)b * 0xC2B2AE3D27D4EB4FUL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 40) / (float)(1UL << 24);
    }

    /// <summary>Gradient noise in about [-1, 1].</summary>
    public static float Gradient(ulong seed, float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        float u = Fade(fx), v = Fade(fy);
        float n00 = Dot(seed, x0, y0, fx, fy), n10 = Dot(seed, x0 + 1, y0, fx - 1, fy);
        float n01 = Dot(seed, x0, y0 + 1, fx, fy - 1), n11 = Dot(seed, x0 + 1, y0 + 1, fx - 1, fy - 1);
        float a = n00 + (n10 - n00) * u, b = n01 + (n11 - n01) * u;
        return 1.4f * (a + (b - a) * v);
    }

    /// <summary>Fractal sum of <see cref="Gradient"/>, remapped to about [0, 1].</summary>
    public static float Fbm(ulong seed, float x, float y, int octaves = 3)
    {
        float sum = 0, amp = 0.5f, norm = 0, f = 1;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * Gradient(seed + (ulong)o * 7919, x * f, y * f);
            norm += amp; amp *= 0.5f; f *= 2.03f;
        }
        return Math.Clamp(0.5f + 0.5f * sum / norm, 0f, 1f);
    }

    public static float SmoothStep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);

    private static float Dot(ulong seed, int ix, int iy, float dx, float dy)
    {
        float a = Hash01(seed, ix, iy) * MathF.Tau;
        return MathF.Cos(a) * dx + MathF.Sin(a) * dy;
    }
}
