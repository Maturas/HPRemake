using Psx.Formats.Strat;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>
/// P1.3 (p1hp2): HP2 PS1 played headless in story order from a new game, each level carrying the progress block of the
/// one before (as <c>PsxScene</c> does on a level change). Each level is driven by a <see cref="PsxScript"/> (waypoints,
/// waits on dialogue, the minigame bots of <c>PsxHp2Bots</c>; none of them the original) and must hand over to the next
/// story level with no unported op.
/// </summary>
public sealed class Hp2StoryChain
{
    /// <summary>(level WAD, its script, frame limit, the level it must hand over to).</summary>
    public static readonly (string wad, string[] script, int frames, string next)[] Levels =
    {
        // 0 the Storyteller room: the year-two story pages, paged with Cross
        ("T1L1M007.WAD", new[] { "!wait,100000" }, 5000, "T1L2M001.WAD"),
        // 1 The Burrow: the Knockback Jinx (charged, at the auto target) pushes the two crates to the house wall, Ron
        // shows the climb; up the small crate, over the gap to the porch roof (auto jump) and in at the attic window
        ("T1L2M001.WAD", new[] { "16000,36000", "20000,30000", "24576,29000,h40,w60,t24576:24576", "17000,29000", "20480,30000,h40,w60,t20480:26624",
            "19086,24554,w1000", "20480,22500", "20480,20480", "24576,20600", "30500,20200", "34816,19700,w300" }, 7000, "T1L2M003.WAD"),
        // 2 Ghoul in the Attic: catch the pipes with the chest
        ("T1L2M003.WAD", new[] { "!pipes" }, 8000, "T1L2M001.WAD"),
        // 3 The Burrow again: Ron's way to the gate (door hop to the north yard), into the shed enclosure, the charged
        // jinx breaks the barrel in the gateway, Square at the gate
        ("T1L2M001.WAD", new[] { "30000,26000", "22752,25012", "22091,20698", "21577,17239", "19905,15160", "18700,14336,w200,p8000",
            "84000,61000", "81500,58000", "82500,54000", "88064,43000,h60,w40,t88064:38912", "88064,39100,w200,p8000" }, 5000, "T1L2M007.WAD"),
        // 4 The Burrow part 2: Ron's way east to the door at Mr Weasley's yard (Ginny and the Puffskein on the way); the
        // Puffskein card scene takes Harry back east; again through the door; from the north strip Wingardium Leviosa
        // slides the three junk crates (each bound to its own lane along z) onto the rocks: the de-gnoming gloves; the
        // garden gate
        ("T1L2M007.WAD", new[] { "105263,31115", "110554,28635", "113127,23613", "115632,18753", "117709,14915", "120883,14508", "126092,15159",
            "129643,16523", "131517,18500", "131358,23725", "134139,27056", "134900,26900,w200,p8000", "@Here'saFamous", "!wait,200",
            "129643,16523", "131517,18500", "131358,23725", "134139,27056", "134900,26900,w200,p8000", "!wait,100", "17000,81300",
            "!lev2,CharmableBox,*,69000,2", "24400,81500", "!lev2,CharmableBox,*,69000,0", "@sleep", "30000,82500", "37500,83968,w300,p8000" }, 10000, "T1L2M004.WAD"),
        // 5 De Gnoming!: five run-ups and throws (the score does not gate the story)
        ("T1L2M004.WAD", new[] { "@Tap", "!gnome,800" }, 8000, "T1L2M007.WAD"),
        // 6 The Burrow part 2 again: Fred offers a wizard duel
        ("T1L2M007.WAD", new[] { "!wait,100000" }, 3000, "T1L9M008.WAD"),
        // 7 The Burrow duelling arena: two duels with Fred (the second with Special Jinxes)
        ("T1L9M008.WAD", new[] { "!duel" }, 9000, "T1L2M008.WAD"),
        // 8 The Burrow part 3 (find Ginny): the start yard's door to the middle area; the washing machine (WashingMachine2)
        // by the raised lawn's west edge takes three charged jinxes (local 6 9 -> 0, sets its flag 204); defeated it can be
        // levitated: dropped against the edge it is the step up onto the lawn. Across the lawn to the east yard, the rock
        // onto the pressure pad opens the portcullis; through the door to the south yard, the second rock onto its pad
        // opens the exit
        ("T1L2M008.WAD", new[] { "43008,47104", "44032,46080", "44032,39936", "34816,30720", "35840,29696", "35840,27648", "32768,24576",
            "41984,15360", "43008,16384", "47104,16384", "48128,15360", "52224,15360", "55296,18432,w200,p8000",
            "103500,43052", "!jinx,4,45", "!lev2,WashingMachine2,107700,43039", "105800,43026", "106300,43026", "109500,43026",
            "112000,40000", "118000,32500", "128500,32000", "133500,32300", "137000,34000", "138500,33000", "140500,35000",
            "!lev2,CharmableRock,141312,38912,1", "!wait,60", "146000,38912", "149504,38912,w200,p8000",
            "112640,93000", "!lev2,CharmableRock,116736,83968,1", "!wait,60", "111264,92624", "109216,90576", "109216,88528",
            "107168,86480", "107168,85456", "109216,83408", "109216,79312", "116384,72144,w200,p8000" }, 6000, "T1L2M009.WAD"),
        // 9 The Burrow, the river garden (find Ginny): a chocolate frog from the barrel by the start; the washing machine
        // (local 6 = 10, it throws at Harry: quick jinxes with a dodge between them) defeated and levitated onto pad 205
        // (spells are refused only while Harry stands on a pad: op 0x1E3); the west door; room 1's frog barrel and the
        // barrel in the west doorway (flag 254); the river garden's frog barrel, the bridge lawnmower jinxed, the mower
        // corridor (jinxed as they come), the rock onto pad 255; the door to the south-west yard, the tree jinxed into the
        // river (the bridge), the plant pot onto pad 210, the portcullis door to Ginny; the jinxed Puffskein spits out the
        // Remembrall -> "Diagon Alley!"
        ("T1L2M009.WAD", Hp2Story09, 9000, "T1L2M006.WAD"),
        // 10 the Floo slide (with the ground slope's downhill push, p1hp2d): pure pursuit of the point 2000 on along the
        // bean trail (ordered by height: the chute only descends), the drift counter-steered (gain 2.5) -> the storyteller
        // room, no heart lost
        ("T1L2M006.WAD", new[] { "!slide,ABean,no,P2000:2.5" }, 3500, "T1L1M007.WAD"),
        // 11 the Storyteller room: Diagon Alley told as story pages (Malfoy at Borgin and Burkes, Lockhart, Lucius and
        // Ginny's book), Cross pages them -> the flying car
        ("T1L1M007.WAD", new[] { "!wait,100000" }, 5000, "T1L1M003.WAD"),
        // 12 the flying car: PsxCarBot along the track (boosts keep it ahead of the train; the obstacles' contact spheres
        // dodged: a tunnel light hurts at one side of the tube, the middle is safe) -> T1L1M004
        ("T1L1M003.WAD", new[] { "!car" }, 6000, "T1L1M004.WAD"),
        // 13 the flying car, second track ("Collect the Pickups to repair some of the damage"; low barriers too) -> T1L1M005
        ("T1L1M004.WAD", new[] { "!car" }, 6000, "T1L1M005.WAD"),
    };

