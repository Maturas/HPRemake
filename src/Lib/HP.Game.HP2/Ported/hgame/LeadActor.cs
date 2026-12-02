using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UScript;
using static HP.Sim.UStr;

// H2.9 (agent hp2duel): the cut-scene commands "LeadActor" (a character walks a patrol-point path ahead of another actor,
// waiting at wait points until the follower is near — Hermione leads Harry to the potions dungeon in 04020GoToPotions)
// and "SetOnPatrolPointPath" (a character starts patrolling from a named point).
// Sources: work/hp2/src/hgame/HPawn.uc (LeadActor, LeadActor_ShouldMoveToNextPatrolPoint, CutCommand_LeadActor,
// CutCommand_SetOnPatrolPointPath, states stateLeadingActor / stateLeadingActorPause).

namespace HP.Game.HP2.hgame
{
    public partial class HPawn
    {
        /// <summary>hgame.HPawn.LeadActor: follow the patrol points from the start to the end point, leading Other (with an
        /// optional wait animation and bump-line set).</summary>
        public virtual void LeadActor(Actor Other, Name StartPatrolPoint, Name EndPatrolPoint, Name Anim, string in_LeadSpeechBumpSet)
        {
            FollowPatrolPoints(StartPatrolPoint, EndPatrolPoint);
            LeadingActor = Other;
            if (!Anim.IsNone) LeadAnim = Anim;
            LeadSpeechBumpSet = in_LeadSpeechBumpSet ?? "";
            bLeadActorDone = false;
            GotoState("stateLeadingActor");
        }

        /// <summary>hgame.HPawn.LeadActor_ShouldMoveToNextPatrolPoint: the follower within 300 uu of this pawn or of any point
        /// of the path ahead (from navP round to it again).</summary>
        public virtual bool LeadActor_ShouldMoveToNextPatrolPoint(Actor Other)
        {
            if (VSize(Other.Location - Location) < 300f) return true;
            var pP = navP as PatrolPoint;
            while (pP != null)
            {
                if (VSize(Other.Location - pP.Location) < 300f) return true;
                pP = pP.NextPatrolPoint;
                if (pP == navP) break;
            }
            return false;
        }

        /// <summary>The first actor whose CutName is <paramref name="s"/> (case-insensitive), as the original's foreach/break.</summary>
        Actor FindByCutName(string s)
        {
            foreach (var A in AllActors<Actor>()) if (EqI(A.CutName, s)) return A;
            return null;
        }

        /// <summary>
        /// hgame.HPawn.CutCommand_LeadActor: "LeadActor &lt;follower&gt; &lt;start point&gt; &lt;end point&gt; [anim=X]
        /// [BumpSet=Y]" (cut names); a missing actor is an error that cues; else LeadActor, the cue waits for the end point.
        /// </summary>
        public virtual bool CutCommand_LeadActor(string Command, string cue = "", bool bFastFlag = false)
        {
            string Speech = "";
            Name Anim = Name.None;
            int I = 2;
            string sString = ParseDelimitedString(Command, " ", I, false);
            var ActorToLead = FindByCutName(sString);
            if (ActorToLead == null) return CutLeadError(sString, cue);
            I++;
            sString = ParseDelimitedString(Command, " ", I, false);
            var A = FindByCutName(sString);
            if (A == null) return CutLeadError(sString, cue);
            Name StartPatrolPoint = A.ObjectName;
            I++;
            sString = ParseDelimitedString(Command, " ", I, false);
            A = FindByCutName(sString);
            if (A == null) return CutLeadError(sString, cue);
            Name DestPatrolPoint = A.ObjectName;
            I++;
            for (; I < 20; I++)
            {
                sString = ParseDelimitedString(Command, " ", I, false);
                if (sString == "") break;
                if (EqI(Left(sString, 5), "anim=")) Anim = new Name(Mid(sString, 5));
                else if (EqI(Left(sString, 8), "BumpSet=")) Speech = Mid(sString, 8);
            }
            LeadActor(ActorToLead, StartPatrolPoint, DestPatrolPoint, Anim, Speech);
            sCutNotifyCue = cue;
            return true;
        }

        bool CutLeadError(string s, string cue)
        {
            CutErrorString = "No Actor with CutName '" + s + "'";
            CutNotifyActor?.CutCue(cue);
            return false;
        }

