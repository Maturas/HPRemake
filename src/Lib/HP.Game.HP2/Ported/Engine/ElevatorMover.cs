using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.ElevatorMover (work/hp2/src/Engine/ElevatorMover.uc; H2.8, Adv4Greenhouse's bridge,
    /// Adv6Goyle): goes from its key to another key, one key at a time, when an ElevatorTrigger asks (MoveKeyframe). HP2
    /// over HP1: bUseTriggerMoveTime (each key takes the trigger's MoveTime split over the keys), bGoStraight (straight to
    /// the target key: in MoveTime × keys, or MoveTime with bKeepRotationDirection), the moving sound in SLOT_Misc
    /// stopped at each key. Without this class HP2's ElevatorMovers were plain Movers.
    /// </summary>
    public partial class ElevatorMover : Mover
    {
        public int LastKeyNum;
        public int NextKeyNum;
        public int MoveDirection;
        public float MoveTimeInterval;
        public bool bMoveKey;
        public bool bGoStraight;
        public bool bUseTriggerMoveTime;
        public Name PuzzleName;

        public ElevatorMover() { }

        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            bMoveKey = true;
        }

        /// <summary>Engine.ElevatorMover.MoveKeyframe.</summary>
        public virtual void MoveKeyframe(int NewKeyNum, float newMoveTime)
        {
            if (!bMoveKey) return;
            NextKeyNum = NewKeyNum;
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

        float LocalMoveTime() => bUseTriggerMoveTime ? MoveTimeInterval : MoveTime;

        /// <summary>Engine.ElevatorMover.DoOpen.</summary>
        public override void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            LastKeyNum = KeyNum;
            float t = LocalMoveTime();
            if (!bGoStraight) InterpolateTo((byte)(KeyNum + 1), t);
            else if (bKeepRotationDirection) InterpolateTo((byte)NextKeyNum, t);
            else InterpolateTo((byte)NextKeyNum, t * (NextKeyNum - KeyNum));
            PlaySound(OpeningSound, SoundSlot.None);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>Engine.ElevatorMover.DoClose.</summary>
        public override void DoClose()
        {
            bOpening = false;
            bDelaying = false;
            LastKeyNum = KeyNum;
            float t = LocalMoveTime();
            if (!bGoStraight) InterpolateTo((byte)(KeyNum - 1), t);
            else if (bKeepRotationDirection) InterpolateTo((byte)NextKeyNum, t);
            else InterpolateTo((byte)NextKeyNum, t * (KeyNum - NextKeyNum));
            PlaySound(ClosingSound, SoundSlot.None);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>ElevatorTriggerGradual.InterpolateEnd is empty (HP.Sim's Mover.InterpolateEnd is not
        /// state-dispatched: the override tests the state, as HP1's port).</summary>
        public override void InterpolateEnd(Actor Other)
        {
            if (IsInState("ElevatorTriggerGradual")) return;
            base.InterpolateEnd(Other);
        }

        [State]
        public class ElevatorTriggerGradual : ActorState
        {
            public override void BeginState(Actor a) => ((ElevatorMover)a).bOpening = false;

            static readonly string[] _labels = { "ChangeFrame" };
            public override string[] Labels => _labels;

            /// <summary>ChangeFrame: one key (or straight) toward NextKeyNum; the finish calls swapped as the original;
            /// the moving sound stopped; more to go: again.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ElevatorMover)a;
                switch (pc)
                {
                    case 0:
                        self.bMoveKey = false;
                        if (self.MoveDirection > 0) self.DoOpen();
                        else self.DoClose();
                        self.FinishInterpolation();
                        return 100;
                    case 100:
                        if (self.MoveDirection > 0) self.FinishedClosing();
                        else self.FinishedOpening();
                        self.AmbientSound = default;   // StopSound(MoveAmbientSound, SLOT_Misc)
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

    /// <summary>
    /// Hand port of HP2's Engine.ElevatorTrigger (work/hp2/src/Engine/ElevatorTrigger.uc): touched by a relevant actor
    /// (TriggerType) or triggered, it sends every ElevatorMover tagged Event to GotoKeyframe in MoveTime.
    /// </summary>
    public partial class ElevatorTrigger : Triggers
    {
        public enum ETriggerType : byte { TT_PlayerProximity, TT_PawnProximity, TT_ClassProximity, TT_AnyProximity, TT_Shoot }

        public int GotoKeyframe;
        public float MoveTime;
        public bool bTriggerOnceOnly;
        public Type ClassProximityType;
        public ETriggerType TriggerType;

        public ElevatorTrigger()
        {
            Style = ERenderStyle.STY_Masked;   // Engine.ElevatorTrigger.default.Style
        }

        /// <summary>Engine.ElevatorTrigger.IsRelevant.</summary>
        public bool IsRelevant(Actor Other)
        {
            switch (TriggerType)
            {
                case ETriggerType.TT_PlayerProximity: return Other is Pawn p && p.bIsPlayer;
                // Not the original (HP.Sim's Pawn has no Intelligence): any pawn (no shipped HP2 ElevatorTrigger uses it).
                case ETriggerType.TT_PawnProximity: return Other is Pawn;
                case ETriggerType.TT_ClassProximity: return ClassProximityType != null && ClassProximityType.IsInstanceOfType(Other);
                case ETriggerType.TT_AnyProximity: return true;
                case ETriggerType.TT_Shoot: return Other is Projectile;
            }
            return false;
        }

        void MoveAll()
        {
            if (Event.IsNone) return;
            foreach (var EM in AllActors<ElevatorMover>(Event)) EM.MoveKeyframe(GotoKeyframe, MoveTime);
        }

        public override void Global_Touch(Actor Other)
        {
            if (!IsRelevant(Other)) return;
            MoveAll();
            if (bTriggerOnceOnly) SetCollision(false, bBlockActors, bBlockPlayers);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => MoveAll();
    }
}
