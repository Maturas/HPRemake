using Psx.Formats.Strat;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>P1.3 (p1next): levels played to their end headless (muted, no Unity) with the waypoint autopilot.</summary>
public class P13PlayTests
{
    readonly ITestOutputHelper _out;
    public P13PlayTests(ITestOutputHelper o) => _out = o;

    /// <summary>The waypoints of HP1 T1L1M005 (the Nimbus 2000 room off the castle hub): Square at the west door of the
    /// round hall, the scripted walk into the trophy room, onto the pedestal to the broom; the pickup's dialogue runs and
    /// the level returns to the hub.</summary>
    public static readonly string[] Hp1M005 = { "26400,26612,w300,p8000", "10300,8000,w900,p4000" };

    internal static StratVm NewGame(PsxGame g, string wad)
    {
        // as PsxScene starts a level from the list: the new-game progress block (!0x3407C: lives 0x8000, previous level
        // 1,1,7 by !0x25F70) with the spell flags of the lessons before the level (P1.3 p1spell), then the level entry
        var (disc, dat) = PsxData.Require(g);
        var vm = new StratVm(StratGame.For(g), disc.ReadFile(disc.Find("/EURO1.GAM")));
        var w = new Psx.Formats.Wad.WadFile(wad, dat.Read(wad));
        vm.LoadLevel(w.Level);
        vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
        int t = wad[1] - '0', l = wad[3] - '0', m = int.Parse(wad.Substring(5, 3));
        PsxLevelFlow.NewGame(vm, t, l, m);
        GameOps.EnterLevel(vm, t, l, m);
        vm.SpawnMapActors();
        return vm;
    }

