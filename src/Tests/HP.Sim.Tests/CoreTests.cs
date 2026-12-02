using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>Test actor with states, state code (latent Sleep/FinishAnim), timers and events.</summary>
public class TestActor : Actor
{
    public int Ticks, Timers, Touches, Triggers, Begins, Ends, Lands;
    public string Log = "";

    public TestActor() { bCollideActors = true; CollisionRadius = 10; CollisionHeight = 10; }

    public override void Global_Tick(float DeltaTime) { Ticks++; }
    public override void Global_Timer() { Timers++; Log += "T"; }
    public override void Global_Touch(Actor Other) { Touches++; Log += "t"; }
    public override void Global_Trigger(Actor Other, Pawn EventInstigator) { Triggers++; Log += "G"; }

    [State]
    public class Waiting : ActorState
    {
        static readonly string[] _labels = { "Begin", "Loop" };
        public override string[] Labels => _labels;
        public override void BeginState(Actor self) { ((TestActor)self).Begins++; ((TestActor)self).Log += "B"; }
        public override void EndState(Actor self) { ((TestActor)self).Ends++; ((TestActor)self).Log += "E"; }
        // state-scoped override: in Waiting, Trigger goes to Active
        public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) { self.GotoState("Active"); }

        public override int Code(Actor a, int pc)
        {
            var self = (TestActor)a;
            switch (pc)
            {
                case 0: // Begin:
                    self.Log += "0";
                    self.Sleep(0.1f); return 100;
                case 100:
                    self.Log += "1";
                    goto case 1;
                case 1: // Loop:
                    self.Log += "L";
                    self.Sleep(0.05f); return 1;
            }
            return Stop;
        }
    }

    [State]
    public class Active : ActorState
    {
        public override void BeginState(Actor self) { ((TestActor)self).Log += "A"; }
    }
}

/// <summary>Subclass that redeclares a state: unoverridden functions fall back to the parent class's state.</summary>
public class TestActor2 : TestActor
{
    [State]
    public new class Waiting : ActorState
    {
        public override void EndState(Actor self) { ((TestActor)self).Log += "e2"; }
    }
}

public class CoreTests
{
    static World NewWorld()
    {
        var w = new World { LevelId = "test" };
        w.CreateLevelInfo();
        return w;
    }

    static T Add<T>(World w) where T : Actor, new()
    {
        var a = w.AddLevelActor(new T());
        a.ObjectName = typeof(T).Name + w.Actors.Count;
        return a;
    }

    const float Dt = 1f / 60f;

    [Fact]
    public void MsvcrtRandMatchesKnownSequence()
    {
        // msvcrt rand() with the default seed 1: 41, 18467, 6334, 26500, 19169 (documented LCG).
        var r = new SimRandom();
        Assert.Equal(new[] { 41, 18467, 6334, 26500, 19169 }, Enumerable.Range(0, 5).Select(_ => r.Rand()).ToArray());
        var f = new SimRandom();
        Assert.Equal((float)(41 * (double)(float)(1.0 / 32767.0)), f.FRand());
    }

    [Fact]
    public void SinTableMatchesUE1Layout()
    {
        Assert.Equal(0f, UMath.SinTab(0));
        Assert.Equal(1f, UMath.SinTab(16384), 6);
        Assert.Equal(1f, UMath.CosTab(0));
        Assert.Equal(-1f, UMath.CosTab(32768), 6);
        Assert.Equal(UMath.SinTab(65536 + 123), UMath.SinTab(123));
    }

    [Fact]
    public void StatesBeginEndAndStateScopedOverride()
    {
        var w = NewWorld();
        var a = Add<TestActor>(w);
        w.BeginPlay();
        a.GotoState("Waiting");
        Assert.Equal("Waiting", a.GetStateName().Text);
        Assert.Equal(1, a.Begins);
        // Global Trigger is replaced by the state's version (goes to Active, EndState fires).
        a.Trigger(null, null);
        Assert.Equal(0, a.Triggers);
        Assert.Equal("Active", a.GetStateName().Text);
        Assert.Equal(1, a.Ends);
        // In Active the global Trigger runs.
        a.Trigger(null, null);
        Assert.Equal(1, a.Triggers);
        // Unknown state goes to no state; same-state GotoState does not re-run BeginState.
        a.GotoState("Waiting");
        a.GotoState("Waiting");
        Assert.Equal(2, a.Begins);
        a.GotoState("NoSuchState");
        Assert.True(a.GetStateName().IsNone);
    }

    [Fact]
    public void SubclassStateInheritsParentStateFunctions()
    {
        var w = NewWorld();
        var a = Add<TestActor2>(w);
        w.BeginPlay();
        a.GotoState("Waiting");
        Assert.Equal(1, a.Begins); // BeginState from TestActor.Waiting (super state)
        a.Trigger(null, null);      // Trigger from TestActor.Waiting → Active
        Assert.Contains("e2", a.Log); // EndState from TestActor2.Waiting
        Assert.Equal("Active", a.GetStateName().Text);
    }

