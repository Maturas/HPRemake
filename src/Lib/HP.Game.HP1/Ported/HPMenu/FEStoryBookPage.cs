using System;
using HP.Game.HP1.Engine;
using HP.Sim;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>
    /// Hand port of HPMenu.FEStoryBookPage: the story book (the new-game intro is book 3, then Lev_Tut1; interludes fire
    /// an event when done). Each page: four 256² pictures StoryBookTest.default.&lt;base&gt;00n over the book background, the
    /// narrator's line (HPDialog text, AllDialog sound, HPDialog.StoryBookDialog.FindDialog2 / HPBase.baseDialog.FindDialog)
    /// started after _MinTimeOnPage−0.1 s; the page turns after _MinTimeOnPage + sound length + 1 s (6 s without a sound).
    /// Page skipping (Space) only in debug mode, as the original. **Not the original (owner's option F6, the cut-scene
    /// skip setting)**: with <see cref="SkipAllowed"/> Space turns the page and Esc ends the story book.
    /// </summary>
    public class FEStoryBookPage : baseFEPage
    {
        public const int NUM_STORY_BOOKS = 17, CREDITS_STORY_BOOK = 16;
        public struct cStoryBookPage { public string _GraphicName, _DialogName; }
        public readonly int[] NumStoryPages = new int[NUM_STORY_BOOKS];
        public readonly cStoryBookPage[][] BookPages = new cStoryBookPage[NUM_STORY_BOOKS][];
        public bool bAllowPageSkipping, bCreated, _bGoBackToChapterPage, _bDoFastPageSkipping;
        public int iCurrentStory, iCurrentPage;
        public UWindowSmallButton NextPageButton;
        public readonly ObjRef[] LogoTexture = new ObjRef[4];
        public UWindowWrappedTextArea TextWindow;
        public string _URLToLoad = "", _EventWhenDone = "";
        public float _TimeSecondsSave, _PageTimer, _MinTimeOnPage = 2f, _StartSoundTimer, _LastLevelTime;
        public string _dlgSound;
        /// <summary>Not the original: the remake's skip option allows Space (next page) and Esc (end of the story book).</summary>
        public Func<bool> SkipAllowed;

        public FEStoryBookPage()
        {
            var d = new HP.Game.HP1.HPMenu.FEStoryBookPage();
            Array.Copy(d.NumStoryPages, NumStoryPages, NUM_STORY_BOOKS);
            _MinTimeOnPage = d._MinTimeOnPage;
            var src = new[] { d.BookPages0, d.BookPages1, d.BookPages2, d.BookPages3, d.BookPages4, d.BookPages5, d.BookPages6, null, null,
                              d.BookPages9, null, null, null, d.BookPages13, d.BookPages14, d.BookPages15, d.BookPages16 };
            for (int b = 0; b < NUM_STORY_BOOKS; b++)
            {
                if (src[b] == null) continue;
                BookPages[b] = new cStoryBookPage[src[b].Length];
                for (int p = 0; p < src[b].Length; p++) BookPages[b][p] = new cStoryBookPage { _GraphicName = src[b][p]._GraphicName ?? "", _DialogName = src[b][p]._DialogName ?? "" };
            }
        }

        /// <summary>HPMenu.FEStoryBookPage.Created (also run for every page): pictures, text window, the line and its timing, music.</summary>
        public override void Created()
        {
            if (!bCreated) base.Created();
            bAllowPageSkipping = Console.bDebugMode;
            string sBase = GetStoryBookBase(out string dialogName);
            for (int i = 0; i < 4; i++) LogoTexture[i] = new ObjRef($"StoryBookTest.default.{sBase}00{i + 1}");
            if (bAllowPageSkipping && NextPageButton == null)
            {
                NextPageButton = CreateControl<UWindowSmallButton>(WinWidth - 120, WinHeight - 22, 120, 25);
                NextPageButton.SetFont(F_HPMenuLarge);
                NextPageButton.TextColor = Rgb(90, 90, 90);
                NextPageButton.Align = TextAlign.TA_Center;
                NextPageButton.SetText("NextPage");
            }
            if (TextWindow == null)
            {
                float x = 108, y = WinHeight - 99;
                TextWindow = CreateControl<UWindowWrappedTextArea>(x, y, 521 - x, WinHeight - y);
            }
            TextWindow.Clear();
            TextWindow.NumLinesInLastDraw = 0;
            TextWindow.DontDrawIfMoreLines = 4;
            _TimeSecondsSave = TimeSeconds;
            _PageTimer = 6;
            _dlgSound = null;
            _StartSoundTimer = 0;
            if (bWindowVisible)
            {
                Console.Host?.SetMusic("Engine.JS_StoryBook_v2_mx");
                if (iCurrentStory != CREDITS_STORY_BOOK && FindDialog2(dialogName, out string snd, out float delay, out string text))
                {
                    if (snd != null)
                    {
                        _dlgSound = snd;
                        _PageTimer = _MinTimeOnPage + delay + 1.0f;
                        _StartSoundTimer = _MinTimeOnPage - 0.1f;
                    }
                    TextWindow.AddText(text);
                }
            }
            if (_bDoFastPageSkipping) _PageTimer = 0.25f;
            TextWindow.Font = 4;
            if (Root.GUIScale < 0.9f) TextWindow.Font = 1;
            bCreated = true;
        }

        /// <summary>HPDialog.StoryBookDialog.FindDialog2 → HPBase.baseDialog.FindDialog: text from HPdialog [all], sound AllDialog.&lt;id&gt; ("*" before the text without one).</summary>
        bool FindDialog2(string id, out string sound, out float len, out string text)
        {
            text = Localize("all", id, "HPdialog");
            sound = "AllDialog." + id;
            float d = Console.Host != null ? Console.Host.SoundDuration(sound) : -1f;
            if (d < 0) { sound = null; text = "*" + text; len = 2; }
            else len = d;
            return true;
        }

        /// <summary>HPMenu.FEStoryBookPage.tick: turns the page when its time is up; starts the line once.</summary>
        public override void Tick(float dtime)
        {
            dtime = Math.Min(0.1f, TimeSeconds - _LastLevelTime);
            _LastLevelTime = TimeSeconds;
            float t = TimeSeconds - _TimeSecondsSave;
            if (t >= _PageTimer) GotoNextPage();
            else if (_StartSoundTimer > 0)
            {
                _StartSoundTimer -= dtime;
                if (_StartSoundTimer <= 0 && _dlgSound != null) Console.Host?.PlaySound(_dlgSound, HPConsole.SLOT_Interact, 1f);
            }
        }

        public string GetStoryBookBase(out string dialog)
        {
            dialog = "";
            var pages = iCurrentStory >= 0 && iCurrentStory < NUM_STORY_BOOKS ? BookPages[iCurrentStory] : null;
            if (pages == null || iCurrentPage < 0 || iCurrentPage >= pages.Length) return "";
            dialog = pages[iCurrentPage]._DialogName;
            return pages[iCurrentPage]._GraphicName;
        }

        public override void Paint(Canvas canvas, float x, float y)
        {
            if (TextWindow.NumLinesInLastDraw > 4) TextWindow.Font = 1;
            for (int i = 0; i < 6; i++)
                DrawStretchedTexture(canvas, (i % 3) * 256, (i / 3) * 256, 256, 256, Tex("HPStoryTextureBackground" + (i + 1)));
            float tx = 92, ty = 42;
            DrawStretchedTexture(canvas, tx, ty, 256, 256, LogoTexture[0]);
            DrawStretchedTexture(canvas, tx + 256, ty, 256, 256, LogoTexture[1]);
            DrawStretchedTexture(canvas, tx, ty + 256, 256, 256, LogoTexture[2]);
            DrawStretchedTexture(canvas, tx + 256, ty + 256, 256, 256, LogoTexture[3]);
            base.Paint(canvas, x, y);
        }

        public override void ShowWindow() { base.ShowWindow(); Created(); }

        /// <summary>HPMenu.FEStoryBookPage.SetStory: page 0 of a book, then the level, the chapter page or an event.</summary>
        public void SetStory(int story, string URLToLoad, bool bGoBackToChapterPage, string EventWhenDone)
        {
            SetStoryAndPage(story, 0);
            _URLToLoad = URLToLoad ?? "";
            _bGoBackToChapterPage = bGoBackToChapterPage;
            _EventWhenDone = EventWhenDone ?? "";
        }

        /// <summary>HPMenu.FEStoryBookPage.GotoNextPage (book 6: without 250 beans and 24 cards the next 3 pages are skipped, else the last card).</summary>
        public void GotoNextPage()
        {
            if (iCurrentStory == 6 && BookPages[6][iCurrentPage]._DialogName == "StoryBook31")
            {
                var h = Console.Host?.Player;
                if (h == null || h.numBeans < 250 || h.NumCards < 24) SetStoryAndPage(iCurrentStory, iCurrentPage + 4);
                else { h.AddCard(100); SetStoryAndPage(iCurrentStory, iCurrentPage + 1); }
            }
            else SetStoryAndPage(iCurrentStory, iCurrentPage + 1);
        }

        /// <summary>HPMenu.FEStoryBookPage.SetStoryAndPage: past the last page the book ends (credits → main page; else main page and the URL or event).</summary>
        public void SetStoryAndPage(int story, int page)
        {
            if (page >= NumStoryPages[iCurrentStory])
            {
                Console.Host?.StopSound(HPConsole.SLOT_Interact);
                Console.Host?.SetMusic(null);
                if (iCurrentStory == 16)
                {
                    book.ChangePageNamed("MAIN");
                    book.bGamePlaying = false;
                    book.bCameFromStoryBook = false;
                }
                else if (_bGoBackToChapterPage) book.ChangePageNamed("CHAPTER");
                else
                {
                    book.ChangePageNamed("MAIN");
                    if (_EventWhenDone.Length > 0)
                    {
                        book.bCameFromStoryBook = false;
                        book.CloseBook();
                        Console.Host?.TriggerEvent(_EventWhenDone);
                    }
                    else book.RunURL(_URLToLoad, true);
                }
            }
            else
            {
                iCurrentStory = Math.Clamp(story, 0, NUM_STORY_BOOKS - 1);
                iCurrentPage = Math.Clamp(page, 0, Math.Max(0, NumStoryPages[iCurrentStory] - 1));
                Created();
            }
        }

        public override void Notify(UWindowDialogControl C, byte E)
        {
            if (E == DE_Click && C == NextPageButton && bAllowPageSkipping) KeyEvent(IK.Space, IST.Press, 0);
        }

        /// <summary>HPMenu.FEStoryBookPage.KeyEvent: Esc does nothing; Space turns the page in debug mode; F fast-forwards in debug mode.</summary>
        public override bool KeyEvent(byte Key, byte Action, float Delta)
        {
            bool skip = SkipAllowed != null && SkipAllowed();
            // Not the original (modern option, owner G1 2026-11-12): a mouse button, Space or Enter turns the page and Esc
            // ends the story book (FEBook.ModernIntroAdvance); the original turns pages only in debug mode.
            if (book != null && book.ModernIntroAdvance && Action == IST.Press && FEBook.IsIntroAdvanceKey(Key))
            {
                if (Key == IK.Escape) SetStoryAndPage(iCurrentStory, NumStoryPages[iCurrentStory]);
                else GotoNextPage();
                return true;
            }
            if (Action == IST.Press && Key == IK.Escape)
            {
                if (skip) SetStoryAndPage(iCurrentStory, NumStoryPages[iCurrentStory]); // Not the original (skip option)
                return true;
            }
            if (Action == IST.Press && Key == IK.Space)
            {
                if ((bAllowPageSkipping && TimeSeconds - _TimeSecondsSave > _MinTimeOnPage && iCurrentPage != 0) || skip) GotoNextPage();
                return true;
            }
            if (Action == IST.Press && Key == IK.F)
            {
                if (bAllowPageSkipping) { _bDoFastPageSkipping = true; _PageTimer = 0.25f; }
                return true;
            }
            return false;
        }
    }
}
