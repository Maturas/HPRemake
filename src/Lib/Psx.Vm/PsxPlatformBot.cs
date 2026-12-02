using System;
using System.Collections.Generic;
using System.Globalization;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 8, a test/automation tool like <see cref="PsxAutopilot"/>): crosses a gap on platforms
    /// that are solid only part of the time, as a player does it in HP1's flapping-book rooms (T1L3M001). HP1 PS1 has no
    /// jump button: running off a ledge at speed jumps. The platforms are the strats whose pc lies in
    /// [<c>pcFrom</c>, <c>pcTo</c>) of the level data (there the "FlappingBookPlatformCollision" child, which exists while a
    /// book lies open at its perch).
    /// The route is a list of hops "x,z[,p]": the first is the run-up spot; "p" marks a platform's perch, the last entry is
    /// the far ledge. For each hop the bot waits at the run-up spot (for a perch: until a platform has been at it for
    /// <see cref="Settle"/> frames), then runs at it on one fixed heading (below full stick at the edge, global 6 &lt; 1.0, Harry falls instead of jumping); once it stands on the
    /// platform (or the ledge) the run-up for the next hop is the far side of where it stands, <see cref="Back"/> units back
    /// from the next target. A fall (more than <see cref="FallBy"/> below the last footing) restarts the route: the level
    /// respawns Harry at the start ledge.
    /// </summary>
    public sealed class PsxPlatformBot
    {
        readonly int _pcFrom, _pcTo;
        readonly List<(int x, int z, bool perch)> _hops = new List<(int, int, bool)>();
        int _i = 1, _settled, _footY = int.MinValue, _waitX, _waitZ;
        long _runFrom;
        int _rdx, _rdz;
        bool _wasAir;
        bool _running;
        /// <summary>Height of a platform's top above its strat position.</summary>
        public int Top = 413;
        public int Settle = 4;
        public int Back = 500;
        /// <summary>In the air within this distance of a perch, let go of the stick (or pull back with <see cref="BrakeBack"/>).</summary>
        public int Brake = 1500;
        public bool BrakeBack = true;
        /// <summary>Steer in the air towards a ledge target too (not only a perch).</summary>
        public bool AirSteerLedge;
        public int FallBy = 1500;
        public bool Done { get; private set; }
        public int Hops { get; private set; }
        public int Falls { get; private set; }
        public Action<string> Log;

        public PsxPlatformBot(int pcFrom, int pcTo, IEnumerable<string> hops)
        {
            _pcFrom = pcFrom; _pcTo = pcTo;
            foreach (var h in hops)
            {
                var a = h.Split(',');
                _hops.Add((int.Parse(a[0], CultureInfo.InvariantCulture), int.Parse(a[1], CultureInfo.InvariantCulture), a.Length > 2 && a[2] == "p"));
            }
            _waitX = _hops[0].x; _waitZ = _hops[0].z;
        }

        static long D2(long dx, long dz) => dx * dx + dz * dz;

        /// <summary>The stick pushed past full (radius 160, clamped) towards (dx, dz): the magnitude must stay above 0x7D
        /// (var 0x44 = 1.0) on every frame of the run, or Harry falls off the edge instead of jumping; the autopilot's
        /// radius 127 rounds to 0x7D at some angles.</summary>
        static void Full(StratVm vm, int dx, int dz, out int lx, out int ly)
        {
            int ang = ObjOps.Ratan2(vm, dx, dz) - vm.Ram.S16(0x8007898E);
            lx = Math.Clamp(0x80 - vm.Sin(ang) * 160 / 4096, 0, 255);
            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 160 / 4096, 0, 255);
        }

        uint PlatformAt(StratVm vm, int x, int z, int r, out int top)
        {
            top = 0;
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc < _pcFrom || pc >= _pcTo) continue;
                if (D2(vm.Ram.S32(s + 0x34) - x, vm.Ram.S32(s + 0x3C) - z) < (long)r * r) { top = vm.Ram.S32(s + 0x38) + Top; return s; }
            }
            return 0;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            uint p = vm.ObjA;
            if (p == 0 || Done) return;
            var r = vm.Ram;
            int px = r.S32(p + 0x34), py = r.S32(p + 0x38), pz = r.S32(p + 0x3C);
            if (_footY == int.MinValue) _footY = py;
            var h = _hops[_i];
            // landed?
            bool last = _i == _hops.Count - 1;
            int top = 0;
            uint plat = h.perch ? PlatformAt(vm, px, pz, 1100, out top) : 0;
            bool landed = h.perch ? plat != 0 && Math.Abs(py - top) < 200 && D2(h.x - px, h.z - pz) < 1600L * 1600
                                  : r.S32(r.U32(p + 8) + 12 * 4) != 0xA000 && (D2(h.x - px, h.z - pz) < 900L * 900 || (_wasAir && D2(h.x - px, h.z - pz) < 4000L * 4000 && py > _footY - 3000));
            if (_running && landed)
            {
                Hops++;
                Log?.Invoke($"t{vm.Tick} hop {_i} landed at {px},{py},{pz}");
                _footY = py; _running = false; _settled = 0;
                if (last) { Done = true; return; }
                _i++;
                var n = _hops[_i];
                // the run-up: back from the next target, through where Harry stands
                double dx = n.x - px, dz = n.z - pz, d = Math.Max(1, Math.Sqrt(dx * dx + dz * dz));
                _waitX = (int)(px - dx / d * Back); _waitZ = (int)(pz - dz / d * Back);
                h = n;
            }
            if (_running && py < _footY - FallBy)
            {
                Falls++;
                Log?.Invoke($"t{vm.Tick} fell at {px},{py},{pz} (hop {_i}); route restarts");
                _i = 1; _running = false; _settled = 0; _footY = int.MinValue; _waitX = _hops[0].x; _waitZ = _hops[0].z;
                return;
            }
            if (!_running)
            {
                // stay at the run-up spot until the target is solid
                bool ready = true;
                if (h.perch)
                {
                    if (PlatformAt(vm, h.x, h.z, 600, out _) != 0) _settled++; else _settled = 0;
                    ready = _settled >= Settle;
                }
                if (D2(_waitX - px, _waitZ - pz) > 250L * 250 && !(ready && D2(_waitX - px, _waitZ - pz) < 700L * 700))
                {
                    PsxAutopilot.Steer(vm, _waitX - px, _waitZ - pz, out lx, out ly);
                    return;
                }
                if (!ready) return;
                _running = true; _wasAir = false; _runFrom = vm.Tick; _rdx = h.x - px; _rdz = h.z - pz;
                Log?.Invoke($"t{vm.Tick} hop {_i}: run from {px},{py},{pz} at {h.x},{h.z}");
            }
            // run at the target and a little past it (speed for the jump)
            {
                // one fixed world heading for the whole run: a heading change at the edge lowers the stick magnitude
                // the player strat reads (global 6) below 1.0, and then it falls instead of jumping (walk state, 0x1235xx)
                // in the air the stick still steers: aim at the perch, let go over it
                bool air = r.S32(r.U32(p + 8) + 12 * 4) == 0xA000;   // HP1 player state local 12: 0xA000 in the air (walk state !pc 0x1235F4)
                if (air) _wasAir = true;
                if (air && (h.perch || AirSteerLedge))
                {
                    if (D2(h.x - px, h.z - pz) > (long)Brake * Brake) Full(vm, h.x - px, h.z - pz, out lx, out ly);
                    else if (BrakeBack) PsxAutopilot.Steer(vm, -_rdx, -_rdz, out lx, out ly);
                    return;
                }
                Full(vm, _rdx, _rdz, out lx, out ly);
                if (vm.Tick - _runFrom > 200) { _running = false; _settled = 0; Log?.Invoke($"t{vm.Tick} hop {_i}: no landing, back to the run-up"); }
            }
        }
    }
}
