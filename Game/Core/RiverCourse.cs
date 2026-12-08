using System;
using System.Collections.Generic;

namespace Riverborn.Core;

/// <summary>
/// The Kavela: a meandering centreline with a width profile, a cross-section depth model, a flow field and the ground
/// of the valley around it. Pure maths, shared by physics, terrain, water and the BadWORLD export.
/// Ported from the browser prototype (LastVein games/riverborn/src/river/course.ts), with two changes for the Godot
/// version: the water surface slopes gently downstream, and the water level (<see cref="Stage"/>) can rise and fall
/// over a fixed bed (PLAN.md idea 3).
///
/// Conventions (Godot: right-handed, +Y up, metres, north = -Z):
/// - <c>s</c> is the distance along the centreline, increasing DOWNSTREAM. Downstream runs south (+Z): paddling
///   upriver you face the mountains in the north.
/// - Heading θ: the downstream direction is (sin θ, cos θ) in XZ, so a node's rotation.y = θ points its +Z downstream.
/// - <c>n</c> is the signed lateral offset along L = (cos θ, −sin θ): + is the LEFT bank looking downstream.
/// - Curvature κ = dθ/ds; κ &gt; 0 turns toward +n (left), so the +n bank is the inner bank.
/// </summary>
/// <summary>A local change to the ground: given the height so far, return the new one. Must be thread-safe.</summary>
public interface IGroundEdit
{
    float Apply(float x, float z, float ground);
}

public sealed class RiverCourse
{
    public readonly record struct Sample(float S, float X, float Z, float Theta, float Kappa, float Width, float Speed);
    public readonly record struct RiverPoint(float S, float N, float Eta, Sample Sample);
    public enum ObstacleKind { Rock, Snag }
    /// <summary>
    /// A rock or snag: solid, with a slack eddy behind it. (DX, DZ) = downstream unit vector. A snag is a fallen tree:
    /// solid all along its trunk, from its tip (X, Z) to (TX, TZ) on its bank; a rock's trunk end is its centre.
    /// </summary>
    public readonly record struct Obstacle(int Index, ObstacleKind Kind, float X, float Z, float R, float DX, float DZ, float TX, float TZ)
    {
        /// <summary>Radius of the solid part along the trunk (a rock is a disc of radius R).</summary>
        public float SolidR => Kind == ObstacleKind.Snag ? MathF.Min(R, 0.6f) : R;

        /// <summary>The nearest solid point to (x, z): on the trunk segment for a snag, the centre for a rock.</summary>
        public (float X, float Z) Nearest(float x, float z)
        {
            float sx = TX - X, sz = TZ - Z, l2 = sx * sx + sz * sz;
            if (l2 < 1e-6f) return (X, Z);
            float t = Math.Clamp(((x - X) * sx + (z - Z) * sz) / l2, 0f, 1f);
            return (X + sx * t, Z + sz * t);
        }

        /// <summary>Unit vector along the trunk from the bank end toward the tip (zero for a rock).</summary>
        public (float X, float Z) TowardTip
        {
            get { float sx = X - TX, sz = Z - TZ, l = MathF.Sqrt(sx * sx + sz * sz); return l < 1e-4f ? (0, 0) : (sx / l, sz / l); }
        }

        /// <summary>The trunk for a snag lying from its tip toward its bank (the same line its model is drawn along).</summary>
        public static (float TX, float TZ) Trunk(float x, float z, float dirX, float dirZ) => (x + dirX * 9.5f, z + dirZ * 9.5f);
    }
    /// <summary>Side: +1 left bank, −1 right bank (looking downstream).</summary>
    public readonly record struct Landmark(string Id, float S, int Side);

    public const float SampleStep = 2f;
    /// <summary>River distance (m) from the village up to the forest landing.</summary>
    public const float Journey = 600f;
    /// <summary>Water surface drop per metre downstream (about 1.2 m over the course).</summary>
    public const float SurfaceSlope = 0.0008f;
    private const float FullBendRadius = 110f;
    private const float Cell = 24f;

