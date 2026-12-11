using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using Unreal.Formats.Core;

namespace HPRemake.Game
{
    public enum LobbyPhase
    {
        /// <summary>No link.</summary>
        Idle,
        /// <summary>Client: the transport is trying to reach the host.</summary>
        Connecting,
        /// <summary>Linked, no level loaded: the lobby screen.</summary>
        Lobby,
        /// <summary>Linked, a level is running (<see cref="NetLobby.Session"/>).</summary>
        InGame,
    }

    /// <summary>
    /// **Not the original** (the original has no network play; co-op is the owner's addition): the online session with
    /// its lobby (docs/specs/net-lobby.md). It owns the network link (<see cref="NetSession"/> in lobby mode) for the
    /// whole visit — lobby → level → back to the lobby — and creates the <see cref="GameSession"/> of each level on top
    /// of it. The host is authoritative for the lobby: who is in (one entry per machine with its local player count,
    /// all machines together ≤ 3), the chosen level, ready flags, lobby/in-game.
    ///
    /// Join failures never start a session: an unusable address, no answer (timeout), a refused approval (version
    /// mismatch, session full) end in <see cref="Failed"/> with the reason and phase Idle.
    /// </summary>
    public sealed class NetLobby : MonoBehaviour
    {
        public const int MaxPlayers = LocalPlayerManager.MaxPlayers;

        public NetSession Net { get; private set; }
        public LobbyPhase Phase { get; private set; } = LobbyPhase.Idle;
        public bool IsHost => Net != null && Net.Role == NetRole.Host;
        public bool IsClient => Net != null && Net.Role == NetRole.Client;
        /// <summary>The level session while <see cref="Phase"/> is InGame.</summary>
        public GameSession Session { get; private set; }
        /// <summary>The lobby as the host last described it (on the host: its own state).</summary>
        public LobbyStateMessage State { get; private set; } = new LobbyStateMessage();
        /// <summary>This machine's entry.</summary>
        public string LocalName = "";
        public int LocalSeats = 1;
        public bool LocalReady;
        /// <summary>The last notice ("… left", "The host ended the session", a join failure).</summary>
        public string Notice { get; private set; } = "";
        public ushort Port => Net != null ? Net.Port : (ushort)0;
        public string Address { get; private set; } = "";
        /// <summary>Client: the address as it was typed (the join page shows it again after a failure).</summary>
        public string TypedAddress { get; private set; } = "";

        /// <summary>Anything shown on the lobby screen changed.</summary>
        public event Action Changed;
        /// <summary>A join or the link failed / ended; the reason. Phase is Idle afterwards.</summary>
        public event Action<string> Failed;
        /// <summary>A level session began (after it was created) or ended (null).</summary>
        public event Action<GameSession> SessionChanged;
        /// <summary>Adjusts the options of every session this lobby creates (GameApp: automation pads, auto saves; tests: capture mode).</summary>
        public Action<SessionOptions> ConfigureSession;

        readonly List<LobbyMember> _members = new List<LobbyMember>();
        int _nextNetTick;
        byte _nextEpoch;
        float _connectDeadline;

        public static NetLobby Create(Transform parent = null)
        {
            var go = new GameObject("Net lobby");
            if (parent != null) go.transform.SetParent(parent, false);
            return go.AddComponent<NetLobby>();
        }

        /// <summary>Creates the link object without starting it (tests set transport options before Host/Join).</summary>
        public void Prepare() => EnsureNet();

        void EnsureNet()
        {
            if (Net != null) return;
            Net = gameObject.AddComponent<NetSession>();
            Net.LobbyMode = true;
            Net.ClientLobby += OnClientLobby;
            Net.Disconnected += OnClientDisconnected;
        }

        void SetPhase(LobbyPhase p)
        {
            if (Phase == p) return;
            Debug.Log($"[Lobby] {Phase} → {p}");
            Phase = p;
        }

        void Raise() => Changed?.Invoke();

        // =============================================================================================== host

