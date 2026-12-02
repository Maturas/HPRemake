using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.BaseCam (work/hp1/src/HPBase/BaseCam.uc), the follow camera used while Harry walks in
    /// Lev_Tut1: StartState (initialisation, PostBeginPlayIP/SetCamera) and Standardstate (GeneralStationaryModeCamera
    /// with bMoveQuick, look-at from Harry's CamTarget offset). Other camera states (cut scenes, boss, quidditch,
    /// troll chase, patrol...) are generated stubs. HUD debug writes (BaseHUD(p.MyHUD).Debug*) are omitted: no
    /// simulation effect (MyHUD is None in the simulation; in the original they only feed the debug overlay).
    /// </summary>
    public partial class BaseCam
    {
        public const string KeepOnlinePitchOption = "hp1.coop.keepCameraPitch";

        /// <summary>HPBase.BaseCam.PostBeginPlayIP: camera parameters, history buffers, find the player, SetCamera().</summary>
        public virtual void PostBeginPlayIP()
        {
            base.Global_PostBeginPlay();
            CameraDistance = 80f;
            CameraHeight = 120f;
            CameraSpeed = 2f;
            NormalCameraSpeed = CameraSpeed;
            cameraRotSpeed = 10f;
            NormalCameraRotSpeed = RotationRate;
            RealCameraDistance = CameraDistance;
            CanSeeCountdown = 4f;
            SetCutCameraProx(NORMAL_PROXIMITY);
            StackPointer = 0;
            for (int count = 0; count < 16; count++) previousLocations[count] = Vector.Zero;
            currentLocation = 0;
            bUseStrafing = true;
            bUseBattleCam = false;
            HarrysPreviousPosition = Vector.Zero;
            trackingDistance = Int(CameraDistance / 20f);
            SetPhysics(EPhysics.PHYS_Rotating);
            for (int i = 0; i < 5; i++) { CamAimOffset[i] = Vector.Zero; BattleCamAimOffset[i] = Vector.Zero; }
            CamIndex = 4;
            bWasAiming = false;
            CamCountdown = 0f;
            CameraAimOffsetState = Vector.Zero;
            OldBossDirection = Vector.Zero;
            OldGoalPoint = Vector.Zero;
            TargetRoll = 0;
            YawMod = 0;
            P = null;
            foreach (var h in AllActors<baseHarry>()) { P = h; break; }
            bUseTargetingCamera = true;
            bShake = false;
            if (P != null) P.BossTarget = null;
            SetCamera();
        }

        /// <summary>HPBase.BaseCam.SetCamera: enter the state of CameraType (only the standard follow camera is ported).</summary>
        public virtual void SetCamera()
        {
            if (P != null) P.BossTarget = null;
            switch (CameraType)
            {
                case ECameraType.CAM_Standard: GotoState("StandardState"); break;
                case ECameraType.CAM_Quiditch: GotoState("QuidditchState"); break;
                case ECameraType.CAM_Far: GotoState("FarState"); break;
                case ECameraType.CAM_Boss:
                    CheckForBoss();
                    if (P != null && P.BossTarget != null) GotoState("BossState");
                    else GotoState("StandardState");
                    break;
                case ECameraType.CAM_High: GotoState("HighState"); break;
                case ECameraType.CAM_Reverse: GotoState("ReverseState"); break;
                case ECameraType.CAM_Cut: GotoState("CutState"); break;
                case ECameraType.CAM_TrollChase: GotoState("TrollChaseState"); break;
                case ECameraType.CAM_Patrol: GotoState("PatrolState"); break;
                case ECameraType.CAM_TopDown: GotoState("TopDownState"); break;
                case ECameraType.CAM_Test: GotoState("TestState"); break;
                case ECameraType.CAM_Test2: GotoState("Test2State"); break;
                case ECameraType.CAM_Test3: GotoState("Test3State"); break;
                case ECameraType.CAM_LockAroundHarry: GotoState("LockAroundHarry"); break;
            }
        }

        /// <summary>HPBase.BaseCam.SetCutCameraProx.</summary>
        public virtual void SetCutCameraProx(float value) { CutCameraProx = value; }

        /// <summary>HPBase.BaseCam.SmoothPitch (int campitch, float steps truncate).</summary>
        public virtual void SmoothPitch(float deltatime)
        {
            if (campitch != 0)
            {
                if (campitch > 0)
                {
                    campitch = Int(campitch - 10f * deltatime);
                    if (campitch < 0) campitch = 0;
                }
                if (campitch < 0)
                {
                    campitch = Int(campitch - 10f * deltatime);
                    if (campitch > 0) campitch = 0;
                }
            }
        }

        /// <summary>HPBase.BaseCam.SetCollisionState: bCollide is forced false, so the camera never collides.</summary>
        public virtual void SetCollisionState()
        {
            bCollide = false;
            if (bCollide)
            {
                SetCollision(true, true, true);
                bCollideWorld = true;
            }
            else
            {
                SetCollision(false, false, false);
                bCollideWorld = false;
            }
        }

        /// <summary>
        /// HPBase.BaseCam.CheckCollisionState: if (!CanSee(p)) bCollide = false; RealCameraDistance = CameraDistance.
        /// The CanSee result only clears bCollide, which SetCollisionState clears anyway, so the line-of-sight test
        /// (APawn::LineOfSightTo) is not evaluated here.
        /// </summary>
        public virtual void CheckCollisionState(float deltatime)
        {
            bCollide = false;
            RealCameraDistance = CameraDistance;
        }

        /// <summary>HPBase.BaseCam.StoreMove: ring buffer of the player's positions (every 5 units).</summary>
        public virtual void StoreMove()
        {
            int camTotal = Int(VSize(previousLocations[currentLocation] - P.Location));
            if (System.Math.Abs(camTotal) > 5.0f)
            {
                prevPlayerRotation = P.ViewRotation;
                currentLocation = (currentLocation + 1) & 15;
                previousLocations[currentLocation] = P.Location;
                if (cameraLock)
                {
                    if (currentLocation == 0) cameraLock = false;
                }
            }
        }

        /// <summary>HPBase.BaseCam.CheckForCameraCollision: something between the camera point and Harry's height?</summary>
        public virtual bool CheckForCameraCollision(Vector TraceStart)
        {
            Rotator MoveRot = P.Rotation;
            MoveRot.Pitch = 512;
            MoveRot.Roll = 0;
            TraceStart.Z += 5f;
            Vector TraceEnd = ToVector(MoveRot);
            Vector VectorToHarry = P.Location - TraceStart;
            VectorToHarry.Z = 0f;
            int DistanceToHarry = Int(VSize(VectorToHarry));
            TraceEnd = TraceEnd * DistanceToHarry;
            TraceEnd = TraceEnd + TraceStart;
            var PossibleVictim = Trace(out _, out _, TraceEnd, TraceStart, bCollideActors);
            if (PossibleVictim == null || PossibleVictim.IsA("BaseHarry") || PossibleVictim.IsA("BaseChar")) return false;
            // Check whether the problem still exists lower down; if not, let the other collision routines handle it.
            TraceStart.Z = P.Location.Z + P.TargetEyeHeight;
            Vector OldTraceStart = TraceStart;
            TraceStart = CheckPosition(TraceStart);
            return OldTraceStart == TraceStart;
        }

        /// <summary>
        /// HPBase.BaseCam.CheckPosition: trace from Harry (at the point's height) to the point; the first blocking actor
        /// or the level pulls the point 10 units in front of the hit. foreach TraceActors = ULevel::MultiLineCheck over
        /// the level and all colliding actors, nearest first (AActor::execTraceActors, Engine.dll!0x10dc30).
        /// </summary>
        public virtual Vector CheckPosition(Vector StartPoint)
        {
            Vector TraceEnd = P.Location;
            TraceEnd.Z = StartPoint.Z;
            Actor PossibleVictim = null;
            Vector HitLocation = Vector.Zero;
            foreach (var h in XLevel.MultiLineCheck(StartPoint, TraceEnd, Vector.Zero, true, Level))
            {
                var HitActor = h.Actor;
                if (HitActor == null) continue;
                if ((HitActor.bBlockActors || HitActor is LevelInfo) && !(HitActor is BaseCam))
                {
                    PossibleVictim = HitActor;
                    HitLocation = h.Location;
                    break;
                }
            }
            if (PossibleVictim != null)
            {
                Vector lvect = HitLocation - StartPoint;
                lvect = Normal(lvect) * 10f + HitLocation;
                return lvect;
            }
            return StartPoint;
        }

        /// <summary>
        /// HPBase.BaseCam.GeneralStationaryModeCamera: goal point behind Harry away from his CamTarget, raised while he
        /// moves, kept out of walls by CheckForCameraCollision/CheckPosition; bMoveQuick moves at most 300 uu/s.
        /// The aiming (playeraiming) and ReverseState branches are ported as written but not exercised by the traces.
        /// </summary>
        public virtual void GeneralStationaryModeCamera(float deltatime, bool bMoveQuick)
        {
            Vector PositionDif = HarrysPreviousPosition - P.Location;
            if (PositionDif.X != 0f || PositionDif.Y != 0f || PositionDif.Z != 0f)
            {
                P.bStationary = false;
                HarrysPreviousPosition = P.Location;
            }
            else P.bStationary = true;

            if (cameraLock != true) currentLocation = 0;
            cameraLock = true;

            // O4: online co-op keeps each player's chosen pitch while moving or idle.
            bool keepPitch = XLevel.HasOption(KeepOnlinePitchOption);
            if (P.bStationary || keepPitch)
            {
                if (P.SmoothMouseY > 64f)
                {
                    campitch = Int(campitch + P.SmoothMouseY / 32f);
                    if (campitch > 12000) campitch = 12000;
                }
                if (P.SmoothMouseY < -64f)
                {
                    campitch = Int(campitch + P.SmoothMouseY / 32f);
                    if (campitch < -12000) campitch = -12000;
                }
            }
            else campitch = 0;
            if (!keepPitch && (P.SmoothMouseY == 0f || !P.bStationary)) SmoothPitch(deltatime);
            LocRot.Pitch = campitch;

            Vector TargetPoint = P.Location;
            TargetPoint.Z = P.TargetEyeHeight + TargetPoint.Z + CameraHeight;
            Vector CamDistance, goalPoint;
            if (bMoveQuick)
            {
                TargetPoint = Normal(TargetPoint - LocationOf(P.StandardTarget));
                TargetPoint = TargetPoint * RealCameraDistance;
                CamDistance = Rot(CameraOffset, LocRot);
                goalPoint = TargetPoint + P.Location + CamDistance;
            }
            else
            {
                TargetPoint = Normal(TargetPoint - LocationOf(P.StandardTarget));
                TargetPoint = TargetPoint * RealCameraDistance;
                if (P.bMovingBackwards) TargetPoint *= 1.5f;
                CamDistance = Rot(CameraOffset, LocRot);
                goalPoint = TargetPoint + P.Location + CamDistance;
            }

            Vector SavedGoalPoint = goalPoint;
            bool bFoundGoodCamera = false;
            bool aiming = P.IsInState("playeraiming");
            for (int TestCamera = 0; TestCamera < 6 && !bFoundGoodCamera; TestCamera++)
            {
                if (aiming && bUseTargetingCamera)
                {
                    if (P.BossTarget != null || bUseBattleCam) CamDistance = Rot(BattleCamAimOffset[CamIndex], LocRot);
                    else CamDistance = Rot(CamAimOffset[CamIndex] + CameraAimOffsetState, LocRot);
                    goalPoint = goalPoint + CamDistance;
                }
                if (goalPoint.Z < P.Location.Z) goalPoint.Z = P.Location.Z;
                if (!P.bStationary)
                {
                    if (goalPoint.Z < P.Location.Z + CameraHeight + P.TargetEyeHeight)
                        goalPoint.Z = P.Location.Z + CameraHeight + P.TargetEyeHeight;
                }
                if (IsInState("ReverseState"))
                {
                    // ReverseState only (CheckForCameraCollisionSides): not ported.
                    Unported.Call("HPBase.BaseCam.GeneralStationaryModeCamera(ReverseState)");
                }
                else
                {
                    if (CheckForCameraCollision(goalPoint))
                    {
                        // Camera lowered to Harry's eye level instead of going through the wall.
                        goalPoint.Z = P.Location.Z + P.TargetEyeHeight;
                    }
                }
                goalPoint = CheckPosition(goalPoint);
                if (aiming)
                {
                    // CanSeeTarget/NextTargetCam (aiming camera): not ported.
                    Unported.Call("HPBase.BaseCam.GeneralStationaryModeCamera(playeraiming)");
                    CanSeeCountdown = 1.5f;
                    bFoundGoodCamera = true;
                }
                else
                {
                    CanSeeCountdown = 1.5f;
                    bFoundGoodCamera = true;
                }
            }
            TrackingPoint = goalPoint - Location;

            if (bShake)
            {
                fShakeDuration -= deltatime;
                if (fShakeDuration < 0f) bShake = false;
                else
                {
                    float fHeight = (float)System.Math.Sin(20f * fShakeDuration) * fShakeMagnitude * fShakeDuration / fStartShakeDuration;
                    TrackingPoint.Z += fHeight;
                }
            }

            if (aiming)
            {
                if (VSize(TrackingPoint) > 50f)
                {
                    TrackingPoint = (VSize(TrackingPoint) - 50f) * Normal(TrackingPoint);
                    if (bMoveQuick)
                    {
                        if (VSize(TrackingPoint) > 300f * deltatime) TrackingPoint = Normal(TrackingPoint) * 300f * deltatime;
                        SetLocation(TrackingPoint + Location);
                    }
                    else
                    {
                        throttleTrack(deltatime);
                        MoveSmooth(TrackingPoint);
                    }
                }
            }
            else
            {
                if (bMoveQuick || bShake)
                {
                    if (VSize(TrackingPoint) > 300f * deltatime) TrackingPoint = Normal(TrackingPoint) * (300f * deltatime);
                    SetLocation(TrackingPoint + Location);
                }
                else
                {
                    throttleTrack(deltatime);
                    MoveSmooth(TrackingPoint);
                }
            }
        }

        /// <summary>HPBase.BaseCam.throttleTrack: scale the tracking step by CameraSpeed·dt (×3 backwards/boss/reverse), max 1.</summary>
        public virtual void throttleTrack(float deltatime)
        {
            float camTotal = CameraSpeed * deltatime;
            if (P.bMovingBackwards || P.BossTarget != null || CameraType == ECameraType.CAM_Reverse) camTotal = camTotal * 3f;
            if (camTotal > 1f) camTotal = 1f;
            TrackingPoint *= camTotal;
        }

        /// <summary>auto state HPBase.BaseCam.StartState: initialise and hand control to Harry.</summary>
        public partial class StartState
        {
            /// <summary>HPBase.BaseCam.StartState.BeginState.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.PostBeginPlayIP();
                // Not the original (co-op, owner 2026-11-12): a camera spawned for a co-op Harry (owner = that pawn, the
                // host's per-player camera) follows its owner and never sends player 1's Harry to playerwalking — that
                // pulled him out of a running cut scene (CutIdleing/CutMovingTo), so the scene never ended and the
                // late joiner stayed hidden. A co-op Harry hidden by a cut scene or spectating keeps its state.
                if (self.Owner is baseHarry coopOwner && coopOwner.PlayerIndex >= 1)
                {
                    self.P = coopOwner;
                    if (!coopOwner.bCoopCutHidden && !coopOwner.bSoloSpectator) coopOwner.GotoState("playerwalking");
                    return;
                }
                if (self.P != null) self.P.GotoState("playerwalking");
            }
        }

        /// <summary>state HPBase.BaseCam.Standardstate: the follow camera of normal walking.</summary>
        public partial class Standardstate
        {
            /// <summary>HPBase.BaseCam.Standardstate.Tick: position, then look at Harry + CamTarget offset (unless aiming).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause)
                {
                    // SaveState(); GotoState('FreeCamState'): pause free-cam, not ported.
                    Unported.Call("HPBase.BaseCam.Standardstate.Tick(bInSpecialPause)");
                }
                else self.PositionCamera(DeltaTime);

                var p = self.P;
                Vector tpoint = p.StandardTarget != null ? p.StandardTarget.TargetOffset : Vector.Zero; // Accessed None (no CamTarget, e.g. an unported Harry subclass's PostBeginPlay): zero
                tpoint = Rot(tpoint, p.Rotation);
                tpoint += p.Location;
                if (!p.IsInState("playeraiming"))
                {
                    self.SetRotation(ToRotator(tpoint - self.Location));
                    self.DesiredRotation = ToRotator(tpoint - self.Location);
                    self.ViewRotation = ToRotator(tpoint - self.Location);
                }
            }

            /// <summary>HPBase.BaseCam.Standardstate.PositionCamera.</summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                self.bCollide = true;
                if (self.P.IsInState("playeraiming"))
                {
                    self.cameraLock = true;
                    if (!self.bWasAiming)
                    {
                        self.bWasAiming = true;
                        self.NextTargetCam();
                    }
                }
                else self.bWasAiming = false;
                self.GeneralStationaryModeCamera(DeltaTime, true);
                self.StoreMove();
                self.CheckCollisionState(DeltaTime);
                // @PAB (original): collision disabled for the camera.
                self.SetCollisionState();
                self.bTurnToward = true;
            }

            /// <summary>HPBase.BaseCam.Standardstate.EndState: empty.</summary>
            public override void EndState(Actor a) { }

            /// <summary>HPBase.BaseCam.Standardstate.BeginState: standard distances; CamTarget offset (75,0,50).</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CameraType = ECameraType.CAM_Standard;
                if (self.P != null && self.P.StandardTarget != null) self.P.StandardTarget.TargetOffset = new Vector(75f, 0f, 50f);
                self.CameraHeight = 80f;
                self.CameraDistance = 150f;
                self.CameraAimOffsetState = Vector.Zero;
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.BaseCam.Standardstate state code: Begin/Loop: Sleep(0.0005); while aiming TurnToward the target; loop.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.Sleep(0.0005f);
                        return 2;
                    case 2:
                        if (self.bTurnToward && self.P != null && self.P.IsInState("playeraiming"))
                            Unported.Call("HPBase.BaseCam.Standardstate(TurnToward)");
                        goto case 1;
                }
                return Stop;
            }
        }
    }
}
