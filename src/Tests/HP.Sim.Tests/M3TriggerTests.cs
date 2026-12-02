using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Records the ticks at which it was triggered.</summary>
public class TriggerProbe : Actor
{
    public readonly List<long> Triggered = new();
    public Actor LastOther;
    public TriggerProbe() { bHidden = true; }
    public override void Global_Trigger(Actor Other, Pawn EventInstigator) { Triggered.Add(XLevel.FrameCount); LastOther = Other; }
}

/// <summary>M3 §2.1: triggers family (Trigger probes, Dispatcher, SpecialEvent, MusicEvent, Counter, RoundRobin).</summary>
public class M3TriggerTests
{
    readonly ITestOutputHelper _o;
    public M3TriggerTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static World Empty()
    {
        var w = new World();
        w.CreateLevelInfo();
        return w;
    }

    static T Add<T>(World w, T a, Name tag = default) where T : Actor
    {
        if (!tag.IsNone) a.Tag = tag;
        a.ObjectName = typeof(T).Name + w.Actors.Count;
        return w.AddLevelActor(a);
    }

    [Fact]
    public void DispatcherSleepsPerEventAndIgnoresTriggersMeanwhile()
    {
        var w = Empty();
        var d = Add(w, new Dispatcher(), "Go");
        d.OutEvents[0] = "A"; d.OutDelays[0] = 0f;
        d.OutEvents[1] = "B"; d.OutDelays[1] = 3f;
        d.OutEvents[3] = "C"; d.OutDelays[3] = 0.5f; d.OutDelays[2] = 99f; // unset event: its delay is skipped
        var a = Add(w, new TriggerProbe(), "A");
        var b = Add(w, new TriggerProbe(), "B");
        var c = Add(w, new TriggerProbe(), "C");
        w.BeginPlay();
        w.Tick(Dt); // the first frame after a load ticks no actor (World.BeginPlay first-frame rule)
        d.Trigger(null, null);
        Assert.Equal("Dispatch", d.GetStateName().Text);
        for (int t = 0; t < 400; t++)
        {
            w.Tick(Dt);
            if (t == 10) d.Trigger(null, null); // disabled: no restart
        }
        // Sleep(0) still waits one tick; Sleep(3) 180 ticks; Sleep(0.5) 30 ticks (FrameCount counts the first frame).
        Assert.Equal(new long[] { 2 }, a.Triggered);
        Assert.Equal(new long[] { 182 }, b.Triggered);
        Assert.Equal(new long[] { 212 }, c.Triggered);
        Assert.Same(d, a.LastOther);
        Assert.Null(d.Target);
        // Trigger is enabled again at the end.
        d.Trigger(null, null);
        w.Tick(Dt); w.Tick(Dt);
        Assert.Equal(2, a.Triggered.Count);
    }

    [Fact]
    public void DisabledProbeBlocksScriptCallsAndStateChangeReenables()
    {
        var w = Empty();
        var p = Add(w, new TriggerProbe(), "P");
        w.BeginPlay();
        p.Disable("Trigger");
        p.Trigger(null, null);
        Assert.Empty(p.Triggered);
        p.GotoState("NoSuchState"); // GotoState resets the probe mask (UObject::GotoState)
        p.Trigger(null, null);
        Assert.Single(p.Triggered);
    }

    [Fact]
    public void CounterAndRoundRobin()
    {
        var w = Empty();
        var cnt = Add(w, new Counter { NumToCount = 3, Event = "Done" }, "Count");
        var rr = Add(w, new RoundRobin(), "RR");
        rr.OutEvents[0] = "X"; rr.OutEvents[1] = "Y";
        var done = Add(w, new TriggerProbe(), "Done");
        var x = Add(w, new TriggerProbe(), "X");
        var y = Add(w, new TriggerProbe(), "Y");
        w.BeginPlay();
        cnt.Trigger(null, null); cnt.Trigger(null, null);
        Assert.Empty(done.Triggered);
        cnt.Trigger(null, null);
        Assert.Single(done.Triggered);
        cnt.Trigger(null, null);
        Assert.Single(done.Triggered);
        rr.Trigger(null, null); rr.Trigger(null, null); rr.Trigger(null, null);
        Assert.Single(x.Triggered);
        Assert.Single(y.Triggered);
        Assert.False(rr.bCollideActors); // no loop: switched off after the last event
    }

