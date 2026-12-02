using System;
using System.Collections.Generic;

namespace HPRemake.Game
{
    // Not the original (experimental option "HP2 spell voice lines" in HP1, owner 2026-11-19;
    // docs/specs/hp2-models-in-hp1.md §11).
    /// <summary>
    /// **Not the original (option "HP2 spell voice lines", HP1, default off):** when Harry says a spell that both games
    /// have, HP2's calmer incantation line is played instead of HP1's shouted take. Presentation only: the simulation still
    /// picks (and Rand()s) HP1's take exactly as before; <see cref="SimAudio"/> swaps the sound when the event reaches it.
    /// <para>
    /// HP1 (English): baseWand.CastSpell → LastCastedSpell.PlayIncantateSound(bInSneak) — each spell class plays one of its
    /// HPSounds.Har_inc takes on the spell actor (Rand over the spoken takes; one or more whispered "_q" takes when
    /// sneaking). HP2: hgame.harry.PlayIncantationEmoteSound plays "AllDialog.PC_Hry_SpellCast_0" + n + ('a' + Rand(3)) on
    /// Harry, SLOT_Talk, volume 0.75, bNoOverride (n: 1 Alohomora, 2 Flipendo, 3 Lumos, 4 Skurge, 5 Diffindo,
    /// 6 Rictusempra, 7 Spongify, 8 Mimblewimble, 9 Expelliarmus — Expelliarmus is picked then cleared, silent).
    /// </para>
    /// <para>
    /// Shared spells (HP1 class: spoken takes → HP2 lines), checked against both games' data:
    /// Flipendo (spellFlip: Spells1_a_2edit, Spells1_b, Spells1_d, spells1_e, spells1_f → PC_Hry_SpellCast_02a/b/c),
    /// Alohomora (spellAloho: Spells3, Spells3_a, Spells3_e → 01a/b/c), Lumos (spelllumas: lumos6, lumos7, lumos8,
    /// Spells12 → 03a/b/c). HP1 only (keep HP1's takes): Incendio (spellIncendio: Spells5, Spells5_a, Spells5_b) and
    /// Wingardium Leviosa (SPELLLEV: Spells2, Spells2_a/b/c/f/g) — HP2 keeps SPELL_Incendio and SPELL_WingardiumLeviosa in
    /// Engine.Actor.ESpellType but has no spell class, no Harry line and no recording for either. Whispered takes
    /// (QSpells4_q, QSpells10*_q, QSpells13_q, QSpells9*_q, QSpells7*_q) stay HP1's: HP2 has no whispered incantations.
    /// </para>
    /// </summary>
    public static class Hp2SpellVoices
    {
        /// <summary>Sound paths with this prefix are read from the HP2 install (SimAudio.Clip), not from the running game.</summary>
        public const string Prefix = "hp2:";
        /// <summary>HP2's English lines live in group "Int" of AllDialog.uax (DynamicLoadObject("AllDialog.PC_…") finds them there).</summary>
        public const string Hp2LineFormat = "AllDialog.Int.PC_Hry_SpellCast_0{0}{1}";
        /// <summary>hgame.harry.PlayIncantationEmoteSound: PlaySound(snd, SLOT_Talk, 0.75, true).</summary>
        public const float Hp2Volume = 0.75f;
        public const int Hp2Slot = 5;   // SLOT_Talk

        /// <summary>A spell both games have: its HP1 class, its spoken HP1 takes, HP2's line number (PC_Hry_SpellCast_0n).</summary>
        public readonly struct SharedSpell
        {
            public readonly string Name, Hp1Class;
            public readonly int Hp2Number;
            public readonly string[] Hp1Takes;
            public SharedSpell(string name, string hp1Class, int hp2Number, params string[] hp1Takes)
            { Name = name; Hp1Class = hp1Class; Hp2Number = hp2Number; Hp1Takes = hp1Takes; }
        }

        /// <summary>The spells both games cast with a line of Harry's (see the class remarks).</summary>
        public static readonly SharedSpell[] Shared =
        {
            new SharedSpell("Alohomora", "spellAloho", 1, "Spells3", "Spells3_a", "Spells3_e"),
            new SharedSpell("Flipendo", "spellFlip", 2, "Spells1_a_2edit", "Spells1_b", "Spells1_d", "spells1_e", "spells1_f"),
            new SharedSpell("Lumos", "spelllumas", 3, "lumos6", "lumos7", "lumos8", "Spells12"),
        };

        /// <summary>HP1 spells with an incantation and no HP2 counterpart line: (name, HP1 class, spoken takes).</summary>
        public static readonly (string Name, string Hp1Class, string[] Hp1Takes)[] Hp1Only =
        {
            ("Incendio", "spellIncendio", new[] { "Spells5", "Spells5_a", "Spells5_b" }),
            ("Wingardium Leviosa", "SPELLLEV", new[] { "Spells2", "Spells2_a", "Spells2_b", "Spells2_c", "Spells2_f", "Spells2_g" }),
        };

        static Dictionary<string, int> _byHp1;

        static Dictionary<string, int> ByHp1()
        {
            if (_byHp1 != null) return _byHp1;
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in Shared)
                foreach (var t in s.Hp1Takes) d["HPSounds.Har_inc." + t] = s.Hp2Number;
            return _byHp1 = d;
        }

        /// <summary>HP2's line number for an HP1 incantation sound path (0: not a shared spell's spoken take).</summary>
        public static int Hp2NumberOf(string hp1Sound) => hp1Sound != null && ByHp1().TryGetValue(hp1Sound, out int n) ? n : 0;

        /// <summary>The HP2 sound path (without <see cref="Prefix"/>) of line <paramref name="n"/>, take 0..2 (a, b, c).</summary>
        public static string Hp2Line(int n, int take) => string.Format(Hp2LineFormat, n, (char)('a' + take));

        /// <summary>
        /// The HP2 line (with <see cref="Prefix"/>) to play instead of <paramref name="hp1Sound"/>, picked as HP2 picks:
        /// <paramref name="rand"/>(3) → a/b/c. Null: keep HP1's sound.
        /// </summary>
        public static string Swap(string hp1Sound, Func<int, int> rand)
        {
            int n = Hp2NumberOf(hp1Sound);
            if (n == 0) return null;
            int take = rand != null ? rand(3) : 0;
            if (take < 0 || take > 2) take = 0;
            return Prefix + Hp2Line(n, take);
        }

        /// <summary>Every HP2 line the option can play (prefetch, tests).</summary>
        public static IEnumerable<string> AllHp2Lines()
        {
            foreach (var s in Shared)
                for (int t = 0; t < 3; t++) yield return Prefix + Hp2Line(s.Hp2Number, t);
        }
    }
}
