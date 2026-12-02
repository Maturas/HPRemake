using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.6 the Skurge lesson (golden h2_6 lesson_skurge, tools/reflauncher2/scripts/h2/lesson_skurge.txt): Grandstaircase_hub
/// entered from Entryhall_hub in GSTATE050 at frame 40; teleport into CutScene10 (05040CharmSkurgeInt, Flitwick's Charms
/// class, r100) at 200; the class intro triggers SpellLessonTrigger0 (LessonShape Skurge, IP_SkurgeLesson, fWandSpeed 40):
/// GameIntro 5053, PlayGame 6815; three rounds of arrows (12/16/24, all hit by the recording's taps), Gryffindor points,
/// CharmSkurgEnd → CutScene11 → ChangeLevelSkurge → Ch2Skurge.
/// </summary>
public class H26LessonTests
{
    readonly ITestOutputHelper _o;
    public H26LessonTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The recording's taps (lesson_skurge.txt): one-frame arrow presses.</summary>
    internal static readonly (int f, char k)[] Taps = Build();

    static (int f, char k)[] Build()
    {
        int[] r1 = { 6856, 6890, 6923, 7096, 7127, 7157, 7339, 7376, 7409, 7589, 7630, 7670 };
        const string a1 = "LRLLRLLRLLRL";
        int[] r2 = { 8455, 8489, 8522, 8553, 8695, 8726, 8756, 8788, 8938, 8975, 9008, 9047, 9188, 9229, 9269, 9310 };
        const string a2 = "LRLRLRLRLRLRLRLR";
        int[] r3 = { 10038, 10072, 10105, 10136, 10166, 10203, 10278, 10309, 10339, 10371, 10401, 10431, 10521, 10558, 10591, 10630, 10668, 10707, 10771, 10812, 10852, 10893, 10929, 10968 };
        const string a3 = "LRLRUULRLRUULRLRUULRLRUU";
        var t = new List<(int, char)>();
        for (int i = 0; i < r1.Length; i++) t.Add((r1[i] + 1, a1[i]));
        for (int i = 0; i < r2.Length; i++) t.Add((r2[i] + 1, a2[i]));
        for (int i = 0; i < r3.Length; i++) t.Add((r3[i] + 1, a3[i]));
        return t.ToArray();
    }

    [SkippableFact]
    public void SkurgeLessonPassesAsTheRecording()
    {
        var lessonExp = H23WillowTests.Events("h2_6", "lesson_skurge")
            .Where(e => e.actor == "SpellLessonTrigger0" || e.cls == "StatusItemGryffindorPts")
            .Select(e => $"{e.f:00000} {(e.cls == "StatusItemGryffindorPts" ? "Gryff" : e.actor)}.{e.key} = {e.v}").ToHashSet();
        var lessonAct = new HashSet<string>();
        var last = new Dictionary<string, string>();
        int intro = 0, shift = 0;
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE050", ["PreviousLevelName"] = "Entryhall_hub" };
        var r = H24TransitionTests.Leg("Grandstaircase_hub", start, 40, 12800, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), 958, -6296, 1260, 16384),
        }, (run, f) =>
        {
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!first) lessonAct.Add($"{f:00000} {k} = {v}"); }
            var t = (SpellLessonTrigger)run.World.FindActor("SpellLessonTrigger0");
            if (intro == 0 && t.IsInState("GameIntro")) { intro = f; shift = 5053 - f; }
            f += shift;
            Note("SpellLessonTrigger0.@State", t.GetStateName().ToString());
            Note("SpellLessonTrigger0.nLevel", t.nLevel.ToString());
            Note("SpellLessonTrigger0.nHitPointHits", t.nHitPointHits.ToString());
            Note("SpellLessonTrigger0.nHitPointsInLevel", t.nHitPointsInLevel.ToString());
            Note("SpellLessonTrigger0.nHitPointsPassed", t.nHitPointsPassed.ToString());
            Note("SpellLessonTrigger0.nCurrTimesAround", t.nCurrTimesAround.ToString());
            var h = (harry)run.Host.PawnOf(0);
            var g = h.managerStatus?.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
            if (g != null) Note("Gryff.nCount", g.nCount.ToString());
        }, f => H25LessonTests.TapInput(f + shift, Taps));
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        _o.WriteLine($"travel {r.Travel} at {r.Ticks}; lesson start {intro} (5053), shift {shift}");
        foreach (var m in lessonExp.Except(lessonAct).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("lesson missing " + m);
        foreach (var m in lessonAct.Except(lessonExp).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("lesson extra   " + m);
        _o.WriteLine($"lesson: expected {lessonExp.Count}, matched {lessonExp.Intersect(lessonAct).Count()}, extra {lessonAct.Except(lessonExp).Count()}");
        Assert.NotEqual(0, intro);
        // Per key the same values in the same order; every hit (the recording's taps) on its exact frame relative to the
        // lesson start; the rest within the H2.5 interpolation drift (up to 12 frames early, see H25LessonTests).
        static List<(int f, string k, string v)> Parse(IEnumerable<string> xs) =>
            xs.Select(x => (int.Parse(x.Substring(0, 5)), x.Substring(6, x.IndexOf(" = ") - 6), x.Substring(x.IndexOf(" = ") + 3))).OrderBy(x => x.Item1).ToList();
        var pe = Parse(lessonExp);
        var pa = Parse(lessonAct);
        int maxEarly = 0, maxLate = 0;
        foreach (var key in pe.Select(x => x.k).Distinct())
        {
            var ek = pe.Where(x => x.k == key).ToList();
            var ak = pa.Where(x => x.k == key).ToList();
            Assert.Equal(ek.Select(x => x.v), ak.Select(x => x.v));
            for (int i = 0; i < ek.Count; i++)
            {
                if (key.EndsWith("nHitPointHits") && ek[i].v != "0") Assert.Equal(ek[i].f, ak[i].f);
                maxEarly = Math.Max(maxEarly, ek[i].f - ak[i].f);
                maxLate = Math.Max(maxLate, ak[i].f - ek[i].f);
            }
        }
        _o.WriteLine($"lesson events up to {maxEarly} frames early, {maxLate} late");
        Assert.InRange(maxEarly, 0, 12);
        Assert.InRange(maxLate, 0, 12);
        var hh = (harry)r.Host.PawnOf(0);
        Assert.True(hh.IsInSpellBook(ESpellType.SPELL_Skurge));
        Assert.Equal("Ch2Skurge", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
    }
}
