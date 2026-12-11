using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content12 (H3.21): the night after the Shrieking Shack (H3.md §3 H3.7), in story order — HP3_WhompingWillow
/// (8710DemEncAIntro, GState085) → HP3_DementorBattle (the Dementors at the lake) → HP3_Infirmary → HP3_Adv6Paddock →
/// HP3_DementorBattle again → HP3_DarkTower.
/// </summary>
public class Hp3NightTests
{
    readonly ITestOutputHelper _o;
    public Hp3NightTests(ITestOutputHelper o) { _o = o; }

    /// <summary>HP3_WhompingWillow as 8700ADV5AtShack's ONEXIT loads it (GState085): its level-start scene
    /// 8710DemEncAIntro (the werewolf, Pettigrew's escape) plays and its ONEXIT travels to HP3_DementorBattle.</summary>
    [SkippableFact]
    public void Willow_085_PlaysToTheDementorBattle()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_WhompingWillow", "GSTATE085");
        r.Idle(60 * 120, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}; {r.Where}");
        Assert.True(r.Played("8710DemEncAIntro"), "the Willow opens with 8710DemEncAIntro");
        Assert.StartsWith("HP3_DementorBattle", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>HP3_DementorBattle at GState085 (the lake, first visit): 8710DemEncAIntroPARTTWO (Harry by Sirius; its end
    /// triggers DementorBoss → DementorManager1, waves of DementorBossBattleOne); Harry fights them by input with
    /// full-charge Patronuses (Hp3Adv2Tests.FightBoggarts) until the waves are done → DemEncAExit (CutSceneTrigger1 →
    /// 8730DemEncAExitPARTONE, ONEXIT ChangeLevel HP3_Infirmary).</summary>
    [SkippableFact]
    public void DementorBattleA_085_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_DementorBattle", "GSTATE085");
        Assert.True(r.Played("8710DemEncAIntroPARTTWO"), "the lake opens with 8710DemEncAIntroPARTTWO");
        var dm = (DementorManager)r.w.FindActor("DementorManager1");
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} manager started {dm.bStarted}: {r.Where} health {r.Hero?.Health}");
        var log = new List<string>();
        Hp3Adv2Tests.FightBoggarts(r, "DementorBossBattleOne", 60 * 300, () => r.Played("8730DemEncAExitPARTONE") || Hp3Game.PendingTravel(r.w) != null, log);
        foreach (var l in log) _o.WriteLine(l);
        r.Idle(60 * 120, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}; {r.Where} health {r.Hero?.Health}");
        Assert.True(r.Played("8730DemEncAExitPARTONE"), "the waves done → DemEncAExit → 8730DemEncAExitPARTONE");
        Assert.StartsWith("HP3_Infirmary", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("GSTATE090", r.w.Level.CurrentGameState?.ToUpperInvariant());
    }

    /// <summary>HP3_DementorBattle at GState090 (the lake again, after the paddock's flyaway): 9100DemEncBIntro (Harry
    /// across the lake; DementorManager0, waves of DementorBossBattleTwo, the last a finale wave); Harry fights them by
    /// input with full-charge Patronuses → DemEncBExit (CutSceneTrigger0 → 9120DemEncBExit, ONEXIT ChangeLevel
    /// hp3_darktower).</summary>
    [SkippableFact]
    public void DementorBattleB_090_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_DementorBattle", "GSTATE090");
        Assert.True(r.Played("9100DemEncBIntro"), "the second visit opens with 9100DemEncBIntro");
        var log = new List<string>();
        Hp3Adv2Tests.FightBoggarts(r, "DementorBossBattleTwo", 60 * 400, () => r.Played("9120DemEncBExit") || Hp3Game.PendingTravel(r.w) != null, log);
        foreach (var l in log) _o.WriteLine(l);
        r.Idle(60 * 120, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}; {r.Where} health {r.Hero?.Health}");
        Assert.True(r.Played("9120DemEncBExit"), "the waves done → DemEncBExit → 9120DemEncBExit");
        Assert.StartsWith("hp3_darktower", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>HP3_DarkTower as 9120DemEncBExit loads it (GState090): 9200ADV7FlyTowrExit (Sirius freed from the tower on
    /// Buckbeak) plays and travels back to HP3_InsideHub (its SetGameState GState090).</summary>
    [SkippableFact]
    public void DarkTower_090_PlaysToTheCastle()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_DarkTower", "GSTATE090");
        r.Idle(60 * 180, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}; state {r.w.Level.CurrentGameState}; {r.Where}");
        Assert.True(r.Played("9200ADV7FlyTowrExit"), "the tower opens with 9200ADV7FlyTowrExit");
        Assert.StartsWith("HP3_InsideHub", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The Inside Hub's GState090 visit (from 9200ADV7FlyTowrExit) by input: LevelStart → 9210TaskFinalExams;
    /// Harry walks (the navigation network's path) to the exams' trigger (CutSceneTrigger13 → 9240RonExamIntroPt1:
    /// SetGameState GState100, ChangeLevel HP3_FA1Ron).</summary>
    [SkippableFact]
    public void Hub090_PlaysToTheFinalExamsByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", "GSTATE090");
        Assert.True(r.Played("9210TaskFinalExams"), "the hub opens with 9210TaskFinalExams");
        _o.WriteLine($"after 9210: {r.Where}");
        var trig = r.w.Actors.OfType<CutSceneTrigger>().First(t => t.Event == "9240RonExamIntroPt1");
        Hp3InsideHubTests.NavWalk(r, trig, 60 * 200, "reach the exams", () => r.Playing("9240RonExamIntroPt1") || Hp3Game.PendingTravel(r.w) != null);
        r.Idle(60 * 180, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"exams: {r.Where}; state {r.w.Level.CurrentGameState}; travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes)}");
        Assert.True(r.Played("9240RonExamIntroPt1"));
        Assert.Equal("GState100", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_FA1Ron", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>HP3_Infirmary as 8730DemEncAExitPARTONE loads it (its SetGameState GState090): its level-start
    /// scene 8730DemEncAExit_Infirmary (Hermione and the time-turner) plays and travels to HP3_Adv6Paddock.</summary>
    [SkippableFact]
    public void Infirmary_090_PlaysToThePaddock()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Infirmary", "GSTATE090");
        r.Idle(60 * 120, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}; {r.Where}");
        Assert.True(r.Played("8730DemEncAExit_Infirmary"), "the infirmary opens with 8730DemEncAExit_Infirmary");
        Assert.StartsWith("HP3_ADV6Paddock", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Dev runner (HP_PROBE=1): plays <paramref name="stages"/> in order and keeps a snapshot after each in
    /// %TEMP%\&lt;prefix&gt;_&lt;stage&gt;.snap; a later run restores the last stage whose snapshot exists (DEV_FROM=&lt;stage&gt;
    /// replays from that stage on) — for working on one part of a long level.
    /// </summary>
    /// <summary>hp3content15: set by a dev look (Hp3ExamTests.DevLook, Hp3HermExamTests.DevRoutes) — the stage did not play.</summary>
    internal static bool DevLooked;

    internal static void DevStages(Run r, string prefix, params (string name, Action<Run> play)[] stages)
    {
        string Snap(int i) => System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}_{stages[i].name}.snap");
        int from = 0;
        var fromName = Environment.GetEnvironmentVariable("DEV_FROM");
        int forced = fromName == null ? -1 : Array.FindIndex(stages, s => s.name == fromName);
        for (int i = 0; i < stages.Length; i++)
        {
            if (forced >= 0 && i >= forced) break;
            if (System.IO.File.Exists(Snap(i))) from = i + 1; else break;
        }
        if (from > 0)
        {
            r.host.Restore(System.IO.File.ReadAllBytes(Snap(from - 1)));
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear();
            r.Scenes.AddRange(System.IO.File.ReadAllLines(Snap(from - 1) + ".scenes"));
            r.o.WriteLine($"restored after {stages[from - 1].name}: {r.Where}");
        }
        for (int i = from; i < stages.Length; i++)
        {
            r.o.WriteLine($"== stage {stages[i].name}");
            DevLooked = false;
            stages[i].play(r);
            if (DevLooked)
            {
                // hp3content15: a stage that only looked (DevLook/DevRoutes returned early) did not play — its snapshot is not
                // saved and the later stages do not run (H3.22 item 12: a look saved the previous state under the stage's
                // name, which then restored e.g. the rabbit at its statue; not a save/restore bug)
                r.o.WriteLine($"dev look in stage {stages[i].name}: no snapshot saved, stopping");
                return;
            }
            System.IO.File.WriteAllBytes(Snap(i), r.host.Snapshot());
            System.IO.File.WriteAllLines(Snap(i) + ".scenes", r.Scenes);
            // hp3content20: DEV_UNTIL "<stage>" stops after that stage (its snapshot saved)
            if (Environment.GetEnvironmentVariable("DEV_UNTIL") == stages[i].name) { r.o.WriteLine($"DEV_UNTIL: stopped after {stages[i].name}"); return; }
        }
    }

    static (string, Action<Run>)[] PaddockStages => new (string, Action<Run>)[]
    {
        ("gate", PaddockGate),
        ("yard", PaddockYard),
        ("lift", PaddockLift),
        ("drac", PaddockDrac),
        ("imps", PaddockImps),
        ("jump", PaddockJump),
        ("poxies", PaddockPoxies),
        ("rabbit", PaddockRabbit),
        ("roof", PaddockRoof),
    };

    /// <summary>Harry and Hermione out of the stable's east door (door5): Depulso together at the switch by the yard
    /// (CompanionSpellTrigger1 → roofplat2dis: the roof platform, SpongifyPad3 up), the pad up to the roofs, across to
    /// 9070Adv6JumpRoof (Buckbeak in the high pen), Alohomora together at the pen's padlocks (CompanionSpellTrigger2 →
    /// buckgatedis → 9090ADV6Exit_CS: 9080Adv6Flyaway, ONEXIT ChangeLevel HP3_DementorBattle).</summary>
    internal static void PaddockRoof(Run r)
    {
        Hp3ShackTests.CompanionCast(r, "CompanionSpellTrigger1", () => !r.w.FindActor("CompanionSpellTrigger1").bCollideActors || r.w.FindActor("SpongifyPad3").IsInState("stateDisabled") || r.w.FindActor("SpongifyPad3").IsInState("stateEnabled"), stand: 300f);
        r.Idle(60 * 3);
        r.WaitScenes();
        PaddockState(r);
        try { Hp3GlaciusTests.Bounce(r, "SpongifyPad3"); }
        catch (Exception) when (r.Played("9070Adv6JumpRoof")) { }   // the flight lands in 9070's trigger
        r.WaitScenes();
        var cs = r.w.FindActor("CutSceneTrigger11");
        r.o.WriteLine($"on the roof: {r.Where}; 9070 trigger at {cs.Location} r {cs.CollisionRadius} h {cs.CollisionHeight}");
        if (!r.Played("9070Adv6JumpRoof")) Hp3ShackTests.WalkNear(r, cs.Location, 160f, "across the roofs (9070)");
        r.Idle(60 * 3, () => r.Played("9070Adv6JumpRoof"));
        Assert.True(r.Played("9070Adv6JumpRoof"), $"9070Adv6JumpRoof should play: {r.Where}");
        r.WaitScenes();
        PaddockState(r);
        Hp3ShackTests.CompanionCast(r, "CompanionSpellTrigger2", () => r.Played("9080Adv6Flyaway") || !r.w.FindActor("CompanionSpellTrigger2").bCollideActors, stand: 240f);
        r.Idle(60 * 6, () => r.Played("9080Adv6Flyaway"));
        Assert.True(r.Played("9080Adv6Flyaway"), $"buckgatedis → 9080Adv6Flyaway: {r.Where}");
        r.Idle(60 * 120, () => Hp3Game.PendingTravel(r.w) != null);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after 9080: travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes.TakeLast(3))}");
        Assert.StartsWith("HP3_DementorBattle", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Hermione: Lapifors at the rabbit statue in the alcove the pixies' end opened (lapsecretdoor); the rabbit
    /// hops through the two rabbit holes down to the yard and digs the mound (LapiforDirtMound6 → DRabbitDigs: Trigger8 on,
    /// KWBlockingVolume15 off), into the hole → 9065Adv6RabitEND (door5 opens, the player takes Harry, Hermione follows).</summary>
    internal static void PaddockRabbit(Run r)
    {
        var rabbit = Hp3Ch2Tests.BecomeRabbit(r, "LapiforsStatue0");
        r.WaitScenes(60f);
        var mound = r.w.FindActor("LapiforDirtMound6");
        // Out of the statue's alcove into the stable, to the rabbit hole in its south-east corner (the RabbitHole_SM
        // arches at (-896, -208) inside and (-896, -288) outside the wall), through it into the passage behind the wall
        // (the bean trail at y -334), east along it and down into the yard's walled lane, through the second rabbit hole
        // (-352, -288 / -208) into the yard; the grid planner (walking only, 16 UU cells) does not see the low arches.
        Hp3Ch2Tests.Verbose = Environment.GetEnvironmentVariable("HP_HOP") == "1";
        var legs = new[] { new Vector(-1080f, -230f, 0f), new Vector(-1000f, -150f, 0f), new Vector(-896f, -150f, 0f), new Vector(-896f, -334f, 0f), new Vector(-700f, -334f, 0f), new Vector(-560f, -340f, 0f), new Vector(-352f, -340f, 0f), new Vector(-352f, -150f, 0f) };
        foreach (var leg in legs)
        {
            bool ok = Hp3Ch2Tests.HopJump(r, leg, 0f, 16f, 60 * 8);
            r.o.WriteLine($"  hop to {leg}: {ok} {r.Where}");
            Assert.True(ok, $"the rabbit should hop to {leg}: {r.Where}");
        }
        Hp3Ch2Tests.Verbose = false;
        var route = Hp3GridRoute.Find(rabbit, rabbit.Location, mound.Location + new Vector(-60f, 0f, 0f), 16f, 520f, 600000);
        Assert.True(route != null, $"a route to the mound: {Hp3GridRoute.LastFailure}");
        Hp3Ch2Tests.Dig(r, "LapiforDirtMound6", route.ToArray());
        PaddockState(r);
        var t8 = r.w.FindActor("Trigger8");
        Hp3Ch2Tests.Hop(r, 60 * 5, () => false, 20f, mound.Location + new Vector(-90f, 0f, 0f));
        Hp3Ch2Tests.Hop(r, 60 * 15, () => r.Played("9065Adv6RabitEND"), 4f, t8.Location);
        Assert.True(r.Played("9065Adv6RabitEND"), $"9065Adv6RabitEND after digging: {r.Where}");
        r.WaitScenes();
        r.Idle(60 * 2);
        r.WaitScenes();
        PaddockState(r);
    }

    /// <summary>Harry and Hermione in the stable: the padlocked door with her (CompanionSpellTrigger3 → Bdoordis: the
    /// padlocks, door4), Trigger1 (poxiedis: the pixies fly out, Hermione fights with him, 9055Adv6Pixies); the four
    /// pixies beaten (Rictusempra; Counter1 → poxieherswitchdis: 9060Adv6Rabit, the player takes Hermione).</summary>
    internal static void PaddockPoxies(Run r)
    {
        Hp3ShackTests.CompanionCast(r, "CompanionSpellTrigger3", () => r.w.FindActor("AlohomoraPadLock0")?.GetStateName() != "stateStart", stand: 220f);
        foreach (var t in new[] { "door4a", "door4b" }) Hp3ShackTests.WaitMovers(r, t);
        var t1 = r.w.FindActor("Trigger1");
        Hp3ShackTests.WalkNear(r, t1.Location, 120f, "into the pixie room");
        if (t1.bCollideActors) Hp3GlaciusTests.Approach(r, t1, 6f);
        r.Idle(60 * 3, () => r.Played("9055Adv6Pixies"));
        Assert.True(r.Played("9055Adv6Pixies"), $"Trigger1 → poxiedis → 9055Adv6Pixies: {r.Where}");
        r.o.WriteLine($"pixies: {string.Join(", ", r.w.Actors.OfType<Poxie>().Select(p => $"{p.ObjectName} {p.GetStateName()} DestroyedEvent {p.DestroyedEvent}"))}");
        r.WaitScenes();
        for (int round = 0; round < 40 && !r.Played("9060Adv6Rabit"); round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            var px = r.w.Actors.OfType<Poxie>().Where(p => !p.bDeleteMe && p.vulnerableToClass != null && p.bCollideActors && !p.bHidden)
                .OrderBy(p => (p.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (px == null) { r.Idle(30); continue; }
            Hp3GlaciusTests.CastUntil(r, px, () => px.bDeleteMe || px.vulnerableToClass == null || r.Played("9060Adv6Rabit"), 1);
            r.o.WriteLine($"  {px.ObjectName} {px.GetStateName()} hp {r.Hero?.Health}; pixies left {r.w.Actors.OfType<Poxie>().Count(p => !p.bDeleteMe)}");
        }
        r.Idle(60 * 4, () => r.Played("9060Adv6Rabit"));
        var pm = (CompanionCombatManager)r.w.FindActor("PoxieManager0");
        r.o.WriteLine($"  manager killed-event {pm.EventToSendWhenEnemyKilled} done-event {pm.EventToSendWhenDone}");
        foreach (var n in new[] { "Counter1", "PoxieManager0", "Dispatcher0" })
            r.o.WriteLine($"  {n} state {r.w.FindActor(n)?.GetStateName()}:{Hp3LibraryTests.Fields(r.w.FindActor(n))}");
        Assert.True(r.Played("9060Adv6Rabit"), $"the pixies beaten → 9060Adv6Rabit: {r.Where}");
        r.WaitScenes();
        r.Idle(60);
        PaddockState(r);
    }

    /// <summary>Harry from the barn up to the roofs: Spongify at the pad the imps' scene uncovered (SpongifyPad0 →
    /// SpongifyTarget2: 9045Adv6Jump01), Depulso at the switch up there (SpellTrigger3 → door3rictadis: the tower pad
    /// SpongifyPad1 up, Bdoortrigger on), then the tower pads across the roofs (SpongifyPad1 → 4 → 2) to the stable's roof
    /// (9050Adv6JumpEND: Harry drops in with Hermione).</summary>
    internal static void PaddockJump(Run r)
    {
        Hp3GlaciusTests.Bounce(r, "SpongifyPad0");
        r.Idle(60 * 3, () => r.Played("9045Adv6Jump01"));
        r.WaitScenes();
        PaddockState(r);
        var sw = (Trigger)r.w.FindActor("SpellTrigger3");
        Func<bool> done = () => !sw.bInitiallyActive;
        for (int k = 0; k < 4 && !done(); k++)
        {
            if ((sw.Location - r.Hero.Location).Size2D() > 300f) Hp3ShackTests.WalkNear(r, sw.Location, 260f + 80f * k, "near the barn roof switch", skip: k);
            Hp3GlaciusTests.CastUntil(r, sw, done, 2);
        }
        Assert.True(done(), $"the barn roof switch: {r.Where}");
        r.Idle(60 * 3);
        r.WaitScenes();
        foreach (var pad in new[] { "SpongifyPad1", "SpongifyPad4", "SpongifyPad2" })
        {
            // The last pad's flight lands in 9050's trigger: the scene takes the hero mid-bounce.
            try { Hp3GlaciusTests.Bounce(r, pad); }
            catch (Exception) when (r.Played("9050Adv6JumpEND")) { }
            r.WaitScenes();
        }
        var cs = r.w.FindActor("CutSceneTrigger8");
        r.o.WriteLine($"towards 9050: {r.Where}; trigger at {cs.Location}");
        if (!r.Played("9050Adv6JumpEND")) Hp3ShackTests.WalkNear(r, cs.Location, 200f, "onto the stable roof (9050)");
        r.Idle(60 * 3, () => r.Played("9050Adv6JumpEND"));
        Assert.True(r.Played("9050Adv6JumpEND"), $"9050Adv6JumpEND should play: {r.Where}");
        r.WaitScenes();
        r.Idle(60);
        PaddockState(r);
    }

    /// <summary>Harry through the ground door 9035 opened (door2) into the east barn: the imps (Cimpdis → the four imp
    /// spawners and ImpCombatManager0, two at a time; Counter0 impcounter 8 → 9040Adv6Imps01: the Spongify pad up).</summary>
    internal static void PaddockImps(Run r)
    {
        var mgr = Assert.IsType<ImpCombatManager>(r.w.FindActor("ImpCombatManager0"));
        var t2 = r.w.FindActor("Trigger2");
        Hp3ShackTests.WalkNear(r, t2.Location, 160f, "into the east barn");
        r.Idle(60 * 6, () => mgr.IsInState("StateActive"));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} barn: {r.Where}; manager {mgr.GetStateName()}; imps {string.Join(", ", r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe).Select(i => $"{i.ObjectName} {i.Tag} {i.Location}"))}");
        for (int wave = 0; wave < 8 && !r.Played("9040Adv6Imps01"); wave++)
        {
            r.Idle(60 * 8, () => r.Played("9040Adv6Imps01") || r.w.Actors.OfType<Imp>().Any(i => !i.bDeleteMe && i.Tag == "Cimps"));
            var imps = r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe && i.Tag == "Cimps").ToArray();
            if (imps.Length == 0) break;
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} wave {wave}: {imps.Length} imps; counter {((HP.Game.HP3.GamePlay.Counter)r.w.FindActor("Counter0")).NumToCount}");
            Hp3Ch1Tests.FightImps(r.w, r.host, r.controller, Assert.IsAssignableFrom<HPHeroPawn>(r.Hero), r.o, imps,
                k => new Vector(k % 2 == 0 ? 1300f : 1420f, 760f + 60f * (k % 3), 0f), rounds: 40, keepMoving: true);
        }
        r.Idle(60 * 5, () => r.Played("9040Adv6Imps01"));
        Assert.True(r.Played("9040Adv6Imps01"), $"the eight imps → 9040Adv6Imps01: {r.Where}");
        r.WaitScenes();
        PaddockState(r);
    }

    static readonly float[] PaddockAir = { -1400f, -200f, 100f, 1700f, 1700f, 1500f };

    /// <summary>Hermione, shut in the stable: Draconifors at the dragon statue (DraconisforsStatue0); the bird takes the fire
    /// (DraconisForsFirePowerup0) and lights the yard torch from its perch (SpellTrigger1: yardflame1,
    /// 9030Adv6Drac01_CSdis → 9030Adv6Drac01, door3), then the far one (SpellTrigger29: yardflame2, 9035Adv6Drac02_CSdis
    /// → 9035Adv6Drac02, door2, the player takes Harry).</summary>
    internal static void PaddockDrac(Run r)
    {
        var statue = r.w.FindActor("DraconisforsStatue0");
        for (int tries = 0; tries < 4 && !(r.Hero is AviforPawn); tries++)
        {
            r.Idle(60 * 2, () => KWCutScene.Playing(r.w) == null);
            if ((statue.Location - r.Hero.Location).Size2D() > 600f) Hp3ShackTests.WalkNear(r, statue.Location, 400f, "near the dragon statue");
            Hp3Ch2Tests.CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes(60f);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bird: {r.Where}");
        var pickup = r.w.FindActor("DraconisForsFirePowerup0");
        foreach (var (perch, torch) in new[] { ("DraconisforsPerch0", "SpellTrigger1"), ("DraconisforsPerch1", "SpellTrigger29") })
        {
            var st = (Trigger)r.w.FindActor(torch);
            for (int k = 0; k < 3 && st.bInitiallyActive && r.Hero is AviforPawn; k++)
            {
                r.Idle(60 * 3, () => pickup.IsInState("StateIdle"));
                var leg = Hp3Ch2Tests.FlightPath(bird, PaddockAir, 32f, bird.Location + new Vector(0f, 0f, 40f), pickup.Location);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} path to the fire: {(leg == null ? "none" : string.Join(" ", leg))}");
                Hp3Ch2Tests.FlyThrough(r, bird, leg ?? new List<Vector>(), () => bird.FlameAmmo > 0);
                Hp3Ch2Tests.FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 15, () => bird.FlameAmmo > 0);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} fire: {r.Where} ammo {bird.FlameAmmo}");
                var p = r.w.FindActor(perch);
                if (perch == "DraconisforsPerch1")
                {
                    // Through the high door 9030 opened (door3b: the gap in the east wall is y 984-1128, z 620-692).
                    // The door leaf swung into the yard south of the gap: come from the west.
                    var gate = new[] { new Vector(780f, 860f, 650f), new Vector(780f, 1056f, 650f), new Vector(880f, 1056f, 650f), new Vector(960f, 1056f, 646f), new Vector(1040f, 1056f, 646f), new Vector(1140f, 1056f, 650f) };
                    leg = Hp3Ch2Tests.FlightPath(bird, PaddockAir, 32f, bird.Location, gate[0]);
                    Hp3Ch2Tests.FlyThrough(r, bird, leg ?? new List<Vector>());
                    foreach (var g in gate)
                    {
                        var g2 = g;
                        Hp3Ch2Tests.FlyTo(r, g2, 60 * 6, () => (bird.Location - g2).Size() < 32f, 200f);
                        r.o.WriteLine($"   door wp {g2}: bird {bird.Location} d {(bird.Location - g2).Size():0}");
                    }
                }
                leg = Hp3Ch2Tests.FlightPath(bird, PaddockAir, 32f, bird.Location, p.Location + new Vector(0f, 0f, 60f));
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} path to {perch}: {(leg == null ? "none" : string.Join(" ", leg))}");
                foreach (var wp in leg ?? new List<Vector>())
                {
                    var w2 = wp;
                    Hp3Ch2Tests.FlyTo(r, w2, 60 * 8, () => (bird.Location - w2).Size() < 48f, 120f);
                    r.o.WriteLine($"   wp {w2}: bird {bird.Location} {bird.Physics} d {(bird.Location - w2).Size():0}");
                    if ((bird.Location - w2).Size() > 100f)
                    {
                        r.w.SingleLineCheck(out var hit, bird, w2, bird.Location, HP.Sim.Collision.TraceFlags.AllBlocking, new Vector(bird.CollisionRadius, bird.CollisionRadius, bird.CollisionHeight));
                        if (Environment.GetEnvironmentVariable("HP_SCAN") == "1") PassScanX(r, bird, 960f, 1120f, 600f, 1400f, 300f, 1100f, 24f);
                        r.o.WriteLine($"   blocked by {hit.Actor?.GetType().Name} {hit.Actor?.ObjectName} tag {hit.Actor?.Tag} at {hit.Location} t {hit.Time:0.00} n {hit.Normal}; doors {string.Join(", ", r.w.Actors.OfType<Mover>().Where(m => m.Tag.ToString().StartsWith("door3")).Select(m => $"{m.ObjectName} {m.Tag} key {m.KeyNum} at {m.Location}"))}");
                        break;
                    }
                }
                Hp3Ch2Tests.PerchAndLight(r, bird, perch, torch, 300f, 24f);
                r.Idle(60 * 3);
                r.WaitScenes(60f);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {torch} lit {!st.bInitiallyActive}: {r.Where}; scenes {string.Join(", ", r.Scenes.TakeLast(3))}");
            }
        }
        r.WaitScenes();
        r.Idle(60);
        PaddockState(r);
    }

