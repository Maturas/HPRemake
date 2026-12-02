using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.BaseCam (work/hp2/src/hgame/BaseCam.uc): HP2's camera works by camera <b>sets</b> (CamSettings:
    /// look-at offset/distance, move/rotation tightness and speed) and modes (Standard, CutScene, Transition, FlyingCar,
    /// Quidditch, Dueling, Boss, Free); it follows a BaseCamTarget. Cut-scene commands: Capture/Release, GoHome, FlyTo,
    /// Target ..., IgnoreTarget*, Locked/UnLock, FOV, Shake, Flash, FadeIn/FadeOut. HP1's BaseCam (states, not sets) is a
    /// different class and is not shared. Boss/Quidditch/Free tick details are later chunks.
    /// </summary>
    public partial class BaseCam
    {
        // UnrealScript float → rotator component: truncation (EX_FloatToInt).
        static int I(float f) => UMath.Ftol(f);
        static Rotator Scale(Rotator r, float f) => new Rotator(I(r.Pitch * f), I(r.Yaw * f), I(r.Roll * f));

        public virtual float ConvertRotToDeg(int iRot) => (iRot & 65535) / 65536f * 360f;
        public virtual float ConvertDegToRot(float fDeg) => fDeg / 360f * 65536f;
        public virtual void SetYaw(float fYaw) => rDestRotation.Yaw = I(fYaw);
        public virtual void SetPitch(float fPitch) => rDestRotation.Pitch = I(fPitch);
        public virtual void SetRoll(float fRoll) => rDestRotation.Roll = I(fRoll);
        public virtual void SetMinPitch(float fPitch) => fCurrentMinPitch = fPitch;
        public virtual void SetMaxPitch(float fPitch) => fCurrentMaxPitch = fPitch;
        public virtual void SetRotStep(Rotator Step) => rRotationStep = Step;
        public virtual void SetMoveBackTightness(float f) => fMoveBackTightness = f;
        public virtual void SetRotTightness(float f) => CurrentSet.fRotTightness = f;
        public virtual void SetRotSpeed(float f) => CurrentSet.fRotSpeed = f;
        public virtual void SetMoveTightness(float f) => CurrentSet.fMoveTightness = f;
        public virtual void SetMoveSpeed(float f) => CurrentSet.fMoveSpeed = f;
        public virtual void SetDistance(float fDist) { CurrentSet.fLookAtDistance = fDist; fCurrLookAtDistance = fDist; }
        public virtual void SetOffset(Vector V) => CamTarget?.SetOffset(V);
        public virtual void SetXOffset(float X) => CamTarget?.SetXOffset(X);
        public virtual void SetYOffset(float Y) => CamTarget?.SetYOffset(Y);
        public virtual void SetZOffset(float Z) => CamTarget?.SetZOffset(Z);
        public virtual void SetSyncPosWithTarget(bool b) => bSyncPositionWithTarget = b;
        public virtual void SetSyncRotWithTarget(bool b) => bSyncRotationWithTarget = b;

        /// <summary>hgame.BaseCam.SetPosition.</summary>
        public virtual void SetPosition(Vector Pos)
        {
            if (bSyncPositionWithTarget && CamTarget != null)
            {
                rDestRotation = Rotation; rCurrRotation = Rotation;
                vDestPosition = Location; vCurrPosition = Location;
                CurrentSet.fLookAtDistance = VSize(CamTarget.Location - Pos);
                rDestRotation = Normal(CamTarget.Location - Pos).Rotation();
            }
            else vDestPosition = Pos;
        }

        /// <summary>hgame.BaseCam.SetCameraMode: remember the last mode, enter the mode's state.</summary>
        public virtual void SetCameraMode(ECamMode eMode)
        {
            string state = null;
            switch (eMode)
            {
                case ECamMode.CM_Startup: state = "StateStartup"; break;
                case ECamMode.CM_Idle: state = "stateIdle"; break;
                case ECamMode.CM_Transition: LastCamMode = CameraMode; TransitionToCameraMode(ECamMode.CM_Standard); return;
                case ECamMode.CM_Standard: state = "StateStandardCam"; break;
                case ECamMode.CM_FlyingCar: state = "StateFlyingCarCam"; break;
                case ECamMode.CM_Quidditch: state = "StateQuidditchCam"; break;
                case ECamMode.CM_Dueling: state = "StateDuelingCam"; break;
                case ECamMode.CM_CutScene: state = "StateCutSceneCam"; break;
                case ECamMode.CM_Boss: state = "StateBossCam"; break;
                case ECamMode.CM_Free: state = "StateFreeCam"; break;
            }
            if (state == null) return;
            LastCamMode = CameraMode;
            CameraMode = eMode;
            GotoState(state);
        }

        public virtual void TransitionToCameraMode(ECamMode eMode)
        {
            CameraModeTransition = eMode;
            GotoState("StateTransition");
        }

        /// <summary>hgame.BaseCam.PreBeginPlay: no collision (the original does not call Super).</summary>
        public override void Global_PreBeginPlay()
        {
            SetCollision(false, false, false);
            bCollideWorld = false;
            fPitchMovingInThreshold = 0f;
            fPitchMovingInSpread = 10000f;
            fDistanceScalarMin = 0.15f;
        }

        /// <summary>hgame.BaseCam.PostBeginPlay: player 1's Harry, the camera target (owner of this camera).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
            // Spawn(class'BaseCamTarget') without a SpawnOwner: UE1 AActor::execSpawn defaults the owner to None (the
            // golden event logs show it: TimedCue/CutScriptDisk spawn rows carry Owner None). HP.Sim's Spawn helper
            // defaults to the spawner, which made camera and target own each other — and ULevel::SingleLineCheck's
            // owner-chain skip (IsOwnedBy) loop forever on a world hit (the H2.2 partner-camera hang at PrivetDr 4212).
            if (CamTarget == null) CamTarget = (BaseCamTarget)XLevel.SpawnActor(typeof(BaseCamTarget), null, default, Location, Rotation, Instigator);
            SetOwner(CamTarget);
            if (CamTarget != null) CamTarget.Cam = this;
        }

        public virtual void InitRotation(Rotator Rot)
        {
            rDestRotation = new Rotator(Rot.Pitch & 65535, Rot.Yaw & 65535, Rot.Roll & 65535);
            vForward = Normal(DesiredRotation.Vector());
            rCurrRotation = rDestRotation;
            DesiredRotation = rDestRotation;
            SetRotation(DesiredRotation);
        }

        public virtual void InitPosition(Vector Pos)
        {
            vDestPosition = Pos;
            CheckCollisionWithWorld();
            vCurrPosition = vDestPosition;
            SetLocation(vDestPosition);
        }

        public virtual void InitSettings(CamSettings CamSet, bool bSyncWithTargetPos, bool bSyncWithTargetRot)
        {
            CurrentSet = CamSet;
            fDistanceScalar = 1.0f;
            rRotationStep = Rotator.Zero;
            rSavedRotation = Rotation;
            bSyncRotationWithTarget = bSyncWithTargetRot;
            bSyncPositionWithTarget = bSyncWithTargetPos;
            fDistanceScalarMin = 0.15f;
            fCurrLookAtDistance = CurrentSet.fLookAtDistance;
        }

        public virtual void InitTarget(Actor A)
        {
            CamTarget?.SetAttachedTo(A);
            CamTarget?.SetOffset(CurrentSet.vLookAtOffset);
        }

        public virtual void InitPositionAndRotation(bool bSnapToNewPosAndRot)
        {
            if (CamTarget == null) return;
            if (bSnapToNewPosAndRot)
            {
                InitRotation(CamTarget.Rotation);
                InitPosition(CamTarget.Location + Rot(new Vector(-CurrentSet.fLookAtDistance, 0f, 0f), rDestRotation));
            }
            else
            {
                SetDestRotation(CamTarget.Rotation);
                vDestPosition = CamTarget.Location + Rot(new Vector(-CurrentSet.fLookAtDistance, 0f, 0f), rDestRotation);
                CheckCollisionWithWorld();
            }
            rDestRotation.Roll = 0;
            rCurrRotation.Roll = 0;
        }

        public virtual void UpdateDistance(float dt)
        {
            if (rCurrRotation.Pitch > fPitchMovingInThreshold)
            {
                fDistanceScalar = 1.0f - rCurrRotation.Pitch / fPitchMovingInSpread;
                if (fDistanceScalar < fDistanceScalarMin) fDistanceScalar = fDistanceScalarMin;
                fDestLookAtDistance = CurrentSet.fLookAtDistance * fDistanceScalar;
            }
            else fDestLookAtDistance = CurrentSet.fLookAtDistance;
            if (fMoveBackTightness > 0f && fCurrLookAtDistance != fDestLookAtDistance)
                fCurrLookAtDistance += (fDestLookAtDistance - fCurrLookAtDistance) * Math.Min(1.0f, fMoveBackTightness * dt);
        }

        public virtual void UpdateRotationUsingVectors(float dt)
        {
            var vDest = Normal(rDestRotation.Vector());
            var vCurr = vForward;
            if (bSyncRotationWithTarget && CamTarget != null)
            {
                vDest = CamTarget.Location - Location;
                vCurr = vDest;
            }
            else
            {
                float t = CurrentSet.fRotTightness > 0f ? Math.Min(1.0f, CurrentSet.fRotTightness * dt) : 1.0f;
                vCurr += (vDest - vCurr) * t;
            }
            vCurr = Normal(vCurr);
            rCurrRotation = vCurr.Rotation();
            vForward = vCurr;
            SetFinalRotation(vCurr.Rotation());
        }

        /// <summary>hgame.BaseCam.ApplyMouseXToDestYaw (boss offsets: H2.7).</summary>
        public virtual void ApplyMouseXToDestYaw(float dt, bool bApplyToBossOffset = false)
        {
            fMouseDeltaX = Math.Max(-20000f, Math.Min(20000f, (PlayerHarry?.SmoothMouseX ?? 0f) * dt));
            if (!bApplyToBossOffset)
            {
                rDestRotation.Yaw = I(rDestRotation.Yaw + fMouseDeltaX * CurrentSet.fRotSpeed);
                // Not the original (co-op, owner feedback L27 2026-11-14): HP2's camera turns only with the mouse, which a
                // local partner (gamepad) has not; players 2/3 turn theirs with the turn keys / right stick (ModernAim rate).
                if (PlayerHarry != null && PlayerHarry.PlayerIndex >= 1)
                    rDestRotation.Yaw = I(rDestRotation.Yaw + PlayerHarry.ModernTurn * ModernAim.KeyYawRate * dt);
            }
            else
            {
                rBossRotationOffset.Yaw = I(rBossRotationOffset.Yaw + fMouseDeltaX * CurrentSet.fRotSpeed);
                rBossRotationOffset.Yaw = Math.Max(-MaxBossAimRot, Math.Min(MaxBossAimRot, rBossRotationOffset.Yaw));
            }
        }

        public virtual void ApplyMouseYToDestPitch(float dt, bool bApplyToBossOffset = false)
        {
            fMouseDeltaY = (PlayerHarry?.SmoothMouseY ?? 0f) * dt;
            if (PlayerHarry != null && PlayerHarry.bInvertMouse) fMouseDeltaY = -fMouseDeltaY;
            fMouseDeltaY = Math.Max(-10000f, Math.Min(10000f, fMouseDeltaY));
            if (!bApplyToBossOffset)
            {
                rDestRotation.Pitch = I(rDestRotation.Pitch + fMouseDeltaY * CurrentSet.fRotSpeed);
                // Not the original (co-op, L27): the partners' look keys / right stick.
                if (PlayerHarry != null && PlayerHarry.PlayerIndex >= 1)
                    rDestRotation.Pitch = I(rDestRotation.Pitch + PlayerHarry.ModernLook * ModernAim.KeyPitchRate * 0.5f * dt * (PlayerHarry.bInvertMouse ? -1f : 1f));
                if (rDestRotation.Pitch > fCurrentMaxPitch) rDestRotation.Pitch = I(fCurrentMaxPitch);
                else if (rDestRotation.Pitch < fCurrentMinPitch) rDestRotation.Pitch = I(fCurrentMinPitch);
            }
            else
            {
                rBossRotationOffset.Pitch = I(rBossRotationOffset.Pitch + fMouseDeltaY * CurrentSet.fRotSpeed);
                rBossRotationOffset.Pitch = Math.Max(-MaxBossAimRot, Math.Min(MaxBossAimRot, rBossRotationOffset.Pitch));
            }
        }

        public virtual void SetDestRotation(Rotator NewRot) => rDestRotation = NewRot;

        /// <summary>hgame.BaseCam.UpdateRotation: step, then look at the target (sync) or ease toward the destination.</summary>
        public virtual void UpdateRotation(float dt)
        {
            rDestRotation += Scale(rRotationStep, dt);
            if (bSyncRotationWithTarget && CamTarget != null) rCurrRotation = (CamTarget.Location - Location).Rotation();
            else
            {
                float t = CurrentSet.fRotTightness > 0f ? Math.Min(1.0f, CurrentSet.fRotTightness * dt) : 1.0f;
                rCurrRotation += Scale(rDestRotation - rCurrRotation, t);
            }
            vForward = Normal(rCurrRotation.Vector());
            SetFinalRotation(rCurrRotation);
        }

        public virtual void SetFinalRotation(Rotator R)
        {
            R += rExtraRotation;
            rExtraRotation = Rotator.Zero;
            DesiredRotation = R;
            SetRotation(R);
        }

        /// <summary>hgame.BaseCam.UpdatePosition: behind the target (sync), world check, eased move.</summary>
        public virtual void UpdatePosition(float dt, bool bSkipWorldCheck = false)
        {
            if (bSyncPositionWithTarget && CamTarget != null)
                vDestPosition = CamTarget.Location + Rot(new Vector(-fCurrLookAtDistance, 0f, 0f), rCurrRotation);
            if (!bSkipWorldCheck) CheckCollisionWithWorld();
            float t = CurrentSet.fMoveTightness > 0f ? Math.Min(1.0f, CurrentSet.fMoveTightness * dt) : 1.0f;
            vCurrPosition += (vDestPosition - vCurrPosition) * t;
            SetLocation(vCurrPosition);
        }

        /// <summary>
        /// hgame.BaseCam.CheckCollisionWithWorld: pull the camera in front of world geometry (or a bBlockCamera actor) between
        /// it and its look-at point. **Approximation**: the traces use HP.Sim's Trace/TraceActors (level hits as LevelInfo).
        /// </summary>
        public virtual bool CheckCollisionWithWorld()
        {
            if (CamTarget == null) return false;
            var lookAt = CamTarget.Location;
            var att = CamTarget.aAttachedTo;
            if (att != null && !CamTarget.vOffset.IsZero())
            {
                var hit = Trace(out var hl, out var hn, CamTarget.Location, att.Location, false);
                if (hit != null && hit is LevelInfo) lookAt = hl + Normal(att.Location - hl) * 5.0f + hn;
            }
            var cushion = Normal(lookAt - vDestPosition) * 10.0f;
            var from = vDestPosition - cushion;
            foreach (var h in TraceActors(from, lookAt))
            {
                if (h.Actor == null || h.Actor == Owner) continue;
                if (h.Actor is LevelInfo || h.Actor.bBlockCamera)
                {
                    vDestPosition = h.Location + cushion;
                    fDestLookAtDistance = VSize(vDestPosition - lookAt);
                    fCurrLookAtDistance = fDestLookAtDistance;
                    return true;
                }
            }
            return false;
        }

        /// <summary>hgame.BaseCam.CameraCanSeeYou: in front of the camera.</summary>
        public virtual bool CameraCanSeeYou(Vector Pos)
        {
            var n = Rotation.Vector();
            return n.X * (Pos.X - Location.X) + n.Y * (Pos.Y - Location.Y) + n.Z * (Pos.Z - Location.Z) > 0f;
        }

        // ---- cut commands ----

        /// <summary>hgame.BaseCam.CutCommand (see the class summary).</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                SetCameraMode(ECamMode.CM_CutScene);
                return true;
            }
            if (EqI(c, "Release"))
            {
                CamTarget?.CutCommand("Release", "", false);
                SetCameraMode(ECamMode.CM_Standard);
                // falls through to Super.CutCommand("Release") as the original (HPawn's release)
            }
            else if (EqI(c, "GoHome"))
            {
                bSyncPositionWithTarget = true;
                SetPosition(Location);
                SetCameraMode(ECamMode.CM_Transition);
                sCutNotifyCue = cue;
                if (bFastFlag && PlayerHarry != null)
                {
                    InitSettings(CamSetStandard, false, true);
                    InitRotation(PlayerHarry.Rotation);
                    InitPosition(PlayerHarry.Location + CamSetStandard.vLookAtOffset + Rot(new Vector(-CurrentSet.fLookAtDistance, 0f, 0f), rDestRotation));
                    CamTarget?.SetAttachedTo(PlayerHarry);
                    CamTarget?.SetOffset(CamSetStandard.vLookAtOffset);
                    SetCameraMode(CameraModeTransition);
                    DoCutCueNotify();
                }
                return true;
            }
            else if (EqI(c, "FlyTo"))
            {
                bSyncPositionWithTarget = false;
                if (!bIgnoreTarget) bSyncRotationWithTarget = true;
                // falls through to HPawn's FlyTo
            }
            else if (EqI(c, "Target")) return CutCommand_ProcessTarget(Command, cue, bFastFlag);
            else if (EqI(c, "IgnoreTargetOn"))
            {
                bIgnoreTarget = true; bSyncPositionWithTarget = false; bSyncRotationWithTarget = false;
                sCutNotifyCue = cue; DoCutCueNotify();
                return true;
            }
            else if (EqI(c, "IgnoreTargetOff"))
            {
                bIgnoreTarget = false;
                sCutNotifyCue = cue; DoCutCueNotify();
                return true;
            }
            else if (EqI(c, "Locked"))
            {
                bSyncPositionWithTarget = true; bSyncRotationWithTarget = true;
                return CutCommand_ProcessLocked(Command, cue, bFastFlag);
            }
            else if (EqI(c, "UnLock"))
            {
                bSyncPositionWithTarget = false; bSyncRotationWithTarget = true;
                sCutNotifyCue = cue; DoCutCueNotify();
                return true;
            }
            else if (EqI(c, "FOV")) return CutCommand_ProcessFOV(Command, cue, bFastFlag);
            else if (EqI(c, "Shake")) return CutCommand_ProcessShake(Command, cue, bFastFlag);
            else if (EqI(c, "Flash")) return CutCommand_ProcessFlash(Command, cue, bFastFlag);
            else if (EqI(c, "FadeOut")) return CutCommand_ProcessFade(true, Command, cue, bFastFlag);
            else if (EqI(c, "FadeIn")) return CutCommand_ProcessFade(false, Command, cue, bFastFlag);
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        TimedCue SpawnTimedCue(float t, string cue)
        {
            var tc = Spawn<TimedCue>();
            if (tc != null) { tc.CutNotifyActor = this; tc.SetupTimer(t, cue); }
            return tc;
        }

        public virtual bool CutCommand_ProcessFOV(string Command, string cue = "", bool bFastFlag = false)
        {
            float fAngle = 90f, fTime = 0f;
            bool bEaseTo = false;
            for (int i = 2; i < 8; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (EqI(s, "EaseTo")) bEaseTo = true;
                else if (EqI(Left(s, 6), "Angle=")) fAngle = ToFloat(Mid(s, 6));
                else if (EqI(Left(s, 5), "Time=")) fTime = ToFloat(Mid(s, 5));
                if (s == "") break;
            }
            if (bFastFlag) fTime = 0f;
            Spawn<FOVController>()?.Init(fAngle, fTime, bEaseTo);
            SpawnTimedCue(fTime, cue);
            return true;
        }

        static void ParseColour(string Command, bool allowColour, ref float A, ref float R, ref float G, ref float B, ref float fTime, ref bool bUseDefault)
        {
            for (int i = 2; i < 8; i++)
            {
                string s = ParseDelimitedString0(Command, i);
                if (EqI(Left(s, 2), "A=") && allowColour) { A = ToFloat(Mid(s, 2)); bUseDefault = false; }
                else if (EqI(Left(s, 2), "R=") && allowColour) { R = ToFloat(Mid(s, 2)); bUseDefault = false; }
                else if (EqI(Left(s, 2), "G=") && allowColour) { G = ToFloat(Mid(s, 2)); bUseDefault = false; }
                else if (EqI(Left(s, 2), "B=") && allowColour) { B = ToFloat(Mid(s, 2)); bUseDefault = false; }
                else if (EqI(Left(s, 5), "Time=")) fTime = ToFloat(Mid(s, 5));
                else if (s == "") break;
            }
        }

        static string ParseDelimitedString0(string text, int count)
        {
            // Engine.Actor.ParseDelimitedString(text, " ", count) without an actor (same rule).
            text ??= "";
            var sb = new System.Text.StringBuilder();
            int found = 1;
            foreach (char ch in text)
            {
                if (ch == ' ') { if (found == count) return sb.ToString(); found++; }
                else if (found >= count) sb.Append(ch);
            }
            return sb.ToString();
        }

        static float Clamp01(float f) => Math.Max(0f, Math.Min(1f, f));

        /// <summary>hgame.BaseCam.CutCommand_ProcessFlash: a white (or A/R/G/B) flash over Time (0.25).</summary>
        public virtual bool CutCommand_ProcessFlash(string Command, string cue = "", bool bFastFlag = false)
        {
            float A = 255f, R = 0f, G = 0f, B = 0f, fTime = 0.25f;
            bool bUseDefault = true;
            ParseColour(Command, true, ref A, ref R, ref G, ref B, ref fTime, ref bUseDefault);
            A = Clamp01(A / 255f); R = Clamp01(R / 255f); G = Clamp01(G / 255f); B = Clamp01(B / 255f);
            var fc = Spawn<FadeViewController>();
            if (bUseDefault) { R = 1f; G = 1f; B = 1f; }
            if (bFastFlag)
            {
                fc?.Init(A, R, G, B, 0f, true);
                CutCue(cue);
                return true;
            }
            fc?.Init(A, R, G, B, fTime, true);
            SpawnTimedCue(fTime, cue);
            return true;
        }

        /// <summary>hgame.BaseCam.CutCommand_ProcessShake: Magnitude= (100) Time= (0.5) → player 1's ShakeView.</summary>
        public virtual bool CutCommand_ProcessShake(string Command, string cue = "", bool bFastFlag = false)
        {
            float fMagnitude = 100f, fTime = 0.5f;
            for (int i = 2; i < 8; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (EqI(Left(s, 10), "Magnitude=")) fMagnitude = ToFloat(Mid(s, 10));
                else if (EqI(Left(s, 5), "Time=")) fTime = ToFloat(Mid(s, 5));
                else if (s == "") break;
            }
            if (bFastFlag) CutCue(cue);
            else SpawnTimedCue(fTime, cue);
            PlayerHarry?.ShakeView(fTime, fMagnitude, fMagnitude);
            return true;
        }

        /// <summary>hgame.BaseCam.CutCommand_ProcessFade: FadeOut to A/R/G/B (black) or FadeIn, over Time (1).</summary>
        public virtual bool CutCommand_ProcessFade(bool bFadeOut, string Command, string cue = "", bool bFastFlag = false)
        {
            float A = bFadeOut ? 255f : 0f, R = 0f, G = 0f, B = 0f, fTime = 1.0f;
            bool unused = true;
            ParseColour(Command, bFadeOut, ref A, ref R, ref G, ref B, ref fTime, ref unused);
            A = Clamp01(A / 255f); R = Clamp01(R / 255f); G = Clamp01(G / 255f); B = Clamp01(B / 255f);
            var fc = Spawn<FadeViewController>();
            if (bFastFlag)
            {
                fc?.Init(A, R, G, B, 0f, false);
                CutCue(cue);
                return true;
            }
            fc?.Init(A, R, G, B, fTime, false);
            SpawnTimedCue(fTime, cue);
            return true;
        }

        /// <summary>hgame.BaseCam.CutCommand_ProcessLocked: lock behind the target with distance/yaw/pitch/roll/steps/tightness.</summary>
        public virtual bool CutCommand_ProcessLocked(string Command, string cue = "", bool bFastFlag = false)
        {
            if (CamTarget != null) CurrentSet.fLookAtDistance = VSize(CamTarget.Location - Location);
            rDestRotation = Rotation; rCurrRotation = Rotation;
            vDestPosition = Location; vCurrPosition = Location;
            for (int i = 2; i < 15; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (EqI(Left(s, 9), "distance=")) SetDistance(ToFloat(Mid(s, 9)));
                else if (EqI(Left(s, 4), "yaw=")) SetYaw(ConvertDegToRot(ToFloat(Mid(s, 4))));
                else if (EqI(Left(s, 6), "pitch=")) SetPitch(ConvertDegToRot(ToFloat(Mid(s, 6))));
                else if (EqI(Left(s, 5), "roll=")) SetRoll(ConvertDegToRot(ToFloat(Mid(s, 5))));
                else if (EqI(Left(s, 8), "yawStep=")) { rRotationStep.Yaw = I(ConvertDegToRot(ToFloat(Mid(s, 8)))); bSyncRotationWithTarget = false; }
                else if (EqI(Left(s, 10), "pitchStep=")) { rRotationStep.Pitch = I(ConvertDegToRot(ToFloat(Mid(s, 10)))); bSyncRotationWithTarget = false; }
                else if (EqI(Left(s, 9), "rollStep=")) { rRotationStep.Roll = I(ConvertDegToRot(ToFloat(Mid(s, 9)))); bSyncRotationWithTarget = false; }
                else if (EqI(Left(s, 13), "rotTightness=")) SetRotTightness(ToFloat(Mid(s, 13)));
                else if (EqI(Left(s, 14), "moveTightness=")) SetMoveTightness(ToFloat(Mid(s, 14)));
                else if (s == "") break;
            }
            sCutNotifyCue = cue;
            DoCutCueNotify();
            return true;
        }

        /// <summary>
        /// hgame.BaseCam.CutCommand_ProcessTarget: "Target FlyTo/Teleport ..." detaches the target and passes the command to it
        /// (it flies like an HPawn); "Target attachedto=X x= y= z= relative|fixed" sets the attachment. (The original writes
        /// each of x/y/z also through SetZOffset; kept.)
        /// </summary>
        public virtual bool CutCommand_ProcessTarget(string Command, string cue = "", bool bFastFlag = false)
        {
            if (CamTarget == null) return false;
            bool bPassToTarget = true;
            string s2 = ParseDelimitedString(Command, " ", 2, false);
            if (EqI(s2, "flyto") || EqI(s2, "teleport")) CamTarget.aAttachedTo = null;
            else
            {
                for (int i = 2; i < 20; i++)
                {
                    string s = ParseDelimitedString(Command, " ", i, false);
                    if (EqI(Left(s, 11), "attachedto="))
                    {
                        bPassToTarget = false;
                        if (!CamTarget.SetAttachedToByCutName(Mid(s, 11))) return false;
                    }
                    else if (EqI(Left(s, 2), "x=")) { CamTarget.vOffset.X = ToFloat(Mid(s, 2)); SetZOffset(CamTarget.vOffset.X); bPassToTarget = false; }
                    else if (EqI(Left(s, 2), "y=")) { CamTarget.vOffset.Y = ToFloat(Mid(s, 2)); SetZOffset(CamTarget.vOffset.Y); bPassToTarget = false; }
                    else if (EqI(Left(s, 2), "z=")) { CamTarget.vOffset.Z = ToFloat(Mid(s, 2)); SetZOffset(CamTarget.vOffset.Z); bPassToTarget = false; }
                    else if (EqI(s, "relative")) { CamTarget.bRelative = true; bPassToTarget = false; }
                    else if (EqI(s, "fixed")) { CamTarget.bRelative = false; bPassToTarget = false; }
                    else if (s == "") break;
                }
            }
            if (bPassToTarget)
            {
                CamTarget.CutNotifyActor = CutNotifyActor;
                bool b = CamTarget.CutCommand(ParseDelimitedString(Command, " ", 2, true), cue, bFastFlag);
                if (!b) CutErrorString = CamTarget.CutErrorString;
                return b;
            }
            sCutNotifyCue = cue;
            DoCutCueNotify();
            return true;
        }

        public override void Global_CutBypass()
        {
            base.Global_CutBypass();
            CamTarget?.CutBypass();
        }

        public override void GlobalCutBypass()
        {
            base.GlobalCutBypass();
            CamTarget?.GlobalCutBypass();
        }

        // ---- states ----

        /// <summary>state hgame.BaseCam.StateStartup (auto): standard set on player 1, then standard mode.</summary>
        public partial class StateStartup
        {
            public override void BeginState(Actor self) { }
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                self.InitSettings(self.CamSetStandard, true, false);
                self.InitTarget(self.PlayerHarry);
                self.InitPositionAndRotation(true);
                self.SetCameraMode(ECamMode.CM_Standard);
                return Stop;
            }
        }

        /// <summary>state hgame.BaseCam.StateTransition: ease back behind Harry, then the waiting mode.</summary>
        public partial class StateTransition
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                var h = self.PlayerHarry;
                if (h == null || self.CamTarget == null) return;
                self.CamTarget.SetAttachedTo(null);
                self.CamTarget.DoFlyTo(h.Location + self.CamSetStandard.vLookAtOffset, enumMoveType.MOVE_TYPE_EASE_TO, 1.0f);
                self.InitSettings(self.CamSetStandard, false, true);
                self.InitRotation(h.Rotation);
                self.CurrentSet.fMoveTightness = 0.1f;
                self.vDestPosition = h.Location + self.CamSetStandard.vLookAtOffset + Rot(new Vector(-self.CurrentSet.fLookAtDistance, 0f, 0f), self.rDestRotation);
            }

            public override void CutBypass(Actor a)
            {
                var self = (BaseCam)a;
                self.CamTarget?.SetAttachedTo(self.PlayerHarry);
                self.CamTarget?.SetOffset(self.CamSetStandard.vLookAtOffset);
                self.DoCutCueNotify();
                self.SetCameraMode(self.CameraModeTransition);
                self.Global_CutBypass();
            }

            public override void Tick(Actor a, float dt)
            {
                var self = (BaseCam)a;
                self.CurrentSet.fMoveTightness += dt * 4.0f;
                self.UpdateRotation(dt);
                self.UpdatePosition(dt);
                if (VSize(self.vCurrPosition - self.vDestPosition) <= 0.01f) self.CutBypass();
            }
        }

        /// <summary>state hgame.BaseCam.StateStandardCam: follow player 1 with the mouse.</summary>
        public partial class StateStandardCam
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.InitSettings(self.CamSetStandard, true, false);
                self.InitTarget(self.PlayerHarry);
                self.InitPositionAndRotation(true);
            }
            public override void EndState(Actor a) => ((BaseCam)a).rSavedRotation = ((BaseCam)a).rCurrRotation;
            public override void Tick(Actor a, float dt)
            {
                var self = (BaseCam)a;
                // Not the original (modern controls, L17): the view rotation straight from the raw mouse/stick.
                if (self.PlayerHarry != null && self.PlayerHarry.ModernActive)
                {
                    self.PlayerHarry.ModernCamRotation(self, dt);
                    self.UpdateDistance(dt);
                    self.UpdatePosition(dt);
                    return;
                }
                self.ApplyMouseXToDestYaw(dt);
                self.ApplyMouseYToDestPitch(dt);
                self.UpdateDistance(dt);
                self.UpdateRotation(dt);
                self.UpdatePosition(dt);
            }
        }

        /// <summary>state hgame.BaseCam.StateFlyingCarCam: behind the car's (player's) heading.</summary>
        public partial class StateFlyingCarCam
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.InitSettings(self.CamSetFlyingCar, true, false);
                self.InitTarget(self.PlayerHarry);
                self.InitPositionAndRotation(true);
            }
            public override void Tick(Actor a, float dt)
            {
                var self = (BaseCam)a;
                var h = self.PlayerHarry;
                if (h != null) self.SetDestRotation(new Rotator(h.Rotation.Pitch & 65535, h.Rotation.Yaw & 65535, 0));
                self.UpdateRotationUsingVectors(dt);
                self.UpdatePosition(dt);
            }
        }

        /// <summary>state hgame.BaseCam.StateCutSceneCam: the target detaches at its current point; look at it, move only
        /// when locked.</summary>
        public partial class StateCutSceneCam
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.fDistanceScalar = 1.0f;
                self.rRotationStep = Rotator.Zero;
                var t = self.CamTarget;
                if (t != null)
                {
                    // CamTarget.aAttachedTo.Location: Accessed None (zero) when not attached.
                    t.SetLocation((t.aAttachedTo != null ? t.aAttachedTo.Location : Vector.Zero) + t.vOffset);
                    t.aAttachedTo = null;
                }
                self.CurrentSet = self.CamSetCutScene;
                t?.SetOffset(self.CurrentSet.vLookAtOffset);
                self.rDestRotation.Roll = 0;
                self.rCurrRotation.Roll = 0;
                self.bSyncPositionWithTarget = false;
                self.bSyncRotationWithTarget = true;
            }

            public override void Tick(Actor a, float dt)
            {
                var self = (BaseCam)a;
                self.Global_Tick(dt);
                self.UpdateRotation(dt);
                if (self.bSyncPositionWithTarget) self.UpdatePosition(dt);
            }
        }
    }

    /// <summary>Hand port of hgame.BaseCamTarget: the point the camera looks at, attached to an actor with an offset.</summary>
    public partial class BaseCamTarget
    {
        public virtual bool IsAttached() => aAttachedTo != null;
        public virtual void SetOffset(Vector V) { vOffset = V; UpdateOrientation(); }
        public virtual void SetXOffset(float X) { vOffset.X = X; UpdateOrientation(); }
        public virtual void SetYOffset(float Y) { vOffset.Y = Y; UpdateOrientation(); }
        public virtual void SetZOffset(float Z) { vOffset.Z = Z; UpdateOrientation(); }

        public virtual void SetAttachedTo(Actor A)
        {
            aAttachedTo = A;
            UpdateOrientation();
            TickParent = aAttachedTo;
        }

        public virtual bool SetAttachedToByName(Name nName)
        {
            if (nName.IsNone) return false;
            foreach (var a in AllActors<Actor>())
                if (a.ObjectName == nName || EqI(a.CutName, nName.ToString())) { Attach(a); return true; }
            return false;
        }

        public virtual bool SetAttachedToByCutName(string sCutName)
        {
            if (EqI(sCutName, "none")) { aAttachedTo = null; return true; }
            foreach (var a in AllActors<Actor>())
                if (EqI(a.CutName, sCutName) || EqI(a.ObjectName.ToString(), sCutName)) { Attach(a); return true; }
            if (Cam != null) Cam.CutErrorString = "baseCam target could not find the actor with the CutName: " + sCutName;
            return false;
        }

        void Attach(Actor a)
        {
            aAttachedTo = a;
            SetLocation(bRelative ? a.Location + Rot(vOffset, a.Rotation) : a.Location + vOffset);
            TickParent = aAttachedTo;
        }

        public virtual void SetNewRotation(Rotator Rot)
        {
            DesiredRotation = new Rotator(Rot.Pitch & 65535, Rot.Yaw & 65535, Rot.Roll & 65535);
            SetRotation(DesiredRotation);
        }

        public override void Global_Tick(float dt)
        {
            base.Global_Tick(dt);
            UpdateOrientation();
        }

        /// <summary>hgame.BaseCamTarget.UpdateOrientation: follow the attached actor (its pivot offset, + offset).</summary>
        public virtual void UpdateOrientation()
        {
            if (aAttachedTo == null) return;
            var delta = new Vector(0f, 0f, aAttachedTo.SavedPrePivotZ);
            SetNewRotation(aAttachedTo.Rotation);
            SetLocation(bRelative ? aAttachedTo.Location + delta + Rot(vOffset, Rotation) : aAttachedTo.Location + delta + vOffset);
        }
    }

    /// <summary>Hand port of hgame.FadeViewController: fades player 1's ConstantGlowFog (or flashes FlashFog) over a time.</summary>
    public partial class FadeViewController
    {
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
            DestroyAllFadeViewControllers();
            if (PlayerHarry != null) FadeStart = PlayerHarry.ConstantGlowFog;
        }

        public virtual void Init(float A, float R, float G, float B, float fTime, bool bFlash = false)
        {
            FadeEnd.W = Math.Max(0f, Math.Min(1f, A));
            FadeEnd.X = Math.Max(0f, Math.Min(1f, R));
            FadeEnd.Y = Math.Max(0f, Math.Min(1f, G));
            FadeEnd.Z = Math.Max(0f, Math.Min(1f, B));
            fadetime = fTime;
            bFadeFlash = bFlash;
            if (PlayerHarry == null) return;
            if (bFadeFlash)
            {
                fadetime = fadetime / 2f;
                FadeStart = PlayerHarry.FlashFog;
                GotoState("stateFlash");
            }
            else
            {
                FadeEnd.W = -FadeEnd.W;
                FadeStart = PlayerHarry.ConstantGlowFog;
            }
        }

        public virtual void DestroyAllFadeViewControllers()
        {
            foreach (var a in AllActors<FadeViewController>()) if (a != this) a.Finish();
        }

        public virtual void Global_Finish() { }

        public override void Global_CutBypass()
        {
            Finish();
            base.Global_CutBypass();
        }

        public partial class stateFade
        {
            public override void Tick(Actor a, float dt)
            {
                var self = (FadeViewController)a;
                var h = self.PlayerHarry;
                self.CurTime += dt;
                if (h != null && self.CurTime < self.fadetime)
                {
                    float f = dt / self.fadetime;
                    h.ConstantGlowFog.X += (self.FadeEnd.X - self.FadeStart.X) * f;
                    h.ConstantGlowFog.Y += (self.FadeEnd.Y - self.FadeStart.Y) * f;
                    h.ConstantGlowFog.Z += (self.FadeEnd.Z - self.FadeStart.Z) * f;
                    h.ConstantGlowFog.W += (self.FadeEnd.W - self.FadeStart.W) * f;
                }
                else self.Finish();
            }

            public override void Finish(FadeViewController self)
            {
                if (self.PlayerHarry != null) self.PlayerHarry.ConstantGlowFog = self.FadeEnd;
                self.Destroy();
            }
        }

        public partial class stateFlash
        {
            public override void Tick(Actor a, float dt)
            {
                var self = (FadeViewController)a;
                var h = self.PlayerHarry;
                if (h == null) { self.Destroy(); return; }
                self.CurTime += dt;
                if (self.CurTime < self.fadetime)
                {
                    float f = dt / self.fadetime;
                    h.FlashFog.X += (self.FadeEnd.X - self.FadeStart.X) * f;
                    h.FlashFog.Y += (self.FadeEnd.Y - self.FadeStart.Y) * f;
                    h.FlashFog.Z += (self.FadeEnd.Z - self.FadeStart.Z) * f;
                    h.FlashFog.W += (self.FadeEnd.W - self.FadeStart.W) * f;
                }
                else
                {
                    h.FlashFog = self.FadeEnd;
                    if (!self.bFadeFlash) { self.Destroy(); return; }
                    self.bFadeFlash = false;
                    self.FadeEnd = self.FadeStart;
                    self.FadeStart = h.FlashFog;
                    self.fadetime *= 2f;
                }
            }

            public override void Finish(FadeViewController self)
            {
                if (self.PlayerHarry != null) self.PlayerHarry.FlashFog = self.bFadeFlash ? self.FadeStart : self.FadeEnd;
                self.Destroy();
            }
        }
    }

    /// <summary>Hand port of hgame.FOVController: player 1's field of view over a time.</summary>
    public partial class FOVController
    {
        public virtual float EaseTo(float t)
        {
            if (t <= 0f) return 0f;
            if (t < 1f - 0.29289323f) return 1.171573f * t;
            if (t < 1.0f) return 1.0f - 2.0f * (1.0f - t) * (1.0f - t);
            return 1.0f;
        }

        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
            DestroyAllFOVControllers();
            if (PlayerHarry != null) FOVStart = PlayerHarry.FovAngle;
        }

        public virtual void Init(float SetFOVEnd, float SetTime, bool bInEaseTo = false)
        {
            FOVTime = SetTime;
            FOVEnd = SetFOVEnd;
            if (PlayerHarry != null) FOVStart = PlayerHarry.FovAngle;
            bEaseTo = bInEaseTo;
        }

        public virtual void DestroyAllFOVControllers()
        {
            foreach (var a in AllActors<FOVController>()) if (a != this) a.Finish();
        }

        public override void Global_CutBypass()
        {
            Finish();
            base.Global_CutBypass();
        }

        public virtual void Finish()
        {
            if (PlayerHarry != null) { PlayerHarry.DesiredFOV = FOVEnd; PlayerHarry.FovAngle = FOVEnd; }
            Destroy();
        }

        public partial class stateUpdateFOV
        {
            public override void Tick(Actor a, float dt)
            {
                var self = (FOVController)a;
                var h = self.PlayerHarry;
                self.CurTime += dt;
                if (h != null && self.CurTime <= self.FOVTime)
                {
                    if (self.bEaseTo) h.DesiredFOV = self.FOVStart + (self.FOVEnd - self.FOVStart) * self.EaseTo(Math.Min(self.CurTime / self.FOVTime, 1.0f));
                    else h.DesiredFOV += (self.FOVEnd - self.FOVStart) * Math.Min(dt / self.FOVTime, 1.0f);
                    h.FovAngle = h.DesiredFOV;
                }
                else self.Finish();
            }
        }
    }

    /// <summary>Hand port of hgame.FadeViewTrigger: a triggered screen fade/flash.</summary>
    public partial class FadeViewTrigger
    {
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
            bTriggered = false;
            Disable("Tick");
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bTriggerOnceOnly && bTriggered) return;
            bTriggered = true;
            FadeController = Spawn<FadeViewController>();
            A = Math.Max(0f, Math.Min(1f, A / 255f));
            R = Math.Max(0f, Math.Min(1f, R / 255f));
            G = Math.Max(0f, Math.Min(1f, G / 255f));
            B = Math.Max(0f, Math.Min(1f, B / 255f));
            FadeController?.Init(A, R, G, B, fadetime, bFlash);
        }
    }
}
