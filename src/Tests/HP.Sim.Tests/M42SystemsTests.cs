using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hog2;
using HP.Game.HP1.Hub2;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>
/// M4.2 §2 systems on the real Chapter 2 maps (docs/milestones/M4.2.md, spec docs/specs/hp1-lev2-sim.md): Incendio and
/// its lesson, the creatures and obstacles, co-op targeting. Scripted scenarios (no golden data): behaviour and
/// invariants; the golden comparisons are in M42GoldenTests.
/// </summary>
public class M42SystemsTests
{
    readonly ITestOutputHelper _o;
    public M42SystemsTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    /// <summary>A Chapter 2 map begun, cut scenes stopped, Harry possessed by player 0 and walking.</summary>
    public static World LoadMap(string map, out Harry h) => LoadTut3(out h, map);

    static List<string> Sounds(World w, int ticks, InputFrame f = default)
    {
        var s = new List<string>();
        Run(w, ticks, f, s);
        return s;
    }

    static T Spell<T>(World w, Harry h, Actor at) where T : Actor
        => (T)w.SpawnActor(typeof(T), h, Name.None, at.Location + new Vector(0, 0, 200), new Rotator(-16384, 0, 0), h);

    // ------------------------------------------------------------------------------------------------ Incendio + lesson

    [SkippableFact]
    public void IncendioLessonTeachesTheSpellAndPlaysTheEndCutScene()
    {
        var w = LoadMap("Lev2_Inc_A", out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger1");
        Assert.Equal(typeof(spellIncendio), slt.Spell);
        Assert.Equal(10f, slt.DrawTime);
        Assert.NotNull(GestureLibrary.Get(slt.SpellGesture));
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        Assert.Equal(1f, LessonRound(w, slt, 1f));
        int rounds = 1;
        while (!slt.bDeleteMe && rounds < 6) { LessonRound(w, slt, 1f); rounds++; }
        Assert.Equal(4, rounds);
        Assert.Equal(before + 50, h.numHousePointsHarry);
        Assert.Contains(typeof(spellIncendio), ((baseWand)h.Weapon).spellList);
        var end = (CutScene)w.FindActor("CutScene1");
        bool played = false;
        for (int i = 0; i < 600 && !played; i++) { Run(w, 1); played = end.bPlaying; }
        Assert.True(played, "EndCut did not start after the lesson");
    }

    /// <summary>Owner's option "Lesson attempts: one" applies to the Sprout lesson: the first passed draw ends it with the graded points; EndCut follows.</summary>
    [SkippableFact]
    public void IncendioLessonOneAttemptOptionEndsAfterTheFirstPassedDraw()
    {
        var w = LoadMap("Lev2_Inc_A", out var h);
        w.SetOption(SpellLearnTrigger.LessonOneAttemptOption, true);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger1");
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        float bad = LessonRound(w, slt, 0.2f);
        Assert.True(bad < slt.PassMark[0]);
        Assert.False(slt.bDeleteMe);
        float score = LessonRound(w, slt, 1f);
        Assert.Equal(1f, score);
        var end = (CutScene)w.FindActor("CutScene1");
        bool played = false;
        for (int i = 0; i < 900 && !played; i++) { Run(w, 1); played = end.bPlaying; }
        Assert.True(slt.bDeleteMe);
        Assert.Equal(before + 20, h.numHousePointsHarry);
        Assert.Equal(4, h.iLevelReached);
        Assert.True(played, "EndCut did not start after the one-attempt lesson");
    }

    // ------------------------------------------------------------------------------------------------ creatures

    static T Nearest<T>(World w, Vector at) where T : Actor
        => w.AllActors<T>().OrderBy(a => (a.Location - at).Size()).First();

    /// <summary>Puts Harry at <paramref name="spot"/> (standing), facing <paramref name="face"/>.</summary>
    static void PlaceAt(World w, Harry h, Vector spot, Vector face)
    {
        Assert.True(w.FarMoveActor(h, spot, false, false), "spot " + spot);
        int yaw = (face - spot).Rotation().Yaw;
        h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
        h.Velocity = h.Acceleration = Vector.Zero;
        if (!h.IsInState("PlayerWalking")) h.GotoState("PlayerWalking");
        h.SetPhysics(EPhysics.PHYS_Falling);
    }

    static void Track(List<string> states, Actor a)
    {
        var s = a.GetStateName().Text;
        if (states.Count == 0 || states[^1] != s) states.Add(s);
    }

    /// <summary>
    /// A VenomousTent2 lunges on its timing table and hurts Harry standing at its mouth (iVTDamageAmount 5); Incendio
    /// stuns a large one / wilts a small one and it comes back to stateActive; the first hit sends its Event.
    /// </summary>
    [SkippableFact]
    public void VenomousTentaculaLungesHurtsHarryAndIncendioStunsIt()
    {
        var w = LoadMap("Lev2_HogFront", out var h);
        var vt = w.AllActors<VenomousTent2>().First();
        Assert.True(vt.IsInState("stateActive"));
        var dir = vt.Rotation.Vector(); dir.Z = 0; dir = dir.SafeNormal();
        float reach = vt.fAttackDistanceToMouth * vt.DrawScale;
        PlaceAt(w, h, vt.Location + dir * reach + new Vector(0, 0, 45f), vt.Location);
        Run(w, 30);
        _o.WriteLine($"vt {vt.Location} ds {vt.DrawScale} harry {h.Location}");
        h.lifePotions = 100f;
        var states = new List<string>();
        int hurt = 0; float before = h.lifePotions;
        for (int i = 0; i < 60 * 8; i++)
        {
            Run(w, 1);
            Track(states, vt);
            if (h.lifePotions < before) { hurt++; before = h.lifePotions; }
        }
        _o.WriteLine($"states {string.Join(" > ", states)}; harry health {h.lifePotions}; vt rot {vt.Rotation} desired {vt.DesiredRotation}");
        Assert.Contains("stateLunge", states);
        Assert.True(hurt > 0, "the tentacula never hurt Harry");
        var spell = Spell<spellIncendio>(w, h, vt);
        Assert.True(vt.TakeSpellEffect(spell));
        Assert.False(vt.bFirstHit);
        Assert.True(vt.IsInState(vt.eVTType == VenomousTent2.enumVTType.VTTYPE_SMALL ? "stateWiltAndComeBack" : "stateStunRetract"));
        bool back = false;
        for (int i = 0; i < 60 * 15 && !back; i++) { Run(w, 1); back = vt.IsInState("stateActive") || vt.IsInState("stateLunge"); }
        Assert.True(back, "the tentacula never came back after Incendio (" + vt.GetStateName() + ")");
    }

    /// <summary>A VenomousTent1's Incendio hit passes to the VenomousTent2s with its link name; its bump hurts Harry 5.</summary>
    [SkippableFact]
    public void VenomousTent1PassesIncendioToItsLinkedTentaculas()
    {
        var w = LoadMap("Lev2_Inc_B", out var h);
        var vt1 = w.AllActors<VenomousTent1>().First(v => v.VT_1_2_LinkName == "Tristan");
        var linked = w.AllActors<VenomousTent2>().Where(v => v.VT_1_2_LinkName == "Tristan").ToList();
        Assert.NotEmpty(linked);
        Assert.True(vt1.TakeSpellEffect(Spell<spellIncendio>(w, h, vt1)));
        Assert.True(vt1.IsInState("stateStunRetract"));
        Assert.All(linked, v => Assert.True(v.IsInState("stateStunRetract") || v.IsInState("stateWiltAndComeBack")));
        Run(w, 60 * 12);
        Assert.True(vt1.IsInState("patrol"), "VT1 state " + vt1.GetStateName());
        h.lifePotions = 100f;
        vt1.Bump(h);
        Assert.Equal(95f, h.lifePotions);
    }

    /// <summary>
    /// A spiky bush shoots 8 spikes at Harry when he is within 200 uu (out of cut scenes); Incendio replaces the bush
    /// with a withering SpikyBushNoThorns of the same size.
    /// </summary>
    [SkippableFact]
    public void SpikyBushShootsSpikesAndIncendioLeavesAThornlessBush()
    {
        var w = LoadMap("Lev2_Inc_A", out var h);
        var bush = Nearest<SpikyBush>(w, h.Location);
        Assert.True(bush.IsInState("ReadyAndWaiting"));
        Face(w, h, bush, h.Location, 150f);
        h.lifePotions = 100f;
        int spikes = 0;
        var seen = new HashSet<Actor>();
        for (int i = 0; i < 60 * 4; i++)
        {
            Run(w, 1);
            foreach (var s in w.AllActors<SpikeyPlantSpike>()) if (seen.Add(s)) spikes++;
        }
        _o.WriteLine($"spikes {spikes}, health {h.lifePotions}");
        Assert.True(spikes >= 8 && spikes % 8 == 0, $"spikes {spikes}");
        var at = bush.Location;
        float ds = bush.DrawScale;
        bush.TakeSpellEffect(Spell<spellIncendio>(w, h, bush));
        Assert.True(bush.bDeleteMe);
        var nt = w.AllActors<SpikyBushNoThorns>().Single(b => (b.Location - at).Size() < 1f);
        Assert.Equal(ds, nt.DrawScale);
        Assert.True(nt.IsInState("Wilted"));
        Run(w, 120);
        Assert.Equal("wither", nt.AnimSequence.Text, ignoreCase: true);
    }

    /// <summary>
    /// The Devil's Snare: Incendio sends a plant receding and wilting; when the last of the five wilts, every plant wilts
    /// for good, the encounter freezes and sends VinesDown (the movers open) and Harry is out of any encounter. The
    /// encounter itself is never triggered on Lev2_Inc_A (nothing has its tag as Event); fTimeLimit is 300000.
    /// </summary>
    [SkippableFact]
    public void DevilsSnareWiltsUnderIncendioAndTheLastOneOpensTheVines()
    {
        var w = LoadMap("Lev2_Inc_A", out var h);
        var plants = w.AllActors<DevilsSnare>().ToList();
        var dse = w.AllActors<DevilsSnareEncounter>().Single();
        Assert.Equal(5, plants.Count);
        Assert.Equal(300000f, dse.fTimeLimit);
        Assert.Equal("VinesDown", dse.TrigEventWhenDefeated.Text);
        Run(w, 60 * 20);
        Assert.All(plants, p => Assert.True(p.IsInState("stateGrowing")));
        var vines = w.AllActors<Mover>("VinesDown").ToList();
        var z0 = vines.Select(m => m.Location).ToList();
        foreach (var p in plants)
        {
            p.TakeSpellEffect(Spell<spellIncendio>(w, h, p));
            Assert.True(p.IsInState("stateReceding"));
            Run(w, 2);
        }
        bool done = false;
        for (int i = 0; i < 60 * 15 && !done; i++) { Run(w, 1); done = plants.All(p => p.IsInState("stateWiltedForGood")); }
        Assert.True(done, "plants: " + string.Join(",", plants.Select(p => p.GetStateName().Text)));
        Assert.Equal(0f, dse.AnimRate);
        Run(w, 60 * 5);
        Assert.Contains(vines, m => (m.Location - z0[vines.IndexOf(m)]).Size() > 1f);
        Assert.Null(h.BossTarget);
    }

    /// <summary>
    /// A wilted Devil's Snare grows back after fWiltedTime / fOverAllSnareSpeed while the others are not all wilted. On
    /// Lev2_Inc_A every plant is placed with fWiltedTime 9999 (13332 s: in practice they stay wilted), so the test uses
    /// the class default 15 (20 s at the default speed 0.75).
    /// </summary>
    [SkippableFact]
    public void DevilsSnareGrowsBackAfterItsWiltTime()
    {
        var w = LoadMap("Lev2_Inc_A", out var h);
        var p = w.AllActors<DevilsSnare>().First();
        Assert.Equal(9999f, p.fWiltedTime);
        p.fWiltedTime = 15f;
        Run(w, 60 * 20);
        p.TakeSpellEffect(Spell<spellIncendio>(w, h, p));
        for (int i = 0; i < 60 * 10 && !p.IsInState("stateWilted"); i++) Run(w, 1);
        Assert.True(p.IsInState("stateWilted"));
        float t = p.fWiltedTime / p.fOverAllSnareSpeed;
        Run(w, (int)(t * 60f) - 30);
        Assert.True(p.IsInState("stateWilted"));
        Run(w, 60);
        Assert.True(p.IsInState("stateGrowing"));
    }

    /// <summary>
    /// A doxie (Lev2_Inc_A Doxie0, bAttackOnSight) sees Harry, flies at him and swoops; a bump costs Harry nDoxieDamage;
    /// one Flipendo (startstrength 1) knocks it back, it flies into the camera and is destroyed with its trail.
    /// </summary>
    [SkippableFact]
    public void DoxieAttacksOnSightAndOneFlipendoKillsIt()
    {
        var w = LoadMap("Lev2_Inc_A", out var h);
        var d = (Doxie1)w.FindActor("Doxie0");
        Assert.True(d.bAttackOnSight);
        Assert.Equal(EPhysics.PHYS_Flying, d.Physics);
        Assert.NotNull(d.ParticleFXActor);
        var states = new List<string>();
        var fwd = d.Rotation.Vector(); fwd.Z = 0; fwd = fwd.SafeNormal();
        Face(w, h, d, d.Location + fwd * 300f, 250f);
        d.Rotation = d.DesiredRotation = (h.Location - d.Location).Rotation();   // the doxie looks at Harry (peripheral vision 0.85)
        h.lifePotions = 100f;
        for (int i = 0; i < 60 * 10 && h.lifePotions == 100f; i++) { Run(w, 1); Track(states, d); }
        _o.WriteLine($"states {string.Join(" > ", states)}; health {h.lifePotions}; doxie at {d.Location}, harry {h.Location}");
        Assert.Contains("PreMovePrep", states);
        Assert.True(h.lifePotions < 100f, "the doxie never hurt Harry");
        // Flipendo hits only while it attacks (patrol/PreMovePrep/MoveToScowl/SwoopAttacking; not while backing off).
        for (int i = 0; i < 600 && !(d.IsInState("MoveToScowl") || d.IsInState("SwoopAttacking")); i++) Run(w, 1);
        d.TakeSpellEffect(Spell<spellFlip>(w, h, d));
        Assert.True(d.IsInState("KnockBack"));
        Assert.Equal(0f, d.strength);
        var fx = d.ParticleFXActor;
        for (int i = 0; i < 60 * 5 && !d.bDeleteMe; i++) { Run(w, 1); Track(states, d); }
        Assert.True(d.bDeleteMe, "doxie not destroyed: " + d.GetStateName());
        Assert.True(fx.bDeleteMe);
        Assert.Contains("KillDoxie", states);
    }

    /// <summary>A snail leaves slime (SnailTrailColObj) that hurts Harry 5; Flipendo stuns it and it patrols again after fStunTime.</summary>
    [SkippableFact]
    public void SnailLeavesHurtfulSlimeAndFlipendoStunsIt()
    {
        var w = LoadMap("Lev2_HogFront", out var h);
        var sn = w.AllActors<Snail>().First();
        var start = sn.Location;
        Run(w, 60 * 6);
        var trail = w.AllActors<SnailTrailColObj>().ToList();
        _o.WriteLine($"snail moved {(sn.Location - start).Size():0.0}, trail pieces {trail.Count}, state {sn.GetStateName()}");
        Assert.NotEmpty(trail);
        Assert.All(trail, t => Assert.True(t.LifeSpan > 0f));
        h.lifePotions = 100f;
        trail[0].Touch(h);
        Assert.Equal(95f, h.lifePotions);
        sn.TakeSpellEffect(Spell<spellFlip>(w, h, sn));
        Assert.True(sn.IsInState("stateStunned"));
        Assert.True(sn.bFlipTarget);
        Run(w, (int)((sn.fStunTime + 4f) * 60f));
        Assert.True(sn.IsInState("patrol"), "snail " + sn.GetStateName());
    }

    /// <summary>
    /// A gnome (Lev2_HogFront) triggered hides, waits, spots Harry and attacks; its bump costs Harry iDamageCaused and
    /// spills three of his beans; Flipendo knocks it down and at 0 strength it is stunned for good.
    /// </summary>
    [SkippableFact]
    public void GnomeHidesAttacksStealsBeansAndFlipendoStunsIt()
    {
        var w = LoadMap("Lev2_HogFront", out var h);
        var g = w.AllActors<HP.Game.HP1.Tut1.Tut1Gnome>().First();
        Run(w, 5);
        Assert.True(g.IsInState("waitforTrigger"));
        Assert.True(g.strength > 0f);
        h.numBeans = 10;
        g.Trigger(h, h);
        Assert.True(g.IsInState("hide"));
        var states = new List<string>();
        h.lifePotions = 100f; float health0 = h.lifePotions;
        for (int i = 0; i < 60 * 30 && h.numBeans == 10; i++)
        {
            Run(w, 1);
            Track(states, g);
            if (g.IsInState("waitforAttack") && (h.Location - g.Location).Size() > 300f)
            {
                var d = (h.Location - g.Location); d.Z = 0; d = d.SafeNormal();
                PlaceAt(w, h, g.Location + d * 200f + new Vector(0, 0, 30f), g.Location);
            }
        }
        _o.WriteLine($"states {string.Join(" > ", states)}; beans {h.numBeans}; health {h.lifePotions}");
        Assert.Contains("waitforAttack", states);
        Assert.Contains("attackHarry", states);
        Assert.Equal(7, h.numBeans);
        Assert.True(h.lifePotions < health0);
        for (int n = 0; n < 10 && g.strength > 0f; n++)
        {
            for (int i = 0; i < 600 && g.IsInState("KnockBack"); i++) Run(w, 1);
            g.TakeSpellEffect(Spell<spellFlip>(w, h, g));
            Run(w, 1);
        }
        for (int i = 0; i < 600 && !g.IsInState("stunned"); i++) Run(w, 1);
        Assert.True(g.IsInState("stunned"));
        Assert.False(g.bCollideActors);
        Assert.False(g.bProjTarget);
    }

    // ------------------------------------------------------------------------------------------------ fire1 / Fire2 / Inc_B

    /// <summary>
    /// A fire-seed plant (iNumberHitsToWilt 1) erupts under Flipendo: three FireSeeds fly, land, cool and are picked up
    /// by Harry (iFireSeedCount +3); the plant's fire shuts down and it is no longer a target. FireSeedTrigger1 (3 seeds
    /// after its activation) then fires its Event once and goes.
    /// </summary>
    [SkippableFact]
    public void FireSeedPlantEruptsSeedsHarryPicksUpAndTheTriggerCounts()
    {
        var w = LoadMap("Lev2_fire1", out var h);
        var trig = w.AllActors<FireSeedTrigger>().First(t => t.iNumSeedsToCollect == 3);
        trig.Activate(h, h);
        Assert.True(trig.IsInState("Active"));
        var plant = w.AllActors<FireSeedPlant>().First();
        Assert.True(plant.IsInState("NormalState"));
        int before = h.iFireSeedCount;
        plant.TakeSpellEffect(Spell<spellFlip>(w, h, plant));
        Assert.False(plant.bProjTarget);
        var seeds = w.AllActors<FireSeeds>().ToList();
        Assert.Equal(3, seeds.Count);
        Run(w, 5);
        Assert.All(seeds, s => Assert.True(s.IsInState("Flying") || s.bDeleteMe));
        bool landed = false;
        for (int i = 0; i < 600 && !landed; i++) { Run(w, 1); landed = seeds.All(s => s.bDeleteMe || s.IsInState("landedstate")); }
        Assert.True(landed, "seeds: " + string.Join(",", seeds.Select(s => s.GetStateName().Text)));
        // Cool, then walk over each (teleport next to it).
        foreach (var s in seeds) s.fTemperature = 0f;
        foreach (var s in seeds)
        {
            if (s.bDeleteMe) continue;
            w.FarMoveActor(h, s.Location + new Vector(0, 0, 40f), false, false);
            for (int i = 0; i < 60 && !s.bDeleteMe; i++) Run(w, 1);
        }
        _o.WriteLine($"seeds {before} -> {h.iFireSeedCount}; trigger deleted {trig.bDeleteMe}");
        Assert.Equal(before + 3, h.iFireSeedCount);
        Run(w, 2);
        Assert.True(trig.bDeleteMe);
    }

    /// <summary>Co-op (owner decision: one shared bag): a seed picked up by player 2 goes into player 1's count.</summary>
    [SkippableFact]
    public void FireSeedsPickedUpByAnotherHarryGoIntoPlayerOnesBag()
    {
        var w = LoadMap("Lev2_fire1", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(1);
        var h2 = (Harry)host.PawnOf(1);
        Assert.NotSame(h, h2);
        int c1 = h.iFireSeedCount, c2 = h2.iFireSeedCount;
        var seed = (FireSeeds)w.SpawnActor(typeof(FireSeeds), null, Name.None, h2.Location, default, null);
        seed.SetPhysics(EPhysics.PHYS_None);   // a landed seed lies still; the test seed must not fall out of the world while it flies
        seed.fTemperature = 0f;
        seed.GotoState("landedstate");
        seed.Touch(h2);
        Run(w, 60);
        Assert.True(seed.bDeleteMe);
        _o.WriteLine($"p1 {c1} -> {h.iFireSeedCount}, p2 {c2} -> {h2.iFireSeedCount}; bag owner {h2.SeedBagOwner()}");
        Assert.Equal(c1 + 1, h.iFireSeedCount);
        Assert.Equal(c2, h2.iFireSeedCount);
    }

    /// <summary>
    /// A fire crab: two Flipendo hits (medium) flip it on its back (DoFlip), a first hit only stuns it briefly; it throws
    /// spellFire blasts when Harry is in range and visible; a blast burns Harry 5.
    /// </summary>
    [SkippableFact]
    public void FireCrabFlipsAfterTwoFlipendosAndThrowsFireAtHarry()
    {
        var w = LoadMap("Lev2_fire1", out var h);
        var crab = w.AllActors<FireCrab>().First();
        Assert.Equal(2, crab.iNumSpellHitsToFlip);
        Assert.Equal(typeof(spellFire), ((baseWand)crab.Weapon).curSpell);
        Face(w, h, crab, h.Location, 250f);
        var states = new List<string>();
        bool threw = false;
        for (int i = 0; i < 60 * 12 && !threw; i++) { Run(w, 1); Track(states, crab); threw = w.AllActors<spellFire>().Any(); }
        _o.WriteLine("crab states " + string.Join(" > ", states));
        Assert.True(threw, "the crab never threw");
        var blast = w.AllActors<spellFire>().First();
        h.lifePotions = 100f;
        blast.ProcessTouch(h, h.Location);
        Assert.Equal(95f, h.lifePotions);
        for (int i = 0; i < 600 && !(crab.IsInState("PatrolForHarry") || crab.IsInState("patrol")); i++) Run(w, 1);
        Assert.False(crab.TakeSpellEffect(Spell<spellFlip>(w, h, crab)));
        Assert.True(crab.IsInState("stateHitBySpell"));
        crab.TakeSpellEffect(Spell<spellFlip>(w, h, crab));
        Assert.True(crab.IsInState("DoFlip"));
        Assert.True(crab.TakeSpellEffect(Spell<spellIncendio>(w, h, crab)));   // not Flipendo: true, no effect
        Assert.True(crab.IsInState("DoFlip"));
    }

    /// <summary>A boulder rolls along its HPath to its station after a Flipendo (trail on), then settles (atStation).</summary>
    [SkippableFact]
    public void BoulderRollsToItsStationAfterFlipendo()
    {
        var w = LoadMap("Lev2_fire1", out var h);
        var b = (boulder)w.FindActor("boulder0");
        Assert.True(b.IsInState("waitforspell"));
        var start = b.Location;
        b.TakeSpellEffect(Spell<spellFlip>(w, h, b));
        Assert.True(b.IsInState("patrol"));
        Assert.NotNull(b.Trail);
        var states = new List<string>();
        for (int i = 0; i < 60 * 30 && !b.IsInState("atStation"); i++) { Run(w, 1); Track(states, b); }
        _o.WriteLine($"boulder moved {(b.Location - start).Size():0} uu; states {string.Join(" > ", states)}");
        Assert.True(b.IsInState("atStation") || states.Contains("atStation"), "never reached its station");
        Assert.True((b.Location - start).Size() > 50f);
    }

    /// <summary>Hagrid's hut pickups: the flute (bHasFlute on player 1) and the green potion (+10 health).</summary>
    [SkippableFact]
    public void FluteAndGreenPotionArePickedUp()
    {
        var w = LoadMap("Lev2_fire1", out var h);
        var flute = (HP.Game.HP1.HProps.Flute)w.FindActor("Flute0");
        var pot = (HP.Game.HP1.HProps.GreenPotionBottle)w.FindActor("GreenPotionBottle0");
        flute.Touch(h);
        Run(w, 2);
        Assert.True(flute.bDeleteMe);
        Assert.True(h.bHasFlute);
        h.lifePotions = h.MaxLifePotions - 20f;
        float lp = h.lifePotions;
        var sounds = new List<string>();
        pot.Touch(h);
        Assert.True(pot.bDeleteMe);
        Assert.Equal(lp + 10f, h.lifePotions);
    }

    /// <summary>TriggerChangeActorMesh swaps the egg's mesh (Norbert's egg shakes) when its tag is triggered.</summary>
    [SkippableFact]
    public void TriggerChangeActorMeshSwapsTheEggMesh()
    {
        var w = LoadMap("Lev2_fire1", out var h);
        var t = (TriggerChangeActorMesh)w.FindActor("TriggerChangeActorMesh1");
        var egg = w.AllActors<Actor>("NorbertEgg").First();
        t.Trigger(h, h);
        Assert.Equal(t.NewMesh, egg.Mesh);
    }

    /// <summary>The canaries sit one second, then fly off (no physics, turning) and are destroyed when blocked or far above Harry.</summary>
    [SkippableFact]
    public void CanariesFlyOffAndDisappear()
    {
        var w = LoadMap("Lev2_Inc_B", out var h);
        var c = w.AllActors<HP.Game.HP1.HarryPotter.canary>().ToList();
        Assert.Equal(9, c.Count);
        Run(w, 90);
        Assert.All(c, x => Assert.True(x.bDeleteMe || x.IsInState("fly")));
        var z0 = c.Where(x => !x.bDeleteMe).Select(x => x.Location.Z).DefaultIfEmpty(0f).Max();
        Run(w, 600);
        Assert.Contains(c, x => x.bDeleteMe || x.Location.Z > z0 + 100f);
    }

    /// <summary>Lev2_HogFront's GradualMovers (GradualTriggerToggle): a trigger opens step by step to the last key.</summary>
    [SkippableFact]
    public void GradualMoverOpensStepByStepWhenToggled()
    {
        var w = LoadMap("Lev2_HogFront", out var h);
        var m = (HP.Game.HP1.Engine.GradualMover)w.FindActor("GradualMover0");
        Assert.True(m.IsInState("GradualTriggerToggle"));
        var p0 = m.Location;
        m.Trigger(h, h);
        for (int i = 0; i < 60 * 30 && !m.bIsFullyOpen; i++) Run(w, 1);
        _o.WriteLine($"keys {m.NumKeys}, key {m.KeyNum}, moved {(m.Location - p0).Size():0}");
        Assert.True(m.bIsFullyOpen);
        Assert.Equal(m.NumKeys - 1, m.KeyNum);
    }

    /// <summary>
    /// Co-op targeting (M4.2 §0, Not the original): a VenomousTent2's lunge hurts player 2 standing at its mouth while
    /// player 1 is far away; a spiky-bush spike hurts any Harry; a doxie bump hurts the Harry it bumps.
    /// </summary>
    [SkippableFact]
    public void CreaturesHurtAnyPlayerHarry()
    {
        var w = LoadMap("Lev2_HogFront", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(1);
        var h2 = (Harry)host.PawnOf(1);
        var vt = w.AllActors<VenomousTent2>().First();
        Assert.Contains(h2, CoopTargets.PlayerHarrys(vt));
        var dir = vt.Rotation.Vector(); dir.Z = 0; dir = dir.SafeNormal();
        w.FarMoveActor(h2, vt.Location + dir * (vt.fAttackDistanceToMouth * vt.DrawScale) + new Vector(0, 0, 45f), false, false);
        h2.lifePotions = 100f; h.lifePotions = 100f;
        float before2 = h2.lifePotions;
        // the lunge check, as stateLunge runs it at the head's full extension
        h2.Location = new Vector(h2.Location.X, h2.Location.Y, vt.Location.Z + 25f * vt.DrawScale);
        vt.Rotation = new Rotator(0, vt.Rotation.Yaw, 0);
        vt.CheckForHarryHit(true);
        Assert.True(h2.lifePotions < before2, "player 2 was not hurt");
        Assert.Equal(100f, h.lifePotions);
    }
}
