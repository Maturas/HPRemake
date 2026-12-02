using System;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Fixed-step accumulator (engine-free so it can be tested without a player loop): frame time × game speed is
    /// accumulated and spent in whole 1/60 s ticks; the remainder gives the render interpolation alpha.
    /// Doubles plus a 1 ns tolerance make "1 s of frames at any frame rate = exactly 60 ticks" hold despite
    /// rounding of the per-frame delta (37 × (1/37) ≠ 1 in binary floating point).
    /// </summary>
    public sealed class TickClock
    {
        public const double Epsilon = 1e-9;

        double _acc;
        double _speed = 1.0;

        /// <summary>Game-speed multiplier (QoL setting; 1 = original speed). Clamped to [0, 8].</summary>
        public double Speed
        {
            get => _speed;
            set => _speed = double.IsNaN(value) ? 1.0 : Math.Max(0.0, Math.Min(8.0, value));
        }

        /// <summary>
        /// At most this many ticks per <see cref="Advance"/>; time beyond it is dropped (a long hitch slows the game
        /// down instead of freezing it in a catch-up spiral).
        /// </summary>
        public int MaxTicksPerAdvance = 12;

        /// <summary>Ticks dropped by the <see cref="MaxTicksPerAdvance"/> clamp since creation.</summary>
        public long DroppedTicks { get; private set; }

        /// <summary>Unspent simulated time in seconds (0 ≤ x &lt; one tick).</summary>
        public double Accumulator => _acc;

        /// <summary>Render interpolation factor between the previous and the current tick, in [0, 1).</summary>
        public float Alpha => (float)Math.Max(0.0, Math.Min(0.999999, _acc / SimClock.TickSeconds));

        /// <summary>Adds a frame of <paramref name="deltaSeconds"/> real time; returns the number of ticks to run now.</summary>
        public int Advance(double deltaSeconds)
        {
            if (!(deltaSeconds > 0)) return 0; // also rejects NaN
            _acc += deltaSeconds * _speed;
            int n = (int)Math.Floor((_acc + Epsilon) / SimClock.TickSeconds);
            if (n <= 0) return 0;
            _acc -= n * SimClock.TickSeconds;
            if (_acc < 0) _acc = 0;
            if (n > MaxTicksPerAdvance)
            {
                DroppedTicks += n - MaxTicksPerAdvance;
                n = MaxTicksPerAdvance;
            }
            return n;
        }

        public void Reset() { _acc = 0; }
    }
}
