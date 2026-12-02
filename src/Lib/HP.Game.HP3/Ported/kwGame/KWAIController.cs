using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// Hand port of kwGame.KWAIController (work/hp3/src/kwGame/KWAIController.uc) — H3.3 part: possession (Possess/
    /// UnPossess/Init), the per-tick follow timers and the fly-to notification. Movement uses the UE2 controller
    /// latent moves (HP.Sim Engine/KwUe2ControllerAI.cs). Companion trailing, corrals and the idle states: see
    /// KWAIControllerCompanion.cs.
    /// </summary>
    public partial class KWAIController
    {
        /// <summary>kwGame.KWAIController.NotifyTrigger: empty in the original (subclasses may react). H3.10.</summary>
        public virtual void NotifyTrigger(Actor Other, Pawn EventInstigator) { }

        /// <summary>KWAIController.Possess: Super (Engine.Controller.Possess), KWPawn = the pawn, CompanionInit, Init.</summary>
        public override void Global_Possess(Pawn aPawn)
        {
            base.Global_Possess(aPawn);
            KWPawn = aPawn as KWPawn;
            CompanionInit();
            Init();
        }

        /// <summary>KWAIController.UnPossess: stop trailing, Super, KWPawn = None.</summary>
        public override void Global_UnPossess()
        {
            if (IsTrailingChar()) StopTrailingLeadChar();
            base.Global_UnPossess();
            KWPawn = null;
        }

        /// <summary>KWAIController.Tick: follow/not-follow timers (debug output not ported).</summary>
        public override void Global_Tick(float dtime)
        {
            if (KWPawn == null) return;
            if (IsTrailingChar()) { fTimeFollowing += dtime; fTimeNotFollowing = 0f; }
            else { fTimeFollowing = 0f; fTimeNotFollowing += dtime; }
        }

        public virtual void Global_NotifyOnFlyToDone() { }
    }

    public partial class KWPawn
    {
        /// <summary>
        /// Engine.Pawn.PostBeginPlay's controller part (H3.3): during level start (Level.bStartup) a living pawn not
        /// marked bDontPossess spawns its ControllerClass and is possessed by it (AIScripts: not ported). Called from
        /// KWPawn.PostBeginPlay after the KW part.
        /// </summary>
        void SpawnDefaultAIController()
        {
            if (Level == null || !Level.bStartup || Health <= 0 || bDontPossess) return;
            if (ControllerClass != null && Controller == null)
            {
                var c = Spawn(ControllerClass) as Controller;
                c?.SetOwner(null);   // Spawn(ControllerClass): no owner (HP.Sim's Spawn defaults the owner to the spawner; the pawn is then owned by its controller — no cycle)
                c?.Possess(this);
            }
        }
    }

    public partial class KWHeroController
    {
        /// <summary>Engine.PlayerController.myHUD (H3.3; HP.Sim has no Engine.HUD — the KW HUD, spawned on first use by
        /// Hp3Game.HudOf).</summary>
        public KWHud myHUD;
    }
}
