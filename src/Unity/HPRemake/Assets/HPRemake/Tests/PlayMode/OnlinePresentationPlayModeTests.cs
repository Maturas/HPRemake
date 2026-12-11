using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim.Engine;
using SimVector = HP.Sim.Vector;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Unreal.Formats.Core;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M3 unity2 item 1: an online client gets the host's presentation — sounds and music, HUD canvases (with the co-op
    /// cut-scene follow view), ambient sources, particles, shadows — and follows level changes. In-process loopback (two
    /// NGO managers on 127.0.0.1). The level-change test runs without level data: in one process host and client share
    /// the content cache, which a level change rebuilds (the two-window player test covers the real Lev_Tut1 → Lev_Tut1b).
    /// </summary>
    public sealed class OnlinePresentationPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
        }

        Gamepad Pad(string name)
        {
            var p = InputSystem.AddDevice<Gamepad>(name);
            _devices.Add(p);
            return p;
        }

        GameSession Session(NetRole role, ushort port, bool level, Gamepad pad)
        {
            var s = GameSession.Create(new SessionOptions
            {
                Role = role, Port = port, Address = "127.0.0.1", Map = "Lev_Tut1", LoadLevel = level, AutoJoinKeyboard = false, JoinGamepads = new[] { pad },
            });
            _cleanup.Add(s);
            return s;
        }

        static bool TryPose(IPoseSource src, int slot, out SimActorState state)
        {
            var ids = new List<int>();
            src.CollectIds(ids);
            foreach (var id in ids)
                if (src.TryGetPose(id, out state) && state.PlayerSlot == slot) return true;
            state = default;
            return false;
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator ClientAndHostAimAtTheSameTargetWithinParticleBudget()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings().Set(x => x.Hp1Pc.ModernControls = true);
            var background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            try
            {
                ushort port = RandomPort();
                var hostPad = Pad("aimHost");
                var guestPad = Pad("aimGuest");
                var host = Session(NetRole.Host, port, true, hostPad);
                var client = Session(NetRole.Client, port, true, guestPad);
                host.AutoSaves = false;
                yield return Until(() => client.Locals.Players[0].Slot == 1 && host.HPSim.Host.PawnOf(1) != null, 30f);
                var world = host.HPSim.World;
                HP.Game.HP1.StoryEngine.StopCutScenes(world);
                foreach (var scene in world.AllActors<CutScene>()) scene.bCanPlay = false;
                foreach (var trigger in world.AllActors<Triggers>()) trigger.SetCollision(false, false, false);
                var lead = (Harry)host.HPSim.Host.PawnOf(0);
                var guest = (Harry)host.HPSim.Host.PawnOf(1);
                if (!lead.IsInState("PlayerWalking")) lead.CutRelease();
                world.CoopSync();
                yield return Frames(15);
                Assert.That(ModernControlsPlayModeTests.FindTarget(world, lead, out var target, out var spot, out int yaw));
                var center = target.GetWorldCollisionBox(true).Center;
                var right = new HP.Sim.Rotator(0, yaw + 16384, 0).Vector();
                var guestSpot = spot + right * 50f;
                if (!target.FastTrace(center, guestSpot) || target.FastTrace(guestSpot - new SimVector(0f, 0f, 100f), guestSpot))
                    guestSpot = spot - right * 50f;

                void Place(Harry pawn, SimVector p)
                {
                    world.FarMoveActor(pawn, p, false, true);
                    var r = (center - pawn.ModernPivot()).Rotation();
                    pawn.Rotation = pawn.ViewRotation = pawn.DesiredRotation = r;
                    pawn.Velocity = SimVector.Zero;
                }
                Place(lead, spot);
                Place(guest, guestSpot);
                host.Runner.ResetInterpolation();

                IEnumerator Measure(string label, bool first, bool second)
                {
                    int limit = host.Sim.Tick + 150;
                    int frames = 0;
                    int events = host.EventMessagesSent;
                    host.Cost.Reset();
                    float t0 = Time.realtimeSinceStartup;
                    while (host.Sim.Tick < limit && Time.realtimeSinceStartup - t0 < 30f)
                    {
                        InputSystem.QueueStateEvent(hostPad, new GamepadState { rightTrigger = first ? 1f : 0f });
                        InputSystem.QueueStateEvent(guestPad, new GamepadState { rightTrigger = second ? 1f : 0f });
                        frames++;
                        yield return null;
                    }
                    Debug.Log($"[DualAim] {label} {frames / (Time.realtimeSinceStartup - t0):0.0} fps | {host.Cost} | " +
                        $"events {host.EventMessagesSent - events}, particles {host.Particles.LiveParticles}/{client.Particles.LiveParticles}, " +
                        $"target {target.ObjectName}, lead {lead.rectarget?.Victim?.ObjectName}, guest {guest.rectarget?.Victim?.ObjectName}");
                }
                yield return Measure("idle", false, false);
                Place(lead, spot);
                yield return Measure("host", true, false);
                Place(guest, guestSpot);
                yield return Measure("both", true, true);
                Assert.That(lead.rectarget?.Victim, Is.SameAs(target), $"lead at {lead.Location}");
                Assert.That(guest.rectarget?.Victim, Is.SameAs(target), $"guest at {guest.Location}");
                foreach (var pawn in new[] { lead, guest })
                {
                    Assert.That(pawn.rectarget.Winfx, Is.Not.Null, "each caster has a glyph");
                    var rate = pawn.rectarget.Winfx.ParticlesPerSec;
                    Assert.That(rate.Base + Mathf.Max(rate.Rand, 0f), Is.LessThanOrEqualTo(240.01f));
                }
            }
            finally { InputSystem.settings.backgroundBehavior = background; }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator Hp2LateJoinAndCheckpointKeepActiveStreams()
        {
            var data = GameContentSource.SharedHp2;
            if (data == null) { Assert.Ignore("HP2 data not present"); yield break; }
            const string song = "sm_bur_playfulFail_01.ogg";
            if (!System.IO.File.Exists(System.IO.Path.Combine(data.Game.Root, "Music", song)))
            {
                Assert.Ignore($"HP2 music file {song} not present");
                yield break;
            }
            TempSettings();
            ushort port = RandomPort();
            GameSession Create(NetRole role)
            {
                var session = GameSession.Create(new SessionOptions
                {
                    Role = role, Port = port, Address = "127.0.0.1", Map = "Adv3DungeonQuest",
                    Game = GameId.HP2, CaptureMode = true, AutoJoinKeyboard = false, JoinGamepads = new[] { Pad(role.ToString()) },
                });
                _cleanup.Add(session);
                return session;
            }
            var host = Create(NetRole.Host);
            host.AutoSaves = false;
            Assert.That(host.Hp2Sim, Is.Not.Null, host.Message);
            yield return Until(() => host.Sim.Tick > 120 && !host.Hp2Sim.InCutScene(0), 30f);
            var world = host.Hp2Sim.World;
            host.Saves = new SaveStore(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hpremake_hp2_music_{System.Guid.NewGuid():N}"));
            const int slot = 0;
            int handle = 0;
            try
            {
                Assert.That(host.SaveTo(slot, "before stream"), host.Message);
                // Emit inside a simulation tick so the usual presenter and net event paths see it.
                world.TickTimer = (_, _) =>
                {
                    world.TickTimer = null;
                    if (handle == 0) handle = host.Hp2Sim.Host.PawnOf(0).PlayMusic(song, 0f);
                };
                yield return Until(() => host.Hp2Music.Playing.Contains(song), 15f);
                Assert.That(host.Hp2Music.Playing, Does.Contain(song));

                var guest = Create(NetRole.Client);
                yield return Until(() => guest.Hp2Music.Playing.Contains(song), 30f);
                Assert.That(guest.Hp2Music.Playing.Count(t => t == song), Is.EqualTo(1));

                int epoch = host.NetEpoch;
                host.SelectedSlot = slot;
                host.LoadSelectedSlot();
                Assert.That(host.NetEpoch, Is.Not.EqualTo(epoch), host.Message);
                Assert.That(world.Level.KwMusicHandles, Is.GreaterThanOrEqualTo(handle));
                yield return Until(() => guest.ClientEpoch == host.NetEpoch && guest.Hp2Music.Playing.Contains(song), 30f);
                Assert.That(guest.Hp2Music.Playing.Count(t => t == song), Is.EqualTo(1));

                world.TickTimer = (_, _) =>
                {
                    world.TickTimer = null;
                    if (handle > 0) { host.Hp2Sim.Host.PawnOf(0).StopMusic(handle, 0f); handle = 0; }
                };
                yield return Until(() => !guest.Hp2Music.Playing.Contains(song), 15f);
                Assert.That(guest.Hp2Music.Playing, Does.Not.Contain(song));
            }
            finally
            {
                world.TickTimer = null;
                host.Saves.Delete(slot);
                if (System.IO.Directory.Exists(host.Saves.Directory)) System.IO.Directory.Delete(host.Saves.Directory);
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator Hp3LateJoinAndCheckpointKeepOverlappingStreams()
        {
            var data = GameContentSource.SharedHp3;
            if (data == null) Assert.Ignore("HP3 data not present");
            const string song = "hud_music.ogg";
            const string stab = "CUE5_hogwarts_intro.ogg";
            foreach (var name in new[] { song, stab })
                if (!System.IO.File.Exists(System.IO.Path.Combine(data.Game.Root, "Music", name)))
                    Assert.Ignore($"HP3 music file {name} not present");
            TempSettings();
            ushort port = RandomPort();
            GameSession Create(NetRole role)
            {
                var session = GameSession.Create(new SessionOptions
                {
                    Role = role, Port = port, Address = "127.0.0.1", Map = "HP3_Ch3Glacius",
                    Game = GameId.HP3, CaptureMode = true, AutoJoinKeyboard = false, JoinGamepads = new[] { Pad(role.ToString()) },
                });
                _cleanup.Add(session);
                return session;
            }

            var host = Create(NetRole.Host);
            Assert.That(host.Hp3Sim, Is.Not.Null, host.Message);
            host.Runner.AutoRun = false;
            host.Saves = new SaveStore(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hpremake_hp3_music_{System.Guid.NewGuid():N}"));
            Assert.That(host.SaveTo(0, "before streams"), Is.True, host.Message);
            var world = host.Hp3Sim.World;
            world.TickTimer = (_, _) =>
            {
                if (world.TickTimer == null) return;
                world.TickTimer = null;
                HP.Game.HP3.kwGame.Hp3Game.MusicEvent(world, song, 0f, true);
                HP.Game.HP3.kwGame.Hp3Game.MusicEvent(world, stab, 0f, false, stab: true);
            };
            host.Runner.StepOnce();
            bool HasBoth(GameSession session)
            {
                var active = session.Hp2Music.Playing;
                return active.Count(t => t == song) == 1 && active.Count(t => t == stab) == 1;
            }
            yield return Until(() => HasBoth(host), 15f);
            Assert.That(HasBoth(host), Is.True);

            IEnumerator TickUntil(System.Func<bool> condition)
            {
                float deadline = Time.realtimeSinceStartup + 20f;
                while (!condition() && Time.realtimeSinceStartup < deadline)
                {
                    host.Runner.StepOnce();
                    yield return null;
                }
            }

            var guest = Create(NetRole.Client);
            yield return TickUntil(() => HasBoth(guest));
            Assert.That(HasBoth(guest), Is.True, "a late guest should hear the looping song and the overlapping cue once each");
            int handle = world.Level.KwMusicHandles;
            int epoch = host.NetEpoch;
            Assert.That(host.LoadFrom(0), Is.True, host.Message);
            Assert.That(host.NetEpoch, Is.Not.EqualTo(epoch));
            Assert.That(world.Level.KwMusicHandles, Is.GreaterThanOrEqualTo(handle));
            yield return TickUntil(() => guest.ClientEpoch == host.NetEpoch && HasBoth(guest));
            Assert.That(guest.ClientEpoch, Is.EqualTo(host.NetEpoch));
            Assert.That(HasBoth(guest), Is.True, "both active streams should resume after the host reloads");
        }

        /// <summary>
        /// LanJoin (b) found the client's Harry never moving on the host (2026-11-13): in-process host + client on the HP
        /// simulation, the host's cut scenes skipped, the client's pad held forward → the client's pawn walks on the host.
        /// </summary>
        // Failed on 6a52b6b: the joiner's own camera (HPSimulation.GiveOwnCamera) sent player 1 out of the running intro
        // (BaseCam.StartState → playerwalking), so the cut scene never ended and the joiner stayed hidden. Fixed in the sim
        // (BaseCam.StartState: a co-op Harry's camera binds to its owner); sim repro CoopRulesTests.LateJoinerWalksAfterTheHostSkipsTheCutScene.
        [UnityTest, Timeout(600000)]
        public IEnumerator Client_PadMovesItsHarryOnTheHost()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var bg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            try
            {
                ushort port = RandomPort();
                var host = GameSession.Create(new SessionOptions
                {
                    Role = NetRole.Host, Port = port, Address = "127.0.0.1", Map = "Lev_Tut3", LoadLevel = true, AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("mvHostPad") },
                });
                _cleanup.Add(host);
                // Late join (LanJoin b): the host plays alone for a while first.
                yield return Until(() => host.Sim != null && host.Sim.Tick > 600, 60f);
                // Two players on the client (LanJoin b: 3 players in all).
                var cpad = Pad("mvClientPad");
                var cpad2 = Pad("mvClientPad2");
                var client = GameSession.Create(new SessionOptions
                {
                    Role = NetRole.Client, Port = port, Address = "127.0.0.1", Map = "Lev_Tut3", LoadLevel = true, AutoJoinKeyboard = false, JoinGamepads = new[] { cpad, cpad2 },
                });
                _cleanup.Add(client);
                yield return Until(() => client.Locals.Players.Count > 1 && client.Locals.Players[0].Slot == 1 && client.Locals.Players[1].Slot == 2 && client.Remote != null && client.Remote.Tick > 0, 120f);
                Assert.That(client.Locals.Players[0].Slot, Is.EqualTo(1), client.Message);
                Assert.That(client.Locals.Players[1].Slot, Is.EqualTo(2), client.Message);
                for (int r = 0; r < 600 && host.HPSim.InCutScene(0); r++) { host.HPSim.SkipCutSceneLines(); yield return null; }
                yield return Until(() => !host.HPSim.InCutScene(0), 60f);
                yield return Frames(30);
                Assert.That(TryPose(host.Poses, 1, out var a), "the client's first Harry on the host");
                Assert.That(TryPose(host.Poses, 2, out var a2), "the client's second Harry on the host");
                float end = Time.realtimeSinceStartup + 3f;
                while (Time.realtimeSinceStartup < end)
                {
                    InputSystem.QueueStateEvent(cpad, new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(0, 1) });
                    InputSystem.QueueStateEvent(cpad2, new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(0, 1) });
                    yield return null;
                }
                Assert.That(TryPose(host.Poses, 1, out var b));
                Assert.That(TryPose(host.Poses, 2, out var b2));
                float d = Mathf.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                float d2 = Mathf.Sqrt((b2.X - a2.X) * (b2.X - a2.X) + (b2.Y - a2.Y) * (b2.Y - a2.Y));
                Debug.Log($"[OnlineTest] client pads → host pawns moved {d:0} / {d2:0} uu (phys {b.Physics}/{b2.Physics}, anim {b.AnimSequence}/{b2.AnimSequence}, hidden {b.Hidden}/{b2.Hidden})");
                Assert.That(d, Is.GreaterThan(100f), "the client's first Harry walks on the host");
                Assert.That(d2, Is.GreaterThan(100f), "the client's second Harry walks on the host");
            }
            finally { InputSystem.settings.backgroundBehavior = bg; }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Client_HearsAndSeesTheHostsPresentation_Lev_Tut1Intro()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            ushort port = RandomPort();
            var host = Session(NetRole.Host, port, true, Pad("onlineHostPad"));
            Assert.That(host.HPSim, Is.Not.Null, host.Message);
            var client = Session(NetRole.Client, port, true, Pad("onlineClientPad"));
            Assert.That(client.Audio, Is.Not.Null, "client presenters exist with level data");
            yield return Until(() => client.ClientEpoch == 0 && client.Remote.Tick > 0 && client.Locals.Players[0].Slot == 1, 120f);
            Assert.That(client.Locals.Players[0].Slot, Is.EqualTo(1), client.Message + " / " + client.Net.Status);
            Assert.That(client.ClientEpoch, Is.EqualTo(0));

            // Intro: doors (ticks 99/260), Gaggle (160), Dumbledore's first line; the cut scene holds player 1's HUD in
            // cut-scene mode, so player 2 (the client) watches player 1's view with player 1's HUD drawn for it.
            yield return Until(() => host.Sim.Tick >= 600 && client.ClientEventsPlayed > 0, 120f);
            yield return Frames(30);

            var hp = host.Remote; // null on the host
            Assert.That(hp, Is.Null);
            Assert.That(client.ClientEventsPlayed, Is.GreaterThan(0), "sound events reached the client");
            Assert.That(client.Audio.Started, Is.GreaterThan(0), "the client started sounds");
            var listener = host.HPSim.Host.PawnOf(0).Location;
            int blocked = 0;
            for (int yaw = 0; yaw < 65536; yaw += 8192)
            {
                var source = listener + new HP.Sim.Rotator(0, yaw, 0).Vector() * 2048f;
                bool clear = host.Audio.LineOfSight(listener, source);
                if (!clear) blocked++;
                Assert.That(client.Audio.LineOfSight(listener, source), Is.EqualTo(clear),
                    $"guest audio occlusion at yaw {yaw}");
            }
            Assert.That(blocked, Is.GreaterThan(0), "some nearby sound sources are behind BSP");
            Debug.Log($"[OnlineTest] host tick {host.Sim.Tick} net {host.NetTick}; client render tick {client.ClientPoses.Buffer.RenderTick:0.0}, " +
                      $"presentation tick {client.Remote.Tick}; sounds host {host.Audio.Started}/{host.Audio.Dropped} client {client.Audio.Started}/{client.Audio.Dropped}; " +
                      $"events sent {host.EventMessagesSent} played {client.ClientEventsPlayed}; music host '{host.Audio.Music.CurrentSong}' client '{client.Audio.Music.CurrentSong}'; " +
                      $"snapshot {host.LastBroadcastBytes} B, rx {client.Net.BytesReceived} B; shadows host {host.Shadows.Drawn} client {client.Shadows.Drawn}; " +
                      $"particles host {host.Particles.LiveSystems} client {client.Particles.LiveSystems}");

            // Music: the session's (player 1's pawn) on both machines.
            Assert.That(host.Presentation.TryReadMusic(0, out var hm));
            Assert.That(client.Presentation.TryReadMusic(0, out var cm));
            Assert.That(cm.Song, Is.EqualTo(hm.Song), "player 1's music state on the client");
            Assert.That(client.Audio.MusicSlot, Is.EqualTo(0));
            Assert.That(client.Audio.Music.PendingSong ?? client.Audio.Music.CurrentSong, Is.EqualTo(host.Audio.Music.PendingSong ?? host.Audio.Music.CurrentSong));

            // Ambient sources and shadows mirror the host's.
            var ha = new List<AmbientSoundState>();
            host.Presentation.ReadAmbientSounds(ha);
            var ca = new List<AmbientSoundState>();
            client.Presentation.ReadAmbientSounds(ca);
            Assert.That(ca.Select(a => a.ActorId).OrderBy(i => i), Is.EqualTo(ha.Select(a => a.ActorId).OrderBy(i => i)), "ambient sources");
            Assert.That(client.Remote.Current.Shadows.Count, Is.GreaterThan(0), "shadow sources");
            Assert.That(client.Shadows.Drawn, Is.GreaterThan(0), "client draws blob shadows");

            // HUD: in the intro cut scene the client's view follows player 1, with player 1's HUD (border + subtitles).
            Assert.That(host.Presentation.InCutScene(0), "intro cut scene");
            var view = client.Locals.Players[0].View;
            Assert.That(view.FollowSlot, Is.EqualTo(0), "co-op follow view on the client");
            var frame = client.Hud.FrameForView(1, view.FollowSlot);
            Assert.That(frame, Is.Not.Null, "the host's canvas for the client's view");
            Assert.That(frame.Items.Count, Is.GreaterThan(0));
            Assert.That(frame.SizeY, Is.EqualTo(HudPresenter.CanvasHeight));
            Assert.That(host.RemoteViews.ContainsKey(1), "the client reported its view size");
            Assert.That(frame.SizeX, Is.EqualTo(host.RemoteViews[1].SizeX));

            // Co-op U1 (owner 2026-11-12: cut scenes must play out identically for remote players): the client's view
            // shows player 1's cut-scene camera, the same shot as the host's player-1 view (≈ 100 ms later: interpolation).
            var hostCam = host.Locals.Players[0].View.Camera.transform;
            var clientCam = view.Camera.transform;
            float camDist = Vector3.Distance(hostCam.position, clientCam.position);
            float camAngle = Quaternion.Angle(hostCam.rotation, clientCam.rotation);
            Debug.Log($"[OnlineTest] cut-scene camera: host {hostCam.position} client {clientCam.position} ({camDist:0.###} m, {camAngle:0.#}°)");
            Assert.That(camDist, Is.LessThan(1.5f), "the client's view is player 1's cut-scene camera");
            Assert.That(camAngle, Is.LessThan(15f), "same direction as the host's");
            // Subtitles: player 1's HUD in cut-scene mode (the dialogue lines) is what the client draws, and the host's
            // music/sounds above. Not checked: lip/anim timing (host-driven poses, interpolated).

            // The client leaves the cut scene with the host (input on the host side is not needed: the intro hands over on its own).
        }

        [UnityTest]
        public IEnumerator Client_FollowsTheHostsLevelChange()
        {
            using var input = new BackgroundInputScope();
            TempSettings();
            ushort port = RandomPort();
            var host = Session(NetRole.Host, port, false, Pad("lvHostPad"));
            host.Saves = new SaveStore(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hpremake_online_test_{port}"));
            var pad = Pad("lvClientPad");
            var client = Session(NetRole.Client, port, false, pad);
            IEnumerator GuestMoves()
            {
                Assert.That(TryPose(host.Poses, 1, out var start), "the guest has a host pawn");
                bool Moved() => TryPose(host.Poses, 1, out var now) && Vector2.Distance(new Vector2(start.X, start.Y), new Vector2(now.X, now.Y)) > 20f;
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.up });
                yield return Until(Moved, 6f);
                InputSystem.QueueStateEvent(pad, default(GamepadState));
                Assert.That(Moved(), "fresh guest input moves the pawn after the transition");
            }
            yield return Until(() => client.ClientEpoch == 0 && TryPose(client.ClientPoses, 1, out _) && TryPose(client.ClientPoses, 0, out _), 10f);
            Assert.That(client.ClientEpoch, Is.EqualTo(0), client.Net.Status);
            int before = host.NetTick;

            host.Travel("Lev_Tut1b");
            Assert.That(host.Options.Map, Is.EqualTo("Lev_Tut1b"));
            Assert.That(host.NetEpoch, Is.EqualTo(1));
            Assert.That(host.NetTick, Is.GreaterThan(before), "network ticks stay monotonic across the level change");
            yield return Until(() => client.Options.Map == "Lev_Tut1b" && client.ClientEpoch == 1 && TryPose(client.ClientPoses, 1, out _), 10f);
            Assert.That(client.Options.Map, Is.EqualTo("Lev_Tut1b"));
            Assert.That(client.ClientEpoch, Is.EqualTo(1));
            Assert.That(client.TravelLog.Count, Is.EqualTo(1), string.Join(";", client.TravelLog));
            Assert.That(client.ClientLoadingFramesShown, Is.GreaterThanOrEqualTo(1), "the client shows the LOADING frame before the new level (M4.1)");
            Assert.That(client.LoadingTravel, Is.Null);
            Assert.That(TryPose(client.ClientPoses, 1, out _), "client sees its pawn in the new level");
            Assert.That(client.ClientPoses.Buffer.OldestTick, Is.GreaterThanOrEqualTo(before), "no snapshot of the old level is interpolated");
            yield return GuestMoves();

            // A load (same map) is a new epoch too.
            Assert.That(host.SaveTo(97, "test"), host.Message);
            yield return Frames(5);
            host.SelectedSlot = 97;
            host.LoadSelectedSlot();
            Assert.That(host.NetEpoch, Is.EqualTo(2));
            yield return Until(() => client.ClientEpoch == 2 && TryPose(client.ClientPoses, 1, out _), 10f);
            Assert.That(client.ClientEpoch, Is.EqualTo(2));
            Assert.That(client.Options.Map, Is.EqualTo("Lev_Tut1b"));
            Assert.That(client.FlowNotice, Is.EqualTo("Checkpoint reloaded"));
            yield return GuestMoves();
        }
    }
}
