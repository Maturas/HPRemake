using System.Collections.Generic;
using System.Linq;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner feedback FB1119 round 2 (docs/milestones/FB1119.md, L63-L72), simulation side.
/// </summary>
public sealed class FB1119bSimTests
{
    readonly ITestOutputHelper _o;
    public FB1119bSimTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// L64 (several songs at once in the Grand Staircase): every level-start scene of Grandstaircase_hub sends "Trigger
    /// GrandStairMusic", the Tag of three NewMusicTriggers screened by GState. In the original (reference launcher,
    /// work\ref\hp2\traces\fbrender\gs130_music_events.csv: Entryhall_hub, SetGState GSTATE130, TriggerChangeLevel1) only
    /// NewMusicTrigger2 sets Triggered (frame 54); the screened NewMusicTrigger5/10 stay untriggered. The sim started all
    /// three songs (the screened triggers' 'Trigger' probe re-enabled by SetInitialState).
    /// </summary>
    [SkippableTheory]
    [InlineData("GSTATE020", "NewMusicTrigger2", "hogwarts_neutral_mx.ogg")]
    [InlineData("GSTATE130", "NewMusicTrigger2", "hogwarts_neutral_mx.ogg")]
    [InlineData("GSTATE145", "NewMusicTrigger5", "sm_wwa_willowLevel1p_01_part1.ogg")]
    public void L64GrandStaircaseStartsOneSongForTheState(string gs, string trigger, string song)
    {
        var started = new List<(int f, string song, string by)>();
        var triggered = new HashSet<string>();
        H24TransitionTests.Leg("Grandstaircase_hub", new Dictionary<string, object> { ["CurrentGameState"] = gs, ["PreviousLevelName"] = "Entryhall_hub" }, 40, 400, null, null,
            (run, f) =>
            {
                foreach (var e in run.World.Events)
                    if (e.Kind == SimEventKind.StreamMusic) started.Add((f, e.Asset, e.Source?.ObjectName.ToString()));
                foreach (var t in run.World.Actors.OfType<NewMusicTrigger>()) if (t.Triggered) triggered.Add(t.ObjectName.ToString());
            });
        _o.WriteLine($"{gs}: started {string.Join(", ", started.Select(s => $"{s.f} {s.song} by {s.by}"))}; triggered {string.Join(", ", triggered)}");
        Assert.Single(started);
        Assert.Equal(trigger, started[0].by);
        Assert.Equal(song, started[0].song);
        Assert.Equal(new[] { trigger }, triggered.ToArray());
    }

    /// <summary>
    /// L72 (the Lumos gargoyle does not animate): the simulation plays it — Lumos on gargoyle3 (Adv3DungeonQuest) goes to
    /// Green, change2green at rate 0.34 and the wing/roar sounds 1.0 / 1.25 / 2.43 s later (golden adv3_lumos: Green at
    /// 264, Fawkes_wing_flap 325). The drawn mesh did not follow because Unity skipped bStatic actors (Hp2Simulation).
    /// </summary>
    [SkippableFact]
    public void L72GargoyleTurnsGreenWithItsAnimation()
    {
        var seq = new List<string>();
        int lumos = 400, wing = -1;
        H24TransitionTests.Leg("Adv3DungeonQuest", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE060" }, 40, 600, null,
            new Dictionary<int, System.Action<H22FlowTests.Run>> { [lumos] = run => { var g = (gargoyle)run.World.FindActor("gargoyle3"); g.HandleSpellLumos(null, g.Location); } },
            (run, f) =>
            {
                var g = (gargoyle)run.World.FindActor("gargoyle3");
                string s = g.AnimSequence.ToString();
                if (seq.Count == 0 || seq[^1] != s) seq.Add(s);
                foreach (var e in run.World.Events)
                    if (wing < 0 && e.Source == g && e.Kind == SimEventKind.PlaySound && e.Asset.Contains("Fawkes_wing_flap")) wing = f;
            });
        _o.WriteLine($"sequences {string.Join(" > ", seq)}; wing flap {wing - lumos} ticks after Lumos");
        Assert.Contains("change2green", seq);
        Assert.InRange(wing - lumos, 59, 62);
    }
}
