using System;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content4: HGame.AviforPawn (work/hp3/src/HGame/AviforPawn.uc) — the creature the hero takes control of and flies:
// Buckbeak in Care of Magical Creatures (HP3_COMC's AviforPawn1, Buckbeak's mesh and the hippogriff's flight values)
// and the Draconifors birds of chapter 2 — with the parts of HGame.ControlCreature/Creatures, HGame.HPCharacter's
// creature control (PreOnTookControlOfCreature, stateControllingCreature) and HGame.HPHeroController's flight state
// (PlayerFlapping, OnEndCreaturePossess) it needs. Possession: OnEvent('GoActive') switches the player to it
// (KWPawn.SwitchControlToPawn) and the hero controller to PlayerFlapping; the flap button (bFlap, held) flaps; the
// camera turns it; StateActive.Tick runs the flight (ProcessWalking/ProcessFalling); the flight path pulls it back
// toward its PathManager's track (ModifyVelocity, from the UE2 physics).
// H3.CHK round 3: PlayFX's sound groups (possessed, flaps, coast, land, shoot, hit) play (FxRandom picks, labelled). Not
// ported (labelled): the wand's silence (PlaySound(silence, SLOT_Talk) on the hero's wand), the motion
// trail effects (SetupMotionFX/SetMotionFXLength: MotionFX emitters), the debug lines (DrawLines). hp3content5: the
// Draconifors flame shot is ported (PressedFire, the fire pickup in Touch, StateActive.PlayFlameShoot, StateFlameshoot;
// DraconisFors.cs); ProcessFlameShoot has no caller in the original, so it stays empty. Animations: PlayFX's animation part on the pawn's main channel (the original plays them on
// DefaultAnimChannel 12 and blends that channel over the physics animation — AnimBlendToAlpha is not modelled; AnimEnd
// of the main channel stands for channel 12's).
namespace HP.Game.HP3.HGame
{
    public partial class AviforPawn
    {
        static int RotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        /// <summary>Core.Object.RotationDiff(B, A): RotationDir(A → B) per component (B − A, shortest way).</summary>
        static Rotator RotationDiff(Rotator B, Rotator A) => KWHeroController.RotationDiff(B, A);

        /// <summary>UnrealScript Min/Max (int natives 249/250): float arguments are truncated to int first.</summary>
        static int IMin(float a, float b) => Math.Min(UScript.Int(a), UScript.Int(b));
        static int IMax(float a, float b) => Math.Max(UScript.Int(a), UScript.Int(b));

        /// <summary>Actor.PlayFX's animation part (KWPawn.PlayFX → Actor.PlayFX): the group's anim if the mesh has it, at
        /// its rate (else fDefaultAnimRate) and tween (else fDefaultTweenTime), looped when bLoop. H3.CHK round 3: the sound
        /// part first (a group of <paramref name="sounds"/>, KWPawn.PlayFXSoundFx: FxRandom picks, labelled).</summary>
        float PlayFXAnim(HP.Game.HP3.Core.Object.AnimGroup anim, System.Collections.Generic.List<HP.Game.HP3.Core.Object.SoundGroup> sounds = null, int salt = 0)
        {
            PlayFXSoundFx(sounds, salt);
            if (anim.anim.IsNone || !HasAnim(anim.anim)) return 0f;
            float fRate = anim.rate <= 0f ? 1f : anim.rate;   // fDefaultAnimRate (Actor default 1; not a sim field)
            float fTween = anim.tweenTime <= 0f ? 0.2f : anim.tweenTime;   // fDefaultTweenTime (Creatures default 0.2)
            if (anim.bLoop) LoopAnim(anim.anim, fRate, fTween);
            else PlayAnim(anim.anim, fRate, fTween);
            return 0f;
        }

        // ------------------------------------------------------------------------------------------------
        // Start-up

        /// <summary>AviforPawn.PreBeginPlay: Super; the upward limit is the normal flap speed; the flap animation's rate.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            UpwardTerminalVelocity = NormalFlapZSpeed;
            if (Flap.rate > 0f) FlapAnimRate = Flap.rate;
        }

