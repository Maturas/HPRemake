using System.Collections.Generic;
using System;

namespace HP.Sim.Engine
{
    // H3.1b: the KW-UE2 engine layer (HP3 Engine.u v129 + Engine.dll). Members and classes marked [Ue2] exist only for
    // HP3: HP1/HP2's scaffold never sees them and pre-UE2 maps never assign them (docs/specs/hp3-engine-diff.md §2).
    // Variable names, types and order follow work/hp3/src/Engine/*.uc; defaults cite work/hp3/defaults_engine.

    public partial class Actor
    {
        /// <summary>Engine.Actor.StaticMesh (UE2): the static mesh drawn and, for non-brush actors without a Mesh, the
        /// collision primitive (AActor::GetPrimitive, HP3 Engine.dll!0xe27c0; World.StaticMeshPrimitive).</summary>
        [Ue2] public ObjRef StaticMesh;
        /// <summary>Engine.Actor.DrawScale3D (UE2, default (1,1,1)): per-axis draw scale, part of LocalToWorld.</summary>
        [Ue2] public Vector DrawScale3D = new Vector(1f, 1f, 1f);
        /// <summary>Engine.Actor.bWorldGeometry (UE2): static level geometry (static meshes, terrain).</summary>
        [Ue2] public bool bWorldGeometry;
        /// <summary>Engine.Actor.bUseCylinderCollision (UE2): a static mesh actor collides as its cylinder.</summary>
        [Ue2] public bool bUseCylinderCollision;
        [Ue2] public bool bBlockZeroExtentTraces = true;
        [Ue2] public bool bBlockNonZeroExtentTraces = true;
        /// <summary>Engine.Actor.bIgnoreOutOfWorld (UE2): APawn::performPhysics does not kill it outside the BSP.</summary>
        [Ue2] public bool bIgnoreOutOfWorld;
        /// <summary>Engine.Actor.PhysicsVolume (UE2): the physics volume containing Location (AActor::SetZone).</summary>
        [Ue2] public PhysicsVolume PhysicsVolume;

        /// <summary>
        /// LocalToWorld of a UE2 actor (AActor::LocalToWorld: FScaleMatrix(DrawScale·DrawScale3D) × FRotationMatrix(Rotation)
        /// × FTranslationMatrix(Location), PrePivot subtracted first): the frame static-mesh collision runs in.
        /// </summary>
        [Ue2]
        public Ue2Transform LocalToWorldUe2() => new Ue2Transform(Location, Rotation, DrawScale3D * DrawScale, PrePivot);

        /// <summary>UE2 hook: the player's per-tick input update (APlayerController::Tick), run by TickActor instead of the
        /// Tick event when it returns true. Overridden by <see cref="PlayerController"/>.</summary>
        [Ue2] internal virtual bool Ue2PlayerUpdate(float DeltaSeconds) => false;

        // H3.2: Engine.Actor (UE2/KW) smooth rotation variables (Actor.uc after bRotateToDesired; offsets +0x2ec bit
        // 0x80000, +0x2f0 RotationalAcceleration, +0x2fc fRotationalTightness, +0x300 current*Velocity).
        /// <summary>Engine.Actor.bSmoothDesiredRot (KW): rotate to DesiredRotation with AActor::smoothTurn.</summary>
        [Ue2] public bool bSmoothDesiredRot;
        [Ue2] public Rotator RotationalAcceleration = new Rotator(200000, 200000, 200000);
        [Ue2] public float fRotationalTightness = 5f;
        [Ue2] public float currentYawVelocity, currentPitchVelocity, currentRollVelocity;

