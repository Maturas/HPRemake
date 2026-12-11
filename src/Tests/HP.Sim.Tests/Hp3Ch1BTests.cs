using System;
using System.Linq;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.5–H3.12: HP3_Ch1CarpeRetractumB by input. The route is split into steps (each a helper below) that the room
/// tests run from a staged position and <see cref="Ch1B_PlaysFromTheStartToTheStoryByInput"/> runs back to back:
/// the first two shields, the way back across Room N, the courtyard imps, Room P, the third shield under the courtyard
/// grate (the Room P secret: Alohomora on the gargoyle portrait, Lumos from the gargoyle, drop into the opening, the
/// hall to the Spongify tile under the grate), the bell tower, the final shield and the challenge's end (win →
/// bean bonus round → challenge chamber → the Inside Hub door).
/// </summary>
public class Hp3Ch1BTests
{
    readonly ITestOutputHelper _o;
    public Hp3Ch1BTests(ITestOutputHelper o) { _o = o; }

    internal sealed class Run
    {
        public World w; public SimHost host; public KWHeroController controller; public HPHeroPawn ron; public ITestOutputHelper o;
        public void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var route = new Hp3Autopilot(w, waypoints);
            for (int i = 0; i < ticks && !route.Done; i++)
            {
                var input = new DeviceInput();
                route.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            o.WriteLine(string.Join("\n", route.Log));
            Assert.True(route.Done, $"Ron should {goal} from {ron.Location} on {ron.Base} with {ron.Health} health");
        }
        /// <summary>Walks the waypoints by input until <paramref name="until"/> holds (a scene started by touch).</summary>
        public void WalkUntil(int ticks, Func<bool> until, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var route = new Hp3Autopilot(w, waypoints);
            for (int i = 0; i < ticks && !until(); i++)
            {
                var input = new DeviceInput();
                route.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            o.WriteLine(string.Join("\n", route.Log));
        }
        public void Idle(int ticks, Func<bool> until = null)
        {
            for (int i = 0; i < ticks && (until == null || !until()); i++) host.Step(host.Tick, null);
        }
        public Actor Cast(Actor target) => Hp3Ch1Tests.AimAndLock(host, controller, target);
        public void Jump() => host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        public string Where => $"Ron {ron.Location} {ron.Physics} on {ron.Base} health {ron.Health}";
        public string Scene => KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName;
    }

    static Actor AimAndLock(SimHost host, KWHeroController controller, Actor target) => Hp3Ch1Tests.AimAndLock(host, controller, target);

