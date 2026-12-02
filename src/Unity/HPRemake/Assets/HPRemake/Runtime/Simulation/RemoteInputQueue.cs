using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Host-side queue of one remote player's input frames. Clients send every tick's frame with a sequence number
    /// and repeat the last few frames in each (unreliable) message, so a lost packet is covered by the next one.
    /// The host consumes one frame per tick: the next in sequence if it arrived, else the last frame repeated
    /// (held buttons kept, edges and mouse cleared). If frames pile up beyond <see cref="MaxBuffered"/> (client
    /// clock running fast or a burst after a stall) the oldest are merged away to keep latency bounded; their
    /// button-press edges and mouse motion are carried into the frame that is used so no tap or turn is lost.
    /// </summary>
    public sealed class RemoteInputQueue
    {
        readonly SortedDictionary<int, PlayerInputFrame> _pending = new SortedDictionary<int, PlayerInputFrame>();
        PlayerInputFrame _last;
        int _next = -1;

        public int MaxBuffered = 6;
        public int Buffered => _pending.Count;
        public int NextSequence => _next;
        /// <summary>Ticks for which no new frame was available (frame repeated).</summary>
        public int Starved { get; private set; }

        public void Push(int sequence, PlayerInputFrame frame)
        {
            if (_next >= 0 && sequence < _next) return; // already consumed
            if (_pending.ContainsKey(sequence)) return; // redundant copy
            _pending[sequence] = frame;
            if (_next < 0) _next = sequence;
        }

        public PlayerInputFrame Consume()
        {
            if (_pending.Count == 0) { Starved++; return _last = _last.Repeat(); }
            var carryPressed = PlayerButtons.None;
            float carryX = 0, carryY = 0;
            while (_pending.Count > MaxBuffered)
            {
                var first = First();
                carryPressed |= first.Value.Pressed;
                carryX += first.Value.MouseX;
                carryY += first.Value.MouseY;
                _pending.Remove(first.Key);
                _next = first.Key + 1;
            }
            var e = First();
            // A gap (lost frames never re-sent): skip to the oldest frame we have.
            _pending.Remove(e.Key);
            _next = e.Key + 1;
            var f = e.Value;
            f.Pressed |= carryPressed;
            f.MouseX += carryX;
            f.MouseY += carryY;
            return _last = f;
        }

        KeyValuePair<int, PlayerInputFrame> First()
        {
            foreach (var kv in _pending) return kv;
            return default;
        }

        /// <summary>The frame the last <see cref="Consume"/> returned (automation evidence).</summary>
        public PlayerInputFrame Last => _last;

        public void Clear() { _pending.Clear(); _last = default; _next = -1; Starved = 0; }
    }
}
