using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// HPBase.BaseCam states of the broom levels (M4.8; work/hp1/src/HPBase/BaseCam.uc): QuidditchState (CAM_Quiditch,
    /// the placed camera type of Lev_Tut2 / Lev2_RemChase / Lev5_FlyKeys), ReverseState (after a catch), TopDownstate
    /// (falling off the broom), LockAroundHarry (catch game) and smoothRotate.
    /// </summary>
    public partial class BaseCam
    {
        /// <summary>HPBase.BaseCam.smoothRotate: Dest.Yaw moves toward goalrot.Yaw by (diff·cameraRotSpeed·dt), at most ±1024.</summary>
        public virtual void smoothRotate(Rotator goalrot, ref Rotator Dest, float DeltaTime)
        {
            int dist = goalrot.Yaw - Dest.Yaw;
            dist = Int(dist * cameraRotSpeed * DeltaTime);
            if (dist > 1024) dist = 1024;
            if (dist < -1024) dist = -1024;
            Dest.Yaw = Dest.Yaw + dist;
        }

        /// <summary>The shared state code of the follow states: Sleep(0.0005); unless shaking, TurnToward Harry's CamTarget; loop.</summary>
        static int TurnTowardTargetCode(BaseCam self, int pc)
        {
            switch (pc)
            {
                case 0:
                case 1:
                    self.Sleep(0.0005f);
                    return 2;
                case 2:
                    if (!self.bShake && self.P?.StandardTarget != null) { self.TurnToward(self.P.StandardTarget); return 1; }
                    goto case 1;
            }
            return HP.Sim.StateNode.Stop;
        }

        /// <summary>HPBase.BaseCam.QuidditchState: the broom follow camera.</summary>
        public partial class QuidditchState
        {
            /// <summary>HPBase.BaseCam.QuidditchState.Tick: PositionCamera (the special-pause free cam is not ported).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause) Unported.Call("HPBase.BaseCam.QuidditchState.Tick(bInSpecialPause)");
                else self.PositionCamera(DeltaTime);
            }

            /// <summary>
            /// HPBase.BaseCam.QuidditchState.PositionCamera: pitch from campitch, yaw smoothed toward Harry's view yaw,
            /// aiming lock, Harry's last position, GeneralStationaryModeCamera, collision state.
            /// </summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                self.bCollide = true;
                self.LocRot.Pitch = self.campitch;
                self.smoothRotate(self.P.ViewRotation, ref self.LocRot, DeltaTime);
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
                var dif = self.HarrysPreviousPosition - self.P.Location;
                if (dif.X != 0f || dif.Y != 0f || dif.Z != 0f) self.HarrysPreviousPosition = self.P.Location;
                self.GeneralStationaryModeCamera(DeltaTime, false);
                self.CheckCollisionState(DeltaTime);
                self.SetCollisionState();
            }

            /// <summary>HPBase.BaseCam.QuidditchState.BeginState: CAM_Quiditch; CamTarget offset (100,0,50); height 60, distance 150.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CameraType = ECameraType.CAM_Quiditch;
                if (self.P?.StandardTarget != null) self.P.StandardTarget.TargetOffset = new Vector(100f, 0f, 50f);
                self.CameraHeight = 60f;
                self.CameraDistance = 150f;
                self.CameraAimOffsetState = Vector.Zero;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            /// <summary>HPBase.BaseCam.QuidditchState code: turn toward the CamTarget every tick unless shaking.</summary>
            public override int Code(Actor a, int pc) => TurnTowardTargetCode((BaseCam)a, pc);
        }

        /// <summary>HPBase.BaseCam.ReverseState: the camera in front of Harry looking back (after catching the target).</summary>
        public partial class ReverseState
        {
            /// <summary>HPBase.BaseCam.ReverseState.Tick: PositionCamera.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause) Unported.Call("HPBase.BaseCam.ReverseState.Tick(bInSpecialPause)");
                else self.PositionCamera(DeltaTime);
            }

            /// <summary>HPBase.BaseCam.ReverseState.PositionCamera: as QuidditchState without the moved-test; no camera collision.</summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                self.bCollide = true;
                self.LocRot.Pitch = self.campitch;
                self.smoothRotate(self.P.ViewRotation, ref self.LocRot, DeltaTime);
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
                self.GeneralStationaryModeCamera(DeltaTime, false);
                self.CheckCollisionState(DeltaTime);
                self.bCollide = false;
                self.SetCollisionState();
            }

            /// <summary>HPBase.BaseCam.ReverseState.BeginState: CAM_Reverse; height 60, distance 300; CamTarget (−100,0,50).</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CameraType = ECameraType.CAM_Reverse;
                self.CameraHeight = 60f;
                self.CameraDistance = 300f;
                if (self.P?.StandardTarget != null) self.P.StandardTarget.TargetOffset = new Vector(-100f, 0f, 50f);
                self.CameraAimOffsetState = Vector.Zero;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            /// <summary>HPBase.BaseCam.ReverseState code: turn toward the CamTarget every tick unless shaking.</summary>
            public override int Code(Actor a, int pc) => TurnTowardTargetCode((BaseCam)a, pc);
        }

        /// <summary>HPBase.BaseCam.TopDownstate: above Harry looking down (BroomHarry falling off).</summary>
        public partial class TopDownstate
        {
            /// <summary>HPBase.BaseCam.TopDownstate.Tick: PositionCamera.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause) Unported.Call("HPBase.BaseCam.TopDownstate.Tick(bInSpecialPause)");
                else self.PositionCamera(DeltaTime);
            }

            /// <summary>HPBase.BaseCam.TopDownstate.PositionCamera: track the point CameraHeight above Harry (throttled).</summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                self.bCollide = false;
                var tp = self.P.Location;
                tp.Z = self.P.Location.Z + self.CameraHeight;
                self.TrackingPoint = tp - self.Location;
                self.throttleTrack(DeltaTime);
                self.MoveSmooth(self.TrackingPoint);
                self.SetCollisionState();
            }

            /// <summary>HPBase.BaseCam.TopDownstate.BeginState: CAM_TopDown; CamTarget (25,0,0); height 200, distance 140.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CameraType = ECameraType.CAM_TopDown;
                if (self.P?.StandardTarget != null) self.P.StandardTarget.TargetOffset = new Vector(25f, 0f, 0f);
                self.CameraHeight = 200f;
                self.CameraDistance = 140f;
                self.CameraAimOffsetState = Vector.Zero;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            /// <summary>HPBase.BaseCam.TopDownstate code: turn toward the CamTarget every tick unless shaking.</summary>
            public override int Code(Actor a, int pc) => TurnTowardTargetCode((BaseCam)a, pc);
        }

        /// <summary>HPBase.BaseCam.LockAroundHarry: orbit Harry at TargetRot (relative to his rotation) and CameraDistance.</summary>
        public partial class LockAroundHarry
        {
            /// <summary>HPBase.BaseCam.LockAroundHarry.BeginState: current offset rotation and distance from Harry.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CurrentRot = ToRotator(self.Location - self.P.Location) - self.P.Rotation;
                self.fCurrentDist = VSize(self.Location - self.P.Location);
            }

            /// <summary>
            /// HPBase.BaseCam.LockAroundHarry.Tick: no collision; the distance closes in by 35 %/s of CameraDistance (both
            /// branches subtract, as written); the offset rotation turns toward TargetRot (yaw/pitch differences above
            /// 0x7fff wrap, limited to RotationRate) at 1/2.5 per second; move to Harry + that offset.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (BaseCam)a;
                self.bCollide = false;
                self.SetCollisionState();
                if (self.fCurrentDist > self.CameraDistance)
                {
                    self.fCurrentDist = self.fCurrentDist - (self.CameraDistance * deltatime * 0.35f);
                    if (self.fCurrentDist < self.CameraDistance) self.fCurrentDist = self.CameraDistance;
                }
                else if (self.fCurrentDist < self.CameraDistance)
                {
                    self.fCurrentDist = self.fCurrentDist - (self.CameraDistance * deltatime * 0.35f);
                    if (self.fCurrentDist > self.CameraDistance) self.fCurrentDist = self.CameraDistance;
                }
                Rotator DifRot = self.TargetRot - self.CurrentRot;
                DifRot.Yaw = DifRot.Yaw & 0xffff;
                if (DifRot.Yaw > 0x7fff)
                {
                    DifRot.Yaw = DifRot.Yaw - 0x10000;
                    if (System.Math.Abs(DifRot.Yaw) > self.RotationRate.Yaw)
                        DifRot.Yaw = DifRot.Yaw > 0 ? self.RotationRate.Yaw : -self.RotationRate.Yaw;
                }
                DifRot.Pitch = DifRot.Pitch & 0xffff;
                if (DifRot.Pitch > 0x7fff)
                {
                    DifRot.Pitch = DifRot.Pitch - 0x10000;
                    if (System.Math.Abs(DifRot.Pitch) > self.RotationRate.Pitch)
                        DifRot.Pitch = DifRot.Pitch > 0 ? self.RotationRate.Pitch : -self.RotationRate.Pitch;
                }
                DifRot.Roll = 0;
                // rotator * float / float: each component scaled (float), truncated to int.
                self.CurrentRot = self.CurrentRot + new Rotator(Int(DifRot.Pitch * deltatime / 2.5f), Int(DifRot.Yaw * deltatime / 2.5f), 0);
                Vector CurrentVector = Normal(ToVector(self.CurrentRot + self.P.Rotation)) * self.fCurrentDist;
                self.MoveSmooth(self.P.Location + CurrentVector - self.Location);
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.BaseCam.LockAroundHarry code: every tick turn toward Harry.</summary>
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
                        self.TurnToward(self.P);
                        return 1;
                }
                return HP.Sim.StateNode.Stop;
            }
        }
    }
}
