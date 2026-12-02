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

        Dictionary<int, SimActorState> _prev = new Dictionary<int, SimActorState>();
        Dictionary<int, SimActorState> _cur = new Dictionary<int, SimActorState>();
        readonly List<SimActorState> _read = new List<SimActorState>();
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
            _cur.Clear();
            _prev.Clear();
            if (Sim == null) return;
            _read.Clear();
            Sim.ReadActors(_read);
            foreach (var s in _read) { _cur[s.Id] = s; _prev[s.Id] = s; }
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
                StepOnce(); ran++;
                if (ran < n && StepBudgetMs > 0 && _budget.Elapsed.TotalMilliseconds >= StepBudgetMs) { BudgetDropped += n - ran; break; }
            }
            TicksLastFrame = ran;
            return ran;
        }

        /// <summary>Runs exactly one tick now (ignores the clock).</summary>
        public void StepOnce()
        {
            int tick = Sim.Tick;
            var inputs = InputProvider?.Invoke(tick) ?? _neutral;
            _sw.Restart();
            Sim.Step(tick, inputs);
            LastStepMs = _sw.Elapsed.TotalMilliseconds;
            (_prev, _cur) = (_cur, _prev);
            _cur.Clear();
            _read.Clear();
            _sw.Restart();
            Sim.ReadActors(_read);
            foreach (var s in _read)
            {
                _cur[s.Id] = s;
                if (!_prev.ContainsKey(s.Id)) _prev[s.Id] = s; // new actor: no blend from nowhere
            }
            LastReadMs = _sw.Elapsed.TotalMilliseconds;
            AvgStepMs = AvgStepMs <= 0 ? LastStepMs : AvgStepMs + (LastStepMs - AvgStepMs) / 60.0;
            AvgReadMs = AvgReadMs <= 0 ? LastReadMs : AvgReadMs + (LastReadMs - AvgReadMs) / 60.0;
            TickCompleted?.Invoke(tick);
        }

        public bool TryGetPose(int id, out SimActorState state)
        {
            if (!_cur.TryGetValue(id, out var b)) { state = default; return false; }
            state = _prev.TryGetValue(id, out var a) ? SimPose.Lerp(a, b, Alpha) : b;
            return true;
        }

        public void CollectIds(List<int> into)
        {
            foreach (var id in _cur.Keys) into.Add(id);
        }

        /// <summary>Every actor state read at the end of the last tick, in the simulation's order (network snapshots).</summary>
        public IReadOnlyList<SimActorState> CurrentStates => _read;

        /// <summary>Raw state at the end of the last tick (no interpolation).</summary>
        public bool TryGetCurrent(int id, out SimActorState state) => _cur.TryGetValue(id, out state);
    }
}
