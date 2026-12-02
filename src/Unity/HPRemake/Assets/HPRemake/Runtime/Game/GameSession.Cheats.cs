// Not the original (cheats, owner 2026-11-13)
using System;
using System.Collections.Generic;
using HP.Game.HP1;
using HP.Game.HP1.HPBase;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// **Not the original (cheats, owner 2026-11-13):** the cheats page's actions (GameUi.ShowCheats) on the machine that
    /// runs the simulation (offline, online host): heal, beans, house points and a wizard card for every player Harry
    /// (HP.Game.HP1.Hp1Cheats), the next story level (Hp1LevelFlow play order, broom levels skipped as by the game's own
    /// level changes) and a restart of the level from its level-start state. Each returns a line for the page, or null
    /// when the session cannot cheat (online client, no HP1 simulation).
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>The state of the current level's first tick (the level-start save), kept for Restart level.</summary>
        SaveGame _cheatLevelStart;

        public bool CanCheat => Role != NetRole.Client && (HPSim != null || Hp2Sim != null) && Sim != null;

        /// <summary>Called with the level-start save (or its capture when automatic saves are off).</summary>
        void NoteLevelStart(SaveGame s) => _cheatLevelStart = s;

        List<baseHarry> CheatHarrys()
        {
            var l = new List<baseHarry>();
            if (!CanCheat) return l;
            if (HPSim == null) return l;
            for (int s = 0; s < Sim.MaxPlayers; s++) if (HPSim.Host.PawnOf(s) is baseHarry h) l.Add(h);
            return l;
        }

        // Not the original (cheats on HP2, owner feedback L21 2026-11-14): the same page acts on every player's hgame.harry.
        List<HP.Game.HP2.hgame.harry> CheatHarrys2()
        {
            var l = new List<HP.Game.HP2.hgame.harry>();
            if (!CanCheat || Hp2Sim == null) return l;
            for (int s = 0; s < Sim.MaxPlayers; s++) if (Hp2Sim.Host.PawnOf(s) is HP.Game.HP2.hgame.harry h) l.Add(h);
            return l;
        }

        string ForHarrys2(Action<HP.Game.HP2.hgame.harry> a, string done)
        {
            var hs = CheatHarrys2();
            if (hs.Count == 0) return CanCheat ? "No player in the level." : null;
            foreach (var h in hs) a(h);
            Debug.Log($"[Cheat] {done} ({hs.Count} player(s), {Options.Map} tick {Sim.Tick})");
            return done;
        }

        /// <summary>HP2: every spell of the game into each Harry's spell book (hgame.harry.AddToSpellBook).</summary>
        public string CheatAllSpells() => Hp2Sim == null ? null : ForHarrys2(h =>
        {
            foreach (var t in new[] { typeof(HP.Game.HP2.hgame.spellFlipendo), typeof(HP.Game.HP2.hgame.spellLumos), typeof(HP.Game.HP2.hgame.spellAlohomora),
                                      typeof(HP.Game.HP2.hgame.spellRictusempra), typeof(HP.Game.HP2.hgame.spellSkurge), typeof(HP.Game.HP2.hgame.spellDiffindo),
                                      typeof(HP.Game.HP2.hgame.spellSpongify) })
                h.AddToSpellBook(t);
        }, "Every spell learnt");

        string ForHarrys(Action<baseHarry> a, string done)
        {
            var hs = CheatHarrys();
            if (hs.Count == 0) return CanCheat ? "No player in the level." : null;
            foreach (var h in hs) a(h);
            Debug.Log($"[Cheat] {done} ({hs.Count} player(s), {Options.Map} tick {Sim.Tick})");
            return done;
        }

        public string CheatHeal() => Hp2Sim != null
            ? ForHarrys2(h => { var it = h.GetHealthStatusItem(); if (it != null) it.SetCount(it.nMaxCount > 0 ? it.nMaxCount : it.nCount); }, "Health restored")
            : ForHarrys(Hp1Cheats.Heal, "Health restored");
        public string CheatBeans(int n) => Hp2Sim != null ? ForHarrys2(h => h.AddJellyBeansPoints(n), $"{n} beans added") : ForHarrys(h => Hp1Cheats.AddBeans(h, n), $"{n} beans added");
        public string CheatHousePoints(int n) => Hp2Sim != null ? ForHarrys2(h => h.AddGryffindorPoints(n), $"{n} house points added") : ForHarrys(h => Hp1Cheats.AddHousePoints(h, n), $"{n} house points added");

        public string CheatWizardCard()
        {
            if (Hp2Sim != null) return "Not available in HP2 yet.";
            var hs = CheatHarrys();
            if (hs.Count == 0) return CanCheat ? "No player in the level." : null;
            string c = Hp1Cheats.SpawnUncollectedCard(hs[0], hs);
            Debug.Log($"[Cheat] wizard card: {c ?? "none"} ({Options.Map} tick {Sim.Tick})");
            return c != null ? $"Wizard card spawned ({c.Substring(2)}) in front of player 1" : "Every wizard card is collected (or none could be placed here).";
        }

        /// <summary>The next story map after the current one (null after the last one).</summary>
        public string NextLevelMap()
        {
            if (Hp2Sim != null) return null;   // HP2: no story play order yet (level select / main menu)
            var game = HPSim?.Game;
            var flow = game != null ? Hp1LevelFlow.For(game) : null;
            return flow?.NextStoryMap(Options.Map);
        }

        public string CheatNextLevel()
        {
            if (!CanCheat) return null;
            string next = NextLevelMap();
            if (next == null) return "This is the last level.";
            Debug.Log($"[Cheat] next level: {Options.Map} → {next}");
            Travel(next);
            return $"Travelled to {Options.Map}";
        }

        public string CheatRestartLevel()
        {
            if (!CanCheat) return null;
            if (Hp2Sim != null)
            {
                // HP2: the map again with the level select's story values (no level-start snapshot for HP2 yet).
                Options.Hp2StoryValues = true;
                Debug.Log($"[Cheat] restart {Options.Map} (HP2, story values)");
                Travel(Options.Map);
                return $"Restarted {Options.Map}";
            }
            var s = _cheatLevelStart;
            if (s == null || !string.Equals(s.Map, Options.Map, StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log($"[Cheat] restart {Options.Map}: no level-start state, entering the map again");
                Travel(Options.Map);
                return $"Restarted {Options.Map}";
            }
            RestoreSnapshot(s.Snapshot);
            _pendingTravel = null;
            LoadingTravel = null;
            LevelInfoTravel = null;
            _travelInterludeAsked = false;
            Debug.Log($"[Cheat] restart {Options.Map} from its level-start state (tick {s.Tick})");
            return $"Restarted {Options.Map}";
        }
    }
}
