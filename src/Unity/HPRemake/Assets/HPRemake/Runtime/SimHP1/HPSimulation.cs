using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using SimActorView = HP.Sim.ActorView;
using SimEventSim = HP.Sim.SimEvent;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The real simulation behind the Unity seam: <see cref="ISimulation"/> over <see cref="SimHost"/> (HP.Sim, the
    /// engine-free UE1 port; docs/specs/sim-core.md §9) with the HP1 game classes of HP.Game.HP1 when present.
    ///
    /// • Input: <see cref="PlayerInputFrame"/> → <see cref="DeviceInput"/> field by field (the two structs are mirrors,
    ///   button bits identical); HP.Sim's <see cref="InputMapping.ToUE1"/> applies the DefUser.ini speeds and UInput
    ///   scaling. Nothing faithful happens on the Unity side.
    /// • Actors: <see cref="SimHost.ReadActors"/> filtered to what presentation needs — non-static actors (players,
    ///   cameras, movers, decorations, spawned actors); static actors never move, the level build draws them.
    /// • Snapshots: HP.Sim's versioned world snapshot, passed through unchanged (the client restores it into its own
    ///   copy of the level).
    /// • Players: slots 0..2. Slot 0 possesses the level's own pawn (Lev_Tut1: harry0); slots 1 and 2 spawn the
    ///   game's player class next to player 0. **Not the original**: co-op players (owner's call); in HP1 they are
    ///   Harry in the simulation (Harry's class, properties and anim data) and only the presentation draws Ron's and
    ///   Hermione's meshes (ActorPresenter).
    /// </summary>
    public sealed partial class HPSimulation : ISimulation
    {
        public SimHost Host { get; }
        public World World => Host.World;
        public string Map { get; }
        /// <summary>True when HP.Game.HP1 supplied the player class (else Engine.PlayerPawn stands in for Harry).</summary>
        public bool HasGameClasses { get; }
        public Type PlayerClass => Host.PlayerClass;

        readonly DeviceInput[] _inputs = new DeviceInput[SimHost.MaxPlayers];
        readonly List<SimActorView> _views = new List<SimActorView>();
        readonly List<SimEvent> _events = new List<SimEvent>();
        readonly Stopwatch _sw = new Stopwatch();

        /// <summary>Wall time of the last <see cref="Step"/> (World.Tick only), milliseconds.</summary>
        public double LastStepMs { get; private set; }
        /// <summary>Sum and count of step times since creation (or <see cref="ResetStats"/>).</summary>
        public double TotalStepMs { get; private set; }
        public int StepsTimed { get; private set; }
        public double MaxStepMs { get; private set; }
        public double AverageStepMs => StepsTimed > 0 ? TotalStepMs / StepsTimed : 0;
        public void ResetStats() { TotalStepMs = 0; StepsTimed = 0; MaxStepMs = 0; }

        public HPSimulation(SimHost host, string map = null, bool hasGameClasses = false)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Map = map ?? host.World.LevelId;
            HasGameClasses = hasGameClasses;
        }

        // ============================================================================================ loading

        sealed class Content
        {
            public GameData Game;
            public ClassRegistry Registry;
        }

        static readonly Dictionary<string, Content> _content = new Dictionary<string, Content>(StringComparer.OrdinalIgnoreCase);
        static readonly object _contentLock = new object();

        /// <summary>
        /// The simulation's own view of the game data: a separate <see cref="GameData"/> (package readers) and
        /// <see cref="ClassRegistry"/> per HP1 root, shared by every simulation in the process (host and client mirror)
        /// but never by the presentation's content source, whose readers run on worker threads.
        /// </summary>
        static Content ContentFor(string hp1Root)
        {
            lock (_contentLock)
            {
                if (!_content.TryGetValue(hp1Root, out var c))
                {
                    var game = new GameData(GameId.HP1, hp1Root);
                    c = new Content { Game = game, Registry = ClassRegistry.Load(game) };
                    // The spell gesture templates (Engine.Gesture exports) for SpellLearnTrigger / ParticleFX patterns:
                    // HP.Game.HP1 needs them loaded once by the host, else lesson scores are 0 (hp1-magic.md §1).
                    if (HP.Game.HP1.GestureLibrary.Count == 0) HP.Game.HP1.GestureLibrary.Load(c.Registry);
                    _content[hp1Root] = c;
                }
                return c;
            }
        }

        /// <summary>The HP.Game.HP1 assembly when it is part of the build (null otherwise).</summary>
        public static Assembly GameAssembly
        {
            get
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == "HP.Game.HP1") return a;
                try { return Assembly.Load("HP.Game.HP1"); } catch (Exception) { return null; }
            }
        }

        /// <summary>
        /// Class resolver over HP.Sim's Engine classes plus every ported HP1 class, and the player class for co-op
        /// slots: the ported <c>harry</c> (HarryPotter.Harry) if present, else Engine.PlayerPawn.
        /// </summary>
        public static ClassResolver CreateResolver(out Type playerClass, bool gameClasses = true)
        {
            // HP.Game.HP1's own entry point (docs/specs/scaffold.md §4): every script class → its generated/ported class.
            var r = gameClasses ? HP.Game.HP1.Hp1Classes.CreateResolver() : new ClassResolver(new[] { typeof(Actor).Assembly });
            playerClass = r.Find("harry");
            if (playerClass != null && (!typeof(PlayerPawn).IsAssignableFrom(playerClass) || playerClass.Assembly == typeof(Actor).Assembly)) playerClass = null;
            return r;
        }

        /// <summary>
        /// Loads <paramref name="map"/> from the HP1 data at <paramref name="hp1Root"/> and begins play.
        /// <paramref name="gameClasses"/> false: HP.Sim's Engine classes only (Harry = Engine.PlayerPawn) — a debugging
        /// switch while the HP.Game.HP1 port is incomplete.
        /// </summary>
        public static HPSimulation Load(string hp1Root, string map, bool gameClasses = true)
        {
            if (string.IsNullOrEmpty(hp1Root)) throw new ArgumentNullException(nameof(hp1Root));
            var c = ContentFor(hp1Root);
            var resolver = CreateResolver(out var playerClass, gameClasses);
            World w;
            lock (_contentLock)
            {
                // HP.Game.HP1's loader also attaches the HP1 content services the ported script reads (dialog text,
                // voice durations: Hp1Content).
                w = gameClasses ? HP.Game.HP1.Hp1Classes.LoadLevel(c.Game, c.Registry, map, resolver)
                                : LevelLoader.Load(c.Game.Packages, c.Registry, map, resolver);
                w.BeginPlay();
            }
            // Story-book interludes are presentation's (GameSession: the HP1 book shows them, or the session sends the
            // done event at once): HarryPotter.TriggerGotoStoryBook must wait for StoryBookDone instead of skipping.
            var flow = gameClasses ? HP.Game.HP1.Hp1LevelFlow.Of(w) : null;
            if (flow != null) flow.SkipStoryBooks = false;
            var host = new SimHost(w);
            if (playerClass != null) host.PlayerClass = playerClass;
            return new HPSimulation(host, map, playerClass != null) { Registry = c.Registry, Game = c.Game };
        }

        // ============================================================================================ ISimulation

        public int Tick => Host.Tick;
        public int MaxPlayers => SimHost.MaxPlayers;
        public IReadOnlyList<SimEvent> Events => _events;

        /// <summary>Device frame → HP.Sim device input (mirrors; buttons bit-identical, see PlayerButtons/DeviceButtons).</summary>
        public static DeviceInput ToDevice(in PlayerInputFrame f) => new DeviceInput
        {
            aForward = f.aForward, aStrafe = f.aStrafe, aTurn = f.aTurn, aLookUp = f.aLookUp, aUp = f.aUp,
            MouseX = f.MouseX, MouseY = f.MouseY,
            Buttons = (DeviceButtons)(uint)f.Buttons,
            Pressed = (DeviceButtons)(uint)f.Pressed,
        };

        public void Step(int tick, IReadOnlyList<PlayerInputFrame> inputs)
        {
            for (int s = 0; s < _inputs.Length; s++)
                _inputs[s] = inputs != null && s < inputs.Count && Host.HasPlayer(s) ? ToDevice(inputs[s]) : default;
            _sw.Restart();
            Host.Step(tick, _inputs);
            _sw.Stop();
            LastStepMs = _sw.Elapsed.TotalMilliseconds;
            TotalStepMs += LastStepMs;
            StepsTimed++;
            if (LastStepMs > MaxStepMs) MaxStepMs = LastStepMs;
            _events.Clear();
            foreach (var e in Host.Events)
            {
                var c = Convert(tick, e);
                ScanCustomEvent(c);
                _events.Add(c);
            }
        }

        static SimEvent Convert(int tick, in SimEventSim e)
        {
            var r = new SimEvent
            {
                Tick = tick,
                ActorId = e.Source?.ActorId ?? 0,
                Type = e.Kind.ToString(),
                Data = e.Asset,
            };
            // Location where the event was emitted; the PlaySound parameters (Engine.Actor.PlaySound: Volume, Pitch, Radius,
            // Slot, bNoOverride, the sound id and GetSoundDuration) as HP.Sim's SimEvent carries them.
            r.X = e.Location.X; r.Y = e.Location.Y; r.Z = e.Location.Z;
            r.A = e.A; r.B = e.B; r.C = e.C;
            r.Volume = e.A;
            r.Pitch = e.B;
            r.Radius = e.C;
            r.Slot = e.Slot;
            r.SoundId = e.Id;
            r.Duration = e.Duration;
            r.NoOverride = e.NoOverride;
            r.SourcePlayer = e.Source is PlayerPawn pp && !SimHost.IsEditorCamera(pp) ? pp.PlayerIndex : -1;
            return r;
        }

        public bool AddPlayer(int slot)
        {
            // HP.Sim's SimHost.AddPlayer skips the UnrealEd viewport cameras (Camera35..41) itself.
            if (!Host.AddPlayer(slot)) return false;
            var pawn = Host.PawnOf(slot);
            if (PerPlayerCameras && pawn != null && pawn.bCoopSpawned) GiveOwnCamera(pawn);
            if (pawn != null) PlaceCameraBehind(pawn);
            _events.Add(new SimEvent { Tick = Tick, ActorId = pawn?.ActorId ?? 0, Type = "PlayerJoined", Data = slot.ToString() });
            return true;
        }

        /// <summary>
        /// **Not the original:** the level's intro cut scene (unported) hands the camera over next to Harry; without it
        /// PotCam0 starts at its placed spot ~900 UU away and needs seconds to catch up. On joining, a player's camera
        /// that is more than 256 UU away is moved behind the pawn at BaseCam's standard distance/height
        /// (BaseCam.PostBeginPlayIP: CameraDistance 80, CameraHeight 120); BaseCam's own tracking takes over next tick.
        /// </summary>
        void PlaceCameraBehind(PlayerPawn pawn)
        {
            var cam = CameraOf(pawn);
            if (cam == null || cam == pawn) return;
            var d = cam.Location - pawn.Location;
            if (d.X * d.X + d.Y * d.Y + d.Z * d.Z <= 256f * 256f) return;
            var loc = pawn.Location + Coords.FromRotation(new Rotator(0, pawn.Rotation.Yaw, 0)).XAxis * -80f + new Vector(0f, 0f, 120f);
            World.FarMoveActor(cam, loc, false, true);
        }

        /// <summary>Co-op players get their own camera actor (see <see cref="GiveOwnCamera"/>); false: they share player 1's.</summary>
        public bool PerPlayerCameras = true;

        static FieldInfo FieldOf(Type t, string name)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            {
                var f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>
        /// **Not the original (co-op, owner's call): one BaseCam per player.** HP1 has one camera: the level's PotCam
        /// (HPBase.BaseCam) follows the first baseHarry it finds (BaseCam.PostBeginPlayIP), and every Harry views it
        /// (Harry.PostBeginPlay → viewClass(class'BaseCam')). A co-op Harry spawned by SimHost would therefore look
        /// through player 1's camera. Here each co-op Harry gets a camera of the same class, spawned beside it (owner =
        /// the pawn, so it is removed with it); its followed pawn (BaseCam.P), the pawn's ViewTarget and baseHarry.cam
        /// are pointed at each other. Side effect of the spawn: the new camera's StartState.BeginState first binds to
        /// player 1's Harry and sends him GotoState('playerwalking') before we rebind it (a state re-entry of player 1
        /// at the moment someone joins).
        /// </summary>
        void GiveOwnCamera(PlayerPawn pawn)
        {
            var lead = Host.PawnOf(0);
            var shared = CameraOf(pawn) ?? (lead != null ? CameraOf(lead) : null);
            if (shared == null || shared == pawn) return; // no camera actor in this game/level: placeholder camera
            var fP = FieldOf(shared.GetType(), "P");
            if (fP == null || !fP.FieldType.IsInstanceOfType(pawn)) return;
            if (ReferenceEquals(fP.GetValue(shared), pawn)) return; // it is already this pawn's camera
            var back = Coords.FromRotation(pawn.Rotation).XAxis * -80f;
            // Not the original (co-op, owner 2026-11-13): BaseCam collides with the world, so ULevel::SpawnActor fails
            // ("will not fit") where the spot behind the pawn is inside geometry — on Lev2_HogFront player 2 joins 40 uu
            // beside harry0 and the spot behind him is in the wall, so player 2 kept player 1's PotCam (player 3 fitted).
            // Further spots: above the pawn, the pawn's own spot, and where the shared camera is (it fits there).
            var spots = new[] { pawn.Location + back + new Vector(0f, 0f, 60f), pawn.Location + new Vector(0f, 0f, 60f), pawn.Location, shared.Location };
            Actor cam = null;
            foreach (var spot in spots)
                if ((cam = World.SpawnActor(shared.GetType(), pawn, Name.None, spot, pawn.Rotation, null)) != null) break;
            if (cam == null) return; // nowhere fits: the player keeps sharing player 1's camera
            fP.SetValue(cam, pawn);
            pawn.ViewTarget = cam;
            var fCam = FieldOf(pawn.GetType(), "cam");
            if (fCam != null && fCam.FieldType.IsInstanceOfType(cam)) fCam.SetValue(pawn, cam);
        }

        public void RemovePlayer(int slot)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return;
            _events.Add(new SimEvent { Tick = Tick, ActorId = p.ActorId, Type = "PlayerLeft", Data = slot.ToString() });
            // Not the original (co-op): a co-op pawn's own helpers leave with it — its camera (GiveOwnCamera) and the
            // actors it spawned with itself as owner (Harry.makeCamTarget's CamTarget). Collected first: destroying
            // the pawn clears their Owner.
            var owned = p.bCoopSpawned ? World.Actors.Where(a => a != null && !a.bDeleteMe && a != p && a.Owner == p).ToList() : null;
            Host.RemovePlayer(slot);
            if (owned != null) foreach (var a in owned) if (!a.bDeleteMe) World.DestroyActor(a);
        }

        public bool HasPlayer(int slot) => Host.HasPlayer(slot);

        /// <summary>Number of actors the last <see cref="ReadActors"/> reported / skipped as static.</summary>
        public int LastReadCount { get; private set; }
        public int LastStaticSkipped { get; private set; }

        public void ReadActors(List<SimActorState> into)
        {
            _views.Clear();
            _readIds.Clear();
            Host.ReadActors(_views);
            // SimHost.ReadActors walks World.Actors skipping null/deleted actors: walk it the same way for the
            // fields ActorView does not carry (object name, mesh, camera link, bStatic).
            int vi = 0, read = 0, skipped = 0;
            var actors = World.Actors;
            for (int i = 0; i < actors.Count && vi < _views.Count; i++)
            {
                var a = actors[i];
                if (a == null || a.bDeleteMe) continue;
                var v = _views[vi++];
                if (v.Id != a.ActorId) throw new InvalidOperationException("SimHost.ReadActors order changed; HPSimulation must follow");
                if (a.bStatic) { skipped++; continue; }
                var s = ToState(v);
                s.Name = a.ObjectName.IsNone ? null : a.ObjectName.Text;
                s.Mesh = a.Mesh.Path;
                s.DrawType = (byte)a.DrawType;
                s.DrawScale = a.DrawScale;
                s.Texture = a.Texture.Path;
                s.Style = (byte)a.Style;
                s.Transparency = a.Opacity >= 1f ? 0f : a.Opacity <= 0f ? 1f : 1f - a.Opacity;
                if (a is HP.Game.HP1.Engine.AnimChannel ch && ch.Owner != null && !ch.Owner.bDeleteMe && !ch.ChannelRootBone.IsNone)
                {
                    s.ChannelOwnerId = ch.Owner.ActorId;
                    s.ChannelRootBone = ch.ChannelRootBone.Text;
                }
                if (a.LightType != 0 && a.LightBrightness != 0 && !a.bNoDelete)
                {
                    s.LightType = a.LightType; s.LightEffect = a.LightEffect; s.LightBrightness = a.LightBrightness;
                    s.LightHue = a.LightHue; s.LightSaturation = a.LightSaturation; s.LightRadius = a.LightRadius;
                }
                if (a is PlayerPawn pp && pp.PlayerIndex >= 0)
                {
                    FillModern(ref s, pp);
                    s.CameraId = CameraOf(pp)?.ActorId ?? 0;
                    var wpn = pp.Weapon;
                    // A held inventory item's own Mesh is its first-person PlayerViewMesh (Engine.Inventory.BecomeItem;
                    // None for HP1's wand): others see Inventory.ThirdPersonMesh (baseWand: HPBase.WandMesh).
                    var third = wpn is HP.Game.HP1.Engine.Inventory inv && !inv.ThirdPersonMesh.IsNone ? inv.ThirdPersonMesh : wpn?.Mesh ?? default;
                    // A hidden weapon is not drawn (baseHarry carrying an object, HarryL502 holding Fluffy's flute,
                    // baseWand.DisableWand): KW draws the held weapon at the weapon bone only while it is not bHidden.
                    if (wpn != null && !wpn.bDeleteMe && !wpn.bHidden && !third.IsNone)
                    {
                        s.WeaponMesh = third.Path;
                        s.WeaponTransparency = wpn.Opacity >= 1f ? 0f : wpn.Opacity <= 0f ? 1f : 1f - wpn.Opacity;
                    }
                }
                into.Add(s);
                _readIds.Add(s.Id);
                if (s.CameraId != 0) _cameraIds.Add(s.CameraId);
                read++;
            }
            // Flag the view cameras (they may come before or after their players in the actor list).
            // PERF round 4: over the ids noted above, not by copying every state again (same result).
            if (_cameraIds.Count > 0)
            {
                int first = into.Count - read;
                for (int j = 0; j < _readIds.Count; j++)
                    if (_cameraIds.Contains(_readIds[j])) { int k = first + j; var c = into[k]; c.IsViewCamera = true; into[k] = c; }
                _cameraIds.Clear();
            }
            _readIds.Clear();
            LastReadCount = read;
            LastStaticSkipped = skipped;
        }

        readonly HashSet<int> _cameraIds = new HashSet<int>();
        readonly List<int> _readIds = new List<int>();

        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2.7): the presentation
        /// fields of a Harry using the modern scheme (camera/crosshair); untouched otherwise.
        /// </summary>
        public static void FillModern(ref SimActorState s, Actor a)
        {
            if (!(a is HP.Game.HP1.HPBase.baseHarry h) || !h.bModernControls) return;
            var f = ModernViewFlags.None;
            if (h.ModernActive)
            {
                f |= ModernViewFlags.Active;
                if (h.IsInState("playeraiming"))
                {
                    f |= ModernViewFlags.Aiming;
                    if (h.rectarget != null && !h.rectarget.bDeleteMe && h.rectarget.Victim != null) f |= ModernViewFlags.LockedOn;
                }
            }
            if (h.Cam != null && !h.Cam.bDeleteMe && h.Cam.IsInState("Standardstate")) f |= ModernViewFlags.StandardCamera;
            s.ModernFlags = (byte)f;
            s.ModernShoulder = h.ModernShoulder;
            s.ModernCamClear = h.ModernCamClear;
        }

        public static SimActorState ToState(in SimActorView v) => new SimActorState
        {
            Id = v.Id,
            PlayerSlot = v.PlayerSlot,
            ClassName = v.ClassName,
            X = v.Location.X, Y = v.Location.Y, Z = v.Location.Z,
            Pitch = v.Rotation.Pitch, Yaw = v.Rotation.Yaw, Roll = v.Rotation.Roll,
            ViewPitch = v.ViewRotation.Pitch, ViewYaw = v.ViewRotation.Yaw,
            VelX = v.Velocity.X, VelY = v.Velocity.Y, VelZ = v.Velocity.Z,
            CollisionRadius = v.CollisionRadius, CollisionHeight = v.CollisionHeight,
            Physics = (byte)v.Physics,
            AnimSequence = v.AnimSequence,
            AnimFrame = v.AnimFrame, AnimRate = v.AnimRate,
            AnimMove = v.AnimMove,
            Hidden = v.Hidden,
            TeleportCount = v.TeleportCount,
            MeshOffsetZ = v.MeshOffsetZ,
            PrePivotX = v.PrePivot.X, PrePivotY = v.PrePivot.Y, PrePivotZ = v.PrePivot.Z,
        };

        static readonly Dictionary<Type, FieldInfo> _camField = new Dictionary<Type, FieldInfo>();

        /// <summary>
        /// The camera actor of a player: HP1's baseHarry.cam (HPBase.baseHarry "var BaseCam cam;") when the ported
        /// class has it, else PlayerPawn.ViewTarget. Null = the presentation's placeholder camera.
        /// </summary>
        public static Actor CameraOf(PlayerPawn p)
        {
            var t = p.GetType();
            FieldInfo f;
            lock (_camField)
            {
                if (!_camField.TryGetValue(t, out f))
                {
                    for (var c = t; c != null && f == null && c != typeof(PlayerPawn); c = c.BaseType)
                        f = c.GetField("cam", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                    if (f != null && !typeof(Actor).IsAssignableFrom(f.FieldType)) f = null;
                    _camField[t] = f;
                }
            }
            var cam = f?.GetValue(p) as Actor;
            if (cam != null && !cam.bDeleteMe) return cam;
            return p.ViewTarget != null && !p.ViewTarget.bDeleteMe ? p.ViewTarget : null;
        }

        public byte[] Snapshot() => Host.Snapshot();

        /// <summary>
        /// Not the original (owner's option, hp1-tut3-sim.md §4f): "Lesson attempts: one" — the first passed draw ends a
        /// spell lesson. A host setting: World options are not in snapshots, so this simulation re-applies it to its
        /// world whenever it is set and after every <see cref="Restore"/> (a new level gets a new simulation, which the
        /// session sets again). Clients do not simulate, so online the host's value rules.
        /// </summary>
        public bool LessonOneAttempt
        {
            get => _lessonOneAttempt;
            set { _lessonOneAttempt = value; ApplyWorldOptions(); }
        }
        bool _lessonOneAttempt;

        void ApplyWorldOptions()
        {
            World?.SetOption(HP.Game.HP1.HPBase.SpellLearnTrigger.LessonOneAttemptOption, _lessonOneAttempt);
            // K5 (owner 2026-11-13, not the original): Harry screams only on deep falls (Harry.DeepFallScreamOption).
            World?.SetOption(HP.Game.HP1.HarryPotter.Harry.DeepFallScreamOption, true);
        }

        public void Restore(byte[] snapshot)
        {
            Host.Restore(snapshot);
            ApplyWorldOptions();
            _events.Clear();
            _travel = null;
            _save = null;
            _broomSkipped = null;
            _storyBooks.Clear();
        }
    }
}
