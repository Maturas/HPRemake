using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// H3.29 (hp3determ1): a simulation must not depend on what ran before it in the same process. A short HP3 route (the
/// walk from the castle door to the pixie meadow's telepit, HP3_GroundsHub GState060 — the walk on which H3.27's vendor
/// lure check draws from the level's random sequence) is recorded as one state hash per tick (the whole world snapshot),
/// then other simulations run (HP1, HP2, other HP3 maps), then the same route again: every tick's hash must be the same.
/// </summary>
public class Hp3ProcessIndependenceTests
{
    readonly ITestOutputHelper _o;
    public Hp3ProcessIndependenceTests(ITestOutputHelper o) { _o = o; }

    internal sealed class Trace
    {
        public readonly List<ulong> Hashes = new List<ulong>();
        public readonly List<string> Lines = new List<string>();
        public readonly Dictionary<int, byte[]> Kept = new Dictionary<int, byte[]>();
        public readonly List<string> Draws = new List<string>();
    }

    static ulong Fnv(byte[] b)
    {
        ulong h = 14695981039346656037ul;
        foreach (var x in b) { h ^= x; h *= 1099511628211ul; }
        return h;
    }

    static string Line(World w)
    {
        var parts = new List<string> { $"f{w.FrameCount} rng {w.Random.State} draws {w.Random.Draws}" };
        foreach (var p in w.Actors.OfType<Pawn>().Where(p => !p.bDeleteMe && p.bInCurrentGameState))
            parts.Add(FormattableString.Invariant($"{p.ObjectName} {p.Location.X:0.###},{p.Location.Y:0.###},{p.Location.Z:0.###} {p.GetStateName()}/{p.Controller?.GetStateName()}"));
        return string.Join(" | ", parts);
    }

