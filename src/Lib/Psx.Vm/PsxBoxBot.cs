using System;
using System.Collections.Generic;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 round 9, a test/automation tool like <see cref="PsxAutopilot"/>): plays HP1 T1L8M001's box
    /// rooms (Transfiguration, "push the cauldrons onto the heated grills"). A box (block "reset", 1139B6) is pushed one
    /// 2048 cell away from the hitter by the charged zap (hitter var 0x1A bit 0x40). The bot is given the room grid (origin
    /// of cell 0,0, the free rectangle, the raised pedestals) and the pushes in order (box cell, direction N/S/E/W, north =
    /// +z). For each push it walks to the cell behind the box on a grid route that avoids the boxes and pedestals, R1-cycles
    /// the spell target onto the box and holds Cross 40 frames (<see cref="PsxAutopilot"/> "h40,t"), then waits until the
    /// box stands in its new cell (a push that did not happen is tried again).
    /// </summary>
    public sealed class PsxBoxBot
    {
        readonly int _ox, _oz, _c0, _c1, _r0, _r1;
        readonly HashSet<(int, int)> _pedestals = new HashSet<(int, int)>();
        readonly List<(int c, int r, int dc, int dr)> _push = new List<(int, int, int, int)>();
        int _i, _wait, _tries;
        PsxAutopilot _ap;
        const int Cell = 2048;
        public Action<string> Log;
        public int Pushes;
        public bool Done => _i >= _push.Count;
        /// <summary>Frames Cross is held for the zap (the charge).</summary>
        public int Hold = 10;

        /// <param name="pushes">"c:r:D" (D = N, S, E or W), in order.</param>
        public PsxBoxBot(int originX, int originZ, int c0, int r0, int c1, int r1, IEnumerable<(int c, int r)> pedestals, IEnumerable<string> pushes)
        {
            _ox = originX; _oz = originZ; _c0 = c0; _c1 = c1; _r0 = r0; _r1 = r1;
            foreach (var p in pedestals) _pedestals.Add(p);
            foreach (var s in pushes)
            {
                var a = s.Split(':');
                var (dc, dr) = a[2] switch { "N" => (0, 1), "S" => (0, -1), "E" => (1, 0), _ => (-1, 0) };
                _push.Add((int.Parse(a[0]), int.Parse(a[1]), dc, dr));
            }
        }

        int X(int c) => _ox + c * Cell;
        int Z(int r) => _oz + r * Cell;
        int Col(int x) => (int)Math.Floor((x - _ox + Cell / 2) / (double)Cell);
        int Row(int z) => (int)Math.Floor((z - _oz + Cell / 2) / (double)Cell);

        /// <summary>The cells the boxes (live strats of block "reset") stand in.</summary>
        HashSet<(int, int)> Boxes(StratVm vm)
        {
            var set = new HashSet<(int, int)>();
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                foreach (var (o, w) in vm.Level.Strats)
                    if (pc >= o && pc < o + w * 4)
                    {
                        var str = StratDisassembler.BlockStrings(vm.Level.D, o, w);
                        if (str.Count > 0 && str[0] == "reset") set.Add((Col(vm.Ram.S32(s + 0x34)), Row(vm.Ram.S32(s + 0x3C))));
                        break;
                    }
            }
            return set;
        }

        /// <summary>A grid route (cell centres) from the player's cell to the goal, avoiding boxes and pedestals.</summary>
        List<string> Route(int pc, int pr, int gc, int gr, HashSet<(int, int)> boxes)
        {
            var from = new Dictionary<(int, int), (int, int)>();
            var q = new Queue<(int, int)>();
            var start = (Math.Clamp(pc, _c0, _c1), Math.Clamp(pr, _r0, _r1));
            from[start] = start; q.Enqueue(start);
            while (q.Count > 0)
            {
                var k = q.Dequeue();
                if (k == (gc, gr)) break;
                foreach (var (dc, dr) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var n = (k.Item1 + dc, k.Item2 + dr);
                    if (n.Item1 < _c0 || n.Item1 > _c1 || n.Item2 < _r0 || n.Item2 > _r1 || from.ContainsKey(n)) continue;
                    if (boxes.Contains(n) || _pedestals.Contains(n)) continue;
                    from[n] = k; q.Enqueue(n);
                }
            }
            var path = new List<string>();
            if (!from.ContainsKey((gc, gr))) return null;
            for (var k = (gc, gr); k != start; k = from[k]) path.Add($"{X(k.Item1)},{Z(k.Item2)}");
            path.Reverse();
            return path;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            uint p = vm.ObjA;
            if (p == 0 || Done) return;
            var (c, r, dc, dr) = _push[_i];
            if (_ap == null)
            {
                var boxes = Boxes(vm);
                if (!boxes.Contains((c, r))) { Log?.Invoke($"t{vm.Tick} no box at {c},{r}"); _i++; return; }
                int gc = c - dc, gr = r - dr;
                var path = Route(Col(vm.Ram.S32(p + 0x34)), Row(vm.Ram.S32(p + 0x3C)), gc, gr, boxes);
                if (path == null) { Log?.Invoke($"t{vm.Tick} no route to {gc},{gr}"); _i++; return; }
                path.Add($"{X(gc)},{Z(gr)},h{Hold},t{X(c)}:{Z(r)}");
                _ap = new PsxAutopilot(path) { Radius = 300, CrossWhenStuck = false, Log = Log };
                _wait = 0;
            }
            if (!_ap.Done) { _ap.Next(vm, out pad, out lx, out ly); return; }
            // wait for the box to arrive in its new cell (the push takes 20 frames)
            if (Boxes(vm).Contains((c + dc, r + dr)) && !Boxes(vm).Contains((c, r)))
            {
                Pushes++; Log?.Invoke($"t{vm.Tick} box {c},{r} -> {c + dc},{r + dr}");
                _i++; _ap = null; _tries = 0; return;
            }
            if (++_wait > 60) { _ap = null; if (++_tries > 3) { Log?.Invoke($"t{vm.Tick} box {c},{r} did not move"); _i++; _tries = 0; } }
        }
    }
}
