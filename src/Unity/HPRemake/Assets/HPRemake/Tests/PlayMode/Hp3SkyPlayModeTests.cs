using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Simulation;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H3.5: HP3_GroundsDADA's sky in play mode (the sky zone drawn behind PF_FakeBackdrop surfaces by SkyZoneRig).
    /// Captures the composed view and the sky camera's own target, logs the sky rig and the renderers around the
    /// SkyZoneInfo (work\logs\unity\hp3_unity\groundsdada_sky\). Needs HP3\.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Sky
    /// </summary>
    public sealed class Hp3SkyPlayModeTests
    {
        const int W = 1280, H = 720;

        /// <summary>
        /// H3.5: HP3_Ch1CarpeRetractum in play mode — 6010Ch1Intro (shots every 4 s), then Ron aims at the nearest
        /// RetractumTarget with the camera axes, holds fire until the spell cursor locks on and flies across the first pit
        /// (shots during the pull). Then cast at the second block and check that both casts draw rope particles.
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Sky_Ch1CarpeRetractum_IntroAndPull()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var hp3 = GameContentSource.FindHp3Root();
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "ch1_carpe_rope");
            Directory.CreateDirectory(dir);
            TempSettings();
            PlayerInputFrame frame = PlayerInputFrame.Neutral;
            var opt = new SessionOptions
            {
                Map = "HP3_Ch1CarpeRetractum", Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("hp3sky1") }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => slot == 0 ? frame : PlayerInputFrame.Neutral,
            };
            var s = GameSession.Create(opt);
            Assert.That(s.Level, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            var ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            yield return Frames(3);
            var log = new StringBuilder();
            var w = s.Hp3Sim.World;
            int k = 0;
            for (; k < 60 * 70; k++)
            {
                s.Runner.StepOnce();
                if (k % 4 == 0) yield return null;
                if (k % 240 == 0 && k > 0) { s.Runner.ResetInterpolation(); yield return Frames(2); File.WriteAllBytes(Path.Combine(dir, $"intro_{k / 60:00}s.png"), s.CapturePng(ui.UiTexture)); }
                if (k > 120 && HP.Game.HP3.kwGame.KWCutScene.Playing(w) == null) break;
            }
            log.AppendLine($"intro ended at {k / 60f:0.0} s");
            var hc = HP.Game.HP3.kwGame.Hp3Game.GetHeroController(w);
            var ron = hc?.Pawn;
            var target = w.Actors.OfType<HP.Game.HP3.HGame.RetractumTarget>().Where(r => r.bActive && r.bInCurrentGameState && ron != null)
                          .OrderBy(r => (r.Location - ron.Location).Size()).FirstOrDefault();
            log.AppendLine($"player {ron?.ObjectName} target {target?.ObjectName}");
            HP.Sim.Engine.Actor locked = null;
            int targetRopeParticles = 0;
            float startZ = ron != null ? ron.Location.Z : 0f, maxZ = startZ;
            for (int t = 0; t < 60 * 6 && target != null; t++)
            {
                var cam = hc.rCameraRot();
                var want = (target.Location - hc.vCameraStart()).Rotation();
                int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
                frame = new PlayerInputFrame
                {
                    aTurn = Mathf.Clamp(dy / 3000f, -1f, 1f), aLookUp = Mathf.Clamp(dp / 3000f, -1f, 1f),
                    Buttons = t >= 20 && locked == null && t < 240 ? PlayerButtons.Fire : PlayerButtons.None,
                };
                s.Runner.StepOnce();
                if (locked == null && hc.Cursor is HP.Game.HP3.HGame.SpellCursor sc && sc.aCurrentTarget != null) locked = sc.aCurrentTarget;
                maxZ = Mathf.Max(maxZ, ron.Location.Z);
                if (t % 2 == 0) yield return null;
                if (s.Ue2Emitters.DrawnByClass.TryGetValue("CarpeFlyEmitter", out int particles))
                    targetRopeParticles = Mathf.Max(targetRopeParticles, particles);
                if (t % 20 == 0 && t >= 40 && t <= 200) { s.Runner.ResetInterpolation(); yield return Frames(2); File.WriteAllBytes(Path.Combine(dir, $"pull_{t:000}.png"), s.CapturePng(ui.UiTexture)); }
            }
            frame = PlayerInputFrame.Neutral;
            var renderActors = new List<SimActorState>();
            s.Sim.ReadActors(renderActors);
            var marker = renderActors.Single(a => a.Name == "RetractumTarget34");
            log.AppendLine($"locked {locked?.ObjectName}; ron rose {maxZ - startZ:0}, ends at {ron?.Location} phys {ron?.Physics}");
            Assert.That(HP.Game.HP3.kwGame.Hp3Game.FancySetLocation(ron, new HP.Sim.Vector(3456f, -250f, 367.5f)), Is.True);
            var blockTrigger = w.FindActor("SpellTrigger28");
            HP.Sim.Engine.Actor blockLock = null;
            int blockRopeParticles = 0;
            for (int t = 0; t < 300; t++)
            {
                var cam = hc.rCameraRot();
                var want = (blockTrigger.Location - hc.vCameraStart()).Rotation();
                frame = new PlayerInputFrame
                {
                    aTurn = Mathf.Clamp((short)(want.Yaw - cam.Yaw) / 3000f, -1f, 1f),
                    aLookUp = Mathf.Clamp((short)(want.Pitch - cam.Pitch) / 3000f, -1f, 1f),
                    Buttons = t >= 20 && t < 240 && blockLock == null ? PlayerButtons.Fire : PlayerButtons.None,
                };
                s.Runner.StepOnce();
                blockLock ??= (hc.Cursor as HP.Game.HP3.HGame.SpellCursor)?.aCurrentTarget;
                if (t % 2 != 0) continue;
                yield return null;
                if (!s.Ue2Emitters.DrawnByClass.TryGetValue("CarpeFlyEmitter", out int particles) || particles <= blockRopeParticles)
                    continue;
                blockRopeParticles = particles;
                File.WriteAllBytes(Path.Combine(dir, "pull_block.png"), s.CapturePng(ui.UiTexture));
            }
            log.AppendLine($"rope particles at peak: jump target {targetRopeParticles}, block trigger {blockRopeParticles}");
            File.WriteAllText(Path.Combine(dir, "ch1.log"), log.ToString());
            Debug.Log("[HP3 ch1] " + log);
            Object.Destroy(ui.gameObject);
            Object.Destroy(s.gameObject);
            foreach (var d in UnityEngine.InputSystem.InputSystem.devices.Where(d => d.name.StartsWith("hp3sky")).ToList()) UnityEngine.InputSystem.InputSystem.RemoveDevice(d);
            DestroySettings();
            Assert.That(locked, Is.SameAs(target), "the cursor locked on the target");
            Assert.That(maxZ - startZ, Is.GreaterThan(40f), "Ron was pulled up");
            Assert.That(blockLock, Is.SameAs(blockTrigger), "the cursor locked on the second block's trigger");
            Assert.That(targetRopeParticles, Is.GreaterThan(0));
            Assert.That(blockRopeParticles, Is.GreaterThan(0));
            // H3.CHK2: the anchor lies inside a wall — its sprite box touches no BSP leaf, so the original never draws it.
            Assert.That(marker.Hidden, Is.True, "the anchor's icon (sprite inside the wall) is not drawn");
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Sky_GroundsDada_SkyDrawn()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var hp3 = GameContentSource.FindHp3Root();
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "groundsdada_sky");
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            TempSettings();
            var opt = new SessionOptions
            {
                Map = "HP3_GroundsDADA", Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("hp3sky0") }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => PlayerInputFrame.Neutral,
            };
            var s = GameSession.Create(opt);
            Assert.That(s.Level, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            var ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            yield return Frames(3);
            var log = new StringBuilder();
            float skyLuma = 0;
            for (int k = 0; k <= 60 * 56; k++)
            {
                s.Runner.StepOnce();
                if (k % 4 == 0) yield return null;
                if (k % (60 * 2) == 0 && k > 0)
                {
                    s.Runner.ResetInterpolation();
                    yield return Frames(3);
                    File.WriteAllBytes(Path.Combine(dir, $"view_{k / 60}s.png"), s.CapturePng(ui.UiTexture));
                    if (k == 60 * 30)
                    {
                        // H3.5 Lupin close-up: where the camera and Lupin's drawn mesh are against the simulation.
                        var c0 = s.Locals.Players[0].View.Camera;
                        log.AppendLine($"t30 cam {UnrealSpace.ToUnreal(c0.transform.position)} fov {c0.fieldOfView:0.0} fwd {c0.transform.forward}");
                        var lup = s.Hp3Sim.World.Actors.FirstOrDefault(a => a is HP.Sim.Engine.Pawn && a.Tag == "Lupin");
                        if (lup != null) log.AppendLine($"t30 sim lupin {lup.ObjectName} id {lup.ActorId} at {lup.Location} mesh {lup.Mesh.Path} scale {lup.DrawScale} prepivot {lup.PrePivot}");
                        foreach (var smr in Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None))
                        {
                            if (smr.sharedMesh == null || !smr.enabled) continue;
                            string mn = smr.sharedMesh.name;
                            if (mn.IndexOf("Lupin", System.StringComparison.OrdinalIgnoreCase) < 0 && mn.IndexOf("harry", System.StringComparison.OrdinalIgnoreCase) < 0 && mn.IndexOf("Ron", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                            var baked = new Mesh();
                            smr.BakeMesh(baked, true);
                            float zmin = float.MaxValue, zmax = float.MinValue;
                            foreach (var vtx in baked.vertices) { float z = UnrealSpace.ToUnreal(smr.transform.TransformPoint(vtx)).Z; zmin = Mathf.Min(zmin, z); zmax = Mathf.Max(zmax, z); }
                            Object.Destroy(baked);
                            log.AppendLine($"t30 drawn {mn} at {UnrealSpace.ToUnreal(smr.transform.position)}: posed vertex z {zmin:0.0}..{zmax:0.0}");
                        }
                        foreach (var p in s.Hp3Sim.World.Actors.OfType<HP.Sim.Engine.Pawn>())
                            if (p.Tag == "Harry" || p.Tag == "Ron" || p.Tag == "Lupin") log.AppendLine($"t30 sim {p.ObjectName} at {p.Location} h {p.CollisionHeight}");
                    }
                    if (k != 60 * 16) continue;
                    var cam = s.Locals.Players[0].View.Camera;
                    var rig = cam.GetComponent<SkyZoneRig>();
                    log.AppendLine($"main cam {cam.transform.position} rot {cam.transform.eulerAngles} depth {cam.depth} far {cam.farClipPlane} mask {cam.cullingMask:X} rt {cam.targetTexture?.width}x{cam.targetTexture?.height}");
                    log.AppendLine($"rig {(rig != null)} sky {(rig?.Sky != null)} enabled {rig?.Sky?.enabled} depth {rig?.Sky?.depth} pos {rig?.Sky?.transform.position} skyPos {rig?.SkyPosition} target {rig?.Target?.width}x{rig?.Target?.height}");
                    if (rig?.Target != null)
                    {
                        var png = CaptureUtil.ReadPng(rig.Target);
                        File.WriteAllBytes(Path.Combine(dir, "skyrt_16s.png"), png);
                        var t = new Texture2D(2, 2);
                        t.LoadImage(png);
                        var px = t.GetPixels32();
                        skyLuma = (float)px.Average(p => (p.r + p.g + p.b) / 3.0);
                        log.AppendLine($"sky target mean luma {skyLuma:0.0}");
                    }
                    if (rig != null)
                    {
                        var sp = rig.SkyPosition;
                        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                        {
                            if ((r.bounds.ClosestPoint(sp) - sp).magnitude > 60f) continue;
                            log.AppendLine($"  near sky: {r.name} ({r.GetType().Name}) en {r.enabled} active {r.gameObject.activeInHierarchy} layer {r.gameObject.layer} bounds {r.bounds.center}Â±{r.bounds.extents} mats {string.Join(",", r.sharedMaterials.Select(m => m == null ? "null" : m.shader.name + ":" + (m.mainTexture != null ? m.mainTexture.name : "-")))}");
                        }
                        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.sharedMaterial != null && r.sharedMaterial.shader.name.Contains("Backdrop")))
                            log.AppendLine($"  backdrop: {r.name} bounds {r.bounds.center}Â±{r.bounds.extents}");
                    }
                }
            }
            File.WriteAllText(Path.Combine(dir, "sky.log"), log.ToString());
            Debug.Log("[HP3 sky] " + log);
            Object.Destroy(ui.gameObject);
            Object.Destroy(s.gameObject);
            foreach (var d in UnityEngine.InputSystem.InputSystem.devices.Where(d => d.name.StartsWith("hp3sky")).ToList()) UnityEngine.InputSystem.InputSystem.RemoveDevice(d);
            DestroySettings();
            Assert.That(skyLuma, Is.GreaterThan(10f), "the sky camera draws the sky zone (not black)");
        }
    }
}
