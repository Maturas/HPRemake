using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using HP.Sim;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using Debug = UnityEngine.Debug;

namespace HPRemake.Tests
{
    /// <summary>
    /// M2: the HPSimulation adapter (ISimulation over HP.Sim's SimHost) — input mapping, snapshot round trip through
    /// the adapter, player add/remove, plus measurements on Lev_Tut1 (sim cost per tick, snapshot and delta sizes),
    /// written to work\tour\m2\sim\measurements.txt. Level tests skip without the HP1 data.
    /// </summary>
    public sealed class HPSimulationTests
    {
        static string Hp1 => GameContentSource.FindHp1Root();

        static HPSimulation LoadTut1(bool gameClasses = true)
        {
            if (Hp1 == null) Assert.Ignore("HP1 data not present");
            return HPSimulation.Load(Hp1, "Lev_Tut1", gameClasses);
        }

        [Test]
        public void ForwardSlashGameFolderLoadsPlacedHarryAtMapPosition()
        {
            var root = Hp1;
            if (root == null) Assert.Ignore("HP1 data not present");
            var map = Unreal.Formats.Levels.LevelMap.Load(GameContentSource.Shared.GetPackage("Lev_Tut1"));
            var harry = map.Actors.Single(a => string.Equals(a.Name, "harry0", StringComparison.OrdinalIgnoreCase));
            Assert.That(harry.Properties.TryGetVector("Location", out var x, out var y, out var z), Is.True);
            var sim = HPSimulation.Load(Path.GetFullPath(root).Replace('\\', '/'), "Lev_Tut1");
            Assert.That(sim.AddPlayer(0), Is.True);
            Assert.That(sim.Host.PawnOf(0).Location, Is.EqualTo(new Vector(x, y, z)));
        }

        [Test]
        public void InputMapping_FrameToDeviceInput_IsFieldForField()
        {
            var f = new PlayerInputFrame
            {
                aForward = 1f, aStrafe = -0.5f, aTurn = 0.25f, aLookUp = -1f, aUp = 1f, MouseX = 12, MouseY = -3,
                Buttons = PlayerButtons.Run | PlayerButtons.Duck | PlayerButtons.Look | PlayerButtons.Fire | PlayerButtons.AltFire,
                Pressed = PlayerButtons.Jump | PlayerButtons.Fire,
            }.Quantized();
            var d = HPSimulation.ToDevice(f);
            Assert.That(d.aForward, Is.EqualTo(f.aForward));
            Assert.That(d.aStrafe, Is.EqualTo(f.aStrafe));
            Assert.That(d.aTurn, Is.EqualTo(f.aTurn));
            Assert.That(d.aLookUp, Is.EqualTo(f.aLookUp));
            Assert.That(d.aUp, Is.EqualTo(f.aUp));
            Assert.That(d.MouseX, Is.EqualTo(f.MouseX));
            Assert.That(d.MouseY, Is.EqualTo(f.MouseY));
            // Bit-identical button masks (PlayerButtons mirrors DeviceButtons).
            foreach (PlayerButtons b in Enum.GetValues(typeof(PlayerButtons)))
            {
                if (b == PlayerButtons.None) continue;
                Assert.That(Enum.GetName(typeof(DeviceButtons), (uint)b), Is.EqualTo(b.ToString()), $"bit of {b}");
            }
            Assert.That((uint)d.Buttons, Is.EqualTo((uint)f.Buttons));
            Assert.That((uint)d.Pressed, Is.EqualTo((uint)f.Pressed));

            // Through HP.Sim's UE1 input path: a held Up key / full stick = the original's raw aBaseY (trace run_stop).
            var ue1 = InputMapping.ToUE1(HPSimulation.ToDevice(new PlayerInputFrame { aForward = 1f }.Quantized()), SimHost.TickSeconds);
            Assert.That(ue1.aBaseY, Is.EqualTo(6000.00049f));
            var ue1b = InputMapping.ToUE1(d, SimHost.TickSeconds);
            Assert.That(ue1b.ExecJump, Is.True);
            Assert.That(ue1b.ExecFire, Is.True);
            Assert.That(ue1b.bRun, Is.EqualTo(1));
            Assert.That(ue1b.bDuck, Is.EqualTo(1));
            Assert.That(ue1b.aStrafe, Is.LessThan(0f));
        }

