using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>M2 §5: two sims fed the same inputs stay bitwise identical; snapshot round trips are bitwise.</summary>
public class DeterminismTests
{
    /// <summary>Deterministic pseudo-random player input (run, strafe, turn, jumps) from a seed.</summary>
    static InputFrame Input(uint seed, int tick)
    {
        uint h = (uint)tick * 2654435761u ^ seed;
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        int phase = (tick / 90) % 6;
        var f = new InputFrame
        {
            aBaseY = phase == 5 ? 0f : 6000f,
            aStrafe = phase == 2 ? 6000f : (phase == 3 ? -6000f : 0f),
            aBaseX = (h & 0xff) < 40 ? ((h & 0x100) != 0 ? 600f : -600f) : 0f,
            ExecJump = (h % 97) == 0,
        };
        return f;
    }

    static (World w, PlayerPawn h) Start()
    {
        var w = Tut1.Load();
        var h = Tut1.Possess(w, Tut1.StartLocation, Tut1.StartYaw);
        return (w, h);
    }

    [SkippableFact]
    public void TwoWorldsSameInputs10000TicksBitwiseEqual()
    {
        var (a, _) = Start();
        var (b, _) = Start();
        Assert.Equal(Snapshot.Save(a), Snapshot.Save(b));
        const float dt = 1f / 60f;
        for (int t = 0; t < 10000; t++)
        {
            var inp = Input(12345, t);
            a.SetInput(0, inp);
            b.SetInput(0, inp);
            a.Tick(dt);
            b.Tick(dt);
            if (t % 2500 == 2499) Assert.Equal(Snapshot.Save(a), Snapshot.Save(b));
        }
        Assert.Equal(Snapshot.Save(a), Snapshot.Save(b));
        // The run really moved Harry around (not a trivial idle).
        var ha = Tut1.Harry(a);
        Assert.True((ha.Location - Tut1.StartLocation).Size() > 50f);
    }

    [SkippableFact]
    public void SnapshotRoundTripOnTut1IsBitwiseAndResumesIdentically()
    {
        var (a, _) = Start();
        const float dt = 1f / 60f;
        for (int t = 0; t < 600; t++) { a.SetInput(0, Input(7, t)); a.Tick(dt); }
        var s = Snapshot.Save(a);

        // Restore into a fresh world of the same level.
        var b = Tut1.Load();
        Snapshot.Restore(b, s);
        Assert.Equal(s, Snapshot.Save(b));

        for (int t = 600; t < 1800; t++)
        {
            var inp = Input(7, t);
            a.SetInput(0, inp); b.SetInput(0, inp);
            a.Tick(dt); b.Tick(dt);
        }
        Assert.Equal(Snapshot.Save(a), Snapshot.Save(b));
    }
}
