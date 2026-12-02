using System.Linq;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using Unreal.Formats.Core;

namespace HPRemake.Tests
{
    /// <summary>
    /// Not the original (owner feedback L16; docs/specs/hp2-models-in-hp1.md §5, §7): speaker names from dialogue IDs and the
    /// mouth envelope derived from PCM for sounds without lip-sync data.
    /// </summary>
    public sealed class DialogSpeakersTests
    {
        [TestCase("111DumbledoreInfo1", "Dumbledore")]
        [TestCase("EmotiveRon12", "Ron")]
        [TestCase("hermione_lesson_3", "Hermione")]
        [TestCase("127commentary16", "Lee Jordan")]
        [TestCase("P111Hermione2", "Hermione")]
        [TestCase("111StudentBoySeamus4", "Seamus")]
        [TestCase("MadameHooch_Harry_Returns1", "Madam Hooch")]
        [TestCase("harry_24", "Harry")]
        [TestCase("145Herm_RonDS1", null)]
        [TestCase("FRED_GEORGE_001", DialogSpeakers.Twins)]
        [TestCase("fred_george_new_67", DialogSpeakers.Twins)]
        [TestCase("111Fred&George11", DialogSpeakers.Twins)]
        [TestCase("StoryBook12", null)]
        public void Hp1Ids(string id, string who) => Assert.That(new DialogSpeakers(GameId.HP1).SpeakerOf(id), Is.EqualTo(who));

        [TestCase("PC_Hry_DiagonAlley_70", "Harry")]
        [TestCase("PC_Gil_DiagonAlley_72", "Lockhart")]
        [TestCase("PC_Dob_PrivetIntro_61", "Dobby")]
        [TestCase("PC_GFS_BUMPLINES_3", "Student")]
        [TestCase("PC_Gv1_Vendor_03", "Student")]
        [TestCase("PC_Nar_PrivetIntro_57", null)]
        [TestCase("PC_QCG_HasQuaffle_02", null)]
        public void Hp2Ids(string id, string who) => Assert.That(new DialogSpeakers(GameId.HP2).SpeakerOf(id), Is.EqualTo(who));

        // H3.9 T9: HP3 (pc_<code>_ IDs, case varies).
        [TestCase("pc_hry_SpellCasting_43", "Harry")]
        [TestCase("PC_hry_SpellCasting_43", "Harry")]
        [TestCase("pc_Geo_IntroShop_10", "George")]
        [TestCase("pc_lup_2ndbogbatt_15", "Lupin")]
        [TestCase("pc_pnk_bumpline_555", "Fat Lady")]
        [TestCase("pc_gyf_ADV1Passenger1_5", "Student")]
        [TestCase("pc_rm5_bumpline_126", "Student")]
        [TestCase("PC_gfv_bumpline_866", "Student")]
        [TestCase("pc_nar_BuckExecuted_25", null)]
        [TestCase("castlefloors_1", null)]
        public void Hp3Ids(string id, string who) => Assert.That(new DialogSpeakers(GameId.HP3).SpeakerOf(id), Is.EqualTo(who));

        [Test]
        public void TextLookup_SharedTextsUseThePlayingLine()
        {
            var d = new DialogSpeakers(GameId.HP2);
            d.AddLine("PC_Som_Adv7bSlyth_09", "[Normal]Got him!");
            d.AddLine("PC_Slf_Adv7bSlyth_10", "[Normal]Got him!");
            d.AddLine("PC_Gil_X_01", "[Happy]Hello there!");
            d.AddLine("PC_Nar_X_01", "[Normal]Once upon a time.");
            d.AddLine("PC_Hry_X_01", "[Normal]Once upon a time.");
            Assert.That(d.SpeakerOfText("Hello there!"), Is.EqualTo("Lockhart"), "the HUD shows the text without its [Mood] tag");
            Assert.That(d.SpeakerOfText("Got him!"), Is.EqualTo("Student"), "same speaker for every line with that text");
            Assert.That(d.SpeakerOfText("Once upon a time."), Is.Null, "different speakers, none playing");
            Assert.That(d.SpeakerOfText("Once upon a time.", new[] { "PC_Hry_X_01" }), Is.EqualTo("Harry"), "the playing line decides");
        }

