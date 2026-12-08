using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Riverborn.Core;
using Riverborn.Debug;
using Riverborn.Player;
using Riverborn.UI;
using Riverborn.World;

namespace Riverborn.Forest;

/// <summary>
/// Act 2 at the forest landing (ported from the browser's modes/forest.ts): Kito on foot. Walk the stand, fell a tree
/// (notch, then the back cut), trim its crown, cut the trunk into logs where you stand, and get them to the water with
/// the lever, skids and the mud chute. Logs and fallen trees stay in the world (it is one world: idea 1).
/// The stand, the logs and the skids always exist; <see cref="Active"/> says whether Kito is ashore and in control.
/// Input ashore: W A S D (Shift runs) · hold and release the mouse or Space: swing the axe / heave the lever ·
/// Q (or 1 / 2): axe / lever · F: skids · E: back into the canoe.
/// </summary>
public partial class ForestPlay : Node3D
{
    public enum Tool { Axe, Lever }
    private enum FocusKind { None, Tree, Limb, Log }
    private sealed class Slot
    {
        public StandTree Tree = null!; public StandTreeView View = null!; public Felling Felling = null!;
        public FallAnim? Fall; public int State; // 0 standing, 1 falling, 2 down
        public LogBody? Log;
    }

    private const float Walk = 2.6f, Run = 4.4f; // Kito is a boy (BadCharacters chibi, 1.1 m)
    private const float ReachTree = 1.5f, ReachLog = 1.4f;
    private const float BuckPerStroke = 0.3f, LimbNeeded = 2.2f;
    private const float SwingTop = 0.55f, StrikeAt = 0.82f; // AxeChop: top of the swing, the blow (BadCharacters actions.ts)

    public RiverWorld World = null!;
    public ChaseCamera Camera = null!;
    public Hud Hud = null!;
    public bool Assist;
    public bool Active { get; private set; }
    /// <summary>Kito asked to get back into the canoe.</summary>
    public event Action? Board;
    /// <summary>B: build the raft in the bay.</summary>
    public event Action? BuildRaft;
    public readonly List<LogBody> Logs = new();
    public float X, Z, Yaw;

    private Landing L = null!;
    private LandingEnv _env = null!;
    private readonly List<Slot> _slots = new();
    private readonly List<Skid> _skids = new();
    private readonly Dictionary<LogBody, LogView> _logViews = new();
    private readonly Dictionary<LogBody, (float At, float Progress)> _buck = new();
    private readonly Dictionary<LogBody, float> _limb = new();
    private readonly HashSet<string> _told = new();
    private KitoModel _kito = null!;
    private Node3D _axe = null!, _lever = null!, _skidNodes = null!, _pile = null!, _cutMark = null!;
    private Tool _tool = Tool.Axe;
    private float _speed;
    private int _carried, _pileLeft = 8;
    private (bool Swing, float T)? _hold;
    private float _strikeT;
    private FocusKind _focus;
    private Slot? _focusSlot;
    private LogBody? _focusLog;

    public override void _Ready()
    {
        L = World.Landing;
        _env = new LandingEnv(L, World.Env);
        foreach (var t in L.Trees)
        {
            var view = new StandTreeView { Name = $"Stand_{t.Id}" };
            AddChild(view);
            view.Build(t, World.Course.GroundAt(t.X, t.Z));
            // The trunk as drawn: Tom's models are scaled up ~2x to great-tree size, so use the radius measured from
            // the model (reach, cuts, collision and the felled log all match what you see).
            var drawn = t with { R = view.TrunkRadius };
            GD.Print($"[stand] {t.Species} {t.Height:0} m: trunk drawn {view.TrunkRadius:0.00} m (layout said {t.R:0.00})");
            _slots.Add(new Slot { Tree = drawn, View = view, Felling = new Felling(drawn) });
        }
        RefreshPosts();
        _skidNodes = new Node3D { Name = "Skids" };
        AddChild(_skidNodes);
        RebuildPile();
        AddChild(ForestProps.Boom(L, L.Eta));
        _cutMark = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.48f, OuterRadius = 0.53f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1, 0.85f, 0.4f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            Visible = false,
        };
        AddChild(_cutMark);

