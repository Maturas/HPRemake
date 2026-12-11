using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// H3.3 part 6: HP3's HUD items (kwGame.KWHud/KWHudItem/KWHudItemFade, HGame.HPHud.InitHudItems and the item classes of
// the Hogwarts Express: health, beans, stars, wizard cards, cakes, pasties, secrets, the boss bars). The items are actors
// in the world as in the original (spawned by the HUD, fade states ticked by the world). The drawing (DrawHudItem /
// DrawCount / RenderHud — textures, fonts) is the presentation's (Unity Hp3HudRenderer reads these fields).
// Not the original (labelled): the HUD's draw-time bookkeeping (HudItemHealth.DrawHudItem's leader/rotation check and
// CheckForCriticalHealth, HudItemHealthBoss.RenderHud's Damage) runs once per tick from KWHud.Tick (UpdateItemsForDraw)
// instead of once per rendered frame, so the simulation stays the only writer; HudItemHealth's layout uses the 800×600
// base canvas (KWHud.fBaseResX/Y), which the presentation scales to the view.
namespace HP.Game.HP3.kwGame
{
    public partial class KWHud
    {
        public KWHudItem Item(int i) => i >= 0 && i < HudItems.Count ? HudItems[i] : null;

        /// <summary>KWHud.SetManager: the item's GameManager (an error log when there is no such item).</summary>
        public virtual void SetManager(KWMiniGame newManager, int i) { if (Item(i) != null) HudItems[i].GameManager = newManager; }
        public virtual KWMiniGame GetManager(int i) => Item(i)?.GameManager;

        /// <summary>KWHud.AddHudItem: spawn the item class, parent it, append to HudItems.</summary>
        public virtual KWHudItem AddHudItem(Type classHudItem, KWHud parentHUD)
        {
            var NewHudItem = Spawn(classHudItem) as KWHudItem;
            if (NewHudItem != null)
            {
                NewHudItem.SetParentHud(parentHUD);
                HudItems.Add(NewHudItem);
            }
            return NewHudItem;
        }

        /// <summary>KWHud.FadeHudItem/FadeHudItemIn/FadeHudItemOut (an item that is not a KWHudItemFade: Accessed None, no-op).</summary>
        public virtual void FadeHudItem(int i) => (Item(i) as KWHudItemFade)?.DoFadeInAndOut();
        public virtual void FadeHudItemIn(int i) => (Item(i) as KWHudItemFade)?.DoFadeIn();
        public virtual void FadeHudItemOut(int i) => (Item(i) as KWHudItemFade)?.DoFadeOut();

        /// <summary>KWHud.SetHideHUD (bDisableHUD is a globalconfig, false).</summary>
        public virtual void SetHideHUD(bool B) { if (!bDisableHUD) bHideHUD = B; }

        /// <summary>KWHud.ShowHUDItem / HideHUDItem: the first KWHudItemFade that takes the tag (HudItemHealth: the
        /// hero portraits). <see cref="HiddenItems"/> keeps the tags as well (status log).</summary>
        public virtual void ShowHUDItem(string Tag)
        {
            HiddenItems.RemoveAll(t => EqI(t, Tag));
            foreach (var it in HudItems) if (it is KWHudItemFade f && f.ShowItem(Tag)) return;
        }

        public virtual void HideHUDItem(string Tag)
        {
            if (!HiddenItems.Exists(t => EqI(t, Tag))) HiddenItems.Add(Tag);
            foreach (var it in HudItems) if (it is KWHudItemFade f && f.HideItem(Tag)) return;
        }

