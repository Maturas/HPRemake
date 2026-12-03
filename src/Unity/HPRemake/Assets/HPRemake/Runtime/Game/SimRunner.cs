using System;
using System.Collections.Generic;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>Where presentation reads (interpolated) actor states from: the local SimRunner or the net client's buffer.</summary>
    public interface IPoseSource
    {
        /// <summary>Interpolated state of an actor for this frame.</summary>
        bool TryGetPose(int id, out SimActorState state);
        /// <summary>Ids of every actor to draw this frame.</summary>
        void CollectIds(List<int> into);
        /// <summary>Latest simulated/received tick (HUD).</summary>
        int CurrentTick { get; }
    }

    /// <summary>
    /// Steps an <see cref="ISimulation"/> at a fixed 60 Hz from an accumulator (M2.md §2 "Unity presentation"):
    /// real frame time × game speed is spent in whole ticks (<see cref="TickClock"/>), the render frame rate is free
    /// (uncapped unless the frame-limit setting says otherwise), and actor states are interpolated between the
    /// previous and the current tick by the leftover fraction (<see cref="Alpha"/>). Runs on unscaled real time;
    /// Unity's Time.timeScale is not used by the game.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class SimRunner : MonoBehaviour, IPoseSource
    {
        public ISimulation Sim { get; private set; }
        public readonly TickClock Clock = new TickClock();

        /// <summary>Supplies the input frames of tick <c>t</c> (index = player slot). Null = neutral input.</summary>
        public Func<int, IReadOnlyList<PlayerInputFrame>> InputProvider;

        /// <summary>Raised after every tick with the tick number just computed (net broadcast, events).</summary>
        public event Action<int> TickCompleted;

        /// <summary>Raised once per frame before any tick runs (input devices are sampled here).</summary>
        public event Action BeforeTicks;

        /// <summary>Drive from Update (false: call <see cref="Advance"/> yourself — tests, batch captures).</summary>
        public bool AutoRun = true;
        public bool Paused;

        /// <summary>Game-speed multiplier (QoL setting, host only; clients follow the host's snapshots).</summary>
        public float GameSpeed
        {
            get => (float)Clock.Speed;
            set => Clock.Speed = value;
        }

        public float Alpha => Clock.Alpha;

        /// <summary>Cost of the last tick: Sim.Step and the ReadActors that follows it (ms, wall time).</summary>
        public double LastStepMs { get; private set; }
        public double LastReadMs { get; private set; }
        /// <summary>Exponential moving averages (≈ last second) of the two costs above.</summary>
        public double AvgStepMs { get; private set; }
        public double AvgReadMs { get; private set; }
        readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();
        public int TicksLastFrame { get; private set; }
        /// <summary>Wall time a frame may spend on ticks before the rest are dropped (ms; 0 = no limit). L1.</summary>
        public double StepBudgetMs = 40;
        /// <summary>Ticks dropped by <see cref="StepBudgetMs"/> since creation (tests, status log).</summary>
        public long BudgetDropped { get; private set; }
        readonly System.Diagnostics.Stopwatch _budget = new System.Diagnostics.Stopwatch();
        public int CurrentTick => Sim?.Tick ?? 0;

        // PERF round 2 (docs/milestones/PERF.md): the states of the last two reads are kept as the read lists themselves
        // with an id → index map each (before: two Dictionary<int, SimActorState> refilled per tick, ~2,000 inserts of a
        // ~200-byte struct per tick in Grandstaircase_hub). Same lookups, same last-wins rule for a duplicate id.
        List<SimActorState> _read = new List<SimActorState>(), _prevRead = new List<SimActorState>();
        Dictionary<int, int> _curIdx = new Dictionary<int, int>(), _prevIdx = new Dictionary<int, int>();
        /// <summary>The last tick ran without reading the actors (catch-up): the read lists are older than the simulation.</summary>
        bool _readStale;
        /// <summary>Ticks whose actor read was skipped because a later tick of the same frame replaced it (status, tests).</summary>
        public long ReadsSkipped { get; private set; }
        PlayerInputFrame[] _neutral = Array.Empty<PlayerInputFrame>();
        double _lastTime = double.NaN;

        public void Begin(ISimulation sim)
        {
            Sim = sim ?? throw new ArgumentNullException(nameof(sim));
            _neutral = new PlayerInputFrame[sim.MaxPlayers];
            Clock.Reset();
            _lastTime = double.NaN;
            ResetInterpolation();
        }

        /// <summary>Re-reads the actors without blending (after Restore, join/leave or a teleport).</summary>
        public void ResetInterpolation()
        {
            _curIdx.Clear();
            _prevIdx.Clear();
            _read.Clear();
            _prevRead.Clear();
            _readStale = false;
            if (Sim == null) return;
            Sim.ReadActors(_read);
            Index(_read, _curIdx);   // no previous states: every pose is the current one
        }

        static void Index(List<SimActorState> list, Dictionary<int, int> into)
        {
            into.Clear();
            for (int k = 0; k < list.Count; k++) into[list[k].Id] = k;
        }

        void Update()
        {
            if (!AutoRun || Sim == null) return;
            double now = Time.unscaledTimeAsDouble;
            double dt = double.IsNaN(_lastTime) ? 0 : now - _lastTime;
            _lastTime = now;
            Advance(dt);
        }

        /// <summary>Adds real time and runs the ticks it pays for; returns how many ran.</summary>
        public int Advance(double deltaSeconds)
        {
            BeforeTicks?.Invoke();
            int n = Paused || Sim == null ? 0 : Clock.Advance(deltaSeconds);
            int ran = 0;
            // A tick may pause the runner (level change requested): the remaining ticks of this frame are dropped.
            // Not the original (owner feedback L1, 2026-11-13): a frame spends at most StepBudgetMs on ticks. When the
            // simulation costs more than real time (Grandstaircase_hub in the editor), the catch-up of up to 12 ticks
            // per frame made every frame slower still (frames of 0.8 s); now the game runs slower instead and the
            // frame rate stays usable. The ticks not run are dropped like the clock's own clamp (no determinism change:
            // a tick is never split, inputs are per tick).
            _budget.Restart();
            for (int i = 0; i < n && !Paused; i++)
            {
                // PERF round 2 (not the original; presentation only): a frame that catches up 3+ ticks reads the actors only
                // after its last two (the poses blend between those); the earlier reads were overwritten unused. The
                // simulation runs the same ticks with the same inputs.
                StepOnce(read: i >= n - 2); ran++;
                if (ran < n && StepBudgetMs > 0 && _budget.Elapsed.TotalMilliseconds >= StepBudgetMs) { BudgetDropped += n - ran; break; }
            }
            if (_readStale && Sim != null) ReadNow();   // stopped early (budget, pause) after a tick that skipped its read
            TicksLastFrame = ran;
            return ran;
        }

        /// <summary>Runs exactly one tick now (ignores the clock).</summary>
        public void StepOnce() => StepOnce(true);

        void StepOnce(bool read)
        {
            int tick = Sim.Tick;
            var inputs = InputProvider?.Invoke(tick) ?? _neutral;
            _sw.Restart();
            Sim.Step(tick, inputs);
            LastStepMs = _sw.Elapsed.TotalMilliseconds;
            if (read) ReadNow();
            else { _readStale = true; ReadsSkipped++; LastReadMs = 0; }
            AvgStepMs = AvgStepMs <= 0 ? LastStepMs : AvgStepMs + (LastStepMs - AvgStepMs) / 60.0;
            AvgReadMs = AvgReadMs <= 0 ? LastReadMs : AvgReadMs + (LastReadMs - AvgReadMs) / 60.0;
            TickCompleted?.Invoke(tick);
        }

        /// <summary>Reads the actors after the tick just run: the current states become the previous ones.</summary>
        void ReadNow()
        {
            (_prevRead, _read) = (_read, _prevRead);
            (_prevIdx, _curIdx) = (_curIdx, _prevIdx);
            // After skipped reads the previous states are several ticks old: no blend from them (the poses snap).
            if (_readStale) { _prevRead.Clear(); _prevIdx.Clear(); _readStale = false; }
            _read.Clear();
            _sw.Restart();
            long t0 = PerfDetail.Now();
            Sim.ReadActors(_read);
            PerfDetail.Add(PerfDetail.ReadSim, t0);
            t0 = PerfDetail.Now();
            Index(_read, _curIdx);
            PerfDetail.Add(PerfDetail.ReadIndex, t0);
            LastReadMs = _sw.Elapsed.TotalMilliseconds;
        }


        public bool TryGetPose(int id, out SimActorState state)
        {
            if (!_curIdx.TryGetValue(id, out int k)) { state = default; return false; }
            // A new actor (not in the previous read) is drawn where it is: no blend from nowhere.
            state = _prevIdx.TryGetValue(id, out int j) ? SimPose.Lerp(_prevRead[j], _read[k], Alpha) : _read[k];
            return true;
        }

        public void CollectIds(List<int> into)
        {
            foreach (var id in _curIdx.Keys) into.Add(id);
        }

        /// <summary>Every actor state read at the end of the last tick, in the simulation's order (network snapshots).</summary>
        public IReadOnlyList<SimActorState> CurrentStates => _read;

        /// <summary>Raw state at the end of the last tick (no interpolation).</summary>
        public bool TryGetCurrent(int id, out SimActorState state)
        {
            if (_curIdx.TryGetValue(id, out int k)) { state = _read[k]; return true; }
            state = default;
            return false;
        }
    }
}
