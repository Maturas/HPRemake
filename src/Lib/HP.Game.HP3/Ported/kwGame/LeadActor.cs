using System;
using HP.Game.HP3.HGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// hp3content3: an NPC leading the hero along a route (work/hp3/src/kwGame/KWAIController.uc 558-603, 1957-2112;
// KWPawn.uc 4695 OnCutExitCommand "LeadActor"): KWAIController.LeadActor, LeadActor_ShouldMoveToNextPatrolPoint,
// CheckForOKToDoLeadActorReminderLine/OKToDoLeadActorReminderLine, state stateLeadingActor (extends StateRouting) and
// state stateLeadingActorPause. Used by the hub's guides (1005TaskedShop "OnExit LeadActor Harry FredRoute1", Fred's
// FredRoute2 after 1030MeetMcGandDumbl, Ron's RonRoute2 after 1020MeetHerm, Neville's routes …).
// **Not the original (labelled):**
// * stateLeadingActor extends StateRouting: as StateRouting (MobileSpawners.cs) the shared StateMoving helpers are
//   called; StateMoving_MoveStraightToGoalIfReachable is false here, so the path search runs (Navigation.cs, with its
//   labelled approximations); no path → FindPathFailed makes the goal the move target.
// * stateLeadingActorPause.AnimEnd is not called: the simulation does not route a pawn's channel AnimEnd to its
//   controller, so the idle-loop count, the repeated attract animation and the timed reminder lines
//   (KWPawn.DeliverSpecificPawnLeadActorBumpLine) do not happen; the attract animation plays once when the pause begins.
// * The attract animation (LeadActorPauseAnim on channel 12) uses HPCharacter's channel-12 model (CastChannels.cs);
//   other pawns play nothing.
namespace HP.Game.HP3.kwGame
{
    public partial class KWAIController
    {
        /// <summary>KWAIController.LeadActor: lead <paramref name="ActorToLead"/> along <paramref name="aRoute"/>
        /// (stateLeadingActor), running, head look off; the bump-line set given or the pawn's LeadActorBumpSet.</summary>
        public virtual void LeadActor(Actor ActorToLead, Route aRoute, string in_LeadSpeechBumpSet = default)
        {
            LeadingActor = ActorToLead;
            _LeadActorBumpSet = in_LeadSpeechBumpSet ?? "";
            if (_LeadActorBumpSet == "" && !string.IsNullOrEmpty(KWPawn.LeadActorBumpSet)) _LeadActorBumpSet = KWPawn.LeadActorBumpSet;
            bLeadingActorFirstEntry = true;
            LeadingActorLastGoalTarget = null;
            KWPawn.SetWalking(false);
            KWPawn.HeadLookEnable(false);
            TotalNumSpecificPawnLeadActorCommentsDelivered = 0;
            FollowRoute(aRoute, new Name("stateLeadingActor"));
        }

        /// <summary>KWAIController.CheckForOKToDoLeadActorReminderLine: none of the hero's trailing chars objects.</summary>
        public virtual bool CheckForOKToDoLeadActorReminderLine()
        {
            var hero = Level.PlayerHeroActor as KWPawn;
            if (hero == null) return true;
            for (int i = 0; i < 2; i++)
            {
                var tc = hero.TrailingChar[i];
                if (tc != null && tc.KWAIController != null && !tc.KWAIController.OKToDoLeadActorReminderLine()) return false;
            }
            return true;
        }

        public virtual bool Global_OKToDoLeadActorReminderLine() => true;

        /// <summary>KWAIController.LeadActor_ShouldMoveToNextPatrolPoint: the led actor is within the pawn's
        /// LeadingActorDistance of the leader, or of a route point from the last goal on.</summary>
        public virtual bool LeadActor_ShouldMoveToNextPatrolPoint(Actor Other)
        {
            float LeadingActorDist = ((KWPawn)Pawn).LeadingActorDistance;
            if ((Other.Location - Pawn.Location).Size() < LeadingActorDist) return true;
            return myRoute.ActorNearSubsequentNodes(Other, LeadingActorLastGoalTarget, LeadingActorDist);
        }

