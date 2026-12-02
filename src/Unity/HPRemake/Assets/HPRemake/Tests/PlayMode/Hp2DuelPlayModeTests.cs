using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HP.Sim.Engine;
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
    /// HP2 duel in Unity (H2.9): Duel01 loaded directly (as the launcher's -map). The level-load cut scene
    /// (120000Duel01LevelLoad: the bows, then "Trigger DuelTrigger") turns Harry's duel mode on (harry.TurnOnDuelingMode:
    /// bInDuelingMode, the HUD spell selector, the duel camera) and sends Duellist0 into stateStartDuel; then the opponent
    /// patrols sideways, charges and casts. Harry charges Rictusempra with the cast button (AltFire, the launcher's
    /// LeftMouse in golden duel01) held 60 ticks from tick 700 and casts on release. Screenshots and a log to
    /// work\logs\unity\hp2gold\duel01\. Needs the HP2 install. No sound (tests auto-muted).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Duel
    /// </summary>
    public sealed class Hp2DuelPlayModeTests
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2gold", name);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        Hp2Simulation Sim => _s?.Hp2Sim;
        harry Harry => Sim?.Host.PawnOf(0) as harry;

        void Note(string what)
        {
            var h = Harry;
            var d = Sim?.World.Actors.OfType<Duellist>().FirstOrDefault(a => !a.bDeleteMe);
            string line = $"{_s.Sim.Tick},{what},harry {h?.GetStateName()} anim {h?.AnimSequence} duel {h?.bInDuelingMode} spell {h?.CurrentDuelSpell} " +
                          $"selector {(h?.HudSpellSelector != null)} cam {h?.Cam?.GetStateName()} health {h?.GetHealthCount()},opponent {d?.GetStateName()} anim {d?.AnimSequence} health {d?.Health},cut {Sim?.InCutScene(0)}";
            _log.AppendLine(line);
            Debug.Log("[Hp2Duel] " + line);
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
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, "duel01.log"), _log.ToString());
            if (_ui != null) UnityEngine.Object.Destroy(_ui.gameObject);
            if (_s != null) UnityEngine.Object.Destroy(_s.gameObject);
            _ui = null; _s = null;
            foreach (var dv in InputSystem.devices.Where(dv => dv.name.StartsWith("hp2duel")).ToList()) InputSystem.RemoveDevice(dv);
            DestroySettings();
            _log.Clear();
            _errors.Clear();
        }

        /// <summary>
        /// Duel01 from the level-load scene for 1100 ticks: duel mode on (the DuelTrigger, ~tick 334), the HUD spell selector,
        /// the opponent leaves stateStartDuel (patrols, charges, casts), Harry's Rictusempra charged and cast; captures of the
        /// duel camera, Harry charging and the cast. No exceptions, no tick errors.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Duel01_DuelStartsAndHarryCasts()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            _dir = OutDir("duel01");
            TempSettings();
            _onLog = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) _errors.Add(msg); };
            Application.logMessageReceived += _onLog;
            var pad = InputSystem.AddDevice<Gamepad>("hp2duel0");
            const int castFrom = 700, castTo = 760;
            var opt = new SessionOptions
            {
                Map = "Duel01", Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                // Golden duel01: "f700 press LeftMouse / f760 release LeftMouse" (HP2's LeftMouse is the cast button, AltFire).
                ScriptedInput = (tick, slot) =>
                {
                    if (slot != 0 || tick < castFrom || tick >= castTo) return PlayerInputFrame.Neutral;
                    var f = new PlayerInputFrame { Buttons = PlayerButtons.AltFire };
                    if (tick == castFrom) f.Pressed = PlayerButtons.AltFire;
                    return f;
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

            int duelOn = -1, startDuel = -1, leftStartDuel = -1, selector = -1, duelCam = -1, harryCast = -1, opponentCast = -1;
            var opponentStates = new HashSet<string>();
            var harryStates = new HashSet<string>();
            var shots = new Dictionary<int, string> { [60] = "levelload_cut" };
            for (int k = 0; k < 1100; k++)
            {
                _s.Runner.StepOnce();
                int tick = _s.Sim.Tick;
                var h = Harry;
                var d = Sim.World.Actors.OfType<Duellist>().FirstOrDefault(a => !a.bDeleteMe);
                if (h != null)
                {
                    harryStates.Add(h.GetStateName().ToString());
                    if (duelOn < 0 && h.bInDuelingMode) { duelOn = tick; shots[k + 60] = "duel_camera"; }
                    if (selector < 0 && h.HudSpellSelector != null && !h.HudSpellSelector.bDeleteMe) selector = tick;
                    if (duelCam < 0 && h.Cam != null && string.Equals(h.Cam.GetStateName().ToString(), "StateDuelingCam", StringComparison.OrdinalIgnoreCase)) duelCam = tick;
                }
                if (d != null)
                {
                    string st = d.GetStateName().ToString();
                    opponentStates.Add(st);
                    if (startDuel < 0 && st == "stateStartDuel") startDuel = tick;
                    if (startDuel >= 0 && leftStartDuel < 0 && st != "stateStartDuel") leftStartDuel = tick;
                }
                foreach (var sp in Sim.World.Actors.OfType<baseSpell>())
                {
                    if (sp.bDeleteMe) continue;
                    if (harryCast < 0 && h != null && sp.Owner == h && tick >= castFrom) { harryCast = tick; Note($"Harry's spell {sp.ClassName}"); shots[k + 6] = "harry_cast"; }
                    if (opponentCast < 0 && d != null && sp.Owner == d) { opponentCast = tick; Note($"opponent's spell {sp.ClassName}"); }
                }
                if (tick == castFrom + 40) shots[k] = "harry_charging";
                if (shots.TryGetValue(k, out var name)) { yield return Frames(2); Shot(name); }
                else if (k % 4 == 0) yield return null;
                if (k % 100 == 0) Note("run");
            }
            Shot("end");
            Note($"duel mode on {duelOn}, opponent stateStartDuel {startDuel} → left {leftStartDuel}, selector {selector}, duel camera {duelCam}, " +
                 $"Harry cast {harryCast}, opponent cast {opponentCast}; opponent states {string.Join(" ", opponentStates)}; Harry states {string.Join(" ", harryStates)}; " +
                 $"step errors {Sim.StepErrors}");
            Assert.That(duelOn, Is.GreaterThan(0), "the DuelTrigger turns Harry's duel mode on");
            Assert.That(startDuel, Is.GreaterThan(0), "the opponent enters stateStartDuel");
            Assert.That(leftStartDuel, Is.GreaterThan(startDuel), "the opponent leaves stateStartDuel (patrols/casts)");
            Assert.That(selector, Is.GreaterThan(0), "the HUD spell selector exists in duel mode");
            Assert.That(harryCast, Is.GreaterThan(0), "Harry's duel spell cast on release");
            Assert.That(Sim.StepErrors, Is.EqualTo(0), "no tick exceptions");
            Assert.That(_errors, Is.Empty, "no errors logged: " + string.Join(" | ", _errors.Take(5)));
        }
    }
}
