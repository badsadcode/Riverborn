using System;
using System.Collections.Generic;
using System.Linq;

namespace Riverborn.Core;

/// <summary>A lashing between two logs: where it sits, how neat it was (0..1), how much of it still holds (1 → 0).</summary>
public sealed class Lashing
{
    public LogBody A = null!, B = null!;
    public float X, Z, Quality, Strength = 1;
}

public readonly record struct LashSpot(LogBody A, LogBody B, float X, float Z);

public readonly record struct RaftStats(int Logs, float Length, float Width, float Mass, int Value, int Beams, float Load);

/// <summary>
/// Rafts (ported from the browser's sim/raft.ts). Building: two floating logs can be lashed where they lie parallel,
/// touching and overlapping along a good length; the biggest group of lashed logs is the raft.
/// </summary>
public static class Rafts
{
    private const float Parallel = 0.22f, MinOverlap = 1.5f;

    /// <summary>Pairs of floating logs close and parallel enough to lash.</summary>
    public static List<LashSpot> Spots(IEnumerable<LogBody> logs, IReadOnlyList<Lashing> existing)
    {
        var floating = logs.Where(l => l.State == LogState.Float).ToList();
        var outp = new List<LashSpot>();
        for (int i = 0; i < floating.Count; i++)
        for (int j = i + 1; j < floating.Count; j++)
        {
            var A = floating[i]; var B = floating[j];
            if (existing.Any(L => (L.A == A && L.B == B) || (L.A == B && L.B == A))) continue;
            if (Spot(A, B) is { } s) outp.Add(s);
        }
        return outp;
    }

    public static LashSpot? Spot(LogBody A, LogBody B)
    {
        float d = MathF.Abs(Felling.AngleDiff(A.Yaw, B.Yaw));
        if (MathF.Min(d, MathF.PI - d) > Parallel) return null;
        var (ax, az) = A.Axis; var (px, pz) = A.Perp;
        float dx = B.X - A.X, dz = B.Z - A.Z;
        float lateral = MathF.Abs(dx * px + dz * pz), gap = lateral - (A.R + B.R);
        if (gap < -0.25f || gap > 0.45f) return null;
        float t = dx * ax + dz * az;
        float lo = MathF.Max(-A.Len / 2, t - B.Len / 2), hi = MathF.Min(A.Len / 2, t + B.Len / 2);
        if (hi - lo < MinOverlap) return null;
        float mid = (lo + hi) / 2, side = MathF.Sign(dx * px + dz * pz); if (side == 0) side = 1;
        return new LashSpot(A, B, A.X + ax * mid + px * side * (A.R + gap / 2), A.Z + az * mid + pz * side * (A.R + gap / 2));
    }

    /// <summary>Connected groups of lashed logs (holding lashings only), largest first; singles left out.</summary>
    public static List<List<LogBody>> Groups(IReadOnlyList<LogBody> logs, IEnumerable<Lashing> lashings)
    {
        var parent = logs.ToDictionary(l => l, l => l);
        LogBody Find(LogBody x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        foreach (var L in lashings)
            if (L.Strength > 0 && parent.ContainsKey(L.A) && parent.ContainsKey(L.B)) parent[Find(L.A)] = Find(L.B);
        return logs.GroupBy(Find).Select(g => g.ToList()).Where(g => g.Count > 1).OrderByDescending(g => g.Count).ToList();
    }

    /// <summary>What a raft carries. Beams: floating hardwood at least <paramref name="beamLength"/> long. Load: share of buoyancy used.</summary>
    public static RaftStats Stats(IReadOnlyList<LogBody> logs, float beamLength = 5)
    {
        float mass = 0, buoy = 0, length = 0, width = 0; int value = 0, beams = 0;
        foreach (var l in logs)
        {
            float v = MathF.PI * l.R * l.R * l.Len; var sp = l.Info;
            mass += l.Mass; buoy += v * 1000;
            value += (int)MathF.Round(v * sp.Value * 10);
            if (sp.Hardwood && sp.Floats && l.Len >= beamLength - 1e-4f) beams++;
            length = MathF.Max(length, l.Len); width += l.R * 2;
        }
        const float crew = 70 + 220; // Kito, the canoe on top and gear (kg)
        return new RaftStats(logs.Count, length, width, mass, value, beams, (mass + crew) / MathF.Max(1, buoy));
    }
}

public enum RaftEvent { Bump, Ground, Loosen, Lost, Pole, TooDeep, Pinned, ScrapedFree }

/// <summary>
/// The raft floating home as one rigid body (ported from the browser's RaftSim): the current pushes at two points along
/// every log (little drag along a log, a lot across it), the long stern oar sweeps the stern across (and bites as a
/// rudder when the raft outruns the water), the pole pushes off the bottom, and hard knocks loosen the weakest lashing
/// until a log breaks free.
/// Godot conventions as <see cref="CanoeSim"/>: heading ψ → forward (sin ψ, cos ψ), right R = (−cos ψ, sin ψ),
/// <see cref="YawRight"/> &gt; 0 turns right (decreases ψ). Raft-local: lx to the right, lz forward.
/// </summary>
public sealed class RaftSim
{
    public sealed class Part { public LogBody Log = null!; public float Lx, Lz, Lyaw; }
    public const float OarMaxAngle = 0.9f, OarRate = 1.4f, OarScull = 600, OarRudder = 650; // scull: almost twice the browser's, so a loaded raft can be worked across the river

