using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// FB1126 T14 (hp3next): companions left behind run back to the leader instead of popping in beside him.
// kwGame.KWAIController.NavigateTo/NavigateToward (KWAIController.uc 384–445), state stateNavBackToLeadChar
// (2652: StateMoving toward the leader until inside the follow radius; a failed move → RelocateLostTC, else toward the
// closest navigation point), RelocateLostTC and its searches (936–1157: the leader's movement history, a reverse trace
// behind the leader, path nodes — only points the camera cannot see; nothing when the camera sees the companion),
// FindClosestNavPoint (495) and KWPawn.TickLastLocationArray (KWPawn.uc 3688: the leader's last positions, 50–300 UU
// apart, at most LastLocationArrayMaxLen).
// **Not the original (labelled):** the path network is not ported (StateMoving goes straight, MobileSpawners.cs), so a
// companion runs straight at the leader and a blocked run ends in MoveToFailed after the move timer (1.2 s for a pawn
// target, as the original) — then RelocateLostTC as the original. NavigationPoint.bUseAsRelocationPoint (UE2, default
// true) is not loaded: every PathNode counts.
namespace HP.Game.HP3.kwGame
{
    public partial class KWAIController
    {
        /// <summary>KWAIController.NavigateToward: NavigateTo the actor.</summary>
        public virtual void NavigateToward(Actor DestActor, bool bFlying = default, bool bRun = default, float Speed = default, Name OptionalState = default, string StartPointName = default)
        {
            if (DestActor == null) return;
            NavigateTo(Vector.Zero, DestActor, bFlying, bRun, Speed, OptionalState, StartPointName);
        }

        /// <summary>KWAIController.NavigateTo: walk or run, the speed, the moving state (default ground/air), the goal
        /// (actor or point), an optional start point.</summary>
        public virtual void NavigateTo(Vector EndPointVect, Actor DestActor = default, bool bFlying = default, bool bRun = default, float Speed = default, Name OptionalState = default, string StartPointName = default, Name StateToGoToWhenDone = default)
        {
            if (KWPawn == null) return;
            if (!KWPawn.bCouldNotWalkAsCompanion) KWPawn.SetWalking(!bRun);
            NavigateStateToGoToWhenDone = StateToGoToWhenDone;
            if (Speed > 0f)
            {
                if (bFlying) Pawn.AirSpeed = Speed;
                else Pawn.GroundSpeed = Speed;
            }
            if (OptionalState.IsNone) OptionalState = bFlying ? DefaultAirMovingState : DefaultGroundMovingState;
            if (EndPointVect.IsZero() && DestActor == null) return;
            GotoState(OptionalState);
            if (DestActor != null) SetGoalTarget(DestActor);
            else SetGoalPoint(EndPointVect);
            var Start = Hp3Game.GetActorFromLabel(XLevel, StartPointName);
            if (Start != null) Hp3Game.FancySetLocation(Pawn, Start.Location);
        }

        /// <summary>KWAIController.FindClosestNavPoint: the nearest navigation point within 1500 (points away from the
        /// player count double), preferring one an 0.3-size trace reaches.</summary>
        public virtual NavigationPoint FindClosestNavPoint()
        {
            float fClosest = 1500f, fClosestNoHit = fClosest;
            NavigationPoint aClosest = null, aClosestNoHit = null;
            var hero = Level.PlayerHeroActor;
            var vToPlayer = hero != null ? Normal(hero.Location - Pawn.Location) : Vector.Zero;
            foreach (var A in XLevel.AllActors<NavigationPoint>())
            {
                float D = VSize(A.Location - Pawn.Location);
                if (Dot(A.Location - Pawn.Location, vToPlayer) < 0f) D *= 2f;
                if (D < fClosest) { fClosest = D; aClosest = A; }
                if (D < fClosestNoHit)
                {
                    var ext = new Vector(Pawn.CollisionRadius * 0.3f, Pawn.CollisionRadius * 0.3f, Pawn.CollisionHeight * 0.3f);
                    var aTrace = Trace(out _, out _, A.Location, Pawn.Location, false, ext);
                    if (aTrace == null || aTrace == A) { fClosestNoHit = D; aClosestNoHit = A; }
                }
            }
            return aClosestNoHit ?? aClosest;
        }

