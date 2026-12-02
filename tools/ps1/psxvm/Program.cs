using Psx.Formats.Disc;
using Psx.Formats.Strat;
using Psx.Formats.Wad;
using Psx.Vm;

// P1.3 (p1next): headless PS1 strat-VM analysis tool (no Unity, no sound). Data: the owner's disc folders HP1_PS1 /
// HP2_PS1 found by walking up from the working directory (or PSX_DISC=<folder>). Read-only.
//   dotnet run --project tools/ps1/psxvm -c Release -- <mode> HP1|HP2 ...
//   run <wad> <variant:none|ng|ngTLMM> <frames> [traceFrame [cam]]   frames with Cross taps / Up held from 200 (PAD=up: Up from 50)
//        env WATCH=g<n>|<hexaddr>  print every op that changes the word; TRACETICK=<tick> [TRACEWHO=cam]  every op of the player/camera
//   dis <wad> <hexWadOffset> <n>    disassemble from a WAD offset (start on an instruction)
//   word <wad> <hexword>            aligned occurrences of a word in strat blocks (with the 4 preceding words)
//   callers <wad> <hexWadOffset>    branch/call ops whose target is the offset
//   grep <wad> <text>               disassembly lines (swept from block starts) containing text
//   scanprev / raw                  previous-level var reads (vars 0x5B..0x5E)
string FindUp(string n) { for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent) { var p = Path.Combine(d.FullName, n); if (Directory.Exists(p)) return p; } return null; }
var game = args.Length > 1 && args[1] == "HP2" ? PsxGame.HP2 : PsxGame.HP1;
var discDir = Environment.GetEnvironmentVariable("PSX_DISC") ?? FindUp(game == PsxGame.HP1 ? "HP1_PS1" : "HP2_PS1") ?? throw new DirectoryNotFoundException("PS1 disc folder");
var disc = new PsxDisc(Directory.GetFiles(discDir, "*.bin")[0]);
var dat = new PotterArchive(disc);
var exe = disc.ReadFile(disc.Find("/EURO1.GAM"));
string mode = args[0];
var _seenStrats = new HashSet<uint>(); string _lastSt = "", _lastWadw = "", _lastGlobals = "";
var _tracked = new Dictionary<uint, (int, int, int)>();
var _watchLoc = new Dictionary<uint, string>(); int _hurtLast = int.MaxValue;
if (Environment.GetEnvironmentVariable("SLOPEON") is string slo) ObjOps.GroundSlopeOn = slo != "0";   // SLOPEON=0: vars 0x5F..0x62 read 0, as before p1hp2d (the ground slope is on by default)

