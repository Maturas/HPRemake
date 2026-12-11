using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content8: Lupin's Patronus practice on HP3_Adv2ExpPatronum (GState070). The PatronumTarget ("the Dementor machine")
// rings its bell (an HPPawn tagged by BellTag) as high as the Patronus's stun factor reaches; a full hit (stun factor 1,
// the third charge level) sends EventForFullHit (EPRoundRobin: 7033 → 7034 → 7035ADV2PractExit).
namespace HP.Game.HP3.HGame
{
    public partial class PatronumTarget
    {
        /// <summary>PatronumTarget.OnHandleSpell (work/hp3/src/HGame/PatronumTarget.uc): a Patronus lifts the bell — the
        /// apex height = fStunFactor × MaxBellReachHeight, reached in √(2h / |g + fAddToGravity|) (the Timer); the bell
        /// gets the launch speed and PHYS_Falling. Other spells: not handled.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (!(spell is PatronumSpell pSpell)) return false;
            if (BellTag.IsNone) return false;
            bell = AllActors<Actor>(BellTag).FirstOrDefault();
            if (bell == null) return true;   // the original logs an error (CM) and reads None below
            heightFactor = pSpell.fStunFactor * MaxBellReachHeight;
            float g = (bell.PhysicsVolume?.Gravity.Z ?? -950f) + fAddToGravity;
            fTimeToReachApex = MathF.Sqrt(Math.Abs(-heightFactor * 2f / g));
            SetTimer(fTimeToReachApex, false);
            velocityToAdd = Vector.Zero;
            velocityToAdd.Z = fTimeToReachApex > 0f ? (heightFactor - 0.5f * g * fTimeToReachApex * fTimeToReachApex) / fTimeToReachApex : 0f;
            bell.Velocity = velocityToAdd;
            bell.SetPhysics(EPhysics.PHYS_Falling);
            // Pawn(bell).ConstantAcceleration = (0, 0, fAddToGravity): fAddToGravity is 0 on the level's target (no
            // effect); HP.Sim's physFalling does not read ConstantAcceleration (labelled).
            if (bell is Pawn bp) bp.ConstantAcceleration = new Vector(0f, 0f, fAddToGravity);
            return true;
        }

        /// <summary>PatronumTarget.Timer: at the apex — a full-height hit sends EventForFullHit, plays a random explosion
        /// and spawns FXForFullHit over the target (bDidFullHit); a lower one before any full hit: Lupin's reminder
        /// (FullHitReminder).</summary>
        public override void Global_Timer()
        {
            if (heightFactor >= MaxBellReachHeight)
            {
                TriggerEvent(EventForFullHit, this, this);
                if (SoundsToPlayFullHit.Count > 0) PlaySound(SoundsToPlayFullHit[Rand(SoundsToPlayFullHit.Count)]);
                bell?.FancySpawn(FXForFullHit, null, default, Location + vSpellOffset);
                bDidFullHit = true;
            }
            else if (!bDidFullHit) DeliverRandomDialog(FullHitReminder);
        }
    }
}
