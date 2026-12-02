using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP2;
using HP.Game.HP2.FrontEnd;
using HP.Game.HP2.hgame;
using HP.Sim;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using Canvas = HP.Game.HP1.Engine.Canvas;
using UColor = HP.Game.HP1.Core.Object.Color;

namespace HPRemake.Game
{
    /// <summary>
    /// The book's other pages (H2 "UI and saves", agent hp2ui): hand ports of hgame.FEInputPage, FEFolioPage, FEMapPage,
    /// FEQuidPage, FEDuelPage, FEChallengesPage, FEHousepointsPage and FECreditsPage (+ HPCreditsControl) — their
    /// controls' places, art, fonts, colours and strings as Created / PreSwitchPage / Paint / AfterPaint set them; the data
    /// side is HP.Game.HP2.FrontEnd (Hp2FrontEnd, Hp2MapPage, Hp2FolioPage). Plus the remake's slot page (labelled).
    ///
    /// Not the original (labelled):
    /// • FEInputPage: the key rows show and rebind our keyboard bindings (GameplayControls, as the HP1 book's options
    ///   page); rows without a remake action (Drink Potion, Open Map, Skip CutScene, Quidditch Action, Cycle Spell) show
    ///   "—". Mouse sensitivity is our look sensitivity on HP2's scale (HP2's MouseSensitivity 4 = our 1.0); Invert Mouse is
    ///   our InvertLook; Auto Center Camera, Auto Jump, Auto Drink Potion and Invert Broom set player 1's Harry
    ///   (bAutoCenterCamera, bAutoJump, bAutoQuaff, bInvertBroomPitch) as the original's checkboxes do, without the ini
    ///   write. Difficulty is debug-only in the original and not shown.
    /// • FEQuidPage / FEDuelPage: opened from the in-game page, as in the original, their boxes start nothing (the
    ///   original starts a match / duel only when the page was reached from elsewhere — Oliver, the duelling vendor).
    ///   H2.12: the Quidditch board (hgame.QuidditchKiosk) opens the Quidditch page on its own; its boxes start matches.
    /// • FEFolioPage: the card description is drawn as HPHud.DrawCutStyleText (centred when it fits, else wrapped at the
    ///   page's clip; **uncertain** font fallback); the layered large cards (bIsLayered, Canvas wider than the page) are
    ///   not drawn in layers — the page is always 640 wide here, where the original draws textureBig too.
    /// • FECreditsPage: reached from the main page's remake list (the original: the in-game page in debug mode only);
    ///   the scroll runs on real time (the original: Level.TimeSeconds); black behind it (the original: the game).
    /// • The slot page ("Select a Game", Select_Game_* strings of HPMenu.int; no code or art in this build): six slots in
    ///   HP2's own save folder, each with its level, house points, beans and cards from the save's game state.
    /// </summary>
    public sealed partial class Hp2MenuHost
    {
        /// <summary>
        /// A texture/font reference of the book. The pages load HP2_Menu art as "HP2_Menu.icon.X" (FEQuidPage crests,
        /// HPMessageBox) and "HP2_Menu.Hud.X" (FEFolioPage); in this build's HP2_Menu.utx every such texture is in the group
        /// "Icons" (export table: 245 objects in Icons), so these are looked up there. **Uncertain** how the original's
        /// DynamicLoadObject resolved the other group names (by object name in the package, presumably).
        /// </summary>
        static ObjRef R(string path)
        {
            if (path != null && path.StartsWith("HP2_Menu.", StringComparison.OrdinalIgnoreCase))
            {
                int dot = path.IndexOf('.', 9);
                if (dot > 0 && !path.Substring(9, dot - 9).Equals("Icons", StringComparison.OrdinalIgnoreCase)) path = "HP2_Menu.Icons." + path.Substring(dot + 1);
            }
            return new ObjRef(path);
        }

        readonly List<Btn> _pageButtons = new List<Btn>();
        readonly Hp2MapPage _map = new Hp2MapPage();
        readonly Hp2FolioPage _folio = new Hp2FolioPage();
        float _pageOpenedAt;
        bool _slotsLoad;
        const string CreditsFont2 = "UWindowFonts.Tahoma20", CreditsFont3 = "UWindowFonts.TahomaB20";

        /// <summary>Player 1's Harry in the running game (null on the main page's pages).</summary>
        harry H => (_session?.Sim as Hp2Simulation)?.Host.PawnOf(0) as harry;

        static readonly UColor TitleMagenta = new UColor { R = 215, G = 0, B = 215, A = 255 }, Black = new UColor { R = 0, G = 0, B = 0, A = 255 },
                               WhiteC = new UColor { R = 255, G = 255, B = 255, A = 255 }, Yellow = new UColor { R = 255, G = 255, B = 0, A = 255 },
                               QuidLabel = new UColor { R = 215, G = 100, B = 215, A = 255 }, OffWhite = new UColor { R = 206, G = 200, B = 190, A = 255 };

        // ------------------------------------------------------------------------------------------ page switch

        /// <summary>FEBook.ChangePage → curPage.PreSwitchPage (+ ShowWindow): the page's controls and data.</summary>
        void PreSwitchPage(Page p)
        {
            _pageButtons.Clear();
            _pageOpenedAt = Time.unscaledTime;
            switch (p)
            {
                case Page.HousePoints: BuildHousePoints(); break;
                case Page.Challenges: BuildChallenges(); break;
                case Page.Duel: BuildDuel(); break;
                case Page.Quidditch: BuildQuid(); break;
                case Page.Folio: _folio.Open(H); BuildFolio(); break;
                case Page.Map: _map.Open(H); BuildMap(); break;
                case Page.Input: BuildInput(); break;
                case Page.Slots: BuildSlots(); break;
            }
        }

