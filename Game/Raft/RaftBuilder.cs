using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.Forest;
using Riverborn.UI;
using Riverborn.World;

namespace Riverborn.Raft;

/// <summary>
/// Building the raft in the bay (ported from the browser's forest mode): a view from above, drag floating logs with
/// the mouse (R or the wheel turns them; let go beside another log and it snaps alongside, parallel), and where two
/// lie close and parallel a gold ring appears: hold on it to wrap the vine, release in the gold zone for a tight
/// lashing. L launches the biggest lashed group. B leaves the view.
/// </summary>
public partial class RaftBuilder : Node3D
{
    private const float LashFill = 1.3f, ZoneFrom = 0.74f, ZoneTo = 0.9f;

    public RiverWorld World = null!;
    public ForestPlay Forest = null!;
    public ChaseCamera Camera = null!;
    public Hud Hud = null!;
    public bool Assist;
    public bool Building { get; private set; }
    public readonly List<Lashing> Lashings = new();
    /// <summary>The biggest lashed group was launched (Main takes it from here).</summary>
    public event Action<List<LogBody>>? Launch;

    private Node3D _anchor = null!, _rings = null!, _lashes = null!;
    private (List<LogBody> Group, LogBody Anchor, float Dx, float Dz)? _drag;
    private (LashSpot Spot, float T)? _lash;
    private Vector2 _mouse;
    private static StandardMaterial3D? _ringMat, _vineMat;

    public override void _Ready()
    {
        _anchor = new Node3D { Name = "BayView" };
        AddChild(_anchor);
        _rings = new Node3D { Name = "LashRings" };
        AddChild(_rings);
        _lashes = new Node3D { Name = "Lashings" };
        AddChild(_lashes);
    }

    public bool CanStart(float x, float z, out string why)
    {
        var L = World.Landing;
        why = "";
        if (!Forest.Logs.Any(l => l.State == LogState.Float)) { why = "No logs afloat yet. Roll some down into the water first."; return false; }
        if (MathF.Sqrt((x - L.Bay.X) * (x - L.Bay.X) + (z - L.Bay.Z) * (z - L.Bay.Z)) > 36) { why = "Go down to the bay by the chute to build the raft."; return false; }
        return true;
    }

    public void Begin()
    {
        var L = World.Landing;
        Building = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _anchor.Position = new Vector3(L.Bay.X, L.Eta, L.Bay.Z);
        _anchor.Rotation = new Vector3(0, MathF.Atan2(-L.Inland.X, -L.Inland.Z), 0); // looking out from the bank
        Camera.Target = _anchor;
        Camera.FollowHeading = true;
        Camera.Snap();
        Camera.Distance = 22; Camera.OrbitPitch = -1.05f; Camera.OrbitYaw = MathF.PI; Camera.HoldOrbit = true;
        Hud.SetHelp("Drag logs (R or wheel: turn) · hold on a gold ring to lash, release in the gold · L launch · B back to Kito");
        Hud.Hint("Drag logs side by side. Where two lie close and parallel a gold ring appears: hold the mouse on it to wrap the vine, and release in the gold zone for a tight lashing.", 12);
    }

    public void End()
    {
        Building = false;
        _drag = null; _lash = null;
        Camera.HoldOrbit = false;
        Hud.Meter(null);
        foreach (var c in _rings.GetChildren()) c.QueueFree();
    }

