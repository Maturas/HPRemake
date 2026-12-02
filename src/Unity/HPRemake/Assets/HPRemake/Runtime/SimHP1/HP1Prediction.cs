using System;
using System.Collections.Generic;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Net;

namespace HPRemake.Simulation
{
    // =====================================================================================================================
    // M4.7 online prediction — Unity side (docs/milestones/M4.7.md §8). The engine-free core is HP.Sim.Net; this file adds
    // the HP1 rules, the client's mirror world with its clocks/ticks/presentation, and the host's per-slot input buffers.
    // GameSession (GameSession.Prediction.cs) wires it. Not the original (HP1 has no network play).
    // =====================================================================================================================

    /// <summary>
    /// HP1 rules for prediction (same as src/Tests/HP.Sim.Tests/PredictionTests.cs): which Harrys may be predicted, which
    /// owned actors never are, and the co-op camera-target binding prediction needs.
    /// </summary>
    public static class HP1PredictionRules
    {
        /// <summary>A Harry is predicted while the player controls him on foot (not in a cut-scene, lesson, chess, frozen,
        /// dying, or spectating a player-1-only section).</summary>
        public static bool CanPredict(PlayerPawn p) =>
            !p.bSoloSpectator && !p.bHidden && (p.IsInState("PlayerWalking") || p.IsInState("playeraiming") || p.IsInState("FallingMount") ||
                                  p.IsInState("Mounting") || p.IsInState("MountFinish") || p.IsInState("Hit") || p.IsInState("PickingUpWizardCard"));

        /// <summary>HUD/narrator/dialog actors and a camera target that follows another player's Harry are never predicted.</summary>
        public static Func<Actor, bool> Exclude(IReadOnlyList<int> slots) => a =>
            a.IsA("HUD") || a.IsA("Narrator") || a.IsA("baseHud") || a.IsA("baseDialog") ||
            (a is CamTarget ct && !(ct.P is PlayerPawn pp && Contains(slots, pp.PlayerIndex)));

        /// <summary>
        /// Co-op fix the predicted camera needs: CamTarget.seeking.startup binds every Harry's camera target to the FIRST
        /// player Harry. Redundant since the simulation binds each co-op Harry's camera target itself (sim commit 72b4eff,
        /// checked in the M4.3 3-player tours: every player's camera follows its own Harry) — §8 step 1 needs no Unity code.
        /// </summary>
        public static void BindOwnCamTarget(PlayerPawn pawn)
        {
            if (pawn is baseHarry h && h.StandardTarget != null) h.StandardTarget.P = h;
        }

        internal static bool Contains(IReadOnlyList<int> s, int v) { for (int i = 0; i < s.Count; i++) if (s[i] == v) return true; return false; }
    }

    /// <summary>Counters of the client's prediction presentation (tests, status log).</summary>
    public sealed class PredictionPresentationStats
    {
        /// <summary>Presses (forward from rest) of the client's own Harry while predicting, and those whose predicted
        /// pawn did not accelerate on the press tick.</summary>
        public int Presses, PressesLate;
        /// <summary>Largest per-frame jump of the drawn own Harry beyond its simulated motion (uu): in normal play / within
        /// 0.5 s of a hand-over or 2 s of a seed (start-up).</summary>
        public float MaxExcess, MaxExcessHandOver;
        public int Frames, HandOvers, HandOverSnaps, Jumps, Holds, SeedRequests;
        public override string ToString() =>
            $"presses {Presses} (late {PressesLate}), max drawn jump beyond motion {MaxExcess:F2} uu (hand-overs {MaxExcessHandOver:F2}), " +
            $"hand-overs {HandOvers} (snapped {HandOverSnaps}), clock skips ahead {Jumps} / held ticks {Holds}, frames {Frames}";
    }

