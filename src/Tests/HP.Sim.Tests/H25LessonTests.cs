using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.5 the Rictusempra lesson (golden h2_3 lesson_rictusempra, docs/specs/hp2-ch1-traces.md §2): Grandstaircase_hub entered
/// from Entryhall_hub in GSTATE020 at frame 40; teleport into CutScene4 (Lockhart's DADA class, r100) at 200; the class
/// intro triggers SpellLessonTrigger1 (GameIntro 2780); three rounds of arrows (12/16/24, all hit by the recording's taps),
/// +5/+10/+15 Gryffindor points, EndSpellLesson → CutScene6 → Ch1Rictusempra.
/// </summary>
public class H25LessonTests
{
    readonly ITestOutputHelper _o;
    public H25LessonTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The recording's taps (lesson_rictusempra.txt): one-frame arrow presses.</summary>
    internal static readonly (int f, char k)[] Taps =
    {
        (4656,'L'),(4685,'L'),(4714,'U'),(4845,'L'),(4869,'L'),(4898,'U'),(5046,'L'),(5076,'L'),(5109,'U'),(5244,'L'),(5267,'L'),(5293,'U'),
        (5986,'L'),(6015,'L'),(6044,'U'),(6074,'U'),(6175,'L'),(6199,'L'),(6228,'U'),(6260,'U'),(6376,'L'),(6406,'L'),(6439,'U'),(6470,'U'),
        (6574,'L'),(6597,'L'),(6623,'U'),(6654,'U'),(7319,'L'),(7348,'L'),(7377,'U'),(7407,'U'),(7436,'R'),(7460,'L'),(7508,'L'),(7532,'L'),
        (7561,'U'),(7593,'U'),(7621,'R'),(7652,'L'),(7709,'L'),(7739,'L'),(7772,'U'),(7803,'U'),(7831,'R'),(7863,'L'),(7907,'L'),(7930,'L'),
        (7956,'U'),(7987,'U'),(8018,'R'),(8049,'L'),
    };

    /// <summary>Every expected change matched by an actual change of the same key and value within <paramref name="tol"/>
    /// frames (and no extra changes of the expected keys); returns the number of differences.</summary>
    int CompareTol(List<(int f, string k, string v)> exp, List<(int f, string k, string v)> act, int tol)
    {
        var keys = new HashSet<string>(exp.Select(x => H24TransitionTests.Norm(x.k)));
        var a = act.Where(x => keys.Contains(H24TransitionTests.Norm(x.k))).ToList();
        int diffs = 0;
        foreach (var e in exp)
        {
            int i = a.FindIndex(x => H24TransitionTests.Norm(x.k) == H24TransitionTests.Norm(e.k) && x.v == e.v && Math.Abs(x.f - e.f) <= tol);
            if (i < 0) { _o.WriteLine($"missing {e.f:00000} {e.k} = {e.v}"); diffs++; }
            else a.RemoveAt(i);
        }
        foreach (var x in a) { _o.WriteLine($"extra   {x.f:00000} {x.k} = {x.v}"); diffs++; }
        return diffs;
    }

    internal static List<DeviceInput> TapInput(int frame, (int f, char k)[] taps)
    {
        foreach (var t in taps)
        {
            if (t.f != frame) continue;
            var d = new DeviceInput();
            switch (t.k) { case 'U': d.aForward = 1f; break; case 'D': d.aForward = -1f; break; case 'L': d.aTurn = -1f; break; case 'R': d.aTurn = 1f; break; }
            return new List<DeviceInput> { d };
        }
        return null;
    }

