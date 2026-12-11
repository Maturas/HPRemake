using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Game.HP3.Automation;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content11 (H3.20): HP3_Adv5Shack (the Shrieking Shack, GState085, from 8180BuckExecuted on HP3_BuckyExecuted) —
/// Harry and Hermione through the rooms under the Whomping Willow: the charmed skeletons (combined casts), the padlocks,
/// the salamanders, the Draconifors statues and the final puzzle, on to HP3_WhompingWillow.
/// </summary>
public class Hp3ShackTests
{
    readonly ITestOutputHelper _o;
    public Hp3ShackTests(ITestOutputHelper o) { _o = o; }

    internal static Run Start(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_Adv5Shack", "GSTATE085");

    /// <summary>Probe (HP_PROBE=1): the map's gameplay actors (PROBE_CLASSES) after the intro, with their fields;
    /// PROBE_SECONDS idles first.</summary>
    [SkippableFact]
    public void Shack_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Environment.GetEnvironmentVariable("PROBE_MAP") is string pm ? Hp3InsideHubTests.StartMap(_o, pm, Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE085") : Start(_o);
        r.Idle(60 * int.Parse(Environment.GetEnvironmentVariable("PROBE_SECONDS") ?? "0"));
        var classes = (Environment.GetEnvironmentVariable("PROBE_CLASSES") ?? "CharmedSkeleton,Counter,Dispatcher,CompanionTrigger,CompanionCorral,CompanionSpellTrigger,Trigger,SpellTrigger,Mover,KWMover,ElevatorMover,ElevatorTrigger,AlohomoraPadLock,KWBlockingVolume,CutSceneTrigger,DraconiforsTorch,DraconisforsPerch,SalamanderBase,Salamander,HPScriptedSequence,RictusempraTrigger,SpongifyPad,TriggeredCondition,ChangeLevelTrigger,AutoDoor,Door,TelePit,SpawnThingy,MaterialTrigger").Split(',');
        var tags = Environment.GetEnvironmentVariable("PROBE_TAGS")?.Split(',');
        var group = Environment.GetEnvironmentVariable("PROBE_GROUP");
        if (group != null)
            foreach (var a in r.w.Actors.Where(a => a != null && a.Group.ToString().Split(',').Contains(group)).OrderBy(a => a.GetType().Name).ThenBy(a => a.ObjectName.ToString()))
            {
                _o.WriteLine($"G coll {a.bCollideActors} r {a.CollisionRadius} h {a.CollisionHeight} {(a.bInCurrentGameState ? "" : "(other state) ")}{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} state {a.GetStateName()} at {a.Location}:{Hp3LibraryTests.Fields(a)}");
                if (a is HP.Game.HP3.GamePlay.ScriptedSequence ss && ss.Actions != null)
                    for (int i = 0; i < ss.Actions.Count; i++)
                    {
                        var act = ss.Actions[i];
                        var fs = act == null ? "" : string.Join(" ", act.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Select(f => (f.Name, v: f.GetValue(act))).Where(x => x.v != null && !(x.v is bool b && !b) && !(x.v is float fl && fl == 0f) && !(x.v is int n && n == 0)).Select(x => $"{x.Name}={x.v}"));
                        _o.WriteLine($"    action {i}: {act?.GetType().Name} {fs}");
                    }
            }
        if (tags != null)
            foreach (var a in r.w.Actors.Where(a => a != null))
            {
                string f = Hp3LibraryTests.Fields(a);
                if (tags.Any(t => a.Tag == t || a.Event == t || f.Contains(t)))
                    _o.WriteLine($"T coll {a.bCollideActors} r {a.CollisionRadius} h {a.CollisionHeight} type {(a as Trigger)?.TriggerType} {(a.bInCurrentGameState ? "" : "(other state) ")}{a.GetType().Name} {a.ObjectName} group {a.Group} tag {a.Tag} event {a.Event} state {a.GetStateName()} at {a.Location}:{f}");
            }
        if (classes.Contains("*"))
            foreach (var g in r.w.Actors.Where(a => a != null && a.bInCurrentGameState).GroupBy(a => a.GetType().Name).OrderBy(g => g.Key)) _o.WriteLine($"class {g.Key} x{g.Count()}");
        foreach (var a in r.w.Actors.Where(a => a != null && a.bInCurrentGameState && classes.Contains(a.GetType().Name)).OrderBy(a => a.GetType().Name).ThenBy(a => a.ObjectName.ToString()))
            _o.WriteLine($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} state {a.GetStateName()} at {a.Location} groups {a.Group}:{Hp3LibraryTests.Fields(a)}");
        _o.WriteLine($"hero {r.Where}; unported: {string.Join(", ", HP.Game.HP3.Unported.Calls().Select(kv => $"{kv.Key}x{kv.Value}"))}");
    }

    /// <summary>The side-step input while dodging: the 200-tick clock, or (<see cref="Run.SmartStrafe"/>, set for room G's
    /// skeleton waves) a side kept until the hero has been nearly still for 8 ticks or 150 ticks have passed. H3.29: the
    /// flag and the strafe's side and clocks are the run's (they were thread statics, carried from earlier tests).</summary>
    static float Strafe(Run r)
    {
        if (!r.SmartStrafe) return (((int)(r.w.Level.TimeSeconds * 60f) / 200) % 2 == 0) ? 1f : -1f;
        var h = r.Hero;
        r.StrafeStuck = h != null && h.Velocity.Size2D() < 60f ? r.StrafeStuck + 1 : 0;
        if (r.StrafeStuck >= 8 || ++r.StrafeSince >= 150) { r.StrafeDir = -r.StrafeDir; r.StrafeStuck = 0; r.StrafeSince = 0; }
        return r.StrafeDir;
    }

    /// <summary>Aims at <paramref name="target"/> by input while strafing side to side (dodging thrown bones): Fire held
    /// from tick 25; returns the locked target once the cursor has one, then keeps holding for <paramref name="hold"/>
    /// ticks and releases (the cast). Null when nothing locked within 240 ticks.</summary>
    static string _lastHer;
    internal static Actor AimHoldStrafe(Run r, Actor target, int hold = 130)
    {
        var c = r.controller;
        Actor locked = null;
        int held = 0;
        bool HerReady() => Mate(r) is Pawn hp && hp.Controller is HPCompanionController hcc && hcc.GetStateName() == "stateCOCSTCast" && hcc.aCompanionCastTarget == target;
        for (int i = 0; i < 480 && !(held >= hold || (held >= 20 && HerReady() && target is CompanionSpellTrigger) || (held >= 12 && !(target is CompanionSpellTrigger))); i++)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - c.vCameraStart()).Rotation();
            float strafe = Strafe(r);
            r.Step(new[] { new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 3000f, -1f, 1f),
                aStrafe = strafe,
                Buttons = i >= 25 ? DeviceButtons.Fire : DeviceButtons.None,
            } });
            if (locked == null && (c.Cursor as SpellCursor)?.aCurrentTarget == target) locked = target;
            if (Environment.GetEnvironmentVariable("HP_TRACE_HER") == "1" && Mate(r) is Pawn hh && hh.Controller is HPCompanionController hc && hc.GetStateName().ToString() != _lastHer) { _lastHer = hc.GetStateName().ToString(); r.o.WriteLine($"   t{r.w.Level.TimeSeconds:0.00} her {_lastHer} target {hc.aCompanionCastTarget?.ObjectName} cursor {(c.Cursor as SpellCursor)?.aCurrentTarget?.ObjectName} dist {(hh.Location - r.Hero.Location).Size2D():0} lead {hc.LeadChar?.ObjectName} aiming {(r.Hero as HPCharacter)?.IsAimingOrCasting()}"); }
            bool on = (c.Cursor as SpellCursor)?.aCurrentTarget == target;
            held = on ? held + 1 : 0;
            if (locked == null && i >= 240) break;
        }
        r.Step(null);   // release: the cast
        return locked;
    }

    /// <summary>Fire pits and their salamanders by input while strafing (dodging the spit): Glacius on each burning pit,
    /// then each salamander frozen (Glacius) and broken (Rictusempra), until <paramref name="done"/> or the pits are gone.</summary>
    internal static void ClearPitsStrafing(Run r, Func<bool> done, params string[] pitNames)
    {
        var pits = pitNames.Select(n => (SalamanderBase)r.w.FindActor(n)).ToList();
        int misses = 0;
        for (int round = 0; round < 60 && !done() && pits.Any(p => !p.bDeleteMe); round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            Actor target = pits.FirstOrDefault(p => !p.bDeleteMe && p.IsInState("Burning"));
            target ??= r.w.Actors.OfType<Salamander>().Where(s => !s.bDeleteMe && pits.Contains(s.HomeBase) && !s.IsInState("Break") && !s.IsInState("Spawning"))
                .OrderBy(s => (s.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (target == null) { r.Idle(30); continue; }
            float reach = (target as HPPawn)?.fMaxDistanceForReaction ?? 0f;
            if (reach > 0f && (target.Location - r.Hero.Location).Size() > reach - 60f) Hp3GlaciusTests.Approach(r, target, reach - 120f);
            var locked = AimHoldStrafe(r, target, 12);
            if (locked == null && r.Hero != null) { r.o.WriteLine($"  no lock on {target.ObjectName} from {r.Hero.Location}: walking closer"); WalkNear(r, target.Location, Math.Max(200f, (reach > 0f ? reach : 600f) - 150f), $"near {target.ObjectName}", skip: (misses++ % 4)); }
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} pits: cast at {target.ObjectName} ({target.GetStateName()}) locked {locked?.ObjectName}; health {r.Hero?.Health}; pits {string.Join(",", pits.Select(p => p.ObjectName + ":" + (p.bDeleteMe ? "gone" : p.GetStateName().ToString())))}");
            for (int k = 0; k < 40 && !done(); k++)
                r.Step(new[] { new DeviceInput { aStrafe = Strafe(r) } });
        }
    }

    /// <summary>When another standing skeleton is within 25° of <paramref name="s"/> as the hero sees them, side-steps
    /// (by input, up to 1.5 s) so the cursor does not flip between their targets.</summary>
    static void SeparateFromOthers(Run r, CharmedSkeleton s)
    {
        for (int i = 0; i < 90; i++)
        {
            var hero = r.Hero;
            if (hero == null) return;
            var d = s.Location - hero.Location; d.Z = 0f;
            float worst = 180f; CharmedSkeleton near = null;
            foreach (var o in r.w.Actors.OfType<CharmedSkeleton>())
            {
                if (o == s || o.bDeleteMe || o.aCompanionSpellTrigger?.bProjTarget != true) continue;
                var e = o.Location - hero.Location; e.Z = 0f;
                float ang = (float)(Math.Acos(Math.Clamp((d.X * e.X + d.Y * e.Y) / Math.Max(1f, d.Size2D() * e.Size2D()), -1f, 1f)) * 180 / Math.PI);
                if (ang < worst) { worst = ang; near = o; }
            }
            if (near == null || worst >= 25f) return;
            var e2 = near.Location - hero.Location;
            float cross = d.X * e2.Y - d.Y * e2.X;
            var cam = r.controller.rCameraRot();
            var aim = (s.Location - r.controller.vCameraStart()).Rotation();
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 3000f, -1f, 1f), aStrafe = cross > 0 ? 1f : -1f } });
        }
    }

    /// <summary>Idles (strafing) until Hermione is out of her cast states and near the hero (at most 5 s).</summary>
    static void WaitHermione(Run r)
    {
        var her = Mate(r);
        for (int i = 0; i < 300; i++)
        {
            if (her == null || her.Controller == null || (her.Controller == null || r.Hero == null || !her.Controller.GetStateName().ToString().StartsWith("stateCOCST") && (her.Location - r.Hero.Location).Size2D() < 220f)) return;
            r.Step(new[] { new DeviceInput { aStrafe = Strafe(r) } });
        }
    }

    /// <summary>Waits for the skeleton to stand up, then fights it by input: lock on its embedded companion target,
    /// hold the cast while Hermione readies hers, release; until it is dead (stateDead or destroyed).</summary>
    internal static void FightSkeleton(Run r, CharmedSkeleton s, int rounds = 12)
    {
        for (int round = 0; round < rounds && !SkelDead(s); round++) FightRound(r, s, round);
        Assert.True(SkelDead(s), $"{s.ObjectName} should be defeated: {s.GetStateName()}; {r.Where}");
    }

    static bool SkelDead(CharmedSkeleton s) => s.bDeleteMe || s.IsInState("stateDead") || (s.IsInState("stateShatter") && s.bFatalShatter);

    /// <summary>Idles by input while strafing side to side (dodging thrown bones).</summary>
    static void Dodge(Run r, int ticks, Func<bool> until)
    {
        for (int i = 0; i < ticks && !until(); i++)
            r.Step(new[] { new DeviceInput { aStrafe = Strafe(r) } });
    }

    /// <summary>hp3content12: a skeleton wave by input — each round fights the nearest standing skeleton of the wave
    /// (the others throw at the hero meanwhile, so the near one goes first), dodging while it waits.</summary>
    internal static void FightWave(Run r, params string[] names)
    {
        var wave = names.Select(n => Skel(r, n)).ToList();
        for (int round = 0; round < 12 * wave.Count && wave.Any(s => !SkelDead(s)); round++)
        {
            Dodge(r, 60 * 8, () => r.Hero == null || wave.Any(s => !SkelDead(s) && s.aCompanionSpellTrigger?.bProjTarget == true && (s.IsInState("StateActive") || s.IsInState("stateStartAttack"))) || wave.All(SkelDead));
            var next = wave.Where(s => !SkelDead(s) && s.aCompanionSpellTrigger?.bProjTarget == true).OrderBy(s => (s.Location - r.Hero.Location).Size2D()).FirstOrDefault();
            if (next == null) continue;
            FightRound(r, next, round, dodge: true);
        }
        Assert.True(wave.All(SkelDead), $"the wave {string.Join(",", names)} should be defeated: {string.Join(", ", wave.Select(s => s.ObjectName + ":" + s.GetStateName()))}; {r.Where}");
    }

    /// <summary>One round on a skeleton: wait for it to stand, lock on its embedded companion target, hold the cast while
    /// the companion readies hers, release, wait for the result (dodging when <paramref name="dodge"/>).</summary>
    static void FightRound(Run r, CharmedSkeleton s, int round, bool dodge = false)
    {
        bool Dead() => SkelDead(s);
        {
            Func<bool> ready = () => Dead() || (s.aCompanionSpellTrigger?.bProjTarget == true && KWCutScene.Playing(r.w) == null && (s.IsInState("StateActive") || s.IsInState("stateStartAttack")));
            if (dodge) Dodge(r, 60 * 8, ready); else r.Idle(60 * 8, ready);
            if (Dead()) return;
            var trig = s.aCompanionSpellTrigger;
            if (trig != null && (trig.Location - r.Hero.Location).Size2D() > 700f) Hp3GlaciusTests.Approach(r, s, 600f);
            SeparateFromOthers(r, s);
            WaitHermione(r);
            var locked = AimHoldStrafe(r, trig);
            if (locked == null && r.Hero != null && !Dead()) WalkNear(r, s.Location, 360f, $"closer to {s.ObjectName}", 60 * 6, skip: round % 3);
            if (Environment.GetEnvironmentVariable("HP_TRACE_HER") == "1")
                for (int k = 0; k < 90; k++)
                {
                    foreach (var sp in r.w.Actors.OfType<baseSpell>().Where(x => !x.bDeleteMe))
                        r.o.WriteLine($"    t{r.w.Level.TimeSeconds:0.00} spell {sp.ObjectName} {sp.GetType().Name} {sp.GetStateName()} at {sp.Location} tgt {sp.TargetActor?.ObjectName} caster {sp.spellCaster?.ObjectName} trig at {trig.Location} coll {trig.bCollideActors} r {trig.CollisionRadius}/{trig.CollisionHeight}");
                    r.Step(null);
                }
            Func<bool> result = () => Dead() || s.IsInState("stateLoseArm") || s.IsInState("stateShatter");
            if (dodge) Dodge(r, 60 * 3, result); else r.Idle(60 * 3, result);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} round {round} on {s.ObjectName}: locked {locked?.ObjectName}, {s.GetStateName()} fatal {s.bFatalShatter} arm {!s.bMissingArm}; trig main {trig?.MainPlayerActivateTime:0.0} comp {trig?.CompanionActivateTime[0]:0.0}/{trig?.CompanionActivateTime[1]:0.0} lead {(r.Hero as KWPawn)?.TrailingChar[0]?.ObjectName}/{(r.Hero as KWPawn)?.TrailingChar[1]?.ObjectName}; {r.Where} health {r.Hero?.Health}; {Her(r)}");
        }
    }

    /// <summary>Room A by input: the stairs (8605), the first skeleton (8610: RmA_skel_01, combined casts) → the bars
    /// open (RmA_Bars03_Mvr).</summary>
    internal static void RoomA1(Run r)
    {
        Assert.True(r.Played("8600ADV5INTRO"), $"8600ADV5INTRO should play: {r.Where}");
        var stairs = r.w.FindActor("CutSceneTrigger9");
        Hp3GlaciusTests.WalkTo(r, stairs.Location, "reach the stairs", () => r.Played("8605ADV5stairs"), 60 * 25);
        r.WaitScenes();
        var skelTrig = r.w.FindActor("CutSceneTrigger1");
        Hp3GlaciusTests.WalkTo(r, skelTrig.Location, "enter the first fight", () => r.Played("8610ADV5IntroSkele"), 60 * 35);
        r.WaitScenes();
        var skel = Assert.IsType<CharmedSkeleton>(r.w.FindActor("CharmedSkeleton8"));
        r.o.WriteLine($"after 8610: {r.Where}; skel {skel.GetStateName()} at {skel.Location}; Hermione {r.w.FindActor("Hermione0")?.Location} lead {(r.Hero as KWPawn)?.IsLeadChar()}");
        FightSkeleton(r, skel);
        WaitMovers(r, "RmA_Bars03_Mvr");
    }

    /// <summary>Idles until every mover with <paramref name="tag"/> has been triggered and stopped (at most 10 s).</summary>
    internal static void WaitMovers(Run r, string tag, int ticks = 600)
    {
        var movers = r.w.Actors.OfType<Mover>().Where(m => m.Tag == tag).ToList();
        Assert.NotEmpty(movers);
        r.Idle(ticks, () => movers.All(m => m.KeyNum != 0 && !m.bInterpolating) || movers.All(m => m.PrevKeyNum != m.KeyNum ? false : m.KeyNum != 0 && !m.bInterpolating));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} movers {tag}: {string.Join(", ", movers.Select(m => $"{m.ObjectName} key {m.KeyNum} moving {m.bInterpolating}"))}");
    }

    /// <summary>A combined cast by input at a CompanionSpellTrigger (with Hermione): approach within its reaction
    /// distance, lock on, hold while she readies her cast, release; until <paramref name="done"/>.</summary>
    internal static void CompanionCast(Run r, string trigName, Func<bool> done, int rounds = 6, float stand = 0f, Vector? spot = null)
    {
        var trig = Assert.IsType<CompanionSpellTrigger>(r.w.FindActor(trigName));
        int misses = 0;
        for (int round = 0; round < rounds && !done(); round++)
        {
            r.Idle(60 * 4, () => KWCutScene.Playing(r.w) == null && trig.bProjTarget);
            float reach = stand > 0f ? stand : trig.fMaxDistanceForReaction > 0f ? trig.fMaxDistanceForReaction - 100f : 450f;
            if (spot is Vector at) { if ((at - r.Hero.Location).Size2D() > 100f) WalkNear(r, at, 120f, $"to the spot for {trigName}", skip: round); }
            else if ((trig.Location - r.Hero.Location).Size2D() > reach || misses > 0 || round > 0) WalkNear(r, trig.Location, reach, $"near {trigName}", skip: (misses + round) * 3);
            // Hermione joins a cast from her trailing states, near the hero.
            var her = Mate(r);
            r.Idle(60 * 5, () => her == null || (her.Controller == null || r.Hero == null || !her.Controller.GetStateName().ToString().StartsWith("stateCOCST") && (her.Location - r.Hero.Location).Size2D() < 220f));
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, trig);
            if (locked == null) misses++;
            if (locked == null && r.controller.Cursor is Actor cur) r.o.WriteLine($"  no lock: cursor {cur.GetType().Name} {cur.GetStateName()} at {cur.Location} cam {r.controller.vCameraStart()} {r.controller.rCameraRot()}:{Hp3LibraryTests.Fields(cur)}");
            Hp3InsideHubTests.HoldAim(r, trig, 100);
            r.Idle(60 * 3, done);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast {round} at {trigName} ({trig.vulnerableToClass?.Name}): locked {locked?.ObjectName} done {done()}; main {trig.MainPlayerActivateTime:0.0} comp {trig.CompanionActivateTime[0]:0.0}; trig {trig.GetStateName()} proj {trig.bProjTarget} coll {trig.bCollideActors} active {trig.bInitiallyActive}; hero {r.Hero?.GetStateName()} cursor {(r.controller.Cursor as SpellCursor)?.aCurrentTarget?.ObjectName}; {r.Where}; {Her(r)}");
        }
        Assert.True(done(), $"the combined cast at {trigName} should work: {r.Where}");
    }

    /// <summary>Walks by input (grid route) to the nearest reachable floor point within <paramref name="reach"/> (2D) of
    /// <paramref name="target"/> (rings of 16 directions from 80 UU out).</summary>
    internal static void WalkNear(Run r, Vector target, float reach, string what, int ticks = 60 * 40, int skip = 0, bool nudged = false)
    {
        var hero = r.Hero;
        // A start cell the planner cannot leave (the hero pressed against a pawn or a mover's edge): a short walk toward
        // the target first.
        if (!nudged && Hp3GridRoute.Find(hero, hero.Location, hero.Location + new Vector(48f, 0f, 0f), 16f, 300f, 2000) == null
            && Hp3GridRoute.LastFailure.StartsWith("explored 1 "))
        {
            var start = hero.Location;
            for (int i = 0; i < 120 && (hero.Location - start).Size2D() < 40f; i++)
            {
                int phase = i / 30;   // forward, back, left, right; a hop at each change
                r.Step(new[] { new DeviceInput { aForward = phase == 0 ? 1f : phase == 1 ? -1f : 0f, aStrafe = phase == 2 ? -1f : phase == 3 ? 1f : 0f,
                    Buttons = i % 30 == 0 ? DeviceButtons.Jump : DeviceButtons.None, Pressed = i % 30 == 0 ? DeviceButtons.Jump : DeviceButtons.None } });
            }
            r.o.WriteLine($"  nudged from {start} to {hero.Location}");
            WalkNear(r, target, reach, what, ticks, skip, true);
            return;
        }
        var goals = new List<Vector>();
        for (float rad = 80f; rad <= reach - 20f; rad += 60f)
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8;
                goals.Add(new Vector(target.X + (float)Math.Cos(a) * rad, target.Y + (float)Math.Sin(a) * rad, hero.Location.Z));
            }
        foreach (var g in goals.OrderBy(g => (g - hero.Location).Size2D()))
        {
            var route = Hp3GridRoute.Find(hero, hero.Location, g, 16f, 300f, 400000);
            if (route == null) r.o.WriteLine($"  no route to {g}: {Hp3GridRoute.LastFailure}");
            if (route == null) continue;
            if (skip-- > 0) continue;
            r.o.WriteLine($"route {what}: {string.Join(" ", route.Select(v => FormattableString.Invariant($"({v.X:0},{v.Y:0},{v.Z:0})")))}");
            r.WalkUntil(ticks, what, () => (target - r.Hero.Location).Size2D() < reach && (g - r.Hero.Location).Size2D() < 40f, Hp3GridRoute.Waypoints(route));
            return;
        }
        foreach (var m in r.w.Actors.OfType<Mover>().Where(m => (m.Location - hero.Location).Size() < 2500f))
            r.o.WriteLine($"  mover {m.ObjectName} {m.GetType().Name} tag {m.Tag} key {m.KeyNum}/{m.NumKeys} moving {m.bInterpolating} at {m.Location} state {m.GetStateName()}");
        foreach (var top in new[] { -950f, -800f, -650f })
        { r.o.WriteLine($"top {top}"); Heights(r, Math.Min(hero.Location.X, target.X) - 100f, Math.Min(hero.Location.Y, target.Y) - 200f, Math.Max(hero.Location.X, target.X) + 100f, Math.Max(hero.Location.Y, target.Y) + 200f, 48f, top); }
        Assert.Fail($"no route {what}: {r.Where}");
    }

    /// <summary>Debug: floor heights (a downward box trace with the hero's extent) on a grid.</summary>
    internal static void Heights(Run r, float x0, float y0, float x1, float y1, float step, float top)
    {
        var hero = r.Hero;
        var ext = new Vector(hero.CollisionRadius, hero.CollisionRadius, hero.CollisionHeight);
        for (float y = y0; y <= y1; y += step)
        {
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"y{y,6:0}:"));
            for (float x = x0; x <= x1; x += step)
            {
                r.w.SingleLineCheck(out var hit, hero, new Vector(x, y, top - 3000f), new Vector(x, y, top), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                sb.Append(hit.Time < 1f ? FormattableString.Invariant($" {hit.Location.Z,5:0}") : "     .");
            }
            r.o.WriteLine(sb.ToString());
        }
        r.o.WriteLine("x:      " + string.Join("", Enumerable.Range(0, (int)((x1 - x0) / step) + 1).Select(i => FormattableString.Invariant($" {x0 + i * step,5:0}"))));
    }

    /// <summary>The other hero of the pair (Hermione while the player leads Harry, Harry while the player leads Hermione).</summary>
    static Pawn Mate(Run r) => r.w.FindActor(r.Hero?.ObjectName.ToString() == "Hermione0" ? "harry1" : "Hermione0") as Pawn;

    static string Her(Run r) { var h = Mate(r); return $"mate {h?.ObjectName} {h?.Location} {h?.GetStateName()} ctrl {h?.Controller?.GetStateName()}"; }

    static CharmedSkeleton Skel(Run r, string name) => Assert.IsType<CharmedSkeleton>(r.w.FindActor(name));

    /// <summary>Room A after the first skeleton: Trigger5 (RmA_Encntr2: the bars close, two skeletons, 8611), both
    /// defeated → RmA_2Skel_Disp; the padlocked door (RmA_CompLock_Trig with Hermione); the stairs' combined cast
    /// (RmA_Stairs_CompTrig_01: the stairs rise, two more skeletons) → RmA_SkelWave_Disp.</summary>
    internal static void RoomA2(Run r)
    {
        var enc = r.w.FindActor("Trigger5");
        Hp3GlaciusTests.WalkTo(r, enc.Location, "the second encounter", () => r.Played("8611ADV5IntroSkele2"), 60 * 40);
        r.WaitScenes();
        FightSkeleton(r, Skel(r, "CharmedSkeleton17"));
        FightSkeleton(r, Skel(r, "CharmedSkeleton16"));
        CompanionCast(r, "CompanionSpellTrigger1", () => r.w.FindActor("AlohomoraPadLock7")?.GetStateName() != "stateStart");
        r.Idle(60 * 4);
        foreach (var t in new[] { "RmA_CompLock_Mvr_01", "RmA_CompLock_Mvr_02", "RmA_CompLock_Mvr_03" }) WaitMovers(r, t);
        // The two chocolate frogs behind the padlocked door (8616ADV5ChocoFrog): health back.
        foreach (var frogName in new[] { "ChocolateFrog0", "ChocolateFrog6" })
        {
            var frog = r.w.FindActor(frogName);
            if (frog == null || frog.bDeleteMe) continue;
            WalkNear(r, frog.Location, 140f, $"pick up {frogName}");
            Hp3GlaciusTests.Approach(r, frog, 10f);
            r.Idle(60, () => frog.bDeleteMe);
            r.WaitScenes();
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {frogName} taken {frog.bDeleteMe}: health {r.Hero?.Health}");
        }
        CompanionCast(r, "CompanionSpellTrigger5", () => Skel(r, "CharmedSkeleton2").GetStateName() != "stateStartInPile");
        r.WaitScenes();
        FightSkeleton(r, Skel(r, "CharmedSkeleton2"));
        FightSkeleton(r, Skel(r, "CharmedSkeleton9"));
        WaitMovers(r, "RmA_SkelWave_ClosePort_Mvr");
    }

    /// <summary>Room B by input: the padlocked door (RmB_CompLock_Trig with Hermione) → 8617ADV5SalamQC01 (Hermione
    /// waits in the corral); Harry alone: the first fire pit and its salamander (RmB_1stSalam_Trig: two more), the other
    /// two pits (RmB_SkelWave_Cntr → 8618ADV5SalamQC02, Hermione back, two skeletons), then two more skeletons
    /// (RmB_SkelWave2) → RmB_Salams_OutDoor_Disp (8619ADV5SalamQC03, the door out).</summary>
    internal static void RoomB(Run r)
    {
        // Up room A's slid-out stairs (ElevatorMover3: two 97 UU steps side by side) by jumping, onto the ledge and
        // through the raised portcullis.
        var stairs = r.w.FindActor("ElevatorMover3");
        float sx = stairs.Location.X;   // key 1: -4804
        Hp3GlaciusTests.WalkTo(r, new Vector(sx - 140f, -3012f, r.Hero.Location.Z), "in front of the stairs", () => (new Vector(sx - 140f, -3012f, 0f) - r.Hero.Location).Size2D() < 24f, 60 * 20);
        r.WalkUntil(60 * 15, "up the stairs", () => r.Hero.Location.Z > -960f && r.Hero.Location.X > sx + 160f && r.Hero.Physics == EPhysics.PHYS_Walking,
            Hp3Autopilot.P(sx - 110f, -3012f, 16f, jump: true), Hp3Autopilot.P(sx + 30f, -3012f, 24f), Hp3Autopilot.P(sx + 30f, -3050f, 12f, jump: true),
            Hp3Autopilot.P(sx + 30f, -3124f, 24f), Hp3Autopilot.P(sx + 200f, -3124f, 24f));
        r.o.WriteLine($"up the stairs: {r.Where}");
        CompanionCast(r, "CompanionSpellTrigger3", () => r.Played("8617ADV5SalamQC01"));
        r.WaitScenes();
        ClearPitsStrafing(r, () => r.w.FindActor("SalamanderBase1") is not { bDeleteMe: false }, "SalamanderBase1");
        ClearPitsStrafing(r, () => r.Played("8618ADV5SalamQC02"), "SalamanderBase0", "SalamanderBase3");
        r.Idle(60 * 5, () => r.Played("8618ADV5SalamQC02"));
        Assert.True(r.Played("8618ADV5SalamQC02"), $"the three pits cleared → RmB_SkelWave_Disp: {r.Where}");
        r.WaitScenes();
        FightSkeleton(r, Skel(r, "CharmedSkeleton5"));
        FightSkeleton(r, Skel(r, "CharmedSkeleton4"));
        r.Idle(60 * 4, () => Skel(r, "CharmedSkeleton1").GetStateName() != "stateStartInPile");
        FightSkeleton(r, Skel(r, "CharmedSkeleton1"));
        FightSkeleton(r, Skel(r, "CharmedSkeleton6"));
        r.Idle(60 * 5, () => r.Played("8619ADV5SalamQC03"));
        Assert.True(r.Played("8619ADV5SalamQC03"), $"the second skeleton wave → RmB_Salams_OutDoor_Disp: {r.Where}");
        r.WaitScenes();
        WaitMovers(r, "RmB_Salams_OutDoor");
    }

    /// <summary>Probe (HP_PROBE=1): a mover's brush (PROBE_MOVER, default ElevatorMover3: room A's stairs) — its points
    /// and keys — and the floor heights round it at key 0 and after its trigger (PROBE_TRIGGER).</summary>
    [SkippableFact]
    public void Shack_MoverProbe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Start(_o);
        var m = Assert.IsAssignableFrom<Mover>(r.w.FindActor(Environment.GetEnvironmentVariable("PROBE_MOVER") ?? "ElevatorMover3"));
        var bm = m.BrushModel;
        _o.WriteLine($"{m.ObjectName} at {m.Location} rot {m.Rotation} base {m.BasePos} keys {m.NumKeys}: {string.Join(" ", m.KeyPos.Take(m.NumKeys))} rots {string.Join(" ", m.KeyRot.Take(m.NumKeys))} prepivot {m.PrePivot} scale {m.DrawScale3D}");
        _o.WriteLine($"model {bm?.Name} bounds {bm?.BoundsMin}..{bm?.BoundsMax} nodes {bm?.Nodes.Length} points {bm?.Points.Length}");
        if (bm != null)
            foreach (var p in bm.Points.Distinct().OrderBy(p => p.Z).ThenBy(p => p.X)) _o.WriteLine($"  point {p}");
        var b = (Environment.GetEnvironmentVariable("PROBE_BOX") ?? "-5400,-3300,-4300,-2850,32").Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        foreach (var top in new[] { -1000f, -850f, -700f }) { _o.WriteLine($"key {m.KeyNum} top {top}"); Heights(r, b[0], b[1], b[2], b[3], b[4], top); }
        r.w.FindActor(Environment.GetEnvironmentVariable("PROBE_TRIGGER") ?? "ElevatorTrigger1")?.Trigger(r.Hero, r.Hero);
        r.Idle(60 * 4);
        _o.WriteLine($"after: {m.ObjectName} at {m.Location} key {m.KeyNum}");
        foreach (var top in new[] { -1000f, -850f, -700f }) { _o.WriteLine($"key {m.KeyNum} top {top}"); Heights(r, b[0], b[1], b[2], b[3], b[4], top); }
    }

    /// <summary>Room C by input: through the door out of room B to the pit (8620ADV5HerLeadPit: Harry falls through the
    /// trap door; the player takes Hermione, Harry waits in the corral below).</summary>
    internal static void RoomC(Run r)
    {
        CompanionCast(r, "CompanionSpellTrigger4", () => r.w.FindActor("AlohomoraPadLock5")?.GetStateName() != "stateStart", stand: 220f);
        foreach (var t in new[] { "RmC_CompLock_Mvr_01", "RmC_CompLock_Mvr_02", "RmC_CompLock_BarsMvr" }) WaitMovers(r, t);
        var pit = r.w.FindActor("CutSceneTrigger4");
        WalkNear(r, pit.Location, 120f, "to the pit (8620)");
        r.Idle(60 * 3, () => r.Played("8620ADV5HerLeadPit"));
        if (!r.Played("8620ADV5HerLeadPit") && KWCutScene.Playing(r.w) == null && r.Hero != null) Hp3GlaciusTests.Approach(r, pit, 10f);
        r.Idle(60 * 3, () => r.Played("8620ADV5HerLeadPit"));
        Assert.True(r.Played("8620ADV5HerLeadPit"), $"8620ADV5HerLeadPit should play: {r.Where}");
        r.WaitScenes();
        r.Idle(60);
        r.o.WriteLine($"after 8620: {r.Where}; Harry {r.w.FindActor("harry1")?.Location} {(r.w.FindActor("harry1") as Pawn)?.Controller?.GetStateName()}");
        Assert.Equal("Hermione0", r.Hero?.ObjectName.ToString());
    }

    /// <summary>A single cast by input at <paramref name="target"/> (its vulnerability picks the spell) until
    /// <paramref name="done"/>: within reach (routed), lock, short hold, release.</summary>
    internal static void CastAt(Run r, Actor target, Func<bool> done, string what, int rounds = 5, float stand = 0f)
    {
        for (int round = 0; round < rounds && !done(); round++)
        {
            r.Idle(60 * 4, () => KWCutScene.Playing(r.w) == null && r.Hero != null);
            float reach = stand > 0f ? stand : (target as SpellTrigger)?.fMaxDistanceForReaction is float f && f > 0f ? f - 100f : (target as HPPawn)?.fMaxDistanceForReaction is float g && g > 0f ? g - 100f : 450f;
            if ((target.Location - r.Hero.Location).Size2D() > reach) WalkNear(r, target.Location, reach, $"near {what}", skip: round);
            var locked = AimHoldStrafe(r, target, 12);
            r.Idle(60 * 2, done);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast {round} at {what} {target.ObjectName} ({target.vulnerableToClass?.Name}, {target.GetStateName()}): locked {locked?.ObjectName} done {done()}; {r.Where}");
        }
        Assert.True(done(), $"the cast at {what} should work: {r.Where}");
    }

    static readonly float[] RoomDAir = { -1450f, -4750f, -820f, 560f, -3100f, -200f };

    /// <summary>Room D by Hermione (8630ADV5DracStatQC): Draconifors at the dragon statue (Rmd_DracStat_Crea); the bird
    /// takes the fire (DraconisForsFirePowerup2) before each torch and lights the three from their perches
    /// (SpellTrigger1/29/0: RmB_Drac_Trig_01-03).</summary>
    internal static void RoomD(Run r)
    {
        var statue = r.w.FindActor("DraconisforsStatue1");
        var cs = r.w.FindActor("CutSceneTrigger2");
        WalkNear(r, cs.Location, 100f, "into room D (8630)");
        Hp3GlaciusTests.Approach(r, cs, 8f);
        r.Idle(60 * 2, () => r.Played("8630ADV5DracStatQC"));
        r.WaitScenes();
        r.o.WriteLine($"statue {statue.GetStateName()} vuln {statue.vulnerableToClass?.Name} proj {statue.bProjTarget} coll {statue.bCollideActors} reach {(statue as HPPawn)?.fMaxDistanceForReaction} dist {(statue.Location - r.Hero.Location).Size()} scenes {string.Join(",", r.Scenes.Skip(12))}");
        for (int tries = 0; tries < 4 && !(r.Hero is AviforPawn); tries++)
        {
            r.Idle(60 * 2, () => KWCutScene.Playing(r.w) == null);
            Hp3Ch2Tests.CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes(60f);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bird: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        var pickup = r.w.FindActor("DraconisForsFirePowerup2");
        var torches = new List<(string, string)> { ("DraconisforsPerch2", "SpellTrigger1"), ("DraconisforsPerch17", "SpellTrigger29"), ("DraconisforsPerch1", "SpellTrigger0") };
        for (int k = 0; k < torches.Count + 4 && torches.Any(t => ((Trigger)r.w.FindActor(t.Item2)).bInitiallyActive); k++)
        {
            var (perch, torch) = torches.First(t => ((Trigger)r.w.FindActor(t.Item2)).bInitiallyActive);
            if (!(r.Hero is AviforPawn)) break;
            r.Idle(60 * 3, () => pickup.IsInState("StateIdle"));
            var leg = Hp3Ch2Tests.FlightPath(bird, RoomDAir, 32f, bird.Location + new Vector(0f, 0f, 40f), pickup.Location);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} path to the fire: {(leg == null ? "none" : string.Join(" ", leg))}");
            Hp3Ch2Tests.FlyThrough(r, bird, leg ?? new List<Vector>(), () => bird.FlameAmmo > 0);
            Hp3Ch2Tests.FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 15, () => bird.FlameAmmo > 0);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} fire: {r.Where} ammo {bird.FlameAmmo}");
            var p = r.w.FindActor(perch);
            leg = Hp3Ch2Tests.FlightPath(bird, RoomDAir, 32f, bird.Location, p.Location + new Vector(0f, 0f, 60f));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} path to {perch}: {(leg == null ? "none" : string.Join(" ", leg))}");
            Hp3Ch2Tests.FlyThrough(r, bird, leg ?? new List<Vector>());
            Hp3Ch2Tests.PerchAndLight(r, bird, perch, torch, 300f, 24f);
            r.Idle(60 * 3);
            r.WaitScenes(60f);
            var st = (Trigger)r.w.FindActor(torch);
            var rr = r.w.FindActor("RoundRobin0") as HP.Game.HP3.kwGame.RoundRobin;
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {torch} lit: {r.Where}; scenes {string.Join(", ", r.Scenes.Skip(10))}; {torch} multi [{string.Join(",", st.MultiEvents)}] next {st.NextEventIndex} active {st.bInitiallyActive}; rr index {rr?.outEventIndex}");
        }
        // Enter (Use | BypassCutscene | EndCreaturePossess): back to Hermione, once the 3 s after the last flame are over.
        for (int i = 0; i < 8 && r.Hero is AviforPawn; i++)
        {
            r.Idle(60);
            r.Step(new[] { new DeviceInput { Buttons = DeviceButtons.Use, Pressed = DeviceButtons.Use } });
            r.Idle(30);
        }
        r.WaitScenes();
        Assert.IsType<Hermione>(r.Hero);
        WaitMovers(r, "RmB_Drac_Mvr_01");
        WaitMovers(r, "RmB_Drac_Mvr_02");
        if (Environment.GetEnvironmentVariable("HP_HEIGHTS") == "1") Heights(r, -1100f, -3700f, 700f, -3440f, 40f, -780f);
        var fin = r.w.FindActor("CutSceneTrigger6");
        r.o.WriteLine($"Hermione back: {r.Where}; DracFinish_CS {fin.GetStateName()} coll {fin.bCollideActors}; bars {((Mover)r.w.FindActor("Mover57")).KeyNum}");
        // Across the pit on the two raised platforms (RmB_Drac_Mvr_01/02): three running jumps.
        Hp3GlaciusTests.WalkTo(r, new Vector(-1150f, -3580f, r.Hero.Location.Z), "to the pit's edge", () => (new Vector(-1150f, -3580f, 0f) - r.Hero.Location).Size2D() < 24f, 60 * 20);
        r.WalkUntil(60 * 20, "across the platforms", () => r.Hero.Location.X > 40f && r.Hero.Physics == EPhysics.PHYS_Walking,
            Hp3Autopilot.P(-1000f, -3580f, 16f, jump: true), Hp3Autopilot.P(-700f, -3580f, 30f), Hp3Autopilot.P(-575f, -3580f, 16f, jump: true),
            Hp3Autopilot.P(-260f, -3580f, 30f), Hp3Autopilot.P(-135f, -3580f, 16f, jump: true), Hp3Autopilot.P(120f, -3580f, 30f));
        r.o.WriteLine($"across: {r.Where}");
        WalkNear(r, fin.Location, 100f, "to the room D exit (8650DracFinish)");
        Hp3GlaciusTests.Approach(r, fin, 8f);
        r.Idle(60 * 3, () => r.Played("8650ADV5DracFinish"));
        Assert.True(r.Played("8650ADV5DracFinish"), $"8650ADV5DracFinish should play: {r.Where}");
        r.WaitScenes();
        r.Idle(60);
        r.o.WriteLine($"after 8650: {r.Where}");
        Assert.Equal("harry1", r.Hero?.ObjectName.ToString());
    }

    /// <summary>Room E by Harry (in the pit under room C): the Glacius tutorial spout (RictusempraTrigger5,
    /// Glacius_Tut_Disp: the stream freezes).</summary>
    internal static void RoomE(Run r)
    {
        foreach (var n in new[] { "RictusempraTrigger5", "RictusempraTrigger0", "RictusempraTrigger2", "SpellTrigger17", "SpongifyPad0", "SpongifyPad1", "SpongifyPad4", "Trigger6", "Trigger17" })
        {
            var t = r.w.FindActor(n);
            r.o.WriteLine($"{n} {t?.Tag} ev {t?.Event} vuln {t?.vulnerableToClass?.Name} at {t?.Location} state {t?.GetStateName()} coll {t?.bCollideActors} proj {t?.bProjTarget}");
        }
        var spout = r.w.FindActor("RictusempraTrigger5");
        CastAt(r, spout, () => !((Trigger)spout).bInitiallyActive || r.w.FindActor("Glacius_Tut_Waterfall_Mvr") is Mover { KeyNum: > 0 } || ((Mover)r.w.FindActor("Mover56")).KeyNum > 0, "the Glacius spout");
        r.WaitScenes();
        r.Idle(60 * 3);
        r.o.WriteLine($"after the spout: {r.Where}; waterfall {((Mover)r.w.FindActor("Mover56")).KeyNum}");
        // Down the frozen stream: the ice slide (KWSlideDirectionStart3) to the shaft's floor (KWSlideJump0).
        var start = r.w.FindActor("KWSlideDirectionStart3");
        WalkNear(r, start.Location, 140f, "to the ice slide");
        r.WalkUntil(60 * 10, "onto the slide", () => r.controller.IsInState("PlayerSliding"), Hp3Autopilot.P(start.Location.X, start.Location.Y, 8f), Hp3Autopilot.P(start.Location.X - 200f, start.Location.Y, 8f));
        Hp3GlaciusTests.Slide(r, 60 * 60, () => r.Hero.Location.Z < -3900f && r.Hero.Physics == EPhysics.PHYS_Walking && !r.controller.IsInState("PlayerSliding"), "the ice slide to the shaft");
        r.o.WriteLine($"slid down: {r.Where}");
    }

    /// <summary>Room E's shaft by Harry: Alohomora at the chest (AlohomoraTrigger0: RmE_ShaftChest_Disp, the first pad
    /// up), the three Spongify pads up the shaft, the skull puzzle (Depulso at RictusempraTrigger2 and 0: the ledges slide
    /// out) and up to room F.</summary>
    internal static void RoomEShaft(Run r)
    {
        var chest = r.w.FindActor("AlohomoraTrigger0");
        CastAt(r, chest, () => !((Trigger)chest).bInitiallyActive || !chest.bCollideActors, "the shaft chest");
        var pad0 = r.w.FindActor("SpongifyPad0");
        r.Idle(60 * 3, () => !pad0.IsInState("stateWaitForEvent"));
        Hp3GlaciusTests.Bounce(r, "SpongifyPad0");
        Hp3GlaciusTests.Bounce(r, "SpongifyPad1");
        r.o.WriteLine($"up the shaft (2): {r.Where}");
        foreach (var n in new[] { "RictusempraTrigger2", "RictusempraTrigger0" })
        {
            var t = (Trigger)r.w.FindActor(n);
            CastAt(r, t, () => !t.bInitiallyActive || !t.bCollideActors, $"the skull {n}");
        }
        WaitMovers(r, "RmE_SkullPuz_Mvr_01");
        Hp3GlaciusTests.Bounce(r, "SpongifyPad4");
        r.o.WriteLine($"up the shaft (3): {r.Where}");
    }

    /// <summary>Room F by Harry: Depulso at the switch (SpellTrigger17 → 8655ADV5GlaciusDone: Hermione follows him
    /// again), the padlocked door (CompanionSpellTrigger8), the first skeleton pair (both heroes on RmF_Encntr2_Trig), the
    /// second pair (RmF_Encntr3) → RmF_Door_Mvr.</summary>
    internal static void RoomF(Run r)
    {
        var sw = (Trigger)r.w.FindActor("SpellTrigger17");
        CastAt(r, sw, () => r.Played("8655ADV5GlaciusDone"), "the room F switch");
        r.WaitScenes();
        r.Idle(60 * 2);
        r.o.WriteLine($"after 8655: {r.Where}; {Her(r)}");
        CompanionCast(r, "CompanionSpellTrigger8", () => r.w.FindActor("AlohomoraPadLock2")?.GetStateName() != "stateStart", stand: 220f);
        foreach (var t in new[] { "RmF_CompLock01_DoorBr", "RmF_CompLock01_Door" }) WaitMovers(r, t);
        var enc2 = r.w.FindActor("Trigger0");
        WalkNear(r, enc2.Location, 140f, "the first room F encounter");
        Hp3GlaciusTests.Approach(r, enc2, 8f);
        r.Idle(60 * 4, () => Skel(r, "CharmedSkeleton10").GetStateName() != "stateStartInPile");
        r.WaitScenes();
        FightSkeleton(r, Skel(r, "CharmedSkeleton10"));
        FightSkeleton(r, Skel(r, "CharmedSkeleton11"));
        r.Idle(60 * 2);
        Heal(r, "CompanionSpellTrigger2");   // the room F cauldron (two pumpkin pasties)
        var enc3 = r.w.FindActor("Trigger29");
        WalkNear(r, enc3.Location, 140f, "the second room F encounter");
        Hp3GlaciusTests.Approach(r, enc3, 8f);
        r.Idle(60 * 4, () => Skel(r, "CharmedSkeleton12").GetStateName() != "stateStartInPile");
        r.WaitScenes();
        FightSkeleton(r, Skel(r, "CharmedSkeleton12"));
        FightSkeleton(r, Skel(r, "CharmedSkeleton7"));
        WaitMovers(r, "RmF_Door_Mvr");
        r.o.WriteLine($"room F done: {r.Where} health {r.Hero?.Health} ctrl {r.controller.GetStateName()} pawn {r.Hero?.GetStateName()} accel {r.Hero?.AccelRate} gs {r.Hero?.GroundSpeed} base {r.Hero?.Base?.ObjectName} touching {string.Join(",", r.Hero?.Touching.Where(t => t != null).Select(t => t.ObjectName.ToString()) ?? new string[0])}");
    }

    /// <summary>Health by input: a combined cast at a spawner's companion trigger (cauldron or chest), then the hero walks
    /// over the health goodies (pumpkin pasties, chocolate frogs, cauldron cakes) it threw out.</summary>
    internal static void Heal(Run r, string compTrig) => Collect(r, OpenForGoodies(r, compTrig), compTrig);

    static bool IsGoodie(Actor a) => a is PumpkinPasty || a is ChocolateFrog || a is CauldronCake;

    /// <summary>The combined cast at a spawner's companion trigger (cauldron or chest); returns the goodies it threw out.</summary>
    internal static List<Actor> OpenForGoodies(Run r, string compTrig)
    {
        var trig = r.w.FindActor(compTrig);
        var before = r.w.Actors.Where(IsGoodie).ToHashSet();
        CompanionCast(r, compTrig, () => !trig.bCollideActors || r.w.Actors.Any(a => IsGoodie(a) && !before.Contains(a)), stand: 220f);
        r.Idle(60 * 3);
        var got = r.w.Actors.Where(a => IsGoodie(a) && !before.Contains(a) && !a.bDeleteMe).ToList();
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {compTrig} gave {string.Join(", ", got.Select(g => $"{g.ObjectName} at {g.Location}"))}");
        return got;
    }

    /// <summary>The hero walks through a save book by input (SaveBook.OnSaveGame: the party up to fMinHealthPercent)
    /// once it is active again.</summary>
    internal static void SaveBook(Run r, string name)
    {
        var book = (SavePoint)r.w.FindActor(name);
        r.Idle(60 * 12, () => book.bActive);
        if ((book.Location - r.Hero.Location).Size2D() > 120f) WalkNear(r, book.Location, 140f, $"to {name}");
        Hp3GlaciusTests.Approach(r, book, 8f);
        r.Idle(30, () => !book.bActive);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {name} used {!book.bActive}: {r.Hero?.ObjectName} {r.Hero?.Health}, {Mate(r)?.ObjectName} {Mate(r)?.Health}");
    }

    /// <summary>The hero walks over the goodies (by input).</summary>
    internal static void Collect(Run r, List<Actor> goodies, string what)
    {
        foreach (var g in goodies)
        {
            if (g.bDeleteMe) continue;
            if ((g.Location - r.Hero.Location).Size2D() > 120f) WalkNear(r, g.Location, 140f, $"to {g.ObjectName}");
            Hp3GlaciusTests.Approach(r, g, 8f);
            r.Idle(30, () => g.bDeleteMe);
        }
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} healed at {what}: health {r.Hero?.Health}");
    }

    /// <summary>Into room G by Harry: through RmF_Door_Mvr to the final puzzle's scene (8660ADV5IntrFinPuzz: the player
    /// takes Hermione, Harry follows her).</summary>
    internal static void RoomGEntry(Run r)
    {
        // The save book at room G's door (SaveBook2): the party up to 35 % before the puzzle and the two skeleton waves
        // (Harry leaves room F low; the door closes behind him in 8660).
        SaveBook(r, "SaveBook2");
        var cs = r.w.FindActor("CutSceneTrigger17");
        WalkNear(r, cs.Location, 140f, "into room G (8660)");
        r.Idle(60 * 2, () => r.Played("8660ADV5IntrFinPuzz"));
        if (!r.Played("8660ADV5IntrFinPuzz") && KWCutScene.Playing(r.w) == null && r.Hero != null) Hp3GlaciusTests.Approach(r, cs, 8f);
        r.Idle(60 * 3, () => r.Played("8660ADV5IntrFinPuzz"));
        Assert.True(r.Played("8660ADV5IntrFinPuzz"), $"8660ADV5IntrFinPuzz should play: {r.Where}");
        r.WaitScenes();
        r.Idle(60);
        r.o.WriteLine($"after 8660: {r.Where}; Harry {(r.w.FindActor("harry1") as Pawn)?.Controller?.GetStateName()}");
        Assert.Equal("Hermione0", r.Hero?.ObjectName.ToString());
    }

    /// <summary>Dev (HP_PROBE=1): room G from a cached snapshot taken after 8660 (SHACK_SNAP, default
    /// %TEMP%\shackG.snap; made by playing rooms A–F once when it is missing).</summary>
    [SkippableFact]
    public void Shack_RoomG_Dev()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var path = Environment.GetEnvironmentVariable("SHACK_SNAP") ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "shackG.snap");
        var r = Start(_o);
        if (System.IO.File.Exists(path))
        {
            r.host.Restore(System.IO.File.ReadAllBytes(path));
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.AddRange(System.IO.File.ReadAllLines(path + ".scenes"));
            _o.WriteLine($"restored {path}: {r.Where}");
        }
        else
        {
            RoomA1(r); RoomA2(r); RoomB(r); RoomC(r); RoomD(r); RoomE(r); RoomEShaft(r); RoomF(r); RoomGEntry(r);
            System.IO.File.WriteAllBytes(path, r.host.Snapshot());
            System.IO.File.WriteAllLines(path + ".scenes", r.Scenes);
        }
        RoomGState(r);
        if (Environment.GetEnvironmentVariable("SHACK_STOP") == "1") return;
        if (Environment.GetEnvironmentVariable("HP_TRACE_DMG") == "1")
        {
            float last = -1f; Pawn lastHero = null;
            r.AfterStep = () =>
            {
                var h = r.Hero;
                if (h == null) return;
                if (h == lastHero && h.Health < last)
                    _o.WriteLine($"   DMG t{r.w.Level.TimeSeconds:0.00} {h.ObjectName} {last}->{h.Health} at {h.Location} vel {h.Velocity} ctrl {r.controller.GetStateName()} pawn {h.GetStateName()}; skels {string.Join("; ", r.w.Actors.OfType<CharmedSkeleton>().Where(s => !s.bDeleteMe && !SkelDead(s) && !s.IsInState("stateStartInPile")).Select(s => $"{s.ObjectName} {s.GetStateName()} d{(s.Location - h.Location).Size2D():0}"))}");
                last = h.Health; lastHero = h;
            };
        }
        RoomG(r);
        RoomGExit(r);
    }

    static readonly string[] RoomGTrigs = { "CompanionSpellTrigger11", "CompanionSpellTrigger12", "CompanionSpellTrigger14", "CompanionSpellTrigger15", "CompanionSpellTrigger13", "CompanionSpellTrigger16", "CompanionSpellTrigger10" };

    /// <summary>Log: room G's puzzle triggers, platforms and conditions.</summary>
    internal static void RoomGState(Run r)
    {
        foreach (var n in RoomGTrigs)
        {
            var t = (Trigger)r.w.FindActor(n);
            r.o.WriteLine($"  {n} {t.Tag} active {t.bInitiallyActive} coll {t.bCollideActors} proj {t.bProjTarget} state {t.GetStateName()} at {t.Location}");
        }
        foreach (var n in new[] { "ElevatorMover0", "ElevatorMover2", "ElevatorMover16" })
        {
            var m = (Mover)r.w.FindActor(n);
            r.o.WriteLine($"  {n} {m.Tag} key {m.KeyNum} moving {m.bInterpolating} at {m.Location} keys {string.Join(" ", m.KeyPos.Take(m.NumKeys))} collideWorld {m.bCollideWorld} phys {m.Physics} zone {m.Region.Zone?.ObjectName} grav {m.Region.Zone?.ZoneGravity} brush {m.BrushModel?.BoundsMin}..{m.BrushModel?.BoundsMax}");
        }
        foreach (var n in new[] { "TriggeredCondition2", "TriggeredCondition0" })
            r.o.WriteLine($"  {n} {r.w.FindActor(n).Tag} enabled {((HP.Game.HP3.GamePlay.TriggeredCondition)r.w.FindActor(n)).bEnabled}");
        foreach (var n in new[] { "Counter9", "Counter14", "Dispatcher31", "Dispatcher41", "Mover10", "CutSceneTrigger16", "CutSceneTrigger3", "KWBlockingVolume31" })
        {
            var a = r.w.FindActor(n);
            r.o.WriteLine($"  {n} {a?.Tag} state {a?.GetStateName()} coll {a?.bCollideActors} block {a?.bBlockActors} key {(a as Mover)?.KeyNum} at {a?.Location}:{(a == null ? "" : Hp3LibraryTests.Fields(a))}");
        }
        r.o.WriteLine($"  hero {r.Where}; {Her(r)}; scenes {string.Join(",", r.Scenes.TakeLast(4))}");
        if (Environment.GetEnvironmentVariable("HP_CUTLOG") is string cl)
            foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains(cl, StringComparison.OrdinalIgnoreCase)).TakeLast(40)) r.o.WriteLine($"  cutlog {l}");
    }

    /// <summary>Room G by input: the final puzzle (Hermione the player, Harry following).</summary>
    internal static void RoomG(Run r)
    {
        var s1Cond = (HP.Game.HP3.GamePlay.TriggeredCondition)r.w.FindActor("TriggeredCondition2");
        var m2Cond = (HP.Game.HP3.GamePlay.TriggeredCondition)r.w.FindActor("TriggeredCondition0");
        CompanionCast(r, "CompanionSpellTrigger11", () => s1Cond.bEnabled);
        RoomGState(r);
        CompanionCast(r, "CompanionSpellTrigger12", spot: new Vector(5097f, -2760f, r.Hero.Location.Z), done: () => ((Trigger)r.w.FindActor("CompanionSpellTrigger14")).bInitiallyActive);
        WaitMovers(r, "RmG_M1_Mvr");
        RoomGState(r);
        CompanionCast(r, "CompanionSpellTrigger14", spot: new Vector(4740f, -3880f, r.Hero.Location.Z), done: () => m2Cond.bEnabled);
        RoomGState(r);
        CompanionCast(r, "CompanionSpellTrigger16", spot: new Vector(5088f, -5060f, r.Hero.Location.Z), done: () => ((Mover)r.w.FindActor("ElevatorMover16")).KeyNum == 1 || r.Hero?.ObjectName.ToString() == "harry1");
        RoomGState(r);
        // RmG_L1_Win_Disp (after 3 s): the player takes Harry, Hermione follows, the first skeleton wave rises.
        r.Idle(60 * 8, () => r.Hero?.ObjectName.ToString() == "harry1" && KWCutScene.Playing(r.w) == null);
        r.WaitScenes();
        Assert.Equal("harry1", r.Hero?.ObjectName.ToString());
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} Harry again: {r.Where}; {Her(r)}");
        r.SmartStrafe = true;
        try
        {
            FightWave(r, "CharmedSkeleton0", "CharmedSkeleton3", "CharmedSkeleton18");
            // RmG_SkeleKilled_Cntr → RmG_SkeleKilled_Disp: the second wave.
            Dodge(r, 60 * 4, () => Skel(r, "CharmedSkeleton13").GetStateName() != "stateStartInPile");
            FightWave(r, "CharmedSkeleton13", "CharmedSkeleton14", "CharmedSkeleton19");
        }
        finally { r.SmartStrafe = false; }
        // RmG_SkeleKilled_Disp_02: beans, the bars up the stairs (RmG_SkeleKilled_Mvr with KWBlockingVolume31), the card,
        // 8671ADV5FinalPuzQ02 (CutSceneTrigger16). 8671's only thread starts with "SINGULAR_PAWN=Camera", which is no
        // action: KWCutController.LoadScript stores None for it and the thread ends at once, so the scene ends in the tick
        // it starts and its two lines are never said — as the original (KWCutController.uc LoadScript/Scripting).
        var bars = (Mover)r.w.FindActor("Mover10");
        r.Idle(60 * 4, () => bars.KeyNum == 1);
        WaitMovers(r, "RmG_SkeleKilled_Mvr");
        RoomGState(r);
        var cs8671 = r.w.FindActor("CutSceneTrigger16");
        r.Idle(60 * 3, () => !cs8671.bCollideActors);
        Assert.False(cs8671.bCollideActors, "RmG_SkeleKilled_Disp_02 triggers 8671's trigger");
    }

    /// <summary>Out of room G by Harry: up the pushed blocks to the raised bars and the trigger behind them
    /// (CutSceneTrigger3 → 8700ADV5AtShack: Ron, the dog, Sirius and Lupin; ONEXIT ChangeLevel HP3_WhompingWillow).</summary>
    internal static void RoomGExit(Run r)
    {
        var cs = r.w.FindActor("CutSceneTrigger3");
        if ((cs.Location - r.Hero.Location).Size2D() > 120f || Math.Abs(cs.Location.Z - r.Hero.Location.Z) > 200f) WalkNear(r, cs.Location, 140f, "to the Shack's end (8700)");
        Hp3GlaciusTests.Approach(r, cs, 8f);
        r.Idle(60 * 3, () => r.Played("8700ADV5AtShack"));
        Assert.True(r.Played("8700ADV5AtShack"), $"8700ADV5AtShack should play: {r.Where}");
        r.Idle(60 * 180, () => Hp3Game.PendingTravel(r.w) != null);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after 8700: travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes.TakeLast(3))}");
        Assert.StartsWith("HP3_WhompingWillow", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Shack_085_ByInput()
    {
        var r = Start(_o);
        RoomA1(r);
        RoomA2(r);
        RoomB(r);
        RoomC(r);
        RoomD(r);
        RoomE(r);
        RoomEShaft(r);
        RoomF(r);
        RoomGEntry(r);
        RoomG(r);
        RoomGExit(r);
    }
}
