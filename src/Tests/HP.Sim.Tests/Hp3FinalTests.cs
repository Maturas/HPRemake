using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp3ExamTests;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content16 (H3.24): the end of HP3's story — HP3_GroundsHub at GState100 after Harry's exam (10530EndLastDayYes →
/// ChangeLevel HP3_Final) and HP3_Final (the train home, 10530EndLastDayYes_EndGame: RunFinalCredits).
/// </summary>
public class Hp3FinalTests
{
    readonly ITestOutputHelper _o;
    public Hp3FinalTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Dev (HP_PROBE=1, DEV_MAP / DEV_STATE): what a map holds at a game state — the scenes at the start, the
    /// hero, the cut-scene triggers and gameplay actors.</summary>
    [SkippableFact]
    public void Final_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, Environment.GetEnvironmentVariable("DEV_MAP") ?? "HP3_GroundsHub", Environment.GetEnvironmentVariable("DEV_STATE") ?? "GSTATE100");
        r.Idle(60 * int.Parse(Environment.GetEnvironmentVariable("DEV_IDLE") ?? "2"));
        _o.WriteLine($"scenes {string.Join(", ", r.Scenes)}; hero {r.Where} health {r.Hero?.Health}; travel {Hp3Game.PendingTravel(r.w)}");
        foreach (var a in r.w.Actors.Where(a => a != null && !a.bDeleteMe && a.bInCurrentGameState && (a is Triggers || a is KWCutScene || a is Pawn || a is HP.Game.HP3.kwGame.Dispatcher
                || a.GetType().Name.Contains("Trigger") || a.GetType().Name.Contains("Game") || a.GetType().Name.Contains("Credits"))).OrderBy(a => a.Location.X))
            _o.WriteLine($"  {a.GetType().Name} {a.ObjectName} at {a.Location} tag {a.Tag} ev {a.Event} st {a.GetStateName()} hid {a.bHidden} coll {a.bCollideActors}" + (a is KWCutScene c ? $" file {c.ScriptFileName}" : ""));
        foreach (var l in CutLog.Lines(r.w).TakeLast(30)) _o.WriteLine("  log " + l);
        if (Environment.GetEnvironmentVariable("DEV_FIELDS") != null || Environment.GetEnvironmentVariable("DEV_WHO") != null) DevLook(r);
    }

    static string Ach(Run r) => string.Join(" ", Hp3Game.Achievements(r.w).Select(a => $"{a.count}/{a.of}{(a.done ? "✓" : "")}"));

    /// <summary>
    /// HP3_GroundsHub at GState100 (where Harry's exam page's Exit travels, H3.24): 10510TaskedLastDay plays, its exit
    /// triggers MenuObject_FinalDay — the achievements page opens; the player's Back click with the list not complete
    /// (a fresh game: no shields, cards or passwords) → 10531EndLastDayNO (McGonagall sends Harry back), the page closed;
    /// then bumping into Dumbledore again (CutSceneTrigger3, 10510TaskedLastDay_1stBump) brings the page back.
    /// </summary>
    [SkippableFact]
    public void LastDay_AchievementsPage_NotDone_GoesBack()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_GroundsHub", "GSTATE100");
        r.WaitScenes();
        r.Idle(60 * 2, () => Hp3Game.AchievementsPage(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; page {Hp3Game.AchievementsPage(r.w)?.ObjectName}; {Ach(r)}; {r.Where}");
        Assert.True(r.Played("10510TaskedLastDay"));
        Assert.NotNull(Hp3Game.AchievementsPage(r.w));
        Assert.True(Hp3Game.CloseAchievements(r.w));   // the player's Back click (see LastDay.cs)
        Assert.Null(Hp3Game.AchievementsPage(r.w));
        r.Idle(60 * 2, () => r.Played("10531EndLastDayNO"));
        r.WaitScenes();
        foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains("MenuObject") || l.Contains("Achievements") || l.Contains("ENDLASTDAY")).TakeLast(10)) _o.WriteLine("  log " + l);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; page {Hp3Game.AchievementsPage(r.w)?.ObjectName}; travel {Hp3Game.PendingTravel(r.w)}; {r.Where}");
        Assert.True(r.Played("10531EndLastDayNO"), "the list not complete → 10531EndLastDayNO");
        Assert.False(r.Played("10530EndLastDayYes"));
        Assert.Null(Hp3Game.PendingTravel(r.w));
    }

    /// <summary>
    /// The last day's Yes branch and HP3_Final (H3.24). **Staging (not by input):** the original's
    /// HPHeroController.bLastDayCheat stands in for the complete achievements list (the minigames and the portrait
    /// passwords it needs are not ported, docs/milestones/H3.24.md); the Back click then takes MenuExitEvent[0]:
    /// 10530EndLastDayYes → ChangeLevel HP3_Final. HP3_Final: 10530EndLastDayYes_EndGame (the train home) plays to its
    /// RunFinalCredits (bFinalCredits: the credits page).
    /// </summary>
    [SkippableFact]
    public void LastDay_Yes_ToTheFinalAndTheCredits()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_GroundsHub", "GSTATE100");
        r.WaitScenes();
        r.Idle(60 * 2, () => Hp3Game.AchievementsPage(r.w) != null);
        ((HPHeroController)Hp3Game.GetHeroController(r.w)).bLastDayCheat = true;   // staging, see the summary
        Assert.True(Hp3Game.CloseAchievements(r.w));
        r.Idle(60 * 90, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}");
        Assert.True(r.Played("10530EndLastDayYes"));
        Assert.StartsWith("HP3_Final", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);

        var f = Hp3InsideHubTests.StartMap(_o, "HP3_Final", "GSTATE100");
        f.Idle(60 * 120, () => Hp3Game.FinalCredits(f.w));
        _o.WriteLine($"t{f.w.Level.TimeSeconds:0.0} final: scenes {string.Join(", ", f.Scenes)}; credits {Hp3Game.FinalCredits(f.w)}");
        foreach (var l in CutLog.Lines(f.w).Where(l => l.Contains("Credits") || l.Contains("[47]") || l.Contains("SceneEnded")).TakeLast(6)) _o.WriteLine("  log " + l);
        Assert.True(f.Played("10530EndLastDayYes_EndGame"));
        Assert.True(Hp3Game.FinalCredits(f.w), "RunFinalCredits: the credits page");
        // HPPageCredits.InitComponent's songs: every song stopped (PAUSESOUNDS), the page's own (a looping stab) started.
        Assert.Contains(CutLog.Lines(f.w), l => l == "HPPageCredits PAUSESOUNDS, PlayMusic " + CreditsRoll.Song);
        Assert.True(Hp3Game.EndFinalCredits(f.w));                   // ExitCredits (the roll's end / Esc)
        Assert.False(Hp3Game.FinalCredits(f.w));
        Assert.Contains(f.w.Events, e => e.Kind == SimEventKind.StopStreamMusic);
    }

    /// <summary>
    /// H3.25: the credits roll of HGame.HPPageCredits over the install's System\credits.txt (CreditsRoll): the first
    /// timer tick wraps slot 0 to the bottom (Y 0.9) with the file's first line ("**KnowWonder Studio": font 0, the marker
    /// dropped); the lines move up 0.004 per 0.02 s; after the file's last line the slots run empty, the page shuts down
    /// 2 s after the last one leaves and ExitCredits.
    /// </summary>
    [SkippableFact]
    public void Credits_Roll()
    {
        var roll = CreditsRoll.Load(Unreal.Formats.Tests.TestData.RequireHP3().SystemDir);
        Assert.NotNull(roll);
        _o.WriteLine($"{roll.FileString.Count} lines; first '{roll.FileString[0]}'");
        Assert.True(roll.FileString.Count > 400);
        Assert.False(roll.Advance(0.02f));
        Assert.Equal("KnowWonder Studio", roll.LS[0].Text);
        Assert.Equal(0, roll.LS[0].FontSize);
        Assert.Equal(0.9f, roll.LS[0].Y, 4);
        Assert.Equal(0.1f + (0.8f / 18) - 0.004f, roll.LS[1].Y, 4);
        int ticks = 1;
        var seen = new HashSet<string>();
        while (!roll.Advance(0.02f) && ticks < 60 * 100) { ticks++; foreach (var l in roll.LS) if (l.Valid && l.Text != "") seen.Add(l.Text); }
        float secs = ticks * 0.02f;
        _o.WriteLine($"exited after {secs:0.0} s; {seen.Count} distinct lines seen; index {roll.StringIndex}");
        Assert.True(roll.Exited);
        Assert.True(roll.ShuttingDown);
        Assert.Equal(roll.FileString.Count + 1, roll.StringIndex);   // read up to Length (GetString's own bound)
        Assert.Contains("Michael Waite", seen);
        // 0.2 screen per second over 0.8 per slot cycle: ≈ 4.5 file lines per second, + the last lines' climb and 2 s.
        Assert.InRange(secs, roll.FileString.Count / 4.5f, roll.FileString.Count / 4.5f + 12f);
    }
}
