using System.Globalization;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Golden checks of the trace agent's engine findings (docs/specs/hp1-tut1-traces.md §5/§7; M3 finish, item 4), each
/// replaying an M3 recording's inputs from the map load (M3Golden): cut-scene pace (one script line per cast member and
/// tick, empty lines included), dialog/subtitle duration (sound length + 0.5 s), music boost ramp, the DADA door
/// re-trigger, and Target.StopEffect's per-tick slot sound while nothing is locked. Every watched change and every
/// sound (RNG-timed croaks/head squeaks excluded) must happen on the original's tick.
/// </summary>
public class M3EngineFindingsGoldenTests
{
    readonly ITestOutputHelper _o;
    public M3EngineFindingsGoldenTests(ITestOutputHelper o) { _o = o; }

    static bool RngTimed(string sound) => sound.IndexOf("frog_ribbit", StringComparison.OrdinalIgnoreCase) >= 0
        || sound.IndexOf("armor_head_move", StringComparison.OrdinalIgnoreCase) >= 0;

    static void Music(M3Golden g) =>
        g.Watch.Add(("harry0", "PercentMusicVolume", w => ((PlayerPawn)w.FindActor("harry0")).PercentMusicVolume.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// intro: CutScene4's seven cast threads advance one line per tick (empty lines too: intro@2..10), Dumbledore's five
    /// subtitles last GetSoundDuration + 0.5 s (111DumbledoreInfo1: 1102–1553 = 451 ticks), the hand-over at 3461, the
    /// music boost ramps (MusicEvent5: PercentMusicVolume 70 → 100, one value per tick).
    /// </summary>
    [SkippableFact]
    public void IntroLinePaceSubtitlesAndHandOver()
    {
        Skip.IfNot(M3Events.Exists("intro"), "m3 trace intro not recorded");
        // Tut1McGonagall4 stands in the BSP's outside zone: both fall out of the world at tick 2, but the original's
        // Pawn.FellOutOfWorld → Died → state Dying destroys her 0.3 s later (20); HP.Sim's Actor.FellOutOfWorld destroys
        // at once (Pawn death not ported, open item).
        var g = M3Golden.Run("intro", new[] { "harry0" }, s => s.Contains(" gen_") || s.Contains("ActorShadow") || s == "destroy Tut1McGonagall4", _o,
            cutScene: "CutScene4", configure: Music, rngTimedSound: RngTimed);
        Assert.Empty(g.WatchMismatches);
        Assert.Empty(g.SoundMismatches);
        // The subtitle rule itself, from the original's watch rows: on 1102, off 1553 = duration + 0.5 s.
        var ev = M3Events.Load("intro");
        var on = ev.Rows.First(r => r.Kind == "set" && r.Actor == "HPHud0" && r.Key == "curIconMessage.valid" && r.Value == "True" && r.Frame > 1000);
        var off = ev.Rows.First(r => r.Kind == "set" && r.Actor == "HPHud0" && r.Key == "curIconMessage.valid" && r.Value == "False" && r.Frame > on.Frame);
        var p = new M3Player("intro");
        float dur = p.World.Sounds.GetSoundDuration("AllDialog.111DumbledoreInfo1") + 0.5f;
        _o.WriteLine($"subtitle {on.Frame}..{off.Frame} = {off.Frame - on.Frame} ticks; sound + 0.5 s = {dur} s = {dur * 60f} ticks");
        Assert.Equal(451, off.Frame - on.Frame);
        Assert.Equal(451, (int)(dur * 60f));   // 7.531 s = 451.87 ticks: the countdown ends on the 451st tick
    }

    /// <summary>
    /// class: the Malfoy/Hermione/Quirrell scenes line by line, subtitles; the DADA door: opened by Malfoy's TRIGGER (5130), the second
    /// TRIGGER DADA1 of CutScene59 closes it (TriggerToggle: 6171 wood_door_close2, 6292 door_closed1).
    /// </summary>
    [SkippableFact]
    public void ClassScenesSubtitlesAndDadaDoor()
    {
        Skip.IfNot(M3Events.Exists("class"), "m3 trace class not recorded");
        var g = M3Golden.Run("class", new[] { "harry0" }, s => s.Contains(" gen_") || s.Contains("ActorShadow"), _o,
            cutScene: "CutScene59", rngTimedSound: RngTimed, configure: gg =>
            {
                // Not watched here: PercentMusicVolume/Song. The launcher's teleport (3540) lands Harry inside two
                // CT_Box music triggers' cylinders (Trigger1 → MU8, Trigger29 → MU13 silence); the original fires only
                // MU8 (its UBox point check), HP.Sim's cylinder point check fires both (open item, hp1-tut1-traces.md
                // §6a). The boost ramp itself is checked in the intro (MusicEvent5).
                gg.Watch.Add(("Mover58", "KeyNum", w => ((Mover)w.FindActor("Mover58")).KeyNum.ToString(CultureInfo.InvariantCulture)));
                gg.Watch.Add(("Mover58", "bInterpolating", w => ((Mover)w.FindActor("Mover58")).bInterpolating.ToString()));
                foreach (var cs in new[] { "CutScene1", "CutScene58" })
                    for (int i = 0; i < 7; i++)
                    {
                        int c = i; string n = cs;
                        gg.Watch.Add((n, $"Cast[{c}].nCurAction", w => (w.FindActor(n) as CutScene)?.Cast[c].nCurAction.ToString(CultureInfo.InvariantCulture)));
                    }
            });
        Assert.Empty(g.WatchMismatches);
        Assert.Empty(g.SoundMismatches);
    }

    /// <summary>
    /// lesson_complete: the whole Flipendo lesson (four full-marks draws, final score, CutScene60) to CutScene60's
    /// CHANGELEVEL Lev_tut1b (original: lesson trigger destroyed 13725, level change 14649 = 924 ticks later).
    /// Quirrell's lines between the draws are SpellLearnTrigger.SayRandom picks (engine RNG, no parity with the
    /// original): their lengths move each Draw state by a few hundred ticks, so a frame-exact replay draws at the wrong
    /// time. The replay therefore re-aligns each recorded stroke with the simulation's own Draw entry (as
    /// MagicLessonGoldenTests does for one stroke); everything after the last judge is deterministic and must keep the
    /// original's spacing to the tick. Optionally (<paramref name="players"/> &gt; 1) with co-op players.
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void LessonCompleteChangesLevelOnTheOriginalSchedule(int players)
    {
        Skip.IfNot(M3Events.Exists("lesson_complete"), "m3 trace lesson_complete not recorded");
        var ev = M3Events.Load("lesson_complete");
        var origDraw = ev.Rows.Where(r => r.Kind == "set" && r.Actor == "SpellLearnTrigger0" && r.Key == "@State" && r.Value == "Draw").Select(r => r.Frame).ToList();
        int origEnd = ev.Rows.First(r => r.Kind == "destroy" && r.Actor == "SpellLearnTrigger0").Frame;
        int origLevel = ev.Rows.First(r => r.Kind == "level").Frame;
        Assert.Equal(new[] { 7715, 9217, 10706, 12186 }, origDraw);
        Assert.Equal(13725, origEnd);
        Assert.Equal(14649, origLevel);

        var p = new M3Player("lesson_complete");
        SimHost host = null;
        if (players > 1)
        {
            host = new SimHost(p.World) { PlayerClass = typeof(HP.Game.HP1.HarryPotter.Harry) };
            for (int s = 1; s < players; s++) host.AddPlayer(s);
        }
        p.SegmentStarts.AddRange(origDraw);   // stroke n's ops wait for the simulation's n-th Draw
        var slt = (SpellLearnTrigger)p.World.FindActor("SpellLearnTrigger0");
        var simDraw = new List<int>();
        var scores = new List<float>();
        int simEnd = -1, simLevel = -1;
        string lastState = "";
        bool wasJudge = false;
        while (true)
        {
            // Co-op party rule (owner 2026-11-12, docs/specs/coop-rules.md §3): cut-scene / lesson volumes wait for the
            // whole party, so the partners follow player 1 (kept behind him, without touch notification).
            if (host != null) CoopFollow(p.World, (PlayerPawn)p.Harry, host, players);
            if (!p.Step()) break;
            int k = p.Tick;
            if (!slt.bDeleteMe)
            {
                string st = slt.GetStateName().Text;
                if (st == "Draw" && lastState != "Draw" && simDraw.Count < origDraw.Count)
                {
                    int n = simDraw.Count;
                    simDraw.Add(k);
                    p.SegmentShift[n + 1] = k - origDraw[n];
                }
                if (st == "Judge" && !wasJudge) scores.Add(slt.Success);
                wasJudge = st == "Judge";
                lastState = st;
            }
            else if (simEnd < 0) simEnd = k;
            foreach (var e in p.World.Events)
                if (e.Kind == SimEventKind.Custom && e.Asset != null && e.Asset.StartsWith("ChangeLevel:") && simLevel < 0) simLevel = k;
            if (simLevel > 0) break;
            if (k > origLevel + 3000) break;
        }
        _o.WriteLine($"{players} player(s): Draw at {string.Join(", ", simDraw)} (original {string.Join(", ", origDraw)}); scores {string.Join(", ", scores)}; " +
                     $"lesson end {simEnd} (original {origEnd}); level change {simLevel} (original {origLevel}); Harry points {((baseHarry)p.Harry).getNumHousePointsHarry()}");
        Assert.Equal(4, simDraw.Count);
        Assert.Equal(new[] { 1f, 1f, 1f, 1f }, scores);
        Assert.Equal(50, ((baseHarry)p.Harry).getNumHousePointsHarry());
        Assert.True(simEnd > 0 && simLevel > 0);
        Assert.Equal(origLevel - origEnd, simLevel - simEnd);                                       // 924 ticks
        Assert.Equal(origEnd - origDraw[3], simEnd - simDraw[3]);                                   // the last judge and final score
    }

    /// <summary>Puts the visible partners 36/72 uu behind player 1 (FarMoveActor without checks: no touches), still.</summary>
    static void CoopFollow(World w, PlayerPawn lead, SimHost host, int players)
    {
        var back = Coords.FromRotation(new Rotator(0, lead.Rotation.Yaw, 0)).XAxis * -36f;
        for (int s = 1; s < players; s++)
        {
            var pp = host.PawnOf(s);
            if (pp == null || pp.bCoopCutHidden || pp.bSoloSpectator) continue;
            if (lead.bCoopGatherFrozen)
            {
                w.SetInput(s, new InputFrame { ExecCustom = InputFrame.ExecCoopTeleport });
                continue;
            }
            w.SetInput(s, InputFrame.Empty);
            var spot = lead.Location + back * s;
            if (w.FindSpot(pp.GetCylinderExtent(), ref spot)) w.FarMoveActor(pp, spot, false, true);
            pp.Velocity = pp.Acceleration = Vector.Zero;
        }
    }

    /// <summary>
    /// knight: with nothing locked, Target.StopEffect replays spell_off_target3 on slot 1 every tick (3600–3645, twice
    /// at 3600) — each on the original's tick; the cast fizzles (spellnone, destroyed 3662).
    /// </summary>
    [SkippableFact]
    public void KnightOffTargetSoundEveryTick()
    {
        Skip.IfNot(M3Events.Exists("knight"), "m3 trace knight not recorded");
        var g = M3Golden.Run("knight", new[] { "harry0", "spellnone0" }, s => s.Contains(" gen_") || s.Contains("ActorShadow"), _o, rngTimedSound: RngTimed);
        Assert.Empty(g.SoundMismatches);
        Assert.Empty(g.SpawnMismatches);
        Assert.Empty(g.WatchMismatches);
        var ev = M3Events.Load("knight");
        int offTicks = ev.Rows.Count(r => r.Kind == "playsound" && r.Key.EndsWith("spell_off_target3"));
        _o.WriteLine($"spell_off_target3 plays: {offTicks}");
        Assert.True(offTicks >= 46);
    }
}
