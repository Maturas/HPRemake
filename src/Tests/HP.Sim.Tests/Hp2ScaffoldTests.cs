using System.Reflection;
using HP.Game.HP2;
using HP.Scaffold;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.0 step 2: HP.Scaffold --game hp2 is deterministic and matches src/Lib/HP.Game.HP2/Generated; every generated
/// HP2 actor class builds a valid HP.Sim state table. Skips without work\hp2\install.
/// </summary>
public class Hp2ScaffoldTests
{
    readonly ITestOutputHelper _o;
    public Hp2ScaffoldTests(ITestOutputHelper o) { _o = o; }

    static readonly Lazy<ClassRegistry> _reg = new(() => ClassRegistry.Load(TestData.RequireHP2()));
    public static ClassRegistry Registry() { TestData.RequireHP2(); return _reg.Value; }

    static string Lib(string sub) => Path.Combine(TestData.RepoRoot, "src", "Lib", "HP.Game.HP2", sub);

    [SkippableFact]
    public void Hp2RegenerationIsDeterministicAndMatchesTheTree()
    {
        var reg = Registry();
        GeneratorStats stats = null;
        SortedDictionary<string, string> Gen()
        {
            var g = new Generator(reg, PortedIndex.Scan(Lib("Ported")), new SimModel(typeof(World).Assembly), GameId.HP2);
            var f = g.Generate();
            stats = g.Stats;
            return f;
        }
        var a = Gen();
        var b = Gen();
        _o.WriteLine(stats.ToString());
        Assert.Equal(a.Keys, b.Keys);
        foreach (var k in a.Keys) Assert.True(a[k] == b[k], "differs between two runs: " + k);
        // hgame 827 + HPParticle 293 + HProps 239 + HPModels 156 + HPSounds 1 (docs/analysis/HP2.md §2).
        Assert.Equal(1516, stats.GameClasses);
        var diffs = HP.Scaffold.Program.Compare(Lib("Generated"), a);
        Assert.True(diffs.Count == 0, "HP.Game.HP2/Generated is stale, rerun HP.Scaffold --game hp2: " + string.Join(", ", diffs.Take(10)));
    }

    /// <summary>H2.0 step 3: an HP2 map loads with the HP2 classes, steps and round-trips a snapshot (full run: HP.Coverage --game hp2).</summary>
    [SkippableFact]
    public void Hp2TransitionMapSmokes()
    {
        var reg = Registry();
        var r = HP.Coverage.MapSmoke.Run(TestData.RequireHP2(), reg, "Transition", new HP.Coverage.SmokeOptions { Ticks = 120 });
        _o.WriteLine($"placed {r.PlacedActors}, unported reached {r.Unported.Count}, error {r.Error}, snapshot {r.SnapshotError}");
        Assert.True(r.Ok, r.Error ?? r.SnapshotError);
        Assert.Equal(120, r.TicksRun);
    }

    [Fact]
    public void AllHp2ActorClassesConstruct()
    {
        int n = 0;
        var errors = new List<string>();
        foreach (var t in typeof(Hp2Classes).Assembly.GetTypes())
        {
            if (!typeof(Actor).IsAssignableFrom(t) || t.IsAbstract || t.IsNested) continue;
            try { Activator.CreateInstance(t); n++; }
            catch (TargetInvocationException e) { errors.Add(t.FullName + ": " + e.InnerException?.Message); }
        }
        _o.WriteLine($"{n} HP2 actor classes constructed");
        Assert.Empty(errors);
        Assert.True(n > 1000);
    }
}
