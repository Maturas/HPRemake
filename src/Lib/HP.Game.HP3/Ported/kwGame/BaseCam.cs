using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// Hand port of kwGame.BaseCam (work/hp3/src/kwGame/BaseCam.uc) — H3.2: HP3's third-person camera. A pawn of its own
    /// (no collision) that follows a BaseCamTarget fixed to the hero (look-at offset), keeps a camera set (CamSettings:
    /// distance, rotation tightness/speed, mouse limits, pitch limits), turns with the player's saved turn/look input
    /// (ApplyMouseXToDestYaw/ApplyMouseYToDestPitch), eases its rotation (UpdateRotation), places itself behind the
    /// target at the current distance, pulled in by the view-cone traces (UpdateDistance) and by world collision
    /// (CheckCollisionWithWorld), and shakes (ViewShake, the train shake). Its rotation is the controller's view and
    /// the hero's movement frame (KWHeroController.UpdateRotation / GetRotationForPawnMove).
    /// Ported: set-up (PreBeginPlay, BeginPlay, InitTarget/InitSettings/InitPosition/InitRotation), modes Startup, Idle,
    /// Standard, Transition (SetCameraMode, transitions), the per-tick update, shakes, the setters.
    /// Not ported (later chunks): the cut-scene, boss, dueling, Quidditch, flying-car, follow, free/menu/delete and
    /// playback modes (their states keep the generated stubs), recording, fades, user settings.
    /// Co-op (H3D1, **not the original**): a camera follows its own player's hero — <see cref="HeroForCamera"/>.
    /// </summary>
    public partial class BaseCam
    {
        static int I(float f) => UMath.Ftol(f);
        static Rotator Scale(Rotator r, float f) => new Rotator(I(r.Pitch * f), I(r.Yaw * f), I(r.Roll * f));

        // ------------------------------------------------------------------------------------------------
        // Co-op

        /// <summary>
        /// The hero this camera follows: Level.PlayerHeroActor (the original), unless another player plays that hero —
        /// then this camera's own player's pawn (co-op H3D1, not the original: every player keeps a view of their own
        /// hero; the leader only changes whose hero the cut scenes focus on).
        /// </summary>
        public Pawn HeroForCamera()
        {
            var hero = Level.PlayerHeroActor;
            if (Player != null && Player.Pawn != null && hero != null && hero.Controller is PlayerController pc && pc != Player && pc.PlayerIndex >= 0)
                return Player.Pawn;
            if (Player is PlayerController own && own.PlayerIndex >= 1 && own.Pawn != null) return own.Pawn;
            return hero;
        }

        // ------------------------------------------------------------------------------------------------
        // Set-up

        /// <summary>BaseCam.PreBeginPlay: Super; ROT_TO_RAD; the view cone (on: hardware rendering); no collision;
        /// the pitch moving-in constants and the minimum distance scalar.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            ROT_TO_RAD = 6.2831855f / 65536f;
            bUseViewCone = true;   // Default.bUseViewCone (config; Level.IsSoftwareRendering is false here)
            SetCollision(false, false, false);
            bCollideWorld = false;
            fPitchMovingInThreshold = 0f;
            fPitchMovingInSpread = 32768f;
            fDistanceScalarMin = 0.15f;
        }

        /// <summary>
        /// BaseCam.BeginPlay: Super; no collision; Player = KWGame.GetHeroController (else the owner); spawn the
        /// BaseCamTarget (owned by the player), the camera is owned by the target and the target knows camera and player.
        /// Co-op (not the original): a camera spawned by a co-op player's controller takes that controller.
        /// </summary>
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            SetCollision(false, false, false);
            Player = Hp3Game.GetHeroController(XLevel);
            if (Owner is PlayerController op && op.PlayerIndex >= 1) Player = op;   // co-op H3D1
            if (Player == null) Player = Owner as PlayerController;
            if (CamTarget == null) CamTarget = Spawn(typeof(BaseCamTarget), Player) as BaseCamTarget;
            SetOwner(CamTarget);
            if (CamTarget != null)
            {
                CamTarget.cam = this;
                CamTarget.Player = Player;
            }
        }

        /// <summary>BaseCam.setPlayer.</summary>
        public virtual void setPlayer(PlayerController NewPlayer) { Player = NewPlayer; }

        /// <summary>BaseCam.SetMovementPhysics: PHYS_Rotating.</summary>
        public override void Global_SetMovementPhysics() { SetPhysics(EPhysics.PHYS_Rotating); }

        /// <summary>BaseCam.PossessedBy / UnPossessed: the controller link; the camera stays owned by its target.</summary>
        public override void Global_PossessedBy(Controller C) { Controller = C; SetOwner(CamTarget); }
        public override void UnPossessed() { base.UnPossessed(); SetOwner(CamTarget); }

        /// <summary>BaseCam.Tick (global): recording (not ported), ViewShake, the transition timer, PHYS_None.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bRecord) Unported.Call("kwGame.BaseCam.Tick(record)");
            ViewShake(DeltaTime);
            if (bTransitioning)
            {
                fTimeSinceTransfer += DeltaTime;
                if (fTimeSinceTransfer >= fTimeForTransfer) bTransitioning = false;
            }
            SetPhysics(EPhysics.PHYS_None);
        }

        /// <summary>
        /// BaseCam.DestroyDelegates (overrides KWPawn): Super, then the camera target's delegates too. H3.3: the generated
        /// stub left the intro's camera and camera-target fly-to delegates (locked to harry) alive after the cut scene
        /// (KWPawn.PreCutUnPossess → DestroyDelegates); every tick they snapped the camera back onto its last cut-scene
        /// position, so the gameplay camera ignored its world collision ("the camera leaves the train", owner 2026-11-13).
        /// </summary>
        public override void DestroyDelegates(bool bOnlyMoveDelegates = default)
        {
            base.DestroyDelegates(bOnlyMoveDelegates);
            CamTarget?.DestroyDelegates();
        }

        public virtual void InitRotation(Rotator Rot)
        {
            rDestRotation.Yaw = Rot.Yaw & 65535;
            rDestRotation.Pitch = Rot.Pitch & 65535;
            rDestRotation.Roll = Rot.Roll & 65535;
            vForward = Normal(DesiredRotation.Vector());
            rCurrRotation = rDestRotation;
            DesiredRotation = rDestRotation;
        }

        public virtual void InitPosition(Vector pos)
        {
            vDestPosition = pos;
            CheckCollisionWithWorld();
            vCurrPosition = vDestPosition;
        }

        public virtual void SetRotatePawnFirst(bool bPawnFirst) => InitSettings(CurrentSet, true, bPawnFirst);
        public virtual void ClearTransitioningFlag() { bTransitioning = false; }

        /// <summary>BaseCam.InitSettings: the camera set, scalar 1, no rotation step, the sync flags (the controller
        /// rotates again), the desired distance.</summary>
        public virtual void InitSettings(KWPawn.CamSettings CamSet, bool bSyncWithTargetPos, bool bSyncWithTargetRot)
        {
            CurrentSet = CamSet;
            fDistanceScalar = 1f;
            rRotationStep = Rotator.Zero;
            rSavedRotation = Rotation;
            bSyncRotationWithTarget = bSyncWithTargetRot;
            if (Player is KWHeroController kc) kc.bShouldRotate = true;
            bSyncPositionWithTarget = bSyncWithTargetPos;
            fDistanceScalarMin = 0.15f;
            fDesiredLookAtDistance = CurrentSet.fLookAtDistance;
        }

        /// <summary>
        /// BaseCam.InitTarget: refused while a transition to a target runs (unless forced); Standard mode; with
        /// bResetSettings the target's camera set (KWPawn.CameraSetStandard, roll modifier, world collision, snap pitch,
        /// wall distance) or the camera's own; the target's look-at offset; attach; transition over fTimeToTrans; snap to
        /// the start position and rotation.
        /// </summary>
        public virtual void InitTarget(Actor A, float fTimeToTrans = 0f, bool bResetSettings = false, bool bForceInitTarget = false)
        {
            if (!bForceInitTarget && bTransitioning && GetCurrentTargetActor() != null) return;
            SetModeByString("Standard");
            var kc = Player as KWHeroController;
            if (bResetSettings)
            {
                if (A is KWPawn kp)
                {
                    InitSettings(kp.CameraSetStandard, true, kp.bControlsCameraRot);
                    fCameraRollModifier = kp.fCameraRollModifier;
                    bDoWorldCollisionCheck = kp.bDoWorldCollisionCheck;
                    if (kc != null)
                    {
                        if (!kp.CameraNoSnapRotation) kc.rSnapRotation.Pitch = I(kp.CameraSnapRotationPitch);
                        else kc.rSnapRotation = DefaultSnapRotation(kc);
                    }
                    DESIRED_DIST_FROM_WALL = kp.fDesiredCamDistFromWall;
                }
                else
                {
                    InitSettings(CamSetStandard, true, false);
                    fCameraRollModifier = 1f;
                    bDoWorldCollisionCheck = true;   // Default.bDoWorldCollisionCheck
                    if (kc != null) kc.rSnapRotation = DefaultSnapRotation(kc);
                    DESIRED_DIST_FROM_WALL = 15f;    // Default.DESIRED_DIST_FROM_WALL
                }
            }
            CamTarget.SetOffset(CurrentSet.vLookAtOffset);
            CamTarget.SetROffset(Rotator.Zero);
            SetTargetActor(A);
            if (A == null) return;
            Transition(fTimeToTrans);
            InitPositionAndRotation(true);
        }

        /// <summary>The controller class's default rSnapRotation (KWHeroController.Default.rSnapRotation).</summary>
        static Rotator DefaultSnapRotation(KWHeroController kc) => ((KWHeroController)Activator.CreateInstance(kc.GetType())).rSnapRotation;

        /// <summary>BaseCam.InitPositionAndRotation: rotation of the target, position behind it at the set distance;
        /// optionally snapped; no roll.</summary>
        public virtual void InitPositionAndRotation(bool bSnapToNewPosAndRot)
        {
            InitRotation(CamTarget.aAttachedTo.Rotation);
            InitPosition(CamTarget.Location + Rot(new Vector(-CurrentSet.fLookAtDistance, 0f, 0f), rDestRotation));
            if (bSnapToNewPosAndRot)
            {
                SetLocation(vCurrPosition);
                SetRotation(rCurrRotation);
            }
            rDestRotation.Roll = 0;
            rCurrRotation.Roll = 0;
        }

        public virtual Actor GetCurrentTargetActor() => CamTarget.aAttachedTo;

        /// <summary>BaseCam.SetTargetActor (private): attach the target; a KWPawn's camera sets become the defaults.</summary>
        public virtual void SetTargetActor(Actor Target)
        {
            CamTarget.SetAttachedTo(Target);
            if (Target is KWPawn kp) SetDefaultCameraSettings(kp);
        }

        public virtual void SetDefaultCameraSettings(KWPawn kwp)
        {
            CamSetStandard = kwp.CameraSetStandard;
            CamSetCutScene = kwp.CameraSetCutScene;
            CamSetFree = kwp.CameraSetFree;
            CamSetBoss = kwp.CameraSetBoss;
            CamSetFollow = kwp.CameraSetFollow;
            UserSettings[0] = CamSetStandard;
        }

        // ------------------------------------------------------------------------------------------------
        // Setters

        public virtual void SetDistance(float fDist, bool bSmoothTrans = false)
        {
            fDesiredLookAtDistance = fDist;
            if (!bSmoothTrans) fCurrLookAtDistance = fDist;
        }

        public virtual void SetDistanceModifier(float factor, bool bSmoothTrans = false) => SetDistance(CurrentSet.fLookAtDistance * factor, bSmoothTrans);
        public virtual void SetOffset(Vector V) => CamTarget.SetOffset(V);
        public virtual void SetXOffset(float X) => CamTarget.SetXOffset(X);
        public virtual void SetYOffset(float Y) => CamTarget.SetYOffset(Y);
        public virtual void SetZOffset(float Z) => CamTarget.SetZOffset(Z);
        public virtual void SetSyncPosWithTarget(bool bSyncPos) { bSyncPositionWithTarget = bSyncPos; }

        public virtual void SetSyncRotWithTarget(bool bSyncRot)
        {
            bSyncRotationWithTarget = bSyncRot;
            if (!bSyncRot && Player is KWHeroController kc) kc.bShouldRotate = true;
        }

        public virtual void SetPosition(Vector pos)
        {
            if (bSyncPositionWithTarget)
            {
                rDestRotation = Rotation;
                rCurrRotation = Rotation;
                vDestPosition = Location;
                vCurrPosition = Location;
                fCurrLookAtDistance = VSize(CamTarget.Location - pos);
            }
            else vDestPosition = pos;
        }

        // ------------------------------------------------------------------------------------------------
        // Modes

        public virtual void SetModeByString(string Str) => SetCameraMode(GetModeFromString(Str));

        public virtual ECamMode GetModeFromString(string Str)
        {
            switch (Str)
            {
                case "Startup": return ECamMode.CM_Startup;
                case "Idle": return ECamMode.CM_Idle;
                case "Transition": return ECamMode.CM_Transition;
                case "Standard": return ECamMode.CM_Standard;
                case "FlyingCar": return ECamMode.CM_FlyingCar;
                case "Quidditch": return ECamMode.CM_Quidditch;
                case "Dueling": return ECamMode.CM_Dueling;
                case "CutScene": return ECamMode.CM_CutScene;
                case "Boss": return ECamMode.CM_Boss;
                case "Follow": return ECamMode.CM_Follow;
                case "Free": return ECamMode.CM_Free;
                case "Delete": return ECamMode.CM_Delete;
                case "Playback": return ECamMode.CM_Playback;
                case "MenuCam": return ECamMode.CM_MenuCam;
                default: return ECamMode.CM_Standard;
            }
        }

        static readonly string[] ModeStates =
        {
            "StateStartup", "StateIdle", null, "StateStandardCam", "StateQuidditchCam", "StateFlyingCarCam", "StateDuelingCam",
            "StateCutSceneCam", "StateBossCam", "StateFollowCam", "StateDeleteCam", "StatePlaybackCam", "StateFreeCam", "StateMenuCam",
        };

        /// <summary>BaseCam.SetCameraMode: remember the last mode, set the mode, enter its state (Transition: a
        /// transition to Standard).</summary>
        public virtual void SetCameraMode(ECamMode eMode)
        {
            if (eMode == ECamMode.CM_Transition)
            {
                LastCamMode = CameraMode;
                TransitionToCameraMode(ECamMode.CM_Standard);
                return;
            }
            int i = (int)eMode;
            if (i < 0 || i >= ModeStates.Length || ModeStates[i] == null) return;
            LastCamMode = CameraMode;
            CameraMode = eMode;
            GotoState(ModeStates[i]);
        }

        public virtual void GotoLastCameraMode() => SetCameraMode(LastCamMode);

        public virtual void TransitionToCameraMode(ECamMode eMode)
        {
            CameraModeTransition = eMode;
            GotoState("StateTransition");
        }

        public virtual void TransitionTo(Actor A, float fTimeToTrans) => InitTarget(A, fTimeToTrans, true);

        /// <summary>BaseCam.Transition: start a timed blend from the current final view.</summary>
        public virtual void Transition(float fTimeToTrans)
        {
            vOrigPos = GetFinalLoc();
            rOrigRot = GetFinalRot();
            bTransitioning = fTimeToTrans > 0f;
            fTimeForTransfer = fTimeToTrans;
            fTimeSinceTransfer = 0f;
        }

        // ------------------------------------------------------------------------------------------------
        // Per-tick update

        public virtual bool Global_bUpdateRot() => true;
        public virtual bool Global_bUpdateLoc() => true;

        /// <summary>
        /// BaseCam.UpdateDistance: the destination distance is the desired one, pulled in by the view-cone traces
        /// (numOfFans fans of rays around the target→camera direction, pitch ±rViewConeRot.Pitch and yaw
        /// ±rViewConeRot.Yaw; the first blocking hit closer than the distance sets it, 30 at least) while walking
        /// without forward input or strafing hard; the current distance eases toward it (fMoveBackTightness).
        /// The debug line list is not kept.
        /// </summary>
        public virtual void UpdateDistance(float fTimeDelta)
        {
            if (CamTarget == null) return;
            fDestLookAtDistance = fDesiredLookAtDistance;
            fDestLookAtHeight = CurrentSet.fLookAtHeight;
            const float Extent = 100f;
            var vTargetToCamera = Normal(Location - CamTarget.Location);
            if (ShouldUseViewCone())
            {
                for (int i = 0; i < numOfFans; i++)
                {
                    int pitchStep = I(i * (rViewConeRot.Pitch / (float)numOfFans));
                    int yawStep = I(i * (rViewConeRot.Yaw / (float)numOfFans));
                    // rViewConeRot.Pitch / numOfFans is an int division in the script (rotator component / int).
                    pitchStep = i * (rViewConeRot.Pitch / numOfFans);
                    yawStep = i * (rViewConeRot.Yaw / numOfFans);
                    if (ConeRay(vTargetToCamera, pitchStep, 0, Extent)) continue;
                    if (ConeRay(vTargetToCamera, -pitchStep, 0, Extent)) continue;
                    if (ConeRay(vTargetToCamera, 0, yawStep, Extent)) continue;
                    ConeRay(vTargetToCamera, 0, -yawStep, Extent);
                }
            }
            if (fMoveBackTightness > 0f && fCurrLookAtDistance != fDestLookAtDistance)
                fCurrLookAtDistance += (fDestLookAtDistance - fCurrLookAtDistance) * Math.Min(1f, fMoveBackTightness * fTimeDelta);
        }

        /// <summary>One ray of UpdateDistance's view cone (R = rotator(target→camera) turned by the step). The script's
        /// `break` leaves the TraceActors loop only (the fan loop goes on); the return value is unused.</summary>
        bool ConeRay(Vector vTargetToCamera, int dPitch, int dYaw, float Extent)
        {
            var R = vTargetToCamera.Rotation();
            R.Pitch += dPitch;
            R.Yaw += dYaw;
            GetAxes(R, out var X, out _, out _);
            int angle = dPitch != 0 ? dPitch : dYaw;
            float dist = (Extent + Math.Abs(fDestLookAtDistance)) / Math.Abs((float)Math.Cos(angle * ROT_TO_RAD));
            foreach (var h in TraceActors(CamTarget.Location + X * dist, CamTarget.Location))
            {
                if (bShouldBlock(h.Actor, Vector.Zero))
                {
                    float temp = Dot(h.Location - CamTarget.Location - vTargetToCamera * DESIRED_DIST_FROM_WALL, vTargetToCamera);
                    if (temp <= 30f) { fDestLookAtDistance = 30f; break; }
                    else if (temp < fDestLookAtDistance) { fDestLookAtDistance = temp; break; }
                }
            }
            return false;
        }

        /// <summary>
        /// BaseCam.ShouldUseViewCone: the leader exists, the cone and world checks are on, the target walks, and the
        /// leader has no forward acceleration along the target's facing or strafes faster than half its AccelRate.
        /// Co-op (not the original): "the leader" is this camera's hero (<see cref="HeroForCamera"/>).
        /// </summary>
        public virtual bool ShouldUseViewCone()
        {
            var hero = HeroForCamera();
            if (hero == null) return false;
            GetAxes(CamTarget.Rotation, out var X, out var Y, out _);
            var att = CamTarget.aAttachedTo;
            return bUseViewCone && bDoWorldCollisionCheck && att != null && att.Physics == EPhysics.PHYS_Walking
                   && (Dot(hero.Acceleration, X) == 0f || Math.Abs(Dot(att.Acceleration, Y)) > hero.AccelRate / 2f);
        }

        /// <summary>BaseCam.UpdateRotationUsingVectors (vector easing; unused by the ported modes).</summary>
        public virtual void UpdateRotationUsingVectors(float fTimeDelta)
        {
            var vDestRotation = Normal(rDestRotation.Vector());
            var vCurrRotation = vForward;
            if (bSyncRotationWithTarget)
            {
                vDestRotation = CamTarget.Location - Location;
                vCurrRotation = vDestRotation;
            }
            else
            {
                float t = CurrentSet.fRotTightness > 0f ? Math.Min(1f, CurrentSet.fRotTightness * fTimeDelta) : 1f;
                vCurrRotation += (vDestRotation - vCurrRotation) * t;
            }
            vCurrRotation = Normal(vCurrRotation);
            rCurrRotation = vCurrRotation.Rotation();
            vForward = vCurrRotation;
            SetFinalRotation(vCurrRotation.Rotation());
        }

        /// <summary>BaseCam.ApplyInput (global): once per tick (Level.TimeSeconds guard).</summary>
        public virtual void Global_ApplyInput(float fTimeDelta)
        {
            if (Level.TimeSeconds == LastTime) return;
            LastTime = Level.TimeSeconds;
        }

        /// <summary>
        /// BaseCam.ApplyMouseXToDestYaw: the player's saved turn ·dt, clamped to fMaxMouseDeltaX, × fRotSpeed onto the
        /// destination yaw (or, when the camera's rotation follows the controlled pawn, onto the controller's desired
        /// rotation: roll or yaw, clamped; or onto the boss offset).
        /// </summary>
        public virtual void ApplyMouseXToDestYaw(float fTimeDelta, bool bApplyToBossOffset = false)
        {
            var kc = Player as KWHeroController;
            if (kc == null) return;
            fMouseDeltaX = kc.savedATurn * fTimeDelta;
            if (fMouseDeltaX > CurrentSet.fMaxMouseDeltaX) fMouseDeltaX = CurrentSet.fMaxMouseDeltaX;
            else if (fMouseDeltaX < -CurrentSet.fMaxMouseDeltaX) fMouseDeltaX = -CurrentSet.fMaxMouseDeltaX;
            if (!bApplyToBossOffset)
            {
                if (bSyncRotationWithTarget && CamTarget.aAttachedTo == Player.Pawn)
                {
                    var PawnRot = Player.Pawn.Rotation;
                    var R = KWHeroController.RotationDiff(Player.DesiredRotation, PawnRot);
                    Player.Pawn.bRotateToDesired = true;
                    if (CamTarget.aAttachedTo is KWPawn kp && kp.bRollNotYaw)
                        R.Roll += Clamp(I(kc.savedATurn * CurrentSet.fRotSpeed * fTimeDelta), -16000, 16000);
                    else
                        R.Yaw += Clamp(I(fMouseDeltaX * CurrentSet.fRotSpeed), -30000, 30000);
                    R.Yaw = Clamp(R.Yaw, -30000, 30000);
                    R.Roll = Clamp(R.Roll, -16000, 16000);
                    R += PawnRot;
                    Player.DesiredRotation = R;
                    kc.bShouldRotate = false;
                }
                else rDestRotation.Yaw += I(fMouseDeltaX * CurrentSet.fRotSpeed);
            }
            else
            {
                rBossRotationOffset.Yaw += I(fMouseDeltaX * CurrentSet.fRotSpeed);
                if (rBossRotationOffset.Yaw > MaxBossAimRot) rBossRotationOffset.Yaw = MaxBossAimRot;
                else if (rBossRotationOffset.Yaw < -MaxBossAimRot) rBossRotationOffset.Yaw = -MaxBossAimRot;
            }
        }

        /// <summary>BaseCam.ApplyMouseYToDestPitch: the saved look-up ·dt, clamped, × fRotSpeed onto the destination pitch
        /// (normalised to ±32768, clamped to the set's fMinPitch..fMaxPitch), or the pawn's / the boss offset.</summary>
        public virtual void ApplyMouseYToDestPitch(float fTimeDelta, bool bApplyToBossOffset = false)
        {
            var kc = Player as KWHeroController;
            if (kc == null) return;
            fMouseDeltaY = kc.savedALookUp * fTimeDelta;
            if (fMouseDeltaY > CurrentSet.fMaxMouseDeltaY) fMouseDeltaY = CurrentSet.fMaxMouseDeltaY;
            else if (fMouseDeltaY < -CurrentSet.fMaxMouseDeltaY) fMouseDeltaY = -CurrentSet.fMaxMouseDeltaY;
            if (!bApplyToBossOffset)
            {
                if (bSyncRotationWithTarget && CamTarget.aAttachedTo == Player.Pawn && Player.Pawn is KWPawn kp && kp.bAllowPitch)
                {
                    var R = Player.DesiredRotation;
                    Player.Pawn.bRotateToDesired = true;
                    R.Pitch += I(kc.savedALookUp * CurrentSet.fRotSpeed * fTimeDelta);
                    Player.DesiredRotation = R;
                    kc.bShouldRotate = false;
                }
                else rDestRotation.Pitch += I(fMouseDeltaY * CurrentSet.fRotSpeed);
                rDestRotation.Pitch = rDestRotation.Pitch % 65535;
                if (rDestRotation.Pitch > 32768) rDestRotation.Pitch -= 65536;
                if (rDestRotation.Pitch > CurrentSet.fMaxPitch) rDestRotation.Pitch = I(CurrentSet.fMaxPitch);
                else if (rDestRotation.Pitch < CurrentSet.fMinPitch) rDestRotation.Pitch = I(CurrentSet.fMinPitch);
            }
            else
            {
                rBossRotationOffset.Pitch += I(fMouseDeltaY * CurrentSet.fRotSpeed);
                if (rBossRotationOffset.Pitch > MaxBossAimRot) rBossRotationOffset.Pitch = MaxBossAimRot;
                else if (rBossRotationOffset.Pitch < -MaxBossAimRot) rBossRotationOffset.Pitch = -MaxBossAimRot;
            }
        }

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        public virtual Rotator rotNormalize(Rotator OldRot) => new Rotator(OldRot.Pitch & 65535, OldRot.Yaw & 65535, OldRot.Roll & 65535);

        /// <summary>BaseCam.SetDestRotation: Normalize (each axis to −32768..32767).</summary>
        public virtual void SetDestRotation(Rotator newRot) { rDestRotation = NormalizeRot(newRot); }

        /// <summary>Core.Object.Normalize (native): each component wrapped to −32768..32767.</summary>
        static Rotator NormalizeRot(Rotator r)
        {
            static int N(int a) { a &= 0xffff; return a > 32767 ? a - 65536 : a; }
            return new Rotator(N(r.Pitch), N(r.Yaw), N(r.Roll));
        }

        /// <summary>
        /// BaseCam.UpdateRotation (global): the rotation step; synced to the target (yaw, or all with roll ×
        /// fCameraRollModifier); the current rotation eases toward the destination by min(1, fRotTightness·dt) of the
        /// shortest difference; vForward; SetFinalRotation when this mode updates the rotation.
        /// </summary>
        public virtual void Global_UpdateRotation(float fTimeDelta)
        {
            rDestRotation += Scale(rRotationStep, fTimeDelta);
            if (bSyncRotationWithTarget)
            {
                if (CamTarget.aAttachedTo is Pawn p && !p.bRollToDesired)
                {
                    rDestRotation.Pitch += I(rRotationStep.Pitch * fTimeDelta);
                    rDestRotation.Yaw = CamTarget.Rotation.Yaw;
                }
                else
                {
                    rDestRotation = CamTarget.Rotation;
                    if (rDestRotation.Roll > 32768) rDestRotation.Roll -= 65536;
                    rDestRotation.Roll = I(rDestRotation.Roll * fCameraRollModifier);
                }
            }
            float fTravelScalar = CurrentSet.fRotTightness > 0f ? Math.Min(1f, CurrentSet.fRotTightness * fTimeDelta) : 1f;
            rCurrRotation += Scale(KWHeroController.RotationDiff(rDestRotation, rCurrRotation), fTravelScalar);
            vForward = Normal(rCurrRotation.Vector());
            if (bUpdateRot()) SetFinalRotation(rCurrRotation);
        }

        /// <summary>BaseCam.SetFinalRotation: plus the one-tick extra rotation; DesiredRotation and Rotation.</summary>
        public virtual void SetFinalRotation(Rotator R)
        {
            R += rExtraRotation;
            rExtraRotation = Rotator.Zero;
            DesiredRotation = R;
            SetRotation(R);
        }

        /// <summary>BaseCam.GetFinalLoc: blended from the transition start (EaseBetween), plus the shake offset.</summary>
        public virtual Vector GetFinalLoc()
        {
            var v = bTransitioning ? vOrigPos + (Location - vOrigPos) * EaseBetween(fTimeSinceTransfer / fTimeForTransfer) : Location;
            return v + ShakeOffset;
        }

        /// <summary>BaseCam.GetFinalRot: blended from the transition start, plus the shake rotation.</summary>
        public virtual Rotator GetFinalRot()
        {
            var r = bTransitioning ? rOrigRot + Scale(KWHeroController.RotationDiff(Rotation, rOrigRot), EaseBetween(fTimeSinceTransfer / fTimeForTransfer)) : Rotation;
            return r + ShakeRotOffset;
        }

        /// <summary>
        /// BaseCam.UpdatePosition (global): behind the target at the current distance along the current rotation (when
        /// synced), world collision unless skipped, plus the shake offset; the current position eases per axis by
        /// min(1, fMoveTightness·dt) (0 → snap); SetLocation when this mode moves the camera; the target is hidden
        /// while the camera is inside its cylinder (bHideTargetActorIfInside).
        /// </summary>
        public virtual void Global_UpdatePosition(float fTimeDelta, bool bSkipWorldCheck)
        {
            if (CamTarget == null) return;
            if (bSyncPositionWithTarget) vDestPosition = CamTarget.Location + Rot(new Vector(-fCurrLookAtDistance, 0f, 0f), rCurrRotation);
            if (!bSkipWorldCheck) CheckCollisionWithWorld(fTimeDelta);
            vDestPosition += ShakeOffset;
            var V = vDestPosition - vCurrPosition;
            var t = new Vector(Math.Min(1f, CurrentSet.fMoveTightness.X * fTimeDelta), Math.Min(1f, CurrentSet.fMoveTightness.Y * fTimeDelta), Math.Min(1f, CurrentSet.fMoveTightness.Z * fTimeDelta));
            if (t.X <= 0f) t.X = 1f;
            if (t.Y <= 0f) t.Y = 1f;
            if (t.Z <= 0f) t.Z = 1f;
            vCurrPosition += V * t;
            if (bUpdateLoc()) SetLocation(vCurrPosition);
            var att = CamTarget.aAttachedTo;
            // FB1210 C4 (co-op, not the original): a partner hidden for the leader's cut scene stays hidden (his own camera
            // would show him again every tick).
            if (bHideTargetActorIfInside && att != null && !(att is KWPawn kp && kp.CoopSceneHidden))
            {
                att.bHidden = VSize2D(Location - att.Location) < att.CollisionRadius && Math.Abs(Location.Z - att.Location.Z) < att.CollisionHeight;
            }
            vCurrPosition = Location;
        }

        /// <summary>
        /// BaseCam.bShouldBlock: the level, terrain and world geometry (not fading for the camera) block; other actors
        /// block when bBlocksCamera (a CameraBlockingVolume not around the target); non-blocking colliding actors block
        /// when the desired location is inside their render sphere.
        /// </summary>
        public virtual bool bShouldBlock(Actor HitActor, Vector desiredLocation = default)
        {
            if (HitActor == null) return false;
            if (HitActor.IsA("LevelInfo") || HitActor.IsA("TerrainInfo") || (HitActor.bWorldGeometry && !HitActor.bChangeOpacityForCamera)) return true;
            if (!HitActor.bBlocksCamera)
            {
                if (desiredLocation != Vector.Zero && !HitActor.bHidden && !HitActor.IsA("Info")
                    && (HitActor.bBlockActors || HitActor.bBlockPlayers || HitActor.IsA("GenericColObj")) && !HitActor.bChangeOpacityForCamera)
                {
                    var diff = desiredLocation - HitActor.Location;
                    if (VSize(diff) <= HitActor.GetRenderBoundingSphere().W) return true;
                }
                return false;
            }
            if (HitActor is CameraBlockingVolume cbv && cbv.Encompasses(CamTarget.Location)) return false;
            return true;
        }

        /// <summary>
        /// BaseCam.CheckCollisionWithWorld: the look-at point (pulled back from world geometry between the pawn and an
        /// offset target); from the look-at point back past the camera, the first blocking actor (not the owner) puts
        /// the camera in front of it (cushion DESIRED_DIST_FROM_WALL) when that is closer than the current distance.
        /// </summary>
        public virtual bool CheckCollisionWithWorld(float fTimeDelta = 0f)
        {
            var LookAtPoint = CamTarget.Location;
            var att = CamTarget.aAttachedTo;
            if (att != null && (CamTarget.VOffset.X != 0f || CamTarget.VOffset.Y != 0f || CamTarget.VOffset.Z != 0f))
            {
                var hit = Trace(out var HitLocation, out _, CamTarget.vDestLocation, att.Location, false);
                if (hit != null && (hit.bWorldGeometry || hit == Level))
                {
                    LookAtPoint = HitLocation + Normal(att.Location - HitLocation) * 15f;
                    CamTarget.SetLocation(LookAtPoint);
                }
            }
            var vLookDir = Normal(LookAtPoint - vDestPosition);
            var vCusionFromWorld = vLookDir * DESIRED_DIST_FROM_WALL;
            var LookFromPoint = vDestPosition - vCusionFromWorld;
            foreach (var h in TraceActors(LookFromPoint + Normal(LookFromPoint - LookAtPoint) * 100f, LookAtPoint))
            {
                if (h.Actor == Owner) continue;
                if (bShouldBlock(h.Actor, LookFromPoint))
                {
                    var vTemp = h.Location + vCusionFromWorld;
                    float dist = VSize(vTemp - LookAtPoint);
                    if (dist < fCurrLookAtDistance)
                    {
                        vDestPosition = vTemp;
                        fDestLookAtDistance = VSize(vDestPosition - LookAtPoint);
                        if (fDestLookAtDistance < fCurrLookAtDistance) fCurrLookAtDistance = fDestLookAtDistance;
                    }
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------
        // Shakes

        public virtual void ShakeView(float shaketime, float RollMag, Vector OffsetMag, float RollRate, Vector OffsetRate, float OffsetTime)
        {
            // BaseCam.ShakeView → ClientShake with a zero roll vector (the roll arguments are unused by the script).
            MaxShakeRoll = 0f;
            ShakeRollTime = 0f;
            ShakeRollRate = 0f;
            ShakeOffsetTime = new Vector(OffsetTime, OffsetTime, OffsetTime);
            MaxShakeOffset = OffsetMag;
            ShakeOffsetRate = OffsetRate;
        }

        /// <summary>BaseCam.CheckShake: bounce the offset at ±MaxOffset (×−0.75 each time) while time remains, else stop.</summary>
        public virtual void CheckShake(ref float MaxOffset, ref float offset, ref float rate, ref float Time)
        {
            if (Time > 0f)
            {
                if ((MaxOffset - offset > 0f && MaxOffset > 0f) || (MaxOffset - offset < 0f && MaxOffset < 0f)) return;
                offset = MaxOffset;
                MaxOffset *= -0.75f;
                rate *= -1f;
            }
            else { MaxOffset = 0f; offset = 0f; rate = 0f; }
        }

        public virtual void SimpleShakeView(float shaketime, float mag, float DecayTime = 0f)
        {
            SimpleShakeTotalTime = shaketime;
            SimpleShakeTime = shaketime;
            SimpleShakeMag = mag;
            SimpleShakeDecayTime = DecayTime;
        }

        /// <summary>BaseCam.ViewShake: offset shake, roll shake, the simple random shake (RandRange draws) and the train
        /// sway (bDoTrainShake: FRand/RandRange draws) into ShakeOffset/ShakeRotOffset.</summary>
        public virtual void ViewShake(float DeltaTime)
        {
            ShakeRotOffset = Rotator.Zero;
            ShakeRollTime -= DeltaTime;
            ShakeOffsetTime -= new Vector(1f, 1f, 1f) * DeltaTime;
            if (ShakeOffsetRate != Vector.Zero)
            {
                ShakeOffset.X += DeltaTime * ShakeOffsetRate.X;
                CheckShake(ref MaxShakeOffset.X, ref ShakeOffset.X, ref ShakeOffsetRate.X, ref ShakeOffsetTime.X);
                ShakeOffset.Y += DeltaTime * ShakeOffsetRate.Y;
                CheckShake(ref MaxShakeOffset.Y, ref ShakeOffset.Y, ref ShakeOffsetRate.Y, ref ShakeOffsetTime.Y);
                ShakeOffset.Z += DeltaTime * ShakeOffsetRate.Z;
                CheckShake(ref MaxShakeOffset.Z, ref ShakeOffset.Z, ref ShakeOffsetRate.Z, ref ShakeOffsetTime.Z);
            }
            if (ShakeRollRate != 0f)
            {
                int roll = (0 + I(ShakeRollRate * DeltaTime)) & 65535;
                if (roll > 32768) roll -= 65536;
                float FRoll = roll;
                CheckShake(ref MaxShakeRoll, ref FRoll, ref ShakeRollRate, ref ShakeRollTime);
                ShakeRotOffset.Roll = I(FRoll);
            }
            if (SimpleShakeTime > 0f)
            {
                SimpleShakeTime -= DeltaTime;
                if (SimpleShakeTime <= 0f)
                {
                    SimpleShakeTime = 0f;
                    if (SimpleShakeDecayTime > 0f) SimpleShakeView(SimpleShakeDecayTime, SimpleShakeMag, 0f);
                }
                if (SimpleShakeTime > 0f)
                {
                    float FRoll = SimpleShakeDecayTime > 0f ? SimpleShakeMag : SimpleShakeTime / SimpleShakeTotalTime * SimpleShakeMag;
                    ShakeRotOffset.Yaw += I(RandRange(-FRoll, FRoll));
                    ShakeRotOffset.Pitch += I(RandRange(-FRoll, FRoll));
                    ShakeRotOffset.Roll += I(RandRange(-FRoll, FRoll));
                }
            }
            if (!bDoTrainShake) return;
            fTrainRollVel += -fTrainRoll * 50f * DeltaTime;
            if (FRand() < DeltaTime * 1f)
            {
                if ((FRand() < 0.5f && fTrainRollVel >= 1500f * fTrainOverallMag) || fTrainRollVel > 1500f * fTrainOverallMag)
                    fTrainRollVel -= RandRange(700f, 900f) * fTrainOverallMag;
                else
                    fTrainRollVel += RandRange(700f, 900f) * fTrainOverallMag;
                if (FRand() < 0.2f) fTrainRollVel *= 1.5f;
            }
            fTrainRollVel -= fTrainRollVel * 0.9f * DeltaTime;
            fTrainRoll += Math.Max(-200f, Math.Min(200f, fTrainRollVel * DeltaTime));
            float f = Math.Abs(RotDir(0, Rotation.Yaw));
            if (f > 32768 / 2) f = 32768f - f;
            f /= 32768 / 2;
            f = 1f - f;
            float P = Math.Abs(RotDir(0, Rotation.Pitch));
            P /= 32768;
            ShakeRotOffset.Roll += I(fTrainRoll * f * (1f - P));
            ShakeRotOffset.Pitch += I(2f * fTrainRoll * (1f - f));
            ShakeRotOffset.Yaw += I(fTrainRoll * f * (1f - P));
        }

        static int RotDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        /// <summary>Core.Object.EaseBetween (KW script): 2t² to ½, then 1 − 2(1−t)², clamped to 0..1.</summary>
        internal static float EaseBetween(float t)
        {
            if (t <= 0f) return 0f;
            if (t < 0.5f) return 2f * t * t;
            if (t < 1f) return 1f - 2f * (1f - t) * (1f - t);
            return 1f;
        }

        // ------------------------------------------------------------------------------------------------
        // States

        public partial class StateStartup
        {
            /// <summary>StateStartup.BeginState: InitTarget(Level.PlayerHeroActor, 0, reset) — co-op: this camera's hero.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.InitTarget(self.HeroForCamera(), 0f, true);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>StateStartup code: Begin: SetLocation(CamTarget.Location).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                if (pc == 0 && self.CamTarget != null) self.SetLocation(self.CamTarget.Location);
                return Stop;
            }
        }

        public partial class StateStandardCam
        {
            /// <summary>StateStandardCam.BeginState: PHYS_None.</summary>
            public override void BeginState(Actor a) { ((BaseCam)a).SetPhysics(EPhysics.PHYS_None); }

            /// <summary>StateStandardCam.EndState: remember the current rotation and position.</summary>
            public override void EndState(Actor a)
            {
                var self = (BaseCam)a;
                self.rSavedRotation = self.rCurrRotation;
                self.vSavedPosition = self.vCurrPosition;
            }

            /// <summary>StateStandardCam.ApplyInput: Global.ApplyInput, then the player's turn and look input.</summary>
            public override void ApplyInput(BaseCam self, float fTimeDelta)
            {
                self.Global_ApplyInput(fTimeDelta);
                // H3.9 T10, not the original (modern controls): the view rotation straight from the raw mouse/stick.
                if (self.Player is KWHeroController mk && mk.ModernActive) { mk.ModernCamRotation(self, fTimeDelta); return; }
                self.ApplyMouseXToDestYaw(fTimeDelta);
                self.ApplyMouseYToDestPitch(fTimeDelta);
            }

            /// <summary>
            /// StateStandardCam.Tick: Global.Tick; outside a transition the camera retargets to the leader (co-op: its
            /// hero) and applies the input unless its rotation follows the target; the controller's snap rotation; then
            /// distance, rotation and position.
            /// </summary>
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (BaseCam)a;
                self.Global_Tick(fTimeDelta);
                if (!self.bTransitioning)
                {
                    var hero = self.HeroForCamera();
                    if (self.GetCurrentTargetActor() != hero) self.SetTargetActor(hero);
                    if (!self.bSyncRotationWithTarget) self.ApplyInput(fTimeDelta);
                }
                // H3.9 T10, not the original (modern controls): no snap or lock-cone pull on the player's own view.
                if (self.Player is KWHeroController kc && !kc.ModernActive) self.SetDestRotation(kc.GetSnapRotation(self.rDestRotation, fTimeDelta));
                self.UpdateDistance(fTimeDelta);
                self.UpdateRotation(fTimeDelta);
                self.UpdatePosition(fTimeDelta, !self.bDoWorldCollisionCheck);
            }
        }

        public partial class StateTransition
        {
            /// <summary>StateTransition.BeginState: PHYS_None; the camera's controller stops turning; the player's
            /// controller does not rotate; a timed blend from the current place starts.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.SetPhysics(EPhysics.PHYS_None);
                if (self.Controller != null) { self.Controller.bRotateToDesired = false; self.Controller.Focus = null; }
                self.CamSetTransition = self.CamSetStandard;
                if (self.Player is KWHeroController kc) kc.bShouldRotate = false;
                self.bTransitioning = true;
                self.SetPosition(self.Location);
                self.vOrigPos = self.Location;
                self.rOrigRot = self.Rotation;
                self.fTimeSinceTransfer = 0f;
            }

            /// <summary>StateTransition.EndState: the controller rotates again; the target leaves its cut-scene state.</summary>
            public override void EndState(Actor a)
            {
                var self = (BaseCam)a;
                if (self.Player is KWHeroController kc) kc.bShouldRotate = true;
                self.CamTarget.PostCutUnPossess();
            }

            public override bool bUpdateRot(BaseCam self) => false;
            public override bool bUpdateLoc(BaseCam self) => false;

            /// <summary>StateTransition.Tick: blend location and rotation from the start to the destination by
            /// EaseBetween; at the end: Standard mode and the controller's transferedTo.</summary>
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (BaseCam)a;
                self.Global_Tick(fTimeDelta);
                if (self.Player is KWHeroController kc) self.SetDestRotation(kc.GetSnapRotation(self.rDestRotation, fTimeDelta));
                self.UpdateDistance(fTimeDelta);
                self.UpdateRotation(fTimeDelta);
                self.UpdatePosition(fTimeDelta);
                float e = EaseBetween(self.fTimeSinceTransfer / self.fTimeForTransfer);
                self.SetLocation(self.vOrigPos + (self.vDestPosition - self.vOrigPos) * e);
                self.SetRotation(self.rOrigRot + Scale(KWHeroController.RotationDiff(self.rDestRotation, self.rOrigRot), e));
                self.fTimeSinceTransfer += fTimeDelta;
                if (self.fTimeSinceTransfer >= self.fTimeForTransfer)
                {
                    // StateTransition.cutBypass
                    self.SetModeByString("Standard");
                    (self.Player as KWHeroController)?.transferedTo(self.CamTarget.aAttachedTo as Pawn);
                }
            }
        }
    }

    /// <summary>Hand port of kwGame.BaseCamTarget (work/hp3/src/kwGame/BaseCamTarget.uc) — H3.2: the point the BaseCam
    /// looks at, fixed to an actor by an offset (relative to its rotation by default).</summary>
    public partial class BaseCamTarget
    {
        public virtual bool IsAttached() => aAttachedTo != null;
        public virtual void SetOffset(Vector V) { VOffset = V; UpdateOrientation(); }
        public virtual void SetXOffset(float X) { VOffset.X = X; UpdateOrientation(); }
        public virtual void SetYOffset(float Y) { VOffset.Y = Y; UpdateOrientation(); }
        public virtual void SetZOffset(float Z) { VOffset.Z = Z; UpdateOrientation(); }
        public virtual void SetROffset(Rotator R) { rOffset = R; UpdateOrientation(); }
        public virtual void SetPitchOffset(int Pitch) { rOffset.Pitch = Pitch; UpdateOrientation(); }

        /// <summary>BaseCamTarget.PreBeginPlay: Super; no collision.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(false, false, false);
        }

        /// <summary>BaseCamTarget.SetAttachedTo: attach (owner = the actor), place at its location + offset.</summary>
        public virtual void SetAttachedTo(Actor A)
        {
            aAttachedTo = A;
            if (A == null) return;
            SetOwner(A);
            vDestLocation = bRelative ? aAttachedTo.Location + Rot(VOffset, aAttachedTo.Rotation + rOffset) : aAttachedTo.Location + VOffset;
            SetLocation(vDestLocation);
            UpdateOrientation();
        }

        public override void Global_PossessedBy(Controller C) { Controller = C; }
        public override void UnPossessed() { Controller = null; }
        public override void Global_SetMovementPhysics() { }

        public virtual void SetNewRotation(Rotator Rot)
        {
            DesiredRotation = new Rotator(Rot.Pitch & 65535, Rot.Yaw & 65535, Rot.Roll & 65535);
            SetRotation(DesiredRotation);
        }

        /// <summary>BaseCamTarget.Tick (event): PHYS_Rotating, UpdateOrientation.</summary>
        public override void Global_Tick(float fTimeDelta)
        {
            SetPhysics(EPhysics.PHYS_Rotating);
            UpdateOrientation();
        }

        /// <summary>
        /// BaseCamTarget.UpdateOrientation: rotation = the attached actor's + rOffset; location = its location +
        /// SavedPrePivot + the offset (turned by its rotation when bRelative). The old-mount bone-follow branch
        /// (MountFinish, GetBoneCoords) is not ported.
        /// </summary>
        public virtual void UpdateOrientation(float fTimeDelta = 0f, float TimeToTake = 0f)
        {
            if (aAttachedTo == null) return;
            var Delta = aAttachedTo.SavedPrePivot;
            if (IsAttached()) SetNewRotation(aAttachedTo.Rotation + rOffset);
            if (aAttachedTo is KWPawn kp && !kp.bUseNewMountCode && aAttachedTo.IsInState("MountFinish") && !kp.bMountFinished)
            {
                Unported.Call("kwGame.BaseCamTarget.UpdateOrientation(MountFinish)");
                return;
            }
            vDestLocation = bRelative ? aAttachedTo.Location + Delta + Rot(VOffset, aAttachedTo.Rotation + rOffset) : aAttachedTo.Location + Delta + VOffset;
            SetLocation(vDestLocation);
        }

        /// <summary>BaseCamTarget.PostCutUnPossess: Super, no state.</summary>
        public override void Global_PostCutUnPossess()
        {
            GotoState(Name.None);
        }
    }

    /// <summary>kwGame.KWGame functions the ported actors use (HP.Sim has no GameInfo actor for HP3 yet).</summary>
    public static partial class Hp3Game
    {
        /// <summary>
        /// kwGame.KWGame.GetHeroController: the PlayerHeroActor's KWHeroController, or the pending controller of the cut
        /// controller holding it (H3.3), else the first KWHeroController of the controller list (here: of the actor
        /// list, newest first as Level.ControllerList — AddController pushes at the head).
        /// </summary>
        public static KWHeroController GetHeroController(World w)
        {
            var hero = w.Level?.PlayerHeroActor;
            if (hero != null && hero.Controller is KWHeroController kc) return kc;
            if (hero != null && hero.Controller is KWCutController cc) return cc.PendingController as KWHeroController;
            for (int i = w.Actors.Count - 1; i >= 0; i--)
                if (w.Actors[i] is KWHeroController c && !c.bDeleteMe) return c;
            return null;
        }
    }
}
