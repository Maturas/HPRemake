using System;
using System.Collections.Generic;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// M4.7 online prediction (docs/milestones/M4.7.md §8). Not the original (HP1 has no network play).
    ///
    /// Host: a client that asks (hp.seedreq) gets a full snapshot (hp.seed); its frames then come stamped with the host
    /// network tick they are meant for and go into a per-slot <c>HostInputBuffer</c> (instead of the RemoteInputQueue);
    /// every snapshot is followed by that client's predicted set (hp.pset) with the input margins.
    /// Not the original (co-op, owner 2026-11-13): the setting is host-ruled. The host's <see cref="GameSettings.OnlinePrediction"/>
    /// rides in every snapshot header (<see cref="SnapshotMessage.FlagPrediction"/>); a client predicts only while it is on, and a
    /// change mid-session reaches connected clients with the next snapshot (off: mirror dropped, plain frames; on: seed request).
    /// Client (host's setting on): a mirror world of the same map is built and seeded; the client
    /// ticks it ahead of the host (<c>LeadController</c>) for its own Harrys only, reconciles with every hp.pset, and draws
    /// its Harrys and their cameras at the predicted pose (<see cref="PredictionClient.Overlay"/>). While the host's co-op
    /// rules drive the player (cut scene, solo section, lesson) prediction stands down and the host's state is drawn.
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Process-wide override of the setting (-predict on|off, tests); null = <see cref="GameSettings.OnlinePrediction"/>
        /// (host) / the host's flag (client). On the host it decides what is sent to clients; on a client it wins over the host's flag.</summary>
        public static bool? PredictionOverride;

        /// <summary>The session's prediction setting as the host rules it (client: the newest snapshot's flag).</summary>
        public bool HostPredictionOn => Role == NetRole.Client ? Net != null && (Net.HostFlags & SnapshotMessage.FlagPrediction) != 0 : PredictionOverride ?? S.OnlinePrediction;
        bool _hostPredictionSent;

        /// <summary>Host, before each snapshot: the setting into the header; switched off → seeds forgotten (no more sets).</summary>
        void UpdateHostPredictionFlag()
        {
            bool on = HPSim != null && (PredictionOverride ?? S.OnlinePrediction);
            if (_hostPredictionSent && !on) HostResetPrediction();
            if (on != _hostPredictionSent) Debug.Log($"[Predict] host: online prediction {(on ? "on" : "off")} for the session");
            _hostPredictionSent = on;
            Net.HostFlags = (byte)(on ? SnapshotMessage.FlagPrediction : 0);
        }

        // ------------------------------------------------------------------------------------------ host
        PredictionHost _predHost = new PredictionHost();
        readonly HashSet<int> _predSlots = new HashSet<int>();
        /// <summary>Host: seeds sent / predicted sets sent (tests, status log).</summary>
        public int SeedsSent { get; private set; }
        public int SetsSent { get; private set; }
        /// <summary>Host: per predicted slot "slot:consumed/substituted/late/margin".</summary>
        public string PredictionHostStats() => _predHost.Stats();
        public bool HostPredicts(int slot) => _predSlots.Contains(slot);

        void OnHostInput(int slot, int seq, PlayerInputFrame f, bool predicted)
        {
            if (!_remote.TryGetValue(slot, out var q)) return;
            if (predicted)
            {
                if (!_hostPredictionSent) return;
                _predSlots.Add(slot);
                _predHost.Put(slot, seq, f);
            }
            else
            {
                if (_predSlots.Remove(slot)) _predHost.Remove(slot);
                q.Push(seq, f);
            }
        }

        void OnHostSeedRequest(ulong client)
        {
            if (HPSim == null) return;
            var t0 = Time.realtimeSinceStartupAsDouble;
            var snap = HPSim.Snapshot();
            Net.SendSeed(client, new PredictionSeedMessage
            {
                Epoch = _epoch, NetTickBase = _netTickBase, Options = (byte)(HPSim.LessonOneAttempt ? 1 : 0), Snapshot = snap,
            });
            SeedsSent++;
            Debug.Log($"[Predict] host: seed for client {client} at net tick {NetTick} in {(Time.realtimeSinceStartupAsDouble - t0) * 1000:0} ms");
        }

        void HostResetPrediction()
        {
            _predSlots.Clear();
            _predHost = new PredictionHost();
            Net?.ClearSeeds();
        }

        readonly List<int> _setSlots = new List<int>();

        /// <summary>Host, after the snapshot broadcast: each predicting client's set state of the same tick.</summary>
        void BroadcastPredictionSets(int netTick)
        {
            if (HPSim == null) return;
            foreach (var client in Net.PredictingClients(_epoch))
            {
                _setSlots.Clear();
                _setSlots.AddRange(Slots.SlotsOf(client));
                if (_setSlots.Count == 0) continue;
                var m = new PredictionSetMessage
                {
                    Epoch = _epoch, Tick = netTick,
                    Slots = _setSlots.ToArray(), NewestInput = new int[_setSlots.Count], Margin = new int[_setSlots.Count],
                    State = _predHost.EncodeSet(HPSim, _setSlots),
                    LevelFlags = (byte)(HPSim.World.Level != null && HPSim.World.Level.bCoopCutScene ? 1 : 0),
                    Solo = HPSim.World.InSoloSection ? HPSim.World.SoloSection.Text : "",
                };
                for (int i = 0; i < _setSlots.Count; i++)
                {
                    var b = _predHost.Has(_setSlots[i]) ? _predHost.BufferOf(_setSlots[i]) : null;
                    m.NewestInput[i] = b != null ? b.NewestTick : int.MinValue;
                    m.Margin[i] = b != null ? b.LastMargin : 0;
                }
                Net.SendPredictionSet(client, m);
                SetsSent++;
            }
        }

        // ------------------------------------------------------------------------------------------ client
        /// <summary>Client: the mirror world and predictor (null while prediction is off or not set up yet).</summary>
        public PredictionClient Prediction { get; private set; }
        HPSimulation _mirror;
        string _mirrorMap;
        double _seedAskedAt = double.NegativeInfinity;
        int _hold;
        double _nextPredLog;
        int _rttTicks;
        // The newest reconciled host tick and when it changed (the clock's hold bound extrapolates from it).
        int _authTick = int.MinValue;
        double _authAt;
        /// <summary>Longest downlink gap (ticks) the clock bridges before it holds (see PredictedClientTicks).</summary>
        const int HoldBridgeTicks = 30;
        readonly List<int> _predLocal = new List<int>();
        readonly List<PlayerInputFrame> _predFrames = new List<PlayerInputFrame>();
        // The newest snapshot's actor states (the mirror's environment).
        readonly List<SimActorState> _lastEnv = new List<SimActorState>();
        int _lastEnvTick = int.MinValue;

        /// <summary>Client: predict when the host's setting is on (snapshot header), unless -predict overrides it.</summary>
        bool PredictionWanted => Role == NetRole.Client && Net != null && (PredictionOverride ?? (Net.HostFlags & SnapshotMessage.FlagPrediction) != 0);

        /// <summary>Client: (re)creates the mirror and asks for a seed when prediction is wanted and the level is shown;
        /// tears it down when the host switched prediction off.</summary>
        void UpdatePredictionSetup()
        {
            if (!PredictionWanted && (Prediction != null || _mirror != null))
            {
                Debug.Log("[Predict] client: online prediction off (host setting): mirror dropped");
                DropPrediction();
                _mirror = null;
                _mirrorMap = null;
                _seedAskedAt = double.NegativeInfinity;
                return;
            }
            if (!PredictionWanted || Net == null || !Net.IsConnectedClient || _clientEpoch < 0 || _clientPendingLevel != null) return;
            if (Level == null || Level.Source == null) return;
            _predLocal.Clear();
            foreach (var p in Locals.Players) { if (p.Slot < 0) return; _predLocal.Add(p.Slot); }
            if (_predLocal.Count == 0) return;
            _predLocal.Sort();
            bool current = Prediction != null && Prediction.SameSlots(_predLocal) && (Prediction.Seeded ? Prediction.Epoch == _clientEpoch : true);
            if (current && Prediction.Seeded) return;
            if (!current)
            {
                if (_mirror == null || !string.Equals(_mirrorMap, Options.Map, StringComparison.OrdinalIgnoreCase))
                {
                    var t0 = Time.realtimeSinceStartupAsDouble;
                    try
                    {
                        _mirror = HPSimulation.Load(Level.Source.Game.Root, Options.Map, Options.GameClasses);
                        _mirror.World.SetOption(HP.Game.HP1.HPBase.BaseCam.KeepOnlinePitchOption, true);
                        _mirrorMap = Options.Map;
                        // Warm the snapshot codecs now (first use compiles them: the release player took 2.9 s to apply its
                        // first seed, and the host ran ahead meanwhile); the mirror is restored from the seed anyway.
                        HP.Sim.Snapshot.Restore(_mirror.World, HP.Sim.Snapshot.Save(_mirror.World));
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[Predict] mirror of {Options.Map} failed to load: {ex.Message}; prediction off");
                        PredictionOverride = false;
                        return;
                    }
                    Debug.Log($"[Predict] client: mirror {Options.Map} loaded in {(Time.realtimeSinceStartupAsDouble - t0) * 1000:0} ms");
                }
                Prediction = new PredictionClient(_mirror, _predLocal);
                _hold = 0;
                _seedAskedAt = double.NegativeInfinity;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _seedAskedAt < 15.0) return;
            _seedAskedAt = now;
            Prediction.Shown.SeedRequests++;
            Net.SendSeedRequest();
        }

        void OnClientSeed(PredictionSeedMessage m)
        {
            if (Prediction == null || m.Epoch != _clientEpoch) return;
            var t0 = Time.realtimeSinceStartupAsDouble;
            int simTick;
            try { simTick = Prediction.Seed(m); }
            catch (Exception ex) { Debug.LogError($"[Predict] seed failed: {ex}"); Prediction = null; PredictionOverride = false; return; }
            _lastEnv.Clear();
            _lastEnvTick = int.MinValue;
            // Start ahead of the host by one round trip + 2 ticks: the newest snapshot is ~half a round trip old, and our
            // frames need the other half to arrive.
            // Round trip unknown yet (measured from our own frames once they are acknowledged): assume 100 ms; the
            // clock bounds correct it within a second.
            ulong rttMs = 100;
            int newest = ClientPoses.Buffer.NewestTick >= 0 ? ClientPoses.Buffer.NewestTick - m.NetTickBase : simTick;
            int target = Math.Max(simTick, newest) + (int)Math.Ceiling(rttMs / (1000.0 / 60.0)) + 2;
            _predFrames.Clear();
            for (int i = 0; i < Prediction.Slots.Length; i++) _predFrames.Add(default);
            int caught = 0;
            while (Prediction.Tick < target && caught < 60) { Prediction.PredictTick(_predFrames); caught++; }
            Debug.Log($"[Predict] client: seeded at sim tick {simTick} (net {m.NetTickBase + simTick}) in {(Time.realtimeSinceStartupAsDouble - t0) * 1000:0} ms; " +
                      $"rtt {rttMs} ms, started {caught} ticks ahead (tick {Prediction.Tick}); set {string.Join(",", Prediction.Slots)}, predicting {Prediction.Predictor.Predicting}");
        }

        void OnClientSet(PredictionSetMessage m)
        {
            if (Prediction == null || !Prediction.Seeded || m.Epoch != Prediction.Epoch) return;
            // Decision (unity agent): reconcile at once with the newest snapshot's actor states as the environment, not
            // waiting for the snapshot of the same tick (the two travel separately; a lost or late snapshot would hold the
            // correction back). The environment only feeds the mirror's collision with host-moved actors.
            Prediction.OnHostState(m, _lastEnv, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>Client: a decoded snapshot's actor states become the mirror's environment.</summary>
        void PredictionSnapshot(int tick, List<SimActorState> states)
        {
            if (Prediction == null || !Prediction.Seeded || tick <= _lastEnvTick) return;
            _lastEnvTick = tick;
            _lastEnv.Clear();
            _lastEnv.AddRange(states);
            if (Prediction.MissesPlayers(states) && Time.realtimeSinceStartupAsDouble - _seedAskedAt > 15.0)
            {
                _seedAskedAt = Time.realtimeSinceStartupAsDouble;
                Prediction.Shown.SeedRequests++;
                Debug.Log("[Predict] client: the host has a player the mirror lacks: new seed");
                Net.SendSeedRequest();
            }
        }

        /// <summary>Client: a new level/load (epoch): the predictor is dropped; it asks for a new seed once the level is shown.</summary>
        void DropPrediction()
        {
            Prediction = null;
            _lastEnv.Clear();
            _lastEnvTick = int.MinValue;
            _hold = 0;
        }

        /// <summary>Client tick with prediction: the local frames go into the mirror at once and to the host stamped with
        /// their target network tick (unacknowledged ones repeated).</summary>
        void PredictedClientTicks(double dt)
        {
            var pc = Prediction;
            double wall = Time.realtimeSinceStartupAsDouble;
            if (wall >= _nextPredLog) { _nextPredLog = wall + 10.0; Debug.Log("[Predict] " + pc.Summary()); }
            _rttTicks = pc.InputRttTicks;
            // Clock (M4.7 §3): the client follows the host's measured tick rate (a slow host slows its clients down) and
            // trims it by a few percent to keep its frames arriving ~2 ticks (+ jitter) early. Decision (unity agent): the
            // core's LeadController.IntervalScale clamps the host rate to [0.8, 1.5]× and its jitter target grows without
            // bound after a stall, which let an in-process test's client (host at 16 Hz in the editor) run thousands of
            // ticks ahead; here the rate is followed fully, the target is clamped to [2, 8] ticks, and the lead over the
            // newest host state is bounded to [½ round trip, round trip + target + 12] ticks (hold / skip ahead).
            float rate = pc.Lead.HostRate;
            double baseSpeed = float.IsNaN(rate) ? 1.0 : Math.Max(0.1, Math.Min(1.25, rate / 60.0));
            // Target: the core's 2 ticks + jitter. Tried 4 (LanJoin e): no fewer late frames (they come from the client's
            // own correction hitches), longer replays.
            float target = Math.Max(2f, Math.Min(8f, pc.Lead.Target));
            double trim = Math.Max(0.92, Math.Min(1.08, 1.0 - 0.02 * (pc.Lead.Margin - target)));
            _clientClock.Speed = baseSpeed * trim;
            int n = _clientClock.Advance(dt);
            bool ran = false;
            // Decision (unity agent, LanJoin e regression hunt): the hold bound is measured against the host tick
            // extrapolated from the newest reconciled set (at the host's rate, ≤ HoldBridgeTicks), not the set itself. A
            // downlink gap (lost/late sets, the reliable seed or a full set queued ahead of them) froze the reference, the
            // client held its clock although the host kept ticking, no frames were made, and the host substituted every
            // tick of the gap (39–81 per run, bursts of ~30). The skip-ahead bound keeps the raw lead.
            int auth = pc.Predictor.AuthoritativeTick;
            if (auth != _authTick) { _authTick = auth; _authAt = wall; }
            int bridged = (int)Math.Min(HoldBridgeTicks, Math.Max(0.0, (wall - _authAt) * (float.IsNaN(rate) ? 60.0 : rate)));
            for (int i = 0; i < n; i++)
            {
                int lead = pc.Tick - auth;
                int want = _rttTicks + (int)Math.Ceiling(target);
                if (lead - bridged > want + 12) { pc.Shown.Holds++; continue; }
                int steps = 1;
                if (lead < _rttTicks / 2) { int j = Math.Min(30, want - lead); if (j > 0) { steps += j; pc.Shown.Jumps++; } }
                _predFrames.Clear();
                for (int k = 0; k < pc.Slots.Length; k++)
                {
                    var lp = PlayerOfSlot(pc.Slots[k]);
                    var f = lp != null ? lp.TakeFrame(MenuOpen) : PlayerInputFrame.Neutral;
                    if (Options.ScriptedInput != null && Options.ScriptedInput(pc.NetTick + 1, pc.Slots[k]) is PlayerInputFrame sf) f = sf;
                    _predFrames.Add(f);
                }
                for (int s = 0; s < steps; s++)
                {
                    pc.PredictTick(_predFrames);
                    // Extra (catch-up) ticks repeat the held axes without new presses.
                    for (int k = 0; k < _predFrames.Count; k++) _predFrames[k] = _predFrames[k].Repeat();
                }
                ran = true;
            }
            // Other local players without a predicted slot (joined after the seed) keep the old path's frames.
            // M4.11: also while the clock holds (no new host state): the message carries the snapshot/set acknowledgements.
            // Sending only after a predicted tick deadlocked on the lossy link (LanJoin e, hp1_rc1 run): the host held its
            // reliable snapshot deltas back until they were acknowledged, the client held its clock until a new snapshot
            // came, and nothing moved for the rest of the session.
            if (ran || n > 0)
            {
                var frames = pc.FramesToSend(Time.realtimeSinceStartupAsDouble);
                Net.SendInput(new InputMessage { Slots = frames });
            }
        }

        LocalPlayer PlayerOfSlot(int slot)
        {
            foreach (var p in Locals.Players) if (p.Slot == slot) return p;
            return null;
        }
    }
}
