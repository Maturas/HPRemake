using System;
using System.Collections.Generic;
using HPRemake.Simulation;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace HPRemake.Game
{
    public enum NetRole { Offline, Host, Client }

    /// <summary>
    /// Online co-op transport over Netcode for GameObjects + Unity Transport, direct IP (M2.md §3). The simulation is
    /// host-authoritative and engine-free, so NGO is used as a message pipe only: no NetworkObjects, no
    /// NetworkVariables, no scene management, no player prefabs. Named messages carry
    /// (a) client → host input frames every client tick (unreliable, last <see cref="NetProtocol.InputRedundancy"/>
    ///     frames repeated, plus the newest snapshot tick the client holds),
    /// (b) host → client snapshot deltas every tick against that client's acknowledged snapshot
    ///     (<see cref="SnapshotDelta"/>; unreliable-sequenced when small, reliable-fragmented when large),
    /// (c) join/leave of a client's local players (reliable). Connection approval checks the protocol version and
    ///     that the client's local players fit into the 3 shared slots (owner decision: total ≤ 3).
    /// Several NetSessions can live in one process (in-process loopback tests): nothing here uses NetworkManager.Singleton.
    /// </summary>
    public sealed class NetSession : MonoBehaviour
    {
        public NetworkManager Manager { get; private set; }
        public UnityTransport Transport { get; private set; }
        public NetRole Role { get; private set; } = NetRole.Offline;
        public string Status
        {
            get => _status;
            private set
            {
                if (_status == value) return;
                _status = value;
                // Every connection state change goes to the player log (owner request, net-lobby.md §1).
                Debug.Log($"[Net] {Role}: {value}");
            }
        }
        string _status = "offline";
        /// <summary>Client: seconds the transport keeps trying to reach the host before it gives up.</summary>
        public int ConnectTimeoutSeconds = 10;
        /// <summary>
        /// Lobby mode (NetLobby owns this link): a connecting client is not seated in a level; the lobby is told
        /// (<see cref="HostClientConnected"/>) and game slots are asked for later through hp.join.
        /// </summary>
        public bool LobbyMode;
        /// <summary>Host, lobby mode: (client, requested local players, machine name) after approval.</summary>
        public Action<ulong, int, string> HostClientConnected;
        /// <summary>Host: a client's lobby entry (name, local players, ready).</summary>
        public Action<ulong, LobbySetMessage> HostLobbySet;
        /// <summary>Client: the host's lobby state.</summary>
        public event Action<LobbyStateMessage> ClientLobby;
        /// <summary>Tests: the protocol version this client claims (null = the real one).</summary>
        public ushort? ClientVersionOverride;
        /// <summary>The port in use (host: listening; client: the host's).</summary>
        public ushort Port { get; private set; }
        /// <summary>Client: the connection was established at least once (a later disconnect is not a failed join).</summary>
        public bool EverConnected { get; private set; }
        /// <summary>Simulated link conditions for this end (tests); null = <see cref="DefaultLink"/>.</summary>
        public LinkConditions? Link;
        /// <summary>Simulated link conditions for every NetSession of this process (-netsim one-way,jitter,loss%).</summary>
        public static LinkConditions? DefaultLink;
        /// <summary>M4.7: predicted sets up to this size go unreliable-sequenced (NGO allows one packet, 1264 B, unreliable);
        /// larger ones (a full set when no acknowledged baseline exists) go reliable-fragmented.</summary>
        public int SetUnreliableLimit = 1200;
        /// <summary>Host: at most this many / this many bytes of reliable snapshot deltas unacknowledged per client.</summary>
        public int MaxReliableSnapshotsOut = 4;
        public int MaxReliableSnapshotBytesOut = 96 * 1024;
        /// <summary>Host: snapshots not sent because the client's reliable ones were still unacknowledged (status, tests).</summary>
        public int SnapshotsHeldBack { get; private set; }
        /// <summary>Snapshots above this size go reliable-fragmented instead of unreliable-sequenced.</summary>
        public int UnreliableLimit = 1000;

        // ---------------- host side
        /// <summary>Free player slots for a new client (approval).</summary>
        public Func<int> HostFreeSlots;
        /// <summary>(client, local index) → allocated slot or −1.</summary>
        public Func<ulong, int, int> HostAllocate;
        /// <summary>A client released one slot (local player left) or all of them (disconnect).</summary>
        public Action<ulong, int> HostRelease;
        public Action<ulong> HostClientLeft;
        /// <summary>Slot owned by the client (guards input against spoofed slots).</summary>
        public Func<ulong, int, bool> HostOwns;
        /// <summary>(slot, sequence, frame, predicted) received from a client. Predicted (M4.7): the sequence is the host
        /// network tick the frame is meant for.</summary>
        public Action<int, int, PlayerInputFrame, bool> HostInput;
        /// <summary>M4.7: a client asks for a seed of its mirror world (hp.seedreq).</summary>
        public Action<ulong> HostSeedRequest;
        /// <summary>A client was approved and seated (the session sends it the current level).</summary>
        public Action<ulong> HostClientJoined;
        /// <summary>A client's view size / subtitle setting (only for slots it owns).</summary>
        public Action<ulong, ViewMessage.View> HostView;

        sealed class ClientState
        {
            public int Requested;
            public int AckTick = -1;
            public readonly List<(int localIndex, int slot)> Slots = new List<(int, int)>();
            // M4.7 prediction: the epoch of the seed the client got (-1 none), the set states sent (delta baselines) and
            // the newest one it acknowledged.
            public int SeedEpoch = -1;
            /// <summary>Reliable snapshot deltas not acknowledged yet (tick, bytes).</summary>
            public readonly List<(int tick, int bytes)> ReliableOut = new List<(int, int)>();
            public int SetAckTick = -1;
            public int SetReliableOut = -1;
            public readonly SnapshotHistory SetHistory = new SnapshotHistory(128);
        }

        readonly Dictionary<ulong, ClientState> _clients = new Dictionary<ulong, ClientState>();
        readonly SnapshotHistory _hostHistory = new SnapshotHistory(64);
        byte _hostEpoch, _clientEpoch;
        readonly Dictionary<ulong, int> _pendingRequests = new Dictionary<ulong, int>();
        readonly Dictionary<ulong, string> _pendingNames = new Dictionary<ulong, string>();

        // ---------------- client side
        public event Action<AssignMessage> ClientAssigned;
        /// <summary>(network tick, epoch, full snapshot bytes) decoded from the host's delta.</summary>
        public event Action<int, byte, byte[]> ClientSnapshot;
        /// <summary>(network tick, epoch, events) of one host tick (reliable, in order).</summary>
        public event Action<int, byte, List<SimEvent>> ClientEvents;
        /// <summary>The host's level and presentation epoch (connect, level change, load).</summary>
        public event Action<LevelMessage> ClientLevel;
        /// <summary>M4.7: the host's seed for the mirror world / the predicted set of a snapshot.</summary>
        public event Action<PredictionSeedMessage> ClientSeed;
        public event Action<PredictionSetMessage> ClientSet;
        readonly SnapshotHistory _clientSetHistory = new SnapshotHistory(128);
        public int SetsReceived { get; private set; }
        public int SetsDropped { get; private set; }
        public long SetBytesReceived { get; private set; }
        public int EventMessagesReceived { get; private set; }
        public event Action Connected;
        public event Action<string> Disconnected;
        readonly SnapshotHistory _clientHistory = new SnapshotHistory(64);
        public int ClientAckTick => _clientHistory.Newest;
        public int SnapshotsReceived { get; private set; }
        public int SnapshotsDropped { get; private set; }
        public long BytesReceived { get; private set; }
        public long BytesSent { get; private set; }
        public int ConnectedClients => _clients.Count;

        public ulong LocalClientId => Manager != null ? Manager.LocalClientId : 0;
        public bool IsRunning => Manager != null && (Manager.IsServer || Manager.IsClient);
        public bool IsConnectedClient => Role == NetRole.Client && Manager != null && Manager.IsConnectedClient;

        NetworkManager CreateManager(string name)
        {
            var go = new GameObject(name); // root object: NetworkManager must not be nested
            Transport = go.AddComponent<UnityTransport>();
            // Snapshot deltas of a busy level are a few KB per frame (reliable-fragmented): the default 128-packet
            // receive queue overflowed in the two-window test.
            Transport.MaxPacketQueueSize = 1024;
            // A wrong address or a blocked port must fail in seconds, not after the default minute of retries.
            Transport.ConnectTimeoutMS = 1000;
            Transport.MaxConnectAttempts = Mathf.Max(1, ConnectTimeoutSeconds);
            // Test tooling (not the original): Unity Transport's simulator on this end (-netsim, PlayMode latency tests).
            var link = Link ?? DefaultLink;
            if (link.HasValue) NetLinkSimulator.Register(Transport, link.Value);
            Manager = go.AddComponent<NetworkManager>();
            Manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = Transport,
                ConnectionApproval = true,
                EnableSceneManagement = false,
                TickRate = SimClock.TicksPerSecond,
                // Constant on purpose: NGO drops a client whose config hash differs without telling it why. Our own
                // version travels in the approval payload and is refused with a readable reason (Approve).
                ProtocolVersion = 0,
                ForceSamePrefabs = false,
                AutoSpawnPlayerPrefabClientSide = false,
                EnableNetworkLogs = true,
            };
            Manager.LogLevel = LogLevel.Normal;
            return Manager;
        }

        // =============================================================================================== host

        bool _requiresHp3;

        public bool StartHost(ushort port, string listenAddress = "0.0.0.0", bool requiresHp3 = false)
        {
            Stop();
            _requiresHp3 = requiresHp3;
            CreateManager("NetworkManager (host)");
            Transport.SetConnectionData(true, "127.0.0.1", port, listenAddress);
            Manager.ConnectionApprovalCallback = Approve;
            Manager.OnClientConnectedCallback += OnHostClientConnected;
            Manager.OnClientDisconnectCallback += OnHostClientDisconnected;
            if (!Manager.StartServer())
            {
                Stop();
                Status = $"could not listen on UDP port {port} (is another host already running on this machine?)";
                return false;
            }
            Port = port;
            var cm = Manager.CustomMessagingManager;
            cm.RegisterNamedMessageHandler(NetProtocol.InputMessage, OnHostInput);
            cm.RegisterNamedMessageHandler(NetProtocol.JoinRequestMessage, OnHostJoinRequest);
            cm.RegisterNamedMessageHandler(NetProtocol.LeaveMessage, OnHostLeave);
            cm.RegisterNamedMessageHandler(NetProtocol.ViewMessage, OnHostView);
            cm.RegisterNamedMessageHandler(NetProtocol.LobbySetMessage, OnHostLobbySet);
            cm.RegisterNamedMessageHandler(NetProtocol.SessionReadyMessage, OnHostSessionReady);
            cm.RegisterNamedMessageHandler(PredictionProtocol.SeedRequestMessage, OnHostSeedRequest);
            Role = NetRole.Host;
            Status = $"hosting on UDP port {port} ({listenAddress})";
            return true;
        }

        void Approve(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse res)
        {
            res.CreatePlayerObject = false;
            if (!NetProtocol.TryDecodeApproval(req.Payload, out var version, out var count) || version != NetProtocol.Version)
            {
                res.Approved = false;
                res.Reason = $"version mismatch: the host runs network version {NetProtocol.Version}, this game {version}. Both machines need the same build.";
                Debug.Log($"[Net] Host: refused client {req.ClientNetworkId}: {res.Reason}");
                return;
            }
            if (_requiresHp3 && !NetProtocol.ApprovalSupportsHp3(req.Payload))
            {
                res.Approved = false;
                res.Reason = "This lobby requires a build with HP3 online co-op support.";
                Debug.Log($"[Net] Host: refused client {req.ClientNetworkId}: {res.Reason}");
                return;
            }
            int free = HostFreeSlots?.Invoke() ?? 0;
            // count 0 = a spectator for now; its players join later through hp.join.
            if (count > free)
            {
                res.Approved = false;
                res.Reason = free == 0 ? "the session is full (3 players)" : $"only {free} player slot(s) free";
                Debug.Log($"[Net] Host: refused client {req.ClientNetworkId}: {res.Reason}");
                return;
            }
            _pendingRequests[req.ClientNetworkId] = count;
            _pendingNames[req.ClientNetworkId] = NetProtocol.ApprovalName(req.Payload);
            res.Approved = true;
        }

        void OnHostClientConnected(ulong clientId)
        {
            if (clientId == NetworkManager.ServerClientId) return;
            var cs = new ClientState { Requested = _pendingRequests.TryGetValue(clientId, out var n) ? n : 1 };
            _pendingRequests.Remove(clientId);
            _clients[clientId] = cs;
            _pendingNames.TryGetValue(clientId, out var name);
            _pendingNames.Remove(clientId);
            Status = $"hosting, {_clients.Count} client(s)";
            Debug.Log($"[Net] Host: client {clientId} ('{name}') connected, {cs.Requested} local player(s)");
            if (LobbyMode)
            {
                HostClientConnected?.Invoke(clientId, cs.Requested, name ?? "");
                return;
            }
            var assign = new AssignMessage();
            var list = new List<(int, int)>();
            for (int i = 0; i < cs.Requested; i++)
            {
                int slot = HostAllocate?.Invoke(clientId, i) ?? -1;
                if (slot < 0) break;
                cs.Slots.Add((i, slot));
                list.Add((i, slot));
            }
            assign.Slots = list.ToArray();
            assign.Refused = list.Count == 0;
            assign.Reason = assign.Refused ? "no free slot" : null;
            SendAssign(clientId, assign);
            Status = $"hosting, {_clients.Count} client(s)";
            HostClientJoined?.Invoke(clientId);
        }

        void OnHostClientDisconnected(ulong clientId)
        {
            if (clientId == NetworkManager.ServerClientId) return;
            _pendingRequests.Remove(clientId);
            _pendingNames.Remove(clientId);
            Debug.Log($"[Net] Host: client {clientId} disconnected");
            if (_clients.Remove(clientId)) HostClientLeft?.Invoke(clientId);
            Status = $"hosting, {_clients.Count} client(s)";
        }

        void OnHostInput(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            BytesReceived += bytes.Length;
            if (!_clients.TryGetValue(sender, out var cs)) return;
            InputMessage msg;
            try { msg = InputMessage.Read(new ByteReader(bytes)); }
            catch (FormatException) { return; }
            if (msg.Epoch != _hostEpoch) return;
            if (msg.AckTick > cs.AckTick) cs.AckTick = msg.AckTick;
            // hp1net item 4: only a set this client can hold now (one sent since its seed) becomes the delta baseline; a stale
            // acknowledgement from before a reload or reseed is ignored.
            if (msg.SetAckTick > cs.SetAckTick && cs.SetHistory.TryGet(msg.SetAckTick, out _)) cs.SetAckTick = msg.SetAckTick;
            foreach (var s in msg.Slots)
            {
                if (HostOwns != null && !HostOwns(sender, s.Slot)) continue;
                for (int k = 0; k < s.Frames.Length; k++) HostInput?.Invoke(s.Slot, s.FirstSequence + k, s.Frames[k], s.Predicted);
            }
        }

        void OnHostJoinRequest(ulong sender, FastBufferReader reader)
        {
            var r = new ByteReader(ReadAll(reader));
            if (!_clients.TryGetValue(sender, out var cs)) return;
            int localIndex = r.U8();
            int existing = cs.Slots.FindIndex(x => x.localIndex == localIndex);
            int slot = existing >= 0 ? cs.Slots[existing].slot : HostAllocate?.Invoke(sender, localIndex) ?? -1;
            if (existing < 0 && slot >= 0) cs.Slots.Add((localIndex, slot));
            var reply = new AssignMessage { Slots = cs.Slots.ToArray(), Refused = slot < 0, Reason = slot < 0 ? "session full (3 players)" : null };
            SendAssign(sender, reply);
        }

        void OnHostLeave(ulong sender, FastBufferReader reader)
        {
            var r = new ByteReader(ReadAll(reader));
            if (!_clients.TryGetValue(sender, out var cs)) return;
            int slot = r.U8();
            int i = cs.Slots.FindIndex(x => x.slot == slot);
            if (i < 0) return;
            cs.Slots.RemoveAt(i);
            HostRelease?.Invoke(sender, slot);
        }

        void OnHostView(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            if (!_clients.ContainsKey(sender)) return;
            ViewMessage m;
            try { m = ViewMessage.Read(new ByteReader(bytes)); }
            catch (FormatException) { return; }
            foreach (var v in m.Views)
                if (HostOwns == null || HostOwns(sender, v.Slot)) HostView?.Invoke(sender, v);
        }

        void OnHostLobbySet(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            if (!_clients.ContainsKey(sender)) return;
            LobbySetMessage m;
            try { m = LobbySetMessage.Read(new ByteReader(bytes)); }
            catch (FormatException) { return; }
            HostLobbySet?.Invoke(sender, m);
        }

        void OnHostSessionReady(ulong sender, FastBufferReader reader)
        {
            ReadAll(reader);
            if (_clients.ContainsKey(sender)) HostClientJoined?.Invoke(sender);
        }

        void OnHostSeedRequest(ulong sender, FastBufferReader reader)
        {
            ReadAll(reader);
            if (_clients.ContainsKey(sender)) HostSeedRequest?.Invoke(sender);
        }

        /// <summary>Host (M4.7): the seed of a client's mirror world (reliable; the client predicts from then on).</summary>
        public void SendSeed(ulong clientId, PredictionSeedMessage m)
        {
            if (Role != NetRole.Host || Manager == null || !Manager.IsServer || !_clients.TryGetValue(clientId, out var cs)) return;
            var w = new ByteWriter(m.Snapshot != null ? m.Snapshot.Length / 3 + 64 : 64);
            m.Write(w);
            cs.SeedEpoch = m.Epoch;
            cs.SetAckTick = -1;
            cs.SetReliableOut = -1;
            cs.SetHistory.Clear();   // hp1net item 4: the client starts a new set history with this seed
            Send(PredictionProtocol.SeedMessage, clientId, w, NetworkDelivery.ReliableFragmentedSequenced);
            Debug.Log($"[Net] Host: seed for client {clientId} (epoch {m.Epoch}, {m.Snapshot?.Length ?? 0} B raw, {w.Length} B sent)");
        }

        /// <summary>Host (M4.7): clients that hold a seed of <paramref name="epoch"/> (they get a predicted set per snapshot).</summary>
        public IEnumerable<ulong> PredictingClients(byte epoch)
        {
            foreach (var kv in _clients) if (kv.Value.SeedEpoch == epoch) yield return kv.Key;
        }

        /// <summary>Host (M4.7): forget every client's seed (new level/load: they ask again).</summary>
        public void ClearSeeds() { foreach (var c in _clients.Values) { c.SeedEpoch = -1; c.SetAckTick = -1; c.SetReliableOut = -1; c.SetHistory.Clear(); } }

        /// <summary>Host (M4.7): a client's predicted set of this snapshot, delta-coded against the one it acknowledged.</summary>
        public void SendPredictionSet(ulong clientId, PredictionSetMessage m)
        {
            if (Role != NetRole.Host || Manager == null || !Manager.IsServer || !_clients.TryGetValue(clientId, out var cs)) return;
            cs.SetHistory.Put(m.Tick, m.State);
            byte[] baseline = null;
            if (cs.SetAckTick >= 0 && !cs.SetHistory.TryGet(cs.SetAckTick, out baseline)) baseline = null;
            var w = new ByteWriter(baseline != null ? 512 : (m.State?.Length ?? 0) + 64);
            m.Write(w, cs.SetAckTick, baseline);
            if (w.Length <= SetUnreliableLimit) { Send(PredictionProtocol.SetMessage, clientId, w, NetworkDelivery.UnreliableSequenced); return; }
            // A full set (no acknowledged baseline) goes reliable, one at a time (see BroadcastSnapshot).
            if (cs.SetReliableOut > cs.SetAckTick) return;
            cs.SetReliableOut = m.Tick;
            Send(PredictionProtocol.SetMessage, clientId, w, NetworkDelivery.ReliableFragmentedSequenced);
        }

        /// <summary>Host: the lobby to one client or to all.</summary>
        public void SendLobby(LobbyStateMessage m, ulong? clientId = null)
        {
            if (Role != NetRole.Host || Manager == null || !Manager.IsServer) return;
            var w = new ByteWriter(128);
            m.Write(w);
            if (clientId.HasValue) Send(NetProtocol.LobbyStateMessage, clientId.Value, w, NetworkDelivery.ReliableSequenced);
            else foreach (var id in _clients.Keys) Send(NetProtocol.LobbyStateMessage, id, w, NetworkDelivery.ReliableSequenced);
        }

        /// <summary>Host: a game session ended (back to the lobby): the clients hold no game slots any more.</summary>
        public void ClearClientSlots()
        {
            foreach (var c in _clients.Values) c.Slots.Clear();
        }

        /// <summary>Host: disconnects one client with a reason it is shown.</summary>
        public void Kick(ulong clientId, string reason)
        {
            if (Role == NetRole.Host && Manager != null && Manager.IsServer && _clients.ContainsKey(clientId)) Manager.DisconnectClient(clientId, reason);
        }

        void SendAssign(ulong clientId, AssignMessage m)
        {
            var w = new ByteWriter(32);
            m.Write(w);
            Send(NetProtocol.AssignMessage, clientId, w, NetworkDelivery.ReliableSequenced);
        }

        /// <summary>
        /// Not the original (co-op, owner 2026-11-13): host-ruled session options sent in every snapshot header
        /// (<see cref="SnapshotMessage.FlagPrediction"/>). Host: what it sends; client: what the newest snapshot said.
        /// </summary>
        public byte HostFlags;

        /// <summary>Starts a fresh snapshot window when the host changes or restores the world.</summary>
        internal void BeginEpoch(byte epoch)
        {
            _hostEpoch = epoch;
            _hostHistory.Clear();
            foreach (var client in _clients.Values)
            {
                client.AckTick = -1;
                client.ReliableOut.Clear();
            }
        }

        readonly ByteWriter _snapshotWriter = new ByteWriter(1 << 16);

        /// <summary>
        /// Host (PERF round 2): the snapshot buffer that recording <paramref name="tick"/> would drop from the history, taken
        /// out for reuse (null: none). The caller fills it and passes it to <see cref="BroadcastSnapshot"/>; a buffer may be
        /// longer than its sectioned snapshot.
        /// </summary>
        public byte[] TakeHostSnapshotBuffer(int tick) => Role == NetRole.Host ? _hostHistory.TakeSlot(tick) : null;

        /// <summary>Host: records the tick's snapshot and sends every client a delta against what it acknowledged.</summary>
        public void BroadcastSnapshot(int tick, byte[] snapshot, byte epoch = 0)
        {
            if (Role != NetRole.Host || Manager == null || !Manager.IsServer) return;
            _hostHistory.Put(tick, snapshot);
            // PERF (backlog1): one writer for every broadcast (it grew from a quarter of the snapshot on every frame).
            var w = _snapshotWriter;
            foreach (var kv in _clients)
            {
                w.Clear();
                byte[] baseline = null;
                int baseTick = kv.Value.AckTick;
                if (baseTick >= 0 && !_hostHistory.TryGet(baseTick, out baseline)) baseline = null;
                SnapshotMessage.Write(w, tick, baseTick, baseline, snapshot, epoch, HostFlags);
                if (w.Length <= UnreliableLimit) { Send(NetProtocol.SnapshotMessage, kv.Key, w, NetworkDelivery.UnreliableSequenced); continue; }
                // Large deltas go reliable. Not more than a few unacknowledged ones per client (M4.7, unity agent): on a lossy
                // link (5 % loss test) every reliable stall let the acknowledgement fall behind, the next deltas grew, went
                // reliable too and queued behind the stall, until the client lived a minute in the past and never got the
                // prediction seed. Skipping a frame's snapshot instead keeps the reliable stream short (the client
                // interpolates over the gap; the next snapshot carries the newer state).
                var cs = kv.Value;
                cs.ReliableOut.RemoveAll(x => x.tick <= cs.AckTick);
                int outBytes = 0;
                foreach (var x in cs.ReliableOut) outBytes += x.bytes;
                if (cs.ReliableOut.Count >= MaxReliableSnapshotsOut || outBytes + w.Length > MaxReliableSnapshotBytesOut && cs.ReliableOut.Count > 0)
                {
                    SnapshotsHeldBack++;
                    continue;
                }
                cs.ReliableOut.Add((tick, w.Length));
                Send(NetProtocol.SnapshotMessage, kv.Key, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }

        /// <summary>Host: one tick's presentation events to every client (reliable, in order with <see cref="SendLevel"/>).</summary>
        public void SendEvents(int tick, byte epoch, IReadOnlyList<SimEvent> events, ulong? clientId = null)
        {
            if (Role != NetRole.Host || Manager == null || !Manager.IsServer || _clients.Count == 0) return;
            var w = new ByteWriter(64 + events.Count * 96);
            EventsMessage.Write(w, tick, epoch, events);
            if (clientId.HasValue) Send(NetProtocol.EventsMessage, clientId.Value, w, NetworkDelivery.ReliableFragmentedSequenced);
            else foreach (var id in _clients.Keys) Send(NetProtocol.EventsMessage, id, w, NetworkDelivery.ReliableFragmentedSequenced);
        }

        /// <summary>Host: the current level/epoch to one client, or to every client (<paramref name="clientId"/> null).</summary>
        public void SendLevel(LevelMessage m, ulong? clientId = null)
        {
            if (Role != NetRole.Host || Manager == null || !Manager.IsServer) return;
            var w = new ByteWriter(64);
            m.Write(w);
            if (clientId.HasValue) Send(NetProtocol.LevelMessage, clientId.Value, w, NetworkDelivery.ReliableFragmentedSequenced);
            else foreach (var id in _clients.Keys) Send(NetProtocol.LevelMessage, id, w, NetworkDelivery.ReliableFragmentedSequenced);
        }

        /// <summary>Host: sends an arbitrary payload as a snapshot message (transport tests).</summary>
        public void SendRawSnapshot(ulong clientId, int tick, byte[] snapshot, NetworkDelivery delivery)
        {
            var w = new ByteWriter(snapshot.Length + 16);
            SnapshotMessage.Write(w, tick, -1, null, snapshot);
            Send(NetProtocol.SnapshotMessage, clientId, w, delivery);
        }

        public IEnumerable<ulong> ClientIds => _clients.Keys;

        // =============================================================================================== client

        public bool StartClient(string address, ushort port, int localPlayers, string name = null)
        {
            Stop();
            // Unity Transport takes literal IP addresses only: resolve names, strip whitespace and an "ip:port" suffix first.
            if (!NetAddress.TryParse(address, port, out string ip, out port, out string error))
            {
                Status = error;
                return false;
            }
            CreateManager("NetworkManager (client)");
            Transport.SetConnectionData(true, ip, port);
            Manager.NetworkConfig.ConnectionData = NetProtocol.EncodeApproval(localPlayers, name, ClientVersionOverride);
            var nm = Manager;
            EverConnected = false;
            nm.OnClientConnectedCallback += id => { if (nm == Manager && id == nm.LocalClientId) { EverConnected = true; Status = "connected"; Connected?.Invoke(); } };
            nm.OnClientDisconnectCallback += id =>
            {
                if (nm != Manager || id != nm.LocalClientId && id != NetworkManager.ServerClientId) return;
                // NGO 2.13 fills DisconnectReason with transport event text ("[Disconnect Event]…[MaxConnectionAttempts]…")
                // when the host gave none; only a host-given reason (approval refusal, kick) is shown as it is.
                string given = nm.DisconnectReason;
                if (!string.IsNullOrEmpty(given)) Debug.Log($"[Net] Client: disconnect reason from the link: {given}");
                if (given != null && given.StartsWith("[", StringComparison.Ordinal)) given = null;
                string reason = !string.IsNullOrEmpty(given) ? given
                    : EverConnected ? "the connection to the host was lost"
                    : $"no answer from {ip}:{port} after {ConnectTimeoutSeconds} s. Check the address, that the host is on its lobby screen or in a level, and that the host's firewall allows UDP port {port}.";
                Status = reason;
                Disconnected?.Invoke(reason);
            };
            if (!Manager.StartClient())
            {
                Stop();
                Status = $"could not start the connection to {ip}:{port}";
                return false;
            }
            Port = port;
            var cm = Manager.CustomMessagingManager;
            cm.RegisterNamedMessageHandler(NetProtocol.AssignMessage, OnClientAssign);
            cm.RegisterNamedMessageHandler(NetProtocol.SnapshotMessage, OnClientSnapshot);
            cm.RegisterNamedMessageHandler(NetProtocol.EventsMessage, OnClientEvents);
            cm.RegisterNamedMessageHandler(NetProtocol.LevelMessage, OnClientLevel);
            cm.RegisterNamedMessageHandler(NetProtocol.LobbyStateMessage, OnClientLobby);
            cm.RegisterNamedMessageHandler(PredictionProtocol.SeedMessage, OnClientSeed);
            cm.RegisterNamedMessageHandler(PredictionProtocol.SetMessage, OnClientSet);
            Role = NetRole.Client;
            Status = $"connecting to {ip}:{port} (UDP)";
            return true;
        }

        void OnClientAssign(ulong sender, FastBufferReader reader)
        {
            var m = AssignMessage.Read(new ByteReader(ReadAll(reader)));
            ClientAssigned?.Invoke(m);
        }

        void OnClientSnapshot(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            BytesReceived += bytes.Length;
            try
            {
                if (!SnapshotMessage.TryRead(new ByteReader(bytes), _clientHistory, out int tick, out byte epoch, out byte flags, out var snap)) { SnapshotsDropped++; return; }
                if (tick > _clientHistory.Newest) HostFlags = flags;
                if (tick <= _clientHistory.Newest - 64) { SnapshotsDropped++; return; }
                _clientHistory.Put(tick, snap);
                SnapshotsReceived++;
                ClientSnapshot?.Invoke(tick, epoch, snap);
            }
            catch (FormatException ex)
            {
                SnapshotsDropped++;
                Debug.LogWarning($"[Net] bad snapshot: {ex.Message}");
            }
        }

        void OnClientEvents(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            BytesReceived += bytes.Length;
            var list = new List<SimEvent>();
            int tick;
            byte epoch;
            try { tick = EventsMessage.Read(new ByteReader(bytes), out epoch, list); }
            catch (FormatException ex) { Debug.LogWarning($"[Net] bad events: {ex.Message}"); return; }
            EventMessagesReceived++;
            ClientEvents?.Invoke(tick, epoch, list);
        }

        void OnClientLevel(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            LevelMessage m;
            try { m = LevelMessage.Read(new ByteReader(bytes)); }
            catch (FormatException ex) { Debug.LogWarning($"[Net] bad level message: {ex.Message}"); return; }
            // hp1net item 4 (owner: after player 1's death and checkpoint reload the remote player stood frozen): the
            // predicted sets of the old epoch are no baseline any more — acknowledging them in the new epoch's input made
            // the host delta-code against a set this client had dropped at the seed, and every later set was undecodable.
            if (m.Epoch != _clientEpoch) _clientSetHistory.Clear();
            _clientEpoch = m.Epoch;
            ClientLevel?.Invoke(m);
        }

        void OnClientSeed(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            BytesReceived += bytes.Length;
            PredictionSeedMessage m;
            try { m = PredictionSeedMessage.Read(new ByteReader(bytes)); }
            catch (Exception ex) when (ex is FormatException || ex is System.IO.InvalidDataException) { Debug.LogWarning($"[Net] bad seed: {ex.Message}"); return; }
            if (m.Epoch != _clientEpoch) return;
            _clientSetHistory.Clear();
            Debug.Log($"[Net] Client: seed epoch {m.Epoch}, {bytes.Length} B -> {m.Snapshot.Length} B");
            ClientSeed?.Invoke(m);
        }

        void OnClientSet(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            BytesReceived += bytes.Length;
            SetBytesReceived += bytes.Length;
            try
            {
                if (!PredictionSetMessage.TryRead(new ByteReader(bytes), _clientSetHistory, out var m)) { SetsDropped++; return; }
                _clientSetHistory.Put(m.Tick, m.State);
                SetsReceived++;
                ClientSet?.Invoke(m);
            }
            catch (FormatException ex) { SetsDropped++; Debug.LogWarning($"[Net] bad predicted set: {ex.Message}"); }
        }

        /// <summary>Client (M4.7): asks the host for a seed of the mirror world.</summary>
        public void SendSeedRequest()
        {
            if (!IsConnectedClient) return;
            var w = new ByteWriter(4);
            w.U8(1);
            Send(PredictionProtocol.SeedRequestMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        void OnClientLobby(ulong sender, FastBufferReader reader)
        {
            var bytes = ReadAll(reader);
            LobbyStateMessage m;
            try { m = LobbyStateMessage.Read(new ByteReader(bytes)); }
            catch (FormatException ex) { Debug.LogWarning($"[Net] bad lobby message: {ex.Message}"); return; }
            ClientLobby?.Invoke(m);
        }

        /// <summary>Client: this machine's lobby entry.</summary>
        public void SendLobbySet(LobbySetMessage m)
        {
            if (!IsConnectedClient) return;
            var w = new ByteWriter(32);
            m.Write(w);
            Send(NetProtocol.LobbySetMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        /// <summary>Client: its game session exists; the host answers with the level message.</summary>
        public void SendSessionReady()
        {
            if (!IsConnectedClient) return;
            var w = new ByteWriter(4);
            w.U8(1);
            Send(NetProtocol.SessionReadyMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        /// <summary>Client: the canvas sizes / subtitle setting of its views (sent when they change).</summary>
        public void SendView(ViewMessage m)
        {
            if (!IsConnectedClient) return;
            var w = new ByteWriter(16);
            m.Write(w);
            Send(NetProtocol.ViewMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        /// <summary>Client: sends this tick's input frames (with redundancy) and the snapshot acknowledgement.</summary>
        public void SendInput(InputMessage msg)
        {
            if (!IsConnectedClient) return;
            msg.AckTick = _clientHistory.Newest;
            msg.SetAckTick = _clientSetHistory.Newest;
            msg.Epoch = _clientEpoch;
            var w = new ByteWriter(64);
            msg.Write(w);
            Send(NetProtocol.InputMessage, NetworkManager.ServerClientId, w, NetworkDelivery.Unreliable);
        }

        public void RequestJoin(int localIndex)
        {
            if (!IsConnectedClient) return;
            var w = new ByteWriter(4);
            w.U8((byte)localIndex);
            Send(NetProtocol.JoinRequestMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        public void SendLeave(int slot)
        {
            if (!IsConnectedClient) return;
            var w = new ByteWriter(4);
            w.U8((byte)slot);
            Send(NetProtocol.LeaveMessage, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        // =============================================================================================== plumbing

        void Send(string name, ulong target, ByteWriter w, NetworkDelivery delivery)
        {
            if (Manager == null || Manager.CustomMessagingManager == null) return;
            using var writer = new FastBufferWriter(w.Length + 8, Allocator.Temp, Math.Max(w.Length + 8, 1 << 24));
            writer.WriteValueSafe(w.Length);
            writer.WriteBytesSafe(w.Buffer, w.Length);
            Manager.CustomMessagingManager.SendNamedMessage(name, target, writer, delivery);
            BytesSent += w.Length;
        }

        static byte[] ReadAll(FastBufferReader reader)
        {
            reader.ReadValueSafe(out int len);
            var a = new byte[len];
            reader.ReadBytesSafe(ref a, len);
            return a;
        }

        public void Stop()
        {
            if (Manager != null) NetManagerReaper.Retire(Manager);
            Manager = null;
            Transport = null;
            _clients.Clear();
            _pendingRequests.Clear();
            _pendingNames.Clear();
            _hostHistory.Clear();
            _clientHistory.Clear();
            _clientSetHistory.Clear();
            _hostEpoch = _clientEpoch = 0;
            HostFlags = 0;
            Role = NetRole.Offline;
            Status = "offline";
        }

        void OnDestroy() => Stop();
    }

    /// <summary>
    /// Destroys retired NetworkManagers only after NGO's own shutdown finished. Destroying one mid-shutdown (or after
    /// the server dropped the client) makes NGO's OnDestroy disconnect through an already disposed transport driver.
    /// </summary>
    sealed class NetManagerReaper : MonoBehaviour
    {
        static NetManagerReaper _instance;
        readonly List<(NetworkManager nm, float deadline)> _retired = new List<(NetworkManager, float)>();

        public static void Retire(NetworkManager nm)
        {
            if (nm == null) return;
            if (_instance == null)
            {
                var go = new GameObject("NetworkManager reaper");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<NetManagerReaper>();
            }
            nm.ConnectionApprovalCallback = null;
            try { if (nm.IsListening && !nm.ShutdownInProgress) nm.Shutdown(); }
            catch (Exception ex) { Debug.LogWarning($"[Net] shutdown: {ex.Message}"); }
            _instance._retired.Add((nm, Time.realtimeSinceStartup + 3f));
        }

        void Update()
        {
            for (int i = _retired.Count - 1; i >= 0; i--)
            {
                var (nm, deadline) = _retired[i];
                if (nm == null) { _retired.RemoveAt(i); continue; }
                if ((!nm.IsListening && !nm.ShutdownInProgress) || Time.realtimeSinceStartup > deadline)
                {
                    Destroy(nm.gameObject);
                    _retired.RemoveAt(i);
                }
            }
        }
    }
}
