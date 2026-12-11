using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// H3.3 part 5: companions cast with the lead char at a CompanionSpellTrigger (0110 lock box: Ron + Harry + Hermione
    /// open it together). Hand ports of HGame.HPAIController (work/hp3/src/HGame/HPAIController.uc: the lead-char
    /// notifications, LeadCharCursorLockedOnCompanionSpellTrigger, OnHandleSpell) and HGame.HPCompanionController
    /// (HPCompanionController.uc: the 0.25 s cursor-lock check, the stateCOCST* casting states) and
    /// HGame.CompanionSpellTrigger (all participants within 1.5 s).
    /// The stateCOCST family extends KWAIController.stateTrailLeadChar (another class's state, which the scaffold does
    /// not model): its unoverridden functions (Tick, TickTCMovement, SetTCYaw, EndState …) are delegated to that node here.
    /// Not ported: gestures (SpellCursor.AddGesture/RemoveGesture are presentation), stateCOCSTMoveToLoc's cast points
    /// (no state enters it).
    /// </summary>
    public partial class HPAIController
    {
        public virtual void Global_OnLeadCharStartAiming() { }
        public virtual void Global_OnLeadCharStopAiming() { }
        public virtual void Global_OnLeadCharCast() { }
        public virtual void Global_OnLeadCharCursorLock(bool bLocked, Actor aLockTarget) { }

        /// <summary>HPAIController.LeadCharCursorLockedOnCompanionSpellTrigger: the lead char's spell cursor target when it
        /// is a CompanionSpellTrigger and the lead char is aiming or casting.</summary>
        public virtual Actor LeadCharCursorLockedOnCompanionSpellTrigger()
        {
            if (LeadChar?.Controller is HPHeroController hc && hc.Cursor != null && hc.Cursor.aCurrentTarget is CompanionSpellTrigger
                && LeadChar is HPCharacter c && c.IsAimingOrCasting())
                return hc.Cursor.aCurrentTarget;
            return null;
        }

        public virtual bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
            => HPPawn != null && HPPawn.OnHandleSpell(spell, vHitLocation, castedBy);

        /// <summary>The KWAIController.stateTrailLeadChar node of this class (the cross-class state the COCST states extend).</summary>
        internal KWAIControllerState TrailNode => (KWAIControllerState)ClassStates.For(GetType()).Find("stateTrailLeadChar");
    }

    public partial class HPCompanionController
    {
        /// <summary>HPCompanionController.Tick: Super; every 0.25 s while trailing, OnLeadCharCursorLock(whether the lead
        /// char's cursor is on a CompanionSpellTrigger, that trigger).</summary>
        public override void Global_Tick(float dtime)
        {
            base.Global_Tick(dtime);
            if (IsTrailingChar() && Level.TimeSeconds - LastLeadCharCheckTime > 0.25f)
            {
                LastLeadCharCheckTime = Level.TimeSeconds;
                var t = LeadCharCursorLockedOnCompanionSpellTrigger();
                OnLeadCharCursorLock(t != null, t);
            }
        }

        /// <summary>HPCompanionController.OnLeadCharCursorLock: locked → relocate when outside the follow radius; inside it,
        /// cast at the target (stateCOCSTStart).</summary>
        public override void Global_OnLeadCharCursorLock(bool bLocked, Actor aLockTarget)
        {
            if (!bLocked) return;
            if (OutsideTCFollowRadius()) RelocateLostTC(true);
            if (InsideTCFollowRadius())
            {
                aCompanionCastTarget = aLockTarget;
                GotoState("stateCOCSTStart");
            }
        }

        public override void OnStopTrailingLeadChar()
        {
            base.OnStopTrailingLeadChar();
            (Pawn as HPCharacter)?.StopCasting();
        }

        /// <summary>HPCompanionController.SetTCYaw (global): only a debug log in the original (the states define it).</summary>
        public override void Global_SetTCYaw() { }

        public virtual bool Global_SpellIsOnTheWay(Actor Target)
            => Level.TimeSeconds - TimeOfLastCompanionCast < 1.333f && LastCastedCompanionSpell != null
               && (Pawn as HPCharacter)?.Wand?.LastCastedSpell != null && ((HPCharacter)Pawn).Wand.LastCastedSpell.TargetActor == Target;

        // ---- stateCOCST (extends stateTrailLeadChar): shared bodies

        static void CocstBegin(HPCompanionController self)
        {
            if (self.LeadChar == null) return;
            self.vOffsetToStandWhileCast = Normal(self.Pawn.Location - self.LeadChar.Location) * self.RandRange(70f, 100f);
            self.TCMoveToTargetLocTimer = 1f;
            self.TCWaitToMoveTimer = 0f;
        }

        static float CocstSleepTime(HPCompanionController self)
        {
            float A = 0.4f, B = 0.5f;
            if (self.iWhichTrailingChar == 0) { A += 0.3f; B += 0.3f; }
            float t = 1f;
            if (self.aCompanionCastTarget?.Owner is HPPawn hp) t = hp.CompanionsCastOnMeSpeedMag;
            return self.RandRange(A / t, B / t);
        }

        static Vector CocstTarget(HPCompanionController self) => (self.LeadChar?.Location ?? self.Pawn.Location) + self.vOffsetToStandWhileCast;

        public partial class stateCOCST
        {
            public override void BeginState(Actor a) => CocstBegin((HPCompanionController)a);
            public override void EndState(Actor a) => ((HPCompanionController)a).TrailNode.EndState(a);
            public override void Tick(Actor a, float dt) => ((HPCompanionController)a).TrailNode.Tick(a, dt);
            public override void TickTCMovement(KWAIController self, float dt) => ((HPCompanionController)self).TrailNode.TickTCMovement(self, dt);
            public override void SetTCYaw(KWAIController self) => ((HPCompanionController)self).TrailNode.SetTCYaw(self);
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget)
            {
                var s = (HPCompanionController)self;
                if (bLocked && aLockTarget != s.aCompanionCastTarget || !bLocked) s.GotoState("stateTrailLeadChar");
            }
            public override void NotifyOnEvent(KWAIController self, Name E) { self.Global_NotifyOnEvent(E); if (E == "StoppedCasting") self.GotoState("stateTrailLeadChar"); }
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override void NotifyOnStoppedAccelerating(KWAIController self) { }
            public override Vector ModifyTCTarget(KWAIController self, Vector v1, Vector v2, ref int bPerformTraces) => CocstTarget((HPCompanionController)self);
            public override float GetSleepTime(HPCompanionController self) => CocstSleepTime(self);
        }

        public partial class stateCOCSTStart
        {
            public override void BeginState(Actor a) => CocstBegin((HPCompanionController)a);
            public override void EndState(Actor a) => ((HPCompanionController)a).TrailNode.EndState(a);
            public override void Tick(Actor a, float dt) => ((HPCompanionController)a).TrailNode.Tick(a, dt);
            public override void TickTCMovement(KWAIController self, float dt) => ((HPCompanionController)self).TrailNode.TickTCMovement(self, dt);
            public override void SetTCYaw(KWAIController self) => ((HPCompanionController)self).TrailNode.SetTCYaw(self);
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget)
            {
                var s = (HPCompanionController)self;
                if (bLocked && aLockTarget != s.aCompanionCastTarget || !bLocked) s.GotoState("stateTrailLeadChar");
            }
            public override void NotifyOnEvent(KWAIController self, Name E) { self.Global_NotifyOnEvent(E); if (E == "StoppedCasting") self.GotoState("stateTrailLeadChar"); }
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override void NotifyOnStoppedAccelerating(KWAIController self) { }
            public override Vector ModifyTCTarget(KWAIController self, Vector v1, Vector v2, ref int bPerformTraces) => CocstTarget((HPCompanionController)self);
            public override float GetSleepTime(HPCompanionController self) => CocstSleepTime(self);

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (HPCompanionController)a;
                if (pc == 0) { self.Sleep(self.GetSleepTime()); return 1; }
                if (pc == 1) { self.GotoState("stateCOCSTCast"); }
                return Stop;
            }
        }

        public partial class stateCOCSTCast
        {
            /// <summary>FB1126 T19: each companion joining the cast adds a spell gesture to the leader's cursor (three
            /// gestures circle the target); leaving removes one.</summary>
            public override void BeginState(Actor a)
            {
                var s = (HPCompanionController)a;
                s.bLeadCharCasted = false;
                ((s.LeadChar?.Controller as HPHeroController)?.Cursor as SpellCursor)?.AddGesture();
            }
            public override void EndState(Actor a)
            {
                var s = (HPCompanionController)a;
                s.TrailNode.EndState(a);
                (Hp3Game.GetHeroController(s.XLevel)?.Cursor as SpellCursor)?.RemoveGesture();
            }
            public override void Tick(Actor a, float dt) => ((HPCompanionController)a).TrailNode.Tick(a, dt);
            public override void TickTCMovement(KWAIController self, float dt) => ((HPCompanionController)self).TrailNode.TickTCMovement(self, dt);
            public override void SetTCYaw(KWAIController self) { var s = (HPCompanionController)self; if (s.aCompanionCastTarget != null) s.TurnToActor(s.aCompanionCastTarget); }
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget)
            {
                var s = (HPCompanionController)self;
                if (s.bLeadCharCasted) return;
                if (bLocked && aLockTarget != s.aCompanionCastTarget || !bLocked)
                {
                    (s.Pawn as HPCharacter)?.StopCasting();
                    s.GotoState("stateTrailLeadChar");
                }
            }
            public override void NotifyOnEvent(KWAIController self, Name E) { self.Global_NotifyOnEvent(E); if (E == "StoppedCasting") self.GotoState("stateTrailLeadChar"); }
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) { }
            public override void NotifyOnStoppedAccelerating(KWAIController self) { }
            public override Vector ModifyTCTarget(KWAIController self, Vector v1, Vector v2, ref int bPerformTraces) => CocstTarget((HPCompanionController)self);
            public override bool SpellIsOnTheWay(HPCompanionController self, Actor Target) => true;
            public override void OnLeadCharCast(HPAIController self)
            {
                var s = (HPCompanionController)self;
                s.bLeadCharCasted = true;
                s.GotoState("stateCOCSTCast", "LeadCharCasted");
            }
            public override float GetSleepTime(HPCompanionController self) => CocstSleepTime(self) * 0.333f;

            // Labels: Begin 0, LoopWait 1, LeadCharCasted 2; resume points ≥ 100.
            static readonly string[] _labels = { "Begin", "LoopWait", "LeadCharCasted" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (HPCompanionController)a;
                var ch = self.Pawn as HPCharacter;
                switch (pc)
                {
                    case 0:
                        ch?.StartCasting(self.aCompanionCastTarget?.vulnerableToClass);
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 100;
                    case 100:
                        if (ch == null || !ch.IsAimingOrCasting()) { self.GotoState("stateTrailLeadChar"); return Stop; }
                        goto case 1;
                    case 2:
                        self.Sleep(self.GetSleepTime());
                        return 101;
                    case 101:
                        if (ch == null || !ch.IsAimingOrCasting()) { self.GotoState("stateTrailLeadChar"); return Stop; }
                        ch.castSpell(self.aCompanionCastTarget, Vector.Zero, self.aCompanionCastTarget?.vulnerableToClass);
                        self.TimeOfLastCompanionCast = self.Level.TimeSeconds;
                        self.LastCastedCompanionSpell = ch.Wand?.LastCastedSpell;
                        self.Sleep(1f);
                        return 102;
                    case 102:
                        self.GotoState("stateCOCSTCastFinished");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateCOCSTCastFinished
        {
            public override void EndState(Actor a) => ((HPCompanionController)a).TrailNode.EndState(a);
            public override void Tick(Actor a, float dt) => ((HPCompanionController)a).TrailNode.Tick(a, dt);
            public override void TickTCMovement(KWAIController self, float dt) => ((HPCompanionController)self).TrailNode.TickTCMovement(self, dt);
            public override bool SpellIsOnTheWay(HPCompanionController self, Actor Target) => true;
            public override void SetTCYaw(KWAIController self) { var s = (HPCompanionController)self; if (s.aCompanionCastTarget != null) s.TurnToActor(s.aCompanionCastTarget); }
            public override void OnLeadCharCursorLock(HPAIController self, bool bLocked, Actor aLockTarget) => ((HPCompanionController)self).Global_OnLeadCharCursorLock(bLocked, aLockTarget);
            public override Vector ModifyTCTarget(KWAIController self, Vector v1, Vector v2, ref int bPerformTraces) => CocstTarget((HPCompanionController)self);

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (HPCompanionController)a;
                if (pc == 0) { self.Sleep(self.iWhichTrailingChar == 0 ? self.RandRange(2f, 2.5f) : self.RandRange(2.5f, 3f)); return 1; }
                if (pc == 1) self.GotoState("stateTrailLeadChar");
                return Stop;
            }
        }
    }

    public partial class CompanionSpellTrigger
    {
        /// <summary>FB1126 T19 co-op rule (not the original): the time (+1) each player slot's hero last cast at this trigger.</summary>
        public float[] CoopCastTime = new float[4];

        static bool EqI(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

        public override void Global_PostBeginPlay() { base.Global_PostBeginPlay(); Validate(); }
        public virtual void Validate() { }

        /// <summary>CompanionSpellTrigger.ProcessTrigger: active, re-trigger delay, Activate with the toucher's
        /// Instigator (no bTriggerOnceOnly handling here: Activate does it once everyone cast).</summary>
        public override void ProcessTrigger(Actor Other, Pawn Instigator)
        {
            if (!bInitiallyActive) return;
            if (ReTriggerDelay > 0f && HandleReTriggerDelay(Other)) return;
            Activate(Other, Other.Instigator);
        }

        /// <summary>CompanionSpellTrigger.HandleReTriggerDelay: only for the same spell twice.</summary>
        public override bool HandleReTriggerDelay(Actor Other)
        {
            if (Other == LastValidTouchingActor) return base.HandleReTriggerDelay(Other);
            LastValidTouchingActor = Other;
            return false;
        }

        /// <summary>
        /// CompanionSpellTrigger.Activate: note the time of the caster (a labelled companion, or the main player); when
        /// the main player and every required companion hit within 1.5 s, SpellTrigger's Activate (the Event) and
        /// bTriggerOnceOnly; otherwise an HPPawn owner hears SpellTriggerTookSingleHit.
        /// </summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            var hero = Level.PlayerHeroActor as KWPawn;
            bool noLabels = string.IsNullOrEmpty(CompanionLabel[0]) && string.IsNullOrEmpty(CompanionLabel[1]);
            if (noLabels)
            {
                if (Instigator is KWPawn ik && ik.IsTrailingChar() && ik.KWAIController != null)
                    CompanionActivateTime[ik.KWAIController.iWhichTrailingChar] = Level.TimeSeconds;
            }
            else
                for (int i = 0; i < 2; i++)
                    if (!string.IsNullOrEmpty(CompanionLabel[i]) && Instigator != null && EqI(Instigator.Label, CompanionLabel[i]))
                        CompanionActivateTime[i] = Level.TimeSeconds;
            if (Instigator is KWPawn mk && mk.bIsMainPlayer) MainPlayerActivateTime = Level.TimeSeconds;
            float now = Level.TimeSeconds;
            // FB1126 T19, co-op rule (H3D1, not the original): with several players every player's hero must have cast
            // within the same 1.5 s window (a player-controlled companion has no AI controller to be counted above).
            if (Instigator?.Controller is PlayerController ipc && ipc.PlayerIndex >= 0 && ipc.PlayerIndex < CoopCastTime.Length)
                CoopCastTime[ipc.PlayerIndex] = now + 1f;   // stored +1 so that 0 means "never"
            bool coopOk = true;
            int players = 0;
            foreach (var pc in AllActors<PlayerController>())
            {
                if (pc.bDeleteMe || pc.Pawn == null || pc.PlayerIndex < 0 || pc.PlayerIndex >= CoopCastTime.Length) continue;
                players++;
                if (CoopCastTime[pc.PlayerIndex] == 0f || now - (CoopCastTime[pc.PlayerIndex] - 1f) >= 1.5f) coopOk = false;
            }
            if (players < 2) coopOk = true;

            bool TrailingCompanionReady(int index)
            {
                var follower = hero.TrailingChar[index];
                // Claimed companions satisfy the party cast check above through their own player input.
                return follower == null || now - CompanionActivateTime[index] < 1.5f
                    || (players > 1 && follower.Controller is PlayerController controller
                        && controller.Pawn == follower && (uint)controller.PlayerIndex < (uint)CoopCastTime.Length);
            }

            bool companionsReady = noLabels
                ? hero != null && (hero.IsLeadChar() || players > 1) && TrailingCompanionReady(0) && TrailingCompanionReady(1)
                : (string.IsNullOrEmpty(CompanionLabel[0]) || now - CompanionActivateTime[0] < 1.5f)
                    && (string.IsNullOrEmpty(CompanionLabel[1]) || now - CompanionActivateTime[1] < 1.5f);
            if (companionsReady && now - MainPlayerActivateTime < 1.5f && coopOk)
            {
                base.Activate(Other, Instigator);
                if (bTriggerOnceOnly) { bInitiallyActive = false; SetCollision(false, bBlockActors, bBlockPlayers); }
                else if (RepeatTriggerTime > 0f) SetTimer(RepeatTriggerTime, false);
            }
            else if (Owner is HPPawn hp)
            {
                bool onWay = false;
                if (bDontSendSingleHitEventIfCompanionSpellsOnWay && hero != null)
                    for (int i = 0; i < 2; i++)
                        if (hero.TrailingChar[i]?.KWAIController is HPCompanionController cc && cc.SpellIsOnTheWay(this)) onWay = true;
                if (!onWay) hp.OnEvent("SpellTriggerTookSingleHit");
            }
        }
    }
}