        /// <summary>
        /// Owner feedback 2026-11-14 (genfix): HP1's twin lines name one twin from the scene's talker (HPSimulation.ReadTalker:
        /// the TALK&lt;n&gt; cast member's or the bumped baseChar's class); the pair only when the scene does not say.
        /// </summary>
        [Test]
        public void Hp1Twins_TheTalkerDecides()
        {
            var d = new DialogSpeakers(GameId.HP1);
            d.AddLine("FRED_GEORGE_001", "Hello Harry.  We can show you how to get around Hogwarts.  ");
            d.AddLine("FRED_GEORGE_002", "As a first-year, you have a lot to learn.");
            d.AddLine("fred_george_new_1", "Hey, Harry!");
            d.AddLine("111DumbledoreInfo1", "Welcome to Hogwarts.");
            const string l1 = "Hello Harry.  We can show you how to get around Hogwarts.";
            Assert.That(d.SpeakerOfText(l1, null, "Tut1Fred", "FRED_GEORGE_001"), Is.EqualTo("Fred"));
            Assert.That(d.SpeakerOfText("As a first-year, you have a lot to learn.", null, "Tut1George", "fred_george_002"), Is.EqualTo("George"),
                "IDs compare case-insensitively (the scripts write them in any case)");
            Assert.That(d.SpeakerOfText("Hey, Harry!", null, "fred", "fred_george_new_1"), Is.EqualTo("Fred"), "Lev4_Sneak2's fred0");
            Assert.That(d.SpeakerOfText("Hey, Harry!", null, "george", "fred_george_new_1"), Is.EqualTo("George"));
            Assert.That(d.SpeakerOfText("Hey, Harry!", null, null, "fred_george_new_1"), Is.EqualTo(DialogSpeakers.Twins), "CutScene SAY: no talker");
            Assert.That(d.SpeakerOfText("Hey, Harry!", null, "PotCam", "fred_george_new_1"), Is.EqualTo(DialogSpeakers.Twins), "TALK on the camera");
            Assert.That(d.SpeakerOfText(l1, null, "Tut1George", "FRED_GEORGE_002"), Is.EqualTo(DialogSpeakers.Twins),
                "the record is of another line: not used");
            Assert.That(d.SpeakerOfText("Welcome to Hogwarts.", null, "Tut1Fred", "111DumbledoreInfo1"), Is.EqualTo("Dumbledore"),
                "an ID naming one speaker wins over the talker");
        }

        /// <summary>HP2's IDs name each twin (PC_Frd_, PC_Grg_): every twin line in the game's dialogue files gets its twin.</summary>
        [Test]
        public void Hp2Twins_RealData()
        {
            var src = GameContentSource.For(GameId.HP2);
            if (src == null) Assert.Ignore("HP2 install not present");
            var d = DialogSpeakers.Load(src.Game);
            Assert.That(d, Is.Not.Null);
            int fred = 0, george = 0;
            foreach (var name in new[] { "HPdialog", "BumpDialog" })
            {
                var file = src.Game.LocalisationFile(name);
                if (file == null) continue;
                foreach (var kv in new IniFile(file).SectionOrdered("all"))
                {
                    string want = kv.Key.StartsWith("PC_Frd_", System.StringComparison.OrdinalIgnoreCase) ? "Fred"
                        : kv.Key.StartsWith("PC_Grg_", System.StringComparison.OrdinalIgnoreCase) ? "George" : null;
                    if (want == null) continue;
                    string text = kv.Value;
                    if (text.StartsWith("[")) text = text.Substring(text.IndexOf(']') + 1);
                    Assert.That(d.SpeakerOfText(text.Trim(), new[] { kv.Key }), Is.EqualTo(want), kv.Key);
                    if (want == "Fred") fred++; else george++;
                }
            }
            UnityEngine.Debug.Log($"[genfix] HP2 twin lines: Fred {fred}, George {george}");
            Assert.That(fred, Is.GreaterThan(0));
            Assert.That(george, Is.GreaterThan(0));
        }

        [Test]
        public void RealData_MostLinesAreNamed()
        {
            foreach (var game in new[] { GameId.HP1, GameId.HP2, GameId.HP3 })
            {
                var src = GameContentSource.For(game);
                if (src == null) continue;
                var file = src.Game.LocalisationFile("HPdialog");
                var ini = new IniFile(file);
                var lines = ini.SectionOrdered("all");
                var d = new DialogSpeakers(game);
                int named = lines.Count(kv => d.SpeakerOf(kv.Key) != null);
                UnityEngine.Debug.Log($"[L16] {game}: {named} of {lines.Count} dialogue lines name a speaker");
                Assert.That(named, Is.GreaterThan(lines.Count * 0.6), $"{game}: {named}/{lines.Count}");
                Assert.That(DialogSpeakers.Load(src.Game), Is.Not.Null);
            }
        }

        [Test]
        public void DerivedLipSync_OneBytePerWindowFromThePeak()
        {
            // 22050 Hz mono: 441 samples per 20 ms; window 0 silent, window 1 peak 12800 (→ 100), window 2 partial peak 32767.
            var pcm = new short[441 * 2 + 10];
            pcm[441 + 7] = 12800;
            pcm[441 + 8] = -3000;
            pcm[441 * 2 + 3] = short.MaxValue;
            var env = SimAudio.DeriveLipSync(pcm, 1, 22050);
            Assert.That(env, Is.EqualTo(new byte[] { 0, 100, 255 }));
            var stereo = SimAudio.DeriveLipSync(new short[] { 0, 30000, 256, 0 }, 2, 100); // first channel only, window 2 frames
            Assert.That(stereo, Is.EqualTo(new byte[] { 2 }));
            Assert.That(SimAudio.MouthPos(env, 0.02f, 0.06f), Is.EqualTo(100f / 255f * 0.9f * 0.7f).Within(1e-4f));
        }
    }
}