    /// <summary>On the stable's ledge: Trigger6 (stableliftdis: the lift, the doors, liftcompswitch: the player takes
    /// Hermione) → 9025Adv6SeeSawEnd.</summary>
    internal static void PaddockLift(Run r)
    {
        var t = r.w.FindActor("Trigger6");
        r.o.WriteLine($"Trigger6 r {t.CollisionRadius} h {t.CollisionHeight} coll {t.bCollideActors} at {t.Location}");
        if (!r.Played("9025Adv6SeeSawEnd"))
        {
            if ((t.Location - r.Hero.Location).Size2D() > 100f) Hp3ShackTests.WalkNear(r, t.Location, 120f, "to the stable lift trigger");
            Hp3GlaciusTests.Approach(r, t, 8f);
        }
        r.Idle(60 * 6, () => r.Played("9025Adv6SeeSawEnd"));
        Assert.True(r.Played("9025Adv6SeeSawEnd"), $"9025Adv6SeeSawEnd should play: {r.Where}");
        r.WaitScenes();
        r.Idle(60);
        PaddockState(r);
    }

    /// <summary>The yard by Harry: Depulso at the see-saw switch (SpellTrigger2 → yardrictadis: the see-saw drops, the
    /// Spongify pad rises, 9020Adv6SeeSawRicta), then the pad (SpongifyPad6) up to the stable's ledge.</summary>
    internal static void PaddockYard(Run r)
    {
        var sw = (Trigger)r.w.FindActor("SpellTrigger2");
        Func<bool> done = () => r.Played("9020Adv6SeeSawRicta") || !sw.bInitiallyActive;
        for (int k = 0; k < 4 && !done(); k++)
        {
            Hp3ShackTests.WalkNear(r, sw.Location, 260f + 80f * k, "near the see-saw switch", skip: k);
            Hp3GlaciusTests.CastUntil(r, sw, done, 2);
        }
        Assert.True(done(), $"the see-saw switch: {r.Where}");
        r.Idle(60 * 5, () => r.Played("9020Adv6SeeSawRicta"));
        r.WaitScenes();
        PaddockState(r);
        Hp3GlaciusTests.Bounce(r, "SpongifyPad6");
        PaddockState(r);
    }

