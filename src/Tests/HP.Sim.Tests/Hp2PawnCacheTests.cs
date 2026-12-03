using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// PERF round 2 (perf3): SimHost.BeginPawnCache (the host's presentation capture and HUD share one pawn scan) answers
/// PawnOf / ControllerOf / PlayerPawnOf / HasPlayer exactly as the plain scans do, for joined and empty slots, HP2 and HP3.
/// </summary>
public class Hp2PawnCacheTests
{
    readonly ITestOutputHelper _o;
    public Hp2PawnCacheTests(ITestOutputHelper o) { _o = o; }

    static void AssertSame(SimHost host)
    {
        var plain = new object[4 * 4];
        for (int s = -1; s < 3; s++)
        {
            plain[(s + 1) * 4] = host.PawnOf(s); plain[(s + 1) * 4 + 1] = host.ControllerOf(s);
            plain[(s + 1) * 4 + 2] = host.PlayerPawnOf(s); plain[(s + 1) * 4 + 3] = host.HasPlayer(s);
        }
        host.BeginPawnCache();
        host.BeginPawnCache();   // nested
        try
        {
            for (int s = -1; s < 3; s++)
            {
                Assert.Same(plain[(s + 1) * 4], host.PawnOf(s));
                Assert.Same(plain[(s + 1) * 4 + 1], host.ControllerOf(s));
                Assert.Same(plain[(s + 1) * 4 + 2], host.PlayerPawnOf(s));
                Assert.Equal(plain[(s + 1) * 4 + 3], host.HasPlayer(s));
            }
        }
        finally { host.EndPawnCache(); host.EndPawnCache(); }
        Assert.Same(plain[4], host.PawnOf(0));
    }

    [SkippableFact]
    public void Hp2CachedPawnsAreThePlainScans()
    {
        var r = H24TransitionTests.Leg("Grandstaircase_hub", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020" }, 0, 30, null, players: 2);
        Assert.NotNull(r.Host.PawnOf(0));
        AssertSame(r.Host);
    }

    [SkippableFact]
    public void Hp3CachedPawnsAreThePlainScans()
    {
        Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host, players: 2);
        Assert.NotNull(host.PlayerPawnOf(0));
        AssertSame(host);
    }
}
