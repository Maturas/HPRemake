using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.ElevatorMover (work/hp1/src/Engine/ElevatorMover.uc) (M4.4: Lev4_Sneak2's weights room): a
    /// mover that goes from its key to any other key, one key at a time, when an ElevatorTrigger asks
    /// (MoveKeyframe). State ElevatorTriggerGradual has only the ChangeFrame label (entering it at level start runs no
    /// code).
    /// </summary>
    public partial class ElevatorMover : Mover
    {
        public int LastKeyNum;
        public int NextKeyNum;
        public int MoveDirection;
        public float MoveTimeInterval;
        public bool bMoveKey;

        public ElevatorMover() { }

        /// <summary>Engine.ElevatorMover.BeginPlay: Mover.BeginPlay, ready to move.</summary>
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            bMoveKey = true;
        }

        /// <summary>
        /// Engine.ElevatorMover.MoveKeyframe: unless already moving, head for newKeyNum one key at a time
        /// (ElevatorTriggerGradual ChangeFrame). MoveTimeInterval is computed but each key takes MoveTime (DoOpen/DoClose
        /// use MoveTime, as written).
        /// </summary>
        public virtual void MoveKeyframe(int newKeyNum, float newMoveTime)
        {
            if (!bMoveKey) return;
            NextKeyNum = newKeyNum;
            if (NextKeyNum < KeyNum)
            {
                MoveDirection = -1;
                MoveTimeInterval = newMoveTime / (KeyNum - NextKeyNum);
                GotoState("ElevatorTriggerGradual", "ChangeFrame");
            }
            if (NextKeyNum > KeyNum)
            {
                MoveDirection = 1;
                MoveTimeInterval = newMoveTime / (NextKeyNum - KeyNum);
                GotoState("ElevatorTriggerGradual", "ChangeFrame");
            }
        }

        /// <summary>Engine.ElevatorMover.DoOpen: on to the next key in MoveTime (opening sound, default slot).</summary>
        public override void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            LastKeyNum = KeyNum;
            InterpolateTo((byte)(KeyNum + 1), MoveTime);
            PlaySound(OpeningSound);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>Engine.ElevatorMover.DoClose: back to the previous key in MoveTime (closing sound; no UnTrigger).</summary>
        public override void DoClose()
        {
            bOpening = false;
            bDelaying = false;
            LastKeyNum = KeyNum;
            InterpolateTo((byte)(KeyNum - 1), MoveTime);
            PlaySound(ClosingSound);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>
        /// State ElevatorTriggerGradual overrides InterpolateEnd with nothing; HP.Sim's Mover.InterpolateEnd is not
        /// state-dispatched, so the override tests the state (as GradualMover).
        /// </summary>
        public override void InterpolateEnd(Actor Other)
        {
            if (IsInState("ElevatorTriggerGradual")) return;
            base.InterpolateEnd(Other);
        }

        /// <summary>state() Engine.ElevatorMover.ElevatorTriggerGradual.</summary>
        [State]
        public class ElevatorTriggerGradual : ActorState
        {
            /// <summary>Engine.ElevatorMover.ElevatorTriggerGradual.BeginState: not opening.</summary>
            public override void BeginState(Actor a) => ((ElevatorMover)a).bOpening = false;

            static readonly string[] _labels = { "ChangeFrame" };
            public override string[] Labels => _labels;

            /// <summary>
            /// ChangeFrame: one key toward NextKeyNum (up: DoOpen … FinishedClosing; down: DoClose … FinishedOpening — the
            /// finish calls are swapped in the original, kept); more keys to go: ChangeFrame again; else ready.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ElevatorMover)a;
                switch (pc)
                {
                    case 0: // ChangeFrame:
                        self.bMoveKey = false;
                        if (self.MoveDirection > 0) self.DoOpen();
                        else self.DoClose();
                        self.FinishInterpolation();
                        return 100;
                    case 100:
                        if (self.MoveDirection > 0) self.FinishedClosing();
                        else self.FinishedOpening();
                        if (self.KeyNum != self.NextKeyNum)
                        {
                            self.GotoState("ElevatorTriggerGradual", "ChangeFrame");
                            return Stop;
                        }
                        self.bMoveKey = true;
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>Hand port of HPBase.ElevatorTrigger (work/hp1/src/HPBase/ElevatorTrigger.uc).</summary>
    public partial class ElevatorTrigger
    {
        /// <summary>HPBase.ElevatorTrigger.Trigger: every ElevatorMover tagged Event moves to GotoKeyframe.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (Event.IsNone) return;
            foreach (var EM in AllActors<Engine.ElevatorMover>(Event)) EM.MoveKeyframe(GotoKeyframe, MoveTime);
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>Hand port of HarryPotter.george.respondToStation (work/hp1/src/HarryPotter/george.uc).</summary>
    public partial class george
    {
        /// <summary>HarryPotter.george.respondToStation: BH_Die destroys him; BH_Idle1 loops 'breathe'.</summary>
        public override void respondToStation()
        {
            var b = destP.aiData[stationNumber < 0 ? 0 : (stationNumber > 3 ? 3 : stationNumber)].Behavior;
            if (b == HPBase.baseStation.EBehavior.BH_Die) Destroy();
            if (b == HPBase.baseStation.EBehavior.BH_Idle1) LoopAnim("breathe");
        }
    }
}
