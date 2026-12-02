using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.2 golden tests (docs/milestones/M4.2.md §1–§2, spec docs/specs/hp1-lev2-sim.md): every recording under
/// work/ref/hp1/traces/m4_2/ (the trace agent's Chapter 2 beats) is replayed from its map load with its input script
/// only, through the M4.1 harness (M41Replay / M41GoldenTests' checks): the watched actors' state timelines, the traced
/// locations and the beats (exits). Recordings that are absent or still being written are skipped.
/// </summary>
public class M42GoldenTests
{
    readonly ITestOutputHelper _o;
    public M42GoldenTests(ITestOutputHelper o) { _o = o; }

    public static IEnumerable<object[]> Recordings()
    {
        var dir = M41Script.Dir42;
        var names = new List<string>();
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir, "*.input.txt"))
            {
                var n = Path.GetFileName(f);
                n = n.Substring(0, n.Length - ".input.txt".Length);
                if (File.Exists(Path.Combine(dir, n + "_events.csv"))) names.Add("m4_2/" + n);
            }
        if (names.Count == 0) names.Add("(none)");
        return names.OrderBy(n => n, StringComparer.Ordinal).Select(n => new object[] { n });
    }

    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void StateTimelineMatchesTheOriginal(string name) => M41GoldenTests.CheckStateTimeline(name, _o);

    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void TracedLocationsMatchTheOriginal(string name) => M41GoldenTests.CheckTracedLocations(name, _o);

    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void BeatsMatchTheOriginal(string name) => M41GoldenTests.CheckBeats(name, _o);
}
