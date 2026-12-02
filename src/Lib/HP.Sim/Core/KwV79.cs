using System;

namespace HP.Sim
{
    /// <summary>
    /// Marks an HP.Sim member (field, method, nested type) or class that exists only in the KnowWonder v79 engine
    /// (HP2, docs/specs/hp2-engine-diff.md). HP1 (v76) code never sees it: HP.Scaffold's SimModel hides these members
    /// when it generates HP1 classes, so HP.Game.HP1/Generated stays as before, and the v79 engine rules run only in a
    /// world loaded from a v79 map (<see cref="World.IsKwV79"/>). H2.1.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Interface, Inherited = false)]
    public sealed class KwV79Attribute : Attribute { }

    public sealed partial class World
    {
        /// <summary>
        /// Package version of the loaded map (HP1 76, HP2 79). Set by the level loader; hand-built worlds default to 76.
        /// Selects the engine rule set: v79 (HP2) adds GState screening at load, oriented and oval cylinder primitives.
        /// Not saved in snapshots (a snapshot is restored into a world loaded from the same map).
        /// </summary>
        public int EngineVersion = 76;

        /// <summary>The KnowWonder v79 (HP2) engine rules apply (not to UE2 maps: HP3 v129 has its own, unported rules).</summary>
        public bool IsKwV79 => EngineVersion >= 79 && EngineVersion < UE2Version;

        /// <summary>First UE2 package version (HP3 maps are v129). H3.0: such a world runs on the HP1 rules, unported UE2
        /// engine layer listed in docs/specs/hp3-engine-diff.md.</summary>
        public const int UE2Version = 100;

        /// <summary>The world was loaded from a UE2 (HP3) map.</summary>
        public bool IsUE2 => EngineVersion >= UE2Version;

        /// <summary>
        /// Raw key state for Engine.Actor.GetCurrentKeyState (native 330: the first viewport's key-down table). Null =
        /// no keyboard (all keys up). Must be fed from the deterministic input stream when set. H2.1: not wired yet.
        /// </summary>
        public Func<int, bool> KeyStateOf;

        /// <summary>
        /// The command line's GAMESTATE= value (ULevel::ScreenActorsByGameState parses appCmdLine for it), null = absent.
        /// Lets tests and the coverage smoke start an HP2 map in a given GState, as the original's command line does.
        /// </summary>
        public string CommandLineGameState;

        /// <summary>
        /// ULevel::ScreenActorsByGameState (HP2 Engine.dll!0xb86d0), called by UGameEngine::LoadMap (!0xa5430) right
        /// after the actor list is sorted, before BeginPlay, for every map except Entry. The current GState is the
        /// CurrentGameState (upper-cased) of the first Pawn in the list with bIsPlayer; none, "NONE", or a state not
        /// in that player's GameStateMasterList → nothing happens. A GAMESTATE= command-line value replaces it (and the
        /// player's CurrentGameState) when InStr(MasterList, value) != 0 — the original's test, so also for a value
        /// that is not in the list at all; kept). Then for every actor:
        /// <list type="bullet">
        /// <item>ExcludeGameStates (upper-cased) contains the state → bInCurrentGameState = false;</item>
        /// <item>else its editor Group names (upper-cased, comma list) are scanned for "GSTATE" tokens of
        /// GameStateTokenLen characters: a token equal to the state whose ExcludeGameStates does not contain it (case
        /// sensitive) → true; tokens present but none matching → false; no GSTATE token → unchanged;</item>
        /// <item>OnResolveGameState is sent to every actor (Engine.Triggers hides and disables a screened trigger).</item>
        /// </list>
        /// The original's log lines (bad token, no player) are not emitted. **uncertain**: the token separator
        /// (Engine.dll data 0x104dc71c) is taken to be ',' (UnrealEd's group list separator).
        /// </summary>
        public void ScreenActorsByGameState()
        {
            Engine.PlayerPawn player = null;
            foreach (var a in Actors)
                if (a is Engine.Pawn p && p.bIsPlayer) { player = p as Engine.PlayerPawn; break; }
            if (player == null) return;
            string cur = (player.CurrentGameState ?? "").ToUpperInvariant();
            if (cur == "NONE") return;
            string master = player.GameStateMasterList ?? "";
            if (!string.IsNullOrEmpty(CommandLineGameState) && master.IndexOf(CommandLineGameState, StringComparison.Ordinal) != 0)
            {
                cur = CommandLineGameState.ToUpperInvariant();
                player.CurrentGameState = cur;
            }
            if (master.IndexOf(cur, StringComparison.Ordinal) < 0) return;
            int tokenLen = player.GameStateTokenLen;
            foreach (var a in Actors.ToArray())
            {
                if (a == null) continue;
                ResolveGameState(a, cur, master, tokenLen);
                a.OnResolveGameState();
            }
        }

        static void ResolveGameState(Engine.Actor a, string cur, string master, int tokenLen)
        {
            string excl = a.ExcludeGameStates ?? "";
            if (excl.Length > 0 && excl.ToUpperInvariant().IndexOf(cur, StringComparison.Ordinal) >= 0) { a.bInCurrentGameState = false; return; }
            string group = a.Group.Text.ToUpperInvariant();
            bool found = false;
            while (true)
            {
                int i = group.IndexOf("GSTATE", StringComparison.Ordinal);
                if (i < 0) { if (found) a.bInCurrentGameState = false; return; }
                found = true;
                group = group.Substring(i);
                int j = group.IndexOf(',');
                string token = group.Substring(0, j < 0 ? group.Length : j);
                if (token.Length == tokenLen && master.IndexOf(token, StringComparison.Ordinal) >= 0
                    && string.Equals(token, cur, StringComparison.OrdinalIgnoreCase)
                    && excl.IndexOf(cur, StringComparison.Ordinal) < 0)
                {
                    a.bInCurrentGameState = true;
                    return;
                }
                group = group.Substring(token.Length);
            }
        }
    }
}
