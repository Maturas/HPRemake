using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine.TestTools;
using B = HPRemake.Tests.ChapterTour.Beat;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.8/M4.9 broom presentation (docs/specs/m4-5-presentation.md §5, §7): the three broom maps loaded directly, the
    /// trace agent's golden scripts (work\ref\hp1\traces\m4_8\: arrow keys, Z brake, A boost → PlayerButtons.BroomBrake/
    /// BroomBoost → HP.Sim DeviceButtons; the recordings' shortcuts = teleports, "call BroomDraco0 Touch", a progress SET)
    /// replayed from each map's load, side-by-sides with work\ref\hp1\shots\m4_8\ (b_tut2_fly, b_tut2_lesson, b_remchase,
    /// b_flykeys), each map left by its own exit. Players 2/3 spectate player 1 (BroomHarry's solo section).
    ///   Lev_Tut2: flight, wall bump, the whole lesson (82 hoops, Hooch's HUD: hoop timer bar / hoop count) → Lev_Tut3.
    ///   Lev2_RemChase: intro, Draco ahead (bludger mines), four bumps, the action key, spin-out, win → Lev2_HogFront_3.
    ///   Lev5_FlyKeys: intro (hoop trail), the key chase, the catch bar (QuidHud / baseQHudGame), the catch → Lev5_Chess.
    /// Output work\tour\m4_8\&lt;map&gt;_&lt;n&gt;p\ (tour.txt/tour.csv/hud.txt/sounds.csv + compare_*.png).
    /// </summary>
    public sealed class M48BroomPlayModeTests
    {
        static List<B> Tut2() => new List<B>
        {
            new B { Map = "Lev_Tut2", Name = "tut2_fly", Scripts = new[] { "tut2_fly" }, GoldenTicks = new[] { 600, 1200, 1700, 1900, 2100, 2300, 2450, 2600, 2800 },
                    Watch = new[] { "BroomHarry", "BroomHoop", "BroomHooch" } },
            new B { Map = "Lev_Tut2", Name = "tut2_wall", Scripts = new[] { "tut2_wall" }, GoldenTicks = new[] { 1700, 1818, 1830, 1900, 2050 } },
            new B { Map = "Lev_Tut2", Name = "tut2_lesson", Scripts = new[] { "tut2_lesson" }, GoldenTicks = new[] { 1700, 2210, 3000, 4214, 5000, 5339, 5713, 6200 },
                    ExitTo = "Lev_Tut3", Watch = new[] { "BroomHoop", "BroomHooch" } },
        };

        static List<B> RemChase() => new List<B>
        {
            new B { Map = "Lev2_RemChase", Name = "remchase_intro_chase", Scripts = new[] { "remchase_intro_chase" }, GoldenTicks = new[] { 60, 300, 549, 645, 800, 1055, 1300, 1500, 2000, 2400 },
                    Watch = new[] { "BroomDraco", "ThrownRemembrall", "Bludger" } },
            new B { Map = "Lev2_RemChase", Name = "remchase_win", Scripts = new[] { "remchase_win" }, GoldenTicks = new[] { 702, 945, 1062, 1300, 1402, 1440, 1508, 1700, 2200 },
                    ExitTo = "Lev2_HogFront_3", Watch = new[] { "BroomDraco", "ThrownRemembrall", "Bludger" } },
        };

        static List<B> FlyKeys() => new List<B>
        {
            new B { Map = "Lev5_FlyKeys", Name = "flykeys_catch", Scripts = new[] { "flykeys_catch" }, GoldenTicks = new[] { 60, 400, 796, 1100, 1401, 1420, 1440, 1471, 1600, 2000, 2600 },
                    ExitTo = "Lev5_Chess", CatchAssist = true, Watch = new[] { "FlyingKey", "AngryKey", "BroomHoopTrail", "baseQHudGame" } },
        };

        [UnityTest, Timeout(1800000)] public IEnumerator M48Broom_FlyingLesson_1Player() => Tour(1, "Lev_Tut2", Tut2(), "Lev_Tut2→Lev_Tut3");
        [UnityTest, Timeout(1800000)] public IEnumerator M48Broom_FlyingLesson_3Players() => Tour(3, "Lev_Tut2", Tut2(), "Lev_Tut2→Lev_Tut3");
        [UnityTest, Timeout(1800000)] public IEnumerator M48Broom_RemembrallChase_1Player() => Tour(1, "Lev2_RemChase", RemChase(), "Lev2_RemChase→Lev2_HogFront_3");
        [UnityTest, Timeout(1800000)] public IEnumerator M48Broom_RemembrallChase_3Players() => Tour(3, "Lev2_RemChase", RemChase(), "Lev2_RemChase→Lev2_HogFront_3");
        [UnityTest, Timeout(1800000)] public IEnumerator M48Broom_FlyingKeys_1Player() => Tour(1, "Lev5_FlyKeys", FlyKeys(), "Lev5_FlyKeys→Lev5_Chess");
        [UnityTest, Timeout(1800000)] public IEnumerator M48Broom_FlyingKeys_3Players() => Tour(3, "Lev5_FlyKeys", FlyKeys(), "Lev5_FlyKeys→Lev5_Chess");

        internal static IEnumerator Tour(int players, string map, List<B> beats, string hop, string chunk = "m4_8", Action<GameSession> extra = null)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var t = new ChapterTour { Chunk = chunk, StartMap = map, Beats = beats, OutName = map };
            bool sawBroomHud = false;
            t.OnShot = s =>
            {
                var f = s.Hud?.FrameOf(0);
                if (f != null && f.Items.Any(i => i.Texture != null && (i.Texture.IndexOf("Hoop", StringComparison.OrdinalIgnoreCase) >= 0 || i.Texture.IndexOf("Bar", StringComparison.OrdinalIgnoreCase) >= 0)))
                    sawBroomHud = true;
            };
            t.Check = s =>
            {
                Assert.That(sawBroomHud, "the broom HUD (BroomHud/QuidHud: hoop timer, hoop count or catch bar) drawn at some shot");
                if (hop != null) Assert.That(s.TravelLog.Any(x => x.StartsWith(hop, StringComparison.OrdinalIgnoreCase)), hop + ": " + string.Join(";", s.TravelLog));
                extra?.Invoke(s);
            };
            t.OnBeatEnd = (s, b) =>
            {
                if (players > 1 && string.Equals(s.Options.Map, map, StringComparison.OrdinalIgnoreCase))
                    Assert.That(s.IsSpectating(1) && s.IsSpectating(2), $"{b.Name}: players 2/3 spectate the flight");
            };
            yield return t.Run(players);
        }
    }
}
