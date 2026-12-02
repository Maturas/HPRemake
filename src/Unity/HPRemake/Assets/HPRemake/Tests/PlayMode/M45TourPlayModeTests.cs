using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using NUnit.Framework;
using UnityEngine.TestTools;
using B = HPRemake.Tests.ChapterTour.Beat;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.5 tour (M4.5.md §3): Chapter 5 and the ending, Lev5_fluffy (loaded directly) → Lev5_Snare → (Lev5_FlyKeys
    /// skipped, AD4) → Lev5_Chess → Lev5_Final → Snapes_Office → book 16 → startup, 1 and 3 players, on the trace agent's
    /// golden input scripts (work\ref\hp1\traces\m4_5\, each replayed from the map's start): Fluffy's arrival, the bite,
    /// the flute (a head listening and falling asleep, a miss), all heads asleep → CutScene3; Devil's Snare growing and
    /// hurting, Incendio on a snare and on the sausage kids → CutScene2; the chess board (pieces fighting, the winning
    /// line → ExitCutscene); the potion puzzle (shuffles, the five hits → PotionWin); Quirrell in the block room (the
    /// pushed block shot back), the mirror fight (volleys, Harry killed → the game's reload; the defeat → +60 points →
    /// book 6 → Snapes_Office); Snape's office scene → book 16 (folio, credits) → startup. Output work\tour\m4_5\&lt;n&gt;p\.
    /// The book pages themselves (6, 16 folio/credits) are drawn by M45EndingPlayModeTests (the tour runs without the book).
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M45Tour
    /// </summary>
    public sealed class M45TourPlayModeTests
    {
        static List<B> Beats() => new List<B>
        {
            // ---- Lev5_fluffy (golden scripts replay from the map's load).
            new B { Map = "Lev5_Fluffy", Name = "f_arrival", Scripts = new[] { "f_arrival" }, GoldenTicks = new[] { 60, 700, 1500, 2400, 3500, 4600, 5760 },
                    Watch = new[] { "Fluffy", "FluffyHeadL", "FluffyHeadM", "FluffyHeadR" } },
            new B { Map = "Lev5_Fluffy", Name = "f_meet", Scripts = new[] { "f_meet" }, GoldenTicks = new[] { 5800, 6100, 6900, 7500, 8205, 8290 },
                    Watch = new[] { "Flute", "FluteWind" } },
            new B { Map = "Lev5_Fluffy", Name = "f_attack", Scripts = new[] { "f_attack" }, GoldenTicks = new[] { 8215, 8520, 8560, 8600, 8622, 8640, 8700, 8960 } },
            new B { Map = "Lev5_Fluffy", Name = "f_flute_head", Scripts = new[] { "f_flute_head" }, GoldenTicks = new[] { 8240, 8300, 8420, 8480, 8560, 8660, 8800, 9000 },
                    Watch = new[] { "FluteSleepFX", "FluteNoteFX", "Flute" } },
            new B { Map = "Lev5_Fluffy", Name = "f_flute_miss", Scripts = new[] { "f_flute_miss" }, GoldenTicks = new[] { 8235, 8260, 8300, 8380 },
                    Watch = new[] { "FluteSleepFX", "FluteNoteFX", "Flute" } },
            new B { Map = "Lev5_Fluffy", Name = "f_all_asleep", Scripts = new[] { "f_all_asleep" }, GoldenTicks = new[] { 9290, 9850, 10131, 10160, 10220, 10320, 10800, 11500, 12100 },
                    ExitActor = "CutScene3", ExitTo = "Lev5_Snare" },
            // ---- Lev5_Snare.
            new B { Map = "Lev5_Snare", Name = "s_arrival", Scripts = new[] { "s_arrival" }, GoldenTicks = new[] { 60, 460, 900, 1185, 1280 } },
            new B { Map = "Lev5_Snare", Name = "s_idle", Scripts = new[] { "s_idle" }, GoldenTicks = new[] { 1300, 1600, 1955, 1975, 2137, 2343, 2430 },
                    Watch = new[] { "DevilsSnareNew", "SausageRollKidOnAStick" } },
            new B { Map = "Lev5_Snare", Name = "s_incendio_snare", Scripts = new[] { "s_incendio_snare" }, GoldenTicks = new[] { 1310, 1372, 1400, 1460, 1530, 1640, 1690 } },
            new B { Map = "Lev5_Snare", Name = "s_sausage", Scripts = new[] { "s_sausage" }, GoldenTicks = new[] { 1505, 1600, 1700, 1772, 1820, 1860, 2200, 2800 },
                    ExitActor = "CutScene2", ExitTo = "Lev5_Chess", Watch = new[] { "SausageRollKidOnAStick", "DevilKidHead" } },
            // ---- Lev5_Chess (player 1 only; players 2/3 spectate).
            new B { Map = "Lev5_Chess", Name = "c_arrival", Scripts = new[] { "c_arrival" }, GoldenTicks = new[] { 60, 300, 600, 800 } },
            new B { Map = "Lev5_Chess", Name = "c_board", Scripts = new[] { "c_board" }, GoldenTicks = new[] { 900, 1600, 2380, 2440, 2480, 2600, 2700, 2805, 2830, 3000, 3300, 3460 },
                    Watch = new[] { "ChessSelectFlaredSquare", "ChessTrail", "ChessExplo" } },
            new B { Map = "Lev5_Chess", Name = "c_win", Scripts = new[] { "c_win" }, GoldenTicks = new[] { 3470, 3540, 3920, 3925, 4417, 4640, 5000, 5397, 5405, 5600, 5830 },
                    ExitActor = "CutScene2", ExitTo = "Lev5_Final", Watch = new[] { "ChessSelectFlaredSquare", "ChessTrail", "ChessExplo" } },
            // ---- Lev5_Final: the potion puzzle (player 1 only), Quirrell.
            new B { Map = "Lev5_Final", Name = "p_arrival", Scripts = new[] { "p_arrival" }, GoldenTicks = new[] { 30, 100, 150 } },
            new B { Map = "Lev5_Final", Name = "p_start", Scripts = new[] { "p_start" }, GoldenTicks = new[] { 300, 700, 1065, 1100, 1300, 1400, 1500, 1726, 1790 },
                    Watch = new[] { "DummyPotionBottle", "MagicPotionBottle", "Potion_sparkle", "Potion_flash" } },
            new B { Map = "Lev5_Final", Name = "p_win", Scripts = new[] { "p_win" }, GoldenTicks = new[] { 1765, 1800, 2200, 2690, 3895, 5050, 6265, 6400, 6800, 7360 },
                    Watch = new[] { "DummyPotionBottle", "MagicPotionBottle" } },
            new B { Map = "Lev5_Final", Name = "q_meet", Scripts = new[] { "q_meet" }, GoldenTicks = new[] { 300, 950, 1400, 1800, 2175, 2220 } },
            new B { Map = "Lev5_Final", Name = "q_flip", Scripts = new[] { "q_flip" }, GoldenTicks = new[] { 2185, 2215, 2240, 2500, 2525, 2540, 2585, 2700, 2860, 2935 },
                    Watch = new[] { "spellFlip", "spellVoldemortStraight" } },
            new B { Map = "Lev5_Final", Name = "q_phase1", Scripts = new[] { "q_phase1" }, GoldenTicks = new[] { 260, 500, 690, 845, 860, 910, 970, 1275, 1340, 1372, 1450, 1560 },
                    ExpectReload = true, Watch = new[] { "spellVoldemortStraight", "VoldEffectCircling", "Mirror", "Hub5Column", "Hub5Gargoyle" } },
            new B { Map = "Lev5_Final", Name = "q_win", Scripts = new[] { "q_win" }, GoldenTicks = new[] { 690, 722, 760, 800, 845, 1000, 1500, 2000 },
                    ExitTo = "Snapes_Office", Watch = new[] { "VoldEffectCircling", "VoldEffectLob", "VoldBigFireBall" } },
            // ---- Snapes_Office: the epilogue, then book 16 (done at once without the book) → startup.
            new B { Map = "Snapes_Office", Name = "o_scene", Scripts = new[] { "o_scene" }, GoldenTicks = new[] { 60, 600, 1200, 1600, 2000, 2600, 3100, 3180 },
                    ExitActor = "TriggerGotoStoryBook0", ExitTo = "startup" },
        };

        [UnityTest, Timeout(5400000)] public IEnumerator M45Tour_Chapter5_1Player() => Tour(1);
        [UnityTest, Timeout(5400000)] public IEnumerator M45Tour_Chapter5_3Players() => Tour(3);

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var t = new ChapterTour { Chunk = "m4_5", StartMap = "Lev5_Fluffy", Beats = Beats() };
            t.Check = s =>
            {
                string travel = string.Join(";", s.TravelLog);
                foreach (var hop in new[] { "Lev5_Fluffy→Lev5_Snare", "Lev5_Snare→Lev5_Chess", "Lev5_Chess→Lev5_Final", "Lev5_Final→Snapes_Office" })
                    Assert.That(s.TravelLog.Any(x => x.StartsWith(hop, StringComparison.OrdinalIgnoreCase)), hop + ": " + travel);
                Assert.That(s.StoryBookLog.Any(x => x.StartsWith("6:")), "book 6 after the Quirrell fight: " + string.Join(";", s.StoryBookLog));
                Assert.That(s.StoryBookLog.Any(x => x.StartsWith("16:")), "book 16 (end game) from Snape's office: " + string.Join(";", s.StoryBookLog));
                Assert.That(Enumerable.Range(0, players).Count(k => s.Sim.HasPlayer(k)), Is.EqualTo(players), "every player travelled");
            };
            yield return t.Run(players);
        }
    }
}
