using System;
using System.Collections.Generic;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 p1hp2, test/automation tools like <see cref="PsxAutopilot"/>): small players for HP2 PS1
    /// minigames, used by the headless story tests and <c>psxvm story</c>. Each finds its strat block by a block string.
    /// </summary>
    public static class PsxHp2Bots
    {
        /// <summary>The WAD offset and word count of the first strat block whose strings contain <paramref name="name"/>.</summary>
        public static (int off, int words) Block(StratVm vm, string name)
        {
            foreach (var (o, w) in vm.Level.Strats)
                if (StratDisassembler.BlockStrings(vm.Level.D, o, w).Contains(name)) return (o, w);
            return (-1, 0);
        }

        /// <summary>The WAD offset of the strat block holding the PC of strat <paramref name="s"/>, or -1.</summary>
        public static int BlockOf(StratVm vm, uint s)
        {
            if (s == 0) return -1;
            int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
            foreach (var (o, w) in vm.Level.Strats) if (pc >= o && pc < o + w * 4) return o;
            return -1;
        }

        /// <summary>The live strats whose PC lies in [from, to) (WAD offsets).</summary>
        public static IEnumerable<uint> StratsAt(StratVm vm, int from, int to)
        {
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc >= from && pc < to) yield return s;
            }
        }
    }

    /// <summary>
    /// Not the original (P1.3 p1hp2): a level played from a list of steps, for the story tests and <c>psxvm story</c>.
    /// Steps run in order:
    /// <list type="bullet">
    /// <item>"x,z[,options]": a waypoint (<see cref="PsxAutopilot"/>; consecutive waypoints form one route);</item>
    /// <item>"@text": wait until a drawn text containing <c>text</c> (glyphs without spaces) has appeared since the step
    /// started;</item>
    /// <item>"!wait,n": idle n frames;</item>
    /// <item>"!pipes": <see cref="PsxPipeBot"/> until the chest has come and gone;</item>
    /// <item>"!lev,Block,x,z": <see cref="PsxLevitator"/> until the object has been on (x, z) for 40 frames;</item>
    /// <item>"!lev2,Block,x|*,z[,n]": <see cref="PsxLevitator2"/> until at most n (default 0) objects of the block are off the target;</item>
    /// <item>"!gnome[,yaw]": <see cref="PsxGnomeBot"/> to the end of the level;</item>
    /// <item>"!duel[,hold]": charged jinxes to the end of the level, the closing question answered "Back";</item>
    /// <item>"!jinx,n[,hold]": n charged jinxes at the auto target (R1 first);</item>
    /// <item>"!jinxat,x,z[,hold]": turn to (x, z) and cast one charged jinx;</item>
    /// <item>"!chase,Block,n": n frames walking at the nearest strat of the block;</item>
    /// <item>"!slide,Block[,cross|no[,drop]]": the Floo slide along the block's strats ordered by height, aimed at the
    /// first one more than drop (default 600) below Harry;</item>
    /// <item>"!guard,Block,dist,n[,x,z]": n frames of charged jinxes at any strat of the block that comes within dist
    /// (with x,z: walking straight there between the jinxes, done on arrival);</item>
    /// <item>"!lesson":<see cref="PsxLessonBot"/> until Harry has left the lesson spot;</item>
    /// <item>"!follow,Block[,nocross]": steer towards the nearest strat of the block ahead of Harry's motion (the Floo
    /// slide's bean trail; open: it does not yet keep Harry on the slide).</item>
    /// </list>
    /// While text is drawn and the step is not a bot, Cross is tapped (2 frames in 12) to page dialogue.
    /// </summary>
    public sealed class PsxScript
    {
        readonly List<string> _steps = new();
        int _i, _frame, _since;
        PsxAutopilot _ap;
        PsxPipeBot _pipes; bool _chestSeen;
        PsxLevitator _lev; int _arrivedAt = -1;
        PsxLevitator2 _lev2;
        PsxLessonBot _lesson; int _lx, _lz;
        (int off, int words)? _followBlock; int _fx, _fz;
        PsxGnomeBot _gnome; int _lastThrow = -100, _gnomeBlock = -1, _fieldYaw;
        public Action<string> Log;
        public int Step => _i;
        public bool Done => _i >= _steps.Count;
        public string Seen = "";

        public PsxScript(IEnumerable<string> steps) => _steps.AddRange(steps);

        public static string Glyphs(StratVm vm)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var d in vm.Text.Draws) sb.Append(d.Code >= 96 ? (char)(d.Code + 1) : (char)d.Code);
            return sb.ToString();
        }

        void Advance(StratVm vm, string why) { Log?.Invoke($"t{vm.Tick} step {_i} done ({why}): {_steps[_i]}"); _i++; _since = 0; _ap = null; _lev = null; _pipes = null; }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            _frame++; _since++;
            string g = Glyphs(vm);
            if (g.Length > 0 && !Seen.EndsWith(g)) Seen += "|" + g;
            // dialogue to page; the HUD prompts ("<UseDoor", "<TalkTo", ">Levitate[Drop": button glyphs first) are not
            bool text = g.Length > 0 && g[0] != '<' && g[0] != '>' && g[0] != '[';
            while (!Done)
            {
                string st = _steps[_i];
                if (st.StartsWith("@"))
                {
                    if (_since == 1) _seenMark = Seen.Length - (text ? g.Length + 1 : 0);
                    if (Seen.IndexOf(st.Substring(1), Math.Max(0, _seenMark), StringComparison.Ordinal) >= 0) { Advance(vm, "text"); continue; }
                    break;
                }
                if (st.StartsWith("!wait,"))
                {
                    if (_since > int.Parse(st.Substring(6))) { Advance(vm, "waited"); continue; }
                    break;
                }
                if (st == "!pipes")
                {
                    _pipes ??= new PsxPipeBot(vm);
                    bool chest = _pipes.Chest(vm) != 0;
                    if (chest) { _chestSeen = true; _pipes.Next(vm, out pad, out lx, out ly); if (text && _frame % 12 < 2) pad |= PadBit.Cross; return; }
                    if (_chestSeen) { Advance(vm, "chest gone"); continue; }
                    break;
                }
                if (st.StartsWith("!gnome"))
                {
                    // the gnome throw runs to the end of the level; the score HUD ("HiScoreTotal") is always drawn
                    if (_gnome == null) { _gnome = new PsxGnomeBot { Log = Log }; if (st.Length > 7) _gnome.ThrowYaw = Convert.ToInt32(st.Substring(7), 16); }
                    _gnome.Next(vm, out pad, out lx, out ly);
                    // at the fence the player spins (state local 38 = 4, block +0x324C) and the prompt "Press [ button to
                    // throw!" blinks: Triangle (var 0x41 &amp; 0x1000 at +0x321C) throws
                    // the throw (+0x14A8) turns Harry to the spin angle, a block static at +0x450 (read as 20.12, 0x1000 a turn):
                    // throw when it faces the field (Harry's start yaw)
                    if (_gnomeBlock < 0) { _gnomeBlock = PsxHp2Bots.BlockOf(vm, vm.ObjA); if (vm.ObjA != 0) _fieldYaw = st.Length > 7 ? Convert.ToInt32(st.Substring(7), 16) : (vm.Ram.S32(vm.ObjA + 0x28) >> 12) & 0xFFF; }
                    int spin = _gnomeBlock < 0 ? 0 : (vm.Ram.S32(vm.AddrOfWadOffset(_gnomeBlock + 0x450)) >> 12) & 0xFFF;
                    int offYaw = ((spin - _fieldYaw + 0x800) & 0xFFF) - 0x800;
                    if (_gnome.Debug && g.Contains("Press[")) Log?.Invoke($"t{vm.Tick} spin {spin:X} off {offYaw}");
                    if (g.Contains("Press[") && _since - _lastThrow > 30 && Math.Abs(offYaw) < 0x80) { pad = PadBit.Triangle; _lastThrow = _since; _gnome.Throws++; Log?.Invoke($"t{vm.Tick} throw at spin {spin:X} speed {vm.Ram.S32(vm.AddrOfWadOffset(_gnomeBlock + 0x44C)) >> 12}"); }
                    if (g.Replace("HiScoreTotal", "").Length > 12 && !g.Contains("Tap") && _frame % 12 < 2) pad |= PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!follow,"))
                {
                    // "!follow,Block": steer towards the nearest live strat of the block that lies ahead of Harry's motion
                    // (within 8000 in height), e.g. the bean trails that mark the Floo slide; Cross held (slide faster)
                    var fa = st.Split(',');
                    _followBlock ??= PsxHp2Bots.Block(vm, fa[1]);
                    uint pl = vm.ObjA;
                    if (pl == 0) break;
                    int px = vm.Ram.S32(pl + 0x34), py = vm.Ram.S32(pl + 0x38), pz = vm.Ram.S32(pl + 0x3C);
                    int vx = px - _fx, vz = pz - _fz; _fx = px; _fz = pz;
                    if (Math.Abs(vx) + Math.Abs(vz) > 4000) { vx = vz = 0; }   // a restart
                    long best = long.MaxValue; int tx = 0, tz = 0;
                    foreach (var s in PsxHp2Bots.StratsAt(vm, _followBlock.Value.off, _followBlock.Value.off + _followBlock.Value.words * 4))
                    {
                        int bx = vm.Ram.S32(s + 0x34) - px, by = vm.Ram.S32(s + 0x38) - py, bz = vm.Ram.S32(s + 0x3C) - pz;
                        bool moving = Math.Abs(vx) + Math.Abs(vz) > 40;   // standing still (a corner): any bean
                        double dot = (double)bx * vx + (double)bz * vz, len = Math.Sqrt((double)bx * bx + (double)bz * bz) * Math.Sqrt((double)vx * vx + (double)vz * vz);
                        if (Math.Abs(by) > 8000 || (moving && dot <= -0.25 * len)) continue;   // ahead: within about 105 degrees of the motion
                        long d = (long)bx * bx + (long)bz * bz;
                        if (d < best) { best = d; tx = bx; tz = bz; }
                    }
                    if (best == long.MaxValue) { tx = vx; tz = vz; }
                    if (tx != 0 || tz != 0)
                    {
                        int ang = ObjOps.Ratan2(vm, tx, tz) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                    }
                    pad = fa.Length > 2 && fa[2] == "nocross" ? 0 : PadBit.Cross;
                    return;
                }
                if (st == "!lesson")
                {
                    // the lesson button game (PsxLessonBot) until Harry has left the lesson spot (moved more than 5000)
                    _lesson ??= new PsxLessonBot(vm) { Log = Log };
                    uint pl = vm.ObjA;
                    if (pl != 0 && _since == 400) { _lx = vm.Ram.S32(pl + 0x34); _lz = vm.Ram.S32(pl + 0x3C); }
                    if (_since > 400 && pl != 0 && Math.Abs(vm.Ram.S32(pl + 0x34) - _lx) + Math.Abs(vm.Ram.S32(pl + 0x3C) - _lz) > 5000) { _lesson = null; Advance(vm, "lesson over"); continue; }
                    _lesson.Next(vm, out pad, out lx, out ly);
                    return;
                }
                if (st.StartsWith("!jinx,"))
                {
                    // "!jinx,n[,hold]": n charged Knockback Jinxes at the auto target (Cross held hold frames, default 40,
                    // then 20 frames released), R1 tapped before each to target
                    var a = st.Split(',');
                    int n = int.Parse(a[1]), hold = a.Length > 2 ? int.Parse(a[2]) : 40, cyc = hold + 24;
                    if (_since > n * cyc) { Advance(vm, "jinxed"); continue; }
                    int c = (_since - 1) % cyc;
                    pad = c < 2 ? PadBit.R1 : c >= 4 && c < 4 + hold ? PadBit.Cross : 0;
                    return;
                }
                if (st.StartsWith("!car"))
                {
                    // the flying car (HP2 T1L1M003..): PsxCarBot to the end of the level; dialogue paged meanwhile
                    _car ??= new PsxCarBot(vm) { Log = Log, Debug = st == "!car,debug" };
                    _car.Next(vm, out pad, out lx, out ly);
                    if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!stick,"))
                {
                    // "!stick,lx,ly,n[,padhex]" (p1hp2c): hold the stick (and pad bits) for n frames
                    var a = st.Split(',');
                    if (_since > int.Parse(a[3])) { Advance(vm, "held"); continue; }
                    lx = int.Parse(a[1]); ly = int.Parse(a[2]);
                    if (a.Length > 4) pad = Convert.ToUInt32(a[4], 16);
                    return;
                }
                if (st.StartsWith("!slide,"))
                {
                    // "!slide,Block[,cross]" (p1hp2c): the Floo slide. The block's strats (the bean trail) taken once, ordered
                    // by height (the chute only descends) form the path; Harry is steered at the first point clearly
                    // below him (the slide's heading is the stick's direction, Floo player +0x41C). Ends with the level.
                    var a = st.Split(',');
                    uint pl = vm.ObjA; if (pl == 0) return;
                    if (_slide == null)
                    {
                        var sb = PsxHp2Bots.Block(vm, a[1]);
                        _slide = new List<(int x, int y, int z)>();
                        foreach (var s in PsxHp2Bots.StratsAt(vm, sb.off, sb.off + sb.words * 4)) _slide.Add((vm.Ram.S32(s + 0x34), vm.Ram.S32(s + 0x38), vm.Ram.S32(s + 0x3C)));
                        // a[5]: extra aim points "x:y:z;x:y:z" (corner hints)
                        if (a.Length > 5 && a[5] != "-") foreach (var q in a[5].Split(';')) { var c = q.Split(':'); _slide.Add((int.Parse(c[0]), int.Parse(c[1]), int.Parse(c[2]))); }
                        _slide.Sort((p, q) => q.y.CompareTo(p.y));
                    }
                    int px = vm.Ram.S32(pl + 0x34), py = vm.Ram.S32(pl + 0x38), pz = vm.Ram.S32(pl + 0x3C);
                    int k = 0;
                    if (a.Length > 3 && a[3].StartsWith("P"))
                    {
                        // "P<look>[:<gain>]" (p1hp2d, with the ground slope on): pure pursuit of the point <look> on along
                        // the bean path from the nearest path point, with the drift counter-steered: the stick heading is
                        // the wanted heading plus gain x (wanted - the heading of Harry's actual motion), so the downhill
                        // push and the velocity lag (Floo player +0xB60: the velocity approaches the stick heading by 14 a
                        // frame) are answered before he leaves the chute
                        var pa = a[3].Substring(1).Split(':');
                        int look = int.Parse(pa[0]); double gain = pa.Length > 1 ? double.Parse(pa[1], System.Globalization.CultureInfo.InvariantCulture) : 1.0;
                        var (cx, cz) = PathAhead(px, py, pz, look);
                        int vx = px - _fx, vz = pz - _fz; _fx = px; _fz = pz;
                        int want = ObjOps.Ratan2(vm, (int)cx - px, (int)cz - pz);
                        int head = want;
                        if (Math.Abs(vx) + Math.Abs(vz) > 60 && Math.Abs(vx) + Math.Abs(vz) < 4000)
                        {
                            int mv = ObjOps.Ratan2(vm, vx, vz);
                            int err = ((want - mv + 0x800) & 0xFFF) - 0x800;
                            head = want + (int)Math.Clamp(gain * err, -0x300, 0x300);
                        }
                        int ang = head - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                        if (a.Length > 2 && a[2] == "cross") pad = PadBit.Cross;
                        if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                        return;
                    }
                    if (a.Length > 3 && a[3].StartsWith("L"))
                    {
                        // "L<n>": pure pursuit: the nearest path segment (in plan, among those within 4000 of Harry's
                        // height), then n units on along the path
                        int look = int.Parse(a[3].Substring(1)), si = -1; double sd = double.MaxValue, st0 = 0;
                        for (int i = 0; i + 1 < _slide.Count; i++)
                        {
                            var p0 = _slide[i]; var p1 = _slide[i + 1];
                            if (py > p0.y + 4000 || py < p1.y - 4000) continue;
                            double ex = p1.x - p0.x, ez = p1.z - p0.z, ll = ex * ex + ez * ez;
                            double tt = ll < 1 ? 0 : Math.Clamp(((px - p0.x) * ex + (pz - p0.z) * ez) / ll, 0, 1);
                            double qx = p0.x + ex * tt - px, qz = p0.z + ez * tt - pz, dd = qx * qx + qz * qz;
                            if (dd < sd) { sd = dd; si = i; st0 = tt; }
                        }
                        if (si >= 0)
                        {
                            double rem = look, cx = _slide[si].x + (_slide[si + 1].x - _slide[si].x) * st0, cz = _slide[si].z + (_slide[si + 1].z - _slide[si].z) * st0;
                            int j = si + 1;
                            while (j < _slide.Count)
                            {
                                double ex = _slide[j].x - cx, ez = _slide[j].z - cz, l = Math.Sqrt(ex * ex + ez * ez);
                                if (l >= rem) { cx += ex * rem / l; cz += ez * rem / l; break; }
                                rem -= l; cx = _slide[j].x; cz = _slide[j].z; j++;
                            }
                            int ang = ObjOps.Ratan2(vm, (int)cx - px, (int)cz - pz) - vm.Ram.S16(0x8007898E);
                            lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                        }
                        if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                        return;
                    }
                    // a[6..]: region rules "x0:z0:x1:z1:yawhex": inside the box (and below the first rule's... any height) steer
                    // at that world yaw (0 = +z, 400 = +x) instead
                    for (int ri = 6; ri < a.Length; ri++)
                    {
                        var q = a[ri].Split(':');
                        if (px >= int.Parse(q[0]) && pz >= int.Parse(q[1]) && px <= int.Parse(q[2]) && pz <= int.Parse(q[3]))
                        {
                            int ang = Convert.ToInt32(q[4], 16) - vm.Ram.S16(0x8007898E);
                            lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                            if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                            return;
                        }
                    }
                    int drop = a.Length > 3 ? int.Parse(a[3]) : 600;
                    while (k < _slide.Count && _slide[k].y > py - drop) k++;
                    // within the corner radius of the aim point: aim at the next one already (turn in early)
                    int corner = a.Length > 4 ? int.Parse(a[4]) : 0;
                    while (corner > 0 && k + 1 < _slide.Count && Math.Abs(_slide[k].x - px) + Math.Abs(_slide[k].z - pz) < corner) k++;
                    if (k < _slide.Count)
                    {
                        var t = _slide[k];
                        int ang = ObjOps.Ratan2(vm, t.x - px, t.z - pz) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                    }
                    if (a.Length > 2 && a[2] == "cross") pad = PadBit.Cross;
                    if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!dodge,"))
                {
                    // "!dodge,sx,sz,tx,tz,Block1;Block2..[,danger]" (p1hp2d, the Whomping Willow): to the end of the level.
                    // Whenever a contact sphere (StratVm.Sphere) of a strat of the listed blocks (branches, shockwaves) is
                    // within danger (default 2500) of Harry in plan and below 5000 in height, run straight away from it;
                    // otherwise walk back to (sx, sz) and there cast quick aimed jinxes at (tx, tz) (turn 6 frames, R1,
                    // Cross 20 frames). Dialogue is paged meanwhile.
                    var a = st.Split(',');
                    uint pl = vm.ObjA; if (pl == 0) return;
                    int sx = int.Parse(a[1]), sz = int.Parse(a[2]), tx = int.Parse(a[3]), tz = int.Parse(a[4]);
                    int danger = a.Length > 6 ? int.Parse(a[6]) : 2500;
                    int px = vm.Ram.S32(pl + 0x34), py = vm.Ram.S32(pl + 0x38), pz = vm.Ram.S32(pl + 0x3C);
                    _dodgeBlocks ??= new List<(int off, int words)>(Array.ConvertAll(a[5].Split(';'), n => PsxHp2Bots.Block(vm, n)));
                    double best = double.MaxValue; int ax = 0, az = 0;
                    foreach (var b in _dodgeBlocks)
                        foreach (var s in PsxHp2Bots.StratsAt(vm, b.off, b.off + b.words * 4))
                            for (int k = 0; k <= vm.Ram.U16(s + 0x116); k++)
                            {
                                var c = vm.Sphere(s, k);
                                if (c[1] - py > _dodgeHigh) continue;
                                double dx = px - c[0], dz = pz - c[2], d = Math.Sqrt(dx * dx + dz * dz) - c[3];
                                if (d < best) { best = d; ax = (int)dx; az = (int)dz; }
                            }
                    int ang;
                    if (best < danger) { _dodgeUntil = _frame + _dodgeFrames; _dodgeX = ax; _dodgeZ = az; }
                    if (Environment.GetEnvironmentVariable("DODGEDBG") != null && _frame % 5 == 0) Log?.Invoke($"t{vm.Tick} dodge best {best:F0} from {ax},{az} harry {px},{pz}");
                    if (_frame < _dodgeUntil)
                    {
                        ang = ObjOps.Ratan2(vm, _dodgeX, _dodgeZ) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                        _dodgeCyc = 0;
                    }
                    else if ((long)(sx - px) * (sx - px) + (long)(sz - pz) * (sz - pz) > 700L * 700 && _dodgeCyc == 0)
                    {
                        ang = ObjOps.Ratan2(vm, sx - px, sz - pz) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                    }
                    else
                    {
                        int c = _dodgeCyc++ % 40;
                        if (c < 6)
                        {
                            ang = ObjOps.Ratan2(vm, tx - px, tz - pz) - vm.Ram.S16(0x8007898E);
                            lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                        }
                        else if (c < 8) pad = PadBit.R1;
                        else if (c >= 10 && c < 30) pad = PadBit.Cross;
                        if (_dodgeCyc >= 40) _dodgeCyc = 0;
                    }
                    if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!chase,"))
                {
                    // "!chase,Block,n" (p1hp2c): n frames walking at the nearest live strat of the block (e.g. to pick up
                    // the Puffskein); dialogue paged meanwhile
                    var a = st.Split(',');
                    if (_since > int.Parse(a[2])) { Advance(vm, "chased"); continue; }
                    var cb = PsxHp2Bots.Block(vm, a[1]);
                    uint pl = vm.ObjA; if (pl == 0) return;
                    long best = long.MaxValue; int tx = 0, tz = 0;
                    foreach (var s in PsxHp2Bots.StratsAt(vm, cb.off, cb.off + cb.words * 4))
                    {
                        int dx = vm.Ram.S32(s + 0x34) - vm.Ram.S32(pl + 0x34), dz = vm.Ram.S32(s + 0x3C) - vm.Ram.S32(pl + 0x3C);
                        if ((long)dx * dx + (long)dz * dz < best) { best = (long)dx * dx + (long)dz * dz; tx = dx; tz = dz; }
                    }
                    if (best != long.MaxValue)
                    {
                        int ang = ObjOps.Ratan2(vm, tx, tz) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                    }
                    if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!jinxat,"))
                {
                    // "!jinxat,x,z[,hold]" (p1hp2c): turn to (x, z) (stick 6 frames), R1, one charged jinx (Cross held hold, default 40)
                    var a = st.Split(',');
                    int hold = a.Length > 3 ? int.Parse(a[3]) : 40, c = _since - 1;
                    if (c >= hold + 34) { Advance(vm, "jinxed"); continue; }
                    uint pl = vm.ObjA;
                    if (c < 6 && pl != 0)
                    {
                        int ang = ObjOps.Ratan2(vm, int.Parse(a[1]) - vm.Ram.S32(pl + 0x34), int.Parse(a[2]) - vm.Ram.S32(pl + 0x3C)) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                    }
                    else if (c < 8) pad = PadBit.R1;
                    else if (c >= 10 && c < 10 + hold) pad = PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!guard,"))
                {
                    // "!guard,Block,dist,n" (p1hp2c): for n frames, whenever a live strat of the block is within dist of
                    // Harry, turn to it and cast a charged Knockback Jinx at it (stick 6 frames, R1, Cross held 36)
                    var a = st.Split(',');
                    if (_since > int.Parse(a[3])) { _guardCyc = -1; Advance(vm, "guarded"); continue; }
                    var gb = PsxHp2Bots.Block(vm, a[1]);
                    uint pl = vm.ObjA; if (pl == 0) return;
                    int dist = int.Parse(a[2]); long best = (long)dist * dist; uint near = 0;
                    foreach (var s in PsxHp2Bots.StratsAt(vm, gb.off, gb.off + gb.words * 4))
                    {
                        long dx = vm.Ram.S32(s + 0x34) - vm.Ram.S32(pl + 0x34), dz = vm.Ram.S32(s + 0x3C) - vm.Ram.S32(pl + 0x3C);
                        if (dx * dx + dz * dz < best) { best = dx * dx + dz * dz; near = s; }
                    }
                    if (_guardCyc < 0 && near == 0)
                    {
                        // "!guard,Block,dist,n,x,z": walk straight to (x, z) meanwhile; done when there
                        if (a.Length > 5)
                        {
                            int tx = int.Parse(a[4]) - vm.Ram.S32(pl + 0x34), tz = int.Parse(a[5]) - vm.Ram.S32(pl + 0x3C);
                            if ((long)tx * tx + (long)tz * tz < 500L * 500) { Advance(vm, "guarded walk"); continue; }
                            int ang = ObjOps.Ratan2(vm, tx, tz) - vm.Ram.S16(0x8007898E);
                            lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                        }
                        return;
                    }
                    if (_guardCyc < 0) _guardCyc = 0;
                    int c = _guardCyc++;
                    if (c >= 64) { _guardCyc = -1; return; }
                    if (c < 6 && near != 0)
                    {
                        int ang = ObjOps.Ratan2(vm, vm.Ram.S32(near + 0x34) - vm.Ram.S32(pl + 0x34), vm.Ram.S32(near + 0x3C) - vm.Ram.S32(pl + 0x3C)) - vm.Ram.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(ang) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * 127 / 4096, 0, 255);
                    }
                    else if (c < 8) pad = PadBit.R1;
                    else if (c >= 10 && c < 46) pad = PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!duel"))
                {
                    // a wizard duel: the fully charged Knockback Jinx (Cross held, released) over and over; dialogue is paged
                    // with Cross; the closing "...again? >Select Game [Back" question box is answered "Back" (Right, then Square).
                    // Ends when the level changes (the caller stops).
                    int hold = st.Length > 6 ? int.Parse(st.Substring(6)) : 45;
                    if (g.Contains("again?")) { int q = _frame % 12; pad = q < 2 ? PadBit.Right : q >= 6 && q < 8 ? PadBit.Square : 0; return; }   // the question box (PsxTextSystem.Question): Right = "Back", Square answers
                    if (text && !g.Contains("Duel!") && !g.Contains("Round") && !g.Contains("GetReady")) { if (_frame % 12 < 2) pad = PadBit.Cross; return; }
                    if (_frame % (hold + 8) < hold) pad = PadBit.Cross;
                    return;
                }
                if (st.StartsWith("!lev2,"))
                {
                    var a = st.Split(',');
                    _lev2 ??= new PsxLevitator2(vm, a[1], a[2] == "*" ? int.MinValue : int.Parse(a[2]), int.Parse(a[3])) { Log = Log };
                    if (_lev2.Remaining(vm) <= (a.Length > 4 ? int.Parse(a[4]) : 0)) { _lev2 = null; Advance(vm, "levitated"); continue; }
                    if (!text) { _lev2.Next(vm, out pad, out lx, out ly); return; }
                    break;
                }
                if (st.StartsWith("!lev,"))
                {
                    var a = st.Split(',');
                    _lev ??= new PsxLevitator(a[1], int.Parse(a[2]), int.Parse(a[3])) { Log = Log };
                    if (_lev.Arrived && _arrivedAt < 0) _arrivedAt = _frame;
                    if (_arrivedAt >= 0 && _frame - _arrivedAt > 40) { _arrivedAt = -1; Advance(vm, "levitated"); continue; }
                    if (!text) { _lev.Next(vm, out pad, out lx, out ly); return; }
                    break;
                }
                // a waypoint run
                if (_ap == null)
                {
                    int j = _i;
                    var pts = new List<string>();
                    while (j < _steps.Count && !_steps[j].StartsWith("@") && !_steps[j].StartsWith("!")) pts.Add(_steps[j++]);
                    _ap = new PsxAutopilot(pts) { Log = Log };
                    _apFirst = _i;
                }
                _ap.Next(vm, out pad, out lx, out ly);
                while (_i < _apFirst + _ap.Reached) _i++;
                if (_ap.Done) { _ap = null; _since = 0; }
                if (text && _frame % 12 < 2) pad |= PadBit.Cross;
                return;
            }
            if (text && _frame % 12 < 2) pad |= PadBit.Cross;
        }
        int _seenMark, _apFirst, _guardCyc = -1, _dodgeUntil, _dodgeX, _dodgeZ, _dodgeCyc;
        List<(int off, int words)> _dodgeBlocks;
        int _dodgeHigh = int.Parse(Environment.GetEnvironmentVariable("DODGEHIGH") ?? "12000"), _dodgeFrames = int.Parse(Environment.GetEnvironmentVariable("DODGEFR") ?? "12");
        List<(int x, int y, int z)> _slide;

        /// <summary>The point <paramref name="look"/> on along the slide path (beans by height) from the path point nearest
        /// Harry in plan (segments within 4000 of his height).</summary>
        (double x, double z) PathAhead(int px, int py, int pz, int look)
        {
            int si = -1; double sd = double.MaxValue, st0 = 0;
            for (int i = 0; i + 1 < _slide.Count; i++)
            {
                var p0 = _slide[i]; var p1 = _slide[i + 1];
                if (py > p0.y + 4000 || py < p1.y - 4000) continue;
                double ex = p1.x - p0.x, ez = p1.z - p0.z, ll = ex * ex + ez * ez;
                double tt = ll < 1 ? 0 : Math.Clamp(((px - p0.x) * ex + (pz - p0.z) * ez) / ll, 0, 1);
                double qx = p0.x + ex * tt - px, qz = p0.z + ez * tt - pz, dd = qx * qx + qz * qz;
                if (dd < sd) { sd = dd; si = i; st0 = tt; }
            }
            if (si < 0) return (px, pz);
            double rem = look, cx = _slide[si].x + (_slide[si + 1].x - _slide[si].x) * st0, cz = _slide[si].z + (_slide[si + 1].z - _slide[si].z) * st0;
            for (int j = si + 1; j < _slide.Count; j++)
            {
                double ex = _slide[j].x - cx, ez = _slide[j].z - cz, l = Math.Sqrt(ex * ex + ez * ez);
                if (l >= rem) return (cx + ex * rem / l, cz + ez * rem / l);
                rem -= l; cx = _slide[j].x; cz = _slide[j].z;
            }
            return (cx, cz);
        }
        PsxCarBot _car;
    }

    /// <summary>
    /// Not the original (P1.3 p1hp2c): the HP2 flying car (T1L1M003..). The car (the player strat) flies a track; the stick
    /// moves it inside the track's tube: local 7 sideways (stick x, bounds locals 18/19) and local 8 up/down (stick y
    /// down = lower, bounds locals 20/21) (car strat +0x1C80..+0x1DE4). Each frame the bot looks ahead along the car's yaw:
    /// it aims at the nearest speed boost (FlyingCarSpeedBoost, event 0xC1F: the boost that keeps the car ahead of the
    /// train) and, when an obstacle (barriers, boulders, stoppers) is close ahead, at the tube spot farthest from it.
    /// </summary>
    public sealed class PsxCarBot
    {
        static readonly string[] Obstacles = { "FlyingCarHighBarrier", "FlyingCarLowBarrier", "FlyingCarSideBarrier", "FlyingCarBigBoulder", "FlyingCarStopper", "FlyingCarGroundLightsRight", "FlyingCarGroundLightsLeft", "FlyingCarHighLightsRight", "FlyingCarHighLightsLeft", "FlyingCarRoofLights" };
        readonly (int off, int words) _boost;
        readonly List<(int off, int words, double wx, double wy)> _obst = new();
        public int Look = 16000, Danger = 9000;
        public bool Debug; int _frame, _px, _py, _pz, _hearts = int.MaxValue;
        public Action<string> Log;

        public PsxCarBot(StratVm vm)
        {
            _boost = PsxHp2Bots.Block(vm, "FlyingCarSpeedBoost");
            foreach (var n in Obstacles) { var b = PsxHp2Bots.Block(vm, n); if (b.off >= 0) _obst.Add((b.off, b.words, 1, n.Contains("Lights") ? 0 : 1)); }   // the lights hurt over the whole height: only the sideways distance counts
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            var r = vm.Ram;
            uint car = vm.ObjA;
            if (car == 0) return;
            uint loc = r.U32(car + 8);
            int l7 = r.S32(loc + 7 * 4), l8 = r.S32(loc + 8 * 4);
            int lo7 = r.S32(loc + 18 * 4), hi7 = r.S32(loc + 19 * 4), lo8 = r.S32(loc + 20 * 4), hi8 = r.S32(loc + 21 * 4);
            if (hi7 <= lo7 && hi8 <= lo8) return;
            int a = (r.S32(car + 0x28) >> 12) & 0xFFF;
            double fx = vm.Sin(a) / 4096.0, fz = vm.Sin(a + 0x400) / 4096.0, rx = fz, rz = -fx;
            int px = r.S32(car + 0x34), py = r.S32(car + 0x38), pz = r.S32(car + 0x3C);
            // the track frame from the car's motion (the track climbs and dives): forward f, right (horizontal) and up
            double vx = px - _px, vy = py - _py, vz = pz - _pz, vl = Math.Sqrt(vx * vx + vy * vy + vz * vz), fy = 0;
            _px = px; _py = py; _pz = pz;
            if (vl > 40 && vl < 3000)
            {
                fx = vx / vl; fy = vy / vl; fz = vz / vl;
                double h = Math.Sqrt(fx * fx + fz * fz);
                if (h > 0.05) { rx = -fz / h; rz = fx / h; }
            }
            else { rx = -fz; rz = fx; }
            // right: the stick-right side (stick right with the car heading -x moved it to -z); up = right x f
            double ux = -rz * fy, uy = rz * fx - rx * fz, uz = rx * fy;
            (double along, double t7, double t8) Rel(uint s)
            {
                double dx = r.S32(s + 0x34) - px, dy = r.S32(s + 0x38) - py, dz = r.S32(s + 0x3C) - pz;
                return (dx * fx + dy * fy + dz * fz, l7 + dx * rx + dz * rz, l8 + dx * ux + dy * uy + dz * uz);
            }
            (double along, double t7, double t8) RelP(int wx, int wy, int wz)
            {
                double dx = wx - px, dy = wy - py, dz = wz - pz;
                return (dx * fx + dy * fy + dz * fz, l7 + dx * rx + dz * rz, l8 + dx * ux + dy * uy + dz * uz);
            }
            // the boost to aim at
            double b7 = 0, b8 = (lo8 + hi8) / 2.0, best = double.MaxValue;
            foreach (var s in PsxHp2Bots.StratsAt(vm, _boost.off, _boost.off + _boost.words * 4))
            {
                var (al, t7, t8) = Rel(s);
                if (al < 300 || al > Look || t7 < lo7 - 2500 || t7 > hi7 + 2500 || t8 < lo8 - 2500 || t8 > hi8 + 2500) continue;
                if (al < best) { best = al; b7 = t7; b8 = t8; }
            }
            // obstacles close ahead: the tube spot farthest from them (ties: nearest the boost aim). p1hp2d: an obstacle
            // is where its contact spheres are (StratVm.Sphere, !0x45600), not its origin: the tunnel lights' one sphere
            // (radius 409) sits 1433 to the side of the strat in its own frame (op 0xD3 offset, light block +0x1C4) at the
            // car's height (local 3 follows the car), so a light hurts at one tube side and the middle is the safe lane
            var obs = new List<(double t7, double t8, double wx, double wy)>();
            foreach (var b in _obst)
                foreach (var s in PsxHp2Bots.StratsAt(vm, b.off, b.off + b.words * 4))
                {
                    var (al0, _, _) = Rel(s);
                    if (al0 < -3000 || al0 > Danger + 3000) continue;
                    int n = r.U16(s + 0x116);
                    for (int k = 0; k <= n; k++)
                    {
                        var c = vm.Sphere(s, k);
                        var (al, t7, t8) = RelP(c[0], c[1], c[2]);
                        if (al > -500 - c[3] && al < Danger) obs.Add((t7, t8, b.wx, b.wy));
                    }
                }
            double g7 = b7, g8 = b8;
            if (obs.Count > 0)
            {
                double bestScore = double.MinValue;
                for (int i = 0; i <= 4; i++)
                    for (int j = 0; j <= 4; j++)
                    {
                        double c7 = lo7 + (hi7 - lo7) * i / 4.0, c8 = lo8 + (hi8 - lo8) * j / 4.0, m = double.MaxValue;
                        foreach (var o in obs) m = Math.Min(m, Math.Sqrt(o.wx * (c7 - o.t7) * (c7 - o.t7) + o.wy * (c8 - o.t8) * (c8 - o.t8)));
                        double score = Math.Min(m, 2500) - 0.05 * Math.Sqrt((c7 - b7) * (c7 - b7) + (c8 - b8) * (c8 - b8));
                        if (score > bestScore) { bestScore = score; g7 = c7; g8 = c8; }
                    }
            }
            g7 = Math.Clamp(g7, lo7, hi7); g8 = Math.Clamp(g8, lo8, hi8);
            lx = Math.Clamp(0x80 + (int)((g7 - l7) / 6), 0, 255);
            ly = Math.Clamp(0x80 - (int)((g8 - l8) / 6), 0, 255);
            int hearts = r.S32(0x80082980);
            if (Debug && hearts < _hearts)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var b in _obst)
                    foreach (var s in PsxHp2Bots.StratsAt(vm, b.off, b.off + b.words * 4))
                    {
                        var (al, t7, t8) = Rel(s);
                        if (al > -3000 && al < 3000) sb.Append($" [{PsxHp2Bots.BlockOf(vm, s):X} al {al:F0} at {t7:F0},{t8:F0}]");
                    }
                foreach (var s in vm.LiveStrats())
                {
                    if (s == car || s == r.U32(car + 0xD8)) continue;
                    double ex = r.S32(s + 0x34) - px, ey = r.S32(s + 0x38) - py, ez = r.S32(s + 0x3C) - pz;
                    if (ex * ex + ey * ey + ez * ez < 4000.0 * 4000) sb.Append($" <{s:X} {PsxHp2Bots.BlockOf(vm, s):X} {Rel(s)}>");
                }
                uint e0 = r.U32(car + 0xE0);
                Log?.Invoke($"t{vm.Tick} HIT hearts {hearts >> 12} car l7 {l7} l8 {l8} goal {g7:F0},{g8:F0} e0 {(e0 == 0 ? "-" : $"{PsxHp2Bots.BlockOf(vm, e0):X} {Rel(e0)}")}{sb}");
            }
            _hearts = hearts;
            if (Debug)
            {
                double nd = double.MaxValue; uint ns = 0;
                foreach (var s in PsxHp2Bots.StratsAt(vm, _boost.off, _boost.off + _boost.words * 4))
                {
                    double ex = r.S32(s + 0x34) - px, ey = r.S32(s + 0x38) - py, ez = r.S32(s + 0x3C) - pz, e = Math.Sqrt(ex * ex + ey * ey + ez * ez);
                    if (e < nd) { nd = e; ns = s; }
                }
                uint par = r.U32(car + 0xD8), nd1 = par == 0 ? 0 : r.U32(par + 0x1C);
                if (_frame % 20 == 19 && par != 0) Log?.Invoke($"   parent {r.S32(par + 0x34)},{r.S32(par + 0x38)},{r.S32(par + 0x3C)} pitch {(r.S32(par + 0x24) >> 12) & 0xFFF:X} yaw {(r.S32(par + 0x28) >> 12) & 0xFFF:X} node {(nd1 == 0 ? "-" : $"{r.S32(nd1 + 0x10)},{r.S32(nd1 + 0x14)},{r.S32(nd1 + 0x18)}")} g43 {vm.Global(43)}");
                if (_frame % 20 == 19) Log?.Invoke($"   nearest boost {ns:X} at {nd:F0}: {(ns == 0 ? "" : $"{r.S32(ns + 0x34)},{r.S32(ns + 0x38)},{r.S32(ns + 0x3C)} rel {Rel(ns)}")}");
            }
            if (Debug && ++_frame % 20 == 0) Log?.Invoke($"t{vm.Tick} car {px},{py},{pz} yaw {a:X} l7 {l7} l8 {l8} boost {(best == double.MaxValue ? "-" : $"{best:F0} {b7:F0},{b8:F0}")} obst {obs.Count} goal {g7:F0},{g8:F0} stick {lx},{ly}");
        }
    }

    /// <summary>
    /// Not the original (P1.3 p1hp2): HP2's Wingardium Leviosa, like <see cref="PsxLevitator"/> (Cross held levitates the
    /// auto-targeted object, the stick moves it camera-relative through var 0x46, Triangle drops it), but it steers the
    /// object that is actually up: the live strat of the block with the largest rise above where it was first seen (x of the target "*" = the object's own x, for objects that slide along z only); and
    /// it counts an object as done when it has gone (broken) or rests within <see cref="Radius"/> of the target.
    /// </summary>
    public sealed class PsxLevitator2
    {
        readonly int _block = -1, _words, _x, _z;
        readonly Dictionary<uint, int> _restY = new();
        int _frame, _lastUp = -1000; uint _held;
        public int Radius = 800;
        public int Drops;
        public Action<string> Log;

        public PsxLevitator2(StratVm vm, string block, int x, int z) { (_block, _words) = PsxHp2Bots.Block(vm, block); _x = x; _z = z; }

        public int Remaining(StratVm vm)
        {
            int n = 0;
            foreach (var s in PsxHp2Bots.StratsAt(vm, _block, _block + _words * 4))
            {
                long dx = _x == int.MinValue ? 0 : vm.Ram.S32(s + 0x34) - _x, dz = vm.Ram.S32(s + 0x3C) - _z;
                bool up = _restY.TryGetValue(s, out int y0) && vm.Ram.S32(s + 0x38) - y0 > 200;
                if (up || dx * dx + dz * dz > (long)Radius * Radius) n++;
            }
            return n;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            _frame++;
            var r = vm.Ram;
            uint up = 0; int rise = 600;
            foreach (var s in PsxHp2Bots.StratsAt(vm, _block, _block + _words * 4))
            {
                int y = r.S32(s + 0x38);
                if (!_restY.TryGetValue(s, out int y0)) _restY[s] = y0 = y;
                if (y - y0 > rise) { rise = y - y0; up = s; }
            }
            if (up == 0)
            {
                // nothing up: turn towards the nearest object still off the target (the stick for 6 frames in 60), then
                // hold Cross to levitate the auto target (released for a moment so a new press starts after a drop)
                if (_frame - _lastUp <= 20) return;
                int c = _frame % 60;
                if (c < 6)
                {
                    uint p = vm.ObjA, near = 0; long bd = long.MaxValue;
                    foreach (var s in PsxHp2Bots.StratsAt(vm, _block, _block + _words * 4))
                    {
                        long ox = _x == int.MinValue ? 0 : r.S32(s + 0x34) - _x, oz = r.S32(s + 0x3C) - _z;
                        if (ox * ox + oz * oz <= (long)Radius * Radius) continue;
                        long ddx = r.S32(s + 0x34) - r.S32(p + 0x34), ddz = r.S32(s + 0x3C) - r.S32(p + 0x3C), dd = ddx * ddx + ddz * ddz;
                        if (dd < bd) { bd = dd; near = s; }
                    }
                    if (near != 0 && p != 0)
                    {
                        int a = ObjOps.Ratan2(vm, r.S32(near + 0x34) - r.S32(p + 0x34), r.S32(near + 0x3C) - r.S32(p + 0x3C)) - r.S16(0x8007898E);
                        lx = Math.Clamp(0x80 - vm.Sin(a) * 127 / 4096, 0, 255);
                        ly = Math.Clamp(0x80 - vm.Sin(a + 0x400) * 127 / 4096, 0, 255);
                    }
                }
                else if (c > 8) pad = PadBit.Cross;
                return;
            }
            _lastUp = _frame;
            if (up != _held) { _held = up; Log?.Invoke($"t{vm.Tick} levitating {up:X} at {r.S32(up + 0x34)},{r.S32(up + 0x3C)}"); }
            int dx = _x == int.MinValue ? 0 : _x - r.S32(up + 0x34), dz = _z - r.S32(up + 0x3C);
            int d = (int)Math.Sqrt((double)dx * dx + (double)dz * dz);
            if (d < Radius / 2) { if (_frame % 8 < 2) { pad = PadBit.Triangle; Drops++; } return; }
            pad = PadBit.Cross;
            int ang = ObjOps.Ratan2(vm, dx, dz) - r.S16(0x8007898E);
            int mag = d < 1500 ? 60 : 127;
            lx = Math.Clamp(0x80 - vm.Sin(ang) * mag / 4096, 0, 255);
            ly = Math.Clamp(0x80 - vm.Sin(ang + 0x400) * mag / 4096, 0, 255);
        }
    }

    /// <summary>
    /// Not the original (P1.3 p1hp2): HP2 T1L2M004 "De Gnoming!" (the gnome hammer throw). Square and Circle released
    /// alternately build the run-up; at the fence Harry spins on the spot and Triangle throws. The bot alternates Square
    /// on/off every frame while Harry runs, and once he spins (his yaw turns by more than 0x80 a frame) it presses Triangle
    /// when his facing is within <see cref="Window"/> of <see cref="ThrowYaw"/> (the field side).
    /// </summary>
    public sealed class PsxGnomeBot
    {
        int _frame, _lastYaw = int.MinValue, _spinFrames;
        public int ThrowYaw = 0x800, Window = 0x60;
        public int Throws;
        public bool Debug;
        public Action<string> Log;

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            _frame++;
            uint p = vm.ObjA;
            if (p == 0) return;
            int yaw = (vm.Ram.S32(p + 0x28) >> 12) & 0xFFF;
            int turn = _lastYaw == int.MinValue ? 0 : ((yaw - _lastYaw + 0x800) & 0xFFF) - 0x800;
            _lastYaw = yaw;
            if (Math.Abs(turn) > 0x80) _spinFrames++; else _spinFrames = 0;
            if (Debug && _frame % 4 == 0) Log?.Invoke($"t{vm.Tick} yaw {yaw:X} turn {turn}");
            if (_spinFrames >= 3)
            {
                int off = ((yaw - ThrowYaw + 0x800) & 0xFFF) - 0x800;
                if (Math.Abs(off) <= Window + Math.Abs(turn) / 2) { pad = PadBit.Triangle; Throws++; Log?.Invoke($"t{vm.Tick} throw at yaw {yaw:X} (turn {turn})"); _spinFrames = -20; }
                return;
            }
            // the run-up counts a Square release, then a Circle release, alternately (+0x1F18..+0x1FA8: local 25)
            if (_frame % 4 == 0) pad = PadBit.Square; else if (_frame % 4 == 2) pad = PadBit.Circle;
        }
    }

    /// <summary>
    /// Not the original (P1.3 p1hp2): HP2 T1L2M003 "Ghoul in the Attic". The ghoul throws pipes; the chest (block
    /// "GhoulInTheAttic" +0x1778, its loop +0x1778..+0x1BCC) stands in one of three lanes: stick left (var 0x42 &lt; -0x800)
    /// lane 1, right lane 3, none lane 2 (it re-centres; HP2 inverts the stick axes, see <see cref="PsxPad"/>). The lane
    /// x positions are read from the chest itself while it moves. The bot steers the chest under the pipe that will fall
    /// below the chest's top soonest (straight-line estimate from its last two positions).
    /// </summary>
    public sealed class PsxPipeBot
    {
        readonly int _block = -1, _words;
        readonly Dictionary<uint, (int x, int y)> _last = new();
        public Action<string> Log;
        public int Steers;

        public PsxPipeBot(StratVm vm) => (_block, _words) = PsxHp2Bots.Block(vm, "GhoulInTheAttic");
        public bool Found => _block >= 0;

        public uint Chest(StratVm vm)
        {
            foreach (var s in PsxHp2Bots.StratsAt(vm, _block + 0x1778, _block + 0x1BD0)) return s;
            return 0;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            uint chest = _block < 0 ? 0 : Chest(vm);
            if (chest == 0) return;
            var r = vm.Ram;
            int cx = r.S32(chest + 0x34), cy = r.S32(chest + 0x38);
            double best = double.MaxValue; int tx = int.MinValue;
            var now = new Dictionary<uint, (int, int)>();
            foreach (var s in PsxHp2Bots.StratsAt(vm, _block, _block + _words * 4))
            {
                if (s == chest) continue;
                int x = r.S32(s + 0x34), y = r.S32(s + 0x38);
                now[s] = (x, y);
                if (!_last.TryGetValue(s, out var o)) continue;
                int vy = y - o.y;
                if (vy >= 0 || y < cy) continue;
                double t = (y - cy) / (double)-vy;
                if (t < best) { best = t; tx = x + (int)((x - o.x) * t); }
            }
            _last.Clear();
            foreach (var kv in now) _last[kv.Key] = kv.Value;
            if (_centre == int.MinValue) _centre = cx;   // the chest starts in the centre lane; the others are ~2045 to each side
            if (tx == int.MinValue) return;
            if (tx < _centre - 1022) lx = 0; else if (tx > _centre + 1022) lx = 0xFF;
            if (lx != 0x80) Steers++;
        }
        int _centre = int.MinValue;
    }
}
