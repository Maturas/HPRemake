using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// Hand port of state HarryPotter.Harry.PickingUpWizardCard (entered from HProps.WizzardCardIcon.wait.Touch):
        /// Harry stops (GroundSpeed 0, the old one kept in fOldGroundSpeed), no input (PlayerTick replaces the walking
        /// one), the camera circles him (BaseCam.RotateAroundHarry), he plays 'wizardcardcollect'; its AnimEnd restores
        /// the speed and the camera (Standardstate) and returns to the state saved by baseHarry.SaveStateName.
        /// Ignores AltFire (generated).
        /// </summary>
        public partial class PickingUpWizardCard
        {
            /// <summary>HarryPotter.Harry.PickingUpWizardCard.PlayerTick: the movement axes are zeroed (no PlayerMove).</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                p.aForward = 0f;
                p.aStrafe = 0f;
                p.aLookUp = 0f;
                p.aTurn = 0f;
            }

            /// <summary>HarryPotter.Harry.PickingUpWizardCard.AnimEnd: after the collect animation, back to the saved state.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (Harry)a;
                if (self.AnimSequence == "wizardcardcollect")
                {
                    self.GroundSpeed = self.fOldGroundSpeed;
                    if (self.myHUD is baseHud hud) hud.DebugString2 = "Leaving Picking up wizard card " + self.LastState;
                    self.Cam?.GotoState("StandardState");
                    self.RestoreStateName();
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.Harry.PickingUpWizardCard state code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                self.DebugState();
                if (self.myHUD is baseHud hud) hud.DebugString2 = "in Picking up wizard card";
                self.Velocity = Vector.Zero;
                if (self.GroundSpeed != 0f) self.fOldGroundSpeed = self.GroundSpeed;
                self.GroundSpeed = 0f;
                self.Cam?.GotoState("RotateAroundHarry");
                self.PlayAnim("wizardcardcollect");
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    public partial class baseHarry
    {
        /// <summary>
        /// HPBase.baseHarry.SaveStateName: remember the current state unless it is PickingUpWizardCard (the console
        /// message is not modelled).
        /// </summary>
        public virtual void SaveStateName()
        {
            if (GetStateName() != "PickingUpWizardCard") LastState = GetStateName();
        }

        /// <summary>HPBase.baseHarry.RestoreStateName: GotoState(LastState).</summary>
        public virtual void RestoreStateName() => GotoState(LastState);
    }

    public partial class BaseCam
    {
        /// <summary>
        /// Hand port of state HPBase.BaseCam.RotateAroundHarry (Harry picking up a wizard card): the camera closes in to
        /// 0.75·CameraDistance (0.35·CameraDistance per second) and circles Harry at a third of its yaw rate, turning
        /// towards him every tick.
        /// </summary>
        public partial class RotateAroundHarry
        {
            /// <summary>HPBase.BaseCam.RotateAroundHarry.Tick.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (BaseCam)a;
                self.bCollide = false;
                self.SetCollisionState();
                if (self.P == null) return;   // Accessed None in the original: no camera target
                Vector CurrentVector = self.Location - self.P.Location;
                float fDist = VSize(CurrentVector);
                if (fDist > self.CameraDistance * 0.75f)
                {
                    fDist = fDist - self.CameraDistance * deltatime * 0.35f;
                    if (fDist < self.CameraDistance * 0.75f) fDist = self.CameraDistance * 0.75f;
                    CurrentVector = Normal(CurrentVector) * fDist;
                }
                Rotator YawRate = self.RotationRate;
                YawRate.Pitch = 0;
                YawRate.Roll = 0;
                // rotator * float and rotator / float (natives 287/289): each component converted back to int (truncation).
                YawRate = new Rotator(Int(YawRate.Pitch * deltatime), Int(YawRate.Yaw * deltatime), Int(YawRate.Roll * deltatime));
                YawRate = new Rotator(Int(YawRate.Pitch / 3.0f), Int(YawRate.Yaw / 3.0f), Int(YawRate.Roll / 3.0f));
                CurrentVector = Rot(CurrentVector, YawRate);
                self.SetLocation(self.P.Location + CurrentVector);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.BaseCam.RotateAroundHarry code: Sleep(0.0005) (one tick), TurnToward(p), repeat.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                switch (pc)
                {
                    case 0: self.Sleep(0.0005f); return 1;
                    case 1:
                        if (self.P != null) { self.TurnToward(self.P); return 0; }
                        goto case 0;
                }
                return Stop;
            }
        }
    }
}
