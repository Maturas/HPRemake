using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hog1;
using HP.Game.HP1.Hog2;
using HP.Game.HP1.HProps;
using HP.Game.HP1.Hub3;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>
/// M4.3 Chapter 3 systems on the real maps (docs/milestones/M4.3.md §2): Lumos and Quirrell's lesson, gargoyles, the
/// dungeon pieces (ingredients, cauldron, house points, Bloody Baron, wind), the troll chase and the bathroom troll,
/// co-op bosses. Scripted scenarios (no golden data yet — the recordings are listed in M4.3.md §1).
/// </summary>
public class M43SystemsTests
{
    readonly ITestOutputHelper _o;
    public M43SystemsTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static World LoadMap(string map, out Harry h) => LoadTut3(out h, map);

    static List<string> Sounds(World w, int ticks, InputFrame f = default)
    {
        var s = new List<string>();
        Run(w, ticks, f, s);
        return s;
    }

    /// <summary>Puts a pawn at a spot, standing (falling to the floor), zero velocity.</summary>
    static void Put(World w, Pawn p, Vector at, int yaw = 0)
    {
        Assert.True(w.FarMoveActor(p, at, false, false), "could not place " + p + " at " + at);
        p.Rotation = new Rotator(0, yaw, 0);
        if (p is PlayerPawn pp) pp.ViewRotation = p.Rotation;
        p.Velocity = p.Acceleration = Vector.Zero;
        p.SetPhysics(EPhysics.PHYS_Falling);
    }

    // ------------------------------------------------------------------------------------------------ Lumos + lesson

    [SkippableFact]
    public void LumosLessonTeachesTheSpellAndStartsTheLevelChangeCutScene()
    {
        var w = LoadMap("Lev3_Intro", out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        Assert.Equal(typeof(spelllumas), slt.Spell);
        Assert.Equal(12f, slt.DrawTime);
        Assert.Equal("CUTFLIPBEGIN", slt.Event.Text);
        Assert.NotNull(GestureLibrary.Get(slt.SpellGesture));
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        Assert.Equal(1f, LessonRound(w, slt, 1f));
        int rounds = 1;
        while (!slt.bDeleteMe && rounds < 6) { LessonRound(w, slt, 1f); rounds++; }
        Assert.Equal(4, rounds);
        Assert.Equal(before + 50, h.numHousePointsHarry);
        Assert.Contains(typeof(spelllumas), ((baseWand)h.Weapon).spellList);
        var end = (CutScene)w.FindActor("CutScene4");
        bool played = false;
        for (int i = 0; i < 900 && !played; i++) { Run(w, 1); played = end.bPlaying; }
        Assert.True(played, "CutScene4 (CUTFLIPBEGIN → Lev3_Lumos) did not start after the lesson");
    }

    /// <summary>Owner's option "Lesson attempts: one" on Quirrell's lesson: the first passed draw ends it with the graded points.</summary>
    [SkippableFact]
    public void LumosLessonOneAttemptOptionEndsAfterTheFirstPassedDraw()
    {
        var w = LoadMap("Lev3_Intro", out var h);
        w.SetOption(SpellLearnTrigger.LessonOneAttemptOption, true);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        float bad = LessonRound(w, slt, 0.2f);
        Assert.True(bad < slt.PassMark[0]);
        Assert.False(slt.bDeleteMe);
        Assert.Equal(1f, LessonRound(w, slt, 1f));
        var end = (CutScene)w.FindActor("CutScene4");
        bool played = false;
        for (int i = 0; i < 900 && !played; i++) { Run(w, 1); played = end.bPlaying; }
        Assert.True(slt.bDeleteMe);
        Assert.Equal(before + 20, h.numHousePointsHarry);
        Assert.True(played);
    }

    [SkippableFact]
    public void LumosSpellLoopsItsAnimAndSaysOneOfFourIncantations()
    {
        var w = LoadMap("Lev3_Lumos", out var h);
        var heard = new HashSet<string>();
        for (int i = 0; i < 40; i++)
        {
            var s = (spelllumas)w.SpawnActor(typeof(spelllumas), h, Name.None, h.Location + new Vector(0, 0, 100), default, h);
            Assert.Equal("all", s.AnimSequence.Text);
            int n0 = w.Events.Count;
            s.PlayIncantateSound(false);
            heard.Add(w.Events.Skip(n0).First(e => e.Kind == SimEventKind.PlaySound).Asset);
            s.Destroy();
        }
        Assert.Subset(new HashSet<string> { "HPSounds.Har_inc.lumos6", "HPSounds.Har_inc.lumos7", "HPSounds.Har_inc.lumos8", "HPSounds.Har_inc.Spells12" }, heard);
        Assert.True(heard.Count >= 3);
    }

    [SkippableFact]
    public void GargoyleIsRedUntilTriggeredThenTurnsGreenWithAGrowlAndForwardsItsEvent()
    {
        var w = LoadMap("Lev3_Lumos", out var h);
        var g = (gargoyle)w.FindActor("gargoyle8");
        Run(w, 30);
        Assert.True(g.IsInState("lookaround"));
        Assert.Equal("red", g.AnimSequence.Text);
        Assert.True(g.ignoreCutCam);
        g.Trigger(h, h);
        Assert.True(g.IsInState("green"));
        var s = Sounds(w, 120);
        Assert.Contains("HPSounds.critters2_sfx.gargoyle_eyes_growl", s);
        Run(w, 240);
        Assert.Equal("green", g.AnimSequence.Text);
        Assert.True(h.IsInState("PlayerWalking"), "ignoreCutCam: the camera look must not take Harry");
    }

    [SkippableFact]
    public void H202GargoyleStartsWithoutParticlesAndLightsThemWhenTriggered()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var g = (H202Gargoyle)w.FindActor("H202Gargoyle0");
        Run(w, 5);
        Assert.True(g.IsInState("lookaround"));
        Assert.Equal("red", g.AnimSequence.Text);
        g.Trigger(h, h);
        Run(w, 90);
        Assert.Equal("green", g.AnimSequence.Text);
        if (g.attachedParticleClass != null) Assert.NotNull(g.attachedParticleFX);
    }

