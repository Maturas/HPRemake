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
    /// H3.9 (agent hp3fix2, owner feedback FB1119 round 2 T7â€“T10) on the Hogwarts Express, muted (-mute: no sound is
    /// heard; checks read the presenter's state), with a virtual keyboard and mouse.
    /// â€˘ T7: the train's ceilings and floors are drawn (upward/downward rays from the view hit the BSP's ceiling/floor).
    /// Captures and logs: work\logs\unity\hp3_unity\h3_9\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Fix2
    /// </summary>
    public sealed class Hp3Fix2PlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "h3_9", sub);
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

            public void Note(string what) => Log.AppendLine($"{S.Sim.Tick},{what},cut {KWCutScene.Playing(W)?.ScriptFileName}");
        }

        InputSettings.BackgroundBehavior _bg;
        InputSettings.EditorInputBehaviorInPlayMode _ed;

        IEnumerator Start(Run r, string map, Action<SessionOptions> configure = null)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            _bg = InputSystem.settings.backgroundBehavior;
            _ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            r.Kb = InputSystem.AddDevice<Keyboard>("hp3fix2kb");
            r.Mouse = InputSystem.AddDevice<Mouse>("hp3fix2mouse");
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = true, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new Gamepad[0], MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
            };
            configure?.Invoke(opt);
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
            Debug.Log($"[HP3 H3.9 test] {name}:\n{r.Log}");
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

        static IEnumerator Ticks(Run r, int n)
        {
            for (int k = 0; k < n; k++) yield return Tick(r);
        }

        static IEnumerator SkipIntro(Run r)
        {
            for (int k = 0; k < 30; k++) yield return Tick(r);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 30f && (r.S.CutSceneSkipping || r.Sim.InCutScene(0)))
            {
                InputSystem.QueueStateEvent(r.Mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
            }
            InputSystem.QueueStateEvent(r.Mouse, new MouseState());
            yield return null;
            yield return Ticks(r, 60);
        }

        /// <summary>Temporary MeshColliders on every BSP/actor mesh (a MeshCollider ray only hits front faces).</summary>
        static List<MeshCollider> AddColliders(Run r)
        {
            var added = new List<MeshCollider>();
            foreach (var root in new[] { r.S.Level.BspRoot, r.S.Level.ActorRoot })
                if (root != null)
                    foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                        if (mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                        {
                            var mr = mf.GetComponent<MeshRenderer>();
                            if (mr == null || !mr.enabled) continue;
                            var mc = mf.gameObject.AddComponent<MeshCollider>();
                            mc.sharedMesh = mf.sharedMesh;
                            added.Add(mc);
                        }
            Physics.SyncTransforms();
            return added;
        }

        /// <summary>T7: from a point (Unreal), rays up and down: the first front face hit (name of the drawn section).</summary>
        static (string Up, string Down) VerticalHits(Vector unrealPoint)
        {
            var o = UnrealSpace.ToUnity(unrealPoint.X, unrealPoint.Y, unrealPoint.Z);
            string Hit(Vector3 dir)
            {
                var hits = Physics.RaycastAll(o, dir, 50f).OrderBy(h => h.distance).ToArray();
                return hits.Length == 0 ? null : $"{hits[0].collider.gameObject.name} @{hits[0].distance / UnrealSpace.UnitScale:0}";
            }
            return (Hit(Vector3.up), Hit(Vector3.down));
        }

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fix2_T7_TrainCeilingsAndFloors()
        {
            var r = new Run { Dir = OutDir("t7") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            yield return SkipIntro(r);
            var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
            var hc = Hp3Game.GetHeroController(w);
            // The BSP sections the level builder made: name, renderer state, material.
            foreach (var mr in r.S.Level.BspRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                var m = mr.sharedMaterial;
                r.Note($"section '{mr.gameObject.name}' active {mr.gameObject.activeInHierarchy} enabled {mr.enabled} shader {m?.shader?.name} queue {m?.renderQueue} cull {(m != null && m.HasProperty("_Cull") ? m.GetFloat("_Cull") : -1)} zwrite {(m != null && m.HasProperty("_ZWrite") ? m.GetFloat("_ZWrite") : -1)} bounds {mr.bounds.min}..{mr.bounds.max} tris {mr.GetComponent<MeshFilter>()?.sharedMesh?.triangles.Length / 3}");
            }
            var cam = r.S.Locals.Players.FirstOrDefault()?.View?.Camera;
            r.Note($"camera near {cam?.nearClipPlane} far {cam?.farClipPlane} culling mask {cam?.cullingMask}");
            var cols = AddColliders(r);
            yield return null;
            Physics.SyncTransforms();
            int missingCeil = 0, missingFloor = 0, n = 0;
            float z = harry.Location.Z;
            for (float x = -2400; x < 6700; x += 100)   // the cars (the BSP probe: train interior X −2450..6750)
                for (float y = -200; y <= 200; y += 50)
                {
                    var (up, down) = VerticalHits(new Vector(x, y, 60f));
                    n++;
                    if (up == null) missingCeil++;
                    if (down == null) missingFloor++;
                    if ((up == null || down == null) || (Math.Abs(y) < 1 && ((int)x % 1000 == 0 || (int)x % 1000 == -300)))
                        r.Note($"T7 rays at ({x},{y},60): up {up ?? "NONE"} down {down ?? "NONE"}");
                }
            r.Note($"T7 grid {n}: no ceiling {missingCeil}, no floor {missingFloor}; harry z {z}");
            foreach (var c in cols) if (c != null) UnityEngine.Object.Destroy(c);
            // Views: the corridor looking along it, up at the ceiling, a compartment.
            foreach (var (name, pos, rot) in new[]
                     {
                         ("corridor", new Vector(-1700f, -100f, z), new Rotator(0, 16384, 0)),
                         ("corridor_up", new Vector(-1700f, -100f, z), new Rotator(9000, 16384, 0)),
                         ("corridor_x", new Vector(-1700f, -150f, z), new Rotator(0, 0, 0)),
                         ("compartment", new Vector(-1500f, 100f, z), new Rotator(3000, 0, 0)),
                     })
            {
                harry.SetLocation(pos);
                hc.SetRotation(rot);
                harry.SetRotation(new Rotator(0, rot.Yaw, 0));
                yield return Ticks(r, 40);
                r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t7_" + name);
            }
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "t7");
            Assert.That(missingCeil, Is.LessThan(n / 10), "T7: ceilings drawn over the train");
            Assert.That(missingFloor, Is.LessThan(n / 10), "T7: floors drawn under the train");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
        }

        /// <summary>
        /// T8: at the Alohomora padlock, hold fire: the readied wand ('castaim' on the cast channels 12/14) is drawn over
        /// harry's idle; release on the padlock: 'Cast1' drawn on the channels, then both blend out; the effects left
        /// afterwards are logged every second (which ones still draw particles).
        /// </summary>
        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fix2_T8_WandReadyCastAndEffects()
        {
            var r = new Run { Dir = OutDir("t8") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            yield return SkipIntro(r);
            var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
            var hc = Hp3Game.GetHeroController(w);
            var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
            hc.Pawn.SetLocation(t2.Location + new Vector(0, 0, 10));
            yield return Ticks(r, 30);
            for (int k = 0; k < 60 * 120 && KWCutScene.Playing(w) != null; k++)
                yield return Tick(r, null, k % 20 == 0 ? new KeyboardState(Key.Space) : (KeyboardState?)null);
            yield return Ticks(r, 30);
            var p = r.S.Presenter;
            var anim = p.AnimatorOf(harry.ActorId);
            var alo = w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
            var sc = hc.Cursor as SpellCursor;
            r.Note("emitters before: " + string.Join(" | ", r.S.Ue2Emitters.Describe()));
            int readyDrawn = 0, releaseDrawn = 0, lockTick = -1, releaseK = -1, holdFrames = 0;
            bool shotReady = false;
            float gainYaw = 40f, gainPitch = 40f, lastCx = 0, lastCy = 0;
            int lastYaw = hc.Rotation.Yaw, lastPitch = hc.Rotation.Pitch;
            for (int k = 0; k < 60 * 12; k++)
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
                // Hold for 1 s before aiming at the padlock (the readied wand), then aim until locked, release 0.75 s later.
                bool hold = k >= 20 && (lockTick < 0 || k < lockTick + 45);
                var ms = new MouseState { delta = k >= 80 ? new Vector2(cx, cy) : Vector2.zero };
                if (hold) ms = ms.WithButton(MouseButton.Left);
                yield return Tick(r, ms);
                if (hold) holdFrames++;
                if (sc != null && sc.aCurrentTarget != null && lockTick < 0) lockTick = k;
                p.Ue2ChannelsNow.TryGetValue(harry.ActorId, out var drawn);
                if (hold && drawn != null && drawn.Contains("14:castaim") && drawn.Contains("a=1.00")) readyDrawn++;
                if (drawn != null && drawn.Contains("Cast1")) { releaseDrawn++; if (releaseK < 0) releaseK = k; }
                if (k % 10 == 0 || (releaseK >= 0 && k < releaseK + 40 && k % 2 == 0))
                    r.Note($"T8 k{k} hold {hold} state {harry.GetStateName()} ch0 {harry.AnimSequence} drawn ch0 {anim?.SequenceName}; channels drawn: {drawn ?? "-"}");
                if (!shotReady && hold && k == 60) { shotReady = true; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t8_readied"); }
                if (releaseK >= 0 && k == releaseK + 10) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t8_release"); }
                if (releaseK >= 0 && (k - releaseK) % 60 == 30) r.Note($"T8 +{(k - releaseK) / 60f:0.0}s emitters: " + string.Join(" | ", r.S.Ue2Emitters.Describe()));
                if (releaseK >= 0 && k == releaseK + 90) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t8_after_1_5s"); }
                if (releaseK >= 0 && k == releaseK + 300) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t8_after_5s"); }
                if (releaseK >= 0 && k > releaseK + 420) break;
            }
            p.Ue2ChannelsNow.TryGetValue(harry.ActorId, out var end);
            var emittersEnd = r.S.Ue2Emitters.Describe();
            // A release with nothing locked on (turned away from the padlock): the wand is lowered and its charge effect goes.
            for (int k = 0; k < 45; k++) yield return Tick(r, new MouseState { delta = new Vector2(40f, 0f) });
            yield return Ticks(r, 30);
            for (int k = 0; k < 60; k++) yield return Tick(r, new MouseState().WithButton(MouseButton.Left));
            string aimingNoTarget = harry.GetStateName().ToString();
            bool wandFxWhileAiming = r.S.Ue2Emitters.Describe().Any(d => d.Contains("WandEmitter"));
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t8_aim_no_target");
            yield return Ticks(r, 90);
            string afterNoTarget = harry.GetStateName().ToString();
            p.Ue2ChannelsNow.TryGetValue(harry.ActorId, out var endNoTarget);
            var wandFxAfter = r.S.Ue2Emitters.Describe().Where(d => d.Contains("WandEmitter")).ToList();
            r.Note($"T8 no-target release: aiming state {aimingNoTarget} (wand effect {wandFxWhileAiming}); 1.5 s after the release state {afterNoTarget}, channels {endNoTarget ?? "none"}, wand effects {string.Join(" | ", wandFxAfter)}");
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t8_after_no_target");
            r.Note($"T8 hold frames {holdFrames}, readied drawn {readyDrawn}, locked k{lockTick}, release drawn {releaseDrawn} from k{releaseK}; at the end channels {end ?? "none"}; harry {harry.GetStateName()} ch0 {harry.AnimSequence}");
            r.Note("T8 emitters at the end: " + string.Join(" | ", emittersEnd));
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "t8");
            Assert.That(readyDrawn, Is.GreaterThan(30), "T8: the readied wand (castaim, channel 14 at alpha 1) was drawn while fire was held");
            Assert.That(lockTick, Is.GreaterThanOrEqualTo(0), "T8: locked on the padlock");
            Assert.That(releaseDrawn, Is.GreaterThan(10), "T8: the release (Cast1) was drawn on the cast channels");
            Assert.That(end, Is.Null, "T8: both cast channels blended out after the cast");
            Assert.That(aimingNoTarget, Is.EqualTo("StateCasting"), "T8: aiming at nothing readies the wand");
            Assert.That(afterNoTarget, Is.EqualTo("None"), "T8: releasing with nothing locked on stops casting");
            Assert.That(endNoTarget, Is.Null, "T8: the cast channels blended out after the empty release");
            Assert.That(wandFxAfter, Is.Empty, "T8: the wand's charge effect is gone after the empty release");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
        }

        /// <summary>
        /// T10 (not the original, modern controls on HP3): with "Modern controls" and the over-the-shoulder movement camera
        /// on, the view is the shoulder camera behind harry; the mouse turns it at once; holding fire aims with the
        /// crosshair (screen centre = the sim's aim line from the shoulder pivot), aiming at the padlock locks on, the
        /// release casts; with the setting off the original BaseCam view is back.
        /// </summary>
        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fix2_T10_ModernCamera()
        {
            var r = new Run { Dir = OutDir("t10") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            yield return SkipIntro(r);
            var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
            var hc = Hp3Game.GetHeroController(w);
            var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
            hc.Pawn.SetLocation(t2.Location + new Vector(0, 0, 10));
            yield return Ticks(r, 30);
            for (int k = 0; k < 60 * 120 && KWCutScene.Playing(w) != null; k++)
                yield return Tick(r, null, k % 20 == 0 ? new KeyboardState(Key.Space) : (KeyboardState?)null);
            yield return Ticks(r, 30);
            var view = r.S.Locals.Players[0].View;
            r.Shot("t10_original");
            string origSource = view.CameraSource;
            SettingsService.Instance.Set(c => { c.Hp3Pc.ModernControls = true; c.Hp3Pc.ShoulderDistance = 120f; });
            yield return Ticks(r, 40);
            r.Note($"T10 modern on: active {hc.ModernActive} camera {view.CameraSource} blend {view.ShoulderBlend:0.00} dist {view.ShoulderDistanceNow:0} flags {view.Target.ModernFlags}");
            string movingSource = view.CameraSource;
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t10_shoulder_moving");
            int yaw0 = hc.rCameraRot().Yaw;
            for (int k = 0; k < 10; k++) yield return Tick(r, new MouseState { delta = new Vector2(20f, 0f) });
            int turned = (short)(hc.rCameraRot().Yaw - yaw0);
            r.Note($"T10 10 ticks of 20 counts: view yaw turned {turned}, harry yaw {(harry.Rotation.Yaw & 65535)} vs view {(hc.rCameraRot().Yaw & 65535)}");
            var alo = w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
            var sc = hc.Cursor as SpellCursor;
            int lockTick = -1, castTick = -1, aimShoulder = 0, crosshairFrames = 0;
            bool shot = false;
            for (int k = 0; k < 60 * 8; k++)
            {
                var dir = (alo.Location - hc.ModernPivot()).Rotation();
                var vr = hc.rCameraRot();
                float mx = Mathf.Clamp((short)(dir.Yaw - vr.Yaw) / HP.Sim.ModernAim.MouseYawPerCount * 0.4f, -40f, 40f);
                float my = Mathf.Clamp((HP.Sim.ModernAim.SignedPitch(dir.Pitch) - HP.Sim.ModernAim.SignedPitch(vr.Pitch)) / HP.Sim.ModernAim.MouseYawPerCount * 0.4f, -40f, 40f);
                bool hold = k >= 10 && (lockTick < 0 || k < lockTick + 45);
                var ms = new MouseState { delta = new Vector2(mx, my) };
                if (hold) ms = ms.WithButton(MouseButton.Left);
                yield return Tick(r, ms);
                if (hold && view.CameraSource == "shoulder") aimShoulder++;
                if (hold && view.Crosshair != null && view.Crosshair.Alpha > 0.9f) crosshairFrames++;
                if (lockTick < 0 && sc != null && sc.aCurrentTarget != null) lockTick = k;
                if (!shot && lockTick >= 0 && k == lockTick + 25) { shot = true; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t10_aim_locked"); r.Note($"T10 locked: camera {view.CameraSource} crosshair {view.Crosshair?.Alpha:0.00} lock {view.Crosshair?.Lock:0.00}"); }
                if (castTick < 0 && harry.bJustCast) castTick = k;
                if (castTick >= 0 && k > castTick + 60) break;
            }
            r.Note($"T10 locked k{lockTick} cast k{castTick}; aiming frames on the shoulder camera {aimShoulder}, crosshair {crosshairFrames}");
            SettingsService.Instance.Set(c => { c.Hp3Pc.ModernControls = false; });
            yield return Ticks(r, 40);
            string offSource = view.CameraSource;
            r.Note($"T10 modern off: camera {offSource}, harry modern {hc.bModernControls}");
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t10_off");
            int stepErrors = r.Sim.StepErrors;
            Finish(r, "t10");
            Assert.That(origSource, Does.Not.Contain("shoulder"), "T10: the original camera with the setting off");
            Assert.That(movingSource, Does.Not.Contain("shoulder"), "T10 + U16: walking keeps the original camera with modern controls on");
            Assert.That(Mathf.Abs(turned), Is.GreaterThan(500), "T10: the mouse turns the view (200 counts; ModernAim 10 per count at sensitivity 1)");
            Assert.That(lockTick, Is.GreaterThanOrEqualTo(0), "T10: the crosshair aim locked onto the padlock");
            Assert.That(castTick, Is.GreaterThan(lockTick), "T10: the release cast");
            Assert.That(aimShoulder, Is.GreaterThan(20), "T10: aiming on the shoulder camera");
            Assert.That(crosshairFrames, Is.GreaterThan(20), "T10: the crosshair shows while aiming");
            Assert.That(offSource, Does.Not.Contain("shoulder"), "T10: the original camera again with the setting off");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
        }

        /// <summary>T9: with modern subtitles and speaker names on, the intro's lines carry their speaker ("Hermione: …").</summary>
        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fix2_T9_SpeakerLabels()
        {
            var r = new Run { Dir = OutDir("t9") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            SettingsService.Instance.Set(c => { c.ModernSubtitles = true; c.SubtitleSpeakers = true; c.Subtitles = true; });
            yield return Frames(2);
            var lines = new List<string>();
            bool shot = false;
            for (int t = 0; t < 60 * 60; t++)
            {
                yield return Tick(r);
                var l = r.S.Hud.SubtitleForView(0, -1);
                var raw = r.Sim.ReadSubtitle(0);
                if (raw != null && (lines.Count == 0 || !lines[lines.Count - 1].EndsWith(raw)))
                {
                    lines.Add(l ?? "(none) " + raw);
                    r.Note($"T9 line: {l} | raw {raw}");
                    if (!shot && l != null && l.Contains(": ")) { shot = true; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t9_label"); }
                }
            }
            int labelled = lines.Count(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^(Harry|Ron|Hermione|Lupin|Student|Draco|Crabbe|Goyle): "));
            r.Note($"T9 {labelled} of {lines.Count} lines labelled");
            var errors = r.Errors.ToList();
            Finish(r, "t9");
            Assert.That(lines.Count, Is.GreaterThan(3), "T9: intro lines shown");
            Assert.That(labelled, Is.GreaterThanOrEqualTo(lines.Count - 1), "T9: the intro's lines are labelled with their speaker");
        }
    }
}