    /// <summary>The route: HP3_GroundsHub at GState060 entered from the Inside Hub, walked by input along the navigation
    /// network toward the pixie telepit for <paramref name="ticks"/> ticks. <paramref name="keep"/>: ticks whose world
    /// snapshot is kept (diagnosis); <paramref name="drawsFrom"/>..<paramref name="drawsTo"/>: ticks whose random draws are
    /// logged with their callers.</summary>
    internal static Trace Route(ITestOutputHelper o, int ticks, ISet<int> keep = null, int drawsFrom = -1, int drawsTo = -1)
    {
        var tr = new Trace();
        var r = Hp3InsideHubTests.StartMap(o, "HP3_GroundsHub", "GSTATE060", from: "HP3_InsideHub");
        int t = 0;
        void Record()
        {
            var bytes = Snapshot.Save(r.w);
            tr.Hashes.Add(Fnv(bytes));
            tr.Lines.Add(Line(r.w));
            if (keep != null && keep.Contains(t)) tr.Kept[t] = bytes;
            t++;
        }
        if (drawsFrom >= 0)
            r.w.Random.Observer = () =>
            {
                if (t >= drawsFrom && t <= drawsTo)
                    tr.Draws.Add($"t{t} #{r.w.Random.Draws} " + string.Join(" < ", new System.Diagnostics.StackTrace(2, false).GetFrames().Take(8).Select(f => f.GetMethod()?.DeclaringType?.Name + "." + f.GetMethod()?.Name)));
            };
        Record();
        r.AfterStep = Record;
        var pit = r.w.FindActor("TelePit0");
        var pitNav = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).OrderBy(n => (n.Location - pit.Location).Size()).First();
        int start = (int)r.w.FrameCount;
        try
        {
            if (ticks > 0) Hp3InsideHubTests.NavWalk(r, pitNav, ticks, "walk toward the pixie telepit", () => r.w.FrameCount - start >= ticks);
            else
            {
                // the long form: on to the well, its intro scene and the first pixie battle by input
                Hp3InsideHubTests.NavWalk(r, pitNav, 60 * 240, "walk to the pixie telepit", () => (r.Hero.Location - pitNav.Location).Size2D() < 60f);
                r.WalkUntil(60 * 20, "into the telepit", () => r.Hero.Location.X > 5000f, Hp3Autopilot.P(pit.Location.X, pit.Location.Y, 8f));
                var cs6 = r.w.FindActor("CutSceneTrigger6");
                var nav = r.w.Actors.OfType<NavigationPoint>().Where(n => r.w.Ue2PathLists.ContainsKey(n.ObjectName)).OrderBy(n => (n.Location - cs6.Location).Size()).First();
                Hp3InsideHubTests.NavWalk(r, nav, 60 * 120, "walk to the pixie well", () => r.Played("4030PixieGameIntro"));
                r.WaitScenes();
                var cst = r.w.FindActor("CompanionSpellTrigger10");
                var log = new List<string>();
                Hp3MiniGameTests.StartBattle(r, cst, log);
                Hp3MiniGameTests.FightPixies(r, "PBattle1", 60 * 300, () => r.Played("4050PixieGameExit_01") || r.Hero == null || r.Hero.Health <= 0, log, cst.Location, r.Hero.Location);
                r.WaitScenes();
                o.WriteLine($"route: battle 1 won {r.Played("4050PixieGameExit_01")}; {r.Where}");
            }
        }
        finally { r.AfterStep = null; r.w.Random.Observer = null; }
        return tr;
    }

    /// <summary>Other simulations in the same process: HP1's tutorial, HP2's Privet Drive, two other HP3 maps.</summary>
    internal static void OtherSims(ITestOutputHelper o, string which = "hp1,hp2,hp3")
    {
        if (which.Contains("hp1"))
        {
            var w = Tut1.Load();
            Tut1.Possess(w, Tut1.StartLocation, Tut1.StartYaw);
            for (int t = 0; t < 600; t++) { w.SetInput(0, new InputFrame { aBaseY = t % 200 < 120 ? 6000f : 0f, aBaseX = 300f }); w.Tick(1f / 60f); }
        }
        if (which.Contains("hp2")) H22FlowTests.Play("PrivetDr", null, 60 * 20);
        if (which.Contains("hp3"))
        {
            var a = Hp3InsideHubTests.StartMap(o, "HP3_InsideHub", "GSTATE070", from: "HP3_GroundsHub");
            a.Idle(60 * 10);
            var b = Hp3InsideHubTests.StartMap(o, "HP3_GroundsHub", "GSTATE100", from: "HP3_InsideHub");
            b.Idle(60 * 10);
        }
        if (which.Contains("route")) Route(o, 600);
    }

    /// <summary>The first tick at which two traces differ (−1: none).</summary>
    static int FirstDifference(Trace a, Trace b)
    {
        int n = Math.Min(a.Hashes.Count, b.Hashes.Count);
        for (int i = 0; i < n; i++) if (a.Hashes[i] != b.Hashes[i]) return i;
        return a.Hashes.Count == b.Hashes.Count ? -1 : n;
    }

    void Report(Trace a, Trace b, int d)
    {
        _o.WriteLine($"first difference at tick {d} of {a.Hashes.Count}/{b.Hashes.Count}");
        for (int i = Math.Max(0, d - 1); i <= Math.Min(d + 1, Math.Min(a.Lines.Count, b.Lines.Count) - 1); i++)
        {
            if (a.Lines[i] == b.Lines[i]) { _o.WriteLine($"  t{i} same lines (hash {(a.Hashes[i] == b.Hashes[i] ? "same" : "differs")})"); continue; }
            var pa = a.Lines[i].Split(" | "); var pb = b.Lines[i].Split(" | ");
            _o.WriteLine($"  t{i}:");
            foreach (var x in pa.Except(pb)) _o.WriteLine("    first:  " + x);
            foreach (var x in pb.Except(pa)) _o.WriteLine("    second: " + x);
        }
    }

    /// <summary>The route, other simulations, the route again: identical state every tick.</summary>
    [SkippableFact]
    public void Route_SameAfterOtherSimulations()
    {
        int ticks = int.Parse(Environment.GetEnvironmentVariable("DEV_TICKS") ?? "0");
        var first = Route(_o, ticks);
        OtherSims(_o, Environment.GetEnvironmentVariable("DEV_OTHERS") ?? "hp1,hp2,hp3");
        var second = Route(_o, ticks);
        int d = FirstDifference(first, second);
        if (d >= 0) Report(first, second, d);
        Assert.True(d < 0, $"the route differs from tick {d} after other simulations ran in the process");
        _o.WriteLine($"{first.Hashes.Count} ticks identical; last {first.Lines[^1]}");
    }

    /// <summary>The child process's half of <see cref="Route_FreshProcessSameAsAfterOtherSimulations"/>: the route as the
    /// first simulation of a fresh test process, its hashes and lines written to HP_FRESH_OUT.</summary>
    [SkippableFact]
    public void Route_RecordInFreshProcess()
    {
        var file = Environment.GetEnvironmentVariable("HP_FRESH_OUT");
        Skip.If(string.IsNullOrEmpty(file), "run by Route_FreshProcessSameAsAfterOtherSimulations in a child process");
        var tr = Route(_o, int.Parse(Environment.GetEnvironmentVariable("HP_FRESH_TICKS") ?? "1800"));
        System.IO.File.WriteAllLines(file, tr.Hashes.Select((h, i) => h.ToString("x16") + "\t" + tr.Lines[i]));
    }

    /// <summary>The route in a fresh test process (a child `dotnet test` running only <see cref="Route_RecordInFreshProcess"/>)
    /// and in this process after other simulations: identical state every tick.</summary>
    [SkippableFact]
    public void Route_FreshProcessSameAsAfterOtherSimulations()
    {
        Skip.If(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HP_FRESH_OUT")), "the child process");
        Unreal.Formats.Tests.TestData.RequireHP3();
        const int ticks = 1200;
        OtherSims(_o, "hp1,hp2,hp3,route");
        var here = Route(_o, ticks);
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hp3fresh_{Environment.ProcessId}_{Guid.NewGuid():N}.txt");
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[] { "test", typeof(Hp3ProcessIndependenceTests).Assembly.Location, "--filter", "FullyQualifiedName~Hp3ProcessIndependenceTests.Route_RecordInFreshProcess" })
            psi.ArgumentList.Add(a);
        psi.Environment["HP_FRESH_OUT"] = file;
        psi.Environment["HP_FRESH_TICKS"] = ticks.ToString();
        using (var p = System.Diagnostics.Process.Start(psi))
        {
            var outTask = p.StandardOutput.ReadToEndAsync(); var errTask = p.StandardError.ReadToEndAsync();
            Assert.True(p.WaitForExit(15 * 60 * 1000), "the child test process finished");
            _o.WriteLine($"child exit {p.ExitCode}: {outTask.Result.Trim().Split('\n').LastOrDefault()} {errTask.Result.Trim()}");
        }
        Assert.True(System.IO.File.Exists(file), "the child process wrote its trace");
        var fresh = new Trace();
        foreach (var l in System.IO.File.ReadAllLines(file))
        {
            int tab = l.IndexOf('\t');
            fresh.Hashes.Add(Convert.ToUInt64(l.Substring(0, tab), 16));
            fresh.Lines.Add(l.Substring(tab + 1));
        }
        System.IO.File.Delete(file);
        int d = FirstDifference(fresh, here);
        if (d >= 0) Report(fresh, here, d);
        Assert.True(d < 0, $"the route in a fresh process differs from tick {d} from the same route after other simulations");
        _o.WriteLine($"{here.Hashes.Count} ticks identical (fresh process and after HP1, HP2, HP3 and the route itself)");
    }
}
