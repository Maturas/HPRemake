using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>Client-side pose source: decoded host snapshots played back through an <see cref="InterpolationBuffer"/>.</summary>
    public sealed class ClientPoseSource : IPoseSource
    {
        public readonly InterpolationBuffer Buffer = new InterpolationBuffer();
        readonly Dictionary<int, SimActorState> _now = new Dictionary<int, SimActorState>();
        public int CurrentTick => Buffer.NewestTick;

        public void Update(double deltaSeconds)
        {
            Buffer.AdvanceClock(deltaSeconds);
            Buffer.Sample(_now);
        }

        public bool TryGetPose(int id, out SimActorState state) => _now.TryGetValue(id, out state);
        /// <summary>This frame's sampled states (M4.7: the client's predicted actors are overlaid here).</summary>
        public IDictionary<int, SimActorState> Current => _now;
        public void CollectIds(List<int> into) { foreach (var k in _now.Keys) into.Add(k); }
    }

    /// <summary>Which simulation a session runs.</summary>
    public enum SimulationKind
    {
        /// <summary>The real simulation (HP.Sim + HP.Game.HP1) when the level is loaded, else the stub.</summary>
        Auto,
        /// <summary>The placeholder <see cref="StubSimulation"/> (tests of the Unity plumbing).</summary>
        Stub,
        /// <summary>The real simulation; the session falls back to the stub with a message if it cannot load.</summary>
        HP,
    }

    /// <summary>How a session is started.</summary>
    public sealed class SessionOptions
    {
        public string Map = "Lev_Tut1";
        public NetRole Role = NetRole.Offline;
        public string Address = "127.0.0.1";
        public ushort Port = 7777;
        /// <summary>Join the keyboard/mouse player immediately (else wait for a key press).</summary>
        public bool AutoJoinKeyboard = true;
        /// <summary>Gamepads that join as local players at the start (automation, tests).</summary>
        public UnityEngine.InputSystem.Gamepad[] JoinGamepads;
        /// <summary>Automation (-autokbm, N1): exactly these keyboard/mouse devices join as the keyboard player (instead of
        /// every keyboard and mouse the machine has), so a virtual pair drives player 1 and the real ones are not read.</summary>
        public UnityEngine.InputSystem.InputDevice[] JoinKeyboardMouseDevices;
        /// <summary>Render every view into textures (batch-mode screenshots; no screen output).</summary>
        public bool CaptureMode;
        public int CaptureWidth = 1600, CaptureHeight = 900;
        /// <summary>Build the level (false: a flat placeholder floor — tests without HP1 data).</summary>
        public bool LoadLevel = true;
        /// <summary>Simulation to run (default: the real one whenever the level loads). Host and client must agree.</summary>
        public SimulationKind Simulation = SimulationKind.Auto;
        /// <summary>Real simulation: use the ported HP1 classes of HP.Game.HP1 (false: Engine classes only; -engineclasses).</summary>
        public bool GameClasses = !Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, "-engineclasses", StringComparison.OrdinalIgnoreCase));
        /// <summary>Tour/automation: input of (tick, slot) that replaces the device input when non-null (golden input scripts).</summary>
        public Func<int, int, PlayerInputFrame?> ScriptedInput;
        /// <summary>
        /// Automation (-autoinput: virtual pads that run and jump): the cut-scene skip (GameSession.Skip, not the
        /// original) stays off, so the automated runs play the cut scenes as before.
        /// </summary>
        public bool DisableCutSceneSkip;
        /// <summary>Write the game's own saves (level start, savepoints) to the selected slot (GameApp: on; tests: off).</summary>
        public bool AutoSaves;
        /// <summary>Local players this machine may have (launcher: single player 1, local co-op 1–3; default 3).</summary>
        public int MaxLocalPlayers = LocalPlayerManager.MaxPlayers;
        /// <summary>
        /// Local players seated at the start whatever input devices exist (launcher local co-op 2–3; 0 = only the devices
        /// that join). Not the original (co-op).
        /// </summary>
        public int ReservedLocalPlayers;
        /// <summary>The slot the game's automatic saves write (FESlotPage.nSelectedSlot of the book; −1 → none).</summary>
        public int SelectedSlot = 0;
        /// <summary>
        /// Lobby sessions (NetLobby): the already running link to use. The session neither starts nor stops it; a client
        /// asks for the level and its player slots when the session begins (hp.ready, hp.join).
        /// </summary>
        public NetSession Net;
        /// <summary>Host with <see cref="Net"/>: first network tick and epoch of this session (monotonic over the lobby's sessions).</summary>
        public int NetTickBase;
        public byte NetEpochBase;
        /// <summary>Test tooling: Unity Transport's simulator on this session's end of the link (null = NetSession.DefaultLink).</summary>
        public LinkConditions? Link;
        /// <summary>Custom sim factory (overrides <see cref="Simulation"/>). The client needs the same type to decode snapshots.</summary>
        public Func<StubSimulation.Config, ISimulation> SimFactory;
        /// <summary>The game whose data and simulation the session runs (HP1; HP2 = Chamber of Secrets PC, partly ported).</summary>
        public Unreal.Formats.Core.GameId Game = Unreal.Formats.Core.GameId.HP1;
        /// <summary>
        /// HP2: travel properties applied to the map's Harry before BeginPlay (Hp2LevelFlow.LoadWithTravel). Set by a level
        /// change; null on a first start = the story values of our level select (Hp2Simulation.StoryTravelFor; not the
        /// original) when <see cref="Hp2StoryValues"/>, else the map's own defaults.
        /// </summary>
        public Dictionary<string, object> Hp2Travel;
        /// <summary>HP3 (H3.5): the game state carried into the next map (KWGame.ProcessServerTravel's ?GameState=);
        /// null on a first start = the map's DefaultGameState, else GSTATE000 (KWGame.InitGame).</summary>
        public string Hp3GameState;
        public bool Hp2StoryValues = true;
        /// <summary>
        /// Experimental, not the original (H2.11, owner 2026-11-18): an HP2 duel arena (HP.Game.HP2.hgame.PvpDuel.Arenas) as a
        /// 1v1 PvP duel — player 1 Harry, player 2 Ron on the duellist's side (host/offline only; Pvp/PvpFlow.cs).
        /// </summary>
        public bool Hp2Pvp;
        /// <summary>The story state of a level-select entry for a map visited more than once ("GSTATE050" for
        /// Grandstaircase_hub's Skurge lesson; Hp2Simulation.SplitStoryEntry); null = the map's first visit.</summary>
        public string Hp2StoryState;
        public bool IsHp2 => Game == Unreal.Formats.Core.GameId.HP2;
        /// <summary>HP3 (Prisoner of Azkaban, PC; H3.3): KW-UE2 levels (Ue2LevelBuilder) and Hp3Simulation.</summary>
        public bool IsHp3 => Game == Unreal.Formats.Core.GameId.HP3;
    }

    /// <summary>
    /// One play session (M2.md §3): the level, the simulation host (offline/host) or the snapshot mirror (client),
    /// the local players with their viewports and HUD roots, and the network link. Settings changes are applied
    /// live from <see cref="SettingsService.Changed"/>.
    /// </summary>
    [DefaultExecutionOrder(-150)]
    public sealed partial class GameSession : MonoBehaviour
    {
        public SessionOptions Options { get; private set; }
        public NetRole Role => Options?.Role ?? NetRole.Offline;
        public LevelInstance Level { get; private set; }
        public SimRunner Runner { get; private set; }
        public ISimulation Sim { get; private set; }
        public LocalPlayerManager Locals { get; private set; }
        public NetSession Net { get; private set; }
        public ActorPresenter Presenter { get; private set; }
        /// <summary>Audio presentation (with the level loaded; on an online client fed by the host's events and state).</summary>
        public SimAudio Audio { get; private set; }
        /// <summary>HUD rendering (HP1 HUD script on the canvas port; on an online client the host's canvases), with the level loaded.</summary>
        public HudPresenter Hud { get; private set; }
        /// <summary>ParticleFX presentation (HP.Fx), with the level loaded.</summary>
        public ParticlePresenter Particles { get; private set; }
        /// <summary>Blob shadows (Actor.Shadow decals), with the level loaded.</summary>
        public ShadowPresenter Shadows { get; private set; }
        /// <summary>Online client: the host's presentation state (music, fades, HUD, particles, shadows, ambient sounds).</summary>
        public RemotePresentation Remote { get; private set; }
        /// <summary>What presentation reads beyond poses: the local simulation, or the host's state on a client.</summary>
        public IPresentationSource Presentation => Role == NetRole.Client ? Remote : Sim as IPresentationSource;
        /// <summary>Particle/shadow source: the local simulation, or the host's state on a client.</summary>
        public IFxFeed FxFeed => Role == NetRole.Client ? Remote : Sim as IFxFeed;
        public ClientPoseSource ClientPoses { get; private set; }
        public IPoseSource Poses => Role == NetRole.Client ? (IPoseSource)ClientPoses : Runner;
        public SlotTable Slots { get; private set; }
        public StubSimulation.Config SimConfig { get; private set; }
        public string Message { get; set; } = "";
        /// <summary>Menu open: gameplay input suppressed, joining paused.</summary>
        public bool MenuOpen
        {
            get => _menuOpen;
            set { _menuOpen = value; if (Locals != null) { Locals.Suppressed = value; Locals.JoiningEnabled = !value; } }
        }
        public event Action LayoutChanged;

        bool _menuOpen;
        readonly Dictionary<int, RemoteInputQueue> _remote = new Dictionary<int, RemoteInputQueue>();

        /// <summary>Automation evidence (status log): per remote slot "slot:next/buffered/starved" of the host's input queues.</summary>
        public string RemoteInputStats()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _remote) sb.Append(sb.Length > 0 ? "|" : "").Append(kv.Key).Append(':').Append(kv.Value.NextSequence).Append('/').Append(kv.Value.Buffered).Append('/').Append(kv.Value.Starved)
                  .Append("/f").Append(kv.Value.Last.aForward.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append("/b").Append((int)kv.Value.Last.Buttons);
            return sb.Length > 0 ? sb.ToString() : "-";
        }
        PlayerInputFrame[] _frames;
        Transform _viewRoot;
        GameObject _floor;
        readonly List<SimActorState> _mirrorRead = new List<SimActorState>();
        // client input sending
        readonly TickClock _clientClock = new TickClock();
        readonly Dictionary<int, int> _clientSeq = new Dictionary<int, int>();
        readonly Dictionary<int, List<PlayerInputFrame>> _clientHistory = new Dictionary<int, List<PlayerInputFrame>>();
        double _lastClientTime = double.NaN;
        // capture
        RenderTexture _captureRt;
        readonly Dictionary<LocalPlayer, RenderTexture> _viewRts = new Dictionary<LocalPlayer, RenderTexture>();
        GameSettings S => SettingsService.Instance != null ? SettingsService.Instance.Current : _fallbackSettings;
        readonly GameSettings _fallbackSettings = GameSettings.Defaults();
        /// <summary>U2: the running game's settings section id (hp1pc / hp2pc / hp3pc).</summary>
        public string SettingsGameId => GameSettings.PcGameId(Options != null ? Options.Game : Unreal.Formats.Core.GameId.HP1);
        /// <summary>U2: the running game's own options (modern camera, controls; HP1: the HP2 options).</summary>
        PcGameSettings Section(GameSettings s) => s.Pc(SettingsGameId) ?? s.Hp1Pc;

        public static GameSession Create(SessionOptions opt)
        {
            var go = new GameObject("Game session");
            var s = go.AddComponent<GameSession>();
            s.Begin(opt);
            return s;
        }

        void Begin(SessionOptions opt)
        {
            Options = opt;
            AutoSaves = opt.AutoSaves;
            SelectedSlot = opt.SelectedSlot < 0 ? SaveStore.NoSelectionSlot : opt.SelectedSlot;
            // An online session keeps running without focus: the host simulates for its clients, a client keeps
            // acknowledging snapshots (the project setting pauses unfocused players).
            if (opt.Role != NetRole.Offline) Application.runInBackground = true;
            _viewRoot = new GameObject("Player views").transform;
            _viewRoot.SetParent(transform, false);
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) l.enabled = false; // bootstrap scene's sun
            foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (c.GetComponentInParent<GameSession>() == null && c.GetComponentInParent<LevelInstance>() == null) c.enabled = false;
            foreach (var al in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                if (al.GetComponentInParent<GameSession>() == null) al.enabled = false; // player 1's view carries the listener

            LoadWorld();
            // HP2 (not ported yet): the HP1 loading picture and level-info parchment use HP1's fonts and level names.
            if (opt.IsHp2 || opt.IsHp3) { LoadingFrame = false; LevelInfoScreen = false; }

            var factory = SimFactoryFor(opt);
            Locals = gameObject.AddComponent<LocalPlayerManager>();
            Locals.SetBindings(Section(S).Controls);
            Locals.Joined += OnLocalJoined;
            Locals.Left += OnLocalLeft;

            Presenter = new GameObject("Actors (sim)").AddComponent<ActorPresenter>();
            Presenter.transform.SetParent(transform, false);
            Presenter.Content = Level != null ? Level.Source : null;
            Presenter.Level = Level;
            if (opt.IsHp2) Presenter.PlayerSlotMeshes = ActorPresenter.Hp2SlotMeshes;
            if (opt.IsHp3) Presenter.PlayerSlotMeshes = ActorPresenter.Hp3SlotMeshes;

            _ownsNet = opt.Net == null;
            Net = opt.Net != null ? opt.Net : gameObject.AddComponent<NetSession>();
            if (opt.Link.HasValue && _ownsNet) Net.Link = opt.Link;
            if (opt.Role == NetRole.Client)
            {
                ClientPoses = new ClientPoseSource();
                // The client draws the host's actor states (ActorStateCodec); it runs no simulation of its own (M4).
                Slots = new SlotTable(LocalPlayerManager.MaxPlayers);
                Locals.CanJoin = () => Locals.Players.Count < Math.Min(LocalPlayerManager.MaxPlayers, opt.MaxLocalPlayers);
                Remote = new RemotePresentation();
                Net.ClientAssigned += OnAssigned;
                Net.ClientSnapshot += OnClientSnapshot;
                Net.ClientEvents += OnClientEvents;
                Net.ClientLevel += OnClientLevel;
                Net.Disconnected += OnClientDisconnected;
                Net.Connected += OnClientConnected;
                Net.ClientSeed += OnClientSeed;
                Net.ClientSet += OnClientSet;
                CreatePresenters();
                if (!_ownsNet)
                {
                    // Lobby link, already connected: ask for the level first, then every local player asks for a slot
                    // (OnLocalJoined → hp.join).
                    _approvalCount = 0;
                    Net.SendSessionReady();
                    JoinInitialPlayers();
                }
                else
                {
                    JoinInitialPlayers();
                    _approvalCount = Locals.Players.Count;
                    if (!Net.StartClient(opt.Address, opt.Port, _approvalCount)) Message = Net.Status;
                }
            }
            else
            {
                Sim = factory(SimConfig);
                Slots = new SlotTable(Sim.MaxPlayers);
                _frames = new PlayerInputFrame[Sim.MaxPlayers];
                Runner = gameObject.AddComponent<SimRunner>();
                Runner.Begin(Sim);
                Runner.InputProvider = GatherInputs;
                Runner.TickCompleted += OnTickCompleted;
                Locals.CanJoin = () => Slots.Free > 0 && Locals.Players.Count < opt.MaxLocalPlayers;
                if (opt.Role == NetRole.Host)
                {
                    Net.HostFreeSlots = () => Slots.Free;
                    Net.HostAllocate = (client, li) => AllocateSlot(client, li);
                    Net.HostRelease = (client, slot) => ReleaseSlot(slot);
                    Net.HostClientLeft = client => { foreach (var s in Slots.SlotsOf(client)) ReleaseSlot(s); };
                    Net.HostOwns = (client, slot) => slot >= 0 && slot < Slots.Capacity && Slots.Owner(slot) == client;
                    Net.HostInput = OnHostInput;
                    Net.HostSeedRequest = OnHostSeedRequest;
                    Net.HostClientJoined = SyncJoiningClient;
                    Net.HostView = (client, v) => RemoteViews[v.Slot] = v;
                    if (_ownsNet) { if (!Net.StartHost(opt.Port, requiresHp3: opt.IsHp3)) Message = Net.Status; }
                    else
                    {
                        _netTickBase = opt.NetTickBase;
                        _lastNetTick = opt.NetTickBase - 1;
                        _epoch = opt.NetEpochBase;
                    }
                    Net.BeginEpoch(_epoch);
                }
                CreatePresenters();
                if (Hud != null && Sim is HPSimulation hps) hps.HudError += m => Debug.LogWarning("[Hud] " + m);
                WatchHp2(Sim);
                JoinInitialPlayers();
            }
            Presenter.Poses = Poses;
            Presenter.SpectatorSection = () => Presentation is IPresentationSource ps && ps.InPlayer1OnlySection();

            if (SettingsService.Instance != null) SettingsService.Instance.Changed += OnSettingsChanged;
            ApplySessionSettings(S);
        }

        int _approvalCount;
        bool _ownsNet = true;

        void OnClientDisconnected(string reason) => Message = "Disconnected: " + reason;

        /// <summary>
        /// H3.8: the HP3 audio device's world queries — ULevel::IsAudibleAt's line checks (BSP; with static meshes for
        /// OCCLUSION_StaticMeshes), UModel::PointRegion zones and ULevel::ZoneDist, the actors' SoundOcclusion / Mover /
        /// owned-by-the-viewer facts (AActor::IsOwnedBy the viewer's pawn), the ViewTarget. Read-only on the world.
        /// </summary>
        void HookUe2Audio()
        {
            var world = Hp3Sim?.World;
            if (world == null) return;
            var model = world.Model;
            if (model != null) Audio.SetUe2Zones(model.ZoneConnectivity);
            Audio.Ue2ZoneOf = p => model != null ? model.PointRegion(null, p).ZoneNumber : 0;
            Audio.Ue2LineClear = (a, b, meshes) =>
            {
                if (model == null) return true;
                if (!meshes)
                {
                    var r = HP.Sim.Collision.CheckResult.NoHit;
                    return model.LineCheck(ref r, null, b, a, HP.Sim.Vector.Zero, 0);
                }
                world.SingleLineCheck(out var hit, null, b, a, HP.Sim.Collision.TraceFlags.World, HP.Sim.Vector.Zero);
                return hit.Time >= 1f;
            };
            var byId = new Dictionary<int, HP.Sim.Engine.Actor>();
            int builtFrame = -1;
            HP.Sim.Engine.Actor Find(int id)
            {
                if (builtFrame != Time.frameCount)
                {
                    builtFrame = Time.frameCount;
                    byId.Clear();
                    foreach (var a in world.Actors) if (a != null && !a.bDeleteMe) byId[a.ActorId] = a;
                }
                return byId.TryGetValue(id, out var x) ? x : null;
            }
            HP.Sim.Engine.Actor Viewer()
            {
                var pc = Hp3Sim?.Host?.ControllerOf(0) as HP.Sim.Engine.Controller;
                return pc?.Pawn;
            }
            Audio.Ue2ActorInfo = id =>
            {
                var a = Find(id);
                if (a == null) return null;
                var viewer = Viewer();
                bool owned = false;
                for (var o = a; o != null && viewer != null; o = o.Owner) if (o == viewer) { owned = true; break; }
                return (a.Ue2SoundOcclusion, a is HP.Sim.Engine.Mover, owned);
            };
        }

        /// <summary>Audio, HUD, particle and shadow presenters (when the level's content is loaded).</summary>
        void CreatePresenters()
        {
            if (Level == null || Level.Source == null) return;
            if (Options.IsHp2) Hp2Hud = gameObject.AddComponent<Hp2HudOverlay>();
            if (Options.IsHp3) Hp3Hud = gameObject.AddComponent<Hp3HudOverlay>();   // H3.3: cut-scene borders, subtitles, FOV, bypass
            if (Options.IsHp2 || Options.IsHp3) Hp2Music = gameObject.AddComponent<Hp2StreamMusic>();
            if (Options.IsHp3) Hp2Music.Hp3Rules = true;   // H3.3: HP3 music (Ogg, music\<song>.ogg)
            if (Hp2Music != null && S != null) Hp2Music.BasiliskFinalMusic = S.Hp2Pc.BasiliskFinalMusic;   // Not the original (FB1119 L74)
            var audioRoot = new GameObject("Audio (sim)");
            audioRoot.SetActive(false);
            audioRoot.transform.SetParent(transform, false);
            Audio = audioRoot.AddComponent<SimAudio>();
            Audio.Content = Level.Source;
            Audio.State = Presentation;
            Audio.Poses = Poses;
            audioRoot.SetActive(true);
            if (!Options.IsHp2 && !Options.IsHp3)
            {
                // Online clients have the map BSP even when the world runs on the host.
                var model = HPSim?.World?.Model ?? new HP.Sim.Collision.BspModel(Level.Model);
                Audio.LineOfSight = (a, b) =>
                {
                    var r = HP.Sim.Collision.CheckResult.NoHit;
                    return model.LineCheck(ref r, null, b, a, HP.Sim.Vector.Zero, 0);
                };
                Audio.OwnedByListener = id =>
                {
                    var w = HPSim?.World;
                    var p = HPSim?.Host?.PawnOf(0);
                    if (w == null || p == null) return false;
                    foreach (var a in w.Actors) if (a != null && a.ActorId == id) return a.Owner == p;
                    return false;
                };
            }
            if (Options.IsHp3 && Audio.Ue2 != null) HookUe2Audio();
            Hud = new HudPresenter { Content = new CanvasContent(Level.Source), Audio = Audio };
            Particles = new GameObject("Particles (sim)").AddComponent<ParticlePresenter>();
            Particles.transform.SetParent(transform, false);
            Particles.Session = this;
            Shadows = new GameObject("Blob shadows (sim)").AddComponent<ShadowPresenter>();
            Shadows.transform.SetParent(transform, false);
            Shadows.Session = this;
            if (Options.IsHp3)
            {
                // H3.4: HP3's UE2 particle emitters (spell effects, placed emitters).
                Ue2Emitters = new GameObject("UE2 emitters (sim)").AddComponent<Ue2EmitterPresenter>();
                Ue2Emitters.transform.SetParent(transform, false);
                Ue2Emitters.Session = this;
                // H3.CHK round 3: a movie skin starts when the renderer first draws its user (MovieTextures); UE2 draws an actor
                // only in the zones/leaves visible from the view — stood in for by a BSP line of sight from a view.
                MovieTextures.Occluded = MovieUserOccluded;
            }
            // HP2 lip sync (owner feedback L2): the speakers' mouth channels come from the sounds playing.
            if (Options.IsHp2 && Presenter != null) Presenter.MouthSource = Audio.ReadMouths;
            // HP3 lip sync (H3.7 T1): the speakers' viseme blend stages come from the dialogue playing.
            if (Options.IsHp3 && Presenter != null) Presenter.VisemeSource = Audio.ReadVisemes;
            // H3.9 T8: HP3's cast channels (the readied wand, the release) from the simulation.
            if (Options.IsHp3 && Presenter != null)
            {
                Presenter.Ue2ChannelSource = list =>
                {
                    if (Remote != null) list.AddRange(Remote.Current.Hp3CastChannels);
                    else Hp3Sim?.ReadCastChannels(list);
                };
                Presenter.Ue2BoneTurnSource = list =>
                {
                    if (Remote != null) list.AddRange(Remote.Current.Hp3BoneTurns);
                    else Hp3Sim?.ReadBoneTurns(list);
                };
                // FB1210 D2: the Dementors' main-channel tweens (local simulation only).
                Presenter.Ue2TweenSource = list => { if (Remote == null) Hp3Sim?.ReadTweens(list); };
            }
            if (S != null) ApplyHp2Models(S.Hp1Pc.Hp2CharacterModels);   // Not the original (HP2-models option, HP1)
            if (S != null) ApplyHp2SpellVoices(S.Hp1Pc.Hp2SpellVoices);  // Not the original (HP2 spell voice lines, HP1)
        }

        /// <summary>The real simulation (null when the session runs the stub, and on clients).</summary>
        public HPSimulation HPSim => Sim as HPSimulation;
        /// <summary>Host: size of the last actor-state snapshot broadcast (bytes, before delta coding).</summary>
        public int LastBroadcastBytes { get; private set; }

        Func<StubSimulation.Config, ISimulation> SimFactoryFor(SessionOptions opt)
        {
            if (opt.SimFactory != null) return opt.SimFactory;
            bool hp = opt.Simulation == SimulationKind.HP || (opt.Simulation == SimulationKind.Auto && Level != null);
            if (!hp || Level == null || Level.Source == null)
            {
                if (opt.Simulation == SimulationKind.HP) Message = "Real simulation needs the level; running the stub";
                return cfg => new StubSimulation(cfg);
            }
            if (opt.IsHp2) return cfg => LoadHp2(cfg);
            if (opt.IsHp3) return cfg => LoadHp3(cfg);
            return cfg =>
            {
                try
                {
                    var t0 = Time.realtimeSinceStartupAsDouble;
                    var sim = HPSimulation.Load(Level.Source.Game.Root, Options.Map, Options.GameClasses);
                    // Host options are not in snapshots: every new world gets them (HPSimulation re-applies them on Restore).
                    sim.LessonOneAttempt = S.LessonOneAttempt;
                    sim.World.SetOption(HP.Game.HP1.HPBase.BaseCam.KeepOnlinePitchOption, opt.Role == NetRole.Host);
                    sim.World.SetOption(HP.Game.HP1.HPBase.Target.LimitOnlineAimParticlesOption, opt.Role == NetRole.Host);
                    Debug.Log($"[Game] HP.Sim {Options.Map} loaded in {(Time.realtimeSinceStartupAsDouble - t0) * 1000:0} ms; player class {sim.PlayerClass.FullName}" +
                              (sim.HasGameClasses ? "" : " (HP.Game.HP1 has no harry yet: Engine.PlayerPawn stands in)"));
                    return sim;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[Game] HP.Sim failed to load {Options.Map}: {ex}");
                    Message = $"Simulation failed to load ({ex.Message}); running the stub";
                    return new StubSimulation(cfg);
                }
            };
        }

        /// <summary>The HP3 simulation (null for other sessions, stubs and clients).</summary>
        public Hp3Simulation Hp3Sim => Sim as Hp3Simulation;

        ISimulation LoadHp3(StubSimulation.Config cfg)
        {
            try
            {
                var t0 = Time.realtimeSinceStartupAsDouble;
                var sim = Hp3Simulation.Load(Level.Source.Game.Root, Options.Map, Options.Hp3GameState);
                Options.Hp3GameState = null;
                sim.SimError += m => Debug.LogWarning("[HP3] tick exception (degraded, play continues): " + m);
                Debug.Log($"[Game] HP3 {Options.Map} loaded in {(Time.realtimeSinceStartupAsDouble - t0) * 1000:0} ms");
                return sim;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Game] HP3 simulation failed to load {Options.Map}: {ex}");
                Message = $"HP3 simulation failed to load ({ex.Message}); running the stub";
                return new StubSimulation(cfg);
            }
        }

        /// <summary>The HP2 simulation (null for HP1 sessions, stubs and clients).</summary>
        public Hp2Simulation Hp2Sim => Sim as Hp2Simulation;
        /// <summary>HP2's simplified HUD (counters and subtitles; not the original's HUD drawing, which is not ported yet).</summary>
        public Hp2HudOverlay Hp2Hud { get; private set; }
        public Hp3HudOverlay Hp3Hud { get; private set; }
        /// <summary>HP3: UE2 particle emitters (H3.4), null for HP1/HP2.</summary>
        public Ue2EmitterPresenter Ue2Emitters { get; private set; }
        /// <summary>HP2's streamed Ogg music (level MusicTriggers / NewMusicTriggers, cut-scene PlayMusic).</summary>
        public Hp2StreamMusic Hp2Music { get; private set; }

        ISimulation LoadHp2(StubSimulation.Config cfg)
        {
            try
            {
                var t0 = Time.realtimeSinceStartupAsDouble;
                bool story = Options.Hp2Travel == null && Options.Hp2StoryValues;
                var travel = Options.Hp2Travel ?? (story ? Hp2Simulation.StoryTravelFor(Options.Map, Options.Hp2StoryState) : null);
                Options.Hp2Travel = null;
                // Only the first map of a level-select start gets the story values; later maps get the real travel.
                Options.Hp2StoryValues = false;
                var sim = Hp2Simulation.Load(Level.Source.Game.Root, Options.Map, travel, story ? Hp2Simulation.StorySpellsFor(Options.Map, Options.Hp2StoryState) : null);
                sim.LessonOneAttempt = S.LessonOneAttempt;
                // Experimental PvP duel (H2.11, not the original): the referee before the first tick.
                if (Options.Hp2Pvp && HP.Game.HP2.hgame.PvpDuel.IsArena(Options.Map)) HP.Game.HP2.hgame.PvpDuel.Enable(sim.World);
                Debug.Log($"[Game] HP2 {Options.Map} loaded in {(Time.realtimeSinceStartupAsDouble - t0) * 1000:0} ms" +
                          (travel != null && travel.TryGetValue("CurrentGameState", out var gs) ? $" (game state {gs})" : ""));
                return sim;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Game] HP2 simulation failed to load {Options.Map}: {ex}");
                Message = $"HP2 simulation failed to load ({ex.Message}); running the stub";
                return new StubSimulation(cfg);
            }
        }

        /// <summary>
        /// Not the original (robustness): HP2 port gaps degrade instead of crashing — a tick exception is logged once per
        /// message and play goes on; unported functions are inert stubs, each logged once when first reached.
        /// </summary>
        void WatchHp2(ISimulation sim)
        {
            if (!(sim is Hp2Simulation h)) return;
            h.SimError += m => Debug.LogWarning("[HP2] tick exception (degraded, play continues): " + m);
        }

        float _nextUnportedLog;

        void LogHp2Unported()
        {
            if (Sim is Hp3Simulation h3 && Time.unscaledTime >= _nextUnportedLog)
            {
                _nextUnportedLog = Time.unscaledTime + 5f;
                var n3 = h3.TakeNewUnported();
                if (n3.Count > 0) Debug.Log($"[HP3] {n3.Count} unported function(s) reached, inert: {string.Join(", ", n3.Count > 40 ? n3.GetRange(0, 40) : n3)}{(n3.Count > 40 ? ", …" : "")}");
                return;
            }
            if (!(Sim is Hp2Simulation h) || Time.unscaledTime < _nextUnportedLog) return;
            _nextUnportedLog = Time.unscaledTime + 5f;
            var n = h.TakeNewUnported();
            if (n.Count > 0) Debug.Log($"[HP2] {n.Count} unported function(s) reached, inert: {string.Join(", ", n.Count > 40 ? n.GetRange(0, 40) : n)}{(n.Count > 40 ? ", …" : "")}");
        }

        /// <summary>No graphics device (-nographics host): level data only, no lighting textures.</summary>
        static bool Headless => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        void JoinInitialPlayers()
        {
            if (Options.JoinKeyboardMouseDevices != null) Locals.Join(Options.JoinKeyboardMouseDevices, GameplayControls.KeyboardMouseScheme);
            else if (Options.AutoJoinKeyboard) Locals.JoinKeyboardMouse();
            if (Options.JoinGamepads != null) foreach (var g in Options.JoinGamepads) Locals.JoinGamepad(g);
            // Not the original (local co-op, owner 2026-11-12): the launcher's player count is seated whatever devices
            // exist; seats without a device get their Harry at once and wait for a gamepad (LocalPlayer.HasNoDevice).
            int reserved = Math.Min(Options.ReservedLocalPlayers, Options.MaxLocalPlayers);
            Locals.ReservedPlayers = reserved;
            while (Locals.Players.Count < reserved && Locals.JoinWithoutDevice() != null) { }
        }

        void OnClientConnected()
        {
            Message = "Connected to " + Options.Address;
            // Players who joined locally after the connection request was sent ask for their own slot.
            foreach (var p in Locals.Players)
                if (p.LocalIndex >= _approvalCount && p.Slot < 0) Net.RequestJoin(p.LocalIndex);
        }

        // ------------------------------------------------------------------------------------------ world

        void LoadWorld()
        {
            var src = Options.LoadLevel ? GameContentSource.For(Options.Game) : null;
            var cfg = new StubSimulation.Config();
            if (src != null)
            {
                try
                {
                    if (Options.IsHp3)
                    {
                        // H3.3: KW-UE2 level (BSP sections + rebuilt lightmaps, static meshes); the UE1 lighting modes do not apply.
                        Level = Ue2LevelBuilder.Build(src, Options.Map);
                        Level.transform.SetParent(transform, false);
                        var st = UnrealSpace.ToUnreal(Level.StartPosition);
                        cfg.StartX = st.X; cfg.StartY = st.Y; cfg.StartZ = st.Z; cfg.StartYaw = Level.StartRotation.Yaw;
                        SimConfig = cfg;
                        return;
                    }
                    Level = LevelBuilder.Build(src, Options.Map);
                    Level.transform.SetParent(transform, false);
                    // A headless host (-nographics) cannot create the lighting textures; it only needs the level data.
                    bool headless = Headless;
                    try { LightingController.Attach(Level, headless ? LightingMode.Unlit : S.Lighting); }
                    catch (Exception ex) { Debug.LogWarning($"[Game] lighting {S.Lighting} unavailable: {ex.Message}"); LightingController.Attach(Level, LightingMode.Unlit); }
                    // The placed player pawn (harry0) is replaced by the simulation's players.
                    foreach (var a in Level.Actors)
                        if (a.ClassChain != null && a.ClassChain.Contains("PlayerPawn")) a.gameObject.SetActive(false);
                    var start = UnrealSpace.ToUnreal(Level.StartPosition);
                    cfg.StartX = start.X;
                    cfg.StartY = start.Y;
                    cfg.StartZ = start.Z;
                    cfg.StartYaw = Level.StartRotation.Yaw;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[Game] {Options.Map}: {ex}");
                    Message = $"{Options.Map} failed to load: {ex.Message}";
                    if (Level != null) Level.Unload();
                    Level = null;
                }
            }
            if (Level == null)
            {
                // Placeholder floor (no game data): a 40 m grey plane at the stub's floor height.
                _floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
                _floor.name = "Placeholder floor";
                _floor.transform.SetParent(transform, false);
                _floor.transform.localScale = new Vector3(4, 1, 4);
                _floor.transform.position = UnrealSpace.ToUnity(0, 0, cfg.StartZ - cfg.CollisionHeight);
            }
            SimConfig = cfg;
        }

        /// <summary>Rebuilds the level presentation (masked-texture rule change); the simulation is untouched.</summary>
        public void RebuildLevel()
        {
            if (Level == null || Options.IsHp3) return;
            var src = Level.Source;
            Level.Unload();
            src.ClearUnityObjects();
            Presenter.Clear();
            Level = LevelBuilder.Build(src, Options.Map);
            Presenter.Level = Level;
            Level.transform.SetParent(transform, false);
            LightingController.Attach(Level, Headless ? LightingMode.Unlit : S.Lighting);
            foreach (var a in Level.Actors)
                if (a.ClassChain != null && a.ClassChain.Contains("PlayerPawn")) a.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------------------------------ slots / players

        int AllocateSlot(ulong owner, int localIndex)
        {
            int slot = Slots.Allocate(owner, localIndex);
            if (slot < 0) return -1;
            if (!Sim.AddPlayer(slot) && !Sim.HasPlayer(slot))
            {
                Slots.Release(slot);
                return -1;
            }
            if (owner != SlotTable.LocalOwner) _remote[slot] = new RemoteInputQueue();
            Runner.ResetInterpolation();
            return slot;
        }

        void ReleaseSlot(int slot)
        {
            if (slot < 0 || slot >= Slots.Capacity || Slots.IsFree(slot)) return;
            Slots.Release(slot);
            _remote.Remove(slot);
            _predSlots.Remove(slot);
            _predHost.Remove(slot);
            RemoteViews.Remove(slot);
            Sim?.RemovePlayer(slot);
            Runner?.ResetInterpolation();
        }

        void OnLocalJoined(LocalPlayer p)
        {
            p.View = PlayerView.Create($"View P{p.LocalIndex + 1}", _viewRoot);
            p.View.Poses = Poses;
            if (Role == NetRole.Client)
            {
                // The first players travel in the connection request; later ones ask the host.
                if (Net != null && Net.IsConnectedClient) Net.RequestJoin(p.LocalIndex);
            }
            else
            {
                p.Slot = AllocateSlot(SlotTable.LocalOwner, p.LocalIndex);
                if (p.Slot < 0) { Message = "No free player slot"; Locals.Leave(p); return; }
            }
            Relayout();
        }

        void OnLocalLeft(LocalPlayer p)
        {
            if (p.Slot >= 0)
            {
                if (Role == NetRole.Client)
                {
                    _clientHistory.Remove(p.Slot);
                    Net.SendLeave(p.Slot);
                }
                else ReleaseSlot(p.Slot);
            }
            if (_viewRts.TryGetValue(p, out var rt)) { rt.Release(); Destroy(rt); _viewRts.Remove(p); }
            if (p.View != null) Destroy(p.View.gameObject);
            p.View = null;
            Relayout();
        }

        void OnAssigned(AssignMessage m)
        {
            foreach (var p in Locals.Players) p.Slot = -1;
            foreach (var (li, slot) in m.Slots)
            {
                var p = Locals.Players.FirstOrDefault(x => x.LocalIndex == li);
                if (p != null) p.Slot = slot;
                else Net.SendLeave(slot); // The controller left while its assignment was in flight.
            }
            _viewSent = null;
            if (m.Refused) Message = "Join refused: " + m.Reason;
            // Local players the host could not seat leave again (total stays ≤ 3).
            foreach (var p in Locals.Players.ToList())
                if (p.Slot < 0 && m.Refused) Locals.Leave(p);
            Relayout();
        }

        /// <summary>Recomputes viewports (count, layout setting), the audio listener and HUD roots.</summary>
        public void Relayout()
        {
            var players = Locals.Players.OrderBy(p => p.LocalIndex).ToList();
            var rects = SplitscreenLayout.Rects(players.Count, S.SplitLayout, S.SplitLayout3);
            for (int i = 0; i < players.Count; i++)
            {
                var v = players[i].View;
                if (v == null) continue;
                // Not the original (co-op, owner 2026-11-13): during player 1's cut scene only the first view is drawn, full screen.
                bool shown = !SingleCutSceneView || i == 0;
                var rect = SingleCutSceneView && i == 0 ? new Rect(0, 0, 1, 1) : rects[i];
                v.Shown = shown;
                v.Camera.enabled = shown;
                v.SetViewport(Options.CaptureMode ? new Rect(0, 0, 1, 1) : rect);
                v.ViewportRect = rect;
                v.Slot = players[i].Slot;
                // Audio listener on player 1 (PLAN.md: option "average" later).
                var al = v.GetComponent<AudioListener>();
                if (i == 0 && al == null) v.gameObject.AddComponent<AudioListener>();
                else if (i > 0 && al != null) Destroy(al);
                if (i == 0 && Audio != null) Audio.Listener = v.transform;
                ApplyViewSettings(v, S);
                if (Options.CaptureMode) EnsureCaptureTarget(players[i]);
            }
            LayoutChanged?.Invoke();
        }

        // ------------------------------------------------------------------------------------------ ticking

        IReadOnlyList<PlayerInputFrame> GatherInputs(int tick)
        {
            for (int i = 0; i < _frames.Length; i++) _frames[i] = PlayerInputFrame.Neutral;
            foreach (var p in Locals.Players)
                if (p.Slot >= 0 && p.Slot < _frames.Length) _frames[p.Slot] = p.TakeFrame(MenuOpen);
            // M4.7: a predicting client's frames are keyed by the network tick they are meant for (this step makes NetTick + 1).
            foreach (var kv in _remote) _frames[kv.Key] = _predSlots.Contains(kv.Key) ? _predHost.Consume(kv.Key, _netTickBase + tick + 1) : kv.Value.Consume();
            if (Options.ScriptedInput != null)
                for (int s = 0; s < _frames.Length; s++)
                    if (Options.ScriptedInput(tick, s) is PlayerInputFrame f) _frames[s] = f;
            return _frames;
        }

        void OnTickCompleted(int tick)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (Audio != null) Audio.OnTick(Sim.Events);
            if (Hp2Music != null) { Hp2Music.Root = Level?.Source?.Game.Root; Hp2Music.Audio = Audio; Hp2Music.OnEvents(Sim.Events); }
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            // PERF round 2 (perf3, presentation only): HP2/HP3's HUD renderers only read the world: their slot queries share
            // one pawn scan (SimHost.BeginPawnCache). HP1's HUD runs HUD script and keeps the plain lookups.
            var hudHost = Hp2Sim?.Host ?? Hp3Sim?.Host;
            hudHost?.BeginPawnCache();
            try { Hud?.Render(this); }
            finally { hudHost?.EndPawnCache(); }
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            AfterTickFlow(tick);
            if (Role == NetRole.Host) HostTickCompleted();
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            Cost.Add(Runner, t1 - t0, t2 - t1, t3 - t2);
        }

        /// <summary>Per-tick cost of the session's own work beside the simulation step (host speed, M4.0 §3).</summary>
        public readonly SessionCost Cost = new SessionCost();

        void OnClientSnapshot(int tick, byte epoch, byte[] snapshot)
        {
            // Snapshots of another level/load (arriving before or after its level message) are not shown.
            if (epoch != _clientEpoch) { ClientSnapshotsOtherEpoch++; return; }
            long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                _mirrorRead.Clear();
                if (SnapshotSections.IsSectioned(snapshot))
                {
                    // PERF round 3: the actor section is decoded in place (the snapshot buffer is reused, NetSession); only
                    // the presentation sections, which Remote keeps, are copied out.
                    var ranges = SnapshotSections.Ranges(snapshot);
                    if (ranges.Length > 0) ActorStateCodec.Decode(snapshot, ranges[0].offset, ranges[0].count, _mirrorRead);
                    Remote.Store(tick, SnapshotSections.SplitFrom(snapshot, 1, ranges), 1);
                }
                else ActorStateCodec.Decode(snapshot, _mirrorRead);
                ClientPoses.Buffer.Add(tick, _mirrorRead);
                PredictionSnapshot(tick, _mirrorRead);
            }
            catch (Exception ex) { Debug.LogWarning($"[Game] snapshot {tick}: {ex.Message}"); }
            Cost.AddClientSnapshot(System.Diagnostics.Stopwatch.GetTimestamp() - c0);
        }

        void Update()
        {
            Cost.AddFrame(Presenter != null ? Presenter.LastPresentMs : 0);   // PERF (backlog1): the previous frame's presentation
            if (Locals != null && Locals.MenuPressed() && !MenuOpen) MenuRequested?.Invoke();
            // Not the original (modern controls, owner 2026-11-13): mouse look locks the cursor in the focused window only
            // (never in automation; ModernCursor).
            ModernCursor.Update(Locals != null && Locals.Modern.Enabled, Level != null && Sim != null || Role == NetRole.Client,
                Locals != null && Locals.Players.Exists(p => p.IsKeyboardMouse), MenuOpen || Options.CaptureMode || Headless
                // Owner feedback L49: HP2's vendor bar is answered with the mouse (the original shows the Windows cursor).
                || Hp2HudRenderer.VendorBarUp(Sim));
            UpdateFlow();
            LogHp2Unported();
            UpdateCutSceneView();
            // TriggerLight & co.: the faithful lightmap layers follow the simulation's LightBrightness (host/offline;
            // online clients read it from the host's presentation frame).
            if (HPSim != null && Level != null && Role != NetRole.Client) FaithfulLighting.ApplyScriptLights(Level, HPSim.LightBrightnessOf);
            if (Hp3Sim is Hp3Simulation hp3 && Level != null)
                Level.Ue2Resources?.PresentMaterialSwitches(hp3.World.MaterialSwitchStates, hp3.World.MaterialSwitchRevision);
            UpdateSkyZones();
            if (Role != NetRole.Client) { UpdateCutSceneSkip(); return; }
            if (UpdateClientLoading()) return;
            double now = Time.unscaledTimeAsDouble;
            double dt = double.IsNaN(_lastClientTime) ? 0 : now - _lastClientTime;
            _lastClientTime = now;
            long p0 = System.Diagnostics.Stopwatch.GetTimestamp();
            ClientPoses.Update(dt);
            Cost.AddClientPose(System.Diagnostics.Stopwatch.GetTimestamp() - p0);
            UpdatePredictionSetup();
            if (Prediction != null && Prediction.Seeded)
            {
                // M4.7: own Harrys predicted this frame and drawn at the predicted present over the interpolated host states.
                PredictedClientTicks(dt);
                Prediction.Overlay(ClientPoses.Current, _clientClock.Alpha, (float)dt);
            }
            else
            {
                _clientClock.Speed = 1.0;
                int n = _clientClock.Advance(dt);
                for (int i = 0; i < n; i++) ClientSendTick();
            }
            UpdateClientPresentation();
        }

        /// <summary>
        /// Sky zone (PF_FakeBackdrop surfaces show the SkyZoneInfo zone seen from its location with the view's rotation,
        /// SkyZoneRig): one rig per local player view, re-attached when the level changes. Headless hosts draw nothing.
        /// </summary>
        void UpdateSkyZones()
        {
            if (Locals == null || Headless) return; // H3.3: HP3 too (Ue2LevelBuilder sets the SkyZone, backdrop sections use UE1Backdrop)
            foreach (var p in Locals.Players)
            {
                var cam = p.View != null ? p.View.Camera : null;
                if (cam == null) continue;
                var rig = cam.GetComponent<SkyZoneRig>();
                var mirror = cam.GetComponent<MirrorRig>();
                if (Level == null) { if (rig != null) rig.Detach(); if (mirror != null) mirror.Detach(); continue; }
                if (rig == null || rig.Level != Level || rig.Sky == null) SkyZoneRig.Attach(cam, Level);
                // HP2 mirrors (owner feedback L13; LevelBuilder.BuildMirrors).
                if (mirror == null ? Level.Mirrors.Count > 0 : mirror.Level != Level || mirror.Reflection == null) MirrorRig.Attach(cam, Level);
            }
        }

        /// <summary>Raised when a player presses Menu with no menu open.</summary>
        public event Action MenuRequested;

        void ClientSendTick()
        {
            if (_clientEpoch < 0) return;
            var slots = new List<InputMessage.SlotFrames>();
            foreach (var p in Locals.Players)
            {
                var f = p.TakeFrame(MenuOpen);
                if (p.Slot < 0) continue;
                if (!_clientHistory.TryGetValue(p.Slot, out var hist)) _clientHistory[p.Slot] = hist = new List<PlayerInputFrame>();
                _clientSeq.TryGetValue(p.Slot, out int seq);
                hist.Add(f);
                if (hist.Count > NetProtocol.InputRedundancy) hist.RemoveAt(0);
                _clientSeq[p.Slot] = seq + 1;
                slots.Add(new InputMessage.SlotFrames { Slot = p.Slot, FirstSequence = seq + 1 - hist.Count, Frames = hist.ToArray() });
            }
            Net.SendInput(new InputMessage { Slots = slots.ToArray() });
        }

        // ------------------------------------------------------------------------------------------ settings

        void OnSettingsChanged(GameSettings s)
        {
            if (Level != null && Level.Source != null && MaterialLibrary.Masking != _builtMasking) { _builtMasking = MaterialLibrary.Masking; RebuildLevel(); }
            ApplySessionSettings(s);
        }

        MaskingRule _builtMasking = MaterialLibrary.Masking;

        void ApplySessionSettings(GameSettings s)
        {
            _builtMasking = MaterialLibrary.Masking;
            if (Runner != null) Runner.GameSpeed = CutSceneSkipping ? 0f : s.GameSpeed; // GameSession.Skip: the sequence skip steps the simulation itself
            // Not the original (owner's option): host-only; clients do not simulate, so the host's value rules online.
            if (HPSim != null && Role != NetRole.Client) HPSim.LessonOneAttempt = s.LessonOneAttempt;
            if (Hp2Sim != null) Hp2Sim.LessonOneAttempt = s.LessonOneAttempt; // HP2 World option hp2.lesson.oneAttempt
            _viewSent = null; // subtitles may have changed: report the views again
            if (Hud != null) { Hud.DialogText = s.Subtitles; Hud.ModernSubtitles = s.ModernSubtitles; Hud.SpeakerNames = s.SubtitleSpeakers ? Speakers : null; }
            ApplyHp2Models(s.Hp1Pc.Hp2CharacterModels);
            ApplyHp2SpellVoices(s.Hp1Pc.Hp2SpellVoices);
            if (Hp2Music != null) Hp2Music.BasiliskFinalMusic = s.Hp2Pc.BasiliskFinalMusic;   // Not the original (FB1119 L74; songs started from now)
            if (Audio != null) { Audio.Master = s.MasterVolume; Audio.Effects = s.EffectsVolume; Audio.Voice = s.VoiceVolume; Audio.MusicVolume = s.MusicVolume; }
            if (Locals != null) Locals.SetBindings(Section(s).Controls); // U2: this game's bindings, per local player
            if (Locals != null)
            {
                // Not the original (modern controls, owner 2026-11-13): this machine's players' control scheme (U2: per game).
                Locals.Modern.Enabled = Section(s).ModernControls;
                Locals.Modern.MouseScale = s.MouseLookSensitivity;
                Locals.Modern.InvertLook = s.InvertLook;
            }
            var lc = Level != null ? Level.GetComponent<LightingController>() : null;
            if (lc != null && !Headless && lc.Mode != s.Lighting) lc.SetMode(s.Lighting);
            if (Locals != null) Relayout();
        }

        // Not the original (owner feedback L16): speaker names for the modern subtitles.
        DialogSpeakers _speakers;
        bool _speakersLoaded;
        /// <summary>The running game's dialogue speakers (DialogSpeakers; null when the dialogue files are missing).</summary>
        public DialogSpeakers Speakers
        {
            get
            {
                if (!_speakersLoaded && Level != null && Level.Source != null)
                {
                    _speakersLoaded = true;
                    try { _speakers = DialogSpeakers.Load(Level.Source.Game); }
                    catch (Exception ex) { Debug.LogWarning("[Session] dialogue speakers: " + ex.Message); }
                }
                return _speakers;
            }
        }

        // Not the original (experimental option "HP2 character models", owner 2026-11-13; docs/specs/hp2-models-in-hp1.md).
        /// <summary>
        /// HP1 only: every character with an HP2 counterpart drawn with HP2's model and animations (ActorPresenter.Hp2Models,
        /// Hp2Characters) and the speaker's mouth moved by an envelope derived from the voice (SimAudio.DerivedMouthOwner →
        /// DerivedMouthOwner below). Without the HP2 install the option does nothing.
        /// </summary>
        void ApplyHp2Models(bool on)
        {
            if (Presenter == null || Options == null || Options.IsHp2 || Options.IsHp3) return;
            var hp2 = on ? GameContentSource.SharedHp2 : null;
            if (on && hp2 == null) Debug.LogWarning("[Session] HP2 character models: the HP2 install (work\\hp2\\install) is not present");
            Presenter.Hp2Models = hp2;
            if (Audio == null) return;
            if (hp2 != null)
            {
                Presenter.MouthSource = Audio.ReadMouths;
                Audio.DerivedMouthOwner = DerivedMouthOwner;
            }
            else
            {
                Presenter.MouthSource = null;
                Audio.DerivedMouthOwner = null;
            }
        }

        // Not the original (experimental option "HP2 spell voice lines", owner 2026-11-19; docs/specs/hp2-models-in-hp1.md §11).
        /// <summary>
        /// HP1 only: the spoken incantations of the spells HP2 also has are played with HP2's lines (SimAudio.SwapSpellVoice,
        /// Hp2SpellVoices), on the caster. Without the HP2 install the option does nothing.
        /// </summary>
        void ApplyHp2SpellVoices(bool on)
        {
            if (Audio == null || Options == null || Options.IsHp2 || Options.IsHp3) return;
            var hp2 = on ? GameContentSource.SharedHp2 : null;
            if (on && hp2 == null) Debug.LogWarning("[Session] HP2 spell voice lines: the HP2 install (work\\hp2\\install) is not present");
            if (Audio.Hp2VoiceContent == hp2) return;
            Audio.Hp2VoiceContent = hp2;
            Audio.SpellCaster = hp2 != null ? SpellCaster : (Func<int, int>)null;
            Audio.PrefetchSpellVoices();
        }

        /// <summary>
        /// Not the original (HP2 spell voice lines): the pawn that cast the spell actor <paramref name="spellId"/> (spell →
        /// wand → Harry: the first Pawn up its Owner chain); 0 when unknown (no world, e.g. an online client).
        /// </summary>
        int SpellCaster(int spellId)
        {
            var w = HPSim?.World;
            if (w == null || spellId <= 0) return 0;
            foreach (var a in w.Actors)
            {
                if (a == null || a.ActorId != spellId) continue;
                int depth = 0;
                for (var o = a.Owner; o != null && depth++ < 8; o = o.Owner)
                    if (o is HP.Sim.Engine.Pawn) return o.ActorId;
                return 0;
            }
            return 0;
        }

        /// <summary>
        /// Not the original (HP2-models option): whose HP2 mouth moves with a voice playing on <paramref name="actorId"/>.
        /// Dialogue/emote lines (AllDialog, AllEmote): the speaker their ID names (DialogSpeakers, L16) — that actor when it is
        /// drawn as the speaker, else the nearest drawn character of that name (HP1 plays every line on Harry). Harry's own
        /// voice sounds (HPSounds.HAR_emotes.*, Har_inc.* incantations): the actor that plays them (co-op Ron/Hermione are
        /// Harry pawns and grunt with Harry's voice). 0: no mouth.
        /// </summary>
        readonly Dictionary<string, int> _mouthPicks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int DerivedMouthOwner(int actorId, string sound)
        {
            if (string.IsNullOrEmpty(sound) || Presenter == null) return 0;
            int dot = sound.IndexOf('.');
            if (dot <= 0) return 0;
            string pkg = sound.Substring(0, dot);
            if (pkg.Equals("AllDialog", StringComparison.OrdinalIgnoreCase) || pkg.Equals("AllEmote", StringComparison.OrdinalIgnoreCase))
            {
                // Pair lines (Fred & George …): the one the sim shows talking; the pick is kept for the line (per sound).
                var who = Speakers?.MouthSpeakersOf(sound.Substring(dot + 1));
                if (who == null) return 0;
                string key = actorId + ":" + sound;
                _mouthPicks.TryGetValue(key, out int prev);
                int pick = Presenter.Hp2SpeakerActor(who, actorId, prev);
                if (_mouthPicks.Count > 64) _mouthPicks.Clear();
                _mouthPicks[key] = pick;
                return pick;
            }
            foreach (var part in sound.Split('.'))
                if (part.Equals("HAR_emotes", StringComparison.OrdinalIgnoreCase) || part.Equals("Har_inc", StringComparison.OrdinalIgnoreCase))
                    return Presenter.Hp2CharacterOf(actorId) != null ? actorId : 0;
            return 0;
        }

        void ApplyViewSettings(PlayerView v, GameSettings s)
        {
            v.FovAngle = s.FieldOfView;
            v.Aspect = s.Aspect;
            v.ShoulderDistance = Section(s).ShoulderDistance;
            v.ApplyAntiAliasing(s.AntiAliasing, s.Bloom);
        }

        // ------------------------------------------------------------------------------------------ capture (batch screenshots)

        void EnsureCaptureTarget(LocalPlayer p)
        {
            var r = p.View.ViewportRect;
            int w = Mathf.Max(16, Mathf.RoundToInt(r.width * Options.CaptureWidth));
            int h = Mathf.Max(16, Mathf.RoundToInt(r.height * Options.CaptureHeight));
            if (_viewRts.TryGetValue(p, out var rt) && rt.width == w && rt.height == h) return;
            if (rt != null) { p.View.Camera.targetTexture = null; rt.Release(); Destroy(rt); }
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = $"P{p.LocalIndex + 1} view" };
            rt.Create();
            _viewRts[p] = rt;
            p.View.Camera.targetTexture = rt;
        }

        /// <summary>CaptureMode: composes the player views at their viewport rects (plus <paramref name="ui"/> on top) into a PNG.</summary>
        public byte[] CapturePng(RenderTexture ui = null)
        {
            int W = Options.CaptureWidth, H = Options.CaptureHeight;
            var outTex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
            foreach (var p in Locals.Players)
            {
                if (p.View == null || !p.View.Shown || !_viewRts.TryGetValue(p, out var rt)) continue;
                var t = ReadBack(rt);
                var src = t.GetPixels32();
                var r = p.View.ViewportRect;
                int x0 = Mathf.RoundToInt(r.x * W), y0 = Mathf.RoundToInt(r.y * H);
                for (int y = 0; y < t.height && y0 + y < H; y++)
                    for (int x = 0; x < t.width && x0 + x < W; x++)
                        px[(y0 + y) * W + x0 + x] = src[y * t.width + x];
                Destroy(t);
            }
            if (ui != null)
            {
                var t = ReadBack(ui);
                var b = t.GetPixels32();
                if (t.width == W && t.height == H)
                    for (int i = 0; i < px.Length; i++)
                    {
                        int al = b[i].a;
                        px[i].r = (byte)((b[i].r * al + px[i].r * (255 - al)) / 255);
                        px[i].g = (byte)((b[i].g * al + px[i].g * (255 - al)) / 255);
                        px[i].b = (byte)((b[i].b * al + px[i].b * (255 - al)) / 255);
                    }
                Destroy(t);
            }
            // H3.26: a screen is opaque. The view targets keep the alpha the scene's shaders wrote (HP3's skinned characters
            // write ≈0.1), and the PNG kept it: over the black credits page (or a fade) those pixels are black with a low
            // alpha, which image viewers show as their light background — the "figures through the credits" of H3.25.
            for (int i = 0; i < px.Length; i++) px[i].a = 255;
            outTex.SetPixels32(px);
            var png = outTex.EncodeToPNG();
            Destroy(outTex);
            return png;
        }

        static Texture2D ReadBack(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, tmp);
            RenderTexture.active = tmp;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(tmp);
            return t;
        }

        // ------------------------------------------------------------------------------------------ teardown

        public void End()
        {
            if (this != null) Destroy(gameObject);
        }

        bool _netReleased;

        /// <summary>
        /// Lets go of the network link: an own link is stopped; a lobby's link (SessionOptions.Net) gets back everything
        /// this session hooked, and a client gives up its player slots. NetLobby calls this before it destroys the session
        /// (Destroy is deferred to the end of the frame); OnDestroy calls it otherwise.
        /// </summary>
        public void ReleaseNet()
        {
            if (_netReleased) return;
            _netReleased = true;
            if (Net != null)
            {
                if (_ownsNet) Net.Stop();
                else
                {
                    // The lobby keeps the link: hand back everything this session hooked.
                    Net.ClientAssigned -= OnAssigned;
                    Net.ClientSnapshot -= OnClientSnapshot;
                    Net.ClientEvents -= OnClientEvents;
                    Net.ClientLevel -= OnClientLevel;
                    Net.Disconnected -= OnClientDisconnected;
                    Net.Connected -= OnClientConnected;
                    Net.ClientSeed -= OnClientSeed;
                    Net.ClientSet -= OnClientSet;
                    if (Role == NetRole.Client && Locals != null)
                        foreach (var p in Locals.Players) if (p.Slot >= 0) Net.SendLeave(p.Slot);
                    Net.HostFreeSlots = null; Net.HostAllocate = null; Net.HostRelease = null; Net.HostClientLeft = null;
                    Net.HostOwns = null; Net.HostInput = null; Net.HostClientJoined = null; Net.HostView = null; Net.HostSeedRequest = null;
                    if (Role == NetRole.Host) Net.ClearSeeds();
                }
            }
        }

        /// <summary>
        /// H3.CHK round 3: <see cref="MovieTextures.Occluded"/> — true when no local view has a line of sight (the level's
        /// BSP, HP.Sim BspModel.LineCheck: static geometry only) from its camera to the renderer's bounds centre.
        /// **Not the original (labelled):** UE2's renderer draws an actor in the zones and BSP leaves visible from the view
        /// (portals, leaf visibility); a line of sight to the centre approximates that (a user seen only at its edge counts
        /// as hidden, one seen through a gap counts as drawn).
        /// </summary>
        bool MovieUserOccluded(Renderer r)
        {
            var model = Hp3Sim?.World?.Model;
            if (model == null || r == null) return false;
            var c = UnrealSpace.ToUnreal(r.bounds.center);
            var end = new HP.Sim.Vector(c.X, c.Y, c.Z);
            bool anyView = false;
            foreach (var p in Locals.Players)
            {
                var cam = p.View != null ? p.View.Camera : null;
                if (cam == null || !cam.isActiveAndEnabled) continue;
                anyView = true;
                var s = UnrealSpace.ToUnreal(cam.transform.position);
                var hit = HP.Sim.Collision.CheckResult.NoHit;
                if (model.LineCheck(ref hit, null, end, new HP.Sim.Vector(s.X, s.Y, s.Z), HP.Sim.Vector.Zero, 0)) return false;
            }
            return anyView;
        }

        void OnDestroy()
        {
            if (MovieTextures.Occluded != null && ReferenceEquals(MovieTextures.Occluded.Target, this)) MovieTextures.Occluded = null;
            ModernCursor.Release();
            if (SettingsService.Instance != null) SettingsService.Instance.Changed -= OnSettingsChanged;
            ReleaseNet();
            // L10: the cameras let go of their capture targets before those are released (no camera keeps a released RT).
            foreach (var kv in _viewRts)
            {
                if (kv.Key?.View != null && kv.Key.View.Camera != null && kv.Key.View.Camera.targetTexture == kv.Value) kv.Key.View.Camera.targetTexture = null;
                if (kv.Value != null) { if (RenderTexture.active == kv.Value) RenderTexture.active = null; kv.Value.Release(); Destroy(kv.Value); }
            }
            _viewRts.Clear();
            if (Level != null) { Level.ReleaseResources(); Level.Source?.ClearUnityObjects(); }
        }
    }
}
