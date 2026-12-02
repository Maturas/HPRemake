using System;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 7, a test/automation tool like <see cref="PsxLessonBot"/>): answers HP1's spell-power
    /// ring, the symbol game a spell-test target runs once a cast has reached it ("Hit the correct symbols and you'll build
    /// up enough spell power"). Read from HP1 T1L2M001's "HerbologyTestBunny" (block 148FF6, the loop +0x7AC.. called from
    /// the burn loop +0x1120): the symbol list is locals 6..10, copied to a heap buffer (local 53, op 0x1AD); symbol k is
    /// the button of table local 54 = { Circle, Triangle, Square, Cross }; local 32 is the symbols already hit (5 wins:
    /// local 31 = 1), local 33 the cursor going round (0..32 = one turn), local 40 the slot of the current symbol, local 0
    /// the window. A press counts when var 0x3F (just pressed) &amp; 0xF000 is the expected button and the cursor is within
    /// the window of slot local 40 or local 40 + 1 (op 0x14D angle difference of the positions &lt;&lt; 7); a wrong or
    /// mistimed press takes one symbol back. The bot presses the expected button once each time the cursor enters the
    /// window.
    /// </summary>
    public sealed class PsxRingBot
    {
        readonly int _block = -1, _words;
        bool _pressed;
        public int Presses;
        public Action<string> Log;
        public bool Found => _block >= 0;

        public PsxRingBot(StratVm vm, string blockName = "HerbologyTestBunny")
        {
            foreach (var (o, w) in vm.Level.Strats)
                if (StratDisassembler.BlockStrings(vm.Level.D, o, w).Contains(blockName)) { _block = o; _words = w; }
        }

        /// <summary>The strat whose ring is running (local 39 and the symbol buffer local 53 set), or 0.</summary>
        public uint Active(StratVm vm)
        {
            if (_block < 0) return 0;
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc < _block || pc >= _block + _words * 4) continue;
                uint loc = vm.Ram.U32(s + StratField.Locals);
                if (loc != 0 && vm.Ram.S32(loc + 39 * 4) != 0 && vm.Ram.S32(loc + 53 * 4) != 0 && vm.Ram.S32(loc + 31 * 4) == 0) return s;
            }
            return 0;
        }

        static int AngDiff(int a) { a &= 0xFFFFFF; if (a >= 0x800000) a -= 0x1000000; return Math.Abs(a); }

        /// <summary>The pad while the ring runs (false when no ring is active).</summary>
        public bool Next(StratVm vm, out uint pad)
        {
            pad = 0;
            uint s = Active(vm);
            if (s == 0) { _pressed = false; return false; }
            var r = vm.Ram;
            uint loc = r.U32(s + StratField.Locals);
            int L(int i) => r.S32(loc + (uint)(i * 4));
            int idx = L(32) >> 12;
            if (idx < 0 || idx > 4) return true;
            int sym = L(6 + idx) >> 12;
            int win = L(0) << 7, c = L(33) << 7, slot = L(40) << 7;
            bool inWin = AngDiff(c - slot) < win || AngDiff(c - (slot + (0x10000 << 7))) < win;
            if (inWin && !_pressed && sym >= 0 && sym <= 3)
            {
                pad = sym switch { 0 => PadBit.Circle, 1 => PadBit.Triangle, 2 => PadBit.Square, _ => PadBit.Cross };
                _pressed = true;
                Presses++;
                Log?.Invoke($"t{vm.Tick} ring symbol {idx} = {sym}");
            }
            else if (!inWin) _pressed = false;
            return true;
        }
    }
}