        /// <summary>KWAIController.RelocateLostTC: not while the camera sees the companion; else the first point from
        /// the leader's movement history, a reverse trace, or a path node, out of the camera's view.</summary>
        public virtual bool Global_RelocateLostTC(bool bDoTraceRelocateBehindPlayer = default)
        {
            GetBaseCam();
            if (Pawn == null || cam == null || LeadChar == null) return false;
            if (Dot(Normal(Pawn.Location + new Vector(0f, 0f, Pawn.CollisionHeight) - cam.Location), cam.vForward) > 0.65f && RLTC_CameraCanSeePawn()) return false;
            Actor aSolution = null; Vector vSolution = Vector.Zero;
            if (!RLTC_MovementHistory(ref aSolution, ref vSolution))
                if (!RLTC_ReverseTrace(ref aSolution, ref vSolution))
                    RLTC_Pathnodes(ref aSolution, ref vSolution);
            if (!vSolution.IsZero()) return Hp3Game.FancySetLocation(Pawn, vSolution);
            if (aSolution != null)
            {
                Pawn.Trace(out var V, out _, aSolution.Location + new Vector(0f, 0f, -150f), aSolution.Location, false, new Vector(Pawn.CollisionRadius, Pawn.CollisionRadius, Pawn.CollisionHeight));
                return Hp3Game.FancySetLocation(Pawn, V);
            }
            return false;
        }

        public virtual bool RLTC_ReverseSearch(ref Actor aSolution, ref Vector vSolution) => false;

        public virtual bool RLTC_MovementHistory(ref Actor aSolution, ref Vector vSolution)
        {
            foreach (var V in LeadChar.LastLocationArray)
            {
                float D = VSize(Pawn.Location - LeadChar.Location);
                float fClosest = VSize(V - LeadChar.Location);
                if (VSize(V - Pawn.Location) < 50f || fClosest - D > 75f || fClosest < 75f) continue;
                bool B = Dot(Normal(V + new Vector(0f, 0f, Pawn.CollisionHeight) - cam.Location), cam.vForward) < 0.65f ? false : RLTC_CameraCanSeePawn(V);
                if (B) continue;
                if (FastTrace(V - new Vector(0f, 0f, Pawn.CollisionHeight + 64f), V)) continue;
                vSolution = V;
                return true;
            }
            return false;
        }

        public virtual bool RLTC_ReverseTrace(ref Actor aSolution, ref Vector vSolution)
        {
            for (int i = 0; i < 9; i++)
            {
                var R = new Rotator(0, cam.Rotation.Yaw + 32768 + ((i & 1) * 2 - 1) * i * 1000, 0);
                var V = LeadChar.Location + R.Vector() * (TrailCharFollowRadius - 50f);
                Trace(out var hl, out _, V, LeadChar.Location, false, new Vector(Pawn.CollisionRadius * 0.8f, Pawn.CollisionRadius * 0.8f, Pawn.CollisionHeight * 0.8f));
                if (hl.IsZero()) hl = V;
                if (Dot(Normal(hl + new Vector(0f, 0f, Pawn.CollisionHeight) - cam.Location), cam.vForward) > 0.65f) continue;
                if (FastTrace(hl - new Vector(0f, 0f, Pawn.CollisionHeight + 64f), hl)) continue;
                vSolution = hl;
                return true;
            }
            return false;
        }

        public virtual bool RLTC_Pathnodes(ref Actor aSolution, ref Vector vSolution)
        {
            var V = LeadChar.Location + Normal(Pawn.Location - LeadChar.Location) * 150f;
            var vX = Normal(LeadChar.Location - Pawn.Location);
            var vY = Normal(Vector.Cross(vX, new Vector(0f, 0f, 1f)));
            float fClosest = 888888f;
            Actor aClosest = null;
            foreach (var A in XLevel.AllActors<NavigationPoint>())
            {
                if (A.GetType().Name != "PathNode") continue;
                if (Dot(A.Location - LeadChar.Location, vX) > 0f) continue;
                if (Math.Abs(A.Location.Z - LeadChar.Location.Z) > 200f) continue;
                float D = VSize(new Vector(Dot(A.Location - V, vX), Dot(A.Location - V, vY) * 2f, 0f));
                if (D < fClosest && Dot(Normal(A.Location + new Vector(0f, 0f, Pawn.CollisionHeight) - cam.Location), cam.vForward) < 0.65f)
                {
                    fClosest = D;
                    aClosest = A;
                }
            }
            aSolution = aClosest;
            return aSolution != null;
        }

