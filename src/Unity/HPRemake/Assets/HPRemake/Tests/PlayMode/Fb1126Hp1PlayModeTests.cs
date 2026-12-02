using System;
using System.Collections;
using System.IO;
using System.Text;
using HP.Game.HP1.FrontEnd;
using HP.Game.HP1.Quidditch;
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
    /// FB1126 A1 (agent hp3fb, HP1): Esc during broomstick practice (FEQuidMatchPage → Lev_Tut2, bPlayingQuidditch) shows
    /// the original's quit question (FEBook.EscFromConsole: LaunchUWindow + doHPMessageBox) over the paused game — drawn
    /// by WindowConsole's state UWindow with the book closed; before, the game paused and nothing was shown. "No" closes it
    /// and the game runs again. Muted batch run; frames and log in work\logs\unity\hp3_unity\fb1126\a1\.
    /// </summary>
    public sealed class Fb1126Hp1PlayModeTests
    {
        [UnityTest, Timeout(900000)]
        public IEnumerator A1_BroomPracticeEscShowsTheQuitQuestion()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string dir = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "fb1126", "a1");
            Directory.CreateDirectory(dir);
            string saves = Path.Combine(Path.GetTempPath(), "hpremake_fb1126_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings();
            var league = QuidLeague.Default;
            int unlockedBefore = league.Unlocked;
            var saveConfig = league.SaveConfig;
            var log = new StringBuilder();
            GameApp app = null;
            try
            {
                app = new GameObject("FB1126 A1 app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                app.SaveDirOverride = saves;
                yield return Frames(3);
                league.SaveConfig = null;
                league.Unlocked = 1;
                app.PlayBook(1);
                yield return Frames(5);
                var book = app.Book.Book;
                book.fShowSplashTime = -1; yield return Frames(3);
                book.fShowSplashTime = -1; yield return Frames(3);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));
                app.Book.Click(((FEMainPage)book.MainPage).QuidButton);
                yield return Frames(4);
                var qp = book.curPage as FEQuidMatchPage;
                Assert.That(qp, Is.Not.Null, "main page → Quidditch");
                yield return Until(() => false, 0.8f);   // UWindow double-click time
                app.Book.Click(qp.StartPracticeButton);
                // broom practice: Lev_Tut2 loads and runs
                yield return Until(() => app.Session != null && app.Session.Sim != null && !app.Book.IsOpen && app.Session.Sim.Tick > 120, 120f);
                Assert.That(app.Session, Is.Not.Null, "no session");
                log.AppendLine($"practice: map {app.Session.Options.Map}, tick {app.Session.Sim.Tick}, playing quidditch {book.bPlayingQuidditch}, book open {app.Book.IsOpen}");
                Assert.That(book.bPlayingQuidditch, Is.True);
                int tickBefore = app.Session.Sim.Tick;
                // Esc in the game (GameUi → GameApp.GameMenu → BookHost.EscFromGame → HPConsole.KeyEvent → FEBook.EscFromConsole)
                Assert.That(app.Ui.GameMenu(), Is.True, "Esc handled by the book");
                yield return Frames(10);
                var console = app.Book.Console;
                var modal = console.Root.ModalWindow as HPMessageBox;
                bool overlay = app.Book.Overlay.resolvedStyle.display == DisplayStyle.Flex;
                bool paused = app.Session.Runner.Paused;
                int tickPaused = app.Session.Sim.Tick;
                yield return Frames(30);
                log.AppendLine($"after Esc: UWindow {console.InUWindowState}, book open {app.Book.IsOpen}, modal {modal?.GetType().Name}, overlay shown {overlay}, paused {paused}, ticks while paused {app.Session.Sim.Tick - tickPaused}");
                app.Shot(Path.Combine(dir, "a1_esc_quit_question.png"));
                Assert.That(console.InUWindowState, Is.True);
                Assert.That(modal, Is.Not.Null, "the quit question");
                Assert.That(overlay, Is.True, "the quit question is drawn");
                Assert.That(paused, Is.True);
                Assert.That(app.Session.Sim.Tick, Is.EqualTo(tickPaused), "the game is paused");
                // "No": the game goes on.
                yield return Until(() => false, 0.8f);
                app.Book.Click(modal.button2);
                yield return Frames(10);
                bool overlayAfter = app.Book.Overlay.resolvedStyle.display == DisplayStyle.Flex;
                int t0 = app.Session.Sim.Tick;
                yield return Frames(30);
                log.AppendLine($"after No: UWindow {console.InUWindowState}, overlay shown {overlayAfter}, paused {app.Session.Runner.Paused}, ticks {app.Session.Sim.Tick - t0}");
                Assert.That(console.InUWindowState, Is.False);
                Assert.That(overlayAfter, Is.False);
                Assert.That(app.Session.Sim.Tick, Is.GreaterThan(t0), "the game runs again");
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "a1.txt"), log.ToString());
                Debug.Log("[FB1126 A1]\n" + log);
                league.Unlocked = unlockedBefore;
                league.NewMatch();
                league.SetCurScreen(QuidLeague.Screen.Start);
                league.SaveConfig = saveConfig;
                if (app != null) { app.EndSession(); UnityEngine.Object.Destroy(app.gameObject); }
                DestroySettings();
                try { if (Directory.Exists(saves)) Directory.Delete(saves, true); } catch (Exception) { }
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