        _kito = new KitoModel { Name = "KitoOnFoot", FacePlusZ = true, Visible = false };
        AddChild(_kito);
        _axe = MakeAxe(); _lever = MakeLever();
        if (_kito.Socket("Socket_RightHand_Tool") is { } hand) { hand.AddChild(_axe); hand.AddChild(_lever); }
        else GD.PushWarning("Kito has no Socket_RightHand_Tool");
    }

    private static Node3D MakeAxe()
    {
        var root = new Node3D { Name = "Axe" };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.40f, 0.24f), Roughness = 0.7f };
        var iron = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.31f, 0.30f), Roughness = 0.45f, Metallic = 0.6f };
        // Tool space: the shaft runs along +Z from the palm; +Y is the way the fingers point.
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.016f, Height = 0.6f, Material = wood, RadialSegments = 6 }, Transform = new Transform3D(new Basis(Vector3.Right, MathF.PI / 2), new Vector3(0, 0, 0.2f)) });
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.025f, 0.13f, 0.07f), Material = iron }, Position = new Vector3(0, 0.04f, 0.47f) }); // edge toward +Y (the way the fingers point): away from Kito
        return root;
    }

    private static Node3D MakeLever()
    {
        var root = new Node3D { Name = "Lever", Visible = false };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.50f, 0.40f, 0.26f), Roughness = 0.8f };
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.03f, Height = 1.9f, Material = wood, RadialSegments = 6 }, Transform = new Transform3D(new Basis(Vector3.Right, MathF.PI / 2), new Vector3(0, 0, 0.55f)) });
        return root;
    }

    // ------------------------------------------------------------------ going ashore and back

    /// <summary>Kito steps ashore at the landing.</summary>
    public void GoAshore()
    {
        Active = true;
        (X, Z) = L.Spawn;
        Yaw = MathF.Atan2(L.Inland.X, L.Inland.Z);
        _kito.Visible = true;
        Camera.FollowHeading = false;
        Camera.Target = _kito;
        Camera.Distance = 5.5f;
        Camera.OrbitPitch = -0.35f;
        Camera.SetYaw(Yaw);
        Tell("arrive", "The great trees with a pale blaze cut in the bark are worth taking. Walk up to one (W A S D) to look it over.", 8);
    }

    /// <summary>Back in control where Kito was (after the raft-building view).</summary>
    public void Resume()
    {
        Active = true;
        _kito.Visible = true;
        Camera.FollowHeading = false; Camera.Target = _kito; Camera.Distance = 5.5f; Camera.OrbitPitch = -0.35f;
        Camera.SetYaw(Yaw);
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    public void Leave()
    {
        Active = false;
        _kito.Visible = false;
        _hold = null;
        Hud.Meter(null);
        Hud.SetPanel("");
        _cutMark.Visible = false;
    }

    public bool NearCanoe => Active && Dist(X, Z, L.Canoe.X, L.Canoe.Z) < 3.5f;

    // ------------------------------------------------------------------ simulation

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (Active) WalkStep(dt);
        if (_hold is { } h) _hold = (h.Swing, h.T + dt);
        _strikeT = MathF.Max(0, _strikeT - dt);
        foreach (var s in _slots.Where(s => s.State == 1 && s.Fall != null))
        {
            bool done = s.Fall!.Step(dt);
            s.View.Tip(s.Felling.FallAngle!.Value, s.Fall.Theta);
            if (done) Landed(s);
        }
        foreach (var e in Core.Logs.Step(Logs, dt, _env, _skids))
        {
            if (e.Kind == LogEventKind.Splash)
            {
                Burst(new Vector3(e.Log.X, L.Eta + 0.2f, e.Log.Z), new Color(0.8f, 0.85f, 0.8f), 70, 2.5f);
                Tell("afloat", "Afloat! The boom keeps the logs in the bay. When you have a few, press B by the bay to build the raft.", 7);
            }
            else if (e.Kind == LogEventKind.Sink)
                Hud.Hint("Gone to the bottom: ebony is heavier than water. Worth a fortune, but it can't be floated home.", 7);
        }
    }

    private void WalkStep(float dt)
    {
        bool planted = _hold != null;
        float fx = 0, fz = 0;
        var cb = Camera.GlobalBasis;
        var f = new Vector2(-cb.Z.X, -cb.Z.Z).Normalized(); var r = new Vector2(cb.X.X, cb.X.Z).Normalized();
        if (Input.IsPhysicalKeyPressed(Key.W)) { fx += f.X; fz += f.Y; }
        if (Input.IsPhysicalKeyPressed(Key.S)) { fx -= f.X; fz -= f.Y; }
        if (Input.IsPhysicalKeyPressed(Key.D)) { fx += r.X; fz += r.Y; }
        if (Input.IsPhysicalKeyPressed(Key.A)) { fx -= r.X; fz -= r.Y; }
        float len = MathF.Sqrt(fx * fx + fz * fz);
        float want = planted || len < 1e-3f ? 0 : Input.IsPhysicalKeyPressed(Key.Shift) ? Run : Walk;
        if (_carried > 0) want *= 0.75f;
        _speed += (want - _speed) * MathF.Min(1, dt * 8);
        if (len > 1e-3f && !planted) Yaw = TurnToward(Yaw, MathF.Atan2(fx, fz), dt * 10);
        else if (_focus != FocusKind.None) { var p = FocusPoint(); Yaw = TurnToward(Yaw, MathF.Atan2(p.X - X, p.Z - Z), dt * 6); }
        if (_speed < 0.01f) return;
        float mx = MathF.Sin(Yaw) * _speed * dt, mz = MathF.Cos(Yaw) * _speed * dt;
        foreach (var (dx, dz) in new[] { (mx, mz), (mx, 0f), (0f, mz) })
            if (Free(X, Z, X + dx, Z + dz)) { X += dx; Z += dz; return; }
        if (!L.InClearing(X + mx * 20, Z + mz * 20, -3)) Tell("thick", "The jungle is too thick to push through here. The work is in the clearing.", 4, repeat: true);
    }

    private static float TurnToward(float a, float b, float k)
    {
        float d = Felling.AngleDiff(b, a);
        return a + d * MathF.Min(1, k);
    }

    /// <summary>
    /// Can Kito step from (fx, fz) to (x, z)? Not into deep water, out of the clearing, or into a trunk or a log; but a
    /// step that takes him OUT of one is always allowed (a log can roll onto him: he must never be trapped).
    /// </summary>
    private bool Free(float fx, float fz, float x, float z)
    {
        if (World.Env.DepthAt(x, z) > 0.55f && World.Env.DepthAt(x, z) > World.Env.DepthAt(fx, fz)) return false;
        if (!L.InClearing(x, z, -3) && L.InClearing(fx, fz, -3)) return false;
        foreach (var s in _slots)
        {
            if (s.State == 2) continue;
            float d = Dist(x, z, s.Tree.X, s.Tree.Z);
            if (d < s.Tree.R + 0.35f && d < Dist(fx, fz, s.Tree.X, s.Tree.Z)) return false;
        }
        foreach (var l in Logs)
            if (l.State == LogState.Land && l.Distance(x, z) < 0.25f && l.Distance(x, z) < l.Distance(fx, fz)) return false;
        return true;
    }

    private void RefreshPosts()
    {
        _env.PostList.Clear();
        _env.PostList.AddRange(_slots.Where(s => s.State == 0).Select(s => (s.Tree.X, s.Tree.Z, s.Tree.R)));
    }

    // ------------------------------------------------------------------ felling and cutting

    private void Landed(Slot s)
    {
        s.State = 2;
        float a = s.Felling.FallAngle!.Value;
        var t = s.Tree;
        float dx = MathF.Sin(a), dz = MathF.Cos(a);
        var log = new LogBody(t.Species, t.X + dx * (t.Bole / 2 + 0.3f), t.Z + dz * (t.Bole / 2 + 0.3f), a, t.Bole, t.R * 0.95f) { Crown = true };
        (log.Y, log.Pitch) = Core.Logs.Rest(log, _env);
        s.Log = log;
        Logs.Add(log);
        RefreshPosts();
        Camera.Shake = 0.6f;
        var crown = new Vector3(t.X + dx * (t.Bole + 3), World.Course.GroundAt(t.X + dx * t.Bole, t.Z + dz * t.Bole) + 1.5f, t.Z + dz * (t.Bole + 3));
        Burst(crown, new Color(0.25f, 0.45f, 0.15f), 160, 5);
        Burst(new Vector3(log.X, crown.Y - 1, log.Z), new Color(0.55f, 0.4f, 0.28f), 60, 3);
        Tell("felled", "Down! Before it can move, trim off the crown: go to the branches and chop.", 7);
    }

    /// <summary>The axe lands (at the blow in the AxeChop clip): a stroke of quality q on whatever is in focus.</summary>
    private void Strike(float q)
    {
        if (_focus == FocusKind.None) return;
        var at = FocusPoint();
        Burst(at, new Color(0.85f, 0.7f, 0.5f), (int)(6 + q * 14), 1.2f);
        if (q >= 1) Tell("clean", "A clean stroke! Release right at the top of the swing for the deepest cuts.", 4);
        if (_focus == FocusKind.Tree && _focusSlot is { } s)
        {
            float from = MathF.Atan2(X - s.Tree.X, Z - s.Tree.Z);
            var r = s.Felling.Chop(from, q);
            LastChop = r;
            s.View.ShowCuts(s.Felling);
            switch (r)
            {
                case ChopResult.Notch: Tell("notch", "Cutting the notch. The tree falls toward the side you notch, so choose with care: open ground, down toward the river is handy.", 8); break;
                case ChopResult.NotchDone: Hud.Hint("Notch done. Now go round to the opposite side and make the back cut.", 6); break;
                case ChopResult.FinishNotch: Hud.Hint("Finish the notch first, on the side where you started it.", 4); break;
                case ChopResult.WrongSide: Hud.Hint("The back cut goes on the side opposite the notch.", 4); break;
                case ChopResult.Fall:
                    s.State = 1; s.Fall = new FallAnim(s.Tree.Height);
                    Hud.Hint("It's going… TIMBER!", 4);
                    break;
            }
        }
        else if (_focus == FocusKind.Limb && _focusSlot is { Log: { } log } ls)
        {
            float p = (_limb.TryGetValue(log, out var v) ? v : 0) + q;
            _limb[log] = p;
            Burst(at, new Color(0.25f, 0.45f, 0.15f), 20, 1.5f);
            if (p >= LimbNeeded)
            {
                log.Crown = false;
                ls.View.Limbed();
                AddLogView(log);
                Burst(at + Vector3.Up, new Color(0.25f, 0.45f, 0.15f), 120, 4);
                Tell("limbed", $"Crown off: a clean trunk of {log.Len:0} m. Cut it into logs: stand where you want the cut, and chop. Beams must be at least 5 m long.", 9);
            }
        }
        else if (_focus == FocusKind.Log && _focusLog is { } fl)
        {
            if (CutAt(fl) is not float cut) { Hud.Hint("Too short to cut again: logs shorter than 1.5 m are no use.", 4); return; }
            var prev = _buck.TryGetValue(fl, out var b) ? b : (At: -99f, Progress: 0f);
            float progress = (MathF.Abs(prev.At - cut) < 0.3f ? prev.Progress : 0) + q * BuckPerStroke;
            if (progress >= 1)
            {
                var (a, bb) = fl.Split(cut);
                int i = Logs.IndexOf(fl);
                Logs[i] = a; Logs.Insert(i + 1, bb);
                _buck.Remove(fl);
                if (_logViews.Remove(fl, out var view)) view.QueueFree();
                AddLogView(a); AddLogView(bb);
                Hud.Hint($"Cut through: {a.Len:0.0} m and {bb.Len:0.0} m.", 4);
                Tell("bucked", "Now get the logs to the water. Q for the lever: hold the mouse to strain, release to heave. Logs roll sideways: push near one end to swing one round.", 10);
            }
            else _buck[fl] = (cut, progress);
        }
    }

    /// <summary>Where a cut would go on this log (from its start end), snapped to half metres, or null.</summary>
    private float? CutAt(LogBody log)
    {
        if (log.Len < 3.2f) return null;
        float t = log.Along(X, Z) + log.Len / 2;
        return Math.Clamp(MathF.Round(t * 2) / 2, 1.5f, log.Len - 1.5f);
    }

    private void Heave(float strain)
    {
        if (_focus != FocusKind.Log || _focusLog is not { } log) return;
        float t = log.Along(X, Z); var (ax, az) = log.Axis;
        float px = log.X + ax * t, pz = log.Z + az * t;
        float dx = px - X, dz = pz - Z, d = MathF.Max(1e-3f, MathF.Sqrt(dx * dx + dz * dz));
        float j = Core.Logs.LeverImpulse * (0.35f + 0.65f * strain);
        log.Push(px, pz, dx / d * j, dz / d * j);
        if (log.Speed < 0.05f) Tell("stuck", "The mud holds it. Lay skids under it (F at the skid pile, then F to lay them as rails), find a steeper slope, or use the mud chute.", 9);
    }

    private void FindFocus()
    {
        _focus = FocusKind.None; _focusSlot = null; _focusLog = null;
        foreach (var s in _slots)
            if (s.State == 0 && Dist(X, Z, s.Tree.X, s.Tree.Z) - s.Tree.R < ReachTree) { _focus = FocusKind.Tree; _focusSlot = s; return; }
        foreach (var s in _slots)
            if (s.State == 2 && s.Log is { Crown: true } log)
            {
                var e = log.Ends().B;
                if (Dist(X, Z, e.X, e.Z) < 4) { _focus = FocusKind.Limb; _focusSlot = s; return; }
            }
        float bd = ReachLog;
        foreach (var l in Logs)
            if (l.State == LogState.Land && !l.Crown && l.Distance(X, Z) < bd) { bd = l.Distance(X, Z); _focusLog = l; _focus = FocusKind.Log; }
    }

    private Vector3 FocusPoint()
    {
        float G(float x, float z) => World.Course.GroundAt(x, z);
        if (_focus == FocusKind.Tree && _focusSlot != null)
        {
            var t = _focusSlot.Tree; float a = MathF.Atan2(X - t.X, Z - t.Z);
            return new Vector3(t.X + MathF.Sin(a) * t.R, G(t.X, t.Z) + 0.7f, t.Z + MathF.Cos(a) * t.R);
        }
        if (_focus == FocusKind.Limb && _focusSlot?.Log != null) { var e = _focusSlot.Log.Ends().B; return new Vector3(e.X, G(e.X, e.Z) + 0.8f, e.Z); }
        if (_focusLog != null)
        {
            float t = _focusLog.Along(X, Z); var (ax, az) = _focusLog.Axis;
            float px = _focusLog.X + ax * t, pz = _focusLog.Z + az * t;
            return new Vector3(px, _focusLog.Y + _focusLog.R * 0.5f, pz);
        }
        return new Vector3(X, G(X, Z), Z);
    }

    // ------------------------------------------------------------------ skids

    private void SkidAction()
    {
        bool nearPile = Dist(X, Z, L.SkidPile.X, L.SkidPile.Z) < 3;
        if (nearPile && _pileLeft > 0 && _carried < 4)
        {
            _pileLeft--; _carried++; RebuildPile();
            Hud.Hint($"You take a skid ({_carried} carried). F again for more, or F away from the pile to lay one down.", 4);
            return;
        }
        int near = _skids.FindIndex(k => k.DistanceTo(X, Z) < 1.3f);
        if (near >= 0 && (_carried == 0 || nearPile)) { _skids.RemoveAt(near); _carried++; RebuildSkids(); return; }
        if (nearPile && _carried > 0) { _pileLeft++; _carried--; RebuildPile(); return; }
        if (_carried > 0)
        {
            // Laid as a rail ahead, pointing the way Kito faces: the log rolls along it.
            float fx = MathF.Sin(Yaw), fz = MathF.Cos(Yaw);
            _skids.Add(new Skid(X + fx * 0.6f, Z + fz * 0.6f, X + fx * 3.6f, Z + fz * 3.6f));
            _carried--;
            RebuildSkids();
            Tell("skid", "Skids are rails: lay two or three in a row, pointing the way the log should roll. A log lying across them rolls easily.", 8);
        }
        else Hud.Hint("No skids in hand: the pile is by the top of the chute.", 4);
    }

    private void RebuildSkids()
    {
        foreach (var c in _skidNodes.GetChildren()) c.QueueFree();
        foreach (var k in _skids)
            _skidNodes.AddChild(ForestProps.Skid(k, World.Course.GroundAt(k.X1, k.Z1), World.Course.GroundAt(k.X2, k.Z2)));
    }

    private void RebuildPile()
    {
        _pile?.QueueFree();
        _pile = ForestProps.Pile(_pileLeft, MathF.Atan2(L.Inland.X, L.Inland.Z));
        _pile.Position = new Vector3(L.SkidPile.X, World.Course.GroundAt(L.SkidPile.X, L.SkidPile.Z), L.SkidPile.Z);
        AddChild(_pile);
    }

    // ------------------------------------------------------------------ input

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Active) return;
        if (e is InputEventKey { Echo: false } k)
        {
            if (k.PhysicalKeycode == Key.Space) { Use(k.Pressed); return; }
            if (!k.Pressed) return;
            switch (k.PhysicalKeycode)
            {
                case Key.Q: _tool = _tool == Tool.Axe ? Tool.Lever : Tool.Axe; _hold = null; break;
                case Key.Key1: _tool = Tool.Axe; break;
                case Key.Key2: _tool = Tool.Lever; break;
                case Key.F: SkidAction(); break;
                case Key.B: BuildRaft?.Invoke(); break;
                case Key.E:
                    if (NearCanoe) Board?.Invoke();
                    else Hud.Hint("The canoe is drawn up on the bank downstream of the chute (E beside it).", 4);
                    break;
            }
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b && Input.MouseMode == Input.MouseModeEnum.Captured)
            Use(b.Pressed);
    }

    /// <summary>Press: start the swing or the strain. Release: strike or heave.</summary>
    public void Use(bool down)
    {
        if (down)
        {
            if (_focus == FocusKind.None || _hold != null || _strikeT > 0) return;
            if (_tool == Tool.Axe) _hold = (true, 0);
            else if (_focus == FocusKind.Log) _hold = (false, 0);
            else Hud.Hint("The lever is for moving logs. Q switches back to the axe.", 3);
        }
        else if (_hold is { } h)
        {
            _hold = null;
            if (h.Swing)
            {
                float q = Felling.SwingQuality(h.T / Felling.SwingPeriod, Assist);
                // The blow lands when the clip reaches it: play on from the wind-up and strike then.
                _kito.PlayFrom("AxeChop", _kito.ClipTime, 1.8f);
                _strikeT = 0.65f;
                _pendingStrike = q;
            }
            else Heave(MathF.Min(1, h.T / 0.9f));
        }
    }
    private float? _pendingStrike;
    public ChopResult? LastChop { get; private set; }

    // ------------------------------------------------------------------ per frame

    public override void _Process(double delta)
    {
        foreach (var v in _logViews.Values) v.Sync(); // logs live on when Kito isn't here (afloat, on the raft)
        if (!Active) return;
        float g = World.Course.GroundAt(X, Z);
        _kito.Position = new Vector3(X, g, Z);
        _kito.Rotation = new Vector3(0, Yaw, 0);
        if (_hold == null && _strikeT <= 0) FindFocus();
        if (_hold != null && _focus == FocusKind.None) _hold = null;
        _axe.Visible = _tool == Tool.Axe;
        _lever.Visible = _tool == Tool.Lever;

        // Body: the swing is scrubbed through AxeChop's wind-up; the blow plays on from there.
        if (_pendingStrike is float q && _kito.ClipTime >= StrikeAt) { _pendingStrike = null; Strike(q); }
        if (_hold is { Swing: true } hs)
        {
            float raise = MathF.Sin(MathF.PI * (hs.T / Felling.SwingPeriod % 1));
            _kito.Pose("AxeChop", SwingTop * raise);
            Hud.Meter(raise, MathF.Sin(MathF.PI * 0.43f), 1, "Release at the top of the swing");
        }
        else if (_hold is { Swing: false } hl)
        {
            float strain = MathF.Min(1, hl.T / 0.9f);
            _kito.Pose("PoleRaft", 0.5f * strain);
            Hud.Meter(strain, 0.95f, 1, "Heave!");
        }
        else
        {
            Hud.Meter(null);
            if (_strikeT <= 0)
            {
                string clip = _carried > 0 ? (_speed > 0.2f ? "CarryBoxWalk" : "CarryBoxIdle") : _speed > Walk + 0.4f ? "Run" : _speed > 0.2f ? "Walk" : "Idle";
                _kito.Play(clip, 0.2f);
            }
        }

        // Where a bucking cut would go.
        if (_focus == FocusKind.Log && _tool == Tool.Axe && _focusLog is { } fl && CutAt(fl) is float cut)
        {
            var (ax, az) = fl.Axis; var start = fl.Ends().A;
            _cutMark.Visible = true;
            _cutMark.Transform = new Transform3D(new Basis(Vector3.Up, fl.Yaw) * new Basis(Vector3.Right, MathF.PI / 2).Scaled(Vector3.One * fl.R * 2.3f),
                new Vector3(start.X + ax * cut, fl.Y, start.Z + az * cut));
        }
        else _cutMark.Visible = false;

        int afloat = Logs.Count(l => l.State == LogState.Float), ashore = Logs.Count(l => l.State == LogState.Land && !l.Crown);
        Hud.SetPanel($"Tool: {(_tool == Tool.Axe ? "axe" : "lever")} (Q) · skids carried: {_carried} · logs ashore {ashore}, afloat {afloat}");
        string focusText = _focus switch
        {
            FocusKind.Tree when _focusSlot != null => $"{Species.All[_focusSlot.Tree.Species].Name}, {_focusSlot.Tree.Height:0} m, a {_focusSlot.Tree.Bole:0} m clear trunk. {Species.All[_focusSlot.Tree.Species].Note}",
            FocusKind.Limb => "The crown: chop to trim it off.",
            FocusKind.Log when _focusLog != null => $"{_focusLog.Info.Name} log, {_focusLog.Len:0.0} m. {(_tool == Tool.Axe ? "Chop to cut it here." : "Hold and release to heave.")}",
            _ => NearCanoe ? "E: back into the canoe" : "",
        };
        Hud.SetPrompt(focusText);
    }

    // ------------------------------------------------------------------ helpers

    private void AddLogView(LogBody log)
    {
        var v = new LogView { Name = $"Log_{log.Id}" };
        AddChild(v);
        v.Build(log);
        _logViews[log] = v;
    }

    private void Tell(string key, string text, double secs, bool repeat = false)
    {
        if (!repeat && !_told.Add(key)) return;
        Hud.Hint(text, secs);
    }

    private static float Dist(float ax, float az, float bx, float bz) => MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    /// <summary>A one-shot burst of particles: chips, leaves, dust, spray.</summary>
    private void Burst(Vector3 at, Color color, int count, float spread)
    {
        var p = new CpuParticles3D
        {
            Emitting = false, OneShot = true, Amount = Math.Max(1, count), Lifetime = 1.4f, Explosiveness = 0.95f,
            Direction = Vector3.Up, Spread = 70, InitialVelocityMin = 1.5f * spread * 0.5f, InitialVelocityMax = 3f * spread * 0.5f,
            Gravity = new Vector3(0, -6, 0), ScaleAmountMin = 0.6f, ScaleAmountMax = 1.4f,
            Mesh = new BoxMesh { Size = Vector3.One * 0.05f, Material = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.9f } },
            Position = at,
        };
        AddChild(p);
        p.Emitting = true;
        GetTree().CreateTimer(2.0).Timeout += p.QueueFree;
    }

    /// <summary>For scripted tests: one stroke of quality q at whatever is in focus. False when there's nothing to chop.</summary>
    public bool DemoStrike(float q)
    {
        FindFocus();
        if (_focus == FocusKind.None || (_focus == FocusKind.Tree && _focusSlot!.State != 0)) return false;
        if (_focus == FocusKind.Log && _tool != Tool.Axe) return false;
        var before = (_focus, _focusSlot, _focusLog, Logs.Count);
        Strike(q);
        _kito.PlayFrom("AxeChop", SwingTop, 1.8f);
        // Done when the thing in focus changed state (tree falling, crown off, log cut).
        if (before._focus == FocusKind.Tree && (before._focusSlot!.State != 0 || LastChop is ChopResult.NotchDone or ChopResult.WrongSide or ChopResult.FinishNotch)) return false;
        if (before._focus == FocusKind.Limb && before._focusSlot!.Log is { Crown: false }) return false;
        if (before._focus == FocusKind.Log && Logs.Count != before.Count) return false;
        return true;
    }

    public void DemoHeave(float strain) { FindFocus(); Heave(strain); }

    /// <summary>For captures: hold Kito in one moment of a clip (and stop the per-frame animation picking).</summary>
    public void DemoPose(string clip, float time) { _strikeT = 9999; _kito.Pose(clip, time, 0); }

    /// <summary>For scripted tests: a log already afloat (as if rolled down the chute).</summary>
    public void DemoAddFloating(LogBody log)
    {
        log.State = LogState.Float;
        Logs.Add(log);
        AddLogView(log);
    }

    /// <summary>For scripted tests: Kito stands at (x, z) facing (yaw), as if he had walked there.</summary>
    public void Teleport(float x, float z, float yaw) { X = x; Z = z; Yaw = yaw; }
    public IReadOnlyList<StandTree> Stand => _slots.Select(s => s.Tree).ToList();
    public bool Felled(int id) => _slots[id].State == 2;
}
