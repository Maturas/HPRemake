using System;
using System.Collections.Generic;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 11, a test/automation tool like <see cref="PsxAutopilot"/>): HP1 T1L8M004's kitten
    /// room (door 9). The kitten (block 100EFE " fall") hops round nine "WallBlock" pillars over a void and drops
    /// "BonusBouncingHubItemTimed" beans on the pillars it lands on. The bot goes for the nearest bean: on the same
    /// footing it walks into it; otherwise it jumps (a <see cref="PsxPlatformBot"/> running jump, no jump button in HP1)
    /// to the pillar nearest to the bean, or to the pillar on the way when that one is farther than
    /// <see cref="MaxHop"/>. After a fall the level puts Harry back on the start floor and the bot starts again from
    /// there. Done when <see cref="Until"/> holds (or after <see cref="MaxFrames"/>).
    /// </summary>
    public sealed class PsxKittenBot
    {
        public string PillarBlock = "WallBlock", BeanBlock = "BonusBouncingHubItemTimed";
        /// <summary>Longest jump tried (pillar centre to centre); the pillars stand about 5,500 apart.</summary>
        public int MaxHop = 7000;
        /// <summary>A bean this close (and within 1,200 in height) is walked into.</summary>
        public int Reach = 1400;
        public int MaxFrames = 6000;
        public Func<StratVm, bool> Until;
        public Action<string> Log;
        public int Jumps { get; private set; }
        public int Falls { get; private set; }
        public bool Done { get; private set; }
        PsxPlatformBot _jump;
        int _frames, _footY = int.MinValue;

        static string Block(StratVm vm, uint s)
        {
            int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
            foreach (var (o, w) in vm.Level.Strats)
                if (pc >= o && pc < o + w * 4)
                {
                    var str = StratDisassembler.BlockStrings(vm.Level.D, o, w);
                    return str.Count > 0 ? str[0] : "";
                }
            return "";
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            uint p = vm.ObjA;
            if (p == 0 || Done) return;
            if (++_frames > MaxFrames || (Until != null && Until(vm))) { Done = true; Log?.Invoke($"t{vm.Tick} kitten bot done after {Jumps} jumps, {Falls} falls"); return; }
            int px = vm.Ram.S32(p + 0x34), py = vm.Ram.S32(p + 0x38), pz = vm.Ram.S32(p + 0x3C);
            if (_jump != null)
            {
                if (_jump.Falls > 0) { Falls++; _jump = null; Log?.Invoke($"t{vm.Tick} kitten bot: fell"); return; }
                if (!_jump.Done) { _jump.Next(vm, out pad, out lx, out ly); return; }
                _jump = null; Jumps++; _footY = py;
            }
            var pillars = new List<(int x, int y, int z)>();
            var beans = new List<(int x, int y, int z)>();
            foreach (var s in vm.LiveStrats())
            {
                string b = Block(vm, s);
                var pos = (vm.Ram.S32(s + 0x34), vm.Ram.S32(s + 0x38), vm.Ram.S32(s + 0x3C));
                if (b == PillarBlock) pillars.Add(pos);
                else if (b == BeanBlock) beans.Add(pos);
            }
            if (beans.Count == 0) return;
            (int x, int y, int z) best = default; long bd = long.MaxValue;
            foreach (var b in beans)
            {
                long d = (long)(b.x - px) * (b.x - px) + (long)(b.z - pz) * (b.z - pz);
                if (d < bd) { bd = d; best = b; }
            }
            if (bd < (long)Reach * Reach && Math.Abs(best.y - py) < 1200)
            {
                PsxAutopilot.Steer(vm, best.x - px, best.z - pz, out lx, out ly);
                return;
            }
            // the pillar under the bean, or the pillar on the way within a hop
            (int x, int y, int z) goal = best; long gd = long.MaxValue;
            foreach (var q in pillars)
            {
                long d = (long)(q.x - best.x) * (q.x - best.x) + (long)(q.z - best.z) * (q.z - best.z);
                if (d < gd) { gd = d; goal = q; }
            }
            long hd = (long)(goal.x - px) * (goal.x - px) + (long)(goal.z - pz) * (goal.z - pz);
            if (hd > (long)MaxHop * MaxHop)
            {
                (int x, int y, int z) step = goal; long sd = long.MaxValue;
                foreach (var q in pillars)
                {
                    long dh = (long)(q.x - px) * (q.x - px) + (long)(q.z - pz) * (q.z - pz);
                    if (dh < 2000L * 2000 || dh > (long)MaxHop * MaxHop) continue;
                    long dg = (long)(q.x - goal.x) * (q.x - goal.x) + (long)(q.z - goal.z) * (q.z - goal.z);
                    if (dg < sd) { sd = dg; step = q; }
                }
                goal = step;
            }
            double dx = goal.x - px, dz = goal.z - pz, dl = Math.Max(1, Math.Sqrt(dx * dx + dz * dz));
            int rx = (int)(px - dx / dl * 500), rz = (int)(pz - dz / dl * 500);
            _jump = new PsxPlatformBot(0, 0, new[] { $"{rx},{rz}", $"{goal.x},{goal.z}" }) { AirSteerLedge = true, Log = Log };
            Log?.Invoke($"t{vm.Tick} kitten bot: jump from {px},{py},{pz} to the pillar at {goal.x},{goal.z} (bean at {best.x},{best.y},{best.z}, {beans.Count} beans)");
            _jump.Next(vm, out pad, out lx, out ly);
        }
    }
}
