using System;
using System.Linq;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>hp3content3 probes (HP_PROBE=1) for HP3_InsideHub GState010. Output: work\logs\sim\hp3_hub010_*.txt.</summary>
public class Hp3InsideHubDiag
{
    readonly ITestOutputHelper _o;
    public Hp3InsideHubDiag(ITestOutputHelper o) { _o = o; }

    static void Write(string file, System.Collections.Generic.IEnumerable<string> lines)
    {
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, file), lines);
    }

    /// <summary>Any map in a game state (PROBE_MAP, PROBE_STATE): the opening scenes, the hero, then the in-state
    /// cut-scene triggers, level changes, spell triggers and KWPawns by distance. Output: hp3_probe_{map}_{state}.txt.</summary>
    [SkippableFact]
    public void ProbeMapState()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_GroundsHub";
        string state = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE040";
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = state;
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        var lines = new System.Collections.Generic.List<string> { $"{map} state {w.Level.CurrentGameState}" };
        var started = new System.Collections.Generic.List<string>();
        for (int t = 0; t < 60 * 240; t++)
        {
            host.Step(host.Tick, null);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && !started.Contains(p)) { started.Add(p); lines.Add($"t{t / 60f:0.0} scene {p}"); }
            if (t > 120 && p == null && Hp3Game.GetHeroController(w)?.Pawn != null && t % 60 == 0) break;
        }
        var hero = Hp3Game.GetHeroController(w)?.Pawn;
        lines.Add($"hero {hero?.ObjectName} at {hero?.Location} travel {Hp3Game.PendingTravel(w)}");
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && (a is CutSceneTrigger || a is ChangeLevelTrigger || a is SpellTrigger || a is KWPawn || a.GetType().Name.Contains("Trigger") && !a.Event.IsNone))
                     .OrderBy(a => hero == null ? 0 : (a.Location - hero.Location).Size()).Take(150))
        {
            string extra = a is ChangeLevelTrigger cl ? $" -> {cl.NewMapName}" : a is Pawn pp ? $" state {pp.GetStateName()} ctrl {pp.Controller?.GetStateName()} hidden {pp.bHidden}" : "";
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} at {a.Location} r {a.CollisionRadius} dist {(hero == null ? 0 : (a.Location - hero.Location).Size()):0}{extra}");
        }
        lines.Add("unported: " + string.Join(", ", HP.Game.HP3.Unported.Calls().Where(kv => !kv.Key.Contains("GetActionString")).Select(kv => kv.Key + "x" + kv.Value)));
        Write($"hp3_probe_{map}_{state}.txt", lines);
    }

    /// <summary>Every Route of the hub in GState010 with its waypoints (tag → actor, location).</summary>
    [SkippableFact]
    public void Routes()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3InsideHubTests.Load("GSTATE010", out var host);
        var lines = new System.Collections.Generic.List<string>();
        foreach (var r in w.Actors.OfType<Route>())
        {
            lines.Add($"Route {r.ObjectName} tag {r.Tag} name {r.NameOfRoute} ingame {r.bInCurrentGameState} points {r.wPoints.Count}");
            foreach (var p in r.wPoints) lines.Add($"   {p.GetType().Name} {p.ObjectName} tag {p.Tag} at {p.Location}");
        }
        Write("hp3_hub010_routes.txt", lines);
    }

    static float[] Floats(string env, string def) => (Environment.GetEnvironmentVariable(env) ?? def).Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    /// <summary>Walk reachability (Hp3ContentDiag.ReachMap) in the GState010 hub after the opening scene: PROBE_BOX,
    /// PROBE_AT. Output: work\logs\sim\hp3_hub010_reach.txt.</summary>
    [SkippableFact]
    public void Reach()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3InsideHubTests.Load("GSTATE010", out var host);
        for (int t = 0; t < 60 * 60 && !(t > 120 && KWCutScene.Playing(w) == null); t++) host.Step(host.Tick, null);
        var at = Floats("PROBE_AT", "160,868,72.5");
        Hp3ContentDiag.ReachMap(Hp3Game.GetHeroController(w).Pawn, Floats("PROBE_BOX", "-2400,-600,400,1200,32"), new Vector(at[0], at[1], at[2]), "hp3_hub010_reach.txt");
    }

    /// <summary>From the shop (Hp3InsideHubTests.RouteToTheShop) out past 1051ShopExit to 1060PeevesIntro1, then
    /// PROBE_SECONDS idle with Peeves' state every second. Output: hp3_hub010_peeves.txt.</summary>
    [SkippableFact]
    public void AfterShop()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        var lines = new System.Collections.Generic.List<string>();
        var route = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(479f, -2405f, 30f), Hp3Autopilot.P(483f, -2236f, 30f), Hp3Autopilot.P(479f, -1700f, 30f), Hp3Autopilot.P(478f, -1154f, 20f) });
        for (int i = 0; i < 60 * 60 && !route.Done && !r.Played("1060PeevesIntro1"); i++)
        {
            var input = new DeviceInput();
            route.Think(ref input);
            r.Step(new[] { input });
        }
        lines.AddRange(route.Log);
        lines.Add($"after walk: {r.Where} scenes {string.Join(",", r.Scenes)}");
        var peeves = r.w.FindActor("peeves1") as Pawn;
        int seconds = int.Parse(Environment.GetEnvironmentVariable("PROBE_SECONDS") ?? "60");
        for (int t = 0; t < 60 * seconds; t++)
        {
            r.Step(null);
            if (t % 60 == 0) lines.Add($"t{r.w.Level.TimeSeconds:0.0} {r.Where} | peeves {peeves?.Location} {peeves?.GetStateName()} ctrl {peeves?.Controller?.GetStateName()} hidden {peeves?.bHidden}");
        }
        lines.Add("unported: " + string.Join(", ", HP.Game.HP3.Unported.Calls().Select(kv => kv.Key + "x" + kv.Value)));
        Write("hp3_hub010_peeves.txt", lines);
    }

    /// <summary>The navigation network: totals, then every nav point within PROBE_R of PROBE_AT with its paths.</summary>
    [SkippableFact]
    public void Nav()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3InsideHubTests.Load("GSTATE010", out var host);
        var navs = w.Actors.OfType<NavigationPoint>().ToList();
        var lines = new System.Collections.Generic.List<string> { $"nav points {navs.Count}, with paths {w.Ue2PathLists.Count}, specs {w.Ue2PathLists.Values.Sum(l => l.Count)}" };
        var at = Floats("PROBE_AT", "-560,1000,264"); float r = float.Parse(Environment.GetEnvironmentVariable("PROBE_R") ?? "700");
        var c = new Vector(at[0], at[1], at[2]);
        foreach (var n in navs.Where(n => (n.Location - c).Size() < r).OrderBy(n => (n.Location - c).Size()))
        {
            lines.Add($"{n.GetType().Name} {n.ObjectName} at {n.Location} extra {n.ExtraCost} blocked {n.bBlocked}");
            foreach (var s in w.PathListOf(n)) lines.Add($"    -> {s.End} {w.NavPointNamed(s.End)?.Location} d {s.Distance} r {s.CollisionRadius} h {s.CollisionHeight} f {s.ReachFlags} pruned {s.bPruned}");
        }
        Write("hp3_hub010_nav.txt", lines);
    }

    /// <summary>A trace with Harry's extent from PROBE_FROM to PROBE_TO (x,y,z each): every blocking hit along the line
    /// (re-traced past each hit), with the actor, location and normal.</summary>
    [SkippableFact]
    public void Trace()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3InsideHubTests.Load("GSTATE010", out var host);
        for (int t = 0; t < 60 * 60 && !(t > 120 && KWCutScene.Playing(w) == null); t++) host.Step(host.Tick, null);
        var h = Hp3Game.GetHeroController(w).Pawn;
        var f = Floats("PROBE_FROM", "-527,996,264.65"); var e = Floats("PROBE_TO", "-1665,996,440");
        var from = new Vector(f[0], f[1], f[2]); var to = new Vector(e[0], e[1], e[2]);
        var ext = new Vector(h.CollisionRadius, h.CollisionRadius, h.CollisionHeight);
        var lines = new System.Collections.Generic.List<string> { $"extent {ext}" };
        for (int i = 0; i < 12; i++)
        {
            h.XLevel.SingleLineCheck(out var hit, h, to, from, HP.Sim.Collision.TraceFlags.World, ext);
            if (hit.Time >= 1f) { lines.Add($"clear to {to}"); break; }
            lines.Add($"hit {hit.Actor?.GetType().Name} {hit.Actor?.ObjectName} mesh {hit.Actor?.StaticMesh} at {hit.Location} n {hit.Normal} t {hit.Time:0.000}");
            from = hit.Location + (to - from).SafeNormal() * 8f;
        }
        // the floor along the line
        var a = new Vector(f[0], f[1], f[2]);
        for (int s = 0; s <= 20; s++)
        {
            var p = a + (to - a) * (s / 20f);
            h.XLevel.SingleLineCheck(out var down, h, p - new Vector(0, 0, 600), p + new Vector(0, 0, 200), HP.Sim.Collision.TraceFlags.World, ext);
            lines.Add($"floor at ({p.X:0},{p.Y:0}): {(down.Time < 1f ? down.Location.Z.ToString("0") : "none")} t {down.Time:0.000} {down.Actor?.ObjectName}");
        }
        Write("hp3_hub010_trace.txt", lines);
    }

    /// <summary>After 1005TaskedShop the hero (by input) keeps within ≈150 UU of PROBE_LEADER (default Fred); every
    /// second the leader's state, goal and location, the hero's location and the scenes started. PROBE_SECONDS.</summary>
    [SkippableFact]
    public void FollowLeader()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string leaderName = Environment.GetEnvironmentVariable("PROBE_LEADER") ?? "Fred0";
        int seconds = int.Parse(Environment.GetEnvironmentVariable("PROBE_SECONDS") ?? "120");
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_InsideHub");
        w.Ue2GameStateOption = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE010";
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        var lines = new System.Collections.Generic.List<string>();
        var started = new System.Collections.Generic.List<string>();
        void Step(DeviceInput[] input)
        {
            host.Step(host.Tick, input);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && !started.Contains(p)) { started.Add(p); lines.Add($"t{w.Level.TimeSeconds:0.0} scene {p}"); }
        }
        for (int t = 0; t < 60 * 120; t++)
        {
            Step(null);
            if (t > 120 && KWCutScene.Playing(w) == null && started.Count > 0) break;
        }
        var leader = (Pawn)w.FindActor(leaderName);
        var hc = Hp3Game.GetHeroController(w);
        // the hero walks the leader's trail (breadcrumbs every 64 UU), as a player following him
        var crumbs = new System.Collections.Generic.Queue<Vector>();
        var last = leader.Location;
        var wp = new Hp3Autopilot.Waypoint { At = leader.Location, Radius = 40f, Until = () => false, Name = "trail" };
        var pilot = new Hp3Autopilot(w, new[] { wp }) { StuckTicks = 100000 };
        bool inScene = false;
        for (int t = 0; t < 60 * seconds; t++)
        {
            var hero = hc.Pawn;
            if (hero == null || KWCutScene.Playing(w) != null) { Step(null); inScene = true; continue; }
            if (inScene && crumbs.Count > 0)
            {
                // a scene moved the hero: drop the trail up to the crumb nearest to him
                var arr = crumbs.ToArray();
                int best = 0;
                for (int k = 1; k < arr.Length; k++) if ((arr[k] - hero.Location).Size() < (arr[best] - hero.Location).Size()) best = k;
                for (int k = 0; k <= best; k++) crumbs.Dequeue();
            }
            inScene = false;
            if ((leader.Location - last).Size() > 64f) { crumbs.Enqueue(leader.Location); last = leader.Location; }
            while (crumbs.Count > 0 && (crumbs.Peek() - hero.Location).Size2D() < 48f) crumbs.Dequeue();
            var input = new DeviceInput();
            if (crumbs.Count > 0 && (leader.Location - hero.Location).Size2D() > 120f) { wp.At = crumbs.Peek(); pilot.Think(ref input); }
            Step(new[] { input });
            if (t % 60 == 0)
            {
                var lc = leader.Controller as KWAIController;
                lines.Add($"t{w.Level.TimeSeconds:0.0} {leader.ObjectName} {leader.Location} {lc?.GetStateName()} goal {lc?.GoalTarget?.ObjectName} move {lc?.MoveTarget?.ObjectName} | hero {hero.Location} {hero.Physics} {hc.GetStateName()}");
            }
        }
        Write($"hp3_hub010_follow_{leaderName}.txt", lines);
        _o.WriteLine(string.Join("\n", lines.Take(200)));
    }
}
