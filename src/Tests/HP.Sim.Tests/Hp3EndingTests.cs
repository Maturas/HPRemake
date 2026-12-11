using System;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content18 (H3.26): the end of HP3 reached through the achievements gate — the last day (HP3_GroundsHub GState100)
/// with the whole achievements list done, the page's Back → 10530EndLastDayYes → HP3_Final → the final credits to their
/// end (ExitCredits).
/// </summary>
public class Hp3EndingTests
{
    readonly ITestOutputHelper _o;
    public Hp3EndingTests(ITestOutputHelper o) { _o = o; }

    static readonly string[] ChallengeLevels = { "CR", "CRB", "DL", "DLB", "GL", "GLB" };

    /// <summary>
    /// **Staging (labelled, not by input in this test):** the achievements each earned by input in their own tests, put
    /// into the managers as the session's travel carries them (ChallengeStarManager.RestoreFound,
    /// WizardCardManager.MarkWizardCardAsOwned, PortraitPasswordManager.RestoreOwned):
    /// the three challenges' ten shields (Hp3Ch1BTests / Ch1_PlaysAThenBByInputToTheStory, Hp3Ch2BTests
    /// Ch2_PlaysAThenBByInput…, Hp3GlaciusTests.Glacius_AllShieldsAcrossTravelByInput), the pixie, Monster Book and
    /// Hippogriff card sets (Hp3MiniGameTests.Pixie_ByInput_AllFiveBattles, Mbom_ByInput_AllFiveBooks,
    /// Hippo_ByInput_AllFiveTracks) and the eight portrait passwords (Hp3VendorTests.Vendor_BuyAllPasswords_ByInput).
    /// </summary>
    internal static void StageAchievements(World w)
    {
        var csm = Hp3Game.ChallengeStarManagerOf(w);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < ChallengeStarManager.MAXLEVELS; i++)
        {
            var fs = csm.FoundStatus[i];
            bool ch = ChallengeLevels.Any(id => string.Equals(id, fs.LevelID, StringComparison.OrdinalIgnoreCase));
            string old = csm.SaveFound().Substring(i * ChallengeStarManager.MAXSHIELDS, ChallengeStarManager.MAXSHIELDS);
            for (int j = 0; j < ChallengeStarManager.MAXSHIELDS; j++) sb.Append(ch && j < fs.NumInLevel ? '1' : old[j]);
        }
        csm.RestoreFound(sb.ToString());
        var wcm = Hp3Game.WizardCardManagerOf(w);
        foreach (var c in new[] { "WC_Babayaga", "WC_MalodoraGrymm", "WC_LeticiaSomnolens", "WC_OldMotherHubbard", "WC_CordeliaMisericordia",
                                  "WC_JoscelindWadcock", "WC_GwenogJones", "WC_CyprianYoudle", "WC_RoderickPlumpton", "WC_BowmanWright",
                                  "WC_BrantheBloodthirsty", "WC_Cyclops", "WC_Goliath", "WC_Morholt", "WC_HengistofUpperBarnton" })
            wcm.MarkWizardCardAsOwned(Type.GetType($"HP.Game.HP3.HGame.{c}, HP.Game.HP3", true));
        Hp3Game.PortraitPasswordManagerOf(w).RestoreOwned("0,1,2,3,4,5,6,7");
    }

    /// <summary>
    /// HP3_GroundsHub at GState100 (the travel from Harry's exam) with the achievements list complete (staged, see
    /// <see cref="StageAchievements"/>): 10510TaskedLastDay → the achievements page shows every item done; the player's
    /// Back → MenuExitEvent[0] 10530EndLastDayYes → ChangeLevel HP3_Final; HP3_Final: 10530EndLastDayYes_EndGame (the
    /// train home) → RunFinalCredits → the credits roll (HPPageCredits over credits.txt) to its end → ExitCredits. Nothing
    /// in this test is the original's bLastDayCheat.
    /// </summary>
    [SkippableFact]
    public void Ending_AchievementsDone_ToTheFinalCredits() => PlayEnding(StageAchievements);

    /// <summary>The test's play with the achievements put in place by <paramref name="restore"/> (H3.28:
    /// <see cref="Hp3LongRouteTests"/> restores the save of its by-input runs instead of <see cref="StageAchievements"/>).</summary>
    internal void PlayEnding(Action<World> restore)
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_GroundsHub", "GSTATE100");
        restore(r.w);
        r.WaitScenes();
        r.Idle(60 * 2, () => Hp3Game.AchievementsPage(r.w) != null);
        var ach = Hp3Game.Achievements(r.w);
        _o.WriteLine("achievements: " + string.Join(" ", ach.Select(a => $"{a.count}/{a.of}{(a.done ? "+" : "")}")));
        Assert.NotNull(Hp3Game.AchievementsPage(r.w));
        Assert.All(ach.Take(7), a => Assert.True(a.done));
        Assert.False(((HPHeroController)Hp3Game.GetHeroController(r.w)).bLastDayCheat);
        Assert.True(Hp3Game.CloseAchievements(r.w));   // the page's Back
        r.Idle(60 * 90, () => Hp3Game.PendingTravel(r.w) != null);
        Assert.True(r.Played("10530EndLastDayYes"));
        Assert.False(r.Played("10531EndLastDayNO"));
        Assert.StartsWith("HP3_Final", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);

        var f = Hp3InsideHubTests.StartMap(_o, "HP3_Final", "GSTATE100", from: "HP3_GroundsHub");
        f.Idle(60 * 120, () => Hp3Game.FinalCredits(f.w));
        Assert.True(f.Played("10530EndLastDayYes_EndGame"));
        Assert.True(Hp3Game.FinalCredits(f.w), "RunFinalCredits");
        var roll = CreditsRoll.Load(Unreal.Formats.Tests.TestData.RequireHP3().SystemDir);
        int ticks = 0;
        while (!roll.Advance(1f / 60f) && ticks < 60 * 200) { f.Step(null); ticks++; }   // the page's timer on real time
        _o.WriteLine($"credits rolled {ticks / 60f:0.0} s; exited {roll.Exited}");
        Assert.True(roll.Exited);
        Assert.True(Hp3Game.EndFinalCredits(f.w));   // ExitCredits
        Assert.False(Hp3Game.FinalCredits(f.w));
    }
}
