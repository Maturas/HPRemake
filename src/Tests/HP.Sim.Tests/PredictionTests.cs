using System.Diagnostics;
using System.IO.Compression;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Net;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.7 online prediction, engine-free core (docs/milestones/M4.7.md): a host world and a client mirror world of the
/// real Lev_Tut1 / Lev_Tut3, the client predicting its own co-op Harry (slot 1), connected by a simulated link with
/// latency, jitter and loss. Not the original (online co-op is the owner's addition).
/// </summary>
public class PredictionTests
{
    readonly ITestOutputHelper _o;
    public PredictionTests(ITestOutputHelper o) { _o = o; }
    const float Dt = SimHost.TickSeconds;

    // ---------------------------------------------------------------------------------------------- HP1 rules (test copy)

    /// <summary>
    /// HP1 rule (the Unity integration uses the same, see M4.7 §8): a Harry is predicted while the player controls him on
    /// foot; cut-scenes, lessons, chess, frozen/dying states and spectating a player-1-only section are the host's.
    /// </summary>
    public static bool Hp1CanPredict(PlayerPawn p) =>
        !p.bSoloSpectator && (p.IsInState("PlayerWalking") || p.IsInState("playeraiming") || p.IsInState("FallingMount") ||
                              p.IsInState("Mounting") || p.IsInState("MountFinish") || p.IsInState("Hit") || p.IsInState("PickingUpWizardCard"));

    /// <summary>HP1 rule: owned actors that are not part of the player's own motion (HUD, narrator) are never predicted.</summary>
    /// A camera target (HPBase.CamTarget) follows the first player Harry (CamTarget.seeking.startup), which for a co-op
    /// Harry is player 1's: it is predicted only when it follows one of the client's own Harrys.
    public static Func<Actor, bool> Hp1Exclude(IReadOnlyList<int> slots) => a =>
        a.IsA("HUD") || a.IsA("Narrator") || a.IsA("baseHud") || a.IsA("baseDialog") ||
        (a is HP.Game.HP1.HPBase.CamTarget ct && !(ct.P is PlayerPawn pp && slots.Contains(pp.PlayerIndex)));

    // ---------------------------------------------------------------------------------------------- set-up

    sealed class Pair
    {
        public World Host, Mirror;
        public SimHost HostSim;
        public ClientPredictor Client;
        public List<Actor> HostSet = new();
        public readonly int[] ClientSlots = { 1 };
    }

    static Pair Setup(string map, bool ownCamera = true)
    {
        var host = M41SystemsTests.LoadTut3(out _, map);
        var hs = new SimHost(host) { PlayerClass = typeof(Harry) };
        Assert.True(hs.AddPlayer(1), "co-op Harry spawned");
        if (ownCamera) GiveOwnCamera(host, (Harry)hs.PawnOf(1), (Harry)hs.PawnOf(0));
        for (int i = 0; i < 30; i++) { host.SetInput(0, InputFrame.Empty); host.SetInput(1, InputFrame.Empty); host.Tick(Dt); }
        // CamTarget.seeking.startup (its state code, run on its first ticks) binds it to the first player Harry: rebind.
        if (ownCamera && hs.PawnOf(1) is Harry ch && ch.StandardTarget != null) ch.StandardTarget.P = ch;
        var game = TestData.RequireHP1();
        var mirror = Hp1Classes.LoadLevel(game, Tut1.Registry(), map);
        mirror.BeginPlay();
        foreach (var o in host.Options) mirror.Options.Add(o);
        var p = new Pair { Host = host, HostSim = hs, Mirror = mirror };
        p.Client = new ClientPredictor(mirror, p.ClientSlots) { CanPredict = Hp1CanPredict, Exclude = Hp1Exclude(p.ClientSlots) };
        p.Client.Seed(Snapshot.Save(host));
        return p;
    }

