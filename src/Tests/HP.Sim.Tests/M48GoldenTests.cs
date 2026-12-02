using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.8/M4.9 broom levels (Lev_Tut2, Lev2_RemChase, Lev5_FlyKeys) golden tests, **outcome level** (owner 2026-11-12: minigames are low priority — playable to a result, not frame
/// exact; lead 2026-11-13): every recording under work/ref/hp1/traces/m4_8/ (docs/specs/hp1-broom-traces.md) is replayed from its
/// map load with its input script only (M41Player: hub flow via "exec open", broom keys A/Z, "tap") and its beats are
/// compared (M41GoldenTests.CheckBeats, outcome only: the exit map — its tick is reported, not compared — beat
/// values, defeats). State timelines and per-frame
/// locations are not compared for these maps.
/// </summary>
public class M48GoldenTests
{
    readonly ITestOutputHelper _o;
    public M48GoldenTests(ITestOutputHelper o) { _o = o; }

    public static IEnumerable<object[]> Recordings() => M41Script.RecordingsOf("m4_8");

    [SkippableTheory]
    [MemberData(nameof(Recordings))]
    public void BeatsMatchTheOriginal(string name) => M41GoldenTests.CheckBeats(name, _o, outcomeOnly: true);
}