        /// <summary>
        /// Not the original (see the file header): the items KWHud.PostRender would render this frame (not bHideHUD, not
        /// hidden by a cut scene) get their draw-time bookkeeping once per tick.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bHideHUD) return;
            bool cut = CutTextController != null && CutTextController.bCutSceneInProgress;
            // KWHud.PostRender → CutTextController.RenderHud → SlideBorder (per tick here, see KWCutTextController).
            CutTextController?.TickBorders();
            foreach (var it in HudItems)
            {
                if (it == null || it.bDeleteMe || (cut && it.bHideDuringCutscene)) continue;
                it.UpdateForDraw();
            }
        }
    }

    public partial class KWHudItem
    {
        public virtual void SetParentHud(KWHud SetParent) { parentHUD = SetParent; }
        public override void Global_PostBeginPlay() { }
        public virtual int GetCount() => 0;
        public virtual string GetCountString() => "";
        /// <summary>The count shown (ItemCount, or ItemCountString when bUseCountString).</summary>
        public string CountText => bUseCountString ? ItemCountString : ItemCount.ToString();
        public virtual bool HideItem(string Tag) => false;
        public virtual bool ShowItem(string Tag) => false;
        public virtual void SetHudTimer(Actor aOther, float NewTimerRate, bool bLoop) { }
        public virtual void ClearHudTimer() { }
        public virtual void StopHudTimer() { }
        /// <summary>Not the original: the draw-time part of RenderHud/DrawHudItem, once per tick (KWHud.Global_Tick).</summary>
        public virtual void UpdateForDraw() { }
        /// <summary>Whether RenderHud draws anything now (KWHudItemFade's Idle state draws nothing).</summary>
        public virtual bool IsDrawn => true;
        /// <summary>The draw colour's value (KWHudItemFade.GetFadeValue: 127..255; 255 for plain items).</summary>
        public virtual int DrawFade => 255;

        /// <summary>The pawn whose inventory the HUD counts (parentHUD.PlayerOwner.Level.InventoryCarrierPawn).</summary>
        protected KWPawn Carrier => Level?.InventoryCarrierPawn as KWPawn;
    }

    public partial class KWHudItemFade
    {
        public override bool IsDrawn => !IsInState("Idle");
        public override int DrawFade => GetFadeValue();

        /// <summary>KWHudItemFade.CalcFadeValue: in 127→255, out 255→127 over the time ratio (clamped).</summary>
        public virtual int CalcFadeValue(bool bIn, float fCurrTime, float fTotalTime)
        {
            float fFadeRatio = GetTimeRatio(fCurrTime, fTotalTime);
            int nFadeValue = bIn ? (int)(127 + 128 * fFadeRatio) : (int)(255 - 128 * fFadeRatio);
            return Math.Clamp(nFadeValue, 127, 255);
        }

        public virtual float GetTimeRatio(float fCurrTime, float fTotalTime) => fTotalTime < fCurrTime ? 1f : (fTotalTime - fCurrTime) / fTotalTime;

        void TakeCount()
        {
            if (bUseCountString) ItemCountString = GetCountString();
            else ItemCount = GetCount();
        }

        public virtual void Global_DoFadeInAndOut() { }
        public virtual void Global_DoFadeOut() { }

        /// <summary>KWHudItemFade.DoFadeIn: take the count, hold indefinitely, FadeIn (or stay in HoldIndefinitely).</summary>
        public virtual void DoFadeIn()
        {
            TakeCount();
            bHoldIndefinitely = true;
            if (IsInState("HoldIndefinitely")) GotoState("HoldIndefinitely");
            else GotoState("FadeIn");
        }

        public virtual int Global_GetFadeValue() => 255;

        public virtual HP.Game.HP3.Core.Object.Color GetDrawColor()
        {
            byte v = (byte)GetFadeValue();
            return new HP.Game.HP3.Core.Object.Color { R = v, G = v, B = v, A = v };
        }

        public partial class Idle
        {
            public override void DoFadeInAndOut(KWHudItemFade self) { self.TakeCount(); self.GotoState("FadeIn"); }
            public override void RenderHud(KWHudItem self, HP.Game.HP3.Engine.Canvas Canvas) { }
        }

        public partial class FadeIn
        {
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (KWHudItemFade)a;
                if (self.fCurrFadeInTime > 0f) { self.fCurrFadeInTime -= fDeltaTime; if (self.fCurrFadeInTime < 0f) self.fCurrFadeInTime = 0f; }
                else if (self.bHoldIndefinitely) self.GotoState("HoldIndefinitely");
                else self.GotoState("Hold");
            }
            public override void DoFadeInAndOut(KWHudItemFade self) { self.TakeCount(); self.GotoState("FadeIn"); }
            public override void DoFadeOut(KWHudItemFade self) { self.bHoldIndefinitely = false; self.GotoState("FadeOut"); }
            public override int GetFadeValue(KWHudItemFade self) => self.CalcFadeValue(true, self.fCurrFadeInTime, self.fTotalFadeInTime);
            public override void BeginState(Actor a) { var self = (KWHudItemFade)a; self.fCurrFadeInTime = self.fTotalFadeInTime; }
        }

        public partial class Hold
        {
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (KWHudItemFade)a;
                self.TakeCount();
                if (self.fCurrHoldTime > 0f) { self.fCurrHoldTime -= fDeltaTime; if (self.fCurrHoldTime < 0f) self.fCurrHoldTime = 0f; }
                else self.GotoState("FadeOut");
            }
            public override void DoFadeInAndOut(KWHudItemFade self) { self.TakeCount(); self.fCurrHoldTime = self.fTotalHoldTime; }
            public override int GetFadeValue(KWHudItemFade self) => 255;
            public override void BeginState(Actor a) { var self = (KWHudItemFade)a; self.fCurrHoldTime = self.fTotalHoldTime; }
        }

        public partial class HoldIndefinitely
        {
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (KWHudItemFade)a;
                self.TakeCount();
                if (!self.bHoldIndefinitely) self.GotoState("FadeOut");
            }
            public override void DoFadeOut(KWHudItemFade self) { self.bHoldIndefinitely = false; }
            public override int GetFadeValue(KWHudItemFade self) => 255;
        }

        public partial class FadeOut
        {
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (KWHudItemFade)a;
                if (self.fCurrFadeOutTime > 0f) { self.fCurrFadeOutTime -= fDeltaTime; if (self.fCurrFadeOutTime < 0f) self.fCurrFadeOutTime = 0f; }
                else self.GotoState("Idle");
            }
            public override void DoFadeInAndOut(KWHudItemFade self) { self.TakeCount(); self.GotoState("Hold"); }
            public override int GetFadeValue(KWHudItemFade self) => self.CalcFadeValue(false, self.fCurrFadeOutTime, self.fTotalFadeOutTime);
            public override void BeginState(Actor a) { var self = (KWHudItemFade)a; self.fCurrFadeOutTime = self.fTotalFadeOutTime; }
        }
    }

    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.GetBossHealth: the boss's GetHealth, 1 without a boss.</summary>
        public virtual float GetBossHealth() => aBoss != null ? aBoss.GetHealth() : 1f;
    }

    public partial class KWHudItemHealthBoss
    {
        public override void Global_PreBeginPlay() { }
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.kwGame;

    public partial class HPHud
    {
        /// <summary>H3.11: HGame.HPHud.SetObjective (KWAction_SetObjective from the cut scenes, e.g. 0010Intro
        /// 'MenuObjectives_1'): the objective's dialogue tag on the inventory carrier (harry.PlayerObjectiveDialogTag), which
        /// the pause menu shows. The HP3 pause menu is not built yet (presentation).</summary>
        public override void SetObjective(string DialogTag)
        {
            if (Level?.InventoryCarrierPawn is harry h) h.PlayerObjectiveDialogTag = DialogTag;
        }

        /// <summary>HPHud.InitHudItems: the 18 items in their fixed order (indices used by scripts: 0 health, 1 beans,
        /// 4 Monster Book, 8 timer, 16 countdown, 17 version).</summary>
        public virtual void InitHudItems()
        {
            foreach (var t in new[]
            {
                typeof(HudItemHealth), typeof(HudItemBeans), typeof(HudItemStars), typeof(HudItemWizCards), typeof(HudItemHealthMBOM),
                typeof(HudItemHealthSpider), typeof(HudItemHealthPixie), typeof(HudItemHealthDementor), typeof(HudItemTimer),
                typeof(HudItemHippoRing), typeof(HudItemCakes), typeof(HudItemPasties), typeof(HudItemSecrets), typeof(HudItemHippoScore),
                typeof(HudItemHippoScore), typeof(HudItemHealthPeeves), typeof(HudItemCountdown), typeof(HudItemVersion),
            })
                AddHudItem(t, this);
        }
    }

    public partial class HudItemBeans { public override void Global_PreBeginPlay() { } public override int GetCount() => Carrier?.GetInventoryCount("Jellybean") ?? 0; }
    public partial class HudItemStars { public override void Global_PreBeginPlay() { } public override int GetCount() => Carrier?.GetInventoryCount("ChallengeStar") ?? 0; }
    public partial class HudItemWizCards { public override void Global_PreBeginPlay() { } public override int GetCount() => Carrier?.GetInventoryCount("WizardCard") ?? 0; }
    public partial class HudItemCakes { public override void Global_PreBeginPlay() { } public override int GetCount() => Carrier?.GetInventoryCount("CauldronCake") ?? 0; }
    public partial class HudItemPasties { public override void Global_PreBeginPlay() { } public override int GetCount() => Carrier?.GetInventoryCount("PumpkinPasty") ?? 0; }
    // HudItemSecrets: Ported/HGame/SecretAreaMarker.cs (H3.CHK round 3).
    public partial class HudItemHealthSpider { public override void Global_PreBeginPlay() => base.Global_PreBeginPlay(); }
    public partial class HudItemHealthPixie { public override void Global_PreBeginPlay() => base.Global_PreBeginPlay(); }
    public partial class HudItemHealthDementor { public override void Global_PreBeginPlay() => base.Global_PreBeginPlay(); }
    public partial class HudItemHealthMBOM { public override void Global_PreBeginPlay() => base.Global_PreBeginPlay(); }
    public partial class HudItemHealthPeeves { public override void Global_PreBeginPlay() => base.Global_PreBeginPlay(); }

    /// <summary>HudItemVersion: the build string, drawn only while bVisible (a debug command) — never in play.</summary>
    public partial class HudItemVersion
    {
        public override void Global_PreBeginPlay() { }
        public override bool IsDrawn => bVisible;
        public override int GetCount() => -999;
    }

    public partial class HudItemHealthBoss
    {
        /// <summary>HudItemHealthBoss.PreBeginPlay: MaxHealth 100, bars empty from the right.</summary>
        public override void Global_PreBeginPlay() { HealthTest = 0f; MaxHealth = 100f; bRightToLeft = true; }

        /// <summary>HudItemHealthBoss.RenderHud's Damage (1 − the game manager's or the hero's boss health), per tick.</summary>
        public override void UpdateForDraw()
        {
            if (!IsDrawn) return;
            if (GameManager != null) Damage = 1f - GameManager.GetBossHealth();
            else if (Level?.PlayerHeroActor is KWPawn k) Damage = 1f - k.GetBossHealth();
        }
    }

    public partial class HudItemHealth
    {
        const float SX = 800f, SY = 600f; // KWHud.fBaseResX/Y: the layout canvas (see the file header)

        /// <summary>HudItemHealth.PreBeginPlay: hidden heroes from harry.HudItemUp, the leader, the icons.</summary>
        public override void Global_PreBeginPlay()
        {
            if (Level?.InventoryCarrierPawn is harry h)
            {
                HideHarry = h.HudItemUp[0] != 0;
                HideHermione = h.HudItemUp[1] != 0;
                HideRon = h.HudItemUp[2] != 0;
            }
            Leader = GetLeaderID();
            CompanionCount = InitCompanionIcons();
            rotDirection = 0;
            bRotating = false;
            bGlowing = false;
            LastCanvasSizeX = -1;
            GHOST_W = POS1_W * GHOST_SCALE;
            GHOST_H = POS1_H * GHOST_SCALE;
            GHOST_BAR_W = POS1_BAR_W * GHOST_SCALE;
            GHOST_BAR_L = POS1_BAR_L * GHOST_SCALE;
        }

        public virtual void SetDrawPositions()
        {
            slot[0].L = POS1_L * SX; slot[0].t = POS1_T * SY;
            slot[1].L = POS2_L * SX; slot[1].t = POS2_T * SY;
            slot[2].L = POS3_L * SX; slot[2].t = POS3_T * SY;
            slot[0].W = POS1_W * SX; slot[0].H = POS1_H * SY;
            slot[1].W = GHOST_W * SX; slot[1].H = GHOST_H * SY;
            slot[2].W = GHOST_W * SX; slot[2].H = GHOST_H * SY;
            slot[0].BarL = POS1_BAR_L * SX; slot[0].BarW = POS1_BAR_W * SX;
            slot[1].BarL = GHOST_BAR_L * SX; slot[1].BarW = GHOST_BAR_W * SX;
            slot[2].BarL = GHOST_BAR_L * SX; slot[2].BarW = GHOST_BAR_W * SX;
            GLOW_L = (POS1_L - POS1_W * (GLOW_SCALE - 1) * 0.5f) * SX;
            GLOW_T = (POS1_T - POS1_H * (GLOW_SCALE - 1) * 0.5f) * SY;
            GLOW_W = POS1_W * GLOW_SCALE * SX;
            GLOW_H = POS1_H * GLOW_SCALE * SY;
        }

        static Rotator RotDiv(Rotator r, int d) => new Rotator(r.Pitch / d, r.Yaw / d, r.Roll / d);

        public virtual void InitRotations()
        {
            var v1 = new Vector((POS1_L + POS1_W / 2f - CIR_CENTER_X) * SX, (POS1_T + POS1_H / 2f - CIR_CENTER_Y) * SY, 0f);
            var v2 = new Vector((POS2_L + POS1_W * GHOST_SCALE / 2f - CIR_CENTER_X) * SX, (POS2_T + POS1_H * GHOST_SCALE / 2f - CIR_CENTER_Y) * SY, 0f);
            var v3 = new Vector((POS3_L + POS1_W * GHOST_SCALE / 2f - CIR_CENTER_X) * SX, (POS3_T + POS1_H * GHOST_SCALE / 2f - CIR_CENTER_Y) * SY, 0f);
            Center = new Vector(CIR_CENTER_X * SX, CIR_CENTER_Y * SY, 0f);
            Radius = (float)Math.Sqrt(v1.X * v1.X + v1.Y * v1.Y);
            slot[0].pos = UScript.Normal(v1); slot[1].pos = UScript.Normal(v2); slot[2].pos = UScript.Normal(v3);
            Rotator R(Vector v) => v.Rotation();
            slot[0].RotCW = RotDiv(RotationDiff(R(slot[0].pos), R(slot[1].pos)), ROT_STEPS);
            slot[1].RotCW = RotDiv(RotationDiff(R(slot[1].pos), R(slot[2].pos)), ROT_STEPS);
            slot[2].RotCW = RotDiv(RotationDiff(R(slot[2].pos), R(slot[0].pos)), ROT_STEPS);
            slot[0].RotCCW = RotDiv(RotationDiff(R(slot[2].pos), R(slot[0].pos)), -ROT_STEPS);
            slot[1].RotCCW = RotDiv(RotationDiff(R(slot[0].pos), R(slot[1].pos)), -ROT_STEPS);
            slot[2].RotCCW = RotDiv(RotationDiff(R(slot[1].pos), R(slot[2].pos)), -ROT_STEPS);
            deltaSizeW = (slot[0].W - slot[1].W) / ROT_STEPS;
            deltaSizeH = (slot[0].H - slot[1].H) / ROT_STEPS;
            deltaSizeBarW = (slot[0].BarW - slot[1].BarW) / ROT_STEPS;
            deltaSizeBarL = (slot[0].BarL - slot[1].BarL) / ROT_STEPS;
        }

        /// <summary>Core.Object.RotationDiff (HP3 native, **uncertain** — not in the decompiled script): B − A, each
        /// component wrapped into −32768..32767 (the shortest turn).</summary>
        static Rotator RotationDiff(Rotator A, Rotator B) =>
            new Rotator((short)(B.Pitch - A.Pitch), (short)(B.Yaw - A.Yaw), (short)(B.Roll - A.Roll));

        void Relayout() { LastCanvasSizeX = -1; }

        public override bool HideItem(string Tag)
        {
            if (EqI(Tag, "HarryPawn") || EqI(Tag, "Harry")) HideHarry = true;
            else if (EqI(Tag, "Hermione")) HideHermione = true;
            else if (EqI(Tag, "Ron")) HideRon = true;
            if (HideHarry) Leader = HideRon ? 1 : 2;
            else if (HideRon) Leader = HideHarry ? 1 : 0;
            else Leader = 0;
            CompanionCount = InitCompanionIcons();
            Relayout();
            WriteHudItemUp();
            return true;
        }

        public override bool ShowItem(string Tag)
        {
            if (EqI(Tag, "HarryPawn") || EqI(Tag, "Harry")) HideHarry = false;
            else if (EqI(Tag, "Hermione")) HideHermione = false;
            else if (EqI(Tag, "Ron")) HideRon = false;
            CompanionCount = InitCompanionIcons();
            Relayout();
            WriteHudItemUp();
            return true;
        }

        void WriteHudItemUp()
        {
            if (!(Level?.InventoryCarrierPawn is harry h)) return;
            h.HudItemUp[0] = HideHarry ? 1 : 0;
            h.HudItemUp[2] = HideRon ? 1 : 0;
            h.HudItemUp[1] = HideHermione ? 1 : 0;
        }

        public virtual void CopySlotsToIcons()
        {
            for (int i = 0; i < 3; i++) if (Icon[i].SlotID >= 0 && Icon[i].SlotID < 3) Icon[i].slot = slot[Icon[i].SlotID];
        }

        int IdOf(string label)
        {
            if (!HideHarry && (EqI(label, "HarryPawn") || EqI(label, "Harry"))) return 0;
            if (!HideHermione && EqI(label, "Hermione")) return 1;
            if (!HideRon && EqI(label, "Ron")) return 2;
            return -1;
        }

        static int LocalGuestId(HPHeroPawn pawn) => pawn switch
        {
            harry => 0,
            Hermione => 1,
            Ron => 2,
            _ => -1,
        };

        public virtual int GetLeaderID()
        {
            if (!(Level?.PlayerHeroActor is KWPawn pawn)) return -1;
            return pawn.Tag == Hp3Coop.GuestTag && pawn is HPHeroPawn guest ? LocalGuestId(guest) : IdOf(pawn.Label);
        }

        internal void RefreshCompanionIcons()
        {
            CompanionCount = InitCompanionIcons();
            Relayout();
        }

        /// <summary>HudItemHealth.InitCompanionIcons: the leader in slot 0, the others in slots 1, 2 in actor order.</summary>
        public virtual int InitCompanionIcons()
        {
            for (int i = 0; i < 3; i++) { Icon[i].SlotID = -1; Icon[i].Pawn = null; }
            if (Leader >= 0 && Leader < 3) Icon[Leader].SlotID = 0;
            int NextSlotID = 1, Count = 0;
            foreach (var pPawn in AllActors<KWPawn>())
            {
                int ID = IdOf(pPawn.Label);
                if (ID == -1) continue;
                Icon[ID].Pawn = pPawn;
                if (Icon[ID].SlotID == -1) Icon[ID].SlotID = NextSlotID++;
                if (++Count == 3) break;
            }
            // A local hero supplied by the session uses an internal label. Use its character for the portrait.
            foreach (var guest in AllActors<HPHeroPawn>(Hp3Coop.GuestTag))
            {
                if (Hp3Coop.HumanController(guest) == null) continue;
                int id = LocalGuestId(guest);
                if (id < 0) continue;
                if (Icon[id].Pawn == null) Count++;
                Icon[id].Pawn = guest;
                if (Icon[id].SlotID == -1) Icon[id].SlotID = NextSlotID++;
            }
            return Count;
        }

        public virtual void CheckForCriticalHealth()
        {
            if (bRotating || bGlowing) return;
            HealthIsCritical = false;
            for (int i = 0; i < 3; i++)
            {
                if (Icon[i].Pawn == null) continue;
                if (GetHealth(Icon[i].Pawn) < 0.2f)
                {
                    if (!bHoldIndefinitely) DoFadeIn();
                    HealthIsCritical = true;
                }
            }
            if (!HealthIsCritical && bHoldIndefinitely)
            {
                bHoldIndefinitely = false;
                fTotalHoldTime = 1.3f;
                GotoState("Hold");
            }
        }

        public virtual float GetHealth(KWPawn pPawn) => pPawn.GetHealth();

        public virtual void CheckCurrentIconPositions()
        {
            int tmp = GetLeaderID();
            if (tmp == Leader || tmp == -1) return;
            OldLeader = Leader;
            Leader = tmp;
            bRotating = true;
        }

        public override int GetCount() => 0;

        /// <summary>
        /// HudItemHealth.DrawHudItem's bookkeeping (see the file header): lay out on a size change, start the rotation once
        /// the fade-in is done (or look for a new leader), the critical-health check. Called only while the item is drawn.
        /// The glow frame and the icon slots are read by the presentation.
        /// </summary>
        public override void UpdateForDraw()
        {
            if (!IsDrawn) return;
            if (LastCanvasSizeX != (int)SX)
            {
                LastCanvasSizeX = (int)SX;
                SetDrawPositions();
                InitRotations();
                CopySlotsToIcons();
            }
            if (bRotating) { if (fCurrFadeInTime <= 0f && !IsInState("RotateIcons")) GotoState("RotateIcons"); }
            else CheckCurrentIconPositions();
            CheckForCriticalHealth();
        }

        /// <summary>The glow drawn this frame (DoGlow.RenderGlow), -1 when none.</summary>
        public int GlowShown => IsInState("DoGlow") && GlowFrame >= 0 && GlowFrame < 5 ? GlowFrame : -1;

        public partial class DoGlow
        {
            public override void BeginState(Actor a)
            {
                var self = (HudItemHealth)a;
                self.GlowIncrease = true;
                self.GlowFrame = 0;
                self.SetTimer(0.05f, false);
                self.PlaySound(self.GlowSound);
            }
            public override void RenderGlow(HudItemHealth self, HP.Game.HP3.Engine.Canvas C) { }
            public override void Timer(Actor a)
            {
                var self = (HudItemHealth)a;
                if (self.GlowIncrease)
                {
                    self.GlowFrame++;
                    self.SetTimer(0.02f, false);
                    if (self.GlowFrame == 4) { self.GlowIncrease = false; self.SetTimer(0.2f, false); }
                }
                else
                {
                    self.GlowFrame--;
                    if (self.GlowFrame < 0) { self.GotoState("GlowDone"); return; }
                    self.SetTimer(0.12f, false);
                }
            }
        }

        public partial class GlowDone
        {
            public override void BeginState(Actor a)
            {
                var self = (HudItemHealth)a;
                self.bGlowing = false;
                if (!self.HealthIsCritical)
                {
                    self.bHoldIndefinitely = false;
                    self.fTotalHoldTime = 0.5f;
                    self.GotoState("Hold");
                }
            }
        }

        public partial class RotateIcons
        {
            public override void BeginState(Actor a)
            {
                var self = (HudItemHealth)a;
                self.rotDirection = self.Leader >= 0 && self.Icon[self.Leader].SlotID == 1 ? ROT_CCW : ROT_CW;
                self.Completed = 0;
                self.TickDelta = 0f;
                self.PlaySound(self.RotationSound);
            }
            public override void Tick(Actor a, float fDeltaTime) => ((HudItemHealth)a).UpdateDrawLocation();

            public override void UpdateDrawLocation(HudItemHealth self)
            {
                self.Completed++;
                if (self.Completed > ROT_STEPS) { self.FinishRotation(); return; }
                for (int i = 0; i < 3; i++)
                {
                    ref var s = ref self.Icon[i].slot;
                    s.pos = UnrotateVector(s.pos, self.rotDirection == ROT_CW ? s.RotCW : s.RotCCW);
                    s.L = self.Center.X + s.pos.X * self.Radius - s.W * 0.5f;
                    s.t = self.Center.Y + s.pos.Y * self.Radius - s.H * 0.5f;
                }
                int L = self.Leader, O = self.OldLeader;
                if (L < 0 || O < 0) return;
                self.Icon[L].slot.W += self.deltaSizeW; self.Icon[L].slot.H += self.deltaSizeH;
                self.Icon[O].slot.W -= self.deltaSizeW; self.Icon[O].slot.H -= self.deltaSizeH;
                self.Icon[L].slot.BarW += self.deltaSizeBarW; self.Icon[O].slot.BarW -= self.deltaSizeBarW;
                self.Icon[L].slot.BarL += self.deltaSizeBarL; self.Icon[O].slot.BarL -= self.deltaSizeBarL;
            }

            public override void FinishRotation(HudItemHealth self)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (self.Icon[i].SlotID == -1) continue;
                    if (self.rotDirection == ROT_CW) { if (++self.Icon[i].SlotID > self.CompanionCount - 1) self.Icon[i].SlotID = 0; }
                    else if (--self.Icon[i].SlotID < 0) self.Icon[i].SlotID = self.CompanionCount - 1;
                }
                self.CopySlotsToIcons();
                self.bRotating = false;
                self.bGlowing = true;
                self.GotoState("DoGlow");
            }

            /// <summary>Vector &lt;&lt; Rotator (UnrealScript: the vector transformed by the inverse rotation).</summary>
            static Vector UnrotateVector(Vector v, Rotator r) { UScript.GetAxes(r, out var X, out var Y, out var Z); return new Vector(Vector.Dot(v, X), Vector.Dot(v, Y), Vector.Dot(v, Z)); }
        }
    }
}
