using System.Collections;
using System.Collections.Generic;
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
    /// Owner feedback F6 (not the original): the Jump key/button skips cut-scene lines (press; the 3 s hold skip is in
    /// Feedback1113PlayPlayModeTests)
    /// while player 1 has no control; Hermione's dialogue on Lev_Tut3 (tut3_arrival replay) reaches the lesson much earlier when skipped;
    /// the option off, or outside a cut scene, the key does nothing but its normal job.
    /// </summary>
    public sealed class M41SkipPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        Gamepad Pad(string name) { var p = InputSystem.AddDevice<Gamepad>(name); _devices.Add(p); return p; }
        GameSession Session(SessionOptions o) { var s = GameSession.Create(o); _cleanup.Add(s); return s; }

        /// <summary>
        /// Replays the start of tut3_arrival (Harry walks to Hermione: CutScene58, then her Alohomora demonstration) and
        /// returns the tick at which the lesson trigger enters Draw (the original: 1571), pressing skip every
        /// <paramref name="tapEvery"/> ticks while in a cut scene after the walk (0 = never).
        /// </summary>
        static int RunToDraw(GameSession s, int tapEvery, int limit)
        {
            while (s.Sim.Tick < limit)
            {
                s.Runner.StepOnce();
                if (s.HPSim.ActorStateName("SpellLearnTrigger0") == "Draw") return s.Sim.Tick;
                if (tapEvery > 0 && s.Sim.Tick > 330 && (s.Sim.Tick % tapEvery) == 0 && s.HPSim.InCutScene(0))
                {
                    s.ApplyCutSceneSkip(true, true, s.Sim.Tick / 60f);
                    s.ApplyCutSceneSkip(false, false, s.Sim.Tick / 60f);
                }
            }
            return -1;
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator Skip_InTheOpeningCutScene_SkipsLines_AndEndsItEarlier()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var settings = TempSettings();
            Assert.That(settings.Current.CutSceneSkip, Is.True, "default on (owner's request)");
            var pad = Pad("skip1");
            string path = System.IO.Path.Combine(System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "..", "..", "..")), "work", "ref", "hp1", "traces", "m4_1", "tut3_arrival.input.txt");
            if (!System.IO.File.Exists(path)) { Assert.Ignore("no tut3_arrival recording"); yield break; }
            var script = HPRemake.Simulation.InputScript.Load(path);
            var s = Session(new SessionOptions { Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { pad },
                                                 ScriptedInput = (tick, slot) => slot == 0 ? script.FrameFor(tick + 1) : (HPRemake.Simulation.PlayerInputFrame?)null });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            var start = s.Sim.Snapshot();

            int plain = RunToDraw(s, 0, 2400);
            Assert.That(plain, Is.GreaterThan(1000), "unskipped, the lesson's Draw comes as in the original (1571)");
            s.Sim.Restore(start);
            s.Runner.ResetInterpolation();
            int skipped = RunToDraw(s, 30, 2400);
            Debug.Log($"[M41Skip] Lev_Tut3 arrival to the Alohomora Draw: {plain} ticks, with a skip press every 0.5 s in cut scenes {skipped} ticks; log {string.Join(" ", s.CutSkipLog.Take(16))}");
            Assert.That(skipped, Is.GreaterThan(0), "the lesson still starts");
            Assert.That(skipped, Is.LessThan(plain - 120), "skipping the lines shortens the dialogue");
            Assert.That(s.CutSkipLog.Any(l => l.StartsWith("line@") && !l.EndsWith(":0")), "a playing cut scene was skipped");

            // Hold (owner 2026-11-13 #6, replaces F6's fast forward): after SkipSequenceHoldSeconds the sequence runs to
            // its end; a shorter hold does nothing more than the press. Outside a cut scene: nothing.
            s.Sim.Restore(start);
            s.Runner.ResetInterpolation();
            for (int i = 0; i < 500; i++) s.Runner.StepOnce();
            Assert.That(s.HPSim.InCutScene(0), "in Hermione's cut scene");
            s.ApplyCutSceneSkip(true, true, 10f);
            Assert.That(s.CutSceneSkipping, Is.False, "a press alone does not skip the sequence");
            s.ApplyCutSceneSkip(true, false, 10f + GameSession.SkipSequenceHoldSeconds - 0.5f);
            Assert.That(s.CutSceneSkipping, Is.False, "not yet");
            s.ApplyCutSceneSkip(false, false, 11f);
            Assert.That(s.CutSceneSkipping, Is.False);
            Assert.That(s.Runner.GameSpeed, Is.EqualTo(1f));

            // Through the real binding (gamepad South), driven by the session's Update.
            int before = s.CutSkipLog.Count;
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
            yield return Frames(2);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return Frames(2);
            Assert.That(s.CutSkipLog.Count, Is.GreaterThan(before), "the Jump button skips in a cut scene");

            // Option off: nothing.
            settings.Set(x => x.CutSceneSkip = false);
            before = s.CutSkipLog.Count;
            s.ApplyCutSceneSkip(true, true, 20f);
            s.ApplyCutSceneSkip(true, false, 21f);
            Assert.That(s.CutSkipLog.Count, Is.EqualTo(before), "option off");
            Assert.That(s.CutSceneSkipping, Is.False);
            settings.Set(x => x.CutSceneSkip = true);

            // After the cut scene the player has control: Jump is a jump, not a skip.
            s.Sim.Restore(start);
            for (int i = 0; i < 185; i++) s.Runner.StepOnce();
            Assert.That(s.HPSim.InCutScene(0), Is.False, "the arrival cut scene released Harry (176)");
            before = s.CutSkipLog.Count;
            s.ApplyCutSceneSkip(true, true, 30f);
            s.ApplyCutSceneSkip(true, false, 31f);
            Assert.That(s.CutSkipLog.Count, Is.EqualTo(before), "no skip while the player has control");
            Assert.That(s.CutSceneSkipping, Is.False);
        }
    }
}
