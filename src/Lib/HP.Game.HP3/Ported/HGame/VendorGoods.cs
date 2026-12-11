using System;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// H3.27 (hp3content19): the rest of Fred and George's goods (work/hp3/src/HGame/VendorItem.uc and its subclasses).
// * VendorItem.PreBeginPlay: out of its game state (GetNumericGameState < GameStateAvailable) hidden and without collision;
//   the item's yaw turned by a random 0–49 999; bRotating → PHYS_Rotating at 15 000 yaw/s (else none).
// * VI_ChocolateFrog: Purchased → the hero AddHealth(ChocolateFrog.default.HealthToAdd 50).
// * VI_CauldronCake / VI_PumpkinPasty: Purchased → one into the collection (the cake: the PlayerHeroActor's, the pasty:
//   the InventoryCarrierPawn's — as the script), the HUD item's fade, VendorManager.ItemsSold; IsValid while the manager
//   has any left (50 cakes, 30 pasties); every second (Tick) a sold-out item is destroyed.
// * VI_WizardCard: PostPersistentDataRestored / Reload → WizardCardManager.GetAvailableShopCard (the six F&G shop cards,
//   WCS_AvailableToFnGShop → WCS_OwnedByVendor), its cost and currency (GetCost / GetCurrency), Skins[0] the card's;
//   Purchased → a WizardCardInvItem given to the carrier (WizardCardFound), the HUD item's fade.
// * VI_FinalWizardCard: the Harry Potter card on the shop's wall — PostPersistentDataRestored (gone when owned; GetFinalCard),
//   the 1 s Timer (the card's skin once IsFinalCardAvailable: all but six cards found); Bump → GivingFinalCard
//   (GotCardEvent, Purchased) or CardNotYetAvailable (Fred's pc_fre_ShopTalk_110).
// * VI_StudentWizardCard: GetSaleableWizardCard from GetAvailableVendorCard (the item a vendor student sells — see
//   VendorStudents.cs).
// **Not the original (labelled):**
// * VendorItem.PreBeginPlay's Rand(50000) yaw draws from FxRandom (presentation: the item's starting yaw). The level's
//   items begin play before any route runs; with World.Random every later draw of HP3_InsideHub (and of every level a
//   VI_StudentWizardCard is spawned in) would move, and the routes played by input were built on the current sequence.
// * The persistent store is not ported: VI_WizardCard's SavePersistentData / RestorePersistentData (the card class per
//   level item) are not made — the shop's items take the next WCS_AvailableToFnGShop card each time the level is entered
//   (the same six cards, possibly at other places on the tables); the manager's statuses other than "owned" are not
//   carried over travel (OwnedByVendor is recomputed by the items as the level begins). WizardCardManager.RestorePersistentData's
//   WCS_AvailableInAdventureLevel → WCS_AvailableToVendors (the game state reached) is applied on the first vendor query
//   of the level (<see cref="HGame.WizardCardManager.RestoreAdventureCards"/>). VendorManager's NumCakesForSale /
//   NumPastiesForSale travel with the hero (Unity: Hp3Simulation.CaptureTravel "vend").
// * The HideShowFXClass emitter (BeanPickup) is not spawned (as VI_PortraitPassword, Vendor.cs).
// * VI_FinalWizardCard.CardNotYetAvailable's animation draws are the game's Rand (reached only by bumping the card, as the
//   transaction's own draws — Vendor.cs).
// * Skins[0] = the card class's default Skins[0] is a class-default data reference (no simulation field): the item keeps
//   the card class (WizardCardClass) and the presenter draws that class's default skin (Hp3Simulation, as the transformation
//   actors' default skins).
namespace HP.Game.HP3.HGame
{
    public partial class VendorItem
    {
        /// <summary>VendorItem.PreBeginPlay (see the file note: the yaw from FxRandom).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (Hp3Game.GetNumericGameState(XLevel) < GameStateAvailable)
            {
                bHidden = true;
                SetCollision(false, false, false);
            }
            var rot = Rotation;
            rot.Yaw = (rot.Yaw + new FxRandom(this, 91).Rand(50000)) & 65535;   // Rand(50000): FxRandom (labelled)
            SetRotation(rot);
            if (bRotating)
            {
                SetPhysics(EPhysics.PHYS_Rotating);
                RotationRate.Yaw = 15000;
            }
            else RotationRate.Yaw = 0;
        }

