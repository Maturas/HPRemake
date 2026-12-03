using System;
using System.Collections.Generic;
using System.Diagnostics;
using HP.Sim.Engine;

namespace HP.Sim.Net
{
    /// <summary>
    /// Not the original (M4.7 §3): which actors a client predicts for its players — each pawn, its view target (the
    /// follow camera, unless a player of another machine views through it too) and every actor they own, transitively (camera target, wand, blob shadow, a spell they cast),
    /// minus what the game rule excludes. In world-list order (= tick order).
    /// </summary>
    public static class PredictedSet
    {
        public static void Build(World w, IReadOnlyList<int> slots, List<Actor> into, Func<Actor, bool> exclude = null)
        {
            into.Clear();
            // PERF round 4: the sets are reused per thread (were two new HashSets per call, per snapshot on the host).
            var mark = _mark ??= new HashSet<Actor>();
            mark.Clear();
            // A view target another player also uses (co-op Harrys sharing the level's follow camera) belongs to the host.
            var foreignViews = _foreignViews ??= new HashSet<Actor>();
            foreignViews.Clear();
            // (index loops: the same visits; IL2CPP's List enumerator pays a GC write barrier per element)
            var actors = w.Actors;
            for (int i = 0; i < actors.Count; i++)
                if (actors[i] is PlayerPawn o && !o.bDeleteMe && !Contains(slots, o.PlayerIndex) && o.ViewTarget != null) foreignViews.Add(o.ViewTarget);
            for (int i = 0; i < actors.Count; i++)
                if (actors[i] is PlayerPawn p && !p.bDeleteMe && Contains(slots, p.PlayerIndex))
                {
                    mark.Add(p);
                    var v = p.ViewTarget;
                    if (v != null && !v.bDeleteMe && !(v is PlayerPawn) && !foreignViews.Contains(v) && (exclude == null || !exclude(v)))
                        mark.Add(v);
                }
            bool grew = mark.Count > 0;
            while (grew)
            {
                grew = false;
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i];
                    if (a == null || a.bDeleteMe || mark.Contains(a) || a.Owner == null || !mark.Contains(a.Owner)) continue;
                    if (exclude != null && exclude(a)) continue;
                    mark.Add(a);
                    grew = true;
                }
            }
            for (int i = 0; i < actors.Count; i++) { var a = actors[i]; if (a != null && mark.Contains(a)) into.Add(a); }
            mark.Clear();
            foreignViews.Clear();
        }

        [ThreadStatic] static HashSet<Actor> _mark, _foreignViews;

        static bool Contains(IReadOnlyList<int> slots, int s) { for (int i = 0; i < slots.Count; i++) if (slots[i] == s) return true; return false; }
    }

    /// <summary>Counters of a <see cref="ClientPredictor"/> (tests, status log).</summary>
    public sealed class PredictionStats
    {
        public int PredictedTicks, Reconciles, Matches, Mismatches, Unpredicted, StaleSnapshots, Followed, CatchUpTicks;
        /// <summary>Stopwatch ticks of the mismatch corrections only (restore + replay), without the follow path.</summary>
        public long MismatchTime;
        public long ReplayedTicks;
        /// <summary>Stopwatch ticks spent in predicted ticks / in corrections (restore + replay + compare).</summary>
        public long PredictTime, CorrectTime, SaveTime;
        public int MaxReplay;
        public float MaxCorrection, SumCorrection;
        public int SetBytes;
        /// <summary>Corrections of the client's pawn above 16 uu (tick, distance, teleported) — the last 32.</summary>
        public readonly List<(int Tick, float Distance, bool Teleported)> BigCorrections = new List<(int, float, bool)>();
        public double PredictMsPerTick => PredictedTicks == 0 ? 0 : PredictTime * 1000.0 / Stopwatch.Frequency / PredictedTicks;
        public double CorrectMsPerTick => ReplayedTicks == 0 ? 0 : MismatchTime * 1000.0 / Stopwatch.Frequency / ReplayedTicks;
        public double CorrectMsPerCorrection => Mismatches == 0 ? 0 : MismatchTime * 1000.0 / Stopwatch.Frequency / Mismatches;
        public override string ToString() =>
            $"predicted {PredictedTicks} ticks ({PredictMsPerTick:F3} ms/tick), reconciles {Reconciles}: match {Matches}, " +
            $"mismatch {Mismatches} (replayed {ReplayedTicks} ticks, max {MaxReplay}, {CorrectMsPerCorrection:F3} ms/correction, " +
            $"{CorrectMsPerTick:F3} ms/replayed tick), max correction {MaxCorrection:F2} uu, avg {(Mismatches == 0 ? 0 : SumCorrection / Mismatches):F2} uu, " +
            $"followed {Followed} (catch-up {CatchUpTicks} ticks), stale {StaleSnapshots}, set {SetBytes} B";
    }

    /// <summary>
    /// Not the original (M4.7, docs/milestones/M4.7.md §3): client-side prediction and reconciliation of the client's
    /// own players on a mirror world. Seed it with a full host snapshot; then per client tick <see cref="PredictTick"/>
    /// and per host snapshot <see cref="Reconcile"/>. Presentation draws the predicted set from <see cref="Mirror"/>
    /// plus <see cref="Smoother"/>'s offsets, everything else from the host's snapshots as before.
    /// </summary>
    public sealed class ClientPredictor
    {
        public const int RingSize = 128;
        public World Mirror { get; }
        /// <summary>The player slots this client owns.</summary>
        public readonly List<int> Slots = new List<int>();
        /// <summary>Game rule: may this pawn be predicted now (not in a cut-scene, solo section, lesson...)? Default: yes.</summary>
        public Func<PlayerPawn, bool> CanPredict;
        /// <summary>Game rule: actors never predicted even when owned by a predicted one (HUD, narrator...).</summary>
        public Func<Actor, bool> Exclude;
        public readonly CorrectionSmoother Smoother = new CorrectionSmoother();
        public readonly PredictionStats Stats = new PredictionStats();
        public readonly Dictionary<int, InputTimeline> Timelines = new Dictionary<int, InputTimeline>();

        /// <summary>Last predicted tick (the host tick the newest input targets).</summary>
        public int Tick { get; private set; }
        /// <summary>Newest host tick reconciled.</summary>
        public int AuthoritativeTick { get; private set; } = int.MinValue;
        /// <summary>The predicted actors (mirror world).</summary>
        public IReadOnlyList<Actor> Set => _set;
        /// <summary>False while the game rule says the host drives the client's pawns.</summary>
        public bool Predicting { get; private set; } = true;

        readonly List<Actor> _set = new List<Actor>();
        readonly List<Actor> _restored = new List<Actor>();
        readonly byte[][] _ring = new byte[RingSize][];
        readonly int[] _ringTick = new int[RingSize];
        readonly Dictionary<int, Actor> _envCache = new Dictionary<int, Actor>();
        readonly List<(int id, Vector loc, Rotator rot, Rotator view, byte tc)> _poses = new List<(int, Vector, Rotator, Rotator, byte)>();

        public ClientPredictor(World mirror, IEnumerable<int> slots)
        {
            Mirror = mirror;
            Slots.AddRange(slots);
            foreach (var s in Slots) Timelines[s] = new InputTimeline();
            for (int i = 0; i < RingSize; i++) _ringTick[i] = int.MinValue;
        }

        /// <summary>Late join / reconnect / level start: the mirror becomes the host's world at <paramref name="hostTick"/>.</summary>
        public void Seed(byte[] fullSnapshot)
        {
            Snapshot.Restore(Mirror, fullSnapshot);
            for (int i = 0; i < RingSize; i++) { _ringTick[i] = int.MinValue; _ring[i] = null; }
            Tick = (int)Mirror.FrameCount;
            AuthoritativeTick = Tick;
            RebuildSet();
            Smoother.Clear();
        }

        void RebuildSet()
        {
            foreach (var a in _set) a.bPredicted = false;
            PredictedSet.Build(Mirror, Slots, _set, Exclude);
            foreach (var a in _set) a.bPredicted = true;
            Predicting = true;
            if (CanPredict != null)
                foreach (var a in _set)
                    if (a is PlayerPawn p && !CanPredict(p)) Predicting = false;
        }

        /// <summary>
        /// One client tick: <paramref name="inputs"/> (index = position in <see cref="Slots"/>) are the frames for host tick
        /// <see cref="Tick"/> + 1. Returns the predicted tick's events (sounds of the client's own Harry — presentation
        /// plays only those of ticks predicted for the first time).
        /// </summary>
        public IReadOnlyList<SimEvent> PredictTick(IReadOnlyList<DeviceInput> inputs)
        {
            int t = Tick + 1;
            for (int i = 0; i < Slots.Count; i++) Timelines[Slots[i]].Set(t, inputs != null && i < inputs.Count ? inputs[i] : default);
            if (!Predicting) { Tick = t; Stats.Unpredicted++; return Array.Empty<SimEvent>(); }
            long t0 = Stopwatch.GetTimestamp();
            Step(t);
            long t1 = Stopwatch.GetTimestamp();
            Store(t);
            Stats.SaveTime += Stopwatch.GetTimestamp() - t1;
            Stats.PredictTime += t1 - t0;
            Stats.PredictedTicks++;
            Tick = t;
            return Mirror.Events;
        }

        void Step(int t)
        {
            for (int s = 0; s < SimHost.MaxPlayers; s++)
                Mirror.SetInput(s, Contains(s) ? InputMapping.For(Mirror, Timelines[s].Get(t), SimHost.TickSeconds) : InputFrame.Empty);
            Mirror.TickPredicted(_set, SimHost.TickSeconds);
        }

        void Store(int t)
        {
            var bytes = Snapshot.SaveActorSet(Mirror, _set);
            int i = (int)((uint)t % RingSize);
            _ring[i] = bytes;
            _ringTick[i] = t;
        }

        bool Contains(int slot) { foreach (var s in Slots) if (s == slot) return true; return false; }

        /// <summary>
        /// A host snapshot for tick <paramref name="hostTick"/>: the client's predicted set as the host has it
        /// (<see cref="Snapshot.SaveActorSet"/> of the host's set for these slots) and the environment. Returns true when
        /// the prediction for that tick was wrong and the set was corrected (re-simulated up to <see cref="Tick"/>).
        /// </summary>
        public bool Reconcile(int hostTick, byte[] hostSet, IReadOnlyList<EnvActorState> env = null, bool envComplete = false)
        {
            if (hostTick <= AuthoritativeTick) { Stats.StaleSnapshots++; return false; }
            AuthoritativeTick = hostTick;
            Stats.Reconciles++;
            if (env != null) EnvironmentSync.Apply(Mirror, env, envComplete, _envCache);
            Stats.SetBytes = hostSet.Length;

            long t0 = Stopwatch.GetTimestamp();
            if (!Predicting || hostTick > Tick)
            {
                // The host drives (cut-scene, solo section...) or the client fell behind: take the host's state as it is.
                bool wasPredicting = Predicting;
                CapturePoses();
                Snapshot.RestoreActorSet(Mirror, hostSet, true, _restored);
                AfterRestore();
                if (hostTick > Tick) Tick = hostTick;
                if (Predicting)
                {
                    // Back in control: catch up to the client's newest input.
                    int newest = int.MinValue;
                    foreach (var tl in Timelines.Values) newest = Math.Max(newest, tl.Newest);
                    for (int t = hostTick + 1; t <= newest; t++) { Step(t); Store(t); Tick = t; Stats.CatchUpTicks++; }
                }
                // While the host drives, presentation shows the host's (interpolated) state as before: no offsets. At the
                // hand-over back to the player the jump from the last host pose to the caught-up prediction is blended.
                if (Predicting && !wasPredicting) SmoothFromPoses();
                else if (!Predicting) Smoother.Clear();
                else SmoothFromPoses();
                Stats.Followed++;
                Stats.CorrectTime += Stopwatch.GetTimestamp() - t0;
                return true;
            }
            int ri = (int)((uint)hostTick % RingSize);
            if (_ringTick[ri] == hostTick && Snapshot.SameState(_ring[ri], hostSet))
            {
                Stats.Matches++;
                Stats.CorrectTime += Stopwatch.GetTimestamp() - t0;
                return false;
            }
            // Misprediction: restore the host's state for hostTick and replay the stored inputs up to the newest tick.
            Stats.Mismatches++;
            CapturePoses();
            Snapshot.RestoreActorSet(Mirror, hostSet, true, _restored);
            AfterRestore();
            int ri0 = (int)((uint)hostTick % RingSize);
            _ring[ri0] = hostSet;
            _ringTick[ri0] = hostTick;
            int n = 0;
            // (When the host just took over — a cut-scene began — nothing is replayed; Tick stays: the client's input clock
            // never runs backwards, or its frames would reach the host late.)
            if (Predicting)
            {
                for (int t = hostTick + 1; t <= Tick; t++) { Step(t); Store(t); n++; }
            }
            Stats.ReplayedTicks += n;
            if (n > Stats.MaxReplay) Stats.MaxReplay = n;
            float err = SmoothFromPoses();
            if (err > 16f || _lastTeleported)
            {
                if (Stats.BigCorrections.Count == 32) Stats.BigCorrections.RemoveAt(0);
                Stats.BigCorrections.Add((hostTick, err, _lastTeleported));
            }
            Stats.SumCorrection += err;
            if (err > Stats.MaxCorrection) Stats.MaxCorrection = err;
            long dtc = Stopwatch.GetTimestamp() - t0;
            Stats.CorrectTime += dtc;
            Stats.MismatchTime += dtc;
            return true;
        }

        void AfterRestore()
        {
            // Predicted actors the host does not have (predicted spawns, actors it destroyed) leave the mirror.
            var keep = new HashSet<Actor>(_restored);
            foreach (var a in _set) if (!keep.Contains(a)) Mirror.RemoveSilently(a);
            RebuildSet();
        }

        void CapturePoses()
        {
            _poses.Clear();
            foreach (var a in _set)
                _poses.Add((a.ActorId, a.Location, a.Rotation, a is Pawn p ? p.ViewRotation : a.Rotation, a.TeleportCount));
        }

        /// <summary>Feeds the smoother with old → new poses; returns the largest location change.</summary>
        bool _lastTeleported;

        float SmoothFromPoses()
        {
            float max = 0f;
            _lastTeleported = false;
            foreach (var (id, loc, rot, view, tc) in _poses)
            {
                Actor a = null;
                foreach (var s in _set) if (s.ActorId == id) { a = s; break; }
                if (a == null) continue;
                var nv = a is Pawn p ? p.ViewRotation : a.Rotation;
                float d = (loc - a.Location).Size();
                if (a is PlayerPawn && d > max) max = d;
                if (a is PlayerPawn && tc != a.TeleportCount) _lastTeleported = true;
                Smoother.Add(id, loc, a.Location, rot, a.Rotation, view, nv, tc != a.TeleportCount);
            }
            return max;
        }

        /// <summary>Where presentation draws a predicted actor this frame (simulation pose + smoothing offset).</summary>
        public Vector DrawLocation(Actor a) => a.Location + Smoother.Get(a.ActorId).Location;

        public Rotator DrawRotation(Actor a)
        {
            var o = Smoother.Get(a.ActorId);
            return new Rotator(a.Rotation.Pitch + (int)o.Pitch, a.Rotation.Yaw + (int)o.Yaw, a.Rotation.Roll);
        }

        public Rotator DrawViewRotation(Pawn p)
        {
            var o = Smoother.Get(p.ActorId);
            return new Rotator(p.ViewRotation.Pitch + (int)o.ViewPitch, p.ViewRotation.Yaw + (int)o.ViewYaw, p.ViewRotation.Roll);
        }
    }
}
