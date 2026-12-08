using System;
using System.Collections.Generic;
using System.Linq;

namespace Riverborn.Core;

/// <summary>What logs lie on and float in.</summary>
public interface ILogEnv
{
    float GroundAt(float x, float z);
    /// <summary>Water depth (negative on land).</summary>
    float DepthAt(float x, float z);
    (float X, float Z) FlowAt(float x, float z);
    /// <summary>Rolling resistance (sticky mud, slick chute).</summary>
    float FrictionAt(float x, float z);
    /// <summary>Slack water behind the boom where floating logs are kept.</summary>
    (float X, float Z, float R) Bay { get; }
    /// <summary>Standing trees: logs stop against them.</summary>
    IReadOnlyList<(float X, float Z, float R)> Posts { get; }
}

/// <summary>A skid: a thin roller laid on the ground as a rail from (X1, Z1) to (X2, Z2).</summary>
public readonly record struct Skid(float X1, float Z1, float X2, float Z2)
{
    public float DistanceTo(float x, float z)
    {
        float sx = X2 - X1, sz = Z2 - Z1, l2 = sx * sx + sz * sz;
        float t = Math.Clamp(((x - X1) * sx + (z - Z1) * sz) / l2, 0, 1);
        float px = X1 + sx * t - x, pz = Z1 + sz * t - z;
        return MathF.Sqrt(px * px + pz * pz);
    }
}

public enum LogState { Land, Float, Sunk, Raft }
public enum LogEventKind { Splash, Sink, Thud, Roll }
public readonly record struct LogEvent(LogEventKind Kind, LogBody Log, float Strength);

/// <summary>
/// A log as a simple rigid body (ported from the browser's sim/logs.ts). On land it rolls only sideways and resists
/// sliding endways; it rolls by itself only where the slope across it beats the ground's rolling resistance (sticky
/// mud needs a steep bank; skids or the slick chute need hardly any). A lever push in the middle rolls it, near an
/// end swings it round. In the water it floats in the bay behind the boom, or sinks if heavier than water.
/// Axis = (sin Yaw, cos Yaw); Perp = (cos Yaw, −sin Yaw) is the rolling direction.
/// </summary>
public sealed class LogBody
{
    private static int _nextId = 1;
    public readonly int Id = _nextId++;
    public readonly SpeciesId Species;
    public float X, Z, Yaw, Len;
    public readonly float R;
    public float VX, VZ, Omega;
    /// <summary>Accumulated roll about its own axis (for drawing the bark turning).</summary>
    public float Roll;
    public LogState State = LogState.Land;
    /// <summary>Still carries its crown (just felled, before limbing): it won't budge.</summary>
    public bool Crown;
    /// <summary>Lashed into a raft under construction: held still.</summary>
    public bool Pinned;
    /// <summary>Height of the axis at its middle, and its tilt (rad, + = the +axis end higher), set by the step.</summary>
    public float Y, Pitch;

    public LogBody(SpeciesId species, float x, float z, float yaw, float len, float r)
    { Species = species; X = x; Z = z; Yaw = yaw; Len = len; R = r; }

    public Species Info => Core.Species.All[Species];
    public float Mass => Info.Density * MathF.PI * R * R * Len;
    public float Inertia => Mass * Len * Len / 12;
    public (float X, float Z) Axis => (MathF.Sin(Yaw), MathF.Cos(Yaw));
    public (float X, float Z) Perp => (MathF.Cos(Yaw), -MathF.Sin(Yaw));
    public float Speed => MathF.Sqrt(VX * VX + VZ * VZ);
    public bool Floats => Info.Floats;

    public ((float X, float Z) A, (float X, float Z) B) Ends()
    {
        var (ax, az) = Axis; float h = Len / 2;
        return ((X - ax * h, Z - az * h), (X + ax * h, Z + az * h));
    }

    /// <summary>Signed distance along the axis of the point nearest (px, pz), clamped to the log.</summary>
    public float Along(float px, float pz)
    {
        var (ax, az) = Axis;
        return Math.Clamp((px - X) * ax + (pz - Z) * az, -Len / 2, Len / 2);
    }