    static string[] Hp2Story09 => new[]   // a property: the Levels initializer above runs first
    {
        "102800,32300", "!jinxat,102336,33785", "102336,33785", "!wait,40",
        "95000,21000", "101000,20000", "101000,15500", "101000,12000", "99500,12000",
        "!jinx,2,10", "99500,14500", "!jinx,2,10", "99500,9500", "!jinx,2,10", "99500,14500", "!jinx,2,10", "99500,9500",
        "!jinx,2,10", "99500,14500", "!jinx,2,10", "99500,9500",
        "!wait,60", "!lev2,WashingMachine2,92160,10240,1", "!wait,60", "90000,12500", "86000,11000", "83968,10240,w200,p8000", "!wait,30",
        "86000,96000", "86000,90500", "!jinxat,88064,88064", "88064,88064", "!wait,40",
        "84000,90000", "83500,84000", "81600,83968", "!jinx,1,40", "!wait,40", "79872,83968,w200,p8000", "!wait,30",
        "44500,147000", "46500,140000", "46000,134000", "42000,127000", "38000,124500", "37300,123100",
        "!jinxat,35137,123072", "!jinxat,35137,123072", "35137,123072", "!wait,40",
        "42000,127000", "46000,129400", "50000,129400", "!jinx,2,40", "60000,129400", "69500,129000", "69500,112000",
        "!guard,LawnMower,6000,600,82000,111000", "!guard,LawnMower,6000,400,82000,118000", "!guard,LawnMower,6000,400,83000,124000",
        "!guard,LawnMower,6000,600,100000,124000", "!lev2,CharmableRock,104448,124928", "!wait,60",
        "!guard,LawnMower,6000,600,89000,126500", "88064,129024,w200,p8000",
        "!guard,LawnMower,5000,800,62000,46000", "!guard,LawnMower,5000,400,62000,55296", "59500,55296", "!jinx,2,40", "!wait,60",
        "50000,55296", "40000,54000", "!lev2,CharmablePlantPot,34816,51200", "!wait,60",
        "33000,53300", "28500,53000", "27500,51200", "26624,51200,w200,p8000", "@spitit", "!wait,100", "116000,87000",
        "!guard,PuffskeinThatSpitsOutRememberall,9000,600", "!wait,100000",
    };

