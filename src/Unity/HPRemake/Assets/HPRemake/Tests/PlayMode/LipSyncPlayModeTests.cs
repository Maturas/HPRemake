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
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Experimental research (docs/PLAN.md §5, docs/specs/hp2-models-in-hp1.md; not the original): HP2's Harry model and
    /// animations on HP1's player 1 in Lev_Tut1 with a mouth driven by an envelope derived from his voice, and the speaker
    /// names of the modern subtitles (owner feedback L16) in HP1 and HP2. Evidence (log, captures): work\logs\unity\lipsync\.
    /// Needs HP1 and the HP2 install (work\hp2\install).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter LipSync
    /// </summary>
    public sealed class LipSyncPlayModeTests
    {
        const int W = 960, H = 540;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            _log.Clear();
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "lipsync");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[LipSync] " + s); }

        GameSession Start(string map, Unreal.Formats.Core.GameId game)
        {
            var pad = InputSystem.AddDevice<Gamepad>("lipsync0");
            _devices.Add(pad);
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = game, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
            });
            _cleanup.Add(s);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            return s;
        }

        /// <summary>A capture from a camera in front of player 1's face (the HP1 camera shows his back after the intro).</summary>
        void FaceShot(GameSession s, string name, Transform head)
        {
            var go = new GameObject("face camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rt = new RenderTexture(W, H, 24);
                cam.targetTexture = rt;
                cam.fieldOfView = 30f;
                cam.nearClipPlane = 0.02f;
                var root = s.Presenter.PlayerTransform(0);
                var target = head != null ? head.position : root.position + Vector3.up * 0.6f;
                // The actor's facing: Unreal +X, which UnrealSpace maps to Unity +Z (Unity x, y, z = Unreal Y, Z, X).
                var fwd = (root.rotation * (UnrealSpace.ToUnity(100f, 0f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                float dist = 40f * UnrealSpace.UnitScale;
                go.transform.position = target + fwd * dist + Vector3.up * (5f * UnrealSpace.UnitScale);
                go.transform.LookAt(target);
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                Note($"shot {name} (tick {s.Sim.Tick})");
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        static Transform FindBone(Transform root, string name)
        {
            if (root == null) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        /// <summary>
        /// Lev_Tut1, the option on: player 1 is drawn with HPModels.skharryMesh, posed from the simulation through the
        /// sequence map (intro: breath → Idle), the intro's lines carry "Dumbledore:" in the modern subtitle, Harry's own
        /// voice (an HP1 HAR_emotes sound played on his actor) moves his HP2 jaw, and switching the option off brings back
        /// HP1's mesh.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev_Tut1_Hp2HarryLipSyncAndSpeakerNames()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            var settings = TempSettings();
            Assert.That(settings.Current.Hp1Pc.Hp2CharacterModels, Is.False, "the option is off by default");
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = true; c.ModernSubtitles = true; c.SubtitleSpeakers = true; });
            var errors = new List<string>();
            Application.LogCallback onLog = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };
            Application.logMessageReceived += onLog;
            try
            {
                var s = Start("Lev_Tut1", Unreal.Formats.Core.GameId.HP1);
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);
                Assert.That(s.Presenter.PlayerMeshOf(0), Is.EqualTo("hp2:" + ActorPresenter.Hp2HarryMesh), "player 1 is drawn with HP2's Harry");

                // The intro (Dumbledore's lines): speaker names, the mapped sequences.
                var lines = new HashSet<string>();
                var sources = new HashSet<string>();
                int guard = 0;
                while (!s.HPSim.InCutScene(0) && guard++ < 900) { s.Runner.StepOnce(); if (guard % 3 == 0) yield return null; }
                bool introShot = false;
                for (int k = 0; k < 3600 && s.HPSim.InCutScene(0); k++)
                {
                    s.Runner.StepOnce();
                    if (k % 3 != 0) continue;
                    yield return null;
                    var sub = s.Hud.SubtitleForView(0, -1);
                    if (sub != null) lines.Add(sub);
                    var src = s.Presenter.AnimSource(s.HPSim.Host.PawnOf(0).ActorId);
                    if (src != null) sources.Add(src + "/" + s.Presenter.AnimatorOf(s.HPSim.Host.PawnOf(0).ActorId)?.SequenceName);
                    if (!introShot && sub != null && sub.StartsWith("Dumbledore:")) { File.WriteAllBytes(Path.Combine(Dir(), "lipsync_tut1_intro_subtitle.png"), s.CapturePng()); introShot = true; }
                }
                Note($"intro subtitles: {string.Join(" | ", lines.Take(8))}");
                Note($"player 1 anim sources: {string.Join(", ", sources)}");
                Note($"swap: {s.Presenter.DescribeHp2Swap(0)}");
                Assert.That(lines.Any(l => l.StartsWith("Dumbledore: ")), "the intro's lines are named Dumbledore's");
                Assert.That(sources.Any(x => x.StartsWith("sim")), "Harry's HP2 mesh is posed from the simulation");

                // Run out the intro, then Harry stands in Idle (HP1 breath).
                for (int k = 0; k < 18000 && s.HPSim.InCutScene(0); k++) s.Runner.StepOnce();
                for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(3);
                int harryId = s.HPSim.Host.PawnOf(0).ActorId;
                Note($"after the intro: {s.Presenter.DescribeHp2Swap(0)}");
                var root = s.Presenter.PlayerTransform(0);
                var jaw = FindBone(root, "jaw_bone");
                var head = FindBone(root, "bip01 Head");
                Assert.That(jaw, Is.Not.Null, "HP2 Harry has a jaw bone");
                FaceShot(s, "lipsync_tut1_hp2harry_face_rest", head);
                var weapon = s.Presenter.WeaponOf(harryId);
                Note($"wand drawn: {weapon != null && weapon.activeInHierarchy}");

                // Harry's own voice: an HP1 HAR_emotes sound played on his actor (as Harry.Mount plays its pull-up grunts).
                var p = s.HPSim.Host.PawnOf(0).Location;
                s.Audio.OnTick(new[] { new SimEvent { Type = "PlaySound", Data = "HPSounds.HAR_emotes.woohoo1", ActorId = harryId, Slot = 3, Volume = 1f, Pitch = 1f, Radius = 1000f, X = p.X, Y = p.Y, Z = p.Z, Tick = s.Sim.Tick } });
                var rest = jaw.localRotation;
                float maxAngle = 0f;
                int mouthFrames = 0;
                bool talkShot = false;
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 2.5f)
                {
                    yield return null;
                    if (s.Presenter.MouthsDrawn > 0) mouthFrames++;
                    float a = Quaternion.Angle(rest, jaw.localRotation);
                    if (a > maxAngle) maxAngle = a;
                    if (!talkShot && a > 4f) { FaceShot(s, "lipsync_tut1_hp2harry_face_talking", head); talkShot = true; }
                }
                Note($"woohoo1 on Harry: mouth channel drawn {mouthFrames} frames, jaw moved up to {maxAngle:0.0}°");
                Assert.That(mouthFrames, Is.GreaterThan(0), "Harry's mouth channel is drawn while his voice plays");
                Assert.That(maxAngle, Is.GreaterThan(1f), "the jaw moves");

                // A line of someone else played on Harry (HP1 plays every voice on him) does not move his mouth.
                s.Audio.OnTick(new[] { new SimEvent { Type = "PlaySound", Data = "AllDialog.111DumbledoreInfo2", ActorId = harryId, Slot = 3, Volume = 1f, Pitch = 1f, Radius = 20000f, X = p.X, Y = p.Y, Z = p.Z, Tick = s.Sim.Tick } });
                int other = 0;
                for (int i = 0; i < 40; i++) { yield return null; if (s.Presenter.MouthsDrawn > 0 && s.Audio.Playing().Any(x => x.StartsWith("AllDialog"))) other++; }
                // mouth_rest after a line counts as a drawn mouth channel: check the jaw stays at rest instead.
                float otherAngle = Quaternion.Angle(rest, jaw.localRotation);
                Note($"Dumbledore's line on Harry: jaw {otherAngle:0.0}° from rest");
                Assert.That(otherAngle, Is.LessThan(maxAngle * 0.5f + 0.5f), "another speaker's line does not open Harry's mouth");

                // Option off: HP1's mesh again.
                settings.Set(c => c.Hp1Pc.Hp2CharacterModels = false);
                s.Runner.StepOnce();
                yield return Frames(3);
                Note($"option off: player 1 mesh {s.Presenter.PlayerMeshOf(0)}");
                Assert.That(s.Presenter.PlayerMeshOf(0), Is.EqualTo(ActorPresenter.SlotMeshes[0]).IgnoreCase);
                FaceShot(s, "lipsync_tut1_hp1harry_face", FindBone(s.Presenter.PlayerTransform(0), "Harry Head"));
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), "lipsync_tut1.log"), _log.ToString());
            }
        }

        /// <summary>L16 on HP2: PrivetDr's opening with modern subtitles — Dobby's lines are named, the narrator's are not.</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator PrivetDr_SpeakerNames()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            var settings = TempSettings();
            settings.Set(c => { c.ModernSubtitles = true; c.SubtitleSpeakers = true; });
            try
            {
                var s = Start("PrivetDr", Unreal.Formats.Core.GameId.HP2);
                Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
                yield return Frames(3);
                var lines = new List<string>();
                for (int k = 0; k < 3000; k++)
                {
                    s.Runner.StepOnce();
                    if (k % 3 != 0) continue;
                    yield return null;
                    var sub = s.Hud.SubtitleForView(0, -1);
                    if (sub != null && (lines.Count == 0 || lines[lines.Count - 1] != sub)) lines.Add(sub);
                }
                Note("PrivetDr subtitles: " + string.Join(" | ", lines));
                Assert.That(lines.Any(l => l.StartsWith("Dobby: ")), "Dobby's lines carry his name");
            }
            finally { File.WriteAllText(Path.Combine(Dir(), "lipsync_privetdr_speakers.log"), _log.ToString()); }
        }
    }
}
