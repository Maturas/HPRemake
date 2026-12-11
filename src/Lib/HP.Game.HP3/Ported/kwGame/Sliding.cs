using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;
using EMaterialType = HP.Game.HP3.Core.Object.EMaterialType;

// hp3content10 (H3.19): the ice slides of HP3 (Glacius challenge) — kwGame.KWHeroController.PlayerSliding
// (work/hp3/src/kwGame/KWHeroController.uc 1731: forced forward speed with slow/fast by the move keys, steering by the
// camera (skate force) and strafe, the slope pull (SlidingVolume.fSlideWallAccelMag on floors steeper than
// fSlideInclineZ), slide junctions, slide jumps (KWSlideJump: a ballistic jump to JumpDest), flying off the track's edge
// (CheckForLeaveTrack: an MTYPE_Rug edge throws the hero off; the telepit restarts him after SlideLeaveTrackDieTimeout),
// the falling extra gravity), the KWPawn sliding state (StartSliding/EndSliding, SetSlidingParams, SetNewSlideDirection,
// TickSliding: the slide yaw turning toward the last KWSlideDirection's), kwGame.KWSlideDirection/KWSlideDirectionStart/
// KWSlideJump. The UE2 walking physics they drive (friction from the SlidingVolume's GroundFriction, ConstantAcceleration,
// fMinFloorZ, ModifyVelocity) is HP.Sim's port of Engine.dll (Ue2PawnPhysics.cs); KWGame.dll has no sliding code of its
// own (its natives: StepUpDownStairs, moveToward, the interpolation manager, path markers — work/hp3/decomp/KWGame).
//
// Not the original (labelled): the slide's animation channel 12 (SlideLeft/SlideRight leaning, AnimBlendToAlpha) is not
// drawn (main channel only); the heel emitters are spawned and attached as actors (particles: presentation); sounds play
// through PlayFX (presentation).
namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>KWPawn.StartSliding: the slide animation and normal speed, no jumping, slide yaw = the facing, nearly
        /// any floor walkable (fMinFloorZ 0.01), ground speed tweened, the pawn lowered 7 UU, the slide volume, the
        /// relocation history on.</summary>
        public virtual void StartSliding()
        {
            SetSlideAnim(SlideAnimName);
            bCanJump = false;
            SetSlidingParams(1);
            GroundSpeed = DestGroundSpeed;
            bIsSliding = true;
            SlideDirectionYaw = Rotation.Yaw;
            fMinFloorZ = 0.01f;
            bTweenGroundSpeed = true;
            AdditionalPrePivotDest.Z = -7f;
            SoundVolume = SlidingAmbientVolume;
            TimeOfLastLocationSave = Level.TimeSeconds;
            TOLLSTickCounter = 0;
            bUseLastLocationArray = true;
        }

        /// <summary>KWPawn.EndSliding: the defaults back (jump, accel rate, floor, speeds, pre-pivot), the heel emitters
        /// killed, the ambient sound off.</summary>
        public virtual void EndSliding()
        {
            bIsSliding = false;
            bTweenGroundSpeed = false;
            // AnimBlendToAlpha(12, 0, 0.3), ChangeAnimation: animation (main channel; the movement animations below)
            var d = Hp3Game.Defaults<KWPawn>(GetType());
            for (int i = 0; i < 4; i++) MovementAnims[i] = d.MovementAnims[i];
            bPhysicsAnimUpdate = true;
            bCanJump = d.bCanJump;
            AccelRate = d.AccelRate;
            fMinFloorZ = d.fMinFloorZ;
            GroundSpeed = d.GroundSpeed;
            DestGroundSpeed = GroundSpeed;
            BaseMovementRate = d.BaseMovementRate;
            AdditionalPrePivotDest = Vector.Zero;
            if (SlideRHeelEmitter != null)
            {
                SlideRHeelEmitter.Kill();
                SlideRHeelEmitter = null;
                SlideLHeelEmitter?.Kill();
                SlideLHeelEmitter = null;
            }
            AmbientSound = ObjRef.None;
            SoundVolume = d.SoundVolume;
        }

        public virtual void SetSlideAnim(Name AnimName) { PendingSlideAnim = AnimName; }

        /// <summary>KWPawn.SetSlidingParams: a forced speed (crouched, held 0.5 s by TickSliding), else slow (0), normal
        /// (1) or fast (2) slide speed and animation; the slide acceleration rate.</summary>
        public virtual void SetSlidingParams(int Speed, float ForcedSpeed = 0f)
        {
            if (ForcedSpeed != 0f)
            {
                DestGroundSpeed = ForcedSpeed;
                GroundSpeed = DestGroundSpeed;
                ForceGroundSlideSpeedTimer = Level.TimeSeconds;
                SetSlideAnim("SlideCrouch");
            }
            else
            {
                switch (Speed)
                {
                    case 0: SetSlideAnim("SlideDecelerate"); DestGroundSpeed = GroundSlideSpeedSlow; break;
                    case 2: SetSlideAnim("SlideCrouch"); DestGroundSpeed = GroundSlideSpeedFast; break;
                    default: SetSlideAnim(SlideAnimName); DestGroundSpeed = GroundSlideSpeed; break;
                }
            }
            AccelRate = SlideAccelRate;
        }

        /// <summary>KWPawn.SetNewSlideDirection: the hero controller is told; turn/enter sounds; the slide yaw's new goal.</summary>
        public virtual void SetNewSlideDirection(Rotator NewRotation, KWSlideDirection Other)
        {
            if (Controller is KWHeroController hc) hc.NotifySetNewSlideDirection(NewRotation);
            if (Other != null && Other.GetType() == typeof(KWSlideDirection)) PlayTurnLongSound();
            if (Other is KWSlideDirectionStart) PlayEnterSlideSound();
            SlideDirectionYawDest = NewRotation.Yaw;
        }

        public virtual void PlayTurnShortSound()
        {
            if (SlidingTurnShortSounds.Count > 0 && Level.TimeSeconds - LastSlidingTurnShortSoundTime > 0.125f)
            {
                LastSlidingTurnShortSoundTime = Level.TimeSeconds;
                PlayFX(default, SlidingTurnShortSounds);
            }
        }

        public virtual void PlayTurnLongSound() { if (SlidingTurnLongSounds.Count > 0) PlayFX(default, SlidingTurnLongSounds); }
        public virtual void PlayEnterSlideSound() { if (StartSlidingEmotes.Count > 0) DeliverRandomDialog(StartSlidingEmotes, true); }
        public virtual void PlaySlideJumpSound() { if (OffJumpEmotes.Count > 0) DeliverRandomDialog(OffJumpEmotes, true); }
        public virtual void PlayFlyOffTrackSideSound() { if (OffEdgeOfTrackEmotes.Count > 0) DeliverRandomDialog(OffEdgeOfTrackEmotes, true); }

        static int SlideRotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        /// <summary>
        /// KWPawn.TickSliding: a forced slide speed holds for 0.5 s on the ground; the pending slide animation becomes the
        /// movement animation (at most every 0.25 s); the sliding ambient sound on the ground (land/jump sounds); its pitch
        /// by speed; the heel emitters on the ground; stuck for 2.5 s (relocation history) → the telepit restarts the
        /// hero; on the ground the slide yaw turns toward SlideDirectionYawDest at SlideYawChangeRate, half of the turn
        /// applied to the controller's and the pawn's desired yaw; the animation rate follows the speed.
        /// </summary>
        public virtual void TickSliding(float dtime)
        {
            if (Physics == EPhysics.PHYS_Walking && Level.TimeSeconds - ForceGroundSlideSpeedTimer < 0.5f && !Velocity.IsZero())
                Velocity = Normal(Velocity) * GroundSpeed;
            float Speed = VSize(Velocity);
            if (PendingSlideAnim != MovementAnims[0] && Level.TimeSeconds - TimeOfLastAnimChange > 0.25f)
            {
                for (int i = 0; i < 4; i++) MovementAnims[i] = PendingSlideAnim;
                TimeOfLastAnimChange = Level.TimeSeconds;
            }
            if (Physics == EPhysics.PHYS_Walking && AmbientSound != SlidingAmbient)
            {
                AmbientSound = SlidingAmbient;
                if (SlidingLandSounds.Count > 0) PlayFX(default, SlidingLandSounds);
            }
            else if (Physics != EPhysics.PHYS_Walking && AmbientSound == SlidingAmbient)
            {
                AmbientSound = ObjRef.None;
                if (SlidingJumpSounds.Count > 0) PlayFX(default, SlidingJumpSounds);
            }
            float pitch = Speed < GroundSlideSpeed
                ? FClampScale(Speed, GroundSlideSpeedSlow, GroundSlideSpeed, SlidingAmbientMinPitch, 64f)
                : FClampScale(Speed, GroundSlideSpeed, GroundSlideSpeedFast, 64f, SlidingAmbientMaxPitch);
            SoundPitch = (byte)Math.Clamp(UScript.Int(pitch), 0, 255);
            if (Physics == EPhysics.PHYS_Walking && SlidingFeetEmitterType != null && SlideRHeelEmitter == null)
            {
                SlideRHeelEmitter = Spawn(SlidingFeetEmitterType, this) as HP.Game.HP3.Engine.Emitter;
                if (SlideRHeelEmitter != null) AttachToBone(SlideRHeelEmitter, "body_rheel");
                SlideLHeelEmitter = Spawn(SlidingFeetEmitterType, this) as HP.Game.HP3.Engine.Emitter;
                if (SlideLHeelEmitter != null) AttachToBone(SlideLHeelEmitter, "body_lheel");
            }
            else if (Physics != EPhysics.PHYS_Walking && SlideRHeelEmitter != null)
            {
                SlideRHeelEmitter.Kill();
                SlideRHeelEmitter = null;
                SlideLHeelEmitter?.Kill();
                SlideLHeelEmitter = null;
            }
            if (Level.TimeSeconds - TimeOfLastLocationSave > 2.5f && TOLLSTickCounter > 10)
                (Controller as KWHeroController)?.ForceTelepitRestart();
            if (!bIsSliding || Physics != EPhysics.PHYS_Walking || SlideDirectionYaw == SlideDirectionYawDest) return;
            int Y = UScript.Int(SlideYawChangeRate * dtime);
            if (SlideDirectionYaw == SlideDirectionYawDest) Y = 0;
            else if (SlideRotationDir(SlideDirectionYaw, SlideDirectionYawDest) > 0)
            {
                SlideDirectionYaw += Y;
                if (SlideRotationDir(SlideDirectionYaw, SlideDirectionYawDest) < 0) SlideDirectionYawDest = SlideDirectionYaw;
            }
            else
            {
                SlideDirectionYaw -= Y;
                if (SlideRotationDir(SlideDirectionYaw, SlideDirectionYawDest) > 0) SlideDirectionYawDest = SlideDirectionYaw;
                Y = -Y;
            }
            if (Controller != null) Controller.DesiredRotation.Yaw += UScript.Int(Y * 0.5f);
            DesiredRotation.Yaw += UScript.Int(Y * 0.5f);
            BaseMovementRate = (float)Math.Sqrt(Velocity.X * Velocity.X + Velocity.Y * Velocity.Y);
        }
    }

    public partial class KWSlideDirection
    {
        /// <summary>KWSlideDirection.Touch: Super; a KWPawn takes this actor's rotation as its slide direction.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is KWPawn p) p.SetNewSlideDirection(Rotation, this);
        }
    }

    public partial class KWSlideDirectionStart
    {
        /// <summary>KWSlideDirectionStart.Touch: Super (the slide direction); a KWPawn walking onto it (bTossMeIntoTrack is
        /// tested as "true &amp;&amp;" in the shipped script: always) is tossed into the track — velocity along the
        /// direction plus 0.8 up, ×400, falling, lifted 10 UU.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is KWPawn && Other.Physics == EPhysics.PHYS_Walking)
            {
                Other.Velocity = (Rotation.Vector() + new Vector(0f, 0f, 0.8f)) * 400f;
                Other.SetPhysics(EPhysics.PHYS_Falling);
                Other.SetLocation(Other.Location + new Vector(0f, 0f, 10f));
            }
        }
    }

    public partial class KWSlideJump
    {
        /// <summary>KWSlideJump.PostBeginPlay: Super; the jump destination by tag (TagOfJumpDest).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (!TagOfJumpDest.IsNone) JumpDest = AllActors<Actor>(TagOfJumpDest).FirstOrDefault();
        }
    }

    public partial class KWHeroController
    {
        /// <summary>KWHeroController.ForceTelepitRestart: the active telepit puts the hero back.</summary>
        public virtual void ForceTelepitRestart() => aActiveTelepit?.DoAction(this, Pawn);

        /// <summary>
        /// KWHeroController.CheckForLeaveTrack: on the ground, six probes round the pawn (one radius out, a radius + 30
        /// down): an MTYPE_Rug surface (the track's edge) throws the hero off — half the horizontal speed, 450 up, 150
        /// sideways away from the edge, falling, a half-height collision for 0.1 s, bFlewOffTrack; MTYPE_Snow clears it.
        /// </summary>
        public virtual void CheckForLeaveTrack(float dtime)
        {
            if (Pawn.Physics != EPhysics.PHYS_Walking) return;
            for (int Y = 0; Y < 65000; Y += 65536 / 6)
            {
                var R = new Rotator(0, Y, 0);
                var hl = Vector.Zero; var vn = Vector.Zero;
                var mt = KWPawn.TraceMaterial(Pawn.Location + R.Vector() * Pawn.CollisionRadius, Pawn.CollisionRadius + 30f, ref hl, ref vn);
                if (mt == EMaterialType.MTYPE_Rug)
                {
                    Pawn.Velocity = new Vector(Pawn.Velocity.X * 0.5f, Pawn.Velocity.Y * 0.5f, Pawn.Velocity.Z);
                    Pawn.Velocity += new Vector(0f, 0f, 450f);
                    if (vn != new Vector(0f, 0f, 1f))
                    {
                        var vn2 = new Vector(vn.X, vn.Y, 0f);
                        var v2 = new Vector(Pawn.Velocity.X, Pawn.Velocity.Y, 0f);
                        Pawn.Velocity += Normal(Vector.Cross(Vector.Cross(vn2, v2), vn2)) * 150f;
                    }
                    Pawn.SetPhysics(EPhysics.PHYS_Falling);
                    fSlideSmallCylTimer = 0.1f;
                    var d = Hp3Game.Defaults<Pawn>(Pawn.GetType());
                    Pawn.SetCollisionSize(d.CollisionRadius, d.CollisionHeight * 0.5f);
                    bFlewOffTrack = true;
                    KWPawn.LastSlideJumpTime = Level.TimeSeconds;
                    KWPawn.PlayFlyOffTrackSideSound();
                    break;
                }
                else if (mt == EMaterialType.MTYPE_Snow) bFlewOffTrack = false;
            }
        }

        /// <summary>KWHeroController.GetNormalBelowFeet: the floor normal under the pawn's box (100 down) and the line
        /// trace's normal.</summary>
        public virtual Vector GetNormalBelowFeet(ref Vector vLineTrace)
        {
            Trace(out _, out var HitNormal, Pawn.Location - new Vector(0f, 0f, 100f), Pawn.Location, false, new Vector(Pawn.CollisionRadius, Pawn.CollisionRadius, Pawn.CollisionHeight));
            Trace(out _, out vLineTrace, Pawn.Location - new Vector(0f, 0f, 100f), Pawn.Location, false);
            return HitNormal;
        }

        static float FClampScaleH(float v, float inMin, float inMax, float outMin, float outMax) => KWPawn.FClampScale(v, inMin, inMax, outMin, outMax);

        public partial class PlayerSliding
        {
            static PlayerControllerState Walking(PlayerController self) => (PlayerControllerState)((KWHeroController)self).StateNodeOf("PlayerWalking");

            /// <summary>PlayerSliding.BeginState: Super(PlayerController) (walking); the trail of last locations behind
            /// the pawn; the pawn starts sliding and turns the camera; no rotation lock; the camera rotates the pawn first.</summary>
            public override void BeginState(Actor a)
            {
                var self = (KWHeroController)a;
                self.EnginePlayerWalking.BeginState(a);
                for (int i = 0; i < 4; i++) self.vSlidingLastLoc[i] = self.Pawn.Location - self.Pawn.Rotation.Vector() * i * 10f;
                self.KWPawn.StartSliding();
                self.KWPawn.bControlsCameraRot = true;
                self.SetRotationLockCone(false, default, default);
                self.Camera?.SetRotatePawnFirst(true);
                self.fSlideSmallCylTimer = 0f;
                self.bUseFallingSpeedAsGroundSpeedOnLand = false;
                self.bBlockSlideSpeedInput = false;
                self.bFlewOffTrack = false;
            }

            public override void EndState(Actor a)
            {
                var self = (KWHeroController)a;
                self.EnginePlayerWalking.EndState(a);
                self.Pawn.ConstantAcceleration = Vector.Zero;
                self.KWPawn.bControlsCameraRot = false;
                self.Camera?.SetRotatePawnFirst(false);
                self.KWPawn.EndSliding();
                self.bFlewOffTrack = false;
                if (self.fSlideSmallCylTimer > 0f)
                {
                    self.fSlideSmallCylTimer = 0f;
                    var d = Hp3Game.Defaults<Pawn>(self.Pawn.GetType());
                    self.Pawn.SetCollisionSize(d.CollisionRadius, d.CollisionHeight);
                }
            }

            public override void Possess(Controller a, Pawn NewPawn)
            {
                var self = (KWHeroController)a;
                self.Global_Possess(NewPawn);
                self.GotoState("PlayerWalking");
            }

            /// <summary>PlayerTick: Super (walking); the small-collision timer restores the height; thrown off the track
            /// with a telepit set and SlideLeaveTrackDieTimeout passed → the telepit restarts the hero.</summary>
            public override void PlayerTick(PlayerController a, float DeltaTime)
            {
                var self = (KWHeroController)a;
                Walking(a).PlayerTick(a, DeltaTime);
                if (self.fSlideSmallCylTimer > 0f)
                {
                    self.fSlideSmallCylTimer -= DeltaTime;
                    if (self.fSlideSmallCylTimer <= 0f)
                    {
                        self.fSlideSmallCylTimer = 0f;
                        var d = Hp3Game.Defaults<Pawn>(self.Pawn.GetType());
                        self.Pawn.SetCollisionSize(d.CollisionRadius, d.CollisionHeight);
                    }
                }
                if (self.aActiveTelepit != null && self.bFlewOffTrack && self.Level.TimeSeconds - self.KWPawn.LastSlideJumpTime > self.KWPawn.SlideLeaveTrackDieTimeout)
                    self.ForceTelepitRestart();
            }

            /// <summary>NotifyPhysicsVolumeChange: another sliding volume keeps the state; water → swimming; else the
            /// pawn's land state.</summary>
            public override bool NotifyPhysicsVolumeChange(Controller a, PhysicsVolume NewVolume)
            {
                if (NewVolume.IsA("SlidingVolume")) return false;
                var self = (KWHeroController)a;
                if (NewVolume.bWaterVolume) self.GotoState(self.Pawn.WaterMovementState);
                else self.GotoState(self.Pawn.LandMovementState);
                return false;
            }

            public override void NotifyTouch(KWHeroController self, Actor Other)
            {
                if (self.Pawn.Physics == EPhysics.PHYS_Walking && Other is KWSlideJump j) self.aSlideJump = j;
            }

            public override bool NotifyLanded(Controller a, Vector HitNormal)
            {
                var self = (KWHeroController)a;
                if (self.bUseFallingSpeedAsGroundSpeedOnLand)
                {
                    self.KWPawn.SetSlidingParams(0, VSize(self.Pawn.Velocity));
                    self.bBlockSlideSpeedInput = true;
                }
                else
                {
                    self.KWPawn.SetSlidingParams(1);
                    self.bBlockSlideSpeedInput = false;
                }
                return false;
            }

            public override void NotifySetNewSlideDirection(KWHeroController self, Rotator NewRotation)
            {
                self.bUseFallingSpeedAsGroundSpeedOnLand = false;
                self.KWPawn.SetSlidingParams(1);
                self.bBlockSlideSpeedInput = false;
            }

            /// <summary>
            /// PlayerMove: a touched slide jump fires; the forward/back keys pick fast/slow (normal without), unless the
            /// speed input is blocked; on the ground forward is forced (400), strafe clamped to ±400; the track's edge
            /// check; on the ground the slope pull (fSlideWallAccelMag scaled by how far the floor is past
            /// fSlideInclineZ), the skate force toward the camera's direction, slide junctions; in the air the extra
            /// fall gravity (ConstantAcceleration); Super (walking).
            /// </summary>
            public override void PlayerMove(PlayerController a, float dtime)
            {
                var self = (KWHeroController)a;
                var P = self.Pawn;
                self.vThisVel = P.Velocity;
                if (self.aSlideJump != null) self.HandleSlideJump(dtime);
                if (!self.bBlockSlideSpeedInput)
                {
                    if (self.aForward < 0f) self.KWPawn.SetSlidingParams(0);
                    else if (self.aForward > 0f) self.KWPawn.SetSlidingParams(2);
                    else self.KWPawn.SetSlidingParams(1);
                }
                if (self.bBlockSlideSpeedInput) self.aForward = 0f;
                else if (P.Physics == EPhysics.PHYS_Walking) self.aForward = 400f;
                self.aStrafe = Math.Clamp(self.aStrafe, -400f, 400f);
                self.CheckForLeaveTrack(dtime);
                var sv = P.PhysicsVolume as SlidingVolume;
                if (P.Physics == EPhysics.PHYS_Walking)
                {
                    float fMag = VSize(P.Velocity);
                    if (fMag > 0f && sv != null)
                    {
                        fMag = KWPawn.FClampScale(1f - P.Floor.Z, 1f - sv.fSlideInclineZ, 1f, 0f, 1f);
                        P.Velocity += Normal(Vector.Cross(Vector.Cross(new Vector(0f, 0f, 1f), P.Floor), P.Floor)) * sv.fSlideWallAccelMag * fMag * dtime;
                        var camDir = self.Camera != null ? self.Camera.Rotation.Vector() : self.rCameraRot().Vector();
                        var c2 = new Vector(camDir.X, camDir.Y, 0f);
                        var V = Vector.Cross(Vector.Cross(new Vector(P.Velocity.X, P.Velocity.Y, 0f), c2), c2);
                        if (!V.IsZero()) P.Velocity += Normal(V) * self.KWPawn.fSlideSkateForce * dtime;
                        self.AdjustForSlideJunction(dtime);
                    }
                }
                else if (P.Physics == EPhysics.PHYS_Falling && sv != null)
                    P.ConstantAcceleration = new Vector(0f, 0f, sv.fSlideExtraFallGrav);
                Walking(a).PlayerMove(a, dtime);
                self.vLastVel = self.vThisVel;
            }

            /// <summary>HandleSlideJump: toward the jump's destination on a trajectory at AlternateJumpAngle (else the
            /// current climb angle, 300 up added) under gravity plus the extra fall gravity; without one 300 up; the jump's
            /// land/speed-input flags; falling with a quarter-height collision for 0.1 s.</summary>
            public override void HandleSlideJump(KWHeroController self, float dtime)
            {
                var P = self.Pawn;
                var sj = self.aSlideJump;
                var sv = self.PhysicsVolume as SlidingVolume;
                if (sj.JumpDest != null)
                {
                    var v1 = P.Velocity + new Vector(0f, 0f, 300f);
                    float JumpAngle = sj.AlternateJumpAngle;
                    if (JumpAngle == 0f) JumpAngle = (float)Math.Asin(Normal(v1).Z) * 180f / 3.1416f;
                    // PhysicsVolume here is the controller's (its own volume; Gravity of that volume)
                    float g = (self.PhysicsVolume != null ? self.PhysicsVolume.Gravity.Z : -950f) + (sv != null ? sv.fSlideExtraFallGrav : 0f);
                    P.Velocity = Hp3Game.ComputeTrajectoryByAngle(P.Location, sj.JumpDest.Location, JumpAngle, g);
                }
                else P.Velocity = new Vector(P.Velocity.X, P.Velocity.Y, P.Velocity.Z + 300f);
                self.bUseFallingSpeedAsGroundSpeedOnLand = sj.bUseFallingSpeedAsGroundSpeedOnLand;
                self.bBlockSlideSpeedInput = sj.bBlockSpeedInputDuringJump;
                self.aSlideJump = null;
                P.SetPhysics(EPhysics.PHYS_Falling);
                self.fSlideSmallCylTimer = 0.1f;
                var d = Hp3Game.Defaults<Pawn>(P.GetType());
                P.SetCollisionSize(d.CollisionRadius, d.CollisionHeight * 0.25f);
                self.KWPawn.LastSlideJumpTime = self.Level.TimeSeconds;
                self.KWPawn.PlaySlideJumpSound();
            }

            /// <summary>AdjustForSlideJunction: in a junction the pawn is pushed toward the side of the junction's axis it
            /// is on (AlternateSideAccel, else 3500).</summary>
            public override void AdjustForSlideJunction(KWHeroController self, float dtime)
            {
                var P = self.Pawn;
                foreach (var A in P.Touching.OfType<KWSlideJunction>())
                {
                    var V = Vector.Cross(A.Rotation.Vector(), new Vector(0f, 0f, 1f));
                    var d = P.Location - A.Location;
                    V *= Dot(new Vector(d.X, d.Y, 0f), V);
                    P.Velocity += Normal(V) * (A.AlternateSideAccel != 0f ? A.AlternateSideAccel : 3500f) * dtime;
                    break;
                }
            }

            /// <summary>ProcessMove: Super(PlayerController) (walking); the lean animations by the turn rate (channel 12:
            /// not drawn, see the file note) with the short turn sound.</summary>
            public override void ProcessMove(PlayerController a, float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot)
            {
                var self = (KWHeroController)a;
                self.EnginePlayerWalking.ProcessMove(a, DeltaTime, NewAccel, DoubleClickMove, DeltaRot);
                int Dir = RotationDir(self.vLastVel.Rotation().Yaw, self.vThisVel.Rotation().Yaw);
                Dir = UScript.Int(Dir / DeltaTime);
                if ((Dir < -6000 && Dir > -24000) || (Dir > 6000 && Dir < 24000)) self.KWPawn.PlayTurnShortSound();
            }

            /// <summary>UpdateRotation: the desired yaw kept within 60° of the slide direction (the shipped function returns
            /// there; the rest of its body is dead code).</summary>
            public override void UpdateRotation(PlayerController a, float DeltaTime, float maxPitch)
            {
                var self = (KWHeroController)a;
                int sd = self.KWPawn.SlideDirectionYaw;
                if (RotationDir(sd, self.DesiredRotation.Yaw) > 65536 / 6)
                {
                    self.DesiredRotation.Yaw = sd + 65536 / 6;
                    self.Pawn.DesiredRotation.Yaw = self.DesiredRotation.Yaw;
                }
                else if (RotationDir(sd, self.DesiredRotation.Yaw) < -65536 / 6)
                {
                    self.DesiredRotation.Yaw = sd - 65536 / 6;
                    self.Pawn.DesiredRotation.Yaw = self.DesiredRotation.Yaw;
                }
            }

            /// <summary>GetSnapRotation: the camera pitch snaps to −4500 at speed 2, then Super (global).</summary>
            public override Rotator GetSnapRotation(KWHeroController self, Rotator DesiredRotation, float DeltaTime, bool bForce)
            {
                self.rSnapRotationSpeed.Pitch = 2;
                self.rSnapRotation.Pitch = -4500;
                return self.Global_GetSnapRotation(DesiredRotation, DeltaTime, false);
            }

            // Inherited from PlayerWalking (`extends PlayerWalking`, not modelled by the scaffold): forwarded.
            public override Rotator GetRotationForPawnMove(PlayerController self) => Walking(self).GetRotationForPawnMove(self);
            public override void Jump(PlayerController self, float F) => Walking(self).Jump(self, F);
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPCharacter
    {
        /// <summary>HPCharacter.EndSliding: Super (KWPawn's); a cast in progress stops.</summary>
        public override void EndSliding()
        {
            base.EndSliding();
            StopCasting();
        }
    }
}
