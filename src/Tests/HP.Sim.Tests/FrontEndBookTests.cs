using System;
using System.Collections.Generic;
using HP.Game.HP1.Engine;
using HP.Game.HP1.FrontEnd;
using HP.Sim;
using GameSaveInfo = HP.Game.HP1.FrontEnd.GameSaveInfo;

namespace HP.Sim.Tests
{
    /// <summary>
    /// The HP1 book menu port (src/Lib/HP.Game.HP1/Ported/HPMenu, docs/specs/front-end.md) driven engine-free with a fake
    /// host: splash → main → new game (slot page, story book 3) → level; Esc → report page → save → quit → resume.
    /// </summary>
    public class FrontEndBookTests
    {
        sealed class FakeBackend : ICanvasBackend
        {
            public int Tiles, Texts;
            public bool GetTextureSize(ObjRef texture, out int uSize, out int vSize) { uSize = 256; vSize = 256; return !texture.IsNone; }
            public bool GetGlyphSize(ObjRef font, char c, out int width, out int height) { width = 8; height = 12; return true; }
            public void DrawTile(ObjRef texture, float x, float y, float xl, float yl, float u, float v, float ul, float vl, in CanvasDrawState state) => Tiles++;
            public void DrawText(ObjRef font, string text, float x, float y, float spaceX, in CanvasDrawState state) => Texts++;
            public string Localize(string section, string key, string package) => key == "CREDITS_3" ? "/Q" : $"{section}.{key}";
            public string Language => "INT";
            public void PlayHudSound(ObjRef sound, float volume) { }
        }

        sealed class FakeHost : IFrontEndHost, IFrontEndOptions
        {
            public readonly FakeBackend B = new FakeBackend();
            public readonly List<string> Log = new List<string>();
            public readonly Dictionary<int, GameSaveInfo> Saves = new Dictionary<int, GameSaveInfo>();
            public bool Paused;
            public string Music;
            public ICanvasBackend Backend => B;
            public void PlaySound(string sound, int slot, float volume) { }
            public void StopSound(int slot) { }
            public float SoundDuration(string sound) => -1f;
            public void SetMusic(string song) => Music = song;
            public void SetPaused(bool paused) => Paused = paused;
            public void ChangeLevel(string url, bool travelItems, bool newGame, int selectedSlot) => Log.Add($"travel {url} items={travelItems} new={newGame} slot={selectedSlot}");
            public void OpenSave(int slot) => Log.Add($"open {slot}");
            public void SaveGame(int slot) { Saves[slot] = new GameSaveInfo { currentLevelString = "Lev_Tut1", numBeans = 3 }; Log.Add($"save {slot}"); }
            public bool LoadGameSaveInfo(int slot, GameSaveInfo info)
            {
                if (!Saves.TryGetValue(slot, out var s)) return false;
                info.currentLevelString = s.currentLevelString; info.numBeans = s.numBeans; info.savePointID = -1;
                return true;
            }
            public ObjRef CreateTextureFromBMP(string fileName) => new ObjRef("bmp:" + fileName);
            public void QuitGame() => Log.Add("quit");
            public IFrontEndPlayer Player => null;
            public void TriggerEvent(string evt) => Log.Add("event " + evt);
            public IFrontEndOptions Options => this;
            public bool Standalone => true;
            public string[] Resolutions() => new[] { "1280x720", "1920x1080" };
            public string CurrentResolution() => "1280x720";
            public void SetResolution(string res) { }
            public int MusicVolume { get; set; } = 128;
            public int SoundVolume { get; set; } = 255;
            public string KeyLabel(int row) => "W";
            public void BeginKeyCapture(int row, Action done) => done();
            public bool KeyCaptureActive => false;
            public void ShowRemakeSettings() => Log.Add("settings");
        }

        static void Run(HPConsole c, Canvas canvas, float seconds)
        {
            for (float t = 0; t < seconds; t += 1f / 30f) { c.Tick(1f / 30f); c.Render(canvas); }
        }

        static void Click(HPConsole c, UWindowWindow w)
        {
            w.WindowToGlobal(w.WinWidth / 2, w.WinHeight / 2, out float x, out float y);
            c.SetMouse(x, y);
            c.KeyEvent(IK.LeftMouse, IST.Press);
            c.KeyEvent(IK.LeftMouse, IST.Release);
        }

