using HP.Sim;
using HP.Sim.Engine;

// H3.4 (hp3dev4): the heroes' wands in hand. Engine.Inventory.AttachToPawn spawns the third-person attachment
// (HGame.AttachmentWand: DT_Mesh HPCharacters.HarrysWand, RelativeLocation (1,8,1)) and attaches it to the pawn's weapon
// bone (HGame.HPCharacter.GetWeaponBoneFor = HandBone 'body_rhand'); HPCharacter.ShowWeapon hides/shows it.
namespace HP.Game.HP3.Engine
{
    public partial class Inventory
    {
        /// <summary>Engine.Inventory.AttachToPawn: spawn the ThirdPersonActor (AttachmentClass, owned by our Owner, InitFor)
        /// once, then attach it to the pawn's weapon bone (no bone: placed at the pawn and based on it).</summary>
        public virtual void AttachToPawn(Pawn P)
        {
            if (P == null) return;
            if (ThirdPersonActor == null || ThirdPersonActor.bDeleteMe)
            {
                ThirdPersonActor = AttachmentClass != null ? Spawn(AttachmentClass, Owner, default, P.Location) : null;
                (ThirdPersonActor as InventoryAttachment)?.InitFor(this);
            }
            if (ThirdPersonActor == null) return;
            Name BoneName = HP.Game.HP3.kwGame.Hp3Game.WeaponBoneFor(P, this);
            if (BoneName.IsNone)
            {
                ThirdPersonActor.SetLocation(P.Location);
                ThirdPersonActor.SetBase(P);
            }
            else P.AttachToBone(ThirdPersonActor, BoneName);
        }

        /// <summary>Engine.Inventory.DetachFromPawn: the attachment is destroyed.</summary>
        public virtual void DetachFromPawn(Pawn P)
        {
            if (ThirdPersonActor != null)
            {
                ThirdPersonActor.Destroy();
                ThirdPersonActor = null;
            }
        }
    }

    public partial class InventoryAttachment
    {
        /// <summary>Engine.InventoryAttachment.InitFor: Instigator = the inventory's.</summary>
        public virtual void InitFor(Inventory i) { Instigator = i?.Instigator; }
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.Engine;

    public partial class AttachmentWand
    {
        /// <summary>HGame.AttachmentWand.InitFor: Instigator = the wand's.</summary>
        public override void InitFor(Inventory i) { Instigator = i?.Instigator; }
    }

    public partial class AttachmentCogWand
    {
        public override void InitFor(Inventory i) { Instigator = i?.Instigator; }
    }

    public partial class WeaponWand
    {
        /// <summary>HGame.WeaponWand.AttachToPawn: the wand itself goes to the pawn's weapon bone (or is based on the pawn),
        /// then Inventory.AttachToPawn (the visible attachment).</summary>
        public override void AttachToPawn(Pawn P)
        {
            if (P == null) return;
            Name BoneName = HP.Game.HP3.kwGame.Hp3Game.WeaponBoneFor(P, this);
            if (BoneName.IsNone)
            {
                SetLocation(P.Location);
                SetBase(P);
            }
            else P.AttachToBone(this, BoneName);
            base.AttachToPawn(P);
        }
    }

    public partial class HPCharacter
    {
        /// <summary>HGame.HPCharacter.GetWeaponBoneFor: HandBone.</summary>
        public virtual Name GetWeaponBoneFor(Inventory i) => HandBone;
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>P.GetWeaponBoneFor(i): HPCharacter's HandBone, else Engine.Pawn's 'righthand'.</summary>
        public static Name WeaponBoneFor(Pawn P, HP.Game.HP3.Engine.Inventory i)
            => P is HP.Game.HP3.HGame.HPCharacter c ? c.GetWeaponBoneFor(i) : (Name)"righthand";
    }
}
