using System;
using System.Collections;
using System.IO;
using System.Linq;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.13 (hp1final, docs/milestones/M4.13.md): checks of owner feedback items that were fixed without a test — K11
    /// (Lev_Tut1b's Flipendo-challenge cauldrons drawn before they move) and K14 (the pause book halts the game's music).
    /// Muted (AudioMuteSetUp), capture mode. Screenshots: &lt;repo&gt;\work\logs\unity\m413\.
    /// </summary>
    public sealed class M413FeedbackPlayModeTests
    {
        static string OutDir()
        {
            string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
            string dir = Path.Combine(work, "logs", "unity", "m413");
            Directory.CreateDirectory(dir);
            return dir;
        }

        InputSettings.BackgroundBehavior _bg;
        InputSettings.EditorInputBehaviorInPlayMode _ed;
        Keyboard _kb;
        GameApp _app;
        GameSession _session;
        string _saves;

        [SetUp]
        public void SetUp()
        {
            _bg = InputSystem.settings.backgroundBehavior;
            _ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _kb = InputSystem.AddDevice<Keyboard>("m413kb");
            _kb.MakeCurrent();
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_m413_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            if (_session != null) { UnityEngine.Object.Destroy(_session.gameObject); _session = null; }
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

        /// <summary>
        /// K14 (owner 2026-11-13): Esc in a level opens the book's report page over the game; the game's music is suspended
        /// (not playing) while the book is open, and plays again after Esc returns to the game.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator K14_PauseBookHaltsTheGameMusic()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            _app = new GameObject("M413 test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);
            _app.StartChosenLevel("Lev_Tut1", 1);
            yield return Until(() => _app.Session?.Audio?.Music != null && !string.IsNullOrEmpty(_app.Session.Audio.Music.CurrentSong), 90f);
            var s = _app.Session;
            Assert.That(s?.Audio?.Music, Is.Not.Null, "the level has a music player");
            var music = s.Audio.Music;
            Assert.That(music.CurrentSong, Is.Not.Null.And.Not.Empty, "the level's music started");
            Assert.That(music.Suspended, Is.False);
            // A batch-mode editor may run without an audio device: the source's playing state is checked only when it plays.
            bool audible = music.IsPlaying;
            string song = music.CurrentSong;
            yield return Press(Key.Escape);
            Assert.That(_app.Book.IsOpen, "Esc opens the book over the game");
            yield return Frames(5);
            Assert.That(music.Suspended, "the game's music is suspended under the book");
            Assert.That(music.IsPlaying, Is.False, "the game's music does not play under the book");
            _app.Shot(Path.Combine(OutDir(), "k14_book_open.png"));
            yield return Press(Key.Escape);
            yield return Frames(5);
            Assert.That(_app.Book.IsOpen, Is.False, "Esc returns to the game");
            Assert.That(music.Suspended, Is.False, "the suspension ends with the book");
            if (audible) Assert.That(music.IsPlaying, $"the game's music plays again (song {music.CurrentSong})");
            Assert.That(music.CurrentSong, Is.EqualTo(song), "the same song");
        }

        /// <summary>
        /// K11 (owner 2026-11-13): Lev_Tut1b's Flipendo-challenge cauldrons bronzecauldron1/5/8 stand with their centre
        /// just inside the floor's solid leaf; they are drawn from the start (before they are flipped), like the other
        /// cauldrons.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator K11_FlipendoChallengeCauldronsAreDrawnBeforeTheyMove()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var pad = InputSystem.AddDevice<Gamepad>("m413pad");
            try
            {
                _session = GameSession.Create(new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, JoinGamepads = new[] { pad }, CaptureMode = true });
                Assert.That(_session.HPSim, Is.Not.Null, _session.Message);
                _session.Runner.AutoRun = false;
                for (int i = 0; i < 30; i++) _session.Runner.StepOnce();
                _session.Runner.ResetInterpolation();
                yield return Frames(3);
                var cauldrons = _session.Runner.CurrentStates.Where(a => a.Name != null && a.Name.StartsWith("bronzecauldron", StringComparison.OrdinalIgnoreCase)).ToList();
                Debug.Log("[M413] K11 cauldrons: " + string.Join(", ", cauldrons.Select(a =>
                    $"{a.Name} ({a.X:0},{a.Y:0},{a.Z:0}) hidden={a.Hidden} drawn={_session.Presenter.VisualOf(a.Id)?.activeInHierarchy}")));
                Assert.That(cauldrons.Count, Is.GreaterThanOrEqualTo(3), "Lev_Tut1b's cauldrons");
                foreach (var name in new[] { "bronzecauldron1", "bronzecauldron5", "bronzecauldron8" })
                {
                    var a = cauldrons.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                    Assert.That(a.Name, Is.Not.Null, name + " is in the map");
                    Assert.That(a.Hidden, Is.False, name + " is not hidden by the simulation");
                    var go = _session.Presenter.VisualOf(a.Id);
                    Assert.That(go, Is.Not.Null, name + " has a visual");
                    Assert.That(go.activeInHierarchy, name + " is drawn before it moves (K11)");
                }
            }
            finally { if (pad != null && pad.added) InputSystem.RemoveDevice(pad); }
        }
    }
}
