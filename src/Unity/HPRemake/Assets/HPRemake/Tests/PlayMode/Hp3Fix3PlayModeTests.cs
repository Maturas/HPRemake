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
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H3.10 (agent hp3fix3, HP3 owner feedback T11–T13) on the Hogwarts Express, muted (-mute), driven by the shared
    /// run-through script (HP.Game.HP3.Automation.Hp3ExpressRunThrough) through the session's scripted input.
    /// • T11: harry's wand is drawn in his hand (the AttachmentWand's skeletal mesh at body_rhand) and the wand effects
    ///   (the charge spell attached to the wand's 'tip' bone and its trailing emitters) are drawn at the drawn wand tip.
    /// • T12: in the second compartment the 0030 climb tutorial's rat triggers FallBox1 (HProps.CratesFalling): its
    ///   OnTrig_AnimToPlay 'Tumble' is drawn.
    /// • T13: harry climbs the crate stack with the climb animation drawn (not the run cycle).
    /// Captures and logs: work\logs\unity\hp3_unity\h3_10\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Fix3
    /// </summary>
    public sealed class Hp3Fix3PlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "h3_10", sub);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public string Dir;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Func<int, int, PlayerInputFrame?> Input;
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

        IEnumerator Start(Run r, string map)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            var pad = InputSystem.AddDevice<Gamepad>("hp3fix3pad");
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => r.Input != null ? r.Input(tick, slot) : PlayerInputFrame.Neutral,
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
            r.Note("end");
            File.WriteAllText(Path.Combine(r.Dir, name + ".log"), r.Log.ToString());
            Debug.Log($"[HP3 H3.10 test] {name}:\n{r.Log}");
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp3fix3")).ToList()) InputSystem.RemoveDevice(d);
            DestroySettings();
        }

        static PlayerInputFrame Frame(DeviceInput d) => new PlayerInputFrame
        {
            aForward = d.aForward, aStrafe = d.aStrafe, aTurn = d.aTurn, aLookUp = d.aLookUp, aUp = d.aUp,
            Buttons = (PlayerButtons)(ushort)d.Buttons, Pressed = (PlayerButtons)(ushort)d.Pressed,
        };

        /// <summary>A close-up render (own camera, the player view's settings) of <paramref name="target"/> seen from
        /// <paramref name="from"/> (Unity space), saved as a PNG.</summary>
        static void CloseUp(Run r, Vector3 from, Vector3 target, string name, float fov = 30f)
        {
            var view = r.S.Locals.Players.Select(p => p.View).FirstOrDefault(v => v != null && v.Camera != null);
            var go = new GameObject("hp3fix3 close-up");
            var cam = go.AddComponent<Camera>();
            if (view != null) cam.CopyFrom(view.Camera);
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.01f;
            var rt = new RenderTexture(640, 480, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            go.transform.position = from;
            go.transform.LookAt(target);
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(640, 480, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, 640, 480), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            var px = t.GetPixels32();
            for (int i = 0; i < px.Length; i++) px[i].a = 255;
            t.SetPixels32(px);
            File.WriteAllBytes(Path.Combine(r.Dir, $"{name}_t{r.S.Sim.Tick}.png"), t.EncodeToPNG());
            UnityEngine.Object.Destroy(t);
            cam.targetTexture = null;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(go);
            r.Note($"close-up {name}");
        }

        static Transform Bone(ActorPresenter p, int id, string name)
        {
            var a = p.AnimatorOf(id);
            return a?.Bones?.FirstOrDefault(b => b != null && string.Equals(b.name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The wand attachment as drawn: its visual, renderers, the hand bone and the wand's tip bone.</summary>
        static string DescribeWand(Run r, HPCharacter c, out Vector3? handPos, out Vector3? tipPos)
        {
            handPos = tipPos = null;
            var p = r.S.Presenter;
            var sb = new StringBuilder();
            var att = c.Wand?.ThirdPersonActor;
            sb.Append($"{c.ObjectName}: wand {c.Wand?.ObjectName} att {att?.ObjectName} #{att?.ActorId} hidden {att?.bHidden} bone {att?.AttachmentBone} base {att?.Base?.ObjectName} sim loc {att?.Location}");
            var hand = Bone(p, c.ActorId, c.HandBone.Text);
            if (hand != null) { handPos = hand.position; sb.Append($"; hand {hand.position}"); }
            else sb.Append("; hand bone not drawn");
            if (att == null) return sb.ToString();
            var go = p.VisualOf(att.ActorId);
            if (go == null) { sb.Append("; NO VISUAL"); return sb.ToString(); }
            sb.Append($"; visual '{go.name}' active {go.activeInHierarchy} at {go.transform.position} scale {go.transform.lossyScale}");
            foreach (var rd in go.GetComponentsInChildren<Renderer>(true))
            {
                sb.Append($"; renderer {rd.GetType().Name} '{rd.name}' enabled {rd.enabled} visible {rd.isVisible} bounds c {rd.bounds.center} s {rd.bounds.size}");
                foreach (var m in rd.sharedMaterials)
                    sb.Append($" mat {(m != null ? m.name + "/" + m.shader.name + " tex " + (m.mainTexture != null ? m.mainTexture.name : "none") : "null")}");
                if (rd is SkinnedMeshRenderer sm) sb.Append($" mesh {sm.sharedMesh?.name} v{sm.sharedMesh?.vertexCount} root {sm.rootBone?.name} bones {sm.bones?.Length}");
                if (rd is MeshRenderer mr) { var mf = rd.GetComponent<MeshFilter>(); sb.Append($" mesh {mf?.sharedMesh?.name} v{mf?.sharedMesh?.vertexCount}"); }
            }
            var tip = Bone(p, att.ActorId, c.Wand.WandTipBoneName.Text);
            if (tip != null) { tipPos = tip.position; sb.Append($"; tip bone {tip.position}"); }
            else sb.Append($"; tip bone '{c.Wand.WandTipBoneName}' not found");
            return sb.ToString();
        }

        /// <summary>
        /// T11/T12/T13 in one run (one level load): the run-through to the padlock (the wand drawn in harry's hand while
        /// idle and while aiming; the charge effect at the drawn wand tip), on to the 0030 climb tutorial (FallBox1's
        /// Tumble drawn), then harry climbs the 64-unit crate stack (the climb animation drawn).
        /// </summary>
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Hp3Fix3_T11_T12_T13_WandLuggageClimb()
        {
            var r = new Run { Dir = OutDir("t11_t13") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            var p = r.S.Presenter;
            var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w);
            // At the padlock beat (idle, no cut scene) harry first aims for 1.5 s on his own (fire held, nothing locked),
            // releases, then the run-through goes on (it casts at once on lock-on).
            int k = 0, aimFrom = -1;
            r.Input = (tick, slot) =>
            {
                if (slot != 0) return PlayerInputFrame.Neutral;
                if (aimFrom >= 0 && k >= aimFrom && k < aimFrom + 90)
                    return new PlayerInputFrame { Buttons = PlayerButtons.Fire, Pressed = k == aimFrom ? PlayerButtons.Fire : PlayerButtons.None };
                if (aimFrom >= 0 && k < aimFrom + 150) return PlayerInputFrame.Neutral;
                return run.Next() is DeviceInput d ? Frame(d) : PlayerInputFrame.Neutral;
            };
            var harry = (HPCharacter)w.Level.PlayerHeroActor;
            string beat = null;
            int idleChecked = 0, aimChecks = 0, fxNearTip = 0, fxFar = 0, wandDrawn = 0, wandChecks = 0;
            float worstFx = 0f;
            var fxLog = new List<string>();
            // ---- T11: up to the padlock, aim and cast
            while (!run.Done && k < 60 * 400)
            {
                r.S.Runner.StepOnce();
                k++;
                if (k % 8 == 0) yield return null;
                if (run.Beat != beat) { beat = run.Beat; r.Note("beat " + beat); }
                if (beat == "0020 alohomora" && idleChecked == 0 && KWCutScene.Playing(w) == null && harry.Wand != null)
                {
                    idleChecked = k;
                    aimFrom = k + 1;
                    r.S.Runner.ResetInterpolation(); yield return Frames(2);
                    r.Note("T11 idle: " + DescribeWand(r, harry, out var hand, out _));
                    r.Shot("t11_idle");
                    if (hand.HasValue)
                    {
                        var fwd = UnrealSpace.DirToUnity(harry.Rotation.Vector().X, harry.Rotation.Vector().Y, 0f).normalized;
                        CloseUp(r, hand.Value + fwd * 1.0f + Vector3.up * 0.3f, hand.Value, "t11_idle_hand");
                        CloseUp(r, hand.Value - fwd * 0.8f + Vector3.up * 0.5f, hand.Value, "t11_idle_hand_back");
                    }
                }
                if (harry.IsInState("StateCasting"))
                {
                    var desc = DescribeWand(r, harry, out var hand, out var tip);
                    wandChecks++;
                    var att = harry.Wand?.ThirdPersonActor;
                    var go = att != null ? p.VisualOf(att.ActorId) : null;
                    if (go != null && go.activeInHierarchy && hand.HasValue && Vector3.Distance(go.transform.position, hand.Value) < 0.4f
                        && go.GetComponentsInChildren<Renderer>().Any(x => x.enabled)) wandDrawn++;
                    // The charge effect's emitters (owned by the charge spell, trailing it): drawn at the wand tip?
                    foreach (var e in w.Actors.OfType<HP.Game.HP3.Engine.Emitter>())
                    {
                        if (e.bDeleteMe || !(e.GetType().Name.Contains("Wand") || e.Owner is baseSpell)) continue;
                        var at = r.S.Ue2Emitters.DrawnLocation(e.ActorId);
                        if (!at.HasValue || !tip.HasValue) continue;
                        float dist = Vector3.Distance(at.Value, tip.Value) / UnrealSpace.UnitScale;
                        worstFx = Mathf.Max(worstFx, dist);
                        if (dist < 6f) fxNearTip++; else fxFar++;
                        if (fxLog.Count < 20) fxLog.Add($"k{k} {e.GetType().Name} owner {e.Owner?.GetType().Name} drawn {at.Value} tip {tip.Value} dist {dist:0.0} UU; sim loc {e.Location}");
                    }
                    if (aimChecks++ == 40)
                    {
                        r.S.Runner.ResetInterpolation(); yield return Frames(2);
                        r.Note("T11 aiming: " + desc);
                        r.Shot("t11_aiming");
                        if (hand.HasValue)
                        {
                            var fwd = UnrealSpace.DirToUnity(harry.Rotation.Vector().X, harry.Rotation.Vector().Y, 0f).normalized;
                            var right = Vector3.Cross(Vector3.up, fwd).normalized;
                            CloseUp(r, hand.Value + fwd * 1.2f + right * 0.6f + Vector3.up * 0.3f, hand.Value, "t11_aim_hand");
                            CloseUp(r, hand.Value - fwd * 1.0f + Vector3.up * 0.6f, hand.Value, "t11_aim_hand_back");
                        }
                    }
                }
                if (beat != null && beat.StartsWith("0030")) break;
                for (string s; (s = run.TakeShot()) != null;) { }
            }
            foreach (var l in fxLog) r.Note("T11 fx " + l);
            r.Note($"T11 wand drawn at the hand on {wandDrawn}/{wandChecks} aiming ticks; wand fx at the tip {fxNearTip}, away {fxFar}, worst {worstFx:0.0} UU");

            // ---- T12: the 0030 climb tutorial (Scabbers, FallBox1)
            var box = w.AllActors<Pawn>("FallBox1").FirstOrDefault();
            Assert.That(box, Is.Not.Null, "FallBox1");
            string boxStart = p.AnimSource(box.ActorId);
            var boxAnim = p.AnimatorOf(box.ActorId);
            string firstDrawn = DrawnSeq(boxAnim);
            int tumbleDrawn = 0, frameChanges = 0, boxShots = 0;
            float lastFrame = -1f;
            bool sawClimbCut = false;
            for (int t = 0; t < 60 * 120; t++)
            {
                r.S.Runner.StepOnce();
                if (t % 4 == 0) yield return null;
                var cut = KWCutScene.Playing(w)?.ScriptFileName;
                if (cut != null && cut.IndexOf("CLIMBTUT", StringComparison.OrdinalIgnoreCase) >= 0 && cut.IndexOf("JMP", StringComparison.OrdinalIgnoreCase) < 0) sawClimbCut = true;
                string seq = DrawnSeq(boxAnim);
                float fr = boxAnim != null ? boxAnim.Time : -1f;
                if (string.Equals(seq, "Tumble", StringComparison.OrdinalIgnoreCase))
                {
                    tumbleDrawn++;
                    if (fr != lastFrame) frameChanges++;
                    if (tumbleDrawn == 1 || tumbleDrawn == 20 || tumbleDrawn == 60)
                    {
                        r.S.Runner.ResetInterpolation(); yield return Frames(2);
                        r.Shot($"t12_tumble_{tumbleDrawn}");
                        BoxView(r, box, $"t12_box_{tumbleDrawn}");
                        boxShots++;
                    }
                }
                lastFrame = fr;
                if (t % 30 == 0) r.Note($"T12 t{t} box sim {box.AnimSequence}@{box.AnimFrame:0.00} drawn {seq}@{fr:0.00} ({p.AnimSource(box.ActorId)})");
                if (sawClimbCut && cut == null) break;
            }
            // The crates' final pose (after the cut).
            {
                BoxView(r, box, "t12_box_after");
            }
            r.Note($"T12 FallBox1 drawn first '{firstDrawn}' ({boxStart}); Tumble drawn on {tumbleDrawn} steps, frame changed {frameChanges}; sim now {box.AnimSequence}@{box.AnimFrame:0.00}; climb cut seen {sawClimbCut}");

            // ---- T13: harry climbs the 64-unit crate stack (Hp3GameplayTests.Hp3Mount_ClimbsTheCrateStack's spot)
            r.Input = null;
            yield return Ticks(r, 30);
            var hc = Hp3Game.GetHeroController(w);
            harry.SetLocation(new Vector(-416f, 0f, -55f));
            harry.SetRotation(new Rotator(0, -16384, 0));
            hc.SetRotation(new Rotator(0, -16384, 0));
            yield return Ticks(r, 20);
            var harryAnim = p.AnimatorOf(harry.ActorId);
            float z0 = harry.Location.Z;
            var climbDrawn = new List<string>();
            int mountTicks = 0, climbSeqTicks = 0, shotsTaken = 0;
            r.Input = (tick, slot) => slot == 0 ? new PlayerInputFrame { aForward = 1f } : PlayerInputFrame.Neutral;
            for (int t = 0; t < 240; t++)
            {
                if (t == 90) r.Input = null;
                r.S.Runner.StepOnce();
                yield return null;
                bool mounting = harry.IsInState("Mounting") || harry.IsInState("MountFinish") || harry.IsInState("MountHanging");
                string seq = DrawnSeq(harryAnim);
                if (mounting)
                {
                    mountTicks++;
                    if (seq != null && seq.IndexOf("climb", StringComparison.OrdinalIgnoreCase) >= 0) climbSeqTicks++;
                    string d = $"{harry.GetStateName()} sim {harry.AnimSequence}@{harry.AnimFrame:0.00} move {harry.MoveAnimSequence}@{harry.MoveAnimAlpha:0.00} ch1 {harry.Chan1Sequence}@{harry.Chan1Alpha:0.00} drawn {seq}@{harryAnim?.Time:0.00} z {harry.Location.Z - z0:0}";
                    if (climbDrawn.Count == 0 || climbDrawn[climbDrawn.Count - 1] != d) climbDrawn.Add($"t{t} {d}");
                    if (mountTicks == 8 || mountTicks == 25 || mountTicks == 45)
                    {
                        r.S.Runner.ResetInterpolation(); yield return Frames(2);
                        r.Shot($"t13_climb_{mountTicks}");
                        ClimbView(r, harry, $"t13_climb_side_{mountTicks}");
                        shotsTaken++;
                    }
                }
            }
            foreach (var l in climbDrawn.Take(60)) r.Note("T13 " + l);
            r.Note($"T13 mounting ticks {mountTicks}, climb sequence drawn on {climbSeqTicks}; harry rose {harry.Location.Z - z0:0} UU, state {harry.GetStateName()}");
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "t11_t13");
            Assert.That(wandChecks, Is.GreaterThan(30), "T11: harry aimed at the padlock");
            Assert.That(wandDrawn, Is.GreaterThan(wandChecks * 9 / 10), "T11: the wand is drawn in harry's hand while aiming");
            Assert.That(fxNearTip, Is.GreaterThan(0), "T11: the wand effects are drawn");
            Assert.That(fxFar, Is.EqualTo(0), "T11: the wand effects are drawn at the wand tip");
            Assert.That(tumbleDrawn, Is.GreaterThan(10), "T12: FallBox1's Tumble is drawn");
            Assert.That(frameChanges, Is.GreaterThan(5), "T12: the Tumble animation advances");
            Assert.That(mountTicks, Is.GreaterThan(10), "T13: harry mounted the crates");
            Assert.That(climbSeqTicks, Is.GreaterThan(mountTicks * 8 / 10), "T13: the climb animation is drawn while climbing");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
        }

        /// <summary>T12: FallBox1 seen from the middle of the baggage car's aisle (in front of it, 1 m up).</summary>
        static void BoxView(Run r, Pawn box, string name)
        {
            var bp = UnrealSpace.ToUnity(box.Location.X, box.Location.Y, box.Location.Z);
            var from = UnrealSpace.ToUnity(box.Location.X + 60f, box.Location.Y - 260f, box.Location.Z + 40f);
            CloseUp(r, from, bp, name, 60f);
        }

        /// <summary>T13: harry seen from the aisle beside the crate stack.</summary>
        static void ClimbView(Run r, Pawn harry, string name)
        {
            var hp = UnrealSpace.ToUnity(harry.Location.X, harry.Location.Y, harry.Location.Z);
            var from = UnrealSpace.ToUnity(harry.Location.X + 180f, harry.Location.Y + 60f, harry.Location.Z + 30f);
            CloseUp(r, from, hp, name, 60f);
        }

        static string DrawnSeq(UnrealAnimator a) => a != null && a.Sequence >= 0 ? a.SequenceName : null;

        static IEnumerator Ticks(Run r, int n)
        {
            for (int k = 0; k < n; k++) { r.S.Runner.StepOnce(); yield return null; }
        }
    }
}
