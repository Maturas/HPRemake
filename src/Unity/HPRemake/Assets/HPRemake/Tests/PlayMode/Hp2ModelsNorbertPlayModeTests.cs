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
    /// **Not the original (experimental option "HP2 character models (HP1, experimental)", owner's call 2026-11-18;
    /// docs/specs/hp2-models-in-hp1.md §10.3):** Lev2_fire1's Norbert scene (NorbertHatchCutscene, Hagrid's hut) — Hagrid with
    /// Norbert (Hub2.CutHagridNorbert, HPModels.skHagridNorbertMesh) drawn as HP2's Hagrid holding HP1's Norbert
    /// (HPModels.sknorbertMesh) on his left forearm/hand, the arm posed by HP1's sequence; option off: HP1's mesh as before.
    /// Evidence (captures and logs): work\logs\unity\hp2gold\norbert\. Needs HP1 and the HP2 install. No sound (tests auto-muted).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2ModelsNorbert
    /// </summary>
    public sealed class Hp2ModelsNorbertPlayModeTests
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2gold", "norbert");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[Hp2Norbert] " + s); }

        GameSession Start(string map)
        {
            var pad = InputSystem.AddDevice<Gamepad>("hp2norbert0");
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

        /// <summary>A capture from a camera in front of an actor (yaw from the sim), aimed at <paramref name="target"/>.</summary>
        void FrontShot(in SimActorState a, Vector3 target, string name, float distUU, float sideUU)
        {
            var go = new GameObject("front camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rt = new RenderTexture(W, H, 24);
                cam.targetTexture = rt;
                cam.fieldOfView = 40f;
                cam.nearClipPlane = 0.02f;
                var rot = UnrealSpace.ToUnity(0, a.Yaw, 0);
                var fwd = (rot * (UnrealSpace.ToUnity(100f, 0f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                var side = (rot * (UnrealSpace.ToUnity(0f, 100f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                go.transform.position = target + fwd * (distUU * UnrealSpace.UnitScale) + side * (sideUU * UnrealSpace.UnitScale) + Vector3.up * (10f * UnrealSpace.UnitScale);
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

        static int FindActor(GameSession s, string cls)
        {
            var ids = new List<int>();
            s.Poses.CollectIds(ids);
            foreach (var id in ids)
                if (s.Poses.TryGetPose(id, out var st) && string.Equals(st.ClassName, cls, StringComparison.OrdinalIgnoreCase)) return id;
            return 0;
        }

        Application.LogCallback Errors(List<string> errors) => (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };

        /// <summary>
        /// Plays Lev2_fire1's NorbertHatchCutscene (started by its event once the arrival scenes are over, as the M4.2 tour's
        /// f1_hatch beat) up to Hagrid's last line; captures the game camera and close-ups of Hagrid with Norbert when he
        /// picks Norbert up, breathes and talks. Option on: drawn as HP2's Hagrid, Norbert held at the left hand throughout
        /// (the item root within 30 units of the HP2 hand bone), the arm posed by HP1's sequence. Option off: HP1's mesh.
        /// </summary>
        IEnumerator RunNorbertScene(bool hp2, string tag)
        {
            var settings = TempSettings();
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = hp2; c.ModernSubtitles = true; c.SubtitleSpeakers = true; });
            var errors = new List<string>();
            var onLog = Errors(errors);
            Application.logMessageReceived += onLog;
            try
            {
                var s = Start("Lev2_fire1");
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);
                for (int k = 0; k < 12000 && (k < 60 || s.HPSim.InCutScene(0)); k++) { s.Runner.StepOnce(); if (k % 30 == 0) yield return null; }
                Note($"arrival scenes over at tick {s.Sim.Tick}");
                s.HPSim.DebugTriggerEvent("NorbertHatchCutscene");
                s.Runner.ResetInterpolation();
                int id = FindActor(s, "CutHagridNorbert");
                Assert.That(id, Is.Not.EqualTo(0), "CutHagridNorbert is in the level");
                var seqSeen = new List<string>();
                var shotSeqs = new HashSet<string>();
                float maxDist = 0f, minDist = float.MaxValue;
                int heldFrames = 0, visibleFrames = 0;
                string lastSeq = null, drawnAs = null;
                bool pickedUp = false;   // before the pick-up the actor waits out of sight (no captures there)
                int seqStart = 0;
                for (int k = 0; k < 4200; k++)
                {
                    string map = s.Options.Map;
                    s.Runner.StepOnce();
                    if (s.Options.Map != map) { Note($"travel to {s.Options.Map} at tick {s.Sim.Tick}"); break; }
                    if (k % 3 != 0) continue;
                    yield return null;
                    if (!s.Poses.TryGetPose(id, out var st)) continue;
                    if (st.AnimSequence != lastSeq) { lastSeq = st.AnimSequence; seqStart = k; seqSeen.Add($"{st.AnimSequence}@{s.Sim.Tick}{(st.Hidden ? " hidden" : "")}"); }
                    if (st.Hidden) continue;
                    visibleFrames++;
                    if (hp2)
                    {
                        drawnAs ??= s.Presenter.Hp2CharacterOf(id)?.Name;
                        var (item, hand) = s.Presenter.Hp2HeldOf(id);
                        if (item != null && hand != null && item.gameObject.activeInHierarchy)
                        {
                            heldFrames++;
                            float d = Vector3.Distance(item.position, hand.position) / UnrealSpace.UnitScale;
                            maxDist = Mathf.Max(maxDist, d);
                            minDist = Mathf.Min(minDist, d);
                        }
                    }
                    // A capture per sequence the actor plays (once it has played a little while), and the pick-up half way.
                    string seqKey = (st.AnimSequence ?? "none").ToLowerInvariant();
                    bool mid = seqKey == "pickupnorbert" || k - seqStart >= 24;   // the sim plays the pick-up for only ~15 ticks
                    if (seqKey == "pickupnorbert") pickedUp = true;
                    if (pickedUp && mid && shotSeqs.Add(seqKey) && shotSeqs.Count <= 6)
                    {
                        string n = $"{tag}_{seqKey}";
                        Shot(s, n);
                        var root = hp2 ? s.Presenter.Hp2VisualOf(id) : s.Presenter.VisualOf(id)?.transform;
                        var hb = FindBone(root, hp2 ? "bip01 L Hand" : "Bip01 L Hand");
                        var target = hb != null ? hb.position : UnrealSpace.ToUnity(st.X, st.Y, st.Z);
                        FrontShot(st, target, n + "_front", 150f, 0f);
                        FrontShot(st, target, n + "_left", 110f, -90f);
                        var anim = s.Presenter.AnimatorOf(id);
                        Note($"{seqKey} frame {st.AnimFrame:0.00}: drawn {s.Presenter.AnimSource(id)}/{anim?.SequenceName}, channels [{(anim != null ? string.Join("; ", anim.DescribeChannels()) : "")}]" +
                             (hp2 && s.Presenter.Hp2HeldOf(id).Item != null ? $", Norbert root {s.Presenter.Hp2HeldOf(id).Item.position} hand {s.Presenter.Hp2HeldOf(id).Hand.position}, Norbert scale {s.Presenter.Hp2HeldOf(id).Item.lossyScale.x / UnrealSpace.UnitScale:0.###}" : ""));
                    }
                }
                Note($"sequences: {string.Join(", ", seqSeen)}");
                Note($"visible frames {visibleFrames}, held frames {heldFrames}, Norbert root to hand {minDist:0.0}..{maxDist:0.0} units");
                Note("HP2 characters: " + string.Join(" | ", s.Presenter.DescribeHp2Characters()));
                Assert.That(visibleFrames, Is.GreaterThan(0), "Hagrid with Norbert appears in the scene");
                if (hp2)
                {
                    Assert.That(drawnAs, Is.EqualTo("Hagrid (Norbert)"), "drawn as HP2's Hagrid");
                    Assert.That(heldFrames, Is.EqualTo(visibleFrames), "Norbert drawn whenever Hagrid is");
                    Assert.That(maxDist, Is.LessThan(30f), "Norbert stays at Hagrid's left hand");
                    Assert.That(seqSeen.Any(x => x.StartsWith("pickupnorbert", StringComparison.OrdinalIgnoreCase)), "the pick-up was played");
                }
                else Assert.That(s.Presenter.DescribeHp2Characters(), Is.Empty, "no HP2 visual with the option off");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), tag + ".log"), _log.ToString());
            }
        }

        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev2_fire1_HagridHoldsNorbert_OptionOn()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            yield return RunNorbertScene(true, "norbert_on");
        }

        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev2_fire1_HagridNorbert_OptionOff()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            yield return RunNorbertScene(false, "norbert_off");
        }
    }
}
