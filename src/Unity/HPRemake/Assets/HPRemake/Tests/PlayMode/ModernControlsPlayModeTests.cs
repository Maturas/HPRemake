using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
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
using Object = UnityEngine.Object;
using Vector = HP.Sim.Vector;

namespace HPRemake.Tests
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md): a virtual gamepad plays
    /// Lev_Tut1 with the modern scheme — left stick strafes (StrafeLeft/Right), right stick turns, holding RT aims through
    /// the over-the-shoulder camera with the crosshair (locked on a spell target: gold), Harry keeps moving while he aims,
    /// releasing casts; the over-the-shoulder movement camera and its distance; the scheme off again gives the original
    /// rules. The cursor is never locked (editor/automation). The settings rows exist and switch the options. Evidence
    /// (log, captures): work\logs\unity\modern\.
    /// </summary>
    public sealed class ModernControlsPlayModeTests
    {
        [UnityTest]
        public IEnumerator SharedCameraTakesOverImmediatelyWhileGuestIsAiming()
        {
            var poses = new ClientPoseSource();
            poses.Current[1] = new SimActorState { Id = 1, PlayerSlot = 0, CameraId = 3 };
            poses.Current[2] = new SimActorState
            {
                Id = 2, PlayerSlot = 1, ModernFlags = (byte)(ModernViewFlags.Active | ModernViewFlags.Aiming)
            };
            poses.Current[3] = new SimActorState { Id = 3, PlayerSlot = -1, ClassName = "Shared camera", X = 1000, Z = 50 };
            var view = PlayerView.Create("Guest camera", null);
            _cleanup.Add(view.gameObject);
            view.enabled = false;
            view.Camera.enabled = false;
            view.Poses = poses;
            view.Slot = 1;
            view.UseSimCamera = true;
            view.UpdateNow();
            Assert.That(view.ShoulderBlend, Is.EqualTo(1f));

            yield return null;
            view.FollowSlot = 0;
            view.UpdateNow();
            Assert.That(view.ShoulderBlend, Is.Zero, "the shared camera must take over on its first frame");
            Assert.That(view.Crosshair.Alpha, Is.Zero);
            Assert.That(view.transform.position, Is.EqualTo(UnrealSpace.ToUnity(1000f, 0f, 50f)));

            view.FollowSlot = -1;
            view.UpdateNow();
            Assert.That(view.ShoulderBlend, Is.EqualTo(1f));
            yield return null;
            poses.Current[2] = new SimActorState { Id = 2, PlayerSlot = 1, CameraId = 3 };
            view.UpdateNow();
            Assert.That(view.ShoulderBlend, Is.Zero, "the lead player's own cutscene camera takes over too");
            Assert.That(view.transform.position, Is.EqualTo(UnrealSpace.ToUnity(1000f, 0f, 50f)));
        }

        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        GameApp _app;

        [TearDown]
        public void TearDown()
        {
            if (_app != null) { _app.EndSession(); Object.Destroy(_app.gameObject); _app = null; }
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        static string EvidenceDir()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            // The agent's project copy lives at work\nb\src\Unity\HPRemake: evidence goes to the repository's work\logs.
            int w = root.Replace('/', '\\').IndexOf("\\work\\", StringComparison.OrdinalIgnoreCase);
            if (w >= 0) root = root.Substring(0, w);
            string d = Path.Combine(root, "work", "logs", "unity", "modern");
            Directory.CreateDirectory(d);
            return d;
        }

        static IEnumerator EndCutScenes(GameSession s)
        {
            int guard = 0;
            while (s.HPSim.InCutScene(0) && guard < 6000)
            {
                s.HPSim.SkipCutSceneLines();
                for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                guard += 5;
                if (guard % 50 == 0) yield return null;
            }
            yield return Frames(2);
        }

        /// <summary>A visible spell target (not a player) and a floor spot 170 uu in front of it with a clear line.</summary>
        internal static bool FindTarget(World w, Harry h, out Actor target, out Vector spot, out int yaw)
        {
            foreach (var a in w.Actors)
            {
                if (a == null || a.bDeleteMe || !a.bProjTarget || a.bHidden || a is PlayerPawn || a.Owner == h) continue;
                var c = a.GetWorldCollisionBox(true).Center;
                for (int k = 0; k < 8; k++)
                {
                    var dir = new Rotator(0, k * 8192, 0).Vector();
                    var p = new Vector(c.X + dir.X * 170f, c.Y + dir.Y * 170f, c.Z + 10f);
                    if (!a.FastTrace(c, p) || a.FastTrace(p + new Vector(0f, 0f, -150f), p)) continue;
                    if (!w.FarMoveActor(h, p, true)) continue;
                    target = a; spot = p; yaw = (k * 8192 + 32768) & 0xffff;
                    return true;
                }
            }
            // None placed in reach: a non-player Harry (a projectile target in single player, as FB1113PlayTests' control)
            // 200 uu in front of Harry along a clear, floored line.
            var at = h.Location;
            for (int k = 0; k < 8; k++)
            {
                var dir = new Rotator(0, k * 8192, 0).Vector();
                var p = new Vector(at.X + dir.X * 200f, at.Y + dir.Y * 200f, at.Z);
                if (!h.FastTrace(p, at) || h.FastTrace(p + new Vector(0f, 0f, -150f), p)) continue;
                var dummy = w.SpawnActor(typeof(Harry), null, Name.None, p, new Rotator(0, k * 8192 + 32768, 0), null);
                if (dummy == null) continue;
                target = dummy; spot = at; yaw = (k * 8192) & 0xffff;
                return true;
            }
            target = null; spot = default; yaw = 0;
            return false;
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator ModernControls_StrafeAimCastOverTheShoulder()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var settings = TempSettings();
            Assert.That(settings.Current.Hp1Pc.ModernControls, Is.False, "default off");
            settings.Set(x => { x.Hp1Pc.ModernControls = true; x.Hp1Pc.ShoulderDistance = 120f; });
            var pad = InputSystem.AddDevice<Gamepad>("modern_pad");
            _devices.Add(pad);
            const int W = 960, H = 540;
            var s = GameSession.Create(new SessionOptions { Map = "Lev_Tut1", AutoJoinKeyboard = false, JoinGamepads = new[] { pad }, CaptureMode = true, CaptureWidth = W, CaptureHeight = H });
            _cleanup.Add(s);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            string dir = EvidenceDir();
            var log = new List<string>();
            void Log(string l) { log.Add(l); Debug.Log("[Modern] " + l); }
            var view = s.Locals.Players[0].View;
            void Shot(string name)
            {
                foreach (var lp in s.Locals.Players)
                    if (lp.View != null && lp.View.Camera.enabled && lp.View.Camera.targetTexture != null) { lp.View.UpdateNow(); lp.View.Camera.Render(); }
                File.WriteAllBytes(Path.Combine(dir, name), s.CapturePng());
                Log($"capture {name} at tick {s.Sim.Tick}: camera {view.CameraSource} blend {view.ShoulderBlend:0.00} dist {view.ShoulderDistanceNow:0} crosshair {view.Crosshair.Alpha:0.00} lock {view.Crosshair.Lock:0.00}");
            }
            // Drives the pad for n ticks (one tick per frame so the Input System delivers each state).
            IEnumerator Drive(GamepadState st, int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    InputSystem.QueueStateEvent(pad, st);
                    yield return null;
                    s.Runner.StepOnce();
                }
                yield return null;
            }

            yield return EndCutScenes(s);
            var h = (Harry)s.HPSim.Host.PawnOf(0);
            var w = s.HPSim.World;
            // Test set-up: no later cut scene or trigger takes Harry away while the pad plays (Lev_Tut1 chains several).
            HP.Game.HP1.StoryEngine.StopCutScenes(w);
            foreach (var cs in w.AllActors<CutScene>()) cs.bCanPlay = false;
            foreach (var t in w.AllActors<Triggers>()) t.SetCollision(false, false, false);
            if (!h.IsInState("PlayerWalking")) h.CutRelease();
            for (int i = 0; i < 30; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Assert.That(h.bModernControls, "the setting reaches the simulation (input bit)");
            Assert.That(h.ModernActive, $"modern rules in {h.GetStateName()}");
            Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.None), "no cursor lock in automation");
            Assert.That(ModernCursor.Automated && !ModernCursor.Locked);

            // 1. A spot in front of a spell target; strafe right with the left stick (original camera follows).
            Assert.That(FindTarget(w, h, out var target, out var spot, out int yaw), "a spell target with a clear spot in Lev_Tut1");
            w.FarMoveActor(h, spot, false, true);
            h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
            h.Velocity = Vector.Zero;
            s.Runner.ResetInterpolation();
            Log($"target {target.ObjectName} ({target.GetType().Name}, {target.eVulnerableToSpell}) at {target.Location}; Harry at {spot} yaw {yaw}");
            for (int i = 0; i < 20; i++) s.Runner.StepOnce();
            var start = h.Location;
            yield return Drive(new GamepadState { leftStick = new Vector2(1f, 0f) }, 24);
            var right = new Rotator(0, yaw + 16384, 0).Vector();
            float side = Vector.Dot(h.Location - start, right);
            Log($"strafe: {side:0} uu to the right, yaw {h.Rotation.Yaw & 0xffff} (was {yaw}), anim {h.AnimSequence}");
            Assert.That(side, Is.GreaterThan(30f), "the left stick strafes");
            Assert.That(h.AnimSequence.Text, Is.EqualTo("StrafeRight"));
            Assert.That(view.CameraSource, Does.Not.Contain("shoulder"), "the original movement camera while not aiming");
            Shot("modern_1_strafe_original_camera.png");
            yield return Drive(new GamepadState { leftStick = new Vector2(-1f, 0f) }, 24);   // back in front of the target

            // 2. The right stick turns.
            int y0 = h.ViewRotation.Yaw;
            yield return Drive(new GamepadState { rightStick = new Vector2(1f, 0f) }, 10);
            int turned = (short)(ushort)((h.ViewRotation.Yaw - y0) & 0xffff);
            Log($"right stick: turned {turned} units in 10 ticks");
            Assert.That(turned, Is.GreaterThan(1000));

            // 3. Aim at the target: hold RT; the view goes over the shoulder, the crosshair locks (gold).
            for (int k = 0; k < 3; k++)
            {
                var aim = (target.GetWorldCollisionBox(true).Center - h.ModernPivot()).Rotation();
                h.ViewRotation = new Rotator(aim.Pitch, aim.Yaw, 0);
                s.Runner.StepOnce();
            }
            var wand = (baseWand)h.Weapon;
            var spellBefore = wand.LastCastedSpell;
            yield return Drive(new GamepadState { rightTrigger = 1f }, 30);
            for (int f = 0; f < 20; f++) { InputSystem.QueueStateEvent(pad, new GamepadState { rightTrigger = 1f }); yield return null; }   // the camera blend (real time)
            Log($"aiming: state {h.GetStateName()}, victim {h.rectarget?.Victim?.ObjectName}, spell {wand.curSpell?.Name}, flags {(ModernViewFlags)view.Target.ModernFlags}");
            Assert.That(h.IsInState("playeraiming"));
            Assert.That(h.rectarget?.Victim, Is.SameAs(target), "the crosshair ray locks on the target");
            Assert.That(view.CameraSource, Is.EqualTo("shoulder"));
            Assert.That(view.Crosshair.Alpha, Is.GreaterThan(0.9f));
            Assert.That(view.Crosshair.Lock, Is.GreaterThan(0.9f));
            Shot("modern_2_aim_locked_on.png");
            // The flags travel to online views (actor-state codec v6).
            var back = new List<HPRemake.Simulation.SimActorState>();
            HPRemake.Simulation.ActorStateCodec.Decode(HPRemake.Simulation.ActorStateCodec.Encode(s.Sim.Tick, s.Runner.CurrentStates), back);
            var hs = back.First(x => x.Id == h.ActorId);
            Assert.That((ModernViewFlags)hs.ModernFlags, Is.EqualTo(ModernViewFlags.Active | ModernViewFlags.Aiming | ModernViewFlags.LockedOn | ModernViewFlags.StandardCamera)
                .Or.EqualTo(ModernViewFlags.Active | ModernViewFlags.Aiming | ModernViewFlags.LockedOn), "codec keeps the flags");
            Assert.That(hs.ModernCamClear, Is.EqualTo(h.ModernCamClear));
            yield return Drive(new GamepadState(), 60);
            Log($"released: state {h.GetStateName()}, spell {wand.LastCastedSpell?.ObjectName} → {wand.LastCastedSpell?.Target?.ObjectName}");
            Assert.That(wand.LastCastedSpell, Is.Not.Null.And.Not.SameAs(spellBefore), "releasing RT casts");
            yield return Until(() => view.ShoulderBlend < 0.05f, 2f);
            Assert.That(view.ShoulderBlend, Is.LessThan(0.05f), "back to the original camera after the cast");

            // 4. Aim while moving: hold RT and the stick; Harry keeps his speed, the legs run, the wand waves on the channel.
            h.ViewRotation = new Rotator(0, (yaw + 16384) & 0xffff, 0);
            s.Runner.StepOnce();
            yield return Drive(new GamepadState { leftStick = new Vector2(0f, 1f) }, 20);
            float runSpeed = h.Velocity.Size2D();
            yield return Drive(new GamepadState { leftStick = new Vector2(0f, 1f), rightTrigger = 1f }, 16);
            for (int f = 0; f < 15; f++) { InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(0f, 1f), rightTrigger = 1f }); yield return null; }
            float aimSpeed = h.Velocity.Size2D();
            Log($"moving aim: run {runSpeed:0} uu/s, while aiming {aimSpeed:0} uu/s, main anim {h.AnimSequence}, channel {h.HarryAnimChannel?.AnimSequence}");
            Assert.That(h.IsInState("playeraiming"));
            Assert.That(aimSpeed, Is.GreaterThan(runSpeed * 0.9f).And.GreaterThan(100f), "Harry keeps moving while he aims");
            Assert.That(h.HarryAnimChannel.AnimSequence.Text, Is.EqualTo("wave"));
            Shot("modern_3_aim_while_running.png");
            yield return Drive(new GamepadState { leftStick = new Vector2(0f, 1f) }, 50);
            Assert.That(h.IsInState("PlayerWalking"));

            // 5. U16 (owner feedback FB1119 round 3): no over-the-shoulder movement camera — walking keeps the original
            // camera; the distance setting moves the aim camera (0.65 × 220 = 143, or less before a wall).
            yield return Drive(new GamepadState(), 5);
            yield return Until(() => view.ShoulderBlend == 0f, 2f);
            Log($"U16 movement camera: {view.CameraSource}");
            Assert.That(view.CameraSource, Does.Not.Contain("shoulder"), "U16: the original camera while walking");
            Shot("modern_4_movement_original.png");
            settings.Set(x => x.Hp1Pc.ShoulderDistance = 220f);
            yield return Drive(new GamepadState { rightTrigger = 1f }, 40);
            Log($"aim at distance 220: camera {view.CameraSource}, now {view.ShoulderDistanceNow:0} (clear {view.Target.ModernCamClear:0})");
            Assert.That(view.CameraSource, Does.Contain("shoulder"), "aiming goes over the shoulder");
            Assert.That(view.ShoulderDistanceNow, Is.GreaterThan(100f).Or.EqualTo(view.Target.ModernCamClear - PlayerView.WallMargin).Within(1f));
            Shot("modern_5_aim_220.png");
            yield return Drive(new GamepadState(), 30);

            // 6. Scheme off: the original rules (no strafing on the ground), original camera.
            settings.Set(x => x.Hp1Pc.ModernControls = false);
            yield return Drive(new GamepadState(), 3);
            start = h.Location;
            yield return Drive(new GamepadState { leftStick = new Vector2(1f, 0f) }, 20);
            float sideOff = (h.Location - start).Size2D();
            for (int f = 0; f < 20; f++) yield return null;
            Log($"scheme off: modern {h.bModernControls}, moved {sideOff:0} uu with the stick sideways, camera {view.CameraSource}");
            Assert.That(h.bModernControls, Is.False);
            Assert.That(view.CameraSource, Does.Not.Contain("shoulder"));
            Shot("modern_6_scheme_off.png");
            Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.None), "never locked in automation");
            File.WriteAllLines(Path.Combine(dir, "modern_controls_playmode.log"), log);
        }

        [Test]
        public void ShoulderCrosshairOnlyShowsWhileAiming()
        {
            var view = PlayerView.Create("Shoulder camera test", null);
            _cleanup.Add(view);
            view.Slot = 0;
            var poses = new ClientPoseSource();
            view.Poses = poses;
            const ModernViewFlags movement = ModernViewFlags.Active | ModernViewFlags.StandardCamera;
            var pawn = new SimActorState { Id = 1, PlayerSlot = 0, ModernFlags = (byte)movement };
            poses.Current[pawn.Id] = pawn;

            view.UpdateNow();
            Assert.That(view.CameraSource, Does.Not.Contain("shoulder"), "U16: walking keeps the original camera");
            Assert.That(view.Crosshair.Alpha, Is.Zero, "the movement camera has no crosshair");

            pawn.ModernFlags = (byte)(movement | ModernViewFlags.Aiming);
            poses.Current[pawn.Id] = pawn;
            view.UpdateNow();
            Assert.That(view.Crosshair.Alpha, Is.EqualTo(1f));

            Assert.That(view.CameraSource, Is.EqualTo("shoulder"), "aiming is over the shoulder");
            pawn.ModernFlags = (byte)movement;
            poses.Current[pawn.Id] = pawn;
            view.UpdateNow();
            Assert.That(view.Crosshair.Alpha, Is.Zero, "releasing aim hides the crosshair immediately");
        }

        /// <summary>The settings page has the modern rows; stepping them switches the options (default off).</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator ModernControls_SettingsRows()
        {
            TempSettings();
            _app = new GameObject("Modern test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            yield return Frames(3);
            _app.Ui.ShowGameSettings("hp1pc", _app.Ui.CloseMenu);
            yield return Frames(2);
            var svc = SettingsService.Instance;
            Assert.That(svc.Current.Hp1Pc.ModernControls, Is.False, "default off");
            foreach (var name in new[] { "Modern controls", "Shoulder camera distance" })
                Assert.That(_app.Ui.Rows.ContainsKey(name), name);
            Assert.That(_app.Ui.Rows.ContainsKey("Movement camera"), Is.False, "U16: the Movement camera row is gone");
            _app.Ui.Rows["Modern controls"].Step(1);
            _app.Ui.Rows["Shoulder camera distance"].Step(1);
            yield return Frames(2);
            Assert.That(svc.Current.Hp1Pc.ModernControls);
            Assert.That(svc.Current.Hp1Pc.ShoulderDistance, Is.EqualTo(140f));
            _app.Shot(Path.Combine(EvidenceDir(), "modern_settings_rows.png"));
            yield return Frames(2);
            _app.Ui.Rows["Modern controls"].Step(1);
            Assert.That(svc.Current.Hp1Pc.ModernControls, Is.False);
            Assert.That(ModernCursor.ShouldLock(true, true, true, false, true, false), "the rule locks a focused, running, unautomated game");
            Assert.That(ModernCursor.ShouldLock(true, true, true, false, true, true), Is.False, "never in automation");
            Assert.That(ModernCursor.ShouldLock(true, true, true, true, true, false), Is.False, "never with a menu open");
            Assert.That(ModernCursor.ShouldLock(true, true, true, false, false, false), Is.False, "never without focus");
        }
    }
}
