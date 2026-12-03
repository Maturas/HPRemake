using System;
using System.Collections.Generic;
using System.Diagnostics;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using SimActorView = HP.Sim.ActorView;
using SimEventSim = HP.Sim.SimEvent;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The HP2 (Chamber of Secrets, PC) simulation behind the Unity seam: <see cref="ISimulation"/> over HP.Sim's
    /// <see cref="SimHost"/> with the classes of HP.Game.HP2 (H2.1–H2.5 ported, the rest generated inert stubs).
    /// The HP2 counterpart of <see cref="HPSimulation"/>; it reuses that adapter's input mapping and actor-state helpers.
    ///
    /// • Loading: <see cref="Hp2LevelFlow.LoadWithTravel"/> — travel properties (the GState above all) are applied to the
    ///   map's Harry before BeginPlay, because HP2 screens actors by game state at BeginPlay (H2.4).
    /// • Level changes: <see cref="Hp2LevelFlow.CaptureTravel"/> at the change (PreClientTravel: HUD counters into the
    ///   travel arrays), handed to the next map's load (<see cref="TakeOutgoingTravel"/>). <see cref="ILevelFlow.ApplyTravel"/>
    ///   is therefore a no-op for HP2 (the values are already in before BeginPlay).
    /// • Presentation: poses, ambient sounds, view flash, cut-scene flag, subtitles (CutSceneManager.strText) and a
    ///   counter view for the simplified HUD (<see cref="ReadHud"/>). Music, particles and the original HUD drawing are
    ///   not ported for HP2 yet (labelled at the presentation).
    /// • Robustness (not the original): an exception thrown by a tick is caught and reported once per message
    ///   (<see cref="SimError"/>); unported functions are inert stubs (HP.Game.HP2.Unported), reported through
    ///   <see cref="TakeNewUnported"/>.
    /// </summary>
    public sealed class Hp2Simulation : ISimulation, IPresentationSource, ILevelFlow, IFxFeed
    {
        public SimHost Host { get; }
        public World World => Host.World;
        public string Map { get; }
        public ClassRegistry Registry { get; }
        public GameData Game { get; }

        readonly DeviceInput[] _inputs = new DeviceInput[SimHost.MaxPlayers];
        readonly List<SimEvent> _events = new List<SimEvent>();
        readonly HashSet<int> _cameraIds = new HashSet<int>();
        readonly Stopwatch _sw = new Stopwatch();

        public double LastStepMs { get; private set; }
        public double MaxStepMs { get; private set; }
        /// <summary>Exceptions caught in <see cref="Step"/> (the tick is abandoned where it threw; the game goes on).</summary>
        public int StepErrors { get; private set; }
        /// <summary>Raised once per distinct exception message of a tick (the session logs it).</summary>
        public event Action<string> SimError;
        readonly HashSet<string> _errorsSeen = new HashSet<string>();

        Hp2Simulation(SimHost host, string map, ClassRegistry reg, GameData game)
        {
            Host = host; Map = map; Registry = reg; Game = game;
        }

        // ============================================================================================ loading

        static readonly Dictionary<string, (GameData game, ClassRegistry reg)> _content = new Dictionary<string, (GameData, ClassRegistry)>(StringComparer.OrdinalIgnoreCase);
        static readonly object _lock = new object();

        /// <summary>The simulation's own HP2 package readers and class registry per install folder (shared by every HP2 world).</summary>
        static (GameData game, ClassRegistry reg) ContentFor(string root)
        {
            lock (_lock)
            {
                if (!_content.TryGetValue(root, out var c))
                {
                    var g = new GameData(GameId.HP2, root);
                    c = (g, ClassRegistry.Load(g));
                    _content[root] = c;
                }
                return c;
            }
        }

        /// <summary>
        /// Story values for a level started directly (our level select, not the original): the game state the story has
        /// when the map is normally entered, and the level Harry comes from (the arrival scenes read it). From the golden
        /// recordings (docs/specs/hp2-ch1-traces.md, hp2-hubs-traces.md); maps not listed start with their own defaults.
        /// </summary>
        public static Dictionary<string, object> StoryTravelFor(string map) => StoryTravelFor(map, null);

        /// <summary>
        /// A level-select entry "Map@GSTATEnnn" (a map visited at several points of the story: Grandstaircase_hub holds the
        /// Rictusempra lesson in GSTATE020 and the Skurge lesson in GSTATE050) split into the map and its story state
        /// (null when the entry has none). Not the original (our level select).
        /// </summary>
        public static string SplitStoryEntry(string entry, out string state)
        {
            state = null;
            if (entry == null) return null;
            int at = entry.IndexOf('@');
            if (at < 0) return entry;
            state = entry.Substring(at + 1);
            return entry.Substring(0, at);
        }

        /// <summary>As <see cref="StoryTravelFor(string)"/> for the story state <paramref name="state"/> of a map visited
        /// more than once (null = its first visit).</summary>
        public static Dictionary<string, object> StoryTravelFor(string map, string state)
        {
            (string gs, string from) v;
            string key = (map ?? "").ToLowerInvariant() + (string.IsNullOrEmpty(state) ? "" : "@" + state.ToLowerInvariant());
            switch (key)
            {
                // FB1119 L66: the later story levels (states and arrivals as the golden chains / the H2.13 story run enter them).
                case "grandstaircase_hub@gstate170": v = ("GSTATE170", "Adv9Aragog"); break;  // H2.13 Grandstaircase @170 (O2 round 3: the online Chamber chain)
                case "adv11acorridor": v = ("GSTATE170", "Grandstaircase_hub"); break;       // H2.13, entrance from Myrtle's bathroom
                case "adv11bsecrets": v = ("GSTATE170", "Adv11aCorridor"); break;             // H2.13, corridor exit
                case "ch6wizardcard": v = ("GSTATE170", "Grandstaircase_hub"); break;          // H2.14, the story's entry (Grandstaircase TCL3)
                case "ch7gryffindor": v = ("GSTATE150", "Entryhall_hub"); break;                  // ch7_arrival (SetGState GSTATE150)
                case "sepia_hallway": v = ("GSTATE150", "Grandstaircase_hub"); break;             // sepia (SetGState GSTATE150)
                case "adv7slythcomroom": v = ("GSTATE120", "Entryhall_hub"); break;               // adv7_arrival (SetGState GSTATE120)
                case "adv6goyle": v = ("GSTATE110", "Entryhall_hub"); break;                      // adv6_goyle (SetGState GSTATE110)
                case "adv4greenhouse": v = ("GSTATE090", "Grounds_hub"); break;                   // adv4_greenhouse (SetGState GSTATE090)
                case "adv3dungeonquest": v = ("GSTATE060", "Entryhall_hub"); break;               // adv3_arrival (SetGState GSTATE060)
                case "ch4spongify": v = ("GSTATE140", "Grandstaircase_hub"); break;              // ch4_arrival (SetGState GSTATE140, H2.7)
                case "grandstaircase_hub@gstate130": v = ("GSTATE130", "Entryhall_hub"); break; // lesson_spongify (H2.7)
                case "ch3diffindo": v = ("GSTATE090", "Grounds_hub"); break;                     // ch3_arrival (SetGState GSTATE090, H2.7)
                case "grounds_hub@gstate080": v = ("GSTATE080", "Entryhall_hub"); break;         // lesson_diffindo (H2.7)
                case "grandstaircase_hub@gstate050": v = ("GSTATE050", "Entryhall_hub"); break; // lesson_skurge chain (SetGState GSTATE050)
                case "ch2skurge": v = ("GSTATE060", "Grandstaircase_hub"); break;                // ch2_arrival (SetGState GSTATE060)
                case "ch1rictusempra": v = ("GSTATE030", "Grandstaircase_hub"); break;     // ch1_challenge chain
                case "grandstaircase_hub": v = ("GSTATE020", "Entryhall_hub"); break;      // lesson_rictusempra chain
                case "entryhall_hub": v = ("GSTATE020", "Transition"); break;               // hub_transition_a
                case "grounds_hub": v = ("GSTATE030", "Entryhall_hub"); break;              // hub_gnome
                case "transition": v = ("GSTATE010", "Grandstaircase_hub"); break;          // hub_transition_a
                case "grounds_night": v = ("GSTATE010", "Adv1Willow"); break;               // willow_exit
                default: return null;
            }
            return new Dictionary<string, object> { ["CurrentGameState"] = v.gs, ["PreviousLevelName"] = v.from };
        }

        /// <summary>
        /// Spells Harry knows when the story reaches <paramref name="map"/> (level select, not the original): Flipendo from
        /// the hubs on (the Willow teaches it), Rictusempra from its lesson (Grandstaircase_hub) on — as H25CreatureTests
        /// gives them for Ch1Rictusempra. Null = the map's own (a new game knows none).
        /// </summary>
        public static Type[] StorySpellsFor(string map) => StorySpellsFor(map, null);

        /// <summary>As <see cref="StorySpellsFor(string)"/> for a story state (<see cref="SplitStoryEntry"/>).</summary>
        public static Type[] StorySpellsFor(string map, string state)
        {
            string key = (map ?? "").ToLowerInvariant() + (string.IsNullOrEmpty(state) ? "" : "@" + state.ToLowerInvariant());
            switch (key)
            {
                // FB1119 L66 (harry.PreBeginPlay adds Flipendo, Lumos and Alohomora itself; the lessons the rest).
                case "grandstaircase_hub@gstate170":
                case "adv11acorridor":
                case "adv11bsecrets":
                case "ch6wizardcard":   // H2.14: the course needs Rictusempra, Diffindo and Spongify (crabs, ropes, pads)
                case "ch7gryffindor":
                case "sepia_hallway":
                case "ch4spongify": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) };
                case "adv7slythcomroom":
                case "adv6goyle":
                case "adv4greenhouse": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) };
                case "adv3dungeonquest": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge) };
                case "grandstaircase_hub@gstate130": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) };
                case "ch3diffindo": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) };
                case "grounds_hub@gstate080": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge) };
                case "ch2skurge": return new[] { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge) };
                case "grandstaircase_hub@gstate050": return new[] { typeof(spellFlipendo), typeof(spellRictusempra) };
                case "ch1rictusempra": return new[] { typeof(spellFlipendo), typeof(spellRictusempra) };
                case "grandstaircase_hub":
                case "entryhall_hub":
                case "grounds_hub":
                case "transition":
                case "grounds_night": return new[] { typeof(spellFlipendo) };
                default: return null;
            }
        }

        /// <summary>Loads <paramref name="map"/> from the HP2 install at <paramref name="root"/> with <paramref name="travel"/> applied before BeginPlay.</summary>
        public static Hp2Simulation Load(string root, string map, Dictionary<string, object> travel) => Load(root, map, travel, null);

        /// <summary>As <see cref="Load(string, string, Dictionary{string, object})"/>; <paramref name="spells"/> are added to the
        /// map's Harry after BeginPlay (harry.AddToSpellBook; level select story values, not the original).</summary>
        public static Hp2Simulation Load(string root, string map, Dictionary<string, object> travel, Type[] spells)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentNullException(nameof(root));
            var (game, reg) = ContentFor(root);
            World w;
            lock (_lock) w = Hp2LevelFlow.LoadWithTravel(game, reg, map, travel);
            if (spells != null)
                foreach (var a in w.Actors)
                    if (a is harry h && !SimHost.IsEditorCamera(h)) { foreach (var sp in spells) h.AddToSpellBook(sp); break; }
            var host = new SimHost(w);
            host.PlayerClass = typeof(harry);
            return new Hp2Simulation(host, map, reg, game);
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
            try { Host.Step(tick, _inputs); }
            catch (Exception ex)
            {
                // Not the original (robustness): a port gap must not end the session. The world's frame counter may not
                // have advanced: keep the runner's tick contract.
                StepErrors++;
                var key = ex.GetType().Name + ": " + ex.Message;
                if (_errorsSeen.Add(key)) SimError?.Invoke($"tick {tick}: {ex}");
                if (Host.Tick == tick) World.FrameCount++;
            }
            _sw.Stop();
            LastStepMs = _sw.Elapsed.TotalMilliseconds;
            if (LastStepMs > MaxStepMs) MaxStepMs = LastStepMs;
            foreach (var e in Host.Events) _events.Add(Convert(tick, e));
        }

        static SimEvent Convert(int tick, in SimEventSim e) => new SimEvent
        {
            Tick = tick, ActorId = e.Source?.ActorId ?? 0, Type = e.Kind.ToString(), Data = e.Asset,
            X = e.Location.X, Y = e.Location.Y, Z = e.Location.Z, A = e.A, B = e.B, C = e.C,
            Volume = e.A, Pitch = e.B, Radius = e.C, Slot = e.Slot, SoundId = e.Id, Duration = e.Duration, NoOverride = e.NoOverride,
            SourcePlayer = e.Source is PlayerPawn pp && !SimHost.IsEditorCamera(pp) ? pp.PlayerIndex : -1,
        };

        public bool AddPlayer(int slot)
        {
            if (!Host.AddPlayer(slot)) return false;
            var pawn = Host.PawnOf(slot);
            _events.Add(new SimEvent { Tick = Tick, ActorId = pawn?.ActorId ?? 0, Type = "PlayerJoined", Data = slot.ToString() });
            return true;
        }

        public void RemovePlayer(int slot)
        {
            var p = Host.PawnOf(slot);
            if (p == null) return;
            _events.Add(new SimEvent { Tick = Tick, ActorId = p.ActorId, Type = "PlayerLeft", Data = slot.ToString() });
            // Co-op partners' own camera (harry.OnPlayerPossessed) leaves with them.
            var cam = p is harry h && p.bCoopSpawned ? h.Cam : null;
            Host.RemovePlayer(slot);
            if (cam != null && !cam.bDeleteMe) World.DestroyActor(cam);
        }

        public bool HasPlayer(int slot) => Host.HasPlayer(slot);

        public void ReadActors(List<SimActorState> into)
        {
            int read = 0;
            // PERF round 4: the ids of the states read and the indices of the step-smoothing candidates (pawns, view
            // cameras) are noted here, so the camera flag and SmoothSteps no longer copy every ~200-byte state again
            // (two extra passes over ~1,450 states per tick in Grandstaircase_hub). Same states, same order.
            _readIds.Clear();
            _smoothIdx.Clear();
            var actors = World.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a == null || a.bDeleteMe) continue;
                // FB1119 L72 (the Lumos gargoyle did not play its animation): static actors never move, but a static mesh
                // still animates (hgame.gargoyle is bStatic: Lumos plays change2green, then the Green/Red loops) — presented
                // like HP3's (Hp3Simulation), other static actors (brushes, lights, navigation) stay with the level builder.
                if (a.bStatic && a.DrawType != EDrawType.DT_Mesh) continue;
                // Owner feedback L19 (2026-11-14: a second wand floated inside Harry): a pawn's held weapon is drawn on the
                // pawn's hand (WeaponMesh below), never as an actor of its own. The original hides it on BecomeItem
                // (Engine.Inventory.BecomeItem: bHidden, bOnlyOwnerSee), which the port's TravelPostAccept reduces to
                // "Weapon = wand"; the wand's bHidden stays the hand wand's visibility switch (cut scenes hide it).
                if (a is HP.Game.HP2.Engine.Inventory && a.Owner is Pawn holder && holder.Weapon == a) continue;
                // PERF round 2: the view is built for the kept actors only (before: for all ~3,800 of Grandstaircase_hub,
                // static ones included, then skipped); the same values (SimHost.ViewOf).
                var s = HPSimulation.ToState(SimHost.ViewOf(a));
                s.Name = a.ObjectName.IsNone ? null : a.ObjectName.Text;
                s.Mesh = a.Mesh.Path;
                s.DrawType = (byte)a.DrawType;
                s.DrawScale = a.DrawScale;
                s.Texture = a.Texture.Path;
                s.Style = (byte)a.Style;
                s.Skins = SkinsOf(a);
                s.Skin = a.Skin.IsNone ? null : a.Skin.Path;
                s.Unlit = a.bUnlit;
                s.Transparency = a.Opacity >= 1f ? 0f : a.Opacity <= 0f ? 1f : 1f - a.Opacity;
                ChannelOf(a, ref s);
                if (a.LightType != 0 && a.LightBrightness != 0 && !a.bNoDelete && !a.bStatic)   // a static light is in the lightmaps
                {
                    s.LightType = a.LightType; s.LightEffect = a.LightEffect; s.LightBrightness = a.LightBrightness;
                    s.LightHue = a.LightHue; s.LightSaturation = a.LightSaturation; s.LightRadius = a.LightRadius;
                }
                if (a is PlayerPawn pp && pp.PlayerIndex >= 0)
                {
                    s.CameraId = CameraOf(pp)?.ActorId ?? 0;
                    var wpn = pp.Weapon;
                    var third = wpn is HP.Game.HP2.Engine.Inventory inv && !inv.ThirdPersonMesh.IsNone ? inv.ThirdPersonMesh : wpn?.Mesh ?? default;
                    if (wpn != null && !wpn.bDeleteMe && !wpn.bHidden && !third.IsNone)
                    {
                        s.WeaponMesh = third.Path;
                        s.WeaponTransparency = wpn.Opacity >= 1f ? 0f : wpn.Opacity <= 0f ? 1f : 1f - wpn.Opacity;
                    }
                    FillModern(ref s, a);
                }
                if (s.PlayerSlot >= 0) _smoothIdx.Add(into.Count);
                into.Add(s);
                _readIds.Add(s.Id);
                if (s.CameraId != 0) _cameraIds.Add(s.CameraId);
                read++;
            }
            int first = into.Count - read;
            if (_cameraIds.Count > 0)
            {
                bool any = false;
                for (int j = 0; j < _readIds.Count; j++)
                    if (_cameraIds.Contains(_readIds[j]))
                    {
                        int k = first + j;
                        var c = into[k]; c.IsViewCamera = true; into[k] = c;
                        if (c.PlayerSlot < 0) { _smoothIdx.Add(k); any = true; }
                    }
                if (any) _smoothIdx.Sort();
                _cameraIds.Clear();
            }
            SmoothSteps(into, _smoothIdx);
        }

        readonly List<int> _readIds = new List<int>(), _smoothIdx = new List<int>();

        readonly Dictionary<int, string[]> _skins = new Dictionary<int, string[]>();

        /// <summary>The actor's MultiSkins as paths (null when none is set), cached per actor and rebuilt only when a slot
        /// changes (owner feedback L11: spawned students' second skin slot).</summary>
        string[] SkinsOf(Actor a) => SimSkins.Of(a, _skins);

        // ---- step smoothing (presentation) ----

        /// <summary>Height change per tick treated as a stair step (a 45° ramp at run speed moves ≈ 5 uu per tick).</summary>
        public const float StepMinZ = 6f, StepMaxZ = 40f;
        /// <summary>Share of the remaining step offset kept per tick (≈ 0.1 s to settle).</summary>
        public const float StepKeep = 0.8f;
        readonly Dictionary<int, (float z, float off)> _steps = new Dictionary<int, (float, float)>();
        int _stepTick = -1;

        /// <summary>
        /// Not the original (owner feedback L20, 2026-11-14: running up/down stairs made Harry's height jump and the camera
        /// shake): HP2's stairs are real steps that UE1's physWalking climbs in one tick. The presentation eases the
        /// players' pawns and their view cameras over each step — a Z offset of minus the step that decays over ≈ 0.1 s
        /// (the simulation is unchanged; like UE1's own eye-height smoothing after a step, which HP2's BaseCam does not
        /// get). Only walking pawns and only per-tick changes between <see cref="StepMinZ"/> and <see cref="StepMaxZ"/>.
        /// </summary>
        /// <param name="candidates">Ascending indices of the states that can be smoothed (PlayerSlot ≥ 0 or a view
        /// camera); the others were skipped by the test below anyway.</param>
        void SmoothSteps(List<SimActorState> list, List<int> candidates)
        {
            bool newTick = Tick != _stepTick;
            _stepTick = Tick;
            for (int c = 0; c < candidates.Count; c++)
            {
                int k = candidates[c];
                var st = list[k];
                bool pawn = st.PlayerSlot >= 0 && st.Physics == (byte)EPhysics.PHYS_Walking;
                if (!pawn && !st.IsViewCamera) continue;
                _steps.TryGetValue(st.Id, out var e);
                if (newTick)
                {
                    float dz = st.Z - e.z;
                    float off = e.off * StepKeep;
                    if (e.z != 0f && Math.Abs(dz) >= StepMinZ && Math.Abs(dz) <= StepMaxZ) off -= dz;
                    if (Math.Abs(off) < 0.05f) off = 0f;
                    e = (st.Z, off);
                    _steps[st.Id] = e;
                }
                if (e.off != 0f) { st.Z += e.off; list[k] = st; }
            }
        }

        /// <summary>
        /// KW animation channels drawn over their owner (owner feedback L3, 2026-11-13: Harry's arms did not move when he
        /// cast): hgame.cHarryAnimChannel (CreateAnimChannel AT_Replace on 'bip01 Spine1': aim, cast, pick-up, throw)
        /// and Engine.cEyeBlinkAnimChannel ('eye_root', bNotReplaceable: the blinks).
        /// The engine rule (AActor::PlayAnim, Engine.dll!0x10302afe): an AT_Replace animation played on the owner clears
        /// the AnimSequence of every replaceable channel, an AT_Combine one leaves them; harry plays his body animations
        /// with HarryAnimType, which the cast/carry states set to AT_Combine and set back to AT_Replace when they end.
        /// HP.Sim does not keep the channel list, so the presentation shows Harry's channel while HarryAnimType is
        /// AT_Combine — **uncertain**: the original keeps showing it until Harry's next AT_Replace animation starts (at most
        /// one animation later).
        /// </summary>
        void ChannelOf(Actor a, ref SimActorState s)
        {
            if (!(a is HP.Game.HP2.Engine.AnimChannel ch) || ch.Owner == null || ch.Owner.bDeleteMe || ch.AnimSequence.IsNone) return;
            string root;
            if (ch is cHarryAnimChannel hc)
            {
                if (!(hc.Owner is harry h) || h.HarryAnimType != EAnimType.AT_Combine) return;
                root = hc.RootBoneName.IsNone ? "bip01 Spine1" : hc.RootBoneName.Text;
            }
            else if (ch is HP.Game.HP2.Engine.cEyeBlinkAnimChannel) root = "eye_root";
            // Owner bug (willowfix 2026-11-14): the Whomping Willow's root channels ('Root1'..'Root3', AT_Replace) raise
            // and slam its three big roots over the tree's own animation.
            else if (ch is WhompWRController wr && !wr.RootBoneName.IsNone) root = wr.RootBoneName.Text;
            // Owner feedback FB1119 L73 (2026-11-19: "the Basilisk doesn't animate or show; Harry is bitten by an invisible
            // Basilisk"): hgame.Basilisk plays every head/neck animation (Idle, Taunt, lunge_*, spit, hit reactions) on its
            // BasiliskAnimChannel (CreateAnimChannel AT_Replace on MainBoneName 'ani_Bone08', Basilisk.PostBeginPlay); the
            // channel was not drawn, so the body stayed in its last pose (the neck frozen in the statue's mouth) while the
            // lunges bit Harry. The channel is drawn over the body from its root bone down, as the engine does.
            else if (ch is BasiliskAnimChannel bc && !bc.RootBoneName.IsNone)
            {
                if (!BasiliskChannelShown(bc)) return;
                root = bc.RootBoneName.Text;
            }
            // H2.15 (presentation audit, the L73 class of gap): hgame.Duellist plays its duel upper body (duel_charge loop,
            // Cast, cast_Expelliarmus, react_backfire, react_rictusempra, mimblewimble) on its cAnimChannel
            // (CreateAnimChannel AT_Replace on 'bip01 Spine1', Duellist.PostBeginPlay); the channel was not drawn, so the
            // duel opponents never raised the wand to charge or cast. Same engine rule as Harry's channel: the channel states
            // set DuellistAnimType = AT_Combine and back to AT_Replace when they end; the duellist's own AT_Replace
            // animation (PlayIdle with AT_Replace) clears the channel (AActor::PlayAnim). Drawn while AT_Combine —
            // **uncertain** as for Harry (the original keeps it until the next AT_Replace body animation starts).
            else if (ch is cAnimChannel dc && dc.Owner is Duellist duellist && !dc.RootBoneName.IsNone)
            {
                if (duellist.DuellistAnimType != EAnimType.AT_Combine) return;
                root = dc.RootBoneName.Text;
            }
            // H2.15: Engine.cHeadLookAnimChannel (Pawn.CreateHeadLookAnimChannel, AT_Replace on 'bip01 Head'): the Quidditch
            // players and the broom Harry turn their heads to the Snitch / the pawn they watch, Oliver Wood watches Harry in
            // the lesson. Its Looking states set bAnimNotReplaceable (the owner's body animations leave it), Idle clears the
            // flag (StopLooking): drawn while not replaceable — **uncertain**: after StopLooking the original keeps the
            // last Look_* pose until the owner's next AT_Replace animation clears it (at most one body animation later).
            else if (ch is HP.Game.HP2.Engine.cHeadLookAnimChannel hl && !hl.RootBoneName.IsNone)
            {
                if (!hl.bAnimNotReplaceable) return;
                root = hl.RootBoneName.Text;
            }
            else return;
            s.ChannelOwnerId = ch.Owner.ActorId;
            s.ChannelRootBone = root;
        }

        sealed class ChannelSeen { public string Body, Head; public float HeadFrame; public bool Shown; }
        readonly Dictionary<int, ChannelSeen> _channelSeen = new Dictionary<int, ChannelSeen>();

        /// <summary>
        /// FB1119 L73: the engine clears a replaceable channel's AnimSequence when its owner plays an AT_Replace animation
        /// (AActor::PlayAnim, Engine.dll!0x10302afe); hgame.Basilisk plays its body animations (orient, OutHole, sniff,
        /// Hiss, GoBack, spray, React …) with AT_Replace, so a head animation ends when the next body animation starts —
        /// HP.Sim keeps the channel's last sequence (a finished lunge would stay over the second battle's OutHole). Drawn:
        /// while the head channel's sequence started (changed or restarted) no earlier than the body's last sequence change;
        /// in the same read the head wins (the scripts start the body first, then the head: stateInitBasil1).
        /// **Uncertain:** seen per read of the actors (several ticks between two reads look like one), a body animation
        /// replayed with the same sequence is not seen, and AT_Combine body animations (cut scenes) end it too.
        /// </summary>
        bool BasiliskChannelShown(BasiliskAnimChannel ch)
        {
            string body = ch.Owner.AnimSequence.IsNone ? null : ch.Owner.AnimSequence.Text;
            string head = ch.AnimSequence.Text;
            float hf = ch.AnimFrame;
            if (!_channelSeen.TryGetValue(ch.ActorId, out var seen))
            {
                _channelSeen[ch.ActorId] = new ChannelSeen { Body = body, Head = head, HeadFrame = hf, Shown = true };
                return true;
            }
            bool headStarted = !string.Equals(head, seen.Head, StringComparison.Ordinal) || hf < seen.HeadFrame - 1e-4f;
            bool bodyStarted = !string.Equals(body, seen.Body, StringComparison.Ordinal);
            if (headStarted) seen.Shown = true;
            else if (bodyStarted) seen.Shown = false;
            seen.Body = body; seen.Head = head; seen.HeadFrame = hf;
            return seen.Shown;
        }

        /// <summary>
        /// Not the original (modern controls on HP2, owner feedback L17 2026-11-14; docs/specs/modern-controls.md §7): the
        /// over-the-shoulder camera / crosshair fields of a Harry using the modern scheme (as HPSimulation.FillModern):
        /// Active while hgame.harry.ModernActive, Aiming while he aims (bIsAiming), LockedOn with a spell-cursor target,
        /// StandardCamera while his BaseCam follows in StateStandardCam.
        /// </summary>
        public static void FillModern(ref SimActorState s, Actor a)
        {
            if (!(a is harry h) || !h.bModernControls) return;
            var f = HP.Sim.ModernViewFlags.None;
            if (h.ModernActive)
            {
                f |= HP.Sim.ModernViewFlags.Active;
                if (h.bIsAiming)
                {
                    f |= HP.Sim.ModernViewFlags.Aiming;
                    if (h.SpellCursor != null && h.SpellCursor.IsLockedOn()) f |= HP.Sim.ModernViewFlags.LockedOn;
                }
            }
            if (h.Cam != null && !h.Cam.bDeleteMe && h.Cam.IsInState("StateStandardCam")) f |= HP.Sim.ModernViewFlags.StandardCamera;
            s.ModernFlags = (byte)f;
            s.ModernShoulder = h.ModernShoulder;
            s.ModernCamClear = h.ModernCamClear;
        }

        /// <summary>The view actor of a player: hgame.harry.Cam (its BaseCam), else PlayerPawn.ViewTarget.</summary>
        public static Actor CameraOf(PlayerPawn p)
        {
            if (p is harry h && h.Cam != null && !h.Cam.bDeleteMe) return h.Cam;
            return p.ViewTarget != null && !p.ViewTarget.bDeleteMe ? p.ViewTarget : null;
        }

        /// <summary>
        /// Automation/debug only (-aimat, tests): turns player <paramref name="slot"/>'s BaseCam toward the named actor
        /// (rDestRotation, as the golden tests stand in for a recorded mouse aim). False when either is missing.
        /// </summary>
        public bool AimCameraAt(int slot, string actorName)
        {
            var h = Host.PawnOf(slot) as harry;
            if (h?.Cam == null || string.IsNullOrEmpty(actorName)) return false;
            foreach (var a in World.Actors)
                if (a != null && !a.bDeleteMe && !a.ObjectName.IsNone && string.Equals(a.ObjectName.Text, actorName, StringComparison.OrdinalIgnoreCase))
                {
                    var d = (a.Location + new Vector(0f, 0f, a.CollisionHeight * 0.5f) - h.Cam.Location).Rotation();
                    int cy = h.Cam.rCurrRotation.Yaw;
                    d.Yaw = cy + (short)(d.Yaw - cy);
                    h.Cam.rDestRotation = d;
                    return true;
                }
            return false;
        }

        /// <summary>Player <paramref name="slot"/>'s Harry is aiming a spell (harry.bIsAiming).</summary>
        public bool IsAiming(int slot) => Host.PawnOf(slot) is harry h && h.bIsAiming;

        public byte[] Snapshot() => Host.Snapshot();

        public void Restore(byte[] snapshot)
        {
            Host.Restore(snapshot);
            ApplyWorldOptions();
            _events.Clear();
        }

        // ============================================================================================ options

        /// <summary>
        /// Not the original (owner's option "Lesson attempts: one"): HP2's World option hp2.lesson.oneAttempt
        /// (SpellLessonTrigger.LessonOneAttemptOption). World options are not in snapshots: re-applied after Restore.
        /// </summary>
        public bool LessonOneAttempt
        {
            get => _lessonOneAttempt;
            set { _lessonOneAttempt = value; ApplyWorldOptions(); }
        }
        bool _lessonOneAttempt;

        void ApplyWorldOptions() => World?.SetOption(SpellLessonTrigger.LessonOneAttemptOption, _lessonOneAttempt);

        // ============================================================================================ unported report

        readonly HashSet<string> _unportedSeen = new HashSet<string>();

        /// <summary>Unported HP2 functions reached since the last call (inert stubs; the session logs them once each).</summary>
        public List<string> TakeNewUnported()
        {
            var r = new List<string>();
            foreach (var kv in Unported.Calls())
                if (_unportedSeen.Add(kv.Key)) r.Add(kv.Key);
            return r;
        }

        // ============================================================================================ IPresentationSource

        public void ReadAmbientSounds(List<AmbientSoundState> into)
        {
            // PERF round 3: index loops here and in ReadParticleSystems (IL2CPP's List enumerator: a GC write barrier per element)
            var actors = World.Actors;
            for (int ai = 0; ai < actors.Count; ai++)
            {
                var a = actors[ai];
                if (a == null || a.bDeleteMe || a.AmbientSound.IsNone) continue;
                into.Add(new AmbientSoundState
                {
                    ActorId = a.ActorId, Sound = a.AmbientSound.Path, X = a.Location.X, Y = a.Location.Y, Z = a.Location.Z,
                    SoundRadius = a.SoundRadius, SoundVolume = a.SoundVolume, SoundPitch = a.SoundPitch,
                });
            }
        }

        /// <summary>HP2 streams Ogg music through its own MusicTrigger handles (not the HP1 Song state): not presented yet.</summary>
        public bool TryReadMusic(int slot, out MusicState music) { music = default; return false; }

        public SaveInfo ReadSaveInfo()
        {
            var h = ReadHud(0);
            return new SaveInfo { CurrentLevel = Map, NumBeans = h.Beans, NumStars = h.Stars, NumPoints = h.Gryffindor };
        }

        public bool TryReadViewFlash(int slot, out float r, out float g, out float b, out float w)
        {
            r = g = b = 0; w = 1;
            var p = Host.PawnOf(slot);
            var plane = HPSimulation.Get(p, "FlashFog");
            if (plane == null) return false;
            var t = plane.GetType();
            float C(string n) => HPSimulation.Field(t, n)?.GetValue(plane) is float f ? f : 0f;
            r = C("X"); g = C("Y"); b = C("Z"); w = C("W");
            return true;
        }

        static HPHud HudOf(PlayerPawn p) => (p as harry)?.myHUD as HPHud;

        public bool InCutScene(int slot) => HudOf(Host.PawnOf(slot)) is HPHud h && h.bCutSceneMode;

        public bool InPlayer1OnlySection() => World.InSoloSection;

        /// <summary>The subtitle on player <paramref name="slot"/>'s HUD now (hgame.CutSceneManager.strText), null when none.</summary>
        public string ReadSubtitle(int slot)
        {
            var m = HudOf(Host.PawnOf(slot))?.managerCutScene;
            return m != null && !m.bDeleteMe && !string.IsNullOrEmpty(m.strText) ? m.strText : null;
        }

        /// <summary>
        /// The counters the HUD shows (hgame.StatusManager's items of the player's Harry), read without spawning anything
        /// (StatusManager.GetStatusItem would create missing items: the world is never written by presentation).
        /// </summary>
        public Hp2HudState ReadHud(int slot)
        {
            var r = new Hp2HudState();
            var h = Host.PawnOf(slot) as harry;
            if (h == null) return r;
            r.Present = true;
            var hud = HudOf(h);
            r.HideStatus = hud != null && (hud.bHideStatus || hud.bCutSceneMode);
            var mgr = h.managerStatus;
            if (mgr == null) return r;
            // Co-op (O2 round 2, not the original): the collectibles are the party's (player 1's manager, the one the
            // pick-ups credit and the drawn HUD shows); each Harry keeps his own health.
            var party = h.CoopPartyStatus ?? mgr;
            foreach (var a in World.Actors)
            {
                if (!(a is StatusItem si) || si.bDeleteMe || si.sgParent == null) continue;
                var owner = si.sgParent.smParent;
                if (si is StatusItemHealth) { if (owner == mgr) { r.Health = si.nCount; r.MaxHealth = si.nMaxCount; r.HasHealth = true; } continue; }
                if (owner != party) continue;
                switch (si)
                {
                    case StatusItemJellybeans _: r.Beans = si.nCount; break;
                    case StatusItemBronzeCards _: r.BronzeCards = si.nCount; break;
                    case StatusItemSilverCards _: r.SilverCards = si.nCount; break;
                    case StatusItemGoldCards _: r.GoldCards = si.nCount; break;
                    case StatusItemStars _: r.Stars = si.nCount; r.MaxStars = si.nMaxCount; r.HasStars = true; break;
                    case StatusItemGryffindorPts _: r.Gryffindor = si.nCount; break;
                }
            }
            foreach (var a in World.Actors)
                if (a is ChallengeScoreManager cm && !cm.bDeleteMe && !cm.IsInState("Idle")) { r.ChallengeScore = cm.nCurrScore; r.InChallenge = true; break; }
            return r;
        }

        /// <summary>
        /// What HP2's in-game menu shows (hgame.FEInGamePage.PaintCountText / PaintObjectiveText / GetSecretsCount): the
        /// counts of player <paramref name="slot"/>'s StatusManager items (Gryffindor points, beans, Wiggenweld potions,
        /// Flobberworm mucus, Wiggentree bark), secret areas found / placed, and harry.strObjectiveId. Read only (missing
        /// items count 0; the original's GetStatusItem would create them).
        /// </summary>
        public Hp2MenuState ReadMenu(int slot)
        {
            var r = new Hp2MenuState();
            var h = Host.PawnOf(slot) as harry;
            if (h == null) return r;
            r.Present = true;
            r.ObjectiveId = h.strObjectiveId;
            // Co-op (O2 round 2, not the original): a partner's menu counts the party's collectibles and potions (player 1's).
            var mgr = h.CoopPartyStatus;
            foreach (var a in World.Actors)
            {
                if (a is SecretAreaMarker m && !m.bDeleteMe) { r.SecretsTotal++; if (m.bFound) r.SecretsFound++; continue; }
                if (mgr == null || !(a is StatusItem si) || si.bDeleteMe || si.sgParent == null || si.sgParent.smParent != mgr) continue;
                switch (si)
                {
                    case StatusItemGryffindorPts _: r.Gryffindor = si.nCount; break;
                    case StatusItemJellybeans _: r.Beans = si.nCount; break;
                    case StatusItemWiggenwell _: r.Potions = si.nCount; break;
                    case StatusItemFlobberMucus _: r.Mucus = si.nCount; break;
                    case StatusItemWiggenBark _: r.Bark = si.nCount; break;
                }
            }
            return r;
        }

        // ============================================================================================ IFxFeed

        int IFxFeed.FxTick => Tick;
        object IFxFeed.FxEpoch => this;

        readonly Dictionary<int, ParticleSource> _particleSources = new Dictionary<int, ParticleSource>();
        readonly HashSet<int> _particleSeen = new HashSet<int>();

        /// <summary>
        /// Every live HP2 ParticleFX actor (spell fly / charge / hit effects: hgame.baseWand, baseSpell) as the HP1 path
        /// presents it (HP.Fx ParticleSystem from the native parameters). HP2's Engine.ParticleFX has HP1's layout (the same
        /// KW-UE1 AParticleFX); its descriptor is read here (<see cref="Describe"/>). The gesture Pattern is not (no HP2
        /// gesture library yet): such systems emit from their source box.
        /// </summary>
        public void ReadParticleSystems(List<ParticleSource> into)
        {
            _particleSeen.Clear();
            var actors = World.Actors;
            for (int ai = 0; ai < actors.Count; ai++)
            {
                if (!(actors[ai] is HP.Game.HP2.Engine.ParticleFX fx) || fx.bDeleteMe) continue;
                if (!_particleSources.TryGetValue(fx.ActorId, out var src)) _particleSources[fx.ActorId] = src = new ParticleSource { ActorId = fx.ActorId };
                src.Desc = Describe(fx, src.Desc);
                for (int i = 0; i < src.Textures.Length; i++) src.Textures[i] = fx.Textures != null && i < fx.Textures.Length ? fx.Textures[i].Path : null;
                src.Style = (byte)fx.Style;
                src.Hidden = fx.bHidden;
                var owner = src.Desc.Distribution == 2 ? fx.Owner : null;
                src.OwnerMesh = owner != null && !owner.bDeleteMe && !owner.Mesh.IsNone ? owner.Mesh.Path : null;
                if (src.OwnerMesh != null)
                {
                    src.OwnerX = owner.Location.X; src.OwnerY = owner.Location.Y; src.OwnerZ = owner.Location.Z;
                    src.OwnerPitch = owner.Rotation.Pitch; src.OwnerYaw = owner.Rotation.Yaw; src.OwnerRoll = owner.Rotation.Roll;
                    src.OwnerDrawScale = owner.DrawScale;
                }
                _particleSeen.Add(fx.ActorId);
                into.Add(src);
            }
            if (_particleSources.Count > _particleSeen.Count)
            {
                var gone = new List<int>();
                foreach (var id in _particleSources.Keys) if (!_particleSeen.Contains(id)) gone.Add(id);
                foreach (var id in gone) _particleSources.Remove(id);
            }
        }

        /// <summary>Live, emitting ParticleFX actors of a class (tests / log: "Rictusempra_fly" while the spell flies).</summary>
        public int CountParticleFX(string className)
        {
            int n = 0;
            foreach (var a in World.Actors)
                if (a is HP.Game.HP2.Engine.ParticleFX fx && !fx.bDeleteMe && fx.bEmit && string.Equals(fx.ClassName, className, StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        /// <summary>
        /// The native parameters of an HP2 ParticleFX for HP.Fx: the same mapping as HP.Game.HP1's ParticleFX.Describe
        /// (AParticleFX fields, zone gravity, ParentBlend towards the superclass defaults).
        /// </summary>
        public static HP.Fx.Particles.ParticleSystemDesc Describe(HP.Game.HP2.Engine.ParticleFX fx, HP.Fx.Particles.ParticleSystemDesc into = null, bool withParent = true)
        {
            var d = into ?? new HP.Fx.Particles.ParticleSystemDesc();
            d.Location = new HP.Fx.Particles.Vec3(fx.Location.X, fx.Location.Y, fx.Location.Z);
            d.Rotation = new HP.Fx.Particles.Rot3(fx.Rotation.Pitch, fx.Rotation.Yaw, fx.Rotation.Roll);
            d.DrawScale = fx.DrawScale;
            d.HasOwner = fx.Owner != null;
            d.OwnerVelocity = fx.Owner != null ? new HP.Fx.Particles.Vec3(fx.Owner.Velocity.X, fx.Owner.Velocity.Y, fx.Owner.Velocity.Z) : HP.Fx.Particles.Vec3.Zero;
            var zg = fx.Region.Zone != null ? fx.Region.Zone.ZoneGravity : new HP.Sim.Vector(0f, 0f, -512f);
            d.ZoneGravity = new HP.Fx.Particles.Vec3(zg.X, zg.Y, zg.Z);
            d.ParticlesPerSec = F(fx.ParticlesPerSec); d.SourceWidth = F(fx.SourceWidth); d.SourceHeight = F(fx.SourceHeight); d.SourceDepth = F(fx.SourceDepth);
            d.Period = F(fx.Period); d.Decay = F(fx.Decay); d.AngularSpreadWidth = F(fx.AngularSpreadWidth); d.AngularSpreadHeight = F(fx.AngularSpreadHeight);
            d.bSteadyState = fx.bSteadyState; d.bPrime = fx.bPrime;
            d.Speed = F(fx.Speed); d.Lifetime = F(fx.Lifetime);
            d.ColorStart = C(fx.ColorStart); d.ColorEnd = C(fx.ColorEnd);
            d.AlphaStart = F(fx.AlphaStart); d.AlphaEnd = F(fx.AlphaEnd); d.SizeWidth = F(fx.SizeWidth); d.SizeLength = F(fx.SizeLength);
            d.SizeEndScale = F(fx.SizeEndScale); d.SpinRate = F(fx.SpinRate); d.DripTime = F(fx.DripTime);
            d.bUpdate = fx.bUpdate; d.bVelocityRelative = fx.bVelocityRelative; d.bSystemRelative = fx.bSystemRelative;
            d.ParentBlend = fx.ParentBlend;
            d.AlphaDelay = fx.AlphaDelay; d.ColorDelay = fx.ColorDelay; d.SizeDelay = fx.SizeDelay;
            d.AlphaGrowPeriod = fx.AlphaGrowPeriod; d.SizeGrowPeriod = fx.SizeGrowPeriod;
            d.Chaos = fx.Chaos; d.ChaosDelay = fx.ChaosDelay; d.Elasticity = fx.Elasticity;
            d.Attraction = new HP.Fx.Particles.Vec3(fx.Attraction.X, fx.Attraction.Y, fx.Attraction.Z);
            d.Damping = fx.Damping;
            d.Distribution = (byte)fx.Distribution;
            d.Pattern = null;
            d.WindModifier = fx.WindModifier; d.bWindPerParticle = fx.bWindPerParticle;
            d.GravityModifier = fx.GravityModifier;
            d.Gravity = new HP.Fx.Particles.Vec3(fx.Gravity.X, fx.Gravity.Y, fx.Gravity.Z);
            d.ParticlesAlive = fx.ParticlesAlive; d.ParticlesMax = fx.ParticlesMax;
            d.RenderPrimitive = (byte)fx.RenderPrimitive;
            d.bEmit = fx.bEmit;
            d.LastEmitLocation = new HP.Fx.Particles.Vec3(fx.LastEmitLocation.X, fx.LastEmitLocation.Y, fx.LastEmitLocation.Z);
            d.Parent = withParent && fx.ParentBlend != 0f ? ParentDefaults(fx.GetType()) : null;
            return d;
        }

        static readonly Dictionary<Type, HP.Fx.Particles.ParticleSystemDesc> _parentDefaults = new Dictionary<Type, HP.Fx.Particles.ParticleSystemDesc>();

        /// <summary>ParentBlend's target: the superclass defaults (AParticleFX::GetSysParams), from a default instance.</summary>
        static HP.Fx.Particles.ParticleSystemDesc ParentDefaults(Type cls)
        {
            var sup = cls?.BaseType;
            if (sup == null || !typeof(HP.Game.HP2.Engine.ParticleFX).IsAssignableFrom(sup) || sup.IsAbstract) return null;
            lock (_parentDefaults)
            {
                if (_parentDefaults.TryGetValue(sup, out var d)) return d;
                try { d = Describe((HP.Game.HP2.Engine.ParticleFX)Activator.CreateInstance(sup), null, false); }
                catch (Exception) { d = null; }
                _parentDefaults[sup] = d;
                return d;
            }
        }

        static HP.Fx.Particles.FloatParam F(HP.Game.HP2.Engine.ParticleFX.FloatParams p) => new HP.Fx.Particles.FloatParam(p.Base, p.Rand);
        static HP.Fx.Particles.Rgba Rgb(HP.Game.HP2.Core.Object.Color c) => new HP.Fx.Particles.Rgba(c.R, c.G, c.B, c.A);
        static HP.Fx.Particles.ColorParam C(HP.Game.HP2.Engine.ParticleFX.ColorParams p) => new HP.Fx.Particles.ColorParam { Base = Rgb(p.Base), Rand = Rgb(p.Rand) };

        /// <summary>Blob shadows: not presented for HP2 yet.</summary>
        public void ReadShadows(List<ShadowSource> into) { }

        // ============================================================================================ ILevelFlow

        public string PendingTravel => _travelTaken ? null : Hp2LevelFlow.PendingTravel(World);
        bool _travelTaken;
        Dictionary<string, object> _outgoing;

        /// <summary>
        /// The session writes saves (GameSession.AutoSaves, host/offline): a save the game queued (harry.SaveGame from a
        /// SavePoint, a SmartStart with bDoLevelSave, CutScript "SaveGame") is then settled between ticks as the engine does
        /// (<see cref="Hp2SaveFlow.SettleQueuedSave"/>) and written to the selected slot. False: the queued save stays until
        /// the level is left (Hp2LevelFlow.CaptureTravel settles it), as before.
        /// </summary>
        public bool SettleSaves;

        /// <summary>"savepoint" when a save is queued and <see cref="SettleSaves"/> is on.</summary>
        public string PendingSave => SettleSaves && Hp2SaveFlow.QueuedSave(World) ? "savepoint" : null;

        /// <summary>The engine's part of the queued save (PreSaveGame, flag cleared, PostSaveGame); the session writes the slot.</summary>
        public void AcknowledgeSave() => Hp2SaveFlow.SettleQueuedSave(World);

        /// <summary>The HP2 game state to keep with a snapshot (Hp2GameState: map, entry travel, summary).</summary>
        public Hp2GameState CaptureGameState() => Hp2SaveFlow.Capture(World);

        /// <summary>After a save was restored into this world: the entry travel of the saved world ("LoadGame 0" re-enters as it was entered).</summary>
        public void ApplyLoadedState(Hp2GameState st)
        {
            if (st != null) Hp2LevelFlow.SetEntryTravel(World, st.EntryTravel);
        }

        /// <summary>
        /// Player 1 died ("LoadGame 0", harry.stateDead / SleepingGoyle): the reload of the level the simulation queued is
        /// dropped so the host loads its saved slot instead. True when one was pending.
        /// </summary>
        public bool TakeReloadRequest()
        {
            if (_travelTaken || !Hp2LevelFlow.IsReload(World)) return false;
            Hp2LevelFlow.CancelReload(World);
            return true;
        }
        /// <summary>A book page the simulation asked for (hgame.QuidditchKiosk: "QUID"), once (H2.12).</summary>
        public bool TakeMenuRequest(out string page) => HP.Game.HP2.hgame.Hp2MenuRequests.Take(World, out page);
        public bool PendingLoad => false;
        public void AcknowledgeLoad() { }

        /// <summary>The level change is taken: player 1's travel properties are captured now (Hp2LevelFlow.CaptureTravel).</summary>
        public void AcknowledgeTravel()
        {
            _travelTaken = true;
            var p = Host.PawnOf(0);
            _outgoing = p != null ? Hp2LevelFlow.CaptureTravel(p, Registry) : null;
        }

        /// <summary>The travel properties captured when the level change was taken (handed to the next map's load), once.</summary>
        public Dictionary<string, object> TakeOutgoingTravel()
        {
            var t = _outgoing;
            _outgoing = null;
            return t;
        }

        public TravelData CaptureTravel(int slot) => null;
        /// <summary>No-op: HP2's travel is applied before BeginPlay by <see cref="Load"/>.</summary>
        public void ApplyTravel(int slot, TravelData data) { }
    }

    /// <summary>What HP2's in-game menu shows (hgame.FEInGamePage).</summary>
    public struct Hp2MenuState
    {
        public bool Present;
        public int Gryffindor, Beans, Potions, Mucus, Bark, SecretsFound, SecretsTotal;
        public string ObjectiveId;
    }

    /// <summary>What the simplified HP2 HUD shows (hgame.StatusManager counters, the challenge score).</summary>
    public struct Hp2HudState
    {
        public bool Present, HideStatus, HasHealth, HasStars, InChallenge;
        public int Health, MaxHealth, Beans, BronzeCards, SilverCards, GoldCards, Stars, MaxStars, Gryffindor, ChallengeScore;
    }
}
