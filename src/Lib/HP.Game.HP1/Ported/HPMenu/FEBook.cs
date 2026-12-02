using System;
using HP.Game.HP1.Engine;
using HP.Sim;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>Hand port of HPBase.baseFEPage: a book page (localised strings from HPMenu, message boxes, key hook).</summary>
    public class baseFEPage : UWindowDialogClientWindow
    {
        public FEBook book;

        /// <summary>HPBase.baseFEPage.GetLocalizedString: [text] and [help] entries of HPMenu.</summary>
        public string GetLocalizedString(string id) => Localize("text", id, "HPMenu");
        public string GetLocalizedString(string id, out string tip) { tip = Localize("help", id, "HPMenu"); return Localize("text", id, "HPMenu"); }

        public override void Paint(Canvas canvas, float x, float y) { }
        /// <summary>Called by FEBook.ChangePage right before the page is shown.</summary>
        public virtual void PreSwitchPage() { }
        public virtual void PreOpenBook() { }

        /// <summary>HPBase.baseFEPage.doHPMessageBox: a modal box centred on the 640×480 book.</summary>
        public HPMessageBox doHPMessageBox(string msg, string textButton1, string textButton2 = "", float timeOut = 0)
        {
            var w = Root.CreateWindow<HPMessageBox>((640 - 246) / 2, (480 - 102) / 2, 246, 102, this);
            w.Setup(msg, textButton1, textButton2, timeOut);
            Root.ShowModal(w);
            return w;
        }

        /// <summary>HPBase.baseFEPage.WindowEvent: only painting while a modal box is up.</summary>
        public override void WindowEvent(WinMessage Msg, Canvas C, float X, float Y, int Key)
        {
            if (Msg == WinMessage.WM_Paint || !Root.WaitModal()) base.WindowEvent(Msg, C, X, Y, Key);
        }

        public virtual bool KeyEvent(byte Key, byte Action, float Delta) => false;

        protected static ObjRef Tex(string name) => new ObjRef("HPMenu.Icons." + name);
    }

    /// <summary>Hand port of HPBase.HPMessageBox: message, one or two buttons, optional time-out; tells its owner WindowDone.</summary>
    public class HPMessageBox : UWindowDialogClientWindow
    {
        public string Result = "";
        public UWindowButton button1, button2;
        public UWindowWrappedTextArea message;
        public bool bClosing;
        public int FrameCount;
        public float TimeOutTime, TimeOut;

        public void Setup(string set_message, string set_button1, string set_button2 = "", float setTimeOut = 0)
        {
            message = CreateControl<UWindowWrappedTextArea>(26, 27, 220 - 26, 75 - 27);
            message.Clear();
            message.TextColor = Rgb(215, 0, 215);
            message.Align = TextAlign.TA_Center;
            message.AddText(set_message);
            TimeOut = setTimeOut;
            TimeOutTime = 0;
            FrameCount = 0;
            var btn = new ObjRef("HPBase.Icons.FEMessageBoxBtn");
            if (!string.IsNullOrEmpty(set_button2))
            {
                button1 = CreateControl<UWindowButton>(32, 87, 61, 15);
                button1.DownTexture = btn; button1.OverTexture = btn;
                button1.SetText(set_button1);
                button1.Align = TextAlign.TA_Center;
            }
            button2 = CreateControl<UWindowButton>(153, 87, 61, 15);
            button2.DownTexture = btn; button2.OverTexture = btn;
            button2.SetText(!string.IsNullOrEmpty(set_button2) ? set_button2 : set_button1);
            button2.Align = TextAlign.TA_Center;
        }

        public override void Paint(Canvas canvas, float x, float y)
        {
            var t = new ObjRef("HPBase.Icons.FEMessageBoxBg");
            DrawStretchedTexture(canvas, 0, 0, USize(t), VSize(t), t);
        }

        /// <summary>HPBase.HPMessageBox.AfterPaint: the time-out starts 5 frames after opening.</summary>
        public override void AfterPaint(Canvas C, float X, float Y)
        {
            base.AfterPaint(C, X, Y);
            if (TimeOut != 0)
            {
                FrameCount++;
                if (FrameCount >= 5) { TimeOutTime = TimeSeconds + TimeOut; TimeOut = 0; }
            }
            if (TimeOutTime != 0 && TimeSeconds > TimeOutTime) { TimeOutTime = 0; Close(); }
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            base.Notify(C, E);
            if (C == null || E != DE_Click) return;
            if (C == button1 || C == button2) { Result = C.Text; Close(); }
        }

        public override void Close(bool bByParent = false)
        {
            if (bClosing) return;
            bClosing = true;
            base.Close(bByParent);
            if (!bByParent) HideWindow();
            OwnerWindow?.WindowDone(this);
        }
    }

    /// <summary>
    /// Hand port of HPMenu.FEBook (work/hp1/src/HPMenu/FEBook.uc): the menu book — background art, the pages and page
    /// changes, the back button, splash screens, opening/closing (pausing the game), Esc handling and level runs.
    /// The tab buttons are not created (the original's ShowTabs returns at once and their creation is commented out).
    /// </summary>
    public class FEBook : UWindowDialogClientWindow
    {
        public struct Background { public ObjRef p1, p2, p3, p4, p5, p6; public float durration; }

        public UWindowButton BackPageButton;
        public UWindowSmallButton DismissButton;
        public HPMessageBox ConfirmQuitGame;
        public baseFEPage MainPage, ReportPage, FolioPage, ChapterPage, SavePage, SlotPage, StoryBookPage, CreditsPage, LevSelectPage,
                          LoadPage, OptionsPage, QuidMatchPage, SplashPage, LangPage, curPage, prevPage;
        public string _URLToLoad = "";
        public bool bTravelItemsOnLoad, bShowTabs, bIsOpen, bShowBackground, bDrawLogo, bInEndGame, bShowSplash, bNewGame, bGamePlaying,
                    bCameFromStoryBook, bResolutionChanged, bPlayingQuidditch;
        public ObjRef LogoTexture1, LogoTexture2;
        public readonly Background[] SplashScreens = new Background[5];
        public int numSplashScreens = 2, curSplashScreen;
        public float fShowSplashTime;
        public UWindowWrappedTextArea StatusBarTextWindow;
        public Background BookBackground, CloudBackground, ScrollBackground, ReportBackground, SaveBackground, OptionsBackground, FolioBackground, FolioHarryBackground, curBackground;
        /// <summary>The last ChangeLevel came from a new game (bNewGame was set): the host starts without travel items.</summary>
        public bool LastTravelWasNewGame;

        static Background Pieces(string pkgGroup, string name, string suffix = "", float dur = 999999f)
        {
            ObjRef P(int i) => new ObjRef($"{pkgGroup}.{name}{i}{suffix}");
            return new Background { p1 = P(1), p2 = P(2), p3 = P(3), p4 = P(4), p5 = P(5), p6 = P(6), durration = dur };
        }

        /// <summary>HPMenu.FEBook.default: splash screens and the page backgrounds (generated scaffold defaults).</summary>
        public FEBook()
        {
            var d = new HP.Game.HP1.HPMenu.FEBook();
            Background B(HP.Game.HP1.HPMenu.FEBook.Background b) => new Background { p1 = b.p1, p2 = b.p2, p3 = b.p3, p4 = b.p4, p5 = b.p5, p6 = b.p6, durration = b.durration };
            for (int i = 0; i < SplashScreens.Length; i++) SplashScreens[i] = B(d.SplashScreens[i]);
            numSplashScreens = d.numSplashScreens;
            BookBackground = B(d.BookBackground);
            CloudBackground = B(d.CloudBackground);
            ScrollBackground = B(d.ScrollBackground);
            ReportBackground = B(d.ReportBackground);
            SaveBackground = B(d.SaveBackground);
            OptionsBackground = B(d.OptionsBackground);
            FolioBackground = B(d.FolioBackground);
            FolioHarryBackground = B(d.FolioHarryBackground);
        }

        public void SaveSelectedSlot() => (SlotPage as FESlotPage)?.SaveSelectedSlot();
        public void LoadSelectedSlot() => (SlotPage as FESlotPage)?.LoadSelectedSlot();

        /// <summary>HPMenu.FEBook.ToolTip: the status bar line at the bottom of the book.</summary>
        public override void ToolTip(string strTip)
        {
            StatusBarTextWindow.Clear();
            StatusBarTextWindow.AddText(strTip);
        }

        public override void ResolutionChanged(float W, float H) { base.ResolutionChanged(W, H); bResolutionChanged = true; }

        public string GetLocalizedString(string id) => Localize("text", id, "HPMenu");
        public string GetLocalizedString(string id, out string tip) { tip = Localize("help", id, "HPMenu"); return Localize("text", id, "HPMenu"); }

        /// <summary>HPMenu.FEBook.ChangePage: hides the old page, shows the new one, sets back button, music and background.</summary>
        public virtual void ChangePage(baseFEPage page)
        {
            // Not the original (owner 2026-11-13, feedback 2): the book's Options (main page and report page) open the
            // remake's own settings over the book instead of FEOptionsPage; the book stays on the page it was on.
            if (page != null && page == OptionsPage && ReplaceOptionsPage && Console?.Host?.Options != null)
            {
                Console.Host.Options.ShowRemakeSettings();
                return;
            }
            if (curPage != page)
            {
                prevPage = curPage;
                curPage?.HideWindow();
                curPage = page;
                if (curPage != null) { curPage.PreSwitchPage(); curPage.ShowWindow(); }
            }
            BackPageButton.ToolTipString = Localize("help", bGamePlaying ? "report_buttons_03" : "main_menu_01", "HPMenu");
            bShowBackground = true;
            // The original switch compares with every page variable: SplashPage is never created (None), so a page
            // change to "SPLASH" (None) lands in its case.
            if (curPage == SplashPage)
            {
                bShowSplash = true;
                curSplashScreen = 0;
                fShowSplashTime = SplashScreens[curSplashScreen].durration;
                ShowBackButton(false); ShowTabs(false);
            }
            else if (curPage == MainPage)
            {
                bPlayingQuidditch = false;
                // The league keeps its own copy of the flag for the referees (no console in the simulation, M4.10):
                // cleared with the book's, or a story Lev_Tut2 / Lev2_Quid1 after a practice would run as a replay.
                if (QuidMatchPage is FEQuidMatchPage qp && qp.League != null) qp.League.PlayingQuidditch = false;
                bCameFromStoryBook = false;
                bGamePlaying = false;
                bInEndGame = false;
                ShowBackButton(false); ShowTabs(false);
                Console?.Host?.SetMusic("Engine.JS_HP_Title_Screen_v2");
                curBackground = CloudBackground;
            }
            else if (curPage == ReportPage) { ShowBackButton(true); ShowTabs(true); curBackground = ReportBackground; }
            else if (curPage == FolioPage) { ShowBackButton(true); ShowTabs(true); BackPageButton.ToolTipString = Localize("help", "back_button", "HPMenu"); }
            else if (curPage == ChapterPage || curPage == SavePage) { ShowBackButton(true); ShowTabs(true); curBackground = BookBackground; }
            else if (curPage == SlotPage) { ShowBackButton(true); ShowTabs(false); curBackground = SaveBackground; }
            else if (curPage == StoryBookPage) { ShowBackButton(false); ShowTabs(false); curBackground = BookBackground; }
            else if (curPage == CreditsPage) { ShowBackButton(false); ShowTabs(false); }
            else if (curPage == LevSelectPage) { ShowBackButton(true); ShowTabs(false); curBackground = BookBackground; }
            else if (curPage == LoadPage) { ShowBackButton(true); ShowTabs(bGamePlaying); curBackground = BookBackground; }
            else if (curPage == OptionsPage)
            {
                ShowBackButton(true); ShowTabs(bGamePlaying);
                curBackground = OptionsBackground;
                BackPageButton.ToolTipString = Localize("help", "back_button", "HPMenu");
            }
            else if (curPage == QuidMatchPage) { ShowBackButton(false); ShowTabs(false); }
            else if (curPage == LangPage) { ShowBackButton(false); ShowTabs(false); bShowBackground = false; }
        }

        /// <summary>HPMenu.FEBook.ChangePagePrevious.</summary>
        public void ChangePagePrevious()
        {
            if (prevPage != null && prevPage != curPage) { ChangePage(prevPage); prevPage = null; }
        }

        /// <summary>HPMenu.FEBook.ChangePageNamed (case-insensitive names).</summary>
        public void ChangePageNamed(string name)
        {
            switch ((name ?? "").ToUpperInvariant())
            {
                case "SPLASH": ChangePage(SplashPage); break;
                case "SLOT": ChangePage(SlotPage); break;
                case "MAIN": ChangePage(MainPage); break;
                case "LEVSELECT": ChangePage(LevSelectPage); break;
                case "LOAD": ChangePage(LoadPage); break;
                case "STORYBOOKPAGE": ChangePage(StoryBookPage); break;
                case "CREDITSPAGE": ChangePage(CreditsPage); break;
                case "ENDGAME": EndGame(); break;
                case "FOLIO": ChangePage(FolioPage); break;
                case "OPTIONS": ChangePage(OptionsPage); break;
                case "REPORT": ChangePage(ReportPage); break;
                case "CHAPTER": ChangePage(ChapterPage); break;
                case "QUIDMATCH": ChangePage(QuidMatchPage); break;
                case "LANG": case "LANGUAGE": ChangePage(LangPage); break;
                // Not the original: FESavePage is in the original's code but unreachable there (its tab is commented out).
                case "SAVE": ChangePage(SavePage); break;
            }
        }

        public void ShowBackButton(bool flag) { if (flag) BackPageButton.ShowWindow(); else BackPageButton.HideWindow(); }

        /// <summary>HPMenu.FEBook.ShowTabs: returns at once in the shipped game (the tabs never show).</summary>
        public void ShowTabs(bool flag) { }

        /// <summary>HPMenu.FEBook.Tick: runs a pending level URL (RunURL) through the console, then closes the book.</summary>
        public override void Tick(float delta)
        {
            if (!string.IsNullOrEmpty(_URLToLoad))
            {
                bCameFromStoryBook = false;
                Console.bInHubFlow = bTravelItemsOnLoad;
                bool travelItems;
                LastTravelWasNewGame = bNewGame;
                if (bNewGame) { travelItems = false; bNewGame = false; }
                else travelItems = bTravelItemsOnLoad;
                string url = _URLToLoad;
                _URLToLoad = "";
                Console.ChangeLevel(url, travelItems);
                CloseBook();
            }
            if (bShowSplash) fShowSplashTime -= delta;
        }

        /// <summary>HPMenu.FEBook.Created: back button, the pages, the debug dismiss button, status bar, title art.</summary>
        public override void Created()
        {
            base.Created();
            bNewGame = false;
            BackPageButton = CreateControl<UWindowButton>(WinWidth - 75, WinHeight - 39 - 10, 75, 39);
            BackPageButton.UpTexture = new ObjRef("HPMenu.Icons.FELeftReturnUpIcon");
            BackPageButton.DownTexture = new ObjRef("HPMenu.Icons.FELeftReturnOverIcon");
            BackPageButton.OverTexture = new ObjRef("HPMenu.Icons.FELeftReturnOverIcon");
            BackPageButton.Register(this);
            BackPageButton.HideWindow();

            MainPage = Page<FEMainPage>(0, 0, 640, 480);
            SlotPage = Page<FESlotPage>(0, 0, 640, 480);
            ReportPage = Page<FEReportPage>(0, 0, 640 - 55, 480 - 40);
            FolioPage = Page<FEFolioPage>(0, 0, 640 - 60, 480 - 30);
            SavePage = Page<FESavePage>(45, 10, 528, 416);
            LevSelectPage = Page<FELevSelectPage>(45, 10, 528, 416);
            OptionsPage = Page<FEOptionsPage>(45, 10, 528, 430);
            LoadPage = Page<FELoadPage>(45, 10, 528, 416);
            StoryBookPage = Page<FEStoryBookPage>(0, 0, 640, 480);
            QuidMatchPage = Page<FEQuidMatchPage>(0, 0, 640, 480);
            // Not ported (unreachable): FEChapterPage (its tab is never shown), FESoundBrowser (debug language page).

            DismissButton = CreateControl<UWindowSmallButton>(WinWidth - 10, 0, 10, 10);
            DismissButton.SetFont(F_HPMenuLarge);

            StatusBarTextWindow = CreateControl<UWindowWrappedTextArea>(0, WinHeight - 26, 500, 26);
            StatusBarTextWindow.Clear();
            StatusBarTextWindow.AddText("");
            StatusBarTextWindow.Font = F_HPMenuLarge;
            bShowBackground = true;
            CloudBackground = new Background
            {
                p1 = new ObjRef("MenuArt.MoonTitle1"), p2 = new ObjRef("MenuArt.MoonTitle2"), p3 = new ObjRef("MenuArt.MoonTitle3"),
                p4 = new ObjRef("MenuArt.MoonTitle4"), p5 = new ObjRef("MenuArt.MoonTitle5"), p6 = new ObjRef("MenuArt.MoonTitle6"), durration = 999999f,
            };
            if (Console.bUseAsianFont || Console.bUseThaiFont) bDrawLogo = false;
            else
            {
                LogoTexture1 = new ObjRef("MenuArt.Logo1");
                LogoTexture2 = new ObjRef("MenuArt.Logo2");
                bDrawLogo = true;
            }
            curPage = null;
        }

        T Page<T>(float x, float y, float w, float h) where T : baseFEPage, new()
        {
            var p = CreateWindow<T>(x, y, w, h);
            p.book = this;
            p.HideWindow();
            return p;
        }

        /// <summary>HPMenu.FEBook.ScaleAndDraw (its scale is forced to 1).</summary>
        public void ScaleAndDraw(Canvas canvas, float x, float y, ObjRef tex)
        {
            if (tex.IsNone) return;
            DrawStretchedTexture(canvas, x, y, USize(tex), VSize(tex), tex);
        }

        /// <summary>HPMenu.FEBook.handleSplash: next splash when its time is up; after the last, the main page.</summary>
        public void handleSplash()
        {
            if (!bShowSplash) return;
            Root.DisableMouse();
            if (fShowSplashTime < 0)
            {
                curSplashScreen++;
                if (curSplashScreen >= numSplashScreens)
                {
                    ChangePageNamed("Main");
                    bShowSplash = false;
                    Root.EnableMouse();
                }
                fShowSplashTime = SplashScreens[Math.Min(curSplashScreen, SplashScreens.Length - 1)].durration;
            }
        }

        void Draw6(Canvas canvas, Background b)
        {
            ScaleAndDraw(canvas, 0, 0, b.p1); ScaleAndDraw(canvas, 256, 0, b.p2); ScaleAndDraw(canvas, 512, 0, b.p3);
            ScaleAndDraw(canvas, 0, 256, b.p4); ScaleAndDraw(canvas, 256, 256, b.p5); ScaleAndDraw(canvas, 512, 256, b.p6);
        }

        /// <summary>HPMenu.FEBook.Paint: splash or background (6 tiles of 256), logo on the title, debug marker.</summary>
        public override void Paint(Canvas canvas, float x, float y)
        {
            if (bResolutionChanged) { Root.SetScale(Root.RealWidth / 640f); bResolutionChanged = false; }
            if (bShowSplash)
            {
                handleSplash();
                if (bShowSplash) Draw6(canvas, SplashScreens[Math.Min(curSplashScreen, SplashScreens.Length - 1)]);
                else Draw6(canvas, curBackground);
            }
            else
            {
                if (bShowBackground)
                {
                    Draw6(canvas, curBackground);
                    if (curBackground.p1 == CloudBackground.p1 && bDrawLogo)
                    {
                        // FEBook.Created sets the logos' bMasked: drawn masked (palette index 0 transparent).
                        byte style = canvas.Style;
                        canvas.Style = 2;
                        ScaleAndDraw(canvas, 74, 243, LogoTexture1);
                        ScaleAndDraw(canvas, 330, 243, LogoTexture2);
                        canvas.Style = style;
                    }
                }
                else DrawStretchedTextureSegment(canvas, 0, 0, 640, 480, 0, 0, 0, 0, curBackground.p1);
                if (curPage != null && !curPage.bWindowVisible) curPage.ShowWindow();
            }
            if (Console.bDebugMode)
            {
                canvas.SetPos(0, 0);
                canvas.Font = Root.Fonts[F_Normal];
                canvas.DrawText("Debug");
            }
        }

        /// <summary>HPMenu.FEBook.OpenBook: launches UWindow (pausing a standalone game), changes page, PreOpenBook.</summary>
        public void OpenBook(string pageName = "")
        {
            if (Console.bLocked) return;
            Console.bQuickKeyEnable = false;
            Console.LaunchUWindow();
            bIsOpen = true;
            if (!string.IsNullOrEmpty(pageName)) ChangePageNamed(pageName);
            curPage?.PreOpenBook();
        }

        /// <summary>HPMenu.FEBook.CloseBook: back to the story book when it came from there, else close UWindow.</summary>
        public void CloseBook()
        {
            if (bCameFromStoryBook) OpenBook("STORYBOOKPAGE");
            else { Console.CloseUWindow(); bIsOpen = false; }
        }

        public override void WindowDone(UWindowWindow W)
        {
            if (W != ConfirmQuitGame) return;
            if (ConfirmQuitGame.Result == ConfirmQuitGame.button1?.Text)
            {
                bGamePlaying = false;
                bCameFromStoryBook = false;
                ChangePage(MainPage);
            }
            else if (bPlayingQuidditch) CloseBook();
            ConfirmQuitGame = null;
        }

        /// <summary>HPMenu.FEBook.doHPMessageBox.</summary>
        public HPMessageBox doHPMessageBox(string msg, string textButton1, string textButton2 = "", float timeOut = 0)
        {
            var w = Root.CreateWindow<HPMessageBox>((640 - 246) / 2, (480 - 102) / 2, 246, 102, this);
            w.Setup(msg, textButton1, textButton2, timeOut);
            Root.ShowModal(w);
            return w;
        }

        /// <summary>HPMenu.FEBook.EscFromConsole: Esc in the game opens the report page (Quidditch: the quit question).</summary>
        public void EscFromConsole()
        {
            if (bPlayingQuidditch)
            {
                if (Console.bLocked) return;
                Console.bQuickKeyEnable = false;
                Console.LaunchUWindow();
                ConfirmQuitGame = doHPMessageBox(GetLocalizedString("report_buttons_05"), GetLocalizedString("main_menu_09"), GetLocalizedString("main_menu_10"));
            }
            else OpenBook("REPORT");
        }

        /// <summary>HPMenu.FEBook.Notify: back button (closes the book from the report page in a game, else previous page), dismiss.</summary>
        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E != DE_Click) return;
            if (C == BackPageButton)
            {
                if (bGamePlaying && curPage == ReportPage) CloseBook();
                else ChangePagePrevious();
            }
            else if (C == DismissButton) CloseBook();
        }

        public override void WindowEvent(WinMessage Msg, Canvas C, float X, float Y, int Key)
        {
            if (Msg == WinMessage.WM_Paint || !Root.WaitModal()) base.WindowEvent(Msg, C, X, Y, Key);
        }

        /// <summary>
        /// HPMenu.FEBook.KeyEvent: nothing while a modal box is up; the page first; Esc on the folio at the end of the game
        /// goes to the credits; Esc closes the book in a game (or after a story book) and otherwise goes back one page.
        /// </summary>
        public bool KeyEvent(byte Key, byte Action, float Delta)
        {
            if (Root.ModalWindow != null && Root.WaitModal()) return false;
            if (bShowSplash && Console.bDebugMode && Action == IST.Press) { fShowSplashTime = -1; return true; }
            // Not the original (modern option, owner G1 2026-11-12): any mouse button, Space, Enter or Esc (gamepad A/Start
            // arrive as Space) shows the next splash screen; the original skips splashes only in debug mode.
            if (bShowSplash && ModernIntroAdvance && Action == IST.Press && IsIntroAdvanceKey(Key)) { fShowSplashTime = -1; return true; }
            if (curPage != null && curPage.KeyEvent(Key, Action, Delta)) return true;
            if (bInEndGame && curPage == FolioPage && Action == IST.Press && Key == IK.Escape) { ChangePageNamed("CREDITSPAGE"); return true; }
            if (Action == IST.Press && Key == IK.Escape && curPage != StoryBookPage)
            {
                if ((bGamePlaying || bCameFromStoryBook) && curPage != MainPage) { CloseBook(); return true; }
                if (curPage != MainPage) { ChangePagePrevious(); return true; }
                return true;
            }
            return false;
        }

        /// <summary>
        /// **Not the original (modern option, owner G1 2026-11-12):** the intro panels (splash screens, story-book pages)
        /// advance on any mouse button, Space, Enter or Esc (the host maps gamepad A/Start to Space). Off = the original
        /// (debug mode only).
        /// </summary>
        public bool ModernIntroAdvance = true;

        /// <summary>
        /// **Not the original (owner 2026-11-13, feedback 2: "the original in-game settings menu is no longer relevant"):**
        /// a change to the Options page opens the remake's settings (IFrontEndOptions.ShowRemakeSettings) instead.
        /// Off = the original FEOptionsPage (the side-by-side comparison with the reference recordings turns it off).
        /// </summary>
        public bool ReplaceOptionsPage = true;

        /// <summary>The keys that advance an intro panel with <see cref="ModernIntroAdvance"/>.</summary>
        public static bool IsIntroAdvanceKey(byte key) =>
            key == IK.LeftMouse || key == IK.RightMouse || key == IK.MiddleMouse || key == IK.Space || key == IK.Enter || key == IK.Escape;

        /// <summary>HPMenu.FEBook.RunURL: the level to load on the next tick (FELevSelectPage, FEStoryBookPage).</summary>
        public void RunURL(string levURL, bool bTravelItems)
        {
            bTravelItemsOnLoad = bTravelItems;
            _URLToLoad = levURL;
            bGamePlaying = true;
            bCameFromStoryBook = false;
        }

        /// <summary>HPMenu.FEBook.EndGame: the folio with the last card, then (Esc) the credits.</summary>
        public void EndGame()
        {
            bInEndGame = true;
            EnsureCredits();
            if (FolioPage is FEFolioPage fp) fp.PageNum = 6;
            ChangePage(FolioPage);
            ShowBackButton(false);
        }

        void EnsureCredits()
        {
            if (CreditsPage != null) return;
            CreditsPage = CreateWindow<FECreditsPage>(0, 0, 640, 480);
            CreditsPage.book = this;
            CreditsPage.HideWindow();
        }

        /// <summary>HPMenu.FEBook.ShowCredits.</summary>
        public void ShowCredits()
        {
            bInEndGame = true;
            EnsureCredits();
            ShowBackButton(false);
            ChangePageNamed("CREDITSPAGE");
        }

        /// <summary>HPMenu.FEBook.DoStoryBookInterlude: story book 16 is the end game; others play and fire the event when done.</summary>
        public void DoStoryBookInterlude(int StoryBookIdx, string EventWhenDone)
        {
            if (StoryBookIdx == 16) OpenBook("ENDGAME");
            else
            {
                ((FEStoryBookPage)StoryBookPage).SetStory(StoryBookIdx, "", false, EventWhenDone);
                OpenBook("STORYBOOKPAGE");
            }
        }
    }
}