    /// <summary>
    /// Client: the mirror world + <see cref="ClientPredictor"/> for this machine's slots. Lifecycle: create after the level
    /// is built (same map as the host, HPSimulation.Load), <see cref="Seed"/> with the host's full snapshot, then every
    /// client tick <see cref="PredictTick"/> (+ <see cref="FramesToSend"/>), every host snapshot <see cref="OnHostState"/>,
    /// every rendered frame <see cref="Overlay"/>.
    /// </summary>
    public sealed class PredictionClient
    {
        public readonly HPSimulation Mirror;
        public readonly ClientPredictor Predictor;
        public readonly LeadController Lead = new LeadController();
        public readonly int[] Slots;
        public readonly PredictionPresentationStats Shown = new PredictionPresentationStats();
        /// <summary>Hand-over blend duration (seconds) when the host takes or gives back control (cut scene, solo section).</summary>
        public float HandOverSeconds = 0.2f;
        /// <summary>Most a correction offset shrinks per drawn frame (UU; the acceptance limit is 4 uu beyond the motion).</summary>
        public float MaxStepPerFrame = 3f;
        /// <summary>Seconds after a seed whose drawn jumps count as start-up, not normal play.</summary>
        public float StartUpSeconds = 2f;
        /// <summary>Hand-overs farther than this (uu) snap (teleport, respawn).</summary>
        public float HandOverSnap = 192f;

        public bool Seeded { get; private set; }
        public byte Epoch { get; private set; }
        /// <summary>Network tick of the mirror's simulation tick 0 (from the seed).</summary>
        public int NetTickBase { get; private set; }
        /// <summary>Newest of our input ticks (simulation ticks) the host holds for every slot.</summary>
        public int AckedInput { get; private set; } = int.MinValue;
        /// <summary>Snapshots whose predicted set mismatched and was corrected / reconciled.</summary>
        public int Corrections, Reconciles;
        /// <summary>Wall time of corrections (re-simulation) on this machine, ms.</summary>
        public double CorrectionMs, MaxCorrectionMs;

        const int Ring = 256;
        readonly PlayerInputFrame[][] _sent;
        readonly int[] _sentTick = new int[Ring];
        readonly double[] _sentAt = new double[Ring];
        /// <summary>Measured input round trip (s): a frame's first send → the host reporting it holds that tick. NaN until
        /// measured. Decision (unity agent): measured from our own frames rather than the transport's RTT, which in the
        /// in-process editor test read 1.4 s on loopback (NGO samples it per network tick).</summary>
        public double InputRtt = double.NaN;
        public int InputRttTicks => double.IsNaN(InputRtt) ? 6 : (int)Math.Ceiling(InputRtt * 60.0);
        readonly DeviceInput[] _frames;
        readonly PlayerInputFrame[] _prevFrame;
        readonly ByteWriter _q = new ByteWriter(64);
        readonly List<EnvActorState> _env = new List<EnvActorState>();

        struct Pose { public Vector Loc; public Rotator Rot, View; public byte Tc; }
        Dictionary<int, Pose> _prev = new Dictionary<int, Pose>(), _cur = new Dictionary<int, Pose>();
        // hand-over blend and per-frame checks
        struct Blend { public float X, Y, Z, Yaw, Pitch, ViewYaw, ViewPitch; }
        readonly Dictionary<int, Blend> _blend = new Dictionary<int, Blend>();
        readonly Dictionary<int, SimActorState> _lastDrawn = new Dictionary<int, SimActorState>();
        readonly Dictionary<int, Vector> _lastSim = new Dictionary<int, Vector>();
        float _blendLeft, _quietLeft;
        bool _lastPredicting;
        bool _drawnOnce;