        [Test]
        public void ActorStateCodec_RoundTrip_AndSmallDelta()
        {
            var list = new List<SimActorState>();
            for (int i = 0; i < 200; i++)
                list.Add(new SimActorState
                {
                    Id = i + 1, PlayerSlot = i < 3 ? i : -1, ClassName = i < 3 ? "Harry" : "Decoration", X = i * 1.5f, Y = -i, Z = 0.25f * i,
                    Pitch = i, Yaw = -i * 100, Roll = 70000, ViewPitch = 3, ViewYaw = 65535, VelX = 1, VelY = 2, VelZ = 3,
                    CollisionRadius = 15, CollisionHeight = 42, Physics = 1, AnimSequence = i % 2 == 0 ? "run" : null, AnimFrame = 0.5f,
                    AnimRate = 0.75f, Hidden = i % 3 == 0, TeleportCount = (byte)i, Name = i == 0 ? "harry0" : null, Mesh = "HarryPotter.skharryMesh",
                    DrawType = 2, DrawScale = 1.25f, CameraId = i == 0 ? 999 : 0, IsViewCamera = i == 5,
                    Transparency = i == 0 ? 0.5f : 0f, WeaponMesh = i < 3 ? "HPBase.WandMesh" : null, WeaponTransparency = i == 0 ? 0.5f : 0f,
                    LightType = (byte)(i == 7 ? 7 : 0), LightEffect = (byte)(i == 7 ? 2 : 0), LightBrightness = (byte)(i == 7 ? 192 : 0),
                    LightHue = 26, LightSaturation = 152, LightRadius = 5,
                    ChannelOwnerId = i == 4 ? 1 : 0, ChannelRootBone = i == 4 ? "harry spine1" : null,
                    Skin = i == 8 ? "Test.Skin" : null, Skins = i == 9 ? new[] { null, "Test.Slot1", null, null, null, null, null, "Test.Slot7" } : null,
                    Unlit = i == 10,
                });
            var a = ActorStateCodec.Encode(77, list);
            var back = new List<SimActorState>();
            Assert.That(ActorStateCodec.Decode(a, back), Is.EqualTo(77));
            Assert.That(back.Count, Is.EqualTo(list.Count));
            for (int i = 0; i < list.Count; i++)
            {
                var x = list[i]; var y = back[i];
                Assert.That((y.Id, y.PlayerSlot, y.ClassName, y.X, y.Y, y.Z, y.Pitch, y.Yaw, y.Roll, y.ViewPitch, y.ViewYaw),
                            Is.EqualTo((x.Id, x.PlayerSlot, x.ClassName, x.X, x.Y, x.Z, x.Pitch, x.Yaw, x.Roll, x.ViewPitch, x.ViewYaw)));
                Assert.That((y.VelX, y.VelY, y.VelZ, y.CollisionRadius, y.CollisionHeight, y.Physics, y.AnimSequence, y.AnimFrame, y.AnimRate, y.Hidden, y.TeleportCount),
                            Is.EqualTo((x.VelX, x.VelY, x.VelZ, x.CollisionRadius, x.CollisionHeight, x.Physics, x.AnimSequence, x.AnimFrame, x.AnimRate, x.Hidden, x.TeleportCount)));
                Assert.That((y.Name, y.Mesh, y.DrawType, y.DrawScale, y.CameraId, y.IsViewCamera), Is.EqualTo((x.Name, x.Mesh, x.DrawType, x.DrawScale, x.CameraId, x.IsViewCamera)));
                Assert.That((y.Transparency, y.WeaponMesh, y.WeaponTransparency, y.LightType, y.LightEffect, y.LightBrightness, y.LightHue, y.LightSaturation, y.LightRadius),
                            Is.EqualTo((x.Transparency, x.WeaponMesh, x.WeaponTransparency, x.LightType, x.LightEffect, x.LightBrightness, x.LightHue, x.LightSaturation, x.LightRadius)));
                Assert.That((y.ChannelOwnerId, y.ChannelRootBone), Is.EqualTo((x.ChannelOwnerId, x.ChannelRootBone)), "anim channels (co-op U3)");
                Assert.That((y.Skin, y.Unlit), Is.EqualTo((x.Skin, x.Unlit)));
                Assert.That(y.Skins, Is.EqualTo(x.Skins));
            }
            // One actor moves: the XOR delta against the previous tick stays tiny.
            var moved = list[0]; moved.X += 3.3f; list[0] = moved;
            var b = ActorStateCodec.Encode(78, list);
            Assert.That(SnapshotDelta.Encode(a, b).Length, Is.LessThan(32));
            Assert.That(SnapshotDelta.Decode(a, SnapshotDelta.Encode(a, b)), Is.EqualTo(b));
        }

