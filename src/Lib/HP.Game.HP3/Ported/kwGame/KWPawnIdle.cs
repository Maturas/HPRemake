using System;
using HP.Sim;
using HP.Sim.Engine;

// H3.11: the idle fidgets of the KW pawns (work/hp3/src/kwGame/KWPawn.uc AnimEnd 2622, CanPlayFidgets 2583,
// GetNullStateName; HGame/HPPawn.uc AnimEnd; HGame/HPCharacter.uc CanPlayFidgets). When channel 0's idle (or a
// fidget) ends on the main player standing in PlayerWalking, a fidget plays with fChanceToPlayIdle, otherwise the idle
// again at a random rate. **Not the original (labelled):** HP.Sim's AnimEnd carries no channel — it is channel 0 here
// (channel 1 is KWPawn.Ue2AnimEndChannel1; HPPawn's knock-back channel 22 is not modelled).

namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>H3.11: Engine.Pawn.default.DrawType = DT_Mesh (HP3 Engine.u; HP.Sim's Pawn is the UE1 one with Actor's
        /// DT_Sprite): spawned pawns — the Monster Book's pages — are meshes, not the S_Pawn editor icon. Subclasses that
        /// set their own DrawType (constructed after this) keep it.</summary>
        partial void OnConstructed() { DrawType = EDrawType.DT_Mesh; }

        /// <summary>kwGame.KWPawn.GetNullStateName: the Tag (with no state, UE2 IsInState(class name) holds; the heroes'
        /// Tag is their class name).</summary>
        public virtual Name GetNullStateName() => Tag;

        bool InNullState()
        {
            var tag = GetNullStateName();
            var s = GetStateName();
            if (s.IsNone) return string.Equals(tag.Text, GetType().Name, StringComparison.OrdinalIgnoreCase);
            return IsInState(tag);
        }

        public virtual bool Global_CanPlayFidgets()
        {
            if (!bIsMainPlayer) return false;
            if (Controller != null && !Controller.IsInState("PlayerWalking")) return false;
            if (!IsInState("StateIdle") && !InNullState()) return false;
            if (Physics != EPhysics.PHYS_Walking) return false;
            return true;
        }

        /// <summary>kwGame.KWPawn.AnimEnd, channel 0: the fidgets.</summary>
        public override void Global_AnimEnd()
        {
            var animseq = AnimSequence;
            if (CanPlayFidgets() && IsAnIdleAnim(animseq))
            {
                if (FRand() < fChanceToPlayIdle && IdleAnims.Count > 0)
                    PlayAnim(IdleAnims[Rand(IdleAnims.Count)], RandRange(0.8f, 1.2f), 0.4f);
                else if (animseq == GetIdleAnimName())
                    PlayAnim(GetIdleAnimName(), RandRange(0.8f, 1.2f), 0f);
                else
                    PlayAnim(GetIdleAnimName(), RandRange(0.8f, 1.2f), 0.4f);
            }
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        /// <summary>HGame.HPPawn.AnimEnd: channel 22 (knock-back) blends out; others go to KWPawn.</summary>
        public override void Global_AnimEnd() => base.Global_AnimEnd();
    }

    public partial class HPCharacter
    {
        public override bool Global_CanPlayFidgets() => !bUsingFightStanceAnims && base.Global_CanPlayFidgets();
    }
}
