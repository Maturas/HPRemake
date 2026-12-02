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
    /// Owner feedback FB1119 L73/L74 (agent hp2basil): the Adv12Chamber Basilisk in the live session (GameSession →
    /// Hp2Simulation → presenter). Golden adv12_basilisk's steps (docs/milestones/H2.10.md §1): Harry on the chamber floor
    /// touches CutScene1, the intro is skipped (HP2's skip key), the first battle, BeatBoss → 17170VoldRevealedV2 → the
    /// second battle from the holes, BeatBoss → the victory scene → Grandstaircase_hub. Evidence (captures, logs) in
    /// work\logs\unity\hp2_unity\fb_basil\. Muted (editor tests, -mute; music checked by clip state), windowed, no focus.
    ///   Unity -batchmode -mute -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Basilisk
    /// </summary>
    public sealed class Hp2BasiliskPlayModeTests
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
            var hp2 = GameContentSource.FindHp2Root();
            if (hp1 == null && hp2 != null) repo = Path.GetFullPath(Path.Combine(hp2, "..", "..", ".."));
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "fb_basil");
            Directory.CreateDirectory(d);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public bool Skip = true;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry => Sim?.Host.PawnOf(0) as harry;
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[FB basil] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        IEnumerator Start(Run r, bool finalMusic)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            var settings = TempSettings();
            settings.Set(x => x.Hp2Pc.BasiliskFinalMusic = finalMusic);
            _logErrors = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            Application.logMessageReceived += _logErrors;
            var pad = InputSystem.AddDevice<Gamepad>("basilpad0");
            _devices.Add(pad);
            r.S = GameSession.Create(new SessionOptions
            {
                Map = "Adv12Chamber", Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = false,
                ScriptedInput = (tick, slot) =>
                {
                    var f = PlayerInputFrame.Neutral;
                    if (r.Skip && slot == 0 && r.Sim != null && r.Sim.InCutScene(0)) { f.Buttons |= PlayerButtons.SkipCutScene; if (tick % 20 == 0) f.Pressed |= PlayerButtons.SkipCutScene; }
                    return f;
                },
            });
            _cleanup.Add(r.S);
            Assert.That(r.S.Hp2Sim, Is.Not.Null, r.S.Message);
            r.S.AutoSaves = false;
            r.S.Audio.EventLog = new List<string>();
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            _cleanup.Add(r.Ui);
            yield return Frames(3);
        }

        static IEnumerator Step(Run r, int ticks, Func<int, bool> each = null)
        {
            r.S.Runner.AutoRun = false;
            for (int k = 0; k < ticks; k++)
            {
                r.S.Runner.StepOnce();
                if (each != null && each(r.S.Sim.Tick)) yield break;
                if (k % 3 == 0) yield return null;
            }
        }

        static IEnumerator Settle(Run r) { r.S.Runner.ResetInterpolation(); yield return Frames(3); }

        static Actor Find(Run r, string name) => r.Sim.World.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.ObjectName.Text == name);

        static void Place(Pawn h, Vector at, int yaw)
        {
            Assert.That(h.XLevel.FarMoveActor(h, at), $"could not place {h.ObjectName} at {at}");
            var rot = new Rotator(0, yaw, 0);
            h.Rotation = rot; h.DesiredRotation = rot;
            if (h is PlayerPawn pp) pp.ViewRotation = rot;
            if (h is harry hp2 && hp2.Cam != null) hp2.Cam.rCurrRotation = hp2.Cam.rDestRotation = rot;
            h.Velocity = Vector.Zero; h.Acceleration = Vector.Zero;
        }

        void Save(Run r, string name) => File.WriteAllText(Path.Combine(Dir(), name + ".log"), r.Log.ToString());

        /// <summary>The Basilisk as simulated and as drawn: state, location, hidden/draw type, body + head-channel sequences;
        /// the visual (active, renderers on and in view, bounds) and its animator.</summary>
        static string Describe(Run r, Basilisk b)
        {
            var sb = new StringBuilder();
            sb.Append($"basil {b.GetStateName()} at {b.Location} hidden={b.bHidden} dt={b.DrawType} mesh={b.Mesh} scale={b.DrawScale} seq={b.AnimSequence}@{b.AnimFrame:0.00}");
            var ch = b._AnimChannel;
            if (ch != null) sb.Append($" ch={ch.AnimSequence}@{ch.AnimFrame:0.00} root={ch.RootBoneName} chdel={ch.bDeleteMe}");
            if (r.S.Presenter.Poses != null && r.S.Presenter.Poses.TryGetPose(b.ActorId, out var s))
                sb.Append($" | pose hidden={s.Hidden} dt={s.DrawType} mesh={s.Mesh} seq={s.AnimSequence}@{s.AnimFrame:0.00} at ({s.X:0},{s.Y:0},{s.Z:0})");
            else sb.Append(" | no pose");
            var go = r.S.Presenter.VisualOf(b.ActorId);
            if (go == null) sb.Append(" | no visual");
            else
            {
                sb.Append($" | visual '{go.name}' active={go.activeInHierarchy} pos={go.transform.position}");
                foreach (var rr in go.GetComponentsInChildren<Renderer>(true))
                    sb.Append($" [r {rr.name} en={rr.enabled} act={rr.gameObject.activeInHierarchy} vis={rr.isVisible} b={rr.bounds.center}/{rr.bounds.size}]");
            }
            var anim = r.S.Presenter.AnimatorOf(b.ActorId);
            if (anim != null) sb.Append($" | anim {anim.SequenceName} t={anim.Time:0.00} playing={anim.Playing} ch={anim.ChannelCount} [{string.Join(";", anim.DescribeChannels())}]");
            else sb.Append(" | no animator");
            return sb.ToString();
        }

        /// <summary>The visual is drawn: active, a renderer on, its bounds around the simulated location.</summary>
        static bool Drawn(Run r, Basilisk b)
        {
            var go = r.S.Presenter.VisualOf(b.ActorId);
            if (go == null || !go.activeInHierarchy) return false;
            foreach (var rr in go.GetComponentsInChildren<Renderer>())
                if (rr.enabled && rr.gameObject.activeInHierarchy && rr.bounds.size.sqrMagnitude > 1f) return true;
            return false;
        }

        /// <summary>Sum of the bone positions (local space) of the drawn skeleton: changes when the pose changes.</summary>
        static Vector3 PoseSignature(Run r, Basilisk b)
        {
            var anim = r.S.Presenter.AnimatorOf(b.ActorId);
            if (anim == null || anim.Bones == null) return Vector3.zero;
            var sum = Vector3.zero;
            var root = anim.transform;
            foreach (var t in anim.Bones) if (t != null) sum += root.InverseTransformPoint(t.position);
            return sum;
        }

        static string Music(Run r) => r.S.Hp2Music != null ? string.Join(",", r.S.Hp2Music.Playing) : "-";

        /// <summary>Drawn / posed sampling over a stretch of the fight.</summary>
        sealed class Watch
        {
            public int Samples, Drawn, PoseChanges, ChannelDrawn;
            public Vector3 Last;
            public readonly HashSet<string> HeadSeqs = new HashSet<string>();
            public void Sample(Run r, Basilisk b)
            {
                Samples++;
                if (Hp2BasiliskPlayModeTests.Drawn(r, b)) Drawn++;
                var sig = PoseSignature(r, b);
                if ((sig - Last).sqrMagnitude > 1e-4f) PoseChanges++;
                Last = sig;
                var anim = r.S.Presenter.AnimatorOf(b.ActorId);
                if (anim != null && anim.ChannelCount > 0) ChannelDrawn++;
                var ch = b._AnimChannel;
                if (ch != null && !ch.AnimSequence.IsNone) HeadSeqs.Add(ch.AnimSequence.Text);
            }
            public override string ToString() => $"drawn {Drawn}/{Samples}, pose changes {PoseChanges}, head channel drawn {ChannelDrawn}, head sequences [{string.Join(",", HeadSeqs)}]";
        }

        /// <summary>Harry on the chamber floor touches CutScene1; the intro is skipped; returns when the first battle runs.</summary>
        IEnumerator ToFirstBattle(Run r, Basilisk basil)
        {
            yield return Step(r, 60);
            Place(r.Harry, new Vector(200f, 0f, -280f), 32768);
            r.Note("start " + Describe(r, basil));
            Find(r, "CutScene1").Touch(r.Harry);
            bool entrance = false;
            yield return Step(r, 9000, t =>
            {
                if (!entrance && basil.AnimSequence.Text == "Entrance") { entrance = true; r.Note("entrance " + Describe(r, basil)); }
                return !basil.bIdleState && !r.Sim.InCutScene(0) && t > 200;
            });
            r.Harry.bFraserMode = true;   // as golden adv12_basilisk: no health taken (a death reloads)
            r.Note("first battle " + Describe(r, basil) + " music=" + Music(r));
        }

        /// <summary>
        /// L73: through the fight the Basilisk is drawn and animates — the first battle (the head channel: idle, taunts,
        /// lunges), the second battle out of a hole, the victory scene — and the fight runs to the level change. L74 off:
        /// the original music: Basil_fight_phase1 in the first battle, Basil_fight_phase2 in the second.
        /// </summary>
        [UnityTest, Timeout(2400000)]
        public IEnumerator Adv12_BasiliskDrawnAndAnimated()
        {
            var r = new Run();
            yield return Start(r, finalMusic: false);
            var basil = (Basilisk)Find(r, "Basilisk1");
            Assert.That(basil, Is.Not.Null, "Basilisk1 placed");
            yield return ToFirstBattle(r, basil);
            yield return Step(r, 30);
            string music1 = Music(r);
            var w1 = new Watch { Last = PoseSignature(r, basil) };
            bool shotLunge = false;
            for (int k = 0; k < 1200 && !shotLunge; k += 10)
            {
                yield return Step(r, 10);
                w1.Sample(r, basil);
                var ch = basil._AnimChannel;
                if (k % 150 == 0) r.Note("battle1 " + Describe(r, basil));
                if (ch != null && ch.AnimSequence.Text.StartsWith("lunge", StringComparison.OrdinalIgnoreCase) && ch.AnimFrame > 0.35f)
                {
                    shotLunge = true;
                    r.Note("lunge " + Describe(r, basil));
                    yield return Settle(r);
                    r.Shot("basil_battle1_lunge");
                }
            }
            for (int k = 0; k < 300; k += 10) { yield return Step(r, 10); w1.Sample(r, basil); }
            yield return Settle(r);
            r.Shot("basil_battle1");
            r.Note($"battle 1: {w1}; music {music1}");
            // the end of the first battle (as the golden: BeatBoss) -> 17170VoldRevealedV2 (skipped) -> the second battle
            basil.BeatBoss();
            yield return Step(r, 4000, t => t % 20 == 0 && basil.bDidFirstBattle && !basil.bIdleState && !r.Sim.InCutScene(0));
            r.Note("second battle " + Describe(r, basil) + " music=" + Music(r));
            var w2 = new Watch { Last = PoseSignature(r, basil) };
            bool shotOut = false;
            int outTicks = 0;
            for (int k = 0; k < 3600 && outTicks < 240; k += 10)
            {
                yield return Step(r, 10);
                if (basil.bHidden) continue;
                outTicks += 10;
                w2.Sample(r, basil);
                if (outTicks % 60 == 0) r.Note("battle2 " + Describe(r, basil));
                if (!shotOut && outTicks >= 60) { shotOut = true; yield return Settle(r); r.Shot("basil_battle2_out"); }
            }
            string music2 = Music(r);
            r.Note($"battle 2 (out of the holes): {w2}; music {music2}");
            basil.BeatBoss();
            string travel = null;
            var w3 = new Watch { Last = PoseSignature(r, basil) };
            bool shotVictory = false;
            r.Skip = false;   // the victory scene plays (its death animation drawn), then is skipped after the capture
            yield return Step(r, 8000, t =>
            {
                if (travel == null && (r.Sim?.PendingTravel != null || r.S.Options.Map != "Adv12Chamber")) { travel = r.Sim?.PendingTravel ?? r.S.Options.Map; r.Note("travel " + travel); return true; }
                if (t % 10 == 0 && r.Sim.InCutScene(0)) w3.Sample(r, basil);
                if (!shotVictory && w3.Samples == 40) { shotVictory = true; r.Note("victory " + Describe(r, basil)); r.Shot("basil_victory"); r.Skip = true; }
                return false;
            });
            r.Note($"victory scene: {w3}; music log {string.Join(" | ", r.S.Hp2Music?.Log ?? new List<string>())}");
            Save(r, "basil_drawn");
            Assert.That(w1.Drawn, Is.EqualTo(w1.Samples), "first battle: the Basilisk is drawn");
            Assert.That(w1.ChannelDrawn, Is.GreaterThan(w1.Samples / 2), "first battle: the head channel is drawn over the body");
            Assert.That(w1.PoseChanges, Is.GreaterThan(w1.Samples / 2), "first battle: the drawn pose animates");
            Assert.That(shotLunge, "a lunge was seen");
            Assert.That(w2.Samples, Is.GreaterThan(0), "second battle: the Basilisk came out of a hole");
            Assert.That(w2.Drawn, Is.EqualTo(w2.Samples), "second battle: drawn while out of the hole");
            Assert.That(w2.PoseChanges, Is.GreaterThan(w2.Samples / 2), "second battle: animates");
            Assert.That(w3.Drawn, Is.GreaterThan(0), "victory scene: drawn");
            Assert.That(music1, Does.Contain(Hp2StreamMusic.BasiliskStage1Song), "setting off: the first stage's own track");
            Assert.That(music2, Does.Contain(Hp2StreamMusic.BasiliskFinalSong), "the final stage's track");
            Assert.That(travel ?? "", Does.Contain("Grandstaircase_hub"), "the victory scene changes the level");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L74 on ("Basilisk: final music throughout", not the original): the first battle plays the final stage's track
        /// (Basil_fight_phase2) in place of Basil_fight_phase1; the simulation's event is unchanged (it still asks for
        /// phase 1). Checked by clip state (muted run).
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator Adv12_BasiliskFinalMusicSetting()
        {
            var r = new Run();
            yield return Start(r, finalMusic: true);
            Assert.That(r.S.Hp2Music.BasiliskFinalMusic, "the session took the setting");
            var basil = (Basilisk)Find(r, "Basilisk1");
            yield return ToFirstBattle(r, basil);
            yield return Step(r, 240);
            string music1 = Music(r);
            var log = string.Join(" | ", r.S.Hp2Music.Log);
            r.Note($"first battle music {music1}; log {log}");
            Save(r, "basil_final_music");
            Assert.That(music1, Does.Contain(Hp2StreamMusic.BasiliskFinalSong), "the final stage's track plays in the first battle");
            Assert.That(music1, Does.Not.Contain(Hp2StreamMusic.BasiliskStage1Song), "the first stage's track does not play");
            Assert.That(log, Does.Contain($"setting: {Hp2StreamMusic.BasiliskStage1Song} -> {Hp2StreamMusic.BasiliskFinalSong}"));
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }
    }
}
