using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner feedback 2026-11-14 (genfix), speaker names for the Weasley twins: HP1's twin lines have IDs naming both
/// (FRED_GEORGE_*, fred_george_new_*), but the scene saying a line knows the twin — CutScene TALK&lt;n&gt; (cast member n)
/// and a bump/emote line (the bumped baseChar). The narrator records that actor for the presentation
/// (baseNarrator.PresentationTalker, not in snapshots); DialogSpeakers turns its class into "Fred"/"George".
/// </summary>
public class GenfixTalkerTests
{
    readonly ITestOutputHelper _o;
    public GenfixTalkerTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static void Step(World w) { for (int i = 0; i < 3; i++) w.SetInput(i, InputFrame.Empty); w.Tick(Dt); }

    static (World w, baseHarry h) Tut1AfterIntro()
    {
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(0));
        for (int t = 0; t < 600 && !CutSceneSkip.SequenceRunning(w); t++) Step(w);
        CutSceneSkip.RunToEnd(w, () => Step(w));
        return (w, (baseHarry)host.PawnOf(0));
    }

    /// <summary>
    /// Lev_Tut1 CutScene52 (the twins meet Harry): "Talk FRED_GEORGE_001" on cast 1 = Tut1Fred2, "Talk2 FRED_GEORGE_002"
    /// on cast 2 = Tut1George3 (level data, work/hp1/levels/cutscenes/Lev_Tut1.txt).
    /// </summary>
    [SkippableFact]
    public void CutSceneTalkNamesTheTwin()
    {
        var (w, h) = Tut1AfterIntro();
        var cs = (CutScene)w.FindActor("CutScene52");
        Assert.NotNull(cs);
        w.FarMoveActor(h, cs.Location, false, true);
        cs.StartPlaying();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long serial = -1;
        for (int t = 0; t < 60 * 120 && cs.bPlaying; t++)
        {
            CutSceneSkip.SkipLines(w);
            Step(w);
            var n = h.theNarrator;
            if (n == null || n.PresentationTalkerSerial == serial) continue;
            serial = n.PresentationTalkerSerial;
            string cls = n.PresentationTalker?.GetType().Name;
            _o.WriteLine($"tick {t}: {n.PresentationTalkerLine} said by {cls ?? "(not known)"}");
            seen[n.PresentationTalkerLine] = cls;
        }
        Assert.Equal("Tut1Fred", seen.GetValueOrDefault("FRED_GEORGE_001"));
        Assert.Equal("Tut1George", seen.GetValueOrDefault("FRED_GEORGE_002"));
        Assert.Equal("Tut1Fred", seen.GetValueOrDefault("FRED_GEORGE_003"));
        Assert.Equal("Tut1George", seen.GetValueOrDefault("FRED_GEORGE_004"));
    }

    /// <summary>A bump/emote line is said by the baseChar itself; a later line without a talker clears the record.</summary>
    [SkippableFact]
    public void BumpLineNamesTheBumpedTwin()
    {
        var (w, h) = Tut1AfterIntro();
        var george = (baseChar)w.FindActor("Tut1George1");
        Assert.NotNull(george);
        george.DoEmoteLine("(Talk)<FRED_GEORGE_013>");
        var n = h.theNarrator;
        Assert.Equal("FRED_GEORGE_013", n.PresentationTalkerLine);
        Assert.Same(george, n.PresentationTalker);
        n.DeliverDialog("FRED_GEORGE_017");
        Assert.Equal("FRED_GEORGE_017", n.PresentationTalkerLine);
        Assert.Null(n.PresentationTalker);
    }
}
