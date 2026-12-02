using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.PlayerPawn (HP1 work/hp1/src/Engine/PlayerPawn.uc, KW-modified): the input and movement path
    /// (PlayerInput, UpdateRotation, state PlayerWalking: PlayerTick/PlayerMove/ProcessMove/Landed/AnimEnd, DoJump,
    /// Jump, UpdateEyeHeight, CheckBob, ViewShake). Network replication, menus, weapons and cheats are not ported.
    /// UnrealScript float maths rounds each operation to single precision (script natives store float results), and
    /// float→int assignments truncate; both are reproduced here.
    /// </summary>
    public partial class PlayerPawn : Pawn
    {
        /// <summary>Local player slot driving this pawn (UE1 PlayerPawn.Player != None), -1 = none.</summary>
        public int PlayerIndex = -1;
        /// <summary>Spawned for a co-op slot by SimHost (destroyed when the player leaves). Not the original.</summary>
        public bool bCoopSpawned;

        // Input variables (input float / input byte)
        public float aBaseX, aBaseY, aBaseZ, aMouseX, aMouseY, aForward, aTurn, aStrafe, aUp, aLookUp, aExtra4, aExtra3, aExtra2, aExtra1, aExtra0;
        public byte bStrafe, bSnapLevel, bLook, bFreeLook, bRun, bDuck, bFire, bAltFire, bExtra0, bExtra1, bExtra2, bExtra3;

        public bool bAdmin, bLookUpStairs, bSnapToLevel, bAlwaysMouseLook = true, bAutoJump, bKeyboardLook;
        public bool bWasForward, bWasBack, bWasLeft, bWasRight, bEdgeForward, bEdgeBack, bEdgeLeft, bEdgeRight;
        public bool bIsCrouching, bShakeDir, bAnimTransition, bIsTurning, bFrozen, bBadConnectionAlert, bInvertMouse;
        public bool bShowScores, bShowMenu, bSpecialMenu, bWokeUp, bPressedJump, bUpdatePosition, bDelayedCommand, bRising;
        public bool bReducedVis, bCenterView, bMaxMouseSmoothing = true, bMouseZeroed, bReadyToPlay, bNoFlash = true, bNoVoices;
        public bool bMessageBeep = true, bZooming, bJustFired, bJustAltFired, bIsTyping, bFixedCamera, bNeverAutoSwitch, bJumpStatus, bUpdating, bCheatsEnabled;

        public float DodgeClickTimer;
        public float DodgeClickTime = 0.25f;
        public float Bob = 0.016f;
        public float LandBob, AppliedBob;
        public float bobtime;
        public Actor ViewTarget;
        public float DesiredFOV = 90f;
        public float DefaultFOV = 90f;
        /// <summary>
        /// Engine.PlayerPawn.Handedness (travel globalconfig; HP1 default -1, work/hp1/defaults/HarryPotter/harry.txt):
        /// Weapon.setHand mirrors the weapon's view/fire offsets by it.
        /// </summary>
        public float Handedness = -1f;
        public float shaketimer;
        public int shakemag;
        public float shakevert;
        public float maxshake;
        public float verttimer;
        public ObjRef JumpSound;
        public float ZoomLevel;
        public float MouseSensitivity = 3f;
        public float SmoothMouseX, SmoothMouseY, BorrowedMouseX, BorrowedMouseY;
        public float MouseSmoothThreshold = 0.07f;
        public float MouseZeroTime;
        public float aSideMove;
        public float aForMove;
        public Rotator TargetViewRotation;
        public float TargetEyeHeight;

        // Music info (PlayerPawn.uc). The audio device reads them for the viewing player.
        public ObjRef Song;
        public byte SongSection;
        public byte CdTrack;
        public byte Transition;
        public byte PercentMusicVolume = 100;
        public bool bDontLoopSong;
        public MusicEvent currentMusicEvent;
        /// <summary>Set when a non-looping song ended (by the audio device in the original; see <see cref="UpdateSong"/>).</summary>
        public bool bSongFinished;
        public float LastPlaySound;
        /// <summary>Seconds the current song has played (real time). Not the original: the simulation's song clock.</summary>
        public float SongTime;

        public PlayerPawn()
        {
            bIsPlayer = true;
            bCanJump = true;
            bViewTarget = true;
            bTravel = true;
            DesiredSpeed = 0.3f;
            SightRadius = 4100f;
        }

        // --------------------------------------------------------------------------------------------------
        // Input system (UInput::ReadInput replacement): copy the frame in, or zero the axes after the tick.

        /// <summary>Called by the engine around PlayerInput/PlayerTick: dt &gt;= 0 loads the input frame, -1 zeroes the axes.</summary>
        public virtual void ReadInput(float DeltaSeconds)
        {
            if (DeltaSeconds == -1f)
            {
                aBaseX = aBaseY = aBaseZ = aMouseX = aMouseY = aForward = aTurn = aStrafe = aUp = aLookUp = 0f;
                aExtra0 = aExtra1 = aExtra2 = aExtra3 = aExtra4 = 0f;
                return;
            }
            var f = XLevel.GetInput(PlayerIndex);
            aBaseX = f.aBaseX; aBaseY = f.aBaseY; aBaseZ = f.aBaseZ; aMouseX = f.aMouseX; aMouseY = f.aMouseY;
            aForward = f.aForward; aTurn = f.aTurn; aStrafe = f.aStrafe; aUp = f.aUp; aLookUp = f.aLookUp;
            aExtra0 = f.aExtra0; aExtra1 = f.aExtra1;
            bStrafe = f.bStrafe; bSnapLevel = f.bSnapLevel; bLook = f.bLook; bFreeLook = f.bFreeLook; bRun = f.bRun;
            bDuck = f.bDuck; bFire = f.bFire; bAltFire = f.bAltFire; bExtra0 = f.bExtra0; bExtra1 = f.bExtra1;
            bExtra2 = f.bExtra2; bExtra3 = f.bExtra3;
            if (f.ExecJump) Jump();
            if (f.ExecCustom != 0) ExecCustom(f.ExecCustom);
        }

        /// <summary>Game-specific exec commands carried by <see cref="InputFrame.ExecCustom"/>.</summary>
        public virtual void ExecCustom(uint bits) { }

        // --------------------------------------------------------------------------------------------------
        // State-dispatched functions of PlayerPawn

        [StateBase]
        public class PlayerPawnState : PawnState
        {
            public virtual void PlayerInput(PlayerPawn self, float DeltaTime) { if (Super is PlayerPawnState s) s.PlayerInput(self, DeltaTime); else self.Global_PlayerInput(DeltaTime); }
            public virtual void PlayerTick(PlayerPawn self, float DeltaTime) { if (Super is PlayerPawnState s) s.PlayerTick(self, DeltaTime); else self.Global_PlayerTick(DeltaTime); }
            public virtual void PlayerMove(PlayerPawn self, float DeltaTime) { if (Super is PlayerPawnState s) s.PlayerMove(self, DeltaTime); else self.Global_PlayerMove(DeltaTime); }
            public virtual void ProcessMove(PlayerPawn self, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
            { if (Super is PlayerPawnState s) s.ProcessMove(self, DeltaTime, NewAccel, DodgeMove, DeltaRot); else self.Global_ProcessMove(DeltaTime, NewAccel, DodgeMove, DeltaRot); }
            public virtual void UpdateRotation(PlayerPawn self, float DeltaTime, float maxPitch) { if (Super is PlayerPawnState s) s.UpdateRotation(self, DeltaTime, maxPitch); else self.Global_UpdateRotation(DeltaTime, maxPitch); }
            public virtual void DoJump(PlayerPawn self, float F) { if (Super is PlayerPawnState s) s.DoJump(self, F); else self.Global_DoJump(F); }
            public virtual void Jump(PlayerPawn self, float F) { if (Super is PlayerPawnState s) s.Jump(self, F); else self.Global_Jump(F); }
            public virtual void Dodge(PlayerPawn self, EDodgeDir DodgeMove) { if (Super is PlayerPawnState s) s.Dodge(self, DodgeMove); else self.Global_Dodge(DodgeMove); }
            public virtual void PlayDodge(PlayerPawn self, EDodgeDir DodgeMove) { if (Super is PlayerPawnState s) s.PlayDodge(self, DodgeMove); else self.Global_PlayDodge(DodgeMove); }
        }

        PlayerPawnState PPS => (PlayerPawnState)StateNode;
        public void PlayerInput(float DeltaTime) => PPS.PlayerInput(this, DeltaTime);
        public void PlayerTick(float DeltaTime) => PPS.PlayerTick(this, DeltaTime);
        public void PlayerMove(float DeltaTime) => PPS.PlayerMove(this, DeltaTime);
        public void ProcessMove(float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot) => PPS.ProcessMove(this, DeltaTime, NewAccel, DodgeMove, DeltaRot);
        public void UpdateRotation(float DeltaTime, float maxPitch) => PPS.UpdateRotation(this, DeltaTime, maxPitch);
        public void DoJump(float F = 0f) => PPS.DoJump(this, F);
        /// <summary>exec Jump.</summary>
        public void Jump(float F = 0f) => PPS.Jump(this, F);
        public void Dodge(EDodgeDir DodgeMove) => PPS.Dodge(this, DodgeMove);
        public void PlayDodge(EDodgeDir DodgeMove) => PPS.PlayDodge(this, DodgeMove);

        // --------------------------------------------------------------------------------------------------
        // Global bodies

        /// <summary>Engine.PlayerPawn.PlayerTick (global): empty event.</summary>
        public virtual void Global_PlayerTick(float DeltaTime) { }
        public virtual void Global_PlayerMove(float DeltaTime) { }
        /// <summary>Engine.PlayerPawn.ProcessMove (global): Acceleration = newAccel.</summary>
        public virtual void Global_ProcessMove(float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot) { Acceleration = NewAccel; }
        public virtual void Global_Dodge(EDodgeDir DodgeMove) { }
        public virtual void Global_PlayDodge(EDodgeDir DodgeMove) { }

        /// <summary>Engine.PlayerPawn.Jump (exec): bPressedJump = true (pause toggling not modelled).</summary>
        public virtual void Global_Jump(float F) { bPressedJump = true; }

        /// <summary>Engine.PlayerPawn.DoJump (HP1: Velocity.Z += JumpZ, plus the base's vertical velocity).</summary>
        public virtual void Global_DoJump(float F)
        {
            if (carriedDecoration != null) return;
            if (!bIsCrouching && Physics == EPhysics.PHYS_Walking)
            {
                if (!bUpdating) PlayOwnedSound(JumpSound, 5, 1.5f, true, 1200f, 1f);
                PlayInAir();
                Velocity.Z = Velocity.Z + JumpZ;
                if (Base != Level && Base != null) Velocity.Z = Velocity.Z + Base.Velocity.Z;
                SetPhysics(EPhysics.PHYS_Falling);
            }
        }

        /// <summary>Engine.PlayerPawn.Landed (global): PlayLanded, LandBob, TakeFallingDamage, bJustLanded.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            if (bUpdating) return;
            PlayLanded(Velocity.Z);
            LandBob = UMath.FMin(50f, 0.055f * Velocity.Z);
            TakeFallingDamage();
            bJustLanded = true;
        }

        /// <summary>Engine.PlayerPawn.Falling (global): PlayInAir().</summary>
        public override void Global_Falling() => PlayInAir();

        /// <summary>Engine.Pawn.TakeFallingDamage (noise/damage; damage goes through TakeDamage).</summary>
        public virtual void TakeFallingDamage()
        {
            if (Velocity.Z < -1.4f * JumpZ)
            {
                if (Velocity.Z <= -750f - JumpZ)
                {
                    if (Velocity.Z < -1650f - JumpZ && ReducedDamageType != "All")
                        TakeDamage(1000, null, Location, Vector.Zero, "Fell");
                    else if (Role == ENetRole.ROLE_Authority)
                        TakeDamage(UMath.Ftol(-0.15f * (Velocity.Z + 700f + JumpZ)), null, Location, Vector.Zero, "Fell");
                    ShakeView(0.175f - 0.00007f * Velocity.Z, -0.85f * Velocity.Z, -0.002f * Velocity.Z);
                }
            }
        }

        /// <summary>Engine.PlayerPawn.ShakeView.</summary>
        public virtual void ShakeView(float shaketime, float RollMag, float vertmag)
        {
            if (shakemag < RollMag || shaketimer <= 0f)
            {
                shakemag = UMath.Ftol(RollMag);
                shaketimer = shaketime;
                maxshake = vertmag;
                verttimer = 0f;
            }
        }

        /// <summary>Engine.PlayerPawn.HandleWalking: bIsWalking = (bRun or bDuck) and not in a WarpZoneInfo.</summary>
        public virtual void HandleWalking()
        {
            bIsWalking = (bRun != 0 || bDuck != 0) && !(Region.Zone != null && Region.Zone.IsA("WarpZoneInfo"));
        }

        /// <summary>Engine.PlayerPawn.PlayerInput (event), menu and delayed-command parts omitted.</summary>
        public virtual void Global_PlayerInput(float DeltaTime)
        {
            if (bShowMenu)
            {
                bEdgeForward = bEdgeBack = bEdgeLeft = bEdgeRight = false;
                bWasForward = bWasBack = bWasLeft = bWasRight = false;
                aStrafe = 0f; aTurn = 0f; aForward = 0f; aLookUp = 0f;
                return;
            }
            bEdgeForward = bWasForward ^ (aBaseY > 0f);
            bEdgeBack = bWasBack ^ (aBaseY < 0f);
            bEdgeLeft = bWasLeft ^ (aStrafe > 0f);
            bEdgeRight = bWasRight ^ (aStrafe < 0f);
            bWasForward = aBaseY > 0f;
            bWasBack = aBaseY < 0f;
            bWasLeft = aStrafe > 0f;
            bWasRight = aStrafe < 0f;

            float SmoothTime = UMath.FMin(0.2f, 3f * DeltaTime * Level.TimeDilation);
            float FOVScale = DesiredFOV * 0.01111f;
            float MouseScale = MouseSensitivity * FOVScale;
            aMouseX *= MouseScale;
            aMouseY *= MouseScale;

            float AbsSmoothX = SmoothMouseX;
            float AbsSmoothY = SmoothMouseY;
            float MouseTime = (Level.TimeSeconds - MouseZeroTime) / Level.TimeDilation;

            if (bMaxMouseSmoothing && aMouseX == 0f && MouseTime < MouseSmoothThreshold)
            {
                SmoothMouseX = 0.5f * (MouseSmoothThreshold - MouseTime) * AbsSmoothX / MouseSmoothThreshold;
                BorrowedMouseX += SmoothMouseX;
            }
            else
            {
                if (SmoothMouseX == 0f || aMouseX == 0f || ((SmoothMouseX > 0f) != (aMouseX > 0f)))
                {
                    SmoothMouseX = aMouseX;
                    BorrowedMouseX = 0f;
                }
                else
                {
                    SmoothMouseX = 0.5f * (SmoothMouseX + aMouseX - BorrowedMouseX);
                    if ((SmoothMouseX > 0f) != (aMouseX > 0f)) SmoothMouseX = aMouseX > 0f ? 1f : -1f;
                    BorrowedMouseX = SmoothMouseX - aMouseX;
                }
                AbsSmoothX = SmoothMouseX;
            }
            if (bMaxMouseSmoothing && aMouseY == 0f && MouseTime < MouseSmoothThreshold)
            {
                SmoothMouseY = 0.5f * (MouseSmoothThreshold - MouseTime) * AbsSmoothY / MouseSmoothThreshold;
                BorrowedMouseY += SmoothMouseY;
            }
            else
            {
                if (SmoothMouseY == 0f || aMouseY == 0f || ((SmoothMouseY > 0f) != (aMouseY > 0f)))
                {
                    SmoothMouseY = aMouseY;
                    BorrowedMouseY = 0f;
                }
                else
                {
                    SmoothMouseY = 0.5f * (SmoothMouseY + aMouseY - BorrowedMouseY);
                    if ((SmoothMouseY > 0f) != (aMouseY > 0f)) SmoothMouseY = aMouseY > 0f ? 1f : -1f;
                    BorrowedMouseY = SmoothMouseY - aMouseY;
                }
                AbsSmoothY = SmoothMouseY;
            }
            if (aMouseX != 0f || aMouseY != 0f) MouseZeroTime = Level.TimeSeconds;

            aLookUp *= FOVScale;
            aTurn *= FOVScale;
            aSideMove = aBaseX;
            aForMove = aBaseY;
            if (bStrafe != 0)
            {
                aStrafe += aBaseX; // @PAB (KW): mouse X no longer strafes
                aBaseX = 0f;
            }
            else
            {
                aTurn += aBaseX * FOVScale + SmoothMouseX;
                aBaseX = 0f;
            }
            if (bAlwaysMouseLook || bLook != 0)
            {
                if (bInvertMouse) aLookUp -= SmoothMouseY;
                else aLookUp += SmoothMouseY;
            }
            else aForward += SmoothMouseY;

            SmoothMouseX = AbsSmoothX;
            SmoothMouseY = AbsSmoothY;

            if (bSnapLevel != 0) { bCenterView = true; bKeyboardLook = false; }
            else if (aLookUp != 0f) { bCenterView = false; bKeyboardLook = true; }
            else if (bSnapToLevel && !bAlwaysMouseLook) { bCenterView = true; bKeyboardLook = false; }

            if (bFreeLook != 0)
            {
                bKeyboardLook = true;
                aLookUp += 0.5f * aBaseY * FOVScale;
            }
            else aForward += aBaseY;
            aBaseY = 0f;
            HandleWalking();
        }

        /// <summary>Engine.PlayerPawn.UpdateRotation.</summary>
        public virtual void Global_UpdateRotation(float DeltaTime, float maxPitch)
        {
            DesiredRotation = ViewRotation;
            ViewRotation.Pitch = ViewRotation.Pitch + UMath.Ftol(32f * DeltaTime * aLookUp);
            ViewRotation.Pitch = ViewRotation.Pitch & 65535;
            if (ViewRotation.Pitch > 18000 && ViewRotation.Pitch < 49152)
                ViewRotation.Pitch = aLookUp > 0f ? 18000 : 49152;
            ViewRotation.Yaw = ViewRotation.Yaw + UMath.Ftol(32f * DeltaTime * aTurn);
            ViewShake(DeltaTime);
            var newRotation = Rotation;
            newRotation.Yaw = ViewRotation.Yaw;
            newRotation.Pitch = ViewRotation.Pitch;
            float lim = maxPitch * RotationRate.Pitch;
            if (newRotation.Pitch > lim && newRotation.Pitch < 65536f - lim)
                newRotation.Pitch = ViewRotation.Pitch < 32768 ? UMath.Ftol(lim) : UMath.Ftol(65536f - lim);
            SetRotation(newRotation);
        }

        /// <summary>Engine.PlayerPawn.ViewShake (uses FRand while shaking: RNG order matters).</summary>
        public virtual void ViewShake(float DeltaTime)
        {
            if (shaketimer > 0f)
            {
                shaketimer -= DeltaTime;
                if (verttimer == 0f) { verttimer = 0.1f; shakevert = -1.1f * maxshake; }
                else
                {
                    verttimer -= DeltaTime;
                    if (verttimer < 0f)
                    {
                        verttimer = 0.2f * FRand();
                        shakevert = (2f * FRand() - 1f) * maxshake;
                    }
                }
                ViewRotation.Roll = ViewRotation.Roll & 65535;
                if (bShakeDir)
                {
                    ViewRotation.Roll += UMath.Ftol(10f * shakemag * UMath.FMin(0.1f, DeltaTime));
                    bShakeDir = ViewRotation.Roll > 32768 || ViewRotation.Roll < (0.5f + FRand()) * shakemag;
                    if (ViewRotation.Roll < 32768 && ViewRotation.Roll > 1.3f * shakemag) { ViewRotation.Roll = UMath.Ftol(1.3f * shakemag); bShakeDir = false; }
                    else if (FRand() < 3f * DeltaTime) bShakeDir = !bShakeDir;
                }
                else
                {
                    ViewRotation.Roll -= UMath.Ftol(10f * shakemag * UMath.FMin(0.1f, DeltaTime));
                    bShakeDir = ViewRotation.Roll > 32768 && ViewRotation.Roll < 65535f - (0.5f + FRand()) * shakemag;
                    if (ViewRotation.Roll > 32768 && ViewRotation.Roll < 65535f - 1.3f * shakemag) { ViewRotation.Roll = UMath.Ftol(65535f - 1.3f * shakemag); bShakeDir = true; }
                    else if (FRand() < 3f * DeltaTime) bShakeDir = !bShakeDir;
                }
            }
            else
            {
                shakevert = 0f;
                ViewRotation.Roll = ViewRotation.Roll & 65535;
                if (ViewRotation.Roll < 32768)
                {
                    if (ViewRotation.Roll > 0)
                        ViewRotation.Roll = Math.Max(0, UMath.Ftol(ViewRotation.Roll - (Math.Max(ViewRotation.Roll, 500) * 10 * UMath.FMin(0.1f, DeltaTime))));
                }
                else
                {
                    ViewRotation.Roll = UMath.Ftol(ViewRotation.Roll + ((65536 - Math.Max(500, ViewRotation.Roll)) * 10 * UMath.FMin(0.1f, DeltaTime)));
                    if (ViewRotation.Roll > 65534) ViewRotation.Roll = 0;
                }
            }
        }

        /// <summary>Engine.PlayerPawn.CheckBob (view bob; uses sin()).</summary>
        public virtual void CheckBob(float DeltaTime, float Speed2D, Vector Y)
        {
            if (Speed2D < 10f) bobtime += 0.2f * DeltaTime;
            else bobtime += DeltaTime * (0.3f + 0.7f * Speed2D / GroundSpeed);
            WalkBob = Y * 0.65f * Bob * Speed2D * (float)Math.Sin(6f * bobtime);
            AppliedBob = AppliedBob * (1f - UMath.FMin(1f, 16f * DeltaTime));
            if (LandBob > 0.01f)
            {
                AppliedBob += UMath.FMin(1f, 16f * DeltaTime) * LandBob;
                LandBob *= (1f - 8f * DeltaTime);
            }
            if (Speed2D < 10f) WalkBob.Z = AppliedBob + Bob * 30f * (float)Math.Sin(12f * bobtime);
            else WalkBob.Z = AppliedBob + Bob * Speed2D * (float)Math.Sin(12f * bobtime);
        }

        /// <summary>Engine.PlayerPawn.UpdateEyeHeight (event).</summary>
        public override void Global_UpdateEyeHeight(float DeltaTime)
        {
            if (Physics == EPhysics.PHYS_Walking && !bJustLanded)
            {
                float smooth = UMath.FMin(1f, 10f * DeltaTime / Level.TimeDilation);
                EyeHeight = (EyeHeight - Location.Z + OldLocation.Z) * (1f - smooth) + (shakevert + BaseEyeHeight) * smooth;
                float bound = -0.5f * CollisionHeight;
                if (EyeHeight < bound) EyeHeight = bound;
                else
                {
                    bound = CollisionHeight + UMath.Clamp(OldLocation.Z - Location.Z, 0f, MaxStepHeight);
                    if (EyeHeight > bound) EyeHeight = bound;
                }
            }
            else
            {
                float smooth = UMath.Clamp(10f * DeltaTime / Level.TimeDilation, 0.35f, 1f);
                bJustLanded = false;
                EyeHeight = EyeHeight * (1f - smooth) + (BaseEyeHeight + shakevert) * smooth;
            }
            if (FovAngle != DesiredFOV)
            {
                if (FovAngle > DesiredFOV) FovAngle = FovAngle - UMath.FMax(7f, 0.9f * DeltaTime * (FovAngle - DesiredFOV));
                else FovAngle = FovAngle - UMath.FMin(-7f, 0.9f * DeltaTime * (FovAngle - DesiredFOV));
                if (Math.Abs(FovAngle - DesiredFOV) <= 10f) FovAngle = DesiredFOV;
            }
            if (bZooming)
            {
                ZoomLevel += DeltaTime * 1f;
                if (ZoomLevel > 0.9f) ZoomLevel = 0.9f;
                DesiredFOV = UMath.Clamp(90f - (ZoomLevel * 88f), 1f, 170f);
            }
        }

        // --------------------------------------------------------------------------------------------------
        // Music and client sounds

        /// <summary>
        /// Engine.PlayerPawn.ClientSetMusic: stores the song request; the audio device plays it for the viewing player
        /// (presentation event <see cref="SimEventKind.PlayMusic"/>). Also restarts the simulation's song clock.
        /// </summary>
        public virtual void ClientSetMusic(ObjRef NewSong, byte NewSection, byte NewCdTrack, byte NewTransition, bool bDontLoop = false)
        {
            Song = NewSong;
            SongSection = NewSection;
            CdTrack = NewCdTrack;
            Transition = NewTransition;
            bDontLoopSong = bDontLoop;
            bSongFinished = false;
            SongTime = 0f;
            float len = Song.IsNone || XLevel?.Sounds == null ? 0f : XLevel.Sounds.GetMusicDuration(Song);
            XLevel?.Emit(new SimEvent(SimEventKind.PlayMusic, this, Song.Path, NewSection, NewCdTrack, bDontLoop ? 1f : 0f, NewTransition, 0, len, false));
        }

        /// <summary>
        /// Co-op late join (**not the original**: HP1 has one player, whose music the MusicEvents set as they fire): a
        /// player pawn that joins after music events fired gets player 1's current music — song, section, CD track,
        /// loop flag, volume and the song clock (so <see cref="bSongFinished"/> and MusicEvent waits stay in step) — and
        /// a PlayMusic event (fade transition) so its presentation starts the song. Nothing when it already has that song.
        /// </summary>
        public void JoinMusicOf(PlayerPawn lead)
        {
            if (lead == null || lead == this) return;
            if (Song == lead.Song && SongSection == lead.SongSection) return;
            if (lead.Song.IsNone && Song.IsNone) return;
            ClientSetMusic(lead.Song, lead.SongSection, lead.CdTrack, MusicTransition.Fade, lead.bDontLoopSong);
            Transition = lead.Transition;
            SongTime = lead.SongTime;
            bSongFinished = lead.bSongFinished;
            currentMusicEvent = lead.currentMusicEvent;
            if (PercentMusicVolume != lead.PercentMusicVolume) ClientSetPercentMusicVolume(lead.PercentMusicVolume);
        }

        /// <summary>Engine.PlayerPawn.ClientSetPercentMusicVolume (KW): PercentMusicVolume; presentation event MusicVolume.</summary>
        public virtual void ClientSetPercentMusicVolume(byte newPercentMusicVolume)
        {
            PercentMusicVolume = newPercentMusicVolume;
            XLevel?.Emit(new SimEvent(SimEventKind.MusicVolume, this, null, newPercentMusicVolume));
        }

        /// <summary>
        /// bSongFinished (const, "set internally"): the original's audio device sets it when a song started with
        /// bDontLoop has played to its end. **Not the original**: the simulation decides it from the song length
        /// (Music.StoredDuration via World.Sounds) and the real time since ClientSetMusic, after the actor loop of the
        /// tick (the device updates after the level tick), so it is deterministic and identical for every machine.
        /// Silence (SongSection 255) and unknown lengths never finish.
        /// </summary>
        public void UpdateSong(float RealDeltaSeconds)
        {
            if (Song.IsNone || SongSection == 255) return;
            SongTime += RealDeltaSeconds;
            if (!bDontLoopSong || bSongFinished) return;
            float len = XLevel?.Sounds == null ? 0f : XLevel.Sounds.GetMusicDuration(Song);
            if (len > 0f && SongTime >= len) bSongFinished = true;
        }

        /// <summary>Engine.PlayerPawn.ClientPlaySound: the sound on four slots of the view target (or self) at volume 16.</summary>
        public virtual void ClientPlaySound(ObjRef ASound, bool bInterrupt = false, bool bVolumeControl = false)
        {
            LastPlaySound = Level.TimeSeconds;
            Actor SoundPlayer = ViewTarget != null ? ViewTarget : this;
            SoundPlayer.PlaySound(ASound, SoundSlot.None, 16f, bInterrupt);
            SoundPlayer.PlaySound(ASound, SoundSlot.Interface, 16f, bInterrupt);
            SoundPlayer.PlaySound(ASound, SoundSlot.Misc, 16f, bInterrupt);
            SoundPlayer.PlaySound(ASound, SoundSlot.Talk, 16f, bInterrupt);
        }

        /// <summary>
        /// Called by <see cref="SimHost.AddPlayer"/> after a player slot took this pawn (the level's own pawn or a co-op
        /// spawn). **Not the original** (co-op, owner's call): the game layer overrides it to give a co-op player its
        /// own camera etc. (HP1: BaseCam bound to this Harry). Empty here.
        /// </summary>
        public virtual void OnPlayerPossessed(int slot, bool coopSpawned) { }

        /// <summary>
        /// The class <see cref="SimHost.AddPlayer"/> spawns for a co-op player while this pawn is player 1's; null =
        /// <see cref="SimHost.PlayerClass"/>. **Not the original** (co-op, M4.4): HP1's sneak levels place an
        /// InvisibleHarry, and co-op players must be InvisibleHarrys too (the game layer overrides this).
        /// </summary>
        public virtual Type CoopPlayerClass => null;

        /// <summary>Engine.PlayerPawn.PreBeginPlay: bIsPlayer.</summary>
        public override void Global_PreBeginPlay() { bIsPlayer = true; base.Global_PreBeginPlay(); }

        /// <summary>Engine.PlayerPawn.PostBeginPlay (movement-relevant part).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bIsPlayer = true;
            DodgeClickTime = UMath.FMin(0.3f, DodgeClickTime);
            DesiredFOV = DefaultFOV;
            EyeHeight = BaseEyeHeight;
        }
    }
}
