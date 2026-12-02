using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>BSP collision on the real Lev_Tut1 (UModel::LineCheck / PointCheck ports).</summary>
public class CollisionTests
{
    static readonly Vector HarryExtent = new(15f, 15f, 42f);

    [SkippableFact]
    public void HarryStartPositionIsFreeAndStandsOnTheFloor()
    {
        var w = Tut1.Load();
        var p = Tut1.StartLocation;
        var r = CheckResult.NoHit;
        Assert.True(w.Model.PointCheck(ref r, null, p, HarryExtent, 0), $"start blocked: {r}");
        // Floor below: trace the cylinder 10 units down; the trace says Harry rests at Z = -291.5.
        r = CheckResult.NoHit;
        bool free = w.Model.LineCheck(ref r, null, p - new Vector(0, 0, 10), p, HarryExtent, 0);
        Assert.False(free);
        Assert.True(r.Normal.Z > 0.99f, r.ToString());
        Assert.InRange(r.Location.Z, p.Z - 2.6f, p.Z - 1.8f); // UE1 keeps pawns 1.9..2.4 above the floor
    }

    [SkippableFact]
    public void ZeroExtentLineFindsFloorUnderHarry()
    {
        var w = Tut1.Load();
        var p = Tut1.StartLocation;
        var r = CheckResult.NoHit;
        Assert.False(w.Model.LineCheck(ref r, null, p - new Vector(0, 0, 200), p, Vector.Zero, 0));
        // Feet at -291.5 - 42 = -333.5; floor ~2 units below.
        Assert.InRange(r.Location.Z, -336f, -333f);
        Assert.True(r.Normal.Z > 0.99f);
    }

    [SkippableFact]
    public void LineThroughAWallIsBlockedAndOpenSpaceIsNot()
    {
        var w = Tut1.Load();
        var p = Tut1.StartLocation;
        // Long horizontal rays in 16 directions from Harry's chest: the room is closed, every ray must hit.
        int hits = 0;
        for (int i = 0; i < 16; i++)
        {
            var dir = new Rotator(0, i * 4096, 0).Vector();
            var r = CheckResult.NoHit;
            if (!w.Model.LineCheck(ref r, null, p + dir * 20000f, p, Vector.Zero, 0)) hits++;
        }
        Assert.Equal(16, hits);
        // A short ray along the run direction is free (Harry runs 120 units that way in the trace).
        var fwd = new Rotator(0, Tut1.StartYaw, 0).Vector();
        var r2 = CheckResult.NoHit;
        Assert.True(w.Model.LineCheck(ref r2, null, p + fwd * 60f, p, HarryExtent, 0), r2.ToString());
    }

    [SkippableFact]
    public void PointInsideSolidIsBlockedAndPushedOut()
    {
        var w = Tut1.Load();
        var p = Tut1.StartLocation - new Vector(0, 0, 20); // centre 20 below: feet 20 into the floor, pushed back up (deeper points have no positive plane and no push-out normal)
        var r = CheckResult.NoHit;
        Assert.False(w.Model.PointCheck(ref r, null, p, HarryExtent, 0));
        Assert.True(r.Normal.Z > 0.5f, r.ToString());
        Assert.True(r.Location.Z > p.Z, r.ToString());
    }

    [SkippableFact]
    public void ZonesResolveToZoneInfoActors()
    {
        var w = Tut1.Load();
        var h = Tut1.Harry(w);
        Assert.NotNull(h.Region.Zone);
        Assert.Equal(-512f, h.Region.Zone.ZoneGravity.Z);
        Assert.Equal(8f, h.Region.Zone.ZoneGroundFriction);
    }

    [Fact]
    public void CylinderLineCheckHitsFromOutside()
    {
        var w = new World { LevelId = "t" };
        w.CreateLevelInfo();
        var a = w.AddLevelActor(new TestActor());
        a.Location = new Vector(100, 0, 0);
        a.CollisionRadius = 20; a.CollisionHeight = 30;
        var r = CheckResult.NoHit;
        Assert.False(World.CylinderLineCheck(a, ref r, new Vector(200, 0, 0), Vector.Zero, new Vector(10, 10, 10)));
        Assert.Equal(-1f, r.Normal.X, 5);
        Assert.InRange(r.Location.X, 69f, 71f);
        r = CheckResult.NoHit;
        Assert.True(World.CylinderLineCheck(a, ref r, new Vector(200, 100, 0), new Vector(0, 100, 0), new Vector(10, 10, 10)));
    }
}