    public readonly ulong Seed;
    public readonly float Length;
    public readonly Sample[] Samples;
    public readonly List<Obstacle> Obstacles = new();
    public readonly Landmark Forest, Village;

    /// <summary>
    /// Water level above normal (m). Positive after rain upstream: deeper, faster, banks awash; negative in the dry
    /// season: sandbars everywhere. The bed and banks don't move.
    /// </summary>
    public float Stage { get; set; }

    private readonly Dictionary<(int, int), List<int>> _grid = new();

    public RiverCourse(ulong seed = 1900, float length = 1500f)
    {
        Seed = seed;
        Length = length;
        int count = (int)MathF.Round(length / SampleStep) + 1;
        Samples = new Sample[count];

        // Kinoshita meanders: θ = θ0 sin φ + θ0³ (Js cos 3φ − Jf sin 3φ), φ advancing 2π per wavelength
        // (~14 channel widths). Amplitude, wavelength and skew drift along the river so no two bends are alike.
        ulong ns = seed ^ 0x51ed;
        float phase = MathF.Tau * Noise.Hash01(seed, 1);
        var theta = new float[count];
        var width = new float[count];
        for (int i = 0; i < count; i++)
        {
            float s = i * SampleStep;
            width[i] = 38f + 7f * (Noise.Fbm(ns, s * 0.004f, 0.5f, 2) - 0.5f) * 2f;
            float wavelength = 14f * width[i] * (1f + 0.3f * (Noise.Fbm(ns, s / 450f, 3.7f, 2) - 0.5f) * 2f);
            float amp = 1.0f + 0.2f * (Noise.Fbm(ns, s / 600f, 7.1f, 2) - 0.5f) * 2f;
            float skew = 0.06f * (Noise.Fbm(ns, s / 800f, 9.3f, 2) - 0.5f) * 2f;
            theta[i] = amp * MathF.Sin(phase) + amp * amp * amp * (0.02f * MathF.Cos(3 * phase) - skew * MathF.Sin(3 * phase));
            phase += MathF.Tau * SampleStep / wavelength;
        }
        float x = 0, z = 0;
        for (int i = 0; i < count; i++)
        {
            int i0 = Math.Max(0, i - 1), i1 = Math.Min(count - 1, i + 1);
            float kappa = (theta[i1] - theta[i0]) / ((i1 - i0) * SampleStep);
            // Narrower stretches run a little faster: the same discharge through a smaller section.
            float speed = 1.15f * MathF.Sqrt(38f / width[i]);
            Samples[i] = new Sample(i * SampleStep, x, z, theta[i], kappa, width[i], speed);
            x += MathF.Sin(theta[i]) * SampleStep;
            z += MathF.Cos(theta[i]) * SampleStep;
        }
        for (int i = 0; i < count; i++)
        {
            var key = Key(Samples[i].X, Samples[i].Z);
            if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>();
            list.Add(i);
        }

        // The forest landing upstream, the village near the downstream end, with river beyond each for the view.
        Forest = new Landmark("forest", length - 80f - Journey, Noise.Hash01(seed, 2) < 0.5f ? 1 : -1);
        Village = new Landmark("village", length - 80f, Noise.Hash01(seed, 3) < 0.5f ? 1 : -1);
        PlaceObstacles();
    }

    private static (int, int) Key(float x, float z) => ((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell));

    /// <summary>Interpolated centreline sample at distance s (clamped to the course).</summary>
    public Sample At(float s)
    {
        float t = Math.Clamp(s, 0, Length) / SampleStep;
        int i = Math.Min(Samples.Length - 2, (int)MathF.Floor(t));
        float f = t - i;
        var a = Samples[i]; var b = Samples[i + 1];
        float L(float p, float q) => p + (q - p) * f;
        return new Sample(L(a.S, b.S), L(a.X, b.X), L(a.Z, b.Z), L(a.Theta, b.Theta), L(a.Kappa, b.Kappa), L(a.Width, b.Width), L(a.Speed, b.Speed));
    }

