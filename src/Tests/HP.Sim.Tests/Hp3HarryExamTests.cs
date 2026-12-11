using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp3ExamTests;
using static HP.Sim.Tests.Hp3HermExamTests;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content15 (H3.23): HP3_FA3Harry — Harry's final exam, entered from Hermione's exam page (the game state stays
/// GState100).
/// </summary>
public class Hp3HarryExamTests
{
    readonly ITestOutputHelper _o;
    public Hp3HarryExamTests(ITestOutputHelper o) { _o = o; }

    internal static Run StartHarry(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_FA3Harry", "GSTATE100");

    /// <summary>Dev (HP_PROBE=1): what the level holds — the scenes at the start, the hero, the gameplay actors.</summary>
    [SkippableFact]
    public void Harry_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = StartHarry(_o);
        _o.WriteLine($"scenes {string.Join(", ", r.Scenes)}; hero {r.Where} health {r.Hero?.Health}");
        var acts = r.w.Actors.Where(a => a != null && !a.bDeleteMe && a.bInCurrentGameState).ToList();
        _o.WriteLine($"bounds x {acts.Min(a => a.Location.X):0}..{acts.Max(a => a.Location.X):0} y {acts.Min(a => a.Location.Y):0}..{acts.Max(a => a.Location.Y):0} z {acts.Min(a => a.Location.Z):0}..{acts.Max(a => a.Location.Z):0}");
        foreach (var a in acts.Where(a => a is Mover || a is Triggers || a is SpellTrigger || a is RetractumTarget || a is SpongifyPad || a is ChallengeStar || a is Pawn
                || a is HP.Game.HP3.kwGame.Dispatcher || a is TelePit || a is SaveBook || a.GetType().Name.Contains("Trigger") || a.GetType().Name.Contains("Statue") || a.GetType().Name.Contains("Powerup")
                || a.GetType().Name.Contains("Game") || a.GetType().Name.Contains("Timer") || a.GetType().Name.Contains("Spawn") || a.GetType().Name.Contains("Counter")).OrderBy(a => a.Location.X))
            _o.WriteLine($"  {a.GetType().Name} {a.ObjectName} at {a.Location} tag {a.Tag} ev {a.Event} st {a.GetStateName()} hid {a.bHidden} coll {a.bCollideActors}");
        if (Environment.GetEnvironmentVariable("DEV_FIELDS") != null || Environment.GetEnvironmentVariable("DEV_FSCAN") != null || Environment.GetEnvironmentVariable("DEV_WHO") != null) DevLook(r);
    }

    /// <summary>The opening (in progress).</summary>
    internal static void HarryA(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        r.WaitScenes();
        Log(r, $"start {r.Where}; scenes {string.Join(", ", r.Scenes)}");
    }

    /// <summary>
    /// hp3content15 (H3.23 item 3): a snapshot taken while the Lapifors rabbit is out and restored puts the possessed rabbit
    /// back where it was (H3.22 found it back at its statue): Hermione's exam, Lapifors at the start statue, the rabbit
    /// hops away; snapshot; on a few seconds; restore — the hero is the same rabbit at the same place, still the
    /// controller's pawn, and it hops on by input as before (the restored run repeats the original one exactly).
    /// </summary>
    [SkippableFact]
    public void Hp3Rabbit_SnapshotRestore_KeepsThePossessedRabbit()
    {
        var r = Hp3HermExamTests.StartHermione(_o);
        Hp3Ch2Tests.BecomeRabbit(r, "LapiforsStatue5");
        r.WaitScenes();
        Assert.IsType<LapiforPawn>(r.Hero);
        Hp3Ch2Tests.Hop(r, 60 * 3, () => false, 12f, new Vector(84f, -1104f, 0f));
        var statue = r.w.FindActor("LapiforsStatue5");
        var at = r.Hero.Location;
        _o.WriteLine($"rabbit {r.Where}; statue {statue.Location}");
        Assert.True((at - statue.Location).Size2D() > 100f, "the rabbit away from its statue");
        var snap = r.host.Snapshot();
        Hp3Ch2Tests.Hop(r, 60 * 2, () => false, 12f, new Vector(300f, -1104f, 0f));
        var after = r.Hero.Location;
        r.host.Restore(snap);
        r.controller = Hp3Game.GetHeroController(r.w);
        _o.WriteLine($"restored: {r.Where}; pawn {r.controller.Pawn?.ObjectName}");
        var rabbit = Assert.IsType<LapiforPawn>(r.Hero);
        Assert.Same(rabbit, r.controller.Pawn);
        Assert.True((rabbit.Location - at).Size() < 0.01f, $"the rabbit where the snapshot was taken: {rabbit.Location} vs {at}");
        Assert.True(rabbit.bHidden == false, "the rabbit visible");
        Hp3Ch2Tests.Hop(r, 60 * 2, () => false, 12f, new Vector(300f, -1104f, 0f));
        Assert.True((r.Hero.Location - after).Size() < 0.01f, $"the restored run repeats the original: {r.Hero.Location} vs {after}");

        // the same snapshot restored into a fresh session of the level (a save loaded / a co-op checkpoint joined): there
        // the rabbit does not exist yet when the snapshot comes in
        var r2 = Hp3HermExamTests.StartHermione(_o);
        r2.host.Restore(snap);
        r2.controller = Hp3Game.GetHeroController(r2.w);
        _o.WriteLine($"restored in a fresh session: {r2.Where}; pawn {r2.controller.Pawn?.ObjectName}; statue hidden {r2.w.FindActor("LapiforsStatue5").bHidden}");
        var rabbit2 = Assert.IsType<LapiforPawn>(r2.Hero);
        Assert.Same(rabbit2, r2.controller.Pawn);
        Assert.True((rabbit2.Location - at).Size() < 0.01f, $"fresh session: the rabbit where the snapshot was taken: {rabbit2.Location} vs {at}");
        Hp3Ch2Tests.Hop(r2, 60 * 2, () => false, 12f, new Vector(300f, -1104f, 0f));
        Assert.True((r2.Hero.Location - after).Size() < 0.01f, $"fresh session: the restored run repeats the original: {r2.Hero.Location} vs {after}");
    }

    /// <summary>The Glacius tutorial: Glacius at the frozen-stream trigger (RictusempraTrigger0, Glacius_Tut_Trig) →
    /// Dispatcher8 (Glacius_Tut_Disp): the stream freezes, after 3 s the gates turn open and the spike gate lowers.</summary>
    internal static void HarryGlacius(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var trig = r.w.FindActor("RictusempraTrigger0");
        var gate = (Mover)r.w.FindActor("KWMover2");
        var spikes = (Mover)r.w.FindActor("KWMover0");
        Log(r, $"glacius: {Movers(r, "KWMover0", "KWMover1", "KWMover2", "KWMover3")}");
        Hp3GlaciusTests.CastUntil(r, trig, () => r.w.FindActor("Dispatcher8").GetStateName().ToString() != "NormalTrigger" || gate.KeyNum != 0 || gate.bInterpolating, 6);
        r.Idle(60 * 8, () => gate.KeyNum != 0 && !gate.bInterpolating && spikes.KeyNum != 0 && !spikes.bInterpolating);
        r.WaitScenes();
        Log(r, $"after glacius: {r.Where}; scenes {string.Join(", ", r.Scenes)}; {Movers(r, "KWMover0", "KWMover1", "KWMover2", "KWMover3")}");
        Assert.True(gate.KeyNum != 0 && spikes.KeyNum != 0, $"the tutorial's gates open: {Movers(r, "KWMover0", "KWMover2")}");
    }

    /// <summary>The ice run: through the opened gates east onto the frozen stream (SlidingVolume2) and down it — a helix
    /// of four turns from z ≈ 2950 to ≈ 230 — and off its end east (a jump) onto the floor of the salamanders' hall
    /// (z ≈ −90, by HFES01).</summary>
    internal static void HarrySlide(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        r.WalkUntil(60 * 10, "through the tutorial's gates", () => r.Hero.Location.X > -5330f || r.controller.IsInState("PlayerSliding"),
            HP.Game.HP3.Automation.Hp3Autopilot.P(-5480f, -350f, 16f), HP.Game.HP3.Automation.Hp3Autopilot.P(-5300f, -350f, 16f));
        Log(r, $"at the run: {r.Where} state {r.controller.GetStateName()}");
        Hp3GlaciusTests.Slide(r, 60 * 40, () => r.Hero.Physics == EPhysics.PHYS_Walking && !r.controller.IsInState("PlayerSliding") && r.Hero.Location.X > -2600f && r.Hero.Location.Z < 0f,
            "slide down the ice run to the salamanders' hall");
        Log(r, $"after the run: {r.Where} state {r.controller.GetStateName()} health {r.Hero.Health}; scenes {string.Join(", ", r.Scenes)}");
    }

    /// <summary>The salamanders' hall (in progress): HFES01.</summary>
    internal static void HarryHall(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Log(r, $"hall: {r.Where}; {Sals(r)}");
        var star = r.w.FindActor("ChallengeStar1");
        r.WalkUntil(60 * 10, "HFES01", () => star.bDeleteMe || Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("HFES01"), HP.Game.HP3.Automation.Hp3Autopilot.P(star.Location.X, star.Location.Y, 8f));
        Log(r, $"HFES01: {r.Where}; {Sals(r)}");
        WalkFighting(r, new Vector(-450f, -380f, 0f), 60 * 60);
        Log(r, $"hall's end: {r.Where} health {r.Hero.Health}; {Sals(r)}");
    }

    /// <summary>The tower's first floor (in progress): in through the portcullis onto Trigger15/Trigger1 (FloorOneWaveOne:
    /// the portcullis behind closes; FloorOneExit: the exit's portcullis closes); the imps' waves.</summary>
    internal static void HarryFloor1(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        r.WalkUntil(60 * 10, "into the tower", () => r.Hero.Location.X > -40f, HP.Game.HP3.Automation.Hp3Autopilot.P(-300f, -385f, 16f), HP.Game.HP3.Automation.Hp3Autopilot.P(0f, -390f, 16f));
        r.Idle(60 * 2);
        Log(r, $"tower: {r.Where}; {Movers(r, "Mover0", "Mover10", "ElevatorMover0", "Mover17")}; imps {Imps(r)}");
        if (Environment.GetEnvironmentVariable("DEV_DROP") is string drop)
        {
            // dev diagnosis: a cracker dropped onto the floor (x y z vx vy vz)
            Hp3NightTests.DevLooked = true;
            var v = drop.Split(' ').Select(float.Parse).ToArray();
            var wc = r.Hero.Spawn<WizardCracker>(r.Hero, "DevCracker", new Vector(v[0], v[1], v[2]));
            wc.Velocity = new Vector(v[3], v[4], v[5]);
            wc.SetPhysics(EPhysics.PHYS_Falling);
            for (int i = 0; i < 60; i++)
            {
                var before = wc.Location;
                r.Step(null);
                Log(r, $"  cracker {before} → {wc.Location} v {wc.Velocity} {wc.Physics} base {wc.Base?.ObjectName} coll {wc.bCollideActors}/{wc.bCollideWorld} del {wc.bDeleteMe}");
                if (wc.bDeleteMe || wc.Physics != EPhysics.PHYS_Falling) break;
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("DEV_IMPWATCH") != null)
        {
            Hp3NightTests.DevLooked = true;
            var c = FarCorner(r, new Vector(0f, -390f, 0f), 150f);
            for (int i = 0; i < 60 * 12; i++)
            {
                if ((c - r.Hero.Location).Size2D() < 20f) c = FarCorner(r, new Vector(0f, -390f, 0f), 150f);
                var input = new DeviceInput();
                new HP.Game.HP3.Automation.Hp3Autopilot(r.w, new[] { HP.Game.HP3.Automation.Hp3Autopilot.P(c.X, c.Y, 10f) }).Think(ref input);
                r.Step(new[] { input });
                if (i % 15 == 0) Log(r, $"  {r.Where} hp {r.Hero.Health}; " + string.Join("; ", r.w.Actors.OfType<Imp>().Where(m => !m.bDeleteMe).Select(m => $"{m.ObjectName} {m.Location} {m.Controller?.GetStateName()} wc {m.WCThrown?.ObjectName} {m.WCThrown?.Location} {m.WCThrown?.Physics} ground {m.WCThrown?.bOnGround} del {m.WCThrown?.bDeleteMe} base {m.WCThrown?.Base?.ObjectName} {m.WCThrown?.GetStateName()}")));
            }
            return;
        }
        FloorImps(r, "FloorOne", "ChallengeStar4", new Vector(0f, -390f, 0f), 150f);
        TakeShieldRide(r, "ChallengeStar4", "HFES02", "ElevatorMover0", -1536f);
    }

    /// <summary>The second floor (in progress): a cross of four arms round the first floor's platform; the fire crabs
    /// (FloorTwoCrab, woken by Trigger2 on arrival) knocked over and pushed by Rictusempra off the arms' ends (the
    /// crab triggers under them: FloorTwoCrabDisabled → Counter1 wave two, Counter6 wave three, Counter0 (eight) →
    /// HFES03).</summary>
    internal static void HarryFloor2(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Log(r, $"floor two: {r.Where}; crabs {Crabs(r)}");
        FloorCrabs(r, "ChallengeStar2", new Vector(0f, -385f, 0f), 530f, 480f, -1700f);
        TakeShieldRide(r, "ChallengeStar2", "HFES03", "ElevatorMover1", -3616f);
    }

    /// <summary>The third floor (in progress): an octagon; Trigger21 on arrival → Dispatcher4 (FloorThreeWaveOne,
    /// FloorThreeCrab: four crabs) — pushed off its four straight sides (the crab triggers below: Counter7 →
    /// FloorThreeWaveTwo: the chests rise on their lifts, the poxies fly out); the four poxies (Counter3 →
    /// FloorThreetoFloorFourDisp: HFES04).</summary>
    internal static void HarryFloor3(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        r.Idle(60 * 3, () => r.w.Actors.OfType<firecrab>().Any(c => !c.bDeleteMe && c.Location.Z > -3800f));
        Log(r, $"floor three: {r.Where}; crabs {Crabs(r)}");
        var d2 = r.w.FindActor("Dispatcher2");
        bool wave2 = false;
        r.AfterStep += () => wave2 |= d2.GetStateName().ToString() != "NormalTrigger";
        FloorCrabs(r, () => wave2 || r.w.Actors.OfType<Poxie>().Any(p => !p.bDeleteMe && !p.bHidden), new Vector(0f, -385f, 0f), 530f, 300f, -3800f, "FloorThreeWaveTwo (the chests)");
        Log(r, $"poxies: {Poxies(r)}");
        // the poxies (out of the chests once the lifts are up): each hit with Rictusempra (as Ch3Glacius' room G)
        var shield = r.w.FindActor("ChallengeStar3");
        bool In() => shield.Location.Z > -7000f;
        var centre3 = new Vector(0f, -385f, 0f);
        Walk(r, 60 * 4, () => (r.Hero.Location - new Vector(0f, -385f, r.Hero.Location.Z)).Size2D() < 30f, centre3);
        for (int round = 0; round < 60 && !In(); round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            var px = r.w.Actors.OfType<Poxie>().Where(p => !p.bDeleteMe && p.vulnerableToClass != null && p.bCollideActors && !p.bHidden && p.Location.Z > -3800f)
                .OrderBy(p => (p.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (px == null) { Dodge(r, 30, centre3, In); continue; }
            var locked = AimDodge(r, px, centre3);
            Dodge(r, 40, centre3, () => In() || px.bDeleteMe || px.IsInState("stateFallingToDeath"));
            Log(r, $"  {px.ObjectName} locked {locked?.ObjectName} {px.GetStateName()} hp {r.Hero?.Health}; {Poxies(r)}");
        }
        r.Idle(60 * 5, In);
        Assert.True(In(), $"the four poxies → Counter3 → HFES04 teleported in: {r.Where}; {Poxies(r)}");
        TakeShieldRide(r, "ChallengeStar3", "HFES04", "ElevatorMover0", -5952f);
    }

    /// <summary>Test player's dodge: strafing by input left and right (turning every 0.75 s, and back toward
    /// <paramref name="centre"/> when 200 UU off it sideways) — the poxies' pebbles are thrown at where the hero is.</summary>
    /// H3.29: the dodge's side and clock are the run's (<see cref="Run.DodgeDir"/>), no longer statics.
    static float DodgeStrafe(Run r, Vector centre)
    {
        var c = r.controller;
        var right = new Rotator(0, c.rCameraRot().Yaw + 16384, 0).Vector();
        var off = r.Hero.Location - centre; off.Z = 0f;
        if (++r.DodgeClock >= 45) { r.DodgeDir = -r.DodgeDir; r.DodgeClock = 0; }
        float side = off.X * right.X + off.Y * right.Y;
        if (side * r.DodgeDir > 200f) { r.DodgeDir = -r.DodgeDir; r.DodgeClock = 0; }
        return r.DodgeDir;
    }

    internal static void Dodge(Run r, int ticks, Vector centre, Func<bool> until)
    {
        for (int i = 0; i < ticks && !until(); i++) r.Step(new[] { new DeviceInput { aStrafe = DodgeStrafe(r, centre) } });
    }

    /// <summary>A cast by input while dodging: the camera turned at <paramref name="target"/>, fire held from the 10th
    /// tick, released once the cursor has held it 8 ticks. Returns the locked target (null: none within 5 s).</summary>
    internal static Actor AimDodge(Run r, Actor target, Vector centre)
    {
        var c = r.controller;
        int held = 0;
        for (int i = 0; i < 300 && held < 8 && !target.bDeleteMe; i++)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - c.vCameraStart()).Rotation();
            r.Step(new[] { new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 2000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 2000f, -1f, 1f),
                aStrafe = DodgeStrafe(r, centre),
                Buttons = i >= 10 ? DeviceButtons.Fire : DeviceButtons.None,
            } });
            held = (c.Cursor as SpellCursor)?.aCurrentTarget == target ? held + 1 : 0;
        }
        r.Step(new[] { new DeviceInput { aStrafe = DodgeStrafe(r, centre) } });   // release: the cast
        return held >= 8 ? target : null;
    }

    /// <summary>The fourth floor (in progress): Trigger12 on arrival → FloorFourWaveOne (imps), Counter9 (four) →
    /// FloorFourWaveTwo, Counter10 (six) → revealsaldis (the salamander doors, RevealSalamanders); Counter8 (twelve) →
    /// FinalExamCompleteDisp.</summary>
    internal static void HarryFloor4(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var centre = new Vector(0f, -385f, 0f);
        Log(r, $"floor four: {r.Where} health {r.Hero.Health}; imps {Imps(r)}");
        var d1 = r.w.FindActor("Dispatcher1");
        bool reveal = false;
        r.AfterStep += () => reveal |= d1.GetStateName().ToString() != "NormalTrigger";
        FloorImps(r, "FloorFour", () => reveal && !r.w.Actors.OfType<Imp>().Any(i => !i.bDeleteMe), centre, 250f, "revealsaldis (the salamanders)");
        Log(r, $"salamanders: {Sals(r)}; {Movers(r, "Mover9", "Mover2", "Mover8", "Mover3")}");
        var d11 = r.w.FindActor("Dispatcher11");
        bool complete = false;
        r.AfterStep += () => complete |= d11.GetStateName().ToString() != "NormalTrigger";
        // the four fire pits out behind the opened doors (W, S, N, E): Glacius on each burning pit (from the floor's edge in
        // front of its door), the salamanders frozen and broken as they come; each pit's final destroy counts
        var bases = new[] { "SalamanderBase0", "SalamanderBase1", "SalamanderBase3", "SalamanderBase4" }.Select(n => (SalamanderBase)r.w.FindActor(n)).ToList();
        for (int round = 0; round < 60 && !complete; round++)
        {
            if (r.Hero == null || KWCutScene.Playing(r.w) != null) { r.Idle(30); continue; }
            var s = r.w.Actors.OfType<Salamander>().Where(x => !x.bDeleteMe && !x.IsInState("Break") && !x.IsInState("Spawning") && !x.IsInState("DefaultState")
                    && Math.Abs(x.Location.Z - r.Hero.Location.Z) < 200f && (x.Location - r.Hero.Location).Size2D() < 700f)
                .OrderBy(x => (x.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (s != null)
            {
                Log(r, $"fight {s.ObjectName} {s.GetStateName()} at {s.Location}; {r.Where} health {r.Hero.Health}");
                Hp3GlaciusTests.CastUntil(r, s, () => s.bDeleteMe || s.IsInState("Break") || complete, 2);
                continue;
            }
            var pit = bases.Where(b => !b.bDeleteMe && b.IsInState("Burning")).OrderBy(b => (b.Location - r.Hero.Location).Size2D()).FirstOrDefault();
            if (pit == null) { r.Idle(30); continue; }
            var dpit = pit.Location - centre; dpit.Z = 0f;
            var front = centre + dpit.SafeNormal() * 420f;
            Walk(r, 60 * 4, () => (r.Hero.Location - new Vector(front.X, front.Y, r.Hero.Location.Z)).Size2D() < 24f, front);
            Log(r, $"pit {pit.ObjectName} {pit.GetStateName()} hid {pit.bHidden} coll {pit.bCollideActors}; {r.Where} health {r.Hero.Health}");
            Hp3GlaciusTests.CastUntil(r, pit, () => !pit.IsInState("Burning") || complete, 1);
        }
        r.Idle(60 * 5, () => complete);
        Log(r, $"floor four cleared: {r.Where} health {r.Hero.Health}; complete {complete}; {Sals(r)}; pads {string.Join(", ", r.w.Actors.OfType<SpongifyPad>().Select(p => $"{p.ObjectName} {p.Tag} {p.GetStateName()} at {p.Location}"))}");
        Assert.True(complete, $"floor four: the imps and salamanders → FinalExamCompleteDisp: {r.Where}; {Sals(r)}");
    }

    /// <summary>The way back up: FinalExamCompleteDisp raises the floaty platforms (JumpPads: Mover14 up 176 under the
    /// first pad; Mover12 and Mover15 slide in under the others) and readies the escape pads. A running jump onto
    /// Mover14; Spongify at each pad and the bounce: SpongifyPad0 (EscapePad1) → Mover12 by floor three, SpongifyPad1
    /// (EscapePad2) → Mover15 by floor two, SpongifyPad4 (EscapePad3) → the top (SpongifyTarget0, z ≈ 262).</summary>
    internal static void HarryEscape(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var m14 = (Mover)r.w.FindActor("Mover14");
        r.Idle(60 * 5, () => m14.KeyNum == 1 && !m14.bInterpolating);
        Log(r, $"escape: {r.Where} health {r.Hero.Health}; pads {Pads(r)}; {Movers(r, "Mover14", "Mover15", "Mover12")}");
        var p0 = r.w.FindActor("SpongifyPad0");
        var near = p0.Location + new Vector(r.Hero.Location.X - p0.Location.X, r.Hero.Location.Y - p0.Location.Y, 0f).SafeNormal() * 200f;
        Walk(r, 60 * 6, () => (r.Hero.Location - new Vector(near.X, near.Y, r.Hero.Location.Z)).Size2D() < 20f, near);
        // onto the floaty platform under the pad (bIsMountable; its top ≈ 96 over the floor): a running jump
        JumpToward(r, new Vector(-352f, -388f, 0f), 120f, 60 * 4, () => false);
        Log(r, $"jumped: {r.Where} base {r.Hero.Base?.ObjectName}");
        Assert.Same(m14, r.Hero.Base);
        foreach (var (pad, z) in new[] { ("SpongifyPad0", -3900f), ("SpongifyPad1", -1800f), ("SpongifyPad4", 0f) })
        {
            Hp3GlaciusTests.Bounce(r, pad);
            r.Idle(60);
            Log(r, $"after {pad}: {r.Where} base {r.Hero.Base?.ObjectName} health {r.Hero.Health}");
            Assert.True(r.Hero.Location.Z > z && r.Hero.Physics == EPhysics.PHYS_Walking, $"up by {pad}: {r.Where}");
        }
    }

    /// <summary>The top: the last floor (Mover17, FinalFloor) slid in under the landing; Trigger0 (passed in the bounce) →
    /// Dispatcher6: the bean bonanza and, after 4 s, FloorOneExit (the exit's portcullis Mover10 up). East through the
    /// exit onto HFES05 and CutSceneTrigger0 (HarryFinalExamFinalShield → its exit triggers EndChallengeTrigger0).</summary>
    internal static void HarryTop(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var exit = (Mover)r.w.FindActor("Mover10");
        Log(r, $"top: {r.Where} health {r.Hero.Health}; scenes {string.Join(", ", r.Scenes.TakeLast(3))}; {Movers(r, "Mover17", "Mover10", "Mover0")}");
        r.Idle(60 * 12, () => exit.KeyNum == 0 && !exit.bInterpolating);
        Log(r, $"exit open: {Movers(r, "Mover10")}");
        var mgr = Hp3Game.ChallengeStarManagerOf(r.w);
        var star = r.w.FindActor("ChallengeStar0");
        r.WalkUntil(60 * 15, "HFES05", () => mgr.HasChallengeStarBeenFound("HFES05"), HP.Game.HP3.Automation.Hp3Autopilot.P(150f, -390f, 16f), HP.Game.HP3.Automation.Hp3Autopilot.P(star.Location.X, star.Location.Y, 8f));
        Log(r, $"HFES05: {r.Where}; found {mgr.NumFound()}/{mgr.TotalInLevel()}");
        var cst = r.w.FindActor("CutSceneTrigger0");
        if (!r.Played("HarryFinalExamFinalShield"))
            Walk(r, 60 * 10, () => r.Played("HarryFinalExamFinalShield") || KWCutScene.Playing(r.w) != null, cst.Location);
        r.WaitScenes();
        r.Idle(60 * 5, () => Hp3Game.FinalExamPage(r.w) != null);
        Log(r, $"end: {r.Where}; scenes {string.Join(", ", r.Scenes.TakeLast(4))}; page {Hp3Game.FinalExamPage(r.w) != null} shields {Hp3Game.FinalExamShields(r.w)}");
    }

    static string Pads(Run r) => string.Join(", ", r.w.Actors.OfType<SpongifyPad>().Select(p => $"{p.ObjectName} {p.Tag} {p.GetStateName()} at {p.Location} → {p.Target?.ObjectName} {p.Target?.Location}"));

    static string Poxies(Run r) => string.Join(", ", r.w.Actors.OfType<Poxie>().Where(p => !p.bDeleteMe).Select(p => $"{p.ObjectName} {p.Location} {p.GetStateName()} hid {p.bHidden} vuln {p.vulnerableToClass?.Name}"));

    static string Crabs(Run r) => string.Join(", ", r.w.Actors.OfType<firecrab>().Where(c => !c.bDeleteMe).Select(c => $"{c.ObjectName} {c.Tag} {c.GetStateName()} at {c.Location}"));

    /// <summary>A floor's fire crabs by input, as FA1Ron's crab room (<see cref="RonDCrabs"/>): each crab, nearest to the
    /// end of the arm it is on first, knocked over and pushed by Rictusempra cast from the floor's centre side until it
    /// falls off the arm's end (<paramref name="armReach"/> from <paramref name="centre"/>, arms
    /// <paramref name="armHalf"/> wide); until the shield <paramref name="star"/> is teleported in.</summary>
    internal static void FloorCrabs(Run r, string star, Vector centre, float armReach, float armHalf, float belowZ)
    {
        var shield = r.w.FindActor(star);
        FloorCrabs(r, () => shield.Location.Z > -7000f, centre, armReach, armHalf, belowZ, $"the shield {star} teleported in");
    }

    internal static void FloorCrabs(Run r, Func<bool> In, Vector centre, float armReach, float armHalf, float belowZ, string what)
    {
        Vector ArmEnd(Vector at)
        {
            var d = at - centre;
            return Math.Abs(d.X) > Math.Abs(d.Y) ? centre + new Vector(Math.Sign(d.X) * (armReach + 150f), 0f, 0f) : centre + new Vector(0f, Math.Sign(d.Y) * (armReach + 150f), 0f);
        }
        for (int round = 0; round < 120 && !In(); round++)
        {
            r.WaitScenes();
            var crab = r.w.Actors.OfType<firecrab>().Where(c => !c.bDeleteMe && c.Location.Z > belowZ && Math.Abs(c.Location.Z - r.Hero.Location.Z) < 150f).OrderBy(c => (c.Location - ArmEnd(c.Location)).Size2D()).FirstOrDefault();
            if (crab == null) { r.Idle(30); continue; }
            var pit = ArmEnd(crab.Location);
            var toward = new Vector(pit.X - crab.Location.X, pit.Y - crab.Location.Y, 0f).SafeNormal();
            var stance = crab.Location - toward * 170f;
            // keep the stance on the cross (an arm's width about the axis it runs along)
            var ds = stance - centre;
            if (Math.Abs(toward.X) > 0.5f) ds = new Vector(Math.Clamp(ds.X, -armReach + 40f, armReach - 40f), Math.Clamp(ds.Y, -armHalf + 40f, armHalf - 40f), 0f);
            else ds = new Vector(Math.Clamp(ds.X, -armHalf + 40f, armHalf - 40f), Math.Clamp(ds.Y, -armReach + 40f, armReach - 40f), 0f);
            stance = centre + ds;
            Walk(r, 60 * 3, () => r.Hero == null || KWCutScene.Playing(r.w) != null || (r.Hero.Location - new Vector(stance.X, stance.Y, r.Hero.Location.Z)).Size2D() < 20f || crab.bDeleteMe, stance);
            if (crab.bDeleteMe || In()) continue;
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, crab);
            r.Step(null);
            r.Idle(40);
            Log(r, $"crab round {round}: {crab.ObjectName} {crab.Tag} at {crab.Location} {crab.GetStateName()} locked {locked?.ObjectName}; {r.Where} health {r.Hero.Health}");
        }
        r.Idle(60 * 5, In);
        Log(r, $"crabs cleared ({what}: {In()}): {r.Where} health {r.Hero.Health}; crabs {Crabs(r)}");
        Assert.True(In(), $"the crabs pushed off → {what}: {r.Where}; crabs {Crabs(r)}");
    }

    /// <summary>The floor's shield taken by input (walked onto: the floor's Trigger attached to the elevator fires the
    /// elevator triggers) and the ride down until the elevator <paramref name="elevator"/> stands at
    /// <paramref name="z"/>.</summary>
    internal static void TakeShieldRide(Run r, string star, string tag, string elevator, float z)
    {
        var s = r.w.FindActor(star);
        var m = (Mover)r.w.FindActor(elevator);
        var mgr = Hp3Game.ChallengeStarManagerOf(r.w);
        Log(r, $"{tag}: {s.ObjectName} at {s.Location} r {s.CollisionRadius} h {s.CollisionHeight} st {s.GetStateName()} hid {s.bHidden} coll {s.bCollideActors}; hero h {r.Hero.CollisionHeight}");
        // the shield hangs a hair above Harry's head (its cylinder's foot ≈ 0.7 UU over his): walked under and jumped at
        Walk(r, 60 * 10, () => mgr.HasChallengeStarBeenFound(tag) || (s.Location - r.Hero.Location).Size2D() < 8f, s.Location);
        for (int i = 0; i < 4 && !mgr.HasChallengeStarBeenFound(tag); i++)
        {
            Hp3Ch2Tests.Press(r, DeviceButtons.Jump);
            r.Idle(60, () => mgr.HasChallengeStarBeenFound(tag));
            r.Idle(60, () => r.Hero.Physics == EPhysics.PHYS_Walking);
        }
        Assert.True(mgr.HasChallengeStarBeenFound(tag), $"{tag} taken: {r.Where}");
        Log(r, $"{tag} taken: {r.Where}; {Movers(r, elevator)}");
        r.Idle(60 * 30, () => Math.Abs(m.Location.Z - z) < 1f && !m.bInterpolating);
        r.WaitScenes();
        r.Idle(60);
        Log(r, $"ride down: {r.Where} base {r.Hero.Base?.ObjectName}; {Movers(r, elevator)}; scenes {string.Join(", ", r.Scenes.TakeLast(3))}");
        Assert.True(Math.Abs(m.Location.Z - z) < 1f, $"{elevator} at {z}: {Movers(r, elevator)}");
    }

    /// <summary>A floor's imp waves by input (<see cref="Hp3Ch1Tests.FightImps"/>: their crackers caught and thrown back,
    /// moving round the floor between <paramref name="centre"/>'s four points); until the floor's shield
    /// (<paramref name="star"/>, teleported in by the floor's last counter) is there, then the shield taken (the floor's
    /// elevator trigger).</summary>
    internal static void FloorImps(Run r, string tagPrefix, string star, Vector centre, float reach)
    {
        var shield = r.w.FindActor(star);
        FloorImps(r, tagPrefix, () => shield.Location.Z > -7000f, centre, reach, $"the shield {star} teleported in");
    }

    internal static void FloorImps(Run r, string tagPrefix, Func<bool> In, Vector centre, float reach, string what)
    {
        for (int wave = 0; wave < 12 && !In(); wave++)
        {
            r.Idle(60 * 10, () => In() || r.w.Actors.OfType<Imp>().Any(i => !i.bDeleteMe && i.Tag.ToString().StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)));
            var imps = r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe && i.Tag.ToString().StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (imps.Length == 0) break;
            Log(r, $"wave {wave}: {Imps(r)}; health {r.Hero.Health}");
            Hp3Ch1Tests.FightImps(r.w, r.host, r.controller, Assert.IsAssignableFrom<HPHeroPawn>(r.Hero), r.o, imps,
                k => FarCorner(r, centre, reach), rounds: 40, keepMoving: true);
        }
        r.Idle(60 * 5, In);
        Log(r, $"{tagPrefix} cleared ({what}: {In()}): {r.Where} health {r.Hero.Health}");
        Assert.True(In(), $"the {tagPrefix} waves beaten → {what}: {r.Where}");
    }

    /// <summary>Test player's choice of where to stand (an imp close by evades instead of throwing): of the floor's four
    /// corners (<paramref name="reach"/> out from <paramref name="centre"/> on both axes) the one farthest from the
    /// nearest live imp, other than where the hero stands.</summary>
    internal static Vector FarCorner(Run r, Vector centre, float reach)
    {
        var imps = r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe).ToList();
        var corners = new[] { new Vector(reach, reach, 0f), new Vector(-reach, reach, 0f), new Vector(-reach, -reach, 0f), new Vector(reach, -reach, 0f) }.Select(d => centre + d)
            .Where(c => (c - r.Hero.Location).Size2D() > 100f).ToList();
        return corners.OrderByDescending(c => imps.Count == 0 ? 0f : imps.Min(i => (i.Location - c).Size2D())).First();
    }

    static string Imps(Run r) => string.Join(", ", r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe).Select(i => $"{i.ObjectName} {i.Tag} {i.Location} {i.Controller?.GetStateName()}"));

    static string Sals(Run r) => "salamanders " + string.Join(", ", r.w.Actors.OfType<Salamander>().Where(s => !s.bDeleteMe && Math.Abs(s.Location.Z - r.Hero.Location.Z) < 400f).Select(s => $"{s.ObjectName} {s.Location} {s.GetStateName()}"));

    /// <summary>Walks by input toward <paramref name="goal"/> (a straight line), stopping to fight (Glacius, then
    /// Rictusempra: <see cref="Hp3GlaciusTests.CastUntil"/>) any awake salamander within 700 UU.</summary>
    internal static void WalkFighting(Run r, Vector goal, int ticks)
    {
        Salamander Threat() => r.w.Actors.OfType<Salamander>().Where(s => !s.bDeleteMe && !s.IsInState("Break") && !s.IsInState("DefaultState") && !s.IsInState("Spawning")
            && (s.Location - r.Hero.Location).Size() < 700f && Math.Abs(s.Location.Z - r.Hero.Location.Z) < 200f).OrderBy(s => (s.Location - r.Hero.Location).Size()).FirstOrDefault();
        float t0 = r.w.Level.TimeSeconds;
        for (int round = 0; round < 40 && (goal - r.Hero.Location).Size2D() > 24f && (r.w.Level.TimeSeconds - t0) * 60f < ticks; round++)
        {
            var s = Threat();
            if (s != null)
            {
                Log(r, $"fight {s.ObjectName} {s.GetStateName()} at {s.Location}; {r.Where} health {r.Hero.Health}");
                Hp3GlaciusTests.CastUntil(r, s, () => s.bDeleteMe || s.IsInState("Break"), 3);
                continue;
            }
            for (int i = 0; i < 60 * 30 && Threat() == null && (goal - r.Hero.Location).Size2D() > 24f; i++)
            {
                var input = new DeviceInput();
                new HP.Game.HP3.Automation.Hp3Autopilot(r.w, new[] { HP.Game.HP3.Automation.Hp3Autopilot.P(goal.X, goal.Y, 16f) }).Think(ref input);
                r.Step(new[] { input });
            }
        }
        Assert.True((goal - r.Hero.Location).Size2D() <= 40f, $"at {goal}: {r.Where}; {Sals(r)}");
    }

    static (string, Action<Run>)[] HarryStages => new (string, Action<Run>)[]
    {
        ("a", HarryA),
        ("glac", HarryGlacius),
        ("slide", HarrySlide),
        ("hall", HarryHall),
        ("f1", HarryFloor1),
        ("f2", HarryFloor2),
        ("f3", HarryFloor3),
        ("f4", HarryFloor4),
        ("up", HarryEscape),
        ("top", HarryTop),
        ("dev", HarryDev),
    };

    /// <summary>The dev stage (looks only).</summary>
    internal static void HarryDev(Run r) { if (DevRoutes(r) | DevLook(r)) return; }

    /// <summary>
    /// HP3_FA3Harry by input from its opening (10310HarryExamIntro) to the exam page and on (H3.24): Glacius at the
    /// frozen stream (the tutorial's gates open); the ice run down its four-turn helix and off its end into the
    /// salamanders' hall; HFES01; the hall's two salamanders frozen and broken; into the tower: floor one's imp waves
    /// (crackers caught and thrown back; HFES02 teleported in, jumped at: the elevator down), floor two's fire crabs pushed
    /// off its cross's arms (HFES03), floor three's crabs off its octagon and the four poxies out of the chests (dodged,
    /// Rictusempra; HFES04), floor four's imp waves, the four fire pits behind the opened doors (Glacius) and their
    /// salamanders (FinalExamCompleteDisp); a running jump onto the floaty platform, the three escape pads up the tower
    /// (Spongify), the last floor slid in; the exit's portcullis up, HFES05 (HarryFinalExamFinalShield) → all five shields:
    /// 10500HarryExmExitWIN, the page, Exit → the travel to HP3_GroundsHub.
    /// </summary>
    [SkippableFact]
    public void Harry_ByInput_WholeExam()
    {
        var r = StartHarry(_o);
        foreach (var (name, play) in HarryStages)
        {
            if (name == "dev") break;
            _o.WriteLine($"== {name}");
            play(r);
        }
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        foreach (var tag in new[] { "HFES01", "HFES02", "HFES03", "HFES04", "HFES05" }) Assert.True(m.HasChallengeStarBeenFound(tag), $"{tag} by input");
        Assert.True(r.Played("HarryFinalExamFinalShield"));
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; found {m.NumFound()}/{m.TotalInLevel()}; health {r.Hero?.Health}");
        Assert.True(r.Played("10500HarryExmExitWIN"), "10500HarryExmExitWIN should play");
        Assert.NotNull(Hp3Game.FinalExamPage(r.w));
        Assert.Equal(5, Hp3Game.FinalExamShields(r.w));
        r.WaitScenes();
        Assert.True(Hp3Game.ChooseFinalExam(r.w, true));   // the player's click on the page's Exit (see FinalExam.cs)
        r.Idle(60 * 20, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} travel {Hp3Game.PendingTravel(r.w)}");
        foreach (var l in CutLog.Lines(r.w).TakeLast(8)) _o.WriteLine("  log " + l);
        Assert.StartsWith("HP3_GroundsHub", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Harry_Dev()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = StartHarry(_o);
        try { Hp3NightTests.DevStages(r, "fa3harry", HarryStages); }
        finally { DevImage(r); }
    }
}
