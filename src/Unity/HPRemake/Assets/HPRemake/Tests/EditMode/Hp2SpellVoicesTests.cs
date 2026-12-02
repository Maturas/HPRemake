using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>
    /// Not the original (option "HP2 spell voice lines" in HP1, owner 2026-11-19; docs/specs/hp2-models-in-hp1.md §11): the
    /// HP1 → HP2 incantation table, HP2's Rand(3) pick, and both games' data behind it. Nothing is played (muted assembly;
    /// the clips are only decoded and inspected).
    /// </summary>
    public sealed class Hp2SpellVoicesTests
    {
        [TestCase("HPSounds.Har_inc.Spells1_a_2edit", 2)]
        [TestCase("HPSounds.Har_inc.Spells1_b", 2)]
        [TestCase("HPSounds.Har_inc.Spells1_d", 2)]
        [TestCase("HPSounds.Har_inc.spells1_e", 2)]
        [TestCase("HPSounds.Har_inc.spells1_f", 2)]
        [TestCase("HPSounds.Har_inc.Spells3", 1)]
        [TestCase("HPSounds.Har_inc.Spells3_a", 1)]
        [TestCase("HPSounds.Har_inc.Spells3_e", 1)]
        [TestCase("HPSounds.Har_inc.lumos6", 3)]
        [TestCase("HPSounds.Har_inc.lumos7", 3)]
        [TestCase("HPSounds.Har_inc.lumos8", 3)]
        [TestCase("HPSounds.Har_inc.Spells12", 3)]
        public void SharedSpell_SpokenTakes_BecomeHp2Lines(string hp1, int n)
        {
            for (int take = 0; take < 3; take++)
            {
                int t = take;
                Assert.That(Hp2SpellVoices.Swap(hp1, k => { Assert.That(k, Is.EqualTo(3), "HP2 picks with Rand(3)"); return t; }),
                            Is.EqualTo($"hp2:AllDialog.Int.PC_Hry_SpellCast_0{n}{(char)('a' + t)}"));
            }
        }

        [TestCase("HPSounds.Har_inc.Spells5")]          // Incendio (HP1 only)
        [TestCase("HPSounds.Har_inc.Spells5_a")]
        [TestCase("HPSounds.Har_inc.Spells5_b")]
        [TestCase("HPSounds.Har_inc.Spells2")]          // Wingardium Leviosa (HP1 only)
        [TestCase("HPSounds.Har_inc.Spells2_a")]
        [TestCase("HPSounds.Har_inc.Spells2_g")]
        [TestCase("HPSounds.Har_inc.QSpells10_q")]      // whispered (sneaking) takes stay HP1's
        [TestCase("HPSounds.Har_inc.QSpells4_q")]
        [TestCase("HPSounds.Har_inc.QSpells13_q")]
        [TestCase("HPSounds.Har_inc.QSpells9_a_q")]
        [TestCase("HPSounds.Har_inc.QSpells7_1_q")]
        [TestCase("HPSounds.HAR_emotes.woohoo1")]
        [TestCase("AllDialog.111DumbledoreInfo2")]
        [TestCase(null)]
        public void OtherSounds_KeepHp1(string hp1) => Assert.That(Hp2SpellVoices.Swap(hp1, k => 0), Is.Null);

        [Test]
        public void Hp2Pick_CoversAllThreeTakes()
        {
            var r = new Random(1119);
            var seen = new HashSet<string>();
            for (int i = 0; i < 300; i++) seen.Add(Hp2SpellVoices.Swap("HPSounds.Har_inc.Spells1_b", r.Next));
            Assert.That(seen, Is.EquivalentTo(new[] { "a", "b", "c" }.Select(x => "hp2:AllDialog.Int.PC_Hry_SpellCast_02" + x)));
        }

        /// <summary>
        /// Both games' data: every HP1 take of the table exists in HP1's packages; every HP2 line the option plays exists in
        /// HP2's AllDialog (English, group Int) with HP2's own lip-sync data and says the spell's name (hpdialog.int); HP2 has
        /// no Harry line for Incendio or Wingardium Leviosa.
        /// </summary>
        [Test]
        public void RealData_BothGames()
        {
            var hp1 = GameContentSource.Shared;
            var hp2 = GameContentSource.SharedHp2;
            if (hp1 == null || hp2 == null) Assert.Ignore("HP1 data or the HP2 install not present");
            foreach (var s in Hp2SpellVoices.Shared)
                foreach (var t in s.Hp1Takes)
                    Assert.That(hp1.Audio.DecodeAsync("HPSounds.Har_inc." + t).Result, Is.Not.Null, $"HP1 {s.Name} take {t}");
            foreach (var s in Hp2SpellVoices.Hp1Only)
                foreach (var t in s.Hp1Takes)
                    Assert.That(hp1.Audio.DecodeAsync("HPSounds.Har_inc." + t).Result, Is.Not.Null, $"HP1 {s.Name} take {t}");

            string ini = Path.Combine(GameContentSource.FindHp2Root(), "system", "hpdialog.int");
            var text = File.ReadAllLines(ini)
                           .Where(l => l.StartsWith("PC_Hry_SpellCast_", StringComparison.OrdinalIgnoreCase))
                           .ToDictionary(l => l.Substring(0, l.IndexOf('=')), l => l.Substring(l.IndexOf('=') + 1), StringComparer.OrdinalIgnoreCase);
            foreach (var s in Hp2SpellVoices.Shared)
            {
                Assert.That(text[$"PC_Hry_SpellCast_0{s.Hp2Number}"], Does.Contain(s.Name), "hpdialog.int names the spell");
                for (int t = 0; t < 3; t++)
                {
                    string line = Hp2SpellVoices.Hp2Line(s.Hp2Number, t);
                    var d = hp2.Audio.DecodeAsync(line).Result;
                    Assert.That(d, Is.Not.Null, line);
                    Assert.That(d.LipSync, Is.Not.Null.And.Not.Empty, line + " carries HP2 lip-sync data");
                    Assert.That(d.StoredDuration, Is.GreaterThan(0.5).And.LessThan(2.5), line);
                }
            }
            foreach (var kv in text)
            {
                Assert.That(kv.Value, Does.Not.Contain("Incendio").IgnoreCase, kv.Key);
                Assert.That(kv.Value, Does.Not.Contain("Leviosa").IgnoreCase, kv.Key);
            }
            Assert.That(hp2.Audio.DecodeAsync("AllDialog.Int.PC_Hry_SpellCast_10a").Result, Is.Null, "nine spell lines only");
        }
    }
}
