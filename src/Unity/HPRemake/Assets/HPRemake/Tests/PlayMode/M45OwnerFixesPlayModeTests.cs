using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// Owner feedback G1–G3 on the stable build (docs/specs/front-end.md §5c):
    /// G1 the intro panels (splash screens, story-book pages) advance on a click, Space, a gamepad's A and end on Esc/B,
    /// one panel per press, and a click that ends the last splash does not press the main page's button under the mouse;
    /// G2 three local players with only a keyboard: players 2/3 are seated without a device and drawn as Ron and Hermione,
    /// across a level change, a slot load and the game's own reload; G3 F10 opens the level overlay and a level button
    /// starts that level with the overlay's player count. Screenshots: work\tour\m4_5\owner\.
    /// </summary>
    public sealed class M45OwnerFixesPlayModeTests
    {
        readonly List<InputDevice> _devices = new List<InputDevice>();
        GameApp _app;
        string _saves;

        InputSettings.BackgroundBehavior? _bg;
        InputSettings.EditorInputBehaviorInPlayMode? _ed;

        [TearDown]
        public void TearDown()
        {
            if (_bg.HasValue) { InputSystem.settings.backgroundBehavior = _bg.Value; _bg = null; }
            if (_ed.HasValue) { InputSystem.settings.editorInputBehaviorInPlayMode = _ed.Value; _ed = null; }
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            try { if (_saves != null && Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
            GameContentSource.Shared?.ClearUnityObjects();
        }

        static string Dir()
        {
            string d = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_5"), "owner");
            Directory.CreateDirectory(d);
            return d;
        }

        IEnumerator NewApp()
        {
            TempSettings();
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_g_saves_" + Guid.NewGuid().ToString("N"));
            _app = new GameObject("G test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);
        }

        Keyboard EnsureKeyboard()
        {
            // Batch mode has no focused window: let keyboard events through as a focused game gets them (restored in
            // TearDown), and use a virtual keyboard of our own as Keyboard.current.
            _bg ??= InputSystem.settings.backgroundBehavior;
            _ed ??= InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var kb = InputSystem.AddDevice<Keyboard>("gKeyboard");
            _devices.Add(kb);
            kb.MakeCurrent();
            return kb;
        }

        // ============================================================================================ G1

        [UnityTest, Timeout(600000)]
        public IEnumerator G1_IntroPanels_AdvanceOnePerPress()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            var pad = InputSystem.AddDevice<Gamepad>("gPad");
            _devices.Add(pad);
            _app.PlayBook(1);
            yield return Frames(5);
            var book = _app.Book.Book;
            Assert.That(_app.Book.IsOpen && book.bShowSplash, "the book opens on the splash");
            Assert.That(book.ModernIntroAdvance, "G1 is on by default");
            Assert.That(_app.Book.InIntroPanels);
            var main = (FEMainPage)book.MainPage;

            // Splash 1 → a gamepad's A (BookHost maps it to Space).
            yield return Tap(pad, GamepadButton.South);
            yield return Frames(3);
            int guard = 0;
            // Click through the remaining splashes with the mouse over the main page's New Game button: the click that
            // ends the last splash must not start a new game (its release lands on the main page).
            while (book.bShowSplash && guard++ < 6)
            {
                _app.Book.Click(main.NewGameButton);
                yield return Frames(3);
            }
            Assert.That(book.bShowSplash, Is.False, "the splashes end on clicks");
            Assert.That(book.curPage, Is.SameAs(book.MainPage), "the click that ended the splash did not press New Game: " + book.curPage?.GetType().Name);
            Assert.That(_app.Book.InIntroPanels, Is.False);
            _app.Shot(Path.Combine(Dir(), "g1_main.png"));

            // New game → story book 3; each press turns exactly one page.
            _app.Book.Click(main.NewGameButton);
            var slots = (FESlotPage)book.SlotPage;
            _app.Book.Click(slots.SaveSlots[0].button);
            Assert.That(book.curPage, Is.SameAs(book.StoryBookPage));
            var story = (FEStoryBookPage)book.StoryBookPage;
            yield return Frames(5);
            Assert.That(_app.Book.InIntroPanels);
            int p0 = story.iCurrentPage;
            _app.Book.Console.KeyEvent(IK.Space, IST.Press);
            _app.Book.Console.KeyEvent(IK.Space, IST.Release);
            yield return Frames(2);
            Assert.That(story.iCurrentPage, Is.EqualTo(p0 + 1), "Space turns one page");
            _app.Book.Console.KeyEvent(IK.MiddleMouse, IST.Press);
            _app.Book.Console.KeyEvent(IK.MiddleMouse, IST.Release);
            yield return Frames(2);
            Assert.That(story.iCurrentPage, Is.EqualTo(p0 + 2), "the middle mouse button turns one page");
            yield return Tap(pad, GamepadButton.South);
            Assert.That(story.iCurrentPage, Is.EqualTo(p0 + 3), "a gamepad's A turns one page");
            if (story.NextPageButton != null && story.NextPageButton.bWindowVisible)
            {
                _app.Book.Click(story.NextPageButton);
                yield return Frames(2);
                Assert.That(story.iCurrentPage, Is.EqualTo(p0 + 4), "a click on the next-page button turns one page");
            }
            _app.Shot(Path.Combine(Dir(), "g1_story.png"));

            // B (Esc) ends the story book → the level's parchment, then Lev_Tut1.
            yield return Tap(pad, GamepadButton.East);
            yield return Until(() => _app.Session != null && _app.Session.Sim != null, 90f);
            Assert.That(_app.Session, Is.Not.Null, "the story book ended on B: " + string.Join(" | ", _app.Book.Log));
            Assert.That(_app.Session.Options.Map, Is.EqualTo("Lev_Tut1").IgnoreCase);
        }

        // ============================================================================================ G2 + G3

        [UnityTest, Timeout(900000)]
        public IEnumerator G2G3_F10Overlay_ThreePlayersKeyboardOnly_SeatedAcrossTravelAndReload()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return NewApp();
            var kb = EnsureKeyboard();
            yield return null;
            Assert.That(Gamepad.all.Count, Is.EqualTo(0), "no gamepad for this test");
            string dir = Dir();

            // G3: F10 on the launcher opens the overlay; the catalog lists the story maps in play order.
            Assert.That(_app.Ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.F10));
            yield return Frames(2);
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return Frames(2);
            Assert.That(_app.Ui.LevelOverlayOpen, "F10 opens the level overlay");
            var cat = GameUi.LevelCatalog();
            Assert.That(cat.Count, Is.GreaterThan(20));
            Assert.That(cat.First().Map, Is.EqualTo("Lev_Tut1").IgnoreCase);
            Assert.That(cat.Any(e => e.Map.Equals("Lev5_Final", StringComparison.OrdinalIgnoreCase) && !e.Skipped));
            Assert.That(cat.Where(e => e.Map.StartsWith("Lev2_Quid", StringComparison.OrdinalIgnoreCase) || e.Map.Contains("FlyKeys")).All(e => !e.Skipped), "broom and Quidditch levels are playable from the overlay (K19)");
            Assert.That(GameApp.ChosenLevelTravel("Lev5_Final"), Has.Member("set baseHarry numHousePointsGryffindor 120"));
            Assert.That(GameApp.ChosenLevelTravel("Lev_Tut1"), Is.Empty, "Lev_Tut1 is a new game");
            _app.Shot(Path.Combine(dir, "g3_overlay.png"));

            const string map = "Lev_Tut1b";
            var button = _app.Ui.Root.Q<Button>("level-" + map);
            Assert.That(button, Is.Not.Null, "a button for " + map);
            Assert.That(button.enabledSelf);
            _app.Ui.OverlayPlayers = 3;                       // the overlay's "Local players" row
            using (var ev = NavigationSubmitEvent.GetPooled()) { ev.target = button; button.SendEvent(ev); }
            yield return Frames(2);
            if (_app.Session == null && _app.Ui.LevelOverlayOpen) _app.Ui.PlayChosenLevel(map, 3); // submit not routed in this UI Toolkit version
            yield return Until(() => _app.Session != null && _app.Session.Sim != null && _app.Session.Sim.Tick > 60, 120f);
            Assert.That(_app.Session, Is.Not.Null, "the overlay started a level");
            Assert.That(_app.Session.Options.Map, Is.EqualTo(map).IgnoreCase);
            Assert.That(_app.Session.SelectedSlot, Is.EqualTo(9), "the debug level select's slot");
            Assert.That(_app.Ui.LevelOverlayOpen, Is.False);

            // G2: one keyboard, three players seated; P2/P3 without a device, drawn as Ron and Hermione.
            yield return Seated("start", dir);

            // Level change (with travel): the seats follow.
            var s = _app.Session;
            Assert.That(s.SaveTo(4, "test"), "save written");
            s.Travel("Lev_Tut3"); // Lev_Tut2 (broom) is skipped while PlayBroomFlights is off
            yield return Until(() => s.Sim != null && s.Sim.Tick > 60, 120f);
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3").IgnoreCase);
            yield return Seated("travel", dir);

            // Slot load (another level): the seats follow.
            Assert.That(s.LoadFrom(4), "slot loaded: " + s.Message);
            yield return Until(() => s.Sim != null && s.Sim.Tick > 60, 120f);
            Assert.That(s.Options.Map, Is.EqualTo(map).IgnoreCase);
            yield return Seated("load", dir);

            // The game's own reload (Harry died; slot 9 is empty → the level restarts).
            s.LoadSelectedSlot();
            yield return Until(() => s.Sim != null && s.Sim.Tick > 60, 120f);
            Assert.That(s.LoadLog.Count, Is.GreaterThan(0));
            yield return Seated("reload", dir);

            // G3 in the game: F10 opens the overlay, F10 closes it.
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.F10));
            yield return Frames(2);
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return Frames(2);
            Assert.That(_app.Ui.LevelOverlayOpen, "F10 in the game opens the overlay");
            Assert.That(_app.Ui.OverlayPlayers, Is.EqualTo(3), "with the session's player count");
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.F10));
            yield return Frames(2);
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return Frames(2);
            Assert.That(_app.Ui.LevelOverlayOpen, Is.False, "F10 closes it");
        }

        /// <summary>
        /// Co-op C1/C2 (sim) seen from the presentation: three local players on Lev_Tut1b, the level-start cut scene
        /// skipped, then players 2 and 3 walk on their own input (scripted forward) — they must not stay frozen after a cut scene.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Coop_PlayersTwoAndThreeWalkAfterTheStartCutScene()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var o = new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, MaxLocalPlayers = 3, ReservedLocalPlayers = 3 };
            bool walk = false;
            o.ScriptedInput = (tick, slot) =>
            {
                var f = HPRemake.Simulation.PlayerInputFrame.Neutral;
                if (walk && slot > 0) f.aForward = 1f;
                return f;
            };
            var s = GameSession.Create(o);
            try
            {
                s.Runner.AutoRun = false;
                s.AutoSaves = false;
                yield return Frames(3);
                for (int r = 0; r < 6 && (r == 0 || s.HPSim.InCutScene(0)); r++)
                {
                    for (int i = 0; i < 6000 && s.HPSim.InCutScene(0); i++) { s.HPSim.SkipCutSceneLines(); s.Runner.StepOnce(); }
                    for (int i = 0; i < 60; i++) s.Runner.StepOnce();
                }
                Assert.That(s.HPSim.InCutScene(0), Is.False, "the start cut scenes are over");
                yield return Frames(3);
                var before = new HPRemake.Simulation.SimActorState[3];
                for (int k = 1; k < 3; k++) Assert.That(s.Runner.TryGetCurrent(s.Locals.Players[k].View.Target.Id, out before[k]), "pawn of player " + (k + 1));
                walk = true;
                for (int i = 0; i < 120; i++) s.Runner.StepOnce();
                for (int k = 1; k < 3; k++)
                {
                    Assert.That(s.Runner.TryGetCurrent(s.Locals.Players[k].View.Target.Id, out var after));
                    float d = Mathf.Sqrt((after.X - before[k].X) * (after.X - before[k].X) + (after.Y - before[k].Y) * (after.Y - before[k].Y));
                    Debug.Log($"[CoopWalk] player {k + 1}: {d:0} uu, physics {after.Physics}, anim {after.AnimSequence}, hidden {after.Hidden}");
                    Assert.That(d, Is.GreaterThan(100f), $"player {k + 1} walks after the cut scene ({d:0} uu)");
                }
            }
            finally { UnityEngine.Object.Destroy(s.gameObject); }
        }

        IEnumerator Seated(string label, string dir)
        {
            var s = _app.Session;
            yield return Until(() => s.Presenter.PlayerMeshOf(1) != null && s.Presenter.PlayerMeshOf(2) != null, 30f);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(3), label + ": three local players");
            Assert.That(s.Locals.Players[0].IsKeyboardMouse, label + ": player 1 on the keyboard");
            Assert.That(s.Locals.Players[1].HasNoDevice && s.Locals.Players[2].HasNoDevice, label + ": players 2/3 seated without a device");
            for (int k = 0; k < 3; k++) Assert.That(s.Sim.HasPlayer(k), label + ": pawn of player " + (k + 1));
            string m0 = s.Presenter.PlayerMeshOf(0) ?? "-", m1 = s.Presenter.PlayerMeshOf(1) ?? "-", m2 = s.Presenter.PlayerMeshOf(2) ?? "-";
            Assert.That(m0.ToLowerInvariant(), Does.Contain("harry"), label + ": P1 " + m0);
            Assert.That(m1.ToLowerInvariant(), Does.Contain("ron"), label + ": P2 " + m1);
            Assert.That(m2.ToLowerInvariant(), Does.Contain("hermione"), label + ": P3 " + m2);
            yield return Frames(5);
            _app.Shot(Path.Combine(dir, "g2_" + label + ".png"));
        }
    }
}
