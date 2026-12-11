using HPRemake.Simulation;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>Online lobby payloads and the join-address rules (docs/specs/net-lobby.md).</summary>
    public sealed class NetLobbyTests
    {
        [TestCase("192.168.0.10", "192.168.0.10", 7777)]
        [TestCase("  192.168.0.10 \t", "192.168.0.10", 7777)]
        [TestCase("192.168.0.10:7001", "192.168.0.10", 7001)]
        [TestCase(" 192.168.0.10 : 7001 ", "192.168.0.10", 7001)]
        [TestCase("[::1]:7002", "::1", 7002)]
        [TestCase("::1", "::1", 7777)]
        [TestCase("localhost", "127.0.0.1", 7777)]
        public void JoinAddress_IsCleanedUp(string typed, string ip, int port)
        {
            Assert.That(NetAddress.TryParse(typed, 7777, out string gotIp, out ushort gotPort, out string error), error);
            Assert.That(gotIp, Is.EqualTo(ip));
            Assert.That(gotPort, Is.EqualTo((ushort)port));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("192.168.0.10:")]
        [TestCase("192.168.0.10:0")]
        [TestCase("192.168.0.10:70000")]
        [TestCase("not an address!")]
        [TestCase("[::1")]
        public void JoinAddress_Unusable_GivesAReason(string typed)
        {
            Assert.That(NetAddress.TryParse(typed, 7777, out _, out _, out string error), Is.False);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void LobbyMessages_RoundTrip()
        {
            var m = new LobbyStateMessage
            {
                InGame = true, Game = LobbyGame.HP2, Map = "Ch2Skurge", Notice = "B left", Pvp = true,
                Members = new[]
                {
                    new LobbyMember { ClientId = LobbyMember.HostId, Name = "Host", Seats = 2, Ready = true },
                    new LobbyMember { ClientId = 0x1_0000_0005UL, Name = "Zażółć", Seats = 1, Ready = false },
                },
            };
            var w = new ByteWriter(64);
            m.Write(w);
            var g = LobbyStateMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(g.InGame && g.Game == m.Game && g.Map == m.Map && g.Notice == m.Notice && g.Pvp);
            Assert.That(g.Members.Length, Is.EqualTo(2));
            Assert.That(g.Members[0].IsHost && g.Members[0].Seats == 2 && g.Members[0].Ready);
            Assert.That(g.Members[1].ClientId, Is.EqualTo(0x1_0000_0005UL));
            Assert.That(g.Members[1].Name, Is.EqualTo("Zażółć"));

            w.Clear();
            new LobbySetMessage { Name = "N", Seats = 3, Ready = true }.Write(w);
            var s = LobbySetMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(s.Name == "N" && s.Seats == 3 && s.Ready);

            var approval = NetProtocol.EncodeApproval(2, "Guest");
            Assert.That(NetProtocol.TryDecodeApproval(approval, out ushort v, out int n));
            Assert.That(v, Is.EqualTo(NetProtocol.Version));
            Assert.That(n, Is.EqualTo(2));
            Assert.That(NetProtocol.ApprovalName(approval), Is.EqualTo("Guest"));
            Assert.That(NetProtocol.ApprovalSupportsHp3(approval), Is.True);
            w.Clear();
            w.U16(NetProtocol.Version); w.U8(2); w.Str("Guest");
            Assert.That(NetProtocol.ApprovalSupportsHp3(w.ToArray()), Is.False, "older approvals stop after the name");
            Assert.That(NetProtocol.ApprovalName(new byte[] { 3, 0, 1 }), Is.EqualTo(""), "an old 3-byte payload has no name");
        }
    }
}
