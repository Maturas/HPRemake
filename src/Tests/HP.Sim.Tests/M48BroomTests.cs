using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.Hub2;
using HP.Game.HP1.Tut2;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Shared helpers of the M4.8/4.9 broom tests.</summary>
public static class M48Flows
{
    /// <summary>
    /// Gives the world a level flow with <see cref="Hp1LevelFlow.PlayBroomFlights"/> off (the M4.0 skip of the broom
    /// flights) and <see cref="Hp1LevelFlow.SkipQuidditchLevels"/> as given (both set explicitly, not the defaults).
    /// </summary>
    public static void SkipBroomFlights(World w, bool skipQuidditch = true)
    {
        var f = Hp1LevelFlow.Load(TestData.RequireHP1());
        f.PlayBroomFlights = false;
        f.SkipQuidditchLevels = skipQuidditch;
        Hp1LevelFlow.Attach(w, f);
    }

    /// <summary>Loads a broom map with player 1 (BroomHarry possessed).</summary>
    public static (World w, SimHost host, BroomHarry h) Load(string map)
    {
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), map);
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        return (w, host, (BroomHarry)host.PawnOf(0));
    }

    /// <summary>Steps until <paramref name="until"/> holds (or the limit); returns whether it held.</summary>
    public static bool StepUntil(SimHost host, Func<bool> until, int maxTicks, Func<DeviceInput> input = null, List<string> events = null)
    {
        for (int t = 0; t < maxTicks; t++)
        {
            if (until()) return true;
            host.Step(host.Tick, input == null ? null : new[] { input() });
            if (events != null) foreach (var e in host.World.Events) if (e.Kind == SimEventKind.Custom) events.Add(e.Asset);
        }
        return until();
    }
}

/// <summary>
/// M4.8/4.9 broom flight (docs/milestones/M4.8.md §2): the broom input mapping, BroomHarry's flight on Lev_Tut2 (pitch
/// limit and self-centring, yaw, boost/brake/turn air speed), path flying by the InterpolationManager (Draco), the hoop
/// bookkeeping of the lesson and the catch bar.
/// </summary>
public class M48BroomTests
{
    readonly ITestOutputHelper _o;
    public M48BroomTests(ITestOutputHelper o) { _o = o; }

    /// <summary>DefUser.ini bindings: Up/Down → pitch buttons, Left/Right → yaw buttons, mouse → broom axes (Y negated), Jump → action, boost/brake buttons (AltFire brakes).</summary>
    [Fact]
    public void BroomInputFollowsTheBindings()
    {
        var f = InputMapping.ToUE1(new DeviceInput { aForward = 1f, aTurn = -1f, MouseX = 10f, MouseY = 5f, Buttons = DeviceButtons.Jump | DeviceButtons.BroomBoost }, SimHost.TickSeconds);
        Assert.Equal(1, f.bBroomPitchUp);
        Assert.Equal(0, f.bBroomPitchDown);
        Assert.Equal(1, f.bBroomYawLeft);
        Assert.Equal(0, f.bBroomYawRight);
        Assert.Equal(1, f.bBroomAction);
        Assert.Equal(1, f.bBroomBoost);
        Assert.Equal(0, f.bBroomBrake);
        Assert.Equal(f.aMouseX, f.aBroomYaw);
        Assert.Equal(-f.aMouseY, f.aBroomPitch, 3);
        var g = InputMapping.ToUE1(new DeviceInput { aForward = -0.4f, aStrafe = 0.7f, Buttons = DeviceButtons.AltFire }, SimHost.TickSeconds);
        Assert.Equal(0, g.bBroomPitchDown);      // below the 0.5 button threshold
        Assert.Equal(1, g.bBroomYawRight);
        Assert.Equal(1, g.bBroomBrake);
        Assert.Equal(0, default(InputFrame).bBroomAction);
    }

