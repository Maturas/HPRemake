using System;
using System.Collections.Generic;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// H3.3 part 6: companion combat — Ron and Hermione join the fights through their combat controllers, as in the original:
// kwGame.KWPawn.TrailingCharFightWithHero gives the trailing char the manager's combat controller class
// (CompanionCombatManager.GetCompanionCombatControllerType → the enemy class's static GetCompanionCombatControllerType:
// Poxie/FlyingBook → PoxieCompanionController, MonsterBook/MonsterBookPage → HPMBookCompanionController, other Creatures →
// HPCompanionCombatController) and StartFightingWithLeadChar. Hand ports of HGame.HPCompanionCombatController
// (stateFightWithHero, stateShootAtTarget: find a target of the manager's type/tag, StartCasting, castSpell),
// HGame.HPMBookCompanionController (never a page that is already attacking; the book fight's turns come from
// MBookCombatManager.DoTimerAction → TCShouldNowShoot), HGame.PoxieCompanionController (shots per wave, time between
// shots, ResetForNextWave) — work/hp3/src/HGame/*.uc.
// stateFightWithHero extends KWAIController.stateTrailLeadChar (another class's state, not modelled by the scaffold): its
// unoverridden functions are delegated to that node (as the stateCOCST family, CompanionCasting.cs); stateShootAtTarget
// extends stateFightWithHero (the fight bodies are shared here).
// Not the original (labelled): KWAIController.TurnToYaw is TurnToRot with that yaw, and stateShootAtTarget's DesiredRotation
// yaw is TurnToActor/TurnToPoint (HP.Sim's AI pawns turn toward the focus); battle comments (SetTimeOfLastFightComment,
// pain/compliment lines) are dialogue presentation; Super(KWAIController).Tick in PoxieCompanionController's fight Tick is
// the trailing Tick (**uncertain** which body UnrealScript binds there; the trailing one keeps the companion moving).
namespace HP.Game.HP3.kwGame
{
    public partial class CompanionCombatManager
    {
        /// <summary>The enemy class's static GetCompanionCombatControllerType (KWPawn: none; Creatures:
        /// HPCompanionCombatController; Poxie: PoxieCompanionController; MonsterBook/MonsterBookPage: HPMBookCompanionController).</summary>
        public static Type CompanionCombatControllerTypeOf(Type enemy)
        {
            if (enemy == null) return null;
            if (typeof(HGame.Poxie).IsAssignableFrom(enemy)) return typeof(HGame.PoxieCompanionController);
            if (typeof(HGame.MonsterBook).IsAssignableFrom(enemy) || typeof(HGame.MonsterBookPage).IsAssignableFrom(enemy)) return typeof(HGame.HPMBookCompanionController);
            if (typeof(HGame.Creatures).IsAssignableFrom(enemy)) return typeof(HGame.HPCompanionCombatController);
            return null;
        }
    }

    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.TrailingCharOnEvent: each trailing char gets the event. Not the original (labelled):
        /// the pawns' OnEvent chain (HPHeroPawn/HPCharacter/KWPawn.OnEvent) is not ported; its last step, which hands the
        /// event to the pawn's KWAIController (NotifyOnEvent), is called directly.</summary>
        public virtual void TrailingCharOnEvent(Name E)
        {
            for (int i = 0; i < 2; i++) TrailingChar[i]?.KWAIController?.NotifyOnEvent(E);
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPHeroPawn
    {
        /// <summary>HGame.HPHeroPawn.CreateKWAIController: a trailing hero keeps its lead char across the new controller
        /// (Super drops it from the leader on UnPossess; it is added back).</summary>
        public override void CreateKWAIController(Type clsType = null)
        {
            KWPawn LeadCharSave = IsTrailingChar() ? KWAIController?.LeadChar : null;
            base.CreateKWAIController(clsType);
            LeadCharSave?.AddTrailingChar(this);
        }
    }

    public partial class HPCompanionCombatController
    {
        public override bool IsACombatController() => true;

        /// <summary>HPCompanionCombatController.StartFightingWithLeadChar: Super (rejoin the lead char, fight offsets);
        /// the manager (given, else the nearest of ccmClassType within 800, else spawned at the boss); OnEvent
        /// StFtgWtLeadCharGotCCM; a MonsterBook boss starts the manager's fight; stateFightWithHero.</summary>
        public override void StartFightingWithLeadChar(KWPawn aBossFocus, CompanionCombatManager enemyManager = null)
        {
            base.StartFightingWithLeadChar(aBossFocus, enemyManager);
            ccm = enemyManager;
            GetCompanionCombatManager(aBossFocus);
            OnEvent("StFtgWtLeadCharGotCCM");
            if (aBossFocus is MonsterBook && ccm != null) ccm.StartFight(LeadChar as HPHeroPawn, aBossFocus);
            GotoState("stateFightWithHero");
        }

        public virtual void GetCompanionCombatManager(KWPawn aBossFocus)
        {
            if (ccm == null && aBossFocus != null)
            {
                float fClosest = 800f;
                CompanionCombatManager aClosest = null;
                foreach (var m in AllActors<CompanionCombatManager>())
                    if (ccmClassType != null && ccmClassType.IsInstanceOfType(m) && VSize(m.Location - aBossFocus.Location) < fClosest)
                    {
                        fClosest = VSize(m.Location - aBossFocus.Location);
                        aClosest = m;
                    }
                ccm = aClosest;
            }
            if (ccm == null && aBossFocus != null && ccmClassType != null) ccm = aBossFocus.Spawn(ccmClassType) as CompanionCombatManager;
        }

        public virtual void Global_TCShouldNowShoot(float WaitTime) { }   // "ERROR: global.TCShouldNowShoot()" (a log)

        IEnumerable<Actor> Candidates()
        {
            if (ccm == null) yield break;
            var t = ccm.GetShootTargetType();
            var tag = ccm.GetShootTargetTag();
            if (t == null) yield break;
            foreach (var A in AllActors<Actor>(tag)) if (t.IsInstanceOfType(A) && !A.bDeleteMe) yield return A;
        }

        /// <summary>HPCompanionCombatController.FindShootTarget: a random potential target of the manager's shoot type
        /// and tag (FRand over the count; the last one when the draw runs out).</summary>
        public virtual Actor FindShootTarget()
        {
            var list = Candidates().Where(IsPotentialShootTarget).ToList();
            if (list.Count == 0) return null;
            float f = FRand(), i = 1f / list.Count;
            foreach (var A in list)
            {
                if (f <= i) return A;
                f -= i;
            }
            return list[list.Count - 1];
        }

        public virtual bool IsPotentialShootTarget(Actor A) => true;

        public virtual void Global_SetTimeOfLastFightComment() { }
        public virtual void Global_OnLeadCharFire(Actor aTarget) { }

        // ---- the fight state bodies (stateShootAtTarget extends stateFightWithHero)

        internal static void FightBegin(HPCompanionCombatController self)
        {
            self.RotationRateSave = self.RotationRate.Yaw;
            if (self.Pawn != null) self.Pawn.RotationRate.Yaw = (int)(self.Pawn.RotationRate.Yaw * 0.666f);
            self.aFireTarget = null;
            self.WaitToStartCastingTimer = self.RandRange(1f, 2f);
        }

        static void FightEnd(HPCompanionCombatController self) { if (self.Pawn != null) self.Pawn.RotationRate.Yaw = self.RotationRateSave; }

        Vector BossPoint => ccm?.aFightWithHero_BossFocus != null ? ccm.aFightWithHero_BossFocus.Location : ccm != null ? ccm.vFightWithHero_BossFocus : Pawn.Location;

        static void FightStartedAccelerating(HPCompanionCombatController self)
        {
            self.DontFaceMoveDirTimer = self.RandRange(1.25f, 1.75f);
            self.SetNewTCWaitToMoveTimeOut();
        }

        /// <summary>stateTrailLeadChar.SetTempPositionOffset: a random offset 5..15 UU, new follow points, 0.66 s move timer.</summary>
        internal void SetTempPositionOffsetTrail()
        {
            vRandom = Hp3Game.VRand(this);
            fRandomDistance = RandRange(5f, 15f);
            LeadChar?.SetTargetLocations();
            TCMoveToTargetLocTimer = 0.66f;
        }

        public partial class stateFightWithHero
        {
            public override void BeginState(Actor a) => FightBegin((HPCompanionCombatController)a);
            public override void EndState(Actor a) => FightEnd((HPCompanionCombatController)a);
            public override void Tick(Actor a, float dt) => ((HPCompanionCombatController)a).TrailNode.Tick(a, dt);
            public override void TickTCMovement(KWAIController self, float dt) => ((HPAIController)self).TrailNode.TickTCMovement(self, dt);
            public override void SetGroundSpeed(KWAIController self, float D, float tolerance) => ((HPAIController)self).TrailNode.SetGroundSpeed(self, D, tolerance);
            public override void SetMovementVars(KWAIController self, float dtime, bool bMoveTowards, float fDist) => ((HPAIController)self).TrailNode.SetMovementVars(self, dtime, bMoveTowards, fDist);
            public override Vector GetAccelForCharDodge(KWAIController self, Vector vTarget, Vector vAccel, float DistFromChar, float fInner, float fOuter) => ((HPAIController)self).TrailNode.GetAccelForCharDodge(self, vTarget, vAccel, DistFromChar, fInner, fOuter);
            public override Vector GetAccelForObstructionDodge(KWAIController self, float dtime, Vector vAccel) => ((HPAIController)self).TrailNode.GetAccelForObstructionDodge(self, dtime, vAccel);
            public override void SetTempPositionOffset(KWAIController self) => ((HPCompanionCombatController)self).SetTempPositionOffsetTrail();
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget) { }
            public override bool OKToDoLeadActorReminderLine(KWAIController self) => false;
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override bool RelocateLostTC(KWAIController self, bool bDoTraceRelocateBehindPlayer) => true;
            public override void TCShouldNowShoot(HPCompanionCombatController self, float WaitTime) => self.SetTimer(WaitTime, false);
            public override void Timer(Actor a) => ((HPCompanionCombatController)a).GotoState("stateShootAtTarget");
            public override void SetTimeOfLastFightComment(HPCompanionCombatController self) => self.fTimeOfLastFightComment = self.Level.TimeSeconds + self.RandRange(-0.75f, 1.15f);
            public override void NotifyOnStartedAccelerating(KWAIController self) => FightStartedAccelerating((HPCompanionCombatController)self);
            /// <summary>stateFightWithHero.SetTCYaw: face the boss (or its place) plus the state's random YawOffset.</summary>
            public override void SetTCYaw(KWAIController self)
            {
                var s = (HPCompanionCombatController)self;
                if (s.Pawn == null) return;
                s.TurnToRot(new Rotator(0, (s.BossPoint - s.Pawn.Location).Rotation().Yaw + s.YawOffset, 0));
            }
            public override void OnLeadCharStartAiming(HPAIController self) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>Begin: a new random yaw offset (±6000) every 0.5–1.5 s.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HPCompanionCombatController)a;
                self.YawOffset = (int)self.RandRange(-6000f, 6000f);
                self.Sleep(self.RandRange(0.5f, 1.5f));
                return 0;
            }
        }

        public partial class stateShootAtTarget
        {
            public override void BeginState(Actor a) { var s = (HPCompanionCombatController)a; s.aLeadCharsFireTarget = null; s.aFireTarget = null; }
            public override void EndState(Actor a)
            {
                var s = (HPCompanionCombatController)a;
                s.LeadChar?.SetTargetLocations();
                s.aFireTarget = null;
                (s.Pawn as HPCharacter)?.StopCasting();
            }
            public override Vector ModifyTCTarget(KWAIController self, Vector v1, Vector v2, ref int bPerformTraces)
            {
                bPerformTraces = 0;
                return v1 + Normal(self.vRandom + Normal(v1 - v2) * 1.5f) * self.fRandomDistance;
            }
            public override void SetTCYaw(KWAIController self)
            {
                var s = (HPCompanionCombatController)self;
                if (s.aFireTarget != null && !s.aFireTarget.bDeleteMe) s.TurnToActor(s.aFireTarget);
                else if (s.ccm != null) s.TurnToPoint(s.BossPoint);
            }
            public override void OnLeadCharStartAiming(HPAIController self) { }
            public override void OnLeadCharFire(HPCompanionCombatController self, Actor aTarget) => self.aLeadCharsFireTarget = aTarget;
            public override void OnLeadCharStopAiming(HPAIController self) { }

            // inherited from stateFightWithHero
            public override void Tick(Actor a, float dt) => ((HPCompanionCombatController)a).TrailNode.Tick(a, dt);
            public override void TickTCMovement(KWAIController self, float dt) => ((HPAIController)self).TrailNode.TickTCMovement(self, dt);
            public override void SetGroundSpeed(KWAIController self, float D, float tolerance) => ((HPAIController)self).TrailNode.SetGroundSpeed(self, D, tolerance);
            public override void SetMovementVars(KWAIController self, float dtime, bool bMoveTowards, float fDist) => ((HPAIController)self).TrailNode.SetMovementVars(self, dtime, bMoveTowards, fDist);
            public override Vector GetAccelForCharDodge(KWAIController self, Vector vTarget, Vector vAccel, float DistFromChar, float fInner, float fOuter) => ((HPAIController)self).TrailNode.GetAccelForCharDodge(self, vTarget, vAccel, DistFromChar, fInner, fOuter);
            public override Vector GetAccelForObstructionDodge(KWAIController self, float dtime, Vector vAccel) => ((HPAIController)self).TrailNode.GetAccelForObstructionDodge(self, dtime, vAccel);
            public override void SetTempPositionOffset(KWAIController self) => ((HPCompanionCombatController)self).SetTempPositionOffsetTrail();
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget) { }
            public override bool OKToDoLeadActorReminderLine(KWAIController self) => false;
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override bool RelocateLostTC(KWAIController self, bool bDoTraceRelocateBehindPlayer) => true;
            public override void TCShouldNowShoot(HPCompanionCombatController self, float WaitTime) => self.SetTimer(WaitTime, false);
            public override void Timer(Actor a) => ((HPCompanionCombatController)a).GotoState("stateShootAtTarget");
            public override void NotifyOnStartedAccelerating(KWAIController self) => FightStartedAccelerating((HPCompanionCombatController)self);

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>Begin: offset, 0.2–0.5 s, find a target and StartCasting its spell, 0.5–1 s, offset, find again:
            /// none → StopCasting; else castSpell at it, OnEvent CompanionCombatCastSpell, 0.6–0.9 s; back to the fight.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HPCompanionCombatController)a;
                var ch = self.Pawn as HPCharacter;
                switch (pc)
                {
                    case 0:
                        self.SetTempPositionOffset();
                        self.Sleep(self.RandRange(0.2f, 0.5f));
                        return 1;
                    case 1:
                        self.aFireTarget = self.FindShootTarget();
                        ch?.StartCasting(self.aFireTarget?.vulnerableToClass);   // UE: Accessed None when there is no target
                        self.Sleep(self.RandRange(0.5f, 1f));
                        return 2;
                    case 2:
                        self.SetTempPositionOffset();
                        self.aFireTarget = self.FindShootTarget();
                        if (self.aFireTarget == null) { ch?.StopCasting(); return 4; }
                        ch?.castSpell(self.aFireTarget, Vector.Zero, self.aFireTarget.vulnerableToClass);
                        self.OnEvent("CompanionCombatCastSpell");
                        self.Sleep(self.RandRange(0.6f, 0.9f));
                        return 4;
                    case 4:
                        self.GotoState("stateFightWithHero");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class HPMBookCompanionController
    {
        /// <summary>HPMBookCompanionController.IsPotentialShootTarget: never a page that is already attacking.</summary>
        public override bool IsPotentialShootTarget(Actor A) => !(A is MonsterBookPage p && p.bIsAttacking);
    }

    public partial class PoxieCompanionController
    {
        public override void Global_OnEvent(Name E)
        {
            base.Global_OnEvent(E);
            if (E == "StFtgWtLeadCharGotCCM" && ccm is PoxieManager pm)
            {
                TimeBetweenShots = pm.CompanionTimeBetweenShots;
                NumCreaturesToShootPerWave = pm.CompanionNumToDestroyPerWave;
            }
            else if (E == "CompanionCombatCastSpell") NumCreaturesShotThisWave++;
        }

        public override void Global_NotifyOnEvent(Name E)
        {
            if (E == "ResetForNextWave")
            {
                NumCreaturesShotThisWave = 0;
                GotoState("stateFightWithHero");
            }
            else if (E == "LCKilledACompanionCombatCreature")
            {
                int i = 1 + Rand(2);
                if (NumCreaturesToShootPerWave - NumCreaturesShotThisWave < 2 && NumCreaturesShotThisWave >= i) NumCreaturesShotThisWave -= i;
            }
        }

        /// <summary>PoxieCompanionController.FindShootTarget: a random creature tagged FightWithHero_BossTag of the shoot
        /// type that the other companion is not already after; remembered as aTargetCreature.</summary>
        public override Actor FindShootTarget()
        {
            if (ccm == null) return null;
            var t = ccm.GetShootTargetType();
            bool Free(KWPawn A) => !(OtherTrailingChar?.KWAIController is PoxieCompanionController o && o.aTargetCreature == A) && t != null && t.IsInstanceOfType(A);
            var list = AllActors<KWPawn>(ccm.FightWithHero_BossTag).Where(A => !A.bDeleteMe && Free(A)).ToList();
            if (list.Count == 0) return null;
            float f = FRand(), i = 1f / list.Count;
            KWPawn pick = list[list.Count - 1];
            foreach (var A in list)
            {
                if (f <= i) { pick = A; break; }
                f -= i;
            }
            aTargetCreature = pick;
            return pick;
        }

        /// <summary>HPCompanionCombatController's stateFightWithHero node, which this class's stateFightWithHero extends
        /// (the scaffold derives the subclass's state from the state base, so the inherited functions are delegated).</summary>
        static HPCompanionCombatControllerState ParentFight => (HPCompanionCombatControllerState)ClassStates.For(typeof(HPCompanionCombatController)).Find("stateFightWithHero");

        public partial class stateFightWithHero
        {
            public override void EndState(Actor a) => ParentFight.EndState(a);
            public override void TickTCMovement(KWAIController self, float dt) => ParentFight.TickTCMovement(self, dt);
            public override void SetGroundSpeed(KWAIController self, float D, float tolerance) => ParentFight.SetGroundSpeed(self, D, tolerance);
            public override void SetMovementVars(KWAIController self, float dtime, bool bMoveTowards, float fDist) => ParentFight.SetMovementVars(self, dtime, bMoveTowards, fDist);
            public override Vector GetAccelForCharDodge(KWAIController self, Vector vTarget, Vector vAccel, float DistFromChar, float fInner, float fOuter) => ParentFight.GetAccelForCharDodge(self, vTarget, vAccel, DistFromChar, fInner, fOuter);
            public override Vector GetAccelForObstructionDodge(KWAIController self, float dtime, Vector vAccel) => ParentFight.GetAccelForObstructionDodge(self, dtime, vAccel);
            public override void SetTempPositionOffset(KWAIController self) => ParentFight.SetTempPositionOffset(self);
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget) { }
            public override bool OKToDoLeadActorReminderLine(KWAIController self) => false;
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override bool RelocateLostTC(KWAIController self, bool bDoTraceRelocateBehindPlayer) => true;
            public override void TCShouldNowShoot(HPCompanionCombatController self, float WaitTime) => self.SetTimer(WaitTime, false);
            public override void Timer(Actor a) => ((HPCompanionCombatController)a).GotoState("stateShootAtTarget");
            public override void SetTimeOfLastFightComment(HPCompanionCombatController self) => ParentFight.SetTimeOfLastFightComment(self);
            public override void NotifyOnStartedAccelerating(KWAIController self) => ParentFight.NotifyOnStartedAccelerating(self);
            public override void SetTCYaw(KWAIController self) => ParentFight.SetTCYaw(self);
            public override void OnLeadCharStartAiming(HPAIController self) { }
            public override string[] Labels => ParentFight.Labels;
            public override int Code(Actor a, int pc) => ParentFight.Code(a, pc);

            /// <summary>Poxie stateFightWithHero.BeginState: the fight's, then the next shot 1–2 s from now (first shot of a
            /// wave) or TimeBetweenShots + 1 s.</summary>
            public override void BeginState(Actor a)
            {
                var self = (PoxieCompanionController)a;
                FightBegin(self);
                self.TimeOfNextShot = self.NumCreaturesShotThisWave == 0 || self.TimeBetweenShots == 0
                    ? self.Level.TimeSeconds + self.RandRange(1f, 2f)
                    : self.Level.TimeSeconds + self.TimeBetweenShots + 1f;
            }

            /// <summary>Poxie stateFightWithHero.Tick: (trailing tick) and, while shots are left this wave (or the manager
            /// keeps shooting), shoot when the time has come (Timer → stateShootAtTarget), next check 3 s later.</summary>
            public override void Tick(Actor a, float dt)
            {
                var self = (PoxieCompanionController)a;
                self.TrailNode.Tick(a, dt);
                if (self.NumCreaturesShotThisWave < self.NumCreaturesToShootPerWave || (self.ccm as PoxieManager)?.bKeepShootingTillAllDestroyed == true)
                    if (self.Level.TimeSeconds >= self.TimeOfNextShot)
                    {
                        self.TimeOfNextShot = self.Level.TimeSeconds + 3f;
                        self.Timer();
                    }
            }
        }
    }
}
