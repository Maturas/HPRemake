using System;
using System.Collections.Generic;

namespace HP.Sim.Net
{
    /// <summary>
    /// Not the original (M4.7, docs/milestones/M4.7.md §3): one player's input frames keyed by the host tick they are
    /// meant for. Client: what it predicted with (replayed after a correction) and what it still has to send.
    /// A ring of <see cref="Capacity"/> ticks.
    /// </summary>
    public sealed class InputTimeline
    {
        public const int Capacity = 256;
        readonly DeviceInput[] _frames = new DeviceInput[Capacity];
        readonly int[] _ticks = new int[Capacity];

        public InputTimeline() { for (int i = 0; i < Capacity; i++) _ticks[i] = int.MinValue; }

        /// <summary>Newest tick stored (int.MinValue when empty).</summary>
        public int Newest { get; private set; } = int.MinValue;

        public void Set(int tick, in DeviceInput f)
        {
            int i = Index(tick);
            _ticks[i] = tick;
            _frames[i] = f;
            if (tick > Newest) Newest = tick;
        }

        public bool TryGet(int tick, out DeviceInput f)
        {
            int i = Index(tick);
            if (_ticks[i] == tick) { f = _frames[i]; return true; }
            f = default;
            return false;
        }

        /// <summary>The frame for <paramref name="tick"/>, or the empty frame.</summary>
        public DeviceInput Get(int tick) => TryGet(tick, out var f) ? f : default;

        static int Index(int tick) => (int)((uint)tick % Capacity);
    }

    /// <summary>
    /// Not the original (M4.7 §3): the host's buffer of one remote player's frames, keyed by target tick. The host
    /// consumes exactly the frame of the tick it steps; a missing frame (late or lost) is substituted by the last held
    /// axes/buttons without press edges and mouse counts; when such a frame arrives later its press edges and mouse
    /// counts go into the next consumed frame (no jump or cast is lost). Reports the margin (how many ticks of future
    /// input it held when it consumed a tick) for the client's lead control.
    /// </summary>
    public sealed class HostInputBuffer
    {
        const int Window = 256;
        readonly DeviceInput[] _frames = new DeviceInput[Window];
        readonly int[] _ticks = new int[Window];
        /// <summary>Per consumed tick: 1 = real frame, 2 = substituted (late frame not seen yet), 3 = substituted and carried.</summary>
        readonly byte[] _status = new byte[Window];
        readonly int[] _statusTick = new int[Window];
        DeviceInput _last;
        DeviceButtons _carryPressed;
        float _carryX, _carryY;

        public HostInputBuffer()
        {
            for (int i = 0; i < Window; i++) { _ticks[i] = int.MinValue; _statusTick[i] = int.MinValue; }
        }

        /// <summary>Next tick to be consumed (int.MinValue before the first consume).</summary>
        public int NextTick { get; private set; } = int.MinValue;
        /// <summary>Newest tick received.</summary>
        public int NewestTick { get; private set; } = int.MinValue;
        /// <summary>NewestTick − consumed tick at the last consume (negative: the host is ahead of the client's input).</summary>
        public int LastMargin { get; private set; }
        public int Received { get; private set; }
        public int Consumed { get; private set; }
        public int Substituted { get; private set; }
        public int LateCarried { get; private set; }
        /// <summary>Frames received for ticks already consumed with their real frame (redundant copies).</summary>
        public int Redundant { get; private set; }

        public void Put(int tick, in DeviceInput f)
        {
            Received++;
            if (tick > NewestTick) NewestTick = tick;
            if (NextTick != int.MinValue && tick < NextTick)
            {
                int si = Index(tick);
                if (_statusTick[si] == tick && _status[si] == 2)
                {
                    _status[si] = 3;
                    _carryPressed |= f.Pressed;
                    _carryX += f.MouseX;
                    _carryY += f.MouseY;
                    LateCarried++;
                }
                else Redundant++;
                return;
            }
            int i = Index(tick);
            _ticks[i] = tick;
            _frames[i] = f;
        }

        /// <summary>The frame for host tick <paramref name="tick"/> (ticks are consumed in increasing order).</summary>
        public DeviceInput Consume(int tick, out bool substituted)
        {
            NextTick = tick + 1;
            Consumed++;
            LastMargin = NewestTick == int.MinValue ? -1 : NewestTick - tick;
            int i = Index(tick);
            DeviceInput f;
            if (_ticks[i] == tick)
            {
                f = _frames[i];
                _ticks[i] = int.MinValue;
                substituted = false;
                SetStatus(tick, 1);
            }
            else
            {
                f = _last;
                f.Pressed = DeviceButtons.None;
                f.MouseX = 0f;
                f.MouseY = 0f;
                substituted = true;
                Substituted++;
                SetStatus(tick, 2);
            }
            if (_carryPressed != DeviceButtons.None || _carryX != 0f || _carryY != 0f)
            {
                f.Pressed |= _carryPressed;
                f.MouseX += _carryX;
                f.MouseY += _carryY;
                _carryPressed = DeviceButtons.None;
                _carryX = _carryY = 0f;
            }
            _last = f;
            return f;
        }