    [Fact]
    public void LatentSleepResumesCodeLikeUE1()
    {
        var w = NewWorld();
        var a = Add<TestActor>(w);
        w.BeginPlay();
        w.Tick(Dt); // the first frame after a load ticks no actor (World.BeginPlay first-frame rule)
        a.GotoState("Waiting");
        a.Log = "";
        // Begin: logs 0 and sleeps 0.1 s (tick 1). PollSleep (ticks 2..7) ends when LatentFloat < dt/2: 0.1 - 6*dt ≈ 0 → resumes at tick 7.
        for (int i = 0; i < 6; i++) w.Tick(Dt);
        Assert.Equal("0", a.Log);
        w.Tick(Dt);
        Assert.StartsWith("01L", a.Log.Replace("T", ""));
        int ls = a.Log.Count(c => c == 'L');
        for (int i = 0; i < 30; i++) w.Tick(Dt);
        // Loop sleeps 0.05 s (3 ticks) per iteration.
        Assert.Equal(ls + 10, a.Log.Count(c => c == 'L'));
        Assert.Equal(37, a.Ticks);
    }

    [Fact]
    public void GotoLabelJumpsIntoCode()
    {
        var w = NewWorld();
        var a = Add<TestActor>(w);
        w.BeginPlay();
        w.Tick(Dt); // the first frame after a load ticks no actor (World.BeginPlay first-frame rule)
        a.GotoState("Waiting", "Loop");
        a.Log = "";
        w.Tick(Dt);
        Assert.Equal("L", a.Log);
    }

    [Fact]
    public void TimersFireAndLoop()
    {
        var w = NewWorld();
        var a = Add<TestActor>(w);
        w.BeginPlay();
        a.SetTimer(0.1f, true);
        for (int i = 0; i < 60; i++) w.Tick(Dt);
        Assert.InRange(a.Timers, 9, 10);
        a.SetTimer(0.05f, false);
        int t0 = a.Timers;
        for (int i = 0; i < 60; i++) w.Tick(Dt);
        Assert.Equal(t0 + 1, a.Timers);
    }

    [Fact]
    public void TagEventDispatchTriggersMatchingActors()
    {
        var w = NewWorld();
        var src = Add<TestActor>(w);
        var t1 = Add<TestActor>(w); t1.Tag = "door";
        var t2 = Add<TestActor>(w); t2.Tag = "Door";
        var t3 = Add<TestActor>(w); t3.Tag = "other";
        w.BeginPlay();
        src.TriggerEvent("door", src, null);
        Assert.Equal(1, t1.Triggers);
        Assert.Equal(1, t2.Triggers); // names are case-insensitive
        Assert.Equal(0, t3.Triggers);
    }

    [Fact]
    public void TriggerWorkedExampleTouchActivatesEvent()
    {
        var w = NewWorld();
        var trig = Add<Trigger>(w);
        trig.Event = "boom";
        trig.TriggerType = Trigger.ETriggerType.TT_AnyProximity;
        trig.bTriggerOnceOnly = true;
        var target = Add<TestActor>(w); target.Tag = "boom"; target.Location = new Vector(500, 0, 0);
        var mover = Add<TestActor>(w); mover.Location = new Vector(-100, 0, 0); mover.bCollideWorld = false;
        w.BeginPlay();
        Assert.Equal("NormalTrigger", trig.GetStateName().Text);
        // Move into the trigger's 40x40 cylinder: Touch → Activate → Trigger the 'boom' actor; once only.
        w.MoveActor(mover, new Vector(100, 0, 0), mover.Rotation, out _);
        Assert.Equal(1, target.Triggers);
        Assert.False(trig.bCollideActors);
        Assert.Same(trig, mover.Touching.First(t => t != null));
    }

    [Fact]
    public void SpawnAppendsAndDestroyRemoves()
    {
        var w = NewWorld();
        var a = Add<TestActor>(w);
        w.BeginPlay();
        var b = a.Spawn<TestActor>();
        Assert.Same(b, w.Actors[^1]);
        Assert.Same(a, b.Owner);
        Assert.True(b.Destroy());
        Assert.DoesNotContain(b, w.Actors);
    }

    [Fact]
    public void SnapshotRoundTripIsBitwiseAndResumesIdentically()
    {
        var w = NewWorld();
        var a = Add<TestActor>(w);
        var b = Add<TestActor2>(w);
        w.BeginPlay();
        a.GotoState("Waiting");
        b.Target = a;
        a.SetTimer(0.07f, true);
        for (int i = 0; i < 17; i++) w.Tick(Dt);
        var s1 = Snapshot.Save(w);

        var w2 = NewWorld();
        Snapshot.Restore(w2, s1);
        var s2 = Snapshot.Save(w2);
        Assert.Equal(s1, s2);
        Assert.Same(w2.Actors[1], ((Actor)w2.Actors[2]).Target);

        for (int i = 0; i < 100; i++) { w.Tick(Dt); w2.Tick(Dt); }
        Assert.Equal(Snapshot.Save(w), Snapshot.Save(w2));
    }
}