    /// <summary>Distance from a point to the log's surface (negative inside).</summary>
    public float Distance(float px, float pz)
    {
        float t = Along(px, pz); var (ax, az) = Axis;
        float dx = px - (X + ax * t), dz = pz - (Z + az * t);
        return MathF.Sqrt(dx * dx + dz * dz) - R;
    }

    /// <summary>A push (impulse, N·s) at a point: sideways rolls it, off-centre swings it (harder on land).</summary>
    public void Push(float px, float pz, float jx, float jz)
    {
        if (Crown || State is LogState.Sunk or LogState.Raft) return;
        var (perpX, perpZ) = Perp; var (ax, az) = Axis;
        float jp = jx * perpX + jz * perpZ;
        float s = Along(px, pz), m = Mass;
        float grip = State == LogState.Land ? 0.45f : 1;
        VX += perpX * jp / m; VZ += perpZ * jp / m;
        if (State == LogState.Float)
        {
            float ja = jx * ax + jz * az;
            VX += ax * ja / m; VZ += az * ja / m;
        }
        // An off-centre push swings the log: d(axis)/d(yaw) = perp, so pushing the +s end toward +perp raises the yaw.
        Omega += s * jp / Inertia * grip;
    }

    /// <summary>Cut in two at distance <paramref name="at"/> from the start end (the −axis end). The top end tapers.</summary>
    public (LogBody A, LogBody B) Split(float at)
    {
        var (ax, az) = Axis; var start = Ends().A;
        float l1 = at, l2 = Len - at;
        var a = new LogBody(Species, start.X + ax * l1 / 2, start.Z + az * l1 / 2, Yaw, l1, R) { State = State, Y = Y };
        var b = new LogBody(Species, start.X + ax * (l1 + l2 / 2), start.Z + az * (l1 + l2 / 2), Yaw, l2, R * 0.93f) { State = State, Y = Y };
        return (a, b);
    }

    /// <summary>Lying across one of the skids, so it can roll along it.</summary>
    public bool OnSkid(IReadOnlyList<Skid> skids)
    {
        var (ax, az) = Axis;
        foreach (var k in skids)
        {
            float sx = k.X2 - k.X1, sz = k.Z2 - k.Z1, l = MathF.Sqrt(sx * sx + sz * sz);
            float ux = sx / l, uz = sz / l;
            if (MathF.Abs(ux * ax + uz * az) >= 0.6f) continue; // the rail must run across the log
            float t = (X - k.X1) * ux + (Z - k.Z1) * uz;
            float off = MathF.Abs(-(X - k.X1) * uz + (Z - k.Z1) * ux);
            if (t > -0.4f && t < l + 0.4f && off < Len / 2) return true;
        }
        return false;
    }
}

public static class Logs
{
    public const float G = 9.81f, SkidMud = 0.025f;
    /// <summary>Lever impulse at full strain (N·s).</summary>
    public const float LeverImpulse = 2200; // browser 1500: a heave should visibly roll even a big mahogany log

