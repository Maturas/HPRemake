using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HP.Game.HP1.FrontEnd;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Book-menu side-by-sides (M4.3 unity task 4): the states of the original's front-end captures
    /// (work\ref\hp1\shots\frontend\_shots.txt: splashes, main page and its hovers, the exit question, the options page and
    /// its hovers/combo list, the slot page, story page 1, the loading parchment) reproduced in our book with the same
    /// mouse positions (book coordinates = the captures' 640×480 client coordinates), captured at 640×480 and paired
    /// left (original) | right (ours) into work\tour\frontend_compare\. Evidence only; asserts the pages are reached.
    /// </summary>
    public sealed class FrontEndComparePlayModeTests
    {
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
        static string RefDir => Path.Combine(Root, "work", "ref", "hp1", "shots", "frontend");

        [UnityTest, Timeout(600000)]
        public IEnumerator BookPagesSideBySide()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = HPRemake.Tour.TourRunner.DefaultOutDir("frontend_compare");
            Directory.CreateDirectory(dir);
            string saves = Path.Combine(Path.GetTempPath(), "hpremake_fec_saves_" + Guid.NewGuid().ToString("N"));
            var settings = TempSettings();
            var log = new StringBuilder();
            GameApp app = null;
            try
            {
                app = new GameObject("FE compare app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                app.SaveDirOverride = saves;
                yield return Frames(3);
                void Pair(string name, string reference)
                {
                    string ours = Path.Combine(dir, name + ".png");
                    app.Shot(ours);
                    string r = Path.Combine(RefDir, reference);
                    if (File.Exists(r) && File.Exists(ours)) ChapterTour.SideBySide(File.ReadAllBytes(r), File.ReadAllBytes(ours), Path.Combine(dir, "compare_" + name + ".png"));
                    log.Append(name).Append(" | ").Append(reference).Append(": page=").Append(app.Book.Book?.curPage?.GetType().Name ?? "-").Append('\n');
                }
                IEnumerator MouseAt(float x, float y) { app.Book.Console.SetMouse(x, y); yield return Frames(4); }
                void Click() { app.Book.Console.KeyEvent(IK.LeftMouse, IST.Press); app.Book.Console.KeyEvent(IK.LeftMouse, IST.Release); }

                app.PlayBook(1);
                yield return Frames(5);
                var book = app.Book.Book;
                yield return Until(() => false, 1f);
                Pair("01_splash1", "probe_f00010.png");
                book.fShowSplashTime = -1; yield return Frames(3);
                yield return Until(() => false, 0.5f);
                Pair("02_splash2", "probe_f00370.png");
                book.fShowSplashTime = -1; yield return Frames(3);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));
                var main = (FEMainPage)book.MainPage;
                yield return MouseAt(600, 20);
                yield return Until(() => false, 0.5f);
                Pair("03_main", "probe_f00700.png");
                yield return MouseAt(330, 372);
                Pair("04_main_hover_start", "main_hover_f00753.png");
                yield return MouseAt(335, 437);
                Pair("05_main_hover_exit", "main_hover_f00803.png");
                Click();
                yield return Frames(4);
                Assert.That(main.ConfirmExit, Is.Not.Null, "the exit question");
                Pair("06_exit_question", "main_hover_f00880.png");
                app.Book.Click(main.ConfirmExit.button2);       // No
                yield return Frames(4);
                Assert.That(book.curPage, Is.SameAs(book.MainPage));

                book.ReplaceOptionsPage = false;   // the original's FEOptionsPage (ours opens the remake's settings, owner 2026-11-13)
                yield return MouseAt(335, 393);
                Pair("07_main_hover_options", "options_f00755.png");
                Click();
                yield return Frames(4);
                Assert.That(book.curPage, Is.SameAs(book.OptionsPage));
                yield return MouseAt(335, 393);
                Pair("08_options", "options_f00820.png");
                yield return MouseAt(200, 246);
                Pair("09_options_hover_brightness", "options2_f00830.png");
                yield return MouseAt(390, 95);
                Pair("10_options_hover_forward", "options2_f00860.png");
                yield return MouseAt(225, 95);
                Click();
                yield return Frames(4);
                Pair("11_options_resolution_list", "options2_f00920.png");
                var opts = (FEOptionsPage)book.OptionsPage;
                log.Append("resolution list: ").Append(string.Join(" ", opts.ResolutionCombo.Items.ConvertAll(i => i.Value))).Append('\n');
                opts.ResolutionCombo.CloseUp();
                yield return Frames(2);
                book.ChangePageNamed("MAIN");
                yield return Frames(4);
                if (opts.ConfirmSettings != null && opts.ConfirmSettings.bWindowVisible) { app.Book.Click(opts.ConfirmSettings.button2); yield return Frames(4); }
                log.Append("after options: page=").Append(book.curPage?.GetType().Name).Append('\n');

                app.Book.Click(main.NewGameButton);
                yield return Frames(4);
                Assert.That(book.curPage, Is.SameAs(book.SlotPage));
                yield return MouseAt(330, 372);
                Pair("12_slots", "slots_f00830.png");
                yield return MouseAt(141, 150);
                Pair("13_slots_hover_slot1", "slots_f00846.png");
                Click();
                yield return Frames(4);
                Assert.That(book.curPage, Is.SameAs(book.StoryBookPage));
                yield return Until(() => false, 1.2f);
                Pair("14_story_page1", "newgame_f00870.png");
                settings.Set(s => s.CutSceneSkip = true);
                app.Book.Console.KeyEvent(IK.Escape, IST.Press);
                yield return Until(() => app.LevelInfo.Shown != null || app.Session != null, 10f);
                if (app.LevelInfo.Shown != null)
                {
                    yield return null; // the overlay's canvas is drawn on the frame after it is shown
                    if (app.LevelInfo.Shown != null) Pair("15_levelinfo_tut1", "loadesc_f00903.png");
                }
                yield return Until(() => app.Session != null && app.Session.Sim != null, 60f);
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "compare.txt"), log.ToString());
                if (app != null) { app.EndSession(); UnityEngine.Object.Destroy(app.gameObject); }
                DestroySettings();
                try { if (Directory.Exists(saves)) Directory.Delete(saves, true); } catch (Exception) { }
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
