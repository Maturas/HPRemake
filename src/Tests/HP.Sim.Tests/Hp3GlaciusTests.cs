using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content10: HP3_Ch3Glacius at GState070 (from 7250CharmsIntro on HP3_InsideHub) — 7400GlaciusSal, the fire pit and
/// its salamander in room B, the fountain (room C), the ice slides and the rooms beyond.
/// </summary>
public class Hp3GlaciusTests
{
    readonly ITestOutputHelper _o;
    public Hp3GlaciusTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void GlaciusMaterialSwitchRestoresWithTheCheckpoint()
    {
        var r = Start(_o);
        const string waterfall = "HP3_MaterialSwitch_HW.waterfall.HP3_Glacius_Switch_01_Tx";
        var liquid = Snapshot.Save(r.w);
        var trigger = r.w.FindActor("MaterialTrigger4");
        trigger.Trigger(r.Hero, r.Hero);
        Assert.Equal(1, r.w.MaterialSwitchStates[waterfall]);
        var frozen = Snapshot.Save(r.w);

        trigger.Trigger(r.Hero, r.Hero);
        Assert.False(r.w.MaterialSwitchStates.ContainsKey(waterfall));
        Snapshot.Restore(r.w, frozen);
        Assert.Equal(1, r.w.MaterialSwitchStates[waterfall]);
        Assert.Equal(frozen, Snapshot.Save(r.w));
        Snapshot.Restore(r.w, liquid);
        Assert.False(r.w.MaterialSwitchStates.ContainsKey(waterfall));
        Assert.Equal(liquid, Snapshot.Save(r.w));
    }

    [SkippableFact]
    public void GlaciusB_LegacySnapshotRecoversGateTimes()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch3GlaciusB", "GSTATE070");
        var gate = Assert.IsAssignableFrom<Mover>(r.w.FindActor("KWMover10"));
        Assert.Equal(0.5f, gate.MoveTimes[0]);
        Assert.Equal(2f, gate.MoveTimes[1]);
        var authoredTimes = gate.MoveTimes;
        gate.MoveTimes = new float[8];
        var oldSave = Snapshot.Save(r.w);
        gate.MoveTimes = authoredTimes;

        Snapshot.Restore(r.w, oldSave);

