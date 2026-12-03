using System.Diagnostics;

namespace HPRemake.Game
{
    /// <summary>
    /// Running totals of a session's per-tick costs (milliseconds): the simulation step and actor read (SimRunner), audio
    /// events, the HUD script (every local and remote view, follow views included), level flow + network events, and the
    /// once-per-frame snapshot broadcast of a host. <see cref="Reset"/> starts a new measurement window.
    /// </summary>
    public sealed class SessionCost
    {
        static readonly double TickMs = 1000.0 / Stopwatch.Frequency;
        public int Ticks, Broadcasts;
        public double StepMs, ReadMs, AudioMs, HudMs, FlowNetMs, BroadcastMs;

        public void Add(SimRunner r, long audio, long hud, long flowNet)
        {
            Ticks++;
            if (r != null) { StepMs += r.LastStepMs; ReadMs += r.LastReadMs; }
            AudioMs += audio * TickMs; HudMs += hud * TickMs; FlowNetMs += flowNet * TickMs;
        }

        public void AddBroadcast(long t) { Broadcasts++; BroadcastMs += t * TickMs; }

        // PERF (backlog1): per rendered frame — actor presentation (ActorPresenter.Present), and on a client the snapshot
        // receive (delta decode + actor decode) and the interpolation sample; gen-0 collections in the window.
        public int Frames, Snapshots, Gc0Start = -1;
        public double PresentMs, ClientPoseMs, ClientSnapMs;

        public void AddFrame(double presentMs) { Frames++; PresentMs += presentMs; if (Gc0Start < 0) Gc0Start = System.GC.CollectionCount(0); }
        public void AddClientSnapshot(long t) { Snapshots++; ClientSnapMs += t * TickMs; }
        public void AddClientPose(long t) { ClientPoseMs += t * TickMs; }

        /// <summary>Per-frame averages (both roles).</summary>
        public string FrameString() => System.FormattableString.Invariant(
            $"frames {Frames}: present {(Frames > 0 ? PresentMs / Frames : 0):0.00} pose {(Frames > 0 ? ClientPoseMs / Frames : 0):0.00} snapin {(Frames > 0 ? ClientSnapMs / Frames : 0):0.00} ({Snapshots} snapshots) gc0 {(Gc0Start < 0 ? 0 : System.GC.CollectionCount(0) - Gc0Start)}");

        /// <summary>PERF round 2: the parts of the broadcast, the actor read and the presentation (<see cref="PerfDetail"/>).</summary>
        public string DetailString() => PerfDetail.Format(Broadcasts, Ticks, Frames);

        public void Reset()
        {
            PerfDetail.Reset();
            Ticks = Broadcasts = 0; StepMs = ReadMs = AudioMs = HudMs = FlowNetMs = BroadcastMs = 0;
            Frames = Snapshots = 0; PresentMs = ClientPoseMs = ClientSnapMs = 0; Gc0Start = System.GC.CollectionCount(0);
        }

        double Per(double v) => Ticks > 0 ? v / Ticks : 0;

        /// <summary>Per-tick averages; the broadcast is spread over the ticks it covered.</summary>
        public override string ToString() => System.FormattableString.Invariant(
            $"ticks {Ticks}: step {Per(StepMs):0.00} read {Per(ReadMs):0.00} audio {Per(AudioMs):0.00} hud {Per(HudMs):0.00} flow+net {Per(FlowNetMs):0.00} broadcast {Per(BroadcastMs):0.00} ({Broadcasts} snapshots) = {Per(StepMs + ReadMs + AudioMs + HudMs + FlowNetMs + BroadcastMs):0.00} ms/tick");
    }

    /// <summary>
    /// PERF round 2 (docs/milestones/PERF.md): wall-time parts of the host's per-frame and per-tick work, for the status
    /// log's <c>perf=</c> field (process-wide: one session runs at a time in a player). Timestamps only; no allocation.
    /// </summary>
    public static class PerfDetail
    {
        public const int BcActors = 0, BcPres = 1, BcJoin = 2, BcNet = 3, BcPred = 4, ReadSim = 5, ReadIndex = 6,
                         PresLoop = 7, PresChannels = 8, PresApply = 9, PresLights = 10, PresTransforms = 11, PresAnim = 12, PresLevel = 13,
                         CapSlots = 14, CapAmbient = 15, CapParticles = 16, CapHud = 17, CapEncode = 18, LevMove = 19, LevAnim = 20, LevLight = 21,
                         Count = 22;
        static readonly long[] _t = new long[Count];
        static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

        public static long Now() => Stopwatch.GetTimestamp();
        public static void Add(int part, long t0) => _t[part] += Stopwatch.GetTimestamp() - t0;
        public static void Reset() => System.Array.Clear(_t, 0, Count);
        static double Ms(int part, int n) => n > 0 ? _t[part] * TickMs / n : 0;

        public static string Format(int broadcasts, int ticks, int frames) =>
            System.FormattableString.Invariant($"bc enc {Ms(BcActors, broadcasts):0.000} pres {Ms(BcPres, broadcasts):0.000} join {Ms(BcJoin, broadcasts):0.000} net {Ms(BcNet, broadcasts):0.000} pred {Ms(BcPred, broadcasts):0.000}") +
            System.FormattableString.Invariant($" (cap slots {Ms(CapSlots, broadcasts):0.000} amb {Ms(CapAmbient, broadcasts):0.000} fx {Ms(CapParticles, broadcasts):0.000} hud {Ms(CapHud, broadcasts):0.000} code {Ms(CapEncode, broadcasts):0.000})") +
            System.FormattableString.Invariant($" | read sim {Ms(ReadSim, ticks):0.000} idx {Ms(ReadIndex, ticks):0.000}") +
            System.FormattableString.Invariant($" | present loop {Ms(PresLoop, frames):0.000} xf {Ms(PresTransforms, frames):0.000} anim {Ms(PresAnim, frames):0.000} level {Ms(PresLevel, frames):0.000} (move {Ms(LevMove, frames):0.000} anim {Ms(LevAnim, frames):0.000} light {Ms(LevLight, frames):0.000}) chan {Ms(PresChannels, frames):0.000} apply {Ms(PresApply, frames):0.000} lights {Ms(PresLights, frames):0.000}");
    }
}
