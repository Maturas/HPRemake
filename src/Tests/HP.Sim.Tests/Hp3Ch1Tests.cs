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
/// H3.5: HP3_Ch1CarpeRetractum — the level starts in GState000 (the 0612 "alternate" intro is filtered out), 6010Ch1Intro
/// plays and hands Ron to the player, and Ron's Carpe Retractum pulls him to a RetractumTarget through the real input path
/// (aim with the camera, fire held until the spell cursor locks on, released).
/// </summary>
public class Hp3Ch1Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Ch1Tests(ITestOutputHelper o) { _o = o; }

    static Rotator RotOf(Vector v) => v.Rotation();

    static Actor AimAndLock(SimHost host, KWHeroController controller, Actor target)
    {
        var inputs = new DeviceInput[controller.PlayerIndex + 1];
        for (int i = 0; i < 240; i++)
        {
            var cam = controller.rCameraRot();
            var aim = (target.Location - controller.vCameraStart()).Rotation();
            inputs[controller.PlayerIndex] = new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 3000f, -1f, 1f),
                Buttons = i >= 25 ? DeviceButtons.Fire : DeviceButtons.None,
            };
            host.Step(host.Tick, inputs);
            if ((controller.Cursor as SpellCursor)?.aCurrentTarget is Actor locked) return locked;
        }
        return null;
    }

    [SkippableTheory]
    [InlineData("HP3_Ch1CarpeRetractum")]
    [InlineData("HP3_Ch1CarpeRetractumB")]
    [InlineData("HP3_Ch2Draconifors")]
    [InlineData("HP3_Ch2DraconiforsB")]
    public void LocalSeatsJoinAndGatherAfterTheChallengeIntro(string map)
    {
        var w = Hp3CutSceneTests.Load(map, out var host, players: 3);
        Assert.All(Enumerable.Range(0, 3), slot => Assert.True(host.HasPlayer(slot), $"seat {slot} joined {map}"));
        bool sawCamera = false;
        for (int i = 0; i < 60 * 120; i++)
        {
            host.Step(host.Tick, null);
            var scene = KWCutScene.Playing(w);
            if (scene?.CameraToBeControlled != null)
            {
                sawCamera = true;
                Assert.Same(scene.PlayerController.Camera, scene.CameraToBeControlled);
            }
            if (i > 120 && scene == null && Hp3Game.GetHeroController(w)?.Pawn != null) break;
        }
        for (int i = 0; i < 150; i++) host.Step(host.Tick, null);
        var lead = Assert.IsAssignableFrom<HPHeroPawn>(w.Level.PlayerHeroActor);
        var party = Enumerable.Range(0, 3).Select(slot => Assert.IsAssignableFrom<HPHeroPawn>(host.PlayerPawnOf(slot))).ToArray();
        _o.WriteLine($"{map} lead {lead.Label} at {lead.Location}; {string.Join(", ", party.Select(h => $"{h.Label} ({h.GetType().Name}) at {h.Location}, {h.GetStateName()}, hidden {h.bHidden}"))}");
        Assert.Equal(3, party.Distinct().Count());
        Assert.Equal(3, party.Select(p => p.GetType()).Distinct().Count());
        Assert.All(Enumerable.Range(0, 3), slot => Assert.InRange(host.ControllerOf(slot).FlashScale.X, 0.95f, 1f));
        Assert.All(party, hero =>
        {
            Assert.False(hero.bHidden);
            Assert.InRange((hero.Location - lead.Location).Size(), 0f, 150f);
        });

        if (map != "HP3_Ch1CarpeRetractum") return;
        Assert.True(sawCamera);
        var caster = Assert.IsAssignableFrom<HPHeroController>(host.ControllerOf(2));
        var hero2 = Assert.IsAssignableFrom<HPHeroPawn>(caster.Pawn);
        var anchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget19"));
        Assert.Same(anchor, AimAndLock(host, caster, anchor));
        for (int i = 0; i < 180 && hero2.Wand?.LastCastedSpell == null; i++) host.Step(host.Tick, null);
        Assert.IsType<RetractumSpell>(hero2.Wand?.LastCastedSpell);

        var leadController = Assert.IsAssignableFrom<KWHeroController>(lead.Controller);
        Assert.Equal(1, leadController.PlayerIndex);
        var focus = w.AllActors<KWCutScene>().First(scene =>
            string.Equals(scene.ScriptFileName, "6070Ch1PortcullisQC", StringComparison.OrdinalIgnoreCase));
        focus.Trigger(lead, lead);
        for (int i = 0; i < 15 && focus.CameraToBeControlled == null; i++) host.Step(host.Tick, null);
        Assert.Same(leadController, focus.PlayerController);
        Assert.Same(leadController.Camera, focus.CameraToBeControlled);
    }

    [SkippableFact]
    public void ConcurrentCarpeCastsLeaveTheSecondLocalPlayerFreeToCastAgain()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host, players: 2);
        RunIntro(w, host);
        var lead = Assert.IsType<Ron>(w.Level.PlayerHeroActor);
        var guest = Enumerable.Range(0, 2).Select(host.PlayerPawnOf).OfType<HPHeroPawn>().Single(hero => hero != lead);
        Assert.True(Hp3Game.FancySetLocation(lead, new Vector(-1605f, 5415f, 1208.5f)));
        Assert.True(Hp3Game.FancySetLocation(guest, new Vector(-1540f, 5420f, 1208.5f)));
        var anchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget0"));

        // Launch both wand casts before advancing the hit timers. The anchor can carry one pawn at a time.
        lead.Wand.ChooseSpell(typeof(RetractumSpell), true);
        guest.Wand.ChooseSpell(typeof(RetractumSpell), true);
        lead.Wand.castSpell(anchor);
        guest.Wand.castSpell(anchor);
        var firstCast = Assert.IsType<RetractumSpell>(lead.Wand.LastCastedSpell);
        var secondCast = Assert.IsType<RetractumSpell>(guest.Wand.LastCastedSpell);
        for (int i = 0; i < 180 && !anchor.bReachedDest; i++) host.Step(host.Tick, null);

        Assert.True(anchor.bReachedDest);
        Assert.Same(lead, anchor.spellCaster);
        Assert.True(CheckRetractumRope(firstCast, anchor));
        Assert.True(guest.canCast());
        Assert.Null(guest.RetTarget);
        Assert.True(secondCast.bDeleteMe);

        var jump = new DeviceInput[2];
        jump[Assert.IsAssignableFrom<PlayerController>(lead.Controller).PlayerIndex] = new DeviceInput
        {
            Buttons = DeviceButtons.Jump,
            Pressed = DeviceButtons.Jump,
        };
        host.Step(host.Tick, jump);
        Assert.True(anchor.IsInState("StateNonActive"));
        Assert.Null(lead.RetTarget);
        guest.Wand.castSpell(anchor, spellClass: typeof(RetractumSpell));
        for (int i = 0; i < 90 && anchor.spellCaster != guest; i++) host.Step(host.Tick, null);
        Assert.Same(guest, anchor.spellCaster);
        Assert.Same(anchor, guest.RetTarget);
    }

    [SkippableFact]
    public void ConcurrentCarpeSwitchCastsReturnControlToBothPlayers()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host, players: 2);
        RunIntro(w, host);
        var heroes = Enumerable.Range(0, 2).Select(slot => Assert.IsAssignableFrom<HPHeroPawn>(host.PlayerPawnOf(slot))).ToArray();
        var lever = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger8"));
        var platform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover113"));
        Assert.True(Hp3Game.FancySetLocation(heroes[0], new Vector(580, 6340, 1753.15f)));
        Assert.True(Hp3Game.FancySetLocation(heroes[1], new Vector(580, 6285, 1753.15f)));
        foreach (var hero in heroes)
        {
            Assert.True(hero.CanCastAim(), $"{hero} can aim before the switch pull from {hero.GetStateName()}");
            hero.Wand.ChooseSpell(typeof(RetractumSpell), true);
            hero.Wand.castSpell(lever);
            Assert.IsType<RetractumSpell>(hero.Wand.LastCastedSpell);
        }
        Assert.True(lever.bTriggerOnceOnly);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, platform.KeyNum);
        Assert.All(heroes, hero =>
        {
            Assert.True(hero.CanCastAim(), $"{hero} should regain control after the switch moves from {hero.GetStateName()}");
            Assert.False(hero.IsInState("StateRetractum"));
            Assert.Null(hero.RetTarget);
            Assert.True(hero.Wand.LastCastedSpell.bDeleteMe);
        });
    }

    static bool CheckRetractumRope(RetractumSpell spell, Actor target)
    {
        if (spell.TargetActor != target || spell.fxFlyParticleEffect is not { bDeleteMe: false, bHidden: false } rope)
            return false;
        Assert.Same(spell, rope.__LineExpression__Delegate);
        Assert.Equal(spell.fTimeToHit, rope.fTimeToFill);
        Assert.True((rope.Location - spell.Start).Size() <= 0.1f,
            $"rope={rope.Location}, start={spell.Start}, spell={spell.Location}, physics={rope.Physics}, static={rope.bStatic}, movable={rope.bMovable}, base={rope.Base}");
        var direction = (target.Location - rope.Location).SafeNormal();
        Assert.InRange(Vector.Dot(direction, -Coords.FromRotation(rope.Rotation).YAxis), 0.999f, 1.001f);
        return true;
    }

    /// <summary>Runs Ch1's intro (6010Ch1Intro) until no scene plays; returns the scripts that started.</summary>
    internal static System.Collections.Generic.List<string> RunIntro(World w, SimHost host)
    {
        var started = new System.Collections.Generic.List<string>();
        for (int t = 0; t < 60 * 120; t++)
        {
            host.Step(host.Tick, null);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && !started.Contains(p)) started.Add(p);
            if (t > 120 && p == null) break;
        }
        return started;
    }

    [SkippableFact]
    public void Ch1_FireCrabShotHurtsTheHeroAndExpires()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var ron = Assert.IsType<Ron>(Hp3Game.GetHeroController(w).Pawn);
        var crab = w.Level.Spawn<firecrab>(SpawnLocation: ron.Location - new Vector(130f, 0f, 0f));
        Assert.NotNull(crab);
        crab.Trigger(null, ron);
        int health = ron.Health;
        FireCrabSpell shot = null;
        for (int i = 0; i < 160 && ron.Health == health; i++)
        {
            host.Step(host.Tick, null);
            shot ??= w.AllActors<FireCrabSpell>().FirstOrDefault();
        }
        Assert.NotNull(shot);
        Assert.True(shot.bDeleteMe);
        Assert.Equal(health - (int)crab.SpellDamage, ron.Health);
    }

    [SkippableFact]
    public void Ch1_FireCrabsFlipAndCanBePushedAgain()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var ron = Assert.IsType<Ron>(Hp3Game.GetHeroController(w).Pawn);
        var crab = w.AllActors<firecrab>("firecrab1").Single();
        var controller = Assert.IsType<FireCrabController>(crab.Controller);
        Assert.Same(crab, controller.Pawn);
        var spell = ron.Spawn<RictusempraSpell_Combat>();
        spell.vOrigTargetDir = new Vector(0f, 1f, 0f);

        Assert.True(crab.HandleSpell(spell, crab.Location, ron));
        Assert.True(controller.IsInState("DoFlip"));
        Assert.True(crab.IsOnBack());
        Assert.Equal(EPhysics.PHYS_Falling, crab.Physics);
        Assert.True(crab.Velocity.Y > 0f);
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        spell.vOrigTargetDir = new Vector(1f, 0f, 0f);
        Assert.True(crab.HandleSpell(spell, crab.Location, ron));
        Assert.True(crab.IsOnBack());
        Assert.True(crab.Velocity.X > 0f);
        Assert.Equal(0f, crab.Velocity.Y);

        host.Restore(host.Snapshot());
        crab = w.AllActors<firecrab>("firecrab1").Single();
        controller = Assert.IsType<FireCrabController>(crab.Controller);
        Assert.True(controller.IsInState("DoFlip"));
        var pitMessage = w.Level.Spawn<MessageTrigger>();
        pitMessage.Event = crab.Tag;
        pitMessage.nOnEvent = "Destroy";
        pitMessage.Activate(null, null);
        Assert.True(crab.bDeleteMe);
        Assert.True(controller.bDeleteMe);
    }

    [SkippableFact]
    public void Ch1_RonCanPickUpAndThrowALandedCracker()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var ron = Assert.IsType<Ron>(Hp3Game.GetHeroController(w).Pawn);
        var landing = ron.Location - ron.Rotation.Vector() * 85f;
        landing.Z -= ron.CollisionHeight - 8f;
        var cracker = ron.Spawn<WizardCracker>(SpawnLocation: landing);
        Assert.NotNull(cracker);
        cracker.SetOwner(null);
        cracker.SetCrackerParams(5f, 10f, 100f);
        cracker.OnEvent("thrown");
        cracker.OnEvent("arm");
        cracker.Landed(new Vector(0f, 0f, 1f));

        var approach = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(landing.X, landing.Y, 5f) });
        for (int i = 0; i < 180 && !ron.IsInState("StateCarryItem"); i++)
        {
            var input = new DeviceInput();
            approach.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.Same(cracker, ron.aHolding);
        Assert.Same(ron, cracker.Owner);
        Assert.Same(ron, cracker.Base);
        Assert.Equal(ron.PickupBoneName, cracker.AttachmentBone);
        Assert.False(ron.CanCastAim());
        Assert.True(ron.IsInState("StateCarryItem"));

        host.Restore(host.Snapshot());
        ron = Assert.IsType<Ron>(Hp3Game.GetHeroController(w).Pawn);
        cracker = Assert.IsType<WizardCracker>(ron.aHolding);
        Assert.Same(ron, cracker.Owner);
        Assert.Same(ron, cracker.Base);

        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Fire, Pressed = DeviceButtons.Fire } });
        for (int i = 0; i < 180 && ron.IsInState("stateThrowItem"); i++) host.Step(host.Tick, null);
        Assert.Null(ron.aHolding);
        Assert.Null(cracker.Base);
        Assert.True(cracker.bReleased);
        Assert.False(cracker.bThrownByImp);
        for (int i = 0; i < 180 && !cracker.bDeleteMe; i++) host.Step(host.Tick, null);
        Assert.True(cracker.bDeleteMe, "the thrown cracker explodes on impact");
    }

    /// <summary>
    /// H3.5: a challenge shield picked up (ChallengeStar → ChallengeStarInvItem → HPHeroPawn.AddInventory →
    /// ChallengeStarManager.ChallengeStarFound): the shield goes, the manager counts it for level "cr" (and its linked B
    /// level), the stars HUD item (HudItemStars, GetInventoryCount('ChallengeStar')) shows 1.
    /// </summary>
    [SkippableFact]
    public void Ch1_PickingUpAShieldCountsOnTheStarsHud()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var hc = Hp3Game.GetHeroController(w);
        var ron = (HPHeroPawn)hc.Pawn;
        var hud = Hp3Game.HudOf(hc);
        Assert.NotNull(hud);
        var stars = hud.HudItems.OfType<HudItemStars>().Single();
        var shields = w.Actors.OfType<ChallengeStar>().Where(s => !s.bDeleteMe).ToList();
        foreach (var s in shields)
            _o.WriteLine($"shield {s.ObjectName} tag {s.Tag} final {s.bIsFinalShield} state {s.GetStateName()} hidden {s.bHidden} col {s.bCollideActors} inGS {s.bInCurrentGameState} at {s.Location}");
        Assert.True(shields.Count >= 6, "Ch1 has its CRS01–CRS06 shields");
        var shield = shields.Where(s => !s.bIsFinalShield && !s.Tag.IsNone && s.bCollideActors && !s.bHidden).OrderBy(s => (s.Location - ron.Location).Size()).First();
        Assert.Equal(0, ron.GetInventoryCount("ChallengeStar"));
        // Ron is placed beside the shield and moved into it (MoveSmooth): a placement onto it would touch it from where he stood
        // (ULevel::FarMoveActor sends the touches before the move, so the pickup's line-of-sight test fails).
        bool placed = Hp3Game.FancySetLocation(ron, shield.Location + new Vector(-90, 0, ron.CollisionHeight - shield.CollisionHeight));
        ron.MoveSmooth(new Vector(shield.Location.X - ron.Location.X, shield.Location.Y - ron.Location.Y, 0));
        string seen = null;
        int count = 0;
        for (int i = 0; i < 60; i++)
        {
            host.Step(host.Tick, null);
            if (stars.IsDrawn && seen == null) { seen = stars.GetStateName().Text; count = stars.ItemCount; }
        }
        var m = Hp3Game.ChallengeStarManagerOf(w);
        _o.WriteLine($"picked {shield.ObjectName} ({shield.Tag}) placed {placed}: deleted {shield.bDeleteMe} hidden {shield.bHidden}; manager found {m.NumFound()} / {m.TotalInLevel()} (level {w.Level.ID}); hud {seen} count {count}; carried {ron.GetInventoryCount("ChallengeStar")}; ron at {ron.Location} phys {ron.Physics} shield at {shield.Location} touching [{string.Join(",", shield.Touching.Where(x => x != null).Select(x => x.ObjectName))}]");
        foreach (var kv in HP.Game.HP3.Unported.Calls().Where(kv => kv.Key.Contains("Star") || kv.Key.Contains("Pickup"))) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.True(shield.bDeleteMe || shield.bHidden, "the shield was picked up");
        Assert.True(m.HasChallengeStarBeenFound(shield.Tag.Text));
        Assert.Equal(1, m.NumFound());
        Assert.Equal(1, ron.GetInventoryCount("ChallengeStar"));
        Assert.Equal("FadeIn", seen);
        Assert.Equal(1, count);
    }

    [SkippableFact]
    public void Ch1_IntroThenRonPullsHimselfWithCarpeRetractum()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        Assert.Equal("GSTATE000", w.Level.CurrentGameState);
        int t = 0;
        var started = new System.Collections.Generic.List<string>();
        for (; t < 60 * 120; t++)
        {
            host.Step(host.Tick, null);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && !started.Contains(p)) started.Add(p);
            if (t > 120 && p == null) break;
        }
        _o.WriteLine($"scenes {string.Join(", ", started)} ended at {t / 60f:0.0} s");
        Assert.Contains("6010CH1INTRO", started);
        Assert.DoesNotContain("0612CH1INTROALT", started);
        var hc = Hp3Game.GetHeroController(w);
        var ron = hc?.Pawn as HPHeroPawn;
        Assert.NotNull(ron);
        _o.WriteLine($"player controls {ron.ObjectName} ({ron.GetType().Name}) at {ron.Location}, state {hc.GetStateName()}");
        Assert.IsType<Ron>(ron);

        foreach (var rt in w.Actors.OfType<RetractumTarget>().OrderBy(r => (r.Location - ron.Location).Size()).Take(8))
            _o.WriteLine($"target {rt.ObjectName} {rt.type} active {rt.bActive} proj {rt.bProjTarget} state {rt.GetStateName()} at {rt.Location} dist {(rt.Location - ron.Location).Size():0} landing {rt.LandingLocationTag} apex {rt.fApexHeight} inGS {rt.bInCurrentGameState}");
        var target = w.Actors.OfType<RetractumTarget>().Where(r => r.bActive && r.type == RetractumTarget.RetractumType.RT_Target && r.bInCurrentGameState)
                      .OrderBy(r => (r.Location - ron.Location).Size()).FirstOrDefault();
        Assert.NotNull(target);
        // Ron casts from where the intro left him (the first pit, its target across it).
        var start = ron.Location;
        Actor locked = null;
        bool sawPull = false, sawFall = false, sawCastSound = false, sawLine = false;
        float maxZ = start.Z;
        for (int k = 0; k < 60 * 10; k++)
        {
            var cam = hc.rCameraRot();
            var want = RotOf(target.Location - hc.vCameraStart());
            int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
            var input = new DeviceInput
            {
                aTurn = Math.Clamp(dy / 3000f, -1f, 1f),
                aLookUp = Math.Clamp(dp / 3000f, -1f, 1f),
                Buttons = k >= 20 && locked == null && k < 60 * 4 ? DeviceButtons.Fire : DeviceButtons.None,
            };
            host.Step(host.Tick, new[] { input });
            if (locked == null && hc.Cursor is SpellCursor sc && sc.aCurrentTarget != null) { locked = sc.aCurrentTarget; _o.WriteLine($"t{k} locked on {locked.ObjectName}"); }
            if (target.IsInState("StateTarget")) sawPull = true;
            // FB1126 T22: the cast sound and the lasso line (the fly emitter's LineExpression bound to the spell).
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Source is RetractumSpell && e.Asset.EndsWith("spell_carpe_cast", StringComparison.OrdinalIgnoreCase)) sawCastSound = true;
            foreach (var rs in w.Actors.OfType<RetractumSpell>())
                sawLine |= CheckRetractumRope(rs, target);
            if (ron.Physics == EPhysics.PHYS_Falling) sawFall = true;
            maxZ = Math.Max(maxZ, ron.Location.Z);
            if (k % 30 == 0) _o.WriteLine($"t{k} ron {ron.Location} phys {ron.Physics} state {ron.GetStateName()} ctrl {hc.GetStateName()} target {target.GetStateName()} constAcc {ron.ConstantAcceleration.Z:0} cursor {(hc.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName} {(hc.Cursor as SpellCursor)?.GetStateName()} tcol {target.bCollideActors}");
        }
        float moved = (ron.Location - start).Size2D();
        var landing = target.LandingActor ?? (Actor)target;
        float toTarget = (ron.Location - landing.Location).Size2D();
        _o.WriteLine($"end ron {ron.Location} phys {ron.Physics} moved {moved:0} to landing {landing.ObjectName} {toTarget:0} maxZ +{maxZ - start.Z:0}");
        foreach (var kv in HP.Game.HP3.Unported.Calls().Where(kv => kv.Key.Contains("Retractum"))) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.True(sawCastSound, "FB1126 T22: spell_carpe_cast played");
        Assert.True(sawLine, "FB1126 T22: the fly emitter draws the lasso line (LineForFX)");
        Assert.Same(target, locked);
        Assert.True(sawPull, "the target pulled Ron (StateTarget)");
        Assert.True(sawFall, "Ron flew (PHYS_Falling)");
        Assert.True(maxZ - start.Z > 40f, "Ron rose");
        Assert.True(toTarget < 200f, "Ron ended near the landing spot");
        Assert.True(ron.Location.Z > start.Z - 60f, "Ron landed across the pit, not in it");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        // FB1126 T22: standing on solid ground after the pull, Ron's falling animation does not stay on.
        for (int k = 0; k < 60 * 2; k++) host.Step(host.Tick, null);
        ron.Ue2DrawnBasePose(out var drawn, out var drawnFrame);
        _o.WriteLine($"2 s later: ron drawn {drawn}@{drawnFrame:0.00}; main {ron.AnimSequence}@{ron.AnimFrame:0.00}; ch1 {ron.Chan1Sequence}@{ron.Chan1Frame:0.00} a {ron.Chan1Alpha:0.00} phys {ron.Physics} state {ron.GetStateName()}");
        Assert.False(drawn.Text.StartsWith("CR", StringComparison.OrdinalIgnoreCase), "no retractum animation drawn on the ground: " + drawn);
    }

    [SkippableFact]
    public void Ch1_PlaysFromTheSecondBlockThroughTheFireCrabRooms()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var hc = Hp3Game.GetHeroController(w);
        var ron = Assert.IsType<Ron>(hc.Pawn);
        var target = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger28"));
        var block = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover98"));
        // Start on the landing after the first pulled block. Cast and climb using player input.
        Assert.True(Hp3Game.FancySetLocation(ron, new Vector(3456f, -250f, 367.5f)));
        Assert.Same(target, AimAndLock(host, hc, target));
        bool sawRope = false;
        for (int i = 0; i < 300; i++)
        {
            host.Step(host.Tick, null);
            if (ron.Wand?.LastCastedSpell is RetractumSpell spell) sawRope |= CheckRetractumRope(spell, target);
        }
        Assert.True(sawRope, "Carpe Retractum draws the rope to the block's trigger");
        Assert.Equal(1, block.KeyNum);
        Assert.InRange(block.Location.X, 3583f, 3585f);

        var pilot = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(3527f, -250f, 6f, jump: true),
            new Hp3Autopilot.Waypoint
            {
                At = new Vector(3617f, -250f, 0f), Radius = 8f,
                Name = "land on the pulled block",
                DoneWhen = () => ron.Base == block && ron.Physics == EPhysics.PHYS_Walking && !ron.IsMounting(),
            },
            Hp3Autopilot.P(3625f, -250f, 5f, jump: true),
            new Hp3Autopilot.Waypoint
            {
                At = new Vector(3732f, -250f, 0f), Radius = 10f,
                Name = "land above the pulled block",
                DoneWhen = () => ron.Location.X > 3680f && ron.Location.Z > 600f && ron.Physics == EPhysics.PHYS_Walking,
            },
        });
        bool stoodOnBlock = false;
        for (int i = 0; i < 600 && !pilot.Done; i++)
        {
            var input = new DeviceInput();
            pilot.Think(ref input);
            host.Step(host.Tick, new[] { input });
            stoodOnBlock |= ron.Base == block && ron.Physics == EPhysics.PHYS_Walking;
        }
        _o.WriteLine(string.Join("\n", pilot.Log));
        _o.WriteLine($"Ron ended at {ron.Location} ({ron.GetStateName()}, {ron.Physics})");
        Assert.True(stoodOnBlock);
        Assert.True(pilot.Done && ron.Location.Z > 600f, "Ron reached the ledge above the pulled block");

        var shield = Assert.IsType<ChallengeStar>(w.FindActor("ChallengeStar2"));
        var afterLedge = new Hp3Autopilot(w, new[]
        {
            new Hp3Autopilot.Waypoint { At = shield.Location, Radius = 10f, Name = "collect the shield above the ledge",
                DoneWhen = () => ron.GetInventoryCount("ChallengeStar") > 0 },
            Hp3Autopilot.P(3810f, -186f, 20f),
            Hp3Autopilot.P(3810f, -100f, 20f),
            Hp3Autopilot.P(3840f, 12f, 20f),
            Hp3Autopilot.P(3500f, 82f, 25f),
            Hp3Autopilot.P(3385f, 84f, 6f, jump: true),
            Hp3Autopilot.P(3157f, 84f, 25f),
            Hp3Autopilot.P(2970f, 135f, 22f),
            Hp3Autopilot.P(2970f, 270f, 22f),
            Hp3Autopilot.P(2821f, 460f, 25f),
            Hp3Autopilot.P(2800f, 539f, 7f),
            Hp3Autopilot.P(2680f, 542f, 8f),
        });
        for (int i = 0; i < 1500 && !afterLedge.Done; i++)
        {
            var input = new DeviceInput();
            afterLedge.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", afterLedge.Log));
        Assert.Equal(1, ron.GetInventoryCount("ChallengeStar"));
        Assert.True(afterLedge.Done && ron.Location.Z > 600f, $"Ron reached the next room after crossing the passage at {ron.Location}");
        Assert.Equal(1, Assert.IsAssignableFrom<Mover>(w.FindActor("Mover33")).KeyNum);

        var roomAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget11"));
        var roomLock = AimAndLock(host, hc, roomAnchor);
        _o.WriteLine($"room C: Ron {ron.Location}, camera {hc.vCameraStart()}, target {roomAnchor.Location}, distance {(roomAnchor.Location - ron.Location).Size():0}, possible {(hc.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName}, locked {roomLock?.ObjectName}, target collision {roomAnchor.bCollideActors}");
        Assert.Same(roomAnchor, roomLock);
        for (int i = 0; i < 360; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Ron after the room C pull: {ron.Location} ({ron.Physics})");
        Assert.True(ron.Location.X < 2200 && ron.Location.Z > 600f && ron.Physics == EPhysics.PHYS_Walking);

        var nearBeam = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger9"));
        var farBeam = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger20"));
        foreach (var beam in new[] { nearBeam, farBeam })
        {
            var beamLock = AimAndLock(host, hc, beam);
            _o.WriteLine($"room C beam: {beam.ObjectName} at {beam.Location}, locked {beamLock?.ObjectName}, requires {beam.vulnerableToClass?.Name}, possible {(hc.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName}");
            Assert.Same(beam, beamLock);
            for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        }
        Assert.Equal(1, Assert.IsAssignableFrom<Mover>(w.FindActor("Mover52")).KeyNum);
        Assert.Equal(1, Assert.IsAssignableFrom<Mover>(w.FindActor("Mover57")).KeyNum);
        var firstBeam = w.FindActor("Mover57");
        var secondBeam = w.FindActor("Mover52");
        var routeOverBeams = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(1845f, 770f, 7f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(1575f, 770f, 0f), Radius = 9f, Name = "land on the first beam", Until = () => ron.Base == firstBeam },
            Hp3Autopilot.P(1570f, 770f, 8f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(1300f, 770f, 0f), Radius = 9f, Name = "land on the second beam", Until = () => ron.Base == secondBeam },
            Hp3Autopilot.P(1279f, 770f, 5f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(1025f, 770f, 0f), Radius = 10f, Name = "land across the beams",
                Until = () => ron.Location.Z > 600f && ron.Physics == EPhysics.PHYS_Walking },
            new Hp3Autopilot.Waypoint { At = new Vector(945f, 719f, 0f), Radius = 9f, Name = "collect the shield across the beams",
                DoneWhen = () => ron.GetInventoryCount("ChallengeStar") == 2 },
        });
        for (int i = 0; i < 900 && !routeOverBeams.Done; i++)
        {
            var input = new DeviceInput();
            routeOverBeams.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", routeOverBeams.Log));
        Assert.True(routeOverBeams.Done, $"Ron reached the far side of the beams at {ron.Location} on {ron.Base?.ObjectName}");
        Assert.Equal(2, ron.GetInventoryCount("ChallengeStar"));

        var routeToImpDoor = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(1040f, 768f, 5f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(1300f, 768f, 0f), Radius = 9f, Name = "return to the second beam", Until = () => ron.Base == secondBeam },
            Hp3Autopilot.P(1320f, 782f, 5f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(1320f, 1040f, 0f), Radius = 10f, Name = "land at the imp room stairs",
                Until = () => ron.Physics == EPhysics.PHYS_Walking },
            Hp3Autopilot.P(1320f, 1500f, 12f, name: "approach the imp room door"),
            Hp3Autopilot.P(1320f, 1684f, 8f, name: "enter the imp room"),
        });
        for (int i = 0; i < 600 && KWCutScene.Playing(w) == null; i++)
        {
            var input = new DeviceInput();
            routeToImpDoor.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", routeToImpDoor.Log));
        var impScene = KWCutScene.Playing(w);
        Assert.NotNull(impScene);
        Assert.Equal("6030Ch1IntroGnome", impScene.ScriptFileName, ignoreCase: true);
        var imp = w.AllActors<Imp>("CRImpsA").Single();
        int healthBeforeIntro = ron.Health;
        WizardCracker thrownCracker = null;
        bool crackerExploded = false;
        for (int i = 0; i < 60 * 45 && impScene.bInCutScene; i++)
        {
            host.Step(host.Tick, null);
            if (imp.WCThrown is WizardCracker cracker && cracker.bReleased) thrownCracker ??= cracker;
            if (w.AllActors<ImpCrackerExplode>().Any()) crackerExploded = true;
        }
        Assert.False(impScene.bInCutScene, $"the imp introduction still has running threads: {string.Join(", ", impScene.CutControllers.Select(c => c.Pawn?.ObjectName.Text ?? "main"))}");
        Assert.NotNull(thrownCracker);
        Assert.True(thrownCracker.bDeleteMe, "the cracker is removed after the explosion");
        Assert.True(crackerExploded, "the cutscene spawned the explosion effect");
        Assert.Equal(healthBeforeIntro, ron.Health);
        var firstFight = w.AllActors<ImpCombatManager>("CRIMPAmanager").Single();
        Assert.True(firstFight.IsInState("StateActive"));
        Assert.Equal(1, firstFight.NumImpsToAttackThisWave);
        for (int i = 0; i < 150 && imp.WCThrown == thrownCracker; i++) host.Step(host.Tick, null);
        var battleCracker = imp.WCThrown;
        Assert.NotNull(battleCracker);
        Assert.NotSame(thrownCracker, battleCracker);

        var evade = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(1375f, 1905f, 8f) });
        for (int i = 0; i < 100 && !battleCracker.bOnGround && !battleCracker.bDeleteMe; i++)
        {
            var input = new DeviceInput();
            evade.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(battleCracker.bOnGround && !battleCracker.bDeleteMe,
            $"cracker {battleCracker.Location} {battleCracker.Physics}, hero {ron.Location}");
        _o.WriteLine($"battle cracker landed {battleCracker.Location} with Ron at {ron.Location} and imp at {imp.Location}");
        var collectCracker = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(battleCracker.Location.X, battleCracker.Location.Y, 5f) });
        for (int i = 0; i < 130 && !ron.IsInState("StateCarryItem"); i++)
        {
            var input = new DeviceInput();
            collectCracker.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.Same(battleCracker, ron.aHolding);
        var getInRange = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(1268f, 1990f, 9f) });
        for (int i = 0; i < 180 && !getInRange.Done; i++)
        {
            var input = new DeviceInput();
            getInRange.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(getInRange.Done, $"throw position: {ron.Location} {ron.GetStateName()}");
        var throwController = Hp3Game.GetHeroController(w);
        for (int i = 0; i < 45; i++)
        {
            var camera = throwController.rCameraRot();
            var yaw = (imp.Location - ron.Location).Rotation().Yaw;
            host.Step(host.Tick, new[] { new DeviceInput
            {
                aTurn = Math.Clamp((short)(yaw - camera.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)-camera.Pitch / 3000f, -1f, 1f),
            } });
        }
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Fire, Pressed = DeviceButtons.Fire } });
        for (int i = 0; i < 180 && !imp.bDeleteMe; i++) host.Step(host.Tick, null);
        Assert.True(imp.bDeleteMe, $"returned cracker at {battleCracker.Location}, removed {battleCracker.bDeleteMe}, imp {imp.Location}, camera {throwController.rCameraRot()}");
        Assert.False(firstFight.IsInState("StateActive"));
        var secondFight = w.AllActors<ImpCombatManager>("CRIMPAmanagerb").Single();
        var portrait = w.AllActors<KWBlockingVolume>("ImpPortrait").Single();
        var closedPortrait = (portrait.bCollideActors, portrait.bBlockActors, portrait.bBlockPlayers, portrait.bBlocksCamera);
        bool sawSecondIntro = false;
        for (int i = 0; i < 60 * 45; i++)
        {
            host.Step(host.Tick, null);
            var scene = KWCutScene.Playing(w);
            if (string.Equals(scene?.ScriptFileName, "6033Ch1GnomeGetsUp", StringComparison.OrdinalIgnoreCase)) sawSecondIntro = true;
            if (sawSecondIntro && scene == null && secondFight.IsInState("StateActive")) break;
        }
        Assert.True(sawSecondIntro, "defeating the first imp plays the second encounter intro");
        Assert.True(secondFight.IsInState("StateActive"));
        Assert.Equal(2, secondFight.NumImpsToAttackThisWave);
        Assert.NotEqual(closedPortrait, (portrait.bCollideActors, portrait.bBlockActors, portrait.bBlockPlayers, portrait.bBlocksCamera));
        var openingCrackers = w.AllActors<Imp>("CRImpsAb").ToArray();
        var sidestep = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(1350f, 1990f, 8f) });
        for (int i = 0; i < 110 && !openingCrackers.Any(c => c.WCThrown is { bOnGround: true, bDeleteMe: false }); i++)
        {
            var input = new DeviceInput();
            if (i > 28) sidestep.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        var upperCracker = openingCrackers.Select(c => c.WCThrown).First(c => c is { bOnGround: true, bDeleteMe: false });
        Assert.True(upperCracker.Location.X < 1500f, $"cracker passed the open portrait from the upper ledge at {upperCracker.Location}");
        _o.WriteLine($"upper encounter cracker {upperCracker.Location}, Ron {ron.Location}");
        var collectUpperCracker = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(upperCracker.Location.X, upperCracker.Location.Y, 5f) });
        for (int i = 0; i < 145 && !ron.IsInState("StateCarryItem"); i++)
        {
            var input = new DeviceInput();
            collectUpperCracker.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.NotNull(ron.aHolding);
        var upperReturn = Assert.IsType<WizardCracker>(ron.aHolding);
        var upperThrowPosition = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(1465f, 1890f, 10f) });
        for (int i = 0; i < 190 && !upperThrowPosition.Done; i++)
        {
            var input = new DeviceInput();
            upperThrowPosition.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(upperThrowPosition.Done, $"upper throw position: {ron.Location} {ron.GetStateName()}");
        var upperTarget = (openingCrackers[0].Location + openingCrackers[1].Location) * 0.5f;
        throwController = Hp3Game.GetHeroController(w);
        for (int i = 0; i < 45; i++)
        {
            var camera = throwController.rCameraRot();
            var yaw = (upperTarget - new Vector(0f, 35f, 0f) - ron.Location).Rotation().Yaw;
            host.Step(host.Tick, new[] { new DeviceInput
            {
                aTurn = Math.Clamp((short)(yaw - camera.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(4300 - camera.Pitch) / 3000f, -1f, 1f),
            } });
        }
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Fire, Pressed = DeviceButtons.Fire } });
        for (int i = 0; i < 180 && !upperReturn.bDeleteMe; i++) host.Step(host.Tick, null);
        for (int i = 0; i < 3; i++) host.Step(host.Tick, null);
        Assert.True(openingCrackers.All(enemy => enemy.bDeleteMe),
            $"upper return {upperReturn.Location}, target {upperTarget}, radius {upperReturn.fDamageRadius}, Ron {ron.Location}, camera {throwController.rCameraRot()}, released {upperReturn.bReleased}, removed {upperReturn.bDeleteMe}");
        Assert.False(secondFight.IsInState("StateActive"));
        bool sawTrapdoorScene = false;
        for (int i = 0; i < 60 * 45; i++)
        {
            host.Step(host.Tick, null);
            var scene = KWCutScene.Playing(w);
            if (string.Equals(scene?.ScriptFileName, "6035Ch1HoleQC", StringComparison.OrdinalIgnoreCase)) sawTrapdoorScene = true;
            if (sawTrapdoorScene && scene == null) break;
        }
        Assert.True(sawTrapdoorScene, "the second fight opens the way to the pixie tower");
        var towerPad = w.AllActors<SpongifyPad>("GnomeSponge").Single();
        var towerHatch = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover23"));
        Assert.NotEqual(0, towerHatch.KeyNum);
        Assert.Equal(typeof(SpongifySpell), towerPad.vulnerableToClass);
        var towerStaging = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(1313f, 1990f, 10f),
        });
        for (int i = 0; i < 180 && !towerStaging.Done; i++)
        {
            var input = new DeviceInput();
            towerStaging.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(towerStaging.Done);
        Assert.Same(towerPad, AimAndLock(host, throwController, towerPad));
        for (int i = 0; i < 120 && !towerPad.IsEnabled(); i++) host.Step(host.Tick, null);
        Assert.True(towerPad.IsEnabled());
        var crossPad = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(1313f, 1990f, 10f, jump: true),
            Hp3Autopilot.P(towerPad.Location.X, towerPad.Location.Y, 5f),
        });
        for (int i = 0; i < 360 && KWCutScene.Playing(w) == null; i++)
        {
            var input = new DeviceInput();
            crossPad.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        var towerIntro = KWCutScene.Playing(w);
        Assert.Equal("6040Ch1PixiesQC", towerIntro?.ScriptFileName, ignoreCase: true);
        for (int i = 0; i < 60 * 35 && towerIntro.bInCutScene; i++) host.Step(host.Tick, null);
        Assert.False(towerIntro.bInCutScene);
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        void ClearPixies(Name group, int count, int followUpDelay = 160)
        {
            var pixies = w.AllActors<Poxie>(group).ToArray();
            Assert.Equal(count, pixies.Length);
            for (int attempt = 0; attempt < 9 && pixies.Any(p => !p.bDeleteMe); attempt++)
            {
                var pixieTarget = pixies.Where(p => !p.bDeleteMe && !p.IsDead() && p.vulnerableToClass != null)
                    .OrderBy(p => (p.Location - ron.Location).Size()).FirstOrDefault();
                if (pixieTarget != null)
                {
                    var locked = AimAndLock(host, throwController, pixieTarget);
                    _o.WriteLine($"{group}: aimed at {pixieTarget.ObjectName} from {ron.Location}, locked {locked?.ObjectName}, target at {pixieTarget.Location}, Ron's health {ron.Health}");
                }
                for (int i = 0; i < followUpDelay; i++) host.Step(host.Tick, null);
            }
            Assert.All(pixies, pixie => Assert.True(pixie.bDeleteMe,
                $"{pixie.ObjectName} is at {pixie.Location} in {pixie.GetStateName()}"));
        }
        ClearPixies("poxiegroup1", 3);
        ClearPixies("poxiegroup2", 3);
        bool sawVictory = false;
        var towerDoor = w.AllActors<Mover>("poxdoor").Single();
        for (int i = 0; i < 60 * 35; i++)
        {
            var scene = KWCutScene.Playing(w);
            if (string.Equals(scene?.ScriptFileName, "6045Ch1BeatPixiesQC", StringComparison.OrdinalIgnoreCase)) sawVictory = true;
            if (sawVictory && scene == null && towerDoor.KeyNum != 0) break;
            host.Step(host.Tick, null);
        }
        Assert.True(sawVictory);
        Assert.NotEqual(0, towerDoor.KeyNum);
        var thirdShield = w.AllActors<ChallengeStar>("CRS03").Single();
        var shieldApproach = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(1313f, 2450f, 12f),
            Hp3Autopilot.P(1313f, 2740f, 12f),
            Hp3Autopilot.P(thirdShield.Location.X, thirdShield.Location.Y, 8f),
        });
        for (int i = 0; i < 420 && !shieldApproach.Done; i++)
        {
            var input = new DeviceInput();
            shieldApproach.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(shieldApproach.Done);
        var knights = w.AllActors<KnightSpawner>()
            .Where(a => a.NoMoreLivesEvent == "challstarcounter" || a.HitBySpellEvent == "challstarcounter").ToArray();
        _o.WriteLine($"tower shield knights {string.Join(", ", knights.Select(k => $"{k.ObjectName} lives {k.Lives}"))}");
        foreach (var knight in knights)
        {
            Assert.Same(knight, AimAndLock(host, throwController, knight));
            for (int i = 0; i < 110; i++) host.Step(host.Tick, null);
        }
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        var towerExit = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(1313f, 3280f, 12f),
            Hp3Autopilot.P(1313f, 3740f, 12f),
            Hp3Autopilot.P(1095f, 3774f, 12f),
        });
        for (int i = 0; i < 900 && KWCutScene.Playing(w) == null && !towerExit.Done; i++)
        {
            var input = new DeviceInput();
            towerExit.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", towerExit.Log));
        _o.WriteLine($"tower exit at {ron.Location} {ron.Physics}, stars {ron.GetInventoryCount("ChallengeStar")}");
        Assert.Equal("6050Ch1PlatformsQC", KWCutScene.Playing(w)?.ScriptFileName, ignoreCase: true);
        Assert.True(thirdShield.bDeleteMe);
        Assert.Equal(3, ron.GetInventoryCount("ChallengeStar"));
        for (int i = 0; i < 60 * 25 && KWCutScene.Playing(w) != null; i++) host.Step(host.Tick, null);

        RetractumTarget PullToRope(string anchorName, float distance = 25f, float speed = 28f)
        {
            var anchor = Assert.IsType<RetractumTarget>(w.FindActor(anchorName));
            var locked = AimAndLock(host, throwController, anchor);
            _o.WriteLine($"Platform {anchor.ObjectName}: locked {locked?.ObjectName} from {ron.Location}");
            Assert.Same(anchor, locked);
            for (int i = 0; i < 240 && (!anchor.bReachedDest || (ron.Location - anchor.Location).Size2D() > distance || ron.Velocity.Size2D() > speed); i++)
                host.Step(host.Tick, null);
            Assert.True(anchor.bReachedDest, $"Ron grabbed {anchor.ObjectName} at {ron.Location}");
            Assert.InRange(ron.Velocity.Size2D(), 0f, speed);
            return anchor;
        }

        void PullAndDrop(string anchorName)
        {
            var anchor = PullToRope(anchorName);
            host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
            for (int i = 0; i < 150 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
            _o.WriteLine($"Platform {anchor.ObjectName}: landed {ron.Location} {ron.Physics} on {ron.Base?.ObjectName}");
            Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
            Assert.InRange((ron.Location - anchor.Location).Size2D(), 0f, 55f);
        }
        PullAndDrop("RetractumTarget5");
        PullAndDrop("RetractumTarget6");
        var midRope = PullToRope("RetractumTarget1", 55f, 50f);
        _o.WriteLine($"Mid-air anchor: Ron {ron.Location} {ron.GetStateName()}, rope slow drop {midRope.bAllowSlowDrop}, velocity {ron.Velocity}");
        var farRope = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget14"));
        for (int i = 0; i < 20; i++)
        {
            var camera = throwController.rCameraRot();
            var aim = (farRope.Location - throwController.vCameraStart()).Rotation();
            host.Step(host.Tick, new[] { new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - camera.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - camera.Pitch) / 3000f, -1f, 1f),
            } });
        }
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 80 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        Assert.Same(w.FindActor("Mover7"), ron.Base);
        PullAndDrop("RetractumTarget14");
        var shutterControl = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger16"));
        var shutterLock = AimAndLock(host, throwController, shutterControl);
        _o.WriteLine($"Room G shutter at {shutterControl.Location}: locked {shutterLock?.ObjectName} from {ron.Location} with camera at {throwController.vCameraStart()}, potential {(throwController.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName}");
        Assert.Same(shutterControl, shutterLock);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, Assert.IsAssignableFrom<Mover>(w.FindActor("Mover13")).KeyNum);
        PullAndDrop("RetractumTarget31");
        var fourthShield = w.AllActors<ChallengeStar>("CRS04").Single();
        var shieldLanding = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-1408f, 4370f, 8f),
            new Hp3Autopilot.Waypoint { At = fourthShield.Location, Radius = 9f, Name = "take the fourth shield", DoneWhen = () => fourthShield.bDeleteMe },
        });
        for (int i = 0; i < 250 && !fourthShield.bDeleteMe; i++)
        {
            var input = new DeviceInput();
            shieldLanding.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", shieldLanding.Log));
        Assert.True(fourthShield.bDeleteMe, $"fourth shield at {fourthShield.Location}, Ron at {ron.Location} on {ron.Base}");
        Assert.Equal(4, ron.GetInventoryCount("ChallengeStar"));
        var returnToShutter = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(-1408f, 4317f, 12f) });
        for (int i = 0; i < 180 && !returnToShutter.Done; i++)
        {
            var input = new DeviceInput();
            returnToShutter.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(returnToShutter.Done, $"Ron returned to the shutter at {ron.Location}");
        var exitAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget36"));
        var exitLock = AimAndLock(host, throwController, exitAnchor);
        _o.WriteLine($"Room G exit {exitLock?.ObjectName} from {ron.Location}, potential {(throwController.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName}");
        Assert.Same(exitAnchor, exitLock);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Room G exit landing {ron.Location} on {ron.Base}");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.True(ron.Location.X < -1700f && ron.Location.Z > 1100f, "Ron landed at the corridor to Room H");
        var roomH = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-1835f, 3890f, 12f),
            Hp3Autopilot.P(-1940f, 3850f, 12f),
            Hp3Autopilot.P(-1940f, 3400f, 12f),
            Hp3Autopilot.P(-2170f, 3390f, 12f),
            Hp3Autopilot.P(-2370f, 3390f, 12f),
        });
        for (int i = 0; i < 600 && !roomH.Done; i++)
        {
            var input = new DeviceInput();
            roomH.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", roomH.Log));
        Assert.True(roomH.Done, $"Room H approach at {ron.Location} on {ron.Base}");
        var bridgeControl = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger7"));
        var bridgeLock = AimAndLock(host, throwController, bridgeControl);
        _o.WriteLine($"Room H bridge lock {bridgeLock?.ObjectName} from {ron.Location}, camera {throwController.vCameraStart()}, potential {(throwController.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName}");
        Assert.Same(bridgeControl, bridgeLock);
        for (int i = 0; i < 160; i++) host.Step(host.Tick, null);
        var bridge = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover38"));
        Assert.NotEqual(0, bridge.KeyNum);
        var firstCrossing = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-2430f, 3390f, 9f),
            Hp3Autopilot.P(-2820f, 3390f, 12f),
            Hp3Autopilot.P(-3020f, 3400f, 12f),
        });
        for (int i = 0; i < 360 && !firstCrossing.Done; i++)
        {
            var input = new DeviceInput();
            firstCrossing.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", firstCrossing.Log));
        Assert.True(firstCrossing.Done, $"Bridge {bridge.Location} with Ron at {ron.Location} on {ron.Base}");
        var secondBridgeControl = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger14"));
        var secondBridgeLock = AimAndLock(host, throwController, secondBridgeControl);
        _o.WriteLine($"Room H second bridge lock {secondBridgeLock?.ObjectName} from {ron.Location}");
        Assert.Same(secondBridgeControl, secondBridgeLock);
        for (int i = 0; i < 160; i++) host.Step(host.Tick, null);
        var bendBridge = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover62"));
        Assert.NotEqual(0, bendBridge.KeyNum);
        var crabApproach = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-3080f, 3405f, 10f),
            Hp3Autopilot.P(-3080f, 3800f, 12f),
            Hp3Autopilot.P(-3070f, 4050f, 12f),
            Hp3Autopilot.P(-3070f, 4475f, 12f),
            Hp3Autopilot.P(-3150f, 4475f, 10f),
        });
        for (int i = 0; i < 500 && KWCutScene.Playing(w) == null && !crabApproach.Done; i++)
        {
            var input = new DeviceInput();
            crabApproach.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", crabApproach.Log));
        _o.WriteLine($"Fire crab approach: Ron {ron.Location} on {ron.Base} {ron.GetStateName()} {ron.Physics}, bridge at {bendBridge.Location}");
        Assert.True(crabApproach.Done);
        var crabLock = Assert.IsType<AlohomoraTrigger>(w.FindActor("AlohomoraTrigger1"));
        var lockOnGate = AimAndLock(host, throwController, crabLock);
        _o.WriteLine($"Fire crab gate target {lockOnGate?.ObjectName} from {ron.Location}, camera {throwController.vCameraStart()}, potential {(throwController.Cursor as SpellCursor)?.aPossibleTarget?.ObjectName}");
        Assert.Same(crabLock, lockOnGate);
        var nextToGate = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-3270f, 4475f, 12f),
            Hp3Autopilot.P(-3270f, 4553f, 10f),
        });
        for (int i = 0; i < 360 && KWCutScene.Playing(w) == null; i++)
        {
            var input = new DeviceInput();
            if (i > 120) nextToGate.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        var crabIntro = KWCutScene.Playing(w);
        Assert.Equal("6060Ch1IntroCrab", crabIntro?.ScriptFileName, ignoreCase: true);
        var firstCrab = w.AllActors<firecrab>("firecrab1").Single();
        bool sawDemoShot = false;
        for (int i = 0; i < 60 * 45 && crabIntro.bInCutScene; i++)
        {
            host.Step(host.Tick, null);
            sawDemoShot |= w.AllActors<FireCrabSpell>().Any(shot => shot.spellCaster == firstCrab && shot.Damage == 0);
        }
        Assert.True(sawDemoShot, "the crab fires the tutorial's harmless shot");
        Assert.False(crabIntro.bInCutScene);
        _o.WriteLine($"Crab room after intro: Ron {ron.Location} {ron.Rotation}, crab {firstCrab.Location}, state {firstCrab.GetStateName()} controller {firstCrab.Controller?.GetStateName()}");
        var crabAimPosition = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(-3465f, 4455f, 9f) });
        for (int i = 0; i < 120 && !crabAimPosition.Done; i++)
        {
            var input = new DeviceInput();
            crabAimPosition.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(crabAimPosition.Done);
        var firstCrabLock = AimAndLock(host, throwController, firstCrab);
        Assert.Same(firstCrab, firstCrabLock);
        for (int i = 0; i < 90 && !firstCrab.IsOnBack(); i++) host.Step(host.Tick, null);
        Assert.True(firstCrab.IsOnBack(), $"the crab flips at {firstCrab.Location}");
        for (int cast = 0; cast < 8 && !firstCrab.bDeleteMe && KWCutScene.Playing(w) == null; cast++)
        {
            for (int i = 0; i < 36; i++) host.Step(host.Tick, null);
            if (firstCrab.bDeleteMe || KWCutScene.Playing(w) != null) break;
            var locked = AimAndLock(host, throwController, firstCrab);
            _o.WriteLine($"Crab push {cast}: {firstCrab.Location} {firstCrab.Physics}, lock {locked?.ObjectName}, Ron {ron.Location}");
        }
        for (int i = 0; i < 160 && KWCutScene.Playing(w) == null; i++) host.Step(host.Tick, null);
        _o.WriteLine($"After pushing: the crab is at {firstCrab.Location} {firstCrab.Physics}, removed {firstCrab.bDeleteMe}, last scene {KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName}");
        Assert.True(firstCrab.bDeleteMe);
        Assert.Equal("6065Ch1BeatCrabQC", KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName, ignoreCase: true);
        for (int i = 0; i < 60 * 25 && KWCutScene.Playing(w) != null; i++) host.Step(host.Tick, null);
        var pitHall = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-3504f, 4500f, 10f),
            Hp3Autopilot.P(-3504f, 4900f, 10f),
            Hp3Autopilot.P(-3504f, 5200f, 10f),
        });
        for (int i = 0; i < 540 && !pitHall.Done; i++)
        {
            var input = new DeviceInput();
            pitHall.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", pitHall.Log));
        Assert.True(pitHall.Done, $"Ron reached the second crab pen at {ron.Location} on {ron.Base}");
        var pitCounter = w.AllActors<HP.Game.HP3.GamePlay.Counter>("firecrabcounter").Single();
        var pitCrabs = new Name[] { "firecrab3", "firecrab2" }.Select(tag => w.AllActors<firecrab>(tag).Single()).ToArray();
        foreach (var crab in pitCrabs)
        {
            int beforePushes = pitCounter.NumToCount;
            for (int cast = 0; cast < 10 && pitCounter.NumToCount == beforePushes; cast++)
            {
                var towardPit = new Vector(-3504f - crab.Location.X, 6225f - crab.Location.Y, 0f).SafeNormal();
                var stance = crab.Location - towardPit * 165f;
                var align = new Hp3Autopilot(w, new[]
                {
                    Hp3Autopilot.P(Math.Clamp(stance.X, -3690f, -3325f), Math.Clamp(stance.Y, 5270f, 6000f), 14f),
                });
                for (int i = 0; i < 140 && !align.Done && pitCounter.NumToCount == beforePushes; i++)
                {
                    var input = new DeviceInput();
                    align.Think(ref input);
                    host.Step(host.Tick, new[] { input });
                }
                if (pitCounter.NumToCount != beforePushes) break;
                var locked = AimAndLock(host, throwController, crab);
                _o.WriteLine($"Pen {crab.Tag} push {cast}: {crab.Location} locked {locked?.ObjectName} from {ron.Location}, health {ron.Health}");
                for (int i = 0; i < 35 && pitCounter.NumToCount == beforePushes; i++) host.Step(host.Tick, null);
            }
            Assert.Equal(beforePushes - 1, pitCounter.NumToCount);
        }
        Assert.Equal(0, pitCounter.NumToCount);
        for (int i = 0; i < 180 && pitCrabs.Any(crab => !crab.bDeleteMe); i++) host.Step(host.Tick, null);
        Assert.All(pitCrabs, crab => Assert.True(crab.bDeleteMe, $"{crab.Tag} was cleaned up after both pit switches"));
        Assert.True(ron.Health > 0);
        var pitExitGates = w.AllActors<Mover>("firecrabportExit").ToArray();
        Assert.Equal(2, pitExitGates.Length);
        for (int i = 0; i < 180 && pitExitGates.Any(gate => gate.KeyNum == 0); i++) host.Step(host.Tick, null);
        Assert.All(pitExitGates, gate => Assert.NotEqual(0, gate.KeyNum));
        var dungeonApproach = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-3504f, 5904f, 14f),
            Hp3Autopilot.P(-3190f, 5904f, 12f),
            Hp3Autopilot.P(-2910f, 5904f, 12f),
        });
        for (int i = 0; i < 450 && !dungeonApproach.Done; i++)
        {
            var input = new DeviceInput();
            dungeonApproach.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", dungeonApproach.Log));
        Assert.True(dungeonApproach.Done, $"Ron left the crab pit for the dungeon at {ron.Location} on {ron.Base}");
        var dungeonLedge = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-2818f, 5910f, 12f),
            Hp3Autopilot.P(-2818f, 6025f, 10f),
        });
        for (int i = 0; i < 250 && !dungeonLedge.Done; i++)
        {
            var input = new DeviceInput();
            dungeonLedge.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", dungeonLedge.Log));
        Assert.True(dungeonLedge.Done, $"Ron reached the dungeon ledge at {ron.Location} on {ron.Base}");
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        PullAndDrop("RetractumTarget9");
        var dungeonPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover50"));
        Assert.Same(dungeonPlatform, ron.Base);
        for (int i = 0; i < 720 && ron.Location.X < -2360f && ron.Base == dungeonPlatform; i++)
            host.Step(host.Tick, null);
        Assert.True(ron.Location.X >= -2360f && ron.Base == dungeonPlatform,
            $"Ron rode the dungeon platform to {ron.Location} on {ron.Base}; platform {dungeonPlatform.Location}, key {dungeonPlatform.KeyNum}");
        var dungeonCrossing = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-2340f, 6452f, 24f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-2340f, 6618f, 0f), Radius = 12f, Name = "land beyond the first dungeon platform",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Base != dungeonPlatform },
        });
        for (int i = 0; i < 180 && !dungeonCrossing.Done; i++)
        {
            var input = new DeviceInput();
            dungeonCrossing.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", dungeonCrossing.Log));
        Assert.True(dungeonCrossing.Done, $"Ron landed beyond the dungeon platform at {ron.Location} on {ron.Base}");
        ClearPixies("dunpox", 2, 45);
        Assert.True(ron.Health > 0, $"Ron survived the dungeon pixies with {ron.Health} health in {ron.GetStateName()}");
        var dungeonBlockSwitch = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger2"));
        var dungeonSwitchApproach = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(-2205f, 6655f, 14f) });
        for (int i = 0; i < 150 && !dungeonSwitchApproach.Done; i++)
        {
            var input = new DeviceInput();
            dungeonSwitchApproach.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", dungeonSwitchApproach.Log));
        Assert.True(dungeonSwitchApproach.Done, $"Ron approached the dungeon switch at {ron.Location} on {ron.Base}");
        var dungeonBlockLock = AimAndLock(host, throwController, dungeonBlockSwitch);
        Assert.Same(dungeonBlockSwitch, dungeonBlockLock);
        for (int i = 0; i < 160; i++) host.Step(host.Tick, null);
        var dungeonBlock = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover122"));
        Assert.NotEqual(0, dungeonBlock.KeyNum);
        var dungeonBlockCrossing = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(-2205f, 6706f, 10f),
            Hp3Autopilot.P(-2160f, 6730f, 12f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-1950f, 6735f, 0f), Radius = 10f, Name = "land on the pulled dungeon block",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Base == dungeonBlock },
            Hp3Autopilot.P(-1840f, 6735f, 12f),
        });
        for (int i = 0; i < 260 && !dungeonBlockCrossing.Done; i++)
        {
            var input = new DeviceInput();
            dungeonBlockCrossing.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        _o.WriteLine(string.Join("\n", dungeonBlockCrossing.Log));
        Assert.True(dungeonBlockCrossing.Done, $"Ron crossed the dungeon block at {ron.Location} on {ron.Base}");
        void FollowDungeonRoute(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var route = new Hp3Autopilot(w, waypoints);
            for (int i = 0; i < ticks && !route.Done; i++)
            {
                var input = new DeviceInput();
                route.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            _o.WriteLine(string.Join("\n", route.Log));
            Assert.True(route.Done, $"Ron should {goal} from {ron.Location} on {ron.Base} with {ron.Health} health");
        }

        FollowDungeonRoute(250, "approach the second moving platform",
            Hp3Autopilot.P(-1660f, 6670f, 12f),
            Hp3Autopilot.P(-1550f, 6628f, 12f));
        var secondPlatformAnchor = PullToRope("RetractumTarget22");
        var secondPlatform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover37"));
        for (int i = 0; i < 600 && (secondPlatform.Location - ron.Location).Size2D() > 25f; i++)
            host.Step(host.Tick, null);
        Assert.InRange((secondPlatform.Location - ron.Location).Size2D(), 0f, 25f);
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        Assert.True(ron.Base == secondPlatform, $"Ron dropped from {secondPlatformAnchor.ObjectName} and landed at {ron.Location} on {ron.Base}");
        for (int i = 0; i < 600 && ron.Base == secondPlatform && secondPlatform.Location.X > -2042f; i++)
            host.Step(host.Tick, null);
        Assert.Same(secondPlatform, ron.Base);
        var fifthShield = w.AllActors<ChallengeStar>("CRS05").Single();
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 120 && ron.Physics != EPhysics.PHYS_Walking; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Jump for shield {fifthShield.Location}: Ron {ron.Location} on {ron.Base}");
        Assert.True(fifthShield.bDeleteMe);
        Assert.Equal(5, ron.GetInventoryCount("ChallengeStar"));
        var secondDungeonBlock = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger1"));
        Assert.Same(secondDungeonBlock, AimAndLock(host, throwController, secondDungeonBlock));
        var pulledSecondDungeonBlock = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover24"));
        for (int i = 0; i < 160 && pulledSecondDungeonBlock.KeyNum == 0; i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, pulledSecondDungeonBlock.KeyNum);
        for (int i = 0; i < 600 && ron.Base == secondPlatform && secondPlatform.Location.X < -1570f; i++)
            host.Step(host.Tick, null);
        Assert.Same(secondPlatform, ron.Base);
        var dungeonExitAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget10"));
        var dungeonExitLock = AimAndLock(host, throwController, dungeonExitAnchor);
        _o.WriteLine($"Dungeon exit anchor {dungeonExitAnchor.Location} {dungeonExitAnchor.type} active {dungeonExitAnchor.bActive} from {ron.Location}: locked {dungeonExitLock?.ObjectName}");
        Assert.Same(dungeonExitAnchor, dungeonExitLock);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.InRange((ron.Location - dungeonExitAnchor.Location).Size2D(), 0f, 115f);

        var dungeonSaveBook = Assert.IsType<SaveBook>(w.FindActor("SaveBook2"));
        FollowDungeonRoute(480, "reach the dungeon save book",
            Hp3Autopilot.P(-1565f, 5344f, 16f),
            Hp3Autopilot.P(-1640f, 5344f, 12f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-1848f, 5344f, 0), Radius = 10f, Name = "land on the second dungeon block",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Base == pulledSecondDungeonBlock },
            Hp3Autopilot.P(dungeonSaveBook.Location.X, dungeonSaveBook.Location.Y, 15f));
        for (int i = 0; i < 90; i++) host.Step(host.Tick, null);
        Assert.Equal(dungeonSaveBook.ObjectName.Text, Hp3Game.TakeSaveRequest(w));
        var dungeonCrabGateSwitch = Assert.IsType<AlohomoraTrigger>(w.FindActor("AlohomoraTrigger3"));
        Assert.Same(dungeonCrabGateSwitch, AimAndLock(host, throwController, dungeonCrabGateSwitch));
        for (int i = 0; i < 150; i++) host.Step(host.Tick, null);
        FollowDungeonRoute(260, "enter the dungeon crab room",
            Hp3Autopilot.P(-2150f, 5392f, 15f),
            Hp3Autopilot.P(-2300f, 5392f, 15f),
            Hp3Autopilot.P(-2470f, 5392f, 15f));
        Assert.True(ron.Health > 0);

        var dungeonCrabCounter = w.AllActors<HP.Game.HP3.GamePlay.Counter>("FCDcounterA").Single();
        var dungeonCrabs = new Name[] { "CVAct1", "CVAct2" }.Select(tag => w.AllActors<firecrab>(tag).Single()).ToArray();
        foreach (var crab in dungeonCrabs)
        {
            int beforePushes = dungeonCrabCounter.NumToCount;
            for (int cast = 0; cast < 8 && dungeonCrabCounter.NumToCount == beforePushes; cast++)
            {
                if (crab.Location.Z < 690f)
                {
                    for (int i = 0; i < 200 && dungeonCrabCounter.NumToCount == beforePushes; i++) host.Step(host.Tick, null);
                    break;
                }
                var locked = AimAndLock(host, throwController, crab);
                _o.WriteLine($"Dungeon crab {crab.Tag} push {cast}: {crab.Location} locked {locked?.ObjectName} from {ron.Location}, health {ron.Health}");
                for (int i = 0; i < 40 && dungeonCrabCounter.NumToCount == beforePushes; i++) host.Step(host.Tick, null);
            }
            Assert.Equal(beforePushes - 1, dungeonCrabCounter.NumToCount);
        }
        Assert.Equal(0, dungeonCrabCounter.NumToCount);
        Assert.True(ron.Health > 0);
        for (int i = 0; i < 180 && dungeonCrabs.Any(crab => !crab.bDeleteMe); i++)
            host.Step(host.Tick, null);
        Assert.All(dungeonCrabs, crab => Assert.True(crab.bDeleteMe));
        var dungeonStairs = new[] { ("SpellTrigger6", "Mover34"), ("SpellTrigger18", "Mover73"), ("SpellTrigger10", "Mover17") };
        foreach (var (switchName, stepName) in dungeonStairs)
        {
            var stairSwitch = Assert.IsType<SpellTrigger>(w.FindActor(switchName));
            var stairLock = AimAndLock(host, throwController, stairSwitch);
            _o.WriteLine($"Stair switch {stairSwitch.ObjectName} active {stairSwitch.bInitiallyActive}/{stairSwitch.bProjTarget} from {ron.Location}: locked {stairLock?.ObjectName}");
            Assert.Same(stairSwitch, stairLock);
            var step = Assert.IsAssignableFrom<Mover>(w.FindActor(stepName));
            for (int i = 0; i < 160 && step.KeyNum == 0; i++) host.Step(host.Tick, null);
            Assert.NotEqual(0, step.KeyNum);
            _o.WriteLine($"Stair step {stepName} ends at {step.BasePos + step.KeyPos[1]}");
        }
        foreach (var (anchorName, platformName) in new[] { ("RetractumTarget13", "StaticMeshActor1353"), ("RetractumTarget23", "StaticMeshActor379") })
        {
            var anchor = Assert.IsType<RetractumTarget>(w.FindActor(anchorName));
            _o.WriteLine($"Stair anchor {anchorName}: {anchor.type}, active {anchor.bActive} at {anchor.Location}");
            PullAndDrop(anchorName);
            Assert.Same(w.FindActor(platformName), ron.Base);
        }
        var firstStep = w.FindActor("Mover34");
        var secondStep = w.FindActor("Mover73");
        var thirdStep = w.FindActor("Mover17");
        FollowDungeonRoute(420, "climb the three dungeon steps",
            Hp3Autopilot.P(-2738f, 5027f, 12f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-2700f, 4930f, 0), Radius = 15f, Name = "stand on the first step",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Base == firstStep },
            Hp3Autopilot.P(-2704f, 4927f, 14f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-2570f, 4920f, 0), Radius = 12f, Name = "stand on the second step",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Base == secondStep },
            Hp3Autopilot.P(-2584f, 4912f, 13f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-2492f, 4903f, 0), Radius = 12f, Name = "stand on the third step",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Base == thirdStep });
        FollowDungeonRoute(300, "reach the upper dungeon corridor",
            Hp3Autopilot.P(-2496f, 4857f, 14f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(-2496f, 4730f, 0), Radius = 20f, Name = "take the upper dungeon corridor",
                Until = () => ron.Physics == EPhysics.PHYS_Walking && ron.Location.Z > 1170f });
        var dungeonPortcullis = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover77"));
        var portcullisSwitch = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger3"));
        Assert.Same(portcullisSwitch, AimAndLock(host, throwController, portcullisSwitch));
        for (int i = 0; i < 240 && dungeonPortcullis.KeyNum == 0; i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, dungeonPortcullis.KeyNum);
        var statueGate = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover120"));
        var statue = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover55"));
        for (int i = 0; i < 1200 && (statue.KeyNum == 0 || KWCutScene.Playing(w) != null); i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, statueGate.KeyNum);
        Assert.NotEqual(0, statue.KeyNum);
        Assert.Null(KWCutScene.Playing(w));
        var statueAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget29"));
        var statueLock = AimAndLock(host, throwController, statueAnchor);
        _o.WriteLine($"Statue anchor {statueAnchor.type} active {statueAnchor.bActive} at {statueAnchor.Location}: locked {statueLock?.ObjectName} from {ron.Location} camera {throwController.vCameraStart()}");
        Assert.Same(statueAnchor, statueLock);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        Assert.InRange(ron.Location.X, -2295f, -2180f);
        FollowDungeonRoute(420, "reach the route out of the dungeon",
            Hp3Autopilot.P(-2260f, 5250f, 12f),
            Hp3Autopilot.P(-2150f, 5248f, 14f),
            Hp3Autopilot.P(-1880f, 5248f, 15f),
            new Hp3Autopilot.Waypoint { At = new Vector(-1785f, 5246f, 0), Radius = 10f, Name = "touch the challenge exit",
                DoneWhen = () => Hp3Game.PendingTravel(w) != null });
        Assert.StartsWith("HP3_Ch1CarpeRetractumB", Hp3Game.PendingTravel(w), StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Ch1B_CollectsFirstTwoShieldsByInput()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host);
        RunIntro(w, host);
        var controller = Hp3Game.GetHeroController(w);
        var ron = Assert.IsType<Ron>(controller.Pawn);
        void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var route = new Hp3Autopilot(w, waypoints);
            for (int i = 0; i < ticks && !route.Done; i++)
            {
                var input = new DeviceInput();
                route.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            _o.WriteLine(string.Join("\n", route.Log));
            Assert.True(route.Done, $"Ron should {goal} from {ron.Location} on {ron.Base} with {ron.Health} health");
        }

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
        Assert.InRange((ron.Location - cavernPlatform.Location).Size2D(), 0f, 26f);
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
        Assert.Equal(2, ron.GetInventoryCount("ChallengeStar"));
    }

    [SkippableFact]
    public void Ch1B_ClearsCourtyardAndCrossesBellTower()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host);
        RunIntro(w, host);
        var controller = Hp3Game.GetHeroController(w);
        var ron = Assert.IsType<Ron>(controller.Pawn);
        // Continue from the far ledge reached by the Room N route.
        Assert.True(Hp3Game.FancySetLocation(ron, new Vector(785f, 5756f, 1752.65f)));
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var route = new Hp3Autopilot(w, waypoints);
            for (int i = 0; i < ticks && !route.Done; i++)
            {
                var input = new DeviceInput();
                route.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            _o.WriteLine(string.Join("\n", route.Log));
            Assert.True(route.Done, $"Ron should {goal} from {ron.Location} on {ron.Base}");
        }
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
        for (int attempt = 0; attempt < 12 && imps.Any(imp => !imp.bDeleteMe); attempt++)
        {
            var evade = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(1496f, attempt % 2 == 0 ? 6232f : 6320f, 10f) });
            Imp thrower = null;
            for (int i = 0; i < 440 && imps.Any(imp => !imp.bDeleteMe); i++)
            {
                thrower = imps.Where(imp => !imp.bDeleteMe && imp.Controller?.IsInState("CrackerHitMe") != true &&
                        imp.WCThrown is { bOnGround: true, bDeleteMe: false })
                    .OrderBy(imp => (imp.WCThrown.Location - ron.Location).Size2D()).FirstOrDefault();
                if (thrower != null) break;
                var input = new DeviceInput();
                if (i > 28) evade.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            if (imps.All(imp => imp.bDeleteMe)) break;
            Assert.True(thrower != null, $"Remaining imps should throw. Ron {ron.Location}: {string.Join(", ", imps.Where(imp => !imp.bDeleteMe).Select(imp => $"{imp} {imp.Controller?.GetStateName()} {imp.Location}"))}");
            var cracker = thrower.WCThrown;
            var collect = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(cracker.Location.X, cracker.Location.Y, 5f) });
            for (int i = 0; i < 110 && ron.aHolding == null && !cracker.bDeleteMe; i++)
            {
                var input = new DeviceInput();
                collect.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            if (ron.aHolding is not WizardCracker held) continue;
            var delta = thrower.Location - ron.Location;
            delta.Z = 0;
            var stance = thrower.Location - delta.SafeNormal() * 165f;
            var approach = new Hp3Autopilot(w, new[] { Hp3Autopilot.P(stance.X, stance.Y, 10f) });
            for (int i = 0; i < 85 && (ron.Location - thrower.Location).Size2D() > 180f && !held.bDeleteMe; i++)
            {
                var input = new DeviceInput();
                approach.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            DeviceInput Aim()
            {
                var camera = controller.rCameraRot();
                return new DeviceInput
                {
                    aTurn = Math.Clamp((short)((thrower.Location - ron.Location).Rotation().Yaw - camera.Yaw) / 3000f, -1f, 1f),
                    aLookUp = Math.Clamp((short)-camera.Pitch / 3000f, -1f, 1f),
                };
            }
            for (int i = 0; i < 110 && Math.Abs(Aim().aTurn) > 0.1f && !held.bDeleteMe; i++) host.Step(host.Tick, new[] { Aim() });
            var fire = Aim();
            fire.Buttons = fire.Pressed = DeviceButtons.Fire;
            host.Step(host.Tick, new[] { fire });
            for (int i = 0; i < 50 && ron.aHolding == held; i++) host.Step(host.Tick, new[] { Aim() });
            for (int i = 0; i < 110 && !thrower.bDeleteMe && !held.bDeleteMe; i++) host.Step(host.Tick, null);
            _o.WriteLine($"Courtyard throw {attempt}: Ron {ron.Location} health {ron.Health}, cracker {held.Location}, imp {thrower} at {thrower.Location}, defeated {thrower.bDeleteMe}");
        }
        for (int i = 0; i < 180 && imps.Any(imp => !imp.bDeleteMe); i++) host.Step(host.Tick, null);
        Assert.All(imps, imp => Assert.True(imp.bDeleteMe, $"{imp} should be defeated"));
        Assert.False(fight.IsInState("StateActive"));
        var exit = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover88"));
        for (int i = 0; i < 1200 && (exit.KeyNum == 0 || KWCutScene.Playing(w) != null); i++) host.Step(host.Tick, null);
        Assert.NotEqual(0, exit.KeyNum);
        Follow(480, "pass the courtyard exit",
            Hp3Autopilot.P(1648f, 6274f, 16f),
            Hp3Autopilot.P(1950f, 6274f, 16f),
            Hp3Autopilot.P(2160f, 6274f, 16f));
        Follow(360, "enter the Room P passage",
            Hp3Autopilot.P(2254f, 6274f, 18f),
            Hp3Autopilot.P(2254f, 6680f, 18f),
            Hp3Autopilot.P(2254f, 7006f, 18f));
        var target = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget39"));
        Assert.Same(target, AimAndLock(host, controller, target));
        for (int i = 0; i < 240; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, ron.Physics);
        _o.WriteLine($"Room P landing: Ron {ron.Location} on {ron.Base}, target landing {target.LandingActor} offset {target.vTargetOffset}");
        Assert.True(ron.Location.Y > 7280f, $"Ron should land beyond the Room P gap from {ron.Location}");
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
        Assert.Same(towerAnchor, AimAndLock(host, controller, towerAnchor));
        for (int i = 0; i < 240 && (!towerAnchor.bReachedDest || ron.Velocity.Size2D() > 25f); i++) host.Step(host.Tick, null);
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
        var finalShield = w.AllActors<ChallengeStar>("CRBS04").Single();
        bool AtFinale() => (ron.Location - new Vector(4752, 7001, 0)).Size2D() < 24f;
        var finaleRoute = new Hp3Autopilot(w, new[]
        {
            Hp3Autopilot.P(4660f, 6734f, 14f),
            Hp3Autopilot.P(4752f, 7001f, 12f),
        });
        for (int i = 0; i < 420 && !AtFinale(); i++)
        {
            var input = new DeviceInput();
            finaleRoute.Think(ref input);
            host.Step(host.Tick, new[] { input });
        }
        Assert.True(AtFinale(), $"Ron should reach the final shield from {ron.Location}");
        const string incompleteEnding = "0696Ch1FinalStrFail";
        for (int i = 0; i < 600 && !string.Equals(KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName, incompleteEnding, StringComparison.OrdinalIgnoreCase); i++)
            host.Step(host.Tick, null);
        Assert.True(finalShield.bDeleteMe);
        Assert.Equal(1, ron.GetInventoryCount("ChallengeStar"));
        Assert.Equal(incompleteEnding, KWCutScene.GetLastTriggeredCutScene(w)?.ScriptFileName, ignoreCase: true);
    }

    /// <summary>
    /// H3.5: Ron falls into the first pit (RoomA_B's TelePit2): kwGame.TelePit fades out, moves him to its TelePitDest
    /// (MovePawn, the companions behind him), takes DamageToDoToHero, fades back in and is ready again.
    /// </summary>
    [SkippableFact]
    public void Ch1_FallingIntoAPitTeleportsRonBack()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var ron = (HPHeroPawn)Hp3Game.GetHeroController(w).Pawn;
        var pit = w.Actors.OfType<TelePit>().Where(p => p.bInCurrentGameState && p.Group.ToString().Contains("RoomA_B")).OrderBy(p => (p.Location - ron.Location).Size()).First();
        var dest = w.Actors.FirstOrDefault(a => a != null && !string.IsNullOrEmpty(pit.TelePitDest) &&
            (pit.bUseTagForDest ? (!a.Tag.IsNone && string.Equals(a.Tag.Text, pit.TelePitDest, StringComparison.OrdinalIgnoreCase)) : string.Equals(a.Label, pit.TelePitDest, StringComparison.OrdinalIgnoreCase)));
        _o.WriteLine($"pit {pit.ObjectName} at {pit.Location} r {pit.CollisionRadius} h {pit.CollisionHeight} dest '{pit.TelePitDest}' byTag {pit.bUseTagForDest} -> {dest?.ObjectName} {dest?.Location}; ron at {ron.Location} health {ron.Health}");
        Assert.NotNull(dest);
        float health = ron.Health;
        // Ron is put beside the pit trigger, at its height, and moved into it.
        Assert.True(Hp3Game.FancySetLocation(ron, pit.Location + new Vector(-(pit.CollisionRadius + ron.CollisionRadius + 10), 0, 0)));
        ron.MoveSmooth(new Vector(pit.Location.X - ron.Location.X, pit.Location.Y - ron.Location.Y, 0));
        bool sawFadeOut = false, sawFadeIn = false;
        for (int i = 0; i < 60 * 4; i++)
        {
            host.Step(host.Tick, null);
            if (pit.IsInState("stateFadeOut")) sawFadeOut = true;
            if (pit.IsInState("stateFadeIn")) sawFadeIn = true;
        }
        _o.WriteLine($"after: ron at {ron.Location} health {ron.Health} pit {pit.GetStateName()} fading {pit.bFading} fadeOut {sawFadeOut} fadeIn {sawFadeIn}");
        Assert.True(sawFadeOut && sawFadeIn);
        Assert.True((ron.Location - dest.Location).Size2D() < 80f, "Ron was moved to the pit's destination");
        Assert.Equal(health - pit.DamageToDoToHero, ron.Health);
        Assert.Equal("NormalTrigger", pit.GetStateName().Text);
        Assert.True(ron.bTakesDamage);
    }

    /// <summary>
    /// H3.5: the level's exit — the ChangeLevelTrigger at the far end sends the party to HP3_Ch1CarpeRetractumB
    /// (KWPawn.LoadLevel → Level.ServerTravel); the challenge's EndChallengeTrigger (fires once) sends its win event when
    /// every shield of the pair (cr + crb) was found.
    /// </summary>
    [SkippableFact]
    public void Ch1_EndTriggersLeadToTheBMap()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        RunIntro(w, host);
        var ron = (HPHeroPawn)Hp3Game.GetHeroController(w).Pawn;
        var end = w.Actors.OfType<EndChallengeTrigger>().Single();
        var m = Hp3Game.ChallengeStarManagerOf(w);
        _o.WriteLine($"end trigger: once {end.bTriggerOnceOnly} retrigger {end.ReTriggerDelay} active {end.bInitiallyActive}");
        _o.WriteLine($"end trigger with {m.NumFound()}/{m.TotalInLevel()}: alternate {end.bDoAlternateEvent} won {end.bAlreadyWon} (win {end.WinEvent}, lose {end.LoseEvent})");
        Assert.Equal(0, m.NumFound());
        m.FindAll();   // every shield of cr + crb found (the end trigger fires once: bTriggerOnceOnly)
        end.Trigger(ron, ron);
        _o.WriteLine($"end trigger: once {end.bTriggerOnceOnly} retrigger {end.ReTriggerDelay} active {end.bInitiallyActive}");
        _o.WriteLine($"after FindAll {m.NumFound()}/{m.TotalInLevel()}: alternate {end.bDoAlternateEvent} won {end.bAlreadyWon}");
        Assert.True(end.bAlreadyWon);
        Assert.True(end.bDoAlternateEvent);

        var exit = w.Actors.OfType<ChangeLevelTrigger>().Single();
        Assert.True(Hp3Game.FancySetLocation(ron, exit.Location + new Vector(-(exit.CollisionRadius + ron.CollisionRadius + 10), 0, 0)));
        ron.MoveSmooth(new Vector(exit.Location.X - ron.Location.X, exit.Location.Y - ron.Location.Y, 0));
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        var travel = Hp3Game.PendingTravel(w);
        _o.WriteLine($"exit {exit.ObjectName} -> {exit.NewMapName}; travel {travel}; ron at {ron.Location}");
        Assert.NotNull(travel);
        Assert.StartsWith("HP3_Ch1CarpeRetractumB", travel);
    }

    /// <summary>
    /// H3.5 (hp3dev7): Ch1's seven HPScriptedSequences load their inline action lists (WaitForEvent xfallemote,
    /// PlaySound RonEmotes, GotoAction 0); each starts an HPScriptedController with no pawn that waits for its event, and
    /// the pit trigger's event plays Ron's emote once and loops back to waiting.
    /// </summary>
    [SkippableFact]
    public void Ch1_FallEmoteSequencesWaitPlayAndLoop()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        var seqs = w.Actors.OfType<HP.Game.HP3.GamePlay.ScriptedSequence>().ToList();
        Assert.Equal(7, seqs.Count);
        foreach (var s in seqs)
        {
            Assert.Equal(3, s.Actions.Count);
            Assert.IsType<HP.Game.HP3.GamePlay.ACTION_WaitForEvent>(s.Actions[0]);
            Assert.IsType<HP.Game.HP3.GamePlay.ACTION_PlaySound>(s.Actions[1]);
            Assert.IsType<HP.Game.HP3.GamePlay.ACTION_GotoAction>(s.Actions[2]);
        }
        for (int i = 0; i < 5; i++) host.Step(host.Tick, null);
        var ctrls = w.Actors.OfType<HP.Game.HP3.GamePlay.ScriptedController>().Where(c => !c.bDeleteMe).ToList();
        foreach (var c in ctrls) _o.WriteLine($"{c.ObjectName} script {c.SequenceScript?.ObjectName} state {c.GetStateName()} action {c.ActionNum} tag {c.Tag} current {c.CurrentAction?.GetActionString()}");
        Assert.Equal(7, ctrls.Count);
        Assert.All(ctrls, c => { Assert.Equal("Scripting", c.GetStateName().Text); Assert.Equal(0, c.ActionNum); Assert.EndsWith("fallemote", c.Tag.Text); });

        var a = ctrls.Single(c => c.Tag.Text == "afallemote");
        string played = null; int plays = 0;
        Actor trig = w.Actors.First(x => x.Event.Text == "afallemote");
        trig.TriggerEvent(trig.Event, trig, null);
        for (int i = 0; i < 10; i++)
        {
            host.Step(host.Tick, null);
            foreach (var e in w.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Asset != null && e.Asset.Contains("RonEmotes")) { played = e.Asset; plays++; }
        }
        _o.WriteLine($"after trigger: played {played} x{plays}; {a.ObjectName} state {a.GetStateName()} action {a.ActionNum} tag {a.Tag}");
        Assert.Equal("AllDialog.pc_ron_RonEmotes_7", played);
        Assert.Equal(1, plays);
        Assert.Equal("Scripting", a.GetStateName().Text);
        Assert.Equal(0, a.ActionNum);
        Assert.Equal("afallemote", a.Tag.Text);
    }
}