        // H3.2: Engine.Actor (KW-UE2) camera variables read by kwGame.BaseCam (Actor.uc: bBlocksCamera, the opacity
        // fade, SavedPrePivot). Movers, blocking volumes and static meshes block the camera by their class defaults.
        [Ue2] public bool bBlocksCamera;
        [Ue2] public bool bChangeOpacityForCamera;
        [Ue2] public float DesiredOpacityForCamera = 0.5f, SpeedOpacityForCamera = 1f, CurrentOpacityForCamera = 1f;
        /// <summary>Engine.Actor.SavedPrePivot (KW-UE2): the visual PrePivot offset the stair smoothing keeps
        /// (AKWPawnNative::StepUpDownStairs — not ported, stays zero); BaseCamTarget adds it.</summary>
        [Ue2] public Vector SavedPrePivot;
        /// <summary>Engine.Actor.Label (KW-UE2): the designer's name scripts find actors by (GetActorFromLabel,
        /// KWPawn.SwitchControlToPawn).</summary>
        [Ue2] public string Label = "";

        // H3.8: Engine.Actor (UE2) ambient sound variables the audio device reads. UE2's SoundRadius is a float (UE1's
        // is a byte, HP.Sim's SoundRadius): a UE2 map's "SoundRadius" is loaded into Ue2SoundRadius (LevelLoader alias).
        /// <summary>Engine.Actor.SoundRadius (UE2 float, default 64; Pawn 60): radius of the AmbientSound.</summary>
        [Ue2] public float Ue2SoundRadius = 64f;
        /// <summary>Engine.Actor.bFullVolume (UE2): the ambient volume ignores the AmbientVolume setting
        /// (AActor::GetAmbientVolume).</summary>
        [Ue2] public bool bFullVolume;
        /// <summary>Engine.Actor.SoundOcclusion (UE2 ESoundOcclusion: Default, None, BSP, StaticMeshes; ULevel::IsAudibleAt).
        /// The [KwV79] SoundOcclusion is HP2's; a UE2 map's value is loaded here (LevelLoader alias).</summary>
        [Ue2] public byte Ue2SoundOcclusion;
        /// <summary>Engine.Actor.MaterialType (KW EMaterialType): the surface kind of the actor when a trace finds no
        /// material (KWPawn.TraceMaterial).</summary>
        [Ue2] public byte MaterialType;

        /// <summary>
        /// H3.8: AActor::SetAnimNotifys (HP3 Engine.dll!0x1042edd0) — the actor's AnimNotify objects, then the
        /// AddAnimNotifys event; ULevel::SpawnActor calls it after PostBeginPlay (before SetInitialState), UGameEngine::
        /// LoadMap for every actor at the end of the load. HP3 classes override it (HPPawn: AddAnimNotifys).
        /// </summary>
        [Ue2] public virtual void Ue2SetAnimNotifys() => Ue2AddAnimNotifyObjects();

        /// <summary>
        /// H3.CHK: the first half of AActor::SetAnimNotifys — AddNotifyObj for each object of Actor.AnimNotifys (the
        /// actor's map properties, else its class defaults: <see cref="World.Ue2NotifyObjects"/>). Overrides that add the
        /// AddAnimNotifys event call this first, as the native does.
        /// </summary>
        [Ue2]
        protected void Ue2AddAnimNotifyObjects()
        {
            var objs = XLevel?.Ue2NotifyObjects?.For(this);
            if (objs == null) return;
            foreach (var (key, obj) in objs) XLevel.Ue2AddNotifyObj(this, key, obj);
        }

        /// <summary>H3.11 (hp3next): after a snapshot restore re-created this actor and relinked the map's subobjects
        /// (World.RelinkUe2Content): runtime references into those subobjects are rebuilt here (UE2 worlds only).</summary>
        [Ue2] public virtual void Ue2SnapshotRestored() { }

        // H3.11 round 4 (hp3next): skeletal bone controllers of UE2 Actor.SetBoneRotation (native; USkeletalMeshInstance
        // keeps a turn per bone that the renderer applies over the animated pose). Two slots (the HP3 scripts turn at most
        // two bones: KW HeadLookManager's neck and head) — plain fields so they are snapshot state; the presentation
        // reads them. **Uncertain (labelled):** the UE2 apply order of Space 0 was not traced in HP3's Engine.dll.
        [Ue2] public Name BoneTurnBone0, BoneTurnBone1;
        [Ue2] public Rotator BoneTurn0, BoneTurn1;
        [Ue2] public float BoneTurnAlpha0, BoneTurnAlpha1;
        [Ue2] public byte BoneTurnSpace0, BoneTurnSpace1;