        /// <summary>Starts hosting and opens the lobby (no level loaded). False with <see cref="Notice"/> when the port cannot be used.</summary>
        public bool Host(ushort port, string map, GameId game = GameId.HP1)
        {
            Leave(null);
            EnsureNet();
            Application.runInBackground = true;
            if (!Net.StartHost(port, requiresHp3: game == GameId.HP3))
            {
                Notice = Net.Status;
                Raise();
                return false;
            }
            _members.Clear();
            _members.Add(new LobbyMember { ClientId = LobbyMember.HostId, Name = NameOr(LocalName, "Host"), Seats = Mathf.Clamp(LocalSeats, 1, MaxPlayers), Ready = true });
            var (lobbyGame, firstMap) = game switch
            {
                GameId.HP3 => (LobbyGame.HP3, "HP3_Adv1Express"),
                GameId.HP2 => (LobbyGame.HP2, "PrivetDr"),
                _ => (LobbyGame.HP1, "Lev_Tut1")
            };
            State = new LobbyStateMessage { Game = lobbyGame, Map = map ?? firstMap };
            Notice = "";
            HookLobbyCallbacks();
            SetPhase(LobbyPhase.Lobby);
            PublishState();
            return true;
        }

        static string NameOr(string n, string fallback) => string.IsNullOrWhiteSpace(n) ? fallback : n.Trim();

        void HookLobbyCallbacks()
        {
            Net.HostFreeSlots = () => MaxPlayers - _members.Sum(m => m.Seats);
            Net.HostClientConnected = OnHostClientConnected;
            Net.HostClientLeft = OnHostClientLeft;
            Net.HostLobbySet = OnHostLobbySet;
            Net.HostAllocate = null;
            Net.HostClientJoined = null;
        }

        void OnHostClientConnected(ulong client, int seats, string name)
        {
            _members.RemoveAll(m => m.ClientId == client);
            int free = Session != null ? Session.Slots.Free : MaxPlayers - _members.Sum(m => m.Seats);
            _members.Add(new LobbyMember { ClientId = client, Name = NameOr(name, $"Guest {client}"), Seats = Mathf.Clamp(seats, 1, Mathf.Max(1, free)), Ready = false });
            State.Notice = $"{_members[_members.Count - 1].Name} joined";
            PublishState();
        }

        void OnHostClientLeft(ulong client)
        {
            int i = _members.FindIndex(m => m.ClientId == client);
            if (i < 0) return;
            State.Notice = $"{_members[i].Name} left";
            _members.RemoveAt(i);
            PublishState();
        }

        void OnHostLobbySet(ulong client, LobbySetMessage set)
        {
            int i = _members.FindIndex(m => m.ClientId == client);
            if (i < 0) return;
            var m = _members[i];
            int others = _members.Where(x => x.ClientId != client).Sum(x => x.Seats);
            m.Name = NameOr(set.Name, m.Name);
            if (Phase == LobbyPhase.Lobby) m.Seats = Mathf.Clamp(set.Seats, 1, Mathf.Max(1, MaxPlayers - others));
            m.Ready = set.Ready;
            _members[i] = m;
            PublishState();
        }

        /// <summary>Host: builds <see cref="State"/> from the member list and sends it to every client.</summary>
        void PublishState()
        {
            State.InGame = Phase == LobbyPhase.InGame;
            State.Members = _members.ToArray();
            if (!string.IsNullOrEmpty(State.Notice)) { Notice = State.Notice; Debug.Log("[Lobby] " + State.Notice); }
            Net.SendLobby(State);
            State.Notice = "";
            Raise();
        }

        /// <summary>Host: the level the Start button loads.</summary>
        public void SetMap(string map)
        {
            if (!IsHost || Phase != LobbyPhase.Lobby || string.IsNullOrEmpty(map)) return;
            // A story level chosen while the lobby is in PvP mode (the level overlay, the book) leaves PvP mode.
            if (State.Pvp && !HP.Game.HP2.hgame.PvpDuel.IsArena(map)) State.Pvp = false;
            State.Map = map;
            PublishState();
        }

        string _storyMap, _pvpArena;

