using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): the wand's Inventory/Weapon bookkeeping (H2.9 §5 item 1; every level's Harry, the duellists) —
// Engine.Inventory (pickup/item display, the auto state Pickup), Engine.Weapon (PostBeginPlay, WeaponSet, BringUp, the
// Active/Idle states, Finish), Engine.Pawn.AddInventory/ChangedWeapon and hgame.baseWand's overrides. Harry's
// TravelPostAccept (and the duellist's PostBeginPlay) now run the original's sequence: Spawn(baseWand) → BecomeItem →
// AddInventory → WeaponSet (PendingWeapon, ChangedWeapon → RaiseUp → BringUp → Active → Finish → Idle) → GiveAmmo.
// The simulation has no GameInfo (Level.Game is None): PickupQuery, bCoopWeaponMode and the difficulty noise read as
// the Accessed-None defaults (false / skipped). Network fields (RemoteRole, NetPriority) are not modelled.

namespace HP.Game.HP2.Engine
{
    /// <summary>Engine.Pawn's inventory functions over HP.Sim's Pawn (Inventory chain, Weapon, PendingWeapon).</summary>
    public static class Hp2Inventory
    {
        /// <summary>Engine.Pawn.AddInventory: at the head of the chain (once), owned by the pawn.</summary>
        public static bool AddInventory(Pawn p, Inventory NewItem)
        {
            if (NewItem == null) return false;
            for (var Inv = p.Inventory; Inv != null; Inv = Inv.Inventory)
                if (Inv == NewItem) return false;
            NewItem.SetOwner(p);
            NewItem.Inventory = p.Inventory;
            p.Inventory = NewItem;
            return true;
        }

        /// <summary>Engine.Pawn.DeleteInventory: the item leaves Weapon / SelectedItem and the chain, owner none.</summary>
        public static bool DeleteInventory(Pawn p, Inventory Item)
        {
            if (Item == p.Weapon) p.Weapon = null;
            if (Item == p.SelectedItem) p.SelectedItem = null;
            for (Actor Link = p; Link != null; Link = Link.Inventory)
                if (Link.Inventory == Item)
                {
                    Link.Inventory = Item.Inventory;
                    break;
                }
            Item.SetOwner(null);
            return false;   // the original declares bool and returns nothing
        }

        /// <summary>
        /// Engine.Pawn.ChangedWeapon (+ PlayerPawn's SetHand): the pending weapon becomes the weapon and is raised; the
        /// inventory is told. The re-raise of the same weapon and SwitchToBestWeapon are not reached by the wand.
        /// </summary>
        public static void ChangedWeapon(Pawn p)
        {
            var OldWeapon = p.Weapon as Weapon;
            if (p.Weapon == p.PendingWeapon)
            {
                if (p.Weapon is Weapon w && w.IsInState("DownWeapon")) w.BringUp();
                (p.Inventory as Inventory)?.ChangedWeapon();
                p.PendingWeapon = null;
                return;
            }
            if (p.PendingWeapon == null) p.PendingWeapon = p.Weapon;
            p.Weapon = p.PendingWeapon;
            (p.Inventory as Inventory)?.ChangedWeapon();
            (p.Weapon as Weapon)?.RaiseUp(OldWeapon);
            p.PendingWeapon = null;   // (PlayerPawn's SetHand on the pending weapon: none left)
        }
    }

    /// <summary>Hand port of Engine.Inventory (the pickup/item side used by the wand).</summary>
    public partial class Inventory
    {
        /// <summary>Engine.Inventory.Destroyed: its marker forgets it; out of the owner's inventory (Pawn.DeleteInventory).</summary>
        public override void Global_Destroyed()
        {
            if (MyMarker != null) MyMarker.markedItem = null;
            if (Owner is Pawn p) Hp2Inventory.DeleteInventory(p, this);
        }

        /// <summary>Engine.Inventory.PostBeginPlay: the item name from the class when none is set.</summary>
        public override void Global_PostBeginPlay()
        {
            if (string.IsNullOrEmpty(ItemName)) ItemName = GetType().Name;   // GetItemName(string(Class))
            base.Global_PostBeginPlay();
        }

        /// <summary>Engine.Inventory.BecomePickup: the pickup mesh and scale, visible to all, touchable.</summary>
        public virtual void BecomePickup()
        {
            Mesh = PickupViewMesh;
            DrawScale = PickupViewScale;
            bOnlyOwnerSee = false;
            bHidden = false;
            SetCollision(true, false, false);
        }