    /// <summary>What the Unity adapter does for a co-op Harry (HPSimulation.GiveOwnCamera, co-op, not the original): a
    /// camera of the level camera's class owned by the pawn, following it.</summary>
    static void GiveOwnCamera(World w, Harry pawn, Harry lead)
    {
        var shared = lead.ViewTarget as HP.Game.HP1.HPBase.BaseCam;
        if (shared == null) return;
        var back = Coords.FromRotation(pawn.Rotation).XAxis * -80f;
        var cam = (HP.Game.HP1.HPBase.BaseCam)w.SpawnActor(shared.GetType(), pawn, Name.None, pawn.Location + back + new Vector(0f, 0f, 60f), pawn.Rotation, null);
        if (cam == null) return;
        cam.P = pawn;
        pawn.ViewTarget = cam;
        pawn.Cam = cam;
        // The camera aims at the pawn's CamTarget (BaseCam.GeneralStationaryModeCamera: P.StandardTarget), which follows the
        // first player Harry it found (CamTarget.seeking.startup = player 1's for a co-op Harry). Not the original (co-op):
        // point it at its own pawn too — the Unity adapter's GiveOwnCamera does not yet (reported, M4.7 §8).
        if (pawn.StandardTarget != null) pawn.StandardTarget.P = pawn;
    }

    byte[] HostSetState(Pair p)
    {
        PredictedSet.Build(p.Host, p.ClientSlots, p.HostSet, p.Client.Exclude);
        return Snapshot.SaveActorSet(p.Host, p.HostSet);
    }

    // Scripted players: walk, turn, stop, jump (a deterministic function of the tick, so the host knows the truth).
    static DeviceInput ClientScript(int t)
    {
        var d = new DeviceInput();
        int phase = (t / 90) % 8;
        d.aForward = phase == 3 ? 0f : phase == 6 ? -1f : 1f;
        d.aTurn = phase == 1 ? 0.6f : phase == 4 ? -0.8f : 0f;
        d.MouseX = phase == 5 ? 3f : 0f;
        if (t % 170 == 0) { d.Buttons |= DeviceButtons.Jump; d.Pressed |= DeviceButtons.Jump; }
        // No Run/walk button: Harry.TweenToRunning with bIsWalking recurses through Engine.Pawn.TweenToWalking (stack overflow,
        // the original's script has the same cycle; reported to the sim agent).
        return d;
    }

    static DeviceInput HostScript(int t)
    {
        var d = new DeviceInput { aForward = (t / 100) % 3 == 2 ? 0f : 1f, aTurn = (t / 60) % 4 == 0 ? -0.7f : 0f };
        if (t % 230 == 0) { d.Buttons |= DeviceButtons.Jump; d.Pressed |= DeviceButtons.Jump; }
        return d;
    }

    // ---------------------------------------------------------------------------------------------- 1. determinism of the subset tick

