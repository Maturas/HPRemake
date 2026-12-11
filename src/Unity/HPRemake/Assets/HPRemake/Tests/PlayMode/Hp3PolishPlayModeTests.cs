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
    /// hp3polish (FB1126 / H3.11 leftovers), muted (-mute), hidden batch editor: the Express walked by input
    /// (Hp3ExpressRunThrough, byInput) from the opening to the level change, with on-screen checks along the way:
    /// • T19: the gestures at the lock box (three, apart, on the turning circle) — capture 13_0110_companions_cast.
    /// • T20: the Lumos wall (LumosSparklesTrigger1) after Lumos: the sim opacity and the alpha the presenter draws it
    ///   with, logged per approach; capture near it.
    /// • T24: the fallen crates (FallBox1, HProps.CratesFalling 'Tumble'): capture once they lie and the hero is near;
    ///   the crates' bone positions vs the BlockingVolumes around them logged.
    /// • T29: a hit on the player's hero fades the health portraits in: capture after a hit, HUD item drawn.
    /// • T25: the wizard card spawned by 0157's "Trigger SpawnWC1": drawn (a visual with enabled renderers); capture.
    /// • Head-look: a speaker's neck/head bone turn during a bump line turns the head toward the player (world-space
    ///   rotation axis of the head bone measured with the turn on vs off, for each composition of UnrealAnimator).
    /// Captures/log: work\logs\unity\hp3_unity\hp3polish\express\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Polish
    /// </summary>
    public sealed class Hp3PolishPlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "hp3polish", sub);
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
            public Func<int, int, PlayerInputFrame?> Input;
            public Hp3Simulation Sim => S.Hp3Sim;
            public World W => Sim.World;

            public void Shot(string name)
            {
                var png = S.CapturePng(Ui.UiTexture);
                File.WriteAllBytes(Path.Combine(Dir, $"{name}_t{S.Sim.Tick}.png"), png);
                Note($"shot {name}");
            }

            public void Note(string what) => Log.AppendLine($"{S.Sim.Tick},{what}");
        }

        IEnumerator Start(Run r, string map, int players = 1)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            var pads = new Gamepad[players];
            for (int i = 0; i < pads.Length; i++) pads[i] = InputSystem.AddDevice<Gamepad>("hp3polishpad" + i);
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = pads, MaxLocalPlayers = players, ReservedLocalPlayers = players,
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
            Debug.Log($"[HP3 polish test] {name}:\n{r.Log}");
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp3polish")).ToList()) InputSystem.RemoveDevice(d);
            DestroySettings();
        }

        static PlayerInputFrame Frame(DeviceInput d) => new PlayerInputFrame
        {
            aForward = d.aForward, aStrafe = d.aStrafe, aTurn = d.aTurn, aLookUp = d.aLookUp, aUp = d.aUp,
            Buttons = (PlayerButtons)(ushort)d.Buttons, Pressed = (PlayerButtons)(ushort)d.Pressed,
        };

        static Vector3 U(HP.Sim.Vector v) => UnrealSpace.ToUnity(v.X, v.Y, v.Z);
        static string F(Vector3 u) { var l = UnrealSpace.ToUnreal(u); return $"({l.X:0},{l.Y:0},{l.Z:0})"; }

        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3Polish_ChallengeLocalSeatsAndCamera()
        {
            var hp3 = GameContentSource.FindHp3Root();
            if (hp3 == null) Assert.Ignore("HP3 install missing");
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "challenge_local_coop");
            Directory.CreateDirectory(dir);
            foreach (string map in new[] { "HP3_Ch1CarpeRetractum", "HP3_Ch2Draconifors", "HP3_Ch3Glacius" })
            {
                var r = new Run { Dir = dir };
                yield return Start(r, map, 3);
                try
                {
                    var locals = r.S.Locals.Players.OrderBy(p => p.Slot).ToArray();
                    Assert.That(locals.Select(p => p.Slot), Is.EqualTo(new[] { 0, 1, 2 }));
                    bool checkedCutscene = false;
                    for (int i = 0; i < 60 * 120; i++)
                    {
                        r.S.Runner.StepOnce();
                        var scene = KWCutScene.Playing(r.W);
                        var controller = scene?.PlayerController;
                        if (!checkedCutscene && controller != null && controller.bStasis && scene.CameraToBeControlled != null)
                        {
                            yield return Frames(2);
                            Assert.That(scene.CameraToBeControlled, Is.SameAs(controller.Camera));
                            Assert.That(r.S.SingleCutSceneView, Is.True);
                            Assert.That(locals.Count(p => p.View.Camera.enabled), Is.EqualTo(1));
                            foreach (var local in locals)
                                Assert.That(local.View.FollowSlot, Is.EqualTo(local.Slot == controller.PlayerIndex ? -1 : controller.PlayerIndex));
                            foreach (var local in locals)
                                Assert.That(r.Sim.ViewPawnOf(local.Slot), Is.InstanceOf<HPHeroPawn>());
                            r.Shot(map + "_intro");
                            checkedCutscene = true;
                        }
                        if (i > 120 && scene == null && Hp3Game.GetHeroController(r.W)?.Pawn != null) break;
                    }
                    for (int i = 0; i < 150; i++) r.S.Runner.StepOnce();
                    yield return Frames(3);
                    if (map == "HP3_Ch1CarpeRetractum") Assert.That(checkedCutscene, Is.True);
                    Assert.That(r.S.SingleCutSceneView, Is.False);
                    Assert.That(locals.All(p => p.View.Camera.enabled && p.View.FollowSlot == -1), Is.True);
                    foreach (var local in locals)
                    {
                        Assert.That(r.Sim.TryReadViewFlash(local.Slot, out _, out _, out _, out float brightness), Is.True);
                        Assert.That(brightness, Is.GreaterThan(0.95f), $"seat {local.Slot} recovered from the cutscene fade");
                    }
                    var lead = r.W.Level.PlayerHeroActor;
                    var pawns = locals.Select(p => r.Sim.ViewPawnOf(p.Slot)).ToArray();
                    Assert.That(pawns.Select(p => p.GetType()).Distinct().Count(), Is.EqualTo(3));
                    Assert.That(pawns.All(p => !p.bHidden && (p.Location - lead.Location).Size() < 150f), Is.True);
                    r.Shot(map + "_split");
                }
                finally
                {
                    Finish(r, map);
                }
                yield return Frames(2);
            }
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Hp3Polish_ReloadDoesNotRestoreRemovedLocalPlayer()
        {
            var r = new Run { Dir = Path.Combine(Path.GetTempPath(), $"hpremake_local_reseat_{Guid.NewGuid():N}") };
            Directory.CreateDirectory(r.Dir);
            try
            {
                yield return Start(r, "HP3_Ch3Glacius", 3);
                r.S.Saves = new SaveStore(r.Dir);
                Assert.That(r.Sim.HasPlayer(2), Is.True);
                Assert.That(r.S.SaveTo(0, "test"), Is.True, r.S.Message);

                var leaving = r.S.Locals.Players.Single(p => p.Slot == 2);
                r.S.Locals.Leave(leaving);
                Assert.That(r.Sim.HasPlayer(2), Is.False);
                Assert.That(r.S.LoadFrom(0), Is.True, r.S.Message);
                Assert.That(r.Sim.HasPlayer(0) && r.Sim.HasPlayer(1), Is.True);
                Assert.That(r.Sim.HasPlayer(2), Is.False, "loading a three-seat save must not restore a removed local player");
            }
            finally
            {
                if (r.S != null) Finish(r, "local_reseat");
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3Polish_QuickSaveDuringSharedCutscene()
        {
            var r = new Run { Dir = OutDir("cutscene_quicksave") };
            try
            {
                yield return Start(r, "HP3_Ch1CarpeRetractum", 3);
                r.S.Saves = new SaveStore(Path.Combine(Path.GetTempPath(), $"hpremake_cutscene_{Guid.NewGuid():N}"));
                for (int i = 0; i < 60 * 15 && (i < 90 || r.Sim.LockedCutSceneSlot() < 0); i++) r.S.Runner.StepOnce();
                var scene = KWCutScene.Playing(r.W);
                Assert.That(scene, Is.Not.Null);
                yield return Frames(2);
                Assert.That(r.S.SingleCutSceneView, Is.True);
                Assert.That(r.S.SaveTo(SaveStore.QuickSlot, "quick"), Is.True, r.S.Message);
                for (int i = 0; i < 120; i++) r.S.Runner.StepOnce();
                Assert.That(r.S.LoadFrom(SaveStore.QuickSlot), Is.True, r.S.Message);
                Assert.That(KWCutScene.Playing(r.W)?.ScriptFileName, Is.EqualTo(scene.ScriptFileName));
                int quiet = 0;
                for (int i = 0; i < 60 * 120 && quiet < 150; i++)
                {
                    r.S.Runner.StepOnce();
                    quiet = KWCutScene.Playing(r.W) == null ? quiet + 1 : 0;
                }
                Assert.That(quiet, Is.EqualTo(150), "the opening scenes should hand control back");
                yield return Frames(3);
                Assert.That(r.S.SingleCutSceneView, Is.False);
                Assert.That(r.S.Locals.Players.Count, Is.EqualTo(3));
                Assert.That(r.S.Locals.Players.All(p => p.View.Camera.enabled && p.View.FollowSlot == -1), Is.True);
                Assert.That(r.S.Locals.Players.All(p => r.Sim.ViewPawnOf(p.Slot) is HPHeroPawn pawn && !pawn.bHidden), Is.True);
            }
            finally { Finish(r, "cutscene_quicksave"); }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3Polish_GlaciusABridgeDrawsSwitchMaterials()
        {
            var r = new Run { Dir = OutDir("glacius_switch_materials") };
            try
            {
                yield return Start(r, "HP3_Ch3Glacius");
                var scene = r.S.Level;
                var textures = scene.BspRoot.GetComponentsInChildren<Renderer>()
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .Where(material => material != null && material.mainTexture != null)
                    .Select(material => material.mainTexture).Distinct().ToArray();
                Assert.That(textures, Has.None.EqualTo(scene.Source.Textures.Missing));
                Assert.That(textures.Any(t => t.name.EndsWith("floor_fire_GL", StringComparison.OrdinalIgnoreCase)), Is.True);
                Assert.That(textures.Any(t => t.name.StartsWith("HP3_Gameplay.waterfall.GlaciusWet", StringComparison.OrdinalIgnoreCase)), Is.True);
                var placedMeshTextures = scene.ActorRoot.GetComponentsInChildren<MeshRenderer>()
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .Where(material => material != null && material.mainTexture != null)
                    .Select(material => material.mainTexture).Distinct().ToArray();
                Assert.That(placedMeshTextures, Has.None.EqualTo(scene.Source.Textures.Missing));
                Assert.That(placedMeshTextures.Any(t => t.name.Equals("Engine.DefaultTexture", StringComparison.OrdinalIgnoreCase)), Is.True);

                for (int i = 0; i < 60 * 120 && (i < 120 || KWCutScene.Playing(r.W) != null); i++) r.S.Runner.StepOnce();
                yield return Frames(3);
                r.Shot("bridge_materials");

                const string waterfallShader = "HP3_MaterialSwitch_HW.waterfall.HP3_Glacius_Switch_Shader_01";
                var waterfall = scene.BspRoot.GetComponentsInChildren<Renderer>()
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .Where(material => material != null && material.name == waterfallShader).Distinct().ToArray();
                Assert.That(waterfall, Is.Not.Empty);
                var liquid = r.Sim.Snapshot();
                var hero = r.Sim.ViewPawnOf(0);
                r.W.FindActor("MaterialTrigger4").Trigger(hero, hero);
                yield return Frames(3);
                foreach (var material in waterfall)
                    Assert.That(material.mainTexture.name, Does.EndWith(".GL_stone_streaktrack").IgnoreCase);
                r.Sim.Restore(liquid);
                yield return Frames(3);
                foreach (var material in waterfall)
                    Assert.That(material.mainTexture.name, Does.StartWith("HP3_Gameplay.waterfall.GlaciusWet").IgnoreCase);
            }
            finally
            {
                Finish(r, "bridge_materials");
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3Polish_GlaciusPartyHealthAndTravel()
        {
            var r = new Run { Dir = OutDir("glacius_party_health") };
            try
            {
                yield return Start(r, "HP3_Ch3Glacius", 3);
                for (int i = 0; i < 60 * 120 && (i < 120 || KWCutScene.Playing(r.W) != null); i++) r.S.Runner.StepOnce();
                var guest = r.Sim.ViewPawnOf(2) as HPHeroPawn;
                Assert.That(guest, Is.TypeOf<Hermione>());
                int healthy = guest.Health;
                guest.TakeDamage(10, null, guest.Location, HP.Sim.Vector.Zero, "DementorFrostDamage");
                for (int i = 0; i < 30; i++) r.S.Runner.StepOnce();
                yield return Frames(3);

                Assert.That(guest.Health, Is.EqualTo(healthy - 10));
                var drawn = Hp3HudRenderer.LastItems(0);
                Assert.That(drawn, Does.Contain("health "));
                foreach (var slot in new[] { 1, 2 }) Assert.That(drawn, Does.Contain(r.Sim.ViewPawnOf(slot).Label));
                r.Shot("guest_health");

                var pickup = r.W.AllActors<ChallengeStar>("GLS01").Single();
                pickup.SpawnCopy(r.Sim.ViewPawnOf(0));
                Assert.That(Hp3Game.ChallengeStarManagerOf(r.W).HasChallengeStarBeenFound("GLS01"), Is.True);
                Hp3Game.ServerTravel(r.W, "HP3_Ch3GlaciusB");
                r.S.Runner.StepOnce();
                yield return Frames(3);

                Assert.That(r.Sim.Map, Is.EqualTo("HP3_Ch3GlaciusB").IgnoreCase);
                Assert.That(Hp3Game.ChallengeStarManagerOf(r.W).HasChallengeStarBeenFound("GLS01"), Is.True);
                for (int i = 0; i < 150; i++) r.S.Runner.StepOnce();
                yield return Frames(3);
                var arrived = (HPHeroPawn)r.Sim.ViewPawnOf(2);
                Assert.That(arrived, Is.TypeOf<Hermione>());
                Assert.That(arrived.Health, Is.EqualTo(healthy - 10));
                var lead = r.W.Level.PlayerHeroActor;
                Assert.That(r.S.Locals.Players.All(p => p.View.Camera.enabled && p.View.FollowSlot == -1), Is.True);
                foreach (var slot in new[] { 1, 2 })
                    Assert.That((r.Sim.ViewPawnOf(slot).Location - lead.Location).Size(), Is.LessThan(150f));
                r.Shot("part_b_arrival");

                r.S.Saves = new SaveStore(Path.Combine(Path.GetTempPath(), $"hpremake_glacius_coop_{Guid.NewGuid():N}"));
                r.S.SelectedSlot = 2;
                Assert.That(r.S.SaveTo(2, "savepoint", true), Is.True, r.S.Message);
                int checkpointTick = r.Sim.Tick;
                arrived.KillPawn();
                for (int i = 0; i < 600 && !r.S.Runner.Paused; i++) r.S.Runner.StepOnce();
                Assert.That(r.S.Runner.Paused, Is.True);
                yield return Frames(3);

                Assert.That(r.Sim.Tick, Is.EqualTo(checkpointTick));
                Assert.That(r.S.LoadLog.Single(), Does.StartWith("2:HP3_Ch3GlaciusB").IgnoreCase);
                Assert.That(Hp3Game.ChallengeStarManagerOf(r.W).HasChallengeStarBeenFound("GLS01"), Is.True);
                foreach (var slot in new[] { 0, 1, 2 }) Assert.That(r.Sim.ViewPawnOf(slot), Is.InstanceOf<HPHeroPawn>());
                Assert.That(r.Sim.ViewPawnOf(2).Health, Is.EqualTo(healthy - 10));
            }
            finally
            {
                Finish(r, "glacius_party_health");
            }
        }

        [UnityTest]
        public IEnumerator Hp3Polish_LocalCoopFocusAndDementor()
        {
            var hp3 = GameContentSource.FindHp3Root();
            if (hp3 == null) Assert.Ignore("HP3 install missing");
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "coop_focus");
            Directory.CreateDirectory(dir);
            var r = new Run { Dir = dir };
            yield return Start(r, "HP3_Adv1Express", 3);
            try
            {
                Assert.That(r.S.Locals.Players.Count, Is.EqualTo(3));
                var w = r.W;
                for (int k = 0; k < 60 * 150 && !(k > 120 && KWCutScene.Playing(w) == null); k++) r.S.Runner.StepOnce();
                var leader = Hp3Game.GetHeroController(w);
                var focus = w.AllActors<KWCutScene>().First();
                focus.bInCutScene = true;
                yield return Frames(2);
                Assert.That(r.S.SingleCutSceneView, Is.False, "an unlocked view keeps split screen");
                Assert.That(r.S.FollowSlotFor(1), Is.EqualTo(-1));

                leader.bStasis = true;
                yield return Frames(2);
                Assert.That(r.S.SingleCutSceneView, Is.True, "a locked cut scene can take the full screen");
                Assert.That(r.S.FollowSlotFor(1), Is.EqualTo(leader.PlayerIndex));
                leader.bStasis = false;
                focus.bInCutScene = false;

                var encounter = (DementorEncounter)w.FindActor("DementorEncounter0");
                encounter.Trigger(null, null);
                encounter.Trigger(null, null);
                for (int k = 0; k < 60 && Hp3Game.DementorPuzzleController(w) == null; k++) r.S.Runner.StepOnce();
                var ron = Hp3Game.DementorPuzzleController(w);
                Assert.That(ron?.Pawn, Is.TypeOf<Ron>());
                Assert.That(ron.PlayerIndex, Is.GreaterThan(0));
                Assert.That(r.S.FollowSlotFor(0), Is.EqualTo(ron.PlayerIndex));
                Assert.That(r.S.FollowSlotFor(ron.PlayerIndex), Is.EqualTo(-1));
                Assert.That(r.S.IsSpectating(0), Is.True);
                Assert.That(r.S.IsSpectating(ron.PlayerIndex), Is.False);
                encounter.Destroy();
                Assert.That(r.S.FollowSlotFor(0), Is.EqualTo(-1));

                var lead = r.Sim.Host.PlayerPawnOf(0);
                var partner = r.Sim.Host.PlayerPawnOf(1);
                var third = r.Sim.Host.PlayerPawnOf(2);
                var scene = w.AllActors<KWCutScene>().First(a => a.ScriptFileName == "0040ADV1JMPCLIMBTUT");
                var gate = w.Level.Spawn<CutSceneTrigger>();
                gate.Event = scene.Tag;
                gate.bInitiallyActive = gate.bTriggerOnceOnly = true;
                gate.SetCollisionSize(30f, 65f);
                gate.SetCollision(true, false, false);
                w.FarMoveActor(partner, lead.Location + new HP.Sim.Vector(400f, 0f, 0f), false, true);
                w.FarMoveActor(third, lead.Location + new HP.Sim.Vector(0f, 52f, 0f), false, true);
                w.FarMoveActor(gate, lead.Location, false, true);
                gate.BeginTouch(lead);
                r.S.Runner.StepOnce();
                Assert.That(r.S.WaitingForParty(0), Is.True);
                Assert.That(r.S.CoopTeleportTargetSlot(1), Is.EqualTo(0));
                yield return Frames(2);
                var partnerView = r.S.Locals.Players.Single(p => p.Slot == 1);
                Assert.That(r.Ui.TeleportPromptOf(partnerView)?.text, Does.StartWith("Teleport to Harry"));
                r.Input = (_, slot) => slot == 1 ? new PlayerInputFrame { Pressed = PlayerButtons.CoopTeleport } : PlayerInputFrame.Neutral;
                r.S.Runner.StepOnce();
                Assert.That(gate.bInitiallyActive, Is.False, "the teleport completes the party gate");
            }
            finally
            {
                Finish(r, "coop_focus");
            }
        }

        [UnityTest]
        public IEnumerator Hp3Polish_Express_LumosCabinetAndWall()
        {
            var hp3 = GameContentSource.FindHp3Root();
            if (hp3 == null) Assert.Ignore("HP3 install missing");
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "lumos_wall_fixed");
            Directory.CreateDirectory(dir);
            var r = new Run { Dir = dir };
            yield return Start(r, "HP3_Adv1Express");
            var w = r.W;
            try
            {
                for (int k = 0; k < 60 * 150 && !(k > 120 && KWCutScene.Playing(w) == null); k++) r.S.Runner.StepOnce();
                var hero = (HPHeroPawn)w.Level.PlayerHeroActor;
                var wall = (LumosSparklesTrigger)w.FindActor("LumosSparklesTrigger1");
                var cabinet = w.FindActor("HPDecoration0");
                var statue = (gargoyle)w.FindActor("gargoyle0");
                var cam = r.Sim.CameraOf(0);
                var pres = r.S.Presenter;
                void Look(HP.Sim.Vector from, HP.Sim.Vector target)
                {
                    w.FarMoveActor(cam, from, false, true);
                    cam.SetRotation((target - from).Rotation());
                    r.S.Runner.ResetInterpolation();
                }

                cabinet.Trigger(null, null);
                for (int k = 0; k < 180; k++) r.S.Runner.StepOnce();
                Look(statue.Location + new HP.Sim.Vector(15f, 230f, 45f), statue.Location + new HP.Sim.Vector(0f, 0f, 36f));
                yield return Frames(2);
                r.Shot("cabinet");
                var statueView = pres.VisualOf(statue.ActorId);
                Assert.That(statueView.activeInHierarchy, "the open cabinet shows the gargoyle");
                float drawnZ = UnrealSpace.ToUnreal(statueView.transform.position).Z;
                Assert.That(drawnZ, Is.EqualTo(statue.Location.Z).Within(0.1f), "the gargoyle keeps its authored shelf height");

                var mr = pres.VisualOf(wall.ActorId).GetComponentInChildren<MeshRenderer>();
                var center = UnrealSpace.ToUnreal(mr.bounds.center);
                var target = new HP.Sim.Vector(center.X, center.Y, center.Z);
                r.Note($"wall center {target}, size {F(mr.bounds.size)}, material {mr.sharedMaterial.name}, opacity {wall.Opacity}");
                w.FarMoveActor(hero, target + new HP.Sim.Vector(-150f, -130f, -87f), false, true);
                Look(target + new HP.Sim.Vector(-205f, -90f, 0f), target);
                yield return Frames(2);
                r.Shot("wall_before");
                Assert.That(mr.gameObject.activeInHierarchy && mr.enabled, "the unlit wall is drawn despite its pivot in solid BSP");
                Assert.That(pres.DrawnTransparency(wall.ActorId), Is.EqualTo(0f));
                Assert.That(wall.fxAreaSparkles, Is.Null);

                hero.EnsureWand().LumosTurnOn();
                for (int k = 0; k < 90; k++) r.S.Runner.StepOnce();
                Look(target + new HP.Sim.Vector(-205f, -90f, 0f), target);
                for (int k = 0; k < 50; k++)
                {
                    if (r.S.Ue2Emitters.DrawnByClass.TryGetValue("LumosSparklesEmitter", out int drawn) && drawn > 0) break;
                    yield return null;
                }
                r.Shot("wall_after");
                r.Note($"wall lit {wall.LumosType}, opacity {wall.Opacity}, FX {wall.fxAreaSparkles?.Location}, drawn {pres.DrawnTransparency(wall.ActorId)}");
                Assert.That(mr.gameObject.activeInHierarchy, "the lit wall remains visible while fading");
                Assert.That(pres.DrawnTransparency(wall.ActorId), Is.InRange(0.1f, 0.9f));
                Assert.That(wall.fxAreaSparkles, Is.Not.Null, "the static wall runs its area effects");
                Assert.That(r.S.Ue2Emitters.DrawnByClass.TryGetValue("LumosSparklesEmitter", out int particles) && particles > 0, "Lumos sparkles are rendered");
            }
            finally
            {
                Finish(r, "lumos_wall");
            }
        }

        /// <summary>The actor is in front of the player's camera (within ~45° of its view) and within <paramref name="dist"/>.</summary>
        static bool InView(World w, Actor a, float dist)
        {
            var hc = Hp3Game.GetHeroController(w);
            if (hc == null || a == null) return false;
            var from = hc.vCameraStart();
            var d = a.Location - from;
            if (d.Size() > dist) return false;
            var fwd = hc.rCameraRot().Vector();
            return HP.Sim.Vector.Dot(fwd, d.SafeNormal()) > 0.7f;
        }

        /// <summary>World rotation of every bone of <paramref name="an"/> after a re-pose with the given composition mode
        /// (-1: no bone turns).</summary>
        static Quaternion HeadWorld(UnrealAnimator an, int head, int mode, List<(string Bone, int P, int Y, int R, float A)> turns)
        {
            an.ClearBoneTurns();
            if (mode >= 0)
            {
                UnrealAnimator.BoneTurnMode = mode;
                foreach (var t in turns) an.SetBoneTurn(t.Bone, t.P, t.Y, t.R, t.A);
            }
            an.Apply();
            return an.Bones[head].rotation;
        }

        [UnityTest]
        [Timeout(5400000)]
        public IEnumerator Hp3Polish_Express_ByInputChecks()
        {
            var r = new Run { Dir = OutDir("express") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
            r.Input = (tick, slot) => slot == 0 && run.Next() is DeviceInput d ? Frame(d) : PlayerInputFrame.Neutral;
            var pres = r.S.Presenter;
            string beat = null;
            var hudSeen = new HashSet<string>();
            int k = 0;
            float t0 = Time.realtimeSinceStartup;
            // T20
            var wall = w.FindActor("LumosSparklesTrigger1");
            float bestWallTransparency = 0f, bestWallSimOpacity = 1f, nearestWall = float.MaxValue;
            int wallShots = 0, wallLogs = 0;
            // T24
            var crates = w.Actors.FirstOrDefault(a => a is KWPawn && a.Tag.ToString() == "FallBox1");
            bool cratesShot = false;
            // T29
            var lastHealth = new Dictionary<Pawn, int>();
            int hits = 0, hitsWithHud = 0, hitShots = 0, pendingHitTick = -1;
            // T25
            Actor card = null;
            int cardSeenTicks = 0, cardDrawnTicks = 0, cardShots = 0;
            string cardInfo = null;
            // head-look
            int headSamples = 0;
            var headResults = new List<string>();
            var modeScore = new int[4];
            // T19
            int maxGestures = 0;
            float maxGestureSpread = 0f;
            Time.captureFramerate = 0;
            while (!run.Done && k < 60 * 900)
            {
                r.S.Runner.StepOnce();
                k++;
                if (run.Beat != beat) { beat = run.Beat; r.Note("beat " + beat); }
                string h3 = Hp3HudRenderer.LastItems(0);
                if (!string.IsNullOrEmpty(h3)) hudSeen.Add(h3);
                for (string s; (s = run.TakeShot()) != null;) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot(s); }
                bool cut = KWCutScene.Playing(w) != null;
                var hero = w.Level.PlayerHeroActor;

                // T19: the leader's gestures
                if (Hp3Game.GetHeroController(w)?.Cursor is SpellCursor sc && sc.aCurrentTarget is CompanionSpellTrigger)
                {
                    var shown = sc.SpellGestures.Where(g => g != null && !g.bHidden).ToList();
                    if (shown.Count > maxGestures) maxGestures = shown.Count;
                    for (int a = 0; a < shown.Count; a++)
                        for (int b = a + 1; b < shown.Count; b++)
                            maxGestureSpread = Mathf.Max(maxGestureSpread, (shown[a].Location - shown[b].Location).Size());
                }

                // T20: the Lumos wall
                if (wall != null && hero != null && (wall.LumosType & 0x10) != 0)
                {
                    float dist = (wall.Location - hero.Location).Size2D();
                    float drawn = pres.DrawnTransparency(wall.ActorId);
                    nearestWall = Mathf.Min(nearestWall, dist);
                    if (drawn > bestWallTransparency) bestWallTransparency = drawn;
                    if (wall.Opacity < bestWallSimOpacity) bestWallSimOpacity = wall.Opacity;
                    if (k % 20 == 0 && wallLogs++ < 60)
                    {
                        var go = pres.VisualOf(wall.ActorId);
                        var mr = go != null ? go.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                        string mats = string.Join(",", mr.SelectMany(x => x.sharedMaterials).Where(m => m != null).Select(m => $"{m.name}/q{m.renderQueue}").Distinct().Take(4));
                        r.Note($"T20 wall dist {dist:0} sim opacity {wall.Opacity:0.000} drawn transparency {drawn:0.000} lumos type 0x{wall.LumosType:x} visual {(go != null ? go.name : "none")} renderers {mr.Length} enabled {mr.Count(x => x.enabled)} mats {mats}");
                    }
                    if (!cut && ((dist < 420f && wallShots == 0) || (dist < 220f && wallShots == 1)))
                    {
                        wallShots++;
                        r.S.Runner.ResetInterpolation(); yield return Frames(2);
                        r.Shot($"t20_lumos_wall_{dist:0}uu");
                        r.Note($"T20 shot: dist {dist:0}, sim opacity {wall.Opacity:0.000}, drawn alpha {1f - pres.DrawnTransparency(wall.ActorId):0.000}");
                        // The alpha seen on screen: the same frame with the wall's _Opacity forced to 1 and to 0 (test only),
                        // effective alpha = (drawn − behind) / (opaque − behind) over the wall's screen area.
                        var wr = pres.VisualOf(wall.ActorId)?.GetComponentInChildren<Renderer>();
                        if (wr != null)
                        {
                            var blk = new MaterialPropertyBlock();
                            wr.GetPropertyBlock(blk);
                            float actual = blk.GetFloat("_Opacity");
                            var shots = new List<Color32[]>();
                            foreach (float o in new[] { actual, 1f, 0f })
                            {
                                blk.SetFloat("_Opacity", o); wr.SetPropertyBlock(blk);
                                yield return Frames(1);
                                var png = r.S.CapturePng(r.Ui.UiTexture);
                                var tex = new Texture2D(2, 2); tex.LoadImage(png); shots.Add(tex.GetPixels32());
                                if (o == 1f) File.WriteAllBytes(Path.Combine(r.Dir, $"t20_wall_forced_opaque_t{r.S.Sim.Tick}.png"), png);
                                UnityEngine.Object.Destroy(tex);
                            }
                            blk.SetFloat("_Opacity", actual); wr.SetPropertyBlock(blk);
                            double num = 0, den = 0; int n = 0;
                            for (int i = 0; i < shots[0].Length; i++)
                            {
                                float lum(Color32 c) => c.r + c.g + c.b;
                                float d = lum(shots[1][i]) - lum(shots[2][i]);
                                if (Mathf.Abs(d) < 30f) continue;   // not the wall, or no contrast
                                num += lum(shots[0][i]) - lum(shots[2][i]); den += d; n++;
                            }
                            r.Note($"T20 on screen: material _Opacity {actual:0.000}; effective alpha over {n} wall pixels {(den != 0 ? num / den : -1):0.000}");
                        }
                    }
                }

                // T24: the fallen crates, once lying, the hero near and the camera on them
                if (!cratesShot && crates != null && !cut && crates.AnimSequence.ToString() == "Tumble" && !crates.IsAnimating() && InView(w, crates, 700f))
                {
                    cratesShot = true;
                    r.S.Runner.ResetInterpolation(); yield return Frames(2);
                    r.Shot("t24_fallen_crates");
                    var an = pres.AnimatorOf(crates.ActorId);
                    if (an != null && an.Bones != null)
                        foreach (var bt in an.Bones.Where(b => b != null).Take(12)) r.Note($"T24 bone {bt.name} at {F(bt.position)}");
                    var smr = pres.VisualOf(crates.ActorId)?.GetComponentInChildren<SkinnedMeshRenderer>();
                    if (smr != null && smr.sharedMesh != null)
                    {
                        var baked = new UnityEngine.Mesh();
                        smr.BakeMesh(baked, true);
                        var vs = baked.vertices;
                        var bw = smr.sharedMesh.boneWeights;
                        var boxes = new Dictionary<int, (Vector3 Min, Vector3 Max)>();
                        for (int i = 0; i < vs.Length; i++)
                        {
                            var l = UnrealSpace.ToUnreal(smr.transform.TransformPoint(vs[i]));
                            var p = new Vector3(l.X, l.Y, l.Z);
                            int bone = i < bw.Length ? bw[i].boneIndex0 : -1;
                            boxes[bone] = boxes.TryGetValue(bone, out var bx) ? (Vector3.Min(bx.Min, p), Vector3.Max(bx.Max, p)) : (p, p);
                        }
                        foreach (var kv in boxes)
                            r.Note($"T24 drawn vertices of bone {(kv.Key >= 0 && kv.Key < smr.bones.Length ? smr.bones[kv.Key].name : kv.Key.ToString())}: x {kv.Value.Min.x:0}..{kv.Value.Max.x:0} y {kv.Value.Min.y:0}..{kv.Value.Max.y:0} z {kv.Value.Min.z:0}..{kv.Value.Max.z:0}");
                        UnityEngine.Object.Destroy(baked);
                    }
                    foreach (var v in w.Actors.Where(a => a is BlockingVolume && (a.Location - crates.Location).Size() < 400f))
                        r.Note($"T24 volume {v.ObjectName} at {v.Location}");
                    r.Note($"T24 crates {crates.ObjectName} at {crates.Location} rot {crates.Rotation} anim {crates.AnimSequence} frame {crates.AnimFrame:0.00}");
                }

                // T29: hits on the player's hero
                foreach (var p in w.Actors.OfType<HPHeroPawn>())
                {
                    if (p.bDeleteMe) continue;
                    if (lastHealth.TryGetValue(p, out int hp0) && p.Health < hp0 && p == hero && pendingHitTick < 0) { hits++; pendingHitTick = k; }
                    lastHealth[p] = p.Health;
                }
                if (pendingHitTick >= 0 && k - pendingHitTick == 30)
                {
                    pendingHitTick = -1;
                    var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(w));
                    var item = hud?.HudItems.Count > 0 ? hud.HudItems[0] : null;
                    bool drawn = item != null && item.IsDrawn;
                    if (drawn) hitsWithHud++;
                    r.Note($"T29 hit {hits}: health HUD drawn 30 ticks later {drawn} ({item?.GetStateName()}), cut {cut}, hud '{Hp3HudRenderer.LastItems(0)}'");
                    if (hitShots < 2 && !cut) { hitShots++; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t29_hit_hud_" + hits); }
                }

                // T25: the wizard card
                if (card == null) card = w.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.GetType().Name.StartsWith("WC_"));
                if (card != null && !card.bDeleteMe)
                {
                    cardSeenTicks++;
                    var go = pres.VisualOf(card.ActorId);
                    var rs = go != null ? go.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                    bool drawn = rs.Length > 0 && rs.Any(x => x.enabled && x.gameObject.activeInHierarchy);
                    if (drawn) cardDrawnTicks++;
                    if (cardSeenTicks == 1 || cardSeenTicks % 120 == 0)
                    {
                        var b = rs.Length > 0 ? rs[0].bounds : default;
                        cardInfo = $"T25 card {card.GetType().Name} at {card.Location} hidden {card.bHidden} draw {card.DrawType} sm {card.StaticMesh} state {card.GetStateName()} visual {(go != null ? go.name : "none")} renderers {rs.Length} drawn {drawn} bounds {F(b.center)} size {b.size.magnitude / UnrealSpace.UnitScale:0} UU";
                        r.Note(cardInfo);
                    }
                    if (cardShots < 2 && (cardSeenTicks == 60 || (!cut && InView(w, card, 500f) && cardShots == 1) || (cardShots == 0 && cardSeenTicks > 60 && !cut && InView(w, card, 900f))))
                    {
                        cardShots++;
                        r.S.Runner.ResetInterpolation(); yield return Frames(2);
                        r.Shot($"t25_wizard_card_{cardShots}");
                    }
                }

                // Head-look: a speaker in a bump line with a neck turn, the player beside it
                if (headSamples < 4 && !cut && k % 5 == 0)
                {
                    foreach (var sp in w.Actors.OfType<KWPawn>())
                    {
                        if (sp.bDeleteMe || sp == hero || !(sp.Controller is KWAIController ai) || ai.GetStateName().ToString() != "DoingBumpLine") continue;
                        if (sp.BoneTurnBone0.IsNone || Math.Abs(sp.BoneTurn0.Pitch) + Math.Abs(sp.BoneTurn0.Yaw) + Math.Abs(sp.BoneTurn0.Roll) < 3000) continue;
                        var an = pres.AnimatorOf(sp.ActorId);
                        if (an?.Bones == null || an.Asset?.Data?.Skeletal == null) continue;
                        var sk = an.Asset.Data.Skeletal;
                        int head = Array.FindIndex(sk.RefSkeleton, b => string.Equals(b.Name, sp.HeadBone.ToString(), StringComparison.OrdinalIgnoreCase));
                        if (head < 0 || head >= an.Bones.Length) continue;
                        var turns = new List<(string, int, int, int, float)>();
                        if (!sp.BoneTurnBone0.IsNone) turns.Add((sp.BoneTurnBone0.Text, sp.BoneTurn0.Pitch, sp.BoneTurn0.Yaw, sp.BoneTurn0.Roll, sp.BoneTurnAlpha0));
                        if (!sp.BoneTurnBone1.IsNone) turns.Add((sp.BoneTurnBone1.Text, sp.BoneTurn1.Pitch, sp.BoneTurn1.Yaw, sp.BoneTurn1.Roll, sp.BoneTurnAlpha1));
                        int keep = UnrealAnimator.BoneTurnMode;
                        var q0 = HeadWorld(an, head, -1, turns);
                        var target = (sp.HeadLookMgr?.LookTarget ?? hero).Location;
                        var bodyFwd = UnrealSpace.DirToUnity(sp.Rotation.Vector().X, sp.Rotation.Vector().Y, 0f).normalized;
                        var toT = U(target) - an.Bones[head].position; toT.y = 0f;
                        float want = Vector3.SignedAngle(bodyFwd, toT.normalized, Vector3.up);
                        var line = new StringBuilder($"head-look {sp.ObjectName} ({ai.GetStateName()}) turns [{string.Join("; ", turns.Select(t => $"{t.Item1} {t.Item2}/{t.Item3}/{t.Item4} a{t.Item5:0.0}"))}] target angle from the body {want:0}°:");
                        for (int mode = 0; mode < 4; mode++)
                        {
                            var q1 = HeadWorld(an, head, mode, turns);
                            var dq = q1 * Quaternion.Inverse(q0);
                            dq.ToAngleAxis(out float ang, out Vector3 axis);
                            if (ang > 180f) { ang = 360f - ang; axis = -axis; }
                            float vert = Mathf.Abs(axis.y);
                            // yaw part of the change of the head's facing (any axis of the head bone, projected flat)
                            var la = FlatAxis(q0);
                            float yawChange = Vector3.SignedAngle(Flatten(q0 * la), Flatten(q1 * la), Vector3.up);
                            bool toward = Mathf.Abs(want) > 5f && Mathf.Sign(yawChange) == Mathf.Sign(want) && Mathf.Abs(yawChange) > 5f;
                            if (vert > 0.7f && toward) modeScore[mode]++;
                            line.Append($" mode {mode}: {ang:0}° about {axis.x:0.00},{axis.y:0.00},{axis.z:0.00} (vertical {vert:0.00}) yaw change {yawChange:0}°{(toward ? " toward" : "")};");
                        }
                        UnrealAnimator.BoneTurnMode = keep;
                        HeadWorld(an, head, keep, turns);
                        headSamples++;
                        headResults.Add(line.ToString());
                        r.Note(line.ToString());
                        if (headSamples <= 2) { yield return Frames(1); r.Shot($"headlook_{sp.ObjectName}"); }
                        break;
                    }
                }

                if (k % 8 == 0) yield return null;
                if (k % 600 == 0) r.Note($"run {beat} ({Time.realtimeSinceStartup - t0:0} s real)");
            }
            r.Log.AppendLine(run.Log.ToString());
            r.Note($"run done {run.Done} after {run.Ticks} ticks, failure {run.Failure}, travel {run.Travel}");
            const string from = "HP3_Adv1Express";
            for (int f = 0; f < 600 && r.S.TravelLog.Count == 0; f++) yield return null;
            r.Note($"travel log: {string.Join(", ", r.S.TravelLog)}; map {r.S.Options.Map}");
            bool travelled = r.S.TravelLog.Count > 0 && !string.Equals(r.S.Options.Map, from, StringComparison.OrdinalIgnoreCase);
            if (travelled)
            {
                r.Input = null;
                for (int f = 0; f < 120; f++) { r.S.Runner.StepOnce(); yield return null; }
                r.Shot("groundsdada");
            }
            r.Note($"T19: at most {maxGestures} gestures shown at the CompanionSpellTrigger, at most {maxGestureSpread:0} UU apart");
            r.Note($"T20: nearest {nearestWall:0} UU, lowest sim opacity {bestWallSimOpacity:0.000}, highest drawn transparency {bestWallTransparency:0.000} (drawn alpha {1f - bestWallTransparency:0.000})");
            r.Note($"T24: crates captured {cratesShot}");
            r.Note($"T29: hits on the player's hero {hits}, health HUD drawn 30 ticks after {hitsWithHud}");
            r.Note($"T25: card seen {cardSeenTicks} ticks, drawn {cardDrawnTicks}; {cardInfo}");
            r.Note($"head-look: samples {headSamples}, modes toward-and-vertical {string.Join(" ", modeScore.Select((s, i) => $"{i}:{s}"))} (in use {UnrealAnimator.BoneTurnMode})");
            int stepErrors = r.Sim?.StepErrors ?? 0;
            Finish(r, "express");
            Assert.That(run.Failure, Is.Null);
            Assert.That(run.Travel, Is.EqualTo("HP3_GroundsDADA").IgnoreCase);
            Assert.That(travelled, "the session loaded HP3_GroundsDADA");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
            Assert.That(maxGestures, Is.GreaterThanOrEqualTo(2), "T19 gestures");
            Assert.That(maxGestureSpread, Is.GreaterThan(20f), "T19 gestures apart");
            Assert.That(bestWallTransparency, Is.GreaterThan(0.3f), "T20 the Lumos wall drawn see-through");
            Assert.That(hits == 0 || hitsWithHud > 0, "T29 the health HUD after a hit");
            Assert.That(cardSeenTicks == 0 || cardDrawnTicks > 0, "T25 the wizard card drawn");
        }

        /// <summary>
        /// T21 ("Harry's wand casting animation can get stuck and carry over into a cut scene"): the Express walked by input
        /// to the 0115 Lumos beat (HP3_STOPAFTER=lumos) with the fire button held on top of the route's input whenever no
        /// cut scene plays (the route's own releases keep their casts: no extra fire for 20 ticks after one). Every other
        /// cut scene is entered with fire still held, the rest with fire released on the cut's first tick. One and three
        /// seconds into every cut scene the heroes' drawn cast channels (ActorPresenter.Ue2ChannelsNow), the drawn base
        /// sequence and the simulation's cast channels are logged; captures one second in.
        /// </summary>
        /// <summary>
        /// FB1126 T24 (hp3crates): the Express walked by input to the luggage after the rat scene; once FallBox1's 'Tumble'
        /// has ended and the crates are in view: capture, the drawn (skinned) vertex box of each crate logged, and each
        /// crate must lie on the floor (z −96) as the 64-UU-high BlockingVolume slab the level designer placed for them
        /// (top −32). Stops there. Captures/log: work\logs\unity\hp3_unity\hp3polish\t24_crates\.
        /// </summary>
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Hp3Crates_T24_FallenCratesOnScreen()
        {
            var r = new Run { Dir = OutDir("t24_crates") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
            r.Input = (tick, slot) => slot == 0 && run.Next() is DeviceInput d ? Frame(d) : PlayerInputFrame.Neutral;
            var pres = r.S.Presenter;
            var crates = w.Actors.FirstOrDefault(a => a is KWPawn && a.Tag.ToString() == "FallBox1");
            Assert.That(crates, Is.Not.Null, "FallBox1");
            int k = 0, shots = 0;
            bool cutShot = false;
            var drawnBoxes = new List<(string Bone, Vector3 Min, Vector3 Max)>();
            Time.captureFramerate = 0;
            while (!run.Done && k < 60 * 400 && shots < 2)
            {
                r.S.Runner.StepOnce();
                k++;
                if (k % 8 == 0) yield return null;
                bool cut = KWCutScene.Playing(w) != null;
                bool lying = crates.AnimSequence.ToString() == "Tumble" && !crates.IsAnimating();
                if (lying && !cutShot && cut) { cutShot = true; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("t24_crates_cut"); }
                if (!lying || cut || !InView(w, crates, 700f) || (shots == 1 && k % 120 != 0)) continue;
                shots++;
                r.S.Runner.ResetInterpolation(); yield return Frames(2);
                r.Shot("t24_fallen_crates_" + shots);
                var smr = pres.VisualOf(crates.ActorId)?.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.That(smr != null && smr.sharedMesh != null, "the crates' skinned renderer");
                var baked = new UnityEngine.Mesh();
                smr.BakeMesh(baked, true);
                var vs = baked.vertices;
                var bw = smr.sharedMesh.boneWeights;
                var boxes = new Dictionary<int, (Vector3 Min, Vector3 Max)>();
                for (int i = 0; i < vs.Length; i++)
                {
                    var l = UnrealSpace.ToUnreal(smr.transform.TransformPoint(vs[i]));
                    var p = new Vector3(l.X, l.Y, l.Z);
                    int bone = i < bw.Length ? bw[i].boneIndex0 : -1;
                    boxes[bone] = boxes.TryGetValue(bone, out var bx) ? (Vector3.Min(bx.Min, p), Vector3.Max(bx.Max, p)) : (p, p);
                }
                UnityEngine.Object.Destroy(baked);
                drawnBoxes.Clear();
                foreach (var kv in boxes)
                {
                    string name = kv.Key >= 0 && kv.Key < smr.bones.Length ? smr.bones[kv.Key].name : kv.Key.ToString();
                    drawnBoxes.Add((name, kv.Value.Min, kv.Value.Max));
                    r.Note($"T24 drawn vertices of bone {name}: x {kv.Value.Min.x:0}..{kv.Value.Max.x:0} y {kv.Value.Min.y:0}..{kv.Value.Max.y:0} z {kv.Value.Min.z:0}..{kv.Value.Max.z:0}");
                }
                r.Note($"T24 crates {crates.ObjectName} at {crates.Location} rot {crates.Rotation} anim {crates.AnimSequence} frame {crates.AnimFrame:0.000}");
            }
            r.Note($"T24 ticks {k}, shots {shots}");
            Finish(r, "t24_crates");
            Assert.That(shots, Is.GreaterThan(0), "the fallen crates were captured");
            foreach (var b in drawnBoxes.Where(b => b.Bone.StartsWith("Crate")))
            {
                Assert.That(b.Min.z, Is.InRange(-100f, -92f), $"{b.Bone} lies on the floor (z −96)");
                Assert.That(b.Max.z, Is.InRange(-36f, -28f), $"{b.Bone} is 64 UU high, as the collider slab (top −32)");
            }
        }

        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Hp3Polish_T21_FireHeldIntoCutScenes()
        {
            var r = new Run { Dir = OutDir("t21") };
            Environment.SetEnvironmentVariable("HP3_STOPAFTER", "lumos");
            try
            {
                yield return Start(r, "HP3_Adv1Express");
                if (r.S == null) yield break;
                var w = r.W;
                var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
                bool prevRunFire = false, cutNow = false;
                int releaseHold = 0, cuts = 0;
                r.Input = (tick, slot) =>
                {
                    if (slot != 0) return PlayerInputFrame.Neutral;
                    var d = run.Next() is DeviceInput di ? di : default;
                    bool runFire = (d.Buttons & DeviceButtons.Fire) != 0;
                    if (!runFire && prevRunFire) releaseHold = 20;
                    prevRunFire = runFire;
                    bool inject = cutNow ? cuts % 2 == 1 : releaseHold-- <= 0;
                    if (inject && !runFire) { d.Buttons |= DeviceButtons.Fire; }
                    return Frame(d);
                };
                var pres = r.S.Presenter;
                int k = 0, cutStart = -1, bad = 0, samples = 0;
                var badLog = new List<string>();
                while (!run.Done && k < 60 * 600)
                {
                    bool was = cutNow;
                    cutNow = KWCutScene.Playing(w) != null;
                    if (cutNow && !was) { cuts++; cutStart = k; r.Note($"cut {cuts} {KWCutScene.Playing(w)?.ScriptFileName} entered with fire {(cuts % 2 == 1 ? "held" : "released")}"); }
                    r.S.Runner.StepOnce();
                    k++;
                    for (string s; (s = run.TakeShot()) != null;) { }
                    if (cutNow && cutStart >= 0 && (k - cutStart == 60 || k - cutStart == 180))
                    {
                        foreach (var h in w.Actors.OfType<HPHeroPawn>().Where(h => !h.bDeleteMe))
                        {
                            pres.Ue2ChannelsNow.TryGetValue(h.ActorId, out var ch);
                            var an = pres.AnimatorOf(h.ActorId);
                            float maxA = 0f;
                            // FB1210 V1: the movement channel blending in/out (stage 4) is not a cast pose.
                            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(ch ?? "", @"(\d+):\S+ a=([0-9.]+)"))
                                if (int.Parse(m.Groups[1].Value) != HPRemake.Simulation.Hp3Simulation.MovementBlendStage
                                    && float.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float a)) maxA = Mathf.Max(maxA, a);
                            string seq = an != null ? an.SequenceName : "-";
                            string line = $"cut {cuts} +{k - cutStart}: {h.ObjectName} state {h.GetStateName()} sim anim {h.AnimSequence} cast ch {h.CastChSeq0}@{h.CastChAlpha0:0.00} {h.CastChSeq1}@{h.CastChAlpha1:0.00}; drawn base {seq}, drawn channels [{ch}]";
                            r.Note(line);
                            samples++;
                            bool castBase = seq != null && seq.IndexOf("cast", StringComparison.OrdinalIgnoreCase) >= 0;
                            // a cut that leaves the hero to his player (0020ADV1AloTutPart2: aim, then release) is not one
                            if (h.Controller is KWCutController && (maxA > 0.05f || castBase)) { bad++; if (badLog.Count < 20) badLog.Add(line); }
                        }
                        if (k - cutStart == 60 && cuts <= 8) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"t21_cut{cuts}_1s"); }
                    }
                    if (k % 8 == 0) yield return null;
                }
                r.Log.AppendLine(run.Log.ToString());
                r.Note($"T21: run done {run.Done} failure {run.Failure}; cut scenes {cuts}, hero samples {samples}, cast pose drawn in a cut scene {bad}");
                foreach (var b in badLog) r.Note("BAD " + b);
                Finish(r, "t21");
                Assert.That(cuts, Is.GreaterThanOrEqualTo(3), "cut scenes entered");
                Assert.That(bad, Is.EqualTo(0), "a cast pose drawn in a cut scene:\n" + string.Join("\n", badLog));
            }
            finally { Environment.SetEnvironmentVariable("HP3_STOPAFTER", null); }
        }

        /// <summary>The head bone's most horizontal local axis (its facing axis is not known here).</summary>
        static Vector3 FlatAxis(Quaternion q)
        {
            Vector3 best = Vector3.forward; float bestH = -1f;
            foreach (var ax in new[] { Vector3.forward, Vector3.right, Vector3.up })
            {
                var v = q * ax;
                float h = v.x * v.x + v.z * v.z;
                if (h > bestH) { bestH = h; best = ax; }
            }
            return best;
        }

        static Vector3 Flatten(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;
    }
}
