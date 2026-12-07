using System;
using System.Collections.Generic;

namespace Riverborn.Core;

/// <summary>
/// The forest landing (ported from the browser's sim/valley.ts): the stand of great trees, the mud chute cut down the
/// bank into the water, the raft bay behind its vine boom, the skid pile and where the canoe is drawn up.
/// Landing-local coordinates: u metres INLAND from the bank, v metres DOWNSTREAM.
/// The chute is a <see cref="IGroundEdit"/>: add the landing to the course before the field is baked.
/// </summary>
public sealed class Landing : IGroundEdit
{
    public const float Mud = 0.12f, ChuteMud = 0.015f;
    public const float ChuteLength = 22f, ChuteHalfWidth = 2.2f;
    public const float ClearingReach = 46f, ClearingHalfLen = 38f;

    public readonly RiverCourse Course;
    public readonly float S, Eta;
    public readonly int Side;
    public readonly (float X, float Z) Bank, Inland, Along;
    public readonly (float X, float Z, float R) Bay;
    public readonly (float X, float Z, float Yaw) Canoe;
    public readonly (float X, float Z) Spawn, SkidPile;
    public readonly List<StandTree> Trees = new();
    private readonly float _chuteTop;

    /// <param name="s">Where along the river (default: the course's forest landmark; BadWORLD's landing marker can move it).</param>
    /// <param name="side">Which bank: +1 left, −1 right (looking downstream).</param>
    public Landing(RiverCourse r, float? s = null, int? side = null)
    {
        Course = r;
        S = s ?? r.Forest.S; Side = side ?? r.Forest.Side;
        var c = r.At(S);
        Eta = r.NormalSurfaceAt(S);
        Bank = r.PointAt(S, Side * c.Width / 2);
        Inland = (MathF.Cos(c.Theta) * Side, -MathF.Sin(c.Theta) * Side); // +n is (cos θ, −sin θ)
        Along = (MathF.Sin(c.Theta), MathF.Cos(c.Theta));
        var b = World(-7, 0); Bay = (b.X, b.Z, 12);
        var cn = World(-1.2f, -17); Canoe = (cn.X, cn.Z, MathF.Atan2(Along.X, Along.Z));
        Spawn = World(3, -14);
        SkidPile = World(20, 5.5f);
        var top = World(ChuteLength, 0);
        _chuteTop = r.NaturalGroundAt(top.X, top.Z);
        PlaceStand();
    }

    public (float U, float V) Local(float x, float z)
    {
        float dx = x - Bank.X, dz = z - Bank.Z;
        return (dx * Inland.X + dz * Inland.Z, dx * Along.X + dz * Along.Z);
    }

    public (float X, float Z) World(float u, float v) =>
        (Bank.X + Inland.X * u + Along.X * v, Bank.Z + Inland.Z * u + Along.Z * v);

    /// <summary>The chute: a straight muddy ramp from the top of the bank into the water.</summary>
    public float Apply(float x, float z, float ground)
    {
        var (u, v) = Local(x, z);
        if (u < -6 || u > ChuteLength + 4 || MathF.Abs(v) > ChuteHalfWidth + 3) return ground;
        float bottom = Eta - 0.9f;
        float ramp = bottom + (_chuteTop - bottom) * Math.Clamp((u + 4) / (ChuteLength + 4), 0f, 1f);
        float k = Noise.SmoothStep(ChuteHalfWidth + 2.5f, ChuteHalfWidth, MathF.Abs(v)) * Noise.SmoothStep(ChuteLength + 4, ChuteLength, u);
        return ground + (MathF.Min(ramp, ground + 0.2f) - ground) * k;
    }

    /// <summary>Rolling resistance for a log: slick in the chute, sticky mud elsewhere.</summary>
    public float FrictionAt(float x, float z)
    {
        var (u, v) = Local(x, z);
        return u > -6 && u < ChuteLength + 1 && MathF.Abs(v) < ChuteHalfWidth ? ChuteMud : Mud;
    }

    /// <summary>Inside the worked-open forest at the landing (no jungle here, room to work).</summary>
    public bool InClearing(float x, float z, float margin = 0)
    {
        var (u, v) = Local(x, z);
        return u > -40 && u < ClearingReach + margin && MathF.Abs(v) < ClearingHalfLen + margin;
    }

    /// <summary>
    /// Seven great trees on fixed slots, each jittered by its own seed (BadWORLD: one tree never moves another),
    /// kept off the chute and the path up from the canoe.
    /// </summary>
    private void PlaceStand()
    {
        (float U, float V)[] slots = { (13, 24), (17, -28), (24, 13), (27, -15), (33, 27), (36, -4), (40, -24), (31, 8) };
        SpeciesId[] kinds = { SpeciesId.Mahogany, SpeciesId.Iroko, SpeciesId.Obeche, SpeciesId.Mahogany, SpeciesId.Iroko, SpeciesId.Obeche, SpeciesId.Ebony };
        ulong seed = Course.Seed ^ 0x7eeu;
        int id = 0;
        foreach (var (su, sv) in slots)
        {
            if (id == kinds.Length) break;
            float h(int ch) => Noise.Hash01(seed, id, ch);
            float u = su + 5 * (h(0) - 0.5f), v = sv + 5 * (h(1) - 0.5f);
            if (MathF.Abs(v) < 7 && u < 26) continue;        // keep the chute and its top clear
            if (u < 14 && v < -10 && v > -24) continue;      // and the canoe's path
            var sp = kinds[id];
            float height = sp == SpeciesId.Ebony ? 14 + 4 * h(2) : sp == SpeciesId.Obeche ? 20 + 6 * h(2) : 22 + 7 * h(2);
            float rad = sp == SpeciesId.Ebony ? 0.28f + 0.06f * h(3) : 0.36f + 0.14f * h(3);
            var (x, z) = World(u, v);
            Trees.Add(new StandTree(id, sp, x, z, height, rad, MathF.Round(height * 0.6f)));
            id++;
        }
    }
}

/// <summary>The landing as an <see cref="ILogEnv"/>: the course's ground (chute included), the baked field's water.</summary>
public sealed class LandingEnv : ILogEnv
{
    private readonly Landing _l;
    private readonly IWaterEnv _water;
    public readonly List<(float X, float Z, float R)> PostList = new();
    public LandingEnv(Landing l, IWaterEnv water) { _l = l; _water = water; }
    public float GroundAt(float x, float z) => _l.Course.GroundAt(x, z);
    public float DepthAt(float x, float z) => _water.DepthAt(x, z);
    public (float X, float Z) FlowAt(float x, float z) => _water.FlowAt(x, z);
    public float FrictionAt(float x, float z) => _l.FrictionAt(x, z);
    public (float X, float Z, float R) Bay => _l.Bay;
    public IReadOnlyList<(float X, float Z, float R)> Posts => PostList;
}
