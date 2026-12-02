using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.3 level flow through Chapter 3 (docs/milestones/M4.3.md): every exit in play order, Lev3_Troll leading to Lev3_Quid2 (played with the Quidditch skip off),
/// and Ron leading the way on Lev3_PreTroll (cut-scene driven). Same harness as M4GroundworkTests' flow tests.
/// </summary>
public class M43FlowTests
{
    readonly ITestOutputHelper _o;
    public M43FlowTests(ITestOutputHelper o) { _o = o; }

    sealed class FlowStep
    {
        public World World;
        public SimHost Host;
        public string Travel;
        public List<string> Events = new();
    }

    /// <summary>Loads a map with player 1 (travel applied), lets its start-up cut scenes finish, fires the exit, steps until travel.</summary>
    FlowStep RunExit(string map, string exitActor, Dictionary<string, object> travel, int maxTicks, Action<World> afterStartup = null)
    {
        var game = TestData.RequireHP1();
        var w = MapSmoke.Load(game, Tut1.Registry(), map);
        M48Flows.SkipBroomFlights(w, skipQuidditch: false);   // the story Quidditch matches played (set explicitly)
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var harry = host.PawnOf(0);
        Hp1LevelFlow.ApplyTravel(harry, travel);
        var s = new FlowStep { World = w, Host = host };
        int wait = 0;
        do { host.Step(host.Tick, null); }
        while (w.AllActors<CutScene>().Any(c => c.bPlaying) && wait++ < 60 * 300);
        afterStartup?.Invoke(w);
        var exit = w.FindActor(exitActor);
        Assert.NotNull(exit);
        foreach (var c in w.AllActors<CutScene>())
            if (c != exit && c.bTouchStarts && c.bPlayOnce && !c.bPlaying) c.bCanPlay = false;
        if (exit is CutScene cut && !cut.bTriggerStarts) exit.Touch(harry);
        else exit.Trigger(harry, harry);
        foreach (var e in w.Events) if (e.Kind == SimEventKind.Custom) s.Events.Add(e.Asset);
        for (int t = 0; t < maxTicks && Hp1LevelFlow.PendingTravel(w) == null; t++)
        {
            host.Step(host.Tick, null);
            foreach (var e in w.Events) if (e.Kind == SimEventKind.Custom) s.Events.Add(e.Asset);
        }
        s.Travel = Hp1LevelFlow.PendingTravel(w);
        _o.WriteLine($"{map}: {exitActor} → {s.Travel ?? "(no travel)"}; events {string.Join(" | ", s.Events.Where(e => e.StartsWith("ChangeLevel") || e.StartsWith("BroomSkip")))}");
        return s;
    }

    [SkippableFact]
    public void ChapterThreeFlowReachesQuid2()
    {
        var route = new (string Map, string Exit)[]
        {
            ("Lev3_Intro", "CutScene4"), ("Lev3_Lumos", "TriggerChangeLevel0"), ("Lev3_PreDungeon", "CutScene4"),
            ("Lev3_Dungeon", "CutScene5"), ("Lev3_DungeonB", "CutScene1"), ("Lev3_PreTroll", "CutScene5"), ("Lev3_Troll", "CutScene3"),
        };
        var expect = new[] { "Lev3_Lumos", "Lev3_PreDungeon", "Lev3_Dungeon", "Lev3_DungeonB", "Lev3_PreTroll", "Lev3_Troll", "Lev3_Quid2" };
        Dictionary<string, object> travel = null;
        Vector ronStart = default, ronAfter = default;
        for (int i = 0; i < route.Length; i++)
        {
            Action<World> after = null;
            if (route[i].Map == "Lev3_PreTroll")
                after = w =>
                {
                    var ron = w.FindActor("Tut1Ron0");
                    ronAfter = ron.Location;
                };
            var s = RunExit(route[i].Map, route[i].Exit, travel, 60 * 180, after);
            Assert.True(s.Travel != null, route[i].Map + " did not travel");
            Assert.Equal(expect[i], Hp1LevelFlow.MapOfUrl(s.Travel), StringComparer.OrdinalIgnoreCase);
            if (route[i].Map == "Lev3_Troll") Assert.DoesNotContain(s.Events, e => e.StartsWith("BroomSkip"));
            travel = Hp1LevelFlow.CaptureTravel(s.Host.PawnOf(0), Tut1.Registry());
        }
        // Ron follow (Lev3_PreTroll CutScene0): Ron walks ahead from his spot to the top of the stairs.
        var lm = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), "Lev3_PreTroll");
        ronStart = lm.FindActor("Tut1Ron0").Location;
        var top = lm.FindActor("CutMark3").Location;
        _o.WriteLine($"Ron {ronStart} → {ronAfter}; TurnAtTopOfStairs {top}");
        Assert.True((ronAfter - top).Size() < (ronStart - top).Size() - 100f, "Ron did not lead the way up the stairs");
    }
}
