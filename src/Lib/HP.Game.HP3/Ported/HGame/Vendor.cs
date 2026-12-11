using System;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// H3.25 (hp3content17): Fred and George's shop — buying the portrait passwords.
// * HGame.VendorManager (work/hp3/src/HGame/VendorManager.uc): InitiateTransaction (the hero held — controller
//   StateNoPawnMoveCanTurn, pawn StateNoCastIndefinite — the item's currency counted: CommenceTransaction or
//   InsufficientFunds), VendorSpeak (a line of Vendor.int's [Section] LineN, Count, spoken by Fred / George / Harry with
//   a talk / listen animation), CommenceTransaction → AuthorizeTransaction (the vendor page, HPPageVendor) → SaleAccepted
//   (the cost counted down out of the collection over ≈ 1.5 s, Purchased) / SaleDeclined (NotPurchased) / InsufficientFunds
//   (the page with its OK only) → Cleanup (the hero released).
// * HGame.VendorItem (VendorItem.uc): the rotating goods on the shop's tables — a main player's bump starts a transaction
//   (DoingVendorTransaction), Purchased hides it (RespawnTime 5 → Reload), PostTransaction waits until the hero has backed
//   off 30 UU.
// * HGame.VI_PortraitPassword (VI_PortraitPassword.uc): the password scroll — its cost and currency the next unowned
//   password's (PortraitPasswordManager.GetNextPortraitPwd); Purchased → AddPassword; a scroll beyond the passwords left
//   (NumAvailable < vendor count) is hidden / destroyed.
// **Not the original (labelled):**
// * The GUI page HPPageVendor is not simulated (as the exam / achievements pages): an open page is VendorManager.bPageOpen,
//   the click arrives from the front end as Hp3Game.VendorClick (out of tick, player 1's).
// * The transaction's random draws (the line, the animations) are the game's (Rand), as in the script: no route reached a
//   transaction before this port. (VendorItem.PreBeginPlay's random yaw — VendorGoods.cs, FxRandom — is not reached by
//   the scrolls: VI_PortraitPassword's own PreBeginPlay does not call it.)
// * KWGame.GetNumericGameState (native, not decoded) is the number in the current game state's name ("GState060" → 60).
// * The emitter of HideShowFXClass (FancySpawn of a BeanPickup) is not spawned (presentation); the purchase / reload
//   sounds play. PlayAnim on DefaultAnimChannel is PlayAnim on the main channel (tween 0.5).
// * H3.27: the other goods (VI_WizardCard, VI_FinalWizardCard, VI_StudentWizardCard, VI_ChocolateFrog, VI_CauldronCake,
//   VI_PumpkinPasty) and VendorItem.PreBeginPlay / Bump are in VendorGoods.cs, the student vendors in VendorStudents.cs.
namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>HGame(Level.Game).VendorManager (spawned on first use).</summary>
        public static HGame.VendorManager VendorManagerOf(World world)
        {
            if (world?.Level == null) return null;
            foreach (var actor in world.Actors)
                if (actor is HGame.VendorManager m && !m.bDeleteMe) return m;
            return world.Level.Spawn<HGame.VendorManager>();
        }

        /// <summary>KWGame.GetNumericGameState (see the file note): the digits of the current game state's name, 0 without.</summary>
        public static int GetNumericGameState(World world)
        {
            string s = world?.Level?.CurrentGameState ?? "";
            var digits = new string(s.Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out int n) ? n : 0;
        }

        /// <summary>The vendor page (HGame.HPPageVendor) is open: the manager, else null.</summary>
        public static HGame.VendorManager VendorPage(World w)
        {
            foreach (var a in w?.Actors ?? Enumerable.Empty<Actor>())
                if (a is HGame.VendorManager m && !m.bDeleteMe && m.bPageOpen) return m;
            return null;
        }

        /// <summary>
        /// HPPageVendor.InternalOnClick (the front end's click, see Vendor.cs): a saleable item — Yes → AcceptTransaction,
        /// No → DeclineTransaction; an item the hero cannot afford — the page's only button (No, "OK") → PopupDismissed.
        /// The page closes. False when no page is open (or Yes on the unaffordable page, whose Yes is hidden).
        /// </summary>
        public static bool VendorClick(World w, bool yes)
        {
            var m = VendorPage(w);
            if (m == null) return false;
            if (!m.bIsItemSaleable && yes) return false;
            m.bPageOpen = false;
            CutLog.Add(w, $"HPPageVendor click {(yes ? "Yes" : "No")} (saleable {m.bIsItemSaleable})");
            if (m.bIsItemSaleable) { if (yes) m.AcceptTransaction(); else m.DeclineTransaction(); }
            else m.PopupDismissed();
            return true;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class VendorManager
    {
        /// <summary>Not the original (see Vendor.cs): HPPageVendor is open.</summary>
        public bool bPageOpen;

        static readonly string[] BeginLabel = { "Begin" };

        public virtual void InitiateTransaction(HPGenericStudent VendorActorIn, VendorItem ItemIn, int NumItemsForSaleIn)
        {
            if (GetStateName() != "Idle") { ItemIn.NotPurchased(); return; }
            Hp3Game.BumpLineMgr(XLevel)?.EnableBumpLines(false);
            item = ItemIn;
            NumItemsForSale = NumItemsForSaleIn;
            VendorActor = VendorActorIn;
            item.PrepareForSale();
            if (VendorActor == null && (Fred == null || George == null))
            {
                foreach (var hpc in AllActors<HPCharacter>(new Name("Fred"))) Fred = hpc;
                foreach (var hpc in AllActors<HPCharacter>(new Name("George"))) George = hpc;
            }
            var hero = Level.PlayerHeroActor;
            if (VendorActor == null && hero?.Controller != null)
            {
                OldControllerState = hero.Controller.GetStateName();
                hero.Controller.GotoState("StateNoPawnMoveCanTurn");
                hero.Acceleration = new Vector(0f, 0f, 0f);
                hero.GotoState("StateNoCastIndefinite");
            }
            string inv = item.CurrencyType == WizardCardManager.ECurrency.Jellybeans ? "Jellybean"
                : item.CurrencyType == WizardCardManager.ECurrency.CauldronCakes ? "CauldronCake" : "PumpkinPasty";
            int count = (Level.InventoryCarrierPawn as KWPawn)?.GetInventoryCount(new Name(inv)) ?? 0;
            bIsItemSaleable = count >= item.cost;
            CutLog.Add(XLevel, $"VendorManager InitiateTransaction {item.ObjectName} cost {item.cost} {inv} (have {count}) saleable {bIsItemSaleable}");
            GotoState(bIsItemSaleable ? "CommenceTransaction" : "InsufficientFunds");
        }

        public virtual int ItemsRemaining(Name InvName)
        {
            switch (InvName.Text.ToLowerInvariant())
            {
                case "pumpkinpasty": return NumPastiesForSale;
                case "cauldroncake": return NumCakesForSale;
                default: return 0;
            }
        }

        public virtual void ItemsSold(Name InvName, int NumSold)
        {
            switch (InvName.Text.ToLowerInvariant())
            {
                case "pumpkinpasty": NumPastiesForSale -= NumSold; break;
                case "cauldroncake": NumCakesForSale -= NumSold; break;
            }
        }

        public virtual float VendorSpeak(EVendorSpeakSituation Situation)
        {
            Hp3Game.BumpLineMgr(XLevel)?.StopCurrentBumpLine();
            string section = "";
            bool male = VendorActor != null && VendorActor.Gender == HPGenericStudent.EGender.Gender_Male;
            bool beans = item.CurrencyType == WizardCardManager.ECurrency.Jellybeans;
            switch (Situation)
            {
                case EVendorSpeakSituation.VSS_InsufficientFunds:
                    section = VendorActor == null ? GetFGInsufficientFundsSection() : male ? (beans ? "MNoFunds" : "MNoFunds2") : (beans ? "FNoFunds" : "FNoFunds2"); break;
                case EVendorSpeakSituation.VSS_VendorSolicitPlayer:
                    section = VendorActor == null ? GetFGSolicitItemSection() : male ? "MSolItem" : "FSolItem"; break;
                case EVendorSpeakSituation.VSS_PlayerAccept: section = "PAcptPur"; break;
                case EVendorSpeakSituation.VSS_PlayerDecline: section = "PDecPur"; break;
                case EVendorSpeakSituation.VSS_VendorSoldItem:
                    section = VendorActor == null ? GetFGSoldItemSection() : male ? "MItmSold" : "FItmSold"; break;
                case EVendorSpeakSituation.VSS_VendorSoldItemNot:
                    section = VendorActor == null ? GetFGDidNotSellItemSection() : male ? "MItmNotSold" : "FItmNotSold"; break;
            }
            int.TryParse(XLevel.Localize(section, "Count", "Vendor"), out int count);
            string dlgTag = XLevel.Localize(section, "Line" + Rand(count), "Vendor");
            KWPawn speaker;
            string caps = (dlgTag ?? "").ToUpperInvariant();
            if (Situation == EVendorSpeakSituation.VSS_PlayerAccept || Situation == EVendorSpeakSituation.VSS_PlayerDecline) speaker = Level.PlayerHeroActor as KWPawn;
            else if (caps.Contains("_FRE_")) speaker = Fred;
            else if (caps.Contains("_GEO_")) speaker = George;
            else speaker = VendorActor;
            AnimName = new Name((speaker != null && (speaker == Fred || speaker == George) ? "Talk0" : "ConversationTalk0") + (Rand(4) + 1));
            speaker?.PlayAnim(AnimName, 1f, 0.5f);
            switch (Situation)
            {
                case EVendorSpeakSituation.VSS_InsufficientFunds:
                case EVendorSpeakSituation.VSS_VendorSolicitPlayer:
                case EVendorSpeakSituation.VSS_VendorSoldItem:
                case EVendorSpeakSituation.VSS_VendorSoldItemNot:
                    AnimName = new Name("ConversationListen0" + (Rand(3) + 1));
                    (Level.PlayerHeroActor as KWPawn)?.PlayAnim(AnimName, 1f, 0.5f);
                    break;
                default:
                    if (VendorActor == null)
                    {
                        AnimName = new Name("Listen0" + (Rand(3) + 1)); Fred?.PlayAnim(AnimName, 1f, 0.5f);
                        AnimName = new Name("Listen0" + (Rand(3) + 1)); George?.PlayAnim(AnimName, 1f, 0.5f);
                    }
                    else { AnimName = new Name("ConversationListen0" + (Rand(3) + 1)); VendorActor.PlayAnim(AnimName, 1f, 0.5f); }
                    break;
            }
            // Speaker.DeliverLocalizedDialog — Accessed None (0) without a speaker (an empty section: GetFGSoldItemSection).
            return speaker?.DeliverLocalizedDialog(dlgTag, true, 0f, "BumpDialog", null, true) ?? 0f;
        }

        public virtual bool NeedsInstructions() => (Level.InventoryCarrierPawn as harry)?.bSaidVendorInstructions == false;

        public virtual float GiveInstructions()
        {
            if (Level.InventoryCarrierPawn is harry h) h.bSaidVendorInstructions = true;
            return Duration;
        }

        public virtual string GetFGInsufficientFundsSection() =>
            item.CurrencyType == WizardCardManager.ECurrency.Jellybeans ? "FGNoBeans" : item.CurrencyType == WizardCardManager.ECurrency.CauldronCakes ? "FGNoCakes" : "FGNoPasties";

        /// <summary>GetFGSolicitItemSection: the portrait password's "PortPassSol" (the wizard-card sets' sections need
        /// VI_WizardCard, not ported: "WCGenSol"); the chocolate frog's "ChocSol"; else "GenSol".</summary>
        public virtual string GetFGSolicitItemSection()
        {
            switch (item)
            {
                case VI_PortraitPassword _: return "PortPassSol";
                case VI_ChocolateFrog _: return "ChocSol";
                case VI_WizardCard _: return "WCGenSol";   // and its subclasses VI_StudentWizardCard / VI_FinalWizardCard
                default: return "GenSol";
            }
        }

        public virtual string GetFGSoldItemSection() => "";
        public virtual string GetFGDidNotSellItemSection() => "";

        public partial class CommenceTransaction
        {
            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                switch (pc)
                {
                    case 0:
                        var hero = self.Level.PlayerHeroActor as KWPawn;
                        if (self.VendorActor == null)
                        {
                            foreach (var fg in new KWPawn[] { self.Fred, self.George })
                                if (fg != null) { fg.HeadLookEnable(true); fg.HeadLookSetParameters(true, false); fg.HeadLookLockOnActor(hero); }
                            if (hero != null) { hero.HeadLookEnable(true); hero.HeadLookSetParameters(true, false); hero.HeadLookLockOnActor(self.item); }
                        }
                        else { self.VendorActor.HeadLookEnable(true); self.VendorActor.HeadLookSetParameters(true, false); self.VendorActor.HeadLookLockOnActor(hero); }
                        self.Duration = self.VendorSpeak(EVendorSpeakSituation.VSS_VendorSolicitPlayer);
                        self.Sleep(self.Duration + 0.5f);
                        return 1;
                    case 1:
                        self.GotoState("AuthorizeTransaction");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class AuthorizeTransaction
        {
            public override void AcceptTransaction(VendorManager self)
            {
                if (self.VendorActor != null) self.VendorActor.AcceptTransaction();
                self.GotoState("SaleAccepted");
            }

            public override void DeclineTransaction(VendorManager self)
            {
                if (self.VendorActor != null) self.VendorActor.DeclineTransaction();
                self.GotoState("SaleDeclined");
            }

            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                if (pc != 0) return Stop;
                if (self.NeedsInstructions()) self.GiveInstructions();
                CutLog.Add(self.XLevel, "VendorManager ClientOpenMenu HGame.HPPageVendor");
                self.bPageOpen = true;   // ClientOpenMenu("HGame.HPPageVendor"), see the file note
                return Stop;
            }
        }

        public partial class SaleAccepted
        {
            public override void BeginState(Actor a)
            {
                var self = (VendorManager)a;
                self.AmtCurrencyToAnimate = 0;
                switch (self.item.CurrencyType)
                {
                    case WizardCardManager.ECurrency.Jellybeans: self.HudItem = 1; self.InvCollection = typeof(JellybeanCollection); break;      // class'Jellybean'.default.HudItem
                    case WizardCardManager.ECurrency.CauldronCakes: self.HudItem = 10; self.InvCollection = typeof(CauldronCakeCollection); break;
                    default: self.HudItem = 11; self.InvCollection = typeof(PumpkinPastyCollection); break;
                }
                Hp3Game.HudOf(self.Level.PlayerHeroActor?.Controller as PlayerController)?.FadeHudItemIn(self.HudItem);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (VendorManager)a;
                if (self.AmtCurrencyToAnimate <= 0) return;
                int n = Math.Clamp((int)(self.item.cost * DeltaTime / 1.5f), 1, self.AmtCurrencyToAnimate);
                self.AmtCurrencyToAnimate -= n;
                (self.Level.InventoryCarrierPawn as KWPawn)?.AddToInventoryCollection(self.InvCollection, -n);
            }

            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                switch (pc)
                {
                    case 0:
                        self.Duration = self.VendorSpeak(EVendorSpeakSituation.VSS_PlayerAccept);
                        self.TimeDoneSpeaking = self.Level.TimeSeconds + self.Duration;
                        self.AmtCurrencyToAnimate = self.item.cost;
                        return 1;
                    case 1:   // while ( AmtCurrencyToAnimate > 0 ) Sleep(0.5);
                        if (self.AmtCurrencyToAnimate > 0) { self.Sleep(0.5f); return 1; }
                        Hp3Game.HudOf(self.Level.PlayerHeroActor?.Controller as PlayerController)?.FadeHudItemOut(self.HudItem);
                        if (self.VendorActor == null) self.item.Purchased();
                        return 2;
                    case 2:   // while ( Level.TimeSeconds < TimeDoneSpeaking ) Sleep(1.0);
                        if (self.Level.TimeSeconds < self.TimeDoneSpeaking) { self.Sleep(1f); return 2; }
                        self.Duration = self.VendorSpeak(EVendorSpeakSituation.VSS_VendorSoldItem);
                        self.Sleep(self.Duration + 0.5f);
                        return 3;
                    case 3:
                        self.GotoState("Cleanup");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class SaleDeclined
        {
            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                switch (pc)
                {
                    case 0:
                        self.Duration = self.VendorSpeak(EVendorSpeakSituation.VSS_PlayerDecline);
                        self.Sleep(self.Duration + 0.5f);
                        return 1;
                    case 1:
                        self.Duration = self.VendorSpeak(EVendorSpeakSituation.VSS_VendorSoldItemNot);
                        self.Sleep(self.Duration + 0.5f);
                        return 2;
                    case 2:
                        self.item.NotPurchased();
                        self.GotoState("Cleanup");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class InsufficientFunds
        {
            public override void PopupDismissed(VendorManager self)
            {
                self.item.NotPurchased();
                self.GotoState("Cleanup");
            }

            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                switch (pc)
                {
                    case 0:
                        self.Duration = self.VendorSpeak(EVendorSpeakSituation.VSS_InsufficientFunds);
                        self.Sleep(self.Duration / 2f);
                        return 1;
                    case 1:
                        CutLog.Add(self.XLevel, "VendorManager ClientOpenMenu HGame.HPPageVendor (insufficient funds)");
                        self.bPageOpen = true;
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class Cleanup
        {
            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                if (pc != 0) return Stop;
                var hero = self.Level.PlayerHeroActor;
                if (hero?.Controller != null) hero.Controller.bFire = 0;
                if (self.VendorActor == null)
                {
                    hero?.GotoState("");
                    if (hero?.Controller != null) hero.Controller.GotoState(self.OldControllerState.IsNone ? "" : self.OldControllerState.Text);
                    (hero as KWPawn)?.HeadLookEnable(false);
                    self.Fred?.HeadLookEnable(false);
                    self.George?.HeadLookEnable(false);
                }
                else { self.VendorActor.HeadLookEnable(false); self.VendorActor.Cleanup(); }
                Hp3Game.BumpLineMgr(self.XLevel)?.EnableBumpLines(true);
                CutLog.Add(self.XLevel, "VendorManager Cleanup");
                self.GotoState("Idle");
                return Stop;
            }
        }
    }

    public partial class VendorItem
    {
        /// <summary>VendorItem.Bump: a main player's bump (the game state reached) starts a transaction.</summary>
        public void VendorItemBump(Actor Other)
        {
            if (Other is Pawn p && p.bIsMainPlayer && Hp3Game.GetNumericGameState(XLevel) >= GameStateAvailable)
            {
                VendorActor = null;
                GotoState("DoingVendorTransaction");
            }
        }

        public virtual void Purchased()
        {
            PlaySound(PurchasedSound, SoundSlot.None);
            bHidden = true;
            SetCollision(false, false, false);
            if (RespawnTime > 0f) SetTimer(RespawnTime, false);
            CutLog.Add(XLevel, $"{ObjectName} Purchased");
            GotoState("PostTransaction");
        }

        public virtual void NotPurchased() => GotoState("PostTransaction");

        public override void Global_Timer() => Reload();

        public virtual void Reload()
        {
            if (!IsValid()) return;
            PlaySound(ReloadedSound, SoundSlot.None);
            bHidden = false;
            SetCollision(true, true, true);
        }

        public virtual bool IsValid() => true;

        public partial class DoingVendorTransaction
        {
            public override void BeginState(Actor a) => Hp3Game.VendorManagerOf(a.XLevel)?.InitiateTransaction(((VendorItem)a).VendorActor, (VendorItem)a, 1);
        }

        public partial class PostTransaction
        {
            public override void BeginState(Actor a)
            {
                var self = (VendorItem)a;
                var hero = self.Level.PlayerHeroActor;
                self.PostTransactionDistance = hero != null ? (hero.Location - self.Location).Size() : 0f;
                self.LastDistCheck = self.Level.TimeSeconds;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (VendorItem)a;
                if (self.Level.TimeSeconds - self.LastDistCheck <= 0.3f) return;
                self.LastDistCheck = self.Level.TimeSeconds;
                var hero = self.Level.PlayerHeroActor;
                float dist = hero != null ? (hero.Location - self.Location).Size() : 0f;
                if (dist - self.PostTransactionDistance > 30f) self.GotoState("");
            }
        }
    }

    public partial class VI_PortraitPassword
    {
        /// <summary>VI_PortraitPassword.PreBeginPlay: LastCheckTime only — it does not call Super.PreBeginPlay, so the
        /// scroll keeps its placed yaw, does not spin and is not hidden by GameStateAvailable at load (as in the script).</summary>
        public override void Global_PreBeginPlay() => LastCheckTime = Level.TimeSeconds;

        public override void Global_Bump(Actor Other) => VendorItemBump(Other);

        public override void PrepareForSale() => LoadCostAndCurrency();

        /// <summary>PostPersistentDataRestored: AddVendor; a scroll beyond the passwords left is hidden and uncounted. The
        /// simulation calls it with the other restored actors (CutFactory.SendPlayerStartEvent).</summary>
        public virtual void PostPersistentDataRestored()
        {
            var ppm = Hp3Game.PortraitPasswordManagerOf(XLevel);
            ppm.AddVendor();
            if (IsValid()) LoadCostAndCurrency();
            else
            {
                ppm.RemoveVendor();
                bHidden = true;
                SetCollision(false, false, false);
            }
        }

        public override bool IsValid()
        {
            var ppm = Hp3Game.PortraitPasswordManagerOf(XLevel);
            return ppm.NumAvailable() >= ppm.GetVendorCount();
        }

        public override void Purchased()
        {
            var ppm = Hp3Game.PortraitPasswordManagerOf(XLevel);
            int pwd = ppm.GetNextPortraitPwd();
            if (pwd >= 0) ppm.AddPassword(pwd);
            CutLog.Add(XLevel, $"{ObjectName} password {(HGame.EPortraitPassword)Math.Max(pwd, 0)} bought ({ppm.GetOwnedPortraitPasswordCount()}/8)");
            base.Purchased();
        }

        public override void Reload()
        {
            base.Reload();
            var ppm = Hp3Game.PortraitPasswordManagerOf(XLevel);
            if (IsValid()) LoadCostAndCurrency();
            else { ppm.RemoveVendor(); Destroy(); }
        }

        public virtual void LoadCostAndCurrency()
        {
            var ppm = Hp3Game.PortraitPasswordManagerOf(XLevel);
            int pwd = ppm.GetNextPortraitPwd();
            if (pwd < 0) return;   // all eight owned: the script reads PortraitPasswords[-1] (Accessed out of bounds: 0, Jellybeans)
            cost = ppm.GetCost(pwd);
            CurrencyType = (WizardCardManager.ECurrency)ppm.GetCurrency(pwd);
        }
    }
}
