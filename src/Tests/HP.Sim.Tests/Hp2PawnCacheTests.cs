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

    /// <summary>PERF round 4: the player index (PawnOf / ControllerOf outside the cache) gives the plain scans' answers.</summary>
    static void AssertIndexIsScan(SimHost host)
    {
        for (int s = -1; s < 4; s++)
        {
            Assert.Same(host.PawnOfScan(s), host.PawnOf(s));
            Assert.Same(host.ControllerOfScan(s), host.ControllerOf(s));
        }
    }

    [SkippableFact]
    public void Hp2PlayerIndexIsThePlainScan_JoinLeaveAndTicks()
    {
        int rebuilds = 0;
        var r = H24TransitionTests.Leg("Grandstaircase_hub", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020" }, 0, 240,
            null, players: 2,
            beforeEach: (run, f) =>
            {
                AssertIndexIsScan(run.Host);
                if (f == 60) run.Host.RemovePlayer(1);   // a partner leaves (pawn destroyed)
                if (f == 120) run.Host.AddPlayer(1);     // and joins again (spawn + possess)
                if (f == 180) run.Host.AddPlayer(2);
                AssertIndexIsScan(run.Host);
            },
            each: (run, f) => { AssertIndexIsScan(run.Host); rebuilds = run.Host.PlayerIndexRebuilds; });
        Assert.NotNull(r.Host.PawnOf(1));
        Assert.NotNull(r.Host.PawnOf(2));
        _o.WriteLine($"index rebuilds over 240 ticks: {rebuilds}");
        // Restoring a snapshot replaces every actor: the index must follow.
        var snap = Snapshot.Save(r.World);
        r.Host.RemovePlayer(2);
        AssertIndexIsScan(r.Host);
        Snapshot.Restore(r.World, snap);
        AssertIndexIsScan(r.Host);
        Assert.NotNull(r.Host.PawnOf(2));
    }

    [SkippableFact]
    public void Hp3PlayerIndexIsThePlainScan()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractumB", out var host, players: 2);
        AssertIndexIsScan(host);
        for (int t = 0; t < 120; t++)
        {
            if (t == 40) host.RemovePlayer(1);
            if (t == 80) host.AddPlayer(1);
            host.Step(host.Tick, null);
            AssertIndexIsScan(host);
        }
        Assert.NotNull(host.ControllerOf(1));
    }
}
