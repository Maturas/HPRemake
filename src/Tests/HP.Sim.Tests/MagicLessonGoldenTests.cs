using System.Globalization;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// The Flipendo lesson's stroke recording and scoring against the original (docs/specs/hp1-magic.md §2, §4): the trace
/// agent's lesson recordings (work/ref/hp1/traces/m3/[_explore/]&lt;name&gt;.input.txt + _events.csv) give the original's
/// WandX/WandY every tick of Draw, the CompareGesture score (Success), the first/last drawn slot and every
/// CompareGesturePoint distance (fDist) of the Judge replay. The harness starts the lesson in the port, aligns the
/// original's first Draw tick with the port's, and replays only the recorded mouse/button script.
/// </summary>
public class MagicLessonGoldenTests
{
    readonly ITestOutputHelper _out;
    public MagicLessonGoldenTests(ITestOutputHelper o) { _out = o; }

    public static IEnumerable<object[]> Recordings()
    {
        var dir = TestData.Work(Path.Combine("ref", "hp1", "traces", "m3"));
        foreach (var name in new[] { "lesson_fail", "lesson_pass", "lesson_vgood", "lesson_full", "_explore/cal" })
            yield return new object[] { name };
    }

    sealed class Script
    {
        public readonly SortedDictionary<int, (bool? alt, (float x, float y)? mouse)> Ops = new();
        public static Script Load(string path)
        {
            var s = new Script();
            foreach (var raw in File.ReadAllLines(path))
            {
                var p = raw.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2 || !p[0].StartsWith('f') || !int.TryParse(p[0].Substring(1), out int f)) continue;
                s.Ops.TryGetValue(f, out var op);
                if (p[1] == "press" && p.Length > 2 && p[2] == "LeftMouse") op.alt = true;
                else if (p[1] == "release" && p.Length > 2 && p[2] == "LeftMouse") op.alt = false;
                else if (p[1] == "mousehold") op.mouse = (float.Parse(p[2], CultureInfo.InvariantCulture), float.Parse(p[3], CultureInfo.InvariantCulture));
                else continue;
                s.Ops[f] = op;
            }
            return s;
        }
    }

    static List<(int Frame, string Key, string Value)> Events(string path, string actor)
    {
        var r = new List<(int, string, string)>();
        foreach (var line in File.ReadLines(path))
        {
            var p = line.Split(',');
            if (p.Length < 7 || p[3] != actor || (p[2] != "set" && p[2] != "init")) continue;
            if (!int.TryParse(p[0], out int f)) continue;
            r.Add((f, p[5], string.Join(",", p, 6, p.Length - 6)));
        }
        return r;
    }

    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void StrokeAndScoreMatchTheOriginal(string name)
    {
        var dir = TestData.Work(Path.Combine("ref", "hp1", "traces", "m3"));
        string input = Path.Combine(dir, name + ".input.txt"), events = Path.Combine(dir, name + "_events.csv");
        Skip.IfNot(File.Exists(input) && File.Exists(events), $"{name}: recording not present");
        var ev = Events(events, "SpellLearnTrigger0");
        int drawFrame = ev.FirstOrDefault(e => e.Key == "@State" && e.Value == "Draw").Frame;
        int judgeFrame = ev.FirstOrDefault(e => e.Key == "@State" && e.Value == "Judge").Frame;
        Skip.If(drawFrame == 0 || judgeFrame == 0, $"{name}: no Draw/Judge in the recording");
        var script = Script.Load(input);

        var w = MagicHarness.LoadTut1(out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        slt.Trigger(h, h);
        int t = 0;
        while (!slt.IsInState("Draw") && t++ < 60 * 30) MagicHarness.Run(w, 1);
        Assert.True(slt.IsInState("Draw"));

        // Original values per frame (the last "set" of a key in a frame).
        var orig = new Dictionary<(int, string), string>();
        foreach (var e in ev) orig[(e.Frame, e.Key)] = e.Value;
        float origX = F(orig[(drawFrame, "WandX")]), origY = F(orig[(drawFrame, "WandY")]);
        Assert.Equal(origX, slt.WandX);
        Assert.Equal(origY, slt.WandY);

        bool alt = false;
        (float x, float y) mouse = (0f, 0f);
        int wandChecked = 0, wandExact = 0, firstDiff = -1;
        float maxDiff = 0f;
        var fdist = new List<(int, float)>();
        int fdExact = 0, fdFirst = -1, portFirst = -1, portLast = -1;
        float portScore = -1f;
        int lastFrame = judgeFrame + 120;
        for (int f = drawFrame + 1; f <= lastFrame; f++)
        {
            bool press = false;
            if (script.Ops.TryGetValue(f, out var op))
            {
                if (op.alt == true && !alt) press = true;
                if (op.alt.HasValue) alt = op.alt.Value;
                if (op.mouse.HasValue) mouse = op.mouse.Value;
            }
            var d = new DeviceInput { MouseX = mouse.x, MouseY = mouse.y, Buttons = alt ? DeviceButtons.AltFire : 0, Pressed = press ? DeviceButtons.AltFire : 0 };
            w.SetInput(0, InputMapping.ToUE1(d, MagicHarness.Dt));
            w.Tick(MagicHarness.Dt);
            if (f < judgeFrame)
            {
                if (orig.TryGetValue((f, "WandX"), out var sx)) origX = F(sx);
                if (orig.TryGetValue((f, "WandY"), out var sy)) origY = F(sy);
                wandChecked++;
                float diff = Math.Max(Math.Abs(origX - slt.WandX), Math.Abs(origY - slt.WandY));
                if (diff == 0f) wandExact++;
                else if (firstDiff < 0) { firstDiff = f; _out.WriteLine($"f{f}: wand ({slt.WandX}, {slt.WandY}) original ({origX}, {origY})"); }
                maxDiff = Math.Max(maxDiff, diff);
            }
            if (f == judgeFrame)
            {
                Assert.True(slt.IsInState("Judge"), $"f{f}: port in {slt.GetStateName()}, original in Judge");
                portScore = slt.Success; portFirst = slt.iFirstPoint; portLast = slt.iLastPoint;
                _out.WriteLine($"{name}: score {slt.Success:R} original {orig[(f, "Success")]}; first/last {slt.iFirstPoint}/{slt.iLastPoint} " +
                               $"original {orig.GetValueOrDefault((f, "iFirstPoint"), "-")}/{orig.GetValueOrDefault((f, "iLastPoint"), "-")}");
            }
            if (f > judgeFrame && orig.TryGetValue((f, "fDist"), out var fd))
            {
                fdist.Add((f, F(fd)));
                if (F(fd) == slt.fDist) fdExact++;
                else if (fdFirst < 0) { fdFirst = f; _out.WriteLine($"f{f}: fDist {slt.fDist:R} original {fd}"); }
            }
        }
        _out.WriteLine($"{name}: wand exact {wandExact}/{wandChecked} ticks, max diff {maxDiff:G4}, first diff f{firstDiff}; fDist exact {fdExact}/{fdist.Count}");
        // Score and drawn range at the Judge frame are checked above; check them now with the final values.
        Assert.Equal(F(orig[(judgeFrame, "Success")]), portScore);
        if (orig.TryGetValue((judgeFrame, "iFirstPoint"), out var of)) Assert.Equal(int.Parse(of), portFirst);
        if (orig.TryGetValue((judgeFrame, "iLastPoint"), out var ol)) Assert.Equal(int.Parse(ol), portLast);
        Assert.Equal(wandChecked, wandExact);
        Assert.Equal(fdist.Count, fdExact);
    }
}