    readonly Dictionary<int, (string next, byte[] carry, int frame, string missing)> _done = new();

    public static StratVm Boot(string wad, byte[] carry)
    {
        var (disc, dat) = PsxData.Require(PsxGame.HP2);
        var vm = new StratVm(StratGame.For(PsxGame.HP2), disc.ReadFile(disc.Find("/EURO1.GAM")));
        var w = new Psx.Formats.Wad.WadFile(wad, dat.Read(wad));
        vm.LoadLevel(w.Level);
        vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
        int t = wad[1] - '0', l = wad[3] - '0', m = int.Parse(wad.Substring(5, 3));
        if (carry == null) PsxLevelFlow.NewGame(vm, t, l, m);
        PsxLevelFlow.Restore(vm, carry);
        GameOps.EnterLevel(vm, t, l, m);
        vm.SpawnMapActors();
        return vm;
    }

    /// <summary>Plays level <paramref name="i"/> of <see cref="Levels"/> (and the ones before it, once).</summary>
    public (string next, byte[] carry, int frame, string missing) Play(int i, Action<string> log = null)
    {
        lock (_done)
        {
            if (_done.TryGetValue(i, out var r)) return r;
            byte[] carry = i == 0 ? null : Play(i - 1).carry;
            var (wad, steps, frames, _) = Levels[i];
            var vm = Boot(wad, carry);
            var script = new PsxScript(steps) { Log = log };
            string next = null;
            int f;
            for (f = 1; f <= frames && next == null; f++)
            {
                PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
                script.Next(vm, out uint pad, out int lx, out int ly);
                vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
                PsxPad.Apply(vm, pad, lx, ly);
                vm.Frame();
                next = PsxLevelFlow.Pending(vm, out _, out _, out _);
            }
            r = (next, next == null ? null : PsxLevelFlow.Carry(vm), f - 1, string.Join(",", vm.Missing.Keys.Select(k => k.ToString("X"))));
            // env HP2CARRY=<dir>: the progress block each level hands over (for psxvm story's "c:<file>" variant)
            if (r.carry != null && Environment.GetEnvironmentVariable("HP2CARRY") is string dir)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"{i:00}_{wad.Replace(".WAD", "")}_{next.Replace(".WAD", "")}.carry"), r.carry);
            }
            _done[i] = r;
            return r;
        }
    }
}

public class P13Hp2StoryTests : IClassFixture<Hp2StoryChain>
{
    readonly ITestOutputHelper _out;
    readonly Hp2StoryChain _chain;
    public P13Hp2StoryTests(Hp2StoryChain chain, ITestOutputHelper o) { _chain = chain; _out = o; }

