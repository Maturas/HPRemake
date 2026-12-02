using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Owner feedback L30–L41 (H2.md, third round, 2026-11-14), the simulation side.</summary>
public class Hp2Feedback3SimTests
{
    readonly ITestOutputHelper _o;
    public Hp2Feedback3SimTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> Ch1Travel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };
    static readonly Dictionary<string, object> Ch2Travel = new() { ["CurrentGameState"] = "GSTATE060", ["PreviousLevelName"] = "Grandstaircase_hub" };
    static readonly Dictionary<string, object> EntryTravel = new() { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Transition" };
    static readonly Dictionary<string, object> GroundsTravel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Entryhall_hub" };

    internal sealed class Cast
    {
        public Actor Target;
        public Vector Start;
        public int StartFrame = -1, CastFrame = -1;
        public string LockedSpell;
        public readonly List<string> Spells = new();
        public readonly List<(int f, string asset)> Sounds = new();
        public readonly List<string> Spawned = new();
        public H22FlowTests.Run Run;
    }

    /// <summary>
    /// Plays <paramref name="map"/> until Harry walks freely (no cut scene) and frame ≥ <paramref name="minFrame"/>; then
    /// puts Harry <paramref name="dist"/> uu from the target (the first of 16 directions with a clear line, on the floor)
    /// facing it, points the camera at it while LeftMouse is held for 50 ticks, and runs <paramref name="after"/> more
    /// ticks. Records the spells cast, Harry's sounds and the actors spawned after the cast.
    /// </summary>
    internal static Cast CastAt(string map, Dictionary<string, object> travel, Type[] spells, Func<World, Actor> pick, int minFrame, float dist = 180f, int after = 400, Action<H22FlowTests.Run, int, Cast> each = null, Vector? offset = null, int offsetYaw = 0, int player = 0)
    {
        var res = new Cast();
        var known = new HashSet<Actor>();
        int last = minFrame + 3000;
        var game = TestData.RequireHP2();
        var w0 = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, travel);
        var host = new SimHost(w0);
        for (int i = 0; i <= player; i++) host.AddPlayer(i);
        var run0 = new H22FlowTests.Run { World = w0, Host = host };
        res.Run = run0;
        bool stop = false;
        Action<H22FlowTests.Run, int> step = (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(player);
            foreach (var e in run.World.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Source == h && res.StartFrame >= 0) res.Sounds.Add((f, e.Asset));
            if (res.StartFrame < 0)
            {
                if (f < minFrame || !h.IsInState("PlayerWalking") || h.bIsCaptured) return;
                if (spells != null) foreach (var s in spells) h.AddToSpellBook(s);
                res.Target = pick(run.World);
                res.Start = res.Target.Location;
                if (offset is Vector o) H23WillowTests.Teleport(h, res.Target.Location.X + o.X, res.Target.Location.Y + o.Y, res.Target.Location.Z + o.Z, offsetYaw);
                else PlaceFacing(run.World, h, res.Target, dist);
                res.Spawned.Add($"harry placed at {h.Location} target at {res.Target.Location} rot {res.Target.Rotation} r {res.Target.CollisionRadius} w {res.Target.CollisionWidth} type {res.Target.CollideType} active {(res.Target as spellTrigger)?.bInitiallyActive} front {(res.Target as spellTrigger)?.bHitJustFromFront}");
                foreach (var a in run.World.Actors) if (a != null) known.Add(a);
                res.StartFrame = f;
                return;
            }
            int k = f - res.StartFrame;
            if (k < 60)
            {
                var d = (res.Target.Location + res.Target.CentreOffset - h.Cam.Location).Rotation();
                int cy = h.Cam.rCurrRotation.Yaw;
                d.Yaw = cy + (short)(d.Yaw - cy);
                h.Cam.rDestRotation = d;
            }
            var cur = h.SpellCursor;
            if (cur?.aCurrentTarget == res.Target && res.LockedSpell == null) res.LockedSpell = (h.Weapon as baseWand)?.CurrentSpell?.Name;
            foreach (var a in run.World.Actors)
            {
                if (a is baseSpell s && !res.Spells.Any(x => x.StartsWith(s.ObjectName + " "))) { res.Spells.Add($"{s.ObjectName} {s.GetType().Name} f={f}"); if (res.CastFrame < 0) res.CastFrame = f; }
                if (a != null && !a.bDeleteMe && known.Add(a)) res.Spawned.Add($"{a.GetType().Name} f={f} at {a.Location}");
            }
            each?.Invoke(run, f, res);
            if (k > 60 + after) stop = true;
        };
        for (int f = 41; f <= last && !stop && Hp2LevelFlow.PendingTravel(w0) == null; f++)
        {
            var input = new List<DeviceInput>();
            for (int i = 0; i <= player; i++) input.Add(i != player ? new DeviceInput() : new DeviceInput {
                Buttons = res.StartFrame >= 0 && f > res.StartFrame + 10 && f <= res.StartFrame + 60 ? DeviceButtons.AltFire : 0,
                Pressed = res.StartFrame >= 0 && f == res.StartFrame + 11 ? DeviceButtons.AltFire : 0 });
            host.Step(host.Tick, input);
            run0.Ticks = f;
            step(run0, f);
        }
        if (res.StartFrame < 0) throw new InvalidOperationException($"{map}: Harry never walked freely before {last}");
        return res;
    }

    /// <summary>Harry <paramref name="dist"/> from the target on the first of 16 directions with a clear line of sight (and a floor), facing it.</summary>
    internal static void PlaceFacing(World w, harry h, Actor t, float dist)
    {
        var c = t.Location + t.CentreOffset;
        foreach (var dd in new[] { dist, dist * 0.7f, dist * 1.4f, dist * 2f })
        for (int i = 0; i < 16; i++)
        {
            // A thin box (web, wall prop) is faced across its thin side first.
            int baseYaw = t.Rotation.Yaw + (t.CollideType == ECollideType.CT_Box && t.CollisionWidth < t.CollisionRadius ? 16384 : 0);
            int yaw = (baseYaw + i * 4096) & 0xffff;
            var p = c + new Rotator(0, yaw, 0).Vector() * dd;
            p.Z = t.Location.Z + 10f;
            var eye = p + new Vector(0f, 0f, 30f);
            if (!w.Level.FastTrace(c, eye)) continue;
            if (!w.Level.FastTrace(p, c) || w.Level.FastTrace(p - new Vector(0f, 0f, 400f), p)) continue;   // blocked, or no floor below
            w.Level.Trace(out var fl, out _, p - new Vector(0f, 0f, 400f), p, false);
            p.Z = fl.Z + h.CollisionHeight + 2f;
            H23WillowTests.Teleport(h, p.X, p.Y, p.Z, (c - p).Rotation().Yaw);
            if (UScript.VSize2D(h.Location - p) < 30f) return;
        }
        throw new InvalidOperationException("no place to stand facing " + t.ObjectName);
    }

    void Dump(Cast r)
    {
        _o.WriteLine($"target {r.Target.ObjectName} ({r.Target.GetType().Name}) start {r.StartFrame} cast {r.CastFrame} locked {r.LockedSpell} state {r.Target.GetStateName()} deleted {r.Target.bDeleteMe}");
        foreach (var s in r.Spells) _o.WriteLine("spell " + s);
        foreach (var s in r.Sounds.Take(30)) _o.WriteLine($"sound {s.f} {s.asset}");
        foreach (var s in r.Spawned.Take(30)) _o.WriteLine("spawned " + s);
        foreach (var kv in Unported.Calls().Take(60)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }

    /// <summary>L30: casting, Harry says the spell (AllDialog.PC_Hry_SpellCast_06a..c for Rictusempra) and the cast sound plays.</summary>
    [SkippableFact]
    public void L30HarrySaysTheSpell()
    {
        var r = CastAt("Ch1Rictusempra", Ch1Travel, new[] { typeof(spellRictusempra) }, w => w.FindActor("firecrabSmall0"), 2850, 250f, 60, offset: new Vector(0f, 250f, 40f), offsetYaw: 49152);
        Dump(r);
        Assert.Contains(r.Spells, s => s.Contains(" spellRictusempra "));
        Assert.Contains(r.Sounds, s => s.asset.Contains("PC_Hry_SpellCast_06", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(r.Sounds, s => s.asset.EndsWith("cast_Rictusempra", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>L37: Alohomora flies to a chest and opens it (turnover → beans), the chest ends open (no longer a target).</summary>
    [SkippableFact]
    public void L37AlohomoraOpensAChest()
    {
        var r = CastAt("Ch2Skurge", Ch2Travel, null, w => w.Actors.First(a => a is chestbronze && a.GetType() == typeof(chestbronze)), 3000, 150f);
        Dump(r);
        Assert.Equal("spellAlohomora", r.LockedSpell);
        Assert.Contains(r.Spells, s => s.Contains(" spellAlohomora "));
        var chest = (chestbronze)r.Target;
        Assert.True(chest.bOpened);
        Assert.Equal(ESpellType.SPELL_None, chest.eVulnerableToSpell);
        Assert.True(r.Spawned.Count(s => s.Contains("Bean") || s.Contains("Jellybean") || s.Contains("ChocolateFrog")) >= 1);
    }

    /// <summary>L37 (the other Alohomora props): a spawner box (cigar/jewel/music box) opens and goodies fly out.</summary>
    [SkippableFact]
    public void L37AlohomoraOpensASpawnerBox()
    {
        Cast r = null;
        foreach (var name in new[] { "CigarBoxSpawn0", "MusicBoxSpawn0", "JewelBoxSpawn1" })
        {
            // In front of the box (it throws its goodies forward), facing it.
            var w0 = Hp2LevelFlow.LoadWithTravel(TestData.RequireHP2(), H22FlowTests.Registry(TestData.RequireHP2()), "Ch2Skurge", Ch2Travel);
            var box = w0.FindActor(name);
            if (box == null) { _o.WriteLine("no " + name); continue; }
            var fwd = box.Rotation.Vector() * 110f;
            r = CastAt("Ch2Skurge", Ch2Travel, null, w => w.FindActor(name), 3000, 120f, offset: new Vector(fwd.X, fwd.Y, 30f), offsetYaw: (box.Rotation.Yaw + 32768) & 0xffff);
            Dump(r);
            if (r.LockedSpell != null) break;
        }
        Assert.NotNull(r);
        Dump(r);
        Assert.Equal("spellAlohomora", r.LockedSpell);
        Assert.True(r.Spawned.Count(s => s.Contains("bean", StringComparison.OrdinalIgnoreCase)) >= 1);
        // CigarBoxSpawn: Lives 2 — one used, closed again and Alohomora-vulnerable for the second opening.
        Assert.Equal(1, ((GenericSpawner)r.Target).Lives);
        Assert.Equal(ESpellType.SPELL_Alohomora, r.Target.eVulnerableToSpell);
    }

    /// <summary>L34: Flipendo tips a bronze cauldron over (turnover: 'tipover', beans), then it is no longer a target.</summary>
    [SkippableFact]
    public void L34FlipendoTipsACauldron()
    {
        var r = CastAt("Ch1Rictusempra", Ch1Travel, null, w => w.Actors.First(a => a is bronzecauldron), 2850, 150f);
        Dump(r);
        Assert.Equal("spellFlipendo", r.LockedSpell);
        Assert.True(((bronzecauldron)r.Target).IsInState("turnover"));
        Assert.Equal("tipped", r.Target.AnimSequence.Text, ignoreCase: true);
        Assert.True(r.Spawned.Count(s => s.Contains("Jellybean") || s.Contains("ChocolateFrog")) >= 1);
    }

    /// <summary>L41: Diffindo cuts a web in the Entrance Hall (spells as the cheat gives them).</summary>
    [SkippableFact]
    public void L41DiffindoCutsAWeb()
    {
        var r = CastAt("Entryhall_hub", EntryTravel, new[] { typeof(spellDiffindo), typeof(spellSpongify) }, w => w.Actors.First(a => a is DiffindoWeb1), 300, 150f);
        Dump(r);
        Assert.Equal("spellDiffindo", r.LockedSpell);
        Assert.True(r.Target.bDeleteMe, "the web is cut");
    }

    /// <summary>L39: Ch2Skurge's swing bar (ElevatorMover9, KeyRot yaw 32768 in 6 s) turns when Flipendo hits spellTrigger1.</summary>
    [SkippableFact]
    public void L39FlipendoTurnsTheSwingBar()
    {
        int yaw0 = -1, yawEnd = 0, yawMid = 0;
        string moverState = null;
        var r = H24TransitionTests.Leg("Ch2Skurge", Ch2Travel, 40, 3700, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            // A Flipendo spell touching the trigger (where Harry stands to hit it is a later Unity check; the camera in that
            // corridor does not pitch up to it from the floor below): spellTrigger.Touch → its Event SBDis1.
            [3000] = run =>
            {
                var t = run.World.FindActor("spellTrigger1");
                var h = (harry)run.Host.PawnOf(0);
                var s = h.Spawn(typeof(spellFlipendo), h, default, t.Location + new Vector(0f, 0f, 0f), new Rotator(0, 0, 0));
                t.Touch(s);
            },
        }, (run, f) =>
        {
            var m = run.World.FindActor("ElevatorMover9");
            if (f == 2999) yaw0 = m.Rotation.Yaw;
            if (f == 3180) yawMid = m.Rotation.Yaw;
            yawEnd = m.Rotation.Yaw;
            moverState = m.GetStateName().Text;
        });
        var em = r.World.FindActor("ElevatorMover9");
        _o.WriteLine($"ElevatorMover9 {em.GetType().Name} state {moverState} yaw {yaw0} -> {yawMid} (3 s) -> {yawEnd}; KeyNum {((Mover)em).KeyNum}");
        Assert.IsType<HP.Game.HP2.Engine.ElevatorMover>(em);
        Assert.InRange((yawMid - yaw0) & 0xffff, 8000, 24000);   // half-way after 3 of the 6 s
        Assert.Equal(32768, (yawEnd - yaw0) & 0xffff);
    }

    /// <summary>L40: a thrown gnome flying into a garden-wall hole (Despawner) is marked despawned and dies.</summary>
    [SkippableFact]
    public void L40ThrownGnomeIsSwallowedByTheHole()
    {
        GNOME g = null;
        bool despawned = false;
        string state = null;
        H24TransitionTests.Leg("Grounds_hub", GroundsTravel, 40, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1200] = run =>
            {
                var hole = run.World.FindActor("Despawner0");
                run.World.FindActor("DiffindoVines3")?.Destroy();   // the vines in front of this hole (cut with Diffindo in the story, golden hub_gnome)
                g = run.World.Actors.OfType<GNOME>().First(x => !x.bDeleteMe);
                g.GotoState("stateBeingThrown");
                // The hole opens toward -Y (the GnomeHome mesh stands in front of it at y 1271; the wall is solid from +Y).
                var from = hole.Location + new Vector(0f, -150f, 10f);
                var hitA = g.Trace(out var hl, out var hn, hole.Location, from, true); Console.WriteLine($"trace to hole: {hitA?.ObjectName} at {hl} n {hn}; gnome r {g.CollisionRadius} h {g.CollisionHeight}; homes {string.Join(";", run.World.Actors.Where(a => a is GnomeHome).Select(a => a.ObjectName + "@" + a.Location))}"); Console.WriteLine($"hole {hole.Location} collide {hole.bCollideActors} r {hole.CollisionRadius} h {hole.CollisionHeight} type {hole.CollideType}");
                g.SetLocation(from);
                g.SetPhysics(EPhysics.PHYS_Falling);
                g.Velocity = Normal(hole.Location - from) * 400f;
            },
        }, (run, f) =>
        {
            if (g == null) return;
            despawned |= g.bDespawned;
            if (f % 10 == 0 && f < 1300) Console.WriteLine($"f {f} gnome {g.Location} {g.GetStateName()} despawnable {g.bDespawnable} touching {string.Join(",", g.Touching.Where(t => t != null).Select(t => t.ObjectName))}");
            state = g.bDeleteMe ? "destroyed" : g.GetStateName().Text;
        });
        _o.WriteLine($"gnome {g?.ObjectName} at {g?.Location} despawned {despawned} state {state}");
        Assert.True(despawned);
        Assert.Contains(state, new[] { "stateDied", "destroyed" });
    }

    /// <summary>
    /// L38: Ch2Skurge's Peeves (BossRailMove0). Harry walks into CutScene11 (bump), the scene ends with BossPeevesTrigger →
    /// Harry's boss encounter (boss camera, locked on) and Peeves patrols his rail and throws ectoplasm; five Skurge hits
    /// (HandleSpellSkurge) beat him: PeevesBarsET2 → CutScene17 (his exit), the encounter ends.
    /// </summary>
    [SkippableFact]
    public void L38PeevesFightsAfterHisCutScene()
    {
        var states = new List<string>();
        int ectos = 0, hits = 0, encounterF = -1, endF = -1;
        bool bossCam = false, healthBar = false;
        string camAfter = null;
        BossRailMove p = null;
        var r = H24TransitionTests.Leg("Ch2Skurge", Ch2Travel, 40, 4800, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [3000] = run =>
            {
                var cs = run.World.FindActor("CutScene11");
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, cs.Location.X, cs.Location.Y, cs.Location.Z, h.Rotation.Yaw);
            },
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            p ??= run.World.Actors.OfType<BossRailMove>().First();
            var st = p.GetStateName().Text;
            if (states.Count == 0 || states[^1].Split(' ')[0] != st) states.Add($"{st} f={f}");
            ectos += run.World.Events.Count(e => e.Kind == SimEventKind.PlaySound && e.Source == p && e.Asset != null && e.Asset.Contains("peeves_throw"));
            if (h.BossTarget == p && encounterF < 0) encounterF = f;
            if (h.BossTarget == p && h.Cam.IsInState("StateBossCam")) bossCam = true;
            if (h.BossTarget == p && (h.myHUD as HPHud)?.managerEnemyHealth?.Enemy == p) healthBar = true;
            if (f == 3900) Console.WriteLine($"hud {h.myHUD?.GetType().Name} ehm {(h.myHUD as HPHud)?.managerEnemyHealth} managers {string.Join(",", run.World.Actors.OfType<EnemyHealthManager>().Select(m => m.GetStateName().Text))}");
            // Skurge hits once he patrols (every 3 s from 60 ticks into the encounter).
            if (encounterF > 0 && f > encounterF + 60 && (f - encounterF) % 180 == 0 && p.iNumHits < p.iNumHitsToBeat) { p.HandleSpellSkurge(null, p.Location); hits++; }
            if (endF < 0 && p.iNumHits >= p.iNumHitsToBeat && h.BossTarget == null) { endF = f; camAfter = h.Cam.GetStateName().Text; }
        });
        var cut17 = r.World.FindActor("CutScene17") as CutScene;
        _o.WriteLine($"encounter {encounterF} bossCam {bossCam} hits {hits} ectoplasm throws {ectos} end {endF} cam after {camAfter}; CutScene17 played {cut17?.bPlaying}");
        foreach (var s in states.Take(40)) _o.WriteLine("peeves " + s);
        foreach (var e in CutDiagnostics.Errors(r.World).Take(10)) _o.WriteLine("CutError " + e);
        Assert.True(encounterF > 0, "the boss encounter starts after the cut scene");
        Assert.True(bossCam, "boss camera");
        Assert.True(healthBar, "Peeves' health bar registered with the HUD");
        Assert.Contains(states, s => s.StartsWith("PatrolForHarry"));
        Assert.Contains(states, s => s.StartsWith("throwing"));
        Assert.True(ectos > 0, "Peeves throws ectoplasm");
        Assert.Equal(5, hits);
        Assert.True(endF > 0, "five Skurge hits beat him and end the encounter");
    }

    static Vector Normal(Vector v) => UScript.Normal(v);
}
