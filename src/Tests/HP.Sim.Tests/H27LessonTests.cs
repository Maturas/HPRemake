using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.7 the Diffindo and Spongify lessons (goldens h2_7 lesson_diffindo / lesson_spongify, scripts
/// tools/reflauncher2/scripts/h2/lesson_*.txt). Each chain enters the hub from Entryhall_hub in the lesson's GState at frame
/// 40 and teleports into the class scene's box at 200; the scene starts the SpellLessonTrigger (GameIntro), three rounds
/// follow, every arrow tapped one tick after the wand passes it (the taps were taken from this sim's lesson port and hit
/// every arrow in the original as well). Compared as H26LessonTests: per key the same values in order, the hits exact
/// relative to the lesson start, the rest within the H2.5 interpolation drift (12 frames).
/// </summary>
public class H27LessonTests
{
    readonly ITestOutputHelper _o;
    public H27LessonTests(ITestOutputHelper o) { _o = o; }

    static (int f, char k)[] ScriptTaps(string name)
    {
        var t = new List<(int, char)>();
        foreach (var line in File.ReadAllLines(Path.Combine(TestData.RepoRoot, "tools", "reflauncher2", "scripts", "h2", name + ".txt")))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 3 && p[0].StartsWith('f') && p[1] == "tap") t.Add((int.Parse(p[0].Substring(1), CultureInfo.InvariantCulture), p[2][0]));
        }
        return t.ToArray();
    }

    void Lesson(string golden, string map, string gstate, string trigger, (float x, float y, float z) tp, int intro, int last, string travelTo, ESpellType spell)
    {
        var taps = ScriptTaps(golden);
        var exp = H23WillowTests.Events("h2_7", golden).Where(e => e.actor == trigger || e.cls == "StatusItemGryffindorPts")
            .Select(e => $"{e.f:00000} {(e.cls == "StatusItemGryffindorPts" ? "Gryff" : "T")}.{e.key} = {e.v}").ToHashSet();
        var act = new HashSet<string>();
        var last1 = new Dictionary<string, string>();
        int ourIntro = 0, shift = 0;
        var start = new Dictionary<string, object> { ["CurrentGameState"] = gstate, ["PreviousLevelName"] = "Entryhall_hub" };
        var r = H24TransitionTests.Leg(map, start, 40, last, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), tp.x, tp.y, tp.z, 16384),
        }, (run, f) =>
        {
            var t = (SpellLessonTrigger)run.World.FindActor(trigger);
            if (ourIntro == 0 && t.IsInState("GameIntro")) { ourIntro = f; shift = intro - f; }
            f += shift;
            void Note(string k, string v) { if (last1.TryGetValue(k, out var o) && o == v) return; bool first = !last1.ContainsKey(k); last1[k] = v; if (!first) act.Add($"{f:00000} {k} = {v}"); }
            Note("T.@State", t.GetStateName().ToString());
            Note("T.nLevel", t.nLevel.ToString());
            Note("T.nHitPointHits", t.nHitPointHits.ToString());
            Note("T.nHitPointsInLevel", t.nHitPointsInLevel.ToString());
            Note("T.nHitPointsPassed", t.nHitPointsPassed.ToString());
            Note("T.nCurrTimesAround", t.nCurrTimesAround.ToString());
            var g = ((harry)run.Host.PawnOf(0)).managerStatus?.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
            if (g != null) Note("Gryff.nCount", g.nCount.ToString());
        }, f => H25LessonTests.TapInput(f + shift, taps));
        _o.WriteLine($"travel {r.Travel} at {r.Ticks}; lesson start {ourIntro} ({intro}), shift {shift}");
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(30)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(30)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}");
        Assert.NotEqual(0, ourIntro);
        Assert.InRange(shift, -3, 3);
        static List<(int f, string k, string v)> Parse(IEnumerable<string> xs) =>
            xs.Select(x => (int.Parse(x.Substring(0, 5)), x.Substring(6, x.IndexOf(" = ") - 6), x.Substring(x.IndexOf(" = ") + 3))).OrderBy(x => x.Item1).ToList();
        var pe = Parse(exp.Where(x => int.Parse(x.Substring(0, 5)) < last + shift));
        var pa = Parse(act);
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
        Assert.True(((harry)r.Host.PawnOf(0)).IsInSpellBook(spell));
        if (travelTo != null) Assert.Equal(travelTo, Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Golden lesson_diffindo: Grounds_hub GSTATE080, CutScene0 08040HerbDiffIntro → SpellLessonTrigger0 (LessonShape
    /// 2) GameIntro 2128, rounds 9/12/18 all hit, CutScene2 08060HerbDiffEnd → ChangeLevelDifChal → Ch3Diffindo 7992.</summary>
    [SkippableFact]
    public void DiffindoLessonPassesAsTheRecording() =>
        Lesson("lesson_diffindo", "Grounds_hub", "GSTATE080", "SpellLessonTrigger0", (-2452.7f, 339.4f, 100f), 2128, 8100, "Ch3Diffindo", ESpellType.SPELL_Diffindo);

    /// <summary>Golden lesson_spongify: Grandstaircase_hub GSTATE130, CutScene30 13040SpongeIntro → SpellLessonTrigger2
    /// (LessonShape 3) GameIntro, rounds 9/15/21 all hit, CutScene31 13060SpongeEnd → ChangeLevelCh4Spongify → Ch4Spongify 8721 (ours 8709).</summary>
    [SkippableFact]
    public void SpongifyLessonPassesAsTheRecording() =>
        Lesson("lesson_spongify", "Grandstaircase_hub", "GSTATE130", "SpellLessonTrigger2", (-1624f, -7175f, 1560f), SpongifyIntro(), 8800, "Ch4Spongify", ESpellType.SPELL_Spongify);

    static int SpongifyIntro() =>
        H23WillowTests.Events("h2_7", "lesson_spongify").First(e => e.actor == "SpellLessonTrigger2" && e.key == "@State" && e.v == "GameIntro").f;
}
