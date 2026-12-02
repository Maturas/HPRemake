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
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback L1–L8 on the first HP2 build (docs/milestones/H2.md "L fixes"): Grand Staircase frame cost, lip sync,
    /// Harry's casting arm, modern subtitles, footstep/jump/landing sounds, HP2's in-game and main menu pages. Evidence
    /// (log + screenshots) in work\logs\unity\hp2_unity\l_fixes\. Needs the HP2 install (work\hp2\install).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Feedback
    /// </summary>
    public sealed class Hp2FeedbackPlayModeTests
    {
        const int W = 1280, H = 720;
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
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "l_fixes");
            Directory.CreateDirectory(d);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Func<int, PlayerInputFrame> Input;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry => Sim?.Host.PawnOf(0) as harry;
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[L fixes] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        IEnumerator Start(Run r, string map, bool modernSubs = false)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            if (modernSubs) SettingsService.Instance.Set(c => c.ModernSubtitles = true);
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            var pad = InputSystem.AddDevice<Gamepad>("lfix0");
            _devices.Add(pad);
            r.S = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => r.Input != null && slot == 0 ? r.Input(tick) : PlayerInputFrame.Neutral,
            });
            _cleanup.Add(r.S);
            Assert.That(r.S.Hp2Sim, Is.Not.Null, r.S.Message);
            r.S.AutoSaves = false;
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            _cleanup.Add(r.Ui);
            yield return Frames(3);
        }

        static IEnumerator Step(Run r, int ticks, Action<int> each = null)
        {
            r.S.Runner.AutoRun = false;
            for (int k = 0; k < ticks; k++)
            {
                r.S.Runner.StepOnce();
                each?.Invoke(r.S.Sim.Tick);
                if (k % 3 == 0) yield return null;
            }
        }

        void Save(Run r, string name) => File.WriteAllText(Path.Combine(Dir(), name + ".log"), r.Log.ToString());

        /// <summary>
        /// L1: Grandstaircase_hub runs in real time for 10 s (AutoRun): simulation ms per tick (SimRunner), ticks dropped by
        /// the catch-up clamp, frame time and the render counters (ProfilerRecorder) — the log is the profile.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L1_GrandStaircaseFrameCost()
        {
            var r = new Run();
            yield return Start(r, "Grandstaircase_hub");
            r.Input = t => new PlayerInputFrame { aForward = (t / 120) % 2 == 0 ? 1f : 0f, aTurn = (t / 120) % 2 == 1 ? 0.5f : 0f };
            yield return Step(r, 120);
            var draw = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            var batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            var setpass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            var tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            // Main-thread phases (ms per frame): scripts' Update (the simulation ticks run there), LateUpdate (presenters),
            // OnGUI (the HP2 HUD overlay), rendering.
            string[] phases = { "Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate", "PreLateUpdate.DirectorUpdateAnimationEnd",
                                "PostLateUpdate.PlayerUpdateCanvases", "PostLateUpdate.UpdateAllRenderers", "PostLateUpdate.FinishFrameRendering", "GUIUtility.ProcessEvent", "UIElementsUtility.DoDispatch" };
            var rec = phases.Select(n => ProfilerRecorder.StartNew(ProfilerCategory.Internal, n)).ToArray();
            var phaseSum = new double[phases.Length];
            double presentSum = 0;
            r.S.Runner.AutoRun = true;
            long dropped0 = r.S.Runner.Clock.DroppedTicks;
            int tick0 = r.S.Sim.Tick;
            var frames = new List<float>();
            double stepSum = 0, readSum = 0; int stepN = 0, maxDraw = 0, maxBatch = 0, maxSet = 0; long maxTri = 0;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 10f)
            {
                yield return null;
                frames.Add(Time.unscaledDeltaTime * 1000f);
                stepSum += r.S.Runner.AvgStepMs; readSum += r.S.Runner.AvgReadMs; stepN++;
                if (draw.Valid) maxDraw = Math.Max(maxDraw, (int)draw.LastValue);
                if (batches.Valid) maxBatch = Math.Max(maxBatch, (int)batches.LastValue);
                if (setpass.Valid) maxSet = Math.Max(maxSet, (int)setpass.LastValue);
                if (tris.Valid) maxTri = Math.Max(maxTri, tris.LastValue);
                for (int i = 0; i < rec.Length; i++) if (rec[i].Valid) phaseSum[i] += rec[i].LastValue / 1e6;
                presentSum += r.S.Presenter.LastPresentMs;
            }
            r.S.Runner.AutoRun = false;
            int ticks = r.S.Sim.Tick - tick0;
            frames.Sort();
            int renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None).Count(x => x.enabled && x.gameObject.activeInHierarchy);
            int lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Count(x => x.enabled);
            r.Note($"10 s real time: {frames.Count} frames (median {frames[frames.Count / 2]:0.0} ms, p95 {frames[(int)(frames.Count * 0.95)]:0.0} ms), {ticks} ticks ({ticks / 10f:0.0}/s), dropped {r.S.Runner.Clock.DroppedTicks - dropped0}, " +
                   $"budget-dropped {r.S.Runner.BudgetDropped}, sim step {stepSum / Math.Max(1, stepN):0.00} ms, read {readSum / Math.Max(1, stepN):0.00} ms; draw calls ≤ {maxDraw}, batches ≤ {maxBatch}, set-pass ≤ {maxSet}, triangles ≤ {maxTri}; " +
                   $"renderers {renderers}, lights {lights}, dynamic lights {r.S.Presenter.DynamicLights}, particles {r.S.Particles?.LiveSystems}/{r.S.Particles?.LiveParticles}, movers moved {r.S.Presenter.MovedLevelActors}");
            r.Note("phases ms/frame: " + string.Join(", ", phases.Select((n, i) => $"{n} {(rec[i].Valid ? (phaseSum[i] / Math.Max(1, frames.Count)).ToString("0.0") : "n/a")}")) +
                   $", ActorPresenter.Present {presentSum / Math.Max(1, frames.Count):0.0}");
            foreach (var x in rec) x.Dispose();
            r.Shot("l1_grandstaircase");
            draw.Dispose(); batches.Dispose(); setpass.Dispose(); tris.Dispose();
            Save(r, "l1_grandstaircase");
            // Report only for the tick rate: the editor runs the simulation unoptimised (Mono, debug code); the player is IL2CPP.
            Assert.That(frames[frames.Count / 2], Is.LessThan(200f), "the frame budget keeps frames short even when the simulation cannot keep up");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L3 + L6: Ch1Rictusempra after the arrival scene — Harry runs (footsteps on the floor's surface set), jumps (landing
        /// sound), and aims/casts: his cast channel is drawn over the body (ChannelsDrawn) and the wand follows the hand.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L3L6_CastArmAndFootsteps()
        {
            var r = new Run();
            yield return Start(r, "Ch1Rictusempra");
            r.S.Audio.EventLog = new List<string>();
            // The arrival scene, then Harry has control (PlayerWalking).
            int guard = 0;
            while (guard < 4000 && (r.Harry == null || !r.Harry.IsInState("PlayerWalking") || guard < 2300)) { yield return Step(r, 20); guard += 20; }
            int c = r.S.Sim.Tick;
            r.Note($"control at tick {c}: harry {r.Harry?.GetStateName()} at {r.Harry?.Location}");
            r.Input = t =>
            {
                int k = t - c;
                var f = new PlayerInputFrame { aForward = k >= 0 && k < 60 ? -1f : 0f };   // backwards: forward walks into the fire-crab scene (CutScene17)
                if (k >= 140 && k < 144) { f.Buttons = PlayerButtons.Jump; if (k == 140) f.Pressed = PlayerButtons.Jump; }
                if (k >= 260) { f.Buttons |= PlayerButtons.AltFire; if (k == 260) f.Pressed |= PlayerButtons.AltFire; }
                return f;
            };
            int channelMax = 0, combineTicks = 0;
            yield return Step(r, 300, t =>
            {
                if (t - c > 260) channelMax = Math.Max(channelMax, r.S.Presenter.ChannelsDrawn);
                if (r.Harry != null && r.Harry.HarryAnimType == EAnimType.AT_Combine) combineTicks++;
            });
            r.S.Runner.ResetInterpolation();
            yield return Frames(3);
            channelMax = Math.Max(channelMax, r.S.Presenter.ChannelsDrawn);
            r.Note($"aiming: harry {r.Harry?.GetStateName()} aim {r.Harry?.bIsAiming} type {r.Harry?.HarryAnimType} channel {r.Harry?.HarryAnimChannel?.AnimSequence}");
            r.Shot("l3_aiming");
            r.Input = null;
            yield return Step(r, 60);
            var log = r.S.Audio.EventLog;
            var steps = log.Where(x => x.Contains("FootSteps.HAR_foot_")).ToList();
            var lands = log.Where(x => x.Contains("FootSteps.HAR_landing_")).ToList();
            r.Note($"channels drawn max {channelMax}, AT_Combine ticks {combineTicks}; footsteps {steps.Count} ({string.Join(" | ", steps.Take(6))}), landings {lands.Count} ({string.Join(" | ", lands)}); started {r.S.Audio.Started}, dropped {r.S.Audio.Dropped}");
            Save(r, "l3l6_ch1");
            Assert.That(combineTicks, Is.GreaterThan(0), "aiming switches Harry to AT_Combine");
            Assert.That(channelMax, Is.GreaterThanOrEqualTo(2), "Harry's cast channel is drawn while he aims (with the eye-blink channels)");
            Assert.That(steps.Count(x => x.EndsWith("started")), Is.GreaterThan(0), "footsteps play");
            Assert.That(lands.Count(x => x.EndsWith("started")), Is.GreaterThan(0), "the landing sound plays");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L2 + L4: Privet Drive's opening scene with modern subtitles on — the speakers' mouths move with their lines
        /// (MouthsDrawn), no cinema border, the line in our subtitle label.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L2L4_LipSyncAndModernSubtitles()
        {
            var r = new Run();
            yield return Start(r, "PrivetDr", modernSubs: true);
            int mouthMax = 0, subTicks = 0, borderTicks = 0, labelTicks = 0;
            string seenLine = null, seenLabel = null;
            bool shot = false;
            var talkers = new HashSet<string>();
            yield return Step(r, 2400, t =>
            {
                mouthMax = Math.Max(mouthMax, r.S.Presenter.MouthsDrawn);
                var line = r.Sim.ReadSubtitle(0);
                if (line != null) { subTicks++; seenLine ??= line; }
                if (r.S.Hp2Hud.LastBorders) borderTicks++;
                var lab = r.Ui.Root.Q<Label>("subtitle-p1");
                if (lab != null && lab.resolvedStyle.display == DisplayStyle.Flex && !string.IsNullOrEmpty(lab.text)) { labelTicks++; seenLabel ??= lab.text; }
                foreach (var e in r.S.Sim.Events) if (e.Type == "PlaySound" && e.Data != null && e.Data.StartsWith("AllDialog")) talkers.Add(r.Sim.World.Actors.FirstOrDefault(a => a != null && a.ActorId == e.ActorId)?.GetType().Name ?? "?");
            });
            r.S.Runner.ResetInterpolation();
            yield return Frames(2);
            r.Note($"mouth channels max {mouthMax}; subtitle ticks {subTicks} (\"{seenLine}\"), border frames {borderTicks}, label ticks {labelTicks} (\"{seenLabel}\"); speakers {string.Join(",", talkers)}");
            // A shot while someone talks.
            for (int i = 0; i < 1200 && !shot; i += 5)
            {
                for (int k = 0; k < 5; k++) r.S.Runner.StepOnce();
                yield return null;
                if (r.S.Presenter.MouthsDrawn > 0 && r.Sim.ReadSubtitle(0) != null) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("l2l4_lipsync_subtitle"); shot = true; }
            }
            Save(r, "l2l4_privetdr");
            Assert.That(mouthMax, Is.GreaterThan(0), "a speaker's mouth channel is drawn while a line plays");
            Assert.That(subTicks, Is.GreaterThan(0), "the scene has subtitles");
            Assert.That(borderTicks, Is.EqualTo(0), "modern subtitles: no cinema border");
            Assert.That(labelTicks, Is.GreaterThan(0), "modern subtitles: the line shows in our label");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>L8: HP2's in-game page (FEInGamePage) over Ch1Rictusempra and the main page (FEMainPage).</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L8_InGameAndMainMenu()
        {
            var r = new Run();
            yield return Start(r, "Ch1Rictusempra");
            yield return Step(r, 120);
            var host = Hp2MenuHost.Create(null, r.Ui);
            _cleanup.Add(host);
            Assert.That(host.OpenInGame(r.S), "the in-game page opens");
            Assert.That(r.S.Runner.Paused, "the game pauses under the book (LaunchUWindow(true))");
            yield return Frames(4);
            int items = host.Frame?.Items.Count ?? 0;
            r.Note($"in-game page: {items} canvas items, textures {string.Join(",", host.Frame?.Items.Select(i => i.Texture).Where(t => t != null).Distinct().Take(30) ?? Enumerable.Empty<string>())}");
            r.Shot("l8_ingame");
            host.Click("quidditch");
            yield return Frames(2);
            // H2 "UI and saves": the Quidditch page (FEQuidPage) is ported; its back button returns to the in-game page.
            Assert.That(host.PageName, Is.EqualTo("quidditch"));
            host.Click("back");
            yield return Frames(2);
            Assert.That(host.PageName, Is.EqualTo("ingame"));
            host.Click("quit");
            yield return Frames(3);
            r.Shot("l8_ingame_quit_confirm");
            host.Click("no");
            host.Click("back");
            yield return Frames(2);
            Assert.That(host.IsOpen, Is.False, "Back to game closes the page");
            Assert.That(r.S.Runner.Paused, Is.False, "the game runs again");
            Assert.That(items, Is.GreaterThan(20), "background, icons, counts drawn");
            Assert.That(host.OpenMain(1), "the main page opens");
            yield return Frames(4);
            r.Note($"main page: {host.Frame?.Items.Count} canvas items");
            r.Shot("l8_main");
            host.Close();
            Save(r, "l8_menus");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }
    }
}
