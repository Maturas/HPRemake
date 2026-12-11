using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content20 (H3.28): the long by-input route — HP3's achievements earned by the by-input runs of the challenges and the
/// minigames, carried in one save to the last day and the credits (instead of <see cref="Hp3EndingTests.StageAchievements"/>).
/// </summary>
public class Hp3LongRouteTests
{
    readonly ITestOutputHelper _o;
    public Hp3LongRouteTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The save the runs build up: the challenge shields (ChallengeStarManager.SaveFound, one flag per shield),
    /// the wizard cards (WizardCardManager.SaveFound), the portrait passwords (SaveOwned), the cauldron cakes earned.</summary>
    sealed class Save
    {
        public string Shields;
        public readonly HashSet<string> Cards = new HashSet<string>(StringComparer.Ordinal);
        public string Passwords = "";
        public int Cakes, Beans;

        public void Add(string what, World w, ITestOutputHelper o)
        {
            var csm = Hp3Game.ChallengeStarManagerOf(w);
            string s = csm.SaveFound();
            Shields = Shields == null ? s : new string(Shields.Zip(s, (a, b) => a == '1' || b == '1' ? '1' : a).ToArray());
            foreach (var c in Hp3Game.WizardCardManagerOf(w).SaveFound().Split(',', StringSplitOptions.RemoveEmptyEntries)) Cards.Add(c);
            var carrier = w.Level.InventoryCarrierPawn as KWPawn;
            int cakes = carrier?.GetInventoryCount(new Name("CauldronCake")) ?? 0, beans = carrier?.GetInventoryCount(new Name("Jellybean")) ?? 0;
            Cakes += cakes; Beans += beans;
            o.WriteLine($"== {what}: shields {csm.NumFound()} in this run ({Shields.Count(ch => ch == '1')} saved), cards {Cards.Count} saved, cakes +{cakes} ({Cakes}), beans +{beans} ({Beans})");
        }

        public void Restore(World w)
        {
            Hp3Game.ChallengeStarManagerOf(w).RestoreFound(Shields);
            Hp3Game.WizardCardManagerOf(w).RestoreFound(string.Join(",", Cards));
            Hp3Game.PortraitPasswordManagerOf(w).RestoreOwned(Passwords);
        }
    }

    /// <summary>
    /// The whole achievements list by input, carried in one save: the three challenges played by input from their intros
    /// through their B maps to the win (Hp3Ch1ATests.Ch1_PlaysAThenBByInputToTheStory, Hp3Ch2BTests
    /// .Ch2_ChallengeAThenBByInputWins, Hp3GlaciusTests.Glacius_AllShieldsAcrossTravelByInput: 30 shields), the three
    /// minigames' card sets (Hp3MiniGameTests Pixie/Mbom/Hippo by input and the COMC lesson, Hp3ComcTests: 15 cards; the lesson gives
    /// WC_JoscelindWadcock), the eight portrait passwords bought by input at the shop (Hp3VendorTests.PlayPasswords: the cakes
    /// earned by the runs above carried, **the rest of the 139 staged** — labelled there), then HP3_GroundsHub at GState100
    /// with that save restored (as the game's travel carries the managers' persistent data): the achievements page all done,
    /// Back → 10530EndLastDayYes → HP3_Final → the credits (Hp3EndingTests.PlayEnding).
    /// **Not the original order (labelled):** each run starts its map at the game state it has in the story and the save is
    /// merged after it (each run's own map does not read the others' state); the runs are not chained through the hubs'
    /// walks between them (those are covered by the hub tests).
    /// </summary>
    [SkippableFact]
    public void LongRoute_ByInput_AchievementsToTheCredits()
    {
        var save = new Save();
        save.Add("Carpe Retractum challenge", new Hp3Ch1ATests(_o).PlayCh1Whole(), _o);
        save.Add("Draconifors challenge", new Hp3Ch2BTests(_o).PlayCh2Whole(), _o);
        save.Add("Glacius challenge", new Hp3GlaciusTests(_o).PlayGlaciusWhole(), _o);
        save.Add("pixie battles", new Hp3MiniGameTests(_o).PlayPixieWhole(), _o);   // H3.29: earned by input again (no staging)
        save.Add("Monster Books", new Hp3MiniGameTests(_o).PlayMbomWhole(), _o);
        save.Add("Care of Magical Creatures lesson", new Hp3ComcTests(_o).PlayLessonWhole(), _o);   // the set's first card
        save.Add("Hippogriff tracks", new Hp3MiniGameTests(_o).PlayHippoWhole(), _o);
        Assert.Equal(30, save.Shields.Count(ch => ch == '1'));
        var shop = new Hp3VendorTests(_o).PlayPasswords(save.Cakes);
        save.Passwords = Hp3Game.PortraitPasswordManagerOf(shop).SaveOwned();
        save.Add("the shop", shop, _o);
        _o.WriteLine($"save: shields '{save.Shields}', cards {string.Join(",", save.Cards.OrderBy(c => c))}, passwords {save.Passwords}");
        new Hp3EndingTests(_o).PlayEnding(save.Restore);
    }
}