        /// <summary>
        /// AviforPawn.PostBeginPlay: Super — Creatures.PostBeginPlay: myRandSeed = FRand(), RandomlyChangeAtts (empty for
        /// AviforPawn), HPPawn.PostBeginPlay, CreateKWAIController — then SetupMotionFX (not ported), with
        /// bUseAccelForFlap BaseMovementRate 350. (Creatures.PostBeginPlay itself stays unported for the other creatures:
        /// its random size/speed re-roll would change them — written out here for this class only.)
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            myRandSeed = FRand();
            RandomlyChangeAtts(myRandSeed);
            HPPawnPostBeginPlay();
            CreateKWAIController();
            SetupMotionFX();
            if (bUseAccelForFlap) BaseMovementRate = 350f;
        }

        public override void RandomlyChangeAtts(float randSeed) { }
        public virtual void SetupMotionFX() { }
        public virtual void SetMotionFXLength(float Scale) { }
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }
        public override bool Global_IsGoingActiveOrIsActive() => true;

        /// <summary>AviforPawn.AllowEndPossess: never while flapping by acceleration (the hippogriff); not within 3 s of a
        /// flame shot; else Super (HPPawn.AllowEndPossess).</summary>
        public override bool Global_AllowEndPossess(bool bUserIsTryingToEnd)
        {
            if (bUseAccelForFlap) return false;
            if (bUserIsTryingToEnd && Level.TimeSeconds - FlameStartShootingTime < 3f) return false;
            return base.Global_AllowEndPossess(bUserIsTryingToEnd);
        }

        /// <summary>AviforPawn.Trigger: toggles following the path.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) { bUsePath = !bUsePath; }

        // ------------------------------------------------------------------------------------------------
        // Possession

        /// <summary>
        /// AviforPawn.OnEvent: Super; 'GoActive' (unless already the player's) — the hero is saved, an AI controller made
        /// if none, the hero starts controlling the creature (stateControllingCreature), the player switches to it
        /// (SwitchControlToPawn over fTimeForCameraSwitch), the hero controller flaps (PlayerFlapping), StateActive;
        /// 'EndCreaturePossess'/'EndCreaturePossessNoFade' → EndPossess; any other event: the active PathManager with
        /// that tag becomes its path (the iterator leaves None when none is active).
        /// </summary>
        public override void Global_OnEvent(Name E)
        {
            base.Global_OnEvent(E);
            if (E == "GoActive")
            {
                if (bIsMainPlayer || Controller is PlayerController) return;
                CoopCasterLeads();   // FB1210 C11 (co-op, not the original): the caster flies the bird
                aSavedActor = Level.PlayerHeroActor as HPCharacter;
                if (Controller == null) CreateKWAIController();
                aSavedActor?.PreOnTookControlOfCreature(this);
                (Level.PlayerHeroActor as KWPawn)?.SwitchControlToPawn("", this, fTimeForCameraSwitch);
                HeroController?.GotoState("PlayerFlapping");
                // **Not the original (labelled, hp3content5; as LapiforPawn's):** a cut scene that possesses the creature
                // hands it back through Possess → Restart → EnterStartState → LandMovementState (PlayerWalking): the
                // forward axis (boost, the down-arrow brake for landing on a perch) would no longer reach it. The
                // controller re-enters PlayerFlapping instead.
                LandMovementState = "PlayerFlapping";
                bWingFlap = false;
                TriggerEvent(EventToSendOnStartCreaturePossess, this, this);
                GotoState("StateActive");
            }
            else if (E == "EndCreaturePossess" || E == "EndCreaturePossessNoFade") EndPossess();
            else if (!E.IsNone)
            {
                PathManager = null;
                foreach (var pm in AllActors<kwGame.PathManager>(E))
                    if (pm.bActive) { PathManager = pm; break; }
            }
        }

        public override bool OnTelepitTouch(TelePit tp) { EndPossess(); return true; }

        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            CoopCaster = castedBy;   // FB1210 C11 (co-op): the player who cast Draconifors flies the bird
            OnEvent("GoActive");
            return true;
        }

        /// <summary>AviforPawn.EndPossess: now, or once it has existed a second.</summary>
        public override void Global_EndPossess(bool bEndNow, Actor Other)
        {
            if (bEndNow || Level.TimeSeconds - CreationTime > 1f) SwitchControlToSavedActor();
        }

        /// <summary>AviforPawn.SwitchControlToSavedActor: (only as the main player) the hero loses the creature, the player
        /// switches back to the hero (PlayerWalking, OnEndCreaturePossess); the statue reappears; Destroy; Super
        /// (ControlCreature: EventToSendOnEndCreaturePossess, Destroy).</summary>
        public override void SwitchControlToSavedActor()
        {
            if (!bIsMainPlayer || aSavedActor == null) return;
            aSavedActor.OnLostControlOfCreature(this);
            SwitchControlToPawn("", aSavedActor);
            aSavedActor.Controller?.GotoState("PlayerWalking");
            (aSavedActor.Controller as HPHeroController)?.OnEndCreaturePossess();
            HeroController = null;
            aStatue?.OnEvent("showself");
            CoopRestoreLead();   // FB1210 C11 (co-op): the level's leader leads again
            if (!EventToSendOnEndCreaturePossess.IsNone) TriggerEvent(EventToSendOnEndCreaturePossess, this, this);
            Destroy();
        }

        /// <summary>AviforPawn.PossessedBy: Super; the start height; the hero controller; EventToSendOnPossess (the
        /// possessed sound: not played).</summary>
        public override void Global_PossessedBy(Controller C)
        {
            base.Global_PossessedBy(C);
            StartGroundZ = Location.Z;
            HeroController = C as HPHeroController;
            TriggerEvent(EventToSendOnPossess, this, this);
            PlayPossessedSound();
        }

        /// <summary>AviforPawn.PlayPossessedSound: PlayFX(PossessedSounds) (H3.CHK round 3; FxRandom picks).</summary>
        public virtual void PlayPossessedSound() => PlayFXSoundFx(PossessedSounds, 101);

        /// <summary>AviforPawn.PreCutPossess: Super; stopped, no physics, no constant acceleration, no roll; StateIdle.</summary>
        public override void Global_PreCutPossess()
        {
            base.Global_PreCutPossess();
            Velocity *= 0f;
            SetPhysics(EPhysics.PHYS_None);
            ConstantAcceleration = Vector.Zero;
            bRollToDesired = false;
            GotoState("StateIdle");
        }

        /// <summary>AviforPawn.PostCutUnPossess: Super; walking, the default constant acceleration, roll; StateActive.</summary>
        public override void Global_PostCutUnPossess()
        {
            base.Global_PostCutUnPossess();
            SetPhysics(EPhysics.PHYS_Walking);
            ConstantAcceleration = Vector.Zero;   // Default.ConstantAcceleration
            bRollToDesired = true;
            GotoState("StateActive");
        }

        public virtual void JumpOffPawn() { Falling(); }   // Super.JumpOffPawn (Pawn: a nudge; not in the KW pawn port)
        public override bool Global_DoJump(bool bUpdating) => false;
        public virtual void BoostSpeed(float Amount) { fCurrentFlapBoost += Amount; }

        /// <summary>AviforPawn.RemindToFlap: the state code's Remind label (Hagrid's two reminder lines).</summary>
        public virtual void RemindToFlap()
        {
            GotoState(GetStateName(), "Remind");
            timeSinceRemind = 0f;
        }

        /// <summary>AviforPawn.Tick (global): Super — Creatures.Tick: KWPawn.Tick, fTimeSinceLastAttack, MakeDecision
        /// (empty) — then the lowest height reached above the start.</summary>
        public override void Global_Tick(float dtime)
        {
            KWPawnTick(dtime);
            fTimeSinceLastAttack += dtime;
            if (Location.Z > StartGroundZ && Location.Z < LastGroundZ) LastGroundZ = Location.Z;
        }

        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is DraconisforsPerch) bInPerchVolume = true;
            else if (Other is DraconisForsFirePowerup fp && fp.CanBeGrabbed())
            {
                // hp3content5: the fire pickup — one flame shot more; the smoke puff at the beak with the first.
                fp.PickedUp();
                FlameAmmo++;
                if (FlameAmmo == 1)
                {
                    SmokePuffEmitter = Spawn(typeof(DragonPuff), this) as HP.Game.HP3.Engine.Emitter;
                    if (SmokePuffEmitter != null) AttachToBone(SmokePuffEmitter, StartSpellBone);
                }
            }
        }

        public override void Global_UnTouch(Actor Other)
        {
            base.Global_UnTouch(Other);
            bInPerchVolume = false;
        }

        public override void Global_Bump(Actor Other) => PlayHitSomething(Other);
        public override void Global_HitWall(Vector HitNormal, Actor Wall) => PlayHitSomething(Wall);

        /// <summary>AviforPawn.PlayHitSomething: the hit animation once per new obstacle (its sounds: not played).</summary>
        public virtual void PlayHitSomething(Actor hitAct)
        {
            if (LastBumped != hitAct) PlayFXAnim(HitSomethingAnim, HitSomethingSounds, 102);
            LastBumped = hitAct;
        }

        public virtual bool CanPickupInventory(HP.Game.HP3.Engine.Pickup aPickup) =>
            aPickup is HPPickup hp ? bCanPickupInventory && hp.bNonHPHeroPawnCanPickup : bCanPickupInventory;
        public virtual Pawn GetAlternatePickupActor() => HeroController?.Pawn;

        /// <summary>AviforPawn.PressedFire (hp3content5): with fire ammo — Hermione takes no damage meanwhile, one shot used,
        /// the shooting time, the flame shot (PlayFlameShoot: StateActive's); the smoke puff goes with the last.</summary>
        public override void Global_PressedFire()
        {
            if (FlameAmmo <= 0) return;
            if (aSavedActor is HPHeroPawn h) h.TakeNoDamageTime = Level.TimeSeconds;
            FlameAmmo--;
            FlameStartShootingTime = Level.TimeSeconds;
            bDoFlameShoot = true;
            PlayFlameShoot();
            if (FlameAmmo == 0) SmokePuffEmitter?.Kill();
        }

        /// <summary>AviforPawn.PlayFlameShoot (global): empty.</summary>
        public virtual void Global_PlayFlameShoot() { }

        // ------------------------------------------------------------------------------------------------
        // StateActive: the flight

        public partial class StateActive
        {
            public override void WingFlap(Creatures a) { var self = (AviforPawn)a; self.bWingFlap = true; self.fFlapTimer = 0f; }

            /// <summary>StateActive.BeginState: falling → Falling, else Landed; the 1 s timer.</summary>
            public override void BeginState(Actor a)
            {
                var self = (AviforPawn)a;
                if (self.Physics == EPhysics.PHYS_Falling) self.Falling();
                else self.Landed(Vector.Zero);
                self.SetTimer(1f, true);
            }

            public override void EndState(Actor a)
            {
                var self = (AviforPawn)a;
                Hp3Game.GetHeroController(self.XLevel)?.Camera?.CamTarget?.SetPitchOffset(0);
                self.SetTimer(0f, false);
            }

            public override void Timer(Actor self) { }

            public override void FaceRotation(KWPawn self, Rotator NewRotation, float DeltaTime) => self.Controller?.TurnToRot(NewRotation);

            /// <summary>StateActive.Tick: the global tick; with a player controller: the flap timer, ProcessWalking or
            /// ProcessFalling, the flap consumed, the held flap button flaps again (bHoldButtonToFlap, savedBFlap).</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (AviforPawn)a;
                self.Global_Tick(dtime);
                if (!(self.Controller is PlayerController)) return;
                self.fFlapTimer += dtime;
                if (self.Physics == EPhysics.PHYS_Walking) self.ProcessWalking(dtime);
                else if (self.Physics == EPhysics.PHYS_Falling) self.ProcessFalling(dtime);
                self.bWingFlap = false;
                if (self.bHoldButtonToFlap && self.Controller is HPHeroController hc && hc.savedBFlap != 0) self.WingFlap();
            }

            public override void DrawLines(AviforPawn self, HP.Game.HP3.Engine.HUD HUD) { }

            /// <summary>StateActive.ProcessWalking: on the ground a flap launches (forward LaunchFlySpeed2d, up
            /// InitialFlapZSpeed, falling, the flap animation); else walking forward by aForward (bCanMoveOnGround), level.</summary>
            public override void ProcessWalking(AviforPawn self, float dtime)
            {
                self.HeroController?.Camera?.CamTarget?.SetPitchOffset(0);
                if (self.bWingFlap)
                {
                    self.TimeLeftGround = self.Level.TimeSeconds;
                    self.fFlapTimer = 1f;
                    self.Velocity = self.Rotation.Vector() * self.LaunchFlySpeed2d;
                    self.Velocity.Z += self.InitialFlapZSpeed;
                    self.LastGroundZ = self.Location.Z;
                    if (self.LastGroundZ < self.StartGroundZ) self.LastGroundZ = self.StartGroundZ;
                    self.SetPhysics(EPhysics.PHYS_Falling);
                    self.Falling();
                    self.PlayFlap(1f, 0f);
                }
                else
                {
                    GetAxes(self.Rotation, out var X, out _, out _);
                    self.Acceleration = self.bCanMoveOnGround ? X * self.aForward : Vector.Zero;
                    if (self.HeroController != null)
                    {
                        self.HeroController.DesiredRotation.Roll = 0;
                        self.HeroController.DesiredRotation.Pitch = 0;
                    }
                    self.DesiredRotation.Roll = 0;
                    self.DesiredRotation.Pitch = 0;
                }
            }

            public override void PlaySmallFlap(AviforPawn self)
            {
                self.SmallFlap.tweenTime = self.AnimSequence == self.SmallFlap.anim ? 0.05f : 0.1f;
                self.PlayFXAnim(self.SmallFlap, self.FlapSounds, 103);
            }

            /// <summary>StateActive.PlayFlap: the flap animation unless one is already playing (bNoFlapAnimInterrupt).</summary>
            public override void PlayFlap(AviforPawn self, float Speed, float tween)
            {
                if (Speed <= 0f) Speed = 1f;
                if (!self.bNoFlapAnimInterrupt || (self.AnimSequence != self.Flap.anim && self.AnimSequence != self.SmallFlap.anim) || self.AnimRate == 0f)
                    self.PlayFXAnim(self.Flap, self.FlapSounds, 104);
                self.SetMotionFXLength(1f);
            }

            /// <summary>
            /// StateActive.ProcessFalling: the flight. The average flap interval; by acceleration (bUseAccelForFlap, the
            /// hippogriff): the upward speed capped (int Min), the flap's upward acceleration dying away (int Max) after
            /// 0.1 s; a flap — weaker the higher above the last ground (MaxFlyHeight) and the faster it already climbs — sets
            /// the constant acceleration up by FlapAmount·FlapAcceleration (or, without bUseAccelForFlap: a parachute flap
            /// after fTimeBeforeParachuteFlap, a speed kick, weaker once tired). The terminal velocity by the camera pitch;
            /// horizontal speed toward the desired one (boost forward, slow backward, perch) along the facing (or, with
            /// bAccelToFlySpeed, along the body axes with the flap boost and lateral damping); extra gravity. Roll into the
            /// turn (2× the yaw difference, ±fMaxRollByDegrees); pitch fixed (the camera's pitch offset follows the climb)
            /// unless bAllowPitch.
            /// </summary>
            public override void ProcessFalling(AviforPawn self, float dtime)
            {
                var hc = self.HeroController;
                self.timeSinceRemind = 0f;
                self.fAvgFlapLearnRate = Math.Clamp(dtime * 1f, 0f, 1f);
                self.fAvgFlapTime = (1f - self.fAvgFlapLearnRate) * Math.Clamp(self.fAvgFlapTime, 0f, 1f) + self.fAvgFlapLearnRate * self.fFlapTimer;
                if (self.bUseAccelForFlap)
                {
                    self.Velocity.Z = IMin(self.Velocity.Z, self.UpwardTerminalVelocity);
                    if (self.fFlapTimer > 0.1f)
                        self.ConstantAcceleration.Z = IMax(self.ConstantAcceleration.Z - self.ConstantAcceleration.Z * 1f / self.fTimeToKillFlapAccel * dtime, 0f);
                }
                if (self.bWingFlap)
                {
                    float FlapAmount;
                    float S = self.Location.Z - self.LastGroundZ;
                    if (self.MaxFlyHeight > 0f)
                    {
                        FlapAmount = Math.Clamp(S / self.MaxFlyHeight, 0f, 1f);
                        FlapAmount = -FlapAmount * FlapAmount + 1f;
                    }
                    else FlapAmount = 1f;
                    if (self.fFlapTimeScaler > 0f && self.fAvgFlapTime > 0f)
                        FlapAmount = Math.Clamp(self.fFlapTimeScaler / self.fAvgFlapTime, self.FlapScaleRange.Min, self.FlapScaleRange.Max);
                    FlapAmount *= -self.Velocity.Z / self.NormalFlapZSpeed + 1f;
                    if (FlapAmount < 0f) FlapAmount = 0f;
                    if (self.bUseAccelForFlap)
                    {
                        if (FlapAmount < 0f) FlapAmount = 0.8f;
                        self.ConstantAcceleration = new Vector(0f, 0f, FlapAmount * self.FlapAcceleration);   // Default (0) + (0,0,…)
                        self.PlayFlap();
                    }
                    else if (self.fTimeBeforeParachuteFlap > 0f && self.fFlapTimer > self.fTimeBeforeParachuteFlap && self.Velocity.Z < 0f)
                    {
                        self.Velocity.Z = 0f;
                        self.PlayFlap(1f, 0.1f);
                    }
                    else if (self.TimeBeforeGetTired == 0f || self.Level.TimeSeconds - self.TimeLeftGround < self.TimeBeforeGetTired)
                    {
                        self.Velocity.Z += FlapAmount * self.NormalFlapZSpeed;
                        self.PlayFlap(1f, 0f);
                    }
                    else
                    {
                        self.Velocity.Z += FlapAmount * self.NormalFlapZSpeed * 0.2f;
                        self.PlayFlap(0.5f, 0.2f);
                    }
                }
                int camPitch = hc?.Camera != null ? hc.Camera.rCurrRotation.Pitch : 0;
                float TerminalVelocity = KWPawn.FClampScale(camPitch, 0f, -14000f, self.TerminalVelocityNoPitch, self.TerminalVelocityFullPitch);
                float TwoDSpeedScale = KWPawn.FClampScale(camPitch, -14000f, -10000f, 0f, 1f);
                if (self.Velocity.Z < -TerminalVelocity) self.Velocity.Z += 1000f * dtime;
                if (!self.bAccelToFlySpeed)
                {
                    var V = self.Velocity * new Vector(1f, 1f, 0f);
                    float S = VSize(V);
                    if (self.aForward > 10f) self.DesiredSpeed = self.BoostFlySpeed2d;
                    else if (self.aForward < -10f) self.DesiredSpeed = self.MinFlySpeed2d;
                    else self.DesiredSpeed = self.NormalFlySpeed2d;
                    if (self.bInPerchVolume) self.DesiredSpeed = 50f;
                    if (S < self.DesiredSpeed) S += self.TwoDFlyAccelRate * dtime;
                    else if (S > self.DesiredSpeed)
                    {
                        S -= self.bInPerchVolume ? self.TwoDFlyAccelRate * 2.5f * dtime : self.TwoDFlyAccelRate * dtime;
                        if (S < self.MinFlySpeed2d) S = self.MinFlySpeed2d;
                    }
                    if (S > self.BoostFlySpeed2d) S = self.BoostFlySpeed2d;
                    V = Normal(self.Rotation.Vector() * new Vector(1f, 1f, 0f)) * S * TwoDSpeedScale;
                    self.Velocity.X = V.X;
                    self.Velocity.Y = V.Y;
                    self.Velocity.Z += self.ExtraGravity * dtime;
                }
                else
                {
                    var R0 = self.Rotation;
                    R0.Roll = 0;
                    GetAxes(R0, out var X, out var Y, out var Z);
                    float S = Dot(self.Velocity, X);
                    self.SetMotionFXLength(IMax((S - self.NormalFlySpeed2d) / self.NormalFlySpeed2d, 0f));
                    if (self.aForward > 10f) self.DesiredSpeed = self.BoostFlySpeed2d;
                    else if (self.aForward < -10f) self.DesiredSpeed = self.MinFlySpeed2d;
                    else self.DesiredSpeed = self.NormalFlySpeed2d;
                    if (self.bWingFlap && self.fCurrentFlapBoost < self.NormalFlapForwardBoost) self.fCurrentFlapBoost = self.NormalFlapForwardBoost;
                    else self.fCurrentFlapBoost -= self.FlapBoostFalloff * dtime;
                    self.fCurrentFlapBoost = IMax(self.fCurrentFlapBoost, 0f);
                    self.DesiredSpeed += self.fCurrentFlapBoost;
                    if (S < self.DesiredSpeed) self.Velocity += X * Math.Min(self.TwoDFlyAccelRate * dtime, self.DesiredSpeed - S);
                    else if (S > self.DesiredSpeed) self.Velocity += X * Math.Max(-self.TwoDFlyAccelRate * dtime, self.DesiredSpeed - S);
                    float fMomentumTransfer = Math.Clamp(Dot(self.Velocity, Y), -self.fLateralSpeedFalloff * dtime, self.fLateralSpeedFalloff * dtime);
                    self.Velocity += -(Y * fMomentumTransfer);
                    fMomentumTransfer = Math.Clamp(Dot(self.Velocity, Z), -self.fLateralSpeedFalloff * dtime, self.fLateralSpeedFalloff * dtime);
                    if (!self.bAllowFall) self.Velocity += -(Z * fMomentumTransfer);
                    if (S < self.MinFlySpeed2d) self.Velocity += X * (self.MinFlySpeed2d - S);
                    if (S > self.BoostFlySpeed2d + self.NormalFlapForwardBoost) self.Velocity -= X * (S - (self.BoostFlySpeed2d + self.NormalFlapForwardBoost));
                    if (self.Velocity.Z < -TerminalVelocity) self.Velocity.Z = Math.Min(X.Z * self.DesiredSpeed, -TerminalVelocity);
                }
                int diff = RotationDir(self.Rotation.Yaw, self.Controller.DesiredRotation.Yaw);
                var R = self.Rotation;
                R.Roll = 2 * diff;
                R.Roll = Math.Clamp(R.Roll, UScript.Int(-self.fMaxRollByDegrees * 182.045f), UScript.Int(self.fMaxRollByDegrees * 182.045f));
                if (hc != null) hc.DesiredRotation.Roll = R.Roll;
                self.DesiredRotation.Roll = R.Roll;
                if (self.bAllowPitch)
                {
                    if (hc != null) hc.DesiredRotation.Pitch = Math.Clamp(hc.DesiredRotation.Pitch, -14000, 1000);
                }
                else
                {
                    if (hc != null) hc.DesiredRotation.Pitch = 0;
                    hc?.Camera?.CamTarget?.SetPitchOffset(UScript.Int(self.Velocity.Z * self.CamPitchForFallScalar));
                }
            }

            /// <summary>
            /// StateActive.ModifyVelocity (event, from the UE2 physics): following its path (bUsePath, an active PathManager
            /// that has it on the path, a player): outside the tether while falling → pulled toward the perimeter (at most
            /// 8× its distance per second), the outward velocity removed, the speed along the track set to DesiredSpeed,
            /// the controller turned 5×/s toward the track (with a 0.3 pull to the path); and whenever the facing is more
            /// than trackLockFrustrum.Yaw off the track direction, the controller's yaw is turned by that difference.
            /// </summary>
            public override void ModifyVelocity(KWPawn a, float dtime, Vector oldVec)
            {
                var self = (AviforPawn)a;
                var PM = self.PathManager;
                if (!(self.bUsePath && PM != null && PM.bActive && PM.OnPath(self) && !(self.Controller is AIController))) return;
                var C = self.Controller;
                var nearestPointOnPerim = PM.NearestPointOnPerimeter(self);
                var ClosestPointOnPath = PM.ClosestPointOnPath(self);
                float distFromPath = VSize(self.Location - ClosestPointOnPath);
                float PerimeterSize = VSize(ClosestPointOnPath - nearestPointOnPerim);
                float distFromPerimeter = VSize(self.Location - nearestPointOnPerim);
                var vTrackDir = PM.GetDirByActor(self);
                if (distFromPath > PerimeterSize + 1f && self.Physics == EPhysics.PHYS_Falling)
                {
                    var pathBack = vTrackDir + Normal(ClosestPointOnPath - self.Location) * 0.3f;
                    self.SetLocation(self.Location + Normal(nearestPointOnPerim - self.Location) * IMin(distFromPerimeter * dtime * 8f, distFromPerimeter));
                    var outward = Normal(self.Location - nearestPointOnPerim);
                    if (Dot(self.Velocity, outward) > 0f) self.Velocity -= outward * Dot(self.Velocity, outward);
                    self.Velocity += vTrackDir * (self.DesiredSpeed - Dot(self.Velocity, vTrackDir));
                    if (C != null) C.DesiredRotation += Scale(RotationDiff(ToRotator(pathBack), C.DesiredRotation), 5f * dtime);
                }
                var rTrackDir = ToRotator(vTrackDir);
                if (C == null) return;
                int directionDiff = RotationDir(C.DesiredRotation.Yaw, rTrackDir.Yaw);
                if (Math.Abs(directionDiff) > self.trackLockFrustrum.Yaw) C.DesiredRotation.Yaw += directionDiff;
            }

            /// <summary>rotator * float (UnrealScript): each component scaled and truncated.</summary>
            static Rotator Scale(Rotator r, float f) => new Rotator(UScript.Int(r.Pitch * f), UScript.Int(r.Yaw * f), UScript.Int(r.Roll * f));

            public override void ProcessFalling_old(AviforPawn self, float dtime) => Unported.Call("HGame.AviforPawn.StateActive.ProcessFalling_old");
            public override void ProcessFlameShoot(AviforPawn self, float dtime) { }
            /// <summary>StateActive.PlayFlameShoot (hp3content5): the idle; a DraconisForsFireSpell spawned and attached to the
            /// beak bone, launched; in the air the fire-in-the-air animation (its sounds: not played), on the ground
            /// StateFlameshoot.</summary>
            public override void PlayFlameShoot(AviforPawn self)
            {
                self.PlayIdle();
                self.FlameSpell = self.SpawnSpell(typeof(DraconisForsFireSpell));
                if (self.FlameSpell != null)
                {
                    self.AttachToBone(self.FlameSpell, self.StartSpellBone);
                    self.FlameSpell.Launch();
                }
                if (self.Physics == EPhysics.PHYS_Falling) self.PlayFXAnim(self.FireAir, self.ShootSounds, 105);
                else self.GotoState("StateFlameshoot");
            }

            /// <summary>StateActive.Landed: physics animation back on, idle, the landing animation; a perch sets the ground.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (AviforPawn)a;
                self.bPhysicsAnimUpdate = true;
                self.PlayFXAnim(self.Land, self.LandSounds, 106);
                if (self.bInPerchVolume) self.LastGroundZ = self.Location.Z;
                self.bInPerchVolume = false;
            }

            public override bool CanPlayFidgets(KWPawn self) => self.Physics == EPhysics.PHYS_Walking;

            /// <summary>StateActive.AnimEnd: in the air the flap repeats while flapping, else the glide (main channel for
            /// channel 12, labelled above).</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (AviforPawn)a;
                if (self.Physics != EPhysics.PHYS_Falling) return;
                if (self.bWingFlap) self.PlayFlap(1f);
                else self.PlayFXAnim(self.Coast, self.CoastSounds, 107);
            }

            /// <summary>StateActive.Falling (event): physics animation off, the glide.</summary>
            public override void Falling(Actor a)
            {
                var self = (AviforPawn)a;
                self.bPhysicsAnimUpdate = false;
                self.PlayFXAnim(self.Coast, self.CoastSounds, 108);
            }

            static readonly string[] _labels = { "Begin", "Remind" };
            public override string[] Labels => _labels;

            /// <summary>StateActive code: on the ground every 0.1 s the reminder count grows; after timeToRemind s → Remind:
            /// Hagrid's two lines (Pc_hag_COMCIntro_40, _42), each waited out.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (AviforPawn)a;
                switch (pc)
                {
                    case 0:
                        if (self.Physics == EPhysics.PHYS_Walking)
                        {
                            self.timeSinceRemind += 0.1f;
                            if (self.timeSinceRemind > self.timeToRemind) { self.RemindToFlap(); return Stop; }
                        }
                        self.Sleep(0.1f);
                        return 0;
                    case 1:   // Remind:
                        self.Sleep(self.GetKwPawnFromTag("Hagrid")?.DeliverLocalizedDialog("Pc_hag_COMCIntro_40", true) ?? 0f);
                        return 2;
                    case 2:
                        self.Sleep(self.GetKwPawnFromTag("Hagrid")?.DeliverLocalizedDialog("Pc_hag_COMCIntro_42", true) ?? 0f);
                        return 0;
                }
                return Stop;
            }
        }

        public partial class StateFlameshoot
        {
            public override void Tick(Actor a, float dtime) { var self = (AviforPawn)a; if (self.Physics == EPhysics.PHYS_Walking) self.Velocity *= new Vector(0f, 0f, 1f); }
            public override void WingFlap(Creatures self) { self.GotoState("StateActive"); self.WingFlap(); }
            public override bool AllowEndPossess(HPPawn self, bool bUserIsTryingToEnd) => false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>StateFlameshoot code (hp3content5): the fire-on-the-ground animation to its end (on the main channel:
            /// AnimBlendToAlpha of channel 12 not modelled, labelled above), StateActive.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (AviforPawn)a;
                switch (pc)
                {
                    case 0:
                        self.PlayFXAnim(self.FireGround, self.ShootSounds, 109);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("StateActive");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class HPPawn
    {
        /// <summary>HPPawn.PostBeginPlay's body (Super = KWPawn.PostBeginPlay; the embedded companion target) callable
        /// from a creature whose Creatures.PostBeginPlay is written out (AviforPawn).</summary>
        internal void HPPawnPostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (bEmbedCompanionCastTarget) EmbedCompanionCastTarget(vulnerableToClass);
        }
    }

    public partial class HPCharacter
    {
        /// <summary>HPCharacter.PreOnTookControlOfCreature: stop a cast that cannot aim; the creature; StartCasting into
        /// stateControllingCreature (the hero stands casting at it).</summary>
        public virtual void PreOnTookControlOfCreature(ControlCreature A)
        {
            if (!CanCastAim()) StopCasting();
            aControlledCreature = A;
            StartCasting(null, 0f, "stateControllingCreature");
        }

        public virtual void Global_OnLostControlOfCreature(KWPawn A) { }

        public partial class stateControllingCreature
        {
            /// <summary>stateControllingCreature.EndState: Super (StateCasting's), no creature.</summary>
            public override void EndState(Actor a)
            {
                var self = (HPCharacter)a;
                CastingNode(self).EndState(a);
                self.aControlledCreature = null;
            }

            public override void OnLostControlOfCreature(HPCharacter self, KWPawn A)
            {
                self.GotoState(Name.None);
                self.StopCasting();
            }

            public override void StopCasting(HPCharacter self) { }

            // Inherited from StateCasting (`extends StateCasting`, not modelled by the scaffold): forwarded.
            public override void BeginState(Actor a) => CastingNode(a).BeginState(a);
            public override void Tick(Actor a, float DeltaTime) => CastingNode(a).Tick(a, DeltaTime);
            static HPCharacterState CastingNode(Actor a) => (HPCharacterState)ClassStates.For(a.GetType()).Find("StateCasting");

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>stateControllingCreature code: the controller turns to the creature.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HPCharacter)a;
                if (pc == 0 && self.aControlledCreature != null) (self.Controller as AIController)?.TurnToActor(self.aControlledCreature);
                return Stop;
            }
        }
    }

    public partial class HPHeroController
    {
        /// <summary>HGame.HPHeroController's input byte bFlap (the flap button held: InputFrame.bFlap).</summary>
        protected override void ReadInput(InputFrame f, float DeltaSeconds)
        {
            bFlap = f.bFlap;
            base.ReadInput(f, DeltaSeconds);
            // hp3content5: defuser.ini "Space/RightMouse = Jump | EndCOMCPopup | WingFlap | bWingFlap" — the press also runs
            // exec WingFlap (the Draconifors bird flaps per press: bHoldButtonToFlap false).
            if (f.ExecJump) WingFlap();
            // hp3content11: defuser.ini "Enter = Use | BypassCutscene | EndCreaturePossess" (InputFrame.ExecHp3Use).
            if ((f.ExecCustom & InputFrame.ExecHp3Use) != 0) EndCreaturePossess();
        }

        /// <summary>HPHeroController.EndCreaturePossess (exec): not in a cut scene (the player-control check too); the
        /// controlled creature allows it (bUserIsTryingToEnd); its EndPossess. (PlayerFlappingHippo: empty, below.)</summary>
        public virtual void Global_EndCreaturePossess()
        {
            if (bInCutScene(true)) return;
            if (!(Pawn is HPPawn hp) || !hp.AllowEndPossess(true)) return;
            (KWPawn as Creatures)?.EndPossess();
        }

        public partial class PlayerFlappingHippo
        {
            /// <summary>PlayerFlappingHippo.EndCreaturePossess: empty (Buckbeak's flight is not ended by the key).</summary>
            public override void EndCreaturePossess(HPHeroController self) { }
        }

        /// <summary>HPHeroController.WingFlap (exec): not in a cut scene; a creature flaps.</summary>
        public virtual void WingFlap()
        {
            if (bInCutScene()) return;
            if (KWPawn is Creatures c) c.WingFlap();
        }

        /// <summary>HPHeroController.OnEndCreaturePossess: PlayerWalking; the hero stops casting.</summary>
        public virtual void OnEndCreaturePossess()
        {
            GotoState("PlayerWalking");
            (Pawn as HPCharacter)?.StopCasting();
        }

        /// <summary>state PlayerFlapping extends PlayerWalking: no fire, the mouse not inverted, arrow-key pitch only with
        /// bAllowPitch in the air, no ground movement for a creature that cannot move on the ground, the forward axis
        /// passed to the AviforPawn every tick.</summary>
        public partial class PlayerFlapping
        {
            static PlayerControllerState WalkingNode(Actor a) => (PlayerControllerState)ClassStates.For(a.GetType()).Find("PlayerWalking");

            public override void Fire(PlayerController self, float F) { }
            public override bool InvertMouse(KWHeroController self) => false;
            public override bool ArrowKeysPitch(KWHeroController self) => self.KWPawn != null && self.KWPawn.bAllowPitch && self.Pawn.Physics != EPhysics.PHYS_Walking;

            public override void PlayerMove(PlayerController self, float DeltaTime)
            {
                if (self.Pawn != null && self.Pawn.Physics == EPhysics.PHYS_Walking && self.Pawn is AviforPawn av && !av.bCanMoveOnGround) return;
                WalkingNode(self).PlayerMove(self, DeltaTime);
            }

            public override void PlayerTick(PlayerController self, float DeltaTime)
            {
                var c = (HPHeroController)self;
                if (c.Pawn != null && c.Pawn.Physics == EPhysics.PHYS_Walking) c.aStrafe = 0f;
                WalkingNode(c).PlayerTick(self, DeltaTime);
                if (c.KWPawn is AviforPawn av) av.aForward = c.aForward;
            }

            public override bool SetPause(HPHeroController self, bool bPause)
            {
                self.bFlap = 0;
                self.savedBFlap = 0;
                return WalkingNode(self) is HPHeroControllerState s ? s.SetPause(self, bPause) : false;
            }

            // Inherited from PlayerWalking (`extends PlayerWalking`, not modelled by the scaffold): forwarded.
            public override void ProcessMove(PlayerController self, float DeltaTime, Vector NewAccel, byte DoubleClickMove, Rotator DeltaRot) =>
                WalkingNode(self).ProcessMove(self, DeltaTime, NewAccel, DoubleClickMove, DeltaRot);
            public override Rotator GetRotationForPawnMove(PlayerController self) =>
                WalkingNode(self).GetRotationForPawnMove(self);
            public override bool NotifyPhysicsVolumeChange(Controller self, PhysicsVolume NewVolume) =>
                WalkingNode(self).NotifyPhysicsVolumeChange(self, NewVolume);
            public override void Jump(PlayerController self, float F) =>
                WalkingNode(self).Jump(self, F);
            public override void BeginState(Actor self) => WalkingNode(self).BeginState(self);
            public override void EndState(Actor self) => WalkingNode(self).EndState(self);
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>The UE2 physics' ModifyVelocity event (HP.Sim Pawn.Ue2ModifyVelocity) → the state-dispatched one.</summary>
        protected override void Ue2ModifyVelocity(float DeltaTime, Vector OldVelocity) => ModifyVelocity(DeltaTime, OldVelocity);

        /// <summary>kwGame.KWPawn.ModifyVelocity (event): sliding on the ground and moving backwards against the slide
        /// direction → the speed boosted along it (sliding: Sliding.cs).</summary>
        public virtual void Global_ModifyVelocity(float DeltaTime, Vector OldVelocity)
        {
            if (Physics == EPhysics.PHYS_Walking && bIsSliding)
            {
                if (Math.Abs(RotationDir(Velocity.Rotation().Yaw, SlideDirectionYaw)) > 16385)
                {
                    var R = new Rotator(0, SlideDirectionYaw, 0);
                    Velocity = R.Vector() * VSize(OldVelocity) * 200f;
                }
            }
        }

        static int RotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }
    }
}
