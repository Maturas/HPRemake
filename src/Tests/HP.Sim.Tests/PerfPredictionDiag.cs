using System.Diagnostics;
using HP.Game.HP1.HarryPotter;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Net;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>PERF round 2 (perf3, report only, excluded by its name): the host's per-snapshot prediction set cost (HP1).</summary>
public class PerfPredictionDiag
{
    readonly ITestOutputHelper _o;
    public PerfPredictionDiag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void HostSetCost()
    {
        var host = M41SystemsTests.LoadTut3(out _, "Lev2_HogFront");
        var hs = new SimHost(host) { PlayerClass = typeof(Harry) };
        Assert.True(hs.AddPlayer(1));
        for (int i = 0; i < 60; i++) hs.Step(hs.Tick, new List<DeviceInput> { new DeviceInput(), new DeviceInput() });
        var slots = new[] { 1 };
        var set = new List<Actor>();
        var ex = PredictionTests.Hp1Exclude(slots);
        const int N = 300;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < N; i++) PredictedSet.Build(host, slots, set, ex);
        double build = sw.Elapsed.TotalMilliseconds / N;
        sw.Restart();
        int bytes = 0;
        for (int i = 0; i < N; i++) bytes = Snapshot.SaveActorSet(host, set).Length;
        double save = sw.Elapsed.TotalMilliseconds / N;
        _o.WriteLine($"actors {host.Actors.Count}, set {set.Count} ({string.Join(", ", set.Select(a => a.GetType().Name))}); build {build:0.000} ms, save {save:0.000} ms, {bytes} bytes");
    }
}
