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
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content14 (H3.22, continued): HP3_FA2Hermione — Hermione's final exam (Draconifors and Lapifors), entered from Ron's
/// exam page (RonExamExitDONE: ChangeLevel HP3_FA2Hermione; the game state stays GState100).
/// </summary>
public class Hp3HermExamTests
{
    readonly ITestOutputHelper _o;
    public Hp3HermExamTests(ITestOutputHelper o) { _o = o; }

    internal static Run StartHermione(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_FA2Hermione", "GSTATE100");

    /// <summary>Dev (HP_PROBE=1): what the level holds — the scenes at the start, the hero, the gameplay actors.</summary>
    [SkippableFact]
    public void Herm_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = StartHermione(_o);
        _o.WriteLine($"scenes {string.Join(", ", r.Scenes)}; hero {r.Where} health {r.Hero?.Health}");
        var acts = r.w.Actors.Where(a => a != null && !a.bDeleteMe && a.bInCurrentGameState).ToList();
        _o.WriteLine($"bounds x {acts.Min(a => a.Location.X):0}..{acts.Max(a => a.Location.X):0} y {acts.Min(a => a.Location.Y):0}..{acts.Max(a => a.Location.Y):0} z {acts.Min(a => a.Location.Z):0}..{acts.Max(a => a.Location.Z):0}");
        foreach (var a in acts.Where(a => a is Mover || a is Triggers || a is SpellTrigger || a is RetractumTarget || a is SpongifyPad || a is ChallengeStar || a is Pawn
                || a is HP.Game.HP3.kwGame.Dispatcher || a is TelePit || a is SaveBook || a.GetType().Name.Contains("Trigger") || a.GetType().Name.Contains("Statue") || a.GetType().Name.Contains("Powerup")
                || a.GetType().Name.Contains("Game") || a.GetType().Name.Contains("Timer") || a.GetType().Name.Contains("Hammer")).OrderBy(a => a.Location.X))
            _o.WriteLine($"  {a.GetType().Name} {a.ObjectName} at {a.Location} tag {a.Tag} ev {a.Event} st {a.GetStateName()} hid {a.bHidden} coll {a.bCollideActors}");
        if (Environment.GetEnvironmentVariable("DEV_FIELDS") != null || Environment.GetEnvironmentVariable("DEV_FSCAN") != null || Environment.GetEnvironmentVariable("DEV_WHO") != null) DevLook(r);
    }

    static string Mounds(Run r) => string.Join("; ", r.w.Actors.OfType<LapiforDirtMound>().Select(m => $"{m.ObjectName} {m.GetStateName()} ev {m.Event}"))
        + $"; counter {(r.w.FindActor("Counter0") as HP.Game.HP3.GamePlay.Counter)?.NumToCount}; pads {string.Join(", ", r.w.Actors.OfType<SpongifyPad>().Select(p => $"{p.ObjectName} {p.GetStateName()}"))}";

    /// <summary>A: Lapifors at the statue by the start; the rabbit's mounds (in progress).</summary>
    internal static void HermA(Run r)
    {
        if (DevLook(r)) return;
        Log(r, $"start {r.Where}; {Mounds(r)}");
        Hp3Ch2Tests.BecomeRabbit(r, "LapiforsStatue5");
        r.WaitScenes();
        Log(r, $"rabbit {r.Where}; scenes {string.Join(", ", r.Scenes)}; {Mounds(r)}");
    }

    /// <summary>The rabbit digs a mound (approached along the points).</summary>
    internal static void DigMound(Run r, string m, params Vector[] approach)
    {
        Hp3Ch2Tests.Dig(r, m, approach);
        r.Idle(60);
        Log(r, $"dug {m}: {r.Where}; scenes {string.Join(", ", r.Scenes)}; {Mounds(r)}");
    }

    /// <summary>A: the mound in the start corridor's west end (LapiforDirtMound7, over SpongifyPad5).</summary>
    internal static void HermA7(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        DigMound(r, "LapiforDirtMound7", new Vector(84f, -1104f, 0f), new Vector(-12f, -1080f, 0f));
    }

    /// <summary>A: the grass in the west wall's rabbit hole (LapiforGrassWall0) and the tunnel behind it.</summary>
    internal static void HermATunnel(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Hp3Ch2Tests.EatGrass(r, "LapiforGrassWall0", new Vector(-200f, -964f, 0f));
        Log(r, $"grass0 eaten: {r.Where}");
        Hp3Ch2Tests.Hop(r, 60 * 6, () => false, 12f, new Vector(-440f, -964f, 0f));
        Log(r, $"into the hole: {r.Where}; ahead {Ahead(r, new Vector(-500f, -964f, 0f))}");
        Hp3Ch2Tests.Hop(r, 60 * 12, () => false, 12f, new Vector(-500f, -995f, 0f), new Vector(-515f, -1045f, 0f), new Vector(-515f, -1235f, 0f), new Vector(-480f, -1300f, 0f), new Vector(-430f, -1300f, 0f));
        Log(r, $"tunnel: {r.Where}; ahead {Ahead(r, new Vector(-300f, -1300f, 0f))}");
        Hp3Ch2Tests.EatGrass(r, "LapiforGrassWall1", new Vector(-420f, -1300f, 0f));
        Hp3Ch2Tests.Hop(r, 60 * 6, () => false, 12f, new Vector(-250f, -1300f, 0f));
        Log(r, $"out of the tunnel: {r.Where}");
        if (Environment.GetEnvironmentVariable("DEV_ROUTE3") is string s3) { Environment.SetEnvironmentVariable("DEV_ROUTE", s3); DevRoutes(r); Environment.SetEnvironmentVariable("DEV_ROUTE", null); }
        DigMound(r, "LapiforDirtMound10", new Vector(-264f, -1380f, 0f), new Vector(24f, -1668f, 0f), new Vector(612f, -1668f, 0f));
        if (Environment.GetEnvironmentVariable("DEV_ROUTE4") is string s4) { Environment.SetEnvironmentVariable("DEV_ROUTE", s4); DevRoutes(r); Environment.SetEnvironmentVariable("DEV_ROUTE", null); }
        if (Environment.GetEnvironmentVariable("DEV_PASSY") is string py)
        {
            var v = py.Split(' ').Select(float.Parse).ToArray();
            Hp3NightTests.PassScanY(r, r.Hero, v[0], v[1], v[2], v[3], v[4], v[5], v[6]);
            Log(r, $"rabbit r {r.Hero.CollisionRadius} h {r.Hero.CollisionHeight} step {r.Hero.MaxStepHeight}");
        }
        if (Environment.GetEnvironmentVariable("DEV_ROUTE2") is string s) { Environment.SetEnvironmentVariable("DEV_ROUTE", s); DevRoutes(r); Environment.SetEnvironmentVariable("DEV_ROUTE", null); }
    }