        /// <summary>Controller.FinishRotSleepTime: the time the pawn's yaw rate needs to face <paramref name="Loc"/>.</summary>
        public float FinishRotSleepTime(Vector Loc)
            => Math.Abs(RotationDirKw(Pawn.Rotation.Yaw, (Loc - Pawn.Location).Rotation().Yaw)) / (float)Pawn.RotationRate.Yaw;

        /// <summary>
        /// state stateLeadingActor extends StateRouting: no straight move to the goal (the path search), the first entry
        /// only runs StateRouting's BeginState, a failed move searches again and moves on; DecideGoalTarget remembers
        /// the goal reached and pauses (stateLeadingActorPause) when the led actor has fallen behind or the route's
        /// last point is reached (then without a goal), else takes the next route point. The rest is StateRouting's.
        /// </summary>
        public partial class stateLeadingActor
        {
            public override bool StateMoving_MoveStraightToGoalIfReachable(KWAIController self) => false;

            public override void BeginState(Actor self)
            {
                var c = (KWAIController)self;
                if (c.bLeadingActorFirstEntry)
                {
                    c.bLeadingActorFirstEntry = false;
                    c.Mv_BeginState();
                }
            }

            public override void EndState(Actor self)
            {
                var c = (KWAIController)self;
                c.Mv_EndState();
                if (c.Pawn != null) c.Pawn.AccelRate = Hp3Game.Defaults<Pawn>(c.Pawn.GetType()).AccelRate;
            }

            public override void Tick(Actor self, float DeltaTime) => ((KWAIController)self).Global_Tick(DeltaTime);
            public override void SetGoalTarget(KWAIController self, Actor inGoalTarget) => self.Mv_SetGoalTarget(inGoalTarget);
            public override void SetGoalPoint(KWAIController self, Vector inGoalPoint) => self.Mv_SetGoalPoint(inGoalPoint);
            public override bool ReachedDestination(KWAIController self, Vector point) => self.Mv_ReachedDestination(point);
            public override void DecideMoveTarget(KWAIController self) => self.Mv_DecideMoveTarget(self.StateMoving_MoveStraightToGoalIfReachable());
            public override void MoveTargetReached(KWAIController self) => self.Mv_MoveTargetReached();
            public override void GoalReached(KWAIController self) => self.Mv_GoalReached();
            public override void RestartSearchToGoal(KWAIController self, bool bOnlySearch) => self.Mv_RestartSearchToGoal(bOnlySearch);
            public override void RestartSearchToGoalDelay(KWAIController self) => self.Mv_RestartSearchToGoalDelay();
            public override void StartMoving(KWAIController self) => self.Mv_StartMoving();
            public override void StopMoving(KWAIController self) => self.Mv_StopMoving();
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.Mv_NotifyOnEvent(EventName);
            public override void MoveTargetRepeat(KWAIController self) { }
            public override void SkipRouteNode(KWAIController self) => self.SetGoalTarget(self.myRoute.GetNextGoal(self.GoalTarget));

            /// <summary>StateRouting.SetupRoute (the route's FirstStopOnRoute or first point).</summary>
            public override void SetupRoute(KWAIController self)
            {
                if (self.myRoute == null) { self.GotoState(Name.None); return; }
                var K = self.KWPawn;
                if (K != null && !string.IsNullOrEmpty(K.FirstStopOnRoute))
                {
                    var tempActor = Hp3Game.GetActorFromLabel(self.XLevel, K.FirstStopOnRoute);
                    if (tempActor != null) self.SetGoalTarget(tempActor);
                    else
                    {
                        K.TempName = new Name(K.FirstStopOnRoute);
                        foreach (var a in self.XLevel.AllActors<Actor>())
                            if (a.Tag == K.TempName) self.SetGoalTarget(a);
                    }
                }
                if (self.GoalTarget == null) self.SetGoalTarget(self.myRoute.GetFirstGoal());
            }

            public override void MoveToFailed(KWAIController self)
            {
                self.RestartSearchToGoal(true);
                self.StartMoving();
            }

