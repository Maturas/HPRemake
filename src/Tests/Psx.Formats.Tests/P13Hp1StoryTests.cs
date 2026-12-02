using Psx.Formats.Strat;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>
/// P1.3 round 8 (p1lvls2): HP1 PS1 story levels played headless with the bots (autopilot, platform bot, lesson bot), in
/// stages: an autopilot stage also ends when the player is moved more than 3000 units in one frame (a door hop or a cut
/// scene's teleport), as the waypoints after it are in another room.
/// </summary>
public class P13Hp1StoryTests
{
    readonly ITestOutputHelper _out;
    public P13Hp1StoryTests(ITestOutputHelper o) => _out = o;

    /// <summary>A stage: an autopilot, a platform bot, or the lesson bot until a bit flag is set.</summary>
    sealed class Stage
    {
        public PsxAutopilot Ap; public PsxPlatformBot Pb; public PsxBoxBot Bb; public PsxJinxBot Jb; public PsxKittenBot Kb; public int LessonFlag = -1; public bool Hopped;
        public string Follow; public int FollowLeft;
        public Func<StratVm, bool> Until;
        public bool Done(StratVm vm) => Hopped || (Ap != null ? Ap.Done : Pb != null ? Pb.Done : Bb != null ? Bb.Done : Jb != null ? Jb.Done : Kb != null ? Kb.Done : Until != null ? Until(vm) : Follow != null ? FollowLeft <= 0 : GameOps.BitFlag(vm, LessonFlag) != 0);
    }

    sealed class Runner
    {
        readonly List<Stage> _st = new();
        PsxLessonBot _lesson;
        PsxTransfigBot _transfig;
        int _lx = int.MinValue, _lz;
        public Action<string> Log;
        public int Hops;
        public bool FullStick;
        public Runner Walk(params string[] wp) { _st.Add(new Stage { Ap = new PsxAutopilot(wp) { FullStick = FullStick } }); return this; }
        public Runner Platforms(int pcFrom, int pcTo, params string[] hops) { _st.Add(new Stage { Pb = new PsxPlatformBot(pcFrom, pcTo, hops) }); return this; }
        /// <summary>A running jump to a ledge (no platforms): run-up spot, target; the stick steers in the air too.</summary>
        public Runner Leap(string from, string to) { _st.Add(new Stage { Pb = new PsxPlatformBot(0, 0, new[] { from, to }) { AirSteerLedge = true } }); return this; }
        /// <summary>Follow the nearest live strat of a block (staying within 1200, full stick) for n frames.</summary>
        public Runner FollowStrat(string block, int frames) { _st.Add(new Stage { Follow = block, FollowLeft = frames }); return this; }
        public Runner Lesson(StratVm vm, int flag) { _lesson ??= new PsxLessonBot(vm); _st.Add(new Stage { LessonFlag = flag }); return this; }
        /// <summary>P1.3 round 9: running jumps from ledge to ledge (the first hop is the run-up spot), steering in the air.</summary>
        public Runner Jumps(params string[] hops) { _st.Add(new Stage { Pb = new PsxPlatformBot(0, 0, hops) { AirSteerLedge = true, Log = Log } }); return this; }
        /// <summary>P1.3 round 9: the T1L8M001 box-room bot (<see cref="PsxBoxBot"/>).</summary>
        public Runner Boxes(PsxBoxBot bot) { bot.Log = Log; _st.Add(new Stage { Bb = bot }); return this; }
        /// <summary>P1.3 round 9: stand still (Cross paging text) until the condition holds.</summary>
        public Runner WaitUntil(Func<StratVm, bool> until) { _st.Add(new Stage { Until = until }); return this; }
        /// <summary>P1.3 round 9: answer the Transfiguration timing game (<see cref="PsxTransfigBot"/>) whenever it runs.</summary>
        public Runner Transfig(StratVm vm) { _transfig = new PsxTransfigBot(vm) { Log = Log }; return this; }
        /// <summary>P1.3 round 10: Flipendo at every live strat of a block (<see cref="PsxJinxBot"/>), waiting at home between.</summary>
        public Runner Jinx(string block, int hold, int homeX, int homeZ) { _st.Add(new Stage { Jb = new PsxJinxBot(block) { Hold = hold, HomeX = homeX, HomeZ = homeZ, Log = Log } }); return this; }
        /// <summary>P1.3 round 11: the T1L8M004 kitten room (<see cref="PsxKittenBot"/>) until the condition holds.</summary>
        public Runner Kitten(Func<StratVm, bool> until, out PsxKittenBot bot) { bot = new PsxKittenBot { Until = until, Log = Log }; _st.Add(new Stage { Kb = bot }); return this; }
        /// <summary>P1.3 round 11: untargeted Flipendo at thrown objects of a block (<see cref="PsxJinxBot.Intercept"/>) until the condition holds.</summary>
        public Runner JinxIntercept(string block, int homeX, int homeZ, int releaseRange, Func<StratVm, bool> until, out PsxJinxBot bot)
        {
            bot = new PsxJinxBot(block) { Intercept = true, StartRange = 9000, ReleaseRange = releaseRange, MinHold = 8, Pause = 10, HomeX = homeX, HomeZ = homeZ, Until = until, MaxFrames = 20000, Log = Log };
            _st.Add(new Stage { Jb = bot }); return this;
        }
        public int Current(StratVm vm) => _st.FindIndex(s => !s.Done(vm));

