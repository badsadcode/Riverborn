using Riverborn.Core;

/// <summary>Felling, logs and the landing: ported from the browser prototype (tests/timber.test.ts).</summary>
static class TimberTests
{
    static readonly StandTree Tree = new(0, SpeciesId.Mahogany, 0, 0, 24, 0.45f, 14);

    /// <summary>A tilted plane of land (rising gx per metre toward +x, gz toward +z), dry everywhere.</summary>
    sealed class Slope : ILogEnv
    {
        readonly float _gx, _gz, _mu;
        public Slope(float gx, float gz, float mu = 0.12f) { _gx = gx; _gz = gz; _mu = mu; }
        public float GroundAt(float x, float z) => 5 + _gx * x + _gz * z;
        public float DepthAt(float x, float z) => -1;
        public (float X, float Z) FlowAt(float x, float z) => (0, 0);
        public float FrictionAt(float x, float z) => _mu;
        public (float X, float Z, float R) Bay => (1e4f, 1e4f, 1);
        public IReadOnlyList<(float X, float Z, float R)> Posts { get; } = new List<(float, float, float)>();
    }

    static List<LogEvent> Run(List<LogBody> logs, ILogEnv env, float secs, List<Skid>? skids = null)
    {
        var events = new List<LogEvent>();
        for (float t = 0; t < secs; t += 1 / 60f) events.AddRange(Logs.Step(logs, 1 / 60f, env, skids ?? new List<Skid>()));
        return events;
    }

