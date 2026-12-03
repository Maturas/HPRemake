using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// hp3content7: hand port of kwGame.PuzzleMover (work/hp3/src/kwGame/PuzzleMover.uc) — a mover (a door) that opens
    /// once every ElevatorMover of its puzzle (ElevatorMover.PuzzleName) stands at the key frame the puzzle wants for it
    /// (KeyFrames[i] for the piece tagged Tags[i]), checked every fWaitTime seconds; opening triggers PuzzleEvent.
    /// HP3_Ch2DraconiforsB's rotating blocks (Jrotblocks: three PuzzleMovers, one of them in front of the star DLBS01).
    /// </summary>
    public partial class PuzzleMover
    {
        /// <summary>PuzzleMover.PostBeginPlay: Super; the puzzle's pieces (ElevatorMovers with this PuzzleName, in
        /// actor-list order) and, for each, the index of its tag in Tags.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (PuzzleName.IsNone)
            {
                Pieces = 0;
                return;
            }
            int Count = 0;
            foreach (var em in AllActors<ElevatorMover>())
                if (em.PuzzleName == PuzzleName && Count < ElMovers.Length) ElMovers[Count++] = em;
            Pieces = Count;
            for (int i = 0; i < Pieces; i++)
            {
                var em = ElMovers[i];
                for (int j = 0; j < Pieces; j++)
                    if (!em.Tag.IsNone && em.Tag == Tags[j]) { TagIndex[i] = j; break; }
            }
        }

        public override bool IsRelevant(Actor Other) => false;

        public virtual void MyOpenDoor()
        {
            if (bIsOpen) return;
            MyToggleDoor();
            bIsOpen = true;
            TriggerEvent(PuzzleEvent, this, null);
        }

        public virtual void MyCloseDoor()
        {
            if (!bIsOpen) return;
            MyToggleDoor();
            bIsOpen = false;
        }

        public virtual void MyToggleDoor() => Trigger(this, null);

        /// <summary>PuzzleMover.Tick: (solved once: nothing, not even Super) Super; every fWaitTime: open when every piece
        /// is at its key frame, else close.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bSolveOnlyOnce && bAlreadySolved) return;
            base.Global_Tick(DeltaTime);
            if (Pieces == 0) return;
            fCurrTime += DeltaTime;
            if (fCurrTime < fWaitTime) return;
            fCurrTime = 0f;
            bool DoOpen = true;
            for (int i = 0; i < Pieces; i++)
                if (ElMovers[i].KeyNum != KeyFrames[TagIndex[i]]) { DoOpen = false; break; }
            if (DoOpen)
            {
                bAlreadySolved = true;
                MyOpenDoor();
            }
            else MyCloseDoor();
        }
    }
}