int DpWait() => int.Parse(Environment.GetEnvironmentVariable("DPWAIT") ?? "30");   // doorprobe: idle frames (Cross taps after 30) before each try
if (mode == "reach")
{
    // reach <game> <wad> <step> [x z [y]] : P1.3 round 8 route finding (not the original): a flood fill from the player's
    // spawn (or x,z[,y]) over a grid, each step to a neighbour accepted when the ground probe (!0x42CC8) there, started
    // 'UP' units (env, default 700) above the current ground, finds ground no more than UP higher, and the wall push
    // (!0x44068) leaves the player where he was put. Prints the reached cells as a map (height code as floormap, relative
    // to the start) and every live door/strat inside, with the reached ground height.
    var vm = Boot(args[2], "ng");
    for (int f = 0; f < 20; f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); PsxPad.Apply(vm, 0); vm.Frame(); }
    // FORCEOBJ=<block text>:<hex a0>:<hex model>: give those strats +0xA0 and the model +0xC8 before the fill (P1.3 round
    // 9: the lit DADAPlatforms of T1L3M001 as object floors; not the original, a route-finding aid)
    if (Environment.GetEnvironmentVariable("FORCEOBJ") is string fo)
    {
        var a = fo.Split(':');
        foreach (var s in vm.LiveStrats()) if (BlockName(vm, s).Contains(a[0])) { vm.Ram.W32(s + 0xA0, Convert.ToUInt32(a[1], 16)); vm.Ram.W32(s + 0xC8, Convert.ToUInt32(a[2], 16)); }
    }
    // MOVEOBJ=<block text>:x,y,z: put those strats there before the fill (a pushed block's end position)
    if (Environment.GetEnvironmentVariable("MOVEOBJ") is string mo)
    {
        var a = mo.Split(':'); var c = a[1].Split(',').Select(int.Parse).ToArray();
        foreach (var s in vm.LiveStrats()) if (BlockName(vm, s).Contains(a[0])) foreach (uint b in new uint[] { 0x34, 0x44 }) { vm.Ram.W32(s + b, c[0]); vm.Ram.W32(s + b + 4, c[1]); vm.Ram.W32(s + b + 8, c[2]); }
    }
    int st = int.Parse(args[3]), up = int.Parse(Environment.GetEnvironmentVariable("UP") ?? "700");
    uint p = vm.ObjA;
    int sx = args.Length > 5 ? int.Parse(args[4]) : vm.Ram.S32(p + 0x34), sz = args.Length > 5 ? int.Parse(args[5]) : vm.Ram.S32(p + 0x3C);
    int sy = args.Length > 6 ? int.Parse(args[6]) : vm.Ram.S32(p + 0x38);
    uint e4 = vm.Ram.U32(p + 0xE4);
    int GroundAt(int x, int yFrom, int z)
    {
        foreach (uint b in new uint[] { 0x34, 0x54 }) { vm.Ram.W32(p + b, x); vm.Ram.W32(p + b + 4, yFrom); vm.Ram.W32(p + b + 8, z); }
        vm.Ram.W32(e4, 0xFFFF0000); vm.Ram.W8(e4 + 4, 0);
        MoveOps.Probe(vm, p);
        int g = vm.Ram.S32(e4);
        if (g == unchecked((int)0xFFFF0000) || vm.Ram.U8(e4 + 4) == 0xE) return int.MinValue;
        return g;
    }
    bool Free(int x, int y, int z, int px, int pz)
    {
        vm.Ram.W32(p + 0x54, x); vm.Ram.W32(p + 0x58, y); vm.Ram.W32(p + 0x5C, z);
        vm.Ram.W32(p + 0x34, x); vm.Ram.W32(p + 0x38, y); vm.Ram.W32(p + 0x3C, z);
        MoveOps.Walls(vm, p);
        return Math.Abs(vm.Ram.S32(p + 0x34) - x) + Math.Abs(vm.Ram.S32(p + 0x3C) - z) < int.Parse(Environment.GetEnvironmentVariable("TOL") ?? "128");
    }
    if (Environment.GetEnvironmentVariable("PROBEAT") is string pa)
    {
        // PROBEAT=x,z,y;...: the ground the probe finds below each point (P1.3 round 9)
        foreach (var pq in pa.Split(';')) { var a = pq.Split(',').Select(int.Parse).ToArray(); Console.WriteLine($"probe {a[0]},{a[1]} from {a[2]}: {GroundAt(a[0], a[2], a[1])}"); }
        return;
    }
    int g0 = GroundAt(sx, sy + 200, sz); if (g0 == int.MinValue) g0 = sy;
    if (Environment.GetEnvironmentVariable("MULTI") != null)
    {
        // MULTI: a 3D fill (cell, height band of 256): every ground the probe finds from 100 / up/2 / up above the
        // current ground is a node, so ledges above a floor are kept; prints the highest ground per cell and, with
        // PATHTO=x,z, the chain of nodes to the highest node within 1500 of (x, z)
        var node = new Dictionary<(int, int, int), (int g, (int, int, int) from)>();
        var q3 = new Queue<(int, int, int)>();
        var jumps = new HashSet<(int, int, int)>();
        var k0 = (sx / st, sz / st, g0 >> 8); node[k0] = (g0, k0); q3.Enqueue(k0);
        while (q3.Count > 0 && node.Count < 300000)
        {
            var k = q3.Dequeue(); int gy = node[k].g;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int nx = (k.Item1 + dx) * st + st / 2, nz = (k.Item2 + dz) * st + st / 2;
                foreach (int o in new[] { 100, up / 2, up })
                {
                    int c = GroundAt(nx, gy + o, nz);
                    if (c == int.MinValue || c > gy + up || c < gy - 20000) continue;
                    var nk = (k.Item1 + dx, k.Item2 + dz, c >> 8);
                    if (node.ContainsKey(nk)) continue;
                    if (!Free(nx, c + 8, nz, 0, 0)) continue;
                    node[nk] = (c, k); q3.Enqueue(nk);
                }
            }
            // JUMP=<range>: running jumps (the player jumps off an edge at full stick; peak about +1100): to ground up to
            // 1000 higher or 4000 lower, 1536..range away in 8 directions, when the ground halfway is lower than the start
            if (Environment.GetEnvironmentVariable("JUMP") is string jr)
            {
                int R = int.Parse(jr);
                int kx = k.Item1 * st + st / 2, kz = k.Item2 * st + st / 2;
                foreach (var (ux, uz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) })
                    for (int dd = 1536; dd <= R; dd += st)
                    {
                        int tx = kx + ux * dd * (ux != 0 && uz != 0 ? 7 : 10) / 10, tz = kz + uz * dd * (ux != 0 && uz != 0 ? 7 : 10) / 10;
                        int mid = GroundAt((kx + tx) / 2, gy + 200, (kz + tz) / 2);
                        if (mid != int.MinValue && mid > gy - 600) break;   // no edge before it: walking, not jumping
                        int c = GroundAt(tx, gy + 1000, tz);
                        if (c == int.MinValue || c > gy + 1000 || c < gy - 4000) continue;
                        var nk = (tx / st, tz / st, c >> 8);
                        if (node.ContainsKey(nk) || !Free(tx, c + 8, tz, 0, 0)) continue;
                        node[nk] = (c, k); jumps.Add(nk); q3.Enqueue(nk);
                    }
            }
        }
        var top = new Dictionary<(int, int), int>();
        foreach (var kv in node) { var c2 = (kv.Key.Item1, kv.Key.Item2); if (!top.TryGetValue(c2, out int t) || kv.Value.g > t) top[c2] = kv.Value.g; }
        Console.WriteLine($"3D reach from {sx},{g0},{sz}: {node.Count} nodes, highest {node.Values.Max(v => v.g)}");
        int mx0 = top.Keys.Min(k => k.Item1), mx1 = top.Keys.Max(k => k.Item1), mz0 = top.Keys.Min(k => k.Item2), mz1 = top.Keys.Max(k => k.Item2);
        for (int z = mz1; z >= mz0; z--)
        {
            var sb = new System.Text.StringBuilder();
            for (int x = mx0; x <= mx1; x++)
            {
                if (!top.TryGetValue((x, z), out int g)) { sb.Append(' '); continue; }
                int d = (int)Math.Round((g - g0) / 1024.0);
                sb.Append(d <= 0 ? '0' : d > 35 ? '#' : "123456789abcdefghijklmnopqrstuvwxyz"[d - 1]);
            }
            Console.WriteLine($"{z * st,7} {sb}");
        }
        if (Environment.GetEnvironmentVariable("PATHTO") is string pt)
        {
            int tx = int.Parse(pt.Split(',')[0]), tz = int.Parse(pt.Split(',')[1]);
            var best = node.Where(kv => Math.Abs(kv.Key.Item1 * st + st / 2 - tx) + Math.Abs(kv.Key.Item2 * st + st / 2 - tz) < 1500).OrderByDescending(kv => kv.Value.g).FirstOrDefault();
            var path = new List<string>();
            for (var k = best.Key; ; k = node[k].from) { path.Add($"{(jumps.Contains(k) ? "J" : "")}{k.Item1 * st + st / 2},{k.Item2 * st + st / 2},{node[k].g}"); if (node[k].from == k) break; }
            path.Reverse();
            Console.WriteLine("path: " + string.Join(" ", path));
        }
        return;
    }
    var seen = new Dictionary<(int, int), int> { [(sx / st, sz / st)] = g0 };
    var q = new Queue<(int, int)>(); q.Enqueue((sx / st, sz / st));
    while (q.Count > 0 && seen.Count < 400000)
    {
        var (cx, cz) = q.Dequeue(); int gy = seen[(cx, cz)];
        foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            var n = (cx + dx, cz + dz);
            if (seen.ContainsKey(n)) continue;
            int nx = n.Item1 * st + st / 2, nz = n.Item2 * st + st / 2;
            if (nx < -200000 || nx > 400000 || nz < -200000 || nz > 400000) continue;
            int g = int.MinValue;
            foreach (int o in new[] { 100, up / 2, up })
            {
                int c = GroundAt(nx, gy + o, nz);   // y is up; the probe searches down from y + 0x400
                if (c == int.MinValue || c > gy + up || c < gy - 20000) continue;
                if (g == int.MinValue || Math.Abs(c - gy) < Math.Abs(g - gy)) g = c;
            }
            if (Environment.GetEnvironmentVariable("RDBG") is string rd && Math.Abs(nx - int.Parse(rd.Split(',')[0])) < st && Math.Abs(nz - int.Parse(rd.Split(',')[1])) < st)
                Console.WriteLine($"  dbg {cx * st + st / 2},{gy},{cz * st + st / 2} -> {nx},{nz}: g {g} [{string.Join(",", new[] { 100, up / 2, up, 2000, 3000 }.Select(o => GroundAt(nx, gy + o, nz)))}] free {(g != int.MinValue && Free(nx, g - 8, nz, 0, 0))} moved to {vm.Ram.S32(p + 0x34)},{vm.Ram.S32(p + 0x3C)}");
            if (g == int.MinValue) continue;
            if (!Free(nx, g + 8, nz, cx * st + st / 2, cz * st + st / 2)) continue;
            seen[n] = g; q.Enqueue(n);
        }
    }
    int minx = seen.Keys.Min(k => k.Item1), maxx = seen.Keys.Max(k => k.Item1), minz = seen.Keys.Min(k => k.Item2), maxz = seen.Keys.Max(k => k.Item2);
    var marks = new Dictionary<(int, int), char>();
    foreach (var s in vm.LiveStrats())
    {
        var c = (vm.Ram.S32(s + 0x34) / st, vm.Ram.S32(s + 0x3C) / st);
        bool near = Enumerable.Range(-2, 5).Any(a => Enumerable.Range(-2, 5).Any(b => seen.ContainsKey((c.Item1 + a, c.Item2 + b))));
        if (!near || s == p) continue;
        var bn = BlockName(vm, s);
        marks[c] = bn.Contains("door") || bn.Contains("Door") ? 'D' : 'S';
        Console.WriteLine($"  {(marks[c] == 'D' ? "DOOR" : "strat")} {s:X} {bn} at {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)}");
    }
    Console.WriteLine($"reach from {sx},{g0},{sz}: {seen.Count} cells, x {minx * st}..{maxx * st + st} z {minz * st}..{maxz * st + st}");
    if (Environment.GetEnvironmentVariable("NOMAP") == null)
        for (int z = maxz; z >= minz; z--)
        {
            var sb = new System.Text.StringBuilder();
            for (int x = minx; x <= maxx; x++)
            {
                if (marks.TryGetValue((x, z), out char mc)) { sb.Append(mc); continue; }
                if (x == sx / st && z == sz / st) { sb.Append('P'); continue; }
                if (!seen.TryGetValue((x, z), out int g)) { sb.Append(' '); continue; }
                int d = (int)Math.Round((g - g0) / 512.0);
                sb.Append(d == 0 ? '0' : d > 0 ? (d > 9 ? '9' : (char)('0' + d)) : (-d > 26 ? 'z' : (char)('a' + -d - 1)));
            }
            Console.WriteLine($"{z * st,7} {sb}");
        }
    return;
}
if (mode == "floormap")
{
    // floormap <game> <wad> <x0> <z0> <x1> <z1> <step> [probeY] : P1.3 round 7 route finding (not the original): the ground
    // probe (!0x42CC8) and the wall push (!0x44068) of the player strat at every grid point (rows = z descending). Cell:
    // ' ' no ground, '#' a wall within the player's radius, else the ground height relative to probeY-1500 in 512 steps
    // ('0' level, '1'..'9' higher, 'a'..'z' lower). Live strats are overlaid: P player, D door, else the first letter of
    // the block name in lower case is not used; 'S' any other strat with a name.
    var vm = Boot(args[2], Environment.GetEnvironmentVariable("VARIANT") ?? "ng");
    for (int f = 0; f < 20; f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); PsxPad.Apply(vm, 0); vm.Frame(); }
    FloorMap(vm, int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]), int.Parse(args[6]), int.Parse(args[7]), args.Length > 8 ? int.Parse(args[8]) : (int?)null);
    return;
}
void FloorMap(StratVm vm, int X0, int Z0, int X1, int Z1, int st, int? probeY)
{
    uint p = vm.ObjA;
    int py = probeY ?? vm.Ram.S32(p + 0x38) + 1500;
    int refY = py - 1500;
    var save = new byte[0x170]; for (int i = 0; i < save.Length; i++) save[i] = vm.Ram.U8(p + (uint)i);
    uint e4 = vm.Ram.U32(p + 0xE4); var esave = new byte[0x40]; for (int i = 0; i < 0x40; i++) esave[i] = vm.Ram.U8(e4 + (uint)i);
    var marks = new Dictionary<(int, int), char>();
    foreach (var s in vm.LiveStrats())
    {
        var bn = BlockName(vm, s);
        char c = s == p ? 'P' : bn.Contains("door") || bn.Contains("Door") ? 'D' : bn.Contains("Talk") ? 'T' : 'S';
        if (Environment.GetEnvironmentVariable("MARK") is string mk) foreach (var m2 in mk.Split(',')) if (bn.Contains(m2.Split('=')[0])) c = m2.Split('=')[1][0];
        if (c == 'S' && Environment.GetEnvironmentVariable("MARKALL") == null) continue;
        marks[((vm.Ram.S32(s + 0x34) - X0 + st / 2) / st, (vm.Ram.S32(s + 0x3C) - Z0 + st / 2) / st)] = c;
    }
    Console.WriteLine($"floormap x {X0}..{X1} z {Z1} (top) .. {Z0} step {st} ref y {refY}");
    for (int z = Z1; z >= Z0; z -= st)
    {
        var sb = new System.Text.StringBuilder();
        for (int x = X0; x <= X1; x += st)
        {
            if (marks.TryGetValue(((x - X0) / st, (z - Z0) / st), out char mc)) { sb.Append(mc); continue; }
            int? gc = Cell(vm, p, e4, x, z, py);
            if (gc == null) { sb.Append(' '); continue; }
            if (gc == int.MinValue) { sb.Append('#'); continue; }
            int g = gc.Value;
            int d = (int)Math.Round((g - refY) / 512.0);
            sb.Append(d == 0 ? '0' : d > 0 ? (d > 9 ? '9' : (char)('0' + d)) : (-d > 26 ? 'z' : (char)('a' + -d - 1)));
        }
        Console.WriteLine($"{z,7} {sb}");
    }
    for (int i = 0; i < save.Length; i++) vm.Ram.W8(p + (uint)i, save[i]);
    for (int i = 0; i < 0x40; i++) vm.Ram.W8(e4 + (uint)i, esave[i]);
    return;
}
if (mode == "zones")
{
    // zones <game> <wad> <x0> <z0> <x1> <z1> <step> : the portal zone id per cell (PsxPortals.ZoneIdAt), rows = z
    // descending, one character per cell ('.' no zone) (P1.3 round 9: which zone a strat sleeps in)
    var vm = Boot(args[2], "ng");
    for (int f = 0; f < 3; f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); PsxPad.Apply(vm, 0); vm.Frame(); }
    int X0 = int.Parse(args[3]), Z0 = int.Parse(args[4]), X1 = int.Parse(args[5]), Z1 = int.Parse(args[6]), st = int.Parse(args[7]);
    for (int z = Z1; z >= Z0; z -= st)
    {
        var sb = new System.Text.StringBuilder();
        for (int x = X0; x <= X1; x += st) { int id = vm.Visibility.ZoneIdAt(x, z); sb.Append(id < 0 ? '.' : "0123456789abcdefghijklmnopqrstuvwxyz"[Math.Min(35, id)]); }
        Console.WriteLine($"{z,7} {sb}");
    }
    return;
}
// one floor-map cell (p1hp2): null = no ground below probeY, int.MinValue = inside a wall, else the ground height.
// The probe result word is set to a sentinel first (the probe leaves it untouched where it finds nothing).
int? Cell(StratVm vm, uint p, uint e4, int x, int z, int py)
{
    foreach (uint b in new uint[] { 0x34, 0x54 }) { vm.Ram.W32(p + b, x); vm.Ram.W32(p + b + 4, py); vm.Ram.W32(p + b + 8, z); }
    vm.Ram.W32(e4, 0x7FFFFFFF); vm.Ram.W8(e4 + 4, 0);
    MoveOps.Probe(vm, p);
    int g = vm.Ram.S32(e4);
    if (g == 0x7FFFFFFF || g == unchecked((int)0xFFFF0000) || vm.Ram.U8(e4 + 4) == 0xE) return null;
    foreach (uint b in new uint[] { 0x34, 0x54 }) { vm.Ram.W32(p + b, x); vm.Ram.W32(p + b + 4, g + 8); vm.Ram.W32(p + b + 8, z); }
    MoveOps.Walls(vm, p);
    if (vm.Ram.S32(p + 0x34) != x || vm.Ram.S32(p + 0x3C) != z) return int.MinValue;
    return g;
}
// route (p1hp2, not the original): breadth-first search over the floor-map cells (step st) from the player to (tx, tz);
// a move to a neighbour cell needs ground there, no wall, a rise of at most 700 (drops allowed) and no wall at the
// midpoint. Prints the path as autopilot waypoints (the turning points).
void Route(StratVm vm, int tx, int tz, int X0, int Z0, int X1, int Z1, int st, int py)
{
    uint p = vm.ObjA;
    var save = new byte[0x170]; for (int i = 0; i < save.Length; i++) save[i] = vm.Ram.U8(p + (uint)i);
    uint e4 = vm.Ram.U32(p + 0xE4); var esave = new byte[0x40]; for (int i = 0; i < 0x40; i++) esave[i] = vm.Ram.U8(e4 + (uint)i);
    int px = vm.Ram.S32(p + 0x34), pz = vm.Ram.S32(p + 0x3C);
    int nx = (X1 - X0) / st + 1, nz = (Z1 - Z0) / st + 1;
    var h = new int?[nx, nz];
    for (int i = 0; i < nx; i++) for (int k = 0; k < nz; k++) h[i, k] = Cell(vm, p, e4, X0 + i * st, Z0 + k * st, py);
    bool Ok(int i, int k) => i >= 0 && k >= 0 && i < nx && k < nz && h[i, k] is int v && v != int.MinValue;
    (int, int) C(int x, int z) => (Math.Clamp((x - X0 + st / 2) / st, 0, nx - 1), Math.Clamp((z - Z0 + st / 2) / st, 0, nz - 1));
    var start = C(px, pz); var goal = C(tx, tz);
    var prev = new Dictionary<(int, int), (int, int)>(); var q = new Queue<(int, int)>();
    q.Enqueue(start); prev[start] = start;
    while (q.Count > 0 && !prev.ContainsKey(goal))
    {
        var (i, k) = q.Dequeue();
        for (int di = -1; di <= 1; di++) for (int dk = -1; dk <= 1; dk++)
        {
            if (di == 0 && dk == 0) continue;
            int a = i + di, b = k + dk;
            if (!Ok(a, b) || prev.ContainsKey((a, b))) continue;
            int h0 = Ok(i, k) ? h[i, k].Value : h[a, b].Value;
            if (h[a, b].Value - h0 > int.Parse(Environment.GetEnvironmentVariable("ROUTERISE") ?? "700")) continue;
            if (di != 0 && dk != 0 && (!Ok(i + di, k) || !Ok(i, k + dk))) continue;
            var mid = Cell(vm, p, e4, X0 + i * st + di * st / 2, Z0 + k * st + dk * st / 2, py);
            if (mid == int.MinValue) continue;
            prev[(a, b)] = (i, k); q.Enqueue((a, b));
        }
    }
    for (int i = 0; i < save.Length; i++) vm.Ram.W8(p + (uint)i, save[i]);
    for (int i = 0; i < 0x40; i++) vm.Ram.W8(e4 + (uint)i, esave[i]);
    if (!prev.ContainsKey(goal))
    {
        // the reachable cell nearest the goal
        var best = prev.Keys.OrderBy(c => Math.Abs(c.Item1 - goal.Item1) + Math.Abs(c.Item2 - goal.Item2)).First();
        Console.WriteLine($"route: goal not reached; nearest reachable {X0 + best.Item1 * st},{Z0 + best.Item2 * st} ({prev.Count} cells reached)");
        goal = best;
    }
    var path = new List<(int, int)>();
    for (var c = goal; ; c = prev[c]) { path.Add(c); if (c == start) break; }
    path.Reverse();
    var wps = new List<string>();
    for (int j = 1; j < path.Count; j++)
    {
        bool last = j == path.Count - 1;
        if (!last && path[j].Item1 - path[j - 1].Item1 == path[j + 1].Item1 - path[j].Item1 && path[j].Item2 - path[j - 1].Item2 == path[j + 1].Item2 - path[j].Item2) continue;
        wps.Add($"\"{X0 + path[j].Item1 * st},{Z0 + path[j].Item2 * st}\"");
    }
    Console.WriteLine("route: " + string.Join(" ", wps));
}
if (mode == "lodcensus")
{
    // lodcensus <game>: per level WAD, world models with a low-detail model (+0x62) and live strats with one (+0xCC) after 60 frames
    foreach (var name in dat.LevelWads())
    {
        if (name.Length != 12 || name[2] != 'L') continue;
        var vm = Boot(name, "ng");
        int wl = 0;
        foreach (var wm in vm.Level.WorldModels) if (vm.Ram.S16(vm.AddrOfWadOffset(wm.Header) + 0x62) != 0) wl++;
        for (int f = 0; f < 60; f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); PsxPad.Apply(vm, 0); vm.Frame(); }
        int ol = vm.LiveStrats().Count(s => vm.Ram.U32(s + 0xCC) != 0);
        if (wl + ol > 0) Console.WriteLine($"{name}: world models with LOD {wl}/{vm.Level.WorldModels.Count}, strats with LOD {ol}, lod dist {Math.Sqrt(vm.Ram.U32(LevelReloc.LodDistSq)):F0}");
    }
    return;
}
if (mode == "flagsets")
{
    // flagsets <game> <first> <last>: every set_flag (0x176) / set_byte (0x175) of flag numbers first..last in every level
    // WAD (push_word n<<12 a few words before), with the block name
    int lo = int.Parse(args[2]), hi = int.Parse(args[3]);
    foreach (var name in dat.LevelWads())
    {
        var x = new WadFile(name, dat.Read(name)).Level;
        foreach (var (off, words) in x.Strats)
            for (int i = 2; i < words; i++)
            {
                uint op = BitConverter.ToUInt32(x.D, off + i * 4);
                if (op != 0x176 && op != 0x175) continue;
                for (int j = 2; j <= 5 && i - j >= 0; j++)
                {
                    uint a = BitConverter.ToUInt32(x.D, off + (i - j) * 4), b = BitConverter.ToUInt32(x.D, off + (i - j + 1) * 4);
                    if (a == 0x45 && b >> 12 >= lo && b >> 12 <= hi && (b & 0xFFF) == 0)
                    {
                        uint val = BitConverter.ToUInt32(x.D, off + (i - 1) * 4);
                        Console.WriteLine($"{name} {off + i * 4:X} op{op:X} flag {b >> 12} valword {val:X8} blk {StratDisassembler.BlockStrings(x.D, off, words).FirstOrDefault()}");
                        break;
                    }
                }
            }
    }
    return;
}
if (mode == "blocks")
{
    // blocks <wad> : every strat block with its embedded strings
    var x = new WadFile(args[2], dat.Read(args[2])).Level;
    Console.WriteLine($"XSPD at WAD {x.Offset:X} (push_dataptr v = WAD offset v + {x.Offset:X})");
    foreach (var (off, words) in x.Strats)
        Console.WriteLine($"{off:X} words {words}: {string.Join(" | ", StratDisassembler.BlockStrings(x.D, off, words).Take(4))}");
    return;
}
if (mode == "health")
{
    // health [frames] : every level WAD: walk with Up held, turning every 60 frames; report movement, falls, unported ops
    int frames = args.Length > 2 ? int.Parse(args[2]) : 600;
    foreach (var name in dat.LevelWads())
    {
        if (name.Length != 12 || name[2] != 'L') continue;
        try
        {
            var vm = Boot(name, "none");
            uint p0 = vm.ObjA;
            int x0 = p0 == 0 ? 0 : vm.Ram.S32(p0 + 0x34), y0 = p0 == 0 ? 0 : vm.Ram.S32(p0 + 0x38), z0 = p0 == 0 ? 0 : vm.Ram.S32(p0 + 0x3C);
            long path = 0; int minY = int.MaxValue, maxY = int.MinValue; string change = "";
            int lx = -1, ly = -1, px = x0, pz = z0, firstMove = -1;
            for (int f = 1; f <= frames; f++)
            {
                uint pad = f % 25 == 0 ? PadBit.Cross : 0;
                int seg = f / 60 % 4;
                (lx, ly) = seg switch { 0 => (0x80, 0), 1 => (0, 0x80), 2 => (0x80, 0xFF), _ => (0xFF, 0x80) };
                PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
                vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
                PsxPad.Apply(vm, pad, lx, ly);
                vm.Frame();
                uint p = vm.ObjA;
                if (p != 0)
                {
                    int x = vm.Ram.S32(p + 0x34), y = vm.Ram.S32(p + 0x38), z = vm.Ram.S32(p + 0x3C);
                    if (firstMove == -1) { px = x; pz = z; x0 = x; y0 = y; z0 = z; firstMove = -2; }
                    int step = Math.Abs(x - px) + Math.Abs(z - pz);
                    if (step > 0 && firstMove < 0) firstMove = f;
                    path += step; px = x; pz = z; minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
                if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { change = $" -> {nx} at f{f}"; break; }
            }
            Console.WriteLine($"{name}: strats {vm.LiveStrats().Count()} end {(vm.ObjA == 0 ? "-" : $"{vm.Ram.S32(vm.ObjA + 0x34) - x0},{vm.Ram.S32(vm.ObjA + 0x3C) - z0}")} firstMove f{firstMove} path {path} y {y0}..[{minY},{maxY}] unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}] vars [{string.Join(",", vm.MissingVars.Keys.Select(k => k.ToString("X")))}]{change}");
        }
        catch (Exception ex) { Console.WriteLine($"{name}: EXCEPTION {ex.GetType().Name} {ex.Message}"); }
    }
    return;
}
if (mode == "doorprobe")
{
    // doorprobe <game> <wad> <variant> [blockText] : for every live strat whose block strings contain blockText (default
    // "No door at destination"), a fresh boot, the player put 700 units from it on each side, walked into it with Square
    // tapped; reports where the player ends up (a jump of more than 3000 units in one frame = a door hop) or a level change
    string bt = args.Length > 4 ? args[4] : "No door at destination";
    var vm0 = Boot(args[2], args[3]);
    for (int f = 0; f < DpWait(); f++) { PsxPad.CameraView(vm0, out _, out _, out _, out _, out _); vm0.Ram.W32(0x80078E14, vm0.Ram.U32(0x80078E10)); PsxPad.Apply(vm0, f % 12 < 2 && f >= 30 ? PadBit.Cross : 0); vm0.Frame(); }
    var doors = vm0.LiveStrats().Where(s => BlockName(vm0, s).Contains(bt)).Select(s => (s, x: vm0.Ram.S32(s + 0x34), y: vm0.Ram.S32(s + 0x38), z: vm0.Ram.S32(s + 0x3C))).ToList();
    foreach (var d in doors)
    {
        var res = new List<string>();
        foreach (var (ox, oz) in new[] { (700, 0), (-700, 0), (0, 700), (0, -700) })
        {
            var vm = Boot(args[2], args[3]);
            for (int f = 0; f < DpWait(); f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10)); PsxPad.Apply(vm, f % 12 < 2 && f >= 30 ? PadBit.Cross : 0); vm.Frame(); }
            uint p = vm.ObjA;
            int sx = d.x + ox, sz = d.z + oz;
            foreach (uint b in new uint[] { 0x34, 0x54 }) { vm.Ram.W32(p + b, sx); vm.Ram.W32(p + b + 4, d.y); vm.Ram.W32(p + b + 8, sz); }
            var ap = new PsxAutopilot(new[] { $"{d.x},{d.z},w200,p8000" });
            int px = sx, pz = sz; string hop = null;
            for (int f = 1; f <= 400 && hop == null; f++)
            {
                PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
                ap.Next(vm, out uint pad, out int lx, out int ly);
                if (f % 8 < 2) pad |= PadBit.Square;
                vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
                PsxPad.Apply(vm, pad, lx, ly);
                vm.Frame();
                int x = vm.Ram.S32(p + 0x34), z = vm.Ram.S32(p + 0x3C);
                if (Math.Abs(x - px) + Math.Abs(z - pz) > 3000) hop = $"hop f{f} -> {x},{vm.Ram.S32(p + 0x38)},{z}";
                if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) hop = $"LEVEL {nx} f{f}";
                px = x; pz = z;
            }
            res.Add($"({ox},{oz}) {hop ?? $"none end {px},{pz}"}");
            if (hop != null) break;
        }
        Console.WriteLine($"{d.s:X} {BlockName(vm0, d.s)} at {d.x},{d.y},{d.z}: {string.Join(" | ", res)}");
    }
    return;
}
if (mode == "potion")
{
    // potion <game> <wad> <variant> <maxFrames> <early|late|both> waypoints... : prototype HP1 PotionLearner bot
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]); string how = args[5];
    var ap = new PsxAutopilot(args.Skip(6).TakeWhile(a => a != "--")) { Log = Console.WriteLine, CrossWhenStuck = Environment.GetEnvironmentVariable("NOJUMP") == null };
    var ap2 = new PsxAutopilot(args.Skip(6).SkipWhile(a => a != "--").Skip(1)) { Log = Console.WriteLine };
    int blk = vm.Level.Strats.First(b => StratDisassembler.BlockStrings(vm.Level.D, b.Item1, b.Item2).Contains("PotionLearner")).Item1;
    uint state = vm.AddrOfWadOffset(blk + 0x438);
    int lastAns = -100; uint lastKey = 0; int answers = 0;
    var ring = Environment.GetEnvironmentVariable("RING") is string rn ? new PsxRingBot(vm, rn) { Log = Console.WriteLine } : null;
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        ap.Next(vm, out uint pad, out int lx, out int ly);
        bool passed = GameOps.BitFlag(vm, int.Parse(Environment.GetEnvironmentVariable("FLAG") ?? "100")) != 0;   // env FLAG: the lesson's spell flag
        if (passed) ap2.Next(vm, out pad, out lx, out ly);
        bool lesson = vm.Ram.S32(state) != 0 && (!passed || (Environment.GetEnvironmentVariable("AGAIN") != null && vm.Ram.S32(state) == 0xC000));   // AGAIN: answer later symbol games too
        if (lesson) { pad = 0; lx = ly = 0x80; }
        if (lesson && vm.Ram.S32(state) == 0xC000)
        {
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc < blk + 0x16BC || pc > blk + 0x3900) continue;
                uint loc = vm.Ram.U32(s + 8);
                int l8 = vm.Ram.S32(loc + 32), l15 = vm.Ram.S32(loc + 60), l26 = vm.Ram.S32(loc + 104) >> 12, l13 = vm.Ram.S32(loc + 52) >> 12, l7 = vm.Ram.S32(loc + 28);
                int want = how == "late" ? l13 : l26;
                bool win = how == "late" ? l8 > l7 - l15 - 0x4000 : l8 < l15;
                uint key = (uint)(s ^ (uint)(want << 4) ^ (uint)vm.Ram.S32(loc + 104));
                if (win && want >= 1 && want <= 4 && f - lastAns > 3)
                {
                    pad = want switch { 1 => PadBit.Circle, 2 => PadBit.Triangle, 3 => PadBit.Square, _ => PadBit.Cross };
                    lastAns = f; answers++;
                    Console.WriteLine($"  f{f} answer {want} l8 {l8 >> 12} l15 {l15 >> 12} l7 {l7 >> 12} l13 {l13} l26 {l26} g82 {vm.Global(82) >> 12} g34 {vm.Global(34) >> 12}");
                }
                break;
            }
        }
        else if (passed && ap2.Done && Environment.GetEnvironmentVariable("LEVI") is string lv)
        {
            // LEVI=<x>,<z>,<dropHex>[,<holdHex>]: hold the levitate button, steer the nearest CharmingSkull to x,z, then drop
            var a = lv.Split(','); int tx = int.Parse(a[0]), tz = int.Parse(a[1]); uint drop = Convert.ToUInt32(a[2], 16), hold = a.Length > 3 ? Convert.ToUInt32(a[3], 16) : PadBit.Cross;
            uint sk = vm.LiveStrats().Where(x => BlockName(vm, x).Contains("CharmingSkull")).OrderBy(x => Math.Abs((long)vm.Ram.S32(x + 0x34) - vm.Ram.S32(vm.ObjA + 0x34)) + Math.Abs((long)vm.Ram.S32(x + 0x3C) - vm.Ram.S32(vm.ObjA + 0x3C))).First();
            int dx = tx - vm.Ram.S32(sk + 0x34), dz = tz - vm.Ram.S32(sk + 0x3C);
            int d = (int)Math.Sqrt((double)dx * dx + (double)dz * dz);
            if (f % 20 == 0) Console.WriteLine($"  levi f{f} obj {vm.Ram.S32(sk + 0x34)},{vm.Ram.S32(sk + 0x38)},{vm.Ram.S32(sk + 0x3C)} d {d} player {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x3C)} {Glyphs(vm)}");
            if (d < int.Parse(Environment.GetEnvironmentVariable("LEVID") ?? "250")) { pad = f % 8 < 2 ? drop : 0; }
            else
            {
                pad = hold;
                int ang = ObjOps.Ratan2(vm, dx, dz) - vm.Ram.S16(0x8007898E);
                lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
            }
        }
        else if ((lesson || (passed && ap2.Done)) && f % 12 < 2) pad = PadBit.Cross;
        if (ring != null && ring.Next(vm, out uint rp)) { pad = rp; lx = ly = 0x80; }   // env RING=<block name>: the spell-power ring
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (Environment.GetEnvironmentVariable("SPAWNLOG") is string sl && f >= int.Parse(sl)) SpawnLog(vm, f);   // SPAWNLOG=<fromFrame>
        if (Environment.GetEnvironmentVariable("LOCALSOF") is string lo2 && f % int.Parse(Environment.GetEnvironmentVariable("LOCALSEVERY") ?? "100") == 0)
        {
            var a = lo2.Split(','); int blk2 = Convert.ToInt32(a[0], 16), nl = int.Parse(a[1]);
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                foreach (var (o, w) in vm.Level.Strats) if (o == blk2 && pc >= o && pc < o + w * 4)
                {
                    uint loc = vm.Ram.U32(s + 8);
                    Console.WriteLine($"  L f{f} {s:X} pc {pc:X} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x3C)} " + string.Join(" ", Enumerable.Range(0, nl).Select(i => $"{i}:{vm.Ram.S32(loc + (uint)(i * 4)) >> 12}")));
                }
            }
        }
        if (f % 100 == 0) Console.WriteLine($"f{f} state {vm.Ram.S32(state) >> 12} g82 {vm.Global(82) >> 12} g34 {vm.Global(34) >> 12} flag100 {GameOps.BitFlag(vm, 100)} player {(vm.ObjA == 0 ? "-" : $"{vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x38)},{vm.Ram.S32(vm.ObjA + 0x3C)}")} text {vm.Text.Draws.Count} {Glyphs(vm)}");
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} LEVEL CHANGE -> {nx}"); break; }
    }
    if (vm.ObjA != 0) foreach (var s in vm.LiveStrats()) { long dx = vm.Ram.S32(s + 0x34) - vm.Ram.S32(vm.ObjA + 0x34), dz = vm.Ram.S32(s + 0x3C) - vm.Ram.S32(vm.ObjA + 0x3C); if (dx * dx + dz * dz < 15000L * 15000) Console.WriteLine($"  near {s:X} {BlockName(vm, s)} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} pc {vm.WadOffsetOfAddr(vm.Ram.U32(s)):X} 1a {vm.Ram.S32(s + 0x1A * 4 + 0):X}"); }
    Console.WriteLine($"answers {answers} unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}]");
    return;
}
if (mode == "mixwav")
{
    // mixwav <game> <wad> <variant> <frames> <out.wav> [waypoints...] : P1.3 round 6 (FB1119 P4 check): renders the
    // voices as PsxAudio plays them (decoded PCM at the sample rate x pitch, the ADSR envelope, the signed left/right
    // gains; key off = release) into a 44.1 kHz stereo WAV, offline and silent, with the autopilot (or Up held + Cross
    // taps without waypoints). Prints the restarts per voice slot, cut-offs (a playing voice replaced or stopped above
    // -30 dB without a release), and the WAV's click / drop-out counts are left to tools.
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var mix = new SndMix { Vm = vm };
    vm.Sound.Out = mix;
    var ap = args.Length > 6 ? new PsxAutopilot(args.Skip(6)) : null;
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        uint pad = f % 25 == 0 ? PadBit.Cross : 0; int lx = 0x80, ly = 0x80;
        if (ap != null) ap.Next(vm, out pad, out lx, out ly);
        else if (f > 60) ly = 0;
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        mix.Render(44100 / 25);
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} level change -> {nx}"); break; }
    }
    mix.Save(args[5]);
    return;
}
if (mode == "goto")
{
    // goto <wad> <variant> <maxFrames> waypoints... : PsxAutopilot (x,z[,w<n>][,p<hex>[/<hex>...]][,c]); reports progress,
    // level change, unported ops. env BLOCKS=1 lists live strats per block every 100 frames.
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var ap = new PsxAutopilot(args.Skip(5)) { Log = Console.WriteLine };
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        ap.Next(vm, out uint pad, out int lx, out int ly);
        // HOLD=<hex>,<from>,<to>[;...]: those pad bits held over frames from..to (P1.3 round 7)
        if (Environment.GetEnvironmentVariable("HOLD") is string hold)
            foreach (var h in hold.Split(';')) { var a = h.Split(','); if (f >= int.Parse(a[1]) && f <= int.Parse(a[2])) pad |= Convert.ToUInt32(a[0], 16); }
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (f % int.Parse(Environment.GetEnvironmentVariable("EVERY") ?? "100") == 0) Report(vm, f);   // EVERY=<n>: report period
        if (Environment.GetEnvironmentVariable("TRACKS") is string trk)   // TRACKS=<text>: every frame, pos of strats whose block name contains it
            foreach (var s in vm.LiveStrats()) { var bn = BlockName(vm, s); if (bn.Contains(trk)) Console.WriteLine($"  f{f} {s:X} {bn} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} f9c {vm.Flags(s):X} e0 {vm.Ram.U32(s + 0xE0):X} a4 {vm.Ram.U32(s + 0xA4):X} player {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x3C)} yaw {vm.Ram.S32(vm.ObjA + 0x28) >> 12}"); }
        if (Environment.GetEnvironmentVariable("SPAWNLOG") != null) SpawnLog(vm, f);
        if (Environment.GetEnvironmentVariable("WADW") is string ww)
        {
            // WADW=<hexWadOff>,...: print the words (>>12) whenever one changes, with the pad of this frame
            var vals = ww.Split(',').Select(a => vm.Ram.S32(vm.AddrOfWadOffset(Convert.ToInt32(a, 16)))).ToArray();
            string line = string.Join(" ", vals.Select(v => (v / 4096.0).ToString("0.###")));
            if (line != _lastWadw) { Console.WriteLine($"  W f{f} t{vm.Tick} [{line}] pad {pad:X} g82 {vm.Global(82) >> 12} g34 {vm.Global(34) >> 12}"); _lastWadw = line; }
        }
        if (Environment.GetEnvironmentVariable("LOCALSOF") is string lo && f % int.Parse(Environment.GetEnvironmentVariable("LOCALSEVERY") ?? "100") == 0)
        {
            // LOCALSOF=<blockHex>,<n>: locals 0..n-1 of the live strats of that block
            var a = lo.Split(','); int blk = Convert.ToInt32(a[0], 16), nl = int.Parse(a[1]);
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                foreach (var (o, w) in vm.Level.Strats) if (o == blk && pc >= o && pc < o + w * 4)
                {
                    uint loc = vm.Ram.U32(s + 8);
                    Console.WriteLine($"  L f{f} {s:X} pc {pc:X} " + string.Join(" ", Enumerable.Range(0, nl).Select(i => $"{i}:{vm.Ram.S32(loc + (uint)(i * 4)) >> 12}")));
                }
            }
            Console.WriteLine($"  G f{f} g82 {vm.Global(82)} g34 {vm.Global(34)}");
        }
        if (f % 100 == 0 && Environment.GetEnvironmentVariable("BLOCKS") != null)
        {
            var x = vm.Level; var counts = new Dictionary<int, int>();
            foreach (var s in vm.LiveStrats()) { int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s)); foreach (var (o, w) in x.Strats) if (pc >= o && pc < o + w * 4) counts[o] = counts.GetValueOrDefault(o) + 1; }
            Console.WriteLine("   blocks " + string.Join(" ", counts.OrderBy(k => k.Key).Select(k => $"{k.Key:X}:{k.Value}")));
        }
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} LEVEL CHANGE -> {nx}"); Report(vm, f); break; }
    }
    Console.WriteLine($"unported [{string.Join(",", vm.Missing.Select(k => $"{k.Key:X}@{vm.MissingWhere[k.Key]}"))}] vars [{string.Join(",", vm.MissingVars.Keys.Select(k => k.ToString("X")))}] text boxes {vm.Text.Draws.Count}");
    if (Environment.GetEnvironmentVariable("SHOW") is string show)   // SHOW=<text>[,...]: live strats whose block name contains it
        foreach (var s in vm.LiveStrats()) { var bn = BlockName(vm, s); if (show.Split(',').Any(t => bn.Contains(t))) Console.WriteLine($"  {s:X} {bn} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} pc {vm.WadOffsetOfAddr(vm.Ram.U32(s)):X} a0 {vm.Ram.U32(s + 0xA0):X} 9c {vm.Ram.U32(s + 0x9C):X} d0 {vm.Ram.S16(s + 0xD0)} d2 {vm.Ram.S16(s + 0xD2)} d4 {vm.Ram.S16(s + 0xD4)} c8 {vm.Ram.U32(s + 0xC8):X} rot {vm.Ram.S32(s + 0x28) >> 12}{(vm.Visibility != null ? $" zone {vm.Visibility.ZoneIdAt(vm.Ram.S32(s + 0x34), vm.Ram.S32(s + 0x3C))} cam {vm.Visibility.CameraZoneId} vis {vm.Visibility.ObjectVisible(vm.Ram.S32(s + 0x34), vm.Ram.S32(s + 0x3C))}" : "")}"); }
    return;
}
if (mode == "streams")
{
    // streams <game> [wad] : the XSPS stream table of each level WAD (index, kind word, pitch/rate, size, seconds as mono)
    foreach (var name in args.Length > 2 ? new[] { args[2] } : dat.LevelWads().ToArray())
    {
        var w = new WadFile(name, dat.Read(name));
        var sn = w.Sounds;
        if (sn == null) continue;
        for (int i = 0; i < sn.Streams.Count; i++)
        {
            var st = sn.Streams[i];
            Console.WriteLine($"{name} stream {i} kind 0x{st.Kind:X} pitch 0x{st.Pitch:X} rate {st.Rate} size {st.Size} mono {st.Size / 16 * 28.0 / Math.Max(1, st.Rate):F1}s");
        }
    }
    return;
}
if (mode == "stereocheck")
{
    // stereocheck <game> <wad> <stream> : decode a stream as one mono voice and as two channels interleaved in 0x400-byte
    // chunks (the driver's !0x49B78 copy for +0x3E > 1 voices); mean |step| at the 1792-sample chunk seams vs elsewhere,
    // and the L/R correlation. Levels only, nothing played.
    var w = new WadFile(args[2], dat.Read(args[2]));
    var st = w.Sounds.Streams[int.Parse(args[3])];
    int off = w.StreamOffset + w.Sounds.StreamBase + st.Offset;
    int Chunk = args.Length > 4 ? Convert.ToInt32(args[4], 16) : 0x400;
    var mono = Psx.Formats.Audio.SpuAdpcm.Decode(w.Data, off, st.Size, out _);
    (double seam, double other) Steps(short[] x)
    {
        double a = 0, b = 0; int na = 0, nb = 0;
        for (int i = 1; i < x.Length; i++) { double d = Math.Abs(x[i] - x[i - 1]); if (i % (28 * Chunk / 16) == 0) { a += d; na++; } else { b += d; nb++; } }
        return (a / Math.Max(1, na), b / Math.Max(1, nb));
    }
    var lb = new List<byte>(); var rb = new List<byte>();
    for (int c = 0; c * 0x400 < st.Size; c++) (c % 2 == 0 ? lb : rb).AddRange(new ArraySegment<byte>(w.Data, off + c * 0x400, Math.Min(0x400, st.Size - c * 0x400)));
    var l = Psx.Formats.Audio.SpuAdpcm.Decode(lb.ToArray(), 0, lb.Count, out _);
    var r = Psx.Formats.Audio.SpuAdpcm.Decode(rb.ToArray(), 0, rb.Count, out _);
    double sl = 0, sr = 0, slr = 0; int n = Math.Min(l.Length, r.Length);
    for (int i = 0; i < n; i++) { sl += (double)l[i] * l[i]; sr += (double)r[i] * r[i]; slr += (double)l[i] * r[i]; }
    var m = Steps(mono); var ls = Steps(l); var rs = Steps(r);
    Console.WriteLine($"{args[2]} stream {args[3]} kind 0x{st.Kind:X}: mono seam step {m.seam:F0} vs {m.other:F0}; L seam {ls.seam:F0} vs {ls.other:F0}; R seam {rs.seam:F0} vs {rs.other:F0}; L/R correlation {slr / Math.Sqrt(sl * sr + 1):F2}");
    return;
}
if (mode == "samples")
{
    // samples <game> <wad> : bank A / B records (rate word, pitch word, volume, flags, ADSR, size, flagged blocks)
    var w = new WadFile(args[2], dat.Read(args[2]));
    var sn = w.Sounds;
    foreach (var (nm, list, start) in new[] { ("A", sn.A, sn.ADataOffset), ("B", sn.B, sn.BDataOffset) })
    {
        int p = start;
        for (int i = 0; i < list.Count; i++)
        {
            var rc = list[i];
            var fl = new List<string>();
            for (int b = 0; b < rc.Size / 16 && p + b * 16 + 1 < w.Data.Length; b++) { byte f = w.Data[p + b * 16 + 1]; if (f != 0) fl.Add($"{b}:{f}"); }
            Console.WriteLine($"{nm}{i} rate {rc.Rate} pitch 0x{rc.Pitch:X} ({rc.Pitch * 44100 / 4096} Hz) vol {rc.Volume} flags 0x{rc.Flags:X} adsr {rc.Adsr1:X4}/{rc.Adsr2:X4} size {rc.Size} blocks {rc.Size / 16} flagged [{string.Join(" ", fl.Take(8))}]");
            p += (int)rc.Size;
        }
    }
    return;
}
if (mode == "streamflags")
{
    // streamflags <game> <wad> <stream> : the ADPCM flag byte of every block that has one set (block index, chunk of 0x400, flags)
    var w = new WadFile(args[2], dat.Read(args[2]));
    var st = w.Sounds.Streams[int.Parse(args[3])];
    int off = w.StreamOffset + w.Sounds.StreamBase + st.Offset;
    Console.WriteLine($"kind 0x{st.Kind:X} size 0x{st.Size:X} blocks {st.Size / 16}");
    for (int b = 0; b < st.Size / 16; b++)
    {
        byte f = w.Data[off + b * 16 + 1];
        if (f != 0) Console.WriteLine($"block {b} (chunk {b / 64}, +{b % 64}) flags {f} hdr 0x{w.Data[off + b * 16]:X2}");
    }
    return;
}
if (mode == "sndlog")
{
    // sndlog <wad> <variant> <frames> waypoints... : the sound driver's Start / Stop / Update calls while the autopilot
    // walks (nothing played): per voice its sample, lifetime in ticks, sample length, how it ended, pan sign flips
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var ap = new PsxAutopilot(args.Skip(5));
    var rec = new SndRec { Vm = vm };
    vm.Sound.Out = rec;
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        ap.Next(vm, out uint pad, out int lx, out int ly);
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) != null) break;
    }
    rec.Dump();
    return;
}
if (mode == "lesson")
{
    // lesson <game> <wad> <variant> <maxFrames> [block name] : PsxLessonBot (answers the lesson button game); flags 100..103 logged
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var bot = new PsxLessonBot(vm, args.Length > 5 ? args[5] : "LessonGameLearner") { Log = Console.WriteLine };
    // waypoints after the block name: walked once the player has left the lesson spot (moved > 5000 units)
    var ap = args.Length > 6 ? new PsxAutopilot(args.Skip(6)) { Log = Console.WriteLine } : null;
    int sx = int.MinValue, sz = 0; bool walking = false;
    Console.WriteLine($"lesson block found {bot.Found}");
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        uint pad; int lx, ly;
        uint pl = vm.ObjA;
        if (pl != 0 && f == 400) { sx = vm.Ram.S32(pl + 0x34); sz = vm.Ram.S32(pl + 0x3C); }
        if (!walking && ap != null && sx != int.MinValue && pl != 0 && Math.Abs(vm.Ram.S32(pl + 0x34) - sx) + Math.Abs(vm.Ram.S32(pl + 0x3C) - sz) > 5000) { walking = true; Console.WriteLine($"t{vm.Tick} lesson over, walking"); }
        if (walking) ap.Next(vm, out pad, out lx, out ly); else bot.Next(vm, out pad, out lx, out ly);
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (f % 200 == 0) Report(vm, f);
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} LEVEL CHANGE -> {nx}"); break; }
    }
    if (Environment.GetEnvironmentVariable("NEAR") != null && vm.ObjA != 0) foreach (var s in vm.LiveStrats()) { long dx = vm.Ram.S32(s + 0x34) - vm.Ram.S32(vm.ObjA + 0x34), dz = vm.Ram.S32(s + 0x3C) - vm.Ram.S32(vm.ObjA + 0x3C); if (dx * dx + dz * dz < 20000L * 20000) Console.WriteLine($"  near {s:X} {BlockName(vm, s)} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} pc {vm.WadOffsetOfAddr(vm.Ram.U32(s)):X}"); }
    Console.WriteLine($"answers {bot.Answers} unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}]");
    return;
}
if (mode == "crackers")
{
    // crackers <wad> <variant> <maxFrames> : PsxCrackerBot (HP1 T1L1M006 wizard-cracker boss); env SPAWNLOG=1
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var bot = new PsxCrackerBot(vm) { Log = Console.WriteLine };
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        bot.Next(vm, out uint pad, out int lx, out int ly);
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (Environment.GetEnvironmentVariable("TRACKFROM") is string tf && f >= int.Parse(tf) && f < int.Parse(tf) + int.Parse(Environment.GetEnvironmentVariable("TRACKN") ?? "60"))
        {
            var line = $"  f{f}";
            foreach (var s in vm.LiveStrats())
            {
                var bn = BlockName(vm, s);
                if (bn.Contains("MalfoyBossParams") || bn.Contains("Pickup"))
                    line += $" | {bn.Split(' ')[1]} {s:X} {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} f9c {vm.Ram.U32(s + 0x9C):X} a4 {vm.Ram.U32(s + 0xA4):X} e0 {vm.Ram.U32(s + 0xE0):X}";
            }
            Console.WriteLine(line);
        }
        if (f % 100 == 0)
        {
            Report(vm, f);
            // the bosses (block "MalfoyBossParams"): position, local 27 (hit points: the type-4 handler +0x1370 decrements it)
            foreach (var s in vm.LiveStrats())
                if (BlockName(vm, s).Contains("MalfoyBossParams"))
                    Console.WriteLine($"   boss {s:X} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x3C)} hp {vm.Ram.S32(vm.Ram.U32(s + 8) + 27 * 4) >> 12} g59 {vm.Global(59):X}");
        }
        if (Environment.GetEnvironmentVariable("SPAWNLOG") != null) SpawnLog(vm, f);
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} LEVEL CHANGE -> {nx}"); Report(vm, f); break; }
    }
    Console.WriteLine($"pickups {bot.Pickups} throws {bot.Throws} unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}]");
    return;
}
if (mode == "spellscan")
{
    // spellscan <game> [frames] : every level WAD (level-list start with the earlier lessons' spell flags): idle with the
    // stick turning; report the first spell target (global 59 with a spell bit 0x7800 of var 0x1A not masked by
    // global 61), then hold Cross 2 frames in 8 and report Spell strats spawned and the target's hit flag
    int frames = args.Length > 2 ? int.Parse(args[2]) : 600;
    foreach (var name in dat.LevelWads())
    {
        if (name.Length != 12 || name[2] != 'L') continue;
        var vm = Boot(name, "ng");
        int found = -1, spells = 0, hits = 0; uint tgt = 0; string tb = "";
        var seen = new HashSet<uint>();
        for (int f = 1; f <= frames; f++)
        {
            int seg = f / 60 % 4;
            var (lx, ly) = found >= 0 ? (0x80, 0x80) : seg switch { 0 => (0x80, 0), 1 => (0, 0x80), 2 => (0x80, 0xFF), _ => (0xFF, 0x80) };
            uint pad = found >= 0 && f % 8 < 2 ? PadBit.Cross : 0;
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            uint g59 = (uint)vm.Global(59);
            if (found < 0 && g59 != 0 && (vm.Ram.U32(g59 + 0xA4) & 0x7800 & ~(uint)vm.Global(61)) != 0) { found = f; tgt = g59; tb = BlockName(vm, g59); }
            foreach (var s in vm.LiveStrats())
                if (seen.Add(s) && BlockName(vm, s).Contains("Spell") && !BlockName(vm, s).Contains("SpellTarget")) spells++;
            if (tgt != 0 && (vm.Flags(tgt) & 0x4000000) != 0) hits++;
        }
        uint pl = vm.ObjA;
        var cands = vm.LiveStrats().Where(s => (vm.Ram.U32(s + 0xA4) & 0x7800) != 0).ToList();
        if (found < 0 && cands.Count > 0 && pl != 0)
        {
            var near = cands.OrderBy(s => vm.DistSq(s + 0x34, pl + 0x34)).First();
            Console.WriteLine($"{name}: no target; {cands.Count} strats with spell bits, nearest {BlockName(vm, near)} a4 {vm.Ram.U32(near + 0xA4):X} dist {Math.Sqrt(vm.DistSq(near + 0x34, pl + 0x34)):F0} g61 {vm.Global(61):X}");
        }
        if (found >= 0) Console.WriteLine($"{name}: target at f{found} {tgt:X} {tb} a4 {vm.Ram.U32(tgt + 0xA4):X} g61 {vm.Global(61):X}; spell strats {spells}, target hit frames {hits}, unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}]");
    }
    return;
}
if (mode == "cast")
{
    // cast <wad> <variant> <frames> <atFrame> <x> <z> <yaw4096> : (test setup, not the original) move the player to x,z
    // facing yaw at frame atFrame, then tap Cross 2 frames in 8; SPAWNLOG-style log of targets, spells, hits
    var vm = Boot(args[2], args[3]);
    int frames = int.Parse(args[4]), at = int.Parse(args[5]), px = int.Parse(args[6]), pz = int.Parse(args[7]), yaw = int.Parse(args[8]);
    for (int f = 1; f <= frames; f++)
    {
        if (f == at && vm.ObjA != 0) { vm.Ram.W32(vm.ObjA + 0x34, px); vm.Ram.W32(vm.ObjA + 0x3C, pz); vm.Ram.W32(vm.ObjA + 0x28, yaw << 12); }
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, f % 12 < 2 ? PadBit.Cross : 0);
        vm.Frame();
        SpawnLog(vm, f);
        foreach (var s in vm.LiveStrats()) if ((vm.Flags(s) & 0x4000000) != 0 && s != vm.ObjA) Console.WriteLine($"  f{f} hit flag on {s:X} {BlockName(vm, s)} by {vm.Ram.U32(s + 0xE0):X} {(vm.Ram.U32(s + 0xE0) == 0 ? "" : BlockName(vm, vm.Ram.U32(s + 0xE0)))}");
    }
    Console.WriteLine($"unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}]");
    return;
}
if (mode == "locals")
{
    // locals <wad> <frames> <n> [blockHex...] : locals 0..n-1 (hex) of the live strats of the given blocks (all if none)
    var vm = Boot(args[2], "ng");
    int frames = int.Parse(args[3]), n = int.Parse(args[4]);
    var want = args.Skip(5).Select(a => Convert.ToInt32(a, 16)).ToHashSet();
    for (int f = 1; f <= frames; f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); PsxPad.Apply(vm, 0); vm.Frame(); }
    foreach (var s in vm.LiveStrats())
    {
        var bn = BlockName(vm, s);
        if (want.Count > 0 && !(int.TryParse(bn.Split(" ")[0], System.Globalization.NumberStyles.HexNumber, null, out int bo) && want.Contains(bo))) continue;
        uint loc = vm.Ram.U32(s + 8);
        Console.WriteLine($"{s:X} {bn} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} actor {vm.ActorOf(s)} locals " + string.Join(" ", Enumerable.Range(0, n).Select(i => vm.Ram.U32(loc + (uint)(i * 4)).ToString("X"))));
    }
    return;
}
if (mode == "strats")
{
    // strats <wad> <frames> : live strats after N frames: block, first block string, position, pc; blocks with op 0x201 marked
    var vm = Boot(args[2], "none");
    int frames = int.Parse(args[3]);
    for (int f = 1; f <= frames; f++) { PsxPad.Apply(vm, 0); vm.Frame(); }
    var x = vm.Level;
    string BlockOf(int off, out bool exit)
    {
        exit = false;
        foreach (var (o, words) in x.Strats)
            if (off >= o && off < o + words * 4)
            {
                for (int i = 0; i < words; i++) if (BitConverter.ToUInt32(x.D, o + i * 4) == 0x201) exit = true;
                var str = StratDisassembler.BlockStrings(x.D, o, words);
                return $"{o:X} {(str.Count > 0 ? str[0] : "")}";
            }
        return "?";
    }
    foreach (var s in vm.LiveStrats())
    {
        uint pc = vm.Ram.U32(s);
        string b = BlockOf(vm.WadOffsetOfAddr(pc), out bool ex);
        string trig = "";
        for (int i = 0; i < vm.Ram.U8(s + 0xAE); i++) { uint t = vm.Ram.U32(s + 0xA8) + (uint)(i * 16); if (vm.Ram.U32(t) != 0) trig += $" T{i}:{vm.Ram.U32(t):X}/{vm.Ram.S32(t + 4):X}->{vm.WadOffsetOfAddr(vm.Ram.U32(t + 8)):X}"; }
        if (Environment.GetEnvironmentVariable("PATHS") != null && vm.Ram.U32(s + 0x14) != 0)   // PATHS=1: the path nodes (x,y,z) of each strat (p1hp2c)
        {
            var nodes = new List<string>(); int g = 0;
            for (uint p = vm.Ram.U32(s + 0x14); p != 0 && g++ < 200; p = vm.Ram.U32(p)) nodes.Add($"{vm.Ram.S32(p + 0x10)},{vm.Ram.S32(p + 0x14)},{vm.Ram.S32(p + 0x18)}");
            Console.WriteLine($"  path of {s:X}: {string.Join(" ", nodes)}");
        }
        Console.WriteLine($"{s:X} actor {vm.ActorOf(s)} f9c {vm.Ram.U32(s + 0x9C):X} a0 {vm.Ram.U32(s + 0xA0):X} a4 {vm.Ram.U32(s + 0xA4):X} 164 {vm.Ram.U32(s + 0x164):X} 168 {vm.Ram.U32(s + 0x168):X} path {vm.Ram.U32(s + 0x14):X}{trig} blk {b}{(ex ? " [0x201]" : "")} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} pc {vm.WadOffsetOfAddr(pc):X}{(s == vm.ObjA ? " PLAYER" : s == vm.ObjB ? " CAMERA" : "")}");
    }
    return;
}
if (mode == "dis")
{
    var w = new WadFile(args[2], dat.Read(args[2]));
    var x = w.Level;
    int at = Convert.ToInt32(args[3], 16), n = int.Parse(args[4]);
    foreach (var (off, words) in x.Strats)
    {
        if (at < off || at >= off + words * 4) continue;
        Console.WriteLine($"block @{off:X} words {words}");
        var ins = StratDisassembler.Sweep(x.D, off, off + words * 4, new[] { at }, StratGame.For(game).OpCount, true);
        foreach (var i in ins.Values.OrderBy(i => i.Offset).Where(i => i.Offset >= at).Take(n))
            Console.WriteLine($"{i.Offset:X6}  {i.Op:X3}  {i.Text}");
    }
    return;
}
if (mode == "platforms")
{
    // platforms <game> <wad> <variant> <frames> stage [-- stage ...] : P1.3 round 8. A stage is either autopilot
    // waypoints (x,z[,opts] ...) or "P:<pcFrom>:<pcTo>:<hops x,z[,p];...>" for PsxPlatformBot; stages run in order.
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var stages = new List<List<string>> { new List<string>() };
    foreach (var a in args.Skip(5)) { if (a == "--") stages.Add(new List<string>()); else stages[^1].Add(a); }
    var runners = new List<(Func<bool> done, PsxAutopilot ap, PsxPlatformBot pb)>();
    PsxPlatformBot bot = null;
    (int flag, PsxLessonBot bot) lessonStage = (0, null);
    (int idx, string block) followStage = (-1, null);
    var flyBots = new Dictionary<int, PsxFlyBot>(); int curFrame = 0;
    var boxBots = new Dictionary<int, PsxBoxBot>();
    var jinxBots = new Dictionary<int, PsxJinxBot>();
    var kittenBots = new Dictionary<int, PsxKittenBot>();
    var waitStages = new HashSet<int>();
    var hopped = new HashSet<int>();   // autopilot stages ended by a door hop (a jump of more than 3000 units in a frame)
    int lastX = int.MinValue, lastZ = 0;
    foreach (var st in stages)
    {
        if (st.Count == 1 && st[0].StartsWith("P:"))
        {
            var a = st[0].Split(':');
            var pb = new PsxPlatformBot(Convert.ToInt32(a[1], 16), Convert.ToInt32(a[2], 16), a[3].Split(';')) { Log = Console.WriteLine };
            if (Environment.GetEnvironmentVariable("BACK") is string bk) pb.Back = int.Parse(bk);
            pb.AirSteerLedge = a.Length > 4 && a[4] == "air";
            if (Environment.GetEnvironmentVariable("BRAKE") is string br) { pb.Brake = int.Parse(br.TrimStart('-')); pb.BrakeBack = br.StartsWith("-"); }
            runners.Add((() => pb.Done, null, pb)); bot = pb;
        }
        else if (st.Count == 1 && st[0].StartsWith("B:"))
        {
            // B:<block>:<untilFrame>[:turnSign[:climbSign[:dy]]]: PsxFlyBot towards that block's grown strats until that frame
            var a = st[0].Split(':'); int until = int.Parse(a[2]);
            flyBots[runners.Count] = new PsxFlyBot(a[1]) { Log = Console.WriteLine, TurnSign = a.Length > 3 ? int.Parse(a[3]) : 1, ClimbSign = a.Length > 4 ? int.Parse(a[4]) : 1, TargetDy = a.Length > 5 ? int.Parse(a[5]) : 0, SlowAngle = int.Parse(Environment.GetEnvironmentVariable("SLOW") ?? "4096") };
            runners.Add((() => curFrame >= until, null, null));
        }
        else if (st.Count == 1 && st[0].StartsWith("F:"))
        {
            // F:<block text>[:<frames>]: follow the nearest live strat of that block (stay within 1200, full stick), frames long
            var a = st[0].Split(':'); string bt = a[1]; int nf = a.Length > 2 ? int.Parse(a[2]) : 2000; int left = nf;
            followStage = (runners.Count, bt);
            runners.Add((() => left-- <= 0, null, null));
        }
        else if (st.Count == 1 && st[0].StartsWith("X:"))
        {
            // X:<ox>:<oz>:<c0>:<r0>:<c1>:<r1>:<pedestals c,r;...>:<pushes c,r,D;...> PsxBoxBot (P1.3 round 9, T1L8M001 box rooms)
            var a = st[0].Split(':');
            var ped = a[7].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(q => { var b = q.Split(','); return (int.Parse(b[0]), int.Parse(b[1])); });
            var bb = new PsxBoxBot(int.Parse(a[1]), int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), int.Parse(a[5]), int.Parse(a[6]), ped, a[8].Split(';').Select(q => q.Replace(',', ':'))) { Log = Console.WriteLine, Hold = int.Parse(Environment.GetEnvironmentVariable("BOXHOLD") ?? "10") };
            boxBots[runners.Count] = bb;
            runners.Add((() => bb.Done, null, null));
        }
        else if (st.Count == 1 && st[0].StartsWith("U:"))
        {
            // U:<block text>:<y>: stand still until a live strat of that block is higher than y (round 10, a riding table)
            var a = st[0].Split(':'); int uy = int.Parse(a[2]);
            runners.Add((() => vm.LiveStrats().Any(t => BlockName(vm, t).Contains(a[1]) && vm.Ram.S32(t + 0x38) > uy), null, null));
            waitStages.Add(runners.Count - 1);
        }
        else if (st.Count == 1 && st[0].StartsWith("J:"))
        {
            // J:<block>[:<hold>[:<homeX>,<homeZ>]]: PsxJinxBot (round 10) until no strat of that block is alive
            var a = st[0].Split(':');
            var jb = new PsxJinxBot(a[1]) { Log = Console.WriteLine };
            if (a.Length > 2) jb.Hold = int.Parse(a[2]);
            if (a.Length > 3 && a[3].Length > 0) { var h = a[3].Split(','); jb.HomeX = int.Parse(h[0]); jb.HomeZ = int.Parse(h[1]); }
            if (a.Length > 4) jb.MovingOnly = int.Parse(a[4]);                                   // :<moving> only strats moving more than that per frame
            if (a.Length > 5) { int fl = int.Parse(a[5]); jb.Until = v => GameOps.BitFlag(v, fl) != 0; jb.MaxFrames = 20000; }   // :<flag> until that bit flag is set
            jb.Blind = Environment.GetEnvironmentVariable("JBLIND") != null;
            if (Environment.GetEnvironmentVariable("JINTERCEPT") is string ji) { var q = ji.Split(','); jb.Intercept = true; jb.StartRange = int.Parse(q[0]); jb.ReleaseRange = int.Parse(q[1]); if (q.Length > 2) jb.MinHold = int.Parse(q[2]); if (q.Length > 3) jb.Pause = int.Parse(q[3]); }   // round 11
            if (Environment.GetEnvironmentVariable("JRANGE") is string jr) { var q = jr.Split(','); jb.Range = int.Parse(q[0]); jb.Near = int.Parse(q[1]); }
            jinxBots[runners.Count] = jb;
            runners.Add((() => jb.Done, null, null));
        }
        else if (st.Count == 1 && st[0].StartsWith("K:"))
        {
            // K:<frames>: PsxKittenBot (round 11, T1L8M004 door 9) for that many frames or until a level change
            var kb = new PsxKittenBot { Log = Console.WriteLine, MaxFrames = int.Parse(st[0].Substring(2)) };
            kittenBots[runners.Count] = kb;
            runners.Add((() => kb.Done, null, null));
        }
        else if (st.Count == 1 && st[0].StartsWith("L:"))
        {
            // L:<flag>: PsxLessonBot (Cross outside the symbol game) until the bit flag is set
            int fl = int.Parse(st[0].Substring(2));
            lessonStage = (fl, new PsxLessonBot(vm) { Log = Console.WriteLine });
            runners.Add((() => GameOps.BitFlag(vm, fl) != 0, null, null));
        }
        else { var ap = new PsxAutopilot(st) { Log = Console.WriteLine, FullStick = Environment.GetEnvironmentVariable("FULL") != null || runners.Count >= int.Parse(Environment.GetEnvironmentVariable("FULLFROM") ?? "999") }; int k = runners.Count; runners.Add((() => ap.Done || hopped.Contains(k), ap, null)); }   // FULLFROM=<stage>: full stick from that stage on (round 10)
    }
    var ring = Environment.GetEnvironmentVariable("RING") is string rn ? new PsxRingBot(vm, rn) { Log = Console.WriteLine } : null;
    var tfg = Environment.GetEnvironmentVariable("TRANSFIG") != null ? new PsxTransfigBot(vm) { Log = Console.WriteLine } : null;
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _); curFrame = f;
        uint pad = 0; int lx = 0x80, ly = 0x80;
        if (vm.ObjA != 0)
        {
            int hx = vm.Ram.S32(vm.ObjA + 0x34), hz = vm.Ram.S32(vm.ObjA + 0x3C);
            if (lastX != int.MinValue && Math.Abs(hx - lastX) + Math.Abs(hz - lastZ) > 3000)
            {
                int ci = runners.FindIndex(x => !x.done());
                if (ci >= 0 && runners[ci].ap != null) { hopped.Add(ci); Console.WriteLine($"f{f} door hop to {hx},{hz}: stage {ci} ends"); }
            }
            lastX = hx; lastZ = hz;
        }
        var cur = runners.FirstOrDefault(x => !x.done());
        if (cur.ap != null) cur.ap.Next(vm, out pad, out lx, out ly);
        else if (cur.pb != null) cur.pb.Next(vm, out pad, out lx, out ly);
        else if (flyBots.TryGetValue(runners.FindIndex(x => !x.done()), out var fb)) fb.Next(vm, out pad, out lx, out ly);
        else if (boxBots.TryGetValue(runners.FindIndex(x => !x.done()), out var xb)) xb.Next(vm, out pad, out lx, out ly);
        else if (jinxBots.TryGetValue(runners.FindIndex(x => !x.done()), out var jxb)) jxb.Next(vm, out pad, out lx, out ly);
        else if (kittenBots.TryGetValue(runners.FindIndex(x => !x.done()), out var ktb)) ktb.Next(vm, out pad, out lx, out ly);
        else if (waitStages.Contains(runners.FindIndex(x => !x.done()))) { }
        else if (followStage.block != null && runners.FindIndex(x => !x.done()) == followStage.idx && vm.ObjA != 0)
        {
            uint pl = vm.ObjA; int px = vm.Ram.S32(pl + 0x34), pz = vm.Ram.S32(pl + 0x3C);
            uint tgt = vm.LiveStrats().Where(t => BlockName(vm, t).Contains(followStage.block)).OrderBy(t => Math.Abs((long)vm.Ram.S32(t + 0x34) - px) + Math.Abs((long)vm.Ram.S32(t + 0x3C) - pz)).FirstOrDefault();
            if (tgt != 0)
            {
                int dx = vm.Ram.S32(tgt + 0x34) - px, dz = vm.Ram.S32(tgt + 0x3C) - pz;
                if ((long)dx * dx + (long)dz * dz > 1200L * 1200)
                {
                    int ang = ObjOps.Ratan2(vm, dx, dz) - vm.Ram.S16(0x8007898E);
                    lx = Math.Clamp(0x80 - vm.Sin(ang) * 160 / 4096, 0, 255); ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 160 / 4096, 0, 255);
                }
            }
            if (f % 12 < 2) pad = PadBit.Cross;
        }
        else if (f % 12 < 2) pad = PadBit.Cross;
        // the lesson game takes over whenever it runs (an autopilot stage before it can end in a door hop)
        if (lessonStage.bot != null && GameOps.BitFlag(vm, lessonStage.flag) == 0 && lessonStage.bot.Hp1Phase(vm) != 0) lessonStage.bot.Next(vm, out pad, out lx, out ly);
        if (ring != null && ring.Next(vm, out uint rp)) { pad = rp; lx = ly = 0x80; }
        if (tfg != null && tfg.Next(vm, out uint tp)) { pad = tp; lx = ly = 0x80; }
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (f % int.Parse(Environment.GetEnvironmentVariable("EVERY") ?? "100") == 0) Report(vm, f);
        if (Environment.GetEnvironmentVariable("LOCALSOF") is string lo3 && f >= int.Parse(Environment.GetEnvironmentVariable("LOCALSFROM") ?? "0") && f % int.Parse(Environment.GetEnvironmentVariable("LOCALSEVERY") ?? "100") == 0)
        {
            // LOCALSOF=<blockHex>,<n> (as in goto), from frame LOCALSFROM (P1.3 round 9)
            var a = lo3.Split(','); int blk = Convert.ToInt32(a[0], 16), nl = int.Parse(a[1]);
            foreach (var s3 in vm.LiveStrats())
            {
                int pc3 = vm.WadOffsetOfAddr(vm.Ram.U32(s3));
                foreach (var (o, w) in vm.Level.Strats) if (o == blk && pc3 >= o && pc3 < o + w * 4)
                    Console.WriteLine($"  L f{f} {s3:X} pc {pc3:X} pad {pad:X} " + string.Join(" ", Enumerable.Range(0, nl).Select(i => $"{i}:{vm.Ram.S32(vm.Ram.U32(s3 + 8) + (uint)(i * 4)) >> 12}")));
            }
        }
        if (Environment.GetEnvironmentVariable("TRACKS") is string trk && f % int.Parse(Environment.GetEnvironmentVariable("TRACKEVERY") ?? "1") == 0)
            foreach (var s2 in vm.LiveStrats()) { var bn = BlockName(vm, s2); if (bn.Contains(trk)) Console.WriteLine($"  f{f} {s2:X} {bn} pos {vm.Ram.S32(s2 + 0x34)},{vm.Ram.S32(s2 + 0x38)},{vm.Ram.S32(s2 + 0x3C)} pc {vm.WadOffsetOfAddr(vm.Ram.U32(s2)):X} player {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x38)},{vm.Ram.S32(vm.ObjA + 0x3C)}{(Environment.GetEnvironmentVariable("TRACKFULL") != null ? $" a0 {vm.Ram.U32(s2 + 0xA0):X} a4 {vm.Ram.U32(s2 + 0xA4):X} 164 {vm.Ram.U32(s2 + 0x164):X} 168 {vm.Ram.U32(s2 + 0x168):X} sph {vm.Ram.S16(s2 + 0x11E)} r{vm.Ram.S16(s2 + 0x122)} g59 {vm.Global(59):X}" : "")}"); }
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} LEVEL CHANGE -> {nx}"); break; }
    }
    if (Environment.GetEnvironmentVariable("SHOW") is string show2)
        foreach (var s2 in vm.LiveStrats()) { var bn = BlockName(vm, s2); if (show2.Split(',').Any(t => bn.Contains(t))) Console.WriteLine($"  {s2:X} {bn} pos {vm.Ram.S32(s2 + 0x34)},{vm.Ram.S32(s2 + 0x38)},{vm.Ram.S32(s2 + 0x3C)} pc {vm.WadOffsetOfAddr(vm.Ram.U32(s2)):X} a0 {vm.Ram.U32(s2 + 0xA0):X} c8 {vm.Ram.U32(s2 + 0xC8):X} parent {vm.Ram.U32(s2 + 0x10):X} sph {vm.Ram.U16(s2 + 0x116)} {vm.Ram.S16(s2 + 0x11C)},{vm.Ram.S16(s2 + 0x11E)},{vm.Ram.S16(s2 + 0x120)} r{vm.Ram.S16(s2 + 0x122)} a4 {vm.Ram.U32(s2 + 0xA4):X} 164 {vm.Ram.U32(s2 + 0x164):X} 15C {vm.Ram.U32(s2 + 0x15C):X} f9c {vm.Ram.U32(s2 + 0x9C):X} locals " + string.Join(" ", Enumerable.Range(0, int.Parse(Environment.GetEnvironmentVariable("NLOC") ?? "6")).Select(k => (vm.Ram.S32(vm.Ram.U32(s2 + 8) + (uint)k * 4) >> 12).ToString()))); }
    Console.WriteLine($"stages done {runners.Count(x => x.done())}/{runners.Count} unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}]");
    return;
}
if (mode == "ride")
{
    // ride <game> <wad> <variant> <frame> <strat hex> <dy> waypoints... : the autopilot until <frame>, then the player put
    // dy above the strat and steered to its centre every frame; prints player and strat (P1.3 round 8, platform tests)
    var vm = Boot(args[2], args[3]);
    int at = int.Parse(args[4]); uint s = Convert.ToUInt32(args[5], 16); int dy = int.Parse(args[6]);
    var ap = new PsxAutopilot(args.Skip(7));
    for (int f = 1; f <= at + 150; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        uint pad = 0; int lx = 0x80, ly = 0x80;
        uint p = vm.ObjA;
        if (f < at) ap.Next(vm, out pad, out lx, out ly);
        else
        {
            if (f == at) foreach (uint b in new uint[] { 0x34, 0x54 }) { vm.Ram.W32(p + b, vm.Ram.S32(s + 0x34)); vm.Ram.W32(p + b + 4, vm.Ram.S32(s + 0x38) + dy); vm.Ram.W32(p + b + 8, vm.Ram.S32(s + 0x3C)); }
            int ddx = vm.Ram.S32(s + 0x34) - vm.Ram.S32(p + 0x34), ddz = vm.Ram.S32(s + 0x3C) - vm.Ram.S32(p + 0x3C);
            if (Math.Abs(ddx) + Math.Abs(ddz) > 150) PsxAutopilot.Steer(vm, ddx, ddz, out lx, out ly);
        }
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        if (f >= at && (f - at) % int.Parse(Environment.GetEnvironmentVariable("RIDEEVERY") ?? "3") == 0) Console.WriteLine($"f{f} pc {vm.WadOffsetOfAddr(vm.Ram.U32(p)):X} player {vm.Ram.S32(p + 0x34)},{vm.Ram.S32(p + 0x38)},{vm.Ram.S32(p + 0x3C)} strat {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} e0 {vm.Ram.U32(p + 0xE0):X}");
    }
    return;
}
if (mode == "dump")
{
    // dump <game> wad hexFrom n : n words of the level data from an offset, 8 per line (hex)
    var x = new WadFile(args[2], dat.Read(args[2])).Level;
    int from = Convert.ToInt32(args[3], 16), n = int.Parse(args[4]);
    for (int i = 0; i < n; i += 8)
        Console.WriteLine($"{from + i * 4:X6} " + string.Join(" ", Enumerable.Range(i, Math.Min(8, n - i)).Select(k => BitConverter.ToUInt32(x.D, from + k * 4).ToString("X8"))));
    return;
}
if (mode == "wordall")
{
    // wordall <game> hexword : aligned occurrences in every level WAD's level data (strat blocks named, else "data"),
    // with the preceding words (P1.3 round 8: who sets a flag passed as an actor argument)
    uint want = Convert.ToUInt32(args[2], 16);
    foreach (var name in dat.LevelWads())
    {
        var x = new WadFile(name, dat.Read(name)).Level;
        for (int o = 0; o + 4 <= x.D.Length; o += 4)
        {
            if (BitConverter.ToUInt32(x.D, o) != want) continue;
            string where = "data";
            foreach (var (off, words) in x.Strats) if (o >= off && o < off + words * 4) where = $"{off:X} {StratDisassembler.BlockStrings(x.D, off, words).FirstOrDefault()}";
            Console.WriteLine($"{name} {o:X} [{where}] prev " + string.Join(" ", Enumerable.Range(1, 3).Where(j => o - j * 4 >= 0).Select(j => BitConverter.ToUInt32(x.D, o - j * 4).ToString("X"))) + " next " + (o + 8 <= x.D.Length ? BitConverter.ToUInt32(x.D, o + 4).ToString("X") : ""));
        }
    }
    return;
}
if (mode == "word")
{
    // word <game> wad hexword : find aligned occurrences inside strat blocks
    var w = new WadFile(args[2], dat.Read(args[2]));
    var x = w.Level;
    uint want = Convert.ToUInt32(args[3], 16);
    foreach (var (off, words) in x.Strats)
        for (int i = 0; i < words; i++)
            if (BitConverter.ToUInt32(x.D, off + i * 4) == want) Console.WriteLine($"block {off:X}: {off + i * 4:X}  prev " + string.Join(" ", Enumerable.Range(1, 4).Where(j => i - j >= 0).Select(j => BitConverter.ToUInt32(x.D, off + (i - j) * 4).ToString("X8"))));
    return;
}
if (mode == "callers")
{
    // callers <game> wad hextarget : any aligned word whose (pc+4+arg*4) hits the target (any op)
    var w = new WadFile(args[2], dat.Read(args[2]));
    var x = w.Level;
    int tgt = Convert.ToInt32(args[3], 16);
    foreach (var (off, words) in x.Strats)
        for (int i = 0; i < words; i++)
        {
            int p = off + i * 4; uint v = BitConverter.ToUInt32(x.D, p);
            int op = (int)(v & 0xFFFF), a = (int)v >> 16;
            if (op < 0x45 && p + 4 + a * 4 == tgt) Console.WriteLine($"{p:X} op{op:X}");
            if (BitConverter.ToUInt32(x.D, p) == (uint)(tgt - x.Offset)) Console.WriteLine($"{p:X} dataptr-ish word (xspd rel)");
        }
    return;
}
if (mode == "lin")
{
    // lin <game> wad <hexFrom> <hexTo> : linear listing (every aligned word swept as a start; P1.3 round 7)
    var w = new WadFile(args[2], dat.Read(args[2]));
    var x = w.Level;
    int a0 = Convert.ToInt32(args[3], 16), a1 = Convert.ToInt32(args[4], 16);
    foreach (var (off, words) in x.Strats)
    {
        if (a1 <= off || a0 >= off + words * 4) continue;
        var starts = Enumerable.Range(0, words).Select(i => off + i * 4).ToArray();
        var ins = StratDisassembler.Sweep(x.D, off, off + words * 4, starts, StratGame.For(game).OpCount, true);
        foreach (var i in ins.Values.OrderBy(i => i.Offset)) if (i.Offset >= a0 && i.Offset < a1) Console.WriteLine($"{i.Offset:X6}  {i.Op:X3}  {i.Text}");
    }
    return;
}
if (mode == "grep")
{
    // grep <game> wad text : sweep every block from every aligned word (cheap superset) and print text matches
    var w = new WadFile(args[2], dat.Read(args[2]));
    var x = w.Level;
    foreach (var (off, words) in x.Strats)
    {
        var starts = Enumerable.Range(0, words).Select(i => off + i * 4).ToArray();
        var ins = StratDisassembler.Sweep(x.D, off, off + words * 4, starts, StratGame.For(game).OpCount, true);
        var all = ins.Values.OrderBy(i => i.Offset).ToList();
        int ctx = int.Parse(Environment.GetEnvironmentVariable("CTX") ?? "0");   // env CTX=n: the n instructions before each match
        for (int k = 0; k < all.Count; k++)
        {
            var i = all[k];
            if (i.Text == null || !i.Text.Contains(args[3])) continue;
            for (int j = Math.Max(0, k - ctx); j < k; j++) Console.WriteLine($"      {all[j].Offset:X}: {all[j].Text}");
            Console.WriteLine($"blk {off:X} {i.Offset:X}: {i.Text}");
        }
    }
    return;
}
if (mode == "raw")
{
    foreach (var name in dat.LevelWads())
    {
        var w = new WadFile(name, dat.Read(name));
        var x = w.Level;
        foreach (var (off, words) in x.Strats)
            for (int i = 0; i < words - 6; i++)
            {
                uint v = BitConverter.ToUInt32(x.D, off + i * 4);
                int op = (int)(v & 0xFFFF), a = (int)v >> 16;
                if (op < 0x40 && a >= 0x5B && a <= 0x5E)
                    Console.WriteLine($"{name} {off + i * 4:X} op{op:X} var{a:X} next " + string.Join(" ", Enumerable.Range(1, 6).Select(j => BitConverter.ToUInt32(x.D, off + (i + j) * 4).ToString("X8"))));
            }
    }
    return;
}
if (mode == "scanprev")
{
    foreach (var name in dat.LevelWads())
    {
        var w = new WadFile(name, dat.Read(name));
        var x = w.Level;
        int bi = 0;
        foreach (var (off, words) in x.Strats)
        {
            var ins = StratDisassembler.Sweep(x.D, off, off + words * 4, new[] { off }, StratGame.For(game).OpCount, true);
            var sorted = ins.Values.OrderBy(i => i.Offset).ToList();
            for (int k = 0; k < sorted.Count; k++)
            {
                var i = sorted[k];
                if ((args.Length > 3 && args[2] == name && i.Op == Convert.ToInt32(args[3], 16) && i.Arg == int.Parse(args[4])) || (args.Length <= 3 && i.Op == 7 && i.Arg >= 0x5B && i.Arg <= 0x5E))
                    Console.WriteLine($"{name} blk{bi} {i.Offset:X}: " + string.Join(" | ", sorted.Skip(k).Take(5).Select(z => z.Text)));
            }
            bi++;
        }
    }
    return;
}

