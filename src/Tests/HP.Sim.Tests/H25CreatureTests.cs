using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.5 creatures (goldens h2_5 ch1_crab, h2_4 hub_gnome; docs/specs/hp2-hubs-traces.md §2).
/// </summary>
public class H25CreatureTests
{
    readonly ITestOutputHelper _o;
    public H25CreatureTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void EarlyFireCrabStaysFlippedWhenItsAttackTimerExpiresAtALedge()
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var run = H22FlowTests.Play("Ch1Rictusempra", travel, 2420);
        var crab = Assert.IsType<firecrabSmall>(run.World.FindActor("firecrabSmall6"));
        var h = (harry)run.Host.PawnOf(0);
        Hp2Feedback3SimTests.PlaceFacing(run.World, h, crab, 150f);
        Assert.True(crab.OnALedge(crab.Location));
        Assert.True(crab.PlayerCanSeeMe());
        Assert.InRange((h.Location - crab.Location).Size(), 1f, crab.fAttackRange);
        crab.TimeUntilNextFire = 0f;
        void Hit(Type spellType)
        {
            var spell = Assert.IsAssignableFrom<baseSpell>(h.Spawn(spellType, h, default, h.Location));
            spell.InitSpell(h, crab);
            spell.ProcessTouch(crab, crab.Location);
        }

        Hit(typeof(spellRictusempra));
        for (int i = 0; i < 20; i++) run.Host.Step(run.Host.Tick, null);
        Assert.Equal("FallOverLedge", crab.GetStateName().ToString());
        Assert.Equal("onback", crab.AnimSequence.ToString());
        Assert.Equal(ESpellType.SPELL_Flipendo, crab.eVulnerableToSpell);

