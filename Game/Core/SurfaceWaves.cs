using System;

namespace Riverborn.Core;

/// <summary>
/// The water's displaced waves: a C# mirror of <c>wave_height</c> in Game/Shaders/River.gdshader (from Tom's River
/// project), so what floats rides the same waves the player sees. Change both together.
/// </summary>
public static class SurfaceWaves
{
    public static float Gust(float px, float pz, float t)
    {
        float g = 0.5f + 0.5f * (0.5f * MathF.Sin(0.023f * px + 0.011f * pz + 0.13f * t)
                             + 0.3f * MathF.Sin(-0.009f * px + 0.027f * pz - 0.09f * t + 2.1f)
                             + 0.2f * MathF.Sin(0.031f * px - 0.017f * pz + 0.17f * t + 4.0f));
        return Noise.SmoothStep(0.2f, 0.8f, g);
    }

    private static float Boil(float qx, float qz)
    {
        float b = MathF.Max(0, MathF.Sin(qx * 0.41f + 1.1f) * MathF.Sin(qz * 0.33f + 0.4f) + 0.4f * MathF.Sin((qx - qz) * 0.27f));
        return b * b;
    }

    private static float Fract(float x) => x - MathF.Floor(x);

    /// <summary>Wave height at world (px, pz), time t, current (vx, vz), depth and calm (eddy 0..1).</summary>
    public static float Height(float px, float pz, float t, float vx, float vz, float depth, float calm)
    {
        float speed = MathF.Sqrt(vx * vx + vz * vz);
        float fr = speed / MathF.Sqrt(9.81f * MathF.Max(depth, 0.08f));
        float rough = Noise.SmoothStep(0.35f, 0.9f, fr);
        float shallowFade = Noise.SmoothStep(0.05f, 0.5f, depth);
        float h = 0.018f * MathF.Sin(px * 0.31f + t * 1.7f) + 0.014f * MathF.Sin(pz * 0.27f - t * 1.3f + 1.3f)
                + 0.010f * MathF.Sin((px + pz) * 0.53f + t * 2.3f);
        h += rough * (0.05f * MathF.Sin(px * 1.1f + t * 3.1f) + 0.04f * MathF.Sin(pz * 1.4f - t * 3.7f));
        float windAmp = Gust(px, pz, t) * (1 - 0.75f * calm) * Noise.SmoothStep(0.4f, 2.5f, depth);
        h += windAmp * (0.012f * MathF.Sin(px * 1.71f + pz * 0.83f - t * 4.33f)
                      + 0.016f * MathF.Sin(px * 1.26f + pz * 0.52f - t * 3.66f + 1.9f)
                      + 0.014f * MathF.Sin(px * 0.83f + pz * 0.67f - t * 3.18f + 4.2f));
        float boilK = Noise.SmoothStep(0.5f, 1.4f, speed) * Noise.SmoothStep(1.2f, 2.6f, depth) * (1 - calm);
        if (boilK > 0)
        {
            const float T = 9f;
            float p0 = Fract(t / T), p1 = Fract(t / T + 0.5f);
            float w0 = 1 - MathF.Abs(1 - 2 * p0);
            float a = Boil(px - vx * p0 * T, pz - vz * p0 * T), b = Boil(px - vx * p1 * T + 7.3f, pz - vz * p1 * T + 3.1f);
            h += 0.025f * boilK * (b + (a - b) * w0);
        }
        if (speed > 0.3f)
        {
            float dx = vx / speed, dz = vz / speed;
            float along = px * dx + pz * dz, across = -px * dz + pz * dx;
            float k = Math.Clamp(9.81f / (speed * speed), MathF.Tau / 8f, MathF.Tau / 2.5f);
            float amp = 0.13f * Noise.SmoothStep(0.45f, 1.0f, fr)
                      + 0.24f * Noise.SmoothStep(1.6f, 3.0f, speed) * Noise.SmoothStep(0.8f, 1.3f, fr);
            float breakup = 0.55f + 0.45f * MathF.Sin(across * 0.9f + 1.7f * MathF.Sin(along * 0.23f));
            h += amp * breakup * MathF.Sin(along * k + 0.25f * MathF.Sin(t * 1.9f + across * 0.4f));
        }
        return h * shallowFade;
    }
}