        public PredictionClient(HPSimulation mirror, IReadOnlyList<int> slots)
        {
            Mirror = mirror;
            Slots = new int[slots.Count];
            for (int i = 0; i < slots.Count; i++) Slots[i] = slots[i];
            Predictor = new ClientPredictor(mirror.World, Slots)
            {
                CanPredict = HP1PredictionRules.CanPredict,
                Exclude = HP1PredictionRules.Exclude(Slots),
            };
            _frames = new DeviceInput[Slots.Length];
            _prevFrame = new PlayerInputFrame[Slots.Length];
            _sent = new PlayerInputFrame[Slots.Length][];
            for (int i = 0; i < Slots.Length; i++) _sent[i] = new PlayerInputFrame[Ring];
            for (int i = 0; i < Ring; i++) _sentTick[i] = int.MinValue;
        }

        public bool SameSlots(IReadOnlyList<int> slots)
        {
            if (slots.Count != Slots.Length) return false;
            for (int i = 0; i < Slots.Length; i++) if (slots[i] != Slots[i]) return false;
            return true;
        }

        /// <summary>Late join, reconnect, level start: the host's full snapshot. Returns the mirror's simulation tick.</summary>
        public int Seed(PredictionSeedMessage m)
        {
            Mirror.LessonOneAttempt = (m.Options & 1) != 0;
            Predictor.Seed(m.Snapshot);
            Epoch = m.Epoch;
            NetTickBase = m.NetTickBase;
            Seeded = true;
            AckedInput = Predictor.Tick;
            _prev.Clear(); _cur.Clear();
            CapturePoses(_cur);
            CapturePoses(_prev);
            _lastPredicting = Predictor.Predicting;
            _drawnOnce = false;
            // Start-up (join, level start): the first corrections settle the clock; counted with the hand-overs.
            _quietLeft = StartUpSeconds;
            return Predictor.Tick;
        }

        /// <summary>Simulation tick of the newest predicted frame.</summary>
        public int Tick => Predictor.Tick;
        public int NetTick => NetTickBase + Predictor.Tick;

        /// <summary>
        /// One client tick: <paramref name="frames"/> in the order of <see cref="Slots"/>. The frames are quantised exactly
        /// as the wire does (PlayerInputFrame.Write/Read) so the client predicts with the host's input.
        /// </summary>
        public void PredictTick(IReadOnlyList<PlayerInputFrame> frames)
        {
            int t = Predictor.Tick + 1;
            int ri = (int)((uint)t % Ring);
            for (int i = 0; i < Slots.Length; i++)
            {
                var f = i < frames.Count ? frames[i] : default;
                _q.Clear();
                f.Write(_q);
                var qf = PlayerInputFrame.Read(new ByteReader(_q.ToArray()));
                _sent[i][ri] = qf;
                _frames[i] = HPSimulation.ToDevice(qf);
            }
            _sentTick[ri] = t;
            _sentAt[ri] = double.NaN;
            bool wasPredicting = Predictor.Predicting;
            Predictor.PredictTick(_frames);
            (_prev, _cur) = (_cur, _prev);
            CapturePoses(_cur);
            // Local feel check (M4.7 §6): a forward press from rest accelerates the predicted Harry on that very tick.
            for (int i = 0; i < Slots.Length; i++)
            {
                var f = _sent[i][ri];
                if (wasPredicting && Predictor.Predicting && f.aForward != 0f && _prevFrame[i].aForward == 0f)
                {
                    Shown.Presses++;
                    var pawn = PawnOf(Slots[i]);
                    if (pawn == null || pawn.Acceleration.Size() == 0f) Shown.PressesLate++;
                }
                _prevFrame[i] = f;
            }
        }

        PlayerPawn PawnOf(int slot)
        {
            foreach (var a in Predictor.Set) if (a is PlayerPawn p && p.PlayerIndex == slot) return p;
            return null;
        }

