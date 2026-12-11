using System;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content5: HGame.LapiforPawn (work/hp3/src/HGame/LapiforPawn.uc) — Hermione's rabbit in the chapter 2 challenge
// (HP3_Ch2Draconifors): a Lapifors cast at a LapiforsStatue spawns it hidden, the view fades out and in (stateFadeIn) and
// the player hops it (HPHeroController.PlayerHopping passes the forward axis; the rabbit's own states move it: a hop
// accelerates only between frames WalkAnimLeaveGround and WalkAnimLandGround of its looping hop animation), jumps (air
// control toward the camera's yaw, extra gravity, wall jumps) and digs (fire: the nearest LapiforDigableObject that
// CanDigMe — a dirt mound is dug away and sends its event, a grass wall is eaten). A cut scene's 'EndCreaturePossess'
// (or a telepit) fades back to Hermione (stateFadeOut) and the statue reappears. With HGame.ControlCreature, the
// creature statues (CreatureStatue, LapiforsStatue, DraconisForsStatue), the dig objects (LapiforDigableObject,
// LapiforDirtMound, LapiforGrassWall) and HPHeroController's PlayerHopping state. HGame.CreatureController's PreBeginPlay/Init
// stay unported: their Super calls (KWAIController.PreBeginPlay/Init) change the chapter 1 fire crabs (Hp3Ch1Tests,
// Ch1_PlaysFromTheSecondBlockThroughTheFireCrabRooms fails) — not needed by the rabbit, left for its own investigation.
// H3.CHK round 3: PlayFX's sound groups (possessed, jump, land, the fast-turn peel-out, dig/eat) play (FxRandom picks,
// labelled). Not ported (labelled): the wand's silence and its sound volumes (SwitchControlToSavedActor),
// the debug log lines (CMAndLog/assertm), the effect emitters' particles (spawned and killed as
// actors only). Creatures.PostBeginPlay is written out for this class (as for AviforPawn).
namespace HP.Game.HP3.HGame
{
    public partial class LapiforPawn
    {
        static int RotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        static float VSize2d(Vector v) => (float)Math.Sqrt(v.X * v.X + v.Y * v.Y);

        // ------------------------------------------------------------------------------------------------
        // Start-up

        /// <summary>LapiforPawn has no PostBeginPlay: Creatures.PostBeginPlay — myRandSeed = FRand(), RandomlyChangeAtts
        /// (the random size and speed roll), Super (HPPawn.PostBeginPlay), CreateKWAIController.</summary>
        public override void Global_PostBeginPlay()
        {
            myRandSeed = FRand();
            RandomlyChangeAtts(myRandSeed);
            HPPawnPostBeginPlay();
            CreateKWAIController();
        }

