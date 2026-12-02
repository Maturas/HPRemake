using System.Diagnostics;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>M2 follow-ups: step cost and snapshot speed on Lev_Tut1 (reported, loose bounds).</summary>
public class M3PerfTests
{
    readonly ITestOutputHelper _o;
    public M3PerfTests(ITestOutputHelper o) { _o = o; }

    static InputFrame Run(int t) => new InputFrame { aBaseY = (t / 120) % 4 == 3 ? 0f : 6000f, aBaseX = (t / 60) % 5 == 0 ? 600f : 0f };

    [SkippableFact]
    public void StepAndSnapshotTimings()
    {
        var w = Tut1.Load();
        Tut1.Possess(w, Tut1.StartLocation, Tut1.StartYaw);
        const float dt = 1f / 60f;
        for (int t = 0; t < 120; t++) { w.SetInput(0, Run(t)); w.Tick(dt); } // warm-up (lazy content)
        var sw = Stopwatch.StartNew();
        double max = 0;
        int maxTick = 0, gc0 = GC.CollectionCount(0);
        const int N = 1200;
        for (int t = 120; t < 120 + N; t++)
        {
            long s0 = sw.ElapsedTicks;
            w.SetInput(0, Run(t)); w.Tick(dt);
            double ms = (sw.ElapsedTicks - s0) * 1000.0 / Stopwatch.Frequency;
            if (ms > max) { max = ms; maxTick = t; }
        }
        _o.WriteLine($"max at tick {maxTick}, gen0 GCs {GC.CollectionCount(0) - gc0}");
        double avg = sw.Elapsed.TotalMilliseconds / N;
        byte[] snap = null;
        Snapshot.Save(w); // warm-up
        sw.Restart();
        for (int i = 0; i < 10; i++) snap = Snapshot.Save(w);
        double save = sw.Elapsed.TotalMilliseconds / 10;
        var b = Tut1.Load();
        Snapshot.Restore(b, snap);
        sw.Restart();
        for (int i = 0; i < 10; i++) Snapshot.Restore(b, snap);
        double restore = sw.Elapsed.TotalMilliseconds / 10;
        _o.WriteLine($"step avg {avg:F3} ms, max {max:F3} ms; snapshot {snap.Length / 1024} KB, save {save:F2} ms, restore {restore:F2} ms; actors {w.Actors.Count}");
        Assert.Equal(snap, Snapshot.Save(b));
        Assert.True(avg < 20, "step too slow");
    }

    [SkippableFact]
    public void CompiledAndReflectionSnapshotCodecsAgree()
    {
        var w = Tut1.Load();
        Tut1.Possess(w, Tut1.StartLocation, Tut1.StartYaw);
        ((Mover)w.FindActor("Mover31")).Trigger(null, null);
        for (int t = 0; t < 90; t++) { w.SetInput(0, Run(t)); w.Tick(1f / 60f); }
        var compiled = Snapshot.Save(w);
        bool old = Snapshot.UseCompiledCodecs;
        try
        {
            Snapshot.UseCompiledCodecs = false;
            var reflected = Snapshot.Save(w);
            Assert.Equal(compiled, reflected);
            var b = Tut1.Load();
            Snapshot.Restore(b, reflected);
            Snapshot.UseCompiledCodecs = true;
            Assert.Equal(compiled, Snapshot.Save(b));
        }
        finally { Snapshot.UseCompiledCodecs = old; }
    }
}
