using System.Collections.Generic;

namespace HP.Sim
{
    /// <summary>One animation notify: frame time 0..1 and the UnrealScript function it calls.</summary>
    public struct AnimNotifyInfo
    {
        public float Time;
        public Name Function;
        /// <summary>H3.CHK (UE2): an AnimNotify object added by AActor::AddNotifyObj (FMeshAnimNotify.NotifyObject); when set
        /// the notify calls its Notify(owner) instead of a script function (USkeletalMeshInstance::UpdateAnimation).</summary>
        public IAnimNotifyObject Obj;
    }

    /// <summary>
    /// H3.CHK (UE2): an Engine.AnimNotify object (Actor.AnimNotifys: AnimNotify_Sound, kwGame.AnimNotify_KWSound …).
    /// AActor::SetAnimNotifys adds each to the sequence <see cref="NotifyAnimName"/> of the actor's animation (AActor::
    /// AddNotifyObj, HP3 Engine.dll!0x104dce40) at <see cref="NotifyFrame"/> / (NumFrames − 1) — or at
    /// <see cref="NotifyTime"/> when the frame is 0 or not inside the sequence; the mesh instance calls
    /// <see cref="Notify"/> with the mesh's actor when the animation passes it.
    /// </summary>
    [Ue2]
    public interface IAnimNotifyObject
    {
        Name NotifyAnimName { get; }
        float NotifyTime { get; }
        float NotifyFrame { get; }
        void Notify(Engine.Actor owner);
    }

    /// <summary>
    /// H3.CHK (UE2): the AnimNotify objects of an actor's Actor.AnimNotifys (its map properties, else its class defaults),
    /// read from the original packages by the level loader; <see cref="Find"/> gives back an object by the key a snapshot's
    /// notify log stores.
    /// </summary>
    [Ue2]
    public interface IUe2NotifyObjects
    {
        IReadOnlyList<(string Key, IAnimNotifyObject Obj)> For(Engine.Actor actor);
        IAnimNotifyObject Find(string key);
    }

    /// <summary>The parts of a mesh animation sequence the simulation reads (UE1 FMeshAnimSeq).</summary>
    public sealed class AnimSeqInfo
    {
        public Name Name;
        public Name Group;
        public int NumFrames;
        public float Rate;
        public AnimNotifyInfo[] Notifys;
    }

    /// <summary>
    /// Read-only animation sequence data per mesh. Sizes and rates the simulation reads must not depend on the content
    /// source or language (handover §4.4); the level loader fills it from the original packages.
    /// </summary>
    public interface IAnimData
    {
        bool TryGetSequence(ObjRef mesh, Name sequence, out AnimSeqInfo info);
    }

    /// <summary>Simple dictionary-backed <see cref="IAnimData"/>.</summary>
    public sealed class AnimTable : IAnimData
    {
        readonly Dictionary<ObjRef, Dictionary<Name, AnimSeqInfo>> _meshes = new Dictionary<ObjRef, Dictionary<Name, AnimSeqInfo>>();

        public void Add(ObjRef mesh, AnimSeqInfo seq)
        {
            if (!_meshes.TryGetValue(mesh, out var d)) _meshes[mesh] = d = new Dictionary<Name, AnimSeqInfo>();
            d[seq.Name] = seq;
        }

        public bool HasMesh(ObjRef mesh) => _meshes.ContainsKey(mesh);

        public bool TryGetSequence(ObjRef mesh, Name sequence, out AnimSeqInfo info)
        {
            info = null;
            return _meshes.TryGetValue(mesh, out var d) && d.TryGetValue(sequence, out info);
        }
    }

    /// <summary>
    /// Kinds of presentation events. PlaySound/StopSound: AActor::execPlaySound/StopSound (Asset = sound path).
    /// Message: ClientMessage text. PlayMusic: PlayerPawn.ClientSetMusic of the Source player (Asset = song path or null
    /// for silence; Slot = transition, A = SongSection, B = CdTrack, C = 1 when bDontLoop, Duration = song length).
    /// MusicVolume: ClientSetPercentMusicVolume (A = percent 0..255). Custom: game-specific (Asset = tag).
    /// </summary>
    public enum SimEventKind : byte
    {
        PlaySound, StopSound, Message, Custom, PlayMusic, MusicVolume,
        /// <summary>HP2 (v79) Actor.PlayMusic: Asset = Ogg song file name, A = FadeInTime, Id = handle.</summary>
        StreamMusic,
        /// <summary>HP2 (v79) Actor.StopMusic/StopAllMusic: Id = handle (0 = all), A = FadeOutTime.</summary>
        StopStreamMusic,
    }

