using Riverborn.Core;

/// <summary>Lashing, raft groups, the commission and the raft afloat: ported from the browser (tests/timber.test.ts, "rafts").</summary>
static class RaftTests
{
    static LogBody Floating(float x, float len = 6, float r = 0.4f, SpeciesId sp = SpeciesId.Mahogany) =>
        new(sp, x, 0, 0, len, r) { State = LogState.Float };

    sealed class NoObstacles : IWaterEnv
    {
        readonly RiverCourse _r;
        public NoObstacles(RiverCourse r) => _r = r;
        public (float X, float Z) FlowAt(float x, float z) => _r.FlowAt(x, z);
        public float DepthAt(float x, float z) => _r.DepthAt(x, z);
        public IReadOnlyList<RiverCourse.Obstacle> Obstacles { get; } = new List<RiverCourse.Obstacle>();
    }

    public static void All(Action<string, bool> check)
    {
        {
            var a = Floating(0); var b = Floating(0.82f); var c = Floating(1.64f);
            var crooked = Floating(0.82f); crooked.Yaw = 0.6f;
            check("Rafts: lash parallel logs lying side by side, and nothing else",
                Rafts.Spot(a, b) != null && Rafts.Spot(a, c) == null && Rafts.Spot(a, crooked) == null
                && Rafts.Spots(new[] { a, b, c }, new List<Lashing>()).Count == 2);
        }
        {
            var logs = new List<LogBody> { Floating(0, 6), Floating(0.82f, 5.5f), Floating(1.64f, 4), Floating(2.46f, 6, 0.4f, SpeciesId.Obeche) };
            Lashing Lash(int i, int j) => new() { A = logs[i], B = logs[j], Quality = 1 };
            var groups = Rafts.Groups(logs, new[] { Lash(0, 1), Lash(1, 2) });
            var st = Rafts.Stats(logs);
            var more = new List<LogBody>(logs) { Floating(3.3f, 6, 0.42f, SpeciesId.Iroko) };
            check($"Rafts: groups lashed logs, counts beams ({st.Beams}), and the elder judges",
                groups[0].Count == 3 && st.Beams == 2 && st.Load < 1
                && !Commission.MeetingHouse.Judge(logs).Complete && Commission.MeetingHouse.Judge(more).Complete);
        }

        var river = new RiverCourse(7);
        var env = new NoObstacles(river);
        RaftSim RaftAt(float s)
        {
            var c = river.At(s);
            var logs = new[] { -1, 0, 1 }.Select(k =>
            {
                var (x, z) = river.PointAt(s, k * 0.85f);
                return new LogBody(SpeciesId.Mahogany, x, z, c.Theta, 6, 0.42f) { State = LogState.Float };
            }).ToList();
            return new RaftSim(logs, new[]
            {
                new Lashing { A = logs[0], B = logs[1], Quality = 0.8f }, new Lashing { A = logs[1], B = logs[2], Quality = 0.8f },
            });
        }
        {
            var r = RaftAt(300);
            for (float t = 0; t < 40; t += 1 / 60f) r.Step(1 / 60f, env);
            check($"Raft: floats downstream with the current ({river.Project(r.X, r.Z).S - 300:0} m in 40 s)", river.Project(r.X, r.Z).S > 325); // from rest, at the gentler current (DECISIONS D21)
        }
        {
            var left = RaftAt(300); var right = RaftAt(300);
            left.OarInput = -1; right.OarInput = 1;
            for (float t = 0; t < 8; t += 1 / 60f) { left.Step(1 / 60f, env); right.Step(1 / 60f, env); }
            // Turning right lowers ψ in Godot.
            check($"Raft: turns with the stern oar ({Felling.AngleDiff(left.Psi, right.Psi):0.00} rad apart, right is right)",
                Felling.AngleDiff(left.Psi, right.Psi) > 0.15f);
        }
        {
            var r = RaftAt(300);
            for (int k = 0; k < 20 && r.Lost.Count == 0; k++) r.Strain(1.2f);
            check("Raft: hard knocks loosen lashings and a log breaks free", r.Lost.Count == 1 && r.Parts.Count == 2 && r.Lost[0].State == LogState.Float);
        }
        {
            var r = RaftAt(300);
            var p = r.Parts.OrderBy(q => q.Lx).ToList();
            var (wx, wz) = r.ToWorld(p[0].Lx, p[0].Lz);
            check("Raft: its local frame maps back onto its logs", MathF.Abs(wx - p[0].Log.X) < 1e-3f && MathF.Abs(wz - p[0].Log.Z) < 1e-3f);
            float psi0 = r.Psi; var (x0, z0) = r.ToWorld(1, 2);
            r.FlipFrame();
            var (x1, z1) = r.ToWorld(-1, -2);
            check("Raft: flipping the frame keeps every log where it is", MathF.Abs(x0 - x1) < 1e-3f && MathF.Abs(z0 - z1) < 1e-3f && MathF.Abs(Felling.AngleDiff(r.Psi, psi0 + MathF.PI)) < 1e-4f);
        }
        {
            // A snag is a fallen tree: solid from its tip to its bank, so nothing slips in behind it.
            var rc = new RiverCourse(1900);
            var snag = rc.Obstacles.First(o => o.Kind == RiverCourse.ObstacleKind.Snag);
            float mx = (snag.X + snag.TX) / 2, mz = (snag.Z + snag.TZ) / 2;
            var (nx, nz) = snag.Nearest(mx, mz);
            var p = rc.Project(snag.X, snag.Z); var pt = rc.Project(snag.TX, snag.TZ);
            check($"Snags: solid along the trunk, which runs from the tip in the water to its bank (tip n {p.N:0}, end n {pt.N:0})",
                MathF.Abs(nx - mx) < 1e-3f && MathF.Abs(nz - mz) < 1e-3f && MathF.Abs(pt.N) > MathF.Abs(p.N) + 4 && MathF.Sign(pt.N) == MathF.Sign(p.N));
        }
    }
}
