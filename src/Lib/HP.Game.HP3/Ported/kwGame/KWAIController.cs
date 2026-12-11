using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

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

        // hp3content11 (H3.20): the scripted moves the charmed skeletons use (KWAIController.uc DoMoveTo … stateDoTurnToDone).

        /// <summary>KWAIController.DoMoveTo: the goal point/actor and focus; stateDoMoveTo.</summary>
        public virtual void DoMoveTo(Actor A, Vector V = default, Actor FocusActor = default)
        {
            GoalPoint = V;
            GoalTarget = A;
            Focus = FocusActor;
            GotoState("stateDoMoveTo");
        }

        /// <summary>KWAIController.MoveToDone: true (stateDoMoveTo: false until its move ends).</summary>
        public virtual bool Global_MoveToDone() => true;

        /// <summary>KWAIController.DoTurnTo: turn to the actor (else the point); stateDoTurnTo.</summary>
        public virtual void DoTurnTo(Actor A, Vector V = default)
        {
            if (A != null) TurnToActor(A);
            else TurnToPoint(V);
            GotoState("stateDoTurnTo");
        }

        /// <summary>KWAIController.TurnToDone: true (stateDoTurnTo: false until the rotation is finished).</summary>
        public virtual bool Global_TurnToDone() => true;

        static readonly string[] _doBegin = { "Begin" };

        public partial class stateDoMoveTo
        {
            public override bool MoveToDone(KWAIController self) => false;
            public override string[] Labels => _doBegin;

            /// <summary>Begin: MoveToward the goal actor (else MoveTo the goal point) with the focus; stateDoMoveToDone.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWAIController)a;
                switch (pc)
                {
                    case 0:
                        if (self.GoalTarget != null) self.MoveToward(self.GoalTarget, self.Focus);
                        else self.MoveTo(self.GoalPoint, self.Focus);
                        return 1;
                    case 1:
                        self.GotoState("stateDoMoveToDone");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateDoMoveToDone
        {
            public override bool MoveToDone(KWAIController self) => true;
        }

        public partial class stateDoTurnTo
        {
            public override bool TurnToDone(KWAIController self) => false;
            public override string[] Labels => _doBegin;

            /// <summary>Begin: FinishRotation; stateDoTurnToDone.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWAIController)a;
                switch (pc)
                {
                    case 0:
                        self.FinishRotation();
                        return 1;
                    case 1:
                        self.GotoState("stateDoTurnToDone");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateDoTurnToDone
        {
            public override bool TurnToDone(KWAIController self) => true;
        }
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
