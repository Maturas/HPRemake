using System;
using HP.Game.HP1.Engine;
using HP.Sim;
using Color = HP.Game.HP1.Core.Object.Color;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>Hand port of HPMenu.FEMainPage: Start Game, Options, Quidditch, Exit (+ debug: Level Select, Language, Credits).</summary>
    public class FEMainPage : baseFEPage
    {
        public UWindowButton NewGameButton, OptionsButton, CreditsButton, ExitButton, QuidButton, LangButton, LevSelectButton;
        public UWindowSmallButton VersionButton;
        public string LegalText = "";
        public HPMessageBox ConfirmExit, QuidNotice;

        public override void BeforePaint(Canvas C, float X, float Y)
        {
            base.BeforePaint(C, X, Y);
            if (Console.bDebugMode != LevSelectButton.bWindowVisible)
            {
                if (Console.bDebugMode) { LevSelectButton.ShowWindow(); CreditsButton.ShowWindow(); }
                else { LangButton.HideWindow(); LevSelectButton.HideWindow(); CreditsButton.HideWindow(); }
            }
        }

        /// <summary>HPMenu.FEMainPage.Paint: the legal line at the bottom right.</summary>
        public override void Paint(Canvas canvas, float x, float y)
        {
            var save = canvas.Font;
            canvas.Font = Root.Fonts[0];
            TextSize(canvas, LegalText, out float w, out float h);
            Root.SetPosScaled(canvas, WinWidth - w, WinHeight - h);
            canvas.DrawText(LegalText);
            canvas.Font = save;
        }

        UWindowButton MenuButton(float x, float y, string text, string tip = null)
        {
            var b = CreateControl<UWindowButton>(x, y, 140, 25);
            b.SetFont(F_HPMenuLarge);
            b.TextColor = Rgb(250, 250, 250);
            b.bColorOver = true;
            b.OverColor = Rgb(250, 5, 5);
            b.Align = TextAlign.TA_Center;
            b.SetText(text);
            if (tip != null) b.ToolTipString = tip;
            return b;
        }

        public override void Created()
        {
            base.Created();
            float x = WinWidth / 2 - 55, y = 360;
            NewGameButton = MenuButton(x, y, GetLocalizedString("main_menu_03", out string tip), tip); y += 22;
            OptionsButton = MenuButton(x, y, GetLocalizedString("main_menu_04", out tip), tip); y += 22;
            QuidButton = MenuButton(x, y, GetLocalizedString("main_menu_05", out tip), tip); y += 22;
            ExitButton = MenuButton(x, y, GetLocalizedString("main_menu_06", out tip), tip);
            x = 20; y = 390;
            LevSelectButton = MenuButton(x, y, "Level Select", "Debug level select"); LevSelectButton.HideWindow(); y += 20;
            LangButton = MenuButton(x, y, "Language", "Debug language browser"); LangButton.HideWindow(); y += 20;
            CreditsButton = MenuButton(x, y, "Credits", ""); CreditsButton.HideWindow();
            LegalText = Localize("all", "legal_title_01", "Pickup");
            VersionButton = CreateControl<UWindowSmallButton>(WinWidth - 100, WinHeight - 30, 100, 25);
            VersionButton.SetFont(F_Normal);
            VersionButton.TextColor = Rgb(250, 250, 250);
            VersionButton.Align = TextAlign.TA_Center;
            VersionButton.SetText(""); // HPMenu.Version.default.version is empty in the shipped package
        }

        public override void WindowDone(UWindowWindow W)
        {
            if (W == ConfirmExit)
            {
                if (ConfirmExit.Result == ConfirmExit.button1?.Text) Root.DoQuitGame();
                ConfirmExit = null;
            }
            if (W == QuidNotice) QuidNotice = null;
        }

        HPMessageBox AskExit() => doHPMessageBox(GetLocalizedString("main_menu_08"), GetLocalizedString("main_menu_09"), GetLocalizedString("main_menu_10"));

        /// <summary>HPMenu.FEMainPage.KeyEvent: Esc asks whether to exit.</summary>
        public override bool KeyEvent(byte Key, byte Action, float Delta)
        {
            if (Action == IST.Press && Key == IK.Escape) ConfirmExit = AskExit();
            return false;
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E != DE_Click) return;
            if (C == NewGameButton) book.ChangePageNamed("SLOT");
            else if (C == OptionsButton) book.ChangePageNamed("options");
            else if (C == CreditsButton) { if (Console.bDebugMode) book.ShowCredits(); }
            else if (C == ExitButton) { if (Console.bDebugMode) Root.DoQuitGame(); else ConfirmExit = AskExit(); }
            else if (C == QuidButton) book.ChangePageNamed("QuidMatch");
            else if (C == LevSelectButton) book.ChangePageNamed("levselect");
        }
    }

    /// <summary>
    /// Hand port of HPMenu.FESlotPage: six save slots (thumbnail or empty slot), Resume / Replace for a used slot, a new
    /// game (story book 3, then Lev_Tut1) for an empty one; the selected slot is where savepoints and level starts save.
    /// </summary>
    public class FESlotPage : baseFEPage
    {
        public const int NUM_SAVE_SLOTS = 6, SAVE_SLOT_WIDTH = 128, SAVE_SLOT_HEIGHT = 128;
        public struct SaveSlotInfo { public bool bUsed; public UWindowButton button; }
        public readonly SaveSlotInfo[] SaveSlots = new SaveSlotInfo[NUM_SAVE_SLOTS];
        public readonly UWindowButton[] SlotNumberDisplays = new UWindowButton[NUM_SAVE_SLOTS];
        public int nSelectedSlot = -1;
        public UWindowButton WindowTitle, ResumeButton, ReplaceButton;
        public HPMessageBox ConfirmReplace;
        public GameSaveInfo info = new GameSaveInfo();
        static readonly ObjRef Empty = new ObjRef("HPMenu.Icons.SaveSlotEmptyTexture");

        public override void PreSwitchPage()
        {
            UpdateSlots();
            ResumeButton.HideWindow();
            ReplaceButton.HideWindow();
        }

        /// <summary>HPMenu.FESlotPage.UpdateSlots: each slot's GameSaveInfo; the thumbnail is the level's "SGS" bitmap from the Save folder.</summary>
        public void UpdateSlots()
        {
            for (int i = 0; i < NUM_SAVE_SLOTS; i++)
            {
                var b = SaveSlots[i].button;
                if (Console.Host != null && Console.Host.LoadGameSaveInfo(i, info))
                {
                    ObjRef t = ObjRef.None;
                    if (info.savePointID >= 0) t = Console.Host.CreateTextureFromBMP($"SGS {info.currentLevelString}{info.savePointID}.bmp");
                    if (t.IsNone) t = Console.Host.CreateTextureFromBMP($"SGS {info.currentLevelString}.bmp");
                    if (t.IsNone) t = Console.Host.CreateTextureFromBMP("DefaultGameSnap.bmp");
                    b.UpTexture = b.DownTexture = b.OverTexture = t;
                    b.TextColor = Rgb(250, 250, 250);
                    b.SetText(GetLocalizedString("select_game_03", out b.ToolTipString));
                    SaveSlots[i].bUsed = true;
                }
                else
                {
                    b.UpTexture = b.DownTexture = b.OverTexture = Empty;
                    b.TextColor = Rgb(250, 4, 30);
                    b.SetText(GetLocalizedString("select_game_02", out b.ToolTipString));
                    SaveSlots[i].bUsed = false;
                }
            }
        }

        public override void Created()
        {
            base.Created();
            WindowTitle = CreateControl<UWindowButton>(320 - 150, 30, 300, 25);
            WindowTitle.SetFont(F_HPMenuLarge);
            WindowTitle.TextColor = Rgb(250, 0, 250);
            WindowTitle.Align = TextAlign.TA_Center;
            WindowTitle.bShadowText = true;
            WindowTitle.SetText(GetLocalizedString("select_game_01"));
            WindowTitle.bNotFocusable = true;
            float x = 78, y = 90;
            for (int i = 0; i < NUM_SAVE_SLOTS; i++)
            {
                var b = CreateControl<UWindowButton>(x, y, SAVE_SLOT_WIDTH, SAVE_SLOT_HEIGHT);
                SaveSlots[i].button = b;
                var n = CreateControl<UWindowButton>(x, y - 24, 32, 32);
                n.TextColor = Rgb(255, 255, 255);
                n.Align = TextAlign.TA_Left;
                n.bShadowText = true;
                n.SetText((i + 1).ToString());
                n.SetFont(F_HPMenuLarge);
                n.bNotFocusable = true;
                SlotNumberDisplays[i] = n;
                x += SAVE_SLOT_WIDTH + 46;
                if (i == 2) { x = 78; y = 264; }
                b.SetFont(F_HPMenuLarge);
                b.TextColor = Rgb(250, 4, 30);
                b.Align = TextAlign.TA_Center;
                b.UpTexture = b.DownTexture = b.OverTexture = Empty;
                b.bShadowText = true;
                b.SetText(GetLocalizedString("select_game_02", out b.ToolTipString));
                b.DownSound = new ObjRef("HPSounds.Magic_sfx.pickups.beans_good");
            }
            y = y + 128 + 16;
            ResumeButton = CreateControl<UWindowButton>(320 - 150, y, 300, 25);
            ResumeButton.SetFont(F_HPMenuLarge);
            ResumeButton.TextColor = Rgb(215, 0, 215);
            ResumeButton.Align = TextAlign.TA_Center;
            ResumeButton.HideWindow();
            ResumeButton.bShadowText = true;
            ResumeButton.SetText(GetLocalizedString("select_game_03", out ResumeButton.ToolTipString));
            ResumeButton.DownSound = new ObjRef("HPSounds.Magic_sfx.pickups.beans_good");
            y += 30;
            ReplaceButton = CreateControl<UWindowButton>(320 - 150, y, 300, 25);
            ReplaceButton.SetFont(F_HPMenuLarge);
            ReplaceButton.TextColor = Rgb(250, 0, 250);
            ReplaceButton.Align = TextAlign.TA_Center;
            ReplaceButton.HideWindow();
            ReplaceButton.bShadowText = true;
            ReplaceButton.SetText(GetLocalizedString("select_game_04", out ReplaceButton.ToolTipString));
            ReplaceButton.DownSound = new ObjRef("HPSounds.Magic_sfx.pickups.beans_good");
            nSelectedSlot = -1;
        }

        /// <summary>HPMenu.FESlotPage.LoadSelectedSlot: "open saveN.usa" (99 without a selection), back in the hub flow, close the book.</summary>
        public void LoadSelectedSlot()
        {
            Console.Host?.OpenSave(nSelectedSlot < 0 ? 99 : nSelectedSlot);
            Console.bInHubFlow = true;
            book.bGamePlaying = true;
            book.CloseBook();
        }

        /// <summary>HPMenu.FESlotPage.SaveSelectedSlot: (the host applies the LifePotions top-up) DoLevelSave of the selected slot, else 99.</summary>
        public void SaveSelectedSlot() => Console.DoLevelSave(nSelectedSlot < 0 ? 99 : nSelectedSlot);

        public void SetSelectedSlot(int slot) => nSelectedSlot = slot;

        /// <summary>HPMenu.FESlotPage.CreateSelectedSlot: a new game — story book 3, then Lev_Tut1.</summary>
        public void CreateSelectedSlot()
        {
            book.bNewGame = true;
            ((FEStoryBookPage)book.StoryBookPage).SetStory(3, "Lev_Tut1.unr", false, "");
            book.bGamePlaying = true;
            book.ChangePageNamed("StoryBookPage");
        }

        public override void WindowDone(UWindowWindow W)
        {
            if (W != ConfirmReplace) return;
            if (ConfirmReplace.Result == ConfirmReplace.button1?.Text) CreateSelectedSlot();
            ConfirmReplace = null;
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E != DE_Click) return;
            if (C == ResumeButton) { if (nSelectedSlot >= 0) LoadSelectedSlot(); return; }
            if (C == ReplaceButton)
            {
                ConfirmReplace = doHPMessageBox(GetLocalizedString("select_game_05"), GetLocalizedString("main_menu_09"), GetLocalizedString("main_menu_10"));
                ResumeButton.HideWindow();
                ReplaceButton.HideWindow();
            }
            for (int i = 0; i < NUM_SAVE_SLOTS; i++)
            {
                if (C != SaveSlots[i].button) continue;
                nSelectedSlot = i;
                if (SaveSlots[i].bUsed) { ResumeButton.ShowWindow(); ReplaceButton.ShowWindow(); }
                else CreateSelectedSlot();
                return;
            }
        }
    }

    /// <summary>Hand port of HPMenu.FEFilePage: a grid of save files (title, picture, beans/stars/points).</summary>
    public class FEFilePage : baseFEPage
    {
        public int titleHeight = 18, pictureWidth = 80, pictureHeight = 60, pictureID;
        public GameSaveInfo info = new GameSaveInfo();
        public struct FileStruct { public int start_x, start_y; public UWindowButton Picture; public UWindowSmallButton SelectBtn; public UWindowSmallButton[] details; }
        /// <summary>Not the original: 6 entries (our slots 0..5, the slots the slot page lists) instead of the original's 8.</summary>
        public readonly FileStruct[] SaveFileDetails = new FileStruct[FESlotPage.NUM_SAVE_SLOTS];
        protected bool _infoValid;

        public virtual void CreateFileDetails(int i) { }
        public virtual void ShowFileDetails(int i) { }
        public virtual void SelectFile(int i) { }

        public override void Created()
        {
            base.Created();
            int rows = SaveFileDetails.Length / 2;
            for (int i = 0; i < rows; i++)
                for (int j = 0; j < 2; j++)
                {
                    int xx = i * 2 + j;
                    ref var f = ref SaveFileDetails[xx];
                    f.start_x = (int)(WinWidth * j / 2 + 20);
                    f.start_y = i * 84 + 28;
                    f.SelectBtn = CreateControl<UWindowSmallButton>(f.start_x, f.start_y, 120, titleHeight);
                    f.SelectBtn.SetFont(F_Bold);
                    f.SelectBtn.TextColor = Rgb(60, 60, 60);
                    f.SelectBtn.Align = TextAlign.TA_Left;
                    CreateFileDetails(xx);
                    f.Picture = CreateControl<UWindowButton>(f.start_x, f.start_y + titleHeight, pictureWidth, pictureHeight);
                    f.Picture.bStretched = true; // Not the original: our thumbnails are the 128×128 slot bitmaps, shown in the 80×60 picture
                    f.details = new UWindowSmallButton[3];
                    for (int k = 0; k < 3; k++)
                    {
                        var d = CreateControl<UWindowSmallButton>(f.start_x + 80 + 20, f.start_y + titleHeight + 20 * k, 100, 20);
                        d.SetFont(F_Bold);
                        d.TextColor = Rgb(80, 80, 80);
                        d.Align = TextAlign.TA_Left;
                        f.details[k] = d;
                    }
                }
        }

        public override void Notify(UWindowDialogControl Ctrl, byte msg)
        {
            if (msg != DE_Click) return;
            for (int i = 0; i < SaveFileDetails.Length; i++)
                if (!SaveFileDetails[i].SelectBtn.bDisabled && (SaveFileDetails[i].SelectBtn == Ctrl || SaveFileDetails[i].Picture == Ctrl))
                    SelectFile(i);
        }

        /// <summary>HPMenu.FEFilePage.ShowWindowFile: one entry from the slot's GameSaveInfo.</summary>
        public void ShowWindowFile(int i)
        {
            ref var f = ref SaveFileDetails[i];
            _infoValid = Console.Host != null && Console.Host.LoadGameSaveInfo(i, info);
            if (_infoValid)
            {
                f.SelectBtn.SetText(info.currentLevelString);
                var t = Console.Host.CreateTextureFromBMP($"SGS {info.currentLevelString}.bmp");
                if (t.IsNone) t = Console.Host.CreateTextureFromBMP("DefaultGameSnap.bmp");
                f.Picture.UpTexture = f.Picture.DownTexture = f.Picture.OverTexture = t;
                f.details[0].SetText(info.numBeans + " Beans");
                f.details[1].SetText(info.numStars + " Stars");
                f.details[2].SetText(info.numPoints + " Points");
            }
            else
            {
                f.SelectBtn.Text = "";
                f.Picture.UpTexture = f.Picture.DownTexture = f.Picture.OverTexture = ObjRef.None;
                foreach (var d in f.details) d.SetText("");
            }
            ShowFileDetails(i);
        }

        public override void ShowWindow()
        {
            for (int i = 0; i < SaveFileDetails.Length; i++) ShowWindowFile(i);
            base.ShowWindow();
        }
    }

    /// <summary>Hand port of HPMenu.FELoadPage: loads the picked file and closes the book.</summary>
    public class FELoadPage : FEFilePage
    {
        public override void SelectFile(int i)
        {
            Console.bInHubFlow = true;
            Console.Host?.OpenSave(i);
            book.bGamePlaying = true;
            book.CloseBook();
        }

        public override void ShowFileDetails(int i) => SaveFileDetails[i].SelectBtn.bDisabled = !_infoValid;
    }

    /// <summary>
    /// Hand port of HPMenu.FESavePage: saves into the picked slot. **Not the original**: reachable from the report page
    /// (the original has the page but its tab is commented out, so HP1 only saves at savepoints and level starts).
    /// </summary>
    public class FESavePage : FEFilePage
    {
        public override void SelectFile(int i)
        {
            Console.DoLevelSave(i);
            if (book.SlotPage is FESlotPage sp) sp.SetSelectedSlot(i); // Not the original: later automatic saves go to this slot too
            ShowWindowFile(i);
        }

        public override void ShowFileDetails(int i)
        {
            if (string.IsNullOrEmpty(SaveFileDetails[i].SelectBtn.Text)) SaveFileDetails[i].SelectBtn.SetText("Save Game");
        }
    }

    /// <summary>
    /// Hand port of HPMenu.FEReportPage: the in-game page (Esc): bean/card/point badges, the four house-point sand timers
    /// (filling over 2 s), Quit (question, then the main page), Options, Wizard cards.
    /// </summary>
    public class FEReportPage : baseFEPage
    {
        public float TimePassed;
        public int cardX = 8, cardY = 75, maxPoints = 400;
        public struct HousePointAnimData { public float StartTime; public ObjRef Sand; public float sandPosX; public int numPoints; }
        public readonly HousePointAnimData[] housePoints = new HousePointAnimData[4];
        public UWindowButton QuitButton, OptionsButton, FolioButton, QuitLabel, BeanBadge, PointBadge, CardBadge;
        public UWindowLabelControl OptionsLabel, FolioLabel, numBeansLabel, numCardsLabel, numPointsLabel;
        public HPMessageBox ConfirmQuit;
        /// <summary>Not the original: save (FESavePage) and back to our launcher, both labelled on the page.</summary>
        public UWindowSmallButton SaveGameButton, LauncherButton;

        UWindowButton Badge(float x, ObjRef t)
        {
            var b = CreateControl<UWindowButton>(x, 62, 128, 128);
            b.UpTexture = b.DownTexture = b.OverTexture = t;
            return b;
        }

        UWindowButton RoundButton(float x, string colour)
        {
            var b = CreateControl<UWindowButton>(x, 354, 64, 64);
            b.UpTexture = Tex(colour + "UpTexture"); b.DownTexture = Tex(colour + "DownTexture"); b.OverTexture = Tex(colour + "OverTexture");
            return b;
        }

        UWindowLabelControl Label(float x, float y, float w, string text)
        {
            var l = CreateControl<UWindowLabelControl>(x, y, w, 25);
            l.SetFont(F_HPMenuLarge);
            l.TextColor = Rgb(215, 0, 215);
            l.Align = TextAlign.TA_Center;
            l.bShadowText = true;
            l.SetText(text);
            return l;
        }

        public override void Created()
        {
            housePoints[0].Sand = Tex("BookReportBlueSand");
            housePoints[1].Sand = Tex("BookReportYellowSand");
            housePoints[2].Sand = Tex("BookReportGreenSand");
            housePoints[3].Sand = Tex("BookReportRedSand");
            housePoints[0].sandPosX = 102;
            housePoints[1].sandPosX = housePoints[0].sandPosX + 64;
            housePoints[2].sandPosX = housePoints[1].sandPosX + 64;
            housePoints[3].sandPosX = housePoints[2].sandPosX + 65;
            maxPoints = Console.Host?.Player?.maxPointsPerHouse ?? 400;
            BeanBadge = Badge(31, Tex("BeanBadgeTexture")); BeanBadge.DownSound = ObjRef.None; BeanBadge.bNotFocusable = true;
            CardBadge = Badge(246, Tex("CardBadgeTexture"));
            PointBadge = Badge(466, Tex("PointBadgeTexture")); PointBadge.DownSound = ObjRef.None; PointBadge.bNotFocusable = true;
            QuitButton = RoundButton(107, "Blue");
            QuitLabel = CreateControl<UWindowButton>(107 + 32 - 90, 354 + 62, 180, 25);
            QuitLabel.SetFont(F_HPMenuLarge);
            QuitLabel.TextColor = Rgb(215, 0, 215);
            QuitLabel.Align = TextAlign.TA_Center;
            QuitLabel.bShadowText = true;
            QuitLabel.bNotFocusable = true;
            QuitLabel.SetText(GetLocalizedString("report_buttons_04", out QuitButton.ToolTipString));
            OptionsButton = RoundButton(286, "Green");
            OptionsLabel = Label(286 + 32 - 50, 354 + 62, 100, GetLocalizedString("report_buttons_02", out OptionsButton.ToolTipString));
            FolioButton = RoundButton(450, "Purple");
            FolioLabel = Label(450 + 32 - 50, 354 + 62, 100, GetLocalizedString("report_buttons_01", out FolioButton.ToolTipString));
            numBeansLabel = Count(BeanBadge.WinLeft + 45, BeanBadge.WinTop + 69);
            numCardsLabel = Count(CardBadge.WinLeft + 45, numBeansLabel.WinTop);
            numPointsLabel = Count(PointBadge.WinLeft + 45, numBeansLabel.WinTop);

            // Not the original: two small labelled buttons (top right of the page).
            SaveGameButton = Small(WinWidth - 190, 8, "Save game (remake)");
            LauncherButton = Small(WinWidth - 190, 26, "Quit to launcher (remake)");
        }

        UWindowSmallButton Small(float x, float y, string text)
        {
            var b = CreateControl<UWindowSmallButton>(x, y, 180, 16);
            b.SetFont(F_Bold);
            b.TextColor = Rgb(80, 5, 100);
            b.bColorOver = true;
            b.OverColor = Rgb(250, 5, 5);
            b.Align = TextAlign.TA_Right;
            b.SetText(text);
            return b;
        }

        UWindowLabelControl Count(float x, float y)
        {
            var l = CreateControl<UWindowLabelControl>(x, y, 40, 20);
            l.Align = TextAlign.TA_Center;
            l.SetFont(F_HPMenuLarge);
            l.bAlwaysOnTop = true;
            return l;
        }

        /// <summary>HPMenu.FEReportPage.DrawSandTimer: the bottle fills to numPoints/maxPoints over 2 s, the number below counts up.</summary>
        public void DrawSandTimer(Canvas canvas, int i, float time)
        {
            const int bottleIntlHeight = 256;
            const float bottle_intl_x = 23, bottle_intl_y = 1, bottle_y = 50;
            float done = time / 2;
            float toDo = maxPoints > 0 ? (float)housePoints[i].numPoints / maxPoints : 0;
            if (done > toDo) done = toDo;
            float amountLeft = bottleIntlHeight - done * bottleIntlHeight;
            Root.SetPosScaled(canvas, cardX + housePoints[i].sandPosX - bottle_intl_x, cardY + bottle_y + amountLeft);
            float tmp = bottle_intl_y + amountLeft;
            Root.DrawTileScaled(canvas, housePoints[i].Sand, 256, 256f - tmp, 0, tmp, 256, 256f - tmp);
            Root.SetPosScaled(canvas, cardX + housePoints[i].sandPosX + 96, cardY + 152);
            var save = canvas.DrawColor;
            canvas.DrawColor = Rgb(0, 0, 0);
            canvas.Font = Root.Fonts[F_HPMenuLarge];
            canvas.DrawText(((int)(done * maxPoints)).ToString());
            canvas.DrawColor = save;
        }

        public override void Paint(Canvas canvas, float x, float y)
        {
            for (int i = 0; i < housePoints.Length; i++)
                if (housePoints[i].StartTime >= 0 && housePoints[i].StartTime < TimePassed)
                    DrawSandTimer(canvas, i, TimePassed - housePoints[i].StartTime);
        }

        public override void Tick(float DeltaTime) => TimePassed += DeltaTime;

        /// <summary>HPMenu.FEReportPage.ShowWindow: restart the animation and read Harry's numbers.</summary>
        public override void ShowWindow()
        {
            TimePassed = 0;
            base.ShowWindow();
            var h = Console.Host?.Player;
            housePoints[0].numPoints = h?.HousePointsRavenclaw ?? 0;
            housePoints[1].numPoints = h?.HousePointsHufflepuff ?? 0;
            housePoints[2].numPoints = h?.HousePointsSlytherin ?? 0;
            housePoints[3].numPoints = h?.HousePointsGryffindor ?? 0;
            numBeansLabel.SetText((h?.numBeans ?? 0).ToString());
            numPointsLabel.SetText((h?.HousePointsHarry ?? 0).ToString());
            numCardsLabel.SetText((h?.NumCards ?? 0) + "/25");
        }

        public override void PreOpenBook() => ShowWindow();

        public override void WindowDone(UWindowWindow W)
        {
            if (W != ConfirmQuit) return;
            if (ConfirmQuit.Result == GetLocalizedString("main_menu_09"))
            {
                (book.SlotPage as FESlotPage)?.SetSelectedSlot(-1);
                book.ChangePageNamed("MAIN");
            }
            ConfirmQuit = null;
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E != DE_Click) return;
            if (C == QuitButton)
                ConfirmQuit = doHPMessageBox(GetLocalizedString("report_buttons_05"), GetLocalizedString("main_menu_09"), GetLocalizedString("main_menu_10"));
            else if (C == OptionsButton) book.ChangePageNamed("OPTIONS");
            else if (C == FolioButton || C == CardBadge) book.ChangePageNamed("FOLIO");
            else if (C == SaveGameButton) book.ChangePageNamed("SAVE");
            else if (C == LauncherButton) Root.DoQuitGame();
        }
    }

    /// <summary>Player 1's wizard cards for the folio (baseHarry.WizardCards[0..24]: ID, bHasCard). Optional beside <see cref="IFrontEndPlayer"/>.</summary>
    public interface IFrontEndCards
    {
        /// <summary>baseHarry.WizardCards[i] (i = 0..24): true when Harry has it; <paramref name="id"/> = the card's ID.</summary>
        bool WizardCard(int i, out int id);
    }

    /// <summary>
    /// Hand port of HPMenu.FEFolioPage (work/hp1/src/HPMenu/FEFolioPage.uc): the wizard-card folio. Seven pages: pages 1-6
    /// show four small cards each (baseHarry.WizardCards[PageNum*4 + i], the missing-card picture when not owned) and the
    /// selected card big with its text (HPMenu.int wizard_card_new_NN); page 7 is Harry's own card (WizardCards[24]) on the
    /// Harry background, or the objective text (Pickup2.int harry_potter_card_objective). Arrows page, "n / 7" below.
    /// Card art: HPMenu.Icons.WizCard&lt;Name&gt;Big/SmallTexture by card ID (GetBigTexture/GetSmallTexture).
    /// </summary>
    public class FEFolioPage : baseFEPage
    {
        public int PageNum;
        public int selectedCardID = -1;
        public Color PurpleColour, purpleBright;
        public UWindowWrappedTextArea WizardDescription;
        public UWindowButton LargeCardBmp, ForwardButton, BackButton;
        public readonly UWindowButton[] SmallCardBmp = new UWindowButton[4];
        public readonly int[] wizardIDs = new int[4];
        public UWindowLabelControl TitleLabel;

        static readonly System.Collections.Generic.Dictionary<int, string> CardNames = new System.Collections.Generic.Dictionary<int, string>
        {
            [101] = "Dumbledore", [2] = "Cornelius", [69] = "Bertie", [17] = "Morgan", [41] = "Godric", [72] = "Helga",
            [49] = "Elladora", [1] = "Merlin", [10] = "Burdock", [18] = "Uric", [57] = "Gifford", [83] = "Roderic",
            [100] = "Harry", [82] = "Rowena", [19] = "Newt", [8] = "Derwent", [48] = "Salizar", [47] = "Edgar",
            [28] = "Tilly", [37] = "Cassandra", [24] = "Adalbert", [62] = "Ignatia", [96] = "Hengist", [35] = "Bowman", [11] = "Herpo",
        };

        /// <summary>HPMenu.FEFolioPage.GetBigTexture.</summary>
        public static ObjRef GetBigTexture(int id) => CardNames.TryGetValue(id, out var n) ? Tex("WizCard" + n + "BigTexture") : ObjRef.None;
        /// <summary>HPMenu.FEFolioPage.GetSmallTexture.</summary>
        public static ObjRef GetSmallTexture(int id) => CardNames.TryGetValue(id, out var n) ? Tex("WizCard" + n + "SmallTexture") : ObjRef.None;

        static readonly System.Collections.Generic.Dictionary<int, string> CardText = new System.Collections.Generic.Dictionary<int, string>
        {
            [24] = "11", [29] = "13", [69] = "23", [35] = "14", [10] = "02", [37] = "15", [2] = "10", [8] = "25", [101] = "04b",
            [47] = "18", [49] = "20", [57] = "21", [41] = "17", [4] = "16", [100] = "03", [72] = "24", [96] = "28", [11] = "05",
            [62] = "22", [1] = "01", [12] = "06", [17] = "07", [19] = "09", [83] = "27", [82] = "26", [48] = "19", [28] = "12", [18] = "08",
        };

        /// <summary>HPMenu.FEFolioPage.GetWizardText: the card's HPMenu.int text (wizard_card_new_NN), "" for unknown IDs.</summary>
        public string GetWizardText(int id) => CardText.TryGetValue(id, out var n) ? GetLocalizedString("wizard_card_new_" + n) : "";

        public override void Created()
        {
            base.Created();
            var d = new HP.Game.HP1.HPMenu.FEFolioPage();
            PurpleColour = Rgb(d.PurpleColour.R, d.PurpleColour.G, d.PurpleColour.B);
            purpleBright = Rgb(d.purpleBright.R, d.purpleBright.G, d.purpleBright.B);
            const int arrowY = 400;
            PageNum = 0;
            selectedCardID = -1;
            LargeCardBmp = CreateWindow<UWindowButton>(182, 31, 256, 256);
            LargeCardBmp.DownSound = ObjRef.None;
            LargeCardBmp.bNotFocusable = true;
            WizardDescription = CreateControl<UWindowWrappedTextArea>(236 - 25, 315, 210, 150);
            WizardDescription.Clear();
            WizardDescription.Font = F_HPMenuLarge; // SetAbsoluteFont(Font'FontHPMenuLarge')
            SmallCardBmp[0] = CreateWindow<UWindowButton>(49, 130, 128, 128);
            SmallCardBmp[1] = CreateWindow<UWindowButton>(49, 268, 128, 128);
            SmallCardBmp[2] = CreateWindow<UWindowButton>(449, 131, 128, 128);
            SmallCardBmp[3] = CreateWindow<UWindowButton>(451, 268, 128, 128);
            foreach (var b in SmallCardBmp) b.Register(this);
            ForwardButton = CreateWindow<UWindowButton>(485, arrowY, 64, 40);
            ForwardButton.Register(this);
            ForwardButton.UpTexture = Tex("FERightArrowUpIcon");
            ForwardButton.DownTexture = Tex("FERightArrowOverIcon");
            ForwardButton.OverTexture = Tex("FERightArrowOverIcon");
            BackButton = CreateWindow<UWindowButton>(80, arrowY, 64, 40);
            BackButton.Register(this);
            BackButton.UpTexture = Tex("FELeftArrowUpIcon");
            BackButton.DownTexture = Tex("FELeftArrowOverIcon");
            BackButton.OverTexture = Tex("FELeftArrowOverIcon");
            TitleLabel = CreateControl<UWindowLabelControl>(240, 14, 160, 1);
            TitleLabel.SetText(GetLocalizedString("report_buttons_01"));
            TitleLabel.SetFont(F_HPMenuLarge);
            TitleLabel.TextColor = PurpleColour;
            TitleLabel.Align = TextAlign.TA_Center;
        }

        /// <summary>HPMenu.FEFolioPage.ShowWindow: no selection, read Harry's cards.</summary>
        public override void ShowWindow()
        {
            selectedCardID = -1;
            UpdateDisplayDetails();
            base.ShowWindow();
        }

        public override void PreOpenBook() => ShowWindow();

        bool Card(int i, out int id)
        {
            id = -1;
            if (Console.Host?.Player is IFrontEndCards c) return c.WizardCard(i, out id);
            return false;
        }

        static void SetTextures(UWindowButton b, ObjRef t) { b.UpTexture = t; b.DownTexture = t; b.OverTexture = t; }

        /// <summary>HPMenu.FEFolioPage.DisplayNormalPage.</summary>
        public void DisplayNormalPage()
        {
            for (int i = 0; i < SmallCardBmp.Length; i++)
            {
                int wizardNum = PageNum * 4 + i;
                wizardIDs[i] = Card(wizardNum, out int id) ? id : -1;
                SetTextures(SmallCardBmp[i], wizardIDs[i] != -1 ? GetSmallTexture(wizardIDs[i]) : Tex("WizCardMissingSmallTexture"));
            }
            WizardDescription.Clear();
            ObjRef big;
            if (selectedCardID != -1)
            {
                big = GetBigTexture(selectedCardID);
                WizardDescription.AddText(GetWizardText(selectedCardID));
            }
            else big = Tex("WizCardMissingBigTexture");
            SetTextures(LargeCardBmp, big);
            book.curBackground = book.FolioBackground;
        }

        /// <summary>HPMenu.FEFolioPage.DisplayHarryPage.</summary>
        public void DisplayHarryPage()
        {
            bool has = Card(24, out int harryID);
            foreach (var b in SmallCardBmp) SetTextures(b, ObjRef.None);
            book.curBackground = book.FolioHarryBackground;
            WizardDescription.Clear();
            ObjRef big;
            if (has)
            {
                WizardDescription.AddText(GetWizardText(harryID));
                big = GetBigTexture(harryID);
                selectedCardID = harryID;
            }
            else
            {
                WizardDescription.AddText(Localize("all", "harry_potter_card_objective", "Pickup2"));
                big = Tex("WizCardMissingBigTexture");
            }
            SetTextures(LargeCardBmp, big);
        }

        /// <summary>HPMenu.FEFolioPage.UpdateDisplayDetails.</summary>
        public void UpdateDisplayDetails()
        {
            BackButton.bDisabled = PageNum == 0;
            ForwardButton.bDisabled = PageNum == 6;
            if (PageNum == 6) DisplayHarryPage();
            else DisplayNormalPage();
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E != DE_Click) return;
            if (C == ForwardButton) { if (PageNum < 6) { PageNum++; UpdateDisplayDetails(); } return; }
            if (C == BackButton) { if (PageNum > 0) { PageNum--; UpdateDisplayDetails(); } return; }
            for (int i = 0; i < SmallCardBmp.Length; i++)
                if (SmallCardBmp[i] == C)
                {
                    selectedCardID = wizardIDs[i];
                    UpdateDisplayDetails();
                    return;
                }
        }

        /// <summary>HPMenu.FEFolioPage.Paint: "n / 7" at x 305 (the original measures the string before filling it, so w = 0), y 440.</summary>
        public override void Paint(Canvas canvas, float x, float y)
        {
            base.Paint(canvas, x, y);
            float w = 0, h = 0;
            string pageDetails = "";
            canvas.TextSize(pageDetails, ref w, ref h);
            Root.SetPosScaled(canvas, 305 - w / 2, 440);
            canvas.Font = Root.Fonts[F_HPMenuLarge];
            canvas.DrawColor = purpleBright;
            pageDetails = (PageNum + 1) + " / 7";
            canvas.DrawText(pageDetails);
        }
    }

    /// <summary>Hand port of HPMenu.FECreditsPage: black page with the scrolling credits; Esc or Space returns to the main page.</summary>
    public class FECreditsPage : baseFEPage
    {
        public HPCreditsControl CreditsTextWindow;

        public override void Created()
        {
            if (CreditsTextWindow == null) CreditsTextWindow = CreateControl<HPCreditsControl>(50, 10, WinWidth - 100, WinHeight - 20);
        }

        public override void Paint(Canvas C, float MouseX, float MouseY)
        {
            DrawStretchedTexture(C, 0, 0, 640, 480, new ObjRef("UWindow.BlackTexture"));
            base.Paint(C, MouseX, MouseY);
        }

        public override bool KeyEvent(byte Key, byte Action, float Delta)
        {
            if (Action == IST.Press && (Key == IK.Escape || Key == IK.Space)) { book.ChangePageNamed("MAIN"); return true; }
            return false;
        }

        public override void ShowWindow() { CreditsTextWindow.Reset(); base.ShowWindow(); }
    }

    /// <summary>Hand port of HPMenu.HPCreditsControl: HPCredits [all] CREDITS_n lines scrolling up at 30 units/s ("/B" bold, "/Q" end).</summary>
    public class HPCreditsControl : UWindowDialogControl
    {
        float _StartTime = -1, _FirstVisibleCreditYDelta;
        int _FirstVisibleCreditIdx;

        /// <summary>HPMenu.HPCreditsControl.default.TextColor = white.</summary>
        public HPCreditsControl() { TextColor = Rgb(255, 255, 255); }

        public override void Created() { base.Created(); _StartTime = -1; bAlwaysOnTop = true; }
        public void Reset() => _StartTime = -1;

        public override void Paint(Canvas C, float MouseX, float MouseY)
        {
            if (_StartTime < 0) { _StartTime = TimeSeconds; _FirstVisibleCreditIdx = 0; _FirstVisibleCreditYDelta = 0; }
            C.DrawColor = TextColor;
            float y = WinHeight - (TimeSeconds - _StartTime) * 30f, yDelta = _FirstVisibleCreditYDelta;
            int idx = _FirstVisibleCreditIdx;
            bool done = false;
            for (int guard = 0; !done && guard < 2000; guard++)
            {
                C.Font = Root.Fonts[2];
                string s = Localize("all", "CREDITS_" + idx, "HPCredits");
                if (s.StartsWith("<", StringComparison.Ordinal)) { done = true; s = ""; } // missing key: past the end
                if (s.StartsWith("/", StringComparison.Ordinal) && s.Length > 1)
                {
                    char k = char.ToUpperInvariant(s[1]);
                    if (k == 'Q') { done = true; s = ""; }
                    else if (k == 'B') { C.Font = Root.Fonts[3]; s = s.Substring(2); }
                }
                float lw, lh;
                if (s.Length > 0) { TextSize(C, s, out lw, out lh); ClipText(C, (WinWidth - lw) / 2, y + yDelta, s); }
                else TextSize(C, "A", out lw, out lh);
                yDelta += lh;
                idx++;
                if (y + yDelta < 0) { _FirstVisibleCreditIdx = idx; _FirstVisibleCreditYDelta = yDelta; }
                if (y + yDelta > WinHeight) done = true;
            }
            if (y + yDelta < 0) _StartTime = -1;
        }
    }

    /// <summary>Hand port of HPMenu.FELevSelectPage (debug): chapters of level buttons (scaffold defaults); a level with a story book plays it first.</summary>
    public class FELevSelectPage : baseFEPage
    {
        public struct MyButtonDefinition { public string name; public Core.Object.Color col; public string levURL; public int StoryBookIdx; public UWindowButton button; }
        public readonly MyButtonDefinition[] levSelectButtonsDef = new MyButtonDefinition[60];

        public FELevSelectPage()
        {
            var d = new HP.Game.HP1.HPMenu.FELevSelectPage();
            for (int i = 0; i < 60; i++)
            {
                var s = d.levSelectButtonsDef[i];
                levSelectButtonsDef[i] = new MyButtonDefinition { name = s.Name ?? "", col = s.col, levURL = s.levURL ?? "", StoryBookIdx = s.StoryBookIdx };
            }
        }

        public override void Created()
        {
            base.Created();
            const float colWidth = 256;
            float x = 20, y = 20;
            bool second = false;
            for (int i = 10; i < 60; i++)
            {
                if (i % 10 == 0)
                {
                    y += 15;
                    var h = CreateWindow<UWindowButton>(second ? x : x + 128, y, 128, 18);
                    h.SetFont(F_HPMenuLarge);
                    h.TextColor = Rgb(0, 0, 0);
                    h.SetText("Chapter " + i / 10);
                    h.bNotFocusable = true;
                    y += 20;
                }
                if (levSelectButtonsDef[i].name.Length > 0)
                {
                    var b = CreateWindow<UWindowButton>(x, y, colWidth, 18);
                    b.Register(this);
                    b.SetFont(F_HPMenuLarge);
                    b.TextColor = levSelectButtonsDef[i].col;
                    b.SetText(levSelectButtonsDef[i].name);
                    levSelectButtonsDef[i].button = b;
                    y += 18;
                }
                if (y > WinHeight - 80 && !second) { y = 20; x += colWidth; second = true; }
            }
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            base.Notify(C, E);
            if (E != DE_Click) return;
            var slot = book.SlotPage as FESlotPage;
            if (C == levSelectButtonsDef[56].button && C != null) { slot?.SetSelectedSlot(9); slot?.LoadSelectedSlot(); }
            for (int i = 10; i < 60; i++)
            {
                var d = levSelectButtonsDef[i];
                if (d.name.Length == 0 || d.button != C) continue;
                if (d.name == "Exit") Root.DoQuitGame();
                if (d.levURL.Length == 0) continue;
                slot?.SetSelectedSlot(9);
                if (d.StoryBookIdx != -1)
                {
                    ((FEStoryBookPage)book.StoryBookPage).SetStory(d.StoryBookIdx, d.levURL, false, "");
                    book.ChangePageNamed("StoryBookPage");
                }
                else book.RunURL(d.levURL, true);
            }
        }
    }
}
