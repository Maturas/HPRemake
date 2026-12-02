using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H3.11 round 4 item 4 (hp3next): companions fetch the beans the leader leaves (kwGame.KWAIController.uc
// HandlePickupGoodies 1366, FindNextGoodieToGrab 1396, ResetCompanionMovementVars 926, states statePickupGoodies 3353 and
// statePickupGoodiesPause 3465). An idle companion (stateRandomIdleAnim) checks every 0.2-0.3 s: the leader standing
// still for 1.5 s and a goodie of CompanionGoodiePickupType (HPAIController: Jellybean) within fPickupGoodieDistance of
// the leader (x fPickupGoodieDistanceMult once he stood 0.5 s), at about the companion's or the leader's height, not the
// other companion's target -> statePickupGoodies: trail to the bean instead of the follow point (turning first); a touched
// pickup ('OnTouchPickup') -> another bean, sometimes after a pause (statePickupGoodiesPause, 1-1.7 s / 2-3 s); the leader
// running (PawnAccelerationTimer > 0.5) or no bean left -> trailing again.
// statePickupGoodies extends stateTrailLeadChar (a state of the same class the scaffold does not chain): its functions
// are delegated to the stateTrailLeadChar node.
namespace HP.Game.HP3.kwGame
{
    public partial class KWAIController
    {
        KWAIControllerState TrailLeadCharNode => (KWAIControllerState)ClassStates.For(GetType()).Find("stateTrailLeadChar");

        /// <summary>KWAIController.HandlePickupGoodies (see the file note).</summary>
        public virtual void HandlePickupGoodies(float dtime)
        {
            if (CompanionGoodiePickupType == null) return;
            GoodieCheckTimer -= dtime;
            if (GoodieCheckTimer > 0f) return;
            GoodieCheckTimer = RandRange(0.2f, 0.3f);
            if (LeadChar != null && LeadChar.PawnMotionlessTimer > 1.5f && FindNextGoodieToGrab() != null) GotoState("statePickupGoodies");
        }

        public virtual void Global_TickCheckLeadCharMoving(float dt) { }

        /// <summary>KWAIController.FindNextGoodieToGrab: the nearest (2D, to the companion) goodie in reach of the leader.</summary>
        public virtual Actor FindNextGoodieToGrab()
        {
            if (LeadChar == null || Pawn == null || CompanionGoodiePickupType == null) return null;
            float LeadCharDistLimit = LeadChar.PawnMotionlessTimer > 0.5f ? fPickupGoodieDistance * fPickupGoodieDistanceMult : fPickupGoodieDistance;
            float fClosest = 888888f;
            Actor aClosest = null;
            var other = OtherTrailingChar?.KWAIController;
            foreach (var A in XLevel.AllActors<Actor>())
            {
                if (A.bDeleteMe || !CompanionGoodiePickupType.IsInstanceOfType(A)) continue;
                if (VSize(A.Location - LeadChar.Location) > LeadCharDistLimit) continue;   // RadiusActors
                float D = VSize2D(A.Location - Pawn.Location);
                if (!A.IsInState("PickupProp")
                    && (Math.Abs(A.Location.Z - Pawn.Location.Z) < 100f || Math.Abs(A.Location.Z - LeadChar.Location.Z) < 100f)
                    && VSize2D(LeadChar.Location - A.Location) < LeadCharDistLimit && D < fClosest && (other == null || A != other.aTargetGoodie))
                {
                    fClosest = D;
                    aClosest = A;
                }
            }
            return aClosest;
        }

        public virtual void ResetCompanionMovementVars()
        {
            TCMoveToTargetLocTimer = 0f;
            TCWaitToMoveTimer = 0f;
            DontFaceMoveDirTimer = 0f;
            if (KWPawn != null) { KWPawn.PawnMotionlessTimer = 0f; KWPawn.PawnAccelerationTimer = 0f; }
        }

        // ---- statePickupGoodies (shared with statePickupGoodiesPause)

        internal void PG_BeginState()
        {
            TrailLeadCharNode.BeginState(this);
            aTargetGoodie = null;
            TCTurnBeforeMoving = ETurnBeforeMoving.TBM_TRUE;
        }

        internal void PG_EndState()
        {
            TrailLeadCharNode.EndState(this);
            TCMoveToTargetLocTimer = 0f;
            TCTurnBeforeMoving = Hp3Game.Defaults<KWAIController>(GetType()).TCTurnBeforeMoving;
        }

        internal void PG_NotifyOnEvent(Name E)
        {
            Global_NotifyOnEvent(E);
            if (E == "OnTouchPickup")
            {
                aTargetGoodie = null;
                if (FRand() < 0.65f) GotoState("statePickupGoodiesPause");
            }
        }

        internal void PG_TickCheckLeadCharMoving()
        {
            if (LeadChar != null && LeadChar.PawnAccelerationTimer > 0.5f) GotoState("stateTrailLeadChar");
        }

        public partial class statePickupGoodies
        {
            public override void BeginState(Actor a) => ((KWAIController)a).PG_BeginState();
            public override void EndState(Actor a) => ((KWAIController)a).PG_EndState();
            public override Vector GetTargetLoc(KWAIController self, int WhichTarget)
                => self.aTargetGoodie != null ? self.aTargetGoodie.Location : self.TrailLeadCharNode.GetTargetLoc(self, WhichTarget);
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override void NotifyOnStoppedAccelerating(KWAIController self) { }
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.PG_NotifyOnEvent(EventName);
            public override void TickCheckLeadCharMoving(KWAIController self, float dt) => self.PG_TickCheckLeadCharMoving();
            public override void SetGroundSpeed(KWAIController self, float D, float tolerance) { }
            public override void TickTCMovement(KWAIController self, float dtime) => self.TrailLeadCharNode.TickTCMovement(self, dtime);
            public override void SetTCYaw(KWAIController self) => self.TrailLeadCharNode.SetTCYaw(self);
            public override void SetMovementVars(KWAIController self, float dtime, bool bMoveTowards, float fDistFromLeadChar) => self.TrailLeadCharNode.SetMovementVars(self, dtime, bMoveTowards, fDistFromLeadChar);
            public override Vector GetAccelForCharDodge(KWAIController self, Vector vTarget, Vector vAccel, float DistFromChar, float fInner, float fOuter) => self.TrailLeadCharNode.GetAccelForCharDodge(self, vTarget, vAccel, DistFromChar, fInner, fOuter);
            public override Vector GetAccelForObstructionDodge(KWAIController self, float dtime, Vector vAccel) => self.TrailLeadCharNode.GetAccelForObstructionDodge(self, dtime, vAccel);
            public override void NotifyOnStartedAccelerating(KWAIController self) => self.TrailLeadCharNode.NotifyOnStartedAccelerating(self);

            /// <summary>statePickupGoodies.Tick: a new target goodie when none (none left: trailing again; else reset the
            /// movement, sometimes wait, move to it); standing still a second clears it; the leader running; Super.Tick.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (KWAIController)a;
                // Not the original (labelled): KWPawn.OnEvent is not ported, so the pickup's OnTouchPickup does not reach
                // the controller; a picked-up (destroyed) target stands for it.
                if (self.aTargetGoodie != null && self.aTargetGoodie.bDeleteMe)
                {
                    self.PG_NotifyOnEvent("OnTouchPickup");
                    if (!self.IsInState("statePickupGoodies")) return;
                }
                if (self.aTargetGoodie == null)
                {
                    self.aTargetGoodie = self.FindNextGoodieToGrab();
                    if (self.aTargetGoodie == null)
                    {
                        self.GotoState("stateTrailLeadChar");
                        return;
                    }
                    self.ResetCompanionMovementVars();
                    if (self.FRand() < 0.333f) self.TCWaitToMoveTimer = self.RandRange(0.5f, 1f);
                    self.TCMoveToTargetLocTimer = 1f;
                }
                else if (self.KWPawn != null && self.KWPawn.PawnMotionlessTimer > 1f) self.aTargetGoodie = null;
                self.TickCheckLeadCharMoving(dtime);
                if (!self.IsInState("statePickupGoodies")) return;
                self.TrailStateTick(dtime);   // Super.Tick (stateTrailLeadChar)
            }
        }

        public partial class statePickupGoodiesPause
        {
            public override void BeginState(Actor a) => ((KWAIController)a).PG_BeginState();
            public override void EndState(Actor a) => ((KWAIController)a).PG_EndState();
            public override Vector GetTargetLoc(KWAIController self, int WhichTarget) => self.Pawn.Location;
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override void NotifyOnStoppedAccelerating(KWAIController self) { }
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.PG_NotifyOnEvent(EventName);
            public override void TickCheckLeadCharMoving(KWAIController self, float dt) => self.PG_TickCheckLeadCharMoving();
            public override void SetGroundSpeed(KWAIController self, float D, float tolerance) { }
            public override void TickTCMovement(KWAIController self, float dtime) => self.TrailLeadCharNode.TickTCMovement(self, dtime);
            public override void SetTCYaw(KWAIController self) => self.TrailLeadCharNode.SetTCYaw(self);
            public override void SetMovementVars(KWAIController self, float dtime, bool bMoveTowards, float fDistFromLeadChar) => self.TrailLeadCharNode.SetMovementVars(self, dtime, bMoveTowards, fDistFromLeadChar);

            /// <summary>statePickupGoodiesPause.Tick: Global.Tick and the leader check only.</summary>
            public override void Tick(Actor a, float dt)
            {
                var self = (KWAIController)a;
                self.Global_Tick(dt);
                self.TickCheckLeadCharMoving(dt);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (KWAIController)a;
                switch (pc)
                {
                    case 0:
                        if (self.Pawn != null) self.Pawn.Acceleration = Vector.Zero;
                        self.Sleep(self.iWhichTrailingChar == 0 ? self.RandRange(1f, 1.7f) : self.RandRange(2f, 3f));
                        return 1;
                    case 1:
                        self.GotoState("statePickupGoodies");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
