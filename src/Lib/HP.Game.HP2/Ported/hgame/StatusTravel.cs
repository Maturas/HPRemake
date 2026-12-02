using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// H2.4: Harry's HUD counters across levels. The StatusManager and its items are level actors; before a level change
    /// harry.PreClientTravel copies them into his <c>travel</c> arrays (StatusSave[30], Bronze/Silver/GoldCardSave,
    /// nLastCardTypeSave) and the next level's Harry copies them back (PostBeginPlay and TravelPostAccept).
    /// </summary>
    public partial class harry
    {
        /// <summary>
        /// hgame.harry.PreClientTravel: PreviousLevelName = the current level's name up to the first '.' (unless a save is
        /// queued), the items that do not travel cleared (bTravelStatus false: the challenge stars), the counters copied to
        /// the travel arrays, a Harry killed in this level arrives with at least iMinHealthAfterDeath. The log lines are not
        /// kept. Not the original (approximation): Level.LevelEnterText is the URL the level was loaded by ("transition.unr",
        /// "EntryHall_Hub.unr"); the world's package name is used — it differs only in case, and every reader compares with ~=.
        /// </summary>
        public virtual void PreClientTravel()
        {
            string enter = XLevel?.LevelId ?? "";
            int ti = InStr(enter, ".");
            string ts = ti == -1 ? enter : Left(enter, ti);
            if (!bQueuedToSaveGame) PreviousLevelName = ts;
            ClearNonTravelStatus();
            CopyAllStatusFromManagerToHarry();
            if (bHarryKilled && GetHealthCount() < iMinHealthAfterDeath) SetHealth(iMinHealthAfterDeath);
            bHarryKilled = false;
        }

        /// <summary>hgame.harry.PreSaveGame: no previous level in a save, normal speed (SloMo 1), counters to the travel arrays.</summary>
        public override void Global_PreSaveGame()
        {
            PreviousLevelName = "";
            CopyAllStatusFromManagerToHarry();
        }

        /// <summary>hgame.harry.PostSaveGame: the loading screen off (presentation flag).</summary>
        public override void Global_PostSaveGame() => bShowLoadingScreen = false;

        public virtual void CopyAllStatusFromHarryToManager()
        {
            CopyGenericStatusFromHarryToManager();
            CopyCardCardStatusFromHarryToManager();
        }

        /// <summary>hgame.harry.CopyGenericStatusFromHarryToManager: each saved (group, item) up to the first empty entry →
        /// the manager's item (created if missing): count, potential, maximum.</summary>
        public virtual void CopyGenericStatusFromHarryToManager()
        {
            for (int i = 0; i < 30; i++)
            {
                if (StatusSave[i].classGroup == null) break;
                var si = managerStatus.GetStatusItem(StatusSave[i].classGroup, StatusSave[i].classItem);
                si.nCount = StatusSave[i].nCount;
                si.nCurrCountPotential = StatusSave[i].nPotential;
                si.nMaxCount = StatusSave[i].nMaxCount;
            }
        }

        /// <summary>hgame.harry.CopyCardCardStatusFromHarryToManager: the three card tables and the last card kind.</summary>
        public virtual void CopyCardCardStatusFromHarryToManager()
        {
            var sg = (StatusGroupWizardCards)managerStatus.GetStatusGroup(typeof(StatusGroupWizardCards));
            var si = (StatusItemWizardCards)sg.GetStatusItem(typeof(StatusItemBronzeCards));
            for (int i = 0; i < 50; i++) si.SetCardData(i, BronzeCardSave[i].nCardId, BronzeCardSave[i].nCardOwner);
            si = (StatusItemWizardCards)sg.GetStatusItem(typeof(StatusItemSilverCards));
            for (int i = 0; i < 40; i++) si.SetCardData(i, SilverCardSave[i].nCardId, SilverCardSave[i].nCardOwner);
            si = (StatusItemWizardCards)sg.GetStatusItem(typeof(StatusItemGoldCards));
            for (int i = 0; i < 11; i++) si.SetCardData(i, GoldCardSave[i].nCardId, GoldCardSave[i].nCardOwner);
            sg.SetLastObtainedCardTypeAsInt(nLastCardTypeSave);
        }

        public virtual void CopyAllStatusFromManagerToHarry()
        {
            CopyGenericStatusFromManagerToHarry();
            CopyCardStatusFromManagerToHarry();
        }

        /// <summary>hgame.harry.CopyGenericStatusFromManagerToHarry: every item of every group in list order (at most 30; the
        /// overflow is an error message), the rest of the array cleared.</summary>
        public virtual void CopyGenericStatusFromManagerToHarry()
        {
            int n = 0;
            for (var sg = managerStatus.sgList; sg != null; sg = sg.sgNext)
            {
                for (var si = sg.siList; si != null; si = si.siNext)
                {
                    if (n >= 30) break;   // ClientMessage (error text) only
                    StatusSave[n].classGroup = sg.GetType();
                    StatusSave[n].classItem = si.GetType();
                    StatusSave[n].nPotential = si.nCurrCountPotential;
                    StatusSave[n].nCount = si.nCount;
                    StatusSave[n].nMaxCount = si.nMaxCount;
                    n++;
                }
            }
            for (; n < 30; n++) StatusSave[n] = default;
        }

        /// <summary>hgame.harry.CopyCardStatusFromManagerToHarry: the level's vendor cards assigned first, then the tables.</summary>
        public virtual void CopyCardStatusFromManagerToHarry()
        {
            var sg = (StatusGroupWizardCards)managerStatus.GetStatusGroup(typeof(StatusGroupWizardCards));
            sg.AssignVendorCards();
            int id = 0, owner = 0;
            var si = (StatusItemWizardCards)sg.GetStatusItem(typeof(StatusItemBronzeCards));
            for (int i = 0; i < 50; i++) { si.GetCardData(i, ref id, ref owner); BronzeCardSave[i].nCardId = id; BronzeCardSave[i].nCardOwner = owner; }
            si = (StatusItemWizardCards)sg.GetStatusItem(typeof(StatusItemSilverCards));
            for (int i = 0; i < 40; i++) { si.GetCardData(i, ref id, ref owner); SilverCardSave[i].nCardId = id; SilverCardSave[i].nCardOwner = owner; }
            si = (StatusItemWizardCards)sg.GetStatusItem(typeof(StatusItemGoldCards));
            for (int i = 0; i < 11; i++) { si.GetCardData(i, ref id, ref owner); GoldCardSave[i].nCardId = id; GoldCardSave[i].nCardOwner = owner; }
            nLastCardTypeSave = sg.GetLastObtainedCardTypeAsInt();
        }

        /// <summary>hgame.harry.ClearNonTravelStatus: items with bTravelStatus false back to 0 (count, maximum, potential).</summary>
        public virtual void ClearNonTravelStatus()
        {
            for (var sg = managerStatus.sgList; sg != null; sg = sg.sgNext)
                for (var si = sg.siList; si != null; si = si.siNext)
                    if (!si.bTravelStatus) { si.nCount = 0; si.nMaxCount = 0; si.nCurrCountPotential = 0; }
        }
    }

    /// <summary>Hand port of hgame.StatusGroupWizardCards (vendor side, H2.4).</summary>
    public partial class StatusGroupWizardCards
    {
        StatusItemWizardCards CardItemFor(Type cls)
        {
            if (typeof(BronzeCards).IsAssignableFrom(cls)) return (StatusItemWizardCards)GetStatusItem(typeof(StatusItemBronzeCards));
            if (typeof(SilverCards).IsAssignableFrom(cls)) return (StatusItemWizardCards)GetStatusItem(typeof(StatusItemSilverCards));
            if (typeof(Goldcards).IsAssignableFrom(cls)) return (StatusItemWizardCards)GetStatusItem(typeof(StatusItemGoldCards));
            return null;
        }

        /// <summary>hgame.StatusGroupWizardCards.AssignAllSilverToVendors (GState 180 on): every silver card id Harry does not
        /// own goes to the vendors.</summary>
        public virtual void AssignAllSilverToVendors()
        {
            var si = (StatusItemWizardCards)GetStatusItem(typeof(StatusItemSilverCards));
            for (int id = 0; id < 101; id++)
            {
                var cls = si.GetCardClassFromId(id);
                if (cls != null && typeof(SilverCards).IsAssignableFrom(cls) && si.GetCardOwner(id) != StatusItemWizardCards.ECardOwner.CardOwner_Harry)
                    si.SetCardOwner(id, StatusItemWizardCards.ECardOwner.CardOwner_Vendor);
            }
        }

        /// <summary>
        /// hgame.StatusGroupWizardCards.AssignVendorCards: cards in the level's bronze chests (8 ejected objects) and bronze
        /// cauldrons (3), then the placed cards, that vendors may sell once their GState has passed and Harry does not own,
        /// go to the vendors. (The original reuses the item of the previous card when a placed card is of none of the three
        /// kinds; every placed card is one of them.)
        /// </summary>
        public virtual void AssignVendorCards()
        {
            foreach (var c in AllActors<chestbronze>())
                for (int i = 0; i < 8; i++)
                    if (c.EjectedObjects[i] != null && typeof(WizardCardIcon).IsAssignableFrom(c.EjectedObjects[i])) AssignVendorCardFromClass(c.EjectedObjects[i]);
            foreach (var c in AllActors<bronzecauldron>())
                for (int i = 0; i < 3; i++)
                    if (c.EjectedObjects[i] != null && typeof(WizardCardIcon).IsAssignableFrom(c.EjectedObjects[i])) AssignVendorCardFromClass(c.EjectedObjects[i]);
            StatusItemWizardCards si = null;
            foreach (var wc in AllActors<WizardCardIcon>())
            {
                if (!wc.bVendorsCanSell || !HasCardGameStatePassed(wc.strVendorOwnedAfterGState)) continue;
                si = CardItemFor(wc.GetType()) ?? si;
                if (si != null && si.GetCardOwner(wc.Id) != StatusItemWizardCards.ECardOwner.CardOwner_Harry)
                    si.SetCardOwner(wc.Id, StatusItemWizardCards.ECardOwner.CardOwner_Vendor);
            }
        }

        /// <summary>hgame.StatusGroupWizardCards.AssignVendorCardFromClass: as above for a card class (its defaults).</summary>
        public virtual void AssignVendorCardFromClass(Type classObject)
        {
            if (classObject == null || !typeof(WizardCardIcon).IsAssignableFrom(classObject)) return;
            var def = (WizardCardIcon)Activator.CreateInstance(classObject);   // the class default object
            if (!def.bVendorsCanSell || !HasCardGameStatePassed(def.strVendorOwnedAfterGState)) return;
            var si = CardItemFor(classObject);
            if (si == null) return;   // Accessed None in the original
            if (si.GetCardOwner(def.Id) != StatusItemWizardCards.ECardOwner.CardOwner_Harry)
                si.SetCardOwner(def.Id, StatusItemWizardCards.ECardOwner.CardOwner_Vendor);
        }

        /// <summary>hgame.StatusGroupWizardCards.GetGameStateTokenIndex: index of the state in Harry's master list (case
        /// sensitive ==, as the original), else 0 and false.</summary>
        public virtual bool GetGameStateTokenIndex(string strGameState, ref int nIdx)
        {
            var h = smParent.PlayerHarry;
            for (nIdx = 0; nIdx < h.TotalGameStateTokens; nIdx++)
                if (h.GetGameStateMasterListToken(nIdx) == strGameState) return true;
            nIdx = 0;
            return false;
        }

        /// <summary>hgame.StatusGroupWizardCards.HasCardGameStatePassed: the card's state is at or before Harry's current one.</summary>
        public virtual bool HasCardGameStatePassed(string strCardGameState)
        {
            int cur = 0, card = 0;
            if (!GetGameStateTokenIndex(smParent.PlayerHarry.CurrentGameState, ref cur)) return false;
            if (!GetGameStateTokenIndex(strCardGameState, ref card)) return false;   // + an error message
            return card <= cur;
        }

        /// <summary>hgame.StatusGroupWizardCards.SetLastObtainedCardTypeAsInt: 0/1/2 bronze/silver/gold, else none.</summary>
        public virtual void SetLastObtainedCardTypeAsInt(int nLastCardType) =>
            LastObtainedCardType = nLastCardType switch { 0 => ECardType.CardType_Bronze, 1 => ECardType.CardType_Silver, 2 => ECardType.CardType_Gold, _ => ECardType.CardType_None };

        /// <summary>hgame.StatusGroupWizardCards.GetLastObtainedCardTypeAsInt.</summary>
        public virtual int GetLastObtainedCardTypeAsInt() => LastObtainedCardType switch
        {
            ECardType.CardType_Bronze => 0, ECardType.CardType_Silver => 1, ECardType.CardType_Gold => 2, _ => 3
        };
    }
}