    /// <summary>A presentation event produced during a tick (sounds, messages). Not part of snapshots (handover §4.1).</summary>
    public readonly struct SimEvent
    {
        public readonly SimEventKind Kind;
        public readonly Engine.Actor Source;
        public readonly string Asset;
        /// <summary>PlaySound: A = Volume, B = Pitch (1 = normal), C = Radius (0 → 1600 in the engine).</summary>
        public readonly float A, B, C;
        /// <summary>PlaySound/StopSound: ESoundSlot (<see cref="SoundSlot"/>); PlayMusic: EMusicTransition.</summary>
        public readonly int Slot;
        /// <summary>PlaySound/StopSound: sound id ActorId*16 + Slot*2 + bNoOverride (the UObject index of the original is
        /// replaced by the stable ActorId); see <see cref="SoundVoices"/>.</summary>
        public readonly int Id;
        /// <summary>PlaySound: GetSoundDuration of the sound (0 = unknown); PlayMusic: song length.</summary>
        public readonly float Duration;
        /// <summary>Source location when the event was emitted.</summary>
        public readonly Vector Location;
        /// <summary>PlaySound: bNoOverride.</summary>
        public readonly bool NoOverride;

        public SimEvent(SimEventKind kind, Engine.Actor source, string asset, float a = 0, float b = 0, float c = 0, int slot = 0)
        {
            Kind = kind; Source = source; Asset = asset; A = a; B = b; C = c; Slot = slot;
            Id = 0; Duration = 0f; Location = source != null ? source.Location : Vector.Zero; NoOverride = false;
            Flags = 0;
        }

        public SimEvent(SimEventKind kind, Engine.Actor source, string asset, float a, float b, float c, int slot, int id, float duration, bool noOverride, int flags = 0)
        {
            Kind = kind; Source = source; Asset = asset; A = a; B = b; C = c; Slot = slot;
            Id = id; Duration = duration; Location = source != null ? source.Location : Vector.Zero; NoOverride = noOverride;
            Flags = flags;
        }

        /// <summary>H3.8, UE2 (HP3) sound events: <see cref="FlagUe2"/> | <see cref="FlagAttenuate"/> | <see cref="FlagNo3D"/>
        /// (PlaySound's Attenuate and No3D arguments; a UE2 StopSound stops by actor and sound, not by slot).</summary>
        public readonly int Flags;
        public const int FlagAttenuate = 1, FlagNo3D = 2, FlagUe2 = 4;

        public override string ToString() => $"{Kind} {Source} {Asset}";
    }
}

namespace HP.Sim
{
    /// <summary>
    /// Root-bone positions of skeletal animations, for root motion (RootBone 'move', Actor.bAnimMove). Implemented by
    /// the level loader's animation data; optional (no root motion without it). Added by the gameplay port.
    /// </summary>
    public interface IRootMotionData
    {
        /// <summary>
        /// Position of the mesh's root bone (mesh bone 0) in RAW mesh space at <paramref name="animFrame"/> (0..1) of
        /// <paramref name="sequence"/>, sampled like USkeletalMesh::ApplyAnim (time = min(frame, 1) × TrackTime).
        /// </summary>
        bool TryGetRootPosition(ObjRef mesh, Name sequence, float animFrame, out Vector rootPos);
    }

    /// <summary>
    /// The root bone's whole travel in a sequence, per axis |last − first position key| in raw mesh space (the limit
    /// USkeletalMesh::ApplyAnim, Engine.dll!0x11b710, puts on handing back unconsumed root movement). Added by the port.
    /// </summary>
    public interface IRootMotionSpan
    {
        bool TryGetRootSpan(ObjRef mesh, Name sequence, out Vector travel);
    }

    /// <summary>
    /// Collision boxes of meshes (KW: a CT_Shape actor with a mesh collides as UBox with the mesh's box; UMesh /
    /// USkeletalMesh::GetCollisionBoundingBox(Owner, false), Engine.dll!0xb81b0 / !0x11b560). Implemented by the level
    /// loader's animation data; optional (without it such actors fall back to their cylinder).
    /// </summary>
    /// <summary>
    /// Skeletal pose queries (M4.1, KW Pawn.WeaponLoc/WeaponRot): the weapon attachment (#exec MESH WEAPONATTACH bone
    /// composed with WEAPONPOSITION, SkeletalMesh.WeaponBoneIndex/WeaponAdjust) for an animation state, in actor-local
    /// Unreal space ((p − Origin) × Scale × DrawScale, raw Y mirrored; no rotation, no location).
    /// </summary>
    public interface IWeaponBoneData
    {
        /// <summary>
        /// The weapon attachment for <paramref name="sequence"/> at <paramref name="animFrame"/>; with an overlay
        /// sequence (an aux anim channel), the bones from <paramref name="overlayRootBone"/> down take the overlay's pose.
        /// False when the mesh is not skeletal or has no weapon bone.
        /// </summary>
        bool TryGetWeaponLocal(ObjRef mesh, Name sequence, float animFrame, Name overlaySequence, float overlayFrame, Name overlayRootBone,
            float drawScale, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis);
    }