    static (World w, SimHost host, BroomHarry h, BroomPracticeReferee r) Tut2InTrial()
    {
        var (w, host, h) = M48Flows.Load("Lev_Tut2");
        var r = w.AllActors<BroomPracticeReferee>().Single();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120), "intro did not end: " + r.GetStateName());
        return (w, host, h, r);
    }

    /// <summary>
    /// Lev_Tut2: the lesson starts with the intro and GameTrial (BroomHud, countdown, hoop 1 next); flying: Harry flies
    /// (PHYS_Flying), pitch up stops at 60°, pitch self-centres when released, yaw turns, boost is 800, turning
    /// decelerates, the action key reaches the referee.
    /// </summary>
    [SkippableFact]
    public void FlightOnTheLessonCourse()
    {
        var (w, host, h, r) = Tut2InTrial();
        Assert.IsType<BroomHud>(h.myHUD);
        var hud = (BroomHud)h.myHUD;
        Assert.True(hud.bCountingDown);
        Assert.True(hud.bDrawHoopCount);
        Assert.Equal(1, r.NextHoopToHit);
        Assert.True(r.Hoops[r.HoopIndex(r.CurrentPath, 1, 1)].IsInState("HoopNextToHit"));
        Assert.True(h.IsInState("PlayerWalking"), h.GetStateName().Text);
        Assert.Equal(EPhysics.PHYS_Flying, h.Physics);
        Assert.True(w.InSoloSection);

        var start = h.Location;
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        Assert.True(VSize(h.Location - start) > 100f, "Harry does not fly forward");
        Assert.InRange(h.AirSpeed, 399f, 400f);

        for (int i = 0; i < 90; i++) host.Step(host.Tick, new[] { new DeviceInput { aForward = 1f } });
        _o.WriteLine($"pitch up: {h.Rotation.Pitch & 0xffff}");
        Assert.InRange(h.Rotation.Pitch & 0xffff, 10000, 10923);   // PitchLimitUp 60° = 10922.67
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        int p = h.Rotation.Pitch & 0xffff;
        Assert.True(p < 200 || p > 0xffff - 200, "pitch did not self-centre: " + p);

        int yaw0 = h.Rotation.Yaw;
        for (int i = 0; i < 60; i++) host.Step(host.Tick, new[] { new DeviceInput { aTurn = 1f } });
        _o.WriteLine($"yaw +{h.Rotation.Yaw - yaw0} decel {h.Deceleration}");
        Assert.InRange(h.Rotation.Yaw - yaw0, 19000, 21000);   // fRotationRateYaw 20000/s
        Assert.True(h.Deceleration > 0);

        for (int i = 0; i < 10; i++) host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.BroomBoost } });
        Assert.Equal(800f, h.AirSpeed);
        Assert.True(h.bHasEverBoosted);

        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump } });
        Assert.True(h.bActioned);
    }

    /// <summary>Hoops: touching the next hoop counts it, grows the next and shows the one three ahead; out-of-order touches do nothing.</summary>
    [SkippableFact]
    public void HoopsAreCountedInOrder()
    {
        var (w, host, h, r) = Tut2InTrial();
        var hoop1 = r.Hoops[r.HoopIndex(r.CurrentPath, 1, 1)];
        var hoop2 = r.Hoops[r.HoopIndex(r.CurrentPath, 1, 2)];
        var hoop4 = r.Hoops[r.HoopIndex(r.CurrentPath, 1, 4)];
        Assert.True(hoop4.IsInState("HoopInvisible"));
        r.OnTouchEvent(h, hoop2);
        Assert.Equal(0, r.HoopsHit);
        r.OnTouchEvent(h, hoop1);
        Assert.Equal(1, r.HoopsHit);
        Assert.Equal(2, r.NextHoopToHit);
        Assert.True(hoop1.IsInState("HoopDisappearing"));
        Assert.True(hoop2.IsInState("HoopNextToHit"));
        Assert.True(hoop4.IsInState("HoopAppearing"));
        Assert.Equal(1, ((BroomHud)h.myHUD).CurrentNumberHoops);
        Assert.Same(hoop2, h.LookForTarget);
    }

    /// <summary>Lev2_RemChase: after the intro Draco flies his path (InterpolationManager, IPSpeed) and the chase begins.</summary>
    [SkippableFact]
    public void DracoFliesHisPath()
    {
        var (w, host, h) = M48Flows.Load("Lev2_RemChase");
        var r = w.AllActors<RemembrallReferee>().Single();
        var d = w.AllActors<BroomDraco>().Single();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GamePlay"), 60 * 120), "intro did not end: " + r.GetStateName());
        Assert.IsType<QuidHud>(h.myHUD);
        Assert.NotNull(d.IM);
        Assert.True(d.bInterpolating);
        var a = d.Location;
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        float moved = VSize(d.Location - a);
        _o.WriteLine($"Draco moved {moved} in 1 s; state {d.GetStateName()} IPSpeed {d.IPSpeed} dest {d.IM?.Dest?.ObjectName}");
        Assert.InRange(moved, 200f, 1200f);
        Assert.Same(d, h.LookForTarget);
        Assert.Same(d, h.BossTarget);
    }

    /// <summary>The catch bar: a grab left of the catch position catches; otherwise the closed hand shows for 0.5 s.</summary>
    [SkippableFact]
    public void CatchBarGrabsInsideTheWindow()
    {
        var (w, host, h) = M48Flows.Load("Lev5_FlyKeys");
        var g = (baseQHudGame)w.SpawnActor(typeof(baseQHudGame), null, default, h.Location, default, null);
        g.Player = h;
        g.iTargetPos = 200;
        Assert.False(g.Grab());
        Assert.Equal(0.5f, g.fGrabTime);
        g.iTargetPos = 10;
        Assert.True(g.Grab());
    }

    static float VSize(Vector v) => v.Size();
}
