namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.Pawn's encroachment events (ULevel::CheckEncroachment asks them when a pawn is placed by FarMoveActor /
    /// SetLocation onto another blocking actor). Found with Lev4_Sneak2's arrival cut scene: SneakNorris0's CutMoveTo
    /// times out next to SneakFilch0 and its SetLocation onto the CutDest (inside Filch's cylinder) is refused in the
    /// original, so she stays 1.9 uu short of him (s2_arrival@1487).
    /// </summary>
    public partial class Pawn
    {
        /// <summary>
        /// Engine.Pawn.EncroachingOn: a brush (or an actor with a brush model) always refuses the placement; a non-player
        /// pawn (or a warping one) refuses being placed onto another pawn; a player pawn may be.
        /// </summary>
        public override bool Global_EncroachingOn(Actor Other)
        {
            if (Other.BrushModel != null || Other is Brush) return true;
            if ((!bIsPlayer || bWarping) && Other is Pawn) return true;
            return false;
        }

        /// <summary>Engine.Pawn.EncroachedBy: a pawn placed onto this one gibs it (gibbedBy).</summary>
        public override void Global_EncroachedBy(Actor Other)
        {
            // Not the original (co-op): a co-op player's pawn (players 2/3, placed by the co-op rules — join, cut-scene
            // release beside player 1, solo-section ends) never gibs what it lands on. With one player nothing changes.
            if (Other is PlayerPawn pp && pp.PlayerIndex > 0) return;
            if (Other is Pawn) gibbedBy(Other);
        }

        /// <summary>Engine.Pawn.gibbedBy: (authority only) Health −1000 and Died(the pawn or its Instigator, 'Gibbed').</summary>
        public virtual void gibbedBy(Actor Other)
        {
            if (Role < ENetRole.ROLE_Authority) return;
            var instigatedBy = Other as Pawn;
            if (instigatedBy == null) instigatedBy = Other.Instigator;
            Health = -1000;
            Died(instigatedBy, "Gibbed", Location);
        }
    }

    public partial class Projectile
    {
        /// <summary>Engine.Projectile.EncroachingOn: only a brush (or an actor with a brush model) refuses the placement.</summary>
        public override bool Global_EncroachingOn(Actor Other) => Other.BrushModel != null || Other is Brush;
    }
}
