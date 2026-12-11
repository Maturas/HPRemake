using System;
using System.Collections.Generic;
using System.IO;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// M3 §2.9 level flow of a session (host/offline): save slots, loading, and level changes with travel properties.
    ///
    /// • Saving (HP1: HPConsole.SaveSelectedSlot): savepoint books (the game raises a save request, ILevelFlow.PendingSave)
    ///   and the first tick of every level (HPConsole.Tick: "Save game as soon as level is loaded") write the selected
    ///   slot (<see cref="SelectedSlot"/>). The pause menu's "Save game" and F5/F9 quick save/load are **not the
    ///   original** (QoL; HP1 cannot save from the menu).
    /// • Loading a slot: the slot's level is loaded if it differs, then the snapshot is restored.
    /// • Level change (Level.ServerTravel / CutScene CHANGELEVEL → ILevelFlow.PendingTravel): the remaining ticks of the
    ///   frame are dropped, every player's `travel` properties are captured, the next level is built and simulated
    ///   from its start, the same player slots join it, and the travel properties are applied (UE1 travel with
    ///   bItems = true). Online clients follow through the level message (GameSession.Net.cs).
    /// </summary>
    public sealed partial class GameSession
    {
        SaveStore _saves;
        /// <summary>The slot HP1's savepoints and level starts write (FESlotPage.nSelectedSlot; 0 by default here).</summary>
        public int SelectedSlot { get; set; }
        /// <summary>Raised after a level change or a load that switched level (new map name).</summary>
        public event Action<string> LevelChanged;
        /// <summary>Saves written in this session ("slot:reason@tick"), for tests and the tour log.</summary>
        public readonly List<string> SaveLog = new List<string>();
        /// <summary>Level changes performed in this session ("from→to@tick").</summary>
        public readonly List<string> TravelLog = new List<string>();

        string _pendingTravel;
        string _pendingSaveReason;
        bool _levelStartSave = true;

        /// <summary>Save directory: -savedir &lt;dir&gt;, else the game's folder under persistentDataPath.</summary>
        public SaveStore Saves
        {
            get
            {
                if (_saves != null) return _saves;
                var a = Environment.GetCommandLineArgs();
                string dir = null;
                for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals("-savedir", StringComparison.OrdinalIgnoreCase)) dir = a[i + 1];
                // Separate the HP2 and HP3 online host's checkpoints from local play.
                string folder = Options.IsHp3 ? (Role == NetRole.Host ? "saves-hp3-online" : "saves-hp3")
                    : Options.IsHp2 ? (Role == NetRole.Host ? "saves-hp2-online" : "saves-hp2")
                    : "saves";
                _saves = new SaveStore(dir ?? Path.Combine(Application.persistentDataPath, folder));
                return _saves;
            }
            set => _saves = value;
        }

        /// <summary>
        /// Tooling (GameApp -autoskipcuts on an HP2 host, O2): the local pads' skip keys press HP2's skip key even when the
        /// automation turned the skip option off (DisableCutSceneSkip). Not the original.
        /// </summary>
        public bool AutoSkipHp2;

        /// <summary>Automatic saves (level start, savepoints) are written (false: tests that must not touch slots).</summary>
        public bool AutoSaves;

        void AfterTickFlow(int tick)
        {
            if (!(Sim is ILevelFlow flow)) return;
            // HP2: the engine settles a queued save (harry.SaveGame) only when this session writes saves.
            if (Sim is Hp2Simulation h2s) h2s.SettleSaves = AutoSaves && Role != NetRole.Client;
            if (_levelStartSave)
            {
                _levelStartSave = false;
                _pendingSaveReason = "levelstart";
            }
            var save = flow.PendingSave;
            if (save != null) { flow.AcknowledgeSave(); _pendingSaveReason = "savepoint"; }
            if (_pendingSaveReason != null)
            {
                if (AutoSaves) SaveTo(SelectedSlot, _pendingSaveReason, true);
                else if (_pendingSaveReason == "levelstart") NoteLevelStart(CaptureSave("levelstart")); // Not the original (cheats, owner 2026-11-13)
                _pendingSaveReason = null;
            }
            if (flow.PendingLoad)
            {
                flow.AcknowledgeLoad();
                _pendingLoad = true;
                Runner.Paused = true; // the load happens between frames (UpdateFlow), like a level change
            }
            if (Sim is HPSimulation hps)
                while (hps.TakeStoryBook(out int idx, out string evt))
                {
                    // HPConsole.menuBook.DoStoryBookInterlude: the book opens over the game (a standalone game pauses
                    // while it is open: the rest of this frame's ticks are dropped).
                    StoryBookLog.Add($"{idx}:{evt}@{tick}");
                    bool shown = StoryInterlude != null && Role == NetRole.Offline && StoryInterlude(idx, () => hps.StoryBookDone(evt));
                    if (shown) Runner.Paused = true;
                    // Not the original (online / no book): the page is skipped and the done event is sent at once.
                    else hps.StoryBookDone(evt);
                }
            if (Sim is HPSimulation hpl)
                while (hpl.TakeLeagueResult(out string result))
                {
                    // Hub2.QuidditchReferee (league) → FEQuidMatchPage.FinishGame → hpconsole.MenuBook.OpenBook("QUIDMATCH").
                    LeagueLog.Add($"{result}@{tick}");
                    bool shown = LeaguePage != null && Role != NetRole.Client && LeaguePage();
                    if (shown) Runner.Paused = true;
                }
            // H2.12: hgame.QuidditchKiosk → HPConsole.menuBook.OpenBook("QUID"): the book on the Quidditch page (the game pauses).
            // Not the original (online / no book): the request is dropped.
            // hgame.harry.CutCommand RunCredits → menuBook.RunTheCredits: the book on the credits page (same rules).
            if (Sim is Hp2Simulation h2q && h2q.TakeMenuRequest(out string bookPage) && Role == NetRole.Offline)
            {
                if (bookPage == "QUID" && QuidditchBoard != null) QuidditchBoard();
                // H2.13: hgame.WizDuelKiosk → menuBook.OpenBook("DUEL"): the book on the duelling page (FEDuelPage).
                else if (bookPage == "DUEL" && DuelBoard != null) DuelBoard();
                else if (bookPage == "CREDITS" && CreditsBook != null) CreditsBook();
            }
            // HP2 "LoadGame 0" (Harry died, SleepingGoyle caught him): the original loads the last save (level entry,
            // SavePoint, CutScript SaveGame). With a saved slot of this level the slot is loaded; without one (automatic
            // saves off) the simulation's reload of the level as it was entered stays (Hp2LevelFlow.RequestLoadGame).
            if (Sim is Hp2Simulation h2r && AutoSaves && !_pendingLoad && _pendingTravel == null && HP.Game.HP2.Hp2LevelFlow.IsReload(h2r.World)
                && Saves.Read(SelectedSlot, true) is { } cp && string.Equals(cp.Map, Options.Map, StringComparison.OrdinalIgnoreCase)
                && h2r.TakeReloadRequest())
            {
                _pendingLoad = true;
                Runner.Paused = true;
            }
            var travel = flow.PendingTravel;
            if (travel != null && _pendingTravel == null && !_pendingLoad)
            {
                _pendingTravel = travel;
                flow.AcknowledgeTravel();
                Runner.Paused = true; // UE1 travels between frames: nothing more of this level is simulated
            }
        }

        void UpdateFlow()
        {
            if (Role == NetRole.Client || Sim == null) return;
            // Owner rule R1 (2026-12-10, coop-rules.md §8a; not the original): online, a guest's co-op teleport always
            // works (to the host when nobody waits at a gather trigger); the prompt stays gather-only.
            var coopHost = HPSim?.Host ?? Hp2Sim?.Host ?? Hp3Sim?.Host;
            if (coopHost != null) coopHost.World.CoopTeleportToHostAlways = Role == NetRole.Host;
            ClearCreatureViews();
            if (Locals != null)
                foreach (var p in Locals.Players)
                    if (p.View != null) p.View.FollowSlot = FollowSlotFor(p.Slot);
            if (Sim is HPSimulation hp && Locals != null)
                foreach (var p in Locals.Players)
                    p.StickAsMouse = !p.IsKeyboardMouse && p.Slot >= 0 && GestureStick && string.Equals(hp.PawnState(p.Slot), "SpellLearning", StringComparison.OrdinalIgnoreCase);
            // Not the original (L12): HP2's cut-scene skip from HP1's skip keys (player 1's scene; host/offline, option on).
            if (Locals != null)
            {
                bool hp2Skip = Hp2Sim != null && ((S.CutSceneSkip && !Options.DisableCutSceneSkip) || AutoSkipHp2) && Hp2Sim.InCutScene(0);
                foreach (var p in Locals.Players) p.Hp2SkipKeys = hp2Skip && p.Slot >= 0 && Hp2Sim.InCutScene(p.Slot);
            }
            if (_pendingLoad)
            {
                _pendingLoad = false;
                LoadSelectedSlot();
            }
            else if (_pendingTravel != null)
            {
                Runner.Paused = true; // a book page closing (CloseUWindow) must not restart the old level
                if (!_travelInterludeAsked)
                {
                    _travelInterludeAsked = true;
                    int book = SkippedLevelStoryBook(_pendingTravel);
                    if (book > 0 && StoryInterlude != null && Role == NetRole.Offline && StoryInterlude(book, null))
                    {
                        StoryBookLog.Add($"{book}:skipped-level@{Sim.Tick}");
                        return;
                    }
                }
                if (StoryInterludeOpen != null && StoryInterludeOpen()) return;
                if (LoadingFrame && (LoadingTravel == null || _loadingShown < LoadingFrames))
                {
                    // UGameEngine::Browse paints one more frame of the old level with LEVACT_Loading ("LOADING") before
                    // it loads: show it this frame, load on the next (LoadingScreen).
                    if (LoadingTravel == null) _loadingShown = 0;
                    LoadingTravel = _pendingTravel;
                    _loadingShown++;
                }
                else if (LevelInfoScreen && LevelInfoTravel == null)
                {
                    // UGameEngine::LoadMap clears the viewport and draws HPConsole.DrawLevelInfo (the parchment with
                    // the level's name and objective) before it loads: show it this frame; the level is built on the
                    // next one while it stays on screen.
                    LevelInfoTravel = HPSimulation.ResolveTravel(HPSimulation.MapOfUrl(_pendingTravel), out _);
                }
                else
                {
                    var url = _pendingTravel;
                    _pendingTravel = null;
                    _travelInterludeAsked = false;
                    Travel(url);
                    LoadingTravel = null;
                    LevelInfoTravel = null;
                }
            }
            var k = UnityEngine.InputSystem.Keyboard.current;
            if (k != null && !MenuOpen && QuickSaveKeys)
            {
                if (k.f5Key.wasPressedThisFrame) SaveTo(SaveStore.QuickSlot, "quick");
                else if (k.f9Key.wasPressedThisFrame) LoadFrom(SaveStore.QuickSlot);
            }
        }

        bool _pendingLoad;
        /// <summary>Game-requested loads performed ("slot:map@tick" or "restart:map@tick"), tests and tour log.</summary>
        public readonly List<string> LoadLog = new List<string>();

        /// <summary>
        /// HP1 LoadSelectedSlot and HP3 LoadLastSavegame requests load the selected slot, which save points and level
        /// starts write.
        /// Decision: with an empty slot (automatic saves off) the level restarts from its beginning with the travel
        /// values it was entered with lost (alternative: stay dead) — **uncertain** what the original does without a save.
        /// </summary>
        public void LoadSelectedSlot()
        {
            int tick = Sim.Tick;
            if (LoadFrom(SelectedSlot, checkpoint: true)) { LoadLog.Add($"{SelectedSlot}:{Options.Map}@{tick}"); return; }
            string map = Options.Map;
            SwitchLevel(map, null, checkpoint: true);
            _levelStartSave = true;
            LoadLog.Add($"restart:{map}@{tick}");
        }

        /// <summary>Not the original (co-op): co-op views show player 1's view during cut scenes (PlayerView.FollowSlot).</summary>
        public bool CoopCutSceneView = true;

        /// <summary>
        /// M4 AD1 (owner's decision): during a player-1-only section (spell lessons now; broom, Quidditch, puzzles later)
        /// players 2/3 spectate — their viewports show player 1's camera and player 1's HUD drawn for their own canvas
        /// (the lesson screen included), in local splitscreen and on online clients alike. False: own camera on a frozen pawn.
        /// </summary>
        public bool SpectatorViews = true;

        // Not the original (co-op, owner 2026-11-13): one view during cut scenes.
        /// <summary>
        /// **Not the original (co-op, owner 2026-11-13):** while player 1's HUD is in cut-scene mode (HPBase.baseHud
        /// .bCutSceneMode, IPresentationSource.InCutScene(0) — the flag the co-op rules hide and freeze players 2/3 by)
        /// local co-op draws only player 1's view, full screen, as single player does; the split returns when it ends.
        /// False: every view stays on screen (showing player 1's view, <see cref="CoopCutSceneView"/>).
        /// </summary>
        public bool SingleViewInCutScenes = true;

        /// <summary>The split is collapsed to player 1's view for a cut scene now (see <see cref="SingleViewInCutScenes"/>).</summary>
        public bool SingleCutSceneView { get; private set; }

        // Not the original (co-op, owner 2026-11-13): one view during cut scenes.
        void UpdateCutSceneView()
        {
            bool single = SingleViewInCutScenes && Locals != null && Locals.Players.Count > 1 &&
                          SharedCutSceneSlot() >= 0;
            if (single == SingleCutSceneView) return;
            SingleCutSceneView = single;
            Relayout();
        }

        /// <summary>The slot a player's view follows (cut scene or player-1-only section: player 1's), −1 = its own (PlayerView.FollowSlot).</summary>
        public int FollowSlotFor(int slot)
        {
            int ron = DementorPlayerSlot();
            if (ron >= 0) return slot == ron ? -1 : ron;
            int shared = CoopCutSceneView ? SharedCutSceneSlot() : -1;
            if (shared >= 0 && shared != slot) return shared;
            // FB1210 C10 (co-op, not the original): the others follow a partner's Lapifors rabbit / Draconifors bird unless
            // they chose their own view (LocalPlayer.CreatureOwnView; a remote seat's choice is its own machine's).
            int creature = CreatureSlot();
            if (creature >= 0 && creature != slot && !CreatureOwnView(slot)) return creature;
            if (slot <= 0 || !(Presentation is IPresentationSource ps)) return -1;
            if (SpectatorViews && ps.InPlayer1OnlySection()) return 0;
            return -1;
        }

        /// <summary>A view currently spectating player 1 in a player-1-only section (GameUi shows the labelled notice).</summary>
        public bool IsSpectating(int slot)
        {
            int ron = DementorPlayerSlot();
            if (ron >= 0) return slot != ron;
            return slot > 0 && SpectatorViews && Presentation is IPresentationSource ps && ps.InPlayer1OnlySection();
        }

        /// <summary>FB1210 C10: the slot whose player controls a creature (host/local: the simulation; guest: the host's frame).</summary>
        public int CreatureSlot() => Remote?.Current.Hp3CreatureSlot ?? Hp3Sim?.CreatureSlot() ?? -1;

        bool CreatureOwnView(int slot)
        {
            if (Locals == null) return false;
            foreach (var p in Locals.Players) if (p.Slot == slot) return p.CreatureOwnView;
            return false;
        }

        /// <summary>FB1210 C10: the own-view choice lasts while the creature lives; the next one is followed again.</summary>
        void ClearCreatureViews()
        {
            if (Locals == null || CreatureSlot() >= 0) return;
            foreach (var p in Locals.Players) p.CreatureOwnView = false;
        }

        int DementorPlayerSlot() => Remote?.Current.Hp3DementorSlot
            ?? HP.Game.HP3.kwGame.Hp3Game.DementorPuzzleController(Hp3Sim?.World)?.PlayerIndex ?? -1;

        int SharedCutSceneSlot() => Options.IsHp3
            ? Remote?.Current.Hp3CutSceneSlot ?? Hp3Sim?.LockedCutSceneSlot() ?? -1
            : Presentation is IPresentationSource ps && ps.InCutScene(0) ? 0 : -1;

        public bool WaitingForParty(int slot)
        {
            if (Role == NetRole.Client)
                return slot >= 0 && slot < PresentationFrame.MaxSlots && Remote?.Current.Slots[slot].WaitingForParty == true;
            var host = HPSim?.Host ?? Hp2Sim?.Host ?? Hp3Sim?.Host;
            return host != null && host.World.WaitingForParty(host.PlayerPawnOf(slot));
        }

        /// <summary>Not the original (controller adaptation): right stick draws spell gestures (LocalPlayer.StickAsMouse).</summary>
        public bool GestureStick = true;

        /// <summary>Not the original (QoL): F5 quick save, F9 quick load.</summary>
        public bool QuickSaveKeys = true;

        // ------------------------------------------------------------------------------------------ saving

        /// <summary>The current state as a save (snapshot + GameSaveInfo-equivalent metadata).</summary>
        public SaveGame CaptureSave(string reason)
        {
            if (Sim == null) return null;
            var info = (Sim as IPresentationSource)?.ReadSaveInfo() ?? new SaveInfo { CurrentLevel = Options.Map };
            int players = 0;
            for (int s = 0; s < Sim.MaxPlayers; s++) if (Sim.HasPlayer(s)) players++;
            return new SaveGame
            {
                Map = Options.Map, Tick = Sim.Tick, SavedUtc = DateTime.UtcNow, Reason = reason, Info = info, Players = players,
                Snapshot = Sim.Snapshot(),
                // HP2: the game state with the snapshot (map, entry travel, summary for the slot page).
                GameState = (Sim as Hp2Simulation)?.CaptureGameState()?.ToBytes() ?? Array.Empty<byte>(),
            };
        }

        /// <summary>The HP2 game state of a save (null: none / not HP2).</summary>
        public static HP.Game.HP2.Hp2GameState Hp2StateOf(SaveGame s)
        {
            if (s?.GameState == null || s.GameState.Length == 0) return null;
            try { return HP.Game.HP2.Hp2GameState.FromBytes(s.GameState); }
            catch (Exception) { return null; }
        }

        /// <summary>Writes a slot. <paramref name="gameSave"/>: a save the game itself requested (savepoint, level start),
        /// which first applies FESlotPage.SaveSelectedSlot's life top-up.</summary>
        public bool SaveTo(int slot, string reason, bool gameSave = false)
        {
            if (Sim == null || Role == NetRole.Client) return false;
            try
            {
                if (gameSave && Sim is HPSimulation hp) hp.ApplySaveTopUp();
                var s = CaptureSave(reason);
                Saves.Write(slot, s);
                if (reason == "levelstart") NoteLevelStart(s); // Not the original (cheats, owner 2026-11-13): Restart level
                SaveLog.Add($"{slot}:{reason}@{s.Tick}");
                Debug.Log($"[Save] slot {slot} ({reason}) {Options.Map} tick {s.Tick}, {s.Snapshot.Length} B");
                return true;
            }
            catch (Exception ex)
            {
                Message = $"Save failed: {ex.Message}";
                Debug.LogWarning($"[Save] slot {slot}: {ex}");
                return false;
            }
        }

        /// <summary>Loads a slot (switching level when the save is from another one).</summary>
        public bool LoadFrom(int slot) => LoadFrom(slot, checkpoint: false);

        bool LoadFrom(int slot, bool checkpoint)
        {
            if (Sim == null || Role == NetRole.Client) return false;
            var s = Saves.Read(slot);
            if (s == null) { Message = $"Slot {slot + 1} is empty"; return false; }
            try
            {
                var hp2 = Options.IsHp2 ? Hp2StateOf(s) : null;
                if (!string.Equals(s.Map, Options.Map, StringComparison.OrdinalIgnoreCase))
                {
                    // HP2: the saved level is loaded with the travel it was entered with (content and BeginPlay as then).
                    if (Options.IsHp2) { Options.Hp2Travel = hp2?.EntryTravel; Options.Hp2StoryValues = false; }
                    SwitchLevel(s.Map, s.Snapshot, checkpoint);
                }
                else RestoreSnapshot(s.Snapshot, checkpoint);
                if (hp2 != null) Hp2Sim?.ApplyLoadedState(hp2);
                _levelStartSave = false;
                _pendingTravel = null;
                LoadingTravel = null;
                LevelInfoTravel = null;
                _travelInterludeAsked = false;
                Message = $"Loaded slot {slot + 1} ({s.Map}, {s.SavedUtc.ToLocalTime():g})";
                return true;
            }
            catch (Exception ex)
            {
                Message = $"Load failed: {ex.Message}";
                Debug.LogWarning($"[Load] slot {slot}: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Not the original (co-op): a save written with fewer players than are seated now (a single-player slot loaded in
        /// local co-op) restores a world without their pawns: every seated slot gets its player again.
        /// HP3 also drops saved seats whose players are gone.
        /// </summary>
        void ReseatPlayers()
        {
            if (Slots == null || Sim == null) return;
            bool removeUnowned = Options.IsHp3;
            for (int s = 0; s < Slots.Capacity && s < Sim.MaxPlayers; s++)
            {
                bool seated = !Slots.IsFree(s);
                bool hasPlayer = Sim.HasPlayer(s);
                if (seated && !hasPlayer) Sim.AddPlayer(s);
                else if (removeUnowned && !seated && hasPlayer) Sim.RemovePlayer(s);
            }
        }

        void RestoreSnapshot(byte[] snapshot, bool checkpoint = false)
        {
            var musicWorld = Hp2Sim?.World ?? Hp3Sim?.World;
            int musicHandles = musicWorld?.Level.KwMusicHandles ?? 0;
            Sim.Restore(snapshot);
            if (musicWorld?.Level is { } level)
            {
                // A same-map restore keeps the active streams. Reserve their handles for this presentation session.
                level.KwMusicHandles = Math.Max(level.KwMusicHandles, musicHandles);
            }
            ReseatPlayers();
            Presenter.ResetForRestore();
            Particles?.Clear();
            Runner.ResetInterpolation();
            Runner.Paused = false;
            if (Audio != null) Audio.StopAll();
            BeginNetEpoch(checkpoint);
        }

        // ------------------------------------------------------------------------------------------ level change

        /// <summary>
        /// Opens a story-book interlude (HP1 book, FEBook.DoStoryBookInterlude) and returns true when it is shown;
        /// <c>done</c> (may be null) runs when the page closes. Null: no book (interludes are skipped).
        /// </summary>
        public Func<int, Action, bool> StoryInterlude;
        /// <summary>True while an interlude page is open (the pending level change waits for it).</summary>
        public Func<bool> StoryInterludeOpen;
        /// <summary>Interludes the game asked for in this session ("idx:event@tick"; "idx:skipped-level@tick"), tests/tour.</summary>
        public readonly List<string> StoryBookLog = new List<string>();
        /// <summary>League matches finished in this session ("gryff:opponent@tick"), tests/tour.</summary>
        public readonly List<string> LeagueLog = new List<string>();
        /// <summary>Opens the book on the league page (FEQuidMatchPage) after a league match; true when shown. Null: no book.</summary>
        public Func<bool> LeaguePage;

        /// <summary>Opens HP2's book on the Quidditch page for the Quidditch board (H2.12). Null: no book.</summary>
        public Func<bool> QuidditchBoard;

        /// <summary>Opens HP2's book on the credits page for the cut command RunCredits (H2.12 follow-up). Null: no book.</summary>
        public Func<bool> CreditsBook;
        /// <summary>H2.13: the duelling club's board (hgame.WizDuelKiosk) opens the book on the duelling page.</summary>
        public Func<bool> DuelBoard;
        bool _travelInterludeAsked;

        /// <summary>
        /// **Not the original (M4 AD4, temporary):** the story-book interludes of the skipped broom levels — Lev_Tut2's
        /// TriggerGotoStoryBook0 (StoryBookIdx 2) and Lev2_Quid1's TriggerGotoStoryBook1 (StoryBookIdx 9), each sent at
        /// the level's end before its ChangeLevel — are shown before the level after the skipped one loads, so the
        /// story reads as in the original. 0 when the travel skips none of them.
        /// </summary>
        public int SkippedLevelStoryBook(string url)
        {
            if (!HPSimulation.SkipBroomLevels) return 0;
            // The game's own skip (Hp1LevelFlow already redirected the request: "BroomSkip" events), else the table.
            IEnumerable<string> skipped = HPSim?.PendingBroomSkips;
            // With the game's own level flow (HP1 simulation) only its announced skips count: with
            // Hp1LevelFlow.PlayBroomFlights on, a travel to Lev_Tut2 plays it and its own book comes after it.
            if (skipped == null && HPSim == null) { HPSimulation.ResolveTravel(HPSimulation.MapOfUrl(url), out var l); skipped = l; }
            // A direct travel request (no "BroomSkip" announced, e.g. RequestTravelForTest / a debug level pick): what the
            // world's flow will skip when Travel resolves it (Hp1LevelFlow.Resolve is side-effect free; it honours
            // PlayBroomFlights). M4.11: without this the skipped level's book never showed for such travels.
            if (skipped == null && HPSim?.World != null && HPSimulation.SkipBroomLevels && HP.Game.HP1.Hp1LevelFlow.Of(HPSim.World) is { } flow)
            {
                var l = new List<string>();
                flow.Resolve(url, l);
                if (l.Count > 0) skipped = l;
            }
            if (skipped == null) return 0;
            foreach (var map in skipped)
            {
                if (string.Equals(map, "Lev_Tut2", StringComparison.OrdinalIgnoreCase)) return 2;
                if (string.Equals(map, "Lev2_Quid1", StringComparison.OrdinalIgnoreCase)) return 9;
            }
            return 0;
        }

        /// <summary>
        /// Show the original's level-info parchment (HPConsole.DrawLevelInfo) for one frame before a level is built (it
        /// stays on screen while the level builds). GameApp turns it on for its sessions (it owns the overlay); bare
        /// sessions (tests, tours) change level without the extra frame.
        /// </summary>
        public bool LevelInfoScreen;
        /// <summary>The map whose parchment is on screen now (null = none); GameApp's level-info overlay draws it while set.</summary>
        public string LevelInfoTravel { get; private set; }

        /// <summary>Show the original's "LOADING" frame before a level change (one rendered frame; false: switch at once).</summary>
        public bool LoadingFrame = true;
        /// <summary>The travel URL whose loading frame is on screen now (null = none); GameUi draws LoadingScreen while set.</summary>
        public string LoadingTravel { get; private set; }
        /// <summary>Frames the loading picture stays before the level is built (1 = the original's single frame; captures use 2).</summary>
        public int LoadingFrames = 1;
        int _loadingShown;

        /// <summary>
        /// **Not the original (M4 AD4, temporary):** the notice shown after a broom level was skipped ("… skipped for now"),
        /// and until when (Time.realtimeSinceStartup). Empty when none.
        /// </summary>
        public string FlowNotice { get; private set; } = "";
        public float FlowNoticeUntil { get; private set; }

        void ShowCheckpointNotice()
        {
            FlowNotice = "Checkpoint reloaded";
            FlowNoticeUntil = Time.realtimeSinceStartup + 4f;
        }
        /// <summary>Skipped levels in this session ("Lev_Tut2→Lev_Tut3@tick"), tests and tour log.</summary>
        public readonly List<string> SkipLog = new List<string>();

        /// <summary>Performs a level change to <paramref name="url"/> ("Lev_Tut1b", "Lev_tut1b.unr?…") with travel.</summary>
        public void Travel(string url)
        {
            string map = HPSimulation.MapOfUrl(url);
            if (string.IsNullOrEmpty(map)) return;
            // M4 AD4: entering a broom level continues to the next map in play order (the simulation's level flow decides;
            // presentation only shows the labelled notice).
            string requested = map;
            List<string> skipped = null;
            bool checkpoint = Hp2Sim != null && HP.Game.HP2.Hp2LevelFlow.IsReload(Hp2Sim.World);
            if (Options.IsHp2)
            {
                // HP2: player 1's travel properties were captured when the change was taken (Hp2LevelFlow.CaptureTravel);
                // the next map applies them before BeginPlay (its GState screening reads them). Ford/Quidditch skips: H2.10.
                Options.Hp2Travel = (Sim as Hp2Simulation)?.TakeOutgoingTravel();
            }
            else if (Options.IsHp3)
            {
                // H3.3 part 5: HP3 maps load by their own name (no HP1 broom skips). H3.5: KWGame.ProcessServerTravel
                // appends ?GameState=<current> unless the URL is a save load.
                if (url.IndexOf("SAVE", StringComparison.OrdinalIgnoreCase) < 0) Options.Hp3GameState = (Sim as Hp3Simulation)?.World?.Level?.CurrentGameState;
            }
            else map = HPSim != null ? HPSim.ResolveTravelFor(map, out skipped) : HPSimulation.ResolveTravel(map, out skipped);
            if (skipped != null && skipped.Count > 0)
            {
                FlowNotice = $"{string.Join(", ", skipped)} (broom) is skipped for now — continuing to {map}";
                FlowNoticeUntil = Time.realtimeSinceStartup + 6f;
                SkipLog.Add($"{string.Join("+", skipped)}→{map}@{Sim.Tick}");
                Debug.Log($"[Game] {FlowNotice} (requested {requested})");
            }
            var travel = new Dictionary<int, TravelData>();
            if (Sim is ILevelFlow flow)
                for (int s = 0; s < Sim.MaxPlayers; s++)
                    if (Sim.HasPlayer(s)) travel[s] = flow.CaptureTravel(s);
            string from = Options.Map;
            int tick = Sim.Tick;
            SwitchLevel(map, null, checkpoint);
            if (Sim is ILevelFlow next)
                foreach (var kv in travel) if (kv.Value != null && Sim.HasPlayer(kv.Key)) next.ApplyTravel(kv.Key, kv.Value);
            Runner.ResetInterpolation();
            _levelStartSave = true; // HPConsole.Tick: save on the first tick of the new level
            TravelLog.Add($"{from}→{Options.Map}@{tick}");
        }

        /// <summary>Replaces the level and simulation; the same player slots join; optionally restores a snapshot.</summary>
        void SwitchLevel(string map, byte[] snapshot, bool checkpoint)
        {
            if (Role == NetRole.Client) return;
            Runner.Paused = true;
            if (Audio != null) { Audio.Music.Stop(); Audio.ClearCache(); }
            Hp2Music?.StopAll();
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
            var sim = SimFactoryFor(Options)(SimConfig);
            Sim = sim;
            _frames = new PlayerInputFrame[Sim.MaxPlayers];
            Runner.Begin(sim);
            for (int s = 0; s < Slots.Capacity; s++) if (!Slots.IsFree(s)) Sim.AddPlayer(s);
            if (snapshot != null) { Sim.Restore(snapshot); ReseatPlayers(); }
            Runner.ResetInterpolation();
            if (Audio != null)
            {
                Audio.State = Presentation;
                if (Level != null) Audio.Content = Level.Source;
            }
            BeginNetEpoch(checkpoint);
            if (Hud != null)
            {
                Hud.Clear();
                if (Level != null) Hud.Content = new CanvasContent(Level.Source);
                if (Sim is HPSimulation hps) hps.HudError += m => Debug.LogWarning("[Hud] " + m);
            }
            WatchHp2(Sim);
            Runner.Paused = false;
            Relayout();
            LevelChanged?.Invoke(map);
            Debug.Log($"[Game] level {map} ({(snapshot != null ? "restored" : "started")})");
        }
    }
}