        /// <summary>
        /// Experimental, not the original (H2.11, owner feedback 2026-11-19 (1)): the HP2 host's lobby mode — story co-op or
        /// a PvP duel (Harry, seat 1, against Ron, seat 2; a third seat stands by) in one of the original duel arenas
        /// (<paramref name="arena"/>; null keeps the last arena). Each mode keeps its own choice; clients see mode and arena.
        /// </summary>
        public void SetPvp(bool pvp, string arena = null)
        {
            if (!IsHost || Phase != LobbyPhase.Lobby || State.Game != LobbyGame.HP2) return;
            if (arena != null && !HP.Game.HP2.hgame.PvpDuel.IsArena(arena)) return;
            if (pvp)
            {
                if (!State.Pvp) _storyMap = State.Map;
                State.Map = arena ?? _pvpArena ?? (HP.Game.HP2.hgame.PvpDuel.IsArena(State.Map) ? State.Map : HP.Game.HP2.hgame.PvpDuel.Arenas[0]);
                _pvpArena = State.Map;
            }
            else if (State.Pvp) State.Map = string.IsNullOrEmpty(_storyMap) || HP.Game.HP2.hgame.PvpDuel.IsArena(_storyMap) ? "PrivetDr" : _storyMap;
            State.Pvp = pvp;
            Debug.Log($"[Lobby] mode {(pvp ? "PvP duel" : "story co-op")}, {State.Map}");
            PublishState();
        }

        /// <summary>This machine's local player count (host: applied at once; client: asked of the host). All machines together ≤ 3.</summary>
        public void SetSeats(int seats)
        {
            seats = Mathf.Clamp(seats, 1, MaxPlayers);
            if (IsHost)
            {
                int others = _members.Where(x => !x.IsHost).Sum(x => x.Seats);
                seats = Mathf.Clamp(seats, 1, Mathf.Max(1, MaxPlayers - others));
                LocalSeats = seats;
                int i = _members.FindIndex(m => m.IsHost);
                if (i >= 0) { var m = _members[i]; m.Seats = seats; _members[i] = m; }
                if (Phase != LobbyPhase.Idle) PublishState();
            }
            else
            {
                LocalSeats = seats;
                SendLocalEntry();
            }
        }

        public void SetReady(bool ready)
        {
            LocalReady = ready;
            if (IsClient) SendLocalEntry();
            Raise();
        }

        public void SetName(string name)
        {
            LocalName = name ?? "";
            if (IsHost)
            {
                int i = _members.FindIndex(m => m.IsHost);
                if (i >= 0) { var m = _members[i]; m.Name = NameOr(LocalName, "Host"); _members[i] = m; PublishState(); }
            }
            else if (IsClient) SendLocalEntry();
        }

        void SendLocalEntry()
        {
            if (IsClient && Net.IsConnectedClient) Net.SendLobbySet(new LobbySetMessage { Name = LocalName ?? "", Seats = LocalSeats, Ready = LocalReady });
        }

        /// <summary>Host: loads the chosen level for everyone (un-ready players included: the host's call).</summary>
        public bool StartGame()
        {
            if (!IsHost || Phase != LobbyPhase.Lobby) return false;
            SetPhase(LobbyPhase.InGame);
            State.Notice = "";
            // Clients are told first, so their sessions exist when the level message and the first snapshots are asked for.
            PublishState();
            var opt = CreateOptions(State, NetRole.Host);
            opt.NetTickBase = _nextNetTick;
            opt.NetEpochBase = _nextEpoch;
            ApplySeats(opt, LocalSeats);
            ConfigureSession?.Invoke(opt);
            Session = GameSession.Create(opt);
            Session.LevelChanged += OnHostLevelChanged;
            // The session set the link's game callbacks; the lobby keeps hearing about members.
            var sessionLeft = Net.HostClientLeft;
            Net.HostClientLeft = c => { sessionLeft?.Invoke(c); OnHostClientLeft(c); };
            Net.HostClientConnected = OnHostClientConnected;
            Net.HostLobbySet = OnHostLobbySet;
            SessionChanged?.Invoke(Session);
            Raise();
            return true;
        }

