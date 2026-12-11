using System;
using System.Collections;
using System.Collections.Generic;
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
    /// UI2 (owner 2026-12-10, docs/milestones/UI2.md): the launcher's grid and each game's screens captured at 1920×1080,
    /// 1600×900 and 1280×720 (UI rendered to a texture, no window, muted), with the launcher scroll view's state per
    /// page: whether its vertical scroller is shown and how far the content overflows the viewport. Output:
    /// &lt;repo&gt;\work\logs\ui2\&lt;phase&gt;\&lt;w&gt;x&lt;h&gt;\*.png and scroll.txt. Phase from HP_UI2_PHASE (default
    /// "after"); in the after phase the mode-choice screen and the mode screens must show no scrollbar at any size.
    /// The pictures show game art: they stay under work\ (not committed).
    /// </summary>
    public sealed class UI2CapturePlayModeTests
    {
        GameApp _app;
        string _saves;
        readonly StringBuilder _log = new StringBuilder();
        GameUi Ui => _app.Ui;

        [TearDown]
        public void TearDown()
        {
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

        /// <summary>The launcher scroll view's vertical scroller is on screen, and the content's overflow in panel px.</summary>
        (bool shown, float overflow) ScrollState()
        {
            var sv = Ui.Root.Q<ScrollView>("launcher-scroll");
            if (sv == null) return (false, 0);
            var sc = sv.verticalScroller;
            bool shown = sc != null && sc.resolvedStyle.display == DisplayStyle.Flex && sc.resolvedStyle.visibility == Visibility.Visible && sc.layout.width > 0;
            float over = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
            return (shown, over);
        }

        struct Shot { public string Name, Page, Game; public int W, H; public bool Shown; public float Over; }
        readonly List<Shot> _shots = new List<Shot>();

        IEnumerator Capture(string dir, int w, int h, string name, Action show, bool png)
        {
            var ps = Ui.Document.panelSettings;
            var old = ps.targetTexture;
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ps.targetTexture = rt;
            try { show(); } catch (Exception e) { _log.Append($"{name}: show threw {e.Message}\n"); }
            yield return Frames(8);
            if (png)
            {
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                t.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), t.EncodeToPNG());
                UnityEngine.Object.Destroy(t);
            }
            var (shown, over) = ScrollState();
            _shots.Add(new Shot { Name = name, Page = Ui.CurrentPage, Game = Ui.LauncherGame, W = w, H = h, Shown = shown, Over = over });
            var labels = Ui.Root.Q("launcher-screen")?.Query<Label>().ToList().Where(l => l.resolvedStyle.display == DisplayStyle.Flex && !string.IsNullOrEmpty(l.text)).Select(l => l.text) ?? Enumerable.Empty<string>();
            var buttons = Ui.Root.Q("launcher-screen")?.Query<Button>().ToList().Select(b => b.name + (b.enabledSelf ? "" : "(off)")) ?? Enumerable.Empty<string>();
            _log.Append($"{w}x{h} {name}: page '{Ui.CurrentPage}', game {Ui.LauncherGame ?? "-"}, scroller {(shown ? "SHOWN" : "hidden")}, overflow {over:0}\n" +
                        $"    buttons: {string.Join(", ", buttons)}\n    labels: {string.Join(" | ", labels)}\n");
            ps.targetTexture = old;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            yield return Frames(2);
        }

        [UnityTest, Timeout(1200000)]
        public IEnumerator UI2_CaptureLauncher_NoScrollbar()
        {
            string phase = Environment.GetEnvironmentVariable("HP_UI2_PHASE");
            if (string.IsNullOrEmpty(phase)) phase = "after";
            bool after = phase != "before";
            string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
            string root = Path.Combine(work, "logs", "ui2", phase);
            Directory.CreateDirectory(root);
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_ui2_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings().Set(x => { x.OriginalMainMenu = false; x.LastPlayedGame = "hp1pc"; x.ShowIntroLogos = false; });
            _app = new GameObject("UI2 capture app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(4);
            _log.Append($"phase {phase}; data: hp1 {GameContentSource.Shared != null}, hp2 {GameContentSource.SharedHp2 != null}, hp3 {GameContentSource.SharedHp3 != null}\n");

            var games = new[] { "hp1pc", "hp2pc", "hp3pc", "hp1ps1", "hp2ps1" }
                .Where(id => LauncherCatalog.Find(id) is LauncherCatalog.Game g && g.Playable && LauncherCatalog.DataFound(g, Ui.Settings?.Current)).ToList();
            _log.Append("games with data: " + string.Join(", ", games) + "\n");
            // 1920×1001 / 1600×869 / 1280×689: windows of those sizes on a screen of the same height lose the title bar and the
            // taskbar (the UI scales with the width, so a shorter window is a shorter panel): measured, no pictures.
            foreach (var (w, h) in new[] { (1920, 1080), (1600, 900), (1280, 720), (1920, 1001), (1600, 869), (1280, 689) })
            {
                string dir = Path.Combine(root, $"{w}x{h}");
                bool png = (w == 1600 && h == 900) || (w == 1280 && h == 720);   // pictures at the owner's 1600×900 and 1280×720
                if (png) Directory.CreateDirectory(dir);
                yield return Capture(dir, w, h, "01_grid", () => Ui.ShowLauncher(), png);
                int n = 2;
                foreach (var id in games)
                {
                    yield return Capture(dir, w, h, $"{n:00}_{id}_pick", () => { Ui.ShowLauncher(); Ui.PickGame(id); }, png);
                    yield return Capture(dir, w, h, $"{n:00}_{id}_single", () => Ui.ShowStart(id, 1), png);
                    if (id.EndsWith("pc"))
                    {
                        yield return Capture(dir, w, h, $"{n:00}_{id}_coop", () => Ui.ShowStart(id, 2), png);
                        yield return Capture(dir, w, h, $"{n:00}_{id}_online", () => Ui.ShowStart(id, 0), png);
                    }
                    n++;
                }
                if (games.Contains("hp3pc"))
                    yield return Capture(dir, w, h, "20_levels_hp3", () => { Ui.ShowStart("hp3pc", 1); Ui.LevelGame = "hp3pc"; Ui.ShowLevels(() => Ui.ShowStart("hp3pc", 1), 1, false, true); }, png);
                yield return Capture(dir, w, h, "21_levels_hp1", () => { Ui.ShowStart("hp1pc", 1); Ui.LevelGame = "hp1pc"; Ui.ShowLevels(() => Ui.ShowStart("hp1pc", 1), 1, false, true); }, png);
                yield return Capture(dir, w, h, "22_data_location", () => Ui.ShowDataLocation("hp2ps1"), png);
                yield return Capture(dir, w, h, "23_planned", () => { Ui.ShowLauncher(); Ui.PickGame("hpqpc"); }, png);
                yield return Capture(dir, w, h, "24_quit", () => Ui.ShowLauncherScreen("quit"), png);
            }
            File.WriteAllText(Path.Combine(root, "scroll.txt"), _log.ToString());
            if (!after) { Assert.Pass($"before captured into {root}"); yield break; }

            Assert.That(games, Does.Contain("hp1pc"), "HP1 PC data is needed for the launcher's game screens");
            var bad = _shots.Where(s => (s.Page == GameUi.LauncherModesPage || s.Page == GameUi.LauncherStartPage) && (s.Shown || s.Over > 0.5f)).ToList();
            Assert.That(bad, Is.Empty, "no scrollbar on the mode choice and the mode screens: " + string.Join("; ", bad.Select(s => $"{s.W}x{s.H} {s.Name} overflow {s.Over:0}")));
            Assert.That(_shots.Where(s => s.Name.EndsWith("_pick")).All(s => s.Page == GameUi.LauncherModesPage), "a game tile opens the mode choice");
            Assert.That(_shots.Count(s => s.Page == GameUi.LauncherModesPage), Is.GreaterThan(0));
        }
    }
}
