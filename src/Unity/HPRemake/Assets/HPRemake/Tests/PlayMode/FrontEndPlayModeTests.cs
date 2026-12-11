using System;
using System.Collections;
using System.IO;
using System.Text;
using HP.Game.HP1.FrontEnd;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Front end (M4 chunk 4.6, docs/specs/front-end.md): our launcher → the original HP1 book (splash, main page) → new
    /// game (slot page, story book 3, Lev_Tut1) → Esc (report page) → save (FESavePage) → quit to the book's main page →
    /// Start Game → the saved slot → Resume (load) → Exit → launcher. Screenshots: work\tour\frontend\.
    /// </summary>
    public sealed class FrontEndPlayModeTests
    {
        [UnityTest, Timeout(900000)]
        public IEnumerator LauncherBookNewGameSaveLoad()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = HPRemake.Tour.TourRunner.DefaultOutDir("frontend");
            Directory.CreateDirectory(dir);
            string saves = Path.Combine(Path.GetTempPath(), "hpremake_fe_saves_" + Guid.NewGuid().ToString("N"));
            var settings = TempSettings();
            var log = new StringBuilder();
            GameApp app = null;
            var pad = UnityEngine.InputSystem.Keyboard.current == null ? UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("fePad") : null;
            try
            {
                app = new GameObject("FE test app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                app.SaveDirOverride = saves;
                yield return Frames(3);
                void Shot(string name) { app.Shot(Path.Combine(dir, name + ".png")); log.Append(name).Append(": page=").Append(app.Book.Book?.curPage?.GetType().Name ?? "-").Append(" session=").Append(app.Session != null ? app.Session.Options.Map : "-").Append('\n'); }
                Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
                Assert.That(app.Ui.Root.Q("launcher-tile-hp1pc"), Is.Not.Null);
                Shot("a_launcher");
                app.Ui.PickGame("hp1pc");                         // the HP1 PC tile: data located → the game's mode choice (UI2)
                yield return Frames(2);
                Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage));
                Assert.That(app.Ui.Root.Q<Button>("launcher-single")?.enabledSelf, Is.True);

                app.PlayBook(1);                                  // launcher "Single player"
                yield return Frames(5);
                var book = app.Book.Book;
                Assert.That(app.Book.IsOpen && book.bShowSplash, "the book opens on the splash");
                yield return Until(() => false, 1f);
                Shot("b_splash");
                book.fShowSplashTime = -1; yield return Frames(3);  // the original's debug skip, twice
                book.fShowSplashTime = -1; yield return Frames(3);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));
                yield return Until(() => false, 1f);
                Shot("c_main");

                var main = (FEMainPage)book.MainPage;
                app.Book.Click(main.NewGameButton);
                Assert.That(book.curPage, Is.SameAs(book.SlotPage));
                yield return Frames(5);
                Shot("d_slots");
                var slots = (FESlotPage)book.SlotPage;
                Assert.That(slots.SaveSlots[0].bUsed, Is.False);
                app.Book.Click(slots.SaveSlots[0].button);       // empty slot: new game
                Assert.That(book.curPage, Is.SameAs(book.StoryBookPage));
                yield return Until(() => false, 3f);
                Shot("e_story");
                // K3 (owner 2026-11-13): the story book plays its music and the narration.
                yield return Until(() => false, 2.5f);
                string audio = app.Book.AudioState;
                log.Append("story audio: ").Append(audio).Append('\n');
                Debug.Log("[K3] story audio: " + audio);
                Assert.That(audio, Does.Contain("song=Engine.JS_StoryBook_v2_mx"), "the story book's music");
                Assert.That(audio, Does.Not.Contain("voice=-"), "the narration line");
                settings.Set(s => s.CutSceneSkip = true);        // Not the original: the skip option ends the story book (Esc)
                app.Book.Console.KeyEvent(IK.Escape, IST.Press);
                // HPConsole.DrawLevelInfo: the parchment of Lev_Tut1 is on screen while the level is built.
                yield return Until(() => app.LevelInfo.Shown != null || app.Session != null, 10f);
                Assert.That(app.LevelInfo.Log, Does.Contain("Lev_Tut1"), "the loading parchment of Lev_Tut1");
                if (app.LevelInfo.Shown != null)
                {
                    Assert.That(app.LevelInfo.View.Frame?.Items.Count ?? 0, Is.GreaterThan(6 + 10), "six parchment tiles and the level name/objective glyphs");
                    Shot("e2_levelinfo");
                }
                yield return Until(() => app.Session != null && app.Session.Sim != null, 60f);
                Assert.That(app.LevelInfo.Shown, Is.Null, "the parchment goes once the level runs");
                Assert.That(app.Session, Is.Not.Null, string.Join(" | ", app.Book.Log));
                Assert.That(app.Session.Options.Map, Is.EqualTo("Lev_Tut1").IgnoreCase);
                Assert.That(app.Session.SelectedSlot, Is.EqualTo(0));
                Assert.That(app.BookGame && !app.Book.IsOpen);
                yield return Until(() => app.Session.Sim.Tick > 200, 60f);
                Assert.That(app.Session.Locals.Players.Count, Is.EqualTo(1), "player 1 joined");
                Shot("f_game");

                Assert.That(app.Ui.GameMenu(), "Esc in the game opens the book");
                yield return Frames(2);
                Assert.That(book.curPage, Is.SameAs(book.ReportPage));
                Assert.That(app.Session.Runner.Paused, "a standalone game pauses under the book");
                int pausedAt = app.Session.Sim.Tick;
                yield return Until(() => false, 2.5f);
                Assert.That(app.Session.Sim.Tick, Is.EqualTo(pausedAt));
                Shot("g_report");

                var report = (FEReportPage)book.ReportPage;
                // The wizard-card folio (FEFolioPage): page 1 of 7, arrows to Harry's page, back to the report.
                app.Book.Click(report.FolioButton);
                Assert.That(book.curPage, Is.SameAs(book.FolioPage));
                var folio = (FEFolioPage)book.FolioPage;
                Assert.That(folio.PageNum, Is.EqualTo(0));
                yield return Frames(5);
                Shot("g2_folio");
                for (int i = 0; i < 6; i++) folio.Notify(folio.ForwardButton, UWindowBase.DE_Click); // direct: six clicks in one frame would be double clicks
                Assert.That(folio.PageNum, Is.EqualTo(6));
                Assert.That(book.curBackground, Is.EqualTo(book.FolioHarryBackground), "page 7: Harry's card");
                yield return Frames(5);
                Shot("g3_folio_harry");
                book.ChangePageNamed("REPORT");
                yield return Frames(2);
                app.Book.Click(report.SaveGameButton);
                Assert.That(book.curPage, Is.SameAs(book.SavePage));
                app.Book.Click(((FESavePage)book.SavePage).SaveFileDetails[1].SelectBtn);
                Assert.That(app.Saves.Read(1, true), Is.Not.Null, "slot 2 written");
                Assert.That(slots.nSelectedSlot, Is.EqualTo(1));
                yield return Frames(5);
                Shot("h_saved");
                app.Book.Console.KeyEvent(IK.Escape, IST.Press);  // Esc in a game closes the book
                yield return Frames(2);
                Assert.That(!app.Book.IsOpen && !app.Session.Runner.Paused);

                Assert.That(app.Ui.GameMenu());
                yield return Frames(2);
                app.Book.Click(report.QuitButton);
                Assert.That(report.ConfirmQuit, Is.Not.Null);
                yield return Frames(3);
                Shot("i_quit_question");
                app.Book.Click(report.ConfirmQuit.button1);
                yield return Frames(3);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));
                Assert.That(app.Session, Is.Null, "the game ended on the main page");

                app.Book.Click(main.NewGameButton);
                Assert.That(slots.SaveSlots[1].bUsed);
                yield return Frames(3);
                app.Book.Click(slots.SaveSlots[1].button);
                Assert.That(slots.ResumeButton.bWindowVisible);
                yield return Frames(3);
                Shot("j_slot_used");
                app.Book.Click(slots.ResumeButton);
                yield return Until(() => app.Session != null && app.Session.Sim != null && app.Session.Message.StartsWith("Loaded"), 60f);
                Assert.That(app.Session.Message, Does.StartWith("Loaded slot 2"), string.Join(" | ", app.Book.Log));
                Assert.That(app.Session.SelectedSlot, Is.EqualTo(1));
                yield return Frames(10);
                Shot("k_loaded");

                Assert.That(app.Ui.GameMenu());
                yield return Frames(2);
                app.Book.Click(report.LauncherButton);           // Not the original: back to our launcher
                yield return Frames(3);
                Assert.That(app.Session, Is.Null);
                Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
                log.Append("book log: ").Append(string.Join(" | ", app.Book.Log)).Append('\n');
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "frontend.txt"), log.ToString());
                if (app != null) { app.EndSession(); UnityEngine.Object.Destroy(app.gameObject); }
                if (pad != null && pad.added) UnityEngine.InputSystem.InputSystem.RemoveDevice(pad);
                DestroySettings();
                try { if (Directory.Exists(saves)) Directory.Delete(saves, true); } catch (Exception) { }
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }

        /// <summary>
        /// K3 (owner 2026-11-13: "HP1, New Game, the intro before the very first level" has no music and no narration).
        /// The real path after a game: our level select → Lev_Tut1 → back to the launcher → HP1 start page → "Enter main
        /// menu" (submit, as Enter) → New Game → empty slot → story book 3. The book's music and the narration play AND an
        /// enabled AudioListener outside any session exists (a session disabled the menu listener and nothing re-enabled
        /// it: the AudioSources played into no listener). Test runs are muted (AudioListener.volume 0), so the listener
        /// is what decides audibility here.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator NewGameStoryBookIsAudibleAfterAGame()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string saves = Path.Combine(Path.GetTempPath(), "hpremake_fe_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings();
            GameApp app = null;
            try
            {
                app = new GameObject("K3 test app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                app.SaveDirOverride = saves;
                yield return Frames(3);
                Assert.That(app.MenuListenerActive, "the launcher has a listener");
                app.Ui.PlayChosenLevel("Lev_Tut1", 1);
                yield return Until(() => app.Session != null && app.Session.Sim != null && app.Session.Sim.Tick > 60, 60f);
                Assert.That(app.MenuListenerActive, Is.False, "in a game player 1's view listens");
                app.Ui.LeaveSession();
                yield return Frames(3);
                Assert.That(app.Session, Is.Null);
                Assert.That(app.MenuListenerActive, "back at the launcher the menu listener is on again");

                app.Ui.ShowLauncherScreen("start:hp1pc:1");
                yield return Frames(3);
                var mm = app.Ui.Root.Q<VisualElement>("launcher-mainmenu");
                Assert.That(mm, Is.Not.Null);
                using (var e = NavigationSubmitEvent.GetPooled()) { e.target = mm; mm.SendEvent(e); }
                yield return Until(() => app.Book.IsOpen, 10f);
                var book = app.Book.Book;
                book.fShowSplashTime = -1; yield return Frames(3);
                book.fShowSplashTime = -1; yield return Frames(3);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));
                app.Book.Click(((FEMainPage)book.MainPage).NewGameButton);
                app.Book.Click(((FESlotPage)book.SlotPage).SaveSlots[0].button);
                Assert.That(book.curPage, Is.SameAs(book.StoryBookPage));
                yield return Until(() => false, 4f);
                string audio = app.Book.AudioState;
                Debug.Log("[K3] after a game: " + audio + " " + NewGameAudioProbe.ListenerState());
                Assert.That(audio, Does.Contain("song=Engine.JS_StoryBook_v2_mx"), "the story book's music");
                Assert.That(audio, Does.Contain("playing=True"));
                Assert.That(audio, Does.Contain("voice=AllDialog.StoryBook1"), "the narration line");
                Assert.That(app.MenuListenerActive, "an enabled listener hears the book");
                int enabled = 0;
                foreach (var l in UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) if (l.isActiveAndEnabled) enabled++;
                Assert.That(enabled, Is.EqualTo(1), "exactly one active listener");
            }
            finally
            {
                if (app != null) { app.EndSession(); UnityEngine.Object.Destroy(app.gameObject); }
                DestroySettings();
                try { if (Directory.Exists(saves)) Directory.Delete(saves, true); } catch (Exception) { }
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
