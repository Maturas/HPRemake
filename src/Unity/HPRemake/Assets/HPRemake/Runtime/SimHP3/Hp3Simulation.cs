using System;
using System.Collections.Generic;
using System.Diagnostics;
using HP.Game.HP3;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using SimActorView = HP.Sim.ActorView;
using SimEventSim = HP.Sim.SimEvent;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The HP3 (Prisoner of Azkaban, PC) simulation behind the Unity seam (H3.3): <see cref="ISimulation"/> over HP.Sim's
    /// <see cref="SimHost"/> with HP.Game.HP3 (KW-UE2 engine layer H3.1, hero controller/camera/party H3.2; the rest
    /// generated inert stubs). The HP3 counterpart of <see cref="Hp2Simulation"/>.
    /// • Players: UE2 Controller/Pawn split — a player's drawn actor is the pawn its PlayerController possesses (slot 0:
    ///   KWGame.Login's hero, harry; co-op slots 1/2: Ron/Hermione, H3D1), its view the controller's BaseCam.
    /// • Presentation: poses (static actors only when they are skeletal meshes), DrawType DT_StaticMesh actors bind to
    ///   the level's visuals by name (movers/decorations moved by the sim). Sounds: sound events go to SimAudio, which
    ///   decodes HP3's Bink sounds with the own decoder (H3.6, Unreal.Formats BinkAudio.cs) and its WAV ones; music:
    ///   streamed Ogg (H3.3). Particles: not presented yet — labelled.
    /// • Robustness (not the original): a tick exception is caught and reported once per message (<see cref="SimError"/>),
    ///   unported functions are inert stubs (<see cref="TakeNewUnported"/>).
    /// </summary>
    public sealed class Hp3Simulation : ISimulation, IPresentationSource, ILevelFlow, ICutSceneSkip
    {
        // ============================================================================================ ICutSceneSkip
        // N6 (owner 2026-11-14: "dialogue and cut-scene skip don't work in HP3"). **Not the original (modern option):**
        // the session's skip keys end the current line (Hp3CutSceneSkip.SkipLines) and a long hold runs the playing
        // scene to its end with neutral input — NOBYPASS scenes included (17 of the Express's, the intro among them).
        // HP3's own Enter = CutFactory.BypassCutscene stays as in the original (Hp3HudOverlay).
        /// <summary>All players watch an HP3 cut scene (co-op cut-scene rules for HP3: later).</summary>
        public bool WatchesCutScene(int slot) => InCutScene(0);
        public int SkipCutSceneLines() => OutOfTick(() => Hp3CutSceneSkip.SkipLines(World));
        public bool CutSceneSequenceRunning => Hp3CutSceneSkip.SequenceRunning(World);
        public int SkipRunMaxTicks => Hp3CutSceneSkip.DefaultMaxTicks;
        /// <summary>The long hold: KWCutScene.ForceFinish (NOBYPASS overridden for this call; Hp3CutSceneSkip.ForceFinish).</summary>
        public bool ForceFinishSequence() => OutOfTick(() => Hp3CutSceneSkip.ForceFinish(World));

        /// <summary>H3.22: the final exam's page (HGame.HPPageFinalExam) is open — the exam's shields found (the page shows
        /// found × 20 %); -1 when no page is open.</summary>
        public int FinalExamPageShields => Hp3Game.FinalExamPage(World) != null ? Hp3Game.FinalExamShields(World) : -1;
        /// <summary>H3.22: the page's click (Exit / Replay; HPPageFinalExam.InternalOnClick), between ticks.</summary>
        public bool ChooseFinalExam(bool exit) => OutOfTick(() => Hp3Game.ChooseFinalExam(World, exit));

        /// <summary>H3.25: the last day's achievements page (HGame.HPPageAchievements, opened by MenuObject) is open — its
        /// list (HPPageAchievements.InitTotals); null when no page is open.</summary>
        public (int count, int of, bool done)[] AchievementsPage => Hp3Game.AchievementsPage(World) != null ? Hp3Game.Achievements(World) : null;
        /// <summary>H3.25: the page's Back click (HPPageAchievements.InternalOnClick(ButtonBack)), between ticks.</summary>
        public bool CloseAchievements() => OutOfTick(() => Hp3Game.CloseAchievements(World));
        /// <summary>H3.25: HPAction_RunFinalCredits has opened the final credits (HGame.HPPageCredits).</summary>
        public bool FinalCreditsOpen => Hp3Game.FinalCredits(World);
        /// <summary>H3.25: HPPageCredits.ExitCredits (the roll ended or Esc), between ticks.</summary>
        public bool EndFinalCredits() => OutOfTick(() => Hp3Game.EndFinalCredits(World));
        /// <summary>H3.25: the vendor page (HGame.HPPageVendor) is open — its manager (item, cost, currency, saleable);
        /// null when closed.</summary>
        public HP.Game.HP3.HGame.VendorManager VendorPage => Hp3Game.VendorPage(World);
        /// <summary>H3.25: the vendor page's click (Yes = Buy; No = Don't Buy / OK), between ticks.</summary>
        public bool VendorClick(bool yes) => OutOfTick(() => Hp3Game.VendorClick(World, yes));
        /// <summary>H3.26: Buckbeak's track menu (HGame.HPPageHippoFlyMenu) is open — its rows; null when closed.</summary>
        public (int high, int last, bool passed, bool unlocked)[] HippoMenu => Hp3Game.HippoMenu(World) != null ? Hp3Game.HippoMenuTracks(World) : null;
        /// <summary>H3.26: the menu's selected track (-1 when closed).</summary>
        public int HippoMenuSelection => Hp3Game.HippoMenu(World)?.MenuSelection ?? -1;
        /// <summary>H3.26: the menu's clicks (a track button, PLAY, QUIT → the exit page's Yes), between ticks.</summary>
        public bool HippoMenuSelect(int track) => OutOfTick(() => Hp3Game.HippoMenuSelect(World, track));
        public bool HippoMenuPlay() => OutOfTick(() => Hp3Game.HippoMenuPlay(World));
        public bool HippoMenuQuit() => OutOfTick(() => Hp3Game.HippoMenuQuit(World));

        /// <summary>
        /// H3.7 T2: presentation events a script call made between ticks (a skip's music stop, KWCutScene.ForceFinish →
        /// Hp3Game.StopSkippedSceneMusic) would be cleared by the next ULevel::Tick (World.Events); they are carried
        /// into the next step's events instead.
        /// </summary>
        T OutOfTick<T>(Func<T> call)
        {
            int n = World.Events.Count;
            var r = call();
            for (int i = n; i < World.Events.Count; i++)
            {
                var e = World.Events[i];
                if (e.Kind == SimEventKind.StreamMusic || e.Kind == SimEventKind.StopStreamMusic || e.Kind == SimEventKind.PlaySound || e.Kind == SimEventKind.StopSound)
                    _carry.Add(e);
            }
            return r;
        }
        readonly List<SimEventSim> _carry = new List<SimEventSim>();

        // ============================================================================================ ILevelFlow
        // H3.3 part 5: the level change of a cut scene's ChangeLevel exit command (0180ADV1DemExit → HP3_GroundsDADA;
        // Hp3Game.ServerTravel) reaches the session, which loads the next map.
        bool _travelTaken;
        public string PendingTravel => _travelTaken ? null : Hp3Game.PendingTravel(World);
        public void AcknowledgeTravel() => _travelTaken = true;
        // H3.4: a save book / save point (HPHeroController.SaveSlottedGame) asks the session to write its save slot.
        string _pendingSave;
        public string PendingSave => _pendingSave ??= Hp3Game.TakeSaveRequest(World);
        public void AcknowledgeSave() => _pendingSave = null;
        public bool PendingLoad => Hp3Game.HasLoadRequest(World);
        public void AcknowledgeLoad() => Hp3Game.AcknowledgeLoadRequest(World);
        /// <summary>
        /// H3.4: what player 1 carries into the next map (UE2 ServerTravel with items: the travelling hero is
        /// Level.InventoryCarrierPawn, harry — Default.ini InventoryCarrierClass — whose inventory chain holds the party's
        /// collections: beans, stars, cards …) and the heroes' Health. **Not the original (labelled reduction):** UE2
        /// travels the actors themselves (Inventory.TravelPreAccept/TravelPostAccept); here the collection classes, their
        /// counts and the heroes' Health are copied into the next map's pawns after it begins play.
        /// </summary>
        public TravelData CaptureTravel(int slot)
        {
            if (slot != 0 || World?.Level == null) return null;
            var d = new TravelData { FromClass = "HP3" };
            if (World.Level.InventoryCarrierPawn is KWPawn carrier)
                for (var inv = carrier.Inventory; inv != null; inv = inv.Inventory)
                    if (inv is KWInventoryCollection c) d.Values["inv:" + c.GetType().AssemblyQualifiedName] = c.GetItemCount();
            foreach (var a in World.Actors)
                if (a is HP.Game.HP3.HGame.HPHeroPawn h && !h.bDeleteMe) d.Values["health:" + h.GetType().Name] = h.Health;
            // H3.5: the challenge shields found (ChallengeStarManager; the persistent store is not ported).
            foreach (var a in World.Actors)
                if (a is HP.Game.HP3.HGame.ChallengeStarManager m && !m.bDeleteMe) { d.Values["shields"] = m.SaveFound(); break; }
            foreach (var a in World.Actors)
                if (a is HP.Game.HP3.HGame.WizardCardManager cards && !cards.bDeleteMe) { d.Values["cards"] = cards.SaveFound(); break; }
            // H3.25: the portrait passwords owned (PortraitPasswordManager's persistent "pp_<n>").
            foreach (var a in World.Actors)
                if (a is HP.Game.HP3.HGame.PortraitPasswordManager pp && !pp.bDeleteMe) { d.Values["pp"] = pp.SaveOwned(); break; }
            // H3.CHK round 3: the secrets found (SecretManager's persistent "SM_*", the markers' Level.ID $ Name).
            if (Hp3Game.SecretManagerOf(World, spawn: false) is { } sm) d.Values["sm"] = sm.SaveFound();
            // H3.27: VendorManager's persistent NumCakesForSale / NumPastiesForSale (two int values: the travel values'
            // encoding must not carry a list in one string).
            foreach (var a in World.Actors)
                if (a is HP.Game.HP3.HGame.VendorManager vm && !vm.bDeleteMe) { d.Values["vend:cakes"] = vm.NumCakesForSale; d.Values["vend:pasties"] = vm.NumPastiesForSale; break; }
            // H3.26: KWHeroController.PreClientTravel — the hero's travel field PreviousLevelName (the next level's SmartStart).
            var hc = Hp3Game.GetHeroController(World);
            if (hc != null) { hc.PreClientTravel(); if (hc.Pawn is KWPawn kp && !string.IsNullOrEmpty(kp.PreviousLevelName)) d.Values["prev"] = kp.PreviousLevelName; }
            return d;
        }

        public void ApplyTravel(int slot, TravelData data)
        {
            if (slot != 0 || data == null || data.FromClass != "HP3" || World?.Level == null) return;
            var carrier = World.Level.InventoryCarrierPawn as KWPawn;
            foreach (var kv in data.Values)
            {
                if (kv.Key.StartsWith("inv:", StringComparison.Ordinal) && carrier != null)
                {
                    var t = Type.GetType(kv.Key.Substring(4));
                    if (t == null) continue;
                    KWInventoryCollection c = null;
                    for (var inv = carrier.Inventory; inv != null && c == null; inv = inv.Inventory)
                        if (inv.GetType() == t) c = inv as KWInventoryCollection;
                    if (c == null) { carrier.AddToInventoryCollection(t, 1); for (var inv = carrier.Inventory; inv != null && c == null; inv = inv.Inventory) if (inv.GetType() == t) c = inv as KWInventoryCollection; }
                    if (c != null) c.iNumItems = System.Convert.ToInt32(kv.Value);
                }
                else if (kv.Key == "shields") Hp3Game.ChallengeStarManagerOf(World)?.RestoreFound(kv.Value as string);
                else if (kv.Key == "pp") Hp3Game.PortraitPasswordManagerOf(World)?.RestoreOwned(kv.Value as string);
                else if (kv.Key == "sm") Hp3Game.SecretManagerOf(World)?.RestoreFound(kv.Value as string);
                else if (kv.Key == "vend:cakes" && Hp3Game.VendorManagerOf(World) is { } vmc) vmc.NumCakesForSale = System.Convert.ToInt32(kv.Value);
                else if (kv.Key == "vend:pasties" && Hp3Game.VendorManagerOf(World) is { } vmp) vmp.NumPastiesForSale = System.Convert.ToInt32(kv.Value);
                else if (kv.Key == "cards")
                {
                    Hp3Game.WizardCardManagerOf(World)?.RestoreFound(kv.Value as string);
                    foreach (var card in World.AllActors<HP.Game.HP3.HGame.WizardCard>()) card.PostPersistentDataRestored();
                }
                else if (kv.Key.StartsWith("health:", StringComparison.Ordinal))
                {
                    string cls = kv.Key.Substring(7);
                    foreach (var a in World.Actors)
                        if (a is HP.Game.HP3.HGame.HPHeroPawn h && !h.bDeleteMe && h.GetType().Name == cls) h.Health = System.Convert.ToInt32(kv.Value);
                }
            }
            // H3.26: KWHeroController.TravelPostAccept — the SmartStart for the level the hero came from (before the first tick).
            if (data.Values.TryGetValue("prev", out var prev) && Hp3Game.GetHeroController(World) is KWHeroController thc && thc.Pawn is KWPawn tkp)
            {
                tkp.PreviousLevelName = prev as string;
                thc.TravelPostAccept();
            }
            Debug.WriteLine($"[HP3] travel applied: {data.Values.Count} values");
        }

        public SimHost Host { get; }
        public World World => Host.World;
        public string Map { get; }
        public ClassRegistry Registry { get; }
        public GameData Game { get; }

        readonly DeviceInput[] _inputs = new DeviceInput[SimHost.MaxPlayers];
        readonly List<SimActorView> _views = new List<SimActorView>();
        readonly List<SimEvent> _events = new List<SimEvent>();
        readonly Stopwatch _sw = new Stopwatch();
        readonly Dictionary<int, int> _slotOfPawn = new Dictionary<int, int>();
        readonly Dictionary<int, int> _cameraOfPawn = new Dictionary<int, int>();
        readonly HashSet<int> _cameraIds = new HashSet<int>();

        public double LastStepMs { get; private set; }
        public double MaxStepMs { get; private set; }
        public int StepErrors { get; private set; }
        public event Action<string> SimError;
        readonly HashSet<string> _errorsSeen = new HashSet<string>();

        readonly Dictionary<int, (Vector at, float scale, string tex, bool solid)> _spriteSolid = new Dictionary<int, (Vector, float, string, bool)>();
        readonly Dictionary<string, int> _spriteSize = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// H3.CHK2: true when a sprite actor's render box — its location ± half the texture's larger side × DrawScale
        /// (**uncertain**: UE2's sprite render box was not traced; the sprite as drawn) — touches no BSP leaf
        /// (<see cref="HP.Sim.Collision.BspModel.BoxLeaves"/>): the original's renderer never draws it. Cached per actor
        /// until it moves or changes texture/scale.
        /// </summary>
        bool SpriteInSolid(Actor a)
        {
            var dt = a.DrawType;
            if (dt != EDrawType.DT_Sprite && dt != EDrawType.DT_VerticalSprite && dt != EDrawType.DT_SpriteAnimOnce) return false;
            var model = World.Model;
            if (model == null || a.Texture.IsNone) return false;
            string tex = a.Texture.Path;
            if (_spriteSolid.TryGetValue(a.ActorId, out var c) && c.at == a.Location && c.scale == a.DrawScale && c.tex == tex) return c.solid;
            if (!_spriteSize.TryGetValue(tex, out int size))
            {
                size = 0;
                try
                {
                    if (Game.Packages.Resolve(tex, null, out var pkg, out var e))
                    {
                        var props = ObjectReader.ReadObject(pkg, e, out _);
                        int u = props.GetInt("USize", 0), v = props.GetInt("VSize", 0);
                        if (u <= 0) u = 1 << props.GetByte("UBits", 0);
                        if (v <= 0) v = 1 << props.GetByte("VBits", 0);
                        size = Math.Max(u, v);
                    }
                }
                catch (Exception) { size = 0; }
                _spriteSize[tex] = size;
            }
            bool solid = false;
            if (size > 0)
            {
                float h = Math.Max(1f, 0.5f * size * a.DrawScale);
                var ext = new Vector(h, h, h);
                solid = !model.BoxLeaves(a.Location - ext, a.Location + ext, anyOnly: true);
            }
            _spriteSolid[a.ActorId] = (a.Location, a.DrawScale, tex, solid);
            return solid;
        }

        readonly Dictionary<Type, string[]> _defaultSkins = new Dictionary<Type, string[]>();

        /// <summary>The class-default Actor.Skins of a simulated actor's UnrealScript class (8 slots, null when none) —
        /// one cached array per class, so the presenter's skins-changed check sees it once.</summary>
        string[] DefaultSkins(Actor a) => DefaultSkins(a.GetType());

        /// <summary>H3.27: a class's default Skins[0] (the vendor page's wizard card picture), null when none.</summary>
        public string DefaultSkin0(Type t) => t == null ? null : DefaultSkins(t)?[0];

        string[] DefaultSkins(Type t)
        {
            if (_defaultSkins.TryGetValue(t, out var r)) return r;
            r = null;
            try
            {
                lock (Registry)
                {
                    var cls = Registry.FindClass(t.Name);
                    var e = cls != null ? Registry.GetDefaults(cls).FindEffective("Skins") : null;
                    if (e?.Value is Unreal.Formats.Script.ArrayValue av)
                    {
                        var arr = new string[8];
                        bool any = false;
                        for (int i = 0; i < 8 && i < av.Items.Count; i++)
                            if (av.Items[i] is Unreal.Formats.Script.ObjectValue ov && !ov.IsNone) { arr[i] = ov.Path; any = true; }
                        if (any) r = arr;
                    }
                }
            }
            catch (Exception) { r = null; }
            _defaultSkins[t] = r;
            return r;
        }

        Hp3Simulation(SimHost host, string map, ClassRegistry reg, GameData game)
        {
            Host = host; Map = map; Registry = reg; Game = game;
        }

        static readonly Dictionary<string, (GameData game, ClassRegistry reg)> _content = new Dictionary<string, (GameData, ClassRegistry)>(StringComparer.OrdinalIgnoreCase);
        static readonly object _lock = new object();

        static (GameData game, ClassRegistry reg) ContentFor(string root)
        {
            lock (_lock)
            {
                if (!_content.TryGetValue(root, out var c))
                {
                    var g = new GameData(GameId.HP3, root);
                    c = (g, ClassRegistry.Load(g));
                    _content[root] = c;
                }
                return c;
            }
        }

        /// <summary>Loads and begins <paramref name="map"/> from the HP3 install at <paramref name="root"/> (Hp3Classes.LoadLevel, BeginPlay).</summary>
        public static Hp3Simulation Load(string root, string map, string gameState = null)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentNullException(nameof(root));
            var (game, reg) = ContentFor(root);
            World w;
            lock (_lock)
            {
                w = Hp3Classes.LoadLevel(game, reg, map);
                w.Ue2GameStateOption = gameState;   // H3.5: KWGame.InitGame's ?GameState= option
                w.BeginPlay();
            }
            var host = new SimHost(w);
            var t = Hp3Classes.CreateResolver().Find("harry");
            if (t != null && typeof(PlayerPawn).IsAssignableFrom(t)) host.PlayerClass = t;
            Hp3Coop.Attach(host);   // H3.2: co-op heroes (H3D1, not the original)
            return new Hp3Simulation(host, map, reg, game);
        }

        // ============================================================================================ ISimulation

        public int Tick => Host.Tick;
        public int MaxPlayers => SimHost.MaxPlayers;
        public IReadOnlyList<SimEvent> Events => _events;

        public void Step(int tick, IReadOnlyList<PlayerInputFrame> inputs)
        {
            for (int s = 0; s < _inputs.Length; s++)
                _inputs[s] = inputs != null && s < inputs.Count && Host.HasPlayer(s) ? HPSimulation.ToDevice(inputs[s]) : default;
            _sw.Restart();
            _events.Clear();
            foreach (var e in _carry) _events.Add(Convert(tick, e));
            _carry.Clear();
            try { Host.Step(tick, _inputs); }
            catch (Exception ex)
            {
                StepErrors++;
                var key = ex.GetType().Name + ": " + ex.Message;
                if (_errorsSeen.Add(key)) SimError?.Invoke($"tick {tick}: {ex}");
                if (Host.Tick == tick) World.FrameCount++;
            }
            _sw.Stop();
            LastStepMs = _sw.Elapsed.TotalMilliseconds;
            if (LastStepMs > MaxStepMs) MaxStepMs = LastStepMs;
            // H3.3: music events (HP3 music is Ogg Vorbis: music\<song>.ogg) and sound events pass on. H3.6: 98 % of HP3's
            // USounds are Bink audio (soundeffects/alldialog .uax, FileType 'bik'); Sound.Decode plays them through the own
            // Bink audio decoder (owner decision 2026-11-14), the rest are WAV.
            foreach (var e in Host.Events)
                if (e.Kind == SimEventKind.Message || e.Kind == SimEventKind.Custom || e.Kind == SimEventKind.StreamMusic
                    || e.Kind == SimEventKind.StopStreamMusic || e.Kind == SimEventKind.PlaySound || e.Kind == SimEventKind.StopSound)
                    _events.Add(Convert(tick, e));
        }

        static SimEvent Convert(int tick, in SimEventSim e) => new SimEvent
        {
            Tick = tick, ActorId = e.Source?.ActorId ?? 0, Type = e.Kind.ToString(), Data = e.Asset,
            X = e.Location.X, Y = e.Location.Y, Z = e.Location.Z, A = e.A, B = e.B, C = e.C, SourcePlayer = -1,
            // H3.8: UE2 PlaySound events carry the script's Volume/Pitch/Radius and Attenuate/No3D (HP.Sim
            // Actor.PlaySound, UE2 path); events without the UE2 flag keep the old full volume / normal pitch.
            Volume = e.Kind == SimEventKind.PlaySound && (e.Flags & SimEventSim.FlagUe2) == 0 ? 1f : e.A,
            Pitch = e.Kind == SimEventKind.PlaySound && (e.Flags & SimEventSim.FlagUe2) == 0 ? 1f : e.B, Radius = e.C,
            Slot = e.Slot, SoundId = e.Id, Duration = e.Duration, NoOverride = e.NoOverride, Flags = e.Flags,
        };

        public bool AddPlayer(int slot)
        {
            if (!Host.AddPlayer(slot)) return false;
            var pawn = Host.PlayerPawnOf(slot);
            _events.Add(new SimEvent { Tick = Tick, ActorId = pawn?.ActorId ?? 0, Type = "PlayerJoined", Data = slot.ToString() });
            return true;
        }

        public void RemovePlayer(int slot)
        {
            if (!Host.HasPlayer(slot)) return;
            var p = ViewPawnOf(slot);
            _events.Add(new SimEvent { Tick = Tick, ActorId = p?.ActorId ?? 0, Type = "PlayerLeft", Data = slot.ToString() });
            Host.RemovePlayer(slot);
        }

        public bool HasPlayer(int slot) => Host.HasPlayer(slot);

        /// <summary>Player <paramref name="slot"/>'s pawn (the hero its controller possesses), null when none.</summary>
        public Pawn PawnOf(int slot) => ViewPawnOf(slot);

        /// <summary>
        /// The pawn a player sees as theirs: the one its controller possesses, or — while a cut scene holds it (the
        /// controller is in stasis without a pawn, KWCutController.Start) — the hero the controller will get back
        /// (player 1: Level.PlayerHeroActor). H3.3.
        /// </summary>
        public Pawn ViewPawnOf(int slot)
        {
            var p = Host.PlayerPawnOf(slot);
            if (p != null) return p;
            if (Host.ControllerOf(slot) is KWHeroController k && k.bStasis)
                foreach (var sceneController in World.AllActors<KWCutController>())
                    if (sceneController.PendingController == k && sceneController.Pawn is HP.Game.HP3.HGame.HPHeroPawn hero)
                        return hero;
            return null;
        }

        /// <summary>
        /// FB1210 C10 (co-op, not the original): the slot whose controller possesses a Lapifors rabbit or a Draconifors bird
        /// (HGame.ControlCreature), −1 when none or with one player.
        /// </summary>
        public int CreatureSlot()
        {
            int players = 0, slot = -1;
            for (int s = 0; s < SimHost.MaxPlayers; s++)
            {
                if (!(Host.ControllerOf(s) is KWHeroController k)) continue;
                players++;
                if (slot < 0 && k.Pawn is HP.Game.HP3.HGame.ControlCreature creature && !creature.bDeleteMe) slot = s;
            }
            return players > 1 ? slot : -1;
        }

        /// <summary>Player <paramref name="slot"/>'s view camera (KWHeroController.Camera, a BaseCam), null when none.</summary>
        public Actor CameraOf(int slot)
        {
            var c = Host.ControllerOf(slot);
            if (c is KWHeroController k && k.Camera != null && !k.Camera.bDeleteMe) return k.Camera;
            return null;
        }

        const byte DT_Mesh = 2;
        readonly Dictionary<int, string[]> _skins = new Dictionary<int, string[]>();

        public void ReadActors(List<SimActorState> into)
        {
            _slotOfPawn.Clear();
            _cameraOfPawn.Clear();
            _cameraIds.Clear();
            for (int s = 0; s < SimHost.MaxPlayers; s++)
            {
                var p = ViewPawnOf(s);
                if (p == null || p.bDeleteMe) continue;
                _slotOfPawn[p.ActorId] = s;
                var cam = CameraOf(s);
                if (cam != null) { _cameraOfPawn[p.ActorId] = cam.ActorId; _cameraIds.Add(cam.ActorId); }
            }
            _views.Clear();
            Host.ReadActors(_views);
            int vi = 0;
            var actors = World.Actors;
            for (int i = 0; i < actors.Count && vi < _views.Count; i++)
            {
                var a = actors[i];
                if (a == null || a.bDeleteMe) continue;
                var v = _views[vi++];
                if (v.Id != a.ActorId) throw new InvalidOperationException("SimHost.ReadActors order changed; Hp3Simulation must follow");
                // Static actors never move: only their skeletal meshes (placed characters/props) need the presenter.
                // FB1126 T20 (hp3polish): except Lumos static meshes (LumosSparklesTrigger is bStatic): their render opacity
                // (Disappear: see-through near the lit hero) and hidden state (Appear: not drawn until lit) change.
                if (a.bStatic && (byte)a.DrawType != DT_Mesh && a.LumosType == 0) continue;
                if (a is Controller) continue;
                var s = HPSimulation.ToState(v);
                s.PlayerSlot = _slotOfPawn.TryGetValue(a.ActorId, out int slot) ? slot : -1;
                s.Name = a.ObjectName.IsNone ? null : a.ObjectName.Text;
                s.Mesh = a.Mesh.Path;
                s.StaticMesh = a.StaticMesh.Path;   // FB1126: spawned DT_StaticMesh actors (beans, the wizard card)
                s.DrawType = (byte)a.DrawType;
                s.DrawScale = a.DrawScale;
                s.Texture = a.Texture.Path;
                s.Style = (byte)a.Style;
                // H3.CHK2: a sprite whose render box lies wholly in solid space is never drawn (UE2 AActor::UpdateRenderData
                // keeps the BSP leaves the box touches, UModel::BoxLeaves; the renderer draws an actor only in its visible
                // leaves). Ch1's RetractumTarget34 (bHidden off, placed inside a wall: its SpongifyTexture icon showed on
                // the wall) is one. Replaces the FB1126 stand-in that hid every SpongifyTexture RetractumTarget sprite.
                if (!s.Hidden && SpriteInSolid(a)) s.Hidden = true;
                // FB1210 V1 (owner: "students ... not render fully (just hair)"): an actor attached to a bone of a
                // skeletal-mesh base is not drawn on its own — FLevelSceneNode::FilterActor (HP3 Engine.dll, thunk
                // !0x10305a7e) rejects it (Base set, AttachmentBone ≠ None, Base.Mesh a USkeletalMesh) and the base draws
                // it with itself, so a hidden base hides it. The hub students out of the current game state are hidden
                // (Actor.FilterForCurrentGameState) but still dress up (CustomizeGenericStudent spawns their hair on
                // Body_Head): their hair floated alone. **Inferred** field offsets (+0x4c Base, +0x98 AttachmentBone).
                if (!s.Hidden && Hp3Game.AttachedToHiddenSkeletalBase(a)) s.Hidden = true;
                // H3.5: UE2 Actor.Skins (kept in MultiSkins: the generic students' random uniforms, faces, hair colours).
                s.Skins = SimSkins.Of(a, _skins);
                // H3.CHK2: class-default Skins are not simulation fields ("no C# field"), so a mesh actor whose only materials
                // are its class's Skins was drawn with Engine.DefaultTexture — the transformation actors (McGonaCat,
                // PettiScab, DogSirius, SiriusDog, LupinWolf: VertMeshes without materials, Skins = Bink MovieTexture shaders).
                // USkeletalMeshInstance/UVertMeshInstance::GetMaterial take Owner.Skins[i] first. DT_Mesh actors only (the
                // static-mesh wizard cards' default Skins are left as they were).
                if (s.Skins == null && a.DrawType == EDrawType.DT_Mesh) s.Skins = DefaultSkins(a);
                // H3.27: VI_WizardCard.SetSkin (Skins[0] = WizardCardClass.default.Skins[0]) — the shop's cards show the card they
                // sell; the final card its outline (its class default) until VI_FinalWizardCard.Timer shows the card's.
                if (a is HP.Game.HP3.HGame.VI_WizardCard vic)
                    s.Skins = vic.WizardCardClass != null && !(vic is HP.Game.HP3.HGame.VI_FinalWizardCard fin && !fin.bShowCardSkin)
                        ? DefaultSkins(vic.WizardCardClass) : DefaultSkins(a);
                // H3.5 (Lupin's close-ups, the DADA students sitting in the air): HP3's Engine.Actor keeps KW's bAlignBottom
                // (default True; the heroes turn it off and use PrePivot Z −42 instead). With it, bCollideWorld, a physics
                // and no CT_Shape, the mesh is dropped so its bottom sits 2.5 UU below the collision cylinder
                // (USkeletalMesh::GetMeshCoords' KW drop, HP.Sim Actor.MeshAlignOffsetZ). **Not the original
                // (labelled):** the UE2 drop was not traced in HP3's Engine.dll, and the mesh bottom is taken at the mesh
                // origin (the HP3 character meshes are drawn with their lowest point within 2 UU of it) — pawns only.
                // N1 (owner: "the Grim levitates"): PHYS_None pawns get the drop too. HP2's GetMeshCoords (where the
                // Physics ≠ PHYS_None test comes from) is not HP3's: the intro's BlackDog1 is placed with PHYS_None 34.7 UU
                // above its rock (Mover37), i.e. standing on it only with the drop. **uncertain (labelled):** HP3's
                // GetMeshCoords not traced; bone-attached pawns keep their attachment placement.
                // FB1126 T18 (owner: "the triple-Alohomora wardrobe levitates"): decorations take the same drop - the Lumos
                // cabinet (HPDecoration0, bCollideWorld, placed at its cylinder's centre) floated 62 UU and showed the gargoyle
                // inside it. Only bCollideWorld decorations qualify (the other Express decorations are placed at their bottom).
                // T35: the Express gargoyle is placed on the cabinet shelf at its mesh origin.
                bool cabinetGargoyle = a is HP.Game.HP3.HGame.gargoyle && a.ObjectName == "gargoyle0"
                    && string.Equals(Map, "HP3_Adv1Express", StringComparison.OrdinalIgnoreCase);
                s.MeshOffsetZ = !cabinetGargoyle && (a is Pawn || a is Decoration) && a.bAlignBottom && a.bCollideWorld && a.AttachmentBone.IsNone
                                && a.CollideType != ECollideType.CT_Shape && (byte)a.DrawType == DT_Mesh
                    ? -(a.CollisionHeight + 2.5f) : 0f;
                s.Transparency = a.Opacity >= 1f ? 0f : a.Opacity <= 0f ? 1f : 1f - a.Opacity;
                // FB1126 T20: a Lumos_Appear static mesh is not drawn until Lumos lights it (Actor.Ue2LumosOpacity).
                if (a.Ue2LumosRenderHidden) s.Hidden = true;
                // H3.3: UE2 movement channels (APawn::UpdateMovementAnimation, HP.Sim Ue2PawnAnimation) replace the base
                // channel when fully in; FB1210 V1: while blending in or out (0 < alpha < 1, BlendChangeTime 0.25 s) they are
                // drawn as a blend stage over channel 0 by their alpha (ReadCastChannels, stage 4) — the half-alpha switch
                // snapped between the idle and walk poses each time a student started or stopped (the hubs' stutter).
                if (a is Pawn pw && pw.MoveAnimAlpha >= 1f && !pw.MoveAnimSequence.IsNone)
                {
                    s.AnimSequence = pw.MoveAnimSequence.Text;
                    s.AnimFrame = pw.MoveAnimFrame;
                }
                // N10: skeletal channel 1 (the KW jump: takeoff, air-still, landing) is a full-body override while its
                // alpha is at least half in. Not the original: no per-bone blend or tween.
                if (a is Pawn p1 && p1.Chan1Alpha >= 0.5f && !p1.Chan1Sequence.IsNone)
                {
                    s.AnimSequence = p1.Chan1Sequence.Text;
                    s.AnimFrame = p1.Chan1Frame;
                }
                // H3.4: UE2 bone attachments (held wands): drawn at the base's bone (presentation, UpdateAttachment).
                if (!a.AttachmentBone.IsNone && a.Base != null && !a.Base.bDeleteMe)
                {
                    s.AttachParentId = a.Base.ActorId;
                    s.AttachBone = a.AttachmentBone.Text;
                    s.RelX = a.RelativeLocation.X; s.RelY = a.RelativeLocation.Y; s.RelZ = a.RelativeLocation.Z;
                    s.RelPitch = a.RelativeRotation.Pitch; s.RelYaw = a.RelativeRotation.Yaw; s.RelRoll = a.RelativeRotation.Roll;
                }
                if (s.PlayerSlot >= 0 && _cameraOfPawn.TryGetValue(a.ActorId, out int camId)) s.CameraId = camId;
                if (_cameraIds.Contains(a.ActorId)) s.IsViewCamera = true;
                if (s.PlayerSlot >= 0) FillModern(ref s, a);
                into.Add(s);
            }
        }

        /// <summary>
        /// H3.9 T10 — not the original (modern controls on HP3, owner feedback FB1119 T10; docs/specs/modern-controls.md
        /// §7): the over-the-shoulder camera / crosshair fields of a player whose KWHeroController uses the modern scheme
        /// (as Hp2Simulation.FillModern): Active while KWHeroController.ModernActive, Aiming while the hero aims or is
        /// releasing (HPCharacter.IsAimingOrCasting), LockedOn with a spell-cursor target, StandardCamera while the BaseCam
        /// follows in StateStandardCam; the view rotation = the camera's (the sim's aim line).
        /// </summary>
        static void FillModern(ref SimActorState s, Actor a)
        {
            if (!(a is Pawn p) || !(p.Controller is KWHeroController kc) || !kc.bModernControls) return;
            var f = HP.Sim.ModernViewFlags.None;
            if (kc.ModernActive)
            {
                f |= HP.Sim.ModernViewFlags.Active;
                if (p is HP.Game.HP3.HGame.HPCharacter hc && hc.IsAimingOrCasting(false)) f |= HP.Sim.ModernViewFlags.Aiming;
                if (kc.Cursor is HP.Game.HP3.HGame.SpellCursor sc && sc.aCurrentTarget != null) f |= HP.Sim.ModernViewFlags.LockedOn;
                var r = kc.rCameraRot();
                s.ViewPitch = HP.Sim.ModernAim.SignedPitch(r.Pitch);
                s.ViewYaw = r.Yaw;
            }
            if (kc.Camera != null && !kc.Camera.bDeleteMe && kc.Camera.IsInState("StateStandardCam")) f |= HP.Sim.ModernViewFlags.StandardCamera;
            s.ModernFlags = (byte)f;
            s.ModernShoulder = kc.ModernShoulder;
            s.ModernCamClear = kc.ModernCamClear;
        }

        readonly List<Ue2BlendStage> _stages = new List<Ue2BlendStage>();

        /// <summary>FB1210 D2: every Dementor's main sequence, the seconds left of its tween (0 when none:
        /// (1 − TweenAlpha) / TweenRate) and the tween's progress (TweenAlpha), for ActorPresenter.Ue2TweenSource.</summary>
        public void ReadTweens(List<(int Owner, string Sequence, float Seconds, float Alpha)> into)
        {
            foreach (var a in World.Actors)
                if (a is HP.Game.HP3.HGame.Dementor d && !d.bDeleteMe && !d.AnimSequence.IsNone)
                {
                    bool tweening = d.TweenRate > 0f && d.TweenAlpha < 1f;
                    into.Add((d.ActorId, d.AnimSequence.Text, tweening ? (1f - d.TweenAlpha) / d.TweenRate : 0f, tweening ? d.TweenAlpha : 1f));
                }
        }

        /// <summary>
        /// H3.9 T8: every HPCharacter's cast channels with a sequence and a blend alpha above 0 (HGame.HPCharacter
        /// castChannel2 12 'body_root', castChannel 14 'Body_rClav'; CastChannels.cs), for ActorPresenter.Ue2ChannelSource.
        /// </summary>
        /// <summary>FB1210 V1: the blend stage of the movement channel (UE2 channel 4).</summary>
        public const int MovementBlendStage = 4;

        public void ReadCastChannels(List<(int Owner, string Bone, string Sequence, float Frame, float Alpha, int Stage)> into)
        {
            foreach (var a in World.Actors)
            {
                if (!(a is HP.Game.HP3.HGame.HPPawn p) || p.bDeleteMe) continue;
                if (p is HP.Game.HP3.HGame.HPCharacter c)
                    for (int slot = 1; slot >= 0; slot--)
                        if (c.CastChannelPose(slot, out var bone, out var seq, out var frame, out var alpha))
                            into.Add((c.ActorId, bone.Text, seq.Text, frame, alpha, c.CastChannelNumber(slot)));
                // Hero damage: the knock-back channel 22 from the root bone ("" = bone 0; HeroDamage.cs).
                if (!p.KbSeq.IsNone && p.KbAlpha > 0f)
                    into.Add((p.ActorId, "", p.KbSeq.Text, p.KbFrame, p.KbAlpha, HP.Game.HP3.HGame.HPPawn.KnockBackChannel));
                // FB1210 V1: the movement channel while it blends in or out (stage 4 = UE2 channel 4, the forward movement
                // channel; whole body from bone 0), unless channel 1 (the jump) overrides the pose.
                if (p.MoveAnimAlpha > 0f && p.MoveAnimAlpha < 1f && !p.MoveAnimSequence.IsNone && !(p.Chan1Alpha >= 0.5f && !p.Chan1Sequence.IsNone))
                    into.Add((p.ActorId, "", p.MoveAnimSequence.Text, p.MoveAnimFrame, p.MoveAnimAlpha, MovementBlendStage));
                // FB1210 D2: the Dementors' overlay channels 12 (arms up, ExitWardrobe) and 13 (BlownBack, Hit, HitRecover),
                // whole-body stages from bone 0 (DementorBoss.cs).
                if (p is HP.Game.HP3.HGame.DementorBoss db)
                {
                    _stages.Clear();
                    db.OverlayStages(_stages);
                    foreach (var st in _stages) into.Add((p.ActorId, "", st.Sequence.Text, st.Frame, st.Alpha, st.Stage));
                }
            }
        }

        /// <summary>H3.11 round 4: every actor's SetBoneRotation controllers with a turn (HP3 head look: neck and head), for
        /// ActorPresenter.Ue2BoneTurnSource.</summary>
        public void ReadBoneTurns(List<(int Owner, string Bone, int Pitch, int Yaw, int Roll, float Alpha)> into)
        {
            foreach (var a in World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                if (!a.BoneTurnBone0.IsNone && a.BoneTurnAlpha0 > 0f && (a.BoneTurn0.Pitch != 0 || a.BoneTurn0.Yaw != 0 || a.BoneTurn0.Roll != 0))
                    into.Add((a.ActorId, a.BoneTurnBone0.Text, a.BoneTurn0.Pitch, a.BoneTurn0.Yaw, a.BoneTurn0.Roll, a.BoneTurnAlpha0));
                if (!a.BoneTurnBone1.IsNone && a.BoneTurnAlpha1 > 0f && (a.BoneTurn1.Pitch != 0 || a.BoneTurn1.Yaw != 0 || a.BoneTurn1.Roll != 0))
                    into.Add((a.ActorId, a.BoneTurnBone1.Text, a.BoneTurn1.Pitch, a.BoneTurn1.Yaw, a.BoneTurn1.Roll, a.BoneTurnAlpha1));
            }
        }

        public byte[] Snapshot() => Host.Snapshot();

        public void Restore(byte[] snapshot)
        {
            Host.Restore(snapshot);
            _events.Clear();
        }

        // ============================================================================================ unported report

        readonly HashSet<string> _unportedSeen = new HashSet<string>();

        /// <summary>Unported HP3 functions reached since the last call (inert stubs; the session logs them once each).</summary>
        public List<string> TakeNewUnported()
        {
            var r = new List<string>();
            foreach (var kv in Unported.Calls())
                if (_unportedSeen.Add(kv.Key)) r.Add(kv.Key);
            return r;
        }

        // ============================================================================================ IPresentationSource

        /// <summary>
        /// H3.6: actors with an AmbientSound (HP3_Adv1Express: 18 — train track/engine, rain, creaking wood and metal,
        /// AmbientSoundActors) as HP2 does; the sounds are Bink and decode with the own decoder. Not the original: the
        /// mixer applies the UE1 ambient rules ((SoundRadius + 1) · 25 UU, SoundVolume / 255) — HP3's ALAudio ambient
        /// attenuation (UALAudioSubsystem::UpdateAmbientSounds, ALAudio.dll!0x1000a680) is not ported.
        /// </summary>
        public void ReadAmbientSounds(List<AmbientSoundState> into)
        {
            // PERF round 3: index loop (IL2CPP's List enumerator: a GC write barrier per element)
            var actors = World.Actors;
            for (int ai = 0; ai < actors.Count; ai++)
            {
                var a = actors[ai];
                if (a == null || a.bDeleteMe || a.AmbientSound.IsNone) continue;
                into.Add(new AmbientSoundState
                {
                    ActorId = a.ActorId, Sound = a.AmbientSound.Path, X = a.Location.X, Y = a.Location.Y, Z = a.Location.Z,
                    SoundRadius = a.SoundRadius, SoundVolume = a.SoundVolume, SoundPitch = a.SoundPitch,
                    // H3.8: the UE2 ambient inputs. UE2 LightBrightness is a float the HP.Sim byte field cannot hold
                    // (not loaded): a lit ambient actor's volume factor uses the byte (labelled, none in the audited levels).
                    RadiusUe2 = a.Ue2SoundRadius, FullVolume = a.bFullVolume, Occlusion = a.Ue2SoundOcclusion,
                    LightScale = a.LightType != 0 ? a.LightBrightness / 255f : 1f,
                });
            }
        }

        public void ReadEmitters(List<Hp3EmitterState> into)
        {
            foreach (var a in World.Actors)
            {
                if (!(a is HP.Game.HP3.Engine.Emitter e) || e.bDeleteMe) continue;
                var state = new Hp3EmitterState
                {
                    Id = e.ActorId, Class = e.GetType().Name, Name = e.ObjectName.IsNone ? null : e.ObjectName.Text,
                    Location = e.Location, Pitch = e.Rotation.Pitch, Yaw = e.Rotation.Yaw, Roll = e.Rotation.Roll,
                    Placed = e.bNoDelete, Hidden = e.bHidden, Killed = e.bKilled, Opacity = e.FxOpacity,
                };
                if (e is HP.Game.HP3.HGame.SpellGesture gesture)
                {
                    state.GestureSpell = gesture.GestureSpellClass?.Name;
                    state.GestureRadius = gesture.GestureRadius;
                }
                if (e.Owner is HP.Game.HP3.HGame.LumosSparklesTrigger surface)
                {
                    state.SurfaceId = surface.ActorId;
                    state.SurfaceRate = surface.AreaSparklesRate;
                }
                if (e.__LineExpression__Delegate is HP.Game.HP3.HGame.RetractumSpell spell && !spell.bDeleteMe)
                {
                    state.HasLine = true;
                    state.LineStart = spell.Start;
                    state.TimeToHit = spell.fTimeToHit;
                    state.TimeSoFar = spell.fTimeSoFar;
                    state.TimeToFill = e.fTimeToFill;
                    state.AddOverTime = e.bAddOverTime;
                    state.DeleteOverTime = e.bDeleteOverTime;
                    if (spell.TargetActor is Actor target && !target.bDeleteMe)
                    {
                        state.HasLineTarget = true;
                        state.LineTarget = target.Location;
                        state.LineTargetRadius = target switch
                        {
                            HP.Game.HP3.HGame.RetractumTarget rt => rt.fSpellEndSize,
                            HP.Game.HP3.HGame.SpellTrigger st => st.fSpellEndSize,
                            _ => target.CollisionRadius,
                        };
                    }
                }
                into.Add(state);
            }
        }

        public bool TryReadMusic(int slot, out MusicState music) { music = default; return false; }

        public SaveInfo ReadSaveInfo() => new SaveInfo { CurrentLevel = Map };

        /// <summary>The view fade of a player's controller (Engine.PlayerController.FlashScale.X = scene brightness,
        /// FlashFog = colour; driven by kwGame.FadeViewDelegate in cut scenes). H3.3.</summary>
        public bool TryReadViewFlash(int slot, out float r, out float g, out float b, out float w)
        {
            r = g = b = 0; w = 1;
            if (!(Host.ControllerOf(slot) is PlayerController pc)) return false;
            r = pc.FlashFog.X; g = pc.FlashFog.Y; b = pc.FlashFog.Z; w = pc.FlashScale.X;
            return true;
        }

        /// <summary>A KWCutScene is playing, including camera focuses that leave gameplay control active.</summary>
        public bool InCutScene(int slot) => KWCutScene.Playing(World) != null;

        /// <summary>Share the lead view when a cut scene takes control of the lead hero, not during an unlocked focus.</summary>
        public int LockedCutSceneSlot()
        {
            var scene = KWCutScene.Playing(World);
            if (scene == null) return -1;
            var leader = scene.PlayerController ?? Hp3Game.GetHeroController(World);
            return leader != null && leader.bInCutScene() ? leader.PlayerIndex : -1;
        }

        /// <summary>The cut-scene text controller of player 1's HUD (kwGame.KWCutTextController): subtitle and borders.</summary>
        KWCutTextController CutText => Hp3Game.HudOf(Hp3Game.GetHeroController(World))?.CutTextController;

        /// <summary>The subtitle shown now (KWCutTextController.strText), null when none.</summary>
        public string ReadSubtitle(int slot)
        {
            var t = CutText?.strText;
            return string.IsNullOrEmpty(t) ? null : t;
        }

        /// <summary>The cinema borders are in (cut-scene mode or a subtitle: KWCutTextController.SlideBordersIn).</summary>
        public bool BordersIn(int slot)
        {
            var c = CutText;
            return c != null && (c.bCutSceneInProgress || !string.IsNullOrEmpty(c.strText));
        }

        /// <summary>The view's field of view (the controller's FovAngle, which cut scenes change; UE2 default 85), and
        /// whether a cut scene changed it from the default.</summary>
        public float ReadFov(int slot, out bool changed)
        {
            changed = false;
            if (!(Host.ControllerOf(slot) is PlayerController pc)) return 0f;
            changed = Math.Abs(pc.FovAngle - pc.DefaultFOV) > 0.01f;
            return pc.FovAngle;
        }

        /// <summary>kwGame.CutFactory.BypassCutscene (HP3's Enter key): the last triggered scene ForceFinishes (not with
        /// NOBYPASS). True when a scene was playing.</summary>
        public bool BypassCutscene()
        {
            var cs = KWCutScene.GetLastTriggeredCutScene(World);
            if (cs == null || !cs.bInCutScene) return false;
            OutOfTick(() => { cs.ForceFinish(); return true; });
            return true;
        }

        public bool InPlayer1OnlySection() => World.InSoloSection;
    }
}
