using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner feedback 2026-11-14 (genfix): the hold-to-skip of a whole HP1 cut-scene sequence (CutSceneSkip.RunToEnd) also
/// finishes the end-of-scene camera transition. Before the fix the run stopped when player 1's HUD left the cut scene
/// while the camera — still an unfinished cast member of the scene (BaseCam CutState) — went on gliding for seconds
/// (Lev_Tut1 intro ≈ 650 ticks, Lev2_HogFront ≈ 440) with the player already in control. The test fails without the
/// settle phase (RunToEnd settleCamera: false = the old behaviour, see the control test).
/// </summary>
public class GenfixSkipCameraTests
{
    readonly ITestOutputHelper _o;
    public GenfixSkipCameraTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static void Step(World w) { for (int i = 0; i < 3; i++) w.SetInput(i, InputFrame.Empty); w.Tick(Dt); }
    static bool CutMode(baseHarry h) => (h.myHUD as baseHud)?.bCutSceneMode == true;

    /// <summary>The map's level-load sequence, one second in.</summary>
    static (World w, baseHarry h) InSequence(string map)
    {
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), map);
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(0));
        int t = 0;
        while (!CutSceneSkip.SequenceRunning(w) && t < 600) { Step(w); t++; }
        Assert.True(CutSceneSkip.SequenceRunning(w), "no level-load sequence");
        for (int i = 0; i < 60; i++) Step(w);
        return (w, (baseHarry)host.PawnOf(0));
    }

    /// <summary>Ticks until player 1's camera stands still in Standardstate (cap 1200).</summary>
    static int TicksUntilSettled(World w, BaseCam cam)
    {
        var prev = cam.Location;
        for (int n = 0; n < 1200; n++)
        {
            Step(w);
            if (cam.IsInState("Standardstate") && (cam.Location - prev).Size() < CutSceneSkip.SettledMove) return n;
            prev = cam.Location;
        }
        return 1200;
    }

    [SkippableTheory]
    [InlineData("Lev_Tut1")]
    [InlineData("Lev2_HogFront")]
    [InlineData("Lev4_Sneak2")]
    public void SequenceSkipFinishesTheCameraTransition(string map)
    {
        // Watched: the scene played out, then the camera left to settle by itself (the original).
        var (ww, hw) = InSequence(map);
        int watched = 0;
        while (CutMode(hw) && watched < CutSceneSkip.DefaultMaxTicks) { Step(ww); watched++; }
        int watchedGlide = TicksUntilSettled(ww, hw.Cam);

        var (w, h) = InSequence(map);
        int ran = CutSceneSkip.RunToEnd(w, () => Step(w));
        var cam = h.Cam;
        bool held = CutSceneSkip.HeldByScene(w, cam);
        string camState = cam.GetStateName().ToString();
        int glide = TicksUntilSettled(w, cam);
        float off = (cam.Location - hw.Cam.Location).Size(), dist = (cam.Location - h.Location).Size(), wdist = (hw.Cam.Location - hw.Location).Size();
        float harryOff = (h.Location - hw.Location).Size();
        _o.WriteLine($"{map}: watched {watched} + glide {watchedGlide}; skip ran {ran}, then camera {camState} (held by scene {held}), " +
                     $"glide {glide} ticks; camera {off:0.0} uu from the watched settled camera (to harry {dist:0}, watched {wdist:0}), harry {harryOff:0.0} uu");
        Assert.False(CutMode(h));
        Assert.True(h.IsInState("PlayerWalking"));
        Assert.True(camState == "Standardstate", $"camera in {camState}");
        Assert.True(glide <= 1, $"the camera still glided {glide} ticks after the skip");
        // The settled follow camera stands behind Harry (Standardstate distance 150 uu; the watched end may rest
        // nearer, where the scene's last camera position left it in reach of its goal).
        Assert.InRange(dist, 40f, 200f);
    }

    /// <summary>Without the skip nothing changes: RunToEnd without settling stops when the HUD leaves the scene.</summary>
    [SkippableFact]
    public void WithoutSettleTheRunStopsAtTheRelease()
    {
        var (w, h) = InSequence("Lev_Tut1");
        CutSceneSkip.RunToEnd(w, () => Step(w), settleCamera: false);
        Assert.False(CutMode(h));
        Assert.True(h.Cam.IsInState("CutState") && CutSceneSkip.HeldByScene(w, h.Cam), "control: the skipped intro leaves the camera in the scene");
    }
}
