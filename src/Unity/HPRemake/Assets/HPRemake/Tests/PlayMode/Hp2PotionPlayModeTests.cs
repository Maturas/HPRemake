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
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H2.9 potion mixing in the live session (GameSession → Hp2Simulation → presenter, HUD): golden hub_potion's set-up
    /// (Grandstaircase_hub in GSTATE050, two of each ingredient, Harry walks into CauldronMixing4) → Harry stirs, two
    /// Wiggenweld potions; the potion key (PlayerButtons.DrinkPotion) drinks one. Evidence in
    /// work\logs\unity\hp2_unity\potion\. Muted (editor tests), windowed, no cursor lock.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Potion
    /// </summary>
    public sealed class Hp2PotionPlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        Application.LogCallback _logErrors;

        [TearDown]
        public void TearDown()
        {
            if (_logErrors != null) Application.logMessageReceived -= _logErrors;
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "potion");
            Directory.CreateDirectory(d);
            return d;
        }

        [UnityTest, Timeout(1200000)]
        public IEnumerator Grandstaircase_MixAndDrink()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            var log = new StringBuilder();
            var errors = new List<string>();
            _logErrors = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };
            Application.logMessageReceived += _logErrors;
            var pad = InputSystem.AddDevice<Gamepad>("potionpad0");
            _devices.Add(pad);
            Func<int, PlayerInputFrame> input = null;
            var s = GameSession.Create(new SessionOptions
            {
                Map = "Grandstaircase_hub", Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true,
                CaptureWidth = W, CaptureHeight = H, JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                Hp2StoryValues = true,
                Hp2Travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE050", ["PreviousLevelName"] = "Entryhall_hub" },
                ScriptedInput = (tick, slot) => slot == 0 && input != null ? input(tick) : PlayerInputFrame.Neutral,
            });
            _cleanup.Add(s);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            s.AutoSaves = false;
            s.Audio.EventLog = new List<string>();
            var ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            _cleanup.Add(ui);
            yield return Frames(3);
            s.Runner.AutoRun = false;
            harry Harry() => s.Hp2Sim.Host.PawnOf(0) as harry;
            void Note(string m) { log.AppendLine($"{s.Sim.Tick}: {m}"); Debug.Log("[H2.9 potion] " + m); }
            void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), s.CapturePng(ui.UiTexture)); Note("shot " + name); }
            IEnumerator Step(int ticks, Action<int> each = null)
            {
                for (int k = 0; k < ticks; k++) { s.Runner.StepOnce(); each?.Invoke(s.Sim.Tick); if (k % 3 == 0) yield return null; }
            }

            int guard = 0;
            while (guard < 3000 && (Harry() == null || !Harry().IsInState("PlayerWalking") || Harry().bIsCaptured || s.Sim.Tick < 200)) { yield return Step(20); guard += 20; }
            var h = Harry();
            h.managerStatus.AddFMucus(2);
            h.managerStatus.AddWBark(2);
            // golden hub_potion: 100 north of CauldronMixing4, facing south, then forward
            Assert.That(h.XLevel.FarMoveActor(h, new Vector(76.6f, -2418f, 1338.5f)), "place Harry");
            var rot = new Rotator(0, 49152, 0);
            h.Rotation = rot; h.DesiredRotation = rot; h.ViewRotation = rot;
            if (h.Cam != null) h.Cam.rCurrRotation = h.Cam.rDestRotation = rot;
            int c = s.Sim.Tick;
            var states = new List<string>();
            input = t => { var f = new PlayerInputFrame(); if (t - c >= 20 && t - c < 80) f.aForward = 1f; return f; };
            yield return Step(700, t =>
            {
                string st = h.GetStateName().ToString();
                if (states.Count == 0 || states[states.Count - 1] != st) { states.Add(st); Note("harry " + st); }
            });
            Note($"potions {h.PotionsCount()}; bark {h.managerStatus.GetWBarkCount()}; mucus {h.managerStatus.GetFMucusCount()}");
            Assert.That(states, Does.Contain("statePotionMixingStir"), "Harry stirs the cauldron");
            Assert.That(h.PotionsCount(), Is.EqualTo(2), "two Wiggenweld potions");
            Assert.That(h.managerStatus.GetWBarkCount() + h.managerStatus.GetFMucusCount(), Is.EqualTo(0), "the ingredients are used up");
            yield return Step(10);
            s.Runner.ResetInterpolation();
            yield return Frames(3);
            Shot("potion_mixed");

            // drink: health down, the potion key
            h.managerStatus.AddHealth(-40);
            int before = h.GetHealthCount();
            c = s.Sim.Tick;
            input = t => { var f = new PlayerInputFrame(); if (t - c >= 5 && t - c < 12) { f.Buttons = PlayerButtons.DrinkPotion; if (t - c == 5) f.Pressed = PlayerButtons.DrinkPotion; } return f; };
            bool drank = false;
            yield return Step(120, t => { if (h.HarryAnimChannel != null && h.HarryAnimChannel.IsInState("stateDrinkWiggenwell")) drank = true; });
            input = null;
            Note($"drank {drank}; health {before} -> {h.GetHealthCount()}; potions {h.PotionsCount()}");
            s.Runner.ResetInterpolation();
            yield return Frames(3);
            Shot("potion_drunk");
            var sounds = s.Audio.EventLog.Where(e => e.Contains("Potion_complete") || e.Contains("cauldron_stir") || e.Contains("gulping") || e.Contains("health_boost")).Take(10).ToList();
            Note("sound events: " + string.Join(" | ", sounds));
            File.WriteAllText(Path.Combine(Dir(), "mix_and_drink.log"), log.ToString());
            Assert.That(drank, "the potion key drinks");
            Assert.That(h.GetHealthCount(), Is.GreaterThan(before), "health restored");
            Assert.That(h.PotionsCount(), Is.EqualTo(1), "one potion left");
            Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
        }
    }
}
