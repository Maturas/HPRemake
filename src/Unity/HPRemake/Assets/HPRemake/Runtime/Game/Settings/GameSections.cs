using System;
using System.Collections.Generic;
using HPRemake.Psx;
using UnityEngine;

namespace HPRemake.Game
{
    // U2 (owner 2026-11-19, docs/milestones/U2.md): the settings are a global "Remake" section (GameSettings' own fields:
    // display, graphics, audio, subtitles, players) plus one section per game for the options only that game has.
    // Not the original: the games' own option pages are replaced by these (FB1119 L68).

    /// <summary>
    /// One game's key/button bindings: Input System override JSON (the game's action map: <see cref="GameplayControls"/>
    /// for the PC games, <see cref="PsxControls"/> for the PS1 games). Player 1's set is used by every local co-op
    /// player unless player 2 / 3 has its own (<see cref="Player2Own"/>, <see cref="Player3Own"/>). "" = the defaults.
    /// </summary>
    [Serializable]
    public sealed class ControlSet
    {
        public const int MaxPlayers = 3;
        public string Player1 = "";
        public bool Player2Own, Player3Own;
        public string Player2 = "", Player3 = "";

        /// <summary>Does local player <paramref name="player"/> (0-based) have its own bindings (player 1 always has).</summary>
        public bool Own(int player) => player switch { 1 => Player2Own, 2 => Player3Own, _ => true };

        /// <summary>The overrides local player <paramref name="player"/> (0-based) plays with.</summary>
        public string For(int player) => player switch
        {
            1 when Player2Own => Player2,
            2 when Player3Own => Player3,
            _ => Player1,
        };

        /// <summary>Stores <paramref name="player"/>'s overrides (players 2/3 get their own set from then on).</summary>
        public void Set(int player, string json)
        {
            json ??= "";
            switch (player)
            {
                case 1: Player2Own = true; Player2 = json; break;
                case 2: Player3Own = true; Player3 = json; break;
                default: Player1 = json; break;
            }
        }

        /// <summary>Player 2/3 own bindings on (a copy of player 1's to start from) or off (player 1's again).</summary>
        public void SetOwn(int player, bool own)
        {
            if (player == 1) { if (own && !Player2Own) Player2 = Player1; Player2Own = own; }
            else if (player == 2) { if (own && !Player3Own) Player3 = Player1; Player3Own = own; }
        }

        /// <summary>Back to the game's default bindings for this player.</summary>
        public void Reset(int player)
        {
            if (player <= 0) Player1 = "";
            else Set(player, "");
        }

        public ControlSet Clone() => JsonUtility.FromJson<ControlSet>(JsonUtility.ToJson(this));

        public void Sanitize()
        {
            Player1 ??= "";
            Player2 ??= "";
            Player3 ??= "";
        }
    }

    /// <summary>A PC game's own options (HP1, HP2, HP3).</summary>
    [Serializable]
    public class PcGameSettings
    {
        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md): WSAD strafing, mouse/stick
        /// look, casting while moving, an over-the-shoulder aim camera with a crosshair. Default off (the original tank
        /// controls). Per game since U2 (was shared). A per-player control preference: online, each machine's value
        /// applies to its own players.
        /// </summary>
        public bool ModernControls;
        // U16 (owner feedback FB1119 round 3): ModernShoulderCamera ("Movement camera") is removed — the movement camera is
        // always the original one. A stored value in older files is ignored on load and dropped on the next save.
        /// <summary>Not the original (modern controls): the over-the-shoulder distance behind the shoulder (UU); the aim camera uses 0.65 × this (min 50).</summary>
        public float ShoulderDistance = 120f;
        /// <summary>The game's bindings (U2).</summary>
        public ControlSet Controls = new ControlSet();

