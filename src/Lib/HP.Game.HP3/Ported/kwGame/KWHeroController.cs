using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// Hand port of kwGame.KWHeroController (work/hp3/src/kwGame/KWHeroController.uc) and kwGame.KWPlayerInput — H3.2.
    /// The HP3 player controller: the pawn moves along the axes of its BaseCam (bUseCameraAxesForPawnMove), the
    /// controller's rotation is the camera's (UpdateRotation), the pawn turns toward it (APawn::physicsRotation); the
    /// camera snaps its pitch while walking (GetSnapRotation, HPHeroController.bShouldSnapRotation); party switching
    /// (SwitchControlToPawn → KWPawn.SwitchControlToPawn → SwitchToPawn: possess the other hero, the camera follows).
    /// Ported: BeginPlay, makeCamera, UpdateRotation, rCameraRot/vCameraStart, snap rotation and the lock cone,
    /// PlayerTick, PlayerMove, Possess/UnPossess, SwitchControlToPawn/SCTP/SwitchToPawn, SetCameraActive,
    /// PlayerCalcView, NotifyJumpApex, WasKilledBy, bInCutScene (first part), the states PlayerWaiting,
    /// StateNoPawnMove, StateNoPawnMoveCanTurn, StateTransferPawn, PlayerWalking; KWPlayerInput.PlayerInput.
    /// Not ported (later chunks): the cursor (makeCursor, SelectCursor: spells H3.3), sliding/climbing/moving-in-circle
    /// states, telepits, saves (OnEnginePreFirstTick, SaveSlottedGame), menus, cheats/debug execs, opacity fading of
    /// actors between camera and pawn (bDoOpacityForCamera is false by default).
    /// </summary>
    public partial class KWHeroController
    {
        /// <summary>kwGame.KWHeroController.NotifyTouch (hp3content9): the global function is empty in the original (only
        /// the sliding states use it).</summary>
        public virtual void Global_NotifyTouch(Actor Other) { }

        // ------------------------------------------------------------------------------------------------
        // Input (kwGame.KWPlayerInput, "within KWHeroController")

        /// <summary>The slot's frame plus KW's arrow-key axes (var input float aArrowUp, aArrowRight).</summary>
        protected override void ReadInput(InputFrame f, float DeltaSeconds)
        {
            var dementorPlayer = Hp3Game.DementorPuzzleController(XLevel);
            if (dementorPlayer != null && dementorPlayer != this)
                f = new InputFrame { ExecCustom = f.ExecCustom & InputFrame.ExecModernControls };
            aArrowUp = f.aArrowUp;
            aArrowRight = f.aArrowRight;
            ModernReadInput(f, DeltaSeconds);   // H3.9 T10, not the original (modern controls): no-op with the setting off
            base.ReadInput(f, DeltaSeconds);
        }

        protected override void ClearCustomAxes() { aArrowUp = aArrowRight = 0f; }

        /// <summary>
        /// kwGame.KWPlayerInput.PlayerInput: as Engine.PlayerInput, plus the arrow keys (aArrowRight turns when
        /// ArrowKeysTurn, else strafes ×10; aArrowUp pitches when ArrowKeysPitch, else moves ×48), aLookUp/aTurn scaled by
        /// FOVScale·dt·100/180, InvertMouse() instead of bInvertMouse, and the saved axes the camera reads
        /// (savedATurn, savedALookUp, savedAUp, savedAForward, savedAStrafe).
        /// </summary>
        public override void PlayerInputEvent(float DeltaTime)
        {
            InputEdges();
            float FOVScale = DesiredFOV * 0.01111f;
            float MouseScale = MouseSensitivity * FOVScale;
            aMouseX = SmoothMouse(aMouseX * MouseScale, DeltaTime, ref bXAxis, 0);
            aMouseY = SmoothMouse(aMouseY * MouseScale, DeltaTime, ref bYAxis, 1);
            aMouseX = AccelerateMouse(aMouseX);
            aMouseY = AccelerateMouse(aMouseY);
            if (aArrowRight != 0f)
            {
                if (ArrowKeysTurn()) aTurn = aArrowRight;
                else aStrafe = aArrowRight * 10f;
            }
            if (aArrowUp != 0f)
            {
                if (ArrowKeysPitch()) aLookUp = aArrowUp;
                else aForward = aArrowUp * 48f;
            }
            aLookUp *= FOVScale * DeltaTime * 100f;
            aTurn *= FOVScale * DeltaTime * 180f;
            if (bStrafe != 0) aStrafe += aBaseX * 7.5f + aMouseX;
            else aTurn += aBaseX * FOVScale + aMouseX;
            aBaseX = 0f;
            if (bStrafe == 0 && (bAlwaysMouseLook || bLook != 0)) aLookUp += aMouseY;
            else aForward += aMouseY;
            if (InvertMouse()) aLookUp = -aLookUp;
            CenterViewFlags();
            if (bFreeLook != 0) { bKeyboardLook = true; aLookUp += 0.5f * aBaseY * FOVScale; }
            else aForward += aBaseY;
            aBaseY = 0f;
            savedATurn = aTurn;
            savedALookUp = aLookUp;
            savedAUp = aUp;
            savedAForward = aForward;
            savedAStrafe = aStrafe;
            HandleWalking();
        }

        /// <summary>kwGame.KWHeroController.ArrowKeysTurn / ArrowKeysPitch / InvertMouse.</summary>
        public virtual bool Global_ArrowKeysTurn() => bArrowKeysYaw;
        public virtual bool Global_ArrowKeysPitch() => bArrowKeysPitch;
        public virtual bool Global_InvertMouse() => bInvertMouse;

        // ------------------------------------------------------------------------------------------------
        // Start, camera

        /// <summary>
        /// kwGame.KWHeroController.BeginPlay: Super, no collision, makeCursor (not ported: H3.3), makeCamera, the first
        /// KWCursor in the level, fire edges cleared. (Software rendering never disables bDoOpacityForCamera here.)
        /// </summary>
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            SetCollision(false, false, false);
            makeCursor();
            makeCamera();
            KCursor = null;
            foreach (var a in XLevel.Actors) if (a is KWCursor kc && !kc.bDeleteMe) { KCursor = kc; break; }
            bLastPressedFire = false;
            bLastPressedAltFire = false;
        }

        /// <summary>kwGame.KWHeroController.makeCamera: spawn CameraClass owned by this controller; its Tag = the class default Tag.</summary>
        public virtual void makeCamera()
        {
            if (Camera == null) Camera = Spawn(CameraClass, this) as BaseCam;
            if (Camera != null) Camera.Tag = Hp3Game.DefaultTag(Camera.GetType());   // Camera.Tag = Camera.Class.default.Tag (H3.3: Spawn gives the class name)
        }


        /// <summary>
        /// kwGame.KWHeroController.UpdateRotation (global): with the BaseCam (bUseBaseCam, bShouldRotate) the
        /// controller takes the camera's rotation and location and desires that rotation (the pawn turns to it);
        /// without, a free view turned by savedATurn/savedALookUp that the pawn copies. Then the Engine
        /// interpolation/TurnAround branch, the pitch clamp (18000/49152), SetRotation; Turn180 / alternate pawn yaw.
        /// The `ViewRotation` local starts at zero in the camera-less branch, as in the script.
        /// </summary>
        public override void Global_UpdateRotation(float DeltaTime, float maxPitch)
        {
            Rotator ViewRotation = default;
            if (bUseBaseCam && bShouldRotate)
            {
                SetRotation(Camera.Rotation);
                SetLocation(Camera.Location);
                ViewRotation = Rotation;
                bRotateToDesired = true;
                DesiredRotation = ViewRotation;
            }
            else if (!bUseBaseCam)
            {
                ViewRotation.Yaw += UMath.Ftol(32f * DeltaTime * savedATurn);
                ViewRotation.Pitch += UMath.Ftol(32f * DeltaTime * savedALookUp);
                SetRotation(ViewRotation);
                bRotateToDesired = true;
                DesiredRotation = ViewRotation;
                Pawn.SetRotation(Rotation);
            }
            if (bInterpolating || (Pawn != null && Pawn.bInterpolating)) { ViewShake(DeltaTime); return; }
            if (bTurnToNearest != 0) { /* TurnTowardNearestEnemy: false in Engine */ }
            else if (bTurn180 != 0) TurnAround();
            else { TurnTarget = null; bSetTurnRot = false; }
            ViewRotation.Pitch = ViewRotation.Pitch & 65535;
            if (ViewRotation.Pitch > 18000 && ViewRotation.Pitch < 49152) ViewRotation.Pitch = aLookUp > 0f ? 18000 : 49152;
            SetRotation(ViewRotation);
            if (bTurn180 != 0) DesiredRotation.Yaw = TurnRot180.Yaw;
            else if (bTurnToAlternatePawnRot) DesiredRotation.Yaw = AlternatePawnRot;
        }

        /// <summary>kwGame.KWHeroController.vCameraStart: the camera's location (or the controller's).</summary>
        public virtual Vector vCameraStart() => bUseBaseCam ? Camera.Location : Location;

        /// <summary>kwGame.KWHeroController.rCameraRot: the camera's rotation (or the controller's), each axis &amp; 65535.</summary>
        public virtual Rotator rCameraRot()
        {
            var r = bUseBaseCam ? Camera.Rotation : Rotation;
            r.Yaw &= 65535; r.Pitch &= 65535; r.Roll &= 65535;
            return r;
        }

        /// <summary>kwGame.KWHeroController.bShouldSnapRotation: unless the pawn has CameraNoSnapRotation.</summary>
        public virtual bool Global_bShouldSnapRotation() => !KWPawn.CameraNoSnapRotation;

        /// <summary>kwGame.KWHeroController.RotationClamp.</summary>
        public virtual int RotationClamp(int Input, int Low, int High)
        {
            int diff_ab = RotationDir(Input, Low);
            int diff_ac = RotationDir(Input, High);
            if (diff_ab < 0 && diff_ac > 0) return Input;
            if (Math.Abs(diff_ab) < Math.Abs(diff_ac)) return Low;
            return High;
        }

        /// <summary>
        /// kwGame.KWHeroController.GetSnapRotation: while snapping, each non-zero rSnapRotation axis eases toward it at
        /// rSnapRotationSpeed·dt; with a rotation lock cone the rotation is clamped into it (or pulled at fRotLockSpeed /
        /// fRotLockTightness).
        /// </summary>
        public virtual Rotator Global_GetSnapRotation(Rotator DesiredRotation, float DeltaTime, bool bForce)
        {
            if (bShouldSnapRotation() || bForce)
            {
                if (rSnapRotation.Pitch != 0)
                    DesiredRotation.Pitch += UMath.Ftol((rSnapRotation.Pitch - DesiredRotation.Pitch) * rSnapRotationSpeed.Pitch * DeltaTime);
                if (rSnapRotation.Yaw != 0)
                    DesiredRotation.Yaw += UMath.Ftol((rSnapRotation.Yaw - DesiredRotation.Yaw) * rSnapRotationSpeed.Yaw * DeltaTime);
                if (rSnapRotation.Roll != 0)
                    DesiredRotation.Roll += UMath.Ftol((rSnapRotation.Roll - DesiredRotation.Roll) * rSnapRotationSpeed.Roll * DeltaTime);
            }
            if (bLockRotation)
            {
                var rDirToLock = RotationDiff(RotationToLock, DesiredRotation);
                float fSpeed = 0f;
                if (Math.Abs(rDirToLock.Yaw) <= RotationLockRange.Yaw && Math.Abs(rDirToLock.Pitch) <= RotationLockRange.Pitch && Math.Abs(rDirToLock.Roll) <= RotationLockRange.Roll)
                {
                    bNowLocked = true;
                    fSpeed = fRotLockTightness;
                }
                if (!bNowLocked) fSpeed = fRotLockSpeed;
                if (fSpeed <= 0f)
                {
                    DesiredRotation.Yaw = RotationClamp(DesiredRotation.Yaw, RotationToLock.Yaw - RotationLockRange.Yaw, RotationToLock.Yaw + RotationLockRange.Yaw);
                    DesiredRotation.Pitch = RotationClamp(DesiredRotation.Pitch, RotationToLock.Pitch - RotationLockRange.Pitch, RotationToLock.Pitch + RotationLockRange.Pitch);
                    DesiredRotation.Roll = RotationClamp(DesiredRotation.Roll, RotationToLock.Roll - RotationLockRange.Roll, RotationToLock.Roll + RotationLockRange.Roll);
                }
                else
                {
                    if (Math.Abs(rDirToLock.Yaw) > RotationLockRange.Yaw) DesiredRotation.Yaw = UMath.Ftol(DesiredRotation.Yaw + rDirToLock.Yaw * DeltaTime * fSpeed);
                    if (Math.Abs(rDirToLock.Pitch) > RotationLockRange.Pitch) DesiredRotation.Pitch = UMath.Ftol(DesiredRotation.Pitch + rDirToLock.Pitch * DeltaTime * fSpeed);
                    if (Math.Abs(rDirToLock.Roll) > RotationLockRange.Roll) DesiredRotation.Roll = UMath.Ftol(DesiredRotation.Roll + rDirToLock.Roll * DeltaTime * fSpeed);
                }
            }
            else bNowLocked = false;
            return DesiredRotation;
        }

        /// <summary>kwGame.KWHeroController.SetRotationLockCone.</summary>
        public virtual void SetRotationLockCone(bool bShouldLock, Rotator LockDirection, Rotator LockRange, float Speed = 0f, float tightness = 0f)
        {
            bLockRotation = bShouldLock;
            RotationToLock = LockDirection;
            RotationLockRange = LockRange;
            fRotLockSpeed = Speed;
            fRotLockTightness = tightness;
        }

        /// <summary>kwGame.KWHeroController.ShakeView / SimpleShakeView: forwarded to the BaseCam.</summary>
        public virtual void ShakeView(float shaketime, float RollMag, Vector OffsetMag, float RollRate, Vector OffsetRate, float OffsetTime)
        {
            if (bUseBaseCam) Camera.ShakeView(shaketime, RollMag, OffsetMag, RollRate, OffsetRate, OffsetTime);
        }

        public virtual void SimpleShakeView(float shaketime, float mag, float DecayTime = 0f)
        {
            if (bUseBaseCam) Camera.SimpleShakeView(shaketime, mag, DecayTime);
        }

        /// <summary>kwGame.KWHeroController.SetCameraActive (event): BaseCam on (last mode, view the pawn) or off (idle).</summary>
        public virtual void SetCameraActive(bool bActivate)
        {
            bUseBaseCam = bActivate;
            if (bActivate)
            {
                Camera.GotoLastCameraMode();
                ViewTarget = Pawn;
            }
            else
            {
                ViewTarget = this;
                Camera.SetModeByString("Idle");
            }
            bCameraFollowPlayer = false;
        }

        /// <summary>
        /// kwGame.KWHeroController.PlayerCalcView (event): once per tick the cursor update (not ported) and the BaseCam's
        /// final location/rotation (saved for repeated calls); the view actor is the camera. Without the BaseCam:
        /// the controller's own view (Engine's PlayerCalcView: not ported; the controller's location/rotation).
        /// </summary>
        public virtual void PlayerCalcView(ref Actor ViewActor, ref Vector CameraLocation, ref Rotator CameraRotation)
        {
            if (bViewUpdated != bTicked)
            {
                bViewUpdated = bTicked;
                if (bUseBaseCam)
                {
                    CameraLocation = Camera.GetFinalLoc();
                    CameraRotation = Camera.GetFinalRot();
                    savedViewRotation = CameraRotation;
                    savedViewLocation = CameraLocation;
                }
                else
                {
                    ViewActor = this; CameraLocation = Location; CameraRotation = Rotation;
                    return;
                }
            }
            else
            {
                CameraLocation = savedViewLocation;
                CameraRotation = savedViewRotation;
            }
            ViewActor = Camera;
        }

        // ------------------------------------------------------------------------------------------------
        // Possession and party switching

        /// <summary>kwGame.KWHeroController.Possess: Super (Engine.PlayerController.Possess), KWPawn = the pawn,
        /// makeCursor (not ported).</summary>
        public override void Global_Possess(Pawn NewPawn)
        {
            base.Global_Possess(NewPawn);
            KWPawn = Pawn as KWPawn;
            makeCursor();
            if (PlayerIndex > 0 && NewPawn?.Tag == Hp3Coop.GuestTag) Hp3Coop.RefreshHealthHud(XLevel);
        }

        /// <summary>kwGame.KWHeroController.UnPossess: Pawn.UnPossessed, saved moves cleared (none), Pawn = KWPawn = None
        /// (no state change, unlike Engine.PlayerController.UnPossess).</summary>
        public override void Global_UnPossess()
        {
            if (Pawn != null) Pawn.Ue2UnPossessed();
            Pawn = null;
            KWPawn = null;
        }

        /// <summary>kwGame.KWHeroController.transferedTo (event): empty (StateTransferPawn overrides it).</summary>
        public virtual void Global_transferedTo(Pawn NewTarget) { }

        /// <summary>kwGame.KWHeroController.SCTP (exec): SwitchControlToPawn.</summary>
        public virtual void SCTP(Name pawntag) => SwitchControlToPawn(pawntag);

        /// <summary>kwGame.KWHeroController.SwitchControlToPawn (exec): the first KWPawn tagged pawntag (DynamicActors)
        /// takes over through the current pawn's KWPawn.SwitchControlToPawn.</summary>
        public virtual void SwitchControlToPawn(Name pawntag)
        {
            foreach (var a in XLevel.Actors)
                if (a is KWPawn A && !A.bDeleteMe && !A.bStatic && A.Tag == pawntag) { KWPawn.SwitchControlToPawn("", A); break; }
        }

        /// <summary>
        /// kwGame.KWHeroController.SwitchToPawn: nextPawn/fTimeForTransfer; the new pawn's controller and this one let go;
        /// Possess(P); the camera transitions to P over fTime (InitTarget with its settings); DesiredRotation = its rotation.
        /// </summary>
        public virtual void SwitchToPawn(KWPawn P, float fTime = 0f)
        {
            if (P == null) return;
            nextPawn = P;
            fTimeForTransfer = fTime;
            if (P.Controller != null) P.Controller.UnPossess();
            UnPossess();
            Possess(P);
            Camera.InitTarget(P, fTime, true);
            DesiredRotation = Pawn.Rotation;
        }

        /// <summary>kwGame.KWHeroController.WasKilledBy: StateNoPawnMove.</summary>
        public virtual void WasKilledBy(Controller Other) { GotoState("StateNoPawnMove"); }

        /// <summary>kwGame.KWHeroController.NotifyJumpApex (event): the pawn's falling animation.</summary>
        public override void Global_NotifyJumpApex() { Pawn?.Ue2PlayFalling(); }

        /// <summary>kwGame.KWHeroController.bInCutScene: stasis or no pawn → true; with bCheckNonPlayerControlScenes the
        /// last triggered KWCutScene's bInCutScene (H3.7).</summary>
        public virtual bool bInCutScene(bool bCheckNonPlayerControlScenes = false)
        {
            if (bStasis || Pawn == null) return true;
            if (!bCheckNonPlayerControlScenes) return false;
            var cs = KWCutScene.GetLastTriggeredCutScene(XLevel);
            return cs != null && cs.bInCutScene;
        }

        /// <summary>kwGame.KWHeroController.CheckForCameraBlocking: fades actors between camera and pawn when
        /// bDoOpacityForCamera (default false; the fading itself is **not ported**).</summary>
        public virtual void CheckForCameraBlocking(float DeltaTime)
        {
            if (!bDoOpacityForCamera || Camera == null || Pawn == null) return;
            Unported.Call("kwGame.KWHeroController.CheckForCameraBlocking");
        }

        // ------------------------------------------------------------------------------------------------
        // Tick

        /// <summary>
        /// kwGame.KWHeroController.PlayerTick (event): no pawn → nothing; camera blocking; a pending jump becomes a
        /// double jump when the pawn can; fire press/release edges to the pawn (and the cursor); Super (PlayerInput,
        /// PlayerMove).
        /// </summary>
        public override void Global_PlayerTick(float DeltaTime)
        {
            if (Pawn == null) return;
            // H3.3: the cursor's line-of-sight update. **Not the original (placement):** KWHeroController.PlayerCalcView does
            // it once per tick (bViewUpdated != bTicked) when the view is computed; the simulation does not compute views,
            // so it runs here, before input, against the camera of the previous tick (as the original's view update).
            if (Cursor != null) Cursor.UpdateCursorPosition(false);
            CheckForCameraBlocking(DeltaTime);
            if (Pawn.Ue2CanDoubleJump() && bPressedJump) Pawn.Ue2DoDoubleJump(false);
            if (bFire == 1 && !bLastPressedFire) (Pawn as KWPawn)?.PressedFire();
            if (bFire == 0 && bLastPressedFire && Cursor != null && Pawn != null)
            {
                Cursor.ReleasedFire();
                (Pawn as KWPawn)?.ReleasedFire();
            }
            if (bAltFire == 0 && bLastPressedAltFire && Cursor != null && Pawn != null)
            {
                Cursor.ReleasedAltFire();
                (Pawn as KWPawn)?.ReleasedFire();
            }
            bLastPressedFire = bFire != 0;
            bLastPressedAltFire = bAltFire != 0;
            base.Global_PlayerTick(DeltaTime);
            ModernAfterPlayerTick();   // H3.9 T10, not the original (modern controls): no-op with the setting off
        }

        /// <summary>kwGame.KWHeroController.PlayerMove (global): bUpdatePosition = bMovePawn.</summary>
        public override void Global_PlayerMove(float DeltaTime) { bUpdatePosition = bMovePawn; }

        /// <summary>H3.2 (co-op, not the original): a leaving player's camera goes with its controller.</summary>
        public override void Ue2Leave()
        {
            var guest = Pawn != null && Pawn.Tag == Hp3Coop.GuestTag && !Pawn.bIsMainPlayer ? Pawn : null;
            Cursor?.Destroy();
            Cursor = null;
            Camera?.CamTarget?.Destroy();
            Camera?.Destroy();
            Camera = null;
            base.Ue2Leave();
            if (guest != null)
            {
                guest.Destroy();
                Hp3Coop.RefreshHealthHud(XLevel);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // States

        /// <summary>A state function of another state of this controller (UnrealScript `state B extends A` across what
        /// the scaffold could not model, see the generated comments): the node of <paramref name="state"/>.</summary>
        PlayerControllerState StateNodeOf(string state) => (PlayerControllerState)ClassStates.For(GetType()).Find(state);

        public partial class PlayerWaiting
        {
            /// <summary>state PlayerWaiting: PlayerTick and PlayerMove do nothing.</summary>
            public override void PlayerTick(PlayerController self, float DeltaTime) { }
            public override void PlayerMove(PlayerController self, float DeltaTime) { }
        }

        public partial class StateNoPawnMove
        {
            /// <summary>state StateNoPawnMove: no movement, no fire.</summary>
            public override void PlayerMove(PlayerController self, float DeltaTime) { }
            public override void Fire(PlayerController self, float F) { }
            public override void AltFire(PlayerController self, float F) { }
        }

        public partial class StateNoPawnMoveCanTurn
        {
            /// <summary>state StateNoPawnMoveCanTurn (extends PlayerWalking): the move axes are zeroed, then
            /// Super(PlayerController).PlayerMove — Engine.PlayerController.PlayerWalking.PlayerMove (turning only).</summary>
            public override void PlayerMove(PlayerController self, float DeltaTime)
            {
                self.aStrafe = 0f;
                self.aForward = 0f;
                ((KWHeroController)self).EnginePlayerWalking.PlayerMove(self, DeltaTime);
            }

            /// <summary>StateNoPawnMoveCanTurn.Jump: no jumping.</summary>
            public override void Jump(PlayerController self, float F) { }

            // Inherited from PlayerWalking (`extends PlayerWalking`, not modelled by the scaffold): forwarded.
            public override void ProcessMove(PlayerController self, float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot) =>
                ((KWHeroController)self).StateNodeOf("PlayerWalking").ProcessMove(self, DeltaTime, NewAccel, DoubleClickMove, DeltaRot);
            public override Rotator GetRotationForPawnMove(PlayerController self) =>
                ((KWHeroController)self).StateNodeOf("PlayerWalking").GetRotationForPawnMove(self);
            public override bool NotifyPhysicsVolumeChange(Controller self, PhysicsVolume NewVolume) =>
                ((KWHeroController)self).StateNodeOf("PlayerWalking").NotifyPhysicsVolumeChange(self, NewVolume);
            public override void BeginState(Actor self) => ((KWHeroController)self).EnginePlayerWalking.BeginState(self);
            public override void EndState(Actor self) => ((KWHeroController)self).EnginePlayerWalking.EndState(self);
        }

        /// <summary>Engine.PlayerController.PlayerWalking's node as seen from this class (Super(PlayerController) calls).</summary>
        internal PlayerControllerState EnginePlayerWalking
        {
            get
            {
                StateNode n = StateNodeOf("PlayerWalking");
                while (n != null && n.ActorClass != typeof(PlayerController)) n = n.Super;
                return (PlayerControllerState)n;
            }
        }

        public partial class StateTransferPawn
        {
            /// <summary>state StateTransferPawn (extends StateNoPawnMove) BeginState: Super, remember the start, let the
            /// pawn go, the camera transitions to nextPawn over 1 s.</summary>
            public override void BeginState(Actor a)
            {
                var self = (KWHeroController)a;
                base.BeginState(a);
                self.vTransferStart = self.Location;
                self.fTimeSinceStart = 0f;
                self.UnPossess();
                self.Camera.InitTarget(self.nextPawn, 1f);
            }

            public override void UpdateRotation(PlayerController self, float dtime, float maxPitch) { }
            public override void PlayerMove(PlayerController self, float dtime) { }
            // Inherited from StateNoPawnMove: no fire.
            public override void Fire(PlayerController self, float F) { }
            public override void AltFire(PlayerController self, float F) { }

            /// <summary>StateTransferPawn.transferedTo (event): possess nextPawn, PlayerWalking.</summary>
            public override void transferedTo(KWHeroController self, Pawn NewTarget)
            {
                self.Possess(self.nextPawn);
                self.GotoState("PlayerWalking");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>StateTransferPawn state code: Begin: Sleep(0.05); transferedTo(nextPawn).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWHeroController)a;
                switch (pc)
                {
                    case 0: self.Sleep(0.05f); return 100;
                    case 100: self.transferedTo(self.nextPawn); return Stop;
                }
                return Stop;
            }
        }

        public new partial class PlayerWalking
        {
            /// <summary>KWHeroController.PlayerWalking.GetRotationForPawnMove: the camera's rotation
            /// (bUseCameraAxesForPawnMove), else the pawn's.</summary>
            public override Rotator GetRotationForPawnMove(PlayerController self)
            {
                var c = (KWHeroController)self;
                return c.bUseCameraAxesForPawnMove ? c.rCameraRot() : c.Pawn.Rotation;
            }

            /// <summary>PlayerWalking.Jump (exec): Super.Jump.</summary>
            public override void Jump(PlayerController self, float F) => base.Jump(self, F);

            /// <summary>PlayerWalking.PlayerMove: Super(PlayerController).PlayerMove.</summary>
            public override void PlayerMove(PlayerController self, float dtime) => base.PlayerMove(self, dtime);

            /// <summary>
            /// PlayerWalking.NotifyPhysicsVolumeChange: water → the pawn's WaterMovementState; a SlidingVolume or ground
            /// friction below 1 (unless being telepitted) → PlayerSliding. (Swimming and sliding are not ported yet:
            /// the controller then stands still — H3.x.)
            /// </summary>
            public override bool NotifyPhysicsVolumeChange(Controller self, PhysicsVolume NewVolume)
            {
                var c = (KWHeroController)self;
                if (NewVolume.bWaterVolume) c.GotoState(c.Pawn.WaterMovementState);
                else if ((NewVolume.IsA("SlidingVolume") || NewVolume.GroundFriction < 1f) && !c.IsBeingTelepitted()) c.GotoState("PlayerSliding");
                return false;
            }
        }

        /// <summary>kwGame.KWHeroController.IsBeingTelepitted: any TelePit telepitting the player (TelePit: not ported).</summary>
        public virtual bool IsBeingTelepitted()
        {
            foreach (var a in XLevel.Actors)
                if (a is TelePit t && !t.bDeleteMe && t.IsTelepittingPlayer()) return true;
            return false;
        }

        // Core.Object (KW script) helpers.
        static int RotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        internal static Rotator RotationDiff(Rotator B, Rotator A) =>
            new Rotator(RotationDir(A.Pitch, B.Pitch), RotationDir(A.Yaw, B.Yaw), RotationDir(A.Roll, B.Roll));
    }
}
