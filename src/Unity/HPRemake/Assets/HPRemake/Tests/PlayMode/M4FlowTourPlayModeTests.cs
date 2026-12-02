using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.0 §3 level-flow tour: Lev_Tut1b's exit cut scene (CutScene5, tag PreBroomTraining, CHANGELEVEL Lev_Tut2) → the
    /// LOADING frame → Lev_Tut2 (broom) skipped → Lev_Tut3, with 1 and 3 players, captured into work\tour\m4_0\flow\&lt;n&gt;p\.
    /// The cut scene is started with its event (debug trigger as the player), not by walking there — labelled "event" in
    /// tour.txt; if it never reaches CHANGELEVEL the game's request is raised directly ("fallback").
    /// </summary>
    public sealed class M4FlowTourPlayModeTests
    {
        const int W = 1600, H = 900;

        [UnityTest, Timeout(1800000)] public IEnumerator M4FlowTour_Tut1b_To_Tut3_1Player() => Tour(1);
        [UnityTest, Timeout(1800000)] public IEnumerator M4FlowTour_Tut1b_To_Tut3_3Players() => Tour(3);

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_0"), "flow", $"{players}p");
            Directory.CreateDirectory(dir);
            TempSettings();
            var pads = new List<Gamepad>();
            GameSession s = null;
            GameUi ui = null;
            var log = new StringBuilder();
            try
            {
                for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"m4flow{i}"));
                s = GameSession.Create(new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = pads.ToArray() });
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                // The skip is the option PlayBroomFlights = false since M4.10 (default on): this tour checks the skip.
                HP.Game.HP1.Hp1LevelFlow.Of(s.HPSim.World).PlayBroomFlights = false;
                s.Runner.AutoRun = false;
                s.LoadingFrames = 2;
                ui = GameUi.Create(null, true, W, H);
                ui.DebugOverlay = false;
                ui.AttachSession(s);
                yield return Frames(3);
                void Shot(string name)
                {
                    string f = $"{name}_{s.Options.Map}_t{s.Sim.Tick}.png";
                    File.WriteAllBytes(Path.Combine(dir, f), s.CapturePng(ui.UiTexture));
                    log.Append(f).Append("  loading=").Append(s.LoadingTravel ?? "-").Append("  notice=").Append(s.FlowNotice).Append('\n');
                }
                for (int i = 0; i < 120; i++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(2);
                Shot("a_start");

                Assert.That(s.HPSim.DebugTriggerEvent("PreBroomTraining"), "event PreBroomTraining");
                string how = "event";
                int started = s.Sim.Tick;
                int nextShot = started + 600;
                while (!s.Runner.Paused && s.Sim.Tick < started + 12000)
                {
                    s.Runner.StepOnce();
                    if (s.Sim.Tick >= nextShot && !s.Runner.Paused) { nextShot += 1200; s.Runner.ResetInterpolation(); yield return Frames(2); Shot("b_cutscene"); }
                    else if ((s.Sim.Tick & 63) == 0) yield return null;
                }
                if (!s.Runner.Paused)
                {
                    how = "fallback";
                    s.HPSim.RequestTravelForTest("Lev_Tut2");
                    s.Runner.StepOnce();
                }
                log.Append($"exit via {how}: CutScene5 started at {started}, level change requested at tick {s.Sim.Tick}\n");
                Assert.That(s.Runner.Paused, "level change requested");
                yield return null;
                Assert.That(s.LoadingTravel, Is.Not.Null, "the loading frame is on screen");
                yield return null; // the frame with LOADING has been rendered (LoadingFrames = 2 keeps it one more frame)
                Assert.That(s.LoadingTravel, Is.Not.Null);
                Shot("c_loading");
                yield return null;
                Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3").IgnoreCase, string.Join(";", s.TravelLog));
                Assert.That(s.SkipLog, Has.Count.EqualTo(1));
                s.Runner.ResetInterpolation();
                yield return Frames(2);
                Shot("d_arrived");
                for (int i = 0; i < 300; i++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(2);
                Shot("e_tut3");
                log.Append("travel: ").Append(string.Join(" ", s.TravelLog)).Append("\nskips: ").Append(string.Join(" ", s.SkipLog)).Append("\nsaves: ").Append(string.Join(" ", s.SaveLog)).Append('\n');
                log.Append($"players in Lev_Tut3: {Enumerable.Range(0, 3).Count(k => s.Sim.HasPlayer(k))}\n");
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "tour.txt"), log.ToString());
                if (ui != null) UnityEngine.Object.Destroy(ui.gameObject);
                if (s != null) UnityEngine.Object.Destroy(s.gameObject);
                foreach (var p in pads) if (p.added) InputSystem.RemoveDevice(p);
                DestroySettings();
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
