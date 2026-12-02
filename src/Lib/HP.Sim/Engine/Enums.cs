// Engine package enums and structs (HP1 work/hp1/src/Engine/Actor.uc, Pawn.uc). Values are the UnrealScript order.
namespace HP.Sim.Engine
{
    public enum EPhysics : byte
    {
        PHYS_None, PHYS_Walking, PHYS_Falling, PHYS_Swimming, PHYS_Flying, PHYS_Rotating, PHYS_Projectile,
        PHYS_Rolling, PHYS_Interpolating, PHYS_MovingBrush, PHYS_Spider, PHYS_Trailer,
    }

    public enum ENetRole : byte { ROLE_None, ROLE_DumbProxy, ROLE_SimulatedProxy, ROLE_AutonomousProxy, ROLE_Authority }

    public enum EDrawType : byte
    {
        DT_None, DT_Sprite, DT_Mesh, DT_Brush, DT_RopeSprite, DT_VerticalSprite, DT_Terraform, DT_SpriteAnimOnce, DT_Particles,
    }

    public enum ERenderStyle : byte { STY_None, STY_Normal, STY_Masked, STY_Translucent, STY_Modulated }

    public enum ECollideType : byte { CT_AlignedCylinder, CT_OrientedCylinder, CT_Box, CT_Shape, CT_AlignedOvalCylinder, CT_OrientedOvalCylinder } // the last two: KW v79 (HP2)

    public enum EDodgeDir : byte { DODGE_None, DODGE_Left, DODGE_Right, DODGE_Forward, DODGE_Back, DODGE_Active, DODGE_Done }

    public enum ESpellType : byte
    {
        SPELL_None, SPELL_Alohomora, SPELL_Incendio, SPELL_LocomotorWibbly, SPELL_Lumos, SPELL_Nox, SPELL_PetrificusTotalus,
        SPELL_WingardiumLeviosa, SPELL_Verdimillious, SPELL_Vermillious, SPELL_Flintifores, SPELL_Reparo, SPELL_MucorAdNauseum,
        SPELL_Flipendo, SPELL_Ectomatic, SPELL_Avifores, SPELL_FireCracker, SPELL_Transfiguration, SPELL_WingSustain,
        // HP2 (KW v79 Engine.Actor.ESpellType) appends these; HP1 never uses them.
        SPELL_Diffindo, SPELL_Skurge, SPELL_Spongify, SPELL_Rictusempra, SPELL_Ecto, SPELL_Fire, SPELL_DuelRictusempra,
        SPELL_DuelMimblewimble, SPELL_DuelExpelliarmus,
    }

    public enum EAnimType : byte { AT_Replace, AT_Combine }

    /// <summary>ELevelTick (UE1 ULevel::Tick TickType).</summary>
    public enum ELevelTick : byte { LEVELTICK_TimeOnly, LEVELTICK_ViewportsOnly, LEVELTICK_All }

    /// <summary>Actor.PointRegion: zone, BSP leaf, zone number.</summary>
    public struct PointRegion
    {
        public ZoneInfo Zone;
        public int iLeaf;
        public byte ZoneNumber;
    }
}
