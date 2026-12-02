using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace HPRemake.Game
{
    /// <summary>
    /// **Not the original (modern option "Speaker names", owner feedback L16, 2026-11-14; docs/specs/hp2-models-in-hp1.md §7):**
    /// who says a dialogue line, derived from the line's ID. Neither game stores a speaker field: HP1's subtitle is the
    /// text alone (HPBase.baseDialog.DeliverDialog plays every voice on Harry), HP2's CutCommand_Say plays the voice on
    /// the speaking actor but the subtitle is the text alone too. The IDs follow naming conventions the developers used:
    /// • HP2 (System\hpdialog.int, BumpDialog.int): <c>PC_&lt;code&gt;_…</c> with a three-letter speaker code (PC_Hry Harry,
    ///   PC_Gil Lockhart, PC_Snp Snape, generic students PC_GMS/PC_GFH/PC_OMR …) — consistent over all 1,935 + 368 lines.
    /// • HP1 (System\hpdialog.eng): a level number, the speaker's name in varying spelling and a running number
    ///   (111DumbledoreInfo1, EmotiveRon12, hermione_lesson_3, quirrell_lesson_20, 127commentary16 = Lee Jordan).
    /// Lines whose ID names no single speaker (HP1 Herm_Ron*, StoryBook, Extra; HP2 narrator, Quidditch and duel
    /// commentary codes whose speaker is not certain) get no label. HP1's twin lines (FRED_GEORGE_*, fred_george_new_*,
    /// Fred&amp;George, Weasley) name both twins; the scene saying them decides which (owner feedback 2026-11-14, genfix:
    /// the talking actor's class, <see cref="SpeakerOfText(string, IReadOnlyCollection{string}, string, string)"/>), else
    /// "Fred &amp; George". HP2 names each twin in the ID (PC_Frd_, PC_Grg_). Presentation only.
    /// </summary>
    public sealed class DialogSpeakers
    {
        readonly GameId _game;
        /// <summary>Subtitle text (as the HUD shows it) → the IDs with that text.</summary>
        readonly Dictionary<string, List<string>> _byText = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        public DialogSpeakers(GameId game) { _game = game; }

        /// <summary>The resolver over a game's dialogue files (null when the files are missing).</summary>
        public static DialogSpeakers Load(GameData data)
        {
            if (data == null) return null;
            var r = new DialogSpeakers(data.Game);
            int n = 0;
            // H3.9 T9: HP3 keeps its lines in System\HpDialog.int and BumpDialog.int (UTF-16), like HP2.
            foreach (var name in data.Game == GameId.HP2 || data.Game == GameId.HP3 ? new[] { "HPdialog", "BumpDialog" } : new[] { "HPdialog" })
            {
                string f = data.LocalisationFile(name);
                if (f == null) continue;
                var ini = new IniFile(f);
                foreach (var kv in ini.SectionOrdered("all")) { r.AddLine(kv.Key, kv.Value); n++; }
            }
            return n > 0 ? r : null;
        }

        /// <summary>Indexes one line (ID, text as stored; HP2's leading "[Mood]" tag is cut like Actor.HandleFacialExpression).</summary>
        public void AddLine(string id, string text)
        {
            if (string.IsNullOrEmpty(id) || text == null) return;
            string key = Normalise(StripMood(text));
            if (key.Length == 0) return;
            if (!_byText.TryGetValue(key, out var ids)) _byText[key] = ids = new List<string>(1);
            ids.Add(id);
        }

        static string StripMood(string t)
        {
            if (t.Length > 0 && t[0] == '[') { int i = t.IndexOf(']'); if (i > 0) return t.Substring(i + 1); }
            return t;
        }

        static string Normalise(string t) => t.Trim();

        /// <summary>
        /// The speaker of the subtitle <paramref name="text"/> now on screen. <paramref name="playingIds"/> (the dialogue
        /// voices playing now, AllDialog/AllEmote sound names without the package) decide between lines that share a
        /// text. Null when no single speaker is known.
        /// </summary>
        public string SpeakerOfText(string text, IReadOnlyCollection<string> playingIds = null) => SpeakerOfText(text, playingIds, null, null);

        /// <summary>
        /// As above, with the simulation's record of who says the last delivered line (HP1:
        /// HPSimulation.ReadTalker — the actor class of a cut scene's TALK&lt;n&gt; member or of a bump/emote line, and the
        /// line's ID). When that ID is one of the subtitle's and names the Weasley twins together (<see cref="Twins"/>),
        /// the talker's class decides which twin (owner feedback 2026-11-14): HP1's scenes give every twin line to one
        /// twin (e.g. Lev_Tut1 CutScene54: "Talk FRED_GEORGE_007" on Tut1Fred, "Talk3 FRED_GEORGE_009" on Tut1George).
        /// </summary>
        public string SpeakerOfText(string text, IReadOnlyCollection<string> playingIds, string talkerClass, string talkerLine)
        {
            if (string.IsNullOrEmpty(text)) return null;
            if (!_byText.TryGetValue(Normalise(StripMood(text)), out var ids) || ids.Count == 0) return null;
            if (talkerLine != null)
                foreach (var id in ids)
                    if (string.Equals(id, talkerLine, StringComparison.OrdinalIgnoreCase))
                    {
                        string named = SpeakerOf(id);
                        if (named == Twins || named == null) return TalkerName(talkerClass) ?? named;
                        return named;
                    }
            if (playingIds != null && ids.Count > 1)
                foreach (var id in ids)
                    foreach (var p in playingIds)
                        if (string.Equals(id, p, StringComparison.OrdinalIgnoreCase)) return SpeakerOf(id);
            string who = SpeakerOf(ids[0]);
            for (int i = 1; i < ids.Count; i++) if (!string.Equals(SpeakerOf(ids[i]), who, StringComparison.Ordinal)) return null;
            return who;
        }

        /// <summary>The speaker an ID names (null when none or ambiguous).</summary>
        public string SpeakerOf(string id) => _game == GameId.HP2 ? Hp2Speaker(id) : _game == GameId.HP3 ? Hp3Speaker(id) : Hp1Speaker(id);

        /// <summary>
        /// The label of HP1 lines whose ID names both twins (FRED_GEORGE_*, fred_george_new_*, &lt;n&gt;Fred&amp;George&lt;n&gt;,
        /// &lt;n&gt;Weasley&lt;n&gt;) when the scene does not say which twin talks (CutScene SAY, a TALK on the camera).
        /// </summary>
        public const string Twins = "Fred & George";

        /// <summary>HP1 speaking actor classes that identify the speaker (the twins: HarryPotter.fred/george, Tut1.Tut1Fred/Tut1George, HarryPotter.E3Fred/E3George).</summary>
        static readonly Dictionary<string, string> TalkerClasses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["fred"] = "Fred", ["Tut1Fred"] = "Fred", ["E3Fred"] = "Fred",
            ["george"] = "George", ["Tut1George"] = "George", ["E3George"] = "George",
        };

        /// <summary>The speaker a talking actor's class names (null when the class names none).</summary>
        public static string TalkerName(string actorClass) =>
            actorClass != null && TalkerClasses.TryGetValue(actorClass, out var n) ? n : null;

        // ------------------------------------------------------------------------------------------ HP2

        /// <summary>HP2 speaker codes (PC_&lt;code&gt;_…), checked against the lines' texts (hp2-models-in-hp1.md §7).</summary>
        static readonly Dictionary<string, string> Hp2Codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Hry"] = "Harry", ["Ron"] = "Ron", ["Her"] = "Hermione", ["Gil"] = "Lockhart", ["Dum"] = "Dumbledore",
            ["Flt"] = "Flitwick", ["Spr"] = "Sprout", ["Snp"] = "Snape", ["Mcg"] = "McGonagall", ["Owd"] = "Oliver Wood",
            ["Drc"] = "Draco", ["Goy"] = "Goyle", ["Luc"] = "Lucius Malfoy", ["Gin"] = "Ginny", ["Frd"] = "Fred", ["Grg"] = "George",
            ["Pcy"] = "Percy", ["Pom"] = "Madam Pomfrey", ["Fil"] = "Filch", ["Dob"] = "Dobby", ["Myr"] = "Moaning Myrtle",
            ["Tmr"] = "Tom Riddle", ["Vol"] = "Voldemort", ["Nhn"] = "Nearly Headless Nick", ["Fat"] = "Fat Friar",
            ["Fld"] = "Fat Lady", ["Pvs"] = "Peeves", ["Lee"] = "Lee Jordan", ["Hdw"] = "Hagrid", ["Yha"] = "Hagrid",
            ["Ara"] = "Aragog", ["Spi"] = "Spider", ["Bas"] = "Basilisk", ["Soh"] = "Sorting Hat",
        };

        static string Hp2Speaker(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int a = id.IndexOf('_');
            if (a < 0) return null;
            int b = id.IndexOf('_', a + 1);
            string code = b > a ? id.Substring(a + 1, b - a - 1) : id.Substring(a + 1);
            if (Hp2Codes.TryGetValue(code, out var name)) return name;
            // Generic students: G<M|F><house or role> (GMG, GFH, GMN, Gv1 vendors…), older students O<M|F><house>,
            // the Slytherin common-room students (Slm, Slf, Som, Oms), the Gryffindor messengers (Grm, Grf).
            if (code.Length == 3)
            {
                char c0 = char.ToUpperInvariant(code[0]), c1 = char.ToUpperInvariant(code[1]);
                if ((c0 == 'G' || c0 == 'O') && (c1 == 'M' || c1 == 'F' || c1 == 'V')) return "Student";
                if (string.Equals(code, "Slm", StringComparison.OrdinalIgnoreCase) || string.Equals(code, "Slf", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(code, "Som", StringComparison.OrdinalIgnoreCase) || string.Equals(code, "Grm", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(code, "Grf", StringComparison.OrdinalIgnoreCase)) return "Student";
            }
            return null; // Nar (narrator), Emo (crowd), AsG, QC* (Quidditch commentary), WC* (duel announcer): not certain
        }

        // ------------------------------------------------------------------------------------------ HP3

        /// <summary>
        /// H3.9 T9 (owner feedback FB1119 T9, "modern subtitles have no speaker labels" in HP3): HP3's dialogue IDs
        /// (System\HpDialog.int 1,855 lines, BumpDialog.int) follow HP2's convention <c>pc_&lt;code&gt;_&lt;scene&gt;_&lt;n&gt;</c>, the code
        /// in varying case (pc_Geo/pc_geo, PC_gfv). Codes checked against the lines' texts (e.g. pc_fli_CharmsIntro_1 "I'm
        /// Professor Flitwick", pc_lpo_/pc_jpo_ Lily and James Potter in the Boggart/Dementor memories, pc_pnk_ the Fat
        /// Lady's "Password?", pc_pet_ "I can explain!" in the Shrieking Shack). Not labelled: pc_nar (narrator).
        /// </summary>
        static readonly Dictionary<string, string> Hp3Codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["hry"] = "Harry", ["her"] = "Hermione", ["ron"] = "Ron", ["lup"] = "Lupin", ["mcg"] = "McGonagall",
            ["pev"] = "Peeves", ["hag"] = "Hagrid", ["fre"] = "Fred", ["geo"] = "George", ["fli"] = "Flitwick",
            ["dum"] = "Dumbledore", ["prf"] = "Prefect", ["dra"] = "Draco", ["sir"] = "Sirius", ["nev"] = "Neville",
            ["vol"] = "Voldemort", ["lpo"] = "Lily Potter", ["jpo"] = "James Potter", ["goy"] = "Goyle", ["cra"] = "Crabbe",
            ["pnk"] = "Fat Lady", ["pet"] = "Pettigrew", ["sna"] = "Snape",
        };

        static string Hp3Speaker(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int a = id.IndexOf('_');
            if (a < 0 || !id.StartsWith("pc", StringComparison.OrdinalIgnoreCase)) return null;
            int b = id.IndexOf('_', a + 1);
            string code = b > a ? id.Substring(a + 1, b - a - 1) : id.Substring(a + 1);
            if (Hp3Codes.TryGetValue(code, out var name)) return name;
            // Generic students and vendors (bump lines, crowds): g/s/h/r = house, y/o = year (young/older), m/f; numbered
            // Gryffindor/Ravenclaw/Hufflepuff boys (gm1, rm5, hm3 …); the Bean vendors mve/fve/gmv/gfv.
            if (code.Length == 3)
            {
                string c = code.ToLowerInvariant();
                if ("gshr".IndexOf(c[0]) >= 0 && (c[1] == 'y' || c[1] == 'o') && (c[2] == 'm' || c[2] == 'f')) return "Student";
                if ("ghr".IndexOf(c[0]) >= 0 && c[1] == 'm' && char.IsDigit(c[2])) return "Student";
                if (c == "mve" || c == "fve" || c == "gmv" || c == "gfv") return "Student";
            }
            return null; // nar (narrator) and anything unknown: no label
        }

        // ------------------------------------------------------------------------------------------ HP1

        /// <summary>HP1 ID stems (after the level number and an Emotive/Blank prefix), most specific first.</summary>
        static readonly (string Stem, string Name)[] Hp1Stems =
        {
            ("herm_ron", null), ("ronandherm", null), ("fred&george", Twins), ("fred_george", Twins), ("weasley", Twins),
            ("madamehooch", "Madam Hooch"), ("hooch", "Madam Hooch"), ("hootch", "Madam Hooch"),
            ("dumbledore", "Dumbledore"), ("hermione", "Hermione"), ("herm", "Hermione"), ("ron", "Ron"),
            ("harry", "Harry"), ("dracomalfoy", "Draco"), ("malfoy", "Draco"), ("crabbe", "Crabbe"), ("goyle", "Goyle"),
            ("peeves", "Peeves"), ("studentboyseamus", "Seamus"), ("studentboy", "Student"), ("student_boy", "Student"),
            ("studentgirl", "Student"), ("student_girl", "Student"), ("student", "Student"), ("quirrel", "Quirrell"),
            ("sprout", "Sprout"), ("flitwick", "Flitwick"), ("snape", "Snape"), ("filch", "Filch"),
            ("hagrid", "Hagrid"), ("hag", "Hagrid"), ("neville", "Neville"), ("nearly_nick", "Nearly Headless Nick"),
            ("nick", "Nearly Headless Nick"), ("mcgonagall", "McGonagall"), ("mcgonogal", "McGonagall"),
            ("voldermort", "Voldemort"), ("voldemort", "Voldemort"), ("leejordan", "Lee Jordan"), ("commentary", "Lee Jordan"),
            ("quidcom", "Lee Jordan"), ("prefect", "Prefect"),
        };

        /// <summary>An HP1 ID without its level number and Emotive/Blank prefix, lower case (null for none).</summary>
        static string Hp1Stem(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string s = id.ToLowerInvariant();
            int i = 0;
            if (s.Length > 1 && s[0] == 'p' && char.IsDigit(s[1])) i = 1;     // P111Hermione1
            while (i < s.Length && char.IsDigit(s[i])) i++;
            s = s.Substring(i);
            if (s.StartsWith("emotive")) s = s.Substring(7);
            else if (s.StartsWith("blank")) s = s.Substring(5);
            return s;
        }

        static readonly string[] TwinPair = { "Fred", "George" }, RonAndHermione = { "Hermione", "Ron" };

        /// <summary>
        /// **Not the original (HP2-models option, lip sync):** the characters one of whom says line <paramref name="id"/>:
        /// its single speaker, or for HP1's pair IDs (111Fred&amp;George11, FRED_GEORGE_001, fred_george_new_*, 121Weasley6 →
        /// Fred or George; Herm_Ron*, RonandHerm* → Hermione or Ron) both — the presenter then moves the mouth of the one the
        /// simulation shows talking (HP1's CutScene CUT_TALK plays the talk animation on the cast member who says it,
        /// baseChar.CutDoTalk). Speaker names (subtitles) stay unnamed for pairs. Null: no known speaker.
        /// </summary>
        public string[] MouthSpeakersOf(string id)
        {
            string one = SpeakerOf(id);
            if (one == Twins) return TwinPair; // genfix: pair IDs name "Fred & George" when the scene says no one
            if (one != null) return new[] { one };
            if (_game != GameId.HP1) return null;
            string s = Hp1Stem(id);
            if (s == null) return null;
            if (s.StartsWith("fred&george") || s.StartsWith("fred_george") || s.StartsWith("weasley")) return TwinPair;
            if (s.StartsWith("herm_ron") || s.StartsWith("ronandherm")) return RonAndHermione;
            return null;
        }

        static string Hp1Speaker(string id)
        {
            string s = Hp1Stem(id);
            if (s == null) return null;
            foreach (var (stem, name) in Hp1Stems)
                if (s.StartsWith(stem, StringComparison.Ordinal)) return name;
            return null; // StoryBook, WizardCard, Spells, Extra, QT, Welcome …: the book, cards or unknown
        }
    }
}
