using System;
using System.Collections.Generic;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.CardLockTrigger (H2.4): Harry's touch (NormalTrigger.Activate) opens the silver-card locks he
    /// holds one after the other — each lock's event, half its wait time, the lock item cleared, the other half — with
    /// the lock HUD group shown permanently meanwhile.
    /// </summary>
    public partial class CardLockTrigger
    {
        /// <summary>hgame.CardLockTrigger.NormalTrigger.Activate: Trigger's, then (Harry only) SendLockMessages.</summary>
        public override void Activate(Actor Other, Pawn EventInstigator)
        {
            base.Activate(Other, EventInstigator);
            if (!IsInState("NormalTrigger")) return;   // the override is NormalTrigger's
            if (Other != Level.PlayerHarryActor) return;
            GotoState("SendLockMessages");
        }

        /// <summary>state SendLockMessages.</summary>
        public partial class SendLockMessages
        {
            public override void BeginState(Actor a)
            {
                var self = (CardLockTrigger)a;
                var ms = ((harry)self.Level.PlayerHarryActor).managerStatus;
                self.sgLocks = (StatusGroupLocks)ms.GetStatusGroup(typeof(StatusGroupLocks));
                self.siLock1 = (StatusItemLock1)self.sgLocks.GetStatusItem(typeof(StatusItemLock1));
                self.siLock2 = (StatusItemLock2)self.sgLocks.GetStatusItem(typeof(StatusItemLock2));
                self.siLock3 = (StatusItemLock3)self.sgLocks.GetStatusItem(typeof(StatusItemLock3));
                self.siLock4 = (StatusItemLock4)self.sgLocks.GetStatusItem(typeof(StatusItemLock4));
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (CardLockTrigger)a;
                switch (pc)
                {
                    case 0:
                        self.sgLocks.SetEffectTypeToPermanent();
                        self.sgLocks.SetCutSceneRenderMode(true);
                        goto case 10;
                    // lock 1
                    case 10:
                        if (self.siLock1.nCount < 1) goto case 20;
                        self.TriggerEvent(self.nameLock1Event, null, null);
                        self.nameLock1Event = Name.None;
                        self.Sleep(self.fLock1WaitTime / 2.0f);
                        return 11;
                    case 11: self.siLock1.SetCount(0); self.Sleep(self.fLock1WaitTime / 2.0f); return 20;
                    // lock 2
                    case 20:
                        if (self.siLock2.nCount < 1) goto case 30;
                        self.TriggerEvent(self.nameLock2Event, null, null);
                        self.nameLock2Event = Name.None;
                        self.Sleep(self.fLock2WaitTime / 2.0f);
                        return 21;
                    case 21: self.siLock2.SetCount(0); self.Sleep(self.fLock2WaitTime / 2.0f); return 30;
                    // lock 3
                    case 30:
                        if (self.siLock3.nCount < 1) goto case 40;
                        self.TriggerEvent(self.nameLock3Event, null, null);
                        self.nameLock3Event = Name.None;
                        self.Sleep(self.fLock3WaitTime / 2.0f);
                        return 31;
                    case 31: self.siLock3.SetCount(0); self.Sleep(self.fLock3WaitTime / 2.0f); return 40;
                    // lock 4 (no second half)
                    case 40:
                        if (self.siLock4.nCount < 1) goto case 50;
                        self.TriggerEvent(self.nameLock4Event, null, null);
                        self.nameLock4Event = Name.None;
                        self.Sleep(self.fLock4WaitTime / 2.0f);
                        return 41;
                    case 41: self.siLock4.SetCount(0); goto case 50;
                    case 50:
                        self.sgLocks.SetCutSceneRenderModeToNormal();
                        self.sgLocks.SetCutSceneRenderModeToNormal();
                        self.GotoState("NormalTrigger");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class StatusGroup
    {
        /// <summary>hgame.StatusGroup.SetEffectTypeToPermanent: shown until set back.</summary>
        public virtual void SetEffectTypeToPermanent()
        {
            CurrEffectType = EEffectType.ET_Permanent;
            SetTimer(0f, false);
            GotoState("Hold");
        }

        public virtual void SetEffectTypeToNormal()
        {
            CurrEffectType = GameEffectType;
            GotoState("Idle");
        }

        public virtual void SetCutSceneRenderModeToNormal() => bCurrRenderInCutScene = bNormallyRenderInCutScene;
        public virtual void SetCutSceneRenderMode(bool bRenderInCutScenes) => bCurrRenderInCutScene = bRenderInCutScenes;
    }

    public partial class StatusItemWizardCards
    {
        static Dictionary<int, Type> _cardById;

        /// <summary>
        /// hgame.StatusItemWizardCards.GetCardClassFromId: the original is a switch of the 101 card ids to their classes;
        /// the same table is read here from the classes' default Id (each WC* class has a unique one), then
        /// VerifyCardClass as the original.
        /// </summary>
        public virtual Type GetCardClassFromId(int nCardId)
        {
            if (_cardById == null)
            {
                var d = new Dictionary<int, Type>();
                foreach (var t in typeof(WizardCardIcon).Assembly.GetTypes())
                    if (!t.IsAbstract && typeof(WizardCardIcon).IsAssignableFrom(t) && t.Name.StartsWith("WC", StringComparison.Ordinal))
                    {
                        var def = (WizardCardIcon)Activator.CreateInstance(t);
                        if (def.Id != 0 && !d.ContainsKey(def.Id)) d[def.Id] = t;
                    }
                _cardById = d;
            }
            _cardById.TryGetValue(nCardId, out var cls);
            return VerifyCardClass(nCardId, cls) ? cls : null;
        }

        /// <summary>hgame.StatusItemWizardCards.VerifyCardClass.</summary>
        public virtual bool VerifyCardClass(int nCardId, Type classWC) =>
            classWC != null && typeof(WizardCardIcon).IsAssignableFrom(classWC) && ((WizardCardIcon)Activator.CreateInstance(classWC)).Id == nCardId;

        /// <summary>hgame.StatusItemWizardCards.SetCardData.</summary>
        public virtual void SetCardData(int nIdx, int nId, int nOwner)
        {
            WizardCards[nIdx].nId = nId;
            WizardCards[nIdx].Owner = (ECardOwner)nOwner;
            UpdateCount();
        }
    }

    /// <summary>Hand port of hgame.StatusItemSilverCards: the 10th/20th/30th/40th silver card gives lock 1/2/3/4.</summary>
    public partial class StatusItemSilverCards
    {
        public override void UpdateCount()
        {
            int old = nCount;
            base.UpdateCount();
            if (old == nCount) return;
            Type lockItem = nCount == 10 ? typeof(StatusItemLock1) : nCount == 20 ? typeof(StatusItemLock2)
                : nCount == 30 ? typeof(StatusItemLock3) : nCount == 40 ? typeof(StatusItemLock4) : null;
            if (lockItem != null) sgParent.smParent.GetStatusGroup(typeof(StatusGroupLocks)).IncrementCount(lockItem, 1);
        }
    }

    public partial class StatusManager
    {
        /// <summary>hgame.StatusManager.GiveCardToHarry.</summary>
        public virtual void GiveCardToHarry(int nCardId) => GiveCard(nCardId, true);

        /// <summary>hgame.StatusManager.GiveCardToVendors.</summary>
        public virtual void GiveCardToVendors(int nCardId) => GiveCard(nCardId, false);

        StatusItemWizardCards CardItem(Type t) => (StatusItemWizardCards)GetStatusItem(typeof(StatusGroupWizardCards), t);

        /// <summary>hgame.StatusManager.GiveCard: the card's kind decides the item; owner Harry (1) or vendors (2).</summary>
        public virtual void GiveCard(int nCardId, bool bHarry)
        {
            var cls = CardItem(typeof(StatusItemBronzeCards)).GetCardClassFromId(nCardId);
            if (cls == null) return;
            StatusItemWizardCards si = null;
            if (typeof(BronzeCards).IsAssignableFrom(cls)) si = CardItem(typeof(StatusItemBronzeCards));
            else if (typeof(SilverCards).IsAssignableFrom(cls)) si = CardItem(typeof(StatusItemSilverCards));
            else if (typeof(Goldcards).IsAssignableFrom(cls)) si = CardItem(typeof(StatusItemGoldCards));
            si?.SetCardOwner(nCardId, bHarry ? StatusItemWizardCards.ECardOwner.CardOwner_Harry : StatusItemWizardCards.ECardOwner.CardOwner_Vendor);
        }

        /// <summary>hgame.StatusManager.GiveAllCardsToHarry (debug console command; the golden recordings use it): every
        /// card but Potter's by kind, Potter's gold card last, all four silver-card locks.</summary>
        public virtual void GiveAllCardsToHarry()
        {
            var b = CardItem(typeof(StatusItemBronzeCards));
            var s = CardItem(typeof(StatusItemSilverCards));
            var g = CardItem(typeof(StatusItemGoldCards));
            for (int i = 1; i <= nTOTAL_WIZARD_CARDS; i++)
            {
                var cls = b.GetCardClassFromId(i);
                if (cls == typeof(WCPotter) || cls == null) continue;
                if (typeof(BronzeCards).IsAssignableFrom(cls)) b.SetCardOwner(i, StatusItemWizardCards.ECardOwner.CardOwner_Harry);
                else if (typeof(SilverCards).IsAssignableFrom(cls)) s.SetCardOwner(i, StatusItemWizardCards.ECardOwner.CardOwner_Harry);
                else if (typeof(Goldcards).IsAssignableFrom(cls)) g.SetCardOwner(i, StatusItemWizardCards.ECardOwner.CardOwner_Harry);
            }
            g.SetCardOwner(new WCPotter().Id, StatusItemWizardCards.ECardOwner.CardOwner_Harry);
            GetStatusItem(typeof(StatusGroupLocks), typeof(StatusItemLock1)).SetCount(1);
            GetStatusItem(typeof(StatusGroupLocks), typeof(StatusItemLock2)).SetCount(1);
            GetStatusItem(typeof(StatusGroupLocks), typeof(StatusItemLock3)).SetCount(1);
            GetStatusItem(typeof(StatusGroupLocks), typeof(StatusItemLock4)).SetCount(1);
        }
    }
}