    /// <summary>World XZ of (s, n).</summary>
    public (float X, float Z) PointAt(float s, float n)
    {
        var c = At(s);
        return (c.X + MathF.Cos(c.Theta) * n, c.Z - MathF.Sin(c.Theta) * n);
    }

    /// <summary>Project a world point onto the river: nearest centreline position and lateral offset. Thread-safe.</summary>
    public RiverPoint Project(float x, float z)
    {
        var (cx, cz) = Key(x, z);
        int best = -1; float bestD = float.MaxValue;
        // Grow square rings of cells until something is found, then search one ring further: the true nearest
        // sample can lie just across a cell edge.
        int stopAt = 12;
        for (int ring = 0; ring <= stopAt; ring++)
        {
            for (int i = -ring; i <= ring; i++)
            for (int j = -ring; j <= ring; j++)
            {
                if (Math.Max(Math.Abs(i), Math.Abs(j)) != ring) continue;
                if (!_grid.TryGetValue((cx + i, cz + j), out var list)) continue;
                foreach (int k in list)
                {
                    var c = Samples[k];
                    float d = (c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z);
                    if (d < bestD) { bestD = d; best = k; }
                }
            }
            if (best >= 0 && stopAt == 12) stopAt = Math.Min(12, ring + 1);
        }
        if (best < 0)
            for (int k = 0; k < Samples.Length; k += 10)
            {
                var c = Samples[k];
                float d = (c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z);
                if (d < bestD) { bestD = d; best = k; }
            }
        float s = Samples[best].S;
        for (int k = best - 1; k <= best; k++)
        {
            if (k < 0 || k + 1 >= Samples.Length) continue;
            var a = Samples[k]; var b = Samples[k + 1];
            float ex = b.X - a.X, ez = b.Z - a.Z;
            float t = Math.Clamp(((x - a.X) * ex + (z - a.Z) * ez) / (ex * ex + ez * ez), 0f, 1f);
            float px = a.X + ex * t, pz = a.Z + ez * t;
            float d = (px - x) * (px - x) + (pz - z) * (pz - z);
            if (d <= bestD + 1e-6f) { bestD = d; s = a.S + (b.S - a.S) * t; }
        }
        var cs = At(s);
        float n = (x - cs.X) * MathF.Cos(cs.Theta) - (z - cs.Z) * MathF.Sin(cs.Theta);
        return new RiverPoint(s, n, n / (cs.Width / 2), cs);
    }

    /// <summary>Bend strength in [−1, 1]: + turns toward the +n (left) bank, which is then the inner bank.</summary>
    public static float BendAt(Sample c) => Math.Clamp(c.Kappa * FullBendRadius, -1f, 1f);

    /// <summary>Water surface height at normal stage (the surface slopes gently downstream).</summary>
    public float NormalSurfaceAt(float s) => SurfaceSlope * (Length - Math.Clamp(s, 0, Length));

    /// <summary>Water surface height now.</summary>
    public float SurfaceAt(float s) => NormalSurfaceAt(s) + Stage;

    /// <summary>
    /// Depth at normal stage across the channel (m; negative = dry): a thalweg pushed to the outer bank, a steep cut
    /// bank outside, a gently sloping point bar inside that breaks the surface as a sandbar in tight bends.
    /// </summary>
    public static float NormalDepthAtEta(Sample c, float eta)
    {
        float b = BendAt(c);
        float thal = -0.55f * b;
        float dmax = 3.0f + 1.8f * MathF.Abs(b);
        bool toLeft = eta >= thal;
        float t = toLeft ? (eta - thal) / (1 - thal) : (thal - eta) / (1 + thal);
        // How much this side is the inner bank (1) or the outer bank (0): blended, so the bed and banks don't jump
        // where one bend gives way to the next (it made a 2.4 m step through the forest landing).
        float innerK = Noise.SmoothStep(-0.25f, 0.25f, toLeft ? b : -b);
        float p = 3.5f + (1.25f - 3.5f) * innerK;
        float d = dmax * (1 - MathF.Pow(Math.Clamp(t, 0f, 1.6f), p));
        d -= innerK * 1.6f * MathF.Abs(b) * Noise.SmoothStep(0.45f, 1.0f, t);
        if (t > 1) d -= (t - 1) * 8;
        return d;
    }