        /// <summary>The frames the host has not acknowledged yet (≤ 16 per slot), stamped with their target network ticks.</summary>
        public InputMessage.SlotFrames[] FramesToSend(double nowSeconds = double.NaN)
        {
            if (!double.IsNaN(nowSeconds))
                for (int t = Math.Max(Predictor.Tick - 15, AckedInput == int.MinValue ? Predictor.Tick - 15 : AckedInput + 1); t <= Predictor.Tick; t++)
                {
                    int ri = (int)((uint)t % Ring);
                    if (_sentTick[ri] == t && double.IsNaN(_sentAt[ri])) _sentAt[ri] = nowSeconds;
                }
            int to = Predictor.Tick;
            int from = Math.Max(AckedInput == int.MinValue ? to - 15 : AckedInput + 1, to - 15);
            while (from <= to && _sentTick[(int)((uint)from % Ring)] != from) from++;
            if (from > to) return Array.Empty<InputMessage.SlotFrames>();
            var res = new InputMessage.SlotFrames[Slots.Length];
            for (int i = 0; i < Slots.Length; i++)
            {
                var fr = new PlayerInputFrame[to - from + 1];
                for (int t = from; t <= to; t++) fr[t - from] = _sent[i][(int)((uint)t % Ring)];
                res[i] = new InputMessage.SlotFrames { Slot = Slots[i], FirstSequence = NetTickBase + from, Predicted = true, Frames = fr };
            }
            return res;
        }

