using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.3 golden tests (docs/milestones/M4.3.md §1–§2, spec docs/specs/hp1-ch3-sim.md): every recording under
/// work/ref/hp1/traces/m4_3/ (the trace agent's Chapter 3 beats) is replayed from its map load with its input script
/// only, through the M4.1 harness (M41Replay / M41GoldenTests' checks): the watched actors' state timelines, the traced
/// locations and the beats (exits). New recordings are picked up as they land; absent or incomplete ones are skipped.
/// </summary>
public class M43GoldenTests
{
    readonly ITestOutputHelper _o;
    public M43GoldenTests(ITestOutputHelper o) { _o = o; }

    public static IEnumerable<object[]> Recordings() => M41Script.RecordingsOf("m4_3");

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
