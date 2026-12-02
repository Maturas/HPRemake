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
    /// M4.4 tour (M4.4.md §3): sneaking, Lev4_Sneak (loaded directly) → Lev4_Sneak2 → Lev5_Fluffy, 1 and 3 players, with a
    /// caught sequence on each map (cloak taken off by console "set", Harry walked into Filch / Mrs Norris: freeze,
    /// 'caughtbyfilch', the game's slot reload once for the party), the cloak fade (aiming shows Harry, standing still
    /// hides him), Filch's lantern light, the weights room, the Norbert beat and both exits. Output work\tour\m4_4\&lt;n&gt;p\.
    /// No golden scripts yet (work\ref\hp1\traces\m4_4\): fallbacks.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M44Tour
    /// </summary>
    public sealed class M44TourPlayModeTests
    {
        static readonly string[] CloakOff = { "set InvisibleHarry bHasCloak 0", "set InvisibleHarry Opacity 1" };

        static List<B> Beats() => new List<B>
        {
            // ---- Lev4_Sneak.
            new B { Map = "Lev4_Sneak", Name = "s1_arrival", Scripts = new[] { "s1_arrival" }, Ticks = 1800, Shots = new[] { 30, 600, 1200, 1799 }, Watch = new[] { "FilchLantern" } },
            new B { Map = "Lev4_Sneak", Name = "s1_patrol", Scripts = new[] { "s1_patrol" }, Ticks = 600, Shots = new[] { 10, 300, 599 }, Watch = new[] { "FilchLantern" } },
            // Aiming (LeftMouse held, playeraiming) makes Harry visible; releasing fades him back (3·(1−InvisibleValue)/s).
            new B { Map = "Lev4_Sneak", Name = "s1_cloak", Scripts = new[] { "s1_cloak" }, Hold = new[] { "LeftMouse" }, Ticks = 60, Shots = new[] { 2, 8, 14, 30, 59 } },
            new B { Map = "Lev4_Sneak", Name = "s1_cloak_off", Scripts = new[] { "s1_cloak_off" }, Ticks = 60, Shots = new[] { 4, 10, 20, 59 }, NoCutWait = true },
            new B { Map = "Lev4_Sneak", Name = "s1_caught", Scripts = new[] { "s1_caught" }, Execs = CloakOff, Near = "SneakFilch0", NearDist = 140f, Hold = new[] { "Up" },
                    Ticks = 1500, Shots = new[] { 10, 40, 90, 150, 240, 400, 700 }, ExpectReload = true, Watch = new[] { "FilchLantern" } },
            new B { Map = "Lev4_Sneak", Name = "s1_peeves", Scripts = new[] { "s1_peeves" }, Near = "hub4Peeves0", NearDist = 300f, Ticks = 480, Shots = new[] { 10, 240, 479 } },
            new B { Map = "Lev4_Sneak", Name = "s1_tower_filch", Scripts = new[] { "s1_tower_filch" }, Near = "SneakFilch3", NearDist = 420f, Ticks = 300, Shots = new[] { 10, 150, 299 },
                    Watch = new[] { "FilchLantern" } },
            new B { Map = "Lev4_Sneak", Name = "s1_norbert", Scripts = new[] { "s1_norbert" }, Start = new[] { "CutScene17" }, ExitTo = "Lev4_Sneak2",
                    Ticks = 3000, Shots = new[] { 30, 300, 700, 1200, 1800, 2400 } },
            // ---- Lev4_Sneak2.
            new B { Map = "Lev4_Sneak2", Name = "s2_arrival", Scripts = new[] { "s2_arrival" }, Ticks = 1500, Shots = new[] { 30, 500, 1000, 1499 } },
            new B { Map = "Lev4_Sneak2", Name = "s2_norris", Scripts = new[] { "s2_norris_jump", "s2_norris" }, Near = "SneakNorris0", NearDist = 400f, Ticks = 600, Shots = new[] { 10, 200, 400, 599 } },
            new B { Map = "Lev4_Sneak2", Name = "s2_weights", Scripts = new[] { "s2_weights" }, Teleport = new[] { 6207f, -5055f, 1060f, 16384f }, CamBack = 150f, CamUp = 90f, Ticks = 420, Shots = new[] { 10, 140, 280, 419 },
                    Watch = new[] { "ElevatorMover" } },
            new B { Map = "Lev4_Sneak2", Name = "s2_norris_caught", Scripts = new[] { "s2_norris_caught" }, Execs = CloakOff, Near = "SneakNorris1", NearDist = 120f, Hold = new[] { "Up" },
                    Ticks = 1500, Shots = new[] { 10, 40, 90, 150, 240, 400, 700 }, ExpectReload = true },
            new B { Map = "Lev4_Sneak2", Name = "s2_exit", Scripts = new[] { "s2_exit" }, Start = new[] { "CutScene0" }, ExitTo = "Lev5_Fluffy", Ticks = 2400, Shots = new[] { 30, 300, 900 } },
        };

        [UnityTest, Timeout(5400000)] public IEnumerator M44Tour_Sneaking_1Player() => Tour(1);
        [UnityTest, Timeout(5400000)] public IEnumerator M44Tour_Sneaking_3Players() => Tour(3);

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var t = new ChapterTour { Chunk = "m4_4", StartMap = "Lev4_Sneak", Beats = Beats() };
            t.Check = s =>
            {
                Assert.That(s.TravelLog.Any(x => x.StartsWith("Lev4_Sneak→Lev4_Sneak2", StringComparison.OrdinalIgnoreCase)), "Lev4_Sneak→Lev4_Sneak2: " + string.Join(";", s.TravelLog));
                Assert.That(s.Options.Map, Is.EqualTo("Lev5_Fluffy").IgnoreCase, "Lev4_Sneak2 exits into Lev5_Fluffy: " + string.Join(";", s.TravelLog));
                Assert.That(t.Reloads.Count, Is.GreaterThanOrEqualTo(1), "a caught sequence ended in the slot reload: " + string.Join(";", s.LoadLog));
                Assert.That(Enumerable.Range(0, players).Count(k => s.Sim.HasPlayer(k)), Is.EqualTo(players), "every player travelled");
                Assert.That(t.BeatStats.Values.Any(v => v.translucent > 0), "a see-through (cloaked) Harry was drawn");
            };
            yield return t.Run(players);
        }
    }
}