if (mode == "story")
{
    // story <game> <wad> <variant> <frames> [steps...] (P1.3 p1hp2): the steps of PsxScript (waypoints, "@text", "!wait,n",
    // "!pipes", "!lev,Block,x,z"); without steps Cross is tapped every 12 frames (env TAP=<n>, TAPBTN=<hex pad>). Prints
    // the drawn text whenever it changes (decoded), the player position every 200 frames, and the level change.
    var vm = Boot(args[2], args[3]);
    int max = int.Parse(args[4]);
    var script = args.Length > 5 ? new PsxScript(args.Skip(5)) { Log = Console.WriteLine } : null;
    int tap = int.Parse(Environment.GetEnvironmentVariable("TAP") ?? "12");
    uint tapBtn = Convert.ToUInt32(Environment.GetEnvironmentVariable("TAPBTN") ?? "4000", 16);
    string last = ""; int restarts = 0;
    for (int f = 1; f <= max; f++)
    {
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        uint pad = 0; int lx = 0x80, ly = 0x80;
        if (script != null) script.Next(vm, out pad, out lx, out ly);
        else if (tap > 0 && f % tap < 2) pad = tapBtn;
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad, lx, ly);
        vm.Frame();
        string g = Glyphs(vm);
        if (g != last) { if (g.Length > 0) Console.WriteLine($"f{f} TEXT {g}"); last = g; }
        if (Environment.GetEnvironmentVariable("SPAWNLOG") != null) SpawnLog(vm, f);
        if (Environment.GetEnvironmentVariable("GLOBALS") is string gls)   // GLOBALS=n,n..: print the globals when they change (p1hp2b)
        {
            string gv = string.Join(" ", gls.Split(',').Select(n => $"g{n}={vm.Global(int.Parse(n)):X}"));
            if (gv != _lastGlobals) { Console.WriteLine($"  f{f} {gv}"); _lastGlobals = gv; }
        }
        if (Environment.GetEnvironmentVariable("HURT") != null && vm.ObjA != 0)   // HURT=1 (p1hp2d): each heart lost, with Harry's position and his last contact (+0xE0)
        {
            int hh = vm.Ram.S32(0x80082980);
            if (hh < _hurtLast) { uint e0 = vm.Ram.U32(vm.ObjA + 0xE0); Console.WriteLine($"  f{f} HURT hearts {hh / 4096.0:F2} at {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x38)},{vm.Ram.S32(vm.ObjA + 0x3C)} e0 {(e0 == 0 ? "-" : $"{BlockName(vm, e0)} {vm.Ram.S32(e0 + 0x34)},{vm.Ram.S32(e0 + 0x38)},{vm.Ram.S32(e0 + 0x3C)}")}"); }
            _hurtLast = hh;
        }
        if (Environment.GetEnvironmentVariable("WATCHLOC") is string wl)   // WATCHLOC=<pc from hex>-<pc to hex>:i,j..: those locals of the strats running there, printed when they change (p1hp2d)
        {
            var wp = wl.Split(':'); var rg = wp[0].Split('-');
            int pf = Convert.ToInt32(rg[0], 16), pt = Convert.ToInt32(rg[1], 16);
            foreach (var s in PsxHp2Bots.StratsAt(vm, pf, pt))
            {
                string lv = string.Join(" ", wp[1].Split(',').Select(n => $"{n}:{vm.Ram.S32(vm.Ram.U32(s + 8) + (uint)(int.Parse(n) * 4)) >> 12}"));
                if (!_watchLoc.TryGetValue(s, out var o) || o != lv) { Console.WriteLine($"  f{f} {s:X} {lv}"); _watchLoc[s] = lv; }
            }
        }
        if (Environment.GetEnvironmentVariable("TRACKS") is string trk)   // positions of matching strats, printed when they change by > 256
            foreach (var s in vm.LiveStrats())
            {
                var bn = BlockName(vm, s); if (!bn.Contains(trk)) continue;
                var pos = (vm.Ram.S32(s + 0x34), vm.Ram.S32(s + 0x38), vm.Ram.S32(s + 0x3C));
                if (!_tracked.TryGetValue(s, out var o) || Math.Abs(o.Item1 - pos.Item1) + Math.Abs(o.Item2 - pos.Item2) + Math.Abs(o.Item3 - pos.Item3) > 256)
                { Console.WriteLine($"  f{f} {s:X} {bn} pos {pos.Item1},{pos.Item2},{pos.Item3}"); _tracked[s] = pos; }
            }
        if (Environment.GetEnvironmentVariable("SLOPE") is string slp && f % int.Parse(slp) == 0 && vm.ObjA != 0)   // SLOPE=n (p1hp2c): the player's floor slope vars every n frames
            Console.WriteLine($"  f{f} slope 5F {ObjOps.GroundSlope(vm, vm.ObjA, 0x5F)} 60 {ObjOps.GroundSlope(vm, vm.ObjA, 0x60)} 61 {ObjOps.GroundSlope(vm, vm.ObjA, 0x61) >> 12:X} 62 {ObjOps.GroundSlope(vm, vm.ObjA, 0x62) >> 12:X} e4+6 {vm.Ram.U16(vm.Ram.U32(vm.ObjA + 0xE4) + 6):X} yaw {(vm.Ram.S32(vm.ObjA + 0x28) >> 12) & 0xFFF:X} pos {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x38)},{vm.Ram.S32(vm.ObjA + 0x3C)}");
        if (f % 200 == 0) { uint p = vm.ObjA; Console.WriteLine($"f{f} player {(p == 0 ? "none" : $"{vm.Ram.S32(p + 0x34)},{vm.Ram.S32(p + 0x38)},{vm.Ram.S32(p + 0x3C)}")} hearts {vm.Ram.S32(0x80082980) / 4096.0:F2} missing {string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}"); }
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx)
        {
            if (PsxLevelFlow.IsRestart(vm) && restarts++ < int.Parse(Environment.GetEnvironmentVariable("RESTARTS") ?? "0"))
            {
                // P1.3 (p1hp2b): game over / op 0x87: the same level again from the restored checkpoint, the script from its start
                Console.WriteLine($"f{f} RESTART {nx} (lives {vm.Ram.S32(0x80082980) >> 12})");
                var carry = PsxLevelFlow.Carry(vm);
                var tmp = Path.Combine(Path.GetTempPath(), "psxvm_restart.carry"); File.WriteAllBytes(tmp, carry);
                vm = Boot(nx, "c:" + tmp);
                if (script != null) script = new PsxScript(args.Skip(5)) { Log = Console.WriteLine };
                continue;
            }
            Console.WriteLine($"f{f} LEVEL CHANGE -> {nx}{(PsxLevelFlow.IsRestart(vm) ? " (restart)" : "")}");
            if (Environment.GetEnvironmentVariable("SAVECARRY") is string sc) { Directory.CreateDirectory(sc); File.WriteAllBytes(Path.Combine(sc, nx + ".carry"), PsxLevelFlow.Carry(vm)); File.WriteAllBytes(Path.Combine(sc, args[2].Replace(".WAD", "") + "_" + nx + ".carry"), PsxLevelFlow.Carry(vm)); }
            break;
        }
    }
    if (Environment.GetEnvironmentVariable("TEXTBOX") != null)   // TEXTBOX=1 (p1hp2c): the two text boxes' state words at the end
        foreach (uint bx in new[] { PsxTextSystem.BoxMain, PsxTextSystem.BoxAlt })
            Console.WriteLine($"box {bx:X} open {vm.Ram.U8(bx)} lines {vm.Ram.U8(bx + 1)} first {vm.Ram.U8(bx + 2)} vis {vm.Ram.U8(bx + 3)} 5A8 {vm.Ram.S16(bx + 0x5A8)} 5AA {vm.Ram.S16(bx + 0x5AA)} 5AC {vm.Ram.S32(bx + 0x5AC)} 5B0 {vm.Ram.S32(bx + 0x5B0)} 5B4 {vm.Ram.S32(bx + 0x5B4)} 5B8 {vm.Ram.S32(bx + 0x5B8)} 5BC {vm.Ram.S32(bx + 0x5BC):X} 5C0 {vm.Ram.S32(bx + 0x5C0)} 5C4 {vm.Ram.U16(bx + 0x5C4)} 5C6 {vm.Ram.S16(bx + 0x5C6)} 5C9 {vm.Ram.U8(bx + 0x5C9)}");
    Console.WriteLine($"unported [{string.Join(",", vm.Missing.Select(k => $"{k.Key:X}@{vm.MissingWhere[k.Key]}"))}] vars [{string.Join(",", vm.MissingVars.Keys.Select(k => k.ToString("X")))}]");
    if (Environment.GetEnvironmentVariable("FLOORMAP") is string fm)   // FLOORMAP=x0,z0,x1,z1,step[,probeY]: the floor map of the final state
    {
        var a = fm.Split(',').Select(int.Parse).ToArray();
        FloorMap(vm, a[0], a[1], a[2], a[3], a[4], a.Length > 5 ? a[5] : (int?)null);
    }
    if (Environment.GetEnvironmentVariable("ROUTE") is string rt)   // ROUTE=tx,tz,x0,z0,x1,z1,step,probeY: waypoints from the player
    {
        var a = rt.Split(',').Select(int.Parse).ToArray();
        Route(vm, a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7]);
    }
    if (Environment.GetEnvironmentVariable("SHOW") is string show)
        foreach (var s in vm.LiveStrats()) { var bn = BlockName(vm, s); if (show == "*" || show.Split(',').Any(t => bn.Contains(t))) Console.WriteLine($"  {s:X} {bn} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)} pc {vm.WadOffsetOfAddr(vm.Ram.U32(s)):X}" + (Environment.GetEnvironmentVariable("LOCALSN") is string ln ? " locals " + string.Join(" ", Enumerable.Range(0, int.Parse(ln)).Select(i => $"{i}:{vm.Ram.S32(vm.Ram.U32(s + 8) + (uint)(i * 4)) >> (Environment.GetEnvironmentVariable("LOCALSRAW") != null ? 0 : 12)}")) : "")); }
    return;
}
if (mode == "run")
{
    // run <game> wad variant frames
    string wadName = args[2]; string variant = args[3]; int frames = int.Parse(args[4]);
    var vm = Boot(wadName, variant);
    for (int f = 1; f <= frames; f++)
    {
        uint pad = f % 12 < 2 ? PadBit.Cross : f > 200 ? PadBit.Up : 0;
        if (Environment.GetEnvironmentVariable("PAD") == "up") pad = f > 50 ? PadBit.Up : 0;
        PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
        vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
        PsxPad.Apply(vm, pad);
        vm.Frame();
        if (f % 40 == 0 || f < 4) Report(vm, f);
        if (args.Length > 5 && f == int.Parse(args[5])) TraceRun(vm, args.Length > 6 && args[6] == "cam" ? vm.ObjB : vm.ObjA);
        if (PsxLevelFlow.Pending(vm, out _, out _, out _) is string nx) { Console.WriteLine($"f{f} level change -> {nx}"); break; }
    }
    return;
}

