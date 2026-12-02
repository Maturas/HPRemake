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
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.10: the book's Quidditch page (HPMenu.FEQuidMatchPage, Ported/HPMenu/FEQuidMatchPage.cs) drawn over the league
    /// (HP.Game.HP1.Quidditch.QuidLeague.Default, the object the simulation's referee finishes): main page → Quidditch →
    /// START (locked, then unlocked buttons) → league → INSTRUCTIONS → MATCHUP (round 1: Gryffindor–Slytherin,
    /// Ravenclaw–Hufflepuff) → a finished match (FinishGame 210:70, as Quid_SlythA's recording; the host's
    /// BookHost.ShowLeaguePage) → RESULTS with the standings → MATCHUP round 2. Frames in work\tour\m4_10\league\.
    /// There is no original capture of this page (the trace agent recorded only the OpenBook call).
    /// </summary>
    public sealed class M410LeaguePagePlayModeTests
    {
        [UnityTest, Timeout(600000)]
        public IEnumerator LeaguePage_StartMatchupResults()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_10"), "league");
            Directory.CreateDirectory(dir);
            string saves = Path.Combine(Path.GetTempPath(), "hpremake_league_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings();
            var league = QuidLeague.Default;
            int unlockedBefore = league.Unlocked;
            var saveConfig = league.SaveConfig;
            var log = new StringBuilder();
            GameApp app = null;
            try
            {
                app = new GameObject("League page app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                app.SaveDirOverride = saves;
                yield return Frames(3);
                league.SaveConfig = null; // no PlayerPrefs writes from the test
                league.Unlocked = 0;
                league.NewMatch();
                void Shot(string name)
                {
                    app.Shot(Path.Combine(dir, name + ".png"));
                    var page = app.Book.Book?.curPage as FEQuidMatchPage;
                    log.Append(name).Append(": page=").Append(app.Book.Book?.curPage?.GetType().Name ?? "-")
                       .Append(" screen=").Append(league.CurScreen).Append(" title='").Append(page?.PageTitle?.Text).Append("'\n");
                }
                app.PlayBook(1);
                yield return Frames(5);
                var book = app.Book.Book;
                book.fShowSplashTime = -1; yield return Frames(3);
                book.fShowSplashTime = -1; yield return Frames(3);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));
                app.Book.Click(((FEMainPage)book.MainPage).QuidButton);
                yield return Frames(4);
                var qp = book.curPage as FEQuidMatchPage;
                Assert.That(qp, Is.Not.Null, "main page → Quidditch → FEQuidMatchPage");
                Assert.That(league.CurScreen, Is.EqualTo(QuidLeague.Screen.Start));
                Shot("01_start_locked");
                yield return Until(() => false, 0.8f); // UWindow: a second click on a button within the double-click time is a DoubleClick
                app.Book.Click(qp.StartMatchButton);
                yield return Frames(2);
                Assert.That(league.CurScreen, Is.EqualTo(QuidLeague.Screen.Start), "locked: the league button does nothing");

                league.Unlocked = 2;
                book.ChangePageNamed("MAIN"); yield return Frames(2);
                book.ChangePageNamed("QUIDMATCH"); yield return Frames(4);
                Shot("02_start_unlocked");
                {
                    var bt = qp.StartMatchButton;
                    bt.WindowToGlobal(bt.WinWidth / 2, bt.WinHeight / 2, out float gx, out float gy);
                    var under = app.Book.Console.Root.FindWindowUnder(gx, gy);
                    log.Append($"league button at {bt.WinLeft},{bt.WinTop} {bt.WinWidth}x{bt.WinHeight} visible {bt.bWindowVisible} centre {gx},{gy} under {under?.GetType().Name}\n");
                }
                yield return Until(() => false, 0.8f); // UWindow: a second click on a button within the double-click time is a DoubleClick
                app.Book.Click(qp.StartMatchButton);
                yield return Frames(4);
                log.Append($"after click: mousewindow {(app.Book.Console.Root.MouseWindow == qp.StartMatchButton ? "league button" : app.Book.Console.Root.MouseWindow?.GetType().Name)} same league {ReferenceEquals(qp.League, league)} unlocked {league.Unlocked} screen {league.CurScreen} modal {app.Book.Console.Root.ModalWindow?.GetType().Name}\n");
                Assert.That(league.CurScreen, Is.EqualTo(QuidLeague.Screen.Instructions));
                Shot("03_instructions");
                yield return Until(() => false, 0.8f); // UWindow: a second click on a button within the double-click time is a DoubleClick
                app.Book.Click(qp.ForwardButton);
                yield return Frames(4);
                Assert.That(league.CurScreen, Is.EqualTo(QuidLeague.Screen.Matchup));
                Shot("04_matchup_round1");

                // The match itself is played elsewhere (M410Quidditch_LeagueMatch): here the referee's end of the match.
                book.CloseBook();
                yield return Frames(2);
                league.FinishGame(210, 70);
                Assert.That(app.Book.ShowLeaguePage(), "the host opens the book on the league page");
                yield return Frames(4);
                Assert.That(book.curPage, Is.SameAs(qp));
                Assert.That(league.CurScreen, Is.EqualTo(QuidLeague.Screen.Results));
                Assert.That(league.Teams[0].nWins, Is.EqualTo(1));
                Shot("05_results_round1");
                yield return Until(() => false, 0.8f); // UWindow: a second click on a button within the double-click time is a DoubleClick
                app.Book.Click(qp.ForwardButton);
                yield return Frames(4);
                Assert.That(league.CurScreen, Is.EqualTo(QuidLeague.Screen.Matchup));
                Assert.That(league.CurGame, Is.EqualTo(1));
                Shot("06_matchup_round2");
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "league.txt"), log.ToString());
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
