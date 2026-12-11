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
/// hp3content18 (H3.26): the three minigames that award the achievements' card sets — the pixie battles at the well
/// (HP3_GroundsHub: PixieGame PGame1–5, KWMiniGame), the Monster Book game (HP3_InsideHub: MonsterBook MB1–5) and
/// Buckbeak's tracks (HP3_COMC: HippoFlyGame's track menu).
/// </summary>
public class Hp3MiniGameTests
{
    readonly ITestOutputHelper _o;
    public Hp3MiniGameTests(ITestOutputHelper o) { _o = o; }

    static string Dump(Actor a) => a == null ? "null" : $"{a.ObjectName} {a.GetType().Name} at {a.Location} st {a.GetStateName()} hid {a.bHidden} coll {a.bCollideActors}/{a.bBlockPlayers} ingame {a.bInCurrentGameState}";

    /// <summary>Dev (HP_PROBE=1, DEV_STATE): the pixie battle's actors in HP3_GroundsHub.</summary>
    [SkippableFact]
    public void Pixie_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_GroundsHub", Environment.GetEnvironmentVariable("DEV_STATE") ?? "GSTATE060", from: Environment.GetEnvironmentVariable("DEV_FROM") ?? "HP3_InsideHub");
        _o.WriteLine($"state {r.w.Level.CurrentGameState}; hero {r.Where}; scenes {string.Join(",", r.Scenes)}");
        foreach (var ss in r.w.Actors.OfType<SmartStart>()) _o.WriteLine($"  smartstart {Dump(ss)} prev '{ss.PreviousLevelName}'");
        foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains("SmartStart"))) _o.WriteLine("  log " + l);
        _o.WriteLine($"  level id {r.w.LevelId}");
        foreach (var p in r.w.Actors.OfType<KWPawn>().Where(p => p is Ron || p is Hermione || p is harry)) _o.WriteLine("  " + Dump(p) + $" ctrl {p.Controller?.GetType().Name} {p.Controller?.GetStateName()}");
        foreach (var n in new[] { "CutSceneTrigger6", "CompanionSpellTrigger10", "RoundRobin1", "RoundRobin0", "Mover60", "KWBlockingVolume43", "PoxieManager1", "PoxieManager5", "HPSpawnThingy60", "WC_BrantheBloodthirsty0" })
            _o.WriteLine("  " + Dump(r.w.FindActor(n)));
        foreach (var g in r.w.Actors.OfType<PixieGame>()) _o.WriteLine($"  {Dump(g)} tag {g.Tag} target {g.TargetCount}");
        foreach (var m in r.w.Actors.OfType<Mover>().Where(m => m.Tag == "PixieBattleGateBlock")) _o.WriteLine($"  gate {Dump(m)} key {m.KeyNum}");
        var poxies = r.w.Actors.OfType<Poxie>().Where(p => p.Tag.Text.StartsWith("PBattle")).ToList();
        _o.WriteLine($"  poxies {poxies.Count}: " + string.Join(" ", poxies.GroupBy(p => p.Tag.Text).Select(g => $"{g.Key}×{g.Count()}")));
        var cst = (CompanionSpellTrigger)r.w.FindActor("CompanionSpellTrigger10");
        _o.WriteLine($"  cst active {cst.bInitiallyActive} vuln {cst.vulnerableToClass?.Name} labels '{cst.CompanionLabel[0]}' '{cst.CompanionLabel[1]}'");
        if (Environment.GetEnvironmentVariable("DEV_IMAGE") is string img)
        {
            var navs = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).ToList();
            float x0 = navs.Min(n => n.Location.X) - 1000, x1 = navs.Max(n => n.Location.X) + 1000, y0 = navs.Min(n => n.Location.Y) - 1000, y1 = navs.Max(n => n.Location.Y) + 1000;
            if (Environment.GetEnvironmentVariable("DEV_BOX") is string box) { var b = box.Split(',').Select(float.Parse).ToArray(); x0 = b[0]; y0 = b[1]; x1 = b[2]; y1 = b[3]; }
            float z0 = navs.Min(n => n.Location.Z) - 200, z1 = navs.Max(n => n.Location.Z) + 200;
            _o.WriteLine($"image bounds {x0} {y0} {x1} {y1} z {z0} {z1}");
            var marks = navs.Select(n => (n.Location, ((byte)255, (byte)255, (byte)255))).ToList();
            marks.Add((r.Hero.Location, (255, 0, 0)));
            marks.Add((r.w.FindActor("CutSceneTrigger6").Location, (255, 0, 255)));
            foreach (var t in r.w.Actors.OfType<HP.Game.HP3.Engine.Teleporter>()) marks.Add((t.Location, (0, 0, 0)));
            Hp3MapImage.Write(img, r.Hero, x0, y0, x1, y1, float.Parse(Environment.GetEnvironmentVariable("DEV_STEP") ?? "64"), float.Parse(Environment.GetEnvironmentVariable("DEV_TOP") ?? (z1 + 3000).ToString()), z0, z1, marks);
        }
        if (Environment.GetEnvironmentVariable("DEV_WALK") == "1")
        {
            var pit = r.w.FindActor("TelePit0");
            var pitNav = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).OrderBy(n => (n.Location - pit.Location).Size()).First();
            _o.WriteLine($"pit nav {Dump(pitNav)}");
            foreach (var nv in r.w.Actors.OfType<Pawn>().Where(p => p.GetType().Name == "Neville")) _o.WriteLine($"  nev {Dump(nv)} tag {nv.Tag} ctrl {nv.Controller?.GetStateName()}");
            var neville = r.w.Actors.OfType<Pawn>().FirstOrDefault(p => p.GetType().Name == "Neville" && p.bInCurrentGameState && p.Controller?.GetStateName() == "stateLeadingActor");
            _o.WriteLine($"neville {Dump(neville)}");
            if (neville != null)
            {
                var trace = new List<string>();
                r.AfterStep = () => { if (r.w.FrameCount % 120 == 0) trace.Add($"t{r.w.Level.TimeSeconds:0} hero {r.Hero.Location} nev {neville.Location} {neville.Controller?.GetStateName()}"); };
                try { Hp3InsideHubTests.FollowTrail(r, neville, 60 * 150, "follow Neville toward the telepit", () => (r.Hero.Location - pit.Location).Size2D() < 1500f || Hp3Game.PendingTravel(r.w) != null || neville.Controller?.GetStateName() != "stateLeadingActor"); }
                catch (Exception e) { _o.WriteLine("follow: " + e.Message); }
                r.AfterStep = null;
                foreach (var l in trace) _o.WriteLine(l);
                _o.WriteLine($"after neville: {r.Where}; scenes {string.Join(",", r.Scenes)} travel {Hp3Game.PendingTravel(r.w)}");
            }
            Hp3InsideHubTests.NavWalk(r, pitNav, 60 * 240, "walk to the pixie telepit", () => (r.Hero.Location - pitNav.Location).Size2D() < 60f);
            r.WalkUntil(60 * 20, "into the telepit", () => r.Hero.Location.X > 5000f, Hp3Autopilot.P(pit.Location.X, pit.Location.Y, 8f));
            r.Idle(120);
            _o.WriteLine($"after pit: {r.Where}");
            var cs6 = r.w.FindActor("CutSceneTrigger6");
            var nav = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).OrderBy(n => (n.Location - cs6.Location).Size()).First();
            _o.WriteLine($"goal nav {Dump(nav)}");
            var path = Hp3Game.PathToward(r.controller, nav);
            _o.WriteLine($"path {(path == null ? "none" : string.Join(" ", path.Select(n => n.ObjectName)))}");
            Hp3InsideHubTests.NavWalk(r, nav, 60 * 240, "walk to the pixie well", () => r.Played("4030PixieGameIntro"));
            r.WaitScenes();
            _o.WriteLine($"after intro: {r.Where}; cst active {cst.bInitiallyActive} st {cst.GetStateName()}");
            foreach (var p in r.w.Actors.OfType<KWPawn>().Where(p => p is Ron || p is Hermione || p is harry)) _o.WriteLine("  " + Dump(p));
            int battles = int.Parse(Environment.GetEnvironmentVariable("DEV_BATTLES") ?? "1");
            for (int b = 1; b <= battles; b++)
            {
                var log = new List<string>();
                StartBattle(r, cst, log);
                var game = r.w.Actors.OfType<PixieGame>().First(g => g.Tag == $"PGame{b}");
                _o.WriteLine($"battle {b}: game {game.GetStateName()} points {game.Points}; {r.Where}");
                FightPixies(r, $"PBattle{b}", 60 * 240, () => r.Played($"4050PixieGameExit_0{b}"), log, cst.Location, r.Hero.Location);
                foreach (var l in log) _o.WriteLine(l);
                _o.WriteLine($"battle {b} end: game {game.GetStateName()} points {game.Points}; {r.Where} hp {r.Hero?.Health}");
                foreach (var px in r.w.Actors.OfType<Poxie>().Where(p => p.Tag == $"PBattle{b}" && !p.bDeleteMe)) _o.WriteLine($"  left {Dump(px)} vuln {px.vulnerableToClass?.Name} phys {px.Physics}");
                var pm = r.w.Actors.OfType<PoxieManager>().First(m => m.TagOfCreatures == $"PBattle{b}");
                _o.WriteLine($"  manager {pm.GetStateName()} wave {pm.WaveCounter} this {pm.NumCreaturesThisWave} act {pm.bActivated}");
                r.WaitScenes();
                var card = r.w.FindActor(new[] { "WC_BrantheBloodthirsty0", "WC_Cyclops0", "WC_Goliath0", "WC_Morholt0", "WC_HengistofUpperBarnton0" }[b - 1]);
                _o.WriteLine($"card {Dump(card)}");
                Collect(r, card, "the card");
                foreach (var frog in r.w.Actors.Where(p => p != null && p.GetType().Name == "ChocolateFrog" && !p.bDeleteMe && !p.bHidden && (p.Location - cst.Location).Size2D() < 600f).ToList())
                    Collect(r, frog, "a chocolate frog");
                _o.WriteLine($"collected: cards {Hp3Game.Achievements(r.w)[5].count}/5 hp {r.Hero?.Health}; {r.Where}");
            }
        }
    }

    /// <summary>H3.29: one of the three heroes has fallen (stateHeroDying), or the game asks for the last savegame.</summary>
    internal static bool PartyDown(Run r) => Hp3Game.HasLoadRequest(r.w) || r.w.Actors.OfType<HPHeroPawn>().Any(p => !p.bDeleteMe && p.IsInState("stateHeroDying"));
    static string DownNames(Run r) => string.Join(",", r.w.Actors.OfType<HPHeroPawn>().Where(p => !p.bDeleteMe && p.IsInState("stateHeroDying")).Select(p => p.ObjectName.ToString())) + (Hp3Game.HasLoadRequest(r.w) ? " (load requested)" : "");

    /// <summary>Dev (HP_PROBE=1, DEV_PIXIE_LOAD=snapshot from DEV_PIXIE_SAVE): the pixie battle from the checkpoint, the
    /// companions traced while the battle is started.</summary>
    [SkippableFact]
    public void Pixie_BattleProbe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_GroundsHub", "GSTATE060", from: "HP3_InsideHub");
        Snapshot.Restore(r.w, System.IO.File.ReadAllBytes(Environment.GetEnvironmentVariable("DEV_PIXIE_LOAD")));
        r.controller = Hp3Game.GetHeroController(r.w);
        int b = int.Parse(Environment.GetEnvironmentVariable("DEV_PIXIE_AT") ?? "5");
        var cst = r.w.FindActor("CompanionSpellTrigger10");
        var game = r.w.Actors.OfType<PixieGame>().First(x => x.Tag == $"PGame{b}");
        _o.WriteLine($"restored: {r.Where}; well {cst.Location}");
        if (Environment.GetEnvironmentVariable("DEV_DUMP") == "1")
        {
            static Dictionary<string, string> All(object o)
            {
                var d = new Dictionary<string, string>();
                for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                    foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        var v = f.GetValue(o);
                        string sv = v is Actor av ? av.ObjectName.ToString() : v is Array arr ? "[" + string.Join(",", arr.Cast<object>().Take(12).Select(x => x is Actor xa ? xa.ObjectName.ToString() : x?.ToString())) + "]" : v?.ToString();
                        d[t.Name + "." + f.Name] = sv;
                    }
                return d;
            }
            var her = (Pawn)r.w.FindActor("Hermione1"); var ron = (Pawn)r.w.FindActor("Ron1");
            foreach (var (x, y, what) in new[] { ((object)her, (object)ron, "pawn"), (her.Controller, ron.Controller, "controller") })
            {
                var dx = All(x); var dy = All(y);
                foreach (var k in dx.Keys.Where(dy.ContainsKey).Where(k => dx[k] != dy[k]))
                    _o.WriteLine($"  {what} {k}: her {dx[k]} | ron {dy[k]}");
            }
        }
        r.AfterStep = () =>
        {
            if (r.w.FrameCount % 15 != 0) return;
            _o.WriteLine(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.00} hero {r.Hero?.Location} ") + string.Join(" ", r.w.Actors.OfType<KWPawn>().Where(p => (p is Ron || p is Hermione) && p.bInCurrentGameState && !p.bHidden)
                .Select(p => FormattableString.Invariant($"{p.ObjectName} {p.Location} d{(p.Location - r.Hero.Location).Size():0} {p.Controller?.GetStateName()} mt {(p.Controller as KWAIController)?.MoveTarget?.ObjectName} v{p.Velocity.Size2D():0}"))));
        };
        var log = new List<string>();
        var mode = Environment.GetEnvironmentVariable("DEV_MODE") ?? "";
        Func<int, Vector> approach = null;
        if (mode.StartsWith("ang"))
        {
            float a0 = float.Parse(mode.Substring(3));
            approach = tries => cst.Location + new Vector(MathF.Cos((a0 + 25f * tries) * MathF.PI / 180f), MathF.Sin((a0 + 25f * tries) * MathF.PI / 180f), 0f) * 300f;
        }
        StartBattle(r, cst, log, approach: approach);
        r.AfterStep = null;
        foreach (var l in log) _o.WriteLine(l);
        _o.WriteLine($"battle {b}: {game.GetStateName()} points {game.Points}");
    }

    /// <summary>The three heroes cast together at the well (CompanionSpellTrigger10: the lead char's cast with Ron's and
    /// Hermione's within 1.5 s) → PixieBattleRoundRobin → the next battle's dispatcher.</summary>
    internal static void StartBattle(Run r, Actor cst, List<string> log, Func<bool> started = null, Func<int, Vector> approach = null)
    {
        started ??= () => r.w.Actors.OfType<PixieGame>().Any(g => g.IsInState("PlayingMiniGame"));
        // The casts must reach the trigger: from the well's north-east the well's frame stops them. The hero casts from
        // the west (300 UU off); a try that does not start the battle is cast again from a little further round.
        for (int tries = 0; tries < 6 && !started(); tries++)
        {
            if (approach != null) { var p = approach(tries); r.WalkUntil(60 * 20, "walk up to the trigger", () => (r.Hero.Location - p).Size2D() < 40f, Hp3Autopilot.P(p.X, p.Y, 30f)); }
            else
            {
                float ang = MathF.PI * (150f + 20f * tries) / 180f;
                var dir = new Vector(MathF.Cos(ang), MathF.Sin(ang), 0f);
                var stand = cst.Location + dir * 300f;
                // A step back out first (the companions follow and line up behind), then up to the stand.
                var back = cst.Location + dir * 600f;
                r.WalkUntil(60 * 20, "step back from the well", () => (r.Hero.Location - back).Size2D() < 40f, Hp3Autopilot.P(back.X, back.Y, 30f));
                r.WalkUntil(60 * 20, "walk up to the well", () => (r.Hero.Location - stand).Size2D() < 40f, Hp3Autopilot.P(stand.X, stand.Y, 30f));
            }
            // wait for both companions to trail the hero again (a pixie fight or a bump idle leaves them busy)
            r.Idle(60 * 6, () => r.w.Actors.OfType<KWPawn>().Where(p => (p is Ron || p is Hermione) && p.bInCurrentGameState && !p.bHidden && p.IsTrailingChar())
                .All(p => p.Controller?.GetStateName() == "stateTrailLeadChar" && (p.Location - r.Hero.Location).Size2D() > 60f));
            r.Idle(90);
            var locked = Hp3LibraryTests.LockOn(r, cst);
            log.Add($"t{r.w.Level.TimeSeconds:0.0} well locked {locked?.ObjectName} (try {tries + 1})");
            Hp3InsideHubTests.HoldAim(r, cst, 100);
            r.Step(null);
            r.Idle(60 * 4, started);
            if (cst is CompanionSpellTrigger t)
                log.Add($"   trigger: main {t.MainPlayerActivateTime:0.0} comp {t.CompanionActivateTime[0]:0.0}/{t.CompanionActivateTime[1]:0.0} active {t.bInitiallyActive} st {t.GetStateName()}; "
                    + string.Join(" ", r.w.Actors.OfType<KWPawn>().Where(p => (p is Ron || p is Hermione) && p.bInCurrentGameState && !p.bHidden).Select(p => $"{p.ObjectName} {(p.Location - r.Hero.Location).Size():0} {p.Controller?.GetStateName()}")));
        }
    }

    /// <summary>The test player's footwork while fighting: back toward <paramref name="stand"/> when more than 48 UU off
    /// it, else a sway left and right (turning every 0.75 s) — the pixies' pebbles are thrown at where the hero is.
    /// H3.29: the sway's side, clock and period are the run's (<see cref="Run.SwayDir"/>), no longer statics.</summary>
    static void Footwork(Run r, Vector stand, ref DeviceInput input)
    {
        var c = r.controller;
        var off = stand - r.Hero.Location; off.Z = 0f;
        var yaw = c.rCameraRot().Yaw;
        var fwd = new Rotator(0, yaw, 0).Vector(); var right = new Rotator(0, yaw + 16384, 0).Vector();
        if (++r.SwayClock >= r.SwayPeriod) { r.SwayDir = -r.SwayDir; r.SwayClock = 0; }
        if (off.Size() > 48f)
        {
            var d = off * (1f / off.Size());
            input.aForward = Math.Clamp(d.X * fwd.X + d.Y * fwd.Y, -1f, 1f);
            input.aStrafe = Math.Clamp(d.X * right.X + d.Y * right.Y, -1f, 1f);
        }
        else input.aStrafe = r.SwayDir;
    }

    static void Hold(Run r, Actor target, Vector stand, int ticks, Func<bool> until)
    {
        for (int i = 0; i < ticks && !until(); i++)
        {
            var input = default(DeviceInput);
            if (r.Hero != null && KWCutScene.Playing(r.w) == null) Footwork(r, stand, ref input);
            r.Step(new[] { input });
        }
    }

    /// <summary>A cast by input while keeping the footwork: the camera turned at <paramref name="target"/>, fire held from
    /// the 10th tick, released once the cursor has held it 8 ticks. Returns the locked target (null: none within 5 s).</summary>
    static Actor AimHold(Run r, Actor target, Vector stand)
    {
        var c = r.controller;
        int held = 0;
        for (int i = 0; i < 300 && held < 8 && !target.bDeleteMe && r.Hero != null; i++)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - c.vCameraStart()).Rotation();
            var input = new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 2000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 2000f, -1f, 1f),
                Buttons = i >= 10 ? DeviceButtons.Fire : DeviceButtons.None,
            };
            Footwork(r, stand, ref input);
            r.Step(new[] { input });
            held = (c.Cursor as SpellCursor)?.aCurrentTarget == target ? held + 1 : 0;
        }
        var rel = default(DeviceInput);
        if (r.Hero != null) Footwork(r, stand, ref rel);
        r.Step(new[] { rel });   // release: the cast
        return held >= 8 ? target : null;
    }

    /// <summary>Walks onto a pickup by input until it is taken (deleted, hidden or no longer colliding).</summary>
    internal static void Collect(Run r, Actor item, string what, int ticks = 60 * 10)
    {
        bool Taken() => item.bDeleteMe || item.bHidden || !item.bCollideActors;
        var ap = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(item.Location.X, item.Location.Y, 4f) });
        for (int k = 0; k < ticks && !Taken(); k++)
        {
            var input = default(DeviceInput);
            if (KWCutScene.Playing(r.w) == null) ap.Think(r.controller, ref input);
            r.Step(new[] { input });
        }
        r.o.WriteLine($"collect {what}: taken {Taken()} {r.Where}");
    }

    static bool Alive(Poxie p) => !p.bDeleteMe && !p.bHidden && !p.IsInState("stateFallingToDeath") && !p.IsInState("StateIdle");

    /// <summary>Fights the pixies of <paramref name="tag"/> by input as a player would: strafing left and right round
    /// <paramref name="stand"/> (the pixies throw their pebbles at where the hero stands), the camera on the nearest
    /// pixie that can be hit, fire held until the cursor holds it, released (Rictusempra); until <paramref name="until"/>.
    /// When the same pixie survives three casts the hero moves a sixth of the way round the well.</summary>
    internal static void FightPixies(Run r, Name tag, int ticks, Func<bool> until, List<string> log, Vector well, Vector stand)
    {
        Actor last = null;
        int same = 0;
        long end = r.w.FrameCount + ticks;
        while (r.w.FrameCount < end && !until())
        {
            var hero = r.Hero;
            if (hero == null || KWCutScene.Playing(r.w) != null) { r.Step(null); continue; }
            if (same >= 3)
            {
                float ang = MathF.Atan2(stand.Y - well.Y, stand.X - well.X) + MathF.PI / 3f;
                float rad = (stand - well).Size2D();
                stand = new Vector(well.X + rad * MathF.Cos(ang), well.Y + rad * MathF.Sin(ang), hero.Location.Z);
                var ap = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(stand.X, stand.Y, 30f) });
                for (int k = 0; k < 60 * 3 && r.Hero != null && !until() && (r.Hero.Location - stand).Size2D() > 30f; k++)   // H3.29: the hero may fall on the way
                {
                    var input = default(DeviceInput);
                    ap.Think(r.controller, ref input);
                    r.Step(new[] { input });
                }
                log.Add(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.0} moved round the well to {r.Hero?.Location}"));
                same = 0;
            }
            var next = r.w.Actors.OfType<Poxie>().Where(b => b.Tag == tag && Alive(b) && b.vulnerableToClass != null && b.bCollideActors)
                .OrderBy(b => (b.Location - hero.Location).Size()).FirstOrDefault();
            if (next == null) { Hold(r, null, stand, 20, until); continue; }
            var locked = AimHold(r, next, stand);
            Hold(r, null, stand, 30, () => until() || next.bDeleteMe || next.IsInState("stateFallingToDeath"));
            same = locked == last && locked != null && !next.IsInState("stateFallingToDeath") ? same + 1 : 0;
            last = locked;
            log.Add(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.0} cast at {next.ObjectName} ({next.GetStateName()} {(next.Location - hero.Location).Size():0}) locked {locked?.ObjectName} hp {(hero as Pawn)?.Health} left {r.w.Actors.OfType<Poxie>().Count(b => b.Tag == tag && Alive(b))}"));
        }
    }

    internal static readonly string[] TrackTags = { "CoMC_PathManager", "Track2", "Track3", "Track4", "Track5" };

    /// <summary>The test pilot for the tracks: a little below each ring's centre (Buckbeak's glide sinks slowly — about
    /// 60 UU/s — so a ring lower than the last one is missed from above), the turn and flap of the tutorial pilot, free
    /// itself from obstacles. A track lost is flown again with the next way of flying (as a player varies).</summary>
    internal static Hp3ComcTests.Pilot TrackPilot(int attempt, int track = 0)
    {
        if (track == 4)
        {
            // The last track (59 rings, 56 to pass) is flown held back (the slow speed: more time for each turn and drop).
            var slow = new (float lead, float dz, float axis, int slow)[] { (0.25f, -180f, 0.2f, 1), (0.25f, -120f, 0.2f, 2), (0.35f, -180f, 0.2f, 1), (0.25f, -180f, 0.4f, 2) };
            var s = slow[attempt % slow.Length];
            return new Hp3ComcTests.Pilot { Lead = s.lead, RingDZ = s.dz, Axis = s.axis, Unstick = true, Slow = s.slow };
        }
        var ways = new (float lead, float dz, float axis)[]
        {
            (0.3f, -120f, 0.3f), (0.15f, -120f, 0.3f), (0.3f, -90f, 0.3f), (0.3f, -150f, 0.3f), (0.2f, -120f, 0.3f), (0.25f, -100f, 0.3f),
            (0.3f, -120f, 0.2f), (0.3f, -120f, 0.4f), (0.4f, -140f, 0.3f), (0.2f, -80f, 0.25f), (0.35f, -110f, 0.35f), (0.25f, -160f, 0.3f),
        };
        var w = ways[attempt % ways.Length];
        return new Hp3ComcTests.Pilot { Lead = w.lead, RingDZ = w.dz, Axis = w.axis, Unstick = true };
    }

    /// <summary>
    /// H3.26: Buckbeak's tracks by input — HP3_COMC at GState060 (the grounds' COMC gate after the lesson): HippoFlyGame's
    /// Menu opens the track menu (HPPageHippoFlyMenu: track 1 open); each round the player clicks the last open track and
    /// Play (PlayTrack → the intro scene → the countdown → PlayingMiniGame), flies its rings by input to the finish; a won
    /// track opens the next one and its CardWinEvent plays the card scene (COMCWin_WizCard2…5: Harry picks the spawned card
    /// up — tracks 1 and 2 both give WizCard2 (CardWinEvent[0] = [1] in the map), so the set's first card,
    /// WC_JoscelindWadcock, is the lesson's (4076COMCExit, Hp3ComcTests)); a lost track (COMCLose_AllTracks) is flown
    /// again. Until all five are passed: WC_GwenogJones … WC_BowmanWright owned; then QUIT → the exit page's Yes →
    /// Takeittothehub (the travel back to the grounds).
    /// </summary>
    [SkippableFact]
    public void Hippo_ByInput_AllFiveTracks() => PlayHippoWhole();

    /// <summary>The test's play; returns the world at its end (H3.28: <see cref="Hp3LongRouteTests"/>).</summary>
    internal World PlayHippoWhole()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_COMC", "GSTATE060", from: "HP3_GroundsHub");
        var g = r.w.Actors.OfType<HippoFlyGame>().First(x => x.Tag == "HippoFlyGame");
        r.Idle(60 * 30, () => Hp3Game.HippoMenu(r.w) != null);
        Assert.Same(g, Hp3Game.HippoMenu(r.w));
        var rows0 = Hp3Game.HippoMenuTracks(r.w);
        Assert.True(rows0[0].unlocked);
        Assert.All(rows0.Skip(1), x => Assert.False(x.unlocked));
        var tries = new int[5];
        for (int round = 0; round < 20 && !Hp3Game.HippoMenuTracks(r.w)[4].passed; round++)
        {
            r.Idle(60 * 60, () => Hp3Game.HippoMenu(r.w) != null);
            Assert.NotNull(Hp3Game.HippoMenu(r.w));
            var rows = Hp3Game.HippoMenuTracks(r.w);
            if (rows[4].passed) break;
            int t = Enumerable.Range(0, 5).Last(i => rows[i].unlocked);
            Assert.True(Hp3Game.HippoMenuSelect(r.w, t));
            Assert.False(Hp3Game.HippoMenuSelect(r.w, Math.Min(4, t + 1)) && t < 4, "a locked track cannot be chosen");
            Assert.True(Hp3Game.HippoMenuSelect(r.w, t));
            Assert.True(Hp3Game.HippoMenuPlay(r.w));
            Assert.Null(Hp3Game.HippoMenu(r.w));
            r.Idle(60 * 60, () => g.IsInState("PlayingMiniGame"));
            r.WaitScenes();
            var log = new List<string>();
            var pilot = TrackPilot(tries[t]++, t);
            Hp3ComcTests.Fly(r, pilot, 60 * 300, () => g.GetStateName() != "PlayingMiniGame", log, TrackTags[t], g);
            _o.WriteLine($"round {round}: track {t} (try {tries[t]}, lead {pilot.Lead} dz {pilot.RingDZ}) score {g.CurGame.Score} of {g.PassScore[t]} won {g.PlayerWon}");
            foreach (var l in log.Where(l => l.Contains("stuck"))) _o.WriteLine("  " + l);
            r.WaitScenes(120f);
        }
        r.Idle(60 * 60, () => Hp3Game.HippoMenu(r.w) != null);
        var done = Hp3Game.HippoMenuTracks(r.w);
        _o.WriteLine("tracks: " + string.Join(" ", done.Select(x => $"{x.high}{(x.passed ? "+" : "")}")) + $"; scenes {string.Join(",", r.Scenes)}");
        Assert.All(done, x => Assert.True(x.passed));
        var wcm = Hp3Game.WizardCardManagerOf(r.w);
        foreach (var c in new[] { typeof(WC_GwenogJones), typeof(WC_CyprianYoudle), typeof(WC_RoderickPlumpton), typeof(WC_BowmanWright) })
            Assert.True(wcm.HasWizardCardBeenFound(c), c.Name);
        Assert.True(Hp3Game.HippoMenuQuit(r.w));
        r.Idle(60 * 30, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"quit: travel {Hp3Game.PendingTravel(r.w)}");
        Assert.StartsWith("HP3_GroundsHub", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
        return r.w;
    }

    /// <summary>
    /// H3.26: the pixie battles by input — HP3_GroundsHub at GState060 entered from the Inside Hub (the SmartStart at the
    /// castle door), walked by input to the pixie meadow's telepit (TelePit0 → the "topixie" shortcut), into
    /// 4030PixieGameIntro; then five times: the three heroes cast together at the well (CompanionSpellTrigger10 →
    /// PixieBattleRoundRobin → PBattleNDispatch: PixieGameN-1 and its PoxieManager), the pixies hit with Rictusempra by input
    /// (every kill a point of the KWMiniGame down) to 0 → EndMiniGame: 4050PixieGameExit_0N, WinCardN (the card's
    /// HPSpawnThingy teleports it to the well) and HealthN (chocolate frogs); the card and the frogs picked up. All five
    /// cards owned (WC_BrantheBloodthirsty … WC_HengistofUpperBarnton): the achievements' Pixie set done.
    /// </summary>
    [SkippableFact]
    public void Pixie_ByInput_AllFiveBattles() => PlayPixieWhole();

    /// <summary>The test's play; returns the world at its end (H3.28: <see cref="Hp3LongRouteTests"/>).</summary>
    internal World PlayPixieWhole()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_GroundsHub", "GSTATE060", from: "HP3_InsideHub");
        Assert.Contains(CutLog.Lines(r.w), l => l.Contains("Found SmartStart from:HP3_InsideHub"));
        var pit = r.w.FindActor("TelePit0");
        var navs = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).ToList();
        var pitNav = navs.OrderBy(n => (n.Location - pit.Location).Size()).First();
        Hp3InsideHubTests.NavWalk(r, pitNav, 60 * 240, "walk to the pixie telepit", () => (r.Hero.Location - pitNav.Location).Size2D() < 60f);
        r.WalkUntil(60 * 20, "into the telepit", () => r.Hero.Location.X > 5000f, Hp3Autopilot.P(pit.Location.X, pit.Location.Y, 8f));
        var cs6 = r.w.FindActor("CutSceneTrigger6");
        var nav = navs.OrderBy(n => (n.Location - cs6.Location).Size()).First();
        Hp3InsideHubTests.NavWalk(r, nav, 60 * 120, "walk to the pixie well", () => r.Played("4030PixieGameIntro"));
        r.WaitScenes();
        var cst = r.w.FindActor("CompanionSpellTrigger10");
        string[] cards = { "WC_BrantheBloodthirsty0", "WC_Cyclops0", "WC_Goliath0", "WC_Morholt0", "WC_HengistofUpperBarnton0" };
        for (int b = 1; b <= 5; b++)
        {
            var log = new List<string>();
            var game = r.w.Actors.OfType<PixieGame>().First(x => x.Tag == $"PGame{b}");
            // The exit scenes end with "savegame 0": a hero who falls in the next battle is put back there
            // (HPHeroPawn's stateHeroDying → HPHeroController.LoadLastSavegame) — the test restores that checkpoint (a world
            // snapshot taken at the same point) and the player fights again, swaying to another beat.
            var checkpoint = Snapshot.Save(r.w);
            if (Environment.GetEnvironmentVariable("DEV_PIXIE_SAVE") is { Length: > 0 } save && b == int.Parse(Environment.GetEnvironmentVariable("DEV_PIXIE_AT") ?? "5"))
            { System.IO.File.WriteAllBytes(save, checkpoint); _o.WriteLine($"saved the checkpoint before battle {b} to {save}"); return r.w; }   // dev
            for (int attempt = 0; ; attempt++)
            {
                r.SwayPeriod = new[] { 45, 25, 35, 55 }[attempt % 4];
                StartBattle(r, cst, log);
                Assert.True(game.IsInState("PlayingMiniGame"), $"battle {b} starts: {string.Join(" | ", log)}");
                // hp3content20: a pixie or two may already be down when the test sees the game start (the companions'
                // casts at the well reach the first pixies out; seen in battle 4 since H3.27's vendor students shifted the
                // random sequence on the way to the meadow)
                _o.WriteLine($"battle {b} starts: points {game.Points}/{game.TargetCount}");
                Assert.InRange(game.Points, 1, game.TargetCount);
                FightPixies(r, $"PBattle{b}", 60 * 300, () => r.Played($"4050PixieGameExit_0{b}") || r.Hero == null || r.Hero.Health <= 0 || PartyDown(r), log, cst.Location, r.Hero.Location);
                _o.WriteLine($"battle {b} (attempt {attempt + 1}, sway {r.SwayPeriod}): points {game.Points} hp {r.Hero?.Health}; {log.Count} casts; down: {DownNames(r)}");
                // H3.29: a companion's fall counts as the hero's (HPHeroPawn.stateHeroDying → LoadLastSavegame for any of
                // the three: the game goes back to the last save). Since H3.27 Hermione faints in battle 4; the old test
                // went on with her lying at the well, so battle 5 could never start (she cannot cast).
                if (r.Played($"4050PixieGameExit_0{b}") && !PartyDown(r)) { r.WaitScenes(); if (!PartyDown(r)) break; }
                if (attempt >= 3) break;
                r.Idle(60 * 3);
                _o.WriteLine($"  {DownNames(r)} fell: back to the checkpoint (load request {Hp3Game.HasLoadRequest(r.w)})");
                Snapshot.Restore(r.w, checkpoint);
                r.Scenes.RemoveAll(sc => sc == $"4050PixieGameExit_0{b}".ToUpperInvariant());
                if (Hp3Game.HasLoadRequest(r.w)) Hp3Game.AcknowledgeLoadRequest(r.w);
                log.Clear();
                // the restore makes the actors anew: the test's handles are looked up again
                r.controller = Hp3Game.GetHeroController(r.w);
                cst = r.w.FindActor("CompanionSpellTrigger10");
                game = r.w.Actors.OfType<PixieGame>().First(x => x.Tag == $"PGame{b}");
                _o.WriteLine($"  restored: {r.Where} hp {r.Hero?.Health} st {r.Hero?.GetStateName()} ctrl {r.controller.GetStateName()} pawn {r.controller.Pawn?.ObjectName} same {ReferenceEquals(r.controller, Hp3Game.GetHeroController(r.w))}");
                r.Idle(30);
                _o.WriteLine($"  after a step: {r.Where} hp {r.Hero?.Health} st {r.Hero?.GetStateName()} ctrl {r.controller.GetStateName()}");
            }
            Assert.True(r.Played($"4050PixieGameExit_0{b}"), $"battle {b} won: {string.Join(" | ", log.TakeLast(6))}");
            Assert.False(PartyDown(r), $"battle {b}: nobody down at its end ({DownNames(r)})");
            Assert.Equal(0, game.Points);
            r.WaitScenes();
            var card = r.w.FindActor(cards[b - 1]);
            if (card == null || card.bDeleteMe) _o.WriteLine($"  the card {cards[b - 1]} already taken (the hero stood where WinCard{b} brought it)");   // hp3content20
            else
            {
                Assert.True((card.Location - cst.Location).Size2D() < 400f, $"WinCard{b} brings the card to the well: {card.Location}");
                Collect(r, card, "the card");
            }
            foreach (var frog in r.w.Actors.Where(p => p != null && p.GetType().Name == "ChocolateFrog" && !p.bDeleteMe && !p.bHidden && (p.Location - cst.Location).Size2D() < 600f).ToList())
                Collect(r, frog, "a chocolate frog");
            _o.WriteLine($"  cards {Hp3Game.Achievements(r.w)[5].count}/5 hp {r.Hero?.Health}");
            Assert.Equal(b, Hp3Game.Achievements(r.w)[5].count);
        }
        Assert.True(Hp3Game.Achievements(r.w)[5].done, "the Pixie card set");
        return r.w;
    }

    /// <summary>
    /// H3.26: the Monster Book game by input — HP3_InsideHub at GState070 entered from the grounds (the SmartStart at the
    /// courtyard door, 7200TaskedCharms), walked by input to the Charms classroom: 7220MBOMMGIntro; then five times: the
    /// three heroes cast together at the cauldron (CompanionSpellTrigger3 "TriggerMBOM" → MBRobin → MBDisN: the gates down,
    /// MonsterBook MBN wakes, the companions fight with Harry), the attacking pages hit with Rictusempra by input until the
    /// book's health is gone (EventToSendOnDefeat MBDefeatDisN: 7240MBOMwin_0NExit, the gates up, the card thrown out of the
    /// cauldron by MBWCN — the fifth one in 7240MBOMWin_05Exit — and chocolate frogs); the card picked up. All five cards
    /// owned (WC_Babayaga … WC_CordeliaMisericordia): the achievements' Monster Book set done.
    /// </summary>
    [SkippableFact]
    public void Mbom_ByInput_AllFiveBooks() => PlayMbomWhole();

    /// <summary>The test's play; returns the world at its end (H3.28: <see cref="Hp3LongRouteTests"/>).</summary>
    internal World PlayMbomWhole()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", "GSTATE070", from: "HP3_GroundsHub");
        Assert.Contains(CutLog.Lines(r.w), l => l.Contains("Found SmartStart from:HP3_GroundsHub"));
        var cs = r.w.FindActor("CutSceneTrigger6");
        var nav = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).OrderBy(n => (n.Location - cs.Location).Size()).First();
        Hp3InsideHubTests.NavWalk(r, nav, 60 * 240, "walk to the Monster Book classroom", () => r.Played("7220MBOMMGIntro") || (r.Hero.Location - nav.Location).Size2D() < 40f);
        if (!r.Played("7220MBOMMGIntro")) r.WalkUntil(60 * 20, "into the classroom", () => r.Played("7220MBOMMGIntro"), Hp3Autopilot.P(cs.Location.X, cs.Location.Y, 8f));
        r.WaitScenes();
        var cst = r.w.FindActor("CompanionSpellTrigger3");
        var standAt = r.Hero.Location;
        string[] cards = { "WC_Babayaga0", "WC_MalodoraGrymm0", "WC_LeticiaSomnolens0", "WC_OldMotherHubbard0", "WC_CordeliaMisericordia0" };
        for (int b = 1; b <= 5; b++)
        {
            var log = new List<string>();
            var book = r.w.Actors.OfType<MonsterBook>().First(m => m.Tag == $"MB{b}");
            StartBattle(r, cst, log, () => !book.IsInState("stateNotFighting") && !book.IsInState("stateWaitToStart"), _ => standAt);
            Assert.False(book.IsInState("stateNotFighting"), $"book {b} wakes: {string.Join(" | ", log)}");
            FightBook(r, book, 60 * 300, log);
            _o.WriteLine($"book {b}: health {book.Health} hp {r.Hero?.Health}; {log.Count} lines");
            Assert.Equal(0, book.Health);
            r.Idle(60 * 3, () => r.Scenes.Any(s => s.StartsWith("7240MBOMWIN_0" + b, StringComparison.OrdinalIgnoreCase)));
            r.WaitScenes();
            Assert.Contains(r.Scenes, s => s.StartsWith("7240MBOMWIN_0" + b, StringComparison.OrdinalIgnoreCase));
            var card = r.w.FindActor(cards[b - 1]);
            _o.WriteLine($"  card {(card == null ? "gone" : Dump(card))}");
            if (card != null && !card.bDeleteMe)   // the fifth is thrown in 7240MBOMWin_05Exit, where Harry walks onto it
            {
                r.Idle(60 * 2, () => card.Physics != EPhysics.PHYS_Falling);
                Collect(r, card, "the card");
            }
            foreach (var frog in r.w.Actors.Where(p => p != null && p.GetType().Name == "ChocolateFrog" && !p.bDeleteMe && !p.bHidden && (p.Location - cst.Location).Size2D() < 700f).ToList())
                Collect(r, frog, "a chocolate frog");
            _o.WriteLine($"  cards {Hp3Game.Achievements(r.w)[3].count}/5 hp {r.Hero?.Health}");
            Assert.Equal(b, Hp3Game.Achievements(r.w)[3].count);
        }
        Assert.True(Hp3Game.Achievements(r.w)[3].done, "the Monster Book card set");
        return r.w;
    }

    /// <summary>Dev (HP_PROBE=1): as <see cref="Hippo_ByInput_AllFiveTracks"/> to the menu before track DEV_TRACK (4), then
    /// every way of flying of a grid from that checkpoint (a snapshot): the score of each (for <see cref="TrackPilot"/>).</summary>
    [SkippableFact]
    public void Hippo_Search()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        int target = int.Parse(Environment.GetEnvironmentVariable("DEV_TRACK") ?? "4");
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_COMC", "GSTATE060", from: "HP3_GroundsHub");
        HippoFlyGame G() => r.w.Actors.OfType<HippoFlyGame>().First(x => x.Tag == "HippoFlyGame");
        r.Idle(60 * 30, () => Hp3Game.HippoMenu(r.w) != null);
        var tries = new int[5];
        while (true)
        {
            r.Idle(60 * 60, () => Hp3Game.HippoMenu(r.w) != null);
            var rows = Hp3Game.HippoMenuTracks(r.w);
            int t = Enumerable.Range(0, 5).Last(i => rows[i].unlocked);
            if (t >= target) break;
            Hp3Game.HippoMenuSelect(r.w, t); Hp3Game.HippoMenuPlay(r.w);
            r.Idle(60 * 60, () => G().IsInState("PlayingMiniGame"));
            r.WaitScenes();
            var pilot = TrackPilot(tries[t]++, t);
            Hp3ComcTests.Fly(r, pilot, 60 * 300, () => G().GetStateName() != "PlayingMiniGame", new List<string>(), TrackTags[t], G());
            _o.WriteLine($"track {t}: {G().CurGame.Score} won {G().PlayerWon}");
            r.WaitScenes(120f);
        }
        var snap = Snapshot.Save(r.w);
        var results = new List<(int score, string way)>();
        foreach (var slow in new[] { 1, 2 })
        foreach (var lead in new[] { 0.15f, 0.25f, 0.35f })
            foreach (var dz in new[] { -120f, -180f })
                foreach (var axis in new[] { 0.2f, 0.4f })
                {
                    Snapshot.Restore(r.w, snap);
                    r.controller = Hp3Game.GetHeroController(r.w);
                    Hp3Game.HippoMenuSelect(r.w, target); Hp3Game.HippoMenuPlay(r.w);
                    r.Idle(60 * 60, () => G().IsInState("PlayingMiniGame"));
                    r.WaitScenes();
                    var pilot = new Hp3ComcTests.Pilot { Lead = lead, RingDZ = dz, Axis = axis, Unstick = true, Slow = slow };
                    Hp3ComcTests.Fly(r, pilot, 60 * 300, () => G().GetStateName() != "PlayingMiniGame", new List<string>(), TrackTags[target], G());
                    string way = FormattableString.Invariant($"({lead}f, {dz}f, {axis}f, slow {slow})");
                    results.Add((G().CurGame.Score, way));
                    _o.WriteLine($"way {way}: {G().CurGame.Score} of {G().PassScore[target]}");
                }
        foreach (var x in results.OrderByDescending(x => x.score).Take(10)) _o.WriteLine($"best {x.score} {x.way}");
    }

    /// <summary>Dev (HP_PROBE=1): HP3_COMC at GState060 — the track menu, then DEV_TRACKS tracks flown.</summary>
    [SkippableFact]
    public void Hippo_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_COMC", Environment.GetEnvironmentVariable("DEV_STATE") ?? "GSTATE060", from: "HP3_GroundsHub");
        var g = r.w.Actors.OfType<HippoFlyGame>().First(x => x.Tag == "HippoFlyGame");
        _o.WriteLine($"start: {r.Where}; scenes {string.Join(",", r.Scenes)}; game {Dump(g)} menu {Hp3Game.HippoMenu(r.w)?.ObjectName}");
        if (Environment.GetEnvironmentVariable("DEV_NEAR") is string near)
        {
            var c = near.Split(',').Select(float.Parse).ToArray();
            var at = new Vector(c[0], c[1], c[2]);
            foreach (var a in r.w.Actors.Where(a => a != null && !a.bDeleteMe && (a.Location - at).Size() < c[3] && (a.bCollideActors || a.bBlockActors || a is Volume)).OrderBy(a => (a.Location - at).Size()))
                _o.WriteLine($"  near {Dump(a)} blk {a.bBlockActors}/{a.bBlockPlayers} r {a.CollisionRadius} h {a.CollisionHeight} mesh {(a as Actor)?.StaticMesh}");
            r.w.SingleLineCheck(out var hit, null, at + new Vector(400, 0, 0), at - new Vector(400, 0, 0), HP.Sim.Collision.TraceFlags.AllBlocking, new Vector(40, 40, 40));
            _o.WriteLine($"  trace x: {hit.Time} {hit.Actor?.ObjectName} at {hit.Location}");
            r.w.SingleLineCheck(out hit, null, at + new Vector(0, 400, 0), at - new Vector(0, 400, 0), HP.Sim.Collision.TraceFlags.AllBlocking, new Vector(40, 40, 40));
            _o.WriteLine($"  trace y: {hit.Time} {hit.Actor?.ObjectName} at {hit.Location}");
            if (r.w.FindActor(Environment.GetEnvironmentVariable("DEV_OBJ") ?? "Mover12") is Actor m)
            {
                foreach (var dz in new[] { -800f, -400f, 0f, 400f, 650f, 800f })
                    foreach (var d in new[] { new Vector(1, 0, 0), new Vector(-1, 0, 0), new Vector(0, 1, 0), new Vector(0, -1, 0) })
                    {
                        var c0 = m.Location + new Vector(0, 0, dz);
                        r.w.SingleLineCheck(out var h2, null, c0, c0 + d * 2000f, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                        _o.WriteLine(FormattableString.Invariant($"  {m.ObjectName} dz {dz} from {d}: t {h2.Time:0.000} {h2.Actor?.ObjectName} dist {(h2.Location - c0).Size():0}"));
                    }
                r.w.SingleLineCheck(out var h3, null, m.Location, m.Location + new Vector(0, 0, 3000), HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                _o.WriteLine(FormattableString.Invariant($"  from above: {h3.Time:0.000} {h3.Actor?.ObjectName} z {h3.Location.Z:0}; rot {m.Rotation} scale {m.DrawScale} {m.DrawScale3D}"));
            }
            return;
        }
        r.Idle(60 * 30, () => Hp3Game.HippoMenu(r.w) != null);
        _o.WriteLine($"menu {Hp3Game.HippoMenu(r.w)?.ObjectName} sel {g.MenuSelection} tracks {string.Join(" ", Hp3Game.HippoMenuTracks(r.w))}; {r.Where}");
        int tracks = int.Parse(Environment.GetEnvironmentVariable("DEV_TRACKS") ?? "1");
        string[] tags = TrackTags;
        var tries = new int[5];
        for (int k = 0; k < tracks; k++)
        {
            r.Idle(60 * 60, () => Hp3Game.HippoMenu(r.w) != null);
            var rows = Hp3Game.HippoMenuTracks(r.w);
            int t = Enumerable.Range(0, 5).Last(i => rows[i].unlocked);
            Assert.True(Hp3Game.HippoMenuSelect(r.w, t));
            Assert.True(Hp3Game.HippoMenuPlay(r.w));
            r.Idle(60 * 60, () => g.IsInState("PlayingMiniGame"));
            r.WaitScenes();
            _o.WriteLine($"track {t}: game {g.GetStateName()} hero {r.Where} ctrl {r.controller.GetStateName()}");
            var log = new List<string>();
            var rings = r.w.Actors.OfType<HippoRing>().Where(x => x.PathManagerTags.Contains((Name)tags[t])).ToList();
            var best = rings.ToDictionary(x => x, x => float.MaxValue);
            var hit = new Dictionary<HippoRing, float>();
            var at = rings.ToDictionary(x => x, x => default(Vector));
            r.AfterStep = () =>
            {
                var p = r.controller.Pawn;
                if (p == null) return;
                foreach (var x in rings)
                {
                    float d = (x.Location - p.Location).Size();
                    if (d < best[x]) { best[x] = d; at[x] = p.Location - x.Location; }
                    if (!hit.ContainsKey(x) && !x.IsInState("StateActive") && best[x] < 2000f) hit[x] = r.w.Level.TimeSeconds;
                }
            };
            var pilot = TrackPilot(tries[t]++, t);
            if (Environment.GetEnvironmentVariable("DEV_LEAD") is string le) pilot.Lead = float.Parse(le, System.Globalization.CultureInfo.InvariantCulture);
            if (Environment.GetEnvironmentVariable("DEV_RINGDZ") is string rdz) pilot.RingDZ = float.Parse(rdz, System.Globalization.CultureInfo.InvariantCulture);
            _o.WriteLine($"pilot lead {pilot.Lead} dz {pilot.RingDZ}");
            Hp3ComcTests.Fly(r, pilot, 60 * 200, () => g.GetStateName() != "PlayingMiniGame", log, tags[t], g);
            r.AfterStep = null;
            foreach (var l in log) _o.WriteLine(l);
            var track = Hp3ComcTests.Track(r.w, tags[t]);
            foreach (var x in rings.OrderBy(x => Hp3ComcTests.Progress(track, x.Location)))
                _o.WriteLine(FormattableString.Invariant($"  ring {x.ObjectName} prog {Hp3ComcTests.Progress(track, x.Location):0.00} at {x.Location} rot {x.Rotation} closest {best[x]:0} off ({at[x].X:0},{at[x].Y:0},{at[x].Z:0}) w {x.CollisionWidth:0} r {x.CollisionRadius:0} h {x.CollisionHeight:0} hit {(hit.TryGetValue(x, out var ht) ? ht.ToString("0.0") : "-")}"));
            _o.WriteLine($"track {t} end: game {g.GetStateName()} score {g.CurGame.Score} pass {g.PassScore[t]} won {g.PlayerWon} scenes {string.Join(",", r.Scenes)}");
            r.WaitScenes(120f);
            _o.WriteLine($"after: {r.Where}; cards {Hp3Game.Achievements(r.w)[4].count}/5; game {g.GetStateName()}");
        }
    }

    /// <summary>Dev (HP_PROBE=1): HP3_InsideHub (DEV_STATE, default GState070) — the Monster Book game's actors, then
    /// (DEV_WALK=1) the walk to the classroom and DEV_BATTLES fights.</summary>
    [SkippableFact]
    public void Mbom_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", Environment.GetEnvironmentVariable("DEV_STATE") ?? "GSTATE070", from: Environment.GetEnvironmentVariable("DEV_FROM") ?? "HP3_GroundsHub");
        _o.WriteLine($"start: {r.Where}; scenes {string.Join(",", r.Scenes)}");
        foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains("SmartStart"))) _o.WriteLine("  log " + l);
        foreach (var p in r.w.Actors.OfType<KWPawn>().Where(p => (p is Ron || p is Hermione || p is harry) && p.bInCurrentGameState)) _o.WriteLine("  " + Dump(p) + $" ctrl {p.Controller?.GetStateName()}");
        foreach (var n in new[] { "CutSceneTrigger6", "CompanionSpellTrigger3", "RoundRobin2", "KWMover25", "KWMover26", "KWMover19", "MonsterBook2", "MonsterBook6", "WC_Babayaga0" })
            _o.WriteLine("  " + Dump(r.w.FindActor(n)));
        if (Environment.GetEnvironmentVariable("DEV_WALK") != "1") return;
        var cs = r.w.FindActor("CutSceneTrigger6");
        var nav = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).OrderBy(n => (n.Location - cs.Location).Size()).First();
        Hp3InsideHubTests.NavWalk(r, nav, 60 * 240, "walk to the Monster Book classroom", () => r.Played("7220MBOMMGIntro") || (r.Hero.Location - nav.Location).Size2D() < 40f);
        if (!r.Played("7220MBOMMGIntro")) r.WalkUntil(60 * 20, "into the classroom", () => r.Played("7220MBOMMGIntro"), Hp3Autopilot.P(cs.Location.X, cs.Location.Y, 8f));
        r.WaitScenes();
        var cst = r.w.FindActor("CompanionSpellTrigger3");
        _o.WriteLine($"after intro: {r.Where}; cst {Dump(cst)}");
        var standAt = r.Hero.Location;
        int battles = int.Parse(Environment.GetEnvironmentVariable("DEV_BATTLES") ?? "1");
        string[] cards = { "WC_Babayaga0", "WC_MalodoraGrymm0", "WC_LeticiaSomnolens0", "WC_OldMotherHubbard0", "WC_CordeliaMisericordia0" };
        for (int b = 1; b <= battles; b++)
        {
            var log = new List<string>();
            var book = r.w.Actors.OfType<MonsterBook>().First(m => m.Tag == $"MB{b}");
            StartBattle(r, cst, log, () => !book.IsInState("stateNotFighting") && !book.IsInState("stateWaitToStart"), _ => standAt);
            _o.WriteLine($"book {b}: {Dump(book)} health {book.Health}; {r.Where}");
            FightBook(r, book, 60 * 300, log);
            foreach (var l in log) _o.WriteLine(l);
            _o.WriteLine($"book {b} end: {book.GetStateName()} health {book.Health}; {r.Where} hp {r.Hero.Health} scenes {string.Join(",", r.Scenes.TakeLast(3))}");
            r.WaitScenes();
            var card = r.w.FindActor(cards[b - 1]);
            r.Idle(60, () => card.Physics != EPhysics.PHYS_Falling);
            _o.WriteLine($"card {Dump(card)}");
            Collect(r, card, "the card");
            _o.WriteLine($"collected: cards {Hp3Game.Achievements(r.w)[3].count}/5 hp {r.Hero.Health}; {r.Where}");
        }
    }

    /// <summary>The Monster Book fight by input: the pages that attack are hit with Rictusempra (the cursor locks the
    /// nearest attacking page) with the footwork round the hero's stand, until the book's health is gone (or the hero dies).</summary>
    internal static void FightBook(Run r, MonsterBook book, int ticks, List<string> log)
    {
        var stand = r.Hero.Location;
        long end = r.w.FrameCount + ticks;
        while (r.w.FrameCount < end && book.Health > 0 && r.Hero != null && r.Hero.Health > 0)
        {
            if (KWCutScene.Playing(r.w) != null) { r.Step(null); continue; }
            var page = r.w.Actors.OfType<MonsterBookPage>().Where(p => !p.bDeleteMe && p.bIsAttacking).OrderBy(p => (p.Location - r.Hero.Location).Size()).FirstOrDefault();
            if (page == null) { Hold(r, null, stand, 20, () => false); continue; }
            var locked = AimHold(r, page, stand);
            Hold(r, null, stand, 20, () => page.bDeleteMe);
            log.Add(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.0} cast at {page.ObjectName} locked {locked?.ObjectName} book {book.Health} hp {r.Hero?.Health}"));
        }
    }
}
