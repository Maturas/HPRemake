using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M2 online co-op, in-process loopback: a host and clients as separate NGO NetworkManagers over Unity Transport on
    /// 127.0.0.1 (no window, no second process). Placeholder floor (no level) to keep it fast.
    /// </summary>
    public sealed class NetLoopbackPlayModeTests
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

        GameSession Session(NetRole role, ushort port, params Gamepad[] pads)
        {
            var s = GameSession.Create(new SessionOptions
            {
                Role = role, Port = port, Address = "127.0.0.1", LoadLevel = false, AutoJoinKeyboard = false, JoinGamepads = pads,
            });
            _cleanup.Add(s);
            return s;
        }

        static bool HostHasPlayer(GameSession host, int slot) => host.Sim.HasPlayer(slot);

        static bool TryPose(IPoseSource src, int slot, out SimActorState state)
        {
            var ids = new List<int>();
            src.CollectIds(ids);
            foreach (var id in ids)
                if (src.TryGetPose(id, out state) && state.PlayerSlot == slot) return true;
            state = default;
            return false;
        }

        [UnityTest]
        public IEnumerator HostAndClient_ClientPlayerMoves_TotalCappedAt3_LeaveFreesSlot()
        {
            ushort port = RandomPort();
            var host = Session(NetRole.Host, port, Pad("hostPad"));
            Assert.That(host.Net.Role, Is.EqualTo(NetRole.Host), host.Message);
            Assert.That(host.Locals.Players.Count, Is.EqualTo(1));
            Assert.That(host.Locals.Players[0].Slot, Is.EqualTo(0));

            var padB = Pad("clientPad");
            var client = Session(NetRole.Client, port, padB);
            yield return Until(() => client.Locals.Players.Count == 1 && client.Locals.Players[0].Slot >= 0 && client.ClientPoses.Buffer.Count > 5, 10f);
            Assert.That(client.Locals.Players[0].Slot, Is.EqualTo(1), "client player seated in slot 1: " + client.Message + " / " + client.Net.Status);
            Assert.That(HostHasPlayer(host, 1));
            yield return Until(() => TryPose(client.ClientPoses, 1, out _) && TryPose(client.ClientPoses, 0, out _), 5f);
            Assert.That(TryPose(client.ClientPoses, 1, out var c0), "client sees its own pawn");
            Assert.That(TryPose(host.Runner, 0, out var h0));
            Assert.That(host.Runner.TryGetCurrent(2, out var hostP1Before), "host has the client's pawn (actor id 2)");

            // Client's gamepad: left stick forward for 1.5 s.
            yield return Hold(padB, new GamepadState { leftStick = new Vector2(0, 1) }, 1.5f);
            yield return Frames(20);
            Assert.That(host.Runner.TryGetCurrent(2, out var hostP1After));
            float moved = Mathf.Sqrt(Sq(hostP1After.X - hostP1Before.X) + Sq(hostP1After.Y - hostP1Before.Y));
            Assert.That(moved, Is.GreaterThan(150f), "host simulated the client's input (≈200 UU/s for 1.5 s)");
            Assert.That(TryPose(client.ClientPoses, 1, out var c1));
            float seen = Mathf.Sqrt(Sq(c1.X - c0.X) + Sq(c1.Y - c0.Y));
            Assert.That(seen, Is.GreaterThan(150f), "client's interpolated view follows the host's snapshots");
            Assert.That(TryPose(host.Runner, 0, out var h1));
            Assert.That(Mathf.Abs(h1.X - h0.X) + Mathf.Abs(h1.Y - h0.Y), Is.LessThan(1f), "the host player did not move");
            Debug.Log($"[NetTest] client pawn moved {moved:0.0} UU on the host, {seen:0.0} UU in the client's view; " +
                      $"snapshots {client.Net.SnapshotsReceived} received / {client.Net.SnapshotsDropped} dropped, {client.Net.BytesReceived} bytes");

            // A second client bringing 2 local players does not fit (1 free slot): refused at approval.
            var c2 = Session(NetRole.Client, port, Pad("c2a"), Pad("c2b"));
            yield return Until(() => c2.Net.Status.Contains("slot") || c2.Message.Contains("slot"), 10f);
            Assert.That(c2.Net.Status + " " + c2.Message, Does.Contain("only 1 player slot(s) free"));
            Assert.That(host.Slots.Free, Is.EqualTo(1));

            // A client with one player fits: 3 players in total.
            var c3 = Session(NetRole.Client, port, Pad("c3"));
            yield return Until(() => c3.Locals.Players.Count == 1 && c3.Locals.Players[0].Slot >= 0, 10f);
            Assert.That(c3.Locals.Players[0].Slot, Is.EqualTo(2));
            Assert.That(host.Slots.Free, Is.EqualTo(0));
            Assert.That(host.Locals.HasRoom, Is.False, "host cannot add a local player beyond 3");

            // Client 1 leaves: its slot and pawn are freed on the host.
            client.Net.Stop();
            yield return Until(() => !HostHasPlayer(host, 1), 10f);
            Assert.That(HostHasPlayer(host, 1), Is.False);
            Assert.That(host.Slots.Free, Is.EqualTo(1));
        }

        static float Sq(float v) => v * v;

        [UnityTest]
        public IEnumerator SnapshotPayloads_RoundTrip_SmallLargeAndDelta()
        {
            ushort port = RandomPort();
            var hostGo = new GameObject("host net");
            _cleanup.Add(hostGo);
            var host = hostGo.AddComponent<NetSession>();
            int seat = 0;
            host.HostFreeSlots = () => 3;
            host.HostAllocate = (c, li) => seat++;
            Assert.That(host.StartHost(port, "127.0.0.1"));

            var clientGo = new GameObject("client net");
            _cleanup.Add(clientGo);
            var client = clientGo.AddComponent<NetSession>();
            var got = new Dictionary<int, byte[]>();
            client.ClientSnapshot += (t, e, b) => got[t] = b;
            Assert.That(client.StartClient("127.0.0.1", port, 1));
            yield return Until(() => client.IsConnectedClient && host.ConnectedClients == 1, 10f);
            Assert.That(client.IsConnectedClient);
            ulong cid = host.ClientIds.First();

            var rng = new System.Random(3);
            var small = new byte[600];
            rng.NextBytes(small);
            var large = new byte[48 * 1024];
            rng.NextBytes(large);
            host.SendRawSnapshot(cid, 1, small, NetworkDelivery.UnreliableSequenced);
            host.SendRawSnapshot(cid, 2, large, NetworkDelivery.ReliableFragmentedSequenced);
            yield return Until(() => got.ContainsKey(1) && got.ContainsKey(2), 5f);
            Assert.That(got.ContainsKey(1) && got[1].SequenceEqual(small), "600-byte unreliable payload");
            Assert.That(got.ContainsKey(2) && got[2].SequenceEqual(large), "48 KB fragmented payload");

            // Delta path: the client acknowledges tick 2; later snapshots are deltas against it.
            client.SendInput(new InputMessage { Slots = new InputMessage.SlotFrames[0] });
            yield return Frames(10);
            long before = client.BytesReceived;
            var cur = (byte[])large.Clone();
            for (int t = 3; t < 8; t++)
            {
                cur[t * 1000] ^= 0x5A; // a few changed bytes per tick
                host.BroadcastSnapshot(t, (byte[])cur.Clone());
                yield return Frames(2);
            }
            // The host only knows tick 2's bytes if it broadcast them itself: re-seed and repeat.
            host.BroadcastSnapshot(10, (byte[])large.Clone());
            yield return Until(() => got.ContainsKey(10), 5f);
            client.SendInput(new InputMessage { Slots = new InputMessage.SlotFrames[0] });
            yield return Frames(10);
            before = client.BytesReceived;
            cur = (byte[])large.Clone();
            cur[5] ^= 1;
            host.BroadcastSnapshot(11, cur);
            yield return Until(() => got.ContainsKey(11), 5f);
            Assert.That(got[11].SequenceEqual(cur), "delta decoded to the exact snapshot");
            long deltaBytes = client.BytesReceived - before;
            Assert.That(deltaBytes, Is.LessThan(64), $"a 1-byte change of a 48 KB snapshot costs {deltaBytes} bytes");
            Debug.Log($"[NetTest] full 48 KB snapshot vs 1-byte delta: {deltaBytes} bytes on the wire (payload)");
        }
    }
}
