using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// HP2 Quidditch in Unity (H2.12): the Quidditch map loaded directly (match 0, against Hufflepuff). The intro scenes
    /// are skipped (the cut-scene skip key held), Director StartGame starts play: the broom Harry tracks the Snitch, the
    /// HUD shows the Snitch bar and the score crests, the Bludgers seek him; the Hufflepuff Seeker catches the Snitch in
    /// the end (no input) — GameLost. Screenshots and a log to work\logs\unity\hp2quid\quidditch\. Needs the HP2 install.
    /// No sound (tests auto-muted).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Quidditch
    /// </summary>
    public sealed class Hp2QuidditchPlayModeTests
    {
        const int W = 1280, H = 720;
        GameSession _s;
        GameUi _ui;
        readonly StringBuilder _log = new StringBuilder();
        readonly List<string> _errors = new List<string>();
        Application.LogCallback _onLog;
        string _dir;

        static string OutDir(string name)
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2quid", name);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        Hp2Simulation Sim => _s?.Hp2Sim;
        BroomHarry Harry => Sim?.Host.PawnOf(0) as BroomHarry;
        QuidditchDirector Director => Sim?.World.Actors.OfType<QuidditchDirector>().FirstOrDefault(a => !a.bDeleteMe);

        void Note(string what)
        {
            var h = Harry;
            var d = Director;
            string line = $"{_s.Sim.Tick},{what},harry {h?.GetStateName()} anim {h?.AnimSequence} phys {h?.Physics} look {h?.LookForTarget?.ObjectName} " +
                          $"cam {h?.Cam?.GetStateName()},director {d?.GetStateName()} progress {d?.fProgressPercent:0.0} score {d?.GryffScore}-{d?.OpponentScore},cut {Sim?.InCutScene(0)}";
            _log.AppendLine(line);
            Debug.Log("[Hp2Quidditch] " + line);
        }

        void Shot(string name)
        {
            _s.Runner.ResetInterpolation();
            var png = _s.CapturePng(_ui.UiTexture);
            File.WriteAllBytes(Path.Combine(_dir, $"{name}_t{_s.Sim.Tick}.png"), png);
            Note("shot " + name);
        }

        [TearDown]
        public void TearDown()
        {
            if (_onLog != null) Application.logMessageReceived -= _onLog;
            _onLog = null;
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, "quidditch.log"), _log.ToString());
            if (_ui != null) UnityEngine.Object.Destroy(_ui.gameObject);
            if (_s != null) UnityEngine.Object.Destroy(_s.gameObject);
            _ui = null; _s = null;
            foreach (var dv in InputSystem.devices.Where(dv => dv.name.StartsWith("hp2quid")).ToList()) InputSystem.RemoveDevice(dv);
            DestroySettings();
            _log.Clear();
            _errors.Clear();
        }

        /// <summary>
        /// Quidditch match 0: play starts (QuidditchDirector.GamePlay, Harry tracking the Snitch on the Quidditch camera,
        /// the Snitch bar and score board registered with the HUD, the score race running), the Seeker pursues and catches
        /// (GameLost); captures of the flight and the HUD. No exceptions, no tick errors.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Quidditch_MatchPlaysToTheCatch()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            _dir = OutDir("quidditch");
            TempSettings();
            _onLog = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) _errors.Add(msg); };
            Application.logMessageReceived += _onLog;
            var pad = InputSystem.AddDevice<Gamepad>("hp2quid0");
            var opt = new SessionOptions
            {
                Map = "Quidditch", Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                // The intro scenes skipped (HP2's Enter, held from tick 30).
                ScriptedInput = (tick, slot) =>
                {
                    if (slot != 0 || tick < 30 || tick > 1500) return PlayerInputFrame.Neutral;
                    return new PlayerInputFrame { Buttons = PlayerButtons.SkipCutScene };
                },
            };
            _s = GameSession.Create(opt);
            Assert.That(_s.Hp2Sim, Is.Not.Null, _s.Message);
            _s.Runner.AutoRun = false;
            _s.AutoSaves = false;
            _ui = GameUi.Create(null, true, W, H);
            _ui.DebugOverlay = false;
            _ui.AttachSession(_s);
            yield return Frames(3);
            Note("start");

            int play = -1, tracking = -1, quidCam = -1, bar = -1, board = -1, lost = -1, pursue = -1, firstGoal = -1;
            var directorStates = new HashSet<string>();
            var shots = new Dictionary<int, string> { [20] = "intro" };
            for (int k = 0; k < 4400 && lost < 0; k++)
            {
                _s.Runner.StepOnce();
                int tick = _s.Sim.Tick;
                var h = Harry;
                var d = Director;
                if (d != null)
                {
                    directorStates.Add(d.GetStateName().ToString());
                    if (play < 0 && d.IsInState("GamePlay")) { play = tick; shots[k + 120] = "play"; shots[k + 600] = "play_later"; }
                    if (firstGoal < 0 && d.OpponentScore > 0) firstGoal = tick;
                    if (lost < 0 && d.IsInState("GameLost")) { lost = tick; }
                    var hud = h?.myHUD as HPHud;
                    if (bar < 0 && hud?.managerQuidditchBar != null) bar = tick;
                    if (board < 0 && hud?.managerQuidScore != null) board = tick;
                }
                if (h != null)
                {
                    if (tracking < 0 && h.LookForTarget is Snitch) tracking = tick;
                    if (quidCam < 0 && h.Cam != null && h.Cam.IsInState("StateQuidditchCam")) quidCam = tick;
                }
                if (pursue < 0 && Sim.World.Actors.OfType<Seeker>().Any(sk => !sk.bDeleteMe && sk.IsInState("Pursue"))) pursue = tick;
                if (shots.TryGetValue(k, out var name)) { yield return Frames(2); Shot(name); }
                else if (k % 8 == 0) yield return null;
                if (k % 300 == 0) Note("run");
            }
            yield return Frames(2);
            Shot("end");
            Note($"play {play}, tracking {tracking}, Quidditch camera {quidCam}, Snitch bar {bar}, score board {board}, first goal {firstGoal}, Seeker pursues {pursue}, " +
                 $"lost {lost}; director states {string.Join(" ", directorStates)}; step errors {Sim.StepErrors}");
            Assert.That(play, Is.GreaterThan(0), "Director StartGame → GamePlay");
            Assert.That(tracking, Is.GreaterThanOrEqualTo(play), "Harry tracks the Snitch");
            Assert.That(quidCam, Is.GreaterThan(0), "the Quidditch camera");
            Assert.That(bar, Is.GreaterThan(0), "the Snitch bar registered with the HUD");
            Assert.That(board, Is.GreaterThan(0), "the score board registered with the HUD");
            Assert.That(firstGoal, Is.GreaterThan(play), "the score race runs");
            Assert.That(pursue, Is.GreaterThan(play), "the Seeker pursues the Snitch");
            Assert.That(lost, Is.GreaterThan(pursue), "the Seeker catches the Snitch (no input): GameLost");
            Assert.That(Sim.StepErrors, Is.EqualTo(0), "no tick exceptions");
            Assert.That(_errors, Is.Empty, "no errors logged: " + string.Join(" | ", _errors.Take(5)));
        }
    }
}