        /// <summary>
        /// hgame.HPawn.CutCommand_SetOnPatrolPointPath: "SetOnPatrolPointPath &lt;point&gt;" (a PatrolPoint's cut name): patrol
        /// the points from there (no cue: the scene does not wait); an unknown point is an error that cues.
        /// </summary>
        public virtual bool CutCommand_SetOnPatrolPointPath(string Command, string cue = "", bool bFastFlag = false)
        {
            string sString = ParseDelimitedString(Command, " ", 2, false);
            PatrolPoint A = null;
            foreach (var p in AllActors<PatrolPoint>()) if (EqI(p.CutName, sString)) { A = p; break; }
            if (A == null)
            {
                CutErrorString = " SetOnPatrolPointPath: No Actor with ObjectName '" + sString + "'";
                CutNotifyActor?.CutCue(cue);
                return false;
            }
            // (the original reads the remaining words up to the first empty one and ignores them)
            firstPatrolPointObjectName = A.ObjectName;
            ePatrolType = enumPatrolType.PATROLTYPE_PATROL_POINTS;
            bGoBackToLastNavPoint = false;
            navP = null;
            tempNavP = null;
            LastNavP = null;
            GotoState("patrol");
            return true;
        }

        static HPawn.patrol PatrolNode => (HPawn.patrol)ClassStates.For(typeof(HPawn)).Find("patrol");

        /// <summary>
        /// state hgame.HPawn.stateLeadingActor extends patrol: HPawn's patrol (its start-up, Tick, EndState and state code),
        /// with no idle on release; at the end point, or at a wait point while the follower is far, it pauses.
        /// Not the original's mechanism: the scaffold does not model the state inheritance, so the patrol members are
        /// forwarded here (same behaviour).
        /// </summary>
        public partial class stateLeadingActor
        {
            public override bool ShouldPlayIdleOnRelease(Pawn self) => false;

            public override void PostPawnAtPatrolPoint(HPawn self, PatrolPoint CurrentP, PatrolPoint NextP)
            {
                self.Global_PostPawnAtPatrolPoint(CurrentP, NextP);   // Super: patrol does not define it
                if (CurrentP.ObjectName == self.DestinationObjectName || (CurrentP.bLeadActorWaitPoint && !self.LeadActor_ShouldMoveToNextPatrolPoint(self.LeadingActor)))
                    self.GotoState("stateLeadingActorPause");
            }

            public override void startup(HPawn self) => PatrolNode.startup(self);
            public override void EndState(Actor a) => PatrolNode.EndState(a);
            public override void Tick(Actor a, float dtime) => PatrolNode.Tick(a, dtime);
            public override string[] Labels => PatrolNode.Labels;
            public override int Code(Actor a, int pc) => PatrolNode.Code(a, pc);
        }

        /// <summary>
        /// state hgame.HPawn.stateLeadingActorPause: stop, the lead animation (else the idle loop), face the follower; at the
        /// end point (or once done) wait forever; else every 0.2 s, once the follower is near, a bump line (HChar) and lead on.
        /// </summary>
        public partial class stateLeadingActorPause
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (HPawn)a;
                if (self.LeadingActor != null) self.DesiredRotation.Yaw = (self.LeadingActor.Location - self.Location).Rotation().Yaw;
            }

            public override bool ShouldPlayIdleOnRelease(Pawn self) => false;

            public override void AnimEnd(Actor a)
            {
                var self = (HPawn)a;
                if (self.AnimSequence == self.LeadAnim) self.LoopAnim(self.IdleAnimName, 1f, 0.75f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (HPawn)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        if (!self.LeadAnim.IsNone) self.PlayAnim(self.LeadAnim, 1.0f, 0.5f);
                        else self.LoopAnim(self.IdleAnimName, 1.0f, 0.5f);
                        if ((self.LastNavP != null && self.LastNavP.ObjectName == self.DestinationObjectName) || self.bLeadActorDone)
                        {
                            self.bLeadActorDone = true;
                            goto case 1;
                        }
                        goto case 2;
                    case 1:   // at the destination: wait forever
                        self.Sleep(100.0f);
                        return 1;
                    case 2:
                        if ((self.LastNavP == null || self.LastNavP.ObjectName != self.DestinationObjectName) && self.LeadActor_ShouldMoveToNextPatrolPoint(self.LeadingActor))
                        {
                            if (self is HChar hc && self.LeadSpeechBumpSet != "") hc.DoBumpLine(true, self.LeadSpeechBumpSet);
                            self.GotoState("stateLeadingActor");
                            return Stop;
                        }
                        self.Sleep(0.2f);
                        return 2;
                }
                return Stop;
            }
        }
    }
}
