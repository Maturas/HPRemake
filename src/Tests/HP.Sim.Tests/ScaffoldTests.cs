using System.Reflection;
using HP.Game.HP1;
using HP.Scaffold;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// HP.Scaffold (docs/specs/scaffold.md): regeneration is deterministic and matches the committed
/// src/Lib/HP.Game.HP1/Generated tree; every generated actor class builds a valid HP.Sim state table.
/// </summary>
public class ScaffoldTests
{
    readonly ITestOutputHelper _o;
    public ScaffoldTests(ITestOutputHelper o) { _o = o; }

    static string RepoRoot => Unreal.Formats.Tests.TestData.RepoRoot;
    static string GeneratedDir => Path.Combine(RepoRoot, "src", "Lib", "HP.Game.HP1", "Generated");
    static string PortedDir => Path.Combine(RepoRoot, "src", "Lib", "HP.Game.HP1", "Ported");

    static SortedDictionary<string, string> Generate(out GeneratorStats stats)
    {
        var gen = new Generator(Tut1.Registry(), PortedIndex.Scan(PortedDir), new SimModel(typeof(World).Assembly));
        var files = gen.Generate();
        stats = gen.Stats;
        return files;
    }

    [SkippableFact]
    public void RegenerationIsDeterministicAndMatchesTheTree()
    {
        var a = Generate(out var stats);
        var b = Generate(out _);
        _o.WriteLine(stats.ToString());
        Assert.Equal(a.Keys, b.Keys);
        foreach (var k in a.Keys) Assert.True(a[k] == b[k], "differs between two runs: " + k);
        Assert.Equal(959, stats.GameClasses);
        var diffs = HP.Scaffold.Program.Compare(GeneratedDir, a);
        Assert.True(diffs.Count == 0, "Generated/ is stale, rerun HP.Scaffold: " + string.Join(", ", diffs.Take(10)));
    }

    [Fact]
    public void PortedIndexFindsMembersAndNestedStates()
    {
        var idx = new PortedIndex();
        idx.ScanSource(@"
namespace A.B {
  public partial class C {
    [Attr(X = 1)] public override void Global_F(int x) { if (x > 0) G(); }
    public int Field = Make(3);
    public void H() => Other(1);
    public new partial class S { public override void Tick(Actor a, float d) { } string s = ""(class Z {""; }
  }
}");
        Assert.True(idx.HasMember("A.B.C", "Global_F"));
        Assert.True(idx.HasMember("A.B.C", "H"));
        Assert.False(idx.HasMember("A.B.C", "G"));
        Assert.False(idx.HasMember("A.B.C", "Make"));
        Assert.False(idx.HasMember("A.B.C", "Other"));
        Assert.True(idx.HasMember("A.B.C.S", "Tick"));
        Assert.True(idx.HasType("A.B.C.S"));
        Assert.False(idx.HasType("A.B.C.S.Z"));
    }

    /// <summary>Every generated/ported actor class can be constructed (ClassStates validates states and state bases).</summary>
    [Fact]
    public void AllHp1ActorClassesConstruct()
    {
        int n = 0;
        var errors = new List<string>();
        foreach (var t in typeof(Hp1Classes).Assembly.GetTypes())
        {
            if (!typeof(Actor).IsAssignableFrom(t) || t.IsAbstract || t.IsNested) continue;
            try { Activator.CreateInstance(t); n++; }
            catch (TargetInvocationException e) { errors.Add(t.FullName + ": " + e.InnerException?.Message); }
        }
        _o.WriteLine($"{n} actor classes constructed");
        Assert.Empty(errors);
        Assert.True(n > 800);
    }
}