        SessionOptions CreateOptions(LobbyStateMessage state, NetRole role)
        {
            var game = state.Game switch
            {
                LobbyGame.HP3 => GameId.HP3,
                LobbyGame.HP2 => GameId.HP2,
                _ => GameId.HP1
            };
            var opt = new SessionOptions { Map = state.Map, Game = game, Role = role, Net = Net, Address = Address, Port = Net.Port };
            if (opt.IsHp2) opt.Map = Hp2Simulation.SplitStoryEntry(opt.Map, out opt.Hp2StoryState);
            return opt;
        }

        void OnHostLevelChanged(string map)
        {
            State.Map = map;
            PublishState();
        }

        /// <summary>Host: the HP1 book menu is open (true) or closed (false); clients show a waiting line (front-end.md).</summary>
        public void SetHostInBook(bool inBook)
        {
            if (!IsHost || State.HostInBook == inBook) return;
            State.HostInBook = inBook;
            PublishState();
        }

        /// <summary>Host: ends the level for everyone and returns all machines to the lobby; nobody is disconnected.</summary>
        public void BackToLobby()
        {
            if (!IsHost || Phase != LobbyPhase.InGame) return;
            EndSession();
            Net.ClearClientSlots();
            HookLobbyCallbacks();
            for (int i = 0; i < _members.Count; i++) { var m = _members[i]; if (!m.IsHost) m.Ready = false; _members[i] = m; }
            SetPhase(LobbyPhase.Lobby);
            State.Notice = "Back in the lobby";
            PublishState();
        }

        /// <summary>The keyboard/mouse player plus as many gamepads as this machine's seat count asks for (more can join in the level while slots are free).</summary>
        static void ApplySeats(SessionOptions opt, int seats)
        {
            opt.AutoJoinKeyboard = true;
            int pads = Mathf.Max(0, seats - 1);
            opt.JoinGamepads = Gamepad.all.Take(pads).ToArray();
            // Not the original (co-op): the machine's seats are taken whatever devices exist (idle until a gamepad binds).
            opt.ReservedLocalPlayers = seats;
        }

        void EndSession()
        {
            if (Session == null) return;
            if (IsHost)
            {
                _nextNetTick = Session.NetTick + 1000;
                _nextEpoch = (byte)(Session.NetEpoch + 1);
            }
            var s = Session;
            s.LevelChanged -= OnHostLevelChanged;
            Session = null;
            SessionChanged?.Invoke(null);
            s.ReleaseNet();
            s.gameObject.SetActive(false);
            Destroy(s.gameObject);
        }

        // =============================================================================================== client

        /// <summary>
        /// Client: connects to a host ("ip", "ip:port", "name"). False with <see cref="Notice"/> when the address is
        /// unusable; otherwise phase Connecting until the lobby arrives (→ Lobby or InGame) or <see cref="Failed"/>.
        /// </summary>
        public bool Join(string address, ushort port)
        {
            Leave(null);
            EnsureNet();
            Application.runInBackground = true;
            Notice = "";
            Address = (address ?? "").Trim();
            TypedAddress = Address;
            if (NetAddress.TryParse(address, port, out string ip, out _, out _)) Address = ip;
            if (!Net.StartClient(address, port, Mathf.Clamp(LocalSeats, 1, MaxPlayers), LocalName))
            {
                Notice = Net.Status;
                Debug.Log("[Lobby] join failed: " + Notice);
                Raise();
                return false;
            }
            _connectDeadline = Time.realtimeSinceStartup + Net.ConnectTimeoutSeconds + 3f;
            SetPhase(LobbyPhase.Connecting);
            Raise();
            return true;
        }

