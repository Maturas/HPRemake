using System;
using System.Collections.Generic;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 10, a test/automation tool like <see cref="PsxAutopilot"/>): HP1 Flipendo at every live
    /// strat of one block (e.g. T1L1M008's "FlappingBook"s that trap Neville). It picks the nearest one within
    /// <see cref="Range"/>, walks towards it while it is farther than <see cref="Near"/> (back to <see cref="HomeX"/>,
    /// <see cref="HomeZ"/> when none is in range), R1-cycles the spell target (HP1 global 59) until it is that strat (by
    /// address, the strat moves), then holds Cross <see cref="Hold"/> frames and waits <see cref="Pause"/>. Done when no
    /// strat of the block is alive, or after <see cref="MaxFrames"/>.
    /// </summary>
    public sealed class PsxJinxBot
    {
        readonly string _block;
        int _frames, _hold = -1, _pause, _cycle;
        uint _target;
        public int Range = 12000, Near = 6000, Hold = 30, Pause = 40, MaxFrames = 3000;
        public int HomeX = int.MinValue, HomeZ;
        /// <summary>Only strats that moved more than this since the last frame (a thrown object; 0 = any).</summary>
        public int MovingOnly;
        /// <summary>Cast without a spell target: turn towards the strat, then hold Cross (it is not a target strat).</summary>
        public bool Blind;
        /// <summary>
        /// P1.3 round 11: intercept thrown objects (the T1L8M004 toilets: +0xA4 type 0x100, never a spell target, since
        /// SpellTarget only scans type 0x200). Cross is held while the nearest approaching one is within
        /// <see cref="StartRange"/>, the stick turning Harry towards it, and released when it is within
        /// <see cref="ReleaseRange"/> (horizontal), so that the untargeted spell meets it.
        /// </summary>
        public bool Intercept;
        public int StartRange = 9000, ReleaseRange = 3500, MinHold = 8, MaxY = 6000;
        int _held;
        readonly Dictionary<uint, long> _lastD = new Dictionary<uint, long>();
        /// <summary>Stop when this holds (else when none of the block is alive).</summary>
        public Func<StratVm, bool> Until;
        public int Casts { get; private set; }
        public bool Done { get; private set; }
        public Action<string> Log;
        readonly Dictionary<uint, (int, int, int)> _last = new Dictionary<uint, (int, int, int)>();

        public PsxJinxBot(string block) { _block = block; }

        IEnumerable<uint> Live(StratVm vm)
        {
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                foreach (var (o, w) in vm.Level.Strats)
                    if (pc >= o && pc < o + w * 4)
                    {
                        var str = StratDisassembler.BlockStrings(vm.Level.D, o, w);
                        if (str.Count > 0 && str[0] == _block) yield return s;
                        break;
                    }
            }
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            uint p = vm.ObjA;
            if (p == 0 || Done) return;
            if (++_frames > MaxFrames) { Done = true; Log?.Invoke($"t{vm.Tick} jinx {_block}: gave up after {_frames} frames"); return; }
            int px = vm.Ram.S32(p + 0x34), pz = vm.Ram.S32(p + 0x3C);
            var live = new List<uint>(Live(vm));
            if (Until != null ? Until(vm) : live.Count == 0) { Done = true; Log?.Invoke($"t{vm.Tick} jinx {_block}: done after {Casts} casts"); return; }
            if (MovingOnly > 0)
            {
                var moving = new List<uint>();
                foreach (var s in live)
                {
                    var now = (vm.Ram.S32(s + 0x34), vm.Ram.S32(s + 0x38), vm.Ram.S32(s + 0x3C));
                    if (_last.TryGetValue(s, out var was) && Math.Abs(now.Item1 - was.Item1) + Math.Abs(now.Item2 - was.Item2) + Math.Abs(now.Item3 - was.Item3) > MovingOnly) moving.Add(s);
                    _last[s] = now;
                }
                live = moving;
            }
            if (Intercept) { NextIntercept(vm, live, px, pz, out pad, out lx, out ly); return; }
            if (_hold >= 0) { if (--_hold >= 0) pad = PadBit.Cross; else _pause = Pause; return; }
            if (_pause > 0) { _pause--; return; }
            if (_target == 0 || !live.Contains(_target)) { _target = 0; _cycle = 0; }
            long best = long.MaxValue;
            if (_target == 0)
                foreach (var s in live)
                {
                    long dx = vm.Ram.S32(s + 0x34) - px, dz = vm.Ram.S32(s + 0x3C) - pz, d = dx * dx + dz * dz;
                    if (d < (long)Range * Range && d < best) { best = d; _target = s; }
                }
            if (_target != 0 && _cycle == 0) Log?.Invoke($"t{vm.Tick} jinx {_block}: aiming at {_target:X} ({vm.Ram.S32(_target + 0x34)},{vm.Ram.S32(_target + 0x3C)}), target now {(uint)vm.Global(59):X}");
            if (_target == 0)
            {
                if (HomeX != int.MinValue && Math.Abs(HomeX - px) + Math.Abs(HomeZ - pz) > 600) PsxAutopilot.Steer(vm, HomeX - px, HomeZ - pz, out lx, out ly);
                return;
            }
            int tx = vm.Ram.S32(_target + 0x34) - px, tz = vm.Ram.S32(_target + 0x3C) - pz;
            if ((long)tx * tx + (long)tz * tz > (long)Near * Near) { PsxAutopilot.Steer(vm, tx, tz, out lx, out ly); return; }
            if (Blind)
            {
                // no spell target: face it for a few frames, then the charged cast goes straight ahead
                if (_cycle++ < 6) { PsxAutopilot.Steer(vm, tx, tz, out lx, out ly); return; }
            }
            else if ((uint)vm.Global(59) != _target)
            {
                // R1 on two frames in 8; on a third the stick turns Harry towards it (the auto target follows his facing)
                int c = _cycle++ % 8;
                if (c < 2) pad = PadBit.R1;
                else if (c == 4) PsxAutopilot.Steer(vm, tx, tz, out lx, out ly);
                if (_cycle > 400) { _target = 0; _cycle = 0; }
                return;
            }
            Casts++;
            Log?.Invoke($"t{vm.Tick} jinx {_block} {_target:X} (cast {Casts}, {live.Count} left)");
            _hold = Hold;
        }

        void NextIntercept(StratVm vm, List<uint> live, int px, int pz, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            if (_pause > 0) { _pause--; return; }
            uint best = 0; long bd = long.MaxValue;
            var seen = new Dictionary<uint, long>();
            foreach (var s in live)
            {
                if (vm.Ram.U32(s + 0xA4) != 0x100 || (vm.Ram.U32(s + 0xA0) & 4) == 0 || vm.Ram.S32(s + 0x38) > MaxY) continue;
                long dx = vm.Ram.S32(s + 0x34) - px, dz = vm.Ram.S32(s + 0x3C) - pz, d = dx * dx + dz * dz;
                seen[s] = d;
                bool approaching = _lastD.TryGetValue(s, out long was) && d < was;
                if (approaching && d < bd) { bd = d; best = s; }
            }
            _lastD.Clear();
            foreach (var kv in seen) _lastD[kv.Key] = kv.Value;
            if (best == 0 || bd > (long)StartRange * StartRange)
            {
                if (_held > 0 && best == 0) { _held = 0; Casts++; _pause = Pause; Log?.Invoke($"t{vm.Tick} jinx {_block}: released (target gone)"); return; }
                if (_held > 0) { pad = PadBit.Cross; _held++; return; }
                if (HomeX != int.MinValue && Math.Abs(HomeX - px) + Math.Abs(HomeZ - pz) > 600) PsxAutopilot.Steer(vm, HomeX - px, HomeZ - pz, out lx, out ly);
                return;
            }
            int tx = vm.Ram.S32(best + 0x34) - px, tz = vm.Ram.S32(best + 0x3C) - pz;
            PsxAutopilot.Steer(vm, tx, tz, out lx, out ly, 40);
            if (_held >= MinHold && bd < (long)ReleaseRange * ReleaseRange)
            {
                Casts++;
                Log?.Invoke($"t{vm.Tick} jinx {_block}: release at {best:X} ({vm.Ram.S32(best + 0x34)},{vm.Ram.S32(best + 0x38)},{vm.Ram.S32(best + 0x3C)}), {Math.Sqrt(bd):F0} away, held {_held}");
                _held = 0; _pause = Pause;
                return;
            }
            pad = PadBit.Cross; _held++;
        }
    }
}