        /// <summary>
        /// A host snapshot: this client's set state at network tick <paramref name="netTick"/>, the input acks/margins and
        /// the actor states of the same snapshot (section 0) as the environment. Returns true when it corrected the
        /// prediction.
        /// </summary>
        public bool OnHostState(in PredictionSetMessage m, IReadOnlyList<SimActorState> actors, double clientTimeSeconds)
        {
            if (!Seeded || m.Epoch != Epoch) return false;
            int margin = int.MaxValue, newest = int.MaxValue;
            for (int i = 0; i < m.Slots.Length; i++)
            {
                if (!HP1PredictionRules.Contains(Slots, m.Slots[i])) continue;
                margin = Math.Min(margin, m.Margin[i]);
                newest = Math.Min(newest, m.NewestInput[i]);
            }
            if (margin != int.MaxValue) Lead.Report(margin);
            if (newest != int.MaxValue && newest != int.MinValue && newest - NetTickBase > AckedInput)
            {
                AckedInput = newest - NetTickBase;
                int ri = (int)((uint)AckedInput % Ring);
                if (_sentTick[ri] == AckedInput && !double.IsNaN(_sentAt[ri]))
                {
                    double sample = clientTimeSeconds - _sentAt[ri];
                    if (sample >= 0 && sample < 5) InputRtt = double.IsNaN(InputRtt) ? sample : InputRtt + 0.1 * (sample - InputRtt);
                }
            }
            int hostTick = m.Tick - NetTickBase;
            Lead.ReportHostTick(hostTick, clientTimeSeconds);
            _env.Clear();
            if (actors != null) foreach (var s in actors) _env.Add(ToEnv(s));
            // The mirror never runs World.Tick (CoopSync): the host's world-level co-op state comes with the set, or a mirror
            // seeded during a cut scene would give the client's players no input forever (World.GetInput).
            var lvl = Mirror.World.Level;
            if (lvl != null)
            {
                lvl.bCoopCutScene = (m.LevelFlags & 1) != 0;
                lvl.SoloSection = string.IsNullOrEmpty(m.Solo) ? Name.None : new Name(m.Solo);
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int before = Predictor.Stats.Mismatches;
            bool changed = Predictor.Reconcile(hostTick, m.State, _env, false);
            Reconciles++;
            if (changed)
            {
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (Predictor.Stats.Mismatches != before) { Corrections++; CorrectionMs += ms; if (ms > MaxCorrectionMs) MaxCorrectionMs = ms; }
                // The re-simulated pose replaces the interpolation endpoints; the smoother hides the difference.
                CapturePoses(_cur);
                CapturePoses(_prev);
            }
            return changed;
        }

        /// <summary>Host players this mirror lacks (a co-op Harry that joined after the seed): ask for a new seed.</summary>
        public bool MissesPlayers(IReadOnlyList<SimActorState> actors)
        {
            if (!Seeded || actors == null) return false;
            foreach (var s in actors)
            {
                if (s.PlayerSlot < 0) continue;
                bool found = false;
                foreach (var a in Mirror.World.Actors) if (a != null && !a.bDeleteMe && a.ActorId == s.Id) { found = true; break; }
                if (!found) return true;
            }
            return false;
        }

        void CapturePoses(Dictionary<int, Pose> into)
        {
            into.Clear();
            foreach (var a in Predictor.Set)
                into[a.ActorId] = new Pose { Loc = a.Location, Rot = a.Rotation, View = a is Pawn p ? p.ViewRotation : a.Rotation, Tc = a.TeleportCount };
        }

        /// <summary>
        /// Per rendered frame, after the interpolation buffer sampled the host's states into <paramref name="now"/>:
        /// the client's own Harrys, their camera and owned actors are drawn at the predicted present (interpolated between
        /// the last two predicted ticks by <paramref name="alpha"/>, plus the correction smoothing); everything else stays the
        /// host's, ~100 ms in the past. When the host takes or gives back control (cut scene, solo section) the drawn pose
        /// blends from the last drawn one over <see cref="HandOverSeconds"/>.
        /// </summary>
        public void Overlay(IDictionary<int, SimActorState> now, float alpha, float dt)
        {
            if (!Seeded) return;
            // Decision (unity agent, LanJoin e): the correction offset decays by at most a 30 Hz frame's worth per drawn
            // frame. With the real dt, one hitch frame (a loaded machine drew at 8–20 fps) collapsed a 20–30 uu offset at
            // once, a visible pop (drawn jump 17–27 uu); clamped, it glides out over the next frames.
            // Low frame rates (the in-process 20 fps PlayMode case, loaded LanJoin machines): even at 1/30 s a step removes
            // 28 % of the offset, so a correction above ~14 uu was drawn as a > 4 uu jump. The removal is also capped per
            // drawn frame (MaxStepPerFrame), so the drawn Harry glides back at any frame rate (a 60 uu correction takes ~20
            // frames); offsets above the smoother's SnapDistance still snap.
            Predictor.Smoother.MaxStep = MaxStepPerFrame;
            Predictor.Smoother.Advance(Math.Min(dt, 1f / 30f));
            bool pred = Predictor.Predicting;
            bool flip = _drawnOnce && pred != _lastPredicting;
            if (flip) { _blendLeft = HandOverSeconds; _quietLeft = 0.5f; Shown.HandOvers++; _blend.Clear(); }
            else { _blendLeft = Math.Max(0f, _blendLeft - dt); _quietLeft = Math.Max(0f, _quietLeft - dt); }
            float k = HandOverSeconds > 0f ? _blendLeft / HandOverSeconds : 0f;
            Shown.Frames++;
            foreach (var a in Predictor.Set)
            {
                int id = a.ActorId;
                if (!now.TryGetValue(id, out var s)) continue;
                Vector simPos;
                if (pred)
                {
                    _cur.TryGetValue(id, out var c);
                    if (!_prev.TryGetValue(id, out var p) || p.Tc != c.Tc || (c.Loc - p.Loc).SizeSquared() > 192f * 192f) p = c;
                    var o = Predictor.Smoother.Get(id);
                    simPos = new Vector(SimPose.Lerp(p.Loc.X, c.Loc.X, alpha), SimPose.Lerp(p.Loc.Y, c.Loc.Y, alpha), SimPose.Lerp(p.Loc.Z, c.Loc.Z, alpha));
                    s.X = simPos.X + o.Location.X; s.Y = simPos.Y + o.Location.Y; s.Z = simPos.Z + o.Location.Z;
                    s.Pitch = SimPose.LerpRot(p.Rot.Pitch, c.Rot.Pitch, alpha) + (int)o.Pitch;
                    s.Yaw = SimPose.LerpRot(p.Rot.Yaw, c.Rot.Yaw, alpha) + (int)o.Yaw;
                    s.Roll = c.Rot.Roll;
                    s.ViewPitch = SimPose.LerpRot(p.View.Pitch, c.View.Pitch, alpha) + (int)o.ViewPitch;
                    s.ViewYaw = SimPose.LerpRot(p.View.Yaw, c.View.Yaw, alpha) + (int)o.ViewYaw;
                    s.VelX = a.Velocity.X; s.VelY = a.Velocity.Y; s.VelZ = a.Velocity.Z;
                    s.Physics = (byte)a.Physics;
                    s.AnimSequence = a.AnimSequence.IsNone ? null : a.AnimSequence.Text;
                    s.AnimFrame = a.AnimFrame;
                    s.AnimRate = a.AnimRate;
                    s.Hidden = a.bHidden;
                    s.TeleportCount = a.TeleportCount;
                    HPSimulation.FillModern(ref s, a);   // Not the original (modern controls, owner 2026-11-13)
                }
                else simPos = new Vector(s.X, s.Y, s.Z);

                if (flip && _lastDrawn.TryGetValue(id, out var ld))
                {
                    var b = new Blend
                    {
                        X = ld.X - s.X, Y = ld.Y - s.Y, Z = ld.Z - s.Z,
                        Yaw = (short)(ld.Yaw - s.Yaw), Pitch = (short)(ld.Pitch - s.Pitch),
                        ViewYaw = (short)(ld.ViewYaw - s.ViewYaw), ViewPitch = (short)(ld.ViewPitch - s.ViewPitch),
                    };
                    if (b.X * b.X + b.Y * b.Y + b.Z * b.Z <= HandOverSnap * HandOverSnap) _blend[id] = b;
                    else if (a is PlayerPawn) Shown.HandOverSnaps++;
                }
                if (k > 0f && _blend.TryGetValue(id, out var bl))
                {
                    s.X += bl.X * k; s.Y += bl.Y * k; s.Z += bl.Z * k;
                    s.Yaw += (int)(bl.Yaw * k); s.Pitch += (int)(bl.Pitch * k);
                    s.ViewYaw += (int)(bl.ViewYaw * k); s.ViewPitch += (int)(bl.ViewPitch * k);
                }
                now[id] = s;

                if (a is PlayerPawn && _lastDrawn.TryGetValue(id, out var prevDrawn) && _lastSim.TryGetValue(id, out var prevSim))
                {
                    float drawn = (float)Math.Sqrt((s.X - prevDrawn.X) * (s.X - prevDrawn.X) + (s.Y - prevDrawn.Y) * (s.Y - prevDrawn.Y) + (s.Z - prevDrawn.Z) * (s.Z - prevDrawn.Z));
                    float excess = drawn - (simPos - prevSim).Size();
                    if (_quietLeft > 0f || flip) Shown.MaxExcessHandOver = Math.Max(Shown.MaxExcessHandOver, excess);
                    else if (pred) Shown.MaxExcess = Math.Max(Shown.MaxExcess, excess);
                }
                _lastDrawn[id] = s;
                _lastSim[id] = simPos;
            }
            _lastPredicting = pred;
            _drawnOnce = true;
        }

        /// <summary>Unity's actor-state section has no collision flags: the mirror keeps its own, players always block.</summary>
        static EnvActorState ToEnv(in SimActorState s)
        {
            var e = new EnvActorState
            {
                Id = s.Id,
                Location = new Vector(s.X, s.Y, s.Z),
                Rotation = new Rotator(s.Pitch, s.Yaw, s.Roll),
                Velocity = new Vector(s.VelX, s.VelY, s.VelZ),
                CollisionRadius = s.CollisionRadius,
                CollisionHeight = s.CollisionHeight,
                Physics = (EPhysics)s.Physics,
                Flags = s.Hidden ? EnvFlags.Hidden : EnvFlags.None,
            };
            if (s.PlayerSlot >= 0)
            {
                e.HasFlags = true;
                e.Flags |= EnvFlags.CollideActors | EnvFlags.BlockActors | EnvFlags.BlockPlayers | EnvFlags.CollideWorld;
            }
            return e;
        }

        public string Summary() =>
            $"tick {Predictor.Tick} (host {Predictor.AuthoritativeTick}), input rtt {InputRtt * 1000:0} ms, predicting {Predictor.Predicting}, lead margin {Lead.Margin:F1}/{Lead.Target:F1} " +
            $"scale {Lead.IntervalScale:F3} host rate {Lead.HostRate:F1}; reconciles {Reconciles}, corrections {Corrections} " +
            $"({(Reconciles == 0 ? 0 : 100.0 * Corrections / Reconciles):F1} %, {(Corrections == 0 ? 0 : CorrectionMs / Corrections):F2} ms avg, {MaxCorrectionMs:F1} max); " +
            $"smoother snaps {Predictor.Smoother.Snaps}; {Shown}; core: {Predictor.Stats}";
    }