    [SkippableFact]
    public void RictusempraLessonPassesAsTheRecording()
    {
        var exp = H22FlowTests.TraceChanges("h2_3", "lesson_rictusempra", 9520);
        var act = new List<(int f, string k, string v)>();
        var lessonExp = H23WillowTests.Events("h2_3", "lesson_rictusempra")
            .Where(e => e.cls == "SpellLessonTrigger" || e.cls == "StatusItemGryffindorPts")
            .Select(e => $"{e.f:00000} {(e.cls == "StatusItemGryffindorPts" ? "Gryff" : e.actor)}.{e.key} = {e.v}").ToHashSet();
        var lessonAct = new HashSet<string>();
        var last = new Dictionary<string, string>();
        // The lesson (and the recording's taps, which follow the wand) is compared relative to its start (shift = 2780 - intro;
        // 0 since H2.6: the KW walking friction rule made Harry's scripted walk into the class exact, it was 2 frames early).
        int intro = 0, shift = 0;
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" };
        var r = H24TransitionTests.Leg("Grandstaircase_hub", start, 40, 9520, act, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), -1624, -7175, 1560, 16384),
        }, (run, f) =>
        {
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!first) lessonAct.Add($"{f:00000} {k} = {v}"); }
            var t = (SpellLessonTrigger)run.World.FindActor("SpellLessonTrigger1");
            if (intro == 0 && t.IsInState("GameIntro")) { intro = f; shift = 2780 - f; }
            f += shift;
            Note("SpellLessonTrigger1.@State", t.GetStateName().ToString());
            Note("SpellLessonTrigger1.nLevel", t.nLevel.ToString());
            Note("SpellLessonTrigger1.nHitPointHits", t.nHitPointHits.ToString());
            Note("SpellLessonTrigger1.nHitPointsInLevel", t.nHitPointsInLevel.ToString());
            Note("SpellLessonTrigger1.nHitPointsPassed", t.nHitPointsPassed.ToString());
            Note("SpellLessonTrigger1.nCurrTimesAround", t.nCurrTimesAround.ToString());
            var h = (harry)run.Host.PawnOf(0);
            var g = h.managerStatus?.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
            if (g != null) Note("Gryff.nCount", g.nCount.ToString());
        }, f => TapInput(f + shift, Taps));
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        _o.WriteLine($"travel {r.Travel} at {r.Ticks} (9460)");
        _o.WriteLine($"lesson start {intro} (2780), shift {shift}");
        // Before the lesson: exact (H2.6: Harry's walk into the class, 2 frames early before the KW friction rule, now exact); the class
        // scene's end and the end scene (CutScene6 → Ch1Rictusempra) relative to the lesson start / our CutScene6 start.
        int end = act.Where(x => x.k == "CutScene6.@State" && x.v == "Running").Select(x => x.f).DefaultIfEmpty(0).First();
        int endShift = 8783 - end;
        _o.WriteLine($"end scene {end} (8783), shift {endShift}");
        // The class scene (CutScene4) is Finished in the trigger's frame here, 30 frames (0.5 s) later in the original (open
        // item); in the end scene Harry's first TurnTo takes one frame less (his facing after the lesson) and the thread
        // follows it: those are compared within 30 / 1 frames.
        int diff = H24TransitionTests.CompareRange(_o, exp, act, 41, intro - 1)
                 + H24TransitionTests.CompareRange(_o, exp.Where(x => x.k != "CutScene4.@State").ToList(), act.Where(x => x.f >= intro && x.f < end).Select(x => (x.f + shift, x.k, x.v)).ToList(), 2780, 8782)
                 + CompareTol(exp.Where(x => x.k == "CutScene4.@State" && x.f >= 2780).ToList(), act.Where(x => x.k == "CutScene4.@State" && x.f >= intro).Select(x => (x.f + shift, x.k, x.v)).ToList(), 30)
                 + CompareTol(exp.Where(x => x.f >= 8783 && x.f <= 9460).ToList(), act.Where(x => x.f >= end && x.f < r.Ticks).Select(x => (x.f + endShift, x.k, x.v)).ToList(), 1);
        // (Changes in the travel frame itself are not in the recording: the recorder logs the new level's actors there.)
        foreach (var m in lessonExp.Except(lessonAct).OrderBy(x => x, StringComparer.Ordinal).Take(30)) _o.WriteLine("lesson missing " + m);
        foreach (var m in lessonAct.Except(lessonExp).OrderBy(x => x, StringComparer.Ordinal).Take(30)) _o.WriteLine("lesson extra   " + m);
        _o.WriteLine($"lesson: expected {lessonExp.Count}, matched {lessonExp.Intersect(lessonAct).Count()}, extra {lessonAct.Except(lessonExp).Count()}");
        Assert.Equal("Ch1Rictusempra", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(0, shift);   // H2.6: exact with the KW walking friction rule (was 2 frames early)
        Assert.Equal(30, ((harry)r.Host.PawnOf(0)).managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount);
        Assert.True(((harry)r.Host.PawnOf(0)).IsInSpellBook(ESpellType.SPELL_Rictusempra));
        Assert.Equal(0, diff);
        // Per key the same values in the same order. Exact frames: every hit (the recording's taps) and the lesson up to the
        // first arrows. The wand runs at exactly fWandSpeed along the straight segments; the original loses ~0.08 uu at
        // each point it reaches (its GetInterpolatedPosition near a segment's end is not ported), so later passes, round
        // ends and points come up to 9 frames early here (12 allowed); the end scene and the travel follow (9450 vs 9460).
        static List<(int f, string k, string v)> Parse(IEnumerable<string> xs) =>
            xs.Select(x => (int.Parse(x.Substring(0, 5)), x.Substring(6, x.IndexOf(" = ") - 6), x.Substring(x.IndexOf(" = ") + 3))).OrderBy(x => x.Item1).ToList();
        var pe = Parse(lessonExp);
        var pa = Parse(lessonAct);
        int maxEarly = 0;
        foreach (var key in pe.Select(x => x.k).Distinct())
        {
            var ek = pe.Where(x => x.k == key).ToList();
            var ak = pa.Where(x => x.k == key).ToList();
            Assert.Equal(ek.Select(x => x.v), ak.Select(x => x.v));
            for (int i = 0; i < ek.Count; i++)
            {
                if ((key.EndsWith("nHitPointHits") && ek[i].v != "0") || ek[i].f <= 4714) Assert.Equal(ek[i].f, ak[i].f);
                else Assert.InRange(ak[i].f, ek[i].f - 12, ek[i].f);
                maxEarly = Math.Max(maxEarly, ek[i].f - ak[i].f);
            }
        }
        _o.WriteLine($"lesson events up to {maxEarly} frames early; travel {r.Ticks + shift} (9460)");
        Assert.InRange(r.Ticks + shift, 9448, 9460);
    }

    /// <summary>
    /// Owner's option "Lesson attempts: one" (Not the original; SpellLessonTrigger.LessonOneAttemptOption): a round gets one
    /// pass of the wand. The lesson started directly (its trigger at frame 60), no key pressed: round 1 ends after its
    /// first loop with the "move on anyway" line, no points, the spell still learnt, the end scene and the travel follow.
    /// </summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneAttemptLessonMovesOnAfterOneLoop(bool coop)
    {
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" };
        int levelOver = 0, idle = 0, loops = 0;
        bool sawSpectator = false;
        var r = H24TransitionTests.Leg("Grandstaircase_hub", start, 40, 6000, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [41] = run =>
            {
                run.World.SetOption(SpellLessonTrigger.LessonOneAttemptOption, true);
                if (coop) Assert.True(run.Host.AddPlayer(1));
            },
            [60] = run => ((SpellLessonTrigger)run.World.FindActor("SpellLessonTrigger1")).Trigger(null, null),
        }, (run, f) =>
        {
            var t = (SpellLessonTrigger)run.World.FindActor("SpellLessonTrigger1");
            if (coop && run.World.InSoloSection)
            {
                var guest = run.Host.PawnOf(1);
                Assert.True(guest.bSoloSpectator && guest.bHidden && !guest.bCollideActors);
                sawSpectator = true;
            }
            if (levelOver == 0 && t.IsInState("LevelOver")) { levelOver = f; loops = t.nCurrTimesAround; }
            if (levelOver > 0 && idle == 0 && t.IsInState("Idle")) idle = f;
        });
        var h = (harry)r.Host.PawnOf(0);
        var t1 = (SpellLessonTrigger)r.World.FindActor("SpellLessonTrigger1");
        _o.WriteLine($"level over {levelOver} after {loops} loop(s), lesson end {idle}, level {t1.nLevel}, next map {r.Travel} at {r.Ticks}");
        Assert.Equal(1, loops);
        Assert.Equal(0, t1.nLevel);
        Assert.True(idle > levelOver);
        Assert.True(h.IsInSpellBook(ESpellType.SPELL_Rictusempra));
        if (coop)
        {
            var guest = (harry)r.Host.PawnOf(1);
            Assert.True(sawSpectator);
            Assert.False(guest.bSoloSpectator);
            Assert.True(guest.IsInSpellBook(ESpellType.SPELL_Rictusempra));
            Assert.True(r.Host.AddPlayer(2));
            Assert.True(((harry)r.Host.PawnOf(2)).IsInSpellBook(ESpellType.SPELL_Rictusempra));
        }
        Assert.Equal(0, h.managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount);
        Assert.Equal("Ch1Rictusempra", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
    }
}