        void SetStatus(int tick, byte s) { int i = Index(tick); _statusTick[i] = tick; _status[i] = s; }
        static int Index(int tick) => (int)((uint)tick % Window);
    }

    /// <summary>
    /// Not the original (M4.7 §3, "host speed with clients"): keeps a client's lead over the host so that its frames
    /// arrive <see cref="TargetMargin"/> ticks early. The host reports its margin with every snapshot; the client stretches
    /// or shrinks its tick interval by up to <see cref="MaxAdjust"/> (a slow host slows its clients down instead of
    /// piling up their input). Far off (start, stall, lag spike): <see cref="Jump"/> tells the client to skip ahead or
    /// hold ticks at once.
    /// </summary>
    public sealed class LeadController
    {
        public float TargetMargin = 2f;
        /// <summary>Extra margin per tick of observed margin jitter (spread of the last reports).</summary>
        public float JitterFactor = 1f;
        public float MaxAdjust = 0.08f;
        /// <summary>Interval change per tick of margin error.</summary>
        public float Gain = 0.02f;
        public int JumpThreshold = 12;

        float _avg = float.NaN;
        readonly float[] _recent = new float[30];
        int _n, _head;

        /// <summary>Smoothed margin (ticks).</summary>
        public float Margin => float.IsNaN(_avg) ? 0f : _avg;
        /// <summary>Current target including jitter allowance.</summary>
        public float Target { get; private set; }

        /// <summary>Feeds the host's reported margin (once per snapshot).</summary>
        public void Report(int margin)
        {
            _recent[_head] = margin;
            _head = (_head + 1) % _recent.Length;
            if (_n < _recent.Length) _n++;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < _n; i++) { lo = Math.Min(lo, _recent[i]); hi = Math.Max(hi, _recent[i]); }
            Target = TargetMargin + JitterFactor * (hi - lo) * 0.5f;
            _avg = float.IsNaN(_avg) ? margin : _avg + 0.1f * (margin - _avg);
        }

        /// <summary>Client tick interval scale: &lt; 1 runs faster (margin too small), &gt; 1 slower.</summary>
        public float IntervalScale
        {
            get
            {
                float b = HostRateScale;
                if (float.IsNaN(_avg)) return b;
                float s = 1f + Gain * (_avg - Target);
                return b * Math.Max(1f - MaxAdjust, Math.Min(1f + MaxAdjust, s));
            }
        }

        // Host rate: a host that cannot keep 60 Hz (heavy map, slow machine) steps fewer ticks per second; the client
        // follows its measured rate (60 / rate) and the margin term only trims around it.
        int _rateTick0 = int.MinValue;
        double _rateTime0;
        float _rate = float.NaN;
        /// <summary>Measured host ticks per second (NaN until 1 s of snapshots arrived).</summary>
        public float HostRate => _rate;
        /// <summary>60 / measured host rate, clamped to [0.8, 1.5]; 1 until measured.</summary>
        public float HostRateScale => float.IsNaN(_rate) ? 1f : Math.Max(0.8f, Math.Min(1.5f, 60f / _rate));

        /// <summary>Feeds the arrival of a host snapshot (its tick and the client's clock in seconds).</summary>
        public void ReportHostTick(int hostTick, double timeSeconds)
        {
            if (_rateTick0 == int.MinValue) { _rateTick0 = hostTick; _rateTime0 = timeSeconds; return; }
            double dt = timeSeconds - _rateTime0;
            if (dt < 1.0) return;
            float r = (float)((hostTick - _rateTick0) / dt);
            _rate = float.IsNaN(_rate) ? r : _rate + 0.5f * (r - _rate);
            _rateTick0 = hostTick;
            _rateTime0 = timeSeconds;
        }

        /// <summary>Ticks to skip ahead (&gt; 0) or to hold (&lt; 0) at once when the margin is far off; 0 otherwise.
        /// The caller applies it and calls <see cref="ResetAfterJump"/>.</summary>
        public int Jump
        {
            get
            {
                if (float.IsNaN(_avg)) return 0;
                float e = _avg - Target;
                if (e < -JumpThreshold || e > 3 * JumpThreshold) return (int)Math.Round(-e);
                return 0;
            }
        }

        public void ResetAfterJump(int jumped) { if (!float.IsNaN(_avg)) _avg += jumped; for (int i = 0; i < _n; i++) _recent[i] += jumped; }
    }
}
