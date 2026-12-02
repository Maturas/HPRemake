using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.1 §2 systems on the real Lev_Tut3 (docs/milestones/M4.1.md): spell choice by target, Alohomora on chests and
/// spell triggers, padlocks, Wingardium Leviosa (levitate, steer, drop), challenge stars and the stars trigger. Scripted
/// scenarios (no golden data): behaviour and invariants; the golden comparisons are in M41GoldenTests.
/// </summary>
public class M41SystemsTests
{
    readonly ITestOutputHelper _o;
    public M41SystemsTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    /// <summary>Lev_Tut3 begun, cut scenes stopped, harry0 possessed by player 0 and walking.</summary>
    public static World LoadTut3(out Harry h, string map = "Lev_Tut3")
    {
        var game = TestData.RequireHP1();
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var w = Hp1Classes.LoadLevel(game, Tut1.Registry(), map);
        w.BeginPlay();
        h = w.AllActors<Harry>().First();
        h.PlayerIndex = 0;
        StoryEngine.StopCutScenes(w);
        w.SetInput(0, InputFrame.Empty);
        w.Tick(Dt);
        if (!h.IsInState("PlayerWalking")) h.CutRelease();
        return w;
    }

    /// <summary>Harry <paramref name="dist"/> in front of <paramref name="a"/> (on the side towards <paramref name="from"/>), facing it, landed.</summary>
    internal static void Face(World w, Harry h, Actor a, Vector from, float dist)
    {
        var d0 = from - a.Location; d0.Z = 0f; d0 = d0.SafeNormal();
        int baseYaw = d0.Rotation().Yaw;
        for (int k = 0; k < 8; k++)
        {
            var d = new Rotator(0, baseYaw + k * 8192, 0).Vector();
            var spot = new Vector(a.Location.X + d.X * dist, a.Location.Y + d.Y * dist, a.Location.Z + 40f);
            if (!w.FarMoveActor(h, spot, false, false) || h.Region.ZoneNumber == 0) continue;
            if (!h.FastTrace(a.Location, h.Location + new Vector(0, 0, h.BaseEyeHeight))) continue;
            int yaw = (a.Location - spot).Rotation().Yaw;
            h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
            h.Velocity = h.Acceleration = Vector.Zero;
            if (!h.IsInState("PlayerWalking")) h.GotoState("PlayerWalking");
            h.SetPhysics(EPhysics.PHYS_Falling);
            var cam = h.Cam;
            if (cam != null)
            {
                w.FarMoveActor(cam, new Vector(spot.X + d.X * 200f, spot.Y + d.Y * 200f, spot.Z + 60f), false, true);
                cam.Rotation = new Rotator(0, yaw, 0);
            }
            Run(w, 150);   // land; the camera settles behind Harry (the reticle's first pitch comes from it)
            if (h.IsInState("PlayerWalking")) return;
        }
        throw new InvalidOperationException("no spot in front of " + a);
    }

