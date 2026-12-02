using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Client-side snapshot interpolation (M2.md §2: no own-player prediction until M4). Decoded actor states are
    /// kept per tick; the client renders at <c>newest − Delay</c> ticks, blending the two snapshots around the render
    /// tick, so a lost or late unreliable snapshot is bridged instead of shown as a hitch. Engine-free.
    /// </summary>
    public sealed class InterpolationBuffer
    {
        sealed class Entry
        {
            public int Tick;
            public readonly List<SimActorState> States = new List<SimActorState>();
            /// <summary>Actor id → index in <see cref="States"/> (PERF, backlog1: Sample matched ids by a linear scan per
            /// actor, O(n²) — ~2,000 actors in HP2 Grandstaircase_hub made every client frame cost millions of struct copies).</summary>
            public readonly Dictionary<int, int> Index = new Dictionary<int, int>();
        }

        readonly List<Entry> _entries = new List<Entry>();
        readonly Stack<Entry> _pool = new Stack<Entry>();

        /// <summary>Snapshots kept (≈0.5 s at 60 Hz).</summary>
        public int Capacity = 32;

        /// <summary>How far behind the newest snapshot the client renders, in ticks (4 = 67 ms of jitter cover).</summary>
        public double DelayTicks = 4;

        /// <summary>The render clock, in (fractional) ticks.</summary>
        public double RenderTick { get; private set; } = double.NaN;

        public int Count => _entries.Count;
        public int NewestTick => _entries.Count > 0 ? _entries[_entries.Count - 1].Tick : -1;
        public int OldestTick => _entries.Count > 0 ? _entries[0].Tick : -1;

        /// <summary>Adds a decoded snapshot (out-of-order arrivals are inserted; duplicates and too-old ones dropped).</summary>
        public void Add(int tick, IReadOnlyList<SimActorState> states)
        {
            int idx = _entries.Count;
            while (idx > 0 && _entries[idx - 1].Tick > tick) idx--;
            if (idx > 0 && _entries[idx - 1].Tick == tick) return;
            if (_entries.Count >= Capacity && idx == 0) return;
            var e = _pool.Count > 0 ? _pool.Pop() : new Entry();
            e.Tick = tick;
            e.States.Clear();
            e.Index.Clear();
            for (int i = 0; i < states.Count; i++)
            {
                var st = states[i];
                e.States.Add(st);
                if (!e.Index.ContainsKey(st.Id)) e.Index[st.Id] = i; // first occurrence, as the old linear scan found
            }
            _entries.Insert(idx, e);
            while (_entries.Count > Capacity) { _pool.Push(_entries[0]); _entries.RemoveAt(0); }
        }

        public void Clear() { foreach (var e in _entries) _pool.Push(e); _entries.Clear(); RenderTick = double.NaN; }

        /// <summary>
        /// Advances the render clock by <paramref name="deltaSeconds"/> of real time at 60 ticks/s, steering it
        /// gently (±10 % rate) toward newest − Delay and snapping if it is more than 15 ticks off.
        /// </summary>
        public void AdvanceClock(double deltaSeconds)
        {
            if (_entries.Count == 0) return;
            double target = NewestTick - DelayTicks;
            if (double.IsNaN(RenderTick) || Math.Abs(RenderTick - target) > 15) { RenderTick = target; return; }
            double err = target - RenderTick;
            double rate = 1.0 + Math.Max(-0.1, Math.Min(0.1, err * 0.05));
            RenderTick += deltaSeconds * SimClock.TicksPerSecond * rate;
        }

        /// <summary>Sets the render clock directly (tests).</summary>
        public void SetRenderTick(double t) => RenderTick = t;

        /// <summary>
        /// Writes the interpolated state of every actor at <paramref name="renderTick"/> into <paramref name="into"/>
        /// (cleared first). Before the oldest / after the newest snapshot the nearest one is held (no extrapolation).
        /// Actors only in the newer snapshot appear when it is reached; actors only in the older one vanish then.
        /// </summary>
        public bool Sample(double renderTick, Dictionary<int, SimActorState> into)
        {
            into.Clear();
            if (_entries.Count == 0 || double.IsNaN(renderTick)) return false;
            Entry a = _entries[0], b = null;
            if (renderTick <= a.Tick)
            {
                foreach (var s in a.States) into[s.Id] = s;
                return true;
            }
            for (int i = 1; i < _entries.Count; i++)
            {
                if (_entries[i].Tick >= renderTick) { a = _entries[i - 1]; b = _entries[i]; break; }
            }
            if (b == null)
            {
                foreach (var s in _entries[_entries.Count - 1].States) into[s.Id] = s;
                return true;
            }
            float t = (float)((renderTick - a.Tick) / (b.Tick - a.Tick));
            var aStates = a.States;
            var bStates = b.States;
            for (int i = 0; i < bStates.Count; i++)
            {
                var sb = bStates[i];
                if (a.Index.TryGetValue(sb.Id, out int ai)) into[sb.Id] = SimPose.Lerp(aStates[ai], sb, t);
                else if (t >= 1f) into[sb.Id] = sb;
            }
            if (t < 1f)
                for (int i = 0; i < aStates.Count; i++)
                {
                    int id = aStates[i].Id;
                    if (!into.ContainsKey(id) && !b.Index.ContainsKey(id)) into[id] = aStates[i];
                }
            return true;
        }

        public bool Sample(Dictionary<int, SimActorState> into) => Sample(RenderTick, into);
    }
}
