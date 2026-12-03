using System;
using System.Collections.Generic;

namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.Actor (HP1 work/hp1/src/Engine/Actor.uc, KW-modified) with the native AActor behaviour the simulation
    /// needs. Fields keep the UnrealScript names and order; editor/rendering-only fields that gameplay never reads are
    /// omitted (listed in docs/specs/sim-core.md §3). Members ported from native code cite Engine.dll addresses.
    /// </summary>
    public partial class Actor
    {
        // ------------------------------------------------------------------------------------------------
        // Engine bookkeeping (UObject / ULevel side, not UnrealScript variables)

        /// <summary>The world this actor lives in (ULevel, Actor.XLevel).</summary>
        [NonSnapshot] public World XLevel;
        /// <summary>UObject name (e.g. "harry0"); spawned actors get ClassName + counter.</summary>
        public Name ObjectName;
        /// <summary>Stable id for presentation/network (never reused in a session; saved in snapshots). Not the original.</summary>
        public int ActorId;
        /// <summary>Incremented on discontinuous moves (FarMoveActor / SetLocation): presentation must not interpolate across it.</summary>
        public byte TeleportCount;
        /// <summary>UnrealScript class of the actor in the original data (e.g. "harry" even when it runs as a fallback C# class).</summary>
        public Name ScriptClass;

        // ------------------------------------------------------------------------------------------------
        // Flags (Actor.uc order; the native bitfield at +0x28 follows this order, see ue1-physics.md §2)
        public bool bStatic;
        public bool bHidden;
        public bool bNoDelete;
        public bool bAnimFinished;
        public bool bAnimLoop;
        public bool bAnimMove;
        public bool bAnimNotify;
        public bool bAnimByOwner;
        public bool bAnimTransient;
        public bool bDeleteMe;
        public bool bTicked;
        public bool bDynamicLight;
        public bool bTimerLoop;
        public bool bCanTeleport;
        public bool bOwnerNoSee;
        public bool bOnlyOwnerSee;
        public bool bIsMover;
        public bool bAlwaysRelevant;
        public bool bAlwaysTick;
        public bool bHighDetail;
        public bool bStasis;
        public bool bForceStasis;
        public bool bIsPawn;
        public bool bNetTemporary;
        public bool bNetOptional;
        public bool bReplicateInstigator;
        public bool bTrailerSameRotation;
        public bool bTrailerPrePivot;
        public bool bClientAnim;
        public bool bSimFall;
        public bool bCanMoveInSpecialPause;
        public bool bInSpecialPause;

        public EPhysics Physics;
        public ENetRole Role = ENetRole.ROLE_Authority;
        public ENetRole RemoteRole = ENetRole.ROLE_DumbProxy;

        public Actor Owner;
        public Name InitialState;
        public Name Group;

        public float TimerRate;
        public float TimerCounter;
        public float LifeSpan;

        public Name AnimSequence;
        public float AnimFrame;
        public float AnimRate;
        public float TweenRate;
        public float TweenAlpha;
        public byte AnimBone;
        public float LODBias = 1f;

        public LevelInfo Level;
        public Name Tag;
        public Name Event;
        public Actor Target;
        public Pawn Instigator;
        public ObjRef AmbientSound;
        public Actor Inventory;
        public Actor Base;
        public PointRegion Region;
        public Name AttachTag;
        public ESpellType eVulnerableToSpell;
        public float SizeModifier = 1f;
        public Vector CentreOffset;
        /// <summary>Engine.Actor.Shadow (KW: "shadow decal", type Decal): the blob shadow a character spawns for itself
        /// (baseChar.PreBeginPlay, Harry.PostBeginPlay). Presentation may draw it; the simulation never reads it.</summary>
        public Actor Shadow;

        public byte StandingCount;
        public byte MiscNumber;
        public byte LatentByte;
        public int LatentInt;
        public float LatentFloat;
        public Actor LatentActor;
        public Actor[] Touching = new Actor[4];
        public Actor Deleted;

        public Vector Location;
        public Rotator Rotation;
        public Vector OldLocation;
        public Vector ColLocation;
        public Vector Velocity;
        public float IPSpeed;
        public Vector Acceleration;
        public float OddsOfAppearing = 1f;

        public bool bHiddenEd;
        public bool bDirectional;
        public bool bDifficulty0 = true, bDifficulty1 = true, bDifficulty2 = true, bDifficulty3 = true;
        public bool bSinglePlayer = true, bNet = true, bNetSpecial = true;
        public bool bScriptInitialized;
        public Actor HitActor;

        public EDrawType DrawType = EDrawType.DT_Sprite;
        public ERenderStyle Style = ERenderStyle.STY_Normal;
        public ObjRef Sprite, Texture, Skin, Mesh, Brush;
        public float DrawScale = 1f;
        public Vector PrePivot;
        public float ScaleGlow = 1f, SpecularGlow = 1f;
        public float VisibilityRadius, VisibilityHeight;
        public byte AmbientGlow, SpecularWidth = 170, Fatness = 128, Wideness = 128;
        public float SpriteProjForward = 32f;
        public float Opacity = 1f;
        public bool bUnlit, bNoSmooth, bMeshEnviroMap, bMeshCurvy, bShadowCast;
        public bool bHurtEntry, bGameRelevant, bCarriedItem, bForcePhysicsUpdate;
        public bool bIsSecretGoal, bIsKillGoal, bIsItemGoal, bCollideWhenPlacing, bTravel, bMovable = true;
        public ObjRef[] MultiSkins = new ObjRef[8];

        public byte SoundRadius = 32, SoundVolume = 128, SoundPitch = 64;
        public float TransientSoundVolume = 1f, TransientSoundRadius, TransientSoundPitch = 64f;

        // Collision
        public float CollisionRadius = 22f;
        public float CollisionWidth;
        public float CollisionHeight = 22f;
        public ECollideType CollideType;
        public bool bCollideActors;
        public bool bCollideWorld;
        public bool bBlockActors;
        public bool bBlockPlayers;
        public bool bProjTarget;
        public bool bAlignBottom = true;

        // Lighting (only what scripts toggle)
        public byte LightType, LightEffect, LightBrightness, LightHue, LightSaturation, LightRadius;

        // Physics
        public bool bBounce;
        public bool bFixedRotationDir;
        public bool bRotateToDesired;
        public bool bInterpolating;
        public bool bJustTeleported = true;
        public EDodgeDir DodgeDir;
        public float Mass = 100f;
        public float Buoyancy;
        public Rotator RotationRate;
        public Rotator DesiredRotation;
        public float PhysAlpha;
        public float PhysRate;
        public Actor PendingTouch;

        // Animation
        public float AnimLast;
        public float AnimMinRate;
        public float OldAnimRate;

        // ------------------------------------------------------------------------------------------------
        // State frame (FStateFrame of UObject; saved by Snapshot via SaveFrame/LoadFrame)

        /// <summary>Current state node (the class's no-state node when not in a state). Never null after construction.</summary>
        [NonSnapshot] public StateNode StateNode;
        /// <summary>Node whose state code runs (label owner), null when no code is active.</summary>
        [NonSnapshot] public StateNode CodeNode;
        /// <summary>Program counter of the state code (StateNode.Stop when none).</summary>
        [NonSnapshot] public int CodePC = StateNode.Stop;
        /// <summary>Pending latent action (UE1 FStateFrame.LatentAction, a GNatives index; <see cref="Latent"/>).</summary>
        [NonSnapshot] public int LatentAction;
        /// <summary>Probe names disabled with Disable() (UE1 ProbeMask bits).</summary>
        [NonSnapshot] public List<Name> DisabledProbes = new List<Name>();
        /// <summary>
        /// Incremented by every state/label change (RF_StateChanged); used by ProcessState. Public so ported code can
        /// tell whether a function it called changed this actor's state (UnrealScript abandons the rest of the state
        /// code then; compare the value before and after the call).
        /// </summary>
        [NonSnapshot] public int FrameVersion;
        [NonSnapshot] internal bool InEndState;

        public Actor()
        {
            StateNode = ClassStates.For(GetType()).NullNode;
        }

        public ClassStates States => ClassStates.For(GetType());

        /// <summary>UnrealScript class name (the C# type name).</summary>
        public string ClassName => ScriptClass.IsNone ? TypeNameOf(GetType()) : ScriptClass.Text;

        // PERF round 3: Type.Name builds a new string on every call under IL2CPP (the actor read asks it of every actor every
        // tick); the same text, cached per type.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, string> _typeNames = new System.Collections.Concurrent.ConcurrentDictionary<Type, string>();
        static string TypeNameOf(Type t) => _typeNames.TryGetValue(t, out var s) ? s : _typeNames.GetOrAdd(t, t.Name);

        /// <summary>UnrealScript IsA('Name'): the class or any superclass has this name.</summary>
        public bool IsA(Name className)
        {
            // An actor of a class without a C# type of its own (loaded as its nearest ported superclass, ScriptClass
            // keeps the real name — e.g. Engine.BlockPlayer as a Keypoint) is that class too (Lev3_Troll's BlockPlayer1:
            // BaseToiletObject.FlyingState.Touch ignores BlockPlayers, troll_bath_throws).
            if (!ScriptClass.IsNone && ScriptClass == className) return true;
            for (var t = GetType(); t != null && t != typeof(object); t = t.BaseType)
                if (new Name(t.Name) == className) return true;
            return false;
        }

        public override string ToString() => ObjectName.IsNone ? GetType().Name : ObjectName.Text;

        /// <summary>Random numbers of the world (appFrand / appRand order matters for parity).</summary>
        public float FRand() => XLevel.Random.FRand();
        public int Rand(int max) => XLevel.Random.RandMax(max);
        public float RandRange(float min, float max) => XLevel.Random.RandRange(min, max);

        /// <summary>
        /// Core.Object.RotRand(bRoll) (UObject::execRotRand, Core.dll!0x3cbe0): the first appRand → Yaw, the second →
        /// Pitch, the third → Roll only with bRoll; each (rand·2) mod 0xffff.
        /// </summary>
        public Rotator RotRand(bool bRoll = false)
        {
            int yaw = (XLevel.Random.Rand() << 1) % 0xffff;
            int pitch = (XLevel.Random.Rand() << 1) % 0xffff;
            int roll = bRoll ? (XLevel.Random.Rand() << 1) % 0xffff : 0;
            return new Rotator(pitch, yaw, roll);
        }
    }
}
