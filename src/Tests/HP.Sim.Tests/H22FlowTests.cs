using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.2 flow: PrivetDr (intro → Part 2 → reload in GSTATE010 → Part 3) → FlyingFordCutScene → travel to Adv1Willow, all cut
/// scenes (docs/milestones/H2.2.md §1). The reference launcher's smoke trace (work\ref\hp2\traces\r0\privetdr_smoke, skip key
/// held from frame 120 to 560) gives the level-change frames for the fast-forwarded flow.
/// </summary>
public class H22FlowTests
{
    readonly ITestOutputHelper _o;
    public H22FlowTests(ITestOutputHelper o) { _o = o; }

    static ClassRegistry _reg;
    internal static ClassRegistry Registry(Unreal.Formats.Core.GameData g) => _reg ??= ClassRegistry.Load(g);

    internal sealed class Run
    {
        public World World;
        public SimHost Host;
        public string Travel;
        public int Ticks;
    }

    /// <summary>Loads a map with travel, adds players, steps until it travels (or maxTicks). skip(t) = skip key held at tick t.</summary>
    internal static Run Play(string map, Dictionary<string, object> travel, int maxTicks, int players = 1, Func<int, bool> skip = null, Action<Run, int> each = null)
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, Registry(game), map, travel);
        var host = new SimHost(w);
        for (int i = 0; i < players; i++) host.AddPlayer(i);
        var r = new Run { World = w, Host = host };
        for (int t = 0; t < maxTicks && Hp2LevelFlow.PendingTravel(w) == null; t++)
        {
            List<DeviceInput> inputs = null;
            if (skip != null && skip(t)) inputs = new List<DeviceInput> { new DeviceInput { Buttons = DeviceButtons.SkipCutScene } };
            host.Step(host.Tick, inputs);
            r.Ticks = t + 1;
            each?.Invoke(r, t);
        }
        r.Travel = Hp2LevelFlow.PendingTravel(w);
        return r;
    }

    [SkippableFact]
    public void PrivetDrivePlaysToTheFlyingFordAndOn()
    {
        var game = TestData.RequireHP2();
        var r1 = Play("PrivetDr", null, 60 * 400, each: (r, t) =>
        {
            if (t % 600 == 0)
            {
                var cuts = string.Join(" ", r.World.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName + ":" + c.GetStateName()));
                var h = r.World.Level.PlayerHarryActor;
                _o.WriteLine($"t{t} cuts[{cuts}] harry {h?.GetStateName()} {h?.Location}");
            }
        });
        foreach (var e in CutDiagnostics.Errors(r1.World).Take(40)) _o.WriteLine("CutError " + e);
        _o.WriteLine($"PrivetDr → {r1.Travel} after {r1.Ticks} ticks; GState {r1.World.Level.PlayerHarryActor?.CurrentGameState}");
        Assert.Equal("PrivetDr", Hp2LevelFlow.MapOfUrl(r1.Travel), StringComparer.OrdinalIgnoreCase);
        var travel = Travel.Capture(r1.Host.PawnOf(0), Registry(game));
        Assert.Equal("GSTATE010", (string)travel["CurrentGameState"], StringComparer.OrdinalIgnoreCase);

        var r2 = Play("PrivetDr", travel, 60 * 200);
        foreach (var e in CutDiagnostics.Errors(r2.World).Take(40)) _o.WriteLine("CutError " + e);
        _o.WriteLine($"PrivetDr (GState010) → {r2.Travel} after {r2.Ticks} ticks");
        Assert.True(r2.World.FindActor("CutScene4").bInCurrentGameState);
        Assert.False(r2.World.FindActor("CutScene3").bInCurrentGameState);
        Assert.Equal("FlyingFordCutScene", Hp2LevelFlow.MapOfUrl(r2.Travel), StringComparer.OrdinalIgnoreCase);

        travel = Travel.Capture(r2.Host.PawnOf(0), Registry(game));
        var r3 = Play("FlyingFordCutScene", travel, 60 * 200);
        foreach (var e in CutDiagnostics.Errors(r3.World).Take(40)) _o.WriteLine("CutError " + e);
        _o.WriteLine($"FlyingFordCutScene → {r3.Travel} after {r3.Ticks} ticks");
        Assert.Equal("Adv1Willow", Hp2LevelFlow.MapOfUrl(r3.Travel), StringComparer.OrdinalIgnoreCase);
        foreach (var kv in HP.Game.HP2.Unported.Calls().Take(60)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }

    /// <summary>
    /// Golden (reference launcher smoke trace privetdr_smoke, D3D, -fixeddt=1/60): the skip key held for frames 120–559 fast-
    /// forwards every scene; the level changes land on global frames 355 (PrivetDr reload, GSTATE010), 408 (FlyingFordCutScene)
    /// and 461 (Adv1Willow). A map loaded at global frame L (0 for the first) runs its tick k in global frame L + k (tick 1 is
    /// the first-frame rule's actor-less tick); the travel requested in tick k loads the next map at frame L + k.
    /// </summary>
    [SkippableFact]
    public void SkippedFlowChangesLevelOnTheOriginalFrames()
    {
        var game = TestData.RequireHP2();
        int global = 0;
        bool Skip(int t) { int frame = global + t + 1; return frame >= 120 && frame < 560; }
        var r1 = Play("PrivetDr", null, 2000, skip: Skip);
        _o.WriteLine($"PrivetDr → {r1.Travel} at frame {global + r1.Ticks}");
        global += r1.Ticks;
        var r2 = Play("PrivetDr", Travel.Capture(r1.Host.PawnOf(0), Registry(game)), 2000, skip: Skip);
        _o.WriteLine($"PrivetDr(010) → {r2.Travel} at frame {global + r2.Ticks}");
        global += r2.Ticks;
        var r3 = Play("FlyingFordCutScene", Travel.Capture(r2.Host.PawnOf(0), Registry(game)), 2000, skip: Skip);
        _o.WriteLine($"FlyingFord → {r3.Travel} at frame {global + r3.Ticks}");
        Assert.Equal(355, r1.Ticks);
        Assert.Equal(408, r1.Ticks + r2.Ticks);
        Assert.Equal(461, r1.Ticks + r2.Ticks + r3.Ticks);
    }

    /// <summary>Expected per-frame changes of a recording: thread commands, CutScene/CutScript/Harry states.</summary>
    internal static List<(int f, string k, string v)> TraceChanges(string name, int maxFrame) => TraceChanges("h2_2", name, maxFrame);

    internal static List<(int f, string k, string v)> TraceChanges(string dir, string name, int maxFrame)
    {
        string file = TestData.Work(Path.Combine("ref", "hp2", "traces", dir, name + "_events.csv"));
        Xunit.Skip.IfNot(File.Exists(file), "HP2 trace " + name + " not present");
        var r = new List<(int, string, string)>();
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var f = SplitCsv(line);
            if (f.Count < 7 || f[2] != "set") continue;
            int frame = int.Parse(f[0]);
            if (frame > maxFrame) continue;
            bool want = (f[4] == "CutScriptDisk" && (f[5] == "lastCommand" || f[5] == "@State"))
                     || (f[4] == "CutScene" && f[5] == "@State") || (f[4] == "harry" && f[5] == "@State");
            if (want) r.Add((frame, f[3] + "." + f[5], f[6]));
        }
        return r;
    }

    /// <summary>Our per-tick (end of tick) changes of the same fields.</summary>
    internal static Action<Run, int> Recorder(List<(int f, string k, string v)> into, int offset = 0)
    {
        var last = new Dictionary<string, string>();
        return (r, t) =>
        {
            int frame = offset + t + 1;
            foreach (var a in r.World.Actors)
            {
                if (a is CutScript cs) { Note(a.ObjectName + ".lastCommand", cs.lastCommand ?? "", true); Note(a.ObjectName + ".@State", a.GetStateName().ToString(), true); }
                else if (a is CutScene) Note(a.ObjectName + ".@State", a.GetStateName().ToString(), false);
                else if (a is harry h && h.PlayerIndex == 0) Note(a.ObjectName + ".@State", a.GetStateName().ToString(), false);
            }
            void Note(string k, string v, bool spawned)
            {
                bool first = !last.ContainsKey(k);
                if (!first && last[k] == v) return;
                last[k] = v;
                if (first) return;   // initial values: the recorder's init/spawn rows, not "set"
                into.Add((frame, k, v));
            }
        };
    }

    /// <summary>Prints and counts the differences between expected and actual changes (frame-exact, by key and value).</summary>
    internal int Compare(List<(int f, string k, string v)> exp, List<(int f, string k, string v)> act, int skipFrame = -1)
    {
        var keys = new HashSet<string>(exp.Select(x => x.k));
        var e = new HashSet<string>(exp.Where(x => x.f != skipFrame).Select(x => $"{x.f:00000} {x.k} = {x.v}"));
        var a = new HashSet<string>(act.Where(x => x.f != skipFrame && keys.Contains(x.k)).Select(x => $"{x.f:00000} {x.k} = {x.v}"));
        var miss = e.Except(a).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var extra = a.Except(e).OrderBy(x => x, StringComparer.Ordinal).ToList();
        foreach (var m in miss.Take(25)) _o.WriteLine("missing " + m);
        foreach (var m in extra.Take(25)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {e.Count}, matched {e.Count - miss.Count}, missing {miss.Count}, extra {extra.Count}");
        return miss.Count + extra.Count;
    }

    /// <summary>
    /// Golden privetdr_intro (no input): every thread command and CutScene/CutScript/Harry state change of PrivetIntro and
    /// Part 2 on its exact frame, up to frame 8850. Known gap after it: in the original Draco's last RunTo is blocked for
    /// ~40 ticks by a student that hgame.CreatureGenerator spawned (8818; the crowd spawner is a later chunk), so the
    /// GSTATE010 re-travel lands on 8938 there and on 8854 here.
    /// </summary>
    [SkippableFact]
    public void PrivetIntroMatchesTheTrace()
    {
        var exp = TraceChanges("privetdr_intro", 8850);
        var act = new List<(int, string, string)>();
        var r = Play("PrivetDr", null, 9000, each: Recorder(act));
        _o.WriteLine($"travel {r.Travel} at {r.Ticks} (trace 8938)");
        int diffs = Compare(exp, act.Where(x => x.Item1 <= 8850).ToList());
        Assert.Equal(0, diffs);
        Assert.True(exp.Count > 120);
        Assert.Equal("PrivetDr", MapOfUrlOrNull(r.Travel), StringComparer.OrdinalIgnoreCase);
    }

    static string MapOfUrlOrNull(string u) => Hp2LevelFlow.MapOfUrl(u);

    /// <summary>Golden privetdr_part3 (GAMESTATE=GSTATE010 direct load = the chain's arrival): Part 3 and the travel to
    /// FlyingFordCutScene at 1578.</summary>
    [SkippableFact]
    public void PrivetPart3MatchesTheTrace()
    {
        var exp = TraceChanges("privetdr_part3", 1577);
        var act = new List<(int, string, string)>();
        var r = Play("PrivetDr", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE010" }, 1700, each: Recorder(act));
        _o.WriteLine($"travel {r.Travel} at {r.Ticks} (trace 1578)");
        int diffs = Compare(exp, act, skipFrame: r.Ticks);   // the recorder logs nothing of a map in the frame it travels away
        Assert.Equal(0, diffs);
        Assert.Equal(1578, r.Ticks);
    }

    /// <summary>Golden flyingford_cut (direct load): the Ford flight and the travel to Adv1Willow at 1898.</summary>
    [SkippableFact]
    public void FlyingFordMatchesTheTrace()
    {
        var exp = TraceChanges("flyingford_cut", 1897);
        var act = new List<(int, string, string)>();
        var r = Play("FlyingFordCutScene", null, 2000, each: Recorder(act));
        _o.WriteLine($"travel {r.Travel} at {r.Ticks} (trace 1898)");
        int diffs = Compare(exp, act, skipFrame: r.Ticks);   // the recorder logs nothing of a map in the frame it travels away
        Assert.Equal(0, diffs);
        Assert.Equal(1898, r.Ticks);
    }

    static List<string> SplitCsv(string line)
    {
        var r = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
            else if (c == '"') q = true;
            else if (c == ',') { r.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        r.Add(sb.ToString());
        return r;
    }

    /// <summary>
    /// Golden, per frame: every cut-scene thread command (CutScript.lastCommand changes) and every CutScene state change of
    /// the skipped PrivetDr → PrivetDr(GSTATE010) → FlyingFordCutScene flow equals the reference launcher's smoke trace
    /// (frame and value; thread actor names are not compared — the original's name counters run across maps).
    /// </summary>
    [SkippableFact]
    public void SkippedFlowRunsTheOriginalCommandsOnTheOriginalFrames()
    {
        string file = TestData.Work(Path.Combine("ref", "hp2", "traces", "r0", "privetdr_smoke_events.csv"));
        Xunit.Skip.IfNot(File.Exists(file), "HP2 smoke trace not present");
        var expected = new List<string>();
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var f = SplitCsv(line);
            if (f.Count < 7 || f[2] != "set") continue;
            int frame = int.Parse(f[0]);
            if (frame > 460) continue;
            if (f[5] == "lastCommand") expected.Add($"{frame} cmd {f[6]}");
            else if (f[4] == "CutScene" && f[5] == "@State" && frame > 1 && frame != 355 && frame != 408) expected.Add($"{frame} {f[3]} {f[6]}");
        }
        var game = TestData.RequireHP2();
        var actual = new List<string>();
        int global = 0;
        var last = new Dictionary<Actor, string>();
        void Watch(Run r, int t)
        {
            int frame = global + t + 1;
            foreach (var a in r.World.Actors)
            {
                string v = a is CutScript cs ? "cmd " + cs.lastCommand : a is CutScene c ? $"{c.ObjectName} {c.GetStateName()}" : null;
                if (v == null) continue;
                if (last.TryGetValue(a, out var o) && o == v) continue;
                bool first = !last.ContainsKey(a);
                last[a] = v;
                // The recorder writes a spawned actor's first values with its spawn row (not a "set"), and nothing of the
                // map in the frame it travels away from (frames 355/408/461).
                if (first) continue;
                if (frame == 355 || frame == 408 || frame == 461) continue;
                actual.Add($"{frame} {v}");
            }
        }
        bool Skip(int t) { int frame = global + t + 1; return frame >= 120 && frame < 560; }
        var r1 = Play("PrivetDr", null, 2000, skip: Skip, each: Watch);
        global += r1.Ticks; last.Clear();
        var r2 = Play("PrivetDr", Travel.Capture(r1.Host.PawnOf(0), Registry(game)), 2000, skip: Skip, each: Watch);
        global += r2.Ticks; last.Clear();
        var r3 = Play("FlyingFordCutScene", Travel.Capture(r2.Host.PawnOf(0), Registry(game)), 2000, skip: Skip, each: Watch);
        expected.Sort(StringComparer.Ordinal);
        actual.Sort(StringComparer.Ordinal);
        var missing = expected.Except(actual).ToList();
        var extra = actual.Except(expected).ToList();
        foreach (var m in missing.Take(30)) _o.WriteLine("missing " + m);
        foreach (var m in extra.Take(30)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {expected.Count}, actual {actual.Count}, missing {missing.Count}, extra {extra.Count}");
        Assert.Empty(missing);
        Assert.Empty(extra);
    }
}
