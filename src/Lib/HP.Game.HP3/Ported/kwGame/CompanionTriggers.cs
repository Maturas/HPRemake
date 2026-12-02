using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.3 part 5: hand port of kwGame.CompanionTrigger (work/hp3/src/kwGame/CompanionTrigger.uc) — the level's party
    /// triggers: FollowMe / StopFollowingMe / WaitForMe, SwitchPlayerControlTo (the swap gates: SwitchHermione,
    /// SwitchRon, SwitchToHarry), WaitInCorral(WhileInsideTrigger), CheerInCorral, FightWithMe (combat: KWPawn
    /// TrailingCharFightWithHero). Plus the KWPawn helpers it calls (Add/DropTrailingCharBasedOnCutName, GetLeadChar,
    /// PlayerThrowCarryingActorGeneral — nothing is carried in HP3_Adv1Express: returns at once) and
    /// KWAIController.WaitInCorral(tag).
    /// </summary>
    public partial class CompanionTrigger
    {
        static bool EqI(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

        public virtual void SetHeroFollowParametersToDefault(KWAIController k)
        {
            if (k == null) return;
            var d = Hp3Game.Defaults<KWAIController>(k.GetType());
            k.bUseDistFromLeadCharForMovement = d.bUseDistFromLeadCharForMovement;
            k.TrailCharFollowRadius = d.TrailCharFollowRadius;
            k.Target2dTolerance = d.Target2dTolerance;
            k.Target2dToleranceDelta = d.Target2dToleranceDelta;
            k.LeadCharToleranceTowards = d.LeadCharToleranceTowards;
            k.TCWaitToMoveTimeOutMin = d.TCWaitToMoveTimeOutMin;
            k.TCWaitToMoveTimeOutMax = d.TCWaitToMoveTimeOutMax;
            k.MoveToLeadCharsSideTimer = d.MoveToLeadCharsSideTimer;
        }

        public virtual void ResetHeroFollowParameters(string comname)
        {
            if (FindCompanion(comname)?.Controller is KWAIController k) SetHeroFollowParametersToDefault(k);
        }

        public virtual void SetHeroFollowParameters(string comname)
        {
            if (!(FindCompanion(comname)?.Controller is KWAIController k)) return;
            if (HeroFollow_bSetToDefaults) { SetHeroFollowParametersToDefault(k); return; }
            if ((int)HeroFollow_UseDistFromLeadCharForMovement == 1) k.bUseDistFromLeadCharForMovement = false;
            else if ((int)HeroFollow_UseDistFromLeadCharForMovement == 2) k.bUseDistFromLeadCharForMovement = true;
            if (HeroFollow_TrailCharFollowRadius != 0f) k.TrailCharFollowRadius = HeroFollow_TrailCharFollowRadius;
            if (HeroFollow_Target2dTolerance != 0f) k.Target2dTolerance = HeroFollow_Target2dTolerance;
            if (HeroFollow_Target2dToleranceDelta != 0f) k.Target2dToleranceDelta = HeroFollow_Target2dToleranceDelta;
            if (HeroFollow_LeadCharToleranceTowards != 0f) k.LeadCharToleranceTowards = HeroFollow_LeadCharToleranceTowards;
            if (HeroFollow_TCWaitToMoveTimeOutMin != 0f) k.TCWaitToMoveTimeOutMin = HeroFollow_TCWaitToMoveTimeOutMin;
            if (HeroFollow_TCWaitToMoveTimeOutMax != 0f) k.TCWaitToMoveTimeOutMax = HeroFollow_TCWaitToMoveTimeOutMax;
            if (HeroFollow_MoveToLeadCharsSideTimer != 0f) k.MoveToLeadCharsSideTimer = HeroFollow_MoveToLeadCharsSideTimer;
        }

        /// <summary>CompanionTrigger.IsRelevant: inactive → no; TT_PlayerProximity (0) → the main player's KWPawn only;
        /// else Engine.Trigger's.</summary>
        public override bool IsRelevant(Actor Other)
        {
            if (!bInitiallyActive) return false;
            if ((int)TriggerType == 0) return Other is KWPawn k && k.bIsMainPlayer;
            return base.IsRelevant(Other);
        }

        /// <summary>CompanionTrigger.Activate: the main player hero (when a non-hero triggered it), not a trailing char;
        /// the action of ETriggerType, then Engine.Trigger.Activate (the Event).</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (!(Other is KWPawn))
            {
                KWPawn H = null;
                foreach (var h in AllActors<KWPawn>()) if (!h.bDeleteMe && h.bIsMainPlayer) { H = h; break; }
                if (H == null) return;
                Other = H;
            }
            var K = (KWPawn)Other;
            if (K.IsTrailingChar()) return;
            K.PlayerThrowCarryingActorGeneral(100f);
            switch (ETriggerType)
            {
                case enumCTType.Type_FollowMe: FollowMe(K); break;
                case enumCTType.Type_StopFollowingMe:
                case enumCTType.Type_WaitForMe: StopFollowingMe(K); break;
                case enumCTType.Type_FightWithMe: FightWithMe(K, ControllerTypeForCombat); break;
                case enumCTType.Type_SwitchPlayerControlTo: K.SwitchControlToPawn(CompanionName[0], null, fTimeToSwitch, HeroSwitch_PlayerLocation); break;
                case enumCTType.Type_WaitInCorral:
                case enumCTType.Type_WaitInCorralWhileInsideTrigger: WaitInCorral(K); break;
                case enumCTType.Type_CheerInCorral: CheerInCorral(); break;
            }
            base.Activate(Other, Instigator);
        }

        public override void Deactivate(Actor Other, Pawn Instigator)
        {
            if (!(Other is KWPawn k) || !k.bIsMainPlayer || k.IsTrailingChar()) return;
            if ((int)ETriggerType == 11) CheerInCorral_Deactivate(Other, Instigator);
            else if ((int)ETriggerType == 10) WaitInCorral_Deactivate(k, Instigator);
        }

        public virtual void CheerInCorral_Deactivate(Actor Other, Pawn Instigator)
        {
            foreach (var n in CompanionName)
            {
                var c = FindCompanion(n);
                if (c?.Controller != null && c.Controller.IsInState("stateCheerInCorral")) c.Controller.GotoState("stateFinishCheerInCorral");
            }
        }

        public virtual void WaitInCorral_Deactivate(KWPawn LeadChar, Pawn Instigator)
        {
            for (int i = 0; i < 2; i++)
                if (SavedCompanions[i] != null && SavedCompanions[i].KWAIController != null && SavedCompanions[i].KWAIController.IsWaitingInCorral())
                    LeadChar.AddTrailingChar(SavedCompanions[i]);
        }

        public virtual void FollowMe(KWPawn H)
        {
            for (int i = 0; i < 2; i++)
                if (!string.IsNullOrEmpty(CompanionName[i])) { SetHeroFollowParameters(CompanionName[i]); H.AddTrailingCharBasedOnCutName(CompanionName[i]); }
        }

        public virtual void StopFollowingMe(KWPawn H)
        {
            for (int i = 0; i < 2; i++)
                if (!string.IsNullOrEmpty(CompanionName[i])) { ResetHeroFollowParameters(CompanionName[i]); H.DropTrailingCharBasedOnCutName(CompanionName[i]); }
        }

        public virtual void FightWithMe(KWPawn H, string ControllerTypeForCombat)
        {
            for (int i = 0; i < 2; i++)
                if (!string.IsNullOrEmpty(CompanionName[i]))
                    H.TrailingCharFightWithHero("TrailingCharFightWithHero " + CompanionName[i] + " " + EnemyFocusCutname + " " + ControllerTypeForCombat, EnemyManagerTag);
        }

        /// <summary>CompanionTrigger.FindCompanion: the KWPawn labelled so (the last one of the iteration when none
        /// matches is None), never the PlayerHeroActor.</summary>
        public virtual KWPawn FindCompanion(string CompanionName)
        {
            if (string.IsNullOrEmpty(CompanionName)) return null;
            KWPawn h2 = null;
            foreach (var p in AllActors<KWPawn>()) if (EqI(p.Label, CompanionName)) { h2 = p; break; }
            if (h2 == Level.PlayerHeroActor) h2 = null;
            return h2;
        }

        public virtual void WaitInCorral(KWPawn lc)
        {
            if (TargetTag.IsNone) return;
            int i2 = 0;
            if (string.IsNullOrEmpty(CompanionName[0]) && string.IsNullOrEmpty(CompanionName[1]))
            {
                for (int i = 0; i < 2; i++) if (lc.TrailingChar[i] != null) SavedCompanions[i2++] = lc.TrailingChar[i];
            }
            else
                for (int i = 0; i < 2; i++) if (!string.IsNullOrEmpty(CompanionName[i])) SavedCompanions[i2++] = FindCompanion(CompanionName[i]);
            for (int i = 0; i < 2; i++)
                if (SavedCompanions[i]?.KWAIController != null)
                {
                    SavedCompanions[i].KWAIController.CheerTrigger = null;
                    SavedCompanions[i].KWAIController.WaitInCorral(TargetTag);
                }
        }

        public virtual void CheerInCorral()
        {
            if (!IsCheerTriggerActive()) return;
            for (int i = 0; i < 2; i++)
                if (!string.IsNullOrEmpty(CompanionName[i]))
                {
                    var c = FindCompanion(CompanionName[i]);
                    if (c?.KWAIController == null) return;
                    c.KWAIController.CheerTrigger = this;
                    c.KWAIController.WaitInCorral(TargetTag);
                }
        }

        public virtual bool IsCheerTriggerActive()
        {
            if (TargetTag.IsNone || EnemyTags.Count == 0) return false;
            foreach (var t in EnemyTags)
            {
                if (t.IsNone) continue;
                foreach (var e in AllActors<KWPawn>(t)) if (!e.bDeleteMe) return true;
            }
            return false;
        }
    }

    public partial class KWAIController
    {
        /// <summary>kwGame.KWAIController.WaitInCorral(tag): the corral tagged so → WaitInCorralActor.</summary>
        public virtual void WaitInCorral(Name CorralTag)
        {
            foreach (var cc in AllActors<CompanionCorral>(CorralTag)) { WaitInCorralActor(cc); return; }
        }
    }

    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.AddTrailingCharBasedOnCutName: the KWPawn labelled so trails this one (not itself).</summary>
        public virtual void AddTrailingCharBasedOnCutName(string inCutName)
        {
            if (string.IsNullOrEmpty(inCutName)) return;
            foreach (var tc in AllActors<KWPawn>())
                if (string.Equals(tc.Label, inCutName, StringComparison.OrdinalIgnoreCase))
                {
                    if (tc.Label == Label) return;
                    AddTrailingChar(tc);
                    return;
                }
        }

        /// <summary>kwGame.KWPawn.DropTrailingCharBasedOnCutName: drops the trailing char labelled so.</summary>
        public virtual void DropTrailingCharBasedOnCutName(string inCutName)
        {
            if (string.IsNullOrEmpty(inCutName)) return;
            for (int i = 0; i < 2; i++)
                if (TrailingChar[i] != null && string.Equals(TrailingChar[i].Label, inCutName, StringComparison.OrdinalIgnoreCase))
                {
                    DropTrailingChar(TrailingChar[i]);
                    return;
                }
        }

        /// <summary>Release the held cracker along the hero's aim, or forward at a supplied speed for a scripted release.</summary>
        public virtual void PlayerThrowCarryingActorGeneral(float Speed)
        {
            if (aHolding == null) return;
            if (aHolding is not HGame.WizardCracker cracker)
            {
                Unported.Call("kwGame.KWPawn.PlayerThrowCarryingActorGeneral(holding)");
                return;
            }
            DropCarryingActor();
            if (cracker.bDeleteMe) return;
            var forward = (Controller as KWHeroController)?.Camera?.vForward ?? Rotation.Vector();
            cracker.Velocity = Speed > 0f ? Rotation.Vector() * Speed : (forward + new Vector(0f, 0f, 0.5f)).SafeNormal() * fThrowVelocity;
            cracker.OnEvent("thrown");
        }

        /// <summary>kwGame.KWPawn.GetLeadChar: itself when leading, else its AI controller's LeadChar.</summary>
        public virtual KWPawn GetLeadChar()
        {
            if (IsLeadChar()) return this;
            return KWAIController?.LeadChar;
        }
    }
}
