using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>FB1210 co-op fixes (coopfix1): probes. Not part of the regression filter (Diag).</summary>
public class CoopFixDiag
{
    readonly ITestOutputHelper _o;
    public CoopFixDiag(ITestOutputHelper o) { _o = o; }

    static string Heroes(World w) => string.Join(" | ", w.AllActors<HPHeroPawn>().Where(p => !p.bDeleteMe).Select(p =>
        $"{p.ObjectName}({p.GetType().Name}) tag={p.Tag} hid={p.bHidden} gs={p.bInCurrentGameState} main={p.bIsMainPlayer} ctl={p.Controller?.GetType().Name}" +
        $"{(p.Controller is PlayerController pc ? "#" + pc.PlayerIndex : "")} st={p.GetStateName()} hp={p.Health}"));

    static string Ctl(Controller c) => c is KWCutController cut ? $"Cut({cut.PendingController?.GetType().Name})" : c?.GetType().Name;

    [SkippableFact]
    public void C9_HeroesSinglePlayer()
    {
        var game = TestData.RequireHP3();
        foreach (var map in HP.Coverage.Hp3Report.AllMaps(game))
        {
            var w = Hp3Classes.LoadLevel(game, Hp3ScaffoldTests.Registry(), map);
            w.BeginPlay();
            var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
            if (!host.AddPlayer(0)) continue;
            string Dump() => string.Join(" | ", w.AllActors<HPHeroPawn>().Where(p => !p.bDeleteMe).Select(p =>
                $"{p.ObjectName}/{p.Tag} hid={(p.bHidden ? 1 : 0)} gs={(p.bInCurrentGameState ? 1 : 0)} {Ctl(p.Controller)} d={(int)(p.Location - (w.Level.PlayerHeroActor?.Location ?? p.Location)).Size()}"));
            _o.WriteLine($"{map} t0: {Dump()}");
            for (int i = 0; i < 40; i++) host.Step(host.Tick, null);
            _o.WriteLine($"{map} t40: {Dump()}");
            for (int i = 0; i < 1500; i++) host.Step(host.Tick, null);
            _o.WriteLine($"{map} t1540: {Dump()}");
        }
    }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(600)]
    public void C9_TrioJoinTiming(int joinTick)
    {
        var game = TestData.RequireHP3();
        foreach (var map in HP.Coverage.Hp3Report.AllMaps(game))
        {
            var w = Hp3Classes.LoadLevel(game, Hp3ScaffoldTests.Registry(), map);
            w.BeginPlay();
            var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
            if (!host.AddPlayer(0)) { _o.WriteLine($"{map}: no p1"); continue; }
            for (int i = 0; i < joinTick; i++) host.Step(host.Tick, null);
            bool a = host.AddPlayer(1), b = host.AddPlayer(2);
            for (int i = 0; i < 1200; i++) host.Step(host.Tick, null);
            int rons = w.AllActors<Ron>().Count(p => !p.bDeleteMe && !p.bHidden), herms = w.AllActors<Hermione>().Count(p => !p.bDeleteMe && !p.bHidden);
            _o.WriteLine($"{map}: join {a}/{b} visible Ron {rons} Hermione {herms}{(rons > 1 || herms > 1 ? "  <<< DUP" : "")}");
            if (rons > 1 || herms > 1 || map.Contains("Express")) _o.WriteLine("   " + Heroes(w));
        }
    }

    /// <summary>C6 probe: the imp room after its introduction with <paramref name="players"/> players standing still: every
    /// sound a wizard cracker or an imp plays (tick, actor, sound, slot), and the cracker states.</summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void C6_CrackerSounds(int players)
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch1CarpeRetractum", null, players: players);
        var w = r.w;
        r.Players = players;
        var ron = Assert.IsAssignableFrom<HPHeroPawn>(w.Level.PlayerHeroActor);
        var trigger = w.AllActors<Trigger>().First(t => t.Event.Text.IndexOf("IntroGnome", StringComparison.OrdinalIgnoreCase) >= 0);
        float z = trigger.Location.Z - trigger.CollisionHeight + ron.CollisionHeight + 4f;
        var stand = new Vector(1320f, 1340f, z);
        Assert.True(w.FarMoveActor(ron, stand, false, false));
        int k = 0;
        foreach (var p in Enumerable.Range(0, players).Select(s => (r.host.ControllerOf(s) as KWHeroController)?.Pawn).Where(p => p != null && p != ron))
            Assert.True(w.FarMoveActor(p, stand + new Vector(k++ == 0 ? -50f : 50f, -40f, 0f), false, false));
        r.Idle(10);
        r.WalkUntil(60 * 10, "start the imp introduction", () => KWCutScene.Playing(w) != null, HP.Game.HP3.Automation.Hp3Autopilot.P(1320f, 1684f, 8f));
        var counts = new Dictionary<string, int>();
        var lines = new List<string>();
        for (int t = 0; t < 60 * 60; t++)
        {
            r.Step(null);
            foreach (var e in w.Events)
            {
                if (e.Kind != SimEventKind.PlaySound && e.Kind != SimEventKind.StopSound) continue;
                if (!(e.Source is WizardCracker) && !(e.Source is Imp)) continue;
                counts[e.Asset ?? "?"] = counts.TryGetValue(e.Asset ?? "?", out int n) ? n + 1 : 1;
                if (lines.Count < 400) lines.Add($"t{w.FrameCount} {e.Kind} {e.Source.ObjectName} {e.Asset} slot {e.Slot} vol {e.A:0.00} id {e.Id} {(e.Source is WizardCracker c ? $"{c.GetStateName()} ground {c.bOnGround} rel {c.bReleased} phys {c.Physics} amb {c.AmbientSound.Path} owner {c.Owner?.ObjectName}" : "")}");
            }
            if (t % 300 == 0)
                foreach (var c in w.AllActors<WizardCracker>().Where(c => !c.bDeleteMe))
                    lines.Add($"   t{w.FrameCount} cracker {c.ObjectName} at {c.Location} phys {c.Physics} ground {c.bOnGround} amb {c.AmbientSound.Path} anim {c.AnimSequence} base {c.Base?.ObjectName}");
        }
        foreach (var l in lines) _o.WriteLine(l);
        foreach (var kv in counts.OrderByDescending(kv => kv.Value)) _o.WriteLine($"{kv.Value,5} {kv.Key}");
    }

