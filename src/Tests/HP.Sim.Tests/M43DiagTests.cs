using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using HP.Game.HP1.Hub3;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>Manual diagnostics for M4.3 (skipped unless HP_DIAG is set).</summary>
public class M43DiagTests
{
    readonly ITestOutputHelper _o;
    public M43DiagTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Prints the bathroom troll's first throws (object path, state, collision).</summary>
    [SkippableFact]
    public void DiagBathroomThrows()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_DIAG") == null, "manual diagnostic (set HP_DIAG)");
        var w = LoadTut3(out var h, "Lev3_Troll");
        var ron = (BathroomRon)w.FindActor("BathroomRon0");
        var troll = (BathroomTroll)w.FindActor("BathroomTroll0");
        w.FarMoveActor(ron, w.FindActor("CutMark52").Location + new Vector(0, 0, 10f), false, false);
        w.FarMoveActor(h, w.FindActor("CutMark19").Location + new Vector(0, 0, 10f), false, false);
        Run(w, 30);
        ron.Trigger(h, h);
        ((BossEncounterTrigger)w.FindActor("BossEncounterTrigger1")).Trigger(h, h);
        _o.WriteLine($"troll {troll.Location} r {troll.CollisionRadius} h {troll.CollisionHeight} weaponloc {troll.WeaponLoc} harry {h.Location} ron {ron.Location}");
        BaseToiletObject last = null;
        for (int t = 0; t < 60 * 12; t++)
        {
            Run(w, 1);
            var o = troll.ThrownObject;
            if (o == null || o == last) continue;
            if (t % 6 == 0 || o.bDeleteMe)
                _o.WriteLine($"{t} {troll.AnimSequence} {troll.AnimFrame:F2} obj {o.GetType().Name} {o.GetStateName()} del {o.bDeleteMe} at {o.Location} v {o.Velocity} phys {o.Physics} col {o.bCollideActors}/{o.bBlockActors}/{o.bCollideWorld} r {o.CollisionRadius} wl {troll.WeaponLoc}");
            if (o.bDeleteMe) last = o;
        }
    }
}
