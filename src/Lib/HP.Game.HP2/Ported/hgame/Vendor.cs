using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// H2.4: vendors — hgame.Characters' vendor side (VendorInit dialog table, lure / out-of-stock pop-ups, Bump → engage,
// prices, stock, the purchase spawn) and hgame.VendorManager (the engage conversation, the Yes/No vendor bar, the bean
// count-down, give, disengage). The vendor bar's drawing and its mouse hit test are presentation; see harry.VendorBarPointer.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// Not the original (seam): which vendor-bar button the player's pointer is over (0 none, 1 Yes, 2 No). The original
        /// tests the console's MouseX/Y (scaled by GUIScale) against the bar layout it drew last frame
        /// (VendorManager.IsMouseOverVendorButton); drawing and the pointer are the presentation's, which sets this.
        /// </summary>
        [NonSnapshot] public byte VendorBarPointer;

        /// <summary>
        /// Not the original (seam): HPConsole.bVendorBar (with bUWindowActive and the viewport's Windows mouse) — the vendor
        /// bar is up; the console is the viewport's, here a flag on its player.
        /// </summary>
        public bool bConsoleVendorBar;

        /// <summary>hgame.harry.StartVendorEngagement.</summary>
        public virtual void StartVendorEngagement(VendorManager VManager)
        {
            CurrVendorManager = VManager;
            bKeepStationary = true;
        }

        /// <summary>hgame.harry.EndVendorEngagement.</summary>
        public virtual void EndVendorEngagement()
        {
            CurrVendorManager = null;
            bKeepStationary = false;
        }

        /// <summary>hgame.harry.InFrontOfHarry: within 512 uu (128 in height) and within 60° of the camera's forward.</summary>
        public virtual bool InFrontOfHarry(Actor A)
        {
            if ((Location - A.Location).Size() > 512f) return false;
            if (Math.Abs(Location.Z - A.Location.Z) > 128f) return false;
            var cdir = Cam != null ? Cam.vForward : Rotation.Vector();
            cdir.Z = 0f;
            var adir = A.Location - Location;
            adir.Z = 0f;
            float cos = Vector.Dot(cdir, adir) / (cdir.Size2D() * adir.Size2D());
            return cos > 0.5f;
        }
    }

    public partial class HPHud
    {
        /// <summary>hgame.HPHud.RegisterVendorManager (the HUD draws its bar).</summary>
        public virtual void RegisterVendorManager(VendorManager VManager) => CurrVendorManager = VManager;
    }

    public partial class StatusItemWizardCards
    {
        /// <summary>hgame.StatusItemWizardCards.GetFirstVendorCardId: the first vendor-owned card before the first empty slot.</summary>
        public virtual bool GetFirstVendorCardId(ref int nCardId)
        {
            for (int i = 0; i < 50; i++)
            {
                if (WizardCards[i].nId == 0) { nCardId = 0; return false; }
                if (WizardCards[i].Owner == ECardOwner.CardOwner_Vendor) { nCardId = WizardCards[i].nId; return true; }
            }
            nCardId = 0;
            return false;
        }

        /// <summary>hgame.StatusItemWizardCards.GetFirstVendorCardIdAndClass.</summary>
        public virtual bool GetFirstVendorCardIdAndClass(ref int nCardId, ref Type classWC)
        {
            if (!GetFirstVendorCardId(ref nCardId)) return false;
            classWC = GetCardClassFromId(nCardId);
            return classWC != null;
        }
    }

    public partial class Characters
    {
        harry PlayerH => Level?.PlayerHarryActor as harry;

        /// <summary>hgame.Characters.VendorInit: the vendor's dialog IDs by VendorDialogSet (a second generic female selling cards
        /// uses the first's set); a duel vendor's set is replaced (not-enough-beans and instructions only).</summary>
        public virtual void VendorInit()
        {
            if (VendorDialogSet == EVendorDialog.VDialog_GenericFemale2 && (CharacterSells == ESells.Sells_BronzeCards || CharacterSells == ESells.Sells_SilverCards))
                VendorDialogSet = EVendorDialog.VDialog_GenericFemale1;
            switch (VendorDialogSet)
            {
                case EVendorDialog.VDialog_FredWeasley:
                    SetDialog("PC_Frd_Vendor_01", "PC_Frd_Vendor_37", "", "PC_Frd_Vendor_74", "PC_Frd_Vendor_08", "PC_Frd_Vendor_32", "PC_Frd_Vendor_47",
                        "PC_Frd_Vendor_20", "PC_Frd_Vendor_56", "PC_Frd_Vendor_14", "PC_Frd_Vendor_26", "PC_Frd_Vendor_85", "", "PC_Nar_Vendor_88", "PC_Hry_Vendor_07");
                    break;
                case EVendorDialog.VDialog_GeorgeWeasley:
                    SetDialog("PC_Grg_Vendor_02", "", "PC_Grg_Vendor_38", "PC_Grg_Vendor_48", "PC_Grg_Vendor_09", "PC_Grg_Vendor_32", "PC_Grg_Vendor_75",
                        "PC_Grg_Vendor_21", "PC_Grg_Vendor_57", "PC_Grg_Vendor_15", "PC_Grg_Vendor_27", "PC_Grg_Vendor_86", "", "PC_Nar_Vendor_88", "PC_Hry_Vendor_07");
                    break;
                case EVendorDialog.VDialog_GenericMale1:
                    SetDialog("PC_Gv1_Vendor_03", "", "", "PC_Gv1_Vendor_39", "PC_Gv1_Vendor_10", "PC_Gv1_Vendor_33", "PC_Gv1_Vendor_43",
                        "PC_Gv1_Vendor_22", "PC_Gv1_Vendor_52", "PC_Gv1_Vendor_16", "PC_Gv1_Vendor_28", "PC_Gv1_Vendor_80", "", "PC_Nar_Vendor_88", "PC_Hry_Vendor_07");
                    break;
                case EVendorDialog.VDialog_GenericMale2:
                    SetDialog("PC_Gv2_Vendor_04", "", "", "PC_Gv2_Vendor_40", "PC_Gv2_Vendor_11", "PC_Gv2_Vendor_34", "PC_Gv2_Vendor_44",
                        "PC_Gv2_Vendor_23", "PC_Gv2_Vendor_53", "PC_Gv2_Vendor_17", "PC_Gv2_Vendor_29", "PC_Gv2_Vendor_81", "", "PC_Nar_Vendor_88", "PC_Hry_Vendor_07");
                    break;
                case EVendorDialog.VDialog_GenericFemale1:
                    SetDialog("PC_Gv3_Vendor_05", "", "", "PC_Gv3_Vendor_41", "PC_Gv3_Vendor_12", "PC_Gv3_Vendor_35", "PC_Gv3_Vendor_45",
                        "PC_Gv3_Vendor_24", "PC_Gv3_Vendor_54", "PC_Gv3_Vendor_18", "PC_Gv3_Vendor_30", "PC_Gv3_Vendor_82", "", "PC_Nar_Vendor_88", "PC_Hry_Vendor_07");
                    break;
                case EVendorDialog.VDialog_GenericFemale2:
                    SetDialog("PC_Gv4_Vendor_06", "", "", "PC_Gv4_Vendor_42", "PC_Gv4_Vendor_13", "PC_Gv4_Vendor_36", "PC_Gv4_Vendor_46",
                        "PC_Gv4_Vendor_25", "PC_Gv4_Vendor_55", "PC_Gv4_Vendor_19", "PC_Gv4_Vendor_31", "PC_Gv4_Vendor_83", "", "PC_Nar_Vendor_88", "PC_Hry_Vendor_07");
                    break;
                default: break;   // a seller without a set: warning message only
            }
            if (IsDuelVendor())
                SetDialog("", "", "", "", "", "", "", "", "WizardDuel_0005", "", "", "", "", "WizardDuel_0006", "");
        }

        void SetDialog(string lure, string nimbus, string qarmor, string wbark, string fmucus, string bronze, string silver,
            string ranOut, string notEnough, string decline, string done, string outOfStock, string duel, string narrator, string harryAsks)
        {
            VendorDialog.strLureId = lure; VendorDialog.strSellNimbusId = nimbus; VendorDialog.strSellQArmorId = qarmor;
            VendorDialog.strSellWBarkId = wbark; VendorDialog.strSellFMucusId = fmucus; VendorDialog.strSellBronzeCardsId = bronze;
            VendorDialog.strSellSilverCardsId = silver; VendorDialog.strRanOutOfBeansId = ranOut; VendorDialog.strNotEnoughBeansId = notEnough;
            VendorDialog.strDeclineId = decline; VendorDialog.strTransactionDoneId = done; VendorDialog.strOutOfStockId = outOfStock;
            VendorDialog.strSellDuelId = duel; VendorDialog.strNarratorInstrId = narrator; VendorDialog.strHarryWhatYouGotId = harryAsks;
        }

        public virtual string GetVendorHarryInquiryId() => VendorDialog.strHarryWhatYouGotId;
        public virtual string GetVendorInstructionId() => VendorDialog.strNarratorInstrId;
        public virtual string GetVendorLureId() => VendorDialog.strLureId;
        public virtual string GetVendorRanOutOfBeansId() => VendorDialog.strRanOutOfBeansId;
        public virtual string GetVendorNotEnoughBeansId() => VendorDialog.strNotEnoughBeansId;
        public virtual string GetVendorTransactionDoneId() => VendorDialog.strTransactionDoneId;
        public virtual string GetVendorOutOfStockId() => VendorDialog.strOutOfStockId;
        public virtual string GetVendorDeclineId() => VendorDialog.strDeclineId;

        /// <summary>hgame.Characters.GetSellDialogId: the "I have X" line of what the vendor sells.</summary>
        public virtual string GetSellDialogId() => CharacterSells switch
        {
            ESells.Sells_Nimbus2001 => VendorDialog.strSellNimbusId,
            ESells.Sells_QArmor => VendorDialog.strSellQArmorId,
            ESells.Sells_WBark => VendorDialog.strSellWBarkId,
            ESells.Sells_FMucus => VendorDialog.strSellFMucusId,
            ESells.Sells_BronzeCards => VendorDialog.strSellBronzeCardsId,
            ESells.Sells_SilverCards => VendorDialog.strSellSilverCardsId,
            ESells.Sells_Duel => VendorDialog.strSellDuelId,
            _ => null,
        };

        /// <summary>hgame.Characters.PreSaveGame: the vendor manager is not saved.</summary>
        public override void Global_PreSaveGame()
        {
            base.Global_PreSaveGame();
            if (managerVendor != null)
            {
                managerVendor.Destroy();
                managerVendor = null;
            }
        }

        /// <summary>
        /// hgame.Characters.Bump: player 1 (not falling) bumping a vendor with stock (or out of stock): a VendorManager (once),
        /// in lure range, other pop-ups interrupted, the state to return to saved, then the out-of-stock line or the
        /// engagement; anything else is HChar's bump.
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            var h = Level?.PlayerHarryActor;
            if (Other == h && h.Physics != EPhysics.PHYS_Falling && (HaveSomethingToSell() || SellsSomethingButOutOfStock()))
            {
                if (managerVendor == null)
                {
                    managerVendor = (VendorManager)FancySpawn(typeof(VendorManager));
                    managerVendor.SetVendor(this);
                }
                bInLureRange = true;
                InterruptOtherVendorPopup();
                if (IsInVendorPopupState()) StopSound(soundCurrVendorPopup);
                else nameVendorSavedState = GetStateName();
                if (SellsSomethingButOutOfStock()) GotoState("SayOutOfStockLine");
                else
                {
                    managerVendor.DoEngageVendor(nameVendorSavedState);
                    GotoState("VendorEngaged");
                }
            }
            else base.Global_Bump(Other);
        }

        /// <summary>hgame.Characters.InterruptOtherVendorPopup.</summary>
        public virtual void InterruptOtherVendorPopup()
        {
            foreach (var c in AllActors<Characters>()) if (c != this) c.OtherVendorInterruptedPopup();
        }

        /// <summary>hgame.Characters.OtherVendorInterruptedPopup: stop the pop-up line; a pop-up goes back to idling.</summary>
        public virtual void OtherVendorInterruptedPopup()
        {
            StopSound(soundCurrVendorPopup);
            if (IsInVendorPopupState())
            {
                DesiredRotation = rSave;
                GotoState("VendorIdle");
            }
        }

        public virtual bool IsInVendorPopupState() => IsInState("SayVendorLureLine") || IsInState("SayOutOfStockLine");

        /// <summary>hgame.Characters.GetSellingPrice: fixed prices; cards a random price in their range; a duel its beans.</summary>
        public virtual int GetSellingPrice() => CharacterSells switch
        {
            ESells.Sells_Nimbus2001 => nPriceNimbus2001,
            ESells.Sells_QArmor => nPriceQArmor,
            ESells.Sells_WBark => nPriceWBark,
            ESells.Sells_FMucus => nPriceFMucus,
            ESells.Sells_BronzeCards => (int)RandRange(nPriceBronzeCardsMin, nPriceBronzeCardsMax),
            ESells.Sells_SilverCards => (int)RandRange(nPriceSilverCardsMin, nPriceSilverCardsMax),
            ESells.Sells_Duel => DuelBeans,
            _ => 0,
        };

        /// <summary>hgame.Characters.HaveSomethingToSell: nothing to Goyle-Harry; the broom/armour once; ingredients in stock;
        /// a vendor-owned card; a duel vendor.</summary>
        public virtual bool HaveSomethingToSell()
        {
            var h = PlayerH;
            if (h == null || h.bIsGoyle) return false;
            switch (CharacterSells)
            {
                case ESells.Sells_Nimbus2001: return !h.bHaveNimbus2001;
                case ESells.Sells_QArmor: return !h.bHaveQArmor;
                case ESells.Sells_WBark:
                case ESells.Sells_FMucus: return nCurrIngrCount > 0;
                case ESells.Sells_BronzeCards: return IsWizardCardAvailable(typeof(StatusItemBronzeCards));
                case ESells.Sells_SilverCards: return IsWizardCardAvailable(typeof(StatusItemSilverCards));
                case ESells.Sells_Duel: return IsDuelVendor();
                default: return false;
            }
        }

        public virtual bool SellsSomethingButOutOfStock() => CharacterSells != ESells.Sells_Nothing && !HaveSomethingToSell();

        public virtual bool IsWizardCardAvailable(Type classCardItem)
        {
            int n = 0;
            return GetAvailableWizardCardId(classCardItem, ref n);
        }

        /// <summary>hgame.Characters.GetAvailableWizardCardId: Harry's card table's first vendor-owned card of that kind.</summary>
        public virtual bool GetAvailableWizardCardId(Type classCardItem, ref int nId)
        {
            var sg = (StatusGroupWizardCards)PlayerH.managerStatus.GetStatusGroup(typeof(StatusGroupWizardCards));
            return ((StatusItemWizardCards)sg.GetStatusItem(classCardItem)).GetFirstVendorCardId(ref nId);
        }

        /// <summary>
        /// hgame.Characters.Tick: HChar's; ingredient vendors restock (random 2–5) once per GState; a luring vendor checks
        /// every 0.25 s whether Harry came within nLureDistance (2D) with stock, in sight, in front of him and no cut scene
        /// or pop-up running, then says its lure line.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            var h = PlayerH;
            if (h == null) return;
            if (CharacterSells == ESells.Sells_WBark || CharacterSells == ESells.Sells_FMucus)
            {
                if (LastIngrCountUpdateState != h.CurrentGameState)
                {
                    LastIngrCountUpdateState = h.CurrentGameState;
                    if (CharacterSells == ESells.Sells_FMucus) nCurrIngrCount = (int)RandRange(nFMucusInventoryMin, nFMucusInventoryMax);
                    else nCurrIngrCount = (int)RandRange(nWBarkInventoryMin, nWBarkInventoryMax);
                }
            }
            if (bLuringEnabled && !bHidden)
            {
                fLureTick += DeltaTime;
                if (fLureTick >= 0.25f)
                {
                    fLureTick = 0f;
                    var d = h.Location - Location;
                    if (d.Size2D() <= nLureDistance)
                    {
                        if (!bInLureRange && HaveSomethingToSell() && h.LineOfSightTo(this) && h.InFrontOfHarry(this)
                            && !(h.myHUD is HPHud hud && hud.IsCutSceneOrPopupInProgress()))
                        {
                            bInLureRange = true;
                            nameVendorSavedState = GetStateName();
                            GotoState("SayVendorLureLine");
                        }
                    }
                    else bInLureRange = false;
                }
            }
        }

        /// <summary>hgame.Characters.OnHarryCaptured: a vendor pop-up stops and goes back to idling.</summary>
        public virtual void OnHarryCaptured()
        {
            if (!IsInVendorPopupState()) return;
            DesiredRotation = rSave;
            StopSound(soundCurrVendorPopup);
            GotoState("VendorIdle");
        }

        /// <summary>hgame.Characters.GetWeasleyTwin: Fred's/George's nearest (2D to Harry) twin; None for anyone else.</summary>
        public virtual Characters GetWeasleyTwin()
        {
            Type twin = this is GeorgeWeasley ? typeof(FredWeasley) : this is FredWeasley ? typeof(GeorgeWeasley) : null;
            if (twin == null) return null;
            Characters nearest = null;
            float best = 0f;
            var hl = Level.PlayerHarryActor.Location;
            foreach (var w in AllActors<Characters>())
            {
                if (!twin.IsInstanceOfType(w)) continue;
                float d = (hl - w.Location).Size2D();
                if (nearest == null || d < best) { best = d; nearest = w; }
            }
            return nearest;
        }

        /// <summary>
        /// hgame.Characters.MakePurchase: the bought item (broom/armour flags; ingredient stock −1; the first vendor card)
        /// spawned in front of the vendor with a flash, thrown sideways (random 45–100° off the line to Harry, 100–400 uu/s)
        /// and falling; a sold card becomes owner None (Harry gets it by picking it up); the spawn sound.
        /// </summary>
        public virtual void MakePurchase()
        {
            Type classSpawn = null;
            int nWizardCardId = 0;
            StatusItemWizardCards siWizardCards = null;
            var h = PlayerH;
            switch (CharacterSells)
            {
                case ESells.Sells_Nimbus2001: h.bHaveNimbus2001 = true; classSpawn = typeof(VendorNimbusBroom); break;
                case ESells.Sells_QArmor: h.bHaveQArmor = true; classSpawn = typeof(QArmor); break;
                case ESells.Sells_WBark: classSpawn = typeof(WiggentreeBark); --nCurrIngrCount; break;
                case ESells.Sells_FMucus: classSpawn = typeof(FlobberwormMucus); --nCurrIngrCount; break;
                case ESells.Sells_BronzeCards:
                    siWizardCards = (StatusItemWizardCards)h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards));
                    siWizardCards.GetFirstVendorCardIdAndClass(ref nWizardCardId, ref classSpawn);
                    break;
                case ESells.Sells_SilverCards:
                    siWizardCards = (StatusItemWizardCards)h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemSilverCards));
                    siWizardCards.GetFirstVendorCardIdAndClass(ref nWizardCardId, ref classSpawn);
                    break;
                default: break;
            }
            if (classSpawn == null) return;
            var ph = PlayerHarry ?? h;   // HPawn.PlayerHarry
            var vSpawnLoc = Location;
            vSpawnLoc.Z += CollisionHeight / 4f;
            vSpawnLoc += (ph.Location - Location).SafeNormal() * (CollisionRadius + 10f);
            vSpawnLoc.Z += CollisionHeight / 4f;
            Spawn(typeof(HP.Game.HP2.HPParticle.Spawn_flash_2), null, default, vSpawnLoc, new Rotator(0, 0, 0));
            var obj = FancySpawn(classSpawn, null, default, vSpawnLoc);
            var r = (ph.Location - Location).Rotation();
            float yawChange = RandRange(8192f, 18205f);
            if (Rand(2) == 0) yawChange = -yawChange;
            r.Yaw += (int)yawChange;
            var dir = r.Vector().SafeNormal();
            if (obj != null)
            {
                obj.Velocity = dir * RandRange(100f, 400f);
                obj.SetPhysics(EPhysics.PHYS_Falling);
            }
            if (CharacterSells == ESells.Sells_BronzeCards || CharacterSells == ESells.Sells_SilverCards)
                siWizardCards.SetCardOwner(nWizardCardId, StatusItemWizardCards.ECardOwner.CardOwner_None);
            string snd = CharacterSells switch
            {
                ESells.Sells_Nimbus2001 or ESells.Sells_QArmor => "HPSounds.Magic_sfx.vendor_spawn_quid",
                ESells.Sells_BronzeCards or ESells.Sells_SilverCards or ESells.Sells_Duel => "HPSounds.Magic_sfx.vendor_spawn_WC",
                _ => "HPSounds.Magic_sfx.vendor_spawn_ingred",
            };
            PlaySound(new ObjRef(snd));
        }

        /// <summary>hgame.Characters.GetTalkAnimName: Rand(3) → both hands, left, left (as the original).</summary>
        public virtual Name GetTalkAnimName() => Rand(3) == 0 ? new Name("talk_bothhands") : new Name("talk_lhand");

        /// <summary>
        /// hgame.Characters.SayPopupLine: the line's voice (AllDialog.ID, radius 10000, 2D) or Len·0.01+3 s, the subtitle on
        /// player 1's HUD, a TimedCue 0.5 s after it, the gesture blended on the upper body.
        /// </summary>
        public virtual void SayPopupLine(string strDialogID, string strCue, Name nameAnim)
        {
            string strDialog = XLevel.Localize("all", strDialogID, "HPdialog");
            float fSoundLen;
            if (XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + strDialogID, out var snd, out float dur))
            {
                soundCurrVendorPopup = snd;
                fSoundLen = dur;
                // Not the original: Disable3D (KW PlaySound option) is not modelled by the sound event (presentation).
                PlaySound(snd, SoundSlot.Misc, null, false, 10000f);
            }
            else
            {
                soundCurrVendorPopup = default;
                fSoundLen = Len(strDialog) * 0.01f + 3.0f;
            }
            strDialog = HandleFacialExpression(strDialog, UMath.Ftol(fSoundLen));
            Level.PlayerHarryActor.HudSetSubtitleText(strDialog, fSoundLen);
            var tcue = Spawn<TimedCue>();
            if (tcue != null)
            {
                tcue.CutNotifyActor = this;
                tcue.SetupTimer(fSoundLen + 0.5f, strCue);
            }
            PlayAnim(nameAnim, 1f, 0.75f, EAnimType.AT_Combine);
        }

        /// <summary>hgame.Characters.IsDuelVendor: sells duels with a rank 1–10.</summary>
        public virtual bool IsDuelVendor() => CharacterSells == ESells.Sells_Duel && DuelRank > 0 && DuelRank <= 10;

        /// <summary>state hgame.Characters.VendorGive: the give animation, the item 0.75 s in, then the cue.</summary>
        public partial class VendorGive
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (Characters)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(new Name("vendor_give"), 1.4f, 0.4f);
                        self.Sleep(0.75f);
                        return 100;
                    case 100:
                        self.MakePurchase();
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.CutNotifyActor?.CutCue(self.strCueVendorGive);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>The pop-up states' common code: the twin idles and faces Harry, the line, then keep facing Harry.</summary>
        static int PopupCode(Characters self, int pc, Func<Characters, (string id, string cue, Name anim)> line)
        {
            var h = self.Level.PlayerHarryActor;
            switch (pc)
            {
                case 0:
                    self.WeasleyTwin = self.GetWeasleyTwin();
                    if (self.WeasleyTwin != null)
                    {
                        self.WeasleyTwin.GotoState("stateIdle");
                        self.WeasleyTwin.TurnToward(h);
                    }
                    var l = line(self);
                    self.SayPopupLine(l.id, l.cue, l.anim);
                    goto case 1;
                case 1:   // keep_facing_harry
                    if (!self.IsAnimating())
                    {
                        self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                        self.LoopAnim(self.CurrIdleAnimName, 1f, 0.4f);
                    }
                    self.TurnToward(h);
                    return 100;
                case 100:
                    self.WeasleyTwin?.TurnToward(h);
                    return 1;
            }
            return StateNode.Stop;
        }

        static void PopupDone(Characters self)
        {
            self.DesiredRotation = self.rSave;
            self.GotoState("VendorIdle");
            if (self.WeasleyTwin != null)
            {
                self.WeasleyTwin.DesiredRotation = self.WeasleyTwin.rSave;
                self.WeasleyTwin.GotoState("VendorIdle");
            }
        }

        /// <summary>state hgame.Characters.SayVendorLureLine: the lure line (wave), facing Harry; back to idling after it.</summary>
        public partial class SayVendorLureLine
        {
            static readonly string[] _labels = { "Begin", "keep_facing_harry" };
            public override string[] Labels => _labels;
            public override void CutCue(Actor self, string cue) { if (EqI(cue, strCUE_LURING_DONE)) PopupDone((Characters)self); }
            public override void BeginState(Actor self) => ((Characters)self).InterruptOtherVendorPopup();
            public override void EndState(Actor self) { }
            public override int Code(Actor a, int pc) => PopupCode((Characters)a, pc, c => (c.VendorDialog.strLureId, strCUE_LURING_DONE, new Name("wave")));
        }

        /// <summary>state hgame.Characters.SayOutOfStockLine: the out-of-stock line, facing Harry; back to idling after it.</summary>
        public partial class SayOutOfStockLine
        {
            static readonly string[] _labels = { "Begin", "keep_facing_harry" };
            public override string[] Labels => _labels;
            public override void CutCue(Actor self, string cue) { if (EqI(cue, strCUE_OUT_OF_STOCK_DONE)) PopupDone((Characters)self); }
            public override void BeginState(Actor self) => ((Characters)self).InterruptOtherVendorPopup();
            public override void EndState(Actor self) { }
            public override int Code(Actor a, int pc) => PopupCode((Characters)a, pc, c => (c.VendorDialog.strOutOfStockId, strCUE_OUT_OF_STOCK_DONE, c.GetTalkAnimName()));
        }

        /// <summary>
        /// state hgame.Characters.VendorIdle: a visible seller (not a duel vendor) holds a half-size jellybean in its hand
        /// (moved to the weapon bone each tick) and loops vendor_idle at a random rate; others go to stateIdle.
        /// </summary>
        public partial class VendorIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Characters)a;
                if (self.VendorJellybean != null && !self.VendorJellybean.bDeleteMe)
                {
                    self.VendorJellybean.SetLocation(self.WeaponLoc + new Vector(0f, 0f, 4f));
                    self.VendorJellybean.SetRotation(self.WeaponRot);
                }
                self.Global_Tick(DeltaTime);
            }

            public override void BeginState(Actor a)
            {
                var self = (Characters)a;
                if (!self.bHidden && self.CharacterSells != ESells.Sells_Nothing && !self.IsDuelVendor())
                {
                    var jb = (Jellybean)self.FancySpawn(typeof(Jellybean), self, default, default, self.Rotation);
                    self.VendorJellybean = jb;
                    if (jb == null) return;   // Accessed None in the original
                    jb.bPersistent = false;
                    jb.bAlignBottom = false;
                    jb.bRotateToDesired = false;
                    jb.SetPhysics(EPhysics.PHYS_None);
                    jb.SetCollision(false, false, false);
                    jb.DrawScale = 0.5f;
                }
                else self.GotoState("stateIdle");
            }

            public override void EndState(Actor a)
            {
                var self = (Characters)a;
                if (self.VendorJellybean != null) self.VendorJellybean.Destroy();
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Characters)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(new Name("vendor_idle"), self.RandRange(0.75f, 1.3f), 0.2f);
                        self.FinishAnim();
                        return 0;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.VendorManager (rendering of the vendor bar excluded).</summary>
    public partial class VendorManager
    {
        harry H => Level.PlayerHarryActor as harry;

        public virtual void SetVendor(Characters V) => Vendor = V;

        /// <summary>hgame.VendorManager.PlayerInput (event, outside the transaction): nothing.</summary>
        public virtual void Global_PlayerInput(float DeltaTime) { }

        /// <summary>
        /// hgame.VendorManager.DoEngageVendor: the vendor's cut name becomes TempVendorCutName (the original keeps the old
        /// one only when it was empty), the HUD and Harry register the manager, the bean counter stays on screen, Harry, his
        /// camera and the vendor are captured with this manager as their cue target, the price is fixed, EngageVendor. The
        /// vendor-bar textures and the Yes/No strings are the presentation's.
        /// </summary>
        public virtual void DoEngageVendor(Name nameSaveState)
        {
            nameVendorSavedState = nameSaveState;
            if (string.IsNullOrEmpty(Vendor.CutName)) strVendorSavedCutName = Vendor.CutName;
            Vendor.CutName = strTEMP_VENDOR_CUT_NAME;
            // The vendor bar's textures (once) and the Yes/No strings (DynamicLoadObject / Localize: references only).
            if (textureVendorBarLeft.IsNone)
            {
                textureVendorBarLeft = new ObjRef("HP2_Menu.Icons.HP2VendorBarLeft");
                textureVendorBarRight = new ObjRef("HP2_Menu.Icons.HP2VendorBarRight");
                textureVendorButtonNormal = new ObjRef("HP2_Menu.Icons.HP2ConfirmYes");
                textureVendorButtonOver = new ObjRef("HP2_Menu.Icons.HP2ConfirmYes_Highlight");
                var item = ItemTextureFor(Vendor.CharacterSells);
                textureItemToSell = item != null ? new ObjRef(item) : default;
            }
            strYes = XLevel.Localize("All", "Shared_Menu_0003", "HPMenu");
            strNo = XLevel.Localize("All", "Shared_Menu_0004", "HPMenu");
            var h = H;
            (h.myHUD as HPHud)?.RegisterVendorManager(this);
            h.StartVendorEngagement(this);
            var sgBeans = h.managerStatus.GetStatusGroup(typeof(StatusGroupJellybeans));
            sgBeans.SetEffectTypeToPermanent();
            sgBeans.SetCutSceneRenderMode(true);
            h.CutNotifyActor = this;
            if (h.Cam != null) h.Cam.CutNotifyActor = this;
            Vendor.CutNotifyActor = this;
            h.CutCommand("CAPTURE");
            h.Cam?.CutCommand("CAPTURE");
            Vendor.CutCommand("CAPTURE");
            nItemsBoughtInCurrTransaction = 0;
            nCurrPrice = Vendor.GetSellingPrice();
            GotoState("EngageVendor");
        }

        /// <summary>hgame.VendorManager.GetAnimParam: a random talk gesture.</summary>
        public virtual string GetAnimParam()
        {
            switch (Rand(3))
            {
                case 0: return strRIGHTHAND_ANIM_PARAM;
                case 1: return strLEFTHAND_ANIM_PARAM;
                default: return strBOTHHANDS_ANIM_PARAM;
            }
        }

        /// <summary>hgame.VendorManager.SetConsoleVendorBarFlags (console bVendorBar / bUWindowActive / Windows mouse).</summary>
        public virtual void SetConsoleVendorBarFlags(bool bSet) { var h = H; if (h != null) h.bConsoleVendorBar = bSet; }

        /// <summary>
        /// hgame.VendorManager.DoCutTalk: no line → the cue at once; a normal vendor's line is a TALK cut command (anims,
        /// indefinite subtitle); a duel vendor's text has no voice (HPMenu text, Len·0.01+3 s through a TimedCue, or an
        /// indefinite subtitle and the cue at once).
        /// </summary>
        public virtual void DoCutTalk(Actor actorTalk, string strDialogID, string strTalkAnimName, string strLoopAnimName, string strIndefiniteParam, string strCue)
        {
            if (string.IsNullOrEmpty(strDialogID)) { CutCue(strCue); return; }
            if (!Vendor.IsDuelVendor())
            {
                actorTalk.CutCommand(strTALK_COMMAND + strDialogID + strTalkAnimName + strLoopAnimName + strIndefiniteParam, strCue);
                return;
            }
            string strDialog = XLevel.Localize("All", strDialogID, "HPMenu");
            float fSoundLen = Len(strDialog) * 0.01f + 3.0f;
            if (string.IsNullOrEmpty(strIndefiniteParam))
            {
                var tcue = Spawn<TimedCue>();
                if (tcue != null)
                {
                    tcue.CutNotifyActor = this;
                    tcue.SetupTimer(fSoundLen + 0.5f, strCue);
                }
                Level.PlayerHarryActor.HudSetSubtitleText(strDialog, fSoundLen);
            }
            else
            {
                Level.PlayerHarryActor.HudSetSubtitleText(strDialog, 0f);
                CutCue(strCue);
            }
        }

        /// <summary>hgame.VendorManager.DoNarratorInstructions: the narrator's SAY line (a duel vendor's: its text).</summary>
        public virtual void DoNarratorInstructions()
        {
            string id = Vendor.GetVendorInstructionId();
            if (string.IsNullOrEmpty(id)) CutCue(strCUE_INSTRUCTIONS);
            else if (Vendor.IsDuelVendor()) DoCutTalk(Level.PlayerHarryActor, id, "", "", strINDEFINITE_TEXT_PARAM, strCUE_INSTRUCTIONS);
            else CutCommand(strSAY_COMMAND + id + strINDEFINITE_TEXT_PARAM, strCUE_INSTRUCTIONS);
        }

        /// <summary>hgame.VendorManager.WantInstructions: the first engagement of the game (travels with Harry), or duels.</summary>
        public virtual bool WantInstructions() => !H.bSaidVendorInstructions || Vendor.IsDuelVendor();

        /// <summary>
        /// hgame.VendorManager.DoDisengageVendor: camera, Harry and vendor released (cue targets cleared), Harry free, the
        /// bean counter back to normal, the vendor (and a Weasley twin) back to VendorIdle facing as before, Idle.
        /// </summary>
        public virtual void DoDisengageVendor()
        {
            var h = H;
            h.Cam?.CutCommand(strRELEASE_COMMAND);
            if (h.Cam != null) h.Cam.CutNotifyActor = null;
            h.CutCommand(strRELEASE_COMMAND);
            h.CutNotifyActor = null;
            Vendor.CutCommand(strRELEASE_COMMAND);
            Vendor.CutNotifyActor = null;
            h.EndVendorEngagement();
            var sgBeans = h.managerStatus.GetStatusGroup(typeof(StatusGroupJellybeans));
            sgBeans.SetEffectTypeToNormal();
            sgBeans.SetCutSceneRenderMode(true);
            Vendor.DesiredRotation = Vendor.rSave;
            Vendor.GotoState("VendorIdle");
            Vendor.CutName = strVendorSavedCutName;
            var twin = Vendor.GetWeasleyTwin();
            if (twin != null)
            {
                twin.DesiredRotation = twin.rSave;
                twin.GotoState("VendorIdle");
            }
            GotoState("Idle");
        }

        /// <summary>hgame.VendorManager.HarryHasEnoughBeans.</summary>
        public virtual bool HarryHasEnoughBeans(int nPrice) =>
            H.managerStatus.GetStatusItem(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans)).nCount >= nPrice;

        // Drawing of the vendor bar (RenderHud / DrawVendorBar) is presentation: Hp2HudRenderer.RenderVendorBar draws it
        // from the textures and strings below (owner feedback L49: the bar was never drawn, so the trade hung).
        public virtual void Global_RenderHud(HP.Game.HP2.Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }
        public virtual void DrawVendorBar(HP.Game.HP2.Engine.Canvas Canvas) { }
        public virtual float GetVendorBarX(HP.Game.HP2.Engine.Canvas Canvas) => 0f;
        public virtual float GetVendorBarY(HP.Game.HP2.Engine.Canvas Canvas) => 0f;

        /// <summary>hgame.VendorManager.GetVendorBarX for a canvas <paramref name="sizeX"/> wide (Canvas.GetHudScaleFactor = SizeX / 640).</summary>
        public static float VendorBarX(float sizeX) => sizeX / 2 - sizeX / 640f * (366.0f / 2);

        /// <summary>hgame.VendorManager.GetVendorBarY.</summary>
        public static float VendorBarY(float sizeX) => sizeX / 640f * 20.0f;

        /// <summary>
        /// hgame.VendorManager.IsMouseOverVendorYes / IsMouseOverVendorNo → IsMouseOverVendorButton (246, 20 / 54, 92 × 25,
        /// scaled and offset by the bar's place; the integer truncations of the original kept) for a pointer at
        /// (<paramref name="mouseX"/>, <paramref name="mouseY"/>) on a canvas <paramref name="sizeX"/> wide: 1 Yes, 2 No, 0
        /// none. The presentation sets <see cref="harry.VendorBarPointer"/> with it.
        /// </summary>
        public static byte VendorButtonAt(float mouseX, float mouseY, float sizeX)
        {
            bool Over(int nLeft, int nTop, int nWidth, int nHeight)
            {
                float f = sizeX / 640f;
                int mx = (int)mouseX, my = (int)mouseY;
                nLeft = (int)(nLeft * f); nTop = (int)(nTop * f); nWidth = (int)(nWidth * f); nHeight = (int)(nHeight * f);
                nLeft = (int)(nLeft + VendorBarX(sizeX));
                nTop = (int)(nTop + VendorBarY(sizeX));
                return mx >= nLeft && mx <= nLeft + nWidth && my >= nTop && my <= nTop + nHeight;
            }
            if (Over(246, 20, 92, 25)) return 1;
            if (Over(246, 54, 92, 25)) return 2;
            return 0;
        }

        /// <summary>The DoEngageVendor texture of the item on sale (by Characters.CharacterSells; None for the rest).</summary>
        public static string ItemTextureFor(Characters.ESells sells)
        {
            switch (sells)
            {
                case Characters.ESells.Sells_Nimbus2001: return "HP2_Menu.Icons.HP2Nimbus2001";
                case Characters.ESells.Sells_QArmor: return "HP2_Menu.Icons.HP2QuidditchArmor";
                case Characters.ESells.Sells_WBark: return "HP2_Menu.Icons.HP2VendorWBark";
                case Characters.ESells.Sells_FMucus: return "HP2_Menu.Icons.HP2VendorFMucus";
                case Characters.ESells.Sells_BronzeCards: return "HP2_Menu.Icons.HP2VendorBronzeCard";
                case Characters.ESells.Sells_SilverCards: return "HP2_Menu.Icons.HP2VendorSilverCard";
                case Characters.ESells.Sells_Duel: return "HP2_Menu.Icons.HP2VendorWizDuel";
                default: return null;
            }
        }

        /// <summary>hgame.VendorManager.IsMouseOverVendorYes. Not the original (seam): the pointer's button comes from the
        /// presentation (<see cref="harry.VendorBarPointer"/>), not from the console mouse and the drawn layout.</summary>
        public virtual bool IsMouseOverVendorYes() => H?.VendorBarPointer == 1;
        /// <summary>hgame.VendorManager.IsMouseOverVendorNo (seam as Yes).</summary>
        public virtual bool IsMouseOverVendorNo() => H?.VendorBarPointer == 2;
        public virtual bool IsMouseOverVendorButton(int nLeft, int nTop, int nWidth, int nHeight) => false;

        /// <summary>hgame.VendorManager.Tick: Actor's; while the console shows the vendor bar it is re-asserted.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (H != null && H.bConsoleVendorBar) SetConsoleVendorBarFlags(true);
        }

        /// <summary>state hgame.VendorManager.EngageVendor: Harry stops and turns to the vendor, the vendor (and twin) to
        /// Harry; then camera on the vendor, Harry's inquiry, the vendor's offer (or out of stock), the instructions once.</summary>
        public partial class EngageVendor
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void CutCue(Actor a, string cue)
            {
                var self = (VendorManager)a;
                var v = self.Vendor;
                var h = self.H;
                if (EqI(cue, strCUE_VENDOR_TURN_DONE))
                {
                    h.Cam?.CutCommand(strFLYTO_COMMAND + v.CutName + " x=80 y=80");
                    h.Cam?.CutCommand(strTARGET_FLYTO_COMMAND + v.CutName + " x=10 z=10", strCUE_CAMERA_IN_POSITION);
                    self.WeasleyTwin = v.GetWeasleyTwin();
                    self.WeasleyTwin?.GotoState("stateIdle");
                }
                else if (EqI(cue, strCUE_CAMERA_IN_POSITION))
                    self.DoCutTalk(h, v.GetVendorHarryInquiryId(), strQUESTION_ANIM_PARAM, "", "", strCUE_HARRY_INQUIRY);
                else if (EqI(cue, strCUE_HARRY_INQUIRY))
                {
                    if (v.HaveSomethingToSell())
                    {
                        if (self.WantInstructions()) self.DoCutTalk(v, v.GetSellDialogId(), self.GetAnimParam(), strVENDOR_WAIT_ANIM_PARAM, "", strCUE_IHAVE_X);
                        else self.DoCutTalk(v, v.GetSellDialogId(), self.GetAnimParam(), strVENDOR_WAIT_ANIM_PARAM, strINDEFINITE_TEXT_PARAM, strCUE_IHAVE_X);
                    }
                    else self.DoCutTalk(v, v.GetVendorOutOfStockId(), self.GetAnimParam(), "", "", strCUE_OUT_OF_STOCK);
                }
                else if (EqI(cue, strCUE_OUT_OF_STOCK)) self.DoDisengageVendor();
                else if (EqI(cue, strCUE_IHAVE_X))
                {
                    if (self.WantInstructions())
                    {
                        self.DoNarratorInstructions();
                        h.bSaidVendorInstructions = true;
                    }
                    else self.GotoState("VendorTransaction");
                }
                else if (EqI(cue, strCUE_INSTRUCTIONS)) self.GotoState("VendorTransaction");
            }

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                if (pc != 0) return Stop;
                var h = self.Level.PlayerHarryActor;
                h.Acceleration = Vector.Zero;
                h.Velocity = new Vector(0f, 0f, h.Velocity.Z);
                var d = self.Vendor.Location - h.Location;
                ((harry)h).TurnTo(h.Location + new Vector(d.X, d.Y, 0f));
                self.Vendor.CutCommand(strFACE_HARRY_COMMAND, strCUE_VENDOR_TURN_DONE);
                self.WeasleyTwin = self.Vendor.GetWeasleyTwin();
                if (self.WeasleyTwin != null)
                {
                    self.WeasleyTwin.GotoState("stateIdle");
                    self.WeasleyTwin.CutCommand(strFACE_HARRY_COMMAND);
                }
                return Stop;
            }
        }

        /// <summary>state hgame.VendorManager.VendorTransaction: the vendor bar is up; LeftMouse (bVendorReply) over Yes buys
        /// (out of stock / not enough beans / MakePurchase), over No ends (done or declined).</summary>
        public partial class VendorTransaction
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void RenderHud(VendorManager self, HP.Game.HP2.Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void CutCue(Actor a, string cue)
            {
                if (EqI(cue, strCUE_TRANSACTION_DONE) || EqI(cue, strCUE_DECLINE_SALE) || EqI(cue, strCUE_OUT_OF_STOCK))
                    ((VendorManager)a).DoDisengageVendor();
            }

            public override void PlayerInput(VendorManager self, float DeltaTime)
            {
                var h = self.H;
                if (!h.bConsoleVendorBar) return;
                var v = self.Vendor;
                if (h.bVendorReply == 1 && self.IsMouseOverVendorYes())
                {
                    h.PlaySound(new ObjRef("HPSounds.menu_sfx.ss_gui_rotatebut_0003"));
                    self.SetConsoleVendorBarFlags(false);
                    if (!v.HaveSomethingToSell()) self.DoCutTalk(v, v.GetVendorOutOfStockId(), self.GetAnimParam(), "", "", strCUE_OUT_OF_STOCK);
                    else if (!self.HarryHasEnoughBeans(self.nCurrPrice)) self.GotoState("NotEnoughBeans");
                    else
                    {
                        self.nItemsBoughtInCurrTransaction++;
                        self.GotoState("MakePurchase");
                    }
                }
                else if (h.bVendorReply == 1 && self.IsMouseOverVendorNo())
                {
                    h.PlaySound(new ObjRef("HPSounds.menu_sfx.ss_gui_rotatebut_0002"));
                    self.SetConsoleVendorBarFlags(false);
                    if (self.nItemsBoughtInCurrTransaction > 0) self.DoCutTalk(v, v.GetVendorTransactionDoneId(), self.GetAnimParam(), "", "", strCUE_TRANSACTION_DONE);
                    else self.DoCutTalk(v, v.GetVendorDeclineId(), self.GetAnimParam(), "", "", strCUE_DECLINE_SALE);
                }
            }

            public override void BeginState(Actor a) => ((VendorManager)a).SetConsoleVendorBarFlags(true);
            public override void EndState(Actor a) => ((VendorManager)a).SetConsoleVendorBarFlags(false);

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                if (pc == 0) self.Vendor.LoopAnim(new Name("vendor_idle2"), self.RandRange(0.8f, 1.2f), 0.2f);
                return Stop;
            }
        }

        /// <summary>
        /// state hgame.VendorManager.MakePurchase: the price is taken off the bean counter over 1.5 s (price / (1.5 · ticks
        /// per second) a tick, at least 1; the tick length is the first Tick's), then the vendor gives the item
        /// (SellVendorItem); after it more to buy → VendorTransaction, else the done and out-of-stock lines → disengage.
        /// </summary>
        public partial class MakePurchase
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (VendorManager)a;
                if (self.fTickDelta > 0f)
                {
                    if (self.nSubtractBeans > 0)
                    {
                        if (self.nSubtractBeans >= self.nMinusBeansPerTick)
                        {
                            self.managerStatus.IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), -self.nMinusBeansPerTick);
                            self.nSubtractBeans -= self.nMinusBeansPerTick;
                        }
                        else
                        {
                            self.managerStatus.IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), -self.nSubtractBeans);
                            self.nSubtractBeans = 0;
                        }
                    }
                }
                else self.fTickDelta = DeltaTime;
            }

            public override void RenderHud(VendorManager self, HP.Game.HP2.Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void CutCue(Actor a, string cue)
            {
                var self = (VendorManager)a;
                var v = self.Vendor;
                if (EqI(cue, strCUE_ITEM_SOLD))
                {
                    if (v.IsDuelVendor()) v.DuelRank = 0;
                    if (!v.HaveSomethingToSell()) self.DoCutTalk(v, v.GetVendorTransactionDoneId(), self.GetAnimParam(), "", "", strCUE_TRANSACTION_DONE);
                    else self.GotoState("VendorTransaction");
                }
                else if (EqI(cue, strCUE_TRANSACTION_DONE)) self.DoCutTalk(v, v.GetVendorOutOfStockId(), self.GetAnimParam(), "", "", strCUE_OUT_OF_STOCK);
                else if (EqI(cue, strCUE_OUT_OF_STOCK)) self.DoDisengageVendor();
            }

            public override void BeginState(Actor a)
            {
                var self = (VendorManager)a;
                self.managerStatus = self.H.managerStatus;
            }

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                switch (pc)
                {
                    case 0:
                        if (self.fTickDelta <= 0f) { self.Sleep(0.1f); return 0; }
                        self.nSubtractBeans = self.nCurrPrice;
                        self.fTicksPerSec = 1.0f / self.fTickDelta;
                        self.nMinusBeansPerTick = (int)(self.nCurrPrice / (1.5f * self.fTicksPerSec));
                        if (self.nMinusBeansPerTick < 1) self.nMinusBeansPerTick = 1;
                        goto case 100;
                    case 100:
                        if (self.nSubtractBeans > 0) { self.Sleep(0.1f); return 100; }
                        var v = self.Vendor;
                        if (v.IsDuelVendor() && v.DuelLevelTrigger != null)
                        {
                            self.H.DuelRankOppon = v.DuelRank;
                            self.H.DuelRankBeans = v.DuelBeans;
                            v.DuelLevelTrigger.ProcessTrigger();
                        }
                        v.CutCommand("SellVendorItem" + self.GetAnimParam(), strCUE_ITEM_SOLD);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.VendorManager.NotEnoughBeans: the not-enough (or ran-out) line, then disengage.</summary>
        public partial class NotEnoughBeans
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void RenderHud(VendorManager self, HP.Game.HP2.Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void CutCue(Actor a, string cue)
            {
                if (EqI(cue, strCUE_RAN_OUT_OF_BEANS) || EqI(cue, strCUE_NOT_ENOUGH_BEANS)) ((VendorManager)a).DoDisengageVendor();
            }

            public override int Code(Actor a, int pc)
            {
                var self = (VendorManager)a;
                if (pc != 0) return Stop;
                var v = self.Vendor;
                if (self.nItemsBoughtInCurrTransaction == 0) self.DoCutTalk(v, v.GetVendorNotEnoughBeansId(), self.GetAnimParam(), "", "", strCUE_NOT_ENOUGH_BEANS);
                else self.DoCutTalk(v, v.GetVendorRanOutOfBeansId(), self.GetAnimParam(), "", "", strCUE_RAN_OUT_OF_BEANS);
                return Stop;
            }
        }
    }
}