        /// <summary>Engine.Inventory.BecomeItem: the player-view mesh and scale, owner only, hidden, no collision or physics,
        /// no timer, no glow.</summary>
        public virtual void BecomeItem()
        {
            Mesh = PlayerViewMesh;
            DrawScale = PlayerViewScale;
            bOnlyOwnerSee = true;
            bHidden = true;
            SetCollision(false, false, false);
            SetPhysics(EPhysics.PHYS_None);
            SetTimer(0f, false);
            AmbientGlow = 0;
        }

        /// <summary>Engine.Inventory.GiveTo.</summary>
        public virtual void GiveTo(Pawn Other)
        {
            Instigator = Other;
            BecomeItem();
            Hp2Inventory.AddInventory(Other, this);
            GotoState("Idle2");
        }

        /// <summary>Engine.Inventory.ChangedWeapon: passed down the chain.</summary>
        public virtual void ChangedWeapon() => (Inventory as Inventory)?.ChangedWeapon();

        /// <summary>
        /// auto state Pickup: lying in the world. BeginState shows it as a pickup with world collision (a held item that
        /// was dropped times out); its code re-applies the pickup look, spins a rotating pickup, glows, re-checks touches.
        /// A touch by a living player the game accepts would hand out a copy; the simulation has no GameInfo
        /// (Level.Game.PickupQuery is None: false), so nothing is picked up — as the wand, whose owner is the toucher.
        /// </summary>
        public partial class Pickup
        {
            static readonly string[] _labels = { "Begin", "dropped" };
            public override string[] Labels => _labels;

            public override void ZoneChange(Actor a, ZoneInfo NewZone)
            {
                var self = (Inventory)a;
                if (NewZone == null || !NewZone.bWaterZone || self.Region.Zone == null || self.Region.Zone.bWaterZone) return;
                float splashSize = 2.5E-05f * self.Mass * (250f - 0.5f * self.Velocity.Z);
                if (!NewZone.EntrySound.IsNone) self.PlaySound(NewZone.EntrySound, SoundSlot.Interact, splashSize);
                // Not the original (not modelled): the zone's EntryActor splash (HP.Sim's ZoneInfo keeps no EntryActor;
                // no HP2 water zone has one placed with a pickup falling in).
            }

            /// <summary>Pickup.ValidTouch: a living player the game's PickupQuery accepts (no GameInfo: never).</summary>
            public override bool ValidTouch(Inventory self, Actor Other) => false;

            public override void Touch(Actor a, Actor Other)
            {
                var self = (Inventory)a;
                if (self.ValidTouch(Other)) return;   // (not reached: see ValidTouch)
                if (self.bTossedOut && Other.GetType() == self.GetType() && ((Inventory)Other).bTossedOut) self.Destroy();
            }

            public override void Landed(Actor a, Vector HitNormal)
            {
                var NewRot = a.Rotation;
                NewRot.Pitch = 0;
                a.SetRotation(NewRot);
                a.SetTimer(2.0f, false);
            }

            public override void CheckTouching(Inventory self)
            {
                self.bSleepTouch = false;
                for (int I = 0; I < 4; I++)
                    if (self.Touching[I] is Pawn) self.Touch(self.Touching[I]);
            }

            /// <summary>Pickup.Timer: a dropped held item disappears when unseen (FRand) — the network-role branch first
            /// (the simulation's RemoteRole is not simulated-proxy: as the first call in the original).</summary>
            public override void Timer(Actor a)
            {
                var self = (Inventory)a;
                if (self.RemoteRole != ENetRole.ROLE_SimulatedProxy)
                {
                    self.RemoteRole = ENetRole.ROLE_SimulatedProxy;
                    if (self.bHeldItem) self.SetTimer(self.bTossedOut ? 15.0f : 40.0f, false);
                    return;
                }
                if (self.bHeldItem)
                {
                    if (self.FRand() < 0.1f || !self.PlayerCanSeeMe()) self.Destroy();
                    else self.SetTimer(3.0f, true);
                }
            }

            public override void BeginState(Actor a)
            {
                var self = (Inventory)a;
                self.BecomePickup();
                self.bCollideWorld = true;
                if (self.bHeldItem) self.SetTimer(30.0f, false);
            }

