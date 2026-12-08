using System;
using System.Collections.Generic;

namespace Riverborn.Core;

/// <summary>What the canoe floats on: the river, or a test pool.</summary>
public interface IWaterEnv
{
    (float X, float Z) FlowAt(float x, float z);
    /// <summary>Water depth (m); negative on dry land.</summary>
    float DepthAt(float x, float z);
    IReadOnlyList<RiverCourse.Obstacle> Obstacles { get; }
}

/// <summary>The river as an <see cref="IWaterEnv"/> (one projection per query).</summary>
public sealed class RiverEnv : IWaterEnv
{
    public readonly RiverCourse Course;
    public RiverEnv(RiverCourse course) => Course = course;
    public (float X, float Z) FlowAt(float x, float z) => Course.FlowAt(x, z);
    public float DepthAt(float x, float z) => Course.DepthAt(x, z);
    public IReadOnlyList<RiverCourse.Obstacle> Obstacles => Course.Obstacles;
}

public enum PaddleSide { Left, Right }
public enum StrokeKind { Forward, Back, Pole }
public enum CanoeEvent { Catch, Rushed, TooDeep, Tired, Ground, Bump, Grab, Release, NoGrip }

public sealed class Stroke
{
    public PaddleSide Side;
    public StrokeKind Kind;
    public float T, Dur, Power;
    /// <summary>Became a sweep (turning) stroke because the key was held.</summary>
    public bool Sweep;
    public bool Held;
    /// <summary>0..1 through the stroke (for the paddle animation).</summary>
    public float Progress => Math.Clamp(T / Dur, 0f, 1f);
}

/// <summary>
/// The dugout: a 2D rigid body on the water (position, heading, velocity, yaw rate), driven by paddle strokes and by
/// drag against the LOCAL current at bow and stern, so a bend's current grabs the bow and swings the canoe.
/// Ported from the browser prototype (src/sim/canoe.ts).
///
/// Godot conventions: heading ψ points the canoe along (sin ψ, cos ψ) (node rotation.y = ψ, bow at +Z).
/// The paddler's right is R = (−cos ψ, sin ψ). <see cref="YawRight"/> &gt; 0 turns to the right, which DEcreases ψ.
/// </summary>
public sealed class CanoeSim
{
    public const float Length = 5.2f, Mass = 220f, Draft = 0.22f;
    // StrokeForce 290 (browser 185): Tom found the canoe too weak for the current ("my efforts are in vain").
    public const float StrokeForce = 290f, StrokeDur = 0.8f, PullShare = 0.7f, TimingWindow = 0.6f, SweepAfter = 0.25f;
    public const float PoleDepth = 1.6f;
    private const float DragFwdQuad = 11, DragFwdLin = 8, DragSideQuad = 260, DragSideLin = 120, DragYaw = 60;

    public float X, Z, VX, VZ, Psi;
    /// <summary>Yaw rate (rad/s), + = turning right.</summary>
    public float YawRight;
    public float Stamina = 1;
    /// <summary>Consecutive well-timed alternating strokes (0..4).</summary>
    public int Streak;
    public Stroke? Stroke;
    public PaddleSide LastSide = PaddleSide.Right;
    public float Idle = 10;
    public bool Holding, Grounded;
    public readonly List<CanoeEvent> Events = new();
    private static readonly float Inertia = Mass * Length * Length / 12f;

    public CanoeSim(float x = 0, float z = 0, float psi = 0) { X = x; Z = z; Psi = psi; }

    public float Speed => MathF.Sqrt(VX * VX + VZ * VZ);
    public float ForwardSpeed => VX * MathF.Sin(Psi) + VZ * MathF.Cos(Psi);
    public float Rhythm => 1 + 0.06f * Streak;
    public float Fatigue => 0.45f + 0.55f * Smooth01(Stamina / 0.25f);

    public void Paddle(PaddleSide side) => StartStroke(side, StrokeKind.Forward);
    /// <summary>
    /// Steady paddling (hold W): Kito keeps an even rhythm by himself so the player can look around. Call every step:
    /// a new stroke starts as the last one ends. <paramref name="steer"/>: −1 turn left, +1 turn right (a stroke on the
    /// other side), 0 alternate. Capped at three rhythm pips: timing strokes by hand stays a little faster.
    /// </summary>
    public void SteadyStroke(int steer)
    {
        // An easy pace: a short pause after each stroke (a paddler looking around), so hand timing keeps an edge.
        if (Holding || Stroke != null || Idle < 0.12f) return;
        var side = steer < 0 ? PaddleSide.Right : steer > 0 ? PaddleSide.Left : LastSide == PaddleSide.Left ? PaddleSide.Right : PaddleSide.Left;
        Paddle(side); Release(side);
        if (Streak > 3) Streak = 3;
    }

