using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.4 day transitions (docs/milestones/H2.4.md; goldens hub_transition_a/_b, docs/specs/hp2-hubs-traces.md §2): the
/// recordings enter Transition at frame 40 from Grandstaircase_hub in GSTATE010 (A) / GSTATE040 (B); the day's cut scene
/// updates the house points and changes the GState, its TriggerChangeLevel travels to Entryhall_hub, whose arrival scenes
/// run; A then walks on to Grounds_hub. Each next map is loaded here with the travel the previous one captured
/// (Hp2LevelFlow.CaptureTravel: PreClientTravel + travel properties), so the chain carries GState, PreviousLevelName and
/// the HUD counters as the original does.
/// </summary>
public class H24TransitionTests
{
    readonly ITestOutputHelper _o;
    public H24TransitionTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Loads <paramref name="map"/> with <paramref name="travel"/>, arrival at global frame <paramref name="arrival"/>,
    /// steps to <paramref name="lastFrame"/> or the next travel; records the cut-scene / thread / Harry state changes.</summary>
    internal static H22FlowTests.Run Leg(string map, Dictionary<string, object> travel, int arrival, int lastFrame,
        List<(int f, string k, string v)> changes, Dictionary<int, Action<H22FlowTests.Run>> before = null, Action<H22FlowTests.Run, int> each = null,
        Func<int, List<DeviceInput>> input = null, Action<H22FlowTests.Run, int> beforeEach = null, int players = 1)
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, travel);
        var host = new SimHost(w);
        // co-op runs (O2, not the original): the partners possessed with player 1 before the first tick
        for (int i = 0; i < players; i++) host.AddPlayer(i);
        var r = new H22FlowTests.Run { World = w, Host = host };
        var rec = H22FlowTests.Recorder(changes ?? new List<(int, string, string)>());
        for (int frame = arrival + 1; frame <= lastFrame && Hp2LevelFlow.PendingTravel(w) == null; frame++)
        {
            if (before != null && before.TryGetValue(frame, out var act)) act(r);
            beforeEach?.Invoke(r, frame);
            host.Step(host.Tick, input?.Invoke(frame));
            r.Ticks = frame;
            rec(r, frame - 1);
            each?.Invoke(r, frame);
        }
        r.Travel = Hp2LevelFlow.PendingTravel(w);
        return r;
    }

    static Dictionary<string, object> Leave(H22FlowTests.Run r) =>
        Hp2LevelFlow.CaptureTravel((PlayerPawn)r.Host.PawnOf(0), H22FlowTests.Registry(TestData.RequireHP2()));

    static int Pts<T>(H22FlowTests.Run r) where T : StatusItem =>
        ((harry)r.Host.PawnOf(0)).managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(T)).nCount;

    /// <summary>Spawned names carry a process-wide per-class counter in the original (CutScriptDisk52 in the second map,
    /// the player's Harry0/Harry1): compared without the number.</summary>
    internal static string Norm(string k) => System.Text.RegularExpressions.Regex.Replace(k, @"^(CutScriptDisk|Harry)\d+\.", "$1.");

    int CompareRange(List<(int f, string k, string v)> exp, List<(int f, string k, string v)> act, int from, int to, Func<(int f, string k, string v), int> shift = null)
        => CompareRange(_o, exp, act, from, to, shift);

    internal static int CompareRange(ITestOutputHelper _o, List<(int f, string k, string v)> exp, List<(int f, string k, string v)> act, int from, int to, Func<(int f, string k, string v), int> shift = null)
    {
        var keys = new HashSet<string>(exp.Select(x => Norm(x.k)));
        var e = new HashSet<string>(exp.Where(x => x.f >= from && x.f <= to).Select(x => $"{x.f:00000} {Norm(x.k)} = {x.v}"));
        var a = new HashSet<string>(act.Where(x => x.f >= from && x.f <= to && keys.Contains(Norm(x.k)))
            .Select(x => $"{x.f + (shift?.Invoke(x) ?? 0):00000} {Norm(x.k)} = {x.v}"));
        foreach (var m in e.Except(a).OrderBy(x => x, StringComparer.Ordinal).Take(25)) _o.WriteLine("missing " + m);
        foreach (var m in a.Except(e).OrderBy(x => x, StringComparer.Ordinal).Take(25)) _o.WriteLine("extra   " + m);
        int match = e.Intersect(a).Count();
        _o.WriteLine($"frames {from}-{to}: expected {e.Count}, matched {match}, extra {a.Except(e).Count()}");
        return e.Count - match + a.Except(e).Count();
    }

    /// <summary>
    /// Golden hub_transition_a: Transition in GSTATE010 → CutScene7 01050TransitionA (54) → narrator lines → house points
    /// A (Ravenclaw/Hufflepuff 15–50, Slytherin 40–80; values from the random stream) → GSTATE020 →
    /// TriggerChangeLevel_EntryHall020 → Entryhall_hub at 1196 (SmartStart "from Transition"): CutScene5 + CutScene74
    /// (GoToDADA) 1210, control 2204. Then Entryhall_hub's TriggerChangeLevel2 → Grounds_hub (the recording walks into it,
    /// touching it in frame 2557; here it is triggered then): CutScene8 + CutScene24 2571–3231, control 3221 (Harry's
    /// scripted walk there is 3 frames late, compared relative).
    /// </summary>
    [SkippableFact]
    public void TransitionADayRunsToEntryHallAndGrounds()
    {
        var exp = H22FlowTests.TraceChanges("h2_4", "hub_transition_a", 3300);
        var act = new List<(int f, string k, string v)>();
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE010", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var t = Leg("Transition", start, 40, 1300, act);
        foreach (var e in CutDiagnostics.Errors(t.World).Take(20)) _o.WriteLine("CutError " + e);
        int r = Pts<StatusItemRavenclawPts>(t), h = Pts<StatusItemHufflePuffPts>(t), s = Pts<StatusItemSlytherinPts>(t);
        _o.WriteLine($"Transition → {t.Travel} at {t.Ticks} (1196); house points R {r} H {h} S {s} (recording 15/17/41)");
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(t.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(1196, t.Ticks);
        Assert.InRange(r, 15, 50);
        Assert.InRange(h, 15, 50);
        Assert.InRange(s, 40, 80);
        Assert.True(r != h && h != s && r != s);
        int diff = CompareRange(exp, act, 41, 1195);

        var travel = Leave(t);
        Assert.Equal("gstate020", (string)travel["CurrentGameState"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Transition", (string)travel["PreviousLevelName"], StringComparer.OrdinalIgnoreCase);
        int control = 0;
        var eh = Leg("Entryhall_hub", travel, 1196, 2600, act, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2557] = run => ((TriggerChangeLevel)run.World.FindActor("TriggerChangeLevel2")).ProcessTrigger(),
        }, (run, f) => { if (control == 0 && f > 1300 && run.Host.PawnOf(0).GetStateName().ToString() == "PlayerWalking") control = f; });
        foreach (var e in CutDiagnostics.Errors(eh.World).Take(20)) _o.WriteLine("CutError " + e);
        var hh = (harry)eh.Host.PawnOf(0);
        _o.WriteLine($"Entryhall_hub: control {control} (2204) → {eh.Travel} at {eh.Ticks} (2557); arrival {hh.Location}; R {Pts<StatusItemRavenclawPts>(eh)}");
        Assert.Equal(r, Pts<StatusItemRavenclawPts>(eh));   // the counters travelled
        Assert.Equal(s, Pts<StatusItemSlytherinPts>(eh));
        Assert.Equal(2204, control);
        Assert.Equal("Grounds_hub", Hp2LevelFlow.MapOfUrl(eh.Travel), StringComparer.OrdinalIgnoreCase);
        diff += CompareRange(exp, act, 1197, 2555);

        travel = Leave(eh);
        Assert.Equal("Entryhall_hub", (string)travel["PreviousLevelName"], StringComparer.OrdinalIgnoreCase);
        control = 0;
        // The recording walks into the level change with Up held (2470-2650): the key stays down on the new level, so Harry
        // runs from his SmartStart until the arrival scene captures him (2571). (H2.6: this held key, not the cut-scene walk,
        // made the scripted RunTo arrive 3 frames late in H2.4.)
        var g = Leg("Grounds_hub", travel, 2557, 3300, act, null,
            (run, f) => { if (control == 0 && f > 2600 && run.Host.PawnOf(0).GetStateName().ToString() == "PlayerWalking") control = f; },
            f => f <= 2650 ? new List<DeviceInput> { new DeviceInput { aForward = 1f } } : null);
        foreach (var e in CutDiagnostics.Errors(g.World).Take(20)) _o.WriteLine("CutError " + e);
        var gh = (harry)g.Host.PawnOf(0);
        _o.WriteLine($"Grounds_hub: control {control} (3221); ran to {g.Ticks}, travel {g.Travel}; Harry {gh.ObjectName} {gh.GetStateName()} {gh.CurrentGameState} at {gh.Location}");
        Assert.Equal(h, Pts<StatusItemHufflePuffPts>(g));
        // Harry's first scripted RunTo (HarryHagridMark1, 2632) and the TurnTo after it; later changes compared relative to it.
        int ourTurn = act.FirstOrDefault(x => x.f > 2632 && Norm(x.k) == "Harry.@State" && x.v == "stateTurningTo").f;
        int walkShift = 2721 - ourTurn;
        _o.WriteLine($"walk shift {walkShift}");
        diff += CompareRange(exp, act, 2558, 3300,
            x => x.f >= ourTurn && x.f <= control && (Norm(x.k) == "Harry.@State" || Norm(x.k).StartsWith("CutScriptDisk.")) ? walkShift : 0);
        Assert.Equal(0, walkShift);   // H2.6: exact (the held Up key on arrival; was -3)
        Assert.Equal(3221, control + walkShift);
        Assert.Equal(0, diff);
    }

    /// <summary>
    /// Golden hub_transition_b: Transition in GSTATE040 → CutScene0 03100TransitionB (house points B, no GState change) →
    /// Entryhall_hub at 1394: CutScene2 04020GoToPotions 1408–1918 + CutScene75, control 1898.
    /// </summary>
    [SkippableFact]
    public void TransitionBDayRunsToEntryHall()
    {
        var exp = H22FlowTests.TraceChanges("h2_4", "hub_transition_b", 2000);
        var act = new List<(int f, string k, string v)>();
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE040", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var t = Leg("Transition", start, 40, 1500, act);
        int r = Pts<StatusItemRavenclawPts>(t), h = Pts<StatusItemHufflePuffPts>(t), s = Pts<StatusItemSlytherinPts>(t);
        _o.WriteLine($"Transition → {t.Travel} at {t.Ticks} (1394); house points R {r} H {h} S {s}");
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(t.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(1394, t.Ticks);
        Assert.InRange(r, 35, 70);
        Assert.InRange(h, 40, 75);
        Assert.InRange(s, 60, 110);
        int diff = CompareRange(exp, act, 41, 1393);
        int control = 0;
        var eh = Leg("Entryhall_hub", Leave(t), 1394, 2000, act, null,
            (run, f) => { if (control == 0 && run.Host.PawnOf(0).GetStateName().ToString() == "PlayerWalking" && f > 1420) control = f; });
        foreach (var e in CutDiagnostics.Errors(eh.World).Take(20)) _o.WriteLine("CutError " + e);
        _o.WriteLine($"Entryhall_hub: control {control} (1898)");
        diff += CompareRange(exp, act, 1395, 2000);
        Assert.Equal(1898, control);
        Assert.Equal(0, diff);
    }
}