        /// <summary>Actor.SetBoneRotation(BoneName, optional BoneTurn, optional Space, optional Alpha) (UE2 native): the
        /// bone's controller (an existing slot of that bone, else a free one, else slot 1).</summary>
        [Ue2] public void SetBoneRotation(Name BoneName, Rotator BoneTurn = default, int Space = 0, float Alpha = 0f)
        {
            if (BoneName.IsNone) return;
            int slot = BoneTurnBone0 == BoneName ? 0 : BoneTurnBone1 == BoneName ? 1 : BoneTurnBone0.IsNone ? 0 : 1;
            if (slot == 0) { BoneTurnBone0 = BoneName; BoneTurn0 = BoneTurn; BoneTurnSpace0 = (byte)Space; BoneTurnAlpha0 = Alpha; }
            else { BoneTurnBone1 = BoneName; BoneTurn1 = BoneTurn; BoneTurnSpace1 = (byte)Space; BoneTurnAlpha1 = Alpha; }
        }



        /// <summary>
        /// AActor::GetRenderBoundingSphere (native): the render bounds of the actor. **Not the original**: meshes are
        /// not read by HP.Sim, so the sphere around the collision cylinder (centre Location, W = √(r² + h²)) stands in.
        /// </summary>
        [Ue2]
        public Plane GetRenderBoundingSphere() =>
            new Plane(Location.X, Location.Y, Location.Z, (float)Math.Sqrt(CollisionRadius * CollisionRadius + CollisionHeight * CollisionHeight));

        /// <summary>
        /// AActor::smoothTurn (HP3 Engine.dll!0x1047fa40): the signed 16-bit difference to the desired angle; the turn
        /// velocity accelerates by |RotationalAcceleration|·dt toward it, is clamped to ±|RotationRate| and, near the
        /// target, to difference·fRotationalTightness; then fixedTurn by that velocity·dt. **uncertain**: the ftol
        /// argument (FUN_105f8858) is hidden by the decompiler — taken as velocity·dt, truncated.
        /// </summary>
        [Ue2]
        public int smoothTurn(int current, int desired, int rate, float deltaTime, int accel, ref float velocity)
        {
            int diff = (desired - current) & 0xffff;
            if ((diff & 0x8000) != 0) diff |= unchecked((int)0xffff8000);
            if (diff == 0) return current;
            float a = Math.Abs(accel) * deltaTime;
            velocity = diff < 0 ? velocity - a : a + velocity;
            int r = Math.Abs(rate);
            float lo = -r, hi = r, v = velocity;
            v = v < lo ? lo : (v < hi ? v : hi);
            velocity = v;
            float limit = diff * fRotationalTightness;
            if (diff < 1) { if (!(limit <= v)) v = limit; }
            else if (!(limit >= v)) v = limit;
            velocity = v;
            return fixedTurn(current, desired, UMath.Ftol(v * deltaTime)) & 0xffff;
        }
    }

    public partial class LevelInfo
    {
        /// <summary>H3.11 (hp3next): every script AddNotify that changed an animation (World.Ue2AddNotify), in order —
        /// the notifies live in the animation data (content), so a snapshot carries this log and a restore replays it.</summary>
        [Ue2] public List<string> Ue2NotifyLog = new List<string>();

        /// <summary>Engine.LevelInfo.PlayerHeroActor (KW-UE2): the pawn the player leads with (bIsMainPlayer at level
        /// start; KWPawn.SwitchControlToPawn moves it). H3.2.</summary>
        [Ue2] public Pawn PlayerHeroActor;

        /// <summary>
        /// Engine.LevelInfo.PreBeginPlay (HP3, LevelInfo.uc:313), the UE2 part: PlayerHeroActor = the first pawn with
        /// bIsMainPlayer; InventoryCarrierPawn (H3.3 part 5). Not ported: ObjectPool.
        /// </summary>
        [Ue2]
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (XLevel == null || !XLevel.IsUE2) return;
            // H3.3 part 5: InventoryCarrierPawn = the first pawn of InventoryCarrierClass (config; HP3 System\Default.ini
            // [Engine.LevelInfo] InventoryCarrierClass=HGame.Harry).
            foreach (var a in XLevel.Actors)
                if (a is Pawn p && !p.bDeleteMe && string.Equals(p.ClassName, InventoryCarrierClassName, StringComparison.OrdinalIgnoreCase)) { InventoryCarrierPawn = p; break; }
            foreach (var a in XLevel.Actors)
                if (a is Pawn p && !p.bDeleteMe && p.bIsMainPlayer) { PlayerHeroActor = p; break; }
        }