        [Test]
        public void PlacedMoverUsesTheRestoredPoseOnItsFirstFrame()
        {
            var root = new UnityEngine.GameObject("restore test");
            try
            {
                var level = root.AddComponent<LevelInstance>();
                var door = new UnityEngine.GameObject("door").AddComponent<HPRemake.Content.ActorView>();
                door.transform.SetParent(root.transform, false);
                door.ActorName = "Door";
                new UnityEngine.GameObject("Brush").transform.SetParent(door.transform, false);
                level.Actors.Add(door);
                var poses = new ClientPoseSource();
                var presenter = root.AddComponent<ActorPresenter>();
                presenter.Level = level;
                presenter.Poses = poses;
                poses.Current[1] = new SimActorState { Id = 1, PlayerSlot = -1, Name = "Door", DrawType = 4, X = 80 };
                presenter.Present();
                Assert.That(door.transform.localPosition, Is.EqualTo(UnrealSpace.ToUnity(80f, 0f, 0f)));

                presenter.ResetForRestore();
                Assert.That(door.gameObject.activeSelf, Is.False);
                poses.Current[1] = new SimActorState { Id = 1, PlayerSlot = -1, Name = "Door", DrawType = 4, X = 15 };
                presenter.Present();
                Assert.That(door.gameObject.activeSelf, Is.True);
                Assert.That(door.transform.localPosition, Is.EqualTo(UnrealSpace.ToUnity(15f, 0f, 0f)));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void ViewCameras_InterpolateAcrossTeleportCount_SnapOnCuts()
        {
            var a = new SimActorState { Id = 9, X = 0, Yaw = 0, TeleportCount = 1 };
            var b = new SimActorState { Id = 9, X = 10, Yaw = 1000, TeleportCount = 2 };
            Assert.That(SimPose.Lerp(a, b, 0.5f).X, Is.EqualTo(10f), "an ordinary actor snaps when TeleportCount changes");
            a.IsViewCamera = b.IsViewCamera = true;
            var m = SimPose.Lerp(a, b, 0.5f);
            Assert.That(m.X, Is.EqualTo(5f), "a camera (SetLocation every tick) is interpolated");
            Assert.That(m.Yaw, Is.EqualTo(500));
            b.X = SimPose.CameraCutDistance + 1f;
            Assert.That(SimPose.Lerp(a, b, 0.5f).X, Is.EqualTo(b.X), "a camera cut snaps");
        }

        [Test]
        public void PlayersAddAndRemoveBySlot_MaxThree()
        {
            var sim = LoadTut1();
            Assert.That(sim.MaxPlayers, Is.EqualTo(3));
            Assert.That(sim.HasPlayer(0), Is.False);
            Assert.That(sim.AddPlayer(0), Is.True);
            Assert.That(sim.AddPlayer(0), Is.False, "slot taken");
            Assert.That(sim.AddPlayer(1), Is.True);
            Assert.That(sim.AddPlayer(2), Is.True);
            Assert.That(sim.AddPlayer(3), Is.False, "max 3 players");
            Assert.That(sim.AddPlayer(-1), Is.False);

            var states = new List<SimActorState>();
            sim.ReadActors(states);
            var players = states.Where(s => s.PlayerSlot >= 0).OrderBy(s => s.PlayerSlot).ToList();
            Assert.That(players.Select(p => p.PlayerSlot), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(players[0].Name, Is.EqualTo("harry0"), "slot 0 possesses the level's Harry");
            Assert.That(players.Select(p => p.ClassName.ToLowerInvariant()).Distinct().Count(), Is.EqualTo(sim.HasGameClasses ? 1 : 2),
                "co-op players are the game's player class (Harry when HP.Game.HP1 provides it)");
            Assert.That(players.Select(p => p.Id).Distinct().Count(), Is.EqualTo(3));
            Assert.That(states.Select(s => s.Id).Distinct().Count(), Is.EqualTo(states.Count), "stable unique ids");
            Assert.That(sim.Events.Count(e => e.Type == "PlayerJoined"), Is.GreaterThanOrEqualTo(1));

            if (sim.HasGameClasses)
            {
                // Co-op deviation: one BaseCam per player (player 1 keeps the level's PotCam0).
                Assert.That(players.All(p => p.CameraId != 0), Is.True, "every player has a camera actor");
                Assert.That(players.Select(p => p.CameraId).Distinct().Count(), Is.EqualTo(3), "one camera per player");
                Assert.That(states.Single(s => s.Id == players[0].CameraId).Name, Is.EqualTo("PotCam0"));
                Assert.That(states.Where(s => s.IsViewCamera).Select(s => s.Id), Is.EquivalentTo(players.Select(p => p.CameraId)));
            }
            for (int t = 0; t < 10; t++) sim.Step(sim.Tick, new PlayerInputFrame[3]);
            int id1 = players[1].Id, cam1 = players[1].CameraId;
            sim.RemovePlayer(1);
            Assert.That(sim.HasPlayer(1), Is.False);
            for (int t = 0; t < 2; t++) sim.Step(sim.Tick, new PlayerInputFrame[3]);
            states.Clear();
            sim.ReadActors(states);
            Assert.That(states.Any(s => s.Id == id1), Is.False, "co-op pawn destroyed on leave");
            if (cam1 != 0) Assert.That(states.Any(s => s.Id == cam1), Is.False, "its camera leaves with it");
            Assert.That(states.Count(s => s.PlayerSlot >= 0), Is.EqualTo(2));
            Assert.That(sim.AddPlayer(1), Is.True, "slot reusable");
            states.Clear();
            sim.ReadActors(states);
            Assert.That(states.Single(s => s.PlayerSlot == 1).Id, Is.Not.EqualTo(id1), "ids are never reused");
            sim.RemovePlayer(0);
            Assert.That(sim.HasPlayer(0), Is.False);
            states.Clear();
            sim.ReadActors(states);
            Assert.That(states.Any(s => s.Name == "harry0"), Is.True, "the level's own pawn stays, unpossessed");
        }

        static PlayerInputFrame[] Script(int t)
        {
            // P1 runs forward, turns a little, jumps at 40 and 100; P2 strafes; P3 runs backward.
            var a = new PlayerInputFrame { aForward = 1f, aTurn = t > 60 ? 0.3f : 0f, Pressed = t == 40 || t == 100 ? PlayerButtons.Jump : 0, Buttons = (t >= 40 && t < 44) ? PlayerButtons.Jump : 0 };
            var b = new PlayerInputFrame { aStrafe = 1f, MouseX = (t % 7) - 3 };
            var c = new PlayerInputFrame { aForward = -1f };
            return new[] { a.Quantized(), b.Quantized(), c.Quantized() };
        }

        [Test]
        public void SnapshotRoundTrip_ThroughTheAdapter_IsBitwise()
        {
            var a = LoadTut1();
            a.AddPlayer(0); a.AddPlayer(1); a.AddPlayer(2);
            for (int t = 0; t < 90; t++) a.Step(t, Script(t));
            var mid = a.Snapshot();
            Assert.That(mid.Length, Is.GreaterThan(0));

            var b = LoadTut1();
            b.Restore(mid);
            Assert.That(b.Tick, Is.EqualTo(a.Tick));
            Assert.That(b.Snapshot(), Is.EqualTo(mid), "snapshot → restore → snapshot is identity");
            for (int i = 0; i < 3; i++) Assert.That(b.HasPlayer(i), Is.True, $"slot {i} survives the snapshot");

            for (int t = 90; t < 180; t++) { a.Step(t, Script(t)); b.Step(t, Script(t)); }
            Assert.That(b.Snapshot(), Is.EqualTo(a.Snapshot()), "restore + step == step without the round trip");
            var sa = new List<SimActorState>();
            var sb = new List<SimActorState>();
            a.ReadActors(sa);
            b.ReadActors(sb);
            Assert.That(sb.Count, Is.EqualTo(sa.Count));
            for (int i = 0; i < sa.Count; i++)
            {
                Assert.That(sb[i].Id, Is.EqualTo(sa[i].Id));
                Assert.That(sb[i].X, Is.EqualTo(sa[i].X));
                Assert.That(sb[i].Y, Is.EqualTo(sa[i].Y));
                Assert.That(sb[i].Z, Is.EqualTo(sa[i].Z));
                Assert.That(sb[i].Yaw, Is.EqualTo(sa[i].Yaw));
                Assert.That(sb[i].AnimSequence, Is.EqualTo(sa[i].AnimSequence));
                Assert.That(sb[i].AnimFrame, Is.EqualTo(sa[i].AnimFrame));
            }
        }

        /// <summary>
        /// gameClasses true: Harry is the HP.Game.HP1 port (HarryPotter.Harry) — passes once its movement is hand-ported.
        /// false: Harry is HP.Sim's Engine.PlayerPawn (PlayerWalking ported in HP.Sim) — checks the adapter pipeline.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void HarryRunsForwardAndJumps_OnTut1(bool gameClasses)
        {
            var sim = LoadTut1(gameClasses);
            sim.AddPlayer(0);
            // M3: with the ported intro cut scene Harry is captured until the hand-over (frame 3461 in the original; the
            // golden traces start their input at 3540): run the intro with neutral input first.
            int t0 = 0;
            if (gameClasses) while (t0 < 3540) sim.Step(t0++, new PlayerInputFrame[3]);
            Debug.Log($"[HPSim] after the intro (tick {t0}): state {sim.PawnState(0)}");
            var s = new List<SimActorState>();
            sim.ReadActors(s);
            var start = s.Single(x => x.PlayerSlot == 0);
            float maxZ = start.Z;
            bool fell = false;
            for (int t = t0; t < t0 + 60; t++) sim.Step(t, new[] { new PlayerInputFrame { aForward = 1f }, default, default });
            s.Clear(); sim.ReadActors(s);
            var run = s.Single(x => x.PlayerSlot == 0);
            double yaw = start.Yaw * Math.PI * 2 / 65536;
            float along = (float)((run.X - start.X) * Math.Cos(yaw) + (run.Y - start.Y) * Math.Sin(yaw));
            Debug.Log($"[HPSim] {(gameClasses ? sim.PlayerClass.FullName : "Engine.PlayerPawn")}: Harry after 1 s forward: ({run.X:0.0},{run.Y:0.0},{run.Z:0.0}) moved {along:0.0} UU along his facing, speed {Math.Sqrt(run.VelX * run.VelX + run.VelY * run.VelY):0.0}, phys {run.Physics}, anim {run.AnimSequence} {run.AnimFrame:0.00}");
            Assert.That(along, Is.GreaterThan(100f), "Harry moves forward under held input");
            Assert.That(run.Physics, Is.EqualTo(1), "still walking");
            for (int t = t0 + 60; t < t0 + 120; t++)
            {
                var f = new PlayerInputFrame { aForward = 1f };
                if (t == t0 + 60) { f.Pressed = PlayerButtons.Jump; f.Buttons = PlayerButtons.Jump; }
                sim.Step(t, new[] { f, default, default });
                s.Clear(); sim.ReadActors(s);
                var h = s.Single(x => x.PlayerSlot == 0);
                if (h.Physics == 2) fell = true;
                maxZ = Math.Max(maxZ, h.Z);
            }
            Debug.Log($"[HPSim] jump: apex {maxZ - run.Z:0.0} UU above the take-off");
            Assert.That(fell, Is.True, "jump → PHYS_Falling");
            Assert.That(maxZ - run.Z, Is.GreaterThan(20f), "jump rises");
        }

        /// <summary>Not a pass/fail test: measures the sim on Lev_Tut1 and writes the numbers for the M2 report.</summary>
        [Test, Timeout(600000)]
        public void Measure_CostPerTick_SnapshotAndDeltaSizes_Tut1()
        {
            var sw = Stopwatch.StartNew();
            var sim = LoadTut1();
            double loadMs = sw.Elapsed.TotalMilliseconds;
            var report = new StringBuilder();
            report.AppendLine($"HPSimulation Lev_Tut1 (Unity {UnityEngine.Application.unityVersion}, editor Mono, {DateTime.Now:yyyy-MM-dd HH:mm})");
            report.AppendLine($"load+BeginPlay {loadMs:0} ms (first load includes ClassRegistry); actors in world {sim.World.Actors.Count}; game classes: {(sim.HasGameClasses ? sim.PlayerClass.FullName : "none (Engine.PlayerPawn stands in for Harry)")}");
            var states = new List<SimActorState>();
            foreach (var (players, gameClasses) in new[] { (1, true), (3, true), (3, false) })
            {
                var s = LoadTut1(gameClasses);
                for (int i = 0; i < players; i++) s.AddPlayer(i);
                for (int t = 0; t < 30; t++) s.Step(t, Script(t)); // warm-up (JIT)
                s.ResetStats();
                // Full world snapshots are timed on every 60th tick only (they are slow); network snapshots
                // (ActorStateCodec, what the host broadcasts) every tick.
                byte[] prevWorld = null, prevNet = null;
                long worldDelta = 0, netDelta = 0; int worldN = 0, netN = 0, netMax = 0, worldMax = 0;
                double readMs = 0, snapMs = 0, restoreMs = 0, encMs = 0;
                const int N = 600;
                var rsw = new Stopwatch();
                var probe = LoadTut1(gameClasses);
                for (int t = 30; t < 30 + N; t++)
                {
                    s.Step(t, Script(t % 150));
                    rsw.Restart(); states.Clear(); s.ReadActors(states); readMs += rsw.Elapsed.TotalMilliseconds;
                    rsw.Restart(); var net = ActorStateCodec.Encode(s.Tick, states); encMs += rsw.Elapsed.TotalMilliseconds;
                    if (prevNet != null) { int d = SnapshotDelta.Encode(prevNet, net).Length; netDelta += d; netN++; netMax = Math.Max(netMax, d); }
                    prevNet = net;
                    if (t % 60 == 0 || t == 31)
                    {
                        rsw.Restart(); var cur = s.Snapshot(); snapMs += rsw.Elapsed.TotalMilliseconds;
                        rsw.Restart(); probe.Restore(cur); restoreMs += rsw.Elapsed.TotalMilliseconds;
                        if (prevWorld != null && t == 31) { int d = SnapshotDelta.Encode(prevWorld, cur).Length; worldDelta += d; worldN++; worldMax = Math.Max(worldMax, d); }
                        prevWorld = cur;
                    }
                    else if (t == 30) prevWorld = s.Snapshot();
                }
                int samples = N / 60 + 1;
                if (!gameClasses) report.AppendLine("Engine classes only (Harry = Engine.PlayerPawn, players really run/jump):");
                report.AppendLine($"{players} player(s), {N} ticks: Step avg {s.AverageStepMs:0.000} ms, max {s.MaxStepMs:0.000} ms; ReadActors avg {readMs / N:0.000} ms ({s.LastReadCount} non-static actors reported, {s.LastStaticSkipped} static skipped)");
                report.AppendLine($"   full world Snapshot() {prevWorld.Length} B, avg {snapMs / samples:0.0} ms, Restore avg {restoreMs / samples:0.0} ms; one-tick world delta {worldMax} B");
                report.AppendLine($"   network snapshot (ActorStateCodec) {prevNet.Length} B, encode avg {encMs / N:0.000} ms; per-tick delta avg {netDelta / (double)Math.Max(1, netN):0} B, max {netMax} B → {netDelta / (double)Math.Max(1, netN) * 60 / 1024:0.00} KiB/s per client at 60 Hz (+ transport headers)");
            }
            Debug.Log("[HPSim] " + report);
            string dir = HPRemake.Tour.TourRunner.DefaultOutDir(Path.Combine("m2", "sim"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "measurements_editmode.txt"), report.ToString());
        }
    }
}