        void OnClientLobby(LobbyStateMessage m)
        {
            if (m.Game == LobbyGame.HP3 && Session == null && GameContentSource.SharedHp3 == null)
            {
                Fail("This lobby uses HP3 PC. Set the HP3 game data folder in the launcher before joining.");
                return;
            }
            State = m;
            if (!string.IsNullOrEmpty(m.Notice)) Notice = m.Notice;
            ulong me = Net.LocalClientId;
            foreach (var x in m.Members) if (x.ClientId == me) { LocalSeats = x.Seats; LocalReady = x.Ready; }
            if (m.InGame)
            {
                // A level change inside the game arrives as the session's level message, not here.
                if (Session == null)
                {
                    SetPhase(LobbyPhase.InGame);
                    var opt = CreateOptions(m, NetRole.Client);
                    ApplySeats(opt, LocalSeats);
                    ConfigureSession?.Invoke(opt);
                    Session = GameSession.Create(opt);
                    SessionChanged?.Invoke(Session);
                }
            }
            else
            {
                if (Session != null) EndSession();
                SetPhase(LobbyPhase.Lobby);
            }
            Raise();
        }

        void OnClientDisconnected(string reason)
        {
            if (Phase == LobbyPhase.Idle) return;
            bool joined = Net.EverConnected;
            string text = !joined ? "Could not join: " + reason
                : reason.StartsWith("the connection", StringComparison.Ordinal) ? "The host ended the session (or the connection was lost)."
                : "Disconnected: " + reason;
            Fail(text);
        }

        void Fail(string text)
        {
            EndSession();
            Net.Stop();
            _members.Clear();
            State = new LobbyStateMessage();
            LocalReady = false;
            SetPhase(LobbyPhase.Idle);
            Notice = text;
            Debug.Log("[Lobby] " + text);
            Failed?.Invoke(text);
            Raise();
        }

        void Update()
        {
            // Safety net: the transport reports a failed connect itself; if it never does, give up after the timeout.
            if (Phase == LobbyPhase.Connecting && Time.realtimeSinceStartup > _connectDeadline)
                Fail($"Could not join: no answer from {Address} (UDP port {Net.Port}). Check the address and the host's firewall.");
        }

        // =============================================================================================== both

        /// <summary>Leaves: a client disconnects, a host ends the session for everyone. <paramref name="notice"/> is kept for the menu.</summary>
        public void Leave(string notice = "")
        {
            if (Net == null) return;
            if (Phase == LobbyPhase.Idle && !Net.IsRunning) return;
            EndSession();
            if (IsHost)
                foreach (var id in Net.ClientIds.ToList()) Net.Kick(id, "The host ended the session.");
            Net.Stop();
            _members.Clear();
            State = new LobbyStateMessage();
            LocalReady = false;
            SetPhase(LobbyPhase.Idle);
            if (notice != null) Notice = notice;
            Raise();
        }

        /// <summary>The character each seat plays, in member order (PLAN: player 1 Harry, 2 Ron, 3 Hermione — HP1/HP2 with Harry's properties).</summary>
        public static string CharacterOf(int seatIndex) => seatIndex switch { 0 => "Harry", 1 => "Ron", 2 => "Hermione", _ => "—" };

        /// <summary>One line per seat for the lobby screen: "1  Harry  ·  Host (this machine)".</summary>
        public List<string> SeatLines()
        {
            var res = new List<string>();
            ulong me = IsHost ? LobbyMember.HostId : Net != null ? Net.LocalClientId : 0;
            int seat = 0;
            foreach (var m in State.Members)
                for (int k = 0; k < m.Seats && seat < MaxPlayers; k++, seat++)
                {
                    string who = m.Name + (m.Seats > 1 ? $" (player {k + 1})" : "") + (m.ClientId == me ? " — this machine" : "");
                    string ready = m.IsHost ? "host" : m.Ready ? "ready" : "not ready";
                    string character = State.Game == LobbyGame.HP3 ? "" : $"{CharacterOf(seat),-9} ";
                    res.Add($"{seat + 1}   {character}{who}   [{ready}]");
                }
            for (; seat < MaxPlayers; seat++)
            {
                string character = State.Game == LobbyGame.HP3 ? "" : $"{CharacterOf(seat),-9} ";
                res.Add($"{seat + 1}   {character}(free)");
            }
            return res;
        }

        void OnDestroy()
        {
            if (Session != null) { Session.ReleaseNet(); Destroy(Session.gameObject); Session = null; }
        }
    }
}
