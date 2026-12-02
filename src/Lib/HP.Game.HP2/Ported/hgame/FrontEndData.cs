using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;
using HP.Game.HP2.hgame;

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// hgame.harry.HarryAtMapMarker: the Tag of the nearest MenuMapLocationMarker whose cylinder (2D radius sum, ±80 above
        /// and below its height) Harry stands in; None when he is in none. Read by the map page (FEMapPage).
        /// </summary>
        public virtual Name HarryAtMapMarker()
        {
            float closestD = 1000000f;
            Name closestAtag = default;
            foreach (var A in AllActors<MenuMapLocationMarker>())
            {
                float D = VSize2D(A.Location - Location);
                if (D < CollisionRadius + A.CollisionRadius && Location.Z > A.Location.Z - A.CollisionHeight - 80 && Location.Z < A.Location.Z + A.CollisionHeight + 80)
                {
                    if (D < closestD)
                    {
                        closestD = D;
                        closestAtag = A.Tag;
                    }
                }
            }
            return closestAtag;
        }
    }

    public partial class StatusItemGoldCards
    {
        /// <summary>hgame.StatusItemGoldCards.MoveHarryCardToEnd: Harry's own card (WCPotter) last in the gold list.</summary>
        public virtual void MoveHarryCardToEnd()
        {
            int nHarryCardId = GetHarryCardId();
            for (int I = 0; I < nMaxCount; I++)
                if (WizardCards[I].nId == nHarryCardId) MoveCardToEnd(I);
        }

        /// <summary>hgame.StatusItemGoldCards.HaveHarryCard: Harry's card is in the gold list (any owner).</summary>
        public virtual bool HaveHarryCard()
        {
            int nHarryCardId = GetHarryCardId();
            for (int I = 0; I < nMaxCount; I++)
                if (WizardCards[I].nId == nHarryCardId) return true;
            return false;
        }

        /// <summary>hgame.StatusItemGoldCards.GetHarryCardId: class'WCPotter'.default.Id.</summary>
        public virtual int GetHarryCardId() => WizardCardDefaults.Of(typeof(WCPotter))?.Id ?? 0;
    }

    /// <summary>The class default object of a wizard card class (class&lt;WizardCardIcon&gt;.default), made once per class.</summary>
    public static class WizardCardDefaults
    {
        static readonly Dictionary<Type, WizardCardIcon> _defaults = new Dictionary<Type, WizardCardIcon>();

        public static WizardCardIcon Of(Type c)
        {
            if (c == null || !typeof(WizardCardIcon).IsAssignableFrom(c)) return null;
            lock (_defaults)
            {
                if (!_defaults.TryGetValue(c, out var d)) _defaults[c] = d = (WizardCardIcon)Activator.CreateInstance(c);
                return d;
            }
        }
    }
}

namespace HP.Game.HP2.FrontEnd
{
    /// <summary>
    /// The data side of HP2's book pages (hgame.FE*Page: what PreSwitchPage / PaintCountText read from and write to the
    /// player's Harry), hand ported so the presentation (Unity Hp2MenuHost) only draws. Layout, art and strings stay with
    /// the presentation. Each member cites its page function.
    /// </summary>
    public static class Hp2FrontEnd
    {
        static StatusItem Item(harry h, Type group, Type item) => h?.managerStatus?.GetStatusItem(group, item);

        /// <summary>FEHousepointsPage.PaintCountText: Gryffindor, Hufflepuff, Ravenclaw, Slytherin (StatusGroupHousePoints).</summary>
        public static int[] HousePoints(harry h)
        {
            var r = new int[4];
            if (h?.managerStatus == null) return r;
            r[0] = Item(h, typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts))?.nCount ?? 0;
            r[1] = Item(h, typeof(StatusGroupHousePoints), typeof(StatusItemHufflePuffPts))?.nCount ?? 0;
            r[2] = Item(h, typeof(StatusGroupHousePoints), typeof(StatusItemRavenclawPts))?.nCount ?? 0;
            r[3] = Item(h, typeof(StatusGroupHousePoints), typeof(StatusItemSlytherinPts))?.nCount ?? 0;
            return r;
        }

        /// <summary>One row of FEChallengesPage (UpdateButtonProps): shown when the high score is above 0.</summary>
        public struct ChallengeRow { public bool Shown; public int HighScore, MaxScore; }

