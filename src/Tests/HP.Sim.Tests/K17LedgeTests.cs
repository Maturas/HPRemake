using HP.Coverage;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// K17/K9 (owner 2026-11-13): every climbable (PolyFlags 0x1000) ledge within reach in Lev_Tut1 (bean-channel window
/// sills, K9) and Lev_Tut1b (Flipendo challenge, K17 softlock) can be climbed by the ported Harry, walking or jumping
/// (HP.Coverage LedgeAudit; whole-game report docs/reports/hp1-ledges.md).
/// </summary>
public class K17LedgeTests
{
    readonly ITestOutputHelper _o;
    public K17LedgeTests(ITestOutputHelper o) { _o = o; }

    [SkippableTheory]
    [InlineData("Lev_Tut1")]
    [InlineData("Lev_Tut1b")]
    public void EveryReachableLedgeIsClimbable(string map)
    {
        var game = TestData.RequireHP1();
        var reg = ClassRegistry.Load(game);
        var samples = LedgeAudit.Run(game, reg, map, _o.WriteLine);
        foreach (var s in samples.Where(s => s.Result == "fail")) _o.WriteLine($"fail surf {s.Surf} at {s.Edge}: {s.Why}");
        Assert.True(samples.Count(s => s.Result == "walk" || s.Result == "jump") >= 20, "the audit climbed ledges");
        Assert.DoesNotContain(samples, s => s.Result == "fail");
    }
}
