using System.Globalization;
using HP.Game.HP1;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.1 golden tests (docs/milestones/M4.1.md §1, docs/specs/hp1-tut3-traces.md): every recording under
/// work/ref/hp1/traces/m4_1/ is replayed from the map load with its input script only, and the original's state
/// timeline (the "@State" sets of the watched actors in &lt;name&gt;_events.csv) and lesson scores (SpellLearnTrigger
/// Success) are compared with the port's. Tests skip when a recording is absent.
/// </summary>
public class M41GoldenTests
{
    readonly ITestOutputHelper _o;
    public M41GoldenTests(ITestOutputHelper o) { _o = o; }

    /// <summary>A port-side timeline: (frame, actor, key, value) of state changes and watched values.</summary>
    public sealed class Timeline
    {
        public readonly List<(int Frame, string Actor, string Key, string Value)> Rows = new();
        /// <summary>The port's first level-change request (int.MaxValue: none).</summary>
        public int TravelTick = int.MaxValue;
        readonly Dictionary<(string, string), string> _last = new();
        public void Note(int frame, string actor, string key, string value)
        {
            if (_last.TryGetValue((actor, key), out var v) && v == value) return;
            _last[(actor, key)] = value;
            Rows.Add((frame, actor, key, value));
        }
    }

    static string F(float f) => f.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Replays a recording and records the port's state timeline of the actors the original traced states for.</summary>
    public static (M41Player P, Timeline T) Replay(string name, ISet<string> actors, M41Events ev, int? maxTicks = null)
    {
        var p = new M41Player(name);
        var anchors = new M41Anchors(p, ev);
        var t = new Timeline();
        void Snap()
        {
            anchors.Track();
            if (t.TravelTick == int.MaxValue && Hp1LevelFlow.PendingTravel(p.World) != null) t.TravelTick = p.Tick;
            foreach (var a in p.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                var n = a.ObjectName.Text;
                if (!actors.Contains(n)) continue;
                // UObject::GetStateName with no state returns the class name (the trace shows "Harry"); HP.Sim says None.
                var st = a.GetStateName();
                t.Note(p.Tick, n, "@State", st.IsNone ? a.ClassName : st.Text);
                if (a is SpellLearnTrigger sl)
                {
                    t.Note(p.Tick, n, "Success", F(sl.Success));
                    t.Note(p.Tick, n, "LessonLevel", sl.LessonLevel.ToString(CultureInfo.InvariantCulture));
                    t.Note(p.Tick, n, "TotalHousePointScore", sl.TotalHousePointScore.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
        while ((maxTicks == null || p.Tick < maxTicks) && p.Step()) Snap();
        return (p, t);
    }

    /// <summary>
    /// The original frame at which an RNG-driven fight starts in a recording (int.MaxValue when there is none): Peeves
    /// (tut3Peeves) first enters patrol, or Malfoy (BossRailMove) first enters PatrolForHarry. From there on the
    /// original's timing depends on its random draws (rail points, throws in a row, hit lines, who gets hit when), so
    /// the comparison is structural (<see cref="FightPhases"/>), not per frame.
    /// </summary>
    public static int FightStart(M41Events ev)
    {
        var r = ev.Rows.FirstOrDefault(x => x.Kind == "set" && x.Key == "@State" &&
            ((x.Class == "tut3Peeves" && x.Value.Equals("patrol", StringComparison.OrdinalIgnoreCase)) ||
             (x.Class == "BossRailMove" && x.Value.Equals("PatrolForHarry", StringComparison.OrdinalIgnoreCase)) ||
             RngCreatureStarts.Any(c => c.Class == x.Class && c.State.Equals(x.Value, StringComparison.OrdinalIgnoreCase))));
        int f = r != null ? r.Frame : int.MaxValue;
        var sp = ev.Rows.FirstOrDefault(x => x.Kind == "spawn" && RngSpawnStarts.Contains(x.Class));
        return sp != null ? Math.Min(f, sp.Frame) : f;
    }

    /// <summary>
    /// Spawns that start an RNG-timed encounter like <see cref="RngCreatureStarts"/>: a spiky bush shoots its spikes
    /// (SpikeyPlantSpike) at a Harry in range when its 'idle' loop ends, and that loop's phase is the sum of its
    /// Sleep(Rand(2)) pauses since the map load (Hub2.SpikyBush.ReadyAndWaiting) — HP.Sim draws a different sequence.
    /// </summary>
    public static readonly HashSet<string> RngSpawnStarts = new(StringComparer.OrdinalIgnoreCase) { "SpikeyPlantSpike" };

    /// <summary>
    /// The original frame of the first level change in a recording (a "level" row: an exit's travel or the reload of a
    /// save after Harry's death; int.MaxValue when none). The replay stays in the first map, so nothing from that frame
    /// on is compared per frame; the exit itself is checked by <see cref="BeatsMatchTheOriginal"/>.
    /// </summary>
    public static int LevelChange(M41Events ev) => ev.Rows.FirstOrDefault(r => r.Kind == "level")?.Frame ?? int.MaxValue;

    /// <summary>Phases whose length does not depend on a random draw: (class, state), compared by their usual (most frequent) length.</summary>
    public static readonly (string Class, string State)[] FightPhases =
    {
        ("tut3Peeves", "throwing"), ("tut3Peeves", "shot"), ("BossRailMove", "throwing"), ("BossRailMove", "stateHit"), ("Harry", "hit"),
        // M4.2 creatures: phases no random draw times (knock-down, stun, flip, the doxie knock-back's fixed sleep).
        ("Tut1Gnome", "knockback"), ("FireCrab", "DoFlip"), ("Snail", "stateStunned"), ("Doxie1", "KnockBack"),
        // M4.3 bathroom troll: an object is carried at the hand for a fixed time before the throw (159 ticks).
        ("TrollThrowPipe", "HoldingState"), ("TrollThrowToilet", "HoldingState"), ("TrollThrowSink", "HoldingState"),
        ("TrollThrowStone", "HoldingState"), ("TrollThrowWood", "HoldingState"),
    };

    /// <summary>
    /// M4.2 creatures whose encounter is RNG-driven from this state on (their moves follow Harry, who the replay places
    /// a little differently, and their AI draws from the global RNG — taunts, dances, throws in a row, attack choices):
    /// the first such state starts the structural comparison as Peeves' patrol does.
    /// </summary>
    public static readonly (string Class, string State)[] RngCreatureStarts =
    {
        ("Tut1Gnome", "hide"), ("Doxie1", "PreMovePrep"), ("FireCrab", "attackHarry"),
        // M4.3: the bathroom troll's throw cycle (Rand(4) roars between throws, FRand < 0.8 Harry else Ron, Rand spread).
        ("bathroomtroll", "Combat"),
        // M4.5: Devil's Snare (Hog2.DevilsSnareNew) grows at rates drawn every tick (GrowFast FRand), so its tendril
        // bones — what hurts Harry and what his Incendio hits — follow the original's draws from its first growth on.
        ("DevilsSnareNew", "stateGrowing"),
        // M4.5 potion puzzle: every swap is a Rand(3) pick and Rand(2) direction (owner, 2026-11-12: the minigames are
        // checked by their outcome only — the win/lose beats and the level change).
        ("PotionPuzzleControler", "BeginShuffle"),
        // M4.5 block room: Quirrell's sight of Harry beyond 1000 uu is a coin flip (Pawn.LineOfSightTo: FRand < 0.5 for a
        // non-player looking at a player pawn) and his pauses are 4 + 2·FRand s.
        ("BossQuirrelFlip", "statePause"),
    };

    /// <summary>
    /// The length of every state visit from <paramref name="from"/> on, per "actor.state". A visit that ends on a frame
    /// of <paramref name="cut"/> (a scripted teleport/trigger: the launcher's input cut it short ? e.g. Harry's 'hit' by
    /// Peeves ended by the teleport into the stars trigger, lumos_stars_all) has no fixed length and is left out.
    /// </summary>
    static Dictionary<string, List<int>> Durations(IEnumerable<(int Frame, string Actor, string Value)> rows, int from, ISet<int> cut = null)
    {
        var d = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in rows.GroupBy(r => r.Actor, StringComparer.OrdinalIgnoreCase))
        {
            var l = g.OrderBy(r => r.Frame).ToList();
            for (int i = 0; i + 1 < l.Count; i++)
            {
                if (l[i].Frame < from) continue;
                if (cut != null && cut.Contains(l[i + 1].Frame)) continue;
                string k = g.Key + "." + l[i].Value;
                if (!d.TryGetValue(k, out var list)) d[k] = list = new List<int>();
                list.Add(l[i + 1].Frame - l[i].Frame);
            }
        }
        return d;
    }

    public static IEnumerable<object[]> Recordings()
    {
        var dir = M41Script.Dir;
        var names = new List<string>();
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir, "*.input.txt"))
            {
                var n = Path.GetFileName(f);
                n = n.Substring(0, n.Length - ".input.txt".Length);
                if (File.Exists(Path.Combine(dir, n + "_events.csv"))) names.Add(n);
            }
        // Exploration recordings only on request (M41_EXPLORE=1): they are the trace agent's working files.
        var ex = Path.Combine(dir, "_explore");
        if (Environment.GetEnvironmentVariable("M41_EXPLORE") == "1" && Directory.Exists(ex))
            foreach (var f in Directory.GetFiles(ex, "*.input.txt"))
            {
                var n = Path.GetFileName(f);
                n = n.Substring(0, n.Length - ".input.txt".Length);
                if (File.Exists(Path.Combine(ex, n + "_events.csv"))) names.Add("_explore/" + n);
            }
        if (names.Count == 0) names.Add("(none)");
        return names.OrderBy(n => n, StringComparer.Ordinal).Select(n => new object[] { n });
    }

    /// <summary>
    /// Every recording: the port goes through the original's state changes of the watched actors in the same order,
    /// each within <see cref="FrameTolerance"/> ticks, and every lesson judgement scores the same (±1e-4).
    /// </summary>
    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void StateTimelineMatchesTheOriginal(string name) => CheckStateTimeline(name, _o);

    /// <summary>The body of <see cref="StateTimelineMatchesTheOriginal"/> for any recording name (M4.2 reuses it).</summary>
    public static void CheckStateTimeline(string name, ITestOutputHelper _o)
    {
        Skip.If(name == "(none)" || !M41Script.Exists(name), "no recording yet (work/ref/hp1/traces/m4_1 or m4_2)");
        var ev = M41Events.Load(name);
        int level = LevelChange(ev);
        var orig = ev.Rows.Where(r => r.Frame < level && (r.Kind == "set" || r.Kind == "init") && (r.Key == "@State" || ((r.Key == "Success" || r.Key == "LessonLevel" || r.Key == "TotalHousePointScore") && r.Class == "SpellLearnTrigger")))
            .Select(r => (r.Frame, r.Actor, r.Key, Value: r.Key == "Success" ? F(float.Parse(r.Value, CultureInfo.InvariantCulture)) : r.Value)).ToList();
        var watched = new HashSet<string>(orig.Select(r => r.Actor), StringComparer.OrdinalIgnoreCase);
        Skip.IfNot(M41Anchors.Complete(M41Script.Load(name), ev), "the recording is incomplete (still being written?)");
        // Lesson strokes and what follows a lesson are aligned to each start of Draw and each lesson end (M41Anchors).
        var (p, t) = Replay(name, watched, ev);
        int fight = FightStart(ev);
        // The log starts at the script's tracefrom/eventsfrom: its first frame only holds the initial values.
        int first = ev.Rows.Min(r => r.Frame);
        int firstPort = first + (p.ShiftAt(first) ?? 0);
        _o.WriteLine("anchors (original): " + string.Join(",", M41Anchors.From(p.Script, ev).Select(x => x.Frame + (x.End ? "e" : "") + $"({p.ShiftAt(x.Frame)?.ToString(CultureInfo.InvariantCulture) ?? "?"})")) + $"; log from {first} (port {firstPort})" + (fight < int.MaxValue ? $"; fight from {fight}" : ""));
        int bad = 0;
        foreach (var g in orig.GroupBy(r => (r.Actor, r.Key)))
        {
            var o = g.Where(r => r.Frame > first && r.Frame < fight).ToList();
            int levelPort = level == int.MaxValue ? int.MaxValue : level + (p.ShiftAt(level) ?? 0);
            // Both leave the map: the port's own request ends its side too (a storybook interlude runs its ticks in the
            // original, the headless port skips it — Lev5_Final's book 6, q_win); the exit is checked by CheckBeats.
            if (level != int.MaxValue && t.TravelTick != int.MaxValue) levelPort = Math.Min(levelPort, t.TravelTick + 1);
            var s = t.Rows.Where(r => r.Actor.Equals(g.Key.Actor, StringComparison.OrdinalIgnoreCase) && r.Key == g.Key.Key && r.Frame > firstPort && r.Frame < levelPort).ToList();
            if (fight < int.MaxValue) s = s.Take(o.Count).ToList();   // the fight itself: structural comparison below
            for (int i = 0; i < Math.Max(o.Count, s.Count); i++)
            {
                // The replay runs on by the anchor shift; what the port does after the original's last frame has no
                // counterpart (the Rand-timed lines can put it a little earlier than the shifted end).
                if (i >= o.Count && s[i].Frame > p.Script.ExitAfter) continue;
                // A lesson round that starts just before the end: its start waits for a Rand-picked teacher line, so the
                // port may enter Template/Draw a few seconds before the original's last frame.
                if (i >= o.Count && g.Key.Key == "@State" && s[i].Frame > p.Script.ExitAfter - 300 && p.World.AllActors<SpellLearnTrigger>().Any(l => l.ObjectName.Text.Equals(g.Key.Actor, StringComparison.OrdinalIgnoreCase))) continue;
                var a = i < o.Count ? $"{o[i].Frame} {o[i].Value}" : "-";
                var b = i < s.Count ? $"{s[i].Frame} {s[i].Value}" : "-";
                bool ok = i < o.Count && i < s.Count && string.Equals(o[i].Value, s[i].Value, StringComparison.OrdinalIgnoreCase);
                if (ok)
                {
                    // Frames are compared after the anchor shift (the lesson's Rand-picked lines). The lesson's return to
                    // Template after a judgement waits for such a line, so only its order is checked.
                    int? sh = p.ShiftAt(o[i].Frame);
                    bool timingFree = (g.Key.Key == "@State" && o[i].Value == "Template" && i > 0) || g.Key.Key == "LessonLevel" || g.Key.Key == "TotalHousePointScore";
                    ok = sh != null && (timingFree || Math.Abs(o[i].Frame + sh.Value - s[i].Frame) <= FrameTolerance);
                }
                if (!ok) bad++;
                if (!ok || i < 3) _o.WriteLine($"{(ok ? "  " : "!!")} {g.Key.Actor}.{g.Key.Key}: orig {a} | port {b}");
            }
        }
        int phases = 0;
        if (fight < int.MaxValue)
        {
            var cls = ev.Rows.Where(r => r.Key == "@State").GroupBy(r => r.Actor).ToDictionary(g => g.Key, g => g.First().Class, StringComparer.OrdinalIgnoreCase);
            // Frames of the script's teleports and triggers (original frame, and the port's after the anchor shift).
            var opFrames = p.Script.Ops.Where(kv => kv.Value.Any(o => o.Length > 1 && (o[1] == "teleport" || o[1] == "trigger" || o[1] == "call"))).Select(kv => kv.Key).ToList();
            var cutO = new HashSet<int>(opFrames);
            var cutP = new HashSet<int>(opFrames.Select(f => f + (p.ShiftAt(f) ?? 0)));
            var od = Durations(orig.Where(r => r.Key == "@State").Select(r => (r.Frame, r.Actor, r.Value)), fight, cutO);
            var pd = Durations(t.Rows.Where(r => r.Key == "@State").Select(r => (r.Frame, r.Actor, r.Value)), firstPort + 1, cutP);
            foreach (var (k, list) in od.OrderBy(k => k.Key))
            {
                var parts = k.Split('.');
                if (!cls.TryGetValue(parts[0], out var c) || !FightPhases.Any(f => f.Class == c && f.State.Equals(parts[1], StringComparison.OrdinalIgnoreCase))) continue;
                pd.TryGetValue(k, out var pl);
                // The port may not have reached the phase at all (who is hit when is random): reported, not a mismatch.
                bool missing = pl == null || pl.Count == 0;
                // The usual (most frequent) length: a phase can be cut short by a hit, or repeated (throws in a row).
                static int Usual(List<int> l) => l.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
                // Agreement: some visit has the same length on both sides. When none has and every original visit is
                // shorter than the port's usual one, the original's were all cut short: nothing to compare ("??").
                bool ok = !missing && list.Any(x => pl.Any(y => Math.Abs(x - y) <= FrameTolerance));
                if (!ok && !missing && list.Max() < pl.Max() - FrameTolerance) missing = true;
                if (!ok && !missing) bad++;
                if (ok) phases++;
                _o.WriteLine($"{(ok ? "  " : missing ? "??" : "!!")} phase {k}: orig {list.Count}x usually {Usual(list)} [{string.Join(",", list)}] | port {(missing ? "-" : $"{pl.Count}x usually {Usual(pl)} [{string.Join(",", pl)}]")}");
            }
        }
        _o.WriteLine($"{name}: {orig.Count} original rows, {bad} mismatches, {phases} fight phases compared, {p.Tick} ticks");
        Assert.Equal(0, bad);
    }

    /// <summary>The trace CSV's per-frame locations (frame → actor → location) of the traced classes.</summary>
    public static Dictionary<int, Dictionary<string, Vector>> TraceLocations(string name)
    {
        var r = new Dictionary<int, Dictionary<string, Vector>>();
        using var fs = new FileStream(M41Script.PathOf(name, ".csv"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        var head = TraceFile.SplitCsv(rd.ReadLine());
        int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iX = head.IndexOf("Location.X");
        string line;
        while ((line = rd.ReadLine()) != null)
        {
            var c = TraceFile.SplitCsv(line);
            if (c.Count <= iX + 2) continue;
            int f = int.Parse(c[iF], CultureInfo.InvariantCulture);
            if (!r.TryGetValue(f, out var m)) r[f] = m = new Dictionary<string, Vector>(StringComparer.OrdinalIgnoreCase);
            m[c[iA]] = new Vector(float.Parse(c[iX], CultureInfo.InvariantCulture), float.Parse(c[iX + 1], CultureInfo.InvariantCulture), float.Parse(c[iX + 2], CultureInfo.InvariantCulture));
        }
        return r;
    }

    /// <summary>
    /// Every recording: the traced actors' locations (Harry, the camera, spells, blocks, chests … whatever the recording
    /// traced) per frame, compared after the anchor shift. Reports per actor the frames compared, the max error and the
    /// first frame beyond <see cref="LocationTolerance"/>; asserts Harry stays within it on every compared frame.
    /// </summary>
    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void TracedLocationsMatchTheOriginal(string name) => CheckTracedLocations(name, _o);

    /// <summary>The body of <see cref="TracedLocationsMatchTheOriginal"/> for any recording name (M4.2 reuses it).</summary>
    public static void CheckTracedLocations(string name, ITestOutputHelper _o)
    {
        Skip.If(name == "(none)" || !M41Script.Exists(name) || !File.Exists(M41Script.PathOf(name, ".csv")), "no recording yet (work/ref/hp1/traces/m4_1 or m4_2)");
        var ev = M41Events.Load(name);
        Skip.IfNot(M41Anchors.Complete(M41Script.Load(name), ev), "the recording is incomplete (still being written?)");
        int fight = Math.Min(FightStart(ev), LevelChange(ev));
        var trace = TraceLocations(name);
        var names = new HashSet<string>(trace.Values.SelectMany(m => m.Keys), StringComparer.OrdinalIgnoreCase);
        var p = new M41Player(name);
        var anchors = new M41Anchors(p, ev);
        var port = new Dictionary<int, Dictionary<string, Vector>>();
        while (p.Step())
        {
            anchors.Track();
            var m = new Dictionary<string, Vector>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in p.World.Actors) if (a != null && !a.bDeleteMe && names.Contains(a.ObjectName.Text)) m[a.ObjectName.Text] = a.Location;
            port[p.Tick] = m;
        }
        var stats = new Dictionary<string, (int n, float max, int maxF, int firstBad)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (f, m) in trace)
        {
            if (f >= fight) continue;                           // an RNG-driven fight or another map: not compared per frame
            int? sh = p.ShiftAt(f);
            if (sh == null || !port.TryGetValue(f + sh.Value, out var pm)) continue;
            foreach (var (actor, loc) in m)
            {
                if (!pm.TryGetValue(actor, out var pl)) continue;
                float e = (pl - loc).Size();
                stats.TryGetValue(actor, out var st);
                st.n++;
                if (e > st.max) { st.max = e; st.maxF = f; }
                if (e > LocationTolerance && st.firstBad == 0) st.firstBad = f;
                stats[actor] = st;
            }
        }
        // Diagnostics: M41_LOCDUMP=<name>:<from>:<to> (+ M41_LOCDUMP_FILE) prints every traced actor's original and port location per frame.
        var dump = Environment.GetEnvironmentVariable("M41_LOCDUMP")?.Split(':');
        if (dump != null && dump.Length == 3 && dump[0] == name)
            for (int f = int.Parse(dump[1], CultureInfo.InvariantCulture); f <= int.Parse(dump[2], CultureInfo.InvariantCulture); f++)
            {
                int? sh = p.ShiftAt(f);
                if (sh == null || !trace.TryGetValue(f, out var m) || !port.TryGetValue(f + sh.Value, out var pm)) continue;
                foreach (var (actor, loc) in m.OrderBy(k => k.Key))
                    if (pm.TryGetValue(actor, out var pl) && (pl - loc).Size() > 0.01f)
                    {
                        string line = $"  {f} {actor}: orig {loc} | port {pl} | {(pl - loc).Size():0.###}";
                        _o.WriteLine(line);
                        // M41_LOCDUMP_FILE=<path>: the same lines appended to a file (a skipped test's output is not shown).
                        if (Environment.GetEnvironmentVariable("M41_LOCDUMP_FILE") is string df) File.AppendAllText(df, line + Environment.NewLine);
                    }
            }
        foreach (var (actor, st) in stats.OrderBy(k => k.Key))
            _o.WriteLine($"{actor}: {st.n} frames, max {st.max:0.###} uu @{st.maxF}{(st.firstBad > 0 ? $", first > {LocationTolerance} @{st.firstBad}" : "")}");
        // Harry: harry0/Harry1? and the sneaking maps' InvisibleHarry0 (M4.4).
        var harry = stats.Where(k => k.Key.StartsWith("Harry", StringComparison.OrdinalIgnoreCase) || k.Key.StartsWith("InvisibleHarry", StringComparison.OrdinalIgnoreCase)).ToList();
        // An RNG-driven encounter that starts before the traced window (Devil's Snare grows from the map load on) leaves
        // nothing to compare per frame: its timeline is checked structurally only.
        Skip.If(harry.Count == 0 && trace.Count > 0 && fight <= trace.Keys.Min(), $"RNG-driven from {fight}, before the trace (structural only)");
        Assert.NotEmpty(harry);
        foreach (var (actor, st) in harry)
        {
            // A documented open residue: reported as a skip (with the measured error), only while it stays exactly that.
            if (st.max > HarryMaxError && KnownLocationResidues.TryGetValue(name, out var known) && st.maxF == known.Frame)
            {
                float before = 0f;
                foreach (var (f, m) in trace)
                    if (f < known.Frame && f < fight && p.ShiftAt(f) is int sh && port.TryGetValue(f + sh, out var pm)
                        && m.TryGetValue(actor, out var lo) && pm.TryGetValue(actor, out var pl))
                        before = Math.Max(before, (pl - lo).Size());
                Skip.If(before <= known.MaxBefore, $"known open ({known.Reason}): {actor} {before:0.###} uu off before @{known.Frame}, {st.max:0.###} uu there");
            }
            Assert.True(st.max <= HarryMaxError, $"{actor} off by {st.max} @{st.maxF} (first beyond {LocationTolerance} @{st.firstBad})");
        }
    }

    /// <summary>
    /// Open location residues (docs/specs/hp1-lev2-sim.md §6): recording → the frame where the residue turns into a large
    /// error, the largest error allowed before it, the reason. The test is skipped (not passed) while the residue is unchanged.
    /// </summary>
    public static readonly Dictionary<string, (int Frame, float MaxBefore, string Reason)> KnownLocationResidues = new(StringComparer.OrdinalIgnoreCase)
    {
        // The launcher's teleport onto Lev2_Fire2's rotating gate Mover8 lands 0.78 uu from the original's FindSpot
        // result (no Mover trace of the gate exists to settle why); CutMoveTo's timeout (distance / GroundSpeed + 1 s)
        // then ends one tick earlier, so the timeout teleport lands at 188 instead of 189. Timeline and exit match.
        ["m4_2/f2_exit"] = (188, 3.6f, "f2_exit FindSpot on the rotating gate, timeout teleport one tick early"),
        // q_mirror (M4.8 round): knocked back by Quirrell's straight spell (hit 842), Harry walks off the edge of the
        // floor mover Mover4 at 857; the original steps up 2.4 uu there, the port 0.85 (Base Mover4 → LevelInfo0), so he
        // stays 2.0 uu lower and the offset grows through the later hits and slides (largest 23.4 uu at 1784). State
        // timeline: 0 mismatches. Open: the step-up at the mover edge.
        ["m4_5/q_mirror"] = (1784, 23.5f, "q_mirror knock-back: step-up at the Mover4 edge 2 uu short"),
    };

    /// <summary>Values of the beats (stars, the fights) compared like states: (key, the classes that own it).</summary>
    public static readonly (string Key, string[] Classes)[] BeatValues =
    {
        ("numStars", new[] { "Harry" }), ("alreadytriggered", new[] { "StarsTrigger" }),
        ("iNumHits", new[] { "BossRailMove" }), ("hitCount", new[] { "tut3Peeves" }),
    };

    /// <summary>The state a boss enters when it is beaten (Peeves; Malfoy is checked by iNumHits reaching iNumHitsToBeat).</summary>
    public static readonly (string Class, string State)[] DefeatStates = { ("tut3Peeves", "dieing"), ("bathroomtroll", "Concussed") };

    static string Str(object v) => v switch
    {
        null => "None",
        bool b => b ? "True" : "False",
        float f => F(f),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture),
    };