    /// <summary>C6 probe: an imp-thrown cracker dropped onto a standing hero's head (the leader's, then a partner's);
    /// every cracker sound per tick and the cracker's state.</summary>
    [SkippableFact]
    public void C6_CrackerOnAHead()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch1CarpeRetractum", null, players: 3);
        var w = r.w;
        var lead = (Pawn)w.Level.PlayerHeroActor;
        var partner = Enumerable.Range(0, 3).Select(s => (r.host.ControllerOf(s) as KWHeroController)?.Pawn).First(p => p != null && p != lead);
        foreach (var target in new[] { lead, partner })
        {
            var c = w.SpawnActor(typeof(WizardCracker), null, Name.None, target.Location + new Vector(0f, 0f, target.CollisionHeight + 40f), target.Rotation, null) as WizardCracker;
            c.bThrownByImp = true;
            c.SetCrackerParams(0f, 2.5f, 1f);
            c.SetPhysics(EPhysics.PHYS_Falling);
            c.OnEvent("thrown");
            int sounds = 0;
            for (int t = 0; t < 60 * 8 && !c.bDeleteMe; t++)
            {
                r.Step(null);
                foreach (var e in w.Events)
                    if (e.Source == c && (e.Kind == SimEventKind.PlaySound || e.Kind == SimEventKind.StopSound))
                    {
                        sounds++;
                        if (sounds < 60) _o.WriteLine($"{target.ObjectName}: t{w.FrameCount} {e.Kind} {e.Asset} | phys {c.Physics} ground {c.bOnGround} base {c.Base?.ObjectName} anim {c.AnimSequence} amb {c.AmbientSound.Path} at {c.Location}");
                    }
                if (t % 60 == 0) _o.WriteLine($"   t{w.FrameCount} phys {c.Physics} ground {c.bOnGround} base {c.Base?.ObjectName} anim {c.AnimSequence} amb {c.AmbientSound.Path} owner {c.Owner?.ObjectName}");
            }
            _o.WriteLine($"{target.ObjectName}: {sounds} sounds, exploded {c.bDeleteMe}");
            if (!c.bDeleteMe) c.Destroy();
        }
    }

    /// <summary>C6 probe: a hero (the leader, then a partner) picks up a landed imp cracker by walking onto it and throws it
    /// (fire): every cracker / hero sound per tick and the hero's state.</summary>
    [SkippableFact]
    public void C6_PickUpAndThrow()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch1CarpeRetractum", null, players: 3);
        var w = r.w;
        var lead = (HPHeroPawn)w.Level.PlayerHeroActor;
        int leadSlot = Enumerable.Range(0, 3).First(s => (r.host.ControllerOf(s) as KWHeroController)?.Pawn == lead);
        int partnerSlot = Enumerable.Range(0, 3).First(s => s != leadSlot && (r.host.ControllerOf(s) as KWHeroController)?.Pawn != null);
        foreach (int slot in new[] { leadSlot, partnerSlot })
        {
            var hero = (HPHeroPawn)((KWHeroController)r.host.ControllerOf(slot)).Pawn;
            var at = hero.Location + hero.Rotation.Vector() * 60f;
            var c = w.SpawnActor(typeof(WizardCracker), null, Name.None, at + new Vector(0f, 0f, 10f), hero.Rotation, null) as WizardCracker;
            c.bThrownByImp = true;
            c.SetCrackerParams(0f, 6f, 1f);
            c.SetPhysics(EPhysics.PHYS_Falling);
            c.OnEvent("thrown");
            int sounds = 0;
            var input = new DeviceInput[3];
            for (int t = 0; t < 60 * 8 && !c.bDeleteMe; t++)
            {
                input[slot] = default;
                if (t > 40 && hero.aHolding == null && t < 200) input[slot].aForward = 1f;
                if (hero.aHolding == c && t % 90 == 0) input[slot].Buttons = input[slot].Pressed = DeviceButtons.Fire;
                r.Step(input);
                foreach (var e in w.Events)
                    if ((e.Source == c || e.Source == hero) && (e.Kind == SimEventKind.PlaySound || e.Kind == SimEventKind.StopSound))
                    {
                        sounds++;
                        if (sounds < 80) _o.WriteLine($"slot {slot} {hero.ObjectName}: t{w.FrameCount} {e.Source.ObjectName} {e.Kind} {e.Asset} | cracker {c.Physics} ground {c.bOnGround} rel {c.bReleased} imp {c.bThrownByImp} owner {c.Owner?.ObjectName} amb {c.AmbientSound.Path}; hero {hero.GetStateName()} holding {hero.aHolding?.ObjectName}");
                    }
                if (t % 30 == 0) _o.WriteLine($"   t{w.FrameCount} cracker {c.Physics} ground {c.bOnGround} owner {c.Owner?.ObjectName} anim {c.AnimSequence} amb {c.AmbientSound.Path}; hero {hero.GetStateName()} holding {hero.aHolding?.ObjectName} anim {hero.AnimSequence}");
            }
            _o.WriteLine($"slot {slot}: {sounds} sounds, exploded {c.bDeleteMe}");
            if (!c.bDeleteMe) c.Destroy();
            r.Idle(60);
        }
    }
}