    /// <summary>Host: per remote slot input buffers keyed by target network tick, and the set state each client predicts.</summary>
    public sealed class PredictionHost
    {
        readonly Dictionary<int, HostInputBuffer> _buffers = new Dictionary<int, HostInputBuffer>();
        readonly List<Actor> _set = new List<Actor>();

        public HostInputBuffer BufferOf(int slot)
        {
            if (!_buffers.TryGetValue(slot, out var b)) _buffers[slot] = b = new HostInputBuffer();
            return b;
        }

        public bool Has(int slot) => _buffers.ContainsKey(slot);
        public void Remove(int slot) => _buffers.Remove(slot);
        public void Clear() => _buffers.Clear();

        /// <summary>A received frame for network tick <paramref name="tick"/> (InputMessage FirstSequence + k of a predicting client).</summary>
        public void Put(int slot, int tick, in PlayerInputFrame f) => BufferOf(slot).Put(tick, HPSimulation.ToDevice(f));

        /// <summary>The frame of network tick <paramref name="tick"/> for a remote slot (replaces RemoteInputQueue.Consume).</summary>
        public PlayerInputFrame Consume(int slot, int tick)
        {
            var d = BufferOf(slot).Consume(tick, out _);
            return new PlayerInputFrame
            {
                aForward = d.aForward, aStrafe = d.aStrafe, aTurn = d.aTurn, aLookUp = d.aLookUp, aUp = d.aUp,
                MouseX = d.MouseX, MouseY = d.MouseY,
                Buttons = (PlayerButtons)(uint)d.Buttons, Pressed = (PlayerButtons)(uint)d.Pressed,
            };
        }

        /// <summary>The predicted set of a client's slots, encoded for the PredictionSetMessage (after the host's tick).</summary>
        public byte[] EncodeSet(HPSimulation sim, IReadOnlyList<int> clientSlots)
        {
            PredictedSet.Build(sim.World, clientSlots, _set, HP1PredictionRules.Exclude(clientSlots));
            return Snapshot.SaveActorSet(sim.World, _set);
        }

        /// <summary>Margin to report to the client owning <paramref name="slot"/> (ticks of input the host held early).</summary>
        public int MarginOf(int slot) => BufferOf(slot).LastMargin;

        /// <summary>"slot:recv/subst/late/margin" per buffer (status log).</summary>
        public string Stats()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _buffers)
                sb.Append(sb.Length > 0 ? "|" : "").Append(kv.Key).Append(':').Append(kv.Value.Consumed).Append('/').Append(kv.Value.Substituted)
                  .Append('/').Append(kv.Value.LateCarried).Append("/m").Append(kv.Value.LastMargin);
            return sb.Length > 0 ? sb.ToString() : "-";
        }
    }
}
