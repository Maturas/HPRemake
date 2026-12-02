using System.Collections;
using System.Collections.Generic;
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
    /// Owner feedback 2026-11-13 #6 (play agent, work/BRIEF_FEEDBACK_1113.md; not the original): in a cut scene the
    /// skip keys (Space = Jump, left mouse button = Cast/AltFire; on a pad South / right trigger) skip the current line on
    /// a press and the whole sequence on a 3 s hold — the simulation runs the cut scene to its end (GameSession.Skip,
    /// HP.Game.HP1.CutSceneSkip). Lev_Tut1's level-start cut scene; the option off, nothing. Evidence (log, captures):
    /// work\logs\unity\fb1113_play\.
    /// </summary>
    public sealed class Feedback1113PlayPlayModeTests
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

        static string EvidenceDir()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            // The agent's project copy lives at work\nb_pred\src\Unity\HPRemake: evidence goes to the repository's work\logs.
            int w = root.Replace('/', '\\').IndexOf("\\work\\", System.StringComparison.OrdinalIgnoreCase);
            if (w >= 0) root = root.Substring(0, w);
            string d = Path.Combine(root, "work", "logs", "unity", "fb1113_play");
            Directory.CreateDirectory(d);
            return d;
        }

        static HP.Sim.Vector Harry(GameSession s) => s.HPSim.Host.PawnOf(0).Location;

        [UnityTest, Timeout(900000)]
        public IEnumerator CutSceneSkip_PressSkipsALine_Hold3sRunsTheSequenceToItsEnd()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var settings = TempSettings();
            Assert.That(settings.Current.CutSceneSkip, Is.True, "default on");
            var pad = InputSystem.AddDevice<Gamepad>("fb1113play");
            _devices.Add(pad);
            const int W = 960, H = 540;
            var s = GameSession.Create(new SessionOptions { Map = "Lev_Tut1", AutoJoinKeyboard = false, JoinGamepads = new[] { pad }, CaptureMode = true, CaptureWidth = W, CaptureHeight = H });
            _cleanup.Add(s);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            string dir = EvidenceDir();
            var log = new List<string>();
            void Log(string l) { log.Add(l); Debug.Log("[FB1113Play] " + l); }
            void Shot(string name) { File.WriteAllBytes(Path.Combine(dir, name), s.CapturePng()); Log($"capture {name} at tick {s.Sim.Tick}"); }

            // The skip keys: Jump (Space) and Cast (left mouse button).
            Assert.That(GameSession.SkipButtons.HasFlag(HPRemake.Simulation.PlayerButtons.AltFire) && GameSession.SkipButtons.HasFlag(HPRemake.Simulation.PlayerButtons.Jump));
            var controls = s.Locals.Players[0].Controls;
            Assert.That(controls.AltFire.bindings.Any(b => b.path == "<Mouse>/leftButton"), "Cast is the left mouse button");
            Assert.That(controls.Jump.bindings.Any(b => b.path == "<Keyboard>/space"), "Jump is Space");

            // Lev_Tut1's intro (CutScene4, bLevelLoadStarts) holds Harry.
            int guard = 0;
            while (!s.HPSim.CutSceneSequenceRunning && guard++ < 900) s.Runner.StepOnce();
            for (int i = 0; i < 60; i++) s.Runner.StepOnce();
            Assert.That(s.HPSim.CutSceneSequenceRunning, "in the intro cut scene");
            var start = s.Sim.Snapshot();
            int startTick = s.Sim.Tick;

            // Watched to its end (reference).
            int watched = 0;
            while (s.HPSim.InCutScene(0) && watched < 18000) { s.Runner.StepOnce(); watched++; }
            var endWatched = Harry(s);
            Log($"Lev_Tut1 intro from tick {startTick}: watched to its end in {watched} ticks, Harry at {endWatched} ({s.HPSim.PawnState(0)})");
            s.Sim.Restore(start);
            s.Runner.ResetInterpolation();
            yield return Frames(3);
            Shot("fb1113_1_in_cutscene.png");

            // Press the Cast key (pad right trigger = the binding of the left mouse button): a line is skipped.
            int before = s.CutSkipLog.Count;
            var trig = new GamepadState { rightTrigger = 1f };
            InputSystem.QueueStateEvent(pad, trig);
            yield return Frames(2);
            Assert.That(s.CutSkipLog.Skip(before).Any(l => l.StartsWith("line@") && !l.EndsWith(":0")), "a press skips the line: " + string.Join(" ", s.CutSkipLog));
            Assert.That(s.CutSceneSkipping, Is.False, "a press alone does not skip the sequence");
            Assert.That(s.HPSim.InCutScene(0), "still in the cut scene after a press");

            // Keep holding: after 3 s the sequence runs to its end (over a few frames, presentation suppressed).
            float t0 = Time.realtimeSinceStartup;
            bool started = false;
            while (Time.realtimeSinceStartup - t0 < GameSession.SkipSequenceHoldSeconds + 1f && !started)
            {
                InputSystem.QueueStateEvent(pad, trig);
                yield return null;
                started = s.CutSceneSkipping || s.CutSkipLog.Any(l => l.StartsWith("seq@"));
            }
            float heldFor = Time.realtimeSinceStartup - t0;
            Assert.That(started, "the 3 s hold starts the sequence skip");
            Assert.That(heldFor, Is.GreaterThan(GameSession.SkipSequenceHoldSeconds - 0.2f), "not before 3 s");
            int frames = 0;
            while (s.CutSceneSkipping && frames < 3000) { InputSystem.QueueStateEvent(pad, trig); frames++; yield return null; }
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return Frames(2);
            Assert.That(s.CutSceneSkipping, Is.False);
            var endSkipped = Harry(s);
            float off = (endSkipped - endWatched).Size();
            Log($"hold: sequence skip started after {heldFor:0.00} s held, ran {s.LastSkipRunTicks} ticks over {frames} frames; tick {s.Sim.Tick}; Harry at {endSkipped} ({s.HPSim.PawnState(0)}), {off:0.0} uu from the watched end; log {string.Join(" ", s.CutSkipLog)}");
            Assert.That(s.HPSim.InCutScene(0), Is.False, "the cut scene is over");
            Assert.That(s.LastSkipRunTicks, Is.GreaterThan(0).And.LessThan(watched));
            Assert.That(off, Is.LessThan(64f), "the end state is the cut scene's own");
            Assert.That(s.HPSim.PawnState(0), Is.EqualTo("PlayerWalking").IgnoreCase);
            Assert.That(s.Runner.GameSpeed, Is.EqualTo(settings.Current.GameSpeed), "the runner's speed is back");
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Shot("fb1113_2_after_hold.png");

            // Holding on does not skip again; the game goes on (the key reaches the simulation as before).
            int afterCount = s.CutSkipLog.Count;
            s.ApplyCutSceneSkip(true, false, 100f);
            Assert.That(s.CutSkipLog.Count, Is.EqualTo(afterCount));

            // The option off: neither a press nor a hold skips.
            s.Sim.Restore(start);
            s.Runner.ResetInterpolation();
            settings.Set(x => x.CutSceneSkip = false);
            before = s.CutSkipLog.Count;
            s.ApplyCutSceneSkip(true, true, 200f);
            s.ApplyCutSceneSkip(true, false, 204f);
            Assert.That(s.CutSkipLog.Count, Is.EqualTo(before), "option off: no skip");
            Assert.That(s.CutSceneSkipping, Is.False);
            Assert.That(s.HPSim.InCutScene(0), "option off: still in the cut scene");
            s.ApplyCutSceneSkip(false, false, 205f);
            settings.Set(x => x.CutSceneSkip = true);

            // Direct API (tests/automation): press at 300 s, hold to 303 s → the sequence runs to its end at once.
            s.ApplyCutSceneSkip(true, true, 300f);
            s.ApplyCutSceneSkip(true, false, 302.5f);
            Assert.That(s.CutSceneSkipping, Is.False, "2.5 s is not enough");
            s.ApplyCutSceneSkip(true, false, 303.01f);
            Assert.That(s.CutSceneSkipping, "3 s held");
            Assert.That(s.ContinueCutSceneSkipRun(0), "ran to the end");
            var endApi = Harry(s);
            Log($"api: {s.LastSkipRunTicks} ticks, Harry at {endApi}, {(endApi - endSkipped).Size():0.000} uu from the keyed skip's end");
            Assert.That(s.HPSim.InCutScene(0), Is.False);
            s.ApplyCutSceneSkip(false, false, 304f);
            File.WriteAllLines(Path.Combine(dir, "fb1113_play_cutscene_skip.log"), log);
        }
    }
}