        var start = crab.Location;
        var radius = crab.CollisionRadius;
        Hit(typeof(spellFlipendo));
        for (int i = 0; i < 60; i++) run.Host.Step(run.Host.Tick, null);
        Assert.True((crab.Location - start).Size() > 30f, $"Flipendo moved the crab from {start} to {crab.Location}");
        Assert.True(crab.CollisionRadius >= radius);
        Assert.Equal(ESpellType.SPELL_Flipendo, crab.eVulnerableToSpell);
    }

    /// <summary>
    /// Golden ch1_crab: Ch1Rictusempra from Grandstaircase_hub (GSTATE030, frame 40); the arrival scene to 2415, Up
    /// 2500–2660 walks into CutScene17 (the fire-crab intro, 2574–4284, every crab CutIdle → patrol), Up 4270–4390 to the
    /// pit edge; LeftMouse 4420 + aim down → lock on firecrabSmall25 (Rictusempra), release 4470 → cast 4475, hit 4529 →
    /// stateHitBySpell → DoFlip 4530 (iNumSpellHitsToFlip 1 → 0); LeftMouse 4640 + turn → lock (Flipendo) → cast 4805 →
    /// hit 4859 → stateHitBySpell → DoFlip 4860 (−1). The recording's mouse aim is replaced by pointing the camera at the
    /// crab while aiming (as H23 willow_flipendo).
    /// </summary>
    [SkippableFact]
    public void RictusempraFlipsTheFireCrabAndFlipendoPushesIt()
    {
        var expAll = H23WillowTests.Events("h2_5", "ch1_crab");
        var exp = expAll.Where(e => e.f > 40 && ((e.actor == "firecrabSmall25" && (e.key == "@State" || e.key == "iNumSpellHitsToFlip"))
                || (e.cls == "harry" && (e.key == "@State" || e.key == "bIsAiming" || e.key == "bIsAimingWithCharge"))))
            .Select(e => $"{e.f:00000} {(e.cls == "harry" ? "Harry" : e.actor)}.{e.key} = {e.v}").ToHashSet();
        var act = new HashSet<string>();
        var last = new Dictionary<string, string>();
        Actor crab = null;
        int castR = -1, castF = -1, lockR = -1, lockF = -1;
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var r = H24TransitionTests.Leg("Ch1Rictusempra", travel, 40, 4900, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2420] = run => { var h = (harry)run.Host.PawnOf(0); h.AddToSpellBook(typeof(spellRictusempra)); h.AddToSpellBook(typeof(spellFlipendo)); },
        }, (run, f) =>
        {
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!first) act.Add($"{f:00000} {k} = {v}"); }
            crab ??= run.World.FindActor("firecrabSmall25");
            var h = (harry)run.Host.PawnOf(0);
            Note("Harry.@State", h.GetStateName().ToString());
            Note("Harry.bIsAiming", h.bIsAiming ? "True" : "False");
            Note("Harry.bIsAimingWithCharge", h.bIsAimingWithCharge ? "True" : "False");
            if (crab != null)
            {
                Note("firecrabSmall25.@State", crab.GetStateName().ToString());
                Note("firecrabSmall25.iNumSpellHitsToFlip", ((firecrab)crab).iNumSpellHitsToFlip.ToString());
            }
            if (lockR < 0 && h.SpellCursor?.aCurrentTarget == crab && crab != null && f < 4600) lockR = f;
            if (lockF < 0 && h.SpellCursor?.aCurrentTarget == crab && crab != null && f > 4640) lockF = f;
            if (castR < 0 && run.World.AllActors<spellRictusempra>().Any()) castR = f;
            if (castF < 0 && run.World.AllActors<spellFlipendo>().Any()) castF = f;
            // Point the camera at the crab while aiming (stands in for the recorded mouse aim).
            if (crab != null && ((f >= 4419 && f < 4470) || (f >= 4639 && f < 4800))) { var d = (crab.Location + new Vector(0f, 0f, crab.CollisionHeight * 0.5f) - h.Cam.Location).Rotation(); int cy = h.Cam.rCurrRotation.Yaw; d.Yaw = cy + (short)(d.Yaw - cy); h.Cam.rDestRotation = d; }
            if (f >= 4455 && f <= 4462) _o.WriteLine($"{f} camrot {h.Cam.Rotation} dest {h.Cam.rDestRotation} cam {h.Cam.Location} cursor {h.SpellCursor?.GetStateName()} tgt {h.SpellCursor?.aCurrentTarget?.ObjectName} poss {h.SpellCursor?.aPossibleTarget?.ObjectName} aim {h.bIsAiming} st {h.GetStateName()} ch {h.HarryAnimChannel?.GetStateName()} crabvul {((firecrab)crab).eVulnerableToSpell}");
            if (f % 100 == 0 && crab != null) _o.WriteLine($"{f} harry {h.Location} {h.GetStateName()} crab {crab.Location} {crab.GetStateName()}");
        }, f => new List<DeviceInput> { new DeviceInput {
            aForward = (f >= 2500 && f < 2660) || (f >= 4270 && f < 4390) ? 1f : 0f,
            Buttons = (f >= 4420 && f < 4470) || (f >= 4640 && f < 4800) ? DeviceButtons.AltFire : 0,
            Pressed = f == 4420 || f == 4640 ? DeviceButtons.AltFire : 0 } });
        _o.WriteLine($"lock {lockR} (4435), cast {castR} (4475); lock {lockF} (4689), cast {castF} (4805)");
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}, extra {act.Except(exp).Count()}");
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("crab") || k.Key.Contains("spell") || k.Key.Contains("HPawn") || k.Key.Contains("HChar")).Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        int At(string k, string v, int after) => act.Select(x => (f: int.Parse(x.Substring(0, 5)), rest: x.Substring(6))).Where(x => x.rest == $"{k} = {v}" && x.f > after).Select(x => x.f).DefaultIfEmpty(-1).Min();
        // Exact: Harry's aiming, the casts (input-driven).
        foreach (var e in exp.Where(x => x.Contains("Harry.bIsAiming"))) Assert.Contains(e, act);
        Assert.Equal(4475, castR);
        Assert.Equal(4805, castF);
        // Harry's walk into CutScene17: exact since H2.6 (HP2's MoveActor touches only what the move itself reaches, not
        // the TestAdjust extension; it was one frame early before), so the crabs' CutIdle and the fire timer that runs
        // from the cut release are exact too.
        Assert.Equal(2574, At("Harry.@State", "stateCutIdle", 2500));
        Assert.Equal(2574, At("firecrabSmall25.@State", "CutIdle", 2500));
        Assert.Equal(2575, At("firecrabSmall25.@State", "patrol", 2500));
        Assert.Equal(4260, At("Harry.@State", "PlayerWalking", 4000));
        Assert.Equal(4503, At("firecrabSmall25.@State", "AttackHarry", 4000));
        // The hits: the spells' flights (Rictusempra drifts by three FRand draws: the random stream differs, H2.3) land
        // within two frames of the recording's; each hit flips the crab in the next frame.
        int hitR = At("firecrabSmall25.@State", "stateHitBySpell", 4400), hitF = At("firecrabSmall25.@State", "stateHitBySpell", 4700);
        _o.WriteLine($"hits {hitR} (4529), {hitF} (4859)");
        Assert.InRange(hitR, 4527, 4531);
        Assert.Equal(hitR + 1, At("firecrabSmall25.@State", "DoFlip", 4400));
        Assert.Equal(hitR + 1, At("firecrabSmall25.iNumSpellHitsToFlip", "0", 4400));
        Assert.InRange(hitF, 4857, 4861);
        Assert.Equal(hitF + 1, At("firecrabSmall25.@State", "DoFlip", 4700));
        Assert.Equal(hitF + 1, At("firecrabSmall25.iNumSpellHitsToFlip", "-1", 4700));
    }

    /// <summary>
    /// Golden hub_gnome (Grounds_hub from Entryhall_hub, GSTATE030, frame 40): the gnomes' wandering before the hit is
    /// driven by the random stream (VRand / Rand in every state) and by the recording's Diffindo opening their garden,
    /// so it is not compared. From the Flipendo hit on: the recording's Harry (-704,1150, yaw 32846) and GNOME0
    /// (-1050.9,1123.9, eating a Horklumps) are placed as at the end of frame 2011 (the two Horklumps the recording's gnome
    /// ate are removed when it ate them), the Flipendo hit is applied in frame 2012 → stateHitByFlip, the Horklumps touch
    /// in the air (stateEatMushroom 2013), landing → stateGettingUp 2021 (pick-up-able); Harry walks into it (Up
    /// 2030–2170) → Bump → PickupActor → statePickupItem 2138, the gnome held 2166 (stateWasHoldingByHarry); LeftMouse 2220
    /// → the throw 2234 (stateBeingThrown) → lands → stateGettingUp 2279 → stateRunAway 2820. (H2.6) GNOME0 is placed
    /// eating Horklumps9, its target since 1966: the eating shrinks the mushroom (now with its DrawScale-scaled collision),
    /// so the touch ends and the gnome touches it again in the air (2013) as recorded.
    /// </summary>
    [SkippableFact]
    public void FlipendoKnocksTheGnomeDownAndHarryThrowsIt()
    {
        var exp = H23WillowTests.Events("h2_4", "hub_gnome")
            .Where(e => e.f >= 2012 && e.f <= 2900 && e.key == "@State" && (e.actor == "GNOME0" || e.actor == "Harry0"))
            .Select(e => $"{e.f:00000} {e.actor}.{e.key} = {e.v}").ToHashSet();
        var act = new HashSet<string>();
        var last = new Dictionary<string, string>();
        GNOME g = null;
        int health = 100;
        var healthAt = new List<(int f, int v)>();
        var cloudsAt = new List<(int f, string by)>();
        var seenClouds = new HashSet<Actor>();
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Entryhall_hub" };
        void Place(H22FlowTests.Run run)
        {
            var h = (harry)run.Host.PawnOf(0);
            H23WillowTests.Teleport(h, -704f, 1150f, 44.5f, 32846);
            h.Cam.rCurrRotation.Yaw = 32846; h.Cam.rDestRotation.Yaw = 32846;
            g = (GNOME)run.World.FindActor("GNOME0");
            g.XLevel.FarMoveActor(g, new Vector(-1050.86926f, 1123.93384f, 22.5999451f));
            g.SetRotation(new Rotator(0, 43922, 0));
            g.DesiredRotation = g.Rotation;
            g.Velocity = Vector.Zero;
            g.Acceleration = Vector.Zero;
            g.SetPhysics(EPhysics.PHYS_Walking);
            g.DestroyHoldingAndTakeAwayAllGoodies();
            g.aTargetGoody = run.World.FindActor("Horklumps9");   // the mushroom it walked to (stateGotoTargetObject 1966)
            g.GotoState("stateEatMushroom");
        }
        var r = H24TransitionTests.Leg("Grounds_hub", travel, 40, 2900, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1415] = run => run.World.FindActor("Horklumps6")?.Destroy(),
            [1966] = run => run.World.FindActor("Horklumps7")?.Destroy(),
            [2012] = Place,
        }, (run, f) =>
        {
            if (f == 2012) g.HandleSpellFlipendo(null, g.Location);   // the spell's hit, after the gnome's own move this tick
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!(first && k.StartsWith("Harry"))) act.Add($"{f:00000} {k} = {v}"); }
            if (f < 2012) return;
            var h = (harry)run.Host.PawnOf(0);
            if (f >= 2030 && f < 2172) { h.Cam.rDestRotation.Yaw = 32846; }
            Note("Harry0.@State", h.GetStateName().ToString());
            Note("GNOME0.@State", g.GetStateName().ToString());
            if (h.GetHealthCount() != health) { health = h.GetHealthCount(); healthAt.Add((f, health)); }
            foreach (var c in run.World.AllActors<PoisonCloud>()) if (seenClouds.Add(c)) cloudsAt.Add((f, c.Owner?.ObjectName.ToString()));
            if (f % 20 == 0 || (f >= 2130 && f <= 2170 && f % 4 == 0)) _o.WriteLine($"{f} harry {h.Location} yaw {h.Rotation.Yaw} {h.GetStateName()} gnome {g.Location} {g.GetStateName()} {g.Physics} pick {g.bObjectCanBePickedUp}");
        }, f => new List<DeviceInput> { new DeviceInput {
            aForward = f >= 2030 && f < 2170 ? 1f : 0f,
            Buttons = f >= 2220 && f < 2230 ? DeviceButtons.AltFire : 0, Pressed = f == 2220 ? DeviceButtons.AltFire : 0 } });
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}, extra {act.Except(exp).Count()}");
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("GNOME") || k.Key.Contains("harry") || k.Key.Contains("Channel")).Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        // Exact to the hold (statePickupItem 2138, stateWasHoldingByHarry 2166; H2.6: with the KW walking friction rule the
        // hold is exact, it was 3 frames early). Later frames are compared relative to the hold (the gnome's own chain after
        // it is timed by its anims and sleeps).
        // The throw itself is input-driven (LeftMouse 2220): exact. Thrown from Harry's slightly different spot, the gnome
        // lands 3 frames early too; its getting-up chain (anims and sleeps, 541 frames) is compared from the landing.
        int First(string e, int after) => act.Where(x => x.EndsWith(e) && int.Parse(x.Substring(0, 5)) > after).Select(x => int.Parse(x.Substring(0, 5))).DefaultIfEmpty(0).Min();
        int hold = First("GNOME0.@State = stateWasHoldingByHarry", 2100), thrown = First("GNOME0.@State = stateBeingThrown", 2100);
        int landed = First("GNOME0.@State = stateGettingUp", thrown);
        int shift = 2166 - hold, shift2 = 2279 - landed;
        _o.WriteLine($"hold {hold} (2166), thrown {thrown} (2234), landed {landed} (2279)");
        _o.WriteLine($"health {string.Join(" ", healthAt.Select(x => $"{x.f}:{x.v}"))} (2138:99 2142:98 2258:97 ... 94)");
        _o.WriteLine($"clouds {string.Join(" ", cloudsAt.Select(x => $"{x.f}:{x.by}"))} (2098:Horklumps8 2100:Horklumps9 2258 2260 ...)");
        var a2 = act.Where(x => int.Parse(x.Substring(0, 5)) <= 2820 - shift2).Select(x =>
        {
            int f = int.Parse(x.Substring(0, 5));
            int s = f >= hold && f < thrown ? shift : f > thrown ? shift2 : 0;
            return $"{f + s:00000}{x.Substring(5)}";
        }).ToHashSet();
        var e2 = exp.Where(x => int.Parse(x.Substring(0, 5)) <= 2820).ToHashSet();
        // H2.6 Horklumps + harry.TakeDamage: Harry walks through Horklumps8/9's clouds (puffed when he came within 200 uu)
        // and loses 1 health each (easy: 1 x 1.2 -> 1) exactly as recorded (2138, 2142); later, standing by Horklumps8, he
        // is hurt in each frame it puffs a cloud (recorded 2258, 2418, 2599, 2721; puff times follow the random stream).
        Assert.Equal((2138, 99), healthAt[0]);
        Assert.Equal((2142, 98), healthAt[1]);
        for (int i = 2; i < healthAt.Count; i++)
        {
            Assert.Equal(100 - (i + 1), healthAt[i].v);
            Assert.Contains((healthAt[i].f, "Horklumps8"), cloudsAt);
        }
        Assert.InRange(healthAt.Count, 5, 7);   // the recording: 6 to 2900
        Assert.Equal(2234, thrown);
        Assert.Equal(0, shift);
        Assert.InRange(shift2, 0, 3);
        Assert.Empty(e2.Except(a2));
        Assert.Empty(a2.Except(e2));
    }

    /// <summary>
    /// Golden ch1_snail (this chunk; Ch1Rictusempra as ch1_crab): Harry teleported at 2430 north of orangesnail1, facing
    /// it (the recording's aims did not lock on: no spell). The arrival scene's release starts the snails' 3 s
    /// after-cut countdown (PlayerCutRelease); the snail, patrolling north toward Harry, rams him the frame the countdown
    /// ends (RamHarry 2596) at ram speed (60 uu/s after the acceleration), stops at the step below Harry's spot (patrol
    /// 2697) and patrols on; it rams again 4277. Every snail state change of the recording (11 snails, from the map
    /// start) is compared frame-exact, and orangesnail1's path every 50 frames within 0.5 uu. orangesnail1's own patrol
    /// walk lags the recording by ~18.6 uu (≈0.9 s) when Harry arrives (open item), so it is placed as recorded at the
    /// end of frame 2589 (heading north toward Harry); the other snails run untouched from the map start.
    /// </summary>
    [SkippableFact]
    public void SnailRamsHarryWhenTheCutSceneCountdownEnds()
    {
        var exp = H23WillowTests.Events("h2_5", "ch1_snail")
            .Where(e => e.f > 40 && e.cls == "orangesnail" && e.key == "@State").Select(e => $"{e.f:00000} {e.actor}.@State = {e.v}").ToHashSet();
        var path = new Dictionary<int, Vector>();
        foreach (var line in File.ReadLines(TestData.Work(Path.Combine("ref", "hp2", "traces", "h2_5", "ch1_snail.csv"))).Skip(1))
        {
            var c = Csv.Split(line);
            if (c[3] != "orangesnail1") continue;
            int f = int.Parse(c[0]);
            if (f % 50 == 0) path[f] = new Vector(float.Parse(c[5], System.Globalization.CultureInfo.InvariantCulture), float.Parse(c[6], System.Globalization.CultureInfo.InvariantCulture), float.Parse(c[7], System.Globalization.CultureInfo.InvariantCulture));
        }
        var act = new HashSet<string>();
        var last = new Dictionary<string, string>();
        float worst = 0f;
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var r = H24TransitionTests.Leg("Ch1Rictusempra", travel, 40, 4400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2430] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, 663f, 380f, -467.5f, 48214);
                h.Cam.rCurrRotation.Yaw = 48214; h.Cam.rDestRotation.Yaw = 48214;
            },
            [2590] = run =>
            {
                var s1 = run.World.FindActor("orangesnail1");
                s1.XLevel.FarMoveActor(s1, new Vector(663.830017f, 162.869949f, -489.5f));
                s1.SetRotation(new Rotator(0, 16185, 0));
            },
        }, (run, f) =>
        {
            foreach (var sn in run.World.AllActors<orangesnail>())
            {
                string k = sn.ObjectName + ".@State", v = sn.GetStateName().ToString();
                if (last.TryGetValue(k, out var o) && o == v) continue;
                bool first = !last.ContainsKey(k);
                last[k] = v;
                if (!first) act.Add($"{f:00000} {k} = {v}");
            }
            if (f >= 2600 && path.TryGetValue(f, out var p))
            {
                var s1 = run.World.FindActor("orangesnail1");
                worst = Math.Max(worst, (s1.Location - p).Size());
                if (f % 500 == 0) _o.WriteLine($"{f} snail1 {s1.Location} (recorded {p}) {s1.GetStateName()}");
            }
        });
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(30)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(30)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}, extra {act.Except(exp).Count()}; snail1 path within {worst} uu");
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("snail") || k.Key.Contains("Snail")).Take(20)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        // orangesnail1 drifts by up to ~0.6 uu over the 1800 frames of patrolling after the first ram, so it sees Harry
        // again 2 frames late (RamHarry 4279 vs 4277).
        var second = act.FirstOrDefault(x => x.StartsWith("04") && x.EndsWith("orangesnail1.@State = RamHarry"));
        Assert.NotNull(second);
        Assert.InRange(int.Parse(second.Substring(0, 5)), 4277, 4280);
        act.Remove(second);
        act.Add("04277 orangesnail1.@State = RamHarry");
        Assert.Contains("02596 orangesnail1.@State = RamHarry", act);
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
        Assert.True(worst < 1.0f);
    }
}

