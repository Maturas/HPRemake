using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// H3.3 part 5: pickups, collections and save books of HP3_Adv1Express (0050 beans, 0080 chests, 0090 SaveBook, 0130 frog).
// Hand ports of Engine.Pickup / Engine.Inventory (work/hp3/src/Engine/Pickup.uc, Inventory.uc: the stand-ins HP.Sim does
// not port), kwGame.KWPickup, kwGame.KWInventoryCollection, the KWPawn inventory/health helpers, HGame.HPPickup/Jellybean,
// HGame.ChocolateFrog, kwGame.KWGenericSpawner (chests), kwGame.SavePoint and HGame.SaveBook.
// Not ported (labelled): emitters (PickupFXClass, AmbientFX, spawner particles), sounds (Bink audio, H3D3), the HUD's
// FadeHudItem (the counters are read from the inventory by the presentation), the persistent store (PersistentStore,
// Save/RestorePersistentData), saving itself (HPHeroController.SaveSlottedGame: no HP3 save game yet).

namespace HP.Game.HP3.Engine
{
    public partial class Pickup
    {
        /// <summary>Engine.Pickup.SpawnCopy: the held Inventory or a new InventoryType owned by Other; GiveTo(Other).</summary>
        public virtual Inventory SpawnCopy(Pawn Other)
        {
            Inventory Copy;
            if (Inventory is Inventory held) { Copy = held; Inventory = null; }
            else Copy = Spawn(InventoryType, Other, default, null, new Rotator(0, 0, 0)) as Inventory;
            Copy?.GiveTo(Other);
            return Copy;
        }

        /// <summary>Engine.Pickup.AnnouncePickup: Receiver.HandlePickup (HPPawn: the HUD item), PickupSound.</summary>
        public virtual void AnnouncePickup(Pawn Receiver)
        {
            (Receiver as HGame.HPPawn)?.HandlePickup(this);
            PlaySound(PickupSound);
        }

        /// <summary>Engine.Pickup.SetRespawn: GameInfo.ShouldRespawn is false in single player (NetMode 0) and for a
        /// RespawnTime of 0 → Destroy.</summary>
        public virtual void SetRespawn()
        {
            if (RespawnTime != 0f) StartSleeping();   // ShouldRespawn: NetMode 0 → false; co-op host: RespawnTime != 0 (all 0 here)
            else Destroy();
        }

        /// <summary>Engine.Pickup.Landed (event): GotoState('Pickup').</summary>
        public override void Global_Landed(Vector HitNormal) => GotoState("Pickup");

        /// <summary>Engine.Pawn.CanPickupInventory: bCanPickupInventory (Avifor/Lapifor overrides not ported).</summary>
        static bool CanPickupInventory(Pawn p, Pickup aPickup) => p.bCanPickupInventory;

        /// <summary>
        /// Engine.Pickup state Pickup ValidTouch: a living pawn that may pick up, in sight (FastTrace), and
        /// GameInfo.PickupQuery (no inventory, or the chain's HandlePickupQuery declines) → TriggerEvent(Event).
        /// </summary>
        internal bool PickupValidTouch(Actor Other)
        {
            var p = Other as Pawn;
            if (p == null || !CanPickupInventory(p, this) || p.Health <= 0) return false;
            if (!FastTrace(Other.Location, Location)) return false;
            bool allow = !(p.Inventory is Inventory inv) || !inv.HandlePickupQuery(this);
            if (!allow) return false;
            TriggerEvent(Event, this, p);
            return true;
        }

        /// <summary>Engine.Pickup state Pickup Touch: ValidTouch → OnEvent('OnTouchPickup') (KWPawn), SpawnCopy,
        /// AnnouncePickup, SetRespawn, Copy.PickupFunction. GetAlternatePickupActor: None (Avifor/Lapifor only).</summary>
        internal void PickupTouch(Actor Other)
        {
            if (!ValidTouch(Other)) return;
            (Other as KWPawn)?.OnEvent("OnTouchPickup");
            var p = (Pawn)Other;
            var Copy = SpawnCopy(p);
            AnnouncePickup(p);
            SetRespawn();
            Copy?.PickupFunction(p);
        }