        /// <summary>
        /// Creatures.RandomlyChangeAtts (inherited unchanged): the size (DrawScale, collision) by RandSizeRange, DrawScale3D
        /// by the per-axis ranges, the speeds (GroundRunSpeed, GroundWalkSpeed, BaseMovementRate, fDefaultAnimRate,
        /// fDefaultTweenTime) by RandSpeedRange, fAttackRange and TimeBetweenAttacks by 0.8-1.2; the skin colour only when
        /// RandColorRange is not 1-1 (it is, for the rabbit: SetSkinColor not reached). Every RandRange draws as the script.
        /// </summary>
        public override void RandomlyChangeAtts(float randSeed)
        {
            float SizeModifier = RandRange(RandSizeRange.Min, RandSizeRange.Max);
            DrawScale *= SizeModifier;   // SetDrawScale
            SetCollisionSize(CollisionRadius * SizeModifier, CollisionHeight * SizeModifier);
            float sx = RandRange(RandSizeRange_X.Min, RandSizeRange_X.Max);
            float sy = RandRange(RandSizeRange_Y.Min, RandSizeRange_Y.Max);
            float sz = RandRange(RandSizeRange_Z.Min, RandSizeRange_Z.Max);
            DrawScale3D = new Vector(DrawScale3D.X * sx, DrawScale3D.Y * sy, DrawScale3D.Z * sz);
            float speedModifier = RandRange(RandSpeedRange.Min, RandSpeedRange.Max);
            GroundRunSpeed *= speedModifier;
            GroundWalkSpeed *= speedModifier;
            BaseMovementRate *= speedModifier;
            // fDefaultAnimRate, fDefaultTweenTime *= speedModifier: not simulation fields (PlayFX's defaults; the rabbit's
            // animations are played with explicit rates).
            fAttackRange *= RandRange(0.8f, 1.2f);
            TimeBetweenAttacks *= RandRange(0.8f, 1.2f);
            if (RandColorRange.Min != 1f || RandColorRange.Max != 1f)
            {
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
                Unported.Call("HGame.Creatures.RandomlyChangeAtts(SetSkinColor)");
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Global functions

        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>LapiforPawn.OnHandleSpell: as the player's creature nothing; else (just spawned by the statue) fade in.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (bIsMainPlayer || Controller is PlayerController) return true;
            CoopCaster = castedBy;   // FB1210 C11 (co-op): the player who cast Lapifors controls the rabbit
            GotoState("stateFadeIn");
            return true;
        }

        public override bool Global_IsGoingActiveOrIsActive() => true;

        /// <summary>
        /// LapiforPawn.SwitchControlToSavedActor: no alternate rotation; (the wand's sound volumes restored: sound, not
        /// ported); the statue shows itself; the player switches back to Hermione (KWPawn.SwitchControlToPawn), her
        /// controller ends the possession (PlayerWalking, she stops casting), she stops casting and loses the creature;
        /// Super (ControlCreature: EventToSendOnEndCreaturePossess, Destroy).
        /// </summary>
        public override void SwitchControlToSavedActor()
        {
            if (HeroController != null) HeroController.bTurnToAlternatePawnRot = false;
            aStatue?.OnEvent("showself");
            if (aSavedActor != null)
            {
                SwitchControlToPawn("", aSavedActor);
                (aSavedActor.Controller as HPHeroController)?.OnEndCreaturePossess();
            }
            HeroController = null;
            if (aSavedActor != null)
            {
                aSavedActor.StopCasting();
                aSavedActor.OnLostControlOfCreature(this);
            }
            CoopRestoreLead();   // FB1210 C11 (co-op): the level's leader leads again
            ControlCreatureSwitchControlToSavedActor();
        }

        /// <summary>LapiforPawn.EndPossess: now; else through a telepit or when it may end (CanEndCreaturePossess) → the
        /// fade out.</summary>
        public override void Global_EndPossess(bool bEndNow, Actor Other)
        {
            if (bEndNow) SwitchControlToSavedActor();
            else if (Other is TelePit || CanEndCreaturePossess()) GotoState("stateFadeOut");
        }

        /// <summary>LapiforPawn.CanEndCreaturePossess: only as the main player, a second after its creation, not in the air
        /// nor within a second of landing.</summary>
        public virtual bool CanEndCreaturePossess()
        {
            if (!bIsMainPlayer) return false;
            if (Level.TimeSeconds - CreationTime < 1f) return false;
            if (Physics == EPhysics.PHYS_Falling || (Physics == EPhysics.PHYS_Walking && Level.TimeSeconds - fLastLandedTime < 1f)) return false;
            return true;
        }

        public override bool OnTelepitTouch(TelePit tp) { EndPossess(false, tp); return true; }

        /// <summary>LapiforPawn.OnEvent: Super; 'EndCreaturePossess' → EndPossess; 'EndCreaturePossessNoFade' → back now.</summary>
        public override void Global_OnEvent(Name E)
        {
            base.Global_OnEvent(E);
            if (E == "EndCreaturePossess") EndPossess(false, null);
            else if (E == "EndCreaturePossessNoFade") SwitchControlToSavedActor();
        }

        /// <summary>LapiforPawn.PossessedBy: Super; the hero controller (None for an AI or cut controller); the possessed
        /// sounds (not played).</summary>
        public override void Global_PossessedBy(Controller C)
        {
            base.Global_PossessedBy(C);
            HeroController = C as HPHeroController;
            PlayFXSoundFx(PossessedSounds, 111);   // H3.CHK round 3: PlayFX(PossessedSounds), FxRandom (labelled)
        }

        /// <summary>LapiforPawn.Tick: Super (Creatures.Tick: KWPawn.Tick, fTimeSinceLastAttack, MakeDecision — empty); a
        /// spongify pad landed on and enabled launches it (Global.DoJump, the pad's bounce); the fast turn rate lasts
        /// 0.15 s.</summary>
        public override void Global_Tick(float dtime)
        {
            KWPawnTick(dtime);
            fTimeSinceLastAttack += dtime;
            MakeDecision(dtime);
            if (HitSpongifyPad != null && HitSpongifyPad.IsEnabled())
            {
                Global_DoJump(true);
                HitSpongifyPad.OnBounce(this);
                bDoingSpongifyJump = true;
                HitSpongifyPad = null;
            }
            if (Level.TimeSeconds - FastTurnRateTimer > 0.15f) RotationRate.Yaw = DefaultRotationRateYaw;
        }

        /// <summary>LapiforPawn.Default.RotationRate.Yaw.</summary>
        const int DefaultRotationRateYaw = 80000;

        public virtual bool CanPickupInventory(HP.Game.HP3.Engine.Pickup aPickup) =>
            aPickup is HPPickup hp ? bCanPickupInventory && hp.bNonHPHeroPawnCanPickup : bCanPickupInventory;
        public virtual Pawn GetAlternatePickupActor() => HeroController?.Pawn;

        public override void Global_PressedFire() { }

        /// <summary>LapiforPawn.HandlePressedFire: the first dig object (DynamicActors order) it can dig — 'dig' to it, the
        /// dig time, stateDig.</summary>
        public virtual void HandlePressedFire()
        {
            foreach (var A in XLevel.Actors)
            {
                if (!(A is LapiforDigableObject d) || d.bDeleteMe || d.bStatic) continue;
                if (d.CanDigMe(this))
                {
                    d.OnEvent("dig");
                    StartDigTime = Level.TimeSeconds;
                    DigTime = d.fIndividualDigTime;
                    aCurrentDigObject = d;
                    GotoState("stateDig");
                    break;
                }
            }
        }

        public override void Global_ChangeAnimation() { }

        /// <summary>LapiforPawn.Landed: a touched spongify pad is remembered (bounced from next tick); no spongify jump; the
        /// landing animation when not accelerating; (the landing sounds: not played); stopped; Super.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            foreach (var t in Touching)
                if (t is SpongifyPad sp) { HitSpongifyPad = sp; break; }
            bDoingSpongifyJump = false;
            if (Acceleration == Vector.Zero) PlayAnim(WalkActorAnims.EndJump, 1.5f, 0.05f);
            PlayFXSoundFx(LandSounds, 112);   // H3.CHK round 3: PlayFX(LandSounds), FxRandom (labelled)
            Acceleration = Vector.Zero;
            base.Global_Landed(HitNormal);
        }