    public float X, Z, Psi, VX, VZ, YawRight;
    /// <summary>Stern oar angle (rad) and the player's input: −1 swing the bow left, +1 right.</summary>
    public float Oar, OarInput;
    public bool Grounded;
    public readonly List<Part> Parts;
    public readonly List<Lashing> Lashings;
    public readonly List<LogBody> Lost = new();
    public readonly List<RaftEvent> Events = new();
    public float Length, Width;
    private readonly Dictionary<int, float> _passing = new();
    private int _pinnedOn = -1;
    private float _poleCooldown, _contact, _stuckFor, _poleYaw, _poleLeft, _poleAccel, _lastContactAge = 99, _sampleClock;
    private readonly Queue<(float X, float Z)> _trail = new();
    private const float PoleTime = 0.6f;
    /// <summary>The pole is pushing right now (for Kito's animation).</summary>
    public bool Poling => _poleLeft > 0;
    private int _dbgGround; private float _dbgGx, _dbgGz, _dbgK;
    /// <summary>Diagnostics: grounded sample points, summed depth gradient (toward deeper water) and overlap.</summary>
    public string Debug => $"grounded points {_dbgGround}, sum k {_dbgK:0.00}, toward deeper ({_dbgGx:0.00}, {_dbgGz:0.00}), contact {_contact:0.00}, stuck {_stuckFor:0.0} s, on {_pinnedOn}, passing {_passing.Count}";
    /// <summary>Knocking against a rock or snag without getting anywhere (pole off!). After 5 s more it scrapes free.</summary>
    public bool Pinned => _stuckFor > 0.5f;

