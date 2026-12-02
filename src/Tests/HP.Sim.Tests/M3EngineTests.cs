using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>An AI pawn whose state code walks to a destination / toward a target / turns toward a target.</summary>
public class WalkerPawn : Pawn
{
    public Vector Dest;
    public Actor Goal;
    public int Mode; // 0 MoveTo, 1 MoveToward, 2 TurnToward, 3 StrafeTo
    public long ArrivedTick = -1;

    public WalkerPawn()
    {
        CollisionRadius = 17f;
        CollisionHeight = 40f;
        GroundSpeed = 200f;
        AccelRate = 1024f;
        bCanWalk = true;
        bCanJump = false;
        bIsPlayer = false;
        InitialState = "Walking";
    }

    [State]
    public class Walking : PawnState
    {
        static readonly string[] _labels = { "Begin" };
        public override string[] Labels => _labels;
        public override int Code(Actor a, int pc)
        {
            var self = (WalkerPawn)a;
            switch (pc)
            {
                case 0:
                    switch (self.Mode)
                    {
                        case 0: self.MoveTo(self.Dest); break;
                        case 1: self.MoveToward(self.Goal); break;
                        case 2: self.TurnToward(self.Goal); break;
                        case 3: self.StrafeTo(self.Dest, self.Dest); break;
                    }
                    return 1;
                case 1:
                    self.ArrivedTick = self.XLevel.FrameCount;
                    self.Acceleration = Vector.Zero;
                    return Stop;
            }
            return Stop;
        }
    }
}

/// <summary>M3 §2.1: latent moves, sound events and slot rules, SimHost follow-ups (camera actors, unique names).</summary>
public class M3EngineTests
{
    readonly ITestOutputHelper _o;
    public M3EngineTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static Vector Ahead(float dist)
    {
        double yaw = Tut1.StartYaw * (2 * Math.PI / 65536.0);
        return Tut1.StartLocation + new Vector((float)(Math.Cos(yaw) * dist), (float)(Math.Sin(yaw) * dist), 0f);
    }

    static WalkerPawn SpawnWalker(World w, Vector at, int mode)
    {
        // Harry stands elsewhere (placed start); the walker lands on the entrance hall floor.
        var p = (WalkerPawn)w.SpawnActor(typeof(WalkerPawn), null, Name.None, at + new Vector(0, 0, -2f), new Rotator(0, Tut1.StartYaw, 0), null);
        Assert.NotNull(p);
        p.Mode = mode;
        p.SetPhysics(EPhysics.PHYS_Falling);
        return p;
    }

    [SkippableFact]
    public void LatentMoveToWalksToTheDestinationAndStops()
    {
        var w = Tut1.Load();
        var p = SpawnWalker(w, Tut1.StartLocation, 0);
        p.Dest = Ahead(250f);
        p.GotoState("Walking");
        for (int t = 0; t < 600 && p.ArrivedTick < 0; t++) w.Tick(Dt);
        _o.WriteLine($"arrived t={p.ArrivedTick} at {p.Location}, dest {p.Dest}, physics {p.Physics}, MoveTimer {p.MoveTimer}");
        Assert.True(p.ArrivedTick > 0, "MoveTo never finished");
        var d = p.Dest - p.Location; d.Z = 0;
        Assert.True(d.Size2D() < 16f, "stopped " + d.Size2D() + " from the destination");
        // 250 uu at <= 200 uu/s, reduced speed near the end: at least 1.25 s.
        Assert.InRange(p.ArrivedTick, 75, 400);
        Assert.Equal(EPhysics.PHYS_Walking, p.Physics);
        // Facing the destination (rotateToward): yaw within the 100-unit tolerance band, by physicsRotation.
        Assert.InRange(Math.Abs((p.Rotation.Yaw & 0xffff) - (p.DesiredRotation.Yaw & 0xffff)), 0, 2000);
    }

