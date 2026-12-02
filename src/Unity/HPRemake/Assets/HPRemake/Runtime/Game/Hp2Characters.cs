using System;
using System.Collections.Generic;
using HPRemake.Content;

namespace HPRemake.Game
{
    /// <summary>
    /// **Not the original (experimental option "HP2 character models" in HP1, owner 2026-11-13/14;
    /// docs/specs/hp2-models-in-hp1.md §6, §10):** which HP1 character meshes are drawn with which HP2 mesh, and how the
    /// HP1 animation sequence names the simulation plays map onto the HP2 mesh's own animation set. Data only (our tables:
    /// mesh and sequence names; no original script text). The simulation is unchanged: it keeps choosing HP1's sequence and
    /// AnimFrame (0..1); the presenter draws the resolved HP2 sequence at the same fraction.
    ///
    /// Resolution order for an HP1 sequence on a mapped character (<see cref="Resolve"/>):
    /// 1. the character's own table (entries "seq", "seq@f" = held at fraction f, "harry:seq" = HP2 Harry's set);
    /// 2. the same name in the HP2 mesh's own set (case-insensitive);
    /// 3. the Harry table (HP1 Harry's names: co-op Ron/Hermione are Harry pawns in the simulation) on the own set, then on
    ///    HP2 Harry's set when the character borrows it (<see cref="Hp2Character.BorrowHarry"/>: Biped humans whose bones
    ///    carry HP2 Harry's names; HP2 itself links skGoyleMesh to skHarryAnims);
    /// 4. a keyword rule (talk → a talk loop, walk/trot → Walk, run, fly/hover, else the idle).
    /// </summary>
    public sealed class Hp2Character
    {
        /// <summary>Short name (gallery, logs).</summary>
        public string Name;
        /// <summary>The HP2 mesh (HPModels.…).</summary>
        public string Mesh;
        /// <summary>Alternative HP2 meshes picked by actor id (generic students: variety).</summary>
        public string[] Variants;
        /// <summary>Speaker names (DialogSpeakers) whose lines move this character's mouth.</summary>
        public string[] Speakers = Array.Empty<string>();
        /// <summary>HP1 loops (besides the talk sequences) drawn by the talk rule: idle with an occasional gesture
        /// (Fred and George's "plot", a scheming loop mapped to HP2's talk_remember gesture).</summary>
        public string[] TalkLikeLoops = Array.Empty<string>();
        /// <summary>HP2 Harry's animation set may be used for sequences this set lacks (Biped human with "bip01" bones).</summary>
        public bool BorrowHarry;
        /// <summary>HP1 sequence → candidates (see the class summary).</summary>
        public Dictionary<string, string[]> Sequences = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>HP1 mesh whose height the HP2 mesh is matched to instead of the replaced mesh's (null: the replaced mesh) —
        /// skHagridNorbertMesh's bounding box includes Norbert held up on the forearm (162 units against Hagrid's 126).</summary>
        public string ScaleRefHp1Mesh;
        /// <summary>A held item drawn with the HP2 mesh (null: none; <see cref="Hp2HeldProp"/>).</summary>
        public Hp2HeldProp Held;

