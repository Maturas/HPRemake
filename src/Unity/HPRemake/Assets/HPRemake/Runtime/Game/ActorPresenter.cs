using System;
using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Draws the simulation's actors from an <see cref="IPoseSource"/> (states interpolated between ticks; snapped when
    /// TeleportCount changes, <see cref="SimPose.Lerp"/>), keyed by the sim's stable actor id:
    /// • Player pawns: the HP1 skeletal meshes per slot — 0 Harry, 1 Ron, 2 Hermione (HarryPotter.skharryMesh /
    ///   skronMesh / skhermioneMesh; class defaults HarryPotter.harry/RON/HERMIONE, work\hp1\defaults\HarryPotter\).
    ///   **Not the original (co-op, owner's call):** players 2 and 3 are Harry in the simulation (Harry's class and
    ///   properties) and only look like Ron and Hermione. Fallback: a coloured capsule of the collision size.
    /// • Placed actors (sim actors with an object name the level build knows): the M1 level visual is reused and moved
    ///   when the simulation moves the actor (movers, decorations); no second visual.
    /// • Spawned actors with DrawType DT_Mesh: a mesh visual from the sim's Mesh/DrawScale (class defaults).
    /// Skeletal animation follows the simulation: AnimSequence + AnimFrame (0..1 of the sequence, interpolated) pose the
    /// <see cref="UnrealAnimator"/> directly. When the drawn mesh has no sequence of that name (Ron/Hermione with
    /// Harry's sequence names, or a stand-in PlayerPawn without HP1 anim calls) the presenter falls back to an
    /// equivalent name or, failing that, a velocity-chosen loop — **not the original**, labelled in
    /// <see cref="AnimSource"/>.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class ActorPresenter : MonoBehaviour
    {
        public IPoseSource Poses;
        public GameContentSource Content;
        /// <summary>The level whose placed-actor visuals the simulation's placed actors drive (null: none).</summary>
        public LevelInstance Level
        {
            get => _level;
            set { _level = value; _byName = null; }
        }
        /// <summary>Use skeletal meshes (false: capsules only).</summary>
        public bool UseMeshes = true;
        /// <summary>A player-1-only section is running (M4 AD1): hidden co-op pawns (the simulation's spectators) are not drawn.</summary>
        public Func<bool> SpectatorSection;

        public static readonly string[] SlotMeshes = { "HarryPotter.skharryMesh", "HarryPotter.skronMesh", "HarryPotter.skhermioneMesh" };
        /// <summary>HP2 (Chamber of Secrets): the same three characters in HP2's HPModels package (co-op, not the original).</summary>
        public static readonly string[] Hp2SlotMeshes = { "HPModels.skharryMesh", "HPModels.skronMesh", "HPModels.skhermioneMesh" };
        /// <summary>HP3 (Prisoner of Azkaban): Harry, Ron, Hermione — the heroes the co-op slots possess (H3D1).</summary>
        public static readonly string[] Hp3SlotMeshes = { "HPCharacters_32.harry", "HPCharacters_32.Ron", "HPCharacters_32.Hermione" };
        /// <summary>The per-slot player meshes of the running game (<see cref="SlotMeshes"/> for HP1; GameSession sets HP2's).</summary>
        public string[] PlayerSlotMeshes = SlotMeshes;

        // Not the original (experimental modern option "HP2 character models", owner 2026-11-13; docs/specs/hp2-models-in-hp1.md).
        /// <summary>
        /// **Not the original (experimental option "HP2 character models", default off; docs/specs/hp2-models-in-hp1.md):**
        /// the HP2 install's content. When set in an HP1 game, every player and NPC whose HP1 mesh has an HP2 counterpart
        /// (<see cref="Hp2Characters"/>) is drawn with the HP2 mesh and HP2's own animations (HP1 sequence names resolved
        /// by <see cref="Hp2Characters.Resolve"/>, channel root bones by <see cref="Hp2Characters.BoneName"/>), blinks, and
        /// moves its mouth with the lines of its speaker (<see cref="Hp2SpeakerActor"/>); HP1-only characters keep HP1's
        /// meshes. The simulation is unchanged. Null: off (exactly as before).
        /// </summary>
        public GameContentSource Hp2Models;
        /// <summary>HP2's Harry (HPModels.skharryMesh: 143 bones incl. face and cloak, linked to skHarryAnims, 109 sequences).</summary>
        public const string Hp2HarryMesh = Hp2Characters.HarryMesh;
        /// <summary>Marks a drawn-mesh path that comes from <see cref="Hp2Models"/> instead of <see cref="Content"/>.</summary>
        const string Hp2Prefix = "hp2:";
        public static readonly Color[] SlotColors = { new Color(0.85f, 0.2f, 0.2f), new Color(0.2f, 0.5f, 0.95f), new Color(0.25f, 0.8f, 0.3f) };

        enum Kind { None, Player, Level, Spawned }

        sealed class Visual
        {
            public Kind Kind;
            public GameObject Go;
            public UnrealAnimator Anim;
            public string SimSequence;
            public int PlayerSlot = -1;
            /// <summary>The mesh drawn (TryMesh), null for a capsule or a level visual.</summary>
            public string DrawnMesh;
            // level binding
            public ActorView LevelView;
            public Vector3 Offset;
            public float X0, Y0, Z0;
            /// <summary>The actor's Location lies in solid BSP space (no leaf): the original's renderer never draws it.</summary>
            public bool InSolid, SolidKnown;
            /// <summary>Next real time this spawned/player mesh is relit (FaithfulLighting.ShadeActor).</summary>
            public float NextLight;
            public Renderer LitRenderer;
            public float SolidX, SolidY, SolidZ;
            public int P0, Yw0, R0;
            public bool Moved, IsMover, NeedsPlacement;
            public bool LastHidden;
            public string AnimSource;
            /// <summary>FB1210 D2: the main-channel tween seconds left the last frame (Ue2TweenSource); a larger value is a
            /// new tween.</summary>
            public float TweenLeft;
            /// <summary>The simulation has posed this actor at least once (AnimSequence found in the mesh).</summary>
            public bool SimPosed;
            /// <summary>The pose changed this frame and is applied once at the end of Present (L1).</summary>
            public bool PendingApply;
            /// <summary>Players drawn with another mesh than their pawn's (co-op Ron/Hermione on Harry pawns): the drawn
            /// mesh's bounding-box bottom in actor units, (BoundingBox.Min.Z − Origin.Z) · Scale.Z; NaN = use the sim's offset.</summary>
            public float DrawnBoxMinZ = float.NaN;
            /// <summary>Not the original (HP2 co-op, L55): the pawn mesh whose animation set drives the drawn mesh (null: its own).</summary>
            public string AnimFromPawnMesh;
            /// <summary>HP2-models option: drawn with an HP2 mesh (sequence/bone names mapped from HP1's).</summary>
            public bool Hp2Swap;
            /// <summary>HP2-models option: added to the sim's mesh offset so the HP2 mesh's feet stand where HP1's would
            /// (HP1 bottom − HP2 bottom, each (BoundingBox.Min.Z − Origin.Z) · Scale.Z · DrawScale).</summary>
            public float SwapDeltaZ;
            /// <summary>HP2-models option: the character drawn (null: none), the HP1 mesh it replaces when that is not the
            /// pawn's own (co-op Ron/Hermione: its bottom in actor units, else NaN), the placed actor's level view hidden
            /// meanwhile, and the blink state.</summary>
            public Hp2Character Hp2Char;
            public float Hp1BoxMinZ = float.NaN;
            public ActorView HiddenLevelView;
            public int BlinkMode;
            public float NextBlink, BlinkStart, BlinkLength;
            public bool Blinking;
            /// <summary>HP2-models option: the HP1 mesh the sim animates (its sequence lengths for the rate-matched loops),
            /// the rate-matched loop state (HP1 sequence, last AnimFrame, drawn HP2 fraction) and the talk rule's state.</summary>
            public MeshAsset Hp1Asset;
            public string RateSeq;
            public float RateLast, RateFrac;
            public bool TalkActive;
            public float TalkGestureAt, TalkGestureLen, TalkNext;
            public Hp2Sequence TalkGesture;
            /// <summary>HP2-models option, a held item (<see cref="Hp2HeldProp"/>, Hagrid's Norbert): its frame (scaled to
            /// HP1's size), its animator and renderer, HP1's sequence on the HP2 skeleton (holding arm), the HP1 sequence index
            /// and fraction drawn now, and HP1's DrawScale / the HP2 visual's.</summary>
            public Transform HeldFrame;
            public UnrealAnimator HeldAnim;
            public Renderer HeldRenderer;
            public Unreal.Formats.Meshes.PoseEvaluator HoldEval;
            public int[] HeldBoneMap;
            public int HoldSeq = -1;
            public float HoldFrame, HeldScaleRatio = 1f;
            public float LastOffZ;
            /// <summary>The simulation's Mesh when the visual was made (null: not known yet); a change rebuilds it.</summary>
            public string MeshPath;
            /// <summary>HP3: the Skins the visual was built with (the simulation's cached array; another array rebuilds it).</summary>
            public string[] SkinsSeen;
            /// <summary>HP2: the Skin used to build the visual, which may differ from its initial simulation value.</summary>
            public string SkinSeen;
            /// <summary>Transparency (1 - Opacity) the renderers are drawn with now.</summary>
            public float AppliedTransparency;
            /// <summary>Player pawns: the held weapon (wand) drawn at the weapon bone (root object), its mesh and transparency.</summary>
            public Transform Weapon;
            public UnrealAnimator WeaponAnim;
            public string WeaponPath;
            public float WeaponTransparency;
            /// <summary>L32: the DrawScale the mesh was built with (spawned) and the one applied now (NaN: none yet).</summary>
            public float BuiltScale = 1f, AppliedScale = float.NaN;
            public Vector3 BaseLocalScale = Vector3.one;
            /// <summary>L31: a spawned sprite's texture (a change rebuilds it); a texture that could not be built (not retried).</summary>
            public string SpriteTexture, TriedTexture;
            /// <summary>PERF round 2: the root placement and active state last applied (a frame that would set the same
            /// values skips the transform/SetActive calls); a mover's "Brush" child.</summary>
            public Vector3 XfPos;
            public Quaternion XfRot;
            public bool XfValid, ActiveKnown, ActiveNow;
            /// <summary>PERF round 3: the last FindSequence lookup of DriveAnimation (sequence string, animation sets, answer).</summary>
            public string SeqName;
            public object SeqAnimAsset, SeqAsset;
            public int SeqIndex;
            public bool SeqExact, SeqValid;
            public float AppX, AppY, AppZ, AppOffZ, AppPPX, AppPPY, AppPPZ;
            public int AppP, AppYw, AppR;
            public bool AppValid;
            public Transform BrushXf;
            public bool BrushXfKnown;
        }

        /// <summary>PERF round 2: SetActive only when the state changes (same result, no per-frame native call).</summary>
        static void SetActiveCached(Visual v, bool on)
        {
            if (v.ActiveKnown && v.ActiveNow == on && v.Go.activeSelf == on) return;
            v.Go.SetActive(on);
            v.ActiveKnown = true;
            v.ActiveNow = on;
        }

        static bool IsSprite(in SimActorState s) => s.DrawType == 1 || s.DrawType == 5 || s.DrawType == 7;

        readonly Dictionary<int, Visual> _visuals = new Dictionary<int, Visual>();
        readonly List<int> _ids = new List<int>();
        readonly HashSet<int> _seen = new HashSet<int>();
        readonly List<int> _gone = new List<int>();
        Dictionary<string, ActorView> _byName;
        LevelInstance _level;
        Material _capsuleMat;

        /// <summary>Visuals the presenter created itself (players, spawned actors).</summary>
        public int Count { get { int n = 0; foreach (var v in _visuals.Values) if (v.Go != null && v.Kind != Kind.Level) n++; return n; } }
        /// <summary>Level visuals currently moved by the simulation.</summary>
        public int MovedLevelActors { get { int n = 0; foreach (var v in _visuals.Values) if (v.Kind == Kind.Level && v.Moved) n++; return n; } }

        public GameObject VisualOf(int id) => _visuals.TryGetValue(id, out var v) ? (v.Go != null ? v.Go : v.LevelView != null ? v.LevelView.gameObject : null) : null;
        public UnrealAnimator AnimatorOf(int id) => _visuals.TryGetValue(id, out var v) ? v.Anim : null;
        /// <summary>Why a visual is (not) drawn: kind, in solid space, last hidden state, level view built hidden (H2.15 audit, tests).</summary>
        public string DescribeVisual(int id) => _visuals.TryGetValue(id, out var v)
            ? $"kind {v.Kind} inSolid {v.InSolid} lastHidden {v.LastHidden} mover {v.IsMover} levelHidden {(v.LevelView != null && v.LevelView.Hidden)} hp2swap {v.Hp2Swap}"
            : "no visual";
        /// <summary>"sim" (posed from AnimSequence/AnimFrame), "sim→name" (equivalent sequence), "held" (no AnimSequence: last pose kept), "velocity" (fallback), or null.</summary>
        public string AnimSource(int id) => _visuals.TryGetValue(id, out var v) ? v.AnimSource : null;

        /// <summary>Wall time of the last Present (ms; L1 profiling).</summary>
        public double LastPresentMs { get; private set; }
        readonly System.Diagnostics.Stopwatch _presentSw = new System.Diagnostics.Stopwatch();

        void LateUpdate() { _presentSw.Restart(); Present(); LastPresentMs = _presentSw.Elapsed.TotalMilliseconds; }

        /// <summary>Visuals rebuilt because the simulation changed an actor's Mesh (tests, tour log).</summary>
        public int MeshChanges { get; private set; }

        readonly List<SimActorState> _channelStates = new List<SimActorState>();
        readonly Dictionary<int, int> _channelOwner = new Dictionary<int, int>();
        readonly HashSet<int> _channelSeen = new HashSet<int>();

        /// <summary>Animation channels drawn over their owners' poses this frame (tests, tour log).</summary>
        public int ChannelsDrawn { get; private set; }

        /// <summary>
        /// KW animation channels (Engine.AnimChannel actors: Fluffy's heads, Harry's carry channel): the channel's
        /// AnimSequence/AnimFrame replace the owner's pose from the channel's root bone down (AT_Replace; other blend types
        /// are drawn the same way, **uncertain**). The channel actors themselves are DT_None.
        /// </summary>
        /// <summary>HP2-models option: an HP1 channel (root bone, sequence) on an HP2 mesh, names mapped (Hp2Characters).
        /// Channels draw from the mesh's own set only (a borrowed HP2 Harry sequence is not used for a channel).</summary>
        /// Owner feedback 2026-11-14 (Harry waved his left hand when casting): the character's table comes first — HP1's
        /// aim loop "wave" is HP2's CastAim (HP2's own "wave" is a left-handed greeting; hgame.cHarryAnimChannel's
        /// stateCasting loops CastAim on the upper body, stateCast plays Cast), and a borrowed HP2 Harry sequence is drawn
        /// on the channel too (co-op Ron/Hermione aim with HP2 Harry's CastAim).
        bool SetHp2Channel(Visual v, int key, string root, string seq, float frame)
        {
            var anim = v.Anim;
            string bone = Hp2Characters.BoneName(root);
            var alt = HarryAlt(v);
            var r = Hp2Characters.Resolve(v.Hp2Char, anim.Asset, alt, seq);
            if (!r.Valid) return anim.SetChannel(key, bone, seq, frame);
            float f = r.Hold >= 0 ? r.Hold : frame;
            return r.Alt ? anim.SetChannel(key, bone, alt, r.Index, f) : anim.SetChannel(key, bone, r.Name, f);
        }

        void PresentChannels()
        {
            _channelSeen.Clear();
            int drawn = 0;
            foreach (var c in _channelStates)
            {
                if (!_visuals.TryGetValue(c.ChannelOwnerId, out var owner) || owner.Anim == null) continue;
                _channelSeen.Add(c.Id);
                _channelOwner[c.Id] = c.ChannelOwnerId;
                // K13/K7 (owner 2026-11-13): a channel without a sequence (Harry.ModernEndAimChannel clears it after a modern
                // cast; cHarryAnimChannel idle) no longer overrides the owner. Before, its last pose stayed applied: Harry's
                // hands froze in the cast's last frame and his arms stayed stiff over run/strafe/climb animations.
                bool none = string.IsNullOrEmpty(c.AnimSequence) || string.Equals(c.AnimSequence, "None", StringComparison.OrdinalIgnoreCase);
                if (none) { if (owner.Anim.RemoveChannel(c.Id)) owner.Anim.Apply(); }   // re-pose without the channel
                else if (owner.Hp2Char != null ? SetHp2Channel(owner, c.Id, c.ChannelRootBone, c.AnimSequence, c.AnimFrame)
                                       : owner.Anim.SetChannel(c.Id, c.ChannelRootBone, c.AnimSequence, c.AnimFrame)) drawn++;
            }
            List<int> gone = null;
            foreach (var kv in _channelOwner)
                if (!_channelSeen.Contains(kv.Key))
                {
                    if (_visuals.TryGetValue(kv.Value, out var o) && o.Anim != null) o.Anim.RemoveChannel(kv.Key);
                    (gone ??= new List<int>()).Add(kv.Key);
                }
            if (gone != null) foreach (var k in gone) _channelOwner.Remove(k);
            foreach (var kv in _channelOwner)
                if (_visuals.TryGetValue(kv.Value, out var o) && o.Anim != null && o.Anim.ChannelCount > 0) ApplyNowOrLater(o);
            ChannelsDrawn = drawn;
        }

        /// <summary>
        /// Presentation-only mouth channels (HP2 lip sync, owner feedback L2; SimAudio.ReadMouths): (owner actor id, root
        /// bone, sequence, AnimFrame 0..1) — drawn like the simulation's channels. Null: none.
        /// </summary>
        public Action<List<(int Owner, string Root, string Sequence, float Frame)>> MouthSource;
        readonly List<(int Owner, string Root, string Sequence, float Frame)> _mouths = new List<(int, string, string, float)>();
        readonly HashSet<int> _mouthOwners = new HashSet<int>(), _mouthSeen = new HashSet<int>();
        /// <summary>Mouth channels drawn this frame (tests, tour log).</summary>
        public int MouthsDrawn { get; private set; }
        const int MouthKeyBase = -1000000;

        /// <summary>Skeletal poses applied this frame / skipped because the mesh was not drawn last frame (tests, L1).</summary>
        public int PosesApplied { get; private set; }
        public int PosesSkipped { get; private set; }

        /// <summary>
        /// Players are posed at once (their wand is placed from the posed hand right after); everyone else once at the
        /// end of Present, after the simulation's channels and the mouths (before: up to three skeletal evaluations per
        /// actor per frame).
        /// </summary>
        void ApplyNowOrLater(Visual v)
        {
            if (v.Kind == Kind.Player) { v.Anim.Apply(); PlaceWeapon(v); }
            else v.PendingApply = true;
        }

        /// <summary>
        /// Not the original (performance, owner feedback L1: Grandstaircase_hub's 69 students cost ~45 ms a frame in the
        /// editor): a skinned mesh no camera drew last frame (Renderer.isVisible) is not re-posed; it is posed again as
        /// soon as it is drawn (one frame late at worst, while it enters the view).
        /// </summary>
        void ApplyPending()
        {
            int applied = 0, skipped = 0;
            foreach (var v in _visuals.Values)
            {
                if (!v.PendingApply) continue;
                v.PendingApply = false;
                if (v.Anim == null) continue;
                var smr = v.Anim.SkinnedRenderer;
                if (smr != null && !smr.isVisible && v.SimPosed && v.Anim.Bones != null) { skipped++; continue; }
                v.Anim.Apply();
                applied++;
            }
            PosesApplied = applied;
            PosesSkipped = skipped;
        }

        readonly HashSet<int> _talkingNow = new HashSet<int>();
        /// <summary>Actors whose mouth is open with a line this frame (tests, logs).</summary>
        public IReadOnlyCollection<int> TalkingNow => _talkingNow;

        void PresentMouths()
        {
            _talkingNow.Clear();
            _mouths.Clear();
            MouthSource?.Invoke(_mouths);
            if (_mouths.Count == 0 && _mouthOwners.Count == 0) { MouthsDrawn = 0; return; }
            _mouthSeen.Clear();
            int drawn = 0;
            foreach (var m in _mouths)
            {
                if (!_visuals.TryGetValue(m.Owner, out var o) || o.Anim == null) continue;
                _mouthSeen.Add(m.Owner);
                if (o.Anim.SetChannel(MouthKeyBase - m.Owner, m.Root, m.Sequence, m.Frame))
                {
                    ApplyNowOrLater(o);
                    drawn++;
                    if (m.Frame > 0.05f && string.Equals(m.Sequence, "mouth_anim", StringComparison.Ordinal)) _talkingNow.Add(m.Owner);
                }
            }
            foreach (var id in _mouthOwners)
                if (!_mouthSeen.Contains(id) && _visuals.TryGetValue(id, out var o) && o.Anim != null) o.Anim.RemoveChannel(MouthKeyBase - id);
            _mouthOwners.Clear();
            foreach (var id in _mouthSeen) _mouthOwners.Add(id);
            MouthsDrawn = drawn;
        }

        // ------------------------------------------------------------------------------------------ HP3 lip sync (H3.7 T1)

        /// <summary>
        /// HP3 viseme lip sync (SimAudio.ReadVisemes): (owner actor id, the 9 stages' blend alphas). Drawn as UE2 blend
        /// stages 25..33 (KWPawn LIPSYNC_ANIMCHANNEL_MIN..MAX) on Pawn.MouthBone ('Body__Mouth'), each playing its viseme
        /// anim (AI, E, O, U, CDGKNRSthYZ, L, WQ, MBP, FV) at rate 0 and frame 0.5 (FLipGenLipSync::Init, Engine.dll
        /// !0x103e9f90). **Not the original:** MouthBone is Pawn's default for every pawn (no HP3 class or map overrides it
        /// in the shipped scripts; per-actor values are not read). Null: none.
        /// </summary>
        public Action<List<(int Owner, float[] Alpha)>> VisemeSource;
        readonly List<(int Owner, float[] Alpha)> _visemes = new List<(int, float[])>();
        readonly HashSet<int> _visemeOwners = new HashSet<int>(), _visemeSeen = new HashSet<int>();
        readonly Dictionary<int, float[]> _visemesNow = new Dictionary<int, float[]>();
        /// <summary>Actors whose viseme stages are drawn this frame and their alphas (tests, logs).</summary>
        public IReadOnlyDictionary<int, float[]> VisemesNow => _visemesNow;
        /// <summary>Viseme stages that matched a bone and an anim this frame (tests).</summary>
        public int VisemeStagesDrawn { get; private set; }
        const int VisemeKeyBase = -3000000;

        void PresentVisemes()
        {
            _visemesNow.Clear();
            _visemes.Clear();
            VisemeSource?.Invoke(_visemes);
            if (_visemes.Count == 0 && _visemeOwners.Count == 0) { VisemeStagesDrawn = 0; return; }
            _visemeSeen.Clear();
            int drawn = 0;
            var table = Unreal.Formats.Audio.Hp3LipSync.Table;
            foreach (var m in _visemes)
            {
                if (!_visuals.TryGetValue(m.Owner, out var o) || o.Anim == null) continue;
                _visemeSeen.Add(m.Owner);
                bool any = false;
                for (int i = 0; i < table.Length && i < m.Alpha.Length; i++)
                    if (o.Anim.SetBlendChannel(VisemeKeyBase - m.Owner * 16 - i, Unreal.Formats.Audio.Hp3LipSync.DefaultMouthBone, table[i].Anim,
                                               0.5f, m.Alpha[i], Unreal.Formats.Audio.Hp3LipSync.FirstStage + i)) { drawn++; any = true; }
                if (any) { ApplyNowOrLater(o); _visemesNow[m.Owner] = (float[])m.Alpha.Clone(); }
            }
            foreach (var id in _visemeOwners)
                if (!_visemeSeen.Contains(id) && _visuals.TryGetValue(id, out var o) && o.Anim != null)
                {
                    for (int i = 0; i < table.Length; i++) o.Anim.RemoveChannel(VisemeKeyBase - id * 16 - i);
                    ApplyNowOrLater(o);
                }
            _visemeOwners.Clear();
            foreach (var id in _visemeSeen) _visemeOwners.Add(id);
            VisemeStagesDrawn = drawn;
        }

        // ------------------------------------------------------------------------------------------ UE2 channels (HP3)

        /// <summary>
        /// H3.9 T8: UE2 skeletal channels the simulation keeps beyond channel 0 (HP3 HPCharacter's cast channels 12
        /// 'body_root' and 14 'Body_rClav': the readied wand 'castaim' and the release 'Cast1'): (owner actor id, bone,
        /// sequence, frame 0..1, blend alpha, channel number). Drawn as UE2 blend stages in channel order (per-bone slerp
        /// by the alpha from the bone down, after channel 0). Null: none.
        /// </summary>
        public Action<List<(int Owner, string Bone, string Sequence, float Frame, float Alpha, int Stage)>> Ue2ChannelSource;
        readonly List<(int Owner, string Bone, string Sequence, float Frame, float Alpha, int Stage)> _ue2Channels = new List<(int, string, string, float, float, int)>();
        readonly Dictionary<int, string> _ue2ChannelSeq = new Dictionary<int, string>();
        readonly Dictionary<int, int> _ue2ChannelOwner = new Dictionary<int, int>();
        readonly HashSet<int> _ue2ChannelKeys = new HashSet<int>(), _ue2ChannelSeen = new HashSet<int>();
        readonly Dictionary<int, string> _ue2ChannelsNow = new Dictionary<int, string>();
        /// <summary>Owner actor id → "stage:sequence@frame a=alpha …" of the UE2 channels drawn this frame (tests, logs).</summary>
        public IReadOnlyDictionary<int, string> Ue2ChannelsNow => _ue2ChannelsNow;
        /// <summary>Tests (H3.29, the NetLobby flake): owner actor id → why its last fed UE2 channel was not drawn.</summary>
        public IReadOnlyDictionary<int, string> Ue2ChannelSkips => _ue2ChannelSkips;
        readonly Dictionary<int, string> _ue2ChannelSkips = new Dictionary<int, string>();
        const int Ue2ChannelKeyBase = -40000000;

        void PresentUe2Channels()
        {
            _ue2ChannelsNow.Clear();
            _ue2Channels.Clear();
            Ue2ChannelSource?.Invoke(_ue2Channels);
            if (_ue2Channels.Count == 0 && _ue2ChannelKeys.Count == 0) return;
            _ue2ChannelSeen.Clear();
            foreach (var c in _ue2Channels)
            {
                if (!_visuals.TryGetValue(c.Owner, out var o) || o.Anim == null) { _ue2ChannelSkips[c.Owner] = o == null ? "no visual" : "no animator"; continue; }
                int key = Ue2ChannelKeyBase - c.Owner * 64 - c.Stage;
                // SetBlendChannel keeps a stage's sequence: a new sequence on the channel (castaim → Cast1) starts it anew.
                if (_ue2ChannelSeq.TryGetValue(key, out var was) && !string.Equals(was, c.Sequence, StringComparison.OrdinalIgnoreCase)) o.Anim.RemoveChannel(key);
                if (!o.Anim.SetBlendChannel(key, c.Bone, c.Sequence, c.Frame, c.Alpha, c.Stage)) { _ue2ChannelSkips[c.Owner] = $"SetBlendChannel({c.Bone}, {c.Sequence}) false on {o.DrawnMesh}"; continue; }
                _ue2ChannelSeq[key] = c.Sequence;
                _ue2ChannelOwner[key] = c.Owner;
                _ue2ChannelSeen.Add(key);
                _ue2ChannelsNow[c.Owner] = (_ue2ChannelsNow.TryGetValue(c.Owner, out var d) ? d + " " : "") + string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1}@{2:0.00} a={3:0.00}", c.Stage, c.Sequence, c.Frame, c.Alpha);
                ApplyNowOrLater(o);
            }
            foreach (var key in _ue2ChannelKeys)
                if (!_ue2ChannelSeen.Contains(key))
                {
                    if (_ue2ChannelOwner.TryGetValue(key, out int id) && _visuals.TryGetValue(id, out var o) && o.Anim != null) { o.Anim.RemoveChannel(key); ApplyNowOrLater(o); }
                    _ue2ChannelSeq.Remove(key);
                    _ue2ChannelOwner.Remove(key);
                }
            _ue2ChannelKeys.Clear();
            foreach (var k in _ue2ChannelSeen) _ue2ChannelKeys.Add(k);
        }

        /// <summary>
        /// H3.11 round 4: UE2 SetBoneRotation controllers (owner actor id, bone, pitch, yaw, roll, alpha) — HP3's head look
        /// (neck and head toward the target). Applied by the animator over the pose. Null: none.
        /// </summary>
        public Action<List<(int Owner, string Bone, int Pitch, int Yaw, int Roll, float Alpha)>> Ue2BoneTurnSource;
        readonly List<(int Owner, string Bone, int Pitch, int Yaw, int Roll, float Alpha)> _boneTurns = new List<(int, string, int, int, int, float)>();
        readonly HashSet<int> _boneTurnOwners = new HashSet<int>(), _boneTurnOwnersNow = new HashSet<int>();
        /// <summary>Owner actor id → "bone p/y/r" of the bone turns drawn this frame (tests, logs).</summary>
        public readonly Dictionary<int, string> BoneTurnsNow = new Dictionary<int, string>();

        void PresentUe2BoneTurns()
        {
            BoneTurnsNow.Clear();
            _boneTurns.Clear();
            Ue2BoneTurnSource?.Invoke(_boneTurns);
            if (_boneTurns.Count == 0 && _boneTurnOwners.Count == 0) return;
            _boneTurnOwnersNow.Clear();
            foreach (var t in _boneTurns)
            {
                if (!_visuals.TryGetValue(t.Owner, out var o) || o.Anim == null) continue;
                if (!_boneTurnOwnersNow.Contains(t.Owner)) { o.Anim.ClearBoneTurns(); _boneTurnOwnersNow.Add(t.Owner); }
                if (!o.Anim.SetBoneTurn(t.Bone, t.Pitch, t.Yaw, t.Roll, t.Alpha)) continue;
                BoneTurnsNow[t.Owner] = (BoneTurnsNow.TryGetValue(t.Owner, out var d) ? d + " " : "") + $"{t.Bone} {t.Pitch}/{t.Yaw}/{t.Roll}";
                ApplyNowOrLater(o);
            }
            foreach (var id in _boneTurnOwners)
                if (!_boneTurnOwnersNow.Contains(id) && _visuals.TryGetValue(id, out var o) && o.Anim != null) { o.Anim.ClearBoneTurns(); ApplyNowOrLater(o); }
            _boneTurnOwners.Clear();
            foreach (var id in _boneTurnOwnersNow) _boneTurnOwners.Add(id);
        }
        // ------------------------------------------------------------------------------------------ HP2 faces (option)

        const int BlinkKeyBase = -2000000;
        /// <summary>Blink channels drawn this frame (tests).</summary>
        public int BlinksDrawn { get; private set; }

        /// <summary>
        /// **Not the original (HP2-models option; HP1 has no eye animation):** HP2 characters blink on a timer — HP2's
        /// own eye channel (eye_root) with its eye_blink sequence, or eye_close then eye_open where the set has no eye_blink
        /// (skGenMaleAnims). HP2 plays its facial channels from [Mood] tags and timers (docs/specs/hp2-models-in-hp1.md §5);
        /// the interval here (2.5–6 s, per actor) is **uncertain**, chosen by eye.
        /// </summary>
        void PresentBlinks()
        {
            int drawn = 0;
            float now = Time.time;
            foreach (var kv in _visuals)
            {
                var v = kv.Value;
                if (v.Hp2Char == null || v.Anim == null || v.Anim.Asset == null || v.Go == null || !v.Go.activeInHierarchy) continue;
                var a = v.Anim.Asset;
                if (v.BlinkMode == 0)
                {
                    bool eyes = HasBone(a, "eye_root");
                    int b = a.SequenceIndex("eye_blink");
                    if (eyes && b >= 0) { v.BlinkMode = 1; v.BlinkLength = Mathf.Max(0.1f, a.Data.Animation.Moves[b].TrackTime); }
                    else if (eyes && a.SequenceIndex("eye_close") >= 0 && a.SequenceIndex("eye_open") >= 0) { v.BlinkMode = 2; v.BlinkLength = 0.24f; }
                    else v.BlinkMode = -1;
                    v.NextBlink = now + 1f + Hash01(kv.Key, 0) * 4f;
                }
                if (v.BlinkMode < 0) continue;
                if (!v.Blinking && now >= v.NextBlink)
                {
                    v.Blinking = true;
                    v.BlinkStart = now;
                    v.NextBlink = now + 2.5f + Hash01(kv.Key, (int)(now * 10f)) * 3.5f;
                }
                if (!v.Blinking) continue;
                float t = (now - v.BlinkStart) / v.BlinkLength;
                int key = BlinkKeyBase - kv.Key;
                if (t >= 1f) { v.Blinking = false; if (v.Anim.RemoveChannel(key)) ApplyNowOrLater(v); continue; }
                bool ok = v.BlinkMode == 1 ? v.Anim.SetChannel(key, "eye_root", "eye_blink", t)
                        : t < 0.5f ? v.Anim.SetChannel(key, "eye_root", "eye_close", t * 2f) : v.Anim.SetChannel(key, "eye_root", "eye_open", t * 2f - 1f);
                if (ok) { ApplyNowOrLater(v); drawn++; }
            }
            BlinksDrawn = drawn;
        }

        static float Hash01(int id, int salt)
        {
            uint h = (uint)id * 2654435761u ^ (uint)salt * 2246822519u;
            h ^= h >> 15; h *= 2654435761u; h ^= h >> 13;
            return (h % 10000u) / 10000f;
        }

        static bool HasBone(MeshAsset a, string bone)
        {
            var sk = a.Data.Skeletal;
            if (sk == null) return false;
            foreach (var b in sk.RefSkeleton) if (string.Equals(b.Name, bone, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// **Not the original (HP2-models option):** the actor whose HP2 mouth moves with a line of <paramref name="speaker"/>
        /// (DialogSpeakers name) that plays on actor <paramref name="soundActorId"/>: that actor itself when it is drawn as
        /// the speaker (bump lines, Harry's own voice), else the nearest drawn character the speaker names — HP1 plays every
        /// dialogue voice on Harry (HPBase.baseDialog.DeliverDialog), so the cut-scene speaker is found by name. 0: none.
        /// </summary>
        public int Hp2SpeakerActor(string speaker, int soundActorId) =>
            string.IsNullOrEmpty(speaker) ? 0 : Hp2SpeakerActor(new[] { speaker }, soundActorId, 0);

        /// <summary>
        /// As above for a line one of <paramref name="speakers"/> says (HP1's pair lines, Fred &amp; George): the sound's
        /// actor when it is drawn as one of them; else among the drawn actors of those characters the one the simulation
        /// shows talking (its HP1 sequence is a talk sequence — CUT_TALK plays it on the cast member who speaks), then
        /// <paramref name="previous"/> (the pick made earlier for the same line, so the mouth does not jump), then the
        /// nearest. 0: none.
        /// </summary>
        public int Hp2SpeakerActor(IReadOnlyList<string> speakers, int soundActorId, int previous)
        {
            if (Hp2Models == null || speakers == null || speakers.Count == 0) return 0;
            Vector3 at = Vector3.zero;
            bool haveAt = false;
            if (_visuals.TryGetValue(soundActorId, out var sv))
            {
                if (SpeaksAny(sv, speakers) && sv.Go != null && sv.Go.activeInHierarchy) return soundActorId;
                var go = sv.Go != null ? sv.Go : sv.LevelView != null ? sv.LevelView.gameObject : null;
                if (go != null) { at = go.transform.position; haveAt = true; }
            }
            int best = 0, bestRank = int.MaxValue;
            float bestD = float.MaxValue;
            foreach (var kv in _visuals)
            {
                var v = kv.Value;
                if (v.Hp2Char == null || !SpeaksAny(v, speakers) || v.Go == null || !v.Go.activeInHierarchy) continue;
                bool talking = v.SimSequence != null && v.SimSequence.IndexOf("talk", StringComparison.OrdinalIgnoreCase) >= 0;
                int rank = talking ? 0 : kv.Key == previous ? 1 : 2;
                float d = haveAt ? (v.Go.transform.position - at).sqrMagnitude : 0f;
                if (rank < bestRank || (rank == bestRank && d < bestD)) { bestRank = rank; bestD = d; best = kv.Key; }
            }
            return best;
        }

        static bool SpeaksAny(Visual v, IReadOnlyList<string> speakers)
        {
            if (v.Hp2Char == null) return false;
            for (int i = 0; i < speakers.Count; i++) if (v.Hp2Char.Speaks(speakers[i])) return true;
            return false;
        }

        /// <summary>The HP2 character an actor is drawn as (null: none; HP2-models option).</summary>
        public Hp2Character Hp2CharacterOf(int id) => _visuals.TryGetValue(id, out var v) ? v.Hp2Char : null;

        /// <summary>Tests and logs: every visual drawn as an HP2 character — "id name mesh source/sequence".</summary>
        public List<string> DescribeHp2Characters()
        {
            var r = new List<string>();
            foreach (var kv in _visuals)
                if (kv.Value.Hp2Char != null)
                    r.Add($"{kv.Key} {kv.Value.Hp2Char.Name} {kv.Value.DrawnMesh} {kv.Value.AnimSource}/{kv.Value.Anim?.SequenceName} active {kv.Value.Go != null && kv.Value.Go.activeInHierarchy}");
            return r;
        }

        /// <summary>Tests: the visual root of an actor drawn as an HP2 character (null: none).</summary>
        public Transform Hp2VisualOf(int id) => _visuals.TryGetValue(id, out var v) && v.Hp2Char != null && v.Go != null ? v.Go.transform : null;

        readonly Dictionary<string, Unreal.Formats.Meshes.PoseEvaluator> _harryAlt = new Dictionary<string, Unreal.Formats.Meshes.PoseEvaluator>(StringComparer.OrdinalIgnoreCase);

        /// <summary>HP2 Harry's animation set evaluated on this visual's skeleton (characters that borrow it), else null.</summary>
        Unreal.Formats.Meshes.PoseEvaluator HarryAlt(Visual v)
        {
            if (v.Hp2Char == null || !v.Hp2Char.BorrowHarry || Hp2Models == null || v.Anim?.Asset?.Data?.Skeletal == null) return null;
            string key = v.Anim.Asset.Key ?? "";
            if (_harryAlt.TryGetValue(key, out var ev)) return ev;
            try
            {
                var harry = Hp2Models.Meshes.Get(Hp2Characters.HarryMesh);
                if (harry?.Data?.Animation != null) ev = new Unreal.Formats.Meshes.PoseEvaluator(v.Anim.Asset.Data.Skeletal, harry.Data.Animation);
            }
            catch (Exception ex) { Debug.LogWarning("[Presenter] HP2 Harry animations: " + ex.Message); }
            _harryAlt[key] = ev;
            return ev;
        }

        /// <summary>
        /// FB1210 D2 (HP3): actors whose main-channel tweens are drawn — (actor id, main sequence, seconds of its tween
        /// left (0 when none), the tween's progress TweenAlpha) — the Dementors (Hp3Simulation.ReadTweens). When a tween
        /// starts the presenter blends from the pose it drew last into the new animation, weighted by the sim's
        /// TweenAlpha (UnrealAnimator.CrossFade / CrossFadeWeight), as UE2's PlayAnim/LoopAnim TweenTime (the Dementors'
        /// idle/Flee loops tween 0.05-2.3 s). Null: none. **Not the original (labelled):** other actors still change
        /// sequence at once; an online client gets no tweens (the presentation feed does not carry them).
        /// </summary>
        public Action<List<(int Owner, string Sequence, float Seconds, float Alpha)>> Ue2TweenSource;
        readonly List<(int Owner, string Sequence, float Seconds, float Alpha)> _tweens = new List<(int, string, float, float)>();
        readonly Dictionary<int, (string Sequence, float Seconds, float Alpha)> _tweenOf = new Dictionary<int, (string, float, float)>();

        public void Present()
        {
            if (Poses == null) return;
            _tweenOf.Clear();
            if (Ue2TweenSource != null)
            {
                _tweens.Clear();
                Ue2TweenSource(_tweens);
                foreach (var t in _tweens) _tweenOf[t.Owner] = (t.Sequence, t.Seconds, t.Alpha);
            }
            long tp = PerfDetail.Now();
            _ids.Clear();
            Poses.CollectIds(_ids);
            _seen.Clear();
            _lights.Clear();
            _channelStates.Clear();
            _attached.Clear();
            foreach (var id in _ids)
            {
                if (!Poses.TryGetPose(id, out var s)) continue;
                _seen.Add(id);
                // Possession changed (the level's harry0 is a placed actor until player 1 joins, and again after he leaves).
                if (_visuals.TryGetValue(id, out var v) && ((v.Kind == Kind.Player) != (s.PlayerSlot >= 0) || (v.Kind == Kind.Player && v.PlayerSlot != s.PlayerSlot)
                    || (v.Kind == Kind.Player && v.DrawnMesh != null && !string.Equals(v.DrawnMesh, PlayerMesh(s), StringComparison.OrdinalIgnoreCase))
                    || (v.Kind == Kind.Player && v.AnimFromPawnMesh != null && !string.Equals(v.AnimFromPawnMesh, s.Mesh, StringComparison.OrdinalIgnoreCase))))
                {
                    Release(v, stillExists: true);
                    _visuals.Remove(id);
                    v = null;
                }
                // HP2-models option: an NPC whose drawn character changes (option toggled, the sim changed its Mesh) is rebuilt.
                if (v != null && v.Kind != Kind.Player && (v.Hp2Swap || Hp2Models != null))
                {
                    string want = NpcHp2Path(s);
                    if ((want != null) != v.Hp2Swap || (want != null && !string.Equals(want, v.DrawnMesh, StringComparison.OrdinalIgnoreCase)))
                    {
                        Release(v, stillExists: true);
                        _visuals.Remove(id);
                        v = null;
                    }
                }
                bool newVisual = v == null;
                if (newVisual)
                {
                    _visuals[id] = v = Create(s);
                    v.MeshPath = s.Mesh;
                    v.SkinSeen = v.Kind == Kind.Level ? v.LevelView.Props?.Object("Skin") : s.Skin;
                    if (v.Kind == Kind.Spawned) v.SkinsSeen = s.Skins;
                }
                if (!newVisual && IsSprite(s) && !string.IsNullOrEmpty(s.Texture) && ((v.Kind == Kind.None && v.TriedTexture != s.Texture)
                         || (v.Kind == Kind.Spawned && v.SpriteTexture != null && v.SpriteTexture != s.Texture)))
                {
                    // Owner feedback L31 (2026-11-14: "the spell-symbol VFX doesn't appear while aiming"): hgame.GestureSprite
                    // is spawned with Texture None (SpellCursor.PreBeginPlay) and gets the spell's sign texture only when the
                    // cursor locks on (TurnOnSpellGestureFX) — the visual made at spawn was "nothing" and never rebuilt.
                    // A sprite whose Texture appears or changes is (re)built now.
                    Release(v, stillExists: true);
                    _visuals[id] = v = Create(s);
                    v.MeshPath = s.Mesh;
                    if (v.Kind == Kind.None) v.TriedTexture = s.Texture;
                }
                else if (v.Kind != Kind.Player && !v.Hp2Swap && s.DrawType == 2 && !string.IsNullOrEmpty(s.Mesh) && v.MeshPath != null
                         && (!string.Equals(v.MeshPath, s.Mesh, StringComparison.OrdinalIgnoreCase)
                             || (!newVisual && Ue2SkinsChanged(v, s)) || Hp2SkinChanged(v, s)))
                {
                    // Rebuild from the simulation's mesh and materials. A placed pickup can set its skin in PreBeginPlay,
                    // before the presenter has seen its first state (L50).
                    Release(v, stillExists: true);
                    var nv = new Visual { Kind = Kind.Spawned, Go = new GameObject($"Actor {s.Id} ({s.ClassName}, {s.Mesh})") };
                    nv.Go.transform.SetParent(transform, false);
                    if (!TryMesh(nv, s.Mesh, s.DrawScale > 0 ? s.DrawScale : 1f, s.Style, s.Skins, s.Skin, s.Unlit)) { Destroy(nv.Go); nv = new Visual { Kind = Kind.None }; }
                    nv.BuiltScale = s.DrawScale > 0 ? s.DrawScale : 1f;
                    nv.MeshPath = s.Mesh;
                    nv.SkinsSeen = s.Skins;
                    nv.SkinSeen = s.Skin;
                    _visuals[id] = v = nv;
                    MeshChanges++;
                }
                else if (v.MeshPath == null) v.MeshPath = s.Mesh;
                // H3.27: Fred and George's table cards (placed static meshes, level visuals) take the card they sell
                // (VI_WizardCard.SetSkin: Skins[0] = the card's): when the simulation's Skins change, the placed visual is
                // hidden and the static mesh built again with them.
                if ((v.Kind == Kind.Level || v.Kind == Kind.Spawned && !ReferenceEquals(v.SkinsSeen, s.Skins))
                    && s.DrawType == 8 && s.Skins != null && !string.IsNullOrEmpty(s.StaticMesh) && UseMeshes && Content != null
                    && (string.Equals(s.ClassName, "VI_WizardCard", StringComparison.OrdinalIgnoreCase) || string.Equals(s.ClassName, "VI_FinalWizardCard", StringComparison.OrdinalIgnoreCase)))
                {
                    Release(v, stillExists: true);
                    var nv = new Visual { Kind = Kind.Spawned, Go = new GameObject($"Actor {s.Id} ({s.ClassName})") };
                    nv.Go.transform.SetParent(transform, false);
                    GameObject q = null;
                    try { q = Ue2LevelBuilder.BuildSpawnedStaticMesh(Content, nv.Go.transform, s.StaticMesh, s.Skins, s.DrawScale > 0 ? s.DrawScale : 1f, Vector3.one); }
                    catch (Exception ex) { Debug.LogWarning($"[Presenter] static mesh {s.StaticMesh}: {ex.Message}"); }
                    if (q == null) { Destroy(nv.Go); nv = new Visual { Kind = Kind.None }; }
                    nv.BuiltScale = s.DrawScale > 0 ? s.DrawScale : 1f;
                    nv.SkinsSeen = s.Skins;
                    _visuals[id] = v = nv;
                }
                switch (v.Kind)
                {
                    case Kind.Player:
                    case Kind.Spawned:
                        // Player pawns stay drawn when hidden (HP1 scripts hide Harry in some camera states), except the
                        // co-op spectators of a player-1-only section (HP.Sim SoloSection: hidden, no collision, no input).
                        // HP2-models NPCs (drawn in place of a placed/spawned HP1 mesh) also hide with DT_None.
                        long tx = PerfDetail.Now();
                        if (v.Hp2Swap && v.Kind == Kind.Spawned) SetActiveCached(v, !s.Hidden && s.DrawType != 0);
                        // H2.15 (presentation audit): HP2's scripts hide Harry on purpose (the Credits sky, the pit and
                        // ZonePain deaths in hgame.harry.TakeDamage, cut scenes that hide him) and UE1's renderer skips
                        // bHidden actors: an HP2 player pawn follows bHidden (the HP1 rule above is HP1's).
                        else if (v.Kind == Kind.Player && Content?.Game.Game == Unreal.Formats.Core.GameId.HP2) SetActiveCached(v, !s.Hidden);
                        else SetActiveCached(v, !s.Hidden || (v.Kind == Kind.Player && !(s.PlayerSlot > 0 && SpectatorSection != null && SpectatorSection())));
                        {
                            // PERF round 2: the root is set only when its placement changed (beans and props at rest kept
                            // re-setting the same transform every frame); PlaceAttached invalidates it.
                            var pos = MeshOrigin(v, s);
                            var rot = UnrealSpace.ToUnity(s.Pitch, s.Yaw, s.Roll);
                            if (!v.XfValid || !pos.Equals(v.XfPos) || !rot.Equals(v.XfRot))
                            {
                                v.Go.transform.SetPositionAndRotation(pos, rot);
                                v.XfPos = pos; v.XfRot = rot; v.XfValid = true;
                            }
                        }
                        PerfDetail.Add(PerfDetail.PresTransforms, tx);
                        tx = PerfDetail.Now();
                        if (v.Anim != null) DriveAnimation(v, s);
                        if (v.Kind == Kind.Player) PresentWeapon(v, s);
                        if (v.Anim != null && Time.unscaledTime >= v.NextLight) LightSpawned(v, s);
                        PerfDetail.Add(PerfDetail.PresAnim, tx);
                        break;
                    case Kind.Level:
                        long tl = PerfDetail.Now();
                        MoveLevelActor(v, s);
                        PerfDetail.Add(PerfDetail.LevMove, tl);
                        long tla = PerfDetail.Now();
                        // M3: placed characters (NPCs, cut-scene actors) are posed by the simulation like spawned ones.
                        if (v.Anim != null && (s.AnimSequence != null || v.SimPosed)) DriveAnimation(v, s);
                        PerfDetail.Add(PerfDetail.LevAnim, tla);
                        tla = PerfDetail.Now();
                        // H3.4: HP3 placed characters (Ron, Hermione, NPCs) are lit like spawned meshes (UE2 actor lighting).
                        if (v.Anim != null && _level != null && _level.Ue2ActorLights != null && Time.unscaledTime >= v.NextLight) LightSpawned(v, s);
                        PerfDetail.Add(PerfDetail.LevLight, tla);
                        PerfDetail.Add(PerfDetail.PresLevel, tl);
                        break;
                }
                if (s.Transparency != v.AppliedTransparency) ApplyTransparency(v, s.Transparency);
                if (v.Kind == Kind.Spawned || (v.Kind == Kind.Level && !v.IsMover)) ApplyLiveDrawScale(v, s);
                if (s.LightType != 0 && s.LightBrightness != 0)
                    _lights.Add(new FaithfulLighting.DynamicLight
                    {
                        X = s.X, Y = s.Y, Z = s.Z, ClassName = s.ClassName, DrawScale = s.DrawScale, Type = s.LightType, Effect = s.LightEffect,
                        Brightness = s.LightBrightness, Hue = s.LightHue, Saturation = s.LightSaturation, Radius = s.LightRadius,
                    });
                if (s.ChannelOwnerId != 0) _channelStates.Add(s);
                if (s.AttachParentId != 0 && v.Kind == Kind.Spawned) _attached.Add(s);
                if (s.PlayerSlot == 0) _eye = new Vector3(s.X, s.Y, s.Z);
            }
            if (_visuals.Count != _seen.Count)
            {
                _gone.Clear();
                foreach (var id in _visuals.Keys) if (!_seen.Contains(id)) _gone.Add(id);
                foreach (var id in _gone) { Release(_visuals[id], stillExists: false); _visuals.Remove(id); }
            }
            PerfDetail.Add(PerfDetail.PresLoop, tp);
            tp = PerfDetail.Now();
            if (_channelStates.Count > 0 || _channelOwner.Count > 0) PresentChannels();
            PresentMouths();
            PresentVisemes();
            PresentUe2Channels();
            PresentUe2BoneTurns();
            if (Hp2Models != null) PresentBlinks();
            PerfDetail.Add(PerfDetail.PresChannels, tp);
            tp = PerfDetail.Now();
            ApplyPending();
            if (Hp2Models != null) foreach (var hv in _visuals.Values) if (hv.HeldAnim != null) PlaceHeld(hv);
            if (_attached.Count > 0) PlaceAttached();
            PerfDetail.Add(PerfDetail.PresApply, tp);
            tp = PerfDetail.Now();
            if (_level != null && (_lights.Count > 0 || _lastLights > 0))
                DynamicLights = FaithfulLighting.SetDynamicLights(_level, _lights, LightingController.Active != null ? LightingController.Active.TimeSeconds : Time.time, _eye);
            _lastLights = _lights.Count;
            PerfDetail.Add(PerfDetail.PresLights, tp);
        }

        /// <summary>
        /// Owner feedback L32 (2026-11-14): "ectoplasm vanishes instead of shrinking when hit with Skurge". The simulation
        /// shrinks Ectoplasma.DrawScale over fShrinkTime (hgame.Ectoplasma.stateHiding.Tick) and grows it back
        /// (stateShowing); the presenter built each mesh once at its first DrawScale and only followed bHidden, so the slime
        /// stayed full size until it vanished. Now a DrawScale change at run time scales the visual's root about the actor's
        /// origin (URender draws the mesh with the current DrawScale every frame).
        /// </summary>
        void ApplyLiveDrawScale(Visual v, in SimActorState s)
        {
            if (s.DrawType != 2 && s.DrawType != 1) return;   // meshes and sprites
            float target = s.DrawScale;
            if (target == v.AppliedScale) return;
            var root = v.Kind == Kind.Level ? (v.LevelView != null ? v.LevelView.transform : null) : (v.Go != null ? v.Go.transform : null);
            if (root == null) return;
            float built = v.Kind == Kind.Level ? (v.LevelView.Props != null ? v.LevelView.Props.DrawScale : 1f) : v.BuiltScale;
            if (built <= 0f) built = 1f;
            if (float.IsNaN(v.AppliedScale))
            {
                v.BaseLocalScale = root.localScale;
                // Untouched placed actors keep their build exactly (the first frame only records it).
                if (v.Kind == Kind.Level && Mathf.Approximately(target, built)) { v.AppliedScale = target; return; }
            }
            v.AppliedScale = target;
            root.localScale = v.BaseLocalScale * Mathf.Max(0f, target / built);
        }

        /// <summary>The scale ratio a visual is drawn with now (live DrawScale / built DrawScale; 1 when unchanged; tests).</summary>
        public float DrawnScaleRatio(int id)
        {
            if (!_visuals.TryGetValue(id, out var v) || float.IsNaN(v.AppliedScale)) return 1f;
            var root = v.Kind == Kind.Level ? (v.LevelView != null ? v.LevelView.transform : null) : (v.Go != null ? v.Go.transform : null);
            return root == null || v.BaseLocalScale.x == 0f ? 1f : root.localScale.x / v.BaseLocalScale.x;
        }

        readonly List<FaithfulLighting.DynamicLight> _lights = new List<FaithfulLighting.DynamicLight>();
        int _lastLights;
        Vector3 _eye;
        /// <summary>Moving lights drawn this frame (tests, tour log).</summary>
        public int DynamicLights { get; private set; }

        // ------------------------------------------------------------------------------------------ opacity

        static readonly Dictionary<Material, Material> _translucent = new Dictionary<Material, Material>();
        readonly Dictionary<Renderer, Material[]> _opaqueMats = new Dictionary<Renderer, Material[]>();
        MaterialPropertyBlock _block;

        /// <summary>Actors drawn see-through now (tests, tour log).</summary>
        public int TranslucentActors { get { int n = 0; foreach (var v in _visuals.Values) if (v.AppliedTransparency > 0f) n++; return n; } }
        /// <summary>The see-through visuals now: "name:transparency" (tour log).</summary>
        public string DescribeTranslucent()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var v in _visuals.Values)
                if (v.AppliedTransparency > 0f)
                {
                    var go = v.Go != null ? v.Go : v.LevelView != null ? v.LevelView.gameObject : null;
                    sb.Append(go != null ? go.name : "?").Append(':').Append(v.AppliedTransparency.ToString("0.00")).Append(' ');
                }
            return sb.ToString();
        }
        /// <summary>The transparency an actor's visual is drawn with (0 = opaque; tests).</summary>
        public float DrawnTransparency(int id) => _visuals.TryGetValue(id, out var v) ? v.AppliedTransparency : 0f;
        /// <summary>A player's drawn weapon (wand) object, null when none (tests).</summary>
        public GameObject WeaponOf(int id) => _visuals.TryGetValue(id, out var v) && v.Weapon != null ? v.Weapon.gameObject : null;
        public float DrawnWeaponTransparency(int id) => _visuals.TryGetValue(id, out var v) && v.Weapon != null ? v.WeaponTransparency : -1f;

        /// <summary>
        /// KW's Actor.Opacity (Hub4.InvisibleHarry's cloak, the ghosts, Peeves' fades): the visual's materials are swapped
        /// for translucent copies — PF_Translucent blending (ONE, INVSRCCOLOR), no depth writes — with the colour scaled by
        /// Opacity (ue1-lighting.md §7: "×Opacity for translucent meshes"). Matches the launcher captures of the cloak
        /// (c4_s1_cloak: a bluish see-through Harry whose trousers show through the robe). **uncertain** in detail
        /// (lighting scaled before vs after the texture).
        /// </summary>
        void ApplyTransparency(Visual v, float transparency)
        {
            v.AppliedTransparency = transparency;
            var root = v.Go != null ? v.Go : v.LevelView != null ? v.LevelView.gameObject : null;
            if (root == null) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (v.Weapon != null && r.transform.IsChildOf(v.Weapon)) continue;
                SetRendererOpacity(r, 1f - transparency);
            }
        }

        void SetRendererOpacity(Renderer r, float opacity)
        {
            if (r == null) return;
            if (_block == null) _block = new MaterialPropertyBlock();
            if (opacity >= 1f)
            {
                if (_opaqueMats.TryGetValue(r, out var orig)) { r.sharedMaterials = orig; _opaqueMats.Remove(r); }
                r.SetPropertyBlock(null);
                return;
            }
            if (!_opaqueMats.ContainsKey(r))
            {
                var mats = r.sharedMaterials;
                _opaqueMats[r] = mats;
                var tm = new Material[mats.Length];
                for (int i = 0; i < mats.Length; i++) tm[i] = TranslucentOf(mats[i]);
                r.sharedMaterials = tm;
            }
            r.GetPropertyBlock(_block);
            float o = Mathf.Clamp01(opacity);
            _block.SetColor("_Color", new Color(o, o, o, 1f));
            _block.SetFloat("_Opacity", o);   // UE2Surface (FB1126 T20): the alpha of AActor::SetOpacity's FinalBlend
            r.SetPropertyBlock(_block);
        }

        static Material TranslucentOf(Material m)
        {
            if (m == null) return null;
            if (_translucent.TryGetValue(m, out var t) && t != null) return t;
            t = new Material(m) { name = m.name + " (opacity)" };
            if (m.HasProperty("_Opacity"))
            {
                // FB1126 T20, UE2 (HP3): AActor::SetOpacity (Engine.dll !0x103e4a60) gives each skin a FinalBlend with
                // FrameBufferBlending 2 (FB_AlphaBlend: SRCALPHA, INVSRCALPHA) and ZWrite off over a ColorModifier whose
                // alpha is the opacity.
                t.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                t.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            }
            else
            {
                // PF_Translucent device state (D3DDrv SetBlending: ONE, INVSRCCOLOR), no depth writes: every triangle shows.
                t.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                t.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcColor);
            }
            t.SetFloat("_ZWrite", 0f);
            t.SetShaderPassEnabled("DepthOnly", false);
            t.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            t.SetOverrideTag("RenderType", "Transparent");
            t.SetShaderPassEnabled("ShadowCaster", false);
            _translucent[m] = t;
            return t;
        }

        // ------------------------------------------------------------------------------------------ UE2 bone attachments

        readonly List<SimActorState> _attached = new List<SimActorState>();
        readonly HashSet<int> _attachLogged = new HashSet<int>();
        readonly Dictionary<(int, string), Transform> _boneCache = new Dictionary<(int, string), Transform>();
        /// <summary>Attached actors placed at their base's bone this frame (tests, tour log).</summary>
        public int AttachedDrawn { get; private set; }

        /// <summary>
        /// HP3 (UE2) actors attached to a bone (Engine.Actor.AttachToBone — the heroes' wands: AttachmentWand at
        /// HPCharacter.HandBone): drawn at the base's posed bone, as UE2's per-frame attachment update does —
        /// Location = bone origin + RelativeLocation in the bone's axes (UU), Rotation = bone rotation ∘ RelativeRotation.
        /// UE2 bone frames map to Unity by the same axis permutation as the UE2 mesh (UnrealSpace.SkeletalToUnity, ue2).
        /// Run after the poses are applied. **uncertain**: the order of RelativeRotation against the bone rotation.
        /// </summary>
        void PlaceAttached()
        {
            int drawn = 0;
            foreach (var s in _attached)
            {
                if (!_visuals.TryGetValue(s.Id, out var v) || v.Go == null) continue;
                if (!_visuals.TryGetValue(s.AttachParentId, out var p) || p.Anim == null || p.Anim.Bones == null)
                {
                    if (_attachLogged.Add(-2000000 - s.Id)) Debug.LogWarning($"[Presenter] attached {s.ClassName} {s.Id}: parent {s.AttachParentId} has no posed mesh (kind {(p != null ? p.Kind.ToString() : "none")})");
                    continue;
                }
                var bone = BoneOf(s.AttachParentId, p, s.AttachBone);
                if (bone == null)
                {
                    if (_attachLogged.Add(-3000000 - s.Id)) Debug.LogWarning($"[Presenter] attached {s.ClassName} {s.Id}: bone {s.AttachBone} not found");
                    continue;
                }
                var rot = bone.rotation * UnrealSpace.ToUnity(s.RelPitch, s.RelYaw, s.RelRoll);
                var pos = bone.position + bone.rotation * (UnrealSpace.DirToUnity(s.RelX, s.RelY, s.RelZ) * UnrealSpace.UnitScale);
                v.Go.transform.SetPositionAndRotation(pos, rot);
                v.XfValid = false;   // PERF round 2: the root no longer holds the pose's placement
                drawn++;
                if (_attachLogged.Add(s.Id))
                {
                    var r = v.Go.GetComponentInChildren<Renderer>();
                    Debug.Log($"[Presenter] attached {s.ClassName} {s.Id} to {s.AttachParentId} bone {bone.name} at {pos} (bone {bone.position}), " +
                              $"active {v.Go.activeInHierarchy}, bounds {(r != null ? r.bounds.size.ToString("F3") : "no renderer")}");
                }
            }
            AttachedDrawn = drawn;
        }

        Transform BoneOf(int ownerId, Visual p, string bone)
        {
            if (_boneCache.TryGetValue((ownerId, bone), out var t) && t != null && System.Array.IndexOf(p.Anim.Bones, t) >= 0) return t;
            t = null;
            foreach (var b in p.Anim.Bones)
                if (b != null && string.Equals(b.name, bone, StringComparison.OrdinalIgnoreCase)) { t = b; break; }
            _boneCache[(ownerId, bone)] = t;
            return t;
        }

        // ------------------------------------------------------------------------------------------ held weapon

        /// <summary>
        /// The player's held weapon (HP1: Harry's wand, Pawn.Weapon.Mesh HPBase.WandMesh) drawn at the drawn mesh's weapon
        /// bone: socket = bone * WeaponAdjust (USkeletalMesh WeaponBoneIndex/WeaponAdjust, as HP.Sim Pawn.UpdateWeaponCoords
        /// composes them for WeaponLoc/WeaponRot: origin and axes in the bone's frame, raw Y mirrored); the wand's actor
        /// frame = (socket origin, X forward, Z up). Co-op Ron/Hermione use their own meshes' weapon bones. **uncertain**:
        /// the row/column reading of WeaponAdjust's axes (same as the simulation's) and the wand's DrawScale 1.
        /// </summary>
        static bool _weaponLogged;

        /// <summary>
        /// The held weapon at the drawn mesh's weapon bone (WeaponAdjust frame). Run again after animation channels pose
        /// the bones (L3: Harry's cast channel moves his arm, the wand follows the hand).
        /// </summary>
        void PlaceWeapon(Visual v)
        {
            if (v.Weapon == null || v.Anim == null || v.Anim.Asset == null || v.Anim.Asset.Data.Skeletal == null) return;
            var sk = v.Anim.Asset.Data.Skeletal;
            int wb = sk.WeaponBoneIndex;
            if (wb < 0 || v.Anim.Bones == null || wb >= v.Anim.Bones.Length) { v.Weapon.gameObject.SetActive(false); return; }
            v.Weapon.gameObject.SetActive(true);
            var bone = v.Anim.Bones[wb];
            var adj = sk.WeaponAdjust;
            var pos = bone.TransformPoint(UnrealSpace.SkeletalRawToUnity(adj.Origin));
            var x = bone.TransformDirection(UnrealSpace.SkeletalRawToUnity(adj.XAxis));
            var z = bone.TransformDirection(UnrealSpace.SkeletalRawToUnity(adj.ZAxis));
            if (x.sqrMagnitude < 1e-8f || z.sqrMagnitude < 1e-8f) return;
            v.Weapon.SetPositionAndRotation(pos, WeaponFrame(x, z));
        }

        void PresentWeapon(Visual v, in SimActorState s)
        {
            if (!string.Equals(v.WeaponPath, s.WeaponMesh, StringComparison.OrdinalIgnoreCase))
            {
                if (v.Weapon != null) Destroy(v.Weapon.gameObject);
                v.Weapon = null;
                v.WeaponAnim = null;
                v.WeaponPath = s.WeaponMesh;
                v.WeaponTransparency = 0f;
                if (!string.IsNullOrEmpty(s.WeaponMesh) && UseMeshes && Content != null && v.Anim != null && v.Anim.Asset != null && v.Anim.Asset.Data.Skeletal != null)
                {
                    var go = new GameObject($"Weapon ({s.WeaponMesh})");
                    go.transform.SetParent(v.Go.transform, false);
                    try
                    {
                        var asset = Content.Meshes.Get(s.WeaponMesh);
                        if (asset != null)
                        {
                            v.WeaponAnim = MeshFactory.Instantiate(asset, LevelBuilder.BuildMeshMaterials(Content, asset, null, null, 0), go.transform, 1f);
                            v.WeaponAnim.Playing = false;
                            v.Weapon = go.transform;
                        }
                    }
                    catch (Exception ex) { Debug.LogWarning($"[Presenter] weapon {s.WeaponMesh}: {ex.Message}"); }
                    if (v.Weapon == null) Destroy(go);
                }
                Debug.Log($"[Presenter] player {s.PlayerSlot + 1} weapon {s.WeaponMesh ?? "none"}: {(v.Weapon != null ? "drawn" : "not drawn")} " +
                          $"(anim {(v.Anim != null ? v.Anim.Asset?.Key : "none")}, skeletal {v.Anim?.Asset?.Data?.Skeletal != null})");
            }
            if (v.Weapon == null) return;
            PlaceWeapon(v);
            if (!v.Weapon.gameObject.activeSelf) return;
            var sk = v.Anim.Asset.Data.Skeletal;
            int wb = sk.WeaponBoneIndex;
            if (wb < 0 || v.Anim.Bones == null || wb >= v.Anim.Bones.Length) { v.Weapon.gameObject.SetActive(false); return; }
            v.Weapon.gameObject.SetActive(true);
            var bone = v.Anim.Bones[wb];
            var adj = sk.WeaponAdjust;
            var pos = bone.TransformPoint(UnrealSpace.SkeletalRawToUnity(adj.Origin));
            var x = bone.TransformDirection(UnrealSpace.SkeletalRawToUnity(adj.XAxis));
            var z = bone.TransformDirection(UnrealSpace.SkeletalRawToUnity(adj.ZAxis));
            if (x.sqrMagnitude < 1e-8f || z.sqrMagnitude < 1e-8f) return;
            v.Weapon.SetPositionAndRotation(pos, WeaponFrame(x, z));
            if (!_weaponLogged)
            {
                _weaponLogged = true;
                var r = v.Weapon.GetComponentInChildren<Renderer>();
                Debug.Log($"[Presenter] weapon {s.WeaponMesh} bone {wb} '{bone.name}' adj {adj.Origin.X:0.##},{adj.Origin.Y:0.##},{adj.Origin.Z:0.##} at {pos} (pawn {v.Go.transform.position}, hand {bone.position}), " +
                          $"bounds {(r != null ? r.bounds.ToString() : "-")}, scale {v.WeaponAnim.transform.lossyScale}");
            }
            if (s.WeaponTransparency != v.WeaponTransparency)
            {
                v.WeaponTransparency = s.WeaponTransparency;
                foreach (var r in v.Weapon.GetComponentsInChildren<Renderer>(true)) SetRendererOpacity(r, 1f - s.WeaponTransparency);
            }
        }

        /// <summary>
        /// Where the mesh origin is drawn (M4.1 F2, docs/specs/hp1-tut3-sim.md §4e): Location + PrePivot + (0, 0, offset).
        /// The offset is the simulation's bAlignBottom value for the actor's own mesh; a player drawn with another mesh
        /// (players 2/3: Harry pawns with Ron's/Hermione's meshes) gets the same rule computed from the drawn mesh:
        /// −boxMinZ − (CollisionHeight + 2.5), when the rule applies to the pawn at all (the sim's value is not 0).
        /// </summary>
        static float MeshOffsetZ(Visual v, in SimActorState s)
        {
            if (v.Hp2Swap)
            {
                // The offset the HP1 mesh would get (its own: the sim's; another one: the rule below), then HP1 bottom → HP2 bottom.
                float hp1 = float.IsNaN(v.Hp1BoxMinZ) || s.MeshOffsetZ == 0f ? s.MeshOffsetZ : -v.Hp1BoxMinZ - (s.CollisionHeight + 2.5f);
                return hp1 + v.SwapDeltaZ;
            }
            if (float.IsNaN(v.DrawnBoxMinZ) || s.MeshOffsetZ == 0f) return s.MeshOffsetZ;
            return -v.DrawnBoxMinZ - (s.CollisionHeight + 2.5f);
        }

        /// <remarks>
        /// Movers (brush actors) are drawn at Location only: a brush's PrePivot is its pivot inside the brush
        /// (world = Location + PostScale * R(Rotation) * MainScale * (v - PrePivot), Unreal.Formats BrushModel), already
        /// applied to the brush vertices by the level builder. Adding it again shifted every mover with a pivot off its
        /// place: the Lev_Tut3 lesson door and the red doors by the blocks were drawn beside their doorways ("open").
        /// </remarks>
        static Vector3 MeshOrigin(Visual v, in SimActorState s) => v.IsMover
            ? UnrealSpace.ToUnity(s.X, s.Y, s.Z)
            : UnrealSpace.ToUnity(s.X + s.PrePivotX, s.Y + s.PrePivotY, s.Z + s.PrePivotZ + MeshOffsetZ(v, s));

        /// <summary>The mesh offset a visual is drawn with now (tests, tour log); 0 without a visual.</summary>
        /// <summary>Tests: the mesh drawn for each player slot's visual (null: none yet or a capsule).</summary>
        /// <summary>Tests: the root transform of a player slot's visual (null: none).</summary>
        public Transform PlayerTransform(int slot)
        {
            foreach (var v in _visuals.Values) if (v.Kind == Kind.Player && v.PlayerSlot == slot && v.Go != null) return v.Go.transform;
            return null;
        }

        /// <summary>Tests (wand orientation check): 0 = the default frame; 1..3 the alternatives compared.</summary>
        public static int WeaponFrameVariant = 0;

        static Quaternion WeaponFrame(Vector3 x, Vector3 z)
        {
            switch (WeaponFrameVariant)
            {
                case 1: return Quaternion.LookRotation(x, z);
                case 2: return Quaternion.LookRotation(-x, z);  // the M4.2 frame: wand hanging down from the hand
                case 3: return Quaternion.LookRotation(x, -z);
                // Co-op U2 (owner 2026-11-12, "the wand is held downward"): the wand mesh's length lies along the frame's
                // −Z. Checked with M45PresentationPlayModeTests.Wand_FrameVariants (Lev3_Lumos, the raised "wave" pose):
                // only the −Z frames point the wand up and forward out of the raised hand, as the original's captures do
                // (c2_hf_gnomes f2770); the two −Z variants differ only by a twist about the wand's axis.
                default: return Quaternion.LookRotation(-x, -z);
            }
        }

        public string PlayerMeshOf(int slot)
        {
            foreach (var v in _visuals.Values) if (v.Kind == Kind.Player && v.PlayerSlot == slot && v.Go != null) return v.DrawnMesh;
            return null;
        }

        public float DrawnMeshOffsetZ(int id) => _visuals.TryGetValue(id, out var v) && Poses != null && Poses.TryGetPose(id, out var s) ? MeshOffsetZ(v, s) : 0f;

        // ------------------------------------------------------------------------------------------ animation

        /// <summary>
        /// Equivalent sequence names across the HP1 character meshes (presentation fallback only). Harry's sequences
        /// (HarryPotter.skharryAnims, 59) map to the nearest ones of Ron (skronAnims, 26: run, Breathe, look, jump1start,
        /// jump1, fall, land1, jump2, land2run, land2stand, Cast, …) and Hermione (skhermioneAnims, 25: run, Breathe,
        /// look, look2, talk, pointing …; no jump/fall — she runs through jumps).
        /// </summary>
        static readonly Dictionary<string, string[]> Fallbacks = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["breath"] = new[] { "Breathe", "idle", "stand" },
            ["adjustglasses"] = new[] { "look", "Breathe" },
            ["scratch"] = new[] { "look", "Breathe" },
            ["look"] = new[] { "look", "Breathe" },
            ["look2"] = new[] { "look2", "look", "Breathe" },
            ["look3"] = new[] { "look", "Breathe" },
            ["look4"] = new[] { "look", "Breathe" },
            ["lookwand"] = new[] { "look", "Breathe" },
            ["walkback"] = new[] { "run" },
            ["runback"] = new[] { "run" },
            ["straferight"] = new[] { "run" },
            ["strafeleft"] = new[] { "run" },
            ["jumpstart"] = new[] { "jump1start", "run" },
            ["jump"] = new[] { "jump1", "run" },
            ["jump2"] = new[] { "jump2", "jump1", "run" },
            ["fall"] = new[] { "fall", "run" },
            ["land1"] = new[] { "land1", "Breathe" },
            ["land2run"] = new[] { "land2run", "run" },
            ["land2stand"] = new[] { "land2stand", "Breathe" },
            ["climb32"] = new[] { "jump1", "Breathe" },
            ["climb64"] = new[] { "jump1", "Breathe" },
            ["climb96start"] = new[] { "jump1start", "Breathe" },
            ["climb96hold"] = new[] { "jump1", "Breathe" },
            ["climb96end"] = new[] { "land1", "Breathe" },
            ["Cast"] = new[] { "Cast", "alolessonend", "pointright", "Breathe" },
            // Owner 2026-11-12 (co-op): the ready-to-cast loop (baseHarry LoopAnim "wave" while the cast button is held) and
            // the spell anims showed nothing on Ron/Hermione: Ron holds his wand up in "levitate", Hermione in "alolesson".
            ["wave"] = new[] { "levitate", "alolesson", "Cast", "pointright" },
            ["throw"] = new[] { "Cast", "alolessonend", "pointright" },
            ["trans2throw"] = new[] { "levitate", "alolessonstart", "pointright" },
            ["knockback2"] = new[] { "panic", "scared", "Breathe" },
            ["faint"] = new[] { "ongroundpassout", "scared", "Breathe" },
            ["wizardcardcollect"] = new[] { "sighofrelief", "look2", "Breathe" },
            ["SneakF"] = new[] { "run" },
            ["Turn"] = new[] { "look", "Breathe" },
            ["Talk"] = new[] { "Talk", "Breathe" },
        };

        /// <summary>Not the original (HP2-models option): HP1 Harry's sequences → HP2 Harry's (<see cref="Hp2Characters.HarrySequences"/>).</summary>
        public static Dictionary<string, string[]> Hp2HarrySequences => Hp2Characters.HarrySequences;

        /// <summary>HP1 bone → HP2 bone (<see cref="Hp2Characters.BoneName"/>).</summary>
        public static string Hp2BoneName(string hp1Bone) => Hp2Characters.BoneName(hp1Bone);

        static int FindSequence(UnrealAnimator anim, string seq, out bool exact)
        {
            exact = false;
            if (string.IsNullOrEmpty(seq) || anim.Asset == null) return -1;
            int i = anim.AnimAsset.SequenceIndex(seq);
            if (i >= 0) { exact = true; return i; }
            if (Fallbacks.TryGetValue(seq, out var alts))
                foreach (var a in alts) if ((i = anim.AnimAsset.SequenceIndex(a)) >= 0) return i;
            return -1;
        }

        /// <summary>HP2-models option: draws the HP2 sequence resolved for an HP1 sequence (Hp2Characters.Resolve) at the
        /// sim's AnimFrame (or the table's held fraction; loops at their own length, <see cref="Hp2Characters.IsRateMatchedLoop"/>;
        /// talk loops by the talk rule, <see cref="DriveHp2Talk"/>); <paramref name="sim"/> false: loops it (velocity fallback).</summary>
        bool DriveHp2(Visual v, string hp1Seq, float frame, bool sim)
        {
            var anim = v.Anim;
            var alt = HarryAlt(v);
            var r = Hp2Characters.Resolve(v.Hp2Char, anim.Asset, alt, hp1Seq);
            if (!r.Valid) return false;
            if (!sim)
            {
                v.TalkActive = false;
                v.RateSeq = null;
                SetHp2Sequence(v, r, alt);
                anim.Time = 0f;
                anim.Loop = true;
                anim.Playing = true;
                anim.Apply();
                return true;
            }
            anim.Playing = false;
            if (Hp2Characters.IsTalkGesture(v.Hp2Char, hp1Seq, r))
            {
                v.RateSeq = null;
                DriveHp2Talk(v, r, alt);
                ApplyNowOrLater(v);
                return true;
            }
            v.TalkActive = false;
            bool changed = SetHp2Sequence(v, r, alt);
            float t;
            float f = Mathf.Clamp01(frame);
            float l1 = r.Hold < 0f && v.Hp1Asset != null && Hp2Characters.IsRateMatchedLoop(hp1Seq) ? SequenceLength(v.Hp1Asset, hp1Seq) : 0f;
            float l2 = anim.Length;
            if (r.Hold >= 0f) { t = Mathf.Clamp01(r.Hold); v.RateSeq = null; }
            else if (l1 > 0f && l2 > 0f)
            {
                // Not the original (HP2-models option): the sim's progress through HP1's loop, in seconds, drives HP2's
                // loop at HP2's own length (Hp2Characters.IsRateMatchedLoop; owner feedback 2026-11-14, double-speed run).
                if (changed || v.RateSeq == null) v.RateFrac = f;
                else if (string.Equals(v.RateSeq, hp1Seq, StringComparison.OrdinalIgnoreCase))
                {
                    float d = f - v.RateLast;
                    if (d < -0.5f) d += 1f;
                    if (d < 0f) d = 0f;
                    v.RateFrac = Mathf.Repeat(v.RateFrac + d * l1 / l2, 1f);
                }
                v.RateSeq = hp1Seq;
                v.RateLast = f;
                t = v.RateFrac;
            }
            else { t = f; v.RateSeq = null; }
            anim.Time = t * l2;
            ApplyNowOrLater(v);
            v.AnimSource = string.Equals(r.Name, hp1Seq, StringComparison.OrdinalIgnoreCase) ? "sim" : "sim→" + r.Name;
            return true;
        }

        /// <summary>HP2-models option: selects a resolved sequence on the animator (cross-faded 0.15 s when it changes).
        /// True when it changed.</summary>
        static bool SetHp2Sequence(Visual v, in Hp2Sequence r, Unreal.Formats.Meshes.PoseEvaluator alt)
        {
            var anim = v.Anim;
            bool changed;
            if (r.Alt)
            {
                changed = anim.AltSequence != r.Index || !ReferenceEquals(anim.AltEvaluator, alt);
                anim.AltEvaluator = alt;
                anim.AltSequence = r.Index;
            }
            else
            {
                changed = anim.AltSequence >= 0 || anim.Sequence != r.Index;
                anim.AltSequence = -1;
                if (anim.Sequence != r.Index) { anim.Sequence = r.Index; anim.Loop = true; }
            }
            if (changed) anim.CrossFade(0.15f);
            return changed;
        }

        /// <summary>A sequence's length in seconds (the skeletal move's TrackTime, else NumFrames / Rate); 0 when not found.</summary>
        static float SequenceLength(MeshAsset a, string name)
        {
            int k = a != null ? a.SequenceIndex(name) : -1;
            if (k < 0) return 0f;
            if (a.Data.IsSkeletal && a.Data.Animation != null && k < a.Data.Animation.Moves.Length) return a.Data.Animation.Moves[k].TrackTime;
            var q = a.Sequence(k);
            return q.Rate > 0 ? q.NumFrames / q.Rate : 0f;
        }

        /// <summary>Seconds between talk gestures after the first one (per actor, 4–8 s; ours).</summary>
        public static float TalkGestureGap(int id, int n) => 4f + Hash01(id, 7919 + n) * 4f;

        /// <summary>
        /// **Not the original (HP2-models option; owner feedback 2026-11-14: speakers looped full-body gestures the whole
        /// time they talked):** while the sim plays an HP1 talk sequence (<see cref="Hp2Characters.IsTalkGesture"/>) the HP2
        /// character plays the mapped gesture once (HP2's TALK cut command: one talk anim with the line, then the loop
        /// anim), then its idle; another gesture (also on the next line) only 4–8 s after the last one ended (**uncertain**: HP2 plays one gesture per line, HP1's
        /// lines carry no gesture choice; the gap is ours). The gesture plays at its own length on wall time; cross-faded.
        /// </summary>
        void DriveHp2Talk(Visual v, in Hp2Sequence gesture, Unreal.Formats.Meshes.PoseEvaluator alt)
        {
            var anim = v.Anim;
            float now = Time.time;
            // A new line (talk starts again) gestures only when the last gesture ended a gap ago (lines follow each other
            // closely in HP1's cut scenes; a gesture per line was still too busy).
            if (!v.TalkActive && v.TalkNext > now) v.TalkActive = true;
            else if (!v.TalkActive || now >= v.TalkNext)
            {
                v.TalkActive = true;
                v.TalkGestureAt = now;
                v.TalkGesture = gesture;
                SetHp2Sequence(v, gesture, alt);
                v.TalkGestureLen = Mathf.Max(0.1f, anim.Length);
                v.TalkNext = now + v.TalkGestureLen + TalkGestureGap(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(v), (int)now);
            }
            float since = now - v.TalkGestureAt;
            if (since < v.TalkGestureLen)
            {
                SetHp2Sequence(v, v.TalkGesture, alt);
                anim.Time = Mathf.Min(since, anim.Length);
                v.AnimSource = "talk-gesture→" + v.TalkGesture.Name;
            }
            else
            {
                var idle = Hp2Characters.IdleOf(anim.Asset);
                if (!idle.Valid) idle = v.TalkGesture;
                SetHp2Sequence(v, idle, alt);
                float len = anim.Length;
                anim.Time = len > 0f ? Mathf.Repeat(since - v.TalkGestureLen, len) : 0f;
                v.AnimSource = "talk-idle→" + idle.Name;
            }
        }

        void DriveAnimation(Visual v, in SimActorState s)
        {
            var anim = v.Anim;
            if (anim.Asset == null) return;
            // FB1119 L67: RootBone 'move' (climbs): the root bone stays at its reference position, as ApplyAnim draws it.
            anim.LockRoot = s.AnimMove;
            if (v.HoldEval != null) DriveHeldArm(v, s.Id, s.AnimSequence, s.AnimFrame);
            if (v.Hp2Char != null && s.AnimSequence != null && DriveHp2(v, s.AnimSequence, s.AnimFrame, true))
            {
                v.SimSequence = s.AnimSequence;
                v.SimPosed = true;
                return;
            }
            bool exact = false;
            int seq;
            if (v.Hp2Char != null) seq = -1;
            // PERF round 3: the last lookup is kept per visual (the same sequence string object on the same animation set:
            // the same answer); the case-insensitive name lookup cost ~1 % of a Grandstaircase_hub frame.
            else if (v.SeqValid && ReferenceEquals(v.SeqName, s.AnimSequence) && ReferenceEquals(v.SeqAnimAsset, anim.AnimAsset) && ReferenceEquals(v.SeqAsset, anim.Asset))
            { seq = v.SeqIndex; exact = v.SeqExact; }
            else
            {
                seq = FindSequence(anim, s.AnimSequence, out exact);
                v.SeqValid = true; v.SeqName = s.AnimSequence; v.SeqAnimAsset = anim.AnimAsset; v.SeqAsset = anim.Asset; v.SeqIndex = seq; v.SeqExact = exact;
            }
            if (seq >= 0)
            {
                // Sim-driven: AnimFrame is the position in the sequence (0..1, UE1 AActor::AnimFrame).
                anim.Playing = false;
                // FB1210 D2: an actor whose main-channel tweens are drawn (Ue2TweenSource) keeps its last pose and, when a
                // tween starts (a new sequence, or the same one restarted: the seconds left went up), blends from it over
                // the sim's tween time left (UE2 PlayAnim/LoopAnim TweenTime).
                if (_tweenOf.TryGetValue(s.Id, out var tween))
                {
                    anim.KeepPose = true;
                    bool started = tween.Seconds > 0f && (anim.Sequence != seq || tween.Seconds > v.TweenLeft + 1e-4f);
                    if (started && anim.Sequence >= 0) anim.CrossFade(tween.Seconds);
                    anim.CrossFadeWeight = tween.Seconds > 0f ? tween.Alpha : 1f;   // the sim's TweenAlpha (linear)
                    v.TweenLeft = tween.Seconds;
                }
                if (anim.Sequence != seq) { anim.Sequence = seq; anim.Loop = true; }
                float len = anim.Length;
                anim.Time = Mathf.Clamp01(s.AnimFrame) * len;
                ApplyNowOrLater(v);
                v.AnimSource = exact ? "sim" : $"sim→{anim.SequenceName}";
                v.SimSequence = s.AnimSequence;
                v.SimPosed = true;
                return;
            }
            // No AnimSequence after the simulation has posed the actor (an NPC pausing at a patrol point plays nothing,
            // in the original too): the mesh keeps the last pose it was drawn in, not the reference pose or an idle.
            if (s.AnimSequence == null && v.SimPosed)
            {
                anim.Playing = false;
                v.AnimSource = "held";
                v.SimSequence = null;
                return;
            }
            // Not the original: no usable sim animation (e.g. a stand-in Engine.PlayerPawn that never calls PlayAnim):
            // loop an animation chosen from the movement state so the pawn is not frozen in the reference pose.
            string want = s.Physics == 2 ? "fall" : (s.VelX * s.VelX + s.VelY * s.VelY > 100f ? "run" : "breath");
            v.AnimSource = "velocity";
            if (v.SimSequence == want && anim.Playing) return;
            v.SimSequence = want;
            if (v.Hp2Char != null) { DriveHp2(v, want, 0f, false); return; }
            int i = FindSequence(anim, want, out _);
            if (i >= 0) anim.Play(i, true);
        }

        // ------------------------------------------------------------------------------------------ level actors

        Dictionary<string, ActorView> LevelByName()
        {
            if (_byName != null) return _byName;
            _byName = new Dictionary<string, ActorView>(StringComparer.Ordinal); // ordinal: spawned "Harry0" must not bind to placed "harry0"
            if (_level != null)
                foreach (var a in _level.Actors)
                    if (a != null && !string.IsNullOrEmpty(a.ActorName) && !_byName.ContainsKey(a.ActorName)) _byName[a.ActorName] = a;
            return _byName;
        }

        /// <summary>
        /// Render.dll draws an actor only from the BSP leaf its Location falls in (its Region, UModel::PointRegion
        /// Engine.dll!0x12bf50): an actor placed inside solid space (no leaf, zone 0) is never drawn. Lev3_Troll's two
        /// DProps.Toilet ("Newbath" group) stand inside the bathroom's solid floor area: absent in every original capture
        /// (compare_c3_troll_chase_03), drawn in the open before this check. **Uncertain**: the original's exact rule
        /// (centre point vs bounding box); since K11 the whole collision cylinder must be in solid (MoveLevelActor). Movers
        /// (brushes) are not checked.
        /// </summary>
        bool InSolidSpace(float x, float y, float z)
        {
            var m = _level != null ? _level.Model : null;
            if (m == null || m.Nodes == null || m.Nodes.Length == 0 || m.Leaves == null || m.Leaves.Length == 0) return false;
            int iNode = 0, iParent = 0, front = 0, guard = 0;
            do
            {
                iParent = iNode;
                var p = m.Nodes[iNode].Plane;
                front = (x * p.X + y * p.Y + z * p.Z) - p.W >= 0f ? 1 : 0;
                iNode = front == 1 ? m.Nodes[iNode].iFront : m.Nodes[iNode].iBack;
            } while (iNode != -1 && ++guard < 100000);
            var n = m.Nodes[iParent];
            return (front == 1 ? n.iLeaf1 : n.iLeaf0) < 0;
        }

        void MoveLevelActor(Visual v, in SimActorState s)
        {
            if (v.LevelView == null) return;
            // K6: mesh lighting is set up at the actor's Location (FaithfulLighting.Relight), not at its mesh origin.
            if (!v.IsMover) { var lv = v.LevelView; lv.HasLightLocation = true; lv.LightX = s.X; lv.LightY = s.Y; lv.LightZ = s.Z; }
            // H2.15 (presentation audit, **uncertain**, labelled): HP2 is exempt from the solid-space rule below. Its maps
            // place many drawn meshes with their Location in solid space — wall candles (Ch1, Ch6), Hedwig on her perch
            // (Ch6), the Forest ferns (Adv8), the mushroom lights and Aragog in his lair (Adv9), the ghosts and Peeves
            // passing through walls (hubs, Ch2's rail boss), the Flying Ford's Boeing 747 outside the BSP — and the rule
            // hid them all. HP2's renderer puts every actor's sprite at the BSP root (URender::SetupDynamics → the
            // dynamic sprite constructor, Render.dll!0x30e40, node 0) and occludes it by screen spans, not by its leaf;
            // the depth buffer hides what really is inside a wall. The HP1 rule (K11) stays for HP1.
            bool hp2 = Content?.Game.Game == Unreal.Formats.Core.GameId.HP2;
            // A UE2 static mesh can extend into the room from a pivot buried in BSP. The visible triangles
            // of the Express Lumos wall are one example. Let the depth buffer occlude the geometry.
            bool ue2StaticMesh = Content?.Game.Game == Unreal.Formats.Core.GameId.HP3 && s.DrawType == 8;
            if (hp2 || ue2StaticMesh) v.InSolid = false;
            else if (!v.IsMover && (s.X != v.SolidX || s.Y != v.SolidY || s.Z != v.SolidZ || !v.SolidKnown))
            {
                v.SolidKnown = true; v.SolidX = s.X; v.SolidY = s.Y; v.SolidZ = s.Z;
                v.InSolid = InSolidSpace(s.X, s.Y, s.Z);
                // K11 (owner 2026-11-13): Lev_Tut1b's Flipendo-challenge cauldrons (bronzecauldron1/5/8) stand with their
                // centre just inside the floor (zone 0) but their top in the room; the original draws them. Hidden only
                // when the centre, the cylinder's top and bottom and its four sides are all in solid space (both Lev3_Troll
                // toilets are; **uncertain** rule, chosen to fit both observations).
                float r = s.CollisionRadius, hh = s.CollisionHeight;
                if (v.InSolid && (r > 0f || hh > 0f))
                    v.InSolid = InSolidSpace(s.X, s.Y, s.Z + hh) && InSolidSpace(s.X, s.Y, s.Z - hh) && InSolidSpace(s.X + r, s.Y, s.Z) &&
                                InSolidSpace(s.X - r, s.Y, s.Z) && InSolidSpace(s.X, s.Y + r, s.Z) && InSolidSpace(s.X, s.Y - r, s.Z);
            }
            // DT_None (0) is never drawn: HProps.BroomHoop sets it in play ("the particles are the hoop"; DT_Mesh only for the editor).
            bool hide = s.Hidden || v.InSolid || s.DrawType == 0;
            if (hide != v.LastHidden)
            {
                // bHidden changes at run time (cut-scene actors appearing, picked-up items vanishing).
                v.LastHidden = hide;
                v.LevelView.gameObject.SetActive(!hide);
            }
            float offZ = v.IsMover ? 0f : MeshOffsetZ(v, s);
            bool moved = s.X != v.X0 || s.Y != v.Y0 || s.Z != v.Z0 || s.Pitch != v.P0 || s.Yaw != v.Yw0 || s.Roll != v.R0
                         || (!v.IsMover && (offZ != 0f || s.PrePivotX != 0f || s.PrePivotY != 0f || s.PrePivotZ != 0f));
            if (!moved && !v.Moved && !v.NeedsPlacement) return;
            bool placement = v.NeedsPlacement;
            v.NeedsPlacement = false;
            v.Moved |= moved;
            v.LastOffZ = offZ;
            var t = v.LevelView.transform;
            // PERF round 2: a moved placed actor at the same placement as last frame is not re-set (it was, every frame,
            // once it had moved at all: Grandstaircase_hub's movers and props); the relight below still runs.
            bool same = !placement && v.AppValid && s.X == v.AppX && s.Y == v.AppY && s.Z == v.AppZ && s.Pitch == v.AppP && s.Yaw == v.AppYw && s.Roll == v.AppR
                        && offZ == v.AppOffZ && s.PrePivotX == v.AppPPX && s.PrePivotY == v.AppPPY && s.PrePivotZ == v.AppPPZ;
            if (!same)
            {
                v.AppValid = true;
                v.AppX = s.X; v.AppY = s.Y; v.AppZ = s.Z; v.AppP = s.Pitch; v.AppYw = s.Yaw; v.AppR = s.Roll;
                v.AppOffZ = offZ; v.AppPPX = s.PrePivotX; v.AppPPY = s.PrePivotY; v.AppPPZ = s.PrePivotZ;
                t.localPosition = MeshOrigin(v, s) + v.Offset;
                // Movers carry their rotation on the "Brush" child (LevelBuilder.BuildMover); other actors on the root.
                if (v.IsMover)
                {
                    if (!v.BrushXfKnown || v.BrushXf == null) { v.BrushXf = t.Find("Brush"); v.BrushXfKnown = true; }
                    if (v.BrushXf != null) v.BrushXf.localRotation = UnrealSpace.ToUnity(s.Pitch, s.Yaw, s.Roll);
                }
                else t.localRotation = UnrealSpace.ToUnity(s.Pitch, s.Yaw, s.Roll);
            }
            // K6: a placed mesh that moves (walking NPCs) is relit 5× a second at its Location like spawned meshes, not only
            // by the level's 2 s relight (KW relights every frame; **uncertain** cost compromise as LightSpawned).
            var lvw = v.LevelView;
            if (!v.IsMover && lvw.Animator != null && Time.unscaledTime >= v.NextLight && _level != null && LightingController.Active != null &&
                LightingController.Active.Mode == LightingMode.Faithful)
            {
                v.NextLight = Time.unscaledTime + 0.2f;
                if (v.LitRenderer == null) v.LitRenderer = lvw.Animator.GetComponent<Renderer>();
                var r = v.LitRenderer;
                // PERF round 2 (not the original; like the L1 pose rule): a mesh no camera drew last frame is not relit;
                // it is relit on the first frame it is drawn again (one frame of its last lighting at worst).
                if (r != null && !r.isVisible && r.enabled) { v.NextLight = 0f; }
                else if (r != null && r.enabled && lvw.Props != null)
                    FaithfulLighting.ShadeActor(_level, r, UnrealSpace.ToUnity(s.X, s.Y, s.Z), lvw.Props.Float("ScaleGlow", 1f), lvw.Props.Byte("AmbientGlow"),
                                                lvw.Props.Bool("bUnlit"), LightingController.Active.TimeSeconds, lvw.Props.Bool("bSpecialLit"),
                                                lvw.Props.Float("SpecularGlow", 1f), lvw.Props.Byte("SpecularWidth", 170));
            }
        }

        // ------------------------------------------------------------------------------------------ creation

        Visual Create(in SimActorState s)
        {
            if (s.PlayerSlot >= 0) return CreatePlayer(s);
            string hp2 = NpcHp2Path(s);
            if (hp2 != null)
            {
                var hv = CreateHp2Npc(s, hp2);
                if (hv != null) return hv;
                _hp2Failed.Add(hp2);
            }
            bool wasSwapped = _wasSwapped.Remove(s.Id);
            if (!string.IsNullOrEmpty(s.Name) && LevelByName().TryGetValue(s.Name, out var lv)
                && !((lv.Hidden || (lv.Animator == null && Content?.Game.Game == Unreal.Formats.Core.GameId.HP2))
                     && UseMeshes && Content != null && s.DrawType == 2 && !string.IsNullOrEmpty(s.Mesh)))
            {
                var t = lv.transform;
                // Visible as the simulation says (also brings back actors a restored snapshot revives).
                if (!lv.Hidden) lv.gameObject.SetActive(!s.Hidden && s.DrawType != 0);
                return new Visual
                {
                    Kind = Kind.Level, LevelView = lv,
                    // The level builder places an actor at its Location (+ PrePivot for meshes, which the simulation's
                    // state carries now): no extra offset. M4.1 F2: this used to be "placed position − the simulation's
                    // position at the first frame", which baked in however far a pawn had already dropped to the floor
                    // (or walked) by then — one cause of characters floating.
                    Offset = Vector3.zero,
                    X0 = s.X, Y0 = s.Y, Z0 = s.Z, P0 = s.Pitch, Yw0 = s.Yaw, R0 = s.Roll,
                    IsMover = t.Find("Brush") != null,
                    LastHidden = lv.Hidden || s.Hidden || s.DrawType == 0,
                    Anim = lv.Animator,
                    NeedsPlacement = true,
                    // Back from an HP2 visual (option switched off): the level view is moved to the actor at once.
                    Moved = wasSwapped,
                };
            }
            // Spawned actors, and placed mesh actors that were hidden when the level was built (the level build skips
            // them; the simulation may show them later): drawn when they are meshes (DT_Mesh = 2); other draw types
            // are not presented yet.
            if (UseMeshes && Content != null && s.DrawType == 2 && !string.IsNullOrEmpty(s.Mesh))
            {
                var v = new Visual { Kind = Kind.Spawned, Go = new GameObject($"Actor {s.Id} ({s.ClassName})") };
                v.Go.transform.SetParent(transform, false);
                v.BuiltScale = s.DrawScale > 0 ? s.DrawScale : 1f;
                if (!TryMesh(v, s.Mesh, s.DrawScale > 0 ? s.DrawScale : 1f, s.Style, s.Skins, s.Skin, s.Unlit))
                {
                    if (s.AttachParentId != 0 && _attachLogged.Add(-s.Id)) Debug.LogWarning($"[Presenter] attached {s.ClassName} {s.Id}: mesh {s.Mesh} not drawn");
                    Destroy(v.Go);
                    return new Visual { Kind = Kind.None };
                }
                return v;
            }
            // FB1126 T16/T25: spawned UE2 static meshes (DT_StaticMesh 8; HP3's chest beans, the wizard card) from the
            // actor's StaticMesh and Skins (placed ones are level visuals, bound by name above).
            if (UseMeshes && Content != null && s.DrawType == 8 && !string.IsNullOrEmpty(s.StaticMesh) && Content.Game.Game == Unreal.Formats.Core.GameId.HP3)
            {
                var v = new Visual { Kind = Kind.Spawned, Go = new GameObject($"Actor {s.Id} ({s.ClassName})") };
                v.Go.transform.SetParent(transform, false);
                GameObject q = null;
                try { q = Ue2LevelBuilder.BuildSpawnedStaticMesh(Content, v.Go.transform, s.StaticMesh, s.Skins, s.DrawScale > 0 ? s.DrawScale : 1f, Vector3.one); }
                catch (Exception ex) { Debug.LogWarning($"[Presenter] static mesh {s.StaticMesh}: {ex.Message}"); }
                if (q == null) { Destroy(v.Go); return new Visual { Kind = Kind.None }; }
                v.BuiltScale = s.DrawScale > 0 ? s.DrawScale : 1f;
                return v;
            }
            // Spawned sprites (DT_Sprite 1, DT_VerticalSprite 5, DT_SpriteAnimOnce 7) with their Texture and Style — the
            // spell lesson's SpellBlackboard (modulated) darkens the room as in the original.
            if (UseMeshes && Content != null && IsSprite(s) && !string.IsNullOrEmpty(s.Texture))
            {
                var v = new Visual { Kind = Kind.Spawned, Go = new GameObject($"Actor {s.Id} ({s.ClassName})") };
                v.Go.transform.SetParent(transform, false);
                GameObject q = null;
                try { q = LevelBuilder.BuildSpawnedSprite(Content, v.Go.transform, s.Texture, s.Style, s.DrawScale); }
                catch (Exception ex) { Debug.LogWarning($"[Presenter] sprite {s.Texture}: {ex.Message}"); }
                if (q == null) { Destroy(v.Go); return new Visual { Kind = Kind.None }; }
                v.SpriteTexture = s.Texture;
                return v;
            }
            return new Visual { Kind = Kind.None };
        }

        /// <summary>
        /// The mesh a player pawn is drawn with: slot 0 its own mesh (Harry, or a special pawn's mesh such as BroomHarry's
        /// HarryPotter.skremharryMesh — Harry on his broom); slots 1/2 Ron's/Hermione's (co-op) unless the pawn wears a
        /// special mesh of its own (then that one, as player 1).
        /// </summary>
        string PlayerMesh(in SimActorState s)
        {
            string hp1 = PlayerHp1Mesh(s);
            // Not the original (HP2-models option, HP1 only): the character's HP2 mesh (Harry, co-op Ron/Hermione, Harry on
            // his broom → HP2's Quidditch Harry with its broom); HP1-only meshes stay.
            if (hp1 != null && Hp2Models != null && ReferenceEquals(PlayerSlotMeshes, ActorPresenter.SlotMeshes))
            {
                var c = Hp2Characters.ForHp1Mesh(hp1);
                if (c != null && !_hp2Failed.Contains(Hp2Prefix + c.Mesh)) return Hp2Prefix + c.Mesh;
            }
            return hp1;
        }

        /// <summary>The HP1 mesh a player pawn is drawn with (see <see cref="PlayerMesh"/>).</summary>
        string PlayerHp1Mesh(in SimActorState s)
        {
            var SlotMeshes = PlayerSlotMeshes;
            if (s.PlayerSlot < 0 || s.PlayerSlot >= SlotMeshes.Length) return null;
            // HP3 (H3.3 part 6): the heroes are real pawns with their own meshes, and player 1 changes hero (the 0070 /
            // 0110 / 0140 swaps: Hermione, Ron, Harry) — the possessed pawn's own mesh, not a per-slot stand-in (Ron was
            // drawn with Harry's mesh while player 1 controlled him).
            if (ReferenceEquals(SlotMeshes, Hp3SlotMeshes) && !string.IsNullOrEmpty(s.Mesh)) return s.Mesh;
            bool special = !string.IsNullOrEmpty(s.Mesh) && !string.Equals(s.Mesh, SlotMeshes[0], StringComparison.OrdinalIgnoreCase)
                           && s.DrawType == 2 && s.Mesh.IndexOf("harry", StringComparison.OrdinalIgnoreCase) >= 0;
            return special ? s.Mesh : SlotMeshes[s.PlayerSlot];
        }

        // Not the original (HP2-models option).
        readonly HashSet<string> _hp2Failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<int> _wasSwapped = new HashSet<int>();

        /// <summary>HP2-models option: the HP2 mesh ("hp2:" path) an NPC is drawn with, or null (option off, HP1-only mesh,
        /// not a mesh actor, or the HP2 mesh failed to load).</summary>
        string NpcHp2Path(in SimActorState s)
        {
            if (Hp2Models == null || !UseMeshes || s.PlayerSlot >= 0 || s.DrawType != 2 || string.IsNullOrEmpty(s.Mesh)
                || !ReferenceEquals(PlayerSlotMeshes, ActorPresenter.SlotMeshes)) return null;
            var c = Hp2Characters.ForHp1Mesh(s.Mesh);
            if (c == null) return null;
            string p = Hp2Prefix + c.MeshFor(s.Id);
            return _hp2Failed.Contains(p) ? null : p;
        }

        /// <summary>A mesh's bottom in actor units: (BoundingBox.Min.Z − Origin.Z) · Scale.Z (NaN when unknown).</summary>
        static float BoxBottom(GameContentSource src, string mesh)
        {
            var lod = src?.Meshes.Get(mesh)?.Data?.Lod;
            return lod != null ? (lod.BoundingBox.Min.Z - lod.Origin.Z) * lod.Scale.Z : float.NaN;
        }

        /// <summary>A mesh's height in actor units at DrawScale 1: (BoundingBox.Max.Z − Min.Z) · Scale.Z (NaN when unknown).</summary>
        static float BoxHeight(GameContentSource src, string mesh)
        {
            var lod = src?.Meshes.Get(mesh)?.Data?.Lod;
            return lod != null ? (lod.BoundingBox.Max.Z - lod.BoundingBox.Min.Z) * lod.Scale.Z : float.NaN;
        }

        /// <summary>
        /// Not the original (HP2-models option): the DrawScale an HP2 mesh is drawn with in place of an HP1 mesh drawn at
        /// <paramref name="hp1Scale"/> — the same height (bounding boxes, reference pose). The shared characters are close
        /// (Harry 82.9/83.1, Ron 85.2/84.9, Filch 103.4/103.4, Fred 92.7/92.7) but not all (McGonagall 86/107, Hagrid
        /// 126/119): matching keeps HP1's cut-scene framing and the simulation's collision. Clamped to 0.5–2.
        /// </summary>
        static float Hp2Scale(GameContentSource hp1, string hp1Mesh, GameContentSource hp2, string hp2Mesh, float hp1Scale)
        {
            float h1 = BoxHeight(hp1, hp1Mesh), h2 = BoxHeight(hp2, hp2Mesh);
            if (float.IsNaN(h1) || float.IsNaN(h2) || h1 <= 1f || h2 <= 1f) return hp1Scale;
            return hp1Scale * Mathf.Clamp(h1 / h2, 0.5f, 2f);
        }

        /// <summary>Tests and the tour log: (HP1 bottom, HP2 bottom, applied delta) of a swapped player visual; null when none.</summary>
        public string DescribeHp2Swap(int slot)
        {
            foreach (var v in _visuals.Values)
                if (v.Kind == Kind.Player && v.PlayerSlot == slot && v.Hp2Swap)
                    return $"{v.DrawnMesh} delta {v.SwapDeltaZ:0.##}, anim {v.AnimSource}, sequence {v.Anim?.SequenceName}, channels {v.Anim?.ChannelCount}";
            return null;
        }

        /// <summary>
        /// HP2-models option: an NPC (placed or spawned actor) drawn with its HP2 character's mesh in place of the HP1 one —
        /// a visual of its own at the actor (the placed actor's level view is hidden meanwhile), the same height as the HP1
        /// mesh and its feet where the HP1 mesh's are.
        /// </summary>
        Visual CreateHp2Npc(in SimActorState s, string path)
        {
            var c = Hp2Characters.ForHp1Mesh(s.Mesh);
            if (c == null || Content == null) return null;
            ActorView lv = null;
            if (!string.IsNullOrEmpty(s.Name)) LevelByName().TryGetValue(s.Name, out lv);
            var v = new Visual { Kind = Kind.Spawned, Go = new GameObject($"Actor {s.Id} ({s.ClassName}, HP2 {c.Name})"), HiddenLevelView = lv };
            v.Go.transform.SetParent(transform, false);
            string mesh = path.Substring(Hp2Prefix.Length);
            float ds1 = s.DrawScale > 0 ? s.DrawScale : 1f;
            float ds2 = Hp2Scale(Content, c.ScaleRefHp1Mesh ?? s.Mesh, Hp2Models, mesh, ds1);
            // Generic students: HP2's house skins (Hp2Character.MultiSkinsFor; the HP2 student meshes have none of their own).
            if (!TryMesh(v, path, ds2, s.Style, c.MultiSkinsFor(s.ClassName, s.Id))) { Destroy(v.Go); return null; }
            v.Hp2Char = c;
            v.Anim.KeepPose = true;
            // The visual is built at the sim's DrawScale (in ds2): a later DrawScale change scales the root by the ratio only
            // (ApplyLiveDrawScale). Before (BuiltScale left at 1), an NPC placed with DrawScale 1.2 (every HP1 Hagrid) was
            // scaled by 1.2 a second time (2026-11-18).
            v.BuiltScale = ds1;
            try { v.Hp1Asset = Content.Meshes.Get(s.Mesh); } catch (Exception) { v.Hp1Asset = null; }
            float b1 = BoxBottom(Content, s.Mesh) * ds1, b2 = BoxBottom(Hp2Models, mesh) * ds2;
            v.SwapDeltaZ = float.IsNaN(b1) || float.IsNaN(b2) ? 0f : b1 - b2;
            if (lv != null) lv.gameObject.SetActive(false);
            _wasSwapped.Add(s.Id);
            if (c.Held != null) CreateHeld(v, c.Held, ds1, ds2);
            Debug.Log($"[Presenter] HP2 model for {s.Name ?? s.ClassName} ({s.Mesh}): {mesh} scale {ds2:0.###} (HP1 {ds1:0.##}), delta {v.SwapDeltaZ:0.##}" +
                      (c.Held != null ? $", holding {c.Held.Hp1Mesh}: {(v.HeldAnim != null ? "drawn" : "not drawn")}" : ""));
            return v;
        }

        // ------------------------------------------------------------------------------------------ HP2 held items (option)

        /// <summary>
        /// **Not the original (HP2-models option; owner's call 2026-11-18):** the held item of an HP2 character drawn in place of
        /// an HP1 mesh with the item modelled in (<see cref="Hp2HeldProp"/>: Hagrid with Norbert) — the item's own HP1 mesh at
        /// HP1's size (DrawScale <paramref name="ds1"/>; the HP2 visual is drawn at <paramref name="ds2"/>), playing its idle,
        /// and HP1's animation evaluated on the HP2 skeleton for the holding arm. Nothing when the item's mesh or HP1's
        /// animation is missing (the HP2 character is drawn without it).
        /// </summary>
        void CreateHeld(Visual v, Hp2HeldProp held, float ds1, float ds2)
        {
            try
            {
                var asset = Content.Meshes.Get(held.Hp1Mesh);
                var hp1Anim = v.Hp1Asset?.Data?.Animation;
                if (asset == null || !asset.Data.IsSkeletal || hp1Anim == null || v.Anim?.Asset?.Data?.Skeletal == null) return;
                var a = MeshFactory.Instantiate(asset, LevelBuilder.BuildMeshMaterials(Content, asset, null, null, 0), v.Go.transform, ds1, "Held " + held.Hp1Mesh);
                // K1 (FB1119): an item modelled into the replaced mesh - only its own texture slot's polygons are drawn.
                if (held.ShowTextureSlot >= 0 && a.SkinnedRenderer != null)
                {
                    var src = a.SkinnedRenderer.sharedMesh;
                    var only = UnityEngine.Object.Instantiate(src);
                    only.name = src.name + " (held slot " + held.ShowTextureSlot + ")";
                    var lod = asset.Data.Lod;
                    for (int sm = 0; sm < only.subMeshCount && sm < asset.SubmeshMaterial.Length; sm++)
                    {
                        int mi = asset.SubmeshMaterial[sm];
                        int slot = mi < lod.Materials.Length ? lod.Materials[mi].TextureIndex : -1;
                        if (slot != held.ShowTextureSlot) only.SetTriangles(Array.Empty<int>(), sm);
                    }
                    a.SkinnedRenderer.sharedMesh = only;
                }
                // The item's bones take HP1's held pose (the replaced mesh's item bones, "Bip02 X" → the item's "Bip01 X", other
                // unique names as they are): Norbert sits up in Hagrid's hand as in HP1 (his own idle is a crouch on all fours).
                var sk1 = v.Hp1Asset.Data.Skeletal;
                var own = asset.Data.Skeletal.RefSkeleton;
                var map = new int[own.Length];
                int mapped = 0;
                string rootPrefix = held.ItemRoot, hp1Prefix = held.Hp1ItemRoot;
                for (int b = 0; b < own.Length; b++)
                {
                    string n = own[b].Name;
                    map[b] = -1;
                    if (n.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) n = hp1Prefix + n.Substring(rootPrefix.Length);
                    else if (n.StartsWith("Dummy", StringComparison.OrdinalIgnoreCase) || n.IndexOf("lock", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    int found = -1, count = 0;
                    for (int j = 0; j < sk1.RefSkeleton.Length; j++)
                        if (string.Equals(sk1.RefSkeleton[j].Name, n, StringComparison.OrdinalIgnoreCase)) { if (found < 0) found = j; count++; }
                    if (count == 1) { map[b] = found; mapped++; }
                }
                if (mapped > 0) { v.HeldBoneMap = map; a.Playing = false; }
                else if (!a.Play(held.Idle, true)) a.Playing = false;
                v.HeldAnim = a;
                v.HeldFrame = a.transform.parent;
                v.HeldRenderer = a.SkinnedRenderer;
                v.HeldScaleRatio = ds2 > 0f ? ds1 / ds2 : 1f;
                // Biped names matched across rigs ("Bip02 X" of HP1's Hagrid-with-clippers <-> HP2's "bip01 X"; K1, FB1119).
                v.HoldEval = new Unreal.Formats.Meshes.PoseEvaluator(v.Anim.Asset.Data.Skeletal, hp1Anim, Hp2Characters.BoneName);
            }
            catch (Exception ex) { Debug.LogWarning($"[Presenter] held {held.Hp1Mesh}: {ex.Message}"); }
        }

        const int HoldKeyBase = -3000000;

        /// <summary>HP2-models option: the holding arm follows HP1's sequence <paramref name="hp1Seq"/> (or the item's hold
        /// sequence when HP1's mesh lacks it) at the sim's fraction, local rotations only (<see cref="Hp2HeldProp"/>).</summary>
        void DriveHeldArm(Visual v, int id, string hp1Seq, float frame)
        {
            var held = v.Hp2Char?.Held;
            if (held == null || v.HoldEval == null || v.Hp1Asset == null) return;
            int k = v.Hp1Asset.SequenceIndex(hp1Seq ?? "");
            if (k < 0) { k = v.Hp1Asset.SequenceIndex(held.Hp1Hold); frame = 0f; }
            if (k < 0 || k >= v.HoldEval.Animation.Moves.Length) return;
            v.HoldSeq = k;
            v.HoldFrame = Mathf.Clamp01(frame);
            if (held.ArmRoot != null) v.Anim.SetChannel(HoldKeyBase - id, held.ArmRoot, v.HoldEval, k, v.HoldFrame, rotationOnly: true);
        }

        static Unreal.Formats.Meshes.BoneTransform Hp1Relative(Unreal.Formats.Meshes.PoseEvaluator ev, int seq, float t, int bone, int ancestor)
        {
            var sk = ev.Mesh;
            var r = Unreal.Formats.Meshes.BoneTransform.Identity;
            for (int b = bone, guard = 0; b >= 0 && b != ancestor && guard < 256; guard++)
            {
                r = ev.SampleBoneLocal(seq, b, t) * r;
                int p = sk.RefSkeleton[b].ParentIndex;
                if (p == b) break;
                b = p;
            }
            return r;
        }

        /// <summary>
        /// HP2-models option: places a held item after the poses are applied — its root bone where HP1's mesh has it relative to
        /// the parent bone (HP1's sequence and fraction drawn now), moved with the hand (HP2's hand position on the parent bone
        /// plus HP1's item-to-hand offset at HP1's size), its own root bone kept on that frame while it plays its idle.
        /// </summary>
        void PlaceHeld(Visual v)
        {
            var held = v.Hp2Char?.Held;
            if (held == null || v.HeldFrame == null || v.HeldAnim == null || v.Anim?.Bones == null || v.Hp1Asset?.Data?.Evaluator == null) return;
            var ev1 = v.Hp1Asset.Data.Evaluator;
            var sk1 = v.Hp1Asset.Data.Skeletal;
            var sk2 = v.Anim.Asset.Data.Skeletal;
            int p1 = sk1.BoneIndex(held.Hp1Parent), h1 = sk1.BoneIndex(held.Hp1Hand), i1 = sk1.BoneIndex(held.Hp1ItemRoot);
            int p2 = sk2.BoneIndex(held.Hp2Parent), h2 = sk2.BoneIndex(held.Hp2Hand);
            int seq = v.HoldSeq >= 0 ? v.HoldSeq : v.Hp1Asset.SequenceIndex(held.Hp1Hold);
            if (p1 < 0 || h1 < 0 || i1 < 0 || p2 < 0 || h2 < 0 || p2 >= v.Anim.Bones.Length || seq < 0 || seq >= ev1.Animation.Moves.Length) return;
            float t = v.HoldFrame * ev1.Animation.Moves[seq].TrackTime;
            var item = Hp1Relative(ev1, seq, t, i1, p1);
            var hand1 = Hp1Relative(ev1, seq, t, h1, p1);
            var hand2 = Unreal.Formats.Meshes.SkeletalPose.BindLocal(sk2)[h2];
            var parent = v.Anim.Bones[p2];
            var local = UnrealSpace.SkeletalRawToUnity(hand2.Translation)
                        + (UnrealSpace.SkeletalRawToUnity(item.Translation) - UnrealSpace.SkeletalRawToUnity(hand1.Translation)) * v.HeldScaleRatio;
            var pos = parent.TransformPoint(local);
            var rot = parent.rotation * UnrealSpace.SkeletalRawToUnity(item.Rotation);
            // HP1's held pose on the item's bones (CreateHeld's map).
            if (v.HeldBoneMap != null)
                for (int b = 0; b < v.HeldBoneMap.Length && b < v.HeldAnim.Bones.Length; b++)
                {
                    int j = v.HeldBoneMap[b];
                    if (j < 0 || v.HeldAnim.Bones[b] == null) continue;
                    var l = ev1.SampleBoneLocal(seq, j, t);
                    v.HeldAnim.Bones[b].localPosition = UnrealSpace.SkeletalRawToUnity(l.Translation);
                    v.HeldAnim.Bones[b].localRotation = UnrealSpace.SkeletalRawToUnity(l.Rotation);
                }
            // The item's root bone (its Biped "Bip01") on that frame: the item's frame object is moved so that bone lands there.
            var frame = v.HeldFrame;
            Transform root = null;
            foreach (var b in v.HeldAnim.Bones) if (b != null && string.Equals(b.name, held.ItemRoot, StringComparison.OrdinalIgnoreCase)) { root = b; break; }
            if (root == null) return;
            var m = frame.worldToLocalMatrix * root.localToWorldMatrix;   // the root bone in the frame's unscaled space
            var q = m.rotation;
            Vector3 pb = m.GetColumn(3);
            var iq = Quaternion.Inverse(q);
            float sc = frame.localScale.x;
            var parentT = frame.parent;
            var wantRot = rot * iq;
            var wantPos = pos - wantRot * (pb * (sc * (parentT != null ? parentT.lossyScale.x : 1f)));
            frame.SetPositionAndRotation(wantPos, wantRot);
        }

        /// <summary>Tests and logs: a held item's visual root (null: none) and the HP2 character's bone it hangs from.</summary>
        public (Transform Item, Transform Hand) Hp2HeldOf(int id)
        {
            if (!_visuals.TryGetValue(id, out var v) || v.HeldAnim == null || v.Hp2Char?.Held == null || v.Anim?.Bones == null) return (null, null);
            Transform hand = null;
            foreach (var b in v.Anim.Bones) if (b != null && string.Equals(b.name, v.Hp2Char.Held.Hp2Hand, StringComparison.OrdinalIgnoreCase)) { hand = b; break; }
            Transform item = null;
            foreach (var b in v.HeldAnim.Bones) if (b != null && string.Equals(b.name, v.Hp2Char.Held.ItemRoot, StringComparison.OrdinalIgnoreCase)) { item = b; break; }
            return (item, hand);
        }

        Visual CreatePlayer(in SimActorState s)
        {
            var v = new Visual { Kind = Kind.Player, PlayerSlot = s.PlayerSlot, Go = new GameObject($"Player {s.PlayerSlot + 1} — actor {s.Id} ({s.ClassName})") };
            v.Go.transform.SetParent(transform, false);
            string mesh = PlayerMesh(s);
            string hp1 = PlayerHp1Mesh(s);
            bool hp2 = mesh != null && mesh.StartsWith(Hp2Prefix, StringComparison.Ordinal) && Hp2Models != null;
            float scale = hp2 ? Hp2Scale(Content, hp1, Hp2Models, mesh.Substring(Hp2Prefix.Length), 1f) : 1f;
            if (UseMeshes && Content != null && mesh != null && TryMesh(v, mesh, scale))
            {
                if (v.Hp2Swap)
                {
                    // HP1's and HP2's Harry share the collision cylinder (CollisionRadius 15, CollisionHeight 42, DrawScale 1;
                    // HarryPotter.harry / hgame.harry defaults) but not the mesh origin (HP1 Origin.Z 40, HP2 0): the HP2
                    // mesh's feet are placed where the HP1 mesh's would be (co-op Ron/Hermione: where their HP1 meshes' would).
                    v.Hp2Char = Hp2Characters.ForHp1Mesh(hp1);
                    v.Anim.KeepPose = true;
                    try { v.Hp1Asset = Content.Meshes.Get(s.Mesh); } catch (Exception) { v.Hp1Asset = null; }
                    float b1 = BoxBottom(Content, hp1), b2 = BoxBottom(Hp2Models, mesh.Substring(Hp2Prefix.Length)) * scale;
                    v.SwapDeltaZ = float.IsNaN(b1) || float.IsNaN(b2) ? 0f : b1 - b2;
                    if (!string.Equals(hp1, s.Mesh, StringComparison.OrdinalIgnoreCase)) v.Hp1BoxMinZ = b1;
                    Debug.Log($"[Presenter] HP2 model for player {s.PlayerSlot + 1}: {mesh} (HP1 {hp1} bottom {b1:0.##}, HP2 bottom {b2:0.##}, scale {scale:0.###})");
                    return v;
                }
                // Another mesh than the pawn's own: the floor alignment is computed from the mesh that is drawn.
                if (!string.Equals(mesh, s.Mesh, StringComparison.OrdinalIgnoreCase))
                {
                    var lod = Content.Meshes.Get(mesh)?.Data?.Lod;
                    if (lod != null) v.DrawnBoxMinZ = (lod.BoundingBox.Min.Z - lod.Origin.Z) * lod.Scale.Z;
                    // Not the original (HP2 co-op, owner feedback L55): HP2's Ron/Hermione meshes carry the generic
                    // student animations (another run, no jump/fall/land, no CastAim/cast channel anims): they are driven
                    // by the pawn's own mesh's animation set (Harry's), bones matched by name, so they move as Harry does.
                    if (ReferenceEquals(PlayerSlotMeshes, Hp2SlotMeshes) && s.PlayerSlot >= 1 && !string.IsNullOrEmpty(s.Mesh))
                    {
                        MeshAsset own = null;
                        try { own = Content.Meshes.Get(s.Mesh); } catch (Exception) { }
                        if (own != null && v.Anim.UseAnimationOf(own)) v.AnimFromPawnMesh = s.Mesh;
                    }
                }
                return v;
            }
            if (hp2 && mesh != null)
            {
                // The HP2 mesh could not be drawn: HP1's from now on.
                _hp2Failed.Add(mesh);
            }
            var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            var col = cap.GetComponent<Collider>();
            if (col != null) Destroy(col);
            cap.name = "Capsule";
            cap.transform.SetParent(v.Go.transform, false);
            float d = 2f * s.CollisionRadius * UnrealSpace.UnitScale;
            cap.transform.localScale = new Vector3(d, s.CollisionHeight * UnrealSpace.UnitScale, d);
            var r = cap.GetComponent<MeshRenderer>();
            if (_capsuleMat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                // M4.13: a player build may strip both shaders; the stand-in capsule then keeps Unity's default material
                // instead of throwing in every LateUpdate (seen with a player started without game data).
                if (shader != null) _capsuleMat = new Material(shader);
            }
            var block = new MaterialPropertyBlock();
            var c = s.PlayerSlot >= 0 && s.PlayerSlot < SlotColors.Length ? SlotColors[s.PlayerSlot] : Color.gray;
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            if (_capsuleMat != null) r.sharedMaterial = _capsuleMat;
            r.SetPropertyBlock(block);
            return v;
        }

        /// <param name="style">Actor.Style (ERenderStyle): a spawned STY_Translucent/STY_Modulated mesh (HPBase.spellDud's
        /// spellProj crystal) is drawn with that style's blending, like placed actors (LevelBuilder.StyleFlags).</param>
        /// <param name="multiSkins">MultiSkins of the actor (HP2 SnailTrail's Silverslime, L25; HP2 students' skins, L11),
        /// null = the mesh's skins.</param>
        /// <param name="skin">Actor.Skin (null = none).</param>
        /// <param name="unlit">bUnlit (as placed actors' StyleFlags).</param>
        /// <summary>
        /// H3.5, HP3 only: the simulation changed an actor's UE2 Skins (HGame.HPGenericStudent.CustomizeGenericStudent on its
        /// first tick) — the visual is rebuilt with them (the sim keeps the same array while the skins stay the same).
        /// HP1/HP2 visuals keep their behaviour.
        /// </summary>
        bool Ue2SkinsChanged(Visual v, in SimActorState s) =>
            Content != null && Content.Game.Game == Unreal.Formats.Core.GameId.HP3 && !ReferenceEquals(v.SkinsSeen, s.Skins);

        bool Hp2SkinChanged(Visual v, in SimActorState s) =>
            UseMeshes && v.Anim != null && Content != null && Content.Game.Game == Unreal.Formats.Core.GameId.HP2
            && !string.Equals(v.SkinSeen, s.Skin, StringComparison.OrdinalIgnoreCase);

        bool TryMesh(Visual v, string meshPath, float drawScale, byte style = 0, string[] multiSkins = null, string skin = null, bool unlit = false)
        {
            try
            {
                // HP2-models option: an "hp2:" path is read from the HP2 install.
                bool hp2 = meshPath.StartsWith(Hp2Prefix, StringComparison.Ordinal) && Hp2Models != null;
                var src = hp2 ? Hp2Models : Content;
                var asset = src.Meshes.Get(hp2 ? meshPath.Substring(Hp2Prefix.Length) : meshPath);
                if (asset == null) return false;
                uint flags = style > 1 || unlit ? LevelBuilder.StyleFlags(style, unlit) : 0;
                var mats = LevelBuilder.BuildMeshMaterials(src, asset, multiSkins, string.IsNullOrEmpty(skin) ? null : skin, flags);
                v.Anim = MeshFactory.Instantiate(asset, mats, v.Go.transform, drawScale);
                v.Anim.Playing = false;
                v.DrawnMesh = meshPath;
                v.Hp2Swap = hp2;
                // H3.CHK round 3: a movie skin (the transformation actors' Bink atlases) starts when this visual is first
                // drawn (UMovieTexture::ConstantTimeTick): its renderers are the movie's users from now on.
                MovieTextures.NoteUsers(v.Go);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Presenter] mesh {meshPath}: {ex.Message}");
                return false;
            }
        }

        readonly Dictionary<string, byte> _hp2AmbientGlow = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Spawned meshes and player pawns use the level's UE1 mesh lighting, updated five times a second.</summary>
        void LightSpawned(Visual v, in SimActorState s)
        {
            v.NextLight = Time.unscaledTime + 0.2f;
            if (_level == null || LightingController.Active == null) return;
            if (v.LitRenderer == null) v.LitRenderer = v.Anim.GetComponent<Renderer>() ?? (v.Go != null ? v.Go.GetComponentInChildren<SkinnedMeshRenderer>() : v.Anim.GetComponentInChildren<SkinnedMeshRenderer>());
            if (v.LitRenderer == null) return;
            // PERF round 2 (not the original; like the L1 pose rule): not relit while no camera draws it; relit on the
            // first frame it is drawn again. A held item (HeldRenderer) follows its holder's relight.
            if (!v.LitRenderer.isVisible && v.LitRenderer.enabled && v.HeldRenderer == null) { v.NextLight = 0f; return; }
            // H3.4: HP3 (UE2) levels light meshes with their static lights and zone ambient (Ue2MeshShading).
            if (_level.Ue2ActorLights != null)
            {
                if (LightingController.Active.Mode == LightingMode.Faithful) Ue2MeshShading.Shade(_level, v.LitRenderer, UnrealSpace.ToUnity(s.X, s.Y, s.Z));
                return;
            }
            // A placed actor drawn as a spawned visual (its level view could not show the sim's mesh: Lev5_fluffy's fluffy0)
            // keeps its placed ScaleGlow/AmbientGlow/bUnlit.
            float glow = 1f, specGlow = 1f; byte ambient = 0, specWidth = 170; bool unlit = false, special = false;
            bool hp2 = Content?.Game.Game == Unreal.Formats.Core.GameId.HP2;
            if (!string.IsNullOrEmpty(s.Name) && LevelByName().TryGetValue(s.Name, out var lv) && lv.Props != null
                && (!hp2 || lv.Animator != null))
            {
                glow = lv.Props.Float("ScaleGlow", 1f);
                ambient = lv.Props.Byte("AmbientGlow");
                unlit = lv.Props.Bool("bUnlit");
                special = lv.Props.Bool("bSpecialLit");
                specGlow = lv.Props.Float("SpecularGlow", 1f);
                specWidth = lv.Props.Byte("SpecularWidth", 170);
            }
            else if (hp2 && !string.IsNullOrEmpty(s.ClassName))
            {
                // Ejected beans have no placed properties. Use the glow set by their class.
                var name = s.ClassName;
                if (!_hp2AmbientGlow.TryGetValue(name, out ambient))
                    _hp2AmbientGlow[name] = ambient = Content.WithClasses(reg =>
                    {
                        var cls = reg.FindClass(name);
                        return cls == null ? (byte)0 : new ActorProps(null, cls, null, reg.GetDefaults(cls)).Byte("AmbientGlow");
                    });
            }
            FaithfulLighting.ShadeActor(_level, v.LitRenderer, UnrealSpace.ToUnity(s.X, s.Y, s.Z), glow, ambient, unlit, LightingController.Active.TimeSeconds,
                                        special, specGlow, specWidth);
            // HP2-models option: a held item (Hagrid's Norbert) is lit as its holder.
            if (v.HeldRenderer != null)
                FaithfulLighting.ShadeActor(_level, v.HeldRenderer, UnrealSpace.ToUnity(s.X, s.Y, s.Z), glow, ambient, unlit, LightingController.Active.TimeSeconds,
                                            special, specGlow, specWidth);
        }

        void Release(Visual v, bool stillExists)
        {
            // PERF round 3: a level visual's LitRenderer (cached since round 2) is the placed actor's own renderer, which
            // outlives the visual (hidden below) and is relit by the level's periodic relight with the same lit copy — it is
            // not forgotten. Round 2 forgot it: the copy was destroyed under the hidden renderer (sharedMesh == null), and the
            // spread relight threw at it every frame and never got past it (PERF.md round 3, lead fix fe29b379).
            if (v.LitRenderer != null && v.Kind != Kind.Level) { FaithfulLighting.ForgetRenderer(_level, v.LitRenderer); Ue2MeshShading.Forget(v.LitRenderer); }
            if (v.HeldRenderer != null) FaithfulLighting.ForgetRenderer(_level, v.HeldRenderer);
            if (v.Kind == Kind.Level)
            {
                // The level visual stays unless the simulation destroyed the placed actor (picked-up beans, used
                // triggers): then it disappears.
                // A possession change (stillExists) turns it into a player visual: the level visual hides as well.
                if (v.LevelView != null) v.LevelView.gameObject.SetActive(false);
                return;
            }
            if (v.Go != null) Destroy(v.Go);
        }

        public void ResetForRestore()
        {
            foreach (var visual in _visuals.Values)
                if (visual.Kind == Kind.Level)
                {
                    ApplyTransparency(visual, 0f);
                    Release(visual, stillExists: false);
                }
            Clear();
        }

        public void Clear()
        {
            foreach (var v in _visuals.Values) if (v.Kind != Kind.Level && v.Go != null) Destroy(v.Go);
            _visuals.Clear();
            _opaqueMats.Clear();
            _hp2AmbientGlow.Clear();
            _byName = null;
        }

        void OnDestroy()
        {
            Clear();
            if (_capsuleMat != null) Destroy(_capsuleMat);
        }
    }
}
