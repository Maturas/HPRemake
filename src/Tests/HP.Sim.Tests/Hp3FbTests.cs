using HP.Game.HP3.kwGame;
using HP.Game.HP3;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// FB1126 (agent hp3fb): owner feedback on build hp_2026-11-26a, HP3 presentation / audio / HUD items T26–T34.
/// Skips without HP3\.
/// </summary>
public class Hp3FbTests
{
    readonly ITestOutputHelper _o;
    public Hp3FbTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void MessageTriggerDispatchesTaggedAndTouchingPawnCommands()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        for (int i = 0; i < 60 * 150 && !(i > 120 && KWCutScene.Playing(w) == null); i++) host.Step(host.Tick, null);
        var hero = Assert.IsAssignableFrom<KWPawn>(w.Level.PlayerHeroActor);
        var ron = w.AllActors<HP.Game.HP3.HGame.Ron>().Single();
        var trigger = w.Level.Spawn<MessageTrigger>();
        trigger.Event = ron.Tag;
        trigger.CutExitCommand = "StopFollowing";
        trigger.bAlsoDoNormalTrigger = false;
        Assert.Same(hero, ron.KWAIController.LeadChar);
        trigger.Activate(hero, hero);
        Assert.Null(ron.KWAIController.LeadChar);
        trigger.bDoItToTouchingActor = true;
        trigger.CutExitCommand = "Follow " + hero.Tag.Text;
        trigger.Activate(ron, ron);
        Assert.Same(hero, ron.KWAIController.LeadChar);