            public override void DecideGoalTarget(KWAIController self)
            {
                self.LeadingActorLastGoalTarget = self.GoalTarget;
                bool bDone = self.GoalTarget == self.myRoute.GetLastGoal();
                if (!self.LeadActor_ShouldMoveToNextPatrolPoint(self.LeadingActor) || bDone)
                {
                    if (bDone) self.GoalTarget = null;
                    self.GotoState("stateLeadingActorPause");
                }
                else
                {
                    var A = self.myRoute.GetNextGoal(self.GoalTarget);   // StateRouting.DecideGoalTarget
                    if (A != null) self.SetGoalTarget(A);
                }
            }

            public override string[] Labels => _movingLabels;
            public override int Code(Actor a, int pc) => MovingCode((KWAIController)a, pc);
        }

        /// <summary>
        /// state stateLeadingActorPause: the leader waits for the led actor — stops, says the lead bump-line set (if
        /// any), turns to the led actor, plays the attract animation; without a goal (the route's end) it waits for
        /// good; else every 0.2 s, when the led actor is near (LeadActor_ShouldMoveToNextPatrolPoint), back to
        /// stateLeadingActor towards the next route point.
        /// </summary>
        public partial class stateLeadingActorPause
        {
            static readonly string[] _labels = { "Begin" };

            public override void BeginState(Actor self)
            {
                var c = (KWAIController)self;
                if (c.GoalTarget != null) c.GoalTarget = c.myRoute.GetNextGoal(c.GoalTarget);
                c.bPlayingLeadActorAttractAnim = false;
                c.iLeadActorIdleAnimLoopCount = -1;
                c.TimeEnteredLeadActorPauseState = c.Level.TimeSeconds;
            }

            public override void EndState(Actor self)
            {
                var c = (KWAIController)self;
                (c.KWPawn as HPCharacter)?.CastAnimBlendToAlpha(12, 0f, 0.7f);
            }

            /// <summary>stateLeadingActorPause.AnimEnd: not called (see the file note).</summary>
            public override void AnimEnd(Actor self) { }

            public override bool PlayLeadActorAttractAnim(KWAIController self)
            {
                var K = self.KWPawn;
                if (K != null && !K.LeadActorPauseAnim.IsNone && K.HasAnim(K.LeadActorPauseAnim) && K is HPCharacter hc)
                {
                    hc.CastPlayAnim(12, K.LeadActorPauseAnim, self.RandRange(0.9f, 1.1f), false);
                    hc.CastAnimBlendToAlpha(12, 1f, 0.7f);
                    self.bPlayingLeadActorAttractAnim = true;
                    return true;
                }
                return false;
            }

            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var c = (KWAIController)a;
                var P = c.Pawn;
                if (P == null) return ActorState.Stop;
                switch (pc)
                {
                    case 0:   // Begin:
                        P.Acceleration = Vector.Zero;
                        if (!string.IsNullOrEmpty(c._LeadActorBumpSet)) c.DoBumpLine(true, c._LeadActorBumpSet);
                        if (c.LeadingActor == null) return ActorState.Stop;
                        c.TurnToActor(c.LeadingActor);
                        c.Sleep(c.FinishRotSleepTime(c.LeadingActor.Location) * 0.6f);
                        return 1;
                    case 1:
                        c.PlayLeadActorAttractAnim();
                        if (c.GoalTarget == null)
                        {
                            (c.KWPawn as HPCharacter)?.CastAnimBlendToAlpha(12, 0f, 0.7f);
                            goto case 2;
                        }
                        goto case 3;
                    case 2:   // while (true) Sleep(100)
                        c.Sleep(100f);
                        return 2;
                    case 3:   // do { … Sleep(0.2) } until (false)
                        if (c.GoalTarget != null && c.LeadingActor != null && c.LeadActor_ShouldMoveToNextPatrolPoint(c.LeadingActor))
                        {
                            c.LeadingActorLastGoalTarget = c.GoalTarget;
                            c.GotoState("stateLeadingActor");
                            return ActorState.Stop;
                        }
                        c.Sleep(0.2f);
                        return 3;
                }
                return ActorState.Stop;
            }
        }
    }
}