    /// <summary>Ground height (river bed, banks, valley floor and hills). Fixed: it doesn't change with the stage.</summary>
    public float GroundAt(float x, float z) => GroundAt(x, z, Project(x, z));

    public float GroundAt(float x, float z, RiverPoint p)
    {
        float g = NaturalGroundAt(x, z, p);
        foreach (var e in GroundEdits) g = e.Apply(x, z, g);
        return g;
    }

    /// <summary>
    /// Shapes cut into the natural ground (the landing's mud chute; later BadWORLD sculpting). Applied wherever the
    /// ground is read: terrain, the baked field (so the water sees them), vegetation, logs, Kito's feet.
    /// Add them before the field is baked.
    /// </summary>
    public readonly List<IGroundEdit> GroundEdits = new();

    /// <summary>The valley as the river made it, before any <see cref="GroundEdits"/>.</summary>
    public float NaturalGroundAt(float x, float z) => NaturalGroundAt(x, z, Project(x, z));

    public float NaturalGroundAt(float x, float z, RiverPoint p)
    {
        float eta0 = NormalSurfaceAt(p.S);
        float half = p.Sample.Width / 2;
        float off = MathF.Abs(p.N) - half; // metres beyond the waterline (negative in the channel)
        float bed = 0.35f * (Noise.Fbm(Seed ^ 0xbed, x * 0.03f, z * 0.03f, 2) - 0.5f);
        float ground;
        if (off < 0)
            ground = eta0 - NormalDepthAtEta(p.Sample, p.Eta) - bed;
        else
        {
            // The bank: from the channel's edge (a sandbar, or just under the water) up to the forest floor;
            // steeper on the outside of bends (cut bank), lower and sandy on the inside.
            float b = BendAt(p.Sample);
            float innerK = Noise.SmoothStep(-0.25f, 0.25f, p.N >= 0 ? b : -b); // 1 inner bank, 0 outer (blended)
            float rise = 2.8f + (1.4f - 2.8f) * innerK, reach = 4f + (9f - 4f) * innerK;
            float edge = eta0 - NormalDepthAtEta(p.Sample, MathF.Sign(p.N == 0 ? 1 : p.N)) - bed;
            ground = edge + (eta0 + rise - edge) * Noise.SmoothStep(0, reach, off);
            ground += Noise.SmoothStep(reach, reach + 60, off) * Hills(x, z);
        }
        // Rocks and snags aren't part of the ground: they are models of their own (and solid for the canoe).
        return ground;
    }

    /// <summary>Rolling forest hills, rising to the mountains in the north (upstream of the course's start).</summary>
    public float Hills(float x, float z)
    {
        float h = 3f + 16f * Noise.Fbm(Seed ^ 0x4111, x / 170f, z / 170f, 4);
        float north = Samples[0].Z - z; // metres north of the upstream end
        h += 160f * Noise.SmoothStep(200f, 1400f, north) * (0.6f + 0.8f * Noise.Fbm(Seed ^ 0x3a1, x / 400f, z / 400f, 3));
        return h;
    }

    /// <summary>Water depth now (m; negative on dry land).</summary>
    public float DepthAt(float x, float z) => DepthAt(x, z, Project(x, z));
    public float DepthAt(float x, float z, RiverPoint p) => SurfaceAt(p.S) - GroundAt(x, z, p);

    /// <summary>How much faster the river runs than at normal stage.</summary>
    public float StageSpeedFactor => Math.Clamp(1f + 0.3f * Stage, 0.6f, 1.8f);