        public override void Global_PlayLanded(float impactVel) { }

        /// <summary>
        /// LapiforPawn.DoJump (global): stateJump; a wall jump (within fTimeToAllowWallJump of hitting a wall, fewer than
        /// NumWallJumpsAllowed, in the air) adds the wall normal × GroundSpeed and half JumpZ up; Super; the horizontal
        /// velocity becomes JumpSpeedXYStanding along the facing (even when Super refused); (the jump sounds: not played).
        /// </summary>
        public override bool Global_DoJump(bool bUpdating)
        {
            GotoState("stateJump");
            if (fTimeSinceHitWall <= fTimeToAllowWallJump && NumWallJumpsSoFar < NumWallJumpsAllowed && Physics == EPhysics.PHYS_Falling)
            {
                Velocity += vLastWallNormal * GroundSpeed + new Vector(0f, 0f, 1f) * JumpZ / 2f;
                NumWallJumpsSoFar++;
            }
            bool B = base.Global_DoJump(bUpdating);
            Velocity = Velocity * new Vector(0f, 0f, 1f) + Rotation.Vector() * JumpSpeedXYStanding;
            PlayFXSoundFx(JumpSounds, 113);   // H3.CHK round 3: PlayFX(JumpSounds), FxRandom (labelled)
            return B;
        }

        public override void SetJumpVars() { }

        /// <summary>LapiforPawn.DoDoubleJump: Super; the still take-off on channel 1.</summary>
        public override void Global_DoDoubleJump(bool bUpdating)
        {
            base.Global_DoDoubleJump(bUpdating);
            Ue2PlayAnimChannel1(TakeoffStillAnim, 1f, false);
        }

        /// <summary>The jump with a state's horizontal speed (StateIdle/stateMove.DoJump: Global.DoJump, then the speed).</summary>
        internal bool JumpAt(bool bUpdating, float speedXY)
        {
            bool B = Global_DoJump(bUpdating);
            Velocity = Velocity * new Vector(0f, 0f, 1f) + Rotation.Vector() * speedXY;
            return B;
        }

        // ------------------------------------------------------------------------------------------------
        // States

        public partial class stateFadeIn
        {
            /// <summary>stateFadeIn.BeginState: the view fades to black over fTimeToFadeInOut, the timer; the hero (the
            /// level's hero actor) is saved; (the wand's silence: sound).</summary>
            public override void BeginState(Actor a)
            {
                var self = (LapiforPawn)a;
                self.CoopCasterLeads();   // FB1210 C11 (co-op, not the original): the caster's view fades, he takes the rabbit
                var fader = self.Spawn(typeof(FadeViewDelegate)) as FadeViewDelegate;
                fader?.Init(1f, 0f, 0f, 0f, self.fTimeToFadeInOut, (HP.Game.HP3.Core.Object.enumMoveType)2);
                self.SetTimer(self.fTimeToFadeInOut, false);
                self.aSavedActor = self.Level.PlayerHeroActor as HPCharacter;
            }

            public override void Tick(Actor a, float dtime) => ((LapiforPawn)a).Global_Tick(dtime);
            public override void EndState(Actor a) { }

            public override void EndPossess(Creatures a, bool bEndNow, Actor Other)
            {
                a.SetTimer(0f, false);
                a.Destroy();
            }

            /// <summary>stateFadeIn.Timer: the view fades back in; an AI controller if none; the hero starts controlling
            /// the creature; the player switches to it (at once); shown, the statue hides, the hero controller hops
            /// (PlayerHopping); EventToSendOnStartCreaturePossess; StateIdle.</summary>
            public override void Timer(Actor a)
            {
                var self = (LapiforPawn)a;
                var fader = self.Spawn(typeof(FadeViewDelegate)) as FadeViewDelegate;
                fader?.Init(0f, 0f, 0f, 0f, self.fTimeToFadeInOut, (HP.Game.HP3.Core.Object.enumMoveType)3);
                if (self.Controller == null) self.CreateKWAIController();
                self.aSavedActor?.PreOnTookControlOfCreature(self);
                (self.Level.PlayerHeroActor as KWPawn)?.SwitchControlToPawn("", self, 0f);
                self.bHidden = false;
                self.aStatue?.OnEvent("hideself");
                self.HeroController?.GotoState("PlayerHopping");
                // **Not the original (labelled, hp3content5):** the cut scenes of the challenge possess the rabbit
                // (sequences tagged LAPIFORPAWN); giving it back goes KWCutController.UnPossess → SwitchToPawn → Possess →
                // Restart → EnterStartState → the pawn's LandMovementState, PlayerWalking — as the scripts read, the rabbit
                // would then no longer get the forward axis (PlayerHopping passes it) and keep its last one. The player's
                // controller re-enters PlayerHopping instead: the rabbit's LandMovementState is PlayerHopping while it is
                // the player's creature (uncertain whether the original differs here; no golden trace).
                self.LandMovementState = "PlayerHopping";
                self.TriggerEvent(self.EventToSendOnStartCreaturePossess, self, self);
                self.GotoState("StateIdle");
            }
        }

