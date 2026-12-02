using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.Harry (work/hp1/src/HarryPotter/Harry.uc), global functions of the movement subset:
    /// begin-play wiring of the camera, DoJump, UpdateRotation, Mount, animation selection and the sounds that draw
    /// random numbers (the RNG sequence is shared, so every FRand/Rand of the original is kept).
    /// Each member cites Package.Class.Function. Not ported: spells, damage, HUD, dialog, inventory, cut-scene hooks.
    /// </summary>
    public partial class Harry
    {
        // ------------------------------------------------------------------------------------------
        // Begin play

        /// <summary>HarryPotter.Harry.PreSetMovement (replaces Engine.Pawn's): walk, jump, swim, doors, specials; no fly.</summary>
        public override void PreSetMovement()
        {
            bCanJump = true;
            bCanWalk = true;
            bCanSwim = true;
            bCanFly = false;
            bCanOpenDoors = true;
            bCanDoSpecial = true;
        }

        /// <summary>HarryPotter.Harry.PreBeginPlay: Super.PreBeginPlay(); find the narrator, or spawn one (HPDialog.Narrator).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            theNarrator = null;
            foreach (var n in AllActors<HPBase.baseNarrator>()) { theNarrator = n; break; }
            if (theNarrator == null) theNarrator = Spawn<HPDialog.Narrator>();
        }

        /// <summary>
        /// HarryPotter.Harry.PostBeginPlay: Super.PostBeginPlay(); viewClass(class'BaseCam', true); makeCamTarget(); the
        /// blob shadow (Shadow = Spawn(ShadowClass), HarryShadow). The wand, HUD and starting spell are created by
        /// Harry.Magic.cs; then the upper-body anim channel (cHarryAnimChannel on 'harry spine1', M4.1).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bShowMenu = false;
            MagicPostBeginPlay_Wand();              // Harry.Magic.cs
            iFireSeedCount = 0;
            ViewClassBaseCam();
            makeCamTarget();
            if (ShadowClass != null) Shadow = Spawn(ShadowClass, this);
            MagicPostBeginPlay_HudAndSpells();      // Harry.Magic.cs
            HarryAnimChannel = (cHarryAnimChannel)CreateAnimChannel(typeof(cHarryAnimChannel), EAnimType.AT_Replace, "harry spine1");
            HarryAnimChannel?.SetOwner(this);
        }

        /// <summary>
        /// Engine.PlayerPawn.ViewClass(class'BaseCam', bQuiet=true) as used by Harry.PostBeginPlay: the first BaseCam
        /// becomes the view target, behind view on.
        /// </summary>
        void ViewClassBaseCam()
        {
            foreach (var c in AllActors<BaseCam>())
            {
                if ((Actor)c == this) continue;
                ViewTarget = c;
                break;
            }
            bBehindView = ViewTarget != null;
        }

        /// <summary>HarryPotter.Harry.makeCamTarget: spawn the camera's look-at target 50 units ahead.</summary>
        public virtual void makeCamTarget()
        {
            var targetOffset = new Vector(50f, 0f, 0f);
            Vector tloc = Rot(targetOffset, ViewRotation);
            tloc = tloc + Location;
            StandardTarget = (CamTarget)Spawn(typeof(CamTarget), this, default, tloc);
            if (StandardTarget == null)
            {
                tloc = Rot(targetOffset, ViewRotation) + Location;
                StandardTarget = (CamTarget)Spawn(typeof(CamTarget), this, default, tloc);
            }
            if (StandardTarget == null)
            {
                GotoState("playerwalking");
                return; // the original then dereferences None (accessed none) and continues with no effect
            }
            StandardTarget.P = this;
            StandardTarget.TargetOffset.Y = 0f;
            StandardTarget.TargetOffset.X = 100f;
            StandardTarget.TargetOffset.Z = 0f;
            StandardTarget.GotoState("seeking");
        }

        /// <summary>HarryPotter.Harry.Timer: empty.</summary>
        public override void Global_Timer() { }

        /// <summary>HarryPotter.Harry.DebugState: writes the state name to the HUD debug strings (no simulation effect).</summary>
        public virtual void DebugState() { }

        // ------------------------------------------------------------------------------------------
        // Movement

        /// <summary>HarryPotter.Harry.DoJump.</summary>
        public override void Global_DoJump(float F)
        {
            if (bKeepStationary) return;
            if (Physics == EPhysics.PHYS_Walking)
            {
                if (!bUpdating) PlayOwnedSound(JumpSound, 5 /*SLOT_Talk*/, 1.5f, true, 1200f, 1f);
                // Level.Game.Difficulty > 0 → MakeNoise: AI hearing only, not ported.
                MountDelta = Location;
                if (VSize2D(Velocity) > 0f) PlayAnim("jump2");
                else PlayAnim("jump");
                float TmpJumpZ = JumpZ;
                foreach (var a in AllActors<baseProps>())
                {
                    if (a.bSuperJump
                        && VSize2D(a.Location - Location) < a.CollisionRadius + CollisionRadius
                        && Abs(a.Location.Z + CollisionHeight - Location.Z) < 100f)
                    {
                        TmpJumpZ *= a.JumpMultiplier;
                        break;
                    }
                }
                Velocity.Z += TmpJumpZ;
                if (Base != Level && Base != null) Velocity += Base.Velocity;
                SetPhysics(EPhysics.PHYS_Falling);
            }
        }

        /// <summary>HarryPotter.Harry.UpdateRotation (called from PlayerWalking and playeraiming).</summary>
        public override void Global_UpdateRotation(float DeltaTime, float maxPitch)
        {
            if (Physics == EPhysics.PHYS_Falling) return;
            float FastRotRate = 70000f;
            float YawVal;
            int RotDist;

            DesiredRotation = ViewRotation;
            ViewRotation.Pitch += Int(32f * DeltaTime * aLookUp);
            ViewRotation.Pitch = ViewRotation.Pitch & 65535;
            if (ViewRotation.Pitch > 18000 && ViewRotation.Pitch < 49152)
            {
                if (aLookUp > 0f) ViewRotation.Pitch = 18000;
                else ViewRotation.Pitch = 49152;
            }

            if (aTurn > turnRate) aTurn = turnRate;
            else if (aTurn < -turnRate) aTurn = -turnRate;

            if (IsInState("PlayerWalking") && bScreenRelativeMovement)
            {
                RotDist = (ScreenRelativeMovementYaw - ViewRotation.Yaw) % 65536;
                if (RotDist < 32768)
                {
                    YawVal = FastRotRate * DeltaTime;
                    if (YawVal > RotDist) YawVal = RotDist;
                }
                else
                {
                    RotDist = 65536 - RotDist;
                    YawVal = FastRotRate * DeltaTime;
                    if (YawVal > RotDist) YawVal = RotDist;
                    YawVal = -YawVal;
                }
            }
            else
            {
                if (Acceleration == Vector.Zero) YawVal = 32f * DeltaTime * aTurn;
                else YawVal = 24f * DeltaTime * aTurn;
            }

            if (bConstrainYaw && YawVal == 0f)
            {
                ViewRotation.Yaw = ViewRotation.Yaw & 65535;
                RotDist = Int(5500f * DeltaTime);
                if (ViewRotation.Yaw < 32767) YawVal = -System.Math.Min(RotDist, ViewRotation.Yaw);
                else YawVal = System.Math.Min(RotDist, 65536 - ViewRotation.Yaw);
            }

            ViewRotation.Yaw += Int(YawVal);

            if (bConstrainYaw)
            {
                ViewRotation.Yaw = ViewRotation.Yaw & 65535;
                if (ViewRotation.Yaw < 32767 && ViewRotation.Yaw > ConstrainYawVariance) ViewRotation.Yaw = ConstrainYawVariance;
                else if (ViewRotation.Yaw >= 32767 && ViewRotation.Yaw < 65536 - ConstrainYawVariance) ViewRotation.Yaw = 65536 - ConstrainYawVariance;
            }

            // Remember pre-shake; apply the view shake delta to the camera actor.
            Rotator newRotation = ViewRotation;
            ViewShake(DeltaTime);
            if (ViewTarget != null)
            {
                newRotation = ViewTarget.Rotation + ViewRotation - newRotation;
                newRotation.Roll = newRotation.Roll & 0xffff;
                ViewTarget.SetRotation(newRotation);
            }

            newRotation = Rotation;
            newRotation.Yaw = ViewRotation.Yaw;
            newRotation.Pitch = ViewRotation.Pitch;
            if (newRotation.Pitch > maxPitch * RotationRate.Pitch && newRotation.Pitch < 65536f - maxPitch * RotationRate.Pitch)
            {
                if (ViewRotation.Pitch < 32768) newRotation.Pitch = Int(maxPitch * RotationRate.Pitch);
                else newRotation.Pitch = Int(65536f - maxPitch * RotationRate.Pitch);
            }
            SetRotation(newRotation);
        }

        /// <summary>HarryPotter.Harry.Mount (event from APawn::Mount): remember the destination and start the climb.</summary>
        public override void Global_Mount(Vector Delta)
        {
            // Destination stores the target (moveTo is not used here).
            Destination = Location + Delta;
            MountBase = Base;
            if (Physics == EPhysics.PHYS_Falling)
            {
                bFallingMount = true;
                GotoState("FallingMount");
            }
            else
            {
                bFallingMount = false;
                GotoState("Mounting");
            }
        }

        // ------------------------------------------------------------------------------------------
        // Animation (HarryAnimType is passed as EAnimType; HP.Sim plays the main channel only)

        /// <summary>HarryPotter.Harry.PlayTurning.</summary>
        public override void Global_PlayTurning() => PlayAnim("Turn", 1f, -1f, HarryAnimType);

        /// <summary>
        /// Set while <see cref="Global_TweenToRunning"/> hands a walking Harry to TweenToWalking (the walk-tween cycle guard).
        /// </summary>
        bool _inWalkTween;

        /// <summary>
        /// HarryPotter.Harry.TweenToRunning. A walking Harry (bIsWalking: bRun or bDuck held) is handed to TweenToWalking,
        /// which neither Harry nor baseHarry overrides: Engine.Pawn.TweenToWalking calls TweenToRunning again, an endless
        /// cycle in the original too. The original has no latch for it: UObject::ProcessInternal (Core.dll!0x43190) counts
        /// nested script calls and at the 251st logs "infinite script recursion" as NAME_Critical, which FFrame::Serialize
        /// (Core.dll!0x31a00) sends to GError — a fatal error. The shipped game never gets there: DefUser.ini aliases
        /// Walking (Button bRun) but binds no key to it, and the only duck binding (Joy4) makes Harry crouch first
        /// (PlayerWalking checks bIsCrouching before bIsWalking).
        /// </summary>
        public override void Global_TweenToRunning(float tweentime)
        {
            BaseEyeHeight = 40.75f; // Default.BaseEyeHeight (HarryPotter.Harry.default.BaseEyeHeight)
            // Not the original (modern option: the remake binds a walk button): the second entry from the walking hand-off
            // tweens to the run/strafe animation below instead of recursing until the original's fatal script-recursion error.
            if (bIsWalking && !_inWalkTween)
            {
                _inWalkTween = true;
                try { TweenToWalking(0.1f); }
                finally { _inWalkTween = false; }
                return;
            }
            GetAxes(Rotation, out var X, out var Y, out _);
            Vector Dir = Normal(Acceleration);
            if (Dot(Dir, X) < 0.75f && Dir != Vector.Zero)
            {
                // strafing or backing up
                if (Dot(Dir, X) < -0.75f)
                {
                    PlayAnim("runback", 0.9f, tweentime, HarryAnimType);
                    bMovingBackwards = true;
                }
                else if (Dot(Dir, Y) > 0f) PlayAnim("StrafeRight", 0.9f, tweentime, HarryAnimType);
                else PlayAnim("StrafeLeft", 0.9f, tweentime, HarryAnimType);
            }
            else
            {
                PlayAnim("run", 0.9f, tweentime, HarryAnimType);
                bMovingBackwards = false;
            }
        }

        /// <summary>
        /// HarryPotter.Harry.PlayRunning. Note the original's backwards case halves the world-space Velocity.X
        /// every time the loop restarts (seen in the step24_back trace).
        /// </summary>
        public override void Global_PlayRunning()
        {
            BaseEyeHeight = 40.75f; // Default.BaseEyeHeight
            ClearMessages = true;
            GetAxes(Rotation, out var X, out var Y, out _);
            Vector Dir = Normal(Acceleration);
            if (Dot(Dir, X) < 0.75f && Dir != Vector.Zero)
            {
                if (Dot(Dir, X) < -0.75f)
                {
                    LoopAnim("runback", 1f, -1f, 0f, HarryAnimType);
                    bMovingBackwards = true;
                    // Not the original (modern controls, owner 2026-11-13): no world-X halving while strafing modern.
                    if (!ModernActive) Velocity.X = Velocity.X / 2f;
                }
                else if (Dot(Dir, Y) > 0f) LoopAnim("StrafeRight", 1f, -1f, 0f, HarryAnimType);
                else LoopAnim("StrafeLeft", 1f, -1f, 0f, HarryAnimType);
            }
            else
            {
                LoopAnim("run", 1f, -1f, 0f, HarryAnimType);
                bMovingBackwards = false;
            }
        }

        /// <summary>
        /// K5 (owner 2026-11-13). Not the original, World option (the Unity game sets it; tests and goldens run without it):
        /// the scream needs a deep fall (falling faster than <see cref="FallScreamSpeed"/> uu/s, about a 200-unit drop
        /// under the default zone gravity). The original plays it at the first PlayInAir while falling — also after an
        /// ordinary jump whose animation ends before landing — and never resets bPlayedFallSound.
        /// </summary>
        public const string DeepFallScreamOption = "hp1.fallScream.deepOnly";
        public const float FallScreamSpeed = 600f;

        /// <summary>HarryPotter.Harry.PlayinAir: fall sound once (bPlayedFallSound is never reset), loop 'fall'.</summary>
        public override void Global_PlayInAir()
        {
            if (Physics == EPhysics.PHYS_Falling)
            {
                if (!bPlayedFallSound && (XLevel == null || !XLevel.HasOption(DeepFallScreamOption) || Velocity.Z < -FallScreamSpeed))
                {
                    bPlayedFallSound = true;
                    PlaySound("HPSounds.HAR_emotes.falldeep2");
                }
            }
            LoopAnim("fall");
        }

        /// <summary>HarryPotter.Harry.PlayDuck.</summary>
        public override void Global_PlayDuck()
        {
            BaseEyeHeight = 0f;
            TweenAnim("SneakF", 0.25f);
        }

        /// <summary>HarryPotter.Harry.PlayCrawling.</summary>
        public override void Global_PlayCrawling()
        {
            BaseEyeHeight = 0f;
            LoopAnim("SneakF");
        }

        /// <summary>HarryPotter.Harry.PlayWaiting: idle choice (FRand draws in the original order).</summary>
        public override void Global_PlayWaiting()
        {
            if (Mesh.IsNone) return;
            WaitingCount++;
            if (WaitingCount < 2)
            {
                LoopAnim("breath", 0.4f + 0.4f * FRand(), 0.25f, 0f, HarryAnimType);
                return;
            }
            if (FRand() < 0.3f) LoopAnim("breath", 0.4f + 0.4f * FRand(), 0.25f, 0f, HarryAnimType);
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("Look", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("Scratch", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("Scratch", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("lookwand", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("adjustglasses", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("look2", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("look3", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else if (FRand() < 0.03f) { WaitingCount = 0; PlayAnim("look4", 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType); }
            else LoopAnim("breath", 0.4f + 0.4f * FRand(), 0.25f, 0f, HarryAnimType);
        }

        /// <summary>HarryPotter.Harry.TweenToWaiting: LoopAnim('breath', , tweentime, , HarryAnimType).</summary>
        public override void Global_TweenToWaiting(float tweentime) => LoopAnim("breath", 1f, tweentime, 0f, HarryAnimType);

        // ------------------------------------------------------------------------------------------
        // Sounds (presentation events; kept for their random draws)

        /// <summary>
        /// The HPSounds footstep set (three variations) for a floor texture's FootstepSound, as the switch in
        /// HarryPotter.Harry.PlayFootStep / HPBase.baseChar.PlayFootStep lists them (compiled object paths: the sounds
        /// live in the FootSteps.Events group of HPSounds.u).
        /// </summary>
        public static ObjRef FootstepSound(EFootstepSound surface, int variation)
        {
            string set = surface switch
            {
                EFootstepSound.FOOTSTEP_Rug => "rug",
                EFootstepSound.FOOTSTEP_Wood => "wood",
                EFootstepSound.FOOTSTEP_cave => "cave",
                EFootstepSound.FOOTSTEP_cloud => "cloud",
                EFootstepSound.FOOTSTEP_wet => "wet",
                EFootstepSound.FOOTSTEP_grass => "grass",
                EFootstepSound.FOOTSTEP_metal => "metal",
                _ => "stone",
            };
            return "HPSounds.FootSteps.Events.HAR_foot_" + set + variation;
        }

        /// <summary>
        /// HarryPotter.Harry.PlayFootStep (anim notify): water step in a water zone; else the floor texture 128 below
        /// (TraceTexture) picks the set by its FootstepSound — wood when no texture is hit — and FRand one of three;
        /// SLOT_None, volume 1, radius 1000, pitch 0.9.
        /// </summary>
        public virtual void PlayFootStep()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, Hp1Slot.Interact, 1f, false, 1000f, 1f);
                return;
            }
            var HitTexture = TraceTexture(Location + new Vector(0f, 0f, -128f), Location, out _);
            var surface = HitTexture.IsNone ? EFootstepSound.FOOTSTEP_Wood : TextureFootstepSound(HitTexture);
            float decision = FRand();
            int v = decision < 0.34f ? 1 : decision < 0.67f ? 2 : 3;
            PlaySound(FootstepSound(surface, v), Hp1Slot.None, 1f, false, 1000f, 0.9f);
        }

        /// <summary>HarryPotter.Harry.PlayLandedSound: volume from fTimeInAir/fFallingZ, Rand(5) picks the grunt.</summary>
        public virtual void PlayLandedSound()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, Hp1Slot.Interact, 1f, false, 1000f, 1f);
                return;
            }
            // The original also traces the floor texture here and picks a HAR_Landing_<surface> sound, but overwrites it
            // with the grunt below before playing anything (TraceTexture has no side effects), so it is not computed.
            float vol;
            if (fTimeInAir < 1f) vol = 0.3f * fTimeInAir;
            else vol = 0.3f + (fTimeInAir - 1f) * 0.7f / 0.5f;
            if (Location.Z < fFallingZ - 40f) vol *= 2f;
            ObjRef step = default;
            switch (Rand(5))
            {
                case 0: step = "HPSounds.Har_Emotes.landing1"; break;
                case 1: step = "HPSounds.Har_Emotes.landing2"; break;
                case 2: step = "HPSounds.Har_Emotes.landing3"; break;
                case 3: step = "HPSounds.Har_Emotes.landing4"; break;
                case 4: step = "HPSounds.Har_Emotes.landing5"; break;
            }
            PlaySound(step, Hp1Slot.Misc, vol, false, 1000f);
        }
    }
}
