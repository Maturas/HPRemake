using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.2 systems, one at a time (docs/milestones/H2.2.md §2): the CutScript thread interpreter (cues, waits, timed sleeps),
/// Pawn cut commands (walk/turn), BaseCam fades, the GState screening of a travelled Harry, Harry's walk and jump, co-op.
/// They run on HP2 maps (thread scripts given inline through CutScene.aThreadScripts).
/// </summary>
public class H22SystemsTests
{
    readonly ITestOutputHelper _o;
    public H22SystemsTests(ITestOutputHelper o) { _o = o; }

    static (World w, SimHost host) Load(string map, Dictionary<string, object> travel = null, int players = 1)
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, travel);
        var host = new SimHost(w);
        for (int i = 0; i < players; i++) host.AddPlayer(i);
        return (w, host);
    }

    /// <summary>The map's own scenes out of play (screened out as by another GState).</summary>
    static void KeepScenesOut(World w)
    {
        foreach (var c in w.AllActors<CutScene>()) { c.bInCurrentGameState = false; c.GotoState("disabled"); }
    }

    static bool Done(CutScene c) => c.nPlayedCount > 0 && !c.bPlaying && c.IsInState("Idle");

    /// <summary>A scene with inline thread scripts (lines joined with CR LF, as aThreadScripts in a map).</summary>
    static CutScene Scene(World w, params string[][] threads)
    {
        var lead = w.Level.PlayerHarryActor;
        var cut = lead.Spawn<CutScene>();
        cut.FileName = "";
        cut.bPlayOnce = false;
        for (int i = 0; i < threads.Length; i++) cut.aThreadScripts[i] = string.Join("\r\n", threads[i]) + "\r\n";
        return cut;
    }

    static int StepUntil(SimHost host, Func<bool> done, int max)
    {
        for (int t = 1; t <= max; t++)
        {
            host.Step(host.Tick, null);
            if (done()) return t;
        }
        return -1;
    }

    [SkippableFact]
    public void ThreadsSynchroniseOnCuesAndTimedSleeps()
    {
        var (w, host) = Load("FlyingFordCutScene", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE010" });
        KeepScenesOut(w);   // the map's own scene stays out of the way
        var cut = Scene(w,
            new[] { "sleep 1", "cue OneSecond", "waitfor Back", "cue Done" },
            new[] { "waitfor OneSecond", "sleep .5", "cue Back" });
        cut.Play();
        int start = 0;
        int done = StepUntil(host, () => Done(cut), 600);
        _o.WriteLine($"scene finished after {done} ticks; errors: {string.Join(" | ", CutDiagnostics.Errors(w))}");
        Assert.Empty(CutDiagnostics.Errors(w));
        // 1 s + 0.5 s of TimedCues (60 + 30 ticks), then the scene's 0.5 s poll (Running.Loop) notices the end.
        Assert.InRange(done - start, 90, 125);
    }

    [SkippableFact]
    public void PawnWalksToACutMarkAndCuesOnArrival()
    {
        var (w, host) = Load("PrivetDr");
        KeepScenesOut(w);
        var dobby = w.FindActor("dobby0") as Pawn;
        var mark = dobby.FindByCutName("cutmark7");
        Assert.NotNull(mark);
        var cut = Scene(w, new[] { "capture dobby", "dobby walkto cutmark7", "cue Arrived", "release dobby" });
        cut.Play();
        int done = StepUntil(host, () => Done(cut), 60 * 30);
        float d = new Vector(dobby.Location.X - mark.Location.X, dobby.Location.Y - mark.Location.Y, 0f).Size();
        _o.WriteLine($"dobby {dobby.Location} mark {mark.Location} dist2D {d} after {done} ticks, state {dobby.GetStateName()}");
        Assert.True(done > 0, "scene did not finish");
        Assert.True(d <= 16f, "dobby did not reach the mark");
        Assert.Empty(CutDiagnostics.Errors(w));
    }

    [SkippableFact]
    public void BaseCamFadeOutDarkensPlayerOneOverItsTime()
    {
        var (w, host) = Load("PrivetDr");
        KeepScenesOut(w);
        var h = (harry)w.Level.PlayerHarryActor;
        var cut = Scene(w, new[] { "capture basecam", "basecam fadeout time=1", "cue Faded", "basecam fadein time=.5", "release basecam" });
        cut.Play();
        float minW = 0f;
        int done = StepUntil(host, () => { minW = Math.Min(minW, h.ConstantGlowFog.W); return Done(cut); }, 600);
        _o.WriteLine($"done {done}, min W {minW}, final W {h.ConstantGlowFog.W}, cam {h.Cam?.GetStateName()}");
        Assert.Equal(-1f, minW, 3);
        Assert.Equal(0f, h.ConstantGlowFog.W, 3);
        Assert.True(h.Cam.IsInState("StateStandardCam"));
    }

    [SkippableFact]
    public void TravelledGStateSelectsTheScenes()
    {
        var (w0, _) = Load("PrivetDr");
        Assert.True(w0.FindActor("CutScene3").bInCurrentGameState);
        Assert.False(w0.FindActor("CutScene4").bInCurrentGameState);
        var (w1, _) = Load("PrivetDr", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE010" });
        Assert.False(w1.FindActor("CutScene3").bInCurrentGameState);
        Assert.True(w1.FindActor("CutScene4").bInCurrentGameState);
        Assert.Equal("GSTATE010", w1.Level.PlayerHarryActor.CurrentGameState);
    }

    [SkippableFact]
    public void HarryWalksAndJumps()
    {
        var (w, host) = Load("PrivetDr");
        KeepScenesOut(w);
        var h = (harry)w.Level.PlayerHarryActor;
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);   // settle on the floor
        Assert.True(h.IsInState("PlayerWalking"));
        Assert.Equal(EPhysics.PHYS_Walking, h.Physics);
        var start = h.Location;
        var fwd = new List<DeviceInput> { new DeviceInput { aForward = 1f } };
        for (int i = 0; i < 60; i++) host.Step(host.Tick, fwd);
        float moved = (h.Location - start).Size();
        _o.WriteLine($"walked {moved} uu in 1 s, anim {h.AnimSequence}, ground speed {h.GroundSpeed}");
        Assert.True(moved > 50f, "Harry did not walk");
        float z0 = h.Location.Z, top = z0;
        host.Step(host.Tick, new List<DeviceInput> { new DeviceInput { Pressed = DeviceButtons.Jump } });
        Assert.Equal(EPhysics.PHYS_Falling, h.Physics);
        int land = StepUntil(host, () => { top = Math.Max(top, h.Location.Z); return h.Physics == EPhysics.PHYS_Walking; }, 180);
        _o.WriteLine($"jump: up {top - z0} uu, landed after {land} ticks");
        Assert.True(top - z0 > 20f && land > 0);
    }

    /// <summary>Co-op (docs/specs/coop-rules.md, HP2's flag = player 1's HPHud.bCutSceneMode): partners are hidden and frozen
    /// while player 1 is captured, have their own camera, and the flow travels on the same tick as alone.</summary>
    [SkippableFact]
    public void ThreePlayersSitOutTheCutScenesAndTravelTogether()
    {
        var (w, host) = Load("PrivetDr", players: 3);
        var p2 = (harry)host.PawnOf(1);
        var p3 = (harry)host.PawnOf(2);
        Assert.NotNull(p2);
        Assert.NotSame(w.Level.PlayerHarryActor, p2);
        Assert.NotSame(p2.Cam, ((harry)w.Level.PlayerHarryActor).Cam);
        bool sawHidden = false;
        int t = 0;
        for (; t < 60 * 400 && Hp2LevelFlow.PendingTravel(w) == null; t++)
        {
            host.Step(host.Tick, new List<DeviceInput> { default, new DeviceInput { aForward = 1f }, new DeviceInput { aStrafe = 1f } });
            if (((harry)w.Level.PlayerHarryActor).bIsCaptured && p2.bHidden && p3.bHidden && p2.IsInState("stateCutIdle")) sawHidden = true;
        }
        _o.WriteLine($"3 players: travel {Hp2LevelFlow.PendingTravel(w)} after {t} ticks");
        Assert.True(sawHidden);
        var solo = H22FlowTests.Play("PrivetDr", null, 60 * 400);
        // H2.7: the partners' extra pawns draw from the random stream too (eye blinks, footsteps), so the CreatureGenerator
        // crowd differs from the solo run's; since Hedwig's port (her PreBeginPlay now runs Characters') a student blocks
        // Draco's last RunTo in the 3-player run (8931; the original's solo run is blocked the same way: 8938), not in
        // ours alone (8854; H2.2 open item). The flow itself travels together, within that crowd delay.
        _o.WriteLine($"solo travel after {solo.Ticks} ticks");
        Assert.InRange(t, solo.Ticks, solo.Ticks + 120);
    }
}