        public partial class stateFadeOut
        {
            public override void BeginState(Actor a)
            {
                var self = (LapiforPawn)a;
                var fader = self.Spawn(typeof(FadeViewDelegate)) as FadeViewDelegate;
                fader?.Init(1f, 0f, 0f, 0f, self.fTimeToFadeInOut, (HP.Game.HP3.Core.Object.enumMoveType)2);
                self.SetTimer(self.fTimeToFadeInOut, false);
            }

            public override void EndState(Actor a) { }
            public override bool DoJump(KWPawn self, bool bUpdating) => true;

            public override void Timer(Actor a)
            {
                var self = (LapiforPawn)a;
                var fader = self.Spawn(typeof(FadeViewDelegate)) as FadeViewDelegate;
                fader?.Init(0f, 0f, 0f, 0f, self.fTimeToFadeInOut, (HP.Game.HP3.Core.Object.enumMoveType)3);
                self.SwitchControlToSavedActor();
            }
        }

        public partial class StateInactive
        {
            public override bool IsGoingActiveOrIsActive(ControlCreature self) => false;
        }

        public partial class StateIdle
        {
            public override void BeginState(Actor a) => ((LapiforPawn)a).bPhysicsAnimUpdate = true;

            public override void EndState(Actor a)
            {
                var self = (LapiforPawn)a;
                self.bPhysicsAnimUpdate = false;
                self.TweenOutAnimChannels(0.05f);
                if (self.HeroController != null) self.HeroController.bTurnToAlternatePawnRot = false;
            }

            public override bool DoJump(KWPawn self, bool bUpdating) { var l = (LapiforPawn)self; return l.JumpAt(bUpdating, l.JumpSpeedXYStanding); }

            /// <summary>StateIdle.Tick: forward → the fast turn rate (150000 for 0.15 s; the peel-out sound when the camera
            /// is more than 13000 off: not played), stateMove; backward → StateMoveBackwards.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (LapiforPawn)a;
                self.Global_Tick(dtime);
                if (self.aForward > 0f)
                {
                    self.FastTurnRateTimer = self.Level.TimeSeconds;
                    self.RotationRate.Yaw = 150000;
                    var bc = Hp3Game.GetHeroController(self.XLevel)?.Camera;   // GetBaseCam()
                    if (bc != null && Math.Abs(RotationDir(bc.Rotation.Yaw, self.Rotation.Yaw)) > 13000) self.PlayFXSoundFx(self.FastTurnPeelOutSounds, 114);   // H3.CHK round 3, FxRandom (labelled)
                    self.GotoState("stateMove");
                }
                else if (self.aForward < 0f) self.GotoState("StateMoveBackwards");
            }

            public override void PressedFire(KWPawn self) => ((LapiforPawn)self).HandlePressedFire();

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>StateIdle code: idle 3-4 s, then the rabbit turns to look past the camera (the hero controller's
            /// alternate pawn yaw: away from the camera ± 7000-14000), 0.7 s, then a fidget (6.67 s) or a scratch (1.5-3
            /// s); again.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (LapiforPawn)a;
                switch (pc)
                {
                    case 0:
                        self.bPhysicsAnimUpdate = true;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(self.WalkActorAnims.Idle, 1f, 0.4f);
                        self.Sleep(self.RandRange(3f, 4f));
                        return 1;
                    case 1:
                    {
                        var hc = self.HeroController;
                        if (hc != null) hc.bTurnToAlternatePawnRot = true;
                        var camLoc = hc?.Camera != null ? hc.Camera.Location : Vector.Zero;
                        int yaw = (self.Location - camLoc).Rotation().Yaw;
                        int sign = (self.Rand(30000) % 2) * 2 - 1;
                        float off = sign * self.RandRange(7000f, 14000f);
                        if (hc != null) hc.AlternatePawnRot = UScript.Int(yaw + 32767 + off);
                        self.Sleep(0.7f);
                        return 2;
                    }
                    case 2:
                        if (self.FRand() < 0.5f)
                        {
                            self.TempFloat1 = 1f;
                            self.PlayAnim("Fidget", self.TempFloat1, 0.1f);
                            self.Sleep(200f / 30f / self.TempFloat1);
                        }
                        else
                        {
                            self.TempFloat1 = 1f;
                            self.LoopAnim("FidgetScratch", self.TempFloat1, 0.1f);
                            self.Sleep(self.RandRange(1.5f, 3f));
                        }
                        return 0;
                }
                return Stop;
            }
        }

        public partial class stateMove
        {
            /// <summary>stateMove.BeginState: the forward ground speed, the looping hop from its take-off frame.</summary>
            public override void BeginState(Actor a)
            {
                var self = (LapiforPawn)a;
                self.GroundSpeed = self.GroundSpeedForwards;
                self.LoopAnim(self.WalkActorAnims.MoveLoop, self.WalkAnimRate, 0.05f);
                self.Ue2SetAnimFrame(self.WalkAnimLeaveGround);
                self.AnimLoopCounter = 0;
            }

            public override bool DoJump(KWPawn self, bool bUpdating) { var l = (LapiforPawn)self; return l.JumpAt(bUpdating, l.JumpSpeedXYRunning); }

            /// <summary>stateMove.Tick: in the air → stateJump; backward/none → those states; between the hop's take-off
            /// and landing frames accelerate along the facing (10000), else none.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (LapiforPawn)a;
                self.Global_Tick(dtime);
                if (self.Physics == EPhysics.PHYS_Falling) { self.GotoState("stateJump"); return; }
                if (self.aForward < 0f) { self.GotoState("StateMoveBackwards"); return; }
                else if (self.aForward == 0f) { self.GotoState("StateIdle"); return; }
                float frame = self.Ue2GetAnimFrame();
                if (frame < self.WalkAnimLeaveGround) self.Acceleration = Vector.Zero;
                else if (frame > self.WalkAnimLandGround) self.Acceleration = Vector.Zero;
                else self.Acceleration = self.Rotation.Vector() * 10000f;
            }