        /// <summary>VendorItem.Bump: a main player in the item's game state → DoingVendorTransaction; else Super.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other is Pawn p && p.bIsMainPlayer && Hp3Game.GetNumericGameState(XLevel) >= GameStateAvailable) VendorItemBump(Other);
            else base.Global_Bump(Other);
        }

        /// <summary>VendorItem.AddToInventory / PrepareForSale: empty in the base class.</summary>
        public virtual void AddToInventory() { }
        public virtual void PrepareForSale() { }
    }

    public partial class VI_ChocolateFrog
    {
        /// <summary>VI_ChocolateFrog.Purchased: the hero AddHealth(ChocolateFrog.default.HealthToAdd); Super.</summary>
        public override void Purchased()
        {
            (Level.PlayerHeroActor as KWPawn)?.AddHealth(Hp3Game.Defaults<ChocolateFrog>(typeof(ChocolateFrog)).HealthToAdd);
            base.Purchased();
        }
    }

    public partial class VI_CauldronCake
    {
        public override void Purchased()
        {
            (Level.PlayerHeroActor as KWPawn)?.AddToInventoryCollection(typeof(CauldronCakeCollection), 1);
            Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController)?.FadeHudItem(Hp3Game.Defaults<CauldronCake>(typeof(CauldronCake)).HudItem);
            Hp3Game.VendorManagerOf(XLevel)?.ItemsSold(new Name("CauldronCake"), 1);
            base.Purchased();
        }

        public override bool IsValid() => (Hp3Game.VendorManagerOf(XLevel)?.ItemsRemaining(new Name("CauldronCake")) ?? 0) > 0;

        /// <summary>VI_CauldronCake.Tick: every second, a sold-out cake is destroyed.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (Level.TimeSeconds - LastCheckTime <= 1f) return;
            if (!IsValid()) Destroy();   // FancySpawn(HideShowFXClass): not spawned (see the file note)
            else LastCheckTime = Level.TimeSeconds;
        }
    }

    public partial class VI_PumpkinPasty
    {
        public override void Purchased()
        {
            (Level.InventoryCarrierPawn as KWPawn)?.AddToInventoryCollection(typeof(PumpkinPastyCollection), 1);
            Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController)?.FadeHudItem(Hp3Game.Defaults<PumpkinPasty>(typeof(PumpkinPasty)).HudItem);
            Hp3Game.VendorManagerOf(XLevel)?.ItemsSold(new Name("PumpkinPasty"), 1);
            base.Purchased();
        }

        public override bool IsValid() => (Hp3Game.VendorManagerOf(XLevel)?.ItemsRemaining(new Name("PumpkinPasty")) ?? 0) > 0;

        /// <summary>VI_PumpkinPasty.Tick: every second, a sold-out pasty is destroyed.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (Level.TimeSeconds - LastCheckTime <= 1f) return;
            if (!IsValid()) Destroy();
            else LastCheckTime = Level.TimeSeconds;
        }
    }

    public partial class VI_WizardCard
    {
        /// <summary>VI_WizardCard.Purchased: a WizardCardInvItem of the card given to the carrier (WizardCardFound), the
        /// HUD's card item faded; Super.</summary>
        public override void Purchased()
        {
            if (Spawn(typeof(WizardCardInvItem)) is WizardCardInvItem card)
            {
                card.CardClass = WizardCardClass;
                card.GiveTo(Level.InventoryCarrierPawn);
            }
            Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController)?.FadeHudItem(Hp3Game.Defaults<WizardCard>(typeof(WizardCard)).HudItem);
            CutLog.Add(XLevel, $"{ObjectName} sold {WizardCardClass?.Name}");
            base.Purchased();
        }

        /// <summary>SavePersistentData / RestorePersistentData: the persistent store is not ported (see the file note).</summary>
        public virtual void SavePersistentData() { }
        public virtual void RestorePersistentData() { }

        /// <summary>VI_WizardCard.PostPersistentDataRestored: a card class kept → its skin, else the next shop card; then its
        /// cost and currency, or (none left) hidden without collision. The simulation calls it with the other restored
        /// actors (CutFactory.SendPlayerStartEvent).</summary>
        public virtual void PostPersistentDataRestored()
        {
            if (IsValid()) SetSkin();
            else GetSaleableWizardCard();
            if (IsValid()) GetCostAndCurrency();
            else
            {
                bHidden = true;
                SetCollision(false, false, false);
            }
            CutLog.Add(XLevel, $"{ObjectName} PostPersistentDataRestored: {WizardCardClass?.Name ?? "none"} {cost} {CurrencyType}");
        }

        public override void Reload()
        {
            GetSaleableWizardCard();
            if (IsValid()) GetCostAndCurrency();
            base.Reload();
        }

        public override bool IsValid() => WizardCardClass != null;

        public virtual void GetSaleableWizardCard()
        {
            var wcm = Hp3Game.WizardCardManagerOf(XLevel);
            if (wcm != null) WizardCardClass = wcm.GetAvailableShopCard();
            if (WizardCardClass != null) SetSkin();
            bHidden = WizardCardClass == null;
        }

        /// <summary>Skins[0] = WizardCardClass.default.Skins[0]: kept as the card class (see the file note).</summary>
        public virtual void SetSkin() { }

        public virtual void GetCostAndCurrency()
        {
            var wcm = Hp3Game.WizardCardManagerOf(XLevel);
            if (WizardCardClass == null || wcm == null) return;
            cost = wcm.GetCost(WizardCardClass);
            switch (wcm.GetCurrency(WizardCardClass))
            {
                case 0: CurrencyType = WizardCardManager.ECurrency.Jellybeans; break;
                case 1: CurrencyType = WizardCardManager.ECurrency.CauldronCakes; break;
                case 2: CurrencyType = WizardCardManager.ECurrency.PumpkinPasties; break;
            }
        }
    }

    public partial class VI_FinalWizardCard
    {
        static readonly string[] BeginLabel = { "Begin" };

        /// <summary>Not the original (presentation): the card's own skin shows (the Timer's Skins[0] = the card's).</summary>
        public bool bShowCardSkin;

        public override void PostPersistentDataRestored()
        {
            var wcm = Hp3Game.WizardCardManagerOf(XLevel);
            if (wcm.HasWizardCardBeenFound(typeof(WC_HarryPotter))) { Destroy(); return; }
            if (!IsValid()) GetSaleableWizardCard();
            SetTimer(1f, false);
        }

        /// <summary>VI_FinalWizardCard.Bump (any toucher, any game state): GivingFinalCard when the final card is available,
        /// else CardNotYetAvailable.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (Hp3Game.WizardCardManagerOf(XLevel).IsFinalCardAvailable()) GotoState("GivingFinalCard");
            else GotoState("CardNotYetAvailable");
        }

        public override void Global_Timer()
        {
            if (Hp3Game.WizardCardManagerOf(XLevel).IsFinalCardAvailable()) bShowCardSkin = true;   // Skins[0] = the card's
            else SetTimer(1f, false);
        }

        public override void GetSaleableWizardCard()
        {
            var wcm = Hp3Game.WizardCardManagerOf(XLevel);
            if (wcm != null) WizardCardClass = wcm.GetFinalCard();
        }

        public partial class GivingFinalCard
        {
            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VI_FinalWizardCard)a;
                if (pc != 0) return Stop;
                self.TriggerEvent(self.GotCardEvent, self, self.Level.PlayerHeroActor);
                self.RespawnTime = 0f;
                self.Purchased();
                return Stop;
            }
        }

        public partial class CardNotYetAvailable
        {
            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VI_FinalWizardCard)a;
                var hero = self.Level.PlayerHeroActor as KWPawn;
                switch (pc)
                {
                    case 0:
                        foreach (var hpc in self.AllActors<HPCharacter>().Where(h => !h.bStatic).ToList())   // DynamicActors
                        {
                            self.hpc = hpc;
                            if (hpc.Tag == "Fred") self.Fred = hpc;
                            else if (hpc.Tag == "George") self.George = hpc;
                        }
                        if (self.Fred == null || self.George == null) { self.GotoState(""); return Stop; }   // Accessed None in the script
                        self.Fred.HeadLookEnable(true); self.Fred.HeadLookSetParameters(true, false); self.Fred.HeadLookLockOnActor(hero);
                        self.George.HeadLookEnable(true); self.George.HeadLookSetParameters(true, false); self.George.HeadLookLockOnActor(hero);
                        self.AnimName = new Name("Talk0" + (self.Rand(4) + 1));
                        self.Fred.PlayAnim(self.AnimName, 1f, 0.5f);
                        self.AnimName = new Name("ConversationListen0" + (self.Rand(3) + 1));
                        hero?.PlayAnim(self.AnimName, 1f, 0.5f);
                        Hp3Game.BumpLineMgr(self.XLevel)?.StopCurrentBumpLine();
                        Hp3Game.BumpLineMgr(self.XLevel)?.EnableBumpLines(false);
                        self.Duration = self.Fred.DeliverLocalizedDialog("pc_fre_ShopTalk_110", true, 0f, "HPDialog", null, true);
                        CutLog.Add(self.XLevel, $"{self.ObjectName} CardNotYetAvailable ({Hp3Game.WizardCardManagerOf(self.XLevel).GetFoundCardCount()} cards)");
                        self.Sleep(self.Duration);
                        return 1;
                    case 1:
                        Hp3Game.BumpLineMgr(self.XLevel)?.EnableBumpLines(true);
                        self.Fred.HeadLookEnable(false);
                        self.George.HeadLookEnable(false);
                        self.GotoState("");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class VI_StudentWizardCard
    {
        public override void GetSaleableWizardCard()
        {
            var wcm = Hp3Game.WizardCardManagerOf(XLevel);
            if (wcm != null) WizardCardClass = wcm.GetAvailableVendorCard();
            bHidden = WizardCardClass == null;
        }
    }

    public partial class WizardCardManager
    {
        /// <summary>Not the original (see VendorGoods.cs): RestorePersistentData's conversion has run for this level.</summary>
        public bool bAdventureCardsRestored;

        /// <summary>WizardCardManager.RestorePersistentData's tail: a WCS_AvailableInAdventureLevel card whose game state is
        /// reached is WCS_AvailableToVendors (once per level; see the file note).</summary>
        public void RestoreAdventureCards()
        {
            if (bAdventureCardsRestored) return;
            bAdventureCardsRestored = true;
            int gs = Hp3Game.GetNumericGameState(XLevel);
            for (int i = 0; i < Cards.Count; i++)
            {
                var c = Cards[i];
                if (c.Status == EWizardCardStatus.WCS_AvailableInAdventureLevel && gs >= c.GameStateAvailable)
                {
                    c.Status = EWizardCardStatus.WCS_AvailableToVendors;
                    Cards[i] = c;
                }
            }
        }

        public virtual Type GetAvailableShopCard()
        {
            RestoreAdventureCards();
            int gs = Hp3Game.GetNumericGameState(XLevel);
            for (int i = 0; i < Cards.Count; i++)
            {
                var c = Cards[i];
                if (c.Status == EWizardCardStatus.WCS_AvailableToFnGShop && (c.GameStateAvailable == 0 || gs >= c.GameStateAvailable))
                {
                    c.Status = EWizardCardStatus.WCS_OwnedByVendor;
                    Cards[i] = c;
                    return c.CardClass;
                }
            }
            return null;
        }

        public virtual Type GetAvailableVendorCard()
        {
            int i = GetAvailableVendorCardIdx();
            return i != -1 ? Cards[i].CardClass : null;
        }

        public virtual void VendorCardPurchased(Type CardClass)
        {
            int i = Cards.FindIndex(c => c.CardClass == CardClass);
            if (i < 0) return;
            var card = Cards[i];
            card.Status = EWizardCardStatus.WCS_OwnedByPlayer;
            Cards[i] = card;
        }

        public virtual bool IsVendorCardAvailable() => GetAvailableVendorCardIdx() != -1;

        public virtual int GetAvailableVendorCardIdx()
        {
            RestoreAdventureCards();
            int gs = Hp3Game.GetNumericGameState(XLevel);
            for (int i = 0; i < Cards.Count; i++)
                if (Cards[i].Status == EWizardCardStatus.WCS_AvailableToVendors && (Cards[i].GameStateAvailable == 0 || gs >= Cards[i].GameStateAvailable)) return i;
            return -1;
        }

        public virtual int GetCost(Type WizardCardClass)
        {
            foreach (var c in Cards) if (c.CardClass == WizardCardClass) return c.cost;
            return 0;
        }

        public virtual int GetCurrency(Type WizardCardClass)
        {
            foreach (var c in Cards) if (c.CardClass == WizardCardClass) return (int)c.Currency;
            return 0;
        }

        /// <summary>WizardCardManager.IsFinalCardAvailable: all but six cards found.</summary>
        public virtual bool IsFinalCardAvailable() => GetFoundCardCount() >= Cards.Count - 6;

        public virtual Type GetFinalCard()
        {
            for (int i = 0; i < Cards.Count; i++)
            {
                var c = Cards[i];
                if (c.Status == EWizardCardStatus.WCS_SpecialLastCard)
                {
                    c.Status = EWizardCardStatus.WCS_OwnedByVendor;
                    Cards[i] = c;
                    return c.CardClass;
                }
            }
            return null;
        }
    }
}
