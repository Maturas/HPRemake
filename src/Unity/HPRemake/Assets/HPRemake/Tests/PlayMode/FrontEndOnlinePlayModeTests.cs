using System.Collections;
using System.Collections.Generic;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Online front end (docs/specs/front-end.md §2): the host walks the HP1 book while the guests wait
    /// (LobbyStateMessage.HostInBook), a guest joining meanwhile sees it too, and the level the book starts reaches
    /// everyone. In-process machines on the placeholder floor, as NetLobbyPlayModeTests.
    /// </summary>
    public sealed class FrontEndOnlinePlayModeTests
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

        NetLobby Machine(string name)
        {
            var p = InputSystem.AddDevice<Gamepad>(name + "Pad");
            _devices.Add(p);
            var l = NetLobby.Create();
            l.LocalName = name;
            l.ConfigureSession = o => { o.LoadLevel = false; o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { p }; };
            _cleanup.Add(l);
            return l;
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator HostInBook_GuestsWait_LateGuestSeesIt_StartReachesAll()
        {
            ushort port = RandomPort();
            var host = Machine("Hosty");
            var a = Machine("GuestA");
            var b = Machine("GuestB");
            Assert.That(host.Host(port, "Lev_Tut1"), host.Notice);
            Assert.That(a.Join("127.0.0.1", port), a.Notice);
            yield return Until(() => a.Phase == LobbyPhase.Lobby, 15f);
            Assert.That(a.Phase, Is.EqualTo(LobbyPhase.Lobby));
            Assert.That(a.State.HostInBook, Is.False);

            host.SetHostInBook(true);                       // the host opened the book (GameApp.HostEnterBook)
            yield return Until(() => a.State.HostInBook, 10f);
            Assert.That(a.State.HostInBook, "the guest is told the host is in the book");
            Assert.That(a.Session, Is.Null, "no level while the host is in the book");

            Assert.That(b.Join("127.0.0.1", port), b.Notice); // a guest joining meanwhile
            yield return Until(() => b.Phase == LobbyPhase.Lobby && b.State.HostInBook, 15f);
            Assert.That(b.State.HostInBook, "a late guest sees the host in the book");

            // The book's new game: GameApp.StartGameFromBook → map, leave the book, start.
            host.SetHostInBook(false);
            host.SetMap("Lev_Tut1b");
            Assert.That(host.StartGame());
            yield return Until(() => a.Session != null && b.Session != null, 20f);
            Assert.That(a.Session, Is.Not.Null);
            Assert.That(b.Session, Is.Not.Null);
            Assert.That(a.Session.Options.Map, Is.EqualTo("Lev_Tut1b"));
            Assert.That(a.State.HostInBook, Is.False);

            // Report page → Quit online: everyone back to the lobby, the host back in the book.
            host.BackToLobby();
            host.SetHostInBook(true);
            yield return Until(() => a.Phase == LobbyPhase.Lobby && a.State.HostInBook, 15f);
            Assert.That(a.Phase, Is.EqualTo(LobbyPhase.Lobby));
            Assert.That(a.State.HostInBook);
        }
    }
}