    // ------------------------------------------------------------------ input

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Building) return;
        if (e is InputEventMouseMotion m) _mouse = m.Position;
        if (e is InputEventMouseButton b)
        {
            _mouse = b.Position;
            if (b.ButtonIndex == MouseButton.Left) { if (b.Pressed) Grab(); else LetGo(); GetViewport().SetInputAsHandled(); }
            if (b.Pressed && _drag is { } d && b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                Rotate(d.Group, d.Anchor.X, d.Anchor.Z, (b.ButtonIndex == MouseButton.WheelUp ? 1 : -1) * MathF.PI / 24);
                GetViewport().SetInputAsHandled();
            }
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.PhysicalKeycode == Key.R && _drag is { } d) Rotate(d.Group, d.Anchor.X, d.Anchor.Z, MathF.PI / 12);
            if (k.PhysicalKeycode == Key.L) TryLaunch();
        }
    }

    private Vector2? PickWater()
    {
        var from = Camera.ProjectRayOrigin(_mouse); var dir = Camera.ProjectRayNormal(_mouse);
        float y = World.Landing.Eta;
        if (MathF.Abs(dir.Y) < 1e-4f) return null;
        float t = (y - from.Y) / dir.Y;
        if (t < 0) return null;
        var p = from + dir * t;
        return new Vector2(p.X, p.Z);
    }

    private void Grab()
    {
        if (PickWater() is not Vector2 p) return;
        var spot = Rafts.Spots(Forest.Logs, Lashings).Cast<LashSpot?>().FirstOrDefault(s => new Vector2(s!.Value.X - p.X, s.Value.Z - p.Y).Length() < 0.9f);
        if (spot is { } sp) { _lash = (sp, 0); return; }
        var log = Forest.Logs.Where(l => l.State == LogState.Float).FirstOrDefault(l => l.Distance(p.X, p.Y) < 0.4f);
        if (log == null) return;
        var group = Rafts.Groups(Forest.Logs.Where(l => l.State == LogState.Float).ToList(), Lashings).FirstOrDefault(g => g.Contains(log)) ?? new List<LogBody> { log };
        _drag = (group, log, p.X - log.X, p.Y - log.Z);
        foreach (var l in group) l.Pinned = true;
    }

    private void LetGo()
    {
        if (_lash is { } h) { FinishLash(h.Spot, h.T); _lash = null; }
        if (_drag is not { } d) return;
        _drag = null;
        // Snap alongside the nearest parallel log, so lashing is easy.
        var others = Forest.Logs.Where(l => l.State == LogState.Float && !d.Group.Contains(l)).ToList();
        (LogBody Other, LogBody Me, float Gap)? best = null;
        foreach (var me in d.Group)
        foreach (var o in others)
        {
            float dy = MathF.Abs(((me.Yaw - o.Yaw) % MathF.PI + MathF.PI) % MathF.PI);
            dy = MathF.Min(dy, MathF.PI - dy);
            if (dy > 0.4f) continue;
            var (px, pz) = o.Perp;
            float lat = MathF.Abs((me.X - o.X) * px + (me.Z - o.Z) * pz), gap = lat - (me.R + o.R);
            if (gap > -0.3f && gap < 0.8f && (best == null || MathF.Abs(gap) < MathF.Abs(best.Value.Gap))) best = (o, me, gap);
        }
        if (best is { } bb)
        {
            float turn = ((bb.Other.Yaw - bb.Me.Yaw) % MathF.PI + MathF.PI) % MathF.PI;
            if (turn > MathF.PI / 2) turn -= MathF.PI;
            Rotate(d.Group, bb.Me.X, bb.Me.Z, turn);
            var (px, pz) = bb.Other.Perp;
            float lat = (bb.Me.X - bb.Other.X) * px + (bb.Me.Z - bb.Other.Z) * pz;
            float want = (MathF.Sign(lat) == 0 ? 1 : MathF.Sign(lat)) * (bb.Me.R + bb.Other.R + 0.02f);
            foreach (var l in d.Group) { l.X += px * (want - lat); l.Z += pz * (want - lat); }
        }
        var lashed = new HashSet<LogBody>(Lashings.SelectMany(L => new[] { L.A, L.B }));
        foreach (var l in d.Group) l.Pinned = lashed.Contains(l);
    }

    private static void Rotate(List<LogBody> group, float cx, float cz, float a)
    {
        // Rotating by +a about +Y in the plane-math convention (axis = (sin yaw, cos yaw)).
        float c = MathF.Cos(a), s = MathF.Sin(a);
        foreach (var l in group)
        {
            float dx = l.X - cx, dz = l.Z - cz;
            l.X = cx + dx * c + dz * s; l.Z = cz - dx * s + dz * c;
            l.Yaw += a;
        }
    }

    private void FinishLash(LashSpot s, float t)
    {
        float fill = t / LashFill;
        float q = fill >= ZoneFrom && fill <= ZoneTo ? 1 : fill >= 0.6f && fill <= 1.0f ? 0.7f : 0.45f;
        if (Assist) q = MathF.Max(q, 0.7f);
        AddLashing(s, q);
        Hud.Hint(q >= 1 ? "Tight and neat: that will hold in any water." : q >= 0.7f ? "Lashed. A little loose, but it will do." : fill > 1 ? "Pulled too hard: the vine slipped. It holds, but loosely." : "A sloppy lashing: it may work loose on a hard knock.", 4);
        var g = Rafts.Groups(Forest.Logs.Where(l => l.State == LogState.Float).ToList(), Lashings).FirstOrDefault();
        if (g != null && g.Count >= 2) Hud.Hint("That's a raft! Lash on more logs if you like, then L to launch and float home.", 8);
    }

    public void AddLashing(LashSpot s, float quality)
    {
        Lashings.Add(new Lashing { A = s.A, B = s.B, X = s.X, Z = s.Z, Quality = quality });
        s.A.Pinned = s.B.Pinned = true;
    }

    public bool TryLaunch()
    {
        var g = Rafts.Groups(Forest.Logs.Where(l => l.State == LogState.Float).ToList(), Lashings).FirstOrDefault();
        if (g == null || g.Count < 2) { Hud.Hint("Lash at least two logs together first.", 4); return false; }
        if (Rafts.Stats(g).Load > 0.95f) { Hud.Hint("Too heavy: it would sink. Add a light log (obeche floats high).", 5); return false; }
        foreach (var l in g) l.Pinned = false;
        End();
        Launch?.Invoke(g);
        return true;
    }

    // ------------------------------------------------------------------ per frame

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        DrawLashings();
        if (!Building) return;
        if (_lash is { } h)
        {
            _lash = (h.Spot, h.T + dt);
            Hud.Meter(MathF.Min(1.1f, (h.T + dt) / LashFill), ZoneFrom, ZoneTo, "Wrap… and pull tight in the gold");
        }
        else Hud.Meter(null);
        if (_drag is { } d && PickWater() is Vector2 p)
        {
            float tx = p.X - d.Dx, tz = p.Y - d.Dz;
            float k = 1 - MathF.Exp(-dt * 6);
            float mx = (tx - d.Anchor.X) * k, mz = (tz - d.Anchor.Z) * k;
            float m = MathF.Sqrt(mx * mx + mz * mz), cap = 3 * dt;
            if (m > cap) { mx *= cap / m; mz *= cap / m; }
            foreach (var l in d.Group) { l.X += mx; l.Z += mz; l.VX = l.VZ = 0; }
        }
        // Gold rings where a lashing can go.
        foreach (var c in _rings.GetChildren()) c.QueueFree();
        _ringMat ??= new StandardMaterial3D { AlbedoColor = new Color(1, 0.82f, 0.3f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        foreach (var s in Rafts.Spots(Forest.Logs, Lashings))
            _rings.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.32f, OuterRadius = 0.4f, Material = _ringMat }, Position = new Vector3(s.X, World.Landing.Eta + 0.45f, s.Z) });
        int afloat = Forest.Logs.Count(l => l.State == LogState.Float);
        var g = Rafts.Groups(Forest.Logs.Where(l => l.State == LogState.Float).ToList(), Lashings).FirstOrDefault();
        var st = g != null ? Rafts.Stats(g, Commission.MeetingHouse.BeamLength) : default;
        Hud.SetPanel(g == null ? $"{afloat} logs afloat · no raft yet" : $"Raft: {st.Logs} logs, {st.Beams}/{Commission.MeetingHouse.Beams} beams, load {st.Load * 100:0}% · {afloat} afloat");
    }

    /// <summary>Vine wraps where lashings hold (they follow the logs).</summary>
    private void DrawLashings()
    {
        foreach (var c in _lashes.GetChildren()) c.QueueFree();
        _vineMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.42f, 0.18f), Roughness = 0.9f };
        foreach (var L in Lashings.Where(L => L.Strength > 0 && L.A.State is LogState.Float or LogState.Raft))
        {
            var a = new Vector3(L.A.X, L.A.Y, L.A.Z); var b = new Vector3(L.B.X, L.B.Y, L.B.Z);
            // At the lashing's place along A, across both logs.
            float t = L.A.Along(L.X, L.Z); var (ax, az) = L.A.Axis;
            var pa = new Vector3(L.A.X + ax * t, L.A.Y, L.A.Z + az * t);
            float tb = L.B.Along(pa.X, pa.Z); var (bx, bz) = L.B.Axis;
            var pb = new Vector3(L.B.X + bx * tb, L.B.Y, L.B.Z + bz * tb);
            var mid = (pa + pb) / 2; var across = pb - pa;
            if (across.LengthSquared() < 1e-4f) continue;
            var basis = Basis.LookingAt(across.Normalized(), Vector3.Up, true);
            _lashes.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.14f, (L.A.R + L.B.R) * 1.15f, across.Length() + 0.1f), Material = _vineMat },
                Transform = new Transform3D(basis.Scaled(new Vector3(1, 1, 1)), mid),
                Transparency = L.Strength < 0.4f ? 0.4f : 0,
            });
        }
    }
}
