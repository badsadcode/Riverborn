using System;
using System.Collections.Generic;

namespace Riverborn.Core;

public enum SpeciesId { Mahogany, Iroko, Obeche, Ebony }

/// <summary>A timber species. Density above 1000 kg/m³ sinks.</summary>
public sealed record Species(SpeciesId Id, string Name, float Density, float Value, bool Hardwood,
    (float R, float G, float B) Bark, (float R, float G, float B) Wood, string Note)
{
    public bool Floats => Density < 1000;

    public static readonly IReadOnlyDictionary<SpeciesId, Species> All = new Dictionary<SpeciesId, Species>
    {
        [SpeciesId.Mahogany] = new(SpeciesId.Mahogany, "African mahogany", 560, 10, true, (0.42f, 0.30f, 0.24f), (0.66f, 0.36f, 0.24f),
            "Red, strong and straight-grained. Prized for beams and canoes. Floats."),
        [SpeciesId.Iroko] = new(SpeciesId.Iroko, "Iroko", 650, 9, true, (0.50f, 0.47f, 0.42f), (0.72f, 0.56f, 0.30f),
            "Golden, heavy and rot-proof: the elders' favourite for house posts. Floats, but sits low."),
        [SpeciesId.Obeche] = new(SpeciesId.Obeche, "Obeche", 380, 4, false, (0.62f, 0.60f, 0.52f), (0.88f, 0.82f, 0.64f),
            "Pale and light as cork. Too soft for beams, but it floats high and carries a raft."),
        [SpeciesId.Ebony] = new(SpeciesId.Ebony, "Ebony", 1100, 25, true, (0.20f, 0.18f, 0.16f), (0.12f, 0.09f, 0.08f),
            "Black heartwood, worth a fortune. Heavier than water: it sinks, so it can't be floated home."),
    };
}

/// <summary>A great tree in the landing's stand. Radius is at chest height; the bole is the clear, usable trunk.</summary>
public sealed record StandTree(int Id, SpeciesId Species, float X, float Z, float Height, float R, float Bole);

public enum ChopResult { Notch, NotchDone, Back, Fall, FinishNotch, WrongSide }

/// <summary>
/// Felling as the real technique (ported from the browser's sim/timber.ts): cut a notch on the side the tree should
/// fall, then the back cut from the opposite side. Each stroke's depth depends on its timing (<see cref="SwingQuality"/>).
/// A back cut made off to one side skews the fall the other way round the hinge.
/// Angles are yaws from the trunk: direction (sin a, cos a).
/// </summary>
public sealed class Felling
{
    private const float NotchPerStroke = 0.36f, BackPerStroke = 0.22f;
    private const float NotchSide = 0.8f, BackSide = 1.3f;

    public readonly StandTree Tree;
    public float? NotchAngle;
    public float NotchDepth, BackDepth;
    private float _backSum;
    public float? FallAngle;

    public Felling(StandTree tree) => Tree = tree;
    public bool NotchDone => NotchDepth >= 1;
    public float? BackAngle => BackDepth > 0 ? _backSum / BackDepth : null;

    /// <summary>One axe stroke by a feller standing in direction <paramref name="from"/> from the trunk.</summary>
    public ChopResult Chop(float from, float quality)
    {
        if (FallAngle != null) return ChopResult.WrongSide;
        NotchAngle ??= from; // the first cut decides the notch side
        float toNotch = MathF.Abs(AngleDiff(from, NotchAngle.Value));
        if (!NotchDone)
        {
            if (toNotch > NotchSide) return ChopResult.FinishNotch;
            NotchDepth = MathF.Min(1, NotchDepth + quality * NotchPerStroke);
            return NotchDone ? ChopResult.NotchDone : ChopResult.Notch;
        }
        float opposite = NotchAngle.Value + MathF.PI;
        float off = AngleDiff(from, opposite);
        if (MathF.Abs(off) > BackSide) return ChopResult.WrongSide;
        float add = quality * BackPerStroke;
        _backSum += (opposite + off) * add;   // relative to the opposite point, so the mean never wraps
        BackDepth += add;
        if (BackDepth < 1) return ChopResult.Back;
        float skew = Math.Clamp(AngleDiff(BackAngle!.Value, opposite) * 0.5f, -0.8f, 0.8f);
        FallAngle = NotchAngle.Value - skew;
        return ChopResult.Fall;
    }

    public static float AngleDiff(float a, float b)
    {
        float d = a - b;
        while (d > MathF.PI) d -= MathF.Tau;
        while (d < -MathF.PI) d += MathF.Tau;
        return d;
    }

    /// <summary>Seconds per swing cycle of the axe meter.</summary>
    public const float SwingPeriod = 1.1f;

    /// <summary>Stroke quality from the swing phase at release (top of the swing at 0.5). Assist: at least "good".</summary>
    public static float SwingQuality(float phase, bool assist = false)
    {
        float p = ((phase % 1) + 1) % 1;
        float d = MathF.Abs(p - 0.5f);
        float q = d < 0.07f ? 1 : d < 0.18f ? 0.65f : 0.35f;
        return assist ? MathF.Max(q, 0.65f) : q;
    }
}

/// <summary>A falling tree pivoting on its hinge like a tipping rod: θ'' = (3g / 2H)·sin θ. Slow, then fast, then thump.</summary>
public sealed class FallAnim
{
    public float Theta = 0.03f;
    private float _w;
    private readonly float _height;
    public bool Done;
    public FallAnim(float height) => _height = height;

    public bool Step(float dt)
    {
        if (Done) return true;
        _w += 3 * 9.81f / (2 * _height) * MathF.Sin(Theta) * dt;
        Theta += _w * dt;
        if (Theta >= MathF.PI / 2 - 0.02f) { Theta = MathF.PI / 2 - 0.02f; Done = true; }
        return Done;
    }
}
