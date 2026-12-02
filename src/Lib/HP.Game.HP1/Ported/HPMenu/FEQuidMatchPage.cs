using System;
using HP.Game.HP1.Engine;
using HP.Game.HP1.Quidditch;
using HP.Sim;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>
    /// Hand port of HPMenu.FEQuidMatchPage (work/hp1/src/HPMenu/FEQuidMatchPage.uc, M4.10): the book's Quidditch page —
    /// START (broomstick practice / Quidditch league buttons, greyed while locked), INSTRUCTIONS, MATCHUP (this round's two
    /// matches, or the final), RESULTS (both matches' scores and the standings: wins, losses, points) and FINALRESULTS (the
    /// champion's crest). The league's state and rules are <see cref="QuidLeague"/> (HP.Game.HP1.Quidditch, the page logic as
    /// data, shared with Hub2.QuidditchReferee, which calls FinishGame at the end of a league match); this page draws it and
    /// turns its buttons into the league's calls.
    /// Not the original (structure): the league state lives in <see cref="League"/> (default: the process-wide
    /// QuidLeague.Default the simulation also uses) instead of in this page object.
    /// </summary>
    public class FEQuidMatchPage : baseFEPage
    {
        public UWindowButton ForwardButton, BackButton, StartPracticeButton, StartMatchButton, PageTitle;
        public UWindowWrappedTextArea StartTextWindow;
        public HPMessageBox ConfirmQuit;
        public string WString = "", LString = "", PtsString = "";
        /// <summary>The league this page shows (the simulation's league object; QuidLeague.Of(world) defaults to it).</summary>
        public QuidLeague League = QuidLeague.Default;

        static ObjRef Icon(string n) => new ObjRef("HPMenu.Icons." + n);

        /// <summary>HPMenu.FEQuidMatchPage.UnlockQuidditch: the league's unlock level and the two start buttons' art.</summary>
        public void UnlockQuidditch(string name)
        {
            League.UnlockQuidditch(name);
            UpdateButtonArt();
        }

        void UpdateButtonArt()
        {
            var t = League.Unlocked > 0 ? Icon("BroomstickPracticeTexture") : Icon("BroomstickPracticeLockedTexture");
            StartPracticeButton.UpTexture = StartPracticeButton.DownTexture = StartPracticeButton.OverTexture = t;
            t = League.Unlocked > 1 ? Icon("QuidLeagueTexture") : Icon("QuidLeagueLockedTexture");
            StartMatchButton.UpTexture = StartMatchButton.DownTexture = StartMatchButton.OverTexture = t;
            FitToArt(StartPracticeButton, 320 - 128);
            FitToArt(StartMatchButton, 320 + 128);
        }

        /// <summary>
        /// Not the original (host detail): the start buttons are sized from their art in Created (USize/VSize); when the
        /// host has not decoded that texture yet the size is 0 and the button cannot be clicked, so the size is taken again
        /// once the art is known (centred on the original's x as Created does).
        /// </summary>
        void FitToArt(UWindowButton b, float cx)
        {
            int w = USize(b.UpTexture), h = VSize(b.UpTexture);
            if (w <= 0 || h <= 0 || (b.WinWidth == w && b.WinHeight == h)) return;
            b.WinWidth = w; b.WinHeight = h; b.WinLeft = cx - w / 2f;
        }

        UWindowButton StartButton(float cx, float y, ObjRef t)
        {
            var b = CreateControl<UWindowButton>(cx - USize(t) / 2f, y, USize(t), VSize(t));
            b.SetFont(F_HPMenuLarge);
            b.TextColor = Rgb(200, 200, 200);
            b.Align = TextAlign.TA_Center;
            b.UpTexture = b.DownTexture = b.OverTexture = t;
            return b;
        }

        /// <summary>HPMenu.FEQuidMatchPage.Created: arrows, instructions text, the two start buttons, the title, W/L/Pts.</summary>
        public override void Created()
        {
            base.Created();
            ForwardButton = CreateControl<UWindowButton>(WinWidth - 68, WinHeight - 44, 64, 40);
            ForwardButton.UpTexture = Icon("FERightArrowUpIcon");
            ForwardButton.DownTexture = ForwardButton.OverTexture = Icon("FERightArrowOverIcon");
            BackButton = CreateControl<UWindowButton>(4, WinHeight - 44, 64, 40);
            BackButton.UpTexture = Icon("FELeftArrowUpIcon");
            BackButton.DownTexture = BackButton.OverTexture = Icon("FELeftArrowOverIcon");

            StartTextWindow = CreateControl<UWindowWrappedTextArea>(320 - 200, 240 - 110, 400, 300);
            StartTextWindow.Clear();
            StartTextWindow.Font = 2;
            StartTextWindow.AddText(GetLocalizedString("Quidditch_08"));

            float y = 240 - 80;
            StartPracticeButton = StartButton(320 - 128, y, League.Unlocked > 0 ? Icon("BroomstickPracticeTexture") : Icon("BroomstickPracticeLockedTexture"));
            StartMatchButton = StartButton(320 + 128, y, League.Unlocked > 1 ? Icon("QuidLeagueTexture") : Icon("QuidLeagueLockedTexture"));

            PageTitle = CreateControl<UWindowButton>(320 - 100, 85, 200, 25);
            PageTitle.SetFont(F_HPMenuLarge);
            PageTitle.TextColor = Rgb(255, 255, 255);
            PageTitle.Align = TextAlign.TA_Center;
            PageTitle.SetText("XXXXXX");

            WString = GetLocalizedString("quidditch_11");
            LString = GetLocalizedString("quidditch_12");
            PtsString = GetLocalizedString("quidditch_13");
            SetCurScreen(QuidLeague.Screen.Start);
        }

        /// <summary>HPMenu.FEQuidMatchPage.ScaleAndDraw (scale forced to 1; optionally centred on x,y).</summary>
        void ScaleAndDraw(Canvas canvas, float x, float y, ObjRef tex, bool center = false)
        {
            if (tex.IsNone) return;
            if (center) { x -= USize(tex) / 2f; y -= VSize(tex) / 2f; }
            DrawStretchedTexture(canvas, x, y, USize(tex), VSize(tex), tex);
        }

        /// <summary>HPMenu.FEQuidMatchPage.PreSwitchPage: the unlocked buttons; always back to START.</summary>
        public override void PreSwitchPage()
        {
            UpdateButtonArt();
            if (League.Unlocked > 0) StartPracticeButton.ShowWindow();
            if (League.Unlocked > 1) StartMatchButton.ShowWindow();
            SetCurScreen(QuidLeague.Screen.Start);
        }


        /// <summary>
        /// FEQuidMatchPage.FinishGame's last step (hpconsole.MenuBook.OpenBook("QUIDMATCH")) for the host: the book opens
        /// on this page showing the screen the league chose (RESULTS / FINALRESULTS). In the original the page is still the
        /// current one (it started the match), so ChangePage skips PreSwitchPage; here the console may be new, so the
        /// screen is restored after the page change.
        /// </summary>
        public void ShowAfterMatch()
        {
            var screen = League.CurScreen;
            book.OpenBook("QUIDMATCH");
            SetCurScreen(screen);
        }

        void Text(Canvas canvas, float x, float y, string s)
        {
            Root.SetPosScaled(canvas, x, y);
            canvas.DrawText(s);
        }

        void drawFinalResults(Canvas canvas)
        {
            ScaleAndDraw(canvas, 320, 260 - 85, League.Teams[League.Champion].MedLogo, true);
            string s = GetLocalizedString("quidditch_16");
            TextSize(canvas, s, out float w, out _);
            Text(canvas, 320 - w / 2, 240, s);
        }

        void drawResults(Canvas canvas)
        {
            int n = Math.Max(0, League.CurGame - 1);
            var g = League.Games[n];
            var t = League.Teams;
            ScaleAndDraw(canvas, 320 - 128, 260 - 120, t[g.home].SmallLogo, true);
            Text(canvas, 320 - 74, 260 - 120, g.HomeScore.ToString());
            ScaleAndDraw(canvas, 320 + 128, 260 - 120, t[g.visitor].SmallLogo, true);
            Text(canvas, 320 + 74, 260 - 120, g.VisitorScore.ToString());
            ScaleAndDraw(canvas, 320 - 128, 260 - 60, t[g.otherHome].SmallLogo, true);
            Text(canvas, 320 - 74, 260 - 60, g.otherHomeScore.ToString());
            ScaleAndDraw(canvas, 320 + 128, 260 - 60, t[g.otherVisitor].SmallLogo, true);
            Text(canvas, 320 + 74, 260 - 60, g.otherVisitorScore.ToString());
            ScaleAndDraw(canvas, 320, 260 - 120, Icon("FESmallVSTexture"), true);
            ScaleAndDraw(canvas, 320, 260 - 60, Icon("FESmallVSTexture"), true);
            drawTotals(canvas);
        }

        void drawTotals(Canvas canvas)
        {
            League.SortTeams();
            const string line = "___________________________________";
            TextSize(canvas, line, out float w, out _);
            Text(canvas, 320 - w / 2, 248, line);
            if (League.SortError) canvas.DrawText("SORT ERROR!!!");
            Text(canvas, 370, 245, WString);
            Text(canvas, 410, 245, LString);
            Text(canvas, 450, 245, PtsString);
            for (int i = 0; i < League.NumTeams; i++)
            {
                int s = League.Standings[i];
                if (s < 0 || s >= League.Teams.Length) continue;
                var team = League.Teams[s];
                ScaleAndDraw(canvas, 320 - 128, 285 + i * 35, team.TinyLogo, true);
                Text(canvas, 370, 270 + i * 35, team.nWins.ToString());
                Text(canvas, 410, 270 + i * 35, team.nLoses.ToString());
                Text(canvas, 450, 270 + i * 35, team.nTotalPoints.ToString());
            }
        }

        void drawMatchup(Canvas canvas)
        {
            var g = League.Games[League.CurGame];
            var t = League.Teams;
            ScaleAndDraw(canvas, 320 - 128, 260 - 75, t[g.home].MedLogo, true);
            ScaleAndDraw(canvas, 320 + 128, 260 - 75, t[g.visitor].MedLogo, true);
            ScaleAndDraw(canvas, 320, 260 - 75, Icon("FEVSTexture"), true);
            if (!League.Finals)
            {
                ScaleAndDraw(canvas, 320 - 128, 260 + 75, t[g.otherHome].MedLogo, true);
                ScaleAndDraw(canvas, 320 + 128, 260 + 75, t[g.otherVisitor].MedLogo, true);
                ScaleAndDraw(canvas, 320, 260 + 75, Icon("FEVSTexture"), true);
            }
        }

        void drawStart(Canvas canvas)
        {
            string s = GetLocalizedString("quidditch_02");
            TextSize(canvas, s, out float w, out _);
            Text(canvas, 320 - 128 - w / 2, 240 + 50, s);
            s = GetLocalizedString("quidditch_03");
            TextSize(canvas, s, out w, out _);
            Text(canvas, 320 + 128 - w / 2, 240 + 50, s);
        }

        /// <summary>
        /// HPMenu.FEQuidMatchPage.Paint: the six background tiles, then the current screen's art and text.
        /// **Uncertain:** the font of the page's own text is whatever the canvas holds when the page paints (the original
        /// sets none; its InkFont lines are commented out); the book's large menu font is used here.
        /// </summary>
        public override void Paint(Canvas canvas, float x, float y)
        {
            FitToArt(StartPracticeButton, 320 - 128);
            FitToArt(StartMatchButton, 320 + 128);
            ScaleAndDraw(canvas, 0, 0, Icon("FEQuidBackTexture1"));
            ScaleAndDraw(canvas, 256, 0, Icon("FEQuidBackTexture2"));
            ScaleAndDraw(canvas, 512, 0, Icon("FEQuidBackTexture3"));
            ScaleAndDraw(canvas, 0, 256, Icon("FEQuidBackTexture4"));
            ScaleAndDraw(canvas, 256, 256, Icon("FEQuidBackTexture5"));
            ScaleAndDraw(canvas, 512, 256, Icon("FEQuidBackTexture6"));
            canvas.Font = Root.Fonts[F_HPMenuLarge];
            switch (League.CurScreen)
            {
                case QuidLeague.Screen.Start: drawStart(canvas); break;
                case QuidLeague.Screen.Matchup: drawMatchup(canvas); break;
                case QuidLeague.Screen.Results: drawResults(canvas); break;
                case QuidLeague.Screen.FinalResults: drawFinalResults(canvas); break;
            }
            base.Paint(canvas, x, y);
        }

        /// <summary>HPMenu.FEQuidMatchPage.SetCurScreen: the league's screen, the title and which buttons show.</summary>
        public void SetCurScreen(QuidLeague.Screen screen)
        {
            League.SetCurScreen(screen);
            var (key, number) = League.PageTitle();
            PageTitle.SetText(key == null ? "" : QuidLeague.InsertNumber(GetLocalizedString(key), number));
            bool start = screen == QuidLeague.Screen.Start;
            bool results = screen == QuidLeague.Screen.Results || screen == QuidLeague.Screen.FinalResults;
            if (start) ForwardButton.HideWindow(); else ForwardButton.ShowWindow();
            if (results) BackButton.HideWindow(); else BackButton.ShowWindow();
            if (start) { StartPracticeButton.ShowWindow(); StartMatchButton.ShowWindow(); }
            else { StartPracticeButton.HideWindow(); StartMatchButton.HideWindow(); }
            if (screen == QuidLeague.Screen.Instructions) StartTextWindow.ShowWindow(); else StartTextWindow.HideWindow();
        }

        /// <summary>HPMenu.FEQuidMatchPage.handleForward (MATCHUP → StartGame: the round's map, the book closes).</summary>
        void handleForward()
        {
            if (League.CurScreen == QuidLeague.Screen.Matchup)
            {
                string level = League.Games[League.CurGame].Level;
                if (!string.IsNullOrEmpty(level))
                {
                    League.PlayingQuidditch = true;
                    book.bPlayingQuidditch = true;
                    book.RunURL(level, false);
                    book.CloseBook();
                }
                else
                {
                    League.FinishGame(0, 0); // Gryffindor is not in this final
                    SetCurScreen(League.CurScreen);
                }
                return;
            }
            League.HandleForward();
            SetCurScreen(League.CurScreen);
        }

        void handleBackward()
        {
            if (League.HandleBackward()) book.ChangePageNamed("main");
            else SetCurScreen(League.CurScreen);
        }

        /// <summary>HPMenu.FEQuidMatchPage.KeyEvent: Esc asks whether to quit.</summary>
        public override bool KeyEvent(byte Key, byte Action, float Delta)
        {
            if (Action == IST.Press && Key == IK.Escape)
            {
                ConfirmQuit = doHPMessageBox(GetLocalizedString("report_buttons_05"), GetLocalizedString("main_menu_09"), GetLocalizedString("main_menu_10"));
                return true;
            }
            return false;
        }

        public override void WindowDone(UWindowWindow W)
        {
            if (W != ConfirmQuit) return;
            if (ConfirmQuit.Result == ConfirmQuit.button1?.Text) book.ChangePageNamed("MAIN");
            ConfirmQuit = null;
        }

        /// <summary>HPMenu.FEQuidMatchPage.Notify: arrows; practice runs Lev_Tut2; the league starts a new season.</summary>
        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E != DE_Click) return;
            if (C == ForwardButton) handleForward();
            else if (C == BackButton) handleBackward();
            else if (C == StartPracticeButton)
            {
                if (League.Unlocked > 0)
                {
                    League.PlayingQuidditch = true;
                    book.bPlayingQuidditch = true;
                    book.RunURL("Lev_Tut2.unr", false);
                }
            }
            else if (C == StartMatchButton)
            {
                if (League.PressStartMatch()) SetCurScreen(QuidLeague.Screen.Instructions);
            }
        }
    }
}
