using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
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
    /// UI1 (owner 2026-12-02, docs/milestones/UI1.md): captures every page of the remake's own front end (launcher grid,
    /// a game's screens, slots, level select, settings, controls, pause, online pages, PvP) at 1600×900, rendered to a
    /// texture (no window, muted). Output: &lt;repo&gt;\work\logs\ui1\&lt;phase&gt;\*.png plus pages.txt (page title,
    /// focusable count, the focused element). Phase from HP_UI1_PHASE (default "after"). Game art is in the pictures:
    /// they stay under work\ (not committed).
    /// </summary>
    public sealed class UI1CapturePlayModeTests
    {
        GameApp _app;
        string _saves, _dir;
        readonly StringBuilder _log = new StringBuilder();
        GameUi Ui => _app.Ui;

        [TearDown]
        public void TearDown()
        {
            try { if (_dir != null && _log.Length > 0) File.WriteAllText(Path.Combine(_dir, "pages.txt"), _log.ToString()); } catch (Exception) { }
            _log.Clear();
            if (_app != null) { try { _app.Lobby?.Leave(""); } catch (Exception) { } _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            DestroySettings();
            try { if (_saves != null && Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
        }

        void Click(string name)
        {
            var b = Ui.Root.Q<Button>(name);
            if (b == null || !b.enabledInHierarchy) { _log.Append($"  (no enabled '{name}')\n"); return; }
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = b;
            b.SendEvent(submit);
        }

        IEnumerator Capture(string name, Action show)
        {
            const int w = 1600, h = 900;
            var ps = Ui.Document.panelSettings;
            var old = ps.targetTexture;
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ps.targetTexture = rt;
            try { show(); } catch (Exception e) { _log.Append($"{name}: show threw {e.Message}\n"); }
            yield return Frames(8);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(_dir, name + ".png"), t.EncodeToPNG());
            UnityEngine.Object.Destroy(t);
            ps.targetTexture = old;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            var focusables = Ui.Root.Query<VisualElement>().Where(e => e.focusable && e.canGrabFocus && e.enabledInHierarchy && e.resolvedStyle.display == DisplayStyle.Flex
                                                                       && e.resolvedStyle.visibility == Visibility.Visible && !(e is ScrollView) && e.worldBound.width > 0).ToList();
            var focused = Ui.Root.focusController?.focusedElement as VisualElement;
            var names = string.Join(", ", focusables.Select(e => string.IsNullOrEmpty(e.name) ? (e as Button)?.text ?? e.GetType().Name : e.name).Take(40));
            _log.Append($"{name}: page '{Ui.CurrentPage}', game {Ui.LauncherGame ?? "-"}, {focusables.Count} focusable, focused '{focused?.name}' | {names}\n");
            yield return Frames(2);
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator UI1_CaptureEveryPage()
        {
            string phase = Environment.GetEnvironmentVariable("HP_UI1_PHASE");
            if (string.IsNullOrEmpty(phase)) phase = "after";
            string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
            _dir = Path.Combine(work, "logs", "ui1", phase);
            Directory.CreateDirectory(_dir);
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_ui1_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings().Set(x => { x.OriginalMainMenu = false; x.LastPlayedGame = "hp1pc"; x.ShowIntroLogos = false; });
            _app = new GameObject("UI1 capture app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(4);
            _log.Append($"data: hp1 {GameContentSource.Shared != null}, hp2 {GameContentSource.SharedHp2 != null}, hp3 {GameContentSource.SharedHp3 != null}\n");

            yield return Capture("01_grid", () => Ui.ShowLauncher());
            yield return Capture("02_hp1pc_pick", () => { Ui.ShowLauncher(); Ui.PickGame("hp1pc"); });
            yield return Capture("03_hp1pc_single", () => Ui.ShowStart("hp1pc", 1));
            yield return Capture("04_hp1pc_coop2", () => Ui.ShowStart("hp1pc", 2));
            yield return Capture("05_hp1pc_online", () => { Ui.ShowLauncher(); Ui.PickGame("hp1pc"); Click("launcher-online"); });
            yield return Capture("06_join", () => Click("launcher-join"));
            yield return Capture("07_hp2pc_pick", () => { Ui.ShowLauncher(); Ui.PickGame("hp2pc"); });
            yield return Capture("08_hp2pc_coop2", () => Ui.ShowStart("hp2pc", 2));
            yield return Capture("09_hp3pc_pick", () => { Ui.ShowLauncher(); Ui.PickGame("hp3pc"); });
            yield return Capture("10_hp3pc_single", () => Ui.ShowStart("hp3pc", 1));
            yield return Capture("11_hp1ps1_pick", () => { Ui.ShowLauncher(); Ui.PickGame("hp1ps1"); });
            yield return Capture("12_hp1ps1_single", () => Ui.ShowStart("hp1ps1", 1));
            yield return Capture("13_hpq_planned", () => { Ui.ShowLauncher(); Ui.PickGame("hpqpc"); });
            yield return Capture("14_data_location", () => Ui.ShowDataLocation("hp2ps1"));
            yield return Capture("15_quit", () => Ui.ShowLauncherScreen("quit"));
            yield return Capture("16_slots_new", () => Ui.ShowLauncherSlots("hp1pc", 1, GameUi.SlotMode.New));
            yield return Capture("17_confirm", () => Ui.ShowLauncherConfirm("hp1pc", "Replace this saved game?", () => { }, () => Ui.ShowStart("hp1pc", 1)));
            yield return Capture("18_levels_hp1", () => { Ui.ShowStart("hp1pc", 1); Ui.LevelGame = "hp1pc"; Ui.ShowLevels(() => Ui.ShowStart("hp1pc", 1), 1, false, true); });
            yield return Capture("19_levels_hp2", () => { Ui.ShowStart("hp2pc", 1); Ui.LevelGame = "hp2pc"; Ui.ShowLevels(() => Ui.ShowStart("hp2pc", 1), 1, false, true); });
            yield return Capture("20_levels_hp3", () => { Ui.ShowStart("hp3pc", 1); Ui.LevelGame = "hp3pc"; Ui.ShowLevels(() => Ui.ShowStart("hp3pc", 1), 1, false, true); });
            yield return Capture("21_settings", () => { Ui.ShowLauncher(); Ui.ShowSettings(() => Ui.ShowLauncher()); });
            yield return Capture("22_settings_hp1pc", () => Ui.ShowGameSettings("hp1pc", () => Ui.ShowStart("hp1pc", 1)));
            yield return Capture("23_controls_hp1pc", () => Ui.ShowControls("hp1pc", () => Ui.ShowGameSettings("hp1pc", () => Ui.ShowLauncher())));
            yield return Capture("24_pause", () => Ui.ShowPause());
            yield return Capture("25_cheats", () => Ui.ShowCheats(() => Ui.ShowPause()));
            yield return Capture("26_pvp", () => { Ui.ShowStart("hp2pc", 2); Ui.ShowPvp(() => Ui.ShowStart("hp2pc", 2)); });
            Ui.CloseMenu();
            _app.HostLobby(RandomPort(), false);
            yield return Frames(10);
            yield return Capture("27_lobby_host", () => Ui.ShowLobby());
            yield return Capture("28_lobby_leave_question", () => Ui.Back());
            _app.Lobby.Leave("");
            yield return Frames(5);
            yield return Capture("29_settings_hp2pc_tab", () => { Ui.ShowLauncher(); Ui.ShowGameSettings("hp2pc", () => Ui.ShowLauncher()); });
            yield return Capture("30_hp2pc_online", () => { Ui.ShowLauncher(); Ui.ShowLauncherScreen("online:hp2pc"); });
            Assert.Pass($"captured into {_dir}");
        }

        /// <summary>UI1's navigation rules, checked on the real pages (no game data needed for most of it).</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator UI1_Navigation_Depth_Back_Tabs()
        {
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_ui1_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings().Set(x => { x.OriginalMainMenu = false; x.ShowIntroLogos = false; });
            _app = new GameObject("UI1 nav app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(4);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
            Assert.That(Ui.Root.Q("launcher-header-actions").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "Settings / Quit on the grid");

            // HP3 level list: playable first, previews labelled (no data needed: the catalog).
            var hp3 = GameUi.LevelCatalog("hp3pc");
            Assert.That(hp3.Count, Is.EqualTo(LauncherCatalog.Hp3Levels.Length), "every HP3 map is listed");
            Assert.That(hp3[0].Map, Is.EqualTo("HP3_Adv1Express"));
            Assert.That(hp3[0].Group, Is.EqualTo("Playable"));
            // UI2: the groups follow LauncherCatalog.Hp3State (the HP3 workers promote maps), in the order Playable, Partly
            // playable, Preview; no per-map developer notes.
            int Rank(string g) => g == "Playable" ? 0 : g.StartsWith("Partly") ? 1 : g.StartsWith("Preview") ? 2 : 9;
            Assert.That(hp3.Select(e => Rank(e.Group)), Is.Ordered, "Playable, then Partly playable, then Preview");
            Assert.That(hp3.All(e => Rank(e.Group) < 9 && e.Note == null), "known groups, no notes");
            Assert.That(hp3.Where(e => e.Group.StartsWith("Partly")).Select(e => e.Map),
                        Is.EquivalentTo(LauncherCatalog.Hp3Levels.Select(l => l.map).Where(m => LauncherCatalog.Hp3State(m).state == LauncherCatalog.LevelState.Partly)));

            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present: the launcher flow is not checked"); yield break; }
            // UI2: grid → the game's mode choice (modes, Game settings, Back only) → a mode's screen (its options).
            Click("launcher-tile-hp1pc");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage));
            Assert.That(Ui.Root.Q("launcher-header-actions").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "the grid's header actions are not live under a game's screen");
            Assert.That(Ui.Root.Q("launcher-newgame"), Is.Null, "UI2: the options come after the mode");
            Assert.That(Ui.Root.Q("launcher-levelselect"), Is.Null, "UI2: Select level comes after the mode");
            Click("launcher-single");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage == GameUi.LauncherStartPage && Ui.LauncherStartPlayers == 1);
            Assert.That(Ui.Root.Q("launcher-newgame"), Is.Not.Null);
            Assert.That(Ui.Root.Q("launcher-levelselect"), Is.Not.Null);
            Assert.That(Ui.Root.Q("launcher-coop"), Is.Null, "UI2: no mode tabs beside the options");
            Assert.That(Ui.Root.Q("launcher-originalmenu"), Is.Null, "the developer switches are in the settings");
            Ui.Back();
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage), "a mode's Back: the mode choice");
            Click("launcher-coop");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage == GameUi.LauncherStartPage && Ui.LauncherStartPlayers >= 2);
            Assert.That(Ui.Root.Q("launcher-coop-count"), Is.Not.Null);
            Ui.Back();
            yield return Frames(2);
            Click("launcher-online");
            yield return Frames(2);
            Assert.That(Ui.LauncherStartPlayers, Is.EqualTo(0));
            Assert.That(Ui.Root.Q("launcher-host"), Is.Not.Null);
            Assert.That(Ui.Root.Q("launcher-levelselect"), Is.Null, "online: the level is chosen in the lobby");
            Click("launcher-join");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.JoinPage));
            Ui.Back();
            yield return Frames(2);
            Assert.That(Ui.CurrentPage == GameUi.LauncherStartPage && Ui.LauncherGame == "hp1pc" && Ui.LauncherStartPlayers == 0, "Join's Back: the online screen (it was the grid)");
            Ui.Back();
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage), "the online screen's Back: the mode choice");
            Ui.Back();
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "the mode choice's Back: the grid");
            Click("launcher-tile-hp1pc");
            yield return Frames(2);
            Assert.That((Ui.Root.focusController?.focusedElement as VisualElement)?.name, Is.EqualTo("launcher-online"), "the mode choice focuses the last mode");

            // Settings: tabs, one Back.
            Click("launcher-game-settings");
            yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.GameSettingsPage("hp1pc")));
            Click("settings-global"); yield return Frames(2);
            Click("settings-game-hp2pc"); yield return Frames(2);
            Click("settings-game-hp3pc"); yield return Frames(2);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.GameSettingsPage("hp3pc")));
            Ui.Back();
            yield return Frames(2);
            Assert.That(Ui.CurrentPage == GameUi.LauncherModesPage && Ui.LauncherGame == "hp1pc", "one Back after three tabs: the game's mode choice");

            // Lobby: Esc asks; Cancel keeps the lobby; leaving returns to the game's online tab.
            if (GameContentSource.SharedHp2 != null)
            {
                Ui.ShowStart("hp2pc", 0);
                yield return Frames(2);
                Ui.Host(RandomPort(), "hp2pc");
                yield return Frames(5);
                Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LobbyPage));
                Ui.Back();
                yield return Frames(2);
                Assert.That(Ui.CurrentPage, Is.Not.EqualTo(GameUi.LobbyPage), "Esc in the lobby asks (it did nothing)");
                Click("confirm-no");
                yield return Frames(2);
                Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LobbyPage));
                Click("lobby-leave");
                yield return Frames(5);
                Assert.That(Ui.CurrentPage == GameUi.LauncherStartPage && Ui.LauncherGame == "hp2pc" && Ui.LauncherStartPlayers == 0,
                            $"leaving an HP2 lobby: HP2's online tab (was HP1's start screen); page {Ui.CurrentPage} game {Ui.LauncherGame}");
            }
        }
    }
}