        var book = w.AllActors<HP.Game.HP3.HGame.MonsterBook>().Single();
        trigger.CutExitCommand = "";
        trigger.nUntouchOnEvent = "BeatBoss";
        Assert.False(book.bBattleEnded);
        trigger.Deactivate(book, book);
        Assert.True(book.bBattleEnded);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void C2_ExpressPartyGateWaitsForWalkOrTeleport(bool teleport)
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host, players: 2);
        for (int i = 0; i < 60 * 150 && !(i > 120 && KWCutScene.Playing(w) == null); i++) host.Step(host.Tick, null);
        var lead = Assert.IsAssignableFrom<KWPawn>(host.PlayerPawnOf(0));
        var partner = Assert.IsAssignableFrom<KWPawn>(host.PlayerPawnOf(1));
        var stand = lead.Location;
        Assert.True(w.FarMoveActor(partner, stand + new Vector(450f, 0f, 0f), false, true));

        var scene = w.AllActors<KWCutScene>().First(a => a.ScriptFileName == "0040ADV1JMPCLIMBTUT");
        var gate = w.Level.Spawn<CutSceneTrigger>();
        gate.Event = scene.Tag;
        gate.bInitiallyActive = gate.bTriggerOnceOnly = true;
        gate.bOnlyFirstTouchLastUnTouch = true;
        gate.SetCollisionSize(30f, 65f);
        gate.SetCollision(true, false, false);
        Assert.True(w.FarMoveActor(gate, stand, false, true));
        Assert.Equal(CoopPartyKind.CutScene, World.CoopPartyGateKind(gate));
        gate.BeginTouch(lead);
        host.Step(host.Tick, null);
        Assert.True(w.WaitingForParty(lead));
        Assert.Equal(0, w.CoopTeleportTargetSlot(partner));
        Assert.False(scene.bInCutScene);

        var move = new DeviceInput { aForward = 1f, aTurn = 0.1f, Pressed = DeviceButtons.Jump };
        host.Step(host.Tick, new[] { move, default });
        Assert.Equal(0f, w.GetInput(0).aBaseY);
        Assert.NotEqual(0f, w.GetInput(0).aArrowRight);
        Assert.False(w.GetInput(0).ExecJump);
        Assert.False(w.GetInput(0).ExecAltFire);
        Assert.True((lead.Location - stand).Size2D() < 5f);

        if (teleport)
            host.Step(host.Tick, new[] { default, new DeviceInput { Pressed = DeviceButtons.CoopTeleport } });
        else
        {
            Assert.True(w.FarMoveActor(partner, stand + new Vector(0f, 52f, 0f), false, true));
            gate.BeginTouch(partner);
            host.Step(host.Tick, null);
        }
        Assert.True((partner.Location - stand).Size2D() < 120f);
        Assert.False(w.WaitingForParty(lead));
        Assert.False(gate.bInitiallyActive);
        for (int i = 0; i < 15 && !scene.bInCutScene; i++) host.Step(host.Tick, null);
        Assert.True(scene.bInCutScene);
    }

    [SkippableFact]
    public void C3_EachLocalHeroCanTargetSpellsAndKeepsTheirOwnVoice()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        for (int i = 0; i < 60 * 150 && !(i > 120 && KWCutScene.Playing(w) == null); i++) host.Step(host.Tick, null);
        var harry = Assert.IsType<HP.Game.HP3.HGame.harry>(host.PlayerPawnOf(0));
        Assert.False(harry.HasSpell(typeof(HP.Game.HP3.HGame.RetractumSpell)));
        Assert.True(host.AddPlayer(1));
        Assert.True(host.AddPlayer(2));

        for (int i = 0; i < 3; i++)
        {
            var hero = Assert.IsAssignableFrom<HP.Game.HP3.HGame.HPHeroPawn>(host.PlayerPawnOf(i));
            foreach (var spell in new[] { typeof(HP.Game.HP3.HGame.DepulsoSpell), typeof(HP.Game.HP3.HGame.RetractumSpell),
                         typeof(HP.Game.HP3.HGame.LapiforsSpell), typeof(HP.Game.HP3.HGame.DraconisForsSpell) })
                Assert.True(hero.ChooseSpell(spell), $"{hero.ObjectName} can choose {spell.Name}");
            Assert.False(hero.HasSpell(typeof(HP.Game.HP3.HGame.DraconisForsFireSpell)));
        }

        var hermione = Assert.IsType<HP.Game.HP3.HGame.Hermione>(host.PlayerPawnOf(2));
        var ctrl = Assert.IsAssignableFrom<KWHeroController>(host.ControllerOf(2));
        var cursor = Assert.IsType<HP.Game.HP3.HGame.SpellCursor>(ctrl.Cursor);
        Assert.True(w.FarMoveActor(hermione, harry.Location + new Vector(400f, 0f, 0f), false, true));
        var target = w.Level.Spawn<HP.Game.HP3.HGame.SpellTrigger>();
        Assert.True(w.FarMoveActor(target, hermione.Location + new Vector(0f, 50f, 0f), false, true));
        target.vulnerableToClass = typeof(HP.Game.HP3.HGame.RetractumSpell);
        target.fMaxDistanceForReaction = 120f;
        target.bInitiallyActive = target.bProjTarget = true;
        target.SetCollision(true, false, false);
        Assert.True(cursor.IsValidTarget(target));
        cursor.lockOn(target);
        Assert.Same(target, cursor.aCurrentTarget);

        hermione.StartCasting(target.vulnerableToClass);
        hermione.castSpell(target, default, target.vulnerableToClass);
        bool HeardIncantation() => w.Events.Any(e => e.Kind == SimEventKind.PlaySound && e.Source == hermione &&
            e.Asset?.IndexOf("SpellCasting", StringComparison.OrdinalIgnoreCase) >= 0);
        bool voiced = HeardIncantation();
        for (int i = 0; i < 90; i++)
        {
            host.Step(host.Tick, null);
            voiced |= HeardIncantation();
        }
        Assert.IsType<HP.Game.HP3.HGame.RetractumSpell>(hermione.Wand.LastCastedSpell);
        Assert.False(voiced, "Hermione's Carpe Retractum has no shared or borrowed voice line");
    }

    [SkippableFact]
    public void T39_OnlyRonHasControlDuringTheDementorPuzzle()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host, players: 3);
        for (int i = 0; i < 60 * 150 && !(i > 120 && KWCutScene.Playing(w) == null); i++) host.Step(host.Tick, null);
        var seats = Enumerable.Range(0, 3).Select(i => Assert.IsAssignableFrom<KWHeroController>(host.ControllerOf(i))).ToArray();
        var ron = seats.Single(c => c.Pawn is HP.Game.HP3.HGame.Ron);
        Assert.NotEqual(0, ron.PlayerIndex);

        var encounter = Assert.IsType<HP.Game.HP3.HGame.DementorEncounter>(w.FindActor("DementorEncounter0"));
        encounter.Trigger(null, null);
        encounter.Trigger(null, null);
        for (int i = 0; i < 60 && Hp3Game.DementorPuzzleController(w) == null; i++) host.Step(host.Tick, null);
        Assert.Same(ron, Hp3Game.DementorPuzzleController(w));
        var harry = Assert.IsType<HP.Game.HP3.HGame.harry>(encounter.Victim);
        Assert.True(harry.IsInState("DementorEncounterCollapse"));
        Assert.Equal(EPhysics.PHYS_None, harry.Physics);
        Assert.False(harry.CanCastAim());
        int health = harry.Health;
        harry.TakeDamage(1, null, harry.Location, Vector.Zero, "DementorFrostDamage");
        Assert.Equal(health - 1, harry.Health);

        var forward = new DeviceInput { aForward = 1f };
        host.Step(host.Tick, new[] { forward, forward, forward });
        Assert.True(ron.savedAForward > 0f, "Ron keeps his input");
        foreach (var spectator in seats.Where(c => c != ron)) Assert.Equal(0f, spectator.savedAForward);
        Assert.Equal(Vector.Zero, harry.Velocity);

        int ronSlot = ron.PlayerIndex;
        host.Restore(host.Snapshot());
        Assert.Same(host.ControllerOf(ronSlot), Hp3Game.DementorPuzzleController(w));
        var restoredEncounter = Assert.IsType<HP.Game.HP3.HGame.DementorEncounter>(w.FindActor("DementorEncounter0"));
        harry = Assert.IsType<HP.Game.HP3.HGame.harry>(restoredEncounter.Victim);
        Assert.True(harry.IsInState("DementorEncounterCollapse"));
        restoredEncounter.Destroy();
        Assert.Null(Hp3Game.DementorPuzzleController(w));
        Assert.False(harry.IsInState("DementorEncounterCollapse"));
        Assert.NotEqual(EPhysics.PHYS_None, harry.Physics);
        host.Step(host.Tick, new[] { forward, forward, forward });
        var hermione = Assert.IsAssignableFrom<KWHeroController>(host.ControllerOf(2));
        Assert.True(hermione.savedAForward > 0f, "the spectator resumes control after the puzzle");
    }

    /// <summary>T34: the narrator (Say on the Camera thread → the spawned HPCam) speaks at pitch 1, not HP1's byte 64
    /// (which the UE2 device clamps to 2.0).</summary>
    [SkippableFact]
    public void T34_NarratorLinesPlayAtNormalPitch()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_GroundsDADA", out var host);
        var lines = new List<SimEvent>();
        for (int i = 0; i < 60 * 20 && lines.Count < 2; i++)
        {
            host.Step(host.Tick, null);
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Asset != null && e.Asset.StartsWith("AllDialog.PC_NAR", StringComparison.OrdinalIgnoreCase))
                    lines.Add(e);
        }
        foreach (var e in lines) _o.WriteLine($"{e.Asset} on {e.Source?.GetType().Name} pitch {e.B}");
        Assert.NotEmpty(lines);
        Assert.All(lines, e => Assert.Equal(1f, e.B));
        Assert.All(w.Actors.Where(a => a != null && !a.bDeleteMe), a => Assert.Equal(1f, a.TransientSoundPitch));
    }

    /// <summary>T27: unlocking the 0020 padlock by Alohomora is heard through the spell (the Express padlocks have no own
    /// opening sound: their map Anims.Opening is None): the flying spell's CastSound (cast_Alohamora, SLOT_None, 1.0) and
    /// on hitting AlohomoraTrigger0 one of baseSpell.fxHitSounds (s_spell_hit2..4, SLOT_None, 1.0, radius 2000, pitch
    /// 1); the padlock opens (stateEnd).</summary>
    [SkippableFact]
    public void T27_AlohomoraUnlockIsHeard()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var harry = (HP.Game.HP3.HGame.HPHeroPawn)w.Level.PlayerHeroActor;
        var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
        Assert.True(harry.SetLocation(t2.Location + new Vector(0, 0, 10)));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Hp3SpellTests.WaitCut(w, host);
        var hc = Hp3Game.GetHeroController(w);
        var sc = Assert.IsType<HP.Game.HP3.HGame.SpellCursor>(hc.Cursor);
        var alo = w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
        var padlocks = w.Actors.OfType<HP.Game.HP3.HGame.AlohomoraPadLock>().Where(p => !p.bDeleteMe).ToList();
        var sounds = new List<SimEvent>();
        int lockedAt = -1;
        for (int t = 0; t < 60 * 8; t++)
        {
            var cam = hc.rCameraRot();
            var want = (alo.Location - hc.vCameraStart()).Rotation();
            int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
            bool hold = t >= 20 && (lockedAt < 0 || t < lockedAt + 40);
            host.Step(host.Tick, new[] { new DeviceInput { aTurn = Math.Clamp(dy / 3000f, -1f, 1f), aLookUp = Math.Clamp(dp / 3000f, -1f, 1f), Buttons = hold ? DeviceButtons.Fire : DeviceButtons.None } });
            if (lockedAt < 0 && sc.aCurrentTarget != null) lockedAt = t;
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Source is HP.Game.HP3.HGame.baseSpell)
                {
                    sounds.Add(e);
                    _o.WriteLine($"t{t} {e.Asset} on {e.Source.GetType().Name} vol {e.A} pitch {e.B} radius {e.C} slot {e.Slot}");
                }
            if (lockedAt >= 0 && t > lockedAt + 120) break;
        }
        Hp3SpellTests.WaitCut(w, host);
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        foreach (var p in padlocks)
            _o.WriteLine($"locked t{lockedAt}; {p.ObjectName} tag {p.Tag} {p.GetStateName()} deleted {p.bDeleteMe}");
        Assert.Contains(padlocks, p => p.bDeleteMe);   // the 0020 padlock opened (stateEnd: bDestroable, faded out)
        var cast = Assert.Single(sounds, e => e.Asset.Equals("SoundEffects.Magic.cast_Alohamora", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(SoundSlot.None, cast.Slot);
        var hit = Assert.Single(sounds, e => e.Asset.StartsWith("SoundEffects.Magic.s_spell_hit", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2000f, hit.C);
        Assert.Equal(1f, hit.A);
        Assert.Equal(1f, hit.B);
    }

    /// <summary>
    /// T28 / T31 / T32 over the whole by-input Express route (Hp3ExpressRunThrough): no non-static actor the presentation
    /// would draw as an editor-icon sprite (the AntiPortalActors keep DT_AntiPortal 11); the Monster Book groans, spits,
    /// spawns its pages with their sounds and the pages bite, cry out and die with their explosion emitters; the Dementor
    /// encounter's door hits and crate sounds.
    /// </summary>
    [SkippableFact]
    public void T28_T31_T32_ExpressRoute()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
        var sounds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var spawned = new Dictionary<string, int>();
        var known = new HashSet<Actor>(w.Actors.Where(a => a != null));
        var sprites = new HashSet<string>();
        int tick = 0;
        while (run.Next() is DeviceInput inp)
        {
            host.Step(host.Tick, new[] { inp });
            run.TakeShot();
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Asset != null && e.Source != null)
                {
                    string k = e.Source.GetType().Name + ":" + e.Asset.Substring(e.Asset.LastIndexOf('.') + 1);
                    sounds[k] = sounds.TryGetValue(k, out var n) ? n + 1 : 1;
                }
            foreach (var a in w.Actors)
                if (a != null && known.Add(a)) spawned[a.GetType().Name] = spawned.TryGetValue(a.GetType().Name, out var n) ? n + 1 : 1;
            if (++tick % 60 == 0)
                foreach (var a in w.Actors)
                    if (a != null && !a.bDeleteMe && !a.bHidden && !a.bStatic && a.DrawType == EDrawType.DT_Sprite && !(a is Controller) && !(a is Mover))
                        sprites.Add($"{a.GetType().Name} {a.ObjectName} {a.Texture}");
        }
        Assert.Null(run.Failure);
        foreach (var kv in sounds.Where(kv => kv.Key.StartsWith("Monster") || kv.Key.StartsWith("Dementor")).OrderBy(kv => kv.Key)) _o.WriteLine($"{kv.Key} x{kv.Value}");
        foreach (var s in sprites) _o.WriteLine($"sprite: {s}");
        // T28: the AntiPortalActors (and anything else non-static) are not drawn as sprites.
        Assert.DoesNotContain(sprites, s => s.Contains("AntiPortal"));
        // Trigger5: the map sets bHidden False on it, but it stands in solid space behind the Dementor car's end wall
        // (H3.11, checked: never seen) — the original's data.
        Assert.Empty(sprites.Where(s => !s.StartsWith("Trigger Trigger5 ")));
        int Count(string k) => sounds.Where(kv => kv.Key.StartsWith(k, StringComparison.OrdinalIgnoreCase)).Sum(kv => kv.Value);
        // T31: the book and its pages.
        Assert.True(Count("MonsterBook:mbom_groan") > 0, "book groans");
        Assert.True(Count("MonsterBook:mbom_spitpage") > 0, "book spits");
        Assert.True(Count("MonsterBook:mbom_page_spawn") > 0, "page spawn sounds");
        Assert.True(Count("MonsterBookPage:pixie_ouch4") > 0, "pages cry out when hit / biting");
        Assert.True(Count("MonsterBookPage:mbom_page_death") > 0, "page death sounds");
        Assert.True(Count("MonsterBookPage:door_sliding02") > 0, "attack sound");
        Assert.True(spawned.GetValueOrDefault("MBookPageExplode") > 0, "page explosions");
        Assert.True(spawned.GetValueOrDefault("MBookPageTrail") > 0, "attack trails");
        // T32: the Dementors hammering on the door, the crates.
        Assert.True(Count("DementorDoor:dementor_doorhit") > 0, "door hits");
        Assert.True(Count("DementorCrate:") > 0, "crate sounds");
    }

    /// <summary>T33: PatronumSpell's charge (Lupin's StartCasting in 0180 DemExit, here the Express's Lupin after the
    /// intro): the charging spell carries spell_patronus_charge; the light ring (PatBodyChargeEmitter) travels from the
    /// shoulder to the wand tip over the 2 s charge (segments 0..2); the charge levels spawn the wand emitters; past the
    /// last level the charge ends (the ambient sound off).</summary>
    [SkippableFact]
    public void T33_PatronusChargeRingAndSound()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var lupin = w.Actors.OfType<HP.Game.HP3.HGame.HPCharacter>().First(a => a.GetType().Name == "Lupin" && !a.bDeleteMe);
        lupin.ShowWeapon(true);
        lupin.StopCasting();
        lupin.StartCasting(typeof(HP.Game.HP3.HGame.PatronumDementorSpell));
        var spell = w.Actors.OfType<HP.Game.HP3.HGame.PatronumSpell>().FirstOrDefault(s => !s.bDeleteMe);
        Assert.NotNull(spell);
        Assert.Equal("SoundEffects.Magic.spell_patronus_charge", spell.AmbientSound.Path);
        Assert.NotNull(spell.BodyChargeEffect);
        float maxSegDist = 0f;
        var dists = new List<float>();
        Vector? first = null;
        for (int t = 0; t < 60 * 3; t++)
        {
            host.Step(host.Tick, null);
            if (!spell.IsInState("StateCharge")) { _o.WriteLine($"charge ended at t{t}, ambient {spell.AmbientSound}"); break; }
            var ring = spell.BodyChargeEffect;
            first ??= ring.Location;
            float d = (ring.Location - first.Value).Size();
            dists.Add(d);
            maxSegDist = Math.Max(maxSegDist, d);
            if (t % 20 == 0) _o.WriteLine($"t{t} segment {spell.currentMIndex} alpha {ring.lastAlpha:0.00} ring {ring.Location} moved {d:0.0} charge {spell.GetChargePercent():0.00} level {spell.currentCIndex} wandfx {spell.fxChargeParticleEffect?.GetType().Name}");
        }
        Assert.True(maxSegDist > 20f, $"the ring travels along the arm ({maxSegDist:0.0} UU)");
        Assert.True(spell.bDeleteMe || !spell.IsInState("StateCharge"), "the charge ends after its last level");
        Assert.True(spell.bDeleteMe || spell.AmbientSound.IsNone, "the charge sound stops");
        Assert.Contains(w.Actors, a => a is HP.Game.HP3.HGame.PatWandEmitter);
    }

    /// <summary>T29: the original's health HUD rules — idle (not drawn) in play; a hero hit (HPHeroPawn.TakeDamage →
    /// FadeHudItem(0)) and a hero switch (SwitchControlToPawn) fade it in: 0.5 s in, 3 s hold, 0.5 s out; not for
    /// DamageType fell.</summary>
    [SkippableFact]
    public void T29_HealthHudFadesInWhenAHeroIsHit()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(w));
        var health = Assert.IsType<HP.Game.HP3.HGame.HudItemHealth>(hud.HudItems[0]);
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        Assert.False(health.IsDrawn, "idle in play");
        var harry = (KWPawn)w.Level.PlayerHeroActor;
        harry.TakeDamage(5, null, harry.Location, Vector.Zero, "fell");
        host.Step(host.Tick, null);
        Assert.False(health.IsDrawn, "fell damage does not show it");
        harry.TakeDamage(5, null, harry.Location, Vector.Zero, "Bitten");
        host.Step(host.Tick, null);
        _o.WriteLine($"after hit: {health.GetStateName()} drawn {health.IsDrawn}");
        Assert.True(health.IsDrawn);
        Assert.Equal("FadeIn", health.GetStateName().Text);
        for (int i = 0; i < 60 * 2; i++) host.Step(host.Tick, null);
        Assert.Equal("Hold", health.GetStateName().Text);
        for (int i = 0; i < 60 * 3; i++) host.Step(host.Tick, null);
        Assert.False(health.IsDrawn, "faded out after 0.5 + 3 + 0.5 s");
    }
}