        /// <summary>baseFEPage.CreateBackPageButton (582, 422 by default): HP2MenuBackToGame, wet rollover, "Go back to previous screen".</summary>
        void AddBack(float x = 582, float y = 422)
        {
            // baseFEPage.PreSwitchPage → SetBackPageToolTip: "Resume Game" when there is no previous page.
            _pageButtons.Add(new Btn { Id = "back", X = x, Y = y, W = 48, H = 48, Up = "HP2_Menu.Icons.HP2MenuBackToGame", Ro = "HP2_Menu.Icons.HP2MenuBackToGameWet",
                                       TipKey = _prevPage == Page.None ? "Main_Menu_0010" : "Shared_Menu_0002", ClickSound = Click5, RoSound = Rollover4 });
        }

        /// <summary>baseFEPage.CreateTitleButton: a label (WinWidth/2 − 200, 40, 400×30), font 4, 215/0/215, centred, shadowed.</summary>
        void AddTitle(string text, float x = 320 - 200, float y = 40)
            => _pageButtons.Add(new Btn { Id = "title", X = x, Y = y, W = 400, H = 30, Text = text, TextColor = TitleMagenta, Align = 1, Shadow = true, Label = true });

        Btn TextControl(string id, float x, float y, float w, float h, string text, UColor color, int align, bool label, bool shadow = true)
        {
            var b = new Btn { Id = id, X = x, Y = y, W = w, H = h, Text = text, TextColor = color, Align = align, Shadow = shadow, Label = label };
            _pageButtons.Add(b);
            return b;
        }

        // --- FEHousepointsPage ---------------------------------------------------------------------------------------

        void BuildHousePoints()
        {
            AddBack();
            AddTitle(Loc("Report_Card_0004") ?? "House Points");
            (string id, float x, float y, string tex, string tip)[] crests =
            {
                ("gryffindor", 152, 110, "HP2_Menu.Icons.HP2GriffindorCrest", "InGameMenu_0009"),
                ("hufflepuff", 152, 252, "HP2_Menu.Icons.HP2HufflepuffCrest", "InGameMenu_0010"),
                ("ravenclaw", 428, 110, "HP2_Menu.Icons.HP2RavenclawCrest", "InGameMenu_0011"),
                ("slytherin", 428, 252, "HP2_Menu.Icons.HP2SlytherinCrest", "InGameMenu_0012"),
            };
            foreach (var (id, x, y, tex, tip) in crests) _pageButtons.Add(new Btn { Id = id, X = x, Y = y, W = 70, H = 98, Up = tex, TipKey = tip });
        }

        /// <summary>The four houses' points as the page shows them (tests).</summary>
        public int[] HousePointsShown { get; private set; } = new int[4];

        // --- FEChallengesPage ----------------------------------------------------------------------------------------

        void BuildChallenges()
        {
            AddBack();
            AddTitle(Loc("Report_Card_0008") ?? "Challenges");
            var rows = Hp2FrontEnd.Challenges(H, out bool any);
            // NoneWonLabel (WinWidth/2 − 200, 100, 400×30), font 4, white, centred, shadowed; hidden once one is won.
            if (!any) TextControl("nonewon", 120, 100, 400, 30, Loc("Main_Menu_0011") ?? "No Challenges Have Been Won", WhiteC, 1, true);
            string[] names = { "Maps_0006", "Maps_0008", "Maps_0011", "Maps_0001" };
            for (int i = 0; i < 4; i++)
            {
                if (!rows[i].Shown) continue;   // UpdateButtonProps: hidden without a high score
                TextControl("challenge" + i, 100, 100 + i * 26, 200, 20, Loc(names[i]) ?? names[i], WhiteC, 0, false);
                TextControl("score" + i, 440, 100 + i * 26, 200, 20, rows[i].HighScore + " / " + rows[i].MaxScore, WhiteC, 0, false);
            }
        }

        // --- FEDuelPage ----------------------------------------------------------------------------------------------

        static readonly string[] DuelNameIds = { "PC_Snp_DuelComments_03", "PC_Snp_DuelComments_09", "PC_Snp_DuelComments_11", "PC_Snp_DuelComments_07",
            "PC_Snp_DuelComments_15", "PC_Snp_DuelComments_16", "PC_Snp_DuelComments_20", "PC_Snp_DuelComments_23", "PC_Snp_DuelComments_26",
            "PC_Snp_DuelComments_27", "PC_Her_Trans2Goyle_21" };
        static readonly string[] DuelNamesEnglish = { "Peter", "Emily", "Rachel", "Andrew", "Bridget", "Stewart", "Roy", "Heather", "Rebecca", "Edward", "Harry" };

        /// <summary>FEDuelPage.GetLocalDuelName: the HPDialog line without its leading [emotion] tag; English when missing.</summary>
        string DuelName(int i)
        {
            string s = _backend?.Localize("All", DuelNameIds[i], "HPDialog") ?? "";
            if (s.StartsWith("[")) { int j = s.IndexOf(']'); if (j != -1) s = s.Substring(j + 1); }
            if (s.Length == 0 || s.StartsWith("<?")) s = DuelNamesEnglish[i];
            return s;
        }

        void BuildDuel()
        {
            AddBack();
            AddTitle(Loc("InGameMenu_0041") ?? "Wizard Duelling");
            var rows = Hp2FrontEnd.DuelRanking(H, out int harryRow);
            for (int i = 0; i < 10; i++)
            {
                var b = TextControl("rank" + i, 320 - 90, 100 + i * 28, 180, 26, (i + 1) + ". " + DuelName(rows[i]), i == harryRow ? Yellow : WhiteC, 1, false);
                b.Up = "hgame.Icons.FEComboIdleTexture";
            }
        }

        // --- FEQuidPage ----------------------------------------------------------------------------------------------