    [SkippableFact]
    public void LatentMoveTowardFollowsAMovingTargetAndTurnTowardFaces()
    {
        var w = Tut1.Load();
        var goal = new TriggerProbe { ObjectName = "Goal" };
        w.AddLevelActor(goal);
        w.FarMoveActor(goal, Ahead(150f), false, true);
        var p = SpawnWalker(w, Tut1.StartLocation, 1);
        p.Goal = goal;
        p.GotoState("Walking");
        for (int t = 0; t < 30; t++) w.Tick(Dt);
        Assert.Equal(Latent.MoveToward, p.LatentAction);
        w.FarMoveActor(goal, Ahead(260f), false, true); // the target moves on: execPollMoveToward re-aims every tick
        for (int t = 0; t < 600 && p.ArrivedTick < 0; t++) w.Tick(Dt);
        var d = goal.Location - p.Location;
        _o.WriteLine($"MoveToward arrived t={p.ArrivedTick} dist2D {d.Size2D()}");
        Assert.True(p.ArrivedTick > 0);
        Assert.True(d.Size2D() < 16f);

        // TurnToward a target behind: completes once the yaw is within 100 units.
        var q = SpawnWalker(w, Ahead(-60f), 2);
        q.Goal = goal;
        for (int t = 0; t < 30; t++) w.Tick(Dt); // land
        q.GotoState("Walking");
        for (int t = 0; t < 300 && q.ArrivedTick < 0; t++) w.Tick(Dt);
        Assert.True(q.ArrivedTick > 0, "TurnToward never finished");
        var want = (goal.Location - q.Location).Rotation().Yaw & 0xffff;
        int diff = Math.Abs(want - (q.Rotation.Yaw & 0xffff));
        Assert.True(diff < 100 || diff > 0xff9b, $"yaw {q.Rotation.Yaw} want {want}");
    }

    [Fact]
    public void SetMoveTimerAndStopWaiting()
    {
        var p = new WalkerPawn { Physics = EPhysics.PHYS_Walking, GroundSpeed = 200f, DesiredSpeed = 1f };
        p.setMoveTimer(200f);
        Assert.Equal((float)(200.0 * 1.3 / 200.0 + 1.0), p.MoveTimer);
        p.DesiredSpeed = 0f;
        p.setMoveTimer(200f);
        Assert.Equal(0.5f, p.MoveTimer);
        p.Sleep(5f);
        p.StopWaiting();
        Assert.Equal(-1f, p.LatentFloat);
    }

    [Fact]
    public void SoundVoicesFollowTheGalaxySlotRules()
    {
        var v = new SoundVoices(4);
        var here = Vector.Zero;
        int talkA = 7 * 16 + SoundSlot.Talk * 2;
        // A new line on the same actor+slot cuts the old one.
        // Free voices all have priority 0: the scan keeps the last one (<=), as the device does.
        int i1 = v.Play(talkA, "line1", 7, 1f, 0f, 3f, false, here, here, 0.0, out var cut);
        Assert.Equal(3, i1);
        Assert.False(cut.Active);
        int i2 = v.Play(talkA, "line2", 7, 1f, 0f, 3f, false, here, here, 1.0, out cut);
        Assert.Equal(i1, i2);
        Assert.True(cut.Active);
        Assert.Equal("line1", cut.Sound);
        // bNoOverride: the playing one wins.
        Assert.Equal(-1, v.Play(talkA | 1, "line3", 7, 1f, 0f, 3f, false, here, here, 1.5, out _));
        Assert.Equal("line2", v.Voices[i1].Sound);
        // Another slot of the same actor plays alongside.
        Assert.NotEqual(-1, v.Play(7 * 16 + SoundSlot.Misc * 2, "step", 7, 1f, 0f, 0.5f, false, here, here, 1.5, out _));
        // SLOT_None sounds never replace each other (fresh ids).
        int n1 = v.Play(7 * 16, "a", 7, 1f, 0f, 1f, false, here, here, 1.5, out _);
        int n2 = v.Play(7 * 16, "b", 7, 1f, 0f, 1f, false, here, here, 1.5, out cut);
        Assert.NotEqual(n1, n2);
        Assert.False(cut.Active);
        // All 4 voices busy: a quieter (farther) sound cannot steal a louder one.
        Assert.Equal(-1, v.Play(9 * 16 + 2, "far", 9, 0.1f, 1000f, 1f, false, here, new Vector(900, 0, 0), 1.5, out _));
        // Ended voices are freed by Update.
        v.Update(10.0);
        Assert.All(v.Voices, x => Assert.False(x.Active));
        Assert.True(SoundVoices.IsAudible(here, new Vector(1000, 0, 0), 1600f));
        Assert.False(SoundVoices.IsAudible(here, new Vector(1500, 0, 0), 1600f)); // 1500² > 1600²/1.3
    }