        public bool Speaks(string speaker)
        {
            if (string.IsNullOrEmpty(speaker)) return false;
            foreach (var s in Speakers) if (string.Equals(s, speaker, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public string MeshFor(int actorId) => Variants != null && Variants.Length > 0 ? Variants[(actorId & 0x7fffffff) % Variants.Length] : Mesh;

        /// <summary>
        /// Generic students: HP2's skin set ("HPModels.Skins.skhp2_genmale1_" + index + "Tex0/Tex1"). HP2's
        /// skhp2_genmale2Mesh/skhp2_genfemale2Mesh carry no textures of their own and HP2 always gives its student classes
        /// MultiSkins (hgame.GMaleGry4, GFemSly1 … defaults) — without them the mesh is drawn untextured (owner feedback
        /// 2026-11-14: white students). Null: the mesh's own textures.
        /// </summary>
        public string SkinPrefix;
        /// <summary>HP1 class → HP2 skin index (house kept: HP2 0/1 Gryffindor, 2/3 Slytherin, 4/5 Hufflepuff, 6/7
        /// Ravenclaw); classes not listed: <see cref="DefaultSkin"/> (≥ 0) or one of the eight by actor id.</summary>
        public Dictionary<string, int> SkinByHp1Class;
        public int DefaultSkin = -1;

        /// <summary>The MultiSkins to draw an actor of HP1 class <paramref name="hp1Class"/> with (null: the mesh's own).</summary>
        public string[] MultiSkinsFor(string hp1Class, int actorId)
        {
            if (SkinPrefix == null) return null;
            int i, dot = hp1Class?.LastIndexOf('.') ?? -1;
            if (dot >= 0) hp1Class = hp1Class.Substring(dot + 1);
            if (SkinByHp1Class == null || string.IsNullOrEmpty(hp1Class) || !SkinByHp1Class.TryGetValue(hp1Class, out i))
                i = DefaultSkin >= 0 ? DefaultSkin : (int)(((uint)actorId * 2654435761u >> 8) % 8u);
            var r = new string[8];
            r[0] = SkinPrefix + i + "Tex0";
            r[1] = SkinPrefix + i + "Tex1";
            return r;
        }
    }

    /// <summary>
    /// **Not the original (HP2-models option; owner's call 2026-11-18: Hagrid with Norbert drawn as HP2's Hagrid holding
    /// HP1's Norbert):** an item that HP1 modelled into the character's mesh (skHagridNorbertMesh = Hagrid + Norbert, Norbert's
    /// Biped "Bip02" a child of Hagrid's "Bip01 L Forearm"), drawn with the HP2 mesh as a separate HP1 mesh of the item
    /// (HPModels.sknorbertMesh, the same rig named "Bip01"), its bones in HP1's held pose (the replaced mesh's "Bip02 …"
    /// tracks of the sequence the simulation plays; its own idle only when the replaced mesh has no such bones). Placement per frame: the item's root bone
    /// where HP1's mesh has it relative to <see cref="Hp1Parent"/> in the sequence the simulation plays (rigid on the forearm
    /// in all six skHagridNorbertAnims sequences), kept at the same distance from the hand (HP2's forearm is longer) and at
    /// HP1's size. The holding arm (<see cref="ArmRoot"/> down) is posed by HP1's own sequence, local rotations only, on the
    /// HP2 skeleton (Biped bones matched by name), so the item is held up as in HP1; the rest of the body plays the mapped
    /// HP2 sequence. Data only (bone and sequence names).
    /// </summary>
    public sealed class Hp2HeldProp
    {
        /// <summary>The item's own HP1 mesh (HP1 content).</summary>
        public string Hp1Mesh;
        /// <summary>The item's loop (its own animation set) — only when the replaced mesh has none of the item's bones.</summary>
        public string Idle;
        /// <summary>HP1 bones of the replaced mesh: the bone the item hangs from, the hand below it and the item's root.</summary>
        public string Hp1Parent, Hp1Hand, Hp1ItemRoot;
        /// <summary>The same bones on the HP2 mesh (parent, hand), and the item mesh's root bone.</summary>
        public string Hp2Parent, Hp2Hand, ItemRoot;
        /// <summary>HP2 bone from which the holding arm follows HP1's sequence (null: HP2's sequence only).</summary>
        public string ArmRoot;
        /// <summary>HP1 sequence of the replaced mesh drawn on the arm when the simulation plays one it lacks.</summary>
        public string Hp1Hold;
        /// <summary>
        /// When >= 0, only the item mesh's polygons of this texture slot are drawn (owner feedback K1, FB1119: the shears that
        /// HP1 modelled into skhagridclippersMesh, slot 2 "Clippers", on their own bones "rightclipper"/"leftclipper" under
        /// the hands; the item mesh is then the replaced HP1 mesh itself, posed by HP1's sequence).
        /// </summary>
        public int ShowTextureSlot = -1;
    }

    /// <summary>A resolved sequence: index into the own set (Alt false) or into HP2 Harry's set (Alt true); Hold ≥ 0: fixed fraction.</summary>
    public struct Hp2Sequence
    {
        public int Index;
        public bool Alt;
        public float Hold;
        public string Name;
        public bool Valid => Index >= 0;
        public static readonly Hp2Sequence None = new Hp2Sequence { Index = -1, Hold = -1f };
    }

    public static class Hp2Characters
    {
        /// <summary>HP2's Harry (HPModels.skharryMesh, linked to skHarryAnims: 109 sequences).</summary>
        public const string HarryMesh = "HPModels.skharryMesh";

        static Dictionary<string, string[]> T(params string[] kv)
        {
            var d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1].Split('|');
            return d;
        }

        /// <summary>
        /// HP1 Harry's sequences (HarryPotter.skharryAnims, 59) → HP2 Harry's (skHarryAnims, 109). 18 names exist in both;
        /// the rest map by meaning. HP1 "wave" is the ready-to-cast loop (wand raised while the cast button is held, baseHarry
        /// LoopAnim) — HP2's "wave" is a greeting, its aim loop is CastAim. Also used for co-op Ron/Hermione (Harry pawns).
        /// </summary>
        public static readonly Dictionary<string, string[]> HarrySequences = T(
            "breath", "Idle",
            "look", "fidget_1|Idle", "look2", "fidget_2|Idle", "look3", "idle_1|Idle", "look4", "fidget_1|Idle",
            "scratch", "fidget_2|Idle", "adjustglasses", "idle_1|Idle", "lookwand", "CastAim|Idle",
            "walkback", "runback", "jumpstart", "Jump", "land1", "Land", "land2run", "run", "land2stand", "Land",
            "climb96hold", "climb96start@1", "knockback2", "knockback", "fainthold", "faint@1", "onground", "LyingDown|faint@1",
            "trans2throw", "throwhold", "trans2wave", "CastAim", "wave", "CastAim", "Cast", "cast",
            "hpcelebration", "celebrate", "wizardcardcollect", "celebrate", "wizardcardcollect2", "celebrate",
            "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_righthand",
            "trans2ponder", "talk_question", "ponder", "talk_dontKnow", "transfromponder", "talk_remember", "nod", "talk_positive",
            "scared1", "look_frantic", "scared2a", "look_frantic", "scared2b", "look_frantic", "caughtbyfilch", "react_backfire",
            "trans2shiver", "yawn|Idle", "shiver", "idlesleepy|Idle", "transfromshiver", "Idle",
            "takepotion", "DrinkPotion", "pourpotion", "MixPotion",
            "trans2flute", "Idle", "fluteplay", "Idle", "transfromflute", "Idle",
            "SneakF", "Walk|run", "Turn", "step_right20|Idle");

        /// <summary>Harry on a broom (HP1 skremharryAnims/skquidharryAnims, 19) → HP2 skHarryQuidAnims: the same names but
        /// for case (dive/Dive, look/Look, hold/Hold).</summary>
        static readonly Dictionary<string, string[]> BroomSequences = T(
            "Fly", "Fly_forward", "dive", "Dive", "Left", "Turn_Left", "Right", "Turn_Right", "look", "Look",
            "hit_small", "Bump", "hit_big", "Stunned", "hit_loop", "Stunned", "hit_big_loop", "Stunned",
            "hold_right", "Hold", "hold_left", "Hold", "breath", "hover", "Breathe", "hover");

        static readonly List<(string Hp1, Hp2Character C)> _byHp1 = new List<(string, Hp2Character)>();
        static readonly Dictionary<string, Hp2Character> _cache = new Dictionary<string, Hp2Character>(StringComparer.OrdinalIgnoreCase);

        static Hp2Character Add(string name, string hp2Mesh, string[] speakers, bool borrow, Dictionary<string, string[]> seqs, params string[] hp1Meshes)
        {
            var c = new Hp2Character { Name = name, Mesh = hp2Mesh, Speakers = speakers ?? Array.Empty<string>(), BorrowHarry = borrow, Sequences = seqs ?? T() };
            foreach (var m in hp1Meshes) _byHp1.Add((m, c));
            return c;
        }

        public static readonly Hp2Character Harry, Ron, Hermione, BroomHarry;

        static Hp2Characters()
        {
            Harry = Add("Harry", HarryMesh, new[] { "Harry" }, false, HarrySequences, "skharryMesh", "skSmallharryMesh", "skharrypotionMesh");
            BroomHarry = Add("Harry (broom)", "HPModels.skharryquidMesh", new[] { "Harry" }, false, BroomSequences, "skremharryMesh", "skquidharryMesh");

            // HP1 Ron (skronAnims, 26) → HP2 skronMesh (skGenMaleAnims, 68; no jump/fall/climb: borrowed from HP2 Harry).
            Ron = Add("Ron", "HPModels.skronMesh", new[] { "Ron" }, true, T(
                "Breathe", "Idle", "look", "fidget_1", "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_rhand",
                "jump1start", "harry:Jump", "jump1", "harry:Jump", "fall", "harry:fall", "land1", "harry:Land", "jump2", "harry:jump2",
                "land2run", "run", "land2stand", "harry:Land", "Cast", "cast",
                "ongroundbreath", "harry:LyingDown", "ongrounddizzy", "harry:LyingDown", "ongroundtrans2talk", "harry:LyingDown",
                "ongroundtalk", "harry:LyingDown", "ongroundtransfromtalk", "harry:LyingDown", "ongroundpassout", "faint",
                "ongroundpassedout", "faint@1", "followme", "talk_comehere", "sighofrelief", "Positive", "panic", "scared",
                "levitate", "Summon|cast", "release", "cast",
                // co-op (a Harry pawn): his own idles and turns where Ron's set has them
                "look2", "fidget_2", "look3", "fidget_3", "look4", "fidget_4", "scratch", "fidget_2", "adjustglasses", "fidget_1",
                // hp1net item 3 (owner: a remote player's strafe glitched with HP2 models): HP2's generic strafe_left/right
                // are the duel side-steps (wand arm up, free hand at the head), not a walk; the co-op Harry pawn strafes
                // with HP2 Harry's own StrafeLeft/StrafeRight (this set borrows his skeleton), the own set only as fallback.
                "straferight", "harry:StrafeRight|strafe_right", "strafeleft", "harry:StrafeLeft|strafe_left", "wave", "harry:CastAim", "trans2wave", "harry:CastAim",
                "Jump", "harry:Jump", "jumpstart", "harry:Jump"),
                "skronMesh", "skronclassMesh");

            // HP1 Hermione (skhermioneAnims, 25) → HP2 skhermioneMesh (skGenFemaleAnims, 63).
            Hermione = Add("Hermione", "HPModels.skhermioneMesh", new[] { "Hermione" }, true, T(
                "shiver1", "fidget_3", "trans2shiver2", "fidget_3", "shiver2", "fidget_3",
                "alolessonstart", "duel_charge|cast", "alolesson", "duel_idle", "alolessonend", "cast",
                "Breathe", "Idle", "look", "fidget_1", "look2", "fidget_2", "talk_pos", "Positive", "talk_neg", "Negative",
                "pointright", "pointright", "pointleft", "pointleft", "talkarmscrossed", "talk_smugloop", "comeoverhere", "comehere",
                "intro1", "talk_bothhands", "intro2", "talk_rhand", "talk2", "talk_lhand", "trans2talk2", "talk_lhand", "transfromtalk2", "talk_lhand",
                "scared", "harry:look_frantic", "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_rhand",
                // co-op (a Harry pawn)
                "look3", "fidget_3", "look4", "fidget_4", "scratch", "fidget_2", "adjustglasses", "fidget_1",
                // hp1net item 3 (owner: a remote player's strafe glitched with HP2 models): HP2's generic strafe_left/right
                // are the duel side-steps (wand arm up, free hand at the head), not a walk; the co-op Harry pawn strafes
                // with HP2 Harry's own StrafeLeft/StrafeRight (this set borrows his skeleton), the own set only as fallback.
                "straferight", "harry:StrafeRight|strafe_right", "strafeleft", "harry:StrafeLeft|strafe_left", "wave", "harry:CastAim", "trans2wave", "harry:CastAim",
                "Jump", "harry:Jump", "jumpstart", "harry:Jump"),
                "skhermioneMesh", "skhermioneclassMesh");

            var genMaleTalk = T("Talk", "talk_bothhands", "Breathe", "Idle", "look", "fidget_3", "Duck", "flinch", "doxieduck", "flinch",
                                "trans2talk1", "talk_bothhands", "talk1", "talk_bothhands", "transfromtalk1", "talk_rhand",
                                "trans2talk2", "talk_rhand", "talk2", "talk_rhand", "transfromtalk2", "talk_lhand", "lookaround", "fidget_1");
            Add("Draco", "HPModels.skDracoMesh", new[] { "Draco" }, true, T(
                "trot", "Walk", "CastSpell", "cast", "knockback", "flinch", "breath", "Idle", "look", "fidget_1", "grabankle", "GetDown",
                "avoiddoxy", "flinch", "knockdown", "faint", "onfloor", "faint@1", "talkdown", "faint@1", "strafeleft", "strafe_left",
                "straferight", "strafe_right", "throw", "cast", "lookdownhall", "fidget_2", "trans2talk", "talk_bothhands",
                "Talk", "talk_bothhands", "talk2", "talk_rhand", "talk3", "talk_lhand", "transfromtalk", "talk_rhand", "snicker", "taunt_1"),
                "skdracoMesh");
            var cg = T("look", "fidget_1", "snicker", "taunt_1|Positive", "trot", "Walk", "breath", "Idle", "lookdownhall", "fidget_2",
                       "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_rhand|talk_righthand");
            Add("Crabbe", "HPModels.skCrabbeMesh", new[] { "Crabbe" }, true, cg, "skcrabbeMesh");
            // HP2 links skGoyleMesh to skHarryAnims itself.
            Add("Goyle", "HPModels.skGoyleMesh", new[] { "Goyle" }, false, T(
                "look", "fidget_1", "snicker", "talk_positive", "trot", "Walk", "breath", "Idle", "lookdownhall", "fidget_2",
                "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_righthand"), "skgoyleMesh");

            var twins = T("trot", "Walk", "breath", "Idle", "Breathe", "Idle", "look", "Idle", "take", "vendor_give", "give", "vendor_give",
                          "plot", "talk_remember", "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "talk2", "talk_rhand",
                          "transfromtalk", "talk_lhand", "wave1", "wave", "wave2", "wave", "wcardcast", "point_right", "Wcardreact", "Positive",
                          "laugh", "Positive", "lookaround", "Idle");
            Add("Fred", "HPModels.skFredWeasleyMesh", new[] { "Fred" }, true, twins, "skfredMesh").TalkLikeLoops = new[] { "plot" };
            Add("George", "HPModels.skGeorgeWeasleyMesh", new[] { "George" }, true, twins, "skgeorgeMesh").TalkLikeLoops = new[] { "plot" };
            Add("Percy", "HPModels.skPercyMesh", new[] { "Percy", "Prefect" }, true, twins, "skpercyMesh");
            // HP1's student classes HarryPotter.gen_male_0…6 / gen_fem_0…6 differ only in MultiSkins (skgen_male_NTex0/1); the
            // house is the robe trim colour of those skins (male 0,1 Gryffindor, 2,3 Hufflepuff, 4 Ravenclaw, 5,6
            // Slytherin; female 0,1 Gryffindor, 2 Hufflepuff, 3,4 Ravenclaw, 5,6 Slytherin; checked by eye on the textures).
            // Each maps to an HP2 skin of the same house, with a similar face/hair where HP2 has one.
            var boy = Add("Student (boy)", "HPModels.skhp2_genmale1Mesh", new[] { "Student", "Seamus" }, true, genMaleTalk, "skgen_male_1Mesh");
            boy.Variants = new[] { "HPModels.skhp2_genmale1Mesh", "HPModels.skhp2_genmale2Mesh" };
            boy.SkinPrefix = "HPModels.Skins.skhp2_genmale1_";
            boy.SkinByHp1Class = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                { ["gen_male_0"] = 1, ["gen_male_1"] = 0, ["gen_male_2"] = 4, ["gen_male_3"] = 5, ["gen_male_4"] = 6, ["gen_male_5"] = 2, ["gen_male_6"] = 3 };
            var girl = Add("Student (girl)", "HPModels.skhp2_genfemale1Mesh", new[] { "Student" }, true, T(
                "Talk", "talk_bothhands", "Breathe", "Idle", "look", "fidget_3", "doxieduck", "harry:react_backfire|fidget_1", "Duck", "harry:react_backfire|fidget_1"),
                "skgen_fem_1Mesh");
            girl.Variants = new[] { "HPModels.skhp2_genfemale1Mesh", "HPModels.skhp2_genfemale2Mesh" };
            girl.SkinPrefix = "HPModels.Skins.skhp2_genfemale1_";
            girl.SkinByHp1Class = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                { ["gen_fem_0"] = 1, ["gen_fem_1"] = 0, ["gen_fem_2"] = 4, ["gen_fem_3"] = 6, ["gen_fem_4"] = 7, ["gen_fem_5"] = 2, ["gen_fem_6"] = 3 };
            var sly = Add("Slytherin student", "HPModels.skhp2_genmale2Mesh", new[] { "Student" }, true, genMaleTalk, "skslytherinkidMesh");
            sly.SkinPrefix = "HPModels.Skins.skhp2_genmale1_";
            sly.DefaultSkin = 2;

            Add("Dumbledore", "HPModels.skProfDumbledoreMesh", new[] { "Dumbledore" }, false, T(
                "talk1", "talk_bothhands", "trans2talk2", "talk_rhand", "talk2", "talk_rhand", "transfromtalk2", "talk_rhand",
                "Breathe", "Idle", "look", "talk_look|Idle"), "skdumbledoreMesh");
            Add("McGonagall", "HPModels.skProfMcGonagallMesh", new[] { "McGonagall" }, false, T(
                "look", "Idle", "talk_pos", "talkrighthand", "talk_neg", "talklefthand", "Write", "talkrighthand", "CastSpell", "talkbothhands",
                "Breathe", "Idle", "Talk", "talkbothhands"), "skmcgonagallMesh");
            Add("Snape", "HPModels.skProfSnapeMesh", new[] { "Snape" }, false, T(
                "Breathe", "Idle", "look_around", "Idle", "talk_loop", "talk_bothhands", "trans_talk_negative", "talk_point",
                "talk_negative", "talk_point", "limp", "Walk", "look2andfromlimp", "Idle", "idle2jellybeans", "talk_rhand",
                "jellybeans", "talk_rhand", "idlefromjellybeans", "Idle"), "sksnapeMesh");
            var prof = T("Talk", "talk_bothhands", "talkright", "talk_rhand", "talkleft", "talk_lhand", "talk_neg", "talk_lhand",
                         "talk_pos", "talk_rhand", "jumpdown", "Walk", "Breathe", "Idle", "tran2wintalk", "talk_bothhands",
                         "wintalk", "talk_bothhands", "transfromwintalk", "talk_rhand", "wingardium", "talk_rhand",
                         "trans2talk", "talk_bothhands", "transfromtalk", "talk_rhand", "incendio", "talk_rhand");
            Add("Flitwick", "HPModels.skProfFlitwickMesh", new[] { "Flitwick" }, false, prof, "skflitwickMesh");
            Add("Sprout", "HPModels.skProfSproutMesh", new[] { "Sprout" }, false, prof, "sksproutMesh");
            Add("Hagrid", "HPModels.skHagridMesh", new[] { "Hagrid" }, false, T(
                "Breathe", "Idle", "trans2talkleft", "talk_lhand", "talkleft", "talk_lhand", "transfromtalkleft", "talk_lhand",
                "trans2talkright", "talk_rhand", "talkright", "talk_rhand", "transfromtalkright", "talk_rhand",
                "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_bothhands", "lookaround", "Idle",
                "wave", "talk_rhand", "offyego", "talk_bothhands", "turn2fire", "Idle", "turn2firebreathe", "Idle",
                "delight", "Positive", "Joy", "Positive", "bendover", "Idle", "breatheBentO", "Idle"), "skhagridMesh");
            // Not the original (owner's call 2026-11-18): Lev2_fire1's Hagrid with Norbert (Hub2.CutHagridNorbert,
            // HPModels.skHagridNorbertMesh: Hagrid with Norbert modelled in on his left forearm) → HP2's Hagrid holding HP1's
            // Norbert (Hp2HeldProp). skHagridNorbertAnims (6): Breathe → Idle; the talk loop and the gesture to the flute
            // (right hand; the cut script's "guesturetoFlute" spelling too) → talk_rhand; pickupnorbert (HP1 bends down and
            // lifts Norbert) → Idle with the arm lifting him (HP2 has no pick-up). The left arm follows HP1's sequence.
            var hagridNorbert = Add("Hagrid (Norbert)", "HPModels.skHagridMesh", new[] { "Hagrid" }, false, T(
                "Breathe", "Idle", "pickupnorbert", "Idle",
                "trans2talkwithnorbert", "talk_rhand", "talkwithnorbert", "talk_rhand", "transfromtalkwithnorbert", "talk_rhand",
                "gesturetoflute", "talk_rhand", "guesturetoflute", "talk_rhand"), "skHagridNorbertMesh");
            hagridNorbert.ScaleRefHp1Mesh = "HarryPotter.skhagridMesh";
            hagridNorbert.Held = new Hp2HeldProp
            {
                Hp1Mesh = "HPModels.sknorbertMesh", Idle = "Breathe",
                Hp1Parent = "Bip01 L Forearm", Hp1Hand = "Bip01 L Hand", Hp1ItemRoot = "Bip02",
                Hp2Parent = "bip01 L Forearm", Hp2Hand = "bip01 L Hand", ItemRoot = "Bip01",
                ArmRoot = "bip01 L Clavicle", Hp1Hold = "Breathe",
            };
            // Not the original (owner feedback K1, FB1119): Lev2_HogFront's Hagrid with the garden shears (Hub2.CutHagridClippers,
            // HarryPotter.skhagridclippersMesh: Hagrid with the two-handed clippers modelled in) -> HP2's Hagrid holding HP1's
            // clippers (Hp2HeldProp: the HP1 mesh's "Clippers" polygons only, placed at HP2's right hand). The upper body
            // follows HP1's sequence (local rotations, from bip01 Spine1) so both hands keep the handles; the legs play the
            // mapped HP2 sequence. HP1-only sequences: the clipping (trans2clip/clip/transfromclip) and pointright -> Idle /
            // talk_rhand on the legs.
            var hagridClippers = Add("Hagrid (clippers)", "HPModels.skHagridMesh", new[] { "Hagrid" }, false, T(
                "Breathe", "Idle", "trans2talkleft", "talk_lhand", "talkleft", "talk_lhand", "transfromtalkleft", "talk_lhand",
                "trans2talkright", "talk_rhand", "talkright", "talk_rhand", "transfromtalkright", "talk_rhand",
                "trans2talk", "talk_bothhands", "Talk", "talk_bothhands", "transfromtalk", "talk_bothhands", "lookaround", "Idle",
                "wave", "talk_rhand", "offyego", "talk_bothhands", "pointright", "talk_rhand",
                "trans2clip", "Idle", "clip", "Idle", "transfromclip", "Idle"), "skhagridclippersMesh");
            hagridClippers.ScaleRefHp1Mesh = "HarryPotter.skhagridMesh";
            hagridClippers.Held = new Hp2HeldProp
            {
                Hp1Mesh = "HarryPotter.skhagridclippersMesh", Idle = "Breathe", ShowTextureSlot = 2,
                Hp1Parent = "Bip02 R Forearm", Hp1Hand = "Bip02 R Hand", Hp1ItemRoot = "Bip02 R Hand",
                Hp2Parent = "bip01 R Forearm", Hp2Hand = "bip01 R Hand", ItemRoot = "Bip02 R Hand",
                ArmRoot = "bip01 Spine1", Hp1Hold = "Breathe",
            };
            Add("Filch", "HPModels.skFilchMesh", new[] { "Filch" }, false, T(
                "Breathe", "Idle", "look", "fidget_1", "trans2talk", "talk_1", "Talk", "talk_1", "transfromtalk", "talk_1",
                "trans2talkcatch", "talk_2", "talkcatch", "talk_2", "transfromtalkcatch", "talk_2", "sweep", "fidget_2"), "skfilchMesh");
            Add("Peeves", "HPModels.skpeevesMesh", new[] { "Peeves" }, false, T(
                "look", "Idle", "scheming", "Taunt", "seeharry", "taunt_2", "attackfloat", "Flying", "Grab", "throw", "Breathe", "Idle",
                "Float", "Flying", "breathe2crossarms", "taunt_3", "crossarms", "taunt_3", "crossarms2breathe", "Idle", "Hit", "prefly",
                "throwobject1", "throw", "throwobject2", "throw"), "skpeevesMesh");
            Add("Nearly Headless Nick", "HPModels.skNHNickMesh", new[] { "Nearly Headless Nick" }, false, T(
                "Walk", "Fly", "Breathe", "Idle", "trans2talk", "talkbothhands", "Talk", "talkbothhands", "transfromtalk", "talkrighthand",
                "headtip", "fidget1", "look", "Idle", "pointleft", "talklefthand", "pointright", "talkrighthand"), "skNHNickMesh");
            Add("Bloody Baron", "HPModels.skbloodybaronMesh", null, false, T("Breathe", "Idle", "breath", "Idle", "Walk", "Fly"), "skbloodybaronMesh");

            Add("Quidditch player (f)", "HPModels.skQuidPlayerFMesh", null, false, BroomSequences, "skquidplayerfMesh", "skquidplayerf1Mesh");
            Add("Quidditch player (m)", "HPModels.skQuidPlayerMMesh", null, false, BroomSequences, "skquidplayermMesh");
            Add("Beater", "HPModels.skBeaterMesh", null, false, T("Fly", "Fly_forward", "dive", "Dive"), "skbeaterMesh");
            Add("Draco (broom)", "HPModels.skDracoQuidMesh", new[] { "Draco" }, false, T(
                "Taunt", "Positive", "Duck", "Brake", "bumped", "Bump", "throw_back", "throw_left", "throw_forward", "throw_right",
                "Look_Back", "Look", "spin_out", "Stunned", "trans2hover", "hover", "hover_idle", "hover", "hover_talk", "hover"), "skremdracoMesh");

            Add("Mrs Norris", "HPModels.skMrsNorrisMesh", null, false, T(
                "sit", "stand2sit@1", "lick", "sit2lick@1", "hiss", "Hiss", "look", "Look"), "skmrsnorrisMesh");
            Add("Gnome", "HPModels.skgnomeMesh", null, false, T(), "skgnomeMesh");
            Add("Fire crab", "HPModels.skfirecrabMesh", null, false, T(
                "breath", "Idle", "flipover", "flip2back", "idleonback", "onback", "flipback", "recover"), "skfirecrabMesh");
            Add("Pig", "HPModels.skPigMesh", null, false, T(
                "lookup", "idle_1", "breath", "Idle", "trans2Graze", "Eating", "graze", "Eating", "transfromGraze", "Idle", "lookaround", "fidget_1"), "skpigMesh");
            Add("Snail", "HPModels.skorangesnailMesh", null, false, T(
                "idleslow", "Idle", "idlefast", "locomotion", "idle2stun", "Stunned", "stun2idle", "Idle"), "skorangesnailMesh");
        }

        /// <summary>Every mapped character with its HP1 meshes (gallery, docs).</summary>
        public static IEnumerable<(string Hp1Mesh, Hp2Character Character)> All => _byHp1;

        /// <summary>The HP2 character for an HP1 mesh path ("Package.skxxxMesh" or the bare name); null: HP1-only (kept).</summary>
        public static Hp2Character ForHp1Mesh(string hp1Mesh)
        {
            if (string.IsNullOrEmpty(hp1Mesh)) return null;
            if (_cache.TryGetValue(hp1Mesh, out var c)) return c;
            int dot = hp1Mesh.LastIndexOf('.');
            string name = dot >= 0 ? hp1Mesh.Substring(dot + 1) : hp1Mesh;
            foreach (var (m, ch) in _byHp1) if (string.Equals(m, name, StringComparison.OrdinalIgnoreCase)) { c = ch; break; }
            _cache[hp1Mesh] = c;
            return c;
        }

        /// <summary>HP1 bone → HP2 bone: 3ds Max Biped names differ only by the prefix ("Harry X", "RON X" ↔ "bip01 X").</summary>
        public static string BoneName(string hp1Bone)
        {
            if (string.IsNullOrEmpty(hp1Bone)) return hp1Bone;
            int sp = hp1Bone.IndexOf(' ');
            if (sp < 0)
            {
                foreach (var root in new[] { "Harry", "RON", "HERMIONE", "Bip01", "Bip02" })
                    if (string.Equals(hp1Bone, root, StringComparison.OrdinalIgnoreCase)) return "bip01";
                return hp1Bone;
            }
            string prefix = hp1Bone.Substring(0, sp);
            if (prefix.Equals("Harry", StringComparison.OrdinalIgnoreCase) || prefix.Equals("RON", StringComparison.OrdinalIgnoreCase) ||
                prefix.Equals("HERMIONE", StringComparison.OrdinalIgnoreCase) || prefix.StartsWith("Bip0", StringComparison.OrdinalIgnoreCase))
                return "bip01 " + hp1Bone.Substring(sp + 1);
            return hp1Bone;
        }

        static Hp2Sequence Find(MeshAsset own, Unreal.Formats.Meshes.PoseEvaluator harry, string entry)
        {
            if (string.IsNullOrEmpty(entry)) return Hp2Sequence.None;
            float hold = -1f;
            int at = entry.IndexOf('@');
            if (at > 0) { float.TryParse(entry.Substring(at + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out hold); entry = entry.Substring(0, at); }
            if (entry.StartsWith("harry:", StringComparison.OrdinalIgnoreCase))
            {
                if (harry == null) return Hp2Sequence.None;
                string n = entry.Substring(6);
                var seqs = harry.Animation.AnimSeqs;
                for (int i = 0; i < seqs.Count; i++)
                    if (string.Equals(seqs[i].Name, n, StringComparison.OrdinalIgnoreCase)) return new Hp2Sequence { Index = i, Alt = true, Hold = hold, Name = "harry:" + seqs[i].Name };
                return Hp2Sequence.None;
            }
            int k = own.SequenceIndex(entry);
            return k >= 0 ? new Hp2Sequence { Index = k, Alt = false, Hold = hold, Name = own.Sequence(k).Name } : Hp2Sequence.None;
        }

        static Hp2Sequence FirstOf(MeshAsset own, Unreal.Formats.Meshes.PoseEvaluator harry, string[] entries, bool alsoHarry)
        {
            if (entries == null) return Hp2Sequence.None;
            foreach (var e in entries)
            {
                var r = Find(own, harry, e);
                if (r.Valid) return r;
                if (alsoHarry && !e.StartsWith("harry:", StringComparison.OrdinalIgnoreCase)) { r = Find(own, harry, "harry:" + e); if (r.Valid) return r; }
            }
            return Hp2Sequence.None;
        }

        static readonly (string Key, string[] Seqs)[] Keywords =
        {
            ("talk", new[] { "talk_bothhands", "talkbothhands", "talk_1", "Idle", "Breathe" }),
            ("walk", new[] { "Walk", "run", "Idle" }), ("trot", new[] { "Walk", "run" }), ("sneak", new[] { "Walk" }), ("limp", new[] { "Walk" }),
            ("run", new[] { "run", "Walk" }),
            ("fly", new[] { "Fly", "Flying", "Fly_forward", "hover" }), ("float", new[] { "Flying", "Fly", "hover" }), ("hover", new[] { "hover", "Fly", "Idle" }),
        };
        static readonly string[] IdleSeqs = { "Idle", "Breathe", "breath", "idle_1", "hover" };

        /// <summary>The idle loop of an HP2 set (own set only; None when it has none).</summary>
        public static Hp2Sequence IdleOf(MeshAsset own) => own == null ? Hp2Sequence.None : FirstOf(own, null, IdleSeqs, false);

        static readonly string[] LoopKeys = { "run", "walk", "strafe", "trot", "sneak", "limp", "breath", "fly", "hover", "float", "idle" };

        /// <summary>
        /// **Not the original (HP2-models option; owner feedback 2026-11-14: Harry and the students ran twice as fast and
        /// bounced):** HP1 loops (locomotion, breathing, flying) whose HP2 counterpart is drawn at its own length instead
        /// of at HP1's fraction — HP1's run is 19 frames (0.63 s per stride pair), HP2's 37 (1.23 s), so drawing HP2's
        /// cycle at HP1's fraction doubled its speed. The sim's AnimFrame progress (which follows HP1's movement-speed
        /// driven rate) is carried over in seconds: HP2 fraction += ΔAnimFrame · HP1 length / HP2 length. One-shots
        /// (jump, cast, land …) keep the fraction mapping so they start and end with the sim's. Name rule, ours.
        /// </summary>
        public static bool IsRateMatchedLoop(string hp1Seq)
        {
            if (string.IsNullOrEmpty(hp1Seq)) return false;
            string low = hp1Seq.ToLowerInvariant();
            if (low.StartsWith("trans") || low.StartsWith("land") || low.Contains("2")) return false;
            foreach (var k in LoopKeys) if (low.Contains(k)) return true;
            return false;
        }

        /// <summary>
        /// **Not the original (HP2-models option; owner feedback 2026-11-14: speakers looped full-body gestures the whole
        /// line):** an HP1 talk sequence (trans2talk, Talk, talk2, transfromtalk … — HP1's own talk loops are small
        /// movements) drawn on HP2's set, where the mapped talk_* sequences are single big gestures. HP2 plays one such
        /// gesture with a line and then its idle loop (hgame TALK cut command: a talk anim, then a loop anim;
        /// hgame.Characters.GetTalkAnimName picks both hands / left hand at random), so the presenter draws the gesture
        /// once at the start of a talk and then the idle, with another gesture only now and then
        /// (<see cref="ActorPresenter"/> talk rule).
        /// </summary>
        public static bool IsTalkGesture(Hp2Character c, string hp1Seq, Hp2Sequence r)
        {
            if (!r.Valid || r.Hold >= 0f || string.IsNullOrEmpty(hp1Seq)) return false;
            bool talkLike = false;
            if (c != null) foreach (var t in c.TalkLikeLoops) if (string.Equals(t, hp1Seq, StringComparison.OrdinalIgnoreCase)) { talkLike = true; break; }
            if (!talkLike && hp1Seq.IndexOf("talk", StringComparison.OrdinalIgnoreCase) < 0) return false;
            string n = r.Name ?? "";
            if (n.StartsWith("harry:", StringComparison.OrdinalIgnoreCase)) n = n.Substring(6);
            return n.StartsWith("talk", StringComparison.OrdinalIgnoreCase) || n.StartsWith("point", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The HP2 sequence for HP1 sequence <paramref name="hp1Seq"/> on <paramref name="own"/> (see the class summary).</summary>
        public static Hp2Sequence Resolve(Hp2Character c, MeshAsset own, Unreal.Formats.Meshes.PoseEvaluator harry, string hp1Seq)
        {
            if (own == null || string.IsNullOrEmpty(hp1Seq)) return Hp2Sequence.None;
            if (!c.BorrowHarry) harry = null;
            Hp2Sequence r;
            if (c.Sequences.TryGetValue(hp1Seq, out var list) && (r = FirstOf(own, harry, list, false)).Valid) return r;
            if ((r = Find(own, null, hp1Seq)).Valid) return r;
            if (!ReferenceEquals(c.Sequences, HarrySequences) && HarrySequences.TryGetValue(hp1Seq, out list) && (r = FirstOf(own, harry, list, harry != null)).Valid) return r;
            if (harry != null && (r = Find(own, harry, "harry:" + hp1Seq)).Valid) return r;
            string low = hp1Seq.ToLowerInvariant();
            foreach (var (k, seqs) in Keywords) if (low.Contains(k) && (r = FirstOf(own, null, seqs, false)).Valid) return r;
            return FirstOf(own, null, IdleSeqs, false);
        }
    }
}