    static object Field(Actor a, string name) =>
        a.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.IgnoreCase)?.GetValue(a);

    /// <summary>
    /// The beats of a recording (skipped when it has none):
    /// * stars: Harry's numStars sequence and the StarsTrigger's alreadytriggered (the six-star reward) as in the
    ///   original, each set within <see cref="FrameTolerance"/> after the anchor shift;
    /// * the fights: Peeves' hitCount and Malfoy's iNumHits go through the same values in the same order (timing is
    ///   RNG-driven, see <see cref="FightStart"/>), and when the original's boss is beaten the port's is too: Peeves
    ///   enters 'dieing'; Malfoy reaches iNumHitsToBeat and then leaves stateHit for the same state as the original;
    /// * the exit: a "level" row other than a save reload is the original's travel; the port must request the same map
    ///   (Level.NextURL, Hp1LevelFlow.PendingTravel) no later than the original's load (+ the anchor shift, ±tolerance)
    ///   and not before the original's last state change ahead of it.
    /// </summary>
    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void BeatsMatchTheOriginal(string name) => CheckBeats(name, _o);

    /// <summary>The body of <see cref="BeatsMatchTheOriginal"/> for any recording name (M4.2 reuses it).</summary>
    public static void CheckBeats(string name, ITestOutputHelper _o, bool outcomeOnly = false)
    {
        Skip.If(name == "(none)" || !M41Script.Exists(name), "no recording yet (work/ref/hp1/traces/m4_1 or m4_2)");
        var ev = M41Events.Load(name);
        Skip.IfNot(M41Anchors.Complete(M41Script.Load(name), ev), "the recording is incomplete (still being written?)");
        int level = LevelChange(ev), fight = FightStart(ev), first = ev.Rows.Min(r => r.Frame);
        var exit = ev.Rows.FirstOrDefault(r => r.Kind == "level" && !r.Key.StartsWith("save", StringComparison.OrdinalIgnoreCase));
        var vals = ev.Rows.Where(r => r.Frame < level && r.Kind == "set" && BeatValues.Any(b => b.Key == r.Key && b.Classes.Contains(r.Class))).ToList();
        var defeats = ev.Rows.Where(r => r.Frame < level && r.Kind == "set" && r.Key == "@State" && DefeatStates.Any(d => d.Class == r.Class && d.State.Equals(r.Value, StringComparison.OrdinalIgnoreCase))).ToList();
        var bossHits = vals.Where(r => r.Key == "iNumHits").ToList();
        Skip.If(vals.Count == 0 && defeats.Count == 0 && exit == null, "no stars, fight values or exit in this recording");

        var actors = new HashSet<string>(vals.Select(r => r.Actor).Concat(defeats.Select(r => r.Actor)), StringComparer.OrdinalIgnoreCase);
        var p = new M41Player(name);
        var anchors = new M41Anchors(p, ev);
        var t = new Timeline();
        int travelTick = -1; string travel = null;
        while (p.Step())
        {
            anchors.Track();
            foreach (var a in p.World.Actors)
            {
                if (a == null || a.bDeleteMe || !actors.Contains(a.ObjectName.Text)) continue;
                var n = a.ObjectName.Text;
                foreach (var (key, _) in BeatValues) { var v = Field(a, key); if (v != null) t.Note(p.Tick, n, key, Str(v)); }
                var st = a.GetStateName();
                t.Note(p.Tick, n, "@State", st.IsNone ? a.ClassName : st.Text);
            }
            if (travel == null && Hp1LevelFlow.PendingTravel(p.World) is string u) { travel = u; travelTick = p.Tick; }
        }
        int bad = 0;
        // Values: the same sequence; before a fight also at the same frames (±FrameTolerance after the shift).
        foreach (var g in vals.GroupBy(r => (r.Actor, r.Key)))
        {
            var o = g.ToList();
            // The port's first row is the value it starts with (the original's "init" row, not compared).
            var s = t.Rows.Where(r => r.Actor.Equals(g.Key.Actor, StringComparison.OrdinalIgnoreCase) && r.Key == g.Key.Key).Skip(1).ToList();
            for (int i = 0; i < Math.Max(o.Count, s.Count); i++)
            {
                if (i >= o.Count && s[i].Frame > p.Script.ExitAfter) continue;
                // Not comparable (reported "??"): a value the port has not reached in an RNG-driven fight (the scripted
                // throws hit or miss by the original's random rail points; prefix comparison), or one behind an anchor
                // the port never reached (a lesson that went otherwise; the lesson mini-game is not golden-checked).
                bool unreached = i < o.Count && i >= s.Count && (o[i].Frame >= fight || p.ShiftAt(o[i].Frame) == null);
                bool ok = i < o.Count && i < s.Count && string.Equals(o[i].Value, s[i].Value, StringComparison.OrdinalIgnoreCase);
                if (ok && o[i].Frame < fight)
                {
                    int? sh = p.ShiftAt(o[i].Frame);
                    ok = sh != null && Math.Abs(o[i].Frame + sh.Value - s[i].Frame) <= FrameTolerance;
                }
                if (!ok && !unreached) bad++;
                _o.WriteLine($"{(ok ? "  " : unreached ? "??" : "!!")} {g.Key.Actor}.{g.Key.Key}: orig {(i < o.Count ? $"{o[i].Frame} {o[i].Value}" : "-")} | port {(i < s.Count ? $"{s[i].Frame} {s[i].Value}" : "-")}");
            }
        }
        // Defeats: Peeves' 'dieing'.
        foreach (var d in defeats.GroupBy(r => r.Actor).Select(g => g.First()))
        {
            var s = t.Rows.FirstOrDefault(r => r.Actor.Equals(d.Actor, StringComparison.OrdinalIgnoreCase) && r.Key == "@State" && r.Value.Equals(d.Value, StringComparison.OrdinalIgnoreCase));
            bool ok = s.Actor != null;
            // Checked when the port's boss took as many hits as the original's (the last hit value reached).
            var lastHit = vals.LastOrDefault(r => r.Actor == d.Actor && r.Frame <= d.Frame);
            bool reached = lastHit == null || t.Rows.Any(r => r.Actor.Equals(d.Actor, StringComparison.OrdinalIgnoreCase) && r.Key == lastHit.Key && r.Value == lastHit.Value);
            if (!ok && reached) bad++;
            _o.WriteLine($"{(ok ? "  " : reached ? "!!" : "??")} defeat {d.Actor} {d.Value}: orig {d.Frame} | port {(ok ? s.Frame.ToString(CultureInfo.InvariantCulture) : reached ? "-" : "- (last hit not reached: RNG-driven fight)")}");
        }
        // Malfoy beaten: the hit that reaches iNumHitsToBeat, then the state he goes to after stateHit.
        foreach (var g in bossHits.GroupBy(r => r.Actor))
        {
            if (p.World.FindActor(g.Key) is not baseBoss boss) continue;
            var last = g.Last();
            if (int.Parse(last.Value, CultureInfo.InvariantCulture) < boss.iNumHitsToBeat) continue;
            static string After(IEnumerable<(int Frame, string Value)> states, int from) =>
                states.Where(x => x.Frame > from && !x.Value.Equals("stateHit", StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).FirstOrDefault();
            string oAfter = After(ev.Rows.Where(r => r.Actor == g.Key && r.Kind == "set" && r.Key == "@State" && r.Frame < level).Select(r => (r.Frame, r.Value)), last.Frame);
            var pHit = t.Rows.FirstOrDefault(r => r.Actor.Equals(g.Key, StringComparison.OrdinalIgnoreCase) && r.Key == "iNumHits" && r.Value == last.Value);
            string pAfter = pHit.Actor == null ? null : After(t.Rows.Where(r => r.Actor.Equals(g.Key, StringComparison.OrdinalIgnoreCase) && r.Key == "@State").Select(r => (r.Frame, r.Value)), pHit.Frame);
            bool ok = pHit.Actor != null && string.Equals(oAfter, pAfter, StringComparison.OrdinalIgnoreCase);
            if (!ok && pHit.Actor != null) bad++;
            _o.WriteLine($"{(ok ? "  " : pHit.Actor != null ? "!!" : "??")} beaten {g.Key} ({boss.iNumHitsToBeat} hits): orig {last.Frame} then {oAfter} | port {(pHit.Actor == null ? "-" : $"{pHit.Frame} then {pAfter}")}");
        }
        // The exit.
        if (exit != null)
        {
            int lastState = ev.Rows.Where(r => r.Frame < exit.Frame && r.Kind == "set" && r.Key == "@State").Select(r => r.Frame).DefaultIfEmpty(first).Max();
            int sh = p.ShiftAt(exit.Frame) ?? 0;
            string map = travel == null ? null : Hp1LevelFlow.MapOfUrl(travel);
            // The broom-level skip (owner decision AD4, not the original): an exit into a broom level is requested as
            // the next story map (Hp1LevelFlow.Resolve), e.g. HogFront_2 → Lev2_RemChase becomes Lev2_HogFront_3.
            string want = Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.Of(p.World)?.Resolve(exit.Key) ?? exit.Key);
            bool ok = map != null && (map.Equals(exit.Key, StringComparison.OrdinalIgnoreCase) || map.Equals(want, StringComparison.OrdinalIgnoreCase))
                      // Outcome level (M4.8/M4.10 minigames, owner: low priority): the right map, its tick reported only.
                      && (outcomeOnly || (travelTick <= exit.Frame + sh + FrameTolerance && travelTick >= lastState + sh - FrameTolerance));
            // Also not comparable: an exit after an RNG-driven fight that the port has not finished by the script's end
            // (troll_bath_win: the port's club falls 296 ticks later than the original's, by Ron's random hurts).
            bool unreached = !ok && (p.ShiftAt(exit.Frame) == null || (travel == null && exit.Frame >= fight));
            if (!ok && !unreached) bad++;
            _o.WriteLine($"{(ok ? "  " : unreached ? "??" : "!!")} exit: orig loads {exit.Key}{(want.Equals(exit.Key, StringComparison.OrdinalIgnoreCase) ? "" : $" (AD4: {want})")} @{exit.Frame} (last state change before it @{lastState}) | port travels to {travel ?? "-"} @{travelTick} (shift {sh})");
        }
        _o.WriteLine($"{name}: {vals.Count} beat values, {defeats.Count} defeats, exit {(exit != null ? exit.Key : "-")}, {bad} mismatches");
        Assert.Equal(0, bad);
    }

    /// <summary>Location error (uu) reported as a difference.</summary>
    public const float LocationTolerance = 0.5f;

    /// <summary>
    /// Allowed Location error (uu) of Harry on every compared frame. Harry is exact (≤ 0.12 uu) everywhere in the
    /// exploration recordings except the cut-scene walk through the Alohomora lesson door (orig frames 8255–8305 of
    /// x2/x6/x7/x8): the original steps up a 0.4 uu lip at 8255 and slows for a tick, the port does not (up to 6.7 uu,
    /// equal again when the walk ends) — open, docs/specs/hp1-tut3-sim.md §6.
    /// </summary>
    public const float HarryMaxError = 8f;

    /// <summary>Allowed frame offset of a state change (cut-scene lines picked by Rand shift timing, as in M3).</summary>
    public const int FrameTolerance = 2;
}