StratVm Boot(string wadName, string variant)
{
    var vm = new StratVm(StratGame.For(game), exe);
    var w = new WadFile(wadName, dat.Read(wadName));
    vm.LoadLevel(w.Level);
    vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
    int t = wadName[1] - '0', l = wadName[3] - '0', m = int.Parse(wadName.Substring(5, 3));
    var r = vm.Ram;
    if (variant.StartsWith("c:"))
        PsxLevelFlow.Restore(vm, File.ReadAllBytes(variant.Substring(2)));   // a progress block saved by story's SAVECARRY (p1hp2)
    else if (variant.StartsWith("ng"))
    {
        PsxLevelFlow.NewGame(vm, t, l, m);   // with the earlier lessons' spell flags (P1.3 p1spell)
        if (variant.Length > 2)
        {
            // ngTLMM prev
            var p = variant.Substring(2);
            r.W8(0x80082426, (byte)(p[0] - '0')); r.W8(0x80082427, (byte)(p[1] - '0')); r.W8(0x80082428, (byte)int.Parse(p.Substring(2)));
        }
    }
    if (Environment.GetEnvironmentVariable("SPELLFLAGS") is string sf)
        foreach (var n in sf.Split(',')) GameOps.SetBitFlag(vm, int.Parse(n), 1);
    // BYTEFLAGS=n=v,...: byte flags before the level entry (P1.3 round 9: byte flag 0 = the door the player comes through)
    if (Environment.GetEnvironmentVariable("BYTEFLAGS") is string bf)
        foreach (var kv in bf.Split(',')) { var a = kv.Split('='); GameOps.SetByteFlag(vm, int.Parse(a[0]), int.Parse(a[1])); }
    GameOps.EnterLevel(vm, t, l, m);
    vm.SpawnMapActors();
    Instrument(vm);
    return vm;
}