        public void Next(StratVm vm, int f, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = ly = 0x80;
            uint p = vm.ObjA;
            if (p != 0)
            {
                int x = vm.Ram.S32(p + 0x34), z = vm.Ram.S32(p + 0x3C);
                if (_lx != int.MinValue && Math.Abs(x - _lx) + Math.Abs(z - _lz) > 3000)
                {
                    Hops++;
                    int c = Current(vm);
                    if (c >= 0 && _st[c].Ap != null) _st[c].Hopped = true;
                    Log?.Invoke($"f{f} moved to {x},{z}");
                }
                _lx = x; _lz = z;
            }
            int i = Current(vm);
            var s = i < 0 ? null : _st[i];
            if (s?.Ap != null) s.Ap.Next(vm, out pad, out lx, out ly);
            else if (s?.Pb != null) s.Pb.Next(vm, out pad, out lx, out ly);
            else if (s?.Bb != null) s.Bb.Next(vm, out pad, out lx, out ly);
            else if (s?.Jb != null) s.Jb.Next(vm, out pad, out lx, out ly);
            else if (s?.Kb != null) s.Kb.Next(vm, out pad, out lx, out ly);
            else if (s?.Follow != null && p != 0)
            {
                s.FollowLeft--;
                int px = vm.Ram.S32(p + 0x34), pz = vm.Ram.S32(p + 0x3C);
                uint t = 0; long bd = long.MaxValue;
                foreach (var o in vm.LiveStrats())
                {
                    int pc = vm.WadOffsetOfAddr(vm.Ram.U32(o));
                    foreach (var (off, w) in vm.Level.Strats)
                        if (pc >= off && pc < off + w * 4)
                        {
                            var str = StratDisassembler.BlockStrings(vm.Level.D, off, w);
                            long d = Math.Abs((long)vm.Ram.S32(o + 0x34) - px) + Math.Abs((long)vm.Ram.S32(o + 0x3C) - pz);
                            if (str.Count > 0 && str[0] == s.Follow && d < bd) { bd = d; t = o; }
                            break;
                        }
                }
                if (t != 0)
                {
                    int dx = vm.Ram.S32(t + 0x34) - px, dz = vm.Ram.S32(t + 0x3C) - pz;
                    if ((long)dx * dx + (long)dz * dz > 1200L * 1200) PsxAutopilot.Steer(vm, dx, dz, out lx, out ly, 160);
                }
                if (f % 12 < 2) pad = PadBit.Cross;
            }
            else if (s?.Until == null && f % 12 < 2) pad = PadBit.Cross;   // the lesson's dialogue, or done: page the text
            // the lesson game takes over whenever it runs
            if (_lesson != null && _lesson.Hp1Phase(vm) != 0 && _st.Exists(t => t.LessonFlag >= 0 && GameOps.BitFlag(vm, t.LessonFlag) == 0))
                _lesson.Next(vm, out pad, out lx, out ly);
            if (_transfig != null && _transfig.Next(vm, out uint tp)) { pad = tp; lx = ly = 0x80; }
            // the Folio Magi question after a won card ("View Folio Magi? Yes No"): Right chooses No, Square answers
            if (vm.Text.Draws.Count > 0 && P13PlayTests.Glyphs(vm).Contains("ViewFolioMagi")) pad = f % 8 < 2 ? PadBit.Right : f % 8 >= 4 && f % 8 < 6 ? PadBit.Square : 0;
        }
    }