        /// <summary>Engine.LevelInfo.ID (KW-UE2, placed): the level's short id ("CR" = HP3_Ch1CarpeRetractum), the key of
        /// the challenge shields and persistent data.</summary>
        [Ue2] public string ID = "";

        /// <summary>Engine.LevelInfo.DefaultGameState (KW-UE2, placed): KWGame.InitGame's state when the URL has none.</summary>
        [Ue2] public string DefaultGameState = "";

        /// <summary>
        /// kwGame.KWGame.CurrentGameState (H3.5). **Not the original (labelled):** the port has no GameInfo actor, so the
        /// game's state string lives on the LevelInfo (set by <see cref="World.InitUe2GameState"/> before BeginPlay,
        /// changed by KWGame.SetGameState).
        /// </summary>
        [Ue2] public string CurrentGameState = "";

        /// <summary>
        /// kwGame.KWGame.SetGameState: the state is taken when it is in WorldInfo.GameStateMasterList (case-insensitive),
        /// otherwise ignored (logged by the original). **Not the original (labelled):** the master list is native WorldInfo
        /// data that was not located; the maps' game-state groups are GState000 … GState100, so a "GState" + 3 digits token
        /// counts as listed.
        /// </summary>
        [Ue2]
        public bool SetGameState(string NewGameState)
        {
            if (!IsGameStateToken(NewGameState)) return false;
            CurrentGameState = NewGameState;
            return true;
        }

        /// <summary>The GState token rule standing in for WorldInfo.GameStateMasterList (see <see cref="SetGameState"/>).</summary>
        public static bool IsGameStateToken(string s) =>
            s != null && s.Length == 9 && s.StartsWith(GameStateGroupPrefix, StringComparison.OrdinalIgnoreCase)
            && char.IsDigit(s[6]) && char.IsDigit(s[7]) && char.IsDigit(s[8]);

        /// <summary>WorldInfo.GameStateGroupPrefix (native, not located): "GState", the prefix of every game-state group in
        /// the HP3 maps (work\hp3\levels\levels_summary.tsv). **Uncertain** value.</summary>
        public const string GameStateGroupPrefix = "GState";

