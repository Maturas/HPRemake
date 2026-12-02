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
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Experimental (docs/specs/hp2-models-in-hp1.md §10; not the original): the option "HP2 character models (HP1,
    /// experimental)" across HP1 — every mapped character drawn with its HP2 mesh and animations, the speaker's mouth moved
    /// by its lines, blinking, attachments — in a gallery and PlayMode run-throughs (Lev_Tut1, the Flitwick lesson
    /// Lev2_Inc_A, the Quidditch match Lev2_Quid1, the Great Hall cut scenes Lev3_Intro, 3-player co-op in Lev_Tut1).
    /// Evidence: work\logs\unity\hp2models\. Needs HP1 and the HP2 install (work\hp2\install). No sound (tests auto-muted).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Models
    /// </summary>
    public sealed class Hp2ModelsPlayModeTests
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2models");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[Hp2Models] " + s); }

        GameSession Start(string map, int players = 1)
        {
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) { var pad = InputSystem.AddDevice<Gamepad>($"hp2models{i}"); _devices.Add(pad); pads.Add(pad); }
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP1, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = pads.ToArray(), MaxLocalPlayers = players, ReservedLocalPlayers = players, DisableCutSceneSkip = true,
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

        /// <summary>A capture from a camera in front of an actor's face (its HP2 visual).</summary>
        void FaceShot(Transform root, string name, float distUU = 45f)
        {
            if (root == null) return;
            var head = FindBone(root, "bip01 Head");
            var go = new GameObject("face camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rt = new RenderTexture(W, H, 24);
                cam.targetTexture = rt;
                cam.fieldOfView = 30f;
                cam.nearClipPlane = 0.02f;
                var target = head != null ? head.position : root.position + Vector3.up * 0.6f;
                var fwd = (root.rotation * (UnrealSpace.ToUnity(100f, 0f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                go.transform.position = target + fwd * (distUU * UnrealSpace.UnitScale) + Vector3.up * (5f * UnrealSpace.UnitScale);
                go.transform.LookAt(target);
                WriteCamera(cam, rt, name);
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        void WriteCamera(Camera cam, RenderTexture rt, string name)
        {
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

        /// <summary>The names of the characters whose mouths are open now.</summary>
        static IEnumerable<string> Talking(GameSession s) => s.Presenter.TalkingNow.Select(id => s.Presenter.Hp2CharacterOf(id)?.Name ?? $"#{id}");

        /// <summary>Runs the simulation until the cut scenes stop (or <paramref name="maxTicks"/>), logging talkers/subtitles, shots every <paramref name="shotEvery"/> ticks.</summary>
        IEnumerator RunCutScenes(GameSession s, string tag, int maxTicks, int shotEvery, HashSet<string> talkers, HashSet<string> lines, Action<int> onTalker = null)
        {
            int guard = 0;
            while (!s.HPSim.InCutScene(0) && guard++ < 600) { s.Runner.StepOnce(); if (guard % 3 == 0) yield return null; }
            int shots = 0, lastShot = -shotEvery;
            var firstTalkShot = new HashSet<string>();
            for (int k = 0; k < maxTicks && s.HPSim.InCutScene(0); k++)
            {
                s.Runner.StepOnce();
                if (k % 3 != 0) continue;
                yield return null;
                var sub = s.Hud.SubtitleForView(0, -1);
                if (sub != null) lines.Add(sub);
                foreach (var id in s.Presenter.TalkingNow.ToList())
                {
                    string n = s.Presenter.Hp2CharacterOf(id)?.Name ?? $"#{id}";
                    talkers.Add(n);
                    if (firstTalkShot.Add(n) && firstTalkShot.Count <= 6)
                    {
                        Shot(s, $"{tag}_talking_{San(n)}");
                        FaceShot(s.Presenter.Hp2VisualOf(id), $"{tag}_face_{San(n)}");
                        onTalker?.Invoke(id);
                    }
                }
                if (k - lastShot >= shotEvery && shots < 8) { lastShot = k; shots++; Shot(s, $"{tag}_cut_{shots:00}"); }
            }
        }

        static string San(string n) => new string(n.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray());

        void Census(GameSession s, string when)
        {
            var list = s.Presenter.DescribeHp2Characters();
            Note($"{when}: {list.Count} HP2 characters drawn");
            foreach (var l in list) Note("  " + l);
        }

        Application.LogCallback Errors(List<string> errors) => (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };

        // ------------------------------------------------------------------------------------------ gallery

        /// <summary>
        /// One capture per mapped character (in Lev_Tut1's entrance hall, lit by the level): HP1's mesh in its idle | HP2's
        /// mesh in the mapped idle | HP2's mesh in the mapped "Talk" with the mouth open; plus a contact sheet.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Gallery()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            TempSettings();
            var s = Start("Lev_Tut1");
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            yield return Frames(3);
            for (int k = 0; k < 18000 && (k < 60 || s.HPSim.InCutScene(0)); k++) s.Runner.StepOnce();
            s.Runner.ResetInterpolation();
            yield return Frames(3);
            var hp1 = GameContentSource.Shared;
            var hp2 = GameContentSource.SharedHp2;
            var harryAnim = hp2.Meshes.Get(Hp2Characters.HarryMesh)?.Data?.Animation;
            int harryId = s.HPSim.Host.PawnOf(0).ActorId;
            Assert.That(s.Poses.TryGetPose(harryId, out var hs));
            float yaw = hs.Yaw * Mathf.PI * 2f / 65536f;
            float fx = Mathf.Cos(yaw), fy = Mathf.Sin(yaw), lx = -fy, ly = fx;
            var root = new GameObject("gallery");
            var shots = new List<string>();
            try
            {
                var seen = new HashSet<Hp2Character>();
                foreach (var (hp1Name, c) in Hp2Characters.All)
                {
                    if (!seen.Add(c)) continue;
                    MeshAsset a1 = null;
                    foreach (var pkg in new[] { "HarryPotter.", "HPModels." }) { try { a1 = hp1.Meshes.Get(pkg + hp1Name); } catch { } if (a1 != null) break; }
                    var a2 = hp2.Meshes.Get(c.Mesh);
                    if (a2 == null) { Note($"{c.Name}: HP2 mesh {c.Mesh} not found"); continue; }
                    var figures = new List<(UnrealAnimator Anim, float X, float Y, float Z)>();
                    float h1 = a1 != null ? (a1.Data.Lod.BoundingBox.Max.Z - a1.Data.Lod.BoundingBox.Min.Z) * a1.Data.Lod.Scale.Z : 0f;
                    float h2 = (a2.Data.Lod.BoundingBox.Max.Z - a2.Data.Lod.BoundingBox.Min.Z) * a2.Data.Lod.Scale.Z;
                    float scale2 = h1 > 1f && h2 > 1f ? Mathf.Clamp(h1 / h2, 0.5f, 2f) : 1f;
                    float tall = Mathf.Max(h1, h2 * scale2, 40f);
                    float dist = 100f + tall * 0.6f, gap = Mathf.Max(55f, tall * 0.55f);
                    float cx = hs.X + fx * dist, cy = hs.Y + fy * dist, floor = hs.Z - hs.CollisionHeight;
                    string idleName = null, seq1 = null, seq2 = null, seq3 = null;
                    for (int i = 0; i < 3; i++)
                    {
                        bool isHp1 = i == 0;
                        var asset = isHp1 ? a1 : a2;
                        if (asset == null) continue;
                        var src = isHp1 ? hp1 : hp2;
                        var go = new GameObject($"{c.Name} {i}");
                        go.transform.SetParent(root.transform, false);
                        float ds = isHp1 ? 1f : scale2;
                        var anim = MeshFactory.Instantiate(asset, LevelBuilder.BuildMeshMaterials(src, asset, null, null, 0), go.transform, ds);
                        anim.Playing = false;
                        float off = (i - 1) * gap;
                        float bottom = (asset.Data.Lod.BoundingBox.Min.Z - asset.Data.Lod.Origin.Z) * asset.Data.Lod.Scale.Z * ds;
                        float x = cx + lx * off, y = cy + ly * off, z = floor - bottom;
                        go.transform.SetPositionAndRotation(UnrealSpace.ToUnity(x, y, z), UnrealSpace.ToUnity(0, hs.Yaw + 32768, 0));
                        if (isHp1)
                        {
                            foreach (var n in new[] { "Breathe", "breath", "Idle", "hover", "Fly", "idleslow", "Walk" })
                                if (asset.SequenceIndex(n) >= 0) { idleName = n; break; }
                            int si = idleName != null ? asset.SequenceIndex(idleName) : -1;
                            if (si >= 0) { anim.Sequence = si; anim.Time = 0.3f * anim.Length; }
                            seq1 = idleName;
                        }
                        else
                        {
                            var alt = c.BorrowHarry && harryAnim != null ? new Unreal.Formats.Meshes.PoseEvaluator(asset.Data.Skeletal, harryAnim) : null;
                            var r = Hp2Characters.Resolve(c, asset, alt, i == 1 ? (idleName ?? "Breathe") : "Talk");
                            if (r.Valid)
                            {
                                if (r.Alt) { anim.AltEvaluator = alt; anim.AltSequence = r.Index; } else anim.Sequence = r.Index;
                                anim.Time = (r.Hold >= 0 ? r.Hold : 0.3f) * anim.Length;
                            }
                            if (i == 2) anim.SetChannel(1, "mouth_root", "mouth_anim", 0.6f);
                            if (i == 1) seq2 = r.Name; else seq3 = r.Name;
                        }
                        anim.Apply();
                        var rend = anim.GetComponent<Renderer>() ?? go.GetComponentInChildren<SkinnedMeshRenderer>();
                        if (rend != null && s.Level != null && LightingController.Active != null)
                            FaithfulLighting.ShadeActor(s.Level, rend, UnrealSpace.ToUnity(x, y, z + tall * 0.5f), 1f, 0, false, LightingController.Active.TimeSeconds, false, 1f, 170);
                        figures.Add((anim, x, y, z));
                    }
                    // Camera: behind Harry's spot, looking at the middle figure's chest.
                    var camGo = new GameObject("gallery camera");
                    try
                    {
                        // The level's own characters (Dumbledore stands by Harry after the intro) and the presenter's visuals
                        // are hidden for the capture.
                        var hidden = new List<GameObject>();
                        foreach (var lv in s.Level.Actors)
                            if (lv != null && lv.Animator != null && lv.gameObject.activeSelf) { lv.gameObject.SetActive(false); hidden.Add(lv.gameObject); }
                        foreach (Transform t in s.Presenter.transform)
                            if (t.gameObject.activeSelf) { t.gameObject.SetActive(false); hidden.Add(t.gameObject); }
                        var cam = camGo.AddComponent<Camera>();
                        var rt = new RenderTexture(W, H, 24);
                        cam.targetTexture = rt;
                        cam.fieldOfView = 2f * Mathf.Atan((tall * 0.75f) / (dist + 40f)) * Mathf.Rad2Deg;
                        cam.nearClipPlane = 0.02f;
                        var look = UnrealSpace.ToUnity(cx, cy, floor + tall * 0.5f);
                        camGo.transform.position = UnrealSpace.ToUnity(hs.X - fx * 40f, hs.Y - fy * 40f, floor + tall * 0.55f);
                        camGo.transform.LookAt(look);
                        string name = $"gallery_{San(c.Name)}";
                        WriteCamera(cam, rt, name);
                        shots.Add(name);
                        foreach (var g in hidden) g.SetActive(true);
                    }
                    finally { UnityEngine.Object.Destroy(camGo); }
                    Note($"{c.Name}: HP1 {hp1Name} ({(a1 != null ? seq1 : "not found")}) | HP2 {c.Mesh} scale {scale2:0.###} idle {seq2}, talk {seq3}");
                    foreach (Transform t in root.transform) UnityEngine.Object.Destroy(t.gameObject);
                    yield return null;
                }
                // Contact sheet: 4 columns of half-size captures.
                int cols = 4, cw = W / 2, ch = H / 2, rows = (shots.Count + cols - 1) / cols;
                var sheet = new Texture2D(cols * cw, rows * ch, TextureFormat.RGB24, false);
                for (int i = 0; i < shots.Count; i++)
                {
                    var t = new Texture2D(2, 2);
                    t.LoadImage(File.ReadAllBytes(Path.Combine(Dir(), shots[i] + ".png")));
                    int ox = (i % cols) * cw, oy = (rows - 1 - i / cols) * ch;
                    for (int yy = 0; yy < ch; yy++)
                        for (int xx = 0; xx < cw; xx++) sheet.SetPixel(ox + xx, oy + yy, t.GetPixel(xx * 2, yy * 2));
                    UnityEngine.Object.Destroy(t);
                }
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(Dir(), "gallery_sheet.png"), sheet.EncodeToPNG());
                UnityEngine.Object.Destroy(sheet);
                Assert.That(shots.Count, Is.GreaterThanOrEqualTo(25), "a capture per mapped character");
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
                File.WriteAllText(Path.Combine(Dir(), "gallery.log"), _log.ToString());
            }
        }

        // ------------------------------------------------------------------------------------------ Lev_Tut1

        /// <summary>
        /// Lev_Tut1 with the option on: every mapped character is drawn with its HP2 mesh, the intro's speaker (Dumbledore)
        /// moves his mouth with his lines, characters blink, Harry runs/jumps with HP2 animations and holds his wand; option
        /// off brings back every HP1 mesh and level view.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev_Tut1_RunThrough()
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
                Census(s, "start");
                Assert.That(s.Presenter.PlayerMeshOf(0), Is.EqualTo("hp2:" + Hp2Characters.HarryMesh));
                var talkers = new HashSet<string>();
                var lines = new HashSet<string>();
                yield return RunCutScenes(s, "tut1", 18000, 600, talkers, lines);
                Note($"intro talkers: {string.Join(", ", talkers)}");
                Note($"intro subtitles: {string.Join(" | ", lines.Take(10))}");
                Assert.That(talkers, Does.Contain("Dumbledore"), "Dumbledore's mouth moves with his lines");
                for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(3);
                Census(s, "after the intro");
                var names = s.Presenter.DescribeHp2Characters();
                foreach (var who in new[] { "Harry", "Dumbledore" })
                    Assert.That(names.Any(n => n.Contains(" " + who + " ")), $"{who} is drawn as an HP2 character");
                Shot(s, "tut1_after_intro");
                int harryId = s.HPSim.Host.PawnOf(0).ActorId;
                var weapon = s.Presenter.WeaponOf(harryId);
                Note($"wand drawn: {weapon != null && weapon.activeInHierarchy}");

                // Run forward, jump: the HP2 sequences drawn for HP1's.
                var pad = (Gamepad)_devices[0];
                var seqs = new HashSet<string>();
                int blinks = 0;
                s.Runner.AutoRun = true;
                float t0 = Time.realtimeSinceStartup;
                int frame = 0;
                while (Time.realtimeSinceStartup - t0 < 4f)
                {
                    var st = new GamepadState { leftStick = new Vector2(0f, 1f) };
                    if (frame % 40 == 20) st = st.WithButton(GamepadButton.South);
                    InputSystem.QueueStateEvent(pad, st);
                    yield return null;
                    frame++;
                    seqs.Add(s.Presenter.AnimSource(harryId) + "/" + s.Presenter.AnimatorOf(harryId)?.SequenceName);
                    if (s.Presenter.BlinksDrawn > 0) blinks++;
                    if (frame == 60) Shot(s, "tut1_running");
                }
                InputSystem.QueueStateEvent(pad, new GamepadState());
                s.Runner.AutoRun = false;
                yield return Frames(2);
                Note($"Harry's sequences while running/jumping: {string.Join(", ", seqs)}");
                Note($"frames with a blink drawn: {blinks}");
                Assert.That(seqs.Any(x => x.Contains("/run")), "HP2 run drawn");
                Assert.That(blinks, Is.GreaterThan(0), "HP2 characters blink");

                // Option off: exactly HP1 again.
                settings.Set(c => c.Hp1Pc.Hp2CharacterModels = false);
                s.Runner.StepOnce();
                yield return Frames(3);
                Census(s, "option off");
                Assert.That(s.Presenter.DescribeHp2Characters(), Is.Empty, "no HP2 visual with the option off");
                Assert.That(s.Presenter.PlayerMeshOf(0), Is.EqualTo(ActorPresenter.SlotMeshes[0]).IgnoreCase);
                Shot(s, "tut1_option_off");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), "tut1.log"), _log.ToString());
            }
        }

        /// <summary>Generic run-through: the level's opening cut scenes with the option on, talkers and captures logged.</summary>
        IEnumerator RunLevel(string map, string tag, int maxTicks, int shotEvery, string[] mustDraw, string[] mustTalk, int afterTicks = 300)
        {
            var settings = TempSettings();
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = true; c.ModernSubtitles = true; c.SubtitleSpeakers = true; });
            var errors = new List<string>();
            var onLog = Errors(errors);
            Application.logMessageReceived += onLog;
            try
            {
                var s = Start(map);
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);
                Census(s, "start");
                var talkers = new HashSet<string>();
                var lines = new HashSet<string>();
                yield return RunCutScenes(s, tag, maxTicks, shotEvery, talkers, lines);
                Note($"talkers: {string.Join(", ", talkers)}");
                Note($"subtitles: {string.Join(" | ", lines.Take(12))}");
                for (int k = 0; k < afterTicks; k++) { s.Runner.StepOnce(); if (k % 30 == 0) yield return null; }
                s.Runner.ResetInterpolation();
                yield return Frames(3);
                Census(s, "after the cut scenes");
                Shot(s, tag + "_after");
                var names = s.Presenter.DescribeHp2Characters();
                foreach (var who in mustDraw) Assert.That(names.Any(n => n.Contains(" " + who)), $"{who} is drawn as an HP2 character");
                foreach (var who in mustTalk) Assert.That(talkers, Does.Contain(who), $"{who}'s mouth moves with the lines");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), tag + ".log"), _log.ToString());
            }
        }

        /// <summary>A lesson: Lev2_Inc_A (Sprout's Incendio lesson in the greenhouse; Ron, Hermione, Neville, gnomes). Lev_Tut3's Flitwick lesson starts only when Harry walks into the classroom.</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev2_Inc_A_Lesson()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            yield return RunLevel("Lev2_Inc_A", "inca_lesson", 15000, 600, new[] { "Harry", "Sprout" }, new[] { "Sprout" });
        }

        /// <summary>A broom level: Lev2_Quid1 (Harry on his broom → HP2 Quidditch Harry with its broom; the players).</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev2_Quid1_Broom()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            yield return RunLevel("Lev2_Quid1", "quid1_broom", 6000, 400, new[] { "Harry (broom)", "Quidditch player" }, Array.Empty<string>(), 900);
        }

        /// <summary>A cut-scene-heavy level: Lev3_Intro (the Great Hall: Fred, George, Ron, Hermione, Snape, students).</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev3_Intro_CutScenes()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            yield return RunLevel("Lev3_Intro", "intro3_cuts", 20000, 700, new[] { "Harry", "Ron" }, Array.Empty<string>());
        }

        // ------------------------------------------------------------------------------------------ co-op

        /// <summary>3-player co-op in Lev_Tut1: players 2/3 (Harry pawns) drawn as HP2's Ron and Hermione with their wands,
        /// running and jumping with HP2 animations (jump borrowed from HP2 Harry's set).</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev_Tut1_Coop3()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            var settings = TempSettings();
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = true; c.ModernSubtitles = true; c.SubtitleSpeakers = true; });
            var errors = new List<string>();
            var onLog = Errors(errors);
            Application.logMessageReceived += onLog;
            try
            {
                var s = Start("Lev_Tut1", 3);
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);
                for (int k = 0; k < 18000 && (k < 60 || s.HPSim.InCutScene(0)); k++) { s.Runner.StepOnce(); if (k % 60 == 0) yield return null; }
                for (int k = 0; k < 60; k++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(3);
                for (int p = 0; p < 3; p++) Note($"player {p + 1}: {s.Presenter.PlayerMeshOf(p)} — {s.Presenter.DescribeHp2Swap(p)}");
                Assert.That(s.Presenter.PlayerMeshOf(1), Is.EqualTo("hp2:HPModels.skronMesh"));
                Assert.That(s.Presenter.PlayerMeshOf(2), Is.EqualTo("hp2:HPModels.skhermioneMesh"));
                Shot(s, "coop3_start");
                var seqs = new[] { new HashSet<string>(), new HashSet<string>(), new HashSet<string>() };
                s.Runner.AutoRun = true;
                float t0 = Time.realtimeSinceStartup;
                int frame = 0;
                while (Time.realtimeSinceStartup - t0 < 4f)
                {
                    for (int p = 0; p < 3; p++)
                    {
                        var st = new GamepadState { leftStick = new Vector2(p == 1 ? 0.7f : p == 2 ? -0.7f : 0f, 1f) };
                        if (frame % 16 == 8 + p * 2) st = st.WithButton(GamepadButton.South);
                        InputSystem.QueueStateEvent((Gamepad)_devices[p], st);
                    }
                    yield return null;
                    frame++;
                    for (int p = 0; p < 3; p++)
                    {
                        var pawn = s.HPSim.Host.PawnOf(p);
                        if (pawn != null) seqs[p].Add(s.Presenter.AnimSource(pawn.ActorId) + "/" + s.Presenter.AnimatorOf(pawn.ActorId)?.SequenceName);
                    }
                    if (frame == 20) Shot(s, "coop3_running");
                    if (frame == 32) Shot(s, "coop3_jumping");
                }
                for (int p = 0; p < 3; p++) InputSystem.QueueStateEvent((Gamepad)_devices[p], new GamepadState());
                s.Runner.AutoRun = false;
                yield return Frames(2);
                for (int p = 0; p < 3; p++)
                {
                    Note($"player {p + 1} sequences: {string.Join(", ", seqs[p])}");
                    var pawn = s.HPSim.Host.PawnOf(p);
                    var w = pawn != null ? s.Presenter.WeaponOf(pawn.ActorId) : null;
                    Note($"player {p + 1} wand drawn: {w != null && w.activeInHierarchy}");
                    FaceShot(s.Presenter.PlayerTransform(p), $"coop3_face_p{p + 1}", 70f);
                }
                Assert.That(seqs[1].Any(x => x.Contains("/run")), "Ron runs with HP2's run");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), "coop3.log"), _log.ToString());
            }
        }
    }
}
