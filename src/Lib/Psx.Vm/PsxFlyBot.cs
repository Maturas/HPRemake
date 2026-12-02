using System;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 8, a test/automation tool like <see cref="PsxAutopilot"/>): flies HP1's broom
    /// (T1L1M003, Madam Hooch's training) through targets. On the broom Cross flies forwards, the stick's x turns and its
    /// y pitches (pulled back = climb, as the D-pad Down climbs). Each frame the target is the live strat of the block
    /// named <c>block</c> (first block string) that has a model and the largest scale (+0xD0: a hoop grows from its
    /// "embryo" before it counts), nearest first on a tie; the bot turns the flight direction (from the last two
    /// positions) towards it and climbs or dives to its height.
    /// </summary>
    public sealed class PsxFlyBot
    {
        readonly string _block;
        int _px = int.MinValue, _py, _pz;
        public Action<string> Log;
        /// <summary>Turn sign (+1: stick right turns the flight right as seen from above).</summary>
        public int TurnSign = 1;
        public int ClimbSign = 1;
        public int TurnGain = 160, ClimbDead = 300;
        /// <summary>Let go of Cross (slow down) while the target is more than this angle off the flight direction.</summary>
        public int SlowAngle = 4096;
        /// <summary>Offset added to the target's height (the hoop's centre above its origin).</summary>
        public int TargetDy;
        public uint Target { get; private set; }
        public int Targets { get; private set; }

        public PsxFlyBot(string block) { _block = block; }

        bool InBlock(StratVm vm, uint s)
        {
            int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
            foreach (var (o, w) in vm.Level.Strats)
                if (pc >= o && pc < o + w * 4) { var str = StratDisassembler.BlockStrings(vm.Level.D, o, w); return str.Count > 0 && str[0] == _block; }
            return false;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = PadBit.Cross; lx = ly = 0x80;
            uint p = vm.ObjA;
            if (p == 0) return;
            var r = vm.Ram;
            int x = r.S32(p + 0x34), y = r.S32(p + 0x38), z = r.S32(p + 0x3C);
            uint best = 0; int bs = 0; long bd = long.MaxValue;
            foreach (var s in vm.LiveStrats())
            {
                if (r.U32(s + 0xC8) == 0 || !InBlock(vm, s)) continue;
                int sc = r.S16(s + 0xD0);
                long d = Math.Abs((long)r.S32(s + 0x34) - x) + Math.Abs((long)r.S32(s + 0x3C) - z);
                if (sc > bs || (sc == bs && d < bd)) { bs = sc; bd = d; best = s; }
            }
            if (best != Target) { if (best != 0) { Targets++; Log?.Invoke($"t{vm.Tick} target {best:X} at {r.S32(best + 0x34)},{r.S32(best + 0x38)},{r.S32(best + 0x3C)} scale {bs}"); } Target = best; }
            int vx = _px == int.MinValue ? 0 : x - _px, vz = _px == int.MinValue ? 0 : z - _pz;
            _px = x; _py = y; _pz = z;
            if (best == 0) return;
            int tx = r.S32(best + 0x34), ty = r.S32(best + 0x38) + TargetDy, tz = r.S32(best + 0x3C);
            if (vx * (long)vx + vz * (long)vz < 400) { PsxAutopilot.Steer(vm, tx - x, tz - z, out lx, out ly); return; }
            int want = ObjOps.Ratan2(vm, tx - x, tz - z), have = ObjOps.Ratan2(vm, vx, vz);
            int err = ((want - have) % 4096 + 6144) % 4096 - 2048;   // -2048..2047
            lx = Math.Clamp(0x80 + TurnSign * err * TurnGain / 1024, 0, 255);
            // the broom reads the pitch from the D-pad bits the stick sets beyond 0x40 / 0xBF: climb or dive at full
            ly = Math.Abs(ty - y) < ClimbDead ? 0x80 : ClimbSign * (ty - y) > 0 ? 0xFF : 0;
            if (Math.Abs(err) > SlowAngle) pad = 0;   // "slow down to turn tighter"
        }
    }
}
