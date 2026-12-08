using Riverborn.Core;

/// <summary>River and canoe tests, ported from the browser prototype (tests/riverborn.test.ts), plus the water level.</summary>
static class RiverTests
{
    static readonly ulong[] Seeds = { 1, 7, 42, 1900, 31337 };

    sealed class Still : IWaterEnv
    {
        public (float X, float Z) FlowAt(float x, float z) => (0, 0);
        public float DepthAt(float x, float z) => 3;
        public IReadOnlyList<RiverCourse.Obstacle> Obstacles { get; } = new List<RiverCourse.Obstacle>();
    }

    sealed class NoObstacles : IWaterEnv
    {
        readonly RiverCourse _r;
        public NoObstacles(RiverCourse r) => _r = r;
        public (float X, float Z) FlowAt(float x, float z) => _r.FlowAt(x, z);
        public float DepthAt(float x, float z) => _r.DepthAt(x, z);
        public IReadOnlyList<RiverCourse.Obstacle> Obstacles { get; } = new List<RiverCourse.Obstacle>();
    }

    static void Run(CanoeSim c, IWaterEnv env, float secs, Action<float, CanoeSim>? input = null)
    {
        const float dt = 1 / 60f;
        for (float t = 0; t < secs; t += dt) { input?.Invoke(t, c); c.Step(dt, env); }
    }

    static Action<float, CanoeSim> Rhythm(float period)
    {
        float next = 0; bool left = true;
        return (t, c) =>
        {
            if (t < next) return;
            var s = left ? PaddleSide.Left : PaddleSide.Right;
            c.Paddle(s); c.Release(s);
            left = !left; next += period;
        };
    }

    static float Wrap(float a) { while (a > MathF.PI) a -= MathF.Tau; while (a < -MathF.PI) a += MathF.Tau; return a; }

    /// <summary>Paddle toward a heading: in Godot a positive error (turn left) needs a stroke on the RIGHT.</summary>
    static void SteerStroke(CanoeSim k, float err, float dead)
    {
        var side = err > dead ? PaddleSide.Right : err < -dead ? PaddleSide.Left : k.LastSide == PaddleSide.Left ? PaddleSide.Right : PaddleSide.Left;
        k.Paddle(side); k.Release(side);
    }

    static float Hyp(float x, float z) => MathF.Sqrt(x * x + z * z);

