using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP1.HPBase;
using HP.Sim.Engine;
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
    /// Experimental option "HP2 character models (HP1, experimental)" — owner feedback 2026-11-14 on the first build
    /// (docs/specs/hp2-models-in-hp1.md §10.7): students textured with HP2's house skins, run loops at HP2's own length,
    /// casting with HP2's CastAim/cast on the upper body (right hand), speakers idle with an occasional gesture, Fred and
    /// George's mouths with their lines (the twin the cut scene makes talk). Evidence: work\logs\unity\hp2models_fixes\.
    /// Needs HP1 and the HP2 install. No sound (tests auto-muted).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2ModelsFixes
    /// </summary>
    public sealed class Hp2ModelsFixesPlayModeTests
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2models_fixes");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[Hp2Fixes] " + s); }

        GameSession Start(string map)
        {
            var pad = InputSystem.AddDevice<Gamepad>("hp2fixes0");
            _devices.Add(pad);
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP1, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, DisableCutSceneSkip = true,
            });
            _cleanup.Add(s);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            return s;
        }

        void Shot(GameSession s, string name)
        {
            foreach (var lp in s.Locals.Players)
                if (lp.View != null && lp.View.Camera.enabled && lp.View.Camera.targetTexture != null) { lp.View.UpdateNow(); lp.View.Camera.Render(); }
            File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), s.CapturePng());
            Note($"shot {name} (tick {s.Sim.Tick})");
        }

        static Transform FindBone(Transform root, string name)
        {
            if (root == null) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        /// <summary>A capture from a camera in front of an actor (its HP2 visual), aimed at <paramref name="bone"/>.</summary>
        void FrontShot(Transform root, string name, float distUU, string bone = "bip01 Head", float sideUU = 0f)
        {
            if (root == null) return;
            var b = FindBone(root, bone);
            var go = new GameObject("front camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rt = new RenderTexture(W, H, 24);
                cam.targetTexture = rt;
                cam.fieldOfView = 35f;
                cam.nearClipPlane = 0.02f;
                var target = b != null ? b.position : root.position + Vector3.up * 0.6f;
                var fwd = (root.rotation * (UnrealSpace.ToUnity(100f, 0f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                var side = (root.rotation * (UnrealSpace.ToUnity(0f, 100f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                go.transform.position = target + fwd * (distUU * UnrealSpace.UnitScale) + side * (sideUU * UnrealSpace.UnitScale) + Vector3.up * (5f * UnrealSpace.UnitScale);
                go.transform.LookAt(target);
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                Note($"shot {name}");
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        static IEnumerable<(int Id, string Name)> Drawn(GameSession s) =>
            s.Presenter.DescribeHp2Characters().Select(l =>
            {
                int sp = l.IndexOf(' ');
                int.TryParse(l.Substring(0, sp), out int id);
                var c = s.Presenter.Hp2CharacterOf(id);
                return (id, c?.Name ?? "?");
            });

        Application.LogCallback Errors(List<string> errors) => (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };

        static string San(string n) => new string(n.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray());

        /// <summary>
        /// Lev_Tut1, option on: (2) every generic student is drawn with HP2 skins (no untextured slot); (5) Dumbledore's
        /// intro lines: the HP2 gesture plays now and then, idle-talk most of the time; (3) Harry's run: HP2's run cycle
        /// rate against HP1's (HP2 cycles/s ≈ HP1 cycles/s · 0.633/1.233); (4) casting: the channel draws CastAim/cast (not
        /// HP2's left-hand greeting "wave"), the right (wand) hand raised; option off: HP1 again.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev_Tut1_Fixes()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            var settings = TempSettings();
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = true; c.ModernSubtitles = true; c.SubtitleSpeakers = true; c.Hp1Pc.ModernControls = true; });
            var errors = new List<string>();
            var onLog = Errors(errors);
            Application.logMessageReceived += onLog;
            try
            {
                var s = Start("Lev_Tut1");
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);

                // (2) Students' skins.
                int students = 0, untextured = 0;
                foreach (var (id, name) in Drawn(s).ToList())
                {
                    if (!name.StartsWith("Student") && !name.StartsWith("Slytherin")) continue;
                    students++;
                    var root = s.Presenter.Hp2VisualOf(id);
                    var texs = new List<string>();
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                        foreach (var m in r.sharedMaterials)
                        {
                            var t = m != null && m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                            texs.Add(t != null ? t.name : "(none)");
                            if (t == null || t.name.IndexOf("skhp2_gen", StringComparison.OrdinalIgnoreCase) < 0) untextured++;
                        }
                    s.Poses.TryGetPose(id, out var st);
                    Note($"student {id} {name} class {st.ClassName}: {string.Join(", ", texs)}");
                }
                Note($"students: {students}, slots without an HP2 skin: {untextured}");
                Assert.That(students, Is.GreaterThan(0));
                Assert.That(untextured, Is.EqualTo(0), "every student slot has an HP2 house skin");

                // (5) The intro: Dumbledore talks; count gesture vs idle-talk frames while his mouth moves.
                int guard = 0;
                while (!s.HPSim.InCutScene(0) && guard++ < 600) { s.Runner.StepOnce(); if (guard % 3 == 0) yield return null; }
                int gestureFrames = 0, idleTalkFrames = 0, otherTalk = 0, gestureStarts = 0;
                string lastSrc = null;
                bool gestureShot = false, idleShot = false;
                int dumbledore = Drawn(s).FirstOrDefault(x => x.Name == "Dumbledore").Id;
                var sources = new Dictionary<string, int>();
                for (int k = 0; k < 18000 && s.HPSim.InCutScene(0); k++)
                {
                    s.Runner.StepOnce();
                    if (k % 3 != 0) continue;
                    yield return null;
                    string src = s.Presenter.AnimSource(dumbledore) ?? "";
                    if (!s.Presenter.TalkingNow.Contains(dumbledore)) continue;
                    sources[src] = sources.TryGetValue(src, out int n) ? n + 1 : 1;
                    if (src.StartsWith("talk-gesture")) { gestureFrames++; if (lastSrc == null || !lastSrc.StartsWith("talk-gesture")) gestureStarts++; }
                    else if (src.StartsWith("talk-idle")) idleTalkFrames++;
                    else otherTalk++;
                    lastSrc = src;
                    var vis = s.Presenter.Hp2VisualOf(dumbledore);
                    if (!gestureShot && src.StartsWith("talk-gesture") && k > 60) { gestureShot = true; Shot(s, "tut1_dumbledore_gesture"); FrontShot(vis, "tut1_dumbledore_gesture_front", 160f, "bip01 Spine2"); }
                    if (!idleShot && src.StartsWith("talk-idle")) { idleShot = true; Shot(s, "tut1_dumbledore_idletalk"); FrontShot(vis, "tut1_dumbledore_idletalk_front", 160f, "bip01 Spine2"); }
                }
                Note($"Dumbledore while talking: gesture frames {gestureFrames} ({gestureStarts} gestures), idle-talk frames {idleTalkFrames}, other {otherTalk}");
                foreach (var kv in sources.OrderByDescending(x => x.Value)) Note($"  {kv.Key}: {kv.Value}");
                Assert.That(idleTalkFrames, Is.GreaterThan(gestureFrames), "speakers mostly idle-talk");
                Assert.That(gestureStarts, Is.GreaterThan(0), "a gesture now and then");

                for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(3);
                var w = s.HPSim.World;
                HP.Game.HP1.StoryEngine.StopCutScenes(w);
                foreach (var cs in w.AllActors<CutScene>()) cs.bCanPlay = false;
                Shot(s, "tut1_after_intro");
                foreach (var (id, name) in Drawn(s).Where(x => x.Name.StartsWith("Student")).Take(2).ToList())
                    FrontShot(s.Presenter.Hp2VisualOf(id), $"tut1_student_{id}", 110f, "bip01 Spine2");

                // (3) Run: HP2's run cycle against HP1's.
                int harryId = s.HPSim.Host.PawnOf(0).ActorId;
                var pad = (Gamepad)_devices[0];
                var anim = s.Presenter.AnimatorOf(harryId);
                float hp1Cycles = 0f, hp2Cycles = 0f, runTime = 0f, lastHp1 = -1f, lastHp2 = -1f;
                for (int f = 0; f < 150; f++)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(0f, 1f) });
                    yield return null;
                    s.Runner.StepOnce();
                    s.Poses.TryGetPose(harryId, out var hs);
                    bool running = string.Equals(hs.AnimSequence, "run", StringComparison.OrdinalIgnoreCase) && anim.SequenceName == "run";
                    float a1 = Mathf.Clamp01(hs.AnimFrame), a2 = anim.Length > 0 ? anim.Time / anim.Length : 0f;
                    if (running && lastHp1 >= 0f)
                    {
                        float d1 = a1 - lastHp1; if (d1 < -0.5f) d1 += 1f;
                        float d2 = a2 - lastHp2; if (d2 < -0.5f) d2 += 1f;
                        if (d1 >= 0f && d2 >= 0f) { hp1Cycles += d1; hp2Cycles += d2; runTime += (float)HPRemake.Simulation.SimClock.TickSeconds; }
                    }
                    lastHp1 = running ? a1 : -1f;
                    lastHp2 = a2;
                    if (f == 90) { Shot(s, "tut1_running"); FrontShot(s.Presenter.PlayerTransform(0), "tut1_running_side", 140f, "bip01 Pelvis", 120f); }
                }
                InputSystem.QueueStateEvent(pad, new GamepadState());
                Note($"run: {runTime:0.00} s sim time, HP1 run {hp1Cycles / Mathf.Max(runTime, 0.01f):0.00} cycles/s, HP2 run drawn {hp2Cycles / Mathf.Max(runTime, 0.01f):0.00} cycles/s " +
                     $"(HP2 at its own length: {hp1Cycles / Mathf.Max(runTime, 0.01f) * 0.6333f / 1.2333f:0.00})");
                Assert.That(runTime, Is.GreaterThan(1f), "Harry ran");
                Assert.That(hp2Cycles / hp1Cycles, Is.EqualTo(0.6333f / 1.2333f).Within(0.12f), "HP2's run plays at its own length");
                for (int f = 0; f < 30; f++) { InputSystem.QueueStateEvent(pad, new GamepadState()); yield return null; s.Runner.StepOnce(); }

                // (4) Casting (modern controls: the aim channel loops HP1's "wave").
                var chans = new HashSet<string>();
                float rightUp = 0f, leftUp = 0f;
                for (int f = 0; f < 45; f++)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState { rightTrigger = 1f });
                    yield return null;
                    s.Runner.StepOnce();
                    foreach (var c in anim.DescribeChannels()) chans.Add(c.Substring(c.IndexOf(' ') + 1).Split('@')[0]);
                }
                var harryRoot = s.Presenter.PlayerTransform(0);
                var rh = FindBone(harryRoot, "bip01 R Hand"); var lh = FindBone(harryRoot, "bip01 L Hand"); var pel = FindBone(harryRoot, "bip01 Pelvis");
                if (rh != null && lh != null && pel != null) { rightUp = (rh.position.y - pel.position.y) / UnrealSpace.UnitScale; leftUp = (lh.position.y - pel.position.y) / UnrealSpace.UnitScale; }
                Note($"aiming: channels {string.Join(", ", chans)}; right hand {rightUp:0.0} uu above the pelvis, left hand {leftUp:0.0}");
                Shot(s, "tut1_cast_aim");
                FrontShot(harryRoot, "tut1_cast_aim_front", 110f, "bip01 Spine2", 40f);
                for (int f = 0; f < 12; f++)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    s.Runner.StepOnce();
                    foreach (var c in anim.DescribeChannels()) chans.Add(c.Substring(c.IndexOf(' ') + 1).Split('@')[0]);
                    if (f == 5) FrontShot(harryRoot, "tut1_cast_release_front", 110f, "bip01 Spine2", 40f);
                }
                Note($"cast: channels seen {string.Join(", ", chans)}");
                Assert.That(chans.Any(c => c.EndsWith(":CastAim")), "aiming draws HP2's CastAim on the channel");
                Assert.That(chans.Any(c => c.EndsWith(":wave")), Is.False, "never HP2's greeting wave");
                Assert.That(rightUp, Is.GreaterThan(leftUp), "the wand (right) hand is the raised one");

                // Option off: HP1 again.
                settings.Set(c => c.Hp1Pc.Hp2CharacterModels = false);
                s.Runner.StepOnce();
                yield return Frames(3);
                Assert.That(s.Presenter.DescribeHp2Characters(), Is.Empty, "no HP2 visual with the option off");
                Assert.That(s.Presenter.PlayerMeshOf(0), Is.EqualTo(ActorPresenter.SlotMeshes[0]).IgnoreCase);
                Shot(s, "tut1_option_off");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), "tut1_fixes.log"), _log.ToString());
            }
        }

        /// <summary>
        /// (7) Fred and George: Lev_Tut1's jumping lesson (CutScene54: "Talk FRED_GEORGE_007", "Talk3 FRED_GEORGE_009" …)
        /// started with Harry placed at its mark. The lines' IDs name both twins; the cut scene makes one twin talk per
        /// line (CUT_TALK → baseChar.CutDoTalk), and that twin's HP2 mouth moves.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev_Tut1_TwinsTalk()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            var settings = TempSettings();
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = true; c.ModernSubtitles = true; c.SubtitleSpeakers = true; });
            var errors = new List<string>();
            var onLog = Errors(errors);
            Application.logMessageReceived += onLog;
            try
            {
                var s = Start("Lev_Tut1");
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);
                for (int k = 0; k < 18000 && (k < 60 || s.HPSim.InCutScene(0)); k++) { s.Runner.StepOnce(); if (k % 60 == 0) yield return null; }
                for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                var w = s.HPSim.World;
                HP.Game.HP1.StoryEngine.StopCutScenes(w);
                CutScene cut = null;
                foreach (var cs in w.AllActors<CutScene>())
                {
                    if (string.Equals(cs.ObjectName.Text, "CutScene54", StringComparison.OrdinalIgnoreCase)) cut = cs;
                    else cs.bCanPlay = false;
                }
                Assert.That(cut, Is.Not.Null, "Lev_Tut1 CutScene54");
                Actor mark = null;
                foreach (var a in w.AllActors<Actor>()) if (string.Equals(a.ObjectName.Text, "CutMark18", StringComparison.OrdinalIgnoreCase)) { mark = a; break; }
                var h = s.HPSim.Host.PawnOf(0);
                if (mark != null) h.SetLocation(mark.Location);
                Note($"Harry placed at {(mark != null ? mark.ObjectName.Text : "(no mark)")}; starting {cut.ObjectName}");
                cut.bCanPlay = true;
                cut.StartPlaying();
                var talkers = new List<string>();
                string lastLine = null;
                var shots = new HashSet<string>();
                for (int k = 0; k < 9000; k++)
                {
                    s.Runner.StepOnce();
                    if (k % 3 != 0) continue;
                    yield return null;
                    var sub = s.Hud.SubtitleForView(0, -1);
                    foreach (var id in s.Presenter.TalkingNow.ToList())
                    {
                        var c = s.Presenter.Hp2CharacterOf(id);
                        s.Poses.TryGetPose(id, out var st);
                        string entry = $"{c?.Name ?? "#" + id} (actor {id}, sim {st.AnimSequence}) — {sub}";
                        if (sub != lastLine || talkers.Count == 0 || !talkers[talkers.Count - 1].StartsWith(c?.Name ?? "#"))
                        {
                            talkers.Add(entry);
                            lastLine = sub;
                            string tag = $"twins_{San(c?.Name ?? "x")}_{talkers.Count:00}";
                            if ((c?.Name == "Fred" || c?.Name == "George") && shots.Count < 6 && shots.Add(tag))
                            {
                                Shot(s, tag);
                                FrontShot(s.Presenter.Hp2VisualOf(id), tag + "_face", 45f);
                            }
                        }
                    }
                    if (k > 600 && !cut.bPlaying) break;
                }
                foreach (var t in talkers) Note("talker: " + t);
                Assert.That(talkers.Any(t => t.StartsWith("Fred") || t.StartsWith("George")), "a twin's mouth moves with the twins' lines");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), "twins.log"), _log.ToString());
            }
        }
    }
}