    /// <summary>K8: AActor::CheckHearSound's occlusion branch (Engine.dll!0x1040a870) — Peeves' radius-10000 laugh.</summary>
    [Fact]
    public void CheckHearSoundCutsRangeAndVolumeBehindBsp()
    {
        var here = Vector.Zero;
        float v = 1f;
        // In sight: heard up to 10000/sqrt(1.3) = 8771, volume unchanged.
        Assert.True(SoundVoices.CheckHearSound(here, new Vector(8000, 0, 0), 10000f, true, false, ref v));
        Assert.Equal(1f, v);
        Assert.False(SoundVoices.CheckHearSound(here, new Vector(8800, 0, 0), 10000f, true, false, ref v));
        // Behind BSP: volume x0.35, range x sqrt(0.6) (6794 for radius 10000).
        v = 1f;
        Assert.True(SoundVoices.CheckHearSound(here, new Vector(6700, 0, 0), 10000f, false, false, ref v));
        Assert.Equal(0.35f, v, 5);
        v = 1f;
        Assert.False(SoundVoices.CheckHearSound(here, new Vector(6900, 0, 0), 10000f, false, false, ref v));
        // Owned by the hearer: the range stays, the volume is still cut.
        v = 1f;
        Assert.True(SoundVoices.CheckHearSound(here, new Vector(6900, 0, 0), 10000f, false, true, ref v));
        Assert.Equal(0.35f, v, 5);
        // Radius 0 = 1600.
        v = 1f;
        Assert.False(SoundVoices.CheckHearSound(here, new Vector(1500, 0, 0), 0f, true, false, ref v));
    }

    [Fact]
    public void PlaySoundDefaultsAndStopSound()
    {
        var w = new World();
        w.CreateLevelInfo();
        var a = w.AddLevelActor(new TriggerProbe { ObjectName = "S", TransientSoundVolume = 2f, TransientSoundRadius = 500f, TransientSoundPitch = 32f });
        w.Sounds = new SoundTable { Sounds = { ["Pkg.Snd"] = 1.25f } };
        a.PlaySound("Pkg.Snd");
        var e = w.Events[^1];
        Assert.Equal(SimEventKind.PlaySound, e.Kind);
        Assert.Equal(SoundSlot.Misc, e.Slot);
        Assert.Equal(2f, e.A);
        Assert.Equal(0.5f, e.B);
        Assert.Equal(500f, e.C);
        Assert.Equal(1.25f, e.Duration);
        Assert.Equal(a.ActorId * 16 + 2, e.Id);
        a.PlaySound("Pkg.Snd", SoundSlot.Talk, 1f, true);
        Assert.Equal(a.ActorId * 16 + SoundSlot.Talk * 2 + 1, w.Events[^1].Id);
        Assert.True(w.Events[^1].NoOverride);
        int n = w.Events.Count;
        a.PlaySound(ObjRef.None);
        Assert.Equal(n, w.Events.Count);
        a.StopSound(ObjRef.None, SoundSlot.Talk);
        Assert.Equal(SimEventKind.StopSound, w.Events[^1].Kind);
        Assert.Equal(1.25f, a.GetSoundDuration("Pkg.Snd"));
    }

    [SkippableFact]
    public void AddPlayerSkipsEditorCamerasAndSpawnedNamesAreUnique()
    {
        var w = Tut1.Load();
        var host = new SimHost(w);
        Assert.True(host.AddPlayer(0));
        Assert.Equal("harry0", host.PawnOf(0).ObjectName.Text);
        Assert.True(host.AddPlayer(1));
        var p1 = host.PawnOf(1);
        Assert.True(p1.bCoopSpawned);
        Assert.False(SimHost.IsEditorCamera(p1));
        foreach (var a in w.Actors)
            if (SimHost.IsEditorCamera(a)) Assert.True(((PlayerPawn)a).PlayerIndex < 0);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in w.Actors) Assert.True(names.Add(a.ObjectName.Text), "duplicate name " + a.ObjectName);
        // A spawned class whose first names are taken by placed actors skips them.
        var b0 = w.SpawnActor(typeof(TriggerProbe), null, Name.None, Vector.Zero, Rotator.Zero, null);
        Assert.Equal("TriggerProbe0", b0.ObjectName.Text);
        var placed = w.AddLevelActor(new TriggerProbe { ObjectName = "triggerprobe1" });
        var b2 = w.SpawnActor(typeof(TriggerProbe), null, Name.None, Vector.Zero, Rotator.Zero, null);
        Assert.Equal("TriggerProbe2", b2.ObjectName.Text);
    }
}