// env WATCH=g<n>|<hexaddr>: print each op that changes the word; TRACETICK=<tick> with TRACEWHO=cam|<hex strat> (default player)
void Instrument(StratVm vm)
{
    if (Environment.GetEnvironmentVariable("FLAGLOG") != null)
    {
        // every distinct (pc, flag) read of the progress flags: ops 0x173 byte flag, 0x174 bit flag
        var seenF = new HashSet<(uint, int)>();
        foreach (int op in new[] { 0x173, 0x174 })
        {
            var h = vm.Ext[op - 0x45]; int oo = op;
            vm.Ext[op - 0x45] = (v, s) =>
            {
                uint pc = v.Ram.U32(s) - 4; int n = v.Peek(s) >> 12;
                h(v, s);
                if (seenF.Add((pc, n))) Console.WriteLine($"  FLAG t{v.Tick} op{oo:X} n {n} -> {v.Peek(s) >> 12} strat {s:X} pc {v.WadOffsetOfAddr(pc):X}");
            };
        }
    }
    if (Environment.GetEnvironmentVariable("EVDROP") is string evd)
    {
        // EVDROP=<id>: experiment only (round 11, not the original): send_event of that id is dropped
        int drop = int.Parse(evd); var h = vm.Ext[0x1E5 - 0x45];
        vm.Ext[0x1E5 - 0x45] = (v, s) => { if (v.Peek(s) >> 12 == drop) { v.Pop(s); v.Pop(s); Console.WriteLine($"  EVDROP t{v.Tick} {drop}"); return; } h(v, s); };
    }
    if (Environment.GetEnvironmentVariable("EVLOG") is string evl)
    {
        // EVLOG=<id>: every send_event / broadcast_event of that event id, with the sender (P1.3 round 8)
        int want = int.Parse(evl);
        foreach (int op in new[] { 0x1E5, 0x1E6 })
        {
            var h = vm.Ext[op - 0x45]; int oo = op;
            vm.Ext[op - 0x45] = (v, s) => { int id = v.Peek(s) >> 12; if (id == want) Console.WriteLine($"  EV t{v.Tick} op{oo:X} id {id} from {s:X} {BlockName(v, s)} pc {v.WadOffsetOfAddr(v.Ram.U32(s) - 4):X} at {v.Ram.S32(s + 0x34)},{v.Ram.S32(s + 0x38)},{v.Ram.S32(s + 0x3C)}"); h(v, s); };
        }
    }
    var watch = Environment.GetEnvironmentVariable("WATCH");
    var tt = Environment.GetEnvironmentVariable("TRACETICK");
    if (watch == null && tt == null) return;
    var who = Environment.GetEnvironmentVariable("TRACEWHO");
    uint wa = watch == null ? 0x80000000 : watch.StartsWith("g") ? vm.GlobalAddr(int.Parse(watch.Substring(1)))
        : watch.StartsWith("w") ? vm.AddrOfWadOffset(Convert.ToInt32(watch.Substring(1), 16))   // w<hexWadOffset>: a block's pcrel word (round 11)
        : watch.StartsWith("L") || watch.StartsWith("S") ? 0x80000000u   // L<n> / S<strat>:<n>: resolved per op
        : Convert.ToUInt32(watch, 16);
    int cur = vm.Ram.S32(wa);
    long ttick = tt == null ? -1 : long.Parse(tt);
    void Check(uint s, uint pc, int op)
    {
        uint w = who == "cam" ? vm.ObjB : who != null ? Convert.ToUInt32(who, 16) : vm.ObjA;
        if (vm.Tick == ttick && s == w) Console.WriteLine($"  T {vm.WadOffsetOfAddr(pc):X} op{op:X} a{(int)vm.Ram.U32(pc) >> 16} -> top {vm.Peek(s)}");
        if (watch != null && watch.StartsWith("L") && vm.ObjA != 0) wa = vm.Ram.U32(vm.ObjA + 8) + uint.Parse(watch.Substring(1)) * 4;
        if (watch != null && watch.StartsWith("S")) { var sw = watch.Substring(1).Split(':'); uint so = Convert.ToUInt32(sw[0], 16); if (vm.Ram.U32(so + 8) != 0) wa = vm.Ram.U32(so + 8) + uint.Parse(sw[1]) * 4; }   // S<strat hex>:<n>: that strat's local n
        int nv = vm.Ram.S32(wa);
        if (nv != cur) { Console.WriteLine($"  WATCH t{vm.Tick} {cur}->{nv} strat {s:X} pc {vm.WadOffsetOfAddr(pc):X} op {op:X}"); cur = nv; }
    }
    for (int o = 0; o < vm.Base.Length; o++) { var h = vm.Base[o]; if (h == null) continue; int oo = o; vm.Base[o] = (v, s, a) => { uint pc = v.Ram.U32(s) - 4; h(v, s, a); Check(s, pc, oo); }; }
    for (int o = 0; o < vm.Ext.Length; o++) { var h = vm.Ext[o]; if (h == null) continue; int oo = o + 0x45; vm.Ext[o] = (v, s) => { uint pc = v.Ram.U32(s) - 4; h(v, s); Check(s, pc, oo); }; }
}