        /// <summary>
        /// FEChallengesPage.PreSwitchPage: Rictusempra, Skurge, Diffindo, Spongify (harry.Get*ChallengeScore =
        /// ChallengeScores[0..3]); <paramref name="anyWon"/> false shows "No Challenges Have Been Won".
        /// </summary>
        public static ChallengeRow[] Challenges(harry h, out bool anyWon)
        {
            var r = new ChallengeRow[4];
            anyWon = false;
            if (h?.ChallengeScores == null) return r;
            for (int i = 0; i < 4 && i < h.ChallengeScores.Length; i++)
            {
                int high = h.ChallengeScores[i].nHighScore, max = h.ChallengeScores[i].nMaxScore;
                if (high > 0) anyWon = true;
                r[i] = new ChallengeRow { Shown = high > 0, HighScore = high, MaxScore = max };
            }
            return r;
        }

        /// <summary>
        /// FEDuelPage.PreSwitchPage: unlocks duelists by game state (harry.lastUnlockedDuelist: GSTATE080 → 8 … 145 → 0) and
        /// returns, per ranking row 0..9, the index into FEDuelPage.duelistNames (10 = Harry, at curWizardDuelRank; the
        /// others in order). <paramref name="harryRow"/> is the row drawn yellow.
        /// </summary>
        public static int[] DuelRanking(harry h, out int harryRow)
        {
            var rows = new int[10];
            harryRow = h?.curWizardDuelRank ?? 10;
            if (h == null) { for (int i = 0; i < 10; i++) rows[i] = i; return rows; }
            int nGameState = h.ConvertGameStateToNumber();
            if (nGameState >= 80) h.lastUnlockedDuelist = 8;
            if (nGameState >= 90) h.lastUnlockedDuelist = 7;
            if (nGameState >= 100) h.lastUnlockedDuelist = 6;
            if (nGameState >= 110) h.lastUnlockedDuelist = 5;
            if (nGameState >= 115) h.lastUnlockedDuelist = 4;
            if (nGameState >= 130) h.lastUnlockedDuelist = 3;
            if (nGameState >= 140) h.lastUnlockedDuelist = 1;
            if (nGameState >= 145) h.lastUnlockedDuelist = 0;
            int count = 0;
            for (int i = 0; i < 10; i++)
            {
                if (i == h.curWizardDuelRank) rows[i] = 10;
                else rows[i] = count++;
            }
            return rows;
        }

        /// <summary>One match box of FEQuidPage.</summary>
        public struct QuidMatch { public bool Locked, Won; public int MyScore, OpponentScore, HousePoints; }

