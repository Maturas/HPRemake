using System;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 9, a test/automation tool like <see cref="PsxRingBot"/>): answers HP1's
    /// Transfiguration timing game, the one a cast at "TransfiguringVagueThing" (T1L8M001 block 12D5BA) starts ("hit your
    /// symbol button at the right time in order to transfigure the statue"). Read from the block's loop +0x538 (12DAF2):
    /// while local 4 (the time left) is above 0 and local 3 is 0, a just-pressed Cross (var 0x41 &amp; 0x4000) counts when
    /// the cursor angle local 37 lies within 0x400 - 0x180·local 1 .. 0x400 + 0x200·local 1 and local 38 is 0 (no press yet
    /// this turn): local 5 (6 at the start) drops by one; any other Cross press adds two back (at most 6). The bot taps
    /// Cross once per turn when the cursor is well inside the window.
    /// </summary>
    public sealed class PsxTransfigBot
    {
        readonly int _block = -1, _words;
        public int Presses;
        public Action<string> Log;
        int _lastTurnAngle = int.MaxValue;
        bool _pressedThisTurn;

        public PsxTransfigBot(StratVm vm, string blockName = "TransfiguringVagueThing")
        {
            foreach (var (o, w) in vm.Level.Strats)
                if (StratDisassembler.BlockStrings(vm.Level.D, o, w).Contains(blockName)) { _block = o; _words = w; }
        }

        /// <summary>The strat whose timing game runs (pc in the loop from +0x538 in T1L8M001, +0x520 in T1L4M001's copy of the block: from +0x520, local 4 &gt; 0), or 0.</summary>
        public uint Active(StratVm vm)
        {
            if (_block < 0) return 0;
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc < _block + 0x520 || pc >= _block + _words * 4) continue;
                uint loc = vm.Ram.U32(s + StratField.Locals);
                if (vm.Ram.S32(loc + 4 * 4) > 0 && vm.Ram.S32(loc + 3 * 4) == 0 && vm.Ram.S32(loc + 5 * 4) > 0) return s;
            }
            return 0;
        }

        /// <summary>True (with the pad) while the game runs: Cross on one frame inside the window each turn, else nothing.</summary>
        public bool Next(StratVm vm, out uint pad)
        {
            pad = 0;
            uint s = Active(vm);
            if (s == 0) return false;
            uint loc = vm.Ram.U32(s + StratField.Locals);
            int ang = vm.Ram.S32(loc + 37 * 4) >> 12, lvl = Math.Max(1, vm.Ram.S32(loc + 1 * 4) >> 12);
            if (ang < _lastTurnAngle) _pressedThisTurn = false;   // the cursor wrapped: a new turn
            _lastTurnAngle = ang;
            int lo = 0x400 - 0x180 * lvl, hi = 0x400 + 0x200 * lvl;
            if (!_pressedThisTurn && vm.Ram.S32(loc + 38 * 4) == 0 && ang > lo + 150 && ang < hi - 250)
            {
                pad = PadBit.Cross; _pressedThisTurn = true; Presses++;
                Log?.Invoke($"t{vm.Tick} transfig press at angle {ang}, left {vm.Ram.S32(loc + 5 * 4) >> 12}");
            }
            return true;
        }
    }
}
