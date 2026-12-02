using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M2 on the real simulation (HP.Sim + HP.Game.HP1 through HPSimulation): Harry moves under held gamepad input on
    /// Lev_Tut1, and the tour screenshots of 1/2/3 players, Harry mid-run and mid-jump (work\tour\m2\sim\).
    /// Run: -runTests -testPlatform PlayMode -testFilter M2Sim. Skipped without the HP1 data.
    /// </summary>
    public sealed class M2SimPlayModeTests
    {
        readonly List<InputDevice> _devices = new List<InputDevice>();
        GameSession _session;
        GameUi _ui;

        [TearDown]
        public void TearDown()
        {
            if (_ui != null) UnityEngine.Object.Destroy(_ui.gameObject);
            if (_session != null) UnityEngine.Object.Destroy(_session.gameObject);
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        Gamepad Pad(string name)
        {
            var d = InputSystem.AddDevice<Gamepad>(name);
            _devices.Add(d);
            return d;
        }

        static bool TryPlayer(GameSession s, int slot, out SimActorState st)
        {
            foreach (var a in s.Runner.CurrentStates)
                if (a.PlayerSlot == slot) { st = a; return true; }
            st = default;
            return false;
        }

        /// <summary>Holds a pad state for <paramref name="ticks"/> simulation ticks (the sim may run slower than real time in the editor).</summary>
        static IEnumerator HoldTicks(GameSession s, Gamepad pad, GamepadState st, int ticks, float maxSeconds = 30f)
        {
            int end = s.Runner.CurrentTick + ticks;
            float stop = Time.realtimeSinceStartup + maxSeconds;
            while (s.Runner.CurrentTick < end && Time.realtimeSinceStartup < stop)
            {
                InputSystem.QueueStateEvent(pad, st);
                yield return null;
            }
        }

        GameSession StartTut1(bool capture, int w = 1600, int h = 900, bool gameClasses = true)
        {
            if (GameContentSource.Shared == null) Assert.Ignore("HP1 data not present");
            float t0 = Time.realtimeSinceStartup;
            _session = GameSession.Create(new SessionOptions
            {
                Map = "Lev_Tut1", AutoJoinKeyboard = false, Simulation = SimulationKind.HP, GameClasses = gameClasses,
                CaptureMode = capture, CaptureWidth = w, CaptureHeight = h,
            });
            Assert.That(_session.Level, Is.Not.Null, _session.Message);
            Assert.That(_session.HPSim, Is.Not.Null, "the real simulation runs: " + _session.Message);
            Debug.Log($"[M2Sim] Lev_Tut1 session with HP.Sim ready in {(Time.realtimeSinceStartup - t0) * 1000:0} ms; player class {_session.HPSim.PlayerClass.FullName}");
            return _session;
        }

        /// <summary>Harry = the HP.Game.HP1 port (passes once HarryPotter.Harry's movement is hand-ported).</summary>
        [UnityTest]
        public IEnumerator M2Sim_HarryMovesForwardUnderHeldInput_LevTut1() => HarryMovesForward(true);

        /// <summary>Harry = HP.Sim's Engine.PlayerPawn (-engineclasses): the Unity ↔ HP.Sim pipeline on its own.</summary>
        [UnityTest]
        public IEnumerator M2Sim_HarryMovesForwardUnderHeldInput_LevTut1_EngineClasses() => HarryMovesForward(false);

        IEnumerator HarryMovesForward(bool gameClasses)
        {
            TempSettings();
            var s = StartTut1(false, gameClasses: gameClasses);
            var pad = Pad("simpad0");
            yield return Tap(pad, GamepadButton.Start);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(1));
            yield return Until(() => TryPlayer(s, 0, out _), 5f);
            Assert.That(TryPlayer(s, 0, out var a), Is.True, "slot 0 has a pawn");
            Assert.That(a.Name, Is.EqualTo("harry0").IgnoreCase, "player 1 possesses the level's Harry");
            if (gameClasses)
            {
                // M3: the ported intro cut scene holds Harry until the hand-over (frame 3461; golden inputs start at
                // 3540): simulate the intro with neutral input first.
                s.Runner.AutoRun = false;
                while (s.Runner.CurrentTick < 3540) { s.Runner.StepOnce(); if ((s.Runner.CurrentTick & 255) == 0) yield return null; }
                s.Runner.AutoRun = true;
                Assert.That(TryPlayer(s, 0, out a), Is.True);
            }
            int t0 = s.Runner.CurrentTick;
            yield return HoldTicks(s, pad, new GamepadState { leftStick = new Vector2(0, 1) }, 60);
            Assert.That(TryPlayer(s, 0, out var b), Is.True);
            double yaw = a.Yaw * Math.PI * 2 / 65536;
            float along = (float)((b.X - a.X) * Math.Cos(yaw) + (b.Y - a.Y) * Math.Sin(yaw));
            float speed = Mathf.Sqrt(b.VelX * b.VelX + b.VelY * b.VelY);
            Debug.Log($"[M2Sim] {s.Runner.CurrentTick - t0} ticks of stick forward: Harry ({a.X:0.0},{a.Y:0.0},{a.Z:0.0}) → ({b.X:0.0},{b.Y:0.0},{b.Z:0.0}), " +
                      $"{along:0.0} UU along his facing, speed {speed:0.0}, physics {b.Physics}, anim {b.AnimSequence} {b.AnimFrame:0.00}; step avg {s.Runner.AvgStepMs:0.00} ms");
            Assert.That(along, Is.GreaterThan(80f), "Harry moves forward under held input");
            Assert.That(b.Physics, Is.EqualTo(1).Or.EqualTo(2), "walking (or stepping down the stairs)");
            // The presenter draws Harry's mesh at the interpolated pose.
            var go = s.Presenter.VisualOf(b.Id);
            Assert.That(go, Is.Not.Null, "player visual exists");
            Assert.That(s.Presenter.AnimatorOf(b.Id), Is.Not.Null, "Harry's skeletal mesh");
        }

        [UnityTest]
        public IEnumerator M2Sim_Tour_OneTwoThreePlayers_RunAndJump() => Tour(true, "");

        /// <summary>Same tour with Engine classes only (Harry = Engine.PlayerPawn) while the HP1 port is incomplete.</summary>
        [UnityTest]
        public IEnumerator M2Sim_Tour_OneTwoThreePlayers_RunAndJump_EngineClasses() => Tour(false, "engine_");

        IEnumerator Tour(bool gameClasses, string prefix)
        {
            var settings = TempSettings();
            const int W = 1600, H = 900;
            var s = StartTut1(true, W, H, gameClasses);
            _ui = GameUi.Create(null, true, W, H);
            _ui.AttachSession(s);
            string dir = TourDir("sim");
            var log = new StringBuilder();
            void Shot(string name)
            {
                File.WriteAllBytes(Path.Combine(dir, name), s.CapturePng(_ui.UiTexture));
                var line = new StringBuilder($"{name}: tick {s.Runner.CurrentTick}, step avg {s.Runner.AvgStepMs:0.00} ms, read avg {s.Runner.AvgReadMs:0.00} ms");
                foreach (var p in s.Locals.Players.OrderBy(p => p.Slot))
                    if (TryPlayer(s, p.Slot, out var st))
                        line.Append($" | P{p.Slot + 1} {st.ClassName} ({st.X:0},{st.Y:0},{st.Z:0}) v=({st.VelX:0},{st.VelY:0},{st.VelZ:0}) phys {st.Physics} anim {st.AnimSequence} {st.AnimFrame:0.00} [{s.Presenter.AnimSource(st.Id)}] cam {p.View?.CameraSource}");
                log.AppendLine(line.ToString());
                Debug.Log("[M2Sim] " + line);
            }
            var pads = new[] { Pad("tour0"), Pad("tour1"), Pad("tour2") };

            yield return Tap(pads[0], GamepadButton.Start);
            yield return Frames(5);
            Shot(prefix + "sim_1p_start.png");
            // Harry mid-run: hold forward ~0.6 s of sim time, shoot while still running.
            yield return HoldTicks(s, pads[0], new GamepadState { leftStick = new Vector2(0, 1) }, 36);
            Shot(prefix + "sim_1p_harry_midrun.png");
            // Harry mid-jump: keep running, press jump, shoot near the apex.
            var fwd = new GamepadState { leftStick = new Vector2(0, 1) };
            InputSystem.QueueStateEvent(pads[0], fwd.WithButton(GamepadButton.South));
            yield return Frames(2);
            yield return HoldTicks(s, pads[0], fwd, 1);
            float stop = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < stop)
            {
                InputSystem.QueueStateEvent(pads[0], fwd);
                if (TryPlayer(s, 0, out var h) && h.Physics == 2 && h.VelZ < 60f) break;
                yield return null;
            }
            Shot(prefix + "sim_1p_harry_midjump.png");
            yield return HoldTicks(s, pads[0], new GamepadState(), 60);

            yield return Tap(pads[1], GamepadButton.Start);
            yield return HoldTicks(s, pads[1], new GamepadState { leftStick = new Vector2(0, 1) }, 30);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(2));
            Shot(prefix + "sim_2p.png");

            yield return Tap(pads[2], GamepadButton.Start);
            yield return HoldTicks(s, pads[2], new GamepadState { leftStick = new Vector2(0.4f, 0.8f) }, 30);
            InputSystem.QueueStateEvent(pads[1], new GamepadState().WithButton(GamepadButton.South));
            yield return HoldTicks(s, pads[1], new GamepadState(), 12);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(3));
            Shot(prefix + "sim_3p.png");
            settings.Set(x => x.SplitLayout = SplitLayout.Horizontal);
            yield return Frames(3);

            // Every player's pawn is in the simulation, each with its own visual.
            for (int i = 0; i < 3; i++) Assert.That(TryPlayer(s, i, out _), Is.True, $"slot {i}");
            File.WriteAllText(Path.Combine(dir, prefix + "tour_log.txt"), log.ToString());
        }
    }
}
