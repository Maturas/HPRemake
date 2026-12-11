using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>A save slot as the launcher's slot page shows it.</summary>
    public sealed class LauncherSlot
    {
        public int Index;
        public bool Used;
        /// <summary>"Slot 1" / the save's level.</summary>
        public string Title;
        /// <summary>Counts and the save time ("" for an empty slot).</summary>
        public string Detail = "";
        /// <summary>The slot's picture (HP1: the "SGS" bitmap of the save's level), null when none.</summary>
        public Texture2D Thumbnail;
        /// <summary>The picture's rows are stored top first (the original's bitmaps): shown flipped.</summary>
        public bool ThumbnailTopFirst;
        public DateTime SavedUtc;
    }

    /// <summary>A main-menu-only extra offered on the launcher's start screen.</summary>
    public sealed class LauncherExtra
    {
        public string Id, Title, Text;
        public bool Enabled = true;
    }

    /// <summary>
    /// **Not the original (U1, owner 2026-11-19: "the launcher replaces the legacy main menus"; docs/analysis/legacy-menus.md
    /// §7 and its migration plan):** the launcher's per-game start screen over the games' own save data and front-end
    /// code — slots (new game / continue / load), level replay (HP3 level bookmarks, the PS1 map select with its
    /// continues rule), the main-menu-only extras, and the title theming (logo, title art; the title music stays in
    /// GameUi.UpdateLauncherMusic). Every start goes through the original's own code where it is ported:
    /// • HP1 PC: FESlotPage.LoadSelectedSlot / CreateSelectedSlot (BookHost) — the selected slot, bNewGame, bInHubFlow and
    ///   story book 3 are set exactly as the book's slot page sets them; Quidditch and credits open the book on that page.
    /// • HP2 PC: the remake's slot page logic (Hp2MenuHost: the build has no retail slot code) — new game at Privet Drive
    ///   into a slot with the replace question, load a slot; credits extra.
    /// • HP3 PC: HPPageNewGame / HPPageLoadGame / HPPageLoadLevel semantics over our own slot records (HP3 has no saves
    ///   in the remake yet): a new game wipes the slot's bookmarks (StartNewGame deletes the 20 save ids slot*100+i) after
    ///   the overwrite question; every level start adds a bookmark; Continue starts the highest level reached
    ///   (FindHighestPlayedLevel); Replay starts a bookmarked level (COPYSAVEDGAME + LoadGame). Labelled: our bookmark is
    ///   the level's start, as the original's are (level-start saves).
    /// • HP1 / HP2 PS1: three "Game Save" slots holding the progress block (!0x82400, the memory-card save area) and the
    ///   levels reached, saved at every level entry (not the original: the memory card saves at checkpoint prompts);
    ///   map select replays a reached level after the original's question ("If you replay this level you will lose all
    ///   your continues. Continue anyway ?"; **uncertain**: the continues are taken as the lives word !0x82980, set to the
    ///   game-over Continue's 6).
    /// </summary>
    public sealed class LauncherGames
    {
        readonly GameApp _app;
        public LauncherGames(GameApp app) { _app = app; }

        /// <summary>Tests and logs: what the launcher started last ("new hp1pc 0", "load hp2pc 1", "replay hp3pc 0 HP3_Adv1Express" …).</summary>
        public readonly List<string> Log = new List<string>();

        public static bool IsPs1(string game) => game == "hp1ps1" || game == "hp2ps1";

        public static int SlotCount(string game) => IsPs1(game) ? 3 : SaveStore.Slots;

        /// <summary>Games with launcher slots (the others: level select only).</summary>
        public static bool HasSlots(string game) => game == "hp1pc" || game == "hp2pc" || game == "hp3pc" || IsPs1(game);

        /// <summary>Games whose slots offer a replay of reached levels (HP3 level bookmarks, the PS1 map select).</summary>
        public static bool HasReplay(string game) => game == "hp3pc" || IsPs1(game);

        // ============================================================================================ save folders

        /// <summary>The folder of a game's launcher saves (HP3 / PS1): the test override or -savedir, else persistentDataPath.</summary>
        string Dir(string game)
        {
            string root = _app.SaveDirOverride;
            if (root == null)
            {
                var a = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals("-savedir", StringComparison.OrdinalIgnoreCase)) root = a[i + 1];
            }
            return root != null ? Path.Combine(root, "launcher-" + game) : Path.Combine(Application.persistentDataPath, "saves-" + game);
        }

        [Serializable]
        public sealed class SlotRecord
        {
            /// <summary>Levels reached, in order (HP3: map names; PS1: WAD names).</summary>
            public List<string> Levels = new List<string>();
            /// <summary>The level to continue on.</summary>
            public string Current = "";
            public long SavedUtc;
            /// <summary>PS1: the progress block (PsxLevelFlow.Carry) at the last level entry.</summary>
            public byte[] Carry = Array.Empty<byte>();
        }

        string RecordPath(string game, int slot) => Path.Combine(Dir(game), $"slot{slot}.json");

        public SlotRecord ReadRecord(string game, int slot)
        {
            try
            {
                string p = RecordPath(game, slot);
                if (!File.Exists(p)) return null;
                var r = JsonUtility.FromJson<SlotRecord>(File.ReadAllText(p));
                return r != null && r.Levels.Count > 0 ? r : null;
            }
            catch (Exception e) { Debug.LogWarning($"[Launcher] {game} slot {slot}: {e.Message}"); return null; }
        }

        void WriteRecord(string game, int slot, SlotRecord r)
        {
            try
            {
                Directory.CreateDirectory(Dir(game));
                r.SavedUtc = DateTime.UtcNow.ToBinary();
                File.WriteAllText(RecordPath(game, slot), JsonUtility.ToJson(r));
            }
            catch (Exception e) { Debug.LogWarning($"[Launcher] {game} slot {slot}: {e.Message}"); }
        }

        /// <summary>HPPageNewGame.StartNewGame: the slot's saves are deleted (our record of its bookmarks).</summary>
        void WipeRecord(string game, int slot)
        {
            try { string p = RecordPath(game, slot); if (File.Exists(p)) File.Delete(p); }
            catch (Exception e) { Debug.LogWarning($"[Launcher] {game} slot {slot}: {e.Message}"); }
        }

        // ============================================================================================ slots

        public List<LauncherSlot> Slots(string game)
        {
            var l = new List<LauncherSlot>();
            int n = SlotCount(game);
            for (int i = 0; i < n; i++)
            {
                var s = new LauncherSlot { Index = i, Title = IsPs1(game) ? $"Game Save {i + 1}" : $"Slot {i + 1}" };
                if (game == "hp1pc")
                {
                    var h = _app.Saves.Read(i, true);
                    if (h != null)
                    {
                        string level = string.IsNullOrEmpty(h.Info.CurrentLevel) ? h.Map : h.Info.CurrentLevel;
                        s.Used = true;
                        s.SavedUtc = h.SavedUtc;
                        s.Title = $"Slot {i + 1} · {level}";
                        s.Detail = $"house points {h.Info.NumPoints} · beans {h.Info.NumBeans} · stars {h.Info.NumStars} · {h.SavedUtc.ToLocalTime():g}";
                        s.Thumbnail = _app.Book != null ? _app.Book.SlotThumbnail(level, h.Info.SavePointId) : null;
                        s.ThumbnailTopFirst = true;
                    }
                }
                else if (game == "hp2pc")
                {
                    var h = _app.Hp2Saves.Read(i, true);
                    if (h != null)
                    {
                        var st = GameSession.Hp2StateOf(h);
                        s.Used = true;
                        s.SavedUtc = h.SavedUtc;
                        s.Title = $"Slot {i + 1} · {st?.Map ?? h.Map}";
                        s.Detail = st != null
                            ? $"{st.CurrentGameState} · houses {st.HousePoints[0]}/{st.HousePoints[1]}/{st.HousePoints[2]}/{st.HousePoints[3]} · beans {st.Beans} · cards {st.BronzeCards}/{st.SilverCards}/{st.GoldCards} · {h.SavedUtc.ToLocalTime():g}"
                            : $"{h.SavedUtc.ToLocalTime():g}";
                    }
                }
                else
                {
                    var r = ReadRecord(game, i);
                    if (r != null)
                    {
                        s.Used = true;
                        s.SavedUtc = DateTime.FromBinary(r.SavedUtc);
                        s.Title = $"{s.Title} · {LevelName(game, r.Current)}";
                        s.Detail = $"{r.Levels.Count} level(s) reached · {s.SavedUtc.ToLocalTime():g}";
                    }
                }
                l.Add(s);
            }
            return l;
        }

        /// <summary>The most recently saved used slot (the launcher's Continue), -1 when none.</summary>
        public int LatestSlot(string game)
        {
            var used = Slots(game).Where(s => s.Used).OrderByDescending(s => s.SavedUtc).FirstOrDefault();
            return used?.Index ?? -1;
        }

        /// <summary>The original's replace / overwrite question for a used slot.</summary>
        public string ReplaceQuestion(string game) => game switch
        {
            "hp1pc" => _app.Book?.MenuText("select_game_05") ?? "Are you sure you want to replace this game?",
            "hp2pc" => "Are you sure you want to replace this game?",   // HPMenu.int Select_Game_0001
            "hp3pc" => "This slot already holds a game. Start a new game and erase it?",   // HPPageOverwrite (HP3 strings not read: our wording)
            _ => "Do you want to overwrite game ?",                    // PS1 ENGLISH.txt
        };

        /// <summary>The PS1 map select's question before a replay (ENGLISH.txt), null for other games.</summary>
        public string ReplayQuestion(string game) => IsPs1(game) ? "If you replay this level you will lose all your continues. Continue anyway ?" : null;

        /// <summary>Levels a used slot can replay (HP3 bookmarks / PS1 levels reached), in story order as reached.</summary>
        public List<(string map, string name)> Bookmarks(string game, int slot)
        {
            var r = HasReplay(game) ? ReadRecord(game, slot) : null;
            return r == null ? new List<(string, string)>() : r.Levels.Distinct(StringComparer.OrdinalIgnoreCase).Select(m => (m, LevelName(game, m))).ToList();
        }

        static string LevelName(string game, string map)
        {
            string key = (map ?? "").Replace(".WAD", "").Replace(".wad", "");
            var list = game == "hp3pc" ? LauncherCatalog.Hp3Levels : game == "hp1ps1" ? LauncherCatalog.Hp1Ps1Levels : game == "hp2ps1" ? LauncherCatalog.Hp2Ps1Levels : null;
            var hit = list?.FirstOrDefault(x => string.Equals(x.map, key, StringComparison.OrdinalIgnoreCase)) ?? default;
            return hit.map != null ? $"{hit.name} ({key})" : key;
        }

        // ============================================================================================ starts

        /// <summary>New game into <paramref name="slot"/> (the replace question was asked by the launcher for a used slot).</summary>
        public void NewGame(string game, int slot, int players)
        {
            Log.Add($"new {game} {slot}");
            Played(game);
            switch (game)
            {
                case "hp1pc":
                    _app.PrepareLauncherStart(players);
                    // Online host: the guests wait while the host's book plays story book 3 (LobbyStateMessage.HostInBook).
                    if (_app.Lobby.IsHost) _app.Lobby.SetHostInBook(true);
                    _app.Book.NewGameFromLauncher(slot);
                    break;
                case "hp2pc":
                    _app.StartHp2Level(Hp2MenuHost.NewGameMap, players, true, slot);
                    break;
                case "hp3pc":
                    WipeRecord(game, slot);   // HPPageNewGame.StartNewGame: DELETESAVEDGAME slot*100+i, i < 20
                    StartHp3(slot, LauncherCatalog.Hp3Levels[0].map, players);   // FirstLevel = HP3_Adv1Express
                    break;
                default:
                    WipeRecord(game, slot);
                    StartPs1(game, slot, "T1L1M007", null, false);
                    break;
            }
        }

        /// <summary>Continue / Load: the slot's game. False when the slot is empty.</summary>
        public bool LoadSlot(string game, int slot, int players)
        {
            Log.Add($"load {game} {slot}");
            switch (game)
            {
                case "hp1pc":
                    if (_app.Saves.Read(slot, true) == null) return false;
                    Played(game);
                    _app.PrepareLauncherStart(players);
                    return _app.Book.LoadSlotFromLauncher(slot);
                case "hp2pc":
                    Played(game);
                    return _app.LoadHp2Slot(slot, players);
                case "hp3pc":
                {
                    var r = ReadRecord(game, slot);
                    if (r == null) return false;
                    Played(game);
                    StartHp3(slot, string.IsNullOrEmpty(r.Current) ? r.Levels.Last() : r.Current, players);
                    return true;
                }
                default:
                {
                    var r = ReadRecord(game, slot);
                    if (r == null) return false;
                    Played(game);
                    StartPs1(game, slot, r.Current, r.Carry, false);
                    return true;
                }
            }
        }

        /// <summary>Replay a reached level of a slot (HP3 HPPageLoadLevel; PS1 map select, after its continues question).</summary>
        public bool Replay(string game, int slot, string map, int players)
        {
            Log.Add($"replay {game} {slot} {map}");
            var r = ReadRecord(game, slot);
            if (r == null || !r.Levels.Contains(map, StringComparer.OrdinalIgnoreCase)) return false;
            Played(game);
            if (game == "hp3pc") { StartHp3(slot, map, players, replay: true); return true; }
            StartPs1(game, slot, map, r.Carry, true);
            return true;
        }

        void Played(string game) => SettingsService.Instance?.Set(x => x.LastPlayedGame = game);

        void StartHp3(int slot, string map, int players, bool replay = false)
        {
            _app.StartHp3Level(map, players, slot);
            var session = _app.Session;
            if (session?.Hp3Sim == null) return;
            Hp3Slot = slot;
            if (replay)
            {
                session.Saves = new SaveStore(Path.Combine(session.Saves.Directory, "replay"));
                return;
            }

            void Bookmark(string entered)
            {
                if (session != _app.Session || session.Hp3Sim == null) return;
                var r = ReadRecord("hp3pc", slot) ?? new SlotRecord();
                if (!r.Levels.Contains(entered, StringComparer.OrdinalIgnoreCase)) r.Levels.Add(entered);
                r.Current = entered;
                WriteRecord("hp3pc", slot, r);
            }

            Bookmark(session.Options.Map);
            session.LevelChanged += Bookmark;
        }

        /// <summary>The HP3 slot of the running game (-1: none).</summary>
        public int Hp3Slot { get; private set; } = -1;

        // ------------------------------------------------------------------------------------------ PS1

        (string game, int slot, byte[] carry, bool replay)? _ps1Pending;
        /// <summary>The PS1 slot of the running game (-1: none, e.g. our level select).</summary>
        public int Ps1Slot { get; private set; } = -1;

        void StartPs1(string game, int slot, string wad, byte[] carry, bool replay)
        {
            string map = (wad ?? "T1L1M007").Replace(".WAD", "").Replace(".wad", "");
            _ps1Pending = (game, slot, carry != null && carry.Length > 0 ? carry : null, replay);
            _app.StartPs1Level(map, game);
        }

        /// <summary>GameApp.StartPs1Level: hooks the launcher's slot, game-over and front-end handling onto a new PS1 level.</summary>
        public void Ps1Started(HPRemake.Psx.PsxScene scene)
        {
            if (scene == null) return;
            var p = _ps1Pending;
            _ps1Pending = null;
            string game = p?.game ?? (scene.Game == global::Psx.Formats.Strat.PsxGame.HP2 ? "hp2ps1" : "hp1ps1");
            Ps1Slot = p?.slot ?? -1;
            if (p?.carry != null)
            {
                var c = (byte[])p.Value.carry.Clone();
                // PS1 map select (**uncertain** rule): "you will lose all your continues" — the lives word (!0x82980,
                // 12-bit fraction, PsxLevelFlow) is set to the 6 the game-over Continue grants.
                if (p.Value.replay) WriteLives(c, 0x6000);
                scene.StartCarry = c;
            }
            int slot = Ps1Slot;
            scene.LevelEntered = s =>
            {
                if (slot < 0 || s.Vm == null) return;
                var r = ReadRecord(game, slot) ?? new SlotRecord();
                string wad = s.WadName;
                if (!r.Levels.Contains(wad, StringComparer.OrdinalIgnoreCase)) r.Levels.Add(wad);
                r.Current = wad;
                r.Carry = global::Psx.Vm.PsxLevelFlow.Carry(s.Vm);
                WriteRecord(game, slot, r);
            };
            // Op 0x201 n == 1 (HP2: the front end after the last chapter / request 6): the launcher's start screen.
            scene.FrontEndRequested = () => { Log.Add($"front end {game}"); _app.LeaveLevelForLauncher(); };
            // Game over (GAMEOVER.IMG: Continue / Quit): our page asks; Quit → the launcher.
            scene.GameOverRequested = () =>
            {
                Log.Add($"game over {game}");
                _app.Ui.ShowPsxGameOver(() => { scene.ContinueAfterGameOver(); _app.Ui.CloseMenu(); }, () => _app.LeaveLevelForLauncher());
                return true;
            };
        }

        static void WriteLives(byte[] carry, int value)
        {
            int off = (int)(0x80082980 - global::Psx.Vm.PsxLevelFlow.CarryAddr);
            if (off < 0 || off + 4 > carry.Length) return;
            BitConverter.GetBytes(value).CopyTo(carry, off);
        }

        // ============================================================================================ extras

        const string NotYet = "Not available yet";

        public List<LauncherExtra> Extras(string game)
        {
            var l = new List<LauncherExtra>();
            switch (game)
            {
                case "hp1pc":
                {
                    int u = HP.Game.HP1.Quidditch.QuidLeague.Default.Unlocked;
                    l.Add(new LauncherExtra { Id = "quidditch", Title = "Quidditch",
                        // UI2 (owner 2026-12-10: no over-explaining labels): a word only where the state limits the page
                        // (the book's Quidditch page: practice, then the league as the story unlocks them).
                        Text = u > 1 ? null : u > 0 ? "Practice only" : "Locked" });
                    l.Add(new LauncherExtra { Id = "credits", Title = "Credits" });   // the book's FECreditsPage
                    break;
                }
                case "hp2pc":
                    // The experimental PvP duel (H2.11) is no extra any more (owner feedback 2026-11-19 (1)): the Local co-op start
                    // screen has its tile (GameUi.LauncherStart, BuildGameStart) and the online lobby its PvP mode.
                    l.Add(new LauncherExtra { Id = "credits", Title = "Credits" });   // the book's FECreditsPage
                    break;
                // UI2: the disabled extras say only "Not available yet". Why: HP3's credits page (HPPageCredits) is not
                // ported; the PS1 front ends (Quidditch Cup, the wizard-card gallery, Duelling, Quidditch league and
                // training) are not reverse engineered; the PS1 credits are native code.
                case "hp3pc":
                    l.Add(new LauncherExtra { Id = "credits", Title = "Credits", Text = NotYet, Enabled = false });
                    break;
                case "hp1ps1":
                    l.Add(new LauncherExtra { Id = "quidditchcup", Title = "Quidditch Cup", Text = NotYet, Enabled = false });
                    l.Add(new LauncherExtra { Id = "gallery", Title = "Gallery", Text = NotYet, Enabled = false });
                    l.Add(new LauncherExtra { Id = "credits", Title = "Credits", Text = NotYet, Enabled = false });
                    break;
                case "hp2ps1":
                    l.Add(new LauncherExtra { Id = "duelling", Title = "Duelling", Text = NotYet, Enabled = false });
                    l.Add(new LauncherExtra { Id = "quidditch", Title = "Quidditch", Text = NotYet, Enabled = false });
                    l.Add(new LauncherExtra { Id = "credits", Title = "Credits", Text = NotYet, Enabled = false });
                    break;
            }
            return l;
        }

        public void RunExtra(string game, string id, int players)
        {
            Log.Add($"extra {game} {id}");
            if (game == "hp1pc")
            {
                _app.PrepareLauncherStart(players);
                _app.Book.OpenExtraFromLauncher(id == "quidditch" ? "QUIDMATCH" : "CREDITSPAGE");
            }
            else if (game == "hp2pc" && id == "credits")
            {
                _app.Ui.CloseMenu();
                if (_app.Hp2Menu == null || !_app.Hp2Menu.OpenCreditsFromLauncher(players)) _app.ReturnToLauncher(game);
            }
        }

        // ============================================================================================ theming

        /// <summary>The game whose data (logo, title art) a tile uses: the PC original of the title (PS1/PS2 versions too).</summary>
        static string PcOf(string game) => game switch { "hp1ps1" or "hp1ps2" or "hp1pc" => "hp1pc", "hp2ps1" or "hp2ps2" or "hp2pc" => "hp2pc", "hp3ps2" or "hp3pc" => "hp3pc", _ => null };

        static GameContentSource SourceOf(string pc) => pc == "hp1pc" ? GameContentSource.Shared : pc == "hp2pc" ? GameContentSource.SharedHp2 : pc == "hp3pc" ? GameContentSource.SharedHp3 : null;

        /// <summary>
        /// The game's logo from its own data, as pieces drawn side by side (top rows first): HP1 MenuArt.Logo1 + Logo2
        /// (FEBook.Paint, masked), HP2 MenuArt.cosLogo1 + cosLogo2, HP3 HP3_Menu.A_FrontEnd.Int (HPPageFrontend's English
        /// imgLogo). PS1: the PC title's logo (not the original: the disc's title IMGs are not decoded by the remake).
        /// Empty when the data is not there.
        /// </summary>
        public List<Texture2D> Logo(string game)
        {
            string pc = PcOf(game);
            if (pc == "hp1pc") { var t = Hp1TitleLogo(); return t != null ? new List<Texture2D> { t } : new List<Texture2D>(); }
            string[] names = pc == "hp2pc" ? new[] { "MenuArt.cosLogo1", "MenuArt.cosLogo2" }
                           : pc == "hp3pc" ? new[] { "HP3_Menu.A_FrontEnd.Int" } : null;
            return Textures(pc, names, pc == "hp3pc" ? (bool?)null : true);
        }

        Texture2D _hp1Logo;

        /// <summary>
        /// HP1's title as FEBook.Paint draws it: the "Harry Potter" lettering is part of the CloudBackground tiles
        /// (MenuArt.MoonTitle1–6) and MenuArt.Logo1/Logo2 (masked) add "and the Philosopher's Stone" at (74, 243) and
        /// (330, 243). The page is composed at 640×480 and the lettering's rectangle (0..640 × 50..375, U12) cut out with soft
        /// edges (rows top first, as the other data images).
        /// </summary>
        Texture2D Hp1TitleLogo()
        {
            if (_hp1Logo != null) return _hp1Logo;
            var src = GameContentSource.Shared;
            if (src == null || LauncherCatalog.NoData) return null;
            // U12 (owner feedback FB1119 round 3): the lettering's gold reaches up to row 88 and spans columns 29..603, rows
            // ..345 (measured on MoonTitle1-6 + Logo1/2): the old cut at row 95 with a 28 px fade cropped its top. Now
            // 0..640 x 50..375 with a 22 px fade, every edge of the fade outside the lettering.
            const int W = 640, H = 480, X0 = 0, Y0 = 50, CW = 640, CH = 325;
            const float Fade = 22f;
            var page = new byte[W * H * 4];
            bool Blit(string name, int x, int y, bool masked)
            {
                DecodedTexture d;
                try { d = src.Textures.DecodeAsync(name).Result; } catch (Exception e) { Debug.LogWarning($"[Launcher] {name}: {e.Message}"); return false; }
                if (d?.MipsRgba == null || d.MipsRgba.Length == 0) return false;
                var px = d.MipsRgba[0];
                int w = d.MipWidths != null ? d.MipWidths[0] : d.Width, h = d.MipHeights != null ? d.MipHeights[0] : d.Height;
                var idx = masked && d.MipsIndices != null && d.MipsIndices.Length > 0 ? d.MipsIndices[0] : null;
                for (int yy = 0; yy < h; yy++)
                {
                    int py = y + yy;
                    if (py < 0 || py >= H) continue;
                    for (int xx = 0; xx < w; xx++)
                    {
                        int pxx = x + xx;
                        if (pxx < 0 || pxx >= W) continue;
                        int s = yy * w + xx;
                        if (idx != null && idx[s] == 0) continue;
                        Array.Copy(px, s * 4, page, (py * W + pxx) * 4, 4);
                    }
                }
                return true;
            }
            for (int i = 0; i < 6; i++) if (!Blit("MenuArt.MoonTitle" + (i + 1), (i % 3) * 256, (i / 3) * 256, false)) return null;
            if (!Blit("MenuArt.Logo1", 74, 243, true) || !Blit("MenuArt.Logo2", 330, 243, true)) return null;
            var crop = new Color32[CW * CH];
            for (int y = 0; y < CH; y++)
                for (int x = 0; x < CW; x++)
                {
                    int s = ((Y0 + y) * W + X0 + x) * 4;
                    // Soft edges: Fade px on every side.
                    float e = Mathf.Min(Mathf.Min(x, CW - 1 - x), Mathf.Min(y, CH - 1 - y)) / Fade;
                    crop[y * CW + x] = new Color32(page[s], page[s + 1], page[s + 2], (byte)(255 * Mathf.Clamp01(e)));
                }
            _hp1Logo = new Texture2D(CW, CH, TextureFormat.RGBA32, false) { name = "HP1 title (FEBook CloudBackground + Logo1/2)", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _hp1Logo.SetPixels32(crop);
            _hp1Logo.Apply(false, false);
            Debug.Log("[Launcher] hp1pc logo composed from MoonTitle1-6 + Logo1/2");
            return _hp1Logo;
        }

        readonly Dictionary<string, List<Texture2D>> _art = new Dictionary<string, List<Texture2D>>();

        List<Texture2D> Textures(string pc, string[] names, bool? masked)
        {
            var l = new List<Texture2D>();
            if (names == null || LauncherCatalog.NoData) return l;
            string key = pc + ":" + string.Join(",", names);
            // The content source may release its Unity objects (a session's end, tests): a destroyed texture is fetched again.
            if (_art.TryGetValue(key, out var cached) && cached.All(t => t != null)) return cached;
            var src = SourceOf(pc);
            if (src == null) return l;
            foreach (var n in names)
            {
                try
                {
                    var a = src.Textures.Get(n, masked);
                    if (a?.Texture == null) { l.Clear(); break; }
                    l.Add(a.Texture);
                }
                catch (Exception e) { Debug.LogWarning($"[Launcher] {n}: {e.Message}"); l.Clear(); break; }
            }
            Debug.Log($"[Launcher] {pc} art {string.Join(",", names)}: {(l.Count > 0 ? string.Join(" ", l.Select(t => $"{t.width}x{t.height}")) : "not found")}");
            _art[key] = l;
            return l;
        }

        // ============================================================================================ intro logos

        readonly HashSet<string> _introsShown = new HashSet<string>();

        /// <summary>
        /// "Show intro logos" (off by default): the first time a game's start screen opens in this run, its intro logos
        /// play, then <paramref name="done"/>. HP1 PC: the book's splash screens (EA logo, legal). Others: none yet (HP3's
        /// .bik logo movies and the PS1 EA.STR are not wired). True when something plays.
        /// </summary>
        public bool PlayIntro(string game, Action done)
        {
            if (SettingsService.Instance == null || !SettingsService.Instance.Current.ShowIntroLogos || !_introsShown.Add(game)) return false;
            if (game != "hp1pc" || GameContentSource.Shared == null || _app.Book == null) return false;
            Log.Add("intro " + game);
            _app.Ui.CloseMenu();
            _app.Book.PlaySplashFromLauncher(done);
            return true;
        }
    }
}