    public RaftSim(IReadOnlyList<LogBody> logs, IEnumerable<Lashing> lashings)
    {
        float m = 0, cx = 0, cz = 0;
        foreach (var l in logs) { m += l.Mass; cx += l.X * l.Mass; cz += l.Z * l.Mass; }
        X = cx / m; Z = cz / m; Psi = logs[0].Yaw;
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi), rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);
        Parts = logs.Select(log =>
        {
            float dx = log.X - X, dz = log.Z - Z;
            float ly = Felling.AngleDiff(log.Yaw, Psi);
            if (MathF.Abs(ly) > MathF.PI / 2) ly = Felling.AngleDiff(ly, MathF.PI); // a log is the same either way round
            log.State = LogState.Raft;
            return new Part { Log = log, Lx = dx * rx + dz * rz, Lz = dx * fx + dz * fz, Lyaw = ly };
        }).ToList();
        Lashings = lashings.Where(L => logs.Contains(L.A) && logs.Contains(L.B)).ToList();
        Length = logs.Max(l => l.Len);
        Width = Parts.Max(p => p.Lx + p.Log.R) - Parts.Min(p => p.Lx - p.Log.R);
    }

    /// <summary>Turn the raft's frame round (a raft is the same either way): point it downstream at the start.</summary>
    public void FlipFrame()
    {
        Psi += MathF.PI;
        foreach (var p in Parts) { p.Lx = -p.Lx; p.Lz = -p.Lz; }
    }

    public float Mass => Parts.Sum(p => p.Log.Mass) + 290;
    public float Inertia => Parts.Sum(p => p.Log.Mass * (p.Log.Len * p.Log.Len / 12 + p.Lx * p.Lx + p.Lz * p.Lz));
    public float Speed => MathF.Sqrt(VX * VX + VZ * VZ);
    public float Draft => 0.18f + 0.5f * MathF.Min(1, Rafts.Stats(Parts.Select(p => p.Log).ToList()).Load);

    public (float X, float Z) ToWorld(float lx, float lz)
    {
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi), rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);
        return (X + rx * lx + fx * lz, Z + rz * lx + fz * lz);
    }

    public (float Lx, float Lz) ToLocal(float x, float z)
    {
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi), rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);
        float dx = x - X, dz = z - Z;
        return (dx * rx + dz * rz, dx * fx + dz * fz);
    }

    /// <summary>A part's direction along its log, in raft-local (right, forward) components.</summary>
    private static (float R, float F) LocalAxis(Part p) => (-MathF.Sin(p.Lyaw), MathF.Cos(p.Lyaw));

    /// <summary>Push off the bottom toward a heading, where the pole reaches it.</summary>
    public void Pole(float towardYaw, IWaterEnv env)
    {
        if (_poleCooldown > 0) return;
        // The pole reaches the bottom in the shallows, or pushes off a rock or snag the raft is against.
        if (env.DepthAt(X, Z) > 2.4f && _contact <= 0) { Events.Add(RaftEvent.TooDeep); return; }
        // A steady shove over PoleTime, not a jolt. Aground or against a snag the pole has something solid to push on.
        float kick = Grounded || _contact > 0 ? 0.6f : 0.32f;
        _poleYaw = towardYaw; _poleLeft = PoleTime; _poleAccel = kick / PoleTime;
        _poleCooldown = 1.1f;
        Events.Add(RaftEvent.Pole);
    }

    public void Step(float dt, IWaterEnv env)
    {
        _poleCooldown = MathF.Max(0, _poleCooldown - dt);
        if (_poleLeft > 0)
        {
            float a = _poleAccel * MathF.Min(dt, _poleLeft);
            VX += MathF.Sin(_poleYaw) * a; VZ += MathF.Cos(_poleYaw) * a;
            _poleLeft -= dt;
        }
        Oar += Math.Clamp(OarInput * OarMaxAngle - Oar, -OarRate * dt, OarRate * dt);
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi), rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);
        float Fx = 0, Fz = 0, tau = 0, draft = Draft, m = Mass;
        bool was = Grounded, grounded = false;
        _dbgGround = 0; _dbgGx = _dbgGz = _dbgK = 0;
        foreach (var p in Parts)
        {
            float wy = Psi + p.Lyaw;
            float ax = MathF.Sin(wy), az = MathF.Cos(wy), pxw = MathF.Cos(wy), pzw = -MathF.Sin(wy);
            float L = p.Log.Len, r = p.Log.R;
            var (aR, aF) = LocalAxis(p);
            foreach (float k in new[] { -0.3f, 0.3f })
            {
                float lx = p.Lx + aR * k * L, lz = p.Lz + aF * k * L;
                float wx = X + rx * lx + fx * lz, wz = Z + rz * lx + fz * lz;
                float vpx = VX + YawRight * (lz * rx - lx * fx), vpz = VZ + YawRight * (lz * rz - lx * fz);
                var u = env.FlowAt(wx, wz);
                float relx = vpx - u.X, relz = vpz - u.Z;
                float ra = relx * ax + relz * az, rp = relx * pxw + relz * pzw;
                float area = L * r;
                // Along the logs: twice the browser's drag, so the river takes the raft up to its own pace in ~15 s, not 30.
                float dA = -(16 * area) * ra * MathF.Abs(ra) - 30 * area * ra;
                float dP = -(260 * area) * rp * MathF.Abs(rp) - 140 * area * rp;
                float fX = ax * dA + pxw * dP, fZ = az * dA + pzw * dP;
                Fx += fX; Fz += fZ;
                tau += Torque(lx, lz, fX, fZ, rx, rz, fx, fz);
                float depth = env.DepthAt(wx, wz);
                if (depth < draft)
                {
                    grounded = true;
                    float kk = MathF.Min(1, (draft - depth) / 0.3f);
                    // Scraping: softer than the browser's (0.5), or eight scraping points ate every pole push.
                    float frx = -vpx * m * 0.15f * kk, frz = -vpz * m * 0.15f * kk;
                    const float e = 0.8f;
                    float gx = env.DepthAt(wx + e, wz) - env.DepthAt(wx - e, wz), gz = env.DepthAt(wx, wz + e) - env.DepthAt(wx, wz - e);
                    float gl = MathF.Sqrt(gx * gx + gz * gz); if (gl < 1e-6f) gl = 1;
                    frx += gx / gl * m * 0.35f * kk; frz += gz / gl * m * 0.35f * kk; // the bank's slope eases it off
                    Fx += frx; Fz += frz;
                    tau += Torque(lx, lz, frx, frz, rx, rz, fx, fz) * 0.5f;
                    _dbgGround++; _dbgGx += gx / gl * kk; _dbgGz += gz / gl * kk; _dbgK += kk;
                }
            }
        }
        // The stern oar: a sweep pushing the stern across, plus a rudder once the raft outruns the water.
        float sternZ = -Length / 2 - 1.2f;
        var (sx, sz) = ToWorld(0, sternZ);
        var us = env.FlowAt(sx, sz);
        float tw = MathF.Max(0, (VX - us.X) * fx + (VZ - us.Z) * fz);
        float rudder = -OarRudder * tw * tw * MathF.Sin(Oar);
        float scull = -OarInput * OarScull;
        float side = rudder + scull; // + pushes the stern to the right
        Fx += rx * side; Fz += rz * side;
        tau += sternZ * side;         // the stern pushed right turns the bow left
        tau -= YawRight * Inertia * 0.25f;

        VX += Fx / m * dt; VZ += Fz / m * dt;
        YawRight += tau / Inertia * dt;
        X += VX * dt; Z += VZ * dt;
        Psi -= YawRight * dt;
        if (grounded && !was) Events.Add(RaftEvent.Ground);
        Grounded = grounded;
        _contact = MathF.Max(0, _contact - dt);
        Knocks(env);
        // Stuck = knocking against the same obstacle without getting anywhere: under 3 m in the last 10 s.
        // (Bouncing in a snag's pocket, poled out and pushed back, still counts.)
        bool wasPinned = Pinned;
        if (_contact > 0) _lastContactAge = 0; else _lastContactAge += dt;
        _sampleClock += dt;
        if (_sampleClock >= 1)
        {
            _sampleClock = 0;
            _trail.Enqueue((X, Z));
            if (_trail.Count > 10) _trail.Dequeue();
        }
        var (ox0, oz0) = _trail.Count > 0 ? _trail.Peek() : (X, Z);
        bool noProgress = _trail.Count >= 10 && MathF.Sqrt((X - ox0) * (X - ox0) + (Z - oz0) * (Z - oz0)) < 3;
        _stuckFor = noProgress && _lastContactAge < 2 ? _stuckFor + dt : 0;
        if (Pinned && !wasPinned) Events.Add(RaftEvent.Pinned);
    }

    /// <summary>
    /// Rocks and snags: the raft is pushed out of them (a snag is solid along its whole trunk), the push swings it round
    /// the contact, hard knocks strain the lashings. Calm, never cruel: a raft held against one slides slowly round it,
    /// and after 8 s it scrapes over and the river takes it on (that obstacle is ignored for a few seconds).
    /// </summary>
    private void Knocks(IWaterEnv env)
    {
        foreach (var key in _passing.Keys.ToList())
            if ((_passing[key] -= 1 / 60f) <= 0) _passing.Remove(key);
        float fx = MathF.Sin(Psi), fz = MathF.Cos(Psi), rx = -MathF.Cos(Psi), rz = MathF.Sin(Psi);
        foreach (var o in env.Obstacles)
        {
            if (_passing.ContainsKey(o.Index)) continue;
            foreach (var p in Parts.ToList()) // a knock can break a log free (Release edits Parts)
            {
                if (!Parts.Contains(p)) continue;
                var (aR, aF) = LocalAxis(p);
                foreach (float k in new[] { -0.45f, 0f, 0.45f })
                {
                    float lx = p.Lx + aR * k * p.Log.Len, lz = p.Lz + aF * k * p.Log.Len;
                    var (wx, wz) = ToWorld(lx, lz);
                    var (ox, oz) = o.Nearest(wx, wz);
                    float dx = wx - ox, dz = wz - oz, d = MathF.Sqrt(dx * dx + dz * dz), min = o.SolidR + p.Log.R;
                    if (d >= min || d < 1e-4f) continue;
                    float nx = dx / d, nz = dz / d;
                    X += nx * (min - d); Z += nz * (min - d);
                    float into = VX * nx + VZ * nz;
                    if (into < 0)
                    {
                        VX -= nx * into * 1.2f; VZ -= nz * into * 1.2f;
                        // The push acts at the contact, off the middle: it swings the raft round the obstacle.
                        float j = -into * 1.2f * Mass;
                        YawRight += Torque(lx, lz, nx * j, nz * j, rx, rz, fx, fz) / Inertia;
                        if (into < -0.35f) { Events.Add(RaftEvent.Bump); Strain(-into); }
                    }
                    _contact = 0.25f; _pinnedOn = o.Index;
                    if (Pinned)
                    {
                        // Slide along a snag's trunk toward its tip (and round it); round a rock the way the raft is offset.
                        var (tipX, tipZ) = o.TowardTip;
                        float tx = -nz, tz = nx;
                        float side = tipX * tx + tipZ * tz;
                        if (MathF.Abs(side) < 0.2f) side = (X - ox) * tx + (Z - oz) * tz;
                        side = MathF.Sign(side); if (side == 0) side = 1;
                        VX += tx * side * 0.6f / 60f; VZ += tz * side * 0.6f / 60f;
                    }
                }
            }
        }
        if (_stuckFor > 5 && _pinnedOn >= 0) { _passing[_pinnedOn] = 8; _stuckFor = 0; _trail.Clear(); Events.Add(RaftEvent.ScrapedFree); }
    }

    /// <summary>A knock at this speed (m/s) works the weakest lashing loose; neat, tight ones hold far better.</summary>
    public void Strain(float speed)
    {
        var live = Lashings.Where(L => L.Strength > 0).ToList();
        if (live.Count == 0) return;
        var weakest = live.MinBy(L => L.Strength)!;
        weakest.Strength -= 0.35f * speed / (0.4f + weakest.Quality);
        if (weakest.Strength <= 0) Release();
        else if (weakest.Strength < 0.4f) Events.Add(RaftEvent.Loosen);
    }

    /// <summary>Let go of any log no longer lashed to the main body.</summary>
    private void Release()
    {
        var logs = Parts.Select(p => p.Log).ToList();
        var main = Rafts.Groups(logs, Lashings).FirstOrDefault() ?? new List<LogBody> { logs[0] };
        foreach (var p in Parts.ToList())
        {
            if (main.Contains(p.Log)) continue;
            var (wx, wz) = ToWorld(p.Lx, p.Lz);
            p.Log.X = wx; p.Log.Z = wz; p.Log.Yaw = Psi + p.Lyaw;
            p.Log.VX = VX; p.Log.VZ = VZ; p.Log.State = LogState.Float;
            Parts.Remove(p);
            Lost.Add(p.Log);
            Events.Add(RaftEvent.Lost);
        }
    }

    public List<RaftEvent> DrainEvents() { var e = new List<RaftEvent>(Events); Events.Clear(); return e; }

    /// <summary>Torque of a force at a raft-local point (+ turns the bow right).</summary>
    private static float Torque(float lx, float lz, float fX, float fZ, float rx, float rz, float fx, float fz) =>
        lz * (fX * rx + fZ * rz) - lx * (fX * fx + fZ * fz);
}

