using HP.Game.HP3.kwGame;
using Hp3Game = HP.Game.HP3.kwGame.Hp3Game;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.11 round 4 (hp3next): the Hogwarts Express's mobile spawners (kwGame.GenericMobileSpawner /
/// HGame.HPGenericStudentSpawner) and their inline SpawnerData subobjects; the students they spawn walk their routes.
/// </summary>
public class Hp3SpawnerTests
{
    readonly ITestOutputHelper _o;
    public Hp3SpawnerTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Hp3Express_SpawnerDataLoads()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        int n = 0;
        foreach (var s in w.AllActors<GenericMobileSpawner>())
        {
            n++;
            _o.WriteLine($"{s.ObjectName} {s.GetType().Name} mode {s.SpawnMode} max {s.iMaxNumberOfSpawns} t {s.iMinTimeBetweenSpawns}-{s.iMaxTimeBetweenSpawns} finite {s.iFiniteSpawnLimit} state {s.bInCurrentGameState} tag {s.Tag} data {s.SpawnerDataArray.Count}");
            foreach (var d in s.SpawnerDataArray)
                _o.WriteLine($"   {d?.GetType().Name} goodie {d?.GoodieToSpawn?.Name} routes [{(d == null ? "" : string.Join(",", d.RouteNameArray))}] beh {d?.SpawnedActorBehavior} life {d?.MinLifeSpan}-{d?.MaxLifeSpan} seen {d?.bSpawnWhileSeen} far {d?.FarEnoughAwayToSpawn}");
        }
        foreach (var r in w.AllActors<Route>())
            _o.WriteLine($"route {r.ObjectName} '{r.NameOfRoute}' wp [{string.Join(",", r.Waypoints)}] -> {r.wPoints.Count}");
        foreach (var d in w.AllActors<Despawner>())
            _o.WriteLine($"despawner {d.ObjectName} at {d.Location}");
        Assert.True(n > 0);
        var sp = w.AllActors<GenericMobileSpawner>().First();
        Assert.Single(sp.SpawnerDataArray);
        Assert.IsType<HP.Game.HP3.HGame.HPGenericStudentData>(sp.SpawnerDataArray[0]);
        Assert.Equal("Car1Route", sp.SpawnerDataArray[0].RouteNameArray.Single());
        Assert.Equal(3, w.AllActors<Route>().Single().wPoints.Count);
    }

    /// <summary>
    /// The Express's HPGenericStudentSpawner0 (staggered, at most 2, every 3â€“6 s, route Car1Route, life 20â€“25 s): after
    /// the intro the player walks to the corridor; students spawn at the route point nearest the camera out of its view
    /// (bSpawnAtOptimalPointAlongRoute), get a KWAIController in StateRouting, walk from point to point (their distance
    /// travelled grows, goal targets change), and despawn once their life is up and the camera does not see them.
    /// </summary>
    [SkippableFact]
    public void Hp3Express_StudentsSpawnAndWalkTheirRoute()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var spawned = new HashSet<HP.Game.HP3.HGame.HPGenericStudent>();
        var travelled = new Dictionary<HP.Game.HP3.HGame.HPGenericStudent, float>();
        var last = new Dictionary<HP.Game.HP3.HGame.HPGenericStudent, Vector>();
        var goals = new Dictionary<HP.Game.HP3.HGame.HPGenericStudent, HashSet<string>>();
        int despawned = 0;
        var sp = w.AllActors<GenericMobileSpawner>().First();
        for (int i = 0; i < 60 * 150; i++)
        {
            host.Step(host.Tick, null);
            foreach (var s in w.AllActors<HP.Game.HP3.HGame.HPGenericStudent>())
            {
                if (s.SpawnedBy == null) continue;
                if (spawned.Add(s))
                {
                    _o.WriteLine($"t{w.Level.TimeSeconds:0.0} spawned {s.ObjectName} at {s.Location} route {s.RouteName} first {s.FirstStopOnRoute} life {s.fLifeTime} walking {s.bIsWalking} ctrl {s.Controller?.GetType().Name} {s.Controller?.GetStateName()}");
                    travelled[s] = 0f; last[s] = s.Location; goals[s] = new HashSet<string>();
                }
                travelled[s] += (s.Location - last[s]).Size(); last[s] = s.Location;
                if (s.Controller is KWAIController c && c.GoalTarget != null) goals[s].Add(c.GoalTarget.ObjectName.ToString());
            }
            foreach (var s in spawned) if (s.bDeleteMe && last.ContainsKey(s)) { despawned++; _o.WriteLine($"t{w.Level.TimeSeconds:0.0} despawned {s.ObjectName} hair {s.HairActor?.bDeleteMe} state {s.GetStateName()} by {s.SpawnedBy?.ObjectName} after {travelled[s]:0} uu, goals {string.Join(",", goals[s])}"); last.Remove(s); }
        }
        _o.WriteLine($"spawned {spawned.Count}, despawned {despawned}, alive {sp.iCurrentNumberOfSpawns} list {string.Join(",", sp.SpawnedMobile.Select(a => a?.ObjectName + ":" + a?.bDeleteMe))} mode {sp.SpawnMode} next {sp.fTimeSinceLastSpawn}");
        foreach (var s in spawned.Where(s => !s.bDeleteMe))
            _o.WriteLine($"{s.ObjectName} at {s.Location} travelled {travelled[s]:0} goals {string.Join(",", goals[s])} state {s.Controller?.GetStateName()}");
        var dd = w.AllActors<DespawnDelegate>().FirstOrDefault();
        _o.WriteLine($"spawn test: {Hp3Game.DespawnDel(w)?.ObjectName} {w.Level.Spawn(typeof(DespawnDelegate))?.ObjectName}");
        _o.WriteLine($"despawn delegate {dd?.ObjectName}: " + (dd == null ? "" : string.Join("; ", dd.DespawnInfos.Select(d => $"{d.Key?.ObjectName} {d.Value:0.0} stage {d.iSeenPawnStage} safe {d.Key?.SafeForDespawn()} desp {d.Key?.bDespawnable}"))));
        Assert.True(spawned.Count >= 2, "students spawned");
        Assert.Contains(spawned, s => travelled[s] > 300f && goals[s].Count >= 2);
        Assert.True(sp.iCurrentNumberOfSpawns <= sp.iMaxNumberOfSpawns);
    }
}
