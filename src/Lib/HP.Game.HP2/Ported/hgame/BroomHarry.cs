using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): hgame.BroomHarry — Harry on his broom in Quidditch_Intro and Quidditch: free flight (button, mouse
// and joystick pitch/yaw with the pitch limits, boost/brake, wall avoidance), tracking the Snitch (offsets steered by
// the player around the Snitch's track point), kicks and pushes, the catch (the Snitch's proxy in his hand, then the
// win path), path flying in cut scenes, damage and the fall. work/hp2/src/hgame/BroomHarry.uc.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.BroomHarry.</summary>
    public partial class BroomHarry
    {
        static readonly string[] _beginLoop = { "Begin", "Loop" };
        const int Stop = StateNode.Stop;

        /// <summary>
        /// The broom input bytes/axes (HP2 System\DefUser.ini): Up/Down = Button bBroomPitchUp/Down, Left/Right = Button
        /// bBroomYawLeft/Right, MouseX/MouseY = Axis aBroomYaw Speed=4 / aBroomPitch Speed=-4, Ctrl and RightMouse =
        /// "Jump | Button bBroomAction", LeftMouse = "AltFire | Button bBroomAction". HP2 binds no boost or brake key (the
        /// hoops' bAuxBoost is the only boost), so both stay 0. Not the original: HP.Sim's shared broom mapping also
        /// turns A/D (strafe) into the yaw buttons, and the joystick axes aJoyBroomYaw/aJoyBroomPitch (JoyX Speed=2) are
        /// not read (the device layer keeps no raw stick).
        /// </summary>
        public override void ReadInput(float DeltaSeconds)
        {
            base.ReadInput(DeltaSeconds);
            if (DeltaSeconds == -1f || XLevel == null) return;
            var f = XLevel.GetInput(PlayerIndex);
            bBroomPitchUp = f.bBroomPitchUp;
            bBroomPitchDown = f.bBroomPitchDown;
            bBroomYawLeft = f.bBroomYawLeft;
            bBroomYawRight = f.bBroomYawRight;
            aBroomYaw = f.aBroomYaw;
            aBroomPitch = f.aBroomPitch;
            bBroomAction = (byte)(f.bBroomAction != 0 || bAltFire != 0 ? 1 : 0);
            bBroomBoost = 0;
            bBroomBrake = 0;
        }

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            bInvincible = false;
            bAuxBoost = false;
            Deceleration = 0;
            bHasEverBoosted = false;
            bHasEverBraked = false;
            bActioned = false;
            bWasActioning = false;
            PathSpeed = IPSpeed;
        }

        /// <summary>hgame.BroomHarry.PostBeginPlay: flying, hovering, the broom loop sound, rotation rates and
        /// sensitivities, random tracking offsets (two RandRange draws), the reversal statistics.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetPhysics(EPhysics.PHYS_Flying);
            PrimaryAnim = "hover";
            SecondaryAnim = Name.None;
            LoopAnim(PrimaryAnim);
            LookForTarget = null;
            bLookingForTarget = false;
            bCaughtTarget = false;
            BroomSound = "HPSounds.Quidditch_sfx.flying_broom_loop";
            fRotationRateYaw = 20000.0f;
            RotationRate.Yaw = 50000;
            RotationRate.Roll = 6000;
            RotationRate.Pitch = 24000;
            fBroomSensitivity = 1.0f / 16384.0f;
            fJoyBroomSensitivity = 1.0f / 13312.0f;
            fMouseYaw = 0f;
            fMousePitch = 0f;
            eYawControlDevice = EControlDevice.DEVICE_Button;
            ePitchControlDevice = EControlDevice.DEVICE_Button;
            bLastYawNeg = false;
            bLastPitchNeg = false;
            bEasingUpToSpeed = true;
            bHit = false;
            bHitWall = false;
            bHittingWall = false;
            fLastTimeAvoidedWall = -1.0f;
            bReaching = false;
            fTargetTrackDist = 200.0f;
            fTargetTrackHorzOffset = RandRange(-TrackingOffsetRange_Horz, TrackingOffsetRange_Horz);
            fTargetTrackVertOffset = RandRange(-TrackingOffsetRange_Vert, TrackingOffsetRange_Vert);
            fTimeLastKicked = -1.0f;
            fNextTimeSafeToWoosh = Level.TimeSeconds;
            for (int iStat = 0; iStat < MAX_REVERSAL_STATS; ++iStat) fTimesOfLastReversals[iStat] = -9999.9f;
            iNextReversalStat = 0;
        }

        /// <summary>hgame.BroomHarry.Possess: flying (falling while dying). The simulation possesses its players without
        /// the event; kept for completeness.</summary>
        public override void Possess()
        {
            SetPhysics(IsInState("BroomDying") ? EPhysics.PHYS_Falling : EPhysics.PHYS_Flying);
        }

        /// <summary>hgame.BroomHarry.TravelPostAccept: harry's, then the Quidditch armour status item.</summary>
        public override void TravelPostAccept()
        {
            base.TravelPostAccept();
            QuidArmorStatus = managerStatus?.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemQArmor)) as StatusItemQArmor;
        }

        /// <summary>
        /// hgame.BroomHarry.PlayerInput: harry's; on the action key's press: while flying freely a kick when a kick target
        /// is in reach (the target refreshed), else the Director's action key (the catch).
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
                    if (IsInState("PlayerWalking"))
                    {
                        UpdateKickTarget();
                        fTimeForNextKickUpdate = Level.TimeSeconds + 1.0f;
                        if (KickTarget != null && KickTargetDist < TrackingOffsetRange_Horz * 2.0f) DoKick(KickTarget);
                        else Director?.OnActionKeyPressed();
                    }
                    else Director?.OnActionKeyPressed();
                }
                bWasActioning = true;
            }
            else bWasActioning = false;
            if (bBroomBoost != 0) bHasEverBoosted = true;
            if (bBroomBrake != 0) bHasEverBraked = true;
        }

        /// <summary>hgame.BroomHarry.DoCapture: off the path, empty hands, level, cut-scene idle.</summary>
        public virtual void DoCapture()
        {
            StopFlyingOnPath();
            SetSecondaryAnimation(Name.None);
            bCaughtTarget = false;
            DesiredRotation = Rotation;
            DesiredRotation.Pitch = 0;
            SetRotation(DesiredRotation);
            GotoState("stateCutIdle");
        }

        /// <summary>
        /// hgame.BroomHarry.CutCommand: Capture (while catching only the HUD/capture flags, else DoCapture then harry's),
        /// Release (harry's, then the path speed, world collision, easing up to speed), FlyOnPath; else harry's.
        /// </summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                if (IsInState("Catching"))
                {
                    bIsCaptured = true;
                    myHUD?.StartCutScene();
                    SendPlayerCaptureMessages(true);
                    return true;
                }
                DoCapture();
                return base.Global_CutCommand(Command, cue, bFastFlag);
            }
            if (EqI(c, "Release"))
            {
                bool bResult = base.Global_CutCommand(Command, cue, bFastFlag);
                IPSpeed = PathSpeed;
                bInterpolating_IgnoreRot = false;
                bCollideWorld = true;
                SetCollision(true, true, true);
                bEasingUpToSpeed = true;
                return bResult;
            }
            if (EqI(c, "FlyOnPath")) return CutCommand_FlyOnPath(Command, cue, bFastFlag);
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.BroomHarry.CutCommand_FlyOnPath: "FlyOnPath Path [Start=CutName]"; fast-forwarded: onto the end
        /// point at once; else fly it and cue at its end (FlyingOnPath.FinishedInterpolation).</summary>
        public virtual bool CutCommand_FlyOnPath(string Command, string cue = "", bool bFastFlag = false)
        {
            var PathName = ToName(ParseDelimitedString(Command, " ", 2, false));
            int StartPoint = 0;
            int I = 2;
            string Token;
            do
            {
                ++I;
                Token = ParseDelimitedString(Command, " ", I, false);
                if (Token != "" && EqI(Left(Token, Len("Start=")), "Start="))
                {
                    Token = Mid(Token, Len("start="));
                    StartPoint = -1;
                    foreach (var IP in AllActors<Engine.InterpolationPoint>(PathName))
                        if (EqI(IP.CutName, Token)) { StartPoint = IP.Position; break; }
                    if (StartPoint == -1)
                    {
                        CutErrorString = "No Spline Point on path '" + PathName + "' with CutName '" + Token + "'";
                        CutCue(cue);
                        return false;
                    }
                }
            }
            while (Token != "");
            if (bFastFlag)
            {
                foreach (var IP in AllActors<Engine.InterpolationPoint>(PathName))
                    if (IP.bEndOfPath)
                    {
                        SetLocation(IP.Location);
                        SetRotation(IP.Rotation);
                        break;
                    }
                CutCue(cue);
            }
            else
            {
                CutCommandCue = cue;
                FlyOnPath(PathName, StartPoint);
            }
            return true;
        }

        /// <summary>hgame.BroomHarry.SetPrimaryAnimation: a new body loop (the secondary loop restarted after it).</summary>
        public virtual void SetPrimaryAnimation(Name NewPrimaryAnim, float Rate = 0f, float TweenTime = 0f, float MinRate = 0f, EAnimType Type = default, Name RootBone = default)
        {
            if (NewPrimaryAnim == PrimaryAnim) return;
            PrimaryAnim = NewPrimaryAnim;
            if (!PrimaryAnim.IsNone) LoopAnim(PrimaryAnim, 1f, TweenTime, MinRate);
            if (!SecondaryAnim.IsNone) LoopAnim(SecondaryAnim, 1f, TweenTime);
        }

        public virtual void SetSecondaryAnimation(Name NewSecondaryAnim, float Rate = 0f, float TweenTime = 0f, float MinRate = 0f, EAnimType Type = default, Name RootBone = default)
        {
            if (NewSecondaryAnim == SecondaryAnim) return;
            SecondaryAnim = NewSecondaryAnim;
            if (!PrimaryAnim.IsNone) LoopAnim(PrimaryAnim, 1f, TweenTime);
            if (!SecondaryAnim.IsNone) LoopAnim(SecondaryAnim, 1f, TweenTime, MinRate);
        }

        /// <summary>hgame.BroomHarry.DeterminePrimaryAnim: turn/pull-up/dive by roll and pitch, brake, boost, hover or fly
        /// forward (not while bumped); the (never set) trail's blend.</summary>
        public virtual void DeterminePrimaryAnim()
        {
            float Speed = VSize(Velocity);
            if (!bHitWall && !bHit)
            {
                if (Rotation.Roll > 1000 && Rotation.Roll < 32768) SetPrimaryAnimation("Turn_Right", 0f, 1.0f);
                else if (Rotation.Roll < 65536 - 1000 && Rotation.Roll > 32768) SetPrimaryAnimation("Turn_Left", 0f, 1.0f);
                else if (Rotation.Pitch > 1000 && Rotation.Pitch < 32768) SetPrimaryAnimation("Pull_Up", 0f, 1.0f);
                else if (Rotation.Pitch < 65536 - 1000 && Rotation.Pitch > 32768) SetPrimaryAnimation("Dive", 0f, 1.0f);
                else if (bBroomBrake != 0 && Deceleration < AirSpeedNormal * 0.48f) SetPrimaryAnimation("Brake", 0f, 1.0f);
                else if ((bBroomBoost != 0 || bAuxBoost) && bBroomBrake == 0) SetPrimaryAnimation("Boost", 0f, 1.0f);
                else if (Speed < 50f) SetPrimaryAnimation("hover", 0f, 0.4f);
                else SetPrimaryAnimation("Fly_forward", 0f, 1.0f);
            }
            if (Trail != null) Trail.ParentBlend = Math.Min(Int(Speed / 200f), 1);   // int Min
        }

        public virtual void SetInvincible(bool bOn) => bInvincible = bOn;

        public virtual void SetLookForTarget(Actor NewLookForTarget)
        {
            LookForTarget = NewLookForTarget;
            bEasingUpToSpeed = true;
            TickParent = LookForTarget;
        }

        public virtual void SetTargetTrackDist(float fNewTargetTrackDist) => fTargetTrackDist = fNewTargetTrackDist;

        public virtual void SetReaching(bool bOn)
        {
            if (bReaching == bOn) return;
            bReaching = bOn;
            SetSecondaryAnimation(bReaching ? new Name("GrabAttemptRight") : Name.None, 0f, 1.0f);
        }

        public virtual void CatchTarget(Actor Target, Name PathToFlyAfterCatch = default)
        {
            TargetToCatch = Target;
            PathAfterCatch = PathToFlyAfterCatch;
            GotoState("Catching");
        }

        public virtual void SetKickTargetClass(Name NewKickTargetClassName)
        {
            if (WatchTarget == KickTarget)
            {
                Engine.HeadLook.StopHeadLook(this);
                WatchTarget = null;
            }
            KickTargetClassName = NewKickTargetClassName;
        }

        /// <summary>hgame.BroomHarry.UpdateKickTarget: the nearest visible pawn of the kick class.</summary>
        public virtual void UpdateKickTarget()
        {
            KickTarget = null;
            if (KickTargetClassName.IsNone) return;
            foreach (var Target in AllActors<Pawn>())
            {
                if (!Target.IsA(KickTargetClassName) || Target.bHidden) continue;
                float Dist = VSize(Target.Location - Location);
                if (KickTarget == null || Dist < KickTargetDist)
                {
                    KickTarget = Target;
                    KickTargetDist = Dist;
                }
            }
        }

        /// <summary>hgame.BroomHarry.DoKick: as QuidditchPlayer's (no emote; 0 damage, 'Kicked').</summary>
        public virtual void DoKick(Pawn KickTarget)
        {
            var TargetDir = KickTarget.Location - Location;
            float TargetDist = VSize(TargetDir);
            GetAxes(Rotation, out _, out var Y, out _);
            bool bOnLeft = Dot(TargetDir, Y) < 0f;
            bool bKick;
            if (TargetDir.Z <= -KickTarget.CollisionHeight / 3.0f) bKick = true;
            else if (TargetDir.Z >= KickTarget.CollisionHeight / 3.0f) bKick = false;
            else bKick = FRand() < 0.5f;
            if (bKick) PlayAnim(bOnLeft ? "KickLeft" : "KickRight", 1.0f, 0.2f);
            else PlayAnim(bOnLeft ? "PushLeft" : "PushRight", 1.0f, 0.2f);
            if (TargetDist < CollisionRadius * 3.0f) KickTarget.TakeDamage(0, this, Location, Normal(TargetDir) * 100f, "Kicked");
            fTimeLastKicked = Level.TimeSeconds;
        }

        /// <summary>
        /// hgame.BroomHarry.UpdateWatchTarget (not while bumped or drinking): the kick target with a weight falling off with
        /// distance (within 100: an FRand drawn and then ignored, so never), else the look-for target.
        /// </summary>
        public virtual void UpdateWatchTarget()
        {
            if (bHit || bHitWall || (HarryAnimChannel != null && HarryAnimChannel.IsInState("stateDrinkWiggenwell"))) return;
            bool bLookAtKickTarget;
            float fWatchWeight = 0f;
            if (KickTarget != null)
            {
                if (KickTargetDist < 100f) bLookAtKickTarget = FRand() < 0.75f;
                else fWatchWeight = 0.75f * (400 + 100 - KickTargetDist) / 400f;
                bLookAtKickTarget = FRand() < fWatchWeight;
            }
            else bLookAtKickTarget = false;
            if (bLookAtKickTarget)
            {
                if (WatchTarget != KickTarget)
                {
                    WatchTarget = KickTarget;
                    Engine.HeadLook.MakeHeadWatchActor(this, WatchTarget, new Vector(0f, 0f, KickTarget.CollisionHeight * 0.25f));
                }
            }
            else if (LookForTarget != null)
            {
                if (WatchTarget != LookForTarget)
                {
                    WatchTarget = LookForTarget;
                    Engine.HeadLook.MakeHeadWatchActor(this, WatchTarget);
                }
            }
            else
            {
                Engine.HeadLook.StopHeadLook(this);
                WatchTarget = null;
            }
        }

        /// <summary>hgame.BroomHarry.PlayFastWhooshSound / PlaySlowWhooshSound: a Rand(3) switch with no cases (the
        /// sounds were cut); the draw stays.</summary>
        public virtual void PlayFastWhooshSound() => Rand(3);
        public virtual void PlaySlowWhooshSound() => Rand(3);

        /// <summary>hgame.BroomHarry.UpdateBroomSound: volume/pitch from speed and turning are computed (the loop itself is
        /// not set: as written); a slight turn plays a (silent) whoosh.</summary>
        public virtual void UpdateBroomSound()
        {
            float fSpeed = VSize(Velocity), fSpeedFactor = 0f, fTurnFactor = 0f;
            if (fSpeed < 50f) { }
            else if (fSpeed <= AirSpeedNormal) fSpeedFactor = (fSpeed - 50f) / (AirSpeedNormal - 50f);
            else fSpeedFactor = (fSpeed - AirSpeedNormal) / (AirSpeedBoost - AirSpeedNormal);
            if (Rotation.Roll <= 32768) fTurnFactor = Rotation.Roll / 4096.0f;
            else if (Rotation.Roll > 32768) fTurnFactor = (65536.0f - Rotation.Roll) / 4096.0f;
            if (Rotation.Pitch <= 32768) fTurnFactor += Rotation.Pitch / 8192.0f;
            else if (Rotation.Pitch > 32768) fTurnFactor += (65536 - Rotation.Pitch) / 8192.0f;
            fTurnFactor *= 0.5f;
            if (fTurnFactor > 1.0f) fTurnFactor = 1.0f;
            if (fTurnFactor > 0f && fTurnFactor < 0.1f)
            {
                if (fSpeedFactor > 0.7f) PlayFastWhooshSound();
                else PlaySlowWhooshSound();
            }
        }

        public virtual Engine.InterpolationPoint FindPointOnPath(Name Path, int PointToFind = 0)
        {
            Engine.InterpolationPoint FoundIP = null;
            foreach (var IP in AllActors<Engine.InterpolationPoint>(Path))
            {
                if (IP.Position == PointToFind) { FoundIP = IP; break; }
                if (PointToFind == 0 && (FoundIP == null || IP.Position < FoundIP.Position)) FoundIP = IP;
            }
            return FoundIP;
        }

        /// <summary>hgame.BroomHarry.FlyOnPath: onto the start point (its rotation), touch-only, interpolating.</summary>
        public virtual void FlyOnPath(Name CutScenePath, int StartPoint = 0)
        {
            if (CutScenePath.IsNone) return;
            var I = FindPointOnPath(CutScenePath, StartPoint);
            if (I == null) return;
            SetLocation(I.Location);
            SetRotation(I.Rotation);
            SetCollision(true, false, false);
            bCollideWorld = false;
            bInterpolating = true;
            SetPhysics(EPhysics.PHYS_None);
            IM = Spawn<Engine.InterpolationManager>(this);
            IM?.Init(I.Next, 1.0f, false);
        }

        public virtual void StopFlyingOnPath()
        {
            if (IM != null)
            {
                var IM_ToStop = IM;
                IM = null;
                IM_ToStop.FinishedInterpolation(null);
            }
            bCollideWorld = true;
            SetCollision(true, true, true);
            if (IsInState("FlyingOnPath")) GotoState("PlayerWalking");
        }

        /// <summary>
        /// hgame.BroomHarry.GetOnPath: a transition (two dynamic points, the second at 900) to the point at StartPoint, or
        /// to the second-closest point of the path.
        /// </summary>
        public virtual bool GetOnPath(Name Path, int StartPoint = 0)
        {
            if (Path.IsNone) return false;
            Engine.InterpolationPoint TransPoint = null;
            if (StartPoint != 0)
            {
                foreach (var I in AllActors<Engine.InterpolationPoint>(Path))
                    if (I.Position == StartPoint) { TransPoint = I; iTransPoint = I.Position; break; }
            }
            else
            {
                TransPoint = QuidditchPawn.SecondClosestPoint(this, Path, out int iSecond);
                iTransPoint = iSecond;
            }
            if (TransPoint == null) return false;
            if (TransPath[1] == null)
            {
                TransPath[1] = this.SpawnUnowned(typeof(DynamicInterpolationPoint)) as DynamicInterpolationPoint;
                TransPath[1].Tag = TransPath[1].ObjectName;
                TransPath[1].Position = 1;
                TransPath[1].bEndOfPath = true;
            }
            TransPath[1].SetLocation(TransPoint.Location);
            TransPath[1].SetRotation(TransPoint.Rotation);
            TransPath[1].DesiredSpeed = 900.0f;
            TransPath[1].StartControlPoint = TransPoint.StartControlPoint;
            TransPath[1].EndControlPoint = TransPoint.EndControlPoint;
            if (TransPath[0] == null)
            {
                TransPath[0] = this.SpawnUnowned(typeof(DynamicInterpolationPoint), TransPath[1].Tag) as DynamicInterpolationPoint;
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
            TransPath[0].StartControlPoint = X * 1000f;
            TransPath[0].EndControlPoint = X * -1000f;
            SetCollision(true, false, false);
            bCollideWorld = false;
            bInterpolating = true;
            SetPhysics(EPhysics.PHYS_None);
            IM = Spawn<Engine.InterpolationManager>(this);
            IM?.Init(TransPath[1], 1.0f, false);
            return true;
        }

        /// <summary>
        /// hgame.BroomHarry.PlayerTrack (following the Snitch): the player's pitch/yaw input moves his offset around the
        /// Snitch's track point (±TrackingOffsetRange); he steers at it, full speed (1200) when far, matching the Snitch
        /// within 50 of the track distance; a pending dodge; a swish when the offset changes fast.
        /// </summary>
        public virtual void PlayerTrack(float DeltaTime)
        {
            float fLastHorzOffset = fTargetTrackHorzOffset;
            fTargetTrackHorzOffset += (bBroomYawRight - bBroomYawLeft) * 350.0f * DeltaTime;
            fTargetTrackHorzOffset += aBroomYaw * fBroomSensitivity * TrackingOffsetRange_Horz;
            fTargetTrackHorzOffset += aJoyBroomYaw * fJoyBroomSensitivity * 350.0f * DeltaTime;
            if (fTargetTrackHorzOffset > TrackingOffsetRange_Horz) fTargetTrackHorzOffset = TrackingOffsetRange_Horz;
            else if (fTargetTrackHorzOffset < -TrackingOffsetRange_Horz) fTargetTrackHorzOffset = -TrackingOffsetRange_Horz;
            float fLastVertOffset = fTargetTrackVertOffset;
            float fDeltaPitch = (bBroomPitchUp - bBroomPitchDown) * 350.0f * DeltaTime;
            fDeltaPitch -= aBroomPitch * fBroomSensitivity * TrackingOffsetRange_Vert;
            fDeltaPitch -= aJoyBroomPitch * fJoyBroomSensitivity * 350.0f * DeltaTime;
            if (bInvertBroomPitch) fDeltaPitch = -fDeltaPitch;
            fTargetTrackVertOffset += fDeltaPitch;
            if (fTargetTrackVertOffset > TrackingOffsetRange_Vert) fTargetTrackVertOffset = TrackingOffsetRange_Vert;
            else if (fTargetTrackVertOffset < -TrackingOffsetRange_Vert) fTargetTrackVertOffset = -TrackingOffsetRange_Vert;
            var lft = LookForTarget;
            GetAxes(lft != null ? lft.Rotation : Rotator.Zero, out _, out var TargetY, out var TargetZ);
            var TargetTrackPoint = LocationOf(lft) + TargetY * fTargetTrackHorzOffset + TargetZ * (fTargetTrackVertOffset - CollisionHeight);
            var TargetDir = TargetTrackPoint - Location;
            DesiredRotation = ToRotator(TargetDir);
            GetAxes(Rotation, out var X, out _, out _);
            AccelRate = bEasingUpToSpeed ? 1100.0f : 5000.0f;
            Acceleration = X * AccelRate;
            DesiredSpeed = 1.0f;
            if (vDodgeVel != Vector.Zero)
            {
                Velocity += vDodgeVel * 175f;
                vDodgeVel = Vector.Zero;
            }
            float TargetDist = VSize(TargetDir) - fTargetTrackDist;
            if (TargetDist > 50f) AirSpeed = MaxSpeed;
            else
            {
                float TargetSpeed = VSize(lft != null ? lft.Velocity : Vector.Zero);
                AirSpeed = TargetDist / 50f * (MaxSpeed - TargetSpeed) + TargetSpeed;
                if (AirSpeed < 0f) AirSpeed = 0f;
            }
            float CurrentSpeed = VSize(Velocity);
            if (CurrentSpeed >= 200f || Abs(CurrentSpeed - AirSpeed) < 75f) bEasingUpToSpeed = false;
            if (Level.TimeSeconds > fNextTimeSafeToWoosh && CurrentSpeed > 75f
                && (Abs(fTargetTrackHorzOffset - fLastHorzOffset) / DeltaTime > 150f || Abs(fTargetTrackVertOffset - fLastVertOffset) / DeltaTime > 150f))
            {
                var Woosh = SlowWooshSounds[Rand(NUM_SLOW_WOOSH_SOUNDS)];
                float fPitch = RandRange(1.0f, 1.5f);
                PlaySound(Woosh, SoundSlot.Misc, 1.0f, false, 1000f, fPitch);
                fNextTimeSafeToWoosh = Level.TimeSeconds + GetSoundDuration(Woosh) / fPitch + 0.1f;
            }
            UpdateBroomSound();
        }

        /// <summary>
        /// hgame.BroomHarry.TakeDamage (while flying freely): the bump animation, an ouch (not for a Seeker's non-kick
        /// hit), the Director told of kicks and Bludgers; unless invincible half the damage (×ArmorDamageScale with the
        /// armour) off his health; at 0 he falls.
        /// </summary>
        public override void Global_TakeDamage(int Damage, Pawn InstigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (!IsInState("PlayerWalking")) return;
            Engine.HeadLook.StopHeadLook(this);
            WatchTarget = null;
            PlayAnim("Bump", 1f, 0.2f);
            bHit = true;
            if (InstigatedBy != null && InstigatedBy.IsA("Seeker") && DamageType != "Kicked") return;
            PlaySound(HurtSound[Rand(15)], SoundSlot.Talk, null, true);
            if (DamageType == "Kicked" || DamageType == "Bludgered") Director?.OnTakeDamage(this, Damage, InstigatedBy, DamageType);
            if (bInvincible) return;
            int EffectiveDamage = QuidArmorStatus != null && QuidArmorStatus.GetCount() > 0 ? Int(Damage * 0.5f * ArmorDamageScale) : Int(Damage * 0.5f);
            AddHealth(-EffectiveDamage);
            if (GetHealthCount() <= 0) KillHarry(true);
        }

        public override void KillHarry(bool bImmediateDeath) => GotoState("BroomDying");

        public override void DoDrinkWiggenwell()
        {
            if (!IsInState("PlayerWalking") || bHit || bHitWall) return;
            Engine.HeadLook.StopHeadLook(this);
            WatchTarget = null;
            base.DoDrinkWiggenwell();
        }

        public override void Global_PlayInAir() { }
        public override void Global_PlayWaiting() { }

        public virtual void NoteAnotherReversal()
        {
            fTimesOfLastReversals[iNextReversalStat] = Level.TimeSeconds;
            ++iNextReversalStat;
            if (iNextReversalStat >= MAX_REVERSAL_STATS) iNextReversalStat = 0;
        }

        /// <summary>hgame.BroomHarry.GetReversalsPerSecond: the steering reversals of the last 2.5 s per second.</summary>
        public virtual float GetReversalsPerSecond()
        {
            int iReversals = 0, iStat = iNextReversalStat;
            do
            {
                if (iStat == 0) iStat = MAX_REVERSAL_STATS;
                --iStat;
                if (Level.TimeSeconds - fTimesOfLastReversals[iStat] > fReversalsStatPeriod) break;
                ++iReversals;
            }
            while (iReversals < MAX_REVERSAL_STATS);
            return iReversals / fReversalsStatPeriod;
        }

        /// <summary>hgame.BroomHarry.GetDodgeVelFromHitwall: away from the wall and toward the target (the Snitch's
        /// remembered position 300 away), leaning up or down.</summary>
        public virtual Vector GetDodgeVelFromHitwall(Actor aSelf, Vector vHitNormal, Actor LFT) => DodgeVelFromHitwall(aSelf, vHitNormal, LFT);

        /// <summary>GetDodgeVelFromHitwall's body (it reads nothing of the broom Harry; QuidditchPlayer.HitWall calls it
        /// through player 1's Harry).</summary>
        internal static Vector DodgeVelFromHitwall(Actor aSelf, Vector vHitNormal, Actor LFT)
        {
            Vector V = LFT is Snitch s ? s.GetTargetVector(aSelf.Location, 300.0f) : LocationOf(LFT);
            V = Normal(V - aSelf.Location);
            var vVel = (V + vHitNormal * 0.8f) / 2;
            if (vVel.Z > 0f) vVel.Z = Abs(vVel.X) + Abs(vVel.Y) / 2;
            else vVel.Z = -Abs(vVel.X) + Abs(vVel.Y) / 2;
            return Normal(vVel);
        }

        static ActorState SuperOf(StateNode n) => n.Super as ActorState;

        static void LoopPrimaryAndSecondary(BroomHarry self)
        {
            if (!self.PrimaryAnim.IsNone) self.LoopAnim(self.PrimaryAnim, 1f, 1.0f);
            if (!self.SecondaryAnim.IsNone) self.LoopAnim(self.SecondaryAnim, 1f, 1.0f);
        }

        /// <summary>state PlayerWalking: free flight or Snitch tracking.</summary>
        public new partial class PlayerWalking
        {
            /// <summary>harry's PlayerWalking.BeginState, flying, collision; with no Director the camera in Quidditch mode.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BroomHarry)a;
                SuperOf(this)?.BeginState(a);
                self.SetPhysics(EPhysics.PHYS_Flying);
                self.bCollideWorld = true;
                self.SetCollision(true, true, true);
                if (self.Director == null)
                    foreach (var Camera in self.AllActors<BaseCam>()) { Camera.SetCameraMode(BaseCam.ECamMode.CM_Quidditch); break; }
                self.fTimeForNextKickUpdate = self.Level.TimeSeconds;
                self.fTimeForNextWatchUpdate = self.Level.TimeSeconds;
            }

            public override void EndState(Actor a)
            {
                var self = (BroomHarry)a;
                Engine.HeadLook.StopHeadLook(self);
                self.WatchTarget = null;
                SuperOf(this)?.EndState(a);
            }

            /// <summary>Track the Snitch (or fly freely); destination ahead; the animation; lost sight of the target: a look
            /// around after 1–4 s; the kick and watch targets refreshed.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                if (self.LookForTarget != null) self.PlayerTrack(DeltaTime);
                else self.PlayerMove(DeltaTime);
                self.Destination = self.Location + ToVector(self.Rotation) * 100f;
                self.DeterminePrimaryAnim();
                if (self.LookForTarget != null && (self.LookForTarget.bHidden || !self.CanSee(self.LookForTarget)))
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
                    self.SetTimer(0f, false);
                }
                if (self.Level.TimeSeconds > self.fTimeForNextKickUpdate)
                {
                    self.UpdateKickTarget();
                    self.fTimeForNextKickUpdate = self.Level.TimeSeconds + 1.0f;
                }
                if (self.Level.TimeSeconds > self.fTimeForNextWatchUpdate)
                {
                    self.UpdateWatchTarget();
                    self.fTimeForNextWatchUpdate = self.Level.TimeSeconds + self.RandRange(1.0f, 1.2f);
                }
            }

            /// <summary>
            /// Free flight: the control device (buttons, joystick, or the mouse when allowed) by the last input; the
            /// rotation; full acceleration forward; boost (AirSpeedBoost) or the normal speed less a deceleration that
            /// builds while turning hard or braking (0.4 s / 2.5 s rates).
            /// </summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                const float HiDecelRate = 0.2f, DecelRate = 2.5f;
                if (Abs(self.bBroomPitchUp) > 0.0005f || Abs(self.bBroomPitchDown) > 0.0005f)
                {
                    if (self.ePitchControlDevice == EControlDevice.DEVICE_Mouse) self.fMousePitch = 0f;
                    self.ePitchControlDevice = EControlDevice.DEVICE_Button;
                }
                else if (Abs(self.aJoyBroomPitch) > 0.0005f)
                {
                    if (self.ePitchControlDevice == EControlDevice.DEVICE_Mouse) self.fMousePitch = 0f;
                    self.ePitchControlDevice = EControlDevice.DEVICE_Joystick;
                }
                else if (self.bAllowBroomMouse && Abs(self.aBroomPitch) > 0.0005f) self.ePitchControlDevice = EControlDevice.DEVICE_Mouse;
                if (Abs(self.bBroomYawLeft) > 0.0005f || Abs(self.bBroomYawRight) > 0.0005f)
                {
                    if (self.eYawControlDevice == EControlDevice.DEVICE_Mouse) self.fMouseYaw = 0f;
                    self.eYawControlDevice = EControlDevice.DEVICE_Button;
                }
                else if (Abs(self.aJoyBroomYaw) > 0.0005f)
                {
                    if (self.eYawControlDevice == EControlDevice.DEVICE_Mouse) self.fMouseYaw = 0f;
                    self.eYawControlDevice = EControlDevice.DEVICE_Joystick;
                }
                else if (self.bAllowBroomMouse && Abs(self.aBroomYaw) > 0.0005f) self.eYawControlDevice = EControlDevice.DEVICE_Mouse;
                switch (self.ePitchControlDevice)
                {
                    case EControlDevice.DEVICE_Mouse:
                        if (self.bInvertBroomPitch) self.fMousePitch += self.aBroomPitch * self.fBroomSensitivity;
                        else self.fMousePitch -= self.aBroomPitch * self.fBroomSensitivity;
                        if (self.fMousePitch > 1.5f) self.fMousePitch = 1.5f;
                        else if (self.fMousePitch < -1.5f) self.fMousePitch = -1.5f;
                        break;
                    case EControlDevice.DEVICE_Joystick:
                        self.fPitchControl = self.bInvertBroomPitch ? self.aJoyBroomPitch * self.fJoyBroomSensitivity : -self.aJoyBroomPitch * self.fJoyBroomSensitivity;
                        break;
                    case EControlDevice.DEVICE_Button:
                        self.fPitchControl = 1.0f * self.bBroomPitchUp - 1.0f * self.bBroomPitchDown;
                        if (self.bInvertBroomPitch) self.fPitchControl = -self.fPitchControl;
                        break;
                    default:
                        self.fPitchControl = 0f;
                        break;
                }
                switch (self.eYawControlDevice)
                {
                    case EControlDevice.DEVICE_Mouse:
                        self.fMouseYaw += self.aBroomYaw * self.fBroomSensitivity;
                        if (self.fMouseYaw > 1.5f) self.fMouseYaw = 1.5f;
                        else if (self.fMouseYaw < -1.5f) self.fMouseYaw = -1.5f;
                        if (self.fMouseYaw > 0.5f) self.fYawControl = self.fMouseYaw - 0.3f;
                        else if (self.fMouseYaw < -0.5f) self.fYawControl = self.fMouseYaw + 0.3f;
                        else self.fYawControl = 0f;
                        break;
                    case EControlDevice.DEVICE_Joystick:
                        self.fYawControl = self.aJoyBroomYaw * self.fJoyBroomSensitivity;
                        break;
                    case EControlDevice.DEVICE_Button:
                        self.fYawControl = 1.0f * self.bBroomYawRight - 1.0f * self.bBroomYawLeft;
                        break;
                    default:
                        self.fYawControl = 0f;
                        break;
                }
                self.UpdateRotation(DeltaTime, 1.0f);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.Acceleration = X * 200000.0f;
                if ((self.bBroomBoost != 0 || self.bAuxBoost) && self.bBroomBrake == 0) self.AirSpeed = self.AirSpeedBoost;
                else
                {
                    if (Abs(self.fYawControl) > 0.2f || self.bBroomBrake != 0)
                    {
                        if (self.Deceleration < self.AirSpeedNormal / 2) self.Deceleration += Int(self.AirSpeedNormal / 2 / DecelRate * DeltaTime);
                    }
                    else if (self.Deceleration > 0)
                    {
                        if (self.Deceleration > 0.4f * self.AirSpeedNormal) self.Deceleration += Int(-(self.AirSpeedNormal / 2 / HiDecelRate * DeltaTime));
                        else self.Deceleration += Int(-(self.AirSpeedNormal / 2 / DecelRate * DeltaTime));
                        if (self.Deceleration < 0) self.Deceleration = 0;
                    }
                    self.AirSpeed = self.AirSpeedNormal - self.Deceleration;
                }
                self.UpdateBroomSound();
            }

            /// <summary>
            /// The broom's rotation: pitch from the mouse position (dead zone 0.15) or the pitch rate (buttons: back to level
            /// when released), clamped to the pitch limits; yaw from the yaw control (wall avoidance when not steering);
            /// steering reversals counted; the view yaw drives the yaw.
            /// </summary>
            public override void UpdateRotation(PlayerPawn p, float DeltaTime, float maxPitch)
            {
                var self = (BroomHarry)p;
                var NewRotation = self.Rotation;
                float fPitchLimitHi = self.PitchLimitUp * (16384 / 90.0f);
                float fPitchLimitLo = 65536.0f - self.PitchLimitDown * (16384 / 90.0f);
                switch (self.ePitchControlDevice)
                {
                    case EControlDevice.DEVICE_Mouse:
                    {
                        float fEffectiveMousePitch;
                        if (self.fMousePitch > 0.15f)
                        {
                            fEffectiveMousePitch = self.fMousePitch - 0.15f;
                            if (fEffectiveMousePitch > 1.0f) fEffectiveMousePitch = 1.0f;
                        }
                        else if (self.fMousePitch < -0.15f)
                        {
                            fEffectiveMousePitch = self.fMousePitch + 0.15f;
                            if (fEffectiveMousePitch < -1.0f) fEffectiveMousePitch = -1.0f;
                        }
                        else fEffectiveMousePitch = 0f;
                        NoteReversal(self, fEffectiveMousePitch, ref self.bLastPitchNeg);
                        NewRotation.Pitch = Int(fEffectiveMousePitch * fPitchLimitHi);
                        NewRotation.Pitch &= 65535;
                        break;
                    }
                    case EControlDevice.DEVICE_Joystick:
                        NoteReversal(self, self.fPitchControl, ref self.bLastPitchNeg);
                        NewRotation.Pitch += Int(self.RotationRate.Pitch * DeltaTime * self.fPitchControl);
                        NewRotation.Pitch &= 65535;
                        if (NewRotation.Pitch > fPitchLimitHi && NewRotation.Pitch < fPitchLimitLo)
                            NewRotation.Pitch = Int(self.fPitchControl > 0f ? fPitchLimitHi : fPitchLimitLo);
                        break;
                    case EControlDevice.DEVICE_Button:
                        NoteReversal(self, self.fPitchControl, ref self.bLastPitchNeg);
                        if (Abs(self.fPitchControl) < 0.0005f)
                        {
                            float DeltaPitch = self.Rotation.Pitch >= 32768 ? 65536.0f - self.Rotation.Pitch : self.Rotation.Pitch;
                            self.fPitchControl = DeltaPitch / (self.RotationRate.Pitch * DeltaTime);
                            if (self.fPitchControl > 1.0f) self.fPitchControl = 1.0f;
                            if (self.Rotation.Pitch < 32768) self.fPitchControl = -self.fPitchControl;
                        }
                        NewRotation.Pitch += Int(self.RotationRate.Pitch * DeltaTime * self.fPitchControl);
                        NewRotation.Pitch &= 65535;
                        if (NewRotation.Pitch > fPitchLimitHi && NewRotation.Pitch < fPitchLimitLo)
                            NewRotation.Pitch = Int(self.fPitchControl > 0f ? fPitchLimitHi : fPitchLimitLo);
                        break;
                }
                NoteReversal(self, self.fYawControl, ref self.bLastYawNeg);
                if (Abs(self.fYawControl) < 0.0005f)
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
                if (self.Acceleration == Vector.Zero) YawVal = 4.0f / 3.0f * YawVal;
                self.ViewRotation.Yaw += Int(YawVal);
                self.ViewShake(DeltaTime);
                NewRotation.Yaw = self.ViewRotation.Yaw;
                self.SetRotation(NewRotation);
                self.DesiredRotation = self.Rotation;
            }

            static void NoteReversal(BroomHarry self, float control, ref bool bLastNeg)
            {
                if (control < 0f && !bLastNeg)
                {
                    self.NoteAnotherReversal();
                    bLastNeg = true;
                }
                else if (control > 0f && bLastNeg)
                {
                    self.NoteAnotherReversal();
                    bLastNeg = false;
                }
            }

            /// <summary>
            /// A wall (not a ceiling): once per bump a collision sound, damage by speed (unless invincible), the bump
            /// animation, the Director told; unless nearly flat, the avoidance rate and a dodge.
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
                    self.PlaySound(self.HitSounds[self.Rand(NUM_HIT_SOUNDS)], SoundSlot.Interact, fVolume, false, null, self.RandRange(0.8f, 1.2f));
                    if (self.WallDamage > 0)
                    {
                        int EffectiveDamage = Int(self.WallDamage * fSpeed / self.AirSpeedNormal);
                        if (!self.bInvincible && EffectiveDamage > 0)
                        {
                            self.PlaySound(self.HurtSound[self.Rand(15)], SoundSlot.Talk, null, true);
                            self.AddHealth(-EffectiveDamage);
                            if (self.GetHealthCount() <= 0) self.KillHarry(true);
                        }
                    }
                    Engine.HeadLook.StopHeadLook(self);
                    self.WatchTarget = null;
                    self.PlayAnim("Bump", 1f, 0.1f);
                    self.Director?.OnHitEvent(self);
                }
                if (Abs(HitNormal.Z) >= 0.985f) return;
                self.fWallAvoidanceRate = 1.0f - Abs(HitNormal.Z) / 0.985f;
                self.vDodgeVel = self.GetDodgeVelFromHitwall(self, HitNormal, self.LookForTarget);
                self.bHittingWall = true;
            }

            /// <summary>A bump (not a Quidditch player or Bludger): react, a hit sound (the goal post's own), stopped, WallDamage
            /// unless invincible, the Director told.</summary>
            public override void Bump(Actor a, Actor Other)
            {
                var self = (BroomHarry)a;
                var Target = Other as Pawn;
                if (self.bHit || Target == null || Target.IsA("QuidditchPlayer") || Target.IsA("Bludger")) return;
                self.PlayAnim("React");
                if (Target.IsA("QuidGoal")) self.PlaySound("HPSounds.Quidditch_sfx.Q_BRM_HitPole_01", SoundSlot.Interact, 0.7f, false, 1000f, self.RandRange(0.8f, 1.2f));
                else self.PlaySound(self.HitSounds[self.Rand(NUM_HIT_SOUNDS)], SoundSlot.Interact, 0.7f, false, 1000f, self.RandRange(0.8f, 1.2f));
                self.Velocity = new Vector(0f, 0f, 1f);
                self.bHit = true;
                if (!self.bInvincible) self.AddHealth(-self.WallDamage);
                self.Director?.OnBumpEvent(self, Other);
            }

            public override void Timer(Actor a)
            {
                a.PlayAnim("Look", 1f, 1.0f);
                a.SetTimer(a.FRand() * 4.0f + 1.5f, false);
            }

            public override void AnimEnd(Actor a)
            {
                var self = (BroomHarry)a;
                LoopPrimaryAndSecondary(self);
                self.bHitWall = false;
                self.bHit = false;
            }
        }

        /// <summary>state stateCutIdle: still (AirSpeed 0); harry's global tick, the animation.</summary>
        public new partial class stateCutIdle
        {
            public override void BeginState(Actor a) => ((BroomHarry)a).AirSpeed = 0f;
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                self.Global_PlayerTick(DeltaTime);
                self.DeterminePrimaryAnim();
                self.UpdateBroomSound();
            }
            public override void AnimEnd(Actor a) => LoopPrimaryAndSecondary((BroomHarry)a);
        }

        /// <summary>state FlyingOnPath: a cut scene's path; at its end the cue and cut-scene idle.</summary>
        public partial class FlyingOnPath
        {
            public override void BeginState(Actor a) { }
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                self.Global_PlayerTick(DeltaTime);
                self.ViewRotation = self.Rotation;
                self.DeterminePrimaryAnim();
                self.UpdateBroomSound();
            }
            public override void AnimEnd(Actor a) => LoopPrimaryAndSecondary((BroomHarry)a);
            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (BroomHarry)a;
                if (self.IM == null) return;
                self.IM = null;
                if (self.CutCommandCue != "")
                {
                    self.CutCue(self.CutCommandCue);
                    self.CutCommandCue = "";
                    self.GotoState("stateCutIdle");
                }
            }
        }

        /// <summary>state Pursue: straight after the look-for target at a multiple of its speed.</summary>
        public partial class Pursue
        {
            public override void BeginState(Actor a) { }
            public override void EndState(Actor a) { }
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                self.Global_PlayerTick(DeltaTime);
                if (self.LookForTarget == null || self.LookForTarget.bHidden) self.GotoState("PlayerWalking");
                var TargetDir = LocationOf(self.LookForTarget) - self.Location;
                self.DesiredRotation = ToRotator(TargetDir);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.Acceleration = X * 200000.0f;
                float tv = VSize(self.LookForTarget != null ? self.LookForTarget.Velocity : Vector.Zero);
                if (VSize(TargetDir) < 150.0f) self.AirSpeed = tv * 1.0f;
                else if (VSize(TargetDir) < 300.0f) self.AirSpeed = tv * 1.25f;
                else self.AirSpeed = tv * 1.9f;
                self.DesiredSpeed = self.AirSpeed;
                self.ViewRotation = self.Rotation;
                self.DeterminePrimaryAnim();
                self.UpdateBroomSound();
            }
        }

        /// <summary>state Hit: the bump animation, then flying again.</summary>
        public partial class Hit
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void BeginState(Actor a) { }
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                self.Global_PlayerTick(DeltaTime);
                self.UpdateBroomSound();
            }
            public override int Code(Actor a, int pc)
            {
                var self = (BroomHarry)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Bump");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.bHitWall = false;
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state BroomDying: the fall animation, the Director told he is dying, hanging, falling; landing (or 10 s)
        /// tells the Director he died.</summary>
        public partial class BroomDying
        {
            public override string[] Labels => _beginLoop;
            public override void BeginState(Actor a) { }
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                self.Global_PlayerTick(DeltaTime);
                self.UpdateBroomSound();
            }
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (BroomHarry)a;
                self.Director?.OnPlayersDeath();
                self.SetTimer(0f, false);
            }
            public override void Timer(Actor a) => ((BroomHarry)a).Director?.OnPlayersDeath();
            public override void AnimEnd(Actor a) { }
            public override int Code(Actor a, int pc)
            {
                var self = (BroomHarry)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Fall");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.Director?.OnPlayerDying();
                        self.LoopAnim("Hang");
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

        /// <summary>
        /// state Catching: the catch animation and sound; 25/30 s later the target (the Snitch's proxy) in his right hand,
        /// then (with a path) onto the win path; the hold animation. Tracking continues until caught (or without a path).
        /// </summary>
        public partial class Catching
        {
            public override string[] Labels => _beginLoop;
            public override void BeginState(Actor a)
            {
                var self = (BroomHarry)a;
                self.fTargetTrackHorzOffset = 0f;
                self.fTargetTrackVertOffset = 0f;
            }
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (BroomHarry)p;
                if (!self.bCaughtTarget || self.PathAfterCatch.IsNone) self.PlayerTrack(DeltaTime);
            }
            public override void EndState(Actor a) => ((BroomHarry)a).SetSecondaryAnimation(Name.None);
            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (BroomHarry)a;
                if (self.IM == null) return;
                self.IM = null;
                self.IPSpeed = 900.0f;
                self.FlyOnPath(self.PathAfterCatch, self.iTransPoint);
            }
            public override void DoCatch(BroomHarry self)
            {
                Actor ActualTarget = self.LookForTarget is Snitch ? (self.TargetToCatch as Snitch)?.CreateCatchProxy() : self.LookForTarget;
                if (ActualTarget == null) return;
                ActualTarget.SetPhysics(EPhysics.PHYS_Trailer);
                ActualTarget.SetOwner(self);
                ActualTarget.AttachToOwner("RightHand");
                ActualTarget.bTrailerPrePivot = true;
                ActualTarget.PrePivot = new Vector(3.0f, -3.0f, 0f);
                self.bCaughtTarget = true;
            }
            public override int Code(Actor a, int pc)
            {
                var self = (BroomHarry)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Catch", 1f, 0.1f);
                        self.PlaySound("HPSounds.Quidditch_sfx.Q_snitch_catch", SoundSlot.Interact);
                        self.Sleep(25.0f / 30.0f);
                        return 2;
                    case 2:
                        self.DoCatch();
                        if (!self.PathAfterCatch.IsNone) self.GetOnPath(self.PathAfterCatch);
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.SetSecondaryAnimation("Hold", 0f, 0.1f);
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
