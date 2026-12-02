using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine.TestTools;
using B = HPRemake.Tests.ChapterTour.Beat;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.10 Quidditch presentation (docs/specs/m4-5-presentation.md §7): Lev2_Quid1 (story match) and Quid_SlythA (league
    /// match) loaded directly, the golden scripts of work\ref\hp1\traces\m4_10\ (the intro states, following the snitch,
    /// the progress shortcut, the catch bar, the catch, the victory) with side-by-sides against work\ref\hp1\shots\m4_10\
    /// (q_quid1_play, q_quid1_win, q_slytha). The match HUD (QuidHud: progress bar, catch bar), the snitch / bludgers /
    /// quaffle / 8 players, the commentator's lines (sounds.csv) and the crowd; Lev2_Quid1 ends by its 'End' cut scene →
    /// Lev3_Intro; Quid_SlythA ends in the league page (FEQuidMatchPage). Players 2/3 spectate.
    /// </summary>
    public sealed class M410QuidditchPlayModeTests
    {
        static List<B> Quid1() => new List<B>
        {
            new B { Map = "Lev2_Quid1", Name = "quid1_intro_play", Scripts = new[] { "quid1_intro_play" }, GoldenTicks = new[] { 60, 322, 1200, 3951, 4411, 4620, 4740, 4980, 5114, 5200 },
                    Watch = new[] { "Snitch", "Bludger", "Quaffle", "QuidPlayer", "QuidCommentator", "QuidditchCrowd", "baseQHudGame" } },
            new B { Map = "Lev2_Quid1", Name = "quid1_catch_win", Scripts = new[] { "quid1_catch_win" }, GoldenTicks = new[] { 4500, 4621, 4640, 4647, 4700, 5000, 6000, 6800 },
                    ExitTo = "Lev3_Intro", CatchAssist = true, Watch = new[] { "Snitch", "QuidPlayer", "baseQHudGame" } },
        };

        static List<B> SlythA() => new List<B>
        {
            new B { Map = "Quid_SlythA", Name = "slytha_win", Scripts = new[] { "slytha_win" }, GoldenTicks = new[] { 2, 300, 685, 901, 920, 926, 1200, 2000 }, CatchAssist = true,
                    Watch = new[] { "Snitch", "Bludger", "Quaffle", "QuidPlayer", "QuidCommentator", "baseQHudGame" } },
        };

        // M4.12: the second story match (vs Hufflepuff), golden m4_10\quid2_catch_win (intro states 1668/1913/2603, progress
        // shortcut + catch 2800, Ctrl 2826) → 'End' → Lev4_Sneak.
        static List<B> Quid2() => new List<B>
        {
            new B { Map = "Lev3_Quid2", Name = "quid2_catch_win", Scripts = new[] { "quid2_catch_win" }, GoldenTicks = new[] { 60, 1200, 1700, 1950, 2650, 2801, 2827, 3200, 4200 },
                    ExitTo = "Lev4_Sneak", CatchAssist = true, Watch = new[] { "Snitch", "Bludger", "Quaffle", "QuidPlayer", "QuidCommentator", "baseQHudGame" } },
        };

        [UnityTest, Timeout(2400000)] public IEnumerator M412Quidditch_SecondStoryMatch_1Player() => M48BroomPlayModeTests.Tour(1, "Lev3_Quid2", Quid2(), "Lev3_Quid2→Lev4_Sneak", "m4_10", Commentary);
        [UnityTest, Timeout(2400000)] public IEnumerator M412Quidditch_SecondStoryMatch_3Players() => M48BroomPlayModeTests.Tour(3, "Lev3_Quid2", Quid2(), "Lev3_Quid2→Lev4_Sneak", "m4_10", Commentary);

        [UnityTest, Timeout(2400000)] public IEnumerator M410Quidditch_StoryMatch_1Player() => M48BroomPlayModeTests.Tour(1, "Lev2_Quid1", Quid1(), "Lev2_Quid1→Lev3_Intro", "m4_10", Commentary);
        [UnityTest, Timeout(2400000)] public IEnumerator M410Quidditch_StoryMatch_3Players() => M48BroomPlayModeTests.Tour(3, "Lev2_Quid1", Quid1(), "Lev2_Quid1→Lev3_Intro", "m4_10", Commentary);
        [UnityTest, Timeout(1800000)] public IEnumerator M410Quidditch_LeagueMatch_1Player() => M48BroomPlayModeTests.Tour(1, "Quid_SlythA", SlythA(), null, "m4_10", League);

        static void Commentary(GameSession s)
        {
            var lines = s.Audio?.EventLog?.Where(l => l.IndexOf("Commentary", StringComparison.OrdinalIgnoreCase) >= 0).ToList() ?? new List<string>();
            Assert.That(lines.Count, Is.GreaterThanOrEqualTo(3), "the commentator's lines are heard (sounds.csv AllDialog.127Commentary*)");
        }

        static void League(GameSession s)
        {
            Commentary(s);
            Assert.That(s.LeagueLog.Count, Is.GreaterThan(0), "the league match finished (FEQuidMatchPage): " + string.Join(";", s.LeagueLog));
        }
    }
}
