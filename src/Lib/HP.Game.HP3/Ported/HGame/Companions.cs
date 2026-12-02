using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

namespace HP.Game.HP3.HGame
{
    /// <summary>Hand port of HGame.HPAIController (work/hp3/src/HGame/HPAIController.uc) — H3.3: the HPPawn link.</summary>
    public partial class HPAIController
    {
        /// <summary>HPAIController.PreBeginPlay: Super, HPPawn = the pawn (None this early).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            HPPawn = Pawn as HPPawn;
        }

        /// <summary>HPAIController.Possess: Super (KWAIController.Possess), HPPawn.</summary>
        public override void Global_Possess(Pawn aPawn)
        {
            base.Global_Possess(aPawn);
            HPPawn = aPawn as HPPawn;
        }

        /// <summary>HPAIController.UnPossess: Super, HPPawn = None.</summary>
        public override void Global_UnPossess()
        {
            base.Global_UnPossess();
            HPPawn = null;
        }
    }

    // HGame.HPCompanionController: see CompanionCasting.cs (H3.3 part 5).
}
