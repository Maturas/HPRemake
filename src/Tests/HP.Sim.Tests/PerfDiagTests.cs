using System.Diagnostics;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// PERF (docs/milestones/PERF.md, report only, excluded from the regression filter by its name): where an HP2
/// Grandstaircase_hub tick goes — the level tick per actor class (World.TickTimer, inclusive) and the rest of the step.
/// </summary>
[Collection("Collider grid configuration")]
public class PerfDiagTests
{
    readonly ITestOutputHelper _o;
    public PerfDiagTests(ITestOutputHelper o) { _o = o; }

    [SkippableTheory]
    [InlineData("Grandstaircase_hub", "GSTATE020", "Entryhall_hub")]
    [InlineData("Adv1Willow", "GSTATE010", "Transition")]
    public void Hp2TickByClass(string map, string state, string prev)
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = state, ["PreviousLevelName"] = prev };
        var r = H24TransitionTests.Leg(map, travel, 0, 300, null, null, null, f => new List<DeviceInput>());
        var w = r.World;
        var byClass = new Dictionary<string, (long t, int n)>();
        var allocByClass = new Dictionary<string, long>();
        long lastAlloc = 0;
        const int N = 600;
        // Plain run first (no timer overhead), then the per-class run.
        var sw = Stopwatch.StartNew();
        int gc0 = GC.CollectionCount(0);
        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < N; i++) r.Host.Step(r.Host.Tick, null);
        double plain = sw.Elapsed.TotalMilliseconds / N;
        long alloc = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / N;
        int gcs = GC.CollectionCount(0) - gc0;
        w.TickTimer = (a, t) =>
        {
            string k = a.GetType().Name;
            byClass.TryGetValue(k, out var v);
            byClass[k] = (v.t + t, v.n + 1);
            long now = GC.GetAllocatedBytesForCurrentThread();
            if (lastAlloc != 0) allocByClass[k] = allocByClass.GetValueOrDefault(k) + now - lastAlloc;
            lastAlloc = now;
        };
        sw.Restart();
        using (var al = new AllocListener())
        {
            for (int i = 0; i < N; i++) r.Host.Step(r.Host.Tick, null);
            foreach (var kv in al.ByType.OrderByDescending(x => x.Value).Take(15)) _o.WriteLine($"  alloc type {kv.Key,-60} {kv.Value / N / 1024,6} KB/tick");
        }
        double timed = sw.Elapsed.TotalMilliseconds / N;
        w.TickTimer = null;
        double total = byClass.Values.Sum(v => v.t) * 1000.0 / Stopwatch.Frequency / N;
        int dyn = w.Actors.Count(a => a != null && !a.bDeleteMe && !a.bStatic);
        _o.WriteLine($"{map}: actors {w.Actors.Count} (non-static {dyn}); step {plain:0.000} ms/tick plain, {timed:0.000} timed; actor ticks {total:0.000} ms; alloc {alloc / 1024} KB/tick, gen0 {gcs} in {N}");
        foreach (var kv in byClass.OrderByDescending(x => x.Value.t).Take(25))
            _o.WriteLine($"  {kv.Key,-28} {kv.Value.t * 1000.0 / Stopwatch.Frequency / N,7:0.000} ms/tick  {kv.Value.n / N,5} actors  {allocByClass.GetValueOrDefault(kv.Key) / N / 1024,6} KB/tick");
        foreach (var kv in allocByClass.OrderByDescending(x => x.Value).Take(10))
            _o.WriteLine($"  alloc {kv.Key,-28} {kv.Value / N / 1024,6} KB/tick");
    }

    /// <summary>GC AllocationTick samples (one per ~100 KB allocated) by type name, in-process.</summary>
    sealed class AllocListener : System.Diagnostics.Tracing.EventListener
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> ByType = new();
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
        {
            if (e.EventName == null || !e.EventName.StartsWith("GCAllocationTick")) return;
            int ti = e.PayloadNames.IndexOf("TypeName"), ai = e.PayloadNames.IndexOf("AllocationAmount64");
            if (ti < 0) return;
            long amount = ai >= 0 ? Convert.ToInt64(e.Payload[ai]) : 100 * 1024;
            ByType.AddOrUpdate((string)e.Payload[ti] ?? "?", amount, (_, v) => v + amount);
        }
    }
}

/// <summary>backlog1 flake probe (report only): the by-input Express route while the process-wide UE2 grid switch flips
/// every <c>period</c> ticks, as Hp3PlayFixTests' N11 test did when it ran in parallel (period 0: grid off throughout).</summary>
[Collection("Collider grid configuration")]
public class Hp3GridFlakeDiag
{
    readonly ITestOutputHelper _o;
    public Hp3GridFlakeDiag(ITestOutputHelper o) { _o = o; }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(37)]
    public void ExpressRouteWithGridSwitching(int period)
    {
        Unreal.Formats.Tests.TestData.RequireHP3();
        bool was = World.ColliderGridUe2;
        try
        {
            var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
            var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
            int t = 0;
            if (period == 0) World.ColliderGridUe2 = false;
            while (run.Next() is DeviceInput inp)
            {
                if (period > 0 && ++t % period == 0) World.ColliderGridUe2 = !World.ColliderGridUe2;
                host.Step(host.Tick, new[] { inp });
                run.TakeShot();
            }
            _o.WriteLine($"period {period}: ticks {host.Tick}, failure {run.Failure ?? "none"}");
            Assert.Null(run.Failure);
        }
        finally { World.ColliderGridUe2 = was; }
    }
}
