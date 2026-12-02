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

        public void Reset()
        {
            Ticks = Broadcasts = 0; StepMs = ReadMs = AudioMs = HudMs = FlowNetMs = BroadcastMs = 0;
            Frames = Snapshots = 0; PresentMs = ClientPoseMs = ClientSnapMs = 0; Gc0Start = System.GC.CollectionCount(0);
        }

        double Per(double v) => Ticks > 0 ? v / Ticks : 0;

        /// <summary>Per-tick averages; the broadcast is spread over the ticks it covered.</summary>
        public override string ToString() => System.FormattableString.Invariant(
            $"ticks {Ticks}: step {Per(StepMs):0.00} read {Per(ReadMs):0.00} audio {Per(AudioMs):0.00} hud {Per(HudMs):0.00} flow+net {Per(FlowNetMs):0.00} broadcast {Per(BroadcastMs):0.00} ({Broadcasts} snapshots) = {Per(StepMs + ReadMs + AudioMs + HudMs + FlowNetMs + BroadcastMs):0.00} ms/tick");
    }
}
