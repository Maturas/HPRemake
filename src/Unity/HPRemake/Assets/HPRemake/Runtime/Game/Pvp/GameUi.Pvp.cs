using System;
using HP.Game.HP2.hgame;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    public sealed partial class GameUi
    {
        /// <summary>The PvP duel page (H2.11, experimental, not the original).</summary>
        public const string PvpPage = "PvP duel — experimental (not part of the original game)";

        /// <summary>PvpFlow: start the arena as a local split-screen duel.</summary>
        public Action<string> PvpLocal;

        /// <summary>The arena chosen on the local PvP page (kept between visits).</summary>
        public string PvpArena { get; set; } = PvpDuel.Arenas[0];

        /// <summary>Where the PvP page's Back goes (null: HP2's Local co-op start screen); kept so the page shown after a
        /// duel returns there too.</summary>
        public Action PvpBack { get; set; }

        /// <summary>The online lobby's PvP mode (HP2 lobbies; NetLobby.SetPvp).</summary>
        public const string PvpModeName = "PvP duel (experimental)";

        /// <summary>The rules line of the PvP pages (local picker and the lobby in PvP mode).</summary>
        public const string PvpRules = "Harry against Ron in one of the original duel arenas, with HP2's duel rules: keys 1/2/3 pick Rictusempra, " +
            "Mimblewimble or the Expelliarmus shield (gamepad: d-pad left/up/right), hold and release the cast button to charge " +
            "and cast, a raised shield sends a spell back. The first out of health loses. Not in the original game.";

        /// <summary>
        /// Experimental PvP duel (H2.11, not the original): the **local** arena picker, opened from HP2's Local co-op start
        /// screen (owner feedback 2026-11-19 (1): PvP is no longer offered from single player; online PvP is a mode of the
        /// online lobby, <see cref="ShowLobby"/>). Choose one of the original duel arenas, then the split-screen duel (Harry on
        /// the keyboard/mouse or the first pad, Ron on the next pad). After a round the duel returns here (owner feedback (3)).
        /// </summary>
        public void ShowPvp(Action back = null)
        {
            if (back != null) PvpBack = back;
            var pvpBack = PvpBack;
            OpenPage(PvpPage, () => { CloseMenu(); if (pvpBack != null) pvpBack(); else ShowStart("hp2pc", Mathf.Max(2, LocalCoopPlayers)); });
            Text(PvpRules, new Color(0.8f, 0.82f, 0.9f), 14).name = "pvp-intro";
            Text("Arena", GoldHi, 16);
            ArenaButtons("pvp-arena-", PvpArena, arena => { PvpArena = arena; ShowPvp(); FocusArena("pvp-arena-", arena); });
            Text("Play", GoldHi, 16);
            MenuButton("Start the split-screen duel (2 players)", () => PvpLocal?.Invoke(PvpArena)).name = "pvp-local";
            MenuButton("Back", Back).name = "pvp-back";
            FocusFirst();
        }

        /// <summary>One button per arena (<paramref name="prefix"/> + map as its name), the selected one marked.</summary>
        void ArenaButtons(string prefix, string selected, Action<string> pick)
        {
            foreach (var a in PvpDuel.Arenas)
            {
                string arena = a;
                bool sel = string.Equals(arena, selected, StringComparison.OrdinalIgnoreCase);
                var b = MenuButton((sel ? "> " : "   ") + PvpDuel.ArenaTitle(arena) + " (" + arena + ")", () => pick(arena));
                b.name = prefix + arena;
                b.style.height = 26;
                b.style.fontSize = 14;
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                if (sel) b.style.color = GoldHi;
            }
        }

        void FocusArena(string prefix, string arena)
        {
            var b = _page.Q<Button>(prefix + arena);
            if (b == null) return;
            b.schedule.Execute(() => b.Focus());
            b.Focus();
        }
    }
}
