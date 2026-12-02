using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Collections;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Utilities;

namespace HPRemake.Game
{
    /// <summary>A simulated bad link (tests, -netsim): delay and jitter per direction, packet loss in percent.</summary>
    [Serializable]
    public struct LinkConditions
    {
        /// <summary>Delay added to every packet this end sends (both ends registered: round trip = 2 ×).</summary>
        public int OneWayDelayMs;
        public int JitterMs;
        public int LossPercent;

        public override string ToString() => $"{OneWayDelayMs} ms ± {JitterMs} ms one way, {LossPercent} % loss";

        /// <summary>"-netsim 50,15,5" → one-way 50 ms, jitter 15 ms, 5 % loss.</summary>
        public static bool TryParse(string s, out LinkConditions c)
        {
            c = default;
            if (string.IsNullOrEmpty(s)) return false;
            var p = s.Split(',');
            if (p.Length < 1 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out c.OneWayDelayMs)) return false;
            if (p.Length > 1) int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out c.JitterMs);
            if (p.Length > 2) int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out c.LossPercent);
            return true;
        }
    }

    /// <summary>
    /// Unity Transport's simulator pipeline stage on one <see cref="UnityTransport"/> (Not the original: test tooling).
    /// NGO 2.x only adds the stage with the Multiplayer Tools package (not installed); this driver constructor builds the
    /// default driver and pipelines with <see cref="SimulatorPipelineStage"/> appended, for the transports registered here
    /// (every other transport in the process gets NGO's own driver). The stage runs on the packets the registered end
    /// sends, so the configured delay/jitter/loss is one direction: register both ends for a symmetric link.
    /// </summary>
    public sealed class NetLinkSimulator : INetworkStreamDriverConstructor
    {
        static readonly NetLinkSimulator Instance = new NetLinkSimulator();
        static readonly Dictionary<UnityTransport, LinkConditions> Links = new Dictionary<UnityTransport, LinkConditions>();

        public static void Register(UnityTransport t, LinkConditions c)
        {
            Links[t] = c;
            UnityTransport.s_DriverConstructor = Instance;
        }

        public void CreateDriver(UnityTransport transport, out NetworkDriver driver, out NetworkPipeline unreliableFragmentedPipeline,
                                 out NetworkPipeline unreliableSequencedFragmentedPipeline, out NetworkPipeline reliableSequencedPipeline)
        {
            // Forget destroyed transports.
            var dead = new List<UnityTransport>();
            foreach (var k in Links.Keys) if (k == null) dead.Add(k);
            foreach (var k in dead) Links.Remove(k);
            if (!Links.TryGetValue(transport, out var c))
            {
                ((INetworkStreamDriverConstructor)transport).CreateDriver(transport, out driver, out unreliableFragmentedPipeline,
                    out unreliableSequencedFragmentedPipeline, out reliableSequencedPipeline);
                return;
            }
            var settings = transport.GetDefaultNetworkSettings();
            // Sent packets only: on the receiving side the stage releases at most one delayed packet per pipeline per
            // driver update (measured: the in-process test's client got exactly one snapshot per frame and fell a minute
            // behind), which no real link does. Each end delays and drops what it sends: register both ends.
            settings.WithSimulatorStageParameters(maxPacketCount: 2000, mode: ApplyMode.SentPacketsOnly, packetDelayMs: c.OneWayDelayMs,
                packetJitterMs: c.JitterMs, packetDropPercentage: c.LossPercent, randomSeed: (uint)Environment.TickCount);
            driver = NetworkDriver.Create(new UDPNetworkInterface(), settings);
            var uf = new NativeArray<NetworkPipelineStageId>(new[] { NetworkPipelineStageId.Get<FragmentationPipelineStage>(), NetworkPipelineStageId.Get<SimulatorPipelineStage>() }, Allocator.Temp);
            var usf = new NativeArray<NetworkPipelineStageId>(new[] { NetworkPipelineStageId.Get<FragmentationPipelineStage>(), NetworkPipelineStageId.Get<UnreliableSequencedPipelineStage>(), NetworkPipelineStageId.Get<SimulatorPipelineStage>() }, Allocator.Temp);
            var rs = new NativeArray<NetworkPipelineStageId>(new[] { NetworkPipelineStageId.Get<ReliableSequencedPipelineStage>(), NetworkPipelineStageId.Get<SimulatorPipelineStage>() }, Allocator.Temp);
            unreliableFragmentedPipeline = driver.CreatePipeline(uf);
            unreliableSequencedFragmentedPipeline = driver.CreatePipeline(usf);
            reliableSequencedPipeline = driver.CreatePipeline(rs);
            UnityEngine.Debug.Log($"[Net] simulated link on this end: {c}");
        }
    }
}
