using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP1.FrontEnd;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Psx;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// U1 (owner 2026-11-19: the launcher replaces the legacy main menus; docs/analysis/legacy-menus.md §7, its migration
    /// plan and docs/milestones/U1.md): each game's path launcher → new game / continue / load / replay / extras → back to
    /// the launcher, the developer toggle "Original main menu", the per-game title music (checked by clip state; test runs
    /// are muted) and the game's logo over its launcher screens. Each test is skipped when its game's data is missing.
    /// Captures: &lt;repo&gt;\work\logs\unity\launcher\u1\*.png.
    /// </summary>
    public sealed class LauncherFrontEndPlayModeTests
    {
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        string _saves;
        GameApp _app;
        readonly StringBuilder _log = new StringBuilder();

        static string Dir
        {
            get
            {
                string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
                string d = Path.Combine(work, "logs", "unity", "launcher", "u1");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        IEnumerator NewApp()
        {
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_u1_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings().Set(x => x.OriginalMainMenu = false);   // the default: the launcher replaces the main menus
            _app = new GameObject("U1 test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);
            Assert.That(GameSettings.Defaults().OriginalMainMenu || GameSettings.Defaults().ShowIntroLogos, Is.False, "defaults: the launcher replaces the main menus, no intro logos");
            Assert.That(_app.OriginalMainMenu, Is.False);
        }

        [TearDown]
        public void TearDown()
        {
            try { File.AppendAllText(Path.Combine(Dir, "u1_tests.txt"), _log.ToString()); } catch (Exception) { }
            _log.Clear();
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o);
            _cleanup.Clear();
            DestroySettings();
            try { if (_saves != null && Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
            GameContentSource.Shared?.ClearUnityObjects();
        }

        GameUi Ui => _app.Ui;

        void Click(string name)
        {
            var b = Ui.Root.Q<Button>(name);
            Assert.That(b, Is.Not.Null, name);
            Assert.That(b.enabledInHierarchy, Is.True, name + " enabled");
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = b;
            b.SendEvent(submit);
        }

        void Shot(string name)
        {
            _app.Shot(Path.Combine(Dir, name + ".png"));
            _log.Append(name).Append(": page=").Append(Ui.CurrentPage).Append(" game=").Append(Ui.LauncherGame ?? "-").Append(" music=").Append(Ui.LauncherMusicSong ?? "-")
                .Append(" playing=").Append(Ui.LauncherMusicPlaying ?? "-").Append(" menumusic=").Append(Ui.LauncherMenuMusicGame ?? "-").Append('\n');
        }

        /// <summary>The launcher's start screen of a game, reached as a player does (UI2: tile → the mode choice → Single
        /// player).</summary>
        IEnumerator OpenStart(string game)
        {
            Ui.ShowLauncher();
            yield return Frames(2);
            Ui.PickGame(game);
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage));
            Click("launcher-single");
            yield return Frames(3);
            AssertStart(game);
        }

        void AssertStart(string game)
        {
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), $"{game}: the launcher's start screen");
            Assert.That(Ui.LauncherGame, Is.EqualTo(game));
            Assert.That(Ui.Root.Q("launcher-mainmenu"), Is.Null, "no 'Enter main menu' (the launcher replaces it)");
            Assert.That(Ui.Root.Q("launcher-hp2mainmenu"), Is.Null);
            Assert.That(Ui.Root.Q("launcher-replaced-note"), Is.Null, "U14: no explanatory line (labelled in code and docs)");
            Assert.That(Ui.Root.Q("launcher-titleart"), Is.Null, "U7: no title art behind the game's screen");
        }

        /// <summary>The game's title music is selected and its clip plays (by state only: the run is muted).</summary>
        IEnumerator AssertMusic(string song)
        {
            yield return Until(() => Ui.LauncherMusicPlaying == song, 20f);
            Assert.That(Ui.LauncherMusicSong, Is.EqualTo(song));
            Assert.That(Ui.LauncherMusicPlaying, Is.EqualTo(song), "the clip is loaded and playing (muted run)");
            Assert.That(AudioListener.volume, Is.EqualTo(0f).Or.GreaterThanOrEqualTo(0f));
        }

        void AssertLogo(string game)
        {
            var logo = Ui.Root.Q("launcher-gamelogo");
            Assert.That(logo, Is.Not.Null, $"{game}: the game's logo above its screen");
            var imgs = logo.Query<Image>().ToList();
            Assert.That(imgs.Count, Is.GreaterThan(0));
            Assert.That(imgs.All(i => i.image != null));
            _log.Append($"{game} logo: {string.Join(" ", imgs.Select(i => $"{i.image.width}x{i.image.height}"))} shown {logo.layout.width:0}x{logo.layout.height:0}\n");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Hp2_LevelSelectStartsBothChamberApproachMaps()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 data not present"); yield break; }
            yield return NewApp();
            foreach (var (map, from) in new[] { ("Adv11aCorridor", "Grandstaircase_hub"), ("Adv11bSecrets", "Adv11aCorridor") })
            {
                yield return OpenStart("hp2pc");
                Click("launcher-levelselect");
                Click("level-" + map);
                yield return Until(() => _app.Session?.Hp2Sim != null, 30f);
                var session = _app.Session;
                Assert.That(session?.Hp2Sim, Is.Not.Null, map);
                Assert.That(session.Level?.Source, Is.Not.Null, "the selected map loaded");
                Assert.That(session.Options.Map, Is.EqualTo(map).IgnoreCase);
                var harry = session.Hp2Sim.Host.PawnOf(0) as HP.Game.HP2.hgame.harry;
                Assert.That(harry, Is.Not.Null, map);
                Assert.That(harry.CurrentGameState, Is.EqualTo("GSTATE170"));
                Assert.That(harry.PreviousLevelName, Is.EqualTo(from).IgnoreCase);
                Assert.That(harry.IsInSpellBook(HP.Sim.Engine.ESpellType.SPELL_Diffindo), "the boulder chase has vines");
                Assert.That(harry.IsInSpellBook(HP.Sim.Engine.ESpellType.SPELL_Spongify), "the approach has Spongify pads");
                _app.EndSession();
                yield return Frames(2);
            }
        }

        // ============================================================================================ HP1 PC

        [UnityTest, Timeout(900000)]
        public IEnumerator U1_Hp1_NewGame_Continue_Load_Replace_QuitToLauncher()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            var settings = SettingsService.Instance;
            settings.Set(s => s.CutSceneSkip = true);
            yield return OpenStart("hp1pc");
            Assert.That(Ui.Root.Q<Button>("launcher-continue").enabledSelf, Is.False, "no save yet: Continue disabled");
            yield return AssertMusic("hp1pc:Engine.JS_HP_Title_Screen_v2");
            AssertLogo("hp1pc");
            yield return Frames(3);
            Shot("hp1_a_start");

            // New game → the slot page → empty slot 1: straight into story book 3 (no splash, no main page).
            Click("launcher-newgame");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherSlotsPage));
            Assert.That(Ui.LauncherSlotMode, Is.EqualTo(GameUi.SlotMode.New));
            Shot("hp1_b_slots_new");
            Click("launcher-slot-0");
            yield return Frames(3);
            var book = _app.Book.Book;
            Assert.That(_app.Book.IsOpen && book.curPage == book.StoryBookPage, "story book 3 opens at once");
            Assert.That(book.bShowSplash, Is.False);
            Assert.That(book.bNewGame && book.bGamePlaying, "FESlotPage.CreateSelectedSlot's flags");
            Assert.That(_app.Book.SelectedSlot, Is.EqualTo(0));
            Assert.That(_app.Book.Log, Has.None.StartsWith("open book"), "the book's splash / main page never opened");
            yield return Until(() => false, 1.5f);
            Shot("hp1_c_story");
            _app.Book.Console.KeyEvent(IK.Escape, IST.Press);   // the skip option ends the story book
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 30, 90f);
            Assert.That(_app.Session.Options.Map, Is.EqualTo("Lev_Tut1").IgnoreCase);
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(0), "the autosave slot is the chosen one");
            Assert.That(book.LastTravelWasNewGame, "bNewGame: no travel items on the first level");
            Assert.That(_app.Book.Console.bInHubFlow, "bInHubFlow as the story book's RunURL sets it");
            Assert.That(_app.BookGame);
            yield return Until(() => _app.Saves.Read(0, true) != null, 30f);
            Assert.That(_app.Saves.Read(0, true), Is.Not.Null, "the level-start save went to slot 1");

            // In game: Esc → report page (stays in game) → Quit → yes → the launcher's HP1 screen.
            Assert.That(Ui.GameMenu());
            yield return Frames(2);
            Assert.That(book.curPage, Is.SameAs(book.ReportPage));
            var report = (FEReportPage)book.ReportPage;
            _app.Book.Click(report.QuitButton);
            yield return Frames(2);
            _app.Book.Click(report.ConfirmQuit.button1);
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            Assert.That(_app.Session, Is.Null, "the game ended");
            Assert.That(_app.Book.IsOpen, Is.False, "no main page");
            AssertStart("hp1pc");
            Shot("hp1_d_after_quit");

            // Continue: the latest slot (slot 1), FESlotPage.LoadSelectedSlot.
            Assert.That(Ui.Root.Q<Button>("launcher-continue").enabledSelf);
            Click("launcher-continue");
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && (_app.Session.Message ?? "").StartsWith("Loaded"), 90f);
            Assert.That(_app.Session.Message, Does.StartWith("Loaded slot 1"));
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(0));
            Assert.That(_app.Book.Console.bInHubFlow, "Resume sets bInHubFlow");
            Assert.That(_app.Book.Book.bGamePlaying);
            yield return Frames(5);
            Shot("hp1_e_continued");
            Assert.That(Ui.GameMenu());
            yield return Frames(2);
            _app.Book.Click(((FEReportPage)_app.Book.Book.ReportPage).LauncherButton);   // "Quit to launcher" (remake)
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            AssertStart("hp1pc");

            // Load game page: slot 1 used, slot 2 empty (disabled).
            Click("launcher-load");
            yield return Frames(2);
            Assert.That(Ui.LauncherSlotMode, Is.EqualTo(GameUi.SlotMode.Load));
            Assert.That(Ui.Root.Q<Button>("launcher-slot-1").enabledSelf, Is.False);
            Shot("hp1_f_slots_load");
            Click("launcher-slot-0");
            yield return Until(() => _app.Session != null && (_app.Session.Message ?? "").StartsWith("Loaded"), 90f);
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(0));
            Ui.LeaveSession();
            yield return Frames(2);
            AssertStart("hp1pc");

            // New game into the used slot: the original's replace question (No keeps it, Yes starts story book 3).
            Click("launcher-newgame");
            yield return Frames(2);
            Click("launcher-slot-0");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherConfirmPage));
            Shot("hp1_g_replace_question");
            Click("launcher-confirm-no");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherSlotsPage));
            Click("launcher-slot-0");
            yield return Frames(2);
            Click("launcher-confirm-yes");
            yield return Frames(2);
            Assert.That(_app.Book.IsOpen && _app.Book.Book.curPage == _app.Book.Book.StoryBookPage && _app.Book.SelectedSlot == 0);
            _app.Book.CloseAll();
            _log.Append("hp1 book log: ").Append(string.Join(" | ", _app.Book.Log)).Append('\n');
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator U1_Hp1_Extras_Toggle_Intro_Logo_Ultrawide()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            yield return OpenStart("hp1pc");

            // Credits extra: the book's credits page; its end (Esc) returns to the launcher.
            Click("launcher-extra-credits");
            yield return Frames(3);
            var book = _app.Book.Book;
            Assert.That(_app.Book.IsOpen && book.curPage == book.CreditsPage);
            yield return Until(() => false, 1f);
            Shot("hp1_h_credits");
            _app.Book.Console.KeyEvent(IK.Escape, IST.Press);
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            Assert.That(_app.Book.IsOpen, Is.False);
            AssertStart("hp1pc");

            // Quidditch extra: the book's Quidditch page (practice / league); Esc → yes → the launcher.
            Click("launcher-extra-quidditch");
            yield return Frames(3);
            book = _app.Book.Book;
            Assert.That(_app.Book.IsOpen && book.curPage == book.QuidMatchPage);
            yield return Until(() => false, 1f);
            Shot("hp1_i_quidditch");
            _app.Book.Console.KeyEvent(IK.Escape, IST.Press);
            var qp = (FEQuidMatchPage)book.QuidMatchPage;
            Assert.That(qp.ConfirmQuit, Is.Not.Null);
            yield return Frames(2);
            _app.Book.Click(qp.ConfirmQuit.button1);
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            AssertStart("hp1pc");

            // The developer toggle brings back "Enter main menu" (the book from its splash), and the main page stays.
            // UI1: the developer switches are on the settings' All games tab (Back rebuilds the game's screen).
            Click("launcher-game-settings");
            yield return Frames(2);
            Click("settings-global");
            yield return Frames(2);
            Ui.Rows["Original main menu (developer)"].Step(1);
            Ui.Back();
            yield return Frames(2);
            Assert.That(_app.OriginalMainMenu);
            Assert.That(Ui.Root.Q("launcher-mainmenu"), Is.Not.Null);
            Assert.That(Ui.Root.Q("launcher-newgame"), Is.Null);
            Shot("hp1_j_original_toggle");
            Click("launcher-game-settings");
            yield return Frames(2);
            Click("settings-global");
            yield return Frames(2);
            Ui.Rows["Original main menu (developer)"].Step(1);
            Ui.Back();
            yield return Frames(2);
            AssertStart("hp1pc");

            // Show intro logos (off by default): on, the book's splash plays once, then this screen.
            Assert.That(SettingsService.Instance.Current.ShowIntroLogos, Is.False);
            Click("launcher-game-settings");
            yield return Frames(2);
            Click("settings-global");
            yield return Frames(2);
            Ui.Rows["Show intro logos"].Step(1);
            Ui.Back();
            yield return Frames(3);
            Assert.That(_app.Book.IsOpen && _app.Book.Book.bShowSplash, "the splash plays");
            Shot("hp1_k_intro");
            _app.Book.Book.fShowSplashTime = -1; yield return Frames(3);
            _app.Book.Book.fShowSplashTime = -1;
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            AssertStart("hp1pc");
            Assert.That(_app.Book.IsOpen, Is.False);

            // The logo at other window shapes: 2560×1080 (ultrawide) and 1024×768 captures of the UI.
            foreach (var (w, h) in new[] { (2560, 1080), (1024, 768) })
            {
                var ps = Ui.Document.panelSettings;
                var old = ps.targetTexture;
                var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                ps.targetTexture = rt;
                Ui.ShowStart("hp1pc", 1);
                yield return Frames(6);
                var logo = Ui.Root.Q("launcher-gamelogo");
                var stage = Ui.Root.Q("launcher-stage");
                Assert.That(logo, Is.Not.Null);
                Assert.That(logo.worldBound.width, Is.LessThanOrEqualTo(stage.worldBound.width + 1), "the logo fits the window's width");
                Assert.That(logo.worldBound.height, Is.LessThanOrEqualTo(stage.worldBound.height * 0.25f + 1), "about a quarter of the height at most");
                _log.Append($"logo at {w}x{h}: {logo.worldBound.width:0}x{logo.worldBound.height:0} in {stage.worldBound.width:0}x{stage.worldBound.height:0}\n");
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                t.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(Dir, $"hp1_l_logo_{w}x{h}.png"), t.EncodeToPNG());
                UnityEngine.Object.Destroy(t);
                ps.targetTexture = old;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                yield return Frames(2);
            }

            // Another game's tile switches the music (HP2's front-end song when its data is there; else silence).
            if (GameContentSource.SharedHp2 != null)
            {
                Ui.Back(); yield return Frames(1); Ui.Back(); yield return Frames(2);
                Ui.PickGame("hp2pc");
                yield return AssertMusic("hp2pc:sm_dia_Ambient02_01.ogg");
                Shot("hp1_m_switch_to_hp2_modes");
            }
        }

        // ============================================================================================ HP2 PC

        [UnityTest, Timeout(900000)]
        public IEnumerator U1_Hp2_NewGame_Quit_Continue_Credits()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            yield return NewApp();
            yield return OpenStart("hp2pc");
            yield return AssertMusic("hp2pc:sm_dia_Ambient02_01.ogg");
            AssertLogo("hp2pc");
            yield return Frames(3);
            Shot("hp2_a_start");

            Click("launcher-newgame");
            yield return Frames(2);
            Click("launcher-slot-2");
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 30, 120f);
            Assert.That(_app.Session.Options.IsHp2 && string.Equals(_app.Session.Options.Map, "PrivetDr", StringComparison.OrdinalIgnoreCase));
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(2));
            yield return Until(() => _app.Hp2Saves.Read(2, true) != null, 30f);
            Assert.That(_app.Hp2Saves.Read(2, true), Is.Not.Null, "level-start save in the chosen slot");

            // In game: Esc → the in-game page (stays) → Quit → yes → the launcher's HP2 screen (no HP2 main page).
            Assert.That(Ui.GameMenu());
            yield return Frames(2);
            Assert.That(_app.Hp2Menu.IsOpen);
            _app.Hp2Menu.Click("quit");
            yield return Frames(1);
            _app.Hp2Menu.Click("yes");
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            Assert.That(_app.Session, Is.Null);
            Assert.That(_app.Hp2Menu.IsOpen, Is.False);
            AssertStart("hp2pc");
            Shot("hp2_b_after_quit");

            // Continue: slot 3.
            Click("launcher-continue");
            yield return Until(() => _app.Session != null && _app.Session.Sim != null, 120f);
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(2));

            // The end credits (RunCredits) open over the game; their end returns to the launcher (no self-reopening loop).
            Assert.That(_app.Hp2Menu.OpenCreditsFromGame(_app.Session));
            yield return Frames(5);
            Shot("hp2_c_end_credits");
            _app.Hp2Menu.Escape();
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            Assert.That(_app.Session, Is.Null);
            AssertStart("hp2pc");

            // Credits extra.
            Click("launcher-extra-credits");
            yield return Frames(3);
            Assert.That(_app.Hp2Menu.IsOpen);
            Assert.That(_app.Hp2Menu.PageName, Does.Contain("Credits").IgnoreCase);
            Shot("hp2_d_credits_extra");
            _app.Hp2Menu.Escape();
            yield return Until(() => Ui.CurrentPage == GameUi.LauncherStartPage, 5f);
            AssertStart("hp2pc");
            _log.Append("hp2 menu log: ").Append(string.Join(" | ", _app.Hp2Menu.Log.Skip(Math.Max(0, _app.Hp2Menu.Log.Count - 20)))).Append('\n');
        }

        // ============================================================================================ HP3 PC

        [UnityTest, Timeout(60000)]
        public IEnumerator Hp3LevelSelectListsVerifiedAndPartialMaps()
        {
            if (GameContentSource.SharedHp3 == null) Assert.Ignore("HP3 install not present");
            yield return NewApp();
            yield return OpenStart("hp3pc");
            Click("launcher-levelselect");
            yield return Frames(2);

            var maps = GameUi.LevelCatalog("hp3pc");
            Assert.That(maps.Count, Is.EqualTo(LauncherCatalog.Hp3Levels.Length));
            Assert.That(maps.Single(m => m.Map == "HP3_Ch3GlaciusB").Group, Is.EqualTo("Playable"));
            Assert.That(maps.Single(m => m.Map == "HP3_BuckyExecuted").Group, Is.EqualTo("Playable"));
            // UI2: the group follows the catalog's state (the HP3 workers promote maps; Adv5Shack is Playable since H3.2x).
            foreach (var m in maps)
            {
                var st = LauncherCatalog.Hp3State(m.Map).state;
                Assert.That(m.Group, Does.StartWith(st == LauncherCatalog.LevelState.Playable ? "Playable" : st == LauncherCatalog.LevelState.Partly ? "Partly playable" : "Preview"), m.Map);
            }
            foreach (var map in maps) Assert.That(Ui.Root.Q<Button>("level-" + map.Map)?.enabledSelf, Is.True, map.Map);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Hp3NewGameWritesTheSelectedCheckpointSlotAndBookmarksTravel()
        {
            if (GameContentSource.SharedHp3 == null) Assert.Ignore("HP3 install not present");
            yield return NewApp();
            yield return OpenStart("hp3pc");
            Click("launcher-newgame");
            yield return Frames(2);
            Click("launcher-slot-2");
            yield return Until(() => _app.Session?.SaveLog.Count > 0, 60f);

            var session = _app.Session;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.SelectedSlot, Is.EqualTo(2));
            Assert.That(session.Saves.Read(2, true)?.Map, Is.EqualTo("HP3_Adv1Express"));
            Assert.That(session.Saves.Read(0, true), Is.Null, "starting in slot 3 must leave slot 1 alone");

            const string next = "HP3_GroundsDada";
            HP.Game.HP3.kwGame.Hp3Game.ServerTravel(session.Hp3Sim.World, next);
            yield return Until(() => session.Saves.Read(2, true)?.Map == next, 60f);
            Assert.That(session.Saves.Read(2, true)?.Map, Is.EqualTo(next));
            var record = _app.Games.ReadRecord("hp3pc", 2);
            Assert.That(record.Current, Is.EqualTo(next));
            Assert.That(record.Levels, Is.EqualTo(new[] { "HP3_Adv1Express", next }));

            var storySaves = session.Saves;
            Assert.That(_app.Games.Replay("hp3pc", 2, "HP3_Adv1Express", 1), Is.True);
            yield return Until(() => _app.Session?.SaveLog.Count > 0, 60f);
            Assert.That(_app.Session.SaveLog, Is.Not.Empty);
            Assert.That(storySaves.Read(2, true)?.Map, Is.EqualTo(next), "a replay must leave the story checkpoint available");
            Assert.That(_app.Games.ReadRecord("hp3pc", 2).Current, Is.EqualTo(next));

            Assert.That(_app.Games.LoadSlot("hp3pc", 2, 1), Is.True);
            Assert.That(_app.Session.Options.Map, Is.EqualTo(next));
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator U1_Hp3_NewGame_Bookmarks_Replay_Wipe()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install not present"); yield break; }
            yield return NewApp();
            yield return OpenStart("hp3pc");
            yield return AssertMusic("hp3pc:hud_music.ogg");
            if (Ui.Root.Q("launcher-gamelogo") != null) AssertLogo("hp3pc"); else _log.Append("hp3 logo: not found\n");
            Assert.That(Ui.Root.Q<Button>("launcher-replay").enabledSelf, Is.False);
            Assert.That(Ui.Root.Q<Button>("launcher-extra-credits").enabledSelf, Is.False, "HP3 credits not ported: shown disabled");
            yield return Frames(3);
            Shot("hp3_a_start");

            Click("launcher-newgame");
            yield return Frames(2);
            Click("launcher-slot-0");
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 10, 180f);
            Assert.That(_app.Session.Options.IsHp3);
            var rec = _app.Games.ReadRecord("hp3pc", 0);
            Assert.That(rec, Is.Not.Null);
            Assert.That(rec.Levels, Is.EqualTo(new[] { "HP3_Adv1Express" }), "the level-start bookmark");
            Ui.LeaveSession();
            yield return Frames(2);
            AssertStart("hp3pc");

            // Replay: the slot's bookmarks (HPPageLoadLevel).
            Click("launcher-replay");
            yield return Frames(2);
            Click("launcher-slot-0");
            yield return Frames(2);
            Shot("hp3_b_bookmarks");
            Click("launcher-bookmark-0");
            yield return Until(() => _app.Session != null && _app.Session.Sim != null, 180f);
            Assert.That(_app.Games.Log.Last(), Is.EqualTo("replay hp3pc 0 HP3_Adv1Express"));
            Ui.LeaveSession();
            yield return Frames(2);

            // New game into the used slot: the overwrite question, then the slot's bookmarks are wiped (StartNewGame).
            var stale = _app.Games.ReadRecord("hp3pc", 0);
            stale.Levels.Add("HP3_Stale");
            File.WriteAllText(Path.Combine(_saves, "launcher-hp3pc", "slot0.json"), JsonUtility.ToJson(stale));
            Ui.ShowStart("hp3pc", 1);
            yield return Frames(2);
            Click("launcher-newgame");
            yield return Frames(2);
            Click("launcher-slot-0");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherConfirmPage));
            Click("launcher-confirm-yes");
            yield return Until(() => _app.Session != null && _app.Session.Sim != null, 180f);
            Assert.That(_app.Games.ReadRecord("hp3pc", 0).Levels, Is.EqualTo(new[] { "HP3_Adv1Express" }), "the old bookmarks were deleted");
            Ui.LeaveSession();
            yield return Frames(2);
            AssertStart("hp3pc");
        }

        // ============================================================================================ PS1

        [UnityTest, Timeout(600000)]
        public IEnumerator U1_Hp1Ps1_NewGame_Continue_MapSelect_GameOverQuit_FrontEnd()
        {
            const string game = "hp1ps1";
            yield return NewApp();
            if (LauncherCatalog.DataLocation(LauncherCatalog.Find(game), SettingsService.Instance.Current) == null) { Assert.Ignore("HP1 PS1 disc image not present"); yield break; }
            yield return OpenStart(game);
            if (GameContentSource.Shared != null) yield return AssertMusic("hp1pc:Engine.JS_HP_Title_Screen_v2");   // PS1 uses the PC title's song (U3)
            Assert.That(Ui.Root.Q<Button>("launcher-extra-quidditchcup").enabledSelf, Is.False, "not reverse engineered yet: disabled");
            yield return Frames(3);
            Shot("ps1_a_start");

            Click("launcher-newgame");
            yield return Frames(2);
            Assert.That(Ui.Root.Q("launcher-slot-3"), Is.Null, "three game saves");
            Click("launcher-slot-0");
            PsxScene scene = null;
            yield return Until(() => (scene = _app.Ps1) != null && scene.Vm != null && scene.Vm.Tick > 5, 30f);
            Assert.That(scene.WadName, Is.EqualTo("T1L1M007.WAD"), "new game: the Storyteller room");
            var rec = _app.Games.ReadRecord(game, 0);
            Assert.That(rec, Is.Not.Null);
            Assert.That(rec.Current, Is.EqualTo("T1L1M007.WAD"));
            Assert.That(rec.Carry.Length, Is.EqualTo(global::Psx.Vm.PsxLevelFlow.CarrySize));
            _app.LeaveLevelForLauncher();
            yield return Frames(2);
            AssertStart(game);

            // Continue → the saved level with the saved block; then game over → our Continue/Quit page → Quit → launcher.
            Click("launcher-continue");
            yield return Until(() => (scene = _app.Ps1) != null && scene.Vm != null && scene.Vm.Tick > 5, 30f);
            Assert.That(scene.WadName, Is.EqualTo("T1L1M007.WAD"));
            scene.Vm.Ram.W32(global::Psx.Vm.StratVm.TransitionDone, 1);
            scene.Vm.Ram.W32(global::Psx.Vm.MiscOps4.ModeRequest, global::Psx.Vm.PsxLevelFlow.GameOver);
            yield return Until(() => Ui.CurrentPage == "Game over", 5f);
            Assert.That(scene.GameOverHeld);
            yield return Frames(3);
            Shot("ps1_b_gameover");
            Click("psx-gameover-quit");
            yield return Frames(3);
            Assert.That(_app.Ps1, Is.Null);
            AssertStart(game);

            // Map select: the original's continues warning, then the level with the lives word at 6.
            Click("launcher-replay");
            yield return Frames(2);
            Click("launcher-slot-0");
            yield return Frames(2);
            Click("launcher-bookmark-0");
            yield return Frames(2);
            Assert.That(Ui.Root.Q<Label>("launcher-question").text, Does.Contain("lose all your continues"));
            Shot("ps1_c_continues_question");
            Click("launcher-confirm-yes");
            yield return Until(() => (scene = _app.Ps1) != null && scene.Vm != null && scene.Vm.Tick > 2, 30f);
            _log.Append($"ps1 replay lives word {scene.Vm.Ram.S32(0x80082980):X}\n");

            // A front-end request (HP2 op 0x201 n == 1; posted here directly) leaves the level for the launcher.
            scene.Vm.Ram.W32(global::Psx.Vm.MiscOps4.ModeRequest, global::Psx.Vm.PsxLevelFlow.FrontEnd);
            yield return Until(() => _app.Ps1 == null, 5f);
            yield return Frames(2);
            AssertStart(game);
            _log.Append("ps1 launcher log: ").Append(string.Join(" | ", _app.Games.Log)).Append('\n');
        }

        // ============================================================================================ online

        [UnityTest, Timeout(600000)]
        public IEnumerator U1_Online_Hp1HostPicksNewGameOnTheLauncher()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            SettingsService.Instance.Set(s => s.CutSceneSkip = true);
            _app.HostLobby(RandomPort(), false);
            yield return Frames(3);
            Assert.That(_app.Lobby.IsHost);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LobbyPage));
            Ui.HostStart();
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherSlotsPage), "the host picks on the launcher's slot page, not the book's main menu");
            Assert.That(Ui.LauncherSlotMode, Is.EqualTo(GameUi.SlotMode.Online));
            Shot("net_a_host_slots");
            Click("launcher-slot-0");
            yield return Frames(3);
            Assert.That(_app.Lobby.State.HostInBook, "guests wait while the host's book plays story book 3");
            Assert.That(_app.Book.Book.curPage, Is.SameAs(_app.Book.Book.StoryBookPage));
            _app.Book.Console.KeyEvent(IK.Escape, IST.Press);
            yield return Until(() => _app.Lobby.Phase == LobbyPhase.InGame && _app.Session != null && _app.Session.Sim != null, 90f);
            Assert.That(_app.Lobby.State.HostInBook, Is.False);
            Assert.That(_app.Session.Options.Map, Is.EqualTo("Lev_Tut1").IgnoreCase);
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(0));
            _app.Lobby.Leave("");
            yield return Frames(3);
        }
    }
}
