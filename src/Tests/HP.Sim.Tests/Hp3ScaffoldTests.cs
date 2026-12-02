using System.Reflection;
using HP.Game.HP3;
using HP.Scaffold;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.0 step 2: HP.Scaffold --game hp3 is deterministic and matches src/Lib/HP.Game.HP3/Generated; every generated
/// HP3 actor class builds a valid HP.Sim state table. Skips without HP3\.
/// </summary>
public class Hp3ScaffoldTests
{
    readonly ITestOutputHelper _o;
    public Hp3ScaffoldTests(ITestOutputHelper o) { _o = o; }

    static readonly Lazy<ClassRegistry> _reg = new(() => ClassRegistry.Load(TestData.RequireHP3()));
    public static ClassRegistry Registry() { TestData.RequireHP3(); return _reg.Value; }

    static string Lib(string sub) => Path.Combine(TestData.RepoRoot, "src", "Lib", "HP.Game.HP3", sub);

    [SkippableFact]
    public void Hp3RegenerationIsDeterministicAndMatchesTheTree()
    {
        var reg = Registry();
        GeneratorStats stats = null;
        SortedDictionary<string, string> Gen()
        {
            var g = new Generator(reg, PortedIndex.Scan(Lib("Ported")), new SimModel(typeof(World).Assembly), GameId.HP3);
            var f = g.Generate();
            stats = g.Stats;
            return f;
        }
        var a = Gen();
        var b = Gen();
        _o.WriteLine(stats.ToString());
        Assert.Equal(a.Keys, b.Keys);
        foreach (var k in a.Keys) Assert.True(a[k] == b[k], "differs between two runs: " + k);
        // HGame 675 + kwGame 297 + GamePlay 217 + AmbientCreatures 23 + Decorations 6 (docs/analysis/HP3.md §2).
        Assert.Equal(1218, stats.GameClasses);
        var diffs = HP.Scaffold.Program.Compare(Lib("Generated"), a);
        Assert.True(diffs.Count == 0, "HP.Game.HP3/Generated is stale, rerun HP.Scaffold --game hp3: " + string.Join(", ", diffs.Take(10)));
    }

    /// <summary>H3.0 step 4: an HP3 (UE2) map loads its actor list with the HP3 classes, steps and round-trips a snapshot
    /// (full run: HP.Coverage --game hp3 → docs/reports/hp3-coverage.md). BSP since H3.1; no static-mesh/terrain collision yet.</summary>
    [SkippableFact]
    public void Hp3InfirmaryMapSmokes()
    {
        var reg = Registry();
        var r = HP.Coverage.MapSmoke.Run(TestData.RequireHP3(), reg, "HP3_Infirmary", new HP.Coverage.SmokeOptions { Ticks = 120 });
        _o.WriteLine($"placed {r.PlacedActors}, unported reached {r.Unported.Count}, error {r.Error}, snapshot {r.SnapshotError}");
        Assert.True(r.Ok, r.Error ?? r.SnapshotError);
        Assert.Equal(120, r.TicksRun);
        Assert.True(r.PlacedActors > 100);
        // H3.1: the UE2 BSP is loaded, so the joined player lands on the level geometry instead of falling.
        Assert.Equal("PHYS_Walking", r.PlayerPhysics);
        Assert.True(r.PlayerOverBsp);
    }

    /// <summary>H3.1 load-every-map smoke: all 34 HP3 maps load with their UE2 BSP (and brush models), begin play and
    /// step 240 ticks without an exception; the full 600-tick run with snapshots is HP.Coverage --game hp3.</summary>
    [SkippableFact]
    public void Hp3EveryMapLoadsWithBspAndSteps()
    {
        var reg = Registry();
        var game = TestData.RequireHP3();
        int maps = 0, onFloor = 0, main = 0;
        var floors = new SortedDictionary<string, int>();
        var notOnFloor = new List<string>();
        foreach (var map in HP.Coverage.Hp3Report.AllMaps(game))
        {
            var w = HP.Game.HP3.Hp3Classes.LoadLevel(game, reg, map, cutScenes: false);
            Assert.True(w.Model != null && w.Model.Nodes.Length > 0, map + ": no BSP");
            var r = HP.Coverage.MapSmoke.Run(game, reg, map, new HP.Coverage.SmokeOptions { Ticks = 240, SnapshotCheck = false });
            Assert.True(r.Ok, map + ": " + r.Error);
            if (r.PlayerJoin == "main") main++;
            if (r.PlayerOnFloor) { onFloor++; floors[r.PlayerFloor] = floors.GetValueOrDefault(r.PlayerFloor) + 1; }
            else notOnFloor.Add($"{map} ({r.PlayerNotOnFloorWhy})");
            maps++;
        }
        _o.WriteLine($"{maps} maps, player on a floor after 240 ticks in {onFloor} ({string.Join(", ", floors.Select(kv => kv.Key + " " + kv.Value))}), main pawn joined in {main}; not: {string.Join(", ", notOnFloor)}");
        Assert.Equal(34, maps);
        // H3.1b: the player stands on BSP, a static mesh or terrain on 32 maps (H3.1a: 30/34, BSP only, HP1 rules). The
        // other two are the data: FA2Hermione's harry (the bIsMainPlayer pawn KWGame.Login takes) is parked inside solid
        // BSP — the exam switches control to Hermione by script (H3.2) — and Final's harry is placed bMovable=False.
        Assert.Equal(new[] { "HP3_FA2Hermione (outside the world (BSP zone 0))", "HP3_Final (immovable (bMovable False))" }, notOnFloor.ToArray());
        Assert.Equal(32, onFloor);
        Assert.Equal(33, main);   // every map but Entry has harry with bIsMainPlayer
    }

    /// <summary>UE2 enum values map by name, not by number (EPhysics is renumbered: UE2 8 = PHYS_MovingBrush).</summary>
    [SkippableFact]
    public void Hp3MoversKeepUe2PhysicsByName()
    {
        var reg = Registry();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(TestData.RequireHP3(), reg, "HP3_Infirmary", cutScenes: false);
        Assert.True(w.IsUE2);
        Assert.False(w.IsKwV79);
        foreach (var m in w.Actors.OfType<Mover>())
            Assert.NotEqual(EPhysics.PHYS_Interpolating, m.Physics);
    }

    [Fact]
    public void AllHp3ActorClassesConstruct()
    {
        int n = 0;
        var errors = new List<string>();
        foreach (var t in typeof(Hp3Classes).Assembly.GetTypes())
        {
            if (!typeof(Actor).IsAssignableFrom(t) || t.IsAbstract || t.IsNested) continue;
            try { Activator.CreateInstance(t); n++; }
            catch (TargetInvocationException e) { errors.Add(t.FullName + ": " + e.InnerException?.Message); }
        }
        _o.WriteLine($"{n} HP3 actor classes constructed");
        Assert.Empty(errors);
        // 909 (2026-11-13); 899 since H3.1b (Controller, PlayerController, AIController, Volume, PhysicsVolume,
        // BlockingVolume … are HP.Sim's KW-UE2 classes now); many HP3 classes are Objects (ACTION_*, GUI pages).
        Assert.True(n >= 890, n.ToString());
    }
}