        public partial class Pickup_State
        {
            public override bool ReadyToPickup(Pickup self, float MaxWait) => true;
            public override bool ValidTouch(HP.Game.HP3.Engine.Pickup self, Actor Other) => self.PickupValidTouch(Other);
            public override void Touch(Actor self, Actor Other) => ((Pickup)self).PickupTouch(Other);
            public override void CheckTouching(Pickup self)
            {
                foreach (var t in (Actor[])self.Touching.Clone()) if (t is Pawn p && !self.bDeleteMe) self.Touch(p);
            }
            public override void Timer(Actor self) { if (((Pickup)self).bDropped) self.GotoState("FadeOut"); }
            public override void BeginState(Actor self) { }   // bDropped: navigation + 8 s timer (no dropped pickups here)
            public override void EndState(Actor self) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) ((Pickup)a).CheckTouching();
                return Stop;
            }
        }
    }

    public partial class Inventory
    {
        /// <summary>Engine.Inventory.GiveTo: Instigator = Other; Other.AddInventory(self) → state '' else Destroy.</summary>
        public virtual void GiveTo(Pawn Other)
        {
            Instigator = Other;
            bool added = Other is KWPawn k ? k.AddInventory(this) : AddToChain(Other, this);
            if (added) GotoState(Name.None);
            else Destroy();
        }

        /// <summary>Engine.Pawn.AddInventory (the base the KW pawns call as Super): append to the chain unless present.</summary>
        internal static bool AddToChain(Pawn owner, Inventory NewItem)
        {
            Actor Last = owner;
            for (var inv = owner.Inventory; inv != null; inv = inv.Inventory)
            {
                if (inv == NewItem) return false;
                Last = inv;
            }
            NewItem.SetOwner(owner);
            NewItem.Inventory = null;
            Last.Inventory = NewItem;
            return true;
        }

        /// <summary>Engine.Inventory.HandlePickupQuery: the item's InventoryType is this class, else ask the chain.</summary>
        public virtual bool HandlePickupQuery(Pickup item)
        {
            if (item.InventoryType == GetType()) return true;
            return Inventory is Inventory next && next.HandlePickupQuery(item);
        }

        /// <summary>Engine.Inventory.PickupFunction: empty.</summary>
        public virtual void PickupFunction(Pawn Other) { }

        /// <summary>Engine.Inventory.Destroyed: unlinks itself from its owner's chain (Pawn.DeleteInventory).</summary>
        public override void Global_Destroyed()
        {
            if (Owner is Pawn p)
                for (Actor prev = p; prev != null; prev = prev.Inventory)
                    if (prev.Inventory == this) { prev.Inventory = Inventory; break; }
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class KWPickup
    {
        /// <summary>kwGame.KWPickup.PreBeginPlay: random yaw (Rand(50000)), rotating or not. Software rendering: no.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            var r = Rotation;
            r.Yaw = (r.Yaw + Rand(50000)) & 65535;
            SetRotation(r);
            if (!bRotating) RotationRate.Yaw = 0;
            else SetPhysics(EPhysics.PHYS_Rotating);
        }

        /// <summary>kwGame.KWPickup.SetInitialState (event): BounceIntoPlace when bBounceIntoPlace, else Super (the auto
        /// state Pickup).</summary>
        public override void Global_SetInitialState()
        {
            if (bBounceIntoPlace) GotoState("BounceIntoPlace");
            else base.Global_SetInitialState();
        }

        /// <summary>kwGame.KWPickup.PostBeginPlay: Super; the AmbientFX emitter is not ported.</summary>
        public override void Global_PostBeginPlay() { }

        public virtual void SetAmbientFXFlag(bool flag) { }
        public override void CheckForDistance() { }   // visual distance fade (DrawScale/bHidden by camera distance): presentation, not ported

        /// <summary>kwGame.KWPickup.AnnouncePickup: HasBeenPickedUp (persistent store not ported), HandlePickup when
        /// bShowHUD, PickupSound; PickupFXClass/AmbientFX not ported.</summary>
        public override void AnnouncePickup(Pawn Receiver)
        {
            HasBeenPickedUp = 1;
            if (bShowHUD) (Receiver as HGame.HPPawn)?.HandlePickup(this);
            PlaySound(PickupSound);
        }

        /// <summary>kwGame.KWPickup.MakeGhost: hidden, no collision.</summary>
        public virtual void MakeGhost()
        {
            bHidden = true;
            SetCollision(false, false, false);
        }

        public virtual void SavePersistentData() { }
        public virtual void RestorePersistentData() { }
        public virtual void PostPersistentDataRestored() { }

        /// <summary>state BounceIntoPlace extends Engine.Pickup.Pickup: falls and bounces (half speed, mirrored) until it
        /// lands (Pickup.Landed → Pickup) or has rested fBounceIntoPlaceTimeout seconds. The Pickup state's Touch is
        /// inherited (the scaffold does not model cross-class state extends: delegated here).</summary>
        public partial class BounceIntoPlace
        {
            public override void BeginState(Actor a)
            {
                var self = (KWPickup)a;
                self.bBounce = true;
                self.SetPhysics(EPhysics.PHYS_Falling);
                self.bBouncingIntoPlace = false;
            }
            public override void EndState(Actor a)
            {
                var self = (KWPickup)a;
                self.bBounce = true;
                if (!self.bRotating) { self.RotationRate.Yaw = 0; self.SetPhysics(EPhysics.PHYS_None); }
                else { self.SetPhysics(EPhysics.PHYS_Rotating); self.bCollideWorld = false; }
            }
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (KWPickup)a;
                if (self.bBounceIntoPlace && self.fBounceIntoPlaceTimeout >= 0f)
                {
                    if (self.Velocity.Z == 0f) self.fBounceIntoPlaceTimeout -= DeltaTime;
                }
                else self.GotoState("Pickup");
            }
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (KWPickup)a;
                self.Velocity *= 0.5f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                self.bBouncingIntoPlace = true;
                if (self.fBounceIntoPlaceTimeout >= 0f)
                {
                    // H3.CHK: the bounce sound (BounceSound at |Velocity.Z| / 100) was not ported.
                    if (Math.Abs(self.Velocity.Z) > 10f) self.PlaySound(self.BounceSound, SoundSlot.Misc, Math.Abs(self.Velocity.Z) / 100f);
                    else self.Velocity.Z = 0f;
                }
            }
            public override void Touch(Actor self, Actor Other) => ((KWPickup)self).PickupTouch(Other);
            public override bool ValidTouch(HP.Game.HP3.Engine.Pickup self, Actor Other) => self.PickupValidTouch(Other);

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1f);
                return 1;
            }
        }

        static Vector MirrorVectorByNormal(Vector V, Vector N) => V - N * (2f * Dot(V, N));
    }

    public partial class KWInventoryCollection
    {
        public override bool HandlePickupQuery(HP.Game.HP3.Engine.Pickup item) => false;
        public override void TravelPreAccept() { iNumItems--; }
        public override int GetItemCount() => iNumItems;
        public virtual int AddToItemCount(int iItems)
        {
            iNumItems = iMaxItems == -1 ? iNumItems + iItems : Math.Min(iMaxItems, iNumItems + iItems);
            return iNumItems;
        }
        public virtual int SubtractFromItemCount(int iItems) { iNumItems = Math.Max(0, iNumItems - iItems); return iNumItems; }
        public virtual int SetMaxItemCount(int iNewMaxItemCount) { int o = iMaxItems; iMaxItems = iNewMaxItemCount; return o; }
    }

    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.FindInventoryType: the first item of exactly that class in the chain.</summary>
        public virtual HP.Game.HP3.Engine.Inventory FindInventoryType(Type DesiredClass)
        {
            int count = 0;
            for (var inv = Inventory; inv != null && count++ <= 1000; inv = inv.Inventory)
                if (inv.GetType() == DesiredClass) return inv as HP.Game.HP3.Engine.Inventory;
            return null;
        }

        /// <summary>
        /// kwGame.KWPawn.AddInventory: a KWInventoryCollection goes to the level's InventoryCarrierPawn — appended when the
        /// carrier has none of its class, else that collection counts it — and the collection's count +1; other items use
        /// Engine.Pawn.AddInventory. Controller.NotifyAddInventory not ported (no HP3 controller uses it here).
        /// </summary>
        public virtual bool AddInventory(HP.Game.HP3.Engine.Inventory NewItem)
        {
            if (NewItem == null) return false;
            if (NewItem is KWInventoryCollection)
            {
                var carrier = Level.InventoryCarrierPawn ?? this;
                var existing = (carrier as KWPawn)?.FindInventoryType(NewItem.GetType()) as KWInventoryCollection;
                KWInventoryCollection c;
                bool ret;
                if (existing == null)
                {
                    Actor Last = carrier;
                    for (var inv = carrier.Inventory; inv != null; inv = inv.Inventory) Last = inv;
                    NewItem.SetOwner(carrier);
                    NewItem.Inventory = null;
                    Last.Inventory = NewItem;
                    c = (KWInventoryCollection)NewItem;
                    ret = true;
                }
                else { c = existing; ret = false; }
                c.AddToItemCount(1);
                return ret;
            }
            return HP.Game.HP3.Engine.Inventory.AddToChain(this, NewItem);
        }

        /// <summary>kwGame.KWPawn.GetInventoryCount: the count of the carrier's collection whose PickupClass is named so.</summary>
        public virtual int GetInventoryCount(Name InventoryClassName)
        {
            int iCount = 0;
            var carrier = Level.InventoryCarrierPawn;
            if (carrier == null) return 0;
            for (var inv = carrier.Inventory; inv != null; inv = inv.Inventory)
                if (inv is KWInventory k && k.PickupClass != null && string.Equals(k.PickupClass.Name, InventoryClassName.Text, StringComparison.OrdinalIgnoreCase))
                    iCount = k.GetItemCount();
            return iCount;
        }

        /// <summary>kwGame.KWPawn.AddToInventoryCollection: count iNumItems into the carrier's collection of that class
        /// (spawned and added when missing).</summary>
        public virtual bool AddToInventoryCollection(Type CollectionClass, int iNumItems)
        {
            var carrier = Level.InventoryCarrierPawn as KWPawn;
            if (carrier == null) return false;
            for (var inv = carrier.Inventory; inv != null; inv = inv.Inventory)
                if (inv is KWInventoryCollection c && c.GetType() == CollectionClass) { c.AddToItemCount(iNumItems); return true; }
            var NewItem = Spawn(CollectionClass) as KWInventoryCollection;
            if (NewItem == null) return false;
            carrier.AddInventory(NewItem);
            NewItem.AddToItemCount(iNumItems - 1);
            return true;
        }

        /// <summary>kwGame.KWPawn.GetHealth: Health/100 clamped to 0..1.</summary>
        public virtual float GetHealth() => Math.Clamp(Health / 100f, 0f, 1f);

        /// <summary>kwGame.KWPawn.AddHealth: Health += Amount clamped to 0..MaxHealth; the HUD's health item fade is
        /// presentation's item 0 is faded.</summary>
        public virtual void AddHealth(float Amount)
        {
            Health = (int)Math.Clamp(Health + Amount, 0f, MaxHealth);
            Hp3Game.HudOf(Controller as PlayerController)?.FadeHudItem(0);   // KWHud(PlayerController(Controller).myHUD).FadeHudItem(0)
        }

        public virtual void AddHealthToCompanions(float Amount)
        {
            for (int i = 0; i < 2; i++) TrailingChar[i]?.AddHealth(Amount);
        }

        public virtual void AddHealthToCompanionsAndSelf(float Amount)
        {
            if (IsLeadChar()) { AddHealthToCompanions(Amount); AddHealth(Amount); }
            else if (IsTrailingChar() && KWAIController?.LeadChar != null) KWAIController.LeadChar.AddHealthToCompanionsAndSelf(Amount);
            else AddHealth(Amount);
        }

        public virtual void AddHealthUpToMinPercent(float fMinHealthPercent)
        {
            if (Health / MaxHealth < fMinHealthPercent) Health = (int)(MaxHealth * fMinHealthPercent);
        }

        public virtual void AddHealthUpToMinPercent_Companions(float fMinHealthPercent)
        {
            for (int i = 0; i < 2; i++) TrailingChar[i]?.AddHealthUpToMinPercent(fMinHealthPercent);
        }

        public virtual void AddHealthUpToMinPercent_CompanionAndSelf(float fMinHealthPercent)
        {
            if (IsLeadChar()) { AddHealthUpToMinPercent_Companions(fMinHealthPercent); AddHealthUpToMinPercent(fMinHealthPercent); }
            else if (IsTrailingChar() && KWAIController?.LeadChar != null) KWAIController.LeadChar.AddHealthUpToMinPercent_CompanionAndSelf(fMinHealthPercent);
            else AddHealthUpToMinPercent(fMinHealthPercent);
        }

        /// <summary>kwGame.KWPawn.SaveOnTouchingSavePoint: true.</summary>
        public virtual bool Global_SaveOnTouchingSavePoint() => true;
        /// <summary>kwGame.KWPawn.OnSaveGame: empty.</summary>
        public virtual void OnSaveGame() { }
    }

    public partial class SavePoint
    {
        /// <summary>kwGame.SavePoint.PreBeginPlay: Super; the ambient sound defaults (sound not ported).</summary>
        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        /// <summary>kwGame.SavePoint.OnSaveGame: the hero's OnSaveGame, inactive, heal the party up to fMinHealthPercent,
        /// KWHeroController.SaveGame (not ported: no HP3 save game), destroyed when bSaveOnce.</summary>
        public virtual void OnSaveGame()
        {
            var hero = Level.PlayerHeroActor as KWPawn;
            hero?.OnSaveGame();
            bActive = false;
            hero?.AddHealthUpToMinPercent_CompanionAndSelf(fMinHealthPercent);
            Hp3Game.NoteSaveRequest(this);
            if (bSaveOnce) Destroy();
        }

        public override void Global_Trigger(Actor Other, Pawn P) => OnSaveGame();

        public override void Global_Touch(Actor Other)
        {
            if (Other == Level.PlayerHeroActor && bActive && Other is KWPawn k && k.SaveOnTouchingSavePoint()) OnSaveGame();
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        /// <summary>HGame.HPPawn.HandlePickup: the HUD fades in the pickup's HudItem (KWHud.FadeHudItem — presentation,
        /// recorded as <see cref="Hp3Game.LastHudItem"/> for the overlay).</summary>
        public virtual void HandlePickup(HP.Game.HP3.Engine.Pickup Pickup)
        {
            if (!bCanPickupInventory || !(Pickup is HPPickup hp)) return;
            Hp3Game.NoteHudItem(this, hp.HudItem);
            Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController)?.FadeHudItem(hp.HudItem);
        }

        /// <summary>HGame.HPPawn.AddHealthToCompanionsAndSelf: every other HPHeroPawn and itself.</summary>
        public override void AddHealthToCompanionsAndSelf(float Amount)
        {
            foreach (var h in AllActors<HPHeroPawn>()) if (h != this) h.AddHealth(Amount);
            AddHealth(Amount);
        }
    }

    public partial class HPHeroPawn
    {
        /// <summary>HGame.HPHeroPawn.SaveOnTouchingSavePoint: not under a cut-scene controller, the trailing companions
        /// agree; ControlCreature check not ported (none in this level).</summary>
        public override bool Global_SaveOnTouchingSavePoint()
        {
            if (Controller is KWCutController) return false;
            for (int i = 0; i < 2; i++) if (TrailingChar[i] != null && !TrailingChar[i].SaveOnTouchingSavePoint()) return false;
            return true;
        }

        /// <summary>HGame.HPHeroPawn.OnSaveGame: Super; PrepareForReset (death-reset bookkeeping) not ported.</summary>
        public override void OnSaveGame() { }
    }

    public partial class Jellybean
    {
        /// <summary>HGame.Jellybean.PreBeginPlay: Super; a random bean skin (RandSkins is not loaded: presentation).</summary>
        public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Rand(10); }
    }

    public partial class ChocolateFrog
    {
        /// <summary>HGame.ChocolateFrog.PostBeginPlay: Super; FrogGroundSpeed, hop as every movement anim.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            GroundSpeed = FrogGroundSpeed;
            BaseMovementRate = GroundSpeed;
            for (int i = 0; i < 4; i++) MovementAnims[i] = FrogWalkAnim;
        }

        /// <summary>HGame.ChocolateFrog.AddHealthToPlayer: a hero pawn (or its lead char) gets HealthToAddToCompanions for
        /// the party; emitter and sound not ported.</summary>
        public virtual bool AddHealthToPlayer(Actor Other)
        {
            if (!(Other is HPHeroPawn)) return false;
            var k = (KWPawn)Other;
            var A = k.bIsMainPlayer ? k : k.GetLeadChar();
            if (A == null) return false;
            PlaySound(FrogDestroySound);
            A.AddHealthToCompanionsAndSelf(HealthToAddToCompanions);
            return true;
        }

        public override void Global_Bump(Actor Other) { if (AddHealthToPlayer(Other)) Destroy(); }
        public override void Global_Touch(Actor Other) { if (AddHealthToPlayer(Other)) Destroy(); }
    }

    public partial class SaveBook
    {
        /// <summary>HGame.SaveBook.BeginPlay: Super; vLoc; the TempAttachType actor (HGame.SaveBookFX, the book's sparkles)
        /// spawned, owned by the book and trailing it (PHYS_Trailer). H3.CHK round 3: the attachment was not ported (the
        /// save books had no sparkles).</summary>
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            vLoc = Location;
            if (TempAttachType != null)
            {
                TempAttachedActor = Spawn(TempAttachType, this);
                TempAttachedActor?.SetPhysics(EPhysics.PHYS_Trailer);
            }
        }

        /// <summary>HGame.SaveBook.Destroyed: Super; the attachment killed (an emitter) or destroyed (H3.CHK round 3).</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            if (TempAttachedActor != null)
            {
                if (TempAttachedActor is HP.Game.HP3.Engine.Emitter em) em.Kill();
                else TempAttachedActor.Destroy();
            }
        }

        /// <summary>HGame.SaveBook.OnSaveGame: hero OnSaveGame; a dead hero does not save; heal up to fMinHealthPercent;
        /// state Saving.</summary>
        public override void OnSaveGame()
        {
            var hero = Level.PlayerHeroActor as KWPawn;
            if (hero == null) return;
            hero.OnSaveGame();
            if (hero.GetHealth() == 0f) return;
            hero.AddHealthUpToMinPercent_CompanionAndSelf(fMinHealthPercent);
            GotoState("Saving");
        }

        /// <summary>HGame.SaveBook.Tick: bobs around vLoc while active; after a wait, active again.</summary>
        public override void Global_Tick(float dtime)
        {
            if (bActive)
                SetLocation(vLoc + Rot(new Vector(fBobAmountHoriz * (float)Math.Cos(Level.TimeSeconds * 6f / fCycleTimeHoriz), 0f,
                    fBobAmountVert * (float)Math.Sin(Level.TimeSeconds * 6f / fCycleTimeVert)), Rotation));
            else if (fWaitTime > 0f) fWaitTime -= dtime;
            else { fWaitTime = 0f; bActive = true; }
        }

        public partial class Saving
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>Play the pickup sound, wait 0.1 s and request a checkpoint. Remove one-use books after 0.2 s.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SaveBook)a;
                switch (pc)
                {
                    case 0: self.PlaySound(self.PickupSound); self.Sleep(0.1f); return 1;
                    case 1: Hp3Game.NoteSaveRequest(self); self.Sleep(0.1f); return 2;
                    case 2: self.Sleep(0.1f); return 3;
                    case 3: if (self.bSaveOnce) self.Destroy(); return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>
        /// A save point/book asked to save (HPHeroController.SaveSlottedGame / KWHeroController.SaveGame). Logged in the
        /// cut-scene log ("save requested by ...") and recorded on the world for the session (<see cref="TakeSaveRequest"/>),
        /// which writes its save slot. **Not the original (labelled, H3.4):** HP3 writes a UE2 snapshot of the persistent
        /// store and the level to ..\Save\*.usa; the remake writes its own snapshot save of the simulation (the slot
        /// mechanism HP1/HP2 use).
        /// </summary>
        public static void NoteSaveRequest(Actor by)
        {
            CutLog.Add(by?.XLevel, $"save requested by {by?.ObjectName}");
            if (by?.XLevel == null) return;
            lock (_saves) { _saves.Remove(by.XLevel); _saves.Add(by.XLevel, by.ObjectName.IsNone ? "save" : by.ObjectName.Text); }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, string> _saves = new System.Runtime.CompilerServices.ConditionalWeakTable<World, string>();

        /// <summary>The pending save request of a world (the requesting actor's name), cleared; null when none.</summary>
        public static string TakeSaveRequest(World w)
        {
            if (w == null) return null;
            lock (_saves)
            {
                if (!_saves.TryGetValue(w, out var s)) return null;
                _saves.Remove(w);
                return s;
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, object> _loads = new System.Runtime.CompilerServices.ConditionalWeakTable<World, object>();

        internal static void NoteLoadRequest(World w)
        {
            if (w != null) _loads.GetOrCreateValue(w);
        }

        public static bool HasLoadRequest(World w) => w != null && _loads.TryGetValue(w, out _);

        public static void AcknowledgeLoadRequest(World w)
        {
            if (w != null) _loads.Remove(w);
        }

        /// <summary>KWHud.FadeHudItem(item) from HPPawn.HandlePickup: the HUD counter to show (presentation); logged.</summary>
        public static void NoteHudItem(Actor by, int item) => CutLog.Add(by?.XLevel, $"hud item {item} ({by?.ObjectName})");
    }
}