        /// <summary>
        /// FEQuidPage.PreSwitchPage: unlocks the six matches (all while harry.bWithOlly; else by game state 40/50/80/100/130,
        /// the final from 145 once the five are won or it has a score) and returns them; Nimbus 2001 / Quidditch armour
        /// buttons show when StatusGroupQGear holds them. <paramref name="cameFromMenu"/>: FEBook.prevPage set and not with
        /// Oliver (the boxes then have no tooltip and do not start a match).
        /// </summary>
        public static QuidMatch[] QuidMatches(harry h, bool hasPrevPage, out bool cameFromMenu, out bool hasNimbus, out bool hasArmour)
        {
            var r = new QuidMatch[6];
            cameFromMenu = false; hasNimbus = false; hasArmour = false;
            if (h?.quidGameResults == null) return r;
            int nGameState = h.ConvertGameStateToNumber();
            cameFromMenu = hasPrevPage && !h.bWithOlly;
            var q = h.quidGameResults;
            if (h.bWithOlly)
                for (int i = 0; i < 6; i++) q[i].bLocked = false;
            else
            {
                if (nGameState >= 40) q[0].bLocked = false;
                if (nGameState >= 50) q[1].bLocked = false;
                if (nGameState >= 80) q[2].bLocked = false;
                if (nGameState >= 100) q[3].bLocked = false;
                if (nGameState >= 130) q[4].bLocked = false;
                if (nGameState >= 145)
                {
                    int played = 0;
                    q[5].bLocked = true;
                    for (int i = 0; i < 5; i++) if (q[i].bWon) played++;
                    if (played >= 5) q[5].bLocked = false;
                    if (q[5].myScore > 0 || q[5].OpponentScore > 0) q[5].bLocked = false;
                }
            }
            for (int i = 0; i < 6; i++)
                r[i] = new QuidMatch { Locked = q[i].bLocked, Won = q[i].bWon, MyScore = q[i].myScore, OpponentScore = q[i].OpponentScore, HousePoints = q[i].HousePoints };
            if (h.managerStatus != null)
            {
                hasNimbus = (h.managerStatus.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemNimbus))?.GetCount() ?? 0) >= 1;
                hasArmour = (h.managerStatus.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemQArmor))?.GetCount() ?? 0) >= 1;
            }
            return r;
        }

        /// <summary>
        /// FEMapPage.GetCurrentUnrFileName: the level's file name with ".UNR" (Level.LevelEnterText after the last '\');
        /// not the original (approximation, as harry.PreClientTravel): the world's level name stands for LevelEnterText.
        /// </summary>
        public static string CurrentUnrFileName(harry h)
        {
            string s = h?.XLevel?.LevelId ?? "";
            int i;
            while ((i = s.IndexOf('\\')) >= 0) s = s.Substring(i + 1);
            if (s.ToUpperInvariant().IndexOf(".UNR", StringComparison.Ordinal) < 0) s += ".UNR";
            return s;
        }
    }

    /// <summary>
    /// Hand port of hgame.FEMapPage's state (the four castle maps, their buttons and links, Harry's marker): Created's
    /// AddMapButton table, HarryLocInfo (defaultproperties), SetInitialSelection, UpdateDisplayDetails and the link clicks of
    /// Notify. The marker's bob (Tick) is the presentation's.
    /// </summary>
    public sealed class Hp2MapPage
    {
        /// <summary>A map button: place on the 640×480 page, its art, the tooltip string id ("Maps_00nn"), link page or −1.</summary>
        public sealed class Button { public int X, Y, W, H; public string Texture; public string TipId; public int MapLink; }

        /// <summary>sHarryLocInfo: Harry's marker per level (and MenuMapLocationMarker tag) on a map page, 800×600 space.</summary>
        public struct HarryLoc { public int MapIdx; public string UnrName; public int X, Y; public string Tag; public HarryLoc(int m, string u, int x, int y, string t) { MapIdx = m; UnrName = u; X = x; Y = y; Tag = t; } }

        public readonly List<Button> Buttons = new List<Button>();
        public readonly int[] MapButtonIdx = new int[4], NumMapButtons = new int[4];
        public int CurrPage = 1;
        /// <summary>The marker is shown (bDisabled false) at HarryLocX/Y (page space, before the bob).</summary>
        public bool HarryShown;
        public int HarryLocX, HarryLocY;
        /// <summary>harry.HarryAtMapMarker when the page opened (the "no table entry" error is not kept).</summary>
        public string MarkerTag;
        public string UnrName;

        public static readonly HarryLoc[] HarryLocInfo =
        {
            new HarryLoc(0, "Adv3DungeonQuest.unr", 220, 423, null), new HarryLoc(0, "Adv6Goyle.unr", 220, 143, null),
            new HarryLoc(0, "Entryhall_hub.unr", 393, 333, "DungeonHallway"), new HarryLoc(0, "Sepia_Hallway.unr", 393, 333, null),
            new HarryLoc(0, "Adv7SlythComRoom.unr", 393, 333, null), new HarryLoc(0, "Entryhall_hub.unr", 540, 402, "PotionsClass"),
            new HarryLoc(1, "Entryhall_hub.unr", 396, 300, null), new HarryLoc(1, "BeanRewardRoom.unr", 396, 300, null),
            new HarryLoc(1, "Ch4Spongify.unr", 160, 109, null), new HarryLoc(1, "Arena.unr", 553, 456, null),
            new HarryLoc(1, "Ch1Rictusempra.unr", 533, 311, null), new HarryLoc(1, "Ch2Skurge.unr", 607, 104, null),
            new HarryLoc(1, "Entryhall_hub.unr", 217, 309, "HousePntCrmny"), new HarryLoc(1, "Entryhall_hub.unr", 622, 211, "GCommonRoom"),
            new HarryLoc(1, "Ch7Gryffindor.unr", 622, 211, null), new HarryLoc(1, "duel01.unr", 396, 300, null),
            new HarryLoc(1, "duel02.unr", 396, 300, null), new HarryLoc(1, "duel03.unr", 396, 300, null),
            new HarryLoc(1, "duel04.unr", 396, 300, null), new HarryLoc(1, "duel05.unr", 396, 300, null),
            new HarryLoc(1, "duel06.unr", 396, 300, null), new HarryLoc(1, "duel07.unr", 396, 300, null),
            new HarryLoc(1, "duel08.unr", 396, 300, null), new HarryLoc(1, "duel09.unr", 396, 300, null),
            new HarryLoc(1, "duel10.unr", 396, 300, null), new HarryLoc(2, "Grandstaircase_hub.unr", 376, 395, null),
            new HarryLoc(2, "ch6wizardcard.unr", 79, 387, null), new HarryLoc(2, "Grandstaircase_hub.unr", 214, 119, "dada"),
            new HarryLoc(2, "Grandstaircase_hub.unr", 655, 413, "infirmiry"), new HarryLoc(2, "Grandstaircase_hub.unr", 622, 220, "charms"),
            new HarryLoc(2, "Grandstaircase_hub.unr", 671, 127, "MoaningMyrtle"), new HarryLoc(2, "Adv11aCorridor.unr", 671, 127, null),
            new HarryLoc(2, "Adv11bSecrets.unr", 671, 127, null), new HarryLoc(2, "Adv12Chamber.unr", 671, 127, null),
            new HarryLoc(3, "Grounds_hub.unr", 364, 283, null), new HarryLoc(3, "Grounds_night.unr", 364, 283, null),
            new HarryLoc(3, "Ch3Diffindo.unr", 223, 193, null), new HarryLoc(3, "Adv1Willow.unr", 320, 503, null),
            new HarryLoc(3, "Adv8Forest.unr", 659, 489, null), new HarryLoc(3, "Adv9Aragog.unr", 659, 489, null),
            new HarryLoc(3, "quidditch.unr", 623, 188, null), new HarryLoc(3, "Grounds_hub.unr", 194, 309, "HerbologyLesson"),
            new HarryLoc(3, "Adv4GreenHouse.unr", 194, 309, null),
        };

        public Hp2MapPage()
        {
            // FEMapPage.Created (hgame.Icons textures; tooltip ids "Maps_" + the number padded to 4).
            MapButtonIdx[0] = Buttons.Count;
            Add(97, 81, 42, 72, "DiamondTexture", "17"); Add(91, 299, 42, 72, "DiamondTexture", "2");
            Add(413, 350, 46, 42, "SquareGreenTexture", "19"); Add(273, 209, 75, 34, "RectangleTexture", "18");
            Add(402, 206, 83, 42, "RightArrowTexture", "10", 1);
            NumMapButtons[0] = Buttons.Count - MapButtonIdx[0];
            MapButtonIdx[1] = Buttons.Count;
            Add(460, 218, 64, 56, "RictusempraTexture", "6"); Add(476, 343, 46, 42, "SquareGreenTexture", "5");
            Add(282, 295, 75, 34, "RectangleTexture", "4"); Add(525, 151, 75, 34, "RectangleTexture", "7");
            Add(508, 31, 66, 73, "SkurgeTexture", "8"); Add(74, 224, 53, 52, "HexTexture", "16");
            Add(54, 53, 56, 66, "tSpongifyTexture", "1"); Add(267, 347, 42, 83, "DownArrowTexture", "3", 3);
            Add(298, 8, 42, 83, "UpArrowTexture", "9", 2); Add(122, 343, 83, 42, "LeftArrowTexture", "18", 0);
            NumMapButtons[1] = Buttons.Count - MapButtonIdx[1];
            MapButtonIdx[2] = Buttons.Count;
            Add(334, 185, 40, 36, "CircleTexture", "27"); Add(409, 295, 40, 36, "CircleTexture", "29");
            Add(225, 187, 40, 36, "CircleTexture", "28"); Add(131, 292, 40, 36, "CircleTexture", "26");
            Add(263, 255, 75, 34, "RectangleTexture", "9"); Add(485, 360, 75, 34, "RectangleTexture", "30");
            Add(498, 53, 75, 34, "RectangleTexture", "32"); Add(147, 33, 46, 42, "SquareGreenTexture", "22");
            Add(475, 197, 46, 42, "SquareGreenTexture", "31"); Add(70, 278, 42, 72, "DiamondTexture", "24");
            Add(286, 316, 42, 83, "DownArrowTexture", "10", 1);
            NumMapButtons[2] = Buttons.Count - MapButtonIdx[2];
            MapButtonIdx[3] = Buttons.Count;
            Add(81, 241, 46, 42, "SquareGreenTexture", "12"); Add(249, 171, 75, 34, "RectangleTexture", "3");
            Add(460, 221, 75, 34, "RectangleTexture", "15"); Add(97, 113, 49, 64, "DiffindoTexture", "11");
            Add(149, 336, 42, 72, "DiamondTexture", "13"); Add(385, 360, 42, 72, "DiamondTexture", "14");
            Add(288, 73, 42, 83, "UpArrowTexture", "10", 1);
            NumMapButtons[3] = Buttons.Count - MapButtonIdx[3];
        }

        void Add(int x, int y, int w, int h, string tex, string text, int link = -1)
        {
            if (Buttons.Count >= 40) return;
            string id = text;
            while (id.Length < 4) id = "0" + id;
            Buttons.Add(new Button { X = x, Y = y, W = w, H = h, Texture = "hgame.Icons." + tex, TipId = "Maps_" + id, MapLink = link });
        }

        /// <summary>The buttons of the current map page (UpdateDisplayDetails shows only those).</summary>
        public IEnumerable<Button> PageButtons()
        {
            if (CurrPage < 0 || CurrPage > 3) yield break;
            for (int i = MapButtonIdx[CurrPage]; i < MapButtonIdx[CurrPage] + NumMapButtons[CurrPage]; i++) yield return Buttons[i];
        }

        /// <summary>FEMapPage.PreSwitchPage → SetInitialSelection, then ShowWindow → UpdateDisplayDetails.</summary>
        public void Open(harry h)
        {
            UnrName = Hp2FrontEnd.CurrentUnrFileName(h);
            var n = h != null ? h.HarryAtMapMarker() : default;
            MarkerTag = n.IsNone ? null : n.Text;
            SetInitialSelection();
            UpdateDisplayDetails();
        }

        static bool TagIs(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

        /// <summary>FEMapPage.SetInitialSelection: the page of the first table entry for this level and marker (a tagged one first); page 1 otherwise.</summary>
        void SetInitialSelection()
        {
            CurrPage = -1;
            for (int i = 0; i < HarryLocInfo.Length; i++)
                if (string.Equals(UnrName, HarryLocInfo[i].UnrName, StringComparison.OrdinalIgnoreCase) && HarryLocInfo[i].Tag != null && TagIs(HarryLocInfo[i].Tag, MarkerTag))
                { CurrPage = HarryLocInfo[i].MapIdx; break; }
            if (CurrPage == -1)
                for (int i = 0; i < HarryLocInfo.Length; i++)
                    if (string.Equals(UnrName, HarryLocInfo[i].UnrName, StringComparison.OrdinalIgnoreCase) && TagIs(HarryLocInfo[i].Tag, MarkerTag))
                    { CurrPage = HarryLocInfo[i].MapIdx; break; }
            if (CurrPage == -1) CurrPage = 1;
        }

        /// <summary>FEMapPage.UpdateDisplayDetails: Harry's marker when this page has his level (and marker): 800×600 → 640×480, centred (−32).</summary>
        public void UpdateDisplayDetails()
        {
            HarryShown = false;
            for (int i = 0; i < HarryLocInfo.Length; i++)
            {
                if (CurrPage == HarryLocInfo[i].MapIdx && string.Equals(UnrName, HarryLocInfo[i].UnrName, StringComparison.OrdinalIgnoreCase) && TagIs(HarryLocInfo[i].Tag, MarkerTag))
                {
                    HarryShown = true;
                    HarryLocX = HarryLocInfo[i].X * 640 / 800 - 32;
                    HarryLocY = HarryLocInfo[i].Y * 480 / 600 - 32;
                    break;
                }
            }
        }

        /// <summary>FEMapPage.Notify: a button with a link changes the map page.</summary>
        public bool Click(int buttonIndex)
        {
            if (CurrPage < 0 || buttonIndex < MapButtonIdx[CurrPage] || buttonIndex >= MapButtonIdx[CurrPage] + NumMapButtons[CurrPage]) return false;
            var b = Buttons[buttonIndex];
            if (b.MapLink == -1) return false;
            CurrPage = b.MapLink;
            UpdateDisplayDetails();
            return true;
        }

        /// <summary>FEMapPage.DrawBackground: the six 256×256 tiles of the current map.</summary>
        public string[] Background()
        {
            var r = new string[6];
            int p = CurrPage < 0 || CurrPage > 3 ? 1 : CurrPage;
            for (int i = 0; i < 6; i++) r[i] = $"hgame.Icons.Map{p}Texture{i + 1}";
            return r;
        }
    }

    /// <summary>
    /// Hand port of hgame.FEFolioPage's state (the wizard-card folio: Harry's gold/silver/bronze cards, page, selection):
    /// PreSwitchPage (InitHarryOwnedCards, SetCardCountData, SetInitialSelection), UpdatePageCards, UpdatePreviousNextButtons,
    /// HiliteCurrCard and the clicks of Notify. Drawing is the presentation's.
    /// </summary>
    public sealed class Hp2FolioPage
    {
        public enum ECardGroup { CardGroup_Bronze, CardGroup_Silver, CardGroup_Gold }

        public const string MissingBig = "hgame.Icons.WizCardMissingBigTexture", MissingSmall = "hgame.Icons.WizCardMissingSmallTexture";
        public const float fHARRY_CARD_SCALE = -0.5f, fSMALL_CARD_SCALE = -0.765625f, fVACANT_SMALL_CARD_SCALE = -0.53125f;
        /// <summary>SmallCardBmp[0..9] (Created): 60×60 at y 254.</summary>
        public static readonly int[] SmallCardX = { 5, 68, 131, 194, 257, 320, 383, 446, 509, 572 };
        public const int SmallCardY = 254, SmallCardSize = 60, HarryCardX = 480, HarryCardY = 50, HarryCardSize = 128;

        public readonly int[] HarrysGold = new int[11], HarrysSilver = new int[40], HarrysBronze = new int[50];
        public int nHarrysGoldCount, nHarrysSilverCount, nHarrysBronzeCount;
        public string strCardCountBronze = "", strCardCountSilver = "", strCardCountGold = "";
        public int nBronzeHealthBars, nSilverKeys;
        public ECardGroup CurrCardGroup;
        public int nCurrPage, nCurrItemOnPage, nCurrNumPages = 5;
        /// <summary>The ten small cards' textures (UpTexture) of the page.</summary>
        public readonly string[] SmallCard = new string[10];
        /// <summary>Harry's card (gold group, owned): shown at 480, 50.</summary>
        public bool HarryCardShown;
        public string HarryCardTexture;
        /// <summary>The large card, its class (layers) and description id.</summary>
        public string LargeCard = MissingBig;
        public Type LargeCardClass;
        public string DescriptionId = "";
        /// <summary>HiliteCurrCard: the glow (Style 3) and the highlighted card's scale.</summary>
        public int nCardGlowLeft, nCardGlowTop;
        public string CardGlow;
        public float fHilitedCardScale;
        public bool BackShown, ForwardShown;
        public string PreviousPageLabel = "", NextPageLabel = "";

        harry _h;
        StatusGroupWizardCards Group => _h?.managerStatus?.GetStatusGroup(typeof(StatusGroupWizardCards)) as StatusGroupWizardCards;
        StatusItemWizardCards Cards(Type item) => Group?.GetStatusItem(item) as StatusItemWizardCards;

        /// <summary>FEFolioPage.PreSwitchPage + ShowWindow (UpdateDisplayDetails).</summary>
        public void Open(harry h)
        {
            _h = h;
            InitHarryOwnedCards();
            SetCardCountData();
            SetInitialSelection();
            UpdateDisplayDetails();
        }

        void InitHarryOwnedCards()
        {
            var si = Cards(typeof(StatusItemGoldCards));
            (si as StatusItemGoldCards)?.MoveHarryCardToEnd();
            nHarrysGoldCount = 0;
            for (int i = 0; i < 11 && si != null; i++)
            {
                int id = si.GetCardId(i);
                if (id > 0 && si.IsOwnedByHarry(id)) HarrysGold[nHarrysGoldCount++] = id;
            }
            for (int i = nHarrysGoldCount; i < 11; i++) HarrysGold[i] = 0;
            si = Cards(typeof(StatusItemSilverCards));
            nHarrysSilverCount = 0;
            for (int i = 0; i < 40 && si != null; i++)
            {
                int id = si.GetCardId(i);
                if (id > 0 && si.IsOwnedByHarry(id)) HarrysSilver[nHarrysSilverCount++] = id;
            }
            for (int i = nHarrysSilverCount; i < 40; i++) HarrysSilver[i] = 0;
            si = Cards(typeof(StatusItemBronzeCards));
            nHarrysBronzeCount = 0;
            for (int i = 0; i < 50 && si != null; i++)
            {
                int id = si.GetCardId(i);
                if (id > 0) { if (si.IsOwnedByHarry(id)) HarrysBronze[nHarrysBronzeCount++] = id; }
                else i++;   // the original skips one more slot after an empty one
            }
            for (int i = nHarrysBronzeCount; i < 50; i++) HarrysBronze[i] = 0;
        }

        void SetCardCountData()
        {
            strCardCountBronze = nHarrysBronzeCount + "/" + 50;
            nBronzeHealthBars = nHarrysBronzeCount / 10;
            strCardCountSilver = nHarrysSilverCount + "/" + 40;
            nSilverKeys = nHarrysSilverCount / 10;
            strCardCountGold = nHarrysGoldCount + "/" + 11;
        }

        void SetInitialSelection()
        {
            int nCardCount = 0;
            var last = Group?.GetLastObtainedCardType() ?? StatusGroupWizardCards.ECardType.CardType_None;
            switch (last)
            {
                case StatusGroupWizardCards.ECardType.CardType_Gold: CurrCardGroup = ECardGroup.CardGroup_Gold; nCardCount = nHarrysGoldCount; nCurrNumPages = 1; break;
                case StatusGroupWizardCards.ECardType.CardType_Silver: CurrCardGroup = ECardGroup.CardGroup_Silver; nCardCount = nHarrysSilverCount; nCurrNumPages = 4; break;
                default: CurrCardGroup = ECardGroup.CardGroup_Bronze; nCardCount = nHarrysBronzeCount; nCurrNumPages = 5; break;
            }
            const int perPage = 10;
            if (CurrCardGroup == ECardGroup.CardGroup_Gold) nCurrPage = 0;
            else if (nCardCount <= 10) nCurrPage = 0;
            else if (nCardCount <= 20) nCurrPage = 1;
            else if (nCardCount <= 30) nCurrPage = 2;
            else if (nCardCount <= 40) nCurrPage = 3;
            else if (nCardCount <= 50) nCurrPage = 4;
            if (nCardCount == 0) nCurrItemOnPage = 0;
            else if (CurrCardGroup == ECardGroup.CardGroup_Gold)
                nCurrItemOnPage = (Cards(typeof(StatusItemGoldCards)) as StatusItemGoldCards)?.HaveHarryCard() == true ? 10 + 1 : nCardCount - 1;
            else if (nCardCount % perPage == 0) nCurrItemOnPage = perPage - 1;
            else nCurrItemOnPage = nCardCount % perPage - 1;
        }

        public void UpdateDisplayDetails()
        {
            UpdatePreviousNextButtons();
            UpdatePageCards();
        }

        void UpdatePreviousNextButtons()
        {
            BackShown = nCurrPage != 0;
            ForwardShown = CurrCardGroup != ECardGroup.CardGroup_Gold && nCurrPage != nCurrNumPages - 1;
            bool gold = CurrCardGroup == ECardGroup.CardGroup_Gold;
            switch (nCurrPage)
            {
                case 0: PreviousPageLabel = ""; NextPageLabel = gold ? "" : "11 - 20"; break;
                case 1: PreviousPageLabel = "1 - 10"; NextPageLabel = gold ? "" : "21 - 30"; break;
                case 2: PreviousPageLabel = "11 - 20"; NextPageLabel = gold ? "" : "31 - 40"; break;
                case 3: PreviousPageLabel = "21 - 30"; NextPageLabel = CurrCardGroup == ECardGroup.CardGroup_Bronze ? "41 - 50" : ""; break;
                case 4: PreviousPageLabel = "31 - 40"; NextPageLabel = ""; break;
                default: PreviousPageLabel = ""; NextPageLabel = ""; break;
            }
        }

        void SetLargeCardProps(Type cls)
        {
            var d = WizardCardDefaults.Of(cls);
            LargeCardClass = cls;
            LargeCard = d?.textureBig.Path ?? MissingBig;
            DescriptionId = d?.strDescriptionId ?? "";
        }

        void UpdatePageCards()
        {
            StatusItemWizardCards si = CurrCardGroup switch
            {
                ECardGroup.CardGroup_Bronze => Cards(typeof(StatusItemBronzeCards)),
                ECardGroup.CardGroup_Silver => Cards(typeof(StatusItemSilverCards)),
                _ => Cards(typeof(StatusItemGoldCards)),
            };
            LargeCard = MissingBig;
            LargeCardClass = null;
            DescriptionId = "";
            for (int i = 0; i < 10; i++)
            {
                int idx = i + nCurrPage * 10;
                int id = CurrCardGroup == ECardGroup.CardGroup_Bronze ? (idx < 50 ? HarrysBronze[idx] : 0)
                       : CurrCardGroup == ECardGroup.CardGroup_Silver ? (idx < 40 ? HarrysSilver[idx] : 0)
                       : (idx < 11 ? HarrysGold[idx] : 0);
                SmallCard[i] = MissingSmall;
                if (id != 0 && si != null)
                {
                    var cls = si.GetCardClassFromId(id);
                    if (cls != null && cls != typeof(WCPotter))
                    {
                        SmallCard[i] = WizardCardDefaults.Of(cls)?.textureBig.Path ?? MissingSmall;
                        if (i == nCurrItemOnPage) SetLargeCardProps(cls);
                    }
                }
            }
            HarryCardShown = false;
            if (CurrCardGroup == ECardGroup.CardGroup_Gold && si != null)
            {
                var d = WizardCardDefaults.Of(typeof(WCPotter));
                if (d != null && si.IsOwnedByHarry(d.Id))
                {
                    HarryCardShown = true;
                    HarryCardTexture = d.textureBig.Path;
                    if (nCurrItemOnPage == 10) SetLargeCardProps(typeof(WCPotter));
                }
            }
            HiliteCurrCard();
        }

        void HiliteCurrCard()
        {
            if (nCurrItemOnPage < 10)
            {
                nCardGlowLeft = SmallCardX[nCurrItemOnPage] - 34;
                nCardGlowTop = SmallCardY - 34;
                CardGlow = CurrCardGroup switch
                {
                    ECardGroup.CardGroup_Bronze => "hgame.Icons.CardGlowBronze",
                    ECardGroup.CardGroup_Silver => "hgame.Icons.CardGlowSilver",
                    _ => "hgame.Icons.CardGlowGold",
                };
                fHilitedCardScale = SmallCard[nCurrItemOnPage] == MissingSmall ? fVACANT_SMALL_CARD_SCALE : fSMALL_CARD_SCALE;
            }
            else
            {
                // 10 = Harry's card; SetInitialSelection gives 11 when he owns it (the large card then stays the
                // "missing" one until a card is clicked, as in the original): Harry's card glows either way.
                nCardGlowLeft = HarryCardX - 64;
                nCardGlowTop = HarryCardY - 64;
                CardGlow = "hgame.Icons.CardGlowGoldBig";
                fHilitedCardScale = fHARRY_CARD_SCALE;
            }
        }

        /// <summary>The highlighted card's place and texture (HilitedCard: a small card, or Harry's).</summary>
        public (int x, int y, string texture) Hilited()
            => nCurrItemOnPage < 10 ? (SmallCardX[nCurrItemOnPage], SmallCardY, SmallCard[nCurrItemOnPage]) : (HarryCardX, HarryCardY, HarryCardTexture);

        /// <summary>FEFolioPage.Notify (click): "forward", "back", "bronze", "silver", "gold", "harry", "card0".."card9".</summary>
        public bool Click(string id)
        {
            switch (id)
            {
                case "forward": if (!ForwardShown || nCurrPage >= nCurrNumPages - 1) return false; ++nCurrPage; break;
                case "back": if (!BackShown || nCurrPage <= 0) return false; --nCurrPage; break;
                case "bronze": if (CurrCardGroup == ECardGroup.CardGroup_Bronze) return false; CurrCardGroup = ECardGroup.CardGroup_Bronze; nCurrPage = 0; nCurrItemOnPage = 0; nCurrNumPages = 5; break;
                case "silver": if (CurrCardGroup == ECardGroup.CardGroup_Silver) return false; CurrCardGroup = ECardGroup.CardGroup_Silver; nCurrPage = 0; nCurrItemOnPage = 0; nCurrNumPages = 4; break;
                case "gold": if (CurrCardGroup == ECardGroup.CardGroup_Gold) return false; CurrCardGroup = ECardGroup.CardGroup_Gold; nCurrPage = 0; nCurrItemOnPage = 0; nCurrNumPages = 1; break;
                case "harry": if (!HarryCardShown) return false; nCurrItemOnPage = 10; break;
                default:
                    if (id == null || !id.StartsWith("card", StringComparison.Ordinal) || !int.TryParse(id.Substring(4), out int i) || i < 0 || i > 9) return false;
                    nCurrItemOnPage = i;
                    break;
            }
            UpdateDisplayDetails();
            return true;
        }
    }
}
