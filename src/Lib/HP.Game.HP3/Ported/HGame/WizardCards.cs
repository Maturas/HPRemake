using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        public static HGame.WizardCardManager WizardCardManagerOf(World world)
        {
            if (world?.Level == null) return null;
            foreach (var actor in world.Actors)
                if (actor is HGame.WizardCardManager manager && !manager.bDeleteMe) return manager;
            return world.Level.Spawn<HGame.WizardCardManager>();
        }
    }
}

namespace HP.Game.HP3.HGame
{
    using EnginePickup = HP.Game.HP3.Engine.Pickup;
    using Inventory = HP.Game.HP3.Engine.Inventory;

    public partial class WizardCardManager
    {
        public virtual int GetFoundCardCount() => Cards.Count(card => card.Status == EWizardCardStatus.WCS_OwnedByPlayer);

        public virtual void MarkWizardCardAsOwned(Type cardClass)
        {
            int index = Cards.FindIndex(card => card.CardClass == cardClass);
            if (index < 0) return;
            var card = Cards[index];
            card.Status = EWizardCardStatus.WCS_OwnedByPlayer;
            Cards[index] = card;
        }

        public virtual void WizardCardFound(WizardCardInvItem item) => MarkWizardCardAsOwned(item.CardClass);

        public virtual bool HasWizardCardBeenFound(Type cardClass) =>
            Cards.Exists(card => card.CardClass == cardClass && card.Status == EWizardCardStatus.WCS_OwnedByPlayer);

        public string SaveFound() => string.Join(",", Cards
            .Where(card => card.Status == EWizardCardStatus.WCS_OwnedByPlayer && card.CardClass != null)
            .Select(card => card.CardClass.Name));

        public void RestoreFound(string found)
        {
            if (string.IsNullOrEmpty(found)) return;
            var names = new HashSet<string>(found.Split(','), StringComparer.Ordinal);
            for (int i = 0; i < Cards.Count; i++)
            {
                var card = Cards[i];
                if (card.CardClass == null || !names.Contains(card.CardClass.Name)) continue;
                card.Status = EWizardCardStatus.WCS_OwnedByPlayer;
                Cards[i] = card;
            }
        }
    }

    public partial class WizardCard
    {
        public override Inventory SpawnCopy(Pawn recipient)
        {
            if (InventoryType != null && Spawn(InventoryType, recipient, default, null, new Rotator(0, 0, 0)) is WizardCardInvItem copy)
            {
                copy.CardClass = GetType();
                copy.GiveTo(recipient);
            }
            return null;
        }

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PostPersistentDataRestored();
        }

        public override void PostPersistentDataRestored()
        {
            if (Hp3Game.WizardCardManagerOf(XLevel)?.HasWizardCardBeenFound(GetType()) == true) MakeGhost();
        }

        public partial class Pickup
        {
            public override bool ValidTouch(EnginePickup self, Actor other) => self.PickupValidTouch(other);
            public override void Touch(Actor self, Actor other) => ((EnginePickup)self).PickupTouch(other);
            public override bool ReadyToPickup(EnginePickup self, float maxWait) => true;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor actor, int pc)
            {
                if (pc == 0)
                    foreach (var touching in (Actor[])actor.Touching.Clone())
                        if (touching is Pawn pawn && !actor.bDeleteMe) actor.Touch(pawn);
                return Stop;
            }
        }

        public partial class ThrownPickup
        {
            public override void BeginState(Actor self) => self.SetPhysics(EPhysics.PHYS_Falling);
            public override bool ValidTouch(EnginePickup self, Actor other) => self.PickupValidTouch(other);
            public override void Touch(Actor self, Actor other) => ((EnginePickup)self).PickupTouch(other);
            public override bool ReadyToPickup(EnginePickup self, float maxWait) => true;
        }
    }
}
