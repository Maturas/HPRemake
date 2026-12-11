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
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback FB1119 round 3, launcher items U7–U15 (U16 is in ModernControls / U2Settings tests): a game's
    /// screens show its logo and box cover (no title art, no bottom panel, no explanatory lines), no music label, the
    /// entered game's music stays the launcher's, the bottom panel is shorter, the HP1 logo is not cropped, Esc and the
    /// right mouse button go back, and the Quidditch World Cup tile opens a "planned" screen. Muted (music by clip state).
    /// Captures at 1280×720, 2560×1080 and 1024×768: &lt;repo&gt;\work\logs\unity\launcher\u3\*.png.
    /// </summary>
    public sealed class LauncherRound3PlayModeTests
    {
        GameApp _app;
        string _saves;
        readonly StringBuilder _log = new StringBuilder();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        static string Dir
        {
            get
            {
                string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
                string d = Path.Combine(work, "logs", "unity", "launcher", "u3");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        GameUi Ui => _app.Ui;

        IEnumerator NewApp()
        {
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_u3_saves_" + Guid.NewGuid().ToString("N"));
            TempSettings().Set(x => { x.OriginalMainMenu = false; x.LastPlayedGame = "hp1pc"; });
            _app = new GameObject("U3 test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);
        }

        [TearDown]
        public void TearDown()
        {
            try { File.AppendAllText(Path.Combine(Dir, "u3_tests.txt"), _log.ToString()); } catch (Exception) { }
            _log.Clear();
            foreach (var d in _devices) if (d != null && d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            DestroySettings();
            try { if (_saves != null && Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
        }

        void Note(string s) { _log.Append(s).Append('\n'); Debug.Log("[U3] " + s); }

        /// <summary>Renders the UI into a <paramref name="w"/>×<paramref name="h"/> texture and saves it (no window).</summary>
        IEnumerator Capture(string name, int w, int h, Action show)
        {
            var ps = Ui.Document.panelSettings;
            var old = ps.targetTexture;
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ps.targetTexture = rt;
            show();
            yield return Frames(8);
            var stage = Ui.Root.Q("launcher-stage");
            CheckFits(name, stage);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(Dir, $"{name}_{w}x{h}.png"), t.EncodeToPNG());
            UnityEngine.Object.Destroy(t);
            ps.targetTexture = old;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            yield return Frames(2);
        }

        /// <summary>The logo, cover and panel inside the window horizontally; the logo below the header (U12).</summary>
        void CheckFits(string name, VisualElement stage)
        {
            var sb = stage.worldBound;
            var parts = new[] { "launcher-gamelogo", "launcher-cover", "launcher-panel" }.Select(n => (n, e: Ui.Root.Q(n))).Where(x => x.e != null).ToList();
            Note($"{name} at {sb.width:0}x{sb.height:0}: " + string.Join(", ", parts.Select(x => $"{x.n} {x.e.worldBound.xMin:0},{x.e.worldBound.yMin:0} {x.e.worldBound.width:0}x{x.e.worldBound.height:0}")));
            foreach (var (n, e) in parts)
            {
                Assert.That(e.worldBound.xMin, Is.GreaterThanOrEqualTo(sb.xMin - 1), $"{name}: {n} inside the window (left)");
                Assert.That(e.worldBound.xMax, Is.LessThanOrEqualTo(sb.xMax + 1), $"{name}: {n} inside the window (right)");
            }
            var logo = Ui.Root.Q("launcher-gamelogo");
            var scroll = Ui.Root.Q<ScrollView>("launcher-scroll");
            if (logo != null && scroll != null)
                Assert.That(logo.worldBound.yMin, Is.GreaterThanOrEqualTo(scroll.contentViewport.worldBound.yMin - 1), $"{name}: U12 the logo starts inside the view (not cut at the top)");
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator U7_U15_LauncherRound3()
        {
            yield return NewApp();
            var set = SettingsService.Instance.Current;
            bool hp1 = GameContentSource.Shared != null, hp2 = GameContentSource.SharedHp2 != null;
            Note($"data: hp1 {hp1}, hp2 {hp2}, hp3 {GameContentSource.SharedHp3 != null}");

            // ---- the grid: U8 no music label; U10/U11 the shorter bottom panel.
            Ui.ShowLauncher();
            yield return Frames(4);
            Assert.That(Ui.Root.Q("launcher-music"), Is.Null, "U8: no 'last played music' label");
            var bottom = Ui.Root.Q("launcher-bottom");
            Assert.That(bottom.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "the grid has the bottom panel");
            var tech = Ui.Root.Q<Label>("launcher-tech");
            Assert.That(bottom.Query<Label>().ToList().Any(l => l.text.StartsWith("Our launcher") || l.text.StartsWith("Arrows")), Is.False, "U11: no footer lines");
            Assert.That(tech.resolvedStyle.fontSize, Is.LessThan(12f), "U11: a smaller type");
            Note($"U11: tech {tech.layout.width:0}x{tech.layout.height:0} font {tech.resolvedStyle.fontSize}; bottom {bottom.layout.width:0}x{bottom.layout.height:0}");
            Assert.That(tech.layout.width, Is.GreaterThanOrEqualTo(bottom.layout.width - 2), "U11: across the panel's full width");
            Assert.That(tech.layout.height, Is.LessThanOrEqualTo(tech.resolvedStyle.fontSize * 2.9f), "U11: 1–2 lines");

            // ---- U15: Quidditch World Cup opens a no-op "planned" screen (no data look-up, no play modes).
            Ui.PickGame("hpqpc");
            yield return Frames(3);
            Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPlannedPage));
            Assert.That(Ui.Root.Q("launcher-planned"), Is.Not.Null);
            Assert.That(Ui.Root.Q("launcher-single"), Is.Null);
            Assert.That(Ui.Root.Q("launcher-title"), Is.Not.Null, "no logo in the data: the title instead");
            Assert.That(bottom.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "U10: no bottom panel in a game's screen");
            Note($"U15 hpqpc: page {Ui.CurrentPage}, cover {(Ui.Root.Q("launcher-cover") != null)}");
            yield return Frames(30);   // the owner's crash came after the screen opened: let it run

            // ---- U13: Esc and the right mouse button leave a game's screen (no focused element needed).
            using (new BackgroundInputScope())
            {
                // Devices added after the focus rule is relaxed (an unfocused batch editor disables new devices otherwise).
                var kb = InputSystem.AddDevice<Keyboard>("u3_keyboard");
                var mouse = InputSystem.AddDevice<Mouse>("u3_mouse");
                _devices.Add(kb); _devices.Add(mouse);
                InputSystem.EnableDevice(kb); InputSystem.EnableDevice(mouse);
                kb.MakeCurrent(); mouse.MakeCurrent();
                Ui.Root.focusController?.focusedElement?.Blur();
                yield return Frames(2);
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Escape));
                yield return null;
                Note($"U13 Esc queued: pressed {kb.escapeKey.isPressed}, current {Keyboard.current?.name}, menu {Ui.MenuVisible}, page {Ui.CurrentPage}, frame {Time.frameCount}");
                yield return Frames(1);
                InputSystem.QueueStateEvent(kb, new KeyboardState());
                yield return Frames(2);
                Note($"U13 Esc: page {Ui.CurrentPage}");
                Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "U13: Esc leaves the planned screen");
                Ui.PickGame("hp1ps2");
                yield return Frames(3);
                Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPlannedPage), "PS2: planned too");
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                yield return Frames(2);
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return Frames(2);
                Note($"U13 right mouse: page {Ui.CurrentPage}");
                Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "U13: the right mouse button leaves it");
                if (hp1)
                {
                    Ui.PickGame("hp1pc");
                    yield return Frames(2);
                    Ui.ShowStart("hp1pc", 1);
                    yield return Frames(2);
                    InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Escape));
                    yield return Frames(2);
                    InputSystem.QueueStateEvent(kb, new KeyboardState());
                    yield return Frames(2);
                    Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage), "U13: Esc goes back one screen (UI2: a mode's screen → the mode choice)");
                    Assert.That(Ui.LauncherGame, Is.EqualTo("hp1pc"));
                    InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Escape));
                    yield return Frames(2);
                    InputSystem.QueueStateEvent(kb, new KeyboardState());
                    yield return Frames(2);
                    Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "U13: Esc again: the mode choice → the grid");
                    Ui.ShowGameModes("hp1pc");
                    yield return Frames(2);
                    InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                    yield return Frames(2);
                    InputSystem.QueueStateEvent(mouse, new MouseState());
                    yield return Frames(2);
                    Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "U13: right mouse button → the grid");
                }
            }

            if (!hp1) { Note("HP1 data missing: the rest skipped"); Assert.Ignore("HP1 data not present"); yield break; }

            // ---- U7/U12/U14: HP1's start screen: logo (whole lettering) and cover, no title art, no explanatory lines.
            Ui.ShowStart("hp1pc", 1);
            yield return Frames(4);
            Assert.That(Ui.Root.Q("launcher-titleart"), Is.Null, "U7: no title art");
            Assert.That(Ui.Root.Q("launcher-gamelogo"), Is.Not.Null, "U7: the logo");
            Assert.That(Ui.Root.Q("launcher-cover"), Is.Not.Null, "U14: the box cover");
            Assert.That(Ui.Root.Q("launcher-title"), Is.Null, "U14: no title line under a logo");
            Assert.That(Ui.Root.Q("launcher-replaced-note"), Is.Null, "U14: no 'replaces the main menu' line");
            Assert.That(Ui.Root.Q<Button>("launcher-newgame").Query<Label>().ToList().Count, Is.EqualTo(1), "U14: New game without an explanatory line");
            Assert.That(bottom.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "U10");
            var coverImg = Ui.Root.Q<Image>("launcher-cover");
            Note($"U14 hp1 cover {coverImg.image.name} {coverImg.image.width}x{coverImg.image.height}");
            var logoTex = _app.Games.Logo("hp1pc")[0];
            var px = logoTex.GetPixels32();
            int w = logoTex.width, edgeGold = 0, gold = 0;
            for (int y = 0; y < logoTex.height; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = px[y * w + x];
                    bool g = c.r > 120 && c.r - c.b > 40;
                    if (!g) continue;
                    gold++;
                    if (y < 12 || y >= logoTex.height - 12 || x < 12 || x >= w - 12) edgeGold++;
                }
            Note($"U12 hp1 logo {logoTex.width}x{logoTex.height}: gold {gold}, gold at the faded edges {edgeGold}");
            Assert.That(gold, Is.GreaterThan(1000));
            Assert.That(edgeGold, Is.EqualTo(0), "U12: the lettering is inside the logo's soft edge (not cropped)");

            // ---- U9: the entered game's music stays the launcher's (checked by state: muted).
            if (hp2)
            {
                Ui.PickGame("hp2pc");
                yield return Until(() => Ui.LauncherMusicPlaying == "hp2pc:sm_dia_Ambient02_01.ogg", 20f);
                Assert.That(Ui.LauncherMenuMusicGame, Is.EqualTo("hp2pc"));
                Ui.Back();   // the grid; the last played game is still HP1
                yield return Frames(30);
                Note($"U9 after HP2 → grid: last played {set.LastPlayedGame}, song {Ui.LauncherMusicSong}, playing {Ui.LauncherMusicPlaying}");
                Assert.That(Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
                Assert.That(Ui.LauncherMusicSong, Is.EqualTo("hp2pc:sm_dia_Ambient02_01.ogg"), "U9: HP2's music stays on the grid");
                Ui.ShowSettings(() => Ui.ShowLauncher());
                yield return Frames(10);
                Assert.That(Ui.LauncherMusicSong, Is.EqualTo("hp2pc:sm_dia_Ambient02_01.ogg"), "U9: and in the settings");
                Ui.ShowLauncher();
                Ui.PickGame("hpqpc");   // a game without menu music keeps the current song
                yield return Frames(30);
                Assert.That(Ui.LauncherMusicSong, Is.EqualTo("hp2pc:sm_dia_Ambient02_01.ogg"), "U9: Quidditch World Cup has no music: HP2's continues");
                Ui.ShowLauncher();
                Ui.PickGame("hp1ps1");   // another game: its (PC title's) music from now on
                yield return Until(() => Ui.LauncherMusicPlaying == "hp1pc:Engine.JS_HP_Title_Screen_v2", 20f);
                Ui.ShowLauncher();
                yield return Frames(30);
                Assert.That(Ui.LauncherMusicPlaying, Is.EqualTo("hp1pc:Engine.JS_HP_Title_Screen_v2"), "U9: HP1's after entering the HP1 PS1 screen");
            }

            // ---- captures at three window shapes (UI rendered to a texture; no window, muted).
            foreach (var (cw, ch) in new[] { (1280, 720), (2560, 1080), (1024, 768) })
            {
                yield return Capture("grid", cw, ch, () => Ui.ShowLauncher());
                yield return Capture("hp1_start", cw, ch, () => Ui.ShowStart("hp1pc", 1));
                if (hp2) yield return Capture("hp2_online", cw, ch, () => Ui.ShowStart("hp2pc", 0));
                if (GameContentSource.SharedHp3 != null) yield return Capture("hp3_start", cw, ch, () => Ui.ShowStart("hp3pc", 1));
                yield return Capture("hp1ps1_modes", cw, ch, () => Ui.ShowGameModes("hp1ps1"));
                yield return Capture("hpq_planned", cw, ch, () => Ui.ShowPlanned("hpqpc"));
            }
        }
    }
}
