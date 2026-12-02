using System;
using System.Collections.Generic;
using System.Globalization;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 p1next, a test/automation tool): steers the player strat through waypoints with the analog
    /// stick, camera-relative as the pad translation expects (heading = camera yaw + stick angle), so a level can be
    /// played to its end headless or in a muted Unity batch. A waypoint is "x,z" with options: "w&lt;n&gt;" wait n frames on
    /// arrival, "p&lt;hex&gt;" tap those pad bits while waiting (2 of every 8 frames), "c" tap Cross on arrival, "h&lt;n&gt;"
    /// hold Cross n frames on arrival and release it (before any wait).
    /// The player taps Cross when it makes no progress for 30 frames (small steps and ledges).
    /// </summary>
    public sealed class PsxAutopilot
    {
        readonly List<(int x, int z, int wait, uint tap, bool cross)> _pts = new List<(int, int, int, uint, bool)>();
        readonly List<uint[]> _taps = new List<uint[]>();
        readonly List<int> _holds = new List<int>();
        readonly List<(int x, int z)?> _targets = new List<(int x, int z)?>();
        int _cycle;
        int _i, _wait = -1, _hold = -1, _stuck, _lastD = int.MaxValue;
        /// <summary>Distance at which a waypoint counts as reached (default 400).</summary>
        public int Radius = 400;
        /// <summary>Tap Cross after 30 frames without progress (jumps small steps); off where Cross charges a spell.</summary>
        public bool CrossWhenStuck = true;
        /// <summary>P1.3 round 8: push the stick past full (radius 160, clamped) so its magnitude never rounds below 0x7D:
        /// HP1's player jumps off an edge only at full stick (var 0x44 = 1.0), else it falls.</summary>
        public bool FullStick;
        public int Reached => _i;
        public bool Done => _i >= _pts.Count;
        public Action<string> Log;

        public PsxAutopilot(IEnumerable<string> waypoints)
        {
            foreach (var w in waypoints)
            {
                var p = w.Split(',');
                int wait = 0, hold = 0; uint tap = 0; bool cross = false;
                (int x, int z)? target = null;
                uint[] taps = new uint[0];
                for (int k = 2; k < p.Length; k++)
                {
                    if (p[k].StartsWith("w")) wait = int.Parse(p[k].Substring(1), CultureInfo.InvariantCulture);
                    else if (p[k].StartsWith("p"))
                    {
                        // "p8000" taps Square; "p800/8000" alternates R1 and Square on successive taps
                        taps = Array.ConvertAll(p[k].Substring(1).Split('/'), t => uint.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        tap = taps[0];
                    }
                    else if (p[k] == "c") cross = true;
                    else if (p[k].StartsWith("h")) hold = int.Parse(p[k].Substring(1), CultureInfo.InvariantCulture);
                    else if (p[k].StartsWith("t")) { var tz = p[k].Substring(1).Split(':'); target = (int.Parse(tz[0], CultureInfo.InvariantCulture), int.Parse(tz[1], CultureInfo.InvariantCulture)); }
                }
                _holds.Add(hold);
                _targets.Add(target);
                _taps.Add(taps);
                _pts.Add((int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture), wait, tap, cross));
            }
        }

        /// <summary>The pad for this frame (call after <see cref="PsxPad.CameraView"/> so the camera yaw is current).</summary>
        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = 0x80; ly = 0x80;
            uint p = vm.ObjA;
            if (p == 0 || Done) return;
            var w = _pts[_i];
            if (_hold >= 0 && _targets[_i] is (int tx, int tz) && _cycle < 240)
            {
                // "t<x>:<z>": before the hold, R1 cycles the spell target (global 59) until it is the strat at x,z
                uint g = (uint)vm.Global(59);
                long ddx = g == 0 ? 1L << 30 : vm.Ram.S32(g + 0x34) - tx, ddz = g == 0 ? 0 : vm.Ram.S32(g + 0x3C) - tz;
                if (ddx * ddx + ddz * ddz > 1500L * 1500)
                {
                    // R1 on two frames in 8; on a third the stick nudges Harry round towards x,z (the auto target
                    // follows his facing)
                    int c = _cycle++ % 8;
                    if (c < 2) pad |= PadBit.R1;
                    else if (c == 4) Steer(vm, tx - vm.Ram.S32(p + 0x34), tz - vm.Ram.S32(p + 0x3C), out lx, out ly);
                    return;
                }
                Log?.Invoke($"t{vm.Tick} target {g:X} after {_cycle} frames of R1");
                _cycle = 240;
            }
            if (_hold >= 0)
            {
                // "h<n>": Cross held n frames, then released (the charged zap of HP1, P1.3 round 7)
                if (_targets[_i] is (int hx, int hz))
                {
                    // the auto target can move on while Cross is held: R1 again, and keep holding until it is back
                    uint g = (uint)vm.Global(59);
                    long ddx = g == 0 ? 1L << 30 : vm.Ram.S32(g + 0x34) - hx, ddz = g == 0 ? 0 : vm.Ram.S32(g + 0x3C) - hz;
                    if (ddx * ddx + ddz * ddz > 1500L * 1500 && _cycle++ < 480) { pad |= PadBit.Cross | (_cycle % 8 < 2 ? PadBit.R1 : 0); if (_hold < 2) _hold = 2; return; }
                }
                if (--_hold >= 0) { pad |= PadBit.Cross; return; }
                _cycle = 0;
                if (w.wait > 0) _wait = w.wait; else { _i++; _lastD = int.MaxValue; }
                return;
            }
            if (_wait >= 0)
            {
                if (w.tap != 0 && _wait % 8 < 2) { var t = _taps[_i]; pad |= t[_wait / 8 % t.Length]; }
                if (--_wait < 0) { _i++; _lastD = int.MaxValue; }
                return;
            }
            int dx = w.x - vm.Ram.S32(p + 0x34), dz = w.z - vm.Ram.S32(p + 0x3C);
            int d = (int)Math.Sqrt((double)dx * dx + (double)dz * dz);
            if (d < Radius)
            {
                Log?.Invoke($"t{vm.Tick} reached waypoint {_i} ({w.x},{w.z})");
                if (w.cross) pad |= PadBit.Cross;
                if (_holds[_i] > 0) _hold = _holds[_i];
                else if (w.wait > 0) _wait = w.wait; else { _i++; _lastD = int.MaxValue; }
                return;
            }
            Steer(vm, dx, dz, out lx, out ly, FullStick ? 160 : 127);
            if (d >= _lastD - 2) _stuck++; else _stuck = 0;
            if (_stuck > 30) { if (CrossWhenStuck) pad |= PadBit.Cross; _stuck = 0; }
            _lastD = d;
        }

        /// <summary>The stick for heading (dx, dz) in world space, camera-relative (heading = camera yaw + stick angle).</summary>
        public static void Steer(StratVm vm, int dx, int dz, out int lx, out int ly, int radius = 127)
        {
            int ang = ObjOps.Ratan2(vm, dx, dz) - vm.Ram.S16(0x8007898E);
            lx = Math.Clamp(0x80 - vm.Sin(ang) * radius / 4096, 0, 255);
            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * radius / 4096, 0, 255);
        }
    }
}
