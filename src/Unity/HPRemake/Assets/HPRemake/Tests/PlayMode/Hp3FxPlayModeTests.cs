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
    /// H3.7 (agent hp3fx, owner feedback FB1119 T1–T5) on the Hogwarts Express, muted (-mute; no sound is ever heard: the
    /// checks read the mixer, the music player's log and the presenter's state), with a virtual keyboard and mouse as the
    /// keyboard-and-mouse player (as Hp3PlayFixPlayModeTests).
    /// • T1: the intro's speakers get the 9 viseme blend stages on 'Body__Mouth'; the mouth bones move while a line plays.
    /// • T2: holding the skip runs the intro to its end and its song (hogwarts_intro, Loop=False) stops.
    /// • T5: aiming at the Alohomora padlock shows the spell symbol (SpellGesture drawn with the AlohomoraSpell icon),
    ///   the cast speaks "Alohomora!" (with lip sync) and harry is back in his idle afterwards with no effect left.
    /// Captures and logs: work\logs\unity\hp3_unity\h3_7\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Fx
    /// </summary>
    public sealed class Hp3FxPlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "h3_7", sub);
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
                Log.AppendLine($"{S.Sim.Tick},{what},cut {KWCutScene.Playing(W)?.ScriptFileName}");
            }
        }

        InputSettings.BackgroundBehavior _bg;
        InputSettings.EditorInputBehaviorInPlayMode _ed;

        IEnumerator Start(Run r, string map)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            _bg = InputSystem.settings.backgroundBehavior;
            _ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            r.Kb = InputSystem.AddDevice<Keyboard>("hp3fxkb");
            r.Mouse = InputSystem.AddDevice<Mouse>("hp3fxmouse");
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
        }

        void Finish(Run r, string name)
        {
            InputSystem.settings.backgroundBehavior = _bg;
            InputSystem.settings.editorInputBehaviorInPlayMode = _ed;
            r.Note("end");
            File.WriteAllText(Path.Combine(r.Dir, name + ".log"), r.Log.ToString());
            Debug.Log($"[HP3 H3.7 test] {name}:\n{r.Log}");
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            if (r.Kb != null) InputSystem.RemoveDevice(r.Kb);
            if (r.Mouse != null) InputSystem.RemoveDevice(r.Mouse);
            DestroySettings();
        }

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

        /// <summary>The local rotations (Unity) of the bones from 'Body__Mouth' down, as one vector of angles to the
        /// previous sample: the mouth's motion this frame (degrees summed over its bones).</summary>
        sealed class MouthProbe
        {
            readonly Transform[] _bones;
            Quaternion[] _last;
            public readonly int Count;
            public MouthProbe(UnrealAnimator a)
            {
                var list = new List<Transform>();
                if (a?.Bones != null)
                {
                    var sk = a.Asset.Data.Skeletal;
                    int root = Array.FindIndex(sk.RefSkeleton, b => string.Equals(b.Name, Unreal.Formats.Audio.Hp3LipSync.DefaultMouthBone, StringComparison.OrdinalIgnoreCase));
                    for (int b = 0; b < sk.RefSkeleton.Length && b < a.Bones.Length; b++)
                    {
                        int p = b, guard = 0;
                        while (p >= 0 && p != root && guard++ < 128) { int q = sk.RefSkeleton[p].ParentIndex; if (q == p) { p = -1; break; } p = q; }
                        if (root >= 0 && p == root && b != root) list.Add(a.Bones[b]);
                    }
                }
                _bones = list.ToArray();
                Count = _bones.Length;
            }
            public float Motion()
            {
                if (_bones.Length == 0) return 0f;
                var now = _bones.Select(b => b.localRotation).ToArray();
                float m = 0f;
                if (_last != null) for (int i = 0; i < now.Length; i++) m += Quaternion.Angle(now[i], _last[i]);
                _last = now;
                return m;
            }
        }

        /// <summary>T3 diagnosis: what the view camera sees on a 7×5 grid of rays — every BSP and actor mesh gets a
        /// temporary MeshCollider; the first hits (GameObject names carry the material) are logged.</summary>
        static IEnumerator WindowRays(Run r, string tag)
        {
            var lp = r.S.Locals.Players.FirstOrDefault();
            var cam = lp?.View?.Camera;
            if (cam == null || r.S.Level == null) { r.Note("rays: no camera"); yield break; }
            var added = new List<MeshCollider>();
            foreach (var root in new[] { r.S.Level.BspRoot, r.S.Level.ActorRoot })
                if (root != null)
                    foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                        if (mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                        {
                            var mc = mf.gameObject.AddComponent<MeshCollider>();
                            mc.sharedMesh = mf.sharedMesh;
                            added.Add(mc);
                        }
            yield return null;
            Physics.SyncTransforms();
            for (int j = 0; j < 5; j++)
                for (int i = 0; i < 7; i++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3((i + 0.5f) / 7f, (j + 0.5f) / 5f, 0f));
                    var hits = Physics.RaycastAll(ray, 5000f).OrderBy(h => h.distance).Take(5).ToArray();
                    r.Note($"ray {tag} {i},{j}: " + string.Join(" | ", hits.Select(h => $"{h.distance:0.0} {h.collider.gameObject.name}")));
                }
            foreach (var mc in added) if (mc != null) UnityEngine.Object.Destroy(mc);
            // Every renderer whose bounds a window ray crosses before 30 m (back faces and collider-less draws too).
            var seenR = new HashSet<Renderer>();
            foreach (var rend in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!rend.enabled || !rend.gameObject.activeInHierarchy) continue;
                for (int j = 1; j < 5 && !seenR.Contains(rend); j++)
                    for (int i = 0; i < 7; i++)
                    {
                        var ray = cam.ViewportPointToRay(new Vector3((i + 0.5f) / 7f, (j + 0.5f) / 5f, 0f));
                        if (rend.bounds.IntersectRay(ray, out float dist) && dist < 30f && (dist > 2.5f || rend.bounds.size.magnitude > 50f)) { seenR.Add(rend); break; }
                    }
            }
            foreach (var rend in seenR)
            {
                var mat = rend.sharedMaterial;
                r.Note($"bounds {tag}: {rend.GetType().Name} '{rend.gameObject.name}' parent '{rend.transform.parent?.name}' size {rend.bounds.size} shader {mat?.shader?.name} tex {(mat != null && mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex")?.name : "-")}");
            }
        }

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fx_LipSync_SkipMusic_Cast()
        {
            var r = new Run { Dir = OutDir("express") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            var p = r.S.Presenter;
            var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
            var csv = new StringBuilder("tick,owner,line,AI,E,O,U,CDGKNRSthYZ,L,WQ,MBP,FV,mouthMotionDeg\n");

            // ---- T1: 80 s of the intro (its 13 lines: Hermione, Harry, Ron), every tick drawn (the presenter runs per frame).
            var owners = new Dictionary<int, string>();
            var talkMotion = new Dictionary<int, (double talk, int nt, double quiet, int nq)>();
            var probes = new Dictionary<int, MouthProbe>();
            int framesWithVisemes = 0, stagesMax = 0;
            float peakSum = 0f;
            bool shotTalking = false;
            for (int t = 0; t < 60 * 80; t++)
            {
                yield return Tick(r);
                var lines = new HashSet<string>();
                r.S.Audio.PlayingDialogIds(lines);
                if (p.VisemesNow.Count > 0) framesWithVisemes++;
                stagesMax = Math.Max(stagesMax, p.VisemeStagesDrawn);
                foreach (var pawn in w.AllActors<KWPawn>())
                {
                    if (pawn.Tag != "Harry" && pawn.Tag != "Ron" && pawn.Tag != "Hermione" && pawn != harry) continue;
                    if (!probes.TryGetValue(pawn.ActorId, out var probe)) probes[pawn.ActorId] = probe = new MouthProbe(p.AnimatorOf(pawn.ActorId));
                    float m = probe.Motion();
                    bool talking = p.VisemesNow.TryGetValue(pawn.ActorId, out var al) && al.Sum() > 0.05f;
                    talkMotion.TryGetValue(pawn.ActorId, out var tm);
                    if (talking) { tm.talk += m; tm.nt++; } else { tm.quiet += m; tm.nq++; }
                    talkMotion[pawn.ActorId] = tm;
                    owners[pawn.ActorId] = $"{pawn.ObjectName} ({pawn.Tag}, mouth subtree {probe.Count} bones)";
                    if (al != null)
                    {
                        csv.AppendLine($"{t},{pawn.ObjectName},{string.Join("|", lines)},{string.Join(",", al.Select(x => x.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)))},{m.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}");
                        peakSum = Math.Max(peakSum, al.Sum());
                        if (!shotTalking && al.Sum() > 0.6f && t > 600) { shotTalking = true; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"talking_{pawn.Tag}"); }
                    }
                }
            }
            File.WriteAllText(Path.Combine(r.Dir, "visemes.csv"), csv.ToString());
            // T4: the newspaper's MovieTexture plays (Ron reads it in the intro).
            var movies = MovieTextures.Describe().ToList();
            r.Note("T4 movie textures: " + string.Join(", ", movies));
            // The batch editor's frames are much shorter than real time: one second of movie clock (30 frames at 30 fps).
            MovieTextures.TickAll(0.25f); MovieTextures.TickAll(0.25f); MovieTextures.TickAll(0.25f); MovieTextures.TickAll(0.25f);
            var movies2 = MovieTextures.Describe().ToList();
            r.Note("T4 one second later: " + string.Join(", ", movies2));
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("newspaper_after_1s");
            foreach (var kv in talkMotion)
                r.Note($"T1 {owners[kv.Key]}: mouth motion talking {kv.Value.talk / Math.Max(1, kv.Value.nt):0.00} deg/frame ({kv.Value.nt} frames), quiet {kv.Value.quiet / Math.Max(1, kv.Value.nq):0.00} ({kv.Value.nq})");
            r.Note($"T1 frames with visemes {framesWithVisemes}, stages drawn max {stagesMax}, peak alpha sum {peakSum:0.00}");
            var harryAnim = p.AnimatorOf(harry.ActorId);
            foreach (var pawn in w.AllActors<KWPawn>().Where(k => k.Tag == "Ron" || k.Tag == "Hermione" || k == harry || k.Tag == "RonScabbersPaper"))
            {
                var an = p.AnimatorOf(pawn.ActorId);
                r.Note($"T1 {pawn.ObjectName} ({pawn.Mesh.Path}, skeletal {an?.Asset?.Data?.IsSkeletal}) viseme anims: " +
                       string.Join(" ", Unreal.Formats.Audio.Hp3LipSync.Table.Select(e => e.Anim + (an?.AnimAsset != null && an.AnimAsset.SequenceIndex(e.Anim) >= 0 ? "" : "(missing)"))));
            }

            // ---- T2: hold the left mouse button: the sequence skip; the intro's song stops.
            r.Note("music before skip: " + string.Join(",", r.S.Hp2Music.Playing) + " log " + string.Join(" | ", r.S.Hp2Music.Log));
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 30f && (r.S.CutSceneSkipping || r.Sim.InCutScene(0)))
            {
                InputSystem.QueueStateEvent(r.Mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
            }
            InputSystem.QueueStateEvent(r.Mouse, new MouseState());
            yield return null;
            int logAtSkip = r.S.Hp2Music.Log.Count;
            float t1 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t1 < 2.5f) yield return Tick(r);
            var playingAfter = r.S.Hp2Music.Playing;
            r.Note($"T2 skip log {string.Join(",", r.S.CutSkipLog)}; music log {string.Join(" | ", r.S.Hp2Music.Log)}; playing 2.5 s after: {string.Join(",", playingAfter)}");
            bool musicStopped = r.S.Hp2Music.Log.Any(l => l.Contains(":stop #0 fade 1"));

            // ---- T5: the Alohomora tutorial (placed at its trigger), its lines skipped; aim, lock on, cast.
            var hc = Hp3Game.GetHeroController(w);
            var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
            hc.Pawn.SetLocation(t2.Location + new Vector(0, 0, 10));
            yield return Ticks(r, 30);
            for (int k = 0; k < 60 * 120 && KWCutScene.Playing(w) != null; k++)
                yield return Tick(r, null, k % 20 == 0 ? new KeyboardState(Key.Space) : (KeyboardState?)null);
            yield return Ticks(r, 30);
            var alo = w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
            var sc = hc.Cursor as SpellCursor;
            Actor locked = null;
            int gestureDrawnFrames = 0, lockedFrames = 0;
            float gainYaw = 40f, gainPitch = 40f;
            int lastYaw = hc.Rotation.Yaw, lastPitch = hc.Rotation.Pitch;
            float lastCx = 0, lastCy = 0;
            int lockTick = -1;
            for (int k = 0; k < 60 * 8; k++)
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
                bool hold = k >= 20 && (lockTick < 0 || k < lockTick + 45);
                var ms = new MouseState { delta = new Vector2(cx, cy) };
                if (hold) ms = ms.WithButton(MouseButton.Left);
                yield return Tick(r, ms);
                if (sc != null && sc.aCurrentTarget != null && locked == null) { locked = sc.aCurrentTarget; lockTick = k; }
                if (lockTick >= 0 && hold)
                {
                    lockedFrames++;
                    var g = sc.SpellGestures.FirstOrDefault();
                    if (g != null && !g.bHidden && r.S.Ue2Emitters.ClassesSeen.Contains("SpellGesture") && r.S.Ue2Emitters.LiveParticles > 0) gestureDrawnFrames++;
                    if (k == lockTick + 30) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("locked_symbol"); }
                }
                if (lockTick >= 0 && k > lockTick + 45 + 60 * 4) break;
            }
            r.Note($"T5 locked {locked?.ObjectName} at k{lockTick}; locked frames {lockedFrames}, gesture drawn {gestureDrawnFrames}; emitter classes {string.Join(",", r.S.Ue2Emitters.ClassesSeen)}");
            var spokenLine = r.S.Audio.RecentSounds.FirstOrDefault(s => s.IndexOf("SpellCasting", StringComparison.OrdinalIgnoreCase) >= 0);
            r.Note($"T5 recent sounds: {string.Join(" | ", r.S.Audio.RecentSounds.Skip(Math.Max(0, r.S.Audio.RecentSounds.Count - 12)))}");
            string seqAfter = harryAnim?.SequenceName;
            r.Note($"T5 after the cast: harry drawn {seqAfter} (sim {harry.AnimSequence}, state {harry.GetStateName()}); live spell emitters {r.S.Ue2Emitters.LiveEmitters} particles {r.S.Ue2Emitters.LiveParticles}");
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("after_cast");

            // ---- T3: the corridor windows (harry in the corridor facing the outside wall, -Y).
            harry.SetLocation(new Vector(-1700f, -100f, harry.Location.Z));
            var faceOut = new Rotator(0, 49152, 0);
            hc.SetRotation(faceOut);
            harry.SetRotation(faceOut);
            yield return Ticks(r, 60);
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view");
            yield return WindowRays(r, "window_view");
            // Which renderer draws the window "noise": the same view without the UE2 particle emitters, then without the
            // sky backdrop sections.
            r.S.Ue2Emitters.enabled = false;
            r.S.Ue2Emitters.Clear();
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view_no_emitters");
            r.S.Ue2Emitters.enabled = true;
            var skies = r.S.Level.BspRoot.GetComponentsInChildren<MeshRenderer>().Where(m => m.gameObject.name.Contains(" sky")).ToList();
            foreach (var m in skies) m.enabled = false;
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view_no_backdrop");
            foreach (var m in skies) m.enabled = true;
            var other = new Rotator(0, 16384, 0);
            hc.SetRotation(other); harry.SetRotation(other);
            yield return Ticks(r, 60);
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view_corridor");
            var ground = r.S.Level.BspRoot.GetComponentsInChildren<MeshRenderer>().Where(m => m.gameObject.name.Contains("Natural.Paths") || m.gameObject.name.Contains("Natural.Grass") || m.gameObject.name.Contains("Background.Grass")).ToList();
            r.Note("ground sections: " + string.Join(", ", ground.Select(m => m.gameObject.name + " " + m.sharedMaterial?.shader?.name + " pan " + (m.sharedMaterial != null && m.sharedMaterial.HasProperty("_Pan") ? m.sharedMaterial.GetVector("_Pan").ToString() : "-"))));
            foreach (var m in ground) m.enabled = false;
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view_no_ground");
            foreach (var m in ground) m.enabled = true;
            var terrain = r.S.Level.BspRoot.GetComponentsInChildren<MeshRenderer>().Where(m => m.gameObject.name.StartsWith("Terrain") || (m.transform.parent != null && m.transform.parent.name.StartsWith("Terrain"))).ToList();
            r.Note("terrain renderers: " + string.Join(", ", terrain.Select(m => $"{m.gameObject.name} bounds {m.bounds.min}..{m.bounds.max} cull {(m.sharedMaterial != null && m.sharedMaterial.HasProperty("_Cull") ? m.sharedMaterial.GetFloat("_Cull") : -1)}")));
            foreach (var m in terrain) m.enabled = false;
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view_no_terrain");
            foreach (var m in terrain) m.enabled = true;
            var level = new Rotator(1500, 16384, 0);
            hc.SetRotation(level);
            yield return Ticks(r, 30);
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("window_view_level");
            var dust = w.AllActors<HP.Game.HP3.Engine.Emitter>().Where(e => e.bNoDelete).GroupBy(e => e.GetType().Name).Select(g => $"{g.Key} x{g.Count()} e.g. at {g.First().Location}");
            r.Note("placed emitters: " + string.Join("; ", dust));
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "express");

            Assert.That(framesWithVisemes, Is.GreaterThan(600), "T1: viseme stages were drawn during the intro's lines");
            Assert.That(stagesMax, Is.GreaterThanOrEqualTo(9), "T1: all 9 stages matched a bone and an anim");
            Assert.That(peakSum, Is.GreaterThan(0.5f), "T1: the stages opened");
            foreach (var kv in talkMotion.Where(kv => kv.Value.nt > 60))
                Assert.That(kv.Value.talk / kv.Value.nt, Is.GreaterThan(1.5 * kv.Value.quiet / Math.Max(1, kv.Value.nq)), $"T1: {owners[kv.Key]}'s mouth moves more while talking");
            Assert.That(talkMotion.Count(kv => kv.Value.nt > 60), Is.GreaterThanOrEqualTo(2), "T1: at least two speakers talked with lip sync");
            Assert.That(movies.Any(m => m.StartsWith("SiriusPhoto.bik:", StringComparison.OrdinalIgnoreCase) && int.Parse(m.Substring(m.IndexOf(':') + 1)) > 0),
                        "T4: the newspaper's SiriusPhoto.bik movie plays: " + string.Join(", ", movies));
            Assert.That(movies2, Is.Not.EquivalentTo(movies), "T4: the movie advanced with its clock");
            Assert.That(musicStopped, "T2: the skipped intro's song was stopped");
            Assert.That(playingAfter, Has.None.Contains("hogwarts_intro"), "T2: hogwarts_intro does not play on after the skip");
            Assert.That(locked, Is.SameAs(alo), "T5: locked onto the padlock");
            Assert.That(gestureDrawnFrames, Is.GreaterThan(20), "T5: the spell symbol was drawn while locked on");
            Assert.That(spokenLine, Is.Not.Null, "T5: the incantation played");
            Assert.That(seqAfter, Is.EqualTo(harry.GetIdleAnimName().ToString()).IgnoreCase, "T5: harry is back in his idle");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
            Assert.That(errors, Is.Empty, "logged errors: " + string.Join(" | ", errors.Take(5)));
        }
    }
}
