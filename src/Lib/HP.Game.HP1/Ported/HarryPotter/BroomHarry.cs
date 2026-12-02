using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.BroomHarry (work/hp1/src/HarryPotter/BroomHarry.uc): Harry on his broom (M4.8,
    /// docs/milestones/M4.8.md §2). Flight is state PlayerWalking: the broom inputs (baseHarry input vars, keyboard or mouse)
    /// steer pitch and yaw, Acceleration points along the broom, AirSpeed follows boost/brake/turn deceleration and HP.Sim's
    /// PHYS_Flying (APawn::physFlying) moves him; walls bump him and turn him away. Paths (FlyOnPath/GetOnPath) use the
    /// InterpolationManager. Co-op (AD1, not the original): the broom map is player 1's — possession starts a solo section.
    /// </summary>
    public partial class BroomHarry
    {
        /// <summary>Solo-section reason of the broom levels (co-op AD1, not the original).</summary>
        public static readonly Name SoloBroom = "Broom";

        // Not the original: stand-ins for KW's ModifySound (is the looping broom sound still playing on its slot?) —
        // the audio device answers that in the original; here the end time of the last start is kept.
        public float fBroomSoundEnd, fMainBroomSoundEnd;

        static readonly ObjRef SndBroomLoop = "HPSounds.Quidditch_sfx.Flying_Broom_Loop";
        static readonly ObjRef SndMainBroom = "HPSounds.Quidditch_sfx.broomlp_nl3";
        static readonly ObjRef SndBroomAccel = "HPSounds.Quidditch_sfx.broom_accel";
        static readonly ObjRef SndCrash = "HPSounds.Quidditch_sfx.Q_Harry_Crash";
        static readonly ObjRef[] SndFastWhoosh = { "HPSounds.Quidditch_sfx.fast_whoosh_1", "HPSounds.Quidditch_sfx.fast_whoosh_2", "HPSounds.Quidditch_sfx.fast_whoosh_4" };
        static readonly ObjRef[] SndSlowWhoosh = { "HPSounds.Quidditch_sfx.slow_whoosh_1", "HPSounds.Quidditch_sfx.slow_whoosh_2", "HPSounds.Quidditch_sfx.slow_whoosh_3" };

        // ------------------------------------------------------------------------------------------
        // Begin play

        /// <summary>HarryPotter.BroomHarry.PreBeginPlay: Super; the first GameReferee runs the mini-game.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            Referee = null;
            foreach (var r in AllActors<GameReferee>()) { Referee = r; break; }
        }

        /// <summary>
        /// HarryPotter.BroomHarry.PostBeginPlay: Super; flying physics; Hover layered animation; broom and hit sounds;
        /// forced rotation rates (yaw 20000 through fRotationRateYaw, roll 6000, pitch 24000); mouse sensitivity 1/20000;
        /// control state and reversal statistics cleared; the broom trail particles on the 'BroomTail' bone.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetPhysics(EPhysics.PHYS_Flying);
            PrimaryAnim = "Hover";
            SecondaryAnim = Name.None;
            LoopAnim(PrimaryAnim);
            LookForTarget = null;
            bLookingForTarget = false;
            BroomSound = SndBroomLoop;
            MainBroomSound = SndMainBroom;
            HitSounds[0] = "HPSounds.Quidditch_sfx.Q_Collision1";
            HitSounds[1] = "HPSounds.Quidditch_sfx.Q_Collision2";
            HitSounds[2] = "HPSounds.Quidditch_sfx.Q_Collision3";
            fRotationRateYaw = 20000f;
            RotationRate.Yaw = 50000;
            RotationRate.Roll = 6000;
            RotationRate.Pitch = 24000;
            fBroomSensitivity = 1.0f / 20000.0f;
            fMouseYaw = 0f;
            fMousePitch = 0f;
            bYawUnderMouse = false;
            bPitchUnderMouse = false;
            bLastYawNeg = false;
            bLastPitchNeg = false;
            bAuxBoost = false;
            Deceleration = 0;
            bHasEverBoosted = false;
            bHasEverBraked = false;
            bActioned = false;
            bWasActioning = false;
            bHitWall = false;
            bHittingWall = false;
            fLastTimeAvoidedWall = -1.0f;
            for (int i = 0; i < MAX_REVERSAL_STATS; ++i) fTimesOfLastReversals[i] = -9999.9f;
            iNextReversalStat = 0;
            Trail = (ParticleFX)Spawn(typeof(BroomTrail_02), this);
            // Trail.AttachToOwner('BroomTail'): KW bone attachment; the trail follows through PHYS_Trailer.
            Trail?.SetPhysics(EPhysics.PHYS_Trailer);
        }

        /// <summary>
        /// HarryPotter.BroomHarry.Possess (event when the viewport possesses Harry): flying physics again (falling while
        /// BroomDying), then the referee's OnPlayerPossessed.
        /// </summary>
        public virtual void Possess()
        {
            if (IsInState("BroomDying")) SetPhysics(EPhysics.PHYS_Falling);
            else SetPhysics(EPhysics.PHYS_Flying);
            Referee?.OnPlayerPossessed();
        }

        /// <summary>
        /// HP.Sim possession hook → <see cref="Possess"/> for player 1. Not the original: (1) the HUD of the referee's
        /// HUDType replaces the one Harry.PostBeginPlay spawned (the original spawns the HUD at the first render, after
        /// every PostBeginPlay); (2) co-op AD1: the broom map is player 1's — a solo section starts; co-op Harrys spectate.
        /// </summary>
        public override void OnPlayerPossessed(int slot, bool coopSpawned)
        {
            base.OnPlayerPossessed(slot, coopSpawned);
            if (coopSpawned || slot != 0) return;
            if (HUDType != null && (myHUD == null || myHUD.GetType() != HUDType))
            {
                myHUD?.Destroy();
                myHUD = null;
                SpawnHUD();
            }
            XLevel.BeginSoloSection(SoloBroom);
            Possess();
        }

        /// <summary>
        /// HarryPotter.BroomHarry.PlayerInput: Super; the action button's press edge tells the referee; boost/brake
        /// ever pressed are remembered (the lesson's hint popups).
        /// </summary>
        public override void Global_PlayerInput(float DeltaTime)
        {
            base.Global_PlayerInput(DeltaTime);
            bActioned = false;
            if (bBroomAction != 0)
            {
                if (!bWasActioning)
                {
                    bActioned = true;
                    Referee?.OnActionKeyPressed();
                }
                bWasActioning = true;
            }
            else bWasActioning = false;
            if (bBroomBoost != 0) bHasEverBoosted = true;
            if (bBroomBrake != 0) bHasEverBraked = true;
        }

        // ------------------------------------------------------------------------------------------
        // Operation

        /// <summary>HarryPotter.BroomHarry.SetPrimaryAnimation: switch the looping base animation, re-layer the overlay.</summary>
        public virtual void SetPrimaryAnimation(Name NewPrimaryAnim, float Rate = default, float TweenTime = default, float MinRate = default, EAnimType Type = default, Name RootBone = default)
        {
            if (NewPrimaryAnim != PrimaryAnim)
            {
                PrimaryAnim = NewPrimaryAnim;
                if (!PrimaryAnim.IsNone) LoopAnim(PrimaryAnim, 1f, TweenTime, MinRate);
                if (!SecondaryAnim.IsNone) LoopAnim(SecondaryAnim, 1f, TweenTime);
            }
        }

        /// <summary>HarryPotter.BroomHarry.SetSecondaryAnimation: switch the overlay animation, keep the base one under it.</summary>
        public virtual void SetSecondaryAnimation(Name NewSecondaryAnim, float Rate = default, float TweenTime = default, float MinRate = default, EAnimType Type = default, Name RootBone = default)
        {
            if (NewSecondaryAnim != SecondaryAnim)
            {
                SecondaryAnim = NewSecondaryAnim;
                if (!PrimaryAnim.IsNone) LoopAnim(PrimaryAnim, 1f, TweenTime);
                if (!SecondaryAnim.IsNone) LoopAnim(SecondaryAnim, 1f, TweenTime, MinRate);
            }
        }

        /// <summary>
        /// HarryPotter.BroomHarry.DeterminePrimaryAnim: unless reacting to a wall, roll → Turn_Right/Left, pitch →
        /// Pull_Up/Dive, braking → Brake, boosting → Boost, slow → Hover, else Fly_Forward; the trail blends with speed.
        /// </summary>
        public virtual void DeterminePrimaryAnim()
        {
            float Speed = VSize(Velocity);
            if (!bHitWall)
            {
                int roll = Rotation.Roll & 0xffff, pitch = Rotation.Pitch & 0xffff;
                if (roll > 1000 && roll < 0x8000) SetPrimaryAnimation("Turn_Right", 0f, 1.0f);
                else if (roll < 0x10000 - 1000 && roll > 0x8000) SetPrimaryAnimation("Turn_Left", 0f, 1.0f);
                else if (pitch > 1000 && pitch < 0x8000) SetPrimaryAnimation("Pull_Up", 0f, 1.0f);
                else if (pitch < 0x10000 - 1000 && pitch > 0x8000) SetPrimaryAnimation("Dive", 0f, 1.0f);
                else if (bBroomBrake != 0 && Deceleration < AirSpeedNormal * 0.48f) SetPrimaryAnimation("Brake", 0f, 1.0f);
                else if ((bBroomBoost != 0 || bAuxBoost) && bBroomBrake == 0) SetPrimaryAnimation("Boost", 0f, 1.0f);
                else if (Speed < 50f) SetPrimaryAnimation("Hover", 0f, 0.4f);
                else SetPrimaryAnimation("Fly_Forward", 0f, 1.0f);
            }
            if (Trail != null) Trail.ParentBlend = Math.Min(Speed / 200f, 1f);
        }

        /// <summary>HarryPotter.BroomHarry.SetLookForTarget.</summary>
        public virtual void SetLookForTarget(Actor NewLookForTarget) => LookForTarget = NewLookForTarget;

        /// <summary>HarryPotter.BroomHarry.CatchTarget: catch and hold the target, then fly PathToFlyAfterCatch (state Catching).</summary>
        public virtual void CatchTarget(Actor Target, Name PathToFlyAfterCatch = default)
        {
            TargetToCatch = Target;
            PathAfterCatch = PathToFlyAfterCatch;
            GotoState("Catching");
        }

        /// <summary>HarryPotter.BroomHarry.PlayFastWhooshSound (Rand(3)).</summary>
        public virtual void PlayFastWhooshSound() => PlayTracked(SndFastWhoosh[Rand(3)], Hp1Slot.Misc);

        /// <summary>HarryPotter.BroomHarry.PlaySlowWhooshSound (Rand(3)).</summary>
        public virtual void PlaySlowWhooshSound() => PlayTracked(SndSlowWhoosh[Rand(3)], Hp1Slot.Misc);

        void PlayTracked(ObjRef snd, byte slot, float? volume = null, bool bNoOverride = false, float? radius = null, float? pitch = null)
        {
            PlaySound(snd, slot, volume, bNoOverride, radius, pitch);
            float end = Level.TimeSeconds + GetSoundDuration(snd);
            if (slot == Hp1Slot.Misc) fBroomSoundEnd = snd == BroomSound ? end : 0f;
            else if (slot == Hp1Slot.Interact) fMainBroomSoundEnd = snd == MainBroomSound ? end : 0f;
        }

        /// <summary>Not the original: KW Actor.ModifySound's "was it playing" answer (see <see cref="fBroomSoundEnd"/>).</summary>
        bool SoundStillPlaying(ObjRef snd, byte slot)
        {
            if (slot == Hp1Slot.Misc) return snd == BroomSound && Level.TimeSeconds < fBroomSoundEnd;
            if (slot == Hp1Slot.Interact) return snd == MainBroomSound && Level.TimeSeconds < fMainBroomSoundEnd;
            return false;
        }

        /// <summary>
        /// HarryPotter.BroomHarry.UpdateBroomSound: broom loop volume/pitch from speed (broom_accel while speeding up),
        /// louder and higher with roll and pitch, whooshes at the start of a turn, the quiet main hiss on SLOT_Interact.
        /// Volume/pitch changes of a playing loop (ModifySound) are not modelled; a loop that ended is restarted.
        /// </summary>
        public virtual void UpdateBroomSound()
        {
            float fSpeed = VSize(Velocity);
            float fSpeedFactor = 0f, fTurnFactor = 0f, fVolume, fPitch;
            if (fSpeed < 50f)
            {
                fVolume = 0.0f;
                fPitch = 1.5f;
            }
            else if (fSpeed <= AirSpeedNormal)
            {
                PlayTracked(SndBroomAccel, Hp1Slot.Misc);
                fSpeedFactor = (fSpeed - 50f) / (AirSpeedNormal - 50);
                fVolume = 0.6f * fSpeedFactor;
                fPitch = 0.2f * fSpeedFactor + 1.5f;
            }
            else
            {
                fSpeedFactor = (fSpeed - AirSpeedNormal) / (AirSpeedBoost - AirSpeedNormal);
                fVolume = 0.4f * fSpeedFactor + 0.6f;
                fPitch = 0.15f * fSpeedFactor + 1.7f;
            }
            int roll = Rotation.Roll & 0xffff, pitch = Rotation.Pitch & 0xffff;
            if (roll <= 0x8000) fTurnFactor = roll / 4096.0f;
            else fTurnFactor = (0x10000 - roll) / 4096.0f;
            if (pitch <= 0x8000) fTurnFactor += pitch / 8192.0f;
            else fTurnFactor += (0x10000 - pitch) / 8192.0f;
            fTurnFactor *= 0.5f;
            if (fTurnFactor > 1.0f) fTurnFactor = 1.0f;
            fVolume *= 1.0f + 2.0f * fTurnFactor;
            fPitch *= 1.0f + 1.0f * fTurnFactor;
            if (fTurnFactor > 0f && fTurnFactor < 0.1f)
            {
                if (fSpeedFactor > 0.7f) PlayFastWhooshSound();
                else PlaySlowWhooshSound();
            }
            if (!SoundStillPlaying(MainBroomSound, Hp1Slot.Interact))
                PlayTracked(MainBroomSound, Hp1Slot.Interact, fTurnFactor, true, null, 1.0f);
            if (!SoundStillPlaying(BroomSound, Hp1Slot.Misc))
                PlayTracked(BroomSound, Hp1Slot.Misc, fVolume, true, null, fPitch);
        }

        void StartPath(InterpolationPoint first)
        {
            SetCollision(true, false, false);
            bCollideWorld = false;
            bInterpolating = true;
            SetPhysics(EPhysics.PHYS_None);
            IM = (InterpolationManager)Spawn(typeof(InterpolationManager), this);
            IM?.Init(first, 1.0f, false);
        }

        /// <summary>
        /// HarryPotter.BroomHarry.FlyOnPath: start at the path's point StartPoint (location and rotation), no world
        /// collision, interpolate from its Next; state FlyingOnPath.
        /// </summary>
        public virtual void FlyOnPath(Name CutScenePath, int StartPoint = default)
        {
            if (CutScenePath.IsNone) return;
            foreach (var i in AllActors<InterpolationPoint>(CutScenePath))
            {
                if (i.Position == StartPoint)
                {
                    SetLocation(i.Location);
                    SetRotation(i.Rotation);
                    StartPath(i.Next);
                    break;
                }
            }
            if (IM != null) GotoState("FlyingOnPath");
        }

        /// <summary>HarryPotter.BroomHarry.StopFlyingOnPath: end the path early (IM None first), collide again, back to flying.</summary>
        public virtual void StopFlyingOnPath()
        {
            if (IM != null)
            {
                var stop = IM;
                IM = null;
                stop.FinishedInterpolation(null);
            }
            bCollideWorld = true;
            SetCollision(true, true, true);
            if (IsInState("FlyingOnPath")) GotoState("PlayerWalking");
        }

        /// <summary>
        /// HarryPotter.BroomHarry.GetOnPath: a two-point transition path from here (tangent ±1000 along the heading, current
        /// speed) to the path's point StartPoint, or to the second-closest point when StartPoint is 0 (speed 900); fly it.
        /// </summary>
        public virtual bool GetOnPath(Name Path, int StartPoint = default)
        {
            if (Path.IsNone) return false;
            InterpolationPoint TransPoint = null;
            if (StartPoint != 0)
            {
                foreach (var i in AllActors<InterpolationPoint>(Path))
                    if (i.Position == StartPoint) { TransPoint = i; iTransPoint = i.Position; break; }
            }
            else
            {
                InterpolationPoint ClosestPoint = null;
                float fClosestDistance = 999999.0f, fTransDistance = 999999.0f;
                int iClosestPoint = 0;
                foreach (var i in AllActors<InterpolationPoint>(Path))
                {
                    float fDistance = VSize(Location - i.Location);
                    if (fDistance < fClosestDistance)
                    {
                        fTransDistance = fClosestDistance;
                        TransPoint = ClosestPoint;
                        iTransPoint = iClosestPoint;
                        ClosestPoint = i;
                        fClosestDistance = fDistance;
                        iClosestPoint = i.Position;
                    }
                    else if (fDistance < fTransDistance)
                    {
                        TransPoint = i;
                        fTransDistance = fDistance;
                        iTransPoint = i.Position;
                    }
                }
                if (TransPoint == null)
                {
                    TransPoint = ClosestPoint;
                    iTransPoint = iClosestPoint;
                }
            }
            if (TransPoint == null) return false;
            if (TransPath[1] == null)
            {
                TransPath[1] = Spawn<DynamicInterpolationPoint>();
                TransPath[1].Tag = TransPath[1].ObjectName;
                TransPath[1].Position = 1;
                TransPath[1].bEndOfPath = true;
            }
            TransPath[1].SetLocation(TransPoint.Location);
            TransPath[1].SetRotation(TransPoint.Rotation);
            TransPath[1].DesiredSpeed = 900f;
            TransPath[1].StartControlPoint = TransPoint.StartControlPoint;
            TransPath[1].EndControlPoint = TransPoint.EndControlPoint;
            if (TransPath[0] == null)
            {
                TransPath[0] = Spawn<DynamicInterpolationPoint>(null, TransPath[1].Tag);
                TransPath[0].Position = 0;
                TransPath[0].bEndOfPath = false;
                TransPath[0].Next = TransPath[1];
                TransPath[0].Prev = TransPath[1];
                TransPath[1].Next = TransPath[0];
                TransPath[1].Prev = TransPath[0];
            }
            TransPath[0].SetLocation(Location);
            TransPath[0].SetRotation(Rotation);
            TransPath[0].DesiredSpeed = VSize(Velocity);
            GetAxes(Rotation, out var X, out _, out _);
            TransPath[0].StartControlPoint = 1000.0f * X;
            TransPath[0].EndControlPoint = -1000.0f * X;
            StartPath(TransPath[1]);
            return true;
        }

        /// <summary>HarryPotter.BroomHarry.TakeDamage: only while flying freely (PlayerWalking).</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (IsInState("PlayerWalking")) base.Global_TakeDamage(Damage, EventInstigator, HitLocation, Momentum, DamageType);
        }

        /// <summary>HarryPotter.BroomHarry.KillHarry: fall off the broom (state BroomDying).</summary>
        public override void KillHarry(bool bImmediateDeath)
        {
            this.ClientMessage("I can't go on!!!!");
            GotoState("BroomDying");
        }

        /// <summary>HarryPotter.BroomHarry.PlayinAir: no fall animation on the broom.</summary>
        public override void Global_PlayInAir() { }

        /// <summary>HarryPotter.BroomHarry.PlayWaiting: no idle animations on the broom.</summary>
        public override void Global_PlayWaiting() { }

        /// <summary>HarryPotter.BroomHarry.NoteAnotherReversal: remember the time of a pitch/yaw control reversal (ring of 20).</summary>
        public virtual void NoteAnotherReversal()
        {
            fTimesOfLastReversals[iNextReversalStat] = Level.TimeSeconds;
            ++iNextReversalStat;
            if (iNextReversalStat >= MAX_REVERSAL_STATS) iNextReversalStat = 0;
        }

        /// <summary>HarryPotter.BroomHarry.GetReversalsPerSecond: reversals in the last 2.5 s / 2.5.</summary>
        public virtual float GetReversalsPerSecond()
        {
            int iReversals = 0;
            int iStat = iNextReversalStat;
            do
            {
                if (iStat == 0) iStat = MAX_REVERSAL_STATS;
                --iStat;
                if (Level.TimeSeconds - fTimesOfLastReversals[iStat] > fReversalsStatPeriod) break;
                ++iReversals;
            } while (iReversals < MAX_REVERSAL_STATS);
            return iReversals / fReversalsStatPeriod;
        }

        void RelayerAnims()
        {
            if (!PrimaryAnim.IsNone) LoopAnim(PrimaryAnim, 1f, 1.0f);
            if (!SecondaryAnim.IsNone) LoopAnim(SecondaryAnim, 1f, 1.0f);
        }

        // ------------------------------------------------------------------------------------------
        // States

        /// <summary>state HarryPotter.BroomHarry.PlayerWalking (ignores AltFire, Mount): free flight.</summary>
        public new partial class PlayerWalking
        {
            /// <summary>HarryPotter.BroomHarry.PlayerWalking.BeginState: Super, flying physics.</summary>
            public override void BeginState(Actor a)
            {
                base.BeginState(a);
                a.SetPhysics(EPhysics.PHYS_Flying);
            }

            /// <summary>HarryPotter.BroomHarry.PlayerWalking.PlayerTick: only PlayerMove.</summary>
            public override void PlayerTick(PlayerPawn self, float DeltaTime) => self.PlayerMove(DeltaTime);

            /// <summary>
            /// HarryPotter.BroomHarry.PlayerWalking.PlayerMove: choose keyboard or mouse for pitch and yaw (mouse only with
            /// bAllowBroomMouse; ±1.5 range, yaw deadband 0.5 less 0.3), UpdateRotation, Acceleration 200000 along the broom,
            /// AirSpeed = boost, or normal less a deceleration built up by braking or turning (half the normal speed in
            /// 2.5 s; let go: back in 0.2 s while above 40 %, else 2.5 s), Destination ahead (HitWall filter), animation,
            /// look-around timer for a hidden target, broom sound.
            /// </summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                const float HiDecelRate = 0.2f, DecelRate = 2.5f;
                if (Math.Abs((float)self.bBroomPitchUp) > 0.0005f || Math.Abs((float)self.bBroomPitchDown) > 0.0005f)
                {
                    if (self.bPitchUnderMouse)
                    {
                        self.fMousePitch = 0f;
                        self.bPitchUnderMouse = false;
                    }
                }
                else if (self.bAllowBroomMouse && Math.Abs(self.aBroomPitch) > 0.0005f)
                {
                    if (!self.bPitchUnderMouse) self.bPitchUnderMouse = true;
                }
                if (Math.Abs((float)self.bBroomYawLeft) > 0.0005f || Math.Abs((float)self.bBroomYawRight) > 0.0005f)
                {
                    if (self.bYawUnderMouse)
                    {
                        self.fMouseYaw = 0f;
                        self.bYawUnderMouse = false;
                    }
                }
                else if (self.bAllowBroomMouse && Math.Abs(self.aBroomYaw) > 0.0005f)
                {
                    if (!self.bYawUnderMouse) self.bYawUnderMouse = true;
                }

                if (self.bPitchUnderMouse)
                {
                    if (self.bInvertBroomPitch) self.fMousePitch += self.aBroomPitch * self.fBroomSensitivity;
                    else self.fMousePitch -= self.aBroomPitch * self.fBroomSensitivity;
                    if (self.fMousePitch > 1.5f) self.fMousePitch = 1.5f;
                    else if (self.fMousePitch < -1.5f) self.fMousePitch = -1.5f;
                }
                else
                {
                    self.fPitchControl = 1.0f * self.bBroomPitchUp - 1.0f * self.bBroomPitchDown;
                    if (self.bInvertBroomPitch) self.fPitchControl = -self.fPitchControl;
                }

                if (self.bYawUnderMouse)
                {
                    self.fMouseYaw += self.aBroomYaw * self.fBroomSensitivity;
                    if (self.fMouseYaw > 1.5f) self.fMouseYaw = 1.5f;
                    else if (self.fMouseYaw < -1.5f) self.fMouseYaw = -1.5f;
                    if (self.fMouseYaw > 0.5f) self.fYawControl = self.fMouseYaw - 0.3f;
                    else if (self.fMouseYaw < -0.5f) self.fYawControl = self.fMouseYaw + 0.3f;
                    else self.fYawControl = 0.0f;
                }
                else self.fYawControl = 1.0f * self.bBroomYawRight - 1.0f * self.bBroomYawLeft;

                self.UpdateRotation(DeltaTime, 1f);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.Acceleration = 200000.0f * X;

                if ((self.bBroomBoost != 0 || self.bAuxBoost) && self.bBroomBrake == 0)
                    self.AirSpeed = self.AirSpeedBoost;
                else
                {
                    if (Math.Abs(self.fYawControl) > 0.2f || self.bBroomBrake != 0)
                    {
                        if (self.Deceleration < self.AirSpeedNormal / 2)
                            self.Deceleration = Int(self.Deceleration + ((self.AirSpeedNormal / 2) / DecelRate) * DeltaTime);
                    }
                    else if (self.Deceleration > 0)
                    {
                        if (self.Deceleration > 0.4f * self.AirSpeedNormal)
                            self.Deceleration = Int(self.Deceleration - ((self.AirSpeedNormal / 2) / HiDecelRate) * DeltaTime);
                        else
                            self.Deceleration = Int(self.Deceleration - ((self.AirSpeedNormal / 2) / DecelRate) * DeltaTime);
                        if (self.Deceleration < 0) self.Deceleration = 0;
                    }
                    self.AirSpeed = self.AirSpeedNormal - self.Deceleration;
                }

                self.Destination = (self.AirSpeed * DeltaTime + 0.1f) * X + self.Location;
                self.DeterminePrimaryAnim();

                var look = self.LookForTarget;
                if (look != null && (look.bHidden || !self.CanSee(look)))
                {
                    if (!self.bLookingForTarget)
                    {
                        self.bLookingForTarget = true;
                        self.SetTimer(self.FRand() * 3.0f + 1.0f, false);
                    }
                }
                else if (self.bLookingForTarget)
                {
                    self.bLookingForTarget = false;
                    self.SetTimer(0.0f, false);
                }
                self.UpdateBroomSound();
            }

            /// <summary>
            /// HarryPotter.BroomHarry.PlayerWalking.UpdateRotation: pitch from the mouse (deadband 0.15, limit PitchLimitUp)
            /// or the keys (PitchRate, self-centring without input, clamped to ±60°); reversal statistics; wall avoidance
            /// yaw when the player does not steer; yaw = fRotationRateYaw·dt·control (×4/3 without acceleration) on
            /// ViewRotation; ViewShake; Rotation committed, DesiredRotation = Rotation.
            /// </summary>
            public override void UpdateRotation(PlayerPawn p, float DeltaTime, float maxPitch)
            {
                var self = (BroomHarry)p;
                Rotator NewRotation = self.Rotation;
                float fPitchLimitHi = self.PitchLimitUp * (0x4000 / 90.0f);
                float fPitchLimitLo = 0x10000 - self.PitchLimitDown * (0x4000 / 90.0f);
                if (self.bPitchUnderMouse)
                {
                    float eff;
                    if (self.fMousePitch > 0.15f) { eff = self.fMousePitch - 0.15f; if (eff > 1.0f) eff = 1.0f; }
                    else if (self.fMousePitch < -0.15f) { eff = self.fMousePitch + 0.15f; if (eff < -1.0f) eff = -1.0f; }
                    else eff = 0.0f;
                    if (eff < 0.0f && !self.bLastPitchNeg) { self.NoteAnotherReversal(); self.bLastPitchNeg = true; }
                    else if (eff > 0.0f && self.bLastPitchNeg) { self.NoteAnotherReversal(); self.bLastPitchNeg = false; }
                    NewRotation.Pitch = Int(eff * fPitchLimitHi);
                    NewRotation.Pitch = NewRotation.Pitch & 0xffff;
                }
                else
                {
                    if (self.fPitchControl < 0.0f && !self.bLastPitchNeg) { self.NoteAnotherReversal(); self.bLastPitchNeg = true; }
                    else if (self.fPitchControl > 0.0f && self.bLastPitchNeg) { self.NoteAnotherReversal(); self.bLastPitchNeg = false; }
                    int curPitch = self.Rotation.Pitch & 0xffff;
                    if (Math.Abs(self.fPitchControl) < 0.0005f)
                    {
                        float DeltaPitch = curPitch >= 0x8000 ? 0x10000 - curPitch : curPitch;
                        self.fPitchControl = DeltaPitch / (self.RotationRate.Pitch * DeltaTime);
                        if (self.fPitchControl > 1.0f) self.fPitchControl = 1.0f;
                        if (curPitch < 0x8000) self.fPitchControl = -self.fPitchControl;
                    }
                    NewRotation.Pitch = Int(NewRotation.Pitch + self.RotationRate.Pitch * DeltaTime * self.fPitchControl);
                    NewRotation.Pitch = NewRotation.Pitch & 0xffff;
                    if (NewRotation.Pitch > fPitchLimitHi && NewRotation.Pitch < fPitchLimitLo)
                    {
                        if (self.fPitchControl > 0f) NewRotation.Pitch = Int(fPitchLimitHi);
                        else NewRotation.Pitch = Int(fPitchLimitLo);
                    }
                }

                if (self.fYawControl < 0.0f && !self.bLastYawNeg) { self.NoteAnotherReversal(); self.bLastYawNeg = true; }
                else if (self.fYawControl > 0.0f && self.bLastYawNeg) { self.NoteAnotherReversal(); self.bLastYawNeg = false; }

                if (Math.Abs(self.fYawControl) < 0.0005f)
                {
                    if (self.bHittingWall)
                    {
                        self.fYawControl = self.WallAvoidanceYaw * self.fWallAvoidanceRate / (self.fRotationRateYaw * DeltaTime);
                        self.fLastTimeAvoidedWall = self.Level.TimeSeconds;
                    }
                }
                else self.fLastTimeAvoidedWall = -1.0f;
                self.bHittingWall = false;

                if (self.fYawControl > 1.0f) self.fYawControl = 1.0f;
                else if (self.fYawControl < -1.0f) self.fYawControl = -1.0f;
                float YawVal = self.fRotationRateYaw * DeltaTime * self.fYawControl;
                if (self.Acceleration.IsZero()) YawVal = 4.0f / 3.0f * YawVal;
                self.ViewRotation.Yaw = Int(self.ViewRotation.Yaw + YawVal);
                self.ViewShake(DeltaTime);
                NewRotation.Yaw = self.ViewRotation.Yaw;
                self.SetRotation(NewRotation);
                self.DesiredRotation = self.Rotation;
            }

            /// <summary>
            /// HarryPotter.BroomHarry.PlayerWalking.HitWall: ignore flat ceilings; the first contact plays a collision sound
            /// (volume by speed), takes speed-scaled WallDamage (baseHarry's damage, no hit state), plays Bump and tells the
            /// referee; unless the surface is floor-like, turn away from it along the wall (keep the last direction for 1 s
            /// in corners; at most 135°).
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (BroomHarry)a;
                if (HitNormal.Z < -0.9999f) return;
                if (!self.bHitWall)
                {
                    self.bHitWall = true;
                    float fSpeed = VSize(self.Velocity);
                    float fVolume = fSpeed / self.AirSpeedNormal;
                    self.PlayTracked(self.HitSounds[self.Rand(NUM_HIT_SOUNDS)], Hp1Slot.Interact, fVolume);
                    if (self.WallDamage > 0)
                    {
                        int EffectiveDamage = Int(self.WallDamage * fSpeed / self.AirSpeedNormal);
                        if (EffectiveDamage > 0)
                            self.BaseHarryTakeDamage(EffectiveDamage, self, self.Location, 100f * Normal(self.Velocity), "Collided");
                    }
                    self.PlayAnim("Bump");
                    self.Referee?.OnHitEvent(self);
                }
                if (Math.Abs(HitNormal.Z) >= 0.985f) return;
                self.fWallAvoidanceRate = 1.0f - (Math.Abs(HitNormal.Z) / 0.985f);
                var WallFaceDir = Vector.Cross(HitNormal, new Vector(0f, 0f, 1f));
                var WallFaceRot = ToRotator(WallFaceDir);
                var FlightDir = ToVector(self.Rotation);
                bool bTurnToRight;
                if (self.fLastTimeAvoidedWall != -1.0f && self.Level.TimeSeconds - self.fLastTimeAvoidedWall < fMaxTimeSameAvoidDir)
                    bTurnToRight = self.bLastAvoidanceRight;
                else
                {
                    bTurnToRight = Dot(FlightDir, WallFaceDir) >= 0.0f;
                    self.bLastAvoidanceRight = bTurnToRight;
                }
                if (bTurnToRight)
                {
                    self.WallAvoidanceYaw = (WallFaceRot.Yaw + 1000 - self.Rotation.Yaw) & 0xffff;
                    if (self.WallAvoidanceYaw > 0x6000) self.WallAvoidanceYaw = 0x6000;
                }
                else
                {
                    self.WallAvoidanceYaw = (WallFaceRot.Yaw + 0x8000 - 1000 - self.Rotation.Yaw) & 0xffff;
                    if (self.WallAvoidanceYaw < 0xA000) self.WallAvoidanceYaw = 0xA000;
                    self.WallAvoidanceYaw -= 0x10000;
                }
                self.bHittingWall = true;
            }

            /// <summary>HarryPotter.BroomHarry.PlayerWalking.Timer: look around for the hidden target again later.</summary>
            public override void Timer(Actor a)
            {
                var self = (BroomHarry)a;
                self.PlayAnim("Look", 1f, 1.0f);
                self.SetTimer(self.FRand() * 4.0f + 1.5f, false);
            }

            /// <summary>HarryPotter.BroomHarry.PlayerWalking.AnimEnd: re-layer the animations; the wall reaction is over.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (BroomHarry)a;
                self.RelayerAnims();
                self.bHitWall = false;
            }

            /// <summary>HarryPotter.BroomHarry.PlayerWalking.Touch: the referee hears of everything Harry touches.</summary>
            public override void Touch(Actor a, Actor Other) => ((BroomHarry)a).Referee?.OnTouchEvent((Pawn)a, Other);
        }

        /// <summary>state HarryPotter.BroomHarry.CutIdleing: captured by a cut scene (state code inherited).</summary>
        public new partial class CutIdleing
        {
            /// <summary>HarryPotter.BroomHarry.CutIdleing.PlayerTick: Super, animation and broom sound.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                var self = (BroomHarry)p;
                self.DeterminePrimaryAnim();
                self.UpdateBroomSound();
            }

            /// <summary>HarryPotter.BroomHarry.CutIdleing.AnimEnd: re-layer the animations.</summary>
            public override void AnimEnd(Actor a) => ((BroomHarry)a).RelayerAnims();
        }

        /// <summary>state HarryPotter.BroomHarry.FlyingOnPath: flown along a path (non-interactive).</summary>
        public partial class FlyingOnPath
        {
            /// <summary>HarryPotter.BroomHarry.FlyingOnPath.PlayerTick: Super, view = rotation, animation, sound.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                var self = (BroomHarry)p;
                self.ViewRotation = self.Rotation;
                self.DeterminePrimaryAnim();
                self.UpdateBroomSound();
            }

            /// <summary>HarryPotter.BroomHarry.FlyingOnPath.AnimEnd: re-layer the animations.</summary>
            public override void AnimEnd(Actor a) => ((BroomHarry)a).RelayerAnims();
        }

        /// <summary>state HarryPotter.BroomHarry.Pursue: chase LookForTarget while free-flying (Draco bump, key catch).</summary>
        public partial class Pursue
        {
            /// <summary>HarryPotter.BroomHarry.Pursue.BeginState: messages only.</summary>
            public override void BeginState(Actor a) => ((Pawn)a).ClientMessage("BroomHarry: Begin Pursue");

            /// <summary>
            /// HarryPotter.BroomHarry.Pursue.PlayerTick: Super; target gone → PlayerWalking; turn to the target (physics
            /// rotation), accelerate along the broom at the target's speed ×1 / ×1.25 / ×1.9 by distance (150/300).
            /// </summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                var self = (BroomHarry)p;
                int v = self.FrameVersion;
                var t = self.LookForTarget;
                if (t == null || t.bHidden)
                {
                    self.GotoState("PlayerWalking");
                    if (t == null) return;   // Accessed None in the original: the rest reads zeros
                }
                var TargetDir = t.Location - self.Location;
                self.DesiredRotation = ToRotator(TargetDir);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.Acceleration = 200000.0f * X;
                float d = VSize(TargetDir);
                if (d < 150.0f) self.AirSpeed = VSize(t.Velocity) * 1.0f;
                else if (d < 300.0f) self.AirSpeed = VSize(t.Velocity) * 1.25f;
                else self.AirSpeed = VSize(t.Velocity) * 1.9f;
                self.DesiredSpeed = self.AirSpeed;
                self.ViewRotation = self.Rotation;
                self.DeterminePrimaryAnim();
                self.UpdateBroomSound();
            }

            /// <summary>HarryPotter.BroomHarry.Pursue.EndState: messages only.</summary>
            public override void EndState(Actor a) => ((Pawn)a).ClientMessage("BroomHarry: End Pursue");
        }

        /// <summary>state HarryPotter.BroomHarry.Hit: Bump, then fly on.</summary>
        public new partial class Hit
        {
            /// <summary>HarryPotter.BroomHarry.Hit.PlayerTick: Super, broom sound.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                ((BroomHarry)p).UpdateBroomSound();
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.BroomHarry.Hit state code: PlayAnim Bump, FinishAnim, wall reaction over, PlayerWalking.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BroomHarry)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Bump");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.bHitWall = false;
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.BroomHarry.BroomDying: fall off the broom; the referee hears of the death.</summary>
        public partial class BroomDying
        {
            /// <summary>HarryPotter.BroomHarry.BroomDying.BeginState: messages only.</summary>
            public override void BeginState(Actor a) => ((Pawn)a).ClientMessage("BroomHarry: Begin BroomDying");

            /// <summary>HarryPotter.BroomHarry.BroomDying.PlayerTick: Super, broom sound.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                ((BroomHarry)p).UpdateBroomSound();
            }

            /// <summary>HarryPotter.BroomHarry.BroomDying.Landed: crash sound, the referee's OnPlayersDeath, watchdog off.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (BroomHarry)a;
                self.PlayTracked(SndCrash, Hp1Slot.Interact);
                self.Referee?.OnPlayersDeath();
                self.SetTimer(0.0f, false);
            }

            /// <summary>HarryPotter.BroomHarry.BroomDying.Timer: never reached the ground — dead anyway.</summary>
            public override void Timer(Actor a) => ((BroomHarry)a).Referee?.OnPlayersDeath();

            /// <summary>HarryPotter.BroomHarry.BroomDying.AnimEnd: ignored.</summary>
            public override void AnimEnd(Actor a) { }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.BroomHarry.BroomDying state code: Fall, then the referee's OnPlayerDying, Hang, camera top-down,
            /// falling physics, 10 s watchdog; Loop: Sleep(0.1).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BroomHarry)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Fall");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        {
                            int v = self.FrameVersion;
                            self.Referee?.OnPlayerDying();
                            if (self.FrameVersion != v) return Stop;
                        }
                        self.LoopAnim("Hang");
                        self.Cam?.GotoState("TopDownState");
                        self.SetPhysics(EPhysics.PHYS_Falling);
                        self.SetTimer(10.0f, false);
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.BroomHarry.Catching: reach out and catch TargetToCatch, then hold it.</summary>
        public partial class Catching
        {
            /// <summary>HarryPotter.BroomHarry.Catching.PlayerTick: Super, view = rotation, broom sound.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                var self = (BroomHarry)p;
                self.ViewRotation = self.Rotation;
                self.UpdateBroomSound();
            }

            /// <summary>HarryPotter.BroomHarry.Catching.EndState: messages only.</summary>
            public override void EndState(Actor a) => ((Pawn)a).ClientMessage("BroomHarry: End GetOnPath");

            /// <summary>
            /// HarryPotter.BroomHarry.Catching.FinishedInterpolation: the transition path ended — fly the after-catch path
            /// from the joined point (IPSpeed 900).
            /// </summary>
            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (BroomHarry)a;
                if (self.IM != null)
                {
                    self.IM = null;
                    self.IPSpeed = 900f;
                    self.FlyOnPath(self.PathAfterCatch, self.iTransPoint);
                }
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.BroomHarry.Catching state code: Catch animation; after 0.4 s the target trails his right hand
            /// (PrePivot 0,0,11); after the animation Hold, reversed camera (CamTarget offset −100,10,50), then the
            /// transition onto PathAfterCatch; Loop: Sleep(0.1).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BroomHarry)a;
                switch (pc)
                {
                    case 0:
                        if (self.TargetToCatch == self.LookForTarget) self.SetLookForTarget(null);
                        self.PlayAnim("Catch", 1f, 0.1f);
                        self.Sleep(0.4f);
                        return 100;
                    case 100:
                        {
                            var t = self.TargetToCatch;
                            if (t != null)
                            {
                                t.SetPhysics(EPhysics.PHYS_Trailer);
                                t.SetOwner(self);
                                // t.AttachToOwner('RightHand'): KW bone attachment; PHYS_Trailer follows the owner.
                                t.bTrailerPrePivot = true;
                                t.PrePivot = new Vector(0f, 0f, 11f);
                            }
                        }
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.SetSecondaryAnimation("Hold", 0f, 0.1f);
                        self.Cam?.GotoState("ReverseState");
                        if (self.StandardTarget != null) self.StandardTarget.TargetOffset = new Vector(-100f, 10f, 50f);
                        if (!self.PathAfterCatch.IsNone) self.GetOnPath(self.PathAfterCatch);
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
