using System;
using System.Collections;
using System.IO;
using System.Linq;
using HP.Game.HP1.FrontEnd;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Front end in the game (docs/specs/front-end.md §1, M4.2 unity): story-book interludes (HarryPotter.TriggerGotoStoryBook
    /// → FEBook.DoStoryBookInterlude; the skipped broom level's book before the next level) and the loading parchment
    /// (HPConsole.DrawLevelInfo) between levels. Screenshots: work\tour\frontend\.
    /// </summary>
    public sealed class FrontEndInterludePlayModeTests
    {
        [UnityTest, Timeout(600000)]
        public IEnumerator Interludes_BookPausesGame_ThenParchmentBeforeNextLevel()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = HPRemake.Tour.TourRunner.DefaultOutDir("frontend");
            Directory.CreateDirectory(dir);
            var settings = TempSettings();
            GameApp app = null;
            var pad = InputSystem.AddDevice<Gamepad>("interludePad");
            try
            {
                app = new GameObject("Interlude test app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                app.SaveDirOverride = Path.Combine(Path.GetTempPath(), "hpremake_il_" + Guid.NewGuid().ToString("N"));
                yield return Frames(3);
                app.StartSession(new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, JoinGamepads = new[] { pad } });
                app.Ui.CloseMenu();                                  // the launcher page opened with the app
                var s = app.Session;
                Assert.That(s?.HPSim, Is.Not.Null, s?.Message);
                yield return Frames(3);
                Assert.That(s.StoryInterlude, Is.Not.Null, "GameApp wires the book");
                Assert.That(s.LevelInfoScreen, "GameApp turns the parchment on");
                s.Runner.AutoRun = false;
                for (int i = 0; i < 10; i++) s.Runner.StepOnce();

                // 1. An in-level interlude (TriggerGotoStoryBook: story 2, event "ChangeLevel"-like done event).
                s.HPSim.RequestStoryBookForTest(2, "InterludeTestDone");
                s.Runner.StepOnce();
                Assert.That(app.Book.IsOpen, "the story page opens over the game: " + string.Join(" | ", app.Book.Log));
                Assert.That(app.Book.Book.curPage, Is.SameAs(app.Book.Book.StoryBookPage));
                Assert.That(s.Runner.Paused, "a standalone game pauses under the book");
                yield return Until(() => false, 2f);
                app.Shot(Path.Combine(dir, "l_interlude.png"));
                settings.Set(x => x.CutSceneSkip = true);   // Not the original: with the skip option Esc ends the book
                app.Book.Console.KeyEvent(IK.Escape, IST.Press);
                yield return Frames(2);
                Assert.That(!app.Book.IsOpen, "the book closes at the end of the story");
                Assert.That(app.Book.Log, Does.Contain("interlude done"));
                Assert.That(!s.Runner.Paused, "the game runs again");
                Assert.That(s.StoryBookLog.First(), Does.StartWith("2:InterludeTestDone"));

                // 2. A level change into a skipped broom level (Lev_Tut2): its story book 2, then Lev_Tut3's parchment.
                // The skip is the option PlayBroomFlights = false since M4.10 (default on): set for this world.
                HP.Game.HP1.Hp1LevelFlow.Of(s.HPSim.World).PlayBroomFlights = false;
                s.HPSim.RequestTravelForTest("Lev_Tut2");
                s.Runner.StepOnce();
                yield return Frames(2);
                Assert.That(app.Book.IsOpen && app.Book.InterludeOpen, "Lev_Tut2's story book before Lev_Tut3: " + string.Join(";", s.StoryBookLog));
                Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut1b"), "the level waits for the book");
                yield return Frames(30);
                Assert.That(s.Runner.Paused && s.Options.Map == "Lev_Tut1b", "still waiting");
                app.Book.Console.KeyEvent(IK.Escape, IST.Press);
                yield return Until(() => s.LevelInfoTravel != null || s.Options.Map != "Lev_Tut1b", 5f);
                Assert.That(s.LevelInfoTravel, Is.EqualTo("Lev_Tut3").IgnoreCase, "the parchment of the level that loads");
                yield return null;
                Assert.That(app.LevelInfo.Shown, Is.EqualTo("Lev_Tut3").IgnoreCase);
                Assert.That(app.LevelInfo.View.Frame?.Items.Count ?? 0, Is.GreaterThan(16), "tiles + name/objective glyphs");
                app.Shot(Path.Combine(dir, "m_levelinfo_tut3.png"));
                yield return Until(() => s.Options.Map != "Lev_Tut1b", 30f);
                Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3").IgnoreCase, string.Join(";", s.TravelLog));
                yield return Frames(2);
                Assert.That(app.LevelInfo.Shown, Is.Null);
                Assert.That(s.StoryBookLog.Any(l => l.StartsWith("2:skipped-level")), string.Join(";", s.StoryBookLog));
            }
            finally
            {
                if (app != null) { app.EndSession(); UnityEngine.Object.Destroy(app.gameObject); } // the session is not a child of the app
                if (pad != null && pad.added) InputSystem.RemoveDevice(pad);
                DestroySettings();
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