    internal static Run Start(ITestOutputHelper o, string carriedShields = null)
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host);
        // The A map's found shields carried over the level change (as Hp3Simulation's travel does).
        if (carriedShields != null) Hp3Game.ChallengeStarManagerOf(w).RestoreFound(carriedShields);
        Hp3Ch1Tests.RunIntro(w, host);
        var controller = Hp3Game.GetHeroController(w);
        return new Run { w = w, host = host, controller = controller, ron = Assert.IsType<Ron>(controller.Pawn), o = o };
    }

    static void Place(Run r, float x, float y, float z)
    {
        Assert.True(Hp3Game.FancySetLocation(r.ron, new Vector(x, y, z)));
        r.Idle(20);
        r.o.WriteLine($"placed: {r.Where}");
    }

    /// <summary>Staging (not input): the first map's shields as found, as if HP3_Ch1CarpeRetractum had been played to
    /// the end with all of them (its route is <c>Hp3Ch1Tests.Ch1_PlaysFromTheSecondBlockThroughTheFireCrabRooms</c>; the
    /// found flags travel with the party, Hp3Simulation.CaptureTravel "shields").</summary>
    internal static void StageFirstMapShields(World w)
    {
        var m = Hp3Game.ChallengeStarManagerOf(w);
        int before = m.NumFound();
        int inFirst = m.FoundStatus.First(f => string.Equals(f.LevelID, "cr", StringComparison.OrdinalIgnoreCase)).NumInLevel;
        for (int n = 1; n <= inFirst; n++)
        {
            var item = w.Level.Spawn<ChallengeStarInvItem>();
            item.StarName = $"CRS{n:00}";
            if (!m.HasChallengeStarBeenFound(item.StarName)) m.ChallengeStarFound(item);
            item.Destroy();
        }
        Assert.Equal(m.TotalInLevel() - 4, m.NumFound() - before);
    }

    // ------------------------------------------------------------------ steps

    /// <summary>From CRBS02 on the west ledge back across Room N to the far (east) ledge: Carpe Retractum to
    /// RetractumTarget3, drop onto the cavern platform (Mover25), ride it, RetractumTarget28 to the east ledge.</summary>
    internal static void ReturnAcrossRoomN(Run r)
    {
        var w = r.w; var ron = r.ron;
        r.o.WriteLine($"return across Room N from {r.Where}");
        r.Follow(300, "return to the cavern ledge", Hp3Autopilot.P(-1085f, 5760f, 15f), Hp3Autopilot.P(-860f, 5760f, 12f));
        r.Idle(90, () => ron.Physics == EPhysics.PHYS_Walking && ron.Velocity.Size2D() < 5f);
        var cavernPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover25"));
        r.o.WriteLine($"cavern ledge: {r.Where}, platform {cavernPlatform.Location} key {cavernPlatform.KeyNum} moving {cavernPlatform.bInterpolating}");
        Assert.True(ron.Location.Z > 1950f, $"Ron should stand on the cavern ledge at {ron.Location}");
        var cavernAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget3"));
        Assert.Same(cavernAnchor, r.Cast(cavernAnchor));
        r.Idle(240, () => cavernAnchor.bReachedDest && ron.Velocity.Size2D() <= 25f);
        Assert.True(cavernAnchor.bReachedDest);
        r.o.WriteLine($"hanging at RetractumTarget3: {r.Where}, platform {cavernPlatform.Location} key {cavernPlatform.KeyNum}");
        r.Idle(240, () => (ron.Location - cavernPlatform.Location).Size2D() < 26f && !cavernPlatform.bInterpolating);
        r.Jump();
        r.Idle(120, () => ron.Base == cavernPlatform);
        r.o.WriteLine($"Room N platform (return): {r.Where}, platform {cavernPlatform.Location}");
        Assert.Same(cavernPlatform, ron.Base);
        // Cast from the platform's west stop: from there the camera still sees over the far ledge's lip. (Riding to the
        // east stop first, as FirstTwoShields does, left the camera too low on this visit — its pitch stops short of
        // RetractumTarget28 and the cursor ray ends on the lip.)
        var cavernExit = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget28"));
        var exitLock = r.Cast(cavernExit);
        r.o.WriteLine($"RetractumTarget28 locked {exitLock} from {r.Where}, platform {cavernPlatform.Location} key {cavernPlatform.KeyNum}, camera {r.controller.vCameraStart()}");
        Assert.Same(cavernExit, exitLock);
        r.Idle(300, () => ron.Location.Z > 1730f && ron.Physics == EPhysics.PHYS_Walking && !ron.IsInState("StateRetractum"));
        r.o.WriteLine($"after RetractumTarget28: {r.Where} {ron.GetStateName()} reached {cavernExit.bReachedDest} type {cavernExit.type}");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.True(ron.Location.Z > 1730f, $"Ron should land on the far cavern ledge at {ron.Location}");
        r.Follow(150, "walk to the courtyard side of the ledge", Hp3Autopilot.P(785f, 5756f, 14f));
    }

    /// <summary>From Room P's far side (after the RetractumTarget39 crossing) to CRBS03 and back up into the courtyard.</summary>
    internal static void ThirdShield(Run r)
    {
        var w = r.w; var ron = r.ron;
        r.Follow(240, "reach the gargoyle portrait", Hp3Autopilot.P(2255f, 7618f, 16f));
        var portraitSwitch = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger21"));
        var portrait = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover45"));
        Assert.Equal(typeof(AlohomoraSpell), portraitSwitch.vulnerableToClass);
        Assert.Same(portraitSwitch, r.Cast(portraitSwitch));
        r.Idle(240, () => portrait.KeyNum != 0 && !portrait.bInterpolating);
        Assert.NotEqual(0, portrait.KeyNum);
        var gargoyle = w.AllActors<gargoyle>().Single(g => g.ObjectName.ToString() == "gargoyle2");
        Assert.Same(gargoyle, r.Cast(gargoyle));
        r.Idle(120, () => gargoyle.IsInState("Green"));
        Assert.True(gargoyle.IsInState("Green"));
        Assert.True(ron.Wand?.IsLumosOn(), "the gargoyle lights Ron's wand");
        var lumosTrigger = w.FindActor("LumosTrigger2");
        r.Follow(300, "carry the light back to the secret opening", Hp3Autopilot.P(2255f, 7330f, 16f));
        r.Idle(60, () => lumosTrigger.IsInState("StateLumosOn"));
        r.o.WriteLine($"lumos trigger {lumosTrigger.GetStateName()}, scene {r.Scene}, {r.Where}");
        Assert.True(lumosTrigger.IsInState("StateLumosOn"));
        Assert.Equal("6075Ch1LumosQC", r.Scene, ignoreCase: true);
        r.Follow(300, "drop into the opening", Hp3Autopilot.P(2255f, 7150f, 16f));
        r.Idle(90, () => ron.Physics == EPhysics.PHYS_Walking);
        r.o.WriteLine($"after the drop: {r.Where}");
        Assert.InRange(ron.Location.Z, 1440f, 1520f);
        r.Follow(900, "follow the hidden hall to the grate pit",
            Hp3Autopilot.P(2250f, 6860f, 14f),
            Hp3Autopilot.P(2260f, 6680f, 14f),
            Hp3Autopilot.P(2270f, 6400f, 14f),
            Hp3Autopilot.P(2260f, 6270f, 14f),
            Hp3Autopilot.P(1830f, 6270f, 14f));
        var pad = Assert.IsType<SpongifyPad>(w.FindActor("SpongifyPad9"));
        Assert.Same(pad, r.Cast(pad));
        r.Idle(120, () => pad.IsEnabled());
        Assert.True(pad.IsEnabled());
        var shield = w.AllActors<ChallengeStar>("CRBS03").Single();
        var grate = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover72"));
        int count = ron.GetInventoryCount("ChallengeStar");
        r.Follow(200, "step onto the Spongify tile", Hp3Autopilot.P(pad.Location.X, pad.Location.Y, 10f));
        Assert.NotEqual(0, grate.KeyNum);   // Trigger56 holds the grate open while Ron is in the pit (TriggerControl)
        r.Idle(20);
        r.Jump();   // the pad launches on landing (HPCharacter.Landed): a hop on the tile
        r.Idle(300, () => ron.Physics == EPhysics.PHYS_Walking && ron.Location.Z > 1700f);
        r.o.WriteLine($"after the bounce: {r.Where} shield gone {shield.bDeleteMe}");
        Assert.True(shield.bDeleteMe, "the bounce goes through the third shield");
        Assert.Equal(count + 1, ron.GetInventoryCount("ChallengeStar"));
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.True(ron.Location.Z > 1740f, $"Ron lands back in the courtyard at {ron.Location}");
    }

    /// <summary>From the courtyard (after the third shield) through the exit to the Room P passage.</summary>
    internal static void CourtyardToRoomPPassage(Run r)
    {
        r.Follow(480, "pass the courtyard exit",
            Hp3Autopilot.P(1648f, 6274f, 16f),
            Hp3Autopilot.P(1950f, 6274f, 16f),
            Hp3Autopilot.P(2160f, 6274f, 16f));
        r.Follow(360, "enter the Room P passage",
            Hp3Autopilot.P(2254f, 6274f, 18f),
            Hp3Autopilot.P(2254f, 6680f, 18f),
            Hp3Autopilot.P(2254f, 7006f, 18f));
    }

    /// <summary>From the final ledge to CRBS04 (CutSceneTrigger6 → 0695Ch1FinalStar → EndChallengeTriggerCR).</summary>
    internal static ChallengeStar ReachFinalShield(Run r)
    {
        var w = r.w; var ron = r.ron;
        var finalShield = w.AllActors<ChallengeStar>("CRBS04").Single();
        bool AtFinale() => (ron.Location - new Vector(4752, 7001, 0)).Size2D() < 24f;
        r.WalkUntil(420, AtFinale, Hp3Autopilot.P(4660f, 6734f, 14f), Hp3Autopilot.P(4752f, 7001f, 12f));
        Assert.True(AtFinale(), $"Ron should reach the final shield from {ron.Location}");
        return finalShield;
    }

    /// <summary>With every shield of cr + crb: 0697Ch1FinalStarALL → ToBeanBonus_CS (0698BeanBonusRon) → the bean
    /// bonus round (BeanBonusGame, 120 s on the HUD timer) → TimerDone (0698BeanBonusRonEXIT) → ChalChamber_CS
    /// (0710Ch1ChalChamber) → Ron walks to the Inside Hub door (0700Ch1Chal_InsHubDoor_010: GState010, HP3_InsideHub).</summary>
    internal static void WinToTheStory(Run r)
    {
        var w = r.w; var ron = r.ron;
        r.Idle(600, () => string.Equals(r.Scene, "0697Ch1FinalStarALL", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("0697Ch1FinalStarALL", r.Scene, ignoreCase: true);
        var end = w.AllActors<EndChallengeTrigger>().Single();
        Assert.True(end.bAlreadyWon);
        var game = w.AllActors<BeanBonusGame>().Single();
        r.Idle(60 * 30, () => game.done);   // 0698BeanBonusRon: "Trigger BeanBonusGameTimer" after Lupin's line
        Assert.Equal("0698BeanBonusRon", r.Scene, ignoreCase: true);
        Assert.True(game.done);
        r.Idle(60 * 10, () => KWCutScene.Playing(w) == null);
        Assert.True(game.IsInState("PlayMiniGame"));
        var timer = Assert.IsType<HudItemTimer>(Hp3Game.HudOf(r.controller).Item(8));
        Assert.True(timer.IsInState("HudTimerActive"));
        Assert.Equal(120f, timer.Length);
        r.o.WriteLine($"bean bonus round: {r.Where}, timer {timer.Current:0.0}/{timer.Length}");
        // The round: Ron walks about the room while the clock runs (collecting the beans is the player's business).
        r.WalkUntil(60 * 60, () => false, Hp3Autopilot.P(ron.Location.X, ron.Location.Y + 200f, 24f), Hp3Autopilot.P(ron.Location.X, ron.Location.Y, 24f));
        r.o.WriteLine($"bean bonus round half way: {r.Where}, timer {timer.Current:0.0}");
        Assert.InRange(timer.Current, 55f, 65f);
        r.Idle(60 * 75, () => string.Equals(r.Scene, "0698BeanBonusRonEXIT", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("0698BeanBonusRonEXIT", r.Scene, ignoreCase: true);
        Assert.False(timer.IsInState("HudTimerActive"));
        r.Idle(60 * 60, () => string.Equals(r.Scene, "0710Ch1ChalChamber", StringComparison.OrdinalIgnoreCase) && KWCutScene.Playing(w) == null);
        Assert.Equal("0710Ch1ChalChamber", r.Scene, ignoreCase: true);
        Assert.Null(KWCutScene.Playing(w));
        r.o.WriteLine($"challenge chamber: {r.Where}");
        r.WalkUntil(600, () => Hp3Game.PendingTravel(w) != null, Hp3Autopilot.P(5740f, 8900f, 16f), Hp3Autopilot.P(5746f, 9190f, 16f));
        r.o.WriteLine($"travel {Hp3Game.PendingTravel(w)} after {r.Scene}");
        Assert.StartsWith("HP3_InsideHub", Hp3Game.PendingTravel(w), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("0700Ch1Chal_InsHubDoor_010", r.Scene, ignoreCase: true);
    }

    // ------------------------------------------------------------------ tests

    [SkippableFact]
    public void Ch1B_CollectsFirstTwoShieldsByInput()
    {
        var r = Start(_o);
        FirstTwoShields(r);
    }

    [SkippableFact]
    public void Ch1B_ClearsCourtyardAndCrossesBellTower()
    {
        var r = Start(_o);
        var w = r.w; var host = r.host; var ron = r.ron;
        // Continue from the far ledge reached by the Room N route.
        Place(r, 785f, 5756f, 1752.65f);
        CourtyardFight(r);
        CourtyardToRoomPPassage(r);
        CrossRoomP(r);
        BellTowerToFinalLedge(r);
        var finalShield = ReachFinalShield(r);
        const string incompleteEnding = "0696Ch1FinalStrFail";
        r.Idle(600, () => string.Equals(r.Scene, incompleteEnding, StringComparison.OrdinalIgnoreCase));
        Assert.True(finalShield.bDeleteMe);
        Assert.Equal(1, ron.GetInventoryCount("ChallengeStar"));
        Assert.Equal(incompleteEnding, r.Scene, ignoreCase: true);
    }

    [SkippableFact]
    public void Ch1B_ThirdShieldUnderTheCourtyardGrate()
    {
        var r = Start(_o);
        Place(r, 2255f, 7400f, 1760f);   // Room P's far side, as CrossRoomP leaves Ron
        // Staging: the courtyard fight won (ImpCombatManagerRoomB's EventToSendWhenDone opens the exit, Mover88).
        r.ron.TriggerEvent(new Name("ExitImpRoomB"), r.ron, r.ron);
        ThirdShield(r);
        CourtyardToRoomPPassage(r);
        CrossRoomP(r);
        Assert.Equal(1, r.ron.GetInventoryCount("ChallengeStar"));
    }

    [SkippableFact]
    public void Ch1B_WinWithEveryShieldReturnsToTheStory()
    {
        var r = Start(_o);
        Hp3Game.ChallengeStarManagerOf(r.w).FindAll();   // staging: every shield of cr + crb found
        Place(r, 4660f, 6734f, 2220f);   // the final ledge, as BellTowerToFinalLedge leaves Ron
        ReachFinalShield(r);
        WinToTheStory(r);
    }

    /// <summary>
    /// H3.12: the whole B map in one run by input — the first map's shields staged as found (see
    /// <see cref="StageFirstMapShields"/>), all four B shields collected, the win, the bean bonus round, the challenge
    /// chamber and the door back to the story (HP3_InsideHub, GState010).
    /// </summary>
    [SkippableFact]
    public void Ch1B_PlaysFromTheStartToTheStoryByInput()
    {
        var r = Start(_o);
        StageFirstMapShields(r.w);
        PlayWholeMap(r);
    }

    /// <summary>The whole B map by input from its start (the first map's shields already found) to the Inside Hub door.</summary>
    internal static void PlayWholeMap(Run r)
    {
        FirstTwoShields(r);
        ReturnAcrossRoomN(r);
        CourtyardFight(r);
        CourtyardToRoomPPassage(r);
        CrossRoomP(r);
        ThirdShield(r);
        CourtyardToRoomPPassage(r);
        CrossRoomP(r);
        BellTowerToFinalLedge(r);
        var finalShield = ReachFinalShield(r);
        r.Idle(120, () => finalShield.bDeleteMe);
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        foreach (var tag in new[] { "CRBS01", "CRBS02", "CRBS03", "CRBS04" }) Assert.True(m.HasChallengeStarBeenFound(tag), $"{tag} collected by input");
        Assert.Equal(m.TotalInLevel(), m.NumFound());
        Assert.Equal(m.TotalInLevel(), r.ron.GetInventoryCount("ChallengeStar"));
        WinToTheStory(r);
    }

    /// <summary>From the B start: the practice room crab, the hidden switch, CRBS01, Room N by platform and anchors, CRBS02 on the west ledge (H3.5/H3.11 route, moved here from Hp3Ch1Tests).</summary>
    internal static void FirstTwoShields(Run r)
    {
        var w = r.w; var host = r.host; var controller = r.controller; var ron = r.ron; var _o = r.o;
        void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints) => r.Follow(ticks, goal, waypoints);
        int shieldsBefore = ron.GetInventoryCount("ChallengeStar");   // the first map's, when staged

        Follow(360, "enter the practice room",
            Hp3Autopilot.P(-1915f, 5248f, 13f),
            Hp3Autopilot.P(-1680f, 5248f, 15f),
            Hp3Autopilot.P(-1616f, 5248f, 14f),
            Hp3Autopilot.P(-1616f, 5390f, 14f));
        var anchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget0"));
        var locked = AimAndLock(host, controller, anchor);
        _o.WriteLine($"Practice anchor {anchor.type} active {anchor.bActive} at {anchor.Location}: locked {locked?.ObjectName} from {ron.Location}");
        Assert.Same(anchor, locked);
        for (int i = 0; i < 240 && (!anchor.bReachedDest || (ron.Location - anchor.Location).Size2D() > 35f || ron.Velocity.Size2D() > 25f); i++)
            host.Step(host.Tick, null);
        Assert.True(anchor.bReachedDest);
        Assert.True(ron.IsInState("StateRetractum"));
        Assert.InRange((ron.Location - anchor.Location).Size2D(), 0f, 35f);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 150 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Practice room landing: Ron {ron.Location} {ron.GetStateName()} {ron.Physics} on {ron.Base}");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.False(ron.IsInState("StateRetractum"));
        Assert.InRange((ron.Location - anchor.Location).Size2D(), 0f, 65f);
        Assert.True(ron.Health > 0);
        var crab = w.AllActors<firecrab>("practicecrab").Single();
        for (int cast = 0; cast < 8 && !crab.bDeleteMe; cast++)
        {
            var towardPit = new Vector(-1410f - crab.Location.X, 6020f - crab.Location.Y, 0).SafeNormal();
            var stance = crab.Location - towardPit * 195f;
            var pushApproach = new Hp3Autopilot(w, new[]
            {
                Hp3Autopilot.P(Math.Clamp(stance.X, -1646f, -1170f), Math.Clamp(stance.Y, 5390f, 5800f), 12f),
            });
            for (int i = 0; i < 110 && !pushApproach.Done; i++)
            {
                var input = new DeviceInput();
                pushApproach.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            if (crab.bDeleteMe) break;
            var crabLock = AimAndLock(host, controller, crab);
            Assert.Same(crab, crabLock);
            _o.WriteLine($"Practice push {cast}: crab {crab.Location}, from {ron.Location} health {ron.Health}");
            for (int i = 0; i < 42; i++) host.Step(host.Tick, null);
        }
        Assert.True(crab.bDeleteMe, $"The practice crab entered the pit at {crab.Location}");
        Assert.Equal("6065Ch1BeatCrabQC_02", KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName, ignoreCase: true);
        for (int i = 0; i < 1500 && KWCutScene.Playing(w) != null; i++) host.Step(host.Tick, null);
        var door = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover112"));
        Assert.NotEqual(0, door.KeyNum);
        var lowerHallDoor = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover115"));
        Assert.NotEqual(0, lowerHallDoor.KeyNum);
        Follow(400, "return to the newly opened lower hall",
            Hp3Autopilot.P(-1593f, 5505f, 15f),
            Hp3Autopilot.P(-1624f, 5248f, 15f),
            Hp3Autopilot.P(-1410f, 5218f, 15f),
            Hp3Autopilot.P(-1410f, 4886f, 14f));
        Follow(240, "reach the hidden Carpe switch",
            Hp3Autopilot.P(-1408f, 4736f, 14f),
            Hp3Autopilot.P(-1144f, 4736f, 18f));
        var secretLever = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger34"));
        var secretPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover30"));
        var secretLock = AimAndLock(host, controller, secretLever);
        _o.WriteLine($"First shield switch: Ron {ron.Location}, camera {controller.vCameraStart()}, target {secretLever.Location} locked {secretLock}");
        Assert.Same(secretLever, secretLock);
        for (int i = 0; i < 1200 && (secretPlatform.KeyNum == 0 || KWCutScene.Playing(w) != null); i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, secretPlatform.KeyNum);
        Assert.Null(KWCutScene.Playing(w));
        Follow(400, "return from the hidden switch to the practice floor",
            Hp3Autopilot.P(-1408f, 4736f, 13f),
            Hp3Autopilot.P(-1408f, 4820f, 11f, jump: true),
            Hp3Autopilot.P(-1408f, 5160f, 15f),
            Hp3Autopilot.P(-1605f, 5238f, 14f),
            Hp3Autopilot.P(-1616f, 5390f, 14f));
        Assert.Same(anchor, AimAndLock(host, controller, anchor));
        for (int i = 0; i < 240 && (!anchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
        Assert.True(anchor.bReachedDest);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Base != secretPlatform; i++) host.Step(host.Tick, null);
        Assert.True(ron.Base == secretPlatform, $"Ron should land on the secret platform at {ron.Location} on {ron.Base}");
        var practiceShield = w.AllActors<ChallengeStar>("CRBS01").Single();
        Follow(200, "take the shield from the high shelf",
            Hp3Autopilot.P(-1235f, 5493f, 14f, jump: true),
            Hp3Autopilot.P(practiceShield.Location.X, practiceShield.Location.Y, 12f));
        for (int i = 0; i < 90 && !practiceShield.bDeleteMe; i++) host.Step(host.Tick, null);
        Assert.True(practiceShield.bDeleteMe, $"Ron should pick up the first shield from {ron.Location}");
        Follow(160, "return from the shield shelf to the practice floor",
            Hp3Autopilot.P(-1240f, 5493f, 14f),
            Hp3Autopilot.P(-1240f, 5700f, 14f));
        Follow(300, "pass the practice room gate",
            Hp3Autopilot.P(-1275f, 5728f, 16f),
            Hp3Autopilot.P(-1085f, 5728f, 15f));

        var cavernPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover25"));
        Follow(180, "reach the cavern ledge", Hp3Autopilot.P(-774f, 5760f, 16f));
        var cavernAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget3"));
        Assert.Same(cavernAnchor, AimAndLock(host, controller, cavernAnchor));
        for (int i = 0; i < 240 && (!cavernAnchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
        Assert.True(cavernAnchor.bReachedDest);
        for (int i = 0; i < 360 && (cavernPlatform.bInterpolating || (ron.Location - cavernPlatform.Location).Size2D() > 26f); i++)
            host.Step(host.Tick, null);
        Assert.True(!cavernPlatform.bInterpolating && (ron.Location - cavernPlatform.Location).Size2D() <= 26f,
            $"Wait for the platform below Ron at {ron.Location}: platform {cavernPlatform.Location}, key {cavernPlatform.KeyNum}");
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Base != cavernPlatform; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Room N platform landing: Ron {ron.Location} on {ron.Base}, platform {cavernPlatform.Location}");
        Assert.Same(cavernPlatform, ron.Base);
        for (int i = 0; i < 120 && (cavernPlatform.KeyNum != 0 || cavernPlatform.bInterpolating); i++) host.Step(host.Tick, null);
        var cavernExit = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget28"));
        Assert.Same(cavernExit, AimAndLock(host, controller, cavernExit));
        for (int i = 0; i < 240; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.InRange((ron.Location - cavernExit.Location).Size2D(), 0f, 85f);
        Assert.True(ron.Location.Z > 1730f, $"Ron should land on the far cavern ledge at {ron.Location}");

        Follow(150, "approach the north anchor from the side ledge", Hp3Autopilot.P(785f, 5756f, 14f));
        var northAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget37"));
        var northLock = AimAndLock(host, controller, northAnchor);
        _o.WriteLine($"Room N north anchor {northAnchor.Location} {northAnchor.type} active {northAnchor.bActive}, locked {northLock} from {ron.Location}");
        Assert.Same(northAnchor, northLock);
        for (int i = 0; i < 240 && (!northAnchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
        Assert.True(northAnchor.bReachedDest);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        var shieldSwitch = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger8"));
        var shieldLock = AimAndLock(host, controller, shieldSwitch);
        _o.WriteLine($"Room N shield switch {shieldSwitch.Location} {shieldSwitch.vulnerableToClass?.Name}: locked {shieldLock} from {ron.Location}, camera {controller.vCameraStart()}, Ron base {ron.Base}");
        Assert.Same(shieldSwitch, shieldLock);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        var shieldAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget21"));
        var shieldAccess = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover113"));
        Assert.NotEqual(0, shieldAccess.KeyNum);
        Assert.True(shieldAnchor.bActive);
        Assert.Same(shieldAnchor, AimAndLock(host, controller, shieldAnchor));
        for (int i = 0; i < 240 && (!shieldAnchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
        Assert.True(shieldAnchor.bReachedDest);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Room N shield approach landing: Ron {ron.Location} {ron.GetStateName()} {ron.Physics} on {ron.Base}");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.InRange((ron.Location - shieldAnchor.Location).Size2D(), 0f, 85f);
        Follow(75, "reach the west lip of the stone pedestal", Hp3Autopilot.P(-145f, 6348f, 10f));
        var balconyAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget38"));
        Assert.Same(balconyAnchor, AimAndLock(host, controller, balconyAnchor));
        for (int i = 0; i < 240 && (!balconyAnchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
        Assert.True(balconyAnchor.bReachedDest);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Room N balcony landing: Ron {ron.Location} on {ron.Base}");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.True(ron.Location.Z > 1970f, $"Ron should land on the shield balcony at {ron.Location}");
        var balconyDoor = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover2"));
        Assert.NotEqual(0, balconyDoor.KeyNum);
        var cavernShield = w.AllActors<ChallengeStar>("CRBS02").Single();
        Follow(360, "collect the cavern shield",
            Hp3Autopilot.P(-1164f, 6300f, 15f),
            Hp3Autopilot.P(-1164f, 5787f, 15f),
            Hp3Autopilot.P(cavernShield.Location.X, cavernShield.Location.Y, 12f));
        Assert.True(cavernShield.bDeleteMe);
        Assert.Equal(shieldsBefore + 2, ron.GetInventoryCount("ChallengeStar"));
    }

    /// <summary>From the far Room N ledge: into Room O, all four imps beaten with their own crackers, through the exit to the Room P passage.</summary>
    internal static void CourtyardFight(Run r)
    {
        var w = r.w; var host = r.host; var controller = r.controller; var ron = r.ron; var _o = r.o;
        void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints) => r.Follow(ticks, goal, waypoints);
        Follow(480, "enter the courtyard",
            Hp3Autopilot.P(1065f, 5756f, 15f),
            Hp3Autopilot.P(1065f, 6274f, 15f),
            Hp3Autopilot.P(1460f, 6274f, 18f));
        var gate = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover3"));
        Assert.NotEqual(0, gate.KeyNum);
        var fight = w.AllActors<ImpCombatManager>("ImpCombatManagerRoomB").Single();
        Assert.True(fight.IsInState("StateActive"));
        _o.WriteLine($"Courtyard completion event {fight.EventToSendWhenDone}");
        var imps = w.AllActors<Imp>("ImpFightB").ToArray();
        // H3.12: the imps move (the ported ImpController: run to throwing spots, evade, taunt); fought by input with
        // Hp3Ch1Tests.FightImps, keeping on the move between two spots in the middle of the courtyard.
        Hp3Ch1Tests.FightImps(w, host, controller, ron, _o, imps, round => new Vector(1496f, round % 2 == 0 ? 6232f : 6320f, 0f), rounds: 40);        Assert.False(fight.IsInState("StateActive"));
        var exit = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover88"));
        for (int i = 0; i < 1200 && (exit.KeyNum == 0 || KWCutScene.Playing(w) != null); i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, exit.KeyNum);
    }

    /// <summary>Room P: Carpe Retractum to RetractumTarget39 over the secret opening.</summary>
    internal static void CrossRoomP(Run r)
    {
        var w = r.w; var host = r.host; var controller = r.controller; var ron = r.ron; var _o = r.o;
        void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints) => r.Follow(ticks, goal, waypoints);
        var target = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget39"));
        Assert.Same(target, AimAndLock(host, controller, target));
        for (int i = 0; i < 240; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        _o.WriteLine($"Room P landing: Ron {ron.Location} on {ron.Base}, target landing {target.LandingActor} offset {target.vTargetOffset}");
        Assert.True(ron.Location.Y > 7280f, $"Ron should land beyond the Room P gap from {ron.Location}");
    }

    /// <summary>The bell tower: both blocks, the three ropes (LastRobin), the tower platforms and anchors to the final ledge.</summary>
    internal static void BellTowerToFinalLedge(Run r)
    {
        var w = r.w; var host = r.host; var controller = r.controller; var ron = r.ron; var _o = r.o;
        void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints) => r.Follow(ticks, goal, waypoints);
        Follow(360, "reach the bell tower approach",
            Hp3Autopilot.P(2255f, 7618f, 16f),
            Hp3Autopilot.P(2618f, 7618f, 16f),
            Hp3Autopilot.P(2665f, 7490f, 16f),
            Hp3Autopilot.P(2665f, 7310f, 16f));
        _o.WriteLine($"Bell tower approach: Ron {ron.Location} on {ron.Base}, scene {KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName}");
        foreach (var (switchName, blockName) in new[] { ("SpellTrigger5", "Mover49"), ("SpellTrigger4", "Mover70") })
        {
            var ropeSwitch = Assert.IsType<SpellTrigger>(w.FindActor(switchName));
            var locked = AimAndLock(host, controller, ropeSwitch);
            _o.WriteLine($"Bell tower block {ropeSwitch.Location} {ropeSwitch.vulnerableToClass?.Name}: locked {locked} from {ron.Location}");
            Assert.Same(ropeSwitch, locked);
            var block = Assert.IsAssignableFrom<Mover>(w.FindActor(blockName));
            for (int i = 0; i < 180 && (block.KeyNum == 0 || block.bInterpolating || ron.IsInState("StateRetractum")); i++) host.Step(host.Tick, null);
            Assert.NotEqual(0, block.KeyNum);
            _o.WriteLine($"Bell tower released block {block.Location}, key {block.KeyNum}");
        }
        var firstStep = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover70"));
        var secondStep = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover49"));
        Follow(210, "jump to the lower bell tower block",
            Hp3Autopilot.P(2690f, 7232f, 12f, jump: true),
            Hp3Autopilot.P(2828f, 7228f, 16f));
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Bell tower block landing at {ron.Location} on {ron.Base}");
        Assert.Same(firstStep, ron.Base);
        Follow(210, "jump to the upper bell tower block",
            Hp3Autopilot.P(2904f, 7167f, 10f, jump: true),
            Hp3Autopilot.P(2904f, 7078f, 10f));
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        Assert.True(ron.Base == secondStep, $"Ron should land on the second block at {ron.Location} on {ron.Base}");
        Follow(210, "jump into the bell tower",
            Hp3Autopilot.P(2918f, 7078f, 8f, jump: true),
            Hp3Autopilot.P(3010f, 7078f, 13f));
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Bell tower landing: Ron {ron.Location} on {ron.Base}, scene {KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName}");
        Assert.True(ron.Location.Z > 1980f);
        Follow(230, "reach the bell tower controls",
            Hp3Autopilot.P(3150f, 7078f, 14f),
            Hp3Autopilot.P(3278f, 7078f, 14f));
        var bellOrder = w.AllActors<HP.Game.HP3.kwGame.RoundRobin>("LastRobin").Single();
        foreach (var name in new[] { "SpellTrigger29", "SpellTrigger27", "SpellTrigger26" })
        {
            var bellSwitch = Assert.IsType<SpellTrigger>(w.FindActor(name));
            var bellLock = AimAndLock(host, controller, bellSwitch);
            _o.WriteLine($"Bell tower rope: Ron {ron.Location} aim {bellSwitch.Location} at {bellLock}");
            Assert.Same(bellSwitch, bellLock);
            int previous = bellOrder.outEventIndex;
            for (int i = 0; i < 240 && (bellOrder.outEventIndex == previous || ron.IsInState("StateRetractum") || KWCutScene.Playing(w) != null); i++) host.Step(host.Tick, null);
            Assert.Equal(previous + 1, bellOrder.outEventIndex);
            Assert.Null(KWCutScene.Playing(w));
        }
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        foreach (var name in new[] { "Mover65", "Mover66", "Mover67", "Mover81", "Mover82" })
        {
            var mover = Assert.IsAssignableFrom<Mover>(w.FindActor(name));
            Assert.NotEqual(0, mover.KeyNum);
        }
        var firstTowerPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover82"));
        _o.WriteLine($"Bell tower after ropes: Ron {ron.Location} {ron.GetStateName()} {ron.Physics}, controller {controller.GetStateName()}, scene {KWCutScene.Playing(w)?.ScriptFileName}");
        Follow(210, "jump onto the first raised tower platform",
            Hp3Autopilot.P(3283f, 7078f, 14f, jump: true),
            Hp3Autopilot.P(3468f, 7044f, 16f));
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        Assert.True(ron.Base == firstTowerPlatform, $"Ron should land on the first tower platform at {ron.Location} on {ron.Base}");
        var towerAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget12"));
        // Two tries: a pixie's hit can break the first pull (the tower's pixies keep attacking).
        for (int attempt = 0; attempt < 2 && !towerAnchor.bReachedDest; attempt++)
        {
            Assert.Same(towerAnchor, AimAndLock(host, controller, towerAnchor));
            for (int i = 0; i < 240 && (!towerAnchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
            _o.WriteLine($"tower anchor pull {attempt}: reached {towerAnchor.bReachedDest}, Ron {ron.Location} {ron.GetStateName()} health {ron.Health}");
        }
        Assert.True(towerAnchor.bReachedDest);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        var secondTowerPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover81"));
        Assert.True(ron.Base == secondTowerPlatform, $"Ron should land on the second tower platform at {ron.Location} on {ron.Base}");
        var lastAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget18"));
        var lastLock = AimAndLock(host, controller, lastAnchor);
        _o.WriteLine($"Final shield crossing: anchor {lastAnchor.type}, active {lastAnchor.bActive}, {lastAnchor.Location}, locked {lastLock} from {ron.Location}");
        Assert.Same(lastAnchor, lastLock);
        for (int i = 0; i < 240; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.True(ron.Location.X > 4500f, $"Ron should land on the final ledge at {ron.Location}");
    }
}
