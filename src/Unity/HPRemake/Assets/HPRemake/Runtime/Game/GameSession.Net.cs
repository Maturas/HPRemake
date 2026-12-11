using System;
using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Online presentation (M3 unity2 item 1). The simulation runs on the host only; a client draws the host's actor
    /// states and, since this round, everything else presentation needs, so a windowed client sees and hears what the
    /// host's player 2 would:
    ///
    /// • **Snapshot sections** (unreliable, delta-coded per section against the client's acknowledged snapshot): actor
    ///   states, then a <see cref="PresentationFrame"/> — per-slot music state, screen flash/fade, cut-scene flag and pawn
    ///   state; ambient sound sources; blob shadows; ParticleFX descriptors (the client runs HP.Fx itself, as the host's
    ///   presentation does); and the HUD canvases the host's HUD script drew for every remote player's view (subtitles are
    ///   part of the HUD). Decision: HUD as drawn canvases, not HUD inputs — the HUD script reads half the game state
    ///   (pawn counters, cut-scene dialog, timers, Localize) and has per-view render state; shipping its output keeps the
    ///   client free of game code and exact by construction. Alternative: run HPHud on the client over replicated
    ///   fields (smaller, but needs the full HUD-visible state replicated; left for an M4 client that simulates).
    /// • **Events** (reliable, in order): the tick's PlaySound/StopSound/PlayMusic events and the HUD interface sounds of
    ///   remote views; the client plays them when its interpolated render clock reaches their tick.
    /// • **Level message** (reliable, same channel as the events): map + epoch on connect and after every level change or
    ///   load; the client rebuilds the level when the map differs and ignores snapshots/events of other epochs. Network
    ///   ticks are monotonic across epochs (<see cref="NetTick"/>), so delta baselines never become ambiguous.
    /// • **View message** (client → host, reliable): each remote view's canvas width and subtitle setting.
    /// </summary>
    public sealed partial class GameSession
    {
        // ================================================================================================ host

        /// <summary>Host: canvas size / subtitles per remotely owned slot (from the clients' view messages).</summary>
        public readonly Dictionary<int, ViewMessage.View> RemoteViews = new Dictionary<int, ViewMessage.View>();
        byte _epoch;
        int _netTickBase;
        int _lastNetTick = -1;
        readonly PresentationFrame _hostFrame = new PresentationFrame();
        readonly List<SimEvent> _netEvents = new List<SimEvent>();

        /// <summary>Host: the network tick (monotonic across level changes and loads; snapshots and events carry it).</summary>
        public int NetTick => _netTickBase + (Sim?.Tick ?? 0);
        /// <summary>Host: presentation epoch (incremented by every level change and load).</summary>
        public byte NetEpoch => _epoch;
        /// <summary>Host: event messages sent (tests, status log).</summary>
        public int EventMessagesSent { get; private set; }

        /// <summary>Slots owned by online clients (host).</summary>
        public IEnumerable<int> RemoteSlots()
        {
            if (Role != NetRole.Host || Slots == null) yield break;
            for (int s = 0; s < Slots.Capacity; s++)
                if (!Slots.IsFree(s) && Slots.Owner(s) != SlotTable.LocalOwner) yield return s;
        }

        LevelMessage CurrentLevelMessage(bool checkpoint = false) => new LevelMessage
        {
            Epoch = _epoch, Map = Options.Map, FirstTick = NetTick, CheckpointReload = checkpoint,
        };

        void SyncJoiningClient(ulong client)
        {
            var level = CurrentLevelMessage();
            Net.SendLevel(level, client);
            SendActiveStreamTracks(level, client);
        }

        void SendActiveStreamTracks(LevelMessage level, ulong? client = null)
        {
            if (Hp2Music == null || Net.ConnectedClients == 0) return;
            var tracks = new List<SimEvent>();
            Hp2Music.ReadJoiningTracks(tracks);
            if (tracks.Count > 0) Net.SendEvents(level.FirstTick, level.Epoch, tracks, client);
        }

        /// <summary>A level change or load restarted the simulation's tick: new epoch, clients told.</summary>
        void BeginNetEpoch(bool checkpoint = false)
        {
            if (Role == NetRole.Client || Sim == null) return;
            if (checkpoint) ShowCheckpointNotice();
            _epoch++;
            _netTickBase = _lastNetTick + 1 - Sim.Tick;
            _lastNetTick = NetTick;
            if (Role == NetRole.Host)
            {
                foreach (var queue in _remote.Values) queue.Clear();
                HostResetPrediction();
                Net.BeginEpoch(_epoch);
                var level = CurrentLevelMessage(checkpoint);
                Net.SendLevel(level);
                SendActiveStreamTracks(level);
                _snapshotDue = true;
            }
        }

        bool _snapshotDue;

        /// <summary>Host, after every tick: the tick's events go out now (reliable, every tick); the snapshot once per frame.</summary>
        void HostTickCompleted()
        {
            _lastNetTick = NetTick;
            if (Net.ConnectedClients == 0) { Hud?.RemoteSounds.Clear(); return; }
            _netEvents.Clear();
            foreach (var e in Sim.Events) if (EventsMessage.Forwarded(e.Type)) _netEvents.Add(e);
            if (Hud != null) _netEvents.AddRange(Hud.RemoteSounds);
            if (_netEvents.Count > 0) { Net.SendEvents(_lastNetTick, _epoch, _netEvents); EventMessagesSent++; }
            _snapshotDue = true;
        }

        /// <summary>
        /// Host: one snapshot per rendered frame, of the frame's last tick (decision: the client interpolates between
        /// whatever ticks arrive, and per-tick snapshots made a slow host send several 40 KB deltas per frame, so acks fell
        /// behind the delta history and every snapshot went out whole — the two-window test choked at 3 fps).
        /// </summary>
        void LateUpdate()
        {
            if (!_snapshotDue) return;
            _snapshotDue = false;
            if (Role == NetRole.Host && Net.ConnectedClients > 0 && Sim != null && Runner != null)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                BroadcastSnapshot();
                Cost.AddBroadcast(System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            }
        }

        readonly ByteWriter _actorWriter = new ByteWriter(1 << 16);

        void BroadcastSnapshot()
        {
            int nt = NetTick;
            // PERF (backlog1): the actor section is written into a reused writer and copied once, into the joined blob.
            long t0 = PerfDetail.Now();
            _actorWriter.Clear();
            ActorStateCodec.Encode(nt, Runner.CurrentStates, _actorWriter);
            PerfDetail.Add(PerfDetail.BcActors, t0);
            t0 = PerfDetail.Now();
            CapturePresentation(_hostFrame);
            long tc = PerfDetail.Now();
            var pres = PresentationCodec.Encode(_hostFrame);
            PerfDetail.Add(PerfDetail.CapEncode, tc);
            PerfDetail.Add(PerfDetail.BcPres, t0);
            t0 = PerfDetail.Now();
            // PERF round 2: the joined snapshot refills the buffer the snapshot history drops for this tick (no ~250 KB
            // allocation per frame); the buffer may be longer than the snapshot (readers go by its section header).
            var blob = Net.TakeHostSnapshotBuffer(nt);
            LastBroadcastBytes = SnapshotSections.JoinInto(ref blob, _actorWriter.Buffer, _actorWriter.Length, pres);
            PerfDetail.Add(PerfDetail.BcJoin, t0);
            t0 = PerfDetail.Now();
            UpdateHostPredictionFlag();
            Net.BroadcastSnapshot(nt, blob, _epoch);
            PerfDetail.Add(PerfDetail.BcNet, t0);
            t0 = PerfDetail.Now();
            BroadcastPredictionSets(nt);
            PerfDetail.Add(PerfDetail.BcPred, t0);
        }

        readonly List<string> _lightNames = new List<string>();

        /// <summary>The presentation state of the current tick (read-only queries of the simulation).</summary>
        public void CapturePresentation(PresentationFrame f)
        {
            // PERF round 2 (perf3, presentation only): the capture only reads the world; the slot queries below share one
            // scan for the players' pawns (SimHost.BeginPawnCache) instead of ~20 scans of every actor.
            var pawnHost = HPSim?.Host ?? Hp2Sim?.Host ?? Hp3Sim?.Host;
            pawnHost?.BeginPawnCache();
            try { CapturePresentationNow(f); }
            finally { pawnHost?.EndPawnCache(); }
        }

        void CapturePresentationNow(PresentationFrame f)
        {
            long tc = PerfDetail.Now();
            f.Clear();
            var ps = Sim as IPresentationSource;
            var hp = Sim as HPSimulation;
            var hp3 = Hp3Sim;
            if (hp3 != null)
            {
                f.HasHp3View = true;
                f.Hp3CutSceneSlot = SharedCutSceneSlot();
                f.Hp3DementorSlot = DementorPlayerSlot();
                f.Hp3CreatureSlot = CreatureSlot();
                hp3.ReadCastChannels(f.Hp3CastChannels);
                hp3.ReadBoneTurns(f.Hp3BoneTurns);
                hp3.ReadEmitters(f.Hp3Emitters);
                f.Hp3MaterialRevision = hp3.World.MaterialSwitchRevision;
                foreach (var state in hp3.World.MaterialSwitchStates)
                    f.Hp3MaterialSwitches.Add(state.Key, state.Value);
            }
            bool p1Only = ps != null && ps.InPlayer1OnlySection();
            for (int s = 0; s < PresentationFrame.MaxSlots && s < Sim.MaxPlayers; s++)
            {
                if (!Sim.HasPlayer(s)) continue;
                var sp = new SlotPresentation { Present = true, Player1Only = p1Only };
                if (ps != null)
                {
                    sp.HasMusic = ps.TryReadMusic(s, out sp.Music);
                    sp.HasFlash = ps.TryReadViewFlash(s, out sp.FlashR, out sp.FlashG, out sp.FlashB, out sp.FlashW);
                    sp.CutScene = ps.InCutScene(s);
                }
                sp.PawnState = hp?.PawnState(s) ?? (Hp2Sim?.Host ?? Hp3Sim?.Host)?.PawnOf(s)?.GetStateName().ToString();
                sp.Subtitle = hp?.ReadSubtitle(s) ?? Hp2Sim?.ReadSubtitle(s) ?? hp3?.ReadSubtitle(s);
                if (hp3 != null)
                {
                    float fov = hp3.ReadFov(s, out bool scripted);
                    if (scripted) sp.ScriptFov = fov;
                }
                sp.WaitingForParty = WaitingForParty(s);
                f.Slots[s] = sp;
            }
            PerfDetail.Add(PerfDetail.CapSlots, tc);
            tc = PerfDetail.Now();
            ps?.ReadAmbientSounds(f.Ambient);
            if (hp != null && Level != null)
            {
                _lightNames.Clear();
                FaithfulLighting.ScriptLightNames(Level, _lightNames);
                foreach (var n in _lightNames)
                {
                    float b = hp.LightBrightnessOf(n);
                    if (b >= 0) f.Lights.Add((n, (byte)b));
                }
            }
            PerfDetail.Add(PerfDetail.CapAmbient, tc);
            tc = PerfDetail.Now();
            if (Sim is IFxFeed fx)
            {
                fx.ReadParticleSystems(f.Particles);
                fx.ReadShadows(f.Shadows);
            }
            PerfDetail.Add(PerfDetail.CapParticles, tc);
            tc = PerfDetail.Now();
            if (Hud != null)
                foreach (int slot in RemoteSlots())
                {
                    if (slot >= PresentationFrame.MaxSlots) continue;
                    f.Hud[slot] = Hud.FrameOf(slot);
                    f.FollowHud[slot] = Hud.FollowFrameOf(slot);
                }
            PerfDetail.Add(PerfDetail.CapHud, tc);
        }

        // ================================================================================================ client

        int _clientEpoch = -1;
        readonly List<(int tick, List<SimEvent> events)> _eventQueue = new List<(int, List<SimEvent>)>();
        readonly List<SimEvent> _playNow = new List<SimEvent>();
        readonly List<int> _localSlots = new List<int>();
        int _hudVersion = -1;
        string _viewSent;

        /// <summary>Client: snapshots ignored because they belong to another level/load (tests).</summary>
        public int ClientSnapshotsOtherEpoch { get; private set; }
        /// <summary>Client: sound events played / HUD sounds played (tests, status log).</summary>
        public int ClientEventsPlayed { get; private set; }
        public int ClientHudSoundsPlayed { get; private set; }
        /// <summary>Client: level messages received.</summary>
        public int ClientLevelMessages { get; private set; }
        /// <summary>Client: the epoch shown (−1 before the host's first level message).</summary>
        public int ClientEpoch => _clientEpoch;

        void OnClientEvents(int tick, byte epoch, List<SimEvent> events)
        {
            if (epoch != _clientEpoch) return;
            _eventQueue.Add((tick, events));
        }

        void OnClientLevel(LevelMessage m)
        {
            ClientLevelMessages++;
            if (m.Epoch == _clientEpoch) return;
            bool newMap = !string.IsNullOrEmpty(m.Map) && !string.Equals(m.Map, Options.Map, StringComparison.OrdinalIgnoreCase);
            if (m.CheckpointReload) ShowCheckpointNotice();
            _clientEpoch = m.Epoch;
            DropPrediction();
            _clientHistory.Clear();
            _clientClock.Reset();
            _lastClientTime = double.NaN;
            ClientPoses.Current.Clear();
            ClientPoses.Buffer.Clear();
            Remote.Reset();
            if (Options.IsHp3) Level?.Ue2Resources?.PresentMaterialSwitches(Remote.Current.Hp3MaterialSwitches, -1);
            _eventQueue.Clear();
            _clientPendingLevel = null;
            LoadingTravel = null;
            _hudVersion = -1;
            Hud?.Clear();
            Hp2Music?.StopAll();
            if (newMap && LoadingFrame)
            {
                // The host's UGameEngine::Browse paints one more frame of the old level with "LOADING" before it loads;
                // the client does the same: the last picture stays (poses and presentation are not advanced) with the
                // loading message, and the level is built after LoadingFrames rendered frames (UpdateClientLoading).
                // Snapshots and events of the new epoch keep buffering meanwhile.
                Audio?.StopAll();
                _clientPendingLevel = (m.Map, m.FirstTick);
                _loadingShown = 0;
                LoadingTravel = m.Map;
            }
            else if (newMap) ClientSwitchLevel(m.Map, m.FirstTick);
            else
            {
                Presenter.ResetForRestore();
                Particles?.Clear();
                Audio?.StopAll();
            }
        }

        (string map, int tick)? _clientPendingLevel;
        /// <summary>Client: rendered frames that showed the loading picture before a level change (tests).</summary>
        public int ClientLoadingFramesShown { get; private set; }

        /// <summary>Client: true while the loading frame is shown (the caller skips this frame's presentation update).</summary>
        bool UpdateClientLoading()
        {
            if (_clientPendingLevel == null) return false;
            if (_loadingShown < LoadingFrames) { _loadingShown++; ClientLoadingFramesShown++; return true; }
            var (map, tick) = _clientPendingLevel.Value;
            _clientPendingLevel = null;
            ClientSwitchLevel(map, tick);
            LoadingTravel = null;
            _lastClientTime = double.NaN;
            return false;
        }

        /// <summary>Client: shows the host's new level (no simulation here: level visuals and presenters only).</summary>
        void ClientSwitchLevel(string map, int tick)
        {
            string from = Options.Map;
            if (Audio != null) { Audio.Music.Stop(); Audio.ClearCache(); }
            Particles?.Clear();
            Presenter.Clear();
            if (Level != null)
            {
                var src = Level.Source;
                Level.Unload();
                src?.ClearUnityObjects();
                Level = null;
            }
            Options.Map = map;
            LoadWorld();
            Presenter.Level = Level;
            Presenter.Content = Level != null ? Level.Source : null;
            if (Level != null && Level.Source != null)
            {
                if (Audio == null) CreatePresenters();
                else
                {
                    Audio.Content = Level.Source;
                    Hud.Content = new CanvasContent(Level.Source);
                }
            }
            Relayout();
            TravelLog.Add($"{from}→{map}@net{tick}");
            LevelChanged?.Invoke(map);
            Debug.Log($"[Game] client follows the host to {map}");
        }

        /// <summary>Client, every frame after the poses: presentation state, events, HUD, follow views, stick mode, view report.</summary>
        void UpdateClientPresentation()
        {
            if (Remote == null) return;
            double rt = ClientPoses.Buffer.RenderTick;
            Remote.Select(rt);
            if (Level != null)
            {
                FaithfulLighting.ApplyScriptLights(Level, Remote.LightBrightnessOf);
                if (Options.IsHp3)
                    Level.Ue2Resources?.PresentMaterialSwitches(Remote.Current.Hp3MaterialSwitches, Remote.Current.Hp3MaterialRevision);
            }

            _localSlots.Clear();
            foreach (var p in Locals.Players) if (p.Slot >= 0) _localSlots.Add(p.Slot);

            int newest = ClientPoses.Buffer.NewestTick;
            while (_eventQueue.Count > 0)
            {
                int t = _eventQueue[0].tick;
                bool due = (!double.IsNaN(rt) && t <= rt) || (newest >= 0 && t < newest - 30) || _eventQueue.Count > 600;
                if (!due) break;
                var ev = _eventQueue[0].events;
                _eventQueue.RemoveAt(0);
                PlayClientEvents(ev);
            }

            if (Hud != null && Remote.Version != _hudVersion)
            {
                _hudVersion = Remote.Version;
                Hud.ApplyRemote(Remote, _localSlots);
            }
            // Music is the session's: player 1's pawn, as on the host (a pawn that joined after the level's MusicEvents
            // has no song of its own); without a player 1, the first local player's.
            if (Audio != null) Audio.MusicSlot = Remote.Current.Slots[0].Present || _localSlots.Count == 0 ? 0 : _localSlots[0];
            ClearCreatureViews();
            foreach (var p in Locals.Players)
            {
                if (p.View != null) p.View.FollowSlot = FollowSlotFor(p.Slot);
                p.StickAsMouse = !p.IsKeyboardMouse && p.Slot >= 0 && GestureStick &&
                                 string.Equals(Remote.PawnState(p.Slot), "SpellLearning", StringComparison.OrdinalIgnoreCase);
            }
            SendViewsIfChanged();
        }

        void PlayClientEvents(List<SimEvent> events)
        {
            if (Audio == null) return;
            _playNow.Clear();
            foreach (var e in events)
            {
                if (e.Type == EventsMessage.HudSound)
                {
                    if (_localSlots.Contains(e.Slot)) { Audio.PlayInterfaceSound(e.Data, e.Volume); ClientHudSoundsPlayed++; }
                }
                else _playNow.Add(e);
            }
            ClientEventsPlayed += _playNow.Count;
            Audio.OnTick(_playNow);
            if (Hp2Music != null)
            {
                Hp2Music.Root = Level?.Source?.Game.Root;
                Hp2Music.Audio = Audio;
                Hp2Music.OnEvents(_playNow);
            }
        }

        void SendViewsIfChanged()
        {
            if (Net == null || !Net.IsConnectedClient) return;
            var views = new List<ViewMessage.View>();
            var key = new System.Text.StringBuilder();
            bool subs = Hud != null ? Hud.DialogText : S.Subtitles;
            bool modern = Hud != null ? Hud.ModernSubtitles : S.ModernSubtitles;
            foreach (var p in Locals.Players)
            {
                if (p.Slot < 0 || p.View == null) continue;
                var px = p.View.Camera.pixelRect;
                float aspect = px.height > 0 ? px.width / px.height : 4f / 3f;
                int canvasHeight = Options.IsHp3 ? Hp3HudRenderer.CanvasHeight : HudPresenter.CanvasHeight;
                int sizeX = Mathf.Max(1, Mathf.RoundToInt(canvasHeight * aspect));
                views.Add(new ViewMessage.View { Slot = p.Slot, SizeX = sizeX, Subtitles = subs, ModernSubtitles = modern });
                key.Append(p.Slot).Append(':').Append(sizeX).Append(subs ? 's' : '-').Append(modern ? 'm' : '-').Append(';');
            }
            string k = key.ToString();
            if (k == _viewSent || views.Count == 0) return;
            _viewSent = k;
            Net.SendView(new ViewMessage { Views = views.ToArray() });
        }
    }
}