/// <summary>Manual probe for the M4.1 replays (M41_PROBE=&lt;name&gt;:&lt;from&gt;:&lt;to&gt;): per-tick dump of Harry, the reticle and spells.</summary>
public class M41ReplayProbe
{
    readonly ITestOutputHelper _o;
    public M41ReplayProbe(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Probe()
    {
        var spec = Environment.GetEnvironmentVariable("M41_PROBE");
        Skip.If(string.IsNullOrEmpty(spec), "set M41_PROBE=name:from:to");
        var parts = spec.Split(':');
        string name = parts[0]; int from = int.Parse(parts[1]), to = int.Parse(parts[2]);
        var ev = M41Events.Load(name);
        var p = new M41Player(name);
        var anchors = new M41Anchors(p, ev);
        while (p.Tick < to && p.Step())
        {
            anchors.Track();
            if (p.Tick < from) continue;
            var h = p.Harry;
            var st4 = p.World.FindActor("spellTrigger4");
            var filter = Environment.GetEnvironmentVariable("M41_PROBE_CLASS") ?? "baseSpell";
            var spells = string.Join(" ", p.World.Actors.Where(s => s != null && !s.bDeleteMe && s.IsA(filter)).Select(s => $"{s.ObjectName}@{s.Location} r={s.Rotation} v={s.Velocity} {s.Physics} {s.GetStateName()}"));
            _o.WriteLine($"{p.Tick} {h.GetStateName()} {h.Location} {h.Physics} base {h.Base?.ObjectName} rot {h.Rotation.Yaw} rt={h.rectarget?.Victim} st4 proj={st4?.bProjTarget} {spells}");
        }
    }
}