        void BuildQuid()
        {
            AddBack();
            AddTitle(Loc("Quidditch_0007") ?? "Quidditch");
            var m = Hp2FrontEnd.QuidMatches(H, _prevPage != Page.None, out bool fromMenu, out bool nimbus, out bool armour);
            string[] crest = { "HP2_Menu.icon.HP2GriffindorCrestSm", "HP2_Menu.icon.HP2HufflepuffCrestSm", "HP2_Menu.icon.HP2RavenclawCrestSm", "HP2_Menu.icon.HP2SlytherinCrestSm" };
            string[] grey = { "HP2_Menu.icon.HP2GriffindorBlank", "HP2_Menu.icon.HP2HufflepuffBlank", "HP2_Menu.icon.HP2RavenclawBlank", "HP2_Menu.icon.HP2SlytherinBlank" };
            const int boxW = 128, boxH = 128, spaceX = 64 + boxW, spaceY = 32 + boxH;
            int startX = 320 - (3 * boxW + 2 * 64) / 2, startY = 100;
            for (int i = 0; i < 6; i++)
            {
                int row = i > 2 ? 1 : 0, col = i > 2 ? i - 3 : i;
                float x = startX + col * spaceX, y = startY + row * spaceY;
                // Creation order = drawing order (matchLabel, crests, the box, the score labels).
                TextControl("matchlabel" + i, x, y - 20, boxW, 30, Loc("Quidditch_00" + (9 + i).ToString("00")) ?? "", QuidLabel, 1, true);
                var cs = m[i].Locked ? grey : crest;
                _pageButtons.Add(new Btn { Id = "mycrest" + i, X = x, Y = y + 5, W = 64, H = 64, Up = cs[0], Label = true });
                _pageButtons.Add(new Btn { Id = "oppcrest" + i, X = x + 64, Y = y + 5, W = 64, H = 64, Up = cs[1 + i % 3], Label = true });
                string tip = fromMenu ? "" : m[i].Locked ? Loc("Quidditch_0045") : (Loc("Quidditch_0020") ?? "") + " " + (i + 1);
                _pageButtons.Add(new Btn { Id = "match" + i, X = x, Y = y, W = boxW, H = boxH, Up = "hgame.Icons.QuidMatchBoxTexture", Tip = tip });
                if (!m[i].Locked)
                {
                    TextControl("myscore" + i, x, y + 5 + 64, 64, 20, m[i].MyScore.ToString(), WhiteC, 1, true);
                    TextControl("oppscore" + i, x + 64, y + 5 + 64, 64, 20, m[i].OpponentScore.ToString(), WhiteC, 1, true);
                    TextControl("points" + i, x, y + 100, 128, 20, (Loc("Quidditch_0046") ?? "") + " " + m[i].HousePoints, WhiteC, 1, true);
                }
            }
            if (armour) _pageButtons.Add(new Btn { Id = "armour", X = 5, Y = 5, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2QuidditchArmor", TipKey = "Main_Menu_0012" });
            if (nimbus) _pageButtons.Add(new Btn { Id = "nimbus", X = 570, Y = 5, W = 64, H = 64, Up = "HP2_Menu.Hud.HP2Nimbus2001", TipKey = "Main_Menu_0013" });
        }

        // --- FEFolioPage ---------------------------------------------------------------------------------------------

        void BuildFolio()
        {
            _pageButtons.Clear();
            var f = _folio;
            if (f.HarryCardShown)
                _pageButtons.Add(new Btn { Id = "harry", X = Hp2FolioPage.HarryCardX, Y = Hp2FolioPage.HarryCardY, W = 128, H = 128, Up = f.HarryCardTexture, Stretched = true });
            for (int i = 0; i < 10; i++)
                _pageButtons.Add(new Btn { Id = "card" + i, X = Hp2FolioPage.SmallCardX[i], Y = Hp2FolioPage.SmallCardY, W = 60, H = 60, Up = f.SmallCard[i], Stretched = true });
            bool g = f.CurrCardGroup == Hp2FolioPage.ECardGroup.CardGroup_Gold, s = f.CurrCardGroup == Hp2FolioPage.ECardGroup.CardGroup_Silver,
                 b = f.CurrCardGroup == Hp2FolioPage.ECardGroup.CardGroup_Bronze;
            // UpdateGroupButtonTextures: the current group's button highlighted; the wet rollover and Rollover1 sound.
            _pageButtons.Add(new Btn { Id = "gold", X = 12, Y = 70, W = 50, H = 48, Up = g ? "HP2_Menu.Hud.HP2FolioGoldHilite" : "HP2_Menu.Hud.HP2FolioGoldNormal", Ro = "HP2_Menu.Hud.HP2FolioGoldWet", TipKey = "Folio_Menu_0003", ClickSound = Click3, RoSound = Rollover1 });
            _pageButtons.Add(new Btn { Id = "silver", X = 12, Y = 125, W = 50, H = 48, Up = s ? "HP2_Menu.Hud.HP2FolioSilverHilite" : "HP2_Menu.Hud.HP2FolioSilverNormal", Ro = "HP2_Menu.Hud.HP2FolioSilverWet", TipKey = "Folio_Menu_0004", ClickSound = Click3, RoSound = Rollover1 });
            _pageButtons.Add(new Btn { Id = "bronze", X = 12, Y = 180, W = 50, H = 48, Up = b ? "HP2_Menu.Hud.HP2FolioBronzeHilite" : "HP2_Menu.Hud.HP2FolioBronzeNormal", Ro = "HP2_Menu.Hud.HP2FolioBronzeWet", TipKey = "Folio_Menu_0005", ClickSound = Click3, RoSound = Rollover1 });
            if (f.ForwardShown) _pageButtons.Add(new Btn { Id = "forward", X = 605, Y = 316, W = 32, H = 32, Up = "HP2_Menu.Hud.HP2FolioRightOver", Ro = "HP2_Menu.Hud.HP2FolioRightOver", TipKey = "Folio_Menu_0001" });
            if (f.BackShown) _pageButtons.Add(new Btn { Id = "prevset", X = 5, Y = 316, W = 32, H = 32, Up = "HP2_Menu.Hud.HP2FolioLeftOver", Ro = "HP2_Menu.Hud.HP2FolioLeftOver", TipKey = "Folio_Menu_0002" });
            TextControl("nextlabel", 605 - 100 - 5, 316 + 5, 100, 28, f.NextPageLabel, WhiteC, 2, true);
            TextControl("prevlabel", 5 + 32 + 5, 316 + 5, 100, 28, f.PreviousPageLabel, WhiteC, 0, true);
            AddBack(594, 350);
        }

        /// <summary>The folio's state (tests).</summary>
        public Hp2FolioPage Folio => _folio;
        /// <summary>The map page's state (tests).</summary>
        public Hp2MapPage MapPage => _map;

        // --- FEMapPage -----------------------------------------------------------------------------------------------

        void BuildMap()
        {
            _pageButtons.Clear();
            // Map buttons: no Up texture — the shape shows under the mouse (Over/Down = the texture), tooltip "Maps_00nn".
            int page = Mathf.Clamp(_map.CurrPage, 0, 3);
            for (int i = _map.MapButtonIdx[page], n = 0; n < _map.NumMapButtons[page]; i++, n++)
            {
                var mb = _map.Buttons[i];
                _pageButtons.Add(new Btn { Id = "mapbtn" + i, X = mb.X, Y = mb.Y, W = mb.W, H = mb.H, Over = mb.Texture, TipKey = mb.TipId });
            }
            AddBack();
        }

        // --- FEInputPage ---------------------------------------------------------------------------------------------

        static readonly UColor InputGreen = new UColor { R = 40, G = 180, B = 40, A = 255 };
        readonly Slider _sensitivity = new Slider { Id = "sensitivity", X = 130, Y = 75, Min = 0.2f, Max = 10f, Step = 0.2f, Value = 4f, Live = true };
        GameplayControls _keys;
        InputActionRebindingExtensions.RebindingOperation _rebind;
        string _rebindRow;

        /// <summary>A key row's interactive rebind is running (Esc cancels it, not the page).</summary>
        public bool KeyCaptureActive => _rebind != null;

        /// <summary>FEInputPage's key rows (AliasNames1, labels from LocalizeStrings) → our keyboard binding (action, composite part).</summary>
        (InputAction action, string part) KeyRow(string row)
        {
            _keys ??= new GameplayControls();
            _keys.LoadOverrides(SettingsService.Instance?.Current.Hp2Pc.Controls.Player1);
            return row switch
            {
                "key0" => (_keys.Move, "up"), "key1" => (_keys.Move, "down"), "key2" => (_keys.Turn, "negative"), "key3" => (_keys.Turn, "positive"),
                "key4" => (_keys.Jump, null), "key5" => (_keys.AltFire, null), "key7" => (_keys.Move, "left"), "key8" => (_keys.Move, "right"),
                _ => (null, null),
            };
        }

        static List<int> KeyboardBindings(InputAction a, string part)
        {
            var l = new List<int>();
            for (int i = 0; i < a.bindings.Count; i++)
            {
                var b = a.bindings[i];
                if (b.isComposite || b.groups == null || !b.groups.Contains(GameplayControls.KeyboardMouseScheme)) continue;
                if (part != null && !(b.isPartOfComposite && string.Equals(b.name, part, StringComparison.OrdinalIgnoreCase))) continue;
                if (part == null && b.isPartOfComposite) continue;
                l.Add(i);
            }
            return l;
        }

        /// <summary>FEInputPage.BeforePaint: "key1 or key2" (OrString " or "), the first two keyboard bindings.</summary>
        string KeyLabel(string row)
        {
            var (a, part) = KeyRow(row);
            if (a == null) return "—";
            var idx = KeyboardBindings(a, part);
            string or = " " + (Loc("Options_0045") ?? "or") + " ";
            return string.Join(or, idx.Take(2).Select(i => a.GetBindingDisplayString(i)));
        }

        /// <summary>The key rows' texts as drawn (tests).</summary>
        public string KeyRowText(string row) => KeyLabel(row);

        void BuildInput()
        {
            var h = H;
            var st = SettingsService.Instance?.Current;
            _sensitivity.Value = CheckValue(_sensitivity, 4f * (st?.MouseLookSensitivity ?? 1f));
            // Left column (Created: ctlX 130, labelX 15, ctlY from 50).
            TextControl("misclabel", 15, 50, 184, 12, Loc("Options_0042") ?? "Misc", WhiteC, 0, true, false).Font = Font1;
            TextControl("senslabel", 15, 75 + 7, 184, 12, Loc("Options_0013") ?? "Mouse Sensitivity", InputGreen, 0, true, false).Font = Font1;
            TextControl("senshi", 130 + 133 - 21, 103, 184, 12, Loc("Options_0002") ?? "High", WhiteC, 0, true, false).Font = Font0;
            TextControl("senslo", 130, 103, 184, 12, Loc("Options_0005") ?? "Low", WhiteC, 0, true, false).Font = Font0;
            Check("invertmouse", 127, Loc("Options_0035") ?? "Invert Mouse", st?.InvertLook ?? false);
            Check("autocenter", 151, Loc("InGameMenu_0032") ?? "Auto Center Camera", h?.bAutoCenterCamera ?? true);
            Check("autojump", 175, Loc("Options_0046") ?? "Auto Jump", h?.bAutoJump ?? false);
            Check("autodrink", 199, Loc("InGameMenu_0034") ?? "Auto Drink Potion", h?.bAutoQuaff ?? true);
            // DifficultyLabel/Combo at 224: bDebugMode only (ShowWindow hides them).
            float y = 224 + 35;
            TextControl("quidlabel", 15, y, 184, 12, Loc("Options_0037") ?? "In Quidditch", WhiteC, 0, true, false).Font = Font1;
            y += 20;
            Check("invertbroom", y, Loc("Flying_0003") ?? "Invert Broom", h?.bInvertBroomPitch ?? false);
            y += 32;
            KeyRowControls("key11", 15, 130, y, Loc("Quidditch_0052") ?? "Quidditch Action");
            y += 32 + 13;
            TextControl("duellabel", 15, y, 184, 12, Loc("Options_0038") ?? "In Wizard Duel", WhiteC, 0, true, false).Font = Font1;
            y += 25;
            KeyRowControls("key12", 15, 130, y, Loc("Options_0039") ?? "Cycle Spell");
            // Right column: In Game (ctlX 430, labelX 330, ctlY from 40), 11 rows 32 apart.
            TextControl("gamelabel", 330, 40, 184, 12, Loc("Options_0036") ?? "In Game", WhiteC, 0, true, false).Font = Font1;
            string[] labels = { "Options_0032", "Options_0008", "Options_0031", "Options_0030", "Options_0029", "Options_0017", "InGameMenu_0033", "Flying_0004", "Flying_0005", "Report_Card_0009", "SkipCS_0002" };
            string[] english = { "Forward", "Backward", "Turn Left", "Turn Right", "Jump", "Use Wand", "Drink Potion", "Strafe Left", "Strafe Right", "Open Map", "Skip CutScene" };
            y = 65;
            for (int i = 0; i < 11; i++, y += 32) KeyRowControls("key" + i, 330, 430, y, Loc(labels[i]) ?? english[i]);
            AddBack();
        }

        /// <summary>HPMenuOptionCheckBox at (130, y), 160 wide: the tick textures (checked / over) and the text 17 to the right, font 0, green.</summary>
        void Check(string id, float y, string text, bool on)
        {
            _pageButtons.Add(new Btn
            {
                Id = id, X = 130, Y = y, W = 160, H = 16, Text = text, TextColor = InputGreen, Align = 0, Font = Font0,
                Up = on ? "hgame.Icons.FEOptionTickCheckedTex" : "hgame.Icons.FEOptionTickUncheckedTex",
                Over = on ? "hgame.Icons.FEOptionTickCheckedOverTex" : "hgame.Icons.FEOptionTickUncheckedOverTex",
                Url = on ? "checked" : "unchecked",
            });
        }

        /// <summary>A checkbox's state on the input page (tests).</summary>
        public bool? CheckState(string id) { foreach (var b in _pageButtons) if (b.Id == id && (b.Url == "checked" || b.Url == "unchecked")) return b.Url == "checked"; return null; }

        /// <summary>A key row: its name (font 1, green, 7 down) and the HPMenuRaisedButton (180×24, FEOverOption art, font 0, white, text 11 in).</summary>
        void KeyRowControls(string id, float labelX, float ctlX, float y, string label)
        {
            TextControl(id + "name", labelX, y + 7, ctlX - labelX, 12, label, InputGreen, 0, true, false).Font = Font1;
            _pageButtons.Add(new Btn
            {
                Id = id, X = ctlX, Y = y, W = 180, H = 24, Text = _rebindRow == id ? "?" : KeyLabel(id), TextColor = WhiteC, Align = 0, Font = Font0,
                Up = "hgame.Icons.FEOverOption5Texture", Over = "hgame.Icons.FEOverOption3Texture",
                Tip = KeyRow(id).action == null ? "No remake action for this key (not the original)" : null,
            });
        }

        /// <summary>FEInputPage.SensitivityChanged → our look sensitivity (HP2's 4 = our 1.0; not the original).</summary>
        void SensitivityChanged(float v) => SettingsService.Instance?.Set(c => c.MouseLookSensitivity = v / 4f);

        void ClickInput(string id)
        {
            var h = H;
            switch (id)
            {
                case "invertmouse": SettingsService.Instance?.Set(c => c.InvertLook = !c.InvertLook); break;
                case "autocenter": if (h != null) h.bAutoCenterCamera = !h.bAutoCenterCamera; break;
                case "autojump": if (h != null) h.bAutoJump = !h.bAutoJump; break;
                case "autodrink": if (h != null) h.bAutoQuaff = !h.bAutoQuaff; break;
                case "invertbroom": if (h != null) h.bInvertBroomPitch = !h.bInvertBroomPitch; break;
                default:
                    if (id.StartsWith("key", StringComparison.Ordinal)) BeginKeyCapture(id);
                    return;
            }
            _pageButtons.Clear();
            BuildInput();
        }

        /// <summary>FEInputPage key polling (bPolling → ProcessKey → SetKey): our interactive rebind of the row's first keyboard binding.</summary>
        void BeginKeyCapture(string row)
        {
            var (a, part) = KeyRow(row);
            var idx = a != null ? KeyboardBindings(a, part) : new List<int>();
            if (idx.Count == 0) return;
            _rebind?.Dispose();
            _rebindRow = row;
            _rebind = a.PerformInteractiveRebinding(idx[0]).WithCancelingThrough("<Keyboard>/escape")
                .WithControlsHavingToMatchPath("<Keyboard>").OnMatchWaitForAnother(0.1f)
                .OnComplete(o => { SettingsService.Instance?.Set(s => s.Hp2Pc.Controls.Player1 = _keys.SaveOverrides()); EndRebind(); })
                .OnCancel(o => EndRebind()).Start();
            _pageButtons.Clear();
            BuildInput();
        }

        void EndRebind()
        {
            _rebind?.Dispose();
            _rebind = null;
            _rebindRow = null;
            _openedFrame = Time.frameCount;   // the bound key must not also reach the page
            if (_page == Page.Input) { _pageButtons.Clear(); BuildInput(); }
        }

        void OnDestroy()
        {
            _rebind?.Dispose();
            _keys?.Dispose();
        }

        // --- the remake's slot page ------------------------------------------------------------------------------------

        /// <summary>Not the original: the slot page — <paramref name="load"/> lists saves to load, else slots for a new game.</summary>
        void OpenSlots(bool load)
        {
            _slotsLoad = load;
            ChangePage(Page.Slots);
        }

        /// <summary>HP2's save slots (the app's; tests may set their own).</summary>
        public SaveStore SlotStore;
        SaveStore Hp2Saves => SlotStore ?? (App != null ? App.Hp2Saves : new SaveStore(System.IO.Path.Combine(Application.persistentDataPath, "saves-hp2")));

        /// <summary>What a slot shows (tests): "Slot n - Empty" or the save's level and counts.</summary>
        public readonly List<string> SlotTexts = new List<string>();

        void BuildSlots()
        {
            AddBack();
            AddTitle(Loc("Select_Game_0000") ?? "Select a Game");
            TextControl("subtitle", 120, 72, 400, 20, _slotsLoad ? Loc("Select_Game_0003") ?? "Select Saved Game" : Loc("Select_Game_0004") ?? "Select New Game", WhiteC, 1, true);
            SlotTexts.Clear();
            var store = Hp2Saves;
            for (int i = 0; i < SaveStore.Slots; i++)
            {
                var s = store.Read(i, true);
                string name = Loc("Select_Game_00" + (8 + i).ToString("00")) ?? $"Slot {i + 1}";
                string state = s == null ? Loc("Select_Game_0005") ?? "Empty" : Loc("Select_Game_0006") ?? "Used";
                // As FEDuelPage's ranking rows: FEComboIdleTexture, 180×26, font 4, centred, shadowed.
                var b = TextControl("slot" + i, 320 - 90, 104 + i * 50, 180, 26, name + " - " + state, WhiteC, 1, false);
                b.Up = "hgame.Icons.FEComboIdleTexture";
                b.OverColor = new UColor { R = 250, G = 5, B = 5, A = 255 };
                string detail = "";
                if (s != null)
                {
                    var st = GameSession.Hp2StateOf(s);
                    detail = st != null
                        ? $"{st.Map}   {st.CurrentGameState}   houses {st.HousePoints[0]}/{st.HousePoints[1]}/{st.HousePoints[2]}/{st.HousePoints[3]}   beans {st.Beans}   cards {st.BronzeCards}/{st.SilverCards}/{st.GoldCards}   {s.SavedUtc.ToLocalTime():g}"
                        : $"{s.Map}   {s.SavedUtc.ToLocalTime():g}";
                    TextControl("slotinfo" + i, 140, 104 + i * 50 + 28, 360, 14, detail, new UColor { R = 200, G = 200, B = 200, A = 255 }, 1, true, false).Font = Font0;
                }
                b.Tip = s == null ? (_slotsLoad ? "Empty slot" : "Start a new game in this slot") : (_slotsLoad ? "Load this game" : Loc("Select_Game_0002") ?? "Replace Game");
                SlotTexts.Add(name + " - " + state + (detail.Length > 0 ? " | " + detail : ""));
            }
        }

        void ClickSlot(int slot)
        {
            bool used = Hp2Saves.Exists(slot);
            int n = _players;
            if (_slotsLoad)
            {
                if (!used) { _note = Loc("Select_Game_0005") ?? "Empty"; return; }
                Log.Add("load slot " + slot);
                Close();
                if (App != null && !App.LoadHp2Slot(slot, n)) { if (!OpenMain(n)) App.Ui.ShowLauncher(); }
                return;
            }
            void Start()
            {
                Log.Add("new game slot " + slot);
                Close();
                App?.StartHp2Level(NewGameMap, n, true, slot);
            }
            if (used) Confirm(Loc("Select_Game_0001") ?? "Are you sure you want to replace this game?", Start);
            else Start();
        }

        // ------------------------------------------------------------------------------------------ clicks / tick

        void ClickPage(string id)
        {
            if (id == "back") { Back(); return; }
            switch (_page)
            {
                case Page.Folio:
                    if (id == "prevset") id = "back";
                    if (_folio.Click(id)) BuildFolio();
                    break;
                case Page.Map:
                    if (id.StartsWith("mapbtn", StringComparison.Ordinal) && int.TryParse(id.Substring(6), out int mi) && _map.Click(mi))
                    {
                        PlaySound(Click1);
                        BuildMap();
                    }
                    break;
                case Page.Input: ClickInput(id); break;
                case Page.Slots:
                    if (id.StartsWith("slot", StringComparison.Ordinal) && int.TryParse(id.Substring(4), out int si)) ClickSlot(si);
                    break;
                case Page.Quidditch:
                    if (id.StartsWith("match", StringComparison.Ordinal) && int.TryParse(id.Substring(5), out int qi)) ClickQuidMatch(qi);
                    break;
                // FEDuelPage from the in-game page: the boxes start nothing (see the class summary).
            }
        }

        /// <summary>
        /// FEQuidPage.Notify (H2.12): a match box starts the match when the page was opened from the Quidditch board
        /// (hgame.QuidditchKiosk: no previous page) or with Oliver — curQuidMatchNum, then FEQuidPage.LaunchQuidditch
        /// (CloseBook, harry.LoadLevel("Quidditch.unr")); a won match asks first (Quidditch_0017). From the in-game page
        /// (or a locked match) nothing happens, as in the original.
        /// </summary>
        void ClickQuidMatch(int i)
        {
            var h = H;
            if (h == null || i < 0 || i > 5) return;
            h.curQuidMatchNum = i;
            if (h.quidGameResults[i].bLocked) return;
            if (_prevPage == Page.InGame && !h.bWithOlly) return;
            if (h.quidGameResults[i].bWon) Confirm(Loc("Quidditch_0017") ?? "Replay this match?", () => LaunchQuidditch(h));
            else LaunchQuidditch(h);
        }

        void LaunchQuidditch(harry h)
        {
            Log.Add("launch quidditch " + h.curQuidMatchNum);
            Close();
            h.LoadLevel("Quidditch.unr");
        }

        void TickPage()
        {
            if (_page == Page.HousePoints) HousePointsShown = Hp2FrontEnd.HousePoints(H);
        }

        // ------------------------------------------------------------------------------------------ drawing

        void RenderPage(Canvas c)
        {
            if (_page == Page.Credits) { RenderCredits(c); return; }
            if (_page == Page.Folio) FolioBeforePaint(c);
            DrawPageButtons(c);
            if (_page == Page.Input) DrawSlider(c, _sensitivity, UFont(c, Font0, MedInk), "", "");
            var hb = Find(_hover);
            switch (_page)
            {
                case Page.HousePoints:
                {
                    // FEHousepointsPage.AfterPaint → StatusItem.DrawCount at each crest (nCountMiddleX/Y 60, 86).
                    var hp = Hp2FrontEnd.HousePoints(H);
                    HousePointsShown = hp;
                    Count(c, hp[0].ToString(), 152, 110, 60, 86, OffWhite, Black);
                    Count(c, hp[1].ToString(), 152, 252, 60, 86, OffWhite, Black);
                    Count(c, hp[2].ToString(), 428, 110, 60, 86, OffWhite, Black);
                    Count(c, hp[3].ToString(), 428, 252, 60, 86, OffWhite, Black);
                    break;
                }
                case Page.Folio: FolioAfterPaint(c); break;
                case Page.Map:
                    if (_map.HarryShown)
                    {
                        // FEMapPage.Tick: the marker bobs (4·cos 7t, 2.8·sin 14t).
                        float t = Time.unscaledTime - _pageOpenedAt;
                        c.Style = 2;
                        c.DrawColor = White;
                        Clipped(c, "hgame.Icons.HarryLocationTexture", _map.HarryLocX + 4 * Mathf.Cos(t * 7), _map.HarryLocY + 4 * 0.7f * Mathf.Sin(t * 2 * 7), 64, 64);
                    }
                    break;
            }
            DrawRollover(c, hb);
            // The status line: FEBook.ToolTip (StatusBarTextWindow at GetStatusY; the folio's 374; the map's own at 16 in font 4).
            string tip = _note ?? (!string.IsNullOrEmpty(hb?.Tip) ? hb.Tip : hb?.TipKey != null ? Loc(hb.TipKey) : null);
            if (!string.IsNullOrEmpty(tip))
            {
                if (_page == Page.Map) Text(c, tip, 16, 480 - 26, UFont(c, Font4, BigInk), WhiteC);
                else Text(c, tip, 4, _page == Page.Folio ? 374 : 480 - 26, UFont(c, Font0, MedInk), WhiteC);
            }
        }

        /// <summary>UWindowButton / UWindowLabelControl Paint for the page's controls (texture: Over under the mouse, Up otherwise; stretched or clipped; text with a black shadow 1 down-right).</summary>
        void DrawPageButtons(Canvas c)
        {
            foreach (var b in _pageButtons)
            {
                c.Style = 2;
                c.DrawColor = White;
                bool over = !b.Label && b.Id == _hover;
                string tex = over && b.Over != null ? b.Over : b.Up;
                bool checkbox = b.Url == "checked" || b.Url == "unchecked";
                if (tex != null)
                {
                    if (checkbox) Clipped(c, tex, b.X, b.Y + (b.H - 12) / 2, 13, 12);   // ImageY = (WinHeight − 12) / 2
                    else if (b.Stretched)
                    {
                        var t = R(tex);
                        int u = c.USize(t), v = c.VSize(t);
                        if (u > 0 && v > 0) { c.SetPos(b.X, b.Y); c.DrawTile(t, b.W, b.H, 0, 0, u, v); }
                    }
                    else Clipped(c, tex, b.X, b.Y, b.W, b.H);
                }
                if (string.IsNullOrEmpty(b.Text)) continue;
                bool small = b.Font.Path == Font0.Path || b.Font.Path == Font1.Path;
                var font = UFont(c, b.Font.Path != null ? b.Font : Font4, small ? MedInk : BigInk);
                float xl = 0, yl = 0;
                c.Font = font;
                c.TextSize(b.Text, ref xl, ref yl);
                float tx = checkbox ? 17 : b.Align == 0 ? (b.Up == "hgame.Icons.FEOverOption5Texture" ? 11 : 0) : b.Align == 2 ? b.W - xl : (b.W - xl) / 2;
                float ty = b.Label ? 0.5f : (b.H - yl) / 2;
                var col = over && b.OverColor.A > 0 ? b.OverColor : b.TextColor;
                if (b.Shadow) Text(c, b.Text, b.X + tx + 1, b.Y + ty + 1, font, Black, Mathf.Max(b.X + b.W, b.X + tx + xl) + 1);
                Text(c, b.Text, b.X + tx, b.Y + ty, font, col, Mathf.Max(b.X + b.W, b.X + tx + xl));
            }
        }

        /// <summary>FEFolioPage.BeforePaint: the selected card's glow (Style 3) under the controls.</summary>
        void FolioBeforePaint(Canvas c)
        {
            if (_folio.CardGlow == null) return;
            c.Style = 3;
            c.DrawColor = White;
            c.SetPos(_folio.nCardGlowLeft, _folio.nCardGlowTop);
            c.DrawIcon(R(_folio.CardGlow), 1f);
            c.Style = 1;
        }

        static readonly UColor ColorBronze = new UColor { R = 132, G = 64, B = 44, A = 255 }, ColorSilver = new UColor { R = 115, G = 123, B = 140, A = 255 },
                               ColorGold = new UColor { R = 181, G = 115, B = 0, A = 255 };

        /// <summary>FEFolioPage.AfterPaint: the large card, the description strip, the counts and bars, the highlighted card.</summary>
        void FolioAfterPaint(Canvas c)
        {
            var f = _folio;
            // PaintLargeCard (canvas 640 = the page): textureCurrLargeCard at (192, 4), scale 1.
            c.Style = 2;
            c.DrawColor = White;
            c.SetPos(192, 4);
            c.DrawIcon(R(f.LargeCard), 1f);
            // PaintWizardText: leftPanel tiled across (0, 400, 640×80), the description in the group's colour.
            c.SetPos(0, 400);
            c.DrawTile(R("HGame.Icons.leftPanel"), 640, 80, 0, 0, 1, 1);
            var col = f.CurrCardGroup == Hp2FolioPage.ECardGroup.CardGroup_Bronze ? ColorBronze : f.CurrCardGroup == Hp2FolioPage.ECardGroup.CardGroup_Silver ? ColorSilver : ColorGold;
            string desc = string.IsNullOrEmpty(f.DescriptionId) ? "" : Loc(f.DescriptionId) ?? "";
            CutStyleText(c, desc, 0, 400, 80, col);
            // PaintCardStatData: counts centred at +40 (+38 bronze) on the group buttons (LocalMedFont at 640: BigInk), shadowed.
            CountAt(c, f.strCardCountGold, 12 + 40, 70 + 40);
            CountAt(c, f.strCardCountSilver, 12 + 40, 125 + 40);
            CountAt(c, f.strCardCountBronze, 12 + 38, 180 + 38);
            c.Style = 2;
            c.DrawColor = White;
            float x = 12 + 50 + 24;
            for (int i = 0; i < f.nBronzeHealthBars; i++, x += 14) { c.SetPos(x, 180); c.DrawIcon(R("HP2_Menu.Hud.HP2FolioBronzeHealth"), 1f); }
            x = 12 + 50 + 24;
            for (int i = 0; i < f.nSilverKeys; i++, x += 28 * 0.7f) { c.SetPos(x, 125); c.DrawIcon(R("HP2_Menu.Hud.HP2SilverCardKey"), 0.7f); }
            // HiliteSelectedCard: the card's texture again (Style 3) at 1 + fHilitedCardScale.
            var (hx, hy, htex) = f.Hilited();
            if (htex != null)
            {
                c.Style = 3;
                c.SetPos(hx, hy);
                c.DrawIcon(R(htex), 1f + f.fHilitedCardScale);
                c.Style = 1;
            }
        }

        void CountAt(Canvas c, string s, float cx, float cy)
        {
            float xl = 0, yl = 0;
            c.Font = BigInk;
            c.TextSize(s, ref xl, ref yl);
            ShadowText(c, s, cx - xl / 2, cy - yl / 2, BigInk, OffWhite, Black);
        }

        /// <summary>
        /// HPHud.DrawCutStyleText (non-Thai): the text centred when it fits in the width (minus 16), else drawn from x and wrapped
        /// at the canvas clip; a smaller ink font when the lines do not fit the height (**uncertain**: our ink fonts for
        /// LocalMedFont / LocalSmallFont).
        /// </summary>
        void CutStyleText(Canvas c, string text, float x, float y, float height, UColor color)
        {
            if (string.IsNullOrEmpty(text)) return;
            var font = BigInk;
            float w = 0, h = 0;
            c.Font = font;
            c.TextSize(text, ref w, ref h);
            if (h > 0 && (int)((w + 90) / 640 + 1) > (int)(height / h)) { font = MedInk; c.Font = font; c.TextSize(text, ref w, ref h); }
            if (w < 640 - 16 - x) x = (640 - w - x) / 2;
            Text(c, text, x, y, font, color, 640);
        }

        // --- FECreditsPage / HPCreditsControl ----------------------------------------------------------------------------

        /// <summary>Credit lines drawn in the last frame (tests).</summary>
        public int CreditLinesDrawn { get; private set; }

        /// <summary>
        /// HPCreditsControl.Paint in its window (50, 10, WinWidth − 100, WinHeight − 20): HPCredits.int Line0.. upward at 30 px/s
        /// from the bottom, font 2 (Tahoma20; "/B" lines font 3, TahomaB20), centred, white; "/Q" ends; restarts when all have passed.
        /// </summary>
        void RenderCredits(Canvas c)
        {
            const float wx = 50, wy = 10, ww = 640 - 100, wh = 480 - 20;
            float t = Time.unscaledTime - _pageOpenedAt;
            float y = wh - t * 30f, yDelta = 0;
            var f2 = UFont(c, R(CreditsFont2), MedInk);
            var f3 = UFont(c, R(CreditsFont3), BigInk);
            int drawn = 0;
            for (int idx = 0; idx < 2000; idx++)
            {
                var font = f2;
                string s = _backend?.Localize("all", "Line" + idx, "HPCredits") ?? "";
                if (s.StartsWith("<?")) s = "/Q";   // past the last line (no "/Q" read)
                bool done = false;
                if (s.StartsWith("/"))
                {
                    if (s.Length > 1 && char.ToUpperInvariant(s[1]) == 'Q') { done = true; s = ""; }
                    else if (s.Length > 1 && char.ToUpperInvariant(s[1]) == 'B') { font = f3; s = s.Substring(2); }
                }
                float lw = 0, lh = 0;
                c.Font = font;
                c.TextSize(s.Length > 0 ? s : "A", ref lw, ref lh);
                float ly = y + yDelta;
                if (s.Length > 0 && ly >= 0 && ly + lh <= wh) { Text(c, s, wx + (ww - lw) / 2, wy + ly, font, WhiteC); drawn++; }
                yDelta += lh;
                if (done || y + yDelta > wh)
                {
                    if (done && y + yDelta < 0) _pageOpenedAt = Time.unscaledTime;   // all passed: start again
                    break;
                }
            }
            CreditLinesDrawn = drawn;
        }
    }
}
