using System;
using static HP.Sim.UScript;

namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.PlayerController (UE2, HP3 Engine.u; work/hp3/src/Engine/PlayerController.uc) — H3.2. A player slot's
    /// controller. Per tick APlayerController::Tick (Engine.dll!0x10437d30) runs, for a controller with a Player:
    /// UInput::ReadInput(dt) (axes × 20/dt, Engine.dll!0x1042bdf0), eventPlayerTick, ReadInput(-1) (axes cleared), then
    /// state code, timers and physics. Here the slot's <see cref="InputFrame"/> stands for UInput (the bindings of
    /// HP3 defuser.ini are applied by <see cref="InputMapping.ToKwUe2"/>).
    /// Ported: PlayerTick (PlayerInput.PlayerInput, PlayerMove), Engine.PlayerInput.PlayerInput (+ SmoothMouse,
    /// AccelerateMouse, CheckForDoubleClickMove), state PlayerWalking (PlayerMove, ProcessMove, BeginState, EndState,
    /// NotifyPhysicsVolumeChange), UpdateRotation, TurnAround, ViewShake/CheckShake, Jump, Possess, UnPossess, Restart,
    /// EnterStartState, HandleWalking. Not ported: replication (ReplicateMove/ServerMove/saved moves: a standalone game
    /// is ROLE_Authority, so PlayerMove calls ProcessMove), HUD, cheats, FindStairRotation (bLookUpStairs/bSnapToLevel
    /// are false), ViewFlash, the other movement states (swimming, flying, ladders, spidering, driving — H3.x).
    /// </summary>
    [Ue2]
    public partial class PlayerController : Controller
    {
        /// <summary>HP.Sim player slot (0–2), −1 when no player owns it (stands for Engine.PlayerController.Player).</summary>
        public int PlayerIndex = -1;

        // var input float / byte (PlayerController.uc)
        public float aBaseX, aBaseY, aBaseZ, aMouseX, aMouseY, aForward, aTurn, aStrafe, aUp, aLookUp;
        public byte bStrafe, bSnapLevel, bLook, bFreeLook, bTurn180, bTurnToNearest, bXAxis, bYAxis;
        // config/state bools (defaults: Engine.PlayerController defaultproperties, work/hp3/defaults_engine)
        public bool bLookUpStairs, bSnapToLevel, bAlwaysMouseLook = true, bKeyboardLook, bCenterView, bBehindView;
        public bool bPressedJump, bDoubleJump, bUpdatePosition, bUpdating, bSetTurnRot, bFreeCamera, bZeroRoll = true;
        /// <summary>Engine.PlayerController.DoubleClickDir (EDoubleClickDir: None, Left, Right, Forward, Back, Active, Done).</summary>
        public byte DoubleClickDir;
        public float DesiredFOV = 85f, DefaultFOV = 85f;
        /// <summary>Engine.PlayerController.FlashScale/FlashFog (H3.3): the view fade — scene brightness (X; default 1)
        /// and the colour added (KW cut-scene fades: kwGame.FadeViewDelegate). Presentation reads them.</summary>
        public Vector FlashScale = new Vector(1f, 1f, 1f), FlashFog;
        public int GroundPitch;
        public Rotator TurnRot180;
        public Pawn TurnTarget;
        public Actor ViewTarget;
        public float MaxShakeRoll, ShakeRollRate, ShakeRollTime;
        public Vector MaxShakeOffset, ShakeOffsetRate, ShakeOffset, ShakeOffsetTime;
        /// <summary>
        /// Kept for snapshots/presentation: the view rotation the H3.1b controller exposed. In UE2 the controller's own
        /// Rotation is the view rotation; this mirrors it after each PlayerTick (not an UnrealScript variable).
        /// </summary>
        public Rotator ViewRotation;

        // Engine.PlayerInput (an Object "within PlayerController"; its variables live here, one input object per
        // controller as in the original). Defaults: Engine.PlayerInput defaultproperties.
        public bool bWasForward, bWasBack, bWasLeft, bWasRight, bEdgeForward, bEdgeBack, bEdgeLeft, bEdgeRight;
        public bool bInvertMouse, bAdjustSampling = true;
        public byte MouseSmoothingMode = 1;
        public float MouseSmoothingStrength = 0.3f, MouseSensitivity = 3f, MouseSamplingTime = 0.008333f, MouseAccelThreshold = 100f;
        public float[] SmoothedMouse = new float[2], ZeroTime = new float[2], SamplingTime = new float[2], MaybeTime = new float[2];
        public float[] OldSamples = new float[4];
        public int[] MouseSamples = new int[2];
        public float DoubleClickTimer, DoubleClickTime = 0.25f;

        public PlayerController()
        {
            bIsPlayer = true;          // Engine.PlayerController.default.bIsPlayer
            bRotateToDesired = true;   // default bRotateToDesired
            FovAngle = 85f;
        }

        /// <summary>State base of Engine.PlayerController (H3.2): the functions KW/HP controllers override in states.</summary>
        [StateBase]
        public partial class PlayerControllerState : ControllerState
        {
            public virtual void PlayerTick(PlayerController self, float DeltaTime) { if (Super is PlayerControllerState s) s.PlayerTick(self, DeltaTime); else self.Global_PlayerTick(DeltaTime); }
            public virtual void PlayerMove(PlayerController self, float DeltaTime) { if (Super is PlayerControllerState s) s.PlayerMove(self, DeltaTime); else self.Global_PlayerMove(DeltaTime); }
            public virtual void ProcessMove(PlayerController self, float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot) { if (Super is PlayerControllerState s) s.ProcessMove(self, DeltaTime, NewAccel, DoubleClickMove, DeltaRot); else self.Global_ProcessMove(DeltaTime, NewAccel, DoubleClickMove, DeltaRot); }
            public virtual void UpdateRotation(PlayerController self, float DeltaTime, float maxPitch) { if (Super is PlayerControllerState s) s.UpdateRotation(self, DeltaTime, maxPitch); else self.Global_UpdateRotation(DeltaTime, maxPitch); }
            public virtual Rotator GetRotationForPawnMove(PlayerController self) { if (Super is PlayerControllerState s) return s.GetRotationForPawnMove(self); else return self.Global_GetRotationForPawnMove(); }
            public virtual void Jump(PlayerController self, float F) { if (Super is PlayerControllerState s) s.Jump(self, F); else self.Global_Jump(F); }
            public virtual void Fire(PlayerController self, float F) { if (Super is PlayerControllerState s) s.Fire(self, F); else self.Global_Fire(F); }
            public virtual void AltFire(PlayerController self, float F) { if (Super is PlayerControllerState s) s.AltFire(self, F); else self.Global_AltFire(F); }
        }
        PlayerControllerState PCS => (PlayerControllerState)StateNode;
        public void PlayerTick(float DeltaTime) => PCS.PlayerTick(this, DeltaTime);
        public void PlayerMove(float DeltaTime) => PCS.PlayerMove(this, DeltaTime);
        public void ProcessMove(float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot) => PCS.ProcessMove(this, DeltaTime, NewAccel, DoubleClickMove, DeltaRot);
        public void UpdateRotation(float DeltaTime, float maxPitch) => PCS.UpdateRotation(this, DeltaTime, maxPitch);
        public Rotator GetRotationForPawnMove() => PCS.GetRotationForPawnMove(this);
        public void Jump(float F = 0f) => PCS.Jump(this, F);
        public void Fire(float F = 0f) => PCS.Fire(this, F);
        public void AltFire(float F = 0f) => PCS.AltFire(this, F);

        /// <summary>Takes the player slot SimHost is spawning for (<see cref="World.PendingPlayerIndex"/>) before
        /// BeginPlay, as UE2's Player is linked before the controller's script runs; then Engine.Controller.PreBeginPlay.</summary>
        public override void Global_PreBeginPlay()
        {
            if (XLevel != null && XLevel.PendingPlayerIndex >= 0) PlayerIndex = XLevel.PendingPlayerIndex;
            base.Global_PreBeginPlay();
        }

        /// <summary>
        /// H3.2 (co-op, not the original): the slot's player leaves — the controller lets the pawn go and is destroyed.
        /// Game layers override it to tidy up their view actors (KWHeroController: its BaseCam).
        /// </summary>
        public virtual void Ue2Leave()
        {
            PlayerIndex = -1;
            if (Pawn != null) { Pawn.Acceleration = Vector.Zero; UnPossess(); }
            Destroy();
        }

        // ------------------------------------------------------------------------------------------------
        // APlayerController::Tick (the player part)

        internal override bool Ue2PlayerUpdate(float DeltaSeconds)
        {
            if (PlayerIndex < 0) return false;
            ReadInput(XLevel.GetInput(PlayerIndex), DeltaSeconds);
            PlayerTick(DeltaSeconds);
            // UInput::ReadInput(-1): every input axis is multiplied by 0 (scale 0 when DeltaSeconds == -1).
            aBaseX = aBaseY = aBaseZ = aMouseX = aMouseY = aForward = aTurn = aStrafe = aUp = aLookUp = 0f;
            ClearCustomAxes();
            ViewRotation = Rotation;
            return true;
        }

        /// <summary>Game-specific input axes (KW: aArrowUp, aArrowRight; HP: bFlap) cleared by ReadInput(-1). H3.2.</summary>
        protected virtual void ClearCustomAxes() { }

        /// <summary>
        /// UInput::ReadInput + the exec commands bound to keys: the slot's frame holds the axes already scaled by 20/dt
        /// (<see cref="InputMapping.ToKwUe2"/>); buttons are held bytes; Jump/Fire/AltFire execs run on the press edge
        /// (UInput::Process IST_Press, before PlayerTick, as the window messages are processed before the tick).
        /// </summary>
        protected virtual void ReadInput(InputFrame f, float DeltaSeconds)
        {
            aBaseX = f.aBaseX; aBaseY = f.aBaseY; aBaseZ = f.aBaseZ; aMouseX = f.aMouseX; aMouseY = f.aMouseY;
            aForward = f.aForward; aTurn = f.aTurn; aStrafe = f.aStrafe; aUp = f.aUp; aLookUp = f.aLookUp;
            bStrafe = f.bStrafe; bSnapLevel = f.bSnapLevel; bLook = f.bLook; bFreeLook = f.bFreeLook;
            bRun = f.bRun; bDuck = f.bDuck; bFire = f.bFire; bAltFire = f.bAltFire;
            // "Count bXAxis"/"Count bYAxis": number of mouse-move events this frame. **uncertain**: the device frame has
            // one accumulated count per tick, taken as one event when the mouse moved.
            bXAxis = (byte)(f.aMouseX != 0f ? 1 : 0);
            bYAxis = (byte)(f.aMouseY != 0f ? 1 : 0);
            if (f.ExecJump) Jump();
            if (f.ExecFire) Fire();
            if (f.ExecAltFire) AltFire();
        }

        /// <summary>
        /// Engine.PlayerController.PlayerTick: PlayerInput.PlayerInput(dt), ClientUpdatePosition when bUpdatePosition
        /// (network client only: not ported), PlayerMove(dt). Not ported: the precache timer.
        /// </summary>
        public virtual void Global_PlayerTick(float DeltaTime)
        {
            PlayerInputEvent(DeltaTime);
            PlayerMove(DeltaTime);
        }

        /// <summary>Engine.PlayerController.PlayerMove (global: empty).</summary>
        public virtual void Global_PlayerMove(float DeltaTime) { }

        /// <summary>Engine.PlayerController.ProcessMove (global): Pawn.Acceleration = NewAccel when there is a pawn.
        /// **uncertain**: the global body is short in the decompile (PlayerController.uc:1134) and is taken as this.</summary>
        public virtual void Global_ProcessMove(float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot)
        {
            if (Pawn != null) Pawn.Acceleration = NewAccel;
        }

        /// <summary>GetRotationForPawnMove: declared in Engine.PlayerController states only (global: empty).</summary>
        public virtual Rotator Global_GetRotationForPawnMove() => default;

        /// <summary>Engine.PlayerController.Jump (exec): bPressedJump = true (no pause handling: the game never pauses
        /// through the jump key in HP.Sim).</summary>
        public virtual void Global_Jump(float F) { bPressedJump = true; }

        /// <summary>Engine.PlayerController.Fire/AltFire (exec, weapon code): **not ported** (no weapons); KW/HP
        /// controllers override them.</summary>
        public virtual void Global_Fire(float F) { }
        public virtual void Global_AltFire(float F) { }

        // ------------------------------------------------------------------------------------------------
        // Engine.PlayerInput

        /// <summary>
        /// Engine.PlayerInput.PlayerInput (event, run by PlayerTick): edges, FOV-scaled mouse (SmoothMouse,
        /// AccelerateMouse), aLookUp/aTurn × FOVScale, strafe/turn from aBaseX, mouse look, view centring flags, aForward
        /// += aBaseY, HandleWalking. KW/HP controllers override it with KWPlayerInput/HPPlayerInput.
        /// </summary>
        public virtual void PlayerInputEvent(float DeltaTime)
        {
            InputEdges();
            float FOVScale = DesiredFOV * 0.01111f;
            float MouseScale = MouseSensitivity * FOVScale;
            aMouseX = SmoothMouse(aMouseX * MouseScale, DeltaTime, ref bXAxis, 0);
            aMouseY = SmoothMouse(aMouseY * MouseScale, DeltaTime, ref bYAxis, 1);
            aMouseX = AccelerateMouse(aMouseX);
            aMouseY = AccelerateMouse(aMouseY);
            aLookUp *= FOVScale;
            aTurn *= FOVScale;
            if (bStrafe != 0) aStrafe += aBaseX * 7.5f + aMouseX;
            else aTurn += aBaseX * FOVScale + aMouseX;
            aBaseX = 0f;
            if (bStrafe == 0 && (bAlwaysMouseLook || bLook != 0))
            {
                if (bInvertMouse) aLookUp -= aMouseY; else aLookUp += aMouseY;
            }
            else aForward += aMouseY;
            CenterViewFlags();
            if (bFreeLook != 0) { bKeyboardLook = true; aLookUp += 0.5f * aBaseY * FOVScale; }
            else aForward += aBaseY;
            aBaseY = 0f;
            HandleWalking();
        }

        /// <summary>PlayerInput.PlayerInput's first lines: direction edges for double-click detection.</summary>
        protected void InputEdges()
        {
            bEdgeForward = bWasForward ^ (aBaseY > 0f);
            bEdgeBack = bWasBack ^ (aBaseY < 0f);
            bEdgeLeft = bWasLeft ^ (aStrafe < 0f);
            bEdgeRight = bWasRight ^ (aStrafe > 0f);
            bWasForward = aBaseY > 0f;
            bWasBack = aBaseY < 0f;
            bWasLeft = aStrafe < 0f;
            bWasRight = aStrafe > 0f;
        }

        /// <summary>PlayerInput.PlayerInput: bSnapLevel / aLookUp / bSnapToLevel → bCenterView, bKeyboardLook.</summary>
        protected void CenterViewFlags()
        {
            if (bSnapLevel != 0) { bCenterView = true; bKeyboardLook = false; }
            else if (aLookUp != 0f) { bCenterView = false; bKeyboardLook = true; }
            else if (bSnapToLevel && !bAlwaysMouseLook) { bCenterView = true; bKeyboardLook = false; }
        }

        /// <summary>Engine.PlayerInput.AccelerateMouse.</summary>
        public float AccelerateMouse(float aMouse)
        {
            if (Abs(aMouse) == 0f) return 0f;
            float Accel = MouseAccelThreshold * MouseSensitivity;
            if (Abs(aMouse) < Accel)
            {
                if (Abs(aMouse) < 0.1f * Accel) aMouse *= 0.1f;
                else aMouse = aMouse * Abs(aMouse) / Accel;
            }
            return aMouse;
        }

        /// <summary>Engine.PlayerInput.SmoothMouse (MouseSmoothingMode 1 by default: sample-rate smoothing).</summary>
        public float SmoothMouse(float aMouse, float DeltaTime, ref byte SampleCount, int Index)
        {
            if (MouseSmoothingMode == 0) return aMouse;
            if (aMouse == 0f)
            {
                ZeroTime[Index] += DeltaTime;
                if (ZeroTime[Index] < MouseSamplingTime)
                {
                    SamplingTime[Index] += DeltaTime;
                    MaybeTime[Index] += DeltaTime;
                    aMouse = SmoothedMouse[Index];
                }
                else
                {
                    if (bAdjustSampling && MouseSamples[Index] > 9)
                    {
                        SamplingTime[Index] -= MaybeTime[Index];
                        MouseSamplingTime = 0.9f * MouseSamplingTime + 0.1f * SamplingTime[Index] / MouseSamples[Index];
                    }
                    SamplingTime[Index] = 0f;
                    SmoothedMouse[Index] = 0f;
                    MouseSamples[Index] = 0;
                }
            }
            else
            {
                MaybeTime[Index] = 0f;
                if (SmoothedMouse[Index] != 0f)
                {
                    MouseSamples[Index] += SampleCount;
                    if (DeltaTime > MouseSamplingTime * (SampleCount + 1)) SamplingTime[Index] += MouseSamplingTime * SampleCount;
                    else
                    {
                        SamplingTime[Index] += DeltaTime;
                        aMouse = aMouse * DeltaTime / (MouseSamplingTime * SampleCount);
                    }
                }
                else SamplingTime[Index] = 0.5f * MouseSamplingTime;
                SmoothedMouse[Index] = aMouse / SampleCount;
                ZeroTime[Index] = 0f;
            }
            SampleCount = 0;
            if (MouseSmoothingMode > 1)
            {
                if (aMouse == 0f)
                {
                    int sum = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        sum += UMath.Ftol((i + 1) * 0.1f);   // int += float (truncation: always 0 — as the script)
                        aMouse += sum * OldSamples[i];
                        OldSamples[i] = 0f;
                    }
                    OldSamples[3] = 0f;
                }
                else
                {
                    aMouse = 0.4f * aMouse;
                    OldSamples[3] = aMouse;
                    for (int i = 0; i < 3; i++)
                    {
                        aMouse += (i + 1) * 0.1f * OldSamples[i];
                        OldSamples[i] = OldSamples[i + 1];
                    }
                }
            }
            return aMouse;
        }

        /// <summary>Engine.PlayerInput.CheckForDoubleClickMove (EDoubleClickDir byte; 5 = Active, 6 = Done).</summary>
        public byte CheckForDoubleClickMove(float DeltaTime)
        {
            byte DoubleClickMove = DoubleClickDir == 5 ? (byte)5 : (byte)0;
            if (DoubleClickTime > 0f)
            {
                if (DoubleClickDir == 5)
                {
                    if (Pawn != null && Pawn.Physics == EPhysics.PHYS_Walking) { DoubleClickTimer = 0f; DoubleClickDir = 6; }
                }
                else if (DoubleClickDir != 6)
                {
                    byte OldDoubleClick = DoubleClickDir;
                    DoubleClickDir = 0;
                    if (bEdgeForward && bWasForward) DoubleClickDir = 3;
                    else if (bEdgeBack && bWasBack) DoubleClickDir = 4;
                    else if (bEdgeLeft && bWasLeft) DoubleClickDir = 1;
                    else if (bEdgeRight && bWasRight) DoubleClickDir = 2;
                    if (DoubleClickDir == 0) DoubleClickDir = OldDoubleClick;
                    else if (DoubleClickDir != OldDoubleClick) DoubleClickTimer = DoubleClickTime + 0.5f * DeltaTime;
                    else DoubleClickMove = DoubleClickDir;
                }
                if (DoubleClickDir == 6)
                {
                    DoubleClickTimer = Math.Min(DoubleClickTimer - DeltaTime, 0f);
                    if (DoubleClickTimer < -0.35f) { DoubleClickDir = 0; DoubleClickTimer = DoubleClickTime; }
                }
                else if (DoubleClickDir != 0 && DoubleClickDir != 5)
                {
                    DoubleClickTimer -= DeltaTime;
                    if (DoubleClickTimer < 0f) { DoubleClickDir = 0; DoubleClickTimer = DoubleClickTime; }
                }
            }
            return DoubleClickMove;
        }

        /// <summary>Engine.PlayerController.HandleWalking: Pawn.SetWalking(bRun and not in a WarpZoneInfo).</summary>
        public virtual void HandleWalking()
        {
            if (Pawn != null) Pawn.Ue2SetWalking(bRun != 0 && !(Region.Zone != null && Region.Zone.IsA("WarpZoneInfo")));
        }

        /// <summary>Engine.PlayerController.GetAdditionalPlayerAccel: zero.</summary>
        public virtual Vector GetAdditionalPlayerAccel(float dtime) => Vector.Zero;

        // ------------------------------------------------------------------------------------------------
        // Rotation

        /// <summary>
        /// Engine.PlayerController.UpdateRotation (global): unless interpolating — DesiredRotation = Rotation; turn by
        /// 32·dt·aTurn / aLookUp (or TurnAround / nearest enemy), pitch clamped to 18000/49152, SetRotation, ViewShake;
        /// the pawn faces the view (FaceRotation) when the controller does not rotate to desired. Not ported:
        /// TurnTowardNearestEnemy (returns false in Engine), ViewFlash.
        /// </summary>
        public virtual void Global_UpdateRotation(float DeltaTime, float maxPitch)
        {
            if (bInterpolating || (Pawn != null && Pawn.bInterpolating)) { ViewShake(DeltaTime); return; }
            var ViewRotation = Rotation;
            DesiredRotation = ViewRotation;
            if (bTurnToNearest != 0) { }
            else if (bTurn180 != 0) TurnAround();
            else
            {
                TurnTarget = null;
                bSetTurnRot = false;
                ViewRotation.Yaw += UMath.Ftol(32f * DeltaTime * aTurn);
                ViewRotation.Pitch += UMath.Ftol(32f * DeltaTime * aLookUp);
            }
            ViewRotation.Pitch = ViewRotation.Pitch & 65535;
            if (ViewRotation.Pitch > 18000 && ViewRotation.Pitch < 49152)
                ViewRotation.Pitch = aLookUp > 0f ? 18000 : 49152;
            SetRotation(ViewRotation);
            ViewShake(DeltaTime);
            var NewRotation = ViewRotation;
            NewRotation.Roll = Rotation.Roll;
            if (!bRotateToDesired && Pawn != null && (!bFreeCamera || !bBehindView)) Pawn.Ue2FaceRotation(NewRotation, DeltaTime);
        }

        /// <summary>Engine.PlayerController.TurnAround.</summary>
        public virtual void TurnAround()
        {
            if (!bSetTurnRot)
            {
                TurnRot180 = Rotation;
                TurnRot180.Yaw += 32768;
                bSetTurnRot = true;
            }
            DesiredRotation = TurnRot180;
            bRotateToDesired = DesiredRotation.Yaw != Rotation.Yaw;
        }

        /// <summary>Engine.PlayerController.ViewShake.</summary>
        public virtual void ViewShake(float DeltaTime)
        {
            if (ShakeOffsetRate != Vector.Zero)
            {
                ShakeOffset.X += DeltaTime * ShakeOffsetRate.X;
                CheckShake(ref MaxShakeOffset.X, ref ShakeOffset.X, ref ShakeOffsetRate.X, ref ShakeOffsetTime.X);
                ShakeOffset.Y += DeltaTime * ShakeOffsetRate.Y;
                CheckShake(ref MaxShakeOffset.Y, ref ShakeOffset.Y, ref ShakeOffsetRate.Y, ref ShakeOffsetTime.Y);
                ShakeOffset.Z += DeltaTime * ShakeOffsetRate.Z;
                CheckShake(ref MaxShakeOffset.Z, ref ShakeOffset.Z, ref ShakeOffsetRate.Z, ref ShakeOffsetTime.Z);
            }
            var ViewRotation = Rotation;
            if (ShakeRollRate != 0f)
            {
                ViewRotation.Roll = (ViewRotation.Roll & 65535) + UMath.Ftol(ShakeRollRate * DeltaTime) & 65535;
                if (ViewRotation.Roll > 32768) ViewRotation.Roll -= 65536;
                float FRoll = ViewRotation.Roll;
                CheckShake(ref MaxShakeRoll, ref FRoll, ref ShakeRollRate, ref ShakeRollTime);
                ViewRotation.Roll = UMath.Ftol(FRoll);
            }
            else if (bZeroRoll) ViewRotation.Roll = 0;
            SetRotation(ViewRotation);
        }

        /// <summary>Engine.PlayerController.CheckShake.</summary>
        public void CheckShake(ref float MaxOffset, ref float offset, ref float rate, ref float Time)
        {
            if (Abs(offset) < Abs(MaxOffset)) return;
            offset = MaxOffset;
            if (Time > 1f)
            {
                if (Time * Abs(MaxOffset / rate) <= 1f) MaxOffset = MaxOffset * (1f / Time - 1f);
                else MaxOffset *= -1f;
                Time -= 1f;
                rate *= -1f;
            }
            else { MaxOffset = 0f; offset = 0f; rate = 0f; }
        }

        // ------------------------------------------------------------------------------------------------
        // Possession

        /// <summary>
        /// Engine.PlayerController.Possess: SetRotation(aPawn.Rotation), aPawn.PossessedBy, Pawn = aPawn, bStasis cleared,
        /// CleanOutSavedMoves (nothing saved), Restart. Not ported: bOnlySpectator, handedness, replication info.
        /// </summary>
        public override void Global_Possess(Pawn aPawn)
        {
            if (aPawn == null) return;
            SetRotation(aPawn.Rotation);
            aPawn.Ue2PossessedBy(this);
            Pawn = aPawn;
            Pawn.bStasis = false;
            ViewRotation = Rotation;
            Restart();
        }

        /// <summary>Engine.PlayerController.UnPossess: SetLocation(Pawn.Location), Pawn.UnPossessed, view target back to
        /// self, Pawn = None, GotoState('Spectating') (not ported: no such state here — no state).</summary>
        public override void Global_UnPossess()
        {
            if (Pawn != null)
            {
                SetLocation(Pawn.Location);
                Pawn.Ue2UnPossessed();
                if (ViewTarget == Pawn) ViewTarget = this;
            }
            Pawn = null;
            GotoState("Spectating");
        }

        /// <summary>Engine.PlayerController.Restart: Super.Restart, EnterStartState, SetViewTarget(Pawn). Not ported:
        /// net time stamps, bBehindView = Pawn.PointOfView(), ClientRestart (client side).</summary>
        public override void Global_Restart()
        {
            base.Global_Restart();
            EnterStartState();
            ViewTarget = Pawn;
        }

        /// <summary>Engine.PlayerController.EnterStartState: the pawn's Water/LandMovementState; BeginState when already
        /// in it (UnrealScript calls the function directly), else GotoState.</summary>
        public virtual void EnterStartState()
        {
            if (Pawn == null) return;
            Name NewState = Pawn.PhysicsVolume != null && Pawn.PhysicsVolume.bWaterVolume ? Pawn.WaterMovementState : Pawn.LandMovementState;
            if (IsInState(NewState)) BeginState();
            else GotoState(NewState);
        }

        // ------------------------------------------------------------------------------------------------
        // state PlayerWalking

        /// <summary>state Engine.PlayerController.PlayerWalking (ignores Bump, SeePlayer, HearNoise: not dispatched here).</summary>
        [State]
        public partial class PlayerWalking : PlayerControllerState
        {
            /// <summary>PlayerWalking.NotifyPhysicsVolumeChange: water volume → the pawn's WaterMovementState.</summary>
            public override bool NotifyPhysicsVolumeChange(Controller self, PhysicsVolume NewVolume)
            {
                var pc = (PlayerController)self;
                if (NewVolume != null && NewVolume.bWaterVolume && pc.Pawn != null) pc.GotoState(pc.Pawn.WaterMovementState);
                return false;
            }

            /// <summary>
            /// PlayerWalking.ProcessMove: Pawn.Acceleration = NewAccel; double jump (bDoubleJump and CanDoubleJump) or
            /// DoJump_Player on bPressedJump; crouching from bDuck when not falling.
            /// </summary>
            public override void ProcessMove(PlayerController self, float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot)
            {
                var P = self.Pawn;
                if (P == null) return;
                P.Acceleration = NewAccel;
                if (self.bDoubleJump && (self.bUpdating || P.Ue2CanDoubleJump())) P.Ue2DoDoubleJump(self.bUpdating);
                else if (self.bPressedJump) P.Ue2DoJumpPlayer(self.bUpdating);
                if (P.Physics != EPhysics.PHYS_Falling)
                {
                    if (self.bDuck == 0) P.Ue2ShouldCrouch(false);
                    else if (P.bCanCrouch) P.Ue2ShouldCrouch(true);
                }
            }

            /// <summary>PlayerWalking.GetRotationForPawnMove: the pawn's rotation.</summary>
            public override Rotator GetRotationForPawnMove(PlayerController self) => self.Pawn.Rotation;

            /// <summary>
            /// PlayerWalking.PlayerMove: axes of GetRotationForPawnMove; NewAccel = aForward·X + aStrafe·Y (Z = 0, below
            /// 1 → zero) + GetAdditionalPlayerAccel; double-click; view pitch centring while walking (bCenterView);
            /// CheckBob; UpdateRotation; a jump the pawn cannot do now is kept; ProcessMove (authority).
            /// Not ported: FindStairRotation (bLookUpStairs/bSnapToLevel false by default).
            /// </summary>
            public override void PlayerMove(PlayerController self, float DeltaTime)
            {
                var P = self.Pawn;
                if (P == null) return;
                GetAxes(self.GetRotationForPawnMove(), out var X, out var Y, out _);
                var NewAccel = X * self.aForward + Y * self.aStrafe;
                NewAccel.Z = 0f;
                if (VSize(NewAccel) < 1f) NewAccel = Vector.Zero;
                byte DoubleClickMove = self.CheckForDoubleClickMove(DeltaTime);
                NewAccel += self.GetAdditionalPlayerAccel(DeltaTime);
                self.GroundPitch = 0;
                var ViewRotation = self.Rotation;
                if (P.Physics == EPhysics.PHYS_Walking)
                {
                    if (self.bLook == 0 && ((P.Acceleration != Vector.Zero && self.bSnapToLevel) || !self.bKeyboardLook))
                    {
                        if (self.bLookUpStairs || self.bSnapToLevel) { /* FindStairRotation: not ported */ }
                        else if (self.bCenterView) CenterPitch(ref ViewRotation, DeltaTime);
                    }
                }
                else if (!self.bKeyboardLook && self.bLook == 0 && self.bCenterView) CenterPitch(ref ViewRotation, DeltaTime);
                P.Ue2CheckBob(DeltaTime, Y);
                self.SetRotation(ViewRotation);
                var OldRotation = self.Rotation;
                self.UpdateRotation(DeltaTime, 1f);
                self.bDoubleJump = false;
                bool bSaveJump;
                if (self.bPressedJump && P.Ue2CannotJumpNow()) { bSaveJump = true; self.bPressedJump = false; }
                else bSaveJump = false;
                self.ProcessMove(DeltaTime, NewAccel, DoubleClickMove, OldRotation - self.Rotation);
                self.bPressedJump = bSaveJump;
            }

            static void CenterPitch(ref Rotator ViewRotation, float DeltaTime)
            {
                ViewRotation.Pitch = ViewRotation.Pitch & 65535;
                if (ViewRotation.Pitch > 32768) ViewRotation.Pitch -= 65536;
                ViewRotation.Pitch = UMath.Ftol(ViewRotation.Pitch * (1f - 12f * Math.Min(0.0833f, DeltaTime)));
                if (Math.Abs(ViewRotation.Pitch) < 200) ViewRotation.Pitch = 0;
            }

            /// <summary>PlayerWalking.BeginState: double-click and jump cleared; the pawn stands up and walks unless
            /// falling or in Karma. Not ported: SetMesh (meshes are presentation).</summary>
            public override void BeginState(Actor a)
            {
                var self = (PlayerController)a;
                self.DoubleClickDir = 0;
                self.bPressedJump = false;
                self.GroundPitch = 0;
                var P = self.Pawn;
                if (P != null)
                {
                    P.Ue2ShouldCrouch(false);
                    // PHYS_Karma (UE2 13) is not in HP.Sim's EPhysics (no Karma pawns are possessed).
                    if (P.Physics != EPhysics.PHYS_Falling) P.SetPhysicsUe2(EPhysics.PHYS_Walking, null, new Vector(0f, 0f, 1f));
                }
            }

            /// <summary>PlayerWalking.EndState: GroundPitch = 0; stand up unless ducking.</summary>
            public override void EndState(Actor a)
            {
                var self = (PlayerController)a;
                self.GroundPitch = 0;
                if (self.Pawn != null && self.bDuck == 0) self.Pawn.Ue2ShouldCrouch(false);
            }
        }
    }
}
