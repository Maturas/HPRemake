using HP.Game.HP2;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

[CollectionDefinition("Collider grid configuration", DisableParallelization = true)]
public class ColliderGridConfiguration { }

/// <summary>
/// Owner feedback L1 (H2.md: Grand Staircase performance): the collider grid (HP.Sim Collision/ColliderGrid.cs) must give
/// exactly the plain list scan's results: the same scripted run with the grid on and off is in the same actor states every
/// 100 ticks (HP2 Grandstaircase_hub and Ch1Rictusempra, HP1 Lev_Tut3b and Lev2_HogFront).
/// </summary>
[Collection("Collider grid configuration")]
public class L1ColliderGridTests
{
    readonly ITestOutputHelper _o;
    public L1ColliderGridTests(ITestOutputHelper o) { _o = o; }

    static readonly object _toggle = new object();

    /// <summary>Every live actor's class, placement, motion, state and animation (spawned names carry process-wide
    /// counters, so whole snapshots of two runs in one process differ by name alone).</summary>
    internal static string Summary(World w)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var a in w.Actors)
        {
            if (a == null || a.bDeleteMe) continue;
            sb.Append(a.GetType().Name).Append(' ').Append(a.Location).Append(' ').Append(a.Rotation).Append(' ').Append(a.Velocity)
              .Append(' ').Append(a.Physics).Append(' ').Append(a.GetStateName()).Append(' ').Append(a.AnimSequence).Append(' ')
              .Append(a.AnimFrame.ToString("R")).Append(' ').Append(a.Base?.GetType().Name).Append('\n');
        }
        return sb.ToString();
    }

    static List<string> RunHp2(string map, Dictionary<string, object> travel, int ticks, bool grid, out long queries)
    {
        lock (_toggle)
        {
            World.ColliderGridEnabled = grid;
            try
            {
                var snaps = new List<string>();
                var r = H24TransitionTests.Leg(map, travel, 0, ticks, null, null, (rr, f) =>
                {
                    if (f % 100 == 0) snaps.Add(Summary(rr.World));
                }, f => new List<DeviceInput> { new DeviceInput {
                    aForward = (f / 90) % 3 == 0 ? 1f : 0f, aTurn = (f / 90) % 3 == 1 ? 0.6f : 0f,
                    Buttons = (f % 150 < 3 ? DeviceButtons.Jump : 0) | (f % 200 < 4 ? DeviceButtons.SkipCutScene : 0),
                    Pressed = f % 150 == 0 ? DeviceButtons.Jump : 0 } });
                snaps.Add(Summary(r.World));
                queries = r.World.ColliderGridQueries;
                return snaps;
            }
            finally { World.ColliderGridEnabled = true; }
        }
    }

    [SkippableFact]
    public void GrandStaircaseGridMatchesTheListScan()
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" };
        var off = RunHp2("Grandstaircase_hub", travel, 1500, false, out long q0);
        var on = RunHp2("Grandstaircase_hub", travel, 1500, true, out long q1);
        _o.WriteLine($"snapshots {on.Count}/{off.Count}, grid queries {q1} (off run {q0})");
        Assert.Equal(0, q0);
        Assert.True(q1 > 0, "the grid was used");
        Assert.Equal(off.Count, on.Count);
        for (int i = 0; i < on.Count; i++) Assert.Equal(off[i], on[i]);
    }

    [SkippableTheory]
    [InlineData("Lev_Tut3b")]
    [InlineData("Lev2_HogFront")]
    public void Hp1GridMatchesTheListScan(string map)
    {
        List<string> Run(bool on)
        {
            lock (_toggle)
            {
                World.ColliderGridEnabled = on;
                try
                {
                    var w = HP.Game.HP1.Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), map);
                    w.BeginPlay();
                    var host = new SimHost(w) { PlayerClass = typeof(HP.Game.HP1.HarryPotter.Harry) };
                    host.AddPlayer(0);
                    var snaps = new List<string>();
                    for (int f = 0; f < 2400; f++)
                    {
                        host.Step(host.Tick, new List<DeviceInput> { new DeviceInput {
                            aForward = (f / 90) % 3 == 0 ? 1f : 0f, aTurn = (f / 90) % 3 == 1 ? 0.6f : 0f,
                            Buttons = f % 150 < 3 ? DeviceButtons.Jump : 0, Pressed = f % 150 == 0 ? DeviceButtons.Jump : 0 } });
                        if (f % 100 == 0) snaps.Add(Summary(w));
                    }
                    snaps.Add(Summary(w));
                    return snaps;
                }
                finally { World.ColliderGridEnabled = true; }
            }
        }
        var off = Run(false);
        var on = Run(true);
        Assert.Equal(off.Count, on.Count);
        for (int i = 0; i < on.Count; i++) Assert.Equal(off[i], on[i]);
    }

    [SkippableFact]
    public void Ch1RictusempraGridMatchesTheListScan()
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var off = RunHp2("Ch1Rictusempra", travel, 3000, false, out _);
        var on = RunHp2("Ch1Rictusempra", travel, 3000, true, out long q1);
        Assert.True(q1 > 0, "the grid was used");
        Assert.Equal(off.Count, on.Count);
        for (int i = 0; i < on.Count; i++) Assert.Equal(off[i], on[i]);
    }
}
