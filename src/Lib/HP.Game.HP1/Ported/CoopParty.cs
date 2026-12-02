using HP.Sim;

// Co-op party rule C3 (owner 2026-11-12, work/BRIEF_COOP_FIXES.md; table in docs/specs/coop-rules.md §3): what each HP1
// class does when a player touches it, or when a touched Engine.Trigger's Event reaches it. HP.Sim's World.CoopTouchGate
// holds a player's touch on a volume with an effect other than None until every living player Harry is present.
// Not the original: HP1 has one player; with one player no touch is held.

namespace HP.Game.HP1.HPBase
{
    public partial class CutScene
    {
        /// <summary>A cut scene that this touch (bTouchStarts) or trigger (bTriggerStarts) would start.</summary>
        // Not the original (co-op, owner 2026-11-12): cut-scene starts wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) =>
            !bPlaying && bCanPlay && (touched ? bTouchStarts : bTriggerStarts) ? CoopPartyKind.CutScene : CoopPartyKind.None;
    }

    public partial class TriggerChangeLevel
    {
        /// <summary>A level change (touched or triggered).</summary>
        // Not the original (co-op, owner 2026-11-12): level exits wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => CoopPartyKind.LevelChange;
    }

    public partial class SpellLearnTrigger
    {
        /// <summary>A spell lesson (player-1-only section) when triggered.</summary>
        // Not the original (co-op, owner 2026-11-12): solo-section starts wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => touched ? CoopPartyKind.None : CoopPartyKind.SoloSection;
    }
}

namespace HP.Game.HP1.HarryPotter
{
    public partial class TriggerGotoStoryBook
    {
        /// <summary>The storybook interlude: a level change (touched or triggered).</summary>
        // Not the original (co-op, owner 2026-11-12): level exits wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => CoopPartyKind.LevelChange;
    }
}

namespace HP.Game.HP1.Hub5
{
    public partial class ChessBoard
    {
        /// <summary>The chess game (player-1-only section) when touched.</summary>
        // Not the original (co-op, owner 2026-11-12): solo-section starts wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => touched ? CoopPartyKind.SoloSection : CoopPartyKind.None;
    }
}

namespace HP.Game.HP1.Hub4
{
    public partial class PotionPuzzleControler
    {
        /// <summary>The potion puzzle's first round (player-1-only section) when triggered.</summary>
        // Not the original (co-op, owner 2026-11-12): solo-section starts wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) =>
            !touched && nComplexityLevel <= 1 ? CoopPartyKind.SoloSection : CoopPartyKind.None;
    }
}