    public static void All(Action<string, bool> check)
    {
        // ---------------------------------------------------------------- the course
        check("Course: evenly sampled, connected centreline", Seeds.All(seed =>
        {
            var r = new RiverCourse(seed);
            for (int i = 1; i < r.Samples.Length; i++)
                if (MathF.Abs(Hyp(r.Samples[i].X - r.Samples[i - 1].X, r.Samples[i].Z - r.Samples[i - 1].Z) - RiverCourse.SampleStep) > 1e-3f) return false;
            return true;
        }));

        check("Course: never folds back onto itself", Seeds.All(seed =>
        {
            var r = new RiverCourse(seed); var S = r.Samples;
            for (int i = 0; i < S.Length; i += 5)
            for (int j = i + 100; j < S.Length; j += 5)
                if (Hyp(S[i].X - S[j].X, S[i].Z - S[j].Z) <= (S[i].Width + S[j].Width) * 0.75f) return false;
            return true;
        }));

        check("Course: projects points back to where they came from", Seeds.All(seed =>
        {
            var r = new RiverCourse(seed);
            for (float s = 20; s < r.Length - 20; s += 37)
            {
                float w = r.At(s).Width;
                foreach (float f in new[] { -0.45f, 0f, 0.3f })
                {
                    var (px, pz) = r.PointAt(s, f * w);
                    var q = r.Project(px, pz);
                    if (MathF.Abs(q.S - s) >= 2.5f || MathF.Abs(q.N - f * w) >= 0.6f) return false;
                }
            }
            return true;
        }));

        check("Course: +n is the left bank looking downstream", Seeds.All(seed =>
        {
            var r = new RiverCourse(seed);
            var c = r.At(500);
            var (lx, lz) = r.PointAt(500, 5);
            // left of a direction d in Godot (Y up, right-handed) is up × d = (d.z, −d.x)
            float ex = MathF.Cos(c.Theta), ez = -MathF.Sin(c.Theta);
            return MathF.Abs((lx - c.X) / 5 - ex) < 1e-3f && MathF.Abs((lz - c.Z) / 5 - ez) < 1e-3f;
        }));

        check("Course: deep and fast outside bends, shallow and slow inside, dry beyond the banks", Seeds.All(seed =>
        {
            var r = new RiverCourse(seed);
            bool Clear(RiverCourse.Sample x) => new[] { -0.3f, 0.3f }.All(f =>
            {
                var (px, pz) = r.PointAt(x.S, f * x.Width);
                return r.Obstacles.All(o => Hyp(o.X - px, o.Z - pz) > 12);
            });
            var c = r.Samples.Where(Clear).MaxBy(x => MathF.Abs(x.Kappa));
            float inner = MathF.Sign(c.Kappa);
            var pIn = r.PointAt(c.S, inner * c.Width * 0.3f); var pOut = r.PointAt(c.S, -inner * c.Width * 0.3f);
            var fIn = r.FlowAt(pIn.X, pIn.Z); var fOut = r.FlowAt(pOut.X, pOut.Z);
            var land = r.PointAt(c.S, c.Width * 0.5f + 8);
            return r.DepthAt(pOut.X, pOut.Z) > r.DepthAt(pIn.X, pIn.Z) + 1
                && Hyp(fOut.X, fOut.Z) > Hyp(fIn.X, fIn.Z) * 1.4f
                && r.DepthAt(land.X, land.Z) < 0;
        }));

        {
            var r = new RiverCourse(7);
            bool ok = true;
            for (float s = 30; s < r.Length - 30; s += 50)
            {
                var c = r.At(s); var (px, pz) = r.PointAt(s, 0); var f = r.FlowAt(px, pz);
                ok &= f.X * MathF.Sin(c.Theta) + f.Z * MathF.Cos(c.Theta) > 0.5f;
            }
            check("Course: flows downstream in the open channel", ok);
        }

        {
            var r = new RiverCourse(42);
            bool ok = r.Obstacles.Count > 5;
            foreach (var o in r.Obstacles)
            {
                var f = r.FlowAt(o.X + o.DX * o.R * 2.2f, o.Z + o.DZ * o.R * 2.2f);
                ok &= f.X * o.DX + f.Z * o.DZ < r.At(r.Project(o.X, o.Z).S).Speed * 0.45f;
            }
            check("Course: slack or back-flowing eddies behind rocks and snags", ok);
        }

        {
            var r = new RiverCourse(3);
            check("Course: village downstream, forest landing a journey upstream", r.Village.S - r.Forest.S == RiverCourse.Journey);
        }

        check("Course: the ground is continuous across the banks (no cliffs at the waterline)", Seeds.All(seed =>
        {
            var r = new RiverCourse(seed);
            for (float s = 40; s < r.Length - 40; s += 23)
            {
                float half = r.At(s).Width / 2;
                foreach (int side in new[] { -1, 1 })
                for (float n = half - 3; n < half + 3; n += 0.25f)
                {
                    var a = r.PointAt(s, side * n); var b = r.PointAt(s, side * (n + 0.25f));
                    if (MathF.Abs(r.GroundAt(a.X, a.Z) - r.GroundAt(b.X, b.Z)) > 0.9f) return false; // cut banks are steep, not cliffs
                }
            }
            return true;
        }));

        {
            var r = new RiverCourse(7);
            var (px, pz) = r.PointAt(700, 0);
            float d0 = r.DepthAt(px, pz), g0 = r.GroundAt(px, pz); var f0 = r.FlowAt(px, pz);
            r.Stage = 1.0f;
            float d1 = r.DepthAt(px, pz), g1 = r.GroundAt(px, pz); var f1 = r.FlowAt(px, pz);
            check("Water level: a rise deepens and quickens the river over the same bed",
                MathF.Abs(d1 - d0 - 1) < 1e-3f && g0 == g1 && Hyp(f1.X, f1.Z) > Hyp(f0.X, f0.Z) * 1.15f);
            int Dry(float stage)
            {
                r.Stage = stage; int n = 0;
                for (float s = 20; s < r.Length - 20; s += 4)
                for (float e = -0.95f; e <= 0.95f; e += 0.1f)
                {
                    var p = r.PointAt(s, e * r.At(s).Width / 2);
                    if (r.DepthAt(p.X, p.Z) < 0) n++;
                }
                return n;
            }
            int normal = Dry(0), low = Dry(-0.6f);
            r.Stage = 0;
            check($"Water level: the dry season bares more sandbars ({normal} → {low} dry points)", low > normal * 1.3f + 5);
        }

        // ---------------------------------------------------------------- the canoe
        {
            var c = new CanoeSim();
            Run(c, new Still(), 30, Rhythm(0.75f));
            check($"Canoe: brisk cruising speed with a steady rhythm ({c.ForwardSpeed:0.00} m/s), stays on course",
                c.ForwardSpeed is > 2.8f and < 4.0f && MathF.Abs(c.Psi) < 0.35f);
        }
        {
            // Tom: mid-river must be hard but workable. A steady rhythm holds its stamina; mashing does not.
            var steady = new CanoeSim();
            Run(steady, new Still(), 120, Rhythm(0.75f));
            check($"Canoe: a steady rhythm is sustainable (stamina {steady.Stamina:0.00} after 2 min)", steady.Stamina > 0.7f);
        }
        {
            var r = new RiverCourse(7); var env = new RiverEnv(r);
            float worst = float.MaxValue;
            for (float s0 = 300; s0 <= 1200; s0 += 150)
            {
                var (px, pz) = r.PointAt(s0, 0);
                var c = new CanoeSim(px, pz, r.At(s0).Theta + MathF.PI);
                float tt = 0;
                Run(c, env, 60, (t, k) =>
                {
                    tt = t;
                    if (k.Stroke != null && k.Stroke.T < k.Stroke.Dur * 0.94f) return;
                    var here = r.Project(k.X, k.Z);
                    var (tx, tz) = r.PointAt(here.S - 12, 0); // straight up the middle
                    SteerStroke(k, Wrap(MathF.Atan2(tx - k.X, tz - k.Z) - k.Psi), 0.08f);
                });
                worst = MathF.Min(worst, s0 - r.Project(c.X, c.Z).S);
            }
            check($"Canoe: straight up the middle makes real headway everywhere (worst {worst:0} m in 60 s)", worst > 100);
        }
        {
            // Steady paddling (hold W): sustainable, a little slower than strokes timed by hand.
            var steady = new CanoeSim(); var hand = new CanoeSim();
            Run(steady, new Still(), 60, (t, k) => k.SteadyStroke(0));
            Run(hand, new Still(), 60, Rhythm(0.75f));
            check($"Canoe: steady paddling (W) keeps going ({steady.ForwardSpeed:0.00} m/s, stamina {steady.Stamina:0.00}), hand timing is a little faster ({hand.ForwardSpeed:0.00})",
                steady.Stamina > 0.8f && steady.ForwardSpeed > 2.4f && hand.ForwardSpeed > steady.ForwardSpeed && MathF.Abs(steady.Psi) < 0.35f);
        }
        {
            var good = new CanoeSim(); var mash = new CanoeSim();
            Run(good, new Still(), 20, Rhythm(0.75f));
            Run(mash, new Still(), 20, Rhythm(0.22f));
            check("Canoe: mashing is no faster and much more tiring", mash.Z < good.Z * 1.05f && mash.Stamina < good.Stamina - 0.2f);
        }
        {
            var c = new CanoeSim();
            Run(c, new Still(), 6, (t, k) => { if (k.Stroke == null) { k.Paddle(PaddleSide.Left); k.Release(PaddleSide.Left); } });
            var sweep = new CanoeSim();
            Run(sweep, new Still(), 6, (t, k) => { if (k.Stroke == null) k.Paddle(PaddleSide.Left); });
            // turning right decreases ψ in Godot
            check($"Canoe: paddling only on the left turns right (ψ {c.Psi:0.00}); sweeps turn harder ({sweep.Psi:0.00})", c.Psi < -0.3f && sweep.Psi < c.Psi);
            float rx = -MathF.Cos(0), rz = MathF.Sin(0); // the paddler's right at the start
            check("Canoe: ...and 'right' really is the paddler's right", c.X * rx + c.Z * rz > 0);
        }
        {
            var r = new RiverCourse(7);
            var (sx, sz) = r.PointAt(400, 0);
            var c = new CanoeSim(sx, sz, r.At(400).Theta);
            Run(c, new RiverEnv(r), 30);
            check($"Canoe: drifts downstream when nobody paddles ({r.Project(c.X, c.Z).S - 400:0} m in 30 s from rest)", r.Project(c.X, c.Z).S > 412);
        }
        {
            var r = new RiverCourse(7); var env = new RiverEnv(r);
            const float s0 = 600;
            var (px, pz) = r.PointAt(s0, 0);
            var c = new CanoeSim(px, pz, r.At(s0).Theta + MathF.PI);
            Run(c, env, 40, (t, k) =>
            {
                if (k.Stroke != null && k.Stroke.T < k.Stroke.Dur * 0.94f) return;
                float want = r.At(r.Project(k.X, k.Z).S).Theta + MathF.PI;
                SteerStroke(k, Wrap(want - k.Psi), 0.08f);
            });
            // (A steady rhythm no longer tires: Tom found mid-river hopeless when it did. Mashing still does, tested above.)
            check($"Canoe: makes headway upstream ({s0 - r.Project(c.X, c.Z).S:0} m in 40 s)", r.Project(c.X, c.Z).S < s0 - 10);
        }
        foreach (ulong seed in new ulong[] { 7, 42 })
        {
            var r = new RiverCourse(seed); var env = new RiverEnv(r);
            float Made(float lane)
            {
                const float s0 = 900;
                var (px, pz) = r.PointAt(s0, 0);
                var c = new CanoeSim(px, pz, r.At(s0).Theta + MathF.PI);
                Run(c, env, 120, (t, k) =>
                {
                    if (k.Stroke != null && k.Stroke.T < k.Stroke.Dur * 0.94f) return;
                    var ahead = r.At(r.Project(k.X, k.Z).S - 12);
                    var (tx, tz) = r.PointAt(ahead.S, lane * MathF.Sign(ahead.Kappa == 0 ? 1 : ahead.Kappa) * ahead.Width / 2);
                    SteerStroke(k, Wrap(MathF.Atan2(tx - k.X, tz - k.Z) - k.Psi), 0.06f);
                });
                return s0 - r.Project(c.X, c.Z).S;
            }
            float inside = Made(0.55f), outside = Made(-0.55f);
            check($"Canoe (seed {seed}): the inside of the bends is the fast way upstream ({inside:0} m vs {outside:0} m)", inside > outside * 1.25f);
        }
        {
            var r = new RiverCourse(7); var env = new NoObstacles(r);
            var (mx, mz) = r.PointAt(500, 0);
            var c = new CanoeSim(mx, mz, r.At(500).Theta);
            c.ToggleHold(env);
            // At the OUTER bank: the inner bank of a bend is a sandbar, where the canoe would be aground.
            float outer = -MathF.Sign(r.At(500).Kappa);
            var (ex, ez) = r.PointAt(500, outer * (r.At(500).Width * 0.5f - 0.8f));
            var d = new CanoeSim(ex, ez, r.At(500).Theta);
            d.ToggleHold(env);
            bool held = d.Holding;
            d.Stamina = 0.3f;
            Run(d, env, 5);
            check("Canoe: grabs the bank only within reach, and rests there", !c.Holding && held && d.Speed < 0.05f && d.Stamina > 0.75f);
        }
    }
}