    /// <summary>A: the last mound (LapiforDirtMound9) sits in the east strip, fenced by trellises from the start corridor
    /// and the south corridor: through the south wall's rabbit hole (grass LapiforGrassWall3) into the south room, east to
    /// the tunnel's grass (LapiforGrassWall2), the tunnel north and out of the east wall's hole into the strip.</summary>
    internal static void HermASouth(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Hp3Ch2Tests.Hop(r, 60 * 12, () => false, 16f, new Vector(612f, -1668f, 0f), new Vector(284f, -1760f, 0f), new Vector(284f, -1930f, 0f));
        Hp3Ch2Tests.EatGrass(r, "LapiforGrassWall3", new Vector(284f, -1950f, 0f));
        Hp3Ch2Tests.Hop(r, 60 * 8, () => false, 12f, new Vector(288f, -2030f, 0f), new Vector(288f, -2100f, 0f), new Vector(288f, -2140f, 0f));
        Log(r, $"south room: {r.Where}");
        // east along the room to the peninsula between its pits, a running jump over the last pit (≈170 UU)
        // (the floor between the pits: a curved path from the hole's mouth east, then the peninsula)
        HopRoute(r, new List<Vector> { new Vector(448f, -2152f, 0f), new Vector(496f, -2200f, 0f), new Vector(544f, -2224f, 0f), new Vector(700f, -2216f, 0f), new Vector(820f, -2196f, 0f), new Vector(900f, -2190f, 0f) });
        Log(r, $"peninsula: {r.Where}");
        Hp3Ch2Tests.Verbose = HangLog;
        bool over = Hp3Ch2Tests.HopJump(r, new Vector(1180f, -2192f, 0f), float.Parse(Environment.GetEnvironmentVariable("DEV_JW") ?? "250"), 16f, 60 * 6, 1050f);
        Hp3Ch2Tests.Verbose = false;
        Log(r, $"over the pit {over}: {r.Where}");
        Assert.True(over && r.Hero is LapiforPawn, $"over the last pit: {r.Where}");
        Hp3Ch2Tests.EatGrass(r, "LapiforGrassWall2", new Vector(1225f, -2175f, 0f));
        // the tunnel (a jelly-bean trail marks it): a root lies across it at y −1790, hopped over
        HopRoute(r, new List<Vector> { new Vector(1222f, -2080f, 0f), new Vector(1209f, -1979f, 0f), new Vector(1186f, -1916f, 0f), new Vector(1168f, -1854f, 0f), new Vector(1168f, -1825f, 0f) });
        bool overRoot = Hp3Ch2Tests.HopJump(r, new Vector(1166f, -1760f, 0f), 50f, 14f, 60 * 4);
        Log(r, $"over the root {overRoot}: {r.Where}");
        HopRoute(r, new List<Vector> { new Vector(1205f, -1702f, 0f), new Vector(1215f, -1632f, 0f), new Vector(1198f, -1541f, 0f), new Vector(1131f, -1516f, 0f), new Vector(1053f, -1499f, 0f), new Vector(980f, -1490f, 0f), new Vector(950f, -1482f, 0f) });
        Hp3Ch2Tests.EatGrass(r, "LapiforGrassWall109", new Vector(945f, -1482f, 0f));
        HopRoute(r, new List<Vector> { new Vector(880f, -1480f, 0f), new Vector(830f, -1480f, 0f) });
        Log(r, $"east strip: {r.Where}");
        DigMound(r, "LapiforDirtMound9", new Vector(800f, -1300f, 0f), new Vector(780f, -1100f, 0f), new Vector(700f, -1000f, 0f));
        r.Idle(60 * 3);
        r.WaitScenes();
        Log(r, $"after the mounds: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        if (Environment.GetEnvironmentVariable("DEV_ROUTE5") is string s5) { Environment.SetEnvironmentVariable("DEV_ROUTE", s5); DevRoutes(r); Environment.SetEnvironmentVariable("DEV_ROUTE", null); }
    }

    /// <summary>B (in progress): Hermione again; the pads the mounds uncovered.</summary>
    internal static void HermB(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Log(r, $"hermione {r.Where}; pads {string.Join(", ", r.w.Actors.OfType<SpongifyPad>().Select(p => $"{p.ObjectName} {p.GetStateName()} → {p.Target?.ObjectName} {p.Target?.Location}"))}");
        // pad5 over the trellis into the south-west strip; pad7 over the south trellis into the east strip; pad0 up onto the
        // north-east ledge (HFS01)
        foreach (var (pad, near) in new[] { ("SpongifyPad5", new Vector(-124f, -1010f, 0f)), ("SpongifyPad7", new Vector(701f, -1700f, 0f)), ("SpongifyPad0", new Vector(700f, -955f, 0f)) })
        {
            var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, near, 12f, 60f, 300000);
            Assert.True(route != null, $"route to {pad}: {Hp3GridRoute.LastFailure}");
            Walk(r, 60 * 20, () => (r.Hero.Location - new Vector(near.X, near.Y, r.Hero.Location.Z)).Size2D() < 16f, route.ToArray());
            Hp3GlaciusTests.Bounce(r, pad);
            r.Idle(30);
            Log(r, $"after {pad}: {r.Where}");
        }
        r.Idle(30);
        Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("HFS01"), $"HFS01 on the ledge: {r.Where}");
        r.WaitScenes();
        Log(r, $"HFS01: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        if (Environment.GetEnvironmentVariable("DEV_ROUTE6") is string s6) { Environment.SetEnvironmentVariable("DEV_ROUTE", s6); DevRoutes(r); Environment.SetEnvironmentVariable("DEV_ROUTE", null); }
    }

