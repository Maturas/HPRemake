using HPRemake.Simulation;

namespace HPRemake.Game
{
    /// <summary>Co-op gather triggers (owner decision 2026-11-19, docs/specs/coop-rules.md §8; not the original).</summary>
    public sealed partial class GameSession
    {
        /// <summary>
        /// The slot <paramref name="slot"/>'s player would teleport to with the co-op teleport button (−1: none offered).
        /// Host/local: the simulation's own rule (World.CoopTeleportTarget). Online guest: the same rule read from the host's
        /// presentation frame — not spectating, not waiting himself, the lowest other slot that waits at a party trigger.
        /// </summary>
        public int CoopTeleportTargetSlot(int slot)
        {
            if (slot < 0) return -1;
            if (Role == NetRole.Client)
            {
                if (IsSpectating(slot) || WaitingForParty(slot)) return -1;
                if (Presentation is IPresentationSource ps && ps.InCutScene(0)) return -1;
                for (int s = 0; s < PresentationFrame.MaxSlots; s++)
                    if (s != slot && WaitingForParty(s)) return s;
                return -1;
            }
            var host = HPSim?.Host ?? Hp2Sim?.Host ?? Hp3Sim?.Host;
            var pawn = host?.PlayerPawnOf(slot);
            return pawn != null ? host.World.CoopTeleportTargetSlot(pawn) : -1;
        }
    }
}