            public override void EndState(Actor a)
            {
                var self = (Inventory)a;
                self.bCollideWorld = false;
                self.bSleepTouch = false;
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Inventory)a;
                if (pc == 0)
                {
                    self.BecomePickup();
                    if (self.bRotatingPickup && self.Physics != EPhysics.PHYS_Falling) self.SetPhysics(EPhysics.PHYS_Rotating);
                }
                if (self.bAmbientGlow) self.AmbientGlow = 255;
                if (self.bSleepTouch) self.CheckTouching();
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of Engine.Weapon (selection side).</summary>
    public partial class Weapon
    {
        /// <summary>
        /// Engine.Weapon.Destroyed: Super (Inventory), then the owner's Weapon cleared if still this one. Reached when a pawn
        /// holding a wand is destroyed (HPawn.stateDestroy, FB1119 L70).
        /// </summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            if (Owner is Pawn p && p.Weapon == this) p.Weapon = null;
        }

        /// <summary>Engine.Weapon.PostBeginPlay: weapon stay, the bots' desirability, the projectiles' speeds and damage
        /// types (class defaults).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetWeaponStay();
            MaxDesireability = 1.2f * AIRating;
            if (ProjectileClass != null && Activator.CreateInstance(ProjectileClass) is Projectile p)
            {
                ProjectileSpeed = p.Speed;
                MyDamageType = p.MyDamageType;
            }
            if (AltProjectileClass != null && Activator.CreateInstance(AltProjectileClass) is Projectile ap)
            {
                AltProjectileSpeed = ap.Speed;
                AltDamageType = ap.MyDamageType;
            }
        }

        /// <summary>Engine.Weapon.SetWeaponStay: bWeaponStay or the game's co-op weapon mode (no GameInfo: unchanged).</summary>
        public virtual void SetWeaponStay() { }

        /// <summary>Engine.Weapon.SetHand: the view/fire offsets for the hand (2 hides the weapon).</summary>
        public virtual void SetHand(float Hand)
        {
            var d = (Weapon)Activator.CreateInstance(GetType());   // Default.*
            if (Hand == 2f)
            {
                PlayerViewOffset.Y = 0f;
                FireOffset.Y = 0f;
                bHideWeapon = true;
                return;
            }
            bHideWeapon = false;
            if (Hand == 0f)
            {
                PlayerViewOffset.X = d.PlayerViewOffset.X * 0.88f;
                PlayerViewOffset.Y = -0.2f * d.PlayerViewOffset.Y;
                PlayerViewOffset.Z = d.PlayerViewOffset.Z * 1.12f;
            }
            else
            {
                PlayerViewOffset.X = d.PlayerViewOffset.X;
                PlayerViewOffset.Y = d.PlayerViewOffset.Y * Hand;
                PlayerViewOffset.Z = d.PlayerViewOffset.Z;
            }
            PlayerViewOffset *= 100f;
            FireOffset.Y = d.FireOffset.Y * Hand;
        }

        /// <summary>Engine.Weapon.GiveAmmo: none for the wand (no AmmoName).</summary>
        public virtual void GiveAmmo(Pawn Other)
        {
            if (AmmoName == null) return;
            Unported.Call("Engine.Weapon.GiveAmmo(ammo)");
        }

        /// <summary>Engine.Weapon.WeaponSet: the first weapon is pending and changed to at once; a switch by priority is
        /// not reached by the wand.</summary>
        public virtual bool WeaponSet(Pawn Other)
        {
            if (Other.Weapon == this) return false;
            if (Other.Weapon == null)
            {
                Other.PendingWeapon = this;
                Hp2Inventory.ChangedWeapon(Other);
                return true;
            }
            GotoState(Name.None);
            Unported.Call("Engine.Weapon.WeaponSet(switch)");
            return false;
        }

        /// <summary>Engine.Weapon.BecomePickup: Inventory's (the display properties restored: presentation).</summary>
        public override void BecomePickup() => base.BecomePickup();

        /// <summary>Engine.Weapon.Finish (a player's weapon): firing again while a fire button is held, else Idle.</summary>
        public virtual void Finish()
        {
            if (bChangeWeapon)
            {
                GotoState("DownWeapon");
                return;
            }
            var PawnOwner = Owner as Pawn;
            if (!(Owner is PlayerPawn))
            {
                GotoState("Idle");   // the AI branch (refire rates) is not reached by the wand's owners
                return;
            }
            var pp = (PlayerPawn)Owner;
            if (PawnOwner == null || PawnOwner.Weapon != this) GotoState("Idle");
            else if (pp.bFire != 0) Global_Fire(0f);
            else if (pp.bAltFire != 0) Global_AltFire(0f);
            else GotoState("Idle");
        }