    [SkippableFact]
    public void Tut1SpecialEventPlaysItsSoundWithTheTransientDefaults()
    {
        var w = Tut1.Load();
        var se = (SpecialEvent)w.FindActor("SpecialEvent0"); // CrowdSound: TransientSoundVolume 0.5
        Assert.Equal("PlaySoundEffect", se.GetStateName().Text);
        w.Tick(Dt);
        se.Trigger(null, null);
        var ev = Assert.Single(w.Events, e => e.Kind == SimEventKind.PlaySound && e.Source == se);
        Assert.Equal("HPSounds.Hub1_sfx.Gaggle_O_Kids", ev.Asset);
        Assert.Equal(SoundSlot.Misc, ev.Slot);
        Assert.Equal(0.5f, ev.A);   // Volume = TransientSoundVolume
        Assert.Equal(1f, ev.B);     // Pitch = TransientSoundPitch / 64
        Assert.Equal(se.ActorId * 16 + SoundSlot.Misc * 2, ev.Id);
        Assert.True(ev.Duration > 0.5f, "duration from Sound.StoredDuration: " + ev.Duration);
        _o.WriteLine($"Gaggle_O_Kids {ev.Duration} s, radius {ev.C}");
    }

    [SkippableFact]
    public void Tut1DispatcherFiresTheDoorsAndCrowd()
    {
        var w = Tut1.Load();
        var dis = (Dispatcher)w.FindActor("Dispatcher4"); // MOMDis1: KidPath2, GrandHallDoors @1.5, Giggling @2.4
        var doors = (Mover)w.FindActor("Mover0");
        w.Tick(Dt); // the first frame after a load ticks no actor (World.BeginPlay first-frame rule)
        dis.Trigger(null, null);
        int doorTick = -1, giggleTick = -1;
        for (int t = 0; t < 400; t++)
        {
            w.Tick(Dt);
            if (doorTick < 0 && doors.bInterpolating) doorTick = t;
            if (giggleTick < 0 && w.Events.Any(e => e.Kind == SimEventKind.PlaySound && e.Asset == "HPSounds.Hub1_sfx.Giggle_O_Kids")) giggleTick = t;
        }
        _o.WriteLine($"doors start t={doorTick}, giggle t={giggleTick}");
        Assert.InRange(doorTick, 1 + 90, 1 + 91);  // Sleep(0) + Sleep(1.5); the door's own code runs when it ticks
        Assert.Equal(1 + 90 + 144, giggleTick);    // + Sleep(2.4)
    }

    [SkippableFact]
    public void Tut1MusicEventBoostFadeAndSongEnd()
    {
        var w = Tut1.Load();
        var h = Tut1.Harry(w);
        var me = (MusicEvent)w.FindActor("MusicEvent5"); // FlybyMusic: boost 70% for 15 s, play once, then Stairs2
        Assert.Equal("untriggered", me.GetStateName().Text);
        var stairs = new TriggerProbe { Tag = "Stairs2", ObjectName = "Stairs2Probe" };
        w.AddLevelActor(stairs);
        w.Tick(Dt);
        me.Trigger(null, null);
        // Every PlayerPawn in Level.PawnList gets the song — the map's UnrealEd Camera actors too (they are
        // PlayerPawns); the walk ends at harry0 (first in the actor list), so MusicEvent.P = Harry.
        Assert.Equal(8, w.Events.Count(e => e.Kind == SimEventKind.PlayMusic));
        var music = Assert.Single(w.Events, e => e.Kind == SimEventKind.PlayMusic && e.Source == h);
        Assert.Same(h, me.P);
        Assert.Equal("JS_Opening_Castle_Fly_Through_mx.JS_Opening_Castle_Fly_Through_mx", music.Asset);
        Assert.Equal(1f, music.C); // bDontLoop
        Assert.Equal(70, h.PercentMusicVolume);
        Assert.Equal("BoostTriggered", me.GetStateName().Text);
        Assert.Same(me, h.currentMusicEvent);
        _o.WriteLine($"song length {music.Duration}");
        Assert.True(music.Duration > 10f);
        // 15 s boost, then a 1 s fade back to 100.
        int backTick = -1, stairsTick = -1;
        for (int t = 0; t < 60 * 200 && stairsTick < 0; t++)
        {
            w.Tick(Dt);
            if (backTick < 0 && me.IsInState("WaitForSongToFinish")) backTick = t;
            if (stairs.Triggered.Count > 0) stairsTick = t;
        }
        _o.WriteLine($"fade done t={backTick}, Stairs2 t={stairsTick}");
        Assert.Equal(100, h.PercentMusicVolume);
        Assert.InRange(backTick, 15 * 60, 17 * 60);
        Assert.True(stairsTick > 0, "song end not reached");
        Assert.InRange(stairsTick / 60f, music.Duration - 0.1f, music.Duration + 0.2f);
        Assert.Equal("untriggered", me.GetStateName().Text);
        Assert.Null(h.currentMusicEvent);
    }
}