    /// <summary>The HP2 maps whose strats used the unported ops 0x68, 0xFE, 0x1EF, 0x1F2 (P1.3 survey) run 600 frames
    /// with the stick turning and Cross taps, with no unported op.</summary>
    [SkippableTheory]
    [InlineData("T1L1M003.WAD")] [InlineData("T1L1M004.WAD")] [InlineData("T1L1M005.WAD")] [InlineData("T1L1M009.WAD")]
    [InlineData("T1L2M008.WAD")] [InlineData("T1L2M009.WAD")] [InlineData("T1L6M003.WAD")] [InlineData("T1L9M003.WAD")]
    [InlineData("T1L9M004.WAD")] [InlineData("T1L9M005.WAD")] [InlineData("T1L9M007.WAD")] [InlineData("T1L9M008.WAD")]
    public void Hp2WorklistMapsRunWithoutUnportedOps(string wad)
    {
        var vm = P12LevelRuns.Boot(PsxGame.HP2, wad, out _);
        GameOps.EnterLevel(vm, wad[1] - '0', wad[3] - '0', int.Parse(wad.Substring(5, 3)));
        for (int f = 1; f <= 600 && PsxLevelFlow.Pending(vm, out _, out _, out _) == null; f++)
        {
            int seg = f / 60 % 4;
            var (lx, ly) = seg switch { 0 => (0x80, 0), 1 => (0, 0x80), 2 => (0x80, 0xFF), _ => (0xFF, 0x80) };
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, f % 25 == 0 ? PadBit.Cross : 0, lx, ly);
            vm.Frame();
        }
        _out.WriteLine($"{wad}: unported [{string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X")))}] vars [{string.Join(",", vm.MissingVars.Keys.Select(k => k.ToString("X")))}]");
        Assert.Empty(vm.Missing);
    }

    /// <summary>HP1 T1L2M004 (Hagrid's hut: the dragon eggs and Norbert's hatching): standing at the start with Cross
    /// tapped through the dialogue, the cut scenes run and the level hands over to the castle grounds T1L2M002.</summary>
    [SkippableFact]
    public void Hp1HagridsHutPlaysToTheEnd()
    {
        var vm = NewGame(PsxGame.HP1, "T1L2M004.WAD");
        var ap = new PsxAutopilot(new[] { "33159,31360,w3000,p4000" });
        string next = null;
        int f = 0, text = 0;
        for (f = 1; f <= 3000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            ap.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            if (vm.Text.Draws.Count > 0) text++;
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"level change to {next} at frame {f - 1}, text frames {text}");
        Assert.Equal("T1L2M002.WAD", next);
        Assert.True(text > 200);
        Assert.Empty(vm.Missing);
    }

    /// <summary>HP1 T1L1M004 route (P1.3 round 6): the start room's appearing platforms east to the door at
    /// (124928,18432), the door hop to (88064,55296), that room's platform chain (each platform appears when the one before
    /// is reached) to the ledge, where the cut scene takes Harry to Flitwick's classroom. Round 10: the platforms spin in yaw
    /// (op 0x63, read semantics) and carry Harry round while he rides them, so each platform waypoint stops short of its
    /// centre on the approach side and waits 20 frames (he overshot onto the floor with the old centre points).</summary>
    public static readonly string[] Hp1M004Route =
    {
        "96000,18432", "100352,18432", "104448,18432", "108544,18432", "112640,18432", "118000,18432", "124000,18432,w100,p8000",
        "94050,53051", "98304,53248", "98304,57344", "102400,57344", "102400,54400,w20", "105600,53248,w20", "106496,56300,w20",
        "109700,57344,w20", "117000,56000", "124000,55296,w100,p8000",
    };

    /// <summary>
    /// HP1 T1L1M004, the Charms class (P1.3 round 6): the route through the door hops and appearing platforms to Flitwick
    /// (<see cref="Hp1M004Route"/>), the Wingardium Leviosa lesson game "PotionLearner" answered by
    /// <see cref="PsxLessonBot"/> (pass: bit flag 100), then the levitation test in the hourglass room: Harry walks to the
    /// hourglass, holds Cross to levitate it, steers it onto its pedestal (the raised CharmingSkull spot at 35836,20793) and
    /// drops it with Triangle (<see cref="PsxLevitator"/>): "Well done! Five points to Gryffindor!", the door opens, the
    /// scene walks Harry out and the level hands over to the castle hub T1L1M001.
    /// </summary>
    [SkippableFact]
    public void Hp1CharmsClassPlaysToTheEnd()
    {
        var vm = NewGame(PsxGame.HP1, "T1L1M004.WAD");
        var route = new PsxAutopilot(Hp1M004Route);
        var lesson = new PsxLessonBot(vm) { Log = _out.WriteLine };
        Assert.True(lesson.Found && lesson.Hp1);
        var toHourglass = new PsxAutopilot(new[] { "29578,25500,w30" });
        var levitate = new PsxLevitator("CharmingSkull", 35836, 20793) { Log = _out.WriteLine };
        string next = null;
        int f, passed = -1, arrived = -1;
        for (f = 1; f <= 7000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            uint pad; int lx, ly;
            if (GameOps.BitFlag(vm, 100) == 0)
            {
                if (lesson.Hp1Phase(vm) == 0) route.Next(vm, out pad, out lx, out ly); else lesson.Next(vm, out pad, out lx, out ly);
            }
            else
            {
                if (passed < 0) passed = f;
                if (!toHourglass.Done) toHourglass.Next(vm, out pad, out lx, out ly);
                else if (!levitate.Arrived || f - arrived < 60) { levitate.Next(vm, out pad, out lx, out ly); if (levitate.Arrived && arrived < 0) arrived = f; }
                else { pad = f % 12 < 2 ? PadBit.Cross : 0; lx = ly = 0x80; }
            }
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"route waypoints {route.Reached}, answers {lesson.Answers}, lesson passed at frame {passed}, hourglass on the pedestal at frame {arrived}, level change to {next} at frame {f - 1}, unported [{string.Join(",", vm.Missing.Keys)}] vars [{string.Join(",", vm.MissingVars.Keys)}]");
        Assert.True(route.Reached >= Hp1M004Route.Length - 1);   // the ledge's cut scene takes Harry before the last one
        Assert.InRange(passed, 1, 4000);
        Assert.InRange(arrived, passed, 6000);
        Assert.Equal("T1L1M001.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L1M009, the Gryffindor common room (P1.3 round 6): a free-roam room (the students' Talk strats, the
    /// noticeboard, the wizard-card book page, chocolate frogs) whose only door, behind Harry's spawn at (32768,20480),
    /// leads back to the castle hub. Square at the door hands over to T1L1M001.
    /// </summary>
    [SkippableFact]
    public void Hp1CommonRoomExitsToTheHub()
    {
        var vm = NewGame(PsxGame.HP1, "T1L1M009.WAD");
        var ap = new PsxAutopilot(new[] { "32768,21300,w300,p8000" });
        string next = null;
        int f;
        for (f = 1; f <= 600 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            ap.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"level change to {next} at frame {f - 1}");
        Assert.Equal("T1L1M001.WAD", next);
        Assert.Empty(vm.Missing);
    }

    [SkippableFact]
    public void Hp1NimbusRoomPlaysToTheEnd()
    {
        var vm = NewGame(PsxGame.HP1, "T1L1M005.WAD");
        var ap = new PsxAutopilot(Hp1M005) { Log = _out.WriteLine };
        int moved = -1, textFrames = 0;
        string next = null;
        uint p0 = 0; int x0 = 0;
        for (int f = 1; f <= 1500 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            ap.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            uint p = vm.ObjA;
            if (p != 0 && p0 == 0) { p0 = p; x0 = vm.Ram.S32(p + 0x34); }
            if (p != 0 && moved < 0 && vm.Ram.S32(p + 0x34) != x0) moved = f;
            if (vm.Text.Draws.Count > 0) textFrames++;
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
            if (next != null) _out.WriteLine($"frame {f}: level change to {next}");
        }
        _out.WriteLine($"player moved from frame {moved}, text frames {textFrames}, waypoints {ap.Reached}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.InRange(moved, 1, 40);          // control from the level's frame 15 (var 0x78)
        Assert.True(ap.Reached >= 1);          // at the door (Square opens it; the scripted entry walks Harry to the broom)
        Assert.True(textFrames > 50);          // the pickup's dialogue
        Assert.Equal("T1L1M001.WAD", next);    // back to the castle hub
        Assert.Empty(vm.Missing);
    }
    /// <summary>
    /// HP1 T1L1M006, the wizard-cracker fight with Malfoy, Crabbe and Goyle (P1.3 p1spell). It needs no spell: Harry
    /// runs into crackers that have landed, carries them and throws them back with Cross (<see cref="PsxCrackerBot"/>).
    /// This depends on the secondary-anim end of !0x3534C (the carry anim follows the pick-up anim), which
    /// <c>StratVm.BlendAdvance</c> ports. Malfoy's hit points (local 27, 18) fall to 0 over the two phases and the
    /// level hands over to the next one (the boss strat's op 0x201).
    /// </summary>
    [SkippableFact]
    public void Hp1WizardCrackerFightPlaysToTheEnd()
    {
        var vm = NewGame(PsxGame.HP1, "T1L1M006.WAD");
        var bot = new PsxCrackerBot(vm) { Log = _out.WriteLine };
        string next = null;
        int f;
        for (f = 1; f <= 8000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            bot.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        int lives = vm.Ram.S32(0x80082980) >> 12;
        _out.WriteLine($"level change to {next} at frame {f - 1}, pickups {bot.Pickups}, lives {lives}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.True(bot.Pickups >= 6);
        Assert.True(lives > 0);
        Assert.Equal("T1L3M008.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP2 PS1 T1L7M003 (the Herbology lesson; P1.3 p1spell), the first HP2 PS1 level played start to finish: the lesson
    /// button game "LessonGameLearner" answered by <see cref="PsxLessonBot"/> (the expected button is the strat's local
    /// 52), Cross paging the dialogue. Passing sets byte flag 36 to 2 and the scene moves Harry to the greenhouse
    /// corridor; the autopilot walks him to the exit door (map 177), and the level hands over to T1L7M007.
    /// </summary>
    [SkippableFact]
    public void Hp2HerbologyLessonPlaysToTheEnd()
    {
        var vm = NewGame(PsxGame.HP2, "T1L7M003.WAD");
        var bot = new PsxLessonBot(vm);
        Assert.True(bot.Found);
        var ap = new PsxAutopilot(new[] { "30720,101400,w600,p8000" });
        int sx = int.MinValue, sz = 0, left = -1, f;
        string next = null;
        for (f = 1; f <= 5000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            uint pl = vm.ObjA, pad; int lx, ly;
            if (pl != 0 && f == 400) { sx = vm.Ram.S32(pl + 0x34); sz = vm.Ram.S32(pl + 0x3C); }
            if (left < 0 && sx != int.MinValue && pl != 0 && Math.Abs(vm.Ram.S32(pl + 0x34) - sx) + Math.Abs(vm.Ram.S32(pl + 0x3C) - sz) > 5000) left = f;
            if (left > 0) ap.Next(vm, out pad, out lx, out ly); else bot.Next(vm, out pad, out lx, out ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"answers {bot.Answers}, lesson over at frame {left}, byte flag 36 = {GameOps.ByteFlag(vm, 36)}, level change to {next} at frame {f - 1}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.Equal(2, GameOps.ByteFlag(vm, 36));
        Assert.InRange(left, 1, 4000);
        Assert.Equal("T1L7M007.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// HP1 T1L2M001 route (P1.3 round 7): from the castle steps through the west door (22528,26624) to the lesson-timer
    /// corridor, then the ZapPushable block room: each of the four blocks moves only along x into the middle column (locals
    /// 12..15), pushed by the charged zap (Cross held 40 frames, released; "t" R1-cycles the auto target onto the block):
    /// the medium and the big one from the west, the small and the other big one from the east. In the middle they make a
    /// staircase (tops about 3.6k, 4.1k, 5.1k, 6.2k) up to the ledge; the door at its far end (88064,51200) and the cut
    /// scene behind it take Harry into Sprout's greenhouse.
    /// </summary>
    public static readonly string[] Hp1L2M001Route =
    {
        "23400,26624,w100,p8000", "88064,18000", "84000,20000", "79800,24000", "79600,26624", "81300,26624,h40,w30,t83968:26624",
        "80900,30000", "80900,33000", "81300,34816,h40,w30,t83968:34816", "80900,30000", "80800,24000", "84000,20000",
        "94300,21000", "96000,22528", "94700,22528,h40,w30,t92160:22528", "96000,26000", "96000,30720", "94700,30720,h40,w30,t92160:30720",
        "94300,21000", "88064,19000", "88064,22528", "88064,26624", "88064,30720", "88064,34816", "88064,40000", "88064,50500,w100,p8000",
    };

    /// <summary>
    /// HP1 T1L2M001, the castle grounds with the Herbology lesson (P1.3 round 7): the block-room route
    /// (<see cref="Hp1L2M001Route"/>; the zap moves blocks only since 0x1E8 spawns at the list tail), Sprout's Incendio
    /// lesson ("PotionLearner", answered by <see cref="PsxLessonBot"/>; pass: bit flag 103), then the test: Cross casts
    /// Incendio at the Bouncing Bulb by the door; the cast sends it event 0x1F5, the bulb runs its spell-power ring and
    /// <see cref="PsxRingBot"/> hits the five symbols: "Excellent, Harry! Five points to Gryffindor!". The bulb's door leads
    /// back to the courtyard, and the front door hands over to the castle hub T1L1M001.
    /// </summary>
    [SkippableFact]
    public void Hp1HerbologyLessonPlaysToTheEnd()
    {
        var vm = NewGame(PsxGame.HP1, "T1L2M001.WAD");
        var route = new PsxAutopilot(Hp1L2M001Route);
        var lesson = new PsxLessonBot(vm);
        var ring = new PsxRingBot(vm) { Log = _out.WriteLine };
        Assert.True(lesson.Found && lesson.Hp1 && ring.Found);
        var after = new PsxAutopilot(new[] { "130000,25000,w300,p4000", "129150,22500,w100,p8000", "31000,16000", "30720,11000,w300,p8000" });
        string next = null;
        int f, passed = -1, praised = -1;
        for (f = 1; f <= 8000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            uint pad; int lx, ly;
            if (GameOps.BitFlag(vm, 103) == 0)
            {
                if (lesson.Hp1Phase(vm) == 0) route.Next(vm, out pad, out lx, out ly); else lesson.Next(vm, out pad, out lx, out ly);
            }
            else
            {
                if (passed < 0) passed = f;
                after.Next(vm, out pad, out lx, out ly);
                if (ring.Next(vm, out uint rp)) { pad = rp; lx = ly = 0x80; }
            }
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            if (praised < 0 && passed > 0 && Glyphs(vm).Contains("FivepointstoGryffindor")) praised = f;
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"route waypoints {route.Reached}, lesson answers {lesson.Answers}, passed at frame {passed}, ring presses {ring.Presses}, praised at frame {praised}, level change to {next} at frame {f - 1}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.InRange(passed, 1, 4000);
        Assert.True(ring.Presses >= 5);
        Assert.InRange(praised, passed, 6000);
        Assert.Equal("T1L1M001.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>The drawn text of this frame as characters (the HUD/box glyph codes; spaces are not drawn).</summary>
    internal static string Glyphs(StratVm vm)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var d in vm.Text.Draws) sb.Append(d.Code >= 96 ? (char)(d.Code + 1) : (char)d.Code);
        return sb.ToString();
    }

    /// <summary>A level started from the list gets the spell flags of the HP1 lessons before it (P1.3 p1spell).</summary>
    [SkippableFact]
    public void LevelListStartHasTheEarlierLessonsSpellFlags()
    {
        var vm = NewGame(PsxGame.HP1, "T1L3M005.WAD");
        Assert.Equal(1, GameOps.BitFlag(vm, 100));
        Assert.Equal(1, GameOps.BitFlag(vm, 103));
        Assert.Equal(1, GameOps.BitFlag(vm, 102));
        Assert.Equal(0, GameOps.BitFlag(vm, 101));
        var first = NewGame(PsxGame.HP1, "T1L1M004.WAD");
        Assert.Equal(0, GameOps.BitFlag(first, 100));
    }

    /// <summary>
    /// The player's spell cast (P1.3 p1spell), HP1 castle hub T1L1M001 after the charms lesson (bit flag 100 set as a
    /// save would have it): Harry waits out the hub's entry cut scene and Dumbledore's talk (Cross pages it; the
    /// targeting is off while the cut-scene step var 0x89 is non-zero), walks up to the charming skull at the west wall,
    /// and Cross casts. The cast path: SpellTarget puts the skull in global 59 (type bit 0x200, spell bit 0x1000 of
    /// var 0x1A not in the disabled mask global 61); the player strat, with Cross held on the ground and global 59 set,
    /// enters its cast state 0x5000 (local 12), and about 70 ticks later a "SpellEffect" strat appears on the skull.
    /// Without a target Cross jumps.
    /// </summary>
    [SkippableFact]
    public void Hp1CharmSpellHitsTheHubSkull()
    {
        var vm = NewGame(PsxGame.HP1, "T1L1M001.WAD");
        GameOps.SetBitFlag(vm, 100, 1);
        var ap = new PsxAutopilot(new[] { "100400,12900,w850,p4000", "97300,9300,w200,p4000" });
        int castFrame = -1, effectFrame = -1;
        var seen = new HashSet<uint>(vm.LiveStrats());
        for (int f = 1; f <= 1700 && effectFrame < 0; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            ap.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            uint p = vm.ObjA;
            if (castFrame < 0 && p != 0 && vm.Ram.S32(vm.Ram.U32(p + 8) + 12 * 4) == 0x5000) castFrame = f;
            var live = vm.LiveStrats().ToList();
            foreach (var s in live)
            {
                if (!seen.Add(s)) continue;
                long dx = vm.Ram.S32(s + 0x34) - 95809, dz = vm.Ram.S32(s + 0x3C) - 9249;
                if (castFrame > 0 && dx * dx + dz * dz < 300 * 300 && vm.Ram.S32(s + 0x38) > 1000) effectFrame = f;
            }
            seen.IntersectWith(live);
        }
        _out.WriteLine($"cast state from frame {castFrame}, effect on the skull at frame {effectFrame}, unported [{string.Join(",", vm.Missing.Keys)}]");
        Assert.InRange(castFrame, 1200, 1500);
        Assert.InRange(effectFrame - castFrame, 40, 120);
        Assert.Empty(vm.Missing);
    }
}