    // ------------------------------------------------------------------------------------------------ dungeons

    [SkippableFact]
    public void DittanyIsTakenByHarrysTouch()
    {
        var w = LoadMap("Lev3_DungeonB", out var h);
        var d = w.FindActor("Dittany1");
        Assert.False(h.bHasDittany);
        Put(w, h, d.Location + new Vector(0, 0, 30));
        var s = Sounds(w, 30);
        Assert.True(d.bDeleteMe);
        Assert.True(h.bHasDittany);
        Assert.Contains("HPSounds.hub3_sfx.troll_booger_squish", s);
    }

    [SkippableFact]
    public void IngredientPickupsSetTheirTravelFlags()
    {
        var w = LoadMap("Lev3_Dungeon", out var h);
        var molly = w.AllActors<Molly>().First();
        var bark = w.AllActors<WiggentreeBark>().First();
        molly.Touch(h);
        bark.Touch(h);
        Run(w, 2);
        Assert.True(h.bHasMoly);
        Assert.True(h.bHasBark);
        Assert.True(molly.bDeleteMe && bark.bDeleteMe);
        var w2 = LoadMap("Lev3_DungeonB", out var h2);
        var mucus = w2.AllActors<FlobberwormMucus>().First();
        mucus.Touch(h2);
        Run(w2, 2);
        Assert.True(h2.bHasMucus);
    }

    [SkippableFact]
    public void SnapesRemoveHousePointsTakesThree()
    {
        var w = LoadMap("Lev3_DungeonB", out var h);
        var g = (GiveHousePoints)w.FindActor("GiveHousePoints0");
        Assert.Equal(-3, g.HousePoints);
        int before = h.numHousePointsHarry;
        g.Touch(h);
        Assert.Equal(before, h.numHousePointsHarry);
        g.Trigger(h, h);
        Assert.Equal(before - 3, h.numHousePointsHarry);
    }

