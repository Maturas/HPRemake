using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content7: HP3_Ch2DraconiforsB (the transfiguration challenge's second map, GState060, from map A's
/// ChangeLevelTrigger1) by input.
/// </summary>
public class Hp3Ch2BTests
{
    readonly ITestOutputHelper _o;
    public Hp3Ch2BTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Map B as the travel from map A loads it (GState060), map A's found stars carried over
    /// (ChallengeStarManager.RestoreFound, as Hp3Simulation.ApplyTravel); waits for the level-start scenes.</summary>
    internal static Run Start(ITestOutputHelper o, string carriedStars = null, string map = "HP3_Ch2DraconiforsB")
    {
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE060";
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0), "slot 0 could not join");
        if (carriedStars != null) Hp3Game.ChallengeStarManagerOf(w).RestoreFound(carriedStars);
        var r = new Run { w = w, host = host, controller = Hp3Game.GetHeroController(w), o = o };
        for (int quiet = 0, i = 0; quiet < 60 && i < 60 * 120; i++)
        {
            r.Step(null);
            quiet = KWCutScene.Playing(w) == null && r.controller.Pawn != null ? quiet + 1 : 0;
        }
        return r;
    }

    static string Dir => Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));

    /// <summary>Probe (HP_PROBE=1): map B's start — scenes, the hero, a height map round the start (PROBE_BOX x0,y0,x1,y1,step,fromZ,baseZ).</summary>
    [SkippableFact]
    public void Ch2B_ExploreStart()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var r = Start(_o, null, Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch2DraconiforsB");
        _o.WriteLine($"start: {r.Where}; scenes {string.Join(", ", r.Scenes)}; ctrl {r.controller.GetStateName()}; stars {Hp3Game.ChallengeStarManagerOf(r.w).NumFound()}/{Hp3Game.ChallengeStarManagerOf(r.w).TotalInLevel()} level id {r.w.Level.ID}");
        var box = (Environment.GetEnvironmentVariable("PROBE_BOX") ?? "1900,-400,3300,1000,16,900,-300").Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Hp3Ch2Tests.HeightMap(r.Hero, new[] { box[0], box[1], box[2], box[3], box[4] }, box[5], box[6], Environment.GetEnvironmentVariable("PROBE_FILE") ?? "hp3_ch2b_height_start.txt");
    }
    /// <summary>Probe (HP_PROBE=1, PROBE_OBJECTS=comma list of object names): every field of those actors of map B
    /// (GState060) that differs from its class default. Output: work\logs\sim\hp3_ch2b_props.txt.</summary>
    [SkippableFact]
    public void Ch2B_Props()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch2DraconiforsB");
        w.Ue2GameStateOption = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE060";
        w.BeginPlay();
        var names = (Environment.GetEnvironmentVariable("PROBE_OBJECTS") ?? "").Split(',').Select(x => x.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();
        foreach (var a in w.Actors.Where(a => a != null && (names.Contains(a.ObjectName.ToString()) || names.Contains(a.GetType().Name))))
        {
            lines.Add($"== {a.GetType().Name} {a.ObjectName} gs {a.bInCurrentGameState} at {a.Location} rot {a.Rotation} tag {a.Tag} event {a.Event} state {a.GetStateName()}");
            object def = null;
            try { def = Activator.CreateInstance(a.GetType()); } catch { }
            for (var t = a.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    object v, d = null;
                    try { v = f.GetValue(a); if (def != null) d = f.GetValue(def); } catch { continue; }
                    string sv = v is Array arr ? string.Join("|", arr.Cast<object>().Select(x => x?.ToString())) : v?.ToString();
                    string sd = d is Array arr2 ? string.Join("|", arr2.Cast<object>().Select(x => x?.ToString())) : d?.ToString();
                    if (sv != sd && sv != null && sv.Length < 400) lines.Add($"   {t.Name}.{f.Name} = {sv}");
                }
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(Dir, "hp3_ch2b_props.txt"), lines);
    }
    static int Wrap(int a) { a &= 65535; return a >= 32768 ? a - 65536 : a; }
    static Hp3Autopilot.Waypoint P(float x, float y, float r = 20f) => Hp3Autopilot.P(x, y, r);

    /// <summary>Casts at exactly <paramref name="target"/>: aims (fire held) until the cursor locks it — a lock on a
    /// neighbour is let go (fire released) and the aim tried again — then holds and releases.</summary>
    internal static bool CastExact(Run r, Actor target, int holdTicks = 60)
    {
        for (int tries = 0; tries < 5; tries++)
        {
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, target);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} locked {locked?.ObjectName} aiming at {target.ObjectName}");
            if (locked == target)
            {
                Hp3InsideHubTests.HoldAim(r, target, holdTicks);
                r.Step(null);
                return true;
            }
            // Let go (no cast completes without the release on a locked target? the release casts at the neighbour) —
            // look away first so the release has no target.
            for (int i = 0; i < 20; i++) r.Step(new[] { new DeviceInput { aLookUp = -1f, Buttons = DeviceButtons.Fire } });
            r.Idle(60);
        }
        return false;
    }

    /// <summary>Casts at <paramref name="target"/> until <paramref name="done"/> (at most <paramref name="tries"/> casts).</summary>
    internal static void CastUntil(Run r, Actor target, Func<bool> done, int tries = 4, int settle = 60)
    {
        for (int i = 0; i < tries && !done(); i++)
        {
            Hp3Ch2Tests.CastAt(r, target);
            r.Idle(settle, done);
        }
    }

    /// <summary>
    /// Part H (the start room): the rotating blocks (Jrotblock1-3, ElevatorMovers of the puzzle Jrotblocks, a quarter turn
    /// per hit: Depulso at the RictusempraTrigger on each block's face → RoundRobin → the next ElevatorTrigger) set to the
    /// star door's combination (PuzzleMover0: block 1 at key 0, block 2 at key 3, block 3 at key 1) — the door rises and
    /// Hermione takes the star DLBS01 from its alcove.
    /// </summary>
    internal static void SectionStartBlocks(Run r)
    {
        var mgr = Hp3Game.ChallengeStarManagerOf(r.w);
        Hp3Ch2Tests.Walk(r, 60 * 20, "walk before the blocks", P(2655f, 120f, 16f), P(2655f, 200f, 12f));
        var blocks = new[] { "ElevatorMover12", "ElevatorMover14", "ElevatorMover10" }.Select(n => (Mover)r.w.FindActor(n)).ToArray();
        var faces = new[] { "RictusempraTrigger5", "RictusempraTrigger6", "RictusempraTrigger1" }.Select(n => r.w.FindActor(n)).ToArray();
        int[] want = { 0, 3, 1 };
        // The three faces are stacked 70 uu apart: a cast can hit a neighbour's face (that block turns instead) — the
        // test casts again at whichever block is still wrong.
        for (int i = 0; i < 24 && !blocks.Select(m => (int)m.KeyNum).SequenceEqual(want); i++)
        {
            int b = Enumerable.Range(0, 3).First(j => blocks[j].KeyNum != want[j]);
            var keys = blocks.Select(m => m.KeyNum).ToArray();
            // The top face is cast at from farther back (closer, the cursor locks the middle face).
            float y = b == 2 ? float.Parse(Environment.GetEnvironmentVariable("PROBE_TOPY") ?? "-60", System.Globalization.CultureInfo.InvariantCulture) : 200f;
            if (MathF.Abs(r.Hero.Location.Y - y) > 20f) Hp3Ch2Tests.Walk(r, 60 * 10, "step to the cast spot", P(2655f, y, 12f));
            Hp3Ch2Tests.CastAt(r, faces[b]);
            r.Idle(60 * 2, () => !blocks.Select(m => m.KeyNum).SequenceEqual(keys) && !blocks.Any(m => m.bInterpolating));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} keys {string.Join(",", blocks.Select(m => m.KeyNum))}");
        }
        Assert.Equal(want, blocks.Select(m => (int)m.KeyNum).ToArray());
        var door = (Mover)r.w.FindActor("PuzzleMover0");
        r.Idle(60 * 4, () => door.KeyNum == 1 && !door.bInterpolating);
        Assert.Equal(1, door.KeyNum);
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk into the star alcove", P(2655f, 200f, 20f), P(2500f, 300f, 20f), P(2470f, 560f, 20f), P(2440f, 640f, 12f), P(2418f, 688f, 10f));
        r.Idle(30);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} alcove: {r.Where}; stars {mgr.NumFound()}");
        Assert.True(mgr.HasChallengeStarBeenFound("DLBS01"), $"DLBS01 picked up: {r.Where}");
    }

    /// <summary>Part H's door: Alohomora at the padlock (AlohomoraPadLock2 → Hdoordis: Hdoorlock, Hdoor open); Hermione
    /// walks through into the bundimun hall (Trigger37: Ibundi rises, Hdoor shuts behind her).</summary>
    internal static void SectionHDoor(Run r)
    {
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk to the padlock", P(2600f, 300f, 30f), P(2850f, 170f, 20f), P(2930f, 168f, 12f));
        var lockA = r.w.FindActor("AlohomoraPadLock2");
        var hdoor = (Mover)r.w.FindActor("Mover80");
        CastUntil(r, lockA, () => hdoor.KeyNum == 1 || hdoor.bInterpolating, 3, 60 * 3);
        r.Idle(60 * 3, () => hdoor.KeyNum == 1 && !hdoor.bInterpolating);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} Hdoor key {hdoor.KeyNum}; lock {((Mover)r.w.FindActor("Mover81")).KeyNum}; {r.Where}");
        Assert.Equal(1, hdoor.KeyNum);
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk through the H door", P(3000f, 180f, 20f), P(3150f, 200f, 20f), P(3300f, 240f, 20f));
        r.Idle(60);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} hall: {r.Where}; scenes {string.Join(", ", r.Scenes)}; Ibundi {(r.w.FindActor("Bundimun6") as Pawn)?.Controller?.GetStateName()}");
    }

    static string Snap(string name) => System.IO.Path.Combine(Dir, $"hp3_ch2b_{name}.snap");

    /// <summary>Probe (HP_PROBE=1, PROBE_ROUTE): map B's sections in turn, snapshots between them (PROBE_FROM=snapshot name
    /// restores one instead of playing the earlier sections).</summary>
    [SkippableFact]
    public void Ch2B_Explore()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var r = Start(_o);
        string from = Environment.GetEnvironmentVariable("PROBE_FROM");
        string route = Environment.GetEnvironmentVariable("PROBE_ROUTE") ?? "blocks,hdoor";
        if (from != null) { Hp3Ch2Tests.RestoreRun(r, System.IO.File.ReadAllBytes(Snap(from))); _o.WriteLine($"restored {from}: {r.Where}"); }
        foreach (var step in route.Split(','))
        {
            switch (step)
            {
                case "blocks": SectionStartBlocks(r); break;
                case "hdoor": SectionHDoor(r); break;
                case "i": SectionI(r); break;
                case "jrabbit": SectionJRabbit(r); break;
                case "jj": SectionJJ(r); break;
                case "kstar": SectionKStar(r); break;
                case "k": SectionK(r); break;
                case "lwalk": SectionLWalk(r); break;
                case "ldragon": SectionLFlight(r, SectionLDragon(r)); break;
                case "lfinal": SectionLFinal(r); break;
                case "chamber": SectionChamberToQuidditch(r, r.Played("6512DracFinal_WIN")); break;
                case "nav": NavTo(r, Environment.GetEnvironmentVariable("PROBE_GOAL"), 200f); break;
            }
            System.IO.File.WriteAllBytes(Snap(step), r.host.Snapshot());
        }
    }
    internal static string BundiState(Run r, string name) => r.w.FindActor(name) is Pawn p && !p.bDeleteMe ? $"{p.Controller?.GetStateName()} at {p.Location} col {p.bCollideActors}/{p.bBlockPlayers} proj {p.bProjTarget}" : "gone";

    /// <summary>
    /// A bundimun by input: Rictusempra at it once it has risen (a spell target) until it is knocked dizzy (DoFreeze);
    /// then, with <paramref name="stomp"/>, Hermione runs at it and jumps onto it (PawnLandedOnMe on a frozen bundimun:
    /// PlayBounce, the goodies), else it sinks by itself (DoFall) — destroyed either way (its DestroyedEvent).
    /// </summary>
    internal static void BeatBundimun(Run r, string name, bool stomp)
    {
        var b = Assert.IsAssignableFrom<Pawn>(r.w.FindActor(name));
        var c = b.Controller;
        r.Idle(60 * 5, () => b.bProjTarget);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {name}: {BundiState(r, name)}; {r.Where}");
        Assert.True(b.bProjTarget, $"{name} rises: {BundiState(r, name)}");
        for (int i = 0; i < 4 && !b.bDeleteMe && !c.IsInState("DoFreeze") && !c.IsInState("DoRictoHit"); i++)
        {
            Hp3Ch2Tests.CastAt(r, b);
            r.Idle(60, () => c.IsInState("DoRictoHit") || c.IsInState("DoFreeze"));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast at {name}: {BundiState(r, name)}");
        }
        Assert.True(c.IsInState("DoRictoHit") || c.IsInState("DoFreeze"), $"{name} knocked dizzy: {BundiState(r, name)}");
        if (stomp)
        {
            r.Idle(60 * 2, () => c.IsInState("DoFreeze"));
            var hero = r.Hero;
            bool jumped = false;
            for (int t = 0; t < 60 * 4 && !b.bDeleteMe && !c.IsInState("PlayBounce"); t++)
            {
                var to = b.Location - hero.Location;
                int err = Wrap(to.Rotation().Yaw - r.controller.rCameraRot().Yaw);
                var din = new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f) };
                if (Math.Abs(err) < 3000 && to.Size2D() > 10f) din.aForward = 1f;
                if (!jumped && to.Size2D() < 110f && hero.Physics == EPhysics.PHYS_Walking) { din.Buttons = din.Pressed = DeviceButtons.Jump; jumped = true; }
                if (jumped && hero.Physics == EPhysics.PHYS_Walking && to.Size2D() < 200f && t % 40 == 0) jumped = false;
                r.Step(new[] { din });
            }
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} stomp {name}: {BundiState(r, name)}; {r.Where}");
        }
        r.Idle(60 * 10, () => b.bDeleteMe);
        Assert.True(b.bDeleteMe, $"{name} destroyed: {BundiState(r, name)}");
    }

    /// <summary>Part I: the bundimun Ibundi in the hall (risen by Trigger37) is beaten (its DestroyedEvent opens Iport);
    /// Hermione walks north through Iport and the I door (Trigger40) into the fountain court (part J).</summary>
    internal static void SectionI(Run r)
    {
        Hp3Ch2Tests.Walk(r, 60 * 90, "walk toward the bundimun", P(3400f, 380f, 20f));
        r.WaitScenes();
        Assert.True(r.Played("6506SP2BundIntro"), "McGonagall's bundimun lesson");
        BeatBundimun(r, "Bundimun6", Environment.GetEnvironmentVariable("PROBE_STOMP") != null);
        var iport = (Mover)r.w.FindActor("Mover21");
        r.Idle(60 * 4, () => iport.KeyNum == 1 && !iport.bInterpolating);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} Iport key {iport.KeyNum}; {r.Where}");
        Assert.Equal(1, iport.KeyNum);
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk through Iport and the I door", P(3424f, 700f, 20f), P(3424f, 950f, 16f), P(3424f, 1100f, 16f), P(3424f, 1300f, 20f), P(3424f, 1550f, 20f));
        r.Idle(60);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} court: {r.Where}; scenes {string.Join(", ", r.Scenes)}; Idoor {((Mover)r.w.FindActor("Mover50")).KeyNum}");
    }
    /// <summary>
    /// Part J (the fountain court): Hermione walks round the fountain (clear of the bundimuns' wake-up triggers) to the
    /// Lapifors statue in the west nook (LapiforsStatue4); the rabbit hops east across the court, eats the grass in the
    /// east passage (LapiforGrassWall2) and digs LapiforDirtMound1 on its plate (JRabbitDigs → Trigger55:
    /// QCDracon_FountainStar ends the spell; Jstardis: the fountain, Jstarmover, Jstarspawner teleports the star DLBS02 to
    /// the fountain).
    /// </summary>
    internal static void SectionJRabbit(Run r)
    {
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk round the fountain to the rabbit statue", P(3330f, 1700f, 24f), P(3150f, 1950f, 24f), P(2900f, 1984f, 20f), P(2820f, 1984f, 16f));
        Hp3Ch2Tests.BecomeRabbit(r, "LapiforsStatue4", 200f);
        r.WaitScenes(60f);
        Hp3Ch2Tests.Climb(r, "hop across the court to the east passage", (2900f, 1984f, 250f, 0f), (3000f, 1700f, 250f, 0f), (3700f, 1690f, 250f, 0f), (3950f, 1984f, 250f, 0f), (4150f, 1984f, 250f, 0f));
        Hp3Ch2Tests.EatGrass(r, "LapiforGrassWall2", new Vector(4200f, 1981f, 0f));
        Hp3Ch2Tests.Dig(r, "LapiforDirtMound1", new Vector(4350f, 1981f, 0f));
        Hp3Ch2Tests.HopIntoTheHole(r, "LapiforDirtMound1", new Vector(4420f, 1982f, 0f), "QCDracon_FountainStar");
        r.Idle(60 * 3);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after J: {r.Where}; DLBS02 at {r.w.FindActor("ChallengeStar3")?.Location}; Jstarmover {((Mover)r.w.FindActor("Mover0")).KeyNum} at {r.w.FindActor("Mover0").Location}");
    }
    /// <summary>
    /// Part J's star and door, part JJ (the imp hall): Hermione walks round the east side of the fountain (clear of the
    /// bundimuns' triggers) to the star DLBS02 the rabbit's dig brought out, north through the J door (Trigger29) into the
    /// hall (Trigger39, activated on untouch: the HP3 AActor::IsOverlapping cylinder of its 384 radius left — the door shuts, JJimpsdis — the imps spawn, the fight manager JJimpsman starts); the imps are
    /// fought by input (their crackers thrown back, <see cref="Hp3Ch1Tests.FightImps"/>); the manager's JJdoordis opens
    /// the JJ door (and the reward chests).
    /// </summary>
    internal static void SectionJJ(Run r)
    {
        var mgr = Hp3Game.ChallengeStarManagerOf(r.w);
        var star = r.w.FindActor("ChallengeStar3");
        Hp3Ch2Tests.Walk(r, 60 * 40, "walk round the fountain to the star DLBS02", P(3150f, 1950f, 24f), P(3330f, 1700f, 24f), P(3700f, 1750f, 24f), P(3700f, 2250f, 24f),
            P(star.Location.X, star.Location.Y, 12f));
        r.Idle(30);
        Assert.True(mgr.HasChallengeStarBeenFound("DLBS02"), $"DLBS02 picked up: {r.Where}");
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk north through the J door into the imp hall", P(3428f, 2600f, 16f), P(3428f, 2760f, 12f), P(3428f, 2950f, 12f), P(3435f, 3150f, 16f), P(3435f, 3300f, 20f), P(3435f, 3620f, 20f));
        r.Idle(60 * 4);
        var imps = r.w.AllActors<Imp>("JJimps").ToArray();
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} imp hall: {r.Where}; imps {imps.Length}: {string.Join(", ", imps.Select(i => $"{i.ObjectName} {i.Location} {i.Controller?.GetStateName()}"))}; manager {r.w.FindActor("ImpCombatManager1").GetStateName()}");
        var hero = Assert.IsAssignableFrom<HPHeroPawn>(r.Hero);
        // GState060 has no imp tagged JJimps (the spawners only flash): the manager finds none, BossDefeated at once.
        if (imps.Length > 0) Hp3Ch1Tests.FightImps(r.w, r.host, r.controller, hero, r.o, imps, round => round % 2 == 0 ? new Vector(3435f, 3450f, 0f) : new Vector(3350f, 3600f, 0f), rounds: 24, waitTicks: 60 * 20);
        var jjdoor = (Mover)r.w.FindActor("Mover41");
        r.Idle(60 * 8, () => jjdoor.KeyNum == 1 && !jjdoor.bInterpolating);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} imps beaten: {r.Where}; JJdoor {jjdoor.KeyNum}; health {hero.Health}");
        Assert.Equal(1, jjdoor.KeyNum);
    }
    /// <summary>Part K: through the JJ door (Trigger31 shuts it behind), across the spongify room to the K door's trigger
    /// (Trigger22: the K door swings open) and on east (Trigger30, on untouch, shuts it).</summary>
    internal static void SectionK(Run r)
    {
        var kdoor = (Mover)r.w.FindActor("Mover24");
        if (r.Hero.Location.Y < 4300f)
            Hp3Ch2Tests.Walk(r, 60 * 30, "walk through the JJ door to the K room", P(3420f, 3900f, 20f), P(3420f, 4150f, 16f), P(3420f, 4350f, 20f));
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk to the K door", P(3650f, 4469f, 20f), P(3800f, 4469f, 12f));
        Hp3Ch2Tests.Walk(r, 60 * 10, "touch the K door's trigger", P(3870f, 4469f, 8f));
        r.Idle(60 * 2, () => kdoor.KeyNum == 1 && !kdoor.bInterpolating);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} K door {kdoor.KeyNum}: {r.Where}");
        Assert.Equal(1, kdoor.KeyNum);
        Hp3Ch2Tests.Walk(r, 60 * 20, "walk through the K door", P(4000f, 4469f, 12f), P(4150f, 4469f, 20f), P(4180f, 4300f, 20f));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} past K: {r.Where}");
    }

    /// <summary>Probe step: NavWalk (the map's path network) to PROBE_GOAL (an actor name).</summary>
    internal static void NavTo(Run r, string goal, float within)
    {
        var a = r.w.FindActor(goal);
        Hp3InsideHubTests.NavWalk(r, a, 60 * 60, $"walk to {goal}", () => r.Hero != null && (r.Hero.Location - a.Location).Size2D() < within);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} at {goal}: {r.Where}");
    }
    /// <summary>Part L's approach: from the K door round the L rooms' south corridors (north, east along y 4030, through
    /// the middle room, east again, south down the east corridor past the bundimun Lbundi1) into the big hall and west up
    /// onto the dragon statue's platform.</summary>
    internal static void SectionLWalk(Run r)
    {
        Hp3Ch2Tests.Walk(r, 60 * 60, "walk round to the big hall", P(4180f, 4050f, 20f), P(4790f, 4040f, 20f), P(4790f, 4300f, 20f), P(5000f, 4320f, 20f),
            P(5000f, 4040f, 20f), P(5250f, 4030f, 20f), P(5450f, 4040f, 20f), P(5450f, 4300f, 20f), P(5246f, 4420f, 20f), P(5246f, 4700f, 16f), P(5246f, 4840f, 20f),
            P(4700f, 4900f, 24f), P(4400f, 4960f, 24f));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} big hall: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
    }

    /// <summary>Part L's dragon: Depulso at the plate on the platform's north side (SpellTrigger0: Lrictaplate, Ldracportdis
    /// → the dragon's port opens), Draconifors at the statue on its pillar (DraconisForsStatue4).</summary>
    internal static AviforPawn SectionLDragon(Run r)
    {
        Hp3Ch2Tests.Walk(r, 60 * 40, "walk round the hall's north rooms onto the dragon platform", P(4900f, 5030f, 24f), P(5450f, 5040f, 20f), P(5450f, 5260f, 20f),
            P(4500f, 5260f, 20f), P(4300f, 5250f, 20f), P(4150f, 5150f, 16f));
        var port = (Mover)r.w.FindActor("Mover44");
        CastUntil(r, r.w.FindActor("SpellTrigger0"), () => port.KeyNum == 1 || port.bInterpolating, 3, 60 * 3);
        r.Idle(60 * 3, () => port.KeyNum == 1 && !port.bInterpolating);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} Ldracport {port.KeyNum}, Lrictaplate {((Mover)r.w.FindActor("Mover39")).KeyNum}: {r.Where}");
        Assert.Equal(1, port.KeyNum);
        var statue = r.w.FindActor("DraconisForsStatue4");
        Hp3Ch2Tests.Walk(r, 60 * 20, "walk before the dragon statue", P(4150f, 5000f, 16f), P(4090f, 4990f, 12f));

        for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
        {
            Hp3Ch2Tests.CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes(60f);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bird: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        return bird;
    }

    static readonly float[] LAir = { 3880f, 3950f, 380f, 5150f, 5350f, 1250f };

    /// <summary>Part L's flight: the bird flies out through the port and up to the fire (DraconisForsFirePowerup1), south to
    /// the perch (DraconisforsPerch7) and lights the torch (SpellTrigger6: QCDracon_TorchSpongQCdis — QCDracon_TorchSpong
    /// ends the spell, Lspongyplate slides off the pad); the legs are planned with <see cref="Hp3Ch2Tests.FlightPath"/>.</summary>
    internal static void SectionLFlight(Run r, AviforPawn bird)
    {
        var pickup = r.w.FindActor("DraconisForsFirePowerup1");
        var leg = Hp3Ch2Tests.FlightPath(bird, LAir, 32f, bird.Location + new Vector(0f, 0f, 40f), pickup.Location);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} path to the fire: {(leg == null ? "none" : string.Join(" ", leg))}");
        Hp3Ch2Tests.FlyThrough(r, bird, leg ?? new List<Vector>(), () => bird.FlameAmmo > 0);
        Hp3Ch2Tests.FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 15, () => bird.FlameAmmo > 0);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} fire: {r.Where} ammo {bird.FlameAmmo}");
        Assert.Equal(1, bird.FlameAmmo);
        var perch = r.w.FindActor("DraconisforsPerch7");
        leg = Hp3Ch2Tests.FlightPath(bird, LAir, 32f, bird.Location, perch.Location + new Vector(0f, 0f, 60f));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} path to the perch: {(leg == null ? "none" : string.Join(" ", leg))}");
        Hp3Ch2Tests.FlyThrough(r, bird, leg ?? new List<Vector>());
        Hp3Ch2Tests.PerchAndLight(r, bird, "DraconisforsPerch7", "SpellTrigger6", 300f, 24f);
        r.Idle(60 * 4, () => r.Played("QCDracon_TorchSpong"));
        r.WaitScenes(60f);
        r.Idle(60 * 2, () => r.Hero is Hermione);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} torch lit: {r.Where}; scenes {string.Join(", ", r.Scenes)}; Lspongyplate {((Mover)r.w.FindActor("Mover53")).KeyNum}");
        Assert.True(r.Played("QCDracon_TorchSpong"), "the torch's scene");
        Assert.IsType<Hermione>(r.Hero);
    }
    /// <summary>Spongify at the pad, then onto it (a jump when on it): launched toward its target; until the hero is above
    /// <paramref name="aboveZ"/> and walking (or <paramref name="until"/>).</summary>
    internal static void SpongifyAndRide(Run r, SpongifyPad pad, float aboveZ, Func<bool> until)
    {
        CastUntil(r, pad, () => pad.IsInState("stateEnabled"), 3, 60 * 2);
        Assert.Equal("stateEnabled", pad.GetStateName().ToString());
        var hero = r.Hero;
        for (int i = 0; i < 60 * 10 && !until() && !(hero.Location.Z > aboveZ && hero.Physics == EPhysics.PHYS_Walking); i++)
        {
            if (KWCutScene.Playing(r.w) != null) { r.Step(null); continue; }
            var din = new DeviceInput();
            var to = pad.Location - hero.Location;
            int err = Wrap(to.Rotation().Yaw - r.controller.rCameraRot().Yaw);
            din.aTurn = Math.Clamp(err / 2500f, -1f, 1f);
            if (hero.Location.Z < aboveZ - 100f && Math.Abs(err) < 3000 && to.Size2D() > 8f && hero.Physics == EPhysics.PHYS_Walking) din.aForward = 1f;
            if (to.Size2D() < 24f && hero.Physics == EPhysics.PHYS_Walking && i % 20 == 0) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
            r.Step(new[] { din });
        }
    }

    /// <summary>
    /// Part L's end: back east off the platform (the pad's cover and the platform's gate slid away) to the Spongify pad
    /// (SpongifyPad9); Spongify, a jump onto it: launched up to the final star's ledge (SpongifyTarget4), the star DLBS04
    /// and CutSceneTrigger6 → 6510DracFinalStar (Trigger DracFinalCutScene → EndChallengeTrigger0: every star of maps A
    /// and B found → 6512DracFinal_WIN, else 6511DracFinal_LOSE).
    /// </summary>
    internal static void SectionLFinal(Run r)
    {
        var pad = Assert.IsType<SpongifyPad>(r.w.FindActor("SpongifyPad9"));
        Hp3Ch2Tests.Walk(r, 60 * 40, "walk to the final Spongify pad", P(4250f, 4990f, 20f), P(4450f, 4960f, 20f), P(4560f, 4951f, 16f));
        SpongifyAndRide(r, pad, 800f, () => r.Played("6510DracFinalStar"));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} ledge: {r.Where}; scenes {string.Join(", ", r.Scenes)}; stars {Hp3Game.ChallengeStarManagerOf(r.w).NumFound()}");
        r.Idle(60 * 5, () => r.Played("6510DracFinalStar"));
        Assert.True(r.Played("6510DracFinalStar"), $"the final star's scene: {r.Where}");
        Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("DLBS04"), "DLBS04 picked up");
        r.WaitScenes(120f);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after the final star: {r.Where}; scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}");
    }
    /// <summary>
    /// After the final star's verdict: a win → 6620BeanBonusHer (the bean room, BeanBonusGameTimer: the bonus round runs
    /// out by itself — its EventName 6620ChChmber2replayQC); a loss → 6620ChChmber2replayQC at once. Either way the
    /// challenge chamber (6610ChChamber2 / 6620ChChmber2replay), then Hermione walks out west to DracLoadQuidditch
    /// (SetGameState GState070, ChangeLevel HP3_Quidditch).
    /// </summary>
    internal static void SectionChamberToQuidditch(Run r, bool won)
    {
        if (won)
        {
            r.Idle(60 * 20, () => r.Played("6620BeanBonusHer"));
            Assert.True(r.Played("6620BeanBonusHer"), "the bean bonus round after the win");
            r.WaitScenes(120f);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bean room: {r.Where}");
            // The round's timer runs out by itself (beans are optional): the chamber scenes follow.
            r.Idle(60 * 240, () => r.Played("6610ChChamber2") || r.Played("6620ChChmber2replay"));
        }
        else r.Idle(60 * 30, () => r.Played("6610ChChamber2") || r.Played("6620ChChmber2replay"));
        Assert.True(r.Played("6610ChChamber2") || r.Played("6620ChChmber2replay"), $"the challenge chamber: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        r.WaitScenes(180f);
        r.Idle(60 * 3);
        r.WaitScenes(180f);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} chamber: {r.Where}; scenes {string.Join(", ", r.Scenes)}; game state {r.w.Ue2GameStateOption}");
        var exit = r.w.FindActor("CutSceneTrigger25");
        Hp3Ch2Tests.Walk(r, 60 * 60, "walk out of the chamber to the Quidditch exit", P(6700f, 4060f, 30f), P(6450f, 4067f, 30f), P(exit.Location.X - 100f, exit.Location.Y, 30f));
        r.Idle(60 * 20, () => Hp3Game.PendingTravel(r.w) != null);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} exit: {r.Where}; scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}");
        Assert.True(r.Played("DracLoadQuidditch"), "DracLoadQuidditch");
        Assert.StartsWith("HP3_Quidditch", Hp3Game.PendingTravel(r.w) ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Map B by input from its start: parts H, I, J, JJ, K, L (every map B star) to the final star.</summary>
    internal static void PlayMapB(Run r)
    {
        SectionStartBlocks(r);
        SectionHDoor(r);
        SectionI(r);
        SectionJRabbit(r);
        SectionJJ(r);
        SectionKStar(r);
        SectionK(r);
        SectionLWalk(r);
        SectionLFlight(r, SectionLDragon(r));
        SectionLFinal(r);
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        for (int n = 1; n <= 4; n++) Assert.True(m.HasChallengeStarBeenFound($"DLBS{n:00}"), $"DLBS{n:00} collected by input");
    }

    /// <summary>
    /// hp3content7: HP3_Ch2DraconiforsB by input from its start without map A's stars: all four map B stars, the final
    /// star's verdict is the loss (4 of 10: 6511DracFinal_LOSE), the challenge chamber and the exit to HP3_Quidditch
    /// (GState070).
    /// </summary>
    [SkippableFact]
    public void Ch2B_MapBByInputLosesAndGoesOn()
    {
        var r = Start(_o);
        Assert.True(r.Played("6500SP2LapIntro_StartB"), "map B opens with 6500SP2LapIntro_StartB");
        PlayMapB(r);
        Assert.True(r.Played("6511DracFinal_LOSE"), "4 of 10 stars: the loss");
        SectionChamberToQuidditch(r, false);
    }

    /// <summary>
    /// hp3content7: the whole transfiguration challenge by input — map A from its intro (DLS01-DLS06; DLS08/DLS09 lie in a
    /// sealed room and are never reachable), the found stars carried over the level change (ChallengeStarManager.SaveFound →
    /// RestoreFound, as Hp3Simulation's travel), map B to the final star: 10 of 10 → 6512DracFinal_WIN, the bean bonus
    /// round, the chamber and the exit to HP3_Quidditch (GState070).
    /// </summary>
    [SkippableFact]
    public void Ch2_ChallengeAThenBByInputWins() => PlayCh2Whole();

    /// <summary>The test's play; returns map B's world at its end (H3.28: <see cref="Hp3LongRouteTests"/>).</summary>
    internal World PlayCh2Whole()
    {
        var a = Hp3Ch2Tests.Start(_o);
        Hp3Ch2Tests.SectionA(a); Hp3Ch2Tests.SectionB(a); Hp3Ch2Tests.SectionC(a); Hp3Ch2Tests.SectionD(a);
        Hp3Ch2Tests.SectionE(a); Hp3Ch2Tests.SectionF(a); Hp3Ch2Tests.SectionG(a);
        var ma = Hp3Game.ChallengeStarManagerOf(a.w);
        for (int n = 1; n <= 6; n++) Assert.True(ma.HasChallengeStarBeenFound($"DLS{n:00}"), $"DLS{n:00} collected by input");
        string carried = ma.SaveFound();
        _o.WriteLine($"map A done: stars carried '{carried}'");
        var r = Start(_o, carried);
        Assert.Equal(6, Hp3Game.ChallengeStarManagerOf(r.w).NumFound());
        PlayMapB(r);
        Assert.Equal(10, Hp3Game.ChallengeStarManagerOf(r.w).NumFound());
        Assert.True(r.Played("6512DracFinal_WIN"), "10 of 10 stars: the win");
        SectionChamberToQuidditch(r, true);
        return r.w;
    }
    /// <summary>
    /// Part K's star room (P): through the JJ door into the K room; Depulso at the plate high on the east wall
    /// (SpellTrigger1: Krictaplate, Kspongyplate — the pad's cover slides off), Spongify at the pad (SpongifyPad4), a jump
    /// onto it: launched up to the north ledge (SpongifyTarget2); north to the ring puzzle (Protpuzzle1-3: three rings, a
    /// quarter turn per Depulso hit on the trigger before each, SpellTrigger23/24/2); the star door's combination
    /// (PuzzleMover8: 2, 1, 3) → pstardis: pstarspawner teleports the star DLBS03 before the rings; Hermione takes it and
    /// drops back down into the K room.
    /// </summary>
    internal static void SectionKStar(Run r)
    {
        var mgr = Hp3Game.ChallengeStarManagerOf(r.w);
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk through the JJ door into the K room", P(3420f, 3900f, 20f), P(3420f, 4150f, 16f), P(3420f, 4350f, 20f), P(3600f, 4469f, 20f));
        var cover = (Mover)r.w.FindActor("Mover57");
        CastUntil(r, r.w.FindActor("SpellTrigger1"), () => cover.KeyNum == 2, 3, 60 * 3);
        r.Idle(60 * 3, () => cover.KeyNum == 2 && !cover.bInterpolating);
        Assert.Equal(2, cover.KeyNum);
        var pad = Assert.IsType<SpongifyPad>(r.w.FindActor("SpongifyPad4"));
        SpongifyAndRide(r, pad, 520f, () => false);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} K ledge: {r.Where}");
        Assert.True(r.Hero.Location.Z > 520f, $"the pad should launch Hermione up to the ledge: {r.Where}");
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk north to the ring puzzle", P(3424f, 4900f, 20f), P(3424f, 5150f, 20f), P(3424f, 5330f, 16f));
        var rings = new[] { "ElevatorMover6", "ElevatorMover7", "ElevatorMover5" }.Select(n => (Mover)r.w.FindActor(n)).ToArray();
        var faces = new[] { "SpellTrigger23", "SpellTrigger24", "SpellTrigger2" }.Select(n => r.w.FindActor(n)).ToArray();
        int[] want = { 2, 1, 3 };
        for (int i = 0; i < 24 && !rings.Select(m => (int)m.KeyNum).SequenceEqual(want); i++)
        {
            int b = Enumerable.Range(0, 3).First(j => rings[j].KeyNum != want[j]);
            var keys = rings.Select(m => m.KeyNum).ToArray();
            Hp3Ch2Tests.CastAt(r, faces[b]);
            r.Idle(60 * 2, () => !rings.Select(m => m.KeyNum).SequenceEqual(keys) && !rings.Any(m => m.bInterpolating));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} rings {string.Join(",", rings.Select(m => m.KeyNum))}");
        }
        Assert.Equal(want, rings.Select(m => (int)m.KeyNum).ToArray());
        // The spawner throws the star out toward the rings' front, where Hermione stands: it may land on her at once.
        var star = r.w.FindActor("ChallengeStar1");
        r.Idle(60 * 4, () => star == null || star.bDeleteMe || (star.Location - new Vector(3425f, 5498f, 644f)).Size() < 200f && star.Physics != EPhysics.PHYS_Falling);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} DLBS03 at {star?.Location}; door {((Mover)r.w.FindActor("PuzzleMover8")).KeyNum}");
        if (!mgr.HasChallengeStarBeenFound("DLBS03") && star != null && !star.bDeleteMe)
            Hp3Ch2Tests.Walk(r, 60 * 20, "walk to the star DLBS03", P(star.Location.X, star.Location.Y, 10f));
        r.Idle(30);
        Assert.True(mgr.HasChallengeStarBeenFound("DLBS03"), $"DLBS03 picked up: {r.Where}");
        Hp3Ch2Tests.Walk(r, 60 * 30, "walk back to the ledge and drop into the K room", P(3424f, 5150f, 20f), P(3424f, 4850f, 20f), P(3424f, 4700f, 16f), P(3500f, 4500f, 24f));
        r.Idle(60 * 2, () => r.Hero.Physics == EPhysics.PHYS_Walking);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} back in K: {r.Where}; health {r.Hero.Health}");
        Assert.True(r.Hero.Location.Z < 400f, $"back down in the K room: {r.Where}");
    }
}
