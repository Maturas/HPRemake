using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>M3 §2.1: Engine.Mover keyframes/states, PHYS_MovingBrush, brush transforms, encroachment (Lev_Tut1 doors).</summary>
public class M3MoverTests
{
    readonly ITestOutputHelper _o;
    public M3MoverTests(ITestOutputHelper o) { _o = o; }

    const float Dt = 1f / 60f;

    static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Tick(Dt); }

    [SkippableFact]
    public void Tut1MoversLoadWithKeyframesAndStates()
    {
        var w = Tut1.Load();
        var d = (Mover)w.FindActor("Mover31");
        Assert.Equal("TriggerToggle", d.GetStateName().Text);
        Assert.Equal(new Rotator(0, -16384, 0), d.KeyRot[1]);
        Assert.Equal(2f, d.MoveTime);
        Assert.Equal(new Vector(56, -2080, 68), d.BasePos);
        Assert.Equal(new Vector(31.996094f, 8f, 76f), d.PrePivot);
        Assert.Equal("HPSounds.Hub1_sfx.wood_door_open2", d.OpeningSound.Path);
        Assert.NotNull(d.BrushModel);
        // Return group: both D1stA leaves share the tag, the first one leads.
        var d2 = (Mover)w.FindActor("Mover59");
        Assert.Same(d2.Leader, d.Leader);
        // Untagged default-state movers (Mover40/41) start in BumpOpenTimed.
        Assert.Equal("BumpOpenTimed", ((Mover)w.FindActor("Mover40")).GetStateName().Text);
        foreach (var m in w.AllActors<Mover>())
            _o.WriteLine($"{m.ObjectName} state={m.GetStateName()} key={m.KeyNum} rot={m.Rotation} loc={m.Location} keyrot1={m.KeyRot[1]} keypos1={m.KeyPos[1]} glide={m.MoverGlideType} enc={m.MoverEncroachType}");
    }

    [SkippableFact]
    public void TriggeredDoorOpensAlongTheGlideCurveAndCloses()
    {
        var w = Tut1.Load();
        var d = (Mover)w.FindActor("Mover31");
        var closed = d.Rotation;
        w.Tick(Dt); // the first frame after a load ticks no actor (World.BeginPlay first-frame rule)
        d.Trigger(null, null);
        w.Tick(Dt);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.PlaySound && e.Source == d && e.Asset == "HPSounds.Hub1_sfx.wood_door_open2" && e.Slot == SoundSlot.None);
        Assert.True(d.bInterpolating);
        Assert.Equal(1, d.KeyNum);
        // Half way (MoveTime 2 s = 120 ticks): MV_GlideByTime 3a²-2a³ at a = 0.5 is 0.5 → yaw half of -16384.
        Run(w, 59);
        Assert.InRange(d.Rotation.Yaw - closed.Yaw, -8192 - 200, -8192 + 200);
        Run(w, 65);
        Assert.False(d.bInterpolating);
        Assert.Equal(closed.Yaw - 16384, d.Rotation.Yaw);
        Assert.Equal(1, d.PrevKeyNum);
        // Toggle back.
        d.Trigger(null, null);
        Run(w, 125);
        Assert.Equal(closed, d.Rotation);
        Assert.Equal(0, d.KeyNum);
    }

    [SkippableFact]
    public void SlidingMoverMovesItsBrushAndCollisionFollows()
    {
        var w = Tut1.Load();
        var m = (Mover)w.FindActor("Mover35"); // FGsec2: KeyPos[1] = (-128,-8,0), MoveTime 2
        var start = m.Location;
        // The local pivot (PrePivot) maps to the actor's Location through ToWorld.
        var pivot = CoordsOps.TransformPointBy(m.PrePivot, m.ToWorld());
        Assert.True((pivot - start).Size() < 0.01f, $"pivot {pivot} location {start}");
        m.Trigger(null, null);
        Run(w, 130);
        Assert.False(m.bInterpolating);
        var moved = m.Location - start;
        var key = m.KeyPos[1];
        Assert.True((moved - key).Size() < 0.01f, $"moved {moved} key {key}");
        // The opened slab is found at its new place: a point inside it now, outside it before.
        var c = m.ToWorld();
        Vector inside = default; bool found = false;
        for (int i = -20; i <= 20 && !found; i++)
            for (int j = -20; j <= 20 && !found; j++)
            {
                var p = m.Location + new Vector(i * 4f + 0.37f, j * 4f - 0.21f, 0.13f);
                var r = CheckResult.NoHit;
                if (!m.BrushModel.PointCheck(ref r, m, p, Vector.Zero, 0, c)) { inside = p; found = true; }
            }
        Assert.True(found);
        // Translation only: the same point shifted back by the key offset is inside the slab at its closed pose.
        var r0 = CheckResult.NoHit;
        Assert.False(m.BrushModel.PointCheck(ref r0, m, inside - moved, Vector.Zero, 0, m.ToWorldAt(start, m.Rotation)));
    }

    /// <summary>ABrush::ToLocal equivalent for tests: Unit / -PrePivot / Rotation / Location (identity scales).</summary>
    static Coords InverseOf(Brush b)
    {
        // World point P → local: R^T (P - Location) + PrePivot.
        var r = Coords.FromRotation(b.Rotation);
        return new Coords { Origin = b.Location - (r.XAxis * b.PrePivot.X + r.YAxis * b.PrePivot.Y + r.ZAxis * b.PrePivot.Z), XAxis = r.XAxis, YAxis = r.YAxis, ZAxis = r.ZAxis };
    }

    [SkippableFact]
    public void RotatedBrushPointChecksMatchTheLocalModel()
    {
        var w = Tut1.Load();
        foreach (var name in new[] { "Mover31", "Mover59", "Mover33", "Mover58" })
        {
            var d = (Mover)w.FindActor(name);
            var toWorld = d.ToWorld();
            var inv = InverseOf(d);
            int inside = 0;
            for (int i = -6; i <= 6; i++)
                for (int j = -6; j <= 6; j++)
                    for (int k = -6; k <= 6; k++)
                    {
                        var p = d.Location + new Vector(i * 13.3f + 0.37f, j * 13.3f - 0.21f, k * 13.3f + 0.13f); // off the brush planes
                        var local = CoordsOps.TransformPointBy(p, inv);
                        var r1 = CheckResult.NoHit; var r2 = CheckResult.NoHit;
                        bool a = d.BrushModel.PointCheck(ref r1, d, p, Vector.Zero, 0, toWorld);
                        bool b = d.BrushModel.PointCheck(ref r2, d, local, Vector.Zero, 0, null);
                        Assert.Equal(b, a);
                        if (!a) inside++;
                    }
            _o.WriteLine($"{name}: {inside} of 2197 sample points inside the door brush");
            Assert.True(inside > 0, name + " has no solid inside");
        }
    }

    [SkippableFact]
    public void DoorCollisionFollowsItsRotation()
    {
        var w = Tut1.Load();
        var d = (Mover)w.FindActor("Mover31");
        // A point inside the closed door leaf.
        Vector inside = default;
        bool found = false;
        var toWorld = d.ToWorld();
        for (int i = -10; i <= 10 && !found; i++)
            for (int j = -10; j <= 10 && !found; j++)
            {
                var p = d.Location + new Vector(i * 6f + 0.37f, j * 6f - 0.21f, -37.3f); // off the brush planes
                var r = CheckResult.NoHit;
                if (!d.BrushModel.PointCheck(ref r, d, p, Vector.Zero, 0, toWorld)) { inside = p; found = true; }
            }
        Assert.True(found);
        // A short world trace through that point is blocked by the mover while closed.
        var hits = w.MultiLineCheck(inside + new Vector(0, 0, 10), inside + new Vector(0, 0, -10), Vector.Zero, true, null);
        Assert.Contains(hits, h => h.Actor == d);
        d.Trigger(null, null);
        Run(w, 130);
        Assert.False(d.bInterpolating);
        var r2 = CheckResult.NoHit;
        bool freeNow = d.BrushModel.PointCheck(ref r2, d, inside, Vector.Zero, 0, d.ToWorld());
        _o.WriteLine($"inside {inside} free after opening: {freeNow}");
        Assert.True(freeNow, "the point inside the closed leaf should be free once the door swung 90°");
    }

    [SkippableFact]
    public void PawnInTheSwingMakesAReturnWhenEncroachDoorReverse()
    {
        var w = Tut1.Load();
        var d = (Mover)w.FindActor("Mover31");
        Assert.Equal(Mover.EMoverEncroachType.ME_ReturnWhenEncroach, d.MoverEncroachType);
        // Find where the leaf will be half open: sample the brush at the 45° pose and park Harry there.
        var half = d.Rotation; half.Yaw -= 8192;
        var c = d.ToWorldAt(d.Location, half);
        Vector spot = default; bool found = false;
        var ext = new Vector(15, 15, 42);
        for (int i = -12; i <= 12 && !found; i++)
            for (int j = -12; j <= 12 && !found; j++)
            {
                var p = d.Location + new Vector(i * 5f, j * 5f, 0f);
                var r = CheckResult.NoHit;
                var rc = CheckResult.NoHit;
                if (!d.BrushModel.PointCheck(ref r, d, p, ext, 0, c) && d.BrushModel.PointCheck(ref rc, d, p, ext, 0, d.ToWorld())
                    && w.Model.PointCheck(ref rc, null, p, ext, 0)) { spot = p; found = true; }
            }
        Assert.True(found, "no free spot in the door's swing");
        var h = Tut1.Harry(w);
        w.FarMoveActor(h, spot, false, true);
        h.SetPhysics(EPhysics.PHYS_None);
        var closedYaw = d.Rotation.Yaw;
        d.Trigger(null, null);
        bool reversed = false;
        for (int t = 0; t < 300; t++)
        {
            w.Tick(Dt);
            if (d.KeyNum == 0 && d.PrevKeyNum == 1) reversed = true;
        }
        _o.WriteLine($"harry {h.Location} spot {spot} door yaw {d.Rotation.Yaw} closed {closedYaw} key {d.KeyNum}");
        Assert.True(reversed, "door did not return");
        Assert.Equal(closedYaw, d.Rotation.Yaw);
    }

    [SkippableFact]
    public void MoverMidMoveSnapshotResumesIdentically()
    {
        var a = Tut1.Load();
        ((Mover)a.FindActor("Mover31")).Trigger(null, null);
        ((Mover)a.FindActor("Mover35")).Trigger(null, null);
        Run(a, 37);
        var s = Snapshot.Save(a);
        var b = Tut1.Load();
        Snapshot.Restore(b, s);
        Assert.Equal(s, Snapshot.Save(b));
        Run(a, 150); Run(b, 150);
        Assert.Equal(Snapshot.Save(a), Snapshot.Save(b));
    }
}