void TraceRun(StratVm vm, uint s)
{
    vm.Ram.W32(s + 0x9C, vm.Ram.U32(s + 0x9C) & ~2u);
    Console.WriteLine($"trace strat {s:X} wait {vm.Ram.S16(s + 0xAC)} flags {vm.Ram.U32(s + 0x9C):X}");
    int n = 0;
    var seenPcs = new List<string>();
    do
    {
        uint pc = vm.Ram.U32(s);
        uint w = vm.Ram.U32(pc);
        int sp = (int)(vm.Ram.U32(s + 4));
        seenPcs.Add($"{vm.WadOffsetOfAddr(pc):X} op{w & 0xFFFF:X} a{(int)w >> 16} top {vm.Ram.S32((uint)sp - 4)}");
        vm.Step(s);
    } while ((vm.Ram.U32(s + 0x9C) & 0x12) == 0 && ++n < 3000);
    foreach (var l in seenPcs.Take(400)) Console.WriteLine("  " + l);
    Console.WriteLine($"  ... {seenPcs.Count} steps, end flags {vm.Ram.U32(s + 0x9C):X}");
}

// env SPAWNLOG=1 (goto): each new / ended strat with its block, and changes of the spell-target globals 59/63
// and the player's state local 12
string BlockName(StratVm vm, uint s)
{
    int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
    foreach (var (o, w) in vm.Level.Strats)
        if (pc >= o && pc < o + w * 4) { var str = StratDisassembler.BlockStrings(vm.Level.D, o, w); return $"{o:X} {(str.Count > 0 ? str[0] : "")}"; }
    return "?";
}
void SpawnLog(StratVm vm, int f)
{
    var now = new HashSet<uint>(vm.LiveStrats());
    foreach (var s in now) if (!_seenStrats.Contains(s)) Console.WriteLine($"  f{f} + {s:X} {BlockName(vm, s)} pos {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)}");
    foreach (var s in _seenStrats) if (!now.Contains(s)) Console.WriteLine($"  f{f} - {s:X}");
    _seenStrats.Clear(); _seenStrats.UnionWith(now);
    uint p = vm.ObjA;
    string st = $"g59 {vm.Global(59):X} g63 {vm.Global(63):X} g61 {vm.Global(61):X} g87 {vm.Global(87):X} st {(p == 0 ? 0 : vm.Ram.S32(vm.Ram.U32(p + 8) + 12 * 4)):X}";
    if (st != _lastSt)
    {
        uint e0 = p == 0 ? 0 : vm.Ram.U32(p + 0xE0);
        Console.WriteLine($"  f{f} {st} player {(p == 0 ? "" : $"{vm.Ram.S32(p + 0x34)},{vm.Ram.S32(p + 0x38)},{vm.Ram.S32(p + 0x3C)}")} e0 {(e0 == 0 ? "-" : $"{e0:X} {BlockName(vm, e0)} {vm.Ram.S32(e0 + 0x34)},{vm.Ram.S32(e0 + 0x38)},{vm.Ram.S32(e0 + 0x3C)}")}");
        _lastSt = st;
    }
}

