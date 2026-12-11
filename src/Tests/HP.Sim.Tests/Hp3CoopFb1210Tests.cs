using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// FB1210 HP3 co-op (owner, 2026-12-10 evening; docs/milestones/FB1210.md C4–C11, R1; docs/specs/coop-rules.md §12).
/// Every rule here is a co-op deviation (HP3 is single player); with one player nothing changes.
/// </summary>
public class Hp3CoopFb1210Tests
{
    readonly ITestOutputHelper _o;
    public Hp3CoopFb1210Tests(ITestOutputHelper o) { _o = o; }

    static int Visible<T>(World w) where T : HPHeroPawn => w.AllActors<T>().Count(p => !p.bDeleteMe && !p.bHidden);

    static string Heroes(World w) => string.Join(" | ", w.AllActors<HPHeroPawn>().Where(p => !p.bDeleteMe).Select(p =>
        $"{p.ObjectName}/{p.Tag} hid={p.bHidden} ctl={(p.Controller is KWCutController c ? "Cut→" + c.PendingController?.GetType().Name : p.Controller?.GetType().Name)}" +
        $"{(Hp3Coop.HumanController(p) is PlayerController pc ? "#" + pc.PlayerIndex : "")}"));

    /// <summary>
    /// C9: seats 2 and 3 join while the level's opening scene holds Ron and Hermione (an online guest joins after the
    /// host's level started). They take over the level's Ron and Hermione — no second copy is spawned — and play them
    /// when the scene lets go. Before the fix: a "HP3CoopGuest" Ron and Hermione were spawned beside the NPCs.
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_InsideHub")]
    [InlineData("HP3_Adv1Express")]
    [InlineData("HP3_Adv3Library")]
    [InlineData("HP3_Final")]
    public void C9_LateSeatsTakeOverTheTriosRonAndHermione(string map)
    {
        var w = Hp3CutSceneTests.Load(map, out var host);
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        var ron = w.AllActors<Ron>().Single(p => p.Tag == "Ron" && p.Controller is KWCutController);
        var hermione = w.AllActors<Hermione>().Single(p => p.Tag == "Hermione" && p.Controller is KWCutController);
        Assert.True(host.AddPlayer(1));
        Assert.True(host.AddPlayer(2));
        _o.WriteLine("joined: " + Heroes(w));
        Assert.Empty(w.AllActors<HPHeroPawn>(Hp3Coop.GuestTag));
        Assert.Same(host.ControllerOf(1), Hp3Coop.HumanController(ron));
        Assert.Same(host.ControllerOf(2), Hp3Coop.HumanController(hermione));
        Assert.True(((KWHeroController)host.ControllerOf(1)).bStasis);

        // A snapshot while the scene holds the taken-over heroes resumes identically.
        var bytes = host.Snapshot();
        var w2 = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        Snapshot.Restore(w2, bytes);
        var host2 = HP.Coverage.MapSmoke.Host(w2, Unreal.Formats.Core.GameId.HP3);
        for (int i = 0; i < 60; i++) { host.Step(host.Tick, null); host2.Step(host2.Tick, null); }
        Assert.True(Snapshot.Save(w).AsSpan().SequenceEqual(Snapshot.Save(w2)), "restored world diverged");

        for (int i = 0; i < 60 * 240 && (KWCutScene.Playing(w) != null || host.PlayerPawnOf(1) == null || host.PlayerPawnOf(2) == null); i++)
            host.Step(host.Tick, null);
        _o.WriteLine($"after the scene (t{w.FrameCount}): " + Heroes(w));
        Assert.Same(ron, host.PlayerPawnOf(1));
        Assert.Same(hermione, host.PlayerPawnOf(2));
        Assert.Equal(1, Visible<Ron>(w));
        Assert.Equal(1, Visible<Hermione>(w));
        Assert.Empty(w.AllActors<HPHeroPawn>(Hp3Coop.GuestTag));
        // Player 2 walks his Ron.
        var p0 = ron.Location;
        for (int i = 0; i < 60; i++) host.Step(host.Tick, new[] { default, new DeviceInput { aForward = 1f }, default });
        Assert.True((ron.Location - p0).Size2D() > 20f, $"Ron moved {(ron.Location - p0).Size2D():0.0}");
    }

    /// <summary>C9: in maps whose Ron is a scene-only copy (the Shack's injured "RonCutscene"), a seat never takes it.</summary>
    [SkippableFact]
    public void C9_SceneOnlyCopiesAreNotTaken()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv5Shack", out var host, players: 3);
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        _o.WriteLine(Heroes(w));
        var injured = w.AllActors<Ron>().Single(p => p.Tag == "RonCutscene");
        Assert.Null(Hp3Coop.HumanController(injured));
        Assert.Equal(Hp3Coop.GuestTag, Assert.IsType<Ron>(((KWHeroController)host.ControllerOf(1)).Pawn).Tag);
        var hermione = w.AllActors<Hermione>().Single(p => p.Tag == "Hermione");
        Assert.Same(host.ControllerOf(2), Hp3Coop.HumanController(hermione));
    }

    /// <summary>
    /// C11: a partner's Draconifors spell at the dragon statue gives the bird to the caster (his controller flaps it), not
    /// to the leading player; when it ends the caster plays his hero again and the leader leads again. The spell's hit is
    /// delivered to the statue directly (the cast itself is covered by Hp3Ch2Tests.LocalGuestCanCastAtTheFirstLapiforsStatue).
    /// </summary>
    [SkippableFact]
    public void C11_PartnerFliesTheDraconiforsBirdHeCast()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch2Draconifors", "GSTATE060", players: 3);
        var leadController = Hp3Game.GetHeroController(r.w);
        var leadHero = Assert.IsAssignableFrom<HPHeroPawn>(leadController.Pawn);
        int guestSlot = leadController.PlayerIndex == 2 ? 1 : 2;
        var guest = Assert.IsAssignableFrom<KWHeroController>(r.host.ControllerOf(guestSlot));
        var caster = Assert.IsAssignableFrom<HPHeroPawn>(guest.Pawn);
        var statue = r.w.AllActors<DraconisForsStatue>().First(s => !s.bDeleteMe);
        statue.OnHandleSpell(null, statue.Location, caster);
        var bird = Assert.IsType<AviforPawn>(guest.Pawn);
        _o.WriteLine($"slot {guestSlot} ({caster.GetType().Name}) flies the bird; slot {leadController.PlayerIndex} keeps {leadController.Pawn?.GetType().Name}");
        Assert.Equal("PlayerFlapping", guest.GetStateName().ToString());
        Assert.Same(leadHero, leadController.Pawn);
        Assert.Same(bird, r.w.Level.PlayerHeroActor);
        Assert.Same(caster, bird.aSavedActor);
        for (int i = 0; i < 90; i++) r.Step(null);
        bird.EndPossess(true, null);
        r.Idle(5);
        Assert.Same(caster, guest.Pawn);
        Assert.Same(leadHero, leadController.Pawn);
        Assert.Same(leadHero, r.w.Level.PlayerHeroActor);
        Assert.True(leadHero.bIsMainPlayer);
        Assert.False(caster.bIsMainPlayer);

        // One player: the original — the leader's controller takes the bird.
        var solo = Hp3InsideHubTests.StartMap(_o, "HP3_Ch2Draconifors", "GSTATE060");
        var soloStatue = solo.w.AllActors<DraconisForsStatue>().First(s => !s.bDeleteMe);
        soloStatue.OnHandleSpell(null, soloStatue.Location, solo.controller.Pawn);
        Assert.IsType<AviforPawn>(solo.controller.Pawn);
    }

