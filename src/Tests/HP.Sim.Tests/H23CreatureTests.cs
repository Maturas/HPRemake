using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.3: hgame.CreatureGenerator + the HPawn patrol-point walk (PrivetDr's Diagon Alley crowd), against the golden
/// privetdr_intro (work\ref\hp2\traces\h2_2): the three generators spawn on tick 2 (first Tick, fWaitTime 0).
/// </summary>
public class H23CreatureTests
{
    readonly ITestOutputHelper _o;
    public H23CreatureTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void PrivetDrGeneratorsSpawnWalkingStudents()
    {
        var seen = new Dictionary<Actor, int>();
        var log = new List<string>();
        var r = H22FlowTests.Play("PrivetDr", null, 1200, each: (run, t) =>
        {
            int frame = t + 1;
            foreach (var a in run.World.AllActors<HChar>())
                if (!seen.ContainsKey(a) && a.ePatrolType == HPawn.enumPatrolType.PATROLTYPE_PATROL_POINTS && !a.firstPatrolPointObjectName.IsNone && frame > 1)
                { seen[a] = frame; log.Add($"{frame} spawn {a.GetType().Name} {a.Location} {a.GetStateName()}"); }
            foreach (var kv in seen.ToList())
                if (kv.Key.bDeleteMe && kv.Value > 0) { log.Add($"{frame} destroy {kv.Key.GetType().Name}"); seen[kv.Key] = -1; }
        });
        foreach (var l in log) _o.WriteLine(l);
        var gens = r.World.AllActors<CreatureGenerator>().ToList();
        foreach (var g in gens) _o.WriteLine($"{g.ObjectName} n={g.NumCreatures} wait={g.fWaitTime} first={g.FirstPP?.ObjectName} bases={g.HowManyBaseCreatures} off={g.bOff}");
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("Patrol") || k.Key.Contains("patrol") || k.Key.Contains("Creature"))) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.Equal(3, gens.Count);
        Assert.Equal(3, log.Count(l => l.StartsWith("2 spawn")));
        // The spawned students walk (patrol moveLoop) instead of standing at the first point.
        var moved = seen.Keys.Where(a => !a.bDeleteMe).ToList();
        Assert.Contains(moved, a => a.IsInState("patrol") && a.Velocity.Size2D() > 0f);
    }
}
