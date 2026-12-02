using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.8 (Adv3DungeonQuest): Alohomora (padlocks, chests), secret areas, the Bicorn (the dungeon's end trigger).
// Sources: work/hp2/src/hgame/{HAlohomora,spellAlohomora,chestbronze,SecretAreaMarker,Bicorn}.uc. Debug
// ClientMessage/cm lines are dropped (no gameplay effect).

namespace HP.Game.HP2.hgame
{
    // HAlohomora, spellAlohomora, harry.GetHealth, chestbronze and bronzecauldron: ported once, in Alohomora.cs
    // (merged 2026-11-14; hp2dev5 and hp2interact ported them independently, the bodies were equivalent).

    /// <summary>Hand port of hgame.SecretAreaMarker: found when Harry touches it (bUseCollision) or when triggered
    /// (the secret music once).</summary>
    public partial class SecretAreaMarker
    {
        public virtual void OnFound()
        {
            if (!bFound && !FoundSound.IsNone) PlaySound(FoundSound);
            bFound = true;
        }

        /// <summary>hgame.SecretAreaMarker.PreBeginPlay (no Super call in the original).</summary>
        public override void Global_PreBeginPlay()
        {
            if (!bUseCollision) SetCollision(false, false, false);
        }

        public override void Global_Touch(Actor Other)
        {
            if (bUseCollision && Other.IsA("PlayerPawn")) OnFound();
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => OnFound();
    }

    /// <summary>Hand port of hgame.Boomslang (the Polyjuice ingredient that ends Adv4Greenhouse): leaving PickupProp
    /// sends its event (DoneCS).</summary>
    public partial class Boomslang
    {
        public new partial class PickupProp
        {
            public override void EndState(Actor a)
            {
                a.TriggerEvent(a.Event, null, null);
                base.EndState(a);
            }
        }
    }

    /// <summary>Hand port of hgame.Bicorn (the Polyjuice ingredient that ends Adv3): leaving PickupProp sends its event.</summary>
    public partial class Bicorn
    {
        public new partial class PickupProp
        {
            public override void EndState(Actor a)
            {
                a.TriggerEvent(a.Event, null, null);
                base.EndState(a);
            }
        }
    }
}
