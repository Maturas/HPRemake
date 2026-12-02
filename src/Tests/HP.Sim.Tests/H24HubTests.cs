using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.4 goldens (work\ref\hp2\traces\h2_4, docs/specs/hp2-hubs-traces.md §2): hub maps reached by the recordings' travel
/// at global frame 40 (map tick k = frame 40 + k), loaded here with the same travel values.
/// </summary>
public class H24HubTests
{
    readonly ITestOutputHelper _o;
    public H24HubTests(ITestOutputHelper o) { _o = o; }

    internal static H22FlowTests.Run Hub(string map, string gstate, string from, int arrival, int lastFrame,
        Dictionary<int, Action<H22FlowTests.Run>> before, Action<H22FlowTests.Run, int> each)
    {
        var game = TestData.RequireHP2();
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = gstate, ["PreviousLevelName"] = from };
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, travel);
        var host = new SimHost(w);
        host.AddPlayer(0);
        var r = new H22FlowTests.Run { World = w, Host = host };
        for (int frame = arrival + 1; frame <= lastFrame && Hp2LevelFlow.PendingTravel(w) == null; frame++)
        {
            if (before != null && before.TryGetValue(frame, out var act)) act(r);
            host.Step(host.Tick, null);
            r.Ticks = frame;
            each?.Invoke(r, frame);
        }
        r.Travel = Hp2LevelFlow.PendingTravel(w);
        return r;
    }

    /// <summary>
    /// Golden hub_cardlock: Grandstaircase_hub in GSTATE020; GiveAllCardsToHarry at 200 (the recording's console command);
    /// Harry teleported into CardLockTrigger0 at 400 → SendLockMessages: Mover1 401, Mover4 521, Mover2 641, Mover3 761,
    /// the lock items cleared at 460/580/700/820, NormalTrigger again at 820, the last mover stops at 940.
    /// </summary>
    [SkippableFact]
    public void CardLockOpensTheFourLocks()
    {
        var exp = H23WillowTests.Events("h2_4", "hub_cardlock").Where(e => e.f >= 200 && e.f <= 1000 &&
            ((e.cls == "Mover" && (e.actor is "Mover1" or "Mover2" or "Mover3" or "Mover4") && (e.key == "KeyNum" || e.key == "bInterpolating"))
             || (e.cls.StartsWith("StatusItemLock") && e.key == "nCount") || (e.cls == "CardLockTrigger" && e.key == "@State")))
            .Select(e => $"{e.f:00000} {(e.cls.StartsWith("StatusItemLock") ? e.cls : e.actor)}.{e.key} = {e.v}").ToHashSet();
        var act = new HashSet<string>();
        var last = new Dictionary<string, string>();
        var r = Hub("Grandstaircase_hub", "GSTATE020", "Entryhall_hub", 40, 1000, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run => ((harry)run.Host.PawnOf(0)).managerStatus.GiveAllCardsToHarry(),
            [400] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), -1950, -5440, 950, 32768),
        }, (run, f) =>
        {
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!first && f >= 200) act.Add($"{f:00000} {k} = {v}"); }
            foreach (var n in new[] { "Mover1", "Mover2", "Mover3", "Mover4" })
                if (run.World.FindActor(n) is Mover m) { Note(n + ".KeyNum", m.KeyNum.ToString()); Note(n + ".bInterpolating", m.bInterpolating ? "True" : "False"); }
            if (run.World.FindActor("CardLockTrigger0") is Actor t) Note("CardLockTrigger0.@State", t.GetStateName().ToString());
            var h = (harry)run.Host.PawnOf(0);
            foreach (var li in run.World.AllActors<StatusItem>())
                if (li.GetType().Name.StartsWith("StatusItemLock") && li.sgParent?.smParent == h.managerStatus) Note(li.GetType().Name + ".nCount", li.nCount.ToString());
        });
        foreach (var m in exp.Except(act).OrderBy(x => x)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}");
        var hh = (harry)r.Host.PawnOf(0);
        _o.WriteLine($"cards bronze/silver/gold " + string.Join("/", new[] { typeof(StatusItemBronzeCards), typeof(StatusItemSilverCards), typeof(StatusItemGoldCards) }
            .Select(t => hh.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), t).nCount)));
        Assert.Equal(50, hh.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards)).nCount);
        Assert.Equal(40, hh.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemSilverCards)).nCount);
        Assert.Equal(11, hh.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemGoldCards)).nCount);
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
    }
}