    [SkippableFact]
    public void CauldronStaysBlueWithoutABottleAndAdvancesWithTheRightOne()
    {
        var w = LoadMap("Lev3_Dungeon", out var h);
        var c = w.AllActors<PotionsMasterCauldron>().First();
        Run(w, 200);
        Assert.True(c.IsInState("blueState"));
        Assert.IsType<HP.Game.HP1.HPParticle.Cauldron_Blue>(c.attachedParticleFX);
        c.Bump(h);
        Assert.True(c.IsInState("blueState"));
        h.quickInventory = (baseProps)w.SpawnActor(typeof(PotionBottleBlue), h, Name.None, h.Location, default, h);
        c.Bump(h);
        Assert.True(c.IsInState("greenState"));
        Assert.Null(h.quickInventory);
        h.GotoState("PlayerWalking");
        Run(w, 300);
        Assert.IsType<HP.Game.HP1.HPParticle.Cauldron_Green>(c.attachedParticleFX);
        h.quickInventory = (baseProps)w.SpawnActor(typeof(PotionBottleRed), h, Name.None, h.Location, default, h);
        c.Bump(h);
        Assert.True(c.IsInState("failed"));
        h.GotoState("PlayerWalking");
        Run(w, 200);
        Assert.True(c.IsInState("blueState"));
    }

    [SkippableFact]
    public void BloodyBaronWaitsForItsTriggerFloatsAndHurtsHarryOnContact()
    {
        var w = LoadMap("Lev3_DungeonB", out var h);
        var b = (BloodyBaron)w.FindActor("BloodyBaron1");
        Run(w, 10);
        Assert.True(b.IsInState("idle"));
        b.Trigger(h, h);
        Assert.True(b.IsInState("patrol"));
        var start = b.Location;
        Run(w, 120);
        Assert.True(VSize(b.Location - start) > 10f, "the baron did not move");
        Assert.Equal(EPhysics.PHYS_Flying, b.Physics);
        float life = h.lifePotions;
        Put(w, h, b.Location);
        h.SetPhysics(EPhysics.PHYS_Walking);
        Run(w, 2);
        Assert.True(b.IsInState("stunned"), "state " + b.GetStateName());
        Assert.Equal(life - 10f, h.lifePotions);
        Run(w, 300);
        Assert.True(b.IsInState("patrol") || b.IsInState("stunned"));
    }

    static float VSize(Vector v) => v.Size();

    [SkippableFact]
    public void DestroyTriggerRemovesTheGhostWhenHarryEntersIt()
    {
        var w = LoadMap("Lev3_DungeonB", out var h);
        var dt = (DestroyTrigger)w.FindActor("DestroyTrigger0");
        var ghost = w.FindActor("BloodyBaron1");
        dt.Touch(h);
        Assert.True(ghost.bDeleteMe);
        Assert.True(dt.bDeleteMe);
    }

    [SkippableFact]
    public void TriggerWindRampsItsSpeedOnEachToggle()
    {
        var w = LoadMap("Lev3_Dungeon", out var h);
        var wind = w.AllActors<HP.Game.HP1.Engine.TriggerWind>().First();
        Assert.True(wind.IsInState("TriggerToggles"));
        Assert.Equal(250f, wind.InitialWindSpeed);
        Run(w, 5);
        Assert.Equal(0f, wind.WindSpeed);
        wind.Trigger(h, h);
        Run(w, (int)(wind.ChangeTime * 60f) + 10);
        Assert.Equal(250f, wind.WindSpeed);
        wind.Trigger(h, h);
        Run(w, (int)(wind.ChangeTime * 60f) + 10);
        Assert.Equal(0f, wind.WindSpeed);
    }