    /// <summary>
    /// Surface current (m/s, world XZ): along the channel, scaled by √(relative depth) so it's fast over the deep outer
    /// channel and slack over the point bar and near the banks; eddies behind obstacles run gently backwards.
    /// </summary>
    public (float X, float Z) FlowAt(float x, float z) => FlowAt(x, z, Project(x, z));

    public (float X, float Z) FlowAt(float x, float z, RiverPoint p)
    {
        var c = p.Sample;
        float d = DepthAt(x, z, p);
        if (d <= 0) return (0, 0);
        float b = BendAt(c);
        float dmax = 3.0f + 1.8f * MathF.Abs(b) + Stage;
        // 1.0 (browser 1.2): mid-channel ~1.15 m/s. With the stronger stroke (CanoeSim) a steady paddler gains ~2 m/s
        // up the middle; the inside of bends is still faster. Drifting leaves and foam show where it runs fast.
        float u = c.Speed * StageSpeedFactor * 1.0f * MathF.Sqrt(MathF.Min(1, d / MathF.Max(dmax, 0.5f)));
        u *= Noise.SmoothStep(1.0f, 0.82f, MathF.Abs(p.Eta)); // bank friction
        float fx = MathF.Sin(c.Theta) * u, fz = MathF.Cos(c.Theta) * u;
        // Secondary flow toward the outer bank in bends (the current "carries" you outward): outward is −sign(b)·L.
        float outward = -MathF.Sign(b) * 0.12f * MathF.Abs(b) * u;
        fx += MathF.Cos(c.Theta) * outward;
        fz += -MathF.Sin(c.Theta) * outward;
        foreach (var o in Obstacles)
        {
            float rx = x - o.X, rz = z - o.Z;
            float along = rx * o.DX + rz * o.DZ, across = -rx * o.DZ + rz * o.DX;
            float len = o.R * 6, half = o.R * 1.6f;
            if (along > 0 && along < len && MathF.Abs(across) < half)
            {
                float k = (1 - along / len) * (1 - (across / half) * (across / half));
                float back = MathF.Sqrt(fx * fx + fz * fz) * 0.45f;
                fx = fx * (1 - k) - o.DX * back * k;
                fz = fz * (1 - k) - o.DZ * back * k;
            }
        }
        return (fx, fz);
    }

    /// <summary>One obstacle per 80 m slot along the river, each from its own seed (BadWORLD rule: no shared sequence).</summary>
    private void PlaceObstacles()
    {
        int index = 0;
        for (float slot = 60; slot < Length - 40; slot += 80, index++)
        {
            float h(int ch) => Noise.Hash01(Seed ^ 0x0b57, index, ch);
            if (h(0) < 0.15f) continue; // some slots stay clear
            float s = slot + 60 * h(1);
            var c = At(s);
            int side = h(2) < 0.5f ? 1 : -1;
            float eta = side * (0.62f + 0.2f * h(3));
            var (px, pz) = PointAt(s, eta * c.Width / 2);
            var kind = h(4) < 0.55f ? ObstacleKind.Snag : ObstacleKind.Rock;
            float r = kind == ObstacleKind.Rock ? 1.2f + h(5) : 1.0f + 0.6f * h(5);
            var (tx, tz) = (px, pz);
            if (kind == ObstacleKind.Snag)
            {
                // From the tip toward its bank and a little downstream (RiverProps draws the trunk along this line).
                float toBank = side;
                float ax = MathF.Cos(c.Theta) * toBank * 0.8f + MathF.Sin(c.Theta) * 0.6f, az = -MathF.Sin(c.Theta) * toBank * 0.8f + MathF.Cos(c.Theta) * 0.6f;
                float al = MathF.Sqrt(ax * ax + az * az);
                (tx, tz) = Obstacle.Trunk(px, pz, ax / al, az / al);
            }
            Obstacles.Add(new Obstacle(index, kind, px, pz, r, MathF.Sin(c.Theta), MathF.Cos(c.Theta), tx, tz));
        }
    }
}