    void Level(int i)
    {
        PsxData.Require(PsxGame.HP2);
        var (wad, _, _, want) = Hp2StoryChain.Levels[i];
        var (next, _, frame, missing) = _chain.Play(i, _out.WriteLine);
        _out.WriteLine($"{i} {wad}: level change to {next} at frame {frame}, unported [{missing}]");
        Assert.Equal(want, next);
        Assert.Equal("", missing);
    }

    [SkippableFact] public void Hp2Story00StorytellerRoom() => Level(0);
    [SkippableFact] public void Hp2Story01BurrowCratesToTheAtticWindow() => Level(1);
    [SkippableFact] public void Hp2Story02GhoulInTheAttic() => Level(2);
    [SkippableFact] public void Hp2Story03BurrowToTheShedGate() => Level(3);
    [SkippableFact] public void Hp2Story04BurrowJunkAndGloves() => Level(4);
    [SkippableFact] public void Hp2Story05DeGnoming() => Level(5);
    [SkippableFact] public void Hp2Story06BurrowFredsDuelOffer() => Level(6);
    [SkippableFact] public void Hp2Story07BurrowDuels() => Level(7);
    [SkippableFact] public void Hp2Story08BurrowFindGinny() => Level(8);
    [SkippableFact] public void Hp2Story09BurrowRiverGardenRemembrall() => Level(9);
    [SkippableFact] public void Hp2Story10FlooSlide() => Level(10);
    [SkippableFact] public void Hp2Story11StorytellerDiagonAlley() => Level(11);
    [SkippableFact] public void Hp2Story12FlyingCar() => Level(12);
    [SkippableFact] public void Hp2Story13FlyingCarSecondTrack() => Level(13);

    /// <summary>
    /// HP2 T1L1M006, the cut scene of the second attack ("There has been another attack"), started from the level list
    /// (a new-game progress block, not the story chain): Cross pages the dialogue and the level hands over to T1L4M005.
    /// </summary>
    [SkippableFact]
    public void Hp2AttackCutSceneHandsOverToTheCastle()
    {
        var vm = Hp2StoryChain.Boot("T1L1M006.WAD", null);
        var script = new PsxScript(new[] { "!wait,100000" });
        string next = null; int f; string seen = "";
        for (f = 1; f <= 4000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            script.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"level change to {next} at frame {f - 1}; text {script.Seen.Length} glyphs");
        Assert.Contains("anotherattack", script.Seen);
        Assert.Equal("T1L4M005.WAD", next);
        Assert.Empty(vm.Missing);
    }