    /// <summary>HP3_Adv6Paddock (GState090, from the Infirmary) start to finish by input: the gate, the see-saw switch and
    /// the Spongify pad, the stable lift (Hermione shut in), her dragon's two torches, the imps, the roof jumps, the pixies,
    /// her rabbit's tunnel and mound, the roofs and Buckbeak's pen → 9080Adv6Flyaway → HP3_DementorBattle.</summary>
    [SkippableFact]
    public void Paddock_090_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Adv6Paddock", "GSTATE090");
        foreach (var (name, play) in PaddockStages)
        {
            _o.WriteLine($"== {name}");
            play(r);
        }
        Assert.StartsWith("HP3_DementorBattle", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Paddock_Dev()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Adv6Paddock", "GSTATE090");
        DevStages(r, "paddock", PaddockStages);
        PaddockState(r);
    }

    /// <summary>Debug: which (y, z) cells let <paramref name="p"/>'s cylinder pass from x0 to x1 ('o' free, '#' blocked,
    /// with the blocking actor's first letter where it is not the level).</summary>
    internal static void PassScanX(Run r, Pawn p, float x0, float x1, float y0, float y1, float z0, float z1, float step)
    {
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        for (float z = z1; z >= z0; z -= step)
        {
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"z{z,6:0}: "));
            for (float y = y0; y <= y1; y += step)
            {
                r.w.SingleLineCheck(out var hit, p, new Vector(x1, y, z), new Vector(x0, y, z), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                sb.Append(hit.Time >= 1f ? 'o' : hit.Actor == null || hit.Actor is LevelInfo ? '#' : hit.Actor is Mover ? 'M' : hit.Actor.GetType().Name[0]);
            }
            r.o.WriteLine(sb.ToString());
        }
        r.o.WriteLine(FormattableString.Invariant($"y from {y0} step {step}"));
    }

    /// <summary>Debug: as <see cref="PassScanX"/> along Y (cells over x, z).</summary>
    internal static void PassScanY(Run r, Pawn p, float y0, float y1, float x0, float x1, float z0, float z1, float step)
    {
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        for (float z = z1; z >= z0; z -= step)
        {
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"z{z,6:0}: "));
            for (float x = x0; x <= x1; x += step)
            {
                r.w.SingleLineCheck(out var hit, p, new Vector(x, y1, z), new Vector(x, y0, z), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                sb.Append(hit.Time >= 1f ? 'o' : hit.Actor == null || hit.Actor is LevelInfo ? '#' : hit.Actor is Mover ? 'M' : hit.Actor.GetType().Name[0]);
            }
            r.o.WriteLine(sb.ToString());
        }
        r.o.WriteLine(FormattableString.Invariant($"x from {x0} step {step}"));
    }

    internal static void PaddockState(Run r)
    {
        foreach (var a in r.w.Actors.Where(a => a != null && a.bInCurrentGameState && (a is SpellTrigger || a is CompanionSpellTrigger || a is SpongifyPad || a is CompanionTrigger || a is CutSceneTrigger)))
            r.o.WriteLine($"  {a.GetType().Name} {a.ObjectName} tag {a.Tag} ev {a.Event} multi [{string.Join(",", (a as Trigger)?.MultiEvents ?? new List<Name>())}] state {a.GetStateName()} active {(a as Trigger)?.bInitiallyActive} coll {a.bCollideActors} proj {a.bProjTarget} vuln {a.vulnerableToClass?.Name} at {a.Location}");
        r.o.WriteLine($"  hero {r.Where} health {r.Hero?.Health}; Hermione {r.w.FindActor("Hermione0")?.Location} {(r.w.FindActor("Hermione0") as Pawn)?.Controller?.GetStateName()}; scenes {string.Join(",", r.Scenes.TakeLast(5))}");
    }

    /// <summary>The paddock's opening (9010Adv6IntroBuckbk: Hermione follows Harry) to the main gate (CutSceneTrigger1 →
    /// 9015Adv6MainGate: the front gate opens, Hermione waits by the see-saw).</summary>
    internal static void PaddockGate(Run r)
    {
        Assert.True(r.Played("9010Adv6IntroBuckbk"), "the paddock opens with 9010Adv6IntroBuckbk");
        var cs = r.w.FindActor("CutSceneTrigger1");
        r.o.WriteLine($"main gate trigger r {cs.CollisionRadius} h {cs.CollisionHeight} at {cs.Location}");
        Hp3ShackTests.WalkNear(r, new Vector(132f, 1640f, r.Hero.Location.Z), 120f, "to the main gate (9015)");
        if (!r.Played("9015Adv6MainGate")) Hp3GlaciusTests.Approach(r, cs, 8f);
        r.Idle(60 * 3, () => r.Played("9015Adv6MainGate"));
        Assert.True(r.Played("9015Adv6MainGate"), $"9015Adv6MainGate should play: {r.Where}");
        r.WaitScenes();
    }
}
