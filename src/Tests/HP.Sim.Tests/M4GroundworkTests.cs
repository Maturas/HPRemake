using System.Globalization;
using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.0 §2 (docs/milestones/M4.0.md, docs/specs/hp1-level-flow.md): every HP1 map loads and steps 600 ticks (1 and 3
/// players) with a bit-exact snapshot round trip; the play order and the broom-level skip; level changes through the
/// game's own exits; the player-1-only section (spectators) and late-join music.
/// </summary>
public class M4GroundworkTests
{
    readonly ITestOutputHelper _o;
    public M4GroundworkTests(ITestOutputHelper o) { _o = o; }

    static Hp1LevelFlow Flow() => Hp1LevelFlow.For(TestData.RequireHP1());

    public static IEnumerable<object[]> AllMaps()
    {
        var dir = Path.Combine(TestData.HP1Root, "Maps");
        if (!Directory.Exists(dir)) return new[] { new object[] { "Lev_Tut1" } };
        return Directory.GetFiles(dir, "*.unr").Select(Path.GetFileNameWithoutExtension).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).Select(m => new object[] { m });
    }

    void Report(SmokeResult r)
    {
        _o.WriteLine($"{r.Map}: {r.TicksRun} ticks, {r.Milliseconds:0} ms; actors {r.PlacedActors}/{r.ActorsAfterBeginPlay}/{r.FinalActors}, +{r.Spawned} -{r.Destroyed}; sounds {r.SoundEvents}; travel {r.Travel ?? "none"}; snapshot {r.SnapshotBytes} B {(r.SnapshotOk ? "ok" : r.SnapshotError)}");
        _o.WriteLine("unported reached: " + string.Join(", ", r.Unported.Select(k => $"{k.Key}({k.Value})")));
    }

    // ------------------------------------------------------------------------------------------------ smoke

    /// <summary>Each map loads, begins play with player 1, steps 600 ticks without an exception; snapshot round trip exact.</summary>
    [SkippableTheory]
    [MemberData(nameof(AllMaps))]
    public void EveryMapLoadsAndTicks600(string map)
    {
        var game = TestData.RequireHP1();
        var r = MapSmoke.Run(game, Tut1.Registry(), map, new SmokeOptions { Ticks = 600, Players = 1 });
        Report(r);
        Assert.True(r.Error == null, r.Error);
        Assert.Equal(600, r.TicksRun);
        Assert.True(r.SnapshotOk, r.SnapshotError);
    }

    /// <summary>The same with three co-op players on maps with each kind of player pawn (Harry, BroomHarry, InvisibleHarry, HarryL502).</summary>
    [SkippableTheory]
    [InlineData("Lev_Tut1b")] [InlineData("Lev_Tut2")] [InlineData("Lev2_fire1")] [InlineData("Lev3_Troll")] [InlineData("Lev4_Sneak")]
    [InlineData("Lev5_fluffy")] [InlineData("Lev5_Final")] [InlineData("Quid_SlythA")]
    public void CoopMapsTick600WithThreePlayers(string map)
    {
        var game = TestData.RequireHP1();
        var r = MapSmoke.Run(game, Tut1.Registry(), map, new SmokeOptions { Ticks = 600, Players = 3 });
        Report(r);
        Assert.True(r.Error == null, r.Error);
        Assert.True(r.SnapshotOk, r.SnapshotError);
    }

    // ------------------------------------------------------------------------------------------------ play order

    /// <summary>Dobby.int: 30 story maps 01–38 and 9 league maps 40–48, named as the map files.</summary>
    [SkippableFact]
    public void PlayOrderComesFromDobbyInt()
    {
        var f = Flow();
        var story = f.Story.Select(l => l.Map).ToList();
        _o.WriteLine(string.Join(" → ", story));
        Assert.Equal(39, f.Levels.Count);
        Assert.Equal(30, story.Count);
        Assert.Equal("Lev_Tut1", story[0]);
        Assert.Equal("Snapes_Office", story[^1]);
        Assert.Equal("Lev_Tut2", f.NextStoryMap("Lev_Tut1b"));
        Assert.Equal("Lev3_PreTroll", f.NextStoryMap("lev3_dungeonb.unr"));
        Assert.Null(f.NextStoryMap("Snapes_Office"));
        Assert.Null(f.NextStoryMap("Quid_SlythA"));
        Assert.Equal(new[] { "Lev_Tut2", "Lev2_RemChase", "Lev2_Quid1", "Lev3_Quid2", "Lev5_FlyKeys" }, f.Story.Where(l => l.IsBroom).Select(l => l.Map));
    }

    /// <summary>A change to a broom level continues to the next story map; the switch turns it off; other maps pass through.</summary>
    [SkippableFact]
    public void BroomLevelsAreSkipped()
    {
        var f = Hp1LevelFlow.Load(TestData.RequireHP1());
        // Defaults = the original flow (since 24e1318): broom flights and story Quidditch are played.
        Assert.True(f.PlayBroomFlights);
        Assert.False(f.SkipQuidditchLevels);
        // M4.8/4.9: with PlayBroomFlights the flying lesson and the chases are played; the Quidditch matches by their own switch.
        f.PlayBroomFlights = true;
        f.SkipQuidditchLevels = true;
        Assert.Equal("Lev_Tut2", f.Resolve("Lev_Tut2"));
        Assert.Equal("Lev2_RemChase.unr", f.Resolve("Lev2_RemChase.unr"));
        Assert.Equal("Lev5_FlyKeys", f.Resolve("Lev5_FlyKeys"));
        Assert.Equal("Lev3_Intro", f.Resolve("Lev2_Quid1"));
        f.PlayBroomFlights = false;
        var skipped = new List<string>();
        Assert.Equal("Lev_Tut3", f.Resolve("Lev_Tut2", skipped));
        Assert.Equal(new[] { "Lev_Tut2" }, skipped);
        Assert.Equal("Lev2_HogFront_3", f.Resolve("Lev2_RemChase.unr"));
        // M4.10: the story Quidditch matches are played (original flow) with the Quidditch skip off.
        f.SkipQuidditchLevels = false;
        Assert.Equal("Lev2_Quid1", f.Resolve("Lev2_Quid1"));
        Assert.Equal("Lev3_Quid2", f.Resolve("Lev3_Quid2"));
        f.SkipQuidditchLevels = true;
        Assert.Equal("Lev3_Intro", f.Resolve("Lev2_Quid1"));
        Assert.Equal("Lev4_Sneak", f.Resolve("Lev3_Quid2"));
        // The Quidditch skip does not depend on SkipBroomLevels.
        f.SkipBroomLevels = false;
        Assert.Equal("Lev3_Intro", f.Resolve("Lev2_Quid1"));
        f.SkipBroomLevels = true;
        f.SkipQuidditchLevels = false;
        Assert.Equal("Lev5_Chess?x=1", f.Resolve("Lev5_FlyKeys?x=1"));
        Assert.Equal("Lev_tut1b.unr", f.Resolve("Lev_tut1b.unr"));
        Assert.Equal("Quid_SlythA", f.Resolve("Quid_SlythA"));
        f.SkipBroomLevels = false;
        Assert.Equal("Lev_Tut2", f.Resolve("Lev_Tut2"));
    }

    /// <summary>The level transitions of the maps (work/convert/hp1/levels/transitions.csv): every story map's exits lead
    /// to the next story map in play order (Snapes_Office: startup), and every broom map's player pawn is a BroomHarry.</summary>
    [SkippableFact]
    public void PlayOrderAgreesWithTheMapsExits()
    {
        var game = TestData.RequireHP1();
        var f = Flow();
        var csv = Path.Combine(TestData.Work("convert"), "hp1", "levels", "transitions.csv");
        Skip.IfNot(File.Exists(csv), "transitions.csv not present");
        var exits = File.ReadAllLines(csv).Skip(1).Select(l => l.Split(','))
            .Where(p => p.Length > 3 && !p[2].Contains("StoryBook", StringComparison.OrdinalIgnoreCase))
            .Select(p => (Map: p[0], Target: Hp1LevelFlow.MapOfUrl(p[3]))).ToList();
        foreach (var l in f.Story)
        {
            string expect = f.NextStoryMap(l.Map) ?? "startup";
            var mine = exits.Where(e => e.Map.Equals(l.Map, StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.True(mine.Count > 0, l.Map + " has no exit");
            foreach (var e in mine) Assert.True(e.Target.Equals(expect, StringComparison.OrdinalIgnoreCase), $"{l.Map} exits to {e.Target}, play order says {expect}");
            var lm = Unreal.Formats.Levels.LevelMap.Load(game.Packages, l.Map);
            bool broomPawn = lm.Actors.Any(a => a != null && a.ClassName.Equals("BroomHarry", StringComparison.OrdinalIgnoreCase));
            Assert.True(broomPawn == l.IsBroom, $"{l.Map}: BroomHarry placed {broomPawn}, broom level {l.IsBroom}");
        }
    }

    // ------------------------------------------------------------------------------------------------ level flow

    sealed class FlowStep
    {
        public World World;
        public SimHost Host;
        public string Travel;
        public int Tick;
        public List<string> Events = new();
    }

    /// <summary>
    /// Loads a map with player 1, applies travel properties, lets the start-up cut scenes finish, triggers
    /// <paramref name="exitActor"/> (a TriggerChangeLevel or the level's exit CutScene, as its own trigger or touch would)
    /// and steps until the level asks to travel.
    /// </summary>
    FlowStep RunExit(string map, string exitActor, Dictionary<string, object> travel, int maxTicks, bool skipQuidditch = true)
    {
        var game = TestData.RequireHP1();
        var w = MapSmoke.Load(game, Tut1.Registry(), map);
        M48Flows.SkipBroomFlights(w, skipQuidditch);   // these M4.0 flows test the skip (M4.8: PlayBroomFlights off)
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var harry = host.PawnOf(0);
        Hp1LevelFlow.ApplyTravel(harry, travel);
        var s = new FlowStep { World = w, Host = host };
        // Let the level's own start-up cut scenes finish first (the exit is reached by walking, after them).
        int wait = 0;
        do { host.Step(host.Tick, null); }
        while (w.AllActors<CutScene>().Any(c => c.bPlaying) && wait++ < 60 * 300);
        var exit = w.FindActor(exitActor);
        Assert.NotNull(exit);
        // The touch cut scenes on the way to the exit have been played by then (bPlayOnce): Harry's scripted walk to the
        // exit cut scene's marks must not start them (e.g. Lev2_HogFront_2's Hagrid talk, CutScene0, lies on the path).
        foreach (var c in w.AllActors<CutScene>())
            if (c != exit && c.bTouchStarts && c.bPlayOnce && !c.bPlaying) c.bCanPlay = false;
        if (exit is CutScene cut && !cut.bTriggerStarts) exit.Touch(harry);   // touch-only cut scene: Harry walks into it
        else exit.Trigger(harry, harry);
        foreach (var e in w.Events) if (e.Kind == SimEventKind.Custom) s.Events.Add(e.Asset);
        for (int t = 0; t < maxTicks && Hp1LevelFlow.PendingTravel(w) == null; t++)
        {
            host.Step(host.Tick, null);
            foreach (var e in w.Events) if (e.Kind == SimEventKind.Custom) s.Events.Add(e.Asset);
        }
        s.Travel = Hp1LevelFlow.PendingTravel(w);
        s.Tick = host.Tick;
        if (s.Travel == null && exit is CutScene ec)
            _o.WriteLine($"  {exitActor} stalled: " + string.Join(" | ", ec.Cast.Select((x, i) => x.actorName == null ? null : $"{i}:{x.actorName.ObjectName.Text} L{x.nCurAction} wait {(x.bWaiting ? x.strWaitingFor : "-")} done {x.bFinished} state {x.actorName.GetStateName()}").Where(x => x != null)));
        _o.WriteLine($"{map}: {exitActor} → {s.Travel ?? "(no travel)"} @{s.Tick}; events {string.Join(" | ", s.Events.Where(e => e.StartsWith("ChangeLevel") || e.StartsWith("BroomSkip") || e.StartsWith("StoryBook")))}");
        return s;
    }

    /// <summary>
    /// M4.0 done-criterion: walking out of Lev_Tut1b (its exit cut scene CutScene5, CHANGELEVEL Lev_Tut2) skips the
    /// flying lesson into Lev_Tut3; the travel properties (beans, house points) arrive; Lev_Tut3 steps on.
    /// </summary>
    [SkippableFact]
    public void WalkingOutOfLevTut1bSkipsLevTut2IntoLevTut3()
    {
        var a = RunExit("Lev_Tut1b", "CutScene5", null, 60 * 120);
        Assert.Equal("Lev_Tut3", Hp1LevelFlow.MapOfUrl(a.Travel));
        Assert.Contains("BroomSkip:Lev_Tut2>Lev_Tut3", a.Events);
        Assert.Contains("ChangeLevel:Lev_Tut3", a.Events);
        var h = (Harry)a.Host.PawnOf(0);
        h.numBeans = 37;
        h.AddHousePoints(25);
        var travel = Hp1LevelFlow.CaptureTravel(h, Tut1.Registry());
        _o.WriteLine("travel: " + string.Join(", ", travel.Keys));
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), Hp1LevelFlow.MapOfUrl(a.Travel));
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var h3 = (Harry)host.PawnOf(0);
        Hp1LevelFlow.ApplyTravel(h3, travel);
        Assert.Equal(37, h3.numBeans);
        Assert.Equal(h.getNumHousePointsHarry(), h3.getNumHousePointsHarry());
        for (int t = 0; t < 600; t++) host.Step(host.Tick, null);
        Assert.Equal(37, h3.numBeans);
    }

    /// <summary>
    /// Chapter 2 grounds in order, each through its own exit: Lev2_Inc_B → HogFront_2 → (Lev2_RemChase skipped) →
    /// HogFront_3 → Fire2 → fire1 → Lev2_Quid1 (played with the Quidditch skip off, set explicitly).
    /// </summary>
    [SkippableFact]
    public void ChapterTwoFlowSkipsRemChaseAndReachesQuid1()
    {
        var route = new (string Map, string Exit)[]
        {
            ("Lev2_Inc_B", "TriggerChangeLevel1"), ("Lev2_HogFront_2", "CutScene5"), ("Lev2_HogFront_3", "CutScene3"),
            ("Lev2_Fire2", "CutScene0"), ("Lev2_fire1", "CutScene2"),
        };
        var expect = new[] { "Lev2_HogFront_2", "Lev2_HogFront_3", "Lev2_Fire2", "Lev2_fire1", "Lev2_Quid1" };
        Dictionary<string, object> travel = null;
        var visited = new List<string>();
        for (int i = 0; i < route.Length; i++)
        {
            var s = RunExit(route[i].Map, route[i].Exit, travel, 60 * 180, skipQuidditch: false);
            Assert.True(s.Travel != null, route[i].Map + " did not travel");
            string next = Hp1LevelFlow.MapOfUrl(s.Travel);
            Assert.Equal(expect[i], next, StringComparer.OrdinalIgnoreCase);
            visited.Add(next);
            travel = Hp1LevelFlow.CaptureTravel(s.Host.PawnOf(0), Tut1.Registry());
        }
        _o.WriteLine("Lev2_Inc_B → " + string.Join(" → ", visited));
    }

    // ------------------------------------------------------------------------------------------------ spectators

    /// <summary>
    /// AD1: the spell lesson is a player-1-only section. Players 2/3 are hidden, do not collide, get no input; a player
    /// joining during it spectates; the section survives a snapshot; when the lesson ends they come back beside player 1.
    /// </summary>
    [SkippableFact]
    public void SpellLessonIsPlayerOneOnly()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(1);
        var p2 = (Harry)host.PawnOf(1);
        MagicHarness.Run(w, 2);
        var flags = (p2.bCollideActors, p2.bBlockActors, p2.bBlockPlayers);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        slt.Trigger(p2, p2);                               // even when player 2 triggers it, player 1 plays
        Assert.Same(h, slt.Player);
        Assert.Equal("SpellLesson", host.SoloSection);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.Custom && e.Asset == "SoloSectionBegin:SpellLesson");
        Assert.True(host.IsSpectating(1));
        Assert.True(p2.bHidden);
        Assert.False(p2.bCollideActors || p2.bBlockActors || p2.bBlockPlayers);
        var before = p2.Location;
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, MagicHarness.Dt);
        for (int t = 0; t < 60; t++) { w.SetInput(0, InputFrame.Empty); w.SetInput(1, fwd); w.Tick(MagicHarness.Dt); }
        Assert.True((p2.Location - before).Size2D() < 1f, "a spectator moved with input");
        Assert.Equal(0f, p2.Acceleration.Size2D());
        bool added = host.AddPlayer(2);
        var p3 = (Harry)host.PawnOf(2);
        _o.WriteLine($"added {added} p3 {p3?.ObjectName} solo {w.InSoloSection} spect {p3?.bSoloSpectator} hidden {p3?.bHidden} state {p3?.GetStateName()}");
        Assert.True(p3.bSoloSpectator && p3.bHidden);
        // snapshot round trip keeps the section
        var bytes = host.Snapshot();
        var w2 = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        Snapshot.Restore(w2, bytes);
        Assert.Equal("SpellLesson", w2.SoloSection.Text);
        // the lesson ends (SpellLearnTrigger.Destroyed): spectators back beside player 1
        slt.Destroy();
        Assert.Equal("", host.SoloSection);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.Custom && e.Asset == "SoloSectionEnd:SpellLesson");
        foreach (var p in new[] { p2, p3 })
        {
            _o.WriteLine($"{p.ObjectName} at {p.Location}, player 1 at {h.Location}: {(p.Location - h.Location).Size2D()}");
            Assert.False(p.bSoloSpectator);
            Assert.False(p.bHidden);
            Assert.Equal(flags, (p.bCollideActors, p.bBlockActors, p.bBlockPlayers));
            Assert.InRange((p.Location - h.Location).Size2D(), 1f, 250f);
        }
        w.SetInput(0, InputFrame.Empty); w.SetInput(1, fwd); w.Tick(MagicHarness.Dt);
        Assert.True(p2.Acceleration.Size2D() > 0f, "player 2 has no input after the section");
    }

    // ------------------------------------------------------------------------------------------------ late-join music

    /// <summary>A co-op player joining after MusicEvents fired gets player 1's current song (not the original: co-op).</summary>
    [SkippableFact]
    public void LateJoinerGetsTheCurrentSong()
    {
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var p1 = host.PawnOf(0);
        int t = 0;
        while (p1.Song.IsNone && t++ < 60 * 120) host.Step(host.Tick, null);
        Assert.False(p1.Song.IsNone, "no music event fired for player 1");
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        _o.WriteLine($"player 1 song {p1.Song.Path} section {p1.SongSection} after {t} ticks, clock {p1.SongTime}");
        host.AddPlayer(1);
        var p2 = host.PawnOf(1);
        Assert.Equal(p1.Song, p2.Song);
        Assert.Equal(p1.SongSection, p2.SongSection);
        Assert.Equal(p1.SongTime, p2.SongTime);
        Assert.Equal(p1.bSongFinished, p2.bSongFinished);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.PlayMusic && e.Source == p2 && e.Asset == p1.Song.Path);
    }
}
