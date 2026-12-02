using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H2.14 (docs/milestones/H2.14.md): the Wizard Card challenge (Ch6WizardCard) from our level select in Unity, muted
    /// (editor test, capture mode, no window). The level overlay lists it; its button starts the map with the story's values
    /// (GState170 from the Grand Staircase, the spells the lessons have taught: Hp2Simulation.StoryTravelFor /
    /// StorySpellsFor); after the arrival scene Harry has control in the card gallery hall, walks (scripted input) into the
    /// corridor and the gold-card timer starts; the HUD draws the timer bar.
    ///   Unity -batchmode -mute -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2WizardCard
    /// Evidence: work\logs\unity\hp2extras\ch6\.
    /// </summary>
    public sealed class Hp2WizardCardPlayModeTests
    {
        GameApp _app;
        readonly StringBuilder _log = new StringBuilder();
        readonly List<string> _errors = new List<string>();

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2extras", "ch6");
            Directory.CreateDirectory(d);
            return d;
        }

        void OnLog(string msg, string st, LogType type) { if (type == LogType.Exception || type == LogType.Error) lock (_errors) _errors.Add(msg); }

        [SetUp] public void SetUp() => Application.logMessageReceived += OnLog;

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            File.WriteAllText(Path.Combine(Dir(), "run.log"), _log.ToString());
            _log.Clear();
            _errors.Clear();
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            DestroySettings();
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[Hp2WizardCard] " + s); }

        static void Submit(VisualElement b)
        {
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Ch6_FromLevelSelect_StoryValues_TimerStarts()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            _app = new GameObject("hp2extras ch6 app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            yield return Frames(3);
            Assert.That(GameUi.LevelCatalog("hp2pc").Any(e => e.Map == "Ch6WizardCard"), "the level select lists the Wizard Card challenge");
            _app.Ui.LevelGame = "hp2pc";
            _app.Ui.ShowLevels(() => { }, 1, false);
            yield return Frames(2);
            var button = _app.Ui.Root.Q<Button>("level-Ch6WizardCard");
            Assert.That(button, Is.Not.Null, "the overlay's Ch6WizardCard button");
            Submit(button);
            yield return Until(() => _app.Session?.Hp2Sim != null && _app.Session.Sim.Tick > 2, 120f);
            var s = _app.Session;
            Assert.That(s?.Hp2Sim, Is.Not.Null, s?.Message);
            var w = s.Hp2Sim.World;
            var h = s.Hp2Sim.Host.PawnOf(0) as harry;
            Note($"map {w.LevelId} gstate {h?.CurrentGameState} spells {string.Join(" ", h.SpellBook.Where(t => t != null).Select(t => t.Name))}");
            Assert.That(w.LevelId, Is.EqualTo("Ch6WizardCard").IgnoreCase);
            Assert.That(h.CurrentGameState, Is.EqualTo("GSTATE170").IgnoreCase, "the story state");
            foreach (var sp in new[] { typeof(spellRictusempra), typeof(spellDiffindo), typeof(spellSpongify), typeof(spellFlipendo), typeof(spellLumos), typeof(spellAlohomora) })
                Assert.That(h.SpellBook, Does.Contain(sp), sp.Name);

            // after the arrival scene: walk (scripted input on the walking axis) from the gallery hall into the corridor
            s.AutoSkipHp2 = true;
            s.Runner.AutoRun = false;
            var route = new[] { new Vector(-512, 2992, 0), new Vector(-320, 3152, 0), new Vector(-16, 3296, 0), new Vector(416, 3088, 0), new Vector(576, 2896, 0),
                                new Vector(656, 2688, 0), new Vector(656, 2400, 0), new Vector(528, 2144, 0), new Vector(32, 1600, 0), new Vector(0, 1312, 0), new Vector(0, 960, 0) };
            int wp = 0;
            var timer = w.FindActor("GoldCardTimerManager0");
            s.Options.ScriptedInput = (tick, slot) =>
            {
                if (slot != 0 || h.GetStateName().ToString() != "PlayerWalking" || h.CutNotifyActor != null || wp >= route.Length) return PlayerInputFrame.Neutral;
                var to = route[wp];
                float dx = to.X - h.Location.X, dy = to.Y - h.Location.Y;
                if (dx * dx + dy * dy < 40 * 40) { wp++; return PlayerInputFrame.Neutral; }
                int want = (int)(Mathf.Atan2(dy, dx) * 32768f / Mathf.PI);
                int cam = h.Cam != null ? h.Cam.Rotation.Yaw : h.Rotation.Yaw;
                int err = (short)(want - cam);
                return new PlayerInputFrame { MouseX = Mathf.Clamp(err / 150f, -60f, 60f), aForward = Math.Abs((short)(want - h.Rotation.Yaw)) < 3000 ? 1f : 0.15f };
            };
            for (int t = 0; t < 2400 && timer.GetStateName().ToString() != "CountingDown"; t++)
            {
                s.Runner.StepOnce();
                if (t % 4 == 0) yield return null;
            }
            Note($"tick {s.Sim.Tick} harry ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) waypoint {wp} timer {timer.GetStateName()}");
            Assert.That(timer.GetStateName().ToString(), Is.EqualTo("CountingDown"), "the gold-card timer starts in the corridor");
            for (int t = 0; t < 30; t++) { s.Runner.StepOnce(); if (t % 4 == 0) yield return null; }
            yield return Frames(3);
            try { _app.Shot(Path.Combine(Dir(), "timer.png")); } catch (Exception e) { Note("shot failed " + e.Message); }
            Assert.That(s.Hp2Sim.StepErrors, Is.EqualTo(0));
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }
    }
}
