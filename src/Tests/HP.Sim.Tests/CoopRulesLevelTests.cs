using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;

namespace HP.Sim.Tests;

/// <summary>Co-op rules (C1–C3) on Lev_Tut3 / Lev_Tut3b: a scripted walk with partners in the way, a level exit.</summary>
public partial class CoopRulesTests
{
    static SimHost LoadAfterStart(string map, int players)
    {
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), map);
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s));
        var h1 = (baseHarry)host.PawnOf(0);
        for (int t = 0; t < 60 * 120 && (t < 30 || CutMode(h1) || w.AllActors<CutScene>().Any(c => c.bPlaying)); t++) StepWorld(w, false);
        for (int i = 0; i < 30; i++) StepWorld(w, false);
        return host;
    }

    /// <summary>Puts player 1 just outside a touch cut scene's cylinder (on a side inside the world), then walks him in.</summary>
    static void WalkInto(World w, baseHarry h, CutScene cs)
    {
        float d = cs.CollisionRadius + h.CollisionRadius + 5f;
        foreach (var off in new[] { new Vector(d, 0f, 0f), new Vector(-d, 0f, 0f), new Vector(0f, d, 0f), new Vector(0f, -d, 0f) })
        {
            if (w.Model.PointRegion(w.Level, cs.Location + off).ZoneNumber == 0) continue;
            if (!w.FarMoveActor(h, cs.Location + off, false, true)) continue;
            h.MoveSmooth(-off * 0.5f);
            return;
        }
        Assert.Fail("no way into " + cs.ObjectName);
    }

    /// <summary>
    /// Lev_Tut3 CutScene56 (Hermione at the mirror: Harry walks to two marks) with three players, the partners standing
    /// between Harry and the scene's centre: the scene starts when the party is at its volume, the partners vanish for
    /// the whole scene and player 1's scripted walk is bit-identical, tick for tick, to the same scene played alone;
    /// afterwards both stand beside him.
    /// </summary>
    [SkippableFact]
    public void MidLevelCutSceneWalkIsNotBlockedByPartners()
    {
        var snap = LoadAfterStart("Lev_Tut3", 3).Snapshot();

        List<Vector> Run(bool coop, out int ticks, out SimHost host)
        {
            var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut3");
            w.BeginPlay();
            host = MapSmoke.Host(w);
            host.Restore(snap);
            if (!coop) { host.RemovePlayer(2); host.RemovePlayer(1); }
            var h1 = (baseHarry)host.PawnOf(0);
            var cs = (CutScene)w.FindActor("CutScene56");
            WalkInto(w, h1, cs);
            if (coop)
            {
                var dir = cs.Location - h1.Location; dir.Z = 0f; dir = dir * (1f / dir.Size2D());
                foreach (int s in new[] { 1, 2 })
                {
                    var p = (baseHarry)host.PawnOf(s);
                    var spot = h1.Location + dir * (40f * s);
                    Assert.True(w.FarMoveActor(p, spot, false, false), $"partner {s} fits at {spot}");
                    p.Velocity = p.Acceleration = Vector.Zero;
                }
            }
            var path = new List<Vector>();
            ticks = 0;
            for (int t = 0; t < 3 && !cs.bPlaying; t++) StepWorld(w, false);
            Assert.True(cs.bPlaying, $"{(coop ? 3 : 1)}p: CutScene56 started");
            for (; ticks < 60 * 90 && cs.bPlaying; ticks++)
            {
                StepWorld(w, CutMode(h1));   // partners push while hidden (ignored), then stand
                path.Add(h1.Location);
                if (coop && CutMode(h1))
                    foreach (int s in new[] { 1, 2 })
                    {
                        var p = (baseHarry)host.PawnOf(s);
                        Assert.True(p.bHidden && !p.bCollideActors, $"tick {ticks}: partner {s} visible or colliding");
                    }
            }
            for (int t = 0; t < 3; t++) StepWorld(w, false);
            return path;
        }

        var solo = Run(false, out int soloTicks, out _);
        var coopPath = Run(true, out int coopTicks, out var host3);
        float walked = 0f;
        for (int i = 1; i < solo.Count; i++) walked += (solo[i] - solo[i - 1]).Size2D();
        int diff = 0;
        for (int i = 0; i < Math.Min(solo.Count, coopPath.Count); i++) if (solo[i] != coopPath[i]) diff++;
        _o.WriteLine($"CutScene56: solo {soloTicks} ticks, 3 players {coopTicks} ticks; Harry walked {walked:0} uu; positions differ on {diff} ticks");
        Assert.True(walked > 50f);
        Assert.Equal(soloTicks, coopTicks);
        Assert.Equal(0, diff);
        var lead = (baseHarry)host3.PawnOf(0);
        AssertBeside(lead, (baseHarry)host3.PawnOf(1), _o, "after CutScene56");
        AssertBeside(lead, (baseHarry)host3.PawnOf(2), _o, "after CutScene56");
    }

    /// <summary>
    /// Lev_Tut3b's exit (CutScene8: Harry walks off, CHANGELEVEL Lev2_HogFront): with three players it does not start
    /// while one player is missing (the touch is held); it starts when the last one arrives and the level changes. With
    /// one player it starts at once (as the original).
    /// </summary>
    [SkippableFact]
    public void LevelExitWaitsForTheWholeParty()
    {
        foreach (int players in new[] { 1, 3 })
        {
            var host = LoadAfterStart("Lev_Tut3b", players);
            var w = host.World;
            var h1 = (baseHarry)host.PawnOf(0);
            var exit = (CutScene)w.FindActor("CutScene8");
            Assert.True(exit.bCanPlay && !exit.bPlaying);
            WalkInto(w, h1, exit);
            if (players == 3)
            {
                var h2 = (baseHarry)host.PawnOf(1);
                var h3 = (baseHarry)host.PawnOf(2);
                Assert.True(w.FarMoveActor(h2, h1.Location + (exit.Location - h1.Location) * 0.3f, false, false));
                Assert.True((h3.Location - exit.Location).Size2D() > exit.CollisionRadius + h3.CollisionRadius + World.CoopPartyMargin);
                for (int t = 0; t < 120; t++) StepWorld(w, false);
                _o.WriteLine($"3p, player 3 away: exit playing {exit.bPlaying}, travel {Hp1LevelFlow.PendingTravel(w) ?? "none"}");
                Assert.False(exit.bPlaying);
                Assert.Null(Hp1LevelFlow.PendingTravel(w));
                Assert.Contains(exit, w.Level.CoopHeldGates);
                Assert.True(w.FarMoveActor(h3, h1.Location + (exit.Location - h1.Location) * 0.6f, false, false));
            }
            string travel = null;
            int t2 = 0;
            for (; t2 < 60 * 60 && travel == null; t2++) { StepWorld(w, false); travel = Hp1LevelFlow.PendingTravel(w); }
            _o.WriteLine($"{players}p: travel {travel ?? "none"} after {t2} ticks");
            Assert.NotNull(travel);
            Assert.Contains("Lev2_HogFront", travel, StringComparison.OrdinalIgnoreCase);
        }
    }
}
