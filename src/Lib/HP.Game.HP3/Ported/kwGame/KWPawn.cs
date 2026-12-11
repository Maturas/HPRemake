using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// Hand port of kwGame.KWPawn (work/hp3/src/kwGame/KWPawn.uc), the hero basics — H3.2: possession
    /// (PossessedBy/UnPossessed), start-up (PostBeginPlay: jump variables, speeds), jumping (DoJump, DoJump_Player,
    /// DoDoubleJump, CanDoubleJump, SetJumpVars), landing, the per-tick movement bookkeeping of Tick (falling
    /// auto-deceleration, ground-speed tweening, acceleration timers, the blink draw), SetWalking, StopMovement,
    /// SetMovementPhysics, GetBaseCam and party switching (SwitchControlToPawn, with the co-op rule H3D1).
    /// The engine layer reaches these through the Pawn.Ue2* hooks (HP.Sim Physics/Ue2PawnPhysics.cs).
    /// Not ported (presentation or later chunks): animation calls (UE2 skeletal channels, H3.1c), sounds, shadows,
    /// attached actors and the camera blocker, sliding, bounce pads and water ripples (H3.x), trailing companions
    /// (AddTrailingChar/SetTargetLocations: companion AI), carrying (aHolding), mounting/shimmying.
    /// </summary>
    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.EncroachedBy (hp3content9): empty in the original (overrides Pawn's gibbing).</summary>
        public override void Global_EncroachedBy(Actor Other) { }

        // ------------------------------------------------------------------------------------------------
        // Engine-layer hooks → script dispatchers

        public override Type Ue2DefaultPlayerControllerClass => DefaultPlayerControllerClass;
        public override void Ue2PossessedBy(Controller C) => PossessedBy(C);
        public override void Ue2UnPossessed() => UnPossessed();
        public override void Ue2SetWalking(bool bNewIsWalking) => SetWalking(bNewIsWalking);
        public override bool Ue2DoJumpPlayer(bool bUpdating) => DoJump_Player(bUpdating);
        public override bool Ue2CanDoubleJump() => CanDoubleJump();
        public override void Ue2DoDoubleJump(bool bUpdating) => DoDoubleJump(bUpdating);
        public override void Ue2PlayFalling() => PlayFalling();
        public override void Ue2PlayJump() => PlayJump();
        public override void Ue2ChangeAnimation() => ChangeAnimation();

        // ------------------------------------------------------------------------------------------------
        // H3.10 (owner feedback T12): kwGame.KWPawn.Trigger

        /// <summary>
        /// kwGame.KWPawn.Trigger: Super (Engine.Actor: nothing), the AI controller's NotifyTrigger, OnTrig_AnimToPlay
        /// played (PlayAnim(anim, 1.0, 0.1)) and OnTrig_SoundToPlay played (SLOT_None, OnTrig_SoundVolume, pitch
        /// 0.9-1.1). The Express's FallBox1 (HProps.CratesFalling, OnTrig_AnimToPlay 'Tumble') is triggered by the 0030
        /// climb tutorial's rat: the luggage collapses into the climbing obstacles (it stood in its stacked pose before:
        /// this was an unported stub).
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            base.Global_Trigger(Other, EventInstigator);
            KWAIController?.NotifyTrigger(Other, EventInstigator);
            if (!OnTrig_AnimToPlay.IsNone) PlayAnim(OnTrig_AnimToPlay, 1f, 0.1f);
            if (!OnTrig_SoundToPlay.IsNone) PlaySound(OnTrig_SoundToPlay, SoundSlot.None, OnTrig_SoundVolume, false, null, RandRange(0.9f, 1.1f));
        }

        // ------------------------------------------------------------------------------------------------
        // Animation (H3.3)

        static readonly System.Collections.Generic.Dictionary<Type, (Name[] move, Name turnL, Name turnR)> _animDefaults =
            new System.Collections.Generic.Dictionary<Type, (Name[], Name, Name)>();

        (Name[] move, Name turnL, Name turnR) AnimDefaults()
        {
            lock (_animDefaults)
            {
                if (_animDefaults.TryGetValue(GetType(), out var d)) return d;
                var p = (KWPawn)Activator.CreateInstance(GetType());   // the generated constructor carries the defaults
                d = ((Name[])p.MovementAnims.Clone(), p.TurnLeftAnim, p.TurnRightAnim);
                _animDefaults[GetType()] = d;
                return d;
            }
        }

        /// <summary>
        /// kwGame.KWPawn.ChangeAnimation (event, called by APawn::UpdateMovementAnimation when walking/crouching changes):
        /// sliding → nothing; walking → MovementAnims = WalkAnims; else each RunAnims[i] the mesh has, otherwise
        /// Default.MovementAnims[i]; TurnLeft/RightAnim = the Alternate ones when the mesh has them, else the defaults;
        /// bPhysicsAnimUpdate = Default. Not ported: the IdleAnimName swap (IsAnIdleAnim/GetIdleAnimName, fidgets).
        /// </summary>
        public virtual void Global_ChangeAnimation()
        {
            if (bIsSliding) return;
            var d = AnimDefaults();
            if (bIsWalking)
                for (int i = 0; i < 4; i++) MovementAnims[i] = WalkAnims[i];
            else
                for (int i = 0; i < 4; i++) MovementAnims[i] = HasAnim(RunAnims[i]) ? RunAnims[i] : d.move[i];
            TurnLeftAnim = HasAnim(AlternateTurnLeftAnim) ? AlternateTurnLeftAnim : d.turnL;
            TurnRightAnim = HasAnim(AlternateTurnRightAnim) ? AlternateTurnRightAnim : d.turnR;
        }

        // ------------------------------------------------------------------------------------------------
        // Possession

        /// <summary>kwGame.KWPawn.PossessedBy: Super (Engine.Pawn.PossessedBy), KWAIController = the controller as one;
        /// companion debug flag.</summary>
        public virtual void Global_PossessedBy(Controller C)
        {
            EnginePossessedBy(C);
            KWAIController = C as KWAIController;
            if (!nCompanionDebugTag.IsNone && nCompanionDebugTag == Tag) bCompanionDebug = true;
        }

        /// <summary>kwGame.KWPawn.UnPossessed: Super, KWAIController = None.</summary>
        public virtual void UnPossessed()
        {
            EngineUnPossessed();
            KWAIController = null;
        }

        // ------------------------------------------------------------------------------------------------
        // Start-up

        /// <summary>
        /// kwGame.KWPawn.PostBeginPlay: the main player is not possessed by an AI controller (bDontPossess); Super
        /// (Engine.Pawn.PostBeginPlay: SpawnTime, EyeHeight, H3.3: the AI controller spawn — SpawnDefaultAIController;
        /// AIScripts not ported); SetJumpVars; MaxHealth; GroundSpeed = GroundRunSpeed; WalkingPct =
        /// GroundWalkSpeed/GroundRunSpeed; CreationTime. Not ported: KWAddShadow, AttachTypeArray, creation sounds,
        /// CreateCameraBlocker (GenericColObj; camera traces then pass through pawns).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            if (bIsMainPlayer) bDontPossess = true;
            EyeHeight = BaseEyeHeight;
            SpawnDefaultAIController();   // H3.3: the rest of Super (Engine.Pawn.PostBeginPlay): AI controller
            SetJumpVars();
            MaxHealth = Health;
            GroundSpeed = GroundRunSpeed;
            WalkingPct = GroundWalkSpeed / GroundRunSpeed;
            CreationTime = Level.TimeSeconds;
        }

        /// <summary>
        /// kwGame.KWPawn.SetJumpVars: JumpZ and DoubleJumpZ for fJumpHeight/fDoubleJumpHeight under the volume's gravity
        /// (v = sqrt(−2·h·g)); fJumpDistScalar scales the horizontal speed so a running jump covers fJumpDist.
        /// </summary>
        public virtual void SetJumpVars()
        {
            float g = PhysicsVolume != null ? PhysicsVolume.Gravity.Z : -800f;
            JumpZ = (float)Math.Sqrt(-2f * fJumpHeight * g);
            DoubleJumpZ = (float)Math.Sqrt(-2f * fDoubleJumpHeight * g);
            float Time = -JumpZ / g;
            float Distance = GroundSpeed * Time * 2f;
            fJumpDistScalar = fJumpDist / Distance;
        }

        /// <summary>kwGame.KWPawn.SetMovementPhysics: swim in water (bCanSwim), fly (bCanFly), keep walking/falling, else fall.</summary>
        public override void Global_SetMovementPhysics()
        {
            if (bCanSwim && PhysicsVolume != null && PhysicsVolume.bWaterVolume) { SetPhysics(EPhysics.PHYS_Swimming); return; }
            if (bCanFly) { SetPhysics(EPhysics.PHYS_Flying); return; }
            if (Physics == EPhysics.PHYS_Falling || Physics == EPhysics.PHYS_Walking) return;
            SetPhysics(EPhysics.PHYS_Falling);
        }

        /// <summary>kwGame.KWPawn.GetBaseCam: the first BaseCam (DynamicActors), cached in cam.</summary>
        public virtual BaseCam GetBaseCam()
        {
            if (cam == null)
                foreach (var a in XLevel.Actors) if (a is BaseCam b && !b.bDeleteMe) { cam = b; break; }
            return cam;
        }

        // ------------------------------------------------------------------------------------------------
        // Jumping and landing

        /// <summary>
        /// kwGame.KWPawn.DoJump: not while sliding, carrying or double-jumping; Super (Engine.Pawn.DoJump); a jump scales
        /// the horizontal velocity by fJumpDistScalar; bJumped. (The idle loop on channel 0: animation, not ported.)
        /// </summary>
        public virtual bool Global_DoJump(bool bUpdating)
        {
            if (bIsSliding || aHolding != null || bDoingDoubleJump) return false;
            bFallingAutoDecel2d = false;
            bool bReturn = EngineDoJump(bUpdating);
            if (bReturn)
            {
                Velocity.X *= fJumpDistScalar;
                Velocity.Y *= fJumpDistScalar;
            }
            bJumped = true;
            return bReturn;
        }

        /// <summary>kwGame.KWPawn.DoJump_Player: DoJump; a successful player jump decelerates in the air when idle
        /// (bFallingAutoDecel2d = bDoFallingAutoDecel2d).</summary>
        public virtual bool DoJump_Player(bool bUpdating)
        {
            bool bReturn = DoJump(bUpdating);
            if (bReturn) bFallingAutoDecel2d = bDoFallingAutoDecel2d;
            return bReturn;
        }

        /// <summary>kwGame.KWPawn.DoDoubleJump: not while carrying; Velocity.Z = DoubleJumpZ, falling (animation and
        /// PlayDoubleJump: presentation).</summary>
        public virtual void Global_DoDoubleJump(bool bUpdating)
        {
            if (aHolding != null) return;
            bDoingDoubleJump = true;
            Velocity.Z = DoubleJumpZ;
            SetPhysics(EPhysics.PHYS_Falling);
        }

        /// <summary>kwGame.KWPawn.CanDoubleJump: bCanDoubleJump, not already, still rising.</summary>
        public virtual bool CanDoubleJump() => bCanDoubleJump && !bDoingDoubleJump && Velocity.Z > 0f;

        /// <summary>
        /// kwGame.KWPawn.Landed: auto-deceleration off; Super (Engine.Pawn.Landed: TakeFallingDamage, PlayLanded when
        /// alive, bJustLanded; LandBob: view bob, not kept); double jump and jump over; a touched enabled BouncePad
        /// is remembered (bounce pads: not ported); fLastLandedTime; bDestroyOnLanded.
        /// </summary>
        public override void Global_Landed(Vector N)
        {
            bFallingAutoDecel2d = false;
            TakeFallingDamage();
            if (Health > 0) PlayLanded(Velocity.Z);
            bJustLanded = true;
            bDoingDoubleJump = false;
            bJumped = false;
            fLastLandedTime = Level.TimeSeconds;
            if (bDestroyOnLanded) Destroy();
        }

        /// <summary>kwGame.KWPawn.PlayLanded (event): landing sounds/effects and animation (presentation, not ported);
        /// the controller's jump-apex notification is armed again (Controller.bNotifyApex).</summary>
        public override void Global_PlayLanded(float impactVel)
        {
            // H3.8: PlayLandingHardSound (a grunt) below −700, the landing sound below −250 (CreateLandedFX /
            // CreateWetLandedFX: not ported). N10: the landing animation on channel 1.
            if (impactVel < -700f) DeliverRandomDialog(LandGrunts_String, true);
            if (impactVel < -250f) PlayLandingSound();
            bool moving = Acceleration.X != 0f || Acceleration.Y != 0f;
            Ue2PlayAnimChannel1(LandAnims[moving ? 1 : 0], fLandingAnimRate, false);
            if (Controller != null) Controller.bNotifyApex = true;
        }

        /// <summary>kwGame.KWPawn.PlayJump (event, N10): AnimBlendParams(1, 1.0, …, RootBone); the takeoff animation
        /// (TakeoffAnims[0] while accelerating, else TakeoffStillAnim) on channel 1 at fJumpAnimRate. Jump sounds and
        /// BaseEyeHeight = 0.7·default: not ported (sound; the view's eye height).</summary>
        public virtual void Global_PlayJump()
        {
            Ue2SetBlendAlphaChannel1(1f);
            bool moving = Acceleration.X != 0f || Acceleration.Y != 0f;
            Ue2PlayAnimChannel1(moving ? TakeoffAnims[0] : TakeoffStillAnim, fJumpAnimRate, false);
        }

        /// <summary>kwGame.KWPawn.AnimEnd, channel 1 (N10): a landing animation ending blends the channel out over
        /// fLandingTweenOutTime. (Channel 0's idle fidgets: not ported.)</summary>
        public override void Ue2AnimEndChannel1()
        {
            if (IsALandingAnim(Chan1Sequence)) Ue2BlendToAlphaChannel1(0f, fLandingTweenOutTime);
        }

        /// <summary>kwGame.KWPawn.IsALandingAnim. As compiled, the loop returns after its first pass: only LandAnims[0]
        /// counts (the heroes' hard landing LandAnims[1] blends out through HPHeroPawn's notify instead).</summary>
        public virtual bool IsALandingAnim(Name anim) => anim == LandAnims[0];

        /// <summary>Engine.Pawn.TakeFallingDamage (UE2): above half MaxFallSpeed — damage beyond MaxFallSpeed
        /// (**not ported**: TakeDamage of HP3 pawns is H3.x; recorded) and the controller's view shake.</summary>
        public virtual void TakeFallingDamage()
        {
            if (Velocity.Z < -0.5f * MaxFallSpeed)
            {
                if (Velocity.Z < -1f * MaxFallSpeed) Unported.Call("Engine.Pawn.TakeFallingDamage(TakeDamage)");
                if (Controller is KWHeroController kc)
                {
                    float Shake = Math.Min(1f, -1f * Velocity.Z / MaxFallSpeed);
                    kc.ShakeView(0.175f + 0.1f * Shake, 850f * Shake, new Vector(0f, 0f, 1.5f) * Shake, 120000f, new Vector(0f, 0f, 10f), 1f);
                }
            }
        }

        /// <summary>kwGame.KWPawn.SetWalking (event): Super (Engine.Pawn.SetWalking: bIsWalking; ChangeAnimation is
        /// presentation). bInitializeAnimation is an animation flag.</summary>
        public virtual void Global_SetWalking(bool bNewIsWalking)
        {
            if (bNewIsWalking != bIsWalking) bInitializeAnimation = false;
            if (bNewIsWalking != bIsWalking) bIsWalking = bNewIsWalking;
        }

        /// <summary>kwGame.KWPawn.StopMovement.</summary>
        public virtual void StopMovement()
        {
            Velocity = Vector.Zero;
            Acceleration = Velocity;
        }

        /// <summary>kwGame.KWPawn.PlayFalling: animation (air-still on channel 1) and the falling sound — presentation.</summary>
        public virtual void Global_PlayFalling()
        {
            // N10: AnimBlendParams(1, 1.0, …, RootBone); AirStillAnim on channel 1 (the falling sound: not ported).
            Ue2SetBlendAlphaChannel1(1f);
            Ue2PlayAnimChannel1(AirStillAnim, fAirStillAnimRate, false);
        }

        /// <summary>kwGame.KWPawn.IsAHeroPawn: false (HGame.HPHeroPawn: true).</summary>
        public virtual bool IsAHeroPawn() => false;

        // ------------------------------------------------------------------------------------------------
        // Tick

        /// <summary>
        /// kwGame.KWPawn.Tick: sliding (TickSliding, Sliding.cs), the blink timer with its Rand(200) draw (the blink itself is
        /// animation), the lead character's companion targets (H3.3), the extra
        /// acceleration timer, the acceleration/motionless timers (OnStarted/OnStoppedAccelerating), the last ground
        /// position, PrePivot tweening (not ported: visual), ground-speed tweening, falling auto-deceleration (400 uu/s²
        /// against the horizontal velocity while idle in the air after a jump), a pawn that controls the camera
        /// rotation feeds the camera input, old location/velocity.
        /// </summary>
        public override void Global_Tick(float dtime) => KWPawnTick(dtime);

        /// <summary>The body of kwGame.KWPawn.Tick (for Super(KWPawn).Tick calls from subclass states).</summary>
        public void KWPawnTick(float dtime)
        {
            if (bIsSliding) TickSliding(dtime);
            if (bCanBlink)
            {
                fBlinkingTime -= dtime;
                if (Rand(200) == 0 && fBlinkingTime <= 0f) { /* StartBlinkAnimation: animation */ }
                if (fBlinkingTime < 0f) { /* StopBlinkAnimation: animation */ }
            }
            if (IsLeadChar())
            {
                // H3.3: the leader moves its companions' target points.
                var acc2 = new Vector(Acceleration.X, Acceleration.Y, 0f);
                if (acc2.Size() > 5f || vOldLocation != Location) SetTargetLocations();
                bUseLastLocationArray = true;
            }
            if (bUseLastLocationArray) TickLastLocationArray(dtime);   // FB1126 T14: the relocation history (NavBack.cs)
            if (ExtraAccelTimer > 0f)
            {
                ExtraAccelTimer -= dtime;
                if (ExtraAccelTimer <= 0f) { ExtraAccelTimer = 0f; ConstantAcceleration = Vector.Zero; }
            }
            if (Acceleration.X != 0f || Acceleration.Y != 0f)
            {
                if (PawnAccelerationTimer == 0f) OnStartedAccelerating();
                PawnMotionlessTimer = 0f;
                PawnAccelerationTimer += dtime;
            }
            else
            {
                if (PawnMotionlessTimer == 0f) OnStoppedAccelerating();
                PawnAccelerationTimer = 0f;
                PawnMotionlessTimer += dtime;
            }
            if (Physics == EPhysics.PHYS_Walking)
            {
                vLastGroundPosition = Location;
                vYawAtLastGroundPosition = Rotation.Yaw;
            }
            if (bTweenGroundSpeed)
            {
                if (GroundSpeed < DestGroundSpeed) GroundSpeed = Math.Min(GroundSpeed + TweenGroundSpeedRate * dtime, DestGroundSpeed);
                else if (GroundSpeed > DestGroundSpeed) GroundSpeed = Math.Max(GroundSpeed - TweenGroundSpeedRate * dtime, DestGroundSpeed);
            }
            if (Physics == EPhysics.PHYS_Falling && bFallingAutoDecel2d && Acceleration == Vector.Zero && VSize2D(Velocity) > 10f)
                Velocity -= Normal2d(Velocity) * 400f * dtime;
            if (bControlsCameraRot && Controller is KWHeroController khc && khc.bUseBaseCam) khc.Camera.ApplyInput(dtime);
            vOldLocation = Location;
            vOldVelocity = Velocity;
        }

        /// <summary>kwGame.KWPawn.IsLeadChar: a trailing companion is set.</summary>
        public virtual bool IsLeadChar() => TrailingChar[0] != null || TrailingChar[1] != null;

        /// <summary>kwGame.KWPawn.OnStartedAccelerating: tells the AI controller (KWAIController: not ported).</summary>
        public virtual void OnStartedAccelerating() { if (KWAIController != null) KWAIController.NotifyOnStartedAccelerating(); }

        /// <summary>kwGame.KWPawn.OnStoppedAccelerating: tells the AI controller or the trailing companions.</summary>
        public virtual void OnStoppedAccelerating()
        {
            if (KWAIController != null) KWAIController.NotifyOnStoppedAccelerating();
            else
            {
                TrailingChar[0]?.OnLeadCharStoppedAccelerating();
                TrailingChar[1]?.OnLeadCharStoppedAccelerating();
            }
        }

        /// <summary>Core.Object.normal2d (KW): Normal(V with Z = 0).</summary>
        static Vector Normal2d(Vector v) { v.Z = 0f; return Normal(v); }

        // ------------------------------------------------------------------------------------------------
        // Party switching

        /// <summary>
        /// kwGame.KWPawn.SwitchControlToPawn: the main player hands control to another KWPawn (by label, or NewPawn):
        /// refused for cut-scene controllers, non-main pawns, self, a pawn without a KWHeroController on this side;
        /// the new pawn's AI controller lets go and takes this pawn instead; PlayerHeroActor = the new pawn; the
        /// controller switches (KWHeroController.SwitchToPawn: possess, camera transition over fTimeToSwitch); optional
        /// swap of locations; both stop; bIsMainPlayer moves. (HUD fade: not ported.)
        /// Co-op (owner decision H3D1, **not the original**): when the new pawn is played by another player, nobody
        /// changes pawns — that player becomes the leader (PlayerHeroActor, bIsMainPlayer: camera and cut-scene focus).
        /// </summary>
        public virtual void SwitchControlToPawn(string CompanionLabel, KWPawn NewPawn = null, float fTimeToSwitch = 0f, bool bSwitchLocation = false)
        {
            if (Controller is KWCutController) return;
            if (!bIsMainPlayer) return;
            if (NewPawn == null)
                foreach (var a in XLevel.Actors)
                    if (a is KWPawn k && !k.bDeleteMe && !k.bStatic && string.Equals(k.Label, CompanionLabel, StringComparison.OrdinalIgnoreCase)) { NewPawn = k; break; }
            if (NewPawn == null || NewPawn == this) return;
            if (NewPawn.Controller is KWCutController) return;
            if (!(Controller is KWHeroController current)) return;
            if (NewPawn.IsAHeroPawn()) Hp3Game.HudOf(Controller as PlayerController)?.FadeHudItem(0);
            if (NewPawn.Controller is PlayerController other && other.PlayerIndex >= 0)
            {
                // Co-op H3D1: the other player's hero leads now.
                FadeViewDelegate.Transfer(current, other);
                Level.PlayerHeroActor = NewPawn;
                NewPawn.bIsMainPlayer = true;
                bIsMainPlayer = false;
                return;
            }
            Controller NewPawnsOldController = null;
            if (NewPawn.Controller != null)
            {
                if (NewPawn.Controller is KWAIController)
                {
                    NewPawnsOldController = NewPawn.Controller;
                    NewPawn.Controller.UnPossess();
                }
            }
            Level.PlayerHeroActor = NewPawn;
            current.SwitchToPawn(NewPawn, fTimeToSwitch);
            NewPawnsOldController?.Possess(this);
            if (bSwitchLocation)
            {
                var NewPawnsOldLocation = NewPawn.Location;
                NewPawn.SetCollision(false, false, false);
                NewPawn.SetLocation(Location);
                SetLocation(NewPawnsOldLocation);
                var def = (KWPawn)Activator.CreateInstance(NewPawn.GetType());
                NewPawn.SetCollision(def.bCollideActors, def.bBlockActors, def.bBlockPlayers);
            }
            StopMovement();
            NewPawn.StopMovement();
            NewPawn.bIsMainPlayer = true;
            bIsMainPlayer = false;
            NewPawn.bPhysicsAnimUpdate = Hp3Game.Defaults<Pawn>(NewPawn.GetType()).bPhysicsAnimUpdate;   // H3.CHK: was not ported
            NewPawn.SetWalking(false);
            Level.PlayerHeroActor = NewPawn;
        }
    }
}
