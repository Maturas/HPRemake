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
        NetLobby Machine(string name, out Gamepad pad)
        {
            var p = Pad(name + "Pad");
            pad = p;
            var l = NetLobby.Create();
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
