using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    /// <summary>H3.3 step 4: kwGame.KWPawn trigger relevance (work/hp3/src/kwGame/KWPawn.uc).</summary>
    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.IsRelevantToTrigger: a pawn in a cut scene (KWCutController) only touches triggers that
        /// force it (KWTrigger.bPawnsInCutscenesForcedRelevant), unless bRelevantToTriggersWhileInCutscene, and TelePits.</summary>
        public override bool IsRelevantToTrigger(Trigger t)
        {
            if (Controller != null && Controller.IsA("KWCutController"))
            {
                if (t is KWTrigger kwt && kwt.bPawnsInCutscenesForcedRelevant) return true;
                if (!bRelevantToTriggersWhileInCutscene && !t.IsA("TelePit")) return false;
            }
            return true;
        }
    }
}
