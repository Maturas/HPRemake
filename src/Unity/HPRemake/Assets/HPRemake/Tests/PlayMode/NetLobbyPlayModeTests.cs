using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Unreal.Formats.Core;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Online lobby (docs/specs/net-lobby.md), several machines in one process on the placeholder floor (stub simulation):
    /// lobby with 2 and 3 participants, start, back to the lobby and start again, late join, leave (client and host),
    /// full, version mismatch, unusable address, no answer. The two-process LAN-address test is NetBatch.LanJoin.
    /// </summary>
    public sealed class NetLobbyPlayModeTests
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

        /// <summary>A machine: its lobby, one gamepad as its only local player, sessions on the placeholder floor.</summary>
        NetLobby Machine(string name, out Gamepad pad, bool delayed = false)
        {
            var p = Pad(name + "Pad");
            pad = p;
            var l = NetLobby.Create();
            if (delayed)
            {
                l.Prepare();
                l.Net.Link = new LinkConditions { OneWayDelayMs = 35, JitterMs = 10, LossPercent = 1 };
            }
            l.LocalName = name;
            l.ConfigureSession = o => { o.LoadLevel = false; o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { p }; };
            _cleanup.Add(l);
            return l;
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
        public IEnumerator Lobby_Hp2SelectedLevelStartsForBothMachinesAndGuestReceivesHud()
        {
            if (GameContentSource.SharedHp2 == null) Assert.Ignore("HP2 data not present");
            using var input = new BackgroundInputScope();
            TempSettings();
            var app = new GameObject("HP2 host app").AddComponent<GameApp>();
            _cleanup.Add(app);
            app.CaptureOverride = true;
            yield return Frames(3);
            ushort port = RandomPort();
            app.HostLobby(port, false, GameId.HP2);
            var hostPad = Pad("hp2_host_pad");
            app.Lobby.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { hostPad }; o.CaptureMode = true; };
            var client = Machine("HP2 guest", out var guestPad);
            client.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { guestPad }; o.CaptureMode = true; };
            Assert.That(client.Join("127.0.0.1", port), client.Notice);
            yield return Until(() => client.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(client.State.Game, Is.EqualTo(LobbyGame.HP2));
            app.Lobby.SetMap("Adv3DungeonQuest");
            var start = app.Ui.Root.Q<Button>("lobby-start");
            Assert.That(start, Is.Not.Null);
            using (var ev = NavigationSubmitEvent.GetPooled()) { ev.target = start; start.SendEvent(ev); }
            yield return Until(() => client.Session?.ClientPoses is { } poses && TryPose(poses, 1, out _), 90f);
            Assert.That(app.Session?.Hp2Sim, Is.Not.Null, "host loaded the chosen HP2 level");
            Assert.That(client.Session?.Options.Map, Is.EqualTo("Adv3DungeonQuest"));
            Assert.That(client.Session.Options.Game, Is.EqualTo(GameId.HP2));
            Assert.That(client.Session.Locals.Players[0].Slot, Is.EqualTo(1));
            var guest = app.Session.Hp2Sim.Host.PawnOf(1) as HP.Game.HP2.hgame.harry;
            Assert.That(guest, Is.Not.Null);
            yield return Until(() => !app.Session.Hp2Sim.InCutScene(0) && guest.IsInState("PlayerWalking"), 40f);
            var from = guest.Location;
            InputSystem.QueueStateEvent(guestPad, new GamepadState { leftStick = Vector2.up });
            yield return Until(() => (guest.Location - from).Size2D() > 20f, 8f);
            InputSystem.QueueStateEvent(guestPad, default(GamepadState));
            Assert.That((guest.Location - from).Size2D(), Is.GreaterThan(20f));
            yield return Until(() => guest.myHUD is HP.Game.HP2.hgame.HPHud hud && !hud.bHideStatus, 5f);
            guest.TakeDamage(5, guest, guest.Location, HP.Sim.Vector.Zero, new HP.Sim.Name("Hurt"));
            bool HasGuestHealth() => client.Session.Hud?.FrameOf(1)?.Items.Any(i => i.Texture?.EndsWith("HP2HealthBlack") == true) == true;
            yield return Until(HasGuestHealth, 10f);
            Assert.That(HasGuestHealth(), "the client receives its HP2 health HUD from the host");
        }

        [UnityTest, Timeout(360000)]
        public IEnumerator Lobby_Hp3CarpeStartsWithSharedIntroAndGuestInput()
        {
            if (GameContentSource.SharedHp3 == null) Assert.Ignore("HP3 data not present");
            using var input = new BackgroundInputScope();
            TempSettings();
            var app = new GameObject("HP3 host app").AddComponent<GameApp>();
            _cleanup.Add(app);
            app.CaptureOverride = true;
            yield return Frames(3);
            ushort port = RandomPort();
            app.Ui.ShowStart("hp3pc", 0);
            Assert.That(app.Ui.Root.Q("launcher-host"), Is.Not.Null, "the HP3 online tab has a host action");
            app.HostLobby(port, false, GameId.HP3);
            var hostPad = Pad("hp3_host_pad");
            app.Lobby.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { hostPad }; o.CaptureMode = true; };
            Assert.That(app.Lobby.State.Map, Is.EqualTo("HP3_Adv1Express"));

            var client = Machine("HP3 guest", out var guestPad);
            client.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { guestPad }; o.CaptureMode = true; };
            Assert.That(client.Join("127.0.0.1", port), client.Notice);
            yield return Until(() => client.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(client.State.Game, Is.EqualTo(LobbyGame.HP3));

            const string map = "HP3_Ch1CarpeRetractum";
            app.Lobby.SetMap(map);
            var start = app.Ui.Root.Q<Button>("lobby-start");
            Assert.That(start, Is.Not.Null);
            using (var ev = NavigationSubmitEvent.GetPooled()) { ev.target = start; start.SendEvent(ev); }
            yield return Until(() => client.Session?.ClientPoses is { } poses && TryPose(poses, 1, out _), 90f);

            var host = app.Session;
            var guest = client.Session;
            Assert.That(host.Hp3Sim, Is.Not.Null);
            // The editor renders two full worlds here. Let the host catch up so the intro can finish in simulated time.
            host.Runner.StepBudgetMs = 0;
            Assert.That(guest.Options.Game, Is.EqualTo(GameId.HP3));
            Assert.That(guest.Options.Map, Is.EqualTo(map));
            Assert.That(guest.Sim, Is.Null, "the guest uses the authoritative host world");
            Assert.That(guest.Locals.Players[0].Slot, Is.EqualTo(1));
            Assert.That(guest.Remote.Current.HasHp3View, Is.True);
            bool PartyPlaced() => host.Hp3Sim.World.AllActors<HP.Game.HP3.kwGame.CutFactory>().Any(factory => factory.StartupPartyPlaced);
            bool GuestHasControl() => PartyPlaced() && !host.Hp3Sim.InCutScene(0) &&
                                      host.Hp3Sim.Host.ControllerOf(1) is HP.Game.HP3.kwGame.KWHeroController { Pawn: HP.Game.HP3.HGame.HPHeroPawn } &&
                                      guest.Locals.Players[0].View.FollowSlot < 0;
            yield return Until(GuestHasControl, 160f);
            Assert.That(GuestHasControl(), Is.True,
                $"Intro did not release the guest at tick {host.Sim.Tick} (dropped {host.Runner.BudgetDropped}): " +
                $"party placed {PartyPlaced()}, host in cutscene {host.Hp3Sim.InCutScene(0)}, " +
                $"guest pawn {host.Hp3Sim.Host.ControllerOf(1)?.Pawn?.GetType().Name ?? "none"}, " +
                $"guest follow slot {guest.Locals.Players[0].View.FollowSlot}");
            bool GuestIsBesideHost() => (host.Hp3Sim.PawnOf(1).Location - host.Hp3Sim.PawnOf(0).Location).Size() < 240f;
            yield return Until(GuestIsBesideHost, 10f);
            Assert.That(GuestIsBesideHost(), Is.True);
            // The authored HUD may be empty until the challenge enables its status items.
            if (host.Hud?.FrameOf(1)?.Items.Count > 0)
            {
                yield return Until(() => guest.Hud?.FrameOf(1)?.Items.Count > 0, 15f);
                Assert.That(guest.Hud?.FrameOf(1)?.Items.Count > 0, Is.True);
            }
            var hero = host.Hp3Sim.PawnOf(1) as HP.Game.HP3.HGame.HPHeroPawn;
            Assert.That(hero, Is.Not.Null);
            var startPos = hero.Location;
            InputSystem.QueueStateEvent(guestPad, new GamepadState { leftStick = Vector2.up });
            yield return Until(() => (hero.Location - startPos).Size2D() > 15f, 10f);
            InputSystem.QueueStateEvent(guestPad, default(GamepadState));
            Assert.That((hero.Location - startPos).Size2D(), Is.GreaterThan(15f));
            Assert.That(TryPose(guest.ClientPoses, 1, out var pose), Is.True);
            Assert.That(pose.Id, Is.EqualTo(hero.ActorId));

            InputSystem.QueueStateEvent(guestPad, new GamepadState { rightTrigger = 1f });
            yield return Until(() => hero.IsAimingOrCasting(), 10f);
            Assert.That(hero.IsAimingOrCasting(), Is.True, "the guest's input should ready the wand on the host");
            yield return Until(() => guest.Presenter.Ue2ChannelsNow.ContainsKey(hero.ActorId), 10f);
            // H3.29: what the guest had when the drawn channels are missing (the flake: 1 pass in 3).
            Assert.That(guest.Presenter.Ue2ChannelsNow.ContainsKey(hero.ActorId), Is.True,
                $"guest channels of the hero {hero.ActorId}: fed [{string.Join("; ", guest.Remote.Current.Hp3CastChannels.Where(c => c.Owner == hero.ActorId).Select(c => $"{c.Stage}:{c.Sequence}@{c.Frame:0.00} a={c.Alpha:0.00}"))}], " +
                $"visual {(guest.Presenter.VisualOf(hero.ActorId) != null ? guest.Presenter.VisualOf(hero.ActorId).name : "none")}, host aiming {hero.IsAimingOrCasting()}, " +
                $"drawn owners [{string.Join(",", guest.Presenter.Ue2ChannelsNow.Keys)}], skipped: {(guest.Presenter.Ue2ChannelSkips.TryGetValue(hero.ActorId, out var why) ? why : "-")}, " +
                $"guest mesh of slot 1 {guest.Presenter.PlayerMeshOf(1)}, host mesh {hero.Mesh}, " +
                $"guest channel source {(guest.Presenter.Ue2ChannelSource != null ? "set" : "NOT SET")}, guest HP3 HUD {guest.Hp3Hud != null}, emitters {guest.Ue2Emitters != null}");
            InputSystem.QueueStateEvent(guestPad, default(GamepadState));
            yield return Until(() => !hero.IsAimingOrCasting(), 10f);
            Assert.That(hero.IsAimingOrCasting(), Is.False);

            const string nextMap = "HP3_Ch1CarpeRetractumB";
            int firstEpoch = guest.ClientEpoch;
            host.Travel(nextMap);
            yield return Until(() => guest.ClientEpoch != firstEpoch && guest.Options.Map == nextMap &&
                                     TryPose(guest.ClientPoses, 1, out _), 90f);
            Assert.That(host.Hp3Sim.Map, Is.EqualTo(nextMap));
            Assert.That(guest.Locals.Players[0].Slot, Is.EqualTo(1));

            var late = Machine("HP3 late guest", out var latePad);
            late.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { latePad }; o.CaptureMode = true; };
            Assert.That(late.Join("127.0.0.1", port), late.Notice);
            yield return Until(() => late.Session?.ClientPoses is { } poses && TryPose(poses, 2, out _), 90f);
            Assert.That(late.Session.Options.Map, Is.EqualTo(nextMap));
            Assert.That(late.Session.Locals.Players[0].Slot, Is.EqualTo(2));
            late.Leave();
            yield return Until(() => !host.Hp3Sim.HasPlayer(2) && !TryPose(guest.ClientPoses, 2, out _), 15f);
            Assert.That(host.Hp3Sim.HasPlayer(2), Is.False);
            app.Lobby.BackToLobby();
            yield return Until(() => client.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(client.Session, Is.Null);
            Assert.That(client.State.Game, Is.EqualTo(LobbyGame.HP3));
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator Lobby_Hp3GuestRendersLiveMaterialsAndReloadKeepsConnectedSeats()
        {
            if (GameContentSource.SharedHp3 == null) Assert.Ignore("HP3 data not present");
            TempSettings();
            var host = Machine("HP3 material host", out var hostPad);
            var guest = Machine("HP3 material guest", out var guestPad);
            host.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { hostPad }; o.CaptureMode = true; };
            guest.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { guestPad }; o.CaptureMode = true; };
            ushort port = RandomPort();
            Assert.That(host.Host(port, "HP3_Ch3Glacius", GameId.HP3), host.Notice);
            Assert.That(guest.Join("127.0.0.1", port), guest.Notice);
            yield return Until(() => guest.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(host.StartGame(), Is.True);
            yield return Until(() => guest.Session?.Remote?.Current.HasHp3View == true, 90f);

            const string shader = "HP3_MaterialSwitch_HW.waterfall.HP3_Glacius_Switch_Shader_01";
            var materials = guest.Session.Level.BspRoot.GetComponentsInChildren<Renderer>()
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null && material.name == shader)
                .Distinct().ToArray();
            Assert.That(materials, Is.Not.Empty);
            bool Liquid() => materials.All(m => m.mainTexture.name.StartsWith("HP3_Gameplay.waterfall.GlaciusWet", System.StringComparison.OrdinalIgnoreCase));
            bool Frozen() => materials.All(m => m.mainTexture.name.EndsWith(".GL_stone_streaktrack", System.StringComparison.OrdinalIgnoreCase));
            Assert.That(Liquid(), Is.True);
            var sim = host.Session.Hp3Sim;
            var trigger = sim.World.FindActor("MaterialTrigger4");
            var hero = sim.PawnOf(0);
            IEnumerator WaitForMaterialRevision(System.Func<bool> displayed)
            {
                int revision = sim.World.MaterialSwitchRevision;
                var remote = guest.Session.Remote;
                yield return Until(() =>
                {
                    if (remote.Current.Hp3MaterialRevision != revision) return false;
                    Assert.That(displayed(), Is.True, $"material must update in the frame that selects revision {revision}");
                    return true;
                }, 10f);
                Assert.That(remote.Current.Hp3MaterialRevision, Is.EqualTo(revision));
            }

            trigger.Trigger(hero, hero);
            yield return WaitForMaterialRevision(Frozen);
            trigger.Trigger(hero, hero);
            yield return WaitForMaterialRevision(Liquid);

            yield return Until(() => sim.HasPlayer(1), 15f);
            Assert.That(sim.HasPlayer(1), Is.True);
            var session = host.Session;
            if (!System.Environment.GetCommandLineArgs().Contains("-savedir", System.StringComparer.OrdinalIgnoreCase))
                Assert.That(System.IO.Path.GetFileName(session.Saves.Directory), Is.EqualTo("saves-hp3-online"));
            session.Saves = new SaveStore(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hp3-lobby-" + System.Guid.NewGuid().ToString("N")));
            Assert.That(session.SaveTo(0, "HP3 lobby regression"), Is.True, session.Message);
            int epoch = session.NetEpoch;
            guest.Leave();
            yield return Until(() => !sim.HasPlayer(1), 15f);
            Assert.That(sim.HasPlayer(1), Is.False);
            Assert.That(session.LoadFrom(0), Is.True, session.Message);
            Assert.That((int)session.NetEpoch, Is.Not.EqualTo(epoch));
            Assert.That(sim.HasPlayer(0), Is.True);
            Assert.That(sim.HasPlayer(1), Is.False, "loading a save cannot seat a disconnected guest");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Lobby_GuestCancelsPendingTravelWhenHostReturnsToCurrentMap([Values(false, true)] bool delayed)
        {
            using var input = new BackgroundInputScope();
            TempSettings();
            var host = Machine("Host", out _, delayed);
            var guest = Machine("Guest", out _, delayed);
            const string currentMap = "Lev_Tut1";
            const string pendingMap = "Lev_Tut2";
            ushort port = RandomPort();
            Assert.That(host.Host(port, currentMap), host.Notice);
            Assert.That(guest.Join("127.0.0.1", port), guest.Notice);
            yield return Until(() => guest.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(host.StartGame(), Is.True);
            yield return Until(() => guest.Session?.ClientEpoch == host.Session.NetEpoch, 15f);

            var session = guest.Session;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.ClientEpoch, Is.EqualTo(host.Session.NetEpoch));
            session.LoadingFrame = true;
            session.LoadingFrames = int.MaxValue;

            int epoch = session.ClientEpoch;
            host.Net.SendLevel(new LevelMessage { Map = pendingMap, Epoch = (byte)(epoch + 1), FirstTick = 10 });
            yield return Until(() => session.LoadingTravel == pendingMap, 10f);
            Assert.That(session.LoadingTravel, Is.EqualTo(pendingMap));

            host.Net.SendLevel(new LevelMessage { Map = currentMap, Epoch = (byte)(epoch + 2), FirstTick = 11, CheckpointReload = true });
            yield return Until(() => session.ClientEpoch == epoch + 2, 10f);
            Assert.That(session.ClientEpoch, Is.EqualTo(epoch + 2));
            session.LoadingFrames = 1;
            yield return Frames(3);
            Assert.That(session.LoadingTravel, Is.Null);
            Assert.That(session.Options.Map, Is.EqualTo(currentMap));
            Assert.That(session.TravelLog, Is.Empty, "the guest should never enter the superseded map");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Lobby_ReusedGuestSeatDiscardsThePreviousControllersInput([Values(false, true)] bool delayed)
        {
            using var input = new BackgroundInputScope();
            TempSettings();
            var host = Machine("Host", out _, delayed);
            var guest = Machine("Guest", out _, delayed);
            var departingPad = Pad("Departing pad");
            var replacementPad = Pad("Replacement pad");
            ushort port = RandomPort();
            Assert.That(host.Host(port, "Lev_Tut1"), host.Notice);
            Assert.That(guest.Join("127.0.0.1", port), guest.Notice);
            yield return Until(() => guest.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(host.StartGame(), Is.True);
            yield return Until(() => guest.Session?.Locals.Players.Any(p => p.Slot == 1) == true, 15f);

            var locals = guest.Session.Locals;
            var departing = locals.JoinGamepad(departingPad);
            Assert.That(departing, Is.Not.Null);
            yield return Until(() => departing.Slot == 2, 10f);
            Assert.That(departing.Slot, Is.EqualTo(2));

            var received = new List<PlayerInputFrame>();
            var onInput = host.Net.HostInput;
            host.Net.HostInput = (slot, seq, frame, predicted) =>
            {
                if (slot == 2) received.Add(frame);
                onInput(slot, seq, frame, predicted);
            };
            InputSystem.QueueStateEvent(departingPad, new GamepadState { leftStick = Vector2.up });
            yield return Until(() => received.Any(f => f.aForward > 0.5f), 10f);
            Assert.That(received.Any(f => f.aForward > 0.5f), Is.True);

            locals.Leave(departing);
            yield return Until(() => host.Session.Slots.IsFree(2), 10f);
            Assert.That(host.Session.Slots.IsFree(2), Is.True);
            received.Clear();

            var replacement = locals.JoinGamepad(replacementPad);
            Assert.That(replacement, Is.Not.Null);
            yield return Until(() => replacement.Slot == 2 && received.Count > 0, 10f);
            Assert.That(replacement.Slot, Is.EqualTo(2));
            Assert.That(received, Is.Not.Empty);
            Assert.That(received.All(f => f.Equals(PlayerInputFrame.Neutral)), Is.True,
                "the replacement controller must not replay input from the previous occupant");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Lobby_GuestCanLeaveBeforeAssignmentAndReuseTheSeat([Values(false, true)] bool delayed)
        {
            using var input = new BackgroundInputScope();
            TempSettings();
            var host = Machine("Host", out _, delayed);
            var guest = Machine("Guest", out _, delayed);
            var extraPad = Pad("GuestSecondPad");
            ushort port = RandomPort();
            Assert.That(host.Host(port, "Lev_Tut1"), host.Notice);
            Assert.That(guest.Join("127.0.0.1", port), guest.Notice);
            yield return Until(() => guest.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(host.StartGame(), Is.True);
            yield return Until(() => guest.Session?.Locals.Players.Any(p => p.Slot == 1) == true, 15f);
            Assert.That(host.Session.Slots.Free, Is.EqualTo(1));

            int assignments = 0;
            guest.Net.ClientAssigned += m => { if (m.Slots.Any(s => s.slot == 2)) assignments++; };
            var locals = guest.Session.Locals;
            var joining = locals.JoinGamepad(extraPad);
            Assert.That(joining, Is.Not.Null);
            Assert.That(joining.Slot, Is.EqualTo(-1));
            locals.Leave(joining);
            yield return Until(() => assignments == 1 && host.Session.Slots.IsFree(2), 8f);
            Assert.That(assignments, Is.EqualTo(1), "the host answered the queued join");
            Assert.That(host.Session.Slots.IsFree(2), Is.True, "a cancelled local join must release the assigned network seat");
            Assert.That(host.Session.Sim.HasPlayer(2), Is.False);

            joining = locals.JoinGamepad(extraPad);
            Assert.That(joining, Is.Not.Null);
            locals.Leave(joining);
            var replacement = locals.JoinGamepad(extraPad);
            Assert.That(replacement, Is.Not.Null);
            yield return Until(() => assignments == 3 && replacement.Slot == 2 && host.Session.RemoteViews.ContainsKey(2), 15f);
            Assert.That(assignments, Is.EqualTo(3), "both requests should get an answer");
            Assert.That(replacement.Slot, Is.EqualTo(2));
            Assert.That(host.Session.RemoteViews.ContainsKey(2), Is.True);
            Assert.That(locals.Players.Count, Is.EqualTo(2));
            locals.Leave(replacement);
            yield return Until(() => host.Session.Slots.IsFree(2), 8f);
            Assert.That(host.Session.Slots.IsFree(2), Is.True);
            Assert.That(host.Session.Sim.HasPlayer(2), Is.False);
        }

        static float Sq(float v) => v * v;

        [UnityTest, Timeout(120000)]
        public IEnumerator Lobby_TwoMachines_Ready_Start_BackToLobby_StartAgain()
        {
            ushort port = RandomPort();
            var host = Machine("Hosty", out _);
            var client = Machine("Guesty", out var clientPad);
            var failures = new List<string>();
            client.Failed += failures.Add;

            Assert.That(host.Host(port, "Lev_Tut1"), host.Notice);
            Assert.That(host.Phase, Is.EqualTo(LobbyPhase.Lobby));
            Assert.That(host.Session, Is.Null, "no level in the lobby");
            Assert.That(host.State.Members.Length, Is.EqualTo(1));

            Assert.That(client.Join("127.0.0.1", port), client.Notice);
            Assert.That(client.Phase, Is.EqualTo(LobbyPhase.Connecting));
            Assert.That(client.Session, Is.Null, "connecting does not start a session");
            yield return Until(() => client.Phase == LobbyPhase.Lobby && client.State.Members.Length == 2, 15f);
            Assert.That(client.Phase, Is.EqualTo(LobbyPhase.Lobby), client.Notice + " / " + string.Join(";", failures));
            Assert.That(host.State.Members.Length, Is.EqualTo(2));
            Assert.That(client.State.Members.Select(m => m.Name), Is.EqualTo(new[] { "Hosty", "Guesty" }));
            Assert.That(client.State.Map, Is.EqualTo("Lev_Tut1"));
            Assert.That(client.SeatLines()[1], Does.Contain("Ron").And.Contain("Guesty").And.Contain("this machine").And.Contain("not ready"));
            Assert.That(host.SeatLines()[0], Does.Contain("Harry").And.Contain("Hosty"));
            Assert.That(host.SeatLines()[2], Does.Contain("(free)"));

            // Level choice and ready state travel.
            host.SetMap("Lev_Tut3");
            client.SetReady(true);
            yield return Until(() => client.State.Map == "Lev_Tut3" && host.State.Members[1].Ready, 10f);
            Assert.That(client.State.Map, Is.EqualTo("Lev_Tut3"));
            Assert.That(host.State.Members[1].Ready, "the host sees the guest ready");
            // A client cannot start.
            Assert.That(client.StartGame(), Is.False);

            // Start: both in the level, the guest seated in slot 1 and visible on both sides.
            Assert.That(host.StartGame());
            Assert.That(host.Session, Is.Not.Null);
            yield return Until(() => client.Phase == LobbyPhase.InGame && client.Session != null && client.Session.Locals.Players.Count == 1 &&
                                     client.Session.Locals.Players[0].Slot == 1 && TryPose(client.Session.ClientPoses, 1, out _), 20f);
            Assert.That(client.Phase, Is.EqualTo(LobbyPhase.InGame), string.Join(";", failures));
            Assert.That(client.Session.Options.Map, Is.EqualTo("Lev_Tut3"));
            Assert.That(client.Session.Locals.Players[0].Slot, Is.EqualTo(1), client.Session.Message);
            Assert.That(host.Session.Sim.HasPlayer(0) && host.Session.Sim.HasPlayer(1), "both players exist on the host");
            Assert.That(client.Session.ClientEpoch, Is.GreaterThanOrEqualTo(0), "the level message arrived");
            Assert.That(TryPose(host.Session.Runner, 1, out var before));
            yield return Hold(clientPad, new GamepadState { leftStick = new Vector2(0, 1) }, 1.2f);
            yield return Frames(20);
            Assert.That(TryPose(host.Session.Runner, 1, out var after));
            Assert.That(Mathf.Sqrt(Sq(after.X - before.X) + Sq(after.Y - before.Y)), Is.GreaterThan(100f), "the guest's input moves its player on the host");

            // Back to the lobby: nobody disconnected, no sessions.
            host.BackToLobby();
            yield return Until(() => client.Phase == LobbyPhase.Lobby && client.Session == null, 10f);
            Assert.That(host.Phase, Is.EqualTo(LobbyPhase.Lobby));
            Assert.That(host.Session, Is.Null);
            Assert.That(client.Phase, Is.EqualTo(LobbyPhase.Lobby), string.Join(";", failures));
            Assert.That(client.Session, Is.Null);
            Assert.That(host.State.Members.Length, Is.EqualTo(2), "still connected");
            Assert.That(host.State.Members[1].Ready, Is.False, "ready is asked again");

            // And again (network ticks stay monotonic over the lobby's sessions).
            host.SetMap("Lev_Tut1b");
            Assert.That(host.StartGame());
            yield return Until(() => client.Session != null && client.Session.Locals.Players.Count == 1 && client.Session.Locals.Players[0].Slot == 1 &&
                                     TryPose(client.Session.ClientPoses, 0, out _) && TryPose(client.Session.ClientPoses, 1, out _), 20f);
            Assert.That(client.Session, Is.Not.Null, string.Join(";", failures));
            Assert.That(client.Session.Options.Map, Is.EqualTo("Lev_Tut1b"));
            Assert.That(TryPose(client.Session.ClientPoses, 1, out _), "snapshots of the second session are shown");
            Assert.That(failures, Is.Empty);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Lobby_ThreeMachines_FourthIsRefusedAsFull_LeavesAreShown_HostLeavingEndsIt()
        {
            ushort port = RandomPort();
            var host = Machine("H", out _);
            var a = Machine("A", out _);
            var b = Machine("B", out _);
            var c = Machine("C", out _);
            string cFail = null, aFail = null;
            c.Failed += r => cFail = r;
            a.Failed += r => aFail = r;
            Assert.That(host.Host(port, "Lev_Tut1"), host.Notice);
            Assert.That(a.Join("127.0.0.1", port));
            yield return Until(() => a.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(b.Join($"127.0.0.1:{port}", 1), "address with a port");
            yield return Until(() => b.Phase == LobbyPhase.Lobby && a.State.Members.Length == 3, 15f);
            Assert.That(host.State.Members.Length, Is.EqualTo(3));
            Assert.That(a.State.Members.Length, Is.EqualTo(3), "everyone sees everyone");
            Assert.That(host.SeatLines().Count(l => l.Contains("(free)")), Is.EqualTo(0));

            // The host cannot add a second local player now, and a fourth machine is refused.
            host.SetSeats(2);
            Assert.That(host.LocalSeats, Is.EqualTo(1), "3 players at most");
            Assert.That(c.Join("127.0.0.1", port));
            yield return Until(() => cFail != null, 15f);
            Assert.That(cFail, Does.Contain("full"), "refused with the reason");
            Assert.That(c.Phase, Is.EqualTo(LobbyPhase.Idle));
            Assert.That(c.Session, Is.Null, "a failed join starts no session");
            Assert.That(host.State.Members.Length, Is.EqualTo(3));

            // Start with three, then one guest leaves inside the level: shown, the others go on.
            Assert.That(host.StartGame());
            yield return Until(() => a.Session != null && b.Session != null && host.Session.Slots.Free == 0, 20f);
            Assert.That(host.Session.Slots.Free, Is.EqualTo(0), "three players in the level");
            b.Leave();
            yield return Until(() => host.State.Members.Length == 2 && a.State.Members.Length == 2, 10f);
            Assert.That(host.State.Members.Length, Is.EqualTo(2));
            Assert.That(host.Notice, Does.Contain("B left"));
            Assert.That(a.Notice, Does.Contain("B left"), "the other guest is told");
            Assert.That(host.Session.Slots.Free, Is.EqualTo(1), "the slot is free again");
            Assert.That(b.Phase, Is.EqualTo(LobbyPhase.Idle));

            // The host leaves: the session ends for the remaining guest with a message.
            host.Leave();
            yield return Until(() => aFail != null, 15f);
            Assert.That(aFail, Does.Contain("host ended").IgnoreCase);
            Assert.That(a.Phase, Is.EqualTo(LobbyPhase.Idle));
            Assert.That(a.Session, Is.Null);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator LateJoin_IntoARunningLevel_DropsThePlayerIn()
        {
            ushort port = RandomPort();
            var host = Machine("H", out _);
            var client = Machine("Late", out _);
            Assert.That(host.Host(port, "Lev_Tut1b"));
            Assert.That(host.StartGame());
            yield return Until(() => host.Session.Sim.Tick > 5, 10f);
            Assert.That(host.Session.Sim.Tick, Is.GreaterThan(5), "the level is running");

            Assert.That(client.Join("127.0.0.1", port));
            yield return Until(() => client.Session != null && client.Session.Locals.Players.Count == 1 && client.Session.Locals.Players[0].Slot == 1 &&
                                     TryPose(client.Session.ClientPoses, 1, out _), 20f);
            Assert.That(client.Phase, Is.EqualTo(LobbyPhase.InGame), client.Notice);
            Assert.That(client.Session.Options.Map, Is.EqualTo("Lev_Tut1b"), "the host's level");
            Assert.That(client.Session.Locals.Players[0].Slot, Is.EqualTo(1));
            Assert.That(host.Session.Sim.HasPlayer(1), "the late player has a pawn");
            Assert.That(host.State.Members.Length, Is.EqualTo(2));
            Assert.That(TryPose(client.Session.ClientPoses, 0, out _), "it sees the host's player");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator FailedJoins_NeverStartASession_AndSayWhy()
        {
            // The transport and NGO log errors for the refused and unanswered connections: expected here.
            LogAssert.ignoreFailingMessages = true;
            ushort port = RandomPort();
            var host = Machine("H", out _);
            Assert.That(host.Host(port, "Lev_Tut1"));

            // An unusable address fails at once.
            var bad = Machine("Bad", out _);
            Assert.That(bad.Join("not an address!", port), Is.False);
            Assert.That(bad.Phase, Is.EqualTo(LobbyPhase.Idle));
            Assert.That(bad.Notice, Does.Contain("not a valid address"));
            Assert.That(bad.Session, Is.Null);
            Assert.That(bad.Join("127.0.0.1:99999", port), Is.False);
            Assert.That(bad.Notice, Does.Contain("port"));

            // Whitespace around a good address is fine (the build of 5c5f57b failed on it).
            var spaced = Machine("Spaced", out _);
            Assert.That(spaced.Join("  127.0.0.1 ", port), spaced.Notice);
            yield return Until(() => spaced.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(spaced.Phase, Is.EqualTo(LobbyPhase.Lobby), spaced.Notice);
            spaced.Leave();

            // Another build: refused with a version message.
            var old = Machine("Old", out _);
            string oldFail = null;
            old.Failed += r => oldFail = r;
            old.Prepare();
            old.Net.ClientVersionOverride = 1;
            Assert.That(old.Join("127.0.0.1", port));
            yield return Until(() => oldFail != null, 15f);
            Assert.That(oldFail, Does.Contain("version mismatch"));
            Assert.That(old.Session, Is.Null);
            Assert.That(old.Phase, Is.EqualTo(LobbyPhase.Idle));

            // Nobody listening: a timeout with advice, not a loaded level.
            var lost = Machine("Lost", out _);
            string lostFail = null;
            lost.Failed += r => lostFail = r;
            lost.Prepare();
            lost.Net.ConnectTimeoutSeconds = 2;
            Assert.That(lost.Join("127.0.0.1", (ushort)(port + 1)));
            Assert.That(lost.Phase, Is.EqualTo(LobbyPhase.Connecting));
            yield return Until(() => lostFail != null, 20f);
            Assert.That(lostFail, Does.Contain("no answer").And.Contain("firewall"));
            Assert.That(lost.Session, Is.Null);
            Assert.That(lost.Phase, Is.EqualTo(LobbyPhase.Idle));

            // A second host on the same port cannot listen and says so.
            var second = Machine("Second", out _);
            Assert.That(second.Host(port, "Lev_Tut1"), Is.False);
            Assert.That(second.Notice, Does.Contain("could not listen"));
            Assert.That(host.State.Members.Length, Is.EqualTo(1), "nobody stayed");
        }
    }
}
