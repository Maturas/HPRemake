using System.Collections;
using System.Collections.Generic;
using System.IO;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.0 §3 host speed (M3 open item: 14 ms/tick with two Harrys + a local client). Lev_Tut1 intro, real-time stepping:
    /// (a) offline, one player; (b) host with one local player and an in-process online client (two Harrys). The host's
    /// per-tick cost is split into simulation step, actor read, audio, HUD script, flow + events, snapshot broadcast
    /// (<see cref="SessionCost"/>), written to work\tour\m4_1\hostspeed.txt (M4.0 baseline: work\tour\m4_0\hostspeed.txt).
    /// </summary>
    public sealed class M4HostSpeedPlayModeTests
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

        Gamepad Pad(string n) { var p = InputSystem.AddDevice<Gamepad>(n); _devices.Add(p); return p; }

        [UnityTest, Timeout(900000)]
        public IEnumerator M4HostSpeed_Lev_Tut1()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            string outFile = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_1"), "hostspeed.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));
            var lines = new List<string>();

            // (a) offline, one player
            var off = GameSession.Create(new SessionOptions { Map = "Lev_Tut1", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("hsOff") } });
            _cleanup.Add(off);
            yield return Until(() => off.Sim.Tick >= 300, 60f);
            off.Cost.Reset();
            yield return Until(() => off.Cost.Ticks >= 600, 60f);
            lines.Add($"offline 1 player (ticks {off.Sim.Tick}): {off.Cost}");
            Object.Destroy(off.gameObject);
            yield return Frames(3);

            // (b) host + in-process client (two Harrys)
            ushort port = RandomPort();
            var host = GameSession.Create(new SessionOptions { Role = NetRole.Host, Port = port, Map = "Lev_Tut1", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("hsHost") } });
            _cleanup.Add(host);
            var client = GameSession.Create(new SessionOptions { Role = NetRole.Client, Port = port, Address = "127.0.0.1", Map = "Lev_Tut1", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("hsClient") } });
            _cleanup.Add(client);
            yield return Until(() => client.ClientEpoch == 0 && client.Locals.Players[0].Slot == 1 && host.Sim.Tick >= 300, 120f);
            Assert.That(client.Locals.Players[0].Slot, Is.EqualTo(1), client.Net.Status);
            host.Cost.Reset();
            float t0 = Time.realtimeSinceStartup;
            int f0 = Time.frameCount;
            yield return Until(() => host.Cost.Ticks >= 600, 90f);
            float secs = Time.realtimeSinceStartup - t0;
            lines.Add($"host + online client, 2 Harrys (ticks {host.Sim.Tick}): {host.Cost}; {(Time.frameCount - f0) / secs:0} fps, {host.Cost.Ticks / secs:0} ticks/s");
            File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
            foreach (var l in lines) Debug.Log("[M4HostSpeed] " + l);
            Assert.That(host.Cost.Ticks, Is.GreaterThanOrEqualTo(600));
        }
    }
}