    [SkippableFact]
    public void DungeonCharactersIdleAndTheTeleporterIsADestinationOnly()
    {
        var w = LoadMap("Lev3_Dungeon", out var h);
        Run(w, 60);
        var ron = w.AllActors<H202Ron>().First();
        Assert.Equal("breathe", ron.AnimSequence.Text);
        var tp = w.AllActors<HP.Game.HP1.Engine.Teleporter>().First();
        Assert.False(tp.bCollideActors);
        var w2 = LoadMap("Lev3_Intro", out _);
        Run(w2, 30);
        Assert.Equal("breath", w2.AllActors<H202Draco>().First().AnimSequence.Text);
    }

    // ------------------------------------------------------------------------------------------------ troll chase

    /// <summary>Lev3_Troll after its intro: the chase encounter started as CutScene0's last line does (trigger EricSezRUN).</summary>
    static BossTrollChase StartChase(World w, Harry h)
    {
        var troll = w.AllActors<BossTrollChase>().First();
        Assert.True(troll.IsInState("stateIdle"));
        // CutScene0 (stopped by the loader) walks the troll through the crashed wall to TrollRoar (CutMark11).
        Assert.True(w.FarMoveActor(troll, w.FindActor("CutMark11").Location + new Vector(0, 0, 60f), false, false));
        var bet = (BossEncounterTrigger)w.FindActor("BossEncounterTrigger0");
        bet.Trigger(h, h);
        Assert.Same(troll, h.BossTarget);
        Assert.True(h.bReverseInput);
        Assert.True(troll.IsInState("stateDoRoar"));
        return troll;
    }

