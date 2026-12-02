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
    /// M4.3 tour (M4.3.md §3): Chapter 3 from Lev3_Intro (loaded directly) → Lev3_Lumos → Lev3_PreDungeon → Lev3_Dungeon →
    /// Lev3_DungeonB → Lev3_PreTroll → Lev3_Troll → [Lev3_Quid2 skipped] → Lev4_Sneak, 1 and 3 players, 1280×960, output
    /// work\tour\m4_3\&lt;n&gt;p\ (ChapterTour). No golden scripts exist yet (work\ref\hp1\traces\m4_3\): every beat has a
    /// fallback (teleport next to the actor, the traces' cast sequence, events as the player, the map's own exit actor).
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M43Tour
    /// </summary>
    public sealed class M43TourPlayModeTests
    {
        static List<B> Beats() => new List<B>
        {
            // ---- Lev3_Intro: arrival, Quirrell's Lumos lesson, exit.
            new B { Map = "Lev3_Intro", Name = "i3_arrival", Scripts = new[] { "intro_arrival", "i3_arrival" }, Ticks = 1500, Shots = new[] { 30, 500, 1000, 1499 } },
            new B { Map = "Lev3_Intro", Name = "i3_lesson", Scripts = new[] { "intro_lesson", "i3_lesson" }, LessonTrigger = "SpellLearnTrigger0",
                    Near = "SpellLearnTrigger0", NearDist = 200f, Event = "SpellLearnTrigger", Ticks = 900, Shots = new[] { 30, 200, 450, 899 } },
            new B { Map = "Lev3_Intro", Name = "i3_exit", Scripts = new[] { "i3_exit" }, ExitActor = "CutScene4", ExitTo = "Lev3_Lumos", Ticks = 30, Shots = new[] { 10 } },
            // ---- Lev3_Lumos: gargoyles (Lumos), Lumos platforms, Peeves, exit.
            new B { Map = "Lev3_Lumos", Name = "l3_arrival", Scripts = new[] { "lumos_arrival", "l3_arrival" }, Ticks = 1200, Shots = new[] { 30, 400, 800, 1199 } },
            new B { Map = "Lev3_Lumos", Name = "l3_gargoyle", Scripts = new[] { "lumos_gargoyle", "l3_gargoyle" }, Teleport = new[] { -176f, 1904f, -83f, 35550f }, Casts = 3, CastEvery = 120,
                    Ticks = 480, Shots = new[] { 10, 40, 140, 260, 479 }, Watch = new[] { "LumosPlatform", "Lumos_fly", "Lumos_hit" } },
            new B { Map = "Lev3_Lumos", Name = "l3_gargoyle_event", Scripts = new[] { "l3_gargoyle_event" }, Near = "gargoyle7", NearDist = 260f, Event = "GargoylePlatforms2",
                    Ticks = 300, Shots = new[] { 10, 60, 299 }, Watch = new[] { "LumosPlatform" } },
            new B { Map = "Lev3_Lumos", Name = "l3_peeves", Scripts = new[] { "lumos_peeves", "l3_peeves" }, Teleport = new[] { 2767f, 357f, 470f, 0f }, Event = "PeevesEncounter", Casts = 4,
                    Ticks = 600, Shots = new[] { 10, 100, 250, 400, 599 } },
            new B { Map = "Lev3_Lumos", Name = "l3_exit", Scripts = new[] { "l3_exit" }, ExitActor = "TriggerChangeLevel0", ExitTo = "Lev3_PreDungeon", Ticks = 30, Shots = new[] { 10 } },
            // ---- Lev3_PreDungeon.
            new B { Map = "Lev3_PreDungeon", Name = "pd3_arrival", Scripts = new[] { "pred_arrival", "pd3_arrival" }, Ticks = 900, Shots = new[] { 30, 450, 899 } },
            new B { Map = "Lev3_PreDungeon", Name = "pd3_exit", Scripts = new[] { "pred_exit", "pd3_exit" }, ExitActor = "CutScene4", ExitTo = "Lev3_Dungeon", Ticks = 30, Shots = new[] { 10 } },
            // ---- Lev3_Dungeon: Snape's cauldron, ingredients, the Bloody Baron and his wind, the teleporter.
            new B { Map = "Lev3_Dungeon", Name = "d3_arrival", Scripts = new[] { "dun_arrival", "d3_arrival" }, Ticks = 1500, Shots = new[] { 30, 500, 1000, 1499 } },
            new B { Map = "Lev3_Dungeon", Name = "d3_cauldron", Scripts = new[] { "dun_cauldron", "d3_cauldron" }, Near = "PotionsMasterCauldron0", NearDist = 220f, Ticks = 300, Shots = new[] { 10, 150, 299 } },
            new B { Map = "Lev3_Dungeon", Name = "d3_dittany", Scripts = new[] { "dun_dittany", "d3_dittany" }, Near = "Dittany1", NearDist = 40f, Ticks = 120, Shots = new[] { 5, 119 } },
            new B { Map = "Lev3_Dungeon", Name = "d3_baron", Scripts = new[] { "dun_baron", "d3_baron" }, Near = "BloodyBaron0", NearDist = 260f, Event = "Wind", Ticks = 480, Shots = new[] { 10, 120, 240, 479 },
                    Watch = new[] { "BloodyBaron", "TriggerWind" } },
            new B { Map = "Lev3_Dungeon", Name = "d3_bark", Scripts = new[] { "d3_bark" }, Near = "WiggentreeBark0", NearDist = 40f, Ticks = 120, Shots = new[] { 5, 119 } },
            new B { Map = "Lev3_Dungeon", Name = "d3_molly", Scripts = new[] { "d3_molly" }, Near = "Molly0", NearDist = 40f, Ticks = 120, Shots = new[] { 5, 119 } },
            new B { Map = "Lev3_Dungeon", Name = "d3_teleporter", Scripts = new[] { "dun_teleporter", "d3_teleporter" }, Near = "Teleporter1", NearDist = 10f, Ticks = 180, Shots = new[] { 5, 60, 179 } },
            new B { Map = "Lev3_Dungeon", Name = "d3_exit", Scripts = new[] { "dun_exit", "d3_exit" }, ExitActor = "CutScene5", ExitTo = "Lev3_DungeonB", Ticks = 30, Shots = new[] { 10 } },
            // ---- Lev3_DungeonB: gargoyles and Lumos platforms, mucus, the Baron pair, exit to Snape.
            new B { Map = "Lev3_DungeonB", Name = "db3_arrival", Scripts = new[] { "dunb_arrival", "db3_arrival" }, Ticks = 1200, Shots = new[] { 30, 400, 800, 1199 } },
            new B { Map = "Lev3_DungeonB", Name = "db3_gargoyle", Scripts = new[] { "dunb_gargoyles", "db3_gargoyle" }, Near = "gargoyle1", NearDist = 260f, Casts = 3, CastEvery = 120,
                    Ticks = 480, Shots = new[] { 10, 40, 140, 260, 479 }, Watch = new[] { "LumosPlatform" } },
            new B { Map = "Lev3_DungeonB", Name = "db3_mucus", Scripts = new[] { "dunb_flobber", "db3_mucus" }, Near = "FlobberwormMucus1", NearDist = 40f, Ticks = 120, Shots = new[] { 5, 119 } },
            new B { Map = "Lev3_DungeonB", Name = "db3_baron", Scripts = new[] { "db3_baron" }, Near = "BloodyBaron1", NearDist = 260f, Ticks = 400, Shots = new[] { 10, 200, 399 } },
            new B { Map = "Lev3_DungeonB", Name = "db3_exit", Scripts = new[] { "dunb_exit", "db3_exit" }, ExitActor = "CutScene1", ExitTo = "Lev3_PreTroll", Ticks = 30, Shots = new[] { 10 } },
            // ---- Lev3_PreTroll: Ron leads the way (cut scenes).
            new B { Map = "Lev3_PreTroll", Name = "pt3_arrival", Scripts = new[] { "pret_arrival", "pt3_arrival" }, Ticks = 1800, Shots = new[] { 30, 600, 1200, 1799 } },
            new B { Map = "Lev3_PreTroll", Name = "pt3_exit", Scripts = new[] { "pret_exit", "pt3_exit" }, ExitActor = "CutScene5", ExitTo = "Lev3_Troll", Ticks = 30, Shots = new[] { 10 } },
            // ---- Lev3_Troll: the chase (troll + chase camera; a clubbed Harry reloads) and the bathroom fight.
            new B { Map = "Lev3_Troll", Name = "t3_arrival", Scripts = new[] { "troll_intro", "t3_arrival" }, Ticks = 900, Shots = new[] { 30, 450, 899 } },
            new B { Map = "Lev3_Troll", Name = "t3_chase", Scripts = new[] { "troll_chase_run", "t3_chase" }, Teleport = new[] { -2425f, -2180f, 60f, 16384f }, Event = "TrollBossTriggerEvent",
                    Hold = new[] { "Up" }, Ticks = 900, Shots = new[] { 10, 60, 150, 300, 450, 600, 899 }, Watch = new[] { "BossTrollChase" } },
            new B { Map = "Lev3_Troll", Name = "t3_bathroom", Scripts = new[] { "troll_bath_throws", "t3_bathroom" }, Teleport = new[] { 15221f, -2162f, -459f, 3487f }, Event = "BTrollEncounterTrigger",
                    Casts = 8, CastEvery = 150, Ticks = 1500, Shots = new[] { 10, 120, 300, 500, 700, 900, 1200, 1499 },
                    Watch = new[] { "TrollThrowPipe", "TrollThrowToilet", "TrollThrowSink", "TrollThrowStone", "TrollThrowWood", "TrollThrowBaseFragment" } },
            new B { Map = "Lev3_Troll", Name = "t3_exit", Scripts = new[] { "troll_bath_win", "t3_exit" }, ExitActor = "CutScene3", ExitTo = "Lev3_Quid2", Ticks = 30, Shots = new[] { 10 } },
        };

        [UnityTest, Timeout(5400000)] public IEnumerator M43Tour_Chapter3_1Player() => Tour(1);
        [UnityTest, Timeout(5400000)] public IEnumerator M43Tour_Chapter3_3Players() => Tour(3);

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var t = new ChapterTour { Chunk = "m4_3", StartMap = "Lev3_Intro", Beats = Beats() };
            t.Check = s =>
            {
                foreach (var hop in new[] { "Lev3_Intro→Lev3_Lumos", "Lev3_Lumos→Lev3_PreDungeon", "Lev3_PreDungeon→Lev3_Dungeon", "Lev3_Dungeon→Lev3_DungeonB",
                                            "Lev3_DungeonB→Lev3_PreTroll", "Lev3_PreTroll→Lev3_Troll" })
                    Assert.That(s.TravelLog.Any(x => x.StartsWith(hop, StringComparison.OrdinalIgnoreCase)), hop + ": " + string.Join(";", s.TravelLog));
                Assert.That(s.SkipLog.Any(x => x.StartsWith("Lev3_Quid2", StringComparison.OrdinalIgnoreCase)), "Lev3_Quid2 (broom) skipped: " + string.Join(";", s.SkipLog));
                Assert.That(s.Options.Map, Is.EqualTo("Lev4_Sneak").IgnoreCase, "Lev3_Troll exits (Lev3_Quid2 skipped) into Chapter 4: " + string.Join(";", s.TravelLog));
                Assert.That(Enumerable.Range(0, players).Count(k => s.Sim.HasPlayer(k)), Is.EqualTo(players), "every player travelled");
                Assert.That(t.BeatStats.Values.Any(v => v.lights > 0), "a moving light (spell projectile) was drawn");
                Assert.That(t.BeatStats.Values.Any(v => v.wand), "Harry's wand was drawn");
            };
            yield return t.Run(players);
        }
    }
}