    static DeviceInput TeleportPress => new DeviceInput { Buttons = DeviceButtons.CoopTeleport, Pressed = DeviceButtons.CoopTeleport };

    /// <summary>
    /// R1 (owner rule for all online co-op, coop-rules.md §8a): with the online flag (World.CoopTeleportToHostAlways) a
    /// guest's teleport brings him beside the host even when nobody waits at a gather trigger; offline / local it does
    /// nothing there (§8 unchanged); the gather prompt target stays −1 (no prompt away from gather triggers).
    /// HP1 Lev_Tut1 after the intro, two players.
    /// </summary>
    [SkippableFact]
    public void R1_Hp1GuestTeleportsToTheHostAnywhereOnline()
    {
        var w = HP.Game.HP1.Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(HP.Game.HP1.HarryPotter.Harry) };
        Assert.True(host.AddPlayer(0));
        Assert.True(host.AddPlayer(1));
        for (int t = 0; t < 9000 && (t < 100 || w.InCoopCutScene); t++) host.Step(host.Tick, null);
        for (int t = 0; t < 30; t++) host.Step(host.Tick, null);
        var h1 = host.PawnOf(0);
        var h2 = host.PawnOf(1);
        // Player 2 walks away.
        for (int t = 0; t < 120; t++) host.Step(host.Tick, new[] { default, new DeviceInput { aForward = 1f, aTurn = 0.3f } });
        for (int t = 0; t < 30; t++) host.Step(host.Tick, null);
        float before = (h2.Location - h1.Location).Size2D();
        Assert.True(before > 150f, $"partner only {before:0} away");
        Assert.Equal(-1, w.CoopTeleportTargetSlot(h2));   // no prompt: nobody waits
        // Offline / local: nothing.
        host.Step(host.Tick, new[] { default, TeleportPress });
        Assert.Equal(before, (h2.Location - h1.Location).Size2D(), 1);
        // Online host: beside the host, on the floor.
        w.CoopTeleportToHostAlways = true;
        host.Step(host.Tick, new[] { default, TeleportPress });
        float after = (h2.Location - h1.Location).Size2D();
        _o.WriteLine($"HP1 partner {before:0} -> {after:0} uu from the host");
        Assert.True(after < h1.CollisionRadius * 2 + h2.CollisionRadius * 2 + 30f, $"{after:0}");
        Assert.True(Math.Abs(h2.Location.Z - h1.Location.Z) < 40f);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.Custom && e.Asset == World.CoopTeleportEvent + ":1:0");
        Assert.Equal(-1, w.CoopTeleportTargetSlot(h2));
        // The host cannot teleport to himself.
        var at = h1.Location;
        host.Step(host.Tick, new[] { TeleportPress });
        Assert.Equal(at, h1.Location);
    }

    /// <summary>
    /// R1 in HP3 (InsideHub after the intro, three players): a partner away from player 1's hero teleports beside it with
    /// the online flag; offline nothing happens.
    /// </summary>
    [SkippableFact]
    public void R1_Hp3GuestTeleportsToTheHostOnline()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", null, players: 3);
        var w = r.w;
        var host1 = r.host.PlayerPawnOf(0);
        var partner = r.host.PlayerPawnOf(2);
        Assert.NotNull(host1);
        Assert.NotNull(partner);
        var input = new DeviceInput[3];
        input[2] = new DeviceInput { aForward = 1f, aTurn = 0.2f };
        for (int t = 0; t < 150 && KWCutScene.Playing(w) == null; t++) r.Step(input);
        r.Idle(20);
        float before = (partner.Location - host1.Location).Size2D();
        _o.WriteLine($"partner {before:0} uu away");
        var press = new DeviceInput[3];
        press[2] = TeleportPress;
        r.Step(press);
        Assert.Equal(before, (partner.Location - host1.Location).Size2D(), 1);   // offline: nothing
        w.CoopTeleportToHostAlways = true;
        r.Step(press);
        float after = (partner.Location - host1.Location).Size2D();
        _o.WriteLine($"HP3 partner {before:0} -> {after:0} uu from the host");
        Assert.True(after < 120f, $"{after:0}");
        Assert.Equal(-1, w.CoopTeleportTargetSlot(partner));   // no prompt away from gather triggers
    }

    static KWHeroController Seat(SimHost host, int slot) => Assert.IsAssignableFrom<KWHeroController>(host.ControllerOf(slot));

    /// <summary>
    /// C4: the Carpe Retractum opening holds Ron (the leader); the other players' heroes that the scene does not hold are
    /// hidden, collide with nothing and get no input (controller in stasis) while it runs, then stand visible beside Ron.
    /// One player: nothing hidden. A snapshot mid-scene resumes identically.
    /// </summary>
    [SkippableFact]
    public void C4_PartnersAreHiddenWhileASceneHoldsTheLeader()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host, players: 3);
        int hiddenTicks = 0, sceneTicks = 0;
        for (int i = 0; i < 60 * 120 && (i < 60 || KWCutScene.Playing(w) != null); i++)
        {
            // The rule runs at the start of a tick (World.CoopSync): checked on ticks the scene already held the leader.
            bool held = (w.Level.PlayerHeroActor as Pawn)?.Controller is KWCutController;
            host.Step(host.Tick, new[] { default, new DeviceInput { aForward = 1f }, new DeviceInput { aForward = 1f } });
            var lead = w.Level.PlayerHeroActor as Pawn;
            if (!held || !(lead?.Controller is KWCutController)) continue;
            sceneTicks++;
            for (int s = 0; s < 3; s++)
            {
                var seat = Seat(host, s);
                if (!(seat.Pawn is KWPawn p) || p == lead) continue;   // none: held by the scene itself
                Assert.True(p.bHidden && p.CoopSceneHidden && !p.bCollideActors && seat.bStasis, $"slot {s} {p.ObjectName} visible in the scene at t{w.FrameCount}: hidden {p.bHidden} mark {p.CoopSceneHidden} collide {p.bCollideActors} stasis {seat.bStasis} lead {lead.ObjectName}; {Heroes(w)}");
                hiddenTicks++;
            }
            if (sceneTicks == 200)
            {
                var bytes = host.Snapshot();
                var w2 = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Ch1CarpeRetractum");
                Snapshot.Restore(w2, bytes);
                var host2 = HP.Coverage.MapSmoke.Host(w2, Unreal.Formats.Core.GameId.HP3);
                for (int k = 0; k < 30; k++) { host.Step(host.Tick, null); host2.Step(host2.Tick, null); }
                Assert.True(Snapshot.Save(w).AsSpan().SequenceEqual(Snapshot.Save(w2)), "restored world diverged");
            }
        }
        _o.WriteLine($"scene ticks {sceneTicks}, hidden partner ticks {hiddenTicks}: " + Heroes(w));
        Assert.True(hiddenTicks > 60, "a partner was hidden during the intro");
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        var ron = Assert.IsAssignableFrom<HPHeroPawn>(w.Level.PlayerHeroActor);
        for (int s = 0; s < 3; s++)
        {
            var p = Assert.IsAssignableFrom<HPHeroPawn>(Seat(host, s).Pawn);
            if (p == ron) continue;
            float d = (p.Location - ron.Location).Size2D();
            _o.WriteLine($"slot {s} {p.ObjectName} {d:0} uu from {ron.ObjectName}");
            Assert.False(p.bHidden || p.CoopSceneHidden);
            Assert.True(p.bCollideActors);
            Assert.False(Seat(host, s).bStasis);
            Assert.True(d < 150f, $"slot {s} {d:0} uu from the leader");
        }

        // One player: the rule never hides anyone.
        var solo = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var soloHost);
        for (int i = 0; i < 600; i++)
        {
            soloHost.Step(soloHost.Tick, null);
            Assert.DoesNotContain(solo.AllActors<KWPawn>(), p => p.CoopSceneHidden);
        }
    }

    /// <summary>
    /// C8: the imp introduction (6030Ch1IntroGnome) walks Ron into the imp room and closes the gate behind him (Trigger
    /// BackTImpRoom). The partners — hidden during the scene — stand beside Ron inside the room when it ends, not behind
    /// the gate. Staged: the party placed at the scene's trigger after the opening.
    /// </summary>
    [SkippableFact]
    public void C8_ImpIntroLeavesNobodyBehindTheGate()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch1CarpeRetractum", null, players: 3);
        var w = r.w;
        var ron = Assert.IsAssignableFrom<HPHeroPawn>(w.Level.PlayerHeroActor);
        var trigger = w.AllActors<Trigger>().First(t => t.Event.Text.IndexOf("IntroGnome", StringComparison.OrdinalIgnoreCase) >= 0);
        var gate = w.AllActors<Mover>("BackTImpRoom").FirstOrDefault();
        _o.WriteLine($"trigger {trigger.ObjectName} {trigger.GetType().Name} at {trigger.Location} r {trigger.CollisionRadius} h {trigger.CollisionHeight}; gate {gate?.ObjectName} at {gate?.Location} key {gate?.KeyNum}");
        var partners = Enumerable.Range(0, 3).Select(s => Seat(r.host, s).Pawn).Where(p => p != ron).ToArray();
        Assert.Equal(2, partners.Length);
        // The party before the imp room door (the route's "approach the imp room door"), then walking in by input as the
        // route does (Hp3Ch1Tests: "enter the imp room").
        float z = trigger.Location.Z - trigger.CollisionHeight + ron.CollisionHeight + 4f;
        var stand = new Vector(1320f, 1340f, z);
        Assert.True(w.FarMoveActor(ron, stand, false, false), $"Ron does not fit at {stand}");
        Assert.True(w.FarMoveActor(partners[0], stand + new Vector(-50f, -40f, 0f), false, false));
        Assert.True(w.FarMoveActor(partners[1], stand + new Vector(50f, -40f, 0f), false, false));
        r.Idle(10);
        r.WalkUntil(60 * 10, "start the imp introduction", () => KWCutScene.Playing(w) != null, Hp3Autopilot.P(1320f, 1684f, 8f));
        var scene = KWCutScene.Playing(w);
        Assert.NotNull(scene);
        Assert.Equal("6030Ch1IntroGnome", scene.ScriptFileName, ignoreCase: true);
        r.Idle(30);
        foreach (var p in partners) Assert.True(p.bHidden, $"{p.ObjectName} hidden during the imp introduction");
        for (int i = 0; i < 60 * 60 && scene.bInCutScene; i++) r.Step(null);
        Assert.False(scene.bInCutScene);
        r.Idle(10);
        _o.WriteLine($"after: Ron {ron.Location}, gate {gate?.ObjectName} key {gate?.KeyNum}; " + string.Join(", ", partners.Select(p => $"{p.ObjectName} {p.Location} hidden {p.bHidden}")));
        foreach (var p in partners)
        {
            Assert.False(p.bHidden);
            Assert.True((p.Location - ron.Location).Size2D() < 150f, $"{p.ObjectName} {(p.Location - ron.Location).Size2D():0} uu from Ron");
            if (gate != null) Assert.Equal(Math.Sign(ron.Location.Y - gate.Location.Y), Math.Sign(p.Location.Y - gate.Location.Y));
        }
    }

    /// <summary>Drops <paramref name="who"/> into <paramref name="pit"/> from above (a fall enters the volume: touch) and
    /// steps until the pit took him back out (≤ 6 s).</summary>
    static void FallInto(Hp3InsideHubTests.Run r, TelePit pit, Pawn who)
    {
        var above = new Vector(pit.Location.X, pit.Location.Y, pit.Location.Z + pit.CollisionHeight + who.CollisionHeight + 4f);
        Assert.True(r.w.FarMoveActor(who, above, false, false), $"{who.ObjectName} does not fit above {pit.ObjectName}");
        who.Velocity = Vector.Zero;
        who.SetPhysics(EPhysics.PHYS_Falling);
        bool touched = false;
        for (int t = 0; t < 60 * 6 && !(touched && !pit.bFading); t++)
        {
            r.Step(null);
            touched |= pit.bFading || pit.IsInState("stateFadeOut");
        }
        Assert.True(touched, $"{who.ObjectName} fell into {pit.ObjectName}");
    }

    /// <summary>
    /// C5: a partner who falls into a pit (kwGame.TelePit) is the one the pit acts on — hurt and moved to its
    /// destination — and dies there when it was his last health; the leader is neither moved nor hurt. Before: the pit
    /// moved and hurt the leader and the partner stayed in the pit. Carpe Retractum, three players.
    /// </summary>
    [SkippableFact]
    public void C5_PartnerFallingIntoAPitIsTakenOutOrDies()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch1CarpeRetractum", null, players: 3);
        var w = r.w;
        var lead = Assert.IsAssignableFrom<HPHeroPawn>(w.Level.PlayerHeroActor);
        var partner = Enumerable.Range(0, 3).Select(s => Seat(r.host, s).Pawn).OfType<HPHeroPawn>().First(p => p != lead);
        var pit = w.AllActors<TelePit>().First(t => t.bInitiallyActive && t.bIsActive && !t.bActivateJustSetsAsActiveTelepit
            && !string.IsNullOrEmpty(t.TelePitDest) && t.bInCurrentGameState && t.DamageToDoToHero > 0);
        var dest = w.Actors.First(a => a != null && string.Equals(pit.bUseTagForDest ? a.Tag.Text : a.Label, pit.TelePitDest.Split(' ')[0], StringComparison.OrdinalIgnoreCase));
        _o.WriteLine($"pit {pit.ObjectName} at {pit.Location} r {pit.CollisionRadius} h {pit.CollisionHeight} dest {dest.ObjectName} {dest.Location} damage {pit.DamageToDoToHero} instant {pit.bMoveInstantly}");
        var leadAt = lead.Location;
        int leadHealth = lead.Health, health = partner.Health;
        FallInto(r, pit, partner);
        r.Idle(30);
        _o.WriteLine($"partner {partner.ObjectName} at {partner.Location} health {health} -> {partner.Health}; lead moved {(lead.Location - leadAt).Size():0.0}, health {leadHealth} -> {lead.Health}");
        Assert.True((partner.Location - dest.Location).Size2D() < 120f, $"partner {(partner.Location - dest.Location).Size2D():0} uu from the pit's destination");
        Assert.Equal(health - pit.DamageToDoToHero, partner.Health);
        Assert.Equal(leadHealth, lead.Health);
        Assert.True((lead.Location - leadAt).Size() < 2f, "the leader stays where he was");
        Assert.Null(pit.CoopVictim);

        // His last health: he dies in the pit (the original's death path for the hero who fell).
        partner.Health = 1;
        FallInto(r, pit, partner);
        _o.WriteLine($"second fall: health {partner.Health}, lead health {lead.Health}");
        Assert.True(partner.Health <= 0, "the partner dies");
        Assert.Equal(leadHealth, lead.Health);
    }
}
