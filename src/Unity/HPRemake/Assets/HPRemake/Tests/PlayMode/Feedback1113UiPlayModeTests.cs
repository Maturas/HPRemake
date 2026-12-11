using System;
using System.Collections;
using System.IO;
using HP.Game.HP1.FrontEnd;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback on build hp1_2026-11-13 (ui items, work\BRIEF_FEEDBACK_1113.md): Esc menus close again with Esc
    /// (1), the book's Options open our settings (2), three-player split layouts (3), the cheats page (7), the launcher
    /// flow game → mode → level select / original main menu (8). Real keyboard events through the Input System where
    /// the feedback is about keys. Screenshots: &lt;repo&gt;\work\logs\unity\fb1113_ui\.
    /// </summary>
    public sealed class Feedback1113UiPlayModeTests
    {
        static string OutDir()
        {
            string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
            string dir = Path.Combine(work, "logs", "unity", "fb1113_ui");
            Directory.CreateDirectory(dir);
            return dir;
        }

        InputSettings.BackgroundBehavior _bg;
        InputSettings.EditorInputBehaviorInPlayMode _ed;
        Keyboard _kb;
        GameApp _app;
        string _saves;

        [SetUp]
        public void SetUp()
        {
            _bg = InputSystem.settings.backgroundBehavior;
            _ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            // Batch mode has no focused window: keyboard events go through as a focused game would get them.
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _kb = InputSystem.AddDevice<Keyboard>("fb1113kb");
            _kb.MakeCurrent();
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_fb1113_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            if (_kb != null && _kb.added) InputSystem.RemoveDevice(_kb);
            InputSystem.settings.backgroundBehavior = _bg;
            InputSystem.settings.editorInputBehaviorInPlayMode = _ed;
            DestroySettings();
            try { if (Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
            GameContentSource.Shared?.ClearUnityObjects();
        }

        IEnumerator Press(Key k)
        {
            InputSystem.QueueStateEvent(_kb, new KeyboardState(k));
            yield return Frames(2);
            InputSystem.QueueStateEvent(_kb, new KeyboardState());
            yield return Frames(3);
        }

        IEnumerator NewApp()
        {
            TempSettings();
            _app = new GameObject("FB1113 test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);
        }

        /// <summary>
        /// Item 1: a level started from our level select (the owner's path: 3 players), Esc opens the book's report page,
        /// Esc again returns to the game — repeatedly — and the game keeps running.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Esc_OpensAndClosesTheInGameMenu([Values(1, 3)] int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            _app.StartChosenLevel("Lev_Tut1", players);
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 150, 90f);
            Assert.That(_app.Session?.Sim, Is.Not.Null, "level runs");
            var session = _app.Session;
            for (int round = 0; round < 3; round++)
            {
                yield return Press(Key.Escape);
                Assert.That(_app.Book.IsOpen && _app.Book.Book.curPage == _app.Book.Book.ReportPage, $"round {round}: Esc opens the report page");
                Assert.That(session.Runner.Paused, "the game pauses under the book");
                if (round == 0 && players == 3) _app.Shot(Path.Combine(OutDir(), "item1_report_page.png"));
                yield return Press(Key.Escape);
                Assert.That(_app.Session, Is.SameAs(session), $"round {round}: the game goes on");
                Assert.That(!_app.Book.IsOpen && !_app.Ui.MenuVisible, $"round {round}: Esc closes the menu (page {_app.Book.Book.curPage?.GetType().Name})");
                Assert.That(!session.Runner.Paused && !session.MenuOpen);
                int t = session.Sim.Tick;
                yield return Frames(10);
                Assert.That(session.Sim.Tick, Is.GreaterThan(t), "ticking again");
            }
            _app.Shot(Path.Combine(OutDir(), $"item1_back_in_game_{players}p.png"));
        }

        /// <summary>
        /// Item 2: the book's Options (report page in the game, main page without one) open our settings over the book;
        /// Esc closes them and the book stays on its page; Esc again returns to the game.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator BookOptions_OpenOurSettings()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            _app.StartChosenLevel("Lev_Tut1", 1);
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 120, 90f);
            var session = _app.Session;
            yield return Press(Key.Escape);
            var book = _app.Book.Book;
            Assert.That(book.curPage, Is.SameAs(book.ReportPage));
            var report = (FEReportPage)book.ReportPage;
            _app.Book.Click(report.OptionsButton);
            yield return Frames(3);
            Assert.That(_app.Ui.MenuVisible && _app.Ui.CurrentPage.StartsWith("Settings"), $"our settings open ({_app.Ui.CurrentPage})");
            Assert.That(book.curPage, Is.SameAs(book.ReportPage), "the book stays on the report page");
            Assert.That(_app.Ui.CurrentPage, Is.EqualTo(GameUi.GameSettingsPage("hp1pc")), "U2: the book opens HP1's own section");
            Assert.That(_app.Ui.Rows.ContainsKey("HP2 character models"));
            _app.Shot(Path.Combine(OutDir(), "item2_settings_over_report.png"));
            yield return Press(Key.Escape);
            Assert.That(!_app.Ui.MenuVisible, "Esc closes our settings");
            Assert.That(_app.Book.IsOpen && book.curPage == book.ReportPage, "the same Esc does not reach the book");
            yield return Press(Key.Escape);
            Assert.That(!_app.Book.IsOpen && _app.Session == session && !session.Runner.Paused, "back in the game");

            // Without a game: the main page's Options.
            _app.QuitFromBook();
            yield return Frames(2);
            _app.PlayBook(1);
            yield return Frames(3);
            book = _app.Book.Book;
            book.ChangePageNamed("MAIN");
            yield return Frames(3);
            _app.Book.Click(((FEMainPage)book.MainPage).OptionsButton);
            yield return Frames(3);
            Assert.That(_app.Ui.MenuVisible && _app.Ui.CurrentPage.StartsWith("Settings") && book.curPage == book.MainPage, "main page Options → our settings");
            _app.Shot(Path.Combine(OutDir(), "item2_settings_over_main.png"));
            yield return Press(Key.Escape);
            Assert.That(!_app.Ui.MenuVisible && book.curPage == book.MainPage && ((FEMainPage)book.MainPage).ConfirmExit == null,
                        "Esc closes our settings without the book's exit question");
        }

        /// <summary>Item 3: the four three-player layouts (views at their rects, the grid's empty cell black). Shots of each.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator ThreePlayerSplitLayouts()
        {
            yield return NewApp();
            bool level = GameContentSource.Shared != null;
            if (level) _app.StartChosenLevel("Lev_Tut1", 3);
            else _app.StartSession(new SessionOptions { LoadLevel = false, MaxLocalPlayers = 3, ReservedLocalPlayers = 3, AutoJoinKeyboard = true, JoinGamepads = new Gamepad[0] });
            yield return Until(() => _app.Session != null && _app.Session.Locals.Players.Count == 3 && (!level || (_app.Session.Sim != null && _app.Session.Sim.Tick > 120)), 90f);
            Assert.That(_app.Session.Locals.Players.Count, Is.EqualTo(3), "three local players");
            // Lev_Tut1 opens with a cut scene, which shows player 1's view alone (fb1113b): the layouts are checked without that rule.
            _app.Session.SingleViewInCutScenes = false;
            var settings = SettingsService.Instance;
            foreach (SplitLayout3 l in Enum.GetValues(typeof(SplitLayout3)))
            {
                settings.Set(s => s.SplitLayout3 = l);
                yield return Frames(3);
                var want = SplitscreenLayout.Rects(3, settings.Current.SplitLayout, l);
                for (int i = 0; i < 3; i++) Assert.That(_app.Session.Locals.Players[i].View.ViewportRect, Is.EqualTo(want[i]), $"{l}: player {i + 1}");
                int empty = _app.Ui.Root.Query("split-empty").ToList().Count;
                Assert.That(empty, Is.EqualTo(l == SplitLayout3.Grid ? 1 : 0), $"{l}: empty cells");
                if (level) _app.Shot(Path.Combine(OutDir(), $"item3_split3_{l}.png"));
            }
            _app.Ui.ShowSettings(_app.Ui.CloseMenu);
            yield return Frames(2);
            var row = _app.Ui.Rows["Three-player split"];
            Assert.That(row, Is.Not.Null);
            if (level) _app.Shot(Path.Combine(OutDir(), "item3_settings_row.png"));
        }

        /// <summary>Item 7: the cheats page — heal, beans, house points, a wizard card, restart, next level.</summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator CheatsPage()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            _app.StartChosenLevel("Lev_Tut1", 1);
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 200, 90f);
            var s = _app.Session;
            var hp = s.HPSim;
            int I(string f) => Convert.ToInt32(hp.PawnField(0, f));
            float Fl(string f) => Convert.ToSingle(hp.PawnField(0, f));
            // Reached from the in-game book: Esc → report → Options (our settings) → Cheats.
            yield return Press(Key.Escape);
            _app.Book.Click(((FEReportPage)_app.Book.Book.ReportPage).OptionsButton);
            yield return Frames(3);
            Assert.That(_app.Ui.Root.Q("settings-cheats"), Is.Not.Null, "Cheats button on our settings in a level");
            _app.Ui.ShowCheats(() => _app.Ui.ShowSettings(_app.Ui.CloseMenu));
            yield return Frames(3);
            Assert.That(_app.Ui.CurrentPage, Is.EqualTo(GameUi.CheatsPage));
            foreach (var n in new[] { "cheat-heal", "cheat-beans", "cheat-points", "cheat-card", "cheat-next", "cheat-restart" })
                Assert.That(_app.Ui.Root.Q(n), Is.Not.Null, n);
            _app.Shot(Path.Combine(OutDir(), "item7_cheats_page.png"));

            hp.DebugExec("set baseHarry lifePotions 7");
            Assert.That(Fl("lifePotions"), Is.EqualTo(7f));
            Assert.That(s.CheatHeal(), Does.StartWith("Health"));
            Assert.That(Fl("lifePotions"), Is.EqualTo(Fl("MaxLifePotions")), "healed");
            int beans = I("numBeans"), points = I("numHousePointsHarry");
            s.CheatBeans(50);
            s.CheatHousePoints(50);
            Assert.That(I("numBeans"), Is.EqualTo(beans + 50));
            Assert.That(I("numHousePointsHarry"), Is.EqualTo(points + 50));
            Assert.That(I("numHousePointsGryffindor"), Is.EqualTo(points + 50), "Gryffindor follows Harry (AddHousePoints)");

            // Back in the game: a wizard card in front of Harry.
            int cardsBefore = 0;
            foreach (var a in hp.World.Actors) if (a is HP.Game.HP1.HProps.WizzardCardIcon && !a.bDeleteMe) cardsBefore++;
            string card = s.CheatWizardCard();
            _app.Ui.CloseMenu();
            _app.Ui.ResumeGame?.Invoke();
            Assert.That(card, Does.StartWith("Wizard card spawned"), card);
            int cardsAfter = 0;
            foreach (var a in hp.World.Actors) if (a is HP.Game.HP1.HProps.WizzardCardIcon && !a.bDeleteMe) cardsAfter++;
            Assert.That(cardsAfter, Is.EqualTo(cardsBefore + 1));
            yield return Until(() => false, 1.5f);
            Assert.That(!_app.Book.IsOpen && !s.Runner.Paused, "the game runs again");
            _app.Shot(Path.Combine(OutDir(), "item7_card_spawned.png"));

            // Restart: the level-start state (beans and points of the level start).
            Assert.That(s.CheatRestartLevel(), Does.StartWith("Restarted"));
            yield return Frames(5);
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut1").IgnoreCase);
            Assert.That(I("numBeans"), Is.EqualTo(beans), "beans as at the level start");
            Assert.That(I("numHousePointsHarry"), Is.EqualTo(points));

            // Next level (play order; broom levels skipped as by the game's own level changes).
            string next = s.NextLevelMap();
            Assert.That(next, Is.Not.Null);
            Assert.That(s.CheatNextLevel(), Does.StartWith("Travelled"));
            yield return Until(() => s.Sim != null && s.Sim.Tick > 60, 90f);
            Assert.That(s.Options.Map, Is.Not.EqualTo("Lev_Tut1").IgnoreCase);
            Assert.That(s.TravelLog, Has.Some.StartsWith("Lev_Tut1→"));
            _app.Shot(Path.Combine(OutDir(), "item7_next_level.png"));
        }

        static void Submit(VisualElement b)
        {
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }

        /// <summary>
        /// Item 8: the launcher flow — game → play mode (single / local co-op / online) → start: our level select or the
        /// original main menu (the HP1 book). Buttons are pressed as the keyboard's Enter would (submit).
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator LauncherFlow_Game_Mode_Start()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            var ui = _app.Ui;
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
            Submit(ui.Root.Q("launcher-tile-hp1pc"));
            yield return Frames(2);
            // UI2: the tile opens the game's mode choice (only the modes, Game settings, Back).
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage), "game → its mode choice");
            foreach (var n in new[] { "launcher-single", "launcher-coop", "launcher-online" }) Assert.That(ui.Root.Q(n), Is.Not.Null, n);
            Assert.That(ui.Root.Q("launcher-levelselect"), Is.Null, "UI2: Select level comes after the mode");
            _app.Shot(Path.Combine(OutDir(), "item8_a_modes.png"));

            Submit(ui.Root.Q("launcher-coop"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), "mode → start");
            Assert.That(ui.LauncherStartPlayers, Is.EqualTo(2));
            ui.Rows["Players"].Step(1);
            yield return Frames(2);
            Assert.That(ui.LauncherStartPlayers, Is.EqualTo(3));
            Assert.That(ui.Root.Q("launcher-levelselect"), Is.Not.Null);
            Assert.That(ui.Root.Q("launcher-mainmenu"), Is.Not.Null);
            _app.Shot(Path.Combine(OutDir(), "item8_b_start_coop3.png"));
            ui.Back();
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage), "UI2: Back from a mode's screen: the mode choice");
            ui.Back();
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "Back from the mode choice: the grid");
            Submit(ui.Root.Q("launcher-tile-hp1pc"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage));
            Assert.That((ui.Root.focusController?.focusedElement as VisualElement)?.name, Is.EqualTo("launcher-coop"), "UI2: the mode choice focuses the last mode");

            Submit(ui.Root.Q("launcher-single"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage == GameUi.LauncherStartPage && ui.LauncherStartPlayers == 1);
            Assert.That(ui.Root.Q("launcher-coop-count"), Is.Null, "single player: no player count");
            _app.Shot(Path.Combine(OutDir(), "item8_c_start_single.png"));
            Submit(ui.Root.Q("launcher-levelselect"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LevelOverlayPage), "start → our level select");
            Assert.That(ui.OverlayPlayers, Is.EqualTo(1));
            Assert.That(ui.Root.Q("overlay-players-fixed"), Is.Not.Null);
            _app.Shot(Path.Combine(OutDir(), "item8_d_level_select.png"));
            ui.Back();
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), "level select Back: the start screen");

            Submit(ui.Root.Q("launcher-mainmenu"));
            yield return Frames(5);
            Assert.That(_app.Book.IsOpen && !ui.MenuVisible, "start → the original main menu (HP1 book)");
            Assert.That(_app.Book.LocalPlayers, Is.EqualTo(1));
            yield return Until(() => false, 1f);
            _app.Shot(Path.Combine(OutDir(), "item8_e_main_menu_book.png"));
        }

        /// <summary>Item 1: our own pause page (a session without the book) closes with Esc and does not reopen.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator Esc_ClosesOurPausePage()
        {
            yield return NewApp();
            _app.StartSession(new SessionOptions { LoadLevel = false, AutoJoinKeyboard = true, JoinGamepads = new Gamepad[0] });
            yield return Until(() => _app.Session != null && _app.Session.Locals.Players.Count > 0, 10f);
            for (int round = 0; round < 3; round++)
            {
                yield return Press(Key.Escape);
                Assert.That(_app.Ui.MenuVisible && _app.Ui.CurrentPage.StartsWith("Paused"), $"round {round}: Esc opens our pause page ({_app.Ui.CurrentPage})");
                yield return Press(Key.Escape);
                Assert.That(!_app.Ui.MenuVisible, $"round {round}: Esc closes it ({_app.Ui.CurrentPage})");
                Assert.That(!_app.Session.MenuOpen);
            }
        }
    }
}
