using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.LoopMover (work/hp2/src/Engine/LoopMover.uc): once triggered it moves key to key forever
    /// (from the last key back to key 0); UnTrigger stops it after the current move. HP2 over HP1: PrevKeyNum is set
    /// before each move (so InterpolateTo never takes the move for a reversal), the moving sound loops in SLOT_Misc.
    /// Without this class HP2's LoopMovers (Adv3's mixers, rotating platform, wandering bridge) were plain Movers.
    /// </summary>
    public partial class LoopMover : Mover
    {
        public int NextKeyNum;

        public LoopMover() { }

        /// <summary>Engine.LoopMover.BeginPlay: start at key 0, then Mover.BeginPlay.</summary>
        public override void Global_BeginPlay()
        {
            KeyNum = 0;
            base.Global_BeginPlay();
        }

        /// <summary>Engine.LoopMover.DoOpen.</summary>
        public override void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            InterpolateTo((byte)NextKeyNum, MoveTime);
            PlaySound(OpeningSound, SoundSlot.None);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>Engine.LoopMover.LoopMove.InterpolateEnd: nothing (HP.Sim's Mover.InterpolateEnd is not
        /// state-dispatched, so the state override is this test, as HP1's port).</summary>
        public override void InterpolateEnd(Actor Other)
        {
            if (IsInState("LoopMove")) return;
            base.InterpolateEnd(Other);
        }

        [State]
        public class LoopMove : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (LoopMover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.SavedTrigger?.BeginEvent();
                self.GotoState("LoopMove", "Open");
            }

            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (LoopMover)a;
                self.Enable("Trigger");
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.GotoState("LoopMove", "InactiveState");
            }

            public override void BeginState(Actor a) => ((LoopMover)a).bOpening = false;

            static readonly string[] _labels = { "Open", "InactiveState", "Close" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (LoopMover)a;
                switch (pc)
                {
                    case 0: // Open: / Close:
                    case 2:
                        self.Disable("Trigger");
                        self.NextKeyNum = self.KeyNum + 1;
                        if (self.NextKeyNum >= self.NumKeys) self.NextKeyNum = 0;
                        self.PrevKeyNum = (byte)(self.NextKeyNum == 0 ? self.NumKeys - 1 : self.NextKeyNum - 1);
                        self.DoOpen();
                        self.FinishInterpolation();
                        return 100;
                    case 100: self.FinishedOpening(); return 101;
                    case 101: self.GotoState("LoopMove", "Open"); return Stop;
                    case 1: // InactiveState:
                        self.FinishInterpolation();
                        return 102;
                    case 102: self.FinishedOpening(); return Stop;
                }
                return Stop;
            }
        }
    }
}