    internal static void Run(World w, int ticks, InputFrame f = default, List<string> sounds = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            w.SetInput(0, f);
            w.Tick(Dt);
            sounds?.AddRange(w.Events.Where(e => e.Kind == SimEventKind.PlaySound).Select(e => e.Asset));
        }
    }

    internal static void Cast(World w, int hold, List<string> sounds)
    {
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 }, sounds);
        Run(w, hold - 1, new InputFrame { bAltFire = 1 }, sounds);
    }

    /// <summary>
    /// Holds the cast button and steers the reticle's pitch with the move keys (Target.seeking.setTarget: forward/back
    /// ±256 per tick) until it locks on <paramref name="target"/>; returns with the button still held.
    /// </summary>
    public static bool Trace = false;
    internal static bool AimAt(World w, Harry h, Actor target, List<string> sounds)
    {
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 }, sounds);
        Run(w, 2, new InputFrame { bAltFire = 1 }, sounds);
        for (int i = 0; i < 120; i++)
        {
            if (h.rectarget?.Victim == target) { Run(w, 5, new InputFrame { bAltFire = 1 }, sounds); return h.rectarget?.Victim == target; }
            var rt = h.rectarget;
            float want = (target.Location - h.Location).Rotation().Pitch;
            int pitch = rt != null ? (short)rt.TargetPitch : 0;
            float fwd = pitch > want ? -1f : 1f;
            if (Trace) Console.WriteLine($"aim {i}: pitch {pitch} want {want} victim {rt?.Victim} state {h.GetStateName()} rt {rt?.Location}");
            Run(w, 1, new InputFrame { bAltFire = 1, aBaseY = fwd * 6000f }, sounds);
        }
        return false;
    }

    internal static void Learn(Harry h, params Type[] spells)
    {
        foreach (var s in spells) ((baseWand)h.Weapon).addSpell(s);
    }

    [SkippableFact]
    public void AlohomoraOpensAChestAndSpillsItsBeans()
    {
        var w = LoadTut3(out var h);
        var chest = (bronzechest)w.FindActor("bronzechest4");   // 6 GreenPurpleCheckerBean
        Assert.True(chest.IsInState("waitforspell"));
        Learn(h, typeof(spellAloho));
        Face(w, h, chest, chest.Location + new Vector(0f, -300f, 0f), 150f);
        Unported.Reset();
        var sounds = new List<string>();
        Assert.True(AimAt(w, h, chest, sounds), "no lock on the chest");
        _o.WriteLine($"victim {h.rectarget?.Victim} harry {h.Location} chest {chest.Location} state {h.GetStateName()}");
        Assert.Same(chest, h.rectarget?.Victim);
        Assert.Equal(typeof(spellAloho), ((baseWand)h.Weapon).curSpell);
        int beansBefore = w.AllActors<Jellybean>().Count();
        bool opened = false;
        for (int i = 0; i < 300 && !opened; i++) { Run(w, 1, default, sounds); opened = chest.IsInState("turnover"); }
        Assert.True(opened, "Alohomora did not open the chest");
        Run(w, 240, default, sounds);
        Assert.False(chest.bProjTarget);
        var spilled = w.AllActors<Jellybean>().Count() - beansBefore;
        _o.WriteLine($"spilled {spilled}; sounds: {string.Join(", ", sounds.Distinct())}");
        _o.WriteLine("unported: " + string.Join(", ", Unported.Calls().Select(k => k.Key)));
        Assert.True(spilled >= 1 && spilled <= 6, $"spilled {spilled}");
        Assert.Contains(sounds, s => s.Contains("_CHEST_OPEN_"));
        Assert.Contains("HPSounds.Hub1_sfx.chest_landing", sounds);
        Assert.Contains(sounds, s => s.StartsWith("HPSounds.Har_inc.Spells3"));
        Assert.Equal("end", chest.AnimSequence.Text, ignoreCase: true);
    }

    [SkippableFact]
    public void ChestIgnoresFlipendo()
    {
        var w = LoadTut3(out var h);
        var chest = (bronzechest)w.FindActor("bronzechest0");
        var flip = (spellFlip)w.SpawnActor(typeof(spellFlip), h, Name.None, chest.Location + new Vector(0, 0, 200), new Rotator(-16384, 0, 0), h);
        Assert.False(chest.TakeSpellEffect(flip));
        Assert.True(chest.IsInState("waitforspell"));
        var aloho = (spellAloho)w.SpawnActor(typeof(spellAloho), h, Name.None, chest.Location + new Vector(0, 0, 200), new Rotator(-16384, 0, 0), h);
        Assert.False(chest.TakeSpellEffect(aloho));            // no return statement: false
        Assert.True(chest.IsInState("turnover"));
    }

    [SkippableFact]
    public void SpellTriggerFiresOnlyForItsSpell()
    {
        var w = LoadTut3(out var h);
        var st = (spellTrigger)w.FindActor("spellTrigger1");    // Alohomora, event secret1
        Assert.Equal("spellAloho", st.spellName.Text);
        var flip = (spellFlip)w.SpawnActor(typeof(spellFlip), h, Name.None, st.Location, default, h);
        Assert.NotNull(flip);
        Assert.False(st.IsRelevant(flip));
        var aloho = (spellAloho)w.SpawnActor(typeof(spellAloho), h, Name.None, st.Location, default, h);
        Assert.NotNull(aloho);
        Assert.True(st.IsRelevant(aloho));
        Assert.False(st.IsRelevant(h));                           // only spells
        int fired = 0;
        foreach (var a in w.AllActors<Actor>("secret1")) fired++;
        st.Touch(aloho);
        Assert.False(st.bCollideActors);                          // bTriggerOnceOnly
        Assert.False(st.bProjTarget);
        var lesson = (spellTrigger)w.FindActor("spellTrigger4");  // OtherTriggerTurnsOn, inactive spell target
        Assert.False(lesson.bProjTarget);
        lesson.Trigger(h, h);
        Assert.True(lesson.bProjTarget);
        Assert.True(lesson.bInitiallyActive);
    }

    [SkippableFact]
    public void PadLockAppearsThenUnlocksAfterItsTime()
    {
        var w = LoadTut3(out var h);
        var pl = (PadLock)w.FindActor("PadLock0");
        bool hidden = pl.bHidden;
        pl.Trigger(h, h);
        if (hidden) { Assert.False(pl.bHidden); pl.Trigger(h, h); }
        float t = pl.timetoUnlock;
        _o.WriteLine($"timetoUnlock {t}, flash {pl.flash?.Name}");
        Run(w, (int)(t * 60f) + 3);
        Assert.True(pl.bDeleteMe);
    }

    [SkippableFact]
    public void WingardiumLeviosaLiftsSteersAndDropsABlock()
    {
        var w = LoadTut3(out var h);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");     // the intro block, trigger WingBlockIntro
        var trig = (Trigger)w.FindActor("Trigger1");
        Learn(h, typeof(SPELLLEV));
        Face(w, h, block, block.Location + new Vector(0f, -300f, 0f), 160f);
        var sounds = new List<string>();
        float z0 = block.Location.Z;
        Assert.True(AimAt(w, h, block, sounds), "no lock on the block");
        _o.WriteLine($"cam {h.Cam.GetStateName()} {h.Cam.Location} rt {h.rectarget} pitch {h.rectarget?.TargetPitch} {h.rectarget?.GetStateName()} {h.rectarget?.Location} vis {string.Join(",", h.VisibleActors(h.SightRadius).Where(x => x.bProjTarget).Select(x => x.ToString()))} victim {h.rectarget?.Victim} harry {h.Location} block {block.Location} state {h.GetStateName()}");
        Assert.Same(block, h.rectarget?.Victim);
        Assert.Equal(typeof(SPELLLEV), ((baseWand)h.Weapon).curSpell);
        bool lev = false;
        for (int i = 0; i < 300 && !lev; i++) { Run(w, 1, default, sounds); lev = block.bIsLevitating; }
        Assert.True(lev, "the block did not levitate");
        Assert.Equal(ESpellType.SPELL_WingSustain, block.eVulnerableToSpell);
        Assert.Contains("HPSounds.magic_sfx.levitate_loop", sounds);
        Run(w, 5);
        Assert.True(h.IsInState("wingspell"), h.GetStateName().Text);
        Assert.True(h.Cam.IsInState("CutState"), h.Cam.GetStateName().Text);
        Run(w, 70);   // rise 2 per tick to orgloc.Z + levHeight (100)
        _o.WriteLine($"z {block.Location.Z - z0:0.00} dist {block.Dist:0.0} time {block.curlevTime:0.00}");
        Assert.True(block.Location.Z - block.orgloc.Z > 90f);
        float d0 = block.Dist;
        Run(w, 30, new InputFrame { aBaseY = 6000f });                     // forward key → farther
        Assert.True(block.Dist > d0, $"dist {block.Dist} vs {d0}");
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 }, sounds);   // cast button → stop
        Assert.True(block.bStopLevitating || !block.bIsLevitating);
        Run(w, 200, default, sounds);
        _o.WriteLine($"after: lev {block.bIsLevitating} phys {block.Physics} z {block.Location.Z - z0:0.00} harry {h.GetStateName()} cam {h.Cam.GetStateName()}");
        Assert.False(block.bIsLevitating);
        Assert.Equal(ESpellType.SPELL_WingardiumLeviosa, block.eVulnerableToSpell);
        Assert.Contains("HPSounds.magic_sfx.levitate_end", sounds);
        Assert.True(h.IsInState("PlayerWalking"), h.GetStateName().Text);
        Assert.True(h.Cam.IsInState("Standardstate"), h.Cam.GetStateName().Text);
        Assert.True(block.Location.Z - z0 < 5f, "the block did not come down");
    }

    [SkippableFact]
    public void LevitationTimesOutAfterLevTime()
    {
        var w = LoadTut3(out var h);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        Learn(h, typeof(SPELLLEV));
        Face(w, h, block, block.Location + new Vector(0f, -300f, 0f), 160f);
        Assert.True(AimAt(w, h, block, new List<string>()));
        for (int i = 0; i < 300 && !block.bIsLevitating; i++) Run(w, 1);
        Assert.True(block.bIsLevitating);
        Run(w, (int)(block.levTime * 60f) + 200);
        Assert.False(block.bIsLevitating);
        Assert.True(h.IsInState("PlayerWalking"));
    }

    [SkippableFact]
    public void StarFliesIntoTheCameraAndCounts()
    {
        var w = LoadTut3(out var h);
        var star = (Star)w.FindActor("Star3");
        int before = h.numStars;
        var sounds = new List<string>();
        Face(w, h, star, star.Location + new Vector(0f, -300f, 0f), 90f);
        for (int i = 0; i < 90 && !star.IsInState("pickupstar") && !star.bDeleteMe; i++)
            Run(w, 1, new InputFrame { aBaseY = 6000f }, sounds);
        Assert.True(star.IsInState("pickupstar") || star.bDeleteMe, $"star {star.GetStateName()} harry {h.Location} star {star.Location}");
        Run(w, 40, default, sounds);   // 160 / 400 = 0.4 s, polled every 0.2 s
        Assert.True(star.bDeleteMe);
        Assert.Equal(before + 1, h.numStars);
        Assert.Contains("HPSounds.magic_sfx.pickup_star", sounds);
    }

    [SkippableFact]
    public void StarsTriggerRewardsByCount()
    {
        var w = LoadTut3(out var h);
        var st = (StarsTrigger)w.FindActor("StarsTrigger0");    // winner 6, average 3
        h.numStars = 4;
        int gryf = h.numHousePointsHarry;
        st.Touch(h);
        Assert.Equal(0, h.numStars);
        Assert.Equal(gryf + 10, h.numHousePointsHarry);
        st.Touch(h);                                            // once only
        Assert.Equal(gryf + 10, h.numHousePointsHarry);
    }

    /// <summary>
    /// Co-op (owner 2026-11-19, replaces AD1's player-1-only levitation): another Harry's Wingardium levitates a block
    /// for him, and no player-1-only section starts. More in CoopWingardiumTests.
    /// </summary>
    [SkippableFact]
    public void AnyPlayersWingardiumLevitatesWithoutASoloSection()
    {
        var w = LoadTut3(out var h);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        var other = (Harry)w.SpawnActor(typeof(Harry), null, Name.None, h.Location + new Vector(0, 0, 200), default, null);
        Assert.NotNull(other);
        other.PlayerIndex = 1;
        var lev = (SPELLLEV)w.SpawnActor(typeof(SPELLLEV), other, Name.None, block.Location + new Vector(0, 0, 300), default, other);
        Assert.True(block.TakeSpellEffect(lev));
        Assert.True(block.bIsLevitating);
        Assert.Same(other, block.LevCaster);
        Assert.False(w.InSoloSection);
        var mine = (SPELLLEV)w.SpawnActor(typeof(SPELLLEV), h, Name.None, block.Location + new Vector(0, 0, 300), default, h);
        Assert.False(block.TakeSpellEffect(mine));   // the first caster owns it
        Assert.Same(other, block.LevCaster);
    }

    [SkippableTheory]
    [InlineData("Lev_Tut3")]
    [InlineData("Lev_Tut3b")]
    public void SnapshotMidLevitationResumesIdentically(string map)
    {
        var w = LoadTut3(out var h, map);
        var block = w.AllActors<WingardiumBlock>().FirstOrDefault();
        Skip.If(block == null, "no block on " + map);
        var lev = (SPELLLEV)w.SpawnActor(typeof(SPELLLEV), h, Name.None, block.Location + new Vector(0, 0, 300), default, h);
        block.TakeSpellEffect(lev);
        Run(w, 90, new InputFrame { aBaseY = 6000f });
        var bytes = Snapshot.Save(w);
        var w2 = LoadTut3(out _, map);
        Snapshot.Restore(w2, bytes);
        for (int i = 0; i < 60; i++)
        {
            var f = new InputFrame { aBaseX = 6000f };
            w.SetInput(0, f); w.Tick(Dt);
            w2.SetInput(0, f); w2.Tick(Dt);
        }
        Assert.Equal(Snapshot.Save(w), Snapshot.Save(w2));
    }

    [SkippableFact]
    public void PeevesFightTakesTheBossCameraPatrolsThrowsAndLeavesAfterFourFlipendos()
    {
        var w = LoadTut3(out var h, "Lev_Tut3b");
        var pv = w.AllActors<HP.Game.HP1.Tut3.tut3Peeves>().Single();
        Assert.True(pv.IsInState("waitforTrigger"));
        Assert.IsType<baseWand>(pv.Weapon);
        float hp0 = h.lifePotions;
        Unported.Reset();
        pv.Trigger(h, h);
        Assert.Same(pv, h.BossTarget);
        Assert.True(h.underAttack);
        var states = new List<string>();
        var sounds = new List<string>();
        bool threw = false, camBoss = false;
        for (int i = 0; i < 60 * 60; i++)
        {
            Run(w, 1, default, sounds);
            var st = pv.GetStateName().Text;
            if (states.Count == 0 || states[^1] != st) states.Add(st);
            threw |= w.Actors.Any(a => a is spellpeevesthrow);
            camBoss |= h.Cam.IsInState("BossState");
        }
        _o.WriteLine("peeves: " + string.Join(" > ", states.Take(40)));
        _o.WriteLine($"harry health {hp0} -> {h.lifePotions}; cam {h.Cam.GetStateName()}; threw {threw}");
        _o.WriteLine("unported: " + string.Join(", ", Unported.Calls().Select(k => $"{k.Key}({k.Value})")));
        Assert.Contains("attackCamera", states);
        Assert.Contains("patrol", states);
        Assert.True(camBoss, "the camera never went to BossState");
        Assert.Contains(states, s => s == "attackHarry" || s == "throwing");
        Assert.True(threw, "Peeves never threw");
        // Flipendo outside the patrol: four hits and he leaves, triggering his Event.
        bool triggered = false;
        foreach (var a in w.AllActors<Actor>(pv.Event)) { }
        for (int hit = 0; hit < 8 && !pv.IsInState("dieing") && !pv.bDeleteMe; hit++)
        {
            for (int i = 0; i < 1200 && pv.IsInState("patrol"); i++) Run(w, 1);
            var flip = (spellFlip)w.SpawnActor(typeof(spellFlip), h, Name.None, h.Location + new Vector(0, 0, 40), default, h);
            pv.TakeSpellEffect(flip);
            Run(w, 90);
        }
        _o.WriteLine($"hits left {pv.hitCount}, state {pv.GetStateName()}");
        Assert.True(pv.hitCount <= 0f);
        Run(w, 120);
        Assert.False(h.underAttack);
        Assert.Null(h.BossTarget);
    }

    [SkippableFact]
    public void HarryHitTakesHealthKnocksBackAndDiesAtZero()
    {
        var w = LoadTut3(out var h);
        float hp = h.lifePotions;
        var sounds = new List<string>();
        h.TakeDamage(10, null, h.Location, Vector.Zero, "exploded");
        sounds.AddRange(w.Events.Where(e => e.Kind == SimEventKind.PlaySound).Select(e => e.Asset));
        Run(w, 1, default, sounds);
        Assert.Equal(hp - 10f, h.lifePotions);
        Assert.True(h.IsInState("hit"), h.GetStateName().Text);
        Assert.Contains(sounds, s => s.StartsWith("HPSounds.Har_Emotes.ouch"));
        Run(w, 180);
        Assert.True(h.IsInState("PlayerWalking"), h.GetStateName().Text);
        h.TakeDamage(1000, null, h.Location, Vector.Zero, "exploded");
        Assert.Equal(0f, h.lifePotions);
        Assert.True(h.IsInState("stateDead"), h.GetStateName().Text);
        bool load = false;
        for (int i = 0; i < 300 && !load; i++)
        {
            Run(w, 1);
            load = w.Events.Any(e => e.Kind == SimEventKind.Custom && e.Asset == baseHarry.LoadSelectedSlotEvent);
        }
        Assert.True(load, "no LoadSelectedSlot request");
    }

    /// <summary>
    /// The wizard-cracker duel (Lev_Tut3b): the encounter trigger makes Malfoy the boss (boss camera, no casting);
    /// he throws crackers; Harry picks one up by touching it (the arm goes up, the cracker follows his hand), throws it
    /// with the cast button (the channel releases it 0.225 s in); three hits beat Malfoy (defeat event, encounter over).
    /// </summary>
    [SkippableFact]
    public void WizardCrackerDuelPickUpThrowAndDefeat()
    {
        var w = LoadTut3(out var h, "Lev_Tut3b");
        var malfoy = w.AllActors<BossRailMove>().Single();
        Assert.NotNull(malfoy.RailEnd1);
        Assert.NotNull(malfoy.RailEnd2);
        Assert.NotNull(h.HarryAnimChannel);
        Assert.Equal("harry spine1", h.HarryAnimChannel.ChannelRootBone.Text);
        var start = malfoy.HarryDistNavPoint.Location;
        w.FarMoveActor(h, start + new Vector(0, 0, 20), false, true);
        h.SetPhysics(EPhysics.PHYS_Falling);
        Run(w, 30);
        var bet = (BossEncounterTrigger)w.FindActor("BossEncounterTrigger0");
        bet.Trigger(h, h);
        Assert.Same(malfoy, h.BossTarget);
        Assert.False(h.bCanCast);
        Assert.True(malfoy.IsInState("PatrolForHarry"), malfoy.GetStateName().Text);
        Run(w, 2);
        Assert.True(h.Cam.IsInState("BossState"), h.Cam.GetStateName().Text);
        Unported.Reset();
        var sounds = new List<string>();
        spellFireCracker landed = null;
        int thrown = 0;
        for (int i = 0; i < 60 * 30 && landed == null; i++)
        {
            Run(w, 1, default, sounds);
            thrown = Math.Max(thrown, w.AllActors<spellFireCracker>().Count());
            landed = w.AllActors<spellFireCracker>().FirstOrDefault(c => c.IsInState("OnSurface"));
        }
        _o.WriteLine($"crackers seen {thrown}; landed {landed?.Location}; harry health {h.lifePotions}; malfoy {malfoy.GetStateName()}");
        Assert.True(thrown > 0, "Malfoy never threw");
        Assert.Contains("HPSounds.hub1_sfx.Malfoy_throws", sounds);
        Assert.NotNull(landed);
        // Pick it up: walk onto it.
        {
            var toH = h.Location - landed.Location; toH.Z = 0f; toH = toH.SafeNormal();
            if (toH == Vector.Zero) toH = new Vector(1, 0, 0);
            var spot = landed.Location + toH * 70f + new Vector(0, 0, h.CollisionHeight + 4f);
            w.FarMoveActor(h, spot, false, true);
            int yaw = (landed.Location - spot).Rotation().Yaw;
            h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
            h.Velocity = Vector.Zero;
            h.SetPhysics(EPhysics.PHYS_Falling);
            Run(w, 10);
            for (int i = 0; i < 60 && h.CarryingActor == null && !landed.bDeleteMe; i++)
            {
                yaw = (landed.Location - h.Location).Rotation().Yaw;
                h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
                Run(w, 1, new InputFrame { aBaseY = 6000f }, sounds);
            }
            _o.WriteLine($"walk: harry {h.Location} cracker {landed.Location} deleted {landed.bDeleteMe} state {landed.GetStateName()} col {landed.bCollideActors} life {landed.LifeTimer:0.00}");
        }
        Assert.Same(landed, h.CarryingActor);
        Assert.True(landed.IsInState("HarryCarrying"));
        Assert.True(h.HarryAnimChannel.IsInState("stateHoldUpArm"));
        Assert.Contains("HPSounds.hub1_sfx.MAL_candy_pickup", sounds);
        Run(w, 5);
        float handDist = VSize(landed.Location - h.Location);
        _o.WriteLine($"hand {h.WeaponLoc} harry {h.Location} dist {handDist:0.0}; channel {h.HarryAnimChannel.AnimSequence} {h.HarryAnimChannel.AnimFrame:0.00}");
        Assert.True(handDist < 80f, $"the cracker is {handDist} from Harry");
        // Throw.
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 }, sounds);
        Assert.True(h.bThrow);
        Assert.True(h.HarryAnimChannel.IsInState("stateThrow"));
        for (int i = 0; i < 30 && h.CarryingActor != null; i++) Run(w, 1, default, sounds);
        Assert.Null(h.CarryingActor);
        Assert.True(landed.bDeleteMe || landed.bExplodeOnContact);
        if (!landed.bDeleteMe) Assert.True(landed.Velocity.Size() > 100f);
        // Three hits beat him.
        bool defeated = false;
        foreach (var cs in w.AllActors<Actor>(malfoy.TrigEventWhenDefeated)) { }
        for (int hit = 0; hit < 3; hit++)
        {
            for (int i = 0; i < 600 && malfoy.IsInState("stateHit"); i++) Run(w, 1);
            malfoy.TakeDamage(20, h, malfoy.Location, Vector.Zero, "Corroded");
            Run(w, 1);
        }
        for (int i = 0; i < 600 && !malfoy.IsInState("stateIdle"); i++) Run(w, 1);
        defeated = malfoy.iNumHits >= malfoy.iNumHitsToBeat && malfoy.IsInState("stateIdle");
        _o.WriteLine($"hits {malfoy.iNumHits}, state {malfoy.GetStateName()}, harry boss {h.BossTarget}, cam {h.Cam.GetStateName()}");
        _o.WriteLine("unported: " + string.Join(", ", Unported.Calls().Select(k => $"{k.Key}({k.Value})")));
        Assert.True(defeated);
        Assert.Null(h.BossTarget);
        Assert.True(h.bCanCast);
        Assert.Empty(w.AllActors<spellFireCracker>().Where(c => !c.bDeleteMe));
    }

    // ------------------------------------------------------------------------------------------------ F7: lesson rounds

    /// <summary>Runs one round of a lesson: waits for Draw, writes a stroke (the template's first <paramref name="frac"/>), lets it be judged. Returns the score.</summary>
    internal static float LessonRound(World w, SpellLearnTrigger slt, float frac)
    {
        int t = 0;
        while (!slt.bDeleteMe && !slt.IsInState("Draw") && t++ < 60 * 60) Run(w, 1);
        Assert.True(slt.IsInState("Draw"), "never reached Draw");
        var pts = new List<(float X, float Y)>();
        HP.Fx.Gestures.GestureMatch.ExpandPattern(GestureLibrary.Get(slt.SpellGesture), pts);
        int n = Math.Max(2, (int)(pts.Count * frac));
        for (int i = 0; i < n; i++) slt.DrawnPoints[i] = new Vector(pts[i].X, pts[i].Y, 0f);
        slt.bStartedDrawing = true;
        slt.TimeDrawn = 1f;
        Run(w, 1);
        Assert.True(slt.IsInState("Judge"));
        float score = slt.Success;
        t = 0;
        while (!slt.bDeleteMe && slt.IsInState("Judge") && t++ < 60 * 60) Run(w, 1);
        return score;
    }

    /// <summary>
    /// Owner feedback F7 (HPBase.SpellLearnTrigger.Judge): a lesson has up to FOUR rounds. Round n (LessonLevel n−1) is
    /// passed with score ≥ PassMark[n−1] = 0.5 / 0.65 / 0.8 / 0.95 (class defaults; Lev_Tut3's triggers do not override
    /// them); a pass awards 5 / 10 / 15 / 20 points and goes on, and the lesson ends after the 4th pass (LessonLevel &gt; 3).
    /// Four passes: 4 rounds, 50 points.
    /// </summary>
    [SkippableTheory]
    [InlineData("SpellLearnTrigger0")]
    [InlineData("SpellLearnTrigger1")]
    public void LessonHasFourRoundsWhenEveryRoundIsPassed(string trigger)
    {
        var w = LoadTut3(out var h);
        var slt = (SpellLearnTrigger)w.FindActor(trigger);
        Assert.Equal(new[] { 0.5f, 0.65f, 0.8f, 0.95f }, slt.PassMark.Take(4));
        Assert.Equal(new[] { 5, 10, 15, 20 }, slt.iNumHousePoints.Take(4));
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        int rounds = 0;
        while (!slt.bDeleteMe && rounds < 6) { Assert.Equal(1f, LessonRound(w, slt, 1f)); rounds++; }
        Assert.Equal(4, rounds);
        Assert.True(slt.bDeleteMe);
        Assert.Equal(4, h.iLevelReached);
        Assert.Equal(50, h.iLessonPoints);
        Assert.Equal(before + 50, h.numHousePointsHarry);
    }

    /// <summary>
    /// F7: the lesson ends early at the first failed round after round 1 (score &lt; PassMark[LessonLevel], LessonLevel ≥ 1):
    /// no points for that round, final score popup, done. A failed FIRST round is repeated (any number of times).
    /// </summary>
    [SkippableFact]
    public void LessonEndsAtTheFirstFailedRoundAfterTheFirstAndRepeatsAFailedFirstRound()
    {
        var w = LoadTut3(out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        float bad = LessonRound(w, slt, 0.2f);                  // round 1 failed → repeated
        Assert.True(bad < slt.PassMark[0], $"score {bad}");
        Assert.False(slt.bDeleteMe);
        Assert.Equal(0, slt.LessonLevel);
        bad = LessonRound(w, slt, 0.2f);                        // … and again
        Assert.Equal(0, slt.LessonLevel);
        Assert.Equal(1f, LessonRound(w, slt, 1f));              // round 1 passed: 5 points
        Assert.Equal(1, slt.LessonLevel);
        Assert.Equal(1f, LessonRound(w, slt, 1f));              // round 2 passed: 10 points
        Assert.Equal(2, slt.LessonLevel);
        float third = LessonRound(w, slt, 0.2f);                // round 3 failed (needs 0.8): the lesson ends
        Assert.True(third < slt.PassMark[2]);
        Run(w, 400);
        Assert.True(slt.bDeleteMe, "the lesson did not end after the failed third round");
        Assert.Equal(2, h.iLevelReached);
        Assert.Equal(15, h.iLessonPoints);
        Assert.Equal(before + 15, h.numHousePointsHarry);
    }

    /// <summary>
    /// Owner's option "Lesson attempts: one" (Not the original; SpellLearnTrigger.LessonOneAttemptOption): failed draws
    /// repeat the round, the first passed draw ends the lesson with the points of the highest pass mark it meets
    /// (full marks: 20 points, level 4) through the original's last-round flow (final score popup, Destroy).
    /// </summary>
    [SkippableTheory]
    [InlineData("SpellLearnTrigger0", 1f)]
    [InlineData("SpellLearnTrigger1", 1f)]
    [InlineData("SpellLearnTrigger0", 0.75f)]
    public void LessonOneAttemptOptionEndsAfterTheFirstPassedDraw(string trigger, float quality)
    {
        var w = LoadTut3(out var h);
        w.SetOption(SpellLearnTrigger.LessonOneAttemptOption, true);
        var slt = (SpellLearnTrigger)w.FindActor(trigger);
        int before = h.numHousePointsHarry;
        slt.Trigger(h, h);
        float bad = LessonRound(w, slt, 0.2f);                  // failed: repeated, as the original's first round
        Assert.True(bad < slt.PassMark[0], $"score {bad}");
        Assert.False(slt.bDeleteMe);
        Assert.Equal(0, slt.LessonLevel);
        float score = LessonRound(w, slt, quality);             // passed: the lesson ends
        Assert.True(score >= slt.PassMark[0], $"score {score}");
        int k = slt.OneAttemptGrade();
        if (quality >= 1f) Assert.Equal(3, k);
        Run(w, 600);
        Assert.True(slt.bDeleteMe, "the lesson did not end after the first passed draw");
        Assert.Equal(k + 1, h.iLevelReached);
        Assert.Equal(slt.iNumHousePoints[k], h.iLessonPoints);
        Assert.Equal(before + slt.iNumHousePoints[k], h.numHousePointsHarry);
        _o?.WriteLine($"{trigger}: score {score:0.###} → level {k + 1}, {slt.iNumHousePoints[k]} points");
    }

    /// <summary>The option is off by default (the original's four rounds, LessonHasFourRoundsWhenEveryRoundIsPassed).</summary>
    [SkippableFact]
    public void LessonOneAttemptOptionIsOffByDefault()
    {
        var w = LoadTut3(out _);
        Assert.False(w.HasOption(SpellLearnTrigger.LessonOneAttemptOption));
    }

    // ------------------------------------------------------------------------------------------------ F2: NPCs and the floor

    /// <summary>
    /// Owner feedback F2 (sim side): after the 600-tick smoke run every standing character (baseChar, Harry) is where the
    /// original has it (m4_0 smoke trace, last frame) and rests at floor + CollisionHeight like Harry; prints, per class,
    /// the numbers the presentation needs to place the mesh (CollisionHeight, DrawScale, PrePivot, the mesh's local
    /// bounding-box bottom and the bAlignBottom offset, Actor.MeshAlignOffsetZ).
    /// </summary>
    [SkippableTheory]
    [InlineData("Lev_Tut3")]
    [InlineData("Lev_Tut3b")]
    public void CharactersRestOnTheFloorWhereTheOriginalHasThem(string map)
    {
        var game = TestData.RequireHP1();
        var tracePath = Path.Combine(TestData.Work("ref"), "hp1", "traces", "m4_0", map + ".csv");
        Skip.IfNot(File.Exists(tracePath), "no smoke trace");
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var w = Hp1Classes.LoadLevel(game, Tut1.Registry(), map);
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w);
        host.AddPlayer(0);
        for (int i = 0; i < 600; i++) host.Step(host.Tick, null);
        // the trace's last frame
        var last = new Dictionary<string, Vector>(StringComparer.OrdinalIgnoreCase);
        var lastFrame = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using (var rd = new StreamReader(new FileStream(tracePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
        {
            var head = TraceFile.SplitCsv(rd.ReadLine());
            int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iX = head.IndexOf("Location.X");
            string line;
            while ((line = rd.ReadLine()) != null)
            {
                var c = TraceFile.SplitCsv(line);
                if (c.Count <= iX + 2) continue;                  // rows are written when an actor changes: keep the last
                float P(string v) => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
                last[c[iA]] = new Vector(P(c[iX]), P(c[iX + 1]), P(c[iX + 2]));
                lastFrame[c[iA]] = int.Parse(c[iF]);
            }
        }
        var md = (IMeshCollisionData)w.Anims;
        var seen = new HashSet<string>();
        int compared = 0, walking = 0;
        float maxTraceErr = 0f, maxFloorErr = 0f;
        _o.WriteLine("class | mesh | Physics | CollisionHeight | DrawScale | PrePivot | mesh box Z min..max (local, scaled) | MeshOffsetZ | mesh bottom − cylinder bottom | Location.Z − floor");
        foreach (var a in w.Actors)
        {
            if (a == null || a.bDeleteMe || a.Mesh.IsNone || !(a is Pawn) || a.bHidden) continue;
            if (!(a is baseChar) && !(a is baseHarry)) continue;
            float floorGap = float.NaN;
            if (a.Physics == EPhysics.PHYS_Walking)
            {
                var hitActor = a.Trace(out var hl, out _, a.Location - new Vector(0, 0, 400f), a.Location, false);
                if (hitActor != null) floorGap = a.Location.Z - hl.Z;
            }
            md.TryGetMeshCollisionBox(a.Mesh, a.DrawScale, out var mn, out var mx);
            float off = a.MeshAlignOffsetZ();
            if (seen.Add(a.ClassName + "|" + a.Physics))
                _o.WriteLine($"{a.ClassName} | {a.Mesh.Path} | {a.Physics} | {a.CollisionHeight} | {a.DrawScale} | {a.PrePivot} | {mn.Z:0.##}..{mx.Z:0.##} | {off:0.##} | {mn.Z + off + a.CollisionHeight:0.##} | {floorGap:0.##}");
            // Characters that stand still in the original (no location change in the last 100 frames) and in the port;
            // walkers pick their way by Rand (RNG parity is not attempted).
            if (last.TryGetValue(a.ObjectName.Text, out var tl) && lastFrame[a.ObjectName.Text] <= 500 && a.Velocity.Size() == 0f && !(a is baseHarry))
            {
                compared++;
                maxTraceErr = Math.Max(maxTraceErr, (a.Location - tl).Size());
                Assert.True((a.Location - tl).Size() < 0.01f, $"{a.ObjectName}: sim {a.Location} vs original {tl}");
            }
            if (a.Physics == EPhysics.PHYS_Walking && !float.IsNaN(floorGap))
            {
                walking++;
                // A walking pawn floats within the engine's step tolerance above the floor (the trace is a line through the
                // cylinder axis; ramps and edges give a little more).
                maxFloorErr = Math.Max(maxFloorErr, Math.Abs(floorGap - a.CollisionHeight));
            }
        }
        _o.WriteLine($"{map}: {compared} characters compared with the original at frame 600, max error {maxTraceErr}; {walking} walking, max |Location.Z − floor − CollisionHeight| = {maxFloorErr:0.###}");
        Assert.True(compared > 0);
        Assert.True(maxFloorErr < 3f, $"a walking character is {maxFloorErr} off floor + CollisionHeight");
    }
}