    /// <summary>
    /// Named bone positions (M4.5, KW native Actor.BonePos): the bone's mesh-space position for an animation state, in
    /// the same actor-local Unreal space as <see cref="IWeaponBoneData"/>. Optional; implemented by the level loader.
    /// </summary>
    public interface IBonePosData
    {
        /// <summary>False when the mesh is not skeletal or has no bone of that name.</summary>
        bool TryGetBoneLocal(ObjRef mesh, Name sequence, float animFrame, Name bone, float drawScale, out Vector origin);
    }

    /// <summary>
    /// H2.8 (KW-v79 bone trailer): bones by index, as USkeletalMesh::BoneIndex (Engine.dll!0x12c8f0) and
    /// USkeletalMesh::GetBoneCoords (!0x12dd40: ApplyAnim, the bone's places composed up the chain, then the mesh
    /// coords) — in the actor-local Unreal space of <see cref="IBonePosData"/> (raw Y mirrored, × Scale × DrawScale; no
    /// actor rotation or location), with the bone's axes (directions, Y mirrored). Optional; implemented by the loader.
    /// </summary>
    public interface IBoneCoordsData
    {
        /// <summary>The bone's index in the mesh's RefSkeleton, -1 when absent; false when the mesh is not skeletal.</summary>
        bool TryGetBoneIndex(ObjRef mesh, Name bone, out int index);

        /// <summary>The bone <paramref name="index"/> of the sequence's pose at AnimFrame; with an overlay sequence (an aux
        /// anim channel) the bones from <paramref name="overlayRootBone"/> down take the overlay's pose (as
        /// <see cref="IWeaponBoneData"/>). False without skeletal data.</summary>
        bool TryGetBoneCoordsLocal(ObjRef mesh, Name sequence, float animFrame, Name overlaySequence, float overlayFrame, Name overlayRootBone,
            int index, float drawScale, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis);
    }

    /// <summary>
    /// H3.3 part 5 (UE2 only): the root bone of a UE2 skeletal mesh in actor space (no actor rotation/location): the
    /// root track position p of the sequence at the fraction, then ((p − Origin) × Scale) rotated by RotOrigin, × DrawScale
    /// (the UE2 mesh-to-actor transform; UE2 mesh space is Unreal space, no KW-UE1 Y mirror). Used for GetBoneCoords(
    /// RootBone).Origin (kwGame.KWPawn MountFinish root-motion mounting). **uncertain**: tween blending not applied.
    /// </summary>
    public interface IUe2RootBoneData
    {
        bool TryGetUe2RootLocal(ObjRef mesh, Name sequence, float animFrame, float drawScale, out Vector origin);
    }

    /// <summary>H3.10 (UE2): a skeletal blend channel over the base pose — the bones from <see cref="Bone"/> down take the
    /// sequence's pose at <see cref="Frame"/> (0..1) slerped in by <see cref="Alpha"/>; stages apply in ascending order.</summary>
    public struct Ue2BlendStage
    {
        public Name Bone, Sequence;
        public float Frame, Alpha;
        public int Stage;
    }

    /// <summary>
    /// H3.10 (UE2 only): USkeletalMeshInstance::GetBoneCoords for a pose — the base sequence at the fraction with the
    /// blend stages applied (per bone: rotation slerped, translation lerped by the stage alpha, from the stage's bone down),
    /// composed to mesh space, then the UE2 mesh-to-actor transform ((p − Origin) × Scale rotated by RotOrigin, × DrawScale;
    /// no KW-UE1 Y mirror). Axes are the bone's unit axes turned by RotOrigin. No actor rotation or location.
    /// </summary>
    public interface IUe2BoneCoordsData
    {
        bool TryGetUe2BoneCoords(ObjRef mesh, Name sequence, float animFrame, System.Collections.Generic.IReadOnlyList<Ue2BlendStage> stages,
            Name bone, float drawScale, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis);
    }

    public interface IMeshCollisionData
    {
        /// <summary>
        /// The mesh's local collision box for an actor with <paramref name="drawScale"/>: (UPrimitive.BoundingBox −
        /// Origin) × DrawScale × Scale per axis (actor space: no rotation, no location).
        /// </summary>
        bool TryGetMeshCollisionBox(ObjRef mesh, float drawScale, out Vector min, out Vector max);

        /// <summary>
        /// The raw mesh data GetCollisionBoundingBox(Owner, true) works from (M4.1): UPrimitive.BoundingBox (raw mesh
        /// space), Origin, Scale, RotOrigin and whether the mesh is a USkeletalMesh (its GetMeshCoords mirrors Y).
        /// </summary>
        bool TryGetMeshBounds(ObjRef mesh, out MeshBoundsInfo bounds);
    }

    /// <summary>Raw mesh bounds and mesh placement (UPrimitive.BoundingBox +0x28, Scale +0x100, Origin +0x10c, RotOrigin +0x118).</summary>
    public struct MeshBoundsInfo
    {
        public Vector Min, Max, Origin, Scale;
        public Rotator RotOrigin;
        public bool Skeletal;
    }
}
