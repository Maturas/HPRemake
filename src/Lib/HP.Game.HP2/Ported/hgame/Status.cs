using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.StatusManager (H2.3, data side): Harry's HUD counters as a list of StatusGroups, each a list of
    /// StatusItems, created on first use (GetStatusGroup / GetStatusItem spawn them, in that order — the actor names and
    /// list order follow the original). Rendering (RenderHudItemManager, canvas layout) is the presentation's.
    /// </summary>
    public partial class StatusManager
    {
        /// <summary>hgame.StatusManager.PreBeginPlay.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            sgList = null;
            nCanvasSizeX = 0;
            nCanvasSizeY = 0;
        }

        /// <summary>hgame.StatusManager.PickupItem: a "n / max" item counts the props of that class left in the level the
        /// first time; then the group's IncrementCount.</summary>
        public virtual void PickupItem(HProp Prop)
        {
            if (Prop.classStatusGroup == null || Prop.classStatusItem == null) return;
            var sg = GetStatusGroup(Prop.classStatusGroup);
            if (sg == null) return;
            var si = sg.GetStatusItem(Prop.classStatusItem);
            if (si != null && si.bDisplayMaxCount && si.nCount == 0)
            {
                int n = 0;
                foreach (var a in AllActors<Actor>()) if (Prop.GetType().IsInstanceOfType(a)) n++;
                si.nMaxCount = n;
            }
            sg.IncrementCount(Prop.classStatusItem, Prop.nPickupIncrement);
        }

        /// <summary>hgame.StatusManager.DropOffItem.</summary>
        public virtual void DropOffItem(HProp Prop)
        {
            if (Prop.classStatusGroup == null || Prop.classStatusItem == null) return;
            GetStatusGroup(Prop.classStatusGroup)?.IncrementCount(Prop.classStatusItem, -Prop.nPickupIncrement);
        }

        /// <summary>hgame.StatusManager.IncrementCount.</summary>
        public virtual void IncrementCount(Type classGroup, Type classItem, int nNum) => GetStatusGroup(classGroup)?.IncrementCount(classItem, nNum);

        /// <summary>hgame.StatusManager.SetCount.</summary>
        public virtual void SetCount(Type classGroup, Type classItem, int nNum) => GetStatusItem(classGroup, classItem)?.SetCount(nNum);

        /// <summary>hgame.StatusManager.IncrementCountPotential.</summary>
        public virtual void IncrementCountPotential(Type classGroup, Type classItem, int nNum) => GetStatusGroup(classGroup)?.IncrementCountPotential(classItem, nNum);

        /// <summary>hgame.StatusManager.GetHudLocation: where a picked-up prop flies (the item's HUD spot in the world).</summary>
        public virtual Vector GetHudLocation(HProp Prop)
        {
            if (Prop.classStatusGroup == null || Prop.classStatusItem == null) return Vector.Zero;
            return GetStatusGroup(Prop.classStatusGroup).GetItemLocation(Prop.classStatusItem, false);
        }

        /// <summary>hgame.StatusManager.GetStatusItem.</summary>
        public virtual StatusItem GetStatusItem(Type classGroup, Type classItem) => GetStatusGroup(classGroup)?.GetStatusItem(classItem);

        /// <summary>hgame.StatusManager.GetStatusGroup: find in the list or spawn at its end.</summary>
        public virtual StatusGroup GetStatusGroup(Type classGroup)
        {
            if (sgList == null)
            {
                sgList = (StatusGroup)Spawn(classGroup);
                sgList.sgNext = null;
                sgList.smParent = this;
                return sgList;
            }
            for (var sg = sgList; sg != null; sg = sg.sgNext)
            {
                if (sg.GetType() == classGroup) return sg;
                if (sg.sgNext == null)
                {
                    sg.sgNext = (StatusGroup)Spawn(classGroup);
                    sg.sgNext.smParent = this;
                    return sg.sgNext;
                }
            }
            return null;
        }

        /// <summary>hgame.StatusManager.CreateStartupItems: health, the four houses, beans, the three card kinds.</summary>
        public virtual void CreateStartupItems()
        {
            GetStatusItem(typeof(StatusGroupHealth), typeof(StatusItemHealth));
            GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
            GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemRavenclawPts));
            GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemHufflePuffPts));
            GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemSlytherinPts));
            GetStatusItem(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans));
            GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards));
            GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemSilverCards));
            GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemGoldCards));
        }

        int Count(Type g, Type i) => GetStatusItem(g, i).nCount;

        public virtual void AddHPointsG(int nPoints) => AddHousePoints(typeof(StatusItemGryffindorPts), nPoints);
        public virtual int GetHPointsG() => Count(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
        public virtual void AddHPointsH(int nPoints) => AddHousePoints(typeof(StatusItemHufflePuffPts), nPoints);
        public virtual int GetHPointsH() => Count(typeof(StatusGroupHousePoints), typeof(StatusItemHufflePuffPts));
        public virtual void AddHPointsS(int nPoints) => AddHousePoints(typeof(StatusItemSlytherinPts), nPoints);
        public virtual int GetHPointsS() => Count(typeof(StatusGroupHousePoints), typeof(StatusItemSlytherinPts));
        public virtual void AddHPointsR(int nPoints) => AddHousePoints(typeof(StatusItemRavenclawPts), nPoints);
        public virtual int GetHPointsR() => Count(typeof(StatusGroupHousePoints), typeof(StatusItemRavenclawPts));

        /// <summary>hgame.StatusManager.AddHousePoints (the debug messages are not kept).</summary>
        public virtual void AddHousePoints(Type classItem, int nPoints)
        {
            var sg = GetStatusGroup(typeof(StatusGroupHousePoints));
            sg.IncrementCount(classItem, nPoints);
            sg.GetStatusItem(classItem);
            sg.GetStatusItem(typeof(StatusItemGryffindorPts));
            sg.GetStatusItem(typeof(StatusItemHufflePuffPts));
            sg.GetStatusItem(typeof(StatusItemRavenclawPts));
            sg.GetStatusItem(typeof(StatusItemSlytherinPts));
        }

        public virtual void AddFMucus(int nCount) => IncrementCount(typeof(StatusGroupPotionIngr), typeof(StatusItemFlobberMucus), nCount);
        public virtual int GetFMucusCount() => Count(typeof(StatusGroupPotionIngr), typeof(StatusItemFlobberMucus));
        public virtual void AddWBark(int nCount) => IncrementCount(typeof(StatusGroupPotionIngr), typeof(StatusItemWiggenBark), nCount);
        public virtual int GetWBarkCount() => Count(typeof(StatusGroupPotionIngr), typeof(StatusItemWiggenBark));
        public virtual void AddBicorn(int nCount) => IncrementCount(typeof(StatusGroupPolyIngr), typeof(StatusItemBicorn), nCount);
        public virtual int GetBicornCount() => Count(typeof(StatusGroupPolyIngr), typeof(StatusItemBicorn));
        public virtual void AddBoomslang(int nCount) => IncrementCount(typeof(StatusGroupPolyIngr), typeof(StatusItemBoomslang), nCount);
        public virtual int GetBoomslangCount() => Count(typeof(StatusGroupPolyIngr), typeof(StatusItemBoomslang));
        /// <summary>hgame.StatusManager.AddNimbus (declared int, returns nothing: 0).</summary>
        public virtual int AddNimbus(int nCount) { IncrementCount(typeof(StatusGroupQGear), typeof(StatusItemNimbus), nCount); return 0; }
        public virtual int GetNimbusCount() => Count(typeof(StatusGroupQGear), typeof(StatusItemNimbus));
        /// <summary>hgame.StatusManager.AddQArmor (declared int, returns nothing: 0).</summary>
        public virtual int AddQArmor(int nCount) { IncrementCount(typeof(StatusGroupQGear), typeof(StatusItemQArmor), nCount); return 0; }
        public virtual int GetQArmorCount() => Count(typeof(StatusGroupQGear), typeof(StatusItemQArmor));
        public virtual void AddBeans(int nCount) => IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), nCount);
        public virtual int GetBeanCount() => Count(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans));
        public virtual void AddPotions(int nCount) => IncrementCount(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell), nCount);
        public virtual int GetPotionCount() => Count(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell));
        public virtual void AddHealth(int nCount) => IncrementCount(typeof(StatusGroupHealth), typeof(StatusItemHealth), nCount);
        public virtual int GetHealthCount() => Count(typeof(StatusGroupHealth), typeof(StatusItemHealth));
        public virtual void SetHealthCount(int nCount) => SetCount(typeof(StatusGroupHealth), typeof(StatusItemHealth), nCount);
        public virtual void AddHealthPotential(int nCount) => IncrementCountPotential(typeof(StatusGroupHealth), typeof(StatusItemHealth), nCount);
        public virtual int GetHealthPotentialCount() => GetStatusItem(typeof(StatusGroupHealth), typeof(StatusItemHealth)).nCurrCountPotential;
        public virtual void AddLock1(int nCount) => IncrementCountPotential(typeof(StatusGroupLocks), typeof(StatusItemLock1), nCount);
        public virtual int GetLock1Count() => Count(typeof(StatusGroupLocks), typeof(StatusItemLock1));
        public virtual void AddLock2(int nCount) => IncrementCountPotential(typeof(StatusGroupLocks), typeof(StatusItemLock2), nCount);
        public virtual int GetLock2Count() => Count(typeof(StatusGroupLocks), typeof(StatusItemLock2));
        public virtual void AddLock3(int nCount) => IncrementCountPotential(typeof(StatusGroupLocks), typeof(StatusItemLock3), nCount);
        public virtual int GetLock3Count() => Count(typeof(StatusGroupLocks), typeof(StatusItemLock3));
        public virtual void AddLock4(int nCount) => IncrementCountPotential(typeof(StatusGroupLocks), typeof(StatusItemLock4), nCount);
        public virtual int GetLock4Count() => Count(typeof(StatusGroupLocks), typeof(StatusItemLock4));
    }

    /// <summary>Hand port of hgame.StatusGroup (data side + the Idle/EffectIn/Hold/EffectOut HUD timing states).</summary>
    public partial class StatusGroup
    {
        /// <summary>hgame.StatusGroup.PreBeginPlay.</summary>
        public override void Global_PreBeginPlay() => CurrEffectType = GameEffectType;

        /// <summary>hgame.StatusGroup.GetStatusItem: find in the list or spawn at its end.</summary>
        public virtual StatusItem GetStatusItem(Type classItem)
        {
            if (siList == null)
            {
                siList = (StatusItem)Spawn(classItem);
                siList.sgParent = this;
                return siList;
            }
            for (var si = siList; si != null; si = si.siNext)
            {
                if (si.GetType() == classItem) return si;
                if (si.siNext == null)
                {
                    si.siNext = (StatusItem)Spawn(classItem);
                    si.siNext.sgParent = this;
                    return si.siNext;
                }
            }
            return null;
        }

        /// <summary>hgame.StatusGroup.IncrementCount.</summary>
        public virtual bool IncrementCount(Type classItem, int nNum)
        {
            var si = GetStatusItem(classItem);
            if (si == null) return false;
            si.IncrementCount(nNum);
            OnCountIncremented();
            return true;
        }

        /// <summary>hgame.StatusGroup.IncrementCountPotential.</summary>
        public virtual bool IncrementCountPotential(Type classItem, int nNum)
        {
            var si = GetStatusItem(classItem);
            if (si == null) return false;
            si.IncrementCountPotential(nNum);
            OnCountIncremented();
            return true;
        }

        /// <summary>hgame.StatusGroup.OnCountIncremented (no state).</summary>
        public virtual void Global_OnCountIncremented() { }

        /// <summary>hgame.StatusGroup.GetFadeValue (no state).</summary>
        public virtual int Global_GetFadeValue() => 255;

        /// <summary>hgame.StatusGroup.GetTimeRatio.</summary>
        public virtual float GetTimeRatio(float fCurrTime, float fTotalTime) => fTotalTime < fCurrTime ? 1f : (fTotalTime - fCurrTime) / fTotalTime;

        /// <summary>hgame.StatusGroup.CalcFadeValue: 127..255 by the time ratio, fading in or out.</summary>
        public virtual int CalcFadeValue(bool bIn, float fCurrTime, float fTotalTime)
        {
            float r = GetTimeRatio(fCurrTime, fTotalTime);
            int v = bIn ? (int)(127 + 128 * r) : (int)(255 - 128 * r);
            return Math.Max(127, Math.Min(255, v));
        }

        /// <summary>hgame.StatusGroup.GetScaleFactor: canvas width / 640.</summary>
        public virtual float GetScaleFactor(int nCanvasSizeX) => nCanvasSizeX / BASE_RESOLUTION_X;

        /// <summary>
        /// hgame.StatusGroup.GetItemLocation: the item's HUD spot as a world point FLY_TO_HUD_CAM_DIST in front of Harry's
        /// camera. Not the original (approximation): the screen position comes from the canvas layout of the last rendered
        /// frame (GetItemPosition / GetGroupFinalXY_2 per group); the simulation has no canvas, so the upper-left HUD corner
        /// of a 640x480 screen is used. Only the 0.25 s flight of a picked-up prop goes there (no gameplay effect).
        /// </summary>
        public virtual Vector GetItemLocation(Type classItem, bool bMenuMode, bool bUpperLeft = false)
        {
            var h = smParent?.PlayerHarry;
            var cam = h?.Cam;
            if (cam == null) return h?.Location ?? Location;
            var c = HP.Sim.Coords.FromRotation(cam.Rotation);
            return cam.Location + c.XAxis * FLY_TO_HUD_CAM_DIST - c.YAxis * (0.9f * FLY_TO_HUD_CAM_DIST) + c.ZAxis * (0.6f * FLY_TO_HUD_CAM_DIST);
        }

        /// <summary>state hgame.StatusGroup.Idle (auto): a count change starts the fly/fade in (or holds when permanent).</summary>
        public partial class Idle
        {
            public override void OnCountIncremented(StatusGroup self)
            {
                if (self.CurrEffectType == EEffectType.ET_Permanent || self.CurrEffectType == EEffectType.ET_Menu) self.GotoState("Hold");
                else self.GotoState("EffectIn");
            }

            public override void BeginState(Actor a)
            {
                var self = (StatusGroup)a;
                if (self.CurrEffectType == EEffectType.ET_Permanent || self.CurrEffectType == EEffectType.ET_Menu) self.GotoState("Hold");
            }
        }

        /// <summary>state hgame.StatusGroup.EffectIn: fTotalEffectInTime, then Hold.</summary>
        public partial class EffectIn
        {
            public override void BeginState(Actor a) { var self = (StatusGroup)a; self.fCurrEffectInTime = self.fTotalEffectInTime; }

            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (StatusGroup)a;
                if (self.fCurrEffectInTime > 0f)
                {
                    self.fCurrEffectInTime -= fDeltaTime;
                    if (self.fCurrEffectInTime < 0f) self.fCurrEffectInTime = 0f;
                }
                else self.GotoState("Hold");
            }

            public override int GetFadeValue(StatusGroup self) =>
                self.CurrEffectType == EEffectType.ET_Fade ? self.CalcFadeValue(true, self.fCurrEffectInTime, self.fTotalEffectInTime) : 255;
        }

        /// <summary>state hgame.StatusGroup.Hold: fTotalHoldTime (restarted by each change), then EffectOut.</summary>
        public partial class Hold
        {
            public override void BeginState(Actor a)
            {
                var self = (StatusGroup)a;
                if (self.CurrEffectType != EEffectType.ET_Permanent || self.CurrEffectType == EEffectType.ET_Menu) self.SetTimer(self.fTotalHoldTime, false);
            }

            public override void Timer(Actor a)
            {
                var self = (StatusGroup)a;
                self.SetTimer(0f, false);
                self.GotoState("EffectOut");
            }

            public override void OnCountIncremented(StatusGroup self)
            {
                if (self.CurrEffectType != EEffectType.ET_Permanent || self.CurrEffectType == EEffectType.ET_Menu)
                {
                    self.SetTimer(0f, false);
                    self.SetTimer(self.fTotalHoldTime, false);
                }
            }
        }

        /// <summary>state hgame.StatusGroup.EffectOut: fTotalEffectOutTime, then Idle; a change holds again.</summary>
        public partial class EffectOut
        {
            public override void BeginState(Actor a) { var self = (StatusGroup)a; self.fCurrEffectOutTime = self.fTotalEffectOutTime; }

            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (StatusGroup)a;
                if (self.fCurrEffectOutTime > 0f)
                {
                    self.fCurrEffectOutTime -= fDeltaTime;
                    if (self.fCurrEffectOutTime < 0f) self.fCurrEffectOutTime = 0f;
                }
                else self.GotoState("Idle");
            }

            public override void OnCountIncremented(StatusGroup self)
            {
                if (self.CurrEffectType != EEffectType.ET_Permanent || self.CurrEffectType == EEffectType.ET_Menu) self.GotoState("Hold");
            }

            public override int GetFadeValue(StatusGroup self) =>
                self.CurrEffectType == EEffectType.ET_Fade ? self.CalcFadeValue(false, self.fCurrEffectOutTime, self.fTotalEffectOutTime) : 255;
        }
    }

    /// <summary>Hand port of hgame.StatusItem (counts; drawing is the presentation's).</summary>
    public partial class StatusItem
    {
        /// <summary>hgame.StatusItem.PreBeginPlay: the HUD icon texture (presentation; looked up by name there).</summary>
        public override void Global_PreBeginPlay() { }

        /// <summary>hgame.StatusItem.IncrementCount.</summary>
        public virtual void IncrementCount(int nNum) => SetCount(nCount + nNum);

        /// <summary>hgame.StatusItem.SetCount: clamped to 0 and to the potential (if set) or the maximum (if set).</summary>
        public virtual void SetCount(int nNum)
        {
            nCount = nNum;
            if (nCount < 0) nCount = 0;
            else if (nCurrCountPotential != 0) { if (nCount > nCurrCountPotential) nCount = nCurrCountPotential; }
            else if (nMaxCount != 0) { if (nCount > nMaxCount) nCount = nMaxCount; }
        }

        public virtual int GetCount() => nCount;
        public virtual int GetPotentialCount() => nCurrCountPotential;

        /// <summary>hgame.StatusItem.IncrementCountPotential: clamped to 0..nMaxCount.</summary>
        public virtual void IncrementCountPotential(int nNum)
        {
            nCurrCountPotential += nNum;
            if (nCurrCountPotential < 0) nCurrCountPotential = 0;
            else if (nMaxCount != 0 && nCurrCountPotential > nMaxCount) nCurrCountPotential = nMaxCount;
        }

        public virtual void SetCountToMaxPotential() => nCount = nCurrCountPotential;

        /// <summary>hgame.StatusItem.GetPotentialToMaxCountRatio (int / int in UnrealScript is a float division).</summary>
        public virtual float GetPotentialToMaxCountRatio() => nMaxCount != 0 ? (float)nCurrCountPotential / nMaxCount : 0f;
        public virtual float GetCountToMaxCountRatio() => nMaxCount > 0 ? (float)nCount / nMaxCount : 0f;
        public virtual float GetCountToCurrPotentialRatio() => (float)nCount / nCurrCountPotential;
    }

    /// <summary>Hand port of hgame.StatusItemWizardCards (the card table: owner per card id, count = Harry's cards).</summary>
    public partial class StatusItemWizardCards
    {
        /// <summary>hgame.StatusItemWizardCards.GetCardOwner.</summary>
        public virtual ECardOwner GetCardOwner(int nId)
        {
            if (nId == 0) return ECardOwner.CardOwner_None;
            for (int i = 0; i < 50; i++) if (WizardCards[i].nId == nId) return WizardCards[i].Owner;
            return ECardOwner.CardOwner_None;
        }

        public virtual bool IsOwnedByHarry(int nId) => GetCardOwner(nId) == ECardOwner.CardOwner_Harry;
        public virtual bool IsOwnedByVendor(int nId) => GetCardOwner(nId) == ECardOwner.CardOwner_Vendor;
        public virtual bool IsOwnedByNone(int nId) => GetCardOwner(nId) == ECardOwner.CardOwner_None;

        /// <summary>hgame.StatusItemWizardCards.SetCardOwner: set (or add) the card; Harry's go to the end of the used list.</summary>
        public virtual void SetCardOwner(int nId, ECardOwner Owner)
        {
            if (nId == 0) return;
            for (int i = 0; i < 50; i++)
            {
                if (WizardCards[i].nId == nId)
                {
                    WizardCards[i].Owner = Owner;
                    if (Owner == ECardOwner.CardOwner_Harry) MoveCardToEnd(i);
                    break;
                }
                if (WizardCards[i].nId == 0)
                {
                    WizardCards[i].nId = nId;
                    WizardCards[i].Owner = Owner;
                    break;
                }
            }
            if (Owner == ECardOwner.CardOwner_Harry) (sgParent as StatusGroupWizardCards)?.SetLastObtainedCardItem(this);
            UpdateCount();
        }

        /// <summary>hgame.StatusItemWizardCards.MoveCardToEnd.</summary>
        public virtual void MoveCardToEnd(int nStartIdx)
        {
            int id = WizardCards[nStartIdx].nId;
            var owner = WizardCards[nStartIdx].Owner;
            int i;
            for (i = nStartIdx + 1; i < 50; i++)
            {
                if (WizardCards[i].nId > 0) WizardCards[i - 1] = WizardCards[i];
                else break;
            }
            --i;
            WizardCards[i].nId = id;
            WizardCards[i].Owner = owner;
        }

        /// <summary>hgame.StatusItemWizardCards.UpdateCount: Harry's cards up to the first empty slot.</summary>
        public virtual void UpdateCount()
        {
            nCount = 0;
            for (int i = 0; i < 50; i++)
            {
                if (WizardCards[i].nId == 0) return;
                if (WizardCards[i].Owner == ECardOwner.CardOwner_Harry) ++nCount;
            }
        }

        /// <summary>hgame.StatusItemWizardCards.GetCardData.</summary>
        public virtual void GetCardData(int nIdx, ref int nId, ref int nOwner)
        {
            nId = WizardCards[nIdx].nId;
            nOwner = (int)WizardCards[nIdx].Owner;
        }

        /// <summary>hgame.StatusItemWizardCards.GetCardId.</summary>
        public virtual int GetCardId(int nIdx) => WizardCards[nIdx].nId;
    }

    /// <summary>Hand port of hgame.StatusGroupWizardCards (the pickup side).</summary>
    public partial class StatusGroupWizardCards
    {
        /// <summary>hgame.StatusGroupWizardCards.SetLastObtainedCardItem.</summary>
        public virtual void SetLastObtainedCardItem(StatusItemWizardCards siWC)
        {
            if (siWC is StatusItemBronzeCards) LastObtainedCardType = ECardType.CardType_Bronze;
            else if (siWC is StatusItemSilverCards) LastObtainedCardType = ECardType.CardType_Silver;
            else if (siWC is StatusItemGoldCards) LastObtainedCardType = ECardType.CardType_Gold;
        }

        public virtual ECardType GetLastObtainedCardType() => LastObtainedCardType;

        bool HarryOwns(int id) =>
            ((StatusItemWizardCards)GetStatusItem(typeof(StatusItemBronzeCards))).IsOwnedByHarry(id)
            || ((StatusItemWizardCards)GetStatusItem(typeof(StatusItemSilverCards))).IsOwnedByHarry(id)
            || ((StatusItemWizardCards)GetStatusItem(typeof(StatusItemGoldCards))).IsOwnedByHarry(id);

        /// <summary>
        /// hgame.StatusGroupWizardCards.RemoveHarryOwnedCardsFromLevel: cards Harry already owns turn into beans in bronze
        /// chests and are destroyed in the level (except the one being picked up).
        /// </summary>
        public virtual void RemoveHarryOwnedCardsFromLevel(WizardCardIcon wcExceptThisInstance)
        {
            foreach (var chest in AllActors<chestbronze>())
                for (int i = 0; i < 8; i++)
                {
                    var c = chest.EjectedObjects[i];
                    if (c != null && typeof(WizardCardIcon).IsAssignableFrom(c))
                    {
                        var def = (WizardCardIcon)Activator.CreateInstance(c);   // the class default object
                        if (HarryOwns(def.Id)) chest.EjectedObjects[i] = typeof(Jellybean);
                    }
                }
            foreach (var wc in AllActors<WizardCardIcon>())
                if ((wcExceptThisInstance == null || wc.ObjectName != wcExceptThisInstance.ObjectName) && HarryOwns(wc.Id)) wc.Destroy();   // None.Name reads None
        }
    }
}
