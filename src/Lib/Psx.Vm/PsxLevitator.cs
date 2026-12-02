using System;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 6, p1more; a test/automation tool like <see cref="PsxAutopilot"/>): HP1's Wingardium
    /// Leviosa as the player does it. With an object targeted, holding Cross levitates it (HUD "&gt;Levitate [Drop"), the
    /// stick moves it (camera-relative, like the player), Triangle drops it. The bot holds Cross and steers the nearest live
    /// strat of the block named <c>block</c> (its first block string) towards (x, z); within <see cref="Radius"/> it
    /// releases the stick and taps Triangle.
    /// </summary>
    public sealed class PsxLevitator
    {
        readonly string _block;
        readonly int _x, _z;
        int _frame;
        public int Radius = 250;
        public Action<string> Log;
        /// <summary>The object has been within <see cref="Radius"/> of the target.</summary>
        public bool Arrived { get; private set; }

        public PsxLevitator(string block, int x, int z) { _block = block; _x = x; _z = z; }

        uint Nearest(StratVm vm)
        {
            uint p = vm.ObjA, best = 0;
            long bd = long.MaxValue;
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                bool match = false;
                foreach (var (o, w) in vm.Level.Strats)
                    if (pc >= o && pc < o + w * 4) { var str = StratDisassembler.BlockStrings(vm.Level.D, o, w); match = str.Count > 0 && str[0] == _block; break; }
                if (!match) continue;
                long d = Math.Abs((long)vm.Ram.S32(s + 0x34) - vm.Ram.S32(p + 0x34)) + Math.Abs((long)vm.Ram.S32(s + 0x3C) - vm.Ram.S32(p + 0x3C));
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = 0x80; ly = 0x80;
            _frame++;
            if (vm.ObjA == 0) return;
            uint o = Nearest(vm);
            if (o == 0) return;
            int dx = _x - vm.Ram.S32(o + 0x34), dz = _z - vm.Ram.S32(o + 0x3C);
            int d = (int)Math.Sqrt((double)dx * dx + (double)dz * dz);
            if (_frame % 20 == 0) Log?.Invoke($"t{vm.Tick} object {vm.Ram.S32(o + 0x34)},{vm.Ram.S32(o + 0x38)},{vm.Ram.S32(o + 0x3C)} distance {d}");
            if (d < Radius) { Arrived = true; if (_frame % 8 < 2) pad = PadBit.Triangle; return; }
            pad = PadBit.Cross;
            int ang = ObjOps.Ratan2(vm, dx, dz) - vm.Ram.S16(0x8007898E);
            lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
        }
    }
}
