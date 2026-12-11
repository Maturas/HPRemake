using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content8: HP3_Adv2ExpPatronum at GState070 (from 7020PatronusIntro_Start on HP3_GroundsDada) — Lupin's Patronus
/// practice (7020PatronusIntro, the PatronumTarget's bell rung to the top three times at full charge: EPRoundRobin → 7033,
/// 7034, 7035ADV2PractExit: the secret bookcase slides out of the east gate), the boggart rooms (DementorManager1
/// "BoggartUno": 7036ADV2Bog1Intro, one boggart, FirstDementorDead → 70392ndbogbatt, two more → DementorWave2Destroyed:
/// 7037ADV2Bog1WizardCd, the trap door trigger), the fall (ExpectoHarryFalling) and the cellar's three boggarts
/// (DementorManager0 "BoggartSurprise" → ILikeCake → ExpBoggartsGone: ChangeLevel HP3_Adv3Library).
/// </summary>
public class Hp3Adv2Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Adv2Tests(ITestOutputHelper o) { _o = o; }

    internal static Run Start(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_Adv2ExpPatronum", "GSTATE070");

    /// <summary>Charges Expecto Patronum at <paramref name="target"/> by input: aim until the cursor locks it, hold fire
    /// until the charge reaches <paramref name="level"/> (as a player watches the wand; past the last level the charge
    /// fails), let go.</summary>
    internal static bool ChargeAt(Run r, Actor target, int level = 2)
    {
        var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, target);
        if (locked != target) return false;
        var hero = r.Hero as HPCharacter;
        for (int i = 0; i < 180; i++)
        {
            var spell = hero?.Wand?.currentSpell as PatronumSpell;
            if (spell != null && spell.IsInState("StateCharge") && spell.currentCIndex >= level && spell.fTimeChargingSoFar >= spell.CInfos[level].fTimeWhenChargeEnds - 0.35f) break;
            Hp3InsideHubTests.HoldAim(r, target, 1);
        }
        r.Step(null);
        return true;
    }

    /// <summary>The practice by input: full-charge Patronuses at the Dementor machine until 7035ADV2PractExit (three full
    /// hits: EPRoundRobin → 7033, 7034, 7035).</summary>
    internal static void Practice(Run r)
    {
        var target = r.w.Actors.OfType<PatronumTarget>().First();
        for (int k = 0; k < 6 && !r.Played("7035ADV2PractExit"); k++)
        {
            Assert.True(ChargeAt(r, target), "the cursor should lock the Dementor machine");
            r.Idle(150, () => r.Played("7035ADV2PractExit"));
        }
        Assert.True(r.Played("7035ADV2PractExit"), "three full hits end the practice");
    }

    /// <summary>Fights the active boggarts of a tag by input: the hero stands (StateNoPawnMoveCanTurn) and freezes them
    /// one by one with full-charge Patronuses (a frozen one stays frozen FreezeTime, renewed while another is frozen; all
    /// frozen at once → they die), until <paramref name="until"/>.</summary>
    internal static void FightBoggarts(Run r, Name tag, int ticks, Func<bool> until, List<string> log)
    {
        for (int t = 0; t < ticks && !until();)
        {
            var hero = r.Hero;
            if (hero == null || KWCutScene.Playing(r.w) != null) { r.Step(null); t++; continue; }
            var next = r.w.Actors.OfType<DementorBoss>().Where(d => !d.bDeleteMe && d.Tag == tag && d.IsActive() && d.IsInState("stateMoveTowards2"))
                .OrderBy(d => (d.Location - hero.Location).Size2D()).FirstOrDefault();
            if (next == null) { r.Step(null); t++; continue; }
            long f0 = r.w.FrameCount;
            bool ok = ChargeAt(r, next);
            t += (int)(r.w.FrameCount - f0);
            log.Add(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.0} cast at {next.ObjectName} locked {ok} hp {(hero as Pawn)?.Health} -> {string.Join(" ", r.w.Actors.OfType<DementorBoss>().Where(d => !d.bDeleteMe && d.IsActive()).Select(d => $"{d.ObjectName}:{d.GetStateName()}@{(d.Location - hero.Location).Size2D():0}"))}"));
            r.Idle(20); t += 20;
        }
    }

    static string Fmt(List<Vector> route) => string.Join(" ", route.Select(v => FormattableString.Invariant($"({v.X:0},{v.Y:0},{v.Z:0})")));

    /// <summary>Walks by input along a route planned over the geometry (<see cref="Hp3GridRoute"/>) until <paramref name="until"/>.</summary>
    internal static void WalkTo(Run r, Vector goal, string what, Func<bool> until, int ticks = 60 * 90)
    {
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, goal);
        Assert.True(route != null, $"no route to {what}: {Hp3GridRoute.LastFailure}");
        r.o.WriteLine($"route to {what}: {Fmt(route)}");
        r.WalkUntil(ticks, what, until, Hp3GridRoute.Waypoints(route));
    }

    /// <summary>
    /// HP3_Adv2ExpPatronum (GState070) start to finish by input: 7020PatronusIntro; the practice (three full hits); out
    /// of the practice room's east gate (the bookcase moved away) and down to the boggart rooms (7036ADV2Bog1Intro); the
    /// first boggart frozen (70392ndbogbatt), the two of the second wave frozen together (7037ADV2Bog1WizardCd, the trap
    /// door trigger on); onto the trap doors (ExpectoHarryFalling) and down to the cellar (Trigger11: BoggartSurprise);
    /// the three boggarts frozen together → ExpBoggartsGone → travel HP3_Adv3Library. ≈200 s.
    /// </summary>
    [SkippableFact]
    public void Adv2_070_PatronusLessonsAndBoggartsToTheLibraryByInput()
    {
        var r = Start(_o);
        Assert.True(r.Played("7020PatronusIntro"));
        Assert.Equal("PlayerWalking", r.controller.GetStateName().ToString());
        Practice(r);
        r.WaitScenes();
        var bookcase = r.w.Actors.OfType<Mover>().First(m => m.Tag == "Secretbookcaseexit");
        Assert.Equal(2, bookcase.KeyNum);

        WalkTo(r, new Vector(2592f, 3480f, -431f), "walk to the boggart room", () => r.Played("7036ADV2Bog1Intro"));
        r.WaitScenes();
        var dm1 = r.w.Actors.OfType<DementorManager>().First(d => d.Tag == "BoggartUno");
        Assert.True(dm1.bStarted, "7036 starts the first boggart fight");
        // The manager's StateNoPawnMoveCanTurn is set during 7036 (its "trigger BoggartUno"); the scene's end gives the
        // hero back in PlayerWalking (the cut-scene port's restore), so the hero may walk during this fight.
        var log = new List<string>();
        FightBoggarts(r, "Boggart", 60 * 120, () => r.Played("70392ndbogbatt"), log);
        Assert.True(r.Played("70392ndbogbatt"), "the first boggart frozen: FirstDementorDead → 70392ndbogbatt");
        r.WaitScenes();
        FightBoggarts(r, "Boggart", 60 * 150, () => !dm1.bStarted, log);
        foreach (var l in log) _o.WriteLine(l);
        Assert.False(dm1.bStarted, "the second wave frozen together ends the fight");
        Assert.Equal(2, dm1.CurrentWave);
        r.Idle(90);
        r.WaitScenes();
        Assert.True(r.Played("7037ADV2Bog1WizardCd"));
        Assert.Equal("PlayerWalking", r.controller.GetStateName().ToString());

        var trap = r.w.FindActor("Trigger10");
        WalkTo(r, trap.Location, "step onto the trap doors", () => r.Played("ExpectoHarryFalling") || r.Hero?.Location.Z < -1000f, 60 * 40);
        r.Idle(60 * 20, () => r.Hero != null && r.Hero.Physics == EPhysics.PHYS_Walking && r.Hero.Location.Z < -2000f && KWCutScene.Playing(r.w) == null);
        _o.WriteLine($"cellar: {r.Where}");
        var dm0 = r.w.Actors.OfType<DementorManager>().First(d => d.Tag == "BoggartSurprise");
        r.Idle(60 * 10, () => dm0.bStarted);
        Assert.True(dm0.bStarted, "Trigger11 starts the cellar's fight");
        log.Clear();
        FightBoggarts(r, "BoggartTrio", 60 * 240, () => r.Played("ExpBoggartsGone") || Hp3Game.PendingTravel(r.w) != null, log);
        foreach (var l in log) _o.WriteLine(l);
        r.Idle(60 * 60, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"end: {r.Where} hp {(r.Hero as Pawn)?.Health} scenes {string.Join(",", r.Scenes)} travel {Hp3Game.PendingTravel(r.w)}");
        Assert.True(r.Played("ExpBoggartsGone"));
        Assert.Equal("GState070", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_Adv3Library", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The practice by input only: a half-charged Patronus lifts the bell short of the top (no event, Lupin's
    /// reminder); full charges ring it (7033ADV2PractHitOne first).</summary>
    [SkippableFact]
    public void Adv2_070_PracticeNeedsAFullCharge()
    {
        var r = Start(_o);
        var target = r.w.Actors.OfType<PatronumTarget>().First();
        var bell = r.w.Actors.First(a => a.Tag == "Dinger");
        Assert.True(ChargeAt(r, target, level: 1));
        float top = bell.Location.Z;
        for (int i = 0; i < 150; i++) { r.Step(null); top = Math.Max(top, bell.Location.Z); }
        _o.WriteLine($"half charge: bell top {top:0} full hit {target.bDidFullHit} scenes {string.Join(",", r.Scenes)}");
        Assert.False(target.bDidFullHit);
        Assert.False(r.Played("7033ADV2PractHitOne"));
        Assert.True(ChargeAt(r, target));
        r.Idle(150, () => r.Played("7033ADV2PractHitOne"));
        Assert.True(target.bDidFullHit);
        Assert.True(r.Played("7033ADV2PractHitOne"));
    }

    /// <summary>Probe (HP_PROBE=1): height maps (PROBE_BOX x0,y0,x1,y1,step,fromZ,baseZ; PROBE_FILE; PROBE_PRACTICE=1
    /// after the practice) in work\logs\sim.</summary>
    [SkippableFact]
    public void Adv2_HeightMap()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Start(_o);
        if (Environment.GetEnvironmentVariable("PROBE_PRACTICE") == "1") { Practice(r); r.WaitScenes(); }
        var box = (Environment.GetEnvironmentVariable("PROBE_BOX") ?? "900,-800,3400,4500,32,-120,-600").Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Hp3Ch2Tests.HeightMap(r.Hero, new[] { box[0], box[1], box[2], box[3], box[4] }, box[5], box[6], Environment.GetEnvironmentVariable("PROBE_FILE") ?? "hp3_adv2_height.txt");
    }
}