string Glyphs(StratVm vm) => new string(vm.Text.Draws.Take(400).Select(d => d.Code >= 96 ? (char)(d.Code + 1) : (char)d.Code).ToArray());
void Report(StratVm vm, int f)
{
    PsxPad.CameraView(vm, out int ex, out int ey, out int ez, out int pitch, out int yaw);
    uint p = vm.ObjA, c = vm.ObjB;
    string pl = p == 0 ? "none" : $"{vm.Ram.S32(p + 0x34)},{vm.Ram.S32(p + 0x38)},{vm.Ram.S32(p + 0x3C)}";
    string cs = c == 0 ? "none" : $"{vm.Ram.S32(c + 0x34)},{vm.Ram.S32(c + 0x38)},{vm.Ram.S32(c + 0x3C)}";
    Console.WriteLine($"f{f} eye {ex},{ey},{ez} pitch {pitch} yaw {yaw} camStrat {cs} player {pl} text {vm.Text.Draws.Count} lives {vm.Ram.S32(0x80082980) >> 12} missing {string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}{(vm.Text.Draws.Count > 0 ? (Environment.GetEnvironmentVariable("CODES") != null ? " glyphs " + string.Join(" ", vm.Text.Draws.Take(40).Select(d => $"{d.Code}@{d.X},{d.Y}")) : " text '" + Glyphs(vm) + "'") : "")}{(Environment.GetEnvironmentVariable("GLOBALS") is string gl ? " g " + string.Join(" ", gl.Split(',').Select(n => $"{n}={vm.Global(int.Parse(n)):X}")) : "")}{(Environment.GetEnvironmentVariable("PLOC") is string pls && p != 0 ? " ploc " + string.Join(" ", pls.Split(',').Select(n => $"{n}={vm.Ram.S32(vm.Ram.U32(p + 8) + uint.Parse(n) * 4):X}")) : "")}{(Environment.GetEnvironmentVariable("FLAGS") is string fl ? " flags " + string.Join(" ", fl.Split(',').Select(n => $"{n}={GameOps.BitFlag(vm, int.Parse(n))}")) : "")}");
    if (p != 0) { uint an = vm.Ram.U32(p + 0x138); Console.WriteLine($"   playerPC {vm.WadOffsetOfAddr(vm.Ram.U32(p)):X} flags {vm.Ram.U32(p + 0x9C):X} wait {vm.Ram.U16(p + 0xAC)}  camPC {(c == 0 ? 0 : vm.WadOffsetOfAddr(vm.Ram.U32(c))):X} anim {(an == 0 ? 0 : vm.WadOffsetOfAddr(an)):X} frame {vm.Ram.S32(p + 0x13C)}/{(an == 0 ? 0 : vm.Ram.S32(an + 8))} speed {vm.Ram.S16(p + 0x140)} frac {vm.Ram.U16(p + 0x142)}"); }
}

