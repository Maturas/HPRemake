using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.Hub2;
using HP.Game.HP1.Hub5;
using HP.Game.HP1.Tut2;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.8/4.9 level flow (docs/milestones/M4.8.md): each broom level from its load to its own exit, played through game
/// actions — Lev_Tut1b's exit now reaches Lev_Tut2; the flying lesson flown hoop by hoop (Perfect) → Lev_Tut3; the
/// Remembrall chase (bumps, the final action-key bump) → Lev2_HogFront_3; the flying keys (tracking, the catch bar)
/// → Lev5_Chess.
/// </summary>
public class M48FlowTests
{
    readonly ITestOutputHelper _o;
    public M48FlowTests(ITestOutputHelper o) { _o = o; }

    void Log(string map, World w, List<string> ev) =>
        _o.WriteLine($"{map} → {Hp1LevelFlow.PendingTravel(w) ?? "(no travel)"}; {string.Join(" | ", ev.Where(e => e.StartsWith("ChangeLevel") || e.StartsWith("BroomSkip") || e.StartsWith("Unlock")))}");

    /// <summary>With the broom flights played (the original flow) the flying lesson is not skipped: Lev_Tut1b's exit travels to Lev_Tut2.</summary>
    [SkippableFact]
    public void TheFlyingLessonIsNoLongerSkipped()
    {
        var f = Hp1LevelFlow.Load(TestData.RequireHP1());
        f.PlayBroomFlights = true;
        f.SkipQuidditchLevels = true;
        Assert.Equal("Lev_Tut2", f.Resolve("Lev_Tut2"));
        Assert.Equal("Lev3_Intro", f.Resolve("Lev2_Quid1"));
        Assert.Equal("Lev4_Sneak", f.Resolve("Lev3_Quid2"));
    }

    /// <summary>Lev_Tut2: intro, every hoop of path 1 in order (Perfect, 20 points), the Perfect and exit cut scenes → Lev_Tut3.</summary>
    [SkippableFact]
    public void FlyingLessonToLevTut3()
    {
        var (w, host, h) = M48Flows.Load("Lev_Tut2");
        var r = w.AllActors<BroomPracticeReferee>().Single();
        var ev = new List<string>();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120, null, ev));
        int points = h.numHousePointsGryffindor;
        int total = r.MaxHoops[r.CurrentPath - 1];
        _o.WriteLine($"path {r.CurrentPath}: {total} hoops");
        for (int n = 0; n < 400 && r.IsInState("GameTrial"); n++)
        {
            var next = r.Hoops[r.HoopIndex(r.CurrentPath, r.CurrentStage, r.NextHoopToHit)];
            Assert.NotNull(next);
            h.SetLocation(next.Location);   // fly through it
            r.OnTouchEvent(h, next);
            foreach (var e in w.Events) if (e.Kind == SimEventKind.Custom) ev.Add(e.Asset);
            M48Flows.StepUntil(host, () => false, 20, null, ev);
        }
        Assert.Equal(total, r.HoopsHit);
        Assert.True(r.IsInState("GamePass") || r.IsInState("GameSecret") || r.IsInState("GameExit"), r.GetStateName().Text);
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 240, null, ev), "no travel; referee " + r.GetStateName());
        Log("Lev_Tut2", w, ev);
        Assert.Equal("lev_tut3", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ev, e => e == GameReferee.UnlockQuidditchEvent + ":Broom");
        Assert.Equal(points + 20, h.numHousePointsGryffindor);
    }

    /// <summary>
    /// Lev2_RemChase: intro, Draco bumped four times (GameBump), the action key gives the final bump, Draco spins out,
    /// the win cut scene → Lev2_HogFront_3.
    /// </summary>
    [SkippableFact]
    public void RemembrallChaseToHogFront3()
    {
        var (w, host, h) = M48Flows.Load("Lev2_RemChase");
        var r = w.AllActors<RemembrallReferee>().Single();
        var d = w.AllActors<BroomDraco>().Single();
        var ev = new List<string>();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GamePlay"), 60 * 120, null, ev));
        for (int b = 0; b < d.BumpsToWin - 1; b++)
        {
            d.bHit = false;                        // his stumble animation is over
            h.SetLocation(d.Location - 60f * d.Rotation.Vector());
            d.Touch(h);
            for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        }
        Assert.True(r.IsInState("GameBump"), r.GetStateName().Text);
        Assert.True(h.IsInState("Pursue"), h.GetStateName().Text);
        d.bHit = false;
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump } });
        Assert.True(d.IsInState("SpinOut"), d.GetStateName().Text);
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameWon"), 60 * 5, null, ev), "Draco did not give up: " + r.GetStateName());
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 120, null, ev), "no travel");
        Log("Lev2_RemChase", w, ev);
        Assert.Equal("Lev2_HogFront_3", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Lev5_FlyKeys: intro, Harry tracks the key to 100 % (GameCatch), the catch bar, the action key inside the catch
    /// window catches it (Catching), the win cut scene → Lev5_Chess.
    /// </summary>
    [SkippableFact]
    public void FlyingKeysToChess()
    {
        var (w, host, h) = M48Flows.Load("Lev5_FlyKeys");
        var r = w.AllActors<FlyingKeyReferee>().Single();
        var key = w.AllActors<FlyingKey>().Single();
        var ev = new List<string>();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GamePlay"), 60 * 120, null, ev), "intro: " + r.GetStateName());
        Assert.Same(key, r.Snitch);
        Assert.Equal(BroomHud.EHoopBarType.BT_FlyingKeys, BarType((QuidHud)h.myHUD));
        // Stay right behind the key: progress rises at the full gain rate (20 %/s).
        bool caught = M48Flows.StepUntil(host, () =>
        {
            if (r.IsInState("GameCatch")) return true;
            h.SetLocation(key.Location - 20f * h.Rotation.Vector());
            return false;
        }, 60 * 20, null, ev);
        Assert.True(caught, $"progress {r.fProgressPercent}");
        var hud = (QuidHud)h.myHUD;
        Assert.True(M48Flows.StepUntil(host, () => hud.QHUDGame != null, 10, null, ev));
        // Press the action key when the key icon is inside the catch window.
        Assert.True(M48Flows.StepUntil(host, () => hud.QHUDGame.iTargetPos < hud.QHUDGame.iCatchPos, 60 * 9, null, ev), "icon never in the window");
        host.Step(host.Tick, new[] { new DeviceInput { Buttons = DeviceButtons.Jump } });
        Assert.True(r.IsInState("GameWon"), r.GetStateName().Text);
        Assert.True(h.IsInState("Catching") || h.IsInState("FlyingOnPath"), h.GetStateName().Text);
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 120, null, ev), "no travel; referee " + r.GetStateName());
        Log("Lev5_FlyKeys", w, ev);
        Assert.Equal("Lev5_chess", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    static BroomHud.EHoopBarType BarType(BroomHud hud) =>
        hud.HoopBar.Path.EndsWith("KeyBar", StringComparison.OrdinalIgnoreCase) ? BroomHud.EHoopBarType.BT_FlyingKeys
        : hud.HoopBar.Path.EndsWith("SnitchBar", StringComparison.OrdinalIgnoreCase) ? BroomHud.EHoopBarType.BT_Quidditch : BroomHud.EHoopBarType.BT_Practice;
}