    [SkippableFact]
    public void TrollChaseStartsRunsAndClubsAStandingHarry()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartChase(w, h);
        // Harry 600 units ahead of the troll along the corridor (+X), standing still.
        Put(w, h, troll.Location + new Vector(600f, 0f, 20f), 0);
        Run(w, 30);
        Run(w, 40);
        Assert.True(troll.IsInState("patrol"), "after the 1 s roar: " + troll.GetStateName());
        float d = (troll.Location - h.Location).Size();
        if (d > 200f) Assert.InRange(troll.GroundSpeed, System.Math.Min(800f, troll.MinGroundSpeed + d - 200f) - 20f, System.Math.Min(800f, troll.MinGroundSpeed + d - 200f) + 20f);
        var sounds = new List<string>();
        int t = 0;
        while (!h.IsInState("stateDead") && t++ < 60 * 30) Run(w, 1, default, sounds);
        _o.WriteLine($"Harry dead after {t} ticks, troll {troll.GetStateName()} at {troll.Location}, harry {h.Location}");
        Assert.True(h.IsInState("stateDead"), "Harry was never clubbed; troll " + troll.GetStateName() + " d " + (troll.Location - h.Location).Size());
        Assert.True(h.bClubDeath);
        Assert.Contains("HPSounds.Hub3_sfx.troll_club_hit", sounds);
        Run(w, 240);
        Assert.True(troll.IsInState("stateStompOnHarry"));
        Assert.True(h.bAllowHarryToDie);
    }

    [SkippableFact]
    public void TrollChaseSpeedFollowsTheDistanceAndIgnoresHarryAfterTheEncounterStops()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartChase(w, h);
        Put(w, h, troll.Location + new Vector(1500f, 0f, 20f), 0);
        Run(w, 70);
        Assert.True(troll.IsInState("patrol"));
        Run(w, 1);
        float d = (troll.Location - h.Location).Size();
        Assert.InRange(troll.GroundSpeed, troll.MinGroundSpeed, 800f);
        Assert.True(troll.GroundSpeed > troll.MinGroundSpeed + 300f, $"speed {troll.GroundSpeed} at d {d}");
        troll.StopBossEncounter();
        Assert.True(troll.bIgnoreHarry);
        Assert.Null(h.BossTarget);
        Run(w, 2);
        Assert.Equal(troll.MinGroundSpeed, troll.GroundSpeed);
    }

    [SkippableFact]
    public void TrollClubsTheHarryThatGotBehindIt()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartChase(w, h);
        Run(w, 70);
        Put(w, h, troll.Location + new Vector(-300f, 0f, 20f), 0);
        Run(w, 2);
        Assert.True(troll.IsInState("stateMoveToHarryAndClubHim"), troll.GetStateName().Text);
        Assert.True(h.IsInState("CutIdleing") || h.IsInState("stateDead"));
        int t = 0;
        while (!h.IsInState("stateDead") && t++ < 60 * 20) Run(w, 1);
        Assert.True(h.IsInState("stateDead"));
        Assert.True(h.bClubDeath);
    }

    [SkippableFact]
    public void TrollChaseIsCoopEveryHarryEntersAndTheNearestIsClubbed()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(1);
        host.AddPlayer(2);
        var h2 = (Harry)host.PawnOf(1);
        var h3 = (Harry)host.PawnOf(2);
        Run(w, 5);
        var troll = StartChase(w, h);
        Assert.Same(troll, h2.BossTarget);
        Assert.Same(troll, h3.BossTarget);
        Assert.True(h2.bReverseInput && h3.bReverseInput);
        Put(w, h, troll.Location + new Vector(900f, 60f, 20f), 0);
        Put(w, h2, troll.Location + new Vector(500f, 0f, 20f), 0);
        Put(w, h3, troll.Location + new Vector(1200f, -60f, 20f), 0);
        int t = 0;
        while (!h.IsInState("stateDead") && !h2.IsInState("stateDead") && !h3.IsInState("stateDead") && t++ < 60 * 30)
        {
            for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty);
            w.Tick(Dt);
        }
        _o.WriteLine($"coop: h2 idx {h2.PlayerIndex} isPlayer {h2.bIsPlayer} hidden {h2.bCoopCutHidden} spect {h2.bSoloSpectator}");
        _o.WriteLine($"t {t}: h {h.GetStateName()} h2 {h2.GetStateName()} h3 {h3.GetStateName()} troll {troll.GetStateName()} victim {troll.CoopVictim?.ObjectName} at {troll.Location} h2 {h2.Location}");
        Assert.True(h2.IsInState("stateDead"), "the nearest Harry (player 2) should be clubbed first");
        Assert.False(h.IsInState("stateDead"));
        Assert.Same(h2, troll.CoopVictim);
    }

    [SkippableFact]
    public void CameraTriggerPutsTheCameraIntoTheTrollChaseState()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartChase(w, h);
        var ct = (CameraTrigger)w.FindActor("CameraTrigger0");
        // The map's byte 8 is CAM_Patrol in the shipped enum (CAM_Combat was removed after the map was saved, so the
        // designers' CAM_TrollChase became CAM_Patrol): the original switches to PatrolState here. Checked as data; the
        // chase camera actually seen in the original is a beat for the trace agent (M4.3 §1 troll_intro).
        Assert.Equal(CameraTrigger.ECameraState.CAM_Patrol, ct.CameraState);
        ct.Touch(h);
        Assert.True(h.Cam.IsInState("PatrolState"));
        Run(w, 30);
        h.Cam.GotoState("TrollChaseState");
        Assert.Equal(240f, h.Cam.CameraDistance);
        Run(w, 120);
        Assert.True(h.Cam.IsInState("TrollChaseState"));
        // The camera sits on the far side of Harry from the troll.
        var toTroll = troll.Location - h.Location; toTroll.Z = 0;
        var toCam = h.Cam.Location - h.Location; toCam.Z = 0;
        Assert.True(Vector.Dot(toTroll, toCam) < 0f, $"camera {h.Cam.Location} harry {h.Location} troll {troll.Location}");
    }

    // ------------------------------------------------------------------------------------------------ bathroom troll

    /// <summary>
    /// Lev3_Troll's bathroom as StartTrollBossCutScene leaves it: Ron teleported to CutMark52, Harry at CutMark19; then
    /// the cut scene's triggers: bathroomron, BTrollEncounterTrigger.
    /// </summary>
    static BathroomTroll StartBathroom(World w, Harry h, params Harry[] others)
    {
        var ron = (BathroomRon)w.FindActor("BathroomRon0");
        var troll = (BathroomTroll)w.FindActor("BathroomTroll0");
        var club = (BathroomClub)w.FindActor("BathroomClub0");
        Assert.Same(troll, club.ClubTarget);
        Assert.Same(troll, h.BossTarget);           // Initial.BeginState
        Assert.True(w.FarMoveActor(ron, w.FindActor("CutMark52").Location + new Vector(0, 0, 10f), false, false));
        Put(w, h, w.FindActor("CutMark19").Location + new Vector(0, 0, 10f), 0);
        for (int i = 0; i < others.Length; i++) Put(w, others[i], w.FindActor("CutMark19").Location + new Vector(-60f * (i + 1), 0, 10f), 0);
        Run(w, 30);
        ron.Trigger(h, h);
        Assert.True(troll.IsInState("Combat"));
        Assert.True(club.IsInState("Levitating"));
        Assert.True(ron.IsInState("casting"));
        Assert.True(h.Cam.bUseBattleCam);
        var bet = (BossEncounterTrigger)w.FindActor("BossEncounterTrigger1");
        bet.Trigger(h, h);
        Assert.Same(troll, h.BossTarget);
        Assert.Equal(typeof(spellFastFlip), ((baseWand)h.Weapon).curSpell);
        return troll;
    }

    [SkippableFact]
    public void BathroomTrollThrowsTheFiveObjectsInOrderWhileTheClubRises()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartBathroom(w, h);
        var club = (BathroomClub)w.FindActor("BathroomClub0");
        var ron = (BathroomRon)w.FindActor("BathroomRon0");
        float z0 = club.Location.Z;
        var thrown = new List<string>();
        var sounds = new List<string>();
        var seen = new HashSet<Actor>();
        bool ronHurt = false;
        float life0 = h.lifePotions;
        for (int t = 0; t < 60 * 25; t++)
        {
            Run(w, 1, default, sounds);
            if (troll.ThrownObject != null && seen.Add(troll.ThrownObject)) thrown.Add(troll.ThrownObject.GetType().Name);
            ronHurt |= ron.IsInState("stateHurt");
        }
        _o.WriteLine("thrown: " + string.Join(", ", thrown) + $"; club {club.GetStateName()} z {club.Location.Z - z0:F1}; ron hurt {ronHurt}; harry life {life0} -> {h.lifePotions}; ThrowRate {troll.ThrowRate}");
        Assert.True(thrown.Count >= 3, "fewer than 3 throws in 25 s");
        string[] order = { "TrollThrowPipe", "TrollThrowToilet", "TrollThrowSink", "TrollThrowStone", "TrollThrowWood" };
        for (int i = 0; i < thrown.Count; i++) Assert.Equal(order[i % 5], thrown[i]);
        Assert.True(club.IsInState("MovingState") || club.Location.Z - z0 > 5f, "the club did not rise");
        Assert.Contains("HPSounds.Hub5_sfx.whoosh2", sounds);
        // The script names critters_sfx; the sound lives in critters2_sfx (AllPortedSoundsResolveInThePackages fixed the path).
        Assert.Contains("HPSounds.critters2_sfx.troll_grabs_object1", sounds);
        // Open item (M4.3 §1 troll_bath_throws): in the sim the thrown objects fall short and come to rest on the floor
        // (Landed, no HitWall) and vanish without breaking; whether the original breaks them on the floor is for the trace.
        Assert.All(seen.Take(seen.Count - 1), o => Assert.True(o.bDeleteMe));
    }

    [SkippableFact]
    public void FlipendoBreaksAThrownObjectIntoFragmentsThatSettleAndVanish()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = (BathroomTroll)w.FindActor("BathroomTroll0");
        var sink = (BaseToiletObject)w.SpawnActor(typeof(TrollThrowSink), troll, Name.None, w.FindActor("CutMark45").Location + new Vector(0f, 0f, 80f), default, troll);
        Assert.True(sink.IsInState("HoldingState"));
        sink.ThrowObject(w.FindActor("CutMark19"));
        sink.GotoState("FlyingState");
        Run(w, 3);
        Assert.False(sink.bDeleteMe);
        Assert.Empty(w.AllActors<TrollThrowBaseFragment>());
        int n0 = w.Events.Count;
        sink.TakeSpellEffect(null);
        Assert.True(sink.bDeleteMe);
        var frags = w.AllActors<TrollThrowBaseFragment>().Where(f => !f.bDeleteMe).ToList();
        Assert.Equal(6, frags.Count);
        Assert.Contains(w.Events.Skip(n0), e => e.Kind == SimEventKind.PlaySound && e.Asset == "HPSounds.hub3_sfx.hit_sink");
        var s = Sounds(w, 60 * 10);
        Assert.All(frags, f => Assert.True(f.bDeleteMe, f + " still flying at " + f.Location));
        Assert.Contains(s, x => x == "HPSounds.hub3_sfx.fall_sink_pieces" || x == "HPSounds.hub3_sfx.fall_toilet_pieces");
    }

    [SkippableFact]
    public void ThrownObjectsHurtHarryAndRonAndRonsHitPushesTheClubBack()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartBathroom(w, h);
        var club = (BathroomClub)w.FindActor("BathroomClub0");
        var ron = (BathroomRon)w.FindActor("BathroomRon0");
        var toilet = (BaseToiletObject)w.SpawnActor(typeof(TrollThrowToilet), troll, Name.None, h.Location + new Vector(100f, 0f, 60f), default, troll);
        toilet.ThrowObject(h);
        toilet.GotoState("FlyingState");
        float life = h.lifePotions;
        toilet.HitWall(new Vector(-1f, 0f, 0f), h);
        Assert.Equal(life - 15f, h.lifePotions);
        Assert.True(toilet.bDeleteMe);
        // The club far enough along its path, then Ron is hit.
        int t = 0;
        while (!club.IsInState("MovingState") && t++ < 60 * 60) Run(w, 1);
        Assert.True(club.IsInState("MovingState"), "club never left Levitating: " + club.GetStateName());
        Run(w, 60 * 5);
        float before = club.RemainingTimeToHit;
        ron.TakeDamage(8, null, ron.Location, Vector.Zero, Name.None);
        Assert.True(ron.IsInState("stateHurt"));
        Assert.True(club.bGoBackwards);
        Run(w, 30);
        Assert.True(club.RemainingTimeToHit < before, $"{club.RemainingTimeToHit} !< {before}");
        Run(w, 120);
        Assert.True(ron.IsInState("casting"));
        Assert.InRange(troll.ThrowRate, 1f, 2f);
    }

    [SkippableFact]
    public void ClubFallingOnTheTrollKnocksItOutAndStartsTheVictoryCutScene()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var troll = StartBathroom(w, h);
        var club = (BathroomClub)w.FindActor("BathroomClub0");
        var ron = (BathroomRon)w.FindActor("BathroomRon0");
        club.GotoState("FallingState");
        Assert.True(ron.IsInState("EndCast"));
        club.HitWall(new Vector(0f, 0f, 1f), troll);
        Assert.True(troll.IsInState("Concussed"));
        Assert.Equal("knockout", troll.AnimSequence.Text);
        var victory = (CutScene)w.FindActor("CutScene3");
        bool played = false;
        for (int i = 0; i < 60 * 10 && !played; i++) { Run(w, 1); played = victory.bPlaying; }
        Assert.True(troll.bKnockedOut);
        Assert.True(played, "VictoryCutscene did not start");
    }

    [SkippableFact]
    public void BathroomTrollIsCoopEveryHarryEntersTheEncounter()
    {
        var w = LoadMap("Lev3_Troll", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(1);
        host.AddPlayer(2);
        var h2 = (Harry)host.PawnOf(1);
        var h3 = (Harry)host.PawnOf(2);
        Run(w, 5);
        var troll = StartBathroom(w, h, h2, h3);
        Assert.Same(troll, h2.BossTarget);
        Assert.Same(troll, h3.BossTarget);
        Assert.True(h2.Cam == null || h2.Cam.bUseBattleCam);
    }
}