        public virtual void Sanitize()
        {
            ShoulderDistance = Mathf.Clamp(ShoulderDistance, 60f, 240f);
            Controls ??= new ControlSet();
            Controls.Sanitize();
        }
    }

    /// <summary>Philosopher's Stone (PC): the PC options plus its two experimental HP2 options.</summary>
    [Serializable]
    public sealed class Hp1PcSettings : PcGameSettings
    {
        // Not the original (experimental, owner 2026-11-13; docs/specs/hp2-models-in-hp1.md).
        /// <summary>
        /// **Not the original (experimental, default off):** in HP1, Harry (player 1) is drawn with HP2's Harry model and
        /// animations, with a mouth that moves with his voice (derived from the audio). Needs the HP2 install. Presentation
        /// only: the simulation is unchanged.
        /// </summary>
        public bool Hp2CharacterModels;
        // Not the original (experimental, owner 2026-11-19; docs/specs/hp2-models-in-hp1.md §11).
        /// <summary>
        /// **Not the original (experimental, default off):** in HP1, when Harry casts a spell that HP2 also has (Flipendo,
        /// Alohomora, Lumos), HP2's calmer incantation line plays instead of HP1's shouted take (HPRemake.Game.Hp2SpellVoices);
        /// HP1-only spells keep HP1's lines. Needs the HP2 install. Presentation only: the simulation is unchanged.
        /// </summary>
        public bool Hp2SpellVoices;
    }

    /// <summary>Chamber of Secrets (PC): the PC options plus its own.</summary>
    [Serializable]
    public sealed class Hp2PcSettings : PcGameSettings
    {
        // Not the original (owner feedback FB1119 L74, 2026-11-19).
        /// <summary>
        /// **Not the original (default off):** in the Basilisk fight (Adv12Chamber) the final stage's track
        /// (Basil_fight_phase2, started by 17170VoldRevealedV2) plays in the first stage too, in place of
        /// Basil_fight_phase1 (started by 17150BasiliskIntroV2). Presentation only (<see cref="Hp2StreamMusic.SongFor"/>):
        /// the simulation and its events are unchanged; online, each machine plays by its own value.
        /// </summary>
        public bool BasiliskFinalMusic;
    }

    /// <summary>A PS1 game's own options (HP1 PS1, HP2 PS1).</summary>
    [Serializable]
    public sealed class Ps1GameSettings
    {
        /// <summary>
        /// Faithful (the PS1's low-resolution target, VRAM texels, dither) or Modern (native resolution, atlas); per game,
        /// kept between runs (U2; the pause page's row and F2 change it).
        /// </summary>
        public PsxRenderMode RenderMode = PsxRenderMode.Faithful;
        /// <summary>The game's pad bindings (<see cref="PsxControls"/>, U2).</summary>
        public ControlSet Controls = new ControlSet();

        public void Sanitize()
        {
            if (!Enum.IsDefined(typeof(PsxRenderMode), RenderMode)) RenderMode = PsxRenderMode.Faithful;
            Controls ??= new ControlSet();
            Controls.Sanitize();
        }
    }

    public static class GameSettingsControls
    {
        /// <summary>
        /// "Apply these controls to all games" (U2): copies game <paramref name="fromId"/>'s bindings (every player) to the
        /// other games with the same controls layout — the PC games share one action map, the PS1 games the PS1 pad. Returns
        /// the games changed.
        /// </summary>
        public static List<string> ApplyControlsToAll(this GameSettings s, string fromId)
        {
            var changed = new List<string>();
            var src = s.ControlsOf(fromId);
            if (src == null) return changed;
            bool ps1 = GameSettings.IsPs1Game(fromId);
            foreach (var id in GameSettings.GameIds)
            {
                if (id == fromId || GameSettings.IsPs1Game(id) != ps1) continue;
                var copy = src.Clone();
                if (ps1) s.Ps1(id).Controls = copy; else s.Pc(id).Controls = copy;
                changed.Add(id);
            }
            return changed;
        }
    }
}