            public override void AnimEnd(Actor a)
            {
                var self = (LapiforPawn)a;
                self.AnimLoopCounter++;
                if (self.aForward == 0f) self.GotoState("StateIdle");
                else if (self.aForward < 0f) self.GotoState("StateMoveBackwards");
            }

            public override void PressedFire(KWPawn self) => ((LapiforPawn)self).HandlePressedFire();
        }

        public partial class StateMoveBackwards
        {
            public override void BeginState(Actor a)
            {
                var self = (LapiforPawn)a;
                self.GroundSpeed = self.GroundSpeedBackwards;
                self.LoopAnim(self.WalkActorAnims.MoveBackwards, 1f, 0.2f);
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (LapiforPawn)a;
                self.Global_Tick(dtime);
                if (self.Physics == EPhysics.PHYS_Falling) { self.GotoState("stateJump"); return; }
                if (self.aForward > 0f) { self.GotoState("stateMove"); return; }
                else if (self.aForward == 0f) { self.GotoState("StateIdle"); return; }
                self.Acceleration = self.Rotation.Vector() * -10000f;
            }

            public override void AnimEnd(Actor a)
            {
                var self = (LapiforPawn)a;
                if (self.aForward == 0f) self.GotoState("StateIdle");
                else if (self.aForward > 0f) self.GotoState("stateMove");
                else self.LoopAnim(self.WalkActorAnims.MoveBackwards, 1f, 0.2f);
            }
        }

        public partial class stateJump
        {
            public override void BeginState(Actor a) { }

            /// <summary>
            /// stateJump.Tick: in the air (not a spongify jump) extra gravity, the horizontal direction turned toward the
            /// facing (AirControlAccel), held to JumpSpeedXYStanding without forward input; on the ground forward/backward
            /// → stateMove/StateMoveBackwards; the controller turns to the camera's yaw.
            /// </summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (LapiforPawn)a;
                self.Global_Tick(dtime);
                if (self.Physics == EPhysics.PHYS_Falling)
                {
                    if (!self.bDoingSpongifyJump)
                    {
                        self.Velocity.Z += self.ExtraGravity * dtime;
                        var R = self.Velocity.Rotation();
                        R.Yaw = UScript.Int(R.Yaw + dtime * RotationDir(R.Yaw, self.Rotation.Yaw) * self.AirControlAccel);
                        R.Pitch = 0;
                        self.Velocity = self.Velocity * new Vector(0f, 0f, 1f) + R.Vector() * VSize2d(self.Velocity) * new Vector(1f, 1f, 0f);
                        if (self.aForward <= 0f && VSize2d(self.Velocity) > self.JumpSpeedXYStanding)
                            self.Velocity = self.Velocity * new Vector(0f, 0f, 1f) + Normal(self.Velocity * new Vector(1f, 1f, 0f)) * self.JumpSpeedXYStanding;
                    }
                }
                else if (self.aForward > 0f) self.GotoState("stateMove");
                else if (self.aForward < 0f) self.GotoState("StateMoveBackwards");
                if (self.Controller != null)
                {
                    int camYaw = (self.Controller as KWHeroController)?.Camera?.Rotation.Yaw ?? 0;
                    Hp3Game.TurnToYaw(self.Controller, camYaw);
                }
            }

            public override void AnimEnd(Actor a)
            {
                var self = (LapiforPawn)a;
                if (self.AnimSequence == self.WalkActorAnims.EndJump) self.GotoState("StateIdle");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (LapiforPawn)a;
                if (pc == 0)
                {
                    self.SetPhysics(EPhysics.PHYS_Falling);
                    self.LoopAnim(self.WalkActorAnims.IdleJump, 1f, 0.15f);
                }
                return Stop;
            }
        }

        public partial class stateDig
        {
            /// <summary>stateDig.BeginState: Hermione takes no damage meanwhile (TakeNoDamageTime).</summary>
            public override void BeginState(Actor a)
            {
                var self = (LapiforPawn)a;
                if (self.aSavedActor is HPHeroPawn h) h.TakeNoDamageTime = self.Level.TimeSeconds;
            }

            public override void EndState(Actor a) { }
            public override bool DoJump(KWPawn self, bool bUpdating) => true;

            public override void Tick(Actor a, float dtime)
            {
                var self = (LapiforPawn)a;
                self.Global_Tick(dtime);
                self.Acceleration = Vector.Zero;
                if (self.Level.TimeSeconds - self.StartDigTime > self.DigTime) self.GotoState("StateIdle");
            }

            public override bool AllowEndPossess(HPPawn self, bool bUserIsTryingToEnd) => false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>stateDig code: the dig loop where it can dig (a mound), else the chew (grass).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (LapiforPawn)a;
                if (pc == 0)
                {
                    if (self.aCurrentDigObject != null && self.aCurrentDigObject.CanYaDigIt()) self.LoopAnim("dig", 1f, 0.2f);
                    else self.PlayAnim("Chew", 1f, 0.2f);
                }
                return Stop;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // HGame.ControlCreature / Creatures (the parts the creatures need)

    public partial class ControlCreature
    {
        public virtual bool Global_IsGoingActiveOrIsActive() => false;
        public override void Global_EndPossess(bool bEndNow, Actor Other) { }
        public override bool Global_SaveOnTouchingSavePoint() => false;

        /// <summary>ControlCreature.SwitchControlToSavedActor: EventToSendOnEndCreaturePossess; Destroy.</summary>
        public virtual void SwitchControlToSavedActor() => ControlCreatureSwitchControlToSavedActor();

        internal void ControlCreatureSwitchControlToSavedActor()
        {
            if (!EventToSendOnEndCreaturePossess.IsNone) TriggerEvent(EventToSendOnEndCreaturePossess, this, this);
            Destroy();
        }

        // ------------------------------------------------------------------------------------------------
        // FB1210 C11 (co-op, owner 2026-12-10; **not the original**: HP3 is single player). The original hands the
        // creature to the level's hero (Level.PlayerHeroActor: SwitchControlToPawn from it, the view fades on its
        // controller, it is aSavedActor), so in co-op the host's seat (or whoever led) took the creature a partner had
        // cast. Now the caster leads while his creature lives: when the spell's caster is another player's hero, he becomes
        // the leader (Level.PlayerHeroActor, bIsMainPlayer: the co-op leader rule of KWPawn.SwitchControlToPawn, without
        // carrying the leader's view fade), and the original code that follows hands the creature to him. When the
        // creature is given back (or destroyed before it was taken), the previous leader leads again. One player, or the
        // leader casting: nothing changes.

        /// <summary>FB1210 C11: the pawn whose spell spawned this creature (null: started by an event).</summary>
        public Pawn CoopCaster;

        /// <summary>FB1210 C11: the leader before <see cref="CoopCaster"/> took the lead for this creature (null: unchanged).</summary>
        public HPHeroPawn CoopPrevLead;

        internal void CoopCasterLeads()
        {
            var lead = Level.PlayerHeroActor as HPHeroPawn;
            if (!(CoopCaster is HPHeroPawn caster) || caster == lead || caster.bDeleteMe || lead == null || !lead.bIsMainPlayer) return;
            if (!(Hp3Coop.HumanController(caster) is kwGame.KWHeroController) || caster.Controller is kwGame.KWCutController) return;
            Level.PlayerHeroActor = caster;
            caster.bIsMainPlayer = true;
            lead.bIsMainPlayer = false;
            CoopPrevLead = lead;
        }

        internal void CoopRestoreLead()
        {
            var prev = CoopPrevLead;
            CoopPrevLead = null;
            if (prev == null || prev.bDeleteMe || Hp3Coop.HumanController(prev) == null) return;
            var current = Level.PlayerHeroActor as kwGame.KWPawn;
            if (current == prev || current == this) return;
            Level.PlayerHeroActor = prev;
            prev.bIsMainPlayer = true;
            if (current != null) current.bIsMainPlayer = false;
        }

        /// <summary>FB1210 C11: a creature removed before it was handed back (destroyed while fading in) gives the lead back.</summary>
        public override void Global_Destroyed()
        {
            if (CoopPrevLead != null && Level.PlayerHeroActor != this) CoopRestoreLead();
            base.Global_Destroyed();
        }
    }

    public partial class Creatures
    {
        /// <summary>Creatures.MakeDecision (global): declared without a body.</summary>
        public virtual void Global_MakeDecision(float dtime) { }
    }

    // ------------------------------------------------------------------------------------------------
    // HGame.CreatureController

    // ------------------------------------------------------------------------------------------------
    // HGame.CreatureStatue, LapiforsStatue, DraconisForsStatue

    public partial class CreatureStatue
    {
        /// <summary>CreatureStatue.PostBeginPlay: Super; the statue's sparkle effect.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            ShowFX(true);
        }

        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy) => true;

        /// <summary>CreatureStatue.CanSpawnControlCreature: no control creature going active or active.</summary>
        public virtual bool CanSpawnControlCreature()
        {
            foreach (var a in XLevel.Actors)
                if (a is ControlCreature cc && !cc.bDeleteMe && !cc.bStatic && cc.IsGoingActiveOrIsActive()) return false;
            return true;
        }

        /// <summary>CreatureStatue.ShowFX: the old effect killed; a new one (FancySpawn of VisualFXClass) when shown.</summary>
        public virtual void ShowFX(bool bShow)
        {
            if (VisualFX != null) VisualFX.Kill();
            if (bShow) VisualFX = FancySpawn(VisualFXClass) as HP.Game.HP3.Engine.Emitter;
        }

        /// <summary>CreatureStatue.OnEvent: Super; 'showself' → effect, collision, shown, castable again; 'hideself' → no
        /// effect, hidden, not castable.</summary>
        public override void Global_OnEvent(Name E)
        {
            base.Global_OnEvent(E);
            if (E == "showself")
            {
                ShowFX(true);
                SetCollision(true, true, true);
                bHidden = false;
                vulnerableToClass = Hp3Game.Defaults<HPPawn>(GetType()).vulnerableToClass;
            }
            else if (E == "hideself")
            {
                ShowFX(false);
                bHidden = true;
                vulnerableToClass = null;
            }
        }
    }

    public partial class LapiforsStatue
    {
        /// <summary>
        /// LapiforsStatue.OnHandleSpell: (unless a creature is already active) the spell and the statue stop colliding, a
        /// LapiforPawn is spawned at the statue (its facing) with the statue's possession events, hidden, handed the spell
        /// (it fades in), told its statue; the effect goes; Super.
        /// </summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (!CanSpawnControlCreature()) return true;
            savedSpell = spell;
            savedSpell?.SetCollision(false, false, false);
            SetCollision(false, false, false);
            var A = FancySpawn(typeof(LapiforPawn), null, default, default, Rotation) as LapiforPawn;
            if (A != null)
            {
                A.EventToSendOnEndCreaturePossess = EventToSendOnEndCreaturePossess;
                A.EventToSendOnStartCreaturePossess = EventToSendOnStartCreaturePossess;
                A.bHidden = true;
                A.OnHandleSpell(spell, vHitLocation, castedBy);
                A.aStatue = this;
            }
            ShowFX(false);
            base.Global_OnHandleSpell(spell, vHitLocation, castedBy);
            return true;
        }
    }

    public partial class DraconisForsStatue
    {
        /// <summary>
        /// DraconisForsStatue.OnHandleSpell: (unless a creature is already active) hidden, no collision, not castable, the
        /// spell stops colliding, an AviforPawn (the Draconifors bird) is spawned at the statue with the possession events
        /// and handed the spell (it goes active: the player flies it), told its statue; the effect goes; Super.
        /// </summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (!CanSpawnControlCreature()) return true;
            bHidden = true;
            SetCollision(false, false, false);
            vulnerableToClass = null;
            spell?.SetCollision(false, false, false);
            var A = FancySpawn(typeof(AviforPawn), null, default, default, Rotation) as AviforPawn;
            if (A != null)
            {
                A.EventToSendOnEndCreaturePossess = EventToSendOnEndCreaturePossess;
                A.EventToSendOnStartCreaturePossess = EventToSendOnStartCreaturePossess;
                A.OnHandleSpell(spell, vHitLocation, castedBy);
                A.aStatue = this;
            }
            ShowFX(false);
            base.Global_OnHandleSpell(spell, vHitLocation, castedBy);
            return true;
        }
    }

    // ------------------------------------------------------------------------------------------------
    // HGame.LapiforDigableObject, LapiforDirtMound, LapiforGrassWall

    public partial class LapiforDigableObject
    {
        public virtual bool CanDigMe(Actor A) => false;
        public virtual float GetCurrentDigAmount() => 1f;
        public virtual bool CanYaDigIt() => true;

        /// <summary>LapiforDigableObject.DoGoodieSpawning: (bSpawnGoodies) a hidden jelly-bean spawner 50 above the
        /// bottom and 50 ahead, triggered.</summary>
        public virtual void DoGoodieSpawning()
        {
            if (!bSpawnGoodies) return;
            var at = new Vector(Location.X, Location.Y, Location.Z - CollisionHeight + 50f) + Rotation.Vector() * 50f;
            var gs = FancySpawn(typeof(LapiforGrassWallSpawner), null, default, at, Rotation) as LapiforGrassWallSpawner;
            gs?.Trigger(this, null);
        }
    }

    public partial class LapiforDirtMound
    {
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            eEmitter?.Kill();
        }

        /// <summary>LapiforDirtMound.CanDigMe: level with it (Z within both heights), and within 45 (2D), or within 60
        /// facing it (dot &gt; 0.3).</summary>
        public override bool CanDigMe(Actor A)
        {
            if (Math.Abs((A.Location - Location).Z) > CollisionHeight + A.CollisionHeight) return false;
            var d = A.Location - Location;
            float d2 = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (d2 < 45f) return true;
            if (d2 < 60f && Dot(A.Rotation.Vector(), Normal2D(Location - A.Location)) > 0.3f) return true;
            return false;
        }

        static Vector Normal2D(Vector v) => Normal(new Vector(v.X, v.Y, 0f));

        public override bool CanYaDigIt() => true;

        public partial class StateIdle
        {
            public override void OnEvent(KWPawn self, Name N)
            {
                self.Global_OnEvent(N);
                if (N == "dig") self.GotoState("stateDig");
            }
        }

        public partial class stateDig
        {
            /// <summary>stateDig.BeginState: the dirt effect at its foot; the dig sounds (H3.CHK round 3).</summary>
            public override void BeginState(Actor a)
            {
                var self = (LapiforDirtMound)a;
                self.eEmitter = self.Spawn(self.clsEffectEmitterType, null, default, self.Location - new Vector(0f, 0f, self.CollisionHeight)) as HP.Game.HP3.Engine.Emitter;
                Hp3Game.PlayFXSoundFx(self, self.DigDirtSounds, 115);   // H3.CHK round 3: PlayFX(DigDirtSounds), FxRandom (labelled)
            }

            public override void EndState(Actor a) => ((LapiforDirtMound)a).eEmitter?.Kill();

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>stateDig code: the digging animation (rate 10) to its end; EventToSendWhenDug; no collision, no
            /// physics; the goodies; stateDug.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (LapiforDirtMound)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Digging", 10f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.TriggerEvent(self.EventToSendWhenDug, self, self);
                        self.SetCollision(false, false, false);
                        self.SetPhysics(EPhysics.PHYS_None);
                        self.DoGoodieSpawning();
                        self.GotoState("stateDug");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateDug
        {
            public override void PostLoadGame(KWPawn self, bool bLoadFromSaveGame)
            {
                self.Global_PostLoadGame(bLoadFromSaveGame);
                self.PlayAnim("EndIdle");
            }
        }
    }

    public partial class LapiforGrassWall
    {
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            eEmitter?.Kill();
        }

        /// <summary>LapiforGrassWall.OnGrassEaten: no collision; the goodies unless a destroyed event is set; no state;
        /// Destroy.</summary>
        public virtual void OnGrassEaten()
        {
            SetCollision(false, false, false);
            if (bSpawnGoodies && DestroyedEvent.IsNone) DoGoodieSpawning();
            GotoState(Name.None);
            Destroy();
        }

        /// <summary>LapiforGrassWall.CanDigMe: in its box (X depth radius + the rabbit's + 5, Y within the width): one-sided
        /// — in front (X &gt; 0) facing it (dot −X &gt; 0.7); else from either side facing it or along its axis.</summary>
        public override bool CanDigMe(Actor A)
        {
            GetAxes(Rotation, out var X, out var Y, out _);
            var d = (A.Location - Location) * new Vector(1f, 1f, 0f);
            float fx = Dot(X, d);
            float fy = Dot(Y, d);
            var facing = A.Rotation.Vector();
            if (bOneSided)
            {
                if (fx > 0f && fx < CollisionRadius + A.CollisionRadius + 5f && Math.Abs(Dot(Y, d)) < CollisionWidth && Dot(facing, -X) > 0.7f) return true;
            }
            else if (Math.Abs(fx) < CollisionRadius + A.CollisionRadius + 5f && Math.Abs(fy) < CollisionWidth + A.CollisionRadius + 5f
                     && (Dot(Normal(Location - A.Location), facing) > 0.7f || Math.Abs(Dot(facing, X)) > 0.7f))
                return true;
            return false;
        }

        public override bool CanYaDigIt() => false;

        public partial class StateIdle
        {
            public override void OnEvent(KWPawn self, Name N)
            {
                self.Global_OnEvent(N);
                if (N == "dig") self.GotoState("stateDig");
            }
        }

        public partial class stateDig
        {
            /// <summary>stateDig.BeginState: the chewed animation, a 2 s timer, the eating effect; the eating sounds (H3.CHK round 3).</summary>
            public override void BeginState(Actor a)
            {
                var self = (LapiforGrassWall)a;
                self.PlayAnim("Chewed");
                self.SetTimer(2f, false);
                self.eEmitter = self.Spawn(self.clsEffectEmitterType, null, default, self.Location - new Vector(0f, 0f, self.CollisionHeight)) as HP.Game.HP3.Engine.Emitter;
                Hp3Game.PlayFXSoundFx(self, self.EatGrassSounds, 115);   // H3.CHK round 3: PlayFX(EatGrassSounds), FxRandom (labelled)
            }

            public override void EndState(Actor a) => ((LapiforGrassWall)a).eEmitter?.Kill();
            public override void OnEvent(KWPawn self, Name N) { }
            public override void Timer(Actor a) => ((LapiforGrassWall)a).OnGrassEaten();
        }
    }

    // ------------------------------------------------------------------------------------------------
    // HGame.HPHeroController.PlayerHopping

    public partial class HPHeroController
    {
        /// <summary>
        /// state PlayerHopping extends PlayerWalking: BeginState/EndState — Super(PlayerController) (Engine's PlayerWalking)
        /// and the camera's snap pitch PlayerHoppingCamPitch (back to the default after); PlayerTick — no strafing on the
        /// ground, Super (PlayerWalking), the forward axis passed to the rabbit, the pawn's acceleration cleared (the
        /// rabbit's states move it).
        /// </summary>
        public partial class PlayerHopping
        {
            static PlayerControllerState WalkingNode(Actor a) => (PlayerControllerState)ClassStates.For(a.GetType()).Find("PlayerWalking");

            public override void BeginState(Actor a)
            {
                var self = (HPHeroController)a;
                self.EnginePlayerWalking.BeginState(a);
                self.rSnapRotation.Pitch = self.PlayerHoppingCamPitch;
            }

            public override void EndState(Actor a)
            {
                var self = (HPHeroController)a;
                self.EnginePlayerWalking.EndState(a);
                self.rSnapRotation.Pitch = Hp3Game.Defaults<HPHeroController>(self.GetType()).rSnapRotation.Pitch;
            }

            public override void PlayerTick(PlayerController self, float DeltaTime)
            {
                var c = (HPHeroController)self;
                if (c.Pawn != null && c.Pawn.Physics == EPhysics.PHYS_Walking) c.aStrafe = 0f;
                WalkingNode(c).PlayerTick(self, DeltaTime);
                if (c.KWPawn is LapiforPawn lp) lp.aForward = c.aForward;
                if (c.Pawn != null) c.Pawn.Acceleration = Vector.Zero;
            }

            // Inherited from PlayerWalking (`extends PlayerWalking`, not modelled by the scaffold): forwarded.
            public override void PlayerMove(PlayerController self, float DeltaTime) => WalkingNode(self).PlayerMove(self, DeltaTime);
            public override void ProcessMove(PlayerController self, float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot) =>
                WalkingNode(self).ProcessMove(self, DeltaTime, NewAccel, DoubleClickMove, DeltaRot);
            public override Rotator GetRotationForPawnMove(PlayerController self) => WalkingNode(self).GetRotationForPawnMove(self);
            public override bool NotifyPhysicsVolumeChange(Controller self, PhysicsVolume NewVolume) => WalkingNode(self).NotifyPhysicsVolumeChange(self, NewVolume);
            public override void Jump(PlayerController self, float F) => WalkingNode(self).Jump(self, F);
        }
    }
}
