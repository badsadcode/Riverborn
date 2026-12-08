using System;
using System.Threading.Tasks;

namespace Riverborn.Core;

/// <summary>
/// The river baked onto a regular grid for the GPU (water shader) and for fast lookups: current, depth, foam, water
/// surface, signed shore distance, ground height and eddies. Covers the river's bounding box plus a margin.
/// Node (i, j) sits at world (OX + i·Cell, OZ + j·Cell). Rebake after the water level (<see cref="RiverCourse.Stage"/>) changes.
/// </summary>
public sealed class RiverField
{
    public readonly float OX, OZ, Cell;
    public readonly int Nx, Nz;
    public readonly float[] VelX, VelZ, Depth, Foam, Eta, ShoreDist, Height, Eddy;

    public RiverField(RiverCourse r, float cell = 1f, float margin = 40f)
    {
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var s in r.Samples)
        {
            float w = s.Width / 2 + margin;
            minX = MathF.Min(minX, s.X - w); maxX = MathF.Max(maxX, s.X + w);
            minZ = MathF.Min(minZ, s.Z - w); maxZ = MathF.Max(maxZ, s.Z + w);
        }
        Cell = cell;
        OX = MathF.Floor(minX); OZ = MathF.Floor(minZ);
        Nx = (int)MathF.Ceiling((maxX - OX) / cell) + 1;
        Nz = (int)MathF.Ceiling((maxZ - OZ) / cell) + 1;
        int n = Nx * Nz;
        VelX = new float[n]; VelZ = new float[n]; Depth = new float[n]; Foam = new float[n];
        Eta = new float[n]; ShoreDist = new float[n]; Height = new float[n]; Eddy = new float[n];

        Parallel.For(0, Nz, j =>
        {
            for (int i = 0; i < Nx; i++)
            {
                int k = j * Nx + i;
                float x = OX + i * cell, z = OZ + j * cell;
                var p = r.Project(x, z);
                Height[k] = r.GroundAt(x, z, p);
                Eta[k] = r.SurfaceAt(p.S);
                Depth[k] = Eta[k] - Height[k];
                var (fx, fz) = Depth[k] > 0 ? r.FlowAt(x, z, p) : (0f, 0f);
                VelX[k] = fx; VelZ[k] = fz;
                float foam = 0, eddy = 0;
                foreach (var o in r.Obstacles)
                {
                    float rx = x - o.X, rz = z - o.Z;
                    float dist = MathF.Sqrt(rx * rx + rz * rz);
                    if (dist > o.R * 7) continue;
                    float along = rx * o.DX + rz * o.DZ, across = -rx * o.DZ + rz * o.DX;
                    // Lee zone (the eddy) trailing downstream.
                    float len = o.R * 6, half = o.R * 1.6f;
                    if (along > 0 && along < len && MathF.Abs(across) < half)
                        eddy = MathF.Max(eddy, (1 - along / len) * (1 - (across / half) * (across / half)));
                    // Foam: a collar where the current piles against the obstacle, streaks along the eddy lines.
                    float collar = 1 - Noise.SmoothStep(o.R, o.R * 1.8f, dist);
                    float line = along > 0 ? (1 - Noise.SmoothStep(0, 0.6f, MathF.Abs(MathF.Abs(across) - half))) * (1 - along / (o.R * 7)) : 0;
                    foam = MathF.Max(foam, MathF.Max(collar, 0.6f * line));
                }
                float speed = MathF.Sqrt(fx * fx + fz * fz);
                // Tom: the river itself should foam where the current is strong, so the fast line can be read from afar:
                // streaks of foam along the main current, besides the collars and eddy lines at rocks and snags.
                float current = 0.45f * Noise.SmoothStep(0.8f, 1.25f, speed);
                Foam[k] = Depth[k] > 0 ? Math.Clamp(MathF.Max(foam * Noise.SmoothStep(0.2f, 1.0f, speed), current), 0, 1) : 0;
                Eddy[k] = eddy;
            }
        });
        BakeShoreDistance();
    }

    /// <summary>Signed distance to the waterline (m): negative in the water. Two-pass chamfer (3-4) transform.</summary>
    private void BakeShoreDistance()
    {
        var toDry = Chamfer(k => Depth[k] <= 0);
        var toWet = Chamfer(k => Depth[k] > 0);
        for (int k = 0; k < ShoreDist.Length; k++)
            ShoreDist[k] = Depth[k] > 0 ? -toDry[k] : toWet[k];
    }

    private float[] Chamfer(Func<int, bool> isTarget)
    {
        const float A = 1f, D = 1.4142f, Far = 1e6f;
        var d = new float[Nx * Nz];
        for (int k = 0; k < d.Length; k++) d[k] = isTarget(k) ? 0 : Far;
        for (int j = 0; j < Nz; j++)
        for (int i = 0; i < Nx; i++)
        {
            int k = j * Nx + i; float v = d[k];
            if (i > 0) v = MathF.Min(v, d[k - 1] + A);
            if (j > 0)
            {
                v = MathF.Min(v, d[k - Nx] + A);
                if (i > 0) v = MathF.Min(v, d[k - Nx - 1] + D);
                if (i < Nx - 1) v = MathF.Min(v, d[k - Nx + 1] + D);
            }
            d[k] = v;
        }
        for (int j = Nz - 1; j >= 0; j--)
        for (int i = Nx - 1; i >= 0; i--)
        {
            int k = j * Nx + i; float v = d[k];
            if (i < Nx - 1) v = MathF.Min(v, d[k + 1] + A);
            if (j < Nz - 1)
            {
                v = MathF.Min(v, d[k + Nx] + A);
                if (i < Nx - 1) v = MathF.Min(v, d[k + Nx + 1] + D);
                if (i > 0) v = MathF.Min(v, d[k + Nx - 1] + D);
            }
            d[k] = v;
        }
        for (int k = 0; k < d.Length; k++) d[k] *= Cell;
        return d;
    }

    /// <summary>Is world (x, z) inside the field?</summary>
    public bool Contains(float x, float z) => x >= OX && z >= OZ && x <= OX + (Nx - 1) * Cell && z <= OZ + (Nz - 1) * Cell;

    /// <summary>Bilinear sample of one of the arrays at world (x, z), clamped to the edges.</summary>
    public float Sample(float[] a, float x, float z)
    {
        float fx = Math.Clamp((x - OX) / Cell, 0, Nx - 1.001f), fz = Math.Clamp((z - OZ) / Cell, 0, Nz - 1.001f);
        int i = (int)fx, j = (int)fz; float u = fx - i, v = fz - j;
        int k = j * Nx + i;
        float a0 = a[k] + (a[k + 1] - a[k]) * u, a1 = a[k + Nx] + (a[k + Nx + 1] - a[k + Nx]) * u;
        return a0 + (a1 - a0) * v;
    }
}

/// <summary>The baked field as an <see cref="IWaterEnv"/>: fast bilinear lookups (the canoe asks ~10 times a step).</summary>
public sealed class FieldEnv : IWaterEnv
{
    private readonly RiverField _f;
    private readonly RiverCourse _r;
    public FieldEnv(RiverCourse r, RiverField f) { _r = r; _f = f; }
    public (float X, float Z) FlowAt(float x, float z) =>
        _f.Contains(x, z) ? (_f.Sample(_f.VelX, x, z), _f.Sample(_f.VelZ, x, z)) : (0, 0);
    public float DepthAt(float x, float z) => _f.Contains(x, z) ? _f.Sample(_f.Depth, x, z) : -10f;
    public System.Collections.Generic.IReadOnlyList<RiverCourse.Obstacle> Obstacles => _r.Obstacles;
}
