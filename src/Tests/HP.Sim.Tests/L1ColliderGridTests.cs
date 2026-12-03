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

    static List<string> RunHp2(string map, Dictionary<string, object> travel, int ticks, bool grid, out long queries, bool brushBox = true, bool verify = false)
    {
        lock (_toggle)
        {
            World.ColliderGridEnabled = grid;
            World.BrushBoxBroadPhase = brushBox;
            World.VerifyBrushBox = verify;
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
            finally { World.ColliderGridEnabled = true; World.BrushBoxBroadPhase = true; World.VerifyBrushBox = false; }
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

    /// <summary>
    /// PERF round 2 (docs/milestones/PERF.md): the brush box broad phase (brushes skipped when the swept box misses the
    /// box their hits are bounded by, BrushHullBounds) changes no result: with it on, every check it skips is
    /// run anyway and none hits; the same scripted run with it off (grid off too: the plain scan) ends in the same states.
    /// </summary>
    [SkippableTheory]
    [InlineData("Grandstaircase_hub", "GSTATE020", "Entryhall_hub", 1500)]
    [InlineData("Ch1Rictusempra", "GSTATE030", "Grandstaircase_hub", 1500)]
    public void Hp2BrushBoxMatchesTheFullCheck(string map, string state, string prev, int ticks)
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = state, ["PreviousLevelName"] = prev };
        World.BrushBoxMisses = World.BrushBoxSkips = 0;
        var verified = RunHp2(map, travel, ticks, true, out _, true, true);
        long misses = World.BrushBoxMisses, skips = World.BrushBoxSkips;
        var off = RunHp2(map, travel, ticks, false, out _, false);
        var on = RunHp2(map, travel, ticks, true, out _, true);
        _o.WriteLine($"{map}: brush checks skipped {skips}, of them hitting {misses}");
        Assert.True(skips > 0, "the brush box test skipped checks");
        Assert.Equal(0, misses);
        Assert.Equal(off.Count, on.Count);
        for (int i = 0; i < on.Count; i++) { Assert.Equal(off[i], on[i]); Assert.Equal(off[i], verified[i]); }
    }

    /// <summary>
    /// perf3 (the regression the perf2 version of the brush box test caused): every brush of a map is traced by thousands
    /// of random extent and zero-extent lines inside its bounding sphere, in the verification mode (every check the brush
    /// box skips is run anyway); none of the skipped checks may hit. perf2 bounded a brush by its model BoundingBox, but a
    /// mover's open leaf hulls hit far outside it (Adv11aCorridor's pipes: 600 uu) — that changed the H213 corridor,
    /// forest and story runs and Hp3 Ch1. The maps are the ones those runs and the earlier checks crossed.
    /// </summary>
    [SkippableTheory]
    [InlineData(2, "Adv11aCorridor")]
    [InlineData(2, "Adv8Forest")]
    [InlineData(2, "Grandstaircase_hub")]
    [InlineData(2, "Ch1Rictusempra")]
    [InlineData(1, "Lev_Tut3b")]
    [InlineData(1, "Lev2_HogFront")]
    [InlineData(3, "HP3_Ch1CarpeRetractumB")]
    public void BrushBoxSkipsOnlyChecksThatCannotHit(int game, string map)
    {
        lock (_toggle)
        {
            World w;
            if (game == 1) { w = HP.Game.HP1.Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), map); w.BeginPlay(); }
            else if (game == 2) w = H24TransitionTests.Leg(map, new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020" }, 0, 1, null).World;
            else w = Hp3CutSceneTests.Load(map, out _);
            World.BrushBoxBroadPhase = true;
            World.VerifyBrushBox = true;
            World.BrushBoxMisses = World.BrushBoxSkips = 0;
            try
            {
                var rng = new Random(1234);
                var extents = new[] { Vector.Zero, new Vector(1f, 1f, 1f), new Vector(10f, 10f, 10f), new Vector(17f, 17f, 39f), new Vector(25f, 25f, 48f), new Vector(60f, 60f, 60f) };
                int brushes = 0;
                foreach (var a in w.Actors.ToArray())
                {
                    if (a is not Brush || a.bDeleteMe || !a.bCollideActors || a.BrushModel is not HP.Sim.Collision.BspModel bm || bm.Points.Length == 0) continue;
                    brushes++;
                    double far = 0;
                    foreach (var p in bm.Points) far = Math.Max(far, (p - a.PrePivot).Size());
                    far = Math.Min(far + 100.0, 6000.0);
                    for (int i = 0; i < 1500; i++)
                    {
                        Vector R(double s) => new Vector((float)((rng.NextDouble() * 2 - 1) * s), (float)((rng.NextDouble() * 2 - 1) * s), (float)((rng.NextDouble() * 2 - 1) * s));
                        var start = a.Location + R(far);
                        var end = i % 4 == 0 ? start + R(8.0) : start + R(rng.NextDouble() * 600.0);
                        w.MultiLineCheck(end, start, extents[i % extents.Length], true, null);
                    }
                }
                _o.WriteLine($"{map}: {brushes} brushes; brush checks skipped {World.BrushBoxSkips}, of them hitting {World.BrushBoxMisses}");
                Assert.True(World.BrushBoxSkips > 0, "the brush box test skipped checks");
                Assert.Equal(0, World.BrushBoxMisses);
            }
            finally { World.VerifyBrushBox = false; }
        }
    }

    [SkippableTheory]
    [InlineData("Lev_Tut3b")]
    [InlineData("Lev2_HogFront")]
    public void Hp1BrushBoxMatchesTheFullCheck(string map)
    {
        List<string> Run(bool grid, bool brushBox, bool verify)
        {
            lock (_toggle)
            {
                World.ColliderGridEnabled = grid;
                World.BrushBoxBroadPhase = brushBox;
                World.VerifyBrushBox = verify;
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
                finally { World.ColliderGridEnabled = true; World.BrushBoxBroadPhase = true; World.VerifyBrushBox = false; }
            }
        }
        World.BrushBoxMisses = World.BrushBoxSkips = 0;
        var verified = Run(true, true, true);
        long misses = World.BrushBoxMisses, skips = World.BrushBoxSkips;
        var off = Run(false, false, false);
        var on = Run(true, true, false);
        _o.WriteLine($"{map}: brush checks skipped {skips}, of them hitting {misses}");
        Assert.Equal(0, misses);
        Assert.Equal(off.Count, on.Count);
        for (int i = 0; i < on.Count; i++) { Assert.Equal(off[i], on[i]); Assert.Equal(off[i], verified[i]); }
    }
}