    /// <summary>
    /// P1.3 (p1hp2b): death. HP2 T1L2M006 (the Floo slide) left alone: Harry falls off the chute again and again; each
    /// fall costs a heart (op 0xBE, var 111) and the player strat puts him back (+0xEFB50). With the last heart op 0xBE
    /// asks for game over; after the fade the game-over mode restores the checkpoint block op 0x86 saved at the level
    /// start, raises the hearts to 6 and (Continue) loads the same level again.
    /// </summary>
    [SkippableFact]
    public void Hp2LosingAllHeartsRestartsTheLevel()
    {
        var vm = Hp2StoryChain.Boot("T1L2M006.WAD", null);
        var script = new PsxScript(new[] { "!wait,100000" });
        string next = null; int f, minHearts = 99;
        for (f = 1; f <= 5000 && next == null; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            script.Next(vm, out uint pad, out int lx, out int ly);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, pad, lx, ly);
            vm.Frame();
            minHearts = Math.Min(minHearts, vm.Ram.S32(0x80082980) >> 12);
            next = PsxLevelFlow.Pending(vm, out _, out _, out _);
        }
        _out.WriteLine($"{next} at frame {f - 1}, restart {PsxLevelFlow.IsRestart(vm)}, hearts {vm.Ram.S32(0x80082980) >> 12} (lowest {minHearts})");
        Assert.Equal("T1L2M006.WAD", next);
        Assert.True(PsxLevelFlow.IsRestart(vm));
        Assert.Equal(0, minHearts);
        Assert.Equal(0x6000, vm.Ram.S32(0x80082980));
        Assert.Empty(vm.Missing);
        // the restarted level runs from its start again with the restored block
        var again = Hp2StoryChain.Boot(next, PsxLevelFlow.Carry(vm));
        for (int k = 0; k < 60; k++) { PsxPad.Apply(again, 0); again.Frame(); }
        Assert.Equal(6, again.Ram.S32(0x80082980) >> 12);
        Assert.Empty(again.Missing);
    }

    /// <summary>Op 0x87 (HP1 !0x42080, HP2 !0x47B1C): the checkpoint block back, and the restart request.</summary>
    [SkippableFact]
    public void Op87RestoresTheCheckpointAndRestarts()
    {
        foreach (var (g, wad) in new[] { (PsxGame.HP1, "T1L1M001.WAD"), (PsxGame.HP2, "T1L4M001.WAD") })
        {
            var vm = P12LevelRuns.Boot(g, wad, out _);
            uint s = vm.LiveStrats().First();
            vm.Ext[0x86 - 0x45](vm, s);
            int flags = GameOps.ByteFlag(vm, 70);
            GameOps.SetByteFlag(vm, 70, flags + 1);
            vm.Ext[0x87 - 0x45](vm, s);
            Assert.Equal(flags, GameOps.ByteFlag(vm, 70));
            Assert.Equal(PsxLevelFlow.Restart, vm.Ram.U32(MiscOps4.ModeRequest));
            Assert.True(PsxLevelFlow.IsRestart(vm));
        }
    }

    /// <summary>P1.3 (p1hp2c): HP2 op 0x63 (!0x441E8) is rot.y -= v, op 0x67 (!0x44240) rot.x += v (the flying car's turns).</summary>
    [SkippableFact]
    public void Hp2Op63TurnsYawAndOp67Pitch()
    {
        var vm = Hp2StoryChain.Boot("T1L1M003.WAD", null);
        uint s = vm.LiveStrats().First();
        vm.Ram.W32(s + 0x24, 0); vm.Ram.W32(s + 0x28, 0x100000); vm.Ram.W32(s + 0x2C, 0);
        vm.Push(s, 0x400000); vm.Ext[0x63 - 0x45](vm, s);
        Assert.Equal(0xD00000, vm.Ram.S32(s + 0x28));
        vm.Push(s, 0x200000); vm.Ext[0x67 - 0x45](vm, s);
        Assert.Equal(0x200000, vm.Ram.S32(s + 0x24));
        Assert.Equal(0, vm.Ram.S32(s + 0x2C));
    }

    /// <summary>Op 0x6C (HP1 !0x39B14, HP2 !0x3EEB4, the same shape): pitch toward a point by at most max per call.</summary>
    [SkippableFact]
    public void Op6CPitchesTowardThePoint()
    {
        var vm = Hp2StoryChain.Boot("T1L2M008.WAD", null);
        uint s = vm.LiveStrats().First();
        Assert.NotEqual(0u, s);
        vm.Ram.W32(s + 0x24, 0);
        int x = vm.Ram.S32(s + 0x34), y = vm.Ram.S32(s + 0x38), z = vm.Ram.S32(s + 0x3C);
        // a point straight above: pitch 0x400 (a quarter turn), so rot.x turns toward 0x1000000 - 0x400000 = -0x400000
        vm.Push(s, x); vm.Push(s, y + 4096); vm.Push(s, z); vm.Push(s, 0x100000);
        vm.Ext[0x6C - 0x45](vm, s);
        Assert.Equal(0xF00000, vm.Ram.S32(s + 0x24));   // clamped to max 0x100000 per call
        for (int i = 0; i < 4; i++) { vm.Push(s, x); vm.Push(s, y + 4096); vm.Push(s, z); vm.Push(s, 0x100000); vm.Ext[0x6C - 0x45](vm, s); }
        Assert.Equal(0xC00000, vm.Ram.S32(s + 0x24));
    }
}