    public static void All(Action<string, bool> check)
    {
        check("Felling: strokes scored by timing, with an assist",
            Felling.SwingQuality(0.5f) == 1 && MathF.Abs(Felling.SwingQuality(0.62f) - 0.65f) < 1e-4f
            && MathF.Abs(Felling.SwingQuality(0.05f) - 0.35f) < 1e-4f && MathF.Abs(Felling.SwingQuality(0.05f, true) - 0.65f) < 1e-4f);
        {
            var f = new Felling(Tree); int strokes = 0; ChopResult r;
            do { r = f.Chop(1.0f, 1); strokes++; } while (r != ChopResult.NotchDone);
            int notch = strokes;
            do { r = f.Chop(1.0f + MathF.PI, 1); strokes++; } while (r != ChopResult.Fall);
            check($"Felling: falls toward the notch from a straight back cut ({notch} + {strokes - notch} strokes)",
                notch == 3 && strokes == 8 && MathF.Abs(Felling.AngleDiff(f.FallAngle!.Value, 1.0f)) < 0.01f);
        }
        {
            var f = new Felling(Tree);
            f.Chop(0, 1);
            bool finish = f.Chop(MathF.PI, 1) == ChopResult.FinishNotch;
            f.Chop(0, 1); f.Chop(0, 1);
            bool side = f.NotchDone && f.Chop(MathF.PI / 2 - 0.4f, 1) == ChopResult.WrongSide;
            while (f.FallAngle == null) f.Chop(MathF.PI + 1.0f, 1);
            check("Felling: finish the notch first, no cuts from the sides, a crooked back cut skews the fall",
                finish && side && MathF.Abs(Felling.AngleDiff(f.FallAngle.Value, 0)) > 0.3f);
        }
        {
            var a = new FallAnim(24); float t = 0;
            while (!a.Step(1 / 60f)) t += 1 / 60f;
            check($"Felling: topples slowly, then fast ({t:0.0} s)", t > 2 && t < 6);
        }
        {
            var env = new Slope(0, 0);
            var mud = new LogBody(SpeciesId.Mahogany, 0, 0, 0, 5, 0.45f);  // axis along z: rolls along x
            mud.Push(0, 0, 1500, 0);
            Run(new() { mud }, env, 6);
            var onSkid = new LogBody(SpeciesId.Mahogany, 0, 0, 0, 5, 0.45f);
            onSkid.Push(0, 0, 1500, 0);
            Run(new() { onSkid }, env, 6, new() { new Skid(-1, 0, 8, 0) });
            check($"Logs: stick in the mud ({mud.X:0.00} m), roll far further over skids ({onSkid.X:0.00} m), then rest",
                mud.X > 0.05f && mud.X < 0.5f && onSkid.X > mud.X * 3 && mud.Speed + onSkid.Speed == 0);
        }
        {
            var env = new Slope(0.2f, 0);
            var across = new LogBody(SpeciesId.Iroko, 0, 0, 0, 5, 0.45f);
            var downhill = new LogBody(SpeciesId.Iroko, 0, 20, MathF.PI / 2, 5, 0.45f);
            Run(new() { across, downhill }, env, 3);
            check("Logs: roll down a steep bank on their own, only across the axis", across.X < -2 && MathF.Abs(downhill.X) < 0.1f);
        }
        {
            var env = new Slope(0, 0);
            var mid = new LogBody(SpeciesId.Obeche, 0, 0, 0, 6, 0.4f); mid.Push(0, 0, 900, 0);
            var end = new LogBody(SpeciesId.Obeche, 0, 0, 0, 6, 0.4f); end.Push(0, 2.8f, 900, 0);
            Run(new() { mid }, env, 1); Run(new() { end }, env, 1);
            check("Logs: roll when pushed in the middle, swing round when pushed at an end", MathF.Abs(mid.Yaw) < 1e-6f && MathF.Abs(end.Yaw) > 0.05f);
            // Pushing the +z end toward +x turns the axis toward +x: the log's far end ends up east of its centre.
            check("Logs: ...and swing the way they're pushed", MathF.Sin(end.Yaw) > 0);
        }
        {
            var l = new LogBody(SpeciesId.Mahogany, 3, 4, 0.7f, 14, 0.45f);
            var (a, b) = l.Split(5);
            float d = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            check("Logs: split into two of the same total length", a.Len == 5 && b.Len == 9 && MathF.Abs(d - 7) < 1e-4f);
        }

        // ---------------------------------------------------------------- the landing
        var course = new RiverCourse(1900);
        var L = new Landing(course);
        course.GroundEdits.Add(L);
        var water = new RiverEnv(course);
        var env2 = new LandingEnv(L, water);
        env2.PostList.AddRange(L.Trees.Select(t => (t.X, t.Z, t.R)));

        check($"Landing: a stand of all four species on dry ground, clear of the chute ({L.Trees.Count} trees)",
            L.Trees.Select(t => t.Species).Distinct().Count() == 4 && L.Trees.Count == 7 && L.Trees.All(t =>
            {
                var (u, v) = L.Local(t.X, t.Z);
                return course.DepthAt(t.X, t.Z) < -0.5f && (MathF.Abs(v) >= 7 || u >= 26);
            }));
        {
            float prev = float.MaxValue; bool steady = true;
            for (float u = Landing.ChuteLength; u >= -3; u -= 1)
            {
                var (x, z) = L.World(u, 0);
                float h = course.GroundAt(x, z);
                steady &= h < prev + 0.05f; prev = h;
            }
            var mouth = L.World(-3, 0);
            check($"Landing: the chute runs steadily down into the water (mouth {course.DepthAt(mouth.X, mouth.Z):0.00} m deep)",
                steady && course.DepthAt(mouth.X, mouth.Z) > 0.6f);
        }
        {
            var top = L.World(Landing.ChuteLength - 2, 0);
            float yaw = MathF.Atan2(L.Along.X, L.Along.Z);
            var log = new LogBody(SpeciesId.Mahogany, top.X, top.Z, yaw, 5, 0.42f);
            log.Push(top.X, top.Z, -L.Inland.X * 1500, -L.Inland.Z * 1500);
            var ev = Run(new() { log }, env2, 40);
            float dBay = MathF.Sqrt((log.X - L.Bay.X) * (log.X - L.Bay.X) + (log.Z - L.Bay.Z) * (log.Z - L.Bay.Z));
            check($"Landing: a log shoved over the top of the chute ends up afloat in the bay ({dBay:0.0} m from its middle)",
                log.State == LogState.Float && ev.Any(e => e.Kind == LogEventKind.Splash) && dBay < L.Bay.R + 8);
        }
        {
            var top = L.World(Landing.ChuteLength - 2, 0);
            var log = new LogBody(SpeciesId.Ebony, top.X, top.Z, MathF.Atan2(L.Along.X, L.Along.Z), 4, 0.3f);
            log.Push(top.X, top.Z, -L.Inland.X * 2500, -L.Inland.Z * 2500);
            Run(new() { log }, env2, 30);
            check("Landing: ebony sinks", log.State == LogState.Sunk);
        }
        check("Species: every one has its data", Species.All.Count == 4 && Species.All.Values.All(s => s.Density > 0 && s.Name.Length > 0 && s.Note.Length > 0));
    }
}
