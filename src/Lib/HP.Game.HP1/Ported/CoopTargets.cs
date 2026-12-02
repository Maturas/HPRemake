using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1
{
    /// <summary>
    /// Co-op rule for creatures (M4.2 §0, lead reading of AD1: "creatures are fought by all Harrys"): every
    /// <c>playerHarry</c> look-up in a creature becomes "the Harry this creature is dealing with" — the one it touched or
    /// bumped, else the nearest one it can see, else player 1's. With one player every helper returns the original's
    /// playerHarry (the first player baseHarry), so single-player behaviour and RNG draws are unchanged.
    /// Not the original (co-op): HP1 has one player.
    /// </summary>
    public static class CoopTargets
    {
        /// <summary>
        /// The player Harrys a creature may deal with: player 1's (the first bIsPlayer baseHarry, the original's
        /// playerHarry) and every other possessed Harry that is not hidden by a cut scene or spectating a solo section.
        /// </summary>
        public static IEnumerable<baseHarry> PlayerHarrys(Actor self)
        {
            var first = StoryEngine.FirstPlayerHarry(self);
            if (first != null) yield return first;
            foreach (var h in self.AllActors<baseHarry>())
            {
                if (h == first || h == self || !h.bIsPlayer || h.PlayerIndex < 0) continue;
                if (h.bCoopCutHidden || h.bSoloSpectator || h.bDeleteMe) continue;
                yield return h;
            }
        }

        /// <summary>True when <paramref name="other"/> is one of the player Harrys (the original: other == playerHarry).</summary>
        public static bool IsPlayerHarry(Actor self, Actor other)
        {
            if (other == null) return false;
            if (other == StoryEngine.FirstPlayerHarry(self)) return true;
            return other is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0 && !h.bCoopCutHidden && !h.bSoloSpectator;
        }

        /// <summary>
        /// Co-op spell targeting (owner feedback 2026-11-13 #4: "co-op Harrys must not be targetable by spells"):
        /// true when <paramref name="other"/> is the Harry of another player than <paramref name="caster"/>, a player's
        /// Harry. The aiming reticle (HPBase.Target.setTarget), ExtendTarget, Harry.AdjustAim skip such a Harry and a
        /// player's spell flies through it (baseSpell.Touch). With one player there is no other player Harry, so the
        /// original's targeting is unchanged. Not the original (co-op).
        /// </summary>
        public static bool IsCoopPartner(Actor caster, Actor other) =>
            other != null && other != caster && other is baseHarry h && h.PlayerIndex >= 0
            && caster is PlayerPawn c && c.PlayerIndex >= 0;

        /// <summary>
        /// The Harry nearest to <paramref name="self"/> (3D distance; with <paramref name="mustSee"/> only those with a
        /// clear line from the creature's location); falls back to player 1's Harry (the original's playerHarry).
        /// </summary>
        public static baseHarry Nearest(Actor self, bool mustSee = false)
        {
            baseHarry first = null, best = null;
            float bestD = float.MaxValue;
            int n = 0;
            foreach (var h in PlayerHarrys(self))
            {
                n++;
                if (first == null) first = h;
                float d = (h.Location - self.Location).Size();
                if (d >= bestD) continue;
                if (mustSee && !self.FastTrace(h.Location, self.Location)) continue;
                best = h; bestD = d;
            }
            // One player: always the original's playerHarry (no extra traces matter, FastTrace has no side effects).
            if (n <= 1) return first;
            return best ?? first;
        }
    }
}
