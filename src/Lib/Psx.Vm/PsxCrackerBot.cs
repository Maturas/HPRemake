using System;
using System.Collections.Generic;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 p1spell, a test/automation tool like <see cref="PsxAutopilot"/>): plays the wizard-cracker
    /// boss of HP1 T1L1M006 (Malfoy, Crabbe and Goyle). The fight has no spell: the bosses throw crackers (strat
    /// "CGWizardCracker"); one that lands and is run into while the stick is pushed before its fuse ends becomes a
    /// carried "CGWizardCrackerPickup" (the cracker's type-4 handler, block +0x19C), which Cross throws at the current
    /// target (global 59). The bot steps away from a flying cracker's landing point (start + delta, locals 2..7), runs
    /// into a landed one (local 8 = 0, var 0x1A bit 0x40000000 clear, local 0 = 0) and taps Cross while carrying
    /// (global 89 = the pickup).
    /// </summary>
    public sealed class PsxCrackerBot
    {
        readonly int _cracker = -1, _crackerWords;
        int _frame, _still, _tgtX, _tgtZ;
        public int Pickups, Throws;
        uint _held;
        public Action<string> Log;
        public int DangerRadius = 1400;
        /// <summary>The middle of the T1L1M006 arena (between the four portcullis doors, in front of the bosses).</summary>
        public int ArenaX = 34816, ArenaZ = 12000;

        public PsxCrackerBot(StratVm vm)
        {
            foreach (var (o, w) in vm.Level.Strats)
            {
                var s = StratDisassembler.BlockStrings(vm.Level.D, o, w);
                if (s.Count > 0 && s[0] == "CGWizardCracker") { _cracker = o; _crackerWords = w; }
            }
        }

        IEnumerable<uint> Crackers(StratVm vm)
        {
            if (_cracker < 0) yield break;
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc >= _cracker && pc < _cracker + _crackerWords * 4) yield return s;
            }
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = 0x80; ly = 0x80;
            _frame++;
            uint p = vm.ObjA;
            if (p == 0) return;
            var r = vm.Ram;
            int px = r.S32(p + 0x34), pz = r.S32(p + 0x3C);
            uint held = (uint)vm.Global(89);
            if (held != 0 && held != _held) { Pickups++; Log?.Invoke($"t{vm.Tick} picked up a cracker"); }
            if (held == 0 && _held != 0) { Throws++; Log?.Invoke($"t{vm.Tick} cracker gone (thrown)"); }
            _held = held;
            // the target (global 59) stands still while it throws its own cracker (60-70 ticks); the carried cracker
            // flies 32 ticks after a ~26-tick throw anim, so it is thrown as soon as the target stops
            uint tgt = (uint)vm.Global(59);
            int tx0 = tgt == 0 ? 0 : r.S32(tgt + 0x34), tz0 = tgt == 0 ? 0 : r.S32(tgt + 0x3C);
            _still = tgt != 0 && tx0 == _tgtX && tz0 == _tgtZ ? _still + 1 : 0;
            _tgtX = tx0; _tgtZ = tz0;
            if (held != 0 && _still >= 2 && _frame % 8 < 2) pad |= PadBit.Cross;
            // danger: where flying crackers land and landed ones that will explode (not pickable); flee along the sum
            // of the away vectors, else run into the nearest pickable cracker
            uint best = 0; long bestD = long.MaxValue;
            double fx = 0, fz = 0; bool flee = false;
            foreach (var c in Crackers(vm))
            {
                uint loc = r.U32(c + StratField.Locals);
                int cx = r.S32(c + 0x34), cz = r.S32(c + 0x3C);
                bool flying = r.S32(loc + 8 * 4) != 0;
                bool pickable = !flying && (r.U32(c + 0xA4) & 0x40000000) == 0 && r.S32(loc) == 0;
                int dxp = cx, dzp = cz;
                if (flying) { dxp = r.S32(loc + 2 * 4) + r.S32(loc + 5 * 4); dzp = r.S32(loc + 4 * 4) + r.S32(loc + 7 * 4); }
                if (!pickable)
                {
                    // a big cracker (local 0 set) explodes with sphere radius 1843 (block +0x688), a small one with 614
                    int rad = r.S32(loc) != 0 ? DangerRadius + 1300 : DangerRadius;
                    double ddx = px - dxp, ddz = pz - dzp, dd = Math.Sqrt(ddx * ddx + ddz * ddz);
                    if (dd < rad)
                    {
                        flee = true;
                        if (dd < 50) { ddx = 1; ddz = 0; dd = 1; }
                        fx += ddx / dd * (rad - dd); fz += ddz / dd * (rad - dd);
                    }
                    continue;
                }
                if (held != 0) continue;
                long d = (long)(px - cx) * (px - cx) + (long)(pz - cz) * (pz - cz);
                if (d < bestD) { bestD = d; best = c; }
            }
            int tx, tz;
            if (flee)
            {
                // away from the danger, but not into the arena wall: when the way out leads away from the arena's
                // middle and the player is far from it, step sideways (the perpendicular nearer the middle)
                double fl = Math.Sqrt(fx * fx + fz * fz) + 1e-6, ux = fx / fl, uz = fz / fl;
                double cx = ArenaX - px, cz = ArenaZ - pz, cl = Math.Sqrt(cx * cx + cz * cz) + 1e-6;
                if (cl > 3500 && ux * cx + uz * cz < 0)
                {
                    double sx = -uz, sz = ux;
                    if (sx * cx + sz * cz < 0) { sx = -sx; sz = -sz; }
                    ux = sx; uz = sz;
                }
                tx = px + (int)(ux * 2000); tz = pz + (int)(uz * 2000);
            }
            else if (best != 0) { tx = r.S32(best + 0x34); tz = r.S32(best + 0x3C); }
            else return;
            int ang = ObjOps.Ratan2(vm, tx - px, tz - pz) - r.S16(0x8007898E);
            lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
        }
    }
}
