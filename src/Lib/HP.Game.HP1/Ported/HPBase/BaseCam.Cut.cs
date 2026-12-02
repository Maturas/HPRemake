using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of the HPBase.BaseCam cut-scene interface (work/hp1/src/HPBase/BaseCam.uc): the camera state stack
    /// (SaveState/RestoreState/RestoreStateWithoutPop), EnterCutState/ExitCutState, state CutState (the script places
    /// the camera with PositionActor/DirectionActor and moves it with CutMoveTo at CameraSpeed until CutCameraProx),
    /// SetCameraSpeed/SetCameraRotSpeed.
    /// </summary>
    public partial class BaseCam
    {
        /// <summary>HPBase.BaseCam.SetCameraSpeed: CameraSpeed = NormalCameraSpeed × Speed.</summary>
        public virtual void SetCameraSpeed(float Speed) { CameraSpeed = NormalCameraSpeed * Speed; }

        /// <summary>
        /// HPBase.BaseCam.SetCameraRotSpeed: RotationRate = NormalCameraRotSpeed × Speed (rotator * float, native 287:
        /// each component multiplied on the x87 and truncated to int).
        /// </summary>
        public virtual void SetCameraRotSpeed(float Speed) { RotationRate = MulRot(NormalCameraRotSpeed, Speed); }

        static Rotator MulRot(Rotator r, float s) =>
            new Rotator(UMath.Ftol((float)((double)r.Pitch * s)), UMath.Ftol((float)((double)r.Yaw * s)), UMath.Ftol((float)((double)r.Roll * s)));

        /// <summary>HPBase.BaseCam.setCutCamera: empty.</summary>
        public virtual void setCutCamera(Actor cLocation, Actor Clookat) { }

        /// <summary>HPBase.BaseCam.exitCutCamera: normal proximity, back to the pre-cut place, Harry walks, StartState.</summary>
        public virtual void exitCutCamera()
        {
            SetCutCameraProx(NORMAL_PROXIMITY);
            SetLocation(preCutLocation);
            SetRotation(preCutRotation);
            P.GotoState("playerwalking");
            GotoState("StartState");
        }

        /// <summary>HPBase.BaseCam.EnterCutState: push the camera state, optional position/direction actors, CutState.</summary>
        public virtual void EnterCutState(Actor inP = null, Actor inD = null)
        {
            P.ClientMessage("baseCam: Entered cut state");
            SaveState();
            if (inP != null) PositionActor = inP;
            if (inD != null) DirectionActor = inD;
            GotoState("CutState");
        }

        /// <summary>HPBase.BaseCam.ExitCutState: normal proximity, pop the camera state.</summary>
        public virtual void ExitCutState(bool bRestorePostion = false)
        {
            P.ClientMessage("baseCam: Exit cut state");
            SetCutCameraProx(NORMAL_PROXIMITY);
            RestoreState(bRestorePostion);
        }

        /// <summary>
        /// HPBase.BaseCam.SaveState: push type, speeds, offset, actors, boss target, position relative to Harry and
        /// rotations onto the 10-deep stack (no bounds check in the original: an 11th push writes past the arrays, which
        /// UnrealScript ignores with a log).
        /// </summary>
        public virtual void SaveState()
        {
            int i = StackPointer;
            if (i >= 0 && i < 10)
            {
                SavedCameraType[i] = CameraType;
                SavedCameraSpeed[i] = CameraSpeed;
                SavedCameraRotSpeed[i] = cameraRotSpeed;
                SavedCameraOffset[i] = CameraOffset;
                SavedDirectionActor[i] = DirectionActor;
                SavedPositionActor[i] = PositionActor;
                SavedBossTarget[i] = P.BossTarget;
                SavedPosition[i] = Location - P.Location;
                SavedRotation[i] = Rotation;
                SavedDesiredRotation[i] = DesiredRotation;
                SavedRotationRate[i] = RotationRate;
                SavedHarryRotation[i] = P.Rotation;
            }
            StackPointer++;
        }

        /// <summary>HPBase.BaseCam.RestoreState: RestoreStateWithoutPop, then pop.</summary>
        public virtual void RestoreState(bool bRestorePostion = false)
        {
            RestoreStateWithoutPop(bRestorePostion);
            StackPointer--;
        }

        /// <summary>
        /// HPBase.BaseCam.RestoreStateWithoutPop: the top of the stack back into the camera (position only with
        /// bRestorePostion, turned by Harry's rotation change), then SetCamera() (the state for CameraType).
        /// </summary>
        public virtual void RestoreStateWithoutPop(bool bRestorePostion = false)
        {
            int i = StackPointer - 1;
            if (i < 0 || i >= 10) { SetCamera(); return; } // out-of-range array read: defaults (logged by UnrealScript)
            CameraType = SavedCameraType[i];
            P.ClientMessage("baseCam restored to state:" + CameraType);
            CameraSpeed = SavedCameraSpeed[i];
            cameraRotSpeed = SavedCameraRotSpeed[i];
            CameraOffset = SavedCameraOffset[i];
            DirectionActor = SavedDirectionActor[i];
            PositionActor = SavedPositionActor[i];
            P.BossTarget = SavedBossTarget[i];
            if (bRestorePostion)
            {
                SetLocation(Rot(SavedPosition[i], SavedHarryRotation[i] - P.Rotation) + P.Location);
                SetRotation(SavedRotation[i]);
                DesiredRotation = SavedDesiredRotation[i];
            }
            RotationRate = SavedRotationRate[i];
            SetCamera();
        }

        /// <summary>
        /// HPBase.BaseCam.CutMoveTo: move toward <paramref name="Dest"/> (CutState.PositionCamera) and cue the script
        /// when within CutCameraProx. A None destination cues at once.
        /// </summary>
        public virtual void CutMoveTo(Actor Dest, baseScript script, string cue)
        {
            PositionActor = Dest;
            CutNotifyScript = script;
            CutCueString = cue;
            if (Dest == null)
            {
                CutNotifyScript.CutCue(CutCueString);
                CutCueString = "";
                CutNotifyScript = null;
            }
        }

        /// <summary>state HPBase.BaseCam.CutState: the camera driven by the cut-scene script.</summary>
        public partial class CutState
        {
            /// <summary>HPBase.BaseCam.CutState.Tick: PositionCamera.</summary>
            public override void Tick(Actor a, float DeltaTime) => ((BaseCam)a).PositionCamera(DeltaTime);

            /// <summary>
            /// HPBase.BaseCam.CutState.PositionCamera: step toward PositionActor by CameraSpeed·dt of the distance
            /// (throttleTrack, MoveSmooth); within CutCameraProx issue the pending cue; collision off.
            /// </summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                self.bCollide = false;
                if (self.PositionActor != null)
                {
                    self.TrackingPoint = self.PositionActor.Location - self.Location;
                    self.throttleTrack(DeltaTime);
                    self.MoveSmooth(self.TrackingPoint);
                    if (VSize(self.Location - self.PositionActor.Location) < self.CutCameraProx)
                    {
                        if (self.CutNotifyScript != null)
                        {
                            self.CutNotifyScript.CutCue(self.CutCueString);
                            self.CutCueString = "";
                            self.CutNotifyScript = null;
                        }
                    }
                }
                self.bCollide = false;
                self.SetCollisionState();
            }

            /// <summary>HPBase.BaseCam.CutState.EndState: empty (all commented out in the original).</summary>
            public override void EndState(Actor a) { }

            /// <summary>
            /// HPBase.BaseCam.CutState.BeginState: CAM_Cut; Harry's CamTarget offset (100,0,50); height 120, distance 80;
            /// look at DirectionActor (DesiredRotation and ViewRotation), jump to PositionActor.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CameraType = ECameraType.CAM_Cut;
                self.P.ClientMessage("Camera switch to Cut state");
                if (self.P.StandardTarget != null) self.P.StandardTarget.TargetOffset = new Vector(100f, 0f, 50f); // None: Accessed None, skipped
                self.CameraHeight = 120.0f;
                self.CameraDistance = 80.0f;
                self.CameraAimOffsetState = Vector.Zero;
                if (self.DirectionActor != null)
                {
                    self.DesiredRotation = ToRotator(self.DirectionActor.Location - self.Location);
                    self.ViewRotation = self.DesiredRotation;
                }
                if (self.PositionActor != null) self.SetLocation(self.PositionActor.Location);
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.BaseCam.CutState state code: every tick (Sleep(0.0005)) aim DesiredRotation/ViewRotation at
            /// DirectionActor unless shaking; the rotation itself follows through PHYS_Rotating at RotationRate.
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
                        if (self.DirectionActor != null && !self.bShake)
                        {
                            self.DesiredRotation = ToRotator(self.DirectionActor.Location - self.Location);
                            self.ViewRotation = self.DesiredRotation;
                        }
                        goto case 1;
                }
                return Stop;
            }
        }
    }
}
