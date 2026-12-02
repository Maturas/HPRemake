using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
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
    /// Owner feedback on the Hogwarts Express (H3.3 N1–N14, agent hp3playfix), checked with REAL input devices: a virtual
    /// keyboard and mouse joined as the keyboard-and-mouse player, their state events going through the Input System,
    /// GameplayControls, LocalPlayers and the session's input path into the HP3 simulation (no ScriptedInput).
    /// • N13: aiming with mouse motion and casting with the left mouse button opens the Alohomora padlock (0020).
    /// • N7: the compartment door slides open in the intro and the kids run out (captures at the door).
    /// • N6: Space skips a line, holding the left mouse button 3 s runs the NOBYPASS intro to its end.
    /// Captures and logs: work\logs\unity\hp3_unity\n_fixes\. Needs HP3\.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3PlayFix
    /// </summary>
    public sealed class Hp3PlayFixPlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "n_fixes", sub);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public string Dir;
            public Keyboard Kb;
            public Mouse Mouse;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Hp3Simulation Sim => S.Hp3Sim;
            public World W => Sim.World;

            public void Shot(string name)
            {
                var png = S.CapturePng(Ui.UiTexture);
                File.WriteAllBytes(Path.Combine(Dir, $"{name}_t{S.Sim.Tick}.png"), png);
                Note($"shot {name}");
            }

            public void Note(string what)
            {
                var h = Sim?.PawnOf(0);
                Log.AppendLine($"{S.Sim.Tick},{what},{(h != null ? $"{h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}" : "-")},cut {KWCutScene.Playing(W)?.ScriptFileName},step {Sim?.LastStepMs:0.0} ms max {Sim?.MaxStepMs:0.0}");
            }
        }

        IEnumerator Start(Run r, string map)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            // The batch editor has no focus: virtual devices only feed the game with IgnoreFocus (as Feedback1113UiPlayModeTests).
            _bg = InputSystem.settings.backgroundBehavior;
            _ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            r.Kb = InputSystem.AddDevice<Keyboard>("hp3fixkb");
            r.Mouse = InputSystem.AddDevice<Mouse>("hp3fixmouse");
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = true, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new Gamepad[0], MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
            };
            r.S = GameSession.Create(opt);
            Assert.That(r.S.Hp3Sim, Is.Not.Null, r.S.Message);
            r.S.Runner.AutoRun = false;
            r.S.AutoSaves = false;
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            yield return Frames(3);
            var lp = r.S.Locals.Players.FirstOrDefault();
            r.Note($"local player {lp?.Slot} scheme {lp?.Scheme} devices {string.Join(",", lp?.Devices.Select(d => d.name) ?? new string[0])}");
            Assert.That(lp, Is.Not.Null, "the keyboard-and-mouse player joined");
            Assert.That(lp.Devices, Does.Contain(r.Mouse), "the virtual mouse is the player's");
        }

        InputSettings.BackgroundBehavior _bg;
        InputSettings.EditorInputBehaviorInPlayMode _ed;

        void Finish(Run r, string name)
        {
            InputSystem.settings.backgroundBehavior = _bg;
            InputSystem.settings.editorInputBehaviorInPlayMode = _ed;
            r.Note("end");
            File.WriteAllText(Path.Combine(r.Dir, name + ".log"), r.Log.ToString());
            Debug.Log($"[HP3 fix test] {name}:\n{r.Log}");
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            if (r.Kb != null) InputSystem.RemoveDevice(r.Kb);
            if (r.Mouse != null) InputSystem.RemoveDevice(r.Mouse);
            DestroySettings();
        }

        /// <summary>One frame of device state, then one simulation tick (the frame's input becomes the tick's).</summary>
        static IEnumerator Tick(Run r, MouseState? mouse = null, KeyboardState? kb = null)
        {
            InputSystem.QueueStateEvent(r.Mouse, mouse ?? new MouseState());
            InputSystem.QueueStateEvent(r.Kb, kb ?? new KeyboardState());
            yield return null;
            r.S.Runner.StepOnce();
        }

        static IEnumerator Ticks(Run r, int n, Func<int, bool> until = null)
        {
            for (int k = 0; k < n; k++)
            {
                if (until != null && until(k)) yield break;
                yield return Tick(r);
            }
        }

        /// <summary>
        /// N7 + N13: the intro plays (captures while the door is open and the kids run out), then harry is placed at the
        /// 0020 tutorial trigger, and the player aims at the padlock's AlohomoraTrigger with mouse motion while holding the
        /// left mouse button, releasing on the lock-on: the Alohomora spell flies and PadlockADispatch fires.
        /// </summary>
        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3PlayFix_IntroDoor_And_MouseCast()
        {
            var r = new Run { Dir = OutDir("cast") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            var d1 = (Mover)w.Actors.First(a => a != null && a.ObjectName == "Mover13");
            var closed = d1.Location;
            float maxOpen = 0f;
            var shots = new HashSet<int> { 900, 60 * 78 + 40, 60 * 79 + 30, 60 * 80 + 20, 60 * 81 + 30 };
            int t = 0;
            bool sawCut = false;
            for (; t < 60 * 150; t++)
            {
                // Batch-friendly: one frame per 4 ticks during the intro (the devices are idle).
                if (t % 4 == 0) yield return Tick(r); else r.S.Runner.StepOnce();
                maxOpen = Mathf.Max(maxOpen, (d1.Location - closed).Size());
                bool cut = r.Sim.InCutScene(0);
                sawCut |= cut;
                if (shots.Contains(t))
                {
                    r.S.Runner.ResetInterpolation(); yield return Frames(2);
                    if (t == 900)
                    {
                        // N1: the Grim on its rock (the presenter's KW bAlignBottom drop now also for PHYS_None pawns).
                        var dog = w.AllActors<Pawn>().FirstOrDefault(p => p.GetType().Name == "BlackDog");
                        r.Shot("intro_grim");
                        r.Note($"grim {dog?.ObjectName} phys {dog?.Physics} at {dog?.Location}");
                    }
                    else { r.Shot($"intro_door_{t}"); r.Note($"door {(d1.Location - closed).Size():0} UU open"); }
                }
                if (sawCut && !cut) break;
            }
            r.Note($"intro ended after {t / 60f:0.0} s; the door opened {maxOpen:0} UU");
            var kids = w.AllActors<KWPawn>().Where(p => p.Tag == "Ron" || p.Tag == "Hermione" || p == w.Level.PlayerHeroActor).ToList();
            foreach (var k in kids) r.Note($"{k.ObjectName} at {k.Location}");
            yield return Ticks(r, 60);
            r.Shot("after_intro");

            // 0020: the Alohomora tutorial (placed at its trigger like the run-through; walking is not the subject).
            var hc = Hp3Game.GetHeroController(w);
            var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
            hc.Pawn.SetLocation(t2.Location + new Vector(0, 0, 10));
            yield return Ticks(r, 30);
            string tut = KWCutScene.Playing(w)?.ScriptFileName;
            r.Note("0020 started: " + tut);
            yield return Ticks(r, 60 * 120, k => KWCutScene.Playing(w) == null);
            yield return Ticks(r, 30);
            var alo = w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
            var dispatch = (HP.Game.HP3.kwGame.Dispatcher)w.Actors.First(a => a != null && a.ObjectName == "Dispatcher7");
            r.Note($"aim at {alo.ObjectName} (active {((Trigger)alo).bInitiallyActive}); cursor {hc.Cursor?.GetType().Name} {hc.Cursor?.GetStateName()}");

            // Aim with mouse motion (a feedback loop on the camera's error; the counts-to-yaw gain is measured as it goes),
            // the left button held from the 20th frame; release once the spell cursor has locked on.
            Actor locked = null;
            float gainYaw = 40f, gainPitch = 40f;
            int lastYaw = hc.Rotation.Yaw, lastPitch = hc.Rotation.Pitch;
            float lastCx = 0, lastCy = 0;
            bool firedSeen = false;
            for (int k = 0; k < 60 * 6 && locked == null; k++)
            {
                int dyaw = (short)(hc.Rotation.Yaw - lastYaw), dpit = (short)(hc.Rotation.Pitch - lastPitch);
                if (Mathf.Abs(lastCx) >= 1f && Mathf.Abs(dyaw) > 0) gainYaw = Mathf.Clamp(0.7f * gainYaw + 0.3f * Mathf.Abs(dyaw / lastCx), 5f, 400f);
                if (Mathf.Abs(lastCy) >= 1f && Mathf.Abs(dpit) > 0) gainPitch = Mathf.Clamp(0.7f * gainPitch + 0.3f * Mathf.Abs(dpit / lastCy), 5f, 400f);
                lastYaw = hc.Rotation.Yaw; lastPitch = hc.Rotation.Pitch;
                var cam = hc.rCameraRot();
                var want = (alo.Location - hc.vCameraStart()).Rotation();
                int ey = (short)(want.Yaw - cam.Yaw), ep = (short)(want.Pitch - cam.Pitch);
                float cx = Mathf.Clamp(0.4f * ey / gainYaw, -40f, 40f), cy = Mathf.Clamp(0.4f * ep / gainPitch, -40f, 40f);
                lastCx = cx; lastCy = cy;
                var ms = new MouseState { delta = new Vector2(cx, cy) };
                if (k >= 20) ms = ms.WithButton(MouseButton.Left);
                yield return Tick(r, ms);
                if (k >= 20 && hc.bFire != 0) firedSeen = true;
                if (k == 50) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("aiming"); }
                if (hc.Cursor is SpellCursor sc && sc.aCurrentTarget != null) locked = sc.aCurrentTarget;
                if (k % 30 == 0)
                {
                    var lp = r.S.Locals.Players[0];
                    r.Note($"aim k{k}: err yaw {ey} pitch {ep}; mouse {cx:0.0},{cy:0.0}; gains {gainYaw:0},{gainPitch:0}; bFire {hc.bFire}; cursor {hc.Cursor?.GetStateName()}; " +
                           $"device left {r.Mouse.leftButton.isPressed} action Cast {lp.Controls.AltFire.IsPressed()} suppressed {lp.LastSuppressed} menu {r.S.MenuOpen}");
                }
            }
            r.Note($"locked {locked?.ObjectName}; bFire seen while the left button was held: {firedSeen}");
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("locked");
            bool spellSeen = false, dispatched = false;
            for (int k = 0; k < 60 * 4; k++)
            {
                yield return Tick(r);   // the left button released
                foreach (var s in w.AllActors<baseSpell>()) if (s.IsInState("StateFlying")) spellSeen = true;
                if (dispatch.IsInState("Dispatch") || dispatch.outEventIndex > 0) dispatched = true;
                if (k == 20 || k == 90) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"cast_{k}"); }
            }
            r.Note($"spell flew {spellSeen}, PadlockADispatch {dispatched}, scene {KWCutScene.Playing(w)?.ScriptFileName}");
            yield return Ticks(r, 60 * 60, k => KWCutScene.Playing(w) == null && k > 30);

            // N10: Space jumps; the jump animation (channel 1: takeoff, air, landing) is what the presenter draws.
            var jumpSeqs = new List<string>();
            yield return Tick(r, null, new KeyboardState(Key.Space));
            for (int k = 0; k < 90; k++)
            {
                yield return Tick(r);
                var vis = r.S.Presenter.PlayerTransform(0)?.GetComponentInChildren<UnrealAnimator>();
                string seq = vis != null && vis.Sequence >= 0 ? vis.Asset.Sequence(vis.Sequence).Name : "-";
                if (jumpSeqs.Count == 0 || jumpSeqs[jumpSeqs.Count - 1] != seq) jumpSeqs.Add(seq);
                if (k == 12 || k == 30) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"jump_{k}"); }
            }
            r.Note("jump drawn: " + string.Join(" > ", jumpSeqs));
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "cast");
            Assert.That(maxOpen, Is.GreaterThanOrEqualTo(60f), "N7: the compartment door slid open in the intro");
            foreach (var k in kids) Assert.That(k.Location.Y, Is.LessThan(-60f), $"N7: {k.ObjectName} ran out into the corridor");
            Assert.That(tut, Is.EqualTo("0020ADV1ALOTUT"));
            Assert.That(firedSeen, "N13: the left mouse button holds HP3's bFire");
            Assert.That(locked, Is.SameAs(alo), "N13: the spell cursor locked onto the padlock");
            Assert.That(spellSeen, "N13: the Alohomora spell flew");
            Assert.That(dispatched, "N13: the padlock's dispatcher fired");
            Assert.That(jumpSeqs.Any(q => q.StartsWith("Jump", StringComparison.OrdinalIgnoreCase)), "N10: the jump animation is drawn: " + string.Join(" > ", jumpSeqs));
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
            Assert.That(errors, Is.Empty, "logged errors: " + string.Join(" | ", errors.Take(5)));
        }

        /// <summary>
        /// N6: in the NOBYPASS intro, a Space press skips the current line (CutSkipLog "line@"), holding the left mouse
        /// button for 3 s runs the scene to its end (the session's sequence skip, "seq@" … "seqend@"), and harry is
        /// controllable afterwards.
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3PlayFix_SkipIntro()
        {
            var r = new Run { Dir = OutDir("skip") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            for (int k = 0; k < 60 * 6; k++) { if (k % 4 == 0) yield return Tick(r); else r.S.Runner.StepOnce(); }
            Assert.That(r.Sim.InCutScene(0), "the intro plays");
            string sub0 = r.Sim.ReadSubtitle(0);
            r.Note("before skip: subtitle " + sub0);
            // A Space press (tap): the current line.
            yield return Tick(r, null, new KeyboardState(Key.Space));
            yield return Tick(r);
            yield return Tick(r);
            r.Note($"after the press: log {string.Join(",", r.S.CutSkipLog)} subtitle {r.Sim.ReadSubtitle(0)}");
            bool lineSkipped = r.S.CutSkipLog.Any(l => l.StartsWith("line@"));
            // Hold the left mouse button: after 3 s (real time) the sequence skip starts and runs over several frames.
            float t0 = Time.realtimeSinceStartup;
            int introTick = r.S.Sim.Tick;
            while (Time.realtimeSinceStartup - t0 < 30f && (r.S.CutSceneSkipping || r.Sim.InCutScene(0)))
            {
                InputSystem.QueueStateEvent(r.Mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;

            }
            InputSystem.QueueStateEvent(r.Mouse, new MouseState());
            yield return null;
            float took = Time.realtimeSinceStartup - t0;
            r.Note($"held {took:0.0} s real; skip log {string.Join(",", r.S.CutSkipLog)}; in cut scene {r.Sim.InCutScene(0)}; ticks {r.S.Sim.Tick - introTick}");
            yield return Ticks(r, 60);
            r.Shot("after_skip");
            var c = r.Sim.Host.ControllerOf(0);
            r.Note($"controller {c?.GetType().Name} {c?.GetStateName()}");
            // harry walks afterwards (W held).
            var h = r.Sim.PawnOf(0);
            var p0 = h.Location;
            for (int k = 0; k < 60; k++) yield return Tick(r, null, new KeyboardState(Key.W));
            float walked = (h.Location - p0).Size();
            r.Note($"walked {walked:0} UU with W");
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "skip");
            Assert.That(lineSkipped, "N6: a Space press skipped a line");
            Assert.That(r.S.CutSkipLog.Any(l => l.StartsWith("seq@")), "N6: the hold started the sequence skip");
            Assert.That(r.S.CutSkipLog.Any(l => l.StartsWith("seqend@")), "N6: the sequence skip ended");
            Assert.That(r.Sim.InCutScene(0), Is.False, "N6: the intro is over");
            Assert.That(c?.GetStateName().ToString(), Is.EqualTo("PlayerWalking"));
            Assert.That(walked, Is.GreaterThan(30f), "harry is controllable after the skip");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
            Assert.That(errors, Is.Empty, "logged errors: " + string.Join(" | ", errors.Take(5)));
        }
    }
}
