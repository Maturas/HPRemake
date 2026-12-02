using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.HPParticle;
using static HP.Sim.UScript;
using static HP.Sim.UStr;

// H2.9 step 1 (agent hp2potion): potion mixing — the Wiggenweld cauldron (hgame.CauldronMixing), Harry's mixing states
// (hgame.harry.statePotionMixingBegin/Stir/Idle, DoPotionMixing*, GetNearestMixingCauldron), the ingredients
// (FlobberwormMucus, WiggentreeBark) and the potion bottle (WiggenWell, WWellCauldronBottle), drinking a potion
// (harry.DoDrinkWiggenwell, cHarryAnimChannel.stateDrinkWiggenwell), the potion/ingredient HUD groups.
// Sources: work/hp2/src/hgame/{CauldronMixing,WiggenWell,FlobberwormMucus,StatusGroupPotions,StatusGroupPotionIngr,
// cHarryAnimChannel}.uc, hgame.harry. Snape's lesson (Entryhall_hub GSTATE040) is cut-scene data (04040PotionIntro,
// the inline ChestDone2 scene "Cauldron Enable", the cauldron's Event Cauldron1 → 04050PotionTeach) on these classes.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.CauldronMixing: bump (or trigger) with both ingredients → the mixing sequence.</summary>
    public partial class CauldronMixing
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>hgame.CauldronMixing.PostBeginPlay: player 1's ingredient/potion groups and the two ingredient items.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            var ms = PlayerHarry?.managerStatus;
            if (ms == null) return;   // Accessed None in the original (no Harry in the level)
            sgPotionIngr = ms.GetStatusGroup(typeof(StatusGroupPotionIngr));
            sgPotions = ms.GetStatusGroup(typeof(StatusGroupPotions));
            siWiggenBark = sgPotionIngr.GetStatusItem(typeof(StatusItemWiggenBark));
            siFlobberMucus = sgPotionIngr.GetStatusItem(typeof(StatusItemFlobberMucus));
        }

        /// <summary>hgame.CauldronMixing.Trigger: StartMixOn_Trigger cauldrons start when enabled and stocked.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bMixingEnabled && StartMixOn == EStartMixOn.StartMixOn_Trigger && HaveWiggenPotionIngredients()) GotoState("Mixing");
        }

        /// <summary>
        /// hgame.CauldronMixing.Bump: before GSTATE040 a "not available yet" line; else (enabled, StartMixOn_Bump, stocked)
        /// the cauldron's Event (Snape's lesson cauldron: Cauldron1 → 04050PotionTeach) and the mixing. Any bumping actor
        /// counts (the original does not look at Other); the mixing is always player 1's (co-op HD2: puzzles player 1).
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            if (CoopIgnoresBump(Other)) return;   // Not the original (co-op, O2/HD2): Coop.cs
            int nGameState = PlayerHarry.ConvertGameStateToNumber();
            if (nGameState < nPOTIONS_AVAILABLE_STATE) GotoState("CauldronsNotAvailableYet");
            else if (bMixingEnabled && StartMixOn == EStartMixOn.StartMixOn_Bump && HaveWiggenPotionIngredients())
            {
                TriggerEvent(Event, null, null);
                GotoState("Mixing");
            }
        }

        /// <summary>hgame.CauldronMixing.CutCommand: Enable / Disable (the lesson's ChestDone2 scene enables it).</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Enable")) { bMixingEnabled = true; CutNotifyActor?.CutCue(cue); return true; }
            if (EqI(c, "Disable")) { bMixingEnabled = false; CutNotifyActor?.CutCue(cue); return true; }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.CauldronMixing.SetCauldronFX: the neutral or mixed cauldron particles 25 above the cauldron.</summary>
        public virtual void SetCauldronFX(ECauldronFX FX)
        {
            killAttachedParticleFX(0f);
            attachedParticleOffset[0] = new Vector(0f, 0f, TOP_OF_CAULDRON_OFFSET);
            switch (FX)
            {
                case ECauldronFX.CauldronFX_Neutral: attachedParticleClass[0] = typeof(Cauldron_Neutral); break;
                case ECauldronFX.CauldronFX_Mixed: attachedParticleClass[0] = typeof(Cauldron_Mixed); break;
            }
            CreateAttachedParticleFX();
        }

        /// <summary>hgame.CauldronMixing.GetNumPotionsToMake: one potion per bark + mucus pair.</summary>
        public virtual int GetNumPotionsToMake() => System.Math.Min(siWiggenBark.nCount, siFlobberMucus.nCount);

        public virtual bool HaveWiggenPotionIngredients() => siWiggenBark != null && siFlobberMucus != null && siWiggenBark.nCount >= 1 && siFlobberMucus.nCount >= 1;

        /// <summary>state Idle (auto): the neutral bubbles.</summary>
        public partial class Idle
        {
            public override void BeginState(Actor a) => ((CauldronMixing)a).SetCauldronFX(ECauldronFX.CauldronFX_Neutral);
        }

        /// <summary>state CauldronsNotAvailableYet: one of two menu lines as a subtitle (length-timed), then Idle.</summary>
        public partial class CauldronsNotAvailableYet
        {
            public override void CutCue(Actor a, string cue)
            {
                if (EqI(cue, strCUE_CAULDRON_NOT_AVAIL_LINE)) a.GotoState("Idle");
            }

            public override void BeginState(Actor a)
            {
                var self = (CauldronMixing)a;
                string strDialogID = self.Rand(2) == 0 ? "Shared_Menu_0009" : "Shared_Menu_0010";
                string strDialog = self.XLevel.Localize("All", strDialogID, "HPMenu");
                float fSoundLen = Len(strDialog) * 0.01f + 3.0f;
                var tcue = self.Spawn<TimedCue>();
                if (tcue != null)
                {
                    tcue.CutNotifyActor = self;
                    tcue.SetupTimer(fSoundLen + 0.5f, strCUE_CAULDRON_NOT_AVAIL_LINE);
                }
                self.Level.PlayerHarryActor?.HudSetSubtitleText(strDialog, fSoundLen);
            }
        }

        /// <summary>
        /// state Mixing: Harry stops; the inventory groups stay up; each pair of ingredients flies from the HUD into the
        /// cauldron (0.1 s apart; the bark starts from the mucus's HUD spot, as written); Harry stirs 1 s; each potion
        /// rises from the cauldron and flies to the HUD (0.5 s); the mixed bubbles; Harry idles, done; 4.5 s later the
        /// groups go back to normal.
        /// </summary>
        public partial class Mixing
        {
            public override string[] Labels => _begin;

            public override int Code(Actor a, int pc)
            {
                var self = (CauldronMixing)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        h.DoPotionMixingBegin();
                        self.sgPotionIngr.SetEffectTypeToPermanent();
                        self.sgPotions.SetEffectTypeToPermanent();
                        self.sgPotionIngr.SetCutSceneRenderMode(true);
                        self.sgPotions.SetCutSceneRenderMode(true);
                        self.Sleep(0.5f);
                        return 1;
                    case 1:
                        self.vTopOfCauldron = self.Location;
                        self.vTopOfCauldron.Z += 40f;
                        self.nPotionCount = self.GetNumPotionsToMake();
                        self.I = 0;
                        goto case 2;
                    case 2:
                        if (self.I >= self.nPotionCount) goto case 4;
                        self.vFlobberHudLoc = self.sgPotionIngr.GetItemLocation(typeof(StatusItemFlobberMucus), false);
                        self.propTemp = self.FancySpawn(typeof(FlobberwormMucus), null, default, self.vFlobberHudLoc) as HProp;
                        DropIn(self);
                        self.Sleep(0.1f);
                        return 3;
                    case 3:
                        self.vWiggenHudLoc = self.sgPotionIngr.GetItemLocation(typeof(StatusItemWiggenBark), false);
                        // as written: the bark spawns at the mucus's HUD spot (vWiggenHudLoc is computed, not used)
                        self.propTemp = self.FancySpawn(typeof(WiggentreeBark), null, default, self.vFlobberHudLoc) as HProp;
                        DropIn(self);
                        self.Sleep(0.1f);
                        self.I++;
                        return 2;
                    case 4:
                        h.DoPotionMixingStir();
                        self.Sleep(1.0f);
                        return 5;
                    case 5:
                        self.I = 0;
                        goto case 6;
                    case 6:
                        if (self.I >= self.nPotionCount) goto case 8;
                        self.vWWellPotionHudLoc = self.sgPotions.GetItemLocation(typeof(StatusItemWiggenwell), false);
                        self.propTemp = self.FancySpawn(typeof(WWellCauldronBottle), null, default, self.vTopOfCauldron) as HProp;
                        self.Sleep(0.25f);
                        return 7;
                    case 7:
                        if (self.propTemp != null && !self.propTemp.bDeleteMe)
                        {
                            self.propTemp.fTotalFlyTime = 0.5f;
                            self.propTemp.fMinFlyToHudScale = 0.8f;
                            self.propTemp.DoPickupProp();
                        }
                        self.Sleep(0.25f);
                        self.I++;
                        return 6;
                    case 8:
                        self.SetCauldronFX(ECauldronFX.CauldronFX_Mixed);
                        self.Sleep(0.3f);
                        return 9;
                    case 9:
                        h.DoPotionMixingIdle();
                        self.PlaySound(new ObjRef("HPSounds.Magic_sfx.Potion_complete"));
                        h.DoPotionMixingEnd();
                        self.Sleep(4.5f);
                        return 10;
                    case 10:
                        self.sgPotionIngr.SetCutSceneRenderModeToNormal();
                        self.sgPotions.SetCutSceneRenderModeToNormal();
                        self.sgPotionIngr.SetEffectTypeToNormal();
                        self.sgPotions.SetEffectTypeToNormal();
                        self.GotoState("Idle");
                        return Stop;
                }
                return Stop;
            }

            static void DropIn(CauldronMixing self)
            {
                var p = self.propTemp;
                if (p == null) return;   // Accessed None in the original
                p.fMinFlyToHudScale = 0.1f;
                p.fMaxFlyToHudScale = 0.4f;
                p.DoDropOffProp(self.vTopOfCauldron, true);
            }
        }
    }

    public partial class harry
    {
        static readonly string[] _potionBegin = { "Begin" };
        static readonly string[] _potionLoop = { "Begin", "Loop" };
        static readonly ObjRef[] _stirLoops =
        {
            new ObjRef("HPSounds.Magic_sfx.cauldron_stir_loop"), new ObjRef("HPSounds.Magic_sfx.cauldron_stir_loop2"),
            new ObjRef("HPSounds.Magic_sfx.cauldron_stir_loop3"), new ObjRef("HPSounds.Magic_sfx.cauldron_stir_loop4"),
        };

        public virtual void DoPotionMixingBegin()
        {
            bKeepStationary = true;
            GotoState("statePotionMixingBegin");
        }

        public virtual void DoPotionMixingStir() => GotoState("statePotionMixingStir");

        public virtual void DoPotionMixingIdle() => GotoState("statePotionMixingIdle");

        /// <summary>hgame.harry.DoPotionMixingEnd: the "MixingCauldronDone" cue; walking again unless a cut scene holds him.</summary>
        public virtual void DoPotionMixingEnd()
        {
            CutCue("MixingCauldronDone");
            bKeepStationary = false;
            if (!bIsCaptured) GotoState("PlayerWalking");
        }

        /// <summary>hgame.harry.GetNearestMixingCauldron: the cauldron nearest in 2D (first found on ties).</summary>
        public virtual CauldronMixing GetNearestMixingCauldron()
        {
            CauldronMixing closest = null;
            foreach (var c in AllActors<CauldronMixing>())
                if (closest == null || VSize2D(c.Location - Location) < VSize2D(closest.Location - Location)) closest = c;
            return closest;   // ClientMessage (debug text) left out
        }

        /// <summary>hgame.harry.PotionsCount.</summary>
        public virtual int PotionsCount() => managerStatus.GetStatusGroup(typeof(StatusGroupPotions)).GetStatusItem(typeof(StatusItemWiggenwell)).nCount;

        /// <summary>hgame.harry.AddPotionsPoints: no change for 0, or a negative amount with none left.</summary>
        public virtual void AddPotionsPoints(int iPoints)
        {
            if (iPoints == 0) return;
            if (iPoints < 0 && PotionsCount() == 0) return;
            managerStatus.IncrementCount(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell), iPoints);
        }

        /// <summary>hgame.harry.DoDrinkWiggenwell: not in a cut scene, not at full health, not already drinking, a potion held.</summary>
        public virtual void DoDrinkWiggenwell()
        {
            if ((myHUD as HPHud)?.bCutSceneMode == true) return;
            if (managerStatus.GetHealthCount() == managerStatus.GetHealthPotentialCount()) return;
            if (HarryAnimChannel == null || HarryAnimChannel.IsInState("stateDrinkWiggenwell")) return;
            // Not the original (co-op, O2): a partner drinks from the party's potions (player 1's counter, Coop.cs).
            var si = CoopPartyStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell));
            if (si != null && si.nCount >= 1)
            {
                StopAiming();
                DropCarryingActor(false);
                HarryAnimChannel.DoDrinkWiggenwell();
            }
        }

        /// <summary>state statePotionMixingBegin: stopped (horizontally), an idle loop.</summary>
        public partial class statePotionMixingBegin
        {
            public override void BeginState(Actor a)
            {
                a.Velocity = new Vector(0f, 0f, a.Velocity.Z);
                a.Acceleration = new Vector(0f, 0f, a.Acceleration.Z);
            }

            public override string[] Labels => _potionBegin;
            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                self.LoopAnim(self.CurrIdleAnimName, 1f, 0.4f, 0f, self.HarryAnimType);
                return Stop;
            }
        }

        /// <summary>state statePotionMixingStir: face the nearest cauldron, the stir loop with one of four stir sounds
        /// replayed every sound length.</summary>
        public partial class statePotionMixingStir
        {
            public override void EndState(Actor a)
            {
                var self = (harry)a;
                self.StopSound(self.soundStirPotion, SoundSlot.Interact);
            }

            public override string[] Labels => _potionLoop;
            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                switch (pc)
                {
                    case 0:
                        self.TurnToward(self.GetNearestMixingCauldron());
                        return 2;
                    case 2:
                        self.LoopAnim(new Name("MixPotion"), 1f, -1f, 0f, self.HarryAnimType);
                        self.soundStirPotion = _stirLoops[self.Rand(4)];
                        self.fStirSoundDuration = self.GetSoundDuration(self.soundStirPotion);
                        goto case 1;
                    case 1:   // Loop
                        self.PlaySound(self.soundStirPotion, SoundSlot.Interact);
                        self.Sleep(self.fStirSoundDuration);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state statePotionMixingIdle: an idle loop.</summary>
        public partial class statePotionMixingIdle
        {
            public override string[] Labels => _potionBegin;
            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                self.LoopAnim(self.CurrIdleAnimName, 1f, 0.4f, 0f, self.HarryAnimType);
                return Stop;
            }
        }
    }

    public partial class cHarryAnimChannel
    {
        public virtual void DoDrinkWiggenwell()
        {
            if (!IsInState("stateDrinkWiggenwell")) GotoState("stateDrinkWiggenwell");
        }

        /// <summary>
        /// state stateDrinkWiggenwell: a green bottle in Harry's left hand, the drink anim, a gulp (one Rand(3) draw) 0.5 s
        /// in; at the end the bottle goes, one potion less, +100 health.
        /// </summary>
        public partial class stateDrinkWiggenwell
        {
            static readonly string[] _labels = { "Begin" };
            static readonly ObjRef[] _gulps =
            {
                new ObjRef("HPSounds.Har_Emotes.gulping2"), new ObjRef("HPSounds.Har_Emotes.gulping3"), new ObjRef("HPSounds.Har_Emotes.gulping4"),
            };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                var self = (cHarryAnimChannel)a;
                var h = (harry)self.Owner;
                h.HarryAnimType = EAnimType.AT_Combine;
                h.fTimeLastDrank = self.Level.TimeSeconds;
                self.bAnimNotReplaceable = true;
            }

            public override void EndState(Actor a)
            {
                var self = (cHarryAnimChannel)a;
                var h = (harry)self.Owner;
                if (self.propTemp != null) self.propTemp.bHidden = true;
                h.DropCarryingActor();
                self.propTemp?.Destroy();
                self.bAnimNotReplaceable = false;
                // Not the original (co-op, O2): the potion comes from the party's counter (player 1's, Coop.cs).
                h.CoopPartyStatus.GetStatusGroup(typeof(StatusGroupPotions)).IncrementCount(typeof(StatusItemWiggenwell), -1);
                h.AddHealth(100);
                h.PlaySound(new ObjRef("HPSounds.Magic_sfx.health_boost1"), SoundSlot.None);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                var h = (harry)self.Owner;
                switch (pc)
                {
                    case 0:
                        self.propTemp = self.FancySpawn(typeof(WWellGreenBottle), h, default, default, h.Rotation) as HProp;
                        h.ActorToCarry = self.propTemp;
                        h.AttachCarryActor(new Name("bip01 L Forearm"));
                        self.PlayAnim(new Name("DrinkPotion"), 1f, 0.4f);
                        self.Sleep(0.5f);
                        return 1;
                    case 1:
                        h.PlaySound(_gulps[self.Rand(3)], SoundSlot.None);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        h.HarryAnimType = EAnimType.AT_Replace;
                        self.GotoState(h.PlayerIsAiming() ? "stateCasting" : "stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.FlobberwormMucus: the idle wobble.</summary>
    public partial class FlobberwormMucus
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim(new Name("Idle"));
        }
    }

    /// <summary>Hand port of hgame.WiggenWell (a Wiggenweld potion bottle): falls, spins, bounces; touch picks it up.</summary>
    public partial class WiggenWell
    {
        public override void Global_Spawned()
        {
            SetPhysics(EPhysics.PHYS_Falling);
            bTiming = false;
        }

        public override void Global_Touch(Actor Other) => base.Global_Touch(Other);

        /// <summary>state wwellbottlo (auto): HProp.BounceIntoPlace's spin and bounce with its own timer fields.</summary>
        public partial class wwellbottlo
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                var self = (WiggenWell)a;
                self.bTiming = false;
                self.fTimeout = 5.0f;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (WiggenWell)a;
                var r = self.Rotation;
                r.Yaw = (int)(r.Yaw + 30000f * DeltaTime) & 65535;
                self.SetRotation(r);
                if (self.bTiming) self.fTimeout -= DeltaTime;
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (WiggenWell)a;
                self.Velocity *= 0.5f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                self.bTiming = true;
                if (self.fTimeout >= 0f && System.Math.Abs(self.Velocity.Z) > 10f)
                    self.PlaySound(new ObjRef("HPSounds.Magic_sfx.bean_bounce"), SoundSlot.Misc, System.Math.Abs(self.Velocity.Z) / 100f);
            }

            public override int Code(Actor a, int pc)
            {
                a.Sleep(1.0f);
                return 1;
            }
        }
    }

    /// <summary>hgame.StatusGroupPotions: bottom right of the screen above the cut-scene border (menu mode: above the
    /// objective text); flies in from below.</summary>
    public partial class StatusGroupPotions
    {
        public override void GetGroupFinalXY(bool bMenuMode, HP.Game.HP2.Engine.Canvas Canvas, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
            => GetGroupFinalXY_2(bMenuMode, Canvas.SizeX, Canvas.SizeY, nIconWidth, nIconHeight, ref nOutX, ref nOutY);

        public override void GetGroupFinalXY_2(bool bMenuMode, int nCanvasSizeX, int nCanvasSizeY, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
        {
            float f = GetScaleFactor(nCanvasSizeX);
            nOutX = (int)(nCanvasSizeX - nIconWidth * f - f * 4);
            nOutY = PotionGroupLayout.FinalY(this, bMenuMode, nCanvasSizeY, nIconHeight, f);
        }

        public override void GetGroupFlyOriginXY(bool bMenuMode, HP.Game.HP2.Engine.Canvas Canvas, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
        {
            int y = 0;
            GetGroupFinalXY(bMenuMode, Canvas, nIconWidth, nIconHeight, ref nOutX, ref y);
            nOutY = (int)(Canvas.SizeY + nIconHeight * GetScaleFactor(Canvas.SizeX));
        }
    }

    /// <summary>hgame.StatusGroupPotionIngr: bottom left (4 in from the edge), otherwise as StatusGroupPotions.</summary>
    public partial class StatusGroupPotionIngr
    {
        public override void GetGroupFinalXY(bool bMenuMode, HP.Game.HP2.Engine.Canvas Canvas, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
            => GetGroupFinalXY_2(bMenuMode, Canvas.SizeX, Canvas.SizeY, nIconWidth, nIconHeight, ref nOutX, ref nOutY);

        public override void GetGroupFinalXY_2(bool bMenuMode, int nCanvasSizeX, int nCanvasSizeY, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
        {
            float f = GetScaleFactor(nCanvasSizeX);
            nOutX = (int)(f * 4);
            nOutY = PotionGroupLayout.FinalY(this, bMenuMode, nCanvasSizeY, nIconHeight, f);
        }

        public override void GetGroupFlyOriginXY(bool bMenuMode, HP.Game.HP2.Engine.Canvas Canvas, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
        {
            int y = 0;
            GetGroupFinalXY(bMenuMode, Canvas, nIconWidth, nIconHeight, ref nOutX, ref y);
            nOutY = (int)(Canvas.SizeY + nIconHeight * GetScaleFactor(Canvas.SizeX));
        }
    }

    /// <summary>The shared Y of the two potion groups' GetGroupFinalXY_2.</summary>
    internal static class PotionGroupLayout
    {
        /// <summary>
        /// Above the cut-scene border (HPHud.managerCutScene.GetMaxBorderHeightFromCanvasHeight = height / 8); in menu
        /// mode with an objective, above the in-game page's objective area. Not the original (approximation): the
        /// objective area's top (menuBook.InGamePage.GetObjectiveAreaTop) is not ported; the border rule is used.
        /// </summary>
        public static int FinalY(StatusGroup g, bool bMenuMode, int nCanvasSizeY, int nIconHeight, float f)
        {
            float border = nCanvasSizeY / 8.0f;
            return (int)(nCanvasSizeY - nIconHeight * f - border);
        }
    }
}
