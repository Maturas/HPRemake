using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HPRemake.Content;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Not the original (launcher, owner 2026-11-13): the games our launcher offers, where their data is, and the
    /// launcher's art. The art (game tiles, Harry Potter logo, studio logos) is copyrighted and never part of the
    /// repository: it is loaded at runtime from a <c>LauncherArt</c> folder (next to the player exe; the build step copies
    /// work\launcher_art\final\ there; in the editor work\launcher_art\final\ itself, or -launcherart &lt;dir&gt;). Every
    /// missing file has a procedural fallback, and the launcher works with no game data at all.
    /// </summary>
    public static class LauncherCatalog
    {
        public enum Status { Playable, InDevelopment, Planned, Complete }

        public sealed class Game
        {
            public string Id, Title, Platform, Developer;
            public int Year;
            public Status Status;
            /// <summary>Starts in this build (the others show "coming later").</summary>
            public bool Playable;
            /// <summary>The "Experimental" section (spin-offs).</summary>
            public bool Experimental;
            /// <summary>The data folder's default name next to the remake (as HP1: walking up from the program).</summary>
            public string DefaultFolder;
            /// <summary>Hue/saturation of the procedural fallback tile.</summary>
            public float Hue, Sat;
            /// <summary>The original's front-end music (played on the launcher once this game was played; null = none yet).
            /// HP1: a sound object of the HP1 packages; HP2/HP3: an Ogg Vorbis file of the install's Music folder.</summary>
            public string MenuSong;
            public bool IsPc => Platform == "PC";
            public string PlatformName => PlatformNameOf(Platform);
        }

        /// <summary>The owner's 9 tiles: 3 PC, 3 PS2, 2 PS1, and Quidditch World Cup (Experimental).</summary>
        public static readonly Game[] Games =
        {
            new Game { Id = "hp1pc", Title = "Philosopher's Stone", Platform = "PC", Year = 2001, Developer = "KnowWonder", Status = Status.Complete, Playable = true, DefaultFolder = "HP1", Hue = 45, Sat = 70, MenuSong = "Engine.JS_HP_Title_Screen_v2" },
            new Game { Id = "hp2pc", Title = "Chamber of Secrets", Platform = "PC", Year = 2002, Developer = "KnowWonder", Status = Status.Complete, Playable = true, DefaultFolder = "HP2", Hue = 140, Sat = 40, MenuSong = "sm_dia_Ambient02_01.ogg" },
            new Game { Id = "hp3pc", Title = "Prisoner of Azkaban", Platform = "PC", Year = 2004, Developer = "KnowWonder", Status = Status.InDevelopment, Playable = true, DefaultFolder = "HP3", Hue = 230, Sat = 45, MenuSong = "hud_music.ogg" },
            new Game { Id = "hp1ps2", Title = "Philosopher's Stone", Platform = "PS2", Year = 2003, Developer = "Warthog", Status = Status.Planned, DefaultFolder = "HP1_PS2", Hue = 30, Sat = 60 },
            new Game { Id = "hp2ps2", Title = "Chamber of Secrets", Platform = "PS2", Year = 2002, Developer = "EA UK", Status = Status.Planned, DefaultFolder = "HP2_PS2", Hue = 120, Sat = 35 },
            new Game { Id = "hp3ps2", Title = "Prisoner of Azkaban", Platform = "PS2", Year = 2004, Developer = "EA UK", Status = Status.Planned, DefaultFolder = "HP3_PS2", Hue = 220, Sat = 40 },
            // P1.1: the castle hub runs on the strat VM (level select only)
            new Game { Id = "hp1ps1", Title = "Philosopher's Stone", Platform = "PS1", Year = 2001, Developer = "Argonaut", Status = Status.InDevelopment, Playable = true, DefaultFolder = "HP1_PS1", Hue = 15, Sat = 65 },
            new Game { Id = "hp2ps1", Title = "Chamber of Secrets", Platform = "PS1", Year = 2002, Developer = "Argonaut", Status = Status.InDevelopment, Playable = true, DefaultFolder = "HP2_PS1", Hue = 150, Sat = 35 },
            new Game { Id = "hpqpc", Title = "Quidditch World Cup", Platform = "PC", Year = 2003, Developer = "EA UK", Status = Status.Planned, Experimental = true, DefaultFolder = "HPQ", Hue = 100, Sat = 45 },
        };

        public static Game Find(string id) => Games.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Not the original (launcher; owner feedback U3/U4, FB1119): the game whose front-end music the launcher plays.
        /// The PC, PS2 and PS1 versions of a title share it — the PC original's song (HP2: hgame.FEBook's
        /// sm_dia_Ambient02_01, HP3: HPPageMainMenu's hud_music), read from the PC game's data. With no game played yet:
        /// the first game in the grid whose data is located (normally Philosopher's Stone PC). Null: none.
        /// </summary>
        public static Game MusicGame(GameSettings s)
        {
            var last = Find(s?.LastPlayedGame);
            if (last == null) last = Games.FirstOrDefault(g => DataFound(g, s));
            if (last == null) return null;
            return Games.FirstOrDefault(g => g.IsPc && !g.Experimental && g.Title == last.Title && g.MenuSong != null) ?? (last.MenuSong != null ? last : null);
        }

        /// <summary>
        /// U1 (owner addition): the game whose title music plays inside <paramref name="id"/>'s launcher screens — the PC
        /// original of that title (PS1/PS2 versions use their PC title's music, U3); null when the title has none.
        /// </summary>
        public static Game MusicGameFor(string id)
        {
            var g = Find(id);
            if (g == null) return null;
            return Games.FirstOrDefault(x => x.IsPc && !x.Experimental && x.Title == g.Title && x.MenuSong != null) ?? (g.MenuSong != null ? g : null);
        }

        /// <summary>The last played game, or (none played yet) the default of <see cref="MusicGame"/>: the first game with data.</summary>
        public static Game MusicChoice(GameSettings s) => Find(s?.LastPlayedGame) ?? Games.FirstOrDefault(g => DataFound(g, s));

        /// <summary>An HP2/HP3 menu song's file (the install's Music folder), or null.</summary>
        public static string MusicFile(Game g, GameSettings s)
        {
            if (g?.MenuSong == null || g.Id == "hp1pc") return null;
            var root = DataLocation(g, s);
            if (root == null) return null;
            foreach (var dir in new[] { "Music", "music" })
            {
                string f = Path.Combine(root, dir, g.MenuSong);
                if (File.Exists(f)) return f;
            }
            return null;
        }

        public static string PlatformNameOf(string p) => p switch { "PC" => "PC CD-ROM", "PS2" => "PlayStation 2", "PS1" => "PlayStation", _ => p };

        public static string StatusText(Status s) => s switch { Status.Complete => "Complete", Status.Playable => "Playable", Status.InDevelopment => "In development", _ => "Planned" };

        /// <summary>Automation and tests (-nodata): every game counts as not located and saved paths are ignored.</summary>
        public static bool NoData;

        // ============================================================================================ data location

        /// <summary>Saved data folders ("id=path" lines, GameSettings.GameDataPaths).</summary>
        public static Dictionary<string, string> SavedPaths(GameSettings s)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (s == null || string.IsNullOrEmpty(s.GameDataPaths)) return d;
            foreach (var line in s.GameDataPaths.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return d;
        }

        public static string FormatPaths(Dictionary<string, string> d) => string.Join("\n", d.Where(kv => !string.IsNullOrEmpty(kv.Value)).Select(kv => kv.Key + "=" + kv.Value));

        /// <summary>Is this a usable data location for the game? PC: an install folder (HP1–HP3 have System\); consoles:
        /// a disc image file or a folder with files.</summary>
        public static bool ValidLocation(Game g, string path, out string why)
        {
            why = null;
            if (string.IsNullOrWhiteSpace(path)) { why = "Type the folder (or disc image) of your copy of the game."; return false; }
            path = path.Trim().Trim('"');
            if (g.IsPc)
            {
                if (!Directory.Exists(path)) { why = $"'{path}' is not a folder."; return false; }
                if (g.Id != "hpqpc" && !Directory.Exists(Path.Combine(path, "System"))) { why = $"'{path}' has no System folder: point at the folder the game was installed to."; return false; }
                // HP2: an install (Maps + System); the folder holding only the disc image does not count.
                if (g.Id == "hp2pc" && !GameContentSource.IsHp2Install(path)) { why = $"'{path}' has no Maps folder: point at the folder Chamber of Secrets was installed to."; return false; }
                return true;
            }
            if (File.Exists(path)) return true;
            // A folder counts only if it holds a disc image (.bin/.cue/.iso): work\HP1_PS1 (our extraction output) must not
            // shadow the real disc folder found further up.
            if (Directory.Exists(path) && Directory.EnumerateFiles(path).Any(f => f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))) return true;
            why = $"'{path}' is neither a disc image nor a folder with the disc image (.bin/.cue/.iso).";
            return false;
        }

        /// <summary>Where the game's data is (null = not located): saved path, else (HP1) GameContentSource's search, else a
        /// folder named <see cref="Game.DefaultFolder"/> found walking up from the program.</summary>
        public static string DataLocation(Game g, GameSettings s)
        {
            if (NoData || g == null) return null;
            if (SavedPaths(s).TryGetValue(g.Id, out var p) && ValidLocation(g, p, out _)) return p;
            if (g.Id == "hp1pc") return GameContentSource.FindHp1Root();
            if (g.Id == "hp2pc") return GameContentSource.FindHp2Root(); // -hp2, HPREMAKE_HP2, work\hp2\install, an HP2 install
            if (g.Id == "hp3pc") return GameContentSource.FindHp3Root(); // -hp3, HPREMAKE_HP3, an HP3 install
            for (var d = new DirectoryInfo(Application.dataPath); d != null; d = d.Parent)
            {
                string c = Path.Combine(d.FullName, g.DefaultFolder);
                if (ValidLocation(g, c, out _)) return c;
            }
            return null;
        }

        public static bool DataFound(Game g, GameSettings s) => DataLocation(g, s) != null;

        /// <summary>
        /// P1.2: the HP1 PS1 maps for our level select, in story order as far as known (new game = the Storyteller room,
        /// !0x25F70; its intro hands over to the castle hub by level change; the rest by chapter / designer number,
        /// HP1_PS1.md §5.1). All 54 level WADs run on the VM (P1.2 Hp1AllLevelsRun); doors change level in play.
        /// </summary>
        public static readonly (string map, string name, string group)[] Hp1Ps1Levels =
        {
            ("T1L1M007", "New game: the Storyteller room", "Story"),
            ("T1L1M001", "Castle hub (111)", "Chapter 1"),
            ("T1L1M002", "Rescue Hedwig (112)", "Chapter 1"),
            ("T1L1M003", "Broomstick training (113)", "Chapter 1"),
            ("T1L1M004", "Charms class (114)", "Chapter 1"),
            ("T1L1M005", "HP door (115)", "Chapter 1"),
            ("T1L1M006", "Crabbe and Goyle (116)", "Chapter 1"),
            ("T1L1M009", "Common room (119)", "Chapter 1"),
            ("T1L6M001", "Diagon Alley", "Diagon Alley"),
            ("T1L6M002", "Ollivander's", "Diagon Alley"),
            ("T1L7M001", "Gringotts", "Diagon Alley"),
            ("T1L2M001", "Castle grounds hub (121)", "Chapter 2"),
            ("T1L2M003", "Gargoyle (123)", "Chapter 2"),
            ("T1L2M004", "Hagrid's hut (124)", "Chapter 2"),
            ("T1L2M006", "Fire seeds (126)", "Chapter 2"),
            ("T1L3M001", "Dungeon hub (131)", "Chapter 3"),
            ("T1L3M002", "Four-room puzzle", "Chapter 3"),
            ("T1L3M003", "Trolls (133)", "Chapter 3"),
            ("T1L3M004", "DADA classroom (134)", "Chapter 3"),
            ("T1L4M001", "Upper castle hub (141)", "Chapter 4"),
            ("T1L4M005", "Fluffy", "Chapter 4"),
            ("T1L4M006", "Devil's Snare", "Chapter 4"),
            ("T1L4M008", "Chess and potions", "Chapter 4"),
            ("T1L4M003", "Voldemort", "Chapter 4"),
        };

        /// <summary>P1.2: HP2 PS1 maps that run on the VM (Hp2Layout).</summary>
        public static readonly (string map, string name, string group)[] Hp2Ps1Levels =
        {
            ("T1L1M007", "New game: the Storyteller room", "Story"),
            ("T1L4M001", "Lower castle hub", "Castle"),
        };

        /// <summary>Online co-op is offered for the HP1 and HP2 PC games.</summary>
        public static bool OnlinePlayable(Game g) => g != null && (g.Id == "hp1pc" || g.Id == "hp2pc" || g.Id == "hp3pc");

        /// <summary>
        /// Not the original (our level select): HP2 maps to start directly, in story order, with a short description and
        /// the story state they are entered in (Hp2Simulation.StoryTravelFor / StorySpellsFor). The whole story plays from
        /// Privet Drive to the credits (H2.13); FB1119 L66 (owner feedback): the "(partly ported)" labels were stale and the
        /// adventures after the Spongify challenge were missing.
        /// </summary>
        public static readonly (string map, string name, string group)[] Hp2Levels =
        {
            ("PrivetDr", "Privet Drive (cut scenes)", "Chapter 1"),
            ("FlyingFordCutScene", "The Flying Ford (cut scene)", "Chapter 1"),
            ("Adv1Willow", "The Whomping Willow", "Chapter 1"),
            ("Grounds_Night", "Hogwarts grounds at night", "Chapter 1"),
            ("Transition", "Day transition (house points)", "Hogwarts"),
            ("Entryhall_hub", "Entrance Hall", "Hogwarts"),
            ("Grandstaircase_hub", "Grand Staircase (Rictusempra lesson)", "Hogwarts"),
            ("Grounds_hub", "Hogwarts Grounds (gnomes, Fred and George)", "Hogwarts"),
            ("Ch1Rictusempra", "Rictusempra challenge", "Spell challenges"),
            ("Grandstaircase_hub@GSTATE050", "Grand Staircase (Skurge lesson)", "Hogwarts"),
            ("Ch2Skurge", "Skurge challenge", "Spell challenges"),
            ("Adv3DungeonQuest", "Dungeon ingredient quest", "Adventures"),
            // H2.13: the broom levels with a story state — loaded without one (GState None) the next hub is not screened and
            // every level-start scene of Grounds_hub plays at once, leaving Harry captured (as the original would)
            ("Quidditch_Intro@GSTATE035", "Quidditch lesson (Oliver Wood)", "Quidditch"),
            ("Quidditch@GSTATE040", "Quidditch match", "Quidditch"),
            ("Grounds_hub@GSTATE080", "Hogwarts Grounds (Diffindo lesson)", "Hogwarts"),
            ("Ch3Diffindo", "Diffindo challenge", "Spell challenges"),
            ("Adv4Greenhouse", "Greenhouse quest", "Adventures"),
            ("Adv6Goyle", "A bit of Goyle", "Adventures"),
            ("Adv7SlythComRoom", "Slytherin common room (as Goyle)", "Adventures"),
            ("Grandstaircase_hub@GSTATE130", "Grand Staircase (Spongify lesson)", "Hogwarts"),
            ("Ch4Spongify", "Spongify challenge", "Spell challenges"),
            ("Sepia_Hallway", "Tom Riddle's memory", "Adventures"),
            ("Ch7Gryffindor", "Gryffindor challenge (sneak down from the tower)", "Spell challenges"),
            ("Adv9Aragog", "Aragog's lair", "Adventures"),
            // H2.14: the gold-card challenge (from the Grand Staircase in GState170; its gallery shows the cards collected)
            ("Ch6WizardCard", "Wizard Card challenge (the gold cards and the card gallery)", "Spell challenges"),
            ("Adv11aCorridor", "The Chamber of Secrets (corridor)", "Adventures"),
            ("Adv11bSecrets", "The Chamber of Secrets (boulder chase)", "Adventures"),
            ("Adv12Chamber", "The Chamber of Secrets (Basilisk)", "Adventures"),
        };

        /// <summary>HP3 gameplay maps for direct launch in story order (the launcher's bookmarks order by it), including
        /// maps with incomplete gameplay: <see cref="Hp3State"/> says which (UI1).</summary>
        public static readonly (string map, string name, string group)[] Hp3Levels =
        {
            ("HP3_Adv1Express", "The Hogwarts Express", "Opening"),
            ("HP3_GroundsDada", "Defence Against the Dark Arts", "Opening"),
            ("HP3_Ch1CarpeRetractum", "Carpe Retractum Challenge", "Spell challenges"),
            ("HP3_Ch1CarpeRetractumB", "Carpe Retractum Challenge — Part B", "Spell challenges"),
            ("HP3_Ch2Draconifors", "Draconifors and Lapifors Challenge", "Spell challenges"),
            ("HP3_Ch2DraconiforsB", "Draconifors and Lapifors Challenge — Part B", "Spell challenges"),
            ("HP3_Ch3Glacius", "Glacius Challenge", "Spell challenges"),
            ("HP3_Ch3GlaciusB", "Glacius Challenge — Part B", "Spell challenges"),
            ("HP3_InsideHub", "Hogwarts Interior", "Hogwarts"),
            ("HP3_DungeonHUB", "Hogwarts Dungeons", "Hogwarts"),
            ("HP3_GroundsHub", "Hogwarts Grounds", "Hogwarts"),
            ("HP3_PortraitPassword_B", "Portrait Password B", "Portrait passages"),
            ("HP3_PortraitPassword_C", "Portrait Password C", "Portrait passages"),
            ("HP3_PortraitPassword_D", "Portrait Password D", "Portrait passages"),
            ("HP3_PortraitPassword_E", "Portrait Password E", "Portrait passages"),
            ("HP3_PortraitPassword_F", "Portrait Password F", "Portrait passages"),
            ("HP3_COMC", "Care of Magical Creatures", "Adventures"),
            ("HP3_Quidditch", "Quidditch", "Adventures"),
            ("HP3_Adv2ExpPatronum", "Expecto Patronum", "Adventures"),
            ("HP3_Adv3Library", "The Library", "Adventures"),
            ("HP3_BuckyExecuted", "Buckbeak's Execution", "Adventures"),
            ("HP3_Adv5Shack", "The Shrieking Shack", "Adventures"),
            ("HP3_WhompingWillow", "The Whomping Willow", "Adventures"),
            ("HP3_DementorBattle", "Dementor Battle", "Adventures"),
            ("HP3_Infirmary", "The Infirmary", "Adventures"),
            ("HP3_Adv6Paddock", "Buckbeak's Paddock", "Adventures"),
            ("HP3_DarkTower", "The Dark Tower", "Adventures"),
            ("HP3_FA1Ron", "Ron's Final Exam", "Final exams and ending"),
            ("HP3_FA2Hermione", "Hermione's Final Exam", "Final exams and ending"),
            ("HP3_FA3Harry", "Harry's Final Exam", "Final exams and ending"),
            ("HP3_Final", "Finale", "Final exams and ending"),
            ("HP3_BeanBonus", "Bean Bonus Room", "Extras"),
        };

        /// <summary>
        /// UI1 (owner 2026-12-02: list the HP3 levels that are becoming playable, label anything rough): how far each HP3 map
        /// plays in the remake, from the milestone evidence (docs/milestones/UI1.md §HP3 levels: H3.4/H3.5/H3.11, FB1126).
        /// All 32 maps load and run (work/logs/hp3_mapsmoke); a map not listed here is a preview: Harry walks around, its
        /// level scripts (puzzles, bosses, minigames) are not ported or not verified yet.
        /// </summary>
        public enum LevelState { Playable, Partly, Preview }

        static readonly Dictionary<string, (LevelState state, string note)> _hp3State = new Dictionary<string, (LevelState, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["HP3_Adv1Express"] = (LevelState.Playable, null),
            ["HP3_GroundsDada"] = (LevelState.Partly, "the first visit plays to the Carpe Retractum challenge; the visit after Quidditch (Lupin's scene) plays on to the Patronus lessons"),
            ["HP3_Ch1CarpeRetractum"] = (LevelState.Playable, "plays from the intro to Part B with all six shields; some cut scenes skipped"),
            ["HP3_Ch1CarpeRetractumB"] = (LevelState.Playable, "plays to the win, the bean bonus round and back to the castle; some cut scenes skipped"),
            ["HP3_InsideHub"] = (LevelState.Partly, "the first visit plays from Fred's task up the moving stairs to the shop, Peeves and out to the grounds; the visit after Care of Magical Creatures plays through Peeves' second fight to the transfiguration challenge; the visit after the library plays to the Glacius challenge; the visit after the night plays to the final exams; Fred and George's shop sells all its goods (the eight portrait passwords, chocolate frogs, cauldron cakes, pumpkin pasties, the six wizard cards, the final card behind the counter that opens the bonus room) and the student vendors sell their cards; the Monster Book game in the Charms classroom (five books, five cards) plays from the visit after the library; other visits not yet"),
            ["HP3_Ch2Draconifors"] = (LevelState.Playable, "map A plays from the intro through all seven parts to Part B with all six stars: the rabbit rooms, the garden well and tunnel, the Draconifors torches, the rotating bridge, the Spongify pad, the statue turntable and the three hammers"),
            ["HP3_Ch2DraconiforsB"] = (LevelState.Playable, "plays to the final star with all four stars: the rotating blocks, the bundimuns, the fountain rabbit, the imps, the ring puzzle, the dragon's torch and the Spongify pad; the win (all ten stars), the bean bonus round, the challenge chamber and on to Quidditch"),
            ["HP3_Ch3Glacius"] = (LevelState.Playable, "plays from Flitwick's intro through Part A with all six shields (the fire pits and their salamanders, the frozen fountain, the ice slides, the Spongify pads, the poxie swarm) and on through Part B to the win, the bean bonus round and the challenge chamber"),
            ["HP3_Ch3GlaciusB"] = (LevelState.Playable, "plays through both bridges, the imp arena and the frozen waterfall to all four shields; bring the six Part A shields to unlock the bonus round"),
            ["HP3_COMC"] = (LevelState.Playable, "the lesson plays: Buckbeak's tutorial flight through the rings, a loss flies again, the win goes back to the castle; later visits open the track menu: the five tracks fly by input, each won track opens the next and gives its card"),
            ["HP3_Quidditch"] = (LevelState.Playable, "the match is a cut scene in the original (the rain, the Dementors, Harry's fall); it plays to its end and on to Lupin"),
            ["HP3_Adv2ExpPatronum"] = (LevelState.Playable, "plays from Lupin's lesson: the Patronus practice at the Dementor machine, the boggart rooms (one, then two boggarts frozen together), the trap doors and the cellar's three boggarts, on to the library"),
            ["HP3_Adv3Library"] = (LevelState.Playable, "plays from Scabbers' disappearance: Harry's three flying-book battles, Ron's Carpe Retractum swings and the rope, Hermione's bookcase stairway, the padlocked door, the gargoyle's Lumos, the imps and the dragon that lights the torch, on to the book and back to the castle"),
            ["HP3_BuckyExecuted"] = (LevelState.Playable, "the story scene plays through to the Shrieking Shack"),
            ["HP3_Adv5Shack"] = (LevelState.Playable, "plays from the opening to the Whomping Willow: the charmed skeletons (Harry and Hermione cast together), the padlocks, the salamander pits, Hermione's dragon and its three torches, Harry's ice slide and Spongify shaft, room F's skeletons, the final block puzzle with Hermione, the last two skeleton waves and the meeting with Sirius and Lupin"),
            ["HP3_WhompingWillow"] = (LevelState.Playable, "the werewolf scene plays through to the lake"),
            ["HP3_DementorBattle"] = (LevelState.Playable, "both visits play: the Dementors at the lake (two waves) to the infirmary, and after the paddock the Dementors again to the tower"),
            ["HP3_Infirmary"] = (LevelState.Playable, "the time-turner scene plays through to the paddock"),
            ["HP3_Adv6Paddock"] = (LevelState.Playable, "plays from the gate to Buckbeak's flight: the see-saw and the Spongify pads, Hermione's dragon and its two torches, the imps, the roof jumps, the pixies, Hermione's rabbit through the tunnels to the mound, the roofs and Buckbeak's pen"),
            ["HP3_DarkTower"] = (LevelState.Playable, "Sirius' rescue scene plays through back to the castle"),
            ["HP3_FA1Ron"] = (LevelState.Playable, "plays from the opening to the score page and on to Hermione's exam: the turning platforms, the circling targets, the skeletons, the fire crabs, the jumping room's turning arms, the falling platforms, the Spongify pads and the imps; all five shields (the south gallery's by the ledges round the tower) win the exam"),
            ["HP3_Final"] = (LevelState.Playable, "the train home plays to the credits roll and back to the launcher; the story reaches it from the last day with the whole achievements list done (shields, the three minigames' cards, the portrait passwords)"),
            ["HP3_DungeonHUB"] = (LevelState.Partly, "walks and leads back to the castle; its two student vendors sell their cards; the visits' scenes not checked yet"),
            ["HP3_BeanBonus"] = (LevelState.Partly, "the wizard card bonus room the final card opens: the entry scene and all five cards (two on the floor, three over the middle from the Spongify pads' flights) play; the floor plate, the knights, the chests and the way out not checked yet"),
            ["HP3_GroundsHub"] = (LevelState.Partly, "the visits play their paths to the next lesson or challenge; the pixie battles at the well (five battles, five cards) play by input; the student vendors sell their cards; the last day's achievements page leads to the finale; some visits' side paths not yet"),
            ["HP3_FA3Harry"] = (LevelState.Playable, "plays from the opening to the score page with all five shields: the Glacius tutorial, the ice run's helix, the hall's salamanders, the tower's four floors (the imp waves, the fire crabs pushed off the floors, the poxies from the chests, the fire pits and their salamanders), the Spongify pads back up and on to the grounds"),
            ["HP3_FA2Hermione"] = (LevelState.Playable, "plays from the opening to the score page and on to Harry's exam: the rabbit's three mounds through the tunnels and the pit room, the Spongify pads over the trellises, the knights' platforms, the four Depulso plates, the Draconifors bird's timed race through the eight gates (the low arches, the moving and sliding walls, the two towers), the two optional torches (the fire taken again) and the last torch; all five shields win the exam"),
        };

        /// <summary>UI1: the play state of an HP3 map (Preview when the milestones have no gameplay evidence) and its short note.</summary>
        public static (LevelState state, string note) Hp3State(string map) =>
            map != null && _hp3State.TryGetValue(map, out var s) ? s : (LevelState.Preview, "loads and walks; its gameplay is not ported yet");

        // ============================================================================================ art

        /// <summary>The LauncherArt folder (null = none: every piece falls back).</summary>
        public static string ArtDir
        {
            get
            {
                if (_artDir != null) return _artDir.Length == 0 ? null : _artDir;
                _artDir = FindArtDir() ?? "";
                Debug.Log($"[Launcher] art folder: {(_artDir.Length > 0 ? _artDir : "none (procedural fallbacks)")}");
                return _artDir.Length == 0 ? null : _artDir;
            }
        }
        static string _artDir;

        static string FindArtDir()
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++)
                if (a[i].Equals("-launcherart", StringComparison.OrdinalIgnoreCase) && Directory.Exists(a[i + 1])) return a[i + 1];
            // Player: <exe folder>\LauncherArt. Editor: the project's LauncherArt, else work\launcher_art\final walking up.
            string exeDir = Path.GetDirectoryName(Application.dataPath);
            if (exeDir != null && Directory.Exists(Path.Combine(exeDir, "LauncherArt"))) return Path.Combine(exeDir, "LauncherArt");
            if (Application.isEditor)
                for (var d = new DirectoryInfo(Application.dataPath); d != null; d = d.Parent)
                {
                    string c = Path.Combine(d.FullName, "work", "launcher_art", "final");
                    if (Directory.Exists(c)) return c;
                }
            return null;
        }

        static readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A PNG of the art folder (relative path), cached; null when missing or unreadable.
        /// <paramref name="keyBlack"/>: an opaque black background becomes transparent and the image is trimmed.</summary>
        public static Texture2D Art(string relative, bool keyBlack = false)
        {
            if (_textures.TryGetValue(relative, out var t)) return t;
            t = null;
            string dir = ArtDir;
            string file = dir != null ? Path.Combine(dir, relative) : null;
            if (file != null && File.Exists(file))
            {
                try
                {
                    t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = relative };
                    if (!t.LoadImage(File.ReadAllBytes(file), false))
                    {
                        Debug.LogWarning($"[Launcher] {relative}: not an image Unity can decode (PNG or JPG; WebP and SVG are not): fallback used");
                        UnityEngine.Object.Destroy(t);
                        t = null;
                    }
                    else
                    {
                        if (keyBlack) t = KeyAndTrim(t);
                        t.filterMode = FilterMode.Trilinear;
                        t.anisoLevel = 4;
                        t.wrapMode = TextureWrapMode.Clamp;
                        t.Apply(true, true);
                    }
                }
                catch (Exception e) { Debug.LogWarning($"[Launcher] {relative}: {e.Message}"); t = null; }
            }
            _textures[relative] = t;
            return t;
        }

        /// <summary>Black background → alpha (as the prototype's key_black: a = (max(rgb) − 18)·1.8, colour un-multiplied),
        /// then cropped to the visible pixels. Images that already have transparency are only cropped.</summary>
        static Texture2D KeyAndTrim(Texture2D src)
        {
            var px = src.GetPixels32();
            int w = src.width, h = src.height;
            bool opaque = px[0].a == 255 && px[w - 1].a == 255 && px[px.Length - 1].a == 255 && px[px.Length - w].a == 255;
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    var c = px[i];
                    if (opaque)
                    {
                        int m = Math.Max(c.r, Math.Max(c.g, c.b));
                        int al = Mathf.Clamp(Mathf.RoundToInt((m - 18) * 1.8f), 0, 255);
                        float k = al > 0 ? 255f / al : 0f;
                        c = new Color32((byte)Mathf.Min(255, c.r * k), (byte)Mathf.Min(255, c.g * k), (byte)Mathf.Min(255, c.b * k), (byte)al);
                        px[i] = c;
                    }
                    if (c.a > 8) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                }
            if (x1 < 0) return src;
            int tw = x1 - x0 + 1, th = y1 - y0 + 1;
            var crop = new Color32[tw * th];
            for (int y = 0; y < th; y++) Array.Copy(px, (y + y0) * w + x0, crop, y * tw, tw);
            var t = new Texture2D(tw, th, TextureFormat.RGBA32, true) { name = src.name };
            t.SetPixels32(crop);
            UnityEngine.Object.Destroy(src);
            return t;
        }

        /// <summary>The game's tile (600×800, LauncherArt\&lt;id&gt;.png): screenshot, box band, cover inset and title.</summary>
        public static Texture2D Tile(Game g) => Art(g.Id + ".png");

        /// <summary>
        /// Not the original (U14, owner feedback FB1119 round 3): the game's box cover for its launcher screens. From the
        /// game's own data where there is one (a "*cover*.jpg/png" at the data location's top level, e.g. the HP1 PC
        /// install's harrypotter_cover.jpg; white or black margins trimmed), else LauncherArt\covers\&lt;id&gt;.jpg|png
        /// (copied from work\launcher_art, not in the repository), else null (the screen shows none).
        /// </summary>
        public static Texture2D Cover(Game g, GameSettings s)
        {
            if (g == null) return null;
            string dir = null;
            try
            {
                var loc = DataLocation(g, s);
                if (loc != null) dir = Directory.Exists(loc) ? loc : Path.GetDirectoryName(loc);
            }
            catch (Exception e) { Debug.LogWarning($"[Launcher] cover {g.Id}: {e.Message}"); }
            if (dir != null)
            {
                string key = "data-cover:" + dir;
                if (_textures.TryGetValue(key, out var cached)) { if (cached != null) return cached; }
                else
                {
                    Texture2D t = null;
                    try
                    {
                        var file = Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f).IndexOf("cover", StringComparison.OrdinalIgnoreCase) >= 0)
                                            .FirstOrDefault(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                                                                 || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
                        if (file != null)
                        {
                            t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "cover " + Path.GetFileName(file) };
                            if (t.LoadImage(File.ReadAllBytes(file), false)) { t = TrimMargins(t); t.filterMode = FilterMode.Trilinear; t.wrapMode = TextureWrapMode.Clamp; Debug.Log($"[Launcher] {g.Id} cover from the game data: {file} ({t.width}x{t.height})"); }
                            else { UnityEngine.Object.Destroy(t); t = null; }
                        }
                    }
                    catch (Exception e) { Debug.LogWarning($"[Launcher] cover {g.Id}: {e.Message}"); t = null; }
                    _textures[key] = t;
                    if (t != null) return t;
                }
            }
            return Art(Path.Combine("covers", g.Id + ".jpg")) ?? Art(Path.Combine("covers", g.Id + ".png"));
        }

        /// <summary>Crops uniform white or black margins (a scanned cover on a square canvas).</summary>
        static Texture2D TrimMargins(Texture2D src)
        {
            var px = src.GetPixels32();
            int w = src.width, h = src.height;
            bool Blank(Color32 c) => (c.r > 238 && c.g > 238 && c.b > 238) || (c.r < 12 && c.g < 12 && c.b < 12);
            bool RowBlank(int y) { for (int x = 0; x < w; x += 2) if (!Blank(px[y * w + x])) return false; return true; }
            bool ColBlank(int x, int y0, int y1) { for (int y = y0; y <= y1; y += 2) if (!Blank(px[y * w + x])) return false; return true; }
            int b = 0, t = h - 1;
            while (b < t && RowBlank(b)) b++;
            while (t > b && RowBlank(t)) t--;
            int l = 0, r = w - 1;
            while (l < r && ColBlank(l, b, t)) l++;
            while (r > l && ColBlank(r, b, t)) r--;
            int tw = r - l + 1, th = t - b + 1;
            if (tw == w && th == h || tw < w / 4 || th < h / 4) return src;
            var crop = new Color32[tw * th];
            for (int y = 0; y < th; y++) Array.Copy(px, (y + b) * w + l, crop, y * tw, tw);
            var o = new Texture2D(tw, th, TextureFormat.RGBA32, false) { name = src.name };
            o.SetPixels32(crop);
            o.Apply(false, false);
            UnityEngine.Object.Destroy(src);
            return o;
        }

        /// <summary>The Harry Potter logo (LauncherArt\logos\hp_logo.png; owner's pick: gold 2001–02).</summary>
        public static Texture2D Logo() => Art(Path.Combine("logos", "hp_logo.png"));

        /// <summary>The era's studio logos (file, who). The Electronic Arts 2000 logo is an SVG, which a Unity player cannot
        /// load: it is used when a rasterised ea_Electronic_Arts_2000.png sits beside it, else left out.</summary>
        public static readonly (string file, string name, bool key)[] Studios =
        {
            ("ea_EA_Games_Logo.png", "EA Games (2002–05)", false),
            ("wb_Warner_Bros_Inter_logo.png", "Warner Bros. Interactive Entertainment", false),
            ("kw_KnowWonder.png", "KnowWonder: HP1–HP3 PC", true),
            ("wh_WarthogGames_logo.png", "Warthog: HP1 PS2", true),
            ("ar_Argonaut_software.png", "Argonaut Games: HP1/HP2 PS1", true),
            ("ea_Electronic_Arts_2000.png", "Electronic Arts (2000): EA UK", false),
        };

        public static Texture2D Studio(string file, bool key) => Art(Path.Combine("logos", file), key);

        // ============================================================================================ procedural fallbacks

        static readonly Dictionary<string, Texture2D> _fallbacks = new Dictionary<string, Texture2D>();

        /// <summary>The prototype's placeholder cover: a painted night sky over a castle silhouette with lit windows, in the
        /// game's hue (the platform band and title are drawn as labels over it).</summary>
        public static Texture2D FallbackTile(Game g)
        {
            if (_fallbacks.TryGetValue(g.Id, out var t) && t != null) return t;
            const int W = 150, H = 200;
            var px = new Color32[W * H];
            float h = g.Hue / 360f, s = g.Sat / 100f;
            uint seed = (uint)(g.Id.Length * 97 + g.Id[2] * 31 + g.Id[g.Id.Length - 1]);
            float Rnd() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
            for (int y = 0; y < H; y++)
            {
                float v = 1f - (float)y / (H - 1); // texture rows go bottom-up: top = dark
                var c = Hsl(h, s, Mathf.Lerp(0.34f, 0.14f, v));
                for (int x = 0; x < W; x++) px[y * W + x] = c;
            }
            for (int i = 0; i < 40; i++)
            {
                int x = (int)(Rnd() * W), y = H - 1 - (int)(Rnd() * H * 0.55f);
                float a = Rnd();
                px[y * W + x] = Color32.Lerp(px[y * W + x], new Color32(255, 250, 230, 255), a);
            }
            var dark = Hsl(h, s, 0.07f);
            int baseY = (int)(H * 0.22f); // castle base (from the bottom)
            for (int i = 0; i <= 8; i++)
            {
                int cx = i * W / 8, top = baseY + (int)((Rnd() * 0.25f + 0.05f) * H);
                for (int x = cx; x < Math.Min(W, cx + W / 8); x++)
                {
                    float f = (x - cx) / (float)(W / 8);
                    int peak = top + (int)(H * 0.06f * (1f - Mathf.Abs(f - 0.5f) * 2f));
                    for (int y = 0; y < Math.Min(H, peak); y++) px[y * W + x] = dark;
                }
            }
            for (int y = 0; y < baseY; y++) for (int x = 0; x < W; x++) px[y * W + x] = dark;
            for (int i = 0; i < 14; i++)
            {
                int x = (int)(Rnd() * (W - 2)), y = baseY + (int)(Rnd() * H * 0.2f);
                for (int dy = 0; dy < 3; dy++) for (int dx = 0; dx < 2; dx++) if (y + dy < H) px[(y + dy) * W + x + dx] = new Color32(255, 214, 120, 230);
            }
            t = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "fallback " + g.Id, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            _fallbacks[g.Id] = t;
            return t;
        }

        static Texture2D _sky;

        /// <summary>The backdrop: a night gradient with a warm glow from below and a fixed star field (procedural, no files).</summary>
        public static Texture2D Sky()
        {
            if (_sky != null) return _sky;
            const int W = 960, H = 540;
            var px = new Color32[W * H];
            var c0 = new Color(0x3a / 255f, 0x2a / 255f, 0x1c / 255f);
            var c1 = new Color(0x16 / 255f, 0x21 / 255f, 0x3a / 255f);
            var c2 = new Color(0x0a / 255f, 0x0f / 255f, 0x19 / 255f);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    // Radial from below the bottom centre (the prototype's createRadialGradient).
                    float dx = (x - W * 0.5f) / H, dy = (y + H * 0.1f) / H;
                    float r = Mathf.Sqrt(dx * dx + dy * dy) / 1.2f;
                    var c = r < 0.35f ? Color.Lerp(c0, c1, r / 0.35f) : Color.Lerp(c1, c2, Mathf.Clamp01((r - 0.35f) / 0.65f));
                    px[y * W + x] = c;
                }
            var rnd = new System.Random(20011113);
            int stars = W * H / 3200;
            for (int i = 0; i < stars; i++)
            {
                int x = rnd.Next(W), y = rnd.Next(H);
                float b = (float)rnd.NextDouble() * 0.6f + 0.25f;
                var star = new Color(1f, 0.965f, 0.88f);
                px[y * W + x] = Color.Lerp(px[y * W + x], star, b);
                if (rnd.NextDouble() < 0.15)
                    foreach (var (ox, oy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int xx = Mathf.Clamp(x + ox, 0, W - 1), yy = Mathf.Clamp(y + oy, 0, H - 1);
                        px[yy * W + xx] = Color.Lerp(px[yy * W + xx], star, b * 0.35f);
                    }
            }
            _sky = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "launcher sky", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _sky.SetPixels32(px);
            _sky.Apply(false, true);
            return _sky;
        }

        static Color32 Hsl(float h, float s, float l)
        {
            float q = l < 0.5f ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            float T(float t) { t = (t % 1 + 1) % 1; return t < 1f / 6 ? p + (q - p) * 6 * t : t < 0.5f ? q : t < 2f / 3 ? p + (q - p) * (2f / 3 - t) * 6 : p; }
            return new Color(T(h + 1f / 3), T(h), T(h - 1f / 3));
        }
    }
}
