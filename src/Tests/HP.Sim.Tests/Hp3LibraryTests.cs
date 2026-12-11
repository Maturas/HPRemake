using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content9: HP3_Adv3Library at GState070 (from ExpBoggartsGone on HP3_Adv2ExpPatronum) — 7100ScabbersGone on the
/// seventh floor, 7110Library_Intro, the flying-book battles and the library's puzzles to 7170Library_Exit.
/// </summary>
public class Hp3LibraryTests
{
    readonly ITestOutputHelper _o;
    public Hp3LibraryTests(ITestOutputHelper o) { _o = o; }

    internal static Run Start(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_Adv3Library", "GSTATE070");

    /// <summary>The fields a level designer can set on <paramref name="a"/> (the game classes' own, not the engine's),
    /// non-default values only.</summary>
    internal static string Fields(Actor a)
    {
        var sb = new System.Text.StringBuilder();
        int depth = int.Parse(Environment.GetEnvironmentVariable("PROBE_DEPTH") ?? "2");
        var stop = new[] { "KWPawn", "HPPawn", "Pawn", "Actor", "KWActor", "Triggers", "Info", "Keypoint" };
        int d = 0;
        for (var t = a.GetType(); t != null && d < depth && !stop.Contains(t.Name) && t.Namespace != null && (t.Namespace.StartsWith("HP.Game.HP3") || t.Namespace.StartsWith("HP.Sim")); t = t.BaseType, d++)
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (f.Name.StartsWith("CameraSet") || f.Name.EndsWith("Sound") || f.Name.EndsWith("Snds") || f.FieldType.IsGenericType) continue;
                var v = f.GetValue(a);
                if (v == null) continue;
                string s;
                if (v is Array arr) { var items = arr.Cast<object>().Where(x => x != null && !IsDefault(x)).Select(x => Str(x)).ToList(); if (items.Count == 0) continue; s = "[" + string.Join("; ", items) + "]"; }
                else { if (IsDefault(v)) continue; s = Str(v); }
                sb.Append($" {f.Name}={s}");
            }
        return sb.ToString();
    }
    static bool IsDefault(object v) => v switch
    {
        bool b => !b, int i => i == 0, float f => f == 0f, byte by => by == 0, Name n => n.IsNone, string s => s.Length == 0,
        _ => v.GetType().IsValueType && v.Equals(Activator.CreateInstance(v.GetType())),
    };
    static string Str(object v)
    {
        if (v is Actor a) return a.ObjectName.ToString();
        if (v.GetType().IsValueType && !v.GetType().IsPrimitive && !v.GetType().IsEnum && v is not Name && v is not Vector && v is not Rotator)
            return "{" + string.Join(",", v.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => (f.Name, x: f.GetValue(v))).Where(p => p.x != null && !IsDefault(p.x)).Select(p => $"{p.Name}:{Str(p.x)}")) + "}";
        return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Locks the spell cursor on <paramref name="target"/> by input: the camera turns to it first, then fire is
    /// held; a lock on another target is released and tried again. Returns the locked target (fire still held).</summary>
    internal static Actor LockOn(Run r, Actor target, int ticks = 360)
    {
        var c = r.controller;
        bool firing = false;
        for (int i = 0; i < ticks; i++)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - c.vCameraStart()).Rotation();
            int dy = (short)(aim.Yaw - cam.Yaw), dp = (short)(aim.Pitch - cam.Pitch);
            var locked = (c.Cursor as SpellCursor)?.aCurrentTarget;
            if (locked == target) return locked;
            if (locked != null) firing = false;
            else if (Math.Abs(dy) < 600 && Math.Abs(dp) < 600) firing = true;
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(dy / 3000f, -1f, 1f), aLookUp = Math.Clamp(dp / 3000f, -1f, 1f), Buttons = firing ? DeviceButtons.Fire : DeviceButtons.None } });
        }
        return (c.Cursor as SpellCursor)?.aCurrentTarget;
    }

    /// <summary>Carpe Retractum on a pull-and-drop anchor by input: lock, release (the cast), hang until the swing settles,
    /// jump to let go, land.</summary>
    internal static void PullAndDrop(Run r, RetractumTarget anchor, int hangTicks = 60)
    {
        var hero = r.Hero;
        var locked = LockOn(r, anchor);
        Assert.Same(anchor, locked);
        r.Step(null);
        for (int i = 0; i < 240 && (!anchor.bReachedDest || hero.Velocity.Size2D() > 28f); i++) r.Step(null);
        Assert.True(anchor.bReachedDest, $"{hero.ObjectName} should reach {anchor.ObjectName}: {r.Where}");
        r.Idle(hangTicks);
        r.Step(new[] { new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } });
        for (int i = 0; i < 150 && hero.Physics != EPhysics.PHYS_Walking; i++) r.Step(null);
        r.o.WriteLine($"{anchor.ObjectName}: landed {r.Where} on {hero.Base?.ObjectName}");
        Assert.Equal(EPhysics.PHYS_Walking, hero.Physics);
    }

    /// <summary>Test tool (not game code): a flight route for <paramref name="p"/> through free space — a breadth-first
    /// search on a 3D grid (<paramref name="step"/> UU across, <paramref name="zStep"/> up) where a move between cells is
    /// allowed when the pawn's collision box sweeps it without a hit (static geometry and movers as they are now).
    /// Null if there is none within <paramref name="maxCells"/>.</summary>
    internal static List<Vector> FlyRoute(Pawn p, Vector from, Vector to, float step = 32f, float zStep = 24f, float zMin = 260f, float zMax = 720f, int maxCells = 300000)
    {
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        (int, int, int) Cell(Vector v) => ((int)MathF.Round(v.X / step), (int)MathF.Round(v.Y / step), (int)MathF.Round(v.Z / zStep));
        Vector At((int x, int y, int z) c) => new Vector(c.x * step, c.y * step, c.z * zStep);
        var start = Cell(from); var goal = Cell(to);
        var prev = new Dictionary<(int, int, int), (int, int, int)> { [start] = start };
        var q = new Queue<(int, int, int)>(); q.Enqueue(start);
        bool found = false;
        while (q.Count > 0 && prev.Count < maxCells)
        {
            var c = q.Dequeue();
            if (c == goal) { found = true; break; }
            foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
            {
                var n = (c.Item1 + dx, c.Item2 + dy, c.Item3 + dz);
                if (prev.ContainsKey(n)) continue;
                var nv = At(n);
                if (nv.Z < zMin || nv.Z > zMax) continue;
                p.XLevel.SingleLineCheck(out var hit, p, nv, c == start ? from : At(c), TraceFlags.World, ext);
                if (hit.Time < 1f) continue;
                prev[n] = c; q.Enqueue(n);
            }
        }
        if (!found) return null;
        var path = new List<Vector>();
        for (var c = goal; c != start; c = prev[c]) path.Add(At(c));
        path.Reverse();
        // thin to the points where the direction changes
        var thin = new List<Vector>();
        for (int i = 0; i < path.Count; i++)
        {
            if (i == 0 || i == path.Count - 1) { thin.Add(path[i]); continue; }
            var d0 = path[i] - path[i - 1]; var d1 = path[i + 1] - path[i];
            if ((d0 - d1).Size() > 0.1f) thin.Add(path[i]);
        }
        return thin;
    }

    static bool Active(PoxieManager m) => m.IsInState("StateActive");
    static bool Alive(FlyingBook b) => !b.bDeleteMe && !b.IsInState("stateFallingToDeath") && !b.IsInState("StateIdle");

    /// <summary>Fights the flying books of <paramref name="tag"/> by input: the cursor locks the nearest live book, a
    /// short cast (Rictusempra), a pause; until <paramref name="until"/>.</summary>
    internal static void FightBooks(Run r, Name tag, int ticks, Func<bool> until, List<string> log)
    {
        for (int t = 0; t < ticks && !until();)
        {
            var hero = r.Hero;
            if (hero == null || KWCutScene.Playing(r.w) != null) { r.Step(null); t++; continue; }
            var next = r.w.Actors.OfType<FlyingBook>().Where(b => b.Tag == tag && Alive(b))
                .OrderBy(b => (b.Location - hero.Location).Size()).FirstOrDefault();
            if (next == null) { r.Step(null); t++; continue; }
            long f0 = r.w.FrameCount;
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, next);
            r.Step(null);
            t += (int)(r.w.FrameCount - f0);
            log.Add(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.0} cast at {next.ObjectName} ({next.GetStateName()} {(next.Location - hero.Location).Size():0}) locked {locked?.ObjectName} hp {(hero as Pawn)?.Health} left {r.w.Actors.OfType<FlyingBook>().Count(b => b.Tag == tag && !b.bDeleteMe && !b.IsInState("stateFallingToDeath"))}"));
            r.Idle(30); t += 30;
        }
    }

    /// <summary>
    /// HP3_Adv3Library (GState070) start to finish by input (≈280 s of game time):
    /// Harry — 7100ScabbersGone, 7110Library_Intro, the three flying-book battles (BookBattleA → B → C, PoxieManager:
    /// each won battle's EventToSendWhenDone starts the next; C's EndbattleDis → 7130Library_Obelisk);
    /// Ron (7130: SwitchControlToMe) — Carpe Retractum on RT1 over the table (he hangs in Trigger2/Trigger15: RaiseTable
    /// lifts the table under him, RWDispatcher turns on RT5, the rope trigger and Hang2), lets go onto the table, swings
    /// on RT5 to the gallery, pulls the rope (SpellTrigger34 → LIBPullDispatch → 7140Library_bookcas);
    /// Hermione (7140: SwitchControlToMe) — up the bookcase stairway (three jumps), the padlocked door with Ron
    /// (CompanionSpellTrigger3 → CompUnlockDoorADis → 7150Library_Door), Lumos from the gargoyle (the Lumos wall to the
    /// corridor), the imps (Trigger1 → ImpLibraryManager; EventToSendWhenDone DragonGate opens the gate), Draconifors on
    /// the dragon statue: the dragon takes the fire pickup, flies over the hallway arch into the fireplace room and lights
    /// the torch (SpellTrigger0 → DRDis: the bookcases DRM1-3 open; 7160Library_Wall ends the dragon), Hermione walks
    /// through the fireplace room to the book: 7170Library_Exit → ChangeLevel HP3_InsideHub.
    /// </summary>
    [SkippableFact]
    public void Lib_070_BooksPuzzlesAndTheBookToTheHubByInput()
    {
        var r = Start(_o);
        Assert.True(r.Played("7100ScabbersGone") && r.Played("7110Library_Intro"));
        var log = new List<string>();
        var a = r.w.Actors.OfType<PoxieManager>().First(p => p.Tag == "BookBattleA");
        var b = r.w.Actors.OfType<PoxieManager>().First(p => p.Tag == "BookBattleB");
        var c = r.w.Actors.OfType<PoxieManager>().First(p => p.Tag == "BookBattleC");
        Assert.True(Active(a), "7110Library_Intro starts BookBattleA");
        FightBooks(r, "FlyingBooks", 60 * 120, () => Active(b), log);
        Assert.True(Active(b), "battle A won starts battle B");
        FightBooks(r, "FlyingBooksB", 60 * 120, () => Active(c), log);
        Assert.True(Active(c), "battle B won starts battle C");
        FightBooks(r, "FlyingBooksC", 60 * 120, () => r.Played("7130Library_Obelisk"), log);
        foreach (var l in log) _o.WriteLine(l);
        Assert.True(r.Played("7130Library_Obelisk"), "battle C won: EndbattleDis → 7130Library_Obelisk");
        r.WaitScenes();

        // Ron.
        Assert.IsType<Ron>(r.Hero);
        Hp3Adv2Tests.WalkTo(r, new Vector(-3136f, -330f, 40f), "walk under the obelisk", () => (r.Hero.Location - new Vector(-3136f, -330f, 40f)).Size2D() < 40f);
        PullAndDrop(r, (RetractumTarget)r.w.FindActor("RetractumTarget0"));
        Assert.Same(r.w.FindActor("Mover1"), r.Hero.Base);   // the raised table
        var rt5 = (RetractumTarget)r.w.FindActor("RetractumTarget5");
        Assert.True(rt5.bActive, "RWDispatcher turns on RWRetractTarget2");
        PullAndDrop(r, rt5);
        Assert.True(r.Hero.Location.Z > 280f, $"Ron lands on the gallery: {r.Where}");
        var rope = r.w.FindActor("SpellTrigger34");
        Assert.Same(rope, LockOn(r, rope));
        r.Step(null);
        r.Idle(240, () => r.Played("7140Library_bookcas"));
        Assert.True(r.Played("7140Library_bookcas"), "the rope: LIBPullDispatch → 7140Library_bookcas");
        r.WaitScenes();

        // Hermione.
        Assert.IsType<Hermione>(r.Hero);
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover4")).KeyNum);
        Hp3Adv2Tests.WalkTo(r, new Vector(-3136f, -760f, 40f), "walk to the bookcase steps", () => (r.Hero.Location - new Vector(-3136f, -760f, 40f)).Size2D() < 24f);
        r.WalkUntil(60 * 30, "climb the bookcase steps", () => r.Hero.Location.Z > 280f && r.Hero.Physics == EPhysics.PHYS_Walking,
            Hp3Autopilot.P(-3136f, -760f, 16f), Hp3Autopilot.P(-3136f, -812f, 8f, jump: true), Hp3Autopilot.P(-3136f, -860f, 12f),
            Hp3Autopilot.P(-3136f, -876f, 8f, jump: true), Hp3Autopilot.P(-3136f, -920f, 12f), Hp3Autopilot.P(-3136f, -940f, 8f, jump: true), Hp3Autopilot.P(-3136f, -1000f, 12f));
        Hp3Adv2Tests.WalkTo(r, new Vector(-3136f, -1200f, 296f), "walk to the padlocked door", () => (r.Hero.Location - new Vector(-3136f, -1200f, 296f)).Size() < 50f, 60 * 60);
        r.Idle(120);
        var cst = r.w.FindActor("CompanionSpellTrigger3");
        Assert.Same(cst, LockOn(r, cst));
        Hp3InsideHubTests.HoldAim(r, cst, 100);
        r.Idle(240, () => r.Played("7150Library_Door"));
        Assert.True(r.Played("7150Library_Door"), "the padlocks with Ron: CompUnlockDoorADis → 7150Library_Door");
        r.WaitScenes();
        var garg = r.w.FindActor("gargoyle2");
        Hp3Adv2Tests.WalkTo(r, new Vector(-3531f, -1460f, 296f), "walk to the gargoyle", () => (r.Hero.Location - new Vector(-3531f, -1460f, 296f)).Size2D() < 30f);
        Assert.Same(garg, LockOn(r, garg));
        r.Step(null);
        r.Idle(90);
        Assert.True(r.w.Level.PlayerHeroActor.bLumosOn, "the gargoyle lights Hermione's wand");
        var imm = r.w.Actors.OfType<ImpCombatManager>().First();
        Hp3Adv2Tests.WalkTo(r, r.w.FindActor("Trigger1").Location, "walk through the Lumos wall into the imps' corridor", () => !imm.IsInState("StateInactive"), 60 * 60);
        r.Idle(60);
        var imps = r.w.Actors.OfType<Imp>().Where(i => i.Tag == "ImpLibrary").ToArray();
        Hp3Ch1Tests.FightImps(r.w, r.host, r.controller, (HPHeroPawn)r.Hero, _o, imps, k => new Vector(-4160f + 90f * ((k / 3) % 2), -1700f - 120f * (k % 3), 0f), rounds: 24, keepMoving: true);
        r.Idle(270);
        _o.WriteLine($"imps done: {r.Where} hp {r.Hero.Health} manager {imm.GetStateName()}");
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover44")).KeyNum);   // DragonGate open
        Hp3Adv2Tests.WalkTo(r, new Vector(-4200f, -2176f, 296f), "walk to the dragon gate", () => (r.Hero.Location - new Vector(-4200f, -2176f, 296f)).Size2D() < 30f);
        var statue = r.w.Actors.OfType<DraconisForsStatue>().First();
        for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
        {
            Hp3Ch2Tests.CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes(60f);
        var fire = r.w.Actors.OfType<DraconisForsFirePowerup>().First();
        Hp3Ch2Tests.FlyTo(r, fire.Location, 60 * 30, () => bird.FlameAmmo > 0, 150f, 0f);
        Assert.Equal(1, bird.FlameAmmo);
        var fr = FlyRoute(bird, bird.Location, new Vector(-3456f, -2656f, 320f));
        Assert.True(fr != null, "a flight route into the fireplace room");
        _o.WriteLine($"fly route: {string.Join(" ", fr)}");
        foreach (var pt in fr) Hp3Ch2Tests.FlyTo(r, pt, 60 * 15, () => (bird.Location - pt).Size2D() < 40f, 200f, 0f);
        var torch = r.w.FindActor("SpellTrigger0");
        for (int i = 0; i < 90; i++)
        {
            int err = (short)((torch.Location - bird.Location).Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
            if (Math.Abs(err) < 600) break;
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f), aForward = -1f } });
        }
        Hp3Ch2Tests.Press(r, DeviceButtons.Fire);
        r.Idle(180, () => r.Played("7160Library_Wall"));
        _o.WriteLine($"fired: {r.Where} scenes {string.Join(",", r.Scenes)}");
        Assert.True(r.Played("7160Library_Wall"), "the torch lit: DRDis, 7160Library_Wall");
        r.WaitScenes();
        r.Idle(180);
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover43")).KeyNum);   // DRM1
        Assert.IsType<Hermione>(r.Hero);
        Assert.True(bird.bDeleteMe, "7160's OnExit ends the dragon");
        var exit = r.w.FindActor("CutSceneTrigger5");
        Hp3Adv2Tests.WalkTo(r, new Vector(-3520f, -2110f, 296f), "walk through the fireplace room to the book", () => r.Played("7170Library_Exit"), 60 * 90);
        r.WalkUntil(60 * 10, "reach the book", () => r.Played("7170Library_Exit"), Hp3Autopilot.P(exit.Location.X, exit.Location.Y, 8f));
        r.Idle(60 * 40, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"end: {r.Where} scenes {string.Join(",", r.Scenes)} travel {Hp3Game.PendingTravel(r.w)} state {r.w.Level.CurrentGameState}");
        foreach (var u in HP.Game.HP3.Unported.Calls().OrderByDescending(k => k.Value).Take(40)) _o.WriteLine($"unported {u.Key} {u.Value}");
        Assert.Equal("GState070", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_InsideHub", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>
    /// The Inside Hub's GState070 visit (from 7170Library_Exit) by input: LevelStart_InsideHub_GState070 → 7200TaskedCharms
    /// (the Monster Book in the corridor; Ron and Hermione follow Harry), Harry walks (the navigation network's path) to the
    /// charms classroom: 7250CharmsIntro (Flitwick's lesson; Trigger Glacius_Door_Mvr, SetGameState GState070) →
    /// ChangeLevel HP3_Ch3Glacius.
    /// </summary>
    [SkippableFact]
    public void Hub070_PlaysToTheCharmsChallengeByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", "GSTATE070");
        Assert.True(r.Played("7200TaskedCharms"), "the hub opens with 7200TaskedCharms");
        _o.WriteLine($"after 7200: {r.Where}");
        var trig = r.w.Actors.OfType<CutSceneTrigger>().First(t => t.Event == "7250CharmsIntro");
        Hp3InsideHubTests.NavWalk(r, trig, 60 * 150, "reach the charms classroom", () => r.Playing("7250CharmsIntro") || Hp3Game.PendingTravel(r.w) != null);
        r.Idle(60 * 180, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"classroom: {r.Where}; state {r.w.Level.CurrentGameState}; travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes)}");
        Assert.True(r.Played("7250CharmsIntro"));
        Assert.Equal("GState070", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_Ch3Glacius", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    void Dump(Run r, string names)
    {
        foreach (var n in names.Split(','))
        {
            var a = r.w.FindActor(n);
            if (a == null) { _o.WriteLine($"  {n}: missing"); continue; }
            string extra = a switch
            {
                Mover m => $" key {m.KeyNum} moving {m.bInterpolating}",
                RetractumTarget t => $" active {t.bActive} reached {t.bReachedDest}",
                Triggers tr => $" coll {tr.bCollideActors}",
                Pawn p => $" hp {p.Health} phys {p.Physics} ctrl {p.Controller?.GetStateName()}",
                _ => "",
            };
            _o.WriteLine($"  {n} {a.GetStateName()} at {a.Location}{extra}");
        }
    }

    /// <summary>Probe (HP_PROBE=1): the library's scripted actors and their fields (PROBE_CLASSES, comma list of class
    /// names), then the start (7100, 7110) and PROBE_SECONDS more of idling with the flying books' states.</summary>
    [SkippableFact]
    public void Lib_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv3Library");
        w.Ue2GameStateOption = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE070";
        w.BeginPlay();
        var classes = (Environment.GetEnvironmentVariable("PROBE_CLASSES") ?? "PoxieManager,Counter,Dispatcher,CompanionTrigger,CompanionCorral,CompanionSpellTrigger,Trigger,SpellTrigger,Mover,KWMover,RetractumTarget,ImpCombatManager,AlohomoraPadLock,RisingStatic,KWBlockingVolume,CutSceneTrigger,DraconiforsTorch,DraconisForsStatue,StatueDraconifors,LumosTrigger,LumosSparklesTrigger,HPScriptedSequence,KnightSpawner,KnightShieldSpawner,gargoyle,FlyingBook").Split(',');
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && classes.Contains(a.GetType().Name)).OrderBy(a => a.GetType().Name).ThenBy(a => a.ObjectName.ToString()))
            _o.WriteLine($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} state {a.GetStateName()} at {a.Location}:{Fields(a)}");
    }
}