    /// <summary>B: the knights' room — Depulso at each suit of armour (KnightSpawner: HitBySpellEvent Bknightplat1–4 lowers
    /// its platform for its StayOpenTime: 12, 8, 4 or 1 s); with all four down together the puzzle (PuzzleMover0, Bknights,
    /// checked every second) sends Bshielddis: the shield's platform rises (HFS02). Then Alohomora at the B door.</summary>
    internal static void HermKnights(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        // from the room's middle; the longest-staying platform's suit first
        var spot = new Vector(float.Parse(Environment.GetEnvironmentVariable("DEV_KX") ?? "1184"), -956f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, spot, 12f, 60f, 300000);
        Walk(r, 60 * 10, () => (r.Hero.Location - new Vector(spot.X, spot.Y, r.Hero.Location.Z)).Size2D() < 16f, route.ToArray());
        string Plats() => Movers(r, "ElevatorMover1", "ElevatorMover4", "ElevatorMover3", "ElevatorMover0", "Mover1", "Mover11");
        foreach (var n in new[] { "ElevatorMover1", "ElevatorMover4", "ElevatorMover3", "ElevatorMover0" })
        {
            var em = (Mover)r.w.FindActor(n);
            Log(r, $"{n} stay {em.StayOpenTime} move {em.MoveTime} keys {em.NumKeys} tag {em.Tag}");
        }
        Func<bool> solved = () => ((Mover)r.w.FindActor("Mover1")).KeyNum != 0 || ((Mover)r.w.FindActor("Mover1")).bInterpolating;
        for (int round = 0; round < 4 && !solved(); round++)
        {
            // each suit lowers its own platform, which stays down 1, 4, 8 or 12 s (StayOpenTime): the longest first
            var order = new[] { "KnightSpawner0", "KnightSpawner1", "KnightSpawner2", "KnightSpawner3" }
                .OrderByDescending(k => r.w.Actors.OfType<Mover>().First(m => m.Tag == ((KWGenericSpawner)r.w.FindActor(k)).HitBySpellEvent).StayOpenTime).ToArray();
            if (round == 0) Log(r, $"knight order {string.Join(", ", order)}");
            foreach (var k in order)
            {
                var plat = r.w.Actors.OfType<Mover>().First(m => m.Tag == ((KWGenericSpawner)r.w.FindActor(k)).HitBySpellEvent);
                for (int t = 0; t < 4 && plat.KeyNum == 0; t++)
                {
                    if (t < 2) FastCast(r, r.w.FindActor(k)); else Hp3Ch2BTests.CastExact(r, r.w.FindActor(k), 4);
                    r.Idle(45, () => plat.KeyNum != 0);
                }
                if (HangLog) Log(r, $"  {k} → {plat.ObjectName} key {plat.KeyNum}");
            }
            r.Idle(60 * 3, solved);
            Log(r, $"knights round {round}: solved {solved()}; {Plats()}");
            if (!solved()) r.Idle(60 * 4);
        }
        Assert.True(solved(), $"the four knights' platforms down together → Bshielddis: {r.Where}");
        r.WaitScenes();
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "HFS02");
        r.Idle(60 * 3, () => !((Mover)r.w.FindActor("Mover1")).bInterpolating && !((Mover)r.w.FindActor("Mover11")).bInterpolating);
        Log(r, $"shield up: {Plats()}; HFS02 {star.Location} base {star.Base?.ObjectName}");
        Walk(r, 60 * 8, () => star.bDeleteMe, new Vector(1250f, -950f, 0f), star.Location);
        Log(r, $"HFS02 {star.bDeleteMe}: {r.Where}");
        Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("HFS02"), $"HFS02: {r.Where}");
        // Alohomora at the east door's padlock (Bdoordis: the lock, then Bdoor)
        var lk = r.w.FindActor("AlohomoraPadLock2");
        Func<bool> open = () => ((Mover)r.w.FindActor("Mover3")).KeyNum != 0 || ((Mover)r.w.FindActor("Mover3")).bInterpolating;
        for (int k = 0; k < 4 && !open(); k++) { Hp3Ch2BTests.CastExact(r, lk, 30); r.Idle(150, open); }
        Assert.True(open(), $"Alohomora at the B door: {r.Where}; {Movers(r, "Mover3", "Mover4")}");
        r.WaitScenes();
        Log(r, $"B door open: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
    }

    /// <summary>C (in progress): past the B door.</summary>
    internal static void HermC(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var spot = new Vector(1856f, -1500f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, spot, 12f, 60f, 300000);
        Walk(r, 60 * 15, () => (r.Hero.Location - new Vector(spot.X, spot.Y, r.Hero.Location.Z)).Size2D() < 16f, route.ToArray());
        var counter = (HP.Game.HP3.GamePlay.Counter)r.w.FindActor("Counter1");
        Log(r, $"C: {r.Where}; counter {counter.NumToCount}; plates {string.Join(", ", new[] { "SpellTrigger5", "SpellTrigger6", "SpellTrigger7", "SpellTrigger2" }.Select(n => { var a = r.w.FindActor(n); return $"{n} vuln {a.vulnerableToClass?.Name} r {a.CollisionRadius} h {a.CollisionHeight} proj {a.bProjTarget}"; }))}; covers {string.Join(", ", new[] { "Mover35", "Mover29" }.Select(n => { var a = r.w.FindActor(n); return $"{n} coll {a.bCollideActors}/{a.bBlockActors} proj {a.bProjTarget} hidden {a.bHidden} mesh {a.StaticMesh}"; }))}");
        foreach (var (cover, trig) in new[] { ("Mover35", "SpellTrigger5"), ("Mover29", "SpellTrigger6"), ("Mover30", "SpellTrigger7"), ("Mover27", "SpellTrigger2") })
        {
            var t = r.w.FindActor(trig);
            if (t.Location.Z > 1600f)
            {
                var back = new Vector(t.Location.X, float.Parse(Environment.GetEnvironmentVariable("DEV_CY") ?? "-1250"), 0f);
                Walk(r, 60 * 6, () => (r.Hero.Location - new Vector(back.X, back.Y, r.Hero.Location.Z)).Size2D() < 16f, back);
            }
            for (int k = 0; k < 6 && t.bCollideActors; k++)
            {
                bool locked = FastCast(r, t, 120);
                r.Idle(90, () => !t.bCollideActors);
                Log(r, $"plate {trig} try {k} lock {locked}: coll {t.bCollideActors}; counter {counter.NumToCount}; {Movers(r, cover)}");
            }
            if (HangLog) Log(r, "  movers: " + string.Join(", ", r.w.Actors.OfType<Mover>().Where(m => m.Location.X > 1550f && m.Location.X < 2150f && m.Location.Y < -1650f).Select(m => $"{m.ObjectName}/{m.Tag} k{m.KeyNum}{(m.bInterpolating ? "*" : "")} z{m.Location.Z:0}")));
        }
    }

    /// <summary>C, the dragon (in progress): the plates' counter lowers the statue's cover (Cdracdis: 10110HermExamdragon,
    /// Cdracplat1a/b); Draconifors at the statue (DraconisforsStatue1: Cblockerdis1 — finalgateGoTo1, resettimer).</summary>
    internal static void HermDragon(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        r.WaitScenes();
        Log(r, $"dragon: {r.Where}; scenes {string.Join(", ", r.Scenes)}; {Movers(r, "Mover53", "Mover54", "Mover18")}");
        var statue = r.w.FindActor("DraconisforsStatue1");
        var stand = new Vector(1860f, -1600f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, stand, 12f, 60f, 300000);
        Walk(r, 60 * 10, () => (r.Hero.Location - new Vector(stand.X, stand.Y, r.Hero.Location.Z)).Size2D() < 16f, route.ToArray());
        for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
        {
            Hp3Ch2BTests.CastExact(r, statue, 20);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes();
        Log(r, $"perches: {string.Join(", ", r.w.Actors.Where(a => a.GetType().Name.Contains("Perch")).Select(a => $"{a.ObjectName} {a.Location}"))}; fire {string.Join(", ", r.w.Actors.Where(a => a.GetType().Name.Contains("FirePowerup")).Select(a => $"{a.ObjectName} {a.Location} hid {a.bHidden}"))}");
        Log(r, $"bird: {r.Where}; scenes {string.Join(", ", r.Scenes)}; timers {string.Join(", ", r.w.Actors.Where(a => a.GetType().Name == "SimpleTimerPuzzle").Select(a => $"{a.Tag} {a.GetStateName()}"))}; {Movers(r, "Mover9", "ElevatorMover2")}");
    }

    /// <summary>The flight (in progress): the fire over the hall (DraconisForsFirePowerup3), then the torch over the statue
    /// (SpellTrigger1) breathed at in flight.</summary>
    internal static void HermFlight(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        Hp3Ch2Tests.FlyLog = HangLog;
        // up into the port's camera trigger high over the hall (HermFinal1stPortQC → HermFinal1stPortQCdis)
        var qc = r.w.FindActor("CutSceneTrigger2");
        Hp3Ch2Tests.FlyTo(r, qc.Location, 60 * 15, () => r.Played("HermFinal1stPort"), 100f);
        r.WaitScenes();
        var fire = r.w.FindActor("DraconisForsFirePowerup3");
        Log(r, $"port QC {r.Played("HermFinal1stPort")}: {r.Where}; fire hidden {fire.bHidden}; {Movers(r, "Mover9")}");
        Hp3Ch2Tests.FlyTo(r, fire.Location + new Vector(0f, 0f, float.Parse(Environment.GetEnvironmentVariable("DEV_FIREZ") ?? "-20")), 60 * 20, () => bird.FlameAmmo > 0, 60f);
        Log(r, $"at the fire: bird {bird.Location} r {bird.CollisionRadius} h {bird.CollisionHeight}; fire {fire.Location} r {fire.CollisionRadius} h {fire.CollisionHeight} coll {fire.bCollideActors} st {fire.GetStateName()}");
        Log(r, $"fire: {r.Where} ammo {bird.FlameAmmo}");
        var torch = r.w.FindActor("SpellTrigger1");
        // a ledge over the statue's niche (≈1880) before the torch: land, face the torch, breathe
        var ledge = new Vector(1800f, -1610f, 1930f);
        Hp3Ch2Tests.FlyTo(r, ledge, 60 * 12, () => bird.Physics == EPhysics.PHYS_Walking && (bird.Location - ledge).Size2D() < 120f, 200f, 0.35f, 60f);
        r.Idle(60 * 3, () => bird.Physics == EPhysics.PHYS_Walking);
        Log(r, $"on the ledge: {r.Where}");
        for (int i = 0; i < 90; i++)
        {
            int err = (short)((torch.Location - bird.Location).Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f) } });
        }
        Hp3Ch2Tests.Press(r, DeviceButtons.Fire);
        r.Idle(60 * 2);
        r.WaitScenes();
        Hp3Ch2Tests.FlyLog = false;
        Log(r, $"torch: {r.Where} ammo {bird.FlameAmmo}; torch coll {torch.bCollideActors}; scenes {string.Join(", ", r.Scenes)}; {Movers(r, "Mover9")}");
        Assert.True(r.Played("HermFinal1stPort"), $"the torch over the statue → HermFinal1stPort: {r.Where}");
    }

    /// <summary>
    /// hp3content15: one leg of the Draconifors bird's flight by input (test player's steering, not game code): the camera
    /// turned toward <paramref name="to"/> (the bird turns with it); the flap pressed (at most every
    /// <paramref name="flapGap"/> ticks) while the predicted height (z + vz·<paramref name="lead"/>) is below to.Z — never
    /// with <paramref name="noFlap"/> (the bird glides down and lands); forward held (<paramref name="fwd"/> &gt; 0: the
    /// boost speed) or back (&lt; 0: the slowest). On the ground: walking forward with <paramref name="walk"/>, else a flap
    /// launches it. Until <paramref name="done"/> or <paramref name="ticks"/>; false when the bird is gone.
    /// </summary>
    internal static bool FlyLeg(Run r, Vector to, Func<bool> done, int ticks, float lead = 0.35f, float fwd = 0f, bool noFlap = false, bool walk = false, int flapGap = 8)
    {
        int lastFlap = -1000;
        for (int t = 0; t < ticks; t++)
        {
            if (!(r.Hero is AviforPawn p)) return false;
            if (done()) return true;
            var hc = r.controller;
            var din = new DeviceInput();
            if (KWCutScene.Playing(r.w) == null && hc.Camera != null)
            {
                var d = to - p.Location;
                int err = (short)(d.Rotation().Yaw - hc.Camera.Rotation.Yaw);
                din.aTurn = Math.Clamp(err / 2500f, -1f, 1f);
                din.aForward = fwd;
                bool ground = p.Physics == EPhysics.PHYS_Walking;
                bool flap = !noFlap && t - lastFlap >= flapGap && (ground ? !walk : p.Location.Z + p.Velocity.Z * lead < to.Z);
                if (ground && walk) din.aForward = Math.Abs(err) < 3000 ? 1f : 0f;
                if (flap) { din.Buttons |= DeviceButtons.Jump; din.Pressed |= DeviceButtons.Jump; lastFlap = t; }
                if (Hp3Ch2Tests.FlyLog && t % 10 == 0) r.o.WriteLine($"     leg t{t} {p.Location} v {p.Velocity} {p.Physics} to {to} fwd {din.aForward} flap {flap}");
            }
            r.Step(new[] { din });
        }
        return done();
    }

    /// <summary>Dev: DEV_LEGS "kind x y z cond[ lead]; …" — legs flown in turn: kind F fly, B fly boosted, S fly slow,
    /// D dive (no flap, until on the ground), W walk on the ground; cond "x&gt;v", "x&lt;v", "y…", "z…", "nearN" (2D),
    /// "land" (on the ground), "air".</summary>
    internal static bool FlyLegs(Run r, string legs)
    {
        foreach (var leg in legs.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = leg.Trim().Split(' ');
            var to = new Vector(float.Parse(v[1]), float.Parse(v[2]), float.Parse(v[3]));
            string cond = v[4];
            float lead = v.Length > 5 ? float.Parse(v[5], System.Globalization.CultureInfo.InvariantCulture) : 0.35f;
            Func<bool> done = () =>
            {
                var h = r.Hero;
                if (cond == "land") return h.Physics == EPhysics.PHYS_Walking;
                if (cond == "ammo") return h is AviforPawn ab && ab.FlameAmmo > 0;   // hp3content20: a fire taken
                if (cond == "air") return h.Physics == EPhysics.PHYS_Falling;
                if (cond.StartsWith("near")) return (h.Location - to).Size2D() < float.Parse(cond[4..]);
                float c = cond[0] == 'x' ? h.Location.X : cond[0] == 'y' ? h.Location.Y : h.Location.Z;
                float val = float.Parse(cond[2..]);
                return cond[1] == '>' ? c > val : c < val;
            };
            bool ok = FlyLeg(r, to, done, 60 * 8, lead, v[0] == "B" ? 1f : v[0] == "S" ? -1f : 0f, v[0] == "D", v[0] == "W");
            Log(r, $"leg {leg.Trim()}: {ok} {r.Where} v {r.Hero.Velocity}; timers {Timers(r)}; gates {string.Join(" ", r.w.Actors.OfType<Mover>().Where(m => m.Tag.ToString().StartsWith("dracgate")).OrderBy(m => m.Tag.ToString()).Select(m => $"{m.Tag}:{m.KeyNum}{(m.bInterpolating ? "*" : "")}"))}");
            if (!ok) return false;
        }
        return true;
    }

    static string Timers(Run r) => string.Join(", ", r.w.Actors.OfType<SimpleTimerPuzzle>().Where(a => a.GetStateName() != "Inactive").Select(a => $"{a.Tag} {a.GetStateName()} to {a.TargetTimeout:0.0}")) + $" (now {r.w.Level.TimeSeconds:0.0})";

    /// <summary>Flies the legs (<see cref="FlyLegs"/>) and asserts the bird got through them.</summary>
    internal static void Legs(Run r, string legs)
    {
        Hp3Ch2Tests.FlyLog = HangLog;
        bool ok = FlyLegs(r, legs);
        Hp3Ch2Tests.FlyLog = false;
        Assert.True(ok, $"the bird's legs {legs}: {r.Where}");
    }

    /// <summary>
    /// Test player's timing search (not game code), as <see cref="JumpOnto"/>: the legs flown after a wait — the bird
    /// flying slow toward the first leg's point for k·<paramref name="every"/> ticks — tried with k = 0, 1, 2 … from the
    /// same moment (the simulation snapshot restored) until they all succeed and <paramref name="ok"/> holds (a player
    /// timing the moving walls). The kept run is plain input.
    /// </summary>
    internal static void LegsTimed(Run r, string legs, Func<bool> ok = null, int tries = 20, int every = 10)
    {
        var first = legs.Split(';')[0].Trim().Split(' ');
        var p0 = new Vector(float.Parse(first[1]), float.Parse(first[2]), float.Parse(first[3]));
        for (int k = 0; k < tries; k++)
        {
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            if (k > 0 && r.Hero.Physics == EPhysics.PHYS_Walking) r.Idle(k * every);
            else if (k > 0) FlyLeg(r, p0, () => false, k * every, 0.35f, -1f);
            bool good = FlyLegs(r, legs) && (ok == null || ok());
            if (good) { Log(r, $"legs timed (wait {k * every} ticks): {r.Where}"); return; }
            Log(r, $"  legs try {k} failed: {r.Where}");
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
        }
        Assert.Fail($"no timing for the legs {legs}: {r.Where}");
    }

    /// <summary>Gate 3 (hp3content15): the greenhouse room north of gate 2 is cut by three partitions (x 2000, 2288, 2576:
    /// a stone wall, a trellis and an opening in each, the openings alternating north and south) — a slalom: east through
    /// the north opening, south, east through the south one, north, east through the north one, then south to the third
    /// hoop (dracgate3, east; Trigger3: timer4, dracgate4). The turns are flown slow (the down arrow).</summary>
    internal static void HermGate3(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Legs(r, "F 1856 650 1710 y>600; F 2140 820 1710 x>2080; S 2140 200 1710 y<720");
        if (r.Hero is AviforPawn { FlameAmmo: > 0 })
        {
            // hp3content20: the torch high over gate 3 (SpellTrigger0, (2736, 509, 2233), facing west) stands above the
            // greenhouse's roof (its top ≈ 2125, its underside ≈ 1918), which slopes down to an opening over the room's
            // middle (x 2050-2525, y 375-650, z ≈ 1925): up through the opening at its west end, east over the roof at the
            // torch's height, the fire breathed (→ Dtorchflame, 10110HermExamdragon2QCdis: 10110HermExamdragon2QC,
            // shielddoor1 — HFS04's door; the timer runs on through the scene); back west and down through the opening's
            // east end (between the second and the third partition) into the slalom
            Legs(r, Environment.GetEnvironmentVariable("DEV_G3UP") ?? "S 2160 520 2240 z>2190; F 2560 509 2240 x>2500");
            BreatheAt(r, "SpellTrigger0", () => !r.w.FindActor("SpellTrigger0").bCollideActors, "the torch over gate 3", new[] { 110f, 95f, 80f, 125f, 70f, 140f, 60f }, 0f, -20f);
            r.Idle(60 * 4, () => r.Played("10110HermExamdragon2"));   // the shield door's camera scene follows
            r.WaitScenes();
            Assert.True(r.Played("10110HermExamdragon2"), $"10110HermExamdragon2: {r.Where}");
            Log(r, $"after the torch: {r.Where}; scenes {string.Join(", ", r.Scenes)}; timers {Timers(r)}");
            Legs(r, Environment.GetEnvironmentVariable("DEV_G3DOWN") ?? "F 2440 540 2240 x<2470; S 2440 600 1710 z<1800");
        }
        else Legs(r, "F 2140 200 1710 y<330; S 2440 200 1710 x>2200; F 2440 200 1710 x>2370; S 2440 820 1710 y>280");
        Legs(r, "F 2440 820 1710 y>700; S 2700 820 1710 x>2470; F 2700 820 1710 x>2620; "
            + "S 2700 511 1710 y<780; F 2700 511 1710 y<640; S 2908 511 1710 x>2720; F 2908 511 1710 x>2850; F 3100 511 1710 x>2960");
        Assert.True(r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer4").GetStateName() != "Inactive", $"timer4 runs after gate 3: {Timers(r)}");
    }

    /// <summary>Gate 4 (hp3content15): the long room east of gate 3 is crossed by four stone walls, each with one window
    /// at its own height (x 3303: z 1800-2075; x 3650: 1925-2075; x 4000: 1750-1900; x 4375: 1925-2075) — up, up, down,
    /// up; then slow, a turn north and down through the fourth hoop (dracgate4 at (4545, 804), north; Trigger11: timer5,
    /// dracgate5, the moving walls 5walls).</summary>
    internal static void HermGate4(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Legs(r, "F 3250 511 1880 x>3200; F 3600 511 1960 x>3560; F 3950 511 1780 x>4040; F 4300 511 1960 x>4320; S 4545 700 1960 x>4420; "
            + "F 4545 700 1700 y>620; F 4545 900 1700 y>860; F 4545 1100 1700 y>1000");
        Assert.True(r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer5").GetStateName() != "Inactive", $"timer5 runs after gate 4: {Timers(r)}");
    }

    /// <summary>Gate 5 (hp3content15): two stone walls with a low arch each at floor level (x 4700: y 1100-1250; x 5050:
    /// y 920-1080, z 1632-1704) — the bird lands and walks through both (on the ground it walks as fast as it flies) —
    /// then the three moving walls (LoopMovers 5walls at x 5432, 5784, 6136: a 160-UU gap between an upper and a lower
    /// block going up and down every 2 s, the middle one in opposite phase), timed (<see cref="LegsTimed"/>), and down
    /// through the fifth hoop (dracgate5 at (6532, 1088), east; Trigger8: timer6, dracgate6).</summary>
    internal static void HermGate5(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Legs(r, "S 4640 1180 1700 y>1100; D 4640 1180 1600 land; W 4800 1180 1640 x>4760; W 4990 1010 1640 x>4960; W 5200 1000 1640 x>5110");
        Hp3Ch2Tests.FlyLog = HangLog;
        LegsTimed(r, Environment.GetEnvironmentVariable("DEV_G5") ?? "B 5300 1088 1910 x>5300; B 5650 1088 1910 x>5650; B 6000 1088 1910 x>6000; B 6300 1088 1910 x>6300; F 6600 1088 1700 x>6600",
            () => r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer6").GetStateName() != "Inactive", 30, 6);
        Hp3Ch2Tests.FlyLog = false;
    }

    /// <summary>Gate 6 (hp3content15): into the north tower (a hollow drum; a disc across it at z 2160, Mover6, with two
    /// holes), under the south hole, up through it circling slowly (the down arrow) while flapping, on up to the sixth
    /// hoop high in the tower's south wall (dracgate6 at (7072, 536), z ≈ 2830, south; Trigger13: timer7, dracgate7).</summary>
    internal static void HermGate6(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Legs(r, "F 7150 840 1900 near150; S 7150 840 2450 z>2300; S 7120 700 2900 z>2780");
        // hp3content20: the fire at the top of the north tower (DraconisForsFirePowerup2, (7075, 1085, 2852)) on the way up
        // to gate 6: the flame for the torch in the high room west of the south tower (SpellTrigger29 → HFS03's door)
        Legs(r, Environment.GetEnvironmentVariable("DEV_G6F") ?? "F 7075 1085 2840 ammo");
        Legs(r, "F 7072 528 2790 y<560; F 7072 300 2790 y<450");
        Assert.True(r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer7").GetStateName() != "Inactive", $"timer7 runs after gate 6: {Timers(r)}");
    }

    /// <summary>Gate 7 (hp3content15): down the south tower (two discs across it, Mover20 at z 2448 and Mover43 at 2160,
    /// each with holes): slowly through Mover20's north-west hole, across to Mover43's west hole, down through it to the
    /// tower's foot and south through the seventh hoop (dracgate7 at (7072, -564), z ≈ 1505; Trigger4: timer8, dracgate8,
    /// the moving walls hwalls).</summary>
    internal static void HermGate7(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        string down = "S 7000 250 2250 z<2380; F 6800 -150 2250 near120; S 6800 -150 1450 z<2000; S 6900 -250 1450 z<1600; F 7072 -450 1460 near60; F 7072 -800 1460 y<-620";
        if (r.Hero is AviforPawn { FlameAmmo: > 0 })
        {
            // hp3content20: the torch in the high room west of the south tower (SpellTrigger29, (6016, -18, 3233)): up the
            // tower's top to the doorway in its west wall (x ≈ 6475-6550, y -90..60, z 3030-3170), west into the room, the
            // fire breathed (→ gtorchflame, 10110HermExamdragon3QCdis: 10110HermExamdragon3QC, shielddoor2 — HFS03's door);
            // back out through the doorway to where gate 6 let the bird in, then down the tower as before (timed: the discs)
            Legs(r, Environment.GetEnvironmentVariable("DEV_G7UP") ?? "F 6750 -10 3100 near80; F 6300 -10 3100 x<6420");
            BreatheAt(r, "SpellTrigger29", () => !r.w.FindActor("SpellTrigger29").bCollideActors, "the high torch", new[] { 110f, 95f, 80f, 125f, 70f, 140f, 60f }, 0f, -20f);
            // the shield door's camera scene follows after ≈ 2 s: the bird turns back meanwhile (slow, a tight turn)
            FlyLeg(r, new Vector(6300f, -10f, 3080f), () => r.Played("10110HermExamdragon3") || !(r.Hero is AviforPawn), 60 * 4, 0.35f, -1f);
            r.Idle(60 * 4, () => r.Played("10110HermExamdragon3"));
            r.WaitScenes();
            Assert.True(r.Played("10110HermExamdragon3"), $"10110HermExamdragon3: {r.Where}");
            Log(r, $"after the high torch: {r.Where}; timers {Timers(r)}; {Movers(r, "Mover20", "Mover43")}");
            Legs(r, Environment.GetEnvironmentVariable("DEV_G7BACK") ?? "S 6300 -10 3100 x>6110; F 6420 10 3100 z<3140; F 6700 -10 3100 x>6640");
            Hp3Ch2Tests.FlyLog = HangLog;
            LegsTimed(r, down, () => r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer8").GetStateName() != "Inactive", 30, 10);
            Hp3Ch2Tests.FlyLog = false;
        }
        else Legs(r, down);
        Assert.True(r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer8").GetStateName() != "Inactive", $"timer8 runs after gate 7: {Timers(r)}");
    }

    /// <summary>The final gate (hp3content15): south of gate 7 a room crossed by four staggered walls (x 6800 and 6100 from
    /// the north, 6450 and 5750 from the south) — a weave; north out of its west end into the corridor and west along y ≈ -320
    /// through the gaps of its two sliding walls (x 5096 and 4744: a 512-UU wall and a column each side of a 160-UU gap,
    /// hwalls, sliding ±62 every 2 s; timed); south through the gaps at (4625, -600) and (4545, -830) into the hall of the sliding wall pairs (x 3488, 3840, 4192, 4368: a middle gap sliding ±60 every 2 s;
    /// at y ≈ -1205; timed) and west, low (z ≈ 1505), through the final gate (dracgate8; Trigger7 finaltimertrigger: timer8 off, finalgateGoTo0) to
    /// the fire (DraconisForsFirePowerup0).</summary>
    internal static void HermGate8(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var bird = (AviforPawn)r.Hero;
        Legs(r, "F 6950 -780 1600 y<-740; F 6800 -780 1600 x<6830; F 6450 -910 1600 x<6480; F 6100 -790 1600 x<6130; F 5750 -910 1600 x<5780; S 5650 -620 1600 y>-860; F 5650 -520 1600 y>-570");
        Hp3Ch2Tests.FlyLog = HangLog;
        LegsTimed(r, Environment.GetEnvironmentVariable("DEV_G8A") ?? "S 5500 -320 1600 y>-450; F 4550 -320 1600 x<4600", null, 30, 6);
        Legs(r, Environment.GetEnvironmentVariable("DEV_G8B") ?? "S 4625 -700 1600 y<-400; F 4625 -650 1600 y<-560; F 4545 -830 1600 y<-780; F 4545 -1210 1600 y<-1150");
        LegsTimed(r, Environment.GetEnvironmentVariable("DEV_G8C") ?? "S 4200 -1205 1550 x<4500; F 4280 -1205 1550 x<4280; F 3660 -1205 1550 x<3660; F 3300 -1215 1470 x<3300; F 2910 -1215 1470 x<2950", () => ((AviforPawn)r.Hero).FlameAmmo > 0, 30, 6);
        Hp3Ch2Tests.FlyLog = false;
        Log(r, $"the fire: {r.Where} ammo {((AviforPawn)r.Hero).FlameAmmo}; timers {Timers(r)}");
    }

    /// <summary>
    /// The last torch (hp3content15): west across the final hall toward the torch on its west wall (SpellTrigger3, r 50,
    /// h 60) at its height; the fire button pressed when it is <c>d</c> UU ahead (the flame stays on the beak and must
    /// overlap it, the torch within the facing's 0.8 cone). Test player's timing search (as <see cref="JumpOnto"/>): the
    /// distance tried from far to near from the same moment (snapshot restored) until the torch lights
    /// (10110HermExamdragonFinal: the bird's flight ends). The kept run is plain input.
    /// </summary>
    internal static void HermTorch(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Legs(r, "F 2650 -1225 1690 x<2700");
        BreatheAt(r, "SpellTrigger3", () => r.Played("10110HermExamdragonFinal"), "the last torch", new[] { 110f, 95f, 80f, 125f, 70f, 140f, 60f });
        r.WaitScenes();
    }

    /// <summary>
    /// hp3content15/20: a torch breathed at in flight — the bird flown at <paramref name="torchName"/> at its height (turn
    /// and flaps only, plus <paramref name="fwd"/>), the fire pressed when the torch is <c>d</c> UU ahead (2D). Test
    /// player's timing search (as <see cref="JumpOnto"/>): the distances tried in turn from the same moment (snapshot
    /// restored) until <paramref name="lit"/> holds. The kept run is plain input.
    /// </summary>
    internal static void BreatheAt(Run r, string torchName, Func<bool> lit, string what, float[] ds, float fwd = 0f, float dz = -40f)
    {
        foreach (var d in ds)
        {
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            var torch = r.w.FindActor(torchName);
            bool fired = false;
            for (int t = 0; t < 60 * 6 && r.Hero is AviforPawn b; t++)
            {
                var to = torch.Location - b.Location;
                int err = (short)(to.Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
                var din = new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f), aForward = fwd };
                if (b.Location.Z + b.Velocity.Z * 0.35f < torch.Location.Z + dz && t % 8 == 0) { din.Buttons |= DeviceButtons.Jump; din.Pressed |= DeviceButtons.Jump; }
                if (!fired && to.Size2D() < d) { din.Buttons |= DeviceButtons.Fire; din.Pressed |= DeviceButtons.Fire; fired = true; if (HangLog) Log(r, $"  fire at d {to.Size2D():0}: {r.Where}"); }
                r.Step(new[] { din });
                if (fired && t % 4 == 0 && lit()) break;
            }
            r.Idle(60, lit);
            if (lit()) { Log(r, $"{what} lit (fire at {d} UU): {r.Where}"); return; }
            Log(r, $"  {what} try d {d}: not lit; {r.Where}");
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
        }
        Assert.Fail($"{what}: {r.Where}");
    }

    /// <summary>
    /// hp3content20: the fire again — from the ledge over the statue's niche back over the hall to the fire
    /// (DraconisForsFirePowerup3: InactiveTime 6 in this level, so it glows again by then) before the first gate: one
    /// flame for the torch over gate 3 (SpellTrigger0 → HFS04's shield door).
    /// </summary>
    internal static void HermRefire(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        var fire = r.w.FindActor("DraconisForsFirePowerup3");
        Hp3Ch2Tests.FlyLog = HangLog;
        r.Idle(60 * 8, () => ((DraconisForsFirePowerup)fire).CanBeGrabbed());
        Hp3Ch2Tests.FlyTo(r, fire.Location + new Vector(0f, 0f, -20f), 60 * 20, () => bird.FlameAmmo > 0, 60f);
        Hp3Ch2Tests.FlyLog = false;
        Log(r, $"the fire again: {r.Where} ammo {bird.FlameAmmo}; timers {Timers(r)}");
        Assert.True(bird.FlameAmmo > 0, $"the fire again: {r.Where}");
    }

    /// <summary>
    /// The end (hp3content15): Hermione again (by the statue); through the third shield door (shielddoor3, opened by the
    /// last torch's dispatcher) into the final hall, onto the last shield HFS05 (its Trigger5, Hermione only: Idoordis —
    /// the I door's lock and the door, 1.5 s apart), south through the I door into the end trigger (EndChallengeTrigger0:
    /// every shield → 10300HermExamExitWIN, else 10301HermExmExitLOSE; ONEXIT FinalExamGame1 → the exam page).
    /// </summary>
    internal static void HermEnd(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        r.WaitScenes();
        Assert.IsType<Hermione>(r.Hero);
        Log(r, $"Hermione: {r.Where}; {Movers(r, "Mover42", "Mover81", "Mover80")}");
        // hp3content20: the two optional shields behind the doors the high torches opened (shielddoor1: HFS04, shielddoor2:
        // HFS03), on foot before HFS05
        foreach (var (tag, torch) in new[] { ("HFS03", "SpellTrigger29"), ("HFS04", "SpellTrigger0") })
        {
            if (r.w.FindActor(torch).bCollideActors) continue;   // that torch was not lit
            var s = r.w.Actors.OfType<ChallengeStar>().First(c => c.Tag == tag);
            var to = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(s.Location.X, s.Location.Y, 0f), 12f, 60f, 400000);
            Assert.True(to != null, $"route to {tag}: {Hp3GridRoute.LastFailure}");
            Walk(r, 60 * 30, () => s.bDeleteMe, to.ToArray());
            Walk(r, 60 * 5, () => s.bDeleteMe, s.Location);
            r.Idle(60);
            r.WaitScenes();
            Log(r, $"{tag} {s.bDeleteMe}: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound(tag), $"{tag}: {r.Where}");
        }
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "HFS05");
        var spot = new Vector(star.Location.X - 40f, star.Location.Y, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, spot, 12f, 60f, 400000);
        Assert.True(route != null, $"route to HFS05: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 30, () => star.bDeleteMe || (r.Hero.Location - new Vector(spot.X, spot.Y, r.Hero.Location.Z)).Size2D() < 16f, route.ToArray());
        Walk(r, 60 * 5, () => star.bDeleteMe, star.Location);
        r.Idle(60 * 3);
        r.WaitScenes();
        Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("HFS05"), $"HFS05: {r.Where}");
        Log(r, $"HFS05: {r.Where}; scenes {string.Join(", ", r.Scenes)}; {Movers(r, "Mover81", "Mover80")}");
        var end = r.w.FindActor("EndChallengeTrigger0");
        r.Idle(60 * 2, () => !((Mover)r.w.FindActor("Mover80")).bInterpolating);
        Log(r, $"I door: {Movers(r, "Mover81", "Mover80")}");
        // through the I door's passage (x 2650-2725) south
        Walk(r, 60 * 20, () => r.Played("10301HermExmExitLOSE") || r.Played("10300HermExamExitWIN"), new Vector(2688f, -1400f, 0f), new Vector(2688f, -1500f, 0f), new Vector(2688f, -1640f, 0f));
        r.Idle(60 * 60, () => Hp3Game.FinalExamPage(r.w) != null);
        Log(r, $"end: {r.Where}; scenes {string.Join(", ", r.Scenes)}; page {Hp3Game.FinalExamPage(r.w) != null} shields {Hp3Game.FinalExamShields(r.w)}");
    }

    /// <summary>Gates 1 and 2 (hp3content15): from the ledge over the statue's niche north through the first hoop
    /// (dracgate1; Trigger6: timer2, dracgate2 opens), down to the floor before the stone partition (its only opening a
    /// low arch at floor level, x 1780-1940, z 1635-1707), walked through the arch, a flap up and on through the second
    /// hoop (dracgate2; Trigger1: timer3dis - timer2 off, timer3 on, dracgate3).</summary>
    internal static void HermGate2(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        Legs(r, "F 1856 -900 1710 near80; F 1856 -560 1710 y>-600; D 1856 -380 1600 land; W 1856 -200 1660 y>-290; F 1856 0 1710 y>40; F 1856 300 1710 y>150");
        Assert.True(r.w.Actors.OfType<SimpleTimerPuzzle>().First(t => t.Tag == "timer3").GetStateName() != "Inactive", $"timer3 runs after gate 2: {Timers(r)}");
    }

    /// <summary>The gates (in progress): north through dracgate1, then on.</summary>
    internal static void HermGates(Run r)
    {
        if (DevRoutes(r) | DevLook(r)) return;
        if (!(r.Hero is AviforPawn bird)) return;
        Hp3Ch2Tests.FlyLog = HangLog;
        string Gates() => Movers(r, "Mover9", "Mover10", "Mover21", "Mover47");
        Log(r, $"bird r {bird.CollisionRadius} h {bird.CollisionHeight} path {bird.PathManager?.ObjectName} usepath {bird.bUsePath}");
        if (Environment.GetEnvironmentVariable("DEV_DIVE") is string dive)
        {
            var dv = dive.Split(' ').Select(float.Parse).ToArray();   // lookUp ticks forward
            var p0 = new Vector(1856f, -900f, 1760f);
            Hp3Ch2Tests.FlyTo(r, p0, 60 * 8, () => (bird.Location - p0).Size() < 60f, 0f);
            for (int t = 0; t < dv[1]; t++)
            {
                var to = new Vector(1856f, 400f, 0f) - bird.Location;
                int err = (short)(to.Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
                r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f), aLookUp = dv[0], aForward = dv[2] } });
                if (t % 10 == 0) Log(r, $"  dive t{t} {bird.Location} v {bird.Velocity} {bird.Physics} cam {r.controller.Camera.rCurrRotation} des {r.controller.DesiredRotation}");
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("DEV_WATCH") is string watch)
        {
            // DEV_WATCH "name name …": their heights every 0.25 s for 8 s (the bird idles)
            for (int t = 0; t < 32; t++)
            {
                Log(r, "  watch " + string.Join(" ", watch.Split(' ').Select(n => r.w.FindActor(n)).Where(a => a != null).Select(a => $"{a.ObjectName}:{a.Location.X:0},{a.Location.Y:0},{a.Location.Z:0}" + (a is Mover m ? $"k{m.KeyNum}" : ""))));
                for (int k = 0; k < 15; k++) r.Step(null);
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("DEV_TLEGS") is string tlegs) { Hp3Ch2Tests.FlyLog = HangLog; LegsTimed(r, tlegs); Hp3Ch2Tests.FlyLog = false; return; }
        if (Environment.GetEnvironmentVariable("DEV_LEGS") is string legs) { Hp3Ch2Tests.FlyLog = HangLog; FlyLegs(r, legs); Hp3Ch2Tests.FlyLog = false; return; }
        foreach (var wp in (Environment.GetEnvironmentVariable("DEV_WPS") ?? "1856 -900 1760; 1856 -664 1760; 1856 -400 1760; 1856 -100 1760; 1856 -8 1740; 1856 200 1740").Split(';'))
        {
            var v = wp.Trim().Split(' ').Select(float.Parse).ToArray();
            var p = new Vector(v[0], v[1], v[2]);
            Hp3Ch2Tests.FlyTo(r, p, 60 * 8, () => (bird.Location - p).Size() < 60f || !(r.Hero is AviforPawn), 0f, float.Parse(Environment.GetEnvironmentVariable("DEV_LEAD") ?? "0.35", System.Globalization.CultureInfo.InvariantCulture));
            var t6 = (Trigger)r.w.FindActor("Trigger6");
            Log(r, $"wp {p}: {r.Where}; timers {Timers(r)}; {Gates()}; T6 touching [{string.Join(",", t6.Touching.Where(a => a != null).Select(a => a.ObjectName))}] type {t6.TriggerType} ct {t6.CollideType} r {t6.CollisionRadius} h {t6.CollisionHeight} rot {t6.Rotation} active {t6.bInitiallyActive} st {t6.GetStateName()} coll {t6.bCollideActors}; bird player {bird.IsPlayerPawn()} rel {bird.IsRelevantToTrigger(t6)}");
            if (!(r.Hero is AviforPawn)) break;
        }
        Hp3Ch2Tests.FlyLog = false;
    }

    /// <summary>A quick cast by input: the camera turned at <paramref name="target"/> (no button), then fire held until the
    /// cursor locks exactly it, then released. Returns whether it locked.</summary>
    internal static bool FastCast(Run r, Actor target, int maxTicks = 90)
    {
        var c = r.controller;
        bool firing = false;
        for (int i = 0; i < maxTicks; i++)
        {
            var aim = (target.Location - c.vCameraStart()).Rotation();
            var cam = c.rCameraRot();
            int dy = (short)(aim.Yaw - cam.Yaw), dp = (short)(aim.Pitch - cam.Pitch);
            if (!firing && (Math.Abs(dy) < 600 || i > 25)) firing = true;
            var locked = (c.Cursor as SpellCursor)?.aCurrentTarget;
            if (firing && locked == target) { r.Step(new[] { new DeviceInput { Buttons = DeviceButtons.Fire } }); r.Step(null); return true; }
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(dy / 1200f, -1f, 1f), aLookUp = Math.Clamp(dp / 1200f, -1f, 1f), Buttons = firing ? DeviceButtons.Fire : DeviceButtons.None } });
        }
        if (HangLog) Log(r, $"  no lock on {target.ObjectName}: got {(c.Cursor as SpellCursor)?.aCurrentTarget?.ObjectName}; {r.Where}");
        // a lock on something else: look away before letting go
        for (int i = 0; i < 10; i++) r.Step(new[] { new DeviceInput { aLookUp = -1f, Buttons = DeviceButtons.Fire } });
        r.Step(null);
        return false;
    }

    /// <summary>The rabbit hops by input along a grid route, waypoint by waypoint (close, so it does not cut a pit's corner).</summary>
    internal static void HopRoute(Run r, List<Vector> route)
    {
        Log(r, $"hop route {string.Join(" ", route.Select(q => $"({q.X:0},{q.Y:0})"))}");
        foreach (var p in route)
        {
            bool ok = Creep(r, p, 8f, 60 * 5);
            if (HangLog) Log(r, $"  wp ({p.X:0},{p.Y:0}) {ok}: {r.Where}" + (ok ? "" : $"; ahead {Ahead(r, p)}"));
            Assert.True(ok, $"the rabbit at ({p.X:0}, {p.Y:0}): {r.Where}");
            Assert.True(r.Hero is LapiforPawn, $"the rabbit on its route: {r.Where}");
        }
    }

    /// <summary>By input toward <paramref name="to"/>: the camera turned at it, forward scaled down near it and while the
    /// camera still turns (a narrow path's precision); until within <paramref name="radius"/>.</summary>
    internal static bool Creep(Run r, Vector to, float radius, int ticks, float maxForward = 0.6f)
    {
        for (int t = 0; t < ticks; t++)
        {
            var h = r.Hero;
            if (h == null) { r.Step(null); continue; }
            var d = new Vector(to.X - h.Location.X, to.Y - h.Location.Y, 0f);
            if (d.Size2D() < radius && h.Physics == EPhysics.PHYS_Walking) return true;
            int diff = (short)(d.Rotation().Yaw - r.controller.rCameraRot().Yaw);
            var input = new DeviceInput { aTurn = Math.Clamp(diff / 2000f, -1f, 1f) };
            if (Math.Abs(diff) < 2000) input.aForward = Math.Clamp(d.Size2D() / 80f, 0.2f, maxForward);
            r.Step(new[] { input });
        }
        return false;
    }

    /// <summary>Dev: DEV_ROUTE "x y; x y …" — a grid route for the current hero to each point (or why not).</summary>
    internal static bool DevRoutes(Run r)
    {
        if (Environment.GetEnvironmentVariable("DEV_ROUTE") is not string s) return false;
        Hp3NightTests.DevLooked = true;
        foreach (var p in s.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = p.Trim().Split(' ').Select(float.Parse).ToArray();
            var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(v[0], v[1], 0f), float.Parse(Environment.GetEnvironmentVariable("DEV_STEP") ?? "12"), float.Parse(Environment.GetEnvironmentVariable("DEV_DROP") ?? "120"), 400000);
            Log(r, $"route to ({v[0]}, {v[1]}): {(route == null ? "none: " + Hp3GridRoute.LastFailure : string.Join(" ", route.Select(q => $"({q.X:0},{q.Y:0},{q.Z:0})")))}");
        }
        return true;
    }

    static (string, Action<Run>)[] HermStages => new (string, Action<Run>)[]
    {
        ("a", HermA),
        ("a7", HermA7),
        ("atun", HermATunnel),
        ("asouth", HermASouth),
        ("b", HermB),
        ("knights", HermKnights),
        ("c", HermC),
        ("drag", HermDragon),
        ("flight", HermFlight),
        ("refire", HermRefire),
        ("g2", HermGate2),
        ("g3", HermGate3),
        ("g4", HermGate4),
        ("g5", HermGate5),
        ("g6", HermGate6),
        ("g7", HermGate7),
        ("g8", HermGate8),
        ("torch", HermTorch),
        ("end", HermEnd),
        ("gates", HermGates),
    };

    /// <summary>
    /// HP3_FA2Hermione by input from its opening (10110HermExamIntro) to the exam page and on to Harry's exam (H3.22/H3.23):
    /// Lapifors at the statue; the rabbit digs the corridor's mound, eats through the west wall's tunnel, digs the
    /// south-west mound, goes through the south wall's hole into the south room (the curved path between the pits, a jump
    /// over the last pit), eats into the east tunnel (the root hopped over) and out into the east strip, digs the last
    /// mound (HermFinalExam_revertfromrabbit: Hermione again); Spongify pads 5, 7, 0 over the trellises onto the north-east
    /// ledge (HFS01); the knights' platforms (HFS02); Alohomora at the B door; C's four Depulso plates
    /// (10110HermExamdragon); Draconifors at the statue: the bird takes the fire over the hall, lights the torch over the
    /// statue (HermFinal1stPort, the first gate opens) and flies the gate race (hp3content15): eight hoops on 6-40 s timers
    /// (the low arches walked through, the greenhouse slalom, the windows at four heights, the moving and sliding walls,
    /// the two towers' discs), the fire behind the final gate, the last torch (10110HermExamdragonFinal); Hermione through
    /// the third shield door onto HFS05 (the I door opens), into the end trigger, the page, Exit → HP3_FA3Harry.
    /// hp3content20 (H3.28): the WIN ending — the bird takes the hall's fire a second time before the first gate and lights
    /// the torch over the greenhouse roof (SpellTrigger0 → 10110HermExamdragon2: shielddoor1), takes the north tower's fire
    /// on the way up to gate 6 and lights the torch in the high room west of the south tower (SpellTrigger29 →
    /// 10110HermExamdragon3: shielddoor2), both within the gates' timers; Hermione picks up HFS03 and HFS04 behind the two
    /// doors before HFS05: all five shields → 10300HermExamExitWIN.
    /// </summary>
    [SkippableFact]
    public void Herm_ByInput_WholeExam()
    {
        var r = StartHermione(_o);
        foreach (var (name, play) in HermStages)
        {
            if (name == "gates") break;   // the dev stage
            _o.WriteLine($"== {name}");
            play(r);
        }
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        foreach (var tag in new[] { "HFS01", "HFS02", "HFS03", "HFS04", "HFS05" }) Assert.True(m.HasChallengeStarBeenFound(tag), $"{tag} by input");
        Assert.True(r.Played("HermFinalExam_revertfromrabbit"));
        Assert.True(r.Played("10110HermExamdragon"));
        Assert.True(r.Played("HermFinal1stPort"));
        Assert.True(r.Played("10110HermExamdragon2"));
        Assert.True(r.Played("10110HermExamdragon3"));
        Assert.True(r.Played("10110HermExamdragonFinal"));
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; found {m.NumFound()}/{m.TotalInLevel()}; health {r.Hero?.Health}");
        Assert.True(r.Played("10300HermExamExitWIN"), "10300HermExamExitWIN should play");
        Assert.False(r.Played("10301HermExmExitLOSE"));
        Assert.NotNull(Hp3Game.FinalExamPage(r.w));
        Assert.Equal(5, Hp3Game.FinalExamShields(r.w));
        r.WaitScenes();
        Assert.True(Hp3Game.ChooseFinalExam(r.w, true));   // the player's click on the page's Exit (see FinalExam.cs)
        r.Idle(60 * 20, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} travel {Hp3Game.PendingTravel(r.w)}");
        Assert.StartsWith("HP3_FA3Harry", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Herm_Dev()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = StartHermione(_o);
        try { Hp3NightTests.DevStages(r, "fa2herm", HermStages); }
        finally { DevImage(r); }
    }
}