        public virtual bool RLTC_CameraCanSeePawn(Vector AlternateLoc = default)
        {
            var V = AlternateLoc.IsZero() ? Pawn.Location : AlternateLoc;
            float CR = Pawn.CollisionRadius + 5f, Ch = Pawn.CollisionHeight + 5f;
            var c = cam.Location;
            return FastTrace(V + new Vector(CR, 0f, Ch), c) || FastTrace(V + new Vector(-CR, 0f, Ch), c) || FastTrace(V + new Vector(0f, CR, Ch), c)
                || FastTrace(V + new Vector(0f, -CR, Ch), c) || FastTrace(V + new Vector(CR, 0f, -Ch * 0.75f), c) || FastTrace(V + new Vector(-CR, 0f, -Ch * 0.75f), c)
                || FastTrace(V + new Vector(0f, CR, -Ch * 0.75f), c) || FastTrace(V + new Vector(0f, -CR, -Ch * 0.75f), c);
        }

        /// <summary>state stateNavBackToLeadChar extends StateMoving (see the file note).</summary>
        public partial class stateNavBackToLeadChar
        {
            public override void BeginState(Actor self) => ((KWAIController)self).Mv_BeginState();
            public override void EndState(Actor self) => ((KWAIController)self).Mv_EndState();
            public override void SetGoalTarget(KWAIController self, Actor inGoalTarget) => self.Mv_SetGoalTarget(inGoalTarget);
            public override void SetGoalPoint(KWAIController self, Vector inGoalPoint) => self.Mv_SetGoalPoint(inGoalPoint);
            public override bool ReachedDestination(KWAIController self, Vector point) => self.Mv_ReachedDestination(point);
            public override void DecideGoalTarget(KWAIController self) { }
            public override void DecideMoveTarget(KWAIController self) => self.Mv_DecideMoveTarget(self.StateMoving_MoveStraightToGoalIfReachable());
            public override void MoveTargetReached(KWAIController self) => self.Mv_MoveTargetReached();
            public override void GoalReached(KWAIController self) => self.Mv_GoalReached();
            public override void RestartSearchToGoal(KWAIController self, bool bOnlySearch) => self.Mv_RestartSearchToGoal(bOnlySearch);
            public override void RestartSearchToGoalDelay(KWAIController self) => self.Mv_RestartSearchToGoalDelay();
            public override void StartMoving(KWAIController self) => self.Mv_StartMoving();
            public override void StopMoving(KWAIController self) => self.Mv_StopMoving();
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.Mv_NotifyOnEvent(EventName);

            /// <summary>Tick: (StateMoving has none) Global.Tick; inside the follow radius → back to the trailing state.</summary>
            public override void Tick(Actor a, float Delta)
            {
                var self = (KWAIController)a;
                self.Global_Tick(Delta);
                self.Global_Tick(Delta);   // Super.Tick (no StateMoving.Tick: the global one) then Global.Tick, as the original
                if (self.LeadChar == null || self.Pawn == null) return;
                if (self.InsideTCFollowRadius()) self.GotoState(self.SavedTrailingState);
            }

            public override void FindPathFailed(KWAIController self) => self.MoveToFailed();

            public override void MoveToFailed(KWAIController self)
            {
                if (self.RelocateLostTC()) self.RestartSearchToGoalDelay();
                else
                {
                    self.MoveTarget = self.FindClosestNavPoint();
                    self.StartMoving();
                }
            }

            public override bool NotifyLanded(Controller c, Vector HitNormal)
            {
                ((KWAIController)c).RestartSearchToGoal(false);
                return false;
            }

            public override string[] Labels => _movingLabels;
            public override int Code(Actor a, int pc) => MovingCode((KWAIController)a, pc);
        }
    }

    public partial class KWPawn
    {
        /// <summary>KWPawn.TickLastLocationArray: the leader's positions, a new one every 50 UU (a jump of 300 starts
        /// over), newest first, at most LastLocationArrayMaxLen.</summary>
        public virtual void TickLastLocationArray(float dt)
        {
            if (LastLocationArray.Count == 0)
            {
                LastLocationArray.Add(Location);
                TimeOfLastLocationSave = Level.TimeSeconds;
                TOLLSTickCounter = 0;
                return;
            }
            int f = (int)VSize(Location - LastLocationArray[0]);
            if (f > 300)
            {
                LastLocationArray.Clear();
                LastLocationArray.Add(Location);
                TimeOfLastLocationSave = Level.TimeSeconds;
                TOLLSTickCounter = 0;
            }
            else if (f > 50)
            {
                if (LastLocationArray.Count < LastLocationArrayMaxLen) LastLocationArray.Add(Vector.Zero);
                for (int i = LastLocationArray.Count - 1; i > 0; i--) LastLocationArray[i] = LastLocationArray[i - 1];
                LastLocationArray[0] = Location;
                TimeOfLastLocationSave = Level.TimeSeconds;
                TOLLSTickCounter = 0;
            }
            else TOLLSTickCounter++;
        }
    }
}