/// <summary>What the village asked for and how a delivery measures up. No failing: a short delivery is still welcome.</summary>
public sealed record Commission(string From, string Title, string Text, int Beams, float BeamLength)
{
    public static readonly Commission MeetingHouse = new("Elder Nkasa of Bosambe", "Beams for the meeting house",
        "Kito, the meeting house needs new roof beams before the rains. Bring three logs of good hardwood, mahogany or iroko, each at least five strides long. The great trees grow at the old landing upriver, where the red cloth hangs.",
        3, 5);

    public sealed record Delivery(int Beams, int Value, int Logs, bool Complete, string Reply);

    public Delivery Judge(IReadOnlyList<LogBody> logs)
    {
        var st = Rafts.Stats(logs, BeamLength);
        bool complete = st.Beams >= Beams;
        int extra = st.Logs - Math.Min(st.Logs, st.Beams);
        string reply = complete
            ? $"\"{st.Beams} beams, straight and sound! Well done, Kito. The roof will stand for my grandchildren's grandchildren.\"{(extra > 0 ? " The rest of the timber goes to the canoe yard." : "")}"
            : st.Beams > 0
                ? $"\"{st.Beams} good beam{(st.Beams > 1 ? "s" : "")}: a fine start. We still need {Beams - st.Beams} more before the rains.\""
                : "\"Good timber for the canoe yard. But for the roof we still need hardwood beams, five strides long.\"";
        return new Delivery(st.Beams, st.Value, st.Logs, complete, reply);
    }
}