        Assert.Equal(authoredTimes, Assert.IsAssignableFrom<Mover>(r.w.FindActor("KWMover10")).MoveTimes);
    }

    [SkippableFact]
    public void GlaciusB_ShieldPlatformLoopsThroughItsKeys()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch3GlaciusB", "GSTATE070");
        var platform = Assert.IsType<LoopMover>(r.w.FindActor("LoopMover0"));
        var trigger = r.w.FindActor("Trigger89");
        Assert.False(platform.bLooping);
        platform.Trigger(trigger, r.Hero);

        for (int step = 1; step <= platform.NumKeys; step++)
        {
            int key = step % platform.NumKeys;
            var destination = platform.BasePos + platform.KeyPos[key];
            bool ReachedKey() => platform.KeyNum == key && (platform.Location - destination).Size() < 1f;
            r.Idle(60 * 15, ReachedKey);
            Assert.True(ReachedKey(), $"The shield platform should reach key {key}, at {platform.Location} instead of {destination}");
        }
        Assert.True(platform.bLooping);
    }

    internal static Run Start(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_Ch3Glacius", "GSTATE070");

    /// <summary>Walks by input along a grid route (<see cref="Hp3GridRoute"/>, drops up to <paramref name="maxDrop"/> UU
    /// allowed: the level's stairs are movers and ledges) until <paramref name="until"/>.</summary>
    internal static void WalkTo(Run r, Vector goal, string what, Func<bool> until, int ticks = 60 * 90, float maxDrop = 300f)
    {
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, goal, 16f, maxDrop);
        Assert.True(route != null, $"no route to {what}: {Hp3GridRoute.LastFailure}");
        r.o.WriteLine($"route to {what}: {string.Join(" ", route.Select(v => FormattableString.Invariant($"({v.X:0},{v.Y:0},{v.Z:0})")))}");
        r.WalkUntil(ticks, what, until, Hp3GridRoute.Waypoints(route));
    }

    internal void Dump(Run r, string names)
    {
        foreach (var n in names.Split(','))
        {
            var a = r.w.FindActor(n);
            if (a == null) { _o.WriteLine($"  {n}: missing"); continue; }
            string extra = a switch
            {
                Mover m => $" key {m.KeyNum} moving {m.bInterpolating}",
                Pawn p => $" hp {p.Health} phys {p.Physics} ctrl {p.Controller?.GetStateName()} vuln {(p as HPPawn)?.vulnerableToClass?.Name}",
                Triggers tr => $" coll {tr.bCollideActors}",
                _ => "",
            };
            _o.WriteLine($"  {n} {a.GetStateName()} at {a.Location}{extra}");
        }
    }

    /// <summary>Casts by input until <paramref name="done"/>: Glacius/Rictusempra follow the target's vulnerability (the
    /// cursor picks the spell); each round locks the target (LockOn) and releases.</summary>
    internal static void CastUntil(Run r, Actor target, Func<bool> done, int rounds = 8)
    {
        for (int i = 0; i < rounds && !done() && !target.bDeleteMe; i++)
        {
            Trace(r, $"cast round {i} at {target.ObjectName} {target.GetStateName()}");
            float reach = (target as HPPawn)?.fMaxDistanceForReaction ?? 0f;
            if (reach > 0f) Approach(r, target, reach - 80f);
            Trace(r, "approached");
            var locked = Hp3LibraryTests.LockOn(r, target, 300);
            Trace(r, $"locked {locked?.ObjectName}");
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast at {target.ObjectName} ({target.GetStateName()}, vuln {target.vulnerableToClass?.Name}): locked {locked?.ObjectName}; hero {r.Hero?.Location} health {r.Hero?.Health}");
            r.Step(null);
            for (int k = 0; k < 60 && !done(); k++) { Trace(r, $"tick {k} {target.GetStateName()} tgt {target.Location} v {target.Velocity} {target.Physics} nan {string.Join(",", r.w.Actors.Where(x => x != null && (float.IsNaN(x.Location.X) || float.IsNaN(x.Velocity.X) || float.IsNaN(x.Velocity.Z))).Select(x => x.ObjectName.ToString()))} spells {string.Join(",", r.w.Actors.OfType<baseSpell>().Where(x => !x.bDeleteMe).Select(x => x.GetType().Name + ":" + x.GetStateName() + "@" + x.Location))}"); r.Step(null); }
        }
    }

    /// <summary>Debug trace (HP_TRACE_FILE): a line appended at once (for runs that hang).</summary>
    internal static void Trace(Run r, string s)
    {
        var f = Environment.GetEnvironmentVariable("HP_TRACE_FILE");
        if (f != null) System.IO.File.AppendAllText(f, $"t{r.w.Level.TimeSeconds:0.00} {s} | {r.Where}{string.Concat((Environment.GetEnvironmentVariable("PROBE_WATCH") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => r.w.FindActor(n) is Mover m ? $" | {n} key {m.KeyNum}/{m.PrevKeyNum} at {m.Location} interp {m.bInterpolating} alpha {m.PhysAlpha} state {m.GetStateName()}" : ""))}" + "\n");
    }

    /// <summary>Walks straight at <paramref name="target"/> by input until within <paramref name="dist"/> (2D), at most 3 s.</summary>
    internal static void Approach(Run r, Actor target, float dist)
    {
        for (int i = 0; i < 180 && r.Hero != null && (target.Location - r.Hero.Location).Size2D() > dist; i++)
        {
            var input = new DeviceInput();
            new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(target.Location.X, target.Location.Y, dist) }).Think(ref input);
            r.Step(new[] { input });
        }
    }

    /// <summary>Room B by input: onto Trigger87 (the barrier off) and Trigger86 (the bridge drops, the salamander wakes),
    /// Glacius on the fire pit (Shutdown), the salamander frozen by Glacius and broken by Rictusempra; pit and salamander
    /// gone → Glacius_RmA_Spong_Disp: 7401GlaciusSalExit.</summary>
    internal static void RoomB(Run r)
    {
        var t87 = r.w.FindActor("Trigger87");
        WalkTo(r, t87.Location, "walk onto Trigger87 (the barrier off)", () => !t87.bCollideActors, 60 * 30);
        var t86 = r.w.FindActor("Trigger86");
        WalkTo(r, t86.Location, "walk onto room B's floor (Trigger86)", () => !t86.bCollideActors, 60 * 30);
        ClearPits(r, () => r.Played("7401GlaciusSalExit"), "SalamanderBase1");
        r.Idle(60 * 5, () => r.Played("7401GlaciusSalExit"));
        Assert.True(r.Played("7401GlaciusSalExit"), $"the pit and its salamander gone → 7401GlaciusSalExit: {r.Where}");
        r.WaitScenes();
    }

    /// <summary>Fire pits and their salamanders by input: Glacius on each burning pit (Shutdown: no more hatching), then
    /// each salamander frozen (Glacius) and broken (Rictusempra) until the pits are gone (their final event).</summary>
    internal static void ClearPits(Run r, Func<bool> done, params string[] pitNames)
    {
        var pits = pitNames.Select(n => (SalamanderBase)r.w.FindActor(n)).ToList();
        for (int round = 0; round < 40 && !done() && pits.Any(p => !p.bDeleteMe); round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            var pit = pits.FirstOrDefault(p => !p.bDeleteMe && p.IsInState("Burning"));
            if (pit != null) { CastUntil(r, pit, () => !pit.IsInState("Burning") || done(), 1); continue; }
            var sal = r.w.Actors.OfType<Salamander>().Where(s => !s.bDeleteMe && pits.Contains(s.HomeBase) && !s.IsInState("Break"))
                .OrderBy(s => (s.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (sal == null || sal.IsInState("Spawning")) { r.Idle(30); continue; }
            CastUntil(r, sal, () => sal.bDeleteMe || sal.IsInState("Break") || done(), 1);
            r.o.WriteLine($"  {sal.ObjectName} {sal.GetStateName()} hero health {r.Hero?.Health}; pits {string.Join(",", pits.Select(p => p.ObjectName + ":" + (p.bDeleteMe ? "gone" : p.GetStateName().ToString())))}");
        }
    }

    /// <summary>Room E by input: onto Trigger96 (two salamanders hatch), both pits and salamanders cleared →
    /// Glacius_RmE_Enter_Cntr → Glacius_RmE_Spong_Disp (the spongify pad to room F on).</summary>
    /// <summary>A spongify pad by input: Spongify cast at it while it is disabled, the hero steps onto it once it is up
    /// (enabled) and is launched; returns when he has landed again.</summary>
    internal static void Bounce(Run r, string padName)
    {
        var pad = (SpongifyPad)r.w.FindActor(padName);
        if ((pad.Location - r.Hero.Location).Size2D() > 450f) WalkTo(r, pad.Location, $"walk up to {padName}", () => (pad.Location - r.Hero.Location).Size2D() < 200f, 60 * 30);
        if (pad.IsInState("stateDisabled")) CastUntil(r, pad, () => !pad.IsInState("stateDisabled"), 4);
        r.Idle(60 * 3, () => pad.IsInState("stateEnabled"));
        Assert.True(pad.IsInState("stateEnabled"), $"{padName} up: {pad.GetStateName()}");
        bool launched = false;
        var wp = new[] { Hp3Autopilot.P(pad.Location.X, pad.Location.Y, 12f) };
        var pilot = new Hp3Autopilot(r.w, wp);
        for (int i = 0; i < 60 * 8 && !launched; i++)
        {
            var input = new DeviceInput();
            // on the pad: hop (the bounce happens on landing on an enabled pad)
            if (pilot.Done) { if (r.Hero.Physics == EPhysics.PHYS_Walking && i % 40 == 0) { input.Buttons = DeviceButtons.Jump; input.Pressed = DeviceButtons.Jump; } }
            else pilot.Think(ref input);
            r.Step(new[] { input });
            launched = r.Hero.Physics == EPhysics.PHYS_Falling && r.Hero.Velocity.Z > 300f && (r.Hero.Location - pad.Location).Size2D() > 60f;
        }
        Assert.True(launched, $"launched by {padName}: {r.Where} state {r.controller.GetStateName()} vol {r.Hero.PhysicsVolume?.ObjectName} pad {pad.GetStateName()} gs {r.Hero.GroundSpeed} acc {r.Hero.AccelRate} sliding {(r.Hero as KWPawn)?.bIsSliding} log {string.Join(" / ", pilot.Log)}");
        // in flight the player looks where he flies (the camera turned to the horizontal velocity)
        for (int i = 0; i < 60 * 6 && r.Hero.Physics != EPhysics.PHYS_Walking; i++)
        {
            var v = r.Hero.Velocity;
            int dy = (short)(new Vector(v.X, v.Y, 0f).Rotation().Yaw - r.controller.rCameraRot().Yaw);
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(dy / 2000f, -1f, 1f) } });
            if (Hp3ExamTests.HangLog && i % 6 == 0) r.o.WriteLine($"   flight {r.Hero.Location} v {r.Hero.Velocity}");
        }
        r.o.WriteLine($"bounced off {padName}: landed {r.Where}");
    }

    /// <summary>Room G by input: onto Trigger83 (the poxie swarm flies out: PoxieManager0), every poxie hit with
    /// Rictusempra until the manager is done → RmG_PoxieSwrm_Disp (the spongify pad on).</summary>
    internal static void RoomG(Run r)
    {
        var t83 = r.w.FindActor("Trigger83");
        WalkTo(r, t83.Location, "walk onto Trigger83 (the poxie swarm)", () => !t83.bCollideActors, 60 * 30);
        var pad = r.w.FindActor("SpongifyPad29");
        for (int round = 0; round < 40 && pad.IsInState("stateWaitForEvent"); round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            var px = r.w.Actors.OfType<Poxie>().Where(p => !p.bDeleteMe && p.vulnerableToClass != null && p.bCollideActors && !p.bHidden)
                .OrderBy(p => (p.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (px == null) { r.Idle(30); continue; }
            CastUntil(r, px, () => px.bDeleteMe || px.vulnerableToClass == null || !pad.IsInState("stateWaitForEvent"), 1);
            r.o.WriteLine($"  {px.ObjectName} {px.GetStateName()} hp {r.Hero?.Health}; poxies left {r.w.Actors.OfType<Poxie>().Count(p => !p.bDeleteMe)}");
        }
        r.Idle(60 * 4, () => !pad.IsInState("stateWaitForEvent"));
        Assert.False(pad.IsInState("stateWaitForEvent"), $"the poxies beaten → RmG_PoxieSwrm_Disp enables SpongifyPad29: {r.Where}");
    }

    /// <summary>Room H by input: Trigger98 (two salamanders hatch, the way back blocked), both pits and salamanders
    /// cleared → RmF_Salams_Cntr → RmF_Salams_Disp_02 (the gates, the spongify pad on, GlaBarrier).</summary>
    internal static void RoomH(Run r)
    {
        var t98 = r.w.FindActor("Trigger98");
        if (t98.bCollideActors) WalkTo(r, t98.Location, "walk into room H (Trigger98)", () => !t98.bCollideActors, 60 * 30);
        var pad = r.w.FindActor("SpongifyPad24");
        ClearPits(r, () => !pad.IsInState("stateWaitForEvent"), "SalamanderBase4", "SalamanderBase10");
        r.Idle(60 * 8, () => !pad.IsInState("stateWaitForEvent"));
        Assert.False(pad.IsInState("stateWaitForEvent"), $"both pits gone → RmF_Salams_Disp_02 enables SpongifyPad24: {r.Where}");
        r.WaitScenes();
        r.o.WriteLine($"room H cleared: {r.Where} hp {r.Hero?.Health}; scenes {string.Join(",", r.Scenes)}");
    }

    internal static void RoomE(Run r)
    {
        r.o.WriteLine($"landed on the ledge: {r.Where}");
        Bounce(r, "SpongifyPad25");
        var t96 = r.w.FindActor("Trigger96");
        WalkTo(r, t96.Location, "walk into room E (Trigger96)", () => !t96.bCollideActors, 60 * 30);
        var pad = r.w.FindActor("SpongifyPad23");
        ClearPits(r, () => !pad.IsInState("stateWaitForEvent"), "SalamanderBase6", "SalamanderBase2");
        r.Idle(60 * 8, () => !pad.IsInState("stateWaitForEvent"));
        Assert.False(pad.IsInState("stateWaitForEvent"), $"both pits gone → Glacius_RmE_Spong_Disp enables the pad: {r.Where}");
        r.o.WriteLine($"room E cleared: {r.Where}; pad {pad.GetStateName()}");
    }

    /// <summary>Room C by input: through the opened portcullis to the fountain (7500SP3GlaciusFount), onto Trigger37 (the
    /// fountain's Rictusempra trigger on), Rictusempra on the spout until Glacius_Tut_Disp (7550SP3GlaciusDirec: the gates
    /// open, the stream freezes).</summary>
    internal static void RoomC(Run r)
    {
        r.Idle(60 * 4);
        var cst1 = r.w.FindActor("CutSceneTrigger1");
        WalkTo(r, cst1.Location, "walk to the fountain (7500SP3GlaciusFount)", () => r.Played("7500SP3GlaciusFount"), 60 * 40);
        r.WaitScenes();
        var t37 = r.w.FindActor("Trigger37");
        if (t37.bCollideActors) WalkTo(r, t37.Location, "walk onto Trigger37", () => !t37.bCollideActors, 60 * 20);
        var spout = r.w.FindActor("RictusempraTrigger5");
        CastUntil(r, spout, () => r.Played("7550SP3GlaciusDirec"), 6);
        r.Idle(60 * 8, () => r.Played("7550SP3GlaciusDirec"));
        Assert.True(r.Played("7550SP3GlaciusDirec"), $"Rictusempra on the fountain → 7550SP3GlaciusDirec: {r.Where}");
        r.WaitScenes();
    }

    /// <summary>Slides by input: forward held (fast), the camera turned toward the hero's velocity (a player looks where
    /// he slides), until <paramref name="until"/>; logs the run every second.</summary>
    internal static void Slide(Run r, int ticks, Func<bool> until, string what, bool fast = false, Func<bool> giveUp = null, Actor bendShield = null, Func<bool> brake = null)
    {
        string last = "", lastState = "";
        int slideStartDest = (r.Hero as KWPawn)?.SlideDirectionYawDest ?? 0; bool slideDirSet = false;
        for (int i = 0; i < ticks && !until() && (giveUp == null || !giveUp()); i++)
        {
            var hero = r.Hero;
            var input = new DeviceInput();
            if (hero != null && KWCutScene.Playing(r.w) == null)
            {
                // A player looks down the track: the camera turned toward the slide direction (KWPawn.SlideDirectionYawDest,
                // set by the KWSlideDirection actors the hero passes); no speed keys (the normal slide speed).
                if (hero is KWPawn kp && r.controller.IsInState("PlayerSliding"))
                {
                    // until a KWSlideDirection has set the slide direction (SlideDirectionYawDest moved from its start), the
                    // way down the slope (the floor normal's horizontal part points downhill)
                    if (kp.SlideDirectionYawDest != slideStartDest) slideDirSet = true;
                    int aim = kp.SlideDirectionYawDest;
                    var fl = kp.Floor;
                    if (!slideDirSet && new Vector(fl.X, fl.Y, 0f).Size() > 0.05f) aim = new Vector(fl.X, fl.Y, 0f).Rotation().Yaw;
                    if (bendShield != null && !bendShield.bDeleteMe && hero.Location.X < -12650f &&
                        hero.Location.Y > -1520f && hero.Location.Y < -327f)
                    {
                        float line = hero.Location.Y < -752f ? -12975f : -12862f;
                        float lateral = Math.Clamp((line - hero.Location.X) * 9f - hero.Velocity.X * 3f, -450f, 450f);
                        aim = new Vector(lateral, 400f, 0f).Rotation().Yaw;
                        input.aForward = -1f;
                        input.aStrafe = Math.Clamp(-lateral / 170f, -1f, 1f);
                    }
                    int dy = (short)(aim - r.controller.rCameraRot().Yaw);
                    input.aTurn = Math.Clamp(dy / 2000f, -1f, 1f);
                }
                if (input.aForward == 0f && (fast || Environment.GetEnvironmentVariable("SLIDE_FAST") == "1")) input.aForward = 1f;
                if (brake != null && brake()) input.aForward = -1f;   // H3.24: the player slows for a sharp bend
            }
            r.Step(new[] { input });
            if (i % 30 == 0 || r.controller.GetStateName().ToString() != lastState || Environment.GetEnvironmentVariable("SLIDE_LOG") is string sl && r.w.Level.TimeSeconds > float.Parse(sl) && r.w.Level.TimeSeconds < float.Parse(sl) + 4f && i % 6 == 0)
            {
                lastState = r.controller.GetStateName().ToString();
                var s = $"t{r.w.Level.TimeSeconds:0.00} {r.Where} sliding {(hero as KWPawn)?.bIsSliding} hp {hero?.Health} gs {hero?.GroundSpeed:0}/{(hero as KWPawn)?.DestGroundSpeed:0} block {r.controller.bBlockSlideSpeedInput} slideyaw {(hero as KWPawn)?.SlideDirectionYaw}/{(hero as KWPawn)?.SlideDirectionYawDest} yaw {hero?.Rotation.Yaw} cam {r.controller.rCameraRot().Yaw} vel {hero?.Velocity} state {r.controller.GetStateName()} vol {hero?.PhysicsVolume?.ObjectName}";
                if (s != last) r.o.WriteLine(s);
                last = s;
            }
        }
        if (giveUp == null) Assert.True(until(), $"Harry should {what}: {r.Where} state {r.controller.GetStateName()}");
    }

    /// <summary>
    /// HP3_Ch3Glacius (GState070) by input as far as it is ported: 7400GlaciusSal; room B (the fire pit and its salamander:
    /// 7401GlaciusSalExit) …
    /// </summary>
    [SkippableFact]
    public void Glacius_070_ByInput() => PlayPartA();

    Run PlayPartA()
    {
        var r = Start(_o);
        Assert.True(r.Played("7400GlaciusSal"));
        RoomB(r);
        var first = r.w.AllActors<ChallengeStar>("GLS01").Single();
        var pedestal = Assert.IsAssignableFrom<Mover>(first.Base);
        r.Idle(60 * 6, () => pedestal.KeyNum != 0 && !pedestal.bInterpolating);
        Assert.NotEqual(0, pedestal.KeyNum);
        WalkTo(r, first.Location, "collect the shield after the first salamander room", () => first.bDeleteMe, 60 * 25);
        RoomC(r);
        Assert.Equal(1, r.w.MaterialSwitchStates["HP3_MaterialSwitch_HW.waterfall.HP3_Glacius_Switch_01_Tx"]);
        var start0 = r.w.FindActor("KWSlideDirectionStart0");
        WalkTo(r, start0.Location, "walk onto the first slide", () => r.controller.IsInState("PlayerSliding") || r.Hero.Physics == EPhysics.PHYS_Falling, 60 * 30);
        Slide(r, 60 * 60, () => r.Hero != null && r.Hero.Location.Z < 11300f && !r.controller.IsInState("PlayerSliding") && r.Hero.Physics == EPhysics.PHYS_Walking, "slide down to room E");
        RoomE(r);
        Bounce(r, "SpongifyPad23");
        Slide(r, 60 * 120, () => r.Hero != null && r.Hero.Location.Z < 5600f && !r.controller.IsInState("PlayerSliding") && r.Hero.Physics == EPhysics.PHYS_Walking, "slide down room F to room G");
        RoomG(r);
        TakeAlcoveShield(r);
        Bounce(r, "SpongifyPad29");
        Slide(r, 60 * 60, () => r.Hero != null && r.Hero.Location.Z < 4800f && r.Hero.Location.X < -7000f && !r.controller.IsInState("PlayerSliding") && r.Hero.Physics == EPhysics.PHYS_Walking, "slide down to room H");
        RoomH(r);
        TakeKnightShield(r);
        // Room I: the slide down to room J. Its last kicker (KWSlideJump19) is reached only with the landing speed the
        // jump before it leaves (bUseFallingSpeedAsGroundSpeedOnLand: VSize of the velocity at the landing sub-step, which
        // UE2's physFalling scales by the hit fraction); a hero who stalls is put back to room H by the active telepit
        // (TickSliding's stuck check) and goes again, as a player would — every second run with the fast slide key.
        Func<bool> inJ = () => r.Hero != null && (Hp3Game.PendingTravel(r.w) != null || r.Hero.Location.Z < 2300f && r.Hero.Location.X > -9300f);
        var bendShield = r.w.AllActors<ChallengeStar>("GLS06").Single();
        for (int attempt = 0; attempt < 4 && !inJ(); attempt++)
        {
            Bounce(r, "SpongifyPad24");
            float t0 = r.w.Level.TimeSeconds;
            Slide(r, 60 * 90, inJ, "slide room I down to room J", fast: attempt % 2 == 1,
                giveUp: () => r.w.Level.TimeSeconds - t0 > 5f && r.Hero != null && r.Hero.Location.X > -8300f && r.Hero.Location.Z > 4300f, bendShield: bendShield);
            r.o.WriteLine($"room I attempt {attempt}: {r.Where} hp {r.Hero?.Health}");
        }
        Assert.True(inJ(), $"Harry should reach room J: {r.Where}");
        Assert.True(bendShield.bDeleteMe, "Harry should collect the bend shield");
        r.o.WriteLine($"room J: {r.Where} hp {r.Hero?.Health} travel {Hp3Game.PendingTravel(r.w)}");
        Dump(r, "KWMover12,KWMover7,KWMover10,KWMover11,ChangeLevelTrigger0,Trigger27");
        r.Idle(60 * 4, () => r.Hero.Physics == EPhysics.PHYS_Walking && !r.controller.IsInState("PlayerSliding") || Hp3Game.PendingTravel(r.w) != null);
        var exit = r.w.FindActor("ChangeLevelTrigger0");
        if (Hp3Game.PendingTravel(r.w) == null) WalkTo(r, exit.Location, "walk through the big doors to the level exit", () => Hp3Game.PendingTravel(r.w) != null, 60 * 30);
        r.o.WriteLine($"end: {r.Where} hp {r.Hero?.Health} travel {Hp3Game.PendingTravel(r.w)} state {r.w.Level.CurrentGameState}");
        Assert.StartsWith("HP3_Ch3GlaciusB", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
        var collected = Hp3Game.ChallengeStarManagerOf(r.w);
        for (int i = 1; i <= 6; i++)
        {
            string tag = $"GLS{i:00}";
            Assert.True(collected.HasChallengeStarBeenFound(tag), $"Part A should carry {tag} into Part B");
        }
        foreach (var u in HP.Game.HP3.Unported.Calls().OrderByDescending(k => k.Value).Take(30)) _o.WriteLine($"unported {u.Key} {u.Value}");
        return r;
    }

    static void TakeAlcoveShield(Run r)
    {
        var shield = r.w.AllActors<ChallengeStar>("GLS04").Single();
        var rim = new Vector(-5060f, -2708f, 5072f);
        WalkTo(r, rim, "stand at the upper rim", () => (r.Hero.Location - rim).Size() < 8f);
        for (int i = 0; i < 80 && !shield.bDeleteMe; i++)
        {
            // Brake in the air so Harry is still above the shield when he drops to its height.
            var delta = shield.Location - r.Hero.Location;
            var velocity = r.Hero.Velocity;
            var steer = new Vector(delta.X * 5f - velocity.X * 2f, delta.Y * 5f - velocity.Y * 2f, 0f);
            int yaw = (short)(steer.Rotation().Yaw - r.controller.rCameraRot().Yaw);
            float angle = yaw * MathF.PI / 32768f;
            float strength = Math.Clamp(steer.Size() / 120f, 0f, 1f);
            var input = new DeviceInput
            {
                aTurn = Math.Clamp(yaw / 2000f, -1f, 1f),
                aForward = MathF.Cos(angle) * strength,
                aStrafe = MathF.Sin(angle) * strength
            };
            if (i == 0) input.Buttons = input.Pressed = DeviceButtons.Jump;
            r.Step(new[] { input });
        }
        Assert.True(shield.bDeleteMe, $"Harry should collect the alcove shield: {r.Where}");
        r.Idle(60 * 8, () => r.Hero?.Physics == EPhysics.PHYS_Walking);
        r.o.WriteLine($"after the alcove shield: {r.Where} health {r.Hero?.Health}");
    }

    static void TakeKnightShield(Run r)
    {
        var counter = Assert.IsType<HP.Game.HP3.GamePlay.Counter>(r.w.FindActor("Counter5"));
        // The middle ledge's columns obstruct the cursor. Cast at each knight from its outer side.
        foreach (var (name, stand) in new[]
        {
            ("RictusempraTrigger7", new Vector(-8430, -3115, 4475)),
            ("RictusempraTrigger6", new Vector(-8540, -2506, 4553))
        })
        {
            var knight = Assert.IsType<RictusempraTrigger>(r.w.FindActor(name));
            int needed = counter.NumToCount;
            WalkTo(r, stand, $"reach the outer side of {name}", () => (r.Hero.Location - stand).Size2D() < 12f, 60 * 25);
            var cursor = (SpellCursor)r.controller.Cursor;
            for (int i = 0; i < 65 && cursor.aCurrentTarget != knight; i++)
            {
                var aim = (knight.Location - r.controller.vCameraStart()).Rotation();
                var camera = r.controller.rCameraRot();
                r.Step(new[]
                {
                    new DeviceInput
                    {
                        aTurn = Math.Clamp((short)(aim.Yaw - camera.Yaw) / 3000f, -1f, 1f),
                        aLookUp = Math.Clamp((short)(aim.Pitch - camera.Pitch) / 3000f, -1f, 1f),
                        Buttons = i > 24 ? DeviceButtons.Fire : DeviceButtons.None
                    }
                });
            }
            Assert.Same(knight, cursor.aCurrentTarget);
            r.Step(null);
            r.Idle(90);
            Assert.True(counter.NumToCount < needed, $"{name} should advance the counter: {r.Where}");
        }
        var shield = r.w.AllActors<ChallengeStar>("GLS05").Single();
        var platform = Assert.IsAssignableFrom<Mover>(shield.Base);
        r.Idle(60 * 6, () => platform.KeyNum != 0 && !platform.bInterpolating);
        Assert.NotEqual(0, platform.KeyNum);
        WalkTo(r, shield.Location, "collect the knight shield", () => shield.bDeleteMe, 60 * 25);
    }

    /// <summary>
    /// HP3_Ch3GlaciusB (GState070) from the poxie gate to the win with all four Part B shields collected by input.
    /// </summary>
    [SkippableFact]
    public void GlaciusB_070_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch3GlaciusB", "GSTATE070");
        // Simulate arriving with the six shields from Part A. This test plays Part B from its entrance.
        var shields = Hp3Game.ChallengeStarManagerOf(r.w);
        for (int i = 1; i <= 6; i++) shields.ChallengeStarFound(new ChallengeStarInvItem { StarName = $"GLS{i:00}" });
        PlayPartB(r);
    }

    [SkippableFact]
    public void Glacius_AllShieldsAcrossTravelByInput() => PlayGlaciusWhole();

    /// <summary>The test's play; returns Part B's world at its end (H3.28: <see cref="Hp3LongRouteTests"/>).</summary>
    internal World PlayGlaciusWhole()
    {
        var partA = PlayPartA();
        string nextGameState = partA.w.Level.CurrentGameState;
        string found = Hp3Game.ChallengeStarManagerOf(partA.w).SaveFound();
        var partB = Hp3InsideHubTests.StartMap(_o, "HP3_Ch3GlaciusB", nextGameState);
        var carried = Hp3Game.ChallengeStarManagerOf(partB.w);
        carried.RestoreFound(found);
        for (int i = 1; i <= 6; i++) Assert.True(carried.HasChallengeStarBeenFound($"GLS{i:00}"));
        PlayPartB(partB);
        return partB.w;
    }

    void PlayPartB(Run r)
    {
        var shields = Hp3Game.ChallengeStarManagerOf(r.w);
        Assert.Equal(6, shields.NumFound());
        _o.WriteLine($"start: {r.Where} scenes {string.Join(",", r.Scenes)}");
        if (Environment.GetEnvironmentVariable("DEV_STARWATCH") != null)
        {
            var st = r.w.AllActors<ChallengeStar>("GLBS03").Single();
            var last = st.Location;
            r.AfterStep += () => { if ((st.Location - last).Size() > 1f) { _o.WriteLine($"  GLBS03 t{r.w.Level.TimeSeconds:0.00} {last} → {st.Location} phys {st.Physics} base {st.Base?.ObjectName} hero {r.Hero?.Location}"); last = st.Location; } };
        }
        var t91 = r.w.FindActor("Trigger91");
        WalkTo(r, t91.Location, "walk onto Trigger91 (the poxies)", () => !t91.bCollideActors, 60 * 30);
        var mng = r.w.FindActor("PoxieManager1");
        for (int round = 0; round < 40 && !r.Played("7520GlaStairs"); round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            var px = r.w.Actors.OfType<Poxie>().Where(p => !p.bDeleteMe && p.vulnerableToClass != null && p.bCollideActors && !p.bHidden)
                .OrderBy(p => (p.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (px == null) { r.Idle(30); continue; }
            CastUntil(r, px, () => px.bDeleteMe || px.vulnerableToClass == null || r.Played("7520GlaStairs"), 1);
        }
        r.Idle(60 * 6, () => r.Played("7520GlaStairs"));
        if (Environment.GetEnvironmentVariable("HP_PROBE") == "1")
            for (int i = 0; i < 12; i++)
            {
                var g = (Mover)r.w.FindActor("KWMover10");
                _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} gate {g.GetStateName()} key {g.KeyNum} prev {g.PrevKeyNum} at {g.Location} interp {g.bInterpolating} alpha {g.PhysAlpha} phys {g.Physics} keys {g.NumKeys} movetime {g.MoveTime} movetimes [{string.Join(",", g.MoveTimes)}]");
                if (i == 0)
                {
                    var dest = g.BasePos + g.KeyPos[2];
                    bool ok = r.w.MoveActor(g, dest - g.Location, g.Rotation, out var hit, bTest: true);
                    _o.WriteLine($"  test move to key 2 {dest}: ok {ok} time {hit.Time} actor {hit.Actor?.ObjectName} ({hit.Actor?.GetType().Name}) at {hit.Location}");
                }
                r.Idle(30);
            }
        Assert.True(r.Played("7520GlaStairs"), $"the poxies beaten → RmJ_Salam_01_Disp: 7520GlaStairs: {r.Where} manager {mng.GetStateName()}");
        r.WaitScenes();
        _o.WriteLine($"after the poxies: {r.Where} hp {r.Hero?.Health}");
        Dump(r, "KWMover10,KWMover11,ElevatorMover0,ElevatorMover1,Salamander3,SalamanderBase0");
        var gates = new[] { "KWMover10", "KWMover11" }.Select(name => Assert.IsAssignableFrom<Mover>(r.w.FindActor(name))).ToArray();
        bool AtOpenKey(Mover gate) => !gate.bInterpolating && (gate.Location - (gate.BasePos + gate.KeyPos[2])).Size() < 1f;
        r.Idle(60 * 6, () => gates.All(AtOpenKey));
        foreach (var gate in gates)
        {
            Assert.True(AtOpenKey(gate),
                $"{gate.ObjectName} should clear the stairs at key 2. At {gate.Location}, key {gate.KeyNum}, times {string.Join(", ", gate.MoveTimes)}");
        }
        var t29 = r.w.FindActor("Trigger29");
        WalkTo(r, t29.Location, "walk into the first salamander room (Trigger29)", () => !t29.bCollideActors, 60 * 30);
        var pad27 = r.w.FindActor("SpongifyPad27");
        ClearPits(r, () => !pad27.IsInState("stateWaitForEvent"), "SalamanderBase0");
        r.Idle(60 * 6, () => !pad27.IsInState("stateWaitForEvent"));
        Assert.False(pad27.IsInState("stateWaitForEvent"), $"the first pit gone → RmJ_2SalamDefeat_Disp: {r.Where}");
        Bounce(r, "SpongifyPad27");
        var t21 = r.w.FindActor("Trigger21");
        if (t21.bCollideActors) WalkTo(r, t21.Location, "walk onto Trigger21", () => !t21.bCollideActors, 60 * 30);
        r.WaitScenes();
        var firstBridge = Assert.IsType<ElevatorMover>(r.w.FindActor("ElevatorMover0"));
        r.Idle(60 * 15, () => firstBridge.KeyNum == 2 && !firstBridge.bInterpolating);
        Assert.Equal(2, firstBridge.KeyNum);
        r.WaitScenes();
        var t81 = r.w.FindActor("Trigger81");
        WalkTo(r, t81.Location, "cross the bridge to the second salamander room", () => !t81.bCollideActors, 60 * 45);
        var pad26 = r.w.FindActor("SpongifyPad26");
        ClearPits(r, () => !pad26.IsInState("stateWaitForEvent"), "SalamanderBase8");
        r.Idle(60 * 6, () => !pad26.IsInState("stateWaitForEvent"));
        Assert.False(pad26.IsInState("stateWaitForEvent"), $"the second pit gone → RmJ_Salam_02_Vict_Disp: {r.Where}");
        Bounce(r, "SpongifyPad26");
        var t28 = r.w.FindActor("Trigger28");
        if (t28.bCollideActors) WalkTo(r, t28.Location, "walk onto the second bridge switch", () => !t28.bCollideActors, 60 * 30);
        var secondBridge = Assert.IsType<ElevatorMover>(r.w.FindActor("ElevatorMover1"));
        r.Idle(60 * 15, () => secondBridge.KeyNum == 2 && !secondBridge.bInterpolating);
        Assert.Equal(2, secondBridge.KeyNum);
        r.WaitScenes();
        var ledge = new Vector(-9735, 1040, 1650);
        WalkTo(r, ledge, "reach the second bridge's west ledge", () => (r.Hero.Location - ledge).Size2D() < 18f, 60 * 45);
        r.WalkUntil(240, "jump the gap to the imp room", () => r.Hero.Location.X < -10015 && r.Hero.Physics == EPhysics.PHYS_Walking,
            Hp3Autopilot.P(-9770f, 1040f, 9f, jump: true), Hp3Autopilot.P(-10040f, 1040f, 12f));
        var impTrigger = r.w.FindActor("Trigger25");
        WalkTo(r, impTrigger.Location, "cross the second bridge into the imp room", () => !impTrigger.bCollideActors, 60 * 45);
        var impManager = Assert.IsType<ImpCombatManager>(r.w.FindActor("ImpCombatManager0"));
        var impExit = Assert.IsType<ElevatorMover>(r.w.FindActor("ElevatorMover3"));
        for (int wave = 0; wave < 2; wave++)
        {
            r.Idle(60 * 8, () => impManager.IsInState("StateActive") && r.w.AllActors<Imp>("RmJ_Imps").Any());
            Assert.True(impManager.IsInState("StateActive"), $"Imp wave {wave + 1} should start: {r.Where}");
            var waveImps = r.w.AllActors<Imp>("RmJ_Imps").Where(imp => !imp.bDeleteMe).ToArray();
            Assert.Equal(4, waveImps.Length);
            Hp3Ch1Tests.FightImps(r.w, r.host, r.controller, Assert.IsAssignableFrom<HPHeroPawn>(r.Hero), _o, waveImps,
                attempt => new Vector(attempt % 2 == 0 ? -10410f : -10260f, 1045f, 0), rounds: 40, keepMoving: true);
        }
        r.Idle(60 * 20, () => impExit.KeyNum != 0 && !impExit.bInterpolating);
        Assert.NotEqual(0, impExit.KeyNum);
        r.WaitScenes();
        var firstShield = r.w.AllActors<ChallengeStar>("GLBS01").Single();
        var shieldPedestal = Assert.IsAssignableFrom<Mover>(r.w.AllActors<Actor>("RmJ_StarMover").Single());
        r.Idle(60 * 10, () => shieldPedestal.KeyNum != 0 && !shieldPedestal.bInterpolating);
        Assert.NotEqual(0, shieldPedestal.KeyNum);
        Bounce(r, "SpongifyPad3");
        Assert.True(firstShield.bDeleteMe, $"Harry should collect the raised shield: {r.Where}, shield {firstShield.Location}");

        var waterSwitch = Assert.IsType<SpellTrigger>(r.w.FindActor("SpellTrigger1"));
        var slideStart = Assert.IsType<KWSlideDirectionStart>(r.w.FindActor("KWSlideDirectionStart3"));
        var fountainApproach = new Vector(-11715, 1035, 1640);
        WalkTo(r, fountainApproach, "reach the waterfall", () => (r.Hero.Location - fountainApproach).Size2D() < 30f, 60 * 40);
        CastUntil(r, waterSwitch, () => !waterSwitch.bInitiallyActive, 4);
        Assert.False(waterSwitch.bInitiallyActive, $"Glacius should freeze the water: {r.Where}");
        r.WaitScenes();
        r.Idle(60 * 5);
        const string waterfallMaterial = "HP3_MaterialSwitch_HW.waterfall.HP3_Glacius_Switch_02_TX";
        Assert.True(r.w.MaterialSwitchStates.TryGetValue(waterfallMaterial, out int ice) && ice == 1,
            $"The waterfall should use ice after the freeze sequence: {string.Join(", ", r.w.MaterialSwitchStates)}");
        var bShields = r.w.AllActors<ChallengeStar>().Where(star => star.Tag.Text?.StartsWith("GLBS") == true).ToArray();
        Assert.Equal(3, bShields.Length);
        // H3.24 (hp3content16): GLBS03 rides LoopMover0 across the gap the slide jumps at x ≈ -13230; the loop starts as
        // Harry passes the slide's first stretch, so whether the jump takes the shield depends on his pace down the slide,
        // and a fast run can bounce off the outer bank of the sharp west bend at the slide's foot (≈ (-10700, -4600)).
        // (The imp arena's pace changed both when the crackers began landing on movers.) Test player's search (not game
        // code): the slide is tried with the back key held for a few ticks into that bend (none, then longer), each try
        // from the moment before it (the simulation snapshot restored), until the run stays on the slide and takes GLBS03.
        // The kept run is plain input.
        int[] brakeTicks = { 0, 6, 12, 18, 24, 30, 36, 42, 48, 60, 72, 84, 96, 120 };
        for (int attempt = 0; ; attempt++)
        {
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            slideStart = Assert.IsType<KWSlideDirectionStart>(r.w.FindActor("KWSlideDirectionStart3"));
            WalkTo(r, slideStart.Location, "enter the last slide", () => r.controller.IsInState("PlayerSliding"), 60 * 25);
            int braked = 0, brakeFor = brakeTicks[attempt];
            Slide(r, 60 * 90, () => r.Hero.Location.Z < -5700f && !r.controller.IsInState("PlayerSliding") && r.Hero.Physics == EPhysics.PHYS_Walking, "reach the final shield room",
                giveUp: () => r.Hero.Location.Z > 0f && !r.controller.IsInState("PlayerSliding") && r.Hero.Physics == EPhysics.PHYS_Walking,
                brake: () => r.Hero.Location.Y < -4300f && r.Hero.Location.Y > -4900f && r.Hero.Location.X > -10850f && r.Hero.Location.Z < -4400f && braked++ < brakeFor);
            bShields = r.w.AllActors<ChallengeStar>().Where(star => star.Tag.Text?.StartsWith("GLBS") == true).ToArray();
            bool down = r.Hero.Location.Z < -5700f;
            if (down && bShields.Where(star => !star.bIsFinalShield).All(star => star.bDeleteMe) || attempt + 1 >= brakeTicks.Length) break;
            _o.WriteLine($"slide attempt {attempt} (brake {brakeFor} ticks): {(down ? "" : "off the slide; ")}missed {string.Join(",", bShields.Where(star => !star.bIsFinalShield && !star.bDeleteMe).Select(star => $"{star.Tag} at {star.Location}"))}");
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
        }
        Assert.True(r.Hero.Location.Z < -5700f, $"Harry should reach the final shield room: {r.Where}");
        shields = Hp3Game.ChallengeStarManagerOf(r.w);   // a restored snapshot rebuilt the managers
        _o.WriteLine($"After slide: {r.Where}; shields {string.Join(", ", bShields.Select(star => $"{star.Tag}: {star.bDeleteMe} at {star.Location}"))}");
        var finalShield = bShields.Single(star => star.bIsFinalShield);
        Assert.All(bShields.Where(star => !star.bIsFinalShield), star => Assert.True(star.bDeleteMe, $"collect {star.Tag} on the slide"));
        var finaleTrigger = r.w.FindActor("Trigger35");
        if (finaleTrigger.bCollideActors)
            WalkTo(r, finaleTrigger.Location, "raise the final shield", () => !finaleTrigger.bCollideActors, 60 * 30);
        r.Idle(60 * 4);
        WalkTo(r, finalShield.Location, "collect the final shield", () => finalShield.bDeleteMe, 60 * 30);
        Assert.Equal(10, shields.NumFound());
        r.Idle(60 * 45, () => r.Played("GlaciusBeanBonusHarry"));
        Assert.True(r.Played("7577GlaExit_WIN"), $"all ten shields should start the win: {r.Where}");
        Assert.True(r.Played("GlaciusBeanBonusHarry"));
        r.WaitScenes(120f);
        r.Idle(60 * 240, () => r.Played("7600ChChamber3"));
        Assert.True(r.Played("7600ChChamber3"), $"the bonus timer should return Harry to the challenge chamber: {r.Where}");
        r.WaitScenes(120f);
        var chamberExit = r.w.FindActor("CutSceneTrigger11");
        bool LeavingChamber() => Hp3Game.PendingTravel(r.w)?.StartsWith("HP3_BuckyExecuted", StringComparison.OrdinalIgnoreCase) == true;
        WalkTo(r, chamberExit.Location, "leave the challenge chamber for Buckbeak's next scene", LeavingChamber, 60 * 40);
    }

    /// <summary>Probe (HP_PROBE=1): floor heights (a box of the hero's size traced down from PROBE_TOP) on a grid
    /// PROBE_BOX="x0,y0,x1,y1,step"; '.' none.</summary>
    [SkippableFact]
    public void Glacius_Heights()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Start(_o);
        var b = (Environment.GetEnvironmentVariable("PROBE_BOX") ?? "1400,-4800,3200,-4200,40").Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        float top = float.Parse(Environment.GetEnvironmentVariable("PROBE_TOP") ?? "12400", System.Globalization.CultureInfo.InvariantCulture);
        var hero = r.Hero;
        var ext = new Vector(hero.CollisionRadius, hero.CollisionRadius, hero.CollisionHeight);
        for (float y = b[1]; y <= b[3]; y += b[4])
        {
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"y{y,6:0}:"));
            for (float x = b[0]; x <= b[2]; x += b[4])
            {
                r.w.SingleLineCheck(out var hit, hero, new Vector(x, y, top - 4000f), new Vector(x, y, top), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                sb.Append(hit.Time < 1f ? FormattableString.Invariant($" {hit.Location.Z,6:0}") : "      .");
            }
            _o.WriteLine(sb.ToString());
        }
        _o.WriteLine("x: " + string.Join(" ", Enumerable.Range(0, (int)((b[2] - b[0]) / b[4]) + 1).Select(i => FormattableString.Invariant($"{b[0] + i * b[4],6:0}"))));
    }

    /// <summary>Probe (HP_PROBE=1): the start of the level — positions of the 7400 scene's marks, then PROBE_SECONDS of
    /// idling with the room B actors' states.</summary>
    [SkippableFact]
    public void Glacius_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Start(_o);
        foreach (var a in r.w.Actors.Where(a => a != null && a.Tag.Text != null && (a.Tag.Text.StartsWith("GlaSal_") || a.Tag.Text.StartsWith("GLaAlt") || a.Tag.Text.StartsWith("Fount_") || a.Tag.Text.StartsWith("harrytel") || a.Tag.Text.StartsWith("Dir_"))))
            _o.WriteLine($"mark {a.Tag} {a.GetType().Name} at {a.Location}");
        _o.WriteLine($"start: {r.Where} scenes {string.Join(",", r.Scenes)}");
        foreach (var ss in r.w.Actors.OfType<HP.Game.HP3.GamePlay.ScriptedSequence>())
            for (int i = 0; i < ss.Actions.Count; i++)
            {
                var act = ss.Actions[i];
                var fs = act?.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Select(f => (f.Name, v: f.GetValue(act))).Where(p => p.v != null && !(p.v is bool b && !b) && !(p.v is float fl && fl == 0f) && !(p.v is int n && n == 0) && !(p.v is Name nm && nm.IsNone)).Select(p => $"{p.Name}={p.v}");
                _o.WriteLine($"script {ss.ObjectName} {i}: {act?.GetType().Name} {string.Join(" ", fs ?? new string[0])}");
            }
        Dump(r, Environment.GetEnvironmentVariable("PROBE_DUMP") ?? "KWMover3,KWMover0,Mover5,Mover24,Mover0,Mover13,KWMover2,Salamander1,SalamanderBase1");
        if (Environment.GetEnvironmentVariable("PROBE_WALK") == "1")
        {
            var t87 = r.w.FindActor("Trigger87");
            WalkTo(r, t87.Location, "walk onto Trigger87", () => !t87.bCollideActors, 60 * 30);
            Dump(r, "KWBlockingVolume1");
            var t86 = r.w.FindActor("Trigger86");
            WalkTo(r, t86.Location, "walk onto room B's floor", () => ((Mover)r.w.FindActor("Mover5")).bInterpolating || ((Mover)r.w.FindActor("Mover5")).KeyNum != 0, 60 * 30);
            _o.WriteLine($"on the floor: {r.Where}");
            Dump(r, "KWMover3,KWMover0,Mover5,Salamander1,SalamanderBase1");
        }
        float secs = float.Parse(Environment.GetEnvironmentVariable("PROBE_SECONDS") ?? "20", System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < 60 * secs; i++)
        {
            r.Step(null);
            if (i % 300 == 0) { _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {r.Where}"); Dump(r, "Salamander1,SalamanderBase1"); }
        }
        foreach (var u in HP.Game.HP3.Unported.Calls().OrderByDescending(k => k.Value).Take(60)) _o.WriteLine($"unported {u.Key} {u.Value}");
    }
}