    /// <summary>
    /// HP1 T1L1M003, Madam Hooch's broom training (P1.3 round 8). On the broom Cross flies forwards, the stick's x turns
    /// and the D-pad Up / Down bits (the stick beyond 0x40 / 0xBF) dive / climb. <see cref="PsxFlyBot"/> flies at the
    /// grown hoop (the hoop strat with a model and the largest scale), lets go of Cross while the hoop is more than 1000/4096
    /// of a turn off ("slow down to turn tighter"). Three timed hoop tests: "Well done. Five points for Gryffindor.",
    /// "I do believe you may have a natural talent for this.", "Well done, Potter, a good score!" and "You have mastered
    /// the basics of broomstick control!". P1.3 round 9: the level has no op 0x201; "MadameHoochTraining" (block CAE8A
    /// +0x1568) sets bit flag 52 and byte flag 0 (local 10) and changes level with op 0x172 (T, L, M = 1, 1, 1, ported
    /// in round 9): the castle hub.
    /// </summary>
    [SkippableFact]
    public void Hp1BroomTrainingPlaysToTheEnd()
    {
        var vm = P13PlayTests.NewGame(PsxGame.HP1, "T1L1M003.WAD");
        var intro = new PsxAutopilot(new[] { "0,0,w430,p4000" });
        var fly = new PsxFlyBot("BroomStickHoop") { SlowAngle = 1000, Log = _out.WriteLine };
        var seen = new List<string>();
        string[] lines = { "FivepointsforGryffindor", "naturaltalent", "agoodscore", "masteredthebasics" };
        int f;
        string next = null;
        for (f = 1; f <= 9000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            uint pad; int lx, ly;
            if (f < 440) intro.Next(vm, out pad, out lx, out ly); else fly.Next(vm, out pad, out lx, out ly);
            if (f % 12 < 2 && vm.Text.Draws.Count > 0) pad |= PadBit.Cross;
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            var g = P13PlayTests.Glyphs(vm);
            if (seen.Count < lines.Length && g.Contains(lines[seen.Count])) { seen.Add(lines[seen.Count]); _out.WriteLine($"f{f}: {g}"); }
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"lines {string.Join(" / ", seen)}, level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f - 1}, targets {fly.Targets}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal(lines.Length, seen.Count);
        Assert.Equal("T1L1M001.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L1M002, the castle exploration after Malfoy takes Hedwig (P1.3 round 8). Ron's tutorial: climb a ledge by
    /// pushing into it, jump the gap by running off the edge (at full stick: <see cref="PsxAutopilot.FullStick"/>), the
    /// door to the feather rooms, where Ron leads (followed) and then leaves Harry to the feathers; their trail ends at
    /// the door to Nearly Headless Nick's tower ("go all the way to the top to get out"). The tower's ledges were found with
    /// `psxvm reach` (3D, climbs up to 1550, running jumps): the south ramp, the north-east ledges up to the north-west
    /// ledge (13671), a jump south to the south-west ledge (12321), the south ledges up to 16417 and a jump onto the door
    /// ledge (17417): "To the Jinx Rooms", the level hands over to T1L1M008.
    /// </summary>
    [SkippableFact]
    public void Hp1ExplorationLevelPlaysToTheEnd()
    {
        var vm = P13PlayTests.NewGame(PsxGame.HP1, "T1L1M002.WAD");
        var run = new Runner { Log = _out.WriteLine, FullStick = true }
            .Walk("30720,16500,w650,p4000", "30000,34816,w100")
            .Leap("30000,34816", "42000,34816")
            .Walk("43008,34816,w200,p8000")
            .FollowStrat("RonJumper", 550)
            .Walk("69500,44500", "69273,42922", "75000,38000", "81600,36943", "91705,39185", "92160,42500,w300,p8000")
            .Walk("18600,71000", "18600,67459", "20736,67700", "22784,68352", "24832,69888", "25856,70912", "26368,72500", "26368,74500",
                  "26200,78000", "25856,79104", "24832,79616", "21760,81664", "20224,82176", "12032,82176", "12032,81500")
            .Leap("12032,81500", "12032,73000")
            .Walk("12032,72448", "12480,70016", "15104,69376", "20224,69376", "24320,69376", "24832,72000")
            .Leap("24832,71200", "25900,75500")
            .Walk("26300,75776,w300,p8000");
        string next = null;
        int f;
        for (f = 1; f <= 6000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            run.Next(vm, f, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
            if (f % 500 == 0 && vm.ObjA != 0) _out.WriteLine($"f{f} stage {run.Current(vm)} text {P13PlayTests.Glyphs(vm)} at {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x38)},{vm.Ram.S32(vm.ObjA + 0x3C)}");
        }
        foreach (var s in vm.LiveStrats())
            foreach (var (off, w) in vm.Level.Strats)
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc >= off && pc < off + w * 4 && StratDisassembler.BlockStrings(vm.Level.D, off, w).FirstOrDefault() == "HedwigFeather")
                    _out.WriteLine($"feather left at {vm.Ram.S32(s + 0x34)},{vm.Ram.S32(s + 0x38)},{vm.Ram.S32(s + 0x3C)}");
            }
        _out.WriteLine($"level change to {next} at frame {f - 1}, moves {run.Hops}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal("T1L1M008.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L3M001, the castle's third floor with Quirrell's Defence Against the Dark Arts lesson (P1.3 round 8). From
    /// the start room the west door (open with bit flag 93, see <see cref="PsxLevelFlow.NewGame(StratVm, int, int, int)"/>)
    /// hops to the east flapping-book room: the books fly between perches and lie open (solid: their
    /// "FlappingBookPlatformCollision" child, pc 0x137F6C..) at each perch for about 150 frames; Harry jumps by running
    /// off an edge at full stick (<see cref="PsxPlatformBot"/>) across three books to the corridor, whose door hops to
    /// the west book room (three perches, two books) and on to Quirrell's door. The lesson ("PotionLearner", the
    /// Verdimillious symbols, <see cref="PsxLessonBot"/>) sets bit flag 102; Quirrell walks off and Harry is put into
    /// the test chamber, where Cross lights the "DADAPlatforms" (PlayerDADAFlare, event 0x57B: solid for 300 ticks) over
    /// the dark pit: "Impressive. Five points to Gryffindor." The chamber's far door leads back to the start room,
    /// where Hermione sends Harry to look for the way to the upper castle.
    /// </summary>
    [SkippableFact]
    public void Hp1QuirrellLessonPlaysToTheEnd()
    {
        var vm = P13PlayTests.NewGame(PsxGame.HP1, "T1L3M001.WAD");
        Assert.Equal(1, GameOps.BitFlag(vm, 93));
        const int Books = 0x137F6C, BooksEnd = 0x137FAC;
        var run = new Runner { Log = _out.WriteLine }
            .Walk("30000,25000", "21000,25000", "21000,28672", "8000,28672", "6900,26624,w200,p8000")
            .Walk("108450,107900")
            .Platforms(Books, BooksEnd, "108450,107900", "108260,100397,p", "106939,96332,p", "104102,92170,p", "108000,88200")
            .Walk("108544,80600,w200,p8000")
            .Walk("77000,120500")
            .Platforms(Books, BooksEnd, "77000,120500", "76694,114369,p", "80160,108370,p", "80375,104345,p", "79872,98500")
            .Walk("79872,89000,w300,p8000")
            .Lesson(vm, 102)
            .Walk("83229,37455,w3000")   // ends when the lesson's end puts Harry into the test chamber
            .Walk("116602,31746,w300", "120000,20500,h90", "119680,17536", "120702,15230", "121853,13505", "120832,8000", "120832,6300,w300,p8000")
            .Walk("9975,26621,w600");
        int f, praised = -1, passed = -1, back = -1;
        for (f = 1; f <= 9000 && back < 0; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            run.Next(vm, f, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            if (passed < 0 && GameOps.BitFlag(vm, 102) != 0) passed = f;
            if (praised < 0 && P13PlayTests.Glyphs(vm).Contains("Impressive")) praised = f;
            uint p = vm.ObjA;
            if (praised > 0 && p != 0 && vm.Ram.S32(p + 0x34) < 12000 && vm.Ram.S32(p + 0x3C) > 20000 && vm.Ram.S32(p + 0x3C) < 32000) back = f;
        }
        _out.WriteLine($"lesson passed at frame {passed}, praised at frame {praised}, back in the start room at frame {back}, moves {run.Hops}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.InRange(passed, 1, 7000);
        Assert.InRange(praised, passed, 8500);
        Assert.InRange(back, praised, 9000);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L3M001 after Quirrell's lesson, the way up to the upper castle (P1.3 round 9): the route of
    /// <see cref="Hp1QuirrellLessonPlaysToTheEnd"/> back to the start room (flag 102 set by the lesson), then the start
    /// room's south-east door (26624,28672) hops to the corridor (43008,57344) that ends on the south ledge (y 5129) of the
    /// DADA-platform room, a pit (floor y 1033) under seven "DADAPlatforms". Holding Cross on the floor with the parent
    /// platform strat (43008,73728) as the auto target casts Verdimillious: PlayerDADAFlare sends event 0x57B and the
    /// platforms wake up lit (local 0 = 300 ticks: model and object floor). Harry climbs the pillar at (46600,67900)
    /// (top 1878) and jumps P1 (top 2973), P2 (3997), P3 (5021), P4 (5533, 45056,79872) and onto the north ledge (y 5129),
    /// all within the 300 ticks; its door (43008,88064, lock type 3 with flag 83: open while 83 is clear) leads to T1L3M002
    /// door E. (The other platforms, P5/P6 up to 7581, carry Hub3Item collectibles.)
    /// </summary>
    [SkippableFact]
    public void Hp1UpperCastleClimbPlaysToTheEnd()
    {
        var vm = P13PlayTests.NewGame(PsxGame.HP1, "T1L3M001.WAD");
        const int Books = 0x137F6C, BooksEnd = 0x137FAC;
        var run = new Runner { Log = _out.WriteLine }
            .Walk("30000,25000", "21000,25000", "21000,28672", "8000,28672", "6900,26624,w200,p8000")
            .Walk("108450,107900")
            .Platforms(Books, BooksEnd, "108450,107900", "108260,100397,p", "106939,96332,p", "104102,92170,p", "108000,88200")
            .Walk("108544,80600,w200,p8000")
            .Walk("77000,120500")
            .Platforms(Books, BooksEnd, "77000,120500", "76694,114369,p", "80160,108370,p", "80375,104345,p", "79872,98500")
            .Walk("79872,89000,w300,p8000")
            .Lesson(vm, 102)
            .Walk("83229,37455,w3000")
            .Walk("116602,31746,w300", "120000,20500,h90", "119680,17536", "120702,15230", "121853,13505", "120832,8000", "120832,6300,w300,p8000")
            .Walk("9975,26621,w600");
        run.FullStick = true;
        run.Walk("8000,28672", "21000,28672", "21000,25000", "26624,25000", "26624,29500", "26624,28672,w200,p8000")
           .Walk("43008,60000", "43640,66500,h90", "46600,66000", "46600,67900")
           .Jumps("46600,67900", "43640,70262", "40960,73600", "40960,77824", "45056,79872", "43008,85500")
           .Walk("43008,87300,w300,p8000");
        int topY = int.MinValue;   // the highest point over the pit (P4 is 5533, the jumps peak about 600 higher; the pit floor 1033)
        string next = RunToLevelChange(vm, run, 14000, out int f, v =>
        {
            uint p = v.ObjA;
            if (p != 0 && v.Ram.S32(p + 0x3C) > 69000 && v.Ram.S32(p + 0x3C) < 82000 && v.Ram.S32(p + 0x34) < 48000) topY = Math.Max(topY, v.Ram.S32(p + 0x38));
        });
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, highest over the pit {topY}, moves {run.Hops}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.InRange(topY, 5400, 7000);   // on P4 (5533) or in the jump off it
        Assert.Equal(1, GameOps.BitFlag(vm, 102));
        Assert.Equal("T1L3M002.WAD", next);
        Assert.Equal(14, GameOps.ByteFlag(vm, 0));
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// A level entered through a door of another level, as the door strat leaves it (P1.3 round 9): op 0x201 makes the
    /// level it ran in the previous level (!0x82426..), and the door strat sets byte flag 0 to the destination door
    /// number (T1L3M001 block 142FC4 +0x7F0: <c>set_byte(0, local 5); op_201(local 3)</c>), which the player strat
    /// ("Respawning through door") spawns at.
    /// </summary>
    internal static StratVm ThroughDoor(string wad, int prevT, int prevL, int prevM, int door)
    {
        var (disc, dat) = PsxData.Require(PsxGame.HP1);
        var vm = new StratVm(StratGame.For(PsxGame.HP1), disc.ReadFile(disc.Find("/EURO1.GAM")));
        var w = new Psx.Formats.Wad.WadFile(wad, dat.Read(wad));
        vm.LoadLevel(w.Level);
        vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
        int t = wad[1] - '0', l = wad[3] - '0', m = int.Parse(wad.Substring(5, 3));
        PsxLevelFlow.NewGame(vm, t, l, m);
        vm.Ram.W8(0x80082426, (byte)prevT); vm.Ram.W8(0x80082427, (byte)prevL); vm.Ram.W8(0x80082428, (byte)prevM);
        GameOps.SetByteFlag(vm, 0, door);
        GameOps.EnterLevel(vm, t, l, m);
        vm.SpawnMapActors();
        return vm;
    }

    /// <summary>The next level as the game loads it: the progress block (!0x82400.., byte flag 0 = the door) carried over.</summary>
    internal static StratVm Carried(StratVm from, string wad)
    {
        var carry = PsxLevelFlow.Carry(from);
        var (disc, dat) = PsxData.Require(PsxGame.HP1);
        var vm = new StratVm(StratGame.For(PsxGame.HP1), disc.ReadFile(disc.Find("/EURO1.GAM")));
        var w = new Psx.Formats.Wad.WadFile(wad, dat.Read(wad));
        vm.LoadLevel(w.Level);
        vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
        PsxLevelFlow.Restore(vm, carry);
        GameOps.EnterLevel(vm, wad[1] - '0', wad[3] - '0', int.Parse(wad.Substring(5, 3)));
        vm.SpawnMapActors();
        return vm;
    }

    string RunToLevelChange(StratVm vm, Runner run, int max, out int frame, Action<StratVm> each = null)
    {
        string next = null;
        int f;
        for (f = 1; f <= max && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            run.Next(vm, f, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            each?.Invoke(vm);
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
            if (f % 500 == 0 && vm.ObjA != 0) _out.WriteLine($"f{f} stage {run.Current(vm)} text {P13PlayTests.Glyphs(vm)} at {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x38)},{vm.Ram.S32(vm.ObjA + 0x3C)}");
        }
        frame = f - 1;
        return next;
    }

    static string BlockName(StratVm vm, uint s)
    {
        int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
        foreach (var (o, w) in vm.Level.Strats)
            if (pc >= o && pc < o + w * 4) return StratDisassembler.BlockStrings(vm.Level.D, o, w).FirstOrDefault();
        return null;
    }

    /// <summary>
    /// HP1 T1L1M008, the Jinx Rooms (P1.3 round 10), entered through door 1 from T1L1M002. Four rooms joined by door hops:
    /// <list type="number">
    /// <item>The snail corridor (round 9): Flipendo the Orange Snails, two Hedwig feathers; the "HedwigFeather" counter
    /// unlocks door 0x10.</item>
    /// <item>The Jinx Block pit: the ramp down, Nick ("This is a Jinx Block. Your Flipendo Knockback Jinx will move it
    /// aside."); three charged jinxes from the north push the block (ZapPushableBlockSparkle) 4096 at a time along its groove
    /// to z 17408, under the pit feather; Harry climbs the block (top 3065, 2300 above the pit floor), takes the feather
    /// and climbs onto the south strip (5129), takes the two corridor feathers and leaves through door 0x18.</item>
    /// <item>The balcony room: three charged jinxes from the north push the ZapPushableBigBlock 2048 at a time to the
    /// south end of its groove (z 100352); the west steps (alcove 18965, ledge 20513 with a feather, the south-west balcony
    /// 21863), a running jump down onto the block (top 21271), a running jump up onto the south-east balcony (feather), the
    /// door ledge (23225, feather) and door 18.</item>
    /// <item>Neville's library corridor: "Use the R1 button to point your wand at the flying books!" Flipendo at the three
    /// FlappingBooks (<see cref="PsxJinxBot"/>); Neville finds the lever and the LibrarySecretDoor (169984,83968) leads
    /// back to T1L1M002.</item>
    /// </list>
    /// </summary>
    [SkippableFact]
    public void Hp1JinxRoomsPlayToTheEnd()
    {
        var vm = ThroughDoor("T1L1M008.WAD", 1, 1, 2, 1);
        var run = new Runner { Log = _out.WriteLine }
            .Walk("122611,46679,w500", "126000,47104,w150,p4000", "132000,47104,w150,p4000", "138000,47104,w100,p4000", "140156,45615",
                  "145408,40000", "145252,28539,w60", "145408,26900,w300,p8000")
            .Walk("182000,33500", "190000,33500", "196000,33500", "199680,31800,w60", "199680,31700,h40,t199680:28672", "199680,31000,w60",
                  "199680,27200,w20", "199680,27100,h40,t199680:24576", "199680,26500,w60", "199680,23100,w20", "199680,23000,h40,t199680:20480",
                  "199680,22500,w60", "199680,19500", "199680,17500,w30", "202500,17408", "206415,20992", "207175,27665", "209000,30000",
                  "206848,33600,w300,p8000")
            .Walk("43698,109692,w30", "40000,110000", "36864,110000,w30", "36864,109900,h40,t36864:106496", "36864,109500,w80",
                  "36864,107900,w20", "36864,107800,h40,t36864:104448", "36864,107500,w80", "36864,105800,w20", "36864,105700,h40,t36864:102400",
                  "36864,105500,w80")
            .Walk("30000,106000", "26500,106500", "26500,105000", "26500,103000", "27000,101000", "29500,100500", "31000,100400")
            .Jumps("31000,100400", "36864,100400")
            .Walk("36000,100400,w10")
            .Jumps("35900,100400", "44000,100400")
            .Walk("41722,101248", "45000,101000", "46000,103500", "46557,104583", "46200,104448,w300,p8000")
            .Walk("169984,113000,w200")
            .Jinx("FlappingBook", 30, 169984, 108000)
            .Walk("169984,100000", "169984,86000,w300,p8000");
        long pitFeather = -1, booksGone = -1;
        string next = RunToLevelChange(vm, run, 8000, out int f, v =>
        {
            uint p = v.ObjA;
            if (pitFeather < 0 && p != 0 && v.Ram.S32(p + 0x38) > 3000 && v.Ram.S32(p + 0x38) < 3200 && v.Ram.S32(p + 0x3C) < 19000) pitFeather = v.Tick;
            if (booksGone < 0 && P13PlayTests.Glyphs(v).Contains("there,I'vefoundit")) booksGone = v.Tick;
        });
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, on the pit block at tick {pitFeather}, lever found at tick {booksGone}, moves {run.Hops}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.InRange(pitFeather, 1, 4000);
        Assert.InRange(booksGone, pitFeather, 8000);
        Assert.True(run.Hops >= 3);
        Assert.Equal("T1L1M002.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L4M001 after the Great Hall (P1.3 round 10), entered through door 2 with Avifors learned (bit flag 101: the
    /// Transfiguration lesson before it; set here, the chain test carries it). The arrival hall's exits are locked until
    /// the troll is beaten (flag 42); the way on is up: Cross at the statue (TransfiguringVagueThing, the same timing game as
    /// T1L8M001's, <see cref="PsxTransfigBot"/>) turns it into a FloatingTable that rides between the hall floor and the
    /// upper floor (13321); Harry steps off north at the top, takes the upper room's door (10240,38912 -> 10240,55296),
    /// where Peeves takes his parcel ("Let's have a chase through the attic then"), and the door 127D66 (19046,59392)
    /// leads to T1L8M004.
    /// </summary>
    [SkippableFact]
    public void Hp1UpperFloorToTheAtticDoorPlaysToTheEnd()
    {
        var vm = ThroughDoor("T1L4M001.WAD", 1, 3, 8, 2);
        GameOps.SetBitFlag(vm, 101, 1);
        var run = Hp1L4M001ToAttic(vm);
        string next = RunToLevelChange(vm, run, 3000, out int f);
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, moves {run.Hops}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal("T1L8M004.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L8M004, the troll in the girls' bathroom (P1.3 round 10; round 11: Harry jinxes the toilets). The fight is
    /// entered through door 1 (the DoorDestination at 242825,17142), which T1L4M004's trigger strat (block D406A, actor
    /// locals 1, 0xB8, 1) uses; that level also sets byte flag 40 = 2, which every TrollBogsController stage waits for
    /// (byte flag 40 &gt;= 2 / &gt;= 3; the fight's end sets 4). Ron: "Harry, I'll try to charm the troll's club, so it
    /// bashes him on the head!" Hermione: "Use your Knockback Jinx to keep those toilets from hitting us!" The troll throws
    /// toilets (TrollBogsController children, +0xA4 type 0x100, hit mask 0x141) at Harry, Ron and Hermione; a hit on Harry
    /// costs 2 of his 8.
    /// Round 11, why R1 never targets a toilet: SpellTarget (block 10761E +0x28 and +0x18C) walks the strats with op 0x1E9
    /// / 0x1EA and mask 0x200 (!0x4009C: +0xA4 &amp; mask); a toilet's type is 0x100, so it is never a candidate. The jinx
    /// goes untargeted: the spell (block 106E22, type 0x40, hit mask 0x8700) flies on from Harry's wand (spawned about
    /// 740 ahead at y +1500, 382 forward and 145 down a frame, radius 409), and a toilet it touches (radius 1024) reports
    /// the hit (its mask has 0x40) and breaks in the air (contact handler +0x16BC, the zap bit 0x40 of the contactor).
    /// <see cref="PsxJinxBot.Intercept"/> charges while a toilet approaches, turns Harry towards it and lets go when it is
    /// 1800 away. Harry is not hit once; Ron's charm lands ("Wow, did you see that?"), Hermione: "Thank you, boys!", bit
    /// flag 42 is set and the level hands over to T1L4M001.
    /// </summary>
    [SkippableFact]
    public void Hp1TrollFightPlaysToTheEnd()
    {
        var vm = ThroughDoor("T1L8M004.WAD", 1, 4, 4, 1);
        GameOps.SetBitFlag(vm, 101, 1);
        GameOps.SetByteFlag(vm, 40, 2);
        var (wow, thanks, airBreaks, minLives, casts, next, f) = Hp1TrollFight(vm);
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}, byte flag 40 = {GameOps.ByteFlag(vm, 40)}) at frame {f}, 'Wow' at tick {wow}, 'Thank you' at {thanks}, casts {casts}, toilets broken in the air {airBreaks}, lowest lives {minLives}, flag 42 = {GameOps.BitFlag(vm, 42)}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.True(wow > 0);
        Assert.True(thanks > 0);
        Assert.True(airBreaks >= 3);
        Assert.Equal(8, minLives);
        Assert.Equal(1, GameOps.BitFlag(vm, 42));
        Assert.Equal("T1L4M001.WAD", next);
        Assert.Empty(vm.Missing);
    }

    (int wow, int thanks, int airBreaks, int minLives, int casts, string next, int frame) Hp1TrollFight(StratVm vm)
    {
        var run = new Runner { Log = _out.WriteLine }.Walk("0,14500")       // ends on the spawn hop
            .Walk("226000,14500,w150")
            .JinxIntercept("TrollBogsController", 226447, 14500, 1800, v => GameOps.BitFlag(v, 42) != 0, out var bot);
        int wow = -1, thanks = -1, minLives = 99, airBreaks = 0;
        var lastX = new Dictionary<uint, int>();
        string next = RunToLevelChange(vm, run, 4000, out int f, v =>
        {
            var g = P13PlayTests.Glyphs(v);
            if (wow < 0 && g.Contains("Wow,didyouseethat")) wow = (int)v.Tick;
            if (thanks < 0 && g.Contains("Thankyou,boys")) thanks = (int)v.Tick;
            minLives = Math.Min(minLives, v.Ram.S32(0x80082980) >> 12);
            // a toilet in flight (type 0x100, contactable) that stops dead above y 2500 broke in the air
            foreach (var s in v.LiveStrats())
            {
                if (v.Ram.U32(s + 0xA4) != 0x100 || (v.Ram.U32(s + 0xA0) & 4) == 0) continue;
                int x = v.Ram.S32(s + 0x34), y = v.Ram.S32(s + 0x38);
                if (lastX.TryGetValue(s, out int lx) && lx != int.MinValue && lx != x) lastX[s] = x;
                else if (lastX.TryGetValue(s, out lx) && lx == x && y > 2500 && y < 6000) { airBreaks++; lastX[s] = int.MinValue; }
                else if (!lastX.ContainsKey(s)) lastX[s] = x;
            }
        });
        return (wow, thanks, airBreaks, minLives, bot.Casts, next, f);
    }

    /// <summary>
    /// HP1 T1L8M004 through door 9, the kitten room (P1.3 round 11), as T1L4M001's attic door 127D66 sends Harry. "Hello,
    /// Harry! Try and get ten Every Flavour Beans from the kitten before time runs out. Watch out for those unstable
    /// blocks. Good luck!" The kitten (block 100EFE " fall") hops round nine WallBlock pillars (3 x 3, about 5,500 apart,
    /// tops 500 above the floor) over a void and drops a BonusBouncingHubItemTimed bean on each pillar it lands on.
    /// <see cref="PsxKittenBot"/> follows the beans with running jumps (HP1 has no jump button). The controller strat
    /// (block 101722) counts them (local 18, event 0xA3C): "Well done, Harry! You collected all ten Bertie Bott's Beans.
    /// Have this Famous Witches and Wizards card as your reward!" (the Folio Magi question answered No), then sends Harry
    /// back to T1L4M001 (local 6 = 0x8D) through door 9 (byte flag 0 = local 7).
    /// </summary>
    [SkippableFact]
    public void Hp1KittenRoomPlaysToTheEnd()
    {
        var vm = ThroughDoor("T1L8M004.WAD", 1, 4, 1, 9);
        GameOps.SetBitFlag(vm, 101, 1);
        var run = new Runner { Log = _out.WriteLine }
            .Walk("0,0")                                  // ends on the spawn hop
            .Walk("181726,22000,w250")                    // ends on the intro's teleport
            .Kitten(v => P13PlayTests.Glyphs(v).Contains("collectedallten"), out var bot);
        int welldone = -1, minLives = 99;
        string next = RunToLevelChange(vm, run, 4000, out int f, v =>
        {
            if (welldone < 0 && P13PlayTests.Glyphs(v).Contains("Welldone,Harry!YoucollectedalltenBertieBott'sBeans")) welldone = (int)v.Tick;
            minLives = Math.Min(minLives, v.Ram.S32(0x80082980) >> 12);
        });
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, 'Well done' at tick {welldone}, jumps {bot.Jumps}, falls {bot.Falls}, lowest lives {minLives}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.True(welldone > 0);
        Assert.True(bot.Jumps >= 5);
        Assert.Equal("T1L4M001.WAD", next);
        Assert.Equal(9, GameOps.ByteFlag(vm, 0));
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L4M002 through door 8, as the storyteller's page 8 sends Harry (P1.3 round 10; the page also sets bit flag 160,
    /// set here). Door 8 is Halloween, not the Christmas cloak part: Ron, "Harry! A huge troll is on the rampage! It's
    /// cornered Hermione in the Girls' Toilets! ... Come on, Harry, we have to get moving!"; his door 0x19 (16384,112640,
    /// open with flag 160) hops to the corridor (77824,88064), whose south door (77824,59392; level 0x90, door 0xD -> 5)
    /// leads to T1L4M004 (the troll chase: "Harry, you distract the troll, and I'll find Hermione.").
    /// </summary>
    [SkippableFact]
    public void Hp1HalloweenCorridorPlaysToTheEnd()
    {
        var vm = ThroughDoor("T1L4M002.WAD", 1, 1, 7, 8);
        GameOps.SetBitFlag(vm, 160, 1);
        var run = new Runner { Log = _out.WriteLine }
            .Walk("0,0")                                                          // ends on the spawn hop
            .Walk("17760,114749,w350", "17000,112640", "15700,112640,w300,p8000")
            .Walk("77824,80000", "77824,62000", "77824,60200,w300,p8000");
        bool ron = false;
        string next = RunToLevelChange(vm, run, 2000, out int f, v => ron |= P13PlayTests.Glyphs(v).Contains("Ahugetrollisontherampage"));
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, Ron's line {ron}, moves {run.Hops}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.True(ron);
        Assert.Equal("T1L4M004.WAD", next);
        Assert.Equal(5, GameOps.ByteFlag(vm, 0));
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L4M004, the troll chase (P1.3 round 11), from T1L4M002 door 8's corridor (door 5): the first ring only.
    /// Ron: "Harry, you distract the troll, and I'll find Hermione." The level is three rings (centres 34816 / 108544 /
    /// 192512, z 32768, radius 23961: the path of the trigger strat block D406A actor 2, its local 0) of a descending
    /// spiral corridor. Harry starts the ring at 0xC1C (west, !D5252: node + R(yaw) (0, 0, r), then 30 frames of forced
    /// walk north) and runs round with the angle growing; the troll (actor 3) starts on its perch at 0xB54 (local 1 -
    /// 0x400, op 0x62) once byte flag 40 = 1 and chases at the ring angle local 14; within 0x46 of Harry (op 0x14D) it
    /// strikes. The bean trail (Hub4Items) marks the way: north, east past the pillar at (33-36k, 55k), down the east
    /// side, west along the south to (22083,11956). When Harry's angle (+0x80) reaches 0xA8C..0xAF0 the camera effector
    /// (actor 1) sends event 0x69 and actor 2 fades out, puts Harry on the next ring at 0xB54 (!D51F6) and sends event 0x67
    /// to the troll, whose handler (D48C6 -> D459E) puts it back on its perch, also at 0xB54 of the new ring.
    /// *Open:* there the troll's body (+0x15C 0x808000, the 0x800000 bit passes even the transition's freeze, global 12)
    /// touches Harry and all his lives go; the original cannot do that, but the step that differs was not found (the
    /// ops 0x5F / 0x62 / 0x14D, the matrix !0x13E0C and the contact pairs !0x34EB0 were read and match).
    /// This test plays the first ring to the ring change.
    /// </summary>
    [SkippableFact]
    public void Hp1TrollChaseFirstRingPlaysToTheRingChange()
    {
        var vm = ThroughDoor("T1L4M004.WAD", 1, 4, 2, 5);
        GameOps.SetBitFlag(vm, 101, 1);
        GameOps.SetBitFlag(vm, 160, 1);
        var run = new Runner { Log = _out.WriteLine }.Walk("0,0");          // the cut scene ends with the hop to the ring
        run.FullStick = true;
        run.Walk("12322,42426", "13668,44930", "20803,52867", "25278,55682", "30000,56400", "35196,57500", "41007,55000",
                 "44212,54461", "52102,48087", "58747,42884", "58361,36868", "60010,33376", "59475,29096", "58499,25217",
                 "55799,19296", "53453,15195", "47772,12553", "44548,10128", "38077,9028", "32344,7324", "29119,9928",
                 "24501,10637", "23251,11361", "22083,11956", "16000,17000", "12000,21000");
        int ronLine = -1, ringChange = -1, livesBefore = -1;
        for (int f = 1; f <= 2000 && ringChange < 0; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            run.Next(vm, f, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            int lives = vm.Ram.S32(0x80082980) >> 12;
            vm.Frame();
            if (ronLine < 0 && P13PlayTests.Glyphs(vm).Contains("Harry,youdistractthetroll")) ronLine = f;
            if (vm.ObjA != 0 && f > 700 && vm.Ram.S32(vm.ObjA + 0x34) > 80000) { ringChange = f; livesBefore = lives; }
        }
        _out.WriteLine($"Ron's line at {ronLine}, ring change at frame {ringChange} to {vm.Ram.S32(vm.ObjA + 0x34)},{vm.Ram.S32(vm.ObjA + 0x3C)}, lives before it {livesBefore}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.True(ronLine > 0);
        Assert.InRange(ringChange, 1000, 1800);
        Assert.InRange(vm.Ram.S32(vm.ObjA + 0x34), 84000, 87000);   // ring 2 at 0xB54
        Assert.True(livesBefore >= 6);
        Assert.Empty(vm.Missing);
    }

    Runner Hp1L4M001ToAttic(StratVm vm) => new Runner { Log = _out.WriteLine }
        .Walk("11139,24500,w30", "11500,27000,h60,t14339:28928")
        .Walk("11393,30000,w400")              // the statue's cut scene puts Harry at 11393,30336; the timing game runs
        .Walk("13500,29500", "14618,28914")    // onto the table
        .WaitUntil(v => v.LiveStrats().Any(s => BlockName(v, s) == "FloatingTable" && v.Ram.S32(s + 0x38) > 14200))
        .Walk("14800,33000", "10240,36000", "10240,38200,w300,p8000")
        .Walk("10240,57000", "18300,59392,w300,p8000")
        .Transfig(vm);

    /// <summary>
    /// HP1 T1L8M001, McGonagall's three box rooms (P1.3 round 9). T1L3M002 has three doors into this level (block 123838,
    /// actor args 0xB5 = T1L8M001 with doors 8, 9 and A, bit flags 176..178); each lands on a box room's north landing
    /// ("Within the time limit, use your Knockback Jinx to push the cauldrons onto the heated grills."). A cauldron
    /// (block "reset") moves one 2048 cell away from the charged zap (<see cref="PsxBoxBot"/>); the room's "success"
    /// strat (block 114516) counts the cauldrons on the grills within its time (local 4: 1800, 2400, 3000 frames), gives a
    /// Famous Witches and Wizards card ("View Folio Magi?" answered No) and sends Harry back through the same door of
    /// T1L3M002 (local 6 = 0x84, byte flag 0 = local 7). The push lists were found with a small Sokoban search over the
    /// room grids (pedestals from <c>psxvm floormap</c>), weighted by walking time so that room 2 fits its limit.
    /// </summary>
    [SkippableTheory]
    [InlineData(8)] [InlineData(9)] [InlineData(10)]
    public void Hp1TransfigurationBoxRoomPlaysToTheEnd(int door)
    {
        var vm = ThroughDoor("T1L8M001.WAD", 1, 3, 2, door);
        var run = new Runner { Log = _out.WriteLine };
        int lx0, lz0;
        switch (door)
        {
            case 8:
                (lx0, lz0) = (103121, 42212);
                run.Walk("102400,40000", "102400,36000")
                   .Boxes(new PsxBoxBot(93184, 15360, 0, 1, 9, 10, new[] { (4, 6), (7, 6), (6, 3) },
                       "4:5:W 3:5:S 3:4:S 3:3:E 6:5:E 7:5:E 8:5:S 7:8:S 7:7:W 6:7:W 5:7:W".Split(' ')))
                   .Walk("102400,36000", "102400,40000");
                break;
            case 9:
                (lx0, lz0) = (103235, 87110);
                run.Walk("102400,85000", "102400,81500")
                   .Boxes(new PsxBoxBot(93184, 64512, 0, 0, 10, 7, new[] { (3, 4), (4, 7), (5, 2), (6, 0), (6, 5), (7, 6), (8, 2), (9, 3) },
                       "5:5:S 5:4:S 5:3:W 6:2:S 4:3:S 4:2:S 3:3:W 4:1:S 2:3:N 2:4:N 2:5:N 2:6:N 6:1:E 4:0:W 7:1:E 8:1:E 8:6:N 8:7:W 7:7:W 9:1:S".Split(' ')))
                   .Walk("102400,81500", "102400,85000");
                break;
            default:
                (lx0, lz0) = (70434, 124162);
                run.Walk("71000,122000", "71000,119500")
                   .Boxes(new PsxBoxBot(64512, 101376, -2, -2, 9, 9, new[] { (0, 2), (0, 4), (1, 4), (2, 7), (3, 2), (4, 0), (4, 5), (5, 4), (5, 6), (7, 3), (7, 5) },
                       "6:3:S 6:6:N 6:7:W 5:7:W 6:2:S 6:1:S 4:1:W 6:0:E 3:1:W 2:1:W 1:1:S 1:3:E 2:3:E 3:3:E 2:5:N 2:6:W 1:6:W 0:6:N".Split(' ')))
                   .Walk("71000,119500", "71000,122000");
                break;
        }
        for (int k = 0; k < 3; k++) { PsxPad.Apply(vm, 0); vm.Frame(); }
        Assert.InRange(vm.Ram.S32(vm.ObjA + 0x34), lx0 - 1500, lx0 + 1500);
        Assert.InRange(vm.Ram.S32(vm.ObjA + 0x3C), lz0 - 1500, lz0 + 1500);
        bool praised = false;
        string next = RunToLevelChange(vm, run, 6000, out int f, v => praised |= P13PlayTests.Glyphs(v).Contains("pushedallthecauldrons"));
        _out.WriteLine($"door {door}: level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, praised {praised}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal("T1L3M002.WAD", next);
        Assert.Equal(door, GameOps.ByteFlag(vm, 0));
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L8M001, McGonagall's Transfiguration lesson and test room (P1.3 round 9). Started at the lesson's door
    /// destination 4 (22274,37653: "Transfiguration is the most complex and dangerous magic you'll learn at Hogwarts!").
    /// In the story McGonagall's classroom door in T1L4M002 (51200,67584) sends Harry here (see
    /// <see cref="Hp1Chapter4TransfigurationChainPlaysThrough"/>); this test enters through door 4 directly.
    /// The lesson (<see cref="PsxLessonBot"/>) sets bit flag 101; McGonagall takes Harry to the test room, where Cross
    /// casts at the statue ("TransfiguringVagueThing") and its timing game is answered by <see cref="PsxTransfigBot"/>:
    /// "Well done, Mr. Potter. Five points to Gryffindor! Now use the floating table to leave the class." The table (op 0xA6,
    /// ported for it) carries Harry up to the doorway (59392,26624 at y 5882), whose door leads to T1L3M008.
    /// </summary>
    [SkippableFact]
    public void Hp1TransfigurationLessonPlaysToTheEnd()
    {
        var vm = ThroughDoor("T1L8M001.WAD", 1, 3, 2, 4);
        var run = new Runner { Log = _out.WriteLine }
            .Lesson(vm, 101)
            .Walk("22512,37655,w3000")     // ends when McGonagall's cut scene puts Harry into the test room
            .Walk("64571,33218,w400")
            .Walk("63000,32500,h60,t59365:30784")
            .Walk("57027,34752,w800")      // ends when the transfigured statue's cut scene returns Harry
            .Walk("60500,31500", "59400,30500")
            .WaitUntil(v => v.LiveStrats().Any(s => BlockName(v, s) == "FloatingTable" && v.Ram.S32(s + 0x38) > 4600))
            .Walk("59100,28000", "59392,26900,w300,p8000")
            .Transfig(vm);
        string next = RunToLevelChange(vm, run, 7000, out int f);
        _out.WriteLine($"level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, flag 101 = {GameOps.BitFlag(vm, 101)}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal(1, GameOps.BitFlag(vm, 101));
        Assert.Equal("T1L3M008.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L3M008, the Great Hall (P1.3 round 9): a passage level. Six state-machine strats (block BFD86 "Loop! / CS
    /// Event!") each run only when byte flag 0 (the door Harry came through) equals their local 18; the matching one
    /// plays its cut scene of the hall (candles, Hub1Items) and leaves with <c>set_byte(0, local 19); op_201(local 17)</c>.
    /// Entries: 1 -> T1L2M001, 2 -> T1L1M001, 3 -> T1L4M001, 4 -> T1L4M005, 5 -> T1L1M009 (6 has no destination).
    /// Harry needs no input; Cross pages the text.
    /// </summary>
    [SkippableTheory]
    [InlineData(1, "T1L2M001.WAD")] [InlineData(2, "T1L1M001.WAD")] [InlineData(3, "T1L4M001.WAD")]
    [InlineData(4, "T1L4M005.WAD")] [InlineData(5, "T1L1M009.WAD")]
    public void Hp1GreatHallPassagePlaysToTheEnd(int door, string expected)
    {
        var vm = ThroughDoor("T1L3M008.WAD", 1, 1, 1, door);
        var run = new Runner { Log = _out.WriteLine }.Walk("43008,20480,w4000");
        string next = RunToLevelChange(vm, run, 3000, out int f);
        _out.WriteLine($"door {door}: level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal(expected, next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 chapter 4, the way into McGonagall's lesson (P1.3 round 9). T1L4M001's "TransfigLessonDoor" (14336,22528: door
    /// 2, level 0x8E = T1L4M002 door 1, locked once bit flag 101 is set) leads into T1L4M002 (the lesson timer runs).
    /// There Harry jumps two pits of collapsing platforms (tops 9629, then 5533; <c>Jumps</c>), takes the in-level door
    /// (6144,18432) -> (59392,96256) and reaches McGonagall's classroom door (51200,67584: level 0xB5 = T1L8M001, door 4;
    /// "LessonTimerMcG" carries the same 0xB5 / 4). T1L8M001 then runs the lesson and test room of
    /// <see cref="Hp1TransfigurationLessonPlaysToTheEnd"/> and leaves through the Great Hall T1L3M008 (door 3), whose
    /// passage cut scene hands over to T1L4M001 (door 2). Chained with the progress block carried as the game does.
    /// Needed var 0x6E (the cell's zone id; ported this round): as a constant 0 T1L4M002's MirrorCutscene ended the level
    /// at tick 469 after any entry.
    /// </summary>
    [SkippableFact]
    public void Hp1Chapter4TransfigurationChainPlaysThrough()
    {
        var vm = ThroughDoor("T1L4M002.WAD", 1, 4, 1, 1);
        var run = new Runner { Log = _out.WriteLine, FullStick = true }
            .Walk("6144,56000")
            .Jumps("6144,53500", "4096,47104", "8192,43008", "4096,38912", "8192,34816", "4096,30720", "6144,25500")
            .Walk("6144,19300,w200,p8000")
            .Walk("59392,90000")
            .Jumps("59392,89500", "59392,83968", "55296,81920", "51200,79872", "51200,74000")
            .Walk("51200,70000", "51200,68300,w300,p8000");
        string next = RunToLevelChange(vm, run, 3000, out int f);
        _out.WriteLine($"T1L4M002: level change to {next} (byte flag 0 = {GameOps.ByteFlag(vm, 0)}) at frame {f}");
        Assert.Equal("T1L8M001.WAD", next);
        Assert.Equal(4, GameOps.ByteFlag(vm, 0));

        var tr = Carried(vm, next);
        var run2 = new Runner { Log = _out.WriteLine }
            .Lesson(tr, 101)
            .Walk("22512,37655,w3000")
            .Walk("64571,33218,w400")
            .Walk("63000,32500,h60,t59365:30784")
            .Walk("57027,34752,w800")
            .Walk("60500,31500", "59400,30500")
            .WaitUntil(v => v.LiveStrats().Any(s => BlockName(v, s) == "FloatingTable" && v.Ram.S32(s + 0x38) > 4600))
            .Walk("59100,28000", "59392,26900,w300,p8000")
            .Transfig(tr);
        string next2 = RunToLevelChange(tr, run2, 7000, out int f2);
        _out.WriteLine($"T1L8M001: level change to {next2} (byte flag 0 = {GameOps.ByteFlag(tr, 0)}) at frame {f2}, flag 101 = {GameOps.BitFlag(tr, 101)}");
        Assert.Equal("T1L3M008.WAD", next2);

        var gh = Carried(tr, next2);
        string next3 = RunToLevelChange(gh, new Runner { Log = _out.WriteLine }.Walk("43008,20480,w4000"), 3000, out int f3);
        _out.WriteLine($"T1L3M008: level change to {next3} (byte flag 0 = {GameOps.ByteFlag(gh, 0)}) at frame {f3}, unported [{string.Join(",", vm.Missing.Keys.Concat(tr.Missing.Keys).Concat(gh.Missing.Keys))}]");
        Assert.Equal("T1L4M001.WAD", next3);
        Assert.Empty(vm.Missing);
        Assert.Empty(tr.Missing);
        Assert.Empty(gh.Missing);
    }
}