sealed class SndRec : IPsxSoundOut
{
    public StratVm Vm;
    readonly Dictionary<int, (long t0, PsxSoundRef r, int pitch, int updates, int lastL, int lastR, int signFlips, int bigSteps)> _on = new();
    readonly List<string> _lines = new();
    public void Start(int voice, PsxSoundRef r, int vol, int pitch, int left, int right)
    {
        if (_on.ContainsKey(voice)) End(voice, "restarted");
        _on[voice] = (Vm.Tick, r, pitch, 0, left, right, 0, 0);
        _lines.Add($"t{Vm.Tick} start v{voice} {r} vol {vol} pitch {pitch} L {left} R {right}");
    }
    public void Stop(int voice) => End(voice, "stop");
    void End(int voice, string how)
    {
        if (!_on.TryGetValue(voice, out var e)) return;
        _on.Remove(voice);
        var pcm = Vm.Sound.Pcm(e.r, out int rate, out bool loops);
        double secs = rate > 0 ? pcm.Length / (double)rate * 4096.0 / Math.Max(1, e.pitch) : 0;
        _lines.Add($"t{Vm.Tick} {how} v{voice} {e.r} after {Vm.Tick - e.t0} ticks ({(Vm.Tick - e.t0) / 25.0:F2}s) sample {secs:F2}s rate {rate}{(loops ? " loop" : "")} updates {e.updates} signflips {e.signFlips} gainsteps>32 {e.bigSteps}");
    }
    public void Update(int voice, int vol, int pitch, int left, int right)
    {
        if (!_on.TryGetValue(voice, out var e)) return;
        int flips = e.signFlips + ((Math.Sign(left) * Math.Sign(e.lastL) < 0 || Math.Sign(right) * Math.Sign(e.lastR) < 0) ? 1 : 0);
        int big = e.bigSteps + ((Math.Abs(left - e.lastL) > 32 || Math.Abs(right - e.lastR) > 32) ? 1 : 0);
        _on[voice] = (e.t0, e.r, pitch, e.updates + 1, left, right, flips, big);
    }
    public void Dump() { foreach (var v in _on.Keys.ToList()) End(v, "still on"); foreach (var l in _lines) Console.WriteLine(l); }
}

/// <summary>P1.3 round 6: offline mixer of the VM's voices (PsxAudio's model without Unity), for the P4 check.</summary>
sealed class SndMix : IPsxSoundOut
{
    public StratVm Vm;
    sealed class V { public short[] Pcm; public int Ch, LoopStart; public bool Loops; public double Pos, Step; public Psx.Formats.Audio.SpuAdsr Env; public float L, R; public long T0; public PsxSoundRef Ref; }
    readonly Dictionary<int, V> _on = new();
    readonly List<V> _rel = new();
    readonly List<short> _out = new();
    readonly Dictionary<string, int> _starts = new();
    readonly Dictionary<string, double> _energy = new();
    int _cutoffs, _maxVoices;
    double _envAcc;

    public void Start(int voice, PsxSoundRef r, int vol, int pitch, int left, int right)
    {
        if (_on.TryGetValue(voice, out var old)) { if (old.Env.Level > 1000 && old.Env.State != Psx.Formats.Audio.SpuAdsr.Phase.Off) _cutoffs++; _on.Remove(voice); }
        var pcm = Vm.Sound.Pcm(r, out int rate, out bool loops, out int loopStart);
        if (pcm.Length == 0 || rate <= 0) return;
        var (a1, a2) = Vm.Sound.Adsr(r);
        var v = new V { Pcm = pcm, Ch = Vm.Sound.Channels(r), Loops = loops, LoopStart = loopStart, Env = new Psx.Formats.Audio.SpuAdsr(a1, a2), T0 = Vm.Tick, Ref = r };
        v.Step = Math.Clamp(rate, 1000, 96000) * Math.Clamp(pitch / 4096.0, 0.05, 3.0) / 44100.0;
        (v.L, v.R) = PsxSound.ChannelGains(vol, left, right);
        _on[voice] = v;
        string k = r.ToString(); _starts[k] = _starts.GetValueOrDefault(k) + 1;
    }
    public void Stop(int voice) { if (_on.TryGetValue(voice, out var v)) { v.Env.KeyOff(); _rel.Add(v); _on.Remove(voice); } }
    public void Update(int voice, int vol, int pitch, int left, int right)
    {
        if (!_on.TryGetValue(voice, out var v)) return;
        (v.L, v.R) = PsxSound.ChannelGains(vol, left, right);
    }
    public void Render(int n)
    {
        var all = _on.Values.Concat(_rel).ToList();
        _maxVoices = Math.Max(_maxVoices, all.Count);
        var l = new float[n]; var r = new float[n];
        foreach (var v in all)
        {
            int frames = v.Pcm.Length / v.Ch;
            double acc = _envAcc;
            for (int i = 0; i < n; i++)
            {
                acc += 1; while (acc >= 1) { v.Env.Tick(); acc -= 1; }   // 44.1 kHz envelope ticks
                int fi = (int)v.Pos;
                if (fi >= frames) { if (!v.Loops) break; v.Pos = v.LoopStart + (v.Pos - frames); fi = (int)v.Pos; if (fi >= frames) break; }
                float e = v.Env.Level / 32767f;
                float sl = v.Pcm[fi * v.Ch] / 32768f, sr = v.Pcm[fi * v.Ch + (v.Ch > 1 ? 1 : 0)] / 32768f;
                l[i] += sl * e * v.L; r[i] += sr * e * v.R;
                string ek = v.Ref.ToString(); _energy[ek] = _energy.GetValueOrDefault(ek) + (sl * e * v.L) * (sl * e * v.L) + (sr * e * v.R) * (sr * e * v.R);
                v.Pos += v.Step;
            }
        }
        _rel.RemoveAll(v => v.Env.State == Psx.Formats.Audio.SpuAdsr.Phase.Off || (int)v.Pos >= v.Pcm.Length / v.Ch && !v.Loops);
        for (int i = 0; i < n; i++) { _out.Add((short)Math.Clamp((int)(l[i] * 32767), -32768, 32767)); _out.Add((short)Math.Clamp((int)(r[i] * 32767), -32768, 32767)); }
    }
    public void Save(string path)
    {
        using (var w = new BinaryWriter(File.Create(path)))
        {
            int bytes = _out.Count * 2;
            w.Write("RIFF"u8.ToArray()); w.Write(36 + bytes); w.Write("WAVEfmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)2);
            w.Write(44100); w.Write(44100 * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8.ToArray()); w.Write(bytes);
            foreach (var x in _out) w.Write(x);
        }
        Console.WriteLine($"wrote {path}: {_out.Count / 2 / 44100.0:F1}s, max concurrent voices {_maxVoices}, audible cut-offs (a voice restarted while above -30 dB) {_cutoffs}");
        foreach (var kv in _starts.OrderByDescending(k => k.Value).Take(8)) Console.WriteLine($"  starts {kv.Key}: {kv.Value}");
        double tot = _out.Count / 2.0;
        foreach (var kv in _energy.OrderByDescending(k => k.Value).Take(8)) Console.WriteLine($"  rms {kv.Key}: {Math.Sqrt(kv.Value / tot):F3} (starts {_starts.GetValueOrDefault(kv.Key)})");
    }
}
