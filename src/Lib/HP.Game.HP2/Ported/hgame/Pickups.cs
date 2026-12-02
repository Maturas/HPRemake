using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.HPParticle;
using static HP.Sim.UScript;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.HProp (H2.3): pickups. A touch by Harry (CanPickupNow) → state PickupProp: sound, fly toward the
    /// item's HUD spot for fTotalFlyTime (polled by 0.1 s sleeps: a bean counts 18 ticks after the touch, golden
    /// willow_beans), then managerStatus_PickupItem, the pickup event, destroyed. BounceIntoPlace spins a dropped prop.
    /// </summary>
    public partial class HProp
    {
        /// <summary>hgame.HProp.PreBeginPlay: bouncing props fall.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (bBounceIntoPlace)
            {
                bBounce = true;
                SetPhysics(EPhysics.PHYS_Falling);
                bBounceIntoPlaceTiming = false;
            }
        }

        /// <summary>hgame.HProp.CanPickupNow: player 1's Harry (co-op: any player's), not already picking up, not at a
        /// vendor, not mixing a potion.</summary>
        public virtual bool CanPickupNow(Actor Other)
        {
            // Not the original (co-op, owner 2026-11-12): every player picks up; HP2 compares with PlayerHarry only. The
            // counters stay player 1's (shared party inventory, as HP1's co-op).
            bool isHarry = Other == PlayerHarry || (Other is harry h && h.PlayerIndex >= 1);
            return bPickupOnTouch && isHarry && GetStateName() != "PickupProp" && !PlayerHarry.IsEngagedWithVendor() && !PlayerHarry.IsMixingPotion();
        }

        /// <summary>hgame.HProp.Touch.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (!CanPickupNow(Other)) return;
            CoopPicker = Other as harry;   // Not the original (co-op, O2 round 3): who picked it up (Coop.cs)
            DoPickupProp();
        }

        /// <summary>hgame.HProp.FlyToNewPosition: a 1/n step toward the target, shrinking.</summary>
        public virtual void FlyToNewPosition(float fMovePercent)
        {
            if (fMovePercent < 1f) fMovePercent = 1f;
            Vector vectMove = Vector.Zero;
            if (PickupFlyTo == EPickupFlyTo.FT_HudPosition) vectMove = (vectHudLocation - Location) / fMovePercent;
            else if (PickupFlyTo == EPickupFlyTo.FT_DropOffInWorld) vectMove = (vectDropOffLoc - Location) / fMovePercent;
            MoveSmooth(vectMove);
            DrawScale *= 0.95f;
            if (DrawScale < fMinFlyToHudScale) DrawScale = fMinFlyToHudScale;
        }

        /// <summary>hgame.HProp.FaceCamera.</summary>
        public virtual void FaceCamera()
        {
            var R = PlayerHarry.Cam.Rotation;
            R.Yaw += 65536 / 4;
            R.Roll = R.Pitch;
            R.Pitch = 0;
            DesiredRotation = R;
            SetRotation(R);
        }

        /// <summary>hgame.HProp.ZoomToCamera.</summary>
        public virtual void ZoomToCamera()
        {
            var cam = PlayerHarry.Cam;
            SetLocation(cam.Location + cam.Rotation.Vector() * fCurrCameraZoomDist);
        }

        public virtual void DoPickupProp() => GotoState("PickupProp");

        public virtual void DoDropOffProp(Vector vSetDropOff, bool bDestroyWhenDone)
        {
            vectDropOffLoc = vSetDropOff;
            bDestroyAfterDropOff = bDestroyWhenDone;
            GotoState("DropOffProp");
        }

        /// <summary>hgame.HProp.HitWall: a flying pickup hits the world → hidden, the HUD draws it instead.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (IsInState("PickupProp") || IsInState("DropOffProp"))
            {
                bHidden = true;
                bCollideWorld = false;
                SetCollision(false, false, false);
                (PlayerHarry.myHUD as HPHud)?.RegisterPickupProp(this);
            }
        }

        /// <summary>hgame.HProp.SetFlyProps.</summary>
        public virtual void SetFlyProps()
        {
            SetPhysics(EPhysics.PHYS_Flying);
            bBounce = false;
            bCollideWorld = true;
            SetCollision(false, false, false);
        }

        /// <summary>hgame.HProp.TickPickupOrDropOff.</summary>
        public virtual void TickPickupOrDropOff(float Delta)
        {
            if (!bReadyForFlyEffect) return;
            switch (PickupFlyTo)
            {
                case EPickupFlyTo.FT_HudPosition:
                case EPickupFlyTo.FT_DropOffInWorld:
                    fCurrFlyTime -= Delta;
                    if (fCurrFlyTime > 0f) FlyToNewPosition(fCurrFlyTime / Delta);
                    break;
                case EPickupFlyTo.FT_Camera:
                    fCurrCameraZoomDist -= Delta * 400f;
                    if (fCurrCameraZoomDist > 0f) { ZoomToCamera(); FaceCamera(); }
                    break;
            }
        }

        /// <summary>state hgame.HProp.PickupProp.</summary>
        public partial class PickupProp
        {
            public override void Touch(Actor self, Actor Other) { }   // ignores Touch
            public override void Tick(Actor a, float Delta) => ((HProp)a).TickPickupOrDropOff(Delta);
            public override void BeginState(Actor a) => ((HProp)a).bReadyForFlyEffect = false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HProp)a;
                switch (pc)
                {
                    case 0:
                        self.DrawScale = self.fMaxFlyToHudScale;
                        if (!self.soundPickup.IsNone && !self.soundPickup2.IsNone) self.PlaySound(self.Rand(2) == 0 ? self.soundPickup : self.soundPickup2);
                        else if (!self.soundPickup.IsNone) self.PlaySound(self.soundPickup);
                        else if (!self.soundPickup2.IsNone) self.PlaySound(self.soundPickup2);
                        self.SetFlyProps();
                        if (self.PickupFlyTo == EPickupFlyTo.FT_HudPosition)
                        {
                            self.fCurrFlyTime = self.fTotalFlyTime;
                            self.vectHudLocation = self.PlayerHarry.managerStatus.GetHudLocation(self);
                            self.bReadyForFlyEffect = true;
                            goto case 1;
                        }
                        if (self.PickupFlyTo == EPickupFlyTo.FT_Camera)
                        {
                            self.FaceCamera();
                            self.fCurrCameraZoomDist = START_CAM_ZOOM_DIST;
                            self.bReadyForFlyEffect = true;
                            goto case 2;
                        }
                        goto case 3;
                    case 1:
                        if (self.fCurrFlyTime > 0f) { self.Sleep(0.1f); return 1; }
                        goto case 3;
                    case 2:
                        if (self.fCurrCameraZoomDist > 0f) { self.Sleep(0.2f); return 2; }
                        goto case 3;
                    case 3:
                    {
                        int v = self.FrameVersion;
                        (self.CoopOwnHealthTaker() ?? self.PlayerHarry).managerStatus_PickupItem(self);   // co-op: Coop.cs
                        if (!self.EventToSendOnPickup.IsNone) self.TriggerEvent(self.EventToSendOnPickup, self, self as Pawn);
                        if (self.bDeleteMe) return Stop;
                        self.bHidden = true;
                        (self.PlayerHarry.myHUD as HPHud)?.UnregisterPickupProp(self);
                        self.Destroy();
                        return Stop;
                    }
                }
                return Stop;
            }
        }

        /// <summary>state hgame.HProp.DropOffProp: fly from Harry to a world spot (vendor give, potions).</summary>
        public partial class DropOffProp
        {
            public override void Touch(Actor self, Actor Other) { }   // ignores Touch
            public override void Tick(Actor a, float Delta) => ((HProp)a).TickPickupOrDropOff(Delta);
            public override void BeginState(Actor a)
            {
                var self = (HProp)a;
                self.PickupFlyTo = EPickupFlyTo.FT_DropOffInWorld;
                self.bReadyForFlyEffect = false;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HProp)a;
                switch (pc)
                {
                    case 0:
                        self.DrawScale = self.fMaxFlyToHudScale;
                        if (!self.soundDropOff.IsNone) self.PlaySound(self.soundDropOff);
                        self.SetFlyProps();
                        self.fCurrFlyTime = self.fTotalFlyTime;
                        self.PlayerHarry.managerStatus.DropOffItem(self);
                        self.bReadyForFlyEffect = true;
                        goto case 1;
                    case 1:
                        if (self.fCurrFlyTime > 0f) { self.Sleep(0.1f); return 1; }
                        (self.PlayerHarry.myHUD as HPHud)?.UnregisterPickupProp(self);
                        if (self.bDestroyAfterDropOff)
                        {
                            self.bHidden = true;
                            self.Destroy();
                        }
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.HProp.BounceIntoPlace: spin, halve and mirror the velocity on each wall hit (bounce sound).</summary>
        public partial class BounceIntoPlace
        {
            public override void BeginState(Actor a)
            {
                var self = (HProp)a;
                self.bBounceIntoPlaceTiming = false;
                self.fBounceIntoPlaceTimeout = 5.0f;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HProp)a;
                self.Global_Tick(DeltaTime);
                var r = self.Rotation;
                r.Yaw = (int)(r.Yaw + 30000f * DeltaTime) & 65535;
                self.SetRotation(r);
                if (self.bBounceIntoPlaceTiming) self.fBounceIntoPlaceTimeout -= DeltaTime;
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (HProp)a;
                self.Velocity *= 0.5f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                self.bBounceIntoPlaceTiming = true;
                if (self.fBounceIntoPlaceTimeout >= 0f && Math.Abs(self.Velocity.Z) > 10f && !self.soundBounce.IsNone)
                    self.PlaySound(self.soundBounce);
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1.0f);
                return 1;
            }
        }
    }

    /// <summary>Hand port of hgame.Jellybean: a random skin (one Rand(17) draw at load), falls (or stays) into place.</summary>
    public partial class Jellybean
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (!bInitialized)
            {
                iSkinTexture = Rand(17);
                bInitialized = true;
            }
            // Owner feedback L50 (render4: "some beans untextured"): the port stopped at the draw; the original then sets
            // Skin from iSkinTexture (switch over 17 HProps.Skins textures). Without it the generic Jellybean's own mesh
            // slot (no texture) was drawn with the default texture, grey.
            if (iSkinTexture >= 0 && iSkinTexture < SkinTextures.Length) Skin = SkinTextures[iSkinTexture];
        }

        /// <summary>hgame.Jellybean.PreBeginPlay's switch (iSkinTexture 0..16 → Skin).</summary>
        static readonly string[] SkinTextures =
        {
            "HProps.Skins.skBeanBlueSpotTex0", "HProps.Skins.skJellybeanTex0", "HProps.Skins.skBeanBlackTex0",
            "HProps.Skins.skBeanPurpleTex0", "HProps.Skins.skBeanRedTex0", "HProps.Skins.skBeanDarkGreenTex0",
            "HProps.Skins.skBeanBogieTex0", "HProps.Skins.skBlueJellyBeanTex0", "HProps.Skins.skGreenJellyBeanTex0",
            "HProps.Skins.skGreenPurpleCheckerBeanTex0", "HProps.Skins.skSpottedJellyBeanTex0", "HProps.Skins.skRedBlackStripeBeanTex0",
            "HProps.Skins.skBeanBrownTex0", "HProps.Skins.skBeanDkBlueTex0", "HProps.Skins.skBeanMauveTex0",
            "HProps.Skins.skBeanOrngeTex0", "HProps.Skins.skBeanYellowyTex0",
        };

        /// <summary>hgame.Jellybean.Touch: HProp's, plus IsA('Tut1Gnome') eating the bean — a class HP2 does not have
        /// (an HP1 leftover), so only HProp's touch remains.</summary>
        public override void Global_Touch(Actor Other) => base.Global_Touch(Other);

        /// <summary>state hgame.Jellybean.BounceIntoPlace (auto): falling or still.</summary>
        public new partial class BounceIntoPlace
        {
            public override void BeginState(Actor a)
            {
                var self = (Jellybean)a;
                base.BeginState(a);
                self.SetPhysics(self.bFallsToGround ? EPhysics.PHYS_Falling : EPhysics.PHYS_None);
            }
        }
    }

    /// <summary>Hand port of hgame.WizardCardIcon (the pickup): the card goes into Harry's card table at the touch.</summary>
    public partial class WizardCardIcon
    {
        /// <summary>hgame.WizardCardIcon.PreBeginPlay.</summary>
        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        /// <summary>hgame.WizardCardIcon.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>hgame.WizardCardIcon.Spawned: a spawned card (chests, vendors) falls and bounces with its FX.</summary>
        public override void Global_Spawned()
        {
            SetPhysics(EPhysics.PHYS_Falling);
            bBouncingState = true;
            Spawn(typeof(WizCard_Explo), null, default, Location);
            Spawn(typeof(Spawn_flash_1), null, default, Location);
            GotoState("bouncing");
        }

        /// <summary>state hgame.WizardCardIcon.bouncing: halve/mirror on hits, stop (Wait) on a floor; spin.</summary>
        public partial class bouncing
        {
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (WizardCardIcon)a;
                self.Velocity *= 0.5f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                if (Vector.Dot(HitNormal, new Vector(0f, 0f, 1f)) > 0.8666f)
                {
                    self.Velocity *= new Vector(0f, 0f, 1f);
                    self.GotoState("Wait");
                }
                self.PreviousLocation = self.Location;
            }

            public override void Tick(Actor a, float Delta)
            {
                var self = (WizardCardIcon)a;
                self.NewRot = self.Rotation;
                self.NewRot.Yaw = (int)(self.NewRot.Yaw + 50000f * Delta);
                self.SetRotation(self.NewRot);
            }
        }

        /// <summary>state hgame.WizardCardIcon.Wait (auto): spin in place.</summary>
        public partial class Wait
        {
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) { }

            public override void Tick(Actor a, float Delta)
            {
                var self = (WizardCardIcon)a;
                if (self.bBouncingState)
                {
                    self.bBouncingState = false;
                    self.GotoState("bouncing");
                }
                self.NewRot = self.Rotation;
                self.NewRot.Yaw = (int)(self.NewRot.Yaw + 50000f * Delta);
                self.SetRotation(self.NewRot);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.Sleep(1.0f); return 0; }
        }

        /// <summary>
        /// hgame.WizardCardIcon.Touch: Harry only (CanPickupNow); optional Event; the card's owner = Harry in its card item
        /// (count changes at once); celebration FX every 10th bronze/silver card; cards Harry already has leave the level;
        /// then HProp's touch (PickupProp).
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            var h = Other as harry;
            if (h == null || !CanPickupNow(Other)) return;
            CoopPicker = h;   // Not the original (co-op, O2 round 3): who picked it up (Coop.cs)
            var rotFx = new Rotator(16464, 0, 0);
            if (bPickupSendsEvent) TriggerEvent(Event, this, null);
            Type classItem = null;
            if (this is BronzeCards) classItem = typeof(StatusItemBronzeCards);
            else if (this is SilverCards) classItem = typeof(StatusItemSilverCards);
            else if (this is Goldcards) classItem = typeof(StatusItemGoldCards);
            var ms = PlayerHarry.managerStatus;
            var sg = (StatusGroupWizardCards)ms.GetStatusGroup(typeof(StatusGroupWizardCards));
            var si = (StatusItemWizardCards)sg.GetStatusItem(classItem);
            int before = si.nCount;
            si.SetCardOwner(Id, StatusItemWizardCards.ECardOwner.CardOwner_Harry);
            int after = si.nCount;
            if (this is BronzeCards || this is SilverCards)
            {
                if (before != after)
                {
                    bool bronze = this is BronzeCards;
                    if (after % 10 == 0)
                    {
                        FancySpawn(bronze ? typeof(BronzeStamina) : typeof(SilverUnlock), null, default, default, rotFx);
                        PlayerHarry.DoCelebrateCardSet(bronze);
                    }
                    else FancySpawn(bronze ? typeof(BronzePickup) : typeof(SilverPickup), null, default, default, rotFx);
                }
            }
            else if (this is Goldcards) FancySpawn(typeof(GoldPickup), null, default, default, rotFx);
            sg.RemoveHarryOwnedCardsFromLevel(this);
            base.Global_Touch(Other);
        }
    }

    /// <summary>Hand port of hgame.SavePoint: a bobbing book; Harry's touch saves (once by default) and it fades back in.</summary>
    public partial class SavePoint
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            vLoc = Location;
            var d = (SavePoint)Activator.CreateInstance(GetType());
            AmbientSound = d.AmbientSound;
            SoundRadius = d.SoundRadius;
            SoundVolume = d.SoundVolume;
            SoundPitch = d.SoundPitch;
        }

        /// <summary>hgame.SavePoint.Tick: bob while active; else fade in over the default fWaitTime.</summary>
        public override void Global_Tick(float dtime)
        {
            base.Global_Tick(dtime);
            if (bActive)
            {
                var off = new Vector(fBobAmount * 0.2f * (float)Math.Cos(Level.TimeSeconds * 1 * 3), 0f, fBobAmount * (float)Math.Sin(Level.TimeSeconds * 2 * 3));
                SetLocation(vLoc + Rot(off, Rotation));
            }
            else
            {
                if (fWaitTime > 0f) fWaitTime -= dtime;
                else { fWaitTime = 0f; bActive = true; }
                float def = ((SavePoint)Activator.CreateInstance(GetType())).fWaitTime;
                Opacity = 1.0f - fWaitTime / def;
                SoundVolume = (byte)(128 * Opacity);
            }
        }

        /// <summary>hgame.SavePoint.OnSaveGame: alive Harry only; destroyed when bSaveOnce; health topped to the minimum for
        /// the save, then restored; harry.SaveGame (PlayerPawn: bQueuedToSaveGame — the save writer is H2.8).</summary>
        public virtual void OnSaveGame()
        {
            if (PlayerHarry.GetHealthCount() <= 0) return;
            bActive = false;
            if (bSaveOnce) Destroy();
            fWaitTime = ((SavePoint)Activator.CreateInstance(GetType())).fWaitTime;
            Opacity = 0f;
            int health = PlayerHarry.GetHealthCount();
            if (health < PlayerHarry.iMinHealthAfterDeath) PlayerHarry.SetHealth(PlayerHarry.iMinHealthAfterDeath);
            PlayerHarry.SaveGame();
            PlayerHarry.SetHealth(health);
        }

        /// <summary>hgame.SavePoint.Touch: a Harry while active.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other is harry && bActive) OnSaveGame();
        }
    }
}