    public void BackPaddle() => StartStroke(LastSide == PaddleSide.Left ? PaddleSide.Right : PaddleSide.Left, StrokeKind.Back);

    public void Pole(IWaterEnv env)
    {
        if (env.DepthAt(X, Z) > PoleDepth) { Events.Add(CanoeEvent.TooDeep); return; }
        StartStroke(LastSide, StrokeKind.Pole);
    }

    public void Release(PaddleSide side) { if (Stroke != null && Stroke.Side == side) Stroke.Held = false; }

    public void ToggleHold(IWaterEnv env)
    {
        if (Holding) { Holding = false; Events.Add(CanoeEvent.Release); return; }
        if (CanGrab(env)) { Holding = true; Stroke = null; Events.Add(CanoeEvent.Grab); }
        else Events.Add(CanoeEvent.NoGrip);
    }

    public bool CanGrab(IWaterEnv env)
    {
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi), rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);
        foreach (float a in new[] { -2f, 0f, 2f })
        foreach (float b in new[] { -1.4f, 1.4f })
        {
            float px = X + fx * a + rx * b, pz = Z + fz * a + rz * b;
            if (env.DepthAt(px, pz) < 0.35f) return true;
            foreach (var o in env.Obstacles)
            {
                var (nx, nz) = o.Nearest(px, pz);
                if (MathF.Sqrt((px - nx) * (px - nx) + (pz - nz) * (pz - nz)) < o.SolidR + 0.3f) return true;
            }
        }
        return false;
    }

    private void StartStroke(PaddleSide side, StrokeKind kind)
    {
        Holding = false;
        float power = 1;
        var cur = Stroke;
        if (cur != null && cur.T < cur.Dur * TimingWindow)
        {
            // Rushed: the blade was yanked out early. Weaker, tiring, and it breaks the rhythm.
            power = 0.55f;
            Streak = 0;
            Events.Add(CanoeEvent.Rushed);
        }
        else if (kind == StrokeKind.Forward)
        {
            bool inRhythm = cur != null || Idle < 0.6f;
            if (inRhythm && side != LastSide) Streak = Math.Min(4, Streak + 1);
            else if (!inRhythm) Streak = 0;
        }
        // A good stroke is cheap; rushed ones and the pole are not. With a full rhythm (4 pips) the regeneration below
        // matches a steady stroke rate (~1.3/s), so a steady paddler can hold mid-river; mashing still exhausts.
        float cost = kind == StrokeKind.Pole ? 0.04f : power < 1 ? 0.04f : 0.012f;
        Stamina = MathF.Max(0, Stamina - cost);
        if (Stamina < 0.2f) Events.Add(CanoeEvent.Tired);
        Stroke = new Stroke { Side = side, Kind = kind, Dur = kind == StrokeKind.Pole ? 1.1f : StrokeDur, Power = power, Held = true };
        LastSide = side;
        Idle = 0;
        Events.Add(CanoeEvent.Catch);
    }

    public void Step(float dt, IWaterEnv env)
    {
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi);   // forward
        float rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);  // right
        float Fx = 0, Fz = 0, tau = 0;                     // tau: torque turning right
        float half = Length / 2;
        // Drag acts along the whole hull; lumped at two points at the hull's radius of gyration (L / 2√3).
        float arm = half / MathF.Sqrt(3);

        float shallowest = float.MaxValue;
        foreach (int sign in new[] { 1, -1 })
        {
            float px = X + fx * arm * sign, pz = Z + fz * arm * sign;
            // Velocity of this end: the body's plus its turning (turning right moves the bow right).
            float vpx = VX + YawRight * arm * sign * rx, vpz = VZ + YawRight * arm * sign * rz;
            var u = env.FlowAt(px, pz);
            float relx = vpx - u.X, relz = vpz - u.Z;
            float relF = relx * fx + relz * fz, relS = relx * rx + relz * rz;
            float dF = -(DragFwdQuad / 2) * relF * MathF.Abs(relF) - (DragFwdLin / 2) * relF;
            float dS = -(DragSideQuad / 2) * relS * MathF.Abs(relS) - (DragSideLin / 2) * relS;
            Fx += fx * dF + rx * dS;
            Fz += fz * dF + rz * dS;
            tau += sign * arm * dS;
            // The bottom (at the real bow and stern): scrape, and get nudged toward deeper water.
            float depth = env.DepthAt(X + fx * half * sign, Z + fz * half * sign);
            shallowest = MathF.Min(shallowest, depth);
            if (depth < Draft)
            {
                float k = MathF.Min(1, (Draft - depth) / 0.3f);
                Fx -= vpx * 900 * k;
                Fz -= vpz * 900 * k;
                var (gx, gz) = DepthGradient(env, px, pz);
                Fx += gx * 500 * k;
                Fz += gz * 500 * k;
                tau -= YawRight * 250 * k;
            }
        }
        bool was = Grounded;
        Grounded = shallowest < Draft;
        if (Grounded && !was) Events.Add(CanoeEvent.Ground);
        tau -= DragYaw * YawRight;

        var s = Stroke;
        if (s != null)
        {
            s.T += dt;
            if (s.Held && s.Kind == StrokeKind.Forward && s.T > SweepAfter) s.Sweep = true;
            float pull = PullShare * s.Dur;
            if (s.T < pull)
            {
                float profile = MathF.Sin(MathF.PI * s.T / pull);
                float P = StrokeForce * s.Power * Fatigue * profile;
                float turn = s.Side == PaddleSide.Left ? 1 : -1; // a stroke on the left pushes the bow right
                if (s.Kind == StrokeKind.Forward)
                {
                    float fwd = s.Sweep ? 0.3f : Rhythm;
                    Fx += fx * P * fwd; Fz += fz * P * fwd;
                    tau += turn * P * (s.Sweep ? 1.3f : 0.4f);
                }
                else if (s.Kind == StrokeKind.Back)
                {
                    Fx -= fx * P * 0.7f; Fz -= fz * P * 0.7f;
                    tau -= turn * P * 0.3f;
                }
                else { Fx += fx * P * 1.7f; Fz += fz * P * 1.7f; }
            }
            if (s.T >= s.Dur) Stroke = null;
        }
        else
        {
            Idle += dt;
            if (Idle > 1.2f) Streak = 0;
        }

        float regen = Holding ? 0.12f : Idle > 0.8f ? 0.07f : 0.0042f * Streak;
        Stamina = MathF.Min(1, Stamina + regen * dt);

        VX += Fx / Mass * dt;
        VZ += Fz / Mass * dt;
        YawRight += tau / Inertia * dt;
        if (Holding)
        {
            float k = MathF.Min(1, dt * 4);
            VX -= VX * k; VZ -= VZ * k; YawRight -= YawRight * k;
        }
        X += VX * dt;
        Z += VZ * dt;
        Psi -= YawRight * dt;
        BumpObstacles(env);
    }

    private void BumpObstacles(IWaterEnv env)
    {
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi);
        foreach (var o in env.Obstacles)
        foreach (float a in new[] { -2.2f, 0f, 2.2f })
        {
            float px = X + fx * a, pz = Z + fz * a;
            var (ox, oz) = o.Nearest(px, pz);
            float dx = px - ox, dz = pz - oz;
            float d = MathF.Sqrt(dx * dx + dz * dz), min = o.SolidR + 0.45f;
            if (d >= min || d <= 1e-4f) continue;
            float nx = dx / d, nz = dz / d;
            X += nx * (min - d); Z += nz * (min - d);
            float into = VX * nx + VZ * nz;
            if (into < 0)
            {
                VX -= nx * into * 1.3f; VZ -= nz * into * 1.3f;
                if (into < -0.4f) Events.Add(CanoeEvent.Bump);
            }
            // The hull pivots around the contact: a push on the bow's left side (normal toward its right) turns it right.
            float rightComp = nx * -MathF.Cos(Psi) + nz * MathF.Sin(Psi);
            YawRight += MathF.Sign(a) * rightComp * (min - d) * 0.6f;
        }
    }

    public List<CanoeEvent> DrainEvents()
    {
        var e = new List<CanoeEvent>(Events);
        Events.Clear();
        return e;
    }

    private static (float, float) DepthGradient(IWaterEnv env, float x, float z)
    {
        const float e = 0.6f;
        float gx = env.DepthAt(x + e, z) - env.DepthAt(x - e, z);
        float gz = env.DepthAt(x, z + e) - env.DepthAt(x, z - e);
        float l = MathF.Sqrt(gx * gx + gz * gz);
        return l > 0 ? (gx / l, gz / l) : (0, 0);
    }

    private static float Smooth01(float t)
    {
        float c = Math.Clamp(t, 0f, 1f);
        return c * c * (3 - 2 * c);
    }
}