        [Fact]
        public void BookFlowNewGameSaveQuitResume()
        {
            var host = new FakeHost();
            var c = new HPConsole(host);
            var canvas = new Canvas(host.B, 640, 480);
            c.Render(canvas);
            var book = c.MenuBook;
            Assert.True(book.bIsOpen);
            Assert.True(book.bShowSplash);
            Assert.True(host.Paused);
            Run(c, canvas, 25f); // two 12 s splash screens
            Assert.Same(book.MainPage, book.curPage);
            Assert.Equal("Engine.JS_HP_Title_Screen_v2", host.Music);
            Assert.True(host.B.Tiles > 0 && host.B.Texts > 0, $"tiles {host.B.Tiles} texts {host.B.Texts}");

            var main = (FEMainPage)book.MainPage;
            Click(c, main.NewGameButton);
            Assert.Same(book.SlotPage, book.curPage);
            var slots = (FESlotPage)book.SlotPage;
            Click(c, slots.SaveSlots[0].button);           // empty slot: a new game
            Assert.Same(book.StoryBookPage, book.curPage);
            var story = (FEStoryBookPage)book.StoryBookPage;
            Assert.Equal(3, story.iCurrentStory);
            Assert.Equal("Engine.JS_StoryBook_v2_mx", host.Music);
            Run(c, canvas, 14 * 6 + 2f);                   // 14 pages, 6 s each without sounds
            Assert.Contains("travel Lev_Tut1.unr items=False new=True slot=0", host.Log);
            Assert.False(book.bIsOpen);
            Assert.False(host.Paused);
            Assert.True(book.bGamePlaying);

            // In the game: Esc → report page; the labelled save button → save page → slot 1.
            Assert.True(c.KeyEvent(IK.Escape, IST.Press));
            Assert.True(book.bIsOpen);
            Assert.Same(book.ReportPage, book.curPage);
            var report = (FEReportPage)book.ReportPage;
            Run(c, canvas, 0.5f);
            Click(c, report.SaveGameButton);
            Assert.Same(book.SavePage, book.curPage);
            Click(c, ((FESavePage)book.SavePage).SaveFileDetails[1].SelectBtn);
            Assert.Contains("save 1", host.Log);
            Assert.Equal(1, slots.nSelectedSlot);
            c.KeyEvent(IK.Escape, IST.Press);               // Esc in a game closes the book
            Assert.False(book.bIsOpen);

            // Quit: report → confirm → main page (selected slot cleared), then Start Game → slot 1 → Resume.
            c.KeyEvent(IK.Escape, IST.Press);
            Click(c, report.QuitButton);
            var box = report.ConfirmQuit;
            Assert.NotNull(box);
            Run(c, canvas, 0.2f);
            Click(c, box.button1);
            Assert.Same(book.MainPage, book.curPage);
            Assert.False(book.bGamePlaying);
            Assert.Equal(-1, slots.nSelectedSlot);
            Click(c, main.NewGameButton);
            Assert.True(slots.SaveSlots[1].bUsed);
            Click(c, slots.SaveSlots[1].button);
            Assert.True(slots.ResumeButton.bWindowVisible);
            Click(c, slots.ResumeButton);
            Assert.Contains("open 1", host.Log);
            Assert.False(book.bIsOpen);
        }

        [Fact]
        public void OptionsCreditsAndDebugLevelSelect()
        {
            var host = new FakeHost();
            var c = new HPConsole(host) { FirstPage = "MAIN", bDebugMode = true };
            var canvas = new Canvas(host.B, 640, 480);
            c.Render(canvas);
            var book = c.MenuBook;
            Assert.Same(book.MainPage, book.curPage);
            var main = (FEMainPage)book.MainPage;
            Run(c, canvas, 0.1f);
            Assert.True(main.LevSelectButton.bWindowVisible); // debug mode shows the level select and credits
            // Not the original (owner 2026-11-13): Options opens the remake's settings, the book stays on its page.
            Click(c, main.OptionsButton);
            Assert.Same(book.MainPage, book.curPage);
            Assert.Contains("settings", host.Log);
            host.Log.Clear();
            Run(c, canvas, 0.6f);
            book.ReplaceOptionsPage = false;                   // the original's FEOptionsPage
            Click(c, main.OptionsButton);
            Assert.Same(book.OptionsPage, book.curPage);
            var opt = (FEOptionsPage)book.OptionsPage;
            Run(c, canvas, 0.1f);
            opt.MusicVolumeSlider.SetValue(64);
            Assert.Equal(64, host.MusicVolume);
            Click(c, opt.RemakeSettingsButton);
            Assert.Contains("settings", host.Log);
            Click(c, book.BackPageButton);
            Assert.Same(book.MainPage, book.curPage);
            Click(c, main.CreditsButton);
            Assert.Same(book.CreditsPage, book.curPage);
            Run(c, canvas, 1f);
            c.KeyEvent(IK.Escape, IST.Press);
            Assert.Same(book.MainPage, book.curPage);
            Click(c, main.LevSelectButton);
            Assert.Same(book.LevSelectPage, book.curPage);
            var lev = (FELevSelectPage)book.LevSelectPage;
            Run(c, canvas, 0.1f);
            Click(c, lev.levSelectButtonsDef[11].button);   // Flipendo challenge: no story book
            Run(c, canvas, 0.1f);
            Assert.True(host.Log.Contains("travel Lev_Tut1b.unr items=True new=False slot=9"), string.Join(" | ", host.Log) + " cur=" + book.curPage);
        }
    }
}