        /// <summary>Engine.LevelInfo.InventoryCarrierPawn (KW-UE2): the pawn that carries the party's inventory
        /// (collections: beans, frogs …); set by PreBeginPlay. H3.3 part 5.</summary>
        [Ue2] public Pawn InventoryCarrierPawn;
        /// <summary>The class name part of InventoryCarrierClass (config, HP3 Default.ini: HGame.Harry).</summary>
        [Ue2] public const string InventoryCarrierClassName = "Harry";
    }

    public partial class ZoneInfo
    {
        /// <summary>Engine.ZoneInfo.KillZ (UE2, default -10000): APawn::performPhysics sends FellOutOfWorld below it.</summary>
        [Ue2] public float KillZ = -10000f;
        /// <summary>Engine.ZoneInfo.KillZType (UE2 eKillZType: KILLZ_None, KILLZ_Lava, KILLZ_Suicide).</summary>
        [Ue2] public byte KillZType;
        /// <summary>Engine.ZoneInfo.bSoftKillZ (UE2): non-walking pawns die 2500 below KillZ.</summary>
        [Ue2] public bool bSoftKillZ;
    }

    public partial class Pawn
    {
        // Engine.Pawn (UE2) variables used by the native physics (offsets in HP3 Engine.dll: Controller +0x3f8 … MaxStepHeight +0x648).
        [Ue2] public Controller Controller;
        /// <summary>Engine.Pawn.bCanBeBaseForPawns (UE2): other pawns may stand on this one (Pawn.BaseChange makes them
        /// jump off otherwise). FB1126 T15.</summary>
        [Ue2] public bool bCanBeBaseForPawns;
        /// <summary>Engine.Pawn.bNoJumpAdjust (UE2): set by JumpOffPawn (no air-control jump adjustment).</summary>
        [Ue2] public bool bNoJumpAdjust;
        /// <summary>Engine.Pawn.bIsMainPlayer (KW): KWGame.Login gives the player controller to this pawn.</summary>
        [Ue2] public bool bIsMainPlayer;
        [Ue2] public bool bUseAccelRateForWalkingBrake;
        [Ue2] public bool bWantsToCrouch;
        [Ue2] public bool bIsCrouched;
        [Ue2] public bool bCanCrouch;
        [Ue2] public bool bCrawler;
        [Ue2] public bool bJumpCapable;
        [Ue2] public bool bSimulateGravity;
        [Ue2] public bool bNoVelocityUpdate;
        [Ue2] public bool bCanWalkOffLedges;
        [Ue2] public bool bDirectHitWall;
        [Ue2] public float LadderSpeed = 200f;
        [Ue2] public float WalkingPct = 0.5f;
        [Ue2] public float CrouchedPct = 0.5f;
        [Ue2] public float MaxFallSpeed = 1200f;
        /// <summary>Engine.Pawn.ConstantAcceleration (KW): added to Acceleration by the walking/falling physics.</summary>
        [Ue2] public Vector ConstantAcceleration;
        /// <summary>Engine.Pawn.fMinFloorZ (KW, default 0.7): the walkable floor normal Z (stock UE2's MINFLOORZ constant).</summary>
        [Ue2] public float fMinFloorZ = 0.7f;
        [Ue2] public float OldZ;
        [Ue2] public PhysicsVolume HeadVolume;
        [Ue2] public Vector OldAcceleration;
        [Ue2] public float GroundFrictionOverride;
        [Ue2] public bool bOverrideGroundFriction;
        [Ue2] public float FlyFrictionOverride;
        [Ue2] public bool bOverrideFlyFriction;
        /// <summary>Engine.Pawn.bRollToDesired (UE2): roll follows DesiredRotation.Roll (APawn::physicsRotation).</summary>
        [Ue2] public bool bRollToDesired;
        /// <summary>Engine.Pawn.LandMovementState / WaterMovementState (UE2): the controller states EnterStartState picks.</summary>
        [Ue2] public Name LandMovementState = "PlayerWalking";
        [Ue2] public Name WaterMovementState = "PlayerSwimming";
        // H3.2: Engine.Pawn (UE2) variables the KW hero code reads.
        [Ue2] public bool bCanDoubleJump;
        [Ue2] public bool bDontPossess;
        /// <summary>Engine.Pawn.ControllerClass (UE2, H3.3): the AI controller a placed pawn spawns at level start
        /// (Engine.Pawn.PostBeginPlay); HP3: HPAIController for characters, HPCompanionController for Ron/Hermione.</summary>
        [Ue2] public Type ControllerClass;
        [Ue2] public bool bInitializeAnimation;
    }

    /// <summary>
    /// Engine.Controller (UE2): the brain that possesses a Pawn (the Controller/Pawn split). Ported: the possession
    /// pair (Possess/UnPossess/Restart), the variables the native physics reads (MoveTimer, Destination, MinHitWall,
    /// bNotifyApex) and the events the physics sends (script: no-op bodies in Engine.Controller). H3.2: the functions
    /// KW subclasses override inside states are state-dispatched (<see cref="ControllerState"/>, docs/specs/sim-core.md §4).
    /// </summary>
    [Ue2]
    public partial class Controller : Actor
    {
        public Pawn Pawn;
        public int PlayerNum;
        public bool bIsPlayer;
        public bool bNotifyApex;
        public bool bJumpOverWall;
        public float MoveTimer;
        public Vector Destination;
        public Vector FocalPoint;
        public Actor Focus;
        public float MinHitWall;
        public Controller nextController;
        /// <summary>Engine.Controller.Enemy (Restart clears it).</summary>
        public Pawn Enemy;
        /// <summary>Engine.Controller.FovAngle (default 90).</summary>
        public float FovAngle = 90f;
        // Engine.Controller input buttons (var input byte), read by PlayerController/KW script.
        public byte bRun, bDuck, bFire, bAltFire;

        public Controller()
        {
            // defaultproperties (Engine.Controller, work/hp3/defaults_engine): hidden, no collision.
            bHidden = true; bHiddenEd = true;
            RotationRate = new Rotator(3072, 30000, 2048);
            MinHitWall = -1f;
        }

        /// <summary>State base of Engine.Controller (H3.2): the functions KW controllers override in states.</summary>
        [StateBase]
        public partial class ControllerState : ActorState
        {
            public virtual void Possess(Controller self, Pawn aPawn) { if (Super is ControllerState s) s.Possess(self, aPawn); else self.Global_Possess(aPawn); }
            public virtual void UnPossess(Controller self) { if (Super is ControllerState s) s.UnPossess(self); else self.Global_UnPossess(); }
            public virtual void Restart(Controller self) { if (Super is ControllerState s) s.Restart(self); else self.Global_Restart(); }
            public virtual bool NotifyHitWall(Controller self, Vector HitNormal, Actor Wall) { if (Super is ControllerState s) return s.NotifyHitWall(self, HitNormal, Wall); else return self.Global_NotifyHitWall(HitNormal, Wall); }
            public virtual bool NotifyLanded(Controller self, Vector HitNormal) { if (Super is ControllerState s) return s.NotifyLanded(self, HitNormal); else return self.Global_NotifyLanded(HitNormal); }
            public virtual void NotifyJumpApex(Controller self) { if (Super is ControllerState s) s.NotifyJumpApex(self); else self.Global_NotifyJumpApex(); }
            public virtual void MayFall(Controller self) { if (Super is ControllerState s) s.MayFall(self); else self.Global_MayFall(); }
            public virtual bool NotifyPhysicsVolumeChange(Controller self, PhysicsVolume NewVolume) { if (Super is ControllerState s) return s.NotifyPhysicsVolumeChange(self, NewVolume); else return self.Global_NotifyPhysicsVolumeChange(NewVolume); }
            public virtual bool NotifyHeadVolumeChange(Controller self, PhysicsVolume NewVolume) { if (Super is ControllerState s) return s.NotifyHeadVolumeChange(self, NewVolume); else return self.Global_NotifyHeadVolumeChange(NewVolume); }
        }
        ControllerState CS => (ControllerState)StateNode;
        public void Possess(Pawn aPawn) => CS.Possess(this, aPawn);
        public void UnPossess() => CS.UnPossess(this);
        public void Restart() => CS.Restart(this);
        public bool NotifyHitWall(Vector HitNormal, Actor Wall) => CS.NotifyHitWall(this, HitNormal, Wall);
        public bool NotifyLanded(Vector HitNormal) => CS.NotifyLanded(this, HitNormal);
        public void NotifyJumpApex() => CS.NotifyJumpApex(this);
        public void MayFall() => CS.MayFall(this);
        public bool NotifyPhysicsVolumeChange(PhysicsVolume NewVolume) => CS.NotifyPhysicsVolumeChange(this, NewVolume);
        public bool NotifyHeadVolumeChange(PhysicsVolume NewVolume) => CS.NotifyHeadVolumeChange(this, NewVolume);

        /// <summary>
        /// Engine.Controller.Possess: aPawn.PossessedBy(self), Pawn = aPawn, FocalPoint 512 ahead of the pawn, Restart.
        /// Not ported: PlayerReplicationInfo.bIsFemale (no replication info).
        /// </summary>
        public virtual void Global_Possess(Pawn aPawn)
        {
            if (aPawn == null) return;
            aPawn.Ue2PossessedBy(this);
            Pawn = aPawn;
            FocalPoint = Pawn.Location + Pawn.Rotation.Vector() * 512f;
            Restart();
        }

        /// <summary>Engine.Controller.UnPossess: Pawn.UnPossessed, Pawn = None.</summary>
        public virtual void Global_UnPossess()
        {
            if (Pawn != null) Pawn.Ue2UnPossessed();
            Pawn = null;
        }

        /// <summary>Engine.Controller.Restart: Enemy = None.</summary>
        public virtual void Global_Restart() { Enemy = null; }

        /// <summary>Engine.Controller.SightCounter (AI sight check timer; PreBeginPlay draws it).</summary>
        public float SightCounter;

        /// <summary>
        /// Engine.Controller.PreBeginPlay: AddController (Level.ControllerList: not kept — HP.Sim finds controllers in
        /// the actor list), Super, SightCounter = 0.2·FRand (the random draw is kept for determinism with the original).
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (bDeleteMe) return;
            SightCounter = 0.2f * FRand();
        }

        /// <summary>Engine.Controller.SetFall (empty in Engine.Controller; AI subclasses override).</summary>
        public virtual void SetFall() { }

        /// <summary>AController::WantsLedgeCheck (native). **Not ported**: false, so APawn::CheckForLedges (AI ledge
        /// probing) never runs; players and AI walk off ledges as the physics allows.</summary>
        public virtual bool WantsLedgeCheck() => false;

        /// <summary>AController::AdjustFromWall (native AI wall avoidance). **Not ported** (no-op).</summary>
        public virtual void AdjustFromWall(Vector HitNormal, Actor HitActor) { }

        // Events the UE2 physics sends to the controller (Engine.Controller: declared without bodies).
        public virtual bool Global_NotifyHitWall(Vector HitNormal, Actor Wall) => false;
        public virtual bool Global_NotifyLanded(Vector HitNormal) => false;
        /// <summary>H3.11: Engine.Controller.NotifyBump (event bool NotifyBump(Actor Other), no body → false). Called by
        /// APawn::NotifyBump before the pawn's Bump; true = handled (the pawn's Bump is skipped). Games override it
        /// (kwGame.KWAIController: bump lines, idle wandering).</summary>
        public virtual bool Ue2NotifyBump(Actor Other) => false;
        public virtual void Global_NotifyJumpApex() { }
        public virtual void Global_MayFall() { }
        public virtual bool Global_NotifyPhysicsVolumeChange(PhysicsVolume NewVolume) => false;
        public virtual bool Global_NotifyHeadVolumeChange(PhysicsVolume NewVolume) => false;
    }

    /// <summary>Engine.AIController (UE2): the AI brain. Behaviour lives in HP3 script (KWAIController…), not ported.</summary>
    [Ue2]
    public partial class AIController : Controller
    {
    }

    /// <summary>
    /// Engine.Volume (UE2): a brush whose space is a region (AVolume::Encompasses: the brush contains the point).
    /// Collides as its brush; blocking volumes block through the usual IsBlockedBy brush rule.
    /// </summary>
    [Ue2]
    public partial class Volume : Brush
    {
        public Actor AssociatedActor;
        public Name AssociatedActorTag;
        public int LocationPriority;
        public string LocationName = "";

        public Volume()
        {
            // Engine.Volume defaultproperties: bCollideActors, not static (brush defaults otherwise).
            bCollideActors = true;
        }

        /// <summary>
        /// AVolume::Encompasses: a zero-extent point check of the brush at Location (UModel::PointCheck through the
        /// brush's ToWorld). Without a brush model: false.
        /// </summary>
        public bool Encompasses(Vector point) => Overlaps(point, Vector.Zero);

        /// <summary>Tests the volume brush against a collision extent centred at the given point.</summary>
        public bool Overlaps(Vector point, Vector extent)
        {
            var m = BrushModel;
            if (m == null) return false;
            var hit = Collision.CheckResult.NoHit;
            return !m.PointCheck(ref hit, this, point, extent, 0, BrushToWorld());
        }
    }

    /// <summary>Engine.BlockingVolume (UE2): an invisible blocking brush (bBlockActors/bBlockPlayers by default).</summary>
    [Ue2]
    public partial class BlockingVolume : Volume
    {
        public BlockingVolume() { bBlockActors = true; bBlockPlayers = true; bWorldGeometry = true; }
    }

    /// <summary>
    /// Engine.PhysicsVolume (UE2): gravity, friction, fluid and zone velocity of a region (replaces UE1 ZoneInfo physics).
    /// Variables as the script; the entry/exit events are script (no-ops here, overridden by the HP3 scaffold).
    /// </summary>
    [Ue2]
    public partial class PhysicsVolume : Volume
    {
        public bool bPainCausing;
        public Vector ZoneVelocity;
        public Vector Gravity = new Vector(0f, 0f, -800f);
        public float GroundFriction = 8f;
        public float TerminalVelocity = 2500f;
        public float DamagePerSec;
        public Type DamageType;
        public int Priority;
        public ObjRef EntrySound, ExitSound;
        public Type EntryActor, ExitActor;
        public float FluidFriction;
        public Vector ViewFlash, ViewFog;
        public bool bDestructive, bNoInventory, bMoveProjectiles, bBounceVelocity, bNeutralZone, bWaterVolume;
        /// <summary>Engine.PhysicsVolume.bAffectAllActors (KW): ZoneVelocity also moves walking AI pawns.</summary>
        public bool bAffectAllActors;
        public bool bDistanceFog;
        public float DistanceFogStart, DistanceFogEnd;
        public float KExtraLinearDamping, KExtraAngularDamping, KBuoyancy = 1f;
        public PhysicsVolume NextPhysicsVolume;

        public PhysicsVolume() { bAlwaysRelevant = true; }

        public virtual void PhysicsChangedFor(Actor Other) { }
        public virtual void ActorEnteredVolume(Actor Other) { }
        public virtual void ActorLeavingVolume(Actor Other) { }
        public virtual void PawnEnteredVolume(Pawn Other) { }
        public virtual void PawnLeavingVolume(Pawn Other) { }
    }

    /// <summary>Engine.DefaultPhysicsVolume (UE2): the level's default volume (ALevelInfo::GetDefaultPhysicsVolume).</summary>
    [Ue2]
    public partial class DefaultPhysicsVolume : PhysicsVolume
    {
        public DefaultPhysicsVolume() { bStatic = false; bNoDelete = false; }
    }

    public partial class Actor
    {
        /// <summary>Engine.Actor.ExcludeFromGameStates (KW-UE2): the game states this actor is filtered out of.</summary>
        [Ue2] public System.Collections.Generic.List<string> ExcludeFromGameStates = new System.Collections.Generic.List<string>();

        /// <summary>
        /// Engine.Actor.FilterForCurrentGameState (event, HP3 Engine.u Actor.uc): in the current game state (KWGame's, else
        /// the WorldInfo default) unless listed in ExcludeFromGameStates; without that list, an actor whose Group holds a
        /// game-state group (WorldInfo.GameStateGroupPrefix) is in the state only when its Group names it. Out of the state
        /// → hidden, no collision. Called for every actor before BeginPlay (World.BeginPlay, H3.5; **uncertain** where the
        /// native calls it).
        /// </summary>
        [Ue2]
        public virtual void FilterForCurrentGameState()
        {
            bInCurrentGameState = true;
            string cur = XLevel?.Level?.CurrentGameState;
            if (string.IsNullOrEmpty(cur)) return;
            string group = Group.IsNone ? "None" : Group.Text;
            if (ExcludeFromGameStates != null && ExcludeFromGameStates.Count > 0)
            {
                for (int i = 0; i < ExcludeFromGameStates.Count && bInCurrentGameState; i++)
                    if (string.Equals(cur, ExcludeFromGameStates[i], StringComparison.OrdinalIgnoreCase)) bInCurrentGameState = false;
            }
            else if (group.IndexOf(LevelInfo.GameStateGroupPrefix, StringComparison.OrdinalIgnoreCase) < 0) bInCurrentGameState = true;
            else bInCurrentGameState = group.IndexOf(cur, StringComparison.OrdinalIgnoreCase) >= 0;
            if (!bInCurrentGameState)
            {
                bHidden = true;
                SetCollision(false, false, false);
            }
        }
    }
}