    /// <summary>
    /// Zero latency, same inputs: the client's predicted tick of its own set gives the host's bytes for that set on (almost)
    /// every tick. Mismatches can only come from what the host's other actors do to the set (host player bumping, RNG
    /// draws of Harry's idle code) — reported with the first differing field.
    /// </summary>
    [SkippableTheory]
    [InlineData("Lev_Tut1")]
    [InlineData("Lev_Tut3")]
    public void PredictedTickMatchesHostTick(string map)
    {
        var p = Setup(map);
        var c = p.Client;
        _o.WriteLine($"{map}: predicted set = {string.Join(", ", c.Set.Select(a => a.ClassName + "#" + a.ActorId))}; host player 0 view target {p.HostSim.PawnOf(0).ViewTarget?.ClassName}#{p.HostSim.PawnOf(0).ViewTarget?.ActorId}");
        int start = c.Tick, mism = 0, n = 1200, posMism = 0;
        var env = new List<EnvActorState>();
        var diag = new List<string>();
        var freeDiag = new List<string>();
        int free = 0;
        for (int k = 1; k <= n; k++)
        {
            int t = start + k;
            var ci = ClientScript(t);
            c.PredictTick(new[] { ci });
            p.Host.SetInput(0, InputMapping.ToUE1(HostScript(t), Dt));
            p.Host.SetInput(1, InputMapping.ToUE1(ci, Dt));
            p.Host.Tick(Dt);
            var hb = HostSetState(p);
            var mirrorPawn = c.Set.OfType<PlayerPawn>().First();
            var hostPawn = p.HostSim.PawnOf(1);
            if (mirrorPawn.Location != hostPawn.Location) posMism++;
            if (!Snapshot.SameState(Snapshot.SaveActorSet(c.Mirror, c.Set.ToList()), hb))
            {
                string near = Near(p.Host, hostPawn);
                if (near.Length == 0) { free++; if (freeDiag.Count < 4) freeDiag.Add($"tick {t}: " + FirstDiff(p.Host, p.HostSet, hb, c)); }
                else if (diag.Count < 3) diag.Add($"tick {t}: " + FirstDiff(p.Host, p.HostSet, hb, c) + " | near: " + near);
            }
            EnvironmentSync.Capture(p.Host, env);
            if (c.Reconcile(t, hb, env, true)) mism++;
        }
        _o.WriteLine($"{map}: {n} ticks, mispredicted {mism} ({100.0 * mism / n:F1} %), pawn position differed before reconcile on {posMism}; {c.Stats}");
        foreach (var d in diag) _o.WriteLine("misprediction in contact " + d);
        foreach (var d in freeDiag) _o.WriteLine("misprediction in the open " + d);
        _o.WriteLine($"{map}: mispredictions with no other colliding actor within 20 uu: {free}");
        Report($"{map} zero latency: {n} ticks, mispredicted {mism} ({100.0 * mism / n:F1} %), {free} of them away from other actors; {c.Stats}");
        // Walking in the open is exact; what is left comes from the host's other actors (NPCs, movers, player 1, music events).
        Assert.True(free <= n / 100, $"mispredictions away from other actors: {free}");
        Assert.True(c.Stats.MaxCorrection < 16f, $"correction {c.Stats.MaxCorrection}");
    }

    /// <summary>Diagnostics: which actor/field of the set differs between the host and the prediction.</summary>
    internal static string FirstDiff(World host, List<Actor> hostSet, byte[] hostBytes, ClientPredictor c)
    {
        var diffs = new List<string>();
        foreach (var h in hostSet)
        {
            var m = c.Mirror.Actors.FirstOrDefault(a => a.ActorId == h.ActorId);
            if (m == null) { diffs.Add($"{h.ClassName}#{h.ActorId} missing in mirror"); continue; }
            if (h.GetStateName() != m.GetStateName()) diffs.Add($"{h.ClassName}.state {h.GetStateName()} vs {m.GetStateName()}");
            if (h.CodePC != m.CodePC || h.LatentAction != m.LatentAction || string.Join(",", h.DisabledProbes) != string.Join(",", m.DisabledProbes) || (h.CodeNode == null) != (m.CodeNode == null))
                diffs.Add($"{h.ClassName}.frame pc {h.CodePC}/{m.CodePC} latent {h.LatentAction}/{m.LatentAction} probes [{string.Join(",", h.DisabledProbes)}]/[{string.Join(",", m.DisabledProbes)}]");
            foreach (var f in Snapshot.Layout.For(h.GetType()).Fields)
            {
                string a = Show(f.GetValue(h)), b = Show(f.GetValue(m));
                if (a != b) diffs.Add($"{h.ClassName}.{f.Name} host {a} / client {b}");
            }
        }
        if (host.TimeFixed != c.Mirror.TimeFixed || host.FrameCount != c.Mirror.FrameCount || host.Ticked != c.Mirror.Ticked)
            diffs.Add($"clock host {host.FrameCount}/{host.TimeFixed}/{host.Ticked} client {c.Mirror.FrameCount}/{c.Mirror.TimeFixed}/{c.Mirror.Ticked}");
        return diffs.Count == 0 ? "no field differs (frame/clock)" : string.Join("; ", diffs.Take(12)) + (diffs.Count > 12 ? $" (+{diffs.Count - 12})" : "");
    }

    static string Near(World w, Actor h) => string.Join(", ", w.Actors.Where(a => a != h && a.bCollideActors && !a.bDeleteMe && a.Owner != h)
        .Select(a => (a, d: (a.Location - h.Location).Size2D() - a.CollisionRadius - h.CollisionRadius)).Where(x => x.d < 20f)
        .Select(x => $"{x.a.ClassName}#{x.a.ActorId} gap {x.d:F1} block {x.a.bBlockPlayers}"));

    static string Show(object v) => v switch
    {
        null => "null",
        Actor a => a.ClassName + "#" + a.ActorId + (a.bDeleteMe ? "(deleted)" : ""),
        float f => BitConverter.SingleToInt32Bits(f).ToString("x8") + "(" + f.ToString("R") + ")",
        System.Collections.IEnumerable e when v is not string => "[" + string.Join(",", e.Cast<object>().Select(Show)) + "]",
        _ => v.ToString(),
    };

    // ---------------------------------------------------------------------------------------------- 2. latency, jitter, loss

    sealed class Link<T>
    {
        readonly Random _r;
        readonly double _lat, _jit, _loss;
        readonly List<(double at, T msg)> _q = new();
        public int Sent, Lost;
        public Link(int seed, double latencyMs, double jitterMs, double loss) { _r = new Random(seed); _lat = latencyMs; _jit = jitterMs; _loss = loss; }
        public void Send(double now, T m)
        {
            Sent++;
            if (_r.NextDouble() < _loss) { Lost++; return; }
            _q.Add((now + _lat + (_r.NextDouble() * 2 - 1) * _jit, m));
        }
        public IEnumerable<T> Due(double now)
        {
            var due = _q.Where(x => x.at <= now).OrderBy(x => x.at).ToList();
            _q.RemoveAll(x => x.at <= now);
            return due.Select(x => x.msg);
        }
    }

    sealed record InputPacket(int[] Ticks, DeviceInput[] Frames);
    sealed record StatePacket(int Tick, byte[] Set, List<EnvActorState> Env, int Margin, int NewestInput);

    public sealed class NetRunResult
    {
        public int HostTicks, ClientTicks, Substituted, LateCarried, Snaps, Jumps;
        public double MaxExcessPerFrame, MaxExcessHandOver, AvgLeadTicks, MispredictPct, HostMsPerTick, SetSaveMs, XorDeflateBytes;
        public PredictionStats Stats;
        /// <summary>Forward presses after a stop / those the predicted Harry did not react to on the same tick.</summary>
        public int InputPresses, InputLatencyTicks;
    }

    /// <summary>
    /// Acceptance (M4.7 §6): 100 ms RTT (50 ms each way) ± 15 ms jitter, 5 % loss both ways, 60 s, the client walking,
    /// turning, running and jumping while the host's own player moves too.
    /// </summary>
    [SkippableTheory]
    [InlineData("Lev_Tut1")]
    [InlineData("Lev_Tut3")]
    public void ClientPlaysWithLocalFeelAt100msRtt(string map)
    {
        var r = RunNet(map, 50, 15, 0.05, 60, hostSpeed: 1.0);
        Assert.True(r.InputPresses >= 4, $"presses {r.InputPresses}");
        Assert.Equal(0, r.InputLatencyTicks);                         // own Harry reacts on the tick of the input
        // Mispredictions come from contact with what the host moves (NPCs, movers, player 1); they must stay invisible.
        Assert.True(r.MispredictPct <= 25.0, $"mispredicted {r.MispredictPct:F1} %");
        Assert.True(r.MaxExcessPerFrame <= 4.0, $"visible snap: {r.MaxExcessPerFrame:F2} uu in one frame beyond the motion");
        Assert.True(r.Substituted <= r.HostTicks / 100, $"host substituted {r.Substituted} of {r.HostTicks} frames");
        Assert.True(r.Snaps <= r.Stats.Followed, "snaps only at hand-overs from host-driven control");
    }

    /// <summary>Host speed with clients: a host that only manages 54 Hz slows its client down instead of piling up input.</summary>
    [SkippableFact]
    public void SlowHostSlowsTheClient()
    {
        var r = RunNet("Lev_Tut3", 50, 15, 0.05, 30, hostSpeed: 0.9);
        Assert.True(r.ClientTicks < r.HostTicks + 40, $"client ran away: {r.ClientTicks} vs host {r.HostTicks}");
        Assert.True(r.Substituted <= r.HostTicks / 50, $"host substituted {r.Substituted}");
    }

    /// <summary>Harsher link (200 ms RTT ± 40 ms, 10 % loss): still no snaps, everything corrected.</summary>
    [SkippableFact]
    public void BadLinkStillConverges()
    {
        var r = RunNet("Lev_Tut1", 100, 40, 0.10, 30, hostSpeed: 1.0);
        Assert.True(r.MaxExcessPerFrame <= 8.0, $"snap {r.MaxExcessPerFrame:F2}");
        Assert.True(r.MispredictPct <= 15.0, $"mispredicted {r.MispredictPct:F1} %");
    }

    NetRunResult RunNet(string map, double oneWayMs, double jitterMs, double loss, int seconds, double hostSpeed)
    {
        var p = Setup(map);
        var c = p.Client;
        c.Smoother.MaxStep = 3f;   // the HP1 presentation adapter's per-frame correction cap
        var offStates = new Dictionary<string, int>();
        c.CanPredict = pp => { bool ok = Hp1CanPredict(pp); if (!ok) { var n = pp.GetStateName().Text ?? "None"; offStates[n] = offStates.GetValueOrDefault(n) + 1; } return ok; };
        var up = new Link<InputPacket>(11, oneWayMs, jitterMs, loss);
        var down = new Link<StatePacket>(23, oneWayMs, jitterMs, loss);
        var hostBuf = new HostInputBuffer();
        var lead = new LeadController();
        var env = new List<EnvActorState>();
        var res = new NetRunResult();
        double tick = 1000.0 / 60.0;
        double hostPeriod = tick / hostSpeed;
        double now = 0, end = seconds * 1000.0;
        double nextHost = hostPeriod, nextClient = tick;
        int hostTick = (int)p.Host.FrameCount;
        int ackedInput = c.Tick;
        int hold = 0, lastFollowed = 0, handOver = 0;
        var substTicks = new List<int>();
        long hostTime = 0, saveTime = 0;
        int leadSamples = 0; double leadSum = 0;
        byte[] prevSet = null; long xorBytes = 0; int xorN = 0;
        var mirrorPawn = c.Set.OfType<PlayerPawn>().First();
        Vector prevDraw = c.DrawLocation(mirrorPawn), prevSim = mirrorPawn.Location;
        // Start: the client predicts a first lead (one-way latency + 2 ticks) at once.
        int initialLead = (int)Math.Ceiling(oneWayMs / tick) + 2;
        for (int k = 0; k < initialLead; k++) c.PredictTick(new[] { ClientScript(c.Tick + 1) });

        while (now < end)
        {
            now = Math.Min(nextHost, nextClient);
            // deliveries
            foreach (var ip in up.Due(now))
                for (int k = 0; k < ip.Ticks.Length; k++) hostBuf.Put(ip.Ticks[k], ip.Frames[k]);
            foreach (var sp in down.Due(now))
            {
                if (sp.NewestInput > ackedInput) ackedInput = sp.NewestInput;
                lead.Report(sp.Margin);
                lead.ReportHostTick(sp.Tick, now / 1000.0);
                c.Reconcile(sp.Tick, sp.Set, sp.Env, true);
            }
            if (now >= nextHost)
            {
                nextHost += hostPeriod;
                int t = hostTick + 1;
                var f1 = hostBuf.Consume(t, out bool subst);
                if (subst && substTicks.Count < 40) substTicks.Add(res.HostTicks);
                p.Host.SetInput(0, InputMapping.ToUE1(HostScript(t), Dt));
                p.Host.SetInput(1, InputMapping.ToUE1(f1, Dt));
                long h0 = Stopwatch.GetTimestamp();
                p.Host.Tick(Dt);
                hostTime += Stopwatch.GetTimestamp() - h0;
                hostTick = t;
                res.HostTicks++;
                long s0 = Stopwatch.GetTimestamp();
                var set = HostSetState(p);
                saveTime += Stopwatch.GetTimestamp() - s0;
                if (prevSet != null && prevSet.Length == set.Length && xorN < 600)
                {
                    var x = new byte[set.Length];
                    for (int i = 0; i < x.Length; i++) x[i] = (byte)(set[i] ^ prevSet[i]);
                    xorBytes += Deflated(x); xorN++;
                }
                prevSet = set;
                EnvironmentSync.Capture(p.Host, env, a => a.bDeleteMe);
                down.Send(now, new StatePacket(t, set, new List<EnvActorState>(env), hostBuf.LastMargin, hostBuf.NewestTick));
            }
            if (now >= nextClient)
            {
                nextClient += tick * lead.IntervalScale;
                if (hold > 0) { hold--; continue; }
                int jump = lead.Jump;
                int steps = 1;
                if (jump > 0) { steps += jump; lead.ResetAfterJump(jump); res.Jumps++; }
                else if (jump < 0) { hold = -jump; lead.ResetAfterJump(jump); res.Jumps++; continue; }
                for (int s = 0; s < steps; s++)
                {
                    int t = c.Tick + 1;
                    var before = mirrorPawn.Location;
                    var ci = ClientScript(t);
                    c.PredictTick(new[] { ci });
                    res.ClientTicks++;
                    // A gather freeze deliberately blocks the forward press. Other presses react on the same tick.
                    if (ci.aForward != 0f && ClientScript(t - 1).aForward == 0f && c.Predicting)
                    {
                        res.InputPresses++;
                        if (!mirrorPawn.bCoopGatherFrozen && mirrorPawn.Acceleration.Size() == 0f) res.InputLatencyTicks++;
                    }
                }
                // send the unacked frames (≤ 16)
                int from = Math.Max(ackedInput + 1, c.Tick - 15);
                var ticks = new List<int>(); var frames = new List<DeviceInput>();
                for (int t = from; t <= c.Tick; t++) if (c.Timelines[1].TryGet(t, out var f)) { ticks.Add(t); frames.Add(f); }
                up.Send(now, new InputPacket(ticks.ToArray(), frames.ToArray()));
                // presentation frame
                c.Smoother.Advance((float)(tick / 1000.0));
                mirrorPawn = c.Set.OfType<PlayerPawn>().FirstOrDefault() ?? mirrorPawn;
                var draw = c.DrawLocation(mirrorPawn);
                double excess = (draw - prevDraw).Size() - (mirrorPawn.Location - prevSim).Size();
                // Normal play: frames while predicting, not within 0.5 s of a hand-over from host-driven (cut-scene) control.
                if (c.Stats.Followed != lastFollowed) { lastFollowed = c.Stats.Followed; handOver = 30; }
                if (handOver > 0) { handOver--; res.MaxExcessHandOver = Math.Max(res.MaxExcessHandOver, excess); }
                else if (c.Predicting) res.MaxExcessPerFrame = Math.Max(res.MaxExcessPerFrame, excess);
                prevDraw = draw; prevSim = mirrorPawn.Location;
                leadSum += c.Tick - hostTick; leadSamples++;
            }
        }
        res.Substituted = hostBuf.Substituted;
        res.LateCarried = hostBuf.LateCarried;
        res.Snaps = c.Smoother.Snaps;
        res.Stats = c.Stats;
        res.AvgLeadTicks = leadSum / Math.Max(1, leadSamples);
        res.MispredictPct = 100.0 * c.Stats.Mismatches / Math.Max(1, c.Stats.Reconciles);
        res.HostMsPerTick = hostTime * 1000.0 / Stopwatch.Frequency / Math.Max(1, res.HostTicks);
        res.SetSaveMs = saveTime * 1000.0 / Stopwatch.Frequency / Math.Max(1, res.HostTicks);
        res.XorDeflateBytes = xorN == 0 ? 0 : (double)xorBytes / xorN;
        string line = $"{map} {oneWayMs}±{jitterMs} ms one way, loss {loss:P0}, host {hostSpeed:P0} speed, {seconds} s: host {res.HostTicks} ticks " +
                      $"({res.HostMsPerTick:F3} ms/tick full world), client {res.ClientTicks} ticks, lead avg {res.AvgLeadTicks:F1} ticks (margin {lead.Margin:F1}, " +
                      $"target {lead.Target:F1}, jumps {res.Jumps}); host substituted {res.Substituted}, late-carried {res.LateCarried}, received {hostBuf.Received}, " +
                      $"up lost {up.Lost}/{up.Sent}, down lost {down.Lost}/{down.Sent}; mispredicted {res.MispredictPct:F1} % of reconciles; " +
                      $"max excess per frame {res.MaxExcessPerFrame:F2} uu (hand-overs {res.MaxExcessHandOver:F2}), snaps {res.Snaps}, smoother corrections {c.Smoother.Corrections}; " +
                      $"set save on host {res.SetSaveMs:F3} ms, set {c.Stats.SetBytes} B raw, XOR+deflate vs previous tick {res.XorDeflateBytes:F0} B; env {env.Count} actors; " +
                      $"host rate {lead.HostRate:F1}/s; substituted at host ticks (run-relative) {string.Join(",", substTicks)}; not predicted in states: {string.Join(", ", offStates.Select(kv => kv.Key + " x" + kv.Value))}\n  {c.Stats}\n  big corrections: {string.Join(", ", c.Stats.BigCorrections.Select(b => $"@{b.Tick} {b.Distance:F1}{(b.Teleported ? " teleport" : "")}"))}";
        _o.WriteLine(line);
        Report(line);
        return res;
    }

    static int Deflated(byte[] x)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Fastest, true)) z.Write(x, 0, x.Length);
        return (int)ms.Length;
    }

    static void Report(string line)
    {
        try
        {
            var dir = TestData.Work("m4_7");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "prediction_runs.txt"), DateTime.Now.ToString("s") + " " + line + Environment.NewLine);
        }
        catch (Exception) { }
    }

    // ---------------------------------------------------------------------------------------------- 3. cost

    /// <summary>Resimulation cost per tick on both maps vs the host's full-world tick (reported, loose bound).</summary>
    [SkippableTheory]
    [InlineData("Lev_Tut1")]
    [InlineData("Lev_Tut3")]
    public void ResimulationCost(string map)
    {
        var p = Setup(map);
        var c = p.Client;
        for (int k = 1; k <= 120; k++) c.PredictTick(new[] { ClientScript(c.Tick + 1) }); // warm-up
        // Force corrections: reconcile with a stale host state 8 ticks back every time (worst case: every snapshot mispredicted).
        var sw = new Stopwatch();
        var hostBytes = new List<(int t, byte[] b)>();
        int t0 = (int)p.Host.FrameCount;
        for (int k = 1; k <= 600; k++)
        {
            int t = t0 + k;
            p.Host.SetInput(0, InputMapping.ToUE1(HostScript(t), Dt));
            p.Host.SetInput(1, InputMapping.ToUE1(ClientScript(t), Dt));
            p.Host.Tick(Dt);
            hostBytes.Add((t, HostSetState(p)));
        }
        // Fresh client mirror at the host's start, then: predict 8 ahead, reconcile with a perturbed host state → replay 8.
        var q = Setup(map);
        var cc = q.Client;
        long restore = 0, replays = 0, full = 0;
        int corrections = 0;
        var swAll = Stopwatch.StartNew();
        for (int k = 1; k <= 300; k++)
        {
            cc.PredictTick(new[] { ClientScript(cc.Tick + 1) });
        }
        // Each correction: restore the set for tick T and replay 8 ticks (measured inside ClientPredictor).
        var st0 = cc.Stats.CorrectTime;
        int baseTick = cc.Tick;
        for (int k = 0; k < 100; k++)
        {
            for (int s = 0; s < 8; s++) cc.PredictTick(new[] { ClientScript(cc.Tick + 1) });
            // a host state that differs (Harry nudged by 1 uu) for tick Tick-8
            var w = cc.Mirror;
            var pawn = cc.Set.OfType<PlayerPawn>().First();
            var saved = Snapshot.SaveActorSet(w, cc.Set.ToList());
            pawn.Location = pawn.Location + new Vector(0.5f, 0f, 0f);
            var nudged = Snapshot.SaveActorSet(w, cc.Set.ToList());
            Snapshot.RestoreActorSet(w, saved, false, new List<Actor>());
            // pretend the host sent the nudged state for the current tick minus 8
            var ring = nudged;
            // reconcile against tick (Tick) itself is not a replay; use Tick-8 by temporarily rewinding: the predictor needs a host
            // state for that tick — we pass the nudged current one under an old tick number (only cost is measured here).
            if (cc.Reconcile(cc.Tick - 8, ring)) corrections++;
        }
        swAll.Stop();
        // Host side full tick for comparison.
        var hostSw = Stopwatch.StartNew();
        for (int k = 0; k < 300; k++) { q.Host.SetInput(0, InputMapping.ToUE1(HostScript(k), Dt)); q.Host.Tick(Dt); }
        double hostMs = hostSw.Elapsed.TotalMilliseconds / 300;
        // Full-world rollback for comparison (option A/B): Snapshot.Restore + 8 full ticks.
        var snap = Snapshot.Save(q.Host);
        var fsw = Stopwatch.StartNew();
        for (int k = 0; k < 5; k++)
        {
            Snapshot.Restore(q.Host, snap);
            for (int s = 0; s < 8; s++) { q.Host.SetInput(0, InputMapping.ToUE1(HostScript(s), Dt)); q.Host.Tick(Dt); }
        }
        double fullMs = fsw.Elapsed.TotalMilliseconds / 5;
        var S = cc.Stats;
        string line = $"{map} cost: predicted tick (own set, incl. state save) {(S.PredictTime + S.SaveTime) * 1000.0 / Stopwatch.Frequency / S.PredictedTicks:F3} ms " +
                      $"(tick {S.PredictMsPerTick:F3} + save {S.SaveTime * 1000.0 / Stopwatch.Frequency / S.PredictedTicks:F3}); " +
                      $"correction (restore + replay {S.MaxReplay} ticks) {S.CorrectMsPerCorrection:F3} ms = {S.CorrectMsPerTick:F3} ms per replayed tick; " +
                      $"corrections {corrections}; set {cc.Set.Count} actors, {S.SetBytes} B; " +
                      $"host full-world tick {hostMs:F3} ms; full-world rollback of 8 ticks (restore + 8 ticks) {fullMs:F1} ms";
        _o.WriteLine(line);
        Report(line);
        Assert.True(corrections >= 90);
        Assert.True(S.CorrectMsPerCorrection < fullMs, "set rollback must be cheaper than full-world rollback");
    }

    // ---------------------------------------------------------------------------------------------- 4. units

    [Fact]
    public void HostInputBufferSubstitutesAndCarriesPresses()
    {
        var b = new HostInputBuffer();
        b.Put(10, new DeviceInput { aForward = 1f });
        var f = b.Consume(10, out bool sub);
        Assert.False(sub); Assert.Equal(1f, f.aForward);
        f = b.Consume(11, out sub);                      // missing: last axes, no presses
        Assert.True(sub); Assert.Equal(1f, f.aForward); Assert.Equal(DeviceButtons.None, f.Pressed);
        b.Put(11, new DeviceInput { aForward = 1f, Pressed = DeviceButtons.Jump, Buttons = DeviceButtons.Jump, MouseX = 5 }); // late
        b.Put(11, new DeviceInput { aForward = 1f, Pressed = DeviceButtons.Jump });   // redundant copy: carried once only
        b.Put(12, new DeviceInput { aForward = 0.5f });
        f = b.Consume(12, out sub);
        Assert.False(sub); Assert.Equal(DeviceButtons.Jump, f.Pressed); Assert.Equal(5f, f.MouseX); Assert.Equal(0.5f, f.aForward);
        f = b.Consume(13, out sub);
        Assert.True(sub); Assert.Equal(DeviceButtons.None, f.Pressed);
        Assert.Equal(1, b.LateCarried);
        Assert.Equal(2, b.Substituted);
        b.Put(20, default);
        b.Consume(14, out _);
        Assert.Equal(6, b.LastMargin);
    }

    [Fact]
    public void LeadControllerSpeedsUpWhenLateAndSlowsWhenEarly()
    {
        var l = new LeadController();
        for (int i = 0; i < 50; i++) l.Report(0);
        Assert.True(l.IntervalScale < 1f);
        var e = new LeadController();
        for (int i = 0; i < 50; i++) e.Report(8);
        Assert.True(e.IntervalScale > 1f);
        var far = new LeadController();
        for (int i = 0; i < 50; i++) far.Report(-30);
        Assert.True(far.Jump > 0);
    }

    [Fact]
    public void SmootherDecaysAndSnapsBigCorrections()
    {
        var s = new CorrectionSmoother();
        s.Add(1, new Vector(10, 0, 0), Vector.Zero, default, default, default, default, false);
        Assert.Equal(10f, s.Get(1).Location.X);
        float prev = 10f, maxStep = 0f;
        for (int i = 0; i < 60; i++) { s.Advance(1f / 60f); float x = s.Get(1).Location.X; maxStep = Math.Max(maxStep, prev - x); prev = x; }
        Assert.True(prev < 0.01f);
        Assert.True(maxStep < 1.6f, $"step {maxStep}");
        s.Add(2, new Vector(500, 0, 0), Vector.Zero, default, default, default, default, false);
        Assert.Equal(0f, s.Get(2).Location.X);
        Assert.Equal(1, s.Snaps);
    }

    /// <summary>The per-step cap (M4.7 low-fps drawn snap): at 30 Hz steps a 60 uu correction never moves more than 3 uu a frame.</summary>
    [Fact]
    public void SmootherMaxStepCapsTheDrawnJumpAtLowFrameRates()
    {
        var s = new CorrectionSmoother { MaxStep = 3f };
        s.Add(1, new Vector(60, 0, 0), Vector.Zero, default, default, default, default, false);
        float prev = 60f, maxStep = 0f;
        int frames = 0;
        while (s.Get(1).Location.X > 0.01f && frames < 200) { s.Advance(1f / 30f); float x = s.Get(1).Location.X; maxStep = Math.Max(maxStep, prev - x); prev = x; frames++; }
        Assert.True(maxStep <= 3.0001f, $"step {maxStep}");
        Assert.InRange(frames, 20, 60);
    }

    [Fact]
    public void InputTimelineKeepsTheLast256Ticks()
    {
        var tl = new InputTimeline();
        for (int t = 0; t < 600; t++) tl.Set(t, new DeviceInput { aForward = t });
        Assert.True(tl.TryGet(599, out var f)); Assert.Equal(599f, f.aForward);
        Assert.True(tl.TryGet(344, out _));
        Assert.False(tl.TryGet(343, out _));
    }
}