    /// <summary>
    /// How a log lies on the ground: tilted along it from end to end, and lifted onto any rise in between, so it rests
    /// on the ground instead of floating over a dip or sinking into a bump. Returns the axis height at the middle and
    /// the pitch (+ = the +axis end higher).
    /// </summary>
    public static (float Y, float Pitch) Rest(LogBody log, ILogEnv env)
    {
        var (a, b) = log.Ends();
        float ga = env.GroundAt(a.X, a.Z), gb = env.GroundAt(b.X, b.Z);
        float lift = 0;
        for (int i = 1; i < 6; i++)
        {
            float t = i / 6f;
            float g = env.GroundAt(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
            lift = MathF.Max(lift, g - (ga + (gb - ga) * t));
        }
        return ((ga + gb) / 2 + lift + log.R, MathF.Atan2(gb - ga, log.Len));
    }

    /// <summary>Axis height at the middle when lying on the ground.</summary>
    public static float RestHeight(LogBody log, ILogEnv env) => Rest(log, env).Y;

    /// <summary>Advance all logs one step; returns what happened (sounds, hints).</summary>
    public static List<LogEvent> Step(List<LogBody> logs, float dt, ILogEnv env, IReadOnlyList<Skid> skids)
    {
        var events = new List<LogEvent>();
        foreach (var log in logs)
        {
            if (log.State == LogState.Land) StepLand(log, dt, env, skids, events);
            else if (log.State == LogState.Float)
            {
                if (log.Pinned) { log.VX = log.VZ = log.Omega = 0; } else StepFloat(log, dt, env);
            }
        }
        Collide(logs, env, events);
        foreach (var log in logs)
        {
            if (log.State is LogState.Raft or LogState.Sunk) continue;
            log.X += log.VX * dt; log.Z += log.VZ * dt;
            log.Yaw += log.Omega * dt;
            var (px, pz) = log.Perp;
            log.Roll += (log.VX * px + log.VZ * pz) * dt / log.R;
            if (log.State == LogState.Land && !log.Crown && env.DepthAt(log.X, log.Z) > log.R * 0.8f)
            {
                log.State = log.Floats ? LogState.Float : LogState.Sunk;
                events.Add(new LogEvent(log.Floats ? LogEventKind.Splash : LogEventKind.Sink, log, MathF.Min(1, 0.4f + log.Speed)));
                if (!log.Floats) log.VX = log.VZ = log.Omega = 0;
            }
            if (log.State == LogState.Land) (log.Y, log.Pitch) = Rest(log, env);
            else if (log.State != LogState.Raft) log.Pitch *= 0.9f; // afloat or sunk: it lies level
            log.Y = log.State switch
            {
                LogState.Land => log.Y,
                LogState.Float => SurfaceUnder(log, env) + log.R * (1 - 2 * log.Info.Density / 1000f) * 0.9f,
                LogState.Sunk => env.GroundAt(log.X, log.Z) + log.R,
                _ => log.Y,
            };
        }
        return events;
    }

    private static float SurfaceUnder(LogBody log, ILogEnv env) => env.GroundAt(log.X, log.Z) + MathF.Max(0, env.DepthAt(log.X, log.Z));

    private static void StepLand(LogBody log, float dt, ILogEnv env, IReadOnlyList<Skid> skids, List<LogEvent> events)
    {
        if (log.Crown) { log.VX = log.VZ = log.Omega = 0; return; }
        const float e = 0.5f;
        float gx = (env.GroundAt(log.X + e, log.Z) - env.GroundAt(log.X - e, log.Z)) / (2 * e);
        float gz = (env.GroundAt(log.X, log.Z + e) - env.GroundAt(log.X, log.Z - e)) / (2 * e);
        var (px, pz) = log.Perp; var (ax, az) = log.Axis;
        float slope = -(gx * px + gz * pz);
        float mu = log.OnSkid(skids) ? SkidMud : env.FrictionAt(log.X, log.Z);
        float vp = log.VX * px + log.VZ * pz, va = log.VX * ax + log.VZ * az;
        // A rolling solid cylinder accelerates at 2/3 g·slope; the ground resists with μ.
        float drive = 2f / 3f * G * slope, resist = 2f / 3f * G * mu;
        float was = vp;
        if (MathF.Abs(vp) < 0.03f && MathF.Abs(drive) <= resist) vp = 0;
        else
        {
            float sgn = MathF.Sign(vp != 0 ? vp : drive);
            vp += (drive - sgn * resist) * dt;
            if (was != 0 && MathF.Sign(vp) != MathF.Sign(was) && MathF.Abs(drive) <= resist) vp = 0;
        }
        if (MathF.Abs(was) < 0.05f && MathF.Abs(vp) >= 0.05f) events.Add(new LogEvent(LogEventKind.Roll, log, 0.5f));
        va *= MathF.Exp(-dt * 10);
        log.VX = px * vp + ax * va;
        log.VZ = pz * vp + az * va;
        log.Omega *= MathF.Exp(-dt * 6);
    }

    private static void StepFloat(LogBody log, float dt, ILogEnv env)
    {
        var (fx, fz) = env.FlowAt(log.X, log.Z);
        var b = env.Bay;
        float dBay = MathF.Sqrt((log.X - b.X) * (log.X - b.X) + (log.Z - b.Z) * (log.Z - b.Z));
        bool inBay = dBay < b.R + 8;
        float k = inBay ? 0.05f : 0.8f;
        float relax = 1 - MathF.Exp(-dt * (inBay ? 1.2f : 0.5f));
        log.VX += (fx * k - log.VX) * relax;
        log.VZ += (fz * k - log.VZ) * relax;
        if (inBay && dBay > b.R)
        {
            log.VX += (b.X - log.X) / dBay * 0.4f * dt;
            log.VZ += (b.Z - log.Z) / dBay * 0.4f * dt;
        }
        if (env.DepthAt(log.X, log.Z) < log.R * 0.5f) { log.VX *= MathF.Exp(-dt * 4); log.VZ *= MathF.Exp(-dt * 4); }
        log.Omega *= MathF.Exp(-dt * 1.5f);
    }

    private static void Collide(List<LogBody> logs, ILogEnv env, List<LogEvent> events)
    {
        var live = logs.Where(l => l.State is LogState.Land or LogState.Float).ToList();
        for (int i = 0; i < live.Count; i++)
        {
            var A = live[i];
            for (int j = i + 1; j < live.Count; j++)
            {
                var B = live[j];
                if (A.State != B.State) continue;
                float cd = MathF.Sqrt((A.X - B.X) * (A.X - B.X) + (A.Z - B.Z) * (A.Z - B.Z));
                if (cd > (A.Len + B.Len) / 2 + A.R + B.R) continue;
                var (pa, pb) = ClosestPoints(A, B);
                float dx = pb.X - pa.X, dz = pb.Z - pa.Z, d = MathF.Sqrt(dx * dx + dz * dz), min = A.R + B.R;
                if (d >= min || d < 1e-6f || (A.Pinned && B.Pinned)) continue;
                float nx = dx / d, nz = dz / d, over = min - d;
                float sa = A.Pinned ? 0 : B.Pinned ? 1 : 0.5f, sb = 1 - sa;
                A.X -= nx * over * sa; A.Z -= nz * over * sa;
                B.X += nx * over * sb; B.Z += nz * over * sb;
                float rel = (B.VX - A.VX) * nx + (B.VZ - A.VZ) * nz;
                if (rel < 0)
                {
                    float ma = A.Pinned ? 1e9f : A.Mass, mb = B.Pinned ? 1e9f : B.Mass;
                    float J = -rel * ma * mb / (ma + mb) * 1.2f;
                    A.VX -= nx * J / ma; A.VZ -= nz * J / ma;
                    B.VX += nx * J / mb; B.VZ += nz * J / mb;
                    if (-rel > 0.5f) events.Add(new LogEvent(LogEventKind.Thud, A, MathF.Min(1, -rel)));
                }
            }
            if (A.State != LogState.Land) continue;
            foreach (var post in env.Posts)
            {
                float dist = A.Distance(post.X, post.Z) - post.R;
                if (dist >= 0) continue;
                float t = A.Along(post.X, post.Z); var (ax, az) = A.Axis;
                float nx = A.X + ax * t - post.X, nz = A.Z + az * t - post.Z;
                float d = MathF.Sqrt(nx * nx + nz * nz); if (d < 1e-6f) d = 1;
                nx /= d; nz /= d;
                A.X -= nx * dist; A.Z -= nz * dist;
                float into = A.VX * nx + A.VZ * nz;
                if (into < 0)
                {
                    A.VX -= nx * into; A.VZ -= nz * into;
                    if (-into > 0.5f) events.Add(new LogEvent(LogEventKind.Thud, A, MathF.Min(1, -into)));
                }
            }
        }
    }

    private static ((float X, float Z), (float X, float Z)) ClosestPoints(LogBody A, LogBody B)
    {
        (float X, float Z) pb = (B.X, B.Z), pa = (A.X, A.Z);
        for (int k = 0; k < 4; k++)
        {
            float ta = A.Along(pb.X, pb.Z); var (aax, aaz) = A.Axis;
            pa = (A.X + aax * ta, A.Z + aaz * ta);
            float tb = B.Along(pa.X, pa.Z); var (bax, baz) = B.Axis;
            pb = (B.X + bax * tb, B.Z + baz * tb);
        }
        return (pa, pb);
    }
}
