using System;
using System.Collections.Generic;
using HP.Sim.Collision;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// The simulation world (UE1 ULevel + the engine globals it uses). Fixed tick, deterministic, serialisable via
    /// <see cref="Snapshot"/>. Tick order = actor list order (level actors as stored in the map, spawned actors appended).
    /// </summary>
    public sealed partial class World
    {
        /// <summary>The actor list (ULevel.Actors). Index 0 is the LevelInfo. Destroyed slots are removed at the end of a tick.</summary>
        public readonly List<Actor> Actors = new List<Actor>();
        public LevelInfo Level { get; private set; }
        /// <summary>BSP of the level (ULevel.Model); null for an empty test world (no world collision).</summary>
        public BspModel Model;
        /// <summary>Mesh animation data (presentation-independent).</summary>
        public IAnimData Anims;
        /// <summary>Sound/music durations (content; GetSoundDuration, non-looping songs). Null = all durations 0.</summary>
        public ISoundData Sounds;
        /// <summary>Texture properties (content; Texture.FootstepSound, PolyFlags). Null = class defaults.</summary>
        public ITextureData Textures;
        /// <summary>The engine RNG (msvcrt rand), part of the snapshot.</summary>
        public readonly SimRandom Random = new SimRandom();
        /// <summary>Tick parity (ULevel.Ticked); an actor whose bTicked equals it has been ticked this frame.</summary>
        public bool Ticked;
        /// <summary>
        /// The original run without an audio device (launcher -nosound, as every golden recording): no song ever
        /// finishes, so PlayerPawn.bSongFinished stays false and MusicEvents waiting for their song keep waiting
        /// (Lev5_fluffy MusicEvent2 waits until FluffyMusic cancels it). Off for play (songs end by their length).
        /// </summary>
        public bool bNoSoundDevice;
        /// <summary>KW "special pause" (Level+0x111c in AActor::Tick); actors without bCanMoveInSpecialPause freeze.</summary>
        public bool bSpecialPause;
        /// <summary>64-bit fixed-point game time, 2^-32 s units (ULevel::Tick Engine.dll!0xb6a90, ULevel+0xdc).</summary>
        public long TimeFixed;
        /// <summary>Ticks run so far.</summary>
        public long FrameCount;
        /// <summary>First actor index that is ticked (ULevel.iFirstDynamicActor; static actors before it are skipped).</summary>
        public int iFirstDynamicActor;
        /// <summary>Identity of the loaded level, checked when a snapshot is applied.</summary>
        public string LevelId = "";
        /// <summary>Counter for spawned actor object names.</summary>
        public int SpawnCounter;
        /// <summary>Next <see cref="Actor.ActorId"/> to hand out.</summary>
        public int NextActorId = 1;
        /// <summary>Per-player input of the current tick (index = PlayerPawn.PlayerIndex). Not part of snapshots.</summary>
        public readonly List<InputFrame> Inputs = new List<InputFrame>();
        /// <summary>H3.2: the player slot SimHost is spawning a UE2 player controller for (−1 otherwise); read by
        /// PlayerController.PreBeginPlay. Only set during that SpawnActor call.</summary>
        public int PendingPlayerIndex = -1;
        /// <summary>Events produced during the last tick (consumed by presentation, never by the sim).</summary>
        public readonly List<SimEvent> Events = new List<SimEvent>();
        /// <summary>
        /// Game options the host sets (names defined by the game layer, e.g. HP1 SpellLearnTrigger.LessonOneAttemptOption).
        /// Not the original: modern / owner's options. Not part of snapshots: the host sets them again on every world it
        /// creates or restores; clients do not simulate.
        /// </summary>
        public readonly HashSet<string> Options = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>True when the game option <paramref name="name"/> is on.</summary>
        public bool HasOption(string name) => Options.Contains(name);
        /// <summary>Turns the game option <paramref name="name"/> on or off.</summary>
        public void SetOption(string name, bool on) { if (on) Options.Add(name); else Options.Remove(name); }

        /// <summary>True while ULevel::Tick runs the actor loop.</summary>
        public bool InTick { get; private set; }

        /// <summary>Brush models of movers/brushes by object path (content, not state).</summary>
        public readonly Dictionary<ObjRef, BspModel> BrushModels = new Dictionary<ObjRef, BspModel>();
        public BspModel GetBrushModel(ObjRef brush) => BrushModels.TryGetValue(brush, out var m) ? m : null;

        public World() { }

        /// <summary>Creates the LevelInfo (actor 0). Use before adding level actors.</summary>
        public LevelInfo CreateLevelInfo(Type levelInfoClass = null)
        {
            var li = (LevelInfo)Activator.CreateInstance(levelInfoClass ?? typeof(LevelInfo));
            li.XLevel = this;
            li.ObjectName = "LevelInfo0";
            li.ActorId = NextActorId++;
            li.Level = li;
            Level = li;
            Actors.Insert(0, li);
            ActorListStamp++; // PERF round 4 (SimHost player index)
            return li;
        }

        internal void SetLevel(LevelInfo li) { Level = li; }

        public void Emit(SimEvent e) => Events.Add(e);

        /// <summary>
        /// The input frame of a player slot for this tick. During a player-1-only section (co-op AD1, not the original,
        /// SoloSection.cs) and while player 1 is in a cut scene (co-op, owner 2026-11-12, CoopRules.cs) slots ≥ 1 get the
        /// empty frame.
        /// </summary>
        public InputFrame GetInput(int playerIndex)
        {
            if (!(playerIndex >= 0 && playerIndex < Inputs.Count && !(playerIndex >= 1 && (InSoloSection || InCoopCutScene)))) return InputFrame.Empty;
            var f = Inputs[playerIndex];
            // Co-op gather triggers (not the original, owner 2026-11-19, CoopRules.cs): a player frozen at a held party
            // volume turns and looks but does not move. Never set with one player.
            if (_coopFrozenMask != 0 && playerIndex < 32 && (_coopFrozenMask & (1u << playerIndex)) != 0) CoopFreezeInput(ref f);
            return f;
        }

        public void SetInput(int playerIndex, InputFrame frame)
        {
            while (Inputs.Count <= playerIndex) Inputs.Add(InputFrame.Empty);
            Inputs[playerIndex] = frame;
        }

        // --------------------------------------------------------------------------------------------------
        // Tick

        /// <summary>
        /// ULevel::Tick (Engine.dll!0xb6a90): clamps DeltaSeconds to [0.005, 0.1], scales by Level.TimeDilation,
        /// advances Level.TimeSeconds (64-bit fixed point), ticks every dynamic actor in list order (actors spawned
        /// during the loop are appended and ticked in the same pass), flips the tick parity.
        /// </summary>
        /// <summary>
        /// Profiling only (null in play, not saved): called after each actor's TickActor in the level loop with the
        /// Stopwatch ticks it took (inclusive of anything it ticked first, e.g. its owner).
        /// </summary>
        [NonSnapshot] public System.Action<Actor, long> TickTimer;

        public void Tick(float DeltaSeconds, ELevelTick TickType = ELevelTick.LEVELTICK_All)
        {
            Events.Clear();
            InvalidateColliders();
            if (DeltaSeconds < 0.005f) DeltaSeconds = 0.005f;
            else if (0.1f <= DeltaSeconds) DeltaSeconds = 0.1f;
            DeltaSeconds = DeltaSeconds * Level.TimeDilation;
            // TimeSeconds: int64 += ftol(DeltaSeconds * 2^32); TimeSeconds = (float)(int64 * 2^-32).
            TimeFixed += (long)((double)DeltaSeconds * 4294967296.0);
            Level.TimeSeconds = (float)(TimeFixed * (1.0 / 4294967296.0));
            // Not the original (co-op, owner 2026-11-12): cut-scene hiding/placement and held party volumes (CoopRules.cs).
            CoopSync();

            InTick = true;
            var timer = TickTimer;
            for (int i = iFirstDynamicActor; i < Actors.Count; i++)
            {
                var a = Actors[i];
                if (a == null || a.bDeleteMe) continue;
                if (timer == null) a.TickActor(DeltaSeconds, TickType);
                else
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    a.TickActor(DeltaSeconds, TickType);
                    timer(a, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                }
            }
            InTick = false;
            // Audio device update after the level tick: non-looping songs end (PlayerPawn.bSongFinished).
            float realDt = Level.TimeDilation != 0f ? DeltaSeconds / Level.TimeDilation : DeltaSeconds;
            for (int i = iFirstDynamicActor; i < Actors.Count; i++)
                if (Actors[i] is PlayerPawn pp && !pp.bDeleteMe && !bNoSoundDevice) pp.UpdateSong(realDt);
            Ticked = !Ticked;
            FrameCount++;
            CompactActors();
        }

        void CompactActors()
        {
            int w = 0;
            for (int r = 0; r < Actors.Count; r++)
            {
                var a = Actors[r];
                if (a == null || a.bDeleteMe) { if (r < iFirstDynamicActor) iFirstDynamicActor--; continue; }
                Actors[w++] = a;
            }
            if (w < Actors.Count) { Actors.RemoveRange(w, Actors.Count - w); InvalidateColliders(); }
        }

        // --------------------------------------------------------------------------------------------------
        // Queries

        /// <summary>AllActors(class, MatchTag) iterator in actor list order (snapshot of the list).</summary>
        public IEnumerable<T> AllActors<T>(Name matchTag = default) where T : Actor
        {
            if (InTick)
            {
                // AActor::execAllActors walks the level's actor array by index: actors spawned during the loop are
                // visited too. Nothing is removed from the list during a tick (compaction runs at its end).
                for (int i = 0; i < Actors.Count; i++)
                {
                    var a = Actors[i];
                    if (a is T t && !a.bDeleteMe && (matchTag.IsNone || a.Tag == matchTag)) yield return t;
                }
                yield break;
            }
            var copy = Actors.ToArray(); // outside a tick DestroyActor compacts at once
            foreach (var a in copy)
                if (a is T t && !a.bDeleteMe && (matchTag.IsNone || a.Tag == matchTag)) yield return t;
        }

        /// <summary>
        /// Level.PawnList order: Pawn.AddPawn (PreBeginPlay) pushes each pawn at the head, so the list runs from the
        /// most recently added pawn back. Approximated by the reverse actor-list order (**uncertain**: pawns whose script
        /// skips AddPawn are listed too).
        /// </summary>
        public IEnumerable<Pawn> PawnList()
        {
            var copy = Actors.ToArray();
            for (int i = copy.Length - 1; i >= 0; i--)
                if (copy[i] is Pawn p && !p.bDeleteMe) yield return p;
        }

        public Actor FindActor(Name objectName)
        {
            foreach (var a in Actors) if (a != null && a.ObjectName == objectName) return a;
            return null;
        }

        // --------------------------------------------------------------------------------------------------
        // Spawn / destroy (ULevel::SpawnActor / DestroyActor; UE1 order of notifications)

        /// <summary>
        /// Adds an already constructed level actor (map load). Call <see cref="BeginPlay"/> after all are added.
        /// </summary>
        public T AddLevelActor<T>(T a) where T : Actor
        {
            a.XLevel = this;
            a.Level = Level;
            a.bTicked = !Ticked;
            if (a.ActorId == 0) a.ActorId = NextActorId++;
            Actors.Add(a);
            InvalidateColliders();
            return a;
        }

        /// <summary>
        /// ULevel::SpawnActor: construct with class defaults, place, append to the list, then Spawned, PreBeginPlay,
        /// BeginPlay, SetActorZone, PostBeginPlay, SetInitialState and FindBase (for PHYS_None/Rotating actors that
        /// collide with the world). The world fit (FindSpot) is checked first (M3 finish); encroachment by blocking
        /// actors at spawn is not modelled (**uncertain**).
        /// </summary>
        public Actor SpawnActor(Type cls, Actor owner, Name tag, Vector location, Rotator rotation, Pawn instigator)
        {
            if (!typeof(Actor).IsAssignableFrom(cls)) throw new ArgumentException($"{cls} is not an actor class");
            var a = (Actor)Activator.CreateInstance(cls);
            if (a.bStatic || a.bNoDelete) return null;
            // ULevel::SpawnActor (Engine.dll!0xa6280): a class that collides with the world (or bCollideWhenPlacing)
            // must fit: FindSpot(GetCylinderExtent, Location) moves it out of the geometry, else the spawn fails ("will
            // not fit"). UnrealScript's Spawn never passes bNoCollisionFail. (A wizard card spawned 9.5 uu into the floor
            // of Lev_Tut1's card room is lifted onto it.)
            if (a.bCollideWorld || a.bCollideWhenPlacing)
            {
                if (!FindSpot(a.GetCylinderExtent(), ref location)) return null;
            }
            a.XLevel = this;
            a.Level = Level;
            a.ObjectName = MakeUniqueName(cls.Name);
            a.ActorId = NextActorId++;
            a.Location = location;
            a.OldLocation = location;
            a.Rotation = rotation;
            a.Tag = tag.IsNone ? (Name)cls.Name : tag;
            a.Instigator = instigator;
            a.bTicked = !Ticked; // not yet ticked this frame
            // FB1126 T34: HP3 Engine.Actor.default.TransientSoundPitch = 1.0 (a float, 1 = normal; inherited unchanged by
            // all 852 HP3 classes, work/hp3/defaults). HP.Sim's Actor carries HP1's byte 64; placed actors get the class
            // defaults from the package, spawned ones did not, so the spawned HPCam's PlaySound (narrator lines, Lupin
            // off-screen) asked for pitch 64 and the device clamped it to 2.0 (an octave up).
            if (IsUE2) a.TransientSoundPitch = 1f;
            Actors.Add(a);
            InvalidateColliders();
            // Not the original (M4.7 online prediction): an actor a predicted actor spawns during a predicted tick is predicted too.
            if (PredictingSubset && owner != null && owner.bPredicted) a.bPredicted = true;
            if (owner != null) a.SetOwner(owner);
            a.NativeSpawned();
            a.Spawned();
            a.PreBeginPlay();
            if (a.bDeleteMe) return null;
            a.BeginPlay();
            if (a.bDeleteMe) return null;
            SetActorZone(a, false, true);
            a.PostBeginPlay();
            if (a.bDeleteMe) return null;
            if (IsUE2) a.Ue2SetAnimNotifys(); // H3.8: ULevel::SpawnActor → AActor::SetAnimNotifys
            a.SetInitialState();
            if (a.Base == null && a.bCollideWorld && (a.Physics == EPhysics.PHYS_None || a.Physics == EPhysics.PHYS_Rotating)) a.FindBase();
            return a.bDeleteMe ? null : a;
        }

        /// <summary>
        /// Per-class name counters (UClass::ClassUnique of MakeUniqueObjectName), part of the snapshot.
        /// </summary>
        public readonly SortedDictionary<string, int> ClassUnique = new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// UObject::MakeUniqueObjectName (Core): class name without trailing digits + the class's ClassUnique++, skipping names already used in the level (names are
        /// case-insensitive, so a spawned "CamTarget0" never collides with a placed "camtarget0").
        /// </summary>
        public Name MakeUniqueName(string className)
        {
            ClassUnique.TryGetValue(className, out int n);
            // The base name is the class name without its trailing digits (class gen_fem_2 spawns gen_fem_4 after the
            // placed gen_fem_0..3, intro@8); the counter stays per class.
            string baseName = className.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            Name name;
            do { name = baseName + n++; SpawnCounter++; } while (FindActor(name) != null);
            ClassUnique[className] = n;
            return name;
        }

        /// <summary>
        /// ULevel::DestroyActor: refuses bStatic/bNoDelete; Destroyed event, untouch, unbase dependants, owner's
        /// LostChild, then bDeleteMe (the slot is removed at the end of the tick).
        /// </summary>
        public bool DestroyActor(Actor a)
        {
            if (a == null || a.bDeleteMe) return true;
            if (a.bStatic || a.bNoDelete) return false;
            // ULevel::DestroyActor (Engine.dll!0xa6fa0): an actor in a state that probes EndState gets EndState first
            // (a destroyed Flipendo reticle stops its effect in seeking.EndState, then again in Destroyed: two
            // spell_off_target3 plays, tut1b_barrel@805); a GotoState/destroy inside it ends the destruction.
            if (!a.GetStateName().IsNone && a.IsProbing("EndState") && !a.InEndState)
            {
                a.InEndState = true;
                a.EndState();
                a.InEndState = false;
                if (a.bDeleteMe) return true;
            }
            a.Destroyed();
            if (a.bDeleteMe) return true;
            // H3.5, UE2: Engine.Pawn.Destroyed's Controller.PawnDied(self) — a player's controller lets go of the pawn, an AI
            // controller is destroyed with it (Engine.Controller.PawnDied). Done here for every HP3 pawn: the HP3 script
            // chains of Destroyed do not all reach Engine.Pawn's (not the original as a call site; the effect is its).
            if (IsUE2 && a is Engine.Pawn dp && dp.Controller != null && !dp.Controller.bDeleteMe && dp.Controller.Pawn == dp)
            {
                var ctrl = dp.Controller;
                ctrl.SetLocation(dp.Location);
                ctrl.Pawn = null;
                dp.Controller = null;
                if (!(ctrl is Engine.PlayerController)) DestroyActor(ctrl);
            }
            // ULevel::DestroyActor (Engine.dll!0xa6fa0, M4.1): for every other actor, one owned by the dying actor loses its
            // owner; otherwise every touch slot holding the dying actor ends with dying.EndTouch(other, bNoNotifySelf=1)
            // (the other side gets UnTouch, the dying actor none). The dying actor's own slots for actors that do not list
            // it are NOT cleared — so a projectile destroyed in its own Touch still lets AActor::BeginTouch notify the
            // touched actor (Lev_Tut3's Alohomora on the lesson door's spellTrigger, x6@8007). Owned actors are skipped by
            // the touch loop, as in the decompile.
            foreach (var other in Actors.ToArray())
            {
                if (other == null || other == a) continue;
                if (other.Owner == a) { other.Owner = null; continue; }
                for (int k = 0; k < 4; k++)
                    if (other.Touching[k] == a) { a.EndTouch(other, true); if (a.bDeleteMe) return true; }
            }
            foreach (var other in Actors)
            {
                if (other == null || other == a) continue;
                if (other.Base == a) other.SetBase(null, true);
            }
            if (a.Base != null) a.SetBase(null, false);
            if (a.Owner != null) a.Owner.LostChild(a);
            a.bDeleteMe = true;
            InvalidateColliders();
            if (!InTick) CompactActors();
            return true;
        }

        /// <summary>
        /// Level start (UGameEngine::LoadMap order): PreBeginPlay, BeginPlay for all; zones; PostBeginPlay;
        /// SetInitialState; the initial bases (<see cref="SetInitialBases"/>). Then iFirstDynamicActor.
        /// Loaded actors are marked as ticked for the first frame (first-frame rule, M3).
        /// **uncertain**: HP1's exact order not traced (no gameplay in M2 depends on it).
        /// </summary>
        /// <summary>
        /// UGameEngine::LoadMap's base pass (Engine.dll!0x9c0b0, after SetInitialState; M4.0, found by the map smoke
        /// traces): for every actor of the list in order — with an AttachTag: SetBase(the first actor whose Tag is that
        /// AttachTag, no notify); otherwise, without a base, colliding with the world, a Decoration, Inventory or Pawn in
        /// PHYS_None or PHYS_Rotating: FindBase, and a base on the level itself (the LevelInfo, i.e. the BSP) is cleared
        /// again (SetBase(None), no notify). So placed props and pawns standing on the world start with Base = None
        /// (Lev_Tut1's knights and beans), on a mover or another actor with that actor.
        /// </summary>
        void SetInitialBases()
        {
            for (int i = 0; i < Actors.Count; i++)
            {
                var a = Actors[i];
                if (a == null || a.bDeleteMe) continue;
                if (!a.AttachTag.IsNone)
                {
                    foreach (var b in Actors)
                        if (b != null && !b.bDeleteMe && b.Tag == a.AttachTag) { a.SetBase(b, false); break; }
                }
                else if (a.Base == null && a.bCollideWorld && (a.IsA("Decoration") || a.IsA("Inventory") || a.IsA("Pawn"))
                         && (a.Physics == EPhysics.PHYS_None || a.Physics == EPhysics.PHYS_Rotating))
                {
                    a.FindBase();
                    if (a.Base != null && a.Base == Level) a.SetBase(null, false);
                }
            }
        }

        public void BeginPlay()
        {
            SortActorList();
            // H2.1: HP2's LoadMap screens actors by GState after the sort, before BeginPlay (not for Entry).
            if (IsKwV79 && !string.Equals(LevelId, "Entry", StringComparison.OrdinalIgnoreCase)) ScreenActorsByGameState();
            // H2.2: Engine.LevelInfo.PlayerHarryActor is set natively (no script assigns it) and is read by PreBeginPlay
            // functions (hgame.HPawn.PreBeginPlay); **uncertain** where the native sets it — taken as the map's own player
            // pawn (the first PlayerPawn that is not an editor camera) before PreBeginPlay.
            if (IsKwV79 && Level != null && Level.PlayerHarryActor == null)
                foreach (var a in Actors)
                    if (a is Engine.PlayerPawn pp && !pp.bDeleteMe && !SimHost.IsEditorCamera(pp)) { Level.PlayerHarryActor = pp; break; }
            // K16 (owner 2026-11-13): UnrealEd viewport cameras saved in a map (Engine.Camera, Texture S_Camera — the floating
            // "eye") are never seen or hit in the original game. Not the original as a mechanism (**uncertain**: where the
            // original drops them is not located; the effect is the original's): hidden, no collision, not a spell target.
            if (!IsUE2)
                foreach (var a in Actors)
                    if (a is Engine.PlayerPawn cam && !cam.bDeleteMe && SimHost.IsEditorCamera(cam) && cam.PlayerIndex < 0)
                    {
                        cam.bHidden = true;
                        cam.bProjTarget = false;
                        cam.SetCollision(false, false, false);
                    }
            // H3.5: HP3's game state (KWGame.InitGame) and every actor's FilterForCurrentGameState before BeginPlay.
            if (IsUE2 && Level != null)
            {
                InitUe2GameState();
                foreach (var a in Actors.ToArray()) if (a != null && !a.bDeleteMe) a.FilterForCurrentGameState();
            }
            InvalidateColliders();
            if (Level != null) Level.TimeSeconds = 0f; // UGameEngine::LoadMap clears LevelInfo.TimeSeconds
            var list = Actors.ToArray();
            // H3.3: UE2 LevelInfo.bStartup is set while the map's actors begin play (UGameEngine::LoadMap); placed pawns
            // spawn their AI controllers only then (Engine.Pawn.PostBeginPlay). HP3 worlds only.
            if (IsUE2 && Level != null) Level.bStartup = true;
            foreach (var a in list) if (!a.bDeleteMe) a.PreBeginPlay();
            foreach (var a in list) if (!a.bDeleteMe) a.BeginPlay();
            foreach (var a in list) if (!a.bDeleteMe) SetActorZone(a, true, true);
            foreach (var a in list) if (!a.bDeleteMe) a.PostBeginPlay();
            foreach (var a in list) if (!a.bDeleteMe) a.SetInitialState();
            // FB1119 L64 (owner feedback: the Grand Staircase plays several songs at once): in the original a trigger screened
            // out of the current GState (Engine.Triggers.OnResolveGameState: Disable('Trigger')) stays deaf to Trigger after
            // the load — reference launcher, Grandstaircase_hub in GSTATE130: the level-start "Trigger GrandStairMusic" sets
            // Triggered only on NewMusicTrigger2 (in the state), not on NewMusicTrigger5/10 (screened out). Here
            // SetInitialState's GotoState resets the probe mask after the screening. **Not the original (labelled) /
            // uncertain mechanism:** the screened Triggers' 'Trigger' probe is disabled again here; where the original keeps
            // it disabled (load order or probe handling) is not located — the observed effect is reproduced.
            if (IsKwV79)
                foreach (var a in list)
                    if (!a.bDeleteMe && a is Engine.Triggers && !a.bInCurrentGameState) a.Disable("Trigger");
            if (IsUE2 && Level != null) Level.bStartup = false;
            // H3.8: UGameEngine::LoadMap ends with AActor::SetAnimNotifys for every actor (AddAnimNotifys: footsteps...).
            if (IsUE2) foreach (var a in Actors.ToArray()) if (a != null && !a.bDeleteMe) a.Ue2SetAnimNotifys();
            SetInitialBases();
            CompactActors();
            // First-frame rule: the original ticks no actor in the first frame after a map load — every actor present
            // at the end of the load (placed ones and those their BeginPlay chain spawned: narrator, wand, HUD, camera
            // target...) is already marked ticked for the level's current parity, so AActor::Tick skips it once. With
            // it simulation tick k = reference-launcher frame k and Level.TimeSeconds = the trace's time column (every
            // frame of tut1_long.csv; docs/specs/hp1-cutscenes.md §6). The first World.Tick still advances the clock;
            // actors spawned afterwards (co-op players, gameplay spawns) tick in the frame they appear, as before.
            foreach (var a in Actors) a.bTicked = Ticked;
        }

        /// <summary>HP3: the URL's ?GameState= option for the next BeginPlay (KWGame.ProcessServerTravel carries the current
        /// state into the next map); null/empty = none.</summary>
        public string Ue2GameStateOption;

        /// <summary>
        /// kwGame.KWGame.InitGame, the game-state part: the URL's GameState option, else LevelInfo.DefaultGameState, else
        /// "GSTATE000"; then SetGameState (H3.5).
        /// </summary>
        public void InitUe2GameState()
        {
            string opt = Ue2GameStateOption;
            if (string.IsNullOrEmpty(opt)) opt = Level.DefaultGameState;
            if (string.IsNullOrEmpty(opt)) opt = "GSTATE000";
            Level.SetGameState(opt);
        }

        /// <summary>First bStatic+bAlwaysRelevant actor (ULevel+0x114).</summary>
        public int iFirstNetRelevantActor;

        /// <summary>
        /// UGameEngine::LoadMap actor sort (Engine.dll!0x9c0b0): Actors[0] (LevelInfo) and Actors[1] (builder brush) stay,
        /// then static actors without bAlwaysRelevant, then static bAlwaysRelevant ones (iFirstNetRelevantActor), then
        /// every non-static actor in its original order (iFirstDynamicActor). Only actors from iFirstDynamicActor on
        /// are ticked, so the tick order is the map order of the dynamic actors.
        /// </summary>
        public void SortActorList()
        {
            if (Actors.Count < 2) { iFirstDynamicActor = Actors.Count; return; }
            var src = Actors.ToArray();
            // The builder brush is Actors[1] in a map; hand-built worlds may not have one.
            int head = src[1] is Brush ? 2 : 1;
            var res = new List<Actor>(src.Length);
            for (int i = 0; i < head; i++) res.Add(src[i]);
            for (int i = head; i < src.Length; i++) if (src[i] != null && src[i].bStatic && !src[i].bAlwaysRelevant) res.Add(src[i]);
            iFirstNetRelevantActor = res.Count;
            for (int i = head; i < src.Length; i++) if (src[i] != null && src[i].bStatic && src[i].bAlwaysRelevant) res.Add(src[i]);
            iFirstDynamicActor = res.Count;
            for (int i = head; i < src.Length; i++) if (src[i] != null && !src[i].bStatic) res.Add(src[i]);
            Actors.Clear();
            Actors.AddRange(res);
            ActorListStamp++; // PERF round 4 (SimHost player index)
        }
    }
}
