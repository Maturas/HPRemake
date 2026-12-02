using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;
using SLT = HP.Game.HP1.HPBase.SpellLearnTrigger;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner's option "Lesson attempts: one" (not the original, hp1-tut3-sim.md §4f): the settings row reaches the host's
    /// world on every new or restored world (it is not in snapshots), and a replayed lesson (the trace agent's
    /// aloho_vgood, score 0.92 per round) ends after the first passed draw with that round's grade (level 3, 15 points)
    /// instead of the original's four rounds.
    /// </summary>
    public sealed class M41LessonOptionPlayModeTests
    {
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        Gamepad Pad(string name) { var p = InputSystem.AddDevice<Gamepad>(name); _devices.Add(p); return p; }
        GameSession Session(SessionOptions o) { var s = GameSession.Create(o); _cleanup.Add(s); return s; }
        static bool On(GameSession s) => s.HPSim.World.HasOption(SLT.LessonOneAttemptOption);

        [UnityTest, Timeout(600000)]
        public IEnumerator LessonOneAttempt_Setting_ReachesEveryNewAndRestoredWorld()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var settings = TempSettings();
            Assert.That(settings.Current.LessonOneAttempt, Is.False, "default off (the original's rounds)");
            settings.Set(x => x.LessonOneAttempt = true);
            var s = Session(new SessionOptions { Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("opt1") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            Assert.That(On(s), "a new world gets the host's setting");
            for (int i = 0; i < 10; i++) s.Runner.StepOnce();
            var snap = s.Sim.Snapshot();

            settings.Set(x => x.LessonOneAttempt = false);
            Assert.That(On(s), Is.False, "switched off in the running world");
            s.Sim.Restore(snap);
            Assert.That(On(s), Is.False, "a restored world keeps the current setting, not a stale one");
            settings.Set(x => x.LessonOneAttempt = true);
            s.Sim.Restore(snap);
            Assert.That(On(s), "a restored world gets the setting again");

            s.Travel("Lev_Tut3b");
            yield return Frames(2);
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3b").IgnoreCase);
            Assert.That(On(s), "the next level's world gets the setting");

            var orig = settings.Current.Clone();
            orig.ApplyPreset(SettingsPreset.Original);
            Assert.That(orig.LessonOneAttempt, Is.False, "the Original preset turns it off");
        }

        static string Golden(string n) => Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "..")), "work", "ref", "hp1", "traces", "m4_1", n);

        [UnityTest, Timeout(1800000)]
        public IEnumerator LessonOneAttempt_On_TheReplayedLessonEndsAfterTheFirstPassedDraw() => Replay(true);

        [UnityTest, Timeout(1800000)]
        public IEnumerator LessonOneAttempt_Off_TheReplayedLessonGoesOnToRoundTwo() => Replay(false);

        IEnumerator Replay(bool oneAttempt)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string path = Golden("aloho_vgood.input.txt");
            if (!File.Exists(path)) { Assert.Ignore("no aloho_vgood recording"); yield break; }
            var script = InputScript.Load(path);
            var draws = new List<int>();
            using (var fs = new FileStream(Golden("aloho_vgood_events.csv"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var rd = new StreamReader(fs))
            {
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    var p = line.Split(',');
                    if (p.Length >= 7 && p[3] == "SpellLearnTrigger0" && p[5] == "@State" && p[6] == "Draw") draws.Add(int.Parse(p[0], CultureInfo.InvariantCulture));
                }
            }
            Assert.That(draws.Count, Is.EqualTo(4), "the recording's four rounds");
            script.SegmentStarts.AddRange(draws);

            var settings = TempSettings();
            settings.Set(x => x.LessonOneAttempt = oneAttempt);
            var s = Session(new SessionOptions
            {
                Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("optr") },
                ScriptedInput = (tick, slot) => slot == 0 ? script.FrameFor(tick + 1) : (PlayerInputFrame?)null,
            });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            Assert.That(On(s), Is.EqualTo(oneAttempt));

            var simDraw = new List<int>();
            string last = "";
            int pointsBefore = -1, ended = -1;
            int limit = draws[1] + 600;
            while (s.Sim.Tick < limit)
            {
                int tick = s.Sim.Tick;
                foreach (var cmd in script.ExecsAt(tick + 1)) s.HPSim.DebugExec(cmd);
                s.Runner.StepOnce();
                if (pointsBefore < 0 && tick > 2) pointsBefore = Convert.ToInt32(s.HPSim.PawnField(0, "numHousePointsHarry"));
                string st = s.HPSim.ActorStateName("SpellLearnTrigger0");
                if (st == "Draw" && last != "Draw" && simDraw.Count < draws.Count)
                {
                    simDraw.Add(s.Sim.Tick);
                    script.SegmentShift[simDraw.Count] = s.Sim.Tick - draws[simDraw.Count - 1];
                }
                if (st == null && ended < 0) { ended = s.Sim.Tick; if (oneAttempt) break; }
                if (!oneAttempt && simDraw.Count >= 2) break;
                last = st ?? "";
                if ((tick & 127) == 0) yield return null;
            }
            int points = Convert.ToInt32(s.HPSim.PawnField(0, "numHousePointsHarry"));
            object level = s.HPSim.PawnField(0, "iLevelReached");
            Debug.Log($"[M41LessonOption] oneAttempt={oneAttempt}: Draw at {string.Join("/", simDraw)} (orig {string.Join("/", draws)}), trigger ended {ended}, points {pointsBefore} -> {points}, level {level}");
            Assert.That(simDraw.Count, Is.GreaterThanOrEqualTo(1), "the lesson reached its first draw");
            if (oneAttempt)
            {
                Assert.That(ended, Is.GreaterThan(0), "the lesson ended after the first passed draw");
                Assert.That(simDraw.Count, Is.EqualTo(1), "no second round");
                Assert.That(points - pointsBefore, Is.EqualTo(15), "a 0.92 stroke is graded as round 3 (15 points)");
                Assert.That(Convert.ToInt32(level), Is.EqualTo(3));
            }
            else
            {
                Assert.That(simDraw.Count, Is.EqualTo(2), "the original goes on to round 2");
                Assert.That(ended, Is.LessThan(0), "the lesson is still running");
            }
        }
    }
}
