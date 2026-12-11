using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// **Not the original (modern option "Skip cut scenes", GameSession.Skip):** what the session's cut-scene skip needs
    /// from a game simulation — HP1 (HP.Game.HP1.CutSceneSkip) and HP3 (HP.Game.HP3.kwGame.Hp3CutSceneSkip, owner
    /// feedback N6). A press skips the current line of every playing scene, a long hold runs the sequence to its end
    /// (neutral input, the lines skipped on every tick) while <see cref="CutSceneSequenceRunning"/>.
    /// </summary>
    public interface ICutSceneSkip
    {
        /// <summary>Player <paramref name="slot"/> watches a cut scene (its skip keys count).</summary>
        bool WatchesCutScene(int slot);
        /// <summary>A cut scene holds player <paramref name="slot"/>.</summary>
        bool InCutScene(int slot);
        /// <summary>Ends the current line of every playing cut scene; returns how many scenes were touched.</summary>
        int SkipCutSceneLines();
        /// <summary>The sequence a long hold runs to its end is still running.</summary>
        bool CutSceneSequenceRunning { get; }
        /// <summary>Safety cap of one sequence run, in ticks.</summary>
        int SkipRunMaxTicks { get; }
        /// <summary>Starts the long hold: the scene's own fast finish where the game has one (HP3: ForceFinish); false = none (HP1).</summary>
        bool ForceFinishSequence();
    }

    /// <summary>
    /// The seam between Unity and an engine-free simulation (M2.md §2). Unity never reaches into the simulation's
    /// objects: it feeds input frames, steps, reads actor states for presentation and moves opaque snapshot bytes.
    /// HP.Sim implements this through a thin adapter once its API lands (docs/specs/sim-core.md).
    ///
    /// Rules:
    /// • One <see cref="Step"/> = one fixed tick of <see cref="SimClock.TickSeconds"/> (1/60 s). Game speed, frame
    ///   rate and pausing are the host's business (<c>SimRunner</c>); the simulation never sees wall-clock time.
    /// • Units are Unreal units and 16-bit rotators (65536 = 360°). Unity converts at the presentation edge only.
    /// • Deterministic: the same snapshot + the same input frames give the same bytes.
    /// • Player slots 0..MaxPlayers−1 are the co-op players (0 = Harry/player 1). Joining/leaving happens between
    ///   ticks through <see cref="AddPlayer"/>/<see cref="RemovePlayer"/>; a replay log records those calls with the
    ///   tick at which they happened.
    /// </summary>
    public interface ISimulation
    {
        /// <summary>Ticks simulated so far (the next <see cref="Step"/> computes tick number <c>Tick</c>).</summary>
        int Tick { get; }

        /// <summary>Player slots the simulation supports (3 for the HP1 co-op, owner decision).</summary>
        int MaxPlayers { get; }

        /// <summary>
        /// Advances exactly one tick. <paramref name="tick"/> must equal <see cref="Tick"/> (guards against double
        /// stepping). <paramref name="inputs"/> is indexed by player slot (Count == MaxPlayers); frames of empty slots
        /// are ignored.
        /// </summary>
        void Step(int tick, IReadOnlyList<PlayerInputFrame> inputs);

        /// <summary>Spawns the pawn of a player slot (at a player start). False if the slot is taken or invalid.</summary>
        bool AddPlayer(int slot);

        /// <summary>Removes a player's pawn (leave/disconnect).</summary>
        void RemovePlayer(int slot);

        bool HasPlayer(int slot);

        /// <summary>Appends the presentation state of every actor Unity draws (stable ids across ticks).</summary>
        void ReadActors(List<SimActorState> into);

        /// <summary>Events raised during the last <see cref="Step"/> (sounds, anim notifies, landed, …).</summary>
        IReadOnlyList<SimEvent> Events { get; }

        /// <summary>Full world state, versioned, deterministic layout (save/load, rewind, network baseline).</summary>
        byte[] Snapshot();

        /// <summary>Replaces the world state with a <see cref="Snapshot"/> (any tick).</summary>
        void Restore(byte[] snapshot);
    }

    /// <summary>Fixed tick of the simulation (M2.md: 60 Hz).</summary>
    public static class SimClock
    {
        public const int TicksPerSecond = 60;
        public const double TickSeconds = 1.0 / TicksPerSecond;
    }

    /// <summary>
    /// What the presentation needs of one actor at the end of a tick (interpolation-ready: positions/rotations are
    /// lerped between the previous and the current tick by <see cref="SimPose.Lerp"/>).
    /// </summary>
    public struct SimActorState
    {
        /// <summary>Stable actor id (never reused within a session).</summary>
        public int Id;
        /// <summary>Player slot controlling this actor, −1 for non-player actors.</summary>
        public int PlayerSlot;
        /// <summary>UnrealScript class name ("harry", "PlayerStart", …) — picks the mesh/visual.</summary>
        public string ClassName;
        /// <summary>Location in Unreal units (actor centre, as Actor.Location).</summary>
        public float X, Y, Z;
        /// <summary>Actor rotation (Actor.Rotation).</summary>
        public int Pitch, Yaw, Roll;
        /// <summary>Player view rotation (PlayerPawn.ViewRotation); equals Rotation for non-players.</summary>
        public int ViewPitch, ViewYaw;
        public float VelX, VelY, VelZ;
        public float CollisionRadius, CollisionHeight;
        /// <summary>Actor.Physics (EPhysics byte: 1 = PHYS_Walking, 2 = PHYS_Falling, …).</summary>
        public byte Physics;
        /// <summary>Actor.AnimSequence / AnimFrame (0..1 of the sequence) / AnimRate.</summary>
        public string AnimSequence;
        public float AnimFrame, AnimRate;
        /// <summary>
        /// Actor.bAnimMove (RootBone 'move': climbs, carry, broom…): the simulation moves the actor by the root bone's
        /// motion, so the root bone is drawn at its RefSkeleton position (USkeletalMesh::ApplyAnim !0x11b710 replaces the
        /// sampled root position with RefSkeleton[0].Position under actor flag 0x20). FB1119 L67: drawn with its animated
        /// position, Harry rose twice as far during a climb and snapped down when it ended.
        /// </summary>
        public bool AnimMove;
        public bool Hidden;
        /// <summary>Incremented when the actor jumps discontinuously (teleport, respawn): never interpolate across it.</summary>
        public byte TeleportCount;
        /// <summary>Object name of a placed actor ("harry0", "Mover3"; null for spawned/stub actors): binds it to the level's visual.</summary>
        public string Name;
        /// <summary>Actor.Mesh object path ("HarryPotter.skharryMesh") or null; Actor.DrawType (EDrawType byte); Actor.DrawScale.</summary>
        public string Mesh;
        /// <summary>FB1126 (HP3): the static mesh of a DT_StaticMesh actor (spawned ones are drawn from it).</summary>
        public string StaticMesh;
        public byte DrawType;
        public float DrawScale;
        /// <summary>
        /// Where the mesh is drawn (M4.1 F2): mesh origin = Location + PrePivot + (0, 0, MeshOffsetZ), in Unreal units,
        /// before the actor rotation. MeshOffsetZ is KW's bAlignBottom drop (USkeletalMesh::GetMeshCoords,
        /// Engine.dll!0x11aba0; HP.Sim Actor.MeshAlignOffsetZ): the mesh's bounding-box bottom sits 2.5 uu below the
        /// collision cylinder's bottom for colliding, non-PHYS_None actors; 0 otherwise. It is for the actor's own Mesh.
        /// </summary>
        public float MeshOffsetZ;
        public float PrePivotX, PrePivotY, PrePivotZ;
        /// <summary>Actor.Texture object path (sprites: DT_Sprite/DT_VerticalSprite/DT_SpriteAnimOnce) and Actor.Style (ERenderStyle byte).</summary>
        public string Texture;
        public byte Style;
        /// <summary>
        /// A spawned mesh actor's MultiSkins (8 slots, null entries = the mesh's own texture; the array null = none set),
        /// Actor.Skin and bUnlit, for its materials (UMesh slot rule, LevelBuilder.SlotTexture). Owner feedback L25
        /// (2026-11-14: HP2's hgame.SnailTrail draws skSheetTestMesh with the FireTexture Silverslime, translucent and
        /// unlit) and L11 (the students CreatureGenerator spawns in the Flourish &amp; Blotts sequence — GFemSly4 and
        /// friends set MultiSkins(0) and (1) in their defaults — were drawn untextured in slot 1). Local presentation
        /// only (not in the network codec). The array is shared and must not be modified.
        /// </summary>
        public string[] Skins;
        public string Skin;
        public bool Unlit;
        /// <summary>Player pawns: actor id of the camera actor whose Location/Rotation is this player's view (HP1: baseHarry.cam, a BaseCam); 0 = none.</summary>
        public int CameraId;
        /// <summary>
        /// This actor is a player's view camera (some player's <see cref="CameraId"/>). HP1's BaseCam moves with SetLocation
        /// every tick, so its TeleportCount increments every tick: cameras are interpolated regardless of TeleportCount
        /// and snap only on a genuine cut (<see cref="SimPose.CameraCutDistance"/>).
        /// </summary>
        public bool IsViewCamera;
        /// <summary>
        /// 1 − Actor.Opacity (KW's display opacity: 0 = opaque, the default of a zeroed state). M4.4: the invisibility
        /// cloak (Hub4.InvisibleHarry fades Opacity between InvisibleValue and 1), Peeves' fades.
        /// </summary>
        public float Transparency;
        /// <summary>
        /// Player pawns: the held weapon's mesh (Pawn.Weapon.Mesh, HP1's wand "HPBase.WandMesh"), drawn at the drawn mesh's
        /// weapon bone; null = none. <see cref="WeaponTransparency"/> = 1 − Weapon.Opacity (InvisibleHarry fades the wand too).
        /// </summary>
        public string WeaponMesh;
        public float WeaponTransparency;
        /// <summary>
        /// Moving light sources (Actor.LightType ≠ LT_None on an actor that is neither bStatic nor bNoDelete: the UE1
        /// "dynamic" class, ue1-lighting.md §4 — spell projectiles (HPBase.baseSpell), Filch's lantern): the light's
        /// LightType/LightEffect/LightBrightness/LightHue/LightSaturation/LightRadius. All 0 for other actors.
        /// </summary>
        public byte LightType, LightEffect, LightBrightness, LightHue, LightSaturation, LightRadius;
        /// <summary>
        /// KW animation channel actors (Engine.AnimChannel, made by Actor.CreateAnimChannel: Fluffy's heads, Harry carrying):
        /// the owner whose mesh the channel animates and the channel's root bone; 0/null otherwise. The channel's
        /// AnimSequence/AnimFrame replace the owner's pose from that bone down. Local only (not in the net codec).
        /// </summary>
        public int ChannelOwnerId;
        public string ChannelRootBone;
        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2.7): player pawns using the
        /// modern scheme — HP.Sim.ModernViewFlags (Active, Aiming, LockedOn, StandardCamera), the shoulder pivot's sideways
        /// distance and the free distance behind the pivot along the aim ray (UU). 0 for everything else.
        /// </summary>
        public byte ModernFlags;
        public float ModernShoulder, ModernCamClear;
        /// <summary>
        /// UE2 bone attachments (HP3, Engine.Actor.AttachToBone: the heroes' held wands, prop wands): the actor whose
        /// drawn mesh carries this one (Base), the bone, and Actor.RelativeLocation (UU, bone axes) / RelativeRotation.
        /// 0/null when not attached. Sent to online guests since actor-state v8 (FB1210 C7).
        /// </summary>
        public int AttachParentId;
        public string AttachBone;
        public float RelX, RelY, RelZ;
        public int RelPitch, RelYaw, RelRoll;
    }

    /// <summary>A presentation event raised during a tick (the simulation never waits on its playback).</summary>
    public struct SimEvent
    {
        public int Tick;
        public int ActorId;
        /// <summary>"PlaySound", "StopSound", "Message", "Custom", "PlayerJoined", … (HP.Sim SimEventKind names).</summary>
        public string Type;
        /// <summary>PlaySound: the Sound object path ("HPSounds.menu_sfx.save_game"); Custom: the command text.</summary>
        public string Data;
        /// <summary>PlaySound parameters as Actor.PlaySound received them (Engine.Actor.PlaySound: Volume, Pitch, Radius,
        /// Slot (ESoundSlot), bNoOverride). Radius 0 = the engine default (AActor::execPlaySound: 1600).</summary>
        public float Volume, Pitch, Radius;
        public int Slot;
        public bool NoOverride;
        /// <summary>Location of the source actor when the event was raised (UU).</summary>
        public float X, Y, Z;
        /// <summary>Sound duration in seconds when the simulation knows it (Sound.StoredDuration), else 0. PlayMusic: song length.</summary>
        public float Duration;
        /// <summary>PlaySound/StopSound: the sound id of AActor::execPlaySound (ActorId·16 + Slot·2 + bNoOverride), 0 = unset.</summary>
        public int SoundId;
        /// <summary>Player slot of the source actor (PlayerPawn.PlayerIndex), −1 for other actors (PlayMusic goes to every
        /// PlayerPawn, editor cameras included: only real players count).</summary>
        public int SourcePlayer;
        /// <summary>Raw HP.Sim event parameters (PlayMusic: A = SongSection, B = CdTrack, C = 1 when bDontLoop; MusicVolume: A = percent).</summary>
        public float A, B, C;
        /// <summary>H3.8, HP3 (UE2) sound events: HP.Sim SimEvent.Flags (4 = UE2, 1 = Attenuate, 2 = No3D).</summary>
        public int Flags;
        public override string ToString() => $"{Tick}: {Type} #{ActorId} {Data}";
    }

    /// <summary>Interpolation of actor states between two ticks (engine-free, used by SimRunner and the net client).</summary>
    public static class SimPose
    {
        /// <summary>Beyond this distance in one step the actor is snapped, not interpolated (UU).</summary>
        public const float SnapDistance = 512f;

        /// <summary>
        /// View cameras snap instead of blending when they move more than this in one tick (UU) — a cut (cut-scene camera,
        /// respawn). Decision (unity agent): BaseCam's normal follow motion is a few UU per tick (it chases Harry at
        /// ≤ ~10 UU/tick when he runs/falls), so 128 UU in 1/60 s is never ordinary tracking. TeleportCount is ignored
        /// for cameras because BaseCam.PositionCamera uses SetLocation every tick (docs/specs/hp1-harry-port.md §4).
        /// </summary>
        public const float CameraCutDistance = 128f;

        /// <summary>Shortest-path interpolation of a 16-bit rotator component.</summary>
        public static int LerpRot(int a, int b, float t)
        {
            int d = (short)(ushort)((b - a) & 0xFFFF); // wrapped difference in [−32768, 32767]
            return a + (int)Math.Round(d * t);
        }

        public static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>State at <paramref name="t"/> ∈ [0, 1] between <paramref name="a"/> (older) and <paramref name="b"/>.</summary>
        public static SimActorState Lerp(in SimActorState a, in SimActorState b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            if (a.TeleportCount != b.TeleportCount && !b.IsViewCamera) return b;
            float dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            float snap = b.IsViewCamera ? CameraCutDistance : SnapDistance;
            if (dx * dx + dy * dy + dz * dz > snap * snap) return b;
            var r = b;
            r.X = Lerp(a.X, b.X, t);
            r.Y = Lerp(a.Y, b.Y, t);
            r.Z = Lerp(a.Z, b.Z, t);
            r.Pitch = LerpRot(a.Pitch, b.Pitch, t);
            r.Yaw = LerpRot(a.Yaw, b.Yaw, t);
            r.Roll = LerpRot(a.Roll, b.Roll, t);
            r.ViewPitch = LerpRot(a.ViewPitch, b.ViewPitch, t);
            r.ViewYaw = LerpRot(a.ViewYaw, b.ViewYaw, t);
            r.VelX = Lerp(a.VelX, b.VelX, t);
            r.VelY = Lerp(a.VelY, b.VelY, t);
            r.VelZ = Lerp(a.VelZ, b.VelZ, t);
            if (a.AnimSequence == b.AnimSequence)
            {
                if (b.AnimFrame >= a.AnimFrame) r.AnimFrame = Lerp(a.AnimFrame, b.AnimFrame, t);
                else if (a.AnimRate > 0f && b.AnimRate > 0f && b.AnimFrame + 1f - a.AnimFrame < 0.5f)
                {
                    // A looping sequence wrapped between the ticks (AnimFrame 0.97 → 0.02): blend through 1.0.
                    float f = Lerp(a.AnimFrame, b.AnimFrame + 1f, t);
                    r.AnimFrame = f >= 1f ? f - 1f : f;
                }
            }
            return r;
        }
    }
}