        /// <summary>Engine.Weapon.BringUp: the owner's hand and zoom (PlayerPawn), the select animation, Active.</summary>
        public virtual void BringUp()
        {
            if (Owner is PlayerPawn pp)
            {
                SetHand(pp.Handedness);
                pp.bZooming = false;   // EndZoom
                pp.DesiredFOV = pp.DefaultFOV;
            }
            bWeaponUp = false;
            PlaySelect();
            GotoState("Active");
        }

        public virtual void RaiseUp(Weapon OldWeapon) => BringUp();

        public virtual bool Global_PutDown()
        {
            bChangeWeapon = true;
            return true;
        }

        /// <summary>Engine.Weapon.PlaySelect: the select animation, the owner's select sound.</summary>
        public virtual void PlaySelect()
        {
            PlayAnim("Select", 1.0f, 0.0f);
            if (Owner != null && !SelectSound.IsNone) Owner.PlaySound(SelectSound, SoundSlot.Misc, (Owner as Pawn)?.SoundDampening);
        }

        public virtual void PlayPostSelect() { }
        public virtual void PlayIdleAnim() { }

        /// <summary>state Idle: fires once if a button is held on entry; idle animation.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void AnimEnd(Actor a) => ((Weapon)a).PlayIdleAnim();
            public override bool PutDown(Weapon self)
            {
                self.GotoState("DownWeapon");
                return true;
            }
            public override int Code(Actor a, int pc)
            {
                var self = (Weapon)a;
                self.bPointing = false;
                var o = self.Owner as PlayerPawn;   // Pawn(Owner).bFire: HP.Sim keeps the fire bytes on PlayerPawn (AI pawns: 0)
                if (o != null && o.bFire != 0) self.Fire(0f);
                if (o != null && o.bAltFire != 0) self.AltFire(0f);
                self.Disable("AnimEnd");
                self.PlayIdleAnim();
                return StateNode.Stop;
            }
        }

        /// <summary>state Active: raising (no firing); then weapon up, Finish.</summary>
        public partial class Active
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void Fire(Inventory self, float Value) { }
            public override void AltFire(Inventory self, float Value) { }
            public override bool PutDown(Weapon self)
            {
                if (self.bWeaponUp || self.AnimFrame < 0.75f) self.GotoState("DownWeapon");
                else self.bChangeWeapon = true;
                return true;
            }
            public override void BeginState(Actor a) => ((Weapon)a).bChangeWeapon = false;
            public override int Code(Actor a, int pc)
            {
                var self = (Weapon)a;
                switch (pc)
                {
                    case 0:
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.bChangeWeapon)
                        {
                            self.GotoState("DownWeapon");
                            return StateNode.Stop;
                        }
                        self.bWeaponUp = true;
                        self.PlayPostSelect();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.Finish();
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }
    }
}

namespace HP.Game.HP2.hgame
{
    /// <summary>hgame.baseWand's item/selection overrides.</summary>
    public partial class baseWand
    {
        /// <summary>hgame.baseWand.BecomeItem: an item, but visible (the wand in Harry's hand).</summary>
        public override void BecomeItem()
        {
            base.BecomeItem();
            bHidden = false;
        }

        public override void BecomePickup() => base.BecomePickup();

        /// <summary>hgame.baseWand.Finish: with Fire held a 60 % chance of its Timer first; Weapon's.</summary>
        public override void Finish()
        {
            if (Owner is PlayerPawn p && p.bFire != 0 && FRand() < 0.6f) Global_Timer();
            base.Finish();
        }

        public override void PlayIdleAnim() { }

        /// <summary>The wand handed to its owner as the original's harry.TravelPostAccept / Duellist.PostBeginPlay do:
        /// BecomeItem, AddInventory, WeaponSet, GiveAmmo.</summary>
        public static void GiveToOwner(Pawn owner, baseWand weap)
        {
            if (weap == null) return;
            weap.BecomeItem();
            Engine.Hp2Inventory.AddInventory(owner, weap);
            weap.WeaponSet(owner);
            weap.GiveAmmo(owner);
        }
    }
}
